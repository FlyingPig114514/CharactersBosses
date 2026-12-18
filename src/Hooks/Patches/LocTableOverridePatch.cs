using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;

namespace CharacterBosses.Patches;

/// <summary>
/// 把 <see cref="Core.LocOverrides"/> 的塔罗牌文案**压在本地化表最上面**。
/// 背景与实证见 `docs/plans/colosseum-tarot-loc.md`（斗兽场 pck 整表替换了 `cards`，
/// 且模组表是同表后合并者赢 ⇒ 只在斗兽场快照**缺**键时我们的 json 才生效）。
///
/// 两条钩子，缺一不可：
/// <list type="number">
///   <item><b>`SetLanguageInternal` Postfix</b> —— 语言表**建完并切好**之后合并一次；
///     语言在设置里切换时也会再走一遍（幂等）。</item>
///   <item><b>`SmartFormat` Prefix</b> —— 兜底：`LocManager.Initialize()` 有可能在
///     我们的 `PatchAll()` **之前**就执行完了，那时第 1 条钩子还没挂上；
///     这个入口只在 `EnsureApplied()` 里读一个 static bool，热路径上没有额外开销。</item>
/// </list>
///
/// ⚠ 反编译确认（111 / 113 签名一致，见 handover §3 的 ilspy-cli 用法）：
/// <code>
/// M private System.Void SetLanguageInternal(System.String language,
///         System.Collections.Generic.Dictionary`2[System.String, LocTable] tables,
///         System.Boolean overridesActive,
///         System.Collections.Generic.List`1[LocValidationError] validationErrors)
/// M public System.String SmartFormat(LocString locString, Dictionary`2[String,Object] variables)
/// </code>
/// `SetLanguageInternal` 是**私有**方法 ⇒ 只能用字符串名 + 显式参数类型（不能 `nameof`）；
/// 参数类型必须写全，否则 Harmony 会按重载数量抛 AmbiguousMatchException（本项目踩过这个坑）。
/// </summary>
[HarmonyPatch(typeof(LocManager), "SetLanguageInternal",
              new[] { typeof(string), typeof(Dictionary<string, LocTable>), typeof(bool), typeof(List<LocValidationError>) })]
internal static class LocTableOverrideApplyPatch
{
    [HarmonyPostfix]
    private static void Postfix(LocManager __instance)
    {
        try { Core.LocOverrides.Apply(__instance); }
        catch { /* 纯文案，绝不影响游戏 */ }
        // ★ v0.2.1349：姆忍的「特殊效果」文案（用户 2026-12-17 新写的那段）合并进 monsters 表。
        // ★ v0.2.1346：内置蕾忍附属的第二道加载时机（正常情况下 `ModManager.TryLoadMod` 的后缀早就办完了）。
        //   `SetLanguageInternal` 是启动期「本地化表建好」那一刻，比 `ModelDb.Init` 早 ⇒ 模型扫描还赶得上。
        // ★ v0.2.1382：厨忍（本模组自己的实现）的本地化文本 + 运行时补丁
        try { Core.LexNinjaLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        try { Core.LexMuLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        try { Core.LexMuNinjaMechanics.Install(); }
        catch { /* 忽略 */ }
        try { Core.LexHandLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        try { Core.LexJiahaoLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        try { Core.ChefLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        // ★ v0.2.1406：砂忍（第六只蕾忍）的本地化文本（Boss 名 / sabi / 遭遇文案）
        try { Core.SandLoc.Apply(__instance); }
        catch { /* 纯文案 */ }
        // ★ v0.2.1392：4 只蕾忍的**遭遇文案 + 恐惧支配文案**（作者 LocInject 里漏搬的两张表）
        try { Core.LexNinjaEncounters.Apply(__instance); }
        catch { /* 纯文案 */ }
        try { Core.ChefMechanics.Install(); }
        catch { /* 忽略 */ }
    }
}

/// <summary>兜底入口：我们的帧驱动里顺手补一次（见下）。</summary>
internal static class LocTableOverrideLazy
{
    /// <summary>
    /// ⚠ v0.2.1148 实测：**不要再挂 `LocManager.SmartFormat`**。
    /// 那两条前缀补丁（本类的旧版 + 早就存在的 `LocFormatWatchPatch`）在 0.114 上**都挂不上**，
    /// 日志是 `补丁类 … 挂载失败: HarmonyException: Patching exception in method …
    /// LocManager::SmartFormat(…)`（连老补丁也挂不上 ⇒ 不是我们这次引入的）。
    /// 主路径（`SetLanguageInternal` 后缀）已经实证能在开机时正确合并（日志：
    /// `本地化覆盖：cards 表已合并 48 键`，且 24 张牌的文案自检全部是中文），
    /// 所以这里只留一个**由我们自己帧驱动调用**的兜底，不再往那个热方法上加补丁。
    /// </summary>
    internal static void EnsureApplied()
    {
        try { Core.LocOverrides.EnsureApplied(); } catch { /* 绝不影响游戏 */ }
    }
}
