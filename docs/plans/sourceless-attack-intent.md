# 新意图「无来源伤害（攻势型）」+ 攻击意图的「所有人」改按 单体/群体 判定

> 状态：**已实现并装机（v0.2.1410）**，三目标 0 错误；运行时待实机验证（见 §7）。
> 2026-12-18 用户口述；用户另确认两条：灾厄层数直接当新意图的数值填；`IntentType` 仍报 `Attack`。
> 权威规格 = §1 的用户原话。

## 1. 用户原话（规格）

> 新增一个意图，属于攻势的一种，不过包含除闪电和暗黑充能球外的所有无来源伤害（包含群蛇形态、炸弹等能力的伤害，施加灾厄的层数），
> 图标为在攻势左下角加一个为你而死的图标但是画上一个红色的斜杠（代表不能被奥斯提等随从承担）（图标与攻势一样随伤害变化）
> 描述为：这个敌人将要攻击（所有人）造成x点伤害（y次）的无来源伤害，该伤害不能由其它单位代替承担。
> 该意图不会被眼部攻击等卡牌判定为攻击，不受力量虚弱易伤等影响（与原来的无来源伤害一样）
> 闪电和暗黑充能球的激发和被动伤害显示保持不变（因为之前改了，让他们先索敌奥斯提和瓦皮）
> （玻璃球不一样，因为其没有索敌，所以还是会绕过奥斯提直接打玩家，和其它无来源伤害归为一类）
> 让群体和单体攻击牌（以及刚刚新加的意图类型）会根据其为单体还是群体在描述中显示还是不显示“所有人”，而不再取决于玩家是否在玩多人

## 2. 现状（实现前）

- **无来源伤害那一组**目前画在手牌栏最右的「独立意图」行：
  `UI/BossHandPanel.Extra.cs` 的 `BuildIntentRow` → 每条都包成 **`RawAttackIntent(damage)`**（原样数字、不吃任何加成）。
  条目来源（合计见 `Core/BossSourcelessDamage.Total`）：
  冰雹风暴 `HailstormDamage` / 炸弹 `BombDamage` / 欧米伽 `OmegaRowDamage` /
  充能球被动 `OrbPassiveDamage(boss, out aoe)`（单体与群体拆两条）/ 药水 `BossPotionRow.PlannedDirectDamage` /
  抱抱先生 `MrStrugglesPlays.UpcomingDamage` / 水银沙漏 `MercuryHourglassDamage` / 黑洞 `BlackHoleAtTurnStart`。
  「最左列」另有一组：抱抱先生、黑洞、水银沙漏、招架盾（`leftDamages`）。
- **发布给原版的那一份**：`Core/BossSourcelessDamage.Total` 汇总后进 `NextMove.Intents`（`PublishVanillaIntents`，
  见 `Monsters/CharBossMonster.Turn.cs`），所以薄荷尖塔 / 随机数预测 / AI 顾问都按它算。
- **攻击意图的描述**走原版 `intents` 表 `ATTACK.description`：
  `这个敌人将要[gold]攻击[/gold]{IsMultiplayer:所有人|}造成[blue]{Damage}[/blue]点伤害{Repeat:choose(1):|[blue]{}[/blue]次}。`
  ⇒ 「所有人」由 **`IsMultiplayer = RunState.Players.Count > 1`** 决定（`AbstractIntent.GetIntentDescription`），
  **和「单体 / 群体」无关** —— 这就是用户要改的那条。
- **「算不算攻击」的判定**：`Patches/BossIntendsToAttackPatch.cs` 已经把 `MonsterModel.IntendsToAttack` 对**我们的 Boss**
  改成「按**会不会打出攻击牌**回答」（原版是 `NextMove.Intents.Any(i => i.IntentType is Attack or DeathBlow)`）。
  ⇒ 新增的「无来源伤害（攻势型）」意图只要**不算作那排攻击牌**，眼部攻击 `GoForTheEyes` 之类就不会把它当攻击。
- **闪电 / 暗黑充能球**：v0.2.1268+ 之后它们**会先索敌奥斯提/瓦皮**（见 `Patches/OrbPrefersDieForYouPetPatch`），
  所以它们留在原来的显示方式（**不进**新意图）；**玻璃球（无索敌）** 归到新意图里。
- 「为你而死」= `MegaCrit.Sts2.Core.Models.Powers.DieForYouPower`（图标取自它）。
- 原版 `IntentType` 枚举没有「攻势型无来源」这个值（`Attack, Buff, Debuff, DebuffStrong, Defend, Escape, Heal, Hidden, Summon, Sleep, Stun, StatusCard, CardDebuff, DeathBlow, Unknown`）⇒ 只能**自定义 `AbstractIntent` 子类**。

## 3. 方案

### 3.1 新意图类 `SourcelessAttackIntent`（新文件，`Core/SourcelessAttackIntent.cs`）

- **基类**：`AttackIntent`（或 `MultiAttackIntent`）——要满足「属于攻势的一种」（图标/数字档位跟攻势一样）。
- **块外语义**（像 `RawAttackIntent` 一样）：`GetTotalDamage` / `GetIntentLabel` 走**原样数字**（不吃力量/虚弱/易伤），
  多段时 `Repeats = y`、单段时 `y` 省略（沿用 `AttackIntent.Multi/Raw` 那套「段数 ≤1 就单段」）。
- **`IntentType`**：仍返回 `Attack`（要「攻势图标」），但
  **`IntendsToAttack` 已经由 `BossIntendsToAttackPatch` 接管**（按攻击牌判）⇒ 眼部攻击等不会被它带偏；
  ⚠ 还要在 `BossIntendsToAttackPatch` / 其它读 `NextMove.Intents` 的地方加一条：**这个新意图不算 `Attack`**（保险）。
- **图标**：攻势图标（**按伤害分档**，跟 `AttackIntent` 一样用那套 `intent_attack_{i}`）+ 左下角叠一个
  `DieForYouPower` 的小图标 + **一条红色斜杠**。
  做法：运行时用 `Image` 合成一张 `ImageTexture`（按档位缓存），`GetTexture(...)` 返回它。
  需要原版那套档位阈值（`NIntent` 里怎么把伤害→档位，反编译 `NIntent.UpdateVisuals`/`GetAttackIntentTexture` 抄同一套）。
- **描述**：走**我们自己的 `intents` 表键**（注入到 `LocManager` 的 `intents` 表，16 语言；
  zhs 就是用户给的那句）：
  `INTENT_SOURCELESS_ATTACK.description = 这个敌人将要[gold]攻击[/gold]{IsAoE:所有人|}造成[blue]{Damage}[/blue]点伤害{Repeat:…}的[gold]无来源伤害[/gold]，该伤害不能由其它单位代替承担。`
  `INTENT_SOURCELESS_ATTACK.title = 无来源攻势`
  `{IsAoE}` 由「这条是群体还是单体」决定（不是多人）。
- **哪些进这个新意图**（用户口径）：除 **闪电球 / 暗黑球** 的激发·被动以外的**所有无来源伤害**：
  冰雹风暴 / 炸弹 / 欧米伽 / **玻璃球**（被动与激发）/ 药水直伤 / 抱抱先生 / 水银沙漏 / 黑洞 /
  **群蛇形态**（`BossIntentBuilder` 里挂在每张牌下方那条 4/6 的）、**施加灾厄的层数**（灾厄那笔也按无来源伤害计）。
  同一类多段合并成一条（`x×y`）；**单段**的仍各自一条（与上一轮「意图状态机」的 R6 一致）。

### 3.2 「所有人」改按 单体 / 群体

- `AbstractIntent.GetIntentDescription`（protected virtual）返回的 `LocString` 里塞了 `IsMultiplayer`。
  **后置**（Harmony，`AccessTools.Method(typeof(AbstractIntent), "GetIntentDescription")`）：
  对我们的 Boss 发出的意图，把 `IsMultiplayer` 改成「**这条是不是群体**」：
  - 群体（`TargetType.AllEnemies` / 全场）⇒ `IsMultiplayer = true` ⇒ 文案显示「所有人」；
  - 单体 ⇒ `IsMultiplayer = false` ⇒ 不显示「所有人」。
  **与是否多人无关**（用户口径）。
- 需要知道「这条意图是单体还是群体」：在我们创建意图的地方（`BossIntentBuilder.IntentsFor` 等）
  给意图实例打标记（`ConditionalWeakTable<AbstractIntent, AoeTag>` 或我们自己的子类字段）。
- ⚠ 这只影响**我们的 Boss**；原版怪物仍按原版规则（多人时显示「所有人」）。

## 4. 落地步骤

1. `SourcelessAttackIntent`（含图标合成 + 描述 + 档位）+ zhs 文案注入；把「独立意图」那几行改成用它（闪电/暗黑球除外）。
2. 单体/群体 → 「所有人」：打标记 + 后置改 `IsMultiplayer`。
3. `NextMove.Intents` 那一份（`PublishVanillaIntents`）也换成新意图，并把 `BossIntendsToAttackPatch` 的判据确认不受影响。
4. 16 语言 `intents` 表补两条键；`docs\wiki` / `workshop\changenote.txt` 更新。
5. 实机：`fight SILENT_*`（群蛇形态/炸弹）、`fight DEFECT_RAINBOW_*`（充能球：闪电/暗黑**不进**新意图、玻璃球**进**）、
   单人与多人各看一次「所有人」是否按 单体/群体 显示。

## 5. 风险

- 图标合成要跟原版「攻势按伤害分档」一致，否则玩家会觉得「数字变了图标没变」。
- `IsMultiplayer` 在 `LocString` 里是占位符值；改它只影响文案，不动任何战斗逻辑（但要确认没有别的地方读它当「多人」判据）。
- 新意图若 `IntentType = Attack`，第三方模组（薄荷尖塔 / 随机数预测 / AI 顾问）会把它当攻势算进「即将受到的伤害」——
  这与用户「它是攻势的一种」的口径一致，但要确认它们不会因此把它当「会被招架/格挡的攻击」。

## 7. 落地记录（v0.2.1410）

- **新意图**：`src\Hooks\Core\SourcelessAttackIntent.cs` —— `: AttackIntent, IAllTargetsIntent`；
  文案键 `intents.INTENT_SOURCELESS_ATTACK.title/.description`（16 语言已加）；
  `GetTotalDamage`/`GetIntentLabel` 原样数字；`GetTexture` 运行时合成（基类攻势分档图标 + 左下 `DieForYouPower.Icon` 46% + 红斜杠，
  `ConditionalWeakTable<Texture2D,Texture2D>` 缓存）；`GetIntentDescription` 自带 `{IsAoE}`。
- **「所有人」按单体/群体**：`src\Hooks\Core\BossIntentAoE.cs`
  （`IAllTargetsIntent.HitsAllTargets`（`bool?`）+ `AttackIntent.GetIntentDescription` 后置覆盖 `IsMultiplayer` +
  `Mark(...)` 不覆盖已定标记）；装在 `BuildInfo.LogOnce`。判定来源：`BossIntentBuilder.IntentsFor` 的
  `IsAoE(card) || aoeFromCaller`（= `TargetType.AllEnemies`、万象斩、刀扇后的小刀），
  以及各构造点自己给的：群蛇形态/遗忘之魂/火焰药水/闪电球/暗黑 = 单体，烟囱/开信刀/卡戎之灰/黑洞/速行者/点穴/玻璃球/爆裂安瓿/独立意图合计 = 全体。
- **改用新意图的 12 处**（`RawAttackIntent|RawMultiAttackIntent` → `SourcelessAttackIntent`）：
  `BossIntentBuilder`（点穴、烟囱、开信刀、灾厄层数、群蛇形态、卡戎之灰、遗忘之魂、黑洞、速行者、艾伦·沃克）、
  `BossOrbSim.AppendIntents`（**玻璃球**激发，`Result.SourcelessKeys` 记账）、
  `BossPotionRow.IntentFor`（火焰药水 / 爆裂安瓿）、`CharBossMonster.Turn.cs`（无来源合计那一条）、
  `BossHandPanel.Extra.BuildIntentRow`（独立意图那一排）。
  **闪电 / 暗黑充能球保持 `RawAttackIntent`**（`BossOrbSim` 里显式 `Mark(false)`）。
- **不被眼部攻击当攻击**：沿用 `Patches\BossIntendsToAttackPatch`（按「会不会打出攻击牌」回答），新意图不影响它。
- **待实机验证**：新图标合成是否出图、`{IsAoE}` 文案、后置是否生效
  （日志：`「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置`、`「所有人」判定（按单体/群体，不看人数）`、
  `独立意图（…）：…（无来源攻势意图）`）。