using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **「触媒」（`AccelerantPower`）在多人局里要对「所有对手」求和，不能被「跟踪锁定」收窄**（v0.2.1731）。
///
/// 玩家反馈（2026-12-29，2 人局 · 一层 血肉骨 + 预见观）：
///   「联机触媒不能触发；**锁定我的可以触发，锁定好友的无法触发**」。
///
/// 根因：反编译 0.115 <c>PoisonPower.TriggerCount</c>（私有 getter，<c>Trigger()</c> 与
/// <c>CalculateTotalDamageNextTurn()</c> 都读它）：
/// <code>
/// var opp = Owner.CombatState.GetOpponentsOf(Owner).Where(c =&gt; c.IsAlive);
/// return Math.Min(Amount, 1 + opp.Sum(a =&gt; a.GetPowerAmount&lt;AccelerantPower&gt;()));
/// </code>
/// 而 <see cref="ShadowPetNotAnOpponentPatch"/> 在 <c>CombatState.GetOpponentsOf</c> 上给
/// **我们的 Boss** 挂了「对手列表只留它锁定的那名玩家」的收窄（那条是为随机选靶加的）⇒
/// 中毒主人是 Boss 时，求和只剩锁定玩家那一份触媒 ⇒ 另一位玩家打出的触媒一层都不算。
/// 日志实证（房主端 17:19:01，同一秒玩家刚打出触媒）：
/// <code>
/// 选靶收窄：WATCHER_FORESIGHT_BOSS 的对手列表只留锁定玩家（原来 2 项 → 1）
/// 吞噬生命钩子：power=ACCELERANT_POWER amount=2 目标=P#5c9839 …（他是被 血肉骨 锁定的那位）
/// </code>
/// 而 预见观 锁的是另一位玩家 ⇒ 那 2 层触媒对 预见观 身上的中毒完全没起作用。
///
/// 修法：只在「确实会被收窄」（= 中毒主人是我们自己的 Boss，且场上有 ≥2 名真人玩家）时接管这个
/// getter，改用 <see cref="HittableEnemiesSidePatch.UnnarrowedOpponentsOf"/> 求和。
/// 单人局 / 中毒主人在玩家侧 / 其它模组的 Boss ⇒ 直接放行原版，一个字节都不动。
/// </summary>
[HarmonyPatch(typeof(PoisonPower), "TriggerCount", MethodType.Getter)]
public static class PoisonTriggerCountNoNarrowPatch
{
    private static int _logs;

    /// <summary>「挂上了」这条只打一次（确认 Harmony 真的绑到了那个私有 getter 上）。</summary>
    private static int _bindLogs;

    [HarmonyPrefix]
    public static bool Prefix(PoisonPower __instance, ref int __result)
    {
        try
        {
            var owner = __instance?.Owner;
            if (owner == null) return true;
            if (_bindLogs++ == 0)
            {
                Logger.Log($"[CharBoss] 触媒结算接管已挂上（PoisonPower.TriggerCount）：本次运行第一次被调到" +
                           $"（中毒主人={owner.Name}、真人玩家 {Core.BossLockOn.RealPlayerCount(owner.CombatState)} 人 ⇒ " +
                           $"{(owner.Monster is CharBossMonster && Core.BossLockOn.RealPlayerCount(owner.CombatState) >= 2 ? "接管" : "走原版")}）");
            }
            // 只有「我们的 Boss 当中毒主人」才会被收窄（收窄那道闸门就是这么判的）
            if (owner.Monster is not CharBossMonster) return true;
            if (Core.BossLockOn.RealPlayerCount(owner.CombatState) < 2) return true;   // 单人：原版完全一样

            int amount = 0;
            try { amount = Math.Max(0, __instance!.Amount); } catch { return true; }

            int extra = 0;
            foreach (var other in HittableEnemiesSidePatch.UnnarrowedOpponentsOf(owner))
            {
                if (other == null || !other.IsAlive) continue;
                try { extra += other.GetPowerAmount<AccelerantPower>(); } catch { /* 这一只读不到就当 0 */ }
            }

            int narrowed = Math.Min(amount, 1);          // 被收窄时原版只能算出这一格
            __result = Math.Min(amount, 1 + Math.Max(0, extra));

            if (_logs++ < 24)
            {
                Logger.Log($"[CharBoss] 触媒结算（不收窄）：{owner.Name} 中毒 {amount} 层 + " +
                           $"全部对手触媒 {extra} 层 ⇒ 触发 {__result} 次（收窄时只有 {narrowed} 次）");
            }
            return false;
        }
        catch (Exception e)
        {
            if (_logs++ < 4) Logger.Log("[CharBoss] 触媒结算接管失败，按原版走: " + e.Message);
            return true;
        }
    }
}
