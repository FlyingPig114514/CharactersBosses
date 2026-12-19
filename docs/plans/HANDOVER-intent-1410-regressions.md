# 交接报告：v0.2.1410「无来源攻势」新意图 + 「所有人」按单群体 改动的**回归修复**（给新对话）

> 写于 2026-12-18。**这份文件是唯一入口**，读完就能接手。
> 项目：`D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses`（StS2 模组 **CharacterBosses**）。

---

## 0. 一句话现状

v0.2.1410（新意图「无来源攻势」+ 描述里的「所有人」改按 单体/群体 判定）**已装机但有严重回归**，
用户实机截图后明确要求：**把这一大堆问题都解决，保证战斗中玩家的体验和之前相同或更好，
之前那些「对无来源伤害的特殊兼容」全部保留。**

**先做的一件事：把 v0.2.1410 的改动回滚成干净基线（见 §4）**，再一条一条重做。不要在 1410 的代码上继续打补丁。

| 项 | 状态 |
|---|---|
| 源码版本 | `v0.2.1410`（`src\Hooks\Core\BuildInfo.cs` 的 `Tag` + `src\CharacterBosses.json`） |
| PC 已装 | **v0.2.1410**（`D:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\CharacterBosses`） |
| git | `main` HEAD = `d9515e2`（v0.2.1410 改动，**只本地提交，未 push**）；上一个 = `33dfd90`（v0.2.1409 意图状态机片 1） |
| 创意工坊 3830639796 | 上是 **v0.2.1408**（1409 / 1410 都没上传） |
| 手机 | v0.2.1406（落后） |
| 上一版「用户认可」的行为基线 | **v0.2.1408**（`git 33dfd90` 里 src 就是 1408+1409，1409 只加了一个独立文件 `IntentGraphCompat.cs` + 一行调用，对战斗画面无影响） |

---

## 1. 用户这次投诉的原话（逐条，勿改写）

> 怎么意图都错位了？你在瞎改什么？
> 烟囱的无来源伤害怎么不显示了？
> 罗汉手是单体，怎么也显示成所有人了？
> 罗汉手的伤害预览被低估了4
> 为什么屏幕会经常闪？
> 好像所有单体的伤害全被你显示成所有人了
> 为什么新意图你要乱用自己的图标和字体？都用原版的啊！

**另外两条硬要求（原话）**：

> 你写个交接报告，让新对话把这一大堆（肯定还有很多我没发现的问题）都解决了，
> **保证战斗中玩家的体验和之前相同或更好**，**之前一些对无来源伤害的特殊兼容也要全部保留**

### 1.1 两张实机截图里我（旧对话）能看到的现象

**截图 A**（故障机器人 Boss，555 血，单人 3/2 能量）：
- 卡牌下面那一排意图**整排错位**：左边一个蓝色向上箭头（本该是「强化」），它右上方**浮着一行原始文本**
  `5[font size=18]×2[/font_size]`（= 烟囱 5×2 伤害的**标签文本**，BBCode **没被解析**、也没贴在任何图标上）；
- 中间「塞状态牌」的紫色图标下标着 `2`（正常）；再往右蓝向下箭头、盾牌、红剑 `4` 都正常；
- **烟囱那条攻势图标根本没出现**（只剩浮着的标签）⇒ 用户说的「烟囱的无来源伤害不显示了」；
- 场上那张「烟囱」牌本体正常（`每当你生成一张状态牌时，对所有敌人造成 5 点伤害`）。

**截图 B**（手忍，368 血，单人 2/2 能量）：
- 卡牌下面一排意图正常（`↑ 11⚔ 🛡` 之类）；
- 屏幕右上角有一个**新意图图标**，看着像「红色圆 + 几道红斜杠 + 数字 2」，**和原版画风不一致**（用户说「乱用自己的图标和字体」）；
- 屏幕左下角 hover 出来的 tooltip 是**原版「攻势」**：标题「攻势 ⚔」，正文
  「这个敌人将要攻击**所有人**造成 1 点伤害。」——**单人也写着「所有人」**，而伤害数字是 1（和那一排的 11 不是同一条），
  说明这条 tooltip 很可能属于**场上另一只单位**（截图左侧那只蓝色单位）的意图 ⇒ 要现场确认到底是谁的意图。

---

## 2. v0.2.1410 到底改了什么（回滚 / 局部撤销用）

用户需求原文与方案在 `docs\plans\sourceless-attack-intent.md`（§1 是用户原话，§7 是落地记录）。
用户当次还确认了两条：**灾厄层数直接当新意图的数值填**；新意图 **`IntentType` 仍报 `Attack`**。

### 2.1 新增文件（2 个）

| 文件 | 内容 |
|---|---|
| `src\Hooks\Core\SourcelessAttackIntent.cs` | `SourcelessAttackIntent : MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent, IAllTargetsIntent`。文案键 `intents.INTENT_SOURCELESS_ATTACK.title/.description`；`GetTotalDamage`/`GetIntentLabel` 原样数字；`GetIntentDescription` 自带 `{IsAoE}`；`GetTexture` **运行时合成图标**（基类攻势分档图标 + `DieForYouPower.Icon` 缩 46% 贴左下 + 自己画的红色斜杠像素），`ConditionalWeakTable` 缓存。 |
| `src\Hooks\Core\BossIntentAoE.cs` | `IAllTargetsIntent { bool? HitsAllTargets }` + Harmony **后置** 挂 `AttackIntent.GetIntentDescription`，把 `LocString` 里的 `IsMultiplayer` 覆盖成 `HitsAllTargets`；`BossIntentAoE.Mark(...)`（不覆盖已定标记）；`TryInstall()` 在 `BuildInfo.LogOnce`（「启动阶段 3/5」附近）被调用。 |

### 2.2 修改文件

- **`src\Hooks\Core\RawAttackIntent.cs`**：给 6 个类（`RawAttackIntent` / `RawMultiAttackIntent` / `LiveSingleAttackIntent` /
  `LiveBlockAttackIntent` / `LiveDelegateSingleAttackIntent` / `LiveMultiAttackIntent`）加 `, IAllTargetsIntent` 和
  `public bool? HitsAllTargets { get; set; }`。
- **`src\Hooks\Core\BossIntentBuilder.cs`**：
  - `IntentsFor` 末尾新增：`BossIntentAoE.Mark(built, aoeFromCaller || IsAoE(card))` + `BossIntentAoE.LogOnce(...)`；
  - **10 处** 把 `RawAttackIntent` / `RawMultiAttackIntent` 换成 `SourcelessAttackIntent`：
    点穴（印记掉血，aoe:true）、烟囱（times=smokeHits，aoe:true）、开信刀（aoe:true）、灾厄层数（aoe:`groupDoom`）、
    群蛇形态（times=plays，aoe:false）、卡戎之灰（aoe:true）、遗忘之魂（aoe:false）、黑洞（aoe:true）、
    速行者（times=drawCount，aoe:true）、艾伦·沃克（aoe:false）。
- **`src\Hooks\Core\BossOrbSim.cs`**：`Result.SourcelessKeys` 记账；`AddDamage(..., sourceless:)`；
  `Evoke` 里 `sourceless: orb is GlassOrb`；`AppendIntents` 里玻璃球 → `SourcelessAttackIntent(aoe:true)`，
  闪电 / 暗黑保持 `RawAttackIntent`/`RawMultiAttackIntent` 并 `Mark(false)`；玻璃球**不再**受 `randomAimElsewhere` 清零。
- **`src\Hooks\UI\BossPotionRow.cs`**：`IntentFor` 里火焰药水 / 爆裂安瓿 → `SourcelessAttackIntent(..., aoe: HitsAllPlayers(potion))`。
- **`src\Hooks\UI\BossHandPanel.Extra.cs`**：`BuildIntentRow` 里 `damages` 循环 → 除「充能球被动（单体）」外全用
  `SourcelessAttackIntent(damage, 1, aoe: !single)`（`single = kind.StartsWith("招架盾")`）。
  ⚠ 这里的 `Logger.Log` **每帧都会打**（没有限流）—— 闪烁嫌疑之一。
- **`src\Hooks\Monsters\CharBossMonster.Turn.cs`**：`PublishVanillaIntents` 里那句
  `all.Add(new Core.RawAttackIntent(sourceless))` → `new Core.SourcelessAttackIntent(sourceless, 1, aoe: true)`。
- **`src\Hooks\Core\BuildInfo.cs`**：新增 `Core.BossIntentAoE.TryInstall();` 一行（版本串同时改成 v0.2.1410）。
- **`content\localization\*\intents.json`（16 语言）**：新增 `INTENT_SOURCELESS_ATTACK.title/.description`
  （脚本 `.tmp\add-sourceless-intent-loc.py`）。zhs：
  `这个敌人将要[gold]攻击[/gold]{IsAoE:所有人|}造成[blue]{Damage}[/blue]点伤害{Repeat:choose(1):|[blue]{}[/blue]次}的[gold]无来源伤害[/gold]，该伤害不能由其它单位代替承担。`
- `workshop\changenote.txt`、`.dshwolf\STATUS.md`、`docs\plans\sourceless-attack-intent.md`（文档）。

### 2.3 这次**没有**改的东西（不要误伤）

- `Patches\BossIntendsToAttackPatch.cs`（「会不会算攻击」按**会不会打出攻击牌**回答）——没动，
  所以「眼部攻击不把新意图当攻击」这条**本来就已经成立**；
- 闪电源 / 暗黑球「先索敌奥斯提 / 瓦皮」的补丁（`Patches\OrbPrefersDieForYouPetPatch.cs` 等）——没动；
- 独立意图那一排的**数值算法**（`BossHandPanel.HailstormDamage / BombDamage / OrbPassiveDamage / MercuryHourglassDamage …`）——没动；
- `IntentGraphCompat.cs`（v0.2.1409 意图状态机兼容，片 1）——没动。

---

## 3. 每条投诉的**怀疑根因**与建议方向（按优先级）

> ⚠ 下面「根因」是**怀疑**，不是已证实的结论。请先按 §4 回滚到基线，再逐条用日志 / 实机截图证实。

### 3.1 意图整排错位 + 数字浮在外面 + 烟囱图标不见（最优先）

**怀疑**：`SourcelessAttackIntent` **直接继承 `AttackIntent`**。原版只有 `SingleAttackIntent` / `MultiAttackIntent`
两个具体实现（`docs\plans\_recon\Intents.txt` 里能看到全文），`NIntent` / 数字标签那套 UI 很可能是按
**具体类型或字段**（`IntentLabelFormat` / `Repeats` / `DamageCalc`）搭子节点的；我们插了一个原版没有的直接子类 ⇒
数字标签没进图标（变成浮空文本）、整行按「没有标签」的布局算 ⇒ 全部错位。
截图 A 里 `5[font size=18]×2[/font_size]` 把 BBCode **原样显示**出来，也说明「标签走了和原版不同的渲染路径」。

**建议**：**不要继承 `AttackIntent`**。改成继承我们**原来就在用**的 `RawAttackIntent` / `RawMultiAttackIntent`
（= `SingleAttackIntent` / `MultiAttackIntent`），**只**覆盖：
- `GetTexture(...)` → 换图标；
- `GetIntentDescription(...)` → 换文案；
**不要动** `GetIntentLabel` / `IntentLabelFormat` / `Repeats` / `GetTotalDamage` —— 那几样交给原版那条链路，保证「数字贴在哪、什么字体」和以前一模一样。

### 3.2 新意图「乱用自己的图标和字体」

**用户要求**：**全部用原版资源**。
- 图标：原版攻势 atlas 条目（`atlases/intent_atlas.sprites/attack/intent_attack_1..5.tres`，按伤害分档，
  就是 `AttackIntent.GetTexture` 那套）+ **原版**「为你而死」(`DieForYouPower`) 图标 + **原版**存在的「斜杠 / 禁止」类素材；
  **不要**运行时用 `Image` 逐像素画斜杠（`SourcelessAttackIntent.Compose` 里那段），也不要自己拼一个新画风。
  → 做法建议二选一：① 先查原版 `intent_atlas` / `atlas` 里有没有现成的「带斜杠 / 禁止」图标可直接用；
  ② 没有就**离线**做成一张静态 PNG（放 `content\` 随 pck 打包），运行时只 `ResourceLoader.Load`，不做像素合成。
- 文字：一律用原版 `intents` 表模板与**原版 BBCode**（`[gold]…[/gold]` / `[blue]…[/blue]` / `[font size=18]…[/font_size]`），
  **不要**自定义 font 标记、不要让 BBCode 漏出来（`GetFormattedText()` 才解析）。

### 3.3 「所有单体的伤害全被显示成所有人」

**怀疑**：`AttackIntent.GetIntentDescription` 的后置把 `IsMultiplayer` **无条件**覆盖成我们的 `HitsAllTargets`，
而标记的判定面太宽：
- `IsAoE(card)` = `card.TargetType == TargetType.AllEnemies`（+ 万象斩 + 刀扇后的小刀）——
  **需要实测**：罗汉手 `LEX_NINJA2_CARD_MONK_HAND`、以及各个 mod 的牌，`TargetType` 到底是不是 `AllEnemies`；
- `aoeFromCaller: true` 有 3 个调用点：`src\Hooks\Core\BladesGrowth.cs:544`、`src\Hooks\Core\BossScriptPlanner.cs:744`、
  `src\Hooks\Monsters\CharBossMonster.Turn.cs:969` —— 逐个确认是不是真的全体；
- 还有**别的造意图路径没有被打标**（`BossHandPanel` 每张牌那一行、`SilentBlades`、`InterceptPreview`、
  `GrandFinaleSilentBrain`、`IntentGraphCompat.Aggregate`），标记为 `null` 时后置不接管 ⇒ 那些仍按原版「按人数」；
  也就是说**同一屏上会同时出现两种规则**，很容易看成「单体也写所有人」；
- 截图 B 那条 tooltip 的伤害是 **1**，而那一排是 **11** ⇒ 那条「攻击所有人造成 1 点伤害」很可能属于
  **别的单位**（画面左侧那只蓝色单位）。请先确认它属于谁，再判断是不是我们标记错了。

**建议**：**先把这条规则整体撤掉**（删 `BossIntentAoE.TryInstall()` 那一行 + 恢复 `Mark` 调用），回到原版「按人数」的旧行为；
然后**只对我们 100% 确定是群体**的那些意图标 `true`（白名单，逐个列举），其余一律不接管。
宁可这条规则晚一版，也不要大面积改描述。

### 3.4 罗汉手伤害预览被低估 4 点

与 v0.2.1410 无关，来自上一版 **v0.2.1408** 的改动：`src\Hooks\Core\NinjaPreviewBonus.cs` 的 `LiveBlockBase`
现在只在「她自己回合（`BossActingDepth > 0` 或 `CurrentSide == Enemy`）」或她有 `BarricadePower` 时，
才把 `owner.Block` 算进罗汉手基数（原先无条件算 ⇒ 以前「高估」）。

用户现在说「**被低估 4**」⇒ 说明被排掉的那笔里应该有 4 点。请照日志里已有的诊断行
`[CharBoss] 罗汉手基数：…`（`NinjaPreviewBonus.LogBlockParts`）逐项核对：
`owner.Block` / 计划里前面那些牌会先给的格挡 / 忍术格挡（含敏捷）/ 木乃伊格挡。
**注意「少 7 点」是更早的悬案**（T2 实测 `+7 啊木乃伊 → +4 木乃伊 → +7 忍术 = 18 → 伤害 19`，
`MummyMummy` 只 `ApplySelf<MummyPower>`、`MummyPower` 给 Amount=4、`PaelsFlesh` 只管能量，来源未明）。
两者可能同源：**正确解可能是「排除她在回合开始时会被清掉的那部分，但把她本回合会新拿到的那部分算进来」**。

### 3.5 屏幕经常闪

**嫌疑（按可能性）**：
1. `SourcelessAttackIntent.GetTexture` 每帧被调用且做 `Image` 操作 / 建 `ImageTexture`（新意图被大量使用 ⇒ 每帧都有）；
2. `BossHandPanel.Extra.BuildIntentRow` 里的 `Logger.Log` **每帧打**（没限流）⇒ 卡顿 / 掉帧，看着像闪；
3. `BossFrameTickPatch` 里的 `PublishVanillaIntents()` 调用点（每帧 + 4Hz）与意图内容每帧变化 ⇒ `NIntent` 反复重建 / 重排；
4. `IntentGraphCompat` 每帧反射重建整张图（v0.2.1409 新增，虽然只在打开状态机视图时跑，但要确认没装/没开时也跑）。

**排查办法**：先回滚到 v0.2.1408 看闪烁是否消失（确认是不是本版引入）；再用 `mod_log.txt` 看有没有刷屏行；
必要时在 `GetTexture` / `BuildIntentRow` 加**限流**日志计数。

---

## 4. 建议的处置顺序

1. **回滚到干净基线**
   ```powershell
   git revert --no-commit d9515e2        # 或 git checkout 33dfd90 -- src content workshop
   ```
   然后**只把版本号保留在 v0.2.1411**（`src\Hooks\Core\BuildInfo.cs` 的 `Tag` + `src\CharacterBosses.json`），
   `tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=115|113|111` → 三目标 0 错误
   → `cmd /c "cd /d <root> && install-mod.bat"`（要看到 `[verify] 3 份实现的版本串都是 vX  OK`）。
   **先确认回滚后罗汉手那 4 点是不是还在**（若还在 ⇒ 那是 1408 的问题，单独处理，别和新意图混在一起）。
2. **重做新意图**（§3.1 + §3.2）：继承我们原有的 `RawAttackIntent` / `RawMultiAttackIntent`；图标走原版素材；
   文案用原版 BBCode。**先只接 1~2 处**（建议先用「烟囱」或「炸弹」这种独立意图），装机实机看一屏，确认没破坏布局。
3. **再把范围扩到其余无来源伤害**（一次 2~3 处，一次一装机一截图）：
   群蛇形态 / 开信刀 / 卡戎之灰 / 遗忘之魂 / 黑洞 / 速行者 / 艾伦·沃克 / 点穴 / 灾厄层数 / 玻璃球（激发 + 被动）/
   药水 / 独立意图合计。**闪电球与暗黑球保持原样**（用户已确认，它们已改成先索敌奥斯提 / 瓦皮）。
4. **最后再考虑「所有人」按单群体**（§3.3）：白名单式，只标明确的群体意图；不确定的一律不接管。
5. **罗汉手 4 点**（§3.4）与**闪烁**（§3.5）单独提交，各自有日志证据。
6. 每修一条都在 `workshop\changenote.txt` + `.dshwolf\STATUS.md` 记一行；**上传工坊 / push / 打包前先跟用户说明**。

---

## 5. 必须保留的东西（用户点名「之前那些对无来源伤害的特殊兼容也要全部保留」）

**这些都在 `src\Hooks\Core\BuildInfo.cs` 的 `LogOnce()`（第一帧）里安装**，回滚时一个字都不能丢：

| 兼容 | 文件 | 干什么 |
|---|---|---|
| 薄荷尖塔（MintySpire2）「即将受到的伤害」 | `Core\MintySpireDamagePreviewCompat.cs` | 它按**意图**算回合结束伤害；我们那笔「无来源合计」由 `PublishVanillaIntents` 发布进 `NextMove.Intents` 它才算得到 |
| 随机数预测（RandomForeseer）伤害预览 | `Patches\RandomForeseerDamagePreviewCompat.cs` | 同上，挂它的 `CombatPredictionProjector` 后置 |
| AI 顾问（SpireAdvisor）词表 / 目标过滤 | `Patches\SpireAdvisorVocabAliasPatch.cs`、`Patches\SpireAdvisorUnselectablePetPatch.cs` | 让顾问认识我们 Boss 的特殊效果；不把敌方奥斯提当可选目标 |
| 拦截（联机无色牌）预览 | `Core\InterceptPreview.cs` | 群攻 ×(护着的人数+1)、单体 1 倍 |
| 意图状态机（Intent Graph 2）兼容 片 1 | `Core\IntentGraphCompat.cs`（v0.2.1409） | 每回合一个节点、攻势逐张、其余同类合并、塞状态牌累加 |
| 群蛇形态 / 黑暗球锁定收窄 | `Patches\SerpentFormLockOnPatch.cs`、`Patches\DarkOrbLockOnPatch.cs` | 随机 / 球被动只打她锁的那位 |
| 闪电源 / 暗黑球先索敌奥斯提 / 瓦皮 | `Patches\OrbPrefersDieForYouPetPatch.cs` | **用户明确要求保留**（这也是「闪电 / 暗黑球显示保持不变」的前提） |
| 「算不算攻击」按会不会打出攻击牌 | `Patches\BossIntendsToAttackPatch.cs` | 眼部攻击之类的判据；新意图天然不算攻击 |
| 原版意图条隐藏 | `Patches\HideVanillaBossIntentPatch.cs` | 我们自己的手牌栏意图才是玩家看的 |
| 炼药猎可挡失去生命 / 瓦皮承伤诊断 / 弹幕尖塔 / 斗兽场 | `Patches\BrewerBossBlockablePipelinePatch.cs`、`WuppyRedirectTracePatch.cs`、`DanmakuSpireDeathFactsCompat.cs`、`ColosseumLegacyLookupCompat.cs` | 与本次无关，**别动** |
| 观者运行期补丁 | `Core\WatcherRuntimePatches.cs` | 同上 |

**还要保留的行为口径**：
- 无来源伤害的**真实结算**一点都不能改（不吃力量 / 虚弱 / 易伤，`Unpowered`）；本次只动**显示**；
- 独立意图那一排的**数值**（冰雹风暴 / 炸弹 / 球被动 / 药水 / 抱抱先生 / 水银沙漏 / 黑洞 / 欧米伽）不能变；
- 「无来源合计」那条仍然**必须**进 `NextMove.Intents`（第三方靠它，`Core\BossSourcelessDamage`）；
- **`IntentType` 仍报 `Attack`**（用户确认：「它本来就应该被算做即将收到的伤害」）。

---

## 6. 环境 / 命令 / 约束（照抄即可）

### 6.1 常用命令

```powershell
# 构建（三个目标都要 0 错误）
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=115
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=113
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111

# 装机（先确认游戏没开：Get-Process -Name "SlayTheSpire2"）
cmd /c "cd /d `"D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses`" && install-mod.bat"
#   期望：[verify] 3 份实现的版本串都是 vX  OK

# 反编译（没有 references\sts2.dll，要用游戏目录那份）
$dll="D:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\sts2.dll"
tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll type  $dll "^正则$" 1
tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll method $dll "^类型正则$" "^方法正则$" 8
#   现成的意图反编译全文：docs\plans\_recon\Intents.txt（AbstractIntent / AttackIntent / SingleAttackIntent / MultiAttackIntent）

# 启动游戏看日志（Steam 必须先登录）
powershell -ExecutionPolicy Bypass -File tools\launch_sts2.ps1
powershell -ExecutionPolicy Bypass -File tools\wait_sts2.ps1
#   mod_log: %APPDATA%\SlayTheSpire2\logs\mod_log.txt   godot: godot.log
powershell -ExecutionPolicy Bypass -File tools\close_sts2.ps1
```

### 6.2 日志关键字（验证用）

- `===== CharacterBosses 构建：vX / 日期（…） =====`
- `意图状态机（Intent Graph）兼容：已挂上 2 个入口…`（v0.2.1409 已实测装上）
- `「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置`（v0.2.1410 加的，**回滚后会消失**）
- `[CharBoss] 独立意图（…）：N 点（…）`、`[CharBoss] 原版意图：补进无来源伤害 N 点（…）`
- `[CharBoss] 罗汉手基数：…`

### 6.3 控制台打 Boss（实机验证用）

见 `docs\plans\console-boss-debug.md`：一局进行中按 `**` / `'` 等开控制台，`fight <遭遇ID>`
（例：`fight NECROBINDER_DOOM_BOSS_ENCOUNTER` 灾厄骨、`fight DEFECT_CLAW_BOSS_ENCOUNTER` 物理机、
`fight LEXNINJA_HAND_BOSS_ENCOUNTER` 手忍…以文件里的表为准）；`act N` 原地换幕。

### 6.4 用户偏好与硬约束（务必遵守）

- **中文汇报**；**需要日志原文证据**（贴 `mod_log.txt` 原行）；**不要用子代理**。
- **上传工坊（3830639796）/ 打包 / git push 之前先说明**（工坊上传流程：`tools\mk-workshop-json.ps1` → `tools\upload-workshop.ps1`，Steam 需在跑）。
- **用户联机时绝不关他的游戏、不装模组**：装机前先 `Get-Process -Name "SlayTheSpire2"`；被占用就等用户退出。
- 生成器 `.ps1` 必须是 **UTF-8 带 BOM**（`edit` 工具会去掉 BOM → 用完要补写回）。
- **别跑 `tools\wiki\apply-overrides.ps1`**（已过时，会把 `index.html` 从 1.29MB 砍到 567KB）。
- 手机：`adb -P 5039 -s A3TE026721000487`（腾讯 Androws adb 抢 5037，**必须 `-P 5039`**）。
- 用户对「无来源伤害」的设计口径（历史）：
  **攻势意图 = 造成伤害 或 施加灾厄**；无来源伤害不吃力量 / 虚弱 / 易伤；
  闪电 / 暗黑充能球「先索敌奥斯提 / 瓦皮」是**已经改好的正确行为**，不要动。

---

## 7. 待办清单（按建议顺序）

- [ ] **回滚 v0.2.1410**（`git revert d9515e2` 的 src/content/workshop 部分），版本号 → **v0.2.1411**，三目标 0 错误 + 装机；
      实机确认：意图那一排**不再错位**、烟囱的攻势图标**回来了**、没有「所有人」满屏、闪不闪。
- [ ] 确认**罗汉手那 4 点**在回滚后还在不在（在 ⇒ 属 v0.2.1408 遗留，单独修；照 `罗汉手基数：` 日志逐项对）。
- [ ] **重做新意图**：继承 `RawAttackIntent` / `RawMultiAttackIntent`（**不要**直接继承 `AttackIntent`）；
      只覆盖 `GetTexture` + `GetIntentDescription`；原版素材、原版 BBCode。
- [ ] 逐处接入无来源伤害（每次 1~3 处，一次一装机一截图）：烟囱 / 开信刀 / 卡戎之灰 / 遗忘之魂 / 黑洞 / 速行者 /
      艾伦·沃克 / 点穴 / **灾厄层数** / **玻璃球（激发 + 被动）** / 药水 / 群蛇形态 / 独立意图合计。
      **闪电球与暗黑球保持原样。**
- [ ] 「所有人」按单群体：白名单式重做（或明确告知用户先不做），并实测每张相关的牌 `TargetType`。
- [ ] 闪烁：定位（§3.5 四个嫌疑），修完给日志证据。
- [ ] 保留验证：薄荷尖塔 / 随机数预测 / AI 顾问 / 拦截 / 意图状态机的日志行都还在（`BuildInfo.LogOnce` 那几条）。
- [ ] 文档：`workshop\changenote.txt`（新版本条目要**写清回归修复**）、`.dshwolf\STATUS.md`、
      `docs\plans\sourceless-attack-intent.md`（把 §7 的落地记录按最终实现改写）。
- [ ] 之后才是：git push、工坊上传（1409+1410+1411 一起）、手机推包、Intent Graph 片 2（R8「给牌」意图等）。

---

## 8. 相关文件速查

| 用途 | 路径 |
|---|---|
| 本次需求的规格（用户原话） | `docs\plans\sourceless-attack-intent.md` |
| 意图状态机兼容（片 1 + 片 2 清单） | `docs\plans\intentgraph-compat.md` |
| 原版意图反编译全文 | `docs\plans\_recon\Intents.txt` |
| 我们的攻击意图家族 | `src\Hooks\Core\RawAttackIntent.cs` |
| 造意图的总入口 | `src\Hooks\Core\BossIntentBuilder.cs`（`IntentsFor` / `IntentsForCore`、`IsAoE`、`DoomIntentAmount`） |
| 充能球模拟（激发 / 被动） | `src\Hooks\Core\BossOrbSim.cs` |
| 无来源合计（给第三方） | `src\Hooks\Core\BossSourcelessDamage.cs` |
| 手牌栏意图 UI（含独立意图一排） | `src\Hooks\UI\BossHandPanel.Extra.cs` |
| 发布原版意图 | `src\Hooks\Monsters\CharBossMonster.Turn.cs` → `PublishVanillaIntents` |
| 药水意图 | `src\Hooks\UI\BossPotionRow.cs` |
| 罗汉手预览 | `src\Hooks\Core\NinjaPreviewBonus.cs` |
| 启动 & 补丁安装总入口 | `src\Hooks\Core\BuildInfo.cs`（`LogOnce`） |
| 本地化意图表（16 语言） | `content\localization\<lang>\intents.json` |
| 版本号 | `src\Hooks\Core\BuildInfo.cs` 的 `Tag` + `src\CharacterBosses.json` 的 `version` |
