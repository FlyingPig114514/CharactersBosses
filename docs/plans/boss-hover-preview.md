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

## §3.6 v0.2.1552 / 1553（文案集体修订 + 杂耍战「燃烧契约」把复制品真发出去）

**文案（v0.2.1552）**：用户 2026-12-22 逐条给的新口径，落点：

- `content\localization\{deu,eng,esp,fra,ind,ita,jpn,kor,pol,ptb,rus,spa,tha,tur,zht,zhs}\monsters.json`
  19 条特殊效果键 +**新增** `SILENT_BOSS.special_act2_dread`（涂毒猎恐惧版：毒雾已升级、蜃景换成触媒+），16 语言全改
  （英文另外修掉 `s→u` 写坏的旧键 `NECROBINDER_BOSS.ueecial*` / `NOT_YET_POWER.deucrietion*`）。
- 改法：`tools\gen-configloc.ps1` 只生成配置界面文案；特殊效果文案例行进 `.tmp\loc-patch-final.ps1`
  （里面有 `Esc()`，否则 `"` 会把 JSON 写坏 —— 上一轮 13 个语言文件就是这么坏掉的，`git checkout` 后重来）。
- 按用户要求「适当增加引号和使用黄色字体」：数值/关键词套 `[gold]…[/gold]`，不再加解释性长句。
- 另一条：恐惧版「引雷针」**移除每回合最多一次**的限制（`BossLightningRodPower` 的 `_dreadFired` 计数停用）；
  意图图里「仆从俯冲」在恐惧下按 16 算（`ResolveCard` 在 `UpgradeInternal` 之后覆盖 `Damage`）。

**杂耍战（v0.2.1553）**：用户 2026-12-22「看着没成功让他获得复制品」。四段链路，前三段之前就通，卡在 ④：

| 段 | 实现 | 实测日志 |
|---|---|---|
| ① 战斗开始给被锁定玩家 `JugglingPower`（1 层 / 恐惧 2 层） | `JugglingCopies.GiveJugglingAsync` ← `BossBurningPactPower.AfterApplied` | `战斗开始：给被锁定的玩家 铁甲战士 挂上 1 层「杂耍」（恐惧=False）` |
| ② 玩家那边**真复制**的那一刻 | **原版 `JugglingPower.AfterCardPlayed` 的 `[HarmonyPrefix]`**（`JugglingCopyOwnerPatch`） | `原版杂耍 AfterCardPlayed 前缀：卡=THUNDERCLAP 会复制=True 层数=1 是玩家=True` |
| ③ 给她 1 张一模一样、虚无+消耗、本回合免费 | `source.CreateCloneForPlayer(boss.Shadow)` | `玩家杂耍复制了 THUNDERCLAP ⇒ 也给铁甲战士 1 张…` / `她手牌现在 4 张 = [JUGGLING,FEEL_NO_PAIN,STAMPEDE,THUNDERCLAP]` |
| ④ 立刻进她本回合的 `Plan`（排在剧本牌之后、惊逃之前） | `AppendToPlanNow` | `已把 THUNDERCLAP 追加进本回合计划（当前计划 4 张）` → 她回合里 `PLAY THUNDERCLAP (cost 0)`，随后 `惊逃：手里没有可打出的攻击牌 ⇒ 本回合无事发生` |

踩过的两个坑（别再走一遍）：

1. **`Hook.AfterCardPlayed` 挂不响**：`[HarmonyPatch(typeof(Hook), "AfterCardPlayed")]` 的后置补丁在
   115 上**一次都没被调用**（打 3 张攻击牌，日志里一行 `Hook.AfterCardPlayed 触发` 都没有 —— 现在这条只留作探针）。
   改成打**原版 `JugglingPower.AfterCardPlayed(PlayerChoiceContext, CardPlay)` 的前缀**：
   前缀里它内部数据 `Data.cardToClone` 还没被清空，反射读 `_internalData.cardToClone` == `cardPlay.Card`
   就能**精确**判定「这一次它真的要复制」，不用自己数「本回合第 3 张攻击牌」。
2. **`AddGeneratedCardToCombat` 看的是 `card.Owner`，不是第二个参数**：
   反编译 `AddGeneratedCardsToCombat` = `await Add(card, newPileType.GetPile(card.Owner), position)`。
   而 `source.CreateClone()` **沿用原主人（真人玩家）** ⇒ 复制品跑进**玩家的手牌**，
   日志里一直停在 `追加计划：这张克隆**不在她手牌里**（手牌 N 张）⇒ 没加`。
   用 `CreateCloneForPlayer(shadow)`（反编译 = `CreateClone()` + `_owner = player`）才对。

调试这些时有个**假线索**别被绕进去：日志里的 `P#6a21c2` 不是「另一只生物」，
而是 `Core.Redact.cs` 把玩家名字**匿名化**成 `P#<3 字节哈希>` 了（所以 `也给铁甲战士 1 张` 在日志里长这样）。

## §4 待办 / 已知取舍




- 预览里**没有战斗状态**：她此刻的力量 / 集中 / 遗物临时加成都不算（数值 = 卡面 + 剧本推演）。
- 「金斧」这类按**战斗历史**算的牌，预览按「剧本推的已出牌数」给（和真实战斗里同一回合的数应当一致）。
- 华丽猎 / 姆忍（`SkipDefKeys`）不接管意图状态机 ⇒ 这两只只显示特殊效果文案。
