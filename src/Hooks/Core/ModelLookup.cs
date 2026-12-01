using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// 按**字符串 entry / 名字**在运行时找游戏（或别的模组）里的模型类型。
///
/// 为什么需要：`NeowBlessingPlayer` 的效果表是用「人话名 → entry」（`SERPENT_FORM_POWER`、
/// `WATCHER-OMEGA_POWER`、`MYTHIC_FORM_POWER`…）写的，而其中一部分（观者、愚者）属于**别的模组**，
/// 我们编译期没有它们的类型 ⇒ 只能反射找。
///
/// ## ⚠ v0.2.1032 修的两个真 bug（用户实测「观者 2 层没有确立基础和操控现实，1 层也没有先见之明」）
///   · **必须按基类过滤**：以前只按名字匹配，于是 `WATCHER-FORESIGHT_POWER` 命中了
///     观者模组里**同名的卡牌** `WatcherMod.WatcherForesight`（CardModel），
///     拿一个 CardModel 去 `PowerCmd.Apply&lt;T&gt;` 当然挂不上。
///     现在 `PowerTypeByEntry` 只接受 `PowerModel` 子类，卡/遗物/附魔同理。
///   · **名字对不上时按「包含」兜底**：观者模组的 power 可能叫 `WatcherForesightPower`
///     （lamali 版）也可能叫 `ForesightPower`（boninall 版）。精确名都没命中时，
///     就在同类模型里找「名字包含这个词」的最短那个。
/// </summary>
internal static class ModelLookup
{
    private static readonly Dictionary<string, Type?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static int _scannedAsmCount = -1;

    internal static Type? PowerTypeByEntry(string entry) => Find(entry, typeof(PowerModel));
    internal static Type? CardTypeByEntry(string entry) => Find(entry, typeof(CardModel));
    internal static Type? RelicTypeByEntry(string entry) => Find(entry, typeof(RelicModel));
    internal static Type? EnchantmentTypeByEntry(string entry) => Find(entry, typeof(EnchantmentModel));

    /// <summary>
    /// 找 <paramref name="requiredBase"/> 的**具体子类**（模板类 `AbstractModel&lt;T&gt;` 之类会按派生关系匹配）。
    /// 顺序：精确候选名（带/不带 `<X>Power`、去 `WATCHER_` 前缀）→ 「名字包含关键词」兜底。
    /// </summary>
    private static Type? Find(string entry, Type requiredBase)
    {
        if (string.IsNullOrWhiteSpace(entry)) return null;
        string key = requiredBase.Name + "|" + entry;
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

        try
        {
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            if (Cache.TryGetValue(key, out cached) && cached == null && asms.Length == _scannedAsmCount)
                return null;                     // 上次没找到、也没有新程序集 ⇒ 不用再扫
            _scannedAsmCount = asms.Length;

            // 把所有候选类型捞一遍（同一次扫描里既做精确匹配也做兜底）
            var all = new List<Type>();
            foreach (var asm in asms)
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch { continue; }
                foreach (var t in types)
                {
                    if (t == null || t.IsAbstract || t.IsInterface || t.IsGenericTypeDefinition) continue;
                    if (!requiredBase.IsAssignableFrom(t)) continue;
                    all.Add(t);
                }
            }
            if (all.Count == 0) { Cache[key] = null; return null; }

            // ① 精确名字
            foreach (var name in Candidates(entry))
            {
                foreach (var t in all)
                {
                    if (!string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    Cache[key] = t;
                    Logger.Log($"[CharBoss] 模型解析：{entry} → {t.FullName}（精确名 {name}）");
                    return t;
                }
            }

            // ② 「名字包含关键词」兜底（取最短的，避免撞上 xxxWrapper 这种）
            var keywords = Keywords(entry);
            Type? best = null;
            foreach (var t in all)
            {
                foreach (var kw in keywords)
                {
                    if (kw.Length < 4) continue;
                    if (t.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (best == null || t.Name.Length < best.Name.Length) best = t;
                    break;
                }
            }
            if (best != null)
            {
                Cache[key] = best;
                Logger.Log($"[CharBoss] 模型解析：{entry} → {best.FullName}（按名字包含兜底）");
                return best;
            }

            Cache[key] = null;
            return null;
        }
        catch { return null; }
    }

    /// <summary>`SERPENT_FORM_POWER` → [SerpentFormPower, SerpentForm]；`WATCHER-OMEGA_POWER` → [WatcherOmegaPower, WatcherOmega, OmegaPower, Omega]。</summary>
    private static List<string> Candidates(string entry)
    {
        var result = new List<string>();
        try
        {
            string raw = entry.Replace('-', '_').ToUpperInvariant();

            string baseName = raw;
            bool hadPowerSuffix = false;
            foreach (var suffix in new[] { "_POWER", "_CARD", "_RELIC" })
            {
                if (baseName.EndsWith(suffix, StringComparison.Ordinal))
                {
                    baseName = baseName[..^suffix.Length];
                    hadPowerSuffix = suffix == "_POWER";
                    break;
                }
            }

            void Add(string? n)
            {
                if (string.IsNullOrEmpty(n)) return;
                if (!result.Contains(n!, StringComparer.OrdinalIgnoreCase)) result.Add(n!);
            }

            string pascal = Pascal(baseName);
            if (hadPowerSuffix) Add(pascal + "Power");
            Add(pascal);

            // 观者模组的 entry 常带 `WATCHER-` 前缀 ⇒ 再去掉前缀试一次
            if (baseName.StartsWith("WATCHER_", StringComparison.Ordinal))
            {
                string tail = Pascal(baseName["WATCHER_".Length..]);
                Add("Watcher" + tail + (hadPowerSuffix ? "Power" : string.Empty));
                Add("Watcher" + tail);
                Add(tail + (hadPowerSuffix ? "Power" : string.Empty));
                Add(tail);
            }
        }
        catch { /* 忽略 */ }
        return result;
    }

    /// <summary>兜底用的关键词（`WATCHER_OMEGA` → [WatcherOmega, Omega]，忽略 `WATCHER` 这种泛词）。</summary>
    private static List<string> Keywords(string entry)
    {
        var list = new List<string>();
        try
        {
            string raw = entry.Replace('-', '_').ToUpperInvariant();
            foreach (var suffix in new[] { "_POWER", "_CARD", "_RELIC" })
            {
                if (raw.EndsWith(suffix, StringComparison.Ordinal)) { raw = raw[..^suffix.Length]; break; }
            }
            string pascal = Pascal(raw);
            if (pascal.Length > 0) list.Add(pascal);
            if (raw.StartsWith("WATCHER_", StringComparison.Ordinal))
            {
                string tail = Pascal(raw["WATCHER_".Length..]);
                if (tail.Length > 0) list.Add(tail);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>`SERPENT_FORM` → `SerpentForm`。</summary>
    private static string Pascal(string upperSnake)
    {
        var parts = upperSnake.Split('_', StringSplitOptions.RemoveEmptyEntries);
        var sb = new System.Text.StringBuilder();
        foreach (var p in parts)
        {
            if (p.Length == 0) continue;
            sb.Append(char.ToUpperInvariant(p[0]));
            if (p.Length > 1) sb.Append(p[1..].ToLowerInvariant());
        }
        return sb.ToString();
    }
}
