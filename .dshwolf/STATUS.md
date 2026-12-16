# 状态（2026-12-16，v0.2.1335 —— 反噬的画面也改对：`cardPlay.Target` 在 BeforeCardPlayed 时换成她自己）

> ## ✅ 本版（v0.2.1335）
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

## 当前版本：v0.2.1321（已构建 111/113/115 通过；**已装机**）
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
