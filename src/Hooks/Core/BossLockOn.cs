using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 多人模式的「**跟踪锁定**」注册表（设计见 <c>docs/plans/multiplayer-lockon.md</c> §阶段 1）。
///
/// 语义：
///   · 每只 <see cref="CharBossMonster"/> 在某一时刻**只锁定一个玩家**；一个玩家可以被多只 Boss 同时锁定；
///   · 单体攻击/随机选靶只打「锁定该 Boss 的玩家」；群体攻击仍是原版全体（自然打到所有玩家）；
///   · 玩家死亡 → 该 Boss 重新选「被锁定次数最少」的玩家（并列随机）；Boss 死亡 → 移除它的锁定；
///   · **单人模式**：唯一玩家锁定唯一 Boss —— 走同一条代码路径，行为与之前完全一致。
/// </summary>
public static class BossLockOn
{
    /// <summary>Boss 生物 → 被它锁定的玩家（用生物实例做键：每场战斗独立，天然不会跨场残留）。</summary>
    private static readonly Dictionary<Creature, Player> Locks = new();

    private static readonly Random Rng = new();

    /// <summary>已记录过的「玩家被锁」关系（避免重复挂 Power）。</summary>
    private static readonly HashSet<(int player, int boss)> Recorded = new();

    // ───────────────────────────── 查询 ─────────────────────────────

    /// <summary>
    /// **真人玩家**（排除本 mod 的 Boss 影子 Player）。
    ///
    /// ⚠ 关键事实：影子 Player 的 Creature 就是 Boss 生物本体，而原版
    /// <c>Creature.IsPlayer =&gt; Player != null</c> ⇒ **Boss 也会出现在 <c>CombatState.Players</c> 里**。
    /// 所以凡是「玩家」相关的判定都必须先把「带 Monster 的那些」滤掉，否则：
    ///   · 锁定会随到另一只 Boss 身上（单体攻击就会打自己人）；
    ///   · 「对所有玩家生效」的特殊效果会给别的 Boss 挂减益。
    /// </summary>
    public static List<Player> RealPlayers(ICombatState? combat)
    {
        var result = new List<Player>();
        try
        {
            var players = combat?.Players;
            if (players == null) return result;
            foreach (var p in players)
            {
                if (p?.Creature == null) continue;
                if (p.Creature.Monster != null) continue;      // Boss 的影子 Player 不算玩家
                result.Add(p);
            }

            // ★★ v0.2.1063（玩家 2026-12-02 第三次联机报告：「觉醒者显示轰击打到自己（轰击储锁定的不是他），
            //   然后他就掉线了」）：
            //   以前这里**原样返回 `combat.Players` 的顺序** —— 那个顺序是各端自己构造/加入时形成的，
            //   主客两端不保证一致（尤其有人中途加入/掉线重连之后）。于是所有「取第一个活着的玩家」的
            //   兜底（自动出牌补目标、HittableEnemies 翻侧后的候选、各种 FirstAlive…）都可能**两端挑到不同的人**
            //   ⇒ 同一手「轰击」在一端打 A、另一端打 B ⇒ 血量立刻分叉 ⇒ 掉线。
            //   这里统一改成**按 NetId 升序**（NetId 是同步数据，两端必然一样），
            //   于是任何「第一个」都是确定性的、两端一致。
            result.Sort((a, b) =>
            {
                ulong na = 0, nb = 0;
                try { na = a?.NetId ?? 0; } catch { na = 0; }
                try { nb = b?.NetId ?? 0; } catch { nb = 0; }
                int c = na.CompareTo(nb);
                if (c != 0) return c;
                try { return string.CompareOrdinal(a?.Character?.Id.Entry ?? "", b?.Character?.Id.Entry ?? ""); }
                catch { return 0; }
            });
        }
        catch { /* 忽略 */ }
        return result;
    }

    /// <summary>
    /// **两端必然一致的「第一个活着的真人玩家」**（v0.2.1063）。
    ///
    /// 与 <see cref="RealPlayers"/> 的区别：优先读 **`RunState.Players`**（两端同一份数据）按 NetId 升序，
    /// 再映射回本场战斗里的生物；`combat.Players` 只是个兜底。
    /// 用途：自动出牌「没给目标」时补靶 —— 这种时候宁可用一个**两端 guaranteed 相同**的人，
    /// 也不能用「本机列表里的第一个」（那正是这次「轰击打到觉醒者身上」的来路）。
    /// </summary>
    public static Player? StableFirstAlivePlayer(ICombatState? combat)
    {
        try
        {
            if (combat == null) return null;

            var list = new List<Player>();
            try
            {
                var runPlayers = combat.RunState?.Players;
                if (runPlayers != null)
                {
                    foreach (var p in runPlayers)
                    {
                        if (p?.Creature == null) continue;
                        if (p.Creature.Monster != null) continue;
                        list.Add(p);
                    }
                }
            }
            catch { /* 退回 combat.Players */ }

            if (list.Count == 0) list = RealPlayers(combat);

            list.Sort((a, b) =>
            {
                ulong na = 0, nb = 0;
                try { na = a?.NetId ?? 0; } catch { na = 0; }
                try { nb = b?.NetId ?? 0; } catch { nb = 0; }
                return na.CompareTo(nb);
            });

            foreach (var p in list)
            {
                var creature = p?.Creature;
                if (creature == null) continue;
                try { if (creature.IsAlive) return p; } catch { /* 下一个 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>场上真人玩家数（单人为 1；拿不到按 1 算）。</summary>
    public static int RealPlayerCount(ICombatState? combat)
    {
        int n = RealPlayers(combat).Count;
        return n > 0 ? n : 1;
    }

    /// <summary>
    /// **当前生命值最低的真人玩家**（只数活着的真人玩家：影武者 / 其它 Boss 的影子 Player、
    /// 奥斯提之类的召唤物一律不算）。
    ///
    /// 用途：0.113.0 把「铭记死亡」重做成
    /// 「奇巧。对**生命值最低的敌人**造成 19(23) 点伤害」，原版实现是
    /// <c>CombatState.HittableEnemies.MinBy(c =&gt; c.CurrentHp)</c> —— 那是从**卡牌拥有者**的视角数的，
    /// 会把召唤物（奥斯提、为她而死的随从…）一起算进去。用户 2026-11-13 要求：
    ///   · 实际打的目标：**只看玩家**，忽略召唤物；
    ///   · 意图显示：对「生命值最少的玩家」显示伤害，而不一定是被她锁定的那位。
    /// 两个需求共用这一个查询，保证「显示的」和「真打的」永远是同一只。
    /// </summary>
    public static Player? LowestHpRealPlayer(ICombatState? combat)
    {
        try
        {
            Player? best = null;
            int bestHp = int.MaxValue;
            foreach (var p in RealPlayers(combat))
            {
                var creature = p?.Creature;
                if (creature == null || !creature.IsAlive) continue;
                int hp = creature.CurrentHp;
                if (hp < bestHp) { bestHp = hp; best = p; }
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>
    /// 「**对应型**特殊效果」该不该对这名玩家生效（设计见 multiplayer-lockon.md §1.4 / §阶段 2）。
    ///   · 单人（真人玩家 &lt; 2）→ 恒 <c>true</c>：原样生效，零回归；
    ///   · 多人 → 只有**锁定这只 Boss** 的那名玩家才是 true。
    /// 另外：不是真人玩家（= 其它 Boss 的影子 Player）一律 false —— 他们的出牌/印牌不属于任何玩家。
    /// </summary>
    public static bool SpecialEffectAppliesTo(CharBossMonster? boss, Player? player)
    {
        try
        {
            if (boss?.Creature == null || player?.Creature == null) return false;

            // ★★ v0.2.1163（用户 2026-12-09，斗蛐蛐 S4）：
            //   竞技场里「单体特殊效果只对被它锁定的目标生效」——锁定的目标是**对面那一方**：
            //   · 对面是我们的角色 Boss ⇒ 它的**影子 Player**（袖里乾坤 / 预借时间 / 灵魂绑定 …）；
            //   · 对面是原版怪（没有 Player）⇒ 谁也不吃（那边的适配走意图计数 / 塞牌标记）。
            try
            {
                if (Core.ArenaCompat.NoRealPlayers)
                {
                    var arenaTarget = ArenaTargetPlayer(boss);
                    return arenaTarget != null && ReferenceEquals(arenaTarget, player);
                }
            }
            catch { /* 忽略 */ }

            if (player.Creature.Monster != null) return false;
            if (RealPlayerCount(boss.CombatState) < 2) return true;
            return ReferenceEquals(TargetFor(boss), player);
        }
        catch { return false; }
    }

    /// <summary>
    /// **竞技场里「她锁定的目标」是谁的影子 Player**（对面那只角色 Boss 的影子玩家；对面是原版怪则 null）。
    /// 用户 2026-12-09（斗蛐蛐 S4）：「boss 的单体特殊效果只会被其锁定的目标生效……
    /// 袖里乾坤、预借时间、灵魂绑定、节制（恐惧模式下获得的时间扭曲部分）等只对其锁定的目标生效，
    /// 只计算其的出牌」。
    /// </summary>
    internal static Player? ArenaTargetPlayer(CharBossMonster? boss)
    {
        try
        {
            if (!Core.ArenaCompat.NoRealPlayers) return null;
            var opp = Core.ArenaFocus.AutoFocus(boss) ?? Core.ArenaCompat.FocusTargetOf(boss) ?? Core.ArenaCompat.OpponentOf(boss);
            if (opp?.Monster is CharBossMonster other) return other.Shadow;
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>某个 Boss 当前锁定的玩家（**纯函数**算出来，顺手缓存进 <see cref="Locks"/> 供日志/图标用）。</summary>
    public static Player? TargetFor(CharBossMonster boss)
    {
        try
        {
            var bossCreature = boss?.Creature;
            var combat = boss?.CombatState;
            if (bossCreature == null || combat?.Players == null) return null;

            // ★★ v0.2.1163（斗蛐蛐 S4）：竞技场里「锁定对象」= **对面那一方**
            //   （对面是我们的角色 Boss ⇒ 它的影子 Player；对面是原版怪 ⇒ null）。
            try
            {
                if (Core.ArenaCompat.NoRealPlayers)
                {
                    var arenaPlayer = ArenaTargetPlayer(boss);
                    return arenaPlayer;      // null 也是正确结果：原版怪没有牌堆/经济
                }
            }
            catch { /* 忽略 */ }

            // ⚠ 多人局一律走**纯函数**（<see cref="PureVictim"/>），不再看 `Locks` 里原来的内容。
            //
            // 为什么（用户 2026-10-29：「我操控的 1 号位被储君锁定，但他的牌显示 0 伤害，实际却打了我 10」）：
            //   `Locks` 是**每个客户端各自维护**的本地状态，而「谁被谁锁」必须每个客户端算得**一模一样**，
            //   否则：我这台认为储君锁的是别人（于是我屏幕上显示 0），他那台认为锁的是我（于是真打我）。
            //   以前按「当前负荷挑人」分配 ⇒ 依赖各端已经攒下的 Locks 内容 ⇒ 各端会分叉。
            //   现在只依赖**联机同步的那点数据**（玩家 NetId 顺序 + 我们 Boss 的怪物 id 顺序）⇒ 各端必然一致。
            if (IsMultiplayerRun(boss))
            {
                var pure = PureVictim(boss, combat);
                if (pure != null)
                {
                    Locks[bossCreature] = pure;
                    return pure;
                }
                // 玩家还没到齐 ⇒ 这一帧先不锁定（各端都读同一个 RunState，所以判断也一致）
                return null;
            }

            // ── 单人（以及拿不到花名册的兜底）：沿用旧的行为 ──
            if (Locks.TryGetValue(bossCreature, out var existing))
            {
                // ⚠ 必须确认「被锁的那个玩家**还在这一场**里」：SL（退出重进）会把生物实例全换掉，
                //   老的 Player/Creature 还挂在字典里且 IsAlive 仍为真 —— 不校验的话
                //   选靶会指向一个已经不存在的生物，锁定关系也会跟着重 roll（用户实测）。
                if (existing?.Creature != null && existing.Creature.IsAlive &&
                    existing.Creature.CombatState != null &&
                    ReferenceEquals(existing.Creature.CombatState, combat))
                {
                    return existing;
                }
                Locks.Remove(bossCreature);   // 被锁的玩家死了 / 已经不是这一场 → 重新分配
            }

            var victim = PickForBoss(boss, combat);
            if (victim != null) Locks[bossCreature] = victim;
            return victim;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取锁定玩家失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// **锁定对象的纯函数**（多人局唯一权威）—— 用户 2026-10-29 定稿的两条要求同时满足：
    /// 「已经成立的锁不要搬家」+「优先锁身上『跟踪锁定』份数少的玩家」。
    ///
    /// ```text
    /// 花名册 = 本局真人玩家，按 NetId 升序（**包含已阵亡的** ⇒ 顺序不随死亡变化）
    /// 锚点   = 花名册[rank % 花名册长度]（rank = 这只 Boss 在「场上我们的 Boss 按怪物 id 升序」里的下标）
    ///
    /// ① 锚点玩家还活着 ⇒ 就锁他（**永不搬家**，玩家死亡不会引起别人的锁平移）
    /// ② 锚点玩家已阵亡 ⇒ 这只 Boss 是「孤儿」，按**当前被锁份数最少**的活人里挑一个；
    ///    并列时用「本局种子 + 幕数」算出的固定轮转来挑（看起来随机，但 SL 前后 / 各客户端完全一致）
    /// ```
    ///
    /// 于是：
    ///   · 4 人 4 Boss：A→1、B→2、C→3、D→4；死一个 3 号位 ⇒ 只有 C 变成孤儿并被分给「份数最少」的活人，
    ///     A/B/D 一个都不动（用户口径）；
    ///   · **死掉两个队友、只剩 2 人**（用户 2026-10-29 实测的坏情况）⇒ 两个孤儿依次分给当前份数最少的人，
    ///     结果 **2 : 2**，不会再出现「一个被 3 只锁、另一个只有 1 只」。
    ///
    /// 三条性质：**各端一致**（只依赖联机同步的 NetId / 怪物 id / 种子）、**死亡不平移**、**确定性**。
    /// </summary>
    internal static Player? PureVictim(CharBossMonster? boss, ICombatState? combat)
    {
        try
        {
            if (boss?.Creature == null) return null;
            var map = AssignmentOf(combat ?? boss.CombatState);
            if (map == null) return null;
            return map.TryGetValue(boss.Creature, out var p) ? p : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★★★ v0.2.1615（用户 2026-12-24：「多人时在 boss 战前不能知道所有 boss 具体是谁……**也不知道会被谁锁定**
    ///   （还是信息差）」）：
    /// **幕一开始就能算出的「本机玩家会被阵容里哪几只 Boss 锁定」**（返回阵容里的 Key；空数组 = 算不出来）。
    ///
    /// 为什么「幕开始」就能算：多人局的锁定本来就是**纯函数** ——
    ///   `锚点 = 玩家花名册（NetId 升序）[该 Boss 在「Boss 花名册（怪物 id 升序）」里的 rank % 人数]`，
    /// 而两份花名册在幕开始时都拿得到：
    ///   · 玩家 = `RunState.Players`（已进场的那几位，按 NetId 升序，与战斗里 `RealPlayers` 同一套）；
    ///   · Boss = 本场阵容 `BossLineups.For(act, fight)` 里每个 Key 的**怪物 id**，去重按 `Ordinal` 升序
    ///     （与战斗里 `BossRosterOf` / `BossRank` 用 `SafeEntry` 排序完全同一套）。
    /// ⇒ 与战斗中 `ComputeAssignment` 的结果一致；**战斗内那套一个字节没改**。
    ///
    /// 顶栏悬停提示（`Patches/TopBarBossHoverTipPatch`）、多人时的 Boss 战**背景**与 **BGM** 都读这一份。
    /// **第一次算到就缓存（键 = 本局种子 + 幕 + 场 + 本机 NetId）** ⇒ 之后锁定关系变化（有人阵亡、
    /// Boss 阵亡、有人离场）时它们也不再改 —— 用户口径：「后面即使换了锁定关系，也不再改 bgm 和背景」。
    /// </summary>
    internal static string[] LockersOfMe(int act, int fight)
    {
        try
        {
            var run = MultiBossPlan.RunStateOrNull();
            if (run == null) return Array.Empty<string>();

            var players = new List<Player>();
            try
            {
                foreach (var p in run.Players)
                {
                    if (p?.Creature == null) continue;
                    if (p.Creature.Monster != null) continue;      // Boss 的影子 Player 不算玩家
                    players.Add(p);
                }
            }
            catch { /* 拿不到玩家就返回空 */ }
            if (players.Count == 0) return Array.Empty<string>();

            // 与 `RealPlayers` 同一套顺序：NetId 升序（并列再按角色 id，保证两端一致）
            players.Sort((a, b) =>
            {
                ulong na = 0, nb = 0;
                try { na = a?.NetId ?? 0; } catch { na = 0; }
                try { nb = b?.NetId ?? 0; } catch { nb = 0; }
                int c = na.CompareTo(nb);
                if (c != 0) return c;
                try { return string.CompareOrdinal(a?.Character?.Id.Entry ?? "", b?.Character?.Id.Entry ?? ""); }
                catch { return 0; }
            });

            int meIdx = -1;
            for (int i = 0; i < players.Count; i++)
            {
                try { if (MegaCrit.Sts2.Core.Context.LocalContext.IsMe(players[i])) { meIdx = i; break; } }
                catch { /* 忽略 */ }
            }
            if (meIdx < 0) return Array.Empty<string>();

            var lineup = BossLineups.For(act, fight);
            if (lineup == null || lineup.Length == 0) return Array.Empty<string>();

            // 冻结缓存（本局种子 + 幕 + 场 + 本机 NetId）：非空才缓存 ⇒ 算不出来时下次还能再算
            ulong seed = 0;
            try { seed = unchecked((ulong)run.Rng.Seed); } catch { seed = 0; }
            ulong meNet = 0;
            try { meNet = players[meIdx].NetId; } catch { meNet = 0; }
            string cacheKey = $"{seed}|{act}|{fight}|{meNet}";
            if (_lockersCache.TryGetValue(cacheKey, out var cachedOnce)) return cachedOnce;

            // ★★★ v0.2.1618：配对改用和战斗里**同一个纯函数** `PairUp`（同角色优先 + 剩余轮转）——
            //   不然「幕开始的预告」和「实战里谁锁谁」会是两套答案（用户口径：预告要准）。
            var bossRoles = new List<int>();
            foreach (var k in lineup) bossRoles.Add(RoleOfBossKey(k));
            var playerRoles = new List<int>();
            foreach (var p in players) playerRoles.Add(RoleOfPlayer(p));
            var pair = PairUp(playerRoles, bossRoles, seed, act, fight);

            var mine = new List<string>();
            for (int i = 0; i < pair.Length && i < lineup.Length; i++)
                if (pair[i] == meIdx) mine.Add(lineup[i]);
            if (mine.Count == 0) return Array.Empty<string>();

            var arr = mine.ToArray();
            if (_lockersCache.Count > 64) _lockersCache.Clear();
            _lockersCache[cacheKey] = arr;
            // 只有多人多 Boss（阵容 ≥ 2 只）才会被调用到（用户 2026-12-24：「单人不用改」）⇒ 日志也只在这时打
            if (lineup.Length >= 2)
            {
                var trace = new List<string>();
                for (int i = 0; i < pair.Length && i < lineup.Length; i++)
                {
                    int pi = pair[i];
                    string who = pi >= 0 && pi < players.Count
                        ? $"{players[pi]?.Character?.Id.Entry ?? "?"}#{players[pi]?.NetId}"
                        : "<无>";
                    trace.Add($"{lineup[i]}({BossKeys.CharacterName(RoleOfBossKey(lineup[i]))})→{who}");
                }
                Logger.Log($"[CharBoss] 锁定预告（幕开始算好、之后冻结）：第 {act + 1} 层第 {fight + 1} 场 · " +
                           $"我在玩家花名册第 {meIdx + 1}/{players.Count} 位（NetId 升序）· " +
                           $"玩家角色 [{string.Join(",", playerRoles.Select(r => BossKeys.CharacterName(r)))}] · " +
                           $"⇒ {string.Join(" ", trace)} ⇒ 会锁定我的是 [{string.Join(",", arr)}]");
            }
            return arr;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 锁定预告计算失败: " + e.Message);
            return Array.Empty<string>();
        }
    }

    /// <summary>「当前这一场」的锁定预告（自动按当前幕 / 当前是第几场）。算不出来返回空数组。</summary>
    internal static string[] LockersOfMeNow()
    {
        try
        {
            var run = MultiBossPlan.RunStateOrNull();
            var act = run?.Act;
            if (run == null || act == null) return Array.Empty<string>();
            int actIndex = Math.Max(0, act.Index);
            int fight = BossLineups.CurrentFightIndexNow();
            if (fight < 0) fight = 0;
            return LockersOfMe(actIndex, fight);
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// ★★★ v0.2.1615（用户 2026-12-24）：「多人时，让玩家在 boss 战看到的 **boss 战 bgm**（还有背景）
    /// 取决于其进入时锁定起的 boss」。
    /// ⇒ 多人多 Boss 的那一场，BGM 改用**锁定本机玩家那只 Boss 的遭遇**去查曲目；
    /// 单人（一场只有 1 只 Boss）/ 算不出来 ⇒ 原样返回 <paramref name="fallback"/>（= 本场遭遇，行为不变）。
    /// 读的是 <see cref="LockersOfMe"/> 那份**幕开始就冻结**的结果 ⇒ 之后换锁定关系也不再改。
    /// </summary>
    internal static string? BgmEncounterForMe(string? fallback)
    {
        try
        {
            var lineup = BossLineups.LineupNow();
            if (lineup == null || lineup.Length < 2) return fallback;      // 单人 / 单 Boss ⇒ 一个字不动
            var keys = LockersOfMeNow();
            if (keys == null || keys.Length == 0) return fallback;
            var enc = BossKeys.EncounterOf(keys[0]);
            string? entry = enc?.Id.Entry;
            return string.IsNullOrEmpty(entry) ? fallback : entry;
        }
        catch { return fallback; }
    }

    /// <summary>设计 Key → 那只 Boss 的**怪物 id**（<c>NECROBINDER_BOSS</c> 这种；取不到返回空串）。</summary>
    private static string MonsterEntryOf(string? key)
    {
        try
        {
            var t = BossKeys.MonsterTypeOf(key);
            if (t == null) return string.Empty;
            var id = MegaCrit.Sts2.Core.Models.ModelDb.GetId(t);
            return id?.Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>「锁定预告」的冻结缓存（键 = 种子|幕|场|本机 NetId）。见 <see cref="LockersOfMe"/>。</summary>
    private static readonly Dictionary<string, string[]> _lockersCache = new(StringComparer.Ordinal);

    /// <summary>整张「Boss → 玩家」分配表（纯函数；**按结构性变化**缓存，见 <see cref="StructureKeyOf"/>）。</summary>
    internal static Dictionary<Creature, Player>? AssignmentOf(ICombatState? combat)
    {
        try
        {
            if (combat == null) return null;

            // ★ v0.2.1044（多人不同步：崩坠地精小队）：
            //   以前这里按**帧号**缓存 ⇒ 两端各自在不同帧重算。地精换人时 `player.Creature` 有
            //   ~0.5 秒的「HP=0 但马上会被换回来」窗口，落在窗口里的一端算出「Gremlins 阵亡」、
            //   另一端算出「还活着」⇒ 同一只 Boss 的锁定被改派到别人身上，两端分叉
            //   （用户 2026-12-01 日志：Gremlins 3/16 活着，却被判成已阵亡/离场，锁定切给 Hermit，下一秒又切回来）。
            //   现在缓存键换成「真人玩家集合的生死 + 我们的 Boss 集合的生死 + 回合数」——
            //   只要这些没变就**一个字都不重算**；变了（真的有人倒下 / Boss 死了 / 换回合）两端也一定会
            //   在同一份同步状态上算出同一张表。
            string key = StructureKeyOf(combat);
            if (_assignCache.TryGetValue(combat, out var cached) && cached.Key == key)
                return cached.Map;

            var map = ComputeAssignment(combat);
            _assignCache[combat] = (key, map);

            // ★ v0.2.1044：改派要留痕（多人不同步排查时最想知道「是不是又改派了」）。
            //   只在真的有 Boss 换了人时打一行，附上结构性指纹，方便两端日志逐字对比。
            try { LogReassign(combat, cached.Map, map, key); } catch { /* 纯诊断 */ }

            return map;
        }
        catch { return null; }
    }

    private static readonly HashSet<string> ReassignLogged = new(StringComparer.Ordinal);
    private static int _reassignLogs;

    private static void LogReassign(ICombatState combat, Dictionary<Creature, Player>? before,
                                    Dictionary<Creature, Player>? after, string key)
    {
        if (before == null || after == null) return;
        if (_reassignLogs >= 40) return;

        foreach (var kv in after)
        {
            if (before.TryGetValue(kv.Key, out var old) && ReferenceEquals(old, kv.Value)) continue;
            string boss = SafeCreatureEntry(kv.Key);
            string from = old == null ? "<无>" : SafePlayerName(old);
            string to = kv.Value == null ? "<无>" : SafePlayerName(kv.Value);
            string line = $"[CharBoss] 跟踪锁定**改派**：{boss} {from} → {to}（结构指纹 {key}）";
            if (!ReassignLogged.Add(line)) continue;
            _reassignLogs++;
            Logger.Log(line);
        }
    }

    private static string SafePlayerName(Player? p)
    {
        try { return p?.Character?.GetType().Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 「结构性指纹」：分配表只在它变化时重算。
    /// 内容 = 回合号 + 每个真人玩家的「NetId 生死」+ 我们的 Boss「entry 生死」（两组都已按固定顺序排好）。
    /// 刻意**不含帧号 / 不含当前血量**：血量在双方之间逐帧同步，但「谁死了」才是改派的依据。
    /// </summary>
    internal static string StructureKeyOf(ICombatState? combat)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            if (combat == null) return string.Empty;

            int turn = -1;
            try
            {
                // `ICombatState` 没有 TurnNumber；取第一个真人玩家的 `PlayerCombatState.TurnNumber`
                // （两端同步的同一个值），拿不到就退回 -1。
                foreach (var p in RosterOf(combat))
                {
                    var pcs = p?.PlayerCombatState;
                    if (pcs == null) continue;
                    turn = pcs.TurnNumber;
                    break;
                }
            }
            catch { turn = -1; }
            sb.Append(turn).Append('|');

            foreach (var p in RosterOf(combat))          // 已按 NetId 升序
            {
                try { sb.Append(p.NetId); } catch { sb.Append('?'); }
                sb.Append(IsAlivePlayer(p) ? "+" : "-").Append(' ');
            }

            sb.Append('|');
            foreach (var b in OurBossesSorted(combat))
            {
                sb.Append(SafeCreatureEntry(b.Creature));
                sb.Append(b?.Creature != null && b.Creature.IsAlive ? "+" : "-").Append(' ');
            }
        }
        catch { /* 算不出来就返回已有部分 */ }
        return sb.ToString();
    }

    private static readonly Dictionary<ICombatState, (string Key, Dictionary<Creature, Player>? Map)> _assignCache = new();

    // ── ★★★ v0.2.1618：**「优先被与自己角色相同的 Boss 锁定」**（用户 2026-12-24 的规则） ──────────
    //
    // 用户原话（步骤）：
    //   1. 一幕开始排出主 Boss 和副 Boss（阵容）；
    //   2. 把「玩家阵营里有的角色」和「Boss 阵容里有的角色」写成两个集合，取**交集**；
    //   3. 交集里：按 **NetId 从小到大**检查每个玩家 —— 他的角色还在交集里 ⇒ 就让他锁那个**同角色**的 Boss，
    //      然后把这个角色从交集里拿掉（Boss 阵容同角色最多一只）；不在就跳过，看下一个玩家；
    //   4. 剩下还没配对的玩家与 Boss **随机分配**（用户选：**轮转**；必须各端一致）；
    //   5. 完成。
    // ⇒ 交集实现成**角色计数**（`Dictionary<int,int>` 语义，见 `PairUp` 里的 `pool`）而不是 HashSet：
    //   极端情况下阵容会放开「每个角色最多一只」（补齐分支）⇒ 两只同角色 Boss 也能正确处理。
    //   （正常情况下按当前候补表与勾选下限不会出现同角色两只。）

    /// <summary>角色下标（0 铁甲 / 1 静默 / 2 故障 / 3 亡灵 / 4 储君 / 5 愚者 / 6 观者 / 7 蕾忍；认不出 -1）。</summary>
    internal static int RoleOfBossKey(string? key)
    {
        try { return BossKeys.CharacterOf(key); } catch { return -1; }
    }

    /// <summary>这只 Boss 是哪一「角色」（设计 Key 优先，取不到再按怪物类型兜底）。</summary>
    private static int RoleOfBoss(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return -1;
            int r = RoleOfBossKey(boss.SpawnVariantKey);
            if (r >= 0) return r;
            return RoleOfBossKey(boss.Def?.Key);
        }
        catch { return -1; }
    }

    /// <summary>
    /// 玩家玩的是哪个「角色」（和 Boss 那套下标同一套 0..7）。
    /// 观者 / 蕾忍是**别的模组的角色类型** ⇒ 按类型比，不按 id 字符串猜；
    /// 认不出（换皮、未知角色模组）返回 -1 ⇒ 这个玩家不参与「同角色优先」，直接进第 4 步。
    /// </summary>
    internal static int RoleOfPlayer(Player? player)
    {
        try
        {
            var ch = player?.Character;
            if (ch == null) return -1;
            var t = ch.GetType();
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Ironclad)) return 0;
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Silent)) return 1;
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Defect)) return 2;
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Necrobinder)) return 3;
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Regent)) return 4;
#if STS2_113
            // ⚠ 愚者只有 0.113+ 才有这个角色类型
            if (t == typeof(MegaCrit.Sts2.Core.Models.Characters.Fool)) return 5;
#endif
#if STS2_111
            try
            {
                var wt = Core.WatcherModPresence.CharacterType();
                if (wt != null && wt == t) return 6;
            }
            catch { /* 忽略 */ }
#endif
            try
            {
                var nt = Core.NinjaTypes.T("LexNinja2");
                if (nt != null && nt == t) return 7;
            }
            catch { /* 忽略 */ }
            return -1;
        }
        catch { return -1; }
    }

    /// <summary>
    /// **把 Boss 与玩家配对**（纯函数，各端必然一致）—— 新规则的核心：
    ///   ① **同角色优先**：角色计数池；玩家按 NetId 升序（调用方已排好）逐个看，
    ///      角色还在池里 ⇒ 配给该角色的那只 Boss 并消耗一份；不在 ⇒ 跳过；
    ///   ② **剩余**：剩下的 Boss（花名册顺序）与剩下的玩家（NetId 顺序）**按种子轮转**配对
    ///      （`StableRotateFor`：同局同幕同场恒定 ⇒ SL 不变、各端一致）。
    /// 返回 `bossIndex → playerIndex`（-1 = 没配上：玩家不够时多出来的 Boss）。
    /// </summary>
    private static int[] PairUp(IReadOnlyList<int> playerRoles, IReadOnlyList<int> bossRoles,
                                ulong seed, int act, int fight)
    {
        int np = playerRoles?.Count ?? 0;
        int nb = bossRoles?.Count ?? 0;
        var result = new int[Math.Max(0, nb)];
        for (int i = 0; i < nb; i++) result[i] = -1;
        if (np == 0 || nb == 0) return result;

        // ① 同角色优先（交集 = 角色计数池；同角色多只 Boss 时也消费得对）
        var pool = new Dictionary<int, List<int>>();
        for (int i = 0; i < nb; i++)
        {
            int r = bossRoles![i];
            if (r < 0) continue;                       // 认不出角色的 Boss 只能进第 4 步
            if (!pool.TryGetValue(r, out var list)) pool[r] = list = new List<int>();
            list.Add(i);                               // 花名册顺序
        }
        var usedPlayer = new bool[np];
        for (int pi = 0; pi < np; pi++)
        {
            int role = playerRoles![pi];
            if (role < 0) continue;
            if (!pool.TryGetValue(role, out var list) || list.Count == 0) continue;
            int bi = list[0];
            list.RemoveAt(0);                          // 这个角色从交集里拿掉一份
            result[bi] = pi;
            usedPlayer[pi] = true;
        }

        // ② 剩余：轮转（确定性）
        var restBosses = new List<int>();
        for (int i = 0; i < nb; i++) if (result[i] < 0) restBosses.Add(i);
        var restPlayers = new List<int>();
        for (int pi = 0; pi < np; pi++) if (!usedPlayer[pi]) restPlayers.Add(pi);
        if (restBosses.Count > 0 && restPlayers.Count > 0)
        {
            int rot = StableRotateFor(seed, act, fight, restPlayers.Count);
            for (int i = 0; i < restBosses.Count; i++)
            {
                int idx = (((i + rot) % restPlayers.Count) + restPlayers.Count) % restPlayers.Count;
                result[restBosses[i]] = restPlayers[idx];
            }
        }
        return result;
    }

    /// <summary>
    /// 「本局种子 + 幕 + 场」算出的固定轮转量（0..n-1）。比 <see cref="StableRotate"/> 多带一层「场」，
    /// 让进阶 10 的两场（以及每场剩余人数不同时）各自独立但**两端一致**。
    /// </summary>
    private static int StableRotateFor(ulong seed, int act, int fight, int n)
    {
        try
        {
            if (n <= 1) return 0;
            ulong h = unchecked(seed * 6364136223846793005UL
                                + (ulong)(act + 7) * 1442695040888963407UL
                                + (ulong)(fight + 3) * 3184138946363341603UL);
            h ^= h >> 29;
            return (int)(h % (ulong)n);
        }
        catch { return 0; }
    }

    /// <summary>「锁定配对」那行诊断日志的上限（避免刷屏）。</summary>
    private static int _pairLogs;

    private static ulong SafeNetId(Player? p)
    {
        try { return p?.NetId ?? 0UL; } catch { return 0UL; }
    }

    /// <summary>
    /// ★★★ v0.2.1619（用户 2026-12-24）：**进 Boss 战前有玩家离开**时的处理（A / B 两种，用户原话）：
    ///   · **A**：「本来锁定其的**副 Boss** 移除，其它人仍保持原来的锁定关系不变」；
    ///   · **B**：「其原本被**主 Boss** 锁定 ⇒ 其他人按规则重新排 —— 取交集后，在第二步和第三步之间插一步：
    ///     从 Boss 集合里**不在交集**的那部分按种子移除一只，然后再走第 3 步（同角色贪心）、第 4 步（剩余轮转）」。
    /// 两边目的一致：**进战斗时 Boss 数 = 玩家数**（战斗中再减员不归这里管）。
    /// 「谁走了」用大厅玩家列表（`BossPicksSync.LivePlayerNetIds`，权威）；拿不到就当全员都在。
    /// ⚠ 主 Boss（阵容第 0 位）**永不移除**（它是这场遭遇的招牌，B 那一步的候选只从副 Boss 里挑）。
    /// </summary>
    internal static (Dictionary<string, ulong> Pairing, HashSet<string> Removed)? PlanEntry(int act, int fight)
    {
        try
        {
            var lineup = BossLineups.For(act, fight);
            if (lineup == null || lineup.Length == 0) return null;
            var run = MultiBossPlan.RunStateOrNull();
            if (run == null) return null;

            var all = new List<Player>();
            try
            {
                foreach (var p in run.Players)
                {
                    if (p?.Creature == null) continue;
                    if (p.Creature.Monster != null) continue;      // 影子玩家不算
                    all.Add(p);
                }
            }
            catch { /* 拿不到玩家 */ }
            if (all.Count == 0) return null;
            all.Sort((a, b) =>
            {
                int c = SafeNetId(a).CompareTo(SafeNetId(b));
                if (c != 0) return c;
                try { return string.CompareOrdinal(a?.Character?.Id.Entry ?? "", b?.Character?.Id.Entry ?? ""); }
                catch { return 0; }
            });

            ulong seed = 0;
            try { seed = unchecked((ulong)run.Rng.Seed); } catch { seed = 0; }
            var allRoles = new List<int>();
            foreach (var p in all) allRoles.Add(RoleOfPlayer(p));
            var bossRoles = new List<int>();
            foreach (var k in lineup) bossRoles.Add(RoleOfBossKey(k));

            // ①「已公布的配对」= 按现在的玩家名单（RunState 里含已离开者 ⇒ 与幕开始那份一致）
            var pairFull = PairUp(allRoles, bossRoles, seed, act, fight);
            var pairing = new Dictionary<string, ulong>(StringComparer.Ordinal);
            for (int i = 0; i < lineup.Length; i++)
            {
                int pi = i < pairFull.Length ? pairFull[i] : -1;
                pairing[lineup[i]] = pi >= 0 && pi < all.Count ? SafeNetId(all[pi]) : 0UL;
            }

            var removed = new HashSet<string>(StringComparer.Ordinal);
            HashSet<ulong>? live = null;
            try { live = Core.BossPicksSync.LivePlayerNetIds(); } catch { live = null; }
            if (live == null || live.Count == 0 || all.Count <= 1) return (pairing, removed);

            // 谁不在大厅里 = 开打前走了
            bool mainMissing = false;
            for (int i = 0; i < lineup.Length; i++)
            {
                ulong net = pairing[lineup[i]];
                if (net == 0UL) continue;
                if (live.Contains(net)) continue;
                if (i == 0) mainMissing = true;          // B
                else removed.Add(lineup[i]);             // A：那只副 Boss 直接移除
            }
            if (!mainMissing && removed.Count == 0) return (pairing, removed);

            if (mainMissing)
            {
                var present = new List<Player>();
                foreach (var p in all) if (live.Contains(SafeNetId(p))) present.Add(p);

                var keep = new List<string>();
                for (int i = 0; i < lineup.Length; i++)
                {
                    if (i == 0) { keep.Add(lineup[i]); continue; }     // 主 Boss 不移除
                    if (removed.Contains(lineup[i])) continue;
                    keep.Add(lineup[i]);
                }

                // 交集：在场玩家的角色 ∩ keep 里各 Boss 的角色
                var presentRoles = new HashSet<int>();
                foreach (var p in present) { int r = RoleOfPlayer(p); if (r >= 0) presentRoles.Add(r); }
                // 插的一步：从「角色不在交集里」的副 Boss 里按种子挑一只移除
                var cands = new List<int>();
                for (int i = 1; i < keep.Count; i++)
                    if (!presentRoles.Contains(RoleOfBossKey(keep[i]))) cands.Add(i);
                if (cands.Count == 0) for (int i = 1; i < keep.Count; i++) cands.Add(i);   // 兜底
                string? dropped = null;
                if (cands.Count > 0)
                {
                    int rot = StableRotateFor(seed, act, fight, cands.Count);
                    int pick = cands[rot % cands.Count];
                    dropped = keep[pick];
                    removed.Add(keep[pick]);
                    keep.RemoveAt(pick);
                }

                // 再走第 3 / 4 步：同角色贪心 + 剩余轮转（只对在场玩家与剩下的 Boss）
                var preRoles = new List<int>();
                foreach (var p in present) preRoles.Add(RoleOfPlayer(p));
                var keepRoles = new List<int>();
                foreach (var k in keep) keepRoles.Add(RoleOfBossKey(k));
                var re = PairUp(preRoles, keepRoles, seed, act, fight + 1);
                for (int i = 0; i < keep.Count; i++)
                {
                    int pi = i < re.Length ? re[i] : -1;
                    pairing[keep[i]] = pi >= 0 && pi < present.Count ? SafeNetId(present[pi]) : 0UL;
                }
                Logger.Log("[CharBoss] 开打前有玩家离开（主 Boss 的那位）⇒ 按 B 重排：在场玩家 [" +
                           string.Join(",", present.Select(p => $"{SafePlayerName(p)}#{SafeNetId(p)}")) + "] · " +
                           $"剩下的 Boss [{string.Join(",", keep)}] · 按种子移除 [{dropped ?? "<无>"}]");
            }
            else
            {
                Logger.Log("[CharBoss] 开打前有玩家离开（副 Boss 的那位）⇒ 按 A：移除 [" +
                           string.Join(",", removed) + "]，其余人的锁定关系不变");
            }
            return (pairing, removed);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 开打前离开玩家的处理失败（按原样）: " + e.Message);
            return null;
        }
    }

    /// <summary>「这一场要在造怪时跳过哪些 Boss」（就是 <see cref="PlanEntry"/> 的 Removed）。</summary>
    internal static HashSet<string> RemovedBossKeysNow()
    {
        try
        {
            var run = MultiBossPlan.RunStateOrNull();
            var act = run?.Act;
            if (run == null || act == null) return new HashSet<string>(StringComparer.Ordinal);
            int a = Math.Max(0, act.Index);
            int f = Math.Max(0, BossLineups.CurrentFightIndexNow());
            var plan = PlanEntry(a, f);
            return plan?.Removed ?? new HashSet<string>(StringComparer.Ordinal);
        }
        catch { return new HashSet<string>(StringComparer.Ordinal); }
    }

    private static Dictionary<Creature, Player>? ComputeAssignment(ICombatState combat)
    {
        var roster = RosterOf(combat);
        if (roster.Count == 0) return null;

        // 玩家还没到齐（开局几帧 `combat.Players` 逐个填满）⇒ 先不锁定。
        // 各端读的是同一个 `RunState.Players`，所以这道闸门也是各端一致的。
        int declared = -1;
        try { declared = combat.RunState.Players.Count; } catch { declared = -1; }
        if (declared > roster.Count) return null;

        var aliveList = roster.Where(IsAlivePlayer).ToList();
        if (aliveList.Count == 0) return null;

        var bosses = OurBossesSorted(combat);
        if (bosses.Count == 0) return null;

        int rotate = StableRotate(combat, aliveList.Count);
        var load = new Dictionary<Player, int>();
        foreach (var p in aliveList) load[p] = 0;

        var map = new Dictionary<Creature, Player>();
        var orphans = new List<CharBossMonster>();

        // ① ★★★ v0.2.1618（用户 2026-12-24）：「**优先被与自己角色相同的 Boss 锁定**」——
        //   配对改由 `PairUp`（同角色优先 + 剩余按种子轮转）算出来，**Boss 名单取「本场阵容」**
        //   （`BossLineups.LineupNow()`：幕开始定好、只增不减、两端一致），而不是「当前 Enemies 里的下标」——
        //   死掉的 Boss 仍占它那一格 ⇒ 其它 Boss ↔ 玩家的关系一个字都不动（保留 v0.2.990 那条性质）。
        //   阵容拿不到（极端/调试）才退回「场上活着的 Boss」。
        int[]? pairOf = null;                   // 第 i 只（阵容顺序）→ roster 下标（旧规则兜底用）
        var lineupBosses = new List<CharBossMonster>();   // 与阵容一一对应（没上场的填 null）
        var lineupKeys = new List<string>();
        Dictionary<string, ulong>? pairingNet = null;     // 阵容 Key → 玩家 NetId（0 = 没配上）
        HashSet<string>? removedKeys = null;              // 开打前有人离开 ⇒ 被移除（不上场）的 Boss
        try
        {
            var lineup = BossLineups.LineupNow();
            if (lineup != null && lineup.Length > 0 && bosses.Count > 0)
            {
                var byKey = new Dictionary<string, CharBossMonster>(StringComparer.Ordinal);
                foreach (var b in bosses)
                {
                    string? vk = null;
                    try { vk = b?.SpawnVariantKey; } catch { vk = null; }
                    if (string.IsNullOrEmpty(vk)) continue;
                    if (!byKey.ContainsKey(vk!)) byKey[vk!] = b!;
                }
                int act = 0, fight = 0;
                try { act = combat.RunState.CurrentActIndex; } catch { act = 0; }
                try { fight = Math.Max(0, BossLineups.CurrentFightIndexNow()); } catch { fight = 0; }

                // ★ v0.2.1619：配对统一走 `PlanEntry`（同角色优先 + 剩余轮转 + 开打前有人离开的 A/B 处理）
                var plan = PlanEntry(act, fight);
                if (plan != null)
                {
                    pairingNet = plan.Value.Pairing;
                    removedKeys = plan.Value.Removed;
                    foreach (var key in lineup)
                    {
                        lineupKeys.Add(key);
                        lineupBosses.Add(byKey.TryGetValue(key, out var b) ? b : null);
                    }
                    if (_pairLogs++ < 20)
                    {
                        var trace = new List<string>();
                        foreach (var key in lineup)
                        {
                            pairingNet.TryGetValue(key, out ulong nk);
                            string who = nk != 0UL ? $"#{nk}" : "<无>";
                            if (removedKeys != null && removedKeys.Contains(key)) who = "<已移除>";
                            trace.Add($"{key}({BossKeys.CharacterName(RoleOfBossKey(key))})→{who}");
                        }
                        Logger.Log("[CharBoss] 锁定配对（同角色优先 + 剩余轮转）：" +
                                   $"玩家花名册 [{string.Join(",", roster.Select(p => $"{SafePlayerName(p)}#{SafeNetId(p)}"))}] · " +
                                   $"阵容 [{string.Join(",", lineup)}] ⇒ {string.Join(" ", trace)}");
                    }
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 锁定配对（新规则）失败 ⇒ 退回旧的按序号锚点: " + e.Message);
            pairingNet = null;
            lineupBosses.Clear();
            lineupKeys.Clear();
        }

        if (pairingNet != null && lineupBosses.Count == lineupKeys.Count)
        {
            // 新规则：按「阵容 → 玩家 NetId」落表
            for (int i = 0; i < lineupBosses.Count; i++)
            {
                string key = lineupKeys[i];
                if (removedKeys != null && removedKeys.Contains(key)) continue;   // 已移除：不锁任何人
                var b = lineupBosses[i];
                if (b?.Creature == null) continue;            // 没上场 / 已死 ⇒ 不锁人
                if (!b.Creature.IsAlive) continue;
                pairingNet.TryGetValue(key, out ulong net);
                Player? target = null;
                if (net != 0UL)
                {
                    foreach (var p in roster) if (SafeNetId(p) == net) { target = p; break; }
                }
                if (target != null && IsAlivePlayer(target))
                {
                    map[b.Creature] = target;
                    load[target] = load.TryGetValue(target, out int n0) ? n0 + 1 : 1;
                }
                else
                {
                    orphans.Add(b);
                }
            }
        }
        else
        {
            // 旧规则（兜底）：锚点 = 花名册[BossRank % 人数]
            for (int i = 0; i < bosses.Count; i++)
            {
                var b = bosses[i];
                if (b?.Creature == null) continue;
                if (!b.Creature.IsAlive) continue;      // 死掉的 Boss 不锁定任何人

                var anchor = roster[BossRank(combat, b) % roster.Count];
                if (IsAlivePlayer(anchor))
                {
                    map[b.Creature] = anchor;
                    load[anchor] = load.TryGetValue(anchor, out int n) ? n + 1 : 1;
                }
                else
                {
                    orphans.Add(b);
                }
            }
        }

        // ② 孤儿：分给「当前份数最少」的活人；并列时按固定轮转挑（各端一致、SL 不变）
        int k = 0;
        foreach (var b in orphans)
        {
            if (b?.Creature == null) continue;

            int min = load.Values.Min();
            var candidates = aliveList.Where(p => load.TryGetValue(p, out int n) && n == min).ToList();
            if (candidates.Count == 0) continue;

            var pick = candidates[(((k + rotate) % candidates.Count) + candidates.Count) % candidates.Count];
            map[b.Creature] = pick;
            load[pick] = load.TryGetValue(pick, out int m) ? m + 1 : 1;
            k++;
        }

        return map;
    }

    /// <summary>
    /// 「本局种子 + 幕数」算出的固定轮转量（0..n-1）。
    /// 用途：并列时的**等概率**挑人 —— 但同一局同一幕永远算出同一个值，
    /// 所以 SL 前后不变、四个客户端也一致（用户要求：「相同就等概率，但保证 SL 不能随便变」）。
    /// </summary>
    private static int StableRotate(ICombatState combat, int n)
    {
        try
        {
            if (n <= 1) return 0;
            ulong seed = 0;
            try { seed = unchecked((ulong)combat.RunState.Rng.Seed); } catch { seed = 0; }
            int act = 0;
            try { act = combat.RunState.CurrentActIndex; } catch { act = 0; }

            ulong h = unchecked(seed * 6364136223846793005UL + (ulong)(act + 7) * 1442695040888963407UL);
            return (int)(h % (ulong)n);
        }
        catch { return 0; }
    }

    /// <summary>本局花名册：真人玩家按 NetId 升序（**包含已阵亡的** ⇒ 顺序不随死亡变化）。</summary>
    private static List<Player> RosterOf(ICombatState? combat)
        => RealPlayers(combat).OrderBy(p => p.NetId).ToList();

    /// <summary>
    /// 「Boss 花名册」：本场出现过的**我们的 Boss（按怪物 id 排）**，**只增不减**。
    ///
    /// 为什么必须只增不减（用户 2026-10-29：「boss 死亡会刷新锁定，所有玩家对应的 boss 都发生了变化，
    /// 应该只有死亡 boss 对应的玩家失去跟踪锁定」）：
    /// 死掉的 Boss 会从 `CombatState.Enemies` 里消失，若拿「当前 Enemies 的下标」当锚点序号，
    /// 其余 Boss 的下标会整体前移 ⇒ 每个玩家的锁定对象都换人。
    /// 记成「只增不减的花名册」之后，死掉那只仍然占着它那一格（只是不再锁定任何人）。
    /// </summary>
    private static readonly Dictionary<ICombatState, List<string>> BossRosterCache = new();

    /// <summary>这只 Boss 在「本场 Boss 花名册」里的下标（稳定、不随死亡变化）。</summary>
    private static int BossRank(ICombatState combat, CharBossMonster boss)
    {
        try
        {
            var roster = BossRosterOf(combat);
            string entry = SafeEntry(boss);

            int idx = roster.IndexOf(entry);
            if (idx >= 0) return idx;

            roster.Add(entry);
            roster.Sort(StringComparer.Ordinal);
            return Math.Max(0, roster.IndexOf(entry));
        }
        catch { return 0; }
    }

    /// <summary>本场 Boss 花名册（按怪物 id 升序、只增不减）。</summary>
    private static List<string> BossRosterOf(ICombatState combat)
    {
        if (!BossRosterCache.TryGetValue(combat, out var list))
        {
            list = new List<string>();
            BossRosterCache[combat] = list;
        }

        // 把「现在场上还没有记录过的」补进去（第一帧时一次性补齐）
        try
        {
            var enemies = combat.Enemies;
            if (enemies != null)
            {
                bool added = false;
                foreach (var c in enemies)
                {
                    if (c?.Monster is not CharBossMonster b) continue;
                    string entry = SafeEntry(b);
                    if (entry.Length == 0 || list.Contains(entry)) continue;
                    list.Add(entry);
                    added = true;
                }
                if (added) list.Sort(StringComparer.Ordinal);
            }
        }
        catch { /* 忽略 */ }

        if (BossRosterCache.Count > 32) BossRosterCache.Clear();   // 长期同进程反复开局别把字典撑爆
        return list;
    }

    /// <summary>场上我们的 Boss，按**怪物 id** 升序（`rank` 的来源，各端一致）。</summary>
    private static List<CharBossMonster> OurBossesSorted(ICombatState? combat)
    {
        var list = new List<CharBossMonster>();
        try
        {
            var enemies = combat?.Enemies;
            if (enemies != null)
            {
                foreach (var c in enemies)
                {
                    if (c?.Monster is CharBossMonster b) list.Add(b);
                }
            }
            list.Sort((a, b) => string.CompareOrdinal(SafeEntry(a), SafeEntry(b)));
        }
        catch { /* 忽略 */ }
        return list;
    }

    private static bool IsAlivePlayer(Player? p)
    {
        try
        {
            if (p?.Creature == null) return false;
            if (p.Creature.IsAlive) return true;

            // ★ v0.2.1044（多人不同步：崩坠地精小队）：
            //   崩坠换人时 `player.Creature` 会短暂 HP=0（它把「死亡」拦下来，0.5 秒后才把下一只换上来），
            //   这段窗口里**不是真的死了** —— 按「已阵亡」处理会让锁定改派到别人身上，下一秒又改回来，
            //   两端重算的时刻不同 ⇒ 锁定分配表分叉 ⇒ 不同步（用户 2026-12-01 日志实证：
            //   Gremlins 3/16 还活着，却被判成「已阵亡 / 离场」，锁定切给 Hermit，随后又切回）。
            //   判据用崩坠自己的替补席：只要还有活着的替补地精，这个位置就**还算活着**。
            try
            {
                if (Core.DownfallGremlinCompat.IsGremlinPlayerCreature(p.Creature) &&
                    Core.DownfallGremlinCompat.LivingGremlinPets(p) > 0)
                {
                    return true;
                }
            }
            catch { /* 没装崩坠 / 反射失败 ⇒ 按原判据 */ }

            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 这名玩家是不是正处在「崩坠换人的 0.5 秒窗口」里（`Creature` HP=0，但替补席还有人）。
    /// 用途：这段窗口里**不要动锁定图标**（摘了再挂会让 power 列表顺序两端不一致）。
    /// </summary>
    internal static bool InGremlinSwapWindow(Player? p)
    {
        try
        {
            if (p?.Creature == null) return false;
            if (p.Creature.IsAlive) return false;
            return Core.DownfallGremlinCompat.IsGremlinPlayerCreature(p.Creature) &&
                   Core.DownfallGremlinCompat.LivingGremlinPets(p) > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// **只读**地看一眼「这只 Boss 此刻锁着谁」（不分配、不修正、无副作用）。
    ///
    /// 用途：意图显示要按「实时锁定」判断「这一手打不打得到本地玩家」。
    /// 多人局直接返回纯函数的结果（和 `TargetFor` 同一个答案，但不会写 `Locks`）。
    /// </summary>
    internal static Player? PeekLock(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return null;
            if (IsMultiplayerRun(boss)) return PureVictim(boss, boss.CombatState);

            if (!Locks.TryGetValue(boss.Creature, out var p)) return null;
            if (p?.Creature == null || !p.Creature.IsAlive) return null;
            return p;
        }
        catch { return null; }
    }

    /// <summary>某个 Boss 是否「专门针对这个玩家」（特殊效果按人分流时用）。</summary>
    public static bool IsLocked(CharBossMonster boss, Player? player)
    {
        try
        {
            if (boss?.Creature == null || player == null) return false;
            if (player.Creature?.Monster != null) return false;      // Boss 影子 Player 不算玩家

            // ⚠ 多人局：唯一权威是纯函数（`PureVictim`），**不看**本地 `Locks`。
            //
            // 实机诊断包（2026-11-19 四人局，checksum #733，RitsuLib 分歧报告）：
            //   两台机器上各有一份 `LOCK_ON_POWER`，但**挂在不同玩家身上**
            //   （local：1 号位身上有；remote：1 号位没有、2 号位有），
            //   而同一份报告里 HP / 格挡 / 牌堆 / 遗物 / RNG / 意图**全部一致**
            //   ⇒ 联机校验判「不同步」的唯一原因就是这一个图标挂错了人。
            //
            // 根因：图标对账（`ReconcilePowers`）拿 `Locks` 当判定源，而 `Locks` 是**各端本地记账**。
            //   一旦某次挂载发生在「人数/Boss 花名册还没对齐」的瞬间，那个答案就被
            //   `NoteLocked` 记进 `Locks`，之后对账每次都拿它自证清白 ⇒ 错挂的那份**永远纠正不回来**。
            //   改成纯函数（只依赖 NetId 顺序 + 怪物 id 顺序 + 本局种子）之后，
            //   各端必然算出同一个答案 ⇒ 错挂的会被摘掉、该挂的会被补上。
            if (IsMultiplayerRun(boss))
            {
                var pure = PureVictim(boss, boss.CombatState);
                return pure != null && ReferenceEquals(pure, player);
            }

            if (Locks.TryGetValue(boss.Creature, out var p) && ReferenceEquals(p, player)) return true;
            // 单人：没有注册过也认为锁定他（保证单人不依赖注册顺序）
            return RealPlayerCount(boss.CombatState) == 1 &&
                   ReferenceEquals(RealPlayers(boss.CombatState).FirstOrDefault(), player);
        }
        catch { return false; }
    }

    /// <summary>
    /// 当前这场里**锁定这名玩家**的所有我们的 Boss（按怪物 id 稳定排序）。
    ///
    /// 用途：<see cref="Powers.LockOnPower"/> 的说明文字。以前名字只来自那层 Power 自己的
    /// 「谁挂过我」名单，一旦那份名单为空就退化成「一只角色 Boss」（用户 2026-10-29 四人联机截图：
    /// 一个人身上两个锁定图标、悬浮下去都没有 Boss 名）。真相在 `Locks` 里，这里直接按它算。
    /// </summary>
    public static List<CharBossMonster> BossesLocking(Player? player, ICombatState? combat)
    {
        var result = new List<CharBossMonster>();
        try
        {
            if (player?.Creature == null || combat == null) return result;
            foreach (var creature in combat.Enemies)
            {
                if (creature?.Monster is not CharBossMonster boss) continue;
                if (!creature.IsAlive) continue;
                if (IsLocked(boss, player)) result.Add(boss);
            }
            result.Sort((a, b) => string.CompareOrdinal(SafeEntry(a), SafeEntry(b)));
        }
        catch { /* 忽略 */ }
        return result;
    }

    /// <summary>
    /// 给这只 Boss 挑一个锁定对象。规则（用户 2026-10-29 第二次订正后**只有一条**）：**按当前负荷挑人** ——
    /// 活着的玩家按 NetId 排，给「被锁次数最少」的那个，并列取 NetId 最小的。
    /// 既均匀（N 人 M Boss 时天然 round-robin），又是确定的（SL 前后一致），
    /// 而且**不会动已经成立的锁**（那只归 `Rebalance` 管）。
    ///
    /// ⚠ 以前这里算的是 `boss[rank] → players[(rank + offset) % n]`（offset 来自本局种子）。
    /// 那个写法的致命问题：`offset` 依赖**玩家数**，所以只要有人死掉（4→3）整张表就整体平移 ——
    /// 明明没死的锁也被换人（用户 2026-10-29 实测：「3 号位死后 1 号位的 Boss 跑到了 2 号位」）。
    /// </summary>
    private static Player? PickForBoss(CharBossMonster boss, ICombatState combat)
    {
        try
        {
            var alive = RealPlayers(combat)
                        .Where(p => p?.Creature != null && p.Creature.IsAlive)
                        .OrderBy(p => p.NetId)
                        .ToList();
            if (alive.Count == 0) return null;

            // ⚠ 开局前几帧 `combat.Players` 是**逐个填满**的：还没到齐就先不锁定。
            //   否则先被问到的那几只 Boss 会按「当时只有 1 个人」全都挑中他（旧 bug：两只 Boss 撞同一人）。
            //   返回 null 的这段时间里，选靶/图标都退回原版行为，等人都到齐再由 `Rebalance` 统一分配。
            try
            {
                int declared = combat.RunState.Players.Count;
                if (declared > alive.Count) return null;
            }
            catch { /* 读不到人数就不管 */ }

            return PickLeastLockedAmong(alive);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 选锁定玩家失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// <summary>
    /// **玩家阵亡 → 立刻把锁定关系同步到「纯函数」算出来的结果**（用户 2026-10-29）。
    ///
    /// 现在「谁锁谁」是 <see cref="PureVictim"/> 的纯函数结果：花名册（含死者）按 NetId 取模，
    /// 分到的人若已阵亡就交给「还活着的、NetId 最小」的那位。
    /// ⇒ 3 号位死后只有「原本分给 3 号位的那只 Boss」换到 1 号位，A/B/D 一个都不动
    /// （用户口径：「应该是 1 号位同时对自己本来对的和 3 号位对的」）。
    /// 这里只负责**立刻**把 `Locks` 与图标同步过去，不等 4Hz 的慢车道。
    /// </summary>
    public static void ReassignDeadLocks(ICombatState? combat)
    {
        try
        {
            if (combat?.Enemies == null) return;
            if (!IsMultiplayerRun(null)) return;

            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is not CharBossMonster boss) continue;
                if (!c.IsAlive) continue;

                var want = PureVictim(boss, combat);
                if (want == null) continue;

                Locks.TryGetValue(c, out var cur);
                if (ReferenceEquals(cur, want)) continue;

                Locks[c] = want;

                // ★ v0.2.1044：日志措辞别误导 —— 以前不管什么原因改派都写「已阵亡/离场」，
                //   害得排查时以为是死亡判定出错（用户 2026-12-01 的报告就是这么误读的）。
                bool oldAlive = false;
                try { oldAlive = cur?.Creature != null && cur.Creature.IsAlive; } catch { oldAlive = false; }
                string why = cur == null ? "本场分配"
                    : oldAlive ? "按结构性变化改派（旧目标其实还活着）"
                               : "旧目标阵亡/离场";
                Logger.Log($"[CharBoss] 跟踪锁定同步：{SafeEntry(boss)} → {DescribeTarget(want)}（原来锁的 {DescribeTarget(cur)}，{why}）");

                // ★ v0.2.1044：**不要在这里手摘图标**。
                //   以前这里 `DropLockIcon(cur) + ReconcilePowersOnce()` 立刻摘一份再补一份 ⇒
                //   同一秒里摘/挂两次，两端落在不同帧上时 power 列表顺序就不同（用户报告的
                //   「同一帧内摘了又加 ⇒ 校验值不同」）。现在统一交给 4Hz 的权威对账：
                //   它按「结构性指纹」只在结构真变了时动手，且加/删都在同一趟、顺序固定。
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 跟踪锁定同步失败（忽略）: " + e.Message);
        }
    }

    /// <summary>在给定活人里挑「被锁次数最少」的那个（并列按 NetId 升序）。**只给单人/兜底用**。</summary>
    private static Player? PickLeastLockedAmong(List<Player> alive)
    {
        try
        {
            if (alive.Count == 0) return null;
            var counts = new Dictionary<Player, int>();
            foreach (var p in alive) counts[p] = 0;
            foreach (var kv in Locks)
            {
                if (kv.Value == null) continue;
                if (counts.ContainsKey(kv.Value)) counts[kv.Value]++;
            }
            int min = counts.Values.Min();
            return alive.FirstOrDefault(p => counts.TryGetValue(p, out int n) && n == min);
        }
        catch { return alive.FirstOrDefault(); }
    }


    /// <summary>
    /// 日志里描述一名玩家：`<角色类名>/NetId=N`。
    /// **必须带 NetId** —— 远端玩家的昵称在本机经常是 `[unknown]`，而四个实例又写同一个 `mod_log.txt`，
    /// 不带 NetId 根本分不清「打的是 1 号位还是 2 号位」（用户 2026-10-29 实测要核对这个）。
    /// </summary>
    internal static string DescribeTarget(Player? player)
    {
        try
        {
            if (player == null) return "？";
            string who = player.Character?.GetType().Name ?? "?";
            string netId = "?";
            try { netId = player.NetId.ToString(); } catch { netId = "?"; }
            return $"{who}/NetId={netId}";
        }
        catch { return "？"; }
    }
    /// <summary>把「对账」包一层节流外的直调（改派时立刻用一次）。</summary>
    private static void ReconcilePowersOnce(ICombatState? combat)
    {
        try { ReconcilePowers(combat); } catch { /* 忽略 */ }
    }

    /// <summary>被锁定次数最少的活着的玩家（并列按 NetId 升序）。保留给「按负荷挑人」的旧路径。</summary>
    private static Player? PickLeastLocked(Creature bossCreature, IReadOnlyList<Player> players)
    {
        var alive = players.Where(p => p?.Creature != null && p.Creature.IsAlive)
                           .Where(p => p.Creature.Monster == null)       // ⚠ 排除 Boss 影子 Player
                           .OrderBy(p => p.NetId)                        // 稳定顺序（SL 后也一致）
                           .ToList();
        if (alive.Count == 0) return null;

        // 每只 Boss 各占一个锁定；统计每个玩家被几只 Boss 锁着
        var counts = new Dictionary<Player, int>();
        foreach (var p in alive) counts[p] = 0;
        foreach (var kv in Locks)
        {
            if (ReferenceEquals(kv.Key, bossCreature)) continue;             // 自己那只不算
            if (kv.Value == null || !counts.ContainsKey(kv.Value)) continue;
            counts[kv.Value]++;
        }

        int min = counts.Values.Min();
        return alive.FirstOrDefault(p => counts.TryGetValue(p, out int n) && n == min);
    }

    // ───────────────────────────── 记录 / 清理 ─────────────────────────────

    /// <summary>已经为哪一场战斗做过「清理旧跟踪锁定」（一场只做一次，见方法注释）。</summary>
    private static object? _cleanedFight;

    /// <summary>
    /// 新战斗开始（每只 Boss 生成时调一次，双方都会各跑一遍）：
    /// 把**跨战斗残留**的「跟踪锁定」清干净 —— 名单清空、层数归零、图标摘掉。
    ///
    /// 为什么必须做：这层 Power 会留在玩家身上跨战斗，而它的**层数＝锁定者数量**是联机校验的一部分。
    /// 两边的历史场次不同 ⇒ 层数不同（实机诊断包：local LOCK_ON_POWER:6 / remote:4）
    /// ⇒ 直接报「多人数据不同步」并掉线（2026-10-22 实测）。
    /// </summary>
    public static void CleanupStaleForNewFight(CharBossMonster boss)
    {
        try
        {
            // ⚠ 一场战斗只清一次（用户 2026-10-29 日志里的浪费：`实例 #1 创建` → 立刻
            //   `新战斗：把 … 旧「跟踪锁定」摘掉了` → 又 `实例 #4 创建`）。
            //   它原本每只 Boss 生成时都跑一次（4 只 Boss = 同一秒跑 4 次），
            //   而那时**本场刚挂上的图标**也会被当成「旧图标」摘掉 ⇒ 加一份、删一份地来回折腾。
            //   现在用「当前战斗状态对象」做门闩：一场只清一次，而且清完由 `ReconcilePowers` 统一重建。
            object? fightKey = null;
            try { fightKey = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState(); }
            catch { fightKey = null; }
            if (fightKey != null && ReferenceEquals(fightKey, _cleanedFight)) return;
            _cleanedFight = fightKey;

            // 注册表本来就该是干净的（生物实例每场都是新的），顺手清一次防残留
            Locks.Clear();
            Recorded.Clear();
            // ⚠ 这里**不清**图标的本地记账：`CleanupStaleForNewFight` 每只 Boss 生成时都会跑
            //   （4 只 Boss = 同一秒跑 4 次），清掉「本场已经挂过几次」就会把上限作废 ⇒
            //   v0.2.145 里 `#1~#4` 之后又冒出 `#5~#7` 就是这么来的。
            //   只有 `Reset()`（战斗结束）才清。

            foreach (var p in RealPlayers(boss?.CombatState))
            {
                if (p?.Creature == null) continue;

                // 一 Boss 一份 ⇒ 一个人身上可能有好几份，全部摘掉（每场重新挂）
                var olds = new List<Powers.LockOnPower>();
                foreach (var slot in p.Creature.Powers)
                {
                    if (slot is Powers.LockOnPower lp) olds.Add(lp);
                }
                if (olds.Count == 0) continue;

                foreach (var power in olds) RemovePower(power);
                Logger.Log($"[CharBoss] 新战斗：把 {p.Character?.GetType().Name} 身上的旧「跟踪锁定」摘掉了" +
                           $"（{olds.Count} 份）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 清理旧跟踪锁定失败: " + e.Message);
        }
    }

    /// <summary><see cref="Powers.LockOnPower"/> 挂上时回报的锁定关系。</summary>
    internal static void NoteLocked(Creature playerCreature, Creature? bossCreature)
    {
        try
        {
            if (playerCreature == null || bossCreature == null) return;

            // ⚠ 多人局：谁锁谁**只由纯函数决定**，挂载不许反过来改判定。
            //
            // 「图标已经挂上去了」不等于「这个人是纯函数算出来的那位」—— 挂载可能发生在
            // 人数/Boss 花名册尚未对齐的瞬间。以前这里直接 `Locks[boss] = 他`，等于让
            // 一次错挂永久生效（见 `IsLocked` 里 2026-11-19 诊断包的注释）。
            // 现在只在对不上时打一行日志，判定一律走纯函数。
            if (IsMultiplayerRun(null))
            {
                if (bossCreature.Monster is CharBossMonster boss)
                {
                    var pure = PureVictim(boss, playerCreature.CombatState);
                    if (pure != null && !ReferenceEquals(pure, playerCreature.Player))
                    {
                        Logger.Log($"[CharBoss] 跟踪锁定图标：{DescribeTarget(playerCreature.Player)} 身上的" +
                                   $"「{SafeCreatureEntry(bossCreature)}」图标与纯函数结论" +
                                   $"（应为 {DescribeTarget(pure)}）不一致 ⇒ 交给 4Hz 对账摘掉");
                    }
                }
                return;
            }

            Locks[bossCreature] = playerCreature.Player!;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>给「锁定这个 Boss 的玩家」挂上 <see cref="Powers.LockOnPower"/>（幂等）。</summary>
    public static void EnsurePower(CharBossMonster boss)
    {
        try
        {
            var bossCreature = boss?.Creature;
            if (bossCreature == null) return;

            var victim = TargetFor(boss);
            if (victim?.Creature == null) return;

            // ① 先把历史/并发留下的重复锁定层扫掉（幂等）。
            SweepDuplicateLockPowers(boss.CombatState);

            // 用「玩家引用 + Boss 引用」做去重键（Creature 没有 Id 属性）
            var key = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(victim),
                       System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(boss));
            if (!Recorded.Add(key)) return;

            // ② 图标的挂载**只走权威对账**（ReconcilePowers）—— 以前这里直接
            //    `_ = ApplyLockPowerAsync(...)`，多只 Boss 并发进来会各建一份 ⇒
            //    同一名玩家身上两个锁定图标（用户 2026-10-29 四人局）。
            bool multiplayerRun = IsMultiplayerRun(boss);
            int aliveCount = RealPlayerCount(boss.CombatState);
            if (multiplayerRun) ReconcilePowers(boss.CombatState);
            SubscribeDeath(victim);

            Logger.Log($"[CharBoss] 跟踪锁定：{boss.Def.Key} → {victim.Character?.GetType().Name}" +
                       $"（多人局={multiplayerRun}，存活 {aliveCount} 人" +
                       $"{(multiplayerRun ? string.Empty : "，单人仅内部选靶")}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 跟踪锁定挂载失败: " + e.Message);
        }
    }

    /// <summary>
    /// <summary>
    /// **权威对账**（用户 2026-10-29 定稿：一个 Boss 一份图标，要像「坚韧之环 / 炸弹」那样能共存）。
    ///
    /// 数据模型：玩家的状态栏上，**每只锁定他的 Boss 各一份 `LockOnPower`**
    /// （`PowerInstanceType.InstancedPerApplier`，见 `Powers/LockOnPower.cs` 类注释）。
    /// 所以这里做的是**集合对账**：
    ///   · `wanted` = 注册表里此刻锁定他的、还活着的我们的 Boss；
    ///   · `byBoss` = 他身上现有实例，按**施加者**（= 哪只 Boss）分组；
    ///   · 不在 `wanted` 里的、施加者丢失的、以及同一只 Boss 的多余副本 → 摘掉；
    ///   · `wanted` 里有但没有实例的 → 补挂一份（同一只 Boss 的 Apply 只会合并到它自己那份，
    ///     因为 `InstancedPerApplier` 的 `FindExistingInstanceForStacking` 是按 applier 找的）。
    ///
    /// 为什么每帧（4Hz）对账而不是只在 Apply 时挂：`PowerCmd.Apply` 是异步走动作队列的，
    /// 两只 Boss 同一帧进来会各自建一份（对不上账），而且游戏自己还会摘掉我们挂的 power
    /// （v0.2.145 探针实证）。对账把它拉回「注册表说该有几个就有几个」。
    /// </summary>
    public static void ReconcilePowers(ICombatState? combat)
    {
        try
        {
            if (combat == null) return;
            if (!IsMultiplayerRun(null)) return;          // 单人：不挂图标（零回归）

            // ⚠ 纯函数此刻算不出答案（开局几帧 `combat.Players` 还没填满、或 Boss 花名册还没齐）
            //   ⇒ 这一帧**既不补也不摘**。以前照旧对账会在这段时间把图标全摘掉、
            //   人齐了再一份份补回来（既费 `MaxIconAppliesPerPlayer` 的次数，也会让两端
            //   在「谁身上有几份」上短暂错开）。等纯函数有答案了再动。
            if (AssignmentOf(combat) == null) return;

            // ★ v0.2.1044（多人不同步）：**崩坠换人窗口里一帧都不动图标**。
            //   这段窗口里 `player.Creature` 是「HP=0 但马上复活」，如果照常对账就会把
            //   这只 Boss 的 LOCK_ON 摘掉、下一帧再挂回去 —— 摘/挂是两次独立的 power 变更，
            //   而两端落在不同帧上 ⇒ 玩家的 power 列表顺序不同 ⇒ 校验值不同（用户报告里的
            //   「同一帧内摘了又加 ⇒ 列表顺序变了」）。这里直接跳过，等换完人再对账。
            try
            {
                foreach (var p in RealPlayers(combat))
                {
                    if (!InGremlinSwapWindow(p)) continue;
                    if (_lastIconState != "<swap>")
                    {
                        _lastIconState = "<swap>";
                        Logger.Log("[CharBoss] 锁定图标巡检：有玩家正在崩坠换人窗口里（HP=0 但替补还在）" +
                                   "⇒ 本次对账跳过，不动任何图标");
                    }
                    return;
                }
            }
            catch { /* 忽略 */ }

            var state = new List<string>();

            Player? me = null;
            try { me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat); }
            catch { me = null; }

            foreach (var player in RealPlayers(combat))
            {
                var creature = player?.Creature;
                if (creature == null) continue;

                // ① 注册表说「现在该有哪几只 Boss 锁着他」
                var wanted = new List<Creature>();
                foreach (var c in combat.Enemies)
                {
                    if (c?.Monster is not CharBossMonster b) continue;
                    if (!c.IsAlive) continue;
                    if (IsLocked(b, player)) wanted.Add(c);
                }
                wanted.Sort((a, b) => string.CompareOrdinal(SafeCreatureEntry(a), SafeCreatureEntry(b)));

                // ② 他身上的实例，按施加者分组
                var byBoss = new Dictionary<Creature, List<Powers.LockOnPower>>();
                var stray = new List<Powers.LockOnPower>();
                foreach (var slot in creature.Powers)
                {
                    if (slot is not Powers.LockOnPower lp) continue;
                    Creature? applier = null;
                    try { applier = lp.Applier; } catch { applier = null; }
                    if (applier?.Monster is CharBossMonster)
                    {
                        if (!byBoss.TryGetValue(applier, out var list))
                        {
                            list = new List<Powers.LockOnPower>();
                            byBoss[applier] = list;
                        }
                        list.Add(lp);
                    }
                    else
                    {
                        stray.Add(lp);      // 施加者不是我们的 Boss（旧存档 / 跨场残留）
                    }
                }

                // 巡检日志：`<玩家>=实例数/应有数`
                state.Add($"{player!.Character?.GetType().Name}{(ReferenceEquals(player, me) ? "(本机)" : string.Empty)}" +
                          $"={byBoss.Count}/{wanted.Count}");

                // ③ 摘掉不该有的
                foreach (var kv in byBoss)
                {
                    if (!wanted.Contains(kv.Key))
                    {
                        foreach (var p in kv.Value)
                        {
                            Logger.Log($"[CharBoss] 跟踪锁定图标：{player.Character?.GetType().Name} 身上的 " +
                                       $"{SafeCreatureEntry(kv.Key)} 已经不再锁定他 → 摘掉这一个图标");
                            RemovePower(p);
                        }
                        continue;
                    }
                    for (int i = 1; i < kv.Value.Count; i++)
                    {
                        Logger.Log($"[CharBoss] 跟踪锁定图标：{player.Character?.GetType().Name} 身上 " +
                                   $"{SafeCreatureEntry(kv.Key)} 的图标有 {kv.Value.Count} 份（并发/历史遗留）" +
                                   "⇒ 摘掉多余的，每只 Boss 只留一份");
                        RemovePower(kv.Value[i]);
                    }
                }
                foreach (var p in stray)
                {
                    Logger.Log($"[CharBoss] 跟踪锁定图标：{player.Character?.GetType().Name} 身上有一份" +
                               "没有施加者的旧锁定（跨场残留）→ 摘掉");
                    RemovePower(p);
                }

                // ④ 补上没有的：每只该锁他的 Boss 各一份
                // ⚠ 阵亡的玩家不再补图标（锁本身应该已经被 `ReassignDeadLocks` 改派走了；
                //   万一还没改派，也不要往尸体上挂新图标）。
                bool victimAlive = creature.IsAlive;
                foreach (var bossCreature in wanted)
                {
                    if (byBoss.TryGetValue(bossCreature, out var have) && have.Count > 0) continue;
                    if (!victimAlive) continue;
                    TryApplyLockIcon(player!, bossCreature);
                }
            }

            var text = string.Join(" | ", state);
            if (text != _lastIconState)
            {
                _lastIconState = text;
                Logger.Log($"[CharBoss] 锁定图标巡检（每名玩家：实例数/应有数）：{text}");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 锁定图标对账失败（忽略）: " + e.Message);
        }
    }

    private static void RemovePower(Powers.LockOnPower? power)
    {
        try { if (power != null) _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Remove(power); }
        catch { /* 忽略 */ }
    }

    /// <summary>正在挂图标的 (玩家, Boss) 组合（→ 发起挂载的帧号；600 帧后过期重试）。</summary>
    private static readonly Dictionary<(int player, int boss), int> _applying = new();

    /// <summary>
    /// 同一名玩家身上、同一只 Boss 的图标最多补挂几次。
    ///
    /// v0.2.148 起「屏幕上多出一个图标」的主要成因（残留 UI 节点）已经在渲染层根治
    /// （`Patches/PowerIconNodeReconcile`），所以这里不再需要靠「少挂」来掩盖问题；
    /// 留一个宽松上限只是防「游戏每帧都摘」时变成死循环。
    /// </summary>
    private const int MaxIconAppliesPerPlayer = 8;

    /// <summary>本场每个 (玩家, Boss) 已经挂过几次图标。</summary>
    private static readonly Dictionary<(int player, int boss), int> _createdCount = new();

    private static int Now()
    {
        try { return (int)Godot.Engine.GetFramesDrawn(); }
        catch { return 0; }
    }

    /// <summary>上次对账的帧号（节流用）。</summary>
    private static int _lastReconcileFrame = -100;

    /// <summary>上次印出来的「每人几个锁定图标」（变化时才打日志）。</summary>
    private static string _lastIconState = string.Empty;

    /// <summary>给这名玩家补挂一张「某只 Boss 锁定他」的图标（幂等：同一 (玩家,Boss) 600 帧内只发起一次）。</summary>
    private static void TryApplyLockIcon(Player victim, Creature bossCreature)
    {
        try
        {
            var creature = victim?.Creature;
            if (creature == null || bossCreature == null) return;

            var key = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(creature),
                       System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bossCreature));

            _createdCount.TryGetValue(key, out int made);
            if (made >= MaxIconAppliesPerPlayer) return;

            int frame = Now();
            if (_applying.TryGetValue(key, out int startedAt) && frame - startedAt <= 600) return;

            _applying[key] = frame;
            _createdCount[key] = made + 1;
            _ = ApplyLockIconAsync(victim, bossCreature, key);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 跟踪锁定：发起挂图标失败: " + e.Message);
        }
    }

    /// <summary>
    /// 挂一份图标。**applier 必须传这只 Boss 的生物** —— `InstancedPerApplier` 就是靠它
    /// 判断「同一只 Boss 是否已经有一份」，也是悬浮文案里「谁盯上了你」的来源。
    /// </summary>
    private static async System.Threading.Tasks.Task ApplyLockIconAsync(
        Player victim, Creature bossCreature, (int player, int boss) key)
    {
        try
        {
            var creature = victim?.Creature;
            if (creature == null) return;
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            var power = await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<Powers.LockOnPower>(
                ctx, creature, 1m, bossCreature, null, false);
            _applying.Remove(key);
            if (power == null) return;
            Logger.Log($"[CharBoss] 跟踪锁定图标：{victim!.Character?.GetType().Name} 挂了 1 个锁定图标" +
                       $"（{SafeCreatureEntry(bossCreature)} 锁定他；同类图标可以共存）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 跟踪锁定：挂图标失败: " + e.Message);
            _applying.Remove(key);      // 失败就立刻放开，下一帧重试
        }
    }

    private static string SafeCreatureEntry(Creature? creature)
    {
        try { return creature?.Monster?.Id.Entry ?? creature?.Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 这一局**本身**是不是多人局（与「现在还剩几个活人」无关）—— 读 `RunState.Players`，
    /// 一个玩家死了它仍然是 2。单人局恒为 false ⇒ 场上不加锁定图标（用户要求零回归）。
    /// </summary>
    private static bool IsMultiplayerRun(CharBossMonster? boss)
    {
        try
        {
            return MultiBossPlan.WantsSecondBoss(out int players) && players >= 2;
        }
        catch { return false; }
    }

    /// <summary>
    /// 玩家死亡 → 手动把他的锁全部作废（设计 §阶段 1 第 5 条）。
    /// 每个玩家生物只订阅一次；`TargetFor` 里还有一道「锁的人已死就重分」的兜底，
    /// 所以就算这里没赶上（例如读档），下次选靶也会自愈。
    /// </summary>
    private static readonly HashSet<int> DeathSubscribed = new();

    private static void SubscribeDeath(Player? player)
    {
        try
        {
            var creature = player?.Creature;
            if (creature == null) return;
            if (!DeathSubscribed.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(creature))) return;
            creature.Died += _ => OnPlayerDied(player);
        }
        catch { /* 忽略 */ }
    }


    /// <summary>
    /// **扫掉同一只 Boss 的多余图标**（一 Boss 一份是设计，多出来的才是并发/历史遗留）。
    ///
    /// 为什么需要单独扫一遍：`PowerCmd.Apply` 是走动作队列的，**返回时那份 Power 还不一定已经进
    /// `creature.Powers`**，所以「Apply 完立刻查重复」会漏；而同一个 (玩家, Boss) 组合被并发发起两次时
    /// `InstancedPerApplier` 的合并判定也可能扑空 ⇒ 同一只 Boss 出现两份图标。
    /// 这里在每个 Boss 每回合的 <see cref="EnsurePower"/> 开头扫一次（幂等）。
    ///
    /// ⚠ 只摘「同一只 Boss 的副本」—— **不同 Boss 的图标要共存**（用户 2026-10-29 定稿）。
    /// </summary>
    private static void SweepDuplicateLockPowers(ICombatState? combat)
    {
        try
        {
            if (combat == null) return;
            foreach (var player in RealPlayers(combat))
            {
                var creature = player?.Creature;
                if (creature == null) continue;

                var byBoss = new Dictionary<Creature, List<Powers.LockOnPower>>();
                foreach (var slot in creature.Powers)
                {
                    if (slot is not Powers.LockOnPower lp) continue;
                    Creature? applier = null;
                    try { applier = lp.Applier; } catch { applier = null; }
                    if (applier == null) continue;         // 无施加者的交给 ReconcilePowers 处理
                    if (!byBoss.TryGetValue(applier, out var list))
                    {
                        list = new List<Powers.LockOnPower>();
                        byBoss[applier] = list;
                    }
                    list.Add(lp);
                }

                foreach (var kv in byBoss)
                {
                    if (kv.Value.Count <= 1) continue;
                    for (int i = 1; i < kv.Value.Count; i++)
                    {
                        Logger.Log($"[CharBoss] 跟踪锁定：{player.Character?.GetType().Name} 身上 " +
                                   $"{SafeCreatureEntry(kv.Key)} 的图标有 {kv.Value.Count} 份" +
                                   "（并发/历史遗留）⇒ 摘掉多余的，每只 Boss 只留一份");
                        RemovePower(kv.Value[i]);
                    }
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 清理重复锁定层失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 把「N 只 Boss 分给 N 个玩家」做一次均衡（用户设计：每只 Boss 锁一个玩家、尽量各锁一个）。
    ///
    /// 为什么需要单独一步：每只 Boss 是在自己回合里各自 <see cref="TargetFor"/> 选人的，
    /// 若两只都在「还没别人锁」的时刻选，就可能都挑中同一个玩家（另一人没人打）。
    /// 这里在每帧便宜地检查一次：只处理「没锁 / 锁的人已死」的 Boss；若负荷不均匀（max−min &gt; 1）
    /// 再把它们按稳定顺序重新轮着分。单人（1 只 Boss / 1 个玩家）时什么都不做。
    /// </summary>
    public static void Rebalance(System.Collections.Generic.IReadOnlyList<CharBossMonster> bosses)
    {
        try
        {
            if (bosses == null || bosses.Count < 2) return;

            var combat = bosses[0]?.CombatState;
            if (combat == null) return;
            // ⚠ 「是不是多人局」用 RunState 的人数判，**不能用活着的真人玩家数** ——
            //   一个玩家死掉之后存活只剩 1 人，按它判就会直接早退，
            //   于是「玩家死 → 那只 Boss 改锁存活玩家」这一步永远不发生（用户实测）。
            if (!IsMultiplayerRun(bosses[0])) return;

            // ① 分配：**纯函数**（见 PureVictim）—— 各端算出来的答案必然一致。
            //    这里只把结果同步进 `Locks`（缓存的用途仅限日志/图标；选靶与显示都走纯函数）。
            //    ⚠ 不要在这里「按当前负荷挑人」：那依赖各端已经攒下的 `Locks` 内容，
            //      各端一分叉就会出现「我这台显示 0 伤害、他那台真打我 10」（用户 2026-10-29 实测）。
            var sorted = StableBossOrder(bosses);
            if (sorted.Count == 0) return;

            bool changed = false;
            foreach (var boss in sorted)
            {
                if (boss?.Creature == null) continue;

                var want = PureVictim(boss, combat);
                if (want == null) continue;                 // 玩家还没到齐 ⇒ 各端都先不锁

                bool hasLock = Locks.TryGetValue(boss.Creature, out var current);
                if (hasLock && ReferenceEquals(current, want)) continue;

                Locks[boss.Creature] = want;
                changed = true;
                Logger.Log($"[CharBoss] 跟踪锁定：{SafeEntry(boss)} → {DescribeTarget(want)}" +
                           (hasLock
                               ? $"（原来锁的 {DescribeTarget(current)} 已阵亡/离场）"
                               : "（本场分配）") +
                           $"（花名册 {RosterOf(combat).Count} 人 / {sorted.Count} 只 Boss，NetId 顺序取模）");
            }

            if (changed)
            {
                // 把整张表打一遍 —— 站位/行动次序对不上时用它核对「谁被谁盯上」
                var table = new List<string>();
                foreach (var boss in sorted)
                {
                    if (boss?.Creature == null) continue;
                    table.Add($"{SafeEntry(boss)}→{DescribeTarget(PureVictim(boss, combat))}");
                }
                Logger.Log($"[CharBoss] 跟踪锁定分配表（{RosterOf(combat).Count} 人 / {sorted.Count} 只）：" +
                           string.Join(" | ", table));
            }

            // 校准完立即按注册表把图标重建一遍（唯一入口，见 ReconcilePowers）
            ReconcilePowers(combat);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 跟踪锁定再平衡失败: " + e.Message);
        }
    }

    /// <summary>
    /// Boss 的**稳定**顺序（按怪物 id 排）—— 不能用 `RuntimeHelpers.GetHashCode`：
    /// 那个值每次运行/SL 后都可能变，锁定分配就会跟着变（用户实测：SL 后锁定关系变了）。
    /// </summary>
    private static List<CharBossMonster> StableBossOrder(System.Collections.Generic.IReadOnlyList<CharBossMonster> bosses)
    {
        var list = new List<CharBossMonster>();
        try
        {
            foreach (var b in bosses)
            {
                if (b?.Creature != null) list.Add(b);
            }
            list.Sort((a, b) => string.CompareOrdinal(SafeEntry(a), SafeEntry(b)));
        }
        catch { /* 忽略 */ }
        return list;
    }

    private static string SafeEntry(CharBossMonster? boss)
    {
        try { return boss?.Id.Entry ?? string.Empty; } catch { return string.Empty; }
    }

    /// <summary>
    /// 每帧兜底：扫一遍注册表，**主人已经死了的锁**直接清掉（并把玩家身上那层状态摘掉）。
    ///
    /// 为什么需要：<see cref="OnBossDied"/> 只对「当前遍历到的」Boss 生效，而遍历用的
    /// `AllBosses` 是从面板 Boss + `CombatState.Enemies` 来的 —— 死掉的 Boss 可能已经从
    /// Enemies 里消失、面板又显示的是另一只，于是「被打死的那只的锁」永远清不掉
    /// （用户实测：秒杀储君后身上的跟踪锁定还在）。
    /// </summary>
    public static void PurgeDeadBosses()
    {
        try
        {
            if (Locks.Count == 0) return;
            foreach (var key in Locks.Keys.ToList())
            {
                // 死掉的、或者**已经不属于任何一场战斗**（SL / 换房间后残留的旧实例）都清掉
                bool stale;
                try
                {
                    stale = key == null || key.IsDead || !key.IsAlive || key.CombatState == null;
                }
                catch { stale = true; }
                if (!stale) continue;

                if (Locks.TryGetValue(key, out var victim))
                {
                    Locks.Remove(key);
                    DropLockIcon(victim, key, "锁定它的 Boss 已死亡");
                }
                else
                {
                    Locks.Remove(key);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 清理已死 Boss 的锁定失败: " + e.Message);
        }
    }

    /// <summary>Boss 死亡 → 移除它的锁定，并把玩家身上那层「跟踪锁定」状态摘掉（否则图标会残留）。</summary>
    public static void OnBossDied(CharBossMonster? boss)
    {
        try
        {
            var bossCreature = boss?.Creature;
            if (bossCreature == null) return;
            if (!Locks.TryGetValue(bossCreature, out var victim))
            {
                Locks.Remove(bossCreature);
                return;
            }
            Locks.Remove(bossCreature);

            // 摘掉残留的状态图标（**只摘这一只**；同一名玩家身上可能还挂着别的 Boss 的锁定）
            DropLockIcon(victim, bossCreature, $"{boss.Def.Key} 已倒下");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 摘掉这名玩家身上**属于这只 Boss** 的那一份 <see cref="Powers.LockOnPower"/>
    /// （一 Boss 一份 ⇒ 别人那份不动，图标继续共存）。
    /// </summary>
    private static void DropLockIcon(Player? victim, Creature? bossCreature, string why)
    {
        try
        {
            var creature = victim?.Creature;
            if (creature == null || bossCreature == null) return;

            int dropped = 0, others = 0;
            var targets = new List<Powers.LockOnPower>();
            foreach (var slot in creature.Powers)
            {
                if (slot is not Powers.LockOnPower lp) continue;
                Creature? applier = null;
                try { applier = lp.Applier; } catch { applier = null; }
                if (ReferenceEquals(applier, bossCreature)) targets.Add(lp);
                else others++;
            }

            foreach (var power in targets)
            {
                RemovePower(power);
                dropped++;
            }

            if (dropped > 0)
            {
                Logger.Log($"[CharBoss] 跟踪锁定解除（{why}）：摘掉 {SafeCreatureEntry(bossCreature)} 那份图标，" +
                           $"玩家身上还剩 {others} 只 Boss 锁定");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 摘除锁定图标失败: " + e.Message);
        }
    }

    /// <summary>玩家死亡 → 他身上的锁全部作废，并**立刻**改派给还活着的玩家（不等下一帧）。</summary>
    public static void OnPlayerDied(Player? player)
    {
        try
        {
            if (player == null) return;
            var stale = Locks.Where(kv => ReferenceEquals(kv.Value, player)).Select(kv => kv.Key).ToList();
            foreach (var key in stale) Locks.Remove(key);

            // ⚠ 只删不补 = 「死人还挂着锁、活人没人管」（用户 2026-10-29 实测就是这个现象）。
            //   这里立刻按「被锁次数最少的活人」补齐，并顺手把图标搬过去。
            var combat = player.Creature?.CombatState;
            if (combat != null) ReassignDeadLocks(combat);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>新一场战斗开始：清空注册表（生物实例换了，旧键无意义）。</summary>
    public static void Reset()
    {
        Locks.Clear();
        Recorded.Clear();
        _cleanedFight = null;      // 下一场重新允许「清理旧图标」一次
        // 本场「Boss 花名册」也要清（它按 CombatState 缓存，下一场是新的 CombatState；
        // 这里顺手清掉，避免长期同进程反复开局时越攒越多）
        try { BossRosterCache.Clear(); } catch { /* 忽略 */ }
        ClearIconBookkeeping();
    }

    /// <summary>
    /// 清掉「图标的本地记账」（本场已建过 / 正在建 / 上次巡检文本）。
    /// 跨场必须清：`RuntimeHelpers.GetHashCode` 会被新生物复用，
    /// 不清的话上一场的「已建过」会挡住这一场的创建。
    /// </summary>
    private static void ClearIconBookkeeping()
    {
        try
        {
            _createdCount.Clear();
            _applying.Clear();
            _lastIconState = string.Empty;
        }
        catch { /* 忽略 */ }
    }
}
