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

## 三、v0.2.1535（2026-12-21 下午）已修并**实机验证**（新会话从这里接手）

> 这一段是**本轮的结论**。下面原来的「三、卡住的两个问题」保留着当历史记录。

### A ✅ 站位 + 朝向（问题 A 已解决）

**反编译定论**：
* `NCombatRoom._allyContainer` **不镜像**（`AdjustCreatureScaleForAspectRatio` 里 `Scale = Vector2.One * num2`），
  只是它自己在**屏幕中线**、子节点 X 为**负**（`PositionPlayersAndPets` 算 `0 - targetXPos`）⇒ 局部 X 越大＝越靠右，和屏幕一致；
* 但局部坐标要乘 `容器缩放 0.8 × SceneContainer 相机缩放` ⇒ **原来写死的 72px 间隔到屏幕上只剩 ~40px**，而双尾鼠立绘本身 160（屏幕）宽 ⇒ 看着就是叠在一起；
* **朝向 = `Visuals.Scale.X` 符号 × `Body.Scale.X` 符号的净值**。v0.2.1533 写的 `Body.Scale.X = +|X|` 是**幂等空操作**
  （`Body.Scale.X` 本来就是 `0.33` 正数）⇒ 一行日志都没打、朝向一点没变。双尾鼠是**敌方怪物立绘（原版画的是朝左）**，
  放到玩家侧必须自己翻成**负数**。

**改法（`Core/BossRats.cs`）**：
* `LayoutAlliedRats` 全部改用**屏幕坐标** `node.GlobalPosition` + **每只鼠自己的立绘屏幕宽度**
  （`Visuals.Bounds.Size.X × GetGlobalTransformWithCanvas().Scale.X`）排布；可用区间 = 主人立绘右缘 +18 → 屏幕中线 −60；
  挤不下就先压间隔到 4、再按比例压 `Visuals.Scale`（只缩立绘，不动血条/名字）；
* `EnforceRatFacing`：**玩家侧 = `-|X|`（朝右）**、**已转阵营（敌方侧）= `+|X|`（朝左，保持原版）**。

**实机证据**（`mod_log.txt`）：
```
排位：主人 node=Creature gpos=(480, 680) 宽=183 父=AllyContainer 父缩放=0.800 屏幕中线=960 可用宽=310 鼠数=2 间隔=4
排位#0 目标=(666.2, 690) 当前gpos=(666.2, 690) 立绘宽=153 Visuals.Scale=(0.9575, 1) Body=Visuals Body.Scale=(-0.33, 0.33) 净缩放X=0.800
朝向：玩家侧朝右 双尾鼠 Body.Scale.X 0.330 → -0.330
朝向：敌方侧朝左 双尾鼠 Body.Scale.X -0.330 → 0.330
```
截图 `\.tmp\shots\fight1-rats.png`：3 只并排、朝右、在主人右侧；`\.tmp\shots\r9-now.png`：转阵营后 3 只在敌方侧、朝左。

### B ✅ 转阵营 + 「一只接一只消失 / 战斗卡住」（问题 B 已解决）

**真根因（不是原来猜的那两条）**：黑球机一死，原版 `CombatManager.IsCombatEnding`
＝「`Enemies` 里还有没有活着的 primary 敌人」当场判 true（那会儿双尾鼠还是**玩家侧宠物**、不在 `Enemies` 里）
⇒ **战斗立刻结算、房间拆掉** ⇒ 3 只被一只接一只摘掉（用户看到的「一只接一只消失」），
后两只的转阵营是在已经拆掉的房间里做的。我们原来的转阵营第一个 `await` 就让出了控制权，抢不过它。

**改法**：
1. `OnBossDiedAsync` 拆成**同步 + 异步**两段：`DetachToEnemySync`（摘 `_pets` → 置空 `PetOwner` → `SetSide(Enemy)` →
   `MoveInRoster(toEnemies)` → `SetSpawnedThisTurn(true)` → 按持芝士玩家 `RollMove`），**一个 await 都不许有**；
   之后才 `FinishFlipAsync`（清 power / 挪节点 / 钉朝向）。
2. 兜底桥 `Patches.BossRatCombatEndBridgePatch`：`CombatManager.IsCombatEnding` 后缀
   —— `BossRats.ShouldKeepCombatAlive()`（场上还有活着的双尾鼠 + 有玩家带天选芝士；`IsAboutToLose` 时**绝不拦**）
   为真就把结果按回 false。
3. `StripPetPowersAsync` 补上 **`PetOrbGuardPower`**：本模组的「护卫」是这颗，不是原版 `GuardedPower`
   （实机 `死亡诊断` 里 `powers=[PET_ORB_GUARD_POWER]` 一直没被摘）。
4. 立绘挪位改成「**Reparent 到 `_enemyContainer`** + 原版 `PositionEnemies` 公式 `150 + i*(宽+70)`」。
   原来那句 `x = 1920 - x` 算出来的 2424 是**屏幕外**（原来两侧不是镜像关系，只是符号不同）。

**实机证据**：
```
她倒下了、[P#c7868b] 身上有天选芝士 ⇒ 3 只双尾鼠已**同步**翻到敌方名册（抢在原版「战斗结束」判定之前）
双尾鼠 已翻到敌方侧（Side=Enemy，意图=SCRATCH_MOVE）  ×3
转阵营后把 双尾鼠 的立绘挪进敌方容器（局部 pos=(250, 200) / (520, 200) / (790, 200)）
移除 双尾鼠 身上的 DieForYouPower / PetDebuffImmunityPower / PetOrbGuardPower
state=boss（战斗继续）→ 打死后 round=2/3/4 一路正常推进
```
⚠ 注意：`数据记录（一场一行）… win` / `战斗结束（BeforeRemovedFromRoom）` 这两行**仍在打**，
因为它们是挂在「Boss **生物**被移出房间」上的，不等于战斗真的结束 —— 战斗这次真的继续了（MCP 全程 `state=boss`）。

### C ✅ 每回合只出手一次（用户 2026-12-21 追加报的「意图执行 2 次」）

根因：转阵营后它们在 `Enemies` 里 ⇒ 原版敌方回合 `await enemy.TakeTurn()` 也驱动一遍，
而我们自己在 `AfterAllPlayersReadyToEndTurn` 之后已经驱动过一遍（为了精确选靶）。
**改法**：`Patches.BossRatNoVanillaTurnPatch` —— `Creature.TakeTurn()` 前缀，`BossRats.IsManagedRat` 为真就跳过。
* ⚠⚠ **async 方法的前缀 return false 必须自己给 `__result = Task.CompletedTask`**。
  第一版没给 ⇒ `await enemy.TakeTurn()` 抛 NRE ⇒
  `godot.log`：`Combat #1 turn loop died while its combat is in progress; the combat is stuck until the room is restarted`
  ⇒ 敌方回合整条挂掉、战斗卡住（那一版实机就是这样卡住的）。

### D ✅ 「呼唤同伴」原本永远掷不到（用户 2026-12-21 追加报的「不尝试召唤」）

根因（反编译 `TwoTailedRat.CanSummon`）：三条闸里第 3 条是
`string.IsNullOrEmpty(CombatState.Encounter?.GetNextSlot(CombatState))` —— **要求遭遇有空槽位**；
而 `CharBossEncounterBase` **没有覆盖 `Slots`（空表）** ⇒ `GetNextSlot` 恒空 ⇒ 召唤分支权重恒为 **0**
（宠物侧 / 敌方侧都一样，从 v0.2.1532 起就没召过）。第 4 条还会遍历同侧队友取 `item.Monster.NextMove`
—— 玩家侧那一半是真人玩家（`Monster == null`）⇒ 原版那句会直接 NRE。

**改法**：
* `Patches.BossRatCanSummonPatch`：`TwoTailedRat.CanSummon()` 前缀 → 换成 `BossRats.CanSummonRat`
  （回合数 ≥ 2、`CallForBackupCount < 3`、同侧没有别的鼠已经把召唤摆在意图上；**不要求槽位**）。
  闸门是 `BossRats.IsManagedRat`（只认我们自己召出来的），原版战斗里的双尾鼠照旧。
* `BossRats.SummonBackupAsync`：真召唤也自己来 —— 玩家侧同伴用 `AddRatAsync(主人)`（= 玩家宠物，为你而死/无瑕/护卫全给），
  已转阵营的用 `CreatureCmd.Add<TwoTailedRat>(combat, null)`（`SlotName = null`，不需要 `EncounterSlots` 节点）
  再 `MoveNodeToEnemySide` 摆到敌方侧；最后照原版口径把全体 `CallForBackupCount` 同步成 `max+1`。
* `PerformRatMoveAsync` 里遇到 `CALL_FOR_BACKUP_MOVE` 直接走上面那条（不再调原版 `CallForBackup`，
  它那句 `Enemies.Select(…).OfType<TwoTailedRat>().Max(...)` 在玩家侧一侧是空集合会抛）。

**⚠ 这一条（D）本轮只做到「代码 + 编译 0 error + 装机」，`CALL_FOR_BACKUP_MOVE` 还没在实机掷到过**
（`CanSummon` 日志在第 1 回合是 `False`（回合数不够），第 3 回合起 `Log` 上限用完了没打出来）。

### E ⚠ 挂着的一个怪现象：转阵营的鼠「打中了但玩家 0 掉血」（**未定位，可疑是第三方交互**）

实测（`mod_log.txt` 16:00:26）：
```
AttackCommand.Execute 进入 attacker=双尾鼠 每段=9 段数=1 属性=Move   → 结束 ⇒ 正常完成
写玩家 CurrentHp = 45（原 54）实例#59184986 Player.Creature#59184986     ← 写进去了（同一个实例）
玩家 LoseHpInternal amount=9 dryRun=False 实际掉血=9 致死=False ⇒ 调用后 CurrentHp=45
出手后：P#c7868b HP 54 → 54 …实例#59184986 …roster里 Players[0]=[P#c7868b#59184986=54]
```
即：**同一个实例**先被写成 45，几十毫秒后又读到 54，而且**没有走 `set_CurrentHp`**（我们挂了前缀探针，没打第二行）。
`Hook.ModifyDamage(9) = 9`、改这笔的监听者 = `[]`（不是我们或别人的 Mod 改的数值）。
但**下一回合那一下 7 点（DISEASE_BITE）正常落地了**（`⇒ 调用后 CurrentHp=47`）⇒ **间歇性**。
* 用户自己的实机是掉血的（他们说「意图执行 2 次」，能看到掉血）⇒ 大概率是**这一局测试环境**（蕾忍角色 + 15 个 mod）的交互，
  或那一下恰好撞上回合切换。**待用户在正常局里复验**：转阵营的鼠打人到底掉不掉血。
* 若复验仍为 0：下一步在 `Creature.get_CurrentHp` 也挂一层探针（看是不是有人后置改读取值），
  并对比「普通原版敌人打玩家」是否也不掉血（若是 ⇒ 与本模组无关）。

### F 还没做（非阻塞）

* 「呼唤同伴」实机复验（见 D 末尾）。
* 多人局细则（只打持芝士玩家、与所有 Boss 全死才结束）：代码已写（`BossRats.TargetsFor` 只挑 `HasCheese` 的真人），**未实测**。
* 打包 / 上传工坊（item **3830639796**）/ 推 GitHub / 重跑 wiki：**都要先问用户**。
* 本轮的临时诊断探针（`BossRatAttackTracePatch` / `BossRatPlayerHpLossTracePatch` / `BossRatPlayerHpWriteTracePatch` /
  `BossRats.RosterDiag` / `Diag` 日志）**都在**，各自有上限（12~40 行），等 E 定位完再删。

---

## 三（历史）、v0.2.1533 时卡住的两个问题（已解决，留档）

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

## 七、2026-12-25（v0.2.1623）用户 7 人联机实测后的三修（**已装机，联机未复测**）

> 证据全在 `%APPDATA%\SlayTheSpire2\logs\mod_log.txt`（22:10–22:16 那一场 7 人局，阵容
> `NINJA_BLADE, SILENT_SLY, IRONCLAD_ANGER, REGENT_DEBRIS, NECROBINDER_FLESH, DEFECT_DARK, WATCHER_FLURRY`）。

| 用户报的现象 | 日志实证 | 根因 → 改法 |
|---|---|---|
| ① 我方双尾鼠「像是群攻、而且没伤害」；希望**意图只作用于黑球机** | `双尾鼠出手 SCREECH_MOVE → 目标 静默猎手,故障机器人,疾风观,…,蕾忍`（7 只 Boss 全列） | `TargetsFor` 我方时用 `GetOpponentsOf(rat)` = 全场 Boss。`SCREECH_MOVE` = `PowerCmd.Apply<FrailPower>(targets)` ⇒ 一次衰弱 7 只。**改**：我方时只返回「挂 `BossRatPackPower` 的那只 Boss」（`RatPackBoss`）—— 尖叫走 `opponents`，抓/咬走 `BossRatAttackTargetsPatch`（同一份 `TargetsFor`），两边一起收窄
| ② 黑球机死后我方的老鼠**没有消失** | `她倒下了、没有玩家带天选芝士 ⇒ 2 只双尾鼠直接消失（同步完成）`，但随后 `死亡结算异常: `（空消息） | `RemoveRatSync` 只 `CombatState.RemoveCreature`，**立绘节点没摘**；而它们是「活着被移除」⇒ `IsAlive` 仍 true，那两道「死了才收尸」的地扫扫不到。**改**：抽出 `RemoveRatNode`（隐藏意图 → `RemoveCreatureNode` → `QueueFree`），`RemoveRatSync` 里同步调用 |
| ③ 黑球机**不击杀老鼠也能打双持和缓冲** | `黑球机：分离**打不死**双尾鼠（分离 26 伤 < 血量+格挡 53）⇒ 不记那 +3` ，可同一份计划仍是 `打 [SUNDER,DUAL_WIELD,BUFFER] 余费=0`；意图状态机 `SUNDER(费3→余3)` | `Sunder.CanonicalVars` 有 `EnergyVar(3)`，但反编译 `Sunder.OnPlay` **只有 `WasTargetKilled` 才 `PlayerCmd.GainEnergy`**；而规划期 `energy += ReadVar(card,"Energy")`、出牌后 `pcs.Energy += addE` 两条通用回能都无条件 ⇒ 每手白送 3 点。**改**：`SUNDER` 进 `BossScriptPlanner.DeferredEnergyCard`（那 +3 只由 SUNDER 分支按 `WouldSunderKillPetRat` 记一次，实战交原版 `GainEnergy`），`IntentGraphCompat` 的 SUNDER 分支也换成 `WouldSunderKillPetRat` |
| ④ 敌方蕾忍「**握握手**」不给所有玩家上虚弱 | `PLAY LEX_NINJA2_CARD_SHAKE_SHAKE_HANDS … -> P#a3b974`（单体）；快照里只有他 `WEAK_POWER:1` | 该牌走 `BaseLib.CommonActions.Apply<WeakPower>(ctx, card, play, silent)`，反编译头一句 `if (cardPlay.Target != null) ⇒ 只给那一个人`；我们给群攻牌也传了单体目标。**改**：`PlayOne` 里 `TargetType.AllEnemies` 时 `CardCmd.AutoPlay` 传 `target: null`（真人玩家打这类牌时本来就是 null；原版只在 `AnyEnemy`/`AnyAlly` 才自己滚随机目标 ⇒ 不多消耗随机数）。`AllAllies`（恶魔护盾）不动 |

⚠ 教训：**「单人看不出来、多人就变样」的三条通用坑** ——
① 任何 `GetOpponentsOf(宠物)` / `HittableEnemies` 在 7 只 Boss 的场上都会变成「全体」；
② 只摘名册不摘节点 = 画面残留（活着被移除的宠物尤其）；
③ 带条件的 `DynamicVars`（Fatal / 击杀类）不能进「通用回能」。
