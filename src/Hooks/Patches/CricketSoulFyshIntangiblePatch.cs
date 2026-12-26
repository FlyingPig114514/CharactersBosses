using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐：灵魂异鱼在左边（先手）时，「强化（`FADE_MOVE`）」只给 1 层无实体**
/// （用户 2026-12-26：「灵魂异鱼在左边时每次强化应该只获得1层无实体」）。
///
/// ==================== 根因 ====================
/// 反编译 `SoulFysh.FadeMove`：
/// <code>
/// IsInvisible = true;  …  TriggerAnim("IntangibleStart") …
/// await PowerCmd.Apply&lt;IntangiblePower&gt;(new ThrowingPlayerChoiceContext(), base.Creature, 2m, base.Creature, null);
/// </code>
/// 而 `IntangiblePower.AfterSideTurnEnd` 只判 `side == CombatSide.Enemy` 就 `Decrement`，
/// **不看持有者这一回合有没有行动过**。原版的顺序是
/// 【怪出手(+2) → 敌方回合结束(−1) → 玩家回合（挡）→ …】⇒ 「2 层」实际只挡玩家 **1** 个回合。
///
/// 斗蛐蛐里两只都在 `CombatSide.Enemy`，而**左边 = 先手怪物**（`CricketDuelistPanel`：
/// `DuelSide.Left` ⇒ `CRICKET_FIRST_MONSTER` 先手）⇒ 实测顺序变成
/// 【灵魂异鱼出手(+2) → 对面的回合（挡）→ 这一方回合结束(−1) → 对面再打一次（挡）】
/// ⇒ 「2 层」实际挡对面 **2** 个回合，比原版强一倍。
/// 日志实证（2026-12-26 16:09，斗蛐蛐 预见观 vs 灵魂异鱼，异鱼在左）：
/// `16:09:06` FadeMove → `16:09:08/10` −1（第 9 回合）→ `16:09:15/17/19/21` 仍是 −1（第 10 回合）
/// → `16:09:24` 才恢复 −9。
///
/// 后手（右边）时顺序与原版一致（出手后马上 −1），所以**只对左边收紧成 1 层**。
/// 收紧点选在 `PowerCmd` 的两个汇合口（`Apply(PowerModel, …)` 与 `ModifyAmount`）——
/// 不改原版招式本身，动画/音效/`IsInvisible` 全都照跑。
/// </summary>
internal static class CricketSoulFyshIntangiblePatch
{
    private static int _logs;

    /// <summary>这条「无实体」是不是该被收紧成 1 层。</summary>
    private static bool ShouldClamp(PowerModel? power, Creature? target, Creature? applier, decimal amount)
    {
        try
        {
            if (power is not IntangiblePower) return false;
            if (amount <= 1m) return false;
            if (target?.Monster is not SoulFysh) return false;                  // 只认灵魂异鱼
            if (!ReferenceEquals(applier, target)) return false;                // 只认「它给自己上的」那次强化
            if (!ArenaCompat.NoRealPlayers || !ArenaCompat.CricketArena) return false;   // 只在斗蛐蛐里
            if (CricketDuelCompat.SideOf(target) != 0) return false;            // 0 = DuelSide.Left（先手）

            if (_logs++ < 10)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐：{target.Name} 在**左边**（先手）⇒ 这次「强化」的无实体" +
                           $"从 {amount:0.#} 层收紧成 1 层（原版那 2 层 = 挡玩家 1 回合；先手时" +
                           "它会被减一次之后还剩 1 层，等于挡对面 2 回合，比原版强一倍）");
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>`PowerCmd.Apply(ctx, power, target, amount, applier, cardSource, silent)` —— 首次施加的汇合口。</summary>
    [HarmonyPatch(typeof(PowerCmd), "Apply",
        new[]
        {
            typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext),
            typeof(PowerModel),
            typeof(Creature),
            typeof(decimal),
            typeof(Creature),
            typeof(CardModel),
            typeof(bool),
        })]
    internal static class ApplyPrefix
    {
        [HarmonyPrefix]
        private static void Prefix(PowerModel? power, Creature? target, ref decimal amount, Creature? applier)
        {
            try
            {
                if (ShouldClamp(power, target, applier, amount)) amount = 1m;
            }
            catch { /* 判不了就原样放行 */ }
        }
    }

    /// <summary>`PowerCmd.ModifyAmount(ctx, power, offset, applier, cardSource, silent)` —— 已有同名 power 时的叠加口。</summary>
    [HarmonyPatch(typeof(PowerCmd), "ModifyAmount")]
    internal static class ModifyAmountPrefix
    {
        [HarmonyPrefix]
        private static void Prefix(PowerModel? power, ref decimal offset, Creature? applier)
        {
            try
            {
                Creature? target = null;
                try { target = power?.Owner; } catch { target = null; }
                if (ShouldClamp(power, target, applier, offset)) offset = 1m;
            }
            catch { /* 判不了就原样放行 */ }
        }
    }
}
