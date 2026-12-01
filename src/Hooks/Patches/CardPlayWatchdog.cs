using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// **「出牌未完成」看门狗**（用户 2026-12-04：地精小队打出牌后卡在半空不生效）。
///
/// 症状 = 那张牌的 `CardPlay` 动作没走完（不是敌方回合的问题：用户实测**Boss 第一个回合还没开始**就卡）。
/// 以前只有「整场战斗 N 秒没推进」的总看门狗，它说不清是哪张牌、是谁的、卡在哪一步。
/// 这里单独记「开/关」一对：
///   · `Hook.BeforeCardPlayed` 记开（牌名 + 主人 NetId + 时刻 + 是否 Boss 侧）；
///   · `Hook.AfterCardPlayed` 记关（按 `CardPlay` 引用摘掉，嵌套时内层先出）；
///   · `Tick()` 由帧回调调：某张牌超过 <see cref="StuckSeconds"/> 秒还没关 ⇒ 打一行 ⚠（每张牌只报一次）。
///
/// 纯诊断：不 await、不改任何战斗状态。
/// </summary>
internal static class CardPlayWatchdog
{
    private const double StuckSeconds = 6.0;

    private sealed class Open
    {
        public string Card = "?";
        public string Owner = "?";
        public bool BossSide;
        public double At;
        public bool Reported;
    }

    private static readonly List<(CardPlay Play, Open Info)> Active = new();
    private static readonly object Gate = new();
    private static int _logs;

    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeCardPlayed))]
    internal static class BeforePatch
    {
        [HarmonyPrefix]
        private static void Prefix(CardPlay cardPlay)
        {
            try
            {
                if (cardPlay?.Card == null) return;
                var info = new Open
                {
                    Card = SafeEntry(cardPlay.Card),
                    At = Now(),
                };
                try { info.Owner = "P#" + (cardPlay.Card.Owner?.NetId.ToString() ?? "?"); } catch { /* 忽略 */ }
                try { info.BossSide = cardPlay.Card.Owner?.Creature?.Monster != null; } catch { /* 忽略 */ }
                lock (Gate)
                {
                    Active.Add((cardPlay, info));
                    if (Active.Count > 64) Active.RemoveAt(0);
                }
            }
            catch { /* 诊断绝不影响出牌 */ }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
    internal static class AfterPatch
    {
        [HarmonyPrefix]
        private static void Prefix(CardPlay cardPlay)
        {
            try
            {
                lock (Gate)
                {
                    for (int i = Active.Count - 1; i >= 0; i--)
                    {
                        if (ReferenceEquals(Active[i].Play, cardPlay)) { Active.RemoveAt(i); return; }
                    }
                    if (Active.Count > 0) Active.RemoveAt(Active.Count - 1);   // 引用对不上就按 LIFO 摘
                }
            }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>由帧回调每帧调一次：报出「开了超过 N 秒还没关」的那些牌。</summary>
    internal static void Tick()
    {
        try
        {
            if (_logs >= 20) return;
            double now = Now();
            List<(string Card, string Owner, bool BossSide, double Age)>? stuck = null;
            lock (Gate)
            {
                for (int i = 0; i < Active.Count; i++)
                {
                    var info = Active[i].Info;
                    if (info.Reported) continue;
                    double age = now - info.At;
                    if (age < StuckSeconds) continue;
                    info.Reported = true;
                    (stuck ??= new()).Add((info.Card, info.Owner, info.BossSide, age));
                }
            }
            if (stuck == null) return;
            foreach (var s in stuck)
            {
                _logs++;
                Logger.Log($"[CharBoss] ⚠ 出牌未完成 {s.Age:0.0}s：card={s.Card} owner={s.Owner}" +
                           $" side={(s.BossSide ? "Boss" : "玩家")} —— 这张牌的 CardPlay 至今没有收尾" +
                           "（若此时牌停在半空，就是它）");
            }
        }
        catch { /* 忽略 */ }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static double Now()
    {
        try { return Environment.TickCount64 / 1000.0; } catch { return 0; }
    }
}
