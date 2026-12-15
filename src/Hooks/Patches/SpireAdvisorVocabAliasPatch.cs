using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CharacterBosses.Patches;

/// <summary>
/// 把「我们模组的特殊效果」**翻译成原版概念**再交给第三方 AI 顾问 **SpireAdvisor**（用户 2026-12-15：
/// 「能不能把 wiki 上的信息喂给它 / 用什么方式让它可以兼容」→「把意图表和**特殊效果的具体效果**喂给它」）。
///
/// 它读模型用的是 `SpireHost.Obs.Vocab.VocabSet`（反编译 1.9.0）：
/// <code>
/// public int Id(string cat, string? name)          // 查不到 → ReportUnknown + return 1 (= &lt;UNK&gt;)
/// public int ModelIdOf(string cat, ModelId? id)    // 同上
/// public int Model(string cat, AbstractModel? m)   // → ModelIdOf
/// </code>
/// 我们的 356 个模型（49 只 Boss 怪物、约 90 个特殊效果 power、54 个遭遇、遗物…）全都不在它 0.114.0 的词表里
/// ⇒ 它自己的日志：`detected 356 modded model(s) … they will safely encode as &lt;UNK&gt;`。
///
/// 这里给这两个方法挂**前缀**：命中 <see cref="Core.AdvisorVocabAlias"/> 里的映射就把参数换成
/// 「原版里语义最接近的那个 entry」再交给原方法 ⇒ 它的模型拿到的是一个**训练过的**概念，而不是一坨 `&lt;UNK&gt;`。
/// 没命中 / 反射失败 / 它没装 ⇒ 一律安静放行，行为与之前一字不差。
///
/// ⚠ 两条纪律：
///   · 方法名**不能**叫 `Prefix` / `Postfix` / `Transpiler`（`ModEntry.Initialize` 会把所有类型丢给
///     `harmony.CreateClassProcessor`，那种名字会被当成补丁方法解析并抛 HarmonyException 刷日志）；
///   · 它是第三方模组、签名可能变 ⇒ 全部走反射 + 找不到就跳过（和随机数预测 / 薄荷尖塔那两套兼容同一个套路）。
/// </summary>
internal static class SpireAdvisorVocabAliasPatch
{
    /// <summary>它那个词表类（全名，反射用）。</summary>
    private const string VocabTypeName = "SpireHost.Obs.Vocab.VocabSet";

    private const string ShortTypeName = "VocabSet";

    private static bool _installed;
    private static int _attempts;
    private static int _lastScannedAsmCount = -1;
    private static int _scanMisses;
    private static bool _hookedAssemblyLoad;

    /// <summary>命中次数（诊断用：它到底有没有来问我们的模型）。</summary>
    private static int _hits;

    /// <summary>`VocabSet.Id(string, string)` —— 前缀里原样调用它（换成别名之后）。</summary>
    private static MethodInfo? _idMethod;

    internal static bool Installed => _installed;

    internal static int Hits => _hits;

    /// <summary>装一次就够；没装成会一直重试（它可能比我们晚加载）。</summary>
    internal static void TryInstall()
    {
        if (_installed) return;

        if (!_hookedAssemblyLoad)
        {
            _hookedAssemblyLoad = true;
            try { AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoaded; } catch { /* 忽略 */ }
        }

        // 没有映射表就没必要挂（省得白挂一层前缀）
        if (Core.AdvisorVocabAlias.Count == 0) return;

        _attempts++;
        try
        {
            int asmCount;
            try { asmCount = AppDomain.CurrentDomain.GetAssemblies().Length; } catch { asmCount = -1; }
            if (asmCount > 0 && asmCount == _lastScannedAsmCount)
            {
                if (++_scanMisses == 3)
                {
                    Logger.Log("[CharBoss] AI 顾问（SpireAdvisor）词表别名：还没等到它加载" +
                               "（有新程序集进来时会再看一眼）");
                }
                return;
            }
            _lastScannedAsmCount = asmCount;
            _scanMisses = 0;

            var vocab = FindType(VocabTypeName, ShortTypeName);
            if (vocab == null)
            {
                if (_attempts <= 2)
                {
                    Logger.Log("[CharBoss] AI 顾问（SpireAdvisor）词表别名：没找到它的词表类" +
                               $"（{VocabTypeName}）⇒ 跳过（没装这个模组就属正常）");
                }
                return;
            }

            var idMethod = FindInstanceMethod(vocab, "Id", 2);
            var modelIdOf = FindInstanceMethod(vocab, "ModelIdOf", 2);

            int patched = 0;
            var names = new List<string>();
            if (idMethod != null)
            {
                try
                {
                    new Harmony("CharacterBosses.spireadvisor.vocab.id").Patch(idMethod,
                        prefix: new HarmonyMethod(typeof(SpireAdvisorVocabAliasPatch)
                            .GetMethod(nameof(OnVocabId), BindingFlags.Static | BindingFlags.NonPublic)!));
                    _idMethod = idMethod;
                    patched++;
                    names.Add("Id");
                }
                catch (Exception e) { Logger.Log("[CharBoss] AI 顾问词表别名：挂 Id 失败（忽略）: " + e.Message); }
            }
            if (modelIdOf != null)
            {
                try
                {
                    new Harmony("CharacterBosses.spireadvisor.vocab.modelidof").Patch(modelIdOf,
                        prefix: new HarmonyMethod(typeof(SpireAdvisorVocabAliasPatch)
                            .GetMethod(nameof(OnVocabModelIdOf), BindingFlags.Static | BindingFlags.NonPublic)!));
                    patched++;
                    names.Add("ModelIdOf");
                }
                catch (Exception e) { Logger.Log("[CharBoss] AI 顾问词表别名：挂 ModelIdOf 失败（忽略）: " + e.Message); }
            }

            if (patched == 0)
            {
                Logger.Log($"[CharBoss] AI 顾问词表别名：找到了 {VocabTypeName} 但两个方法都没挂上（版本不符）⇒ 跳过");
                return;
            }

            _installed = true;
            Logger.Log($"[CharBoss] AI 顾问（SpireAdvisor）词表别名：已挂载 {Core.AdvisorVocabAlias.Count} 条映射" +
                       $"（{string.Join(" + ", names)}）—— 我们的特殊效果不再是 <UNK>，而是翻译成原版最接近的概念");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] AI 顾问词表别名安装失败（忽略）: " + e.Message);
        }
    }

    /// <summary>`AssemblyLoad`：只要新程序集进来就再看一眼（幂等、O(1) 快路径）。</summary>
    private static void OnAssemblyLoaded(object? sender, AssemblyLoadEventArgs e)
    {
        if (_installed) return;
        try
        {
            var asm = e.LoadedAssembly;
            if (asm == null) return;
            if (asm.GetType(VocabTypeName, throwOnError: false) == null)
            {
                string name;
                try { name = asm.GetName().Name ?? string.Empty; } catch { name = string.Empty; }
                if (name.IndexOf("SpireAdvisor", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("SpireHost", StringComparison.OrdinalIgnoreCase) < 0) return;
                bool found = false;
                try
                {
                    foreach (var candidate in asm.GetTypes())
                    {
                        if (candidate != null && candidate.Name == ShortTypeName) { found = true; break; }
                    }
                }
                catch { /* 类型加载不全就看下次 */ }
                if (!found) return;
            }
            _lastScannedAsmCount = -1;
            TryInstall();
        }
        catch { /* 绝不影响加载流程 */ }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 前缀
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// `VocabSet.Id(string cat, string? name)` 的前缀：命中别名就把名字换成原版 entry，再把它的返回值抄回来。
    /// ⚠ 方法名不能叫 `Prefix`（见类注释第一条纪律）。
    /// </summary>
    private static bool OnVocabId(object __instance, string? cat, string? name, ref int __result)
    {
        string? alias;
        try { alias = Core.AdvisorVocabAlias.Translate(cat, name); }
        catch { return true; }
        if (alias == null) return true;

        try
        {
            var m = _idMethod;
            if (m == null) return true;
            // 递归进来一次：这次传的是**原版** entry ⇒ Translate 返回 null ⇒ 直接走原方法
            var value = m.Invoke(__instance, new object?[] { cat, alias });
            if (value is int id)
            {
                __result = id;
                if (_hits++ < 12)
                {
                    Logger.Log($"[CharBoss] AI 顾问词表别名：{cat}/{name} → 原版 {alias}（id={id}）");
                }
                return false;
            }
        }
        catch (Exception e)
        {
            if (_hits++ < 4) Logger.Log("[CharBoss] AI 顾问词表别名取值失败（忽略）: " + e.Message);
        }
        return true;
    }

    /// <summary>`VocabSet.ModelIdOf(string cat, ModelId? id)` 的前缀（power/relic/monster/encounter 都走这里）。</summary>
    private static bool OnVocabModelIdOf(object __instance, string? cat,
                                         MegaCrit.Sts2.Core.Models.ModelId? id, ref int __result)
    {
        string? entry;
        try { entry = id?.Entry; }
        catch { return true; }

        string? alias;
        try { alias = Core.AdvisorVocabAlias.Translate(cat, entry); }
        catch { return true; }
        if (alias == null) return true;

        try
        {
            var m = _idMethod;
            if (m == null) return true;
            var value = m.Invoke(__instance, new object?[] { cat, alias });
            if (value is int resolved)
            {
                __result = resolved;
                if (_hits++ < 12)
                {
                    Logger.Log($"[CharBoss] AI 顾问词表别名：{cat}/{entry} → 原版 {alias}（id={resolved}）");
                }
                return false;
            }
        }
        catch (Exception e)
        {
            if (_hits++ < 4) Logger.Log("[CharBoss] AI 顾问词表别名取值失败（忽略）: " + e.Message);
        }
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 反射
    // ═══════════════════════════════════════════════════════════════════════

    private static Type? FindType(string fullName, string shortName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = asm.GetType(fullName, throwOnError: false);
                    if (type != null) return type;
                    foreach (var candidate in asm.GetTypes())
                    {
                        if (candidate != null && candidate.Name == shortName) return candidate;
                    }
                }
                catch { /* 忽略这一个程序集 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>按名字 + 参数个数找一个实例方法（重载时取参数最少的那个）。</summary>
    private static MethodInfo? FindInstanceMethod(Type type, string name, int paramCount)
    {
        try
        {
            return type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == name && !m.IsGenericMethodDefinition && m.GetParameters().Length == paramCount)
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault();
        }
        catch { return null; }
    }
}
