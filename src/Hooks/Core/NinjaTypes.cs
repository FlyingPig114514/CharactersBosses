using System;
using System.Collections.Generic;
using System.Reflection;

namespace CharacterBosses.Core;

/// <summary>
/// **蕾忍模组（`LexNinja2`）类型的运行期解析层**。
///
/// 为什么必须反射：蕾忍是**可选的第三方角色模组**，本模组编译期不能引用它的程序集
/// （引用了没装蕾忍的玩家就会在程序集解析上炸）。观者 Boss 那套（`WatcherCards`）就是这么干的，
/// 这里把同一套做法抽出来给**蕾忍系**（刀忍 / 手忍 / 姆忍 / 嘉豪 / 厨忍）共用 —— 见
/// `docs/plans/ninja-native-port.md`。
///
/// 铁律两条：
/// <list type="number">
///   <item>**只缓存「找到了」的结果** —— 蕾忍模组晚加载时，没找到的名字下次再试（不然会永久是 null）；</item>
///   <item>找不到就返回 null，调用方一律当「这张牌/这件遗物不存在」剔掉，绝不让整场崩。</item>
/// </list>
/// </summary>
internal static class NinjaTypes
{
    internal const string AsmName = "LexNinja2";

    /// <summary>蕾忍类型可能在的命名空间（顺序即查找顺序）。</summary>
    private static readonly string[] Namespaces =
    {
        "LexNinja2.LexNinja2Code.Cards.Basics",
        "LexNinja2.LexNinja2Code.Cards.Commons",
        "LexNinja2.LexNinja2Code.Cards.Uncommons",
        "LexNinja2.LexNinja2Code.Cards.Rares",
        "LexNinja2.LexNinja2Code.Cards.Tokens",
        "LexNinja2.LexNinja2Code.Cards.Curses",
        "LexNinja2.LexNinja2Code.Relics",
        "LexNinja2.LexNinja2Code.Powers",
        "LexNinja2.LexNinja2Code.Character",
        "LexNinja2.LexNinja2Code.Api",
        "LexNinja2.LexNinja2Code.Api.Cards",
        "LexNinja2.LexNinja2Code",
        "LexNinja2",
    };

    private static readonly Dictionary<string, Type> Found = new(StringComparer.Ordinal);
    private static Assembly? _asm;
    private static bool _probed;
    private static int _missingLogs;

    /// <summary>蕾忍模组的程序集（没装 = null）。</summary>
    internal static Assembly? Asm()
    {
        if (_asm != null) return _asm;
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (a.GetName().Name != AsmName) continue;
                    _asm = a;
                    if (!_probed)
                    {
                        _probed = true;
                        Logger.Log($"[CharBoss] 蕾忍类型解析层：已找到 {AsmName}（{a.GetName().Version}）");
                    }
                    return _asm;
                }
                catch { /* 忽略这一个 */ }
            }
        }
        catch { /* 忽略 */ }
        return _asm;
    }

    /// <summary>装了蕾忍模组没有（所有蕾忍系内容的总闸门）。</summary>
    internal static bool Available => Asm() != null;

    /// <summary>按**短类名**取蕾忍模组里的类型（找不到返回 null，不缓存失败）。</summary>
    internal static Type? T(string? shortName)
    {
        if (string.IsNullOrEmpty(shortName)) return null;
        if (Found.TryGetValue(shortName!, out var cached)) return cached;

        var asm = Asm();
        if (asm == null) return null;

        Type? found = null;
        try
        {
            foreach (var ns in Namespaces)
            {
                try
                {
                    found = asm.GetType(ns + "." + shortName, throwOnError: false);
                    if (found != null) break;
                }
                catch { /* 继续下一个命名空间 */ }
            }
            if (found == null)
            {
                try
                {
                    foreach (var t in asm.GetTypes())
                    {
                        if (t != null && string.Equals(t.Name, shortName, StringComparison.Ordinal)) { found = t; break; }
                    }
                }
                catch { /* 类型加载不全就看下次 */ }
            }
        }
        catch { found = null; }

        if (found != null) Found[shortName!] = found;
        return found;
    }

    /// <summary>多个候选名（原版有的直接用 `typeof`，不必走这里）。</summary>
    internal static Type? T(params string?[] shortNames)
    {
        if (shortNames == null) return null;
        foreach (var n in shortNames)
        {
            var t = T(n);
            if (t != null) return t;
        }
        return null;
    }

    /// <summary>记一行「找不到某个蕾忍类型」（最多 20 行，免得刷屏）。</summary>
    internal static void NoteMissing(string what)
    {
        try
        {
            if (_missingLogs++ < 20) Logger.Log("[CharBoss] 蕾忍类型解析层：找不到 " + what + "（没装蕾忍模组 / 该版本改名了）⇒ 这一项按缺省处理");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 在**所有已加载程序集**里按短类名找一个类型（只在蕾忍之外找 —— 例如阶段 B 期间还挂着的
    /// 作者附属 `CharBossesNinja.LexNinjaDominion`）。找不到返回 null。
    /// </summary>
    internal static Type? FindAnywhere(string shortName)
    {
        if (string.IsNullOrEmpty(shortName)) return null;
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var t in a.GetTypes())
                    {
                        if (t != null && string.Equals(t.Name, shortName, StringComparison.Ordinal)) return t;
                    }
                }
                catch { /* 这个程序集类型加载不全，跳过 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>把一个「可能是蕾忍类型、也可能是原版类型」的短名解析成 Type（先原版核心模型，再蕾忍）。</summary>
    internal static Type? Any(string? shortName)
    {
        if (string.IsNullOrEmpty(shortName)) return null;
        // 原版：在 sts2 里按短类名扫（`MegaCrit.Sts2.Core.Models.Cards.*` / `Relics.*` / `Powers.*`）
        try
        {
            var core = typeof(MegaCrit.Sts2.Core.Models.CardModel).Assembly;
            foreach (var ns in new[]
                     {
                         "MegaCrit.Sts2.Core.Models.Cards",
                         "MegaCrit.Sts2.Core.Models.Relics",
                         "MegaCrit.Sts2.Core.Models.Powers",
                         "MegaCrit.Sts2.Core.Models.Enchantments",
                         "MegaCrit.Sts2.Core.Models.Monsters",
                     })
            {
                var t = core.GetType(ns + "." + shortName, throwOnError: false);
                if (t != null) return t;
            }
            foreach (var t in core.GetTypes())
            {
                if (t != null && string.Equals(t.Name, shortName, StringComparison.Ordinal)) return t;
            }
        }
        catch { /* 忽略 */ }
        return T(shortName);
    }
}
