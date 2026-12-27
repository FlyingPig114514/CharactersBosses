#if STS2_113
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Patches;

/// <summary>
/// **Vantom（墨影幻灵）模组的 `DeferredDamageCommandPatch.Postfix` 抛空引用时兜一把**
/// （v0.2.1712，本地 0.115 日志实证：无色储的「超质量体」卡在空中）。
///
/// 实机短栈（v0.2.1711 才打出来的，之前只有 `NullReferenceException` 一个类型名）：
/// <code>
/// NullReferenceException ｜牌=SUPERMASSIVE
///   | Vantom.VantomCode.Patches.DeferredDamageCommandPatch.Postfix
///   | MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage_Patch7
///   | STS2RitsuLib.Combat.AttackHits.AttackHitHook.DamageAndAfterAttackHit
///   | MegaCrit.Sts2.Core.Commands.Builders.AttackCommand+&lt;ExecuteInternal&gt;d__95.MoveNext_Patch1
///   | --- AttackCommand.Execute ← Supermassive.OnPlay ← RitsuLib RunCardOnPlayHooks
/// </code>
/// Vantom 那个 Postfix 的第一句就是 `DeferredDamageFlow.Current.Value = __state.Parent;`
/// （`Frame` 是 class）⇒ `__state` 为空就是 NRE。**它一抛，这张牌的结算 Task 就整个挂掉**
/// （`Super massive.OnPlay` 的 await 收到异常）⇒ `CardPlay` 永不收尾 ⇒ 牌一直留在 `PileType.Play`
/// ⇒ 卡面永远停在半空（我们那条 `出牌未完成 6.0s：card=SUPERMASSIVE` 看门狗就是它）。
///
/// 这里用 **Finalizer** 兜住：**只吞「栈里有 Vantom」的 NullReferenceException**，别的一律原样抛。
/// 吞掉之后 `__result` 还是原版那次 `Damage` 返回的 Task（伤害本体早就结算完了，日志里
/// `效果追踪 HP Collector −0（格挡 3 …）` 就在它前面），调用方拿到正常结果 ⇒ 这张牌**正常收尾**。
/// 只在 0.113+ 有那个带 `ModifyDamageHookType` 的重载（0.111 没有 ⇒ 整段不参与）。
/// </summary>
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Damage),
    new[] { typeof(PlayerChoiceContext), typeof(IEnumerable<DamageTargetData>), typeof(decimal), typeof(ValueProp),
            typeof(Creature), typeof(CardModel), typeof(CardPlay), typeof(ModifyDamageHookType) })]
internal static class VantomDeferredDamageGuardPatch
{
    private static int _logs;

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception? __exception, ref Task<IEnumerable<DamageResult>> __result)
    {
        try
        {
            if (__exception == null) return null;
            if (__exception is not NullReferenceException) return __exception;

            string stack = string.Empty;
            try { stack = __exception.StackTrace ?? string.Empty; } catch { /* 忽略 */ }
            if (stack.IndexOf("Vantom", StringComparison.Ordinal) < 0) return __exception;   // 不是 Vantom ⇒ 原样抛

            // 别让调用方拿到 null Task（那会变成第二个 NRE）
            try
            {
                if (__result == null)
                    __result = Task.FromResult<IEnumerable<DamageResult>>(Array.Empty<DamageResult>());
            }
            catch { /* 忽略 */ }

            if (_logs++ < 12)
            {
                Logger.Log("[CharBoss] Vantom（墨影幻灵）的 DeferredDamageCommandPatch.Postfix 抛了空引用" +
                           "（__state 为空）⇒ 已吞掉这一次，让这张牌**正常收尾**" +
                           "（伤害本体早已结算完；不吞的话 CardPlay 永不结束 ⇒ 卡面卡在半空）");
            }
            return null;      // 吞掉 ⇒ 调用方继续走，CardPlay 正常收尾
        }
        catch
        {
            return __exception;
        }
    }
}
#endif
