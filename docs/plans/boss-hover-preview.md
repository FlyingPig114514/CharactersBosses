# 设置界面「鼠标停在 Boss 名字上」→ 意图状态机 + 特殊效果描述（v0.2.1547）

> 写于 2026-12-22。用户需求逐字见 §1。落地代码：`src/Hooks/Config/BossHoverPreview.cs`、
> `src/Hooks/Core/IntentGraphCompat.Preview.cs`（+ 若干小钩子，见 §3）。

## §1 用户原话

1. 「把设置中玩家把鼠标放到 boss 名字上时显示的改成这个 boss 的意图状态机 + 特殊效果描述
   （保证这两个不会重叠），而不再是能力面板」
2. （第一版出来后）「这不对啊，意图图标都没了，并且这个框很大而且也不是原版的。你不能搞成和游戏内看到的
   那个是一样的吗（当然要保证不装意图状态机也能正常显示）（没准可以借鉴一下实现方法？）」
3. 「有的时候显示不全」（两次）
4. 「这轰击储怎么 2 阶段也在晕」
5. 「轰击储金斧伤害不显示，并且没显示全」
6. 「？这啥啊，根本看不清」（面板被压到 0.24 倍的那一版）

## §2 最终形态

- 悬停 = 一个**自适应大小**的面板：标题（设计名）→ **意图状态机**（自绘）→ 分割线 → **特殊效果描述**。
  三块是同一个 `VBoxContainer` 的兄弟节点 ⇒ **结构上不可能重叠**。
- 外框：借原版说明框 `res://scenes/ui/hover_tip.tscn` 的 `%Bg`（StyleBox / 贴图）+ 它自己的 `Theme`；
  借不到就退回一个深色圆角框。
- 意图状态机**自己画**（**不依赖** `intentgraph2` 模组）：借鉴它 `NIntentGraphCanvas` 的画法 ——
  一格 80px、图标 72px 画在格子里、数字压在左下角、黄色折线 + 三角箭头、回合标签 15 号字。
- 特殊效果描述 = `BossDefinition.SpecialLocForAct(act)` 那条 16 语言文案（`monsters` 表）。
- 只有「既没有图也没有文案」时才退回原来的原版说明框（`BossInfoTable`）。

## §3 实现要点（踩过的坑都在这里）

**数据（`IntentGraphCompat.Preview.cs`，加在 `IntentGraphCompat` 的 partial 里）**

- `BuildPreviewGraphData(boss)` → 我们自己的 `PvGraph`（`PvIcon` / `PvLabel` / `PvArrow`，单位 = 格）。
  口径与战斗里的 `BuildGraph` 完全一致：`Aggregate`（能量账 / 跨回合 buff / 球模拟 / 同类合并 /
  塞状态牌累加 / 给牌 / 无来源伤害）、`BuildLabelLines`、`MaxRowWidth` 换行 / 平衡分行 / 阶段行、
  同一套箭头几何（顺序链 + 循环回边 + 自环）。**改排版 / 箭头要两边一起改。**
- 预览用的 Boss = `BossKeys.MonsterTypeOf(key)` 的**空壳实例**
  （`RuntimeHelpers.GetUninitializedObject`；`Activator.CreateInstance` 会撞
  `ModelDb` 的 `DuplicateModelException`），再补 `SpawnVariantKey` + 两个覆盖：
  `CharBossMonster.PreviewActOverride` / `PreviewAscensionOverride`（分别是幕数、进阶）。
- 预览没有 `Creature` / `Shadow` ⇒ 三处补丁：
  1. `IntentGraphCompat.PreviewNoCreature`：`SafeIntents` 的「没有生物就返回空表」闸门在预览时放行
     （否则整张图**一个图标都没有** —— 第一版就是这个毛病）；
  2. 球位模拟：`BossOrbSim(null!, null)` + `SetPreviewCapacity(角色 BaseOrbSlotCount)`（球系 Boss 的
     激发 / 回合结束被动）；
  3. 金斧：`BossDamagePredictor.PreviewBossPlaysOverride` 按剧本推「她之前打完了几张牌」，
     `ResolveCard` 对 `GOLD_AXE` 调 `MakeGoldAxeCountOwnerOnly`，
     并且 `Aggregate` 在预览里对 `dmg <= 0` 的攻击意图直接走 `GoldAxeDamage`（活算委托在没有目标时是 0）。
- `PreviewTurns`：`Resolve` 说「击晕」而静态表那一回合本来有牌 ⇒ 预览退回静态表
  （轰击储「还没被唤醒」是战斗状态，设计上 x+1 / x+2 是 A/B 循环）。

**渲染（`Config/BossHoverPreview.cs`）**

- ⚠ 本项目自己的 Godot 节点类**拿不到虚函数派发**（老坑：`_Process` 从来没被调过）⇒
  `_Draw` **也不会被调**（实测：子节点标签都在，`_Draw` 画的图标和箭头一个没有）。
  所以全部用**普通场景节点**：`Line2D`（箭头）、`Polygon2D`（箭头尖）、`TextureRect`（图标）、
  `MegaRichTextLabel`（数字 / 回合标签）。
- 贴图：`IntentAnimData.GetAnimationFrame(动画名, 0)` → `ResourceLoader.Load<Texture2D>`；
  我们自己的两种图标走 `SourcelessAttackIcon.For` / `GiveCardsIcon.Tex`。
- 尺寸：⚠ 构造时（宽度还是 0）`RichTextLabel` 的最小高度会被算成 3600+，而 `set_size`
  **只会顶到最小尺寸、不会自己缩回来** ⇒ 面板永久超高、被 ClampInto 压到 0.24 倍（用户「根本看不清」）。
  现在：挂进树之后（`FitToContent`，deferred + 0.15s + 0.4s 各量一次）拿
  `panel.GetCombinedMinimumSize()`（带宽高合理性检查）把 Size **改回**真正的最小尺寸；
  实在塞不下屏幕才整体等比缩小。
- 鼠标：全链 `MouseFilter = Ignore` + 面板出现后把鼠标挪 1px 再挪回来（否则 Godot 只在鼠标移动时
  重算命中 ⇒ 原来的 hover 被吃掉、面板闪一下就没）。

## §3.5 v0.2.1548 / 1549（和局内那张图「同步」+ 难度勾选栏）

**同步**（用户 2026-12-22：「这个好像和局内的那个（意图状态机模组）不一样，那个做了适配，这个好多都没做…
把这 2 者同步，保证这两个地方显示的东西是相同的」）。预览里**没有影子玩家/生物**，所以这些改成从**定义**里取：

| 局内读的 | 预览里怎么补 |
|---|---|
| `Shadow.Relics`（手里剑 / 烘焙手套 / 迷你储君 / 镀金缆线 / 闪亮口红 / 烟囱） | `BossScriptPlanner.FindRelic` 在 `PreviewNoCreature` 时改从 `Def.RelicsForAct` 找（`ModelDb` 取 `ToMutable()` 实例，按类型缓存） |
| `Shadow.PlayerCombatState.AllCards` 的状态牌数（散射炮这类） | `BossIntentBuilder.CountOwnStatusCards` 改从 `Def.DeckForAct` 数 |
| 奥斯提 / 灾厄攻势的数字 | 见下（v0.2.1549） |

**难度勾选栏**：A1 最上面一行 `☐ 强韧敌人（进阶 8） ☐ 致命敌人（进阶 9） ☐ 恐惧`。
勾右边自动勾左边（9 含 8、恐惧全含），取消左边则右边一起取消；
只改 `BossHoverPreview.DisplayAscension` / `DisplayDread`（建图时顶掉「本局进阶 / 本局是否恐惧」），
**不写配置、不影响真实游戏**。文案键 `CFG_PREVIEW_TOUGH/DEADLY/DREAD/HINT`（16 语言表里只补了 zh / eng，
其余回落英文）。

**数字补全（v0.2.1549）**：`灾厄`（`SourcelessAttackIntent`）与 `奥斯提`（`RawAttackIntent`）的攻势在预览里没数字，
根因是预览里 `owner == null` ⇒ 原版 `AttackIntent.GetSingleDamage` 跑 `Hook.ModifyDamage(... owner.CombatState ...)`
**抛异常**，而两条取值写在同一个 try 里 ⇒ 后面的 `GetTotalDamage`（它有现成的数）永远轮不到。
现在**先问 `GetTotalDamage`**、再退回 `GetSingleDamage`。实机日志：
`T1=[Attack 6,Defend] T2=[Attack 13,…] T3=[Attack 21,…] T5=[Attack 10,…] T6=[Attack 6]`。

**临时集中（v0.2.1550）**：`热修复（Hotfix）` / `集中打击（FocusedStrike）`（还有 `Hyperbeam`、`Synchronize`）
打出的是 `TemporaryFocusPower` 的子类 —— 反编译：`BeforeApplied` 给 `FocusPower` +N，
`AfterSideTurnEnd` **把自己移除并把那 N 点集中扣回去** ⇒ 只在**她自己那一回合**生效。
球模拟以前一律 `_focus += FocusGainOf(card)`（永久）⇒ 电球机的「回合结束球被动」越滚越大
（用户 2026-12-22：「你是不是把它的热修复和集中打击给的临时集中算成永久集中了？」）。
现在 `BossOrbSim` 拆成 `_focus`（永久）+ `_tempFocus`（本回合，`BeginTurn` 清零），
所有取值走 `FocusEff = _focus + _tempFocus`；"哪些牌是临时的" 由
`TemporaryFocusPower` 子类实例的 `OriginModel` 现算（日志：`临时集中：登记了 4 张 …`）。
效果：电球机球被动 T3 12→9、T5 24→20、T6 24→12、T7 35→20、T8 45→25、T9 45→15、T10 63→21。

**恐惧版文案（v0.2.1551）**：`SpecialLocForAct` 里靠 `DreadMode.IsActive` 决定拿不拿 `_dread` 那条，
而 `PreviewOverride` 原来只在**建图**那一下设/复位 ⇒ 读文案时已经复位 ⇒ 勾了恐惧、图变了、文案没变。
现在 `SpecialText` 也套一次覆盖窗口（没有 `_dread` 文案的 Boss 由 `SpecialLocForAct` 自动回落普通版）。

## §4 待办 / 已知取舍




- 预览里**没有战斗状态**：她此刻的力量 / 集中 / 遗物临时加成都不算（数值 = 卡面 + 剧本推演）。
- 「金斧」这类按**战斗历史**算的牌，预览按「剧本推的已出牌数」给（和真实战斗里同一回合的数应当一致）。
- 华丽猎 / 姆忍（`SkipDefKeys`）不接管意图状态机 ⇒ 这两只只显示特殊效果文案。
