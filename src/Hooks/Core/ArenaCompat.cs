using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗兽场（`mvm` / Colosseum）怪物互殴模式**的判定。
///
/// 用户 2026-12-07 要求：「AB 都做，但 B 不简化意图，不用原版模式，仍使用卡牌意图，
/// 与平时玩家在战斗中遇到的应该完全相同，不应该有删减。不要影响正常模式」。
///
/// ============================ v0.2.1116：**判据重写** ============================
/// 旧实现是 `BossLockOn.RealPlayerCount(combat) == 0`，而那个方法**结构上永远返回 ≥1**：
/// <code>
/// public static int RealPlayerCount(ICombatState? combat)
/// {
///     int n = RealPlayers(combat).Count;
///     return n &gt; 0 ? n : 1;        // ← 「拿不到按 1 算」
/// }
/// </code>
/// ⇒ <see cref="NoRealPlayers"/> **在数学上不可能为 true** ⇒ 下面列的三处竞技场分支
/// （目标解析 / 特殊效果框 / 飞出牌动画）从 v0.2.1114 到 v0.2.1115 **一次都没生效过**，
/// 连 v0.2.1115 埋的「竞技场阵营：」诊断行也打不出来。
/// 日志实证（v0.2.1115，16:55–16:57 那局 红蓝观 vs 塔罗愚）：
/// <code>
/// 准备回合重建：真人第 1 回合 → 她第 1 回合     ← 第 1 回合正常
/// PLAY WATCHER_RUSHDOWN … -> 红蓝观(side=Enemy) ← 目标仍是她自己（兜底没跑）
/// ⚠ 战斗 12 秒没有任何推进 … 停在「回合收尾完成(第1回合)」
/// </code>
/// 而且日志里确实**没有任何**「竞技场模式：…」/「竞技场阵营：…」行。
///
/// 另外，**「本场真人玩家数 == 0」这个前提本身也被日志否掉了**：
/// <code>
/// 玩家侧快照（她第 1 回合出手前）：P#101309(真人玩家) hp=56/70 格挡=0 powers=[STRENGTH_POWER:1]
/// </code>
/// 竞技场里真人玩家的**生物一直都在**（血 56/70），只是从不行动（斗兽场替他自动结束回合）。
/// 所以判据改成**斗兽场自己的模式开关** —— 它只在「怪物互殴」时把 `AutoMode` 打开：
/// <list type="bullet">
/// <item>`Test.Scripts.Patches.FirstTurnArrowButtonsPatch.AutoMode == true`（它的自动回合总闸，见
///   `MonsterVsMonsterOrchestratorPatch.OnTurnStarted` / `MonsterPersonalBlock_TakeTurnPatch`）；</item>
/// <item>且本场 `Enemies` 里**至少两只怪**（互殴才可能 ≥2；正常对局我们一档只有一只 Boss，多 Boss 除外）；</item>
/// <item>且装了斗兽场（<see cref="ColosseumCompat.Installed"/>）。</item>
/// </list>
/// **正常对局里 AutoMode 恒为 false ⇒ 下面三处分支永远不走，行为零变化。**
///
/// == 反编译确认的竞技场模型（v1.0.1 / 0.114）==
/// 斗兽场把**两侧都放进 `CombatState._enemies`**（`Side` 都是 `CombatSide.Enemy`），
/// 用 `MirrorStartCombatInternalPatch.ClonedCreatureIds`（克隆方 / 原版方）区分阵营，
/// 回合靠它自己的 `TakeMonsterTurnWithPersonalBlock` + `IsCombatEnding` ping 交替推进。
/// ⇒ 「对面阵营」在竞技场里根本不存在，所以 <see cref="BossPlanner.ChooseTarget"/> 必须靠
/// <see cref="OpponentOf"/> 从**同场另一只怪**里挑目标（否则她只会打自己）。
/// </summary>
internal static class ArenaCompat
{
    /// <summary>缓存（**只缓存"是"**，见下面的注释）。</summary>
    private static ICombatState? _cachedCombat;
    private static bool _cachedNoRealPlayers;
    private static long _nextProbeTicks;
    private static int _probeCount;

    /// <summary>「斗兽场自动回合总闸」成员的缓存（属性 / 字段 / 后备字段都可能）。null = 还没找 / 找不到。</summary>
    private static bool _autoModeProbed;
    private static MemberInfo? _autoModeMember;

    /// <summary>
    /// **这一场是不是斗兽场的「怪物互殴」**。
    /// 名字沿用 <c>NoRealPlayers</c>（三处调用点不改），语义见类的注释：
    /// 竞技场里真人玩家的生物还在，只是不参与行动 ⇒ 用它自己的 `AutoMode` 当判据才可靠。
    /// ⚠ 正常对局恒为 false。
    ///
    /// ⚠⚠ v0.2.1119（第三次踩同一个坑，写在这里防止再犯）：
    ///   **绝不能把"不是竞技场"这个结论按战斗缓存死。** 判据依赖两样**会变**的东西：
    ///   <list type="bullet">
    ///   <item>场上怪物数 —— 斗兽场的克隆方是<b>战斗开始之后</b>才被加进房间的（`MirrorStartCombatInternalPatch`），
    ///     我们第一次问的时候可能只有 1 只怪；</item>
    ///   <item>`AutoMode` —— 它由 `mvsfight` 那边置位，和我们的读取时机不保证先后。</item>
    ///   </list>
    ///   所以现在：**是**就按战斗记住；**不是**则最多每 0.3 秒重算一次，
    ///   并把前几次「为什么不是」打进日志（`AutoMode=… 克隆方=… 怪物=…`）。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.1653：**这一场是哪一个「怪物互殴」模式**。
    /// 斗兽场（mvm）与斗蛐蛐（CricketFight）是**两个不同的模组**，判据也完全不同 ——
    /// 上面那张「半场站位」表、回合顺序接管、看台遗物那几条都是**斗兽场独占**的，
    /// 不能因为斗蛐蛐里 `NoRealPlayers` 也为真就跟着跑（斗蛐蛐自己按 `DuelSide` 摆位置）。
    /// </summary>
    internal static bool ColosseumArena { get; private set; }

    /// <summary>★ v0.2.1653：这一场是**斗蛐蛐**的对局（`CricketFight.Api.CricketApi.IsActive`）。</summary>
    internal static bool CricketArena { get; private set; }

    public static bool NoRealPlayers
    {
        get
        {
            try
            {
                if (!ColosseumCompat.Installed && !CricketDuelCompat.Installed) return false;

                var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
                if (combat == null) return false;

                // 换了一场战斗 ⇒ 所有缓存作废
                if (!ReferenceEquals(combat, _cachedCombat))
                {
                    _cachedCombat = combat;
                    _cachedNoRealPlayers = false;
                    _nextProbeTicks = 0;
                    _probeCount = 0;
                }

                if (_cachedNoRealPlayers) return true;      // 已经确认过是竞技场

                long now = Environment.TickCount64;
                if (now < _nextProbeTicks) return false;    // 这次先不重算（省开销）
                _nextProbeTicks = now + 300;

                bool auto = false, clones = false;
                int monsters = 0;
                int markers = 0;
                try { auto = ReadMvmAutoMode(); } catch { auto = false; }
                try { clones = CountClonedMonsters(combat) > 0; } catch { clones = false; }
                try { monsters = CountAliveMonsters(combat); } catch { monsters = 0; }
                try { markers = CountMvmRunMarkers(combat); } catch { markers = 0; }

                // ⚠ v0.2.1123：**战斗开始那一刻**克隆方还没加进来、场上只有 1 只怪，
                //   于是 `(auto||clones) && 怪物>=2` 在「战斗开始类遗物」（贤者之石等）那一会儿必然为 false
                //   ⇒ 它们全走了正常对局那条（打真人玩家/打自己）。
                //   斗兽场会在玩家身上留 `MVM_*` 标记遗物（启动日志：
                //   `markers=MVM_CLASSIC_MODE_MARKER,MVM_TARGET_SINGLE_MARKER`），那个从**进局**就在，
                //   所以拿它当「这是斗兽场的一局」的早期信号。
                bool mvmArena = markers > 0 || ((auto || clones) && monsters >= 2);
                // ★★ v0.2.1653：斗蛐蛐（CricketFight）里也「没有会行动的真人玩家」——
                //   它造一个假 Ironclad 玩家并把它藏起来、每回合 `PlayerCmd.EndTurn` 秒掉玩家侧，
                //   两只斗士都在 `CombatSide.Enemy`（敌我只看它自己的 `DuelSlot`）。
                //   ⇒ 这里一并算作「怪物互殴」，让下面所有既有分支（目标解析 / 对手解析 / 特殊效果框 /
                //     飞出牌动画）自动生效；**斗兽场独占**的那几条（回合顺序 / 看台遗物 / 半场站位）
                //     只在 `mvmArena` 里跑。
                bool cricketArena = false;
                try { cricketArena = CricketDuelCompat.Active; } catch { cricketArena = false; }
                ColosseumArena = mvmArena;
                CricketArena = cricketArena;
                bool arena = mvmArena || cricketArena;

                if (arena)
                {
                    _cachedNoRealPlayers = true;
                    try
                    {
                        Logger.Log($"[CharBoss] 竞技场模式：{(cricketArena ? "斗蛐蛐（CricketFight）" : "斗兽场（mvm）")}判据成立" +
                                   $"（AutoMode={auto} 克隆方非空={clones} 怪物={monsters} 模式标记={markers} 斗蛐蛐={cricketArena}）" +
                                   "⇒ 走「怪物互殴」分支（目标解析改吃同场怪物；特殊效果框不再自绘；飞出牌动画打开）");
                        LogArenaFactions(null);
                        if (mvmArena)
                        {
                            ArenaIntentCost.SelfCheck();       // 意图「费用」纯计算的自检（只算不显示）
                            // 接管斗兽场的回合顺序：以 `mvsfirst` 为准，不再每回合交换先后
                            // （否则第 2 回合的后手会紧接着第 3 回合的先手 = 同一只怪连动两次）
                            try { CharacterBosses.Patches.ColosseumTurnOrderPatch.TryInstall(); } catch { /* 忽略 */ }
                            // ★ v0.2.1189（用户 2026-12-09：「关掉斗兽场自己给双方的增强或削弱（包括水银沙漏）」）：
                            //   它按看台玩家的遗物给双方套 buff/debuff 的入口是 `ApplySupportRelicEffects()`
                            //   （在 `OnVoted` 里、投票之后才跑）⇒ 这里装上就赶得上；`BossFrameTick` 慢车道还会重试。
                            try { CharacterBosses.Patches.ColosseumNoForcedBuffs.InstallForArena(); } catch { /* 忽略 */ }
                            try { CharacterBosses.Patches.ColosseumLocCompat.LogOnce(); } catch { /* 忽略 */ }
                        }
                    }
                    catch { /* 忽略 */ }
                }
                else if (_probeCount++ < 8)
                {
                    try
                    {
                        Logger.Log($"[CharBoss] 竞技场判定（还没成立）：AutoMode={auto} 克隆方非空={clones} 存活怪物={monsters}" +
                                   "（斗兽场的克隆方是战斗开始后才加进来的 ⇒ 会再重算）");
                    }
                    catch { /* 忽略 */ }
                }

                return arena;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 读斗兽场 `Test.Scripts.Patches.FirstTurnArrowButtonsPatch.AutoMode`（它的「自动回合」总闸）。
    ///
    /// ⚠ v0.2.1118 修正：它在 mvm v1.0.1 里是一个**属性**（`P System.Boolean AutoMode { get; set; }`，
    ///   编译器另有 `<AutoMode>k__BackingField`），而 v0.2.1117 只用了 `GetField("AutoMode")`
    ///   ⇒ 永远拿不到 ⇒ 竞技场分支一直没开（日志：`斗兽场：没找到 FirstTurnArrowButtonsPatch.AutoMode`）。
    ///   现在按 **属性 → 字段 → 后备字段** 三种形态依次探测。
    /// 找不到就恒 false（**宁可判定成"不是竞技场"**：那样最多是竞技场里没适配，绝不会影响正常对局）。
    /// </summary>
    private static bool ReadMvmAutoMode()
    {
        if (!_autoModeProbed)
        {
            _autoModeProbed = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type? t = null;
                    try { t = asm.GetType("Test.Scripts.Patches.FirstTurnArrowButtonsPatch", throwOnError: false); }
                    catch { t = null; }
                    if (t == null) continue;

                    const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                    MemberInfo? found = t.GetProperty("AutoMode", any);
                    found ??= t.GetField("AutoMode", any);
                    found ??= t.GetField("<AutoMode>k__BackingField", any);
                    _autoModeMember = found;

                    if (found != null)
                    {
                        Logger.Log($"[CharBoss] 斗兽场：已定位它的自动回合闸门 AutoMode（{asm.GetName().Name}，" +
                                   $"形态={found.MemberType}）");
                    }
                    break;
                }
                if (_autoModeMember == null)
                {
                    Logger.Log("[CharBoss] 斗兽场：没找到 FirstTurnArrowButtonsPatch.AutoMode（属性/字段/后备字段都没有）" +
                               "⇒ AutoMode 这一路信号不可用，改看「克隆方集合是否非空」");
                }
            }
            catch { _autoModeMember = null; }
        }

        if (_autoModeMember == null) return false;
        try
        {
            object? v = _autoModeMember is PropertyInfo pi ? pi.GetValue(null) : ((FieldInfo)_autoModeMember).GetValue(null);
            return v is bool on && on;
        }
        catch { return false; }
    }

    private static int CountAliveMonsters(ICombatState combat)
    {
        int n = 0;
        foreach (var c in combat.Creatures)
        {
            if (c == null) continue;
            if (c.Monster == null) continue;
            try { if (c.IsAlive) n++; } catch { /* 忽略 */ }
        }
        return n;
    }

    /// <summary>
    /// ★★ v0.2.1166（用户 2026-12-09，斗蛐蛐 S7「角色 Boss 多人内战」）：
    /// **集火目标** —— 多人内战时不再把锁定对象平均分配，而是**所有 Boss 集火同一只**：
    /// <code>
    /// 集火优先级：观者 ＞ 愚者 ＞ 储君 ＞ 猎人 ＞ 机器人 ＞ 战士；
    /// 但如果敌方 boss 包含**放血战**，优先集火他。
    /// </code>
    /// 原版怪物排在所有角色 Boss 之后（按 CombatId 稳定排序）。
    /// 只在竞技场里调用；正常对局不会走到。
    /// </summary>
    public static Creature? FocusTargetOf(CharBossMonster? boss)
    {
        try
        {
            var self = boss?.Creature;
            var combat = boss?.CombatState;
            if (self == null || combat == null) return null;

            bool selfClone;
            try { selfClone = IsCloneMonster(self); } catch { selfClone = false; }
            // ★★ v0.2.1653：斗蛐蛐里没有「克隆方」这个概念 ⇒ 下面 `IsCloneMonster(c) == selfClone`
            //   会把对面那只也判成同阵营跳过（全员 false）⇒ 集火目标永远找不到。
            //   这里先问斗蛐蛐「对面是谁」（它那边一般就一只，多个召唤物时按它的排序取第一个）。
            if (CricketArena)
            {
                // ★★ v0.2.1757（用户 2026-12-30：「斗蛐蛐时，若敌方有放血战，优先攻击他」）：
                //   斗蛐蛐的对面 `DuelSlot` 可以是**一队**（它自己就有一套 `SpawnSquadAsync` / 同队召唤物），
                //   以前这里直接拿 `[0]`（slot 里排第一的那只）⇒ 敌方有放血战时也可能一直在打旁边那只。
                //   现在跟斗兽场一样按 `RankOf` 的集火优先级挑（放血战最优先）。
                var fromCricket = CricketDuelCompat.OpponentsOf(self);
                if (fromCricket.Count > 0)
                {
                    var picked = PickPriorityTarget(fromCricket) ?? fromCricket[0];
                    if (fromCricket.Count > 1 && _cricketFocusLogs++ < 12)
                    {
                        string me = "?", to = "?";
                        try { me = boss?.Def?.Key ?? "?"; } catch { /* 忽略 */ }
                        try { to = picked?.Name ?? "?"; } catch { /* 忽略 */ }
                        Logger.Log($"[CharBoss] 斗蛐蛐集火：{me} 对面有 {fromCricket.Count} 只 ⇒ 按优先级挑 {to}" +
                                   "（放血战最优先，其次观者＞愚者＞储君＞猎人＞机器人＞战士，原版怪最后）");
                    }
                    return AvoidIntangible(boss, picked);
                }
            }

            Creature? best = null;
            int bestRank = int.MaxValue;
            uint bestId = uint.MaxValue;
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.IsDead || !c.IsAlive) continue;
                if (ReferenceEquals(c, self)) continue;
                if (c.Monster == null) continue;
                try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                bool sameFaction;
                try { sameFaction = SameFaction(c, self); } catch { sameFaction = false; }   // ★ v0.2.1658：斗蛐蛐按 duel side
                if (sameFaction) continue;                       // 只集火敌方阵营

                int rank = RankOf(c.Monster);
                uint id = c.CombatId ?? 0u;
                if (rank < bestRank || (rank == bestRank && id < bestId))
                {
                    best = c;
                    bestRank = rank;
                    bestId = id;
                }
            }
            return AvoidIntangible(boss, best);
        }
        catch { return null; }
    }

    private static int _intangibleSwaps;

    /// <summary>
    /// 这只生物是不是「**实验体·三阶段**」（`TestSubject` 的私有字段 `_respawns >= 2`）。
    /// 反编译：`_respawns` 每次复活 +1，`Respawns >= 2` 就是三头形态（`PHASE3_LACERATE_MOVE` 那一档）。
    /// </summary>
    private static bool IsTestSubjectFinalPhase(Creature? c)
    {
        try
        {
            if (c?.Monster is not MegaCrit.Sts2.Core.Models.Monsters.TestSubject subject) return false;
            var f = typeof(MegaCrit.Sts2.Core.Models.Monsters.TestSubject).GetField("_respawns",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public);
            return f != null && f.GetValue(subject) is int n && n >= 2;
        }
        catch { return false; }
    }

    /// <summary>
    /// ★★ v0.2.1683（用户 2026-12-26：「让炼药猎在敌方有多个单位且自己锁定的单位获得无实体时暂时攻击其它敌方单位
    ///   （现在似乎炼药猎会固定攻击先被召唤出来的怪物，仍然默认让其默认锁定该怪物）」）+
    /// ★★ v0.2.1685（用户 2026-12-26：「让炼药猎在实验体三阶段后直接更换锁定目标」）：
    ///
    /// 默认目标出现下面两种情况之一时，换打对面另一只：
    ///   <item>①**身上有「无实体」**（每一下最多掉 1 血）⇒ 临时换打没有无实体的那只，到期自动回去；</item>
    ///   <item>②**是「实验体·三阶段」**（三头形态）⇒ 直接换打对面别的单位（对面还有别的活人时）。</item>
    /// 两种情况都没有、对面只有一只、或者候选都不合格时，照旧打默认目标。
    ///
    /// ⚠ 只影响「这一次挑靶」——**锁定关系本身一个字节都不碰**
    /// （`ArenaFocus.Focused` / `BossLockOn.Locks` 都不写）⇒ 条件一消失就自动回到原来锁定的那只。
    /// 选谁：合格的候选里 `CombatId` 最小的（确定性，两端/多帧一致）。
    /// </summary>
    internal static Creature? PreferArenaTarget(CharBossMonster? boss, Creature? primary)
    {
        try
        {
            if (primary == null) return primary;
            if (boss?.Creature == null) return primary;

            bool intangible = false;
            try { intangible = primary.GetPower<MegaCrit.Sts2.Core.Models.Powers.IntangiblePower>() != null; }
            catch { intangible = false; }
            bool phase3 = IsTestSubjectFinalPhase(primary);
            if (!intangible && !phase3) return primary;

            var opponents = ArenaOpponents(boss.Creature);
            if (opponents == null || opponents.Count <= 1) return primary;      // 对面只有一只 ⇒ 没得换

            Creature? best = null;
            uint bestId = uint.MaxValue;
            foreach (var c in opponents)
            {
                if (c == null || c.IsDead || !c.IsAlive) continue;
                if (ReferenceEquals(c, primary)) continue;
                bool cIntangible = false;
                try { cIntangible = c.GetPower<MegaCrit.Sts2.Core.Models.Powers.IntangiblePower>() != null; }
                catch { cIntangible = false; }
                // 默认目标有无实体时，换过去的那只也得没有无实体（否则白换）；
                // 「实验体三阶段」那条没有这个限制 —— 只要是对面别的活单位就换。
                if (intangible && cIntangible) continue;
                uint id = c.CombatId ?? 0u;
                if (best == null || id < bestId) { best = c; bestId = id; }
            }
            if (best == null) return primary;                                  // 没有合格的 ⇒ 还是打默认那只

            if (_intangibleSwaps++ < 20)
            {
                string who = "?", from = "?", to = "?";
                try { who = boss.Def?.Key ?? "?"; } catch { /* 忽略 */ }
                try { from = primary.Name ?? "?"; } catch { /* 忽略 */ }
                try { to = best.Name ?? "?"; } catch { /* 忽略 */ }
                string why = phase3 ? "是「实验体·三阶段」" : "有无实体";
                Logger.Log($"[CharBoss] 竞技场挑靶：{who} 锁定的 {from} {why} ⇒ 这次改打 {to}" +
                           "（锁定关系本身不动，条件消失就回到原来那只）");
            }
            return best;
        }
        catch { return primary; }
    }

    /// <summary>旧名字（v0.2.1683/1684 的调用点）—— 现在统一走 <see cref="PreferArenaTarget"/>。</summary>
    internal static Creature? AvoidIntangible(CharBossMonster? boss, Creature? primary)
        => PreferArenaTarget(boss, primary);

    private static int _cricketFocusLogs;

    /// <summary>
    /// ★★ v0.2.1757（用户 2026-12-30：「斗蛐蛐时，若敌方有放血战，优先攻击他」）：
    /// 从一串**敌方候选**里按 <see cref="RankOf"/> 的集火优先级挑一只
    /// （数值小的优先，同级取 `CombatId` 小的 ⇒ 两端/多帧一致）。
    /// 活的一只都没有就返回 null（调用方自己回退到「原来的第一只」）。
    /// </summary>
    internal static Creature? PickPriorityTarget(IReadOnlyList<Creature>? candidates)
    {
        try
        {
            if (candidates == null || candidates.Count == 0) return null;
            Creature? best = null;
            int bestRank = int.MaxValue;
            uint bestId = uint.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c == null) continue;
                try { if (c.IsDead || !c.IsAlive) continue; } catch { continue; }
                int rank = RankOf(c.Monster);
                uint id = c.CombatId ?? 0u;
                if (best == null || rank < bestRank || (rank == bestRank && id < bestId))
                {
                    best = c;
                    bestRank = rank;
                    bestId = id;
                }
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>集火优先级：数值越小越优先（见 <see cref="FocusTargetOf"/>）。</summary>
    private static int RankOf(MegaCrit.Sts2.Core.Models.MonsterModel? monster)
    {
        try
        {
            if (monster == null) return 95;                          // 不是怪（影子玩家生物等）：比原版怪还靠后
            if (monster is not CharBossMonster boss) return 90;      // 原版怪物：最后
            string key = "";
            try { key = boss.Def?.Key ?? ""; } catch { key = ""; }

            if (key == "IRONCLAD_BLOOD") return 0;                   // 放血战：优先集火
            if (key.StartsWith("WATCHER_", StringComparison.Ordinal)) return 1;   // 观者
            if (key.StartsWith("FOOL_", StringComparison.Ordinal)) return 2;      // 愚者
            if (key.StartsWith("REGENT_", StringComparison.Ordinal)) return 3;    // 储君
            if (key.StartsWith("SILENT_", StringComparison.Ordinal)) return 4;    // 猎人
            if (key.StartsWith("DEFECT_", StringComparison.Ordinal)) return 5;    // 机器人
            if (key.StartsWith("IRONCLAD_", StringComparison.Ordinal)) return 6;  // 战士
            return 7;
        }
        catch { return 80; }
    }

    /// <summary>
    /// 竞技场里「她的对手」：同场**另一只**怪物（不是自己、不是自己的随从）。
    /// 排序必须确定（先按阵营、再按 CombatId）：两端/多帧调用要拿到同一个目标。
    /// </summary>
    public static Creature? OpponentOf(CharBossMonster? boss)
    {
        try
        {
            var self = boss?.Creature;
            var combat = boss?.CombatState;
            if (self == null || combat == null) return null;

            // ★★ v0.2.1653：斗蛐蛐里直接问它「对面 slot 谁还活着」（见 `CricketDuelCompat`）
            if (CricketArena)
            {
                var fromCricket = CricketDuelCompat.OpponentOf(self);
                if (fromCricket != null) return fromCricket;
            }

            Creature? best = null;
            foreach (var creature in combat.Creatures)
            {
                if (creature == null) continue;
                if (ReferenceEquals(creature, self)) continue;
                if (creature.IsDead || !creature.IsAlive) continue;
                if (creature.Monster == null) continue;                 // 只打怪物
                try { if (creature.PetOwner != null) continue; } catch { /* 忽略 */ }

                if (best == null) { best = creature; continue; }
                // 确定性排序：CombatId 小的优先（拿不到就比较哈希）
                long a = IdOf(creature), b = IdOf(best);
                if (a < b) best = creature;
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>
    /// **阵营诊断**：竞技场里每只怪在**哪一阵营**、以及真人玩家有几个。
    ///
    /// 反编译已经给出结论（两侧都在 `_enemies`、靠 `ClonedCreatureIds` 区分克隆方/原版方），
    /// 这行日志留着做**实机复核**：确认真的没有玩家侧生物、以及谁和谁是对手。
    /// </summary>
    internal static void LogArenaFactions(CharBossMonster? boss)
    {
        try
        {
            var combat = boss?.CombatState ?? MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            var sb = new System.Text.StringBuilder();
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(c.Name ?? "?");
                sb.Append("(side=").Append(c.Side);
                sb.Append(c.Monster != null ? ",monster" : ",非怪");
                try { if (c.PetOwner != null) sb.Append(",pet"); } catch { /* 忽略 */ }
                sb.Append(",hp=").Append(c.CurrentHp).Append("/").Append(c.MaxHp);
                if (ReferenceEquals(c, boss?.Creature)) sb.Append(",★我");
                sb.Append(')');
            }

            string players = "?";
            try { players = BossLockOn.RealPlayers(combat).Count.ToString(); } catch { players = "?"; }
            string clones = "?";
            try { clones = CountClonedMonsters(combat).ToString(); } catch { clones = "?"; }

            Logger.Log("[CharBoss] 竞技场阵营： " + sb +
                       $" ｜真人玩家={players} 斗兽场克隆方={clones}");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>读斗兽场自己的「克隆方」集合大小（只用于诊断日志）。</summary>
    private static int CountClonedMonsters(ICombatState combat)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? t = null;
                try { t = asm.GetType("Test.Scripts.Patches.MirrorStartCombatInternalPatch", throwOnError: false); }
                catch { t = null; }
                if (t == null) continue;
                var f = t.GetField("ClonedCreatureIds", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f?.GetValue(null) is System.Collections.ICollection set) return set.Count;
                if (f?.GetValue(null) is System.Collections.IEnumerable seq)
                {
                    int n = 0;
                    foreach (var _ in seq) n++;
                    return n;
                }
            }
        }
        catch { /* 忽略 */ }
        return -1;
    }

    /// <summary>
    /// 竞技场里 <paramref name="self"/> 的**对手**：同场、**不同阵营**（克隆方 vs 原版方）的怪物。
    ///
    /// ⚠ 这是 v0.2.1120 的关键一环：竞技场里两只怪都在 `CombatSide.Enemy`
    /// ⇒ 原版的 `CombatState.GetOpponentsOf` / `HittableEnemies` 只会给出**玩家侧**
    /// （那个看戏的真人玩家）⇒ 我们打出的攻击牌「合法目标列表」里根本没有对面那只怪
    /// ⇒ 伤害结算成 0（日志：`效果追踪 HP Collector −0`）。
    /// 所以竞技场里要把「对手」重新定义成**另一阵营的怪物**。
    /// </summary>
    internal static List<Creature> ArenaOpponents(Creature? self)
    {
        var list = new List<Creature>();
        try
        {
            var combat = self?.CombatState;
            if (self == null || combat == null) return list;

            // ★★ v0.2.1653：**斗蛐蛐**里「对手」由它自己的 `CricketArena.HostileTargetsOf` 说了算
            //   （对面那个 `DuelSlot` 里还活着的成员，蜈蚣段 / 召唤物按它自己的规矩合并）。
            //   直接问它，比按 `ClonedCreatureIds` 猜准得多。
            if (CricketArena)
            {
                var fromCricket = CricketDuelCompat.OpponentsOf(self);
                if (fromCricket.Count > 0) return fromCricket;
            }

            bool selfClone = IsCloneMonster(self);
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (ReferenceEquals(c, self)) continue;
                if (c.Monster == null) continue;                       // 只打怪物
                try { if (c.IsDead || !c.IsAlive) continue; } catch { /* 忽略 */ }
                try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                if (IsCloneMonster(c) == selfClone) continue;          // 同阵营 = 队友，不是对手
                list.Add(c);
            }

            // 拿不到克隆方信息时（字段改名等）退化成「除自己以外的怪」，
            // 至少让伤害能落地（多怪同阵营时会打队友，比完全打不动强）。
            if (list.Count == 0 && !CloneInfoAvailable())
            {
                foreach (var c in combat.Creatures)
                {
                    if (c == null || ReferenceEquals(c, self)) continue;
                    if (c.Monster == null) continue;
                    try { if (c.IsDead || !c.IsAlive) continue; } catch { /* 忽略 */ }
                    try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                    list.Add(c);
                }
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>
    /// ★★★ v0.2.1658（用户 2026-12-26：「仪式兽 vs 轰击储时，储君的轰击怎么会打自己的瓦皮啊？」）：
    /// **「这两只生物是不是同一边」的统一判据** —— 斗兽场按克隆方、斗蛐蛐按它自己的 `DuelSlot`。
    ///
    /// 为什么必须统一：斗兽场那套「同阵营 = `IsCloneMonster(a) == IsCloneMonster(b)`」在**斗蛐蛐**里
    /// 全员都是 `false` ⇒ `false == false` 恒成立 ⇒ **所有人都是「同阵营」** ⇒
    ///   · `ArenaFriendlyFirePatch` 的「剔掉同阵营目标」把整张列表剔空 → 直接放行（等于没拦）；
    ///   · `ColosseumArenaTargetingPatch` 的 `HittableEnemies` 一个候选都挑不出来 → 退回「玩家侧」；
    ///   · `FocusTargetOf` 集火目标直接返回 null。
    /// 现在两条路分开问：斗蛐蛐里问 duel side（宠物跟主人同一边，认不出再退回克隆方那套）。
    /// </summary>
    internal static bool SameFaction(Creature? a, Creature? b)
    {
        try
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;

            if (CricketArena)
            {
                int sa = SideOfInDuel(a), sb = SideOfInDuel(b);
                if (sa >= 0 && sb >= 0) return sa == sb;
                // 认不出（多半是宠物还没被收编）⇒ 退回「主人是谁」比对
                var pa = PetOwnerOf(a); var pb = PetOwnerOf(b);
                if (pa != null && ReferenceEquals(pa, b)) return true;
                if (pb != null && ReferenceEquals(pb, a)) return true;
                if (pa != null && pb != null) return ReferenceEquals(pa, pb);
            }
            return IsCloneMonster(a) == IsCloneMonster(b);
        }
        catch { return false; }
    }

    /// <summary>斗蛐蛐的 duel side（认不出 -1）；宠物跟着主人问。</summary>
    internal static int SideOfInDuel(Creature? c)
    {
        try
        {
            if (c == null) return -1;
            int side = CricketDuelCompat.SideOf(c);
            if (side >= 0) return side;
            var owner = PetOwnerOf(c);
            return owner != null ? CricketDuelCompat.SideOf(owner) : -1;
        }
        catch { return -1; }
    }

    private static Creature? PetOwnerOf(Creature? c)
    {
        // ⚠ `Creature.PetOwner` 是 **Player**（不是 Creature）⇒ 取它的 `.Creature` 才和别的生物可比。
        try { return c?.PetOwner?.Creature; } catch { return null; }
    }

    /// <summary>这只怪是不是斗兽场那边的「克隆方」（读它自己的 `ClonedCreatureIds`）。</summary>
    internal static bool IsCloneMonster(Creature? creature)
    {
        try
        {
            var ids = CloneIds();
            if (ids == null || creature == null) return false;
            uint? id = creature.CombatId;
            return id.HasValue && ids.Contains(id.Value);
        }
        catch { return false; }
    }

    private static bool _cloneProbed;
    private static FieldInfo? _cloneField;
    private static bool _cloneLogged;

    private static bool CloneInfoAvailable() => CloneIds() != null;

    private static System.Collections.Generic.HashSet<uint>? CloneIds()
    {
        if (!_cloneProbed)
        {
            _cloneProbed = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type? t = null;
                    try { t = asm.GetType("Test.Scripts.Patches.MirrorStartCombatInternalPatch", throwOnError: false); }
                    catch { t = null; }
                    if (t == null) continue;
                    _cloneField = t.GetField("ClonedCreatureIds",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    break;
                }
                if (!_cloneLogged)
                {
                    _cloneLogged = true;
                    Logger.Log(_cloneField != null
                        ? "[CharBoss] 竞技场：已定位斗兽场的克隆方集合 ClonedCreatureIds（用于区分敌我阵营）"
                        : "[CharBoss] 竞技场：没找到 ClonedCreatureIds ⇒ 退化成「除自己以外的怪都是对手」");
                }
            }
            catch { _cloneField = null; }
        }
        try { return _cloneField?.GetValue(null) as System.Collections.Generic.HashSet<uint>; }
        catch { return null; }
    }

    /// <summary>
    /// 竞技场里「**现在是谁在行动**」（决定 `HittableEnemies` 该给出谁）。
    ///
    /// 两道来源：①我们自己在 `PlayOne` 里登记的 <c>BossCardSelector.ActingBoss</c>；
    /// ②斗兽场自己的 <c>Creature_TakeTurn_TrackCurrentActor.CurrentActorId</c>
    /// （它在 `Creature.TakeTurn` 前缀里写，所以**回合开始类效果**（水银沙漏）那一会儿也有值）。
    /// 都拿不到就返回 null —— 调用方**宁可退回原版**，也不要「把所有人都给出去」，
    /// 那会让水银沙漏把自己也打了（v0.2.1120 用户实测：「愚者的水银沙漏打自己」）。
    /// </summary>
    internal static Creature? CurrentActor(ICombatState? combat)
    {
        // ★★★ v0.2.1743（用户 2026-12-30：「欧米伽观的欧米伽触发时的动画怎么好像也攻击了她自己」）：
        //   作用域版「现在是谁在行动」优先 —— 给那些**没有牌在结算、也不是谁的 turn**、
        //   却确实是某只 Boss 在做事的效果用（Ω 的 Strike 动画就读 `HittableEnemies`）。
        try
        {
            if (ActorHold != null)
            {
                try { if (ActorHold.IsAlive) return ActorHold; } catch { /* 死了就不算 */ }
            }
        }
        catch { /* 忽略 */ }

        // ⚠ 顺序很重要（v0.2.1123）：
        //   `ActingBoss` 是**最后一次出牌时**登记的，出完不清 ⇒ 到下一只 Boss 的**回合开始**时它还是旧值
        //   （竞技场里愚者回合开始时 ActingBoss 往往是刚行动完的红蓝观）⇒ 水银沙漏就会打错人/打自己。
        //   所以：**只有在真有一张牌正在结算时**才信 `ActingBoss`，其余一律用斗兽场的 CurrentActorId。
        try
        {
            bool cardResolving = false;
            try { cardResolving = Patches.HittableEnemiesSidePatch.BossActingDepth > 0; }
            catch { cardResolving = false; }

            if (cardResolving)
            {
                var fromPlay = BossCardSelector.ActingBoss?.Creature;
                if (fromPlay != null && fromPlay.Monster != null) return fromPlay;
            }
        }
        catch { /* 忽略 */ }

        try
        {
            var id = CurrentActorId();
            if (id.HasValue && combat != null)
            {
                foreach (var c in combat.Creatures)
                {
                    if (c == null) continue;
                    // ⚠ 必须是**怪物**：斗兽场的 `CurrentActorId` 对真人玩家也会被写上，
                    //   如果不筛，`HittableEnemies` 会拿玩家当「出手方」⇒ 同阵营过滤算错
                    //   ⇒ 水银沙漏把自己打了（v0.2.1121 用户实测）。
                    if (c.Monster == null) continue;
                    try { if (c.CombatId == id.Value) return c; } catch { /* 忽略 */ }
                }
            }
        }
        catch { /* 忽略 */ }

        // ★★ v0.2.1659：**斗蛐蛐**没有斗兽场那个 `CurrentActorId` ⇒ 改问它自己的
        //   `CricketArena.IsPerforming(creature)`（它在每招前后 `MarkPerforming`）。
        //   拿不到就还是 null（调用方会退回原版语义）。
        try
        {
            if (CricketArena && combat != null)
            {
                var actor = CricketDuelCompat.PerformingActor(combat);
                if (actor != null) return actor;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static bool _actorProbed;
    private static FieldInfo? _actorField;

    /// <summary>
    /// ★★★ v0.2.1743：**作用域版**「现在是谁在行动」。
    ///
    /// 竞技场的 `HittableEnemies` 只有在 <see cref="CurrentActor"/> 认得出行动者时才给出「对面那一侧」；
    /// 而「她回合结束」这类效果（`OmegaPower.AfterSideTurnEnd` → `WatcherCardVfx.PlayOmegaStrike`
    /// 的 Strike 动画 + 随后的伤害）结算时：没有牌在结算（`BossActingDepth == 0`）、斗蛐蛐也没有
    /// 斗兽场的 `CurrentActorId`、`IsPerforming` 也已经清掉 ⇒ `CurrentActor` 返回 null
    /// ⇒ 退回原版 `HittableEnemies`（两只斗士都在的敌方侧）⇒ **那记 Strike 动画把她自己也圈进去**
    /// （伤害被友伤补丁剔掉了，所以只有演出：用户「好像也攻击了她自己，虽然没对自己造成伤害」）。
    /// 这里给这种窗口一个显式的行动者；只在 <see cref="PushActorHold"/> 的作用域里有效。
    /// </summary>
    internal static Creature? ActorHold { get; private set; }

    private static readonly List<Creature?> _actorHoldStack = new();

    internal static void PushActorHold(Creature? actor)
    {
        try
        {
            if (_actorHoldStack.Count > 8) _actorHoldStack.Clear();   // 兜底：异常漏了 pop 也不永久卡住
            _actorHoldStack.Add(ActorHold);
            ActorHold = actor;
        }
        catch { /* 忽略 */ }
    }

    internal static void PopActorHold()
    {
        try
        {
            if (_actorHoldStack.Count == 0) { ActorHold = null; return; }
            ActorHold = _actorHoldStack[_actorHoldStack.Count - 1];
            _actorHoldStack.RemoveAt(_actorHoldStack.Count - 1);
        }
        catch { /* 忽略 */ }
    }

    private static uint? CurrentActorId()
    {
        if (!_actorProbed)
        {
            _actorProbed = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type? t = null;
                    try { t = asm.GetType("Test.Scripts.Patches.Creature_TakeTurn_TrackCurrentActor", throwOnError: false); }
                    catch { t = null; }
                    if (t == null) continue;
                    _actorField = t.GetField("CurrentActorId",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (_actorField != null)
                        Logger.Log("[CharBoss] 竞技场：已定位斗兽场的当前行动者 CurrentActorId（回合开始类效果的对手判据）");
                    break;
                }
            }
            catch { _actorField = null; }
        }
        try
        {
            object? v = _actorField?.GetValue(null);
            if (v is uint u) return u;
            return null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 本局有没有斗兽场的 `MVM_*` 模式标记。
    ///
    /// ⚠ v0.2.1124（取证纠正）：它们是 **run modifier**，不是遗物！
    ///   反编译 `Test.Scripts.Patches.RunModePersistencePatch`：里面有静态 `string[] MarkerNames`
    ///   和 `IsMarkerModel(ModifierModel)`，保存/恢复的就是
    ///   `MVM_CLASSIC_MODE_MARKER` / `MVM_TARGET_SINGLE_MARKER` 这些**修饰符**。
    ///   v0.2.1123 扫的是玩家遗物 ⇒ 那行日志一次都没出现过（v0.2.1123 实机日志里确实没有）。
    ///   现在优先读 `combat.RunState.Modifiers`（**从进局就在**，战斗开始那一刻就能用），
    ///   遗物扫描留着当兜底。
    /// </summary>
    private static int CountMvmRunMarkers(ICombatState combat)
    {
        int n = 0;
        try
        {
            var mods = combat.RunState?.Modifiers;
            if (mods != null)
            {
                for (int i = 0; i < mods.Count; i++)
                {
                    string text = "";
                    try
                    {
                        var mod = mods[i];
                        if (mod == null) continue;
                        string entry = "";
                        try { entry = mod.Id.Entry ?? ""; } catch { /* 忽略 */ }
                        text = entry + "|" + mod.Id + "|" + mod.GetType().Name;
                    }
                    catch { continue; }

                    if (text.IndexOf("MVM_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    n++;
                    if (!_markerLogged)
                    {
                        _markerLogged = true;
                        try { Logger.Log($"[CharBoss] 竞技场：本局有斗兽场模式标记修饰符「{text}」⇒ 按怪物互殴处理（早期信号，战斗开始就可用）"); }
                        catch { /* 忽略 */ }
                    }
                }
            }
        }
        catch { /* 忽略 */ }

        if (n > 0) return n;

        // 兜底：万一哪天它改挂到遗物上
        try
        {
            foreach (var p in BossLockOn.RealPlayers(combat))
            {
                var relics = p?.Relics;
                if (relics == null) continue;
                for (int i = 0; i < relics.Count; i++)
                {
                    string entry = "";
                    try { entry = relics[i]?.Id?.Entry ?? ""; } catch { continue; }
                    if (entry.IndexOf("MVM_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    n++;
                }
            }
        }
        catch { /* 忽略 */ }
        return n;
    }

    private static bool _markerLogged;

    private static long IdOf(Creature creature)
    {
        try { return creature.CombatId ?? long.MaxValue; } catch { return long.MaxValue; }
    }

    /// <summary>日志用：这场是不是竞技场（含对手名字），只在首次判定时打一行。</summary>
    internal static void LogOnceIfArena(CharBossMonster? boss)
    {
        try
        {
            if (!NoRealPlayers) return;
            var opp = OpponentOf(boss);
            Logger.Log($"[CharBoss] 竞技场模式：{(boss?.Creature?.Name ?? "?")} 的对手={(opp?.Name ?? "（还没找到）")}" +
                       $"（同场怪物 {CountMonsters(boss)} 只）");
        }
        catch { /* 纯诊断 */ }
    }

    private static int CountMonsters(CharBossMonster? boss)
    {
        try
        {
            var combat = boss?.CombatState;
            if (combat == null) return 0;
            int n = 0;
            foreach (var c in combat.Creatures) if (c?.Monster != null) n++;
            return n;
        }
        catch { return 0; }
    }
}
