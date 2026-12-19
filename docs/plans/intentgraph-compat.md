# 兼容「意图状态机」（Intent Graph 2 / `intentgraph2`）：让本模组 Boss 的意图能在它的状态机视图里正常显示

> 状态：**已调研 + 方案已定，代码待落地**（2026-12-18 用户提出）。
> 权威规格 = 本文档 §1 的用户原话。

## 1. 用户原话（规格，唯一权威）

> 兼容一下意图状态机mod，让其能正常显示本模组boss的意图
> 每回合为1个意图，其中的多张卡牌浓缩为一个意图显示，其中除攻势外的意图若一回合有多个则只显示一个
> （如果是策略中的添加状态牌，要累加每一项塞的数量）（策略包含塞状态牌和施加负面效果，这两个要区分开）。
> 攻势则分开显示，每张攻击牌显示一个，对于多段无来源伤害（如群蛇形态、黑洞）合并显示
> （单段无来源伤害，比如炸弹，还是单个显示）。充能球同种球激发和被动分别合并显示（激发与被动独立），
> 不同种球独立显示
> 新增一种意图，属于策略的一种，图标与策略-添加状态牌 一致，不过描述改为“这个敌人将会给你x张牌”（即不限于状态）
> （目前华丽猎的华丽收场要用这个，因为会给玩家塞小刀，还有愤怒战的愤怒。碎屑储塞的碎屑确实是状态，还是用原来的）
> 华丽猎和姆忍不需要兼容意图状态机

**逐条拆出来的规则**

| # | 规则 |
| --- | --- |
| R1 | **每回合 = 图上的 1 个节点**（一个「意图」），那一回合的多张卡牌都浓缩进这个节点。 |
| R2 | **除「攻势」之外**的意图：一回合里出现多个同类 → **只显示一个**。 |
| R3 | 「策略-添加状态牌」（`IntentType.StatusCard`）要**把数量累加**（多张牌各塞 N 张 → 显示合计张数）。 |
| R4 | 「策略」里 **塞状态牌** 与 **施加负面效果**（`IntentType.Debuff`）**要分开成两个图标**。 |
| R5 | **攻势（`Attack`）分开显示**：每张攻击牌一个图标。 |
| R6 | **多段**无来源伤害（群蛇形态、黑洞…）**合并成一个**图标；**单段**无来源伤害（炸弹…）**仍单独一个**。 |
| R7 | **充能球**：同种球的**激发**与**被动**各自合并（两者独立），**不同种的球各自独立**。 |
| R8 | **新增一种意图**（属于策略）：图标与「策略-添加状态牌」**相同**，描述改成 **「这个敌人将会给你 x 张牌」**（不限于状态牌）。 |
| R9 | R8 用到的地方：**华丽猎的华丽收场**（给玩家塞小刀）、**愤怒战的愤怒**（给玩家塞「愤怒」）。 |
| R10 | **碎屑储**的「碎屑」确实是状态牌 ⇒ 继续用原来的「添加状态牌」。 |
| R11 | **华丽猎（`SILENT_GRAND_FINALE`）与姆忍（`NINJA_MU`）不做兼容**（这两只保持 Intent Graph 现在是什么样就什么样）。 |

## 2. 调研结论（2026-12-18，反编译 `intentgraph2core.dll` v1.8.1）

Intent Graph 的图**不是**读我们的意图面板，而是读怪物的**招式状态机**：

```
IntentGraphGenerator.GenerateGraph(MonsterModel monster, IntentDefinition? overwrite, IReadOnlyDictionary<string,string>? overwriteStrings, bool inBestiary)
  → monster.MoveStateMachine（必须非 null，否则直接返回 null）
  → MonsterStateNodeConverter.ToMonsterStateNodes(monster, stateMachine, …)
       · 若 intentDefinition?.StateMachine != null → 用定义里写死的状态机
       · 否则遍历 MonsterMoveStateMachine 的每个 MoveState，把它的 Move.Intents 解析成图标
  → IntentGraphLayouter.StateNodesToGraph(stateNodes, intentDefinition) → Graph（坐标/箭头/标签都算好）
  → 若有 intentDefinition.GraphPatch 再合并一层
  → 整张图「一个图标/标签都没有」时返回 null
```

**为什么本模组现在显示不出来**：`CharBossMonster.GenerateMoveStateMachine()`（`src/Hooks/Monsters/CharBossMonster.cs`）只有两个状态 ——
`BossThinkState`（think）和一个空的 `PlayState`（seed）。Intent Graph 于是只画出 think ↔ play 两个空壳节点，
我们的意图（`NextMove.Intents` / 自己的手牌栏意图）**完全不在里面**。

**Intent Graph 给我们留的扩展点**（都在 `IntentGraph2` 里）：

1. **Harmony 后置**（最省事、最可控）：
   - `IntentGraph2.Utils.GraphGenerator.IntentGraphGenerator.GenerateGraph(...)` → `ref Graph? __result`，
     对我们的 Boss 直接返回自己搭的 `Graph`；
   - `GenerateAndCacheGraphForCreature(Creature)` 是战斗内入口（带 `ConditionalWeakTable` 缓存），也要一起挂（或直接挂它）。
2. **定义注入**：`IntentGraphMod.IntentDefinitions`（`Dictionary<string, IntentDefinitionList>`，键 = **怪物类型全名**）
   + `IntentDefinitionList.FindFirstMatchIntentDefinition(VariableContext)`（按 `Condition` 表达式挑一条）。
   ⚠ 我们**同一角色一个怪物类**（`IroncladBoss` 装着 6 套设计）⇒ 靠类型名分不出「愤怒战 / 易伤战…」，要用 `Condition` 表达式，脆。
3. **资源约定**（运行时加载，无需改它代码）：
   - 定义：`res://<modId>/intentgraph.json`（我们 = `res://CharacterBosses/intentgraph.json`）；
   - 文案：`res://<modId>/localization/<lang>/intentgraph.json` → 读进 `IntentGraphMod.IntentGraphStrings`，
     `IntentGraphLocalizer.Get(key)` 先查它再查内置表 ⇒ **R8 那条自定义描述走这里**。
4. **模型（public，可直接反射构造）**：
   - `Graph { float Width, Height; List<Icon> Icons; List<IconGroup> IconGroups; List<Label> Labels; List<Arrow> Arrows; List<Move> Moves; string? Warning; IntentDefinition? IntentDefinition; bool Expand }`
   - `Move(record) (string Id, string[]? Ids, float X, float Y, Icon[]? Icons, int?[]? PossiblePreviousMoveNodeIndices, string? RelativeTo, IExpression? CurrentMoveCondition)`
   - `Icon(record) (float X, float Y, IntentType IntentType, int? Value, int Times, string ValueText, string TimesText, string VolatileValueText, string? RelativeTo, string ImageResourcePath, MoveDetailIconType MoveDetailType)`
   - `Arrow(record) (float[] Path, string? RelativeTo)`、`Label(record) (float X, float Y, string Text, string Align, int FontSize, string? RelativeTo)`
   - `IconGroup(record) (float X, float Y, float Width, float Height, string? RelativeTo)`
   - 覆盖类：`IntentOverride(ValueText, TimesText, VolatileValueText, MoveDetailOverride[] Details)`、`MoveReplacement(IntentOverride[] IntentOverrides, ArrowOverride, string CurrentMoveCondition)`、`IntentDefinition.MoveReplacements`
5. **游戏侧的 `IntentType` 枚举**（`.refs\sts2_115.dll`）：
   `Attack, Buff, Debuff, DebuffStrong, Defend, Escape, Heal, Hidden, Summon, Sleep, Stun, StatusCard, CardDebuff, DeathBlow, Unknown`
   ⇒ R4 的「塞状态牌 / 施加负面」= `StatusCard` / `Debuff`；R8 的新意图**图标借 `StatusCard`**，只是文案换掉。

## 3. 实现方案

### 3.1 挂点（新文件 `src/Hooks/Core/IntentGraphCompat.cs`，反射 + 不硬依赖）

- `TryInstall()`：在已加载程序集里找 `IntentGraph2.Utils.GraphGenerator.IntentGraphGenerator`；
  找不到（没装该 mod）→ 打一行日志后安静退出（同 `MintySpireDamagePreviewCompat` / `SpireAdvisorVocabAliasPatch` 的套路）。
- 挂两个 Harmony **Postfix**：
  - `GenerateGraph(MonsterModel, IntentDefinition, IReadOnlyDictionary, bool)`；
  - `GenerateAndCacheGraphForCreature(Creature)`（缓存层，直接替换结果避免它缓存我们的 null）。
- 在 `Core/BuildInfo.LogOnce()`（"启动阶段 3/5 兼容层探测" 那一段）里调 `IntentGraphCompat.TryInstall()`。

### 3.2 建图（`BuildGraph(CharBossMonster)`）

- 判身份：`boss is CharBossMonster`；`Def.Key` 属于 **跳过名单** `{ SILENT_GRAND_FINALE, NINJA_MU }`（R11）→ 直接 `return`（不接管，交给它自己画）。
- 拿剧本：`boss.Def.ScriptForAct(boss.ActIndex)`（无剧本的 Boss 走 `BossPlanner` ⇒ 先按「只有一回合、图标取 `NextMove.Intents`」兜底）。
- **节点**：`Turns` 里每个回合一个 `Move`（`Id = "T{n}"` / 循环段用 `x`、`x+1`…，`Ids` 带上剧本 `Note`）；
  坐标简单网格（每行 5 个，宽 120 × 高 140）。
- **箭头**：`T1→T2→…→Tn`，再把 `T_{LoopFrom+LoopLength-1} → T_{LoopFrom}` 连回去（`Arrow.Path` 折线）。
- **标签**：节点上方/下方写回合号（`Label`）。
- **图标**：`AggregateIcons(boss, turn)`（见 §3.3）。
- `Graph.Width/Height` 按网格算；`Graph.IntentDefinition` 留 null。

### 3.3 聚合规则（一次过 `turn.Cards`，产出 `List<IconSpec>`）

对回合里**每张牌**跑一遍现有意图计算（`BossIntentBuilder.IntentsFor(card, target, 0, 0)`，拿它吐的 `AbstractIntent` 列表），
再按用户的规则归并：

| 来源 | 归并方式 |
| --- | --- |
| `Attack`（攻势） | **每张攻击牌一个图标**（R5）；多段的 `Times = hits`。`AttackIntent`/我们的 `RawAttackIntent`/`LiveSingleAttackIntent`/`LiveMultiAttackIntent` 都要读 `hits`。 |
| 无来源伤害 | **多段**的（群蛇形态、黑洞…）**按种类合并成一个**图标（`Times` 累加）；**单段**的（炸弹…）**各自一个**（R6）。数据源：`Core/BossSourcelessDamage`。 |
| `StatusCard`（塞状态牌） | **累加** `Value`（多张牌各塞 N → 合计），整个回合**一个**图标（R2+R3）。 |
| `Debuff`（施加负面） | 与上面**分开**、整个回合**一个**图标（R2+R4）。 |
| `Buff` / `Defend` / `Summon` / `Heal` / `Stun` / `Escape` / `DeathBlow`… | 同类只留**一个**（R2）。 |
| 充能球 | 按**球的种类**分别出图标：**激发**（`Evoke`）与**被动**（`Passive`）各自合并成一个，不同种独立（R7）。数据源：`BossOrbSim` / 计划里 `EvokeDamage`。 |
| R8 的「给牌」 | 见 §3.4。 |

### 3.4 R8「给牌」意图（新）

- **触发**：某张牌**给玩家塞牌、且塞的不是状态牌** —— 典型「华丽猎·华丽收场（小刀）」与「愤怒战·愤怒（愤怒）」。
  判据用我们已有的「生成牌 → 玩家侧」信息（`ScriptedCardGenerationPatch` / `BossSourcelessDamage` 那一套已经知道谁在塞什么牌）；
  塞的都是**状态牌**（碎屑储·碎屑）时仍走 `StatusCard`（R10）。
- **图标**：`IntentType.StatusCard`（与「策略-添加状态牌」**同一个图标**）。
- **文案**：`res://CharacterBosses/localization/<lang>/intentgraph.json` 里放新键（例如 `intent.CardGift.title = 给牌`、
  `intent.CardGift.description = 这个敌人将会给你 {0} 张牌`），由 `IntentGraphMod.IntentGraphStrings` 读进来；
  图上的图标用 `Icon.ValueText`/`TimesText` 带出「x 张」。
  ⚠ 具体键名要以它 `NIntentGraph` 取文案的写法为准（下一轮实测：先看 `IntentGraphLocalizer` 里 `Get(key)` 的调用键）。

## 4. 落地步骤（分两片，每片都能独立验证）

1. **片 1（骨架 + 图标聚合）**：`IntentGraphCompat.cs`（挂点 + 建图 + §3.3 的聚合），先不做 R8 的文案；
   实机：装 Intent Graph + 本模组，`fight IRONCLAD_ANGER_BOSS_ENCOUNTER`，看图上是不是每回合一个节点、图标对。
2. **片 2（R8 + 文案）**：`content/CharacterBosses/localization/*/intentgraph.json`（16 语言）+ 华丽收场/愤怒的判据；
   实机确认愤怒战那回合的图标文案是「这个敌人将会给你 x 张牌」。
3. 顺手：`docs\wiki` 不必改（Intent Graph 这套是运行时视图）；`workshop\changenote.txt` 记一条「已兼容意图状态机」。

## 5. 风险

- **Intent Graph 版本变动**：`IntentGraph2.Models` / `IntentGraphGenerator` 是它的内部实现（public 但非契约）⇒
  全部走**反射 + 缺字段就跳过**，找不到类型/字段时只打一行日志，绝不让战斗崩。
- **`ConditionalWeakTable` 缓存**：`GenerateAndCacheGraphForCreature` 会缓存图 ⇒ 两个入口都要挂，否则第一次拿到的是老的。
- **坐标/尺寸**：我们自己给的 `Graph.Width/Height` 与节点坐标要和它的 `NIntentGraphCanvas` 对得上（它按 `Graph.Width/Height` 缩放画布）。
- **同一怪物类多套设计**（`IroncladBoss` 等）⇒ 必须按 `Def` + `ActIndex`（+`SpawnVariantKey`）判，不能按类型名。
