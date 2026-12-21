# 把 5 只蕾忍 Boss 彻底变成本模组自己的代码（native port）

> 用户 2026-12-17：「能不能把这个和其它蕾忍 boss 都彻底变成本模组的一部分（就像观者 boss 那样）？我去删原本的」
> 当前已装机 **v0.2.1380**。本文件是这轮改造的**唯一入口**：现状 → 差距 → 分阶段做法 → 风险。

## 0. 现状（v0.2.1380，已实机验证）

* 5 只蕾忍 Boss＝刀忍 `LEXNINJA_BLADE`（1 幕）/ 手忍 `LEXNINJA_HAND`（2 幕）/ 姆忍 `LEXNINJA_MU`（2 幕）/
  嘉豪 `LEXNINJA_JIAHAO`（3 幕）/ 厨忍 `LEXNINJA_CHEF`（3 幕，v0.2.1379 并入）。
* **实现仍出自作者的两个二进制**（我们只当宿主，不改作者一行代码）：
  | 附属 | 版本 | 存放 | 装机后 | 加载器 |
  | --- | --- | --- | --- | --- |
  | `CharBossesNinja` | 0.10.22 | `vendor\CharBossesNinja\` | `CharBossesNinja.dll.bin` | `Core/NinjaAddonLoader.cs` |
  | `CharBossesChef` | 0.1.0 | `vendor\CharBossesChef\` | `CharBossesChef.dll.bin` | `Core/ChefAddonLoader.cs` |
* 加载条件：**装了 `LexNinja2` 才加载**（同观者 Boss 那道门控）；`ModManager.TryLoadMod` 后缀 → `SetLanguageInternal` 后缀 →
  `ModelDb.Init` 后缀，三道时机；载进本模组同一个 ALC + `AssociateAssemblyWithMod("CharacterBosses", asm)` + 反射调
  `*.Plugin.Initialize()`。
* 玩家侧已经**只有一个模组文件夹**（独立版删掉即可，v0.2.1380 实测：删掉后内置版接管，
  `内置厨忍附属自检：LEXNINJA_CHEF 的遭遇 CHEF_NINJA_ENCOUNTER 已进 ModelDb`）。

## 1. 「彻底变成自己的代码」＝ 还差什么

| 项 | 现在是 | 目标 |
| --- | --- | --- |
| 源码归属 | 作者的 dll（vendored 二进制） | `src/Hooks/**` 下我们自己的 `.cs`，编进三份 Impl |
| 数据表（遗物/卡组/剧本/特殊效果/能量手牌） | 作者 def 里写死 + 我们用 `NinjaBossOverrides` 事后改 | 我们的表（`BossDefs` 那一套写法） |
| 机制代码 | 作者的 Power / Patch / Dominion | 我们的 Power / Patch |
| 本地化 | 附属运行时 `MergeWith` 注入 | 可继续运行时注入（`NinjaMuCompat` 已是这套），也可进 `content/localization/*` |
| 门控 | 加载器看 `LexNinja2` 在不在 | 候选池按 `LexNinja2` 在不在过滤（同 `WatcherModPresence`） |

## 2. 硬约束（决定做法）

1. **本模组编译期不能引用 `LexNinja2.dll`**（它是可选依赖）。⇒ 蕾忍的牌 / 遗物 / 角色模型类型
   一律**运行时按名解析**（`asm.GetType("LexNinja2.LexNinja2Code.Cards.Commons.ShakeShakeHands")`），
   我们已经这么做过（`NinjaBossOverrides.RelicOrCardType`、`NinjaKela.EnsureReflection`）。
2. **不能让「没装蕾忍」的玩家崩**。⇒ 所有蕾忍内容的构造必须**先问**「蕾忍在不在」再动手
   （`NinjaTypes.Available`）；不在就返回空定义 + 不进候选池。
3. **不能丢已经调好的东西**：刀忍 12 回合剧本/循环 8~12、手忍拿牌与说明、姆忍 48 张卡组 + 死亡轮盘 + 剃刀牙、
   嘉豪 T1、蕾克拉（忍术扣费/藕盒/回合返还/显示对齐/徽章）、抽牌印牌拦截、无量纲「涅奥口径」血量……
   这些是**我们**在 `NinjaBossOverrides` / `NinjaMuCompat` / `NinjaKela` / `NinjaPreviewBonus` /
   `NinjaHandStolen` / `NinjaBossRules` 里写的，移植时必须原样带过去（判据从「附属类型」换成「我们的类型」）。

## 3. 分阶段（每阶段都要实机验证后再进下一阶段）

### 阶段 A：厨忍 `LEXNINJA_CHEF`（**有作者完整源码** ⇒ 最好迁）—— ✅ 已完成（v0.2.1382）
素材：`.tmp/chef-src/*.cs`（10 个文件、约 1700 行，作者写得很清楚）。要做的转换：
* `typeof(LeLiSu)` 之类 ⇒ 运行时按名解析（表驱动，一处集中）；
* `ChefNinjaBoss / ChefNinjaEncounter` ⇒ 继承我们的 `CharBossMonster` / `CharBossEncounterBase<T>`，
  `TierAct => 2`（钉死第三幕，替代 `ChefRoster` 那 8 个后缀）；
* `ChefRoster`（补 `BossSelection.AvailableFor` / `BossKeys.*`）⇒ **直接写进我们自己的表**，不用再挂后缀；
* `ChefRelicPatch`（排遗物顺序）⇒ 用我们 `ShadowPlayerFactory` 现成的顺序机制；
* `ChefKfc`（肯德基进食增益）/ `ChefTurnTick`（血量校正、展示 buff、太痛苦了、蕾克拉同步、开饭、
  黑字斩 3 次上限）/ `ChefPatches`（佛和神呐不随机、克隆附魔、印牌拦截、肯德基语音）/ `ChefLoss`（两句败北台词）
  ⇒ 逐条搬，判据用我们的类型；
* 本地化（`CHEF_NINJA_BOSS.*` / `CHEF_KFC_POWER.*` / `CHEF_KELA_POWER.*` / `CHEF_NINJA_ENCOUNTER.*`）⇒ 继续
  运行时 `MergeWith` 注入（放 `NinjaChefLoc.Apply`，同 `NinjaMuCompat.ApplySpecialText` 那一套）；
* 蕾克拉：厨忍的展示 buff 叫 `ChefKelaPower`，`NinjaKela.Mirror` 已经认这个名字（v0.2.1379 改的）；
* 验完就删 `vendor\CharBossesChef\`、`ChefAddonLoader.cs`、install-mod.bat 里那段 copy。

**落地（v0.2.1382）**：`Core/NinjaTypes.cs`（蕾忍类型运行期解析层）、`Core/ChefNinjaDef.cs`（剧本/卡组/遗物/优先序/血量）、`Core/ChefMechanics.cs`（回合结算 + 进食增益 + 开饭播报 + 克隆附魔 + 遗物顺序 + 黑字斩 3 次上限 + `ChefLoc`）、`Powers/ChefPowers.cs`（`ChefKfcPower` / `ChefKelaPower` + 图标）、`Monsters/CharacterBosses.cs` 里的 `ChefNinjaBoss`、`Encounters/CharBossEncounters.cs` 里的 `ChefNinjaEncounter`（`TierAct => 2`）、`BossKeys` 登记（角色下标 7、第三幕、`NinjaRoster()` 门控 LexNinja2、`EncounterKeyAlias` 把 `CHEF_NINJA_ENCOUNTER` 对到 `LEXNINJA_CHEF`）。已删除 `ChefAddonLoader.cs` 与 install-mod.bat 的那段 copy（vendored 的 dll 留在 `vendor\CharBossesChef\` 作备份，不再安装）。

### 阶段 B：4 只蕾忍（**只有反编译**，`.tmp/ninja-src/` 72 文件 ≈ 7000 行）

> **执行方式（v0.2.1383 起）**：作者的附属仍加载（另外 3 只还在用它）⇒ 我们新写的类**必须换模型 id**：
> 类名加 `Lex` 前缀（`LexBladeNinjaBoss` / `LexBladeNinjaEncounter`），模型 id 变成 `MONSTER.LEX_BLADE_NINJA_BOSS` /
> `ENCOUNTER.LEX_BLADE_NINJA_ENCOUNTER`，和附属的 `BLADE_NINJA_*` 并存不撞车。控制台打我们的新刀忍：
> `fight LEX_BLADE_NINJA_ENCOUNTER`。**阶段 C 删掉附属后把类名改回去**（id 也就回到作者那套）。
> 文案我们自己注入（`LexNinjaLoc`，键用我们的 id）。

#### B-1 刀忍 —— ✅ 已完成（v0.2.1383）
* `Core/LexBladeNinjaDef.cs`（剧本 12 回合 / 循环 8~12、遗物 藕盒+餐券+永冻冰晶、进阶 8 暗秽爬行+护喉甲 / 进阶 9 岚刀一直切+岚刀、
  优先序 10 条、角色基础 68 ⇒ 涅奥口径 188）、`Core/LexBladeNinjaMechanics.cs`（回合结算 / 攻击牌记账 / 我们谁也别还手 3 回合冷却 /
  恐惧遗物 手里剑+苦无 / 握握手·暗秽爬行·人民收米术 回合升级 / `LexNinjaLoc`）、`Core/NinjaRuntime.cs`（蕾忍系公共账本：
  `NinjaBossState` / `NinjaStates` / `NinjaShared`）、`Powers/NinjaFamilyPowers.cs`（`NinjaKelaPower`、`LexBladeNoRetaliationPower`）、
  `Core/NinjaDominion.cs`（恐惧模式的「蕾忍的支配」先转发给附属那只；阶段 C 换成我们自己的模型）。
* 判据统一：`NinjaBossRules.IsNinjaFamilyBoss/Player` 现在也认 `IsNativeNinjaBoss`（厨忍 / 刀忍）；
  抽牌印牌拦截、蕾克拉那几条、WePeace 2 层无实体、磨刀/岚刀预览全部跟着走「蕾忍系」。
* 实机（23:24 启动）：`刀忍：本地化文本已注入`、附属 4/4 自检仍通过、godot.log 零 ERROR。
* ★ v0.2.1537（用户 2026-12-21「刀忍的特殊效果怎么不触发了？」→「很明显不对，触发时机错了」）两处修正：
  1. **判定点从敌方回合结束挪到玩家回合结束**（`LexBladeTurnEndPatch` 的 `Hook.AfterSideTurnEnd` 判 `side == Player`）。
     文案写的就是「**在你的回合结束时**」，而且反编译 `IntangiblePower.AfterSideTurnEnd` 只在 `side == Enemy`
     那一侧回合结束才减层 ⇒ 挂在敌方回合结束时，玩家那 1 层无实体是盖在**自己回合**上的（那个回合没人打你）＝白给一层。
     现在：玩家的 1 层覆盖接下来的敌方回合、她的 2 层覆盖接下来的两个玩家回合。
  2. **攻击牌判据不再做回合号算术**：`NinjaStates.ConsumeAttack` 旧写法
     `count > 0 && (lastTurn == turn || lastTurn == turn - 1)` 里的「上一回合也算」会把**没打攻击牌的那一回合**
     也判成打过（实机铁证：第 3 回合打过攻击牌、第 4 回合只出了 3 张格挡牌 `效果追踪 BLK Silent +1` ×3，
     判定仍然「玩家打过攻击牌，不触发」）。现在改成集合：`Hook.AfterPlayerTurnStart` → `NinjaStates.ResetAttack(player)`
     清零、`NoteAttack` 置位。
  实机（v0.2.1537）：`刀忍：我们谁也别还手：触发（玩家 1 人各 1 层 / 蕾忍 2 层）` 出现在**玩家结束回合那一刻**，
  紧接着 `玩家侧快照（她第 1 回合出手前）… powers=[INTANGIBLE_POWER:1]`。
* ★ v0.2.1538（用户 2026-12-21「触发时间没问题，但冷却是不是长了一回合」→ 之后「我测完了，没问题」）：
  `Judge` 改成**先递减、再判**。原来是「冷却 > 0 就只递减、这一回合直接 return 不判」⇒
  触发(T1, cd=3) → T2 剩 2 → T3 剩 1 → **T4 剩 0 但仍不触发** → T5 才触发，图标已经 0 了还白等一回合
  （实际间隔 4 回合）。现在 cd 3→2（挡）→1（挡）→0（**同一回合直接触发**）⇒ 间隔正好 3 回合：T1 / T4 / T7。

#### B-2 嘉豪 —— ✅ 已完成（v0.2.1384）
* `Core/LexJiahaoNinjaDef.cs`（11 回合剧本循环 7~11、**T1 按用户口述重写**、遗物 偶盒+灯笼+棱彩宝石+骸人头盔+钗+准备背包（准备背包挪到钗后面）、
  能量 4、手牌 5、角色基础 68 ⇒ **涅奥口径 548**）、`Core/LexJiahaoMechanics.cs`（I SEE YOU 快照+扫描+复制给所有真人玩家抽牌堆顶 / 佛和神哐按剧本固定给食物 / 回合结算 / 恐惧遗物 钨合金棍 / `LexJiahaoLoc`）、`Powers/LexJiahaoSeeYouPower`、`LexJiahaoNinjaBoss` + `LexJiahaoNinjaEncounter`（TierAct 2）。
* 佛和神哐的截断前缀改成覆盖**所有蕾忍系**（厨忍播语音、嘉豪静默截断）。
* 实机（23:30 启动）：`嘉豪：本地化文本已注入`、附属 4/4 自检仍通过、godot.log 零 ERROR。
* 待确认：作者的 `BladeIntercept`（拦截卡牌自己生成的岚刀）在日志里从未触发（我们的印牌拦截已经盖住）⇒ 暂不移植，待实机确认。

#### B-3 手忍 —— ✅ 已完成（v0.2.1385）
* `Core/LexHandNinjaDef.cs`（11 回合剧本循环 7~11、遗物 偶盒+毒素之蛋+冻结之蛋+熔火之蛋+佩尔之肉+闪亮口红、
  能量 3、手牌 5、角色基础 68 ⇒ **涅奥口径 368**）、`Core/LexHandNinjaMechanics.cs`（得到所有手：
  手系忍术计数（`NinjaKeyword.Hand` 关键字，运行期取）、每 10 张偷 1 张（抽牌堆优先、空了看弃牌堆，下标确定）、
  50 伤害或 50 灾厎后还牌、能力条层数 + 被拿走清单、回合开始补升级、灾厎差额记账、
  `Creature.LoseHpInternal` 伤害记账）、`Powers/LexHandAllHandsPower`（带 `StolenCards`）、`LexHandNinjaBoss` + `LexHandNinjaEncounter`（TierAct 1）。
* 偷牌演出复用 `UI/BossStealVfx.PlayFor`（新加的直接入口）；`NinjaHandStolen` 的清单接口现在也认 `LEX_HAND_ALL_HANDS_POWER`。
* 实机（23:35 启动）：`手忍：本地化文本已注入（monsters/powers）`、附属 4/4 自检仍通过、godot.log 零 ERROR。
* 控制台打新手忍：`fight LEX_HAND_NINJA_ENCOUNTER`。

#### B-4 姆忍 —— ✅ 已完成（v0.2.1386 / v0.2.1387）
* `Core/LexMuNinjaDef.cs`（48 张牌库（内容 40 + 4 打击 4 防御散开）、优先级按作者六组筛到牌库里还在的 + 打击/防御、
  遗物 偶盒/音叉/棱彩宝石/宾邦/剔刀牙/多利之镜、进阶 8 奥利哈钢 9 水银沙漏、能量 3 手牌 5、
  角色基础 68 ⇒ **涅奥口径 368**；**没有逐回合剧本**（全靠优先级 + 通用 AI））
* `Core/LexMuNinjaMechanics.cs`：锁资源（辉星 999 写入 + `PlayerCombatState.Stars` getter 拦截、`LexKela.Set(999)`、
  三颗徽章）、多人连带（每倒一名蕾忍队友 +5 力量/+5 敏捷）、**哈姆杀所有**（`HamoodKillAll.OnTurnEndInHand` 前缀：
  她免疫、其余非宠物单位吃 999 / 多人 9999）、**999 致死意图**（`PublishVanillaIntents` 后缀补 `DeathBlowIntent`）、`LexMuLoc`
* `Powers/LexMuPowers.cs`：`LexMuHamoodBellyPower`（挨攻击牌伤害 ⇒ 调 `NinjaMuCompat.Wheel`）、`LexMuHamoodCursePower`、`LexMuHamoodStarsPower`（图标借好奇灯泡 / 原版辉星）
* `NinjaMuCompat.Wheel(boss)`（新抽的入口）：死亡轮盘主体，附属那只走前缀、我们的姆忍直接调它
* 实机（23:42 启动）：`姆忍：本地化文本已注入`、`姆忍：已接管「哈姆杀所有」的回合结束爆炸`、`死亡轮盘已接管`、
  附属 4/4 自检仍通过、godot.log 零 ERROR。
* 控制台打新姆忍：`fight LEX_MU_NINJA_ENCOUNTER`。
* ★ **至此 5 只蕾忍全部都是本模组自己的实现**（阶段 A + B 完成）；剩下阶段 C：类名改回作者那套 + 删附属加载器与 vendored dll + 我们自己的四个支配模型。
按「先小后大」一只一只来，每只都独立可验证：
1. **刀忍**（最完整：12 回合剧本 + 蕾克拉 + 冷却 + 磨刀/岚刀预览）；
2. **嘉豪**（T1 + 遗物顺序 + 败北/BGM 例外）；
3. **手忍**（偷牌机制 + `AllHandsPower` + 偷牌演出 `UI/BossStealVfx`）；
4. **姆忍**（最大：48 张卡组、死亡轮盘、哈姆的哈贝贝、诅咒、玻璃眼珠、`MuNinjaDread`）。
每只的骨架：`Monster`（`DefSource` + HP）→ `Encounter`（`TierAct` 钉幕）→ `BossDefinition`（卡组/遗物/剧本/优先序/
特殊效果）→ 专属 Power（`NoRetaliationPower` / `AllHandsPower` / `HamoodBellyPower` / `SeeYouPower`）→
机制 Patch（`BladeIntercept` / `HandNinjaMechanic` / `MuNinjaWheel` / `SeeYouMechanic` / 三个 Dominion）→ 本地化。
* 判据集中一处：`NinjaFamily.Is(creature)`（我们的类型，替代 `creature?.Monster is not BladeNinjaBoss`）。
* 我们的 `NinjaBossOverrides` 改造**逐条并进各自的 def 表**，改造完成后那个文件就退役。

### 阶段 C：收尾 —— ✅ 已完成（v0.2.1388）

**落地**：
* 类名与能力名全部改回作者那套 ⇒ 模型 id 回到 `MONSTER.BLADE_NINJA_BOSS` / `ENCOUNTER.BLADE_NINJA_ENCOUNTER` / `POWER.NO_RETALIATION_POWER` 等，**文案键也就回到作者那套**（`BLADE_NINJA_BOSS.special` / `NO_RETALIATION_POWER.description` …）；
  控制台指令回到 `fight BLADE_NINJA_ENCOUNTER` / `HAND_NINJA_ENCOUNTER` / `MU_NINJA_ENCOUNTER` / `JIAHAO_NINJA_ENCOUNTER` / `CHEF_NINJA_ENCOUNTER`。
* 新 `Core/NinjaDominions.cs`（`#if STS2_113`）：四个恐惧支配模型（`LexNinjaDominion` / `HandNinjaDominion` / `MuNinjaDominion` / `JiahaoNinjaDominion`）+ `NinjaMuDread`（姆忍支配给玩家塞哈姆杀所有）；四个遭遇的 `GetDominion()` 直接返回它们。
* 删掉：`Core/NinjaAddonLoader.cs`、`Core/NinjaBossOverrides.cs`、`Patches/NinjaBossPatches.cs`、`install-mod.bat` 里蕾忍附属那一段、`vendor/CharBossesNinja`、`vendor/CharBossesChef`；
  `Patches/NinjaAddonLoaderPatch.cs` 改写成 `NinjaNativeTryLoadPatch` / `NinjaNativeModelDbPatch` + `NinjaNativeInstall.InstallAll()`（只挂三个运行时补丁：厨忍的佛和神哐与肯德基、姆忍的哈姆杀所有、蕾克拉忍术扣费）+ `NinjaNativeSelfCheck.Log()`（5 只遭遇模型自检）。

原来的步骤（保留作记录）：
* 删 `NinjaAddonLoader.cs` / `ChefAddonLoader.cs` / `NinjaAddonLoaderPatch.cs` 的加载部分，install-mod.bat 两段 copy；
* 候选池门控换成 `LexNinja2Presence`（读已加载程序集，同 `WatcherModPresence`）；
* `docs/plans/ninja-bosses-overview.md` 更新为「我们自己的实现」。

### 阶段 F：砂忍 `NINJA_SAND`（**作者给了完整源码**）—— ✅ 已完成（v0.2.1406）

**来源**：作者「虚空大队友」发来的附属 `CharBossesSand` v0.1.13（`mods\砂忍CharBossesSand_v0.1.13\src\`，10 个 `.cs` 全给了）。
他是**写给本模组的插件**（依赖 `CharacterBosses 0.2.1392` + `LexNinja2`），靠 Harmony 给我们 `BossSelection.AvailableFor`
与 `BossKeys.EncounterOf/CharacterOf/ActOf/NumberOf/LabelOf/DesignNameOf/KeyOfEncounter` 挂 **Postfix** 把自己塞进第三幕候选池，
Key 叫 `LEXNINJA_SAND`、遭遇叫 `SAND_NINJA_ENCOUNTER`。

**为什么还是并进来**：它那套挂钩是打在**我们自己的私有方法**上的，而且还是「补一句」式 ——
① 配置界面（A2 勾选）读的是 `BossSelection.AvailableForUi` / `BossKeys.RosterFor`，它没挂 ⇒ 设置里看不到这只；
② 百科 / 意图表 / Excel 也读不到（`WikiDump` 只认本模组的 def）；
③ 它会随我们改内部签名而碎（这版就已经验证过：装上它 + 我们的 v0.2.1406 会让 `ModelDb.Init` 抛异常，见下）。

**落地（v0.2.1406）**：
* `Core/SandNinjaDef.cs`：剧本 T1~T8、**LoopFrom = 2 / LoopLength = 7**（第 2~8 回合七回合循环）、卡组 14 张
  （含三张腐朽 + 疑虑 + 羞耻 —— **都是真牌、打不出**）、遗物 6 件 + 涅奥的祝福、优先序照作者；
  T6 的「佛和神呐」照手忍那套用 `Free()`（`CostThisTurn = 0`）+ 升级，好荔枝走 `From = "print"`；
* `Powers/SandNinjaPowers.cs`：`SandSabiPower`（作者 `SandSabiPower` 的等价物）——
  **玩家攻击牌打穿 ⇒ 沙壁 −1；没打穿 ⇒ 玩家随机吃 12 种负面之一**。
  ⚠ 12 种负面按**短类名运行期解析**（0.111 没有 `YouAreMinePower`，写 `typeof` 会让 111 那份构建炸）；
* `Core/SandNinjaMechanics.cs`：回合开始（展示 buff 蕾克拉 + 太痛苦了、**香飘飘热饮每回合 +2 蕾克拉**、手牌诊断日志）、
  遗物顺序（Author 的 `Attach` 后缀那套）、`SandLoc`（Boss 名 / sabi / 遭遇文案）、
  两件只做展示的遗物守卫（**欧洛巴斯之触** 会去找初始遗物来升级、**皮草大衣** 会改真人玩家的地图 ⇒ 对砂忍压掉）；
* **沙壁的回合结算一个字都不写**：`LexNinja2` 的 `SandWall.AfterPlayerTurnStart` 只判 `player == Owner.Player`，
  影子玩家本身就是 `Player` ⇒ 它照跑（按层数给格挡、再衰减；有「寒砂碧泪凝」只掉 1 层，否则减半）。
  ⚠ 作者 v0.1.13 的注释里写着：**他早期自己也补过一份 ⇒ 每回合两次格挡、也衰减两次，已删** ——
  这也是「砂忍特别变态」那个 bug 的真身；本模组的**手忍 / 砂忍都没有**这条（我们从不自己补沙壁格挡）；
* 灯笼 / 锚 / 护喉甲 也不自己补：框架替影子玩家算（灯笼 = 第 1 回合预算 +1，锚 = 战斗开始 10 格挡）。
  **唯一要压的是香飘飘热饮**那条 `AfterSideTurnStart`：框架只在战斗开始替遗物补跑一次 ⇒ 压掉，改由我们每回合自己发（保证不双份）；
* 命名按 v0.2.1403/1405 的规矩：Key `NINJA_SAND`、怪物 `MONSTER.NINJA_SAND_BOSS`、
  遭遇 `NINJA_SAND_BOSS_ENCOUNTER` / `NINJA_SAND_BOSS_NORMAL_ENCOUNTER`（作者那套 `SAND_NINJA_*` 留作别名）；
* **血量走涅奥口径 548**（68 + 120 + 180×2）—— 作者写的 300 / 进阶 9 的 325 / 恐惧 350 不再生效；
* 意图预览：`水之砂暴` 的伤害 = **打出去那一刻的沙壁层数**（含它自己的忍术 +3/+4）——
  规划期由 `BossScriptPlanner.SandWallAtHerTurn` 估、出牌期由 `LiveDelegateSingleAttackIntent` 每帧重算；
  `罗汉手` 走已有的 `LiveBlockAttackIntent`（本来就是按卡面 entry 认的）。
* ⚠ **实机记得先把作者的附属删掉**（`mods\砂忍CharBossesSand_v0.1.13`）：
  它和自己的 `src\` 里各有一份 `CharBossesSand.json` ⇒ **会被加载两次**，并且和我们的原生实现撞在一起
  （v0.2.1406 实测：装着它启动会在 `ModelDb.Init` 抛 `TargetInvocationException`，删掉后 6/6 自检干净）。
* ★ **v0.2.1407：作者 v0.1.16 补了砂忍的「恐惧模式支配」**（`SandDominion.cs` + `SandWallMonster.cs`）——
  已并进来：
  - `Core/NinjaDominions.cs` 新增 `SandNinjaDominion`：**玩家每打出 1 张牌 ⇒ 所有敌人各 +1 层沙壁**
    （只认真人玩家的牌；只在恐惧模式 + 非本幕 Boss 房生效，走 `NinjaDominionUtil.ArmedFor`）；
    逐只 `PowerCmd.Apply<SandWall>` 并**等它落地**（泛型运行期闭合，不走「发出去不管」的 `NinjaShared.ApplyPower`）。
  - `NinjaSandBossEncounter.GetDominion()` 从「借刀忍那条」改成返回 `SandNinjaDominion`。
  - 配套 `Core/SandNinjaMechanics.Install()` 里的 **`SandWallMonsterPatch`**（前缀挂 `SandWall.AfterPlayerTurnStart`）：
    **只接管 `Owner.Player == null`**（普通怪物）—— 按层数给格挡（`Unpowered`）再衰减
    （有 `BuildSandWallPower` 掉 1 层，否则减半）；玩家 / 影子玩家交回原版。
    不补这条的话，支配塞给普通怪的沙壁只会堆层（`LexNinja2` 那条只判 `player == Owner.Player`）。
  - 文案：`DREAD.SAND_NINJA_DOMINION.description` / `DREAD.SAND_NINJA.description`（`SandLoc` 的 ascension 表）。
  - 作者的 `SandNinja.cs` 里那句 `ModelDb.Inject(typeof(SandDominion))` 我们**不需要** —— 我们的支配模型在本模组
    程序集里，`ModelDb` 扫描时自动登记（另外四条蕾忍支配一直如此）。

## 4. 风险与对策

* **没装蕾忍就崩**：所有蕾忍类型解析走一个入口，拿不到就当「没有这只 Boss」；
* **行为改坏**：每迁一只，都在控制台 `fight <遭遇>` 打一场，对照 `mod_log.txt` 里我们已有的诊断行
  （`内置…附属：…`、`蕾克拉：…`、`瓦皮摆位：…` 这一类）确认数字一致；
* **联机序列化**：模型现在登记在 `CharacterBosses` 名下（`AssociateAssemblyWithMod`）；迁进我们的程序集后
  天然就是本模组的模型，这条只会更稳；
* **血量口径**：4 只蕾忍已改成「涅奥口径」（188 / 368 / 368 / 548）；厨忍目前是作者写的 **500 / 550 / 600**。
  用户定：迁厨忍时要不要也换成 `68 + 120 + 360 = 548`（一刀切「所有蕾忍 Boss」）。

## 5. 估时（按轮次）

* 阶段 A（厨忍）：1~2 轮（写 + 实机验一轮）；
* 阶段 B：每只 1 轮，姆忍可能 2 轮 ⇒ 5~6 轮；
* 阶段 C：1 轮。
⇒ 合计约 **7~9 轮**，中途任何一轮结束都保持「可玩、可回滚」（旧的 vendored 二进制留着直到该只验完）。
