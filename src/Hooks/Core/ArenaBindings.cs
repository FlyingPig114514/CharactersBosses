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
    internal static void EnsureApplied(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null || boss.Creature.IsDead) return;
            if (!ArenaCompat.NoRealPlayers) return;                 // 只在竞技场
            string key;
            try { key = boss.Def?.Key ?? ""; } catch { return; }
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

    /// <summary>她身上是不是挂着缚魂锁链（并且是这套设计）。</summary>
    internal static bool Applies(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return false;
            string key;
            try { key = boss.Def?.Key ?? ""; } catch { return false; }
            if (!string.Equals(key, BossKey, StringComparison.Ordinal)) return false;
            return boss.Creature.GetPower<ChainsOfBindingPower>() != null;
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
            if (!Applies(boss)) return null;

            int turnNumber = 1;
            try { turnNumber = Math.Max(1, boss!.TurnNumber); } catch { turnNumber = 1; }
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

                // 被锁的牌：这一回合只放**那一张**进手牌（她于是只会打出这一张）
                if (!playedTaken && rule.Played != null && type == rule.Played)
                {
                    allowed.Add(entry);
                    playedTaken = true;
                }
            }

            if (_logs++ < 20)
            {
                var kept = new List<string>();
                foreach (var e in allowed) { try { kept.Add(e.Card.Name); } catch { /* 忽略 */ } }
                Logger.Log($"[CharBoss] #12 缚魂锁链：第 {turnNumber} 回合（表行 {row}）只留 " +
                           $"{allowed.Count}/{turn.Cards.Count} 张可打 [{string.Join(",", kept)}]");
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
            string key;
            try { key = boss.Def?.Key ?? ""; } catch { return; }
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
