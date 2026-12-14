# `docs\score` —— Boss 战 BGM 的可编辑谱面

> **两套曲子，各自的权威文档：**
> * **神格观（Watcher，`mv21_*` 等）—— 曲名《登神》** → 本文下面的正文；
> * **华丽猎（静默猎手 3 号，`sly_*`，v0.2.1236 新增）—— 曲名《谢幕》** → 见文末
>   [§5 华丽猎](#5-华丽猎-boss-战-bgm谢幕sly_2026-12-14-新增)，设计与需求原文在
>   [`docs\plans\sly-huntress-bgm.md`](../plans/sly-huntress-bgm.md)。

> ★ **曲名（v0.2.1248，用户 2026-12-14 定名）**：神格观那套自制曲叫 **《登神》**，
> 华丽猎那套叫 **《谢幕》**。两处都写进了 `BuildInfo.Tag`，并出现在 `BossBgm` / `SlyBgm`
> 的接管与换段日志里（`BGM(观者)：《登神》…` / `BGM(华丽猎)：《谢幕》…`）。

---

# 一、神格观（Watcher）Boss 战 BGM《登神》的可编辑谱面

> **本目录里的几代文件：**
> * `mv21_*`（**当前装机版 v0.2.1233**，2026-12-13：用户「第四段中主旋律中3层boss动机部分与
>   其它乐器格格不入…改一改第四段的主旋律，可以通过减少这部分的比例、一定程度改变节奏」。
>   这一轮改的**不是伴奏、是 S4 的主旋律**：S4 第 5~10 小节（第 16~40 拍）的 lead 从
>   21 个音（最短 0.5 拍）压成 **10 个音**（最短 2 拍、每小节 ≤2 个音），唯一的音高改动是
>   **`G#4` → `A4`**，第 8/10 小节改成整小节长音。实测真摩擦 **15 对 → 0 对**、
>   主旋律音级的伴奏支撑率 **0.5625 → 1.0000**。**`LEAD` 表一个字节没动**（S1~S3 与 S4 的
>   第 1~4 / 11~19 小节全走原表），尖塔完整动机仍在第 20~21 小节 ⇒
>   **S1~S3（含 S1 leadonly）的 .mid 与 mv20 逐字节相同**）
> * `_old-mv20\`（v0.2.1232，与 mv19 的唯一不同是**第四段的铜管摩擦层 `aggr`**：第 5~10 小节
>   改成当小节和弦的三音/五音长音、+1 半音研磨层整条删除、电平 −5.0 → −8.5 dB）—— **归档，别再改**
> * `_old-mv19\`（v0.2.1231，主旋律 = 用户把 3 层 boss 动机改成 **4/4 拍版**后重新存的那一版，
>   57 个音）—— **归档，别再改**
> * `_old-mv18-55notes\`（v0.2.1230，19 小节、主旋律 55 个音的那一代）—— **归档，别再改**
> * `mv_*`（更早的 v0.2.1229 代，16 小节、主旋律是我写的 MOTIV）—— **留着回滚用，别再改**
> * `_old-28bars-9slash8\`（更早的 9/8、28 小节那一代，只作历史留档）

**规格（当前装机版，唯一权威）**

| 项 | 值 |
|---|---|
| 拍号 | **4/4** |
| 速度 | **92.000 BPM**（四分音符 0.652174 s；MIDI 里 `tempo = 652174 µs/拍`；ppq 480，一小节 = 1920 ticks） |
| 调性 | A 小调 + 升七级 G#（旋律自带的升七级 = 三层 boss 动机那一段的色彩音；**v0.2.1233 起 S4 的第 5~10 小节不再用它**，改用 A4——见下面的「S4 第 5~10 小节」） |
| 小节数 | **S1~S3 = 19 小节 / 段**（76 个四分音符，**49.5652 s = 2 185 826 帧**）<br>**S4 = 25 小节**（100 个四分音符，**65.2174 s = 2 876 087 帧**） |
| 主旋律 | 用户在 Cubase 里改的 `mv_S1_leadonly.cpr`，**57 个音**（.cpr 里 60 条记录、3 对重复音已去重），逐音照抄。**S1~S3 与 S4 的第 1~4 / 11~19 小节 = 这张表原样**；**S4 的第 5~10 小节另外重写过**（见下），所以 S4 主旋律 = 46 + 19 = **65 个音** |
| 和弦 | 19 项：`Am F Am F Em Am Am Am G | Am Am Am Am F Am Am Am F Am`（依据 = `.tmp\check-harmony-fit.py` 的逐音对账）。**v0.2.1233 没有改和弦**（S4 第 5~10 小节的 10 个新音全是当小节和弦音 + 一个七音） |
| 为什么不等长 | 前三段之间是「切段不切位置」的硬切 ⇒ 必须等长；第四段是进神格后**从头播放** ⇒ 可以更长（`BossBgm.LoadWatcherPcm` 的 `loopFrames` 形参按段设 `LoopEnd`） |
| `mv21_ALL.mid` | 四段首尾相接 = 19+19+19+25 = **82 小节**（S1 第 0 / S2 第 19 / S3 第 38 / S4 第 57 小节起） |

**主旋律结构（19 小节）**

| 小节 | 内容（S1~S3 与 S4 的第 1~19 小节都是这张表……**除了 S4 的第 5~10 小节**） |
|---|---|
| 1~4 | **神格观动机 A**：`E5 A4 E4 \| A4 F4 \| E5 E5 A4 \| F4 E4 A5` |
| 5~10 | **三层 boss 动机（4/4 拍版）**：`E4 B4 G4` + 五格 `C5 G#4 E4 G4` 的变奏（第 9 小节是 `G4 F4 G4`）<br>⚠ **只有 S4 不是这个**（v0.2.1233 重写过，见下一节）；S1~S3 仍是原样 |
| 11~19 | **神格观动机 B（有变化）**：`C5 E5 A4 \| E4 A4 F4 \| E5 E5 \| A4 F4 E4 \| A5 E5 A4 \| E4 A4 F4 \| E5 E5 A4 \| F4 E4 A5 E4 \| A5` |

> ⚠ 第 1~19 小节里**已经没有尖塔动机**（上一代第 10 小节那半句 `B4-C5-D5` 被用户换成了一整格
> boss 动机 `C5-G#4-E4-G4`）。尖塔完整动机 `B4-C5-D5-C5-B4` 只出现在 **S4 的第 20~21 小节**。

### S4 的第 5~10 小节（v0.2.1233 重写，只在 S4 里）

用户：「感觉**第四段中主旋律中3层boss动机部分与其它乐器格格不入**…改一改第四段的主旋律，
使之不与其它声部冲突（**可以通过减少这部分的比例，一定程度改变节奏等方式**）」。
定位脚本 `.tmp\s4-bossmotif-clash.py`（只渲染窗口 16~40 拍，逐拍对账 + chroma + 支撑率）。

| 拍 | 时值 | 音 | 小节 / 和弦 | 说明 |
|---|---|---|---|---|
| 16 | 2 | `E4` | 5 / Em | 起势（原来的 `E4→B4` 保留） |
| 18 | 2 | `B4` | 5 / Em | 落到 Em 的五音 |
| 20 | 2 | `G4` | 6 / Am | boss 动机 **①上行四度**（G4 是 Am 的七音，高音弦乐同时奏 G5 ⇒ 有支撑） |
| 22 | 2 | `C5` | 6 / Am | **②落三音**（原表这一格是 `C5 G#4 E4 G4` 的密集型，摊开成 2 拍一个音） |
| 24 | 2 | `A4` | 7 / Am | **③下行小三度** ⇒ 动机完整一次（原来这里是 `G#4`，是全场最大的冲突源） |
| 26 | 2 | `E4` | 7 / Am | 五音 |
| 28 | **4** | `A4` | 8 / Am | 整小节根音长音（让位给 organ/choir/high） |
| 32 | 2 | `D5` | 9 / G | G 的五音（原来是 `F4`，压在 G 和弦的 B 上是增四度） |
| 34 | 2 | `B4` | 9 / G | G 的三音 ⇒ 又一个「上行四度 + 下行三度」形状（`A4→D5→B4`） |
| 36 | **4** | `A4` | 10 / Am | 整小节根音长音，收束到第 11 小节的 `C5` |

> **改动理由（逐条）**：①原来 6 小节全是密集的 boss 动机（21 个音、最短 0.5 拍），现在压到
> **3 小节陈述 + 2 个整小节长音 + 1 小节过渡**；②时值从 0.5/1/1.5 拍放宽到 **2 拍**，每小节最多
> 2 个音 ⇒ **21 → 10 个音**（−52%）；③唯一动音高的是 **`G#4` → `A4`**（用户指定「G#4 在伴奏有
> A/B/C 时改成 A4 或 G4」）—— 原来那个 `G#4` 与**管钟的 A4**（每小节第一拍就敲）是**小二度**、
> 与**高音弦乐的 G5/A5** 也是小二度、与**弦乐脉冲的 A3** 是大七度，改完之后全部消失；
> 其余 `G#4` 所在的位置是**直接取消**（不是换音），第 9 小节的 `F4` 换成 `D5/B4`；
> ④`CHORDS` / `CHORDS_S4` **一个字都没改**。
> **保留识别度**：boss 动机「上行四度 + 下行三度」在这 3 小节里**完整出现**，
> 而且第 9 小节又出现一次同形状（`A4→D5→B4`）。升七级的色彩没丢 —— S4 第 22 小节还有 `G#4`。

## 1. 当前版本用哪些文件（`mv21_*`）

### 分段谱（在 Cubase 里改这几份）

| 文件 | 段落 | MIDI 轨数 | MusicXML part 数 | 小节 | 说明 |
|---|---|---|---|---|---|
| `mv21_S1.mid` / `.musicxml` | **S1** | 4（1 速度轨 + 3 声部） | 3 | 19 | 最干净：圆号 / 合唱 / 低音提琴 |
| `mv21_S2.mid` / `.musicxml` | **S2** | 5（1 + 4） | 4 | 19 | 加弦乐脉冲 |
| `mv21_S3.mid` / `.musicxml` | **S3** | 7（1 + 6） | 6 | 19 | 加定音鼓、铜管 |
| `mv21_S4.mid` / `.musicxml` | **S4**（神格） | 11（1 + 10） | 10 | **25** | 最厚：10 个声部全在（含**管钟**）；第 20~21 小节是**尖塔完整动机 B–C–D–C–B**（压 **Am**） |

### 全曲与单旋律

| 文件 | 内容 |
|---|---|
| `mv21_ALL.mid` | 四段首尾相接共 **82 小节**；轨名带 `[S1]`…`[S4]`，一个工程里横向对比四段。**只有 MIDI。** |
| `mv21_S1_leadonly.mid` / `.musicxml` | **只有 S1 的主旋律**（1 声部 / 1 part，**57 个音**，圆号 GM60）—— 就是用户改旋律时用的那份 |

### 每条轨是什么（GM 音色 / 通道 / CC7 电平）

MIDI 通道全部在 **1–9 与 11**，**没有用通道 10**（GM 规范里通道 10 一定是打击乐组）。

| 声部（轨名） | GM | MIDI 通道 | S1 | S2 | S3 | S4 |
|---|---|---|---|---|---|---|
| Lead Horn（主旋律） | GM60 | 1 | −4.0 dB / CC7 101 | −2.8 / 108 | −1.6 / 116 | ±0.0 / 127 |
| Choir | GM52 | 2 | −13.0 / 60 | −11.8 / 64 | −10.6 / 69 | −9.0 / 76 |
| High Strings | GM48 | 3 | — | — | — | −6.0 / 90 |
| Oboe | GM68 | 4 | — | — | — | −7.0 / 85 |
| Strings pulse | GM48 | 5 | — | −10.8 / 68 | −7.6 / 82 | −5.0 / 95 |
| Double Bass | GM43 | 6 | −15.0 / 54 | −13.8 / 57 | −14.6 / 55 | −13.0 / 60 |
| Timpani | GM47 | 7 | — | — | −15.6 / 52 | −10.0 / 71 |
| Brass | GM61 | 8 | — | — | −10.6 / 69 | **−8.5 / 78** |
| Sub Bass | GM43 | 9 | — | — | — | **−19.0 / 43** |
| **Tubular Bells**（管钟） | GM14 | **11** | — | — | — | −13.0 / 60 |

> 轨名末尾的 `(−x.xdB)` 就是该轨的电平目标；MIDI 里段首各发一次 **CC7（音量）+ CC10（声像）**，
> 所以一导入 Cubase 就有平衡，不会是「所有轨一样响」的 GM 默认 100。
> **Sub Bass 在 v0.2.1231 从 −14.0/57 降到 −19.0/43**（用户：三阶段新加的那个低音声部有点喧宾夺主）。
> 实测它 99% 的能量在 200 Hz 以下（Double Bass 只有 87%），按 −14 dB 混完与 Double Bass 持平，
> 但它是纯低八度长音、没有谐波提供定位感 ⇒ 只降这一层；定音鼓才是 <200 Hz 最大的一层，属打击乐，不动。

> **S4 的 Brass（`aggr` 摩擦层）在 v0.2.1232 改了三处**（用户：第四段新加的一个乐器有些刺耳
> 并且它提供的伴奏不契合 3 层 boss 动机部分；定位脚本 `.tmp\find-harsh-s4.py`）：
> ①**第 5~10 小节（第 16~40 拍 = 三层 boss 动机）不再照抄压缩主旋律**，改成**当小节和弦的
> 五音（第 1 拍）+ 三音（第 3 拍）各 1.9 拍的长音** —— `Em→B3 G3`、`Am→E4 C4`、`G→D4 B3`，
> 12 个音**全部是当小节和弦音**，与那 6 小节主旋律**严格 0 半音摩擦**；
> ②**每个音上面叠的那个 +1 半音「研磨层」（velocity 55）整条删除**；
> ③电平 **−5.0 → −8.5 dB**（CC7 95 → 78）。
> 第 20~25 小节的繁复段（含尖塔完整动机）保持原样。

### 自检

```powershell
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-mv21-selfcheck.py'
```

检查项：每份 MIDI 的 ppq / 轨数 / note-on 数 / 用到的通道（有 0 基通道 9 = 通道 10 就报错）；
每份 MusicXML 的 part 数 / **小节数（S1~S3 = 19、S4 = 25）** / 每小节时值合计 32 divisions（= 4 拍 × 8）/
`<type>+<dot>` 与 `<duration>` 一致；`mv21_S1_leadonly.*` 的音符数 = `LEAD` 表长度 **57**；
S4 主旋律 65 个音、时值相加正好铺满 100 拍；**第 1~19 小节不许残留尖塔动机 `B4-C5-D5`**；
S4 的 `aggr` 在第 5~10 小节那 12 个音必须是当小节和弦音、整段 S4 的 `aggr`
里不许出现 +1 半音研磨层、`TARGET_DB[S4]['aggr'] = -8.5`、`LEAD` 音数仍是 57。
**v0.2.1233 新增两组硬断言**：
① **S1/S2/S3/S1_leadonly 的 .mid 必须与 `_old-mv20\mv20_*.mid` 逐字节相同**（并断言 `mv21_S4.mid`
与 mv20 **不同**，否则说明改动没生效）；
② S4 第 5~10 小节主旋律 = **10 个音** / 每个时值 **≥ 2 拍** / 每小节 ≤ 2 个音 / 逐拍覆盖全 1.0 /
最后一个音止于第 40 拍（不许跨进第 11 小节）/ **0 个 `G#4`** / 与当小节和弦音**零小二度-大七度** /
boss 动机形状出现 ≥1 次 / 第 20~21 小节尖塔动机逐音未动。
**当前状态：全绿。**（回滚 `_old-mv20\` 用 `.tmp\acestep-mv20-selfcheck.py`，
回滚 `_old-mv19\` 用 `.tmp\acestep-mv19-selfcheck.py`。）

### 和声对不对得上伴奏

```powershell
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\check-harmony-fit.py' S1
```

逐音与当小节和弦对账（强拍 = 小节内第 1、3 拍；真冲突 = 对和弦音形成小二度/增四度），
并给出「同功能和弦」候选排序。v0.2.1231 的结果：和弦音 75.4% / 挂留 0% / 经过 5.3% / 冲突 19.3%
（冲突几乎全是旋律自带的升七级 `G#` 压在 Am 上），**强拍真冲突只有 1 处**（第 4 小节 `E4` 落在 F 的 F 上，
那是 `F4→E4` 的挂留解决，旋律本身这么写，没有动用户的音高）。

## 2. 废文件在哪

```
docs\score\_old-mv20\                v0.2.1232 那一代（aggr 在第 5~10 小节让位、无半音研磨层）
docs\score\_old-mv19\                v0.2.1231 那一代（aggr 还是「压缩主旋律 + 半音研磨层」）
docs\score\_old-mv18-55notes\        v0.2.1230 那一代（19 小节 / 主旋律 55 音）
docs\score\_old-28bars-9slash8\     9/8、28 小节、一段 3 681 392 帧 ≈ 83.478 s 那一代
```
**只作历史留档，不要编辑、不要导入 Cubase。**

## 3. 在 Cubase 里怎么导入

**MIDI（推荐，编辑手感最好）**

1. `文件 → 导入 → MIDI 文件…`，选 `mv21_S4.mid`（要改哪一段就选哪一段），想一眼看全曲就选 `mv21_ALL.mid`；
2. 弹窗里勾 **「导入到新轨道」**，`目标` 选「新 MIDI 轨道」；
3. 导入后每轨是 GM Program Change（轨名里写着 GM 号）。**HALion 不认就手动挂**：
   `工程 → 添加轨道 → 乐器` 选 **HALion Sonic 7**（多通道），把 slot 依次设成上表的 GM 号，
   再把每条 MIDI 轨的 `MIDI 输出` 指到 HALion、`通道` 对到上表数字；
4. 速度和拍号在 0 号轨（`Tempo / 4-4`），已经是 **92 BPM / 4-4**，不用手调，**也不要改**。

**MusicXML（要看五线谱 / 打印 / 用 Score Editor 改音符）**

1. `文件 → 导入 → MusicXML…`，选 `mv21_S1.musicxml`（S1–S4 各一份）；
2. Cubase 按 `<part>` 建轨道，`part-name` 就是上表的轨名；
3. 双击 MIDI 事件 → `打开乐谱编辑器（Score Editor）`：S1~S3 是 19 小节、S4 是 25 小节，
   每小节 4 拍 = 32 divisions，休止都补齐了；和弦标记（Am/F/Em/G/E）挂在 **Lead Horn** 那一 part 上。

## 4. 改完怎么回灌

**见 [`docs\plans\cubase-edit-workflow.md`](../plans/cubase-edit-workflow.md)**（顶部是现行链路，
正文 9/8 那段是历史记录）。现行数据流：

- **谱面数据源**：`.tmp\acestep-multivoice.py`
  （`BARS = 19`、`S4_BARS = 25`、`BPM = 92`、`LEAD` 表 57 个音、**`BOSS_MOTIF_S4` 10 个音 /
  `LEAD_S4_HEAD` 46 个音（= LEAD 去掉第 5~10 小节 + BOSS_MOTIF_S4，v0.2.1233）**、
  `LEAD_S4_EXTRA` 19 个音、`CHORDS` / `CHORDS_S4`、`TARGET_DB` 的每段每声部电平）
- **解码用户 `.cpr`**：`.tmp\cpr-decode.py`（→ `.tmp\watcher-melody2.json`）+ `.tmp\cpr-table.py`（逐小节表）
- **导出 MIDI / MusicXML**：`.tmp\acestep-multivoice-export.py` → 写 `docs\score\mv21_*`
- **自检**：`.tmp\acestep-mv21-selfcheck.py`；**和声对账**：`.tmp\check-harmony-fit.py`
- **主旋律 vs 其它声部的冲突定位**（v0.2.1233 新增）：`.tmp\s4-bossmotif-clash.py`
  （只渲染 S4 第 5~10 小节窗口 = 34 拍，`render_voice` 逐声部 + 按 `TARGET_DB` 合成伴奏，
  输出 24 拍逐拍对账表 / 每小节 chroma 余弦相似度 / **主旋律音级的伴奏支撑率** / 摩擦时值占比；
  加 `--legacy` 参数可回放 v0.2.1232 的旧主旋律，改前改后同一个脚本同一套判据）
- **刺耳/契合定位**（v0.2.1232 新增）：`.tmp\find-harsh-s4.py`（逐声部单独渲染 + 留一法消融混音
  + 第 5~10 小节逐音对账）、`.tmp\aggr-before-after.py`（同一层改前/改后同窗口对比）、
  `.tmp\pcm-from-pck.py` / `.tmp\pcm-lsb-diff.py`（从装机 pck 反取上一版 PCM 逐样本比对）
- **渲染**：`.tmp\acestep-sf2-mix.py` → `.tmp\acestep-mod-assets.py`
  →（衔接素材）`.tmp\acestep-watcher-trans-v3.py` → `.tmp\acestep-watcher-soften.py`
  > ⚠ `acestep-sf2-mix.py` 的 peak ceiling 增益是**四段共用**的：只要 S4 里某一层的瞬态变低，
  > k 就会变大、四段一起变响。v0.2.1232 去掉了 aggr 的铜管瞬态，S4 的 pre-gain 峰值低了
  > 4.23 dB ⇒ k 从 −6.85 涨到 −2.62，四段 PCM 整体响 4.23 dB。所以那之后加了一道
  > **绝对响度锚点**（`RMS_ANCHOR_DB`）：现在改某一层不会再把整首曲子的绝对响度带走。
  > **v0.2.1235 起锚点值不再取「上一版装机值」，而是取「原版音乐的实测响度」**：
  > `RMS_ANCHOR_DB = -16.30`（原 −21.00，**+4.70 dB**），依据 `.tmp\acestep-loudness-match.py` ——
  > 原版 12 首 Boss 曲 RMS 中位 **−18.28 dB**、我方四段中位 −22.98 dB。上移后 S4 峰值
  > −0.47 dBFS 越过 −1 dBFS 天花板 ⇒ 锚点后面接一道**前瞻限幅器 `limit_stereo()`**
  > （5 ms 前瞻 + 150 ms 释放，天花板 −1 dBFS，实测只衰减 0.54 dB、RMS 掉 0.0x dB）。
  > 响度口径/目标值的完整表见 `docs\plans\custom-bgm-segments.md` §3.1。
- **衔接素材自检**：`.tmp\compare-trans-pcm.py`（字节数 / 频谱重心 / 主峰 / 四个音的能量占比）

改完回灌的固定顺序：用户把 Cubase 工程另存 / 导出 → 我这边把改动翻译回 `acestep-multivoice.py` 的表
→ 重跑导出 + 自检 → 重渲染 → 装机。

⚠ 改小节数的后果（**不是禁止，但要连坐**）：
- S1~S3 的小节数**必须三者相同**（否则「切段不切位置」会错位）；
- 段长一变，`src\Hooks\Core\BossBgm.cs` 的 **`WatcherBandLoopFrames` / `WatcherDivinityLoopFrames`** 必须同步改，
  而且 `seg*.pcm` 的裁剪帧数（`.tmp\acestep-mod-assets.py`）也要跟着变，否则同一个循环点会对不上。

---

# 五、华丽猎 Boss 战 BGM《谢幕》（`sly_*`，2026-12-14 新增）

> 三层静默猎手 3 号「**华丽猎**」（`SILENT_GRAND_FINALE`）的 Boss 战 BGM，**曲名《谢幕》**
> （v0.2.1248 用户定名，与神格观的《登神》成对）。
> **需求原文 + 完整设计**见 [`docs\plans\sly-huntress-bgm.md`](../plans/sly-huntress-bgm.md)；
> 引擎在 `src\Hooks\Core\SlyBgm.cs`。**与神格观那套完全独立**（观者的 `WatcherXxx` 一个字节都没动）。

## 5.1 规格（唯一权威）

| 项 | 值 |
|---|---|
| 拍号 / 速度 | **4/4** / **80.000 BPM**（四分音符 0.75 s；MIDI `tempo = 750000 µs/拍`；ppq 480，一小节 = 1920 ticks） |
| 调性 | **A 小调**（自由使用升七级 G# 与半音下行） |
| 段与分段口径 | 按**她抽牌堆剩余张数**：`17~14` → S1 / `13~10` → S2 / `9~7` → S3 / `6~0` → S4（处决段） |
| 小节数 | **S1~S3 = 18 小节 / 段**（72 个四分音符，**54.0000 s = 2 381 400 帧**）<br>**S4 = 24 小节**（96 个四分音符，**72.0000 s = 3 175 200 帧**）★ v0.2.1248 由 22 小节 / 2 910 600 帧改 |
| 为什么 S4 不一样长 | 前三段之间是「切段不切位置」的硬切 ⇒ 必须等长；S4 是进处决段后**从头播放** ⇒ 可以更长（`SlyBgm.LoadPcm` 的 `loopFrames` 按段设 `LoopEnd`） |
| 声部阶梯 | **S1** 大提琴主旋律 + 低音提琴 + 定音鼓心跳（每 2 拍）+ 极轻弦乐垫<br>**S2** + 拨弦「脚步声」<br>**S3** + 木琴匕首点音（弱拍、稀疏）+ 管钟铃片，心跳加密到每拍<br>**S4** 主旋律换管风琴（**同一副骨架**）+ 管风琴压迫层 + 脉冲（后 6 小节加密成十六分）+ 铜管「登台」华彩 + 低八度 sub |
| `sly_ALL.mid` | 四段首尾相接 = 18+18+18+24 = **78 小节**（S1 第 0 / S2 第 18 / S3 第 36 / S4 第 54 小节起） |

**两条主旋律（v0.2.1248 = 用户在 Cubase 里改过的新版）**

| | 声部 | 音数 | 骨架 |
|---|---|---|---|
| 前三段共用 | Cello GM42 | **33** | `E4↑A4↓F4`（**三层 boss 动机**严格形态）`\| F4 \|` `E4 F4 G#4 A4`（半音级进上冲）`↓F4 \|` `E4↑A4` `\| G4↓E4 \| F4 E4 \| D4 \| E4 G#4 \| A4 \| C5 B4 \| A4 G#4 \| F4 E4 D4 \| E4 \| G#4 A4 B4 A4 G4`（**尖塔拱的移调/加宽形态**）`\| E4 \| A4` |
| 第四段专用 | Church Organ GM19 | **56** | **前 18 小节 = 上面这张表原样**（骨架不变，只把音色换成管风琴、垫层换成 organ 压迫层 + 脉冲 + sub）；**后 6 小节**：`A4↓E4↑G4 G#4 A4`（boss 动机**倒影**）→ `D5↓A4↑C5 A4`（倒影的**模进**，上移纯四度）→ **尖塔完整动机 `B4-C5-D5-C5-B4`**（恰好一次）→ `A4 E5 D5`（最高音）→ `D5 B4 G#4 B4`（E7 七音下行）→ `A4 E4`（收五音，无缝回第 1 小节） |

> v0.2.1248 之前那条「处决动机」（63 音 / 22 小节、开头半音下行 `A4-G#4-G4-F#4`、4 处八分密集段）
> **整条退役**：用户「稍微改了一下第一段主旋律，加了 3 层 boss 和尖塔的动机」⇒ 前三段已经有
> 这两种动机，第四段再复述一遍就是「重复得太腻」，所以改成**同一个骨架 + 一段新繁复段**。
> 繁复段的密度是前三段的 **2.09 倍**（3.83 音/小节 vs 1.83 音/小节）。

## 5.2 文件清单

| 文件 | 内容 | 轨数 / part 数 | 小节 |
|---|---|---|---|
| `sly_S1_full.mid` / `.musicxml` | **S1「全声部」谱**（4 个声部全在） | 5（1 速度 + 4 声部）/ 4 | 18 |
| `sly_S1_leadonly.mid` / `.musicxml` | **只有 S1 主旋律**（33 个音） | 2 / 1 | 18 |
| `sly_S2.mid` / `.musicxml` | S2 | 6（1 + 5）/ 5 | 18 |
| `sly_S3.mid` / `.musicxml` | S3 | 8（1 + 7）/ 7 | 18 |
| `sly_S4.mid` / `.musicxml` | S4（处决 + 谢幕） | 10（1 + 9）/ 9 | **24** |
| `sly_ALL.mid` | 四段首尾相接，轨名带 `[S1]`…`[S4]` | 26 | **78** |

> ★ **S1 的文件名口径**：S1 有两份「同一个谱子的两种视角」——
> `sly_S1_full.*` = **全声部**（4 个声部都在，改伴奏/改旋律都用它），
> `sly_S1_leadonly.*` = **只有主旋律**（33 个音，单独编辑旋律线时用）。
> 所以 S1 的全声部那一份文件名带 `_full`，而 `sly_S2/S3/S4` **不带**（它们没有 leadonly 对照件）。
> 这四个名字就是需求里点名的那四个：
> `sly_s1_leadonly.mid` / `sly_s1_leadonly.musicxml` / `sly_s1_full.mid` / `sly_s1_full.musicxml`。
>
> ⚠ **Windows 不区分大小写**：`sly_s1_full.mid` 与 `sly_S1_full.mid` 是**同一个文件**。
> 仓库里统一写成大写的段名（`sly_S1_full.*` / `sly_S1_leadonly.*`），
> **绝不要另外再造一份只有大小写不同的副本**（那份副本会让导出的自检和 Cubase 工程各认一个文件）。
> 文件名的唯一来源是 `.tmp\acestep-sly-export.py` 的 **`STEM = {"S1": "S1_full", ...}`**，
> 自检脚本 `.tmp\acestep-sly-selfcheck.py` 用同一张表找文件。

## 5.3 每条轨是什么（GM / 通道 / CC7）

MIDI 通道全部在 **1–9 与 11–14**，**没有用通道 10**（GM 规范里通道 10 一定是打击乐组）。
CC7 已含段响度阶梯的公共偏移（S4 = 0 dB、S1 = −4.0 dB）。

| 声部（轨名） | GM | 通道 | S1 | S2 | S3 | S4 |
|---|---|---|---|---|---|---|
| Cello（前三段主旋律） | GM42 | 1 | −6.0 / 90 | −3.6 / 103 | −1.2 / 119 | — |
| Church Organ（S4 主旋律） | GM19 | 12 | — | — | — | +2.0 / 127 |
| String Ensemble（氛围垫） | GM48 | 3 | −22.0 / 36 | −18.6 / 44 | −15.2 / 53 | — |
| Contrabass（低音持续） | GM43 | 4 | −17.0 / 48 | −14.6 / 55 | −11.7 / 65 | −8.0 / 80 |
| Sub Bass（低八度） | GM43 | 8 | — | — | — | −16.0 / 51 |
| Timpani（心跳） | GM47 | 6 | −18.0 / 45 | −14.6 / 55 | −10.7 / 69 | −6.0 / 90 |
| Pizzicato（脚步声） | GM45 | 7 | — | −16.6 / 49 | −12.7 / 61 | — |
| String Pulse（八分脉冲） | GM48 | 5 | — | — | — | −10.0 / 71 |
| Xylophone（匕首点音） | GM13 | 11 | — | — | −21.2 / 37 | −11.0 / 67 |
| Tubular Bells（铃片） | GM14 | 14 | — | — | −20.2 / 40 | −12.0 / 64 |
| Organ Pressure（压迫层） | GM19 | 13 | — | — | — | −6.0 / 90 |
| Brass Section（登台华彩） | GM61 | 9 | — | — | — | −4.0 / 101 |

> ⚠ S3 的 `Xylophone` / `Tubular Bells` 目标调到 −21.2 / −20.2 dB 是**实测后调**的：
> 它们 54 s 里只响 6 / 9 次，按 RMS 对齐会被放大十几 dB 把峰值顶穿（详见设计文档 §4.1 的注）。

## 5.4 自检

```powershell
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-selfcheck.py'
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-bandcheck.py'
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-verify-pck.py'
```

| 脚本 | 检查什么 | 当前状态 |
|---|---|---|
| `acestep-sly-selfcheck.py` | MIDI：ppq 480 / 轨数 / note-on 数 / **无通道 10**；MusicXML：part 数 / **小节数 18·18·18·24** / 每小节 32 divisions / `<type>`+`<dot>` ↔ `<duration>`；`sly_S1_leadonly` 音符数 = 33；**前三段 lead 逐音相同**、S4 前 18 小节 = 前三段 lead（骨架不变）+ 后 6 小节另写、**尖塔完整动机 `B4-C5-D5-C5-B4` 恰好出现 1 次**、前三段开头 `64/69/65`（boss 动机严格形态）、第 3 小节 `64/65/68` 半音上行、第 15~17 小节 `68/69/71/69/67`（尖塔拱）；声部集合 S1 ⊂ S2 ⊂ S3、S4 换 `lead2` 且含 organ/pulse/brass/sub；四段帧数 2 381 400×3 + **3 175 200** | **全绿** |
| `acestep-sly-bandcheck.py` | `SlyBandOf` 边界：**照抄装机 DLL 里反编译出来的控制流**逐值比对（17/14/13/10/9/7/6/0 + 全区间 0..24 + 越界） | **全绿** |
| `acestep-sly-verify-pck.py` | 装机 pck 里 7 份 sly PCM 与 `tools\art\audio\custom\sly\` **逐字节相同**、帧数 = C# 常量 | **全绿** |

另外两个**只读、不产出交付物**的核对脚本（查「文件里到底是什么」，不听文档的）：

```powershell
# 硬事实独立复算：S1 的 ppq / tempo 750000µs(=80BPM) / 4-4 / 18 小节 / 每小节 divisions 合计 /
# 全部 sly_*.mid 无通道 10 / leadonly 音符数 vs LEAD 表 / MusicXML 的 <volume><pan> 与 CC7 同一套换算
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-s1-facts.py'

# S1 主旋律逐音表（小节 / 起点 beat / 音名(MIDI) / 时值 / 拍号 + 按小节分组 + 留白 + 时值分布 + 音域）
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-s1-notetable.py'
```

> `acestep-sly-s1-notetable.py` 的输出除终端外还落到 `.tmp\acestep-sly-s1-notetable.out.txt`；
> 表是从 `.tmp\acestep-sly-score.py` 的 `LEAD` 直接算的，**不手抄**，所以改了谱子它自动跟着变。

## 5.5 在 Cubase 里怎么导入（S1）

**先记住一件事：S1 是「一个谱子、两份文件、各两种格式」——不是四首不同的曲子。**

| 文件 | 类型 | 里面装了什么 | 什么时候用 |
|---|---|---|---|
| `sly_S1_full.mid` | **MIDI，多轨** | S1 的**全部 4 个声部**（`lead` 大提琴 / `pad` 弦乐垫 / `bass` 低音提琴 / `heart` 定音鼓）各一条轨，加 1 条 `Tempo / 4-4` 速度轨 = **5 轨**；18 小节 | **主用**：改任何声部（含主旋律）都用这份，编辑手感最好 |
| `sly_S1_full.musicxml` | **MusicXML，多 part** | 同上的 4 个声部，每个声部一个 `<part>`；每小节用休止补齐到 **32 divisions**（= 4 拍 × 8）；`Am/E/G/Dm/F` 和弦标记挂在 `lead` 那个 part 上 | 想看五线谱 / 打印 / 用 **Score Editor 按音符改** |
| `sly_S1_leadonly.mid` | **MIDI，2 轨** | **只有主旋律**（大提琴 GM42，**33 个音**）+ 1 条速度轨 | 只想单独编辑旋律线时用（要对齐其它声部就拿 full 那份） |
| `sly_S1_leadonly.musicxml` | **MusicXML，1 part** | 同上的 33 个音，18 小节 | 只想看 / 改旋律的五线谱 |

**MIDI 导入（推荐，编辑手感最好）**

1. `文件 → 导入 → MIDI 文件…`，选 `docs\score\sly_S1_full.mid`（只要旋律就选 `sly_S1_leadonly.mid`）；
2. 弹窗里勾 **「导入到新轨道」**，`目标` 选「新 MIDI 轨道」；
3. 导入后**一条轨 = 一个声部**，轨名形如 `Cello (GM42) (-6.0dB)` —— 末尾那个 dB 就是该声部的电平目标。
   `leadonly` 那份只有一条音符轨，轨名 `Cello (GM42) - S1 lead only`；
4. 每条轨在 0 拍处**已经发过 `Program Change`（GM 号）**。**HALion 不认就手动挂**：
   `工程 → 添加轨道 → 乐器` 选 **HALion Sonic 7**（多通道），把 slot 依次设成 §5.3 表里的 GM 号，
   再把每条 MIDI 轨的 `MIDI 输出` 指到 HALion、`通道` 对到 §5.3 表里的通道号；
5. 速度和拍号在 `Tempo / 4-4` 那条轨上，**已经是 80 BPM / 4-4**（MIDI `tempo` 元事件 = 750000 µs/四分音符），
   不用手调，**也不要改**。

**MusicXML 导入（要看五线谱 / 打印 / 用 Score Editor 改音符）**

1. `文件 → 导入 → MusicXML…`，选 `docs\score\sly_S1_full.musicxml`（只要旋律就选 `sly_S1_leadonly.musicxml`）；
2. Cubase 按 `<part>` 建轨道，`part-name` 就是轨名（`Cello (GM42)` 等）；
3. 双击 MIDI 事件 → `打开乐谱编辑器（Score Editor）`：**18 小节**、每小节 4 拍 = 32 divisions，
   休止全部补齐（不会出现「小节课时不够」的告警）；和弦标记（`Am/E/G/Dm/F`）挂在 `lead` 那一 part 上。

**导入后应该看到什么（都是提前烘进文件里的，不用手调）**

- **一个声部一条轨 / 一个 part**，S1 共 4 个声部（S2 加 `step`、S3 再加 `dagger`+`bell`、S4 换 9 个声部）；
- **MIDI 通道 = 1 / 3 / 4 / 6**（S1），**没有一条轨落在通道 10**（GM 规范里通道 10 一定是打击乐组，
  落在那里大提琴会被当成鼓）——四段与 ALL 全部核对过，一份都没有；
- **CC7（音量）+ CC10（声像）在 0 拍各发一次**，所以导入即有平衡，不是「所有轨一样响」的 GM 默认 100。
  S1 的现值：`lead` CC7=90 / pan 0、`pad` 36 / 0、`bass` 48 / 0、`heart` 45 / 0；
- MusicXML 的 `<volume>` / `<pan>` 与上面**同一套换算**（`volume` = `CC7/127×100` 取整到 0..100，
  `<pan>` = `(pan0..127 − 64)/64×90` 取整到 −90..90）⇒ S1 是 `71 / 0`、`28 / 0`、`38 / 0`、`35 / 0`；
- `midi-program` 写的是 **GM 号 + 1**（GM42 大提琴 → `43`），`midi-channel` 写的是**通道号 + 1**，
  两者不要和自己手算的「GM 号」搞混。

## 5.6 改完怎么回灌到游戏（命令逐条）

**谱面的唯一来源是 `.tmp\acestep-sly-score.py`** —— Cubase 里改出来的音要**手工翻译回这张表**
（`LEAD` / `LEAD_S4` / `CHORDS*` / `TARGET_DB` / `LEVEL_DB`）。神格观那套用 `.tmp\cpr-decode.py`
反解 `mv_S1_leadonly.cpr`；**华丽猎那份 `.cpr` 也有自己的解码器 `.tmp\sly-s1-decode.py`**
（同一个记录结构：`[0x90][大端 double 起点 tick][0x00][pitch][vel]`，时值取「到下一个音起点」，
480 tpq；v0.2.1248 就是这么把用户 16:08 存盘的 33 个音原样解出来的），
对完表之后再用下面五步回灌。

固定五步（**下面这些脚本都不读 `sys.argv`，命令就是字面这一行，没有任何参数或开关**）：

1. **改谱** —— `.tmp\acestep-sly-score.py` 里的 `LEAD`（前三段共用 33 音）/ `LEAD_S4`（第四段 56 音
   = 前 18 小节原样 + 后 6 小节繁复段）/ `CHORDS` / `CHORDS_S4` / `TARGET_DB` / `LEVEL_DB`；
2. **重渲染**（逐声部 solo 渲染 → 按 `TARGET_DB` 合成 → 绝对响度锚点 → 前瞻限幅器）
   ```powershell
   $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-render.py'
   ```
   → `D:\AI\acestep\out\sly_sf2\SEG_S1.wav … SEG_S4.wav`（44.1 kHz / 16 bit 立体声）；
3. **裁 PCM**（按 `sc.frames_of()` 裁到段长 + 末尾 5 ms 淡出 + 压 0.05 dB 量化余量）
   ```powershell
   $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-assets.py'
   ```
   → `tools\art\audio\custom\sly\seg1.pcm … seg4.pcm`（前三段各 2 381 400 帧、第四段 **3 175 200 帧**）；
4. **装机**
   ```
   install-mod.bat
   ```
   （重新打包 `.pck` 并装进游戏：**只改音频也必须过这一遍**，因为 PCM 是打进 pck 里的；
   改 C# 时它同时还负责编译 DLL）；
5. **对账**（装机 pck 里的 7 份 sly PCM 是否与本地源文件**逐字节相同**、帧数是否等于 C# 常量）
   ```powershell
   $env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-verify-pck.py'
   ```

谱面一变，`docs\score\sly_*` 也要重导一遍（随时可做，不影响装机）：
```powershell
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-export.py'
$env:PYTHONIOENCODING='utf-8'; & 'D:\AI\acestep\.venv\Scripts\python.exe' '.tmp\acestep-sly-selfcheck.py'
```

> 只重导 `docs\score` 是**安全**的：`.tmp\acestep-sly-export.py` 是纯函数式的（同一份谱子跑两遍
> 输出**逐字节相同**），它不碰 `src\`、不碰 `tools\art\audio\`、也不碰 pck。

## 5.7 数据流一览（改谱 / 重渲染）

```
谱面（唯一来源）  .tmp\acestep-sly-score.py
   ├─ 渲染   .tmp\acestep-sly-render.py    → D:\AI\acestep\out\sly_sf2\SEG_S*.wav
   ├─ 裁 PCM .tmp\acestep-sly-assets.py    → tools\art\audio\custom\sly\seg1..4.pcm
   ├─ 衔接   .tmp\acestep-sly-trans.py     → trans.pcm / shuffle_trans.pcm / heavy.pcm
   └─ 导出   .tmp\acestep-sly-export.py    → docs\score\sly_S1_full.* / sly_S1_leadonly.*
                                             / sly_S2.* / sly_S3.* / sly_S4.* / sly_ALL.mid
```

> 导出这一支的 7 个文件名由 `STEM = {"S1": "S1_full", "S2": "S2", "S3": "S3", "S4": "S4"}`
> 一个字典决定（`PREFIX + STEM[seg] + 扩展名`），自检脚本用同一张表 ⇒ 改名只需改那一处。

⚠ 改小节数的后果（**不是禁止，但要连坐**）：
- S1~S3 的小节数**必须三者相同**（「切段不切位置」的硬前提）；
- 段长一变，`src\Hooks\Core\SlyBgm.cs` 的 **`SlyBandLoopFrames` / `SlyFinaleLoopFrames`** 必须同步改，
  而且 `seg*.pcm` 的裁剪帧数（`.tmp\acestep-sly-assets.py` 的 `sc.frames_of()`）也要跟着变，
  否则同一个循环点会对不上（`acestep-sly-verify-pck.py` 会把这条查出来）。
- 四段响度：`RMS_ANCHOR_DB = −16.30`（S4 单声道 RMS 目标）⇒ 四段中位落在 **−18.29 dB**，
  与神格观 / 原版 12 首 Boss 曲的 **−18.28 dB** 同一口径；峰值由前瞻限幅器守在 **−1 dBFS**
  （写盘时再压 0.05 dB 作 int16 量化余量）。