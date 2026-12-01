using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// **预览期间的规范模型异常兜底**（用户 2026-12-04：地精小队「无情 → 非凡技艺+」必卡）。
///
/// 现场（`mod_log.txt`，v0.2.1051 的全栈）：
/// <code>
/// CanonicalModelException: Canonical model of type …Powers.StrengthPower used in incorrect place.
///   at AbstractModel.AssertMutable()
///   at PowerModel.get_Owner()
///   at Gremlins.GremlinsCode.Powers.UnforgivingPower.ModifyPowerAmountGivenMultiplicative(…)
///   at Hook.ModifyPowerAmountGiven(…)
///   at DynamicVars.PowerVar`1.UpdateCa…            ← 卡面/预览路径
/// </code>
/// 也就是：**卡面预览**（`PowerVar.UpdateCardPreview`）也会走 `Hook.ModifyPowerAmountGiven`，
/// 而崩坠的「无情」在这个钩子里读了 `power.Owner`（canonical 实例 ⇒ `AssertMutable` 抛异常）。
/// 异常发生在预览链里被吞成「未观察的任务异常」⇒ 那条链永远不返回 ⇒ 玩家结束回合后
/// 「切到她」不完成 ⇒ Boss 回合开不起来、牌悬在半空。
///
/// 我们这边能做的是**别让它把整条链带死**：这个 Harmony finalizer 在异常发生处把它咽掉、
/// 并返回「不做修正」的原始数值（等于这一次的加成不生效，只是预览数字可能偏 1 点），
/// 同时打一行带牌名的 ⚠ —— 绝不把异常漏进 await 链。
///
/// ⚠ 根因仍在崩坠那段读 `power.Owner` 的写法（已建议他们判 `IsMutable` / 改用 `target`/`giver`）。
/// </summary>
[HarmonyPatch]
internal static class PowerAmountPreviewSafetyPatch
{
    private static int _logs;

    [HarmonyTargetMethod]
    internal static System.Reflection.MethodBase? Target()
    {
        try
        {
            // 只挑带 `modifiers` 出参的那个重载（1.11 只有这一个）
            foreach (var m in typeof(Hook).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (m.Name != nameof(Hook.ModifyPowerAmountGiven)) continue;
                var ps = m.GetParameters();
                if (ps.Length == 7 && ps[6].ParameterType.IsByRef) return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>异常兜底：吞掉、返回原始 amount、记一行。</summary>
    [HarmonyFinalizer]
    private static Exception? Finalizer(Exception? __exception, PowerModel power,
                                        decimal amount, Creature? target, ref decimal __result)
    {
        if (__exception == null) return null;
        try
        {
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] ⚠ 预览钩子异常已兜住（不影响战斗）：{__exception.GetType().Name}：" +
                           $"{__exception.Message} ｜power={(power == null ? "?" : SafeEntry(power))} " +
                           $"target={(target == null ? "?" : target.Name)} ⇒ 这一次的修正按「不生效」处理");
            }
            __result = amount;      // 不做修正
            return null;            // 吞掉异常
        }
        catch { return null; }
    }

    private static string SafeEntry(PowerModel? power)
    {
        try { return power?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}
