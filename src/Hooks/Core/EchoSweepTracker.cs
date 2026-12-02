using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// **「回响斩击一网打尽」**的出牌级记录（用户 2026-12-04）。
///
/// 用户要的特殊死亡提示分三种（单人/地精小队全灭/多人），判据全都要求
/// 「**同一张**回响斩击」里发生过什么，所以必须按**一次出牌**为单位记账：
///   · 这次 `ECHOING_SLASH` 是否因为**杀死玩家**增加过段数；
///   · 这次是否因为**杀死召唤物**（奥斯提「为你而死」/ 瓦皮「瓦皮的忠诚」/ 各 mod 同类宠物）增加过段数；
///   · 这一张牌结算期间**死掉的真人玩家**与**死掉的玩家侧宠物**分别是谁（用来拼文案）。
///
/// 数据来源：
///   · 开/关：`Hook.BeforeCardPlayed` / `Hook.AfterCardPlayed`（按 `CardPlay` 引用配对）；
///   · 击杀：`Hook.AfterDamageGiven` 里的 `DamageResult.WasTargetKilled`
///     （与 `EchoingSlash.OnPlay` 自己数段用的是**同一个字段** ⇒ 判据同源，不会偏）。
///
/// 纯粹记账：不 await、不改战斗状态、不下任何结论；结论由 `BossLossMessagePatches` 读快照去做。
/// </summary>
internal static class EchoSweepTracker
{
    /// <summary>一次回响斩击的结算快照。</summary>
    internal sealed class Sweep
    {
        public string CardEntry = "?";
        public ulong BossNetId;
        /// <summary>因**玩家**死亡而多打的段数。</summary>
        public int PlayerKillSegments;
        /// <summary>因**召唤物**死亡而多打的段数。</summary>
        public int PetKillSegments;
        /// <summary>这一张牌结算期间死掉的真人玩家（按死亡顺序）。</summary>
        public readonly List<CharacterModel> DeadPlayers = new();
        /// <summary>这一张牌结算期间死掉的玩家侧宠物（按死亡顺序）。</summary>
        public readonly List<MonsterModel> DeadPets = new();
        public double FinishedAt;

        internal int TotalSegments => PlayerKillSegments + PetKillSegments;
    }

    private static Sweep? _active;
    private static Sweep? _last;
    private static int _logs;

    /// <summary>最近一次**已经结算完**的回响斩击（死亡提示读它）。</summary>
    internal static Sweep? Last => _last;

    /// <summary>
    /// 死亡提示要读的快照：**正在结算的那一张优先** —— 玩家往往死在回响斩击的某一段里，
    /// 那时 AfterCardPlayed 还没跑到（Last 还是上一张牌的快照，甚至为 null）。
    /// </summary>
    internal static Sweep? Current => _active ?? _last;

    /// <summary>最近一次回响斩击的结算时刻（秒，用于「刚死就得判」的时效检查）。</summary>
    internal static double LastFinishedAt => _last?.FinishedAt ?? 0;

    // ── 开/关：按 CardPlay 引用配对 ────────────────────────────────
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
    internal static class BeforePatch
    {
        [HarmonyPrefix]
        private static void Prefix(CardPlay cardPlay)
        {
            try
            {
                var card = cardPlay?.Card;
                if (card == null) return;
                if (!IsEchoingSlash(card)) return;
                if (card.Owner?.Creature?.Monster is not Monsters.CharBossMonster) return;   // 只记**她**打出的

                var sweep = new Sweep { CardEntry = SafeEntry(card) };
                try { sweep.BossNetId = card.Owner?.NetId ?? 0UL; } catch { /* 忽略 */ }
                _active = sweep;
            }
            catch { /* 记账失败绝不影响出牌 */ }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
    internal static class AfterPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CardPlay cardPlay)
        {
            try
            {
                if (_active == null) return;
                var card = cardPlay?.Card;
                if (card == null) return;
                if (!IsEchoingSlash(card)) return;

                _active.FinishedAt = Now();
                _last = _active;
                _active = null;

                if (_logs++ < 30)
                {
                    Logger.Log($"[CharBoss] 回响斩击结算：{_last.CardEntry} ⇒ 多打 {_last.TotalSegments} 段" +
                               $"（玩家 { _last.PlayerKillSegments } 段 / 召唤物 { _last.PetKillSegments } 段），" +
                               $"本次死亡：玩家 {_last.DeadPlayers.Count} 名 / 召唤物 {_last.DeadPets.Count} 只");
                }
            }
            catch { /* 忽略 */ }
        }
    }

    // ── 击杀记账 ──────────────────────────────────────────────────
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageGiven))]
    internal static class DamagePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Creature? dealer, DamageResult? results, Creature? target)
        {
            try
            {
                var sweep = _active;
                if (sweep == null || results == null || target == null) return;
                if (!results.WasTargetKilled) return;          // 与 EchoingSlash 数段同源

                // 玩家侧宠物（含奥斯提 / 瓦皮 / 各 mod 宠物）：也算「因召唤物死亡多打一段」
                MegaCrit.Sts2.Core.Entities.Players.Player? petOwner = null;
                try { petOwner = target.PetOwner; } catch { petOwner = null; }
                if (petOwner != null)
                {
                    sweep.PetKillSegments++;
                    var monster = SafeMonster(target.Monster);
                    if (monster != null) sweep.DeadPets.Add(monster);
                    return;
                }

                // 真人玩家（含地精小队）：因为「玩家死亡」多打一段
                var player = SafePlayer(target);
                if (player?.Character != null)
                {
                    sweep.PlayerKillSegments++;
                    if (!sweep.DeadPlayers.Contains(player.Character)) sweep.DeadPlayers.Add(player.Character);
                }
            }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>换局时清空（避免上一场的快照影响下一场的死亡提示）。</summary>
    internal static void Reset()
    {
        _active = null;
        _last = null;
    }

    private static bool IsEchoingSlash(CardModel? card)
    {
        try { return string.Equals(card?.Id.Entry, "ECHOING_SLASH", StringComparison.Ordinal); }
        catch { return false; }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static MonsterModel? SafeMonster(MonsterModel? monster) => monster;

    private static MegaCrit.Sts2.Core.Entities.Players.Player? SafePlayer(Creature target)
    {
        try
        {
            if (target.Monster != null) return null;      // 怪物不算玩家
            return target.Player;
        }
        catch { return null; }
    }

    private static double Now()
    {
        try { return Environment.TickCount64 / 1000.0; } catch { return 0; }
    }
}
