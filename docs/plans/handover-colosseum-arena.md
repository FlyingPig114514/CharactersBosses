# 交接：让「斗兽场 / Colosseum」里我们的 Boss 正常对打（A + B）

> 写于 2026-12-07 深夜。写给**下一个会话**。当前版本 **v0.2.1115**（已构建、已部署到游戏目录，未上传工坊）。
> 读完这一页再动手；里面每条结论都有日志/反编译依据，**不要凭直觉改**。

---

## 0. 用户要什么（原话）

> 「AB 都做，但 B 不简化意图，不用原版模式，仍使用卡牌意图，与平时玩家在战斗中遇到的应该完全相同，
> 不应该有删减。**不要影响正常模式**。」

拆开就是：

- **A**：斗兽场里的观感问题（特殊效果框跑右上角且不是原版框、打出的牌没有飞行动画、遗物栏被硬塞东西）。
- **B**：让我们的 Boss 在斗兽场（怪物 vs 怪物、场上 **0 个真人玩家**）里**照样按卡组+剧本打牌**，
  意图/伤害/演出与正常 Boss 战**完全一致**，不允许降级成「原版招式」或「简化意图」。
- **硬约束**：**正常对局（有真人玩家）行为零变化**。所有竞技场分支必须挂在「本场真人玩家数 == 0」的条件下。

---

## 1. 现状速查

| 项 | 值 |
|---|---|
| 版本 | `v0.2.1115`（`src/CharacterBosses.json` + `BuildInfo.Tag` 两处） |
| 部署 | 已装（`Impl111` / `Impl113` 都是 v0.2.1115），**未上传工坊/GitHub**（tag 停在 v0.2.1106） |
| 游戏版本 | **0.114.0**（`release_info.json`：commit `a7b9a9c0`） |
| 斗兽场 | 工坊 **3776808522**「【鲲冥fish】斗兽场 / Colosseum」，`mvm.dll`（程序集名 **`mvm`**，命名空间 `Test.Scripts.*`），v1.0.1，`min_game_version 0.111.1` |
| 关键日志 | `%APPDATA%\SlayTheSpire2\logs\mod_log.txt`（我们的）、`godot.log`（游戏的，mvm 自己的日志也在里面，前缀 `[MVM…]`） |

近 8 个提交（都在 `git log` 里）：

```
7c1cf84 v0.2.1115 藏掉斗兽场硬塞的状态遗物（只隐藏界面）+ 竞技场阵营诊断
e125d48 v0.2.1114 斗兽场 A+B 第一步（竞技场目标解析 / 特殊效果框 / 飞出牌动画）
2f1471c v0.2.1113 注册 mvsfight/mvsfightencounter/mvsfirst/mvsforcevote 并转发给斗兽场
704c82d v0.2.1112 改名表加 MerchantInventory.PopulateRelicEntries → Setup
b78d3ab v0.2.1111 AccessTools 先手改名（OnTryPurchase → OnTryPurchaseInternal）
47421fb v0.2.1110 给斗兽场的 SealOfGoldLotteryPatch 挂 TargetMethod 前缀（后手，没赶上）
9e68237 v0.2.1109 回滚斗蛐蛐兼容（CricketCompat 恢复原文），斗兽场独立成 ColosseumCompat
d5d0d57 v0.2.1108 把 mvm 塞进 CricketCompat（**已回滚，别重犯**）+ 工坊标签
```

---

## 2. 已验证的事实（都可复现，别重新论证）

### 2.1 斗兽场在 0.114 上的三处不兼容，前两处我们已修好

它初始化失败（游戏弹「模组mvm的程序集DLL初始化失败！」），日志：

```
⚠ 启动期异常#8: HarmonyException: Patching exception in method
  Test.Scripts.Patches.SealOfGoldLotteryPatch::TargetMethod()
  ← TargetMethod() returned an unexpected result: null
```

- 根因①：它 `AccessTools.DeclaredMethod(typeof(MerchantRelicEntry), "OnTryPurchase", …)`，
  而 0.114 改名成 `OnTryPurchaseInternal(MerchantInventory, bool) → Task<(bool,int)>`。
- 根因②（修完①之后冒出来的）、`RelicBlacklistPatch` 找
  `AccessTools.Method(typeof(MerchantInventory), "PopulateRelicEntries")`，0.114 里没有
  （填条目入口是 `Setup()` / `GetDefaultRelicEntries(Player)`）。
- 修法：`src/Hooks/Patches/ColosseumAccessToolsCompat.cs` —— 给
  `AccessTools.DeclaredMethod` / `AccessTools.Method` 的 4 参数重载加 Prefix，
  按**改名表**把旧名换成新名（只在「旧名缺失 && 新名存在」时生效；Prefix 内**不调 AccessTools**，防递归）。
- 修完之后的证据（godot.log，mvm 自己打的）：

```
[INFO] [MVM] Public compatibility build: v0.111.1 / 26655341
[INFO] [MVM EventWhitelist] Harmony installation verified: True
[INFO] [MVM RelicWhitelist] Harmony installation verified: True
[INFO] [MVM RunMode] Restored battleMode=classic, targetMode=single, markers=MVM_CLASSIC_MODE_MARKER,MVM_TARGET_SINGLE_MARKER
```

⇒ **它已经能初始化了**，红字不再出现。**这条已经修好，别回退。**

### 2.2 `mvsfight` 命令「不存在」的原因（已修）

0.114 的 `DevConsole` 改成**按名字查字典**派发：

```csharp
foreach (Type item in AbstractConsoleCmdSubtypes.All
             .Concat(ReflectionHelper.GetSubtypesInMods<AbstractConsoleCmd>()))
    RegisterCommand((AbstractConsoleCmd)Activator.CreateInstance(item));   // _commands[CmdName]
...
if (_commands.TryGetValue(cmdName, out var cmd)) … else → "The command 'X' does not exist."
```

而斗兽场是用 Harmony 前缀拦 `RoomConsoleCmd.Process` 提供 `mvsfight` 的 ⇒ 命令名从来没被注册。
修法：`src/Hooks/Patches/ColosseumConsoleCommands.cs` —— 在**我们程序集**里注册 4 个
`AbstractConsoleCmd` 子类，`Process` 把参数原样转发给它的 `MvSFightConsoleCmd.Prefix`
（反射，命令名拼回参数第 0 位）。**用户已经能用 `mvsfight` 开打了**，这条也别回退。

### 2.3 竞技场那局的现场（B 的核心证据）

```
[16:41:47] 场上 Boss：[FOOL_BOSS … planReady=True plan=1 turn=1] [WATCHER_DIVINITY … planReady=True plan=3 turn=1]
[16:41:50] PLAY WATCHER_RUSHDOWN (cost 1) self=WatcherRushdownBoss(side=Enemy) -> 红蓝观/Watcher/NetId=P#0309e3（hp=583 side=Enemy）
[16:41:51] PowerApply 诊断：RUSHDOWN_POWER 2 → 红蓝观
[16:41:52] PLAY WATCHER_CRESCENDO …  → 红蓝观(side=Enemy)
[16:41:54] PLAY MYTHIC_FORM (cost 3) self=FoolTarotBoss(side=Enemy) -> 愚者(side=Enemy)
[16:42:07] ⚠ 战斗 12 秒没有任何推进（不是卡在玩家操作上）：side=Enemy 玩家已点结束回合=True
           她这一手停在「回合收尾完成(第1回合)」
           场上 Boss：[WATCHER_DIVINITY … planReady=False plan=0 turn=1] [FOOL_BOSS … plan=0 turn=1]
…（每 6 秒重复，直到 90 秒以上）
```

要点：

1. **第 1 回合完全正常**：剧本手牌能规划（`剧本手牌(3): [WATCHER_RUSHDOWN, …]`）、能打出、
   power 正常施加 ⇒ **影子玩家 / 卡组 / 剧本 / AutoPlay 在竞技场里都是好的**，不要怀疑这条链。
2. **两只 Boss 都在 `Side=Enemy`**，场上**没有真人玩家**。
3. 攻击目标全落在**自己**身上（`-> 红蓝观(side=Enemy)`，那是她自己）。
4. 第 2 回合起 `plan=0`、`planReady=False`，`turn` 一直是 1 ⇒ **回合再也不推进**。
5. 停摆点标记是「回合收尾完成(第1回合)」（我们自己的 `MarkStage`）。

### 2.4 斗兽场的回合模型（反编译事实）

- `Test.Scripts.Patches.MonsterVsMonsterOrchestratorPatch`：它**自己编排**两个阵营怪物的回合
  （内部有 `TakeMonsterTurnWithPersonalBlock(Creature)`，逐只怪推进）。
- `Test.Scripts.Patches.CombatManager_IsEnding_MonsterVsMonsterPatch`：
  补 `CombatManager.IsCombatEnding`，内部有
  `_lastPingSideWasClones`、`_pingCount`、`_stuckFrameCounts`、`MaxStuckFrames = 120`
  ⇒ **它是靠「阵营 ping」交替推进的**，并且自己也有卡住检测。
- `GetTeammatesOf_FactionFixPatch` / `MonsterMovePlayerScalingPatch` / `MonsterTargetRedirect` /
  `NCombatRoom_AddCreature_*SlotFix`：它在「阵营/站位/目标」上做了大量改写
  ⇒ **它期望一方是「克隆方」、另一方是「非克隆方」**。
- 控制台命令（v1.0.1，用户现在可用）：

```
mvsfight <克隆方怪物...> vs <非克隆方怪物...>      // 例：mvsfight QUEEN vs FAT_GREMLIN GREMLIN_MERC
mvsfightencounter <克隆方怪物...> vs <原版遭遇ID>
mvsfirst <originals|clones>      // 固定哪一方先手
mvsforcevote <clones|originals>  // 下注时强行投票
```

### 2.5 ❌ 这里原来的猜测（「两只怪同侧 ⇒ 没人接手」）**已被推翻** —— 见 §2.6

> ~~**两只 Boss 都被放在同一侧（都是 `Enemy`）⇒ 敌方回合收尾后没有另一侧接手 ⇒ 停摆。**~~
>
> 证据支持：2.3 的第 2 点 + 2.4 的「阵营 ping 交替」。
> **已在 v0.2.1115 埋了证据采集**：首次进入竞技场会打一行
>
> ```
> [CharBoss] 竞技场阵营： 红蓝观(side=Enemy,monster,hp=583/583,★我) | 愚者(side=Enemy,monster,hp=557/557) | …
> ```
>
> ~~**下一步第一件事：让用户再打一局，取这一行。**~~

### 2.6 ✅ v0.2.1116 找到的真因：斗兽场自己的「回合场景效果」在 0.114 必抛异常，把 `EndEnemyTurn` 整条链炸掉

两个关键事实（都有日志 + 反编译依据）：

1. **「同侧」不是 bug，是它的设计。** 反编译 `mvm` v1.0.1：
   `MonsterVsMonsterOrchestratorPatch.ReorderEnemiesForTurn` 直接读 `CombatState._enemies` 这个
   **同一个列表**，再用 `MirrorStartCombatInternalPatch.ClonedCreatureIds` 拆成「克隆方 / 原版方」交错排队。
   ⇒ 竞技场里**没有「对面阵营」**，两方都在 `CombatSide.Enemy`。`IsCombatEnding` 的 ping 也是按这两个集合判的。
2. **停摆点在原版的 `EndEnemyTurn` 里。** v0.2.1115 那局（16:56:04）日志：
   ```
   敌方回合结束派发（BeforeSideTurnEnd）：距我们上次回合收尾 +125ms
   ⚠ 未观察异常全栈：System.MissingMethodException : Method not found:
       Task<IEnumerable<DamageResult>> CreatureCmd.Damage(…, IEnumerable<Creature>, decimal, ValueProp, Creature, CardModel, CardPlay)
     ↳ SceneEffectManager.ApplyForRound ← SceneEffectRoundPatch.ApplyAfterTurn
     ↳ ToxicPatch.ChainToxicProcessing ← WoundPatch.ChainWoundProcessing
     ↳ CombatManager.EndEnemyTurn ← ExecuteEnemyTurn ← StartTurn ← RunTurnLoopAfter
   ```
   `CreatureCmd.Damage` 的**7 参数多目标重载在 0.114 已被移除**（只剩 8 参数版，末尾多
   `ModifyDamageHookType`；用 `ilspy-cli members .refs\sts2_113.dll CreatureCmd` 核对过）。
   这是**签名变更、不是改名** ⇒ `AccessTools` 改名表救不了：异常发生在 `ApplyForRound` 的
   `MoveNext` 被 **JIT 编译**那一刻。

**v0.2.1116 的修法**：`Patches/ColosseumSceneEffectSkipPatch.cs` —— 给它的
`SceneEffectRoundPatch.Postfix` 挂返回 `false` 的 Prefix（它的方法体第一句就是 `if (AutoMode)`
⇒ 只影响怪物互殴）。`EndEnemyTurn` 于是能跑完 ⇒ 回合继续推进。
**别改成挂 `ApplyForRound`**（那方法 JIT 不了，detour 建不起来 ⇒ `PatchAll` 炸 ⇒ 全模组补丁失效）。

**另外还修了闸门**：`ArenaCompat.NoRealPlayers` 原来用 `RealPlayerCount(combat) == 0`，
而它是 `return n > 0 ? n : 1` ⇒ **永不返回 0** ⇒ v0.2.1114 的三处竞技场分支一次都没生效过。
而且「真人玩家数 == 0」这个前提本身也不成立：竞技场里真人玩家的**生物一直都在**
（`玩家侧快照 … P#101309(真人玩家) hp=56/70`），只是斗兽场替他自动结束回合。
现在判据 = 「已装斗兽场 + 它的 `FirstTurnArrowButtonsPatch.AutoMode == true` + 场上 ≥2 只怪」。

**待实机确认**：第 2 回合起能否继续推进、意图/伤害/演出是否与正常 Boss 战一致。

### 2.7 ⚠ 踩过的坑（v0.2.1116 → v0.2.1117）：护栏得挂在**原版方法**上，不能指望启动期探测到斗兽场

v0.2.1116 的护栏写法（`[HarmonyPatch]` + `[HarmonyPrepare]` 里查 `mvm` 的类型）**没挂上**，实机日志：

```
[17:28:09] [CharBoss] 斗兽场护栏：没装斗兽场 ⇒ 不挂（正常对局完全不受影响）
```

两个原因（都要记住）：

1. **本模组的 `PatchAll` 跑在斗兽场程序集被加载之前** ⇒ 那一刻 `AppDomain` 里没有 `mvm`。
   （`mvsfight` 转发、`AccessTools` 改名表之所以能用，是因为它们在**更晚**的时机才被调用。）
2. `ColosseumCompat.Installed` 当时把第一次扫出来的 `false` **永久缓存**了
   （`if (_installed is bool known) return known`）⇒ 所有斗兽场兼容被一次 false 永久关死。

v0.2.1117 的做法：**兜底层挂在原版 `CombatManager.EndEnemyTurn` 上**（斗兽场没碰这个方法，永远挂得上），
撞到那条异常再**运行期**去装源头层。


---

## 3. 已经改过的东西（别重复改，也别回退）

| 文件 | 作用 | 生效条件 |
|---|---|---|
| `Core/ColosseumCompat.cs` | 只检测「装了斗兽场」（程序集 `mvm` + 类型探测），**不挂任何行为** | 恒 |
| `Patches/ColosseumAccessToolsCompat.cs` | AccessTools 改名表（`OnTryPurchase`→`OnTryPurchaseInternal`、`PopulateRelicEntries`→`Setup`） | 旧名缺失+新名存在 |
| `Patches/ColosseumConsoleCommands.cs` | 注册 4 条命令并转发给斗兽场 | 装了 `mvm` |
| `Patches/ColosseumLegacyLookupCompat.cs` | v0.2.1110 的后手方案（给它 `TargetMethod()` 挂前缀），**保留作兜底** | 装了 `mvm` |
| `Patches/ColosseumHideForcedRelicsPatch.cs` | 把 `Test.Scripts.*` 遗物的 `NRelic` 节点设成不可见 | 恒（只匹配该命名空间） |
| `Core/ArenaCompat.cs` | `NoRealPlayers`（本场真人玩家数==0，按战斗状态缓存）、`OpponentOf`（按 `CombatId` 挑同场另一只非随从怪）、`LogArenaFactions`（诊断） | 恒（值恒为 false 时不生效） |
| `Core/BossPlanner.ChooseTarget` | 三条原路都拿不到「对面阵营」时，**仅当 `NoRealPlayers`** 才退回 `OpponentOf` | 仅竞技场 |
| `UI/BossSpecialUi` | `NoRealPlayers` 时**不走自绘面板**（那面板按「有真人玩家」定位 ⇒ 以前跑到右上角） | 仅竞技场 |
| `UI/BossHandPlayFx` | `NoRealPlayers` 时也启用飞出牌动画 | 仅竞技场 |

⚠ **`Core/CricketCompat.cs` 必须保持 v0.2.1107 的原文（只认 `CricketFightMod`）**。
用户 2026-12-07 明确纠正过：「之前兼容的斗蛐蛐模组和这个斗兽场不是同一个，你**别搞混了**，
**别动**和之前那个斗蛐蛐模组的兼容」。斗蛐蛐 = 程序集 `CricketFightMod`；斗兽场 = 程序集 `mvm`。

---

## 4. 仍未解决的问题（按优先级）

1. **B 的核心：回合不推进**（见 §2.3 / §2.5）。竞技场第 1 回合打完就停。
2. **两件状态遗物可能还没藏住**：用户最新截图里仍能看到金色遗物。
   现行补丁是 `NRelicInventory.Add(RelicModel,bool,int)` 的 **Postfix**，只在「加进来那一刻」生效；
   如果那一局是**读档/恢复**（遗物早就加好了），Postfix 不会触发。
   建议改成**每帧扫一遍**（我们已有 `BossFrameTick`），把任意 `NRelicInventory` / 遗物栏里
   `Model` 类型命名空间以 `Test.Scripts` 开头的 `NRelic` 都设为不可见。
3. **`powers.MYTHIC_FORM_POWER.title / .description` 显示成原始键**（用户截图）。
   `MythicFormPower` 在 0.114 是原版存在的；我们只往 `powers` 表**追加**自己的键，不删原版键。
   待查：是不是竞技场克隆/模式导致表没解析到，还是别的原因。**别急着加本地化键糊过去。**
4. A 里另外两项（特殊效果框、飞牌动画）**改是改了，但那一局卡在第 1 回合**，
   所以用户「看不出区别」。**等回合能推进之后再验收这两项**，不要重复改。

---

## 5. 复现与取证（必须做的）

1. 游戏里进斗兽场，用控制台 `mvsfight <我们的怪物A> vs <我们的怪物B>`（要在 Run 里）。
   我们的 Boss 模型 id：`IRONCLAD_BOSS` / `SILENT_BOSS` / `DEFECT_BOSS` / `NECROBINDER_BOSS` /
   `REGENT_BOSS` / `FOOL_BOSS` / `WATCHER_*_BOSS`，以及每档位的 `SILENT_SHIV_BOSS` 这类。
   找不到就退一步用基类 id。
2. 打一两回合后卡住，取这些行（**都在 `%APPDATA%\SlayTheSpire2\logs\mod_log.txt`**）：
   - `[CharBoss] 竞技场阵营：` ← **最重要**（首帧一次）
   - `[CharBoss] 选靶(竞技场):` ← 目标是否已经是对方的怪
   - `⚠ 战斗 N 秒没有任何推进` ← 里面的 `side= / planReady= / plan= / turn=`
   - `PLAY <卡名> … self=…(side=…) -> …(side=…)`
   - `剧本手牌(…)` / `剧本第 N 回合: 打 […]`
3. 想看斗兽场自己怎么想：`godot.log` 里 `[MVM…]` 开头的行。

---

## 6. 下一步建议（按顺序）

1. **拿到 §2.5 那行阵营日志**，确认「同侧」假设。
2. 若同侧成立：在竞技场里**让 Boss 的阵营跟着斗兽场走**。检查点：
   - 我们自己的 `Patches/CombatSidePatches.cs`（`HittableEnemiesSidePatch` / `ShadowPet*` 那些）
     会不会把我们的 Boss **强制**当成 `Enemy`；
   - `Core/ShadowPlayerFactory.cs`（影子玩家）与 Boss 的 `Side` 在竞技场里是否该反过来；
   - 斗兽场侧：`GetTeammatesOf_FactionFixPatch`、`NCombatRoom_AddCreature_*SlotFix`、
     `MonsterTargetRedirect` 怎么判阵营（反编译 `mvm.dll` 即可）。
3. 若两侧各一只（假设不成立）：查**我们这一手结束后有没有把控制权交回去** ——
   `Monsters/CharBossMonster.cs` 的 `PlayPlannedCardsCoreAsync` / `MarkStage("回合收尾完成")` 之后
   的返回路径，以及 `BossThinkState`（`src/Hooks/Monsters/BossThinkState.cs`）的 `GetNextState` 返回值。
4. 之后再回头修 §4 的第 2、3 条。

---

## 7. 工程约定（照做，别自创）

```powershell
# 构建（三份都要 0 错误）
$env:DOTNET_ROOT=(Resolve-Path tools\dotnet).Path; $env:DOTNET_MULTILEVEL_LOOKUP="0"
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=113
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111 -p:PhoneBuild=1

# 部署（**必须先把游戏完全退出**，否则 Impl113 被占用 ⇒ verify 报版本不一致）
cmd /c install-mod.bat      # 需要更宽权限（写游戏目录）；成功标志：
                            # [verify] 两份实现的版本串都是 vX  OK
```

- 版本号**两处一起改**：`src/CharacterBosses.json` 的 `version`（**保留 UTF-8 BOM**）+ `BuildInfo.cs` 的 `Tag`
  （单行、**不能有反斜杠**、**不能有英文双引号**，只能用「」`）。
- 改完写 `docs/plans/changelog-history.md` 的条目（最新在最上面）。
- 别把游戏/作者的原文塞进仓库（这个项目的用户对此很敏感）。
- 部署到游戏目录、`git push`、`AccessTools` 之外的网络操作都需要放宽沙箱权限。

---

## 8. 千万别做

1. ❌ 别把 `mvm` 加进 `CricketCompat`（那是斗蛐蛐的开关）—— 用户为此专门纠正过一次（v0.2.1109 已回滚）。
2. ❌ 别为了「让它动起来」把我们的 Boss 降级成原版招式 / 简化意图 —— 用户明确禁止。
3. ❌ 别从玩家身上**删除**斗兽场的状态遗物（那是它的下注/记分/模式恢复载体），只能隐藏界面。
4. ❌ 别在竞技场分支里动「正常对局」的路径；所有竞技场改动都要挂在 `ArenaCompat.NoRealPlayers` 下。
5. ❌ 别在没有新日志的情况下瞎改：这个 bug 已经让两个会话各自猜过一轮，用户明确表达过不满。
6. ❌ 别在游戏还开着的时候跑 `install-mod.bat` 然后以为装好了 —— 一定要看 `[verify] ... OK`。

---

## 9. 相关文档

- `docs/plans/arena-colosseum.md` —— 本任务的方案与现场记录（较早版本，部分结论已被本文件覆盖）。
- `docs/plans/changelog-history.md` —— v0.2.1108 ~ v0.2.1115 的逐条改动理由。
- `rules.md` / `AGENTS.md` —— 脚手架规范（改代码前必读）。
