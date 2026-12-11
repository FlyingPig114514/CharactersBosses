# BaseLib 依赖 / MLM 加载上下文 —— 决策报告

> 写于 2026-12-11。**只出结论、不改代码、不动清单**。
> 输入：① MLM 0.5.3 反编译（`D:\SteamLibrary\steamapps\workshop\content\2868840\3788556097\ModLaunchManager.dll`，2 849 280 B，写于 2026-12-03 20:30，清单 `ModLaunchManager.json` 自报 `"version": "0.5.3"`）；② `sts2.dll` 反编译（`MegaCrit.Sts2.Core.Modding.ModManager` / `Helpers.ReflectionHelper`）；③ 本机实际配置（`%APPDATA%\SlayTheSpire2\ModLaunchManager\mod_launch_manager_settings.json`、`godot.log`、`active_mods.json`）；④ 我们自己的外壳与载荷程序集。
> 背景（v0.2.920 / v0.2.921）见 `docs/plans/changelog-history.md` L7816–7881。

---

## 0. 一句话结论

**MLM 0.5.3 没有「修好」这个加载上下文问题 —— 它把「隔离模组加载」变成了默认关闭。** collectible ALC 那套机制、`mod_launch_manager.load_context`、以及「game-context 模组的 `dependencies` 沿依赖图提升」**三样全部原样保留**。默认关闭时**所有**模组都进游戏本体上下文，所以那两行赖以生效的前提（一部分模组在可卸载 ALC 里）根本不成立。

⇒ **可以去掉 `dependencies`，改回真正的软依赖**（代码侧早就准备好了，只是被清单挡住）。
⇒ 但要接受一条**残余风险**：玩家只要在 MLM 设置里打开「隔离模组加载」，BaseLib 就会重新被塞进 collectible ALC，0.4.11 那个致命错误**原样回来**（我们靠 `LoadFromAssemblyPath` 的 IL preflight 仍会被钉在本体上下文）。要连这条也消灭，只有"路线 B：彻底去掉两个静态 BaseLib 类型"。

---

## 1. 证据速览

| 问题 | 0.4.11（当时的结论） | 0.5.3（本次实测） | 证据 |
|---|---|---|---|
| 还创建 collectible ALC 装别的模组吗？ | 是，每个模组一个 | **是，代码一行没删**；但只在「隔离模组加载」开着时才走这条路 | `CollectibleModAssemblyLoader.ModAssemblyLoadContext : base($"MLM:{name}:{guid}", isCollectible: true)` |
| 怎么决定本体 / 可卸载上下文？ | 读 `load_context`，否则 IL preflight | **同一套四层顺序**（见 §2.2），只是外面多了一道总闸 | `ModAssemblyLoadingPolicy.ReadRequirement` / `ModAssemblyPreflight.Inspect` |
| 还读 `mod_launch_manager.load_context` 吗？ | 读 | **读，一字没改** | `ReadRequirement` 里的 `TryGetProperty("mod_launch_manager")` → `TryGetProperty("load_context")` |
| game-context 模组的 `dependencies` 还会被提上来吗？ | 会 | **会，一字没改** | `ModAssemblyLoadingPolicy.Build` 里的 BFS 队列 + `"dependency of game-context mod "` |
| 有没有新增「自动把被 game-context 模组引用的程序集提上来」？ | 无 | **仍然没有按程序集级别做**。新增的是 ① 宿主契约白名单共享 ② 已加载同名程序集共享 ③ preflight 兜底（都是缓解「重复副本」，不解决「游戏上下文 vs 可卸载」的分裂） | §2.4 |
| 隔离开关默认值 | 推测默认开（那份设置文件里是 `true`） | **默认关**；而且**旧键名读不出来了** | `LauncherPreferences.ModIsolation` 无初始化器 ⇒ `false`；JSON 键名 `isolatedModLoading`，本机文件里是 `modIsolation` |

---

## 2. MLM 0.5.3 的加载策略（反编译逐条）

### 2.1 collectible ALC 仍在，但只是「可选功能」

```csharp
// ModLaunchManager.CollectibleModAssemblyLoader.ModAssemblyLoadContext
internal ModAssemblyLoadContext(string mainAssemblyPath, AssemblyLoadContext hostContext)
    : base($"MLM:{Path.GetFileNameWithoutExtension(mainAssemblyPath)}:{Guid.NewGuid():N}", true)   // ← isCollectible: true，每模组一个
```

`Install()` 成功时自己打的日志就是新策略的自白：

```csharp
GD.Print("[ModLaunchManager] mod loading policy ready: game context by default, optional collectible isolation available in settings.");
```

### 2.2 决定上下文的完整顺序（0.5.3 实际生效的调用链）

```
DeferredModLoader.Install（Harmony 补丁 ModManager.TryLoadMod，把 vanilla 的
        AssemblyLoadContext.LoadFromAssemblyPath(...) transpile 成 LoadFromCollectibleContext(...)）
  └─ DeferredModLoader.LoadNext / FinishResume
       └─ CollectibleModAssemblyLoader.PrepareLoadPlan(_projectedOrder, MlmLocManager.ModIsolation)   ← ★总闸
            └─ 隔离开关 = false ⇒ _loadDecisions 为**空字典**、_isolationEnabled = false
  └─ 真正加载时：
       LoadFromCollectibleContext(vanillaContext, assemblyPath)
         ① FindOwningMod 找不到归属 ⇒ 直接走 vanilla（游戏上下文）
         ② !_isolationEnabled        ⇒ UseGameContext = true, "isolated mod loading disabled by the player"
         ③ 隔离开着：_loadDecisions[mod]
               └─ 读清单 mod_launch_manager.load_context：
                    "game" ⇒ true,  "manifest requests the game's load context"
                    "auto" / 没有 / 没有 mod_launch_manager ⇒ Automatic()
                          └─ ModAssemblyPreflight.Inspect(<mod.path>/<id>.dll)（IL 预检）
                               命中 ⇒ true；什么都没命中 ⇒ UseGameContext: false（可卸载）
                    其它值 / 读清单失败 / 预检异常 ⇒ true（**fail-safe：一律保本体上下文**）
         ④ 若 UseGameContext：vanillaContext.LoadFromAssemblyPath(...)，日志
              "[ModLaunchManager] loading {id} in the game's context: {reason}. Runtime removal requires restart."
            否则：new ModAssemblyLoadContext(...) 可卸载，日志同处另一条分支
  └─ 之后（只有隔离开着才有意义）：
       ModAssemblyLoadingPolicy.Build(mods)  —— 再沿 `dependencies` 图做一次 BFS 提升（§2.3）
```

关键代码（0.5.3 原文）：

```csharp
internal static void PrepareLoadPlan(System.Collections.Generic.IEnumerable<Mod> mods, bool isolationEnabled = false)
{
    _isolationEnabled = isolationEnabled;
    _loadDecisions = isolationEnabled ? ModAssemblyLoadingPolicy.Build(mods)
                                      : new Dictionary<Mod, ModAssemblyLoadDecision>();
}
```

```csharp
// LoadFromCollectibleContext —— 这就是「0.5.3 真正变了的东西」
if (!_isolationEnabled)
{
    modAssemblyLoadDecision = new ModAssemblyLoadDecision(UseGameContext: true, "isolated mod loading disabled by the player");
}
```

### 2.3 `dependencies` 提升：还在，一字未改

```csharp
// ModLaunchManager.ModAssemblyLoadingPolicy.Build
Queue<Mod> val2 = new Queue<Mod>(array.Where(mod => decisions[mod].UseGameContext));
while (val2.TryDequeue(out Mod val3))
{
    // ...遍历 val3.manifest.dependencies，按 id 在全部模组里查
    foreach (Mod val4 in array3)
        if (!decisions[val4].UseGameContext)
        {
            decisions[val4] = new ModAssemblyLoadDecision(UseGameContext: true,
                                        "dependency of game-context mod " + val3.manifest.id);
            val2.Enqueue(val4);           // ← 传递性 BFS：依赖的依赖也会跟上来
        }
}
```

**这就是 v0.2.921 那两行里真正起作用的那一行。它没变。** 注意它只看 `UseGameContext` 这个**结果**——无论这个结果来自清单的 `load_context: game` 还是来自 IL preflight，起点都算数。

### 2.4 新增的「更聪明」处理是什么（都不是我们想要的那种）

1. **宿主契约白名单**（0.4.11 已有，只是名单变长）：`sts2`、`0Harmony`、`GodotSharp`、`Steamworks.NET`、`ModLaunchManager` 一律从游戏上下文共享，另加 `HostDependencyAssemblies`（= `typeof(ModManager).Assembly.GetReferencedAssemblies()`，即 sts2 自己的引用闭包）。
2. **同名已加载程序集共享**（`FindAlreadyLoadedAssembly`）：`AppDomain.CurrentDomain.GetAssemblies()` 里已有同名程序集就**复用它**，不再载第二份。⇒ 缓解"BaseLib 被装两遍"，但**不改变**"BaseLib 在哪一类上下文里"这个问题：如果 BaseLib 已在某个可卸载 ALC 里，本体上下文的模组引用它照样是 CLR 禁止的跨上下文引用。
3. **IL preflight 更严**（对我们是"更保险"）：`Inspect` 现在扫 `AppDomain.add_AssemblyResolve` / `add_TypeResolve`、`Assembly.LoadFrom|LoadFile|UnsafeLoadFrom`，再对含 `AssemblyLoadContext.GetLoadContext|get_Default` 的方法跑一遍栈分析；**任何一个环节抛异常都返回 `UseGameContext: true`**（fail-safe）。
4. `MlmPluginHost.PluginLoadContext`（MLM 自己的插件 ALC）—— 与模组加载无关。

**没有**任何"看到本体上下文模组引用了 collectible 程序集、就自动把它提上来"的逻辑。

### 2.5 隔离开关的默认值 —— 以及本机实际状态

```csharp
// LauncherPreferences（MlmLocManager 用的是同一个类）
[JsonPropertyName("isolatedModLoading")]
public bool ModIsolation { get; set; }          // ← 没有初始化器 ⇒ bool 默认 false

private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
// 只有大小写不敏感，**没有旧键名迁移**
```

本机 `%APPDATA%\SlayTheSpire2\ModLaunchManager\mod_launch_manager_settings.json`（最后写入 **2026-11-24 13:15**，正是加那两行的同一天）：

```json
{ "statisticsCloudSync": true, "language": "system", ..., "modIsolation": true, "background": "auto", ... }
```

两个要点：

* 键名是 **`modIsolation`**，而 0.5.3 的属性名是 **`isolatedModLoading`** ⇒ **这个 `true` 在 0.5.3 里读不出来**，`ModIsolation` 会退回默认 `false`。
  （旁证：同一份文件里没有 `configCloudSync` / `saveCloudSync`，说明它是 0.5.x 之前的版本写的。）
* 因此 **0.5.3 在本机（以及任何拿旧设置文件升级的玩家）的实际行为 = 隔离关闭 = 所有模组进本体上下文**。
  玩家若在 MLM 设置页手动打开开关，会写入新键 `isolatedModLoading: true` —— 那一刻起 `dependencies` 重新变成承重墙。

> ⚠ 这条"旧键被无视"的结论来自反编译（属性名 + 无反序列化映射）。我没有 0.4.11 的 DLL 可直接对照，所以"0.4.11 用的是什么键"属于推断；但**"0.5.3 读不到 `modIsolation` 这个键"是确定的**。想 100% 确认，见 §7 步骤 0。

### 2.6 顺带：0.5.3 的 preflight 会把**我们**判成什么

我们装的那份是**双版本外壳**（`CharacterBosses.dll` 16 KB + `CharacterBosses.Impl111.dll.bin` 2.5 MB）。外壳里：

```csharp
AssemblyLoadContext val = AssemblyLoadContext.GetLoadContext(typeof(LoaderEntry).Assembly) ?? AssemblyLoadContext.Default;
...
val2 = val.LoadFromAssemblyPath(text3);
...
catch { val2 = Assembly.LoadFrom(text3); }        // ← 兜底命中 preflight 的 "Assembly.LoadFrom"
```

⇒ 即使把 `load_context: game` 删掉，preflight 也会把我们钉进本体上下文（v0.2.921 的实机日志就是这么写的：`loading CharacterBosses in the game's context: preflight: loads assemblies outside its owning context at Initialize IL_0240`）。
⇒ **两行里真正承重的是 `dependencies`，`load_context` 只是"防 preflight 以后改规则"的保险。**

而 BaseLib（`3737335127\BaseLib\BaseLib.dll`，v3.4.9）的元数据里 `AssemblyLoadContext` / `LoadFrom` / `add_AssemblyResolve` **出现次数都是 0** ⇒ 隔离开着时 preflight 对它的判定是 `UseGameContext: false`（"preflight found no native-loading requirement"）⇒ **会被装进可卸载 ALC**。这就是全部问题的引信。

---

## 3. 能不能去掉 `dependencies`？——能，代价见矩阵

| MLM「隔离模组加载」 | 清单写法 | BaseLib 落在 | 我们落在 | 结果 |
|---|---|---|---|---|
| **关（0.5.3 默认）** | 现有两行 | 本体 | 本体 | ✅ 正常（`dependencies` 此时纯属多余） |
| **关** | 只留 `load_context` | 本体 | 本体 | ✅ 正常 |
| **关** | 两行都删 | 本体 | 本体（preflight） | ✅ 正常 |
| 关 | 任意，但玩家**没装 BaseLib** + **有** `dependencies` | — | — | ❌ `MOD_ERROR.MISSING_DEPENDENCY` ⇒ **整个模组被拒载**（§4） |
| 关 | 只留 `load_context`，玩家没装 BaseLib | — | 本体 | ✅ **真正的软依赖**：模组照常加载，少两个功能 |
| **开** | 现有两行 | 本体（被 BFS 提上来） | 本体 | ✅ 唯一在隔离模式下安全的写法 |
| **开** | 只留 `load_context`（去掉 `dependencies`） | **可卸载 ALC** | 本体 | ❌ **0.4.11 那个致命错误原样回来** |
| **开** | 两行都删 | **可卸载** | 本体（preflight） | ❌ 同上（preflight 不会因为删了 `load_context` 就放我们进可卸载） |

**判断**：在 0.5.3 的默认配置下，`dependencies` 已经从"救命的那一行"退化成"一枚哑弹"——它唯一的正面作用只在「玩家手动打开隔离」时成立，而它每天都在产生负面作用：**没装 BaseLib 的玩家直接玩不了**（而我们代码里 `BaseLibPresence` / `BaseLibMissingNotice` 那套降级逻辑本意就是为此准备的，现在全是死代码路径）。

**所以：可以去掉，改回软依赖。** 代价是把"隔离模式开着 + 没装/装着 BaseLib"这一格重新变成崩溃风险。缓解手段（按性价比排序，都不必现在做）：

1. 在工坊/README 写明「**用 MLM 时请不要打开"隔离模组加载"**」（零成本，覆盖现实中的绝大多数玩家）。
2. 给 MLM 作者报这个 bug：它的 preflight 把"引用可卸载程序集的本体上下文模组"当成无解，而它其实有能力像 `dependencies` 那样把被引用的程序集提上来。
3. 走§5 的路线 B，把两个静态 BaseLib 类型消灭 —— 之后两种模式下都无风险。

---

## 4. `dependencies` 对游戏本体 loader 的副作用（Q4 的答案）

**会。而且是硬拒载，不是警告。**

`sts2.dll` → `MegaCrit.Sts2.Core.Modding.ModManager.TryLoadMod`：

```csharp
foreach (ModDependency declaredDependency in mod.manifest.dependencies)
{
    Mod mod2 = _mods.FirstOrDefault(m => m.manifest?.id == declaredDependency.id);
    if (mod2 == null || mod2.state != ModLoadState.Loaded)
        list2.Add(declaredDependency.id);                 // ← 没装 / 装了但没加载成功，都算缺
    else if (declaredDependency.minVersion != null) { /* 版本解析失败 / 版本过低 ⇒ 各自一条 LocString */ }
}
if (list2.Count > 0)
{
    LocString locString9 = new LocString("main_menu_ui", "MOD_ERROR.MISSING_DEPENDENCY");
    locString9.Add("id", ...); locString9.Add("missingCount", ...); locString9.Add("missingDependencies", text);
    list.Add(locString9);
    Log.Error($"Tried to load mod {modId}, but it depends on mods which have not been loaded: {text}!");
    mod.state = ModLoadState.Failed;
}

if (mod.state != ModLoadState.None)      // 后面的 LoadExtraDlls / LoadFromAssemblyPath / PCK 全部跳过
{
    mod.errors = (list.Count == 0) ? null : list;
    InvokeOnModDetected(mod);
    return;
}
```

* `ModLoadState` 枚举：`None, Loaded, Failed, Disabled, DisabledDuplicate, AddedAtRuntime`。
* 表现：主菜单弹「模组加载错误」清单（`MOD_ERROR.MISSING_DEPENDENCY`，带 `missingDependencies=BaseLib`），**我们的 DLL 一个字节都不会被加载**，游戏本体还能进主菜单，但所有 Boss 替换、联机阵容、卡组全部不存在 —— 玩家看到的是"这模组装了但什么也没发生 / 报错"。
* MLM 在场时**同样如此，而且更早**：`DeferredModLoader.TrySkipUnavailableDependencies` 会在调 vanilla 加载器之前就跳过我们：

```csharp
DependencySkips[mod] = array; SkippedThisLaunch.Add(mod); mod.state = (ModLoadState)3;   // = Failed
GD.Print($"[ModLaunchManager] skipping {mod.manifest?.id} this launch: required mods not initialized: {ids}");
```
（它 `WillLoad(mod)` 的判定就是 `mod.state == Loaded`，所以 MLM 自己也是"缺依赖 = 不要这个模组"。）

* 另有 `min_version` 的四条错误：`DEPENDENCY_MIN_VERSION_INVALID / DEPENDENCY_VERSION_MISSING / DEPENDENCY_VERSION_INVALID / DEPENDENCY_VERSION_UNSUPPORTED`。我们写的是 `min_version: "3.3.5"`，本机 BaseLib 是 v3.4.9 ⇒ 目前通过；但**去掉 `dependencies` 就同时丢掉了这道版本闸门**（版本太老的 BaseLib 会被静默接受，直到我们的反射登记代码对不上结构）。
* **不会**因为我们声明了 `dependencies` 而影响联机模组清单比对：那份清单只收 `affects_gameplay == true` 的模组，BaseLib 是 `false`（见 `BaseLib.json`）。

---

## 5. 「彻底软依赖」的另一条路：可行性评估（**只评估，不动手**）

前提事实：两个静态类型都在**载荷**里（`CharacterBosses.Impl111.dll.bin`），外壳不引用 BaseLib。引用点统计：`BossPicksMessage` 15 处、`CustomMessageWrapper` 9 处、`ICustomMessage` 5 处、`SimpleModConfig` 4 处、`ModConfigRegistry` 1 处。

### 路线 A：消灭自定义网络消息的静态引用（`BossPicksMessage : ICustomMessage`）

现状：消息类本体很小（4 个 `string` 字段 + `Serialize`/`Deserialize`/`HandleMessage`/`ShouldBroadcast`），
难的部分**已经做完了** —— `Core/BaseLibMessageRegistration.cs` 早就在用纯反射往 BaseLib 的
`CustomMessageWrapper.CustomMessageToId` / `IdToCustomMessage` 两张表里直接登记（因为 BaseLib 的
`ReflectionHelper.GetSubtypesInMods` 看不见我们的实现程序集）。

**原版替代路径确实存在**：

```csharp
// MegaCrit.Sts2.Core.Multiplayer.Serialization
public interface INetMessage : IPacketSerializable { bool ShouldBroadcast {get;} NetTransferMode Mode {get;} LogLevel LogLevel {get;} bool ShouldBuffer {get;} }
public static class MessageTypes {  // Initialize(): INetMessageSubtypes.All + ReflectionHelper.GetSubtypesInMods<INetMessage>()
    public static int TypeToId<T>() where T : INetMessage; ... }
// MegaCrit.Sts2.Core.Multiplayer.Game.INetGameService
void SendMessage<T>(T message, ulong playerId) where T : INetMessage;
void SendMessage<T>(T message) where T : INetMessage;
void RegisterMessageHandler<T>(MessageHandlerDelegate<T> handler) where T : INetMessage;
```

即：把 `BossPicksMessage` 改成 `: INetMessage`（**原版类型，永远在**），发送/接收改走 `INetGameService` 的泛型方法 ⇒ 编译期零 BaseLib 引用。

**但有两个真实拦路虎**：

1. **id 分配**。BaseLib 的 id 是 `FullName.ComputeBasicHash()` 的确定性哈希；原版走 `NetTypeCache<INetMessage>` 的**列表序号**（`INetMessageSubtypes.All` 顺序 + 扫描到的模组类型顺序）。序号**不是**确定性哈希 ⇒ 只要两端的模组集合/加载顺序不同，同一个 id 会指向不同类型 ⇒ 解出来的包完全是别的东西（比"没同步"更糟）。必须先把 `NetTypeCache` 的 id 算法反编译清楚；如果它真是按序号，就得自己接管注册（反射写它的私有表），等于又做一遍 `BaseLibMessageRegistration`。
2. **扫描器同病**。`ReflectionHelper.GetSubtypesInMods<INetMessage>()` 和 BaseLib 用的是同一个助手，对我们的实现程序集同样"看不见"（这正是 v0.2.772 的老坑）。`MessageTypes.Initialize()` 早于我们、且是一次性缓存 ⇒ 仍要反射注入。

**工作量**：1–2 天（含双端联机验证 + id 稳定性论证）。**风险：中高**。这条通道是联机正确性的命脉（v0.2.711 / desync 那一串事故都在这条线上），改坏的代价远大于"没装 BaseLib 少一个功能"。

### 路线 B：消灭配置页的静态引用（`BossConfigModConfig : SimpleModConfig`）

现状：`Config/BossConfigModConfig.cs` 1061 行，`override VisibleInModList()` + `override SetupConfigUI(Control)`；外壳（标题/滚动/返回/恢复默认）由 BaseLib 的 `NModConfigSubmenu` 提供；注册走 `BossConfigBaseLibBootstrap.RegisterCore()` → `ModConfigRegistry.Register("CharacterBosses", config)`（已标 `NoInlining` + 先问 `BaseLibPresence.Available`）。

**无继承就用不了 BaseLib 的插件点**（`ModConfigRegistry.Register` 的形参类型就是 `SimpleModConfig`）。所以只有三条出路：

* **B1 反射注册**：保留 `SimpleModConfig` 语义，但用 `Reflection.Emit` 在运行时现场生成一个 `SimpleModConfig` 子类、把两个虚方法转发到我们的静态方法。
  **工作量 2–3 天，风险高**：要跨"类型在可卸载 ALC 里"这一层做 emit（`TypeBuilder` 必须指到 BaseLib 所在的 ALC 才能解析基类），签名/泛型/Godot 对象参数全都要手工对齐，一旦 BaseLib 改签名就静默失效。**不推荐**。
* **B2 改回自绘面板**：回到 2026-10-28 之前的做法 —— 自己搭一个 `Control` 面板，挂在原版主菜单的子菜单栈里（`Patches/BossConfigRegisterPatch.cs` 已经有可用的切点）。
  **工作量 2–4 天，风险中**：好消息是 1061 行里绝大部分是自建的 `HBoxContainer` + 文本行（`CreateRawLabelControl` / `InfoLabel` / `CreateDividerControl` 都能直接复用），真正依赖 BaseLib 的只有外壳与两行 override；坏消息是这 1061 行踩过一堆 UI 坑（勾选框落点跑出屏幕、A6 顺序、焦点邻居……），回归测试成本不低。
* **B3 不做 UI**：只留"手改 `%APPDATA%\SlayTheSpire2\mod_configs\CharacterBosses\charbosses_config.cfg`"。
  **工作量 0**（代码已支持，`BossConfig` 的读写与 BaseLib 无关），**功能降级明显**：玩家没法在游戏里调 A1–A6。

### 对比与建议

| | 路线 A（消息） | 路线 B（配置页） |
|---|---|---|
| 收益 | 联机同步不再依赖 BaseLib | 配置界面不再依赖 BaseLib |
| 工作量 | 1–2 天 | B1 2–3 天 / B2 2–4 天 |
| 风险 | 中高（id 稳定性 + 扫描器） | B1 高（运行时 emit）/ B2 中（UI 回归） |
| 失败后果 | 联机分叉 | 设置页难看/不可用 |
| 若两条都做完 | 两份清单行都可删，隔离模式开着也不会崩 | 同左 |

**建议：现在先不做。** 理由：它们解决的是"玩家手动打开 MLM 隔离开关"这一格，而那格的概率远低于"没装 BaseLib"。先按§6 走 R1 拿到真正想要的软依赖，把 A/B 记成待办；如果 MLM 以后把隔离改成默认开启（0.4.11 就是那样），那就**必须回头做路线 B2**（A 可以先不做，B2 是消灭致命错误的充分条件——致命错误只需要**不再有类型继承 collectible 里的类型**，那正是 `BossConfigModConfig` 干的）。

---

## 6. 建议（按顺序，给决定用）

**R1（推荐，先做）——去掉 `dependencies`，保留 `mod_launch_manager.load_context: game`**

```json
"mod_launch_manager": { "load_context": "game" }
```
* 得到的：真正的软依赖（没装 BaseLib 也能启动、少两个功能并提示）；不再有 `MOD_ERROR.MISSING_DEPENDENCY` 硬拒载。
* 放弃的：① `min_version: 3.3.5` 版本闸门 ② 依赖图强制排序 ③ 隔离模式下的保命符。
* 需要补的（都很小，但属于改代码，等你要做时再说）：`BaseLibPresence.Detect()` 里除了"程序集在不在"，再判一次"它和我是不是同一类上下文"（`AssemblyLoadContext.GetLoadContext(baseLibAsm)?.IsCollectible`），不一致时当作"不可用"并写日志 —— 这能提前给出可读的诊断，而不是让玩家撞 CLR 致命错误。
* 文档/工坊说明里加一句：**用 MLM 时不要开「隔离模组加载」**。

**R2（保守，零风险）——什么都不改**，只在工坊页/README 明写"必须安装 BaseLib（工坊 3737335127）"。代价是软依赖那一整套代码继续当摆设，且**任何一个只想试玩的玩家都会被硬拒载**。

**R3（彻底，长期）——路线 B2（+ 可选 A）**，把两个静态 BaseLib 类型消灭，两份清单行都变成纯保险。**不着急，但要在 MLM 把隔离开成默认之前做完。**

---

## 7. 验证步骤（决定改之后，怎么在本机确认"不装 BaseLib 也能启动"）

> 前提提醒：**本机现在根本没加载 MLM**。最近三次启动的 `godot.log` 里一条 `[ModLaunchManager]` 都没有，`active_mods.json` 里也没有它的 DLL（工坊条目仍是 `subscribed`，所以是被游戏内模组设置关掉了）。所以任何与"隔离模式"有关的实测，**先把 MLM 启用**；只验证 R1 的话反而建议**先不启用**（这样可以干净地测"没装 BaseLib"）。

**步骤 0（确认隔离开关的真实默认值，30 秒）**
启用 MLM → 主菜单进 MLM 设置页 → 看「隔离模组加载」开关是开还是关。
（想要更硬的证据：把 `%APPDATA%\SlayTheSpire2\ModLaunchManager\mod_launch_manager_settings.json` 先备份再删掉，让 MLM 重新写一份，看新文件里 `isolatedModLoading` 是 `true` 还是 `false`。）

**步骤 1（改清单后，验证"缺 BaseLib 也能启动"）**
1. 备份 `src\CharacterBosses.json`，去掉 `dependencies` 整段，保留 `mod_launch_manager`。
2. 编译装机（`install-mod.bat`）——注意游戏目录那份清单也要同步。
3. **把 BaseLib 挪走**：最省事的做法是在游戏内模组设置里关掉 BaseLib（工坊目录别删，删了 Steam 会重下）。若走文件路线，把 `D:\SteamLibrary\steamapps\workshop\content\2868840\3737335127` 临时改名。
4. `tools\close_sts2.ps1` → 清 `godot.log` / `mod_log.txt` → `tools\launch_sts2.ps1` → `tools\wait_sts2.ps1`。
5. 看日志（`%APPDATA%\SlayTheSpire2\logs\`）：

   | 期望 | 说明 |
   |---|---|
   | `[INFO] Loading assembly DLL ...\mods\CharacterBosses\CharacterBosses.dll` | 我们被加载了 |
   | **没有** `MOD_ERROR.MISSING_DEPENDENCY` / `Tried to load mod CharacterBosses, but it depends on mods which have not been loaded: BaseLib!` | 硬拒载已解除 |
   | **没有** `A non-collectible assembly may not reference a collectible assembly` / `GameStartupError` | 跨上下文没炸 |
   | `mod_log.txt` 里 `[CharBoss] 没检测到 BaseLib ⇒ 配置界面不可用（仍然可以手改 …charbosses_config.cfg）` | 降级路径真的走到了 |
   | 主菜单「模组配置」里**没有** CharacterBosses 页；进战斗后 Boss 仍是角色 Boss（铁甲战士/静默猎手…） | 功能只少了两个 |
6. 反例对照（可选，确认清单行确实是元凶）：把 `dependencies` 加回去，重复 3–5，应当看到 `MOD_ERROR.MISSING_DEPENDENCY` 且模组完全不生效。

**步骤 2（不卸载 BaseLib 的快捷验证：用现成的调试开关）**
`Core/BaseLibPresence.cs` 里有个现成口子 —— 在 `mods\CharacterBosses\` 放一个空文件 `charbosses_force_no_baselib.txt`，就会**强制按"没装 BaseLib"处理**（日志会明写）。这条只验证"降级代码路径"（配置注册、消息发送被跳过），**不能**替代步骤 1 —— 它不能证明"缺 BaseLib 时 CLR 层不会炸"，因为 BaseLib 其实还在。
（同理还有 `charbosses_open_config.txt`：放上去主菜单会自动打开配置子菜单，用来验证装了 BaseLib 时功能是好的。）

**步骤 3（改回软依赖后再验一遍"装了 BaseLib 一切照旧"）**
删掉 `charbosses_force_no_baselib.txt`、装回 BaseLib → 期望 `mod_log.txt` 出现
`[CharBoss] 已把配置注册进 BaseLib：主菜单 →「模组配置」→ CharacterBosses`，
配置页 A1–A6 都在；联机建房后 `[CharBoss] 勾选同步：…` 正常（房主广播、客人上报）。

**步骤 4（只测风险，别在发布环境开）**
启用 MLM + 在 MLM 设置里**打开**「隔离模组加载」+ 清单走 R1（无 `dependencies`）：
`godot.log` 里应出现
`[ModLaunchManager] loading BaseLib in the game's context: …` **不再出现**（BaseLib 走了可卸载分支），
而我们自己仍是 `loading CharacterBosses in the game's context: manifest requests the game's load context`，
随后应在 `ReflectionHelper.ModTypes`（DevConsole 构造）处炸回 0.4.11 那个 `NotSupportedException`。
这条用来**证明残余风险真实存在**，也是给 MLM 作者报 bug 的证据。
反过来，把 `dependencies` 加回去、隔离仍开着，应当看到
`loading BaseLib in the game's context: dependency of game-context mod CharacterBosses` —— 两行照旧保命。

---

## 8. 诚实边界（没验证到的）

* **0.4.11 的 `modIsolation` 键名**：只从本机那份 2026-11-24 的设置文件反推，手里没有 0.4.11 的 DLL 可对照。
* **`NetTypeCache` 的 id 算法**：`MegaCrit.Sts2.Core.Multiplayer.Serialization.NetTypeCache\`1` 这个泛型在 ilspy-cli 的 `type` 命令下取不到定义（转义问题），所以路线 A 里"原版 id 是不是按序号"这一条**未确认**，评估按最坏情况（非确定性）给的。
* **`ModAssemblyPreflight.Analyze` 的栈分析细节**：只读到它会产出一条 `loads assemblies outside its owning context` 之类的 reason，没有逐指令复现它的判定表；但我们自己 0.4.11 的实机日志已经给出了结论（我们被判进本体上下文），结论不依赖这层细节。
* **`mod.state == 1` 的含义**：`Build()` 的过滤条件是 `(int)mod.state <= 1`，即 `None`/`Loaded`；`DeferredModLoader.WillLoad` 用 `== Loaded`。两处不完全一致，但都不影响本文结论。
