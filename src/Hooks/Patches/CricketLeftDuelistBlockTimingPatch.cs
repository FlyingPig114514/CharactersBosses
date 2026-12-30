using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1740（用户 2026-12-30：「角色 Boss 在斗蛐蛐里处于**左边（先手）**时，其格挡消失时间应当与正常玩家相同」）：
/// **斗蛐蛐里左边（先手）那位斗士的格挡，改在「她自己回合开始」清**，与正常玩家一致。
///
/// ## 反编译（斗蛐蛐 0.5.25 / 原版 0.115）
/// · 原版玩家回合开始（`CombatManager.StartTurn`）：`Creature.AfterTurnStart(Player)` → **清格挡**（尊重
///   壁垒/残影，`Hook.ShouldClearBlock`）→ 然后 `Hook.AfterBlockCleared` 派发 →
///   「下一回合格挡」那类效果（`ToricToughnessPower` 坚韧 / `BlockNextTurnPower` / 船舵·闪亮口红）就在这一步
///   **发新格挡**（反编译这两个 power 都是 `AfterBlockCleared(creature)` 里 `GainBlock`）→ 再 `AfterSideTurnStart`。
/// · 斗蛐蛐把「清格挡」挪到了 `MonsterMovePatch`（**每只斗士出手前**清自己的），而原版那一下
///   （`BlockClearTimingPatch` 前缀 `Creature.AfterTurnStart`，`side == Enemy && IsDuelist`）被整段跳过。
///   ⚠ 但 `StartTurn` 里紧接着的 `Hook.AfterBlockCleared` **照样派**（它不看有没有真清）⇒ 于是：
///     - **左边（先手）**：敌方侧回合一开始就发「下一回合格挡」(+12 …)，紧接着她的「出手前清挡」把它
///       **一起抹掉** ⇒ 玩家看到的就是「她刚加的格挡瞬间没了」（日志实证 v0.2.1739，炼药猎在左：
///       16:57:32 坚韧 +12×2 → 16:57:34 格挡 0；16:58:20 坚韧 +15×2 → 16:58:22 格挡 0）。
///     - **右边（后手）**：同样的发放发生在**这一轮开头**，而她的「出手前清挡」在**对面打完之后**才发生
///       ⇒ 这笔格挡正好撑住对面的一次攻击 ⇒ 观感上跟正常玩家一样（用户：「右边即后手时不变」）。
///
/// ## 修法（只动左边）
/// ① `Hook.AfterBlockCleared` **前缀**：对左边那位斗士，先把「上回合留下的格挡」按原版规则清掉
///    （`Hook.ShouldClearBlock` 说不能清就走 `AfterPreventingBlockClear`，残影/壁垒照旧生效），
///    随后原版的 `AfterBlockCleared` 监听者照常发新格挡 ⇒ 与正常玩家同一时机；
/// ② `Hook.ShouldClearBlock` **前缀**：她这一轮**已经**在回合开始清过了 ⇒ 把斗蛐蛐那次「出手前清挡」
///    跳过（否则刚发的新格挡又会被抹掉）。一次回合只放行一次。
///
/// ⚠ 只在斗蛐蛐对局里、只对 `DuelSide.Left` 生效 ⇒ 正常对局 / 斗兽场 / 右边（后手）一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketLeftDuelistBlockTimingPatch
{
    /// <summary>本回合已经在「她自己回合开始」替她清过格挡的斗士 → 那一轮的回合号。</summary>
    private static readonly Dictionary<Creature, int> ClearedRound = new(ReferenceEqualityComparer.Instance);

    /// <summary>已经替她清过 ⇒ 斗蛐蛐那次「出手前清挡」要对这只斗士放行（跳过）一轮。</summary>
    private static readonly Dictionary<Creature, int> SkipPreMoveClear = new(ReferenceEqualityComparer.Instance);

    private static int _clearLogs;
    private static int _skipLogs;

    /// <summary>
    /// ① 原版 `StartTurn` 里 `AfterBlockCleared` 派发前那一下：左边斗士的「回合开始清格挡」。
    /// （`BlockClearTimingPatch` 把原版那次清挡整段跳过了，这里按同一套规则补回来。）
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockCleared))]
    [HarmonyPrefix]
    private static void AfterBlockClearedPrefix(ICombatState combatState, Creature creature)
    {
        try
        {
            if (combatState == null || creature == null) return;
            if (creature.Monster == null) return;                        // 只对怪物（斗蛐蛐的两只斗士）
            if (!Core.CricketDuelCompat.ActiveNow) return;               // 只在斗蛐蛐对局里
            if (Core.CricketDuelCompat.SideOf(creature) != 0) return;    // ★ 只改左边（先手）；右边（后手）保持现状

            int round = Core.CricketDuelCompat.DuelRoundNumber();
            if (ClearedRound.TryGetValue(creature, out int done) && done == round) return;
            ClearedRound[creature] = round;

            int before = 0;
            try { before = creature.Block; } catch { before = 0; }

            AbstractModel? preventer = null;
            bool canClear = Hook.ShouldClearBlock(combatState, creature, out preventer);
            if (canClear)
            {
                if (before > 0) creature.LoseBlockInternal(before);       // 走原版 API：血条/格挡数字跟着刷新
            }
            else if (preventer != null)
            {
                // 残影（BlurPower）/壁垒（BarricadePower）那类「挡下清格挡」⇒ 照原版把这一步走一遍
                try { _ = Hook.AfterPreventingBlockClear(combatState, preventer, creature); }
                catch { /* 演出而已，失败不影响数值 */ }
            }

            // 她这一轮的「出手前清挡」已经没必要了（刚清过）⇒ 放行一次
            SkipPreMoveClear[creature] = round;

            if (_clearLogs++ < 24)
            {
                string who = "?";
                try { who = creature.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐格挡：{who}（左边先手）回合开始 ⇒ 按原版清掉上回合的 {before} 点" +
                           $"（清后={creature.Block}；随后原版 `AfterBlockCleared` 的「下一回合格挡」照常发，" +
                           "她这一轮出手前的那次清挡会被跳过）");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// ② `Hook.ShouldClearBlock` 前缀：刚刚在回合开始清过的左边斗士，跳过斗蛐蛐的「出手前清挡」一次。
    /// （`preventer` 填成她自己的怪物模型：不能让调用方拿到 null —— 原版那条路会把它当参数派发出去。）
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.ShouldClearBlock))]
    [HarmonyPrefix]
    private static bool ShouldClearBlockPrefix(Creature creature, ref AbstractModel? preventer, ref bool __result)
    {
        try
        {
            if (creature == null || SkipPreMoveClear.Count == 0) return true;   // 绝大多数调用在这里就出去了
            if (!SkipPreMoveClear.TryGetValue(creature, out int round)) return true;
            if (round != Core.CricketDuelCompat.DuelRoundNumber()) { SkipPreMoveClear.Remove(creature); return true; }

            SkipPreMoveClear.Remove(creature);                           // 一次回合只放行一次
            preventer = creature.Monster;
            __result = false;
            if (_skipLogs++ < 24)
            {
                string who = "?";
                try { who = creature.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐格挡：{who}（左边先手）出手前的清格挡 **跳过**（她这一回合已经在回合开始时清过了，" +
                           $"当前格挡 {creature.Block}）");
            }
            return false;
        }
        catch { return true; }
    }
}
