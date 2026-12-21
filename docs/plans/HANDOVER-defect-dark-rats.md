# 交接报告：重做黑球机（`DEFECT_DARK`）＋双尾鼠宠物系统

> 写于 2026-12-21。**这份文件是新会话的唯一入口**：读完它 + `docs/plans/boss-defect-blackorb-redo.md`（用户逐字需求在 §1）就能接手。
> 当前版本 **v0.2.1533**，最近提交 `ef5b22c`（全部本地，**未 push、未上传工坊**）。

## 一、用户需求（原文见 `boss-defect-blackorb-redo.md` §1，摘要）

重做第一幕故障机器人「黑球机」：新遗物（破损核心/涅奥的祝福/天选芝士/梨/船舵）、新卡组 16 张、10 回合剧本（7～10 循环）、
特殊效果换成「**群起攻之**」= 战斗开始时 3 只**双尾鼠**（原版 `TwoTailedRat`）为了她那块「天选芝士」**帮玩家作战**：
它们是**玩家的宠物**（为你而死/无瑕/护卫），替玩家承伤（优先级 瓦皮＞双尾鼠＞奥斯提）、被黑球机的暗黑充能球优先锁定、
群攻牌不额外生效、血量/意图随进阶与原版一致、会召唤同伴（同伴也是宠物）、
**在所有玩家回合结束后、所有敌方回合开始前行动**；
黑球机死亡时：若**某位玩家**身上也有天选芝士 ⇒ 它们**立刻转阵营**（同一场战斗）并移除三颗宠物 power、血量意图不变、开始攻击持芝士玩家（多人只打持芝士者，它们与所有 Boss 全死才结束）；没人带芝士 ⇒ **直接消失**。
另：故障机器人的「分离」击杀宠物也给它 +3 能量（意图/伤害预览要按这个算）；双持复制缓冲+ 且**拦掉原版印牌**；全息影像**只给格挡不捞牌**；崩坠收藏家藏品由遗传算法→**超临界态**；进阶 8/9 与恐惧提升**暂时不做**；特殊效果**文案只用用户给的那一小段**。

## 二、已完成并实机验证（有日志/截图证据）

| 项 | 证据（`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`） |
|---|---|
| 血量 212（75+芝士7+梨10+涅奥120） | `enemy: hp=212` |
| 特殊效果「群起攻之(1)」上身、文案（16 语言，短的） | 截图 / `status=群起攻之(1)` |
| 3 只双尾鼠作**玩家宠物** + 为你而死 + 无瑕 + 护卫 | `双尾鼠上场（P#c7868b 的宠物，血量 22/22，当前进阶 10）×3`；`「无瑕」：双尾鼠 获得…`；`「护卫」：我方 双尾鼠 获得…` |
| 按原版招表出手并打中黑球机 | `双尾鼠出手 SCRATCH_MOVE → 目标 故障机器人` / `SCREECH_MOVE`；黑球机身上出现 `脆弱(1)` |
| 暗黑充能球索敌顺序 | `球目标：… 优先打它的召唤物 双尾鼠（瓦皮 0 / 护卫 3 / 其它 0）` |
| 分离击杀 +3 能量的预览账 | `黑球机：分离击杀双尾鼠宠物：+3 能量 ⇒ 预算 3`（`BossScriptPlanner` + `IntentGraphCompat` 都记） |
| 黑球机死亡·无芝士 ⇒ 消失 | `她倒下了、没有玩家带天选芝士 ⇒ 3 只双尾鼠直接消失` → `state_type=rewards` |
| 黑球机死亡·有芝士 ⇒ 转阵营 | `死亡结算诊断：真人玩家 1 位…带天选芝士的 1 位；…= [P#c7868b:CHOSEN_CHEESE]` + `她倒下了、[P#c7868b] 身上有天选芝士 ⇒ 3 只双尾鼠立刻转阵营（血量/意图不变，宠物 power 已移除）` → `state=boss`（战斗继续）、敌方名册 `双尾鼠(22)` |
| 船舵 第 3 回合 +18 格挡、崩坠藏品改超临界态、双持不印牌、全息不捞牌 | 代码 + 0 error 三份构建 |
| 文案 16 语言 | zhs 139 字符（用户原话两段），14 语言砍到首尾两句 |

## 三、**当前卡住的两个问题（新会话从这里开始）**

### 问题 A（最新、用户刚报）：双尾鼠**站位还是叠在一起、而且朝左**

* 已试过的两版都无效：
  1. 在「召唤完成 / 每次出手后」写 `NCreature.Position` + `NCreature.Body.Scale.X`；
  2. 挂到每帧（`BossFrameTickPatch` 里紧跟 `BossWuppy.Tick` 那一行调 `BossRats.TickLayout()`），每帧按序号把双尾鼠排在主人右侧（96px 起、间隔 72px）并钉 `Body.Scale.X` 为正值。
* 用户截图（v0.2.1533）显示**仍然重叠、仍然朝左** ⇒ 说明要么 `TickLayout` 没真的跑（先加一行日志确认！），要么写的位置/朝向被别的机制（或写错了坐标系/节点）盖掉。
* **建议排查顺序**：
  1. 在 `TickLayout`/`LayoutAlliedRats` 里加节流日志（写之前/之后各一行 `node.Position`、`Body.Scale.X`、`node.GetParent()` 名字），确认有没有跑、写的值有没有被下一帧改回；
  2. 反编译本机玩家宠物的摆位与朝向机制：`OstyScaleToSize`、`GetOstyOffsetFromPlayer`、`NCreature`/`NCombatRoom` 里对 pets 的定位、`SurroundedPower.FaceDirection`（它会把**主人 + 每个宠物**的 `NCreature.Body` 都 `Scale *= (-1,1)`）；
  3. 参考我们已有的两份**能跑通的**宠物摆位/朝向实现：`src\Hooks\Core\BossShadowPets.cs`（Boss 侧随从：`ForceFaceLeft` 每帧钉符号、`MirrorPetOffset` 摆位）与 `BossOsty.cs`（镜像容器方案：`Visuals` 里插 `Scale=(-1,1)` 的容器，避免被补间改回）。**注意这两者是 Boss 侧**；双尾鼠在**玩家侧（本机真人的宠物）**，原版对本地玩家宠物每帧都做位置/缩放补间，这是"写了又被盖"的最可能来源。
  4. 若节点写不动，可考虑**不写 Position**：改成给每只双尾鼠的 `NCreature` 套一个偏移容器（照 `BossOsty` 的镜像容器思路），让原版补间只碰外层。

### 问题 B（用户最新反馈）：带天选芝士时，它们**没有转过来打玩家／像是"一只接一只消失"、战斗卡住**

* 日志证明**转阵营分支已经进对了**（见上表最后一行）。已修的两处根因：
  1. `FlipToEnemyAsync` 里 `PetOwner = null` 早于 `RemoveFromOwnerPets`（后者要靠 `PetOwner` 找主人 `_pets`）⇒ 已改成先摘列表再置空；
  2. 转阵营后要能被**原版敌方回合**驱动：`Creature.TakeTurn()` 有闸门 `if (!Monster.SpawnedThisTurn) await Monster.PerformMove();`，而宠物的 `SpawnedThisTurn` 恒为 true ⇒ 已反射清 `_spawnedThisTurn` 并先 `RollMove(对手)`（提交 `1554898`）。
* **新会话要做**：实机再验一次（带芝士杀她）——看双尾鼠是否留在场上、是否开始攻击玩家、是否"全部打死才结算"。若不理想，加日志看：
  * 敌方回合有没有走到它们（`Monster.PerformMove` 日志 / `MonsterModel` 的 `IsPerformingMove`）；
  * 它们是否被原版「宠物清理」摘掉（搜 `PetOwner`/`_pets`/`OnPetDied` 相关路径）；
  * 战斗结算条件 `CombatManager.IsCombatEnding`（`State.Enemies.Any(e => e.IsAlive && e.IsPrimaryEnemy)`）。

### 还没做的（非阻塞）

* 「呼唤同伴」→ 新双尾鼠变成玩家宠物（`Patches\BossRatPackPatches.cs` 的 `BossRatSummonPatch`，挂在 `CreatureCmd.Add(Creature)` 后缀）：**未实机验证**（要等双尾鼠掷出 `CALL_FOR_BACKUP_MOVE`）。
* 多人局细则（只打持芝士玩家、与所有 Boss 全死才结束）：未实测。
* 打包 / 上传工坊（item **3830639796**）/ 推 GitHub / 重跑 wiki：**都要先问用户**。

## 四、踩过的坑（别再踩）

* `MonsterModel.PerformMove()` 把目标**写死**成 `combatState.PlayerCreatures` ⇒ 玩家侧宠物照它跑会**打玩家**；要自己 `MoveState.PerformMove(敌方目标)`（`BossRats.PerformRatMoveAsync`）。
* `Creature.TakeTurn()` 对玩家侧宠物直接抛 `Only enemy monsters can take automated turns.`。
* 宠物的 `Monster.SpawnedThisTurn` 恒为 true（没人替它清）。
* `BossRatPackPower.AfterApplied` 那一刻 `CombatManager.IsInProgress == false` ⇒ `PlayerCmd.AddPet` 抛 `Attempted to add a creature outside of combat.`；召唤挪到 `BeforeSideTurnStart(Player 侧)` 第一次。
* 开发控制台 `kill <index>` 的下标是 **`Enemies`**（`kill 0` 才是黑球机）；`kill all` 会连玩家侧一起杀。
* 在死亡事件里**立刻** `RemoveCreature` 会打断原版 `kill all` 的遍历（3 只只死 1 只）⇒ 改成延迟 0.35s 收尸。
* `Creature.Side` 是只读属性（`<Side>k__BackingField` 反射改）；名册在 `CombatState` 的私有 `_allies` / `_enemies` 两个 List。
* `Player` 没有 `Name`（用 `player.Creature.Name`）；0.111 没有 `WuppysLoyaltyPower`（按类型名查）。
* 脚本里 `Buffer` 会和 `System.Buffer` 歧义 ⇒ 写全名 `MegaCrit.Sts2.Core.Models.Cards.Buffer`。
* 游戏内驱动脚本在 `.tmp\`：`capture.ps1`（激活窗口+截图）、`click.ps1 -X -Y`、`type-text.ps1 -Text " " -LeadingTick`（开控制台）、`sts2-console.ps1 -Command "…"`（剪贴板粘贴）、`send-keys.ps1 -Keys ESC`（关控制台/暂停）。**先 `capture.ps1` 再操作**，否则焦点不在游戏上。MCP: `http://localhost:15526/api/v1/singleplayer`（`play_card` / `end_turn` / `choose_event_option`）。
* 装机：`tools\close_sts2.ps1` → `cmd /c install-mod.bat`（会打印 `[verify] 3 份实现的版本串都是 vX OK`）。

## 五、涉及文件

新增：`src\Hooks\Core\BossRats.cs`（宠物系统核心）、`src\Hooks\Powers\BossRatPackPower.cs`、`src\Hooks\Patches\BossRatPackPatches.cs`（行动时机 / 承伤优先级 / 同伴转宠物）、`src\Hooks\Patches\DefectDarkNoPrintPatch.cs`（双持不印牌 + 全息不捞牌）、`docs\plans\boss-defect-blackorb-redo.md`。
改动：`DarkOrbBossScript.cs`（新卡组/剧本/遗物）、`BossDefs.cs`（Defect：`RelicHpByAct`、清进阶恐惧、特殊效果键 `DEFECT_BOSS.rats` + `BossRatPackPower`）、`BossDefinition.cs`（新字段 `RelicHpByAct`）、`BossScriptPlanner.cs` + `IntentGraphCompat.cs`（三笔加费账）、`OrbPrefersDieForYouPetPatch.cs`（索敌顺序插双尾鼠）、`DownfallCollectibleCompat.cs`（藏品→超临界态）、`BossHookBridge.SideTurn.cs`（船舵）、`CharBossMonster.Turn.cs`（船舵给格挡）、`BossFrameTickPatch.cs`（每帧 `BossRats.TickLayout()`）、`content\localization\*\powers.json` / `monsters.json`（16 语言短文案）、`BuildInfo.cs`、`src\CharacterBosses.json`。
脚本：`.tmp\loc-rats.json`、`.tmp\apply-rats-loc.ps1`、`.tmp\loc-rats-short.json`、`.tmp\apply-rats-short.ps1`、`.tmp\trim-rats-loc.ps1`（多语言文案）。

## 六、下一步（建议顺序）

1. 给 `BossRats.TickLayout` 加日志确认它跑没跑 / 写的值有没有被盖 → 解决**问题 A（重叠 + 朝左）**；
2. 实机复验**问题 B（转阵营后是否真的打玩家、是否全死才结算）**，必要时加日志；
3. 验「呼唤同伴 → 同伴也是宠物」；
4. 多人局细则；最后再问用户是否要打包/上传工坊/推 GitHub/重跑 wiki。
