using System;
using System.Collections.Generic;
using System.Diagnostics;
using CharacterBosses.Monsters;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★ v0.2.1487（用户 2026-12-19：「**第五回合的黑暗紊乱升龙应该固定烧神大力耶稣**」）：
/// 把「黑暗紊乱升龙」的**随机烧手牌**固定成剧本点名的那张。
///
/// 反编译 `LexNinja2.LexNinja2Code.Cards.Uncommons.DarknessShoryuKen.OnPlay`：
/// <code>
/// await CommonActions.CardAttack(this, play, 1, null, null, null).Execute(choiceContext);   // 打 8 / 12
/// await CommonActions.Apply&lt;WeakPower&gt;(choiceContext, this, play, false);                 // 2 层虚弱
/// if (NinjutsuCard.Ninjutsu(play))                                                        // 忍术成立才有这一段
/// {
///     CardPile pile = PileTypeExtensions.GetPile((PileType)2, Owner);                     // 手牌
///     CardModel pick = Owner.RunState.Rng.CombatCardSelection.NextItem(pile.Cards);       // ← **随机一张**
///     if (pick != null) await CardCmd.Exhaust(choiceContext, pick, false, false);
/// }
/// </code>
/// ⇒ 烧到哪张全看 `CombatCardSelection` 的随机数。本模组剧本里「被烧掉」的牌用 `ScriptCard.Burned`
/// 点名（和烘焙手套 / 烙印 / 坚毅同一套口径）⇒ 这里在 `CardCmd.Exhaust` 上把**目标换成点名的那张**。
///
/// ⚠⚠ v0.2.1486 曾直接去挂 `Rng.NextItem&lt;CardModel&gt;(…)`（泛型方法的闭合实例）——
///   **把游戏搞崩了**：Harmony 打完补丁后那个泛型方法变成共享实现，
///   `Rng.NextItem_Patch1` 里 `IEnumerable&lt;T&gt;.GetEnumerator()` 直接
///   `EntryPointNotFoundException: Entry point was not found`，连原版遗物（美味饼干）取图标都炸，
///   启动就弹「Incompatible Mod Detected (Type Load Failed)」。
///   ⇒ **永远不要在 Harmony 里挂泛型方法的闭合实例**（和 `AddToCombatAndPreview&lt;T&gt;` 那次同一个坑）。
///
/// 现在的判据（三条同时成立才换目标）：
///   ① 被消耗的那张牌的牌主是**我们的 Boss**（真人玩家 / 原版怪物一概不动）；
///   ② 这一回合的剧本里确实有一张 `Burned` 点名的牌，而且它现在就在她手里；
///   ③ 这次消耗确实来自「黑暗紊乱升龙」（调用栈里有它 —— 免得把手套 / 别的牌的消耗也改了）。
/// </summary>
[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Exhaust))]
internal static class NinjaExhaustBurnSwapPatch
{
    private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);

    [HarmonyPrefix]
    private static void Prefix(ref CardModel? card)
    {
        try
        {
            if (card == null) return;
            var boss = card.Owner?.Creature?.Monster as CharBossMonster;
            if (boss == null) return;

            string key = (boss.Def?.Key ?? "?") + "#" + boss.ActIndex + "/T" + boss.TurnNumber;
            var want = BurnedCardInHand(boss);
            if (want == null || ReferenceEquals(want, card))
            {
                // 诊断（每种情况只一行）：我们的 Boss 的牌被消耗了，但这回合没有点名 / 点名的就是它
                if (_diagLogs.Add("skip/" + key + "/" + EntryOf(card) + "/" + (want == null ? "点名无" : "已是它")))
                    Logger.Log($"[CharBoss] 烧牌固定（未接管）：{key} 消耗「{EntryOf(card)}」" +
                               $"（本回合 Burned 点名 = {(want == null ? "无" : EntryOf(want))} ⇒ 走原版）");
                return;
            }
            if (!FromDarknessShoryuKen(out string top))
            {
                if (_diagLogs.Add("stack/" + key + "/" + EntryOf(card)))
                    Logger.Log($"[CharBoss] 烧牌固定（未接管）：{key} 消耗「{EntryOf(card)}」" +
                               $"（可选目标「{EntryOf(want)}」）但**调用栈里没有黑暗紊乱升龙**（栈顶={top}）⇒ 走原版");
                return;
            }

            if (_logged.Add(key))
                Logger.Log($"[CharBoss] 烧牌固定：{key} 黑暗紊乱升龙的随机烧手牌 → 固定烧剧本点名的" +
                           $"「{EntryOf(want)}」（原随机到的是「{EntryOf(card)}」）");

            card = want;
        }
        catch { /* 其它保险：失败就按原版随机烧，不影响结算 */ }
    }

    private static readonly HashSet<string> _diagLogs = new(StringComparer.Ordinal);

    private static string EntryOf(CardModel? c)
    {
        try { return c?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>这一回合剧本里 `Burned` 点名、且**现在就在她手里**的那张牌（没有 = null）。</summary>
    private static CardModel? BurnedCardInHand(CharBossMonster boss)
    {
        try
        {
            var turn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(boss.TurnNumber);
            if (turn?.Cards == null) return null;
            Type? wantType = null;
            foreach (var e in turn.Cards)
            {
                if (e != null && e.Burned) { wantType = e.Card; break; }
            }
            if (wantType == null) return null;

            var hand = boss.Shadow?.PlayerCombatState?.Hand?.Cards;
            if (hand == null) return null;

            // ★★ v0.2.1497（用户 2026-12-20 的第 10 回合：手牌里同时有「要打出去的黑暗紊乱升龙」
            //   和「被烧掉的黑暗紊乱升龙」——**同一种牌**）：
            //   以前只按类型挑「手里第一张」⇒ 可能把计划里要打出去的那张烧掉，
            //   后面 `PlayOne` 就找不到牌了。现在先挑**不在本回合计划里**的那张（= 真正被点名的）。
            CardModel? anyOfType = null;
            foreach (var c in hand)
            {
                if (c == null || c.GetType() != wantType) continue;
                anyOfType ??= c;
                if (!InPlan(boss, c)) return c;
            }
            return anyOfType;
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>这张牌是不是本回合计划里要打出去的那张（是 ⇒ 不能烧它）。</summary>
    private static bool InPlan(CharBossMonster boss, CardModel card)
    {
        try
        {
            foreach (var p in boss.Plan)
            {
                if (p == null || p.Card == null) continue;
                if (ReferenceEquals(p.Card, card)) return true;
            }
        }
        catch { /* 取不到计划就当不在计划里 */ }
        return false;
    }

    /// <summary>
    /// 这次 `CardCmd.Exhaust` 是不是从「黑暗紊乱升龙」的 `OnPlay` 里发出来的。
    ///
    /// ⚠⚠ v0.2.1487 第一版只比 `t.Name` ⇒ **永远 false**：异步方法的 `MoveNext` 在**编译器生成的嵌套类型**里，
    ///   它的 `Name` 是 `&lt;OnPlay&gt;d__5`，`DarknessShoryuKen` 在它的 `DeclaringType` 上。
    ///   ⇒ 这里把声明类型链一路走上去（`DeclaringType?.DeclaringType …`）再比。
    /// </summary>
    private static bool FromDarknessShoryuKen(out string top)
    {
        top = "?";
        try
        {
            var st = new StackTrace(false);
            for (int i = 0; i < st.FrameCount; i++)
            {
                var m = st.GetFrame(i)?.GetMethod();
                var t = m?.DeclaringType;
                if (i == 0) top = (t?.FullName ?? "?") + "." + (m?.Name ?? "?");
                for (var cur = t; cur != null; cur = cur.DeclaringType)
                {
                    if (cur.Name.IndexOf("DarknessShoryuKen", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
        }
        catch { /* 取不到栈就当不是 */ }
        return false;
    }
}
