using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗蛐蛐 #12「无色储 vs 女王」：缚魂锁链（`ChainsOfBindingPower`）的逐回合锁/不锁表**
/// （用户 2026-12-09 逐字给的表，见 `docs/plans/arena-matchups.md` §1.1）。
///
/// ==================== 机制 ====================
/// 缚魂锁链在原版里是「抽牌时把那张牌**锁住**（`Bound` 苦痛），每回合只能打出**其中一张**」。
/// 而我们的 Boss **不抽牌**（手牌是剧本直接造出来的，`BossScriptRunner.BuildHand`）⇒ 原版那套
/// `AfterCardDrawn` 永远不会触发，锁链对她等于不存在。
///
/// 所以这里按用户那张表**直接规定每回合她只有哪些牌能打**：
///   · **不被锁的牌一定出**（生成牌：光谱偏移 / 闪亮登场 / 发现；每回合回手的流星锤；以及表里标〔不锁〕的）；
///   · **被锁的牌每回合只能出其中一张**（表里标「被锁，出」的那张）；
///   · 其余被锁的牌这一回合**留在手里不打**（表里标「被锁，不出」）。
///
/// 实现落点：`BossScriptRunner.BuildHand` 在造手牌时跳过「这一回合不许打」的条目
/// （见那个方法里的 `ArenaBindings.AllowedEntries`）；
/// 「**获得该 debuff 后立刻刷新当回合意图**」由 `Patches/ArenaChainsOfBindingPatch` 调
/// `CharBossMonster.RebuildForSwitch` 完成。
///
/// ⚠ 与她**没有**缚魂锁链时一个字节都不变；正常对局（真人玩家被锁）也完全不受影响。
/// </summary>
internal static class ArenaBindings
{
    /// <summary>只有这只（三层无色储）有这张表。</summary>
    private const string BossKey = "REGENT_COLORLESS";

    /// <summary>
    /// 每回合 = （这一回合**不被锁**的牌, 这一回合**唯一能打出的被锁牌**）。
    /// 回合 7/8/9 = 用户表里的 x / x+1 / x+2（剧本 `LoopFrom=7、LoopLength=3`），超过 9 的按 7~9 折算。
    /// </summary>
    private static readonly Dictionary<int, (Type[] Unlocked, Type? Played)> Table = new()
    {
        [1] = (new[] { typeof(SpectrumShift) }, typeof(PillarOfCreation)),
        [2] = (new[] { typeof(DramaticEntrance) }, typeof(TheBomb)),
        [3] = (new[] { typeof(Discovery), typeof(PillarOfCreation), typeof(UltimateStrike) }, typeof(ManifestAuthority)),
        [4] = (new[] { typeof(DarkShackles), typeof(Bolas) }, typeof(ManifestAuthority)),
        [5] = (new[] { typeof(Prowess), typeof(Bolas) }, typeof(Supermassive)),
        [6] = (new[] { typeof(DarkShackles), typeof(Bolas) }, typeof(KnowThyPlace)),
        [7] = (new[] { typeof(DramaticEntrance), typeof(Bolas) }, typeof(TheBomb)),
        [8] = (new[] { typeof(Prowess), typeof(Bolas) }, typeof(Supermassive)),
        [9] = (new[] { typeof(DarkShackles), typeof(Bolas), typeof(Prolong) }, typeof(ManifestAuthority)),
    };

    private static int _logs;

    /// <summary>「这一回合为什么没按锁牌表走」的诊断（每回合最多一行，见 v0.2.1689 的说明）。</summary>
    private static void LogWhyNotApplied(CharBossMonster? boss)
    {
        try
        {
            int turnNo = 1;
            try { turnNo = Math.Max(1, boss!.TurnNumber); } catch { turnNo = 1; }
            if (ReferenceEquals(_diagBoss, boss) && _diagTurn == turnNo) return;   // 同一回合只说一次
            _diagBoss = boss;
            _diagTurn = turnNo;
            if (_diagLogs++ >= 12) return;

            string design = "-", spawn = "-", pinned = "-", key2 = "-";
            bool hasChain = false, alive = false;
            int hp = 0;
            try { design = DesignKeyOf(boss); } catch { /* 忽略 */ }
            try { spawn = boss?.SpawnVariantKey ?? "<null>"; } catch { /* 忽略 */ }
            try { pinned = boss?.PinnedVariantKey ?? "<null>"; } catch { /* 忽略 */ }
            try { key2 = boss?.Def?.Key ?? "<null>"; } catch { /* 忽略 */ }
            try { hasChain = boss?.Creature?.GetPower<ChainsOfBindingPower>() != null; } catch { /* 忽略 */ }
            try { alive = boss?.Creature?.IsAlive ?? false; } catch { /* 忽略 */ }
            try { hp = boss?.Creature?.CurrentHp ?? 0; } catch { /* 忽略 */ }

            Logger.Log($"[CharBoss] #12 缚魂锁链 诊断：第 {turnNo} 回合**没走锁牌表** —— " +
                       $"设计key={design}｜SpawnVariant={spawn}｜PinnedVariant={pinned}｜Def.Key={key2}｜" +
                       $"身上有锁链={hasChain}｜活着={alive} hp={hp}｜" +
                       "（判据是「设计key==REGENT_COLORLESS 且 这一场拿到过锁链」；" +
                       "若这里 hasChain=True 却仍判不中 ⇒ 是设计 key 的问题；" +
                       "若 hasChain=False ⇒ 那层锁链真的不在了）");
        }
        catch { /* 纯诊断 */ }
    }

    private static CharBossMonster? _diagBoss;
    private static int _diagTurn = -1;
    private static int _diagLogs;

    /// <summary>这一回合的表行规则（拿不到 = 没锁链 / 不是这只 Boss ⇒ 什么都不做）。</summary>
    private static (Type[] Unlocked, Type? Played)? RuleFor(CharBossMonster? boss, int turnNumber)
    {
        try
        {
            if (!Applies(boss)) return null;
            int row = turnNumber <= 9 ? turnNumber : 7 + (turnNumber - 7) % 3;
            if (!Table.TryGetValue(row, out var rule)) return null;
            return rule;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★★★ v0.2.1687（用户 2026-12-26：「剩下的牌我不是希望不显示，而是希望它们**以被魂缚侵蚀的样子继续放在
    ///   他的手牌里**（不出），每回合出的牌中有一张也是魂缚侵蚀的，被印出来的牌上是一定没有侵蚀的」）：
    ///
    /// **这张剧本牌这一回合是不是被「魂缚侵蚀」**（= 表里没给它标〔不锁〕）。
    /// 被侵蚀的牌**照样造进手牌**（原版 `Bound` 苦痛，卡面上就带着那圈锁链），
    /// 其中表里点名「被锁，出」的那张照常打出，其余本回合留在手里不打。
    /// 生成牌（光谱偏移 / 闪亮登场 / 发现 / 流星锤…）在表里都标了〔不锁〕⇒ 永不被侵蚀。
    /// </summary>
    internal static bool IsBoundEntry(CharBossMonster? boss, BossTurn? turn, ScriptCard? entry)
    {
        try
        {
            if (entry == null || turn == null) return false;
            // 表把这一回合的牌全锁住（实际条目和表对不上）⇒ 本回合整条规则作废，一张都不挂侵蚀
            if (AllowedEntries(boss, turn) == null) return false;
            int turnNumber = 1;
            try { turnNumber = Math.Max(1, boss!.TurnNumber); } catch { turnNumber = 1; }
            var rule = RuleFor(boss, turnNumber);
            if (rule == null) return false;
            return Array.IndexOf(rule.Value.Unlocked, entry.Card) < 0;
        }
        catch { return false; }
    }

    /// <summary>这一回合这张牌是不是「被侵蚀 ⇒ 本回合不出」（= 不在「能出」的那份集合里）。</summary>
    internal static bool HeldByChains(CharBossMonster? boss, BossTurn? turn, ScriptCard? entry)
    {
        try
        {
            if (entry == null || turn == null) return false;
            var allowed = AllowedEntries(boss, turn);
            if (allowed == null) return false;
            return !allowed.Contains(entry);
        }
        catch { return false; }
    }

    private static CharBossMonster? _cacheBoss;
    private static int _cacheTurn = -1;
    private static int _cacheTurnCount = -1;
    private static HashSet<ScriptCard>? _cacheAllowed;

    /// <summary>
    /// ★★ v0.2.1171（用户 2026-12-09 斗蛐蛐实测：「魂缚锁链没有对储君生效」）：
    /// **在竞技场里主动把这层 debuff 挂到无色储身上**。
    ///
    /// 为什么必须主动挂：原版女王的缚魂锁链是发给**真人玩家**的，而斗兽场里没有真人玩家
    /// （`ArenaCompat.NoRealPlayers`）⇒ 它一次都不会落到我们这只 Boss 头上，
    /// `Patches/ArenaChainsOfBindingPatch`（挂在 `PowerModel.AfterApplied`）于是永远空转，
    /// §1.1 那张逐回合的锁/不锁表也就从来没被用上。
    /// 这里在她**回合开始**（`CharBossMonster.PrepareTurn`）补一次：没有就挂 1 层，
    /// 挂上之后照旧由 `ArenaChainsOfBindingPatch` → `OnBindingApplied` → `RebuildForSwitch` 刷新手牌/计划/意图。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.1686（用户 2026-12-26：「你之前兼容斗兽场时那个『女王 vs 无色储』的无色储锁牌出牌表，
    ///   找一下，也用在这个斗蛐蛐模组里（只有当无色储获得魂缚锁链才用此表）」）：
    ///
    /// **这张表以前在斗蛐蛐里根本没生效** —— 三个判据拿的都是 `boss.Def?.Key`，而它是**角色级**的
    /// `REGENT_BOSS`（`WithVariantPin` 只改 pin，不改 Key）⇒ 永远不等于这里的 `REGENT_COLORLESS`。
    /// 斗兽场那边之所以「看起来能用」，是因为那边给 `SpawnVariantKey` 钉了设计 key 的路径走的
    /// 是别的判据（这里从来判不出来，一条 `#12 缚魂锁链：第 N 回合` 的日志都没有）。
    /// 现在统一取**设计 key**：先 `SpawnVariantKey`（造怪时钉的），再退 `PinnedVariantKey`（暴露类自己钉的）。
    /// </summary>
    private static string DesignKeyOf(CharBossMonster? boss)
    {
        try
        {
            var spawn = boss?.SpawnVariantKey;
            if (!string.IsNullOrEmpty(spawn)) return spawn!;
        }
        catch { /* 忽略 */ }
        try { return boss?.PinnedVariantKey ?? string.Empty; } catch { return string.Empty; }
    }

    internal static void EnsureApplied(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null || boss.Creature.IsDead) return;
            if (!ArenaCompat.NoRealPlayers) return;                 // 只在竞技场
            // ★★ v0.2.1686（用户：「**只有当无色储获得魂缚锁链才用此表**」）：
            //   **斗蛐蛐的对局里不再主动挂锁链** —— 那边女王会真的把魂缚锁链打过来
            //   （日志实证：无色储身上确实有 `CHAINS_OF_BINDING_POWER`）。
            //   斗兽场（mvm）那条老口径保留：它把锁链发给真人玩家、永远落不到我们的 Boss 头上。
            try { if (CricketDuelCompat.InDuel) return; } catch { /* 忽略 */ }
            string key = DesignKeyOf(boss);
            if (!string.Equals(key, BossKey, StringComparison.Ordinal)) return;
            if (boss.Creature.GetPower<ChainsOfBindingPower>() != null) return;   // 已经挂上了

            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Commands.PowerCmd
                    .Apply<ChainsOfBindingPower>(ctx, boss.Creature, 1m, boss.Creature, null)
                    .ContinueWith(t => Logger.Log("[CharBoss] 缚魂锁链：自动施加失败: "
                                                  + t.Exception?.GetBaseException().Message),
                                  TaskContinuationOptions.OnlyOnFaulted);
            Logger.Log("[CharBoss] 缚魂锁链：竞技场里原版不会发给我们的 Boss ⇒ 主动给无色储挂上 1 层" +
                       "（随后按 §1.1 逐回合表锁牌）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 缚魂锁链：自动施加异常（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 本场战斗里「无色储拿到过魂缚锁链」的闩锁（v0.2.1688 加，v0.2.1689 更正说明）。
    ///
    /// ⚠ **撤回一个错误结论**：v0.2.1688 我说「后面回合不魂缚了，是因为女王给的 3 层锁链被回合末到期掉了」——
    ///   反编译 `ChainsOfBindingPower` 只有 `AfterCardDrawn` / `BeforeCardPlayed` / `ShouldPlay` /
    ///   `BeforeSideTurnEnd` 四个重写，**没有任何 Decrement / TickDownDuration** ⇒
    ///   它确实**不会衰减**（用户 2026-12-26 指出的），那条解释不成立。
    ///   真正的原因还在查：`AllowedEntries` 里加了一行 `#12 缚魂锁链 诊断`，把「设计 key / 身上有没有锁链 /
    ///   回合号」一次打出来（见 `LogWhyNotApplied`），下一场复现就能定性。
    /// 这个闩锁本身保留（口径仍是用户那句「只有当无色储**获得**魂缚锁链才用此表」：
    /// 拿到过就整场算数），但它是**兜底**，不是对上述现象的因果解释。
    /// </summary>
    private static CharBossMonster? _chainedThisFight;
    private static MegaCrit.Sts2.Core.Combat.ICombatState? _chainedCombat;
    private static bool _latchLogged;

    /// <summary>她是不是「这套设计 + 本场拿到过缚魂锁链」。</summary>
    internal static bool Applies(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return false;
            string key = DesignKeyOf(boss);
            if (!string.Equals(key, BossKey, StringComparison.Ordinal)) return false;

            bool has = false;
            try { has = boss.Creature.GetPower<ChainsOfBindingPower>() != null; } catch { has = false; }

            MegaCrit.Sts2.Core.Combat.ICombatState? combat = null;
            try { combat = boss.CombatState; } catch { combat = null; }
            if (!ReferenceEquals(combat, _chainedCombat))       // 换战斗 ⇒ 闩锁作废
            {
                _chainedCombat = combat;
                _chainedThisFight = null;
                _latchLogged = false;
            }

            if (has)
            {
                _chainedThisFight = boss;
                return true;
            }
            // 这一场拿到过 ⇒ 整场算数（锁链被到期掉之后照样按表锁牌）
            if (ReferenceEquals(_chainedThisFight, boss))
            {
                if (!_latchLogged)
                {
                    _latchLogged = true;
                    Logger.Log("[CharBoss] #12 缚魂锁链：这一场她拿到过锁链 ⇒ 之后即使锁链到期，" +
                               "锁牌表照旧生效（下一回合的手牌照样带「魂缚侵蚀」）");
                }
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 这一回合**允许造进手牌**的剧本条目（= 不被锁的 + 唯一那张能打的被锁牌）。
    /// 返回 null = 不做任何过滤（没有锁链 / 不是这只 Boss / 表里没有这一回合）。
    /// </summary>
    internal static HashSet<ScriptCard>? AllowedEntries(CharBossMonster? boss, BossTurn? turn)
    {
        try
        {
            if (turn == null) return null;
            if (!Applies(boss))
            {
                // ★ v0.2.1689（用户 2026-12-26：「你给出的为什么不锁的理由完全不可能成立，魂缚是一个不会衰减的
                //   负面效果……你要找到刚刚真正出问题的原因」）：
                //   反编译确认 `ChainsOfBindingPower` **没有任何 Decrement / TickDownDuration** ⇒ 它确实不会衰减
                //   ⇒ 我上一版「锁链到期了」的解释是错的，已撤回。
                //   现在把「这一回合为什么没走锁牌表」的所有输入一次打出来（每回合最多一行）：
                //   设计 key / SpawnVariant / PinnedVariant / 身上到底有没有那层锁链 / 回合号。
                LogWhyNotApplied(boss);
                return null;
            }

            int turnNumber = 1;
            try { turnNumber = Math.Max(1, boss!.TurnNumber); } catch { turnNumber = 1; }

            // 同一回合内多次调用（造手牌一次 + 规划器逐张问）走缓存，别让日志和算力刷屏
            if (ReferenceEquals(_cacheBoss, boss) && _cacheTurn == turnNumber
                && _cacheTurnCount == turn.Cards.Count && _cacheAllowed != null)
            {
                return _cacheAllowed;
            }

            int row = turnNumber <= 9 ? turnNumber : 7 + (turnNumber - 7) % 3;
            if (!Table.TryGetValue(row, out var rule)) return null;

            var allowed = new HashSet<ScriptCard>();
            bool playedTaken = false;
            foreach (var entry in turn.Cards)
            {
                if (entry == null) continue;
                var type = entry.Card;
                bool unlocked = Array.IndexOf(rule.Unlocked, type) >= 0;
                if (unlocked) { allowed.Add(entry); continue; }

                // 被锁的牌：这一回合只有表里点名的那一张会被**打出**（其余仍留在手牌里，只是不出）
                if (!playedTaken && rule.Played != null && type == rule.Played)
                {
                    allowed.Add(entry);
                    playedTaken = true;
                }
            }

            _cacheBoss = boss;
            _cacheTurn = turnNumber;
            _cacheTurnCount = turn.Cards.Count;
            _cacheAllowed = allowed;

            if (_logs++ < 20)
            {
                var kept = new List<string>();
                foreach (var e in allowed) { try { kept.Add(e.Card.Name); } catch { /* 忽略 */ } }
                Logger.Log($"[CharBoss] #12 缚魂锁链：第 {turnNumber} 回合（表行 {row}）" +
                           $"{allowed.Count}/{turn.Cards.Count} 张可打 [{string.Join(",", kept)}]" +
                           "（其余照样留在手牌里、带「魂缚侵蚀」不出）");
            }
            // ★ v0.2.1687：一张都没放行（表把整手牌锁死 = 实际条目和表对不上）⇒ 整条规则本回合作废，
            //   免得她整回合不出牌（v0.2.1172 那条保全，现在收到这里，造手牌与规划器共用同一个答案）。
            if (allowed.Count == 0)
            {
                Logger.Log($"[CharBoss] #12 缚魂锁链：第 {turnNumber} 回合（表行 {row}）表把整手牌都锁住了" +
                           "（实际条目和表对不上）⇒ 本回合放弃锁牌，避免她整回合空过");
                _cacheAllowed = null;
                return null;
            }

            return allowed;
        }
        catch { return null; }
    }

    /// <summary>「获得缚魂锁链后立刻刷新当回合意图」（由 `Patches/ArenaChainsOfBindingPatch` 调）。</summary>
    internal static void OnBindingApplied(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return;
            string key = DesignKeyOf(boss);
            if (!string.Equals(key, BossKey, StringComparison.Ordinal)) return;

            Logger.Log($"[CharBoss] #12 缚魂锁链：{key} 获得锁链 ⇒ 立刻按锁牌表重建当回合手牌与意图");
            boss.RebuildForSwitch("获得缚魂锁链");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] #12 缚魂锁链：立刻刷新失败（忽略）: " + e.Message);
        }
    }
}
