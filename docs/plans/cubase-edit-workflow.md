# 在 Cubase 里编辑神格观 BGM（导出 / 导入 / 回灌）

> # ⚠️ 时效声明（2026-12-13 晚 → **v0.2.1230** 起）
>
> **当前装机版本 = 4/4、92 BPM、主旋律是用户在 Cubase 里改的那一版（19 小节）：**
> * **S1~S3 = 19 小节** = 76 个四分音符 = **49.5652 s** = **2 185 826 帧**（`seg1~3.pcm` 各 8 743 304 B）
> * **S4（神格）= 25 小节** = 100 个四分音符 = **65.2174 s** = **2 876 087 帧**（`seg4.pcm` 11 504 348 B）
> * 要编辑的文件是 `docs\score\mv18_S1..S4.mid / .musicxml`（+ `mv18_ALL.mid`、`mv18_S1_leadonly.*`），
>   文件清单见 **`docs\score\README.md`**；生成脚本 `.tmp\acestep-multivoice-export.py`，
>   谱面数据源 `.tmp\acestep-multivoice.py`（`BARS = 19` / `S4_BARS = 25` / `LEAD` 55 个音）。
> * 上一代（`mv_*` / 16 小节 / 1 840 696 帧）**保留着**，回滚时用 `.tmp\acestep-mv-selfcheck.py`。
>
> **本文件下面全部正文写的是已废弃的「9/8、28 小节、3 681 392 帧」那一代**
> （`watcher_*`、`.tmp\acestep-score9.py`），仅作历史记录保留，正文一字未改。
> 那一代的文件已移到 `docs\score\_old-28bars-9slash8\`，**不要按它的小节数/拍号改谱**。

## 0. 先回答那个问题：「一定要是 16 小节吗？」——**不是**

| 段 | 能不能不等长 | 为什么 |
|---|---|---|
| **S1~S3**（真言 0~3 / 4~6 / 7~9） | **必须三者等长** | 它们之间是「**切段不切位置**」的硬切：换段时 `PlayWatcherSegment(band, WatcherPosition())` 把**同一播放位置**带到下一段。只有等长，主旋律才能在同一时间轴上无缝续接。 |
| **S4**（神格） | **可以不等长** | 进神格是「衔接 → **第四段从头（pos = 0.0）** 开始放」（`StartSegmentWithFade(3, 0.0, now)`），不存在「继承前三段位置」这回事。 |

所以「16 小节」从来不是硬约束，**真正的硬约束只有两条**：

1. S1~S3 三者小节数相同；
2. 谱子的小节数、`seg*.pcm` 的裁剪帧数、`BossBgm.cs` 的循环帧常量**三处一起改**。

v0.2.1230 为此把 C# 改了：`LoadWatcherPcm` 增加 `int loopFrames` 形参，四段各自传自己的帧数设 `LoopEnd`
（以前四段共用一个 `WatcherLoopFrames` ⇒ 总有一段的循环点会错位）。常量现在是
`WatcherBandLoopFrames`（前三段共用）/ `WatcherDivinityLoopFrames`（S4），并夹到数据实际帧数以内。

**帧数换算式**（92 BPM、44100 Hz、4 拍一小节）：

```
帧数 = round(小节数 × 4 × 60 / 92 × 44100)
```

| 小节数 | 四分音符 | 时长 | 帧数 | PCM 字节（×4） |
|---|---|---|---|---|
| 16（上一代） | 64 | 41.7391 s | 1 840 696 | 7 362 784 |
| 18 | 72 | 46.9565 s | 2 070 783 | 8 283 132 |
| **19（现行 S1~S3）** | **76** | **49.5652 s** | **2 185 826** | **8 743 304** |
| 24 | 96 | 62.6087 s | 2 761 043 | 11 044 172 |
| **25（现行 S4）** | **100** | **65.2174 s** | **2 876 087** | **11 504 348** |

## 0.1 用户的 `.cpr` 怎么读（留给下一次）

`D:\神格观\Auto Saves\mv_S1_leadonly.cpr` 是 **Cubase 15 的私有工程格式**：文件头是 `RIF2`，
里面**没有标准 MIDI 的 `MTrk` 块**（`MThd`/`MTrk` 各 0 次命中），所以不能当 MIDI 读。
但它的 chunk 结构是可解的（`NUNDROOT` → `ROOT` → `PArrangement` → `MTrackList` → `MMidiPart` →
`MMidiEvent`/`MMidiNote`），这次就是这么解出 55 个音的：

- 工程里只有**一条 MIDI 轨**，名字 `#Lead Horn (GM60) - S1 lead only`（= 从 `mv_S1_leadonly.mid` 改出来的）；
- 480 tpq、4/4（`MTimeSignatureEvent` 的 Numerator/Denominator = 4/4，Start = 0）；
- **part 长度字段 = 36480 ticks = 19 小节**（`MMidiPartEvent` 里那个 double）；
- 每个音 = 一条记录：`GLFX/Pler/TDRH/VffO/adcn` 五个 item + `0x90` 状态字节 + 8 字节 double（起点 tick）
  + `[pitch][0x64]`（音高 + 力度 100）；
- **时值取「到下一个音起点的距离」**：55 个时值相加正好 = 36480 ticks（一个缝、一个叠都没有）
  ⇒ 这一条正好把「时值到底存在哪个字段」验死了。

> 下次用户再改旋律，**优先让他做一次 `文件 → 导出 → MIDI 文件…` 存到 `D:\神格观\`**
> （标准 MIDI 一秒就能读，零风险）。只有拿不到 MIDI 时才按上面那套 chunk 结构解 ——
> 解完必须过一遍「时值相加 = part 长度」和「音高集合是否落在一个调上」这两个自检再往下走。


> 生成脚本：`.tmp/acestep-score-export.py`（数据源 = `.tmp/acestep-score9.py`，也就是发货四段用的那份谱）。
> 重新生成：
> ```
> $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-score-export.py'
> $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-score-selfcheck.py'
> ```

## 1. 文件清单（都在 `docs\score\`）

| 文件 | 对应段落 | 说明 |
|---|---|---|
| `watcher_S1.mid` / `.musicxml` | **S1 真言 0–3**（最干净的一段） | 5 个声部 / 5 条轨 |
| `watcher_S2.mid` / `.musicxml` | **S2 真言 4–6** | 7 个声部 / 7 条轨（加弦乐脉冲、管钟） |
| `watcher_S3.mid` / `.musicxml` | **S3 真言 7–9** | 9 个声部 / 9 条轨（加定音鼓、铜管） |
| `watcher_S4.mid` / `.musicxml` | **S4 神格**（时值全部减半） | 12 个声部 / 12 条轨 |
| `watcher_ALL.mid` | **四段首尾相接**，共 112 小节 | S1 第 0 小节起、S2 第 28、S3 第 56、S4 第 84；轨名带 `[S1]`…`[S4]`，一个工程里横向对比四段 |

每份谱都是 **9/8 拍、28 小节、A 小调**，四分音符 0.662526 s（= **90.562 BPM**）。
MusicXML 的 divisions = 8/四分音符，**每小节固定 36 divisions = 9 个八分**（空的地方用休止补齐，
所以 Cubase 的 Score Editor 打开就是完整小节，不会出现「小节长度不对」）。

> ★ **2026-12-13 起 MIDI 里带 CC7 / CC10**（以前只有 velocity，所以在 Cubase 里所有轨都按 GM
> 默认音量 100 播放 ⇒ 用户听到的「这些声部的声音都差不多大」）。**音频没变、版本号没动**，
> 只重导了 `docs\score` 下的 MIDI / MusicXML。现在**每条轨在段首都发一次
> CC7（音量）+ CC10（声像）**，`watcher_ALL.mid` 里同一轨在各自段首（第 0 / 28 / 56 / 84 小节）
> 各发一次，所以四段横向对比时「S1 最轻 → S4 最响」的阶梯也在。**轨名末尾的 `(−8.0dB)`
> 就是该轨的电平目标**，打开工程先看轨名即可。详见 §2。

### 每轨是什么音色（GM 号）

| 声部 | 轨名 | GM | MIDI 通道 | 出现在 |
|---|---|---|---|---|
| lead | Lead Horn | **GM60** French Horn | 1 | S1–S4 主旋律 |
| organ | Church Organ | **GM19** | 2 | S1–S4（低音区八度耦合 = 谱上一条 part 里两条声部线） |
| choir | Choir | **GM52** | 3 | S1–S4（低八度铺底） |
| high | High Strings | **GM48** | 4 | 仅 S4 |
| counter | Oboe | **GM68** | 5 | 仅 S4 |
| ostinato | Strings pulse | **GM48** | 6 | S2–S4 |
| bass | Double Bass | **GM43** | 7 | S1–S4 |
| drums | Timpani | **GM47** | 8 | S3–S4 |
| aggr | Brass | **GM61** | 9 | S3–S4 |
| sub | Sub Bass | **GM43** | **11** | 仅 S4 |
| bell | Tubular Bells | **GM14** | **12** | S2–S4（每 2 小节一击） |
| pedal | Pedal Bass | **GM32** | **13** | S1–S4（整小节持续低八度） |

> ⚠ **不要用 MIDI 通道 10**：GM 规范里通道 10 一定是**打击乐组**，挂什么音色都会被鼓组顶掉。
> 上一版的小号就是因为落在通道 10，在 Cubase 里整条 A5/A6 变成了三角铁（用户听到的「哨声」）。
> 现在 12 个声部全部走 0 基通道 **0–8、10–12**（= MIDI 通道 **1–9、11–13**），**跳过 9**，
> 导出脚本里也留了 `assert` 兜底。

## 2. 音量平衡：MIDI 里的 **CC7 就是我们在游戏里用的平衡**

结论先说：**你在 Cubase 里改 CC7 = 改混音。改完把数值告诉我，我照抄进渲染脚本**
（`.tmp\acestep-score9.py` 的 `TARGET_DB`，单位 dB，相对 `lead`）。

- 唯一权威数据源是 `.tmp\acestep-score9.py` 里的两张表，导出脚本**直接 import**，不另抄常量：
  - `TARGET_DB`：每段每声部的 dB 目标（相对 `lead`，`lead` 恒为 0），渲染时按
    `g = (lead_rms · 10^(TARGET_DB/20)) / rms_该声部` 施加（`mix_segment()`，第 432 行）；
  - `LEVEL_DB`：整段响度阶梯 `S1 −2.0 / S2 −0.8 / S3 +0.4 / S4 +2.0 dB`（第 434 行、第 460–464 行）。
- MIDI 侧换算：**`cc7 = round(127 · 10^(dB/40))`，钳到 1..127**
  （GM/HALion 的音量≈幅度平方 ⇒ `dB = 40·log10(cc7/127)`）。
  导出的 dB = `TARGET_DB[段][声部] + LEVEL_DB[段] − max(LEVEL_DB)`，那个 `−2.0` 的公共偏移
  是为了让段阶梯（S1 101 → S4 127）也能塞进 CC7 而不把 lead 顶死在 127；
  它只是个偏移，**不改任何两个声部之间的相对平衡**。
- 声像 CC10 用 `.tmp\acestep-score9.py` 的 `VOICES[声部][2]`（64 = 居中，
  弦乐脉冲 82 靠右、铜管 88 更右、双簧管 48 靠左、管钟 74，其余 64）。
- `TARGET_DB` 里**没有条目**的声部（以后新加的）走兜底：**该段 lead − 6 dB**，
  导出脚本会在末尾打印 `⚠ 兜底…用在了：…`。目前 12 个声部（含新的 `bell` / `pedal`）
  **全部都在这张表里，一次兜底都没用到**。
  > ⚠ 注意渲染侧的差别：`mix_segment()` 第 429–431 行是 `if v not in tgt: continue` ——
  > 表里没有的声部在**音频里会被整轨丢掉**（不是「按兜底值进混音」）。所以以后往谱里加新声部，
  > **必须先给 `TARGET_DB` 的四个段都补上一条**，否则渲染出来那个声部直接没了。
- MusicXML 里也换成同一张表的数：`<volume>` = `cc7/127·100`（0–100），
  `<pan>` = `(pan−64)/64·90`（−90…+90）（以前写死 `80 / 0`，等于所有声部一样响）。

**参考值（S4，dB → CC7）**：lead `+0.0 → 127`、high `−6.0 → 90`、organ `−7.0 → 85`、
counter `−9.0 → 76`、aggr `−10.0 → 71`、ostinato `−11.0 → 67`、bass `−15.0 → 54`、
choir/bell/pedal `−16.0 → 51`、drums `−17.0 → 48`、sub `−19.0 → 43`。
（S1–S3 的完整表跑一遍导出脚本就会打印出来；自检脚本会逐轨核对 CC7 与表一致，±1 以内。）

> 想调平衡又不想开 Cubase 也可以：直接改 `TARGET_DB` 的 dB 值再重跑两条命令（见页首），
> 音频与 MIDI 会一起变。

## 3. 在 Cubase 里怎么导入

**MIDI（推荐，编辑手感最好）**
1. `文件 → 导入 → MIDI 文件…`，选 `watcher_S4.mid`（或 `watcher_ALL.mid` 看全貌）；
2. 弹窗里**只勾「导入到新轨道」**，`Destination` 选「新 MIDI 轨道」；
3. 导入后每轨的音色是 GM Program Change（轨名里写着 GM 号）——**如果 HALion 不认，就手动挂**：
   - `工程 → 添加轨道 → 乐器` 选 **HALion Sonic 7**（多通道），
   - 在 HALion 里把 12 个 slot 依次设为表中 GM 号对应的音色；
   - 回 Cubase 把每条 MIDI 轨的 `MIDI 输出` 指到 HALion，`通道` 对到表里的数字。
4. 速度/拍号在 0 号轨（`Tempo / 9-8`），已经是 **90.562 BPM / 9-8**，不用手调。
5. **音量对不对，先看两条**：①轨名末尾的 `(−8.0dB)`；②点开某条 MIDI 轨的
   `MIDI 控制器 → 音量(CC7)` 自动化，段首应该有一个点（S1 是 101、S4 是 127）。
   如果所有轨的 CC7 都是 100 ⇒ 导入了旧版 MIDI，重跑页首那两条命令。
   **想改平衡就直接拖 CC7**，改完把每轨的 CC7 数值给我。

**MusicXML（要看五线谱 / 打印 / 用 Score Editor 改音符）**
1. `文件 → 导入 → MusicXML…`，选 `watcher_S1.musicxml`（S1–S4 各一份）；
2. Cubase 会按 `<part>` 建轨道（每个声部一个 part），`part-name` 就是上表的轨名；
3. 双击 MIDI 事件 → `打开乐谱编辑器（Score Editor）`：28 小节、每小节 9 个八分、休止都补齐了；
   和弦标记（Am/F/G/E/Dm）挂在 **Lead Horn** 那一 part 上。

> `watcher_S1_leadonly.mid / .musicxml` = 只有第一段主旋律，用来单独编辑旋律线（对轨时用 `watcher_S1.mid` 的 28 小节布局对齐）。

## 4. 改完怎么回灌（我这边重渲染）

1. 在 Cubase 里改完，`文件 → 导出 → MIDI 文件…`，**命名成**：
   ```
   D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses\.tmp\cubase\{S1|S2|S3|S4}.mid
   ```
   （四段各导一份、覆盖同名文件；**保持 9/8、28 小节、A 小调的音高体系**，
   否则下面第 3 步的渲染脚本对不上 `CHORDS` / `LEAD` 表）
2. 告诉我「Cubase 改好了，在 `.tmp\cubase\`」——我会把改动**翻译回 `.tmp\acestep-score9.py` 的表**
   （`LEAD` / `CHORDS` / 各声部生成规则），而不是直接吃 MIDI（直接吃 MIDI 会丢掉音色分层）。
   **音量例外：你改的 CC7 会按 `dB = 40·log10(cc7/127)` 换回 `TARGET_DB` 的 dB 值再重渲染**
   —— 也可以直接把「哪一轨想改成多少 CC7 / 多少 dB」写在回复里，我照抄。
3. 我这边重渲染与装机（顺序固定）：
   ```
   $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-score9.py'
   $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-watcher-soften.py'
   & powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'tools\close_sts2.ps1'
   & cmd.exe /c 'install-mod.bat'
   & powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'tools\launch_sts2.ps1'
   & powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'tools\wait_sts2.ps1'
   ```
   第一条写 `tools\art\audio\custom\watcher\seg1..4.pcm`（每段 **14 725 568 B**）+ `trans.pcm` / `exit.pcm`，
   第二条把进出神格的衔接素材重新做去尖锐处理。

## 5. ⚠ 一条硬约束（**9/8 那一代的历史记录，现行口径看本文 §0**）

**改动后小节数必须仍然是 28**（9/8、一小节 9 个八分、一段 = 3681392 帧 ≈ 83.478 s）。
小节数一变，游戏侧 `src\Hooks\...\BossBgm.cs` 里的常量 **`WatcherLoopFrames`** 必须同步改，
否则 BGM 循环点会错位（听起来像「每一圈都卡一下」）。要加/删小节先跟我说。

> ↑ 这段是 9/8 那一代的写法。**现行（v0.2.1230）**：`WatcherLoopFrames` 已经拆成
> `WatcherBandLoopFrames`（S1~S3 共用）/ `WatcherDivinityLoopFrames`（S4），`LoopEnd` 按段设；
> 小节数仍然可以改，但要「谱子 / pcm 裁剪帧数 / C# 常量」三处一起改，且 **S1~S3 必须等长**。
