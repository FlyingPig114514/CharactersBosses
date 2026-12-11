using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using MegaCrit.Sts2.Core.Modding;

namespace CharacterBosses;

/// <summary>
/// **多版本外壳（loader）** —— 游戏只会加载这一个 dll（文件名 = 清单里的模组 id），
/// 真正的实现放在同目录的三份 `.dll.bin` 里，运行时**按游戏版本挑一份**加载：
///
/// <code>
/// mods/CharacterBosses/
///   CharacterBosses.dll             ← 本文件（外壳：版本判断 + 转发）
///   CharacterBosses.Impl111.dll.bin ← **正式版 v0.111** 的实现（无愚者/恐惧）
///   CharacterBosses.Impl113.dll.bin ← **测试分支 v0.113** 的实现（含愚者/恐惧）
///   CharacterBosses.Impl115.dll.bin ← **主线 v0.115** 的实现（生命损失链多一个 `DamagePreviewTiming` 参数）
///   CharacterBosses.pck / .json
/// </code>
///
/// 判定顺序**越新越优先**：0.115 → 0.113 → 0.111（判据见 `DetectEra`）。
/// 三份**不必都在场**：首选那份缺文件时按顺序退到下一份，并打一行显眼的 ★ 警告；
/// 三份全缺才算「放弃」。
///
/// ⚠ 关键坑（2026-11-05 实测踩过）：**不能**用 `Assembly.LoadFrom` ——
///   那会把实现装进**默认 ALC**，而游戏是在它自己的 ALC 里加载模组的，
///   于是实现对 `sts2` / `0Harmony` 的引用解析不到 ⇒ `GetType("CharacterBosses.ModEntry")` 返回 null
///   （日志：`Impl111.dll 里没有 ModEntry.Initialize ⇒ 放弃`），
///   表现就是**模组整个没生效**：控制台 `fight XXX_BOSS_ENCOUNTER` 全部 not found。
///   ⇒ 必须装进**外壳所在的同一个 ALC**（`AssemblyLoadContext.GetLoadContext`），
///     并给那个 ALC 挂一个 Resolving 兜底（从 mod 目录 / mods 各子目录 / 游戏目录找依赖）。
/// </summary>
[ModInitializer("Initialize")]
public static class LoaderEntry
{
    /// <summary>清单里的模组 id（登记程序集归属要用它）。</summary>
    private const string ModId = "CharacterBosses";

    /// <summary>实现 dll 的文件名（都在模组目录里；发布时以 `.dll.bin` 的名义，见下方 ★ v0.2.588 注释）。</summary>
    private const string ImplRelease = "CharacterBosses.Impl111.dll";   // 0.111 正式版（无愚者/恐惧）
    private const string ImplBeta = "CharacterBosses.Impl113.dll";      // 0.113 测试分支（含愚者/恐惧）
    private const string Impl115 = "CharacterBosses.Impl115.dll";       // 0.115 主线（生命损失链多一个参数）

    public static void Initialize()
    {
        try
        {
            BootTrace.Mark("Initialize 开始");
            string dir = Path.GetDirectoryName(typeof(LoaderEntry).Assembly.Location) ?? ".";
            string era;
            string[] order = PickImplOrder(out era);
            BootTrace.Mark("游戏版本=" + VersionText() + "，探测=" + era);

            // ★★ 2026-12-11（游戏 0.115）：0.115 给整条「生命损失修正」链追加了 `DamagePreviewTiming`
            //   参数 ⇒ `BossOstyUndyingPower` 的两个 override 从五参变六参（编译期就分叉了，见 csproj 的
            //   `Sts2Target=115`）。而 0.115 主线**也有** `TheFool` ⇒ 旧的「有 TheFool 就加载 Impl113」
            //   会挑中**五参**那份：不崩、不报错，但奥斯提「至少留 1 血」的逻辑静默失效（最危险的一类）。
            //   ⇒ 判定顺序必须 **115 → 113 → 111**（越新越优先），并且缺文件要能优雅退到下一份。
            string? path = null;
            string want = order[0];
            foreach (var candidate in order)
            {
                path = FindImpl(dir, candidate);
                if (path != null) { want = candidate; break; }
                Log($"双版本外壳：{candidate} 不在 {dir}（.dll / .dll.bin 都没有）⇒ 跳过");
            }
            if (path == null)
            {
                Log($"双版本外壳：{string.Join(" / ", order)} 三份实现全都不在 {dir} ⇒ 放弃（模组不会生效）");
                return;
            }
            if (want != order[0])
            {
                Log($"双版本外壳：★ 探测到 {era}，但首选 {order[0]} 缺文件 ⇒ 退回加载 {want}" +
                    "（这一版新增/改动的那部分逻辑会失效，建议把缺的那份补上）");
            }

            Log($"双版本外壳：游戏={VersionText()}（探测到 {era}）⇒ 加载实现 {want}");

            // ★ v0.2.588：实现文件现在以 **`.dll.bin`** 的名义随包发布（见 install-mod.bat / pack-dist.ps1）。
            //   原因：`CVC-跨版本兼容补丁`（以及其它扫描器）会把 mod 目录里**每一个 `.dll`** 当成一个模组实现去
            //   指纹识别；我们同时带 107/111 两份，于是它扫到休眠的那份 `Impl107.dll`，把整个模组判定成
            //   「目标 0.107（older→newer）」—— 那是 CVC 报告里对我们唯一不利的推断，还会让它去 rewrite
            //   一份根本不会被加载的 DLL。改成 `.dll.bin` 后扫描器看不见它，我们自己照样能按路径加载。
            //   （`FindImpl` 两个名字都试：`.dll` 优先，`.dll.bin` 次之。）

            var alc = AssemblyLoadContext.GetLoadContext(typeof(LoaderEntry).Assembly)
                      ?? AssemblyLoadContext.Default;
            alc.Resolving += (ctx, name) => ResolveFromDisk(ctx, name, dir);

            // ★★ v0.2.920（用户 2026-11-23：玩家装了「MLM-模组启动管理器」后启动崩「致命错误」）：
            //   MLM（`ModLaunchManager`，工坊 3788556097）会把每个模组的 DLL 装进它自己那个
            //   **collectible（可卸载）** 的 `AssemblyLoadContext` 里（反编译
            //   `ModLaunchManager.CollectibleModAssemblyLoader` 实证：`base(name, isCollectible: true)`），
            //   以便运行期热开关模组。我们跟着它进同一个 ALC（v0.2.588 那条「必须同一个 ALC」的规矩
            //   仍然成立）⇒ 它一旦卸载这个 ALC，我们挂上去的**上百个 Harmony 补丁就全成了悬空引用**，
            //   之后游戏一走到被补的方法就是
            //     `InvalidOperationException: Operation is not valid due to the current state of the object.
            //      at System.Reflection.MemberInfo.get_MetadataToken()`
            //   这类崩溃（玩家 trace 里 5 次「致命错误」前都是它）。
            //   对策：只要发现自己在**可卸载的 ALC** 里，就注册一个 `Unloading` 回调 ——
            //   在 MLM 真正卸载之前把本模组的补丁**全部撤掉**（`Harmony.UnpatchAll(ModId)`），
            //   卸载之后就只是「模组没生效」，而不是把游戏带崩。
            if (alc.IsCollectible)
            {
                Log("双版本外壳：检测到**可卸载的加载上下文**（多半是 MLM「模组启动管理器」）" +
                    "⇒ 注册卸载回调：卸载前先撤掉本模组的全部 Harmony 补丁，避免悬空补丁把游戏带崩");
                BootTrace.Mark("宿主持有可卸载 ALC（MLM？）⇒ 已注册卸载清补丁回调");
                try { alc.Unloading += OnHostUnloading; }
                catch (Exception e) { Log("双版本外壳：注册卸载回调失败: " + e.Message); }
            }

            Assembly asm;
            try { asm = alc.LoadFromAssemblyPath(path); }
            catch (Exception e)
            {
                Log("双版本外壳：LoadFromAssemblyPath 失败（改用 LoadFrom 兜底）: " + e.GetType().Name + ": " + e.Message);
                asm = Assembly.LoadFrom(path);
            }
            Log($"双版本外壳：已载入 {asm.GetName().Name} {asm.GetName().Version}");
            BootTrace.Mark($"已载入实现 {asm.GetName().Name} {asm.GetName().Version}");

            // ★★ v0.2.817（玩家 2026-11-19「联机进不去房间」实证）：
            //   实现程序集是我们自己的 ALC 载入的，游戏**不知道它属于本模组** ⇒ 多人大厅初始化时
            //   把每个模型都判成「不属于任何 mod」：
            //     [ERROR] Attempting to register type CharacterBosses.Powers.X in assembly CharacterBosses.Impl113,
            //             ... but it is not associated with any mod
            //     at Multiplayer.Serialization.ContentSorter`1.Sort
            //     at Multiplayer.Serialization.ModelIdSerializationCache.Init
            //     at Multiplayer.Transport.Steam.SteamCallResult`1.OnCallResult
            //   这段正好跑在**大厅回调里** ⇒ 建房/加入直接失败（k_EChatRoomEnterResponseError、
            //   或卡在「正在加载…」）。官方接口 AssociatAssemblyWithMod(modId, assembly) 一行就能补上。
            // ⚠ v0.2.817 试过在这里登记归属，但游戏的 ModelDb **会因此自己再注册一遍我们的模型**
            //   ⇒ DuplicateModelException（RELIC.NEOW_BLESSING 重复），启动直接致命错误。
            //   所以先关掉；正确做法见 Loader.cs 里 AssociateImplAssembly 的注释（要配合「放弃手动注册」）。
            bool associated = AssociateImplAssembly(asm);
            BootTrace.Mark("归属登记=" + associated);

            var entry = asm.GetType("CharacterBosses.ModEntry", throwOnError: false);
            if (entry == null)
            {
                Log("双版本外壳：拿不到 CharacterBosses.ModEntry ⇒ 打印加载诊断");
                DumpLoadDiagnostics(asm);
                // 再兜一层：按「名字就叫 ModEntry、命名空间是 CharacterBosses」扫一遍
                try
                {
                    foreach (var t in GetLoadableTypes(asm))
                    {
                        if (t.Name != "ModEntry") continue;
                        entry = t;
                        Log($"双版本外壳：改用扫描到的 {t.FullName}");
                        break;
                    }
                }
                catch (Exception e) { Log("双版本外壳：扫描类型也失败: " + e.GetType().Name + ": " + e.Message); }
                if (entry == null) return;
            }

            // ★★ 2026-11-05（实测）：游戏只在「清单声明的那个程序集」里自动登记模组模型
            //   （`ModelDb` 扫描）。我们的实现是**第二个程序集** ⇒ 它的 Encounter/怪物模型
            //   **没有被登记**，于是设置 Boss 槽时会报
            //   `The given key 'ENCOUNTER.XXX_BOSS_ENCOUNTER' was not present in the dictionary`。
            //   这里手动补登记：对实现里每个具体的 `AbstractModel` 子类调 `ModelDb.Inject`，
            //   再 `InitIds()` 让每个模型拿到自己的 id。
            // ★★ v0.2.819：**二选一** ——
            //   登记归属成功 ⇒ 游戏自己会扫描并注册实现里的模型（ModelDb 把它当本模组的程序集），
            //   这时再走外壳的手动 `ModelDb.Inject + InitIds` 就会 DuplicateModelException（v0.2.817 的崩溃）；
            //   没有这个 API（老版本）⇒ 仍走外壳的手动注册。
            if (associated)
            {
                Log("双版本外壳：归属登记已生效 ⇒ 跳过外壳的手动模型注册（交给游戏自己扫）");
                BootTrace.Mark("跳过手动模型注册（交给游戏扫）");
            }
            else
            {
                RegisterModels(asm);
            }

            var init = entry.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static);
            if (init == null) { Log("双版本外壳：ModEntry 里没有静态 Initialize ⇒ 放弃"); return; }

            BootTrace.Mark("调用 ModEntry.Initialize：" + want);
            init.Invoke(null, null);
            Log($"双版本外壳：{want} 已初始化");
            BootTrace.Mark("ModEntry.Initialize 已返回：" + want);
        }
        catch (Exception e)
        {
            Log("双版本外壳：加载实现失败: " + e);   // 外壳不能抛：抛了游戏会判「模组初始化失败」
            BootTrace.Problem("加载实现失败", e);
        }
    }

    /// <summary>
    /// 宿主（MLM 之类的启动管理器）要卸载我们这个可卸载 ALC 时的收尾：
    /// **把本模组的 Harmony 补丁全部撤掉**，再让它卸载。
    ///
    /// 不动手的话，补丁里的方法引用会指向一个正在被卸载的程序集 —— 之后游戏一调到那个方法，
    /// 就是 `MemberInfo.get_MetadataToken` 那类 `InvalidOperationException`，
    /// 玩家那边看到的就是启动或进战斗时弹「致命错误」。
    /// 撤销之后最坏的结果是「本模组这一局没生效」，不会连累原版和其它模组。
    /// </summary>
    private static void OnHostUnloading(AssemblyLoadContext ctx)
    {
        try
        {
            Log($"双版本外壳：宿主正在卸载 ALC「{ctx.Name}」⇒ 先撤掉本模组的全部 Harmony 补丁");
            BootTrace.Mark("宿主卸载 ALC ⇒ 撤销全部 Harmony 补丁");
        }
        catch { /* 忽略 */ }

        try
        {
            // ⚠ 外壳**不能**在编译期引用 0Harmony（它只引用两版都有的 sts2 API，手机端也不带 Harmony）
            //   ⇒ 反射拿 `HarmonyLib.Harmony`，再反射调 `UnpatchAll(string)`。
            var harmonyType = Type.GetType("HarmonyLib.Harmony, 0Harmony")
                              ?? FindTypeInLoadedAssemblies("HarmonyLib.Harmony");
            if (harmonyType == null)
            {
                Log("双版本外壳：找不到 HarmonyLib.Harmony ⇒ 无法撤销补丁（卸载时可能留悬空补丁）");
                return;
            }
            var instance = Activator.CreateInstance(harmonyType, new object[] { ModId });
            var unpatchAll = harmonyType.GetMethod("UnpatchAll", new[] { typeof(string) });
            if (instance == null || unpatchAll == null)
            {
                Log("双版本外壳：Harmony.UnpatchAll(string) 取不到 ⇒ 无法撤销补丁");
                return;
            }
            unpatchAll.Invoke(instance, new object[] { ModId });
            Log("双版本外壳：本模组的 Harmony 补丁已全部撤销（卸载安全）");
        }
        catch (Exception e)
        {
            try { Log("双版本外壳：撤销 Harmony 补丁失败: " + e.GetType().Name + ": " + e.Message); } catch { }
        }
    }

    /// <summary>在已加载的程序集里按全名找类型（反射兜底，找不到返回 null）。</summary>
    private static Type? FindTypeInLoadedAssemblies(string fullName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(fullName, throwOnError: false);
                    if (t != null) return t;
                }
                catch { /* 这个程序集不能扫就跳过 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 把「实现程序集」登记到本模组名下 —— 走官方的 `ModManager.AssociateAssemblyWithMod(modId, assembly)`。
    /// 用反射调用：107 那份引用里未必有这个 API，缺了也只是跳过（单机不受影响）。
    /// </summary>
    private static bool AssociateImplAssembly(Assembly asm)
    {
        try
        {
            var m = typeof(ModManager).GetMethod(
                "AssociateAssemblyWithMod",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string), typeof(Assembly) },
                modifiers: null);
            if (m == null)
            {
                Log("双版本外壳：本游戏版本没有 ModManager.AssociateAssemblyWithMod ⇒ 跳过归属登记（联机可能不正常）");
                return false;
            }
            m.Invoke(null, new object[] { ModId, asm });
            Log($"双版本外壳：已把 {asm.GetName().Name} 登记到模组 {ModId} 名下（联机序列化需要）");
            return true;
        }
        catch (Exception e)
        {
            Log("双版本外壳：登记实现程序集归属失败: " + e.GetType().Name + ": " + e.Message);
            return false;
        }
    }
    private static string? FindImpl(string dir, string fileName)
    {
        try
        {
            string direct = Path.Combine(dir, fileName);
            if (File.Exists(direct)) return direct;
            string hidden = direct + ".bin";
            if (File.Exists(hidden)) return hidden;
            return null;
        }
        catch { return null; }
    }
    /// <summary>
    /// 把实现程序集里的**所有具体 `AbstractModel` 子类**登记进 `ModelDb`
    /// （游戏只自动扫描清单声明的那个程序集，第二个程序集得我们自己来）。
    /// 不登记的症状：设 Boss 槽时报 `ENCOUNTER.XXX not present in the dictionary`、
    /// `ModelDb.Encounter<...>()` 拿不到已注册实例。
    /// </summary>
    private static void RegisterModels(Assembly asm)
    {
        try
        {
            var modelBase = typeof(MegaCrit.Sts2.Core.Models.AbstractModel);
            int injected = 0, total = 0;
            foreach (var t in GetLoadableTypes(asm))
            {
                try
                {
                    if (t == null || t.IsAbstract || t.IsInterface || t.ContainsGenericParameters) continue;
                    if (!modelBase.IsAssignableFrom(t)) continue;
                    total++;
                    if (MegaCrit.Sts2.Core.Models.ModelDb.Contains(t)) continue;
                    MegaCrit.Sts2.Core.Models.ModelDb.Inject(t);
                    injected++;
                }
                catch (Exception e)
                {
                    Log($"双版本外壳：登记模型 {t?.FullName} 失败: {e.GetType().Name}: {e.Message}");
                }
            }
            if (injected > 0)
            {
                try { MegaCrit.Sts2.Core.Models.ModelDb.InitIds(); }
                catch (Exception e) { Log("双版本外壳：InitIds 失败: " + e.GetType().Name + ": " + e.Message); }
            }
            Log($"双版本外壳：模型登记完成（{injected} 个新登记 / 共 {total} 个 AbstractModel 实现）");
        }
        catch (Exception e)
        {
            Log("双版本外壳：模型登记整体失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    private static Assembly? ResolveFromDisk(AssemblyLoadContext ctx, AssemblyName name, string modDir)
    {
        try
        {
            var candidates = new List<string> { modDir };
            try
            {
                var parent = Directory.GetParent(modDir)?.FullName;
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    candidates.AddRange(Directory.GetDirectories(parent));
            }
            catch { /* 忽略 */ }
            try
            {
                var exeDir = AppContext.BaseDirectory;
                if (!string.IsNullOrEmpty(exeDir)) candidates.Add(exeDir);
            }
            catch { /* 忽略 */ }

            foreach (var dir in candidates)
            {
                try
                {
                    var p = Path.Combine(dir, name.Name + ".dll");
                    if (!File.Exists(p)) continue;
                    var a = ctx.LoadFromAssemblyPath(p);
                    Log($"双版本外壳：依赖 {name.Name} ← {p}");
                    return a;
                }
                catch { /* 换下一个 */ }
            }

            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (a.GetName().Name == name.Name) return a; } catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// **能拿到多少算多少**的类型枚举（★ v0.2.587）。
    ///
    /// 为什么要它：实现程序集里有几个类型直接实现了 BaseLib 的接口（`ICustomMessage` 等）。
    /// 玩家**没装 BaseLib** 时，`Assembly.GetTypes()` 会整体抛 `ReflectionTypeLoadException`，
    /// 于是我们一个模型都登记不上 ⇒ 整局没有角色 Boss（表现为「模组装了但什么都没变」）。
    /// 这里改用异常里带回来的**部分结果**：坏掉的类型跳过，其余照常登记。
    /// </summary>
    private static Type[] GetLoadableTypes(Assembly asm)
    {
        try { return asm.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            var ok = new List<Type>();
            int failed = 0;
            foreach (var t in e.Types)
            {
                if (t != null) ok.Add(t);
                else failed++;
            }
            Log($"双版本外壳：有 {failed} 个类型加载不了（多半是没装 BaseLib）⇒ 其余 {ok.Count} 个照常处理");
            return ok.ToArray();
        }
        catch (Exception e)
        {
            Log("双版本外壳：枚举类型失败: " + e.GetType().Name + ": " + e.Message);
            return Array.Empty<Type>();
        }
    }
    private static void DumpLoadDiagnostics(Assembly asm)
    {
        try
        {
            var types = GetLoadableTypes(asm);
            Log($"双版本外壳：该实现里共 {types.Length} 个类型，其中名字含 ModEntry 的：");
            foreach (var t in types)
            {
                if (t.Name.Contains("ModEntry")) Log("   · " + t.FullName);
            }
        }
        catch (ReflectionTypeLoadException e)
        {
            foreach (var le in e.LoaderExceptions)
            {
                if (le == null) continue;
                Log("双版本外壳：类型加载错误: " + le.GetType().Name + ": " + le.Message);
            }
        }
        catch (Exception e)
        {
            Log("双版本外壳：枚举类型失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>游戏版本「代」—— 决定加载哪一份实现。数值只是给人看的（越小越旧）。</summary>
    private enum GameEra
    {
        /// <summary>0.111 正式版（以及更早的版本）。</summary>
        Era111 = 111,
        /// <summary>0.113 测试分支（含愚者/塔罗/恐惧）。</summary>
        Era113 = 113,
        /// <summary>0.115 主线（生命损失链多了 `DamagePreviewTiming` 参数）。</summary>
        Era115 = 115,
    }

    /// <summary>
    /// 按运行时游戏版本给出「实现 dll 的尝试顺序」，第一项是首选 —— **越新越优先：0.115 → 0.113 → 0.111**。
    /// 后面的两项只是「首选那份缺文件/装错」时的兜底（有总比没有强），`era` 回填给人看的描述（只进日志）。
    /// </summary>
    private static string[] PickImplOrder(out string era)
    {
        switch (DetectEra())
        {
            case GameEra.Era115:
                era = "0.115 主线";
                return new[] { Impl115, ImplBeta, ImplRelease };
            case GameEra.Era113:
                era = "0.113 测试分支";
                return new[] { ImplBeta, ImplRelease, Impl115 };
            default:
                era = "0.111 正式版（没探测到 0.113/0.115 特征 ⇒ 兜底）";
                return new[] { ImplRelease, ImplBeta, Impl115 };
        }
    }

    /// <summary>
    /// 判断当前游戏是 **0.115 主线 / 0.113 测试分支 / 0.111 正式版**。
    ///
    /// ★ 判据为什么不用版本号字符串：sts2 的 `InformationalVersion` 一直是 `0.1.0+<git sha>`
    ///   （日志里那些 `游戏=0.1.0+a7b9a9c…` 就是它），**看不出小版本** ⇒ 只能靠「哪个类型/哪条签名在不在」。
    ///
    /// ★ 为什么顺序是 115 → 113 → 111（2026-12-11，游戏 0.115）：
    ///   0.115 是在 0.113 基础上继续加的，0.113 的判据（塔罗牌 `TheFool` / `Judgement`）在 0.115 里**依然存在**
    ///   ⇒ 先判 113 的话 0.115 会被误判成 113、去加载**五参 override** 的 Impl113：
    ///   不崩、不报错，但奥斯提「至少留 1 血」静默失效。所以 0.115 必须排最前。
    ///
    /// 判据（都是「稳定且可区分」的特征）：
    ///   · **0.115**：① 存在枚举 `MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming`
    ///               —— 0.115 新增，`ModifyHpLost{Before,After}Osty{,Late}` 多出来的第 6 个参数就是它，
    ///               0.113 里完全没有；
    ///               ② 或者 `AbstractModel.ModifyHpLostAfterOsty` 的**参数个数 ≥ 6** —— 这是「Impl115 的两个
    ///               override 到底绑不绑得上」的真正判据，作为①同一件事的第二证据；
    ///               ③ 或者 `ValueProp` 里多了 `IsAoe` 位（0.115 追加的 bit 64，旧数值不变）。
    ///   · **0.113**：存在塔罗牌 `TheFool` 或 `Judgement`（0.111 = 无 / 0.113 = 有，实测过）。
    ///     ★ v0.2.732 的教训：更早用 `OneForAllPower` 当 beta 判据，官方把 v0.108–0.111 合进主线后
    ///     0.111 正式版也有它 ⇒ 新正式版被误判成 beta、加载 0.113 实现，进游戏 TypeLoadException。
    ///   · **其它**：一律当 0.111 正式版（兜底，与旧行为一致 —— **探测失败绝不等于什么都不加载**）。
    /// </summary>
    private static GameEra DetectEra()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (asm.GetName().Name != "sts2") continue;
                    if (IsEra115(asm)) return GameEra.Era115;
                    if (IsEra113(asm)) return GameEra.Era113;
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return GameEra.Era111;
    }

    /// <summary>0.115 独有特征（三条任一条命中即算，见 `DetectEra` 注释）。</summary>
    private static bool IsEra115(Assembly sts2)
    {
        // ① 新枚举 `DamagePreviewTiming`（0.113 完全没有）
        if (sts2.GetType("MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming", false) != null) return true;

        // ② `AbstractModel.ModifyHpLostAfterOsty` 的参数个数（0.113 = 5 / 0.115 = 6）
        //    用遍历 + 名字过滤而不是 GetMethod(name)：后者在有重载时会抛 AmbiguousMatchException。
        try
        {
            var modelType = sts2.GetType("MegaCrit.Sts2.Core.Models.AbstractModel", false);
            if (modelType != null)
            {
                foreach (var m in modelType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (m.Name != "ModifyHpLostAfterOsty") continue;
                    if (m.GetParameters().Length >= 6) return true;
                }
            }
        }
        catch { /* 忽略 */ }

        // ③ `ValueProp` 新增的 `IsAoe` 位（0.115 追加 64，旧位与数值都没变）
        try
        {
            var propType = sts2.GetType("MegaCrit.Sts2.Core.ValueProps.ValueProp", false);
            if (propType != null && propType.IsEnum && Array.IndexOf(Enum.GetNames(propType), "IsAoe") >= 0) return true;
        }
        catch { /* 忽略 */ }

        return false;
    }

    /// <summary>0.113 独有特征：塔罗牌 `TheFool` / `Judgement`（0.111 = 无 / 0.113 = 有 / 0.115 也有）。</summary>
    private static bool IsEra113(Assembly sts2)
    {
        if (sts2.GetType("MegaCrit.Sts2.Core.Models.Cards.TheFool", false) != null) return true;
        if (sts2.GetType("MegaCrit.Sts2.Core.Models.Cards.Judgement", false) != null) return true;
        return false;
    }

    private static string VersionText()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (asm.GetName().Name != "sts2") continue;
                    var attr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                    return attr?.InformationalVersion ?? asm.GetName().Version?.ToString() ?? "?";
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return "?";
    }

    private static void Log(string message)
    {
        try
        {
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SlayTheSpire2", "logs", "mod_log.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss}] [Loader] {message}{Environment.NewLine}");
        }
        catch { /* 忽略 */ }
    }
}
