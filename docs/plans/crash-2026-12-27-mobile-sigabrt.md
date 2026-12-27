# 玩家崩溃复盘：手机版 0.111.1 在普通小怪房打第一张牌 → 进程 SIGABRT（未定位到责任方）

> 2026-12-27。玩家（手机版，18 个模组）先报「和联机大厅同时装、在小怪房打一张就闪退」，
> 第一次只给了启动段日志；**这次给了 Android 的进程退出信息**（启动器剪贴板）。下面是从这份
> dump 能读出的事实、我们做了什么、以及还缺什么。

## 1. 这份 dump 到底说了什么

```
Android 进程退出原因：REASON_CRASH_NATIVE
Android 退出信号：6 (SIGABRT)      进程运行时长：1m 33s
pid 8678, tid 8972, name: GLThread 138
signal 6 (SIGABRT), code -1 (SI_QUEUE), Abort message: 'Aborting process.'
  #00 libc.so (abort+164)
  #01 libcoreclr_real.so (offset 0xb7000)          ← abort 是 **CoreCLR 自己调的**
```

- **`abort()` 来自 libcoreclr**（#01 就是 coreclr），不是 Godot 引擎、也不是 GL 驱动 ⇒ 是**托管侧**触发的
  致命终止（未处理异常 / 栈溢出 / FailFast / 内部错误），被 Android 归成 `REASON_CRASH_NATIVE`。
- 崩在 **GLThread**（渲染线程），Android 只抓到 2 帧 ⇒ **没有托管栈**，光凭这份 dump 点不了名。
- 时长 93 秒 ⇒ 正好是「开一局、走到第一个小怪房、打第一张牌」的时间。

### 崩前游戏侧最后几行（`godot.log` 尾巴）

```
[INFO] Creating NCombatRoom with mode=ActiveCombat encounter=CORPSE_SLUGS_WEAK.     ← 普通小怪房
[INFO] [RandomForeseer] Mirror for OnPlay will best-effort infer behavior for unregistered …Cards.Bash.
[INFO] Player 1 playing card BASH (targeting 噬尸蛞蝓 (index 1))                    ← 打 BASH
ERROR: Condition "!is_inside_tree()" is true. Returning: false
   at: can_process (scene/main/node.cpp:889)                                       ← ★ 关键
[WARN] Asset not cached: res://images/powers/vulnerable_power.png                  ← BASH 正好新建「易伤」图标
```

`can_process` + `!is_inside_tree()` 是 Godot 的「**拿一个已经不在场景树里的节点**去问它能不能处理」
（Tween / 动画目标被 `RemoveChild` 或 `QueueFree` 之后还有人用它）。它和「打一张牌就崩」在时间上
完全对上：出牌 → 生成「易伤」能力图标 / 播动画 → 有东西把节点摘出树 → 之后再用它。

## 2. 这份 dump 不能证明是我们

- 这是 `CORPSE_SLUGS_WEAK` 普通小怪房，**场上一只我们的角色 Boss 都没有**；我们所有的逐帧对账
  （手牌栏 / 展示区回收 / 状态栏对账）都被 `BossHandUi.CurrentBoss == null` 挡在门外 ⇒ **没跑**。
- 但翻代码发现**有三个钩子在普通战斗里照跑**（挂在原版 `NPowerContainer` 上）：
  `PowerIconAddDedupePatch`（`Add` 前缀）、`PowerIconRemoveFallbackPatch`（`Remove` 后缀）、
  以及（被上面闸门挡住的）周期对账。它们会 **`RemoveChild` + `QueueFree`** 生物的 Power 图标节点 ——
  **正是 `BASH → 易伤图标` 这条路径上的节点**。它们的用意（消掉我们 Boss 造成的重复「跟踪锁定」图标、
  补原版 `Remove` 在战斗外跳过回收的漏洞）**只因为我们的 Boss 才存在**。
- 同时这份日志里还挂着别的可疑项：`sts2_lan_connect@0.6.4`（联机大厅）、
  `RandomForeseer@0.21.0`（正在给 `Bash` 的 OnPlay 做 mirror，预览类、会克隆战斗状态）、
  `MintySpire2`、`STS2_Things`、`WoLuGuo`、`Watcher@0.10.23`、`EnchantLib`、`RitsuLib`、`BaseLib` …
  **18 个**，所以 A/B 仍是必需的。

## 3. 本轮改了什么（v0.2.1705）—— 缩小嫌疑面 + 本来就该这样

`src\Hooks\Patches\PowerIconNodeReconcilePatch.cs`：

1. **加闸门 `InOurFight()`**（`BossHandUi.CurrentBoss != null` 或战斗状态里有 `CharBossMonster`）：
   `HandleAdd` / `HandleRemoveFallback` / `ReconcileAll` 三个入口在**没有我们 Boss 的战斗里直接放行原版**
   （连容器登记都不参与），并打一行「这一场没有我们的角色 Boss ⇒ 图标去重/对账整段不参与」。
   **我们的 Boss 在场时行为与以前完全一致。**
2. **读不到 `Model` 的节点不再摘**：原版 `NPower.Create(power)` → `AddChildSafely` 之间有一小段
   「节点已在 `_powerNodes`、`Model` 还没绑好」的窗口；以前把它当「残留」直接 `RemoveChild + QueueFree`
   ⇒ 谁随后碰它都是 `!is_inside_tree()`。现在跳过，下一轮再看。
3. **残留/重复要连续盯够 1.5 秒才回收**（`_orphanSince` 表，与 `StrayBossCardQueuePatch` 的 1Hz 兜底同口径）：
   刚建出来 / 刚被摘掉的图标都会短暂对不上账，立刻回收就是和原版抢节点。

⚠ 这是**降低我们在这条路径上的存在感**，不是「已证明修好」。真要定性还需要 §4。

## 4. 还缺的证据（按价值排序）

1. **启动器自己的「导出崩溃报告」**（他那条剪贴板里就写着「可导出崩溃报告进一步排查」）——
   如果它抓了 stderr/logcat，coreclr 的 `Unhandled exception…` / `Stack overflow.` / `FailFast` 就在那，
   那才是「谁抛的」。
2. **我们的 `characterbosses_trace.txt`**（无缓冲写盘；装了 `UnhandledException` / `ProcessExit` /
   首过异常面包屑）—— 一次「一键导出」就带上了。**这次他还没给。**
3. **A/B（10 秒一步，最能定性）**，按这个顺序单个关掉再打同一张牌：
   ① `sts2_lan_connect`（联机大厅）→ ② `RandomForeseer` → ③ `MintySpire2` → ④ `STS2_Things` / `WoLuGuo`
   → 最后「只留 BaseLib + RitsuLib + 我们」。
   - 关掉某个就不崩 ⇒ 对着那两个模组的补丁找重叠点（出牌 / 能力图标 / 预览节点）；
   - 只留库也崩 ⇒ 是我们（那就要靠 ①② 的栈定位）。
4. 他现在这一版是不是 **v0.2.1705**（1704 之前日志里没有上面的闸门日志；1705 起日志会多一行
   「这一场没有我们的角色 Boss ⇒ 图标去重/对账整段不参与」——**如果这行没出现且照样崩，就能排除这条路**）。

## 4.5 第二轮证据：玩家把剪贴板内容导成了 docx（v0.2.1705，14:43→15:41，三个进程）

> 玩家那边**导不出来文件**（应用私有目录），但 `mod_log.txt` 的剪贴板副本（400 行）被导成了文档。
> 里面能看清两次「打完牌就没了」的全过程，以及**一条指向别人的铁证**。

**时间线**（每个 `[Loader]` 行 = 新进程）：

| 时刻 | 事件 |
|---|---|
| 15:14:46–50 | 进程 1：`SLIMES_WEAK` 开打 → 玩家第 1 回合 → 打牌 → **NRE 爆发** → 进程消失 |
| 15:21:22 | 进程 2 重启（= 玩家重新开游戏） |
| 15:21:32 | 启动期：`MissingMethodException` × 4（见下） |
| 15:22:18 | 进程 2：打牌 → **同样的 NRE 爆发 × 7** → 进程消失 |
| 15:23:18 | 进程 3 重启，之后一直到 15:41 都在主菜单按 F8 导出日志 |

**① 我们的锅（已修，v0.2.1707）**

```
[15:22:18] ⚠ 启动期异常#6: NullReferenceException | at MegaCrit.Sts2.Core.Entities.Creatures.Creature.get_Name()
[15:22:18] 杂耍复制：[v2] 原版杂耍前缀判定失败: Object reference not set to an instance of an object.
```

一秒钟里连着 7 次 ⇒ **每打一张牌抛一次**，来源是我们 `JugglingCopies.OnVanillaJugglingAboutToCopy` 里那行
`Log($"… 拥有者={owner.Name} …")`。反编译 `Creature.Name`：

```csharp
if (IsMonster) return Monster.Title.GetFormattedText();
if (RunManager.Instance.IsSingleplayerOrFakeMultiplayer) return Player.Character.Title.GetFormattedText();
return PlatformUtil.GetPlayerNameRaw(RunManager.Instance.NetService.Platform, Player.NetId);   // ← 装了联机模组之后这条链是空的
```

也就是说**只要装了联机类模组，玩家生物的名字就取不到** ⇒ `Creature.Name` 抛 NRE。
我们那行日志撞上它 ⇒ 异常把整段「杂耍复制」逻辑打断（`catch` 里只打了一句失败）。
修法两件：`OnVanillaJugglingAboutToCopy` 把「这一场有没有杂耍战」的判断提到打日志之前、
日志改用安全取名；另加 **`CreatureNameSafePatch`（`Creature.get_Name` 的 Finalizer）** ——
只吞 NRE、换成「玩家(角色 id)/怪物/无名生物」这种兜底名，让**任何**模组/原版再也撞不出这个异常。

**② 指向别人的铁证：有个模组是给 0.113+ 编的，跑在 0.111.1 上**

```
[15:21:32] ⚠ 启动期异常#2: MissingMethodException: Method not found:
   'Void MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby.SetLocalCharacter(
        MegaCrit.Sts2.Core.Models.CharacterModel, Boolean)'
```

对照三个参考库：

| 构建 | `StartRunLobby.SetLocalCharacter` |
|---|---|
| 0.111（正式版，含 0.111.1） | `void SetLocalCharacter(CharacterModel character)` ← **一个参数** |
| 0.113 / 0.115 | `void SetLocalCharacter(CharacterModel character, bool isRotatingDread)` ← 两个参数 |

⚠ **2026-12-27 更正：调用方是 `BaseLib v3.4.10`，不是联机大厅。**

- 第一版我按命名空间（`Multiplayer.Game.Lobby`）猜是 `sts2_lan_connect@0.6.4`。**猜错了** ——
  把 [emptylower/STS2-Game-Lobby](https://github.com/emptylower/STS2-Game-Lobby) 整个源码树和
  发布的 `sts2_lan_connect.dll`（v0.6.4）翻了一遍，`SetLocalCharacter` **一次都没出现**。
- 改法（实测）：扫本机装的所有模组 DLL 里带不带这个字符串 → 命中的是
  `BaseLib.dll`、`SteamRandomMatchMod.dll`、`Loadout.dll`、`CrossVersionCompat.*`、`jf_stone_bowlbug.dll`；
  玩家那 18 个模组里**只有 `BaseLib@v3.4.10`** 在名单内。再用 `tools\tmp\apidiff\apidump.dll refs`
  把本机同版本 BaseLib 的 sts2 引用倒出来：

  ```
  METHOD  MegaCrit.Sts2.Core.Multiplayer.Game.Lobby.StartRunLobby  SetLocalCharacter  2
          MegaCrit.Sts2.Core.Models.CharacterModel,System.Boolean   BaseLib.dll
  ```

  ⇒ `BaseLib v3.4.10` **写死了 0.113+ 的两参签名**，而它自己的 manifest 写着
  `min_game_version: 0.111.1`（玩家和本机都是这个版本号）⇒ 元数据说支持、代码其实不支持，
  **在 0.111.1 上一启动就 4 次 `MissingMethodException`**。
- 同一个现象还有 `InvalidOperationException: Version terminated in an invalid place! Parse state is
  Minor | at SemanticVersion.FromString` —— 我们自己的代码不用 `SemanticVersion`，也是别的模组在炸。

**③ 正确的修法：装 CVC（CVC-CrossVersionCompat，工坊 `3783150604`）**

社区里已经有个专门干这件事的模组，**我们本机装着、玩家的 18 个模组里没有**：

- 它的说明：「CVC 会在 Mod 加载前扫描并尝试修复接口差异」= 加载前用 Mono.Cecil 把「按新版编的调用」
  改写成兼容实现（manifest 里 `repairBrokenCalls / allowNewerMods / reviveDeadOverrides` 都是开的），
  并带 `Payload.0110 / 0111 / 0113 / 0114 / 0115` 五套载荷；
- 规则表里**正好有 `StartRunLobby_SetLocalCharacterLegacy`**（`CrossVersionCompat.Rules.dll` 实测命中），
  也就是它认得这一次修复。

⇒ 给玩家的话：**装上 CVC-CrossVersionCompat**（或把 BaseLib 换成与 0.111.x 匹配的版本 / 把游戏升到 0.113+）。
我们自己的模组**不去改别人的 IL**：那种 transpiler 补丁改完对不对没法验、对方一升级就误伤。

**③ 顺带确认**：F8 导出在手机上是通的（日志里 8 次 `按到 F8 了` → `characterbosses_report_*.zip`
都生成成功了），只是落在应用私有目录取不出来 —— v0.2.1706 的剪贴板改造就是为这个。

## 4.6 第三轮：玩家装了 CVC + v0.2.1707 之后又崩了一次（剪贴板紧凑包，16:50–16:55）

v0.2.1707 的「按字符预算 + 带面包屑」剪贴板生效了（`诊断包已复制到剪贴板：日志 26 行 +
面包屑 18 行 / 3539 字符`，一条聊天消息装得下）。这次拿到两条：

**① 玩家已经把 CVC 装上了** —— 面包屑里能看到 CVC 在干活，它自己也抛了一条：

```
[16:50:56] · 启动期异常#20: InvalidOperationException: No supported compiler-generated
   async state machine was found. | at CrossVersionCompat.InfixRewriter.ResolveAsyncBody(MethodDefinition kickoff)
```

CVC 的「改写 async 方法」在某个模组上没找到编译器生成的状态机（它自己会兜住，不是致命的）。
说明 CVC 确实按我说的在修跨版本调用。

**② 我们的 NRE 还在（1707 之后）**，而且这次栈里**只有我们一帧**：

```
[16:52:23] · 启动期异常#21（栈里有我们）: NullReferenceException
   | at CharacterBosses.Core.JugglingCopies.OnVanillaJugglingAboutToCopy(JugglingPower power, CardPlay cardPlay)
```

1705 那次是 `at Creature.get_Name()`（`owner.Name`，已在 1707 改成安全取名）；这次**没有 get_Name 帧**
⇒ 空的是**内联进来的属性/字段**（`power.Owner` / `owner.CombatState` 之类）。紧接着就是进程消失、
16:54:28 新进程起来。

**两个诊断短板（都在 v0.2.1708 修了）**：

1. **重启把崩溃现场挤掉了**：剪贴板包只保留「最新的行」，而崩完之后玩家会重启游戏 ⇒
   那 27 行全是 16:54 新进程的启动日志，16:52 崩的那一瞬一行都没有。
   ⇒ 1708 起：先找**最近一次进程边界**（`[Loader] 双版本外壳：游戏=` / `[外壳] Initialize 开始`），
   把它**之前**的一段单独作为「崩之前（上一个进程的最后 N 行）」带上，预算各分一半。
2. **一帧就吃光配额**：一帧完整签名 100+ 字，700 字预算里只塞得下 1 帧 ⇒ 只知道"是我们这个方法抛的"，
   不知道是哪一句。⇒ 1708 起 `CrashTrace.ShortFrame` / `StartupWatchdog.Describe` 把帧砍成
   「类型.方法」，同样预算能留 6~8 帧。

**顺手加固**：`OnVanillaJugglingAboutToCopy` 逐字段防弹（`TryOwner/TryCombat/TryCard/TryPlayer/SafeAmount`，
全部单独 try/catch），并在最前面就把「普通战斗」挡掉 —— 这条路径在没有杂耍战 Boss 时**不该碰任何东西**。

## 4.7 另一条线（2026-12-27 晚，**本机 0.115**）：第四幕点第一个火堆 → 原生崩（已定位、已修）

用户本地（0.115 + Act4Heart v1.1.11）在**第四幕（THE_ENDING）第一个火堆**闪退。`mod_log` / `godot.log`
里没有任何托管异常（`characterbosses_trace.txt` 停在 20:28:10）—— 典型的**原生崩**。证据在三个地方：

**① Windows 事件日志 `.NET Runtime` 1026（20:29:16）给了完整托管栈**（`Get-WinEvent` 可读）：
```
at Godot.NativeCalls.godot_icall_2_875(…)
at Godot.GodotObject.Call(Godot.StringName, Godot.Variant[])
at MegaCrit.Sts2.Core.Nodes.Audio.NRunMusicController.UpdateTrack(RoomType)
at DynamicClass.MegaCrit.Sts2.Core.Nodes.Audio.NRunMusicController.UpdateTrack_Patch1(NRunMusicController)
at MegaCrit.Sts2.Core.Runs.RunManager+<EnterRoomInternal>d__229.MoveNext()
…
at MegaCrit.Sts2.Core.Rooms.RestSiteRoom+<EnterInternal>d__7.MoveNext()
```
**② Application Error 1000**：`coreclr.dll` 0xc0000005（访问违例），崩溃转储
`%LOCALAPPDATA%\CrashDumps\SlayTheSpire2.exe.5064.dmp`（61 MB，20:29:26）。

**③ 反编译 `NRunMusicController.UpdateTrack(RoomType)` —— 这个重载里只有一处 `Call`，而且只在火堆走**：
```csharp
public void UpdateTrack(RoomType roomType) {
    if (!NonInteractiveMode.IsActive) {
        MusicProgressTrack track = GetTrack(roomType);
        UpdateTrack("Progress", (float)track);
        if (_runState.CurrentRoom is RestSiteRoom)
            ((GodotObject)_proxy).Call(_updateCampfireAmbienceCallback, Variant.op_Implicit(0));   // ← 崩在这
    }
}
```

**为什么踩空**：`godot.log` 里
`[ERROR] Act music bank failed to load after 3 attempts; music will not follow combat state.
path=res://banks/desktop/Act4Heart/Act4Heart.bank`
—— 而实查 `Act4Heart.pck`（v1.1.11）**里面一个 `.bank` 文件都没有**（只有 `banks/desktop/Act4Heart`
这个目录名字符串）⇒ 原生层去调 `update_campfire_ambience` 时踩空。

⇒ **不是我们的逻辑崩的**（栈里 `UpdateTrack_Patch1` 只是我们那条观察补丁包出来的帧），但**我们正好
是能在它之前拦住的那一层** —— 那条无参 `UpdateTrack()` 就是从 `EnterRoomInternal` 进来的入口。

**v0.2.1709 的闸门**（`Patches\MusicTracePatch.cs`）：
`CampfireWithMissingActBank()` —— **当前房间是火堆** 且 **当前幕 `ActModel.MusicBankPaths` 的文件一个都不存在**
⇒ 跳过原版这次 `UpdateTrack`（不调 `update_campfire_ambience`）；同一个闸门也挂在 `UpdateTrack(RoomType)`
重载上（`UpdateTrackRoomTypePatch`，必须写死参数类型数组，`UpdateTrack` 有 3 个重载）。
普通三幕 / 别的房间一个字节都不改。日志会写
`BGM：火堆 + 本幕音乐 bank 缺失 ⇒ 跳过原版 UpdateTrack（…coreclr 0xc0000005）`。

**顺带修掉我们自己的一个真 bug**：`BossBgm.OnLastBossDied` 是**每帧**被调的
（`BossFrameTickPatch` 在「最后一只 Boss 已死且没有别的 Boss 活着」期间每帧都进），以前没有幂等闸门 ⇒
那一场 6 秒里跑了 **336 次**：336 次 `set_parameter(死亡段落=5)` + 336 个 20 秒 `SceneTreeTimer`
（日志 `SceneTreeTimer #9 … #344`）。v0.2.1709 起 `if (_deathPlaybackScheduled) return;`。

⚠ 验证：本机 `STS2MenuControl(8081)` 在 0.115 上是坏的（`Could not load type LobbyPlayer`）、
`STS2MCP(15526)` 没有「继续」这个动作 ⇒ 没法程序化续档点那个火堆，只能用户自己点一次。
判据：日志里出现上面那行「火堆 + 本幕音乐 bank 缺失」= 闸门生效（同时不再崩）。

## 5. 顺带说明：之前那批「补丁类挂载失败」与本次崩溃无关

同一天白天已核对（见 `docs\plans\game-111-1-adapt.md`）：那批失败和**本机健康 0.115 环境**几乎逐条相同，
`method null` 的是「那个模组没装」；属于我们自己的 5 个（`LoseHpInternal` 签名 + 两个参数名写错）
已在 v0.2.1703/1704 修掉并在 0.111.1 上实测（失败类 19 → 14）。
