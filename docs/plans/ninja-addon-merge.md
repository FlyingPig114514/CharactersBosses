# 把「玩家 boss：蕾忍」附属并进本模组（v0.2.1346）

> 用户 2026-12-17：*「那个蕾忍 boss 附属的作者 steam 创意工坊因为被毒狗举报暂时封禁了，所以他委托我把这个附属模组直接融合进本模组。模组位置 `D:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\CharBossesNinja` 和观者类似，玩家不装载蕾忍 mod 时不会出现蕾忍 boss」*

## 1. 要融合的是什么

| 项 | 值 |
| --- | --- |
| 原模组 | `CharBossesNinja`（显示名「玩家 boss：蕾忍」），工坊 3857148371（**已被封禁**） |
| 作者 | 虚空大队友 |
| 版本 | 0.10.22（最后一版） |
| 文件 | 只有 `CharBossesNinja.dll`（129,536 B）+ `CharBossesNinja.json`，**没有 pck** |
| sha256 | `C442AD22B41B2FC109C8FC702930AEA4F535683880E2370E726045EBC17CA6B1` |
| 清单依赖 | `CharacterBosses`、`LexNinja2` |
| 内容 | 4 只 Boss：刀忍 `LEXNINJA_BLADE`（1 幕）、手忍 `LEXNINJA_HAND`（2 幕）、姆忍 `LEXNINJA_MU`（2 幕）、嘉豪 `LEXNINJA_JIAHAO`（3 幕） |
| 依赖我们的方式 | **全反射**（`AccessTools.TypeByName("CharacterBosses.Core.BossKeys")`、`BossSelection.AvailableFor`、`Config.BossConfigPanel/ConfigWidgets` 的后缀） |
| 依赖蕾忍的方式 | **硬引用 55 处**（`LexNinja2.LexNinja2Code.Cards.*`、`…Character`、`…Relics`、`…Api`、`…Powers.Pain` 等） |

**为什么不做源码移植**：反编译是 72 个 `.cs` / 283 KB，其中 55 处直连 `LexNinja2` 的类型（卡牌/角色/遗物/能力）。
把它们全改反射 = 大改 + 高风险，而且作者以后若更新会白白丢掉他的代码。**结论：保留作者原样的二进制，我们只当宿主。**

## 2. 为什么不能走清单的 `extra_dlls`

游戏确实支持 `ModManifest.extra_dlls`（`ModManager.LoadExtraDlls(mod)` 会按清单把额外 dll 装进同一个 ALC），但有三个致命点：

1. 它在 `TryLoadMod(mod)` 里对着**本模组的加载时刻**做 `LoadExtraDllTypes(val4)` → `Assembly.GetTypes()`。
   那一刻（godot.log 290 行）蕾忍还没加载（656 行）⇒ 引用蕾忍基类的类型会抛 `ReflectionTypeLoadException`；
   而那一整段包在 `try/catch` 里，`catch` 会把**整个本模组**判成 `ModLoadState.Failed` —— 为了一个附属把主体弄挂，不能接受。
2. `extra_dlls` **不会**替它调 `[ModInitializer]`（`LoadExtraDllTypes` 只做 `GetTypes()`、丢掉结果）⇒ 还是要我们自己反射调。
3. 时机依旧太早（蕾忍还没加载）。

所以：**自己按正确的时序加载**。

## 3. 时序：为什么钩 `ModManager.TryLoadMod` 的后缀

`ModManager.Initialize()`（反编译 `sts2_115.dll`）的流程：

```
① ReadModsInDirRecursive / ReadSteamMods      ← 先把所有模组都探测出来（含清单与 path）
② RemoveDisabledMods / SortModList            ← 依赖排序（CharBossesNinja 排在 CharacterBosses 与 LexNinja2 之后）
③ foreach (mod in _mods) TryLoadMod(mod)      ← 逐个加载：LoadExtraDlls → 主 dll → pck → 初始化器 → Finished…
```

所以我们挂 `TryLoadMod(Mod)` 的**后缀**：

* 每个模组都会调一次 ⇒ 轮到**蕾忍**那次返回时，它的程序集 + pck 都在、初始化器也跑完了（`Finished mod initialization for 'LexNinja2'`）；
* 此时动手比附属原来的加载点只早两行（蕾忍 673 行 → CharBossesNinja 675 行），**时序等价**；
* 还在 `ModelDb.Init`（1107 行）之前 ⇒ 模型扫描看得见它的怪物/遭遇/能力/牌；
* 蕾忍还没来的时候后缀只是「什么都不做」——正在跑的那一帧（我们自己的 TryLoadMod）即使补跑也不会有动作，所以「在自己帧里装补丁」这件事没有副作用。

三道时机（都是启动期、都在 `ModelDb.Init` 之前）：

| 顺序 | 钩子 | 作用 |
| --- | --- | --- |
| 主路 | `NinjaAddonTryLoadModPatch` → `ModManager.TryLoadMod` 后缀 | 蕾忍加载完当场加载附属 |
| 第二道 | `LocTableOverrideApplyPatch.Postfix`（`LocManager.SetLanguageInternal` 后缀）里 `TryLoad("SetLanguageInternal 后缀")` | 兜「玩家把蕾忍排到我们前面 / 我们的后缀没轮上」 |
| 最后一道 + 自检 | `NinjaAddonModelDbPatch` → `ModelDb.Init(Type[])` 后缀 | 真到这一步才加载就太晚（模型扫描已过）⇒ 日志明说「本局可能抽不到」；加载过则做**自检** |

**关于帧回调**：本模组的帧回调挂在 `NStarCounter._Process` / `NEnergyCounter._Process` / `NSovereignBladeVfx._Process` 上 ——
都是**战斗 UI 节点**，主菜单阶段根本不跑。所以帧驱动做兜底是无效的（第一版曾这么写，实测日志里一行都没出现），已改掉。

## 4. 加载时要做的四件事（`src/Hooks/Core/NinjaAddonLoader.cs`）

1. **藏好独立版**：`ModManager.Mods` 里若还有 `manifest.id == "CharBossesNinja"` 的模组（玩家没删那个文件夹）
   ⇒ **跳过内置版**并留一行提示（否则同一时刻会有两份同名程序集 + 同一个 Harmony id，注册与补丁都会重复）。
2. **载进我们所在的同一个 ALC**：`AssemblyLoadContext.GetLoadContext(typeof(NinjaAddonLoader).Assembly).LoadFromAssemblyPath(path)`
   （失败退 `Assembly.Load(bytes)`）。别名/依赖解析才和本模组一致（`sts2`、`0Harmony`、`LexNinja2` 都在这个上下文里）。
3. **登记归属**：`ModManager.AssociateAssemblyWithMod("CharacterBosses", asm)` ⇒ 游戏把它算成**本模组**的程序集，
   模型扫描才会注册它的怪物/遭遇/能力/牌（同 v0.2.819 那条教训：不登记 = 联机序列化报 `not associated with any mod`）。
4. **反射调它自己的入口**：`CharBossesNinja.Plugin.Initialize()`（`[ModInitializer("Initialize")]`；
   里面是 `Harmony.PatchAll(自己)` + `RosterPatches.Install` + `IconOverridePatches.Install` + `ModConfigGuard.TryInstall` + `NinjaIcons.Init`）。
   若当时 `LocManager.Instance != null`（异常时序），再手动调一次 `CharBossesNinja.LocInject.Postfix()`（`MergeWith` 幂等）。

**文件位置**：`install-mod.bat` 把 `vendor\CharBossesNinja\CharBossesNinja.dll` 复制成
`mods\CharacterBosses\CharBossesNinja.dll.bin`（沿用三份实现的 `.dll.bin` 约定：外部兼容性扫描器不会把它当成一个独立模组实现，
见 `install-mod.bat` 里 v0.2.588 那段）。加载器按模组目录找 `.dll.bin` → `.dll`。
放磁盘而不是塞 pck，是因为附属自己会用 `Path.GetDirectoryName(Plugin.Assembly.Location)` 存 4 个开关文件
（`charbosses_blade_ninja.txt` 等）—— 有真实路径才落得下来。

## 5. 实机验证（2026-12-17，本机，游戏 0.115）

### A. 装了蕾忍（正常情况）

`godot.log`：

```
616: [INFO] Finished mod initialization for 'LexNinja2' (LexNinja2).
617: [INFO] Associated assembly CharBossesNinja, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null with mod CharacterBosses
634: [WARN] [CharBossesNinja] [CharBossesNinja] 阵容/设置面板挂钩完成（BossKeys=True, BossSelection=True, Panel=True, Widgets=True）
635: [WARN] [CharBossesNinja] [CharBossesNinja] 图标接管：已挂在 CharacterBosses.Patches.TopBarBossIconFallbackPatch.Postfix 之后
692: [WARN] [CharBossesNinja] [CharBossesNinja] 载入完成 v0.10.22（姆忍：倒映→扫腿）
```

`mod_log.txt`：

```
[17:14:01] [CharBoss] 内置蕾忍附属：已载入 CharBossesNinja 0.0.0.0（触发点=ModManager.TryLoadMod 后缀，文件=…\mods\CharacterBosses\CharBossesNinja.dll.bin）
[17:14:01] [CharBoss] 内置蕾忍附属：蕾忍 Boss 已启用（刀忍/手忍/姆忍/嘉豪，来自 CharBossesNinja v0.10.22）
[17:14:07] [CharBoss] 内置蕾忍附属自检：4/4 只蕾忍 Boss 的遭遇模型已进 ModelDb（LEXNINJA_BLADE=已登记 / LEXNINJA_HAND=已登记 / LEXNINJA_JIAHAO=已登记 / LEXNINJA_MU=已登记）
```

* `Associated assembly … with mod CharacterBosses` 紧跟在蕾忍那行后面 ⇒ **时机就是设计的那一点**；
* 附属自己的 15 条挂钩日志全部「已挂上」、`BossKeys=True, BossSelection=True, Panel=True, Widgets=True` ⇒ 它反射我们的 API 成功；
* 自检 4/4 ⇒ 4 只 Boss 的遭遇模型确实进了 `ModelDb`（这就是「阵容里能抽到她」的前提）；
* 全程没有 `DuplicateModel` / `not associated with any mod` / `Exception thrown while loading mod`。

### B. 把蕾忍藏起来（`LexNinja2.json` 改名，模拟没装）

`mod_log.txt`：

```
[17:15:35] [CharBoss] 内置蕾忍附属：未检测到蕾忍模组（LexNinja2）⇒ 内置的 4 只蕾忍 Boss 不启用（本模组其余内容不受影响）
```

`godot.log` 里 `LexNinja2` / `CharBossesNinja` **一次都没出现**（没载入、没登记归属、没挂任何补丁），
没有致命错误，正常进主菜单（`Time to main menu: 28,724ms`）。⇒ **门控成立**。

## 6. 玩家侧要注意的一件事

融合之后**必须删掉 `mods\CharBossesNinja\` 这个文件夹**（或者从工坊退订那个已被封禁的物品）。
留着的话：

* 我们的加载器会认出独立版并**跳过内置版**（日志会写明），所以不会重复注册；
* 但独立版还是得靠蕾忍那 55 处硬引用 —— 效果与融合版一致，只是少了我们这套门控与自检日志。

本机这台已经把它挪走（备份在 `.tmp/CharBossesNinja-standalone-backup/`，原样留存）。

## 7. 已知的口径缺口

`docs/bosses.md` / 百策页 / xlsx 那份「全部 Boss 一览」**不会**列出这 4 只蕾忍 Boss ——
那份是 `tools\wiki-dump` **反射本模组 DLL** 导出、再由 `tools\wiki\make-bosses-md.ps1` 生成的，
而蕾忍的 Boss 定义在**附属那个 dll 里**（运行时才加载）。要列进去得让 wiki-dump 也扫 `vendor\CharBossesNinja\CharBossesNinja.dll`，
那是另一件事（用户没让做）。**这一版的对外说明已写进 README.md / README_en.md。**

## 8. 复核清单

* 构建 115 / 113 / 111 各 **0 错误**；
* 装机 `[verify] 3 份实现的版本串都是 v0.2.1346  OK`，`- Ninja addon copied: CharBossesNinja.dll.bin [needs LexNinja2 to activate]`；
* A / B 两次实机启动的日志（上面逐字抄录）；
* 没打包、没上传、没推送（用户没说要做）。
