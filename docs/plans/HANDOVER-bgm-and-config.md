# 交接报告：BGM 替换 + 配置界面（写给下一个对话）

> 本文件是**给新会话看的唯一入口**。先读它，再读 `docs/plans/config-ui-and-bgm.md`（规格原文）
> 与 `.dshwolf/STATUS.md` 的本轮 108–118（近两周改动史）。

## 0. 一句话现状

**代码已接好、只差「曲目名填表」**：`BossBgm` 已能按遭遇切 BGM、能自播一代 ogg、能调
`NRunMusicController`；但二代曲目（FMOD 事件名）目前只挖到**内部标识**，映射表里还是空串，
所以现在实际表现是「碎屑储/愤怒战照旧播原版音乐」。配置界面（A1/A2/A3）尚未开始。

## 1. 已完成（已在游戏里跑着）

- v0.2.118 起新增 `src/Hooks/Core/BossBgm.cs`：
  - 找 `NRunMusicController`（场景树递归）；
  - 一代曲目：`AudioStreamOggVorbis.LoadFromFile` → 失败退 `ResourceLoader.Load<AudioStream>`
    → **载入成功才** `StopMusic()` 压掉 FMOD（否则保留原版，避免整场静音）；
  - 二代曲目：`PlayCustomMusic("<事件名>")`；
  - 战斗结束/离房：`BeforeRemovedFromRoom` → `BossBgm.Stop()`（停自播 + `StopCustomMusic()`）。
- 接线点：`BossHookBridge.SideTurn` 的战斗开始处（`BossGamg.OnCombatStart(BossLineups.CurrentEncounterEntry())`）
  与 `CharBossMonster.Descriptor.BeforeRemovedFromRoom`。
- 一代三首 ogg 已解出并打进 PCK：
  `tools\art\audio\STS_Boss{1,2,3}_NewMix_v1.ogg` → `res://CharacterBosses/audio/…`（PCK 现 12.8MB）。
  ⚠ 按用户口径**现在不要用它们**（要等 A3 选项 2「一代音乐」被开启）。

## 2. 关键发现（踩过的坑，别重走）

### 2.1 二代音乐 = FMOD，不是文件
- 游戏 pck：`D:\SteamLibrary\steamapps\common\Slay the Spire 2\SlayTheSpire2.pck`（1.99GB）
- bank 在 `res://banks/desktop/`：`Master.bank`、`Master.strings.bank`、
  `act1_a1/a2/b1.bank`、`act2_a1/a2.bank`、`act3_a1/a2.bank`、`ambience/sfx/temp_sfx.bank`
- 已抽出到 `.recon\*.bank`；**抽法**：`tools\art\extract_pck_file.gd`
  （`godot --headless --path tools\art --script extract_pck_file.gd -- <pck> <res://路径> <输出>`）
  ⚠ 手动解析 pck 头（写 BinaryReader）**失败**，不要重试；直接 `ProjectSettings.load_resource_pack` + `FileAccess`。
- 曲目清单已导出：`.recon\music-catalogue.txt`（302 条）、`.recon\music-tracks.txt`（104 条）

### 2.2 命名规律
```
曲目：STS2_<Region|A数字>_Boss_<Boss>_<段>_v<N>      例 STS2_A1_Boss_Vantom_A2_v4 / STS2_Overgrowth_Boss_Kin_v2
事件：event:/music/boss_<内部名>                     例 event:/music/the_kin
参数：<内部名>_progress                              例 the_kin_progress / queen_progress / the_insatiable_progress
```
已确认内部名：`the_kin`（同族小队）、`vantom`（墨影幻灵）、`lagavulin_matriarch`（乐加维林族母）、
`soul_fysh`、`waterfall_giant`、`kaiser_crab`、`queen`、`the_insatiable`（无厌沙虫）、
`knowledge_demon`、`ceremonial_beast`、`test_subject`、`est_subject`。
**待查**：永世沙漏 ⇒ 在 `act3_a1/a2.bank` 里按 `doormaker` 扫（门扉缔造者 = Doormaker）。

### 2.3 音乐控制器 API（反编译实证）
```
NRunMusicController.PlayCustomMusic(string)     → _proxy.Call("update_music", customMusic)   // 传事件名
NRunMusicController.UpdateCustomTrack(string, float label) → _proxy.Call("update_custom_track", …)  // 切段
NRunMusicController.StopCustomMusic() / StopMusic()
private MusicProgressTrack GetTrack(RoomType)   // 按房间类型选曲，**不按遭遇** ⇒ 不能靠改它
```

## 3. 待做清单（**2026-12-24 收尾：全部已结案**）

| # | 项 | 状态 |
|---|---|---|
| 1 | 扫 `act3_*.bank` 找永世沙漏兜底曲 | ✅ 就是 `act3_boss_aeonglass`（v0.2.1575 复核） |
| 2 | 数 `the_insatiable` 的 progress 分段 | ✅ 量过：5 层；写 5 = 不写，写 **10** = 渐弱到静音（没有新乐句）。**没有遭遇在用这首** ⇒ 死映射 |
| 3 | 填 `BossBgm.FmodByEncounter` + 一代 ogg 只在 A3=② 才用 | ✅ 已填；ogg 已改为只在 A3 选 ② 时用 |
| 4 | 沙虫按玩家 HP% 驱动 progress | ❌ **作废**（用户 2026-10-28：二层全部统一用帝皇蟹） |
| 5 | 女王：炼药猎「瓶中精灵」后切二阶段 | ⚠ 写点保留但**实测是空写**（`queen_progress=2` 与不写逐点相同）；用户 2026-12-24：先留着 |
| 6 | 碎屑储：随回合切段 + 彗星对齐重音 | ✅ v0.2.1327–1330（分段 1/2/3 + 重音写在命中前 0.3 s，按实测提前量自适应） |
| 7 | 配置界面 A1/A2/A3 | ✅ 自己画（不依赖 BaseLib），A6 第三项（自制曲）也可勾 |

**§3 之后新增的、已经做完的**（2026-12-24 收尾那一批，详见 `HANDOVER-chef-darksoulcut-intent.md` §11）：
胜利音乐统一用原版共用的 Boss 战败 stinger（v0.2.1603）→ 自制曲三位改成各自的**自制胜利段**（v0.2.1604，
素材见本文 §11）→ 修「被战斗结束钩子掐掉」（v0.2.1605）→ 一层 6 只没 BGM（v0.2.1610，乐加维林族母那首
默认段静音）→ 同 6 只没胜利音乐（v0.2.1611，stinger 载体必须跟本场载着的那套 bank 同一套）。

## 4. 音乐对照表（A3 = 选项 1 时）

| 我们的 Boss | 曲目来源 |
|---|---|
| 愤怒战（一层铁甲） | 同族小队 `the_kin` |
| 碎屑储（一层储君） | 墨影幻灵 `vantom`（随回合切段 + 彗星对重音） |
| 奇巧猎（一层静默） | 乐加维林族母 `lagavulin_matriarch` |
| 灾厄骨（一层亡灵） | 灵魂异鱼 `soul_fysh` |
| 黑球机（一层故障） | 瀑布巨兽 `waterfall_giant` |
| 涂毒猎 / 灵魂骨 / 铸剑储 | 帝皇蟹 `kaiser_crab` |
| 物理机 / 放血战 | 无厌沙虫 `the_insatiable`（按玩家 HP% 驱动 progress） |
| 炼药猎 | 女王 `queen`（瓶中精灵后切二阶段） |
| 易伤战 | 女王 `queen`（一阶段） |
| 其余全部 | 永世沙漏（= 三层默认 Boss 音乐 或 Doormaker 曲） |

## 5. 开发/验证流程（照旧）

```
$env:DOTNET_ROOT="<repo>\tools\dotnet"
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -v q      # 必须 0 错误
# 改 DLL 就 +0.0.1：src\Hooks\Core\BuildInfo.cs 的 Tag 与 src\CharacterBosses.json 的 version 同时改
powershell -File tools\close_sts2.ps1 ; 拷贝 dll/json（+pck 若改了内容）到
  D:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\CharacterBosses\
powershell -File tools\launch_sts2.ps1 ; 看 %APPDATA%\SlayTheSpire2\logs\{mod_log.txt,godot.log}
```
- 改 C# 源码**不要**用 PowerShell 双引号拼多行（`\r\n` 会被吞进注释/字符串，之前因此坏过两次），用编辑工具；
- PCK 重建：`tools\art\pck_extras.txt` 两列必须是「`res://` 路径|<磁盘**绝对**路径>」，
  相对路径会被静默跳过（体积不变就是没打进去）；
- 打包：`.dist\CharacterBosses\` 放 dll/json/pck/安装说明.txt → `Compress-Archive` 成 `.dist\CharacterBosses-vX.zip`。

## 6. 其它挂着的（非 BGM，别忘了）

1. **放血战血量**应按「他作为第几幕 Boss」(`TierAct`) 算（控制台在一层打也应是 380），现在按玩家当前幕 ⇒ 230；
2. **放血战自伤不掉血**（血墙/御血术/突破/烙印）待查；
3. **奥斯提被上毒**（崩坠召唤两个召唤物的玩家反馈）：需 `mod_log` 里有没有「奥斯提不吃毒」判断走哪条路径；
4. **祭品抽牌**：`DrawBlockEntry` 那行为真后未见复验（若仍抽，改从手牌差集删除）；
5. 灵魂骨的「回合开始抽牌」归类已修（v0.2.117），待玩家复验。

## 7. ⚠ 段号（`<boss>_progress`）**逐曲不同，别互相照抄**（写于 v0.2.1302）

事故：v0.2.1211 给轰击储换仪式兽那首时，按女王 `queen_progress` 的「1 = 一阶段 / 2 = 二阶段」
照抄了一套段号 ⇒ 用户 2026-12-15 报「轰击储怎么一进战斗就开始放仪式兽 2 阶段的音乐了」——
因为仪式兽的 **1 就是二阶段**。

| 参数 | 语义（全部来自反编译的原版调用点） |
|---|---|
| `queen_progress` | **1** = 一阶段（`Queen.AfterAddedToRoom`）／**2** = 火炬头死后／**5** = 自己死亡 |
| `vantom_progress` | **1** = 常态（`PrepareMove`）／**2** = 蓄力（`InkyLanceMove`）／**3** = 肢解重击／**5** = `AfterDeath` —— ⚠ **写点在招式的哪个时刻**也逐招不同，见 §7.1 |
| `ceremonial_beast_progress` | **0** = 一阶段（原版**一阶段根本不下发**这个参数 ⇒ 用默认值 0）／**1** = 二阶段（`NCeremonialBeastBgVfx` 在 `IsInSecondPhase` 之后才写）／**5** = 死亡 |
| `waterfall_giant_progress` / `kaiser_crab_progress` / `the_kin_progress` / `soulfysh_progress` | 同上风格：战斗中 1→2，死亡 5 |

查证手段（以后别再猜）：
- `.tmp/bgm-param-labels.py` —— 用游戏自带 `fmodstudio.dll` 读 `FMOD_STUDIO_PARAMETER_DESCRIPTION`：
  这些参数都是**连续浮点 0~5、默认 0、没有 label**（不是量化参数；仪式兽那首第二个参数 `ringing` 是 0~1 的昏鸣音效开关）；
- 反编译写这个参数的原版类（`NCeremonialBeastBgVfx` / `Queen` / `Vantom`），看它**什么时候**写**几**；
- 实机 `mod_log.txt` 里我们的 `♪ 音乐调用 UpdateMusicParameter(...)` 那一行 ——
  能确认整场只有我们自己发了值（原版背景特效不在场就不会写 5）。

### 7.1 `vantom_progress` 的四个写点（写于 v0.2.1325，**v0.2.1326 订正**）

⚠ **v0.2.1325 那张表漏了一行**：它写「`InkBlotMove` 一个字节都不写」——错的。用户打完原版
（`act 1` + `fight VANTOM_BOSS`）后说「第一回合（墨点）似乎用的是 1 准备的音乐（很轻）」，
我重新逐行核对 `.tmp/Vantom.cs`（新脚本 `.tmp/vantom-writes.py` 把每个写点归到所属状态机），
原版 `InkBlotMove` **写 1**。正确的表：

| 原版招式 | 写哪个值 | 写在**什么时候** |
|---|---|---|
| `InkBlotMove`（墨点） | **1** | 攻击结算 + `Cmd.CustomScaledWait(1,1)` **之后**（招式后半，第 385 行） |
| `InkyLanceMove`（蓄力 / 魂之枪 ×2） | **2** | 攻击 `val3.GetResult()` **之后**（招式后半） |
| `DismemberMove`（重击 / 肢解） | **3** | 方法**第一行**（`TriggerAnim(ATTACK_HEAVY)` 之前） |
| `PrepareMove`（准备） | **1** | **最后一行**（`TriggerAnim(CHARGE_UP)` 之后） |
| `AfterDeath` | **5** | 死亡那一刻 |

⇒ 一个循环 = **1 → 2 → 3 → 1**（四个写点，1 写两次）。而且**开场谁都不写**：参数停在默认 **0**，
所以玩家第 1 回合听到的是 0（用户原话「第一回合很轻」），她第 1 回合（墨点）打完才写 1。

**实机日志实证**（用户 2026-12-16 那场 `fight VANTOM_BOSS`，第二场 23:06:43 起；玩家回合边界取自
`玩家回合开始钩子：开始` 那几行）：

| 时刻 | 谁写的 | 当时玩家在 |
|---|---|---|
| 23:06:51 | 1（她第 1 回合 墨点） | 回合 2 |
| 23:06:54 | 2（她第 2 回合 魂之枪） | 回合 3 |
| 23:07:07 | 3（她第 3 回合 肢解） | 回合 4 |
| 23:07:13 | 1（她第 4 回合 准备） | 回合 5 |
| 23:07:20 | 1（她第 5 回合 墨点，无变化） | 回合 6 |

⇒ 玩家每回合听到的段：**第 1 回合 0、第 2 回合 1、第 3 回合 2、第 4 回合 3、第 5 回合 1、第 6 回合 1、
第 7 回合 2、第 8 回合 3 …**（0 与 1 都属「很轻」那一段）。
⚠ 用户说「后面回合的墨点改用蓄力（2）的」——代码里每次墨点写的都是 1，所以那只能是**关卡音乐自身
切换有滞后**（FMOD 参数驱动的段落切换不是瞬时的，写 1 时若还在 2 / 3 段里，要等它自己的切点 / 淡出）；
我们唯一能控的就是**写点与写值**，所以照原版逐格对齐即可。

⇒ 碎屑储（`DebrisRegentScript`，5~8 回合循环，折返 `((turn-5)%4+4)%4+1`；**第 3 格 = 她唯一的彗星回合**）
的落点（v0.2.1326）：
- `BossBgm.OnBossTurnStart(turnNumber)` = **出牌循环前一行**（`PlayPlannedCardsCoreAsync` 里，
  `RainbowMimic.PlayPendingAsync` 之后、`foreach (var play in Plan.ToList())` 之前）→ **循环内第 3 回合发 3**；
- `BossBgm.OnBossTurnEnd(turnNumber)` = 回合收尾（`LastCompletedTurn = TurnNumber` 之前）→
  **循环内第 1 回合发 1 / 第 2 回合发 2 / 第 4 回合发 1**；
- 开场由 `PlayVanillaOther` 先写一次 1（原版是默认 0，同属「很轻」，但能清掉上一场残留的 3）。

历史教训（同一个 bug 改了四版）：
- v0.2.1323 写在 `PrepareTurn`（= 玩家回合开始）⇒ 提前一整回合；
- v0.2.1324 三个值全塞在她回合开始 ⇒ 2 / 1 早了她出牌那一整段（「半个回合」）；
- v0.2.1325 把 2 / 1 挪到回合收尾、3 留在回合开始 ⇒ 但**漏了墨点的 1**，而且 3 还是偏早
  （`PlayPlannedCards` 入口到真正出牌之间还隔着 `FireTurnStart` / 回能 / 抽牌 / 奥斯提收尾 / 彩虹机）；
- v0.2.1326 补上墨点的 1 ＋ 把 3 挪到出牌循环前一行 ⇒ 与原版逐格一致。

### 7.2 开场值**必须写 0**，不是 1（写于 v0.2.1327）

用户 2026-12-16 在 v0.2.1326 实机：「**第一回合怎么又肢解用长枪的音乐了，不应该是 1 吗**」→ 追问后
「**战斗一开始就是 2**」。根因就是 `PlayVanillaOther` 接管墨影幻灵那一首之后**写了 1**：

- 原版 `Vantom` **开场一个字节都不写**（`AfterAddedToRoom` 里没有 `UpdateMusicParameter`），
  参数停在 FMOD 的**默认值 0**（`.tmp/bgm-param-labels.out.txt`：`0~5` 连续浮点、`default=0`、无 label）；
- 用户听原版那场时亲口说的「第一回合很轻」⇒ **0 的听感就是「很轻」那一段**；
- 而**写 1 会被听成「长枪 / 蓄力」那一段** ⇒ 玩家一进战斗就听到"第二段"。

⚠ 这个根因同时解释了**更早**那句「似乎第一回合就开始放第二回合的音乐了」（v0.2.1324 反馈）——
那几版一直在调「回合对齐」，但最开始那一下写的就是错的值。

⇒ v0.2.1327 起：接管时写 **0**（顺带清掉上一场可能残留的值）。
⚠ **v0.2.1328 补一道保险**：接管那一帧 `PlayCustomMusic` 与 `SetParam(0)` 是同一帧发的，新音乐实例可能还没建起来 ⇒ 写空（这也是为什么早期几版「开场值」怎么写都不对）。所以 `BossBgm.OnPlayerTurnStart` 里再加一条：**玩家第 1 回合一开始**（`Hook.AfterPlayerTurnStart` 前缀，比战斗开始晚约 2 秒，实例肯定在了）**再写一次 0** ——原版这一回合就是默认 0，所以必然是对的，也是最后一次机会（她第 1 回合收尾就写 1）。

### 7.3 重音 3 的写点 = **彗星命中玩家那一刻**（v0.2.1329 定稿）

用户口径一路收紧，最后一句把方向定死了（2026-12-16）：
> 「**重音比彗星命中早一整个回合是何意味，肯定是要和彗星命中匹配啊**」

⇒ 实现：`src/Hooks/Patches/VantomCometAccentPatch.cs` —— 挂在**伤害真落地**的两个原版内部入口上，
前缀里调 `BossBgm.OnCometLanded(victim)` 写 `vantom_progress = 3`：
- `Creature.LoseHpInternal`（掉血 = 「命中数字」那一下）；
- `Creature.DamageBlockInternal`（伤害先吃格挡时走它 —— **全挡也算命中**，
  不然玩家把彗星全挡住就永远听不到重音）。

前置判据（缺一不可，防误触发）：
1. 这一场放的是墨影幻灵那首且我们接管了（`Active` + `IsVantomTrack`）；
2. `CharBossMonster.TurnExecuting != null`（**她正在执行自己这一手**）—— 玩家自己回合的自伤 / 中毒 /
   荆棘反伤一律不算；
3. `victim.Player != null`（打的是**真人玩家那一侧**）—— 她自己掉血 / 反伤不算；
4. 这一手是**循环内第 3 回合**（她的彗星回合）；
5. 同一回合只写一次（多人局彗星打多个玩家）。

⚠ 命中的伤害一点都没打出去（她被打断 / 牌没打出去）⇒ 命中钩子不触发；此时由 `OnBossTurnEnd`
（回合收尾）补一次 3（日志带 `⚠ …命中钩子没触发`），别让音乐停在 2 条。

锁死的写点表（v0.2.1329）：

| 值 | 什么时候写 | 在哪 |
|---|---|---|
| **0**（开场） | 接管那一刻 + **玩家第 1 回合**再补一次 | `PlayVanillaOther` / `BossBgm.OnPlayerTurnStart` |
| **1**（循环内第 1 回合，↔ 墨点） | 她这一手全部结算完之后 | `BossBgm.OnBossTurnEnd` |
| **2**（循环内第 2 回合，↔ 蓄力） | 同上 | `BossBgm.OnBossTurnEnd` |
| **3**（循环内第 3 回合，↔ 肢解/彗星） | **命中前 500ms**（= 她开始出牌后约 360ms，自适应） | `BossBgm.OnCometPlayStart` → `DelayedAccentAsync` |
| **1**（循环内第 4 回合，↔ 准备） | 她这一手全部结算完之后 | `OnBossTurnEnd` |

历史（同一个 bug 改了七版，别再绕）：
- v0.2.1323 写点 = `PrepareTurn`（玩家回合开始）⇒ 提前一整回合；
- v0.2.1324 三个值全塞她回合开始 ⇒ 2 / 1 早了她出牌那一整段（「错位半个」）；
- v0.2.1325 把 2 / 1 挪到回合收尾、3 留在她回合开始；
- v0.2.1326 补回循环内第 1 回合的 1、3 挪到出牌循环前 ⇒ 用户量出「重音比命中早约 0.5 秒」；
- v0.2.1327 / 1328 把 3 提前到「玩家回合开始抽牌时」（用户当时说「进肢解音乐偏晚」）⇒ 用户否掉
  （早了一整个回合）；**同时**把开场值 1 → 0（原版开场是默认 0，写 1 会被听成「长枪/蓄力」那段）；
- **v0.2.1329 定稿**：3 = 命中那一刻。

### 7.4 重音要**提前 300ms** 写（v0.2.1330）

两版实机一听就把时间轴钉死了：

| 版本 | 写点 | 用户听感 |
|---|---|---|
| v0.2.1326 | 她**开始出牌前** | 「重音过早了（约 **0.5s**）」 |
| v0.2.1329 | **掉血那一刻**（`LoseHpInternal` 前缀） | 「重音**晚了 0.3s 左右**」 |

⇒ 联立：**「开始出牌 → 掉血数字」= 800ms**；且「`UpdateMusicParameter` → 耳朵听到重音」本身还有约
**300ms** 的固有延迟（FMOD 段落切换）⇒ **重音要写在命中前 300ms（= 开始出牌后 500ms）**。

实现：
- `CharBossMonster` 出牌循环前调 `BossBgm.OnCometPlayStart(TurnNumber)`：记时间戳 +
  `_ = DelayedAccentAsync(turn, delayMs)`（`Task.Delay` 到点再写 3）；
- `delayMs = 实测提前量 − 300ms`，首次用 `CometLeadDefaultMs = 800`；
- **自适应**：每次命中（`VantomCometAccentPatch` ⇒ `OnCometLanded`）都把「开始出牌 → 命中」的真实毫秒数
  量下来喂给下一发（换动画速度 / 换机器自动跟上）。日志：
  `BGM：实测「碎屑储开始出牌 → 彗星命中」= NNNms（下一发按「命中前 300ms 写」排）`；
- 兜底不变：延迟写没赶上（这一手彗星没造成伤害 / 延迟被暂停拉长）⇒ 命中那一刻当场补写 3；
  命中钩子也不触发 ⇒ 回合收尾再补（`⚠ …命中钩子没触发`）。

**v0.2.1331 追加实测**（`CometAccentLeadMs` 300 → **500**）：

| 版本 | 真实写点 | 日志实测「出牌→命中」 | 用户听感 |
|---|---|---|---|
| v0.2.1329 | 命中那一刻 | （未量） | 晚 0.3s |
| v0.2.1330 | 命中前 360ms（默认 800−300，实测 860） | **860ms** | 晚约 0.2s |
| v0.2.1331 | 命中前 500ms | 860ms（下一发 860−500 = 出牌后 360ms） | 待听 |

⇒ 「`UpdateMusicParameter` → 耳朵听到重音」的固有延迟两版量出来是 **300ms / 560ms**（FMOD 段落切换
带抖动，不是常数）⇒ 取 **500ms** 是折中：偏早一点比偏晚一点好听（音乐先到、画面随后不算错拍）。
⚠ 这一条只能靠试听收敛；要再调只动 `BossBgm.CometAccentLeadMs` 一个常量。

## 8. 战斗房背景（v0.2.1332）

用户 2026-12-16：「把碎屑储的战斗房换为墨影幻灵的，把轰击储的战斗房换为仪式兽的，
并且让轰击储进二阶段时场景会像仪式兽进 2 阶段那样变化」。

### 8.1 背景怎么换（`Patches/EncounterBackgroundPatch.cs`）

原版挑战斗房的路（反编译 `EncounterModel`）：
- `GetBackgroundAssets(act, rng)`：`HasCustomBackground` 真 ⇒ `CreateBackgroundAssetsForCustom(rng)`
  = `new BackgroundAssets(base.Id.Entry.ToLowerInvariant(), rng)`；假 ⇒ `parentAct.GenerateBackgroundAssets(rng)`；
- `BackgroundAssets(title, rng)` 完全由 **title** 决定：
  - 分层：`res://scenes/backgrounds/<title>/layers`（`*_bg_NN_*` / `*_fg_*`）；
  - 场景：`res://scenes/backgrounds/<title>/<title>_background`。

⇒ 打 `EncounterModel.GetBackgroundAssets`（私有）**前缀**，把我们两个遭遇的 title 换掉：

| 我们的遭遇 | 借用的原版房间（title） |
|---|---|
| `REGENT_DEBRIS_BOSS_ENCOUNTER`（碎屑储） | `vantom_boss`（墨影幻灵） |
| `REGENT_BOMBARD_BOSS_ENCOUNTER`（轰击储） | `ceremonial_beast_boss`（仪式兽） |

- 两个目录都已在游戏 PCK 里确认存在（`res://scenes/backgrounds/vantom_boss/…`、
  `…/ceremonial_beast_boss/…`，含 `layers/` 与 `<title>_background.tscn`）。
- **为什么打 `GetBackgroundAssets` 而不是 `CreateBackgroundAssetsForCustom`**：它同时喂给
  `CreateBackground`（建房间）和 `GetAssetPaths`（预载）⇒ 一处两处都对，且预载与实际用的**是同一份**
  `BackgroundAssets`（同一组随机分层，脚本里有按 title 的静态缓存）。
- **为什么不改 `HasCustomBackground`**：一改，万一本补丁没挂上，原版就会去读
  `backgrounds/regent_debris_boss_encounter/…` 这个**不存在**的目录 ⇒ `BackgroundAssets` 直接抛异常、
  房间建不出来。现在没挂上只是「没换成背景」，最坏情况可接受。
- ⚠ 待观察：我们两个遭遇的 `GetCameraScaling()` 是 **0.80**（原版这两间是 **0.9**、offset 下 50）——
  拉得更远，背景图有可能露边/黑边。真露了可以给这两个遭遇单独把缩放调到 0.9（改 `ArenaScale` 那条路）。

### 8.2 轰击储二阶段：场景像原版仪式兽那样变（`Patches/BombardPhase2ScenePatch.cs`）

原版那间房（`ceremonial_beast_boss_background.tscn`）自带 `SpineSprite` + 挂在它下面的
`NCeremonialBeastBgVfx`（反编译 `.tmp/CeremonialBgVfx.cs`）：
- `_Ready`：把父节点（那具 Spine）**藏起来**；
- 每次 `CombatStateChanged` 跑 `UpdateVfxAndMusic`：
  - 场上**没有** `CeremonialBeast` ⇒ 写 `ceremonial_beast_progress=5` + `PlayFlowers()`；
  - 有但**没进二阶段**（`IsInSecondPhase == false`）⇒ 保持隐藏；
  - 进了二阶段 ⇒ **显示** + 按血量播：`HP > 33%` → `PlayGlow()`（`glow_spawn` → `glow_idle`）；
    `HP ≤ 33%` 且活着 → `PlaySkulls()`（`skulls_spawn` → `glow_and_skulls_idle`）；阵亡 → `PlayFlowers()`
    （`plants_spawn`）。

**为什么不能直接用**：它第一步 `FirstOrDefault(c => c.Monster is CeremonialBeast)` —— 轰击储是我们的储君
（`CharBossMonster`，`SpawnVariantKey == "REGENT_BOMBARD"`），永远走「没有仪式兽」那条：不显示骨架，
还会一直写 `ceremonial_beast_progress=5`（把音乐顶到死亡段落）。

⇒ 打 `NCeremonialBeastBgVfx.UpdateVfxAndMusic`（私有）**前缀**：
1. 场上有**原版**仪式兽 ⇒ 原样交给原版；
2. 场上有**我们的轰击储** ⇒ 接管：
   - 没醒（`BossOrbitalBombardPower.Awake == false`）⇒ 保持隐藏（同原版一阶段）；
   - 醒了 ⇒ 显示，并按血量播 `PlayGlow` / `PlaySkulls` / `PlayFlowers`（私有成员走反射）；
   - **不写** `ceremonial_beast_progress`（那个参数归 `Core.BossBgm` 独家管：接管写 0、醒来写 1、死亡写 5）；
3. 其余情况 ⇒ 原样交给原版。
另加 `RefreshNow()`：`BossOrbitalBombardPower` 两处唤醒点调它，在场景树里找那具
`NCeremonialBeastBgVfx` 直接喊它跑 `UpdateState(战斗状态)` —— 不依赖 `CombatStateChanged` 那一拍。

## 9. 根除骨《肃清》—— 我们的第二套自制 BGM（v0.2.1336 落地 / **v0.2.1337 衔接重做**）

用户 2026-12-17：「帮我做一下根除骨的音乐」。对象 = **第三幕 根除骨**
（`NECROBINDER_ERADICATE`，遭遇 `NECROBINDER_ERADICATE_BOSS_ENCOUNTER`）。
与神格观（`WatcherLayers*` in `BossBgm.cs`）、华丽猎（`Core/SlyBgm.cs`）**并列的第三套**：
单独一个文件 **`src/Hooks/Core/EradicateBgm.cs`**，两张轨叠着放。

### 9.1 两张轨的分工（用户口径）

| 轨 | 段数 | 每段长度 | 什么时候换 |
|---|---|---|---|
| **回合轨** `t1`~`t5` | 5 | 8 小节 = **1 008 000 帧** = 22.857 s | **玩家回合开始时**按 `CharBossMonster.TurnNumber` 换（该回合号在玩家回合 N 里 = N，`PrepareTurn` 里 `++`） |
| **声部轨** `l1`~`l4` | 4 | 4 小节 = **504 000 帧** = 11.429 s | **「预借时间」计数**变化时换（10~7 / 6~4 / 3~1 / 触发） |

两条轨都是 **84 BPM**（1 小节 = 126 000 帧 = 2.857 s），回合轨 8 小节正好 = 声部轨 4 小节的整数倍
⇒ 两条轨永远落在同一条小节网格上。

### 9.2 回合 → 段（与 `Core/NecrobinderAct3Script.cs` 的 `LoopFrom=5, LoopLength=3` 对齐）

| 她的回合 | 段 | 她这一手 | 音乐（用户口径） |
|---|---|---|---|
| 1、5、8、11…（`x`） | `t1` | 出手 + 易伤，伤害不高 | **克制**（大提琴「剔骨」主题） |
| 2、6、9、12…（`x+1`） | `t2` | 不打人 | **最小声**（像墨影幻灵第 4 回合） |
| 3 | `t3` | 出**根除** | **激昂、压迫**（十六分固定音型 D-D-E♭-D + 定音鼓 + 铜管） |
| 4 | `t4` | 紧接 3；**奥斯提牌** | 承接 3 并**更进一步**（同音型续走 + 奥斯提重脚步） |
| 7 | `t5` | 奥斯提 + 根除 | **3 + 4 融合再进一步**（最高音区 + 连击定音鼓） |

`TurnIndexOf`：`1→t1、2→t2、3→t3、4→t4、≥5` 取 `(turn-5)%3` ⇒ `0→t1、1→t2、2→t5`。
回合 1..12 的段序列：`t1 t2 t3 t4 t1 t2 t5 t1 t2 t5 t1 t2`。

### 9.3 ★★ 衔接（**v0.2.1337 照墨影幻灵重做**）

用户 2026-12-17：「**感觉回合间的衔接不够流畅。你要不去参考一下墨影幻灵的做法？**」

**原版怎么做**（`.recon/music-catalogue.txt`）：

```
STS2_A1_Boss_Vantom_A2_v4 / _A3_v4 / _A4_v5      ← 同一首曲子的几个「段」
STS2_A1_Boss_Vantom_Transit_A3-A4_Bar1_v5        ← 段间切换是**按小节**做的 transition：
… Transit_A3-A4_Bar3 / Bar4-6 / Bar7 / Bar8 / …      **Bar1 … Bar32 每个小节都有一个切点**
STS2_A1_Boss_Vantom_Transit_A3-A4_Bar32_v5
```

⇒ 原版**从头到尾不停、不重头放**：A2/A3/A4 是同一首曲子的不同编配（同拍速、同和声），
切段就是在**当前这个小节线上就地变形**。我们 v0.2.1336 那套是「停掉两条轨 → 单独放 2 秒
衔接 stinger → 新段从第 1 小节重起」，听着就是切歌 —— 已**整个推翻**。

现在的做法（六条保证，全部可验证）：

| # | 保证 | 落点 / 验证 |
|---|---|---|
| G1 | 同拍速、同小节 | 84 BPM、1 小节 = 126 000 帧 = 2.857 s（谱子 `BEAT`/`BAR`） |
| G2 | **五段共用同一个 8 小节和声骨架** | `_FRAME` = `Dm Dm Dm Dm ｜ B♭ B♭ Dm A`（原来各段一套，**全部作废**）；♭2 的刀口感改由十六分固定音型 D–D–E♭–D / 震音 B♭4 / 奥斯提低音 E♭2 提供 ⇒ `.tmp/ebone-clash-check.py` 实验证「五段逐小节相同」 |
| G3 | **相位对齐** | 新段从**旧段此刻的播放位置**起播（`CrossFadeTurnTo` 里的 `Play(pos mod 8 小节)`）⇒ 小节线一格不错、绝不重头开始 |
| G4 | **真交叉淡入淡出（等功率）** | 旧的 `TurnCrossSec = 0.60 s` 按 `cos(t·π/2)` 压下去再回收（`StepFadeOut`），新的同 0.60 s 按 `sin(t·π/2)` 推上来（`StepFadeIn`）⇒ **`g_out²+g_in² = 1`**，过渡段响度始终落在两段之间；声部 `LayerCrossSec = 0.45 s`、开场 `OpenFadeSec = 0.40 s` |
| G5 | **声部轨只用 D / E♭ / A 三个音级** | L1 `D A`、L2 `D A`、L3 `D E♭ A`、L4 `D E♭ A`（L3 原来那条**半音阶**上行的簇会爬到 F♯、压在主和弦的三音 F 上 ⇒ 已改成只在 {D,E♭,A} 里上行）⇒ 盖在骨架**每一小节**上都成立 |
| G6 | 换回合段时**不动声部轨** | 它本来就在同一条小节网格上 ⇒ 少一次重启、少一个接缝（v0.2.1336 是跟着一起从 0 起） |

**⚠ 交叉淡变必须是「等功率」不是「dB 线性」**（`.tmp/ebone-crossfade-sim.py` 离线仿真量出来的）：
第一版写的是 dB 线性（旧 0 dB → −80 dB、新 −20 dB → 0 dB），仿真实测过渡段中段会**掉到两段之下最多
−13.76 dB**（旧的已经压到 −40 dB、新的还只在 −10 dB）—— 耳朵听着就是「音乐忽然瘪一下」。
改成等功率曲线（`EqualPowerDb`，`cos`/`sin`）后同一张仿真表里 6 组 × 8 相位的最低凹坑 **+0.00 dB**
（响度始终落在两段之间）、峰值最高 −0.88 dBFS。同一张表还量出「两条轨同时在放」相加会到 **+0.49 dBFS**
⇒ `TurnDb 0 → −1`、`LayerDb −2 → −3`（相对关系不变，声部仍比回合轨低 2 dB），相加峰值降到 **−0.51 dBFS**。

**衔接素材 `tr_rise / tr_step / tr_settle` 整个删掉**（PCK 里也删了：13 份 PCM → **10 份**，27.4 MB）。
`EradicateBgm` 里被删掉的成员：`_rise/_step/_settle`、`TransitionFor`、`TransitionName`、
`_pendingTurn/_pendingStartUsec/_pendingLog`、`_inTransition`、`BeginTurnChange`、`StartTurnAtZero`、
`StartLayerAtZero`；新增 `CrossFadeTurnTo` / `StartTurn` / `StartLayer` / `StepFadeIn` / `BarOf` 与
按轨分开的淡入淡出字段（v0.2.1336 两条轨共用一个 `_fadeLenSec`）。

### 9.4 **衔接矩阵**（`.tmp/ebone-transition-matrix.py` 生成，逐条对账）

**A. 回合轨 —— 剧本里真正会发生的 6 组**

| 前 → 后 | 时机 |
|---|---|
| （静音）→ `t1` | 开场（0.40 s 淡入，声部 `l1` 同帧从第 1 小节起） |
| `t1` → `t2` | 第 2 回合（以及 6→7 之外的每一次 x → x+1） |
| `t2` → `t3` | 第 3 回合（进根除） |
| `t3` → `t4` | 第 4 回合（奥斯提牌，承接 3） |
| `t4` → `t1` | 第 5 回合（回 x） |
| `t2` → `t5` | 第 7 回合（根除 + 奥斯提） |
| `t5` → `t1` | 第 8 回合（回 x） |

其余 14 组「任意→任意」走的是**同一套机关** ⇒ 一样成立（万一剧本改了不用再动代码）。

**B. 声部轨 —— 12 组有序组合**（含跨档跳跃：一回合里花掉很多能量就会 `l1 → l3`）：
`l1→l2 / l1→l3 / l1→l4 / l2→l1 / l2→l3 / l2→l4 / l3→l1 / l3→l2 / l3→l4 / l4→l1 / l4→l2 / l4→l3`；
**同段 `l4→l4` = 再次触发「预借时间」⇒ 不换曲，只补一声 `acc.pcm` 重音**。

**C. 交叉**：回合轨 6 组 × 声部轨 12 组 = **72 种**；两条轨各有自己的 `AudioStreamPlayer`
与淡入淡出字段 ⇒ 同一帧撞上也互不干扰。

**D. 入场 / 退场**：静音→`t1`+`l1`（开场淡入）｜任意→静音（她死 / 战斗结束 / 遭遇变化 ⇒ `Stop`）｜
任意→重音（触发 ⇒ `acc.pcm` 叠在正在放的音乐之上，**音乐不动**）。

**E. 结论**：A/B/C/D 里每一组都靠 G1~G6 成立，**没有特例组合**。

### 9.5 声部由「预借时间」计数驱动 —— **不读玩家身上的 debuff**

用户明确要求：**不能靠玩家身上的「预借时间」debuff 判**（玩家自己也可能贴一层）。
判据取 `Powers/BorrowedTimeBossPower` 自己维护的两个静态量（v0.2.1336 新增）：

```csharp
internal static int MusicCountdown = 10;   // 状态栏图标上那个数（离触发最近的玩家的余量）
internal static int MusicThreshold = 10;   // 本局门槛（普通 10 / 恐惧 6）
```

`SyncIconAmount()`（图标数字的唯一写入点）与 `AfterApplied()` 里写这两个。映射按「占门槛的比例」：

```csharp
LayerIndexOf(countdown, threshold, triggered)
    triggered            → l4
    ≥ ceil(0.7 × 门槛)    → l1     // 普通 10~7 ／ 恐惧 6~5
    ≥ ceil(0.4 × 门槛)    → l2     // 普通 6~4  ／ 恐惧 4~3
    其余                  → l3     // 普通 3~1  ／ 恐惧 2~1
```

**触发**（`AfterCardPlayed` 的 `times > 0` 那支 ⇒ `EradicateBgm.OnBorrowedTimeTriggered`）：
① 弹 `acc.pcm` 一记重音；② 本回合**锁在 `l4`**（再触发只补一声重音、不换曲）；
③ 玩家回合结束（`CombatManager.AfterAllPlayersReadyToEndTurn` 前缀 ⇒ `OnPlayerTurnEnded`）**解锁**。

### 9.6 接线点（五处，缺一不可）

| 位置 | 干什么 |
|---|---|
| `Core/BossBgm.cs` `OnCombatStart`（华丽猎那段之后） | `EradicateBgm.Begin(encounterEntry)`：载 5+4+重音、`StopMusic()`、`PublishCustomClaim` |
| `Core/BossBgm.cs` `StopCustomLayers` | `EradicateBgm.Stop(reason + "（停《肃清》）")` |
| `Patches/BossFrameTickPatch.cs`（`SlyBgm.Tick` 后面） | `EradicateBgm.Tick(everyBoss)`：换段 / 换声部 / 淡入淡出 |
| `Patches/EndTurnButtonTracePatch.cs` | `PlayerTurnEndedForBgmPatch`（`AfterAllPlayersReadyToEndTurn` 前缀）→ 解锁触发声部 |
| `Powers/BorrowedTimeBossPower.cs` | `SyncIconAmount` / `AfterApplied` 写静态量；`AfterCardPlayed` 的 `times > 0` 那支调 `OnBorrowedTimeTriggered` |

### 9.7 素材（**10 份** PCM，共 27.4 MB，已进 `tools/art/pck_extras.txt`）

生成链（全部可重跑，`$env:PYTHONIOENCODING="utf-8"`）：

```
.tmp/acestep-ebone-score.py       # 谱子（84 BPM，D 小调 + ♭2；共用 _FRAME；5 回合段 + 4 声部段 + 重音）
  ↓  D:\AI\acestep\.venv\Scripts\python.exe
.tmp/acestep-ebone-render.py      # sf2 渲染 + 混音 + 每段响度阶梯（写到 D:\AI\acestep\out\ebone_sf2\）
  ↓
.tmp/acestep-ebone-assets.py      # 裁到精确帧数 + 5 ms 淡出 + 峰值 ≤ −1 dBFS → tools\art\audio\custom\eradicate\*.pcm
  ↓
.tmp/acestep-ebone-verify-pck.py     # 装机后逐字节对账（10 份 + 「三条衔接素材已从 pck 删除」）
.tmp/ebone-map-check.py              # 映射表自查（回合→段、计数→声部）
.tmp/ebone-clash-check.py            # 和声对账：五段骨架是否逐小节相同 + 撞音扫描
.tmp/ebone-transition-matrix.py      # 衔接矩阵（§9.4 那张表就是它打的）
.tmp/ebone-crossfade-sim.py          # 交叉淡变离线仿真：6 组 × 8 相位有没有凹坑 / 鼓包 / 削波
```

实测响度（RMS dB，v0.2.1337 重渲染后）：

| 段 | t1 | t2 | t3 | t4 | t5 | l1 | l2 | l3 | l4 | acc |
|---|---|---|---|---|---|---|---|---|---|---|
| RMS | −21.9 | **−28.9**（最轻） | −18.9 | −17.9 | **−16.4**（最响） | −31.7 | −29.2 | −26.7 | −23.7 | −18.1 |

峰值全部 ≤ −1 dBFS；`t1→t5`、`l1→l4` 都是单调加厚（用户要的「越来越有压迫感」）。

### 9.8 还差什么

1. **还没实机听过 v0.2.1337**（只做了构建 + 装机 + 素材/和声对账）。实机验：
   `act 3` → `fight NECROBINDER_ERADICATE_BOSS_ENCOUNTER`；日志认这几行：
   `BGM(根除骨)：《肃清》接管成功`、`她第 N 回合 ⇒ tX…（相位对齐的交叉淡入淡出 0.60 s：从第 K 小节就地过去；声部保持 lX 不重启）`、
   `声部 → lX（计数 a/b…；与回合轨对齐到 … s，交叉 0.45 s）`、`预借时间**触发**×N ⇒ 重音`。
2. 音量常量在 `EradicateBgm` 顶部：**`TurnDb = −1f` / `LayerDb = −3f`**（两条轨同时在放，各留 1 dB 余量）；
   交叉时长 `TurnCrossSec 0.60` / `LayerCrossSec 0.45` / `OpenFadeSec 0.40`；淡变曲线 `EqualPowerDb`
   （`cos`/`sin`，等功率）。改音量/时长之后跑一遍 `.tmp/ebone-crossfade-sim.py` 看还有没有凹坑与削波。
3. 要换旋律只改 `.tmp/acestep-ebone-score.py` 再跑三连脚本；要改**段长**得同时改
   `EradicateBgm.TurnLoopFrames` / `LayerLoopFrames` 与 `BEATS_BY`（保持 2:1 与同一 BPM）；
   **改和声骨架要五段一起改**（`_FRAME` 一处），否则 G2 不成立。

---

## 十、自制曲那三位（神格观《登神》/ 华丽猎《谢幕》/ 根除骨《肃清》）的**胜利音乐** —— v0.2.1570 → v0.2.1574

用户 2026-12-23：「有自制 bgm 的 boss 死亡后好像不会正常播放胜利 bgm，只是他们自己的 bgm 结束。修一下」
→ 试完根除骨又说：「自制音乐的 boss 战斗结束时还是没有正常放胜利音乐（我刚刚试了根除骨就是这样）」。

### 10.1 胜利音乐到底是什么（反编译）

* 没有单独的「胜利音乐」资源：它就是**本幕地图曲**在 `Progress = 7`（`MusicProgressTrack.CombatEnd`）那一段。
* `CombatManager.EndCombatInternal` 里：`turnState.IsInProgress = false` 在最前面，
  函数**最后一句**是 `NRunMusicController.Instance?.UpdateTrack();` → `GetTrack(CurrentRoom.RoomType)`：
  `if (roomType.IsCombatRoom() && !CombatManager.Instance.IsInProgress) return CombatEnd(7);`
  ⇒ 原版自己会在战斗结束时把 `Progress` 写成 7。
* `NRunMusicController.StopCustomMusic()` = `stop_music` + **`if (_currentTrack != null)`** `update_music(_currentTrack)` + `Progress = 7`。

### 10.2 为什么这三位没有

* 他们接管自制曲时调过 `NRunMusicController.StopMusic()` —— 它会把 `_currentTrack = null`
  并 **`UnloadActBanks()`（卸掉本幕音乐库）**。
* 于是战斗结束那一刻：`_currentTrack` 为空 ⇒ 原版那句 `UpdateTrack()` 只写了一个全局 `Progress=7`，
  **没有任何事件在响**（`stop_music` 之后就没起过），听感 = 他们自己的曲子一停就没了。
* v0.2.1570 补的那一串（`GiveVictoryMusicBack`，从 `BossHandUi.EndFight` 调）：
  `_currentTrack == null ⇒ UpdateMusic()`（重新载 bank + `update_music` + `Progress=0`）→
  `StopCustomMusic()`（`stop_music` + `update_music(_currentTrack)` + `Progress=7`）→ `UpdateTrack()`。
  **不够** —— 这一串全在**同一帧**里做完，等于「刚把银行载回来、刚起播，就写参数」，
  FMOD 会把这一帧写的参数吞掉（本文件 §9 / `Restore` 那段注释早就记过同一个坑）。
  普通 Boss 没这毛病：他们的 bank 一直载着、音乐一直在响，写 7 立刻生效。

### 10.3 v0.2.1574 的做法（`BossBgm.GiveVictoryMusicBack` + `VictoryCueReassertAsync`）

1. 同步那串照旧（`UpdateMusic` / `StopCustomMusic` / `UpdateTrack`）；
2. 之后**延迟 0.35 s、再 0.6 s** 各补写一次**全局** `Progress = 7`：
   `SetGlobalProgress` 反射调**私有** `NRunMusicController.UpdateTrack(string label, float trackIndex)`
   （= `_proxy.Call(update_global_parameter, "Progress", 7)`，就是原版 `UpdateTrack()` 内部那一步）；
   ⚠ **不能**调公开的 `UpdateTrack()` —— 它要按 `CurrentRoom.RoomType` + `IsInProgress` 推算，
   此刻（`BeforeRemovedFromRoom` 里）算出来可能是 `Elite/Boss(6)` 或 `Init(0)`，反而把 7 盖掉。
3. 延迟那次如果发现 `_currentTrack` 还是空，先补一次 `UpdateMusic()`；
4. 日志带诊断：`_currentTrack` / `战斗中=` / `房间=` / `游戏自己调 UpdateTrack 的次数`
   （`Patches.MusicTrace.UpdateTrackCalls`，在 `UpdateTrack` 前缀里、**频率限制之前**累加）。
5. 纯音频、`Task.Delay` 不带 `ConfigureAwait(false)`（续体回主线程，Godot 节点调用才合法）；
   只对 `_customLayerFight`（本场自制曲接管过）生效，别的 Boss 一个字节都不碰。

### 10.4 后续（**已不再是「还没有的」**）

* 这套「延迟补写 `Progress=7`」在 v0.2.1574/1575 之后就生效了（日志实机见过）。
* **v0.2.1604 起，自制曲那三位不再借墨影幻灵那一首**：改成放**各自的**自制胜利段 PCM
  （`tools\art\audio\custom\victory\{ascend,curtain,purge}.pcm`，见本文 §11）；
  v0.2.1605 修掉「刚起播就被 `BossHandUi.EndFight → StopCustomLayers` 掐掉」的 bug。
  实机日志（认这几行）：`BGM：… ⇒ 放**自制胜利段**：神格观《登神·荣光》（ascend.pcm，10.5 s…）`、
  `BGM：自制胜利段播放器开播 …`。

### 10.5 v0.2.1574 实测结果 + v0.2.1575 最终做法（用户 2026-12-23）

* 实机（22:49:44 / 22:49:45，根除骨）日志：
  `自制曲那一场结束…｜此刻 _currentTrack=event:/music/act3_a1_v1 战斗中=True 房间=Boss`、
  两次 `胜利段落补写 ⇒ Progress=7 已写`（`战斗中=False`）—— 参数**都写进去了**，用户仍然说
  「还是听不到胜利音乐」，并且描述**听到的是**「类似击败小怪背景音乐淡出的音乐」。
  ⇒ 本幕地图曲确实回来了、也确实切了 `CombatEnd(7)`，但那不是玩家心目中的「Boss 胜利音乐」。
* **真正的「胜利音乐」是 Boss 那首曲子的死亡段**：反编译原版 `Vantom.AfterDeath` 等写
  `<boss>_progress = 5`（本文件 §7 记的那一套）。我们自己的 FMOD 曲 Boss 早在 v0.2.209/1302 就这么做了
  （`PlayDeathSectionThenRestore`）；玩家在姆忍 / 嘉豪那场听到的「胜利音乐」就是那一声。
* 自制曲那三位放的是我们自己渲染的 PCM（`res://CharacterBosses/audio/custom/...`）——
  **没有 `*_progress` 参数可切** ⇒ `DeathParamOf(_playing)` 返回 null ⇒ 立刻还原 ⇒ 只剩「小怪淡出」。
* 用户拍板：「用嘉豪忍的胜利音乐就行（你看看是哪个原版音乐）」—— 查清是
  **墨影幻灵 `event:/music/act1_boss_vantom` 的死亡段（`vantom_progress = 5`）**
  （嘉豪那场放的就是这首最轻的一段，倒下时通用链路写 5）。
* v0.2.1575 实现：`BossBgm.TryPlayVantomVictorySting`（在 `PlayDeathSectionThenRestore` 里、
  「没有死亡段参数」那条之前）：`_customLayerFight` 为真时 → `StopCustomLayers` 停自制播放器 →
  `EventAvailable(act1_boss_vantom)`（三位都在第三幕 ⇒ 走「额外载 `act1_a1.bank`」，
  战后 `Restore` 把本幕 bank 载回来）→ `PlayCustomMusic(evt)` + `SetParam("vantom_progress", 5)` →
  `_playing = evt`、`_customLayerFight = false`（`GiveVictoryMusicBack` 不再插手，否则 `StopCustomMusic`
  会把刚起的死亡段掐掉）→ `ScheduleRestore(20s)` + `_deathPendingRestore`（玩家离开战斗房即还原）。
  `_playingEncounter` 不动 ⇒ `IsVantomTrack()` 仍为 false（碎屑储那套按回合切段不会跑到这一场）。
  v0.2.1574 的两次延迟 `Progress=7` 补写保留（写本幕地图音乐的 CombatEnd，用不上时无害）。

---

## 十一、三段「自制曲 Boss 的胜利音乐」（v0.2.1577 备料，用户 2026-12-23）

用户：「参考目前三首曲子原本的风格，以及原版 12 首胜利音效的共同特性，生成 3 段胜利音乐，给我听听」。

### 11.1 原版「胜利音效」到底是什么（量出来的共同特性）

原版给 Boss 收尾的 cue 就三条（同一个 `Progress = 5 / CombatEnd` 家族），
`STS2_Overgrowth_Boss_Defeat_Stinger_v2`(act1_a1) / `..._Defeat_Stinger_2_v2`(act3_a1) /
`STS2_A1_Boss_CeremonialBeast_WinStinger_v2`(act1_a2)。脚本 `.tmp\victory-analyze.py` 量的结果：

| 指标 | A1 Defeat | A3 Defeat_2 | 仪式兽 WinStinger |
|---|---|---|---|
| cue 长度 | 13.65 s | 13.65 s | 13.65 s |
| 有效发声 | ≈ 11.0 s（其余是自然衰减） | 同 | 同 |
| 峰值 | −0.4 dBFS @1.86 s | −0.2 dBFS @0.35 s | −0.5 dBFS @0.39 s |
| 整体 RMS | **−17.0 dBFS** | **−17.1 dBFS** | −18.5 dBFS |
| 速度估计 | 122 BPM | 122 BPM | （208，度量误差） |
| 调（chroma 第一） | **E 大调** 0.89 | **E 大调** 0.87 | **G 大调** 0.78 |
| 音色重心 | 1697 Hz | 1753 Hz | 1898 Hz |
| 包络形状 | 强 → 略退 → **第二次强** → 5 s 长衰减 | 同 | 同 |

⇒ 六条铁律：①≈11 s 发声 + 长衰减（不是循环段）②一上来就重击、峰值在前 2 秒、RMS ≈ −17 dBFS
③**大调收尾** ④两段起伏 ⑤亮音色（1.7~1.9 kHz）⑥速度沿用各曲自己的拍速。

### 11.2 谱面与渲染（`.tmp\acestep-victory-score.py` + `.tmp\acestep-victory-render.py`）

同一条 GeneralUser-GS 采样链（和《肃清》/《谢幕》同源）。三首各借**本曲的调、拍速、动机**，
但按原版惯例**收在关系大调**（这正是「胜利」的听感来源）：

| 段 | 曲 | 原曲 | 胜利段 | 引用动机 | 时长 |
|---|---|---|---|---|---|
| 《肃清·终》 | 根除骨 | D 小调 ♭2 · 84 BPM | **F 大调** | 剔骨主题 M 大调化 F5-E5-D5 / C5-B♭4-A4 / B♭4-A4-G4-F4 | 11.93 s |
| 《谢幕·安可》 | 华丽猎 | A 小调 · 80 BPM（暗黑） | **C 大调** | boss 动机 E4↑A4↓F4 → G4↑C5↓A4 + 拨弦「登台」琶音 | 12.50 s |
| 《登神·荣光》 | 神格观 | A 小调 · 96 BPM（合唱+战鼓+sub） | **C 大调**（皮卡第三度） | 神圣终止式 A-C-B → F→G→C 阿门终止 | 10.50 s |

渲染实测（对齐上表）：

| | 峰值 | RMS | 调（第一） | 重心 |
|---|---|---|---|---|
| victory_purge | −1.0 dBFS @0.01 s | −17.4 | F maj r=0.90 | 2273 Hz |
| victory_curtain | −1.0 dBFS @0.01 s | −17.5 | C maj r=0.87 | 2071 Hz |
| victory_ascend | −1.0 dBFS @0.01 s / 高潮 @7.5 s | −17.4 | C maj r=0.84 | 1618 Hz |

成品：`D:\AI\acestep\out\victory\{victory_purge,victory_curtain,victory_ascend,preview_all3}.wav`
（镜像 `.dist\victory-stings\`）。

**✅ v0.2.1604 已接进模组**（用户 2026-12-24：「目前有自己音乐的 3 个 boss 没有播放自己的自制的死亡音乐」）：
三首 WAV 转成裸 PCM（44.1 kHz 立体声 16 bit）放 `tools\art\audio\custom\victory\{ascend,curtain,purge}.pcm`，
由 `tools\art\pck_extras.txt` 打进 PCK（`res://CharacterBosses/audio/custom/victory/`），
`BossBgm.TryPlayCustomVictorySting` 按遭遇挑文件、用 `AudioStreamPlayer` 不循环播放；
v0.2.1605 修掉「刚起播就被战斗结束钩子掐掉」那个真凶。取不到文件时退回 v0.2.1575 的老路
（借 `act1_boss_vantom` + `vantom_progress=5`）。
