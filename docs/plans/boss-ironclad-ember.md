# 三层 · 3 号 铁甲战士 Boss「**添柴战**」（粉丝投稿）

> 状态：**设计已记录，代码未开工**。用户 2026-11-29 转述粉丝投稿，并说「我看着有点儿超模，做好削弱乃至重做的准备」。
> 本文件是唯一权威记录：§1 用户原话（逐字）、§2 卡牌/遗物映射（已核对）、§3 机制实证、§4 实现方案、
> §5 平衡分析与建议削弱项、§6 **待用户确认的 3 个问题**（这 3 条不定，代码无法动工）。

---

## 1. 用户原话（逐字）

```
三层3号战士boss添柴战：
特殊效果：灰烬之灵：你消耗堆中的牌也会增加铁甲战士的灰烬打击的伤害，但每一张只会增加1点。
恐惧提升：更改特殊效果：灰烬之灵：你消耗堆中的牌也会增加铁甲战士的灰烬打击的伤害。
PS：即与灰烬打击原本相同，每张+3。
卡组：疯狂科学（所有能力牌的耗能减少1的那张）、岩石铠甲*2、腐化+、无惧疼痛+、添柴+、双重打击、全身撞击、打击*3、防御*2、袖里乾坤。
遗物：燃烧之血、涅奥的祝福、吊灯、准备背包、禁忌魔典、烛台、钻石头冠、摆动球
进阶8：升级所有岩石铠甲。进阶9：获得卡戎之灰。
意图：
1.疯狂科学+（所有能力牌的耗能减少1）、岩石铠甲（0费）、岩石铠甲（0费）、防御、防御（没费）
2.添柴+（消耗2张打击。壁垒+和岿然不动+是添柴印出来的，所以不在卡组里也不会被这张添柴+给消耗）、壁垒+、岿然不动+、打击*2（被消耗）
3.打击、双重打击、全身撞击、袖里乾坤（3小刀，和刀刃之舞之类的刀牌一样处理）
4.灰烬打击（要受到他消耗堆中牌数量的伤害加成，同时额外附加特殊效果给予的伤害加成）、腐化+、无惧疼痛+
5.洗牌。防御*2、袖里乾坤
6.灰烬打击、添柴（消耗打击和全身撞击，印出2张欺凌）、欺凌*2、打击（被消耗）、全身撞击（被消耗）
7.双重打击。洗牌。欺凌*2
8.灰烬打击、双重打击。洗牌。欺凌
9.双重打击。洗牌。灰烬打击、欺凌*2。
之后7~9回合循环

7~9回合的循环有点儿乱，经常有回合内洗牌。不过不用特别在意，毕竟这个也没什么影响，对玩家来讲boss什么时候洗牌和他们没啥关系。
这是粉丝投稿的。我看着有点儿超模，做好削弱乃至重做的准备。
```

## 2. 卡牌 / 遗物 → Entry 映射（已用 `docs/plans/game-object-lookup.tsv` 核对）

| 用户写法 | Entry | 备注 |
|---|---|---|
| 疯狂科学 | `MAD_SCIENCE` | 事件（无色）牌「所有能力牌耗能 −1」 |
| 岩石铠甲 | `STONE_ARMOR` | 铁甲战士 · 0 费技能 |
| 腐化+ | `CORRUPTION`（升级） | |
| 无惧疼痛+ | `FEEL_NO_PAIN`（升级） | |
| 添柴+ | `STOKE`（升级） | 消耗 2 张牌，生成壁垒/岿然不动/欺凌 |
| 双重打击 | `TWIN_STRIKE` | |
| 全身撞击 | `BODY_SLAM` | |
| 打击 | `STRIKE_IRONCLAD` | |
| 防御 | `DEFEND_IRONCLAD` | |
| 袖里乾坤 | `UP_MY_SLEEVE` | **静默猎手**的牌（生成小刀），本模组已有小刀处理管线 |
| 灰烬打击 | `ASHEN_STRIKE` | 见 §3 |
| 壁垒 | `BARRICADE` | 只在添柴生成 |
| 岿然不动 | `IMPERVIOUS` | 只在添柴生成 |
| 欺凌 | `BULLY` | 只在添柴生成 |

遗物（**全部已核对到 Entry**）：

| 用户写法 | Entry / 类型 | 本模组现状 |
|---|---|---|
| 燃烧之血 | `BURNING_BLOOD` | 已有 |
| 涅奥的祝福 | `Relics.NeowBlessing`（本模组自有遗物） | 已有（`CarriesNeowBlessing`，血量与抽牌惩罚都按它算） |
| 吊灯 | `CHANDELIER` | 已有（`BossHookBridge.SideTurn` 第 3 回合额外能量） |
| 准备背包 | `BAG_OF_PREPARATION` | 已有 |
| 禁忌魔典 | `FORBIDDEN_GRIMOIRE`（亡灵契约师的遗物） | 走遗物池兼容（`ModRelicPoolPatch`） |
| 烛台 | `CANDELABRA` | 已有 |
| 钻石头冠 | `DIAMOND_DIADEM` | 已有（战斗开始 20 格挡 + 2 层残影，`GrantDiamondDiademAtCombatStart`） |
| 摆动球 | `PENDULUM` | 已有 |
| （进阶 9）卡戎之灰 | `CHARONS_ASHES` | 已有（「消耗牌 → N 伤」管线在 `BossRelicHookBridge`） |

## 3. 机制实证（反编译 `.refs\sts2_113.dll`）

```
AshenStrike（灰烬打击）
  new CalculationBaseVar(6m)
  new ExtraDamageVar(3m)?            // 第三个 DynamicVar，配合下面这条
  new CalculatedDamageVar(ValueProp.Move).WithMultiplier(
        (card, _) => (decimal)PileType.Exhaust.GetPile(card.Owner).Cards.Count)
```
⇒ 伤害 = **6 + 3 × 牌主消耗堆张数**（牌主 = 打出这张牌的人 = 她的影子玩家）。
用户口径「你消耗堆中的牌**也会**增加伤害」⇒ 要在**她的**消耗堆之外，再把**每位真人玩家**的消耗堆算进来：

- 普通模式「灰烬之灵」：每位真人玩家的消耗堆**每张 +1**；
- 恐惧模式「灰烬之灵」：每张 **+3**（= 与灰烬打击原本一致）。

## 4. 实现方案（对应仓库结构）

| 内容 | 落点 |
|---|---|
| Boss 变体定义 | `Core/BossDefs.cs` 的铁甲战士 `VariantsByAct[]`（现为 `[STRIKE, JUGGLER, BOULDER, null]`，索引 = 幕−1） |
| 卡组 / 遗物 / 剧本 | 新增 `Core/EmberIroncladScript.cs`（照 `BoulderIroncladScript.cs` / `JugglerIroncladScript.cs` 写 `Deck()` / `Relics()` / `Build()`） |
| 特殊效果 Power | 新增 `Powers/EmberSpiritPower.cs`（`PowerStackType.Counter`，`DisplayAmount` = 每张加成 1 或 3） |
| 灰烬打击增伤 | Power 里拦「她打出 ASHEN_STRIKE 时把各玩家消耗堆折算成伤害」；意图预览同步（`BossDamagePredictor`） |
| 文本 | 16 语言 `monsters.json`（`IRONCLAD_BOSS.ember(.name/.title)` + `.ember` / `.ember_dread` 特殊效果说明）+ `encounters.json`（`.title` / `.loss`）+ `powers.json`（`EMBER_SPIRIT_POWER.*`） |
| 遭遇类 | `Encounters/CharBossEncounters.cs` 加 `IRONCLAD_EMBER_BOSS_ENCOUNTER`（含 `_NORMAL_` 普通槽位版） |
| 进阶 | 8 = 升级**所有**岩石铠甲（2 张）；9 = 获得遗物**卡戎之灰**（`CharonsAshes`，本模组 `BossRelicHookBridge` 已有「消耗牌 → N 伤」管线） |
| 剧本 9 回合 | 见 §1 意图表；`7~9` 循环。第 2 回合「添柴+ 消耗 2 张打击」、第 6 回合「添柴 消耗打击+全身撞击 印 2 张欺凌」需要在剧本里显式写「消耗哪两张、印哪两张」 |

## 5. 平衡分析与建议削弱项（我的判断，等你拍板）

先说结论：**按原稿确实偏强**，主要不是数值而是「**滚雪球结构**」：

1. **灰烬打击的成长太快**：她每回合都在消耗牌（添柴、腐化+ 让技能牌全消耗、袖里乾坤的刀也算消耗），
   消耗堆张数与回合数近似线性 ⇒ 灰烬打击伤害 ≈ 6 + 3×(她的堆 + 你的堆)。第 4、6、8、9 回合各打一次，
   到第 8~9 回合很容易是「几十点 × 单体」，且**你的消耗堆也在喂它**（普通模式 +1/张，恐惧 +3/张）。
   → 建议削弱：普通模式「你的消耗堆每张 +1」保留（这是投稿特色），但**给她的消耗堆加成设上限**
     （例如只数前 10 张）；或把灰烬打击出场回合从 4/6/8/9 减到 4/8 两次。
2. **0 费岩石铠甲 ×2 + 疯狂科学+（能力牌 −1 费）**：她第 1 回合一上来就是 10 点格挡 + 减费光环，
   第 4 回合腐化+ 之后技能牌全 0 费还能无限叠格挡（无惧疼痛+ 每次消耗 +格挡）⇒ 玩家很难在 12 回合内打完。
   → 建议削弱：**岩石铠甲只留 1 张**，或把「进阶 8 升级所有岩石铠甲」改成「升级 1 张」。
3. **添柴+ 第 2 回合就印「壁垒+ / 岿然不动+」**：0 费印牌 + 壁垒 = 格挡不清，配合腐化+ 的消耗引擎，
   实际是「无限格挡」的开局。→ 建议削弱：把壁垒+ 推到第 6 回合（与欺凌同批），第 2 回合只印岿然不动+。
4. **袖里乾坤在小刀身上重复计消耗**：小刀打出后进消耗（若如此）⇒ 又一次喂灰烬打击。
   → 建议削弱：`UP_MY_SLEEVE` 生成的小刀**不进消耗堆**（或她那几张不算进灰烬打击的计数）。
5. 进阶 9 的**卡戎之灰**（每次消耗 → 全场 N 伤）与 3、6 回合的大量消耗叠加，可能让玩家在两三个回合内被烧死。
   → 建议：进阶 9 保留（它是投稿设计），但配合上面 1~4 的削弱一起上。

以上 5 条我都**没有**擅自写进代码 —— 先按原稿实现、再用真实对局数据（`BossRunStats` 已有胜负/回合统计）
决定砍哪一刀，还是**一开始就带着削弱上**，请你定（§6 问题 2）。

## 6. 已确认（2026-11-29 用户答复）

1. **槽位**：用户原话「就是 3 层 3 号 boss，就像抉择储是 3 层 3 号储君一样」。
   ⇒ 结构已核实清楚：**不是替换巨石战**，而是和「抉择储 `REGENT_CHOICE`」同一个位置 ——
   `BossDefinition.ExtraVariants[2]`（`Dictionary<int, List<BossVariant>>`，键 = 幕索引，2 = 第三幕）里的**又一个变体**。
   判定顺序：`VariantsByAct[]`（每幕一个，优先）之后按 `ExtraVariants` 的列表顺序，
   每个变体自带 `Enabled` 开关（`BossLineups.Latched("KEY", ComputeXxx)`）⇒ 一局只会启用其中一个。
2. **平衡**：用户原话「先按这个实现，后面我再给修改方案」⇒ **严格照原稿实现**，§5 的削弱项一条都不上，
   等用户的修改方案。
3. **跨角色的两张牌**：按 §2 的映射实现（`MAD_SCIENCE` / `UP_MY_SLEEVE`），用户的意图表也印证了（袖里乾坤 = 3 张小刀）。

## 7. 施工清单（照原稿，一步步来）

1. `Core/BossLineups.cs`：加 `EmberActive() => Latched("IRONCLAD_EMBER", ComputeEmber)` + `ComputeEmber()`
   （完全照 `StrikeActive` / `ComputeStrike` 的写法，保证联机两端结论一致）。
2. `Core/EmberIroncladScript.cs`（新增）：`Deck()` 15 张（疯狂科学 / 岩石铠甲×2 / 腐化+ / 无惧疼痛+ / 添柴+ /
   双重打击 / 全身撞击 / 打击×3 / 防御×2 / 袖里乾坤）、`Relics()` 8 个、`Build()` 9 回合剧本（7~9 循环）。
3. `Powers/EmberSpiritPower.cs`（新增）：灰烬之灵。
   · 展示：`PowerStackType.Counter`，`DisplayAmount` = 每张加成（普通 1 / 恐惧 3）；
   · 效果：她打出 `ASHEN_STRIKE` 时，把**每位真人玩家**的消耗堆张数折算进伤害（普通 ×1 / 恐惧 ×3），
     她在场时意图预览同步（`BossDamagePredictor`）。
4. `Core/BossDefs.cs`：铁甲战士定义里加 `ExtraVariants[2] = new List<BossVariant> { … }`，
   带 `Key = "IRONCLAD_EMBER"`、`Deck/Relics/Script`、`SpecialLoc = "IRONCLAD_BOSS.ember"`、
   `SpecialLocDread = "IRONCLAD_BOSS.ember_dread"`、`SpecialPower = typeof(Powers.EmberSpiritPower)`、
   进阶 8 = 升级全部岩石铠甲（2 条 `(8, typeof(StoneArmor))`）、进阶 9 = `(9, typeof(CharonsAshes))` 遗物。
5. `Encounters/CharBossEncounters.cs`：`IroncladEmberBossEncounter` + `IroncladEmberBossNormalEncounter`。
6. 文本 16 语言：`monsters.json`（`IRONCLAD_BOSS.ember` / `ember_dread`）、
   `encounters.json`（`.title` / `.loss`）、`powers.json`（`EMBER_SPIRIT_POWER.title` / `.description`）。
7. 三份构建 + `install-mod.bat`，然后交给用户实机验。
