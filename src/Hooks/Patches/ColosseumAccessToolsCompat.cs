using System;
using System.Reflection;
using HarmonyLib;

namespace CharacterBosses.Patches;

/// <summary>
/// 替「斗兽场 / Colosseum（工坊 3776808522，程序集 `mvm`）」在 **0.114.0** 上救回它的补丁挂载。
///
/// == 为什么不能靠「给它 TargetMethod 挂 Prefix」==
/// v0.2.1110 用的是后手：等它的程序集加载出来，再给它的 `SealOfGoldLotteryPatch.TargetMethod()`
/// 挂 Prefix。实测（2026-12-07 16:27 那次）**没赶上**：
/// 我们第一次尝试时 `mvm` 还没进 `AppDomain`（找不到程序集，静默返回），
/// 而它的 `PatchAll` 在 6 秒后（第一帧之外、主菜单阶段）就跑完了 —— 我们那个重试挂在
/// `BossFrameTick` 上，而那条链**只在战斗里才被驱动**，主菜单不跳，于是永远没轮到。
///
/// == 这一版改成先手：直接修「查找」本身 ==
/// 它的 `TargetMethod()` 里写的是：
/// <code>
/// AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), "OnTryPurchase", null, null)
/// </code>
/// 而 0.114.0 把方法改名成 `OnTryPurchaseInternal(MerchantInventory, bool)`（返回 `Task&lt;(bool,int)&gt;`）。
/// 所以只要在 `AccessTools.DeclaredMethod` / `AccessTools.Method` 上加一个 **Prefix**：
/// 当有人对 `MerchantRelicEntry` 找 **已经不存在的** `OnTryPurchase` 时，把名字改成
/// `OnTryPurchaseInternal` 再交给原实现 —— 它的反射就能拿到方法、补丁正常挂上。
///
/// 这套补丁在**我们自己的 `ModEntry.Initialize` 里就装好**（早于第一帧），
/// 不依赖谁先初始化、也不依赖战斗帧驱动。
///
/// 安全边界（逐条）：
/// <list type="bullet">
/// <item>只在 `name == "OnTryPurchase"` 且类型正好是 `MerchantRelicEntry` 时才动；</item>
/// <item>只在**旧名字确实不存在**、而新名字存在时才改名（老版本游戏上原样放行）；</item>
/// <item>Prefix 内部**绝不调用 `AccessTools`**（否则递归），存在性判断直接走
///       `Type.GetMethods(DeclaredOnly)`；</item>
/// <item>整个 Prefix 包在 try/catch 里，任何异常都不影响原查找。</item>
/// </list>
/// ⚠ 与「斗蛐蛐（`CricketFightMod`）」无关，那次适配一个字没动。
/// </summary>
internal static class ColosseumAccessToolsCompat
{
    private const string RelicEntryTypeName = "MegaCrit.Sts2.Core.Entities.Merchant.MerchantRelicEntry";
    private const string OldName = "OnTryPurchase";
    private const string NewName = "OnTryPurchaseInternal";

    private const string InventoryTypeName = "MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory";
    private const string OldPopulate = "PopulateRelicEntries";
    private const string NewPopulate = "Setup";

    /// <summary>
    /// **0.111 → 0.114 改名表**（它编译时用反射按名字找，名字变了就拿到 null ⇒ 整段 Initialize 失败）。
    ///
    /// | 类型 | 旧名 | 0.114 的新名 | 依据 |
    /// |---|---|---|---|
    /// | `MerchantRelicEntry` | `OnTryPurchase` | `OnTryPurchaseInternal(MerchantInventory, bool)` | 反编译 0.114.0 确认 |
    /// | `MerchantInventory` | `PopulateRelicEntries` | `Setup()` | 0.114.0 里没有 PopulateRelicEntries；填商店条目的是 `Setup()` / `GetDefaultRelicEntries`，而它的补丁签名是 `(MerchantInventory __instance)` ⇒ 只能对实例方法 `Setup` |
    ///
    /// 每一项都只在「旧名确实不存在 && 新名存在」时才生效。
    /// </summary>
    private static readonly (string Type, string Old, string New)[] Renames =
    {
        (RelicEntryTypeName, OldName, NewName),
        (InventoryTypeName, OldPopulate, NewPopulate),
    };

    private static int _rewrites;

    /// <summary>`AccessTools.DeclaredMethod(Type, string, Type[], Type[])` 的前缀。</summary>
    [HarmonyPatch(typeof(AccessTools), nameof(AccessTools.DeclaredMethod),
        new[] { typeof(Type), typeof(string), typeof(Type[]), typeof(Type[]) })]
    internal static class DeclaredMethodPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Type type, ref string name)
            => ColosseumAccessToolsCompat.Rewrite(type, ref name, "DeclaredMethod");
    }

    /// <summary>`AccessTools.Method(...)` 的前缀（同一条兜底）。</summary>
    [HarmonyPatch(typeof(AccessTools), nameof(AccessTools.Method),
        new[] { typeof(Type), typeof(string), typeof(Type[]), typeof(Type[]) })]
    internal static class MethodPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Type type, ref string name)
            => ColosseumAccessToolsCompat.Rewrite(type, ref name, "Method");
    }

    private static void Rewrite(Type? type, ref string name, string via)
    {
        try
        {
            if (type == null || string.IsNullOrEmpty(name)) return;

            string? full = null;
            try { full = type.FullName; } catch { full = null; }
            if (full == null) return;

            for (int i = 0; i < Renames.Length; i++)
            {
                var (typeName, oldName, newName) = Renames[i];
                if (!string.Equals(name, oldName, StringComparison.Ordinal)) continue;
                if (!string.Equals(full, typeName, StringComparison.Ordinal)) continue;
                if (Declared(type, oldName)) return;          // 老版本游戏：原方法还在 ⇒ 不动
                if (!Declared(type, newName)) return;         // 新名字也没有 ⇒ 不动（交给原逻辑报错）
                name = newName;
                if (_rewrites++ < 16)
                {
                    try
                    {
                        Logger.Log($"[CharBoss] 斗兽场兼容：AccessTools.{via} 在 {type.Name} 上找 {oldName}" +
                                   $"（0.114 已改名）⇒ 改指 {newName}");
                    }
                    catch { /* 忽略 */ }
                }
                return;
            }
        }
        catch { /* 任何异常都不影响原查找 */ }
    }

    /// <summary>这个类型**自己**有没有声明叫 name 的方法（不走 AccessTools，避免递归）。</summary>
    private static bool Declared(Type type, string name)
    {
        try
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                              BindingFlags.Instance | BindingFlags.Static |
                                              BindingFlags.DeclaredOnly))
            {
                if (m != null && string.Equals(m.Name, name, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
}
