# 交接：华丽猎重做（真牌堆 Boss）— 给下一个会话

> 写于 2026-12-03 13:40。当前已安装版本：**v0.2.1066**（三次构建 0 错误、`install-mod.bat` verify OK）。
> 设计稿与本轮全部口径：`docs/plans/silent-grand-finale-rework.md`（**先读那一份**，§13 是第 5 轮口径）。
> 本文件只讲「做到哪了 / 还剩什么 / 有哪些坑」。

---

## 0. 一句话现状

三层 3 号静默猎手 Boss「华丽猎」（`SILENT_GRAND_FINALE`）已经从**剧本 Boss**改成**真牌堆 Boss**：
有真的抽牌堆 / 手牌 / 弃牌堆、每回合真抽、真丢、真打，特殊效果换成「本能反应」，出牌走自己的 AI。
v0.2.1065 做完了表现层收尾（数字实时刷新 / 抽牌堆再往左），v0.2.1066 做了第 5 轮的五件事
（手牌**虚意图**、预览牌也画意图、速行者补跑、谋杀全难度升级+提高出手序+永不丢、凑华丽改子集搜索）。
剩下的都是**等实机确认 + 手感调优**（见 §4.3）。

---

## 1. 硬规矩（每次改动都要做，别省）

```powershell
# ① 三构建，必须都是 0 错误
$env:DOTNET_ROOT = "<repo>\tools\dotnet"; $env:PATH = "$env:DOTNET_ROOT;" + $env:PATH
& "<repo>\tools\dotnet\dotnet.exe" build "<repo>\src\CharacterBosses.csproj" -c Release -p:Sts2Target=111   -v q
& "<repo>\tools\dotnet\dotnet.exe" build "<repo>\src\CharacterBosses.csproj" -c Release -p:Sts2Target=113   -v q
& "<repo>\tools\dotnet\dotnet.exe" build "<repo>\src\CharacterBosses.csproj" -c Release -p:Sts2Target=111 -p:PhoneBuild=1 -v q

# ② 安装（**游戏必须已完全退出**，否则 .dll.bin 被占用、copy 静默失败）
& "<repo>\tools\close_sts2.ps1"        # 需要 danger-full-access
cmd /c "<repo>\install-mod.bat"        # 需要 danger-full-access；看 [verify] 两份实现的版本串都是 vX OK

# ③ 版本号 +1：src\CharacterBosses.json（UTF-8 **带 BOM**）+ src\Hooks\Core\BuildInfo.cs 的 Tag（单行）
#    Tag 里不要有反斜杠、不要有英文双引号
# ④ docs\plans\changelog-history.md 记一条（当前 v0.2.1065 段是一整段「收尾」记录，v0.2.1064 段写到 ⑳）
# ⑤ 打包/工坊/GitHub/手机 —— **只有用户说才做**
```

⚠ **绝不自测游戏**：不启动、不模拟输入，只读日志。
日志：`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`（巨大，用 `Get-Content -Tail N`）与 `godot.log`。

---

## 2. 用户设计稿（逐字，改设计时对着看）

> 重做3层3号静默猎手boss华丽猎
> **特殊效果：本能反应（单体特殊效果）**：你每打出一张攻击牌，静默猎手就丢弃1张牌并抽1张牌。
> **遗物**：基本与之前相同，不过把水银沙漏换成锚
> **进阶8升级**：中和、触不可及、偏折。**进阶9升级**：背刺、铭记死亡。**恐惧暂定为升级华丽收场**
> **为她建立真正的抽牌堆手牌和弃牌堆（能让玩家点开看）**。卡组（括号中的数字是被丢弃优先级，
> 不是耗能，0最低，代表一定不会被丢弃，100则是最高）（这里的卡牌顺序也是每次洗牌后洗入抽牌堆的顺序，
> 速形者和背刺除外，它们都是第一回合打完就没了，后面洗牌不会有他们）：
> 速行者+（0）、背刺（0）、华丽收场（0，附魔王室认证）、打击（10）、防御（9）、翻越撑击（98）、
> 逃脱计划（6）、偏折（5）、触不可及（97）、扫腿（12）、投掷匕首（7）、谋杀（8）、~~隐秘匕首~~（**已删**）、
> 残影（11）、生存者（4）、铭记死亡（100）、中和（2）、杂技（1）、早有准备（1）、后空翻（1）、
> 连续反弹（99）、打击（10）、突然一拳（3）、防御（9）
> 最后几张牌时，她会尽量凑出能打华丽的方法（选择出或者不出杂技早有准备和后空翻）
> 第一回合必出速行者+和被刺
> 华丽收场如果没出就应该保留在手里

**用户后续 5 轮补充口径**（全部已落地，见 §3）：
1. 隐秘匕首删掉（「容易给华丽丢了」）⇒ 卡组 **23 张**；
2. 「本能反应」只对**被她锁定的玩家**生效；
3. 前两回合每回合 **2 费**，第 3 回合起 **3 费**（佩尔的肉）；第 1 回合抽 **5**（蛇之戒指），之后每回合抽 **3**；
4. 她的**弃牌与抽牌要正常触发奇巧 / 绷带 / 速行者**；**绷带按 B 口径**：她每次弃牌都给格挡，但**她自己回合结束时的弃牌不算**；
5. 谋杀加伤按**她本场全部抽牌**（含她自己牌抽的）；
6. （表现层）抽牌卡会抽到的牌要**提前显示**；牌堆按钮要用**原版贴图**；
7. （表现层，未完成）牌堆按钮的**数字要实时更新**、**抽牌堆再往左一些**。

---

## 3. 现在的实现（文件地图）

| 文件 | 作用 |
|---|---|
| `src/Hooks/Core/GrandFinaleSilentScript.cs` | **数据**：`Deck()`（23 张，顺序=洗牌顺序）、`DrawOrder()`、`DiscardPriority()`、`Relics()`（锚换掉水银沙漏）、`IsGrandFinale()`、`PrepareCard()`（速行者+ / 华丽收场附魔王室认证） |
| `src/Hooks/Core/GrandFinaleSilentBrain.cs` | **出牌 AI**：第 1 回合速行者+→背刺；抽牌堆空⇒华丽收场；抽牌堆 ≤8 且有华丽收场时「凑华丽」；价值序贪心；抽牌牌平时照常打；谋杀数值；`PeekedCards()` 给 UI 预览 |
| `src/Hooks/Powers/InstinctReactionPower.cs` | 特殊效果「本能反应」：真人攻击牌（且是被锁定那位）⇒ 按优先级丢 1 + 抽 1 + 重规划 |
| `src/Hooks/Core/BossPiles.cs` | 牌堆操作：`DrawWithHooks` / `DiscardOneByPriorityWithHooks` / `DiscardHandKeepingRetain` / `OrderDrawPile` / `FireDrawn` / `FireDiscarded` / `GrantBandagesBlock`（绷带补跑） |
| `src/Hooks/UI/BossPileButtons.cs` | 两个牌堆按钮（**原版场景**实例化）+ 摆位 + 数字刷新（**数字这一项还有 bug**，§4.1） |
| `src/Hooks/Monsters/CharBossMonster.Turn.cs` | `PrepareTurn` 里的华丽猎分支：保留版丢手牌、能量/抽牌写死、`OrderDrawPile`、`DrawWithHooks`、`GrandFinaleSilentBrain.Plan`、每帧 `BossPileButtons.Refresh` |
| `src/Hooks/Monsters/CharBossMonster.cs` | 回合结束丢手牌改「保留版」；`ReplanFromRealHand` |
| `src/Hooks/Patches/ShadowBossNoDrawPatch.cs` | **拦掉原版 `DrawInternal` 并自己搬牌**（华丽猎专用分支，返回真抽到的牌） |
| `src/Hooks/Core/BossDefs.cs` | 变体定义（`Script = new BossScript()` 空剧本、`BlocksVanillaDraw = true`、`SpecialPower = InstinctReactionPower`、进阶 8/9、`DreadUpgrades = GrandFinale`） |
| `content/localization/*/{powers,monsters}.json` | `INSTINCT_REACTION_POWER.title/.description`、`SILENT_BOSS.instinct` / `.instinct_dread`（16 语言） |

**运行链路**（关键是「没有剧本」这条路本来就存在）：
```
PrepareTurn（玩家回合开始）
  ├ 丢手牌（保留版）→ OrderDrawPile（按设计顺序）→ DrawWithHooks（3/5 张，派发抽牌钩子）
  ├ GrandFinaleSilentBrain.Plan → Plan（PlannedPlay 列表）
  └ PublishVanillaIntents + BossHandUi.Refresh + BossPileButtons.Refresh
玩家回合里：打攻击牌 → InstinctReactionPower.AfterCardPlayed
  └ 按优先级丢 1（+ 派发弃牌钩子 + 绷带补跑 + 奇巧自动打出）→ 抽 1 → ReplanFromRealHand
她回合：PlayOne 逐张真打出（自动选择器 BossCardSelector 已在出牌期间顶上）
```

---

## 4. 剩余待办（按优先级）

### 4.1 ★ 牌堆按钮的数字不实时更新 —— **v0.2.1065 已修**

现象：按钮是原版图标，但数字停在 `Initialize` 那一刻（抽牌堆 18 / 弃牌堆 0 一直不动）。

已排除：
- 不是取不到数字 —— 日志里**既没有** `牌堆按钮：原版节点的 CountContainer/Count 没找到`，也**没有** `写数字失败`；
- 也就是说 `PileWidget.UpdateVanillaCounts()` **根本没被调用**。

⇒ **根因：我们自己 `new` 的 Godot 节点不派发 `_Process`**（本项目老坑，见
`Core/TimeWarpFx` 顶部注释：「本模组自己 new 的节点收不到 `_Process`/`_Draw`」）。
`PileWidget._Process` 一行都不会跑，所以计数与位置**只在 `Sync()` 那一次**算过。

**已落地（v0.2.1065）**：`_Process` 的活搬进 `PileWidget.TickFrame()`；新增
`BossPileButtons.TickFor(boss)` 作为帧驱动入口，由 `Patches/BossFrameTickPatch.cs` 的**每帧段**
（炸弹闪烁之后、4Hz 慢车道闸门之前）对 `everyBoss` 逐个调用。数字一变就打一行
`牌堆按钮：数字刷新 抽=N 弃=M`（本场前 5 次）—— 下一份日志可直接确认这条链路在跑。

### 4.2 抽牌堆再往左一些 —— **v0.2.1065 已改**

摆位在 `BossPileButtons.LayoutAround(cx, y, viewport)`，现在两侧用**各自独立**的偏移：

```csharp
const float HalfGap   = 62f;                 // 弃牌堆：中线到它的左边缘（用户认可，不动）
const float LeftExtra = 44f;                 // ★ 抽牌堆单独再往左 44px
const float LeftGap   = HalfGap + LeftExtra;

float leftX  = cx - LeftGap - wDraw;         // 抽牌堆左边缘
float rightX = cx + HalfGap;                 // 弃牌堆左边缘
```

要再调就只动 `LeftExtra`（用户说「再往左」就继续加，说「回去」就设 0）。

### 4.3 其它（用户还没最终确认的）

- **手牌栏的「会抽到的牌」预览**（`PeekedCards` → `BossHandUi.Refresh` 追加暗卡）：已实现，
  v0.2.1065 把日志改成**每手都打一行**（含「这一手的计划里没有抽牌牌」）——
  之前只在真会抽到牌时才打，而 v0.2.1064 那几场实机全停在第 1 回合（抽 0 张）⇒ 日志里一条都没有。
  v0.2.1066 起这些预览牌也有**虚意图**（见下面的「虚意图」条目），并且真抽上来之后不再重复显示。
- **虚意图**（v0.2.1066 新增机制，`CharBossMonster.HollowPlays`）：
  「牌在手牌里 / 会抽到，但她本回合不会主动打」的那些牌，意图**画出来但压淡**，
  并且**不进原版意图表**（薄荷尖塔不统计）。谁进这份名单由
  `GrandFinaleSilentBrain.NoteHollowPlays` 决定：① 奇巧攻击牌（翻越撑击 / 连续反弹 / 铭记死亡，不在计划里时）；
  ② 这一手会抽到的牌。要加别的牌就改那里，**别塞进 `DisplayPlays`**（那份会被发布）。
- **凑华丽的阈值**（现在写死 `NearEnd = 8`）与 AI 出牌顺序：用户大概率要调；
- **绷带可能重复给**：如果她在**自己回合**打牌弃牌，原版 `Hook.AfterCardDiscarded` 那条路可能也会给一份
  ⇒ 与 `GrantBandagesBlock` 叠加。看到「自己回合弃牌给了两份」就加去重标记；
- **奇巧 / 速行者**：代码已修，等实机确认（日志 `奇巧：X 被丢弃 ⇒ 自动打出（…目标=有）`、
  `速行者：X 会抽 N 张 → 补 3×N 的群伤意图`）。

---

## 5. 已经踩过的坑（**别再踩**，每条都带症状）

| 症状 | 真因 | 修法 |
|---|---|---|
| 她的意图/手牌全是**刀猎**的（余像、袖里藏刀、小刀意图）+ `turn 1: ... 剧本=True` | 变体写 `Script = null`，而 `BossDefinition.ScriptForAct` 是 `ActiveVariant(act)?.Script ?? ScriptByAct[...]` ⇒ **回落到主设计** | 给一个**空的** `new BossScript()`（`Turns.Count==0` ⇒ `TurnAt` 返回 null ⇒ 走真牌堆路） |
| 特殊效果面板显示 `powers.INSTINCT_REACTION_POWER.title` 原始 key | power 的本地化 entry 是**按类名** | key 必须是 `INSTINCT_REACTION_POWER.*`（不是 `SILENT_INSTINCT_POWER`） |
| 启动报 `Encountered error on game startup!` / `Failed to parse language file` / `'0x0A' is invalid within a JSON string` | 写文案的脚本把**字面换行**塞进了 JSON 字符串；Godot 用严格解析器 | 文案里要用 `\n` **转义**；改完用 `node -e "JSON.parse(...)"` **严格**校验（`ConvertFrom-Json` 太宽松，验不出来） |
| 她的抽牌卡**全都不抽**、投掷匕首/生存者**卡在半空**、整回合卡死（`⚠ 出牌未完成 6.0s：card=DAGGER_THROW`） | 原版 `CardPileCmd.DrawInternal` 对影子玩家会抛异常 ⇒ CardPlay 永不收尾 | 变体 `BlocksVanillaDraw = true`，在 `ShadowBossNoDraw.BlockAndCount` 里对华丽猎走 `BossPiles.DrawWithHooks` 并**把抽到的牌返回**给原版调用方 |
| 奇巧（`Sly`）被丢弃却**不自动打出**（`奇巧自动打出异常: Object reference not set`），触不可及没格挡 | `CardCmd.AutoPlay(ctx, card, null, SlyDiscard, false, false)` —— 空目标 + 不跳过卡牌视觉 | 传真实目标 + `skipCardPileVisuals: true` |
| 华丽收场被扔进弃牌堆 | 回合结束的 `DiscardHand()` 是全清 | 华丽猎走 `DiscardHandKeepingRetain`（回合开始与结束两处都要） |
| 弃牌没给格挡 | `ToughBandages` 条件是 `Side == CombatState.CurrentSide`（只在自己回合给） | `BossPiles.GrantBandagesBlock` 直接补一份；回合结束那条路不调 `FireDiscarded` ⇒ 天然不算 |
| `牌堆按钮：实例化原版节点失败: Object reference not set` | 先 `Initialize(player)` 再进树，而 `Initialize` 里要用的 `_countLabel` 是 `_Ready → ConnectSignals` 才 `GetNode` 的 | **先进树（触发 `_Ready`）、再 `Initialize`** |
| 装不进去 / `[verify] ✗ 部署版本不一致` | 游戏开着，`.dll.bin` 被占用，`copy >nul` 静默失败 | 先 `tools\close_sts2.ps1`，再 `install-mod.bat` |
| PowerShell 辅助脚本里的中文乱码 | PS 5.1 读**无 BOM** 的中文 `.ps1` | 用 `[IO.File]::ReadAllText($p, UTF8)` 读、`UTF8Encoding($true)` 写回 |

其它有用的事实：
- 反编译工具：`tools\ilspy-cli\bin\Release\net10.0\ilspycli.exe` + `DOTNET_ROOT=<repo>\tools\dotnet`
  （全局 dotnet 没装 SDK，直接跑会报错）；用法 `ilspycli type|members|method|search <dll> <regex>`；
  游戏程序集：`D:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\sts2.dll`。
- `NCardPileScreen.ShowScreen(CardPile pile, string[] closeHotkeys)` **收的是牌堆本身**，可以直接看敌人的牌堆。
- 原版牌堆按钮 = `NDrawPileButton` / `NDiscardPileButton`（基类 `NCombatCardPile`，字段
  `_icon` / `_countLabel` / `_currentCount`，`Initialize(Player)` 里 `_pile = Pile.GetPile(player)`）。

---

## 6. 怎么自测（不开游戏，只看日志）

进一场华丽猎（控制台 `fight SILENT_GRAND_FINALE_BOSS_ENCOUNTER`），按顺序 grep 这些关键字：

```
华丽猎：第 N 回合预算 = X 能量 / 抽 Y 张      ← 2/2/3/3… 与 5/3/3…
牌堆：抽牌堆已按设计顺序排好                  ← 洗牌顺序
华丽猎 AI：回合 N 手牌 K 张 [...]              ← AI 看到的手牌
华丽猎 AI：这一手会抽到 N 张 [...]              ← ★ v0.2.1065 起每手都有一行（没有抽牌牌时写「没有」）
华丽猎 AI：抽牌牌 ⇒ 打 X / 凑华丽 ⇒ 打 X      ← 出牌决策
华丽猎 AI 计划 N 张：[...]                     ← 最终计划
她的牌抽 N 张 ⇒ 由我们自己搬…                  ← 抽牌走的是自建路径（不卡死）
牌堆：奇巧：X 被丢弃 ⇒ 自动打出（…目标=有）      ← 奇巧
牌堆：绷带：她弃掉 X ⇒ +3 格挡                  ← 绷带
华丽猎：回合结束时留下 1 张「保留」的牌（华丽收场）没弃
牌堆按钮：用**原版场景**（…）建好
牌堆按钮：数字刷新 抽=N 弃=M                    ← ★ v0.2.1065 起（帧驱动，本场前 5 次）
```

---

## 7. 建议给新会话的开场白

> 继续做本仓库里「华丽猎重做」的收尾。先读 `docs/plans/handover-grand-finale-rework.md`
> 和 `docs/plans/silent-grand-finale-rework.md`（设计稿 + 五轮口径都在里面），再读
> `docs/plans/changelog-history.md` 的 `## v0.2.1064` 段（已经有 200 多条修复记录）。
>
> 这一轮只做三件事：
> 1. **牌堆按钮的数字实时刷新**（根因已定位：我们自己 new 的 Godot 节点收不到 `_Process`
>    ⇒ 改成由 `BossFrameTickPatch` 每帧驱动 `BossPileButtons`，见交接报告 §4.1）；
> 2. **抽牌堆图标再往左挪一些**（`LayoutAround` 里左边单独加大偏移，见 §4.2）；
> 3. 顺带把「会抽到的牌」预览在实机日志里确认一次。
>
> 规矩照旧：改完 0.2.1065、三构建 0 错误、关游戏后 `install-mod.bat` 到 `[verify] … OK`、
> changelog 记一条；不要开游戏自测，只读日志。
