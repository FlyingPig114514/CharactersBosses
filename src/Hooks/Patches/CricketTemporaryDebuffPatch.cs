using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// 斗蛐蛐里「本回合减力量」（`TemporaryStrengthPower` 的**减益**：尖啸 /  shackling 药水 / 星灭 …）
/// 的持续时长 —— 只在「被上 debuff 那位**本回合已经出过手**」时多撑一轮。
///
/// ## 反编译（斗蛐蛐 0.5.25 / 原版 0.115）
/// 原版 `TemporaryStrengthPower.AfterSideTurnEnd`：`participants.Contains(Owner)` ⇒ 当场到期、把力量还回去。
/// 原版里双方阵营不同，所以「玩家给怪上」⇒ 敌方回合末到期 ⇒ 正好盖住怪这一次出手。
/// 斗蛐蛐**两只斗士都在 `CombatSide.Enemy`** ⇒ 敌方回合末两只都在 participants 里 ⇒ 刚上完就到期。
///
/// 斗蛐蛐自己的处理（`CricketArena.NotePowerApplied`，`StatusAssistApplyPatch` 里调）：
/// ```csharp
/// if (施加者与目标分属左右 && HasActedThisRound(target)) DeferredTurnTicks.Add(power);
/// ```
/// 即**只**在目标已经出过手时（= 施加者是**后手/右边**）延迟一次时长结算 —— 那条路管的是
/// 虚弱/易伤/脆弱/中毒这类「时长型」power，`TemporaryStrengthPower` 走的是 `AfterSideTurnEnd`，它不管。
///
/// ## v0.2.1661 的错（用户 2026-12-30：「本回合减少敌方力量的持续时间不正确 —— 角色 Boss 在左边（先手）时
/// 应与正常玩家相同」）
/// 当时无条件「跳过第一次到期」。可**先手（左边）**出手时，被上 debuff 的那位**本回合还没出手** ⇒
/// 它这一轮的攻击本来就该吃到减力，vanilla 在敌方回合末到期是对的；无条件延后 ⇒ 减力多撑了一整轮
/// （日志实证 v0.2.1739：炼药猎（左）第 1 回合的尖啸 −6，到第 2 轮腐化之心出手时**还在**）。
///
/// ## 现在的规则（= 斗蛐蛐自己的口径 = 用户口径）
///   · 目标**已经**出过手（施加者 = 右边/后手）⇒ 跳过第一次到期（撑到它下一次出手之后）；
///   · 目标**还没**出手（施加者 = 左边/先手）⇒ **不跳**，照原版在本回合末到期 ⇒ 与正常玩家一致。
///
/// ⚠ 只在斗蛐蛐对局里、只对**减益**（`PowerType.Debuff`）的 `TemporaryStrengthPower` 生效 ⇒
///   平时 / 斗兽场一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketTemporaryDebuffPatch
{
    /// <summary>施加那一刻就判定好的「这一个 power 可以跳过第一次到期」集合（引用比较）。</summary>
    private static readonly HashSet<PowerModel> Deferred = new(ReferenceEqualityComparer.Instance);

    private static int _logs;

    /// <summary>
    /// 施加时判定（`PowerCmd.Apply` 后置，与斗蛐蛐自己的 `StatusAssistApplyPatch` 同一个挂点）：
    /// 目标本回合已经出过手 ⇒ 记下这个名字，等它第一次到期时跳过。
    /// </summary>
    [HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Apply), new[]
    {
        typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature), typeof(decimal),
        typeof(Creature), typeof(CardModel), typeof(bool),
    })]
    [HarmonyPostfix]
    private static void ApplyPostfix(PowerModel power, Creature target, Creature? applier)
    {
        try
        {
            if (power == null || target == null) return;
            if (!Core.CricketDuelCompat.ActiveNow) return;              // 只在斗蛐蛐对局里
            if (power is not TemporaryStrengthPower) return;
            try { if (power.Type != PowerType.Debuff) return; } catch { return; }
            if (target.Monster == null) return;                         // 只对怪物（两只斗士）
            if (ReferenceEquals(applier, target)) return;               // 自己给自己上的不算

            // 施加者与目标得是**对面**那两只（斗蛐蛐的判据；认不出哪一边就先按「对面」算）
            int sideOfApplier = Core.CricketDuelCompat.SideOf(applier);
            int sideOfTarget = Core.CricketDuelCompat.SideOf(target);
            if (sideOfApplier >= 0 && sideOfTarget >= 0 && sideOfApplier == sideOfTarget) return;

            // ★ 关键：目标**还没出手**（施加者 = 左/先手）⇒ 交原版（本回合末到期，与正常玩家一致）
            if (!Core.CricketDuelCompat.HasActedThisRound(target)) return;

            if (Deferred.Add(power) && _logs++ < 12)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐临时减力：{NameOf(target)} 本回合已经出过手 ⇒ 刚上的那 {AmountOf(power)} 点" +
                           $"（{power.GetType().Name}）多撑一轮（下一个回合末才把力量还回去）");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 到期那一下：只有施加时登记过的那些才跳过第一次（其余照原版 —— 含**先手**施加的全部）。
    /// </summary>
    [HarmonyPatch(typeof(TemporaryStrengthPower), nameof(TemporaryStrengthPower.AfterSideTurnEnd))]
    [HarmonyPrefix]
    private static bool AfterSideTurnEndPrefix(TemporaryStrengthPower __instance,
                                             IEnumerable<Creature> participants, ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            if (!Core.CricketDuelCompat.ActiveNow) return true;         // 只在斗蛐蛐对局里

            bool debuff;
            try { debuff = __instance.Type == PowerType.Debuff; } catch { debuff = false; }
            if (!debuff) return true;                                   // 加力量的临时牌一律不动

            Creature? owner = null;
            try { owner = __instance.Owner; } catch { owner = null; }
            if (owner?.Monster == null) return true;                    // 只对怪物（两只斗士）

            bool inParticipants = false;
            if (participants != null)
            {
                foreach (var c in participants)
                {
                    if (ReferenceEquals(c, owner)) { inParticipants = true; break; }
                }
            }
            if (!inParticipants) return true;                           // 本来就不该到期 ⇒ 交原版

            // ★ v0.2.1740：只有「施加时目标已经出过手」的才跳过（一回合一次，第二次照常到期）
            if (!Deferred.Remove(__instance)) return true;

            __result = Task.CompletedTask;
            if (_logs++ < 12)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐临时减力：{NameOf(owner)} 身上那 {AmountOf(__instance)} 点" +
                           $"（{__instance.GetType().Name}）先不还原 ⇒ 撑到它下一次出手之后" +
                           "（施加时它这一回合已经出过手）");
            }
            return false;
        }
        catch { return true; }
    }

    private static string NameOf(Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }

    private static string AmountOf(PowerModel? p)
    {
        try { return p == null ? "?" : Math.Round((double)p.Amount).ToString("0.##"); } catch { return "?"; }
    }
}
