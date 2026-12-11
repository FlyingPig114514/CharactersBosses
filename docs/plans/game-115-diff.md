# 游戏 0.115 版 API 差异报告 + 本模组影响评估

> 只读分析，**本报告作者没有改动 `src/` 下任何代码，没有装机/打包/commit**。
> 归档：`.refs\sts2_115.dll`（`sts2_113.dll` / `sts2_111.dll` 均未覆盖）。
> 工具与复跑脚本：`tools\tmp\apidiff\`（`run-diff.ps1` 一键重跑全部结论）。
> 生成日期：2026-12-11。
>
> 备注：生成本报告期间，**另有并行 agent 在同一工作区改动 `src/` 下的内容侧代码**
> （`Core/NecrobinderScript.cs`、`Monsters/CharBossMonster.cs`，做「播种→碎骨」这类 0.115 平衡适配）。
> 因此本报告里 §5 的 `override`/目标体检是**基于 09:44 那一刻的源码快照**；若这些文件之后再变，
> 重跑一次 `run-diff.ps1` 即可刷新（结论不受影响：那两处 `override` 在 `Powers/BossOstyUndyingPower.cs`，不在这两个文件里）。

---

## 0. 一句话结论

0.115 对我们**只有一个真实破坏点，但它同时打断编译和一条补丁**：
官方把 `MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming`（新枚举）作为**新参数**塞进了整条「生命损失修正」调用链
（`AbstractModel.ModifyHpLost{Before,After}Osty{,Late}`、`Hook.ModifyHpLost`、`CreatureCmd.GetDamageResults{,Preview}`）。

后果：
- **2 处 `override` 会编译失败**（`src/Hooks/Powers/BossOstyUndyingPower.cs:202 / :207`）；
- **1 处补丁目标会静默挂载失败**（`src/Hooks/Patches/VanillaSlipperyFixPatch.cs:104`，滑溜修复失效）。

其余变化（含枚举、删除的类型、删掉的公开方法）**都不影响我们**，逐条验证见下。
另外：`%APPDATA%\...\mod_log.txt` 里最后一段启动在 **12/11 00:02:30**，而游戏是 **09:42** 更新的 ⇒
**日志里没有任何 0.115 会话**，日志中的挂载失败 100% 是 0.113 时代的问题，与本次更新无关。

---

## 1. 归档

| 文件 | 大小 | 备注 |
|---|---|---|
| `.refs\sts2_115.dll` | 10,914,816 B | 本次新增；源 `data_sts2_windows_x86_64\sts2.dll`，mtime `2026-12-11 09:42:04` |
| `.refs\sts2_113.dll` | 10,700,288 B | 未动 |
| `.refs\sts2_111.dll` | 9,757,184 B | 未动 |

`.refs\sts2_115.dll` 的 SHA256 = `395DC11003EA6ABED934D9CE13CEC62C151715B30399A0D7805978A4E3BDBBF0`
（与游戏目录里那份逐字节相同，复制后校验过）。

---

## 2. 差异总览（元数据级，非源码树 diff）

用 `System.Reflection.Metadata` 直接读 PE 的表，把两个程序集导成「类型 / 方法 / 属性 / 字段（含枚举常量值）」的规范化清单再比对
（比 `ilspycli dump` 两棵源码树逐文件比对更准：不会因为反编译器的排版/命名细节产生噪声）。

| 指标 | 数值 |
|---|---|
| 类型 | 10,737 → **10,867**（新增 346 / 删除 216；剔掉编译器生成物后 **+93 / −27**） |
| 成员 | 新增 5,447 / 删除 3,698 |
| 同名但签名变了 | 324 |
| 疑似改名（参数表相同、名字不同） | 1,349 |
| 枚举成员/数值变化 | 7 |
| **我方补丁目标**（`src/Hooks/**` 抽出） | 318 条原始 / **270 条唯一**（473 个 .cs 文件） |
| **我方编译期接口面**（从已编译的 `CharacterBosses.Impl113.dll` 反查） | **856 个 sts2 类型 + 669 个 sts2 成员** |

**关键旁证**：那 856 个类型 + 669 个成员在 0.115 里**全部仍然解析得通**（参数个数也匹配）。
也就是说 0.115 没有删掉任何一个我们实际绑定的 API —— 唯一的编译破坏来自 **`override`**（C# 的 override 不产生 MemberRef，
所以只查引用表是看不见的，必须单独扫源码，见 §5）。

---

## 3. 差异清单（按对我们的影响从大到小）

> 「我们用在哪」= `补丁目标` / `编译期引用` / `仅原版内部`。
> `impact=0` 的行取自 `tools\tmp\apidiff\out\members-changes.tsv`。

### P0-① 生命损失链新增 `DamagePreviewTiming` 参数 —— 编译失败 + 补丁失效

**新枚举**（0.113 完全不存在，0.115 新增）：

```
MegaCrit.Sts2.Core.Entities.Creatures.DamagePreviewTiming : System.Enum
    None = 0, Immediate = 1, Poison = 2
```

**签名变化（旧 → 新，新参数一律追加在末尾，只有 `Hook.ModifyHpLost` 是插在中间）**：

| 类型 / 成员 | 旧签名 | 新签名 | 我们用在哪 |
|---|---|---|---|
| `AbstractModel.ModifyHpLostBeforeOsty` | `(Creature, decimal, ValueProp, Creature, CardModel):decimal` | 末尾 + `DamagePreviewTiming`（6 参） | **`override` @ `BossOstyUndyingPower.cs:202`** ⇒ 编译失败 |
| `AbstractModel.ModifyHpLostAfterOsty` | 同上 | 同上 | **`override` @ `BossOstyUndyingPower.cs:207`** ⇒ 编译失败；**补丁目标 @ `VanillaSlipperyFixPatch.cs:104`**（`SlipperyPower` 版）⇒ 挂载失败 |
| `AbstractModel.ModifyHpLostBeforeOstyLate` | 同上 | 同上 | 仅原版内部 |
| `AbstractModel.ModifyHpLostAfterOstyLate` | 同上 | 同上 | 仅原版内部 |
| `SlipperyPower.ModifyHpLostAfterOsty` | `(Creature, decimal, ValueProp, Creature, CardModel):decimal` | 末尾 + `DamagePreviewTiming` | **补丁目标**（滑溜修复的记账钩子） |
| `BufferPower.ModifyHpLostAfterOstyLate` | 同上 | 同上 | 仅原版内部（原版自己改了） |
| `IntangiblePower.ModifyHpLostAfterOsty` | 同上 | 同上 | 仅原版内部 |
| `TungstenRod.ModifyHpLostAfterOsty` | 同上 | 同上 | 仅原版内部 |
| `Hook.ModifyHpLost` | `(IRunState, ICombatState, Creature, decimal, ValueProp, Creature, CardModel, HpLossHookPhase, ref IEnumerable<AbstractModel>):decimal` | 在 `CardModel` 与 `HpLossHookPhase` **之间插入** `DamagePreviewTiming`（9 参） | 0 引用（未直接调用） |
| `CreatureCmd.GetDamageResults` | `(IRunState, ICombatState, Creature, decimal, ValueProp, Creature, CardModel, CardPlay):DamageResults` | 末尾 + `DamagePreviewTiming`（9 参） | **语义相关**：`BossDamagePredictor` 是照这条管道复刻预览的 |
| `CreatureCmd.GetDamageResultsPreview` | `(… 7 参):List<DamageResult>` | 末尾 + `DamagePreviewTiming`（8 参） | 同上（`BossDamagePredictor` 注释里点名引用） |

**为什么这是 P0**：`DamagePreviewTiming` 不是「多传一个用不上的参数」，而是官方**把「这是预览还是真扣」这件事变成了显式入参**
（`None` / `Immediate` / `Poison`）。原版 4 个 Power/Relic 的 override 全都跟着改了签名。
我们这边的影响有两层：
1. 硬伤：2 处 override 少一个参数 ⇒ 用 115 编译直接报 `no suitable method found to override`；
2. 软伤：`BossOstyUndyingPower` 里 `RealDamageGate` 这类「只拦真伤害、不拦预览」的闸门，现在**可以不用猜了** ——
   直接读 `timing != DamagePreviewTiming.None` 就能判预览，比现有启发式（`Depth` 计数、状态对账）更稳。

### P0-② 修正 `SlipperyPower` 补丁：滑溜修复会静默失效

- 文件：`src/Hooks/Patches/VanillaSlipperyFixPatch.cs:104`（`MarkPatch`）
- 现状：`new[] { typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(Creature), typeof(CardModel) }` —— 5 个
- 0.115 实际：6 个（多了 `DamagePreviewTiming`）
- Harmony 行为：按显式类型数组解析 ⇒ 目标为 `null` ⇒ `Mod.eEntry` 的逐类 try/catch 记一行
  `补丁类 MarkPatch 挂载失败（已跳过，不影响其它补丁）`，**其余补丁照常**，所以游戏不会崩，
  但「滑溜压伤后的补层」这一条修复会**悄悄不生效**（这正是最危险的一类：不崩、不报错、数值不对）。
- 同文件 `ConsumePatch`（`:124`，`SlipperyPower.AfterDamageReceived` 6 参）**未受影响**，声明与 0.115 逐字一致。

### P1-③ `Hook.BeforeSideTurnEnd` 新增 `System.Action` 参数

```
旧: static (ICombatState, CombatSide, IEnumerable<Creature>):Task
新: static (ICombatState, CombatSide, IEnumerable<Creature>, System.Action):Task
```
- 我们用在哪：0 引用（`SideTurnEndTimingPatch` 打的是 `Hook.BeforeTurnEnd`，那个方法**根本不存在**，见 §5）。
- 但注意：`GameCompat` 探测结果里 `BeforeSideTurnEnd=有`。这条钩子**语义也变了**（多了个回调），
  属于「回合结束时机」这条线，直接关系到我们 `SideTurnEndTimingPatch` / 回合推进对账那一批逻辑。下一步接这条钩子时必须带 `Action`。

### P1-④ `CombatManager.AddTurnEndCardToPlayPileWithDelay` 被删除

```
旧: (CardModel, System.Single):Task   ← public，0.115 里整个消失
```
- 我们用在哪：0 引用。属于「回合结束塞牌」的公开入口没了；若下一步要复刻这类行为得另找路径。

### P2-⑤ 其余（已确认不影响我们，列出来备查）

| 变化 | 旧 → 新 | 我们用在哪 |
|---|---|---|
| `HoverTip.GetHoverTipAlignment` | 删掉了 `(Godot.Node2D, float)` 重载，只留 `(Godot.Control, float)` | 0 引用 |
| `UnlockState..ctor` | `(IEnumerable<string>, IEnumerable<ModelId>, int)` → 末尾 +1 个 `int` | **构造函数 0 引用**（类型本身有 3 处引用，只是当实参传给 `Player.CreateForNewRun`，该签名未变） ⇒ 安全 |
| `ProgressState` 统计属性 | `Wins` / `Losses` / `NumberOfRuns` / `BestWinStreak` / `FastestVictory` 全删 → 换成 `GetTotalNumberOfRuns()` 等 | 0 引用 |
| 一批卡的 `ExtraHoverTips` override | 从 `Alignment`/`Automation`/`Bloodletting`/…/`TheStar`/`Wisp` 等 **18 张卡**上消失（我们接口面内；全库共 43 处 `get_ExtraHoverTips`+`ExtraHoverTips` 增删）。悬停提示改成数据驱动 + 新的 `StaticHoverTip.Melody` | 0 引用 |
| `Models.Powers.YahPower+Data` | 嵌套 `Data` 类删除；同时新增 `DislikeYouPower+Data` / `LullabyPower+Data` / `ShowOffPower+Data`（原版 Power 的 `Data` 化重构） | 仅原版内部 |
| `AttackCommand._singleTarget` 字段 | public 字段消失 | 0 引用 |
| `NMapScreen` / `CeremonialBeast` / `UnlockState` 的一批 `<b__>` 编译器生成方法 | 改名/消失 | 噪声，无意义 |

> `RENAME_LIKELY` 1349 条里绝大多数是编译器生成的 lambda（`<>c__DisplayClass…`/`<xxx>b__N_M`）编号漂移，
> 真正有语义的改名在我们接口面里只有 `ProgressState` 那一组。

---

## 4. 枚举 / 常量值变化（最容易被忽略的一类，逐条核过）

| 枚举 | 变化 | 我们引用数 | 影响 |
|---|---|---|---|
| `MegaCrit.Sts2.Core.ValueProps.ValueProp` | **新增** `IsAoe = 64`（`Unblockable=2 / Unpowered=4 / Move=8 / SkipHurtAnim=16 / FromArrow=32` **数值全部不变**） | **9 处** | **安全**：纯追加位标志，旧的位运算与 `ValuePropExtensions.IsPoweredAttack` 语义不变。⚠ 但今后「群体攻击」会被打上第 64 位，我们若用**等值比较**（`props == ValueProp.Move`）而不是位测试就会漏判 |
| `MegaCrit.Sts2.Core.Entities.Multiplayer.ActionSynchronizerCombatState` | **数值重排**：`EndTurnPhaseOne 3→4`、`NotPlayPhase 4→6`；新增 `PreEndTurnPhaseOne=3`、`EndTurnPhaseOneFlush=5` | **0 处** | **安全（当前）**。但这是**联机回合同步状态机**，正是我们 desync 攻关的核心对象。将来一旦引用，**绝不能用数字常量**（枚举值会被编译进调用方 IL，跟着旧号走 ⇒ 两端状态机对不上而没有任何报错） |
| `MegaCrit.Sts2.Core.HoverTips.StaticHoverTip` | 新增 `Melody = 21` | 0 | 安全 |
| `MegaCrit.Sts2.Core.Nodes.Vfx.VfxColor` | 新增 `Necrobinder = 12`（旧值不变） | 2（类型 + `TalkCmd.Play` 形参） | 安全 |
| `MegaCrit.Sts2.Core.Hooks.HpLossHookPhase` | 无变化 | 0 | — |

枚举层面**没有**任何一个「我们会读到、且数值被改」的组合。

---

## 5. 补丁目标体检（`src/Hooks/**` × `sts2_115.dll`）

### 怎么做的

`tools\tmp\apidiff\apidump.exe extract` 把 473 个 `.cs` 里的目标全抽出来：
`[HarmonyPatch(typeof(X), "M")]` / `nameof(X.M)` / `MethodType.Getter|Setter`（→ 按**属性**校验，不再误判成方法）/
`new Type[0]` 与 `new[]{typeof(...)}`（参数个数）/ `AccessTools.Method|Property|Field|DeclaredXxx` / `TypeByName("…")` / `"Ns.Type:Method"` 字符串形式。
每条按「文件里的 `using` + `namespace`」做**短名解析**，再分别对 113 / 115 的清单校验：
类型是否存在 → 成员是否存在 → 参数个数是否对得上 → 找不到时再走**基类链**（区分「真没有」与「只在祖先上有」）。

另外把**已编译的 `CharacterBosses.Impl113.dll`** 里的 TypeRef/MemberRef 也抽出来（`refs` 命令），
得到 856 类型 / 669 成员的真实编译期接口面——这比只看补丁目标宽得多。

### 结果

```
对 0.113：OK 249 / 参数不匹配 5 / 仅在祖先上 4 / 真没有 4 / 类型缺失 3 / 外部程序集 5     （共 270）
对 0.115：OK 248 / 参数不匹配 6 / 仅在祖先上 4 / 真没有 4 / 类型缺失 3 / 外部程序集 5     （共 270）
```

**两版逐行对比，只有一行不同 —— 就是 P0-② 那条：**

```
<= OK                      SlipperyPower.ModifyHpLostAfterOsty  want 5, available=[5]
=> PARAM_COUNT_MISMATCH    SlipperyPower.ModifyHpLostAfterOsty  want 5, available=[6]
```

### 新版里找不到的 22 条（下表 21 行：`AccessTools` 的两个重载并成一行）—— 全部**在 0.113 上就是坏的**，没有一条是 0.115 造成的

| 状态 | 目标 | 位置 | 判定 |
|---|---|---|---|
| 参数不匹配 | `SlipperyPower.ModifyHpLostAfterOsty` 5→6 | `VanillaSlipperyFixPatch.cs:104` | ⚠ **0.115 新坏** |
| 参数不匹配 | `LocManager.SmartFormat` 声明 1 个 / 实际 2 个 | `LocFormatWatchPatch.cs:21` | 历史遗留（日志里一直报） |
| 参数不匹配 | `LocManager.SetLanguageInternal` 3 vs 4 | `LocTableOverridePatch.cs:33` | 历史遗留 |
| 参数不匹配 | `ActModel.GenerateRooms` 3 vs [1,4] | `BossSlotPatches.cs:163` | 历史遗留 |
| 参数不匹配 | `CardSelectCmd.FromHand` 4 vs 5 | `ChoiceRegentPickPatch.cs:41` | 历史遗留 |
| 参数不匹配 | `NRollingBoulderVfx.Create` 2 vs 3 | `RollingBoulderTwin.cs:180` | 历史遗留 |
| 仅在祖先上有 | `HappyFlower.AfterSideTurnStart`（定义在 `AbstractModel`） | `HappyFlowerNoDoublePatch.cs` | Harmony 拒打「未实现的虚方法」 |
| 仅在祖先上有 | `DreadRunModel.AfterRoomEntered`（定义在 `AbstractModel`） | `OurBossRoomClearsDominionPatch.cs:32` | 同上 |
| 仅在祖先上有 | `DiamondDiadem.BeforeSideTurnEnd` | `LegacyRelicHookCompatPatch.cs:40` | 同上 |
| 仅在祖先上有 | `ToastyMittens.BeforeHandDraw` | `LegacyRelicHookCompatPatch.cs:71` | 同上 |
| 真没有 | `MerchantRelicEntry.OnTryPurchase` | `ColosseumAccessToolsCompat.cs:20` | 原版无此方法（斗兽场兼容代码） |
| 真没有 | `FeralPower.ModifyCardPlayResultPileTypeAndPosition` | `FeralNoReturnPatch.cs:88` | 原版无此方法（野生力量改名/移除） |
| 真没有 | `Hook.BeforeTurnEnd` | `SideTurnEndTimingPatch.cs:39` | 原版从来没有；`GameCompat` 探测也早就打印 `BeforeTurnEnd=无` |
| 真没有 | `Logger.Log` | `LogRedactPatch.cs:17` | 原版 `Logger` 没有叫 `Log` 的方法 |
| 类型缺失 | `BossScalingModel.ModifyBlockMultiplicative` | `BossMultiplayerHpPatch.cs:76` | 该类型在 113/115 **都不存在** |
| 类型缺失 | `BeforeCardPlayedListenerTrace.Pre/.Post` | `BeforeCardPlayedListenerTrace.cs:36-37` | **工具误报**：`AccessTools.Method(typeof(自己类), nameof(Pre))` 是在取**补丁方法**，不是打目标 |
| 外部程序集 | `Godot.Node.AddChild` | `BossAttackVfxFacingPatch.cs:385` | 引擎 |
| 外部程序集 | `AccessTools.Method/.DeclaredMethod` | `ColosseumAccessToolsCompat.cs` | Harmony 自身 |
| 外部程序集 | `DanmakuSpireDeathFactsCompat` | `DanmakuSpireDeathFactsCompat.cs:153` | 我们自己（装在 DLL 里，不在 sts2） |
| 外部程序集 | `CharacterBosses.Logger.Log` | `SafeLogPatch.cs:29` | 我们自己 |

### `override` 体检（编译期硬伤，单独扫）

`override` 不产生 MemberRef，所以引用扫描看不见它。用 `overrides` 命令扫 491 个 `.cs`（先**屏蔽注释**，
否则 XML doc 里的示例代码会误报）：

```
对 0.113：OK 177 / 名字不存在 2
对 0.115：OK 175 / 名字不存在 2 / 参数个数变了 2
```

| 状态 | 成员 | 声明类 | 位置 |
|---|---|---|---|
| **参数个数变了** | `ModifyHpLostBeforeOsty`（5→6） | `RealDamageGate` | `src/Hooks/Powers/BossOstyUndyingPower.cs:202` |
| **参数个数变了** | `ModifyHpLostAfterOsty`（5→6） | `RealDamageGate` | `src/Hooks/Powers/BossOstyUndyingPower.cs:207` |
| 名字不存在（与本次无关） | `VisibleInModList` / `SetupConfigUI` | `BossConfigModConfig` | `Config\BossConfigModConfig.cs:36/41` —— 这两个是 **ModConfig 模组**的 API，不在 sts2 里，属正常 |

---

## 6. 实机日志对照（`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`）

### 前提：日志里**没有** 0.115 会话

- `mod_log.txt` 最后写入：**2026-12-11 00:02:30**
- 游戏 0.115 落地：**2026-12-11 09:42:04**（`sts2.dll` 的 mtime）
- 全文 60,775 行，共 **35 段启动**（以 `启动阶段 1/5` 为界）；最后一段是 `[00:00:57] … [00:02:30]`
- 该段第 1 行：`[Loader] 双版本外壳：游戏=0.1.0+a7b9a9c…（探测 beta=True）⇒ 加载实现 CharacterBosses.Impl113.dll`

⇒ 下面所有挂载失败都是**在 0.113 上**发生的。**0.115 的真实表现目前还没有任何实机数据**，
本报告 §3/§5 的预测需要装一次才能证实。

### 最后一段启动（`00:00:57–00:02:30`）

- `补丁类 … 挂载失败（已跳过，不影响其它补丁）`：**0 条**
- 唯一一条 `挂载失败`：
  ```
  [00:01:21] 至纯之水去重：BeforeHandDraw 挂载失败:
      You can only patch implemented methods/constructors.
      Patch the declared method virtual Task AbstractModel::BeforeHandDraw(Player, PlayerChoiceContext, ICombatState) instead.
  ```
- 即最后一段启动时，11 个历史失败类**全部装上了**（说明它们是条件性的，不是永久坏）。

### 前 34 段启动：每段稳定 11 个失败类（日志自己打的计数也是「失败补丁类 11 个」）

```
ColosseumSceneEffectSkip        HappyFlowerNoDoublePatch      BossInterceptRedirectPatch
LocFormatWatchPatch             OurBossRoomClearsDominionPatch WatcherWishLowLevelChoicePatch
WuppyRedirectTracePatch         MintySpireDamagePreviewCompat  WatcherBlockReturnFix
WatcherLessonLearnedSafePatch   ResetPatch
```

**这 11 条全部与 0.115 无关**——两版体检结果逐行相同，且它们从 12/09 起每段启动都在。
逐条归因（结合 `src/ModEntry.cs:24-42` 的机制）：

`ModEntry.Initialize` 把 `harmony.PatchAll()` 换成「**对本程序集里的每一个类型**都 `CreateClassProcessor(type).Patch()`」，
单类失败只记一行并继续 —— 这就是 `Patching exception in method null` 的来源。

| 类 | 归因 | 是不是 0.115 的锅 |
|---|---|---|
| `ColosseumSceneEffectSkip` | 该文件里**没有真正的 `[HarmonyPatch]`**（散落的那个是注释），它是运行期反射安装器 ⇒ 被逐类扫到、无补丁方法可挂 ⇒ `method null`。它的真实逻辑依赖**斗兽场 mvm** 在不在 | 否（假失败） |
| `WuppyRedirectTracePatch` | 同上：反射安装器，`TypeByName("…WuppysLoyaltyPower")` + 找 `ModifyPreBlockDamageTarget`。两者在 113/115 **都存在** ⇒ 真实功能正常 | 否（假失败） |
| `MintySpireDamagePreviewCompat` | 反射进 **MintySpire2** 找 `CalculateIncomingDamage`；文件里 0 个 HarmonyPatch | 否（依赖别的模组） |
| `WatcherBlockReturnFix` | 反射进 **Watcher**；文件里 0 个 HarmonyPatch | 否（依赖别的模组） |
| `WatcherLessonLearnedSafePatch` | 反射进 **Watcher**；文件里 0 个 HarmonyPatch | 否（依赖别的模组） |
| `HappyFlowerNoDoublePatch` | `HappyFlower` **自己不声明** `AfterSideTurnStart`（只在 `AbstractModel` 上）⇒ Harmony 拒打 | 否（0.113 也一样） |
| `OurBossRoomClearsDominionPatch` | `DreadRunModel` 自己**不声明** `AfterRoomEntered`（只在 `AbstractModel` 上） | 否（0.113 也一样） |
| `LocFormatWatchPatch` | `LocManager.SmartFormat` 声明 1 个参数、实际 2 个 ⇒ 目标解析为 null | 否（0.113 也一样） |
| `WatcherWishLowLevelChoicePatch` | 目标**能解析**（日志里把 4 参签名打印出来了），是**挂载到方法上那一步**抛异常 ⇒ 补丁方法体签名与该目标不合（且它针对的是 Watcher 的牌） | 否（依赖别的模组 + 补丁体问题） |
| `BossInterceptRedirectPatch` | 3 个目标（`CoveredPower.ModifyDamageMultiplicative` / `InterceptPower.ModifyDamageMultiplicative` / `CreatureCmd.Damage` 7 参）在 113/115 **逐字都对得上** ⇒ 失败在 Harmony 应用补丁那一步（嵌套类被外层与自身各处理一次 / Prefix 签名不合），需运行期确认 | 否 |
| `ResetPatch` | 目标 `CreatureCmd.Damage` 7 参重载（`PlayerChoiceContext, IEnumerable<Creature>, decimal, ValueProp, Creature, CardModel, CardPlay`）在 113/115 **都逐字存在** ⇒ 同上，失败点在应用补丁那一步 | 否 |

**结论**：日志里的失败项**没有一条**能归因到 0.115。
要区分「0.115 真删了/改了」与「本来就失败」，唯一可靠的判据就是本报告 §5 的双版本对照表 ——
它给出的「0.115 新坏」只有 `SlipperyPower.ModifyHpLostAfterOsty` 一条（而它**恰好不在日志里**，因为日志早于更新）。

> 顺带记录：最后一段启动之前 `[00:00:39]` 那一段仍然有 11 个失败，`[00:00:57]` 这一段变成 0 个 ——
> 说明这些类是否失败取决于**当次加载了哪些模组/走了哪条分支**，不是固定集合。所以「11 个失败」本身不该当基线。

---

## 7. 建议的修复优先级（下一步「改成编译 115」时按这个顺序做）

| 优先级 | 事项 | 落点 |
|---|---|---|
| **P0** | 给两处 `override` 补第 6 个参数 `DamagePreviewTiming timing`，并决定预览语义（最省事：直接转发给 `CapToLeaveOne`，那里判 `timing != None` 就返回原值——但要注意这等于改变了现有 `RealDamageGate` 的拦截面，需与「伤害预览不该被闸门改」的既有约定对齐） | `src/Hooks/Powers/BossOstyUndyingPower.cs:202, 207` |
| **P0** | `MarkPatch` 的 `new[]{…}` 加上 `typeof(DamagePreviewTiming)`；顺手在 `Postfix` 里用 `timing` 跳过预览调用（比现在靠 `amount < 1m` 猜更准） | `src/Hooks/Patches/VanillaSlipperyFixPatch.cs:104-120` |
| **P1** | 复核 `BossDamagePredictor` 复刻的那条预览管道（`CapDamage` / `PreviewVar` / `FinalDamage`）在 0.115 下是否仍等价：原版现在把 `DamagePreviewTiming` 一路传进 `ModifyHpLost*`、`GetDamageResults{,Preview}`，而原版自己的 `BufferPower`/`IntangiblePower`/`TungstenRod` 都改了 —— 我们「照原版再跑一遍钩子」的镜像算法有概率与真值分叉（表现：意图数字不对，但不崩） | `src/Hooks/Core/BossDamagePredictor.cs` |
| **P1** | `SideTurnEndTimingPatch` 现在打的 `Hook.BeforeTurnEnd` 根本不存在（`GameCompat` 也一直打印 `BeforeTurnEnd=无`）。要接回合结束时机，应当改成 `Hook.BeforeSideTurnEnd`，**并带新的 `System.Action` 参数** | `src/Hooks/Patches/SideTurnEndTimingPatch.cs:39` |
| **P2** | 若将来碰 `ActionSynchronizerCombatState`（联机回合状态机）：**不许写数字**，枚举数值已被重排（`EndTurnPhaseOne 3→4`、`NotPlayPhase 4→6`）；且用 `==` 比较枚举而非数值 | — |
| **P2** | 若将来判「群体攻击」：`ValueProp.IsAoe = 64` 是**新位**，旧代码里所有 `props == ValueProp.Xxx` 的等值比较都该改成位测试 | 全仓 `ValueProp` 用法（9 处引用） |
| **P2** | 顺手清理历史失败（与 0.115 无关但一直在耗日志噪声）：`Hook.BeforeTurnEnd`、`Logger.Log`、`BossScalingModel`、`FeralPower.ModifyCardPlayResultPileTypeAndPosition`、`MerchantRelicEntry.OnTryPurchase` 这 5 个目标**根本不存在**，对应的补丁文件应改成特性探测 + 安静跳过；4 个「只在祖先上有」的应当改打 `AbstractModel`/基类或去掉 | 见 §5 表 |
| **P2** | `ModEntry` 的逐类 `CreateClassProcessor(type).Patch()` 会把**非补丁类**（纯反射安装器）也扫进去并记成失败，建议加一层「本类型有没有 HarmonyPatch 特性」过滤，让「失败补丁类」这个数字重新可信 | `src/ModEntry.cs:24-42` |

---

## 8. 工具与复跑

全部在 `tools\tmp\apidiff\`，**不改 `src/`、不装机**。

| 文件 | 作用 |
|---|---|
| `run-diff.ps1` | **一键复跑**：dump → 抽目标 → 抽引用面 → diff → 双版本校验 → override 校验 |
| `ApiDump.csproj` / `Program.cs` | 命令行入口（`dump` / `diff` / `extract` / `check` / `refs` / `overrides`） |
| `MetadataDump.cs` | `PEReader`+`MetadataReader` 导全量类型/方法/属性/字段（**含枚举常量值**） |
| `Diff.cs` | 结构化比对：增删类型、成员增删/签名变化、疑似改名、枚举成员与数值漂移 |
| `Refs.cs` | 从已编译的 mod DLL 反查它对 sts2 的 TypeRef/MemberRef（真实编译期接口面） |
| `Overrides.cs` | 扫源码里的 `override`（先屏蔽注释），按名字+参数个数对新程序集校验 |
| `HookTools.cs` | 抽补丁目标 + 校验（`using` 感知短名解析、基类链、外部程序集索引） |

产出（`tools\tmp\apidiff\out\`）：

| 文件 | 内容 |
|---|---|
| `diff-summary.txt` | 计数 + 头部变化摘要 |
| `members-changes.tsv` | 全部增/删/签名变化/疑似改名（`impact=0` 的行就是**我们用到**的类型，排最前） |
| `enum-changes.tsv` | 枚举成员增删与数值漂移（7 条） |
| `types-added.txt` / `types-removed.txt` | **完整**新增 346 / 删除 216 个全限定名（附录清单） |
| `check-113.tsv` / `check-115.tsv` | 270 个补丁目标的逐条判定 |
| `overrides-113.tsv` / `overrides-115.tsv` | 179 个 `override` 的逐条判定 |
| `refs-impl113.tsv` | 编译期接口面（856 类型 / 669 成员） |
| `v113.tsv` / `v115.tsv` | 两版全量元数据清单（可直接 grep） |
| `targets.tsv` | 抽出来的补丁目标（含文件:行号） |

复跑：

```powershell
powershell -ExecutionPolicy Bypass -File tools\tmp\apidiff\run-diff.ps1
```

（只依赖仓库自带的 `tools\dotnet\dotnet.exe`；首次会自动 `dotnet build`。脚本刻意全 ASCII —— 本机是 PowerShell 5.1，
UTF-8 无 BOM 的 .ps1 会被按 GBK 解码成乱码。）

### 本工具的已知局限

1. **参数个数 ≠ 参数类型**：`check` 目前只比对个数。本次对 6 个「参数不匹配」项做了**逐字类型核对**（`CreatureCmd.Damage` 7 参、
   `CardSelectCmd.FromChooseACardScreen` 4 参、`SlipperyPower.AfterDamageReceived` 6 参等），全部与 0.115 一致；
   但这是人工核的，脚本层面还没有做逐字比对。
2. **`override` 靠源码扫**，不是从符号表推：它能覆盖「用 115 重新编译会报错」这件事，但看不到**跨程序集**的
   隐式实现（例如实现另一个模组接口的成员）。`BossConfigModConfig` 的 2 条「名字不存在」就是这类——那属于 ModConfig 模组的 API。
3. **`AccessTools.Method(typeof(自己的类), nameof(补丁方法))` 会被当成补丁目标**（`BeforeCardPlayedListenerTrace` 那 2 条），属误报。
4. 外部类型索引覆盖了 `mods\` + 创意工坊 `2868840` + 游戏目录共 358 个 DLL，所以「依赖别的模组」与「真的没有」能分开；
   但**工作坊模组版本变了**结论就会变。
5. **查不到「卡牌数值」变化**：本报告只看类型/成员签名与枚举常量。像「`Sow` 从 1 费变成 2 费、`DamageVar` 8→12」这种
   数值是烧在 `CardModel` 子类构造函数 IL 里的常量，签名完全不变，本工具**看不见**。
   这类改动要另走一条路（反编译具体卡类的 `.ctor` / 对照 `docs/plans/cards-*.md` 的数值表，
   或跑 `tools\gen-card-lists.ps1` 重新生成后 `git diff`）。
   ⚠ 本次已经证实这类变化真实存在（有并行改动据此把灾厄骨的「播种」换成了「碎骨」），
   所以**上线前必须单独做一遍全卡牌数值对照**，不能只看本报告。
