using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;

namespace CharacterBosses.Patches;

/// <summary>
/// **替「斗兽场 / Colosseum（工坊 3776808522，程序集 `mvm`）」补齐它对 0.114 的兼容。**
///
/// == 现象（用户 2026-12-07 截图）==
/// 游戏弹「模组mvm的程序集DLL初始化失败！」，我们自己的日志里抓到它的启动期异常：
/// <code>
/// ⚠ 启动期异常#8: HarmonyException: Patching exception in method
///   Test.Scripts.Patches.SealOfGoldLotteryPatch::TargetMethod()
///   ← TargetMethod() returned an unexpected result: null
/// </code>
///
/// == 根因（反编译 + 对照 0.114.0 的 sts2.dll）==
/// 它的 `SealOfGoldLotteryPatch.TargetMethod()` 找的是
/// <code>
/// AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), "OnTryPurchase", null, null)
/// </code>
/// 而 **0.114.0 里这个方法改名了**：
/// <list type="bullet">
/// <item>旧：`MerchantRelicEntry.OnTryPurchase(...)`</item>
/// <item>新：`MerchantRelicEntry.OnTryPurchaseInternal(MerchantInventory inventory, bool ignoreCost)`
///       → 返回 `Task&lt;(bool, int)&gt;`（基类 `MerchantEntry` 里是 abstract，`MerchantRelicEntry` 里是具体实现）</item>
/// </list>
/// 反射拿到 null ⇒ 该补丁类挂不上 ⇒ Harmony 抛异常 ⇒ 它的整个 `Initialize` 中断
/// ⇒ 那个「程序集DLL初始化失败」的红字，`mvsfight` 等命令也全部没注册上。
///
/// == 本补丁做的事（不改它的文件，只在运行期把「目标方法」换掉）==
/// 给它的 `TargetMethod()` 挂一个 **Prefix**：直接返回
/// `AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), "OnTryPurchaseInternal", …)` 并跳过原实现。
///
/// 为什么这样是安全的（逐条核对过它的 Postfix 签名）：
/// <code>
/// [HarmonyPostfix] private static void Postfix(MerchantRelicEntry __instance, ref Task&lt;(bool,int)&gt; __result)
///     → if (__instance.Model is SealOfGold) __result = PayLottery(__result, player);
/// </code>
/// · `__instance` 仍是 `MerchantRelicEntry` ✔；
/// · `__result` 仍是 `Task&lt;(bool,int)&gt;` ✔（新旧方法返回值同型）；
/// · 它读的 `MerchantEntry._player` 字段在 0.114.0 里**仍然存在** ✔。
/// 也就是说它这套逻辑本身就是「买遗物之后抽个奖」，只是目标方法改了名，换过去语义不变。
///
/// ⚠ 只在**检测到 `mvm` 程序集**时才动手；找不到类型 / 找不到新方法名 ⇒ 一行日志 + 什么都不做。
/// ⚠ 与「斗蛐蛐（`CricketFightMod`）」**毫无关系**，那次适配一个字都没动。
/// </summary>
internal static class ColosseumLegacyLookupCompat
{
    private const string ColosseumAssembly = "mvm";
    private const string LegacyTargetType = "Test.Scripts.Patches.SealOfGoldLotteryPatch";
    private const string LegacyMethodName = "TargetMethod";
    private const string OldGameMethod = "OnTryPurchase";
    private const string NewGameMethod = "OnTryPurchaseInternal";

    private static bool _installed;
    private static bool _finished;          // 试过且不会再变（装上了 / 对方没装 / 结构不符）
    private static int _attempts;

    /// <summary>本补丁是否已挂上（诊断用）。</summary>
    internal static bool Installed => _installed;

    /// <summary>
    /// 试着安装。**幂等**，可以每帧调几次（前 900 次之后就不再试）。
    /// 之所以要重试：我们和它谁先初始化不确定 —— 它可能在第一帧之后才 `PatchAll`。
    /// </summary>
    internal static void TickRetry()
    {
        if (_finished || _installed) return;
        if (_attempts++ > 900) { _finished = true; return; }
        TryInstall();
    }

    internal static void TryInstall()
    {
        if (_installed || _finished) return;
        try
        {
            var asm = FindColosseumAssembly();
            if (asm == null) return;                     // 没装斗兽场：什么都不做（也不标 finished，它可能后加载）

            var patchType = asm.GetType(LegacyTargetType, throwOnError: false);
            if (patchType == null) { Finish("[CharBoss] 斗兽场兼容：没找到 SealOfGoldLotteryPatch（版本变了？）⇒ 跳过"); return; }

            var target = patchType.GetMethod(LegacyMethodName,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (target == null || target.ReturnType != typeof(MethodBase))
            {
                Finish("[CharBoss] 斗兽场兼容：TargetMethod 签名不符 ⇒ 跳过");
                return;
            }

            // 新方法必须真的存在，否则装了也没用
            var replacement = AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), NewGameMethod, null, null);
            if (replacement == null)
            {
                Finish($"[CharBoss] 斗兽场兼容：本版游戏里没有 MerchantRelicEntry.{NewGameMethod} ⇒ 跳过");
                return;
            }

            var harmony = new Harmony(ModEntry.ModId);
            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(ColosseumLegacyLookupCompat), nameof(FixTargetPrefix)));

            _installed = true;
            _finished = true;
            Logger.Log($"[CharBoss] 斗兽场兼容：已把 {LegacyTargetType}.{LegacyMethodName} 的目标从 " +
                       $"{OldGameMethod} 改指到 {NewGameMethod}（0.114.0 把它改名了）—— " +
                       $"这样它的「金印抽奖」补丁能正常挂上，它的 Initialize 不会再整段失败");
        }
        catch (Exception e)
        {
            Finish($"[CharBoss] 斗兽场兼容：安装失败（忽略，不影响本模组）: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Finish(string log)
    {
        _finished = true;
        try { Logger.Log(log); } catch { /* 忽略 */ }
    }

    /// <summary>替换掉它 `TargetMethod()` 的返回值（并跳过原实现）。</summary>
    private static bool FixTargetPrefix(ref MethodBase __result)
    {
        try
        {
            var replacement = AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), NewGameMethod, null, null);
            if (replacement == null) return true;        // 拿不到就交还原实现（让它自己报错）
            __result = replacement;
            try { Logger.Log($"[CharBoss] 斗兽场兼容：TargetMethod() → 返回 {NewGameMethod}"); } catch { }
            return false;                                 // 跳过原实现（原实现只会返回 null）
        }
        catch { return true; }
    }

    private static Assembly? FindColosseumAssembly()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = null;
                try { name = asm.GetName().Name; } catch { /* 动态程序集 */ }
                if (name == null) continue;
                if (name.Equals(ColosseumAssembly, StringComparison.OrdinalIgnoreCase)) return asm;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
