# ⚠ 先读：`docs\plans\HANDOVER-intent-1410-regressions.md`（**v0.2.1410 已回滚；现在是 v0.2.1491**）

---

# ✅ 本版（v0.2.1491，2026-12-20 已装机 / 已推 GitHub `584cc0b` / 已上传工坊 3830639796 / 百科页已重生成）

用户这一轮的口头需求 → 落点（全部实机验过）：

1. **新意图「这个敌人将会给你 X 张牌」**（`docs/plans/intentgraph-compat.md` 的 R8）：
   `Core/GiveCardsIntent.cs`（`GiveCardsIntent : StatusIntent`，只换图标 + 描述；图标 = 原版塞状态牌那张卡**去紫焰、卡面变白**，
   `tools\art\import_proj\CharacterBosses\images\intents\give_cards.png`，由 `.tmp\make-give-cards.ps1` 从原版 `intent_status_card.png` 重画成圆角白卡）
   + `Core/GiveCardsMath.cs`（谁会用到它）+ `BossIntentBuilder`（在塞状态牌那段后面发意图；`IntentFamily` 里 **必须排在 `StatusIntent` 之前**）
   + 16 语言 `GIVE_CARDS.description` + 战斗预载 + `IntentGraphCompat` 的图里白卡（走 `DrawNormalIconPrefix` 整格 72px 自己画，
   ⚠ `ImageResourcePath` 是**叠图**换不掉底图）。
   用到它的三处：华丽猎·华丽收场 3 张小刀 / 愤怒战·愤怒（群情激奋）1 张 / 嘉豪忍印出来的牌（佛和神呐的食物、双持 2 张、拿盐的变化牌）。
2. **嘉豪忍 I SEE YOU 只发过艾伦·沃克**（用户：「艾伦沃克能正常塞，其它都不塞」）：
   食物牌（`EnsureGodFoodAsync` 走「沿用手里已有的」分支时以前直接 return ⇒ 一次印牌都没发生）+
   变化牌（`SaltStealth.OnPlay` 走 `CardCmd.TransformToRandom`，不进印牌管线 ⇒ 以前抓不到；
   由 `Patches/NinjaBossNoDrawPrintPatch.cs` 里新增的 `NinjaBossTransformCopyPatch` 接）
   ⇒ 现在两条都走 `LexJiahaoMechanics.GivePrintedToPlayersAsync`。
3. **第 5 回合黑暗紊乱升龙固定烧神力大耶稣**：反编译它是 `Rng.CombatCardSelection.NextItem(手牌)` **随机**烧一张；
   剧本 T5 那格改成 `HoldInsteadd + Burned`（`LexJiahaoNinjaDef.HoldBurn`），
   `Patches/NinjaHandRandomBurnPickPatch.cs` 在 `CardCmd.Exhaust` 上把目标换成点名那张（判据：牌主是我们的 Boss + 本回合有 Burned + 调用栈里有 `DarknessShoryuKen`）。
   ⚠⚠ **绝不能给泛型方法（`Rng.NextItem<CardModel>`）打 Harmony 补丁** —— v0.2.1486 这么干过，启动就
   `EntryPointNotFoundException` + 「Incompatible Mod Detected (Type Load Failed)」。
4. **图里艾伦·沃克的无来源伤害整回合合成 `6×N`**（像群蛇形态）：`IntentGraphCompat.Aggregate` 里按**剧本顺序**自己数
   （`AwPlayedInTurn`），不用 `boss.Plan` 前瞻（图里的 card 实例和 Plan 那个不是同一引用 ⇒ 会把艾伦·沃克之前的牌也算上）。
   ⚠ **`exact![playOrd]` 要先拷一份**再交给图（`ExtractSerpentRows` 会从列表里删行 ⇒ 以前把规划器那份的 6 删没了，
   手牌栏第 1 回合就看不到 6）。
5. **第一回合的 6 只有艾伦·沃克自己有**：`AlanWalkerExtra` 的 Plan 前瞻在**规划期**拿不到这一回合的 plan ⇒
   加了一条「按本回合剧本顺序」的前瞻。
6. **无来源伤害图标**：图上那格 `IconSpec.Sourceless = true` ⇒ `ImageResourcePath` 当标记（`sourceless_attack_N.png`）
   + `DrawNormalIconPrefix` 整格画（`SourcelessAttackIcon.ByTier`）。
7. **致命：蕾忍系那几场一条预载都没有** ⇒ 手牌栏的无来源 / 给牌图标「只剩数字」（两个 6 挤成「666」）：
   `BossCombatPreloadPatch` 的 `AddIntentIcons()` 挪到 `BossPreloadAssets.For()` **最开头**（角色下标 7 会提前 return）。

> 已知未做（用户还没要求）：手牌栏里相邻两位数会贴得很近（纯排版）。

---
# 📋 用户清单（2026-12-19，意图状态机图；**逐条待修**）

全局规则（用户原话）：
> 不计算永久力量和集中，但是**计算其它 boss 增强自己伤害的能力牌**（比如精准、幻影之刃、钙化、冰雹风暴、雷霆、致死性等），
> **处于愤怒也算**，也要计算。

1. **能力机**：没考虑充能球**栏位满后生成球导致的激发**伤害；很多回合没考虑**冰雹风暴**（即使有冰球）。
2. **物理机**：螺旋钻机没考虑本回合**消耗能量**增加的段数；充能球被动没考虑**镀金缆线**；
   ⚠ 这只的**多人/单人意图表要分开**（多人时球位上没电球——第一回合被冰寒挤掉，且会打一心化万加后续伤害）。
3. **黑球机**：黑球被激发的伤害没显示（黑球激发伤害固定写 **6**）。
4. **事件机**：临时力量没算进当回合伤害。
5. **彩虹机**：弹幕齐射段数仍不对；没显示冰雹风暴、雷霆的额外伤害；没显示临时集中带来的球伤；没显示玻璃球被动。
6. **状态机**：第 1 回合**不打出的散射炮**也被算了伤害（根除同样）；除第 1 回合，其余回合**烟囱**不显示；
   散射炮后续打出时段数被低估。
7. **电球机**：电球的被动与激发伤害严重低估，疑似只算了一个。
8. **塔罗愚**：**群蛇形态**伤害完全没写；月亮那个 `1×10` 是错的（小刀伤害 **4**、升级 **6**）。
9. **愤怒战**：被烧不打的牌也算伤害；**卡戎之灰**的伤害没标成无来源。
   —— 这类的遗物伤害（**开信刀 / 水银沙漏 / 抱抱先生 / 遗忘之魂 / 招架盾**）**都要用「无来源攻势」新意图**。
10. **放血战**：x+1 回合的**全身撞击**不计算本回合格挡（第 1 回合是正常的）。
11. **巨石战**：不出的巨石也被算；**彼岸咆哮**因为被消耗而打出时**名字没显示**（伤害有）。
12. **打击战 / 杂耍战**：**完美打击**没算自己卡组里的打击数；**旋风斩**段数多 1；**预备打击**的临时力量没算。
13. **根除骨 / 养手骨**：开了**钙化**后奥斯提攻击牌伤害没增加；**根除初始段数多 1**（怀疑误以为基础能量是 3）；
    **猛晃段数少 1**；**让出击**要显示最低伤害（普通 6+1=7；本回合前面有召唤 / 吞噬生命+灵魂会更高）。
14. **虚无骨**：亡魂牵引段数不对。
15. **血肉骨**：图里一堆**没有数值的小刀**（疑是血肉戏法的伤害）。
16. **刀忍**：要考虑**磨刀我杀他去**对刀系忍术的增伤（理由同能力牌）。
17. **手忍**：**罗汉手**变成了一把没有数字的小刀。
18. **轰击储**：写法参考**仪式兽**，分 2 个阶段。

# ✅ v0.2.1434 → v0.2.1441（已装机 **v0.2.1441**，逐条实机核对过）

**核心改动**：`IntentGraphCompat.Aggregate` 现在**照 `BossScriptPlanner.Plan` 那套走一遍**
（`TurnLedger` 能量/辉星账 + `TrySpend` 费用规则 + `TurnSim` 每回合计数量 + `TurnBuffs` 跨回合 buff）。
以前图里给 `IntentsFor` 只传 4 个参数、也不算能量账 ⇒ 用户清单里 18 条有一大半是这个根因。

**实机对照（v0.2.1439，`IRONCLAD_STRIKE_BOSS_ENCOUNTER`，日志逐字）**
```
[18:04:45] 剧本第 1 回合: 打 [STRIKE_IRONCLAD,STRIKE_IRONCLAD] 跳过 [PERFECTED_STRIKE(费/星不够 费 2>0 / 星 0>0)] 余费=0
[18:04:45] 图能量账 IRONCLAD_BOSS#0/T1：起始 费2/星0 腐化=False ⇒ STRIKE(打/余费1) → STRIKE(打/余费0) → PERFECTED_STRIKE(不打/余费0)
[18:05:24] 剧本第 2 回合: 打 [STONE_ARMOR,DEFEND_IRONCLAD] 跳过 [BASH(2>0),PERFECTED_STRIKE(2>0)]
[18:05:35] 剧本第 3 回合: 打 [PERFECTED_STRIKE] 跳过 [DEFEND_IRONCLAD(1>0),WHIRLWIND(仅显示意图)]
```
⇒ 图 T1=`[Attack 6,Attack 6]`、T2=`[Buff,Defend]`、T3=`[Attack…]` —— **和规划器逐张一致**。

**逐条（用户 18 条清单）**
| # | 状态 | 证据 |
|---|---|---|
| 6 付不起的牌不算（散射炮/根除/愤怒战被烧/巨石/血肉骨/手忍…） | ✅ 已修 | `图能量账` 与 `剧本第 N 回合` 一致；`画面：IRONCLAD_BOSS#2/T7/T8` 跳过项与剧本备注逐字一致 |
| 8 塔罗愚 群蛇形态 + 月亮 | ✅ 已修 | 图 `T15=[…5×11, 5×10]`（以前 `1×10`、群蛇没有）；`可疑` 日志 `total=50 repeats=10` ⇒ 每段 5 |
| 10 放血战 全身撞击 | ✅ 已修（`bodySlamBlock` 传了） | T1/x+1 都带格挡数（21 / 20） |
| 11 巨石战 不出的巨石 + 彼岸咆哮名字 | ✅ 已修 | T4 名字变 `防御、坚毅+、彼岸咆哮` 且**有 25 点攻势**（腐化让技能 0 费） |
| 12 完美打击 | ✅ 已修 | T3/T7 `Attack 6 → 36`（抄真实牌实例的 `CalculationBase`）；旋风斩/预备打击走同一套临时力量 |
| 4 / 13 / 14 / 16 临时力量、猛晃、亡魂牵引、磨刀 | ✅ 已修（`TurnSim` 传全了） | `extraHits/strengthBonus/serpentDamage/bodySlamBlock/pendingDrop…` |
| 1 / 2 / 3 / 5 / 7 球（激发 / 被动 / 冰雹风暴 / 雷霆 / 镀金缆线 / 多人表） | ⬜ 待修 | 球模拟只补了被动 + 冰雹，**激发与临时集中仍缺** |
| 9 遗物伤害全用「无来源攻势」 | 🟡 部分 | 卡戎之灰/开信刀/水银沙漏等已走 `Core.SourcelessAttack`，**图里回原版攻势图标**（v0.2.1433 撤掉附加图）；**抱抱先生/招架盾**没核对 |
| 13 钙化 / 16 磨刀 / 全局规则里的 精准·幻影之刃·致死性 | ⬜ 待修 | 这些是**能力牌**，要跨回合把 buff 层数喂进伤害管道（现在只推了 群蛇形态 / 姿态倍率 / 腐化） |
| 18 轰击储 2 阶段 | ⬜ 待修 | 剧本要参考仪式兽重写 |

## v0.2.1465（已装机 + 已实机核对）—— 轰击储按用户原话定稿 ✅
用户：「第二行：**击晕 → x+1 → x+2** →（箭头指回 x+1）」。
- 静态表补上「被击晕（等无色牌回合）」那一格（`Stunned = true`）⇒ 第 2 行开头就是击晕；
- `LoopFrom = 4 / LoopLength = 2`，并且**图的回合标签开始认 `LoopLabelOffset`**（剧本里本来就有、
  以前图里没用）⇒ 第 2 行标签从 `x` / `x+1` 变成 **`x+1` / `x+2`**；
- `GraphRows = [(1,2,2), (3,5,4)]`（恐惧同表）。
- 实机截图 `.tmp\gv1465\REGENT_BOMBARD_BOSS_ENCOUNTER.png`：
  **第 1 行** `T1 被击晕[击晕图标] → T2 轰击 18（药水：马萨雷斯的赠礼×2）→ 自环朝上指回自己`；
  **第 2 行** `T3 被击晕[击晕图标] → x+1 星灭/隐秘藏品/金斧 11+↑ → x+2 群星斗篷/拳斗/金斧+/防御 🛡9/2 → 回边指回 x+1`。
  日志：`意图状态机图（REGENT_BOSS#0）：5 个回合 —— T1=[Stun] T2=[Attack 18] T3=[Stun] T4=[Attack 11,Buff] T5=[Defend,Attack 9,Attack 2]`

## v0.2.1464（已装机，多人局未实机验证）—— 第 2 条 物理机的多人意图表
- **多人换牌**：`ResolveCard` 现在会先过一遍 `MultiplayerCardSwap.Resolve`（多人局把剧本那张换成换上的那张）——
  物理机第 4 回合 **冷却剂 → 一心化万**（脚本注释原话：「单人 = 冷却剂，多人 = 一心化万」）。
  以前图里一律按剧本那张（单人版）解析 ⇒ 多人局显示的还是单人的牌。
- ⚠ **还没做**：多人时「第一回合球位上没电球（冰寒让它挤掉）」那一项 ——
  冰寒生成的球数 = 玩家方单位总数，`BossOrbSim`/`BossOrbMath.TryChannels` 现在用的是固定数，
  多人局要按玩家数放缩；另外它连带影响后面回合的球被动/激发。多人局没法用单人存档直接验证，需要真正开一局多人。

## v0.2.1463（已装机 + 已实机核对）—— 嘉豪忍 / 辉星储 的图其实**一直在**
（嘉豪忍：截图 `.tmp\gv1463\…`；**辉星储**：`.tmp\gv1464\REGENT_STAR_BOSS_ENCOUNTER.png`，
`意图状态机面板：size=(1807, 501) visible=True inTree=True`、8 个回合 T1–T4 + x…x+4 全部显示）
用户：「嘉豪忍和辉星储……（**没有意图状态机**）」。这轮加了面板登记诊断：
```
意图状态机面板：pos=(387, 90) size=(1533, 994) visible=True inTree=True parent=HoverTipsContainer z=0
```
⇒ **面板建出来了、可见、在树里**（size 1533×994 = 嘉豪忍那张 18.27×11.15 格）。
重跑 `fight NINJA_JIAHAO_BOSS_ENCOUNTER` 截图 `.tmp\gv1463\NINJA_JIAHAO_BOSS_ENCOUNTER.png`：
**整张图完整显示**（T1–T6 + x…x+4 四行、箭头、卡名标签、全部图标）。
结论：之前两次「看不到图」是**巡图脚本悬停的时机**（那一刻手牌栏正好在、图还没起）或 1453 那版真的没建，
不是现在的代码问题。**辉星储（REGENT_STAR）还要再单独跑一次确认。**

## v0.2.1460 → 1462（已装机 + 已实机核对）—— 碎屑储的彗星 ✅
用户 2026-12-19：「**碎屑储的彗星**在意图状态机中不显示」。
- 先加诊断把原因打出来：`意图状态机图：REGENT_BOSS#0/T3/COMET 本回合**打不出**（费 0>3 / **星 5>3**）`
  ⇒ **彗星要 5 颗辉星**，而图里每个回合都只用「她此刻的辉星」（3）判 ⇒ 星不够、整条丢掉。
- 修法：**辉星跨回合累计**（`TurnBuffs.Stars`：从此刻的辉星起算，每打一张牌 `+星`、`−星费`）；
  并且 `StarGainOf(card)` 除了 `Stars`/`Star` 两个老变量名，还把**变量名里带 star 的**（星之子那种）也算进来
  （只加老两个名字时星只到 4，还是差 1 颗）。
- 实机（1462，`REGENT_BOSS:HIDDEN_CACHE#0` 碎屑储）：
  ```
  1461（只加老变量）：T3=[]            （星 5>4）
  1462（带 star 的变量也认）：T3=[Attack 33,Debuff]   ← 彗星 33 点 + 易伤/虚弱
  ```
- 顺带：`打不出的诊断` 现在也会说明「不算会打出」是哪一条（Hold/Discard/Burned/DisplayOnly）——
  借它确认了 笨拙/贪婪/受伤 这些诅咒是**按「不可打出」被正确排除**的，不是漏算。

## v0.2.1458 / 1459（已装机 + 已实机核对）—— 炼药猎药水 ✅ + 轰击储自环箭头 ✅
- **炼药猎（SILENT_BREWER）**：`BuildLabelLines` 现在把 `BossTurn.Potions` 的名字写进那一回合的标签
  （`PotionNote`），喝**混沌药水**（`EntropicBrew`）的那回合再补一句
  「（喝混沌药水这回合：若她没有瓶中精灵，会先酿一瓶并喝掉）」。
  实机（1459）截图 `.tmp\gv1459\SILENT_BREWER_BOSS_ENCOUNTER.png`：
  T1 `药水：荆棘药水、明耀酊剂、敏捷药水`、T2 `药水：镣铐药水、爆炸安瓿`、T3 `药水：瓶中船、罐装幽灵`、
  T4 `药水：格挡药水、异鱼之油、混沌药水、流动铜液（喝混沌药水这回合：若她没有瓶中精灵，会先酿一瓶并喝掉）` ✓
  ⚠ 第一版把药水名写成了 `LocString table potions entry CLARITY.title`（用户截图里那一串原始键）——
  `Title` 是 **LocString**，必须走 `GetFormattedText()`（v0.2.1459 已修）。
- **轰击储阶段一的自环箭头**（用户：「那个轰击指向自己的箭头**没有完全指向自己**，参考仪式兽」）：
  以前路径最后一竖落在 `cx + 0.8`（格子右侧）⇒ 箭头尖斜着指到旁边。
  现在照仪式兽那种走法：格子底下出去 → 右 → 下折一层 → 左 → **在最下面朝上**指回同一格（`[rail1, cx+0.85, rail2, cx, cy]`）。
  实机截图 `.tmp\gv1459\REGENT_BOMBARD_BOSS_ENCOUNTER.png` ✓（顺便那一格也带上了 `药水：马萨雷斯的赠礼、马萨雷斯的赠礼`）。

## v0.2.1457（已装机 + 已实机核对）—— 轰击储（第 18 条）分 2 行 + 击晕图标 ✅（细节待你过目）
- **击晕图标**：`BossTurn.Stunned`（新字段）+ `Aggregate` 里对 `turn.Stunned` 直接出一格
  **原版 `IntentType.Stun`**（贴图 `intent_stun`、文案 `STUN` —— 就是你截图里仪式兽那种「直接用了击晕的图标」）。
  轰击储的「被击晕」回合（静态第 1 回合 + `Resolve` 里那两种被击晕）都标上了。
  实机（1457）：`意图状态机图（REGENT_BOSS#0）：4 个回合 —— T1=[Stun] T2=[Attack 18] T3=[Attack 11,Buff] T4=[Defend,Attack 9,Attack 2]`
  （**T1 以前是 `[]` 空的**）。
- **分 2 行**：`BossScript.GraphRows` / `GraphRowsDread`（`(From, To, LoopTo)`，1 起）。
  布局：阶段边界强制换行、阶段之间不画顺序箭头、每行各自一条回边（含**自环**）。
  轰击储现在：`GraphRows = [(1,2,2), (3,4,3)]`、`GraphRowsDread = [(1,1,1), (2,3,2)]`。
  实机截图 `.tmp\gv1457\REGENT_BOMBARD_BOSS_ENCOUNTER.png`：
  第 1 行「击晕 → 轰击 18 →（自环箭头）」；第 2 行「x 星灭/隐秘藏品/金斧 → x+1 群星斗篷/拳斗/金斧+/防御 →（回边指回 x）」。
- ⚠ 两点想请你过目：
  ① 第 2 行现在的标签是 `x` / `x+1`，而你说的是 `x+1` / `x+2`（剧本里 `LoopLabelOffset = 1` 本来是为这个加的，
     但图的 `TurnLabel` 没用它）；
  ② 你的写法里第 2 行是「**击晕** → x+1 → x+2 → 回 x+1」—— 我们静态表里第 3/4 回合是「唤醒后 A / B」（没有击晕那格），
     所以现在是「x → x+1 → 回 x」。要不要把「被击晕（等无色牌回合）」那一格也画进第 2 行开头？

## v0.2.1455 / 1456（已装机 + 已实机核对）—— 君王之剑的「剑圣 2 段 + 铸造」✅
用户 2026-12-19：「铸剑储 x+1 回合显示为 2 段是**因为他出了剑圣**，其它 boss 的不变」＋「让君王之剑的伤害计入**铸造**」。
- **剑圣**（`SwordSage`，卡面「君王之剑获得**重放 1**」）与**铸造**以前只在**同一回合内**累（`TurnSim.BladeHits/BladeDamage`），
  跨回合就丢了 ⇒ x+1 那一格只有 1 段、伤害也没吃铸造。
  现在 `TurnBuffs` 也累这两个（`ComputeTurnBuffs` 里按剧本顺序：`Forge`/`CalculatedForge` 加进 `BladeDamage`、
  `SWORD_SAGE` 的 `SwordSagePower` 加进 `BladeHits`），`Aggregate` 每回合开局取较大值。
- 另：「锻打成型」的铸造变量叫 **`CalculatedForge`**（卡面「铸造[CalculatedForge]」）而不是 `Forge` ⇒ 两处都改成先读 `Forge`、读不到再读 `CalculatedForge`。
- 实机（1456，`REGENT_BOSS:SOVEREIGN_BLADE#1` 铸剑储）：
  ```
  1454（改前）：T7=[Attack 20,Defend]
  1455（剑圣跨回合）：T7=[Attack 20×2,Defend]      ← 2 段
  1456（+锻造变量）：T7=[Attack 25×2,Defend]      ← 20 + 5（锻打成型的铸造）也是 2 段
  ```
  （其它 Boss 没有剑圣/铸造，数字不变 ⇒ 符合「其它 boss 的不变」。）

## ⚠ v0.2.1453 之后用户新报 6 条（2026-12-19 晚；**1 条已修、5 条待修**）
1. **Ω观被我误删**：`WATCHER_OMEGA_BOSS_ENCOUNTER` **是真实存在的**（`CharBossEncounters.cs:339` 注释写着
   「控制台：`fight WATCHER_OMEGA_BOSS_ENCOUNTER`」，`WatcherOmegaBossEncounter` 是具体类）——
   我把它当成「不存在的 5 个 id」之一从巡图脚本里删掉了，**已加回去**。
   真正不存在的只有 4 个：`IRONCLAD_BOSS` / `NECROBINDER_BOSS` / `SILENT_BOSS` / `DEFECT_BOSS`
   （它们只是**基类** `IroncladBossEncounter` / `SilentBossEncounter` …，没注册成遭遇）。
2. **轰击储（第 18 条）写法**（用户原话）：「**分为 2 行**：第一行：（普通）击晕 → 轰击 →（箭头指向轰击自己）；（恐惧）
   轰击 →（箭头指向自己）；第二行：击晕 → x+1 → x+2 →（箭头指回 x+1）」，
   并且「击晕就直接用了击晕的图标」（参考原版**仪式兽** —— 用户贴了图，两行、第二行末尾箭头指回行首）。
   ⇒ 需要：① 图的「阶段/行」支持（`BossScript` 加 phases，或对轰击储特判分两行）；② 空回合用原版**击晕图标**。
3. **碎屑储（REGENT_DEBRIS）的彗星**在意图状态机图里不显示。
4. **君王之剑（剑圣）在 x+1 回合不显示 2 段**，并且「让君王之剑的伤害在意图状态机中计入**铸造**」。
5. **嘉豪忍（NINJA_JIAHAO）与辉星储（REGENT_STAR）**：无来源伤害显示有问题，并且**意图状态机图根本不显示**
   （日志里两条图都**建出来了**：`NINJA_JIAHAO:BLOODLETTING#2` 11 回合 / `REGENT_BOSS:CHILD_OF_THE_STARS#2` 13 回合，
   但截图上只有左侧图标提示、**没有图面板** ⇒ 面板没渲染出来，不是没建）。
6. **炼药猎（SILENT_BREWER）**：图里要写出她**喝的药水**，并注明「喝**混沌药水**的那一回合，如果她没有瓶中精灵，
   会先酿一瓶再喝掉」。

## 📸 全量重新截图（v0.2.1453，`.tmp\bossgraphs2\`，46 张 PNG + 46 个 .done）
- 巡图脚本已删掉 5 个**不存在**的 id（用户要求：「不要打不存在的战斗」），现在只剩 42 个真实遭遇；
  实际跑出 **46 张图 / 46 个 .done**（有几个遭遇的名字与 id 不完全一一对应），**0 个 SKIP**。
- 自检（`mod_log.txt` 里 45 条 `意图状态机图（…）` 汇总）：
  - **没有任何「没有数字的攻势」图标**（`Attack` 后面没数字的条数 = **0**）⇒ 第 15 / 17 条那一类问题不再出现；
  - **只有一处空回合**：`REGENT_BOSS#0 T1=[]` = **轰击储（第 18 条，待重写）**；
  - 其余全是正常图标（含新加的 水银沙漏 3 / 抱抱先生 / 滚石 23、烟囱 5 每回合、群蛇形态 `4×N` 一条、黑球激发 6 …）。

## v0.2.1453（已装机 + 已实机核对）—— 用户口述定案：能量写剧本里，缺的是 **`CostThisTurn`**
用户原话：「根除骨：第一回合2，后续回合3。养手骨1~3回合2，4及以后回合3。**第三回合吸引仇恨の耗能被书签降至了0**，
所以都能打。剧本应该都写好了每回合有的费」。
- ⇒ 剧本的 `Energy` 是**正确的**（1446 的 `MaxEnergy` 封顶已撤，1450）；
- ⇒ 真正的漏项：剧本里「本回合实际费用」有**两种写法** —— `CostOverride`（全程）和
  **`CostThisTurn`（只本回合，书签减费就是它）**。规划器手上是**真实手牌**（剧本已把 `CostThisTurn`
  写进 `EnergyCost`）⇒ `CostOf` 读到的是改过的费；而图里是 `ToMutable()` 干净副本 ⇒ 读到原费
  （吸引仇恨 2 费）⇒ 费被吃光 ⇒ 后面的「友谊 / 出击」被误判成打不出
  （用户第 13 条「让出击要显示最低伤害 6+1=7」就卡在这）。
- 修法：`TrySpend` 里 `cost = CostOverride ≥ 0 ? CostOverride : CostThisTurn ≥ 0 ? CostThisTurn : CostOf(card)`。
- 实机（1453）：`NECROBINDER_BOSS:SNAP#2 T3=[Defend,Buff,**Attack 10**]`（原来 T3 只有 `[Defend]`）——
  吸引仇恨(0 费) + 友谊 + **出击 10**（= 6 + 1×奥斯提 4 生命）；
  同回合 T7 也多出了 `Defend`（吸引仇恨+ 被书签减到 1 费）；
  根除骨 T3 保持 `[Buff,Attack 11×3,Defend,Debuff]`（与规划器逐张一致）。

## v0.2.1452（已装机 + 已实机核对）
- **第 9 条剩下的四条**：**当前回合**再补「**招架盾**（`Core.FleshBone.ParryDamage`）/ **黑洞**（`BlackHoleAtTurnStart`）/
  **炸弹**（`BombDamage`）/ **欧米伽**（`OmegaRowDamage`）」—— 它们读的是**此刻**的战斗状态
  （她的格挡 / 炸弹倒计时 / 辉星到账 / 斋戒奇偶回合），所以只在当前回合画（其它回合宁可不画也不写错数）。
  实机（1452）：`NECROBINDER_BOSS:SLEIGHT_OF_FLESH#0 T1=[Buff,Defend]`（那一回合她的格挡是 0 ⇒ 招架盾 0 点，正常）、
  `REGENT_BOSS#0（轰击储）T1=[] T2=[Attack 18] T3=[Attack 11,Buff] T4=[Defend,Attack 9,Attack 2]`
  —— ⚠ **轰击储 T1 是空的**，正是第 18 条（要照仪式兽分 2 阶段重写）。

## v0.2.1450 / 1451（已装机 + 已实机核对）—— 第 3 条黑球机✅ + 撤销 1446 的能量封顶
- **撤销 v0.2.1446 的「能量按 `MaxEnergy` 封顶」**：实机把它证伪了。真实规划器（`fight NECROBINDER_ERADICATE_BOSS_ENCOUNTER`，
  结束两回合后）写的是
  ```
  剧本第 1 回合: 打 [POKE,SPLASH,ASSASSINATE,FRIENDSHIP] 余费=0
  剧本第 2 回合: 打 [DANSE_MACABRE,PULL_AGGRO] 跳过 [ERADICATE(保留在手)] 余费=2
  剧本第 3 回合: 打 [CALCIFY,ERADICATE,DEFY] 跳过 [CLEANSE(仅显示意图)] 余费=0
  ```
  第 3 回合只有 **X=3** 才可能（3−1 钙化=2 → +1 播种=3 → 根除吃光 → 象牙麻将牌回 1 → 违逆 1 = 0）⇒
  **剧本声明的能量就是对的**，图里根除回到 **11×3**（`图能量账 … CALCIFY/T3：起始 费3 ⇒ ERADICATE(费3→余1 X=3) → DEFY(费1→余0)`）。
  ⚠ 用户第 13 条「根除初始段数多 1」：**实测 3 段是对的**，若他看到的确实是 2 段，请他指明是哪一回合。
- **第 3 条 黑球机 黑球激发 ✅**：黑暗球的激发值 `EvokeVal` 是它自己的字段（默认 6、每回合被动累加），
  **不走 `ModifyOrbValue` ⇒ 不含集中**；而 `BossOrbSim.Evoke` 以前对**所有**球都 `+ _focus`
  ⇒ 黑球激发被集中带着涨（6+集中）。现在黑球单独一支不加集中。
  实机（1451，`DEFECT_BOSS:BOOT_SEQUENCE#0`）：
  `T5=[…] T6=[Attack 10,Debuff,**Attack 6**,Defend] T7=[…]` ← 黑球激发 **6** 出现了；
  球模拟日志：`T5 结束队列 3 颗 [Dark,Frost,Frost] 本回合激发 1 颗`、`T6 激发 2 颗`（以前 0 颗）。

## v0.2.1448 / 1449（已装机 + 已实机核对）
- **第 17 条 罗汉手（手忍）已修**：`Aggregate` 给 `MONK_HAND` 的 `bodySlamBlock` 现在 =
  `sim.SimBlock`（计划里前面那些牌给的）+ `NinjaPreviewBonus.LiveBlockBase(card, owner, 0)`
  （她此刻的格挡 + **忍术 6+敏捷** + **啊木乃伊给的 4**）—— 和手牌栏同一把尺子。
  实机（1448，`NINJA_HAND:LEX_NINJA2_CARD_SHAKE_SHAKE_HANDS#1`）：
  `T2=[Buff,Attack 18,Defend]`、`T11=[Attack 18,Defend,Attack 6]` ⇒ **罗汉手 = 18 点，有数字了**（以前整条不见了）。
- **第 3 条 黑球机：球模拟改成整份剧本共用一份**（`BuildGraph` 建一次 `BossOrbSim` 传给每个回合的 `Aggregate`，
  每回合开头 `BeginTurn()` 记一次集中快照）。以前**每个回合各新建一份、都从「此刻的真实队列」起算**
  ⇒ 第 3 回合才打进去的黑球，在 T4/T5 的模拟里根本不存在。
  实机（1449，`DEFECT_BOSS#0` 黑球机）：
  `T3 结束队列 2 颗 [Lightning(被动3/激发8), Dark(被动0/激发6)]` → `T6 结束队列 3 颗 […, Dark, Dark]`
  （以前每回合都只有 1 颗 Lightning）。
  ⚠ 但**这一版 7 个回合「本回合激发 0 颗」**：原因是能量封顶后她每回合只有 **2 费**
  （`图能量账 DEFECT_BOSS#0:MOMENTUM_STRIKE/T5：起始 费2 ⇒ MOMENTUM_STRIKE(费1→余1) → GLACIER(费2→余1/打不出)`），
  冰川打不出 ⇒ 没有冰球进队 ⇒ 永远不满栏 ⇒ 不激发。
  ⇒ 第 3 条要真正看到「黑球激发 6」，得先确认这只 Boss 的**真实能量上限是不是 2**（涅奥的祝福 −1）——
  若是，那图的数字与规划器一致，是**剧本按 3 费写**了；若否，就是 `MaxEnergy` 封顶这条改错了。
  （`根除` 那条已实机证实 2 费是对的：「剧本声明 3 费 > 她的真实上限 2 ⇒ 按 2 算」+ 根除 11×2。）

## v0.2.1447（已装机 + 已实机核对）
- **第 6 条后半「除第 1 回合，其余回合**烟囱**不显示」**：烟囱（`SmokestackPower`）是**前面某回合打出的能力牌**，
  一上身就每回合都生效 ⇒ 图里以前只在「同一回合打了烟囱」的那一回合挂这条伤害。
  现在 `TurnBuffs.Smokestack`（从她现场层数起算、按剧本顺序累）每回合开局就塞进 `smStackThisTurn`。
  实机（1447，`DEFECT_BOSS:SMOKESTACK#2` 状态机）：
  `T1=[StatusCard 2,Buff,Defend,Attack 5×2,Attack 3] T2=[StatusCard 2,Attack 5×3,Attack 5,…] T3=[Attack 13,Buff,Attack 3] T4=[…,Attack 9×4,…] T9=[…,Attack 9×5,…]`
  ⇒ **T1～T9 每一回合都挂着烟囱那条 5 点** ✓
- 实机顺带确认：**血肉骨**（`NECROBINDER_BOSS:SLEIGHT_OF_FLESH#0`）的图现在每条攻势都有数
  （`T3=[Attack 6,Buff,Debuff,Attack 9]`、`T4=[…,Attack 9,Attack 7]`），第 15 条「一堆没数值的小刀」已不再出现。
- ⚠ **手忍 T2 的「罗汉手」现在整条不见了**（第 17 条还有尾巴）：能量账是
  `MUMMY_MUMMY(费1→余1) → MONK_HAND(费1→余0) → DEFEND(打不出)` ⇒ 罗汉手**确实会打出**，
  但它是「伤害 = 出手那一刻的格挡」那类（`LiveBlockAttackIntent`），而图里 `sim.SimBlock` 起算值
  （`TurnStartBlockOf` = 绛红披风 + 自成粘土 + 壁垒）对这只 Boss 是 0，木乃伊那张牌也不给 Block 变量
  ⇒ 基数 0 ⇒ 建造器不画那条攻势。要修得把 `NinjaPreviewBonus.LiveBlockBase` 那套「实时格挡基数」也搬进图里。

## v0.2.1445 / 1446（已装机 + 已实机核对）
- **猛晃段数多 1（用户 2026-12-19）**：`BossIntentBuilder` 里「猛晃」那段会按 `boss.Plan` 再数一遍
  「本回合奥斯提攻击过几次」（`OstyAttacksBefore`）—— 规划期 `Plan` 是空的所以没事，
  但**图是在 `Plan` 填好之后跑的** ⇒ 和图里自己按剧本顺序数的那份**双算**（3 → 4）。
  修法：`BossIntentBuilder.InGraphBuild`（图构建期间 true，`Aggregate` 开头置 true / 返回前清 false）。
  实机（1446，`NECROBINDER_BOSS#2` 养手骨）：
  `图攻势明细 NECROBINDER_BOSS#2/T2/RATTLE RawMultiAttackIntent 值=7×3 额外段=2 奥斯提攻击过=2` ⇒ **3 段**；
  `T7/RATTLE 值=9×3` ✓。
- **根除初始段数多 1（用户第 13 条「怀疑误以为基础能量是 3」——猜对了）**：
  剧本里写的 `turn.Energy` 只是作者的意图，她的**真实能量上限**被遗物改过（涅奥的祝福 −1 ⇒ 2）。
  修法：`TurnEnergyOf` 用影子玩家的 `PlayerCombatState.MaxEnergy` 给声明值**封顶**。
  实机日志：`图能量账：剧本声明 3 费 > 她的真实上限 2 ⇒ 按 2 算`；
  `图能量账 NECROBINDER_BOSS#2:CALCIFY/T3：起始 费2 ⇒ CALCIFY(费1→余2) → ERADICATE(费2→余0 X=2)` ⇒ **11×2**（原 11×3）。
  ⚠ 副作用：剧本备注写着「违逆」会打，但按真实 2 费它打不出（象牙麻将牌只在耗能 ≥3 时回费）——剧本备注偏乐观，图按真实来。
- 诊断增强：`图能量账` 现在**每个回合**都打、带**实际费用 / 余费 / X 值**；日志 tag 带上**变体指纹**
  （两只亡灵契约师都是 `NECROBINDER_BOSS`，以前第二只的日志会被第一只吃掉）；
  `图攻势明细` 对所有多段攻势都打（+ 额外段 / 奥斯提攻击过次数）。

## v0.2.1444（已装机 + 已实机核对）
- **第 9 条：不靠牌的遗物无来源伤害**（用户：「这类遗物伤害都要用『无来源攻势』新意图」）
  ⇒ 图里每回合补一条：**水银沙漏**（`MERCURY_HOURGLASS`，全体 3）、**抱抱先生**（`MR_STRUGGLES`，全体 = 她的回合号）、
  **塔罗愚的滚石**（第 12 回合起 20/回合）。已结算过的那一回合用 `…FiredForTurn` 撤掉。
  实机（1444）：`FOOL_BOSS#2 T1=[Buff,Attack 3]`（原来只有 Buff）、`T12..T16 多出 Attack 23 = 3+20`。
  ⚠ 还差：**招架盾**（血肉骨，读实时格挡）、**黑洞**（下回合辉星）、**炸弹 / 欧米伽**。
- **全局规则里的能力牌增伤（跨回合）**：`TurnBuffs` + `PowerGainOf(card, PowerVar<T>)` 现在累
  **钙化**（`CalcifyPower`）、**精准**（`AccuracyPower`）、**幻影之刃**（`PhantomBladesPower`）、**雷霆**（`ThunderPower`）。
  钙化走 `BossDamagePredictor.VirtualCalcifyBonus`（静态推演值，Aggregate 里设、返回前清 0）；
  雷霆走 `BossOrbSim.VirtualThunder`；精准 / 幻影直接喂 `IntentsFor(pendingAccuracy/shivBonus)`。
  实机（1444，`NECROBINDER_BOSS#2` 根除骨）：T3 打钙化 ⇒ **T4 起奥斯提牌 6→10、12→16（正好 +4）**。
- ⚠ `LogSpecsOnce` / `_budgetLogs` 的 key 是 `Def.Key#幕`，而**同一幕有多个同名 Key**
  （故障机器人那几只都是 `DEFECT_BOSS`）⇒ 只有第一只打日志。要核对第二只得先把 key 加上变体名。

## v0.2.1442 / 1443（用户两条新反馈，已修 + 已实机核对）
- **「塔罗愚的所有伤害数值都大了 1」** ⇒ 根因是她戴的遗物**贤者之石**（所有单位 +1 力量），
  而 `Live*AttackIntent` 取数走原版伤害管道 ⇒ 每条攻势都多算这 1 点**永久力量**。
  用户口径：**不算永久力量** ⇒ 图里读攻势数值后减掉 `StrengthPower.Amount`（临时力量仍由 `strengthBonus` 补）。
  实机（v0.2.1443 日志）：`JUSTICE 值=30 牌面=30`、`THE_CHARIOT 值=25 牌面=25`、
  `T12 THE_CHARIOT 值=29 = 25 + 临时力量 4`、`THE_MOON 值=4×10`（原来 5×10）。
- **「同一个能力造成的伤害应该写成多段，而不是那一大堆 5」** ⇒ 群蛇形态**整回合合成一条**
  `4×N`（N = 本回合触发次数：每张打出的牌 1 次，回响重打 ×2、月亮 = 10 把小刀 + 自己）。
  当前回合那份（规划器意图）会被 `ExtractSerpentRows` 摘掉原行再累计。
  实机截图：`.tmp\gv1443\FOOL_TAROT_BOSS_ENCOUNTER.png`（`4×4 / 4×3 / 4×5 / 4×15 / 4×3 / 4×6 / 4×13`）。
- **球被动**改走 `BossOrbSim.EndOfTurnPassive`（= 手牌栏 `OrbPassiveDamage` 同一口径：镀金缆线 Orbs[0] 触发两次、
  本回合投射的集中、新建球用原型 PassiveVal、玻璃球单独一条、彩虹第 3/8 回合 +1 集中）。
- **冰雹风暴**跨回合累计（`TurnBuffs.Hailstorm` + 本回合 `HAILSTORM` 牌）。
- **弹幕齐射**段数修正允许负数（`hits = Max(1, hits + extraHits)`）。
- 新增诊断：`图攻势明细 <KEY>/T<n>/<ENTRY> <意图类型> 值=…×… 牌面=… 临时力量=… 瘀伤=… 额外=… drop/rise/姿态`（只对 FOOL_BOSS 打，查「大 1」用）。

**新增诊断（日志）**
- `图能量账 <KEY>#<幕>/T1：起始 费x/星y 腐化=… ⇒ 牌A(打/余费1) → 牌B(不打/余费0)`（每 Boss 每幕一行）
- `意图状态机图：<KEY>#<幕>/T<n>/<ENTRY> 本回合**打不出**（费 x>y / 星 a>b）⇒ 不给它意图`
- `⚠ 图攻势数值可疑：… <意图类型> single=… total=… repeats=…`（多段但每段 ≤1 时打）

**⚠ 踩过的坑**
- 图里那份牌是 `canonical.ToMutable()` 的**干净副本** ⇒ 原版对手牌的改动（腐化把技能变 0 费、
  痛击把「打击牌数」写进 `CalculationBase`）**都读不到**，必须自己补（见 `TrySpend` 的腐化规则、`ResolveCard`）。
- `Live*AttackIntent` 的 `GetSingleDamage` **不可信**（月亮拿到 1）⇒ 要 `GetTotalDamage ÷ 段数`。
- 群蛇形态要**跨回合**推（图建在第 1 回合，她那时还没拿到）⇒ `ComputeTurnBuffs`。
- **菜单控制 API 现在全挂**（`Could not load type … LobbyPlayer`）⇒ 用 `.tmp\click.ps1` 点鼠标；
  `tools\share`… 启动后等 ~30s 再点「继续游戏」（坐标 1013,916）。
- **不要再 `fight` 那 5 个不存在的 id**（`IRONCLAD_BOSS_ENCOUNTER` / `NECROBINDER_BOSS_ENCOUNTER` /
  `SILENT_BOSS_ENCOUNTER` / `DEFECT_BOSS_ENCOUNTER` / `WATCHER_OMEGA_BOSS_ENCOUNTER`）—— 用户明确要求。

# 🔥 v0.2.1434 + v0.2.1436（历史记录）

## v0.2.1434：图的「能量 / 辉星账」
`IntentGraphCompat.Aggregate` 新增 `TurnLedger` + `TrySpend(...)`，照 `BossScriptPlanner` :528-582
的同一套加减（`CostOverride` / 惊逃 0 费 / 踩踏按本回合攻击数减费 / 重压（奥斯提打过后 0 费）/
X 费 = 剩余能量 / `IsStarXCost` / 预借时间 +N / 科学忍具 −蕾克拉）。**付不起 ⇒ 这张牌不给任何意图**，
也不推进「本回合累计」（= 规划器 `continue` 的语义）。
还把「牌自己给的能量/辉星」记进来（`Energy`/`Stars`/`Star` 变量、附魔播种 +1、象牙麻将牌 +1、
子程序 +1、观者离开平静 +2、蕾克拉账、被丢弃的奇巧牌 +能量）。
- **当前回合**（`exact != null`）以 `boss.Plan` 的名单为权威（`MatchesPlanEntry`），能量取 `pcs.Energy`。
- X 费牌的 X 改用真账里的剩余能量（以前 `turn.Energy` 在「不覆盖」时是 0 ⇒ `Max(1,0)=1`）。

## v0.2.1436：图接上规划器那套「本回合推演」
`Aggregate` 现在逐张牌维护 `TurnSim`（= 规划器 `Plan` 里那些**同名局部变量**的镜像），
并把它们全塞进 `IntentsFor`：`pendingDrop/pendingRise/pendingBruise`、`extraDamage`
（刀系铸造 / 超质量体 / 出击的奥斯提生命 / 爪击成长）、`bodySlamBlock`（**全身撞击 / 罗汉手 / 水之砂暴**）、
`strengthBonus`（**本回合临时力量**）、`stanceMul`（**愤怒 ×2**）、`pendingMarks`、
`serpentDamage`（**群蛇形态** 4×10 / 恐惧 6×10）、`playCount`（回响重打 / 月亮小刀）、
`playsBeforeThisTurn`、`discardsThisTurn`、`shivOverride`（钢铁风暴）、`minionSummon`、
`extraHits`（刀系 + `HelixExtraHits` + 猛晃的 `ostyAttacksThisTurn`）、`xHits`（改用 `XHitBonus`）。
**v0.2.1435（同一批）**：`WillBePlayed` 加上例外 —— 被烧掉但回合结束会从消耗牌堆自动打出的那张
（`BurnedAutoPlayed`，彼岸咆哮），名字（`NoteFromCards`）与意图（`DisplayIntentsOf` 读
`boss.DisplayPlays`）都要显示。

**日志诊断（新）**：`意图状态机图：<KEY>#<幕>/T<回合>/<ENTRY> 本回合**打不出**（费 x>y / 星 a>b）⇒ 不给它意图`
——实机核对用（`IRONCLAD_BOSS#2/T7/GIANT_ROCK`、`NECROBINDER_BOSS#0/T2/STRIKE_NECROBINDER` …都已看到）。

**实机核对（v0.2.1434，`.tmp\gv1434\`）**
- `IRONCLAD_BOULDER`：T1 打 2 张巨石（第 3 张没费，与剧本备注一致）、T7 第二张巨石+ 不再算、
  T8 只显示彼岸咆哮 25（打击/铁斩波没费 ✓）。
- `IRONCLAD_ANGER` / `FOOL_TAROT` / `NINJA_HAND` / `NECROBINDER` 的图都正常渲染（无空白格）。
- ⚠ **巡图脚本的验证标记改了**：这个版本没有「遭遇钉死档位」那行，改为数
  `fight <ID>`（`检测到控制台命令（fight X）` 那行）的出现次数 —— 见 `.tmp\boss-graph-tour.ps1` 的 `Count-Pins`。

# 🔥 v0.2.1432（已修+已验）：「无来源攻势」图标空白、只剩数字（用户看到的是 `44`）

**根因**：`NIntent.UpdateVisuals` 画图标走的是
`PreloadManager.Cache.GetTexture2D(IntentAnimData.GetAnimationFrame(动画名, i))`，
而那个 cache **只认被预载过的资源** —— 我们注册给 `IntentAnimData` 的 5 张
`res://CharacterBosses/images/intents/sourceless_attack_N.png` **从来没进过预载清单**
⇒ 拿到 null（`godot.log`：`[WARN] Asset not cached: res://CharacterBosses/images/intents/sourceless_attack_3.png`）
⇒ `_intentSprite.Texture` 为空 ⇒ **图标空白、数字孤立**；两条各 4 点的意图挨一起就成了 `44`。

**修法**：`Patches\BossCombatPreloadPatch.cs` 的 `BossPreloadAssets.For`（`PreloadManager.GetCombatAssetPaths` 后置）
里 `AddOne(paths, "res://CharacterBosses/images/intents/sourceless_attack_N.png")` × 5。

**实机**（v0.2.1432，`fight REGENT_STAR_BOSS_ENCOUNTER`）：
- 图标恢复（原版剑 + 左下灰墓碑玫瑰 + 红斜杠），数字回位、字体正常 —— 截图 `.tmp\shots\v37_icon.png`；
- `godot.log` 里 `sourceless_attack_*` 的 `Asset not cached` **0 条**（剩 52 条全是原版自己的
  `enchantments/*.png` / `card.tscn` / `dev_console.tscn` 之类，与本模组无关）。

# 状态（2026-12-19，v0.2.1430 / 1431 —— 图的两处补齐：弹幕齐射段数 + 进阶/恐惧档位）

用户 2026-12-19：「有 boss 恐惧模式下和普通模式下的意图是不一样的，进阶间的也不完全一样，可能需要分成几个档」。

**根因**：`CharBossMonster.PrepareTurn` 造手牌时用的升级集是
`script.UpgradeSetFor(script.CycleAt(回合号))`（循环升级）**+ `AscensionUpgradeTypes()`**（进阶升级，
**恐惧模式下还含 `DreadUpgrades`**）+ `PersistentlyUpgradedTypes()`（常驻升级），
而 `IntentGraphCompat` 里只看剧本牌自己的 `sc.Upgraded` ⇒ 进阶 / 恐惧带来的数值差一个都没体现。
（剧本本体已经按档位取过：`def.ScriptForAct(act)` → `ActiveVariant(act)?.Script ?? ScriptByAct`。）

**改法**（v0.2.1431）：`Aggregate` 里每回合按同一个公式算一份 `upgradesThisTurn`，
回合作 `sc.Card` 命中就 `card.UpgradeInternal()`。
`PersistentlyUpgradedTypes()` 是 protected 取不到（少这一项只影响「能量汲取」那种跨回合常驻升级）。

**实机对照**（状态机，进阶 10，同一场）：
- 改前（v0.2.1429）：`T2=[StatusCard 2,Attack 4×3,Buff,Defend,Attack 3]`
- 改后（v0.2.1431）：`T2=[StatusCard 2,Attack 5×3,Buff,Defend,Attack 3]`
（污秽攻击按进阶升级后 4 → 5，走了升级集）

**v0.2.1430**：弹幕齐射 `Barrage` 段数 = 充能球数（原版 `CalculatedHits` 读**真实球列**）⇒
`Aggregate` 里按 `模拟球数 − 此刻球数` 补进 `extraHits`。⚠ 只补正差；球被激发变少时仍会高估。

# 状态（2026-12-19，v0.2.1427 + v0.2.1428 —— 意图状态机图接上规划器上下文）

- **v0.2.1427**：`Aggregate` 加 `turnIndex`；**当前回合**（`turnIndex == boss.TurnNumber - 1`）直接用
  `boss.Plan` 里每个 `PlannedPlay.Intents` —— 那已经是带全套「本回合累计」上下文的意图
  （临时集中 / 临时力量 / 冰雹风暴 / 雷霆 / 弹幕齐射段数 / 开信刀 / 烟囱）；
  用 exact 的那张牌**不再** `BossOrbSim.AppendIntents`（否则球伤双份），但 `Predict` 照跑（算球被动要用）。
  **其余回合仍是近似**（没有对应的 `PlayerCombatState`）。
  另：`IconSpec` 加 `ImagePath`，无来源攻势的那一格填 `Icon.ImageResourcePath` + `MoveDetailType=Power`
  ⇒ `NIntentGraphCanvas.TryDrawDetailedIconIntent` 会照它画**我们自己的图标**（已实机看到）。
- **v0.2.1428**：每回合补上**冰雹风暴**那一下（`HailstormPower.Amount`，且 `orbSim.RemainingOrbs` 里有冰球）。
- 顺手澄清：图上每回合那个 `⚔3` **不是 bug** —— 是**闪电球被动**（状态机带破损核心），
  素剑无徽章，符合「闪电/暗黑球用普通攻势意图」。日志：`牌底下挂全体伤害：HOLOGRAM → 5 点（开信刀）`
  （开信刀是 5，不是那个 3）。

## 「段数取决于状态」的牌普查（2026-12-19 做完，只读）

`BossIntentBuilder` 里所有按状态算段数的分支：

| 牌 | 段数来源 | 规划器传的参数 | 图上（非当前回合） |
|---|---|---|---|
| 散射炮 `FLAK_CANNON` | 她牌堆里状态牌张数 | `pendingStatusCards` | ✅ 已在 `Aggregate` 里累计 |
| 辐射 `RADIATE` | 本回合获得过的辉星数 | `starHits` | ❌ |
| 亡魂牵引 `PULL_FROM_BELOW` | 本场打出的虚无牌数 | `etherealBefore` | ❌ |
| 猛晃 `RATTLE` | 1 + 本回合奥斯提攻击次数 | `extraHits`（内部也会数 `Plan`） | 部分（内部数 Plan，非当前回合 Plan 空） |
| 根除 / 暴风雨等 X 费 | X＝本回合花掉/剩余能量 | `xHits` | ❌ |
| 碰撞连击 `WATCHER_BOWLING_BASH` | 真人玩家数 | 在 `IntentsFor` 里自己算 | ✅（不依赖上下文） |
| （某张）`hits = 1 + 这会杀死的玩家方单位数` | 场面 | 内部算 | ✅ |

**结论**：要让非当前回合也准，就得把 `extraHits` / `xHits` / `starHits` / `etherealBefore`
这几个累计量照 `BossScriptPlanner` 的写法补进 `Aggregate`（`Aggregate` 已经抄了
`smStackThisTurn` / `statusesThisTurn` / `skillsThisTurn` 三份，照着加即可）。

## ✅ v0.2.1429：非当前回合的累计量已补（三份）

`Aggregate` 现在多抄了三份规划器的「本回合累计」（照 `BossScriptPlanner.Plan` 的写法）：
`etherealPlanned`（虚无牌数 → `etherealBefore`，亡魂牵引的段数）、`starsGainedThisTurn`（本回合获得的辉星
→ `starHits`，辐射的段数，判据 `entry=="RADIATE"`）、`xHits`（X 费牌 → `xHits`，用 `turn.Energy` 逐张扣减估 X）。
实机（`fight REGENT_STAR_BOSS_ENCOUNTER`）：
`意图状态机图（REGENT_BOSS#2）：8 个回合 —— T1=[Buff,Attack 4,Attack 6×2,Attack 4] … T4=[Buff,Attack 7×7] … T8=[Attack 7×7,Defend,Buff]`
（星尘/辐射那种「段数 = 辉星」现在有数了）；`godot.log` 只有一直存在的两类旧错（`Property set method not found`
= STS2_MCP、`Invalid Task ID` = Godot 线程池），本改动无新增错误。

**仍未做的（可选项）**：
- `extraHits` 的其余组成（刀系 `pendingBladeHits` / `HelixExtraHits` / 猛晃的 `ostyAttacksThisTurn`）还没抄 ——
  那几张牌在非当前回合仍按 1 段画；X 费的 X 是用 `turn.Energy` 逐张扣减**估**的（规划器用的是真实 `cost`）。
- **弹幕齐射**（用户点名的那张）：`grep BARRAGE|Barrage` 在 `BossIntentBuilder` / `BossOrbSim` 里**一处都没有**
  ⇒ 它的段数是原版 `CalculatedHits` 乘子自己读 **真实球队列**算的，`BossOrbSim` 的模拟没参与
  ⇒ 非当前回合拿到的是「此刻场上球数」。要修得给这张牌显式递段数（用 `extraHits` 传
  「模拟球数 − 真实球数」的差，或者照散射炮那样单独覆盖 `hits`）。**当前回合是对的**（走 `boss.Plan`）。

## 还没做（下一轮照着抄就行，行号已核）

把 `Aggregate` 里缺的四个累计量按 `BossScriptPlanner.Plan` 的写法补上（都在那一个循环里）：

| 累计量 | 规划器里的位置 | 怎么累 |
|---|---|---|
| `etherealPlanned` | 声明 `:288`、使用 `:763`、自增 `:865-871` | 本回合打到虚无牌就 `++`，传给 `etherealBefore`（亡魂牵引用） |
| `xHits` | `:653` `XHitBonus(card, cost)`、`:726` 传 `extraHits` | X 费牌的本回合段数加成 |
| `starsGainedThisTurn` | 自增 `:1005` | 传给 `starHits`（辐射用） |
| `extraHits` 的其余组成 | `:726-728`（`pendingBladeHits` / `HelixExtraHits` / `RATTLE` 的 `ostyAttacksThisTurn`） | 逐条抄 |

`Aggregate` 已经抄了 `smStackThisTurn` / `statusesThisTurn` / `skillsThisTurn` 三份，加这四份是同一套写法。
另外：**非当前回合**的冰雹风暴 / 雷霆还要再确认一遍（雷霆在 `BossOrbSim.AppendIntents` 里，
`sourceless`/普通两条路都走它，非当前回合应该有；冰雹风暴 v0.2.1428 已经按「有冰球就加」每回合都有了）。


# ⏳ 待办（2026-12-19，用户看图提的 **5 条意图状态机图** 问题，**还没动手**）

用户原话（逐条）：

> 意图似乎没考虑**冰雹风暴、雷霆**这些条件攻击能力的伤害
> 没有考虑**弹幕齐射的段数**（这个其实类似散射炮。你看看是不是还有这种情况的牌？）
> 没有考虑**君王之剑铸造**的数值
> 似乎没有考虑（临时）**集中**对充能球伤害的增加
> 让这里的**不能被随从承担的无来源伤害用那个对应的图标**（还是说这一类攻势你还没写进去？）

**随后补的规则（重要，照这个做）**：
> 集中**只算临时集中**的加成，**不算永久集中**的（原版怪物的意图状态机也不会提前计算力量）。
> 其它 boss 也**只计算临时力量**、不算永久力量。**铸造也不计**。

## 根因（已定位，不用再查）

`IntentGraphCompat.Aggregate` 里每张牌只调
`BossIntentBuilder.IntentsFor(card, target, 0, 0, smokePerHit:…, smokeHits:…, letterOpenerHit:…, pendingStatusCards:…)`
—— **规划器 `BossScriptPlanner.Plan` 那 20 多个「本回合累计」参数一个都没传**
（`extraDamage` / `extraHits` / `xHits` / `bodySlamBlock` / `strengthBonus` / `playsBeforeThisTurn` /
`shivOverride` / `etherealBefore` / `starHits` / `serpentDamage` / `playCount` / `discardsThisTurn` /
`minionSummon` / `stanceMul` / `pendingMarks`）。冰雹风暴 / 雷霆 / 弹幕齐射段数 / 君主之剑铸造 / 临时集中
全部落在这些参数或 `BossOrbSim` 的 `_focus` 上 ⇒ 图上都没算。

## 怎么改（建议）

- 要么把规划器那几个累计量**照抄一份**到 `Aggregate`（工作量大但自洽）；
- 要么**直接复用规划器**：`BossScriptPlanner.Plan(boss, pcs, scriptedTurn, turnNumber)` 返回的
  `PlannedPlay.Intents` **已经是算好全套上下文的每张牌意图** —— 但那需要对应那一回合的 `PlayerCombatState`
  （当前回合有、其它回合没有），所以「当前回合用真 Plan、其余回合用近似」是折中方案。
- 第 5 条（图标）**独立好做**：`Icon` 模型自带 `ImageResourcePath` + `MoveDetailType`，
  而 `NIntentGraphCanvas.TryDrawDetailedIconIntent` 会优先按它画图 ⇒ 给「无来源攻势」的 spec 填上
  `res://CharacterBosses/images/intents/sourceless_attack_N.png` 即可（按伤害取档）。
  现在 `IconSpec` 只有 `Type/Value/Times/ValueText/TimesText`，加个 `ImagePath` 字段就行；
  但注意 `Aggregate` 目前是**从 `AbstractIntent` 反推 IntentType**，要判「这条是不是无来源攻势」
  得看 `it is SourcelessAttackIntent || it is SourcelessMultiAttackIntent`（或 `BossIntentAoE.TryGet`）。

**已实现的部分**（这一轮做了的）：充能球**激发**（v0.2.1425）与**被动**（v0.2.1426）已经进图；
玻璃球=无来源攻势 / 闪电·暗黑球=普通攻势 已分家。

# 状态（2026-12-19，v0.2.1426 —— 意图状态机图补**球被动** + 面板不再超屏 + 球意图分家）

用户 2026-12-19 两条（附图）：
1. **面板下面超出屏幕** → 回合被排太多行。`MaxRowWidth` 10.5 → **16 格（1280 px）**，色谱机 13 回合现在 3 行放完。
2. **「没显示这 4 点」+ 球意图要分家**：
   - 那 4 点是**回合结束的充能球被动**（不在任何一张牌下面，原版画在「独立意图」行）；
     现在 `IntentGraphCompat.Aggregate` 里用 `BossOrbSim.RemainingOrbs`（新加的 internal 属性）
     按球种把被动合计补成**每回合最后那一两个图标**（玻璃球一群、闪电球一个）。
   - **图标口径（用户原话）**：「电球的激发与被动和黑球的激发都应该是使用**正常的攻势意图**」
     —— 因为它们已被改成**优先索敌奥斯提 / 瓦皮**，**能**被随从承担，不该挂「不能被随从承担」的徽章；
     而 **玻璃球仍是无来源攻势**（用户随后纠正：「玻璃球确实用无来源，只有电球和黑球是例外」）。
     ⇒ `BossHandPanel.Extra.BuildIntentRow`：`充能球被动（单体）`（闪电球）→ `RawAttackIntent`；
     `充能球被动（群体）`（玻璃球）→ `SourcelessAttack`。`BossOrbSim` 里玻璃球走 `SourcelessHits` 保持不动。

# 状态（2026-12-19，v0.2.1425 —— 意图状态机图补上**充能球**的伤害）

用户 2026-12-19：「故障机器人 boss 的意图中没有包含充能球的伤害」。
根因：**球伤那一段根本不在 `BossIntentBuilder.IntentsFor` 里** —— 激发 / 生成球是
`BossScriptPlanner` 用 `BossOrbSim` 逐张牌 `Predict` 再 `BossOrbSim.AppendIntents(intents, evoke, …)`
追加的，而状态机图只调 `IntentsFor` ⇒ 图上只剩守势 / 强化（闪电球那 9 点整个没有）。
修法：`IntentGraphCompat.Aggregate` 里照规划器同一套，**每回合一份 `BossOrbSim`**
（`new BossOrbSim(boss.Creature, boss.Shadow.PlayerCombatState.OrbQueue)`），按剧本顺序 `Predict` + `AppendIntents`
（X 费牌用 `turn.Energy` 兜底）。实机（彩虹机 T1）：图上从 `🛡 ⬆` 变成 **`🛡 ⬆ ⚔9`**。

⚠ 仍**不在**图里的：**充能球被动**（回合结束那笔）—— 它不在任何一张牌底下，原版是画在手牌栏的
「独立意图」行；要进图得另加（每回合一次，挂在第一格或单独一格）。

# 状态（2026-12-19，v0.2.1422~1424 —— 意图状态机**标签**三条修正）

用户 2026-12-19 看图提的三条（都是 `IntentGraphCompat.BuildLabelLines` 的事）：

1. **「有的卡牌写了 2 遍」** → 备注与卡表重复。改成：备注若在讲牌（**模糊**匹配：全名比不中就按**两字窗口**比，
   「握手+暗秽」要能认出「握握手」「暗秽爬行+」）⇒ **不再追加**卡表。
2. **「只应该写会被打出的卡牌」/「我希望都是完整名字」** →
   · 新增 `WillBePlayed(sc)`：排掉 `HoldInstead` / `DiscardInstead*` / `Burned` / `DisplayOnly && !AutoPlayed`；
   · 备注若只是**卡名简写** ⇒ **整条换成完整卡名表**（「握手+暗秽」→「握握手、握握双手+、暗秽爬行+」）；
     备注若是**效果说明**（状态机第 6 回合「洗牌：大～抱抱…」）⇒ 保留备注、另起一行补完整卡名；备注空 ⇒ 直接卡名。
3. **「为什么有受伤」** → 「受伤」（`Injury`）是**打不出来的牌**（`CardKeyword.Unplayable`），
   剧本里就是拿它充当「这一手有一张不出」 ⇒ `WillBePlayed` 再排掉 Unplayable
   （判据沿用 `BossScriptPlanner` / `BossPlanner` 的 `card.Keywords.Contains(CardKeyword.Unplayable)`）。

⚠⚠ **同轮踩雷（已修，但要记住）**：我用 PowerShell 的
`(Get-Content x -Raw) -replace ... | Set-Content x -Encoding UTF8` 改版本号，把
**`src\CharacterBosses.json`（含中文 name/author/description）写成了乱码**，而且是从 v0.2.1418 就开始坏、
一路提交到 v0.2.1421（游戏里模组名会显示成「鐜╁瑙掕壊Boss」）。`BuildInfo.cs` 也被同样写坏过一次（掉行+乱码）。
已从 `git show 72506e0`（v0.2.1416 那份）恢复清单原文 + 用 `edit`/`write` 工具重写，
`BuildInfo.cs` 直接 `git checkout` 回来再 edit。**改版本号一律只用 `edit` 工具**，别碰 PowerShell 字符串替换。

# 状态（2026-12-19，v0.2.1421 —— ②③ 收尾 + ④屏幕闪烁**

**②「所有人」**（v0.2.1419）与**③罗汉手 4 点**（v0.2.1420）见下面各自的节。

**④ 屏幕闪烁** —— 交接报告列的四条嫌疑逐条查：
1. `SourcelessAttackIntent.GetTexture` 每帧 `Image` 像素合成 → **已随 v0.2.1410 回滚彻底消失**
   （现在 `GetTexture` 只查一次静态 72×72 PNG，图标本体走 `IntentAnimData` 注册的动画帧，缓存住）；
2. `BossHandPanel.Extra.BuildIntentRow` 每帧 `Logger.Log` → 实测**没有**每帧刷：`mod_log.txt` 按秒统计，
   最高的一秒 220 行是开战那一下，之后 37~80 行/秒，无持续刷屏；
3. `BossFrameTickPatch` 每帧 `PublishVanillaIntents` → 原版意图条本来就被 `HideVanillaBossIntentPatch` 隐藏，
   重建看不见；我们自己的帧回调耗时 **avg=0.013ms / max=0.032ms**（`帧回调耗时(每120帧)` 原文），不是瓶颈；
4. `IntentGraphCompat` 每帧反射 → 建图只在**悬停那一刻**跑一次（`Finished generating intent graph … in 17 ms`）。
5. **另有一处是我 v0.2.1414 自己引入的**：`KeepPanelOnTop()` 原来**每帧**给面板 `ZIndex = 4096` + `MoveToFront()`
   ⇒ 每帧改一次节点顺序/属性 = 每帧标脏重绘。v0.2.1421 改成**只在真的需要时动**
   （`if (ci.ZIndex != 4096)` / `if (p.GetIndex() != parent.GetChildCount() - 1)`）。

保留项复核（v0.2.1421 启动日志原文，全在）：
`意图状态机（Intent Graph）兼容：已挂上 4 个入口`（2 个建图 + `HostCreate` + `DrawGlow`）/
`「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置` / `群蛇形态：已挂 1 个状态机` /
`暗黑充能球：已挂 1 个 Evoke 状态机` / `薄荷尖塔兼容` / `随机数预测兼容` / `AI 顾问词表别名 42 条` / `AI 顾问目标过滤`。

⚠ **闪烁这一条我只能说「已知的每帧来源全部消除」，没法替你确认手感** —— 如果你实机还看到闪，
告诉我具体场景（哪个 Boss、什么时候、闪的是哪一块），我照着日志再查。

# 状态（2026-12-19，v0.2.1420 —— ③罗汉手伤害预览「被低估 4 点」已定位并修）

**根因**：预览是在**玩家回合**里算的 —— 那时「啊木乃伊啊木乃伊」**还没打出去** ⇒ 她身上根本还没有
`MummyPower` ⇒ `NinjaPreviewBonus.LiveBlockBase` 里读「她此刻的 MummyPower」恒为 **0** ⇒ 正好少 **4** 点
（`MummyPower` 的基数就是 4）。

**修法**（`Core\NinjaPreviewBonus.cs`）：此刻没有 `MummyPower` 就按**计划里排在这张牌前面**的
「啊木乃伊啊木乃伊」补上（新助手 `PendingMummyBlock`，走 `boss.Plan`，和 `PendingStrengthDoubling` /
`PendingVulnerable` 同一套口径；已经打出去之后 `Plan` 里不再有它、而 power 已上身 ⇒ 两条路互斥不双算）。
顺带把诊断拆细：新增 `罗汉手预览合计 N：计划先给 X + 忍术 B+敏捷 D + 木乃伊 M（她此刻 MummyPower = P）`。

实机（v0.2.1420，手忍第 2 回合，`fight NINJA_HAND_BOSS_ENCOUNTER`）：
```
[CharBoss] 罗汉手基数：计划先给 0 + 此刻格挡 18（玩家回合，回合开始会清空 ⇒ 不计入）+ 忍术/木乃伊 = 合计 0
[CharBoss] 罗汉手预览合计 14：计划先给 0 + 忍术 9+敏捷 1 + 木乃伊 4（她此刻 MummyPower = 0）
```
⇒ 木乃伊 **4** 现在是算进去的（修之前那一段是 0）；牌上显示的伤害是 **⚔15**（14 + 力量 1），
和「以前少 4」对得上。

**还没做**：④屏幕闪烁。

# 状态（2026-12-19，v0.2.1419 —— ②「所有人」按单体/群体 判定，**白名单式**重做）

原版 `intents.ATTACK.description` 里的 `{IsMultiplayer:所有人|}` 由 `AbstractIntent.GetIntentDescription` 填成
`RunState.Players.Count > 1` ⇒「所有人」是**按人数**说的，跟单体/群体无关。用户 2026-12-18 要求按单体/群体。

**v0.2.1410 那份为什么失败**：把 `IsAoE(card) || aoeFromCaller` **无差别**标上去 ⇒ 罗汉手这类单体也写成「所有人」。

**这一版（`Core\BossIntentAoE.cs`，新文件）改成白名单 + `bool?` 三态**：
- `IAllTargetsIntent.HitsAllTargets`（`bool?`，`null` = **不接管**）+ 对没有该接口的原版意图类用
  `ConditionalWeakTable<AbstractIntent, Flag>` 打标；
- `FromTargetType(TargetType)`：`AllEnemies` ⇒ **true**；`AnyEnemy` / `RandomEnemy` ⇒ **false**；
  `Self / AnyAlly / AllAllies / Osty / None / TargetedNoCreature` ⇒ **null（不猜，交回原版）**；
- 挂 `AttackIntent.GetIntentDescription` 的**后置**（`typeof(...).GetMethod("GetIntentDescription", …, new[]{IEnumerable<Creature>, Creature}, null)`
  —— 写死参数类型，避免重载歧义）：`TryGet` 命中才 `__result.Add("IsMultiplayer", all)`；
- **已定的标记不覆盖**（例如「强撑」自己是 `Self`，但挂在它底下的烟囱 5×2 是我们标了 true 的「无来源攻势」）；
- 打标点：`BossIntentBuilder.IntentsFor` **末尾**（按 `card.TargetType`，只给 `AttackIntent` 打）+ 我们的
  「无来源攻势」在构造时自带（`aoe:` 参数）。

实机（v0.2.1419，单人局，易伤战第 2 回合）：
- 日志：`[CharBoss] 「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置（白名单 …）`
- `⚔3×4`（**焚烧**，`TargetType.AllEnemies`）悬停 → 「这个敌人将要攻击**所有人**造成3点伤害4次。」✓（单人局也显示）
- `⚔12×2`（**拆卸**，`TargetType.AnyEnemy`）悬停 → 「这个敌人将要攻击造成12点伤害2次。」✓（**没有**「所有人」）

**还没做**：③罗汉手预览少 4 点、④屏幕闪烁。

# 状态（2026-12-19，v0.2.1418 —— 无来源攻势新意图**铺开到各处**）

v0.2.1417 只接了烟囱一处；这一版把其余无来源伤害全换过来（**闪电球 / 暗黑球保持 `RawAttackIntent` 没动**）：

| 位置 | 改法（aoe = 描述里要不要出现「所有人」） |
|---|---|
| `BossIntentBuilder` 烟囱（`smokePerHit/smokeHits`） | `SourcelessAttack.Make(…, aoe: true)`（v0.2.1417 已接） |
| `BossIntentBuilder` 开信刀（`letterOpenerHit`） | aoe: true |
| `BossIntentBuilder` 点穴（`pressureDamage`） | aoe: true |
| `BossIntentBuilder` 灾厄层数（`doom`） | aoe: `groupDoom`（`DEATHBRINGER` 或 `IsAoE(card)` 才算全体） |
| `BossIntentBuilder` 群蛇形态（`serpent`） | aoe: **false**（只打她锁定的那位） |
| `BossIntentBuilder` 卡戎之灰（`ashes`） | aoe: true |
| `BossIntentBuilder` 遗忘之魂（`soul`） | aoe: **false** |
| `BossIntentBuilder` 黑洞（`blackHole`） | aoe: true |
| `BossIntentBuilder` 速行者（`perDraw×drawCount`） | aoe: true |
| `BossIntentBuilder` 艾伦·沃克（`AlanWalkerExtra`） | aoe: **false** |
| `BossOrbSim` **玻璃球**（无索敌）| 新增 `Result.SourcelessHits` + `AddSourcelessDamage`，`AppendIntents` 里单独走新意图，aoe: true；**不吃 `randomAimElsewhere`** |
| `BossPotionRow.IntentFor` 火焰药水 / 爆裂安瓿 | aoe: `HitsAllPlayers(potion)`（只有爆裂安瓿是全体） |
| `BossHandPanel.Extra.BuildIntentRow` 独立意图那一排 | aoe 按白名单：**只有**「招架盾」「（单体）」算单体，其余全体 |
| `CharBossMonster.Turn.PublishVanillaIntents` 无来源合计 | 新意图（`IntentType` 仍 `Attack`，第三方照读），aoe: true |

**全体/单体是照反编译定的**（不是猜的）：
`TheBombPower` → `CombatState.HittableEnemies`（全体）、`MrStrugglesPower` 同理、
`ParryingShield.AfterSideTurnEnd` → `Rng.CombatTargets.NextItem(HittableEnemies)`（**单体**）。

实机验证（v0.2.1418）：
- 状态机第 1 回合：意图排 `⬆ ⚔5×2 📄2 ⬇ 🛡 ⚔4` —— **`⚔5×2`（烟囱）和 `⚔4`（开信刀）都带上了徽章**，
  分档正确（5 点=第二档波浪刀、4 点=第一档匕首）；
- 彩虹机第 1 回合：`🛡 ⬆ ⬆ ⚔9` —— **`⚔9`（闪电球）仍是原版素剑，没有徽章**（用户要求保持不变）；
- `godot.log` 无新增 ERROR（3 条全是 STS2_MCP / 「Invalid Task ID」，mod_log 里是那几个没装对应 mod 的旧「补丁类挂载失败」）。

**还没做**：②「所有人」按单体/群体（**只对原版攻击意图那一条**，白名单式）、③罗汉手预览少 4 点、④屏幕闪烁。

# 状态（2026-12-19，v0.2.1417 —— **重做「无来源攻势」新意图**：只接了烟囱一处，先验证）

用户 2026-12-19 立长任务：「做新意图四项，一直做，直到做完」；新意图要点：
**属于攻势的一种（名字显示为攻势）、描述不同、图标 = 原版攻势图标（按伤害分档）+ 左下角原版「为你而死」buff 图标 + 一道红斜杠；用原版素材，不要自己造。**

## 这一版做对的几件事（每条都有实机截图）

- **素材全部原版**：`.recon\dump_intent_art.gd`（Godot headless + `load_resource_pack`）从游戏 PCK 里导出
  `res://images/packed/intents/attack/intent_attack_1..5.png`（144×144）与 `power_atlas` 里
  `die_for_you_power` 那一格（60×64，`.tres` 的 region 是 `Rect2(568, 925, 60, 64)`——`.recon\project` 里那份
  `Rect2(504,1387,60,64)` 是旧版本的，**别用**）。
  `.tmp\make-sourceless-icons.ps1` 离线拼 5 档（**纯 ASCII，不能写中文注释**，PS 5.1 会按 ANSI 解码把脚本搞炸），
  `tools\art\register-intent-icon.ps1` 导入 + 往 `pck_extras.txt` 追加 15 行 ⇒ `res://CharacterBosses/images/intents/sourceless_attack_{1..5}.png`。
- **⚠ 图标尺寸是 72×72 不是 144**：`NIntent` 的 `_intentSprite` 是 `Sprite2D` **原尺寸贴图**；
  `packed/intents` 那套 144 是给 IntentGraph 用的（它自己缩到 72）。第一版直接丢 144 ⇒ 比旁边图标大一倍。
- **⚠ 真正决定图标的不是 `GetTexture`**：反编译 `NIntent.UpdateVisuals`：
  `_intentSprite.Texture = _animationFrames[num]`（帧来自 `IntentAnimData.GetAnimationFrame(GetAnimation(...), i)`），
  而 `_intentParticle.Texture = _intent.GetTexture(...)` **只喂给粒子**。
  ⇒ 必须**往 `IntentAnimData._data`（私有静态 Dictionary<string,InternalData>）里注册动画**
  （反射建 `InternalData`、把 `frames` 设成我们的 png），并让 `GetAnimation` 返回 `sourceless_attack_N`。
  日志：`无来源攻势意图：往 IntentAnimData 注册了 5 个动画（sourceless_attack_1..5 …）`。
- **继承 `RawAttackIntent` / `RawMultiAttackIntent`**（把它们从 `sealed` 改成 `internal class`），
  **只覆盖 `GetTexture` / `GetAnimation` / `GetIntentDescription`**；`IntentPrefix` 不动（仍 `ATTACK`）
  ⇒ 标题仍是原版「攻势」、数字标签/分档/动画链路照样走原版。
- 文案：`content\localization\*\intents.json` 只加 **`SOURCELESS_ATTACK.description`**（16 语言，
  复用 v0.2.1410 那批翻译，脚本 `.tmp\add-sourceless-desc-loc.py`；**title 不要**，标题用原版 `ATTACK.title`）。
- 实机（状态机第 1 回合）：意图排 `⬆ ⚔5×2 📄2 ⬇ 🛡`，`⚔5×2` 是**新图标**（原版剑 + 左下灰墓碑玫瑰 + 红斜杠），
  悬停提示：标题「**攻势**」+「这个敌人将要攻击**所有人**造成5点伤害2次的无来源伤害，该伤害不能由其它单位代替承担。」

**这一版只接了「烟囱」一处**（`BossIntentBuilder` 的 `smokePerHit/smokeHits` 分支 → `SourcelessAttack.Make(…, aoe: true)`）。
**下一批**：开信刀 / 卡戎之灰 / 遗忘之魂 / 黑洞 / 速行者 / 艾伦·沃克 / 点穴 / 灾厄层数 / 群蛇形态 / 玻璃球 / 药水 / 独立意图合计
（**闪电球与暗黑球保持 `RawAttackIntent`**）。然后才是「所有人」白名单、罗汉手 4 点、闪烁。

# 状态（2026-12-19，v0.2.1415 + v0.2.1416 —— 意图状态机面板：不截断 / 标签补卡名 / 散射炮段数 / 塞状态牌张数）

user 2026-12-19 又三条：

1. **「为什么有的写一半就省略号了」** → 是我自己在 `BuildLabelLines` 里加的 `MaxNoteChars = 24` 截断
   （原版 `DrawLabel` 本来就支持 `\n` 多行）。**已去掉上限**，长备注全部折行显示
   （T4 现在完整读作「4. 超频、内核加速、全息影像（捞散射炮）、散射炮、防御、防御（没费）」）。
2. **「这怎么只有煤灰，牌呢？」** → 标签以前只在 `Note` 为空时才用卡名兜底；第 6 回合备注写的是
   「洗牌：大～抱抱将一张煤灰…」，不含卡名 ⇒ 只剩煤灰。现在 **一律把这一回合的卡名补进去**，
   备注里已经点过名的不重复加（`NoteCoversCards`）⇒ T6 现在多一行 `污秽攻击、强撑、防御`。
3. **「散射跑的段数好像不对」** → 根因：`ResolveCard` 用 `canonical.ToMutable()` 出来的副本**没有 Owner**，
   而 `BossIntentBuilder` 里散射炮的段数 =
   `CountOwnStatusCards(card.Owner?.Creature?.Monster as CharBossMonster) + pendingStatusCards`
   ⇒ 第一项恒为 0 ⇒ 少算她牌堆里本来就在的状态牌。
   **修法**：给副本挂上 `probe.Owner = boss.Shadow`。日志实证：
   `散射炮：她牌堆里 4 张状态牌 ⇒ 意图段数 1 → 4`、`…5 张状态牌 ⇒ 1 → 5`；图上 T1 变成 `⚔8×4`。
   **顺带**：Owner 一挂上，「塞状态牌」的图标也回来了（T1 现在有 `2 📄`），
   并把张数改成优先读意图自带的 `StatusIntent.CardCount`（以前读 `DynamicVars["Cards"]` 取不到就按 1 张）。

实机（v0.2.1416）：
`意图状态机图（DEFECT_BOSS#2）：9 个回合 —— T1=[StatusCard 2,Buff,Defend,Attack 5×2,Attack 8×4] T2=[StatusCard 2,Attack 4×3,Buff,Defend] … T9=[StatusCard 3,Buff,Defend,Attack 5,Attack 8×5]`

**⚠ 仍未做**：新意图「无来源攻势」重做、「所有人」白名单、罗汉手被低估 4 点、屏幕闪烁。

---
# 状态（2026-12-19，v0.2.1414 —— 意图状态机面板收尾：标签左对齐 / 第 1 回合卡名 / 当前回合高亮闪烁）

user 2026-12-19 又三条（截图逐条复现）：
1. **最左侧卡名超出框外 / 把框搞大一点** → 根因是 `MakeLabel` 的 `Align` 我写了 `"center"`：
   原版 `DrawLabel` 里 `Align != "left"` 会用 `labelFont.GetStringSize(**整段含 \n 的 text**)` 的一半去左移**每一行**，
   多行时那个宽度不是本行宽 ⇒ 最左一列被推出框外。改成 `Align = "left"`（文本块居中我们按
   `labelX = X + (W − 标签宽)/2` 自己算好了），框宽也随之够用。
2. **第 1 回合的卡名没显示** → 状态机剧本第 1 回合是 `Turn("", 1, …)`（`Note` 为空），标签只剩 `T1`。
   新增 `NoteFromCards(turn)`：`Note` 为空时用这一回合的**卡名**兜底（升级加 `+`）⇒ 现在读作
   `T1 / 烟囱、强撑、散射炮`。
3. **当前回合的意图要闪烁**（意图状态机原本的功能）→ 原版 `NIntentGraphCanvas.DrawGlow` 是拿
   `StateLogPatches.FullStateLog` 里的 `state.Id` 去比 `Move.Ids`，**恰好匹配一个**才画光晕
   （透明度 `0.3+0.4·sin(t)` ⇒ 看着就是闪）。我们的怪物状态机只有 `BossThinkState` + 空 `PlayState`，
   永远匹配不上。现在**前缀接管** `DrawGlow`：按 `boss.TurnNumber`（玩家回合里它已等于「即将到来的那一回合」）
   算出当前回合的 `Move.Id`（`TurnLabel`），调它自己的 `DrawMoveGlow` 画那一格。
   `__args` 取参、`Monster` 属性不是 `CharBossMonster` 就 `return true` 交回原版。

实机（v0.2.1414，`fight DEFECT_STATUS_BOSS_ENCOUNTER`）：面板 T1 那格带光晕在闪，
标签 `x+1 / 7. 电击、高速脱离、防御` 完整落在框内，T1 有卡名。

**⚠ 仍未做**：新意图「无来源攻势」重做、「所有人」白名单、罗汉手被低估 4 点、屏幕闪烁。


**v0.2.1410 的新意图 +「所有人」判定已经整体回滚**（见下面 v0.2.1412 那一节）。
**意图状态机（Intent Graph 2）的面板这一版重做了**（见 v0.2.1413 那节）。
交接报告里的待办（**重做新意图 / 罗汉手 4 点 / 闪烁 / 「所有人」白名单**）**还没做**，照它逐条来。

---
# 状态（2026-12-19，v0.2.1413 —— 意图状态机面板：单位 / 箭头 / 折行 / 攻势与烟囱伤害 / 置顶）

## ✅ 本版（v0.2.1413，已装机，三目标 0 错误）

用户 2026-12-19 连环四条（每条都当场截图复现 + 修）：
「这箭头不对吧，并且怎么有的卡牌名字都溢出框外了，换多行显示？」→
「攻势呢？伤害呢？」→「没有显示烟囱的伤害」+「让玩家的鼠标移动到 boss 身上时，意图状态机的意图界面始终在最上层」。

### ① 箭头（反编译 `NIntentGraphCanvas.DrawArrow`）

**`Arrow.Path` 不是 (x,y) 成对，是「交替拐点」编码**：
`flag = path[0] == 0f`（true=先横，非 0=先竖）；`num=path[1], num2=path[2]` 是起点；
之后 `path[i]` **每轮只推进一个轴**，`flag = !flag; num = num4; num2 = num5;`
⇒ 编码 = `[非0哑元, X, Y, Y, X, Y, X, …]`；**末段的走向决定箭头尖**（0 上 / 1 右 / 2 下 / 3 左）。
我 v0.2.1412 按成对塞 ⇒ 它把 Y 当 X 乱连，画成满屏黄线。
现在 `AddArrowPath(x0, y0, rest[])` 按这个编码拼：同行 = `[x1, x1, y1, y1, x2]`（先一个 0 长竖段再横走）；
换行 = 落轨 → 横走 → 落进下一行；循环回边 = 底部一条**比换行轨更低**的轨（`RowGap` 0.45→0.8 才放得下两条轨，
否则回边箭头尖压在换行轨上，看着像换行线中途冒箭头）。

### ② 卡名溢框 → 折行

原版 `DrawLabel` **本来就按 `'\n'` 拆行**（行距 `fontSize + 2`），是我们没断行。
`BuildLabelLines`：第一行回合号（T1 / x / x+2），后面把备注按「10 个汉字一行」折（`MaxNoteChars=24` 再长就 `…`）。
另外**列宽估算**得比实际大：原版那套 `kreon_bold_glyph_space_one` 像素字体，字号 15 实测中文约 16.5px/字，
按 15 估会把相邻两列的卡名叠在一起 ⇒ 现在按 20 / 11 px 估（`TextWidthCells`），`BlockGap` 0.35→0.5、`MaxRowWidth` 9→10.5。

### ③ 「攻势呢？伤害呢？」—— 根因是**拿 canonical（原版模型）牌去算意图**

实机日志（加了一行诊断后拿到）：

```
[CharBoss] 意图状态机图：FLAK_CANNON 造意图抛异常 —— CanonicalModelException: Canonical model of type MegaCrit.Sts2.Core.Models.Cards.FlakCannon used in incorrect place.
[CharBoss] 意图状态机图：GUNK_UP 造意图抛异常 —— … CanonicalModelException …
[CharBoss] 意图状态机图：ROCKET_PUNCH 造意图抛异常 —— … CanonicalModelException …
[CharBoss] 意图状态机图（DEFECT_BOSS#2）：9 个回合 —— T1=[Buff,Defend] T2=[Defend,Buff] …（一个 Attack 都没有）
```

`ResolveCard` 以前返回 `ModelDb.GetById<CardModel>(id)` 那个 **canonical 原型**；攻击牌 / 塞状态牌要读卡面
`DynamicVars`，一读就抛 `CanonicalModelException`，被 `catch` 吞掉 ⇒ 那一整张牌一个意图都产不出来
⇒ 图上只剩守势 / 强化 / 减益。改成 `canonical.ToMutable()`（和 `BossNextTurnPreview` 同一套：升级 / 伤害 / 格挡覆盖）。

### ④ 烟囱 / 开信刀 / 塞状态牌 的伤害

以前 `IntentsFor(card, target, 0, 0)` 把**所有累计参数都写死 0**。现在照 `BossScriptPlanner` 逐张牌累计同一套账：
`smStackThisTurn`（打过烟囱之后每张状态牌打多少）/ `StatusCardsGenerated(card)`（段数）/
`IsSkillForLetterOpener` + `LetterOpenerDamage`（开信刀）/ `pendingStatusCards`（塞状态牌）。
实机日志（修后）：

```
[CharBoss] 意图状态机图（DEFECT_BOSS#2）：9 个回合 —— T1=[Buff,Defend,Attack 5×2,Attack 8×2] T2=[Attack 4×3,Buff,Defend] T3=[Attack 13,Buff,Defend,Debuff] …
```

### ⑤ 面板始终在最上层

`IntentGraphHost.Create(NCreature)` 挂后置 → 从它那个私有静态 `availableIntentGraphs` 里把面板捞出来登记；
`TickInner` 每帧调 `IntentGraphCompat.KeepPanelOnTop()`：可见就 `ZIndex = 4096` + `MoveToFront()`。
（只在这些战斗内兄弟节点之间比较，**不是**我们自己的节点，不违反「我们的 UI 绝不抬 ZIndex」那条。）

**⚠ 这一版没做**：新意图「无来源攻势」重做、「所有人」白名单、罗汉手被低估 4 点、屏幕闪烁。

---
# 状态（2026-12-19，v0.2.1412 —— 回滚 v0.2.1410 + 修意图状态机面板被撑到 5 万像素）

## ✅ 本版（v0.2.1412，已装机，三目标 0 错误）

用户 2026-12-19 两条：①「先回滚到 v0.2.1408 那个干净基线，版本号提到 v0.2.1411，确认回滚后画面恢复」；
②「**意图状态机好像有问题，窗口特别大**」。

### ① 回滚（`git checkout 33dfd90 -- src content workshop`）

- `d9515e2`（v0.2.1410）的**全部**改动撤掉：删 `Core\SourcelessAttackIntent.cs`、`Core\BossIntentAoE.cs`；
  `RawAttackIntent` / `BossIntentBuilder` / `BossOrbSim` / `BossPotionRow` / `BossHandPanel.Extra` /
  `CharBossMonster.Turn` / 16 语言 `intents.json` 的 `INTENT_SOURCELESS_ATTACK.*` 全部回到 `33dfd90` 状态。
- 基线 = **v0.2.1408 的战斗行为 + v0.2.1409 的 `IntentGraphCompat.cs`**（那个只加了一个独立文件 + 一行安装调用）。
- 保留验证（实机 v0.2.1411 启动日志，全在）：
  `意图状态机（Intent Graph）兼容：已挂上 2 个入口…` /
  `群蛇形态：已挂 1 个状态机…` / `暗黑充能球：已挂 1 个 Evoke 状态机…` /
  `薄荷尖塔兼容：已给她血条上的「←N」补上…无来源伤害…` /
  `随机数预测兼容：已挂载…` / `AI 顾问（SpireAdvisor）词表别名：已挂载 42 条映射` /
  `AI 顾问（SpireAdvisor）目标过滤：已挂上…`。

### ② 意图状态机的面板「特别大」—— **单位填错，不是它自己的 bug，是我们 `IntentGraphCompat` 的锅**

反编译 `D:\SteamLibrary\steamapps\workshop\content\2868840\3747528152\intentgraph2core.dll` 拿到原文：

```csharp
// IntentGraph2.Scenes.NIntentGraph —— Graph 的 setter
CustomMinimumSize = new Vector2(80f * graph?.Width, 80f * graph?.Height) * graphScale;

// IntentGraph2.Scenes.NIntentGraphCanvas._Draw —— 图标 / 标签 / 箭头全按 80 像素一格算
DrawTextureRect(iconTexture, new Rect2(icon.X * 80f + 4f, icon.Y * 80f + 4f, 72f, 72f), …);
new Vector2(label.X * 80f, label.Y * 80f);
num6 = num2 * 80f - 5f;   // 箭头
```

⇒ **`Graph.Width/Height` 与所有 `Move/Icon/Label/Arrow` 的 X/Y 单位是「格」，1 格 = 80 px**，
原版 `IntentGraphGenerator.GetMoveWidth(iconCount) = iconCount + (iconCount-1) * (-0.33f)`（图标重叠 0.33 格）。

v0.2.1409 那版我们填的是**像素**（`NodeW = 130f`、`Width = 5*130+80 = 730`）⇒ 面板 = 80 × 730 = **58,400 px 宽**：
- 面板盖住整屏（用户截图里那块巨大的深色面板）；
- 它被塞进 `NCombatRoom.Instance.Ui` ⇒ 战斗 UI 布局一起被撑飞；
- `IntentGraphHost.OnIntentGraphPanelResized` 里 `Math.Clamp(num2 - Size.X/2f, 0f, viewportX - Size.X)`
  拿到负数上限 ⇒ `godot.log` 每帧刷 `System.ArgumentException: '0' cannot be greater than -56552`（1708 - 58400 ≈ -56692，对得上）。

**修法**（`src\Hooks\Core\IntentGraphCompat.cs`）：全部改回**格**——
`IconStep = 0.67f`（= 1 − 0.33）/ `BlockGap = 0.35f` / `RowStep = 1.5f` / `MaxRowWidth = 7f` /
标签放 `(x + 宽/2, y + 0.2)`、`Align="center"`、字号 15（= 原版 `AddMoveName` 写法）/ 箭头改折线（格坐标）；
`Width = maxX + 0.2`、`Height = maxY`。
实机 v0.2.1412 `godot.log`：`[INFO] [IntentGraph] Finished generating intent graph for monster: 故障机器人 in 17 ms.`，
**`cannot be greater than` 那条错误一条都没有了**（剩下的 2 条 ERROR 是 `STS2_MCP` 的 `NFastModeHoverTip` 反射 setter，与本模组无关）。

### ③ ⚠ 重要环境发现：这台机器 **150% DPI 缩放**，`.tmp\capture.ps1` 以前**只抓到左上角 2/3**

游戏 `settings.save`：`"fullscreen": true` + `"window_size": {"X": 2560, "Y": 1600}`，显示器物理 2560×1600，
但 PowerShell（DPI 不感知）看到的是 1707×1067。旧 `capture.ps1` 用缩放坐标 `GetWindowRect` +
`CopyFromScreen` ⇒ 抓到的永远是**左上角 1707×1067**，于是「看不见手牌、Boss 在屏幕外、玩家被放大」——
**全是截图假象**，游戏画面本身一直正常（2026-12-19 一度误判成「战斗画面坏了」）。
修法：脚本开头先 `SetProcessDPIAware()` + `SetThreadDpiAwarenessContext(PER_MONITOR_AWARE_V2)`，
现在 `window rect 0,0 2562x1600`，抓到的就是完整一屏。**以后所有截图/点击脚本都要带这两句。**
鼠标点击坐标同理要按物理像素算。

### 实机验证（v0.2.1412，控制台 `fight DEFECT_STATUS_BOSS_ENCOUNTER`，状态机 / 故障机器人 555 HP）

- 完整一屏：玩家 54/68、Boss 555/555、手牌 5 张（防御/打击/防御/进阶灾…/防御）、能量 3/3、
  「结束第2回合」、Boss 的 3 张牌 + 下面那一排意图 `⚔5×3 ⚔5 ⚔5 📄1 🛡 🛡 ⚔4` —— **没有错位、没有裸 BBCode**。
- MCP 第 1 回合的意图表：强化 / 守势 / **攻势 label=5×2** / 策略 2 / 牺牲 / 攻势 4 ⇒ **烟囱那 5×2 回来了**。

**⚠ 这一版没做（交给下一轮，照交接报告）**：新意图「无来源攻势」重做、「所有人」白名单、
罗汉手被低估 4 点、屏幕闪烁。**都还没碰。**

---
# 状态（2026-12-18，v0.2.1410 —— 新意图「无来源攻势」+ 「所有人」按 单体/群体 判定）

## ✅ 本版（v0.2.1410，**已装机**，三目标 0 错误）

用户 2026-12-18 需求（原文见 `docs\plans\sourceless-attack-intent.md` §1）：
> 新增一个意图，属于攻势的一种，包含除闪电和暗黑充能球外的所有无来源伤害（群蛇形态、炸弹等能力的伤害，
> 施加灾厄的层数）；图标 = 攻势图标 + 左下角「为你而死」+ 红斜杠（随伤害分档）；描述「这个敌人将要攻击（所有人）
> 造成 x 点伤害（y 次）的无来源伤害，该伤害不能由其它单位代替承担」；不会被眼部攻击判定为攻击、不吃力量/虚弱/易伤。
用户补充确认：**灾厄层数**直接当「无来源伤害」的数值填进新意图；`IntentType` **仍报 Attack**（「它本来就应该被算做即将收到的伤害」）。

**落地**：
- `src\Hooks\Core\SourcelessAttackIntent.cs`（新）：`SourcelessAttackIntent : AttackIntent, IAllTargetsIntent`
  文案键 `intents.INTENT_SOURCELESS_ATTACK.title/.description`；`GetTotalDamage/GetIntentLabel` 原样数字（不吃力量/虚弱/易伤）；
  `GetTexture` 运行时合成：基类攻势图标（按伤害取档）+「为你而死」(`DieForYouPower.Icon`) 缩 46% 贴左下 + 红斜杠；`ConditionalWeakTable` 缓存。
- `src\Hooks\Core\BossIntentAoE.cs`（新）：`IAllTargetsIntent.HitsAllTargets`（`bool?`，null = 不接管）+
  `AttackIntent.GetIntentDescription` **后置**把 `IsMultiplayer` 覆盖成「打不打所有人」（`LocString.AddObj` 对同名键是覆盖）+
  `BossIntentAoE.Mark(...)`（不覆盖已定的标记）。装在 `BuildInfo.LogOnce` 的「启动阶段 3/5」旁边。
- 12 处改用新意图：`BossIntentBuilder`（点穴/烟囱/开信刀/灾厄/群蛇形态/卡戎之灰/遗忘之魂/黑洞/速行者/艾伦·沃克）、
  `BossOrbSim`（**玻璃球**激发，`Result.SourcelessKeys` 记账）、`BossPotionRow.IntentFor`（火焰药水/爆裂安瓿）、
  `CharBossMonster.Turn.cs` 的「无来源合计」那一条、`BossHandPanel.Extra.BuildIntentRow`（独立意图那一排）。
  **闪电 / 暗黑充能球保持 `RawAttackIntent`**（它们已先索敌奥斯提 / 瓦皮）。
- 「所有人」判定：`IntentsFor` 末尾按 `IsAoE(card) || aoeFromCaller` 打标（群蛇形态/遗忘之魂/火焰药水/闪电球在构造时就定成单体）。
- 16 语言 `content\localization\*\intents.json` 已加两条键（脚本 `.tmp\add-sourceless-intent-loc.py`）。
- 版本 v0.2.1410；**115/113/111 各 0 错误**；`install-mod.bat` → `[verify] 3 份实现的版本串都是 v0.2.1410 OK`（已装机）。

**还没做 / 待验证**：
- 运行时未验证：新图标合成（`GetTexture`）、描述 `{IsAoE:…}`、以及 `AttackIntent.GetIntentDescription` 后置是否生效
  （看日志 `「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置`）。
- Intent Graph 片 2 仍未做（R8「给牌」意图 / R6 合并 / R7 按球种 / 图鉴分支）。

---

## ✅ 本版（v0.2.1409，**片 1：骨架 + 图标聚合；装机被"游戏在跑"挡住了**）

用户 2026-12-18（长规格，原文照录在 `docs\plans\intentgraph-compat.md` §1）：
「兼容一下意图状态机mod，让其能正常显示本模组boss的意图；每回合为1个意图…」共 4 条规则（R1–R11）。

**调研**（反编译 `intentgraph2core.dll` v1.8.1，全文见计划文档 §2）：
Intent Graph 的图是**读怪物招式状态机**画的（`MonsterModel.MoveStateMachine` → 每个 `MoveState` 的 `Move.Intents`）。
我们 `CharBossMonster.GenerateMoveStateMachine()` 只有 `BossThinkState` + 空的 `PlayState` ⇒ 它画出空壳（所以"显示不出来"）。
它的扩展点：① `IntentGraphGenerator.GenerateGraph` / `GenerateAndCacheGraphForCreature` 可挂后置直接换图；
② `IntentGraphMod.IntentDefinitions`（按**怪物类型全名**，我们同一角色多套设计没法用）；
③ 资源约定 `res://<modId>/intentgraph.json` + `localization/<lang>/intentgraph.json`（→ `IntentGraphStrings`，**R8 那条自定义描述走这里**）；
④ 模型 `Graph/Move/Icon/Arrow/Label` 都是 public record，可反射构造；⑤ 游戏 `IntentType` 枚举：Attack/Buff/Debuff/DebuffStrong/Defend/…/StatusCard/CardDebuff/DeathBlow/Unknown。

**片 1 落地**（新文件 `src/Hooks/Core/IntentGraphCompat.cs`，反射 + 无硬依赖）：
- `TryInstall()`（在 `BuildInfo.LogOnce` 的"启动阶段 3/5 兼容层探测"里调）：找 `IntentGraph2.Utils.GraphGenerator.IntentGraphGenerator`；
  没装打一行日志退出；装了给 `GenerateGraph(MonsterModel,…)` 与 `GenerateAndCacheGraphForCreature(Creature)` 挂**后置**（`ref object __result`）。
- `BuildGraph(CharBossMonster)`：跳过 `SILENT_GRAND_FINALE` / `NINJA_MU`（R11）；取 `Def.ScriptForAct(ActIndex)`；
  每回合一个 `Move`（网格 5 个一行）+ `Label`（回合号 + 剧本 Note）+ `Arrow`（顺序链 + 循环回边）→ `Graph{Width,Height,Moves,Arrows,Labels}`。
- `Aggregate(boss, turn)`：逐张牌跑 `BossIntentBuilder.IntentsFor(card, target, 0, 0)` 拿 `AbstractIntent` 列表再归并：
  攻击 → 每张一个（`Repeats` 当次数、`GetSingleDamage` 当数值，读不到退回卡面 `Damage` 变量）；
  `StatusCard` → **累加张数**（整回合一个图标，排最前）；其余按 `IntentType` **同类只留一个**（所以 Debuff 与 StatusCard 天然分开）。
- 版本 → **v0.2.1409**；三目标 115/113/111 各 **0 错误**。

**⚠ 没装上**：`install-mod.bat` 报
`[verify] ✗ 部署版本不一致（期望 v0.2.1409）：CharacterBosses.Impl115.dll.bin=v0.2.1408`
—— **游戏正开着**（pid 30124），copy 被文件占用；没有强关（用户可能在玩）。退出后重跑 `install-mod.bat` 即可。

**还没做的（片 2，见计划文档 §4）**：
- **R8 新意图「给牌」**（图标借 `StatusCard`、描述「这个敌人将会给你 x 张牌」）—— 需要 `res://CharacterBosses/localization/<lang>/intentgraph.json`（16 语言）
  并在 `IntentGraphStrings` 里配键；用到它的：华丽猎·华丽收场（小刀）、愤怒战·愤怒；
- **R6 无来源伤害**（群蛇形态 / 黑洞 合并、炸弹单独）与 **R7 充能球**（按球种分激发/被动）尚未接入 `Aggregate`；
- 图鉴（`inBestiary`）分支未接管；AI 型 Boss（没剧本的）未接管；
- **运行时未验证**（游戏开着 + Harmony 的 `ref object __result` 是否能兼容 `Graph?` 返回类型还需要实机日志确认：
  看 `意图状态机（Intent Graph）兼容：已挂上 N 个入口` 这行与有没有 Harmony 报错）。

---

# 状态（2026-12-18，v0.2.1408 —— 手忍：罗汉手预览改按「打出时的格挡」+ 削弱（奥义升龙）+ 进阶 8/9）

## ✅ 本版（v0.2.1408）
### 发布（2026-12-18 · v0.2.1408：**打包 / 工坊 / GitHub / wiki 全部做了**）

用户：「打包，上传创意工坊和 github，更新 wiki」。

- **打包**：`.dist\CharacterBosses-v0.2.1408.zip` = 132,335,665 B（126.2 MB；`.dist\CharacterBosses` 与 `workshop\content\CharacterBosses`
  各 7 个文件：dll 17920 / Impl111 2754560 / Impl113 2850816 / Impl115 2850816 / json 905 / pck 139894988 / 安装说明）。
- **创意工坊**：`mk-workshop-json.ps1` 重建 `workshop\workshop.json`（changeNote = v0.2.1408 那条，10845 字）
  → `upload-workshop.ps1` 上传成功（条目 **3830639796**，末行 `Successfully uploaded '玩家角色Boss / Characters Bosses'` + `UPLOAD OK`）。
- **GitHub**：`main` 已推到 `d6c7e84`；新建 **Release v0.2.1408**（id 488134851）并挂上 zip
  （asset 901853368，132,335,665 B，state=uploaded），`releases/latest` 实测指向 **v0.2.1408**
  （上一个 Release 还停在 v0.2.1106 —— 11 个版本没发过 GitHub Release）。
  凭据：`.tmp\gh-token.txt`（40 字符 `gho_…`，从 Windows 凭据管理器读的）用完已删；
  ⚠ `curl.exe` 直接传要加 `--ssl-no-revoke`（否则 `schannel: CRYPT_E_NO_REVOCATION_CHECK`）。
- **wiki**：全链路重跑（`wiki-dump` → `build-site` → `make-markdown` → `make-bosses-md` → `make-markdown-en` → `make-xlsx`）：
  `bosses=13 acts=25 designs=49`、`all strings translated`、`docs\bosses.md` 49 档。
  ⚠ **不要跑 `tools\wiki\apply-overrides.ps1`** —— 它是过时的订正脚本，跑完 index.html 从 1.29 MB 缩到 567 KB
  还多出 2 条缺译（`痛击（被变化为巨石）`/`打击（被变化为巨石）`）；这次已 `git checkout` 回滚并重跑干净链路。


用户 2026-12-18 打了一场手忍（23:30–23:34，`fight NINJA_HAND_BOSS_ENCOUNTER`）后给了 4 条：

### ① 罗汉手伤害预览仍不正确（「考虑的是其当前拥有的格挡而不是打出时的格挡」）—— 已定位 + 修

**根因（日志实证，`mod_log.txt` 23:32–23:33）**：**她的格挡在她自己回合开始就被清空**。
- `效果追踪 BLK NINJA_HAND_BOSS +7（原格挡 0）` —— 每回合第一笔 `GainBlock` 的「原格挡」都是 0（T2/T3/T4/T5…全是）；
- 而玩家回合里她身上那点格挡是上一回合留下来的：`闪亮口红：她第 3 回合的格挡还没清 ⇒ 预览先补 1 点力量（当前格挡 18）`。
- v0.2.1401 的 `NinjaPreviewBonus.LiveBlockBase` 把 `owner.Block` 每帧算进去 ⇒ 玩家回合里把「马上要清空的 18」也算进了罗汉手。

**改法**：
- `NinjaPreviewBonus.LiveBlockBase`：`owner.Block` **只在「她自己回合里」或「她有壁垒 `BarricadePower`」时**才计入
  （新助手 `HerTurnNow`：`HittableEnemiesSidePatch.BossActingDepth > 0` 或 `CombatState.CurrentSide == Enemy`）；另加诊断行
  `罗汉手基数：计划先给 X + 此刻格挡 Y（她回合内/玩家回合 ⇒ 计不计入）+ 忍术/木乃伊 = 合计 Z`（每只 Boss 每回合一行）。
- **另一处真 bug**：出牌期的第二条重算路径（`CharBossMonster.RefreshPlannedIntents` 调 `IntentsFor`）**没传 `bodySlamBlock`**
  ⇒ 一律落到默认 -1 ⇒ 日志里那串 `罗汉手意图：每帧按格挡重算（计划里先给的格挡 -1）`。
  现在把规划期的基数存进 **`PlannedPlay.BodySlamBlock`**（`BossPlanner.cs` 新字段），两条路都传。

⚠ 仍有一笔没建模：T2 日志是「回合开始清 0 → **啊木乃伊 +7** → 木乃伊 +4 → 忍术 6+敏捷1 = +7 ⇒ 18，伤害 19」，
那笔「啊木乃伊给的 7 点格挡」来源还没查清（`MummyMummy` 反编译只 `ApplySelf<MummyPower>`，`MummyPower` 给的是 Amount=4；
`PaelsFlesh` 只管能量）。所以预测里那 7 点仍会少 → 先用新加的诊断行在下一场对一遍。

### ② 削弱：伽马伽马刀 → 奥义升龙（`OiShengLong`，1 费：9 伤 + 1 蕾克拉，带 `Hand` 关键字）

- `LexHandNinjaDef`：`COiShengLong` 加进 `DeckCards` / `PriorityCards`；`CGammaBlade` 从这两张表里去掉（剧本不再用它）。
- **T5**：`神力大耶稣 / 奥义升龙 / 打击` —— 3 点能量全被神力大耶稣（3 费）吃掉 ⇒ 奥义升龙（1 费）与打击都**打不出**（用户口径「第五回合不打，因为没费」）；
- **T9**：`奥义升龙 / 防御 / 防御`（1+1+1 = 3，用户口径「第九回合正常打」）。

### ③ 进阶 8：升级啊木乃伊啊木乃伊 + 获得「死神的手」

`AscensionRelics`: `Permafrost`（永冻冰晶）→ **`ReaperHand`（死神的手）**（蕾忍模组遗物：打出**手系忍术**牌时召唤 N）。

### ④ 进阶 9：以前没有任何增强 ⇒ 改成升级罗汉手 + 升级奥义升龙

`AscensionUpgrades` 加 `(9, MonkHand)` 与 `(9, OiShengLong)`（罗汉手忍术格挡 6→9；奥义升龙 9 伤→12、蕾克拉 1→2）。

**验证**：三目标 115/113/111 各 0 错误；`install-mod.bat` → `[verify] 3 份实现的版本串都是 v0.2.1408  OK`（PC 已装机，游戏当时没在跑）。
百科全跑一遍（`bosses=13 acts=25 designs=49`、en 表 `all strings translated`）；
手忍那节现在写的是 `进阶 8: 啊木乃伊啊木乃伊；进阶 9: 奥义升龙；进阶 9: 罗汉手；进阶 8: 死神的手`，
T5 = 神力大耶稣（不出：奥义升龙/打击 没费）、x+2 = 奥义升龙+防御+防御。
⚠ 手机**没推**（用户没让推）。⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1407 —— 砂忍的恐惧模式「支配」+ 沙壁对普通怪物也结算）

## ✅ 本版（v0.2.1407，**只改源码 + 构建，没装机 / 没推手机**）

用户 2026-12-18（当时正在和朋友联机：「**不要关我的游戏也不要装模组，先只改模组**」）给了作者新版
`D:\砂忍CharBossesSand_v0.1.16`：「蕾忍 boss 作者说给砂忍加了个支配，你看看」。

**作者 v0.1.13 → v0.1.16 的差异**（逐文件比对，只有 4 处）：
新增 `SandDominion.cs`（支配）+ `SandWallMonster.cs`（沙壁对怪物生效）；改 `SandNinjaBoss.cs`（遭遇 `GetDominion()`）；
`SandNinja.cs` 加了 `ModelDb.Inject(typeof(SandDominion))` + 支配文案两条；`SandNinjaDef.Version` 0.1.13 → 0.1.16。
`SandTick/SandSabi/SandRelics/SandRoster/SandRuntime/SandNoPrint/SandNinjutsuKela` **一字未动**（我们已经搬过）。

**改动（都在源码里）**：
| 文件 | 内容 |
| --- | --- |
| `Core/NinjaDominions.cs` | 新增 **`SandNinjaDominion`**（`#if STS2_113`）：`AfterRoomEntered` 按 `NinjaDominionUtil.ArmedFor`（恐惧模式 + 非本幕 Boss 房）上膛；`AfterCardPlayed` 里**只认 `NinjaShared.IsHuman`** 的玩家，给 `combat.Enemies` 每只活着的敌人 `PowerCmd.Apply<SandWall>(+1)`（泛型运行期闭合 + **等它落地**，不走 `NinjaShared.ApplyPower` 那种发出去不管）|
| `Encounters/CharBossEncounters.cs` | `NinjaSandBossEncounter.GetDominion()` 从 `LexNinjaDominion`（v0.2.1406 借的刀忍那条）改成 **`SandNinjaDominion`** |
| `Core/SandNinjaMechanics.cs` | `Install()` 新增 **`SandWallMonsterPatch`**：前缀挂在 `LexNinja2…SandWall.AfterPlayerTurnStart` 上，**只接管 `Owner.Player == null`**（普通怪物）：按层数 `CreatureCmd.GainBlock(Unpowered)` → 再衰减（有 `BuildSandWallPower` 掉 1 层，否则减半）；玩家 / 影子玩家那一路 `return true` 交回原版。另 `SandLoc` 加 `ascension` 表两条：`DREAD.SAND_NINJA_DOMINION.description` / `DREAD.SAND_NINJA.description` =「支配：玩家每打出 1 张牌，所有敌人获得 1 层沙壁。」 |
| `Core/BuildInfo.cs` + `src/CharacterBosses.json` | 版本 → **v0.2.1407** |
| 百科生成器 | `make-markdown.ps1` 的蕾忍支配行补上砂忍；`make-markdown-en.ps1` 英文支配表**补了整条 LexNinja 行**（以前英文页根本没有蕾忍支配那一行） |

**为什么「沙壁对怪物生效」必须一起做**：`LexNinja2` 的 `SandWall.AfterPlayerTurnStart` 只判
`player == Owner.Player`，而**普通怪物的 `Owner.Player` 是 null** ⇒ 支配塞上去的沙壁只会堆层，不给格挡也不衰减。

**验证**：三目标 115/113/111 各 **0 错误**（`dotnet build`）。⚠ **没有** `install-mod.bat`、**没有**推手机、**没有**重启 —
用户在联机。要生效得等他退出后装机（PC + 手机都要），届时再验证日志里
`砂忍：沙壁：非玩家生物（普通怪物）也会按层数给格挡并衰减 —— 恐惧模式支配用` 这一行。

**同轮还做了（手机维护，非本模组代码）**：手机上把 RitsuLib 目录**删了重装**（原因：覆盖式解压留下了旧版 0.6.16 的
`STS2-RitsuLib.json`，而新版的 `mod_manifest.json` 没落到目录里 ⇒ ModManager 记成 0.6.16 ⇒ 随机数预测 0.20.1
报「requires STS2-RitsuLib 0.6.18 or newer, but 0.6.16 is loaded」自废；DLL 本身一直是 0.6.23）。
连带把另外 4 个覆盖过的工坊 mod（Intent Graph / RandomForeseer / BetterAnimation2 / LustTravel2）也删了重装清残留。
⚠ adb 被腾讯 Androws 的 v39 抢了 5037 ⇒ 一律用 `adb -P 5039`。

---

# 状态（2026-12-18，v0.2.1406 —— 新 boss：**砂忍** `NINJA_SAND`，作者「虚空大队友」的附属并进本模组 = 第六只蕾忍）

## ✅ 本版（v0.2.1406）

用户 2026-12-18：「**作者发来了新boss，也加一下**」+ 给了 `mods\砂忍CharBossesSand_v0.1.13`（含全部 10 个 `.cs` 源码）。
同一轮用户还问了「**沙忍特别变态 / 通过沙壁获得了两次格挡** 这个 bug 我这的手忍有没有」⇒ 结论：**没有**（见下「沙壁双份」）。

**为什么并进来而不是留着附属**：作者那个附属是「插件」（Harmony 给 `BossSelection.AvailableFor` /
`BossKeys.EncounterOf|CharacterOf|ActOf|NumberOf|LabelOf|DesignNameOf|KeyOfEncounter` 挂 Postfix），
但我们 ① 配置界面读 `AvailableForUi` / `RosterFor`，它没挂 ⇒ 设置里看不到；② 百科 / Excel 读 def，也看不到；
③ **实测装上它 + 我们的 v0.2.1406 会在 `ModelDb.Init` 抛 `TargetInvocationException`**（它自己的 `src\` 里还有一份
`CharBossesSand.json` ⇒ 被加载两次）⇒ 删掉之后 6/6 自检干净。所以照前 5 只的路子 native port（阶段 F）。

**新增/改动**：

| 文件 | 内容 |
| --- | --- |
| `Core/SandNinjaDef.cs`（新） | Key `NINJA_SAND`、第三幕 3 号；剧本 **T1~T8、LoopFrom=2 / LoopLength=7**；卡组 14 张（含 腐朽×3 + 疑虑 + 羞耻，都是真牌打不出）；遗物 6 件 + 涅奥的祝福；T6「佛和神呐」用 `Free()`（CostThisTurn=0）+ 升级、好荔枝 `From="print"` |
| `Powers/SandNinjaPowers.cs`（新） | `SandSabiPower`：玩家攻击牌**打穿 ⇒ 沙壁 −1**；**没打穿 ⇒ 玩家随机吃 12 种负面之一**。⚠ 12 种全部按**短类名运行期解析**（0.111 没有 `YouAreMinePower`，写 `typeof` 111 构建会炸） |
| `Core/SandNinjaMechanics.cs`（新） | 回合开始（蕾克拉展示 buff + 太痛苦了 + **香飘飘热饮每回合 +2 蕾克拉** + 手牌诊断日志）、`ReorderRelics`、`SandLoc`（Boss 名 / sabi / 遭遇文案）、两件只做展示的遗物守卫（欧洛巴斯之触 / 皮草大衣）、**压掉香飘飘热饮自己的 `AfterSideTurnStart`**（框架只在战斗开始替遗物补跑一次 ⇒ 压掉改由我们每回合自己发，保证不双份） |
| `Monsters/CharacterBosses.cs` | 新增 `NinjaSandBoss`（`MONSTER.NINJA_SAND_BOSS`），血量 `NinjaBossRules.HpFor` = **548** |
| `Encounters/CharBossEncounters.cs` | 新增 `NinjaSandBossEncounter`（`NINJA_SAND_BOSS_ENCOUNTER`，含 113 的恐惧支配）与 `NinjaSandBossNormalEncounter` |
| `Core/BossKeys.cs` | `All` / `DesignNames["NINJA_SAND"]="砂忍"` / `NinjaRoster(2)` 追加 / `EncounterOf` / `EncounterKeyAlias`（`NINJA_SAND`、`SAND_NINJA`、`LEXNINJA_SAND` → `NINJA_SAND`） |
| `Core/NinjaBossRules.cs` | `IsNativeNinjaBoss` 加 `NinjaSandBoss`（蕾克拉 / 忍术扣费 / 抽牌印牌拦截 / 每帧对齐 全跟着生效） |
| `Patches/NinjaAddonLoaderPatch.cs` | 自检 keys 加 `NINJA_SAND`；普通战斗房版清单加 `NinjaSandBossNormalEncounter`；`InstallAll` 调 `SandNinjaMechanics.Install()` |
| `Patches/LocTableOverridePatch.cs` + `ShadowPlayerFactory.cs` + `CharBossMonster.Descriptor.cs` | 挂 `SandLoc.Apply` / `ReorderRelics` / `EnsureCharacterType` |
| `Core/BossScriptPlanner.cs` + `BossIntentBuilder.cs` | 意图预览：**「水之砂暴」伤害 = 打出去那一刻的沙壁层数**（含忍术 +3/+4）。规划期 `SandWallAtHerTurn`（照 `AfterPlayerTurnStart` 先算衰减：有 `BuildSandWallPower` −1，否则减半），出牌期 `LiveDelegateSingleAttackIntent` 每帧重算 |
| 百科流水线 | `WikiDump`（`NinjaDefs`/`MainDesign`/`LoadRuntimeLoc` 加 `SandLoc`）、`build-site.ps1`/`make-markdown.ps1`/`make-xlsx.ps1`/`make-markdown-en.ps1` 的 HP 表加 `NINJA_SAND = 68`、`make-bosses-md.ps1` 的普通战斗房版清单与计数（5→6 只、12→13 个类）、`i18n-en.json`（`砂忍 → Sand Ninja` + 8 条剧本标注） |
| 文档 | `README.md` / `README_en.md`（48→49 档、三层 20→21、5→6 只蕾忍）、`docs/plans/ninja-native-port.md` 加**阶段 F**、`workshop/changenote.txt` 置顶 v0.2.1406 |

**⚠ 沙壁双份那个 bug（用户问的）**：作者自己说的「通过沙壁获得了两次格挡」= 他**早期版本在附属里又自己补了一份沙壁结算**
（`SandTick.cs` 末尾注释：「早期误以为它不生效，在这里自补过一份，结果是每回合两次格挡、也衰减两次，已删除」，v0.1.13 已删）。
本模组这边**从来没有**自己补沙壁格挡：手忍只是打「沙防掩意手」拿沙壁、结算全交给 `LexNinja2` 的 `SandWall.AfterPlayerTurnStart`
（框架每回合只替影子玩家派发一次 `AfterPlayerTurnStart`）⇒ **手忍 / 砂忍都不会双份**。这版写砂忍时也**特意不补**那一笔。

**验证**：
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1406  OK`；已装机，删掉作者附属后重启（16:59，PID 43700）。
- 启动日志：`砂忍：欧洛巴斯之触…只做展示`、`皮草大衣…只做展示`、`香飘飘热饮：原版那条（+2 蕾克拉）对砂忍压掉…`、
  `砂忍：本地化文本已注入（monsters/powers/encounters）`；
  `蕾忍自检：6/6 只蕾忍 Boss 的遭遇模型已进 ModelDb（… / NINJA_SAND=已登记）`；
  `蕾忍 id：… / NINJA_SAND → NINJA_SAND_BOSS_ENCOUNTER`；`蕾忍「普通战斗房版」id：… / NINJA_SAND_BOSS_NORMAL_ENCOUNTER`。
- 百科全跑一遍：`bosses=13 acts=25 designs=49`、`docs/bosses.md` **49 档（一层 13 / 二层 15 / 三层 21）**、
  xlsx 49 行（剧本行 99/115/235）、en 表 `all strings translated`；砂忍那条 `血量 548 ｜ 能量 3 ｜ 手牌 5 ｜ 循环 第 2~8 回合循环`。
- ⚠ 作者那份附属已从 `mods` 移到 `.tmp\addon-backup\砂忍CharBossesSand_v0.1.13`（没删，随时可还原）。
- ⚠ **还没实机打过一场砂忍**（控制台 `fight NINJA_SAND_BOSS_ENCOUNTER` 要手敲键盘）⇒ 待用户验：血量 548、
  每回合蕾克拉 +2 是否正常（不双份）、沙壁每回合只给一次格挡、sabi 触发、水之砂暴意图数字。
- ⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1405 —— 蕾忍 5 只的“设计 Key”也统一成 `NINJA_*`，老勾选自动改名）

## ✅ 本版（v0.2.1405）

用户 2026-12-18 对上一版留下的那个口子（「设计 Key 还是 `LEXNINJA_*`，要不要也改成 `NINJA_*`？」）回答：**改**。

**改动**（21 个文件里 38 处 `LEXNINJA_(BLADE|HAND|MU|JIAHAO|CHEF)` → `NINJA_*`，一次性脚本 `.tmp\rename-ninja-keys.py`）：

- `src\Hooks\Core\BossKeys.cs`：`All` 表里 5 条 Key、`DesignNames`、`NinjaRoster`、`EncounterOf` 的 switch 全改成 `NINJA_*`；
  `EncounterKeyAlias` 现在是**自映射**（`NINJA_BLADE` → `NINJA_BLADE`），历史别名（`CHEF_NINJA` / `LEX_BLADE_NINJA` …）保留；
  新增 `BossKeys.NormalizePickKey(string)`：`LEXNINJA_X` → `NINJA_X`（认不出来原样返回）。
- `src\Hooks\Core\BossSelection.cs`：`MigrateNinjaPicks` 里判前缀的 `StartsWith("LEXNINJA_")` → `StartsWith("NINJA_")`
  （**这是全脚本唯一一处前缀判断，忘了改就整只被滤掉**）；`FilterByPicks` 每读一个勾选 Key 先过 `NormalizePickKey`；
  新增 `RenameLegacyNinjaPickKeys()`（在 `AvailableForCore` 里排在 `MigrateNinjaPicks` 之前）：就地把老 `bossPicks`
  里的 `LEXNINJA_*` 改写成 `NINJA_*` 并落盘，日志一行「N 张地图的勾选里 M 个旧蕾忍 Key（LEXNINJA_*）改名成 NINJA_*」。幂等。
- 配置界面（勾选框列表）读的是 `BossKeys.RosterFor(act)` ⇒ 自动跟着新 Key 走，显示名不变。
- `tools\wiki-dump\WikiDump.cs`：`CharacterName` 里那条 `defKey.StartsWith("LEXNINJA")` 差点漏掉（第一批脚本只替换了完整 Key）⇒
  **新 Key 没被认成「蕾忍」⇒ 导出的 character 变成 `LexNinja2`** ⇒ `make-markdown-en.ps1` 报
  `$Missing[$section]` 空引用（`chars` 表里只有「蕾忍」）。改成 `NINJA_` 前缀（旧前缀一并认）后重跑，48 套正常。
- 百科流水线全跑了一遍：`docs\wiki\{index.html,boss-table.md,boss-table.en.md}`、`docs\bosses.md`（48 档：一层 13 / 二层 15 / 三层 20）、
  `玩家角色当Boss——Boss意图表.v2.xlsx`（48 行；剧本行 99/115/227）、`tools\wiki\data.json`。
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1405  OK`；已装机 + 重启（15:17，PID 26664）。
- 实机日志（mod_log.txt 15:17）：
  `蕾忍自检：5/5 只蕾忍 Boss 的遭遇模型已进 ModelDb（NINJA_BLADE=已登记 / NINJA_HAND=已登记 / NINJA_MU=已登记 / NINJA_JIAHAO=已登记 / NINJA_CHEF=已登记）`、
  `蕾忍 id：NINJA_BLADE → NINJA_BLADE_BOSS_ENCOUNTER / …`、`蕾忍「普通战斗房版」id：NINJA_BLADE_BOSS_NORMAL_ENCOUNTER / …`；
  `失败补丁类 13 个` 全是没装对应 mod 的旧已知项（BossStealVfx / ColosseumSceneEffectSkip / WuppyRedirectTracePatch …）。
- ⚠ **没上传创意工坊**（用户：我不说别上传）。

---

# 状态（2026-12-18，v0.2.1404 —— 蕾忍补齐「普通战斗房版」遭遇，id 集合和其它 boss 完全同构）

## ✅ 本版（v0.2.1404）

用户 2026-12-18：「**别的 boss id 也带 BOSS_ENCOUNTER 吗？让蕾忍与其它 boss 格式一致**」。

**核对结果（其它 boss 的 id 形状）**：

| 层 | 其它 boss | 蕾忍（v0.2.1403 之后） |
| --- | --- | --- |
| 怪物模型 | `MONSTER.DEFECT_DARK_BOSS`、`MONSTER.WATCHER_OMEGA_BOSS`（**每个设计一个**，外加角色级的 `MONSTER.DEFECT_BOSS`） | `MONSTER.NINJA_JIAHAO_BOSS` ✅ 同构 |
| 遭遇（Boss 房，`fight` 用） | `DEFECT_DARK_BOSS_ENCOUNTER`、`NECROBINDER_OSTY_BOSS_ENCOUNTER`、`WATCHER_DIVINITY_BOSS_ENCOUNTER` —— **全都带 `_BOSS_ENCOUNTER`** | `NINJA_JIAHAO_BOSS_ENCOUNTER` ✅ |
| 遭遇（普通战斗房，调试用） | `DEFECT_BOSS_NORMAL_ENCOUNTER`、`SILENT_SHIV_BOSS_NORMAL_ENCOUNTER` … | ❌ 之前没有 ⇒ **本版补上 5 个** |
| 设计 Key（阵容 / 配置界面） | `DEFECT_DARK`（= id 前缀） | `LEXNINJA_JIAHAO`（作者命名；**没改**，见下） |

**本版改动**：`CharBossEncounters.cs` 新加 5 个 `*NormalEncounter`（`RoomType => RoomType.Monster`，和其它 boss 的普通战斗房版一个写法）⇒
`NINJA_BLADE_BOSS_NORMAL_ENCOUNTER` / `NINJA_HAND_BOSS_NORMAL_ENCOUNTER` / `NINJA_MU_BOSS_NORMAL_ENCOUNTER` /
`NINJA_JIAHAO_BOSS_NORMAL_ENCOUNTER` / `NINJA_CHEF_BOSS_NORMAL_ENCOUNTER`。

- 自检日志再加一行（`NinjaNativeSelfCheck`）：`蕾忍「普通战斗房版」id：NINJA_BLADE_BOSS_NORMAL_ENCOUNTER / …`——
  实机 15:08 输出确认 5 个都登记进 ModelDb。
- 顺手修了 `CharBossEncounters.cs` 里 4 条还写着 `ENCOUNTER.LEX_NINJA_*` 的过时注释；
  `tools/wiki/make-bosses-md.ps1` 的「② 普通战斗房版」清单补 5 条蕾忍 + 改掉「怪物模型 id 每个角色只有 1 个」那句旧口径
  （现在每个设计都有自己的 `MONSTER.<角色>_<设计>_BOSS`）。
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1404  OK`；已装机 + 重启（15:07，PID 27752）。
- ⚠ **没改**：设计 Key 还是 `LEXNINJA_*`（作者命名）。它和 vanilla 的「Key = id 前缀」不同，
  但改它要动 `BossKeys.All` / 配置界面的勾选数据（老配置里存的是 `LEXNINJA_*`，改名会被当成陌生 Key 丢掉）⇒ 等用户点头再说。
- ⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1403 —— 5 只蕾忍的内部名字统一成 NINJA_<名字>_BOSS / _BOSS_ENCOUNTER）

## ✅ 本版（v0.2.1403）

用户 2026-12-18（贴了 wiki 上两条指令对比 `fight JIAHAO_NINJA_ENCOUNTER` vs `fight NECROBINDER_OSTY_BOSS_ENCOUNTER`）：
「**改一下蕾忍 boss 内部名字的格式** … 改后控制台指令应该是 `fight NINJA_JIAHAO_BOSS_ENCOUNTER`，然后把他们的控制台命令都给我」。

模型 id 是由**短类名** Snake 化推出来的 ⇒ 改类名就等于改 id：

| 旧类名 / 旧 id | 新类名 / 新 id |
| --- | --- |
| `BladeNinjaBoss` → `MONSTER.BLADE_NINJA_BOSS` | `NinjaBladeBoss` → `MONSTER.NINJA_BLADE_BOSS` |
| `HandNinjaBoss` | `NinjaHandBoss` |
| `MuNinjaBoss` | `NinjaMuBoss` |
| `JiahaoNinjaBoss` | `NinjaJiahaoBoss` |
| `ChefNinjaBoss` | `NinjaChefBoss` |
| `BladeNinjaEncounter` → `ENCOUNTER.BLADE_NINJA_ENCOUNTER` | `NinjaBladeBossEncounter` → `ENCOUNTER.NINJA_BLADE_BOSS_ENCOUNTER` |
| `HandNinjaEncounter` / `MuNinjaEncounter` / `JiahaoNinjaEncounter` / `ChefNinjaEncounter` | `NinjaHandBossEncounter` / `NinjaMuBossEncounter` / `NinjaJiahaoBossEncounter` / `NinjaChefBossEncounter` |

- 本地化键一起改：`Xxx_NINJA_BOSS.*` → `NINJA_Xxx_BOSS.*`、`Xxx_NINJA_ENCOUNTER.*` → `NINJA_Xxx_BOSS_ENCOUNTER.*`
  （`NinjaFamilyLoc` / `ChefLoc` / `Lex*Loc` / `NinjaMuCompat` / `BossLossMessagePatches` 的 `loss_cooked` 判定 / `BossBgm` / `DownfallCollectibleCompat` 全跟着改，脚本 `.tmp/rename-ninja-ids.py` 一次改完 23 个 .cs）。
- `BossKeys.EncounterKeyAlias` 加 **`NINJA_<名字>`** 五个别名（⚠ 这张表的键是「剥掉 `_ENCOUNTER` 和结尾 `_BOSS`」之后那一段 ⇒ `NINJA_CHEF_BOSS_ENCOUNTER` 到这里是 `NINJA_CHEF`）；旧别名保留兼容。
- 新日志（便于核对）：`蕾忍 id：LEXNINJA_BLADE → NINJA_BLADE_BOSS_ENCOUNTER / …`（`NinjaNativeSelfCheck.Log` 里加的）。
- 实机日志（13:33 启动，PID 6252）：
  `蕾忍自检：5/5 …` + `蕾忍 id：LEXNINJA_BLADE → NINJA_BLADE_BOSS_ENCOUNTER / LEXNINJA_HAND → NINJA_HAND_BOSS_ENCOUNTER / LEXNINJA_MU → NINJA_MU_BOSS_ENCOUNTER / LEXNINJA_JIAHAO → NINJA_JIAHAO_BOSS_ENCOUNTER / LEXNINJA_CHEF → NINJA_CHEF_BOSS_ENCOUNTER`
- 百科重生成：`docs\bosses.md` 里 `fight NINJA_BLADE_BOSS_ENCOUNTER` 等 5 条；`tools\wiki\README.md` 与 `make-bosses-md.ps1` 里「蕾忍的 Key 本身就是遭遇 id」的说法改成新格式。
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1403  OK`。⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1402 —— 神格观：真言流失改回 5/4 + 进阶 9 改回升级「虔信」）

## ✅ 本版（v0.2.1402）

用户 2026-12-18 晚：「**增强神格观，她回合开始时失去的真言层数（特殊效果）改回 5（普通）/ 4（恐惧），
不过进阶 9 的增强也改回升级虔信，不再获得手摇鼓**」。

| 改什么 | 改前 | 改后 | 落点 |
| --- | --- | --- | --- |
| 回合开始失去的真言 | 普通 **6** / 恐惧 **5**（v0.2.1296 起） | 普通 **5** / 恐惧 **4** | `Powers/BossDevotionPower.cs` 的 `LossPerTurn()` |
| 进阶 9 | 获得遗物「手摇鼓」（v0.2.1396 刚改的） | **升级「虔信」**（`WatcherCards.Devotion`） | `BossDefs.Watcher.AscensionUpgradesByAct` 加回 `(9, 3, Devotion)`；`RefreshWatcherExtras()` 又变回「只打一行日志」，不再往 `AscensionRelicsByAct` 加手摇鼓 |
| 展示文字 | `9: 手摇鼓` | `9: 虔信` | `AscensionDisplay` |
| 16 语言文案 | 「她失去 6 层真言」/ 恐惧 5 | 「她失去 **5** 层」/ 恐惧 **4** | `content/localization/*/monsters.json` 的 `WATCHER_BOSS.devotion` / `.devotion_dread`（脚本 `.tmp/fix-devotion-loc*.py`：只替换该串里**第二个**独立整数，先断言旧值是 6/5；ita / tur / eng 的撇号写成 `\u0027` ⇒ 第三版脚本按原文下标映射替换） |

- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1402  OK`；已装机 + 重启（13:26，PID 48332）。
- `data.json` 复核：`ascensionUpgrades: ['8: 旋身','8: 欺瞒现实','8: 警惕','9: 虔信']`、`ascensionRelics: []`；
  特殊效果正文「她失去 5 层真言」、恐惧版「她失去 4 层真言」。
- 百科 / 英文表 / Excel 全部重生成。
- ⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1401 —— 手忍 T6/T10/T11 + 伤害预览两条修正（罗汉手 / 伽马伽马刀））

## ✅ 本版（v0.2.1401）

用户 2026-12-18：
1. 「**罗汉手（显示 26 实际 19）和伽马伽马刀（显示 37 实际 40）的伤害预览和实际伤害不一致**」
2. 「第六回合的第二张打击换成受伤」
3. 「第 10 回合改为 沙防掩意手+、防御、防御」
4. 「第 11 回合改为 罗汉手、打击、受伤（不出）」

### ① 伽马伽马刀 37 → 40（算术已对上，根因是**加法加在了易伤倍率之后**）

日志实证（`意图伤害管道`）：
- 预览那一次：`牌面 13 → 37（力量=7，目标易伤=1）` = `(13+7)×1.5 = 30`，再加我们补的「翻倍多出来的力量」7 = **37**；
- 神力大耶稣把力量 7→14 之后重算：`牌面 13 → 40` = `(13+14)×1.5 = 40.5 → 40` = **实际伤害**。
⇒ 修法：把「神力大耶稣翻倍多出来的力量」从 `NinjaPreviewBonus.Apply`（乘法之后）搬到
`BossDamagePredictor.FinalDamageFor` 里、**易伤前瞻倍率之前**（新增 `NinjaPreviewBonus.Additive`）。

### ② 罗汉手 26 → 19（她的格挡在玩家回合里会被打掉 ⇒ 牌面不能烤死）

日志实证：预览时她格挡 **18**，玩家这一回合把它打到 **7**；她出牌时
`7 →（啊木乃伊 花蕾克拉 +4）11 →（忍术 6+敏捷1）+7 = 18`，伤害 `18 + 力量 1 = 19`。
旧预览把「18 + 忍术 6 + 1」烤死成 25 → 26。
⇒ 修法：新增 `LiveBlockAttackIntent`（每帧重算，同 `LiveSingleAttackIntent` 的套路）+ `NinjaPreviewBonus.LiveBlockBase`：
`此刻格挡 + 计划里排在它前面的牌会先给的格挡 + 忍术格挡（卡面 Block + 敏捷） + 木乃伊格挡（MummyPower）`。
`BossScriptPlanner` 递给 `bodySlamBlock` 的现在只有「计划里先给的格挡（`simBlock`）」。

### ③ 剧本（`LexHandNinjaDef.cs`）

| 回合 | 改后 |
| --- | --- |
| T6 | 打击 (1)、**受伤** (状态牌，打不出)、沙防掩意手+ (1) |
| T10 | 沙防掩意手+ (1)、防御 (1)、防御 (1) |
| T11 | 罗汉手 (1)、打击 (1)、**受伤**（打不出 ⇒ 天然是「不出」那张） |

「受伤」= 原版状态牌 `Injury`（`NinjaTypes.Any("Injury")`）；不是忍者模组的牌。

- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1401  OK`；已装机 + 重启（13:09，PID 47448）。
- 百科 / 英文表 / Excel 重生成（新增 3 条备注英译）。
- ⚠ 没上传创意工坊。⚠ 两条预览修正都等用户下一场手忍实测确认。

---

# 状态（2026-12-18，v0.2.1400 —— 手忍：T2 改 啊木乃伊+罗汉手+防御(不出)、T6 改 打击+打击+沙防掩意手+）

## ✅ 本版（v0.2.1400）

用户 2026-12-18 两条（手忍 `LEXNINJA_HAND`，`src\Hooks\Core\LexHandNinjaDef.cs`）：

| 用户原话 | 改后 |
| --- | --- |
| 第 2 回合改为 啊木乃伊啊木乃伊、罗汉手、防御（不出） | `T2 = P(MummyMummy), P(MonkHand), Hold(DefendNinja)`（能量仍 2：1 + 1 = 2 ✓） |
| 第 6 回合改为 打击、打击、沙防掩意手+ | `T6 = P(StrikeNinja), P(StrikeNinja), P(SandDefendHand, upgraded)`（3 费：1+1+1 ✓，卡组里正好 2 张打击） |

- ⚠ **T10 没动**：上一轮用户说「第 10 回合改成和第 6 回合一样」，那时第 6 回合是 沙防掩意手+/罗汉手/打击 ⇒ T10 现在还是那个；
  这一轮改了 T6 之后 T10 就不再「和 T6 一样」了 —— 已在回复里问用户要不要跟着改。
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1400  OK`；已装机 + 重启（12:53，PID 47452）。
- 百科 / 英文表 / Excel 全部重生成（新增两条备注英译：`T2 木乃伊+罗汉手` / `T6 打击+打击+沙防`）。
- ⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1399 —— 手忍：T8/T9/T10 重排 + 新增「进阶 8 = 升级啊木乃伊 + 永冻冰晶」）

## ✅ 本版（v0.2.1399）

用户 2026-12-18 又一批（手忍）：

| 用户原话 | 落点（`src\Hooks\Core\LexHandNinjaDef.cs`） |
| --- | --- |
| 第八回合改成 打击、一字切、防御 | `T8 = P(StrikeNinja), P(YiCut), P(DefendNinja)`（伽马伽马刀从 T8 移走） |
| 第九回合改为 伽马伽马刀、防御、防御 | `T9 = Free(GammaBlade), P(DefendNinja), P(DefendNinja)` —— 伽马伽马刀是科学忍具（费用被蕾克拉抵到 0）⇒ 写 `CostThisTurn = 0`；原来那张「摆手里不出」的防御去掉了 |
| 第 10 回合改成和第 6 回合一样 | `T10 = 沙防掩意手+ / 罗汉手 / 打击`（顺序也照 T6） |
| 进阶 8 改为升级啊木乃伊并获得永冻冰晶 | **作者原版两个进阶表都是空的** ⇒ 新加：`AscensionUpgrades.Add((8, MummyMummy))` + `AscensionRelics.Add((8, Permafrost))`（永冻冰晶 = `Permafrost`，和刀忍同一件）。**进阶 9 仍然没有提升** |
| 「原本的进阶 9 提升是什么？」 | 答案：**没有**。作者 `HandNinjaDef` 的 `AscensionUpgrades` / `AscensionRelics` 都是空表，只有「进阶 9 血量 +10」（213 → 223）这一条 —— 而血量在 v0.2.1347 改成涅奥口径后那条也失效了 ⇒ 8 与 9 都没东西（v0.2.1347 的结论一致） |

- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1399  OK`；已装机 + 重启（12:41，PID 41720）。
- 百科重生成：`asc upgrades: ['8: 啊木乃伊啊木乃伊']`、`asc relics: ['8: 永冻冰晶']`；
  T8 = 打击/一字切/防御、T9 = 伽马伽马刀（0费）/防御/防御、T10 = 沙防掩意手+/罗汉手/打击。
- ⚠ 没上传创意工坊。

---

# 状态（2026-12-18，v0.2.1398 —— 手忍大改：去蛋 / 降级 5 张 / T1T2 2 费 / T4T5T6 重排 + 科学忍具减费 + 核子炎龙回蕾克拉 + 耶稣翻倍预览）

## ✅ 本版（v0.2.1398）

用户 2026-12-18 逐条（手忍 `LEXNINJA_HAND`）：

| 用户原话 | 落点（`src\Hooks\Core\LexHandNinjaDef.cs`） |
| --- | --- |
| 移除其冻结之蛋；移除其火焰之蛋 | `RelicNames` 去掉 `FrozenEgg` / `MoltenEgg` ⇒ 现役遗物 = 藕盒 / 毒素之蛋 / 佩尔之肉 / 闪亮口红 |
| 降级 啊木乃伊啊木乃伊、好男人也没的身手；降级 一字切、罗汉手（+ 第 5 回合的伽马伽马刀也不带 +） | 剧本里 5 张的 `Upgraded` 改 false；**并把它们从 `HandUpgradeEntries` 删掉**（那张表每回合开头会把手里这些牌补升级，不删会被当场升回去）⇒ 表里只剩 SHAKE / DARKNESS_CRAWL / PLASMA_HAND / SAND_DEFEND_HAND / NUCLEAR_DRAGON |
| 1、2 回合应该是 2 费 | 新加 `Turn(note, energy, cards)` 重载（`BossTurn.Energy` 是 init-only ⇒ 必须新建对象）；T1、T2 = **2** |
| 第 4 回合 = 核子炎龙+、离子手+、打击、一字切、防御（没费） | T4 改成这 5 张，能量 **2**（一字切是 **0 费**牌，2 点蕾克拉的忍术 ⇒ 0+1+1+0 = 2，防御 1 费正好打不出）。⚠ 写 3 的话防御就打得出去了 |
| 第 5 回合 = 神力大耶稣、伽马伽马刀（科学忍具 ⇒ 耗能减到 0）、打击（没费） | T5 改成这 3 张；伽马伽马刀用 `CostThisTurn = 0`（新 `Free()` 助手）⇒ 卡面/意图/实扣都是 0 |
| 伽马伽马刀的伤害预览要考虑神力大耶稣增加的力量 | `NinjaPreviewBonus` 加第 ③ 条：计划里排在前面的 `POWER_JESUS` 会把她的力量 S 翻倍 ⇒ 后面那张攻击牌多打 S（`PendingStrengthDoubling`，纯同步状态） |
| 第 6 回合 = 沙防掩意手+、罗汉手、打击 | T6 改成这 3 张 |

**两条机制层修复（用户实测的两个 bug）**：

1. **科学忍具减费**：`LexNinja2.ScienceSingleton.TryModifyEnergyCostInCombat` = `modifierCost = 原费 − 当前蕾克拉`
   （所以 6 费的伽马伽马刀在蕾克拉 ≥6 时是 0 费）。那条钩子对**影子玩家的剧本手牌**不生效 ⇒
   `BossScriptPlanner` 加 `kelaPlan` 记账：起点 = 她此刻真实蕾克拉，随剧本顺序累加
   （`POWER_JESUS` → ×2；`DynamicVars.LexKela()` 的张数；X 费牌 ×X；忍术牌扣掉 `NinjutsuCost`），
   科学忍具牌的费用按 `max(0, cost − kelaPlan)` 记。新助手：`NinjaKela.IsScienceCard` / `KelaGainOf`（复用 `HasHandCard` 那套关键字反射）。
2. **核子炎龙不涨蕾克拉**：`NuclearDragonPower` 的两笔分别挂在 `BeforeHandDraw`（玩家**抽牌**前）与
   `AfterSideTurnEnd`（侧回合结束）—— 后者对影子玩家**会**跑（清空真的发生了），
   但我们的手牌是剧本每回合重建、**根本不抽牌** ⇒ `BeforeHandDraw` 永远不触发 ⇒ +N 从来没发生。
   `NinjaKela.TurnStart` 里自己补 `GrantNuclearDragon`（读 `NuclearDragonPower` 的 Amount，每回合只补一次），
   并在 `TurnStart` 末尾补一次 `Mirror(boss)` —— 用户那句「清空后徽章没立刻同步 0」也是同一段流程的观感（徽章原本等下一帧）。

**验证**：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1398  OK`；已装机 + 重启（12:26，PID 10640）。
百科重生成（`LEXNINJA_HAND` 那节）：遗物 4 件、T1/T2 能量 2、T4 = 核子炎龙+/离子手+/打击/一字切 + 防御（没费）、
T5 = 神力大耶稣 + 伽马伽马刀（0费）+ 打击（没费）、T6 = 沙防掩意手+/罗汉手/打击。
⚠ **没上传创意工坊**。

---

# 状态（2026-12-18，v0.2.1397 —— 修回手忍恐惧模式的额外遗物：金刚杵 + 意外光滑的石头）

## ✅ 本版（v0.2.1397）

用户 2026-12-18：「**手忍恐惧模式下怎么不获得金刚杵和意外光滑的石头了？**」+「给我手忍的意图表」。

**根因**：作者附属 `CharBossesNinja.BossTurnTick.InjectDreadRelics` 的**三个分支**里，手忍那一支漏搬了：

| 分支 | 恐惧模式额外遗物 | native port（v0.2.1383~1388） |
| --- | --- | --- |
| `BladeNinjaBoss` | 手里剑 `Shuriken` + 苦无 `Kunai` | ✅ 搬了（`LexBladeNinjaMechanics.cs:96`） |
| **`HandNinjaBoss`** | **金刚杵 `Vajra` + 意外光滑的石头 `OddlySmoothStone`** | ❌ **漏了**（旧注释还写着「作者对手忍没有额外遗物」，看漏了） |
| `JiahaoNinjaBoss` | 钨合金棒 `TungstenRod` | ✅ 搬了（`LexJiahaoMechanics.cs:91`） |

**修法**：`src\Hooks\Core\LexHandNinjaMechanics.cs` 回合开始那一段加回（照刀忍/嘉豪同一写法）：

```csharp
if (turn <= 1 && NinjaShared.DreadActive)
{
    var shadow = NinjaShared.ShadowOf(hand);
    NinjaShared.GiveRelic(shadow, NinjaTypes.Any("Vajra"));            // 金刚杵：力量 +1
    NinjaShared.GiveRelic(shadow, NinjaTypes.Any("OddlySmoothStone"));  // 意外光滑的石头：敏捷 +1
}
```

- 遗物给出去之后那 **+1 力量 / +1 敏捷** 由 v0.2.1378 加的账本 `BossHookBridge.EnsureStartRelics` 在下一帧补上
  （恐惧模式的遗物是**追加**到 `shadow.Relics` 的，晚于「战斗开始」那一轮补触发 —— 那正是 v0.2.1378 修的问题）。
- 日志可验：`蕾忍 · 恐惧模式：挂上遗物 Vajra` / `…OddlySmoothStone`（`NinjaShared.GiveRelic` 里那行）。
- 顺带确认：**手忍（以及 4 只蕾忍）的进阶 8 / 进阶 9 本来就是「无」**（作者 `*NinjaDef` 里两个表都是空；
  v0.2.1347 已把这条写进结论，血量改走涅奥口径之后作者那点「进阶 9 加血」也失效了）。

**验证**：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1397  OK`；已装机 + 重启（11:26，PID 26456）。
⚠ 恐惧模式那一场的实机效果要用户在恐惧局里打一次手忍确认（本机没跑恐惧局）。
⚠ **没上传创意工坊**（用户 2026-12-18：「我不说别上传创意工坊」）。

---

# 状态（2026-12-18，v0.2.1396 —— 增强神格观：进阶 9 改回「手摇鼓」而非升级「虔信」）

## ✅ 本版（v0.2.1396）

用户 2026-12-18：「**增强神格观，进阶 9 改为获得手摇鼓而非升级虔信**」——把 v0.2.1014 那次削弱改回来。

| 改什么 | 改前（v0.2.1014 起） | 改后 |
| --- | --- | --- |
| 进阶 9 | 升级「虔信」（`WatcherCards.Devotion`） | **获得遗物「手摇鼓」**（`WatcherCards.Damaru` = `WatcherMod.Damaru`，你的回合开始时 +1 层真言） |

- `BossDefs.Watcher.AscensionUpgradesByAct`：删掉 `(9, 3, WatcherCards.Devotion)`；进阶 8 那三条（警惕 / 旋身 / 欺瞒现实）不动。
- `BossDefs.RefreshWatcherExtras()`：恢复 v0.2.1014 之前的行为 —— 运行期解析到 `WatcherCards.Damaru` 后
  往 `Watcher.AscensionRelicsByAct` 追加 `(9, 3, damaru, null)`（幂等，先查再加）。
  **必须在运行期加**：`Damaru` 是反射解析的（编译期没有观者模组类型），静态初始化时可能是 null。
- `AscensionDisplay` → `"8: 警惕, 8: 旋身, 8: 欺瞒现实, 9: 手摇鼓"`。
- ⚠ **顺手发现并修掉一个老坑**：实机日志 10:53:25 显示 `BossDefValidator` 那一跑**早于观者模组加载**
  （`观者引用层：暂未发现观者模组`，16 秒后才有 `使用 3747526116（Boninall）`），而慢车道里
  `RefreshWatcherExtras()` 以前挂在 `if (Watcher.CharacterType == Placeholder)` **里面** ⇒ 只要角色类型先被
  别处解析掉，手摇鼓那一行**永远不会被加上**。现在：
  - `BossFrameTickPatch` 慢车道里改成**无条件**重试（幂等、只在真加上时打一条日志）；
  - `ShadowPlayerFactory` 在遍历 `AscensionRelicsByAct` **之前**对 `WATCHER_*` 定义当场再调一次（开战那一瞬保证有）。
  - ⚠ 注意 `TickInner` 在 `boss == null` 就早退 ⇒ 主界面/菜单里慢车道根本不跑（这就是没重启前日志里没有那行的原因）。
- `tools/wiki-dump`：导出前反射调一次 `BossDefs.RefreshWatcherExtras()`，百科才拿得到那件运行期遗物。
  重生成后神格观那节：`进阶 / 恐惧改动：进阶 8: 旋身；进阶 8: 欺瞒现实；进阶 8: 警惕；进阶 9: 手摇鼓`
  （data.json：`ascensionRelics: ['9: 手摇鼓']`、`ascensionUpgrades: ['8: 旋身','8: 欺瞒现实','8: 警惕']`）。
- 手摇鼓的**效果**本来就还在（`BossDevotionPower.ProjectTurnStartChange` 里 `if (WatcherCards.HasDamaru(shadow)) gain += 1;`，
  真言 +1 走原版遗物钩子 `AfterPlayerTurnStart`）——这次只是把「进阶 9 发不发它」改回来。
- 设计文档：`docs\plans\boss-watcher-divinity.md` 末尾加「第 N 轮（v0.2.1396）」一节。
- 验证：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1396  OK`；已装机 + 重启（10:55，PID 16624）。
- ⚠ **没上传创意工坊**（用户 2026-12-18：「我不说别上传创意工坊」）；工坊仍停在 v0.2.1393。

---

# 状态（2026-12-18，v0.2.1395 —— 削弱黑球机：去数据磁盘 / 飞跃→防御 / 进阶 8 只剩不安油灯）

## ✅ 本版（v0.2.1395）

用户 2026-12-18：「**削弱黑球机，移除其数据磁盘，飞跃换成防御。进阶 8 仅获得不安油灯**」。

| 改什么 | 改前 | 改后 | 落点 |
| --- | --- | --- | --- |
| 遗物 | 破损核心 / 涅奥的祝福 / 面包 / 共生病毒 / **数据磁盘** | 去掉数据磁盘 ⇒ 战斗开始**不再 +1 集中** | `src\Hooks\Core\DarkOrbBossScript.cs` `Relics()` |
| 牌 | 卡组 2 张 `Leap`（飞跃）+ 剧本第 2、6 回合各 1 张 | 全换 **`DefendDefect`（防御，1 费 5 格挡）** ⇒ 卡组仍 21 张、防御变 4 张；第 2 / 6 回合的**回合备注**也改成「防御」 | 同文件 `Deck()`（2 张）+ `Build()`（2 处） |
| 进阶 8 | 升级「飞跃」+ 获得遗物「不安油灯」 | **只获得遗物「不安油灯」**（`AscensionUpgradesByAct` 里 `(8, 1, Leap)` 那行删掉） | `src\Hooks\Core\BossDefs.cs` `Defect.AscensionUpgradesByAct` |

- 进阶 9 未动（仍是「趁势打击+」）；`AscensionRelicsByAct` 的 `(8, 1, UnsettlingLamp)` 保留。
- 能量账不变（飞跃和防御都是 1 费）⇒ 第 2/6 回合 3 点照样花得完、打击照样没费。
- ⚠ `BossHookBridge.GrantDataDiskFocusAtCombatStart` **没删**：事件机（常备已移除 / 进阶 9）与能力机（进阶 9）还在用它；
  黑球机身上既没这件遗物、进阶奖励里也没有它 ⇒ 自然不生效。
- 设计文档同步：`docs\plans\boss-defect-dark-orb.md` 新增 **§17 v0.2.1395：削弱**（原 §1 用户原话保留不动）。
- 百科重生成：黑球机那节现在写「遗物：破损核心、涅奥的祝福、面包、共生病毒」「进阶 9: 趁势打击；进阶 8: 不安油灯」
  「第 2 / 6 回合 = 防御」。
- 验证：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1395  OK`；已装机 + 重启（10:39，PID 20156）：
  `Mod loaded!（374 / 13）`、`构建：v0.2.1395 / 2026-12-18（削弱黑球机：…）`、`蕾忍自检：5/5 …`
- ⚠ **没上传创意工坊**（用户 2026-12-18：「我不说别上传创意工坊」）；工坊仍停在 v0.2.1393。

---

# 状态（2026-12-18，v0.2.1394 —— 「嘉豪忍」改名 + 观者那一列没装就不画）

## ✅ 本版（v0.2.1394）

用户 2026-12-18 三条：
1. 「**嘉豪应该显示为嘉豪忍**」→ 所有**玩家可见**的地方改名（内部注释/日志里的「嘉豪」没动）：
   - `Core/BossKeys.cs` `DesignNames["LEXNINJA_JIAHAO"] = "嘉豪忍"`（配置界面格子里那个短名）；
   - `tools/wiki-dump/WikiDump.cs` `MainDesign["LEXNINJA_JIAHAO|3"] = ("嘉豪忍", …)`；
   - `tools/wiki/i18n-en.json` designs：`嘉豪 → 嘉豪忍`，英文 `Jiahao Ninja`（和 Blade/Hand/Mu/Chef Ninja 一致）；
   - `README.md` / `README_en.md`、`make-markdown.ps1` 支配表那一行（嘉豪忍 = 你的回合结束时 2 层脆弱）。
2. 「**观者 boss 不装也会显示吗？**」→ 实测回答：**内容不会**（`WatcherRoster*` 按 `WatcherBossReady()` 闸门返回空表，
   一个观者 Boss 都不会进候选池），但 `PickColumns` 里下标 6 是**写死**的 ⇒ 没装观者 mod 时那一列只是
   **空白占位**（`Control` 空 spacer，看不到字但白占约 140 px）。顺手一起修：`PickColumnsNow()` 现在两列都按闸门算 ——
   猎机骨储战愚永远在，观者看 `BossKeys.WatcherBossesShown()`（新加的 internal 转发 = `WatcherBossReady()`），
   蕾忍看 `Core.NinjaTypes.Available`。`PickColumns` 那个写死数组删掉了。
3. 「**我不说别上传创意工坊**」→ 本版**只本地装机 / 只推 GitHub**，**没上传工坊**。
   （注意：上一版 v0.2.1393 是在这条指示**之前**上传的，工坊现在挂的是 1393。）
   本地 `workshop\content` + `.dist\CharacterBosses-v0.2.1394.zip` + `workshop.json`（含 1394 更新说明）都已备好，
   等用户发话再 `upload-workshop.ps1`。

- 验证：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1394  OK`；已装机 + 重启（09:58，PID 10580）：
  `Mod loaded!（374 / 13）`、`构建：v0.2.1394 / 2026-12-18（…）`、`蕾忍自检：5/5 …已进 ModelDb`
- 百科重生成：`designs=48`、`档位 48 个（一层 13 / 二层 15 / 三层 20）`、`all strings translated`、`总表 48 行`；
  `docs\bosses.md` 第 71 行已是「嘉豪忍」

---

# 状态（2026-12-18，v0.2.1393 —— 设置里能看到 5 只蕾忍 Boss + 修好「勾选没存下来」的真 bug）

## ✅ 本版（v0.2.1393）

用户 2026-12-18（附截图）：「设置里看不到蕾忍 boss。让他和观者一样在装载蕾忍 mod 时显示出来。能力面板先不写，因为我还会改」。

| 改动 | 文件 | 说明 |
| --- | --- | --- |
| 设置里多一列「蕾忍」 | `Config/BossConfigPanel.cs` 新 `PickColumnsNow()` | 列 = 角色下标（`{1,2,3,4,0,5,6}` = 猎机骨储战愚观）；**装了蕾忍 mod（`Core.NinjaTypes.Available`）才追加下标 7**，没装就不多画一列空的（观者那 7 列写死是因为它们一直存在；蕾忍的候选表本身是按闸门加的） |
| 5 只的界面短名 | `Core/BossKeys.cs` 的 `DesignNames` | 以前**漏登记** ⇒ `DesignNameOf` 退回 Key（格子里显示 `LEXNINJA_CHEF`），正是当年疾风观踩过的坑。现在：刀忍 / 手忍 / 姆忍 / 厨忍 / 嘉豪。`CharacterName(7)` 早就是「蕾忍」（v0.2.1383 加的） |
| 老存档的勾选一次性补蕾忍 | `Core/BossSelection.cs` 新 `MigrateNinjaPicks()` + `Core/BossConfig.cs` 新 `NinjaPicksMigrated` / `SaveBossPicksAfterMigration()` | 勾选是**白名单**：装蕾忍**之前**存过的勾选里没有任何 `LEXNINJA_*` ⇒ `FilterByPicks` 会把新加的 5 只整个滤掉（「勾上了却永远遇不到」，很难发现）。现在第一次拿到可用勾选时把本幕候补里的蕾忍 Key 补进每张地图的勾选；**没装蕾忍时不置标志**（等装上那一局才补）；补过一次就不再补（玩家之后故意取消不会被加回来） |
| **★ 真 bug：勾选从来没存下来** | `Core/BossConfig.cs` `WriteSnapshot` 白名单 | 那张白名单**漏了 `BossPicks`（A2 每张地图的勾选）和 `CustomBgm`（A6 自制曲附加开关）** ⇒ 写盘时按默认值写回：`bossPicks` 永远 `{}`（＝全选）、`customBgm` 永远 `true`。实证：本机 `%APPDATA%\SlayTheSpire2\mod_configs\CharacterBosses\charbosses_config.cfg` 里就是 `"bossPicks": {}`。现在两项都进白名单（`BossPicks` 深拷 `ClonePicks`），并顺手补了 `NinjaPicksMigrated` |

- 能力面板（`BossInfoTable`）**按用户要求先不写** ⇒ 蕾忍那 5 格的悬停说明框暂时不弹（`AttachBossInfoTip` 在 `TextOf` 为空时直接 return）
- 验证：三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1393  OK`；已装机 + 重启（09:53，PID 29548）：
  `Mod loaded!（补丁目标 374 / 失败 13）`、`构建：v0.2.1393 / 2026-12-18（…）`、`蕾忍自检：5/5 …已进 ModelDb`
- 已打包（`CharacterBosses-v0.2.1393.zip` 126.17 MB）+ 已传工坊（item 3830639796，`Successfully uploaded`）+ 已推 GitHub
- ⏳ **界面本身没法自动化验**（模组设置面板不在 STS2MCP 的菜单动作里）⇒ 要用户自己打开设置看一眼那 8 列

---

# 状态（2026-12-17，v0.2.1392 —— 已打包/已传工坊/已推 GitHub + 百科页新增「蕾忍」那一栏）

## ✅ 本版（v0.2.1392）

**发布**（用户 2026-12-18 0:xx：「打包，上传创意工坊和github，更新wiki」）：

| 事 | 结果 |
| --- | --- |
| 打包 | `tools\pack-dist.ps1` → `workshop\content\CharacterBosses\` + `.dist\CharacterBosses\` 各 7 个文件 + `.dist\CharacterBosses-v0.2.1392.zip`（126.17 MB） |
| 创意工坊 | `tools\upload-workshop.ps1` 两次（第一次 changeNote 还是 v0.2.1335 ⇒ `mk-workshop-json.ps1` 重建后重传）→ item **3830639796**，`Successfully uploaded` |
| GitHub | commit `release: v0.2.1391 — …`（89 files）+ push `9296a42..29cabb1 main`；wiki 那一批再单独一个 commit |
| 新增源 | `src/Hooks/Core/NinjaFamilyLoc.cs`（`LexNinjaEncounters`）—— 补回 4 只蕾忍**漏搬**的 encounters 表（标题 / 描述 / 败北台词）与 ascension 表（4 个恐惧支配描述），文案逐字照作者 `LocInject`。挂点 `LocTableOverrideApplyPatch` 后置。**这是真 bug 修复**：之前这 4 只的败北提示在游戏里显示成裸 key |

**百科页（`docs/wiki/` + `docs/bosses.md` + xlsx）新增「蕾忍」那一栏 —— 48 套（一层 13 / 二层 15 / 三层 20）**：

`tools\wiki-dump\WikiDump.cs` 改了 8 处：
1. `NinjaDefs` 表（5 个 `*NinjaDef.Def`）+ `DumpDefinition(…, onlyAct)` 只导它真正出场的那一幕（它们的定义四幕挂同一份剧本，不限制会重复 3~4 遍）；
2. 多目录预加载（以前只认**最后一个**目录参数）+ **预加载目录也进 `_probeDirs`** —— 蕾忍的牌继承 `LexNinja2BaseCard`，那个基类要 `STS2-RitsuLib.Runtime`，不跨目录找就是 `FileNotFoundException` ⇒ 蕾忍每张牌 `Any()` 全是 null；
3. `LoadStrip()`：蕾忍 loc 的 key 带前缀（`LEX_NINJA2_CARD_LE_LI_SU.title`）⇒ 载入时剥掉，才和 `Snake(类名)` 对得上；`KFC`（→`K_F_C`）与 `Wuppy` 进 `NameOverride`；
4. **`UnsafeToInstantiate` + `CardMetaFromIl`**：蕾忍的牌**不能实例化**（`CanonicalVars` → RitsuLib 配置 → `Godot.OS.GetCmdlineArgs()` → 没加载 Godot 原生 ⇒ **0xC0000005 直接把 wiki-dump 进程打死**，托管 catch 拦不住）⇒ 费用 / 牌型 / X 费从构造函数 IL 里读（`base(cost, (CardType)n, …)` 的常量 + `HasEnergyCostX` 的 `ldc.i4.1; ret`）。附了一个正经的 OpCode 表 IL 走查器 `WalkIl`；
5. `LoadRuntimeLoc`：反射 6 个 loc 注入类（`ChefLoc` / `LexNinjaLoc` / `LexHandLoc` / `LexJiahaoLoc` / `LexMuLoc` / `LexNinjaEncounters`）的静态字典 → 写进 data.json 的 **`runtimeLoc`**（41+20 条）并并进 Monsters/Powers（`*_BOSS.special` 才解析得出来）；
6. 蕾忍的卡组 / 遗物登记在**散装** `Deck` / `Relics` 上（`DeckByAct` / `RelicsByAct` 是空的）⇒ 仅对 `onlyAct >= 0` 的蕾忍做兜底（原版角色那几处「空壳幕」靠的就是空卡组，不能被填上）；姆忍没有剧本 ⇒ 空判断看三个字段；
7. `CharacterName` → `LEXNINJA*` = 蕾忍；`MainDesign` 加 5 行（名字 + 遭遇 id）；
8. `--probe-ninja` 诊断开关（打印 `Any(LeLiSu)` 这类解析结果）。

生成器改了 6 个文件（都保持 UTF-8 **BOM**）：hp 表加 5 行（前四只 68；**厨忍填 170** ⇒ 公式 170+120+180×2 = 650）；`make-bosses-md` 加「蕾忍」到 `$charOrder`/`$charShort` + `Fight-Cmd`（`*_ENCOUNTER` 不再拼一次）+ Key 列对蕾忍显示 `LEXNINJA_*`（新增 `rosterKey`）；`build-site` / `make-markdown` / `make-markdown-en` 三处 `-match '_ENCOUNTER$'` + `runtimeLoc` 并进死亡提示表 + `$encSet` 白名单；支配表加一行蕾忍；`全部 42 只 Boss` 改成 `$designs.Count`；`i18n-en.json` 加 `chars/designs` 蕾忍 + **41 条回合备注英译** + `no_energy`。

**验证**：
- 三目标 115/113/111 各 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1392  OK`；已装机
- 重启复验（00:43 启动，PID 46020，游戏留着给用户测）：
  `Mod loaded!（补丁目标 374 个，失败补丁类 13 个）`、`构建：v0.2.1392 / …`、
  **`蕾忍 4 只：遭遇文案 + 支配文案已注入（encounters/ascension）`**（＝新补的 loc 在游戏里真的挂上了）、
  4 只各自的 `本地化文本已注入（monsters/powers）` + 厨忍的 `（monsters/powers/encounters）`、godot `[ERROR]` 只有 2 条（SpireAdvisor）
- dump：`OK: 12 个角色定义`（7 + 5）、`雷忍 LEXNINJA_BLADE → 刀忍（第 1 幕）` …5 条全在、`注意：有 N 个类型没查到中文名` 归零
- `build-site`: `bosses=12 acts=24 designs=48 (main 22 + variant 26)`、`death messages: 54 encounters`、无 WARN
- `make-markdown`: `设计 48 套`；`make-bosses-md`: `档位 48 个（一层 13 / 二层 15 / 三层 20）`；`make-markdown-en`: `designs 48` + `all strings translated`；`make-xlsx`: `总表 48 行`
- 抽查 `docs/wiki/boss-table.md` 刀忍那节：`fight BLADE_NINJA_ENCOUNTER`、死亡提示「{character}被**{encounter}**握了握手…」、血量 **188**、卡组 4 张、特殊效果正文都对

---

# 状态（2026-12-17，v0.2.1391 —— 厨忍专场：8 条改动）

## ✅ 本版（v0.2.1389 → 1390 → 1391）

用户 8 条需求，全部是厨忍 / 蕾忍系：

| # | 需求（用户原话） | 落点 |
| --- | --- | --- |
| 1 | 厨忍血量固定 650 | `Core/ChefNinjaDef.cs`：`FixedHp = 650`，`BaseHp/AscendedHp/DreadHp` 全 = 650，`HpFor()` 直接 `return FixedHp`（不再叠涅奥祝福 / 变体 / 进阶 / 恐惧加成）；`ChefNinjaBoss.MinInitialHp/MaxInitialHp` 都读它；`ChefMechanics.EnsureHp` 只在**第一次**校正（`LastHp >= 0` 就直接返回）⇒ 之后击杀加的血量上限不再被压回 650 |
| 2 | 特殊效果框往上挪（太长） | `UI/BossSpecialTip.cs`：`UsesLongSpecialText` 增加 `typeof(Powers.ChefKfcPower)` ⇒ 走 `BossUiTuning.BrewSpecialY`（默认 −120） |
| 3 | 拦掉原版抽牌 / 印牌 / 捞牌 | `Patches/NinjaBossNoDrawPrintPatch.cs`：本轮**新增** `DrawWithoutBlockingOnOtherPlayers`（不阻塞版抽牌）、`Add(card(s), PileType.Hand, …)`（捞牌，单张 + 批量）、`GiveToAnotherPlayer`（收牌人是蕾忍且进手牌 ⇒ 等同捞牌）；原有 `Draw`×2 + `AddGeneratedCard(s)ToCombat` 仍在 |
| 4 | 多人时厨忍用「狂宴 / 暗魂影术黑字斩」斩杀**真人**（随从不算）要真加最大生命 | `Core/ChefMechanics.cs` 新 `ChefKillBonusPatch`（`PlayOne` 前缀 + 收尾）：`Feed` / `DarkSoulCut` 打出前记 `HpBefore` 与存活真人集合；打完若原版没加最大生命、且至少 1 名真人死了 ⇒ `CreatureCmd.GainMaxHp(self, 牌面增益)`（`DynamicVars` 里找 `MaxHp/MaxHpVar/HitPoint/HpGain/MaxHpGain`，兜底 3） |
| 5 | X 费花光冰淇淋攒的能量后，下回合不该再留着 | `Monsters/CharBossMonster.cs`：出牌扣费改成 `spendEnergy = play.Cost`，X 费牌（`BossScriptPlanner.IsXCost`）取 `max(play.Cost, 当前能量)`；`History.EnergySpent` 同步用 `spendEnergy` ⇒ 冰激凌（`ShouldPlayerResetEnergy == false`）那条 `carry = Energy` 拿到的是 0 |
| 6 | 特殊效果里加「有格挡时用格挡挡失去生命」（照炼药猎，描述顶行） | `Patches/BrewerBossBlockableHpLossPatch.cs`：`IsBrewerBoss` 增加 `creature.Monster is ChefNinjaBoss`；`ChefMechanics.ChefLoc` 的 `CHEF_NINJA_BOSS.special` 与 `CHEF_KFC_POWER.description` 都**顶上加一行**「每当蕾忍在拥有格挡时将要失去生命，改为使用等量格挡抵消伤害。」 |
| 7 | 联机时无论哪层蕾忍都最右（最晚出手） | `Encounters/CharBossEncounters.cs`：`StationRank` 开头 `if (NinjaBossRules.IsNinjaFamilyBoss(monster)) return 9;` ⇒ 生成排序里蕾忍排最后（站位 `BossEnemySpreadPatch.PlacementRank` 随之最右） |
| 8 | 创意工坊描述文案 | `workshop/description.txt` 第 16 / 18 行换成用户给的新中文原话 + 对应英文（48 个 Boss / 13-15-20 / 7 观者 / 5 蕾忍 / 依赖 Boninall(3747526116) 或 Lamall(3747492505)、蕾忍(3747530622)）；`README.md` / `README_en.md` 计数同步改成 48 与 13/15/20 |

**踩坑（v0.2.1389 实机日志）**：还想拦 `CardPileCmd.AddToCombatAndPreview`（「印 N 张随机牌」），
三个版本里它都是**泛型方法** `AddToCombatAndPreview<T>(…) where T : CardModel` ⇒ Harmony 只能解析到开放泛型定义，
日志里出现 `补丁类 NinjaBossNoAddToCombatMany/SinglePatch 挂载失败 … Patching exception in method static Task …AddToCombatAndPreview(...)`。
**v0.2.1390 已删掉这两个补丁类**（它内部仍要落到已被拦的 `AddGeneratedCard(s)ToCombat` / `Add(…, Hand)` 上）。
> **规则备忘**：Harmony 不能给泛型方法定义打补丁 —— 目标解析成功但 `Patch()` 抛 `Patching exception`。

**验证（v0.2.1391，00:12 启动）**：
- 构建 115 / 113 / 111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1391 OK`
- `Mod loaded! Hooks active.（打上的补丁目标 374 个，失败补丁类 13 个）`（13 个＝本机一直以来的那批 `method null`，无新增）
- v0.2.1391 只多改一处：`CharBossMonster` 里 `History.EnergySpent` 的守卫从 `play.Cost > 0` 改成 `spendEnergy > 0`（X 费牌按真实花掉多少记账）
- godot.log 仅 2 条 `[ERROR]`，都是别的 mod（`mods\SpireAdvisor\vocab\*.json`），与本模组无关
- `蕾忍类型解析层：已找到 LexNinja2（3.1.4.0）`、`蕾忍自检：5/5 只蕾忍 Boss 的遭遇模型已进 ModelDb`
- 厨忍三条接管日志照旧（佛和神呐 / 肯德基 / 本地化注入）
- 战斗级验证（650 血、特殊效果框位置、斩杀加血、X 费清零、最右站位）留给用户在游戏内 `fight CHEF_NINJA_ENCOUNTER` 实测

---

# 状态（2026-12-17，v0.2.1388 —— native port 阶段 C 完成：**5 只蕾忍全部本模组源码，作者二进制彻底删除**）

## ✅ 本版（v0.2.1388）

- **阶段 C 收尾完成**（长任务 goal 的最后一步）。
- 类名 / 能力名改回作者那套 ⇒ 模型 id 与文案键全部回到作者那套：
  | 我们的类 | 模型 id | 控制台 |
  | --- | --- | --- |
  | `BladeNinjaBoss` / `BladeNinjaEncounter` | `MONSTER.BLADE_NINJA_BOSS` / `ENCOUNTER.BLADE_NINJA_ENCOUNTER` | `fight BLADE_NINJA_ENCOUNTER` |
  | `HandNinjaBoss` / `HandNinjaEncounter` | `..._HAND_NINJA_...` | `fight HAND_NINJA_ENCOUNTER` |
  | `MuNinjaBoss` / `MuNinjaEncounter` | `..._MU_NINJA_...` | `fight MU_NINJA_ENCOUNTER` |
  | `JiahaoNinjaBoss` / `JiahaoNinjaEncounter` | `..._JIAHAO_NINJA_...` | `fight JIAHAO_NINJA_ENCOUNTER` |
  | `ChefNinjaBoss` / `ChefNinjaEncounter` | `..._CHEF_NINJA_...` | `fight CHEF_NINJA_ENCOUNTER` |
  能力同理：`NoRetaliationPower` / `AllHandsPower` / `SeeYouPower` / `HamoodBellyPower` / `HamoodCursePower` / `HamoodStarsPower` / `KelaPower`（id 也回到作者那套，文案键跟着回来）。
- 新 `src/Hooks/Core/NinjaDominions.cs`（`#if STS2_113`）：四个恐惧支配模型 `LexNinjaDominion`（3 张攻击牌 ⇒ 全员 +1 力量）/ `HandNinjaDominion`（回合开始塞蚊子手）/ `MuNinjaDominion` + `NinjaMuDread`（第 1、2 回合塞哈姆杀所有）/ `JiahaoNinjaDominion`（回合结束 2 层脆弱）；四个遭遇的 `GetDominion()` 直接返回它们。
- **删掉**：`Core/NinjaAddonLoader.cs`、`Core/NinjaBossOverrides.cs`、`Patches/NinjaBossPatches.cs`、`install-mod.bat` 里蕾忍附属那一段、`vendor/CharBossesNinja`、`vendor/CharBossesChef`、装机目录的 `CharBossesNinja.dll.bin` / `CharBossesChef.dll.bin`。
- `Patches/NinjaAddonLoaderPatch.cs` 改写：`NinjaNativeTryLoadPatch` / `NinjaNativeModelDbPatch` → `NinjaNativeInstall.InstallAll()`（只挂三个运行时补丁：厨忍的佛和神呐+肯德基、姆忍的哈姆杀所有、蕾克拉忍术扣费）+ `NinjaNativeSelfCheck.Log()`（5 只遭遇模型自检）。`NinjaKela.InstallNinjutsuPatch` 加了幂等护栏。
- **实机验证（23:49 启动）**：
  - `蕾忍类型解析层：已找到 LexNinja2（3.1.4.0）`
  - `蕾克拉：忍术扣费已接管（NinjutsuCard.Ninjutsu 前缀）`
  - `姆忍：已接管「哈姆杀所有」的回合结束爆炸（她免疫，其余单位吃 999 / 多人 9999）`
  - `蕾忍自检：5/5 只蕾忍 Boss 的遭遇模型已进 ModelDb（…5 只全部已登记）`
  - godot.log **零 ERROR**（没有重复模型 id、没有找不到的补丁目标）。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1388 OK`；装机目录只剩三份 Impl `.dll.bin`。

## 📌 长任务结论

`docs/plans/ninja-native-port.md` 三个阶段（A 厨忍 / B-1~B-4 四只蕾忍 / C 收尾）全部完成：
5 只蕾忍 Boss 的数值、剧本、遗物、机制、文案、恐惧支配**全部在本模组源码里**，只在装了 `LexNinja2` 时进候选池；
作者的 `CharBossesNinja` / `CharBossesChef` 二进制不再需要（vendor 与装机目录都已删除）。

# 状态（2026-12-17，v0.2.1386 / 1387 —— native port 阶段 B-4：姆忍；**5 只蕾忍全部迁完**）

## ✅ 本版（v0.2.1386 + v0.2.1387）

- **姆忍 `LEXNINJA_MU`** 变成本模组自己的实现（阶段 B-4，最后一只）。
- 新文件：
  | 文件 | 内容 |
  | --- | --- |
  | `Core/LexMuNinjaDef.cs` | **48 张牌库**（内容 40 + 4 打击 4 防御散开）、优先级（作者六组筛到牌库里还在的 + 打击/防御）、遗物 藕盒/音叉/棱彩宝石/宾邦/剃刀牙/多利之镜、进阶 8 奥利哈钢 9 水银沙漏、能量 3、手牌 5、角色基础 68 ⇒ **涅奥口径 368**；**没有逐回合剧本** |
  | `Core/LexMuNinjaMechanics.cs` | 锁资源（辉星 999 写入 + `PlayerCombatState.Stars` getter 拦截、`LexKela.Set(999)`、三颗徽章）、多人连带（每倒一名蕾忍队友 +5 力量/+5 敏捷）、**哈姆杀所有**（`HamoodKillAll.OnTurnEndInHand` 前缀：她免疫、其余非宠物单位吃 999 / 多人 9999）、**999 致死意图**（`PublishVanillaIntents` 后缀补 `DeathBlowIntent`）、`LexMuLoc` |
  | `Powers/LexMuPowers.cs` | `LexMuHamoodBellyPower`（挨攻击牌伤害 ⇒ `NinjaMuCompat.Wheel`）、`LexMuHamoodCursePower`、`LexMuHamoodStarsPower`（图标借好奇灯泡 / 原版辉星） |
  | `Monsters` / `Encounters` | `LexMuNinjaBoss`、`LexMuNinjaEncounter`（`TierAct => 1`，恐惧支配按名借用附属的 `MuNinjaDominion`） |
- `NinjaMuCompat.Wheel(boss)` 抽出成公共入口（死亡轮盘主体）；`NinjaMuCompat` 的 `IsMu`（按 `Def.Key`）照样认我们这只。
- v0.2.1387 修：`HamoodKillAll.OnTurnEndInHand` 是 `protected Task OnTurnEndInHand(PlayerChoiceContext)`（带一个参数）⇒ 按无参找会落空（首启日志实证）。
- **实机验证（23:42 启动）**：`姆忍：已接管「哈姆杀所有」的回合结束爆炸`、`姆忍：死亡轮盘已接管`、`姆忍：本地化文本已注入`、五只文本全注入、附属 4/4 自检仍通过、godot.log **零 ERROR**。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1387 OK`。
- 控制台打新姆忍：`fight LEX_MU_NINJA_ENCOUNTER`。
- ★ **5 只蕾忍（刀忍 / 手忍 / 姆忍 / 嘉豪 / 厨忍）现在全是本模组自己的实现**（阶段 A + B 完成）。
- 下一步（阶段 C）：把我们的类名改回作者那套（`BladeNinjaBoss` / `BladeNinjaEncounter` …，模型 id 也随之回到 `BLADE_NINJA_*`）、
  删掉 `NinjaAddonLoader` 与 vendored `CharBossesNinja.dll`、自己注册四个恐惧支配模型、清掉 `NinjaBossOverrides` 里对附属的改造。

# 状态（2026-12-17，v0.2.1385 —— native port 阶段 B-3：手忍）

## ✅ 本版（v0.2.1385）

- **手忍 `LEXNINJA_HAND`** 变成本模组自己的实现（阶段 B-3；B-1 刀忍 v0.2.1383 / B-2 嘉豪 v0.2.1384）。
- 新文件：
  | 文件 | 内容 |
  | --- | --- |
  | `Core/LexHandNinjaDef.cs` | 11 回合剧本（循环 7~11）、遗物 藕盒/毒素之蛋/冻结之蛋/熔火之蛋/佩尔之肉/闪亮口红、优先序 11 条、能量 3、手牌 5、角色基础 68 ⇒ **涅奥口径 368**；`HandUpgradeEntries`（回合开始补升级的牌名片段） |
  | `Core/LexHandNinjaMechanics.cs` | **得到所有手**：手系忍术判定（`NinjaKeyword.Hand` 关键字运行期取）、出牌后计数、每 10 张偷 1 张（抽牌堆优先、空了看弃牌堆、下标 `(计数+已偷×3)%N` 确定）、50 伤害或 50 灾厄后还牌、`Creature.LoseHpInternal` 伤害记账（0.113 HpLossResult / 老签名各一份）、灾厄差额记账、回合开始补升级、能力条层数与被拿走清单同步、`LexHandLoc` |
  | `Powers/LexHandAllHandsPower` | 特殊效果（层数 = 已打出张数；`StolenCards` 给说明框清单用） |
  | `Monsters` / `Encounters` | `LexHandNinjaBoss`、`LexHandNinjaEncounter`（`TierAct => 1`，恐惧支配按名借用附属的 `HandNinjaDominion`） |
- `UI/BossStealVfx.PlayFor(boss, card)` 新增直接入口（native 偷牌后直接调，和附属那只共用同一套演出）；`NinjaHandStolen` 现在也认 `LEX_HAND_ALL_HANDS_POWER`。
- `BossKeys`：`LEXNINJA_HAND`（角色 7 / 第二幕 1 号）、`EncounterOf` 分支、别名 `LEX_HAND_NINJA` / `HAND_NINJA`、`NinjaRoster(1)` = 手忍。
- **实机验证（23:35 启动）**：`手忍：本地化文本已注入（monsters/powers）`、其余三只也照常、附属 `4/4` 自检通过、godot.log **零 ERROR**。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1385 OK`。
- 控制台打新手忍：`fight LEX_HAND_NINJA_ENCOUNTER`。
- 下一步：B-4 姆忍（最大的一只：48 张卡组 / 死亡轮盘 / 哈姆的哈贝贝 / 资源锁 999 / 恐惧塞诅咒）→ 阶段 C。

# 状态（2026-12-17，v0.2.1384 —— native port 阶段 B-2：嘉豪）

## ✅ 本版（v0.2.1384）

- **嘉豪 `LEXNINJA_JIAHAO`** 变成本模组自己的实现（阶段 B-2；阶段 B-1 刀忍在 v0.2.1383）。
- 新文件：
  | 文件 | 内容 |
  | --- | --- |
  | `Core/LexJiahaoNinjaDef.cs` | 定义：11 回合剧本（循环 7~11）、**T1 按用户口述重写**（放血 → 双持+ → 艾伦·沃克+ → 握握手+ → 重振精神 → 艾伦·沃克+ ×2 摆手里不出）、遗物 藕盒/灯笼/棱彩宝石/骇人头盔/钗/准备背包（**准备背包挪到钗后面**）、优先序 20 条、能量 4、手牌 5、角色基础 68 ⇒ **涅奥口径 548** |
  | `Core/LexJiahaoMechanics.cs` | 回合结算（特殊效果 Power / 太痛苦了 / 恐惧遗物 钨合金棍）、**I SEE YOU**（出牌前拍快照 → 出牌后扫描 → 新生成的牌复制给所有真人玩家抽牌堆顶 + 预览）、**佛和神呐按剧本固定给食物**（T2 第 1 张勒里酥其余大香蕉 / T7·T9·T11 勒里酥；手里已有食物就沿用）、`LexJiahaoLoc` |
  | `Powers/LexJiahaoSeeYouPower` | 特殊效果载体（层数 1） |
  | `Monsters` / `Encounters` | `LexJiahaoNinjaBoss`、`LexJiahaoNinjaEncounter`（`TierAct => 2`，恐惧支配按名借用附属的 `JiahaoNinjaDominion`） |
- 佛和神呐的截断前缀（`ChefMechanics.GodAndBuddhaPrefix`，Priority.High）改成覆盖**所有蕾忍系** Boss：厨忍播语音、嘉豪静默截断（食物由我们自己补）。
- `BossKeys`：`LEXNINJA_JIAHAO`（角色 7 / 第三幕 / 2 号）、`EncounterOf` 分支、`EncounterKeyAlias`（`LEX_JIAHAO_NINJA` / `JIAHAO_NINJA` → `LEXNINJA_JIAHAO`）、`NinjaRoster(2)` = 厨忍 + 嘉豪。
- **实机验证（23:30 启动）**：`嘉豪：本地化文本已注入（monsters/powers）`、附属 `4/4` 自检仍通过、godot.log **零 ERROR**。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1384 OK`。
- 控制台打新嘉豪：`fight LEX_JIAHAO_NINJA_ENCOUNTER`（附属那只还占着 `JIAHAO_NINJA_ENCOUNTER`）。
- 下一步：B-3 手忍 → B-4 姆忍 → 阶段 C（类名改回 + 删附属 + 我们自己的支配模型）。

# 状态（2026-12-17，v0.2.1383 —— native port 阶段 B-1：刀忍）

## ✅ 本版（v0.2.1383）

- **刀忍 `LEXNINJA_BLADE` 变成本模组自己的实现**（计划 `docs/plans/ninja-native-port.md` 阶段 B-1）。
- 新文件：
  | 文件 | 内容 |
  | --- | --- |
  | `Core/NinjaRuntime.cs` | 蕾忍系公共账本：`NinjaBossState`、`NinjaStates`（Of / NoteAttack / ConsumeAttack）、`NinjaShared`（锁定玩家 / 真人玩家 / 手牌 / ApplyPower / 太痛苦了 / 恐惧判定 / 挂遗物） |
  | `Core/LexBladeNinjaDef.cs` | 刀忍定义：12 回合剧本（循环 8~12）、遗物 藕盒+餐券+永冻冰晶、进阶 8（暗秽爬行+护喉甲）/ 9（岚刀一直切+岚刀）、优先序 10 条、角色基础 68 ⇒ **涅奥口径 188** |
  | `Core/LexBladeNinjaMechanics.cs` | 回合结算（特殊效果 Power / 太痛苦了 / 恐惧遗物 手里剑+苦无 / 握握手·暗秽爬行·人民收米术 回合升级 / 冷却同步）、攻击牌记账、`我们谁也别还手`（敌方回合结束判定：冷却递减 → 玩家没打攻击牌 ⇒ 玩家 1 层无实体 + 蕾忍 2 层 + 3 回合冷却）、`LexNinjaLoc` |
  | `Powers/NinjaFamilyPowers.cs` | `NinjaKelaPower`（蕾克拉展示）、`LexBladeNoRetaliationPower`（特殊效果 + 冷却数字） |
  | `Core/NinjaDominion.cs` | 恐惧模式「蕾忍的支配」记账 —— 阶段 B 期间转发给附属那只 `LexNinjaDominion`（阶段 C 换我们自己的模型） |
  | `Monsters/CharacterBosses.cs` | `LexBladeNinjaBoss`（`DefSource` / `HasDeathSfx=false` / HP 走 `NinjaBossRules.HpFor`） |
  | `Encounters/CharBossEncounters.cs` | `LexBladeNinjaEncounter`（`TierAct => 0`；`#if STS2_113` 的 `GetDominion()` 按名找附属的 `LexNinjaDominion`） |
- ⚠ **类名带 `Lex` 前缀**：作者的附属仍加载（另外 3 只蕾忍还在用它），它占着 `MONSTER.BLADE_NINJA_BOSS` /
  `ENCOUNTER.BLADE_NINJA_ENCOUNTER` ⇒ 我们的新类只能换 id（`LEX_BLADE_NINJA_*`）才能共存。
  **控制台打我们的新刀忍：`fight LEX_BLADE_NINJA_ENCOUNTER`**（`fight BLADE_NINJA_ENCOUNTER` 打到的还是附属那只）。
  阶段 C 删掉附属后把类名改回 `BladeNinjaBoss` / `BladeNinjaEncounter`。
- 判据统一：`NinjaBossRules.IsNativeNinjaBoss`（厨忍 + 刀忍）并进 `IsNinjaFamilyBoss/Player`；
  抽牌印牌拦截、蕾克拉（忍术扣费 / 藕盒 / 回合返还 / 显示对齐 / 徽章）、`我们谁也别还手` 的 2 层无实体、磨刀/岚刀预览
  全部跟着走「蕾忍系」。`NinjaKela.Mirror` 认 `KelaPower` / `ChefKelaPower` / `NinjaKelaPower`；
  `NinjaKela.ResetCooldown` 对 native 蕾忍清我们自己的 `NinjaStates` 冷却。
- 实机验证（23:24 启动）：`刀忍：本地化文本已注入（monsters/powers）`、`厨忍：…`、附属 `4/4 蕾忍 Boss 遭遇已进 ModelDb`、
  godot.log **零 ERROR**（没有模型 id 冲突）。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1383 OK`。
- 下一步：B-2 嘉豪 → B-3 手忍 → B-4 姆忍 → 阶段 C（改名 + 删附属 + 我们自己的支配模型）。

# 状态（2026-12-17，v0.2.1382 —— native port 阶段 A：厨忍变成本模组自己的代码）

## ✅ 本版（v0.2.1382）

- 用户：「AB 都做，立长任务，直到做完」⇒ 已立长任务（goal），计划见 `docs/plans/ninja-native-port.md`。
- **阶段 A 完成：厨忍不再加载作者的 `CharBossesChef.dll`**，整套搬成本模组源码：
  | 文件 | 内容 |
  | --- | --- |
  | `Core/NinjaTypes.cs` | 蕾忍（LexNinja2）类型的**运行期解析层**（`T("LeLiSu")` / `Any(...)`；只缓存找到的；`Available` 总闸门） |
  | `Core/ChefNinjaDef.cs` | 定义：Key `LEXNINJA_CHEF`、血量 500 / 进阶9 550 / 恐惧 600（作者口径）、能量 3、手牌 7、涅奥的祝福、卡组 19、遗物 12、优先序 17、**剧本 11 回合（T1~T11，第 8 回合起 4 回合循环）** |
  | `Core/ChefMechanics.cs` | 回合开始（血量收口 / 展示 buff / 太痛苦了 / 开饭登记 / 黑字斩 3 次上限）、进食增益（肯德基 10 条）、开饭播报、印牌拦截、佛和神呐不随机、肯德基遗物不发牌、克隆附魔、遗物顺序、`ChefLoc` 本地化注入 |
  | `Powers/ChefPowers.cs` | `ChefKfcPower` / `ChefKelaPower` + 图标（蕾克拉借蕾忍那张、肯德基借「好奇」灯泡） |
  | `Monsters/CharacterBosses.cs` | `ChefNinjaBoss : CharBossMonster`（`DefSource` / `HasDeathSfx=false` / HP 走 `HpFor`） |
  | `Encounters/CharBossEncounters.cs` | `ChefNinjaEncounter : CharBossEncounterBase<ChefNinjaBoss>`（`TierAct => 2`；类名决定 id `CHEF_NINJA_ENCOUNTER`） |
  | `Core/BossKeys.cs` | `All` 里登记（角色下标 **7** = 蕾忍、第三幕、1 号）；`EncounterOf` 加分支；`EncounterKeyAlias` 把 `CHEF_NINJA_ENCOUNTER` 对到 `LEXNINJA_CHEF`；`RosterFor(2)` 末尾 `NinjaRoster()`（**装了 LexNinja2 才进候选池**） |
- 删掉的东西：`Core/ChefAddonLoader.cs`、`install-mod.bat` 里的 `CharBossesChef.dll.bin` 那一段、装机目录里遗留的 `CharBossesChef.dll.bin`。
  （`vendor\CharBossesChef\CharBossesChef.dll` 留作备份，不再安装。）
- **实机验证（23:15 启动，游戏现开着）**：
  - `蕾忍类型解析层：已找到 LexNinja2（3.1.4.0）`
  - `厨忍：已接管「佛和神呐」的随机发食物（厨忍手里不随机，只播语音）`
  - `厨忍：肯德基遗物：厨忍身上不再自己发牌（只播语音）`
  - `厨忍：本地化文本已注入（monsters/powers/encounters）`
  - `内置蕾忍附属自检：4/4 只蕾忍 Boss 的遭遇模型已进 ModelDb`；godot.log **零 ERROR**。
- 顺带发现（用户这一次的实际对局，v0.2.1381 老版本）：厨忍那场**卡在「回合收尾完成(第 5 回合)」**，
  看门狗刷 `⚠ 战斗 72 秒没有任何推进`。高度怀疑作者用的 `CardCmd.TransformTo<YiCut>` 在 0.115 上**不是泛型**
  （`TransformTo(CardModel, CardPreviewStyle)`，没有 `<T>` 重载）⇒ 第 4 次黑字斩那一刻抛 `MissingMethodException`。
  我们这边改成 `CardCmd.Transform(原牌, 新造的一字切, CardPreviewStyle.HorizontalLayout)`，应该顺手修掉了 —— **待实测确认**。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1382 OK`。
- 下一步：阶段 B（4 只蕾忍：刀忍 → 嘉豪 → 手忍 → 姆忍）。厨忍血量口径还等用户一句话（保留作者 500 / 换涅奥口径 548）。

# 状态（2026-12-17，v0.2.1381 —— 厨忍的败北彩蛋落地）

## ✅ 本版（v0.2.1381）

- 用户转述作者（雨烟）的话：「狂宴和黑字斩彩蛋写了但是触发不了」「技术力不够」，让找出来并做出来。
- **找到了**（`.tmp/chef-src/ChefLoss.cs`，作者自己写的两段）：
  - `ChefKillWatch`：`Hook.AfterCardPlayed` 后缀，`cardPlay.Player.Creature.Monster is ChefNinjaBoss` +
    牌是 `Feed`（原版「狂宴」`MegaCrit.Sts2.Core.Models.Cards.Feed`）或 `DarkSoulCut`（暗魂影术黑字斩）+
    `victim.Creature.CurrentHp <= 0` ⇒ `ChefLoss.Cooked = true`；
  - `ChefLossLine`：`EncounterModel.GetLossMessageFor` 后缀，`__instance is ChefNinjaEncounter && Cooked`
    ⇒ 换成 `encounters` 表的 `CHEF_NINJA_ENCOUNTER.loss_cooked`（`{character}竟成为了厨师长的食材。`）。
  - 普通那句是 `CHEF_NINJA_ENCOUNTER.loss`（`{character}被蕾忍用食物淹没。`），两条都在附属的 `LocInject` 里。
- **我们重做了一遍**（不改作者二进制）：`Patches/BossLossMessagePatches.ApplyChefCookedMessage`，
  判据改用我们自己已经验证过的链子 —— `Hook.AfterDamageGiven` → `Core/BossKillerTracker`
  （狩猎 / 回响斩击那两句死提示就是这条路）：
  1. `IsDeathCombat(遭遇)`（不然结算 / 历史界面会把本局每场都改写）；
  2. 遭遇 `CHEF_NINJA_ENCOUNTER`；
  3. 新增 `BossKillerTracker.KillerCardTypeOf(character)`（凶手牌的**类型名**；`Feed` / `DarkSoulCut` 白名单，
     跨模组不必硬编码 entry）⇒ 命中就换 `loss_cooked`。
  - 两种落空都打日志：`最后一下没有凶手牌（灼伤/虚空…）` / `凶手牌 = XXX（不是狂宴/黑字斩）`，下次一眼定位。
- 另：`观者 boss` 与 4 只蕾忍的做法是同一套（`BossDefinition` + 运行时按名解析 + 候选池门控），
  差别只是工程量（见 `docs/plans/ninja-native-port.md`）。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1381 OK`（已装机）。

# 状态（2026-12-17，v0.2.1380 —— 并入第 5 只蕾忍「厨忍」CharBossesChef v0.1.0）

## ✅ 本版（v0.2.1379 + v0.2.1380）

- 用户：「那个作者又做了 1 个 boss：厨忍 CharBossesChef_v0.1.0 也加进来」→ 照 `NinjaAddonLoader` 同一套做法并入：
  - `vendor\CharBossesChef\CharBossesChef.dll`（作者原样二进制，sha256 `E3F77412FB08623B4244C26897EA2A27CD3FE31D7D81F1E070CB5D0B3CB34990`，45 568 字节）；
   作者的源码存到 `.tmp/chef-src/`（只作参考，不参与编译）。
  - `install-mod.bat`：装成 `CharBossesChef.dll.bin`（和蕾忍附属同一个 `.dll.bin` 命名约定）。
  - 新 `src/Hooks/Core/ChefAddonLoader.cs`：等 `LexNinja2` 加载完 → 载进同一个 ALC → `AssociateAssemblyWithMod` →
    反射调 `CharBossesChef.Plugin.Initialize()`；**独立版还在 mods 目录时故意跳过内置版**（避免两份同名程序集重复注册）。
  - 三个触发点都挂上（`ModManager.TryLoadMod` 后缀 / `SetLanguageInternal` 后缀 / `ModelDb.Init` 后缀）。
  - `NinjaBossRules.IsNinjaFamilyBoss`（`CharBossesNinja` + `CharBossesChef`）—— 蕾克拉那几条（忍术扣费 / 藕盒 +
    回合返还 / 显示对齐 / 徽章）改用「蕾忍系」判据；`NinjaKela.Mirror` 认 `KelaPower` 也认厨忍的 `ChefKelaPower`；
    「清冷却」只对那 4 只蕾忍生效。`PinnedActByKey` 加 `LEXNINJA_CHEF = 2`（第三幕）。
  - v0.2.1380 修自检：改用 `ModelDb.GetId(ChefNinjaEncounter)` 查，不再走 `BossKeys.EncounterOf`（后者被附属挂了后缀，
    扫不到就 `new` 一个遭遇实例 ⇒ 构造即登记 ⇒ `DuplicateModelException`，v0.2.1379 实测）。
- **实机验证（用户删掉独立版文件夹后，22:57 启动）**：
  - `内置厨忍附属：已载入 CharBossesChef 0.0.0.0（触发点=ModManager.TryLoadMod 后缀，文件=…\CharBossesChef.dll.bin）`
  - `内置厨忍附属：厨忍 Boss 已启用（第三幕，来自 CharBossesChef v0.1.0）`
  - `内置厨忍附属自检：LEXNINJA_CHEF 的遭遇 CHEF_NINJA_ENCOUNTER 已进 ModelDb`
  - godot.log：`Associated assembly CharBossesChef … with mod CharacterBosses`、`[ChefNinja] 剧本自检：11 个回合，循环从第 8 回合起`；
    内置 4 只蕾忍仍然 4/4 登记。零 ERROR。
- 用户随后提出：**要把 5 只蕾忍 Boss 彻底变成本模组自己的代码（像观者 Boss 那样）** ⇒ 计划与清单写进
  `docs/plans/ninja-native-port.md`（阶段 A 厨忍有源码最好迁；阶段 B 4 只蕾忍只有反编译，按 刀→嘉豪→手→姆 一只只来）。
- 构建 115/113/111 均 **0 错误**；`[verify] 3 份实现的版本串都是 v0.2.1380 OK`。

# 状态（2026-12-17，v0.2.1378 —— 恐惧模式后加的遗物也要给属性）

## ✅ 本版（v0.2.1378）

- 用户：「手忍恐惧模式加的金刚杵和意外光滑的石头没有给他力量和敏捷」。
- **根因**：这两件遗物在恐惧模式里是**追加**到 `shadow.Relics` 的（时机晚于「战斗开始」那轮补触发）⇒
  `GrantVajraStrengthAtCombatStart` / `GrantOddlySmoothStoneDexterityAtCombatStart` 当场扫不到遗物，
  直接 `return`，整场都没补上（普通难度下遗物在建影子玩家时就有了，所以一直没暴露）。
- **修法**（`src/Hooks/Core/BossHookBridge.SideTurn.cs`）：
  - 新增账本 `StartRelicGranted`（`(Boss, 遗物 entry)`，每场各补一次）+ `StartRelics` 表；
  - 新增 `EnsureStartRelics(boss)`（同步、fire-and-forget）：遗物在栏里而这一场还没补过 ⇒ 立刻补；
  - 战斗开始那两个函数改成「先在账本里占位再调 `ApplyStartRelic`」，与每帧兜底共用账本 ⇒ 绝不补两次；
  - 日志分两种：`战斗开始给 +1 力量` / `战斗开始后才出现在遗物栏 ⇒ 现在补 +1 力量`。
- 挂点：`src/Hooks/Patches/BossFrameTickPatch.cs`（和 `NinjaKela.Mirror` / `BossWuppy.Tick` 同一批）。
- 构建 115/113/111 均 **0 错误**；`install-mod.bat` 校验 `[verify] 3 份实现的版本串都是 v0.2.1378 OK`（已装机）。

# 状态（2026-12-17，v0.2.1377 —— 瓦皮不吃群攻双份）

## ✅ 本版（v0.2.1377）

- 用户反馈：「群攻牌会错误的使瓦皮受到双倍伤害。应该像奥斯提一样不受群攻影响（不可被选中，只会承伤）」。
- **原因**：瓦皮在 v0.2.1374 被移出 `BossShadowPets.Known` 后重新成了「可命中目标」，
  而它同时又有《瓦皮的忠诚》把主人的伤害吸过来 ⇒ 一张群攻打两遍（一遍打主人被转嫁、一遍直接打瓦皮）。
- **修法**（照奥斯提那一套，`src/Hooks/Patches/CombatSidePatches.cs`）：
  - `ShadowPetNotHittablePatch`（`CombatState.HittableEnemies`）：`|| BossWuppy.IsBossWuppy(creature)` 一起摘掉；
  - `ShadowPetNotAnOpponentPatch`（`CombatState.GetOpponentsOf`）：`&& !IsBossWuppy(each)`（随机/弹跳靶也不选它）；
  - `SpireAdvisorUnselectablePetPatch`：改回「不可选中」（v0.2.1374 那条 false 撤回）。
  - **不动 `Known`**（不进 `Known` 那两条「不可命中 / 伤害按 0」），所以转嫁过来的伤害照常结算 —— 只承伤、不可选中。
- 构建 115/113/111 均 **0 错误**；`install-mod.bat` 校验 `[verify] 3 份实现的版本串都是 v0.2.1377 OK`（已装机）。

# 状态（2026-12-17，v0.2.1376 —— 瓦皮血条跟到左边去了）

## ✅ 本版（v0.2.1376）

- 用户反馈：「瓦皮看着在左边但血条和储君的重叠了」（截图里立绘在左、血条 0/60 + 爪牙/无瑕图标压在储君血条上）。
- **根因**：`NCreature : Control` —— **血条 / 名字牌 / 能力栏是 NCreature 这个 Control 的子节点**，
  立绘在 `Body`（Node2D）里。v0.2.1371–1375 只挪了 `Body.GlobalPosition` ⇒ 立绘走、血条留。
- **修法**：`BossWuppy.TryPos/TrySetPos` 改成**优先取/写 NCreature 这个 Control 自己的 GlobalPosition**
  （和 `BossOsty.MirrorAndPlace` 摆奥斯提 `ostyNode.GlobalPosition = bossNode.GlobalPosition + offset` 同一写法），
  Body 只作兜底。
- 构建 115/113/111 均 **0 错误**；`install-mod.bat` 校验 `[verify] 3 份实现的版本串都是 v0.2.1376 OK`（已装机）。

# 状态（2026-12-17，v0.2.1375 —— 瓦皮：血条 + 站位）

## ✅ 本版（v0.2.1375）

- 用户反馈（v0.2.1374 实测）：瓦皮**能正常受伤了**（遗物计数 42/60），但「瓦皮自己身下没有显示血条」，
  另外「再把它往左挪一点」。
- **根因**：日志 `瓦皮节点诊断: null 子节点=[]` —— `NCombatRoom.GetCreatureNode(瓦皮)` 一直返回 **null**
  （原版只给本地玩家自己的随从挂节点）⇒ `BossWuppy.Position` 整段早退，
  既没摆位也没点亮血条（屏幕上的位置其实是游戏给的出生点）。
- **修法**（`src/Hooks/Core/BossWuppy.cs`）：
  - 取节点改用 `BossOsty.NodeFor`（原版取不到 → 全树搜并校验 `Entity`）；
  - 每帧 `BossOsty.ForceVisible(petNode)` 点亮 `HealthBar (NCreatureStateDisplay)` 外层容器（和奥斯提同一套）；
  - 站位改用「奥斯提同款公式」：`-(主人Hitbox半宽 + Osty.MinOffset.Lerp(MaxOffset, hp/150).X)`，Y 取 `lerped.Y = -75`，
    再叠加 `LeftNudge = (-40, 0)`（用户要求「再往左挪一点」）；
    同一 Boss 同时有奥斯提时照奥斯提**实际**偏移再挪 `BothOffset = (-90, -40)`；
  - 节点诊断改成「节点真的存在那一帧」才打（原来第一帧必然是 null，等于没诊断过）；
    摆位日志带绝对坐标 `boss=/瓦皮=/→`（最多 6 条），方便下一轮微调。
- 构建 115/113/111 均 **0 错误**；`install-mod.bat` 校验 `[verify] 3 份实现的版本串都是 v0.2.1375 OK`（已装机）。

# 状态（2026-12-17，v0.2.1374 —— 轰击储的瓦皮能承伤了）

## ✅ 本版（v0.2.1374）

- **症状**：v0.2.1373 已让瓦皮 60/60、伤害也确实被《瓦皮的忠诚》吸过去，但掉血是 **0**：
  - `效果追踪 HP  WUPPY -0（格挡 0 HP 60/60）`
  - `⚠ 瓦皮 受到了伤害 0（实际掉血=0，致死=False） —— 有路径绕过了「不可命中」`
  ⇒ Boss 依旧打不死（用户：『和刚刚没有任何区别』）。
- **根因**：`BossShadowPets.Update` 把影子玩家的**所有**随从（除奥斯提）登记进 `Known`
  ⇒ `ShadowPetNeverHittablePatch`（`Hook.ShouldAllowHitting`）答「不可命中」
  ＋ `ShadowPetNoDamagePatch`（`Creature.LoseHpInternal` 前缀）把 `amount` 改成 0。
- **修法**：新增 `BossWuppy.IsBossWuppy(Creature)`（按 `WUPPY` 条目 / 名字「瓦皮」/ `WuppysLoyaltyPower` 认）。
  - `BossShadowPets`：瓦皮**不进 `Known`、不记 `OwnedBy`**，也不走 `MirrorPetOffset` 摆位（交给 `BossWuppy.Position`，
    免得两边每帧互相拽）；朝向、爪牙标记照旧。
  - `SpireAdvisorUnselectablePetPatch.UnselectableForPlayer`：瓦皮返回 false（AI 顾问可正常选它）。
  - 玩家的瓦皮不在影子玩家的 `Pets` 里 ⇒ 完全不受影响。
- 构建 115/113/111 全部 **0 错误**；`install-mod.bat` 校验 `[verify] 3 份实现的版本串都是 v0.2.1374 OK`（已装机）。

# 状态（2026-12-17，v0.2.1353 —— 蕾忍 4 只 Boss 改造**清单全部做完**）

## ✅ 本版（v0.2.1353，收尾）
> **手忍「得到所有手」拿牌动画**（`src/Hooks/UI/BossStealVfx.cs`）：给附属的
> `HandNinjaMechanic.StealOneAsync` 挂后置（异步方法的后置拿到的是返回的 Task ⇒ 接 continuation，
> 等它真拿完再读 `NinjaBossState.Stolen` 最后一张），然后用原版卡面节点
> （`BossHandCard.BuildCell`，同 `BossCardShowcase`）演一段：
> 从**玩家抽牌堆按钮**位置飞出（找不到就退回屏幕右下角）→ 0.38 s 补间到**她立绘上方** →
> 停 0.9 s 展示 → 淡出 + 缩小 + 往她那边收走 → 释放节点。纯展示，不碰任何牌堆数据。
> 装机 `[verify] 3 份实现的版本串都是 v0.2.1353  OK`；启动日志
> `手忍拿牌动画：已挂上（StealOneAsync 后置）`、`蕾克拉：忍术扣费已接管`、`姆忍 遗物 → …宾邦(BingBong)…`、
> `姆忍 卡组重建 → 48 张`，无异常。
> ⚠ 这段演出需要手忍实际打出 10 张手系忍术才会触发，本机没有那一场战斗日志 ⇒ **只验证了挂载与不报错，
>   没见过它长什么样**；用户看到后可以说要调（飞多快 / 停多久 / 从哪个牌堆飞）。

> ## 上一版（v0.2.1352）
> 牺牲意图根因修复（去重把 `SacrificeIntent`（继承 `BuffIntent`）当过重复品删了）+ 握握手握握双手 = 策略/强化/牺牲
> + 三条伤害预览（磨刀→刀系忍术 / 一字切→岚刀易伤 / 罗汉手按出牌时格挡含 6·9）+ 嘉豪艾伦·沃克 6 点无来源伤害
> + 手忍特殊效果说明框列出被拿走的牌。详见下面 1352 那一段。

# 状态（2026-12-17，v0.2.1352 —— 蕾忍改造收尾：意图修好 + 三条预览 + 艾伦沃克无来源伤害 + 手忍说明框）

## ✅ 本版（v0.2.1352）
> 1. **牺牲意图回归**（根因）：`BossIntentBuilder.DedupeBuffIntent` 用 `is BuffIntent` 去重，而
>    `SacrificeIntent : BuffIntent` ⇒ `[强化, 牺牲]` 里的牺牲被当成第二个强化删掉（友谊这类能力牌只剩强化）。
>    改成按 `IntentFamily(it) == "buff"` 判，牺牲/诱惑/审判/塞状态牌各自成家、不再被吞。
> 2. **握握手，握握双手** = 策略 + 强化 + 牺牲：进 `ForceDebuffCards`（策略）、`ForceBuffCards`（蕾克拉=强化）、
>    `SacrificeCards`（给自己也上虚弱=牺牲）。
> 3. **三条伤害预览**（`BossIntentBuilder.ViewDamage` / `BossScriptPlanner`）：
>    · 磨刀我杀他去 → 计划里排后面的**刀系忍术**加 `BladePowerUp`（2 / 升级 3），她已拿到那层 power 时不重复加；
>    · 岚刀（一字切之后才生成并打出）→ 吃前面那张一字切的[易伤] ×1.5，**目标原本已有易伤就不乘**；
>    · 罗汉手 = 出牌那一刻的格挡（`bodySlamBlock` 同一条路）+ 忍术先给的 6（升级 9）点格挡（蕾克拉≥1 才算）。
> 4. **嘉豪·艾伦·沃克**：那 6 点**无来源**伤害（不吃虚弱/力量）用 `RawAttackIntent` 挂在卡下面；
>    本张是艾伦沃克、或计划里排在它后面时都显示（power 已上身时也显示）。
> 5. **手忍·得到所有手**：特殊效果说明框追加一行「已被拿走（N 张）：…」，数据读 `AllHandsPower.StolenCards`
>    （`Core/NinjaHandStolen.cs`，`PowerModel.Description` 后置，同恐惧文案那套做法）。
> ⏳ 仍剩：手忍拿走卡牌时的**动画**（卡从牌堆飞出展示一下再被拿走，参考塔1铜球）。goal-809320f5 继续。
> 装机：`[verify] 3 份实现的版本串都是 v0.2.1352  OK`，三目标 0 错误。

# 状态（2026-12-17，v0.2.1351 —— 蕾忍 4 只 Boss 改造进行中：蕾克拉跑起来了 + 徽章上墙 + 宾邦）

## ✅ 本版（v0.2.1351）
> 用户 2026-12-17：「把上一轮没做完的都做了」+「（那个遗物）是宾棒，就那个会让玩家加入卡组的牌被复制一份的那个」。
>
> ### 本轮做完（前两版 1350 / 1351 合起来）
> 1. **蕾克拉真的跑起来了**（`src/Hooks/Core/NinjaKela.cs`，v0.2.1350）：
>    · `NinjutsuCard.Ninjutsu(CardPlay)` 前缀 —— 只对蕾忍 Boss 影子玩家，读 `DynamicVars.Ninjutsu().IntVal`，
>      够就 `LexKela.Spend` 并让忍术额外效果生效，不够返回 false（原来 RitsuLib 那条流水线对影子玩家一次都没扣过，
>      用户日志实证 `LexKela=7/8/11` 只涨不落）；
>    · **藕盒** `LotusBox` 在开战第 1 回合由我们补发（原版是 `AfterRoomEntered` 遗物钩子，影子玩家收不到）；
>    · 「上一回合没花过蕾克拉 ⇒ +1」（官方文案是回合结束给，我们落在**她回合开始**，数值上她出手时是对的）；
>    · 姆忍卡组补 4 打击 4 防御时只插进 7 张 → 补齐 **48 张**。
> 2. **蕾克拉徽章**（`src/Hooks/UI/BossStatusRow.Kela.cs`，v0.2.1351）：仿 `ShowStars` 那套，挂在**能量球右下角**
>    （左下角是原版辉星，姆忍同时有 999 辉星不能打架），图标 `res://LexNinja2/images/secondary_resource/LexKela.png`
>    （`GD.Load` 取不到就 `FileAccess`+`Image.LoadPngFromBuffer` 自己解码），数值读 `NinjaKela.ReadKela(shadow)`。
> 3. **宾邦 `BingBong`** 进了姆忍遗物表（用户说的「冰棒/宾棒」= 游戏里的 `BING_BONG`「宾邦」：
>    「每当你往牌组中增添卡牌时，都将额外添加一张相同的牌」）。姆忍遗物现为：
>    藕盒 / 音叉 / 棱彩宝石 / 宾邦 / 剃刀牙 / 多利之镜（+涅奥的祝福自动）。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1351  OK`。
>
> ### ⏳ 还没做（长任务 `goal-809320f5` 正在推进，按这个顺序）
> 1. **意图**：握握手，握握双手 应是 策略/强化/牺牲；有牌的**牺牲意图**丢了（点名例子：亡灵契约师的「友谊」`FRIENDSHIP`）
>    —— 已查：`BossIntentBuilder.SacrificeCards` 里**有** `FRIENDSHIP`（`ClassifyPowers` 会置 sacrifice=true），
>    所以丢的那一步在别处（去重 / 能力牌摘守势 / 多意图裁剪那几段），下轮定位。
> 2. **伤害预览**：磨刀我杀他去→本回合刀系忍术加成；岚刀吃本回合先前牌施加的易伤（目标本来有易伤不重复算）；
>    罗汉手按出牌时的格挡算且含它先获得的 6/9 格挡。
> 3. **嘉豪**：艾伦·沃克那段**无来源**伤害（不吃虚弱、本体另有 6 点）在 T1 未打出时就要显示在意图里。
> 4. **手忍**：悬停特殊效果要列出被拿走的牌；被拿走时「卡从牌堆飞出展示一下再拿走」的动画（参考塔1铜球）。
>
> ### 相关文件
> `src/Hooks/Core/NinjaKela.cs`（新）、`src/Hooks/UI/BossStatusRow.Kela.cs`（新）、`src/Hooks/Core/NinjaBossOverrides.cs`
> （姆忍遗物/卡组/进阶 8+9、刀忍降级/遗物/T6/进阶 8+9、嘉豪 T1/遗物顺序、四只幕钉死）、
> `src/Hooks/Core/NinjaMuCompat.cs`（姆忍文案、红框+确定性丢牌、剃刀牙）、
> `docs/plans/ninja-bosses-overview.md`（4 只资料 + 意图表 + 两批改造记录）。

# 状态（2026-12-17，v0.2.1347 —— 内置蕾忍 4 只 Boss：血量改走涅奥口径 + 拦掉抽牌印牌）

## ✅ 本版（v0.2.1347）
> 用户 2026-12-17：「修改：1. 将所有蕾忍 boss 的生命值都改成符合涅奥的祝福的，而不是他本来设置的
> 2. 拦掉这些 boss 原版的抽牌、印牌，改为提前在剧本中写好（一会我告诉你怎么改）。然后告诉我他们的进阶 8 和 9 以及恐惧增强」。
>
> ### ① 血量改走「涅奥的祝福」口径（`src/Hooks/Core/NinjaBossRules.cs`）
> 附属的 `*NinjaBoss` 把 `MinInitialHp`/`MaxInitialHp` 全 override 成自己的 `FixedHp`，**绕过了本模组所有 Boss 那条公式**
> ⇒ 它们带着涅奥的祝福却没吃到 +120/+180 每幕。做法：给 4 个 `FixedHp` getter 各挂一个 Harmony 前缀
> （在附属程序集加载之后由 `NinjaAddonLoader.LoadNow` 装），直接返回本模组标准公式
> `Def.HpForAct(ActIndex) + BlessingHpBonus + VariantHpBonus`；`Def.HpForAct` 取**角色基础血量**
> ⇒ `LexNinja2` 角色 `StartingHp = 68`。
>
> | Boss | 幕 | 公式 | **v0.2.1347** | 作者原值 |
> |---|---|---|---|---|
> | 刀忍 | 1 | 68+120 | **188** | 144（进阶9+ 166） |
> | 手忍 | 2 | 68+300 | **368** | 213（223） |
> | 姆忍 | 2 | 68+300 | **368** | 300（350，恐惧 400） |
> | 嘉豪 | 3 | 68+480 | **548** | 300（333） |
>
> 对照本模组其它 Boss（一层 186~223 / 二层 366~403 / 三层 546~583）量级吻合。
> ⚠ 副作用（口径的直接后果）：**进阶 9 的加血与恐惧模式下姆忍的 400 一起失效**。
>
> ### ② 拦掉抽牌 / 印牌（`src/Hooks/Patches/NinjaBossNoDrawPrintPatch.cs`）
> 四个拦截点（111/113/115 签名一致，已核对）：`CardPileCmd.Draw(ctx, player)`、
> `CardPileCmd.Draw(ctx, count, player, fromHandDraw)`、`CardPileCmd.AddGeneratedCardToCombat`、
> `CardPileCmd.AddGeneratedCardsToCombat`（列表重载返回**与输入等长**的失败结果，避免调用方 `[0]` 越界 —— 同方外人那条教训）。
> 判据只看「抽/印的人是不是蕾忍 Boss 的影子玩家」（`NinjaBossRules.IsNinjaBossPlayer`，按命名空间 `CharBossesNinja` 认，纯同步状态）
> ⇒ 真人玩家 / 其它怪 / 本模组别的 Boss 零影响。我们自己的 `BossPiles.Draw`、剧本 `BuildHand`（`CreateCard`+`AddInternal`）、
> 以及姆忍的「挨打丢 1 抽 1」（走 `BossPiles.DrawWithHooks`）**都不经过这四个入口** ⇒ 剧本与轮盘照旧。
> 顺带修掉：`佛和神啊` 先问 `CardFactory.GetDistinctForCombat`（本模组早就返回空集合）再拿 null 去印牌 ⇒ 现在拦在印牌那一步。
> **要抽/要印的牌由用户后续口述，改剧本即可。**
>
> ### ③ 交给用户的答案（进阶 8 / 进阶 9 / 恐惧增强 —— 现状）
> * **进阶 8：4 只全都是「无」**（4 个 Def 的 `AscensionUpgrades` / `AscensionUpgradesByAct` 都是空的）。
> * **进阶 9：原本只加血**（144→166 / 213→223 / 300→333 / 300→350）⇒ **本版改血量口径后这条也失效**，现在 8 与 9 没区别。
> * **恐惧**：支配各一条（刀忍＝玩家一回合 3 张攻击牌 ⇒ 所有敌人 +1 力量；手忍＝玩家回合开始塞「蚊子手」；
>   姆忍＝玩家第 1、2 回合开始塞「哈姆杀所有」；嘉豪＝玩家回合结束 2 层脆弱）+ 额外遗物
>   （刀忍 手里剑/苦无；手忍 金刚杵/意外光滑的石头；嘉豪 钨合金棍；姆忍 无）+（原）姆忍血量 400。
>   支配都带 `DreadMode.IsActive` 闸门。
>
> 实机：构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1347  OK`；
> 启动日志 `内置蕾忍附属：血量改走「涅奥的祝福」口径 —— 已接管 4/4 只的 FixedHp`，自检 4/4 模型已登记，
> 无新增异常（唯一 `ArgumentException: Property set method not found` 是 STS2_MCP 的老问题，见 1225 版记录）。
> 文档：`docs/plans/ninja-bosses-overview.md` 新增 §六（本版改造）与 §七（进阶 8/9/恐惧现状）。

> ## 上一版（v0.2.1346）
> 用户 2026-12-17：「那个蕾忍 boss 附属的作者 steam 创意工坊因为被毒狗举报暂时封禁了，所以他委托我把这个附属模组
> 直接融合进本模组。模组位置 `mods\CharBossesNinja`，**和观者类似，玩家不装载蕾忍 mod 时不会出现蕾忍 boss**」。
>
> ### 融合的是谁
> 原模组 `CharBossesNinja`（「玩家 boss：蕾忍」，工坊 3857148371 已封禁，作者 虚空大队友，v0.10.22）——
> 只有 `CharBossesNinja.dll`（129,536 B，sha256 `C442AD22…6B1`）+ json，**没有 pck**；
> 4 只 Boss：刀忍 `LEXNINJA_BLADE`(1 幕) / 手忍 `LEXNINJA_HAND`(2 幕) / 姆忍 `LEXNINJA_MU`(2 幕) / 嘉豪 `LEXNINJA_JIAHAO`(3 幕)。
> 它**反射**用我们的 API（`BossKeys` / `BossSelection.AvailableFor` / 配置面板后缀），但**硬引用 55 处蕾忍类型**。
>
> ### 做法：不改作者一行代码，我们只当宿主
> 反编译 72 个文件 / 283 KB，全改反射风险太大 ⇒ **保留原样二进制**（存 `vendor\CharBossesNinja\`，附 README + sha256），
> 运行时加载：
> 1. `install-mod.bat` 把它装成 `mods\CharacterBosses\CharBossesNinja.dll.bin`（沿用三份实现的 `.dll.bin` 约定，
>    外部兼容性扫描器不会把它当成一个独立模组实现）；
> 2. **时机**：钩 `ModManager.TryLoadMod(Mod)` 的后缀 —— 轮到**蕾忍模组**那次返回时（反编译实证：`_mods` 早就探测完 +
>    依赖排序好，`TryLoadMod` 是每个模组调一次），比附属原来作为独立模组的加载点只**早两行**
>    （godot.log：蕾忍 673 → CharBossesNinja 675），且肯定在 `ModelDb.Init`（约 1105 行）之前；
> 3. 载进**同一个 ALC** → `ModManager.AssociateAssemblyWithMod("CharacterBosses", asm)` 登记归属
>    （模型扫描据此把它的怪物/遭遇/能力/牌算成本模组的；同 v0.2.819 那条教训）
>    → 反射调 `CharBossesNinja.Plugin.Initialize()`（游戏只替清单声明的那个 dll 调 `[ModInitializer]`）；
> 4. 另两道兜底（都在 `ModelDb.Init` 之前）：`LocManager.SetLanguageInternal` 后缀里再试一次；
>    `ModelDb.Init` 后缀做**自检**（真到那时才加载就已经太晚，日志会明说「本局可能抽不到」）。
> 5. **独立版还在 mods 里就跳过内置版**（`ModManager.Mods` 里认出 `CharBossesNinja` 的清单）⇒ 不会两份同名程序集重复注册。
>
> ⚠ 走过的岔路：**不能用清单的 `extra_dlls`** —— 它在 `TryLoadMod` 里对着**本模组的加载时刻**做
> `LoadExtraDllTypes`→`Assembly.GetTypes()`，那时蕾忍还没加载，引用蕾忍基类的类型会抛
> `ReflectionTypeLoadException`，而外面的 catch 会把**整个模组**判成加载失败；而且 `extra_dlls` 也不替它调初始化器。
> ⚠ 第二岔路：**帧驱动兜底是白写的** —— 本模组的帧回调挂在 `NStarCounter._Process` / `NEnergyCounter._Process` /
> `NSovereignBladeVfx._Process`，都是**战斗 UI 节点**，主菜单阶段根本不跑（第一版日志里一行都没出现）⇒ 已删，换上面第 4 条。
>
> ### 实机验证（本机 0.115，两次启动）
> **A 装了蕾忍**：`godot.log` 616 行 `Finished mod initialization for 'LexNinja2'` →
> 617 行 `Associated assembly CharBossesNinja … with mod CharacterBosses` →
> 634 行 `阵容/设置面板挂钩完成（BossKeys=True, BossSelection=True, Panel=True, Widgets=True）` →
> 692 行 `[CharBossesNinja] 载入完成 v0.10.22`；`mod_log`：
> `内置蕾忍附属：已载入 CharBossesNinja 0.0.0.0（触发点=ModManager.TryLoadMod 后缀，文件=…\CharBossesNinja.dll.bin）`、
> `内置蕾忍附属：蕾忍 Boss 已启用（刀忍/手忍/姆忍/嘉豪，来自 CharBossesNinja v0.10.22）`、
> 7 秒后 **`内置蕾忍附属自检：4/4 只蕾忍 Boss 的遭遇模型已进 ModelDb（LEXNINJA_BLADE=已登记 / LEXNINJA_HAND=已登记 /
> LEXNINJA_JIAHAO=已登记 / LEXNINJA_MU=已登记）`**。全程无 `DuplicateModel` / `not associated with any mod` / 加载异常。
> **B 把 `LexNinja2.json` 改名（模拟没装）**：`内置蕾忍附属：未检测到蕾忍模组（LexNinja2）⇒ 内置的 4 只蕾忍 Boss 不启用
> （本模组其余内容不受影响）`，`godot.log` 里 `LexNinja2` / `CharBossesNinja` **一次都没出现**，无致命错误，正常进主菜单（28,724 ms）。
> ⇒ **门控成立**（跑完已把 `LexNinja2.json` 改回去，工坊目录三件套齐全）。
>
> ### 文件
> 新增 `src/Hooks/Core/NinjaAddonLoader.cs`、`src/Hooks/Patches/NinjaAddonLoaderPatch.cs`（`TryLoadMod` 后缀 +
> `ModelDb.Init` 后缀）、`vendor/CharBossesNinja/`（原样 dll + 原清单 + README）、`docs/plans/ninja-addon-merge.md`、
> **`docs/plans/ninja-bosses-overview.md`（4 只 Boss 的完整资料：血量/能量/手牌/遗物/机制/遭遇 id/控制台指令，
> 含没有剧本的第 4 只「姆忍」的 42 张牌库与「哈姆杀所有 × 死亡轮盘」玩法 —— 数据来自反编译 + 读 IL 拿到的 int[4] 字面量）**；
> 改 `install-mod.bat`（加一步拷 `CharBossesNinja.dll.bin`）、`LocTableOverridePatch.cs`（第二道加载时机）、
> `README.md` / `README_en.md`（附属模组那段改成「已内置、装了蕾忍 mod 才出现、记得删 `mods\CharBossesNinja`」）。
> 本机已把独立版文件夹挪出 mods（备份 `.tmp/CharBossesNinja-standalone-backup/`）。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1346  OK` +
> `- Ninja addon copied: CharBossesNinja.dll.bin [needs LexNinja2 to activate]`；没打包、没上传、没推送。

> ## 上一版（v0.2.1345）
> 用户 2026-12-17：「我触发她的特殊效果**预借时间**之后她**下次根除的段数**怎么不增加？
> **她通过特殊效果获得的能量没有被冰激凌成功保留**？如果她**当回合就打根除**，**伤害预览中的段数也不会实时增加**」。
> （v0.2.1344 的声部音量改动这次也一起进游戏了 —— 上一版 115 那份 dll 因为游戏开着没拷进去。）
>
> ### ① 能量没被冰淇淋保留（根因：我们每回合**硬覆盖** `pcs.Energy`）
> 反编译：`Eradicate.OnPlay` = `WithHitCount(ResolveEnergyXValue())` ⇒ **根除的段数 = 打出那一刻的剩余能量**（X 费牌）；
> `IceCream.ShouldPlayerResetEnergy(player)` 对它自己人返回 **false**（第 1 回合除外）⇒ 原版**不清零**、能量留到下回合。
> 可 `CharBossMonster.Turn.cs` 一直是 `pcs.Energy = Math.Max(0, energy) + plasma + charged + delayed;`
> —— 上回合剩下的（含预借时间多给的那几点）走进 `PrepareTurn` 就被抹掉 ⇒ 下一发根除还是 3 段。
> **修法**：照原版那道闸门办 —— `Hook.ShouldPlayerResetEnergy(CombatState, Shadow)` 说「不用清」时把
> `pcs.Energy` 接着往下加（`carry = Math.Max(0, pcs.Energy)`），并记一行
> `能量保留（冰淇淋/同类遗物）：上回合剩 N 点 ⇒ 本回合 …`。
> 带冰淇淋的只有**根除骨**与**塔罗愚**（两处 `typeof(IceCream)`），别的一只都不变。
>
> ### ② 玩家回合里「根除」的预览段数不实时
> `BossFrameTickPatch` 在玩家回合里是 `BladesGrowth.RecomputeAll(boss, Plan, planTime: playerTurn)`，
> 而 `BladesGrowth` 里 X 费牌那一支以前是
> `xHits = (planTime ? play.Cost : liveEnergy) - 1` ⇒ **玩家回合里只认规划期算死的成本**，
> 中途拿到的能量（预借时间 / 鬼火…）不会让段数变大。
> **修法**：`planTime` 时取 `max(计划成本, 当前真实能量)`（出牌期照旧只认真实能量）
> ⇒ 预借时间一触发（`BorrowedTimeBossPower` 里本来就有 `RefreshXCostIntents()`），段数当场跟着涨。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1345  OK`（这次游戏没开着，115 也拷进去了）。


> ## 上一版（v0.2.1344）
> 用户 2026-12-17：「目前音乐有根据预借时间的计数加伴奏之类的变化吗？（我没太听出来，只有预借时间触发的时候
> 因为有明显的重音能听出来）」→ 我把现状摆出来（层轨 L1~L4 各档内容 + 响度）→ 用户：「**我调到没什么音乐的那回合
> 都听不太出来，先调高一些音量试试**」。
>
> **原因（纯混音）**：层轨素材是 L1 −31.7 / L2 −29.2 / L3 −26.7 / L4 −23.7 dB，而回合轨 −21.9 … −16.4 dB，
> 再加上 `TurnDb −1 / LayerDb −3` ⇒ 声部相对回合轨是 **L1 −14.8 / L2 −12.3 / L3 −9.8 / L4 −6.8 dB**，
> 而 L1 又只有「木琴 A5 每拍滴答 + 极弱合唱 D6」⇒ 听不出来很正常。
>
> **本版只动音量**（用户要求先试音量，没动素材）：
> `EradicateBgm.TurnDb −1 → **−3**`、`LayerDb −3 → **+1**` ⇒ 声部净抬 **+6 dB**，改完：
>
> | | L1（10~7 / 6~5） | L2（6~4 / 4~3） | L3（3~1 / 2~1） | L4（触发） |
> |---|---|---|---|---|
> | 改前（相对回合轨） | −14.8 dB | −12.3 dB | −9.8 dB | −6.8 dB |
> | **改后** | **−8.8 dB** | **−6.3 dB** | **−3.8 dB** | **−0.8 dB** |
>
> 断点用 `.tmp/layer-level-sweep.py` 扫的（48 组来回）：`(TurnDb −3, LayerDb +1)` 下「两条轨同时响」的
> **最坏峰值 +0.35 dBFS**（改前 −0.47，只高 0.8 dB，不削波）；代价是回合轨本身轻了 2 dB。
>
> ⚠ **装机被挡**：`install-mod.bat` 那一步 `CharacterBosses.Impl115.dll.bin` copy 失败（游戏正开着 ⇒ 文件被占用），
> verify 报 `期望 v0.2.1344：Impl115=v0.2.1343`。**关掉游戏重跑 `install-mod.bat` 即可**（111/113 已经拷进去了）。
>
> 如果还是不够明显，下一步（等用户发话）：把 L1 的内容加厚 —— 现在 L1 只有高音滴答，可以在 L1 就加一层
> 很轻的中低音（例如每拍拨弦 D3 或每两拍低音提琴），让「10~7 档」本身就有东西在动。


> ## 上一版（v0.2.1343）
> 用户 2026-12-17 听了 v0.2.1342：「**你这加的很不自然，单独让一个新声部演奏，像是生拼硬凑上去的。
> 不需要加新声部，稍微融一点在原本的旋律中就行（甚至伴奏中都行）**」。
>
> 改法：**把 `quote`（Glockenspiel 钟琴）声部整个删掉**（`_quote()` 函数、`VOICES_ORDER` / `TARGET_DB`、
> `.tmp/acestep-ebone-render.py` 的 `VOICES` 一起摘），两条动机改写进**原本的主旋律 `lead`（大提琴）那条线**：
>
> | 段 | 原来（v0.2.1342 外挂钟琴） | 现在（写进 `lead`） |
> |---|---|---|
> | **t3** 第 7-8 小节 | 钟琴单放 E–F–C♯–E–A–F | **主旋律接着唱** E5(1.5) F5(1) C♯5(0.5) E5(1) A5(2)，管风琴照主旋律那样叠 v−18；C♯ 正好是第 8 小节 A 大三和弦的三音，收在 A |
> | **t4** 第 7 小节 | 钟琴单放 E–F–G–F–E | **把原来那句「上行应答」改写成尖塔动机**：E5 F5 G5 F5 E5 → F5 → 照旧落第 8 小节的 A5（所以它是原句的改写，不是外挂的新句子） |
> | **t5** 第 5 小节 + 第 7-8 小节 | 钟琴两段 | 第 5 小节（B♭ 和弦上，do = B♭）**A4–B♭4–C5–B♭4–A4** + F4 收进和弦，管风琴叠 v−12；第 7-8 小节三层 Boss 动机同 t3（v−12） |
> | 顺手 | t4 里原来那句「主题尾巴回声」（src[10:12] 挪到 26.0/27.5 的 D4/C4） | 为给应答让位**去掉**了 |
>
> 复核：撞音检查里只剩 ♭2（E♭）的本色 + t3/t5 第 7 小节那个 C♯（权重 0.44→0.79，因为它现在是主旋律的正式音，
> 落在 D 和弦上作导音、第 8 小节解到 A）；响度阶梯 T1 −22.0 / T2 −29.0 / T3 −19.0 / T4 −18.0 / T5 −16.6 成立、峰值 ≤ −1 dBFS；
> 10 份 PCM 重新导出、装机 pck 逐字节对账通过。构建 115/113/111 各 0 错误；`[verify] … v0.2.1343  OK`。


> ## 上一版（v0.2.1342）
> 用户 2026-12-17：「3回合的音乐加上3层boss的动机，4回合音乐加上尖塔动机，7回合音乐二者都有。
> **不用加特别多，每部分有个1~3小节就行**」，并给了关键线索：
> 「**女王曲子一开始就是3层boss动机**」「**尖塔动机很简单，就是 xi do re do xi~，主界面的音乐里就有**」。
>
> ### 动机怎么来的（都是**从原版音频里扒的**）
> 原版曲是 FMOD bank，没有 MIDI/谱；用 `.tmp/acestep-fmod-extract.py`（借游戏 `fmod.dll`）把
> `res://banks/desktop/act3_a1.bank` / `act3_a2.bank`（从当前游戏 pck 里另抽了一份到 `.recon2/`）解成 wav：
>   · `STS2_A3_Boss_TheQueen_A1_v1.wav`（131 s）→ `.tmp\vanilla-music\`
>   · `STS2_Glory_AeonGlass_v1_Loop.wav`（196.6 s，永世沙漏）→ `.tmp\vanilla-a3\`（`.recon` 那批老 bank 里没有它）
>   · `STS2_Menu_v3_Body.wav`（41 s，主界面主题）→ `.tmp\vanilla-menu\`
> 扒谱试了 6 种：pyin / piptrack / CQT 逐拍取峰 / loop 折叠 / 起音对齐 / **torchcrepe**（新装 0.0.24）——
> 前五种全是噪声；**能用的组合 = 「CQT 文本钢琴卷（`.tmp/vanilla-motif4.py`）+ torchcrepe 带通 500~1500Hz（`.tmp/vanilla-crepe.py`）」**，
> 两法在女王曲 0~5 s 上互相印证。basic-pitch（多音转录）**装不上**：它要 tensorflow<2.15，只有 cp39~cp311 轮子，venv 是 cp312。
>
> ### 引用的两条动机
> | 动机 | 音 | 放在 | 为什么这么放 |
> |---|---|---|---|
> | **三层 Boss 动机**（女王曲 0~5 s 上声部，A 小调血统） | **E5 – F5 – C♯5 – E5 – A5 – F5** | **t3 第 7-8 小节**（骨架 Dm → A） | C♯ 正好落在第 8 小节的 **A 大三和弦**（三音）上；t3 = 出根除那一回合 |
> | **尖塔动机**（用户给的「xi do re do xi」= 7-1-2-1-7） | 取 **do = F**（D 小调的关系大调）⇒ **E5 – F5 – G5 – F5 – E5** | **t4 第 7 小节**（Dm） | E/F/G 全在 D 小调音阶里，零撞音 |
> | t5（两者都要） | 尖塔动机挪到 ♭VI：**do = B♭** ⇒ **A5 – B♭5 – C6 – B♭5 – A5**（高八度更亮）＋ 三层 Boss 动机照 t3 | t5 **第 5 小节**（B♭ 和弦上）＋ **第 7-8 小节** | 同样是 7-1-2-1-7 的形状，只是「do」跟着和弦走 |
>
> 声部：新增 **`quote` = GM 9 Glockenspiel（钟琴）**（冷、切、跟「肃杀」对得上），
> 混音里 T3/T4 −3.0 dB、T5 −2.5 dB（相对 lead）；`VOICES_ORDER`、`TARGET_DB`、
> `.tmp/acestep-ebone-render.py` 的 `VOICES` 都登记了。
>
> ### 复核
> · `.tmp/ebone-clash-check.py`：新加的 C♯ 只在 t3/t5 第 7 小节（D 和弦）出现，权重 0.44~0.46（半拍经过音）——
>   是**引用本身**带的导音，不是错音；其余调外音仍然只有 ♭2（E♭）。
> · 重渲染：T1 −22.0 / T2 −29.0（最静）/ T3 −19.0 / T4 −18.1 / T5 −16.5（最响），阶梯成立、峰值 ≤ −1 dBFS；
>   10 份 PCM 重新导出（27.4 MB，帧数不变 1 008 000 / 504 000 / 132 300），装机 pck **逐字节对账通过**。
> · 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1342  OK`。
> ⚠ 没实机听过；如果钟琴太亮 / 太暗，改 `TARGET_DB` 里 `quote` 的那三个数即可（改完跑三连脚本 + 装机）。


> ## 上一版（v0.2.1341）
> 用户 2026-12-17：「手机版玩家的数据会被上传吗？」→ 我答「链路上会，但表里认不出手机行；建议加一列 platform」→ 用户：「**做吧**」。
>
> - `Core/Telemetry.cs`：`boss_fight` 行新增 `["platform"] = SafePlatform()`（= Godot `OS.GetName()`：
>   `Windows` / `macOS` / `Linux` / `Android` / `iOS` / `Web`；取不到写 `?`），并把 `platform`
>   加进上传白名单（`TryUploadToFeishuBitable` 那个列名数组 —— 表里没有的列会被跳过并记一行日志）；
> - `tools/feishu-add-columns.ps1`：`$want` 里加 `@{ name = 'platform'; type = 1 }` 并**已跑过** ——
>   多维表格**新增 1 列 `platform`**（那 6621 行老数据这一列为空）；
> - 群拉取脚本 `feishu-group-pull.ps1` 是按表里的字段类型动态映射的 ⇒ 不用改，新列自动跟着进（手机玩家的行也一样）。
> - ⚠ 顺手又踩了一次老坑：`edit` 工具改 `.ps1` 会**丢 BOM**（改完 `feishu-add-columns.ps1` 一跑就满屏
>   `Unexpected token '鏂板 {0} 鍒椼€`）。已用 python 补回 BOM，`tools\check-ps1-bom.py` 复查 0 个问题。
> - 现在能回答的问题：等下一批数据进来，`platform` 一列直接能看出有没有 `Android` / `iOS` 的行。
>   （已知：手机包是单独构建的，`bin\Release-111-phone` 最后构建 **12-09 20:40** ≈ v0.2.1168，
>   所以手机玩家就算在传，版本号也是那个旧版；要让他们用上新版得重出手机包。）
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1341  OK`。


> ## 上一版（v0.2.1340）
> 用户 2026-12-17：「**并非误判，确实是我用控制台打的。还是让控制台的数据不会被统计吧，避免污染数据**」。
> （我上一版把「蕾忍那场被标成 console:」说成误判 —— 那是错的：那场确实是他自己 `fight` 出来的，本来就该排除。
> 上一版真正该保留的只有 `lineup` 用 Boss 自己的 Key 那条。）
>
> **改法**：控制台判定不再靠「遭遇 id 对不上本幕阵容」这条**间接**判据（对第三方附属模组的 Boss 永远成立、
> 会把正常遇到的蕾忍也误标成控制台局），改成**直接认「这一场是不是控制台 fight 开的」**：
> - 新增 `Patches/ConsoleFightTracePatch`：给原版开发控制台的 `FightConsoleCmd.Process(Player, string[])`
>   挂**前缀**（`[HarmonyTargetMethod]` + `AccessTools.TypeByName`，旧版没有控制台就整个补丁不挂），
>   命令跑过就调 `Telemetry.NoteConsoleFight("fight …")` 记一笔并打一行日志；
> - `Telemetry.FinalizeFight`：**进门先把标记读走**（`ConsumeConsoleFightFlag()`，哪怕下面提前 return 也清掉，
>   免得把标记带到下一场）⇒ 有标记就 `lineup = "console:" + lineup`（统计脚本默认丢掉 `console:` 行）；
> - 旧的间接判据**只留给我们自己的 Boss 当兜底**（`BossKeys.TryGet(key)` 认得的那 43 套）；
> - 结果：控制台 `fight` 开的局一定不统计；正常流程遇到的局（含附属模组的蕾忍）照常统计，
>   `lineup` 写它自己的 Key（`LEXNINJA_JIAHAO`）。
> - ⚠ 表里 12-16 那行历史数据仍是 `console:`（本来就该排除，不用改）。
>
> **顺带回答用户的问题「手机版玩家的数据会被上传吗？」**（查过代码，没改东西）：
> · **链路上会**：手机包只是把 TFM 换成 net9.0（`-p:PhoneBuild=1` → `bin\Release-111-phone`），
>   同一份源码、同一条 `Telemetry` + 飞书群机器人 + 每小时拉取，**没有任何平台判断**
>   （`LogLoudness.IsMobile` 只减少诊断日志行、导出改走公开下载目录，与上传无关）；
>   同意弹窗选「是」时 `SetTelemetry(true)` + `SetTelemetryUpload(true)`，`feishuBotUrl` 由内置地址回填 —— PC/手机一样。
> · **但表格里认不出手机行**：`SettingsSnapshot` 只带 4 个开关，`consent` 那条虽然写 `platform` 但按隐私设计**不上传**；
>   我全表扫过（6614 行）没有任何 android/iOS 痕迹 ⇒ 无法确认有多少手机玩家在传。
> · 另外手机包是**单独构建**的：`bin\Release-111-phone` 最后构建时间 **12-09 20:40**（≈ v0.2.1168），
>   手机玩家跑的就是那个版本（版本号也会是旧的）。
> · 想确认的话最省事：给记录加一列 `platform`（`OS.GetName()`：Windows / Android / iOS），
>   表里加同名列后上传会自动带上（`Telemetry` 会按表里真有的列过滤）。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1340  OK`。


> ## 上一版（v0.2.1339）
> 用户 2026-12-17 两个要求：
> ① 问「`BuildInfo.Tag` 是什么东西？」→ 听完解释后选**第一种修法**：**Tag 只留本版一句话**；
> ② 问「附属模组的蕾忍 boss 的数据会被统计吗？为什么我在这个表格里看不到？」。
>
> ### ① Tag 瘦身（153,184 字 → 一句话）
> - 把 v0.2.1338 那一刻的 Tag 原文**逐字归档**到 `docs/plans/buildinfo-tag-archive.md`（153,184 字，一个字没丢）；
> - `src/Hooks/Core/BuildInfo.cs` **162,536 → 9,886 字符**；`Tag` 现在是
>   `v0.2.1339 / 2026-12-17（Tag 瘦身：只留本版一句话；…）`；
> - 源码里写了新口径：**以后每版只写本版那一句**，历史写 `workshop\changenote.txt` +
>   `docs/plans/changelog-history.md`（别再往 Tag 里接「上一版 …」）；
> - 好处：启动横幅不再往 `mod_log.txt` 灌几十万字节；本机 telemetry `mod` 字段不再 153 KB
>   （之前一行 511 KB、5 MB 只够 10 行就轮转；写表那边有 `ShrinkCell` 截到 1000 字所以表里看不出来）。
>
> ### ② 蕾忍（工坊「玩家boss：蕾忍」= CharBossesNinja）的数据：**有记，但被误判成控制台局**
> 实测多维表格（6614 行）里 `boss` 字段只有 8 种取值：
> `REGENT_BOSS 1322 / SILENT_BOSS 1262 / NECROBINDER_BOSS 1229 / IRONCLAD_BOSS 1186 / DEFECT_BOSS 1161 /
> WATCHER_DIVINITY 173 / FOOL_BOSS 171 / **LEXNINJA_JIAHAO 1**` —— 也就是**只有 1 行**，
> 而且长这样（用户 12-16 13:20 自己控制台打的那场）：
> `boss=LEXNINJA_JIAHAO | encounter=JIAHAO_NINJA_ENCOUNTER | lineup=console:NECROBINDER_DOOM | 1人 | lose`。
> - **看不到的原因**：`Telemetry.SafeLineup` 只认我们自己的 43 套设计，附属模组的 Boss 不在任何阵容里
>   ⇒ 以前一律硬塞「本幕默认阵容」（`NECROBINDER_DOOM`）⇒ 紧接着那道
>   「遭遇 id 里含不含 lineup 的 Key」对账必然失败（`JIAHAO_NINJA_ENCOUNTER` 不含 `NECROBINDER_DOOM`）
>   ⇒ 这一行被标成 **`console:`** ⇒ `tools/feishu-stats.ps1` 默认**丢掉** `console:`/`aborted:` 行 ⇒ 表里没有它。
> - **本版修法**（`Core/Telemetry.cs`）：
>   · `SafeLineup`：Key 不在 `BossKeys`（= 不是我们的 Boss）时，**lineup 直接写它自己的 Key**
>     （`LEXNINJA_JIAHAO`）并记一行日志 ⇒ 统计脚本里自成一组；
>   · `console:` 对账：只对**我们自己的** Boss 做（附属模组本来就没有「本幕阵容」可言）。
> - ⚠ 已经写进去的那 1 行仍是 `console:`（历史数据），要改得单独改表；以后新打的自动就对了。
> - ⚠ 数量少是因为**只有 1 场**：装了那个附属模组的人本来就极少（而且那 1 行还是你自己的控制台局）。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1339  OK`。


> ## 上一版（v0.2.1338）
> 用户 2026-12-17：「与这两个皮肤和动画模组进行兼容。**前者（储君传奇动画 RegentAnims）的演出有点问题，特效只加载部分；
> 后者（夜隐猫忍 静默猎手皮肤）会导致静默猎手 boss 的模型变成空气**」。
> 两个 mod 都在工坊目录里：`…\workshop\content\2868840\3841846202`（RegentAnims 1.1.1）、
> `…\3759576970`（忍者阿塔 / 夜隐猫忍 `ATA_Silent.dll` 0.1.6）。
>
> ### ① 夜隐猫忍 → 静默猎手 Boss「空气」（**本版修了**）
> 反编译 `ATA_Silent.dll`：它把 `CharacterModel.VisualsPath` 指到自己的场景（⇒ 我们第①②层兼容**已经生效**，
> 所以是「没模型」而不是「原版模型」），但「套皮肤 / 起 Idle」写在它自己的运行时
> `SilentSpineRuntime.TryInitCombat(NCreature)` 与 `Main.TryAttachSilentCombatSkinController(NCreature)` 里，
> **两个入口第一道判据都是 `creature.Player != null && Player.Character.Id.Entry == 「silent」`** ——
> 我们的 Boss 是怪物，`NCreature` 建节点那一刻 `Player` 还是 null（影子玩家进房后才绑）⇒ 它一律 return；
> 它场景自带的 `SilentCreatureVisuals._Ready` 又只在 `NCreatureVisuals.SpineBody != null` 时才套 skin1，
> 而原版 `NCreatureVisuals._Ready` 只在 `%Visuals` 本身是 SpineSprite 时才给 `SpineBody` 赋值
> ⇒ **骨架没套皮肤 ⇒ 一个附件都画不出来 ⇒ 空气**。`SkinReadyPatchReplay` 也救不了它（它是 `PatchAll` + 自己的运行时）。
> **新增 `Patches/BossThirdPartySkinCompat.cs`（第四层）**：影子玩家绑好后
> ① **直接调它自己的两个入口**（反射 + 类型名，没装就一个字节都不动）；
> ② **通用自愈**（1.2 s 后检查一次，`BossFrameTickPatch` 驱动）：按类名 `SpineSprite` 找骨架 →
>    `MegaSkeleton.GetBounds()` 若 0 面积 ⇒ 把它自己的 skin 逐个试（`SetSkinByName` + `SetSlotsToSetupPose`），
>    第一个画得出来的留下；
> ③ **骨架诊断**一行（视觉脚本类名 / spine 节点名+类 / `SpineBody` 空否 / 动画数 / bounds 面积 / 当前 skin）。
> ⚠ 编译坑：`MegaSpineBinding.Call` 是 protected ⇒ 走 `BoundObject.Call("get_skin")`。
>
> ### ② 储君传奇动画 RegentAnims（**本版只定位、没改**）
> 反编译结论：它按**每张储君牌的 `OnPlay` 前缀**接管（命中就 `return false` 自己放整套效果+演出），
> 判据含 `cardPlay.Target == null ⇒ 退回原版`、同场次数上限、联机里别人的牌不演；
> 它的天幕系统 `Sky.Find()` 用 `LocalContext.GetMe(...)` **锚定本地玩家**、星数取
> `_player.PlayerCombatState.Stars`、HUD 找 `NStarCounter`。实机 `godot.log` 里确实有
> `[RegentAnims] Bombardment: arrival from the hand, full version, enemy at (483.2, 545.6) …`
> —— 那正是**我们的轰击储**出的牌 ⇒ 演出**确实被触发了**，只是「只出一部分」。
> 它的每一处失败都会在 `godot.log` 里自己写清楚（`no stage (him …)` / `the show could not start` /
> `could not be found` / `sky could not start`）；**接下来要用户复现一次并把这批行贴出来**再改。
> 详见新文档 `docs/plans/third-party-skin-compat.md`（四层兼容 + 这两个 mod 的反编译要点 + 待办）。
>
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1338  OK`。
> ⚠ 没实机验证（需要打一场静默猎手 Boss）。
> ★ 追加（同日）：用户报的另一半「轰击只有第一次触发那个 mod 的动画」查清了 —— **那是 RegentAnims 自己的「每场战斗的动画次数」设置（默认 1 次）**，不是 bug、也不需要我们兼容；曾写过 `Patches/RegentAnimsQuotaCompat.cs` 给 Boss「借名额」绕过，**用户确认后要求撤回，已删**（版本号回到 v0.2.1338）。


> ## 上一版（v0.2.1337）
> 用户 2026-12-17：「**感觉回合间的衔接不够流畅。你要不去参考一下墨影幻灵的做法？**」
> 「把各个部分音乐前后可能衔接其它的哪些部分都列出来，然后保证它们都可以自然衔接」。
> **原版墨影幻灵怎么做**（`.recon/music-catalogue.txt`）：`Vantom_A2/A3/A4` 是**同一首曲子的几个段**，
> 段间切换是 `Transit_A3-A4_Bar1 … Bar32` —— **每个小节都有一个切点** ⇒ 音乐不停、不重头放，
> 在**当前这个小节线上就地变形**。我们 v0.2.1336 那套「停播 → 单独放 2 秒衔接 → 新段从第 1 小节重起」
> 就是切歌 ⇒ **整个推翻**，改成：
> 1. **五段共用同一个 8 小节和声骨架**（原来各段一套：T1 的 D-D-B♭-B♭-G-G-A-A / T3 的 E♭·C / T4 的 F / T5 的 E♭）
>    ⇒ 现在统一 `_FRAME` = **Dm Dm Dm Dm ｜ B♭ B♭ Dm A**；♭2 的刀口感改由十六分固定音型 D–D–E♭–D、
>    震音 B♭4、奥斯提低音 E♭2 提供 ⇒ **不管在哪一小节切，旧段此刻的和弦 == 新段此刻的和弦**
>    （`.tmp/ebone-clash-check.py` 实测：五段和弦/低音逐小节相同；调外撞音只有 ♭2 E♭，是本曲故意要的颜色）。
> 2. **相位对齐**：新段从**旧段此刻的播放位置**起播（`CrossFadeTurnTo` 里 `Play(pos mod 8 小节)`）⇒ 小节线一格不错。
> 3. **真交叉淡入淡出（等功率）**：旧 0.60 s 按 `cos(t·π/2)` 压下、新 0.60 s 按 `sin(t·π/2)` 推上（`StepFadeOut`/`StepFadeIn`）；
>    ⚠ 第一版写成 dB 线性（0→−80 / −20→0），`.tmp/ebone-crossfade-sim.py` 离线仿真实测**过渡段会掉到两段之下最多 −13.76 dB**
>    （就是「音乐瘪一下」）；改等功率后 6 组 × 8 相位最低凹坑 **+0.00 dB**、峰值 −0.88 dBFS。
>    同一张表还量出「两条轨同时在放」相加到 **+0.49 dBFS** ⇒ `TurnDb 0→−1`、`LayerDb −2→−3`（相对不变），降到 **−0.51 dBFS**；
>    **`tr_rise / tr_step / tr_settle` 三条衔接素材整个删掉**（PCK 里也删了：13 份 PCM → **10 份**，27.4 MB，
>    `pck_extras` 201 → 198 行，装机对账多了一句「三条衔接素材已从 pck 删除：是 ✔」）。
> 4. **换回合段时不动声部轨**（它本来就在同一条小节网格上）⇒ 少一次重启、少一个接缝；换声部 0.45 s 同样相位对齐。
> 5. **声部轨 L3 的「上行不协和簇」**原来是半音阶往上爬（第 3 小节爬到 F♯，压在主和弦三音 F 上，而声部是循环的
>    ⇒ 每 4 小节固定撞一次）；改成只在 {D, E♭, A} 里上行 ⇒ 现在四条声部轨只用 **D / E♭ / A** 三个音级。
> 6. **衔接矩阵**（`.tmp/ebone-transition-matrix.py`）：回合轨实际 6 组（t1→t2 / t2→t3 / t3→t4 / t4→t1 / t2→t5 / t5→t1）
>    ＋ 其余 14 组任意→任意 ＋ 声部轨 12 组有序组合（含跨档跳跃）＋ **交叉 72 种** ＋ 开场/退场/重音；
>    每组都靠同一套机关（G1 同拍速 84 BPM / G2 同和声骨架 / G3 相位对齐 / G4 交叉淡入淡出 /
>    G5 声部只用 D·E♭·A / G6 换段不动声部），**没有特例组合**。
> 构建 115/113/111 各 0 错误；装机 `[verify] 3 份实现的版本串都是 v0.2.1337  OK`；
> 装机 pck 里 10 份 PCM 逐字节等于本地源文件、帧数 == C# 常量。
> ⚠ 还没实机听过这一版。详细落点见 `docs/plans/HANDOVER-bgm-and-config.md` **§9.3 / §9.4**。


> ## 上一版（v0.2.1336）
> 用户 2026-12-17：「**帮我做一下根除骨的音乐**」⇒ 第三幕根除骨（`NECROBINDER_ERADICATE`，
> 遭遇 `NECROBINDER_ERADICATE_BOSS_ENCOUNTER`）有了自制 BGM **《肃清》**。
> 与神格观 / 华丽猎并列的**第三套**：单独文件 `src/Hooks/Core/EradicateBgm.cs`，**两张轨叠着放**。
> 1. **回合轨** `t1`~`t5`（各 8 小节 = **1 008 000 帧** = 22.857 s，84 BPM），**玩家回合开始时**
>    按 `CharBossMonster.TurnNumber` 切（该回合号在玩家回合 N 里 = N）：
>    1、5、8… → `t1`（克制）、2、6、9… → `t2`（**最小声**）、3 → `t3`（根除 / 激昂）、
>    4 → `t4`（奥斯提牌 / 承接 3 更进一层）、7 → `t5`（奥斯提+根除 / **3+4 融合再进一步**）。
>    ≥5 取 `(turn-5)%3`（0→t1 / 1→t2 / 2→t5），与 `NecrobinderAct3Script` 的 `LoopFrom=5, LoopLength=3` 对齐。
> 2. **声部轨** `l1`~`l4`（各 4 小节 = **504 000 帧**）由**「预借时间」计数**驱动：
>    普通 10~7 / 6~4 / 3~1 / 触发，恐惧 6~5 / 4~3 / 2~1 / 触发（`LayerIndexOf` 用「占门槛比例」0.7 / 0.4）。
>    **判据不是玩家身上的 debuff**（用户要求）—— 取 `BorrowedTimeBossPower` 自己新增的两个静态量
>    `MusicCountdown` / `MusicThreshold`（`SyncIconAmount` + `AfterApplied` 里写，= 图标上那个数）。
>    触发走 `AfterCardPlayed` 的 `times > 0` 那支 ⇒ `OnBorrowedTimeTriggered`：弹 `acc.pcm` 一记重音 +
>    **本回合锁在 l4**（再触发只补重音、不换曲），`CombatManager.AfterAllPlayersReadyToEndTurn` 前缀解锁。
> 3. **衔接**（用户：回合之间衔接好）：`→t3/t5` 用 `tr_rise`、`t3→t4` 用 `tr_step`、`t4/t5→t1` 用
>    `tr_settle`（衔接前 0.25 s 快淡出，衔接播完剩 0.05 s 时新段+声部一起从 0 起），其余 0.80 s 交叉淡出。
>    两条轨同 84 BPM ⇒ 换声部时按「回合轨位置 mod 4 小节」起播 ⇒ **永远落在小节线上**。
> 4. 素材：13 份 PCM / 28.6 MB（`tools\art\audio\custom\eradicate\`，已进 `pck_extras.txt` 到 201 行）。
>    响度实测：t1 −21.9 / **t2 −28.9（最轻）** / t3 −18.9 / t4 −17.9 / **t5 −16.4（最响）**；
>    l1 −31.7 → l4 −23.7 逐层加厚；峰值全 ≤ −1 dBFS。
>    `.tmp/acestep-ebone-{score,render,assets,verify-pck}.py` + `.tmp/ebone-map-check.py`（映射表自查）。
> 5. 构建 115/113/111 各 0 错误、装机 `[verify] 3 份实现的版本串都是 v0.2.1336 OK`；
>    pck 里 13 份 PCM **逐字节等于**本地源文件、帧数等于 C# 常量。
> ⚠ **还没实机听过**（这版只做构建 + 装机 + 对账）。实机验：`act 3` → `fight NECROBINDER_ERADICATE_BOSS_ENCOUNTER`，
>    日志认 `BGM(根除骨)：《肃清》接管成功` /
>    `她第 N 回合 ⇒ 起 tX` / `声部 → lX（计数 a/b…）` / `预借时间**触发**×N ⇒ 重音`。
> 详细落点见 `docs/plans/HANDOVER-bgm-and-config.md` **§9**。


> ## 上一版（v0.2.1335）
> 用户：「怎么 2 阶段轰击的**动画**还是打玩家（虽然伤害确实打在储君自己身上）」。
> 原因（反编译 `Bombardment.OnPlay`）：**落点 VFX 是从 `cardPlay.Target` 算的** ——
> `NCombatRoom.Instance.GetCreatureNode(cardPlay.Target)` → `NLargeMagicMissileVfx.Create(node.GetBottomOfHitbox(), …)`；
> 伤害那一笔已被 v0.2.1334 在 `CreatureCmd.Damage` 上兜成打她自己，可 `cardPlay.Target` 还是玩家
> （`CardCmd.AutoPlay` 前缀那个 `ref Creature target` 没写进去，探针① 实证）⇒ 导弹飞行 / 命中特效照旧冲玩家。
> 修法：新补丁类 `BombardBacklashCardPlayTargetPatch`（`Patches/BombardBacklashPatch.cs` 里）——
> 挂 `Hook.BeforeCardPlayed` 的**前缀**（`OnPlayWrapper` 里正好跑在 `card.OnPlay(...)` 之前），
> 判据与前一道一致（`Awake` ＋ 卡源 `BOMBARDMENT` ＋ `SpawnVariantKey == REGENT_BOMBARD`），
> 把 `cardPlay.Target` 换成她本人 ⇒ 落点 VFX / 命中特效 / `AttackCommand` 的目标一起对上。
> ⚠ `CardPlay.Target` 是 `init`-only ⇒ 只能反射（属性 setter → 退回 backing field）。
> 日志：`环绕轨道·反噬（画面）：BeforeCardPlayed 时把 cardPlay.Target 从 [Silent] 改成**她自己**（REGENT_BOSS）…`。


> ## 上一版（v0.2.1334）
> 用户：「2 阶段轰击还是打玩家」。v0.2.1333 留的探针把两件事钉死了：
> ① `轰击探针①：BeforeCardPlayed 时 cardPlay.Target=P#cbb87c（Awake=True）` ⇒ `CardCmd.AutoPlay` 前缀里
>    那个 `ref Creature target` 的写入**没有到 cardPlay**（进 BeforeCardPlayed 时已经是玩家了）；
> ② `轰击探针②：AttackCommand.Execute 开始 —— SingleTarget=P#cbb87c`，而 v0.2.1333 那个
>    `IEnumerable<Creature>` 重载的补丁**一行日志都没打** ⇒ 反编译 115 的 `AttackCommand.Execute`：
>    它调的是 `CreatureCmd.Damage(amount, ctx, **targetData: IEnumerable<DamageTargetData>**, props, dealer,
>    cardSource: ModelSource as CardModel, cardPlay)`，而 `DamageTargetData` 那个重载是**自成一套**的实现
>    （按 `d.target` 逐个算），**不会**转调 `IEnumerable<Creature>` 那个 ⇒ **上一版挂错重载了**。
> 修法：`Patches/BombardBacklashPatch.cs` 改成 `[HarmonyPatch]` ＋ `TargetMethods()` 把 `CreatureCmd` 里
> **全部** `Damage` 重载一起挂上；前缀用 `__originalMethod` 的**参数名**认出「目标参数 / dealer /
> cardSource」三个位置，再把目标参数**按它自己的形状**换掉：`Creature` ⇒ dealer；
> `IEnumerable<Creature>` ⇒ `[她自己]`；`IEnumerable<DamageTargetData>` 这类别的元素类型 ⇒ 反射找
> 「第一个参数是 Creature」的 ctor、其余参数给默认值造一个元素、包成 `List<T>`。
> 判据不变（`Awake` ＋ 卡源 `BOMBARDMENT` ＋ `SpawnVariantKey == REGENT_BOMBARD`）；没醒一个字节都不改。
> 日志：`环绕轨道·反噬：BOMBARDMENT 的目标从 [Silent] 改成**她自己**（REGENT_BOSS。醒着 ⇒ 这一发打储君本人…）`。
> ⚠ 教训：**`CreatureCmd.Damage` 有 11 个重载，115 的 `AttackCommand` 走 `DamageTargetData` 那个**
>   （`InterceptBossDamagePatch` 里那句「其余 11 个重载全转调列表版」在 115 上**不成立**）。


> ## 上一版（v0.2.1333）
> 用户 2026-12-16：「轰击储醒后它的轰击应该转为打自己啊，怎么还打玩家？」。
> 实机日志（那一场 23:47:13 / 23:47:14）的矛盾：
> `环绕轨道·轰击目标：… 已唤醒=True … 本机目标=她自己（反噬）`（`CardCmd.AutoPlay` 前缀**确实**把
> target 改成了她自己），可随后 `回合开始复燃：BOMBARDMENT …` 打出的伤害是 `效果追踪 HP Silent −11.25`
> —— 掉血的还是玩家 ⇒ 目标在我们之后某一步被换掉了
> （链：`AutoPlay` → `OnPlayWrapper` → `Bombardment.OnPlay` → `DamageCmd.Attack(...).Targeting(cardPlay.Target)`
> → `AttackCommand.Execute` → `CreatureCmd.Damage`）。
> 1. **兜到最底**：新文件 `Patches/BombardBacklashPatch.cs` —— 挂在 `CreatureCmd.Damage` 的列表重载
>    （其余 11 个重载全转调它）前缀：① `BossOrbitalBombardPower.Awake` ② 卡源 `BOMBARDMENT`
>    ③ 出手的是我们的轰击储（`SpawnVariantKey == REGENT_BOMBARD`）三者同时成立 ⇒ 目标列表换成
>    `[她自己]`。没醒照旧打玩家；别的 Boss / 原版怪 / 玩家自己打轰击一个字都不碰；本来是她自己就放过。
>    日志：`环绕轨道·反噬：轰击（N 点）的目标从 [P#…] 改成**她自己**（醒着 ⇒ 这一发打储君本人）`。
> 2. **定位探针**（留在 `AutoPlayTargetForRealPlayerPatch.cs` 末尾，各上限 24 行）：
>    `BombardTargetProbeBeforePlayPatch`（`Hook.BeforeCardPlayed` 时打 `cardPlay.Target`）＋
>    `BombardTargetProbeAttackPatch`（`AttackCommand.Execute` 进门时打 `SingleTarget` 与三个 IsXxxTargeted）。
>    ⚠ `AttackCommand.SingleTarget` 等成员 **0.111/0.113 上没有（CS1061）** ⇒ 探针全走反射。
> 3. 坑（又一次）：`.tmp/bump-13xx.py` 里别在 Tag 文本写 `\"`（会被吃成裸双引号 ⇒ C# 编译错）。


> ## 上一版（v0.2.1332）
> 用户 2026-12-16：「把碎屑储的战斗房换为墨影幻灵的，把轰击储的战斗房换为仪式兽的，
> 并且让轰击储进二阶段时场景会像仪式兽进 2 阶段那样变化」。
> 1. **换背景** `Patches/EncounterBackgroundPatch.cs`：打 `EncounterModel.GetBackgroundAssets`（私有）前缀 ⇒
>    `REGENT_DEBRIS_BOSS_ENCOUNTER` → `new BackgroundAssets(「vantom_boss」, rng)`、
>    `REGENT_BOMBARD_BOSS_ENCOUNTER` → `new BackgroundAssets(「ceremonial_beast_boss」, rng)`。
>    原版 `BackgroundAssets(title, rng)` 完全由 title 决定（`res://scenes/backgrounds/<title>/layers` +
>    `…/<title>_background`）⇒ 背景图 / 分层 / 前景 / tscn 整套换成原版那一间（两个目录都已在 PCK 里确认）。
>    打 `GetBackgroundAssets`（不是 `CreateBackgroundAssetsForCustom`）：它同时喂给 `CreateBackground`
>    与 `GetAssetPaths`（预载）⇒ 一致；且**不动** `HasCustomBackground`（否则补丁没挂上时会去读不存在的目录 ⇒ 建房抛异常）。
> 2. **轰击储二阶段场景** `Patches/BombardPhase2ScenePatch.cs`：打 `NCeremonialBeastBgVfx.UpdateVfxAndMusic`
>    （私有）前缀。原版那间房自带 `SpineSprite + NCeremonialBeastBgVfx`，它只认 `Monster is CeremonialBeast`
>    ⇒ 对我们永远是「没有仪式兽」（不显示骨架 + 一直写 `ceremonial_beast_progress=5` 顶掉音乐）。
>    现在：有原版仪式兽 ⇒ 交回原版；有我们的轰击储（`SpawnVariantKey == 「REGENT_BOMBARD」`）⇒ 接管：
>    没醒保持隐藏、醒了显示并按血量播 `PlayGlow`(HP>33%) / `PlaySkulls`(HP≤33%) / `PlayFlowers`(阵亡)；
>    **不写**那个音乐参数（归 `Core.BossBgm` 独家管）。另加 `RefreshNow()`，`BossOrbitalBombardPower`
>    两处唤醒点调它显式刷一次（不依赖 `CombatStateChanged` 那一拍）。
> ⚠ 待观察：我们两个遭遇 `GetCameraScaling()=0.80`（原版这两间是 0.9）——拉得更远，背景可能露边；
> 真露了就把这两个遭遇单独调成 0.9。
> ⚠ 坑（又踩一次）：`BuildInfo.Tag` 里**不能有裸双引号** —— 这次 python 里写 `\"` 被吃成 `"` ⇒ CS1010/CS1002，
> 已用 `.tmp/fix-tag-1332.py` 换成「」。（history：`.tmp/bump-1332.py` 以后别再在 Tag 里写 `\"`。）


> ## 上一版（v0.2.1331）
> 用户对 v0.2.1330：「**晚了约 0.2s**」。
> 日志实证（v0.2.1330 那场）：`实测「碎屑储开始出牌 → 彗星命中」= 860ms`，那次写点 = 出牌后 500ms
> = 命中前 360ms ⇒ 「`UpdateMusicParameter` → 耳朵听到重音」的固有延迟约 **560ms**
> （v0.2.1329 那次量出来约 300ms —— FMOD 段落切换带抖动，不是常数）。
> ⇒ `BossBgm.CometAccentLeadMs` 300 → **500**（写点 = 命中前 500ms；下一发起自适应：
> 实测 860 − 500 = 出牌后 360ms 写）。
> 其余不动：`CometLeadDefaultMs = 800`、延迟写 / 命中兜底 / 回合收尾兜底、第 1/2/4 回合的 1/2/1、开场 0。
> ⚠ 这条只能靠试听收敛：要再调只动 `BossBgm.CometAccentLeadMs` 一个常量。


> ## 上一版（v0.2.1330）
> 用户对 v0.2.1329（写在掉血那一刻）：“**现在重音晚了 0.3s 左右**”。
> 两版数据联立：v0.2.1326（写在她出牌前）用户量「早约 0.5 秒」；v0.2.1329（写在掉血那一刻）
> 「晚 0.3 秒」⇒ **「开始出牌 → 掉血数字」= 800ms**，且“写下去 → 听到重音”本身还有约 **300ms**
> 固有延迟（FMOD 段落切换）⇒ 重音要写在**命中前 300ms**（= 开始出牌后 500ms）。
> - `CharBossMonster` 出牌循环前不再直接写参数，改成 `BossBgm.OnCometPlayStart(turn)`：记时间戳 +
>   `DelayedAccentAsync`（`Task.Delay(delayMs)` 到点写 3），`delayMs = 实测提前量 − 300`，
>   首次 `CometLeadDefaultMs = 800`。
> - **自适应**：每次命中（`VantomCometAccentPatch` ⇒ `OnCometLanded`）都量「开始出牌 → 命中」的真实
>   毫秒数喂给下一发（换动画速度 / 换机器自动跟上）。
> - 兜底：延迟写没赶上 ⇒ 命中那一刻当场补写 3；命中钩子也不触发 ⇒ 回合收尾再补。
> - 没变：第 1 / 2 / 4 回合的 1 / 2 / 1（回合收尾）、开场 0（+ 玩家第 1 回合补写）。


> ## 上一版（v0.2.1329）
> 用户 2026-12-16：「**重音比彗星命中早一整个回合是何意味，肯定是要和彗星命中匹配啊**」
> —— 否掉 v0.2.1327/1328（把 3 提前到「玩家回合开始抽牌时」那一版）。
> 1. 新文件 `src/Hooks/Patches/VantomCometAccentPatch.cs`：挂在**伤害真落地**的两个原版内部入口上，
>    前缀里调 `BossBgm.OnCometLanded(victim)` 写重音 **3**：
>    `Creature.LoseHpInternal`（掉血 = 命中数字那一下）与 `Creature.DamageBlockInternal`
>    （先吃格挡 —— **全挡也算命中**，否则玩家把彗星全挡住就永远听不到重音）。
>    判据（缺一不可）：放的是墨影幻灵那首且我们接管了 / `CharBossMonster.TurnExecuting != null`
>    （她正在执行自己这一手 ⇒ 玩家自己回合的自伤 · 中毒 · 荆棘不算）/ `victim.Player != null`
>    （打的是真人玩家 ⇒ 她自己掉血不算）/ 循环内第 3 回合 / 同一回合只写一次（多人局多个玩家）。
>    日志：`BGM：碎屑储第 N 回合的彗星**正中**「某某」（掉血/吃格挡那一刻）⇒ vantom_progress=3`。
> 2. 删掉 `BossBgm.OnBossTurnStart` 与它在 `PlayPlannedCardsCoreAsync` 的调用点（那个 3 就是提前 0.5 秒的）；
>    `OnPlayerTurnStart` 只保留「玩家第 1 回合补写 0」；`OnBossTurnEnd` 里循环内第 3 回合平时不写，
>    只有**命中钩子没触发**（彗星被打断 / 没打出去）才补 3（日志带 `⚠ …命中钩子没触发`）。
> 3. 没变：开场 0（+玩家第 1 回合补一次）、循环内第 1 / 2 / 4 回合的 1 / 2 / 1（回合收尾写）。
> ⚠ 编译坑：`BossBgm.cs` 没有 `using ...Entities.Creatures;` ⇒ `OnCometLanded` 的参数要写全名。


> ## 上一版（v0.2.1328）
> v0.2.1327 把开场写值 1 → **0**（原版开场谁都没写 ⇒ 参数是默认 0 = 用户耳朵里的「很轻」）。
> ⚠ 但那一帧 `PlayCustomMusic` 与我们的 `SetParam(0)` 是**同一帧**发的，新的音乐实例可能还没建起来
> ⇒ 写空（这也解释了为什么前几版「开场值」怎么写都不对）。
> ⇒ `BossBgm.OnPlayerTurnStart` 里补一道：**玩家第 1 回合一开始**
> （`Hook.AfterPlayerTurnStart` 前缀，比战斗开始晚约 2 秒，实例肯定在了）**再写一次 0** ——
> 原版这一回合就是默认 0，必然对；也是最后一次机会（她第 1 回合收尾就写 1）。
> 日志认这两行：`BGM：墨影幻灵开场分段 = 默认 0（…）` 与
> `BGM：玩家第 1 回合一开始 ⇒ 再补写一次 vantom_progress=0（…）`。
> 其余同 v0.2.1327（重音 3 在「玩家刚看到彗星意图那一回合抽牌时」写；1 / 2 / 1 在回合收尾写）。


> ## 上一版（v0.2.1327）
> 用户 v0.2.1326 实机三条：「**第一回合怎么又肢解用长枪的音乐了，不应该是 1 吗**」（追问后：
> 「**战斗一开始就是 2**」）、「**进肢解音乐的时机偏晚了（应该在玩家正在抽牌的时候就进）**」、
> 「肢解的重音过早了（约 0.5s）」（量的是当时：写在出牌前 ⇒ 比彗星命中早约 0.5 秒）。
> 1. **开场值 1 → 0**（`PlayVanillaOther` 接管墨影幻灵那一首之后）：原版 `Vantom` **开场一个字节都不写**，
>    参数停在 FMOD **默认 0**；用户听原版时说的「第一回合很轻」⇒ **0 = 很轻那一段**，
>    **写 1 会被听成「长枪 / 蓄力」那一段** ⇒ 这就是「战斗一开始就是 2」的根因，
>    **也解释了更早那句「似乎第一回合就开始放第二回合的音乐了」（v0.2.1324）——同一个根因**。
> 2. **重音 3 提前到「玩家正在抽牌」**：新增 `BossBgm.OnPlayerTurnStart(herTurnNumber)`，挂在
>    `PlayerTurnStartTracePatch`（`Hook.AfterPlayerTurnStart` 前缀）⇒ 循环内第 3 回合（彗星回合）的 3
>    在**玩家刚看到彗星意图那一回合一开始**就写；`OnBossTurnStart`（她出牌循环前）降级为兜底。
>    循环内第 1 / 2 / 4 回合的 1 / 2 / 1 仍在回合收尾（`OnBossTurnEnd`）写。
>    ⇒ 玩家听到：第 1 回合 **0**、第 2 回合 1、第 3 回合**抽牌时就进 3**、第 4 回合 3、第 5 回合 1 …
>    ⚠ 副作用：**长枪（2）只剩「她第 2 回合结束 → 你第 3 回合抽牌」那 ~2 秒**（随后被 3 顶掉）——
>    用户要是觉得 2 也该有戏份，把它也提前到「玩家第 2 回合抽牌时」就行（同一处一行）。


> ## 上一版（v0.2.1326）
> 1. **墨影幻灵的写点表订正**（用户自己 `act 1` + `fight VANTOM_BOSS` 听完后：「第一回合（墨点）似乎用的是
>    1 准备的音乐（很轻），后面回合的墨点改用蓄力（2）的」＋ 之前「**肢解的重音偏早了**」）：
>    v0.2.1325 那句「`InkBlotMove` 一个字节都不写」是**错的** —— 原版一个循环是 **1 → 2 → 3 → 1**：
>    `InkBlotMove` 写 1（攻击 + `CustomScaledWait(1,1)` 之后，第 385 行）、`InkyLanceMove` 写 2
>    （攻击结算之后）、`DismemberMove` 写 3（**第一行**）、`PrepareMove` 写 1（**最后一行**）、
>    `AfterDeath` 写 5；**开场谁都不写**（参数停在默认 **0**）。
>    实机日志实证（那场 `fight VANTOM_BOSS`）：23:06:51→1 / 23:06:54→2 / 23:07:07→3 / 23:07:13→1 /
>    23:07:20→1 ⇒ 玩家每回合听到 第 1 回合 **0**、第 2 回合 1、第 3 回合 2、第 4 回合 3、第 5 回合 1、第 6 回合 1…
>    改动：① `OnBossTurnStart`（重音 3）的调用点从 `PlayPlannedCardsCoreAsync` **入口**挪到**出牌循环前一行**
>    （中间还隔着 `FireTurnStart` / 回能 / 抽牌 / 奥斯提收尾 / 彩虹机模仿学习）⇒ 重音不再偏早；
>    ② `OnBossTurnEnd` **补回循环内第 1 回合的 1** ⇒ 我们的写点顺序与时刻逐格等于原版；
>    ③ 开场仍写 1（清掉上一场残留的 3，听感与 0 同属「很轻」）。
>    附带结论：用户听到「后面回合的墨点像 2」但代码里每次墨点都写 1 ⇒ 那是关卡音乐自身的切换滞后
>    （FMOD 段落切换不是瞬时），我们能控的只有写点 / 写值 ⇒ 照原版对齐即可。
> 2. **能力面板**（`Core/BossInfoTable`，用户：「碎屑储的群攻能力改成无，愤怒战的改成弱」）：
>    碎屑储 弱 → **无**（`INFO_025`→`INFO_017`）、愤怒战 中 → **弱**（`INFO_003`→`INFO_025`）——
>    两只唯一的群攻牌（下砸 / 突破）在 v0.2.1296 那批削弱里都已经换成打击。
>    ⚠ 同一批削弱里**灾厄骨**的「碎骨」也换成了戳击（现在同样没有群攻牌），面板仍写「群攻能力：中」——
>    用户没提，等确认。


> ## 上一版（v0.2.1325）
> 用户：「不太对，本来错位一个回合，现在错位半个。似乎第一回合就开始放第二回合的音乐了」
> → 追问后拿到确切口径：「**与原版墨影幻灵一致**，但我感觉这与 1324 的不同」
> 「第一和第二回合的音乐似乎一样。**第二回合他出牌就切第三回合的音乐了，原本应该玩家第三回合再切**」。
> 根因（反编译 `.tmp/Vantom.cs` 逐行核对）：原版那三个 `UpdateMusicParameter(vantom_progress, …)`
> **并不都在招式开头** —— `DismemberMove`（重击）**第一行**写 3；`InkyLanceMove`（蓄力）在
> **伤害结算之后**写 2；`PrepareMove`（准备）在**动画之后**（方法末尾）写 1；`InkBlotMove` **一个字节都不写**。
> v0.2.1324 把三个值全塞在「她回合开始」⇒ 2 和 1 都比原版早了她出牌的**一整段**
> （日志实证：22:53:03 她第 2 回合**开头**就写 2，而玩家第 3 回合 22:53:10 才开始 ⇒ 用户听到的「半个回合」）。
> 改法：① `BossBgm.OnBossTurnStart`（她回合开始、`PlayPlannedCards` 开头）**只发重音 3**
> （循环内第 3 回合 = 她唯一的**彗星**回合 ↔ 原版重击肢解）；
> ② 新增 `BossBgm.OnBossTurnEnd`，在 `CharBossMonster` 回合收尾（`LastCompletedTurn = TurnNumber` 之前，
> 她的牌已全部结算、玩家下一回合还没开始）**发蓄力 2（循环内第 2 回合）/ 准备 1（循环内第 4 回合）**；
> 循环内第 1 / 第 3 回合收尾一个字节都不写。
> 段号映射与 4 回合折返（`VantomCycleRel` = `((turn-5)%4+4)%4+1`，剧本 5~8 循环）一字未改；
> 开场仍由 `PlayVanillaOther` 先写一次 `vantom_progress=1`。
> ⇒ 玩家听到的序列仍是 1,1,2,3,1,1,2,3（与原版墨影幻灵一致），但**每个切点都落在玩家回合的边界上**。


> ## 上一版（v0.2.1324）
> 用户：「碎屑储用的墨影幻灵的音乐不对，**提前了一回合**，错位了」。
> 根因：`vantom_progress`（平静 1 / 蓄力 2 / 重音 3）是在 `BossBgm.OnBossTurn` 里发的，而它挂在
> `PrepareTurn` —— 那是**玩家回合开始**（原版 `RollMove` 排意图）的时点 ⇒ 音乐提前了一整个玩家回合
> （日志实证：22:46:25 把 `剧本第 3 回合: 打 [COMET]` 与 `vantom_progress=3` 打在同一秒，中间隔着玩家整个第 3 回合）。
> 原版墨影幻灵是**它自己出招那一刻**才写（`INK_BLOT`/`PREPARE`→1、`INKY_LANCE`→2、`DISMEMBER`→3）
> ⇒ 新增 `BossBgm.OnBossTurnStart(turnNumber)`，在 `CharBossMonster.PlayPlannedCards`（她自己回合开始、
> 真正出牌前，`DeadForThisTurn` 之后）调用；`OnBossTurn` 里那段删掉。
> 段号映射没动：4 回合循环第 3 格 = 重音 = 她唯一的**彗星**回合（剧本第 3 / 第 7 回合，循环 5~8）；
> 开场仍由 `PlayVanillaOther` 先写一次 `vantom_progress=1`。


> ## ✅ 本版（v0.2.1323）
> 1. **铭记死亡**（用户：「让 Boss 的铭记死亡在多人时不再攻击生命值最低的玩家，而是固定为其锁定的玩家（玩家的不受影响）」）：
>    `Patches/MementoMoriLowestHpPatch` 的目标 `BossLockOn.LowestHpRealPlayer` → **`BossLockOn.TargetFor(boss)`**
>    （取不到才退回最低血）；`BossIntentBuilder.MementoMoriAimedElsewhere` 同步换同一判据（显示=真打）。
>    只拦我们 Boss 的影子玩家；真人玩家 / 原版怪仍是原版「打生命值最低的敌人」。单人局本来就是同一人。
> 2. **红蓝观补回三层候补**：`WATCHER_RUSHDOWN`（v0.2.757 落地）当时只注册进 `All` / 档位表、漏了 `WatcherRoster()`
>    ⇒ 正常抽阵容永远抽不到。现在三层候补 = 神格观 / Ω观 / 红蓝观 ⇒ 三层 18（14 基础 + 塔罗愚 + 3 观者），与 README 一致。
> 3. **百科表全部重生成**（自 v0.2.1296 起第一次）：`tools/wiki-dump`（113 + 观者 3747526116）→ build-site /
>    make-markdown / make-bosses-md / make-markdown-en / make-xlsx ⇒ `docs/wiki/index.html`、`boss-table(.en).md`、
>    `docs/bosses.md`、xlsx 都是 43 套设计。顺手修 `make-bosses-md.ps1` 数出 45 的老毛病
>    （观者第 1/2 幕在 data.json 里各有一条**空占位主设计** `WATCHER_DIVINITY 第N幕` ⇒ 按「名字以 ` 第N幕` 结尾」跳过）。
>    ⚠ `make-bosses-md.ps1` 必须存成 **UTF-8 with BOM**（edit 工具会丢 BOM ⇒ PowerShell 5.1 语法错，用 python 补回）。
> 4. `tools/wiki/i18n-en.json` 补 2 条备注英译 ⇒ 英文表 `all strings translated`。
> 5. ⚠ 坑：`BuildInfo.Tag` 里**不能有单个反斜杠**（C# 字符串字面量会报 CS1009）—— 路径一律用 `/`。


> ## ✅ 本版（v0.2.1322）
> 用户：「给他们仨加上收藏家藏品：刀忍：死神火焰刀 / 手忍：神力大耶稣 / 嘉豪忍：艾伦沃克」。
> 那三只是第三方附属模组 **CharBossesNinja**（「玩家boss：蕾忍」v0.7.8，作者虚空大队友，mods\CharBossesNinja）的 Boss，
> `BossKeys.CharacterOf(key)` 返回 **7** ⇒ `DownfallCollectibleCompat` 的 `LootTable` 查不到 ⇒ 以前一律不发牌。
> 改动：`Core/DownfallCollectibleCompat.cs` 新增 `NinjaLootFullName`（变体 key → LexNinja2 卡牌类型全名）
> + `NinjaLootByEncounter` 兜底 + `LexNinjaCard(fullName)`（**扫程序集名找 LexNinja**，只缓存找到的）
> + `TryNinjaLoot`，在 `ResolveLootCore` 变体表之后调一次：
> `LEXNINJA_BLADE → ReaperFlameBlade`（死神火焰刀）/ `LEXNINJA_HAND → PowerJesus`（神力大耶稣）/
> `LEXNINJA_JIAHAO → AlanWalker`（艾伦·沃克）。
>
> ### 附属模组速查（这次顺手查的）
> - 三个 Boss：刀忍(1 幕, 144/166)、手忍(2 幕, 213/223)、嘉豪(3 幕, 300/333)；意图表见 `docs/plans/ninja-addon-intent-tables.md`。
> - 它**编译期引用我们的公开 API**：`CharBossMonster`(DefSource/HasDeathSfx/MinInitialHp/MaxInitialHp)、
>   `CharBossEncounterBase<T>`(GetDominion)、`BossDefinition/BossScript/BossTurn/ScriptCard`；
>   Harmony 后缀我们的 `BossSelection.AvailableFor` + `BossKeys.EncounterOf/CharacterOf/ActOf/NumberOf/LabelOf/DesignNameOf/KeyOfEncounter`
>   + `BossConfigPanel.Build` + `CharBossMonster.PlayOne/PrepareTurn/FixActHp`。
>   ⚠ 这些签名以后不能随便改（改了要通知/兼容附属模组）。
> - 恐惧模式：只多遗物（刀忍 手里剑+苦无 / 手忍 金刚杵+意外光滑的石头 / 嘉豪 钨合金棍）+ 各自的「蕾忍的支配」。
> - 联机彩蛋：场上还有别的 Boss 时，嘉豪第一回合把队友挨个骂一遍 + 自己「啊难为啊难为」+ 999 层无实体 + 「羞耻」
>   （队友全灭才失去无实体）。
> - 控制台：`act 1/2/3` 再 `fight BLADE_NINJA_ENCOUNTER` / `HAND_NINJA_ENCOUNTER` / `JIAHAO_NINJA_ENCOUNTER`（必须对应幕，否则 `ScriptByAct[act]` 是 null）。


> ## ✅ `VideoPromoPin` 已关（v0.2.1321）
> 用户：「撤掉对 3 层 boss 的锁定」⇒ `Core/BossLineups.cs` 的 `VideoPromoPin` = **false**：
> （录制用常量与 `pack-dist` 硬闸仍在，要再拍视频把那一行改回 true。）
> 三层恢复两套组合等概率（不再固定 华丽猎 / 神格观）、前两层恢复六个角色、A4 共用匹配池可以换回原版 Boss。
> 录制用的常量（`VideoPromoAct3Main` / `VideoPromoEarlyChars`）与 `tools/pack-dist.ps1` 那道硬闸**都留着**，
> 要再拍视频把那一行改回 `true` 即可。

> ## 🚨 华丽猎那条「抽牌堆 ≤6 ∧ 华丽在手 ⇒ 一定能华出来 = 100%」曾经是**假的**（v0.2.1320 已修回 100%）
> 用户 2026-12-16 实机截图（回合 11、手牌 [华丽收场, 后空翻, 独门技术, 扫腿]、抽牌堆 1 张）：「？？？你不是说 100% 吗」。
> 根因：**模拟器的丢弃优先级表是手抄的，v0.2.1244 改了实机表（`ESCAPE_PLAN` 1 → 6）而模拟器没跟着改**
> ⇒ v0.2.1295~1316 那些 100% 全是拿过期表（ESCAPE_PLAN = 1）测的，实机是 **96.71%**（大样本 97.07%）。
> 修法：`DiscardPriority("ESCAPE_PLAN")` **6 → 1**（`sly-v1319` 全扫：0/2/3/4/5/6 都到不了 100%，只有 1 能）。
> 复测 `sly-v1320-verify.py`（**从 C# 源码解析实机表**喂给模拟器）：1446/1446 = **100.00%**、大样本 17680/17680、落地/场 3.62。
> ⚠ **以后测覆盖率一律用 `.tmp/sly-v1320-verify.py`**（它会把实机表与模拟器 `PRIO` 逐项对比），别再手抄表。

> ⚠ **v0.2.1304/1305 那一组**（光辉）：先撤掉预览里的减法（模组自己不扣），用户随后拍板
> 「失去的真言确实应该要减少光辉的伤害」⇒ v0.2.1305 改特殊效果（扣 `TotalMantraGainedThisCombat`）
> + 预览/卡面同步预演。v0.2.1303 = 奥斯提牌（戳击）伤害预览（意图 0 / 卡面 11 + 钙化双份），
> v0.2.1302 = 轰击储开场二阶段音乐（`ceremonial_beast_progress` 段号 0/1 订正）。

## 🔧 2026-12-17 排查：玩家数据收集「变少了、只剩我自己的」= 定时拉取脚本瘫了 12 天（**已修，未动模组版本**）

用户：「怎么感觉最近数据收集的变少了，大部分是我自己的，你看看是不是出了问题」。

**链路**（别忘）：玩家端只有飞书**群机器人** webhook（`BossConfig.BuiltInRelayUrl`，零鉴权）⇒ 每条记录作为
群消息发进那个群；**作者本机**另有一套飞书应用凭据（`feishuAppId/Secret/BitableAppToken/TableId`）⇒ 定时任务
`\CharacterBosses-FeishuPull`（每小时 :40）跑 `tools\feishu-group-pull.ps1` 把群消息捞回来写成多维表格行。
⇒ **作者自己的行是本机直连写表的，其他玩家的行全靠那个每小时任务。**

**根因**：12-05 那次「计划任务改走 wscript 隐藏入口」重写 `tools\feishu-group-pull.ps1` 时**把 UTF-8 BOM 弄丢了**。
Windows PowerShell 5.1 按 ANSI 读带中文的脚本 ⇒ 满屏 `Unexpected token`（`.tmp\feishu-pull.log` 里 12-05 17:42 起
**1032 行**解析错误）⇒ 每小时一次、**从 2026-12-05 16:45 起再没成功过一次**。
（`.cmd` / `.vbs` 都是纯 ASCII，没问题；状态文件 `.feishu-group-state.json` 的 `last_ts` 停在 12-05 16:45:25。）

**证据链**（都是实测）：
- `.tmp\feishu-pull.log`：`===== start 周六 2026/12/05 16:45:24 =====` 那次成功（群消息 0 条），
  下一次 `17:42` 就是 `feishu-group-pull.ps1:74 … Unexpected token '閰嶇疆缂哄皯'`（=「配置缺少」的乱码）⇒ 之后每小时间隔一条同样的报错；
- 多维表格：12-05 之后**只有**作者本机开发版本的行（v0.2.1111/1170/1195/1258-1273/1299-1322），
  已发布的 v0.2.1105/1106/1107 一条都没有 ⇒ 「大部分是我自己的」；
- 用修复后的脚本 `-DryRun`：拉取窗口 `2026-12-05 08:43 ~ 2026-12-17 04:11（UTC）`、群消息 **2364 条**、
  **新记录 1124 条**（就是被卡住的 12 天）。

**修法**：
1. 给 `tools\feishu-group-pull.ps1` **补回 UTF-8 BOM**（`.tmp/fix-pull-bom.py`），用 Windows PowerShell 5.1 的
   `[Parser]::ParseFile` 验过 0 错（2262 tok）；
2. 真跑一次补数据：**多维表格新增 1124 条**（状态文件指纹 2199 → 3323，`last_ts` 跟到今天）；
3. 顺手把 `tools/` 里**所有**「含非 ASCII 却没 BOM」的 `.ps1` 都补上（19 个，含 `feishu-export.ps1` /
   `feishu-clear-table.ps1` / `feishu-add-diag-table.ps1`），复查 0 个；
4. 留住一个扫描器：**`tools/check-ps1-bom.py`**（只报不改；`python tools/check-ps1-bom.py`）——
   同一个坑已经踩过三次（`pack-dist.ps1`、`make-bosses-md.ps1`、`feishu-group-pull.ps1`）；
5. 端到端验过隐藏入口：`wscript.exe //B //Nologo tools\feishu-group-pull-hidden.vbs` 跑通（群消息 0 条、新记录 0 条，状态已是最新）。

**补完后的日行数**（boss_fight，按 `at` 的 UTC 日期）：12-05 **271** / 12-06 **232** / 12-07 **246** / 12-08 **165** /
12-09 **170** / 12-10 **44** / 12-11 **26** / 12-12 **37** / 12-13 **6** / 12-14 **7** / 12-15 **22** / 12-16 **30**。
⚠ 12-13 之后确实也少（发布版停在 v0.2.1107，新的 v0.2.1235/1260/1262/1294/1335 是 12-14 之后才陆续发的）。

**顺带发现（没改，等用户定夺）**：`BuildInfo.Tag` 已经涨到 **153,119 字**（把历代版本说明全累加在字符串里），
而它被塞进**每一条** telemetry 记录（`mod` 字段）⇒ 本机 `charbosses-telemetry.jsonl` 一行 **511 KB**、
5 MB 只够放 10 行就轮转；启动那句 `[CharBoss] ===== CharacterBosses 构建：…` 也把整段 Tag 打进 `mod_log.txt`。
写表那侧有 `ShrinkCell` 截到 1000 字（所以表里没事），但**本机文件与日志被撑爆**。
要修的话：telemetry 的 `mod` 只放版本号（`Tag` 第一段），启动横幅只打前 ~200 字。

## 当前版本：v0.2.1345（已构建 111/113/115 通过；**已装机**；未打包/未发布）
- 改动：`src/Hooks/Core/BossLineups.cs` 的 `VideoPromoPin` true → false（撤掉三层 Boss 锁定）。
- 版本号 v0.2.1321（`BuildInfo.cs` + `CharacterBosses.json`）。

## 上一版：v0.2.1320（已装机）
- 改动：`src/Hooks/Core/GrandFinaleSilentScript.cs` 的 `DiscardPriority("ESCAPE_PLAN")` 6 → 1（含一大段依据注释）。
- 新脚本：`.tmp/sly-v1318-ship.py`（实机表 vs 模拟器表对比）、`.tmp/sly-v1319-prio-sweep.py`（档位全扫）、
  `.tmp/sly-v1320-verify.py`（**解析 C# 源码里的表**再测，防再犯）。

## 上一版：v0.2.1305（已装机）
- 用户 2026-12-16：「？回合开始时她失去的真言确实应该要减少光辉的伤害啊」（选了「让失去真言真的减光辉」）

### 本版改动（v0.2.1305）
- 观者模组的 `TotalMantraGainedThisCombat` 从来只加（`WatcherCombatHelper.GainMantra` 的 `+= amount`）
  ⇒ 我们**主动**在「她回合开始失去 N 层真言」那一步把同一笔也扣进计数器：
  新增 `WatcherCards.SubtractTotalMantraGained(owner, amount)`（钳到 0）+ 反射小工具 `TotalMantraProp`，
  调用点只有 `BossDevotionPower.AfterSideTurnStart` 一处。⚠ 满 10 层进神格消耗的那 10 层**不扣**。
- 预览改回「净变化」：`BossDevotionPower.ProjectTurnStartChange` = 虔信 buff + 手摇鼓 − min(真言层数, 6/5)；
  `BossIntentBuilder` 恢复 `if (delta != 0) damage = Math.Max(0, damage + delta)`（可为负）。
- **卡面也一起预演**：新 `WatcherRuntimePatches.InstallBrillianceCardFace`（运行期补
  `WatcherMod.BrillianceDamageVar.UpdateCardPreview` 前缀）⇒ 卡面 = 牌面 + (累计获得 + 净变化) 过伤害管道，
  只在 `runGlobalHooks=true`（真画卡面）时动手，`false`（我们自己读基础值）留原版口径免得双份。
- ⇒ 那一局（真言 6、累计 6、她回合开始失去 5、力量 −11、虚弱 3）：卡面 / 意图 / 真实伤害都是
  12 + 6 − 5 = 13 →（13 − 11）× 0.75 = 1.5 ⇒ **1**（都一致了）。

## 上一版：v0.2.1304（已装机）
- 用户 2026-12-16 截图（神格观 / 光辉）：「神格观光辉的伤害预览被低估了（应为 5 却显示 2）」

### v0.2.1304 改动（后来被 v0.2.1305 推翻一半 —— 见上）
- 根因：`ProjectTurnStartChange` 按「她回合开始真言的**净变化**」补 delta（`after - loss - cur`，
  把她特殊效果每回合扣的 5/6 层、满 10 层进神格时消耗的 10 层都减了进去），
  而光辉真实伤害 = `DynamicVars.Damage.BaseValue + WatcherCombatHelper.GetTotalMantraGained(owner)`
  = `WatcherStatePower.TotalMantraGainedThisCombat`，那个计数器**只增不减**
  （观者模组里唯一改它的地方 = `WatcherCombatHelper.GainMantra` 的 `+= amount`）
  ⇒ 扣真言 / 满 10 消耗都**不会**让光辉变小。
- 那一局被白减 4 点：真实 (12+6−11)×0.75 = 5.25 ⇒ **5**；算成 12+6−4 = 14 ⇒ (14−11)×0.75 = **2**。
- 修法：`BossDevotionPower.ProjectTurnStartChange` → **`ProjectTurnStartGain`**（只返回她回合开始
  会**新获得**的真言：`WatcherFaithPower` 虔信 buff + 手摇鼓 1 层）；`BossIntentBuilder` 改成
  `if (watcherMantraDelta > 0) damage += watcherMantraDelta;`；日志把「真言层数 / 本场累计」分开打。
- ⚠ 这条**推翻**了用户 2026-12-13「让回合开始时她失去的真言会减少光辉的伤害」的建模（扣的是 `Mantra`
  层数、光辉吃的是累计获得量，两件事不相干）。
- 证据：`.tmp/WatcherBrilliance.cs`（`OnPlay` 第 54-55 行）、`.tmp/BrillianceDamageVar.cs`
  （牌面预览 = `BaseValue + TotalMantraGainedThisCombat`，所以卡面本来就是对的、只有我们的意图错了）。
- 用户 2026-12-16 截图（灾厄骨 / 戳击）：「戳击的伤害预览会错误的因为亡灵契约师失去力量而降低
  （并且牌面上这个 11 的数值显然也不对）」

## v0.2.1303 改动（奥斯提牌伤害预览）
- **意图 0**：`BossDamagePredictor.OstyFinalDamage` 的 `dealer` 由 `Osty ?? 她自己` 改成 **`Osty`（没有就 null）**
  —— 她第一只奥斯提是到她第 1 回合开始才召唤的，所以玩家回合里 `Osty` 恒为 null，以前会退化成
  「出手者 = 她自己」⇒ 她的力量（那一局 −8）被算进奥斯提的攻击 ⇒ 戳击 6 → 0。奥斯提的攻击永远不吃她的力量/虚弱。
- **卡面 11**：新增 `src/Hooks/Patches/BossCardFaceDamagePatch.cs` —— 我们 Boss 的牌跑卡面预览时**只跑
  `Hook.ModifyDamage`（All）**，不再跑原版那一步 `CreatureCmd.GetDamageResultsPreview(...).Sum(...)`：
  玩家侧有带「为你而死」的随从（那局是真人玩家自己的 1 血奥斯提）时，承伤重定向那条记录（吃 6 掉 1 + 溢出 5）
  和溢出的 5 点（玩家 10 格挡）会各算一遍 ⇒ 6 + 5 = 11。判据 `Owner.Creature.Monster is CharBossMonster`，
  玩家自己的牌一个字节不碰。三个变量类都挂：`OstyDamageVar` / `DamageVar` / `CalculatedDamageVar`。
- **钙化双份**：`CalcifyPower` 只在 dealer 是奥斯提时由管道加，而 `BossIntentBuilder.CalcifyAdd` 与
  `OstyScaledDamage` 又各加一遍 ⇒ 有钙化时多算 +4。现在只在 `OstyFinalDamage` 补一次（奥斯提不在场时）。
- `GameCompat.ModifyDamage` 的 `target`/`dealer` 放宽成 `Creature?`。

## 上一版（v0.2.1302）改动（`src/Hooks/Core/BossBgm.cs`）
- **根因（段号抄错了）**：v0.2.1211 给轰击储换仪式兽那首曲子时按女王 `queen_progress` 的
  「1 = 一阶段 / 2 = 二阶段」照抄，而仪式兽这首是 **0 = 一阶段（原版不发 ⇒ 默认 0）/ 1 = 二阶段 / 5 = 死亡**。
  所以 `OnBossTurn(1)` 一上来就发 1 ⇒ 战斗第一秒就是二阶段音乐。
- `CeremonialPhase1` 1f → **0f**，`CeremonialPhase2` 2f → **1f**（醒来那一刻发的就是原版二阶段那个值）。
- 接管曲目那一刻（`PlayVanillaOther` 末尾，与女王那次开局写阶段并列）先摆一次一阶段 + 记一行日志；
  碎屑储的墨影幻灵那首同理开局摆回 `vantom_progress = 1`。
- `DeathParamOf` 补 `act1_boss_ceremonial_beast` / `act1_boss_vantom`
  ⇒ 轰击储 / 碎屑储被打死时也发 **5** 放这两首的死亡（胜利）段落（以前走「没有死亡段落 ⇒ 立刻还原」）。
- 版本号 v0.2.1302 + `BuildInfo.Tag` 写明依据。

## 权威依据（下次别再猜）
- `.tmp/bgm-param-labels.py`（新写的，用游戏自带 `fmodstudio.dll` 读 FMOD 参数描述）：
  `ceremonial_beast_progress` = 连续浮点 **0~5、默认 0**、没有 label（不是量化参数）；
  同曲第二个参数 `ringing` 0~1。`vantom_progress` 同样 0~5 默认 0。
- 反编译 `.tmp/CeremonialBgVfx.cs`：原版 `NCeremonialBeastBgVfx.UpdateVfxAndMusic` 在
  `CeremonialBeast { IsInSecondPhase: false }` 时**直接 return、一个字节都不写**；
  进二阶段（`CeremonialBeast.SetStunned` 里 `IsInSecondPhase = true`，被犁砸晕那一刻）才写 **1**，
  倒下写 **5**。`.tmp/QueenBg.cs`：女王 `AfterAddedToRoom` 写 1 / 火炬头死写 2 / 自己死写 5。
  `.tmp/Vantom.cs`：1（常态）/ 2（`InkyLanceMove` 蓄力）/ 3（肢解重击）/ 5（`AfterDeath`）。
- 实机日志佐证（`mod_log.txt` 13:46:35 那场轰击储）：整场**只有我们自己那一次**
  `UpdateMusicParameter(ceremonial_beast_progress=1)` —— 原版背景特效当时不在场（没写 5）。

## 本次发布（v0.2.1335，2026-12-17 完成）
1. ~~打包~~ → `tools\pack-dist.ps1`：`.dist\CharacterBosses-v0.2.1335.zip`（103.08 MB）
   ＋ `workshop\content\CharacterBosses`（7 个文件）＋ `.dist\CharacterBosses\`。
   ⚠ 打包脚本 `tools\pack-dist.ps1` 当时**丢了 UTF-8 BOM**（PowerShell 5.1 按 ANSI 解析 → 满屏语法错），
   已补回 BOM 再跑。
2. ~~wiki~~ → `wiki-dump`（113 实现 + 观者 3747526116）→ build-site / make-markdown / make-bosses-md /
   make-markdown-en / make-xlsx ⇒ 43 套设计、`docs/wiki/boss-table.en.md` = all strings translated、
   `docs/bosses.md` 43 个档位（12/13/18）、xlsx 总表 43 行。
3. ~~传工坊~~ → `tools\upload-workshop.ps1` 成功（物品 id 3830639796）。
   ⚠ **Steam 的「物品描述」上限 = 8000 字节**：description.txt 涨到 8345 字节时
   `SubmitItemUpdate` 在 `k_EItemUpdateStatusCommittingChanges` 报 `k_EResultInvalidParam`；
   压到 **7918 字节**后一次过（删的是那句「16 种语言逐语言枚举」，英文那行改成 all 16 languages）。
4. ~~推 GitHub~~ → `679fed1`（88 个文件，+4110/−1061），`git push origin HEAD` → main。
5. `.tmp/scan-mojibake.py` 报出的两处**旧**注释乱码已清理（提交 `1e016b7`）：`src/Hooks/Core/BossOsty.cs` 96 行、
   `src/Hooks/Core/BossHookBridge.SideTurn.cs` 1 行，U+FFFD 全部重写成可读中文（**只动注释**，三份实现重编 0 错误、已重装、版本串仍是 v0.2.1335）。
   ⇒ `.tmp/scan-mojibake.py` 现在 **0 个文件**。
6. `workshop/changenote.txt` 重写（顶部新增 v0.2.1295–v0.2.1335 这一轮的更新日志）。

## 近期版本一览（均未发布）
- v0.2.1345 根除骨：冰淇淋能量保留生效（照 ShouldPlayerResetEnergy）+ X 费牌预览段数实时
- v0.2.1344 预借时间声部轨抬高 6 dB（TurnDb −3 / LayerDb +1）
- v0.2.1343 引用重做：撤掉钟琴 quote 声部，把三层 Boss 动机 / 尖塔动机写进主旋律 `lead` 本身
- v0.2.1342 《肃清》引原版动机：t3 三层 Boss（E-F-C#-E-A-F）、t4 尖塔（E-F-G-F-E）、t5 两者（钟琴声部）
- v0.2.1341 遥测加 `platform` 列（OS.GetName）+ 多维表格已加同名列
- v0.2.1340 控制台 `fight` 开的局一律不进统计（`ConsoleFightTracePatch` 打标记；不再靠 lineup 猜）
- v0.2.1339 `BuildInfo.Tag` 瘦身（153 KB → 一句话，原文归档到 docs/plans/buildinfo-tag-archive.md） + 附属模组（蕾忍）Boss 的 lineup / console 判定修好，能被统计
- v0.2.1338 第三方皮肤 mod 兼容第四层（`BossThirdPartySkinCompat`：调 ATA_Silent 自己的入口 + 骨架 skin 自愈 + 诊断）
- v0.2.1337 根除骨衔接重做（照墨影幻灵：共用和声骨架 + 相位对齐 + 交叉淡入淡出；删掉三条衔接素材）
- v0.2.1336 根除骨自制 BGM《肃清》（回合轨 5 段 + 预借时间计数声部 4 段 + 触发重音）
- v0.2.1296 华丽猎削弱 28 张（0~6 仍 100%、落地/场 4.43→3.62）+ BGM 分段 28~19/18~11/10~7/6~0 + 她抽牌堆真实牌序
- v0.2.1297 神格观真言流失 5/4→6/5；保留观「确立基础」重做
- v0.2.1298 一层群攻削弱 + 碎屑储改回墨影幻灵 BGM（vantom_progress）＋彗星重音
- v0.2.1299 添柴战藏品 = 添柴 `Stoke`
- v0.2.1300 修自制 BGM 死后不停 / 没胜利音效（`BossBgm.StopCustomLayers`）
- v0.2.1301 ⚠ 录视频专用版（VideoPromoPin=true）+ pack-dist 硬闸
- v0.2.1302 修轰击储开场就放仪式兽二阶段音乐（段号 0/1）+ 这两首的死亡段落 5
- v0.2.1303 修奥斯提牌伤害预览（意图 0 / 卡面 11）+ 钙化双份
- v0.2.1304 修神格观「光辉」伤害预览被低估（只加不减：累计获得真言）
- v0.2.1305 「失去真言 ⇒ 光辉变弱」改成真的生效（扣 `TotalMantraGainedThisCombat`）+ 预览/卡面同步
- v0.2.1320 华丽猎：逃脱计划丢弃优先级 6 → 1（0~6 覆盖率 96.71% → 100%）+ 从 C# 解析实机表的验收脚本
- v0.2.1321 撤掉 `VideoPromoPin`（三层 Boss 锁定），恢复随机阵容 / 六角色 / 可换回原版 Boss
- v0.2.1324 碎屑储 BGM 写点从 `PrepareTurn`（玩家回合开始）搬到她自己回合开始
- v0.2.1335 反噬的画面：`Hook.BeforeCardPlayed` 前缀把 `cardPlay.Target`（`init`-only，走反射）换成她自己 ⇒ 导弹落点/命中特效也对
- v0.2.1334 反噬：改挂**全部** `CreatureCmd.Damage` 重载（115 的 `AttackCommand` 走 `DamageTargetData` 那个，1333 挂错了）
- v0.2.1333 修轰击储醒来后「反噬」不生效（`BombardBacklashPatch` 挂在 `CreatureCmd.Damage` 上兜底）
- v0.2.1332 战斗房背景：碎屑储→墨影幻灵、轰击储→仪式兽；轰击储二阶段场景变化（`NCeremonialBeastBgVfx` 前缀）
- v0.2.1331 重音提前量 300ms → 500ms（实测 860ms − 500 = 出牌后 360ms 写）
- v0.2.1330 重音 3 提前 300ms（出牌后 ~500ms 写；提前量自适应实测）
- v0.2.1329 重音 3 = **彗星命中那一刻**（`LoseHpInternal` / `DamageBlockInternal` 前缀）；删掉 `OnBossTurnStart`
- v0.2.1328 墨影幻灵开场那一下补写保险（玩家第 1 回合开始再写一次 0）
- v0.2.1327 墨影幻灵开场 1→0（原版是默认 0）+ 重音 3 提前到玩家回合开始抽牌时
- v0.2.1326 墨影幻灵写点订正（补回墨点的 1；3 挪到出牌循环前一行）+ 能力面板碎屑储群攻→无 / 愤怒战→弱
- v0.2.1325 再照原版三个写点的时刻拆开：3 在招式开头，2 / 1 在她这一手结算完之后
- v0.2.1322 附属模组「蕾忍」三只 Boss 的收藏家藏品（刀忍→死神火焰刀 / 手忍→神力大耶稣 / 嘉豪→艾伦·沃克）
