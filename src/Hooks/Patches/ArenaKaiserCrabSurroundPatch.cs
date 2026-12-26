using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
/// // Rocket.AfterAddedToRoom
/// await PowerCmd.Apply&lt;SurroundedPower&gt;(ctx, base.CombatState.GetOpponentsOf(base.Creature), 1m, base.Creature, null);
/// await PowerCmd.Apply&lt;BackAttackRightPower&gt;(ctx, base.Creature, 1m, …);   // 火箭：从右侧绕背
/// // Crusher.AfterAddedToRoom
/// await PowerCmd.Apply&lt;BackAttackLeftPower&gt;(ctx, base.Creature, 1m, …);    // 碾碎爪：从左侧绕背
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
/// 彩虹机身上从来没有这层（实测日志：`PowerApply 诊断` 里只有 `BOSS_RAINBOW_POWER` / `DEXTERITY_POWER`，
/// 一次都没有 `SURROUNDED_POWER`，战斗结束的图标清理行里也没有它）。
/// 我们虽然给 `GetOpponentsOf` 挂了竞技场版（`ColosseumArenaTargetingPatch.OpponentsPatch`），
/// 但那一趟发生在**进房那一瞬**（`AfterAddedToRoom`），那时竞技场判据可能还没成立。
///
/// ==================== 修法 ====================
/// 1. `Rocket.AfterAddedToRoom` 之后缀：竞技场里立刻把「被夹击」贴给**异阵营**（幂等）；
/// 2. 慢车道再来一遍兜底（进房那一瞬判据没成立的场合），幂等、只在竞技场动手。
/// 两只钳子自己的 `BackAttackLeft/RightPower` 是原版照常给的，这里一个字节都不碰。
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

    /// <summary>场上只要还有活着的「火箭」，就保证它对面那一侧挂着「被夹击」（幂等）。</summary>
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
                if (c.Monster is Rocket) EnsureFor(c);
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>让 <paramref name="rocket"/> 对面那一侧的每只都吃到「被夹击」。</summary>
    internal static void EnsureFor(Creature? rocket)
    {
        try
        {
            if (rocket == null) return;
            if (!ArenaCompat.NoRealPlayers) return;

            var opponents = ArenaCompat.ArenaOpponents(rocket);
            if (opponents == null || opponents.Count == 0) return;

            foreach (var opp in opponents)
            {
                if (opp == null || opp.IsDead || !opp.IsAlive) continue;
                try { if (opp.GetPower<SurroundedPower>() != null) continue; } catch { /* 判不出来就照贴 */ }

                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    PowerCmd.Apply<SurroundedPower>(new ThrowingPlayerChoiceContext(), opp, 1m, rocket, null));

                if (Logged.Add(opp))
                {
                    Logger.Log($"[CharBoss] 竞技场夹击：{rocket.Name} ⇒ 给对面的 {opp.Name} 贴上「被夹击」" +
                               "（原版由火箭在 `AfterAddedToRoom` 用 `GetOpponentsOf` 贴，竞技场里那会贴到" +
                               "被藏起来的假玩家身上 ⇒ 碾碎爪 / 火箭的 ×1.5 一次都没发生过）");
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场夹击贴「被夹击」失败（忽略）: " + e.Message); }
    }
}
