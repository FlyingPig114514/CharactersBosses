using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 / 竞技场：帝皇蟹的「火箭 + 碾碎爪」要能夹击对面那只**
/// （用户 2026-12-26：「能不能让火箭和碾碎爪夹击彩虹机？」）。
///
/// ==================== 原版是怎么「夹击」的（反编译） ====================
/// <code>
/// // Rocket.AfterAddedToRoom（火箭 = 右钳）
/// await PowerCmd.Apply&lt;SurroundedPower&gt;(ctx, base.CombatState.GetOpponentsOf(base.Creature), 1m, base.Creature, null);
/// await PowerCmd.Apply&lt;BackAttackRightPower&gt;(ctx, base.Creature, 1m, …);   // 从右侧绕背
/// // Crusher.AfterAddedToRoom（碾碎爪 / 粉碎爪 = 左钳）
/// await PowerCmd.Apply&lt;BackAttackLeftPower&gt;(ctx, base.Creature, 1m, …);    // 从左侧绕背
///
/// // SurroundedPower.ModifyDamageMultiplicative（×1.5）
/// Facing == Right &amp;&amp; dealer 有 BackAttackLeftPower  ⇒ 1.5   （碾碎爪夹击）
/// Facing == Left  &amp;&amp; dealer 有 BackAttackRightPower ⇒ 1.5   （火箭夹击）
/// </code>
/// 也就是：**火箭负责把「被夹击」(`SurroundedPower`) 贴到对手身上**，之后两只钳子谁的朝向对上谁就 ×1.5。
///
/// ==================== 斗蛐蛐里为什么没发生 ====================
/// 竞技场里两只斗士都在 `CombatSide.Enemy`，`GetOpponentsOf(火箭)` 原版只会给**玩家侧**
/// （斗蛐蛐那个被藏起来的假铁甲，血条都看不见）⇒ 「被夹击」贴到了假玩家身上 ⇒
/// 对面那只（例：彩虹机）身上从来没有这层（实测日志：`PowerApply 诊断` 里只有
/// `BOSS_RAINBOW_POWER` / `DEXTERITY_POWER`，一次都没有 `SURROUNDED_POWER`）。
/// 我们虽然给 `GetOpponentsOf` 挂了竞技场版（`ColosseumArenaTargetingPatch.OpponentsPatch`），
/// 但那一趟发生在**进房那一瞬**（`AfterAddedToRoom`），那时竞技场判据可能还没成立。
///
/// ==================== 修法 ====================
/// ★ v0.2.1674（用户：「让这两个也会贴夹击（直接召唤的碾碎爪和火箭没有模型，必须用这个）」）：
/// **不再按怪物类名认**（斗蛐蛐图鉴里那两条「粉碎爪（左钳）/ 火箭（右钳）」是从「帝皇蟹分体」注册进来的，
/// 运行时那个怪物的类型不一定是原版 `Rocket` / `Crusher`）——改成按**它们身上的绕背能力**认：
/// 谁身上有 `BackAttackRightPower`（火箭）或 `BackAttackLeftPower`（碾碎爪），它的对面就该有「被夹击」。
/// 慢车道每 500ms 扫一遍，缺就补（幂等）；进房那一下（`Rocket.AfterAddedToRoom`）也顺手补一次。
/// 两只钳子自己的绕背能力是原版照常给的，这里一个字节都不碰。
/// 正常对局里 `ArenaCompat.NoRealPlayers` 恒 false ⇒ 一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(Rocket), nameof(Rocket.AfterAddedToRoom))]
internal static class ArenaKaiserCrabSurroundPatch
{
    [HarmonyPostfix]
    private static void Postfix(Rocket __instance)
    {
        try { ArenaKaiserCrabSurround.EnsureFor(__instance?.Creature); }
        catch { /* 纯兜底 */ }
    }
}

/// <summary>「被夹击」(`SurroundedPower`) 在竞技场里该贴给谁 —— 见 <see cref="ArenaKaiserCrabSurroundPatch"/>。</summary>
internal static class ArenaKaiserCrabSurround
{
    private static readonly HashSet<Creature> Logged = new();
    private static long _lastScanTicks;

    /// <summary>场上只要还有活着的帝皇蟹钳子，就保证它对面那一侧挂着「被夹击」（幂等）。</summary>
    internal static void EnsureAll()
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return;
            long now = Environment.TickCount64;
            if (now - _lastScanTicks < 500) return;         // 慢车道本身已经够慢，再加一道节流
            _lastScanTicks = now;

            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.IsDead || !c.IsAlive) continue;
                if (IsCrabClaw(c)) EnsureFor(c);
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>这只生物是不是帝皇蟹的钳子（火箭 / 碾碎爪）—— 按它身上那层「绕背」能力认。</summary>
    private static bool IsCrabClaw(Creature? c)
    {
        try
        {
            if (c == null) return false;
            if (c.GetPower<BackAttackRightPower>() != null) return true;   // 火箭（右钳）
            if (c.GetPower<BackAttackLeftPower>() != null) return true;    // 碾碎爪（左钳）
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>让这只钳子对面那一侧的每只都吃到「被夹击」。</summary>
    internal static void EnsureFor(Creature? claw)
    {
        try
        {
            if (claw == null) return;
            if (!ArenaCompat.NoRealPlayers) return;
            if (!IsCrabClaw(claw)) return;

            var opponents = ArenaCompat.ArenaOpponents(claw);
            if (opponents == null || opponents.Count == 0) return;

            foreach (var opp in opponents)
            {
                if (opp == null || opp.IsDead || !opp.IsAlive) continue;
                try { if (opp.GetPower<SurroundedPower>() != null) continue; } catch { /* 判不出来就照贴 */ }

                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    PowerCmd.Apply<SurroundedPower>(new ThrowingPlayerChoiceContext(), opp, 1m, claw, null));

                if (Logged.Add(opp))
                {
                    Logger.Log($"[CharBoss] 竞技场夹击：{claw.Name} ⇒ 给对面的 {opp.Name} 贴上「被夹击」" +
                               "（原版由火箭在 `AfterAddedToRoom` 用 `GetOpponentsOf` 贴，竞技场里那会贴到" +
                               "被藏起来的假玩家身上 ⇒ 碾碎爪 / 火箭的 ×1.5 一次都没发生过）");
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场夹击贴「被夹击」失败（忽略）: " + e.Message); }
    }
}
