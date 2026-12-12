# 自定义「分段」Boss BGM —— 规格与落地方案

写于 2026-12-12。目标：给部分 Boss 换成自己做的曲子，并且像原版那样**分段落**（一阶段 / 二阶段 / 终局各一段），而不是一条长曲从头循环到尾。

## 1. 原版是怎么分段的（已核对源码 + 实测）

原版音乐不是「一个文件」，而是 FMOD 事件；分段靠**参数**驱动：

| 参数 | 语义 |
|---|---|
| `queen_progress` | 1 = 一阶段（火炬头还活着）、2 = 火炬头死后（二阶段）、5 = 死亡段 |
| `ceremonial_beast_progress` | 1 = 一阶段、2 = 二阶段（我们已用它给轰击储切仪式兽二阶段） |
| `vantom_progress` | 1 平静 / 2、3 蓄力 / 3 肢解重音 / 5 死亡 |
| `insatiable_progress` | 0→10 逐渐激昂，10 = 死亡 |
| `the_kin_progress` / `kaiser_crab_progress` / `waterfall_giant_progress` / `soulfysh_progress`（注意最后这个**没有下划线**） | 同上 |

我们现在的代码（`BossBgm.cs`）里已经有一整套：`SetParam` / `DeathProgress = 5` / `_ceremonialPhase2` / 女王二阶段。但——**这些参数对我们自己播的 ogg 完全无效**（`AudioStreamPlayer` 不是 FMOD 事件，参数没人接）。所以自定义曲子要自己实现分段。

## 2. 自定义曲子采用「多段 ogg + 自己切」

沿用现有管线（`TryPlayGen1` 那一套：`AudioStreamOggVorbis.LoadFromFile` → 自建 `AudioStreamPlayer` → `StopMusic()` 压掉 FMOD），扩展成**每场战斗一组段落**：

```
{
  "encounter": "REGENT_BOMBARD_BOSS_ENCOUNTER",
  "bpm": 104, "beatsPerBar": 4,
  "segments": [
     "res://CharacterBosses/audio/custom/bombard/bombard_a.ogg",   // 0 = 常态
     "res://CharacterBosses/audio/custom/bombard/bombard_b.ogg",   // 1 = 二阶段（醒来）
     "res://CharacterBosses/audio/custom/bombard/bombard_c.ogg"    // 2 = 终局（可选，HP 很低）
  ]
}
```

切换实现要点：

- **两条播放器 + 交叉淡化**：新段从 -80 dB 淡入 0.8 s，旧段同步淡出后 `Stop()` 并释放，避免爆音。
- **按小节对齐**：用组里记的 `bpm/beatsPerBar` 算小节长度，`pos = GetPlaybackPosition()`，等到下一个小节边界再切（`GetTree().CreateTimer(delay)`），听起来才像「编排好的转段」而不是硬插。
- **触发点在现成的确定时点**：`OnBombardWoke()`、女王「瓶中精灵救下」、以及新增的通用规则「Boss 血量 ≤ 50% → 段 1、≤ 20% → 段 2」（仅对配置了多段的遭遇生效，默认不动别的 Boss）。
- **降级**：该遭遇没配自定义段 / ogg 读不出来 ⇒ 保持现在的行为（一代曲或原版曲），绝不出现「FMOD 被停 + 我们没响」的静音事故（现有代码已按这个顺序：先载入成功再停原版）。
- **联机安全**：音乐是纯表现层，不写任何进入校验和的状态、不消耗随机数、不跨 `await` 持有本机静态状态 ⇒ 不触碰两条铁律。两端各播各的，即使淡化时机差几毫秒也不影响同步。

## 3. 生成素材的规格（喂给 ACE-Step / 任何 AI 的硬指标）

每个 Boss 一组：

| 要求 | 值 |
|---|---|
| 采样率 / 声道 | 44.1 kHz、立体声，交付 **wav**（我自己转 ogg） |
| 段 A（常态） | 1:30–2:00，**无缝循环**：结尾不许渐弱，末小节属和声/节奏要能接回第 1 小节 |
| 段 B（二阶段） | 1:30–2:00，同样无缝循环；**与 A 同 BPM、同调**，加打击/合唱/铜管，情绪更重 |
| 段 C（终局，可选） | 0:20–0:40，一次性 stinger，可不循环 |
| 响度 | 统一约 -14 LUFS（播放端固定 `VolumeDb = -6`，和原版曲不打架） |
| 必须记下来的元数据 | **BPM**（切段要对小节）、调性、种子/文件名 |

风格提示词模板（原版骨架 = 暗黑混合管弦 + 低音铜管动机 + 无词合唱 + 太鼓/工业打击 + 小调中速）：

```
dark fantasy boss battle, hybrid orchestral, low brass ostinato, wordless choir,
taiko and industrial percussion, dissonant strings, minor key, <BPM> BPM,
cinematic, instrumental, no vocals, seamless loop, no fade out ending
```

二阶段那段在模板后追加：`escalated, added choir and war drums, faster string tremolo, triumphant menace`。

## 4. 打包与代码落点

- 素材放 `tools\art\audio\custom\<boss>\*.ogg`。
- `tools\art\pck_extras.txt` 里按 `res://CharacterBosses/audio/custom/<boss>/<seg>.ogg|D:\...\<seg>.ogg` 追加（现有 3 首一代曲和语音就是这么进 PCK 的；注意这份文件由 `tools\art\make-extras.ps1` 生成，新增前要同步脚本，否则重生成会被抹掉）。
- 代码：`BossBgm.cs` 内新增段落表 + `SetSegment()`，触发点接到现有 phase 逻辑；`_player` 由单实例扩成「当前段 + 淡出段」两个。
- 验证：装机后进对应 Boss 战，看 `mod_log` 里的分段日志（计划加 `BGM：段落 A→B（第 N 小节对齐，延误 X ms）`），并在二阶段触发时听衔接。

## 5. 下一步

1. 本地 ACE-Step 跑通（进行中）。
2. 先给**一个** Boss（建议轰击储：已有 `OnBombardWoke()` 这个干净的确定时点）做 A/B 两段，验证整条链路。
3. 听感过关后再批量给其它 Boss 配组。
