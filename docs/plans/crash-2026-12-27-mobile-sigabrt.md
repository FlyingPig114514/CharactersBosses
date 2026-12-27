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

**② 指向别人的铁证：`sts2_lan_connect`（联机大厅）是给 0.113+ 编的，跑在 0.111.1 上**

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

日志里要的是**两个参数**那个 ⇒ 调用方模组按 0.113+ 编译，在 0.111.1 上方法根本不存在。
命名空间 `Multiplayer.Game.Lobby`（联机大厅），玩家的 18 个模组里只有
`sts2_lan_connect@0.6.4` 做这件事 —— **它在这台 0.111.1 上从启动就是一具残骸**。
（同一次启动还有 `InvalidOperationException: Version terminated in an invalid place!
Parse state is Minor | at MegaCrit.Sts2.Core.Debug.SemanticVersion.FromString` —— 我们自己的代码不用
`SemanticVersion`，同样是别的模组在解析版本串时炸的。）

⇒ **这一步终于是「和联机大厅同时装就不行」的实证**：不是我们和它抢补丁，是**它的版本对不上**。
要他做的一句话版本：**把 `sts2_lan_connect` 关掉（或换成支持 0.111.x 的版本）再试**。

**③ 顺带确认**：F8 导出在手机上是通的（日志里 8 次 `按到 F8 了` → `characterbosses_report_*.zip`
都生成成功了），只是落在应用私有目录取不出来 —— v0.2.1706 的剪贴板改造就是为这个。

## 5. 顺带说明：之前那批「补丁类挂载失败」与本次崩溃无关

同一天白天已核对（见 `docs\plans\game-111-1-adapt.md`）：那批失败和**本机健康 0.115 环境**几乎逐条相同，
`method null` 的是「那个模组没装」；属于我们自己的 5 个（`LoseHpInternal` 签名 + 两个参数名写错）
已在 v0.2.1703/1704 修掉并在 0.111.1 上实测（失败类 19 → 14）。
