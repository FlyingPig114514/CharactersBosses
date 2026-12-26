using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1661（用户 2026-12-26：「储君给仪式兽上的临时减力（星灭）好像在它下次攻击前就消失了？」）：
/// **斗蛐蛐里「临时减力量」要多撑一轮**，让它真的盖住被上 debuff 那位**下一次出手**。
///
/// ## 反编译（0.115）
/// `DyingStar`（星灭）= 攻击 + `PowerCmd.Apply&lt;DyingStarPower&gt;(enemy, 9)`，
/// 而 `DyingStarPower : TemporaryStrengthPower`（`IsPositive = false`）。到期逻辑在基类：
/// ```csharp
/// public override async Task AfterSideTurnEnd(ctx, CombatSide side, IEnumerable&lt;Creature&gt; participants)
/// {
///     if (participants.Contains(base.Owner)) {
///         await PowerCmd.Remove(this);
///         await PowerCmd.Apply&lt;StrengthPower&gt;(Owner, -Sign * Amount, Owner, null);   // 把力量还回去
///     }
/// }
/// ```
/// 原版里两边阵营不同：她在**敌方回合**给玩家上 ⇒ 玩家回合结束时（`side == Player`，participants 含玩家）
/// 才到期 ⇒ 那 9 点减力正好盖住玩家**这一回合**的出牌。
///
/// ## 为什么斗蛐蛐里提前没了
/// 斗蛐蛐**双方都在 `CombatSide.Enemy`**（敌我只看它的 `DuelSlot`）：她在敌方回合里给仪式兽上完减力，
/// 同一个**敌方回合结束**（`AfterSideTurnEnd(Enemy)`，participants 里同时含两只斗士）就把它到期掉了
/// ⇒ 仪式兽**下一次出手时力量已经还原** ⇒ 这 9 点减力完全没发挥作用。
///
/// ## 修法
/// 斗蛐蛐里对「怪物身上、且是减益的 `TemporaryStrengthPower`」**跳过第一次到期**（记一份引用集合，
/// 第二次就照常到期）：
///   · 上完 debuff 的那个敌方回合末 ⇒ 不还原（力量继续 −9）；
///   · 下一个敌方回合末（此时仪式兽已经出过手）⇒ 正常到期、把力量还回去。
/// 于是「本回合减 9 点力量」对**被上 debuff 的那只怪的下一次攻击**真的生效 —— 和玩家在原版里一样。
///
/// ⚠ 只在斗蛐蛐对局里、且只对**减益**（`PowerType.Debuff`）生效 ⇒ 加力量的临时牌（如药水类）不受影响，
///   正常对局、斗兽场一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketTemporaryDebuffPatch
{
    /// <summary>已经为它跳过过一次到期的 power（引用比较；power 被移除后自然失效）。</summary>
    private static readonly HashSet<PowerModel> Skipped = new(ReferenceEqualityComparer.Instance);

    private static int _logs;

    [HarmonyPatch(typeof(TemporaryStrengthPower), nameof(TemporaryStrengthPower.AfterSideTurnEnd))]
    [HarmonyPrefix]
    public static bool AfterSideTurnEndPrefix(TemporaryStrengthPower __instance,
                                             IEnumerable<Creature> participants, ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            if (!Core.CricketDuelCompat.ActiveNow) return true;         // 只在斗蛐蛐对局里

            bool debuff;
            try { debuff = __instance.Type == PowerType.Debuff; } catch { debuff = false; }
            if (!debuff) return true;                                   // 只拦「减力量」，加力量的临时牌不动

            Creature? owner = null;
            try { owner = __instance.Owner; } catch { owner = null; }
            if (owner?.Monster == null) return true;                    // 只对怪物（斗蛐蛐里的两只斗士）

            bool inParticipants = false;
            if (participants != null)
            {
                foreach (var c in participants)
                {
                    if (ReferenceEquals(c, owner)) { inParticipants = true; break; }
                }
            }
            if (!inParticipants) return true;                           // 本来就不该到期 ⇒ 交原版

            if (Skipped.Add(__instance))
            {
                __result = Task.CompletedTask;
                if (_logs++ < 16)
                {
                    string who = "?";
                    try { who = owner.Name ?? "?"; } catch { /* 忽略 */ }
                    int amount = 0;
                    try { amount = (int)Math.Round((double)__instance.Amount); } catch { /* 忽略 */ }
                    Logger.Log($"[CharBoss] 斗蛐蛐临时减力：{who} 身上那 {amount} 点（{__instance.GetType().Name}）" +
                               "先不还原 ⇒ 撑到它下一次出手之后" +
                               "（斗蛐蛐两边都在敌方侧，按原版会在同一个回合末就被到期掉）");
                }
                return false;
            }
            Skipped.Remove(__instance);
            return true;                                                // 第二次 ⇒ 照常到期
        }
        catch { return true; }
    }
}
