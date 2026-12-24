# STS2 原版 Boss 音乐抽取 + 神格观四段 BGM（2026-12-12）

> **一句话**：把原版 12 个 Boss 战的音乐**全部从游戏里解出来**（627 个 cue / 4.8 GB），
> 量化验证了「三层 Boss 共用一个动机」，然后用本地 ACE-Step 生成神格观四段 BGM
> （12 个文件，含两套完整四段）。

---

## 1. 音乐在哪里（抽取链路）

```
Steam 目录\SlayTheSpire2.pck          ← 2.06 GB Godot 资源包，音频全在里面
  res://banks/desktop/Master.bank     ← 菜单/UI
  res://banks/desktop/act1_a1.bank    ← 第一幕（Overgrowth）A 变体
  res://banks/desktop/act1_a2.bank
  res://banks/desktop/act1_b1.bank    ← 第一幕 B 变体（Underdocks）
  res://banks/desktop/act1_b2.bank
  res://banks/desktop/act2_a1.bank / act2_a2.bank
  res://banks/desktop/act3_a1.bank / act3_a2.bank
  res://banks/desktop/ambience.bank
```

用仓库现成的 Godot PCK 工具导出 bank：

```powershell
tools\godot\Godot_v4.5.1-stable_mono_win64_console.exe --headless --path tools\pck_builder `
  --script dump_pck_binary.gd -- "<pck>" copy res://banks/desktop/act3_a1.bank D:\AI\acestep\vanilla\banks\act3_a1.bank
```

## 2. 为什么不能「纯 Python 解码」——两个卡点

每个 `.bank` 是 RIFF/FEV 容器，里面**只有一个 FSB5**（`codec=15` = Vorbis），且 FSB5
**正好铺到文件末尾**（例如 act3_a1：`289504 + 60 + 22352 + 3988 + 32353344 = 文件大小`）。

1. **FSB5 里只有 Vorbis 的音频包，没有 identification / comment / setup 三个头**。
   setup 头（= 码本）只被一个 `crc32` 引用，而这个 crc 不在 `python-fsb5` 的
   `vorbis_headers` 大表里（全 bank 共用一个 crc，说明是同一个编码器配置）。
   ⇒ **纯 Python 解码不可能**，码本根本不在文件里。
2. **FMOD 低层 API 打不开 `.bank`**：`System::createSound` 回来 0 个 subsound。

解法：**把 FSB5 切片成独立的 `.fsb`，再让游戏自带的 `fmod.dll` 解码**（它才有码本）。

### 实测踩过的 API 坑（都在 `.tmp\acestep-fmod-extract.py` 的注释里）

| 做法 | 结果 |
|---|---|
| `createSound` 直接开 `.bank` | 0 subsound（Studio bank 不走低层解析） |
| 开模式 `CREATESAMPLE \| ACCURATETIME` | **rc=31 FMOD_ERR_UNSUPPORTED** |
| 开模式 `CREATESAMPLE \| NONBLOCKING` | ✅ 6~90 个 subsound |
| 非阻塞开完后不泵 `System::update()` | `getOpenState` **永远停在 LOADING** |
| `getLength(PCMBYTES)` / `(BYTES)` | **rc=68**，拿不到长度 |
| `getLength(PCM)` | 数值不对（压缩域计数） |
| `readData` | 读不出东西 |
| **`lock(offset, len)` 按 1 MB 步进** | ✅ 拿到解码后的 **float32** PCM |
| `FMOD_OPENSTATE_ERROR` | 是 **2**，不是 6 |

顺带：`FMOD_System_Create` 的第二个参数是 header 版本，本机接受 `0x00020300`（运行时 2.03.06）。

## 3. 12 个 Boss 的音乐结构（实测，非推测）

每幕正好 3 个 Boss。**曲目分段靠 cue 的组合方式**，分两大类：

| 幕 | Boss | 结构 | 关键 cue |
|---|---|---|---|
| A1 | 同族小队 The Kin | 恒定 | 136.5 s 主曲 + `_Drums` 打击层 |
| A1 | 墨影幻灵 Vantom | **参数驱动** | `A2/A3/A4`（35/68/65 s）+ `b1..b4`（35/35/73/71 s）+ **47 条 5~11 s 一次性重音**（`A_End_*`、`transit_b3-b4_BarN`） |
| A1 | 仪式兽 CeremonialBeast | **参数驱动（A1/B1/C1 三段）** | 各 76.5/76.5/81.9 s，另有 `_Ringing` 变体 |
| A1b | 瀑布巨兽 WaterfallGiant | **叠加层（6 层）** | `Layer1_base`…`Layer6` + `Layer_ChoirHigh` + `Layer_KO`，各 150.2 s |
| A1b | 灵魂异鱼 SoulFysh | 恒定（3 变体） | `v4_full` / `v4_intangible` / `v4_beckon` |
| A1b | 乐加维林族母 Lagavulin | 恒定 | 196.6 s `Main` + 65.5 s `Sleeping` |
| A2 | 帝皇蟹 KaiserCrab | **参数驱动（含方位）** | `phase1_left/right/centre`、`phase2_left/right`，各 182.9 s |
| A2 | 无厌沙虫 Insatiable | **叠加层（5 层）** | `Layer1`…`Layer5`，各 139.3 s |
| A2 | 知识恶魔 KnowledgeDemon | 叠加层 | `v2_CombatLayer` + `v4_SubLayer` |
| A3 | 女王 The Queen | **参数驱动（A1/B1 两段）** | 128.3 s / 131.1 s + 27 s Intro + 34 条过场 |
| A3 | 实验体 TestSubject | **参数驱动（A1/B1/C1 三段）** | 81.9 / 98.3 / 87.4 s |
| A3 | 永世沙漏 AeonGlass | 恒定 | 196.6 s `v1_Loop` + 8.2 s Intro |

> **和用户口述的一处出入**：您说「帝皇蟹是全程不变的」，但 cue 表里它明确有
> `phase1_*` 与 `phase2_*` 两套（还有 left/right/centre 三个方位版），所以它是**参数驱动**的。
> 真正全程恒定的四个是：同族、灵魂异鱼、乐加维林族母、永世沙漏。

### 实测 BPM / 调性（前 90 s）

| Boss 段落 | BPM | 调性 | 低音(<200Hz)占比 |
|---|---|---|---|
| 女王 A1 | 95.7 | **A minor** (0.89) | 43% |
| 女王 B1 | 92.3 | C minor | 53% |
| 实验体 A1/B1/C1 | 107.7 | B minor | 40~45% |
| 永世沙漏 Loop | 86.1 | **A minor** (0.79) | 55% |
| 墨影幻灵 b1/b2/A2/A3 | 92.3 | E minor | 62~82% |
| 墨影幻灵 b3（重音段） | 184.6 | A minor | 56% |
| 无厌沙虫 Layer1 | 83.4 | D minor | **78%**（五层里最沉） |
| 无厌沙虫 Layer3/5 | 83.4 | — | 6% / 4% |
| 帝皇蟹 phase1 → phase2 | 184.6 → 63.0 | E major → E minor | 33% → 44% |

## 4. 「三层 Boss 复用同一个动机」——量化确认

单纯 chroma 相关会被调性差掩盖，所以做了**允许移调**的匹配（取 12 个循环移位里的最大相关）：

| 对比 | 最佳相关 | 移调 |
|---|---|---|
| 女王 A1 vs 永世沙漏 | **0.985** | +0 |
| 女王 B1 vs 实验体 A1/B1/C1 | 0.977 / 0.974 / 0.979 | +1 |
| 女王 A1 vs 实验体 A1 | 0.970 | +3 |
| 实验体 A1 vs 永世沙漏 | 0.960 | +3 |
| 实验体 A1 vs B1 vs C1 | 0.995 / 0.988 | +0 |

⇒ **三层三个 Boss 的音高内容在「允许移调」下几乎完全一致（0.956~0.995）**，
您听到的「共用动机」是真的。女王 A1 与永世沙漏甚至**原调就是同一个**（A minor，移调 0）。

## 5. 神格观四段 BGM 怎么做出来的

- **继承动机靠 audio2audio**，不是靠文字猜风格：把原版 A 小调曲子切成 110 s 参考音频，
  用 `audio2audio_enable=True, ref_audio_input=…, ref_audio_strength=…` 条件生成。
- **关键坑：开 audio2audio 后 `audio_duration` 被忽略，输出长度 = 参考音频长度。**
  第一版参考是 30 s ⇒ 12 段全长 30 s。改成 110 s 参考才拿到 1:50 的成品。
- 生成的 chroma 与参考的相关 = **0.92~0.97**（移调 0），说明动机确实带过来了。
- 8 GB 卡：bf16 + `cpu_offload` + `overlapped_decode`，110 s 成品峰值显存 **6.3~6.5 GB**。
- 统一后处理：48 kHz → **44.1 kHz**（规格要求）、RMS 统一到 −16 dBFS、峰值上限 −1 dBFS。

### 两套完整四段

| 套 | 说明 | 一致性 |
|---|---|---|
| **`v0_locked`** | 四段全部用**同一条**参考（永世沙漏）+ strength 0.70 | ✅ **四段都是 A major / 84.7 BPM**，动机 0.961~0.973 |
| `v1_motiv` | 逐段单独生成（strength 0.45~0.55） | ❌ 调性漂移：D major / A major / D minor / A major |

> **为什么会有第二套**：ACE-Step 跨多次生成**不锁调**。先试过「生成后整体移调到同一主音」，
> 但 Krumhansl 调性检测在这类调式管弦乐上会反复横跳（同一段移调 −5 后仍被判成同一个调），
> 移调补偿不可靠 ⇒ 删掉了那个产物，改成**重新生成一套强锁参考的 `v0_locked`**。
> 结论：要让四段能按小节交叉淡化，必须像 `v0_locked` 这样**同参考、强锁定**地一次性生成。

## 6. 产物位置

| 内容 | 路径 | 规模 |
|---|---|---|
| 原版全量 cue | `D:\AI\acestep\vanilla\wav\` | 627 个 wav / 4.8 GB + `manifest.tsv` |
| **12 个 Boss 的曲子（整理好，可直接听）** | `D:\AI\acestep\vanilla\boss_music\` | **48 个 wav / 1.0 GB** |
| 神格观四段（48 kHz 原始） | `D:\AI\acestep\out\watcher_divinity\*.wav` | 12 个 |
| **神格观四段（44.1 kHz 归一，交付用）** | `D:\AI\acestep\out\watcher_divinity\normalized\` | 12 个 + 2 条 demo reel |
| demo reel（四段串起来听升降级） | `…\normalized\REEL_v0_locked.wav`（438 s） | 交叉淡化 0.8 s |

### 复现脚本（全部在 `.tmp\`）

| 脚本 | 作用 |
|---|---|
| `acestep-fmod-extract.py` | 切 FSB5 + 驱动 fmod.dll 出 wav（含全部踩坑注释） |
| `acestep-boss-inventory.py` | 从 manifest 生成 12 Boss 结构清单 |
| `acestep-analyze-vanilla.py` | BPM / 调性 / 亮度 / 低音占比 / chroma |
| `acestep-motiv-and-refs.py` | 移调无关的动机匹配 + 切参考音频 |
| `acestep-refs-long.py` | 切 110 s 参考（**必须够长**，见 §5） |
| `acestep-watcher-gen.py` | 四段生成（job 表 + prompt 都在里面） |
| `acestep-postprocess.py` | 重采样 / 响度归一 / 测量 / 拼 reel |
| `acestep-keylock.py` | 移调对齐（**已验证不可靠，留作记录**） |

## 7. 还没做（等定稿）

- [ ] 选一套四段 → 写进 `BossBgm.cs` 的段落表（真言 0-3 / 4-6 / 7-9 / 神格）
- [ ] 素材进 `tools\art\audio\custom\watcher\` + 同步 `make-extras.ps1`
- [ ] 实机验证按小节对齐的交叉淡化（`mod_log` 打分段日志）
- [x] 乐加维林族母那首「全程恒定」的曲子要不要也给我们的 Boss 用 —— **2026-12-17（v0.2.1260）已用**：
      一层六只 Boss（灾厄骨 / 血肉骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观）走 `act1_b_boss_lagavulin_matriarch`，
      三层储君 / 观者六只走 `act3_boss_aeonglass`（永世沙漏）。

---

## 8. **权威表：12 首原版 Boss 曲的 `event:/…` 全名 + 所在 bank**（2026-12-17，v0.2.1260 新增）

### 怎么查出来的（这才是「事件在哪个 bank」的唯一权威依据）

**不要再用「加载 bank 试一下」去问**（`NRunMusicController._proxy` 的 `load_act_bank(bank, 事件)` 会真的去载
bank；本幕那一份已经载着 ⇒ FMOD 拒收 ⇒ `music bank failed to load: res://banks/desktop/act1_a1.bank`，
并且把本幕自己的 bank 顶掉 ⇒ 战后 `cannot find music path: event:/music/act1_a1_v1`、整张地图没音乐。
这就是 v0.2.1259 那起事故的真因）。

正确的做法：用**游戏自带的 `fmodstudio.dll`**（FMOD Studio Core API）直接问 FMOD ——
先载 `Master.strings.bank`（事件名表），再逐个载 `res://banks/desktop/*.bank`，然后
`FMOD_Studio_Bank_GetEventCount` / `Bank_GetEventList` / `EventDescription_GetPath`。
脚本：**`.tmp\acestep-bank-events.py`**（要 `os.add_dll_directory(游戏目录)`；`FMOD_Studio_System_Create`
的 header 版本用 `0x00020300`；`Initialize` 的 maxchannels 传 0 即可，只查图不出声）。

### 12 首 Boss 曲（事件全名取自各 `*Boss.cs` 的 `CustomBgm`，bank 取自上面那次枚举）

| 幕 | 曲目（`event:/music/…`） | 所在 bank | 原版遭遇类 | 事件名出处 |
|---|---|---|---|---|
| A1 | `act1_boss_the_kin` | `act1_a1.bank` + `act1_a2.bank` | `TheKinBoss` | `CustomBgm` |
| A1 | `act1_boss_vantom` | `act1_a1.bank` + `act1_a2.bank` | `VantomBoss` | `CustomBgm` |
| A1 | `act1_boss_ceremonial_beast` | `act1_a1.bank` + `act1_a2.bank` | `CeremonialBeastBoss` | `CustomBgm` |
| A1b | `act1_b_boss_waterfall_giant` | `act1_b1.bank` + `act1_b2.bank` | `WaterfallGiantBoss` | `CustomBgm` |
| A1b | `act1_b_boss_soul_fysh` | `act1_b1.bank` + `act1_b2.bank` | `SoulFyshBoss` | `CustomBgm` |
| A1b | **`act1_b_boss_lagavulin_matriarch`** | **`act1_b1.bank` + `act1_b2.bank`** | `LagavulinMatriarchBoss`（`CustomBgm` 就是它，v0.2.1575 复核） | `CustomBgm` |
| A2 | `act2_boss_kaiser_crab` | `act2_a1.bank` + `act2_a2.bank` | `KaiserCrabBoss` | `CustomBgm` |
| A2 | `act2_boss_the_insatiable` | `act2_a1.bank` + `act2_a2.bank` | `TheInsatiableBoss` | `CustomBgm` |
| A2 | `act2_boss_knowledge_demon` | `act2_a1.bank` + `act2_a2.bank` | `KnowledgeDemonBoss` | `CustomBgm` |
| A3 | `act3_boss_queen` | `act3_a1.bank` + `act3_a2.bank` | `QueenBoss` | `CustomBgm` |
| A3 | `act3_boss_test_subject` | `act3_a1.bank` + `act3_a2.bank` | `TestSubjectBoss` | `CustomBgm` |
| A3 | **`act3_boss_aeonglass`** | **`act3_a1.bank` + `act3_a2.bank`** | `AeonglassBoss`（`CustomBgm` 就是它，v0.2.1575 复核） | `CustomBgm` |

> **★ v0.2.1575 复核（用户 2026-12-23：「原版每个 boss 都有独属于自己的胜利音乐吗？」）**：
> **12 个原版 Boss 遭遇全都 override 了 `EncounterModel.CustomBgm`**（上面那张表里
> 「没写 `CustomBgm`」「`CustomBgm` 写的是 queen」两条**是错的**，已改）。
> 而且**每个 Boss 都有一个只属于自己的 `*_progress` 参数**，死亡时把自己那个写成 **5** = 它自己的
> 胜利/死亡段（反编译出处）：
>
> | Boss | 进度参数 | 写 5 的位置 |
> |---|---|---|
> | 同族小队 `TheKin` | `the_kin_progress` | 不在 Monster 类（`TheKin` 里没有）⇒ 特效/脚本侧 |
> | 墨影幻灵 `Vantom` | `vantom_progress` | `Vantom`（1 / 2 / 3 / **5**） |
> | 仪式兽 `CeremonialBeast` | `ceremonial_beast_progress` | 不在 Monster 类 ⇒ 特效侧 |
> | 瀑布巨兽 `WaterfallGiant` | `waterfall_giant_progress` | `WaterfallGiant`（1 / 2 / **5**） |
> | 灵魂异鱼 `SoulFysh` | `soulfysh_progress` | `SoulFysh`（1 / 2 / **5**；**没有下划线**） |
> | 乐加维林族母 `LagavulinMatriarch` | `lagavulin_progress` | `LagavulinMatriarch`（只写 **5**） |
> | 帝皇蟹 `KaiserCrab` | `kaiser_crab_progress` | 不在 Monster 类 ⇒ 特效侧 |
> | 无厌沙虫 `TheInsatiable` | `insatiable_progress` | `TheInsatiable.TheInsatiableTrackName`（外部写） |
> | 知识恶魔 `KnowledgeDemon` | `knowledge_demon_progress` | `KnowledgeDemon`（1 / 2 / **5**） |
> | 女王 `Queen` | `queen_progress` | `Queen`（1 / 2 / **5**） |
> | 实验体 `TestSubject` | `test_subject_progress` | `TestSubject`（1 / 2 / **5**） |
> | 永世沙漏 `Aeonglass` | `aeonglass_progress` | `Aeonglass`（1 / **5**） |
>
> ⇒ **「胜利音乐」= Boss 自己那首曲子的 `*_progress = 5` 段**，没有一支共用的胜利曲。
> 自制曲那三位放的是我们自己渲染的 PCM（没有参数可切）⇒ 只能借一段：
> v0.2.1575 借的是嘉豪忍那场的墨影幻灵（`act1_boss_vantom` + `vantom_progress = 5`）。

地图曲（不是 Boss 曲，但同一个 bank 家族，`ActModel.BgMusicOptions` / `MusicBankPaths`）：

| 幕（ActModel） | 地图曲 | 该幕 `MusicBankPaths` |
|---|---|---|
| `Overgrowth` | `act1_a1_v1` / `act1_a2_v2` | `act1_a1.bank`、`act1_a2.bank` |
| `Underdocks` | `act1_b1_v1` | `act1_b1.bank` |
| `Hive` | `act2_a1_v2` / `act2_a2_v2` | `act2_a1.bank`、`act2_a2.bank` |
| `Glory` | `act3_a1_v1` / `act3_a2_v1` | `act3_a1.bank`、`act3_a2.bank` |
| （菜单） | `menu/menu_1` / `menu_update` | `Master.bank` |

### 两条要记住的结论（v0.2.1259 就是在这两点上翻车的）

1. ~~「原版没写 `CustomBgm`」≠「事件不存在」~~ —— **这条的举例是错的（v0.2.1575 复核）**：
   `LagavulinMatriarchBoss` **写了** `CustomBgm => "event:/music/act1_b_boss_lagavulin_matriarch"`，
   `AeonglassBoss` 写的是 `"event:/music/act3_boss_aeonglass"`（**不是** queen 那首）。
   12 个原版 Boss 遭遇全都 override 了 `CustomBgm`。结论仍然成立的部分是：
   「某个事件有没有被原版用过」和「它在不在 bank 里」是两件事，查 bank 要按静态表 + `.tmp/acestep-bank-events.py`。
   抽取产物里的 cue：`manifest.tsv`：LagavulinMatriarch `Main_v1` 196.61 s / `Sleeping_v1` 65.54 s /
   `Transit_v1` 8.19 s；Glory `AeonGlass_v1_Loop` 196.61 s / `v3_Intro` 8.19 s。
2. **同一幕的两份 bank（a1/a2、b1/b2）含同样的 Boss 事件**，所以「事件落在本幕 `MusicBankPaths` 那一套里」
   ⇒ 直接可用、**一个 `load_act_bank` 调用都不用发**（第二幕、第三幕、第一幕 a 套、Underdocks 的 b 套全属此类）。
   唯一的例外是「**Overgrowth 地图（a 套）+ 第一幕 b 套事件**」：`act1_b_boss_waterfall_giant` /
   `_soul_fysh` / `_lagavulin_matriarch` 必须额外载 `act1_b1.bank` 一次（战后要把本幕 bank 载回来）。

### ★★★ v0.2.1610 新结论：`act1_b_boss_lagavulin_matriarch` 的**默认段是静音的**

用户 2026-12-24：「我打血肉骨怎么没 bgm？」—— 我们放的就是这首，事件确实在响，但**几乎听不见**。

离线实测（离线渲染 + RMS，脚本 `.tmp/audit-default-param-rms.py` / `.tmp/probe-lagavulin-params.py`）：

| `lagavulin_progress` | 逐秒 RMS | 结论 |
|---|---|---|
| 不写（默认 0） | 0.001~0.004（连测 80 秒） | 约 −54 dB ＝**听不见**（「沉睡」那一段，对应 cue `…_Sleeping_v1` 65.54 s） |
| **1** | 0.03~0.13，40 秒持续 | **正曲**（对应 `…_Main_v1` 196.61 s） |
| 2 / 3 / 4 / 5 | 与默认 0 逐段相同 | 无变化 |

⇒ 原版 `LagavulinMatriarch` 只在死亡时写 5（而且 5 在这首上等于不写），**从不写 1** ——
因为原版那场战斗本来就是「睡着的乐加维林」，一进来放的就是沉睡段。
我们把这首借给**第一幕 6 只 Boss**（灾厄骨 / 血肉骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观），
谁都不写参数 ⇒ 全场停在沉睡段。
**修法（v0.2.1610）**：接管那一刻就写 `lagavulin_progress = 1`，玩家第 1 回合开始再补写一次
（`BossBgm.IsLagavulinTrack`）。死亡照旧走「共用战败 stinger」（这首没有可听的死亡段）。

同一批还量了本模组会用到的另外 8 首原版 Boss 曲的**默认段**，都正常出声：
`the_kin` 0.10 / `vantom` 0.05 / `ceremonial_beast` 0.10 / `waterfall_giant` 0.10 /
`soul_fysh` 0.12 / `kaiser_crab` 0.09 / `queen` 0.03 / `aeonglass` 0.11。
⇒ **只有乐加维林族母这一首**是「不写参数就没声音」的，别的不要照抄这个修法。

### §13 胜利段的载体必须和「这一场实际载着的那套 bank」同一套（v0.2.1611）

同一批还查到第二个坑：**第一幕 6 只 Boss（灾厄骨 / 血肉骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观）
打赢后没有胜利音乐**。原因不是 stinger 逻辑，而是**载体挑错了 bank**：

- 这 6 只的曲子属于第一幕 **b 套**（`act1_b1.bank` / `act1_b2.bank`），Overgrowth 地图本该载 **a 套**
  ⇒ 我们为了让它们出声把 `act1_b1.bank` 载了进来，**本幕 a 套被顶掉**；
- 死亡时（写 5 无效 ⇒ 走共用 stinger）载体选的是 a 套的 `event:/music/act1_boss_the_kin`
  ⇒ `godot.log`：`cannot find music path: event:/music/act1_boss_the_kin` +
  `missing music track: event:/music/act1_boss_the_kin` ⇒ **静音**。
- 修法：按 `_playing` 判断这一场载的是哪一套；b 套的场次改用同属 b 套、写 5 同样是那条共用
  stinger 的「瀑布巨兽」（`act1_b_boss_waterfall_giant` + `waterfall_giant_progress=5`），
  并且**不再调 `load_act_bank`**（那一场已经载着，重复载会重演 v0.2.1259 的事故）。
- 顺带核对：黑球机（瀑布巨兽曲）与落「第一幕默认曲」的两只（电球机 / 打击战）走的是
  `HasOwnDeathSection == true` 那条（自己写 5 就是共用 stinger），不受影响；
  三层 12 只（女王曲）用的是三层的 `aeonglass` 载体，本来就在本幕 bank 里，也不受影响。
- ⇒ **受影响的正好是那 6 只**。

### §14 还开着的两个「听着像没变化」的口子（未改）

| 曲目 | 写什么 | 实测 |
|---|---|---|
| `act1_boss_ceremonial_beast`（轰击储二阶段） | `ceremonial_beast_progress=1` | 写下去后音乐响约 4~5 秒 ⇒ **静音约 4 秒** ⇒ 才回来；每帧反复写、每 0.5 秒写，结果都一样（`.tmp/probe-ceremonial-repeat.py`）。原版 `NCeremonialBeastBgVfx` 也是每帧写，机制相同 ⇒ 暂按原样保留 |
| `act3_boss_queen`（炼药猎二阶段） | `queen_progress=2` | 与**不写**逐点相同（0.033 vs 0.033）⇒ 二阶段听不出变化；`queen_progress=1` 才与默认（0）不同（0.063）⇒ 用户 2026-12-24 说这个开关先留着 |

另外 `godot.log` 里有一条原版资源缺失（与我们无关）：
`cannot find sfx path: event:/sfx/enemy/enemy_attacks/necrobinder_boss/necrobinder_boss_die`
（亡灵契约师 Boss 的死亡音效在这个游戏版本里找不到）。

