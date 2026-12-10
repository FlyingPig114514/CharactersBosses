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

    /// <summary>
    /// ★ v0.2.1195（联机不同步）：**「这张牌已经结算完」的同步判据**，给 `CharBossMonster.PlayOne` 用。
    ///
    /// 起因：`PlayOne` 以前用 **5 秒墙钟**（`Task.WhenAny(playTask, Task.Delay(5000))`）决定「不再等这张牌」。
    /// 一端到点、另一端没到点 ⇒ 下一张牌在上一张还没结算完时就开始 ⇒ 两张牌并发交错
    /// ⇒ 段数与随机顺序两端都不同（本仓库铁律：**墙钟不许决定战斗状态**）。
    ///
    /// `Hook.AfterCardPlayed` 是**游戏事件**（两端在同一游戏时刻派发），拿它当「这一手收尾了」的判据，
    /// 两端一定同时成立。这里按**卡牌实例引用**记最近收尾过的那几张（她的手牌每回合新建，不会串）。
    /// 纯记账：不 await、不改任何战斗状态。
    /// </summary>
    private static readonly List<CardModel> Settled = new();
    private const int SettledKeep = 64;

    /// <summary>这张牌**结算完了**吗（`Hook.AfterCardPlayed` 至少到过一次）。见 <see cref="Settled"/>。</summary>
    internal static bool HasSettled(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            lock (Gate)
            {
                for (int i = 0; i < Settled.Count; i++)
                    if (ReferenceEquals(Settled[i], card)) return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 这张牌**此刻还挂在「正在结算」集合里**吗（`BeforeCardPlayed` 进、`AfterCardPlayed` 出）。
    /// 回响形态这类「一张牌打两遍」的牌：两遍都在 `Play` 态之间往复，所以
    /// 「已经收尾过（<see cref="HasSettled"/>）但此刻又不在结算中」才是**真的打完**。
    /// </summary>
    internal static bool IsPending(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            lock (Gate)
            {
                for (int i = 0; i < Active.Count; i++)
                    if (ReferenceEquals(Active[i].Play?.Card, card)) return true;
            }
            return false;
        }
        catch { return false; }
    }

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
                    bool matched = false;
                    for (int i = Active.Count - 1; i >= 0; i--)
                    {
                        if (ReferenceEquals(Active[i].Play, cardPlay)) { Active.RemoveAt(i); matched = true; break; }
                    }
                    if (!matched && Active.Count > 0) Active.RemoveAt(Active.Count - 1);   // 引用对不上就按 LIFO 摘

                    // ★ v0.2.1195：记「这一手收尾了」（`CharBossMonster.PlayOne` 的同步判据，见 Settled）。
                    //   按卡牌实例记，最多保留最近 64 张；回响形态重打时同一实例再来一次 ⇒ 挪到队尾即可。
                    var card = cardPlay?.Card;
                    if (card != null)
                    {
                        Settled.RemoveAll(c => ReferenceEquals(c, card));
                        Settled.Add(card);
                        if (Settled.Count > SettledKeep) Settled.RemoveRange(0, Settled.Count - SettledKeep);
                    }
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
