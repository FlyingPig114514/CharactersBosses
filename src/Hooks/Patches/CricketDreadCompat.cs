// ⚠ `AscensionHelper.IsDread()` / `RunManager.IsDread()` 是 **0.115 才有的 API**
//   （111 / 113 的参考程序集里没有，111 目标编不过 ⇒ 整个文件只在 115 目标里编译）。
#if STS2_115
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1657（用户 2026-12-26：「能不能把原版怪物（boss）也改成恐惧模式的版本？
///   ……每个 boss 都是有自己的恐惧模式强化的，比如仪式兽血量 +30，横冲直撞提供的力量变为 3，
///   2 阶段获得 2 仪式」）：**斗蛐蛐对局里让原版怪也按「恐惧模式」算**。
///
/// ## 原版怎么做的（反编译 0.115 `sts2.dll`）
/// ```
/// AscensionHelper.IsDread()  →  RunManager.Instance.IsDread()
/// RunManager.IsDread()       →  IsInProgress && State.GameMode == GameMode.Dread
/// ```
/// 每个怪自己的恐惧版数值就是 `IsDread()` 分支，例如 `CeremonialBeast`（仪式兽）：
/// ```csharp
/// MinInitialHp => GetValueIfAscension(AscensionLevel.ToughEnemies, 262, 252)
///                 + (AscensionHelper.IsDread() ? 30 : 0);      // ← 用户说的「血量 +30」
/// if (!AscensionHelper.IsDread()) { … }                        // ← 横冲直撞的力量 3 / 二阶段 2 层仪式
/// ```
/// 斗蛐蛐自己造的那一局是 `GameMode.Standard` ⇒ 这些分支全是关的。
/// （它倒是把 `AscensionHelper.HasAscension` 强制成 true 了 —— 见它自己的 `AscensionA10Patch` ——
///   所以**进阶 A10 那一档**在斗蛐蛐里本来就是开着的，缺的只有「恐惧」这一档。）
///
/// ## 做法
/// 给 `AscensionHelper.IsDread()` 与 `RunManager.IsDread()` 各挂一个前缀，**只在斗蛐蛐对局里**
/// 返回 true。两处都挂是因为前者只有两行转发、容易被 JIT 内联掉（本项目 `BuffFromPlay` 踩过同样的坑）。
/// ⚠ 照斗蛐蛐自己的口径：它正在「按 A0 评估」时（`CricketArena.ForceA0Evaluation`）不 override，
///   交回原版判定。
/// ⚠ 对局之外一律放行（`CricketModState.Active` 恒为 false）⇒ 正常对局 / 地图 / 图鉴零影响。
///
/// 副作用（已知、可接受）：个别只看 `IsDread()` 的界面/文案在斗蛐蛐里也会按恐惧模式显示。
/// `DreadRunModel`（支配那套）**不会**因此生效 —— 它是 `RunState` 的 `RunModel` 实例，
/// 斗蛐蛐那局挂的还是标准模式那份。
/// </summary>
[HarmonyPatch]
internal static class CricketDreadCompat
{
    /// <summary>斗蛐蛐正在按 A0 评估（它自己 `AscensionA10Patch` 里也是这个口径放行）。</summary>
    private static bool Suppressed
    {
        get
        {
            try { return Core.CricketDuelCompat.ForceA0Evaluation; }
            catch { return false; }
        }
    }

    private static bool Override(ref bool __result)
    {
        try
        {
            if (Suppressed) return true;
            if (!Core.CricketDuelCompat.ActiveNow) return true;
            __result = true;
            return false;
        }
        catch { return true; }
    }

    [HarmonyPatch(typeof(AscensionHelper), nameof(AscensionHelper.IsDread))]
    [HarmonyPrefix]
    public static bool IsDreadPrefix(ref bool __result) => Override(ref __result);

    // ⚠ `RunManager.IsDread()` 是**实例**方法（前缀不写 __instance 也行）；真值来源就在它这里，
    //   所以两处都挂：万一 `AscensionHelper.IsDread()` 被内联，这条还能接住。
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Runs.RunManager), "IsDread")]
    [HarmonyPrefix]
    public static bool RunManagerIsDreadPrefix(ref bool __result) => Override(ref __result);
}
#endif
