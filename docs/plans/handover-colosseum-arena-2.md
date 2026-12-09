# 交接（第二份）：斗兽场适配 —— 2026-12-07 会话结束时的状态

> **这份取代 `handover-colosseum-arena.md` 的 §0–§8**（那份写在 v0.2.1106 时代，很多结论已作废）。
> 当前版本 **v0.2.1151**，已部署到游戏目录（`[verify] 两份实现的版本串都是 v0.2.1151 OK`），**未上传工坊**。
> 用户会新开一个会话继续。**先读完这一页再动手；里面每条都是本会话实测/反编译得来的，别重新论证。**

---

## ★★ 2026-12-09 会话的结论（先读这一节，§4/§5/§6 都已落地并实机验证）

详细实现与反编译依据见 **`docs/plans/colosseum-tarot-loc.md`**。要点：

1. **§4 塔罗牌文案 —— 已完成，24/24 实机自检全绿。**
   - 反编译 `CardModel`：`Description` 恒取 `cards` 表里 `Id.Entry + ".description"` **一个键**，
     `Title` 只在升级后拼一个加号 ⇒ **不存在「升级版键」**，`…description+` 那三条永远不会被读到（已删）。
   - `虚无` 是 `CardKeyword.Ethereal`，由卡面按 `CanonicalKeywords` 自动加、`OnUpgrade` 自动去掉
     ⇒ **绝不能写进描述**（上一版「神话形态+ 还带虚无」就是我自己写进去的）。
   - 文案里的数字全部改成 DynamicVar 占位符（`{Cards:diff()}` / `{Damage:diff()}` / `{Energy:energyIcons()}`
     …），升级前后自动正确，**不需要两套文案**。
   - 落地方式：`Core/LocOverrides.cs`（唯一权威表，24 张牌）+ `Patches/LocTableOverridePatch.cs`
     （`LocManager.SetLanguageInternal` **Postfix** 在所有表建完之后合并，保证压过斗兽场那张整表）。
     实测日志：`本地化覆盖：cards 表已合并 48 键（语言=zhs）——表里原本缺 46 键、被我们改写 0 键`
     ⇒ **斗兽场那份 `cards` 表里根本没有这 24 张塔罗牌的任何条目**（只有 `SOUL.*` 有，且是原版写法
     `抽{Cards:diff()}张牌。`），所以「先加载者胜」的说法作废，真正要防的只是「谁后合并」。
   - 验收点：`BossFrameTick` 第一次进战斗时跑 `LocOverrides.SelfTestOnce`，把每张牌的
     「普通 / 升级预览 / **真升级**」三份文本写进 mod_log；v0.2.1151 实测 **正常 24 张、0 张未格式化**。
     ⚠ 升级预览那一栏**不会**变数值（`GetDescriptionForUpgradePreview` 只是切 IfUpgraded 开关），
     看「真升级」那一栏才对。
   - ⚠ **不要再给 `LocManager.SmartFormat` 挂补丁**：0.114 上它挂不上（连老的 `LocFormatWatchPatch`
     都挂不上，日志 `补丁类 … 挂载失败: HarmonyException: Patching exception in method … SmartFormat`）
     ⇒ 兜底入口改成由我们自己的帧驱动调 `LocTableOverrideLazy.EnsureApplied()`。
2. **§5 特殊效果框 —— 已改成原版框并实机确认左/右各一块。**
   `UI/BossSpecialVanillaUi.cs`：每只 Boss 一份原版 `NHoverTipSet`（按 `CombatId` 存），
   按 Boss 屏幕左右定 `HoverTipAlignment.Left/Right`；建框那一瞬间把
   `NHoverTipSet.ContainerForTests`（**internal** 自动属性 ⇒ 反射它的后备字段
   `<ContainerForTests>k__BackingField`）指到我们自己的 `BossHudLayer`，这样斗兽场把战斗 UI
   整层藏掉也照样能显示。日志：`竞技场说明框：… 已常显在左/右侧`。
   自绘面板（`BossSpecialRichUi`）现在只在原版框真的建不出来时兜底。
   - 位置：**必须让开那只 Boss 的手牌栏（含意图行）与血量/格挡数字**（用户四轮反馈：
     「挡住了」→「左边一直在抽动」→「把格挡值挡住了」→「最左边的意图会被挡住」）。
     现在的口径（都是实测量出来的，别再改回去）：
     * 手牌栏的矩形要取「**面板 + 它所有子孙 Control**」的并集 ——
       `panel.GetGlobalRect()` 只是面板那个 Control 自己的矩形（实测 x=587），
       而卡面格子/意图行是**用绝对坐标画在面板外面**的（卡片实际从 x≈422 开始）。
     * 说明框的矩形要量 `NHoverTipSet` 内部的 `textHoverTipContainer` / `cardHoverTipContainer`
       —— **`NHoverTipSet` 本体 `Size` 恒为 0**，量它只会拿到兜底值。
     * Boss 的血量/格挡数字在 `HealthBar/HealthBar/HpBarContainer/HpLabel` 与
       `…/BlockContainer/BlockLabel`（y≈715~792），要单独避让
       （只有**横向重叠 ≥24px** 才算压住，否则右边那只贴屏幕右缘的框会被误抬）。
     * 水平只用**手牌栏矩形**这个稳定来源（绝不能用立绘包围盒：它在动画里每帧都变 ⇒ 抽动）；
       「压不压手牌栏」用**这一帧新算的**矩形判定。
     * 位置算好之后**钉死**（`State.Pinned`），等「量到真实宽高 + 连续两拍不变」再钉；
       之后每帧只写固定值 ⇒ 手牌增减、立绘呼吸都不会让它滑动。
3. **§6「观者被塞非凡技艺」—— 已定性：不是数据问题，是**一张没人收的卡面**。
   日志实证：`⚠ 卡面滞留：PROWESS 在 …/CombatSceneContainer/EnemyContainer/Creature/@Control@…/Card`
   —— 那张牌面被挂在**另一只 Boss 的生物节点下面**（原版替「怪物出牌」挂上去、没有玩家出牌流程去收），
   看起来就像握在她手里。她的剧本手牌实测只有 `WATCHER_*` + `PURITY`，**没有** PROWESS。
   ⇒ 新增「祖先里有 `NCreature` 且滞留 2.5s ⇒ 收掉」（`StrayBossCardQueuePatch.HasCreatureAncestor`）。
   另加 `Core/HandPanelProbe`：每只 Boss 每场打 2 行 `手牌归属探针：面板属于 X（生物 id=N） 手牌 […@Owner] 面板 global=…`
   —— 下次再有人说「牌跑到别人手里」，先看这两行就能分清是「面板摆错」还是「Owner 真的错了」。
4. **竞技场「角色 Boss 的塞牌」改成塞给敌方（v0.2.1159，用户 2026-12-09 新需求）。**
   口径：**一律折算成标记**（对面就算也是角色 Boss 也不进他的牌堆）、**普通对局不改**。
   实现照抄斗兽场（它的做法：`AddGeneratedCardToCombat` 前缀拦下 → `MonsterCardStash` 每只上限 8 张 →
   敌方回合结束按牌种折算）：
   - `Patches/ArenaShoveRedirectPatch.cs` 挂在 `CardPileCmd.AddGeneratedCardsToCombat` **列表重载**前缀：
     三条同时成立才拦（竞技场 / 牌的 `Owner` 是**真人玩家**（看客）/ 此刻出手的是**我们的角色 Boss**）。
     拦下的牌不进任何牌堆，记成 `ArenaCompat.OpponentOf(她)` 身上的标记；
     她给自己印的牌（owner=影子玩家）原样放行；全拦时返回**等长**的失败结果避免 `[0]` 越界。
   - `Core/ArenaShove.cs` 存标记（上限 8）+ 在 `CombatManager.EndEnemyTurn` 后置
     （`ArenaShoveConvertPatch`）折算：伤口 +1 易伤 / 燃烧 4 伤 / 剧毒 5 伤 / 感染 3 伤 /
     引诱 6 伤（无视格挡）/ 眩晕 2 伤 / 其它牌 3 伤；伤害一律 `Unpowered`（可格挡、不吃力量易伤）。
   - 典型会被改写的例子：黑球机「冷却剂」给锁定玩家塞的「冷光」（`BossHookBridge.SideTurn.cs` 那段）。
   - 日志关键字：`竞技场塞牌：<牌> → 记成 <怪> 身上的标记`、`竞技场塞牌折算：<怪> 吃了 …`。

---

## 0. 用户最关心的三件事（按优先级）

1. **塔罗牌卡面文本还不对**（见 §4，这是当前最大的未解问题，且我上一版判断错了一次）
2. **特殊效果描述框要换成原版那个框 + 常显 + 定位置**（见 §5，数据层已找到、渲染节点没找到）
3. **观者被塞「非凡技艺」**（见 §6，元凶已排除一个，还剩一个强怀疑）

---

## 1. 已经修好且**用户确认过**的（别回退）

| 项 | 做法 | 关键代码 |
|---|---|---|
| 回合**停摆**（第 2 回合起完全不动） | 斗兽场自己的 `SceneEffectManager.ApplyForRound` 调了 **0.114 已移除的 7 参数 `CreatureCmd.Damage`** ⇒ `MissingMethodException` 炸掉 `EndEnemyTurn` 整条链 ⇒ 回合循环死。两层护栏：①`ColosseumEndEnemyTurnGuardPatch` 在**原版** `CombatManager.EndEnemyTurn` 上吞掉这一条异常（原版步骤在它之前已跑完，不丢东西）；②`ColosseumSceneEffectSkip` 运行期给它的 `SceneEffectRoundPatch.Postfix` 挂跳过前缀（从源头不调用） | `Patches/ColosseumEndEnemyTurnGuardPatch.cs`、`Patches/ColosseumSceneEffectSkipPatch.cs` |
| 攻击**先打玩家、伤害 0** | 竞技场两侧都在 `CombatSide.Enemy` ⇒ `GetOpponentsOf` / `HittableEnemies` 只给玩家侧。改成「异阵营的怪」（用 mvm 的 `MirrorStartCombatInternalPatch.ClonedCreatureIds` 分克隆方/原版方） | `Core/ArenaCompat.ArenaOpponents/IsCloneMonster`、`Patches/ColosseumArenaTargetingPatch.cs` |
| 单体攻击被改回玩家 | `CharBossMonster.PlayOne` 里「按实时跟踪锁定改判」那段加 `!ArenaCompat.NoRealPlayers` 闸门 | `Monsters/CharBossMonster.cs` |
| 电球/球被动没伤害 | 球的目标原本固定为**被锁定的真人玩家** ⇒ 竞技场里改成 `ArenaOpponents` 的第一只 | `Core/BossOrbTargeting.Preferred` |
| 一方**连续行动两次** | mvm 的 `ReorderEnemiesForTurn` 每回合 `_clonesFirst = !_clonesFirst` 翻转先后。运行期接管：记住 `mvsfirst` 设定，没设就**默认克隆方（= 左边那只）先手**，并每回合把字段复位成「下次翻转刚好回到设定」 | `Patches/ColosseumTurnOrderPatch.cs` |
| 红蓝观**时间扭曲**不数对面 | 改成在 `BossTimeWarpPower.AfterCardPlayed` 里数**对面那只 `CharBossMonster`** 的牌；满 12 ⇒ `TimeWarpFx` + `RequestInterrupt` 打断**它的**回合。⚠ **不要数进「节制」**（我错过一次，用户说「你搞反了」）；她自己的节制计数要保留 | `Powers/BossTemperancePower.cs`、`CharBossMonster.InterruptRequested` |
| **不惧妖邪**第 12 回合切换 ✅**用户确认正常** | 竞技场里没有「玩家打攻击牌」这回事。两个必要条件缺一不可：①**先** `Core.PlayerAttackWatch.Flag = true`；②`RebuildForSwitch(why, swNow.SwitchTurn)` **显式传 `SwitchTurn`**（只置 Flag 时 `BossScript.TurnAt` 仍返回普通回合，实测换出来还是 12 张 `WATCHER_ERUPTION_P`） | `CharBossMonster.Turn.cs` / `.cs` |
| 「预借时间」 | 原版怪：`CreatureCmd.Stun(creature, "STUNNED")` 眩晕一回合；我们的角色 Boss：`BossScriptPlanner` 给非 X 费牌加 `ExtraCostFor` ⇒ 费不够的牌当回合打不出来 | `Patches/ArenaBorrowedTimeAdaptPatch.cs` |
| 意图「费用」纯计算（只算不显示） | `ArenaIntentCost.Compute`：基础(小怪1/精英1.5/boss2) + Σ修正(攻势0/策略0/恶意+1/召唤+1/强化−1/守势−1) + (子意图数−1)，最低 0；休眠=0。自检断言：女王恐惧之初=4、实验体颅骨重击=3 | `Core/ArenaIntentCost.cs` |
| 特殊效果框**位置** | 竞技场里按 Boss 生物**屏幕 x** 定左右（以前两只都在 Enemy 侧 ⇒ 都跑去右边）；`BossSpecialUi.UseRich` 里那句 `NoRealPlayers ⇒ return false` 已删 | `UI/BossSpecialUi.cs` |

---

## 2. 竞技场判据（`Core/ArenaCompat.NoRealPlayers`）—— 踩过三次的坑

```
正常对局必须恒 false。当前实现：
  ColosseumCompat.Installed
  && ( AutoMode || 克隆方集合非空 ) && 存活怪物数 >= 2      // 或者「模式标记」> 0（见下）
```

- ⚠⚠ **绝不能把「不是竞技场」缓存死**！这个坑我踩了三次：
  「克隆方」是战斗开始后才加进房间的、`AutoMode` 由 `mvsfight` 置位 ⇒ 第一次问的时候往往还不成立。
  现在的写法：**只缓存「是」**，否定结果最多每 0.3 秒重算一次，并把前几次「为什么不是」打进日志。
- `FirstTurnArrowButtonsPatch.AutoMode` 是 **属性**（`P: bool AutoMode { get; set; }` + `<AutoMode>k__BackingField`），
  不是字段；要按「属性 → 字段 → 后备字段」三态探测。
- **这个竞技场模式里 `AutoMode` 实际是 False**，让判据成立的是「克隆方非空」。别再指望 AutoMode。
- `ColosseumCompat.Installed` 同样不能缓存 false（斗兽场晚于我们 `PatchAll` 加载）。
- 尝试过并**失败**的早期信号：`MVM_CLASSIC_MODE_MARKER` **不是遗物**，也不是 `RunState.Modifiers`
  （实测扫不到那一行日志）——它在 `RunModePersistencePatch.MarkerNames` 里，但运行时扫不到，别浪费时间。

---

## 3. 环境/工程约定（照做）

```powershell
$env:DOTNET_ROOT=(Resolve-Path tools\dotnet).Path; $env:DOTNET_MULTILEVEL_LOOKUP="0"
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=113
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=111 -p:PhoneBuild=1
# 部署（**必须先关游戏**）：
powershell -ExecutionPolicy Bypass -File tools\close_sts2.ps1
cmd /c install-mod.bat          # 成功标志：[verify] 两份实现的版本串都是 vX  OK
```

- 版本号**两处一起改**：`src/CharacterBosses.json`（**保持 UTF-8 BOM**；编辑工具会吃掉 BOM，改完用
  `[System.IO.File]::WriteAllText($p,$t,(New-Object System.Text.UTF8Encoding($true)))` 补回）
  + `src/Hooks/Core/BuildInfo.cs` 的 `Tag`（**单行、无反斜杠、无英文双引号**，只能用「」）。
- **改 `BuildInfo.Tag` 不要用「替换开头」的方式**——会把旧尾巴留在字符串外面导致编译失败。用
  「定位 `public const string Tag = "` 与第一个 `";`，整段替换」或按行替换。本会话踩过两次。
- `install-mod.bat` 需要放宽沙箱权限（`danger-full-access`），**授权弹窗有时会被取消**，用户会说「重发请求」，重试即可。
- 改完写 `docs/plans/changelog-history.md`（最新在最上面）。
- 反编译工具：`tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll`（`dotnet tools\dotnet\dotnet.exe <dll> types|type|members|search <assembly> …`）。
  参考程序集在 `.refs\sts2_111.dll` / `.refs\sts2_113.dll`（0.114）。斗兽场：`D:\SteamLibrary\steamapps\workshop\content\2868840\3776808522\mvm.dll`。
  ⚠ `types` **只输出 2000 条会被截断**，找类型用 `search <名字>`。
- 别把游戏/作者的原文或反编译源码塞进仓库（用户敏感），临时文件放 `tools\tmp\` 并收尾清掉。

---

## 4. 【最大未解】塔罗牌卡面文本不对

### 事实链（都验过）

1. 卡面显示的是**原始本地化键**，如 `cards.MYTHIC_FORM.description`、`cards.THE_HIGH_PRIESTESS.description`。
2. 这些 id 在原版类型、我们源码、所有工坊 `dll/pck/json` 里按字节都搜不到 —— 因为 **pck 内容可能是压缩的**，静态搜索不可信。
3. 卡面诊断（`UI/BossHandCard` 里的 `卡面诊断` / `卡面描述诊断`，`card.Description` 是 `LocString`，
   要 `.GetFormattedText()`）给出真凭实据：出问题的条目 `程序集=sts2`（**原版卡**），
   同局 46 张其它卡（含 Watcher 模组的卡）标题都正常。
4. **用户实测：卸掉斗兽场模组后，这些牌立刻全部正常。**
5. 反编译/字节查证：`mvm.pck` 里带着 **`localization/eng/{cards,powers}.json` 与 `localization/zhs/{cards,powers}.json`**
   —— 它打包了**自己那个版本（0.111）的整张本地化表**，并且那份 `zhs/cards.json` **不含** `MYTHIC_FORM` / `THE_EMPEROR`。

### 结论（也是我上一版判断错的地方）

**往我们自己的 `content/localization/zhs/cards.json` 补键，只能补「mvm 快照里没有的键」。**
实证：补 `MYTHIC_FORM.*` / `THE_EMPEROR.*` 后**生效了**（缺 ⇒ 我们的值被用上）；
但补其它塔罗牌（mvm 快照里**已有**条目）**一点效果都没有**（用户：「和上次完全相同」）
⇒ 已有键以先加载的表为准，我们的条目被忽略。

### 所以真正要做的是

**在运行时把 zh 的 `cards` 表在我们的表之上再做一层合并/覆盖**（或截住 `LocString` 的解析：查不到或命中 mvm 的表时改走我们提供的映射）。
具体入口待定：优先后编译 `LocString.GetFormattedText` / `LocManager` 的取值路径，把我们的映射作为**最高优先级**；
注意只在「命中我们登记的键」时才覆盖，别影响正常对局。

### 另一条没解决的细节：**升级版文案**

- 现象：`神话形态+` 显示的是**未升级**的文案（带「虚无。」）。
- 我猜过「升级版键 = 基础键 + `+`」（依据是卡面缺键时打出过 `cards.MYTHIC_FORM.title+`），
  于是加了 `MYTHIC_FORM.description+` 等三条 —— **用户实测无效**。
- ⇒ 升级版描述的键规则**还没搞清**。下一步：反编译 `CardModel.Description` / `CardModel.Title` 或
  `LocString` 的构造，看升级版到底取哪个键（也可能是 `DynamicVars`/`Upgrade` 结构不同，而不是另一个键）。

### 用户提供的**官方中文卡面**（自己截图给的，可直接抄；**`消耗`/`保留` 这类关键词卡面自带，不要写进描述**）

普通版 / 升级版：
| 牌 | 普通 | 升级 |
|---|---|---|
| 神话形态 | 虚无。/ 在你的回合开始时，将一张随机塔罗牌加入你的手牌。 | 在你的回合开始时，将一张随机塔罗牌加入你的手牌。（无「虚无」） |
| 皇帝 | 获得 ●●●（3 能量图标） | 获得 ●●●●（4） |
| 皇后 | 给予3层虚弱。给予3层易伤。 | 4层/4层 |
| 教皇 | 将3张随机无色牌加入你的手牌。 | 4张 |
| 节制 | 获得20点格挡。 | 25点 |
| 力量 | 获得4点力量。 | 5点 |
| 恋人 | 用其他角色的牌填满你的手牌。 | 用**升级过的**其他角色的牌填满你的手牌。 |
| 灵魂 | 抽2张牌。 | 抽3张牌。 |
| 命运之轮 | 丢弃你的手牌。抽7张牌。 | 抽9张牌。 |
| 魔术师 | 获得3个充能球位。生成3个随机充能球。 | 4/4 |
| 倒吊人 | 失去6点生命。在本回合结束后，额外进行一个回合。 | 失去3点生命… |
| 恶魔 | 消耗你的手牌。每如此消耗一张牌，升级并打出你抽牌堆顶的一张牌。 | 同 |
| 女祭司 | 保留。抽4张牌。 | 抽5张牌。 |
| 世界 | 将你弃牌堆中的随机5张牌放入你的手牌。 | 7张 |
| 死神 | 给予66层灾厄。 | 81层 |
| 太阳 | 抽2张牌。获得●●。在你的抽牌堆中加入2张煤灰。 | 抽3张，●●● |
| 星星 | 在下个回合获得●●●●并抽3张牌。 | 抽4张牌 |
| 隐者 | 丢弃一张牌。抽2张牌。被如此丢弃的诅咒牌会被消耗。 | 抽3张牌 |
| 愚者 | 打出你手牌中的随机2张牌。 | 3张 |
| 月亮 | 用小刀填满你的手牌。 | 用小刀**+**填满 |
| 正义 | 造成30点伤害。 | 35 |
| 战车 | 对所有敌人造成25点伤害。 | 30 |
| 审判 | 目标生命 ≤30 ⇒ 变为0 | ≤40 |
| 高塔 | 造成1×当前楼层数的伤害。 | 2× |

⚠ 「能量」在卡面是**图标**，不是文字：行内写法是
`[img]res://images/packed/sprite_fonts/energy_icon.png[/img]`（我用了不带角色前缀的路径，**未验证**；
仓库里已知存在的只有 `watcher_energy_icon.png` / `necrobinder_energy_icon.png`）。

---

## 5. 【未做】特殊效果描述框：改成**原版那个框** + 常显 + 定位置

用户的原话与关键提示：**「玩家鼠标指向他们身上的特殊效果时，特殊效果描述框就会显示。你看可不可以把这个框常显并搬到合适的位置？」**
（截图里那个深色圆角框 = 原版悬停提示，标题「愚者」+ 灯泡图标。）

### 已查到

```
MegaCrit.Sts2.Core.HoverTips.HoverTip : IHoverTip
    string Title / Texture2D Icon / string Description        ← 数据层
```
`search Tooltip` 只命中设置界面的 `MegaCrit.Sts2.Core.Nodes.Screens.Settings.NCommonTooltipsHoverTip`；
**渲染这个框的节点还没找到**（`types` 截断在 2000 条）。

### 下一步

1. 用 `search NHoverTip` / 按命名空间筛 `MegaCrit.sts2.Core.Nodes.CommonUi.*`，把**渲染节点**找出来；
2. 若可实例化：new 一个同类节点 → 灌 `Title/Icon/Description` → 常显在 Boss 左侧（左 Boss）/ 右侧（右 Boss）；
3. 若构造是私有的：**运行时克隆**——用户悬停一次，把那个节点 `Duplicate()` 留作常显（探针：每帧找树里新出现的、类名含 `Tip` 的 `Control` 并打日志）。

⚠ 现有的自绘面板（`UI/BossSpecialPanel`）位置已按左右摆好，只是**材质不是原版**；B 方案就是保留它、把贴图/字体/边距换成正版材质。

---

## 6. 【未做】观者被塞「非凡技艺」（`PROWESS`）

- 现象：恐惧模式里愚者额外印的那张「非凡技艺」出现在**观者身上**。
- **已排除**：`Patches/FoolDreadExtraProwessPatch.cs` 加的是 `card.Owner`（愚者自己的影子玩家），
  而且日志 `恐惧模式：<卡> 额外印 1 张「非凡技艺」进手牌` 只出现 1 次。
- **强怀疑**：本会话 v0.2.1120 给竞技场加的 `HittableEnemies` 改写（让它指向对面 Boss）——
  任何「把牌塞给所有玩家/所有敌人」的效果现在都会落到对面 Boss 身上。
- **下一步**：在「生成牌/塞牌」的调用点加 owner 探针（打印最终 owner 是谁、经过哪条路径），一局定位；
  然后把这些路径的 target **钉死成她自己**，不走 `HittableEnemies`。

---

## 7. 其它零散事实（省得重查）

- **游戏 pck 解不开**：`magic=GDPC`、`pack_version=3`、`pack_flags=2`（**目录加密**）⇒ `file_count` 读成 0，
  拿不到官方文本/原版贴图。Godot headless 挂 pck 会崩（沙箱建不了 `user://`，signal 11）。**别再试**。
- 群蛇形态（`SERPENT_FORM`）伤害是否已好**未验证**（电球已按同一思路修过）。
- 「愚者卡面显示成英文」其实是**原始键**，不是英文；别被措辞误导。
- 意图显示/成长预览等**正常对局**逻辑一律不要动；所有竞技场分支必须挂在 `ArenaCompat.NoRealPlayers` 下。

---

## 8. 千万别做（血泪）

1. ❌ 别改 JSON 时**批量替换 `{`**：本会话就这么把 `powers.json` 写坏（15 处占位符被插键）⇒ **游戏起不来**。
   只做定点插入（`Substring`），改完立刻 `ConvertFrom-Json` 校验，再部署。
2. ❌ 别把 `mvm` 塞进 `CricketCompat`（那是斗蛐蛐 `CricketFightMod` 的开关，用户为此纠正过）。
3. ❌ 别为了「让它动起来」简化意图/降级成原版招式（用户明确禁止）。
4. ❌ 别删斗兽场的状态遗物（下注/记分载体），只能隐藏界面。
5. ❌ 别**没有日志/反编译依据**就改：本会话因为「猜」反复返工（时间扭曲数错层、升级版键猜错、
   「补键能覆盖」判断错）。每次改之前先确认能验证它的那行日志存在。
6. ❌ 别在游戏开着的时候跑 `install-mod.bat` 然后以为装好了 —— 必须看到 `[verify] ... OK`。
