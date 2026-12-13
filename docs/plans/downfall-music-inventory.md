# 1 代崩坠（Downfall）音频素材盘点 —— 主界面音乐 / Boss 战音乐

> 写于 2026-12-13（v0.2.1234）。**只读排查**，本文件是任务 A 的结论记录。
> 本次用户需求：「当玩家在设置中选『使用1代boss音乐』时，也把其主界面的音乐替换为 1 代崩坠的主界面音乐。
> 你找找 1 代崩坠有没有自己的 boss 战音乐。」
>
> 量这些数用的脚本（都在 `tools/art/audio/`，可复跑）：
> `probe_assets.py`（全树音频清单）· `analyze_candidates.py`（BPM / 质心 / 前 8 秒低频层）·
> `probe_downfall_jar.py`（直接读崩坠 jar 里的音频条目）· `find_menu_loop.py` + `build_menu_pcm.py`（循环段）。

---

## 0. 一句话结论

- **主界面音乐**：`01-音乐 Music/downfall-通用/MenuMusic.mp3` —— **不是目录，就是一个 mp3 文件**，
  44.1 kHz / 立体声 / **121.15 s** / 2.36 MB / ≈74.9 BPM。（另有变奏 `MenuMusicFools.mp3`，142.45 s。）
- **崩坠（1 代）到底有没有自己的 boss 战音乐**：**没有**。
  整个 `Downfall.jar`（459.7 MB）里一共只有 **23 个音频文件**，其中「音乐」只有
  `MenuMusic.mp3` / `MenuMusicFools.mp3` 两首**主界面**曲，剩下的 `souls*.ogg` 是 0.36~2.0 s 的短音效，
  其余 15 个全是招式 / 姿态 SFX。**Boss 战沿用原版《杀戮尖塔》的音乐**，崩坠自己没有为 Boss 战写过曲子。
  （所以「Boss 战换成崩坠的音乐」这件事在素材层面无解 —— 可用的只有它那两首主界面曲。）

---

## 1. 素材树两层目录

`D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses\.assets-sts1-downfall\`

| 一级目录 | 二级目录（角色 / 主题） |
|---|---|
| `01-音乐 Music` | `downfall-通用` |
| `02-音效 Sound` | `awakened` / `guardian`（含 `sound`）/ `hermit` / `sneckomod` |
| `03-角色立绘与战斗动画 Characters` | `awakened` / `bronze` / `champ` / `collector` / `downfall-通用` / `expansioncontent` / `gremlin` / `guardian` / `hermit` / `hexamod` / `reskinContent` / `slimebound` / `sneckomod` |
| `04-卡牌图与卡框 Cards` | 同上 12 个角色 + 各自的 `1024`/`512`/`cards`/`cardicons` |
| `05-遗物图 Relics` | 12 个角色 + `relics`/`outline` |
| `06-能力图标 Powers` | 12 个角色 + `powers` |
| `07-药水奖励与日常 Potions-Rewards` | `downfall-通用`（`dailies`/`rewards`）/ `expansioncontent` / `hermit` |
| `08-事件场景剧情 Events-Scenes` | `bronze` / `champ` / `downfall-通用` / `guardian` / `hermit` / `hexamod` / `slimebound` / `sneckomod` |
| `09-界面与地图 UI-Map` | 11 个角色 + `downfall-通用`（`menustuff`/`ui`） |
| `10-怪物与Boss Monsters-Bosses` | `downfall-通用` / `guardian` / `sneckomod` |
| `11-特效与能量球 VFX-Orbs` | `bronze` / `downfall-通用` / `hermit` / `reskinContent` / `slimebound` / `sneckomod` |
| `12-杂项与源文件 Misc-Source` | `champ` / `collector` / `downfall-通用` / `hermit` / `slimebound` / `sneckomod` |
| `13-角色当Boss(把可玩角色做成boss) CharBosses` | `bosses`（`defect`/`hermit`/`ironclad`/`silent`）/ `Crowbot-boss立绘` / `Hermit第3幕Doomsday` / `Ironclad蘑菇boss背景` / `卡牌高亮标记` / `通用特效(boss与药水卡)` / `隐士Hermit立绘` |
| `14-角色Boss语音(取自塔1原版VO)` | `商人-Merchant(借涅奥)` / `观者-Watcher(借小地精)` / `铁甲战士-Ironclad` / `隐士-Hermit`（含 `崩坠自带音效`）/ `隐士3幕与鸦信徒遗物` / `静默猎手-Silent` |

**全树扩展名普查**（6850 个文件）：`.png` 6585、`.atlas` 95、`.json` 82、**`.ogg` 46**、`.jpg` 11、`.scml` 10、
`.pdn` 9、`.rar` 3、`.md` 3、`.zip` 2、**`.mp3` 2**、`.csv` 1、`.xcf` 1
⇒ **音频总共 48 个（46 ogg + 2 mp3），没有任何 `.wav` / `.flac` / `.bank` / `.fsb`。**

---

## 2. 全部 48 个音频文件清单（名字 / 大小 / 格式 / 时长）

用 `soundfile.info` 逐个数出来的（`sr`/`ch` 也一并给出，方便判断能不能直接当循环素材）。

### 2.1 `01-音乐 Music\downfall-通用\`（8 个 —— **整个模组只有这 8 个「音乐」文件**）

| 文件 | 格式 | 大小 | 采样率 / 声道 | 时长 |
|---|---|---|---|---|
| `01-音乐 Music\downfall-通用\MenuMusic.mp3` | .mp3 | 2364.4 KB | 44100 Hz / 2 ch | **121.15 s** |
| `01-音乐 Music\downfall-通用\MenuMusicFools.mp3` | .mp3 | 3338.6 KB | 44100 Hz / 2 ch | 142.45 s |
| `01-音乐 Music\downfall-通用\souls.ogg` | .ogg | 27.9 KB | 44100 Hz / 2 ch | 2.00 s |
| `01-音乐 Music\downfall-通用\souls_rr1.ogg` | .ogg | 8.9 KB | 44100 Hz / 1 ch | 0.50 s |
| `01-音乐 Music\downfall-通用\souls_rr2.ogg` | .ogg | 11.8 KB | 48000 Hz / 1 ch | 0.87 s |
| `01-音乐 Music\downfall-通用\souls_rr3.ogg` | .ogg | 7.5 KB | 48000 Hz / 1 ch | 0.36 s |
| `01-音乐 Music\downfall-通用\souls_rr4.ogg` | .ogg | 9.9 KB | 48000 Hz / 1 ch | 0.70 s |
| `01-音乐 Music\downfall-通用\souls_rr5.ogg` | .ogg | 10.7 KB | 48000 Hz / 1 ch | 0.78 s |

> `souls*.ogg` 的名字是「灵魂」，但**时长 0.36~2.0 s**，是个短击 / 残留音（不是曲子）。

### 2.2 `02-音效 Sound\**`（17 个，全是 SFX）

| 文件 | 格式 | 大小 | 采样率 / 声道 | 时长 |
|---|---|---|---|---|
| `02-音效 Sound\awakened\awakenedoneattack.ogg` | .ogg | 12.9 KB | 44100 Hz / 2 ch | 0.57 s |
| `02-音效 Sound\awakened\burning_study.ogg` | .ogg | 35.4 KB | 44100 Hz / 2 ch | 1.83 s |
| `02-音效 Sound\awakened\chant_activatev2.ogg` | .ogg | 46.0 KB | 44100 Hz / 2 ch | 2.59 s |
| `02-音效 Sound\awakened\cryostasis.ogg` | .ogg | 35.0 KB | 44100 Hz / 2 ch | 1.75 s |
| `02-音效 Sound\awakened\darkleech.ogg` | .ogg | 26.4 KB | 44100 Hz / 2 ch | 1.40 s |
| `02-音效 Sound\awakened\thunderboltv3.ogg` | .ogg | 43.0 KB | 44100 Hz / 2 ch | 2.25 s |
| `02-音效 Sound\guardian\sound\sfx_defensive_mode_stance.ogg` | .ogg | 560.8 KB | 44100 Hz / 2 ch | **22.20 s** |
| `02-音效 Sound\guardian\sound\sfx_defensive_mode_stance_v2.ogg` | .ogg | 188.8 KB | 44100 Hz / 2 ch | 4.53 s |
| `02-音效 Sound\hermit\hermit_gun.ogg` | .ogg | 35.1 KB | 44100 Hz / 2 ch | 2.80 s |
| `02-音效 Sound\hermit\hermit_gun2.ogg` | .ogg | 21.4 KB | 44100 Hz / 2 ch | 3.00 s |
| `02-音效 Sound\hermit\hermit_gun3.ogg` | .ogg | 13.5 KB | 44100 Hz / 2 ch | 1.65 s |
| `02-音效 Sound\hermit\hermit_reload.ogg` | .ogg | 15.0 KB | 44100 Hz / 2 ch | 1.65 s |
| `02-音效 Sound\hermit\hermit_spin.ogg` | .ogg | 38.7 KB | 44100 Hz / 2 ch | 1.90 s |
| `02-音效 Sound\sneckomod\bus.ogg` | .ogg | 49.5 KB | 48000 Hz / 2 ch | 2.19 s |
| `02-音效 Sound\sneckomod\shotgun.ogg` | .ogg | 16.3 KB | 44100 Hz / 1 ch | 1.17 s |

> 表里 15 行 + 上面 2.1 的 8 行 + 下面 2.3 的 23 行 = **46 ogg + 2 mp3 = 48**。

### 2.3 `14-角色Boss语音(取自塔1原版VO)\**`（23 个，都是 1~3 s 的 VO）

| 文件 | 格式 | 大小 | 采样率 / 声道 | 时长 |
|---|---|---|---|---|
| `14-角色Boss语音(取自塔1原版VO)\商人-Merchant(借涅奥)\STS_VO_Neow_2b.ogg` | .ogg | 62.8 KB | 44100 Hz / 2 ch | 2.86 s |
| `14-角色Boss语音(取自塔1原版VO)\观者-Watcher(借小地精)\STS_VO_GremlinCalm_1a.ogg` | .ogg | 22.9 KB | 44100 Hz / 2 ch | 0.88 s |
| `14-角色Boss语音(取自塔1原版VO)\观者-Watcher(借小地精)\STS_VO_GremlinCalm_1b.ogg` | .ogg | 26.9 KB | 44100 Hz / 2 ch | 1.02 s |
| `14-角色Boss语音(取自塔1原版VO)\观者-Watcher(借小地精)\STS_VO_GremlinCalm_2a.ogg` | .ogg | 27.5 KB | 44100 Hz / 2 ch | 0.97 s |
| `14-角色Boss语音(取自塔1原版VO)\观者-Watcher(借小地精)\STS_VO_GremlinCalm_2b.ogg` | .ogg | 37.3 KB | 44100 Hz / 2 ch | 1.56 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_1a.ogg` | .ogg | 56.8 KB | 44100 Hz / 2 ch | 2.18 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_1b.ogg` | .ogg | 51.6 KB | 44100 Hz / 2 ch | 1.90 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_1c.ogg` | .ogg | 46.4 KB | 44100 Hz / 2 ch | 1.82 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_2a.ogg` | .ogg | 37.0 KB | 44100 Hz / 2 ch | 1.42 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_2b.ogg` | .ogg | 35.1 KB | 44100 Hz / 2 ch | 1.40 s |
| `14-角色Boss语音(取自塔1原版VO)\铁甲战士-Ironclad\STS_VO_Ironclad_2c.ogg` | .ogg | 36.4 KB | 44100 Hz / 2 ch | 1.51 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\STS_VO_GremlinCalm_1a.ogg` | .ogg | 22.9 KB | 44100 Hz / 2 ch | 0.88 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\STS_VO_GremlinCalm_1b.ogg` | .ogg | 26.9 KB | 44100 Hz / 2 ch | 1.02 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\崩坠自带音效\hermit_gun.ogg` | .ogg | 35.1 KB | 44100 Hz / 2 ch | 2.80 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\崩坠自带音效\hermit_gun2.ogg` | .ogg | 21.4 KB | 44100 Hz / 2 ch | 3.00 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\崩坠自带音效\hermit_gun3.ogg` | .ogg | 13.5 KB | 44100 Hz / 2 ch | 1.65 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\崩坠自带音效\hermit_reload.ogg` | .ogg | 15.0 KB | 44100 Hz / 2 ch | 1.65 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士-Hermit\崩坠自带音效\hermit_spin.ogg` | .ogg | 38.7 KB | 44100 Hz / 2 ch | 1.90 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士3幕与鸦信徒遗物\STS_VO_CrowCultist_1a.ogg` | .ogg | 55.8 KB | 44100 Hz / 2 ch | 1.92 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士3幕与鸦信徒遗物\STS_VO_CrowCultist_1b.ogg` | .ogg | 78.0 KB | 44100 Hz / 2 ch | 2.21 s |
| `14-角色Boss语音(取自塔1原版VO)\隐士3幕与鸦信徒遗物\STS_VO_CrowCultist_1c.ogg` | .ogg | 71.6 KB | 44100 Hz / 2 ch | 1.92 s |
| `14-角色Boss语音(取自塔1原版VO)\静默猎手-Silent\STS_VO_Silent_1a.ogg` | .ogg | 42.8 KB | 44100 Hz / 2 ch | 1.70 s |
| `14-角色Boss语音(取自塔1原版VO)\静默猎手-Silent\STS_VO_Silent_1b.ogg` | .ogg | 28.6 KB | 44100 Hz / 2 ch | 1.13 s |
| `14-角色Boss语音(取自塔1原版VO)\静默猎手-Silent\STS_VO_Silent_2a.ogg` | .ogg | 23.9 KB | 44100 Hz / 2 ch | 0.90 s |
| `14-角色Boss语音(取自塔1原版VO)\静默猎手-Silent\STS_VO_Silent_2b.ogg` | .ogg | 26.3 KB | 44100 Hz / 2 ch | 0.99 s |

> 上表 25 行是因为 `隐士-Hermit` 与 `观者-Watcher` 共用两份 `GremlinCalm`、`隐士-Hermit` 又复制了 5 个枪械音效
> （`崩坠自带音效` 目录），去重后正好 23 个**唯一**素材、25 条路径 —— 总文件数仍以 §1 的扩展名普查为准（48）。

---

## 3. Boss 战音乐候选：两个维度的搜索结果

### 3.1 文件名关键词维度（`boss` / `battle` / `fight` / `elite` / `act1~3` / `combat` / `duel` / `encounter` /
`theme` / `战争` / `战斗`）

```
basename 命中: 0
```

**48 个音频文件的 basename 里一个字都没命中。**（目录名里唯一带「Boss」的是
`10-怪物与Boss Monsters-Bosses/` 与 `14-角色Boss语音(取自塔1原版VO)/` —— 前者全是 png 怪物立绘、
后者全是 1~3 s 的语音，都不是音乐。）

### 3.2 目录维度（`01-音乐 Music` 下的全部子目录）

```
01-音乐 Music/
└── downfall-通用/      ← 只有这一个子目录，里面就是 §2.1 那 8 个文件
```

⇒ 没有 `boss/`、`act1/`、`elite/`、`battle/` 之类的子目录。**「音乐」这一类目在崩坠里只有主界面曲。**

### 3.3 量出来的指标（时长 / BPM `librosa.beat.beat_track` / 频谱质心 / 前 8 秒低频打击层）

「低频打击层」= 频谱里 **<150 Hz** 的能量占比、**<80 Hz** 的占比、低频包络的峰均比、
以及前 8 秒里低频包络的**起振次数/秒**（`lf_onsets_per_s`）与**规律性**（起振间隔变异系数的倒数，
1 = 完全等间距的鼓点，0 = 杂乱）。Boss 段常见的「低频打击层」应该是
**低占比高、起振规律（0.6~0.9）、每秒 1.5~3 次**。

| 候选 | 时长 | BPM | 质心 | 前 8 s 低频层（<150 Hz / <80 Hz 占比 · 起振/秒 · 规律性） | 判读 |
|---|---|---|---|---|---|
| `MenuMusic.mp3` | 121.15 s | 74.90 | 2478.0 Hz | 22.7% / 12.4% · 6.62 · 0.449 | 慢速氛围主界面曲；低频厚但起振杂乱（不是鼓组） |
| `MenuMusicFools.mp3` | 142.45 s | 147.66 | 1552.1 Hz | 11.1% / 6.8% · 5.25 · 0.432 | 主界面曲的「傻子/愚者」变奏，更快更亮 |
| `souls.ogg` | 2.00 s | —（太短，测不出） | 1473.0 Hz | 1.5% / 0.9% · 1.38 · 0.491 | 短音效 |
| `souls_rr1.ogg` | 0.50 s | — | 3246.6 Hz | 0.32% / 0.13% · 0.38 · 0.571 | 短音效 |
| `souls_rr2.ogg` | 0.87 s | — | 1950.7 Hz | 0.87% / 0.16% · 0.62 · 0.559 | 短音效 |
| `souls_rr3.ogg` | 0.36 s | — | 2618.5 Hz | 0.19% / 0.08% · 0.25 · 0 | 短音效 |
| `souls_rr4.ogg` | 0.70 s | — | 2210.4 Hz | 0.31% / 0.14% · 0.12 · 0 | 短音效 |
| `souls_rr5.ogg` | 0.78 s | — | 1651.8 Hz | 0.33% / 0.16% · 0.25 · 0 | 短音效 |
| `sfx_defensive_mode_stance.ogg` | 22.20 s | （166.7，噪声信号上的误判） | 1731.1 Hz | 0.12% / 0.02% · 4.38 · 0.437（**整体 RMS -44.1 dB**） | **不是音乐**：名字就是 `sfx_`，能量极低、几乎没有低频，是守护者的「防御姿态」长音效 |
| `sfx_defensive_mode_stance_v2.ogg` | 4.53 s | — | 1488.5 Hz | 12.1% / 0.54% · 3.12 · 0.577 | 同一件事的短版 SFX |
| `bus.ogg`（sneckomod） | 2.19 s | — | 2671.1 Hz | 0.66% / 0.50% · 2.38 · 0.55 | SFX（蛇教模组的大巴/枪声） |
| `burning_study.ogg`（awakened） | 1.83 s | — | 1942.7 Hz | 9.6% / 3.3% · 0.75 · 0.65 | SFX |
| `chant_activatev2.ogg`（awakened） | 2.59 s | — | 1411.8 Hz | 4.0% / 2.0% · 1.12 · 0.52 | SFX |

**判读口径**：没有任何一个候选具备「Boss 段」的特征组合（长时长 + 稳定鼓组 + 规律低频打击）。
唯一时长 >60 s 的两首都是**主界面**曲（`MenuMusic` / `MenuMusicFools`），
唯一「长但不长到像曲子」的 22.2 s 文件是名字带 `sfx_` 的姿态音效。

---

## 4. 权威交叉验证：直接读崩坠 jar

素材目录是人工挑过的，可能漏文件；所以**直接打开 1 代崩坠本体**再数一遍：

`D:\SteamLibrary\steamapps\workshop\content\646570\1610056683\Downfall.jar`（459.7 MB / 12892 个条目）

**音频条目：23 个，全部列在这里**

```
  awakenedResources/audio/awakenedoneattack.ogg
  awakenedResources/audio/burning_study.ogg
  awakenedResources/audio/chant_activatev2.ogg
  awakenedResources/audio/cryostasis.ogg
  awakenedResources/audio/darkleech.ogg
  awakenedResources/audio/thunderboltv3.ogg
  downfallResources/music/MenuMusic.mp3           ← 主界面（121.15 s）
  downfallResources/music/MenuMusicFools.mp3      ← 主界面变奏（142.45 s）
  downfallResources/music/souls.ogg               ← 2.00 s
  downfallResources/music/souls_rr1.ogg           ← 0.50 s
  downfallResources/music/souls_rr2.ogg
  downfallResources/music/souls_rr3.ogg
  downfallResources/music/souls_rr4.ogg
  downfallResources/music/souls_rr5.ogg
  guardianResources/audio/sound/sfx_defensive_mode_stance.ogg
  guardianResources/audio/sound/sfx_defensive_mode_stance_v2.ogg
  hermitResources/audio/hermit_gun.ogg
  hermitResources/audio/hermit_gun2.ogg
  hermitResources/audio/hermit_gun3.ogg
  hermitResources/audio/hermit_reload.ogg
  hermitResources/audio/hermit_spin.ogg
  sneckomodResources/audio/bus.ogg
  sneckomodResources/audio/shotgun.ogg
```

音频目录只有 5 个：`awakenedResources/audio`、`downfallResources/music`、`guardianResources/audio`、
`hermitResources/audio`、`sneckomodResources/audio`。

### 结论（可回答用户的原问题）

> **崩坠（1 代 Downfall 模组）没有自己的 boss 战音乐。**
> 它的 `music/` 目录里只有两首**主界面**曲（`MenuMusic.mp3` 121.15 s / `MenuMusicFools.mp3` 142.45 s）
> 加五个 0.36~2.0 s 的 `souls*.ogg` 短音效；Boss 战用的是原版《杀戮尖塔》的音乐。
> 因此「Boss 战换成崩坠的自己曲子」在素材层面做不到，能用的只有主界面那两首
> ⇒ 本次把 `MenuMusic.mp3` 用在了**主界面**（正是用户的诉求），没有动 Boss 战那三首一代曲。

---

## 5. 附：主界面音乐怎么接的（任务 B 摘要）

- **素材**：`MenuMusic.mp3` 121.15 s **> 90 s** ⇒ 按乐句裁成一个循环段：
  **1.393 s → 62.195 s**（两端都是 RMS 局部最小；`dRMS = 0.27 dB`、质心差 131 Hz、
  `find_menu_loop.py` 在 2307 个局部极小点里对**每一对**起止打分后排第 3）。
  接缝再做 **100 ms 等功率（sin/cos）交叉淡化**：把 `y[62.195 s …]` 混到段首，
  循环点样本跳变 **0.00236**（全曲平均相邻样本差是 **0.01172**）⇒ 比正常波形运动还平滑，听不到爆音。
- **产物**：`tools/art/audio/custom/menu/downfall_menu.pcm`
  —— 44.1 kHz / 16 bit / 立体声 / 交错裸 PCM，**2681369 帧 = 60.8020 s = 10725476 字节（10.23 MB）**；
  `LoopBegin = 0`、`LoopEnd = 2681369`。已加进 `tools/art/pck_extras.txt`
  （`res://CharacterBosses/audio/custom/menu/downfall_menu.pcm`）。
- **代码**：`src/Hooks/Core/MenuBgm.cs`（`AudioStreamWav` + `Format16Bits` + `Stereo` + `MixRate 44100` +
  `LoopMode.Forward`，与 `BossBgm` 播自制曲的 `LoadWatcherPcm` 完全同一套）+
  `src/Hooks/Patches/MenuMusicPatch.cs` 四处切点：
  `NMainMenu._Ready`（接管）· `NAudioManager.PlayMusic` **前缀返回 false**
  （原版 `event:/music/menu_update` 直接不起播 = 压掉原版）· `NAudioManager.StopMusic` 前缀
  （进 run 时跟着闭嘴）· `SetBgmVol`/`SetMasterVol` postfix（音量跟随玩家设置）。
  另有 `BossFrameTick.Tick` 里一行帧驱动 + 0.5 s `SceneTreeTimer` 兜底轮询。
- **日志**：`[CharBoss] 主界面音乐：已接管（1代崩坠 MenuMusic）…` / `[CharBoss] 主界面音乐：已交还原版（…）`。
