using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗兽场死锁的兜底护栏**：`CombatManager.EndEnemyTurn` 之后一旦有 `MissingMethodException`
/// 从它那条链里冒出来，就把它吃掉，让回合循环能继续。
///
/// ============ 为什么需要这一层 ============
/// 日志实证（v0.2.1115，16:56:04）：
/// <code>
/// 敌方回合结束派发（BeforeSideTurnEnd）…
/// ⚠ MissingMethodException: Method not found: Task&lt;IEnumerable&lt;DamageResult&gt;&gt; CreatureCmd.Damage(…)
///   ↳ Test.Scripts.Patches.SceneEffectManager.ApplyForRound
///   ↳ Test.Scripts.Patches.SceneEffectRoundPatch.ApplyAfterTurn
///   ↳ ToxicPatch.ChainToxicProcessing ← WoundPatch.ChainWoundProcessing
///   ↳ CombatManager.EndEnemyTurn ← ExecuteEnemyTurn ← StartTurn ← RunTurnLoopAfter
/// </code>
/// 斗兽场的 Postfix 把 `EndEnemyTurnInternal` 的 `__result` 换成了
/// 「**原任务已经跑完** + 再做一次场景效果」。也就是说：
/// <list type="bullet">
/// <item>原版该做的都做完了（我们这边的「回合收尾耗时」日志也印证了）；</item>
/// <item>坏掉的只是它**额外那一截**。</item>
/// </list>
/// ⇒ 把那一截的异常吃掉，**不会丢任何原版步骤**，而回合循环不再被炸死。
///
/// 与 <see cref="ColosseumSceneEffectSkip"/> 的分工：
/// <list type="number">
/// <item>**源头层**（那一层）：给斗兽场的 `Postfix` 挂跳过前缀 ⇒ 那一步根本不被调用；</item>
/// <item>**兜底层**（本文件）：万一源头层没装上（程序集名/方法名哪天变了、或对方换了实现），
///   这里至少保证**战斗不会卡死**。</item>
/// </list>
/// 两层都只在**装了斗兽场**时才动，且只吃**斗兽场场景效果那一条** `MissingMethodException`
/// （按栈/消息里有没有 `SceneEffectManager` 判定），别的异常原样抛出 ⇒ **正常对局零影响**。
/// </summary>
[HarmonyPatch]
internal static class ColosseumEndEnemyTurnGuardPatch
{
    private static int _swallowed;
    private static long _lastLogTicks;

    /// <summary>找不到目标方法就整类跳过（Harmony 不会因此抛）。</summary>
    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    /// <summary>
    /// `private Task CombatManager.EndEnemyTurn(CombatTurnState)`。
    /// 按「名字 + 返回 Task」挑，**不引用 `CombatTurnState` 类型**（它是内部类型，直接写签名会编译不过），
    /// 也就不用担心哪天多出重载时 `AccessTools.Method` 抛 `AmbiguousMatchException`。
    /// </summary>
    internal static MethodBase? TargetMethod()
    {
        try
        {
            foreach (var m in typeof(CombatManager).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Instance | BindingFlags.Static))
            {
                if (m.Name != "EndEnemyTurn") continue;
                if (m.ReturnType != typeof(Task)) continue;
                return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    [HarmonyPostfix]
    private static void Postfix(ref Task __result)
    {
        if (__result == null) return;

        // 没装斗兽场 ⇒ 一个字节都不碰
        try { if (!Core.ColosseumCompat.Installed) return; }
        catch { return; }

        __result = Guard(__result);
    }

    private static async Task Guard(Task inner)
    {
        try
        {
            await inner;
        }
        catch (MissingMethodException e)
        {
            if (!LooksLikeColosseumSceneEffect(e)) throw;      // 不是那一条 ⇒ 原样抛出，别乱吞

            _swallowed++;
            long now = Environment.TickCount64;
            bool logNow = now - _lastLogTicks > 5000;
            if (logNow) _lastLogTicks = now;
            if (logNow)
            {
                try
                {
                    Logger.Log($"[CharBoss] 斗兽场护栏（兜底层）：吃掉了第 {_swallowed} 次「回合场景效果」异常" +
                               "（`SceneEffectManager` 调 `CreatureCmd.Damage` 的 7 参数重载，0.114 已移除）" +
                               "⇒ 敌方回合收尾照常完成、回合继续推进。" +
                               "如果这条一直在刷，说明源头层没装上（看有没有「斗兽场护栏（源头层）：已挂上」那行）");
                }
                catch { /* 忽略 */ }
            }

            // 顺手把源头层装上：以后连抛都不用抛
            try { ColosseumSceneEffectSkip.TryInstall(); } catch { /* 忽略 */ }
        }
    }

    /// <summary>这条异常是不是「斗兽场场景效果」那一条（按消息 + 栈判定）。</summary>
    private static bool LooksLikeColosseumSceneEffect(Exception e)
    {
        try
        {
            string msg = e.Message ?? "";
            string? stack = null;
            try { stack = e.StackTrace; } catch { stack = null; }
            string hay = msg + "\n" + (stack ?? "");
            return hay.Contains("SceneEffectManager", StringComparison.Ordinal)
                   || hay.Contains("SceneEffectRoundPatch", StringComparison.Ordinal)
                   || (hay.Contains("CreatureCmd", StringComparison.Ordinal)
                       && hay.Contains("Damage", StringComparison.Ordinal)
                       && hay.Contains("IEnumerable", StringComparison.Ordinal));
        }
        catch { return false; }
    }
}
