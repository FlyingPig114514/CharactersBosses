using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;

namespace CharacterBosses.Patches;

/// <summary>
/// 在 <see cref="LocManager.SmartFormat"/> 前缀里登记「刚刚在格式化哪个 LocString」，
/// 只为了卡死时能在 <c>characterbosses_stall.txt</c> 里看到元凶（见 <see cref="Core.LocFormatWatch"/>）。
///
/// ⚠ 这是**超热**方法（卡面/能力/意图/名字全走它），所以这里只做一次 Interlocked 递增 + 数组写，
///   不拼字符串、不分配、不碰任何游戏状态；抛异常也一律吞掉，绝不影响原版格式化。
///
/// 反编译确认（111 / 113 一致）：
/// <code>
/// M public System.String SmartFormat(MegaCrit.Sts2.Core.Localization.LocString locString,
///                                    System.Collections.Generic.Dictionary`2[[System.String],[System.Object]] variables)
/// </code>
/// </summary>
[HarmonyPatch(typeof(LocManager), nameof(LocManager.SmartFormat),
              new[] { typeof(LocString), typeof(Dictionary<string, object>) })]
internal static class LocFormatWatchPatch
{
    [HarmonyPrefix]
    private static void Prefix(LocString locString)
    {
        try { Core.LocFormatWatch.Note(locString); }
        catch { /* 绝不影响原版 */ }
    }
}
