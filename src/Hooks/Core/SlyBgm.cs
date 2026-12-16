using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace CharacterBosses.Core;

/// <summary>
/// **华丽猎**（三层静默猎手 3 号，Key <c>SILENT_GRAND_FINALE</c>）的四段分层 Boss 战 BGM。
///
/// 规格与设计见 <c>docs/plans/sly-huntress-bgm.md</c>（唯一权威记录）。要点：
///
///   · **按她抽牌堆剩余张数分段**（她是真牌堆 Boss，牌堆就是玩家能点开看的那一份）：
///       `28~19` → 第 1 段 / `18~11` → 第 2 段 / `10~7` → 第 3 段 / `6~0` → 第 4 段。
///       ★ v0.2.1296（用户 2026-12-15：「把音乐的分段改为 28~19、18~11、10~7、6~0」）：
///         她卡组这版削弱到 **28 张**（3 固定 + 18 中间 + 7 尾段），抽牌堆满编 28
///         ⇒ 第 1 段从 `>=19` 起算。（旧口径 v0.2.1237 的 `23~16 / 15~10 / 9~7 / 6~0`
///         是 23 张牌组时代的；再往前是 `>=14`。）
///   · 前三段**共用同一个主旋律**，每段比前一段**多加一个声部**（与神格观同构）
///     ⇒ 段与段之间**切段不切位置**（三段等长 18 小节 = 2 381 400 帧 @80 BPM 4/4）。
///   · 第 4 段她**一定会打出「华丽收场」** ⇒ 前 18 小节仍是**同一副主旋律骨架**，
///     后面接 6 小节新写的**繁复段**（尖塔完整动机 + 动机的倒影/模进 + 两次登台华彩），
///     长度独立（★ v0.2.1248：**24 小节 = 3 175 200 帧**，旧版 22 小节 / 2 910 600 帧）。
///   · **3→4 有衔接**（`trans.pcm`，上行 Am 分解「登台聚光灯」）。
///   · **她打出「华丽收场」**：一记**重击**（`heavy.pcm` + 原版「肢解」的 FMOD 事件），
///     ★ v0.2.1237：**延后到原版动画真的砸下去那一刻**（出牌后 1.625 s，见 <see cref="HeavyImpactDelaySec"/>）
///     —— 出牌瞬间只排程，不响。到点之后：当前段 0.18 s 快淡出「戛然而止」⇒ **不播衔接**、
///     直接从 0 起第 1 段（切出第 4 段一定洗牌 ⇒ 必然回第 1 段）。
///   · **洗牌导致的 4→1**（她打出大量攻击牌把牌堆抽空 ⇒ <see cref="BossPiles"/> 的 `Reshuffle`）：
///     先播 `shuffle_trans.pcm`（下行、收得干净）再起第 1 段（与神格观退神格同构）。
///
/// ⚠ **绝不修改神格观那套**（<c>BossBgm.WatcherXxx</c>）的一个字节：本文件是并列的第二套，
///   只在 <see cref="BossBgm.OnCombatStart"/> 里加了一行分派、外加两个极小的状态发布/取值辅助。
///
/// 素材是 44.1 kHz / 16 bit / 立体声**裸 PCM**（无头文件），与
/// <c>BossBgm.LoadWatcherPcm</c> 的假设一致；本文件自带一份 <see cref="LoadPcm"/>，
/// 不去改观者那个方法。
/// </summary>
public static class SlyBgm
{
    // ══════════════════════════════════════════════════════════════════════
    // 常量
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>四段自制曲只给这一场用（三层静默猎手 3 号「华丽猎」）。</summary>
    internal const string EncounterEntry = "SILENT_GRAND_FINALE_BOSS_ENCOUNTER";

    /// <summary>她的「华丽收场」entry（`GrandFinale` → `GRAND_FINALE`）。</summary>
    private const string GrandFinaleEntry = "GRAND_FINALE";

    private const int SlyRate = 44100;

    /// <summary>
    /// 第 1~3 段的循环长度：4/4、**80 BPM**、18 小节 = 72 个四分音符 = 54.0000 s =
    /// **2 381 400 帧**（与 seg1~3.pcm 的裁剪长度一致）。前三段**必须**共用这一个值
    /// —— 它们之间是「切段不切位置」的硬切。
    /// </summary>
    private const int SlyBandLoopFrames = 2381400;

    /// <summary>
    /// 第 4 段（处决段）自己的循环长度：★ v0.2.1248 起 **24 小节** = 96 个四分音符 =
    /// 72.0000 s = **3 175 200 帧**（= 前 18 小节主旋律 + 后 6 小节繁复段，与 seg4.pcm 一致）。
    /// 它从 0 起播，所以可以比前三段长 ⇒ `LoopEnd` 必须**按每段自己的帧数**设。
    /// （旧值 22 小节 / 2 910 600 帧随 v0.2.1248 的 S4 重写一起退役。）
    /// </summary>
    private const int SlyFinaleLoopFrames = 3175200;

    /// <summary>每段自己的循环帧数（前三段相同，第四段更长）。</summary>
    private static readonly int[] SegLoopFrames =
    {
        SlyBandLoopFrames,     // seg1（抽牌堆 28~19，★ v0.2.1296）
        SlyBandLoopFrames,     // seg2（18~11）
        SlyBandLoopFrames,     // seg3（10~7）
        SlyFinaleLoopFrames,   // seg4（6~0，处决段）
    };

    private static readonly string[] SegRes =
    {
        "res://CharacterBosses/audio/custom/sly/seg1.pcm",   // 抽牌堆 28~19（★ v0.2.1296）
        "res://CharacterBosses/audio/custom/sly/seg2.pcm",   // 18~11
        "res://CharacterBosses/audio/custom/sly/seg3.pcm",   // 10~7
        "res://CharacterBosses/audio/custom/sly/seg4.pcm",   // 6~0（处决）
    };

    /// <summary>3→4 衔接：1.20 s 上行 Am 分解（A4→C5→E5→A5）的「登台聚光灯」。</summary>
    private const string TransRes = "res://CharacterBosses/audio/custom/sly/trans.pcm";

    /// <summary>4→1 洗牌过渡：1.00 s 下行 Am 分解（A5→E5→C5→A4），收得干净。</summary>
    private const string ShuffleRes = "res://CharacterBosses/audio/custom/sly/shuffle_trans.pcm";

    /// <summary>
    /// 「华丽收场」重击：**1.40 s**（v0.2.1237 加长；旧版 0.75 s）。
    /// 波形自带 **0.20 s 前置**（吸气 / 风声），低频冲击与「砸下去」的落点就在 0.20 s 处，
    /// 之后是低频下潜 78→32 Hz + 更长的金属非谐波残留。
    /// </summary>
    private const string HeavyRes = "res://CharacterBosses/audio/custom/sly/heavy.pcm";

    /// <summary>
    /// `heavy.pcm` 里「砸下去」那一刻在波形中的位置（秒）—— 素材自带的前置时间。
    /// 之所以放在波形里而不是靠引擎延时：0.20 s 的风声必须**先于**冲击响，
    /// 靠延时是排不出来的（延时只能整体推后）。
    /// </summary>
    private const double HeavyImpactAtSec = 0.35;

    /// <summary>
    /// 从「她开始打华丽收场」到**原版动画真正砸下去**的时长（秒）。
    ///
    /// 反编译依据（`MegaCrit.Sts2.Core.Models.Cards.GrandFinale.OnPlay`，0.111 / 0.113 / 0.115 一致）：
    /// <code>
    /// var vfx = NGrandFinaleVfx.Create(Owner.Creature);
    /// if (vfx != null) {
    ///     NCombatRoom.Instance?.CombatVfxContainer.AddChildSafely(vfx);
    ///     await Cmd.Wait(NGrandFinaleVfx.totalAnticipationDuration);      // ← 就是这一段
    /// }
    /// await DamageCmd.Attack(60).FromCard(...).WithHitVfxNode(NGrandFinaleImpactVfx.Create)
    ///                             .WithHitFx(null, null, "blunt_attack.mp3").Execute(ctx);
    /// </code>
    /// 而 `NGrandFinaleVfx` 的常量与 `PlaySequence` 时间轴是：
    /// `_spotlightDuration = 1.25`（聚光灯淡入）→ `_anticipationDuration = 0.25`（蓄力粒子）
    /// → `_slashDuration = 0.125`（挥砍粒子）→ **`NGame.ScreenShake(Strong)` + 伤害结算**
    /// ⇒ `totalAnticipationDuration = 1.25 + 0.25 + 0.125 = 1.625 s`。
    /// 也就是说：**出牌那一刻的重音比「真的砸下去」早 1.625 s**（用户口径：「重音有点提前了」）。
    ///
    /// ★★ v0.2.1254（用户第三次说「还是提前」）—— **先取证再改**：
    ///   实机日志（v0.2.1252，`HeavyImpactDelaySec = 1.72` / 落点 0.30）：
    ///   <code>
    ///   [18:19:50] 开始出「华丽收场」⇒ 重音**延后 1720 ms** 排程…素材在 +1420 ms 时起播
    ///   [18:19:52] 华丽收场重击 —— 到点播（排程到现在**实际经过 1432 ms，应为 1420 ms**）
    ///   </code>
    ///   ⇒ 排程链条本身**没有**任何多余的延迟/提前（误差只有 **+12 ms**，就是 Tick 的帧粒度），
    ///     所以「提前」不是我们漏了什么步骤，而是**口径**：原版动画真正的落点比 1.625 s 更晚。
    ///   按用户口径再往后推 0.18 s ⇒ **1.82 → 2.00 s**（要再调就只改这一个常量，
    ///   素材侧只有 `HeavyImpactAtSec` 必须与 `.tmp/acestep-sly-heavy3.py` 的 `IMPACT` 一致）。
    /// </summary>
    private const double HeavyImpactDelaySec = 2.00;

    /// <summary>
    /// 原版「肢解」（墨影幻灵的 30 点重击）的命中音效 —— 反编译
    /// `MegaCrit.Sts2.Core.Models.Monsters.Vantom` 的
    /// <c>_dismemberSfx</c>，经
    /// `DamageCmd.Attack(...).WithHitFx("vfx/vfx_giant_horizontal_slash", _dismemberSfx)` 播放。
    /// 我们**叠**在 `heavy.pcm` 上播（不是替代）：它提供「原版同款」的音色，
    /// 而 `heavy.pcm` 保证在任何 bank 加载情况下都一定响。
    /// </summary>
    private const string VantomDismemberSfx = "event:/sfx/enemy/enemy_attacks/vantom/vantom_dismember";

    /// <summary>前三段之间换段的淡出（硬切 + 旧段淡出兜底，避免爆音）。</summary>
    private const double FadeSec = 0.80;

    /// <summary>衔接开始前把当前段压掉用的快淡出（衔接期间原来的音乐不该继续响）。</summary>
    private const double QuickFadeSec = 0.25;

    /// <summary>
    /// 「华丽收场」重击后的**戛然而止**：0.18 s。用户口径是「重音之后戛然而止，
    /// 然后直接切回第一段」—— 0.18 s 短到听感上是「一刀切」，又不会硬停爆音。
    /// （只用于「把第 4 段压掉」；回第 1 段要等 <see cref="HeavySoloSec"/>。）
    /// </summary>
    private const double HeavyFadeSec = 0.18;

    /// <summary>
    /// ★★ v0.2.1254（用户：「重音……**半秒都没有**，应该持续至少一秒」）：重音之后
    /// **留给重音的独占时长**（秒）—— 这段时间里**别的什么都不响**，第 1 段要到这之后才回来。
    ///
    /// 查到的根因（不是播放器被掐）：`FireHeavy` 里第 4 段 0.18 s 淡出之后，
    /// `_pendingStartUsec = now + HeavyFadeSec` ⇒ **0.18 s 后第 1 段就以满音量（−6 dB）从头起**，
    /// 而 `heavy.pcm` 的落点在 **0.35 s** ⇒ 冲击那一刻背景音乐**已经回来了**，
    /// 一记单独的一次性素材被整段复音音乐盖掉，听感就是「响一下就没了」。
    /// 现在改成：第 4 段照旧 0.18 s 立刻掐（"戛然而止"不变），但第 1 段推迟到
    /// `HeavySoloSec` 之后才起 ⇒ 落点 0.35 s → 1.75 s 之间有 1.4 s 是**重音独奏**，
    /// 与素材侧「主冲击 + 厚体 hold 0.85 s、总长 3.6 s」（见 `.tmp/acestep-sly-heavy3.py`）对齐。
    /// 要再调长短就改这一个常量。
    /// </summary>
    private const double HeavySoloSec = 1.75;

    /// <summary>
    /// ★ v0.2.1254：`Stop()` 里「重音尾巴还在就别掐」的窗口。上一版是写死的 1.5 s，
    /// 而素材已经加长到 **3.6 s** ⇒ 战斗在 1.5 s 之后才结束时照样会被掐掉。
    /// 现在用「素材全长 + 0.2 s 余量」（拿不到长度就用 <see cref="HeavyTailKeepSecFallback"/>）。
    /// </summary>
    private const double HeavyTailKeepSecFallback = 3.80;

    /// <summary>衔接 / 重击之后与下一段只留这么多重叠（吃掉逐帧检测的 1~2 帧缝隙）。</summary>
    private const double TransOverlapSec = 0.05;

    /// <summary>
    /// ★ v0.2.1254：洗牌过渡（4→1）与**第 1 段起音**的**短交叉**（秒）。
    /// 与神格观那边的 `WatcherTransOverlapSec` 是同一个机制（衔接尾巴还没走完，下一段就已经起），
    /// 但那边是 0.05 s（只为吃缝隙），这里给 0.30 s —— 用户口径「降完音还是很高，不自然」，
    /// 所以让洗牌过渡最后那记低八度落点（A3/A2）与第 1 段的 E4 起音叠着走，接得自然。
    /// </summary>
    private const double ShuffleOverlapSec = 0.30;

    /// <summary>
    /// 「刚放完华丽收场」的锁定窗口：这段时间里**不要**再因为抽牌堆张数变化去做普通换段
    /// （重击 → 洗牌 → 回第 1 段这条链已经在 <see cref="_pendingStartUsec"/> 里排好了）。
    /// </summary>
    private const double AfterFinaleLockSec = 1.50;

    /// <summary>播放器音量 —— 与神格观那套完全一致（`-6 dB`），保证两条自制曲同一听感。</summary>
    private const float PlayerDb = -6f;

    // ★ v0.2.1252（用户 2026-12-14：「3 进 4 的衔接声音似乎太小了」）：
    //   一次性素材原本跟音乐同一个 PlayerDb（−6 dB），而衔接素材本身的 RMS 只有 −21.5 dB
    //   （比音乐床低 3 dB 多）⇒ 叠起来就是"听不清"。这里给三类素材各自的补偿：
    //   · 进/退段衔接 +5 dB（它要撑起"聚光灯"那一下）
    //   · 洗牌过渡 +4 dB
    //   · 重击 +2 dB（它本来就比音乐响 8 dB，再多会削波）
    //   ★★ v0.2.1254（用户：「3 进 4 的衔接声音还是小」）：`TransDb` 10 → **13 dB**。
    //   ⚠ 素材侧的 `trans.pcm` **没有**跟着提（`acestep-sly-trans.py` 的 `TRANS_RMS` 仍是 0.084
    //   = −21.5 dB）—— 按用户口径「二者取其一不要双加过头」，这里**只在播放侧 +3 dB**：
    //     最终播放电平 = trans.pcm RMS −21.5 dB + PlayerDb(−6) + TransDb(+13) = **−14.5 dB**
    //     （四段音乐床中位 −18.3 dB，播放侧 −6 dB ⇒ 床在 −24.3 dB）⇒ 衔接比音乐床**高 9.8 dB**，
    //     比 v0.2.1253（−17.5 dB）再高 3 dB。实测（`acestep-sly-trans.py`）：trans 峰值 **−3.54 dBFS**
    //     ⇒ 播放侧峰值 = −3.54 − 6 + 13 = **+3.46 dBFS**，会在 A5 落点那一记铃片瞬态上削顶；
    //     听感是更"顶"的聚光灯。仍嫌刺耳就把这里退回 11~12 dB（素材一个字节都不用动）。
    private const float TransDb = 13f;
    private const float ShuffleDb = 4f;
    private const float HeavyDb = 4f;

    // ══════════════════════════════════════════════════════════════════════
    // 运行期状态
    // ══════════════════════════════════════════════════════════════════════

    private static AudioStreamWav?[]? _segs;
    private static AudioStreamWav? _trans;
    private static AudioStreamWav? _shuffle;
    private static AudioStreamWav? _heavy;

    private static AudioStreamPlayer? _player;         // 当前段
    private static AudioStreamPlayer? _sfxPlayer;      // 衔接 / 洗牌过渡 / 重击
    private static AudioStreamPlayer? _fading;         // 正在淡出的上一段
    private static NRunMusicController? _controller;

    private static int _idx = -1;
    private static bool _active;
    private static object? _claimedCombat;

    private static long _fadeStartUsec;
    private static double _fadeLenSec = FadeSec;

    /// <summary>排好的「衔接/重击放完之后从 0 起哪一段」（0 = 没排）。</summary>
    private static long _pendingStartUsec;
    private static int _pendingBand = -1;
    private static string _pendingLog = string.Empty;

    /// <summary>最近一次「华丽收场」重击的时刻（<see cref="AfterFinaleLockSec"/> 用它）。</summary>
    private static long _finaleUsec;

    /// <summary>
    /// ★ v0.2.1237：**排好的重音**（还没响）。
    ///
    /// 她一出牌就播重音是错的 —— 原版动画要 1.625 s 才砸下去（见 <see cref="HeavyImpactDelaySec"/>）。
    /// 所以 <see cref="OnBossCardPlayed"/> 只**排程**，真正的「重音 + 戛然而止 + 回第 1 段」
    /// 由 <see cref="Tick"/> 到点执行（<see cref="_heavyAtUsec"/>）。
    /// 用每帧 Tick 而不是 `Task.Delay` / `SceneTreeTimer` 的理由：
    ///   · 本项目实测自建 Godot 回调（`_Process` / 计时器 signal）不可靠，而 `Tick` 挂在原版
    ///     `NStarCounter._Process` 上（每帧必到，见 `BossFrameTickPatch`）；
    ///   · 纯本机音频，不参与任何玩法结算 ⇒ 不影响联机确定性。
    /// </summary>
    private static bool _heavyArmed;
    private static long _heavyAtUsec;        // 到这一刻播 heavy.pcm（= 落点 − 素材前置）
    private static long _heavyArmedUsec;     // 排程那一刻（打「实际经过多少 ms」用）
    private static int _heavyArmedDraw = -1; // 排程时的抽牌堆张数（日志用）

    /// <summary>原版「肢解」事件排到与 `heavy.pcm` 的落点**同一刻**（它没有素材前置）。</summary>
    private static long _vantomAtUsec;

    /// <summary>
    /// 「华丽收场」重音**真正开始响**的时刻（v0.2.1237）。
    /// 用途：这一击常常就是致死一击 —— 战斗结束时 <see cref="Stop"/> 不要把还在响的重音尾巴掐掉。
    /// </summary>
    private static long _heavyFiredUsec;

    /// <summary>
    /// **「华丽收场之后按住第 1 段」**。
    ///
    /// 为什么必须有这一个闩：她打出「华丽收场」的那一刻抽牌堆是 **0 张**（那正是这张牌的
    /// 出牌条件），而 **洗牌要等她下一次抽牌**（`BossPiles.Draw` 里 `DrawPile.IsEmpty` 才
    /// `Reshuffle`）。所以重击 + 回第 1 段之后，抽牌堆还会在 **0~6 张（= 第 4 段）** 待一会儿 ——
    /// 没有这个闩，`Tick` 下一帧就会算出 `target = 3` 而 `_idx = 0`，
    /// 于是把 **3→4 衔接又播一遍**、第四段从头重来（用户口径明确否掉了这种「4→1 之后再 3→4」）。
    /// 现在：直到她的抽牌堆真的涨回去（`BandOf(draw) &lt;= 2`，也就是洗过牌了）才解除。
    /// </summary>
    private static bool _holdSeg1;

    /// <summary>兜底：按住超过这么久就强行解除（防止任何意外情况下永远停在第 1 段）。</summary>
    private const double HoldSeg1MaxSec = 30.0;

    private static int _lastDraw = -1;
    private static int _lastLoggedBand = -99;

    // ══════════════════════════════════════════════════════════════════════
    // 载入
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 把裸 PCM 包成可循环的 `AudioStreamWav`（无头文件，格式固定）。
    /// <paramref name="loopFrames"/> = 这一段的循环长度（帧）；0 = 不循环（衔接素材）。
    ///
    /// 这是 <c>BossBgm.LoadWatcherPcm</c> 的**并列副本**（观者那份一个字节都不动）。
    /// </summary>
    private static AudioStreamWav? LoadPcm(string resPath, bool loop, int loopFrames)
    {
        try
        {
            byte[]? bytes = Godot.FileAccess.GetFileAsBytes(resPath);
            if (bytes == null || bytes.Length < 4)
            {
                Logger.Log($"[CharBoss] BGM(华丽猎)：{System.IO.Path.GetFileName(resPath)} 读不到 ⇒ 放弃自制曲");
                return null;
            }
            var wav = new AudioStreamWav
            {
                Data = bytes,
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = SlyRate,
                Stereo = true,
            };
            if (loop)
            {
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopBegin = 0;
                // 16 bit 立体声 ⇒ 一帧 4 字节；素材比循环点长的话（渲染尾巴）不能按帧数越界
                int framesInData = bytes.Length / 4;
                wav.LoopEnd = loopFrames > 0 && loopFrames < framesInData ? loopFrames : framesInData;
            }
            return wav;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎)：PCM 载入失败 " + e.Message);
            return null;
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 接管
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>这一场是不是华丽猎。是就接管音乐并播第 1 段（由 <see cref="BossBgm.OnCombatStart"/> 调）。</summary>
    internal static void Begin(string? encounterEntry)
    {
        try
        {
            if (!string.Equals(encounterEntry, EncounterEntry, StringComparison.Ordinal)) return;

            // 多 Boss 同场时每只 Boss 的战斗开始钩子都会调进来 ⇒ 同一场只接管一次
            // （否则会把第 1 段从头切好几遍）。
            var combat = CurrentCombatState();
            if (_active && ReferenceEquals(_claimedCombat, combat))
            {
                Logger.Log("[CharBoss] BGM(华丽猎)：这一场已经接管过了 ⇒ 不重复切换");
                return;
            }

            var controller = BossBgm.FindControllerForLayers();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM(华丽猎)：没找到 NRunMusicController ⇒ 保持原版音乐");
                return;
            }

            var segs = new AudioStreamWav?[SegRes.Length];
            for (int i = 0; i < segs.Length; i++)
                segs[i] = LoadPcm(SegRes[i], loop: true, loopFrames: SegLoopFrames[i]);
            if (segs[0] == null)
            {
                Logger.Log("[CharBoss] BGM(华丽猎)：第一段载不出来 ⇒ 回退原版音乐");
                return;
            }

            // 已经有一场在跑的话先收干净（换遭遇 / 重开）
            if (_active) Stop("重新接管");

            try { controller.Call("StopMusic"); } catch { /* 版本差异不致命 */ }

            _controller = controller;
            _segs = segs;
            _trans = LoadPcm(TransRes, loop: false, loopFrames: 0);
            _shuffle = LoadPcm(ShuffleRes, loop: false, loopFrames: 0);
            _heavy = LoadPcm(HeavyRes, loop: false, loopFrames: 0);

            _active = true;
            _claimedCombat = combat;
            _idx = -1;
            _pendingStartUsec = 0;
            _pendingBand = -1;
            _pendingLog = string.Empty;
            _finaleUsec = 0;
            _heavyArmed = false;
            _heavyAtUsec = 0;
            _heavyArmedUsec = 0;
            _heavyArmedDraw = -1;
            _vantomAtUsec = 0;
            _heavyFiredUsec = 0;
            _holdSeg1 = false;
            _lastDraw = -1;
            _lastLoggedBand = -99;

            // 登记到 BossBgm 的通用状态里 —— 否则打死她时 `OnLastBossDied` 会因为
            // `_playing == null` 直接返回，**没有胜利音效**（那是老 bug，不能重犯）。
            BossBgm.PublishCustomClaim(SegRes[0]);

            PlaySegment(0, 0.0);
            _lastLoggedBand = 0;
            Logger.Log("[CharBoss] BGM(华丽猎)：《谢幕》接管成功，播第 1 段（抽牌堆 28~19）"
                       + (segs[3] == null ? "；⚠ 第四段素材缺失，进处决段将无声" : "")
                       + (_trans == null ? "；⚠ 3→4 衔接缺失，将直接跳第四段" : "")
                       + (_shuffle == null ? "；⚠ 洗牌过渡缺失，4→1 将直接跳回" : "")
                       + (_heavy == null ? "；⚠ 重击素材缺失，华丽收场只有原版事件" : ""));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 接管失败: " + e.Message);
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 分段
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 抽牌堆剩余张数 → 段索引。**边界严格按用户口径**：
    /// `28~19 → 0`、`18~11 → 1`、`10~7 → 2`、`6~0 → 3`
    /// （越界靠钳制：负数 / 超过 28 都落到最近的段）。
    ///
    /// ★★★ v0.2.1296（用户 2026-12-15）：「把音乐的分段改为 **28~19、18~11、10~7、6~0**」——
    ///   她卡组被削弱到 **28 张**（3 + 18 + 7，见 `GrandFinaleSilentScript.Deck()`），
    ///   抽牌堆满编就是 28 ⇒ 第 1 段从 `>= 19` 起算（旧口径 `23~16 / 15~10 / 9~7 / 6~0`
    ///   是 23 张牌组时代的，见 v0.2.1237）。
    /// </summary>
    internal static int BandOf(int drawCount)
        => drawCount >= 19 ? 0 : (drawCount >= 11 ? 1 : (drawCount >= 7 ? 2 : 3));

    /// <summary>段名（写日志用）。★ v0.2.1248 起带上**曲名**《谢幕》（自制曲的正式曲名）。</summary>
    private static string BandName(int band)
        => band == 0 ? "《谢幕》第 1 段（抽牌堆 28~19）"
         : band == 1 ? "《谢幕》第 2 段（18~11）"
         : band == 2 ? "《谢幕》第 3 段（10~7）"
                     : "《谢幕》第 4 段（6~0，处决）";

    /// <summary>换段；<paramref name="pos"/> = 从该播放位置开始（前三段之间保持位置一致）。</summary>
    private static void PlaySegment(int idx, double pos)
    {
        try
        {
            if (_segs == null || idx < 0 || idx >= _segs.Length) return;
            var stream = _segs[idx];
            if (stream == null) return;

            if (_player == null || !GodotObject.IsInstanceValid(_player))
            {
                _player = new AudioStreamPlayer { VolumeDb = PlayerDb };
                _controller?.AddChild(_player);
            }
            _player.Stream = stream;
            if (pos < 0) pos = 0;
            // 回绕按**目标段自己的**长度算：前三段之间切段时 pos 来自同一长度的时间轴
            // （所以「切段不切位置」仍然精确）；第四段更长，但它只从 0 起播。
            double segSec = (double)SegLoopFrames[idx] / SlyRate;
            if (pos > segSec) pos = 0;
            _player.Play((float)pos);
            _idx = idx;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 换段失败: " + e.Message);
        }
    }

    /// <summary>当前段的播放位置（秒）。</summary>
    private static double Position()
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player) && _player.Playing)
                return _player.GetPlaybackPosition();
        }
        catch { /* 忽略 */ }
        return 0.0;
    }

    /// <summary>她的抽牌堆剩余张数（拿不到返回 -1）。</summary>
    private static int DrawCountOf(Monsters.CharBossMonster? boss)
    {
        try
        {
            var pcs = boss?.Shadow?.PlayerCombatState;
            if (pcs == null) return -1;
            var pile = pcs.DrawPile;
            if (pile == null) return -1;
            return pile.Cards.Count;
        }
        catch { return -1; }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 三种切换路径
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// **3 → 4 的衔接**（用户要求「像神格观的进神格衔接」）：
    /// 当前段 0.25 s 快淡出 → 播 `trans.pcm`（1.20 s 上行「登台聚光灯」）→
    /// 衔接结束前 50 ms 让第四段**从 0** 起。
    /// </summary>
    private static void PlayEnterTransition(long now, int draw)
    {
        try
        {
            DetachCurrentForTransition(now, QuickFadeSec);
            double dur = 1.20;
            if (_trans != null)
            {
                PlaySfx(_trans, TransDb);
                try { dur = _trans.GetLength(); } catch { /* 用默认 */ }
            }
            if (dur <= 0.05) dur = 1.20;
            double lead = Math.Max(0.0, dur - TransOverlapSec);
            _pendingBand = 3;
            _pendingStartUsec = now + (long)(lead * 1_000_000.0);
            _pendingLog = $"3→4 衔接结束 ⇒ {BandName(3)}从头起";
            _idx = -1;
            Logger.Log($"[CharBoss] BGM(华丽猎)：3→4 衔接 —— 抽牌堆只剩 {draw} 张 ⇒ 播衔接 {dur:F2}s"
                       + "（上行 Am 分解「登台聚光灯」），之后第四段从头开始");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 3→4 衔接失败: " + e.Message);
        }
    }

    /// <summary>
    /// **洗牌导致的 4 → 1**（她打出大量攻击牌把牌堆抽空 ⇒ `BossPiles.Reshuffle` 把弃牌堆洗回去）：
    /// 当前段快淡出 → 播 `shuffle_trans.pcm`（1.00 s 下行、收得干净）→ 再起第 1 段。
    /// 与神格观「退神格」那条路同构。
    /// </summary>
    private static void PlayShuffleTransition(long now, int targetBand, int draw)
    {
        try
        {
            DetachCurrentForTransition(now, QuickFadeSec);
            double dur = 1.00;
            if (_shuffle != null)
            {
                PlaySfx(_shuffle, ShuffleDb);
                try { dur = _shuffle.GetLength(); } catch { /* 用默认 */ }
            }
            if (dur <= 0.05) dur = 1.00;
            // ★ v0.2.1254：与第 1 段的起音做一段**短交叉**（0.30 s）—— 以前只有 `TransOverlapSec`（0.05 s）
            //   那点"吃缝隙"的量，等于硬切。现在第 1 段在洗牌素材尾巴还剩 0.30 s 时就起来，
            //   两条叠着走完最后一段（洗牌过渡最后那记 A3/A2 落点 + 第 1 段的 E4 起音），
            //   听感从「弹一下然后跳回去」变成「从低处接上」。
            double lead = Math.Max(0.0, dur - ShuffleOverlapSec);
            _pendingBand = targetBand;
            _pendingStartUsec = now + (long)(lead * 1_000_000.0);
            _pendingLog = $"洗牌过渡结束 ⇒ {BandName(targetBand)}从头起（与第 1 段交叉 {ShuffleOverlapSec:0.00} s）";
            _idx = -1;
            Logger.Log($"[CharBoss] BGM(华丽猎)：洗牌过渡 —— 抽牌堆从第 4 段（≤6 张）跳回 {draw} 张"
                       + $"（她打出大量攻击牌把牌堆抽空 ⇒ 洗牌）⇒ 播下行过渡 {dur:F2}s，"
                       + $"之后{BandName(targetBand)}从头起");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 洗牌过渡失败: " + e.Message);
        }
    }

    /// <summary>
    /// **她开始打「华丽收场」** —— 由 `CharBossMonster.PlayOne` 在进入出牌窗口的那一刻调用
    /// （与 <c>PushPlayingEntry</c> 同一处，见 `CharBossMonster.cs`）。
    ///
    /// ★ v0.2.1237（用户口径：「重音过于短促，且有点儿提前了 …… 你要让**真的砸下去那一下子**
    ///   和重音重合」）：这里**不再当场播重音**，只把「重音 + 戛然而止 + 回第 1 段」这一整套
    ///   **排到原版动画的落点**（`HeavyImpactDelaySec = 1.625 s` 之后，见 <see cref="FireHeavy"/>）。
    ///   出牌瞬间只做两件不动声音的事：锁住「刚放完华丽收场」的时间戳、按住第 1 段。
    /// </summary>
    internal static void OnBossCardPlayed(Monsters.CharBossMonster? boss, string? entry)
    {
        if (!_active) return;
        try
        {
            if (!string.Equals(entry, GrandFinaleEntry, StringComparison.Ordinal)) return;
            if (!GrandFinaleSilentScript.IsGrandFinale(boss)) return;

            long now = (long)Godot.Time.GetTicksUsec();
            _finaleUsec = now;
            // 抽牌堆此刻还是 0 张（洗牌要等她下一次抽牌）⇒ 从他回第 1 段起到洗牌为止都按住第 1 段。
            _holdSeg1 = true;

            // 「砸下去」那一刻 = now + 1.625 s；heavy.pcm 自带 0.20 s 前置 ⇒ 素材要在 1.425 s 时起播。
            long impactAt = now + (long)(HeavyImpactDelaySec * 1_000_000.0);
            _heavyArmed = true;
            _heavyArmedUsec = now;
            _heavyAtUsec = now + (long)((HeavyImpactDelaySec - HeavyImpactAtSec) * 1_000_000.0);
            _heavyArmedDraw = DrawCountOf(boss);
            _vantomAtUsec = 0;

            Logger.Log("[CharBoss] BGM(华丽猎)：开始出「华丽收场」⇒ 重音**延后 "
                       + (int)(HeavyImpactDelaySec * 1000) + " ms** 排程"
                       + "（原版 NGrandFinaleVfx 动画 1.25+0.25+0.125 = " + HeavyImpactDelaySec.ToString("0.000")
                       + " s 才砸下去；素材自带 " + HeavyImpactAtSec.ToString("0.00")
                       + " s 前置风声 ⇒ 素材在 +" + (int)((HeavyImpactDelaySec - HeavyImpactAtSec) * 1000)
                       + " ms 时起播，冲击点与动画落点重合）"
                       + "；此刻抽牌堆 " + _heavyArmedDraw + " 张");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 华丽收场重击排程失败: " + e.Message);
        }
    }

    /// <summary>
    /// **重音真正响的那一刻**（由 <see cref="Tick"/> 到点调）：
    /// ① 播**重击**（自己合成的 `heavy.pcm`，落点 = 现在 + 0.20 s）+ 把原版「肢解」事件
    ///    再推 0.20 s 排到同一个落点；② 当前段 **0.18 s 快淡出 = 戛然而止**；
    /// ③ **不播任何衔接**，直接从 0 起第 1 段（切出第 4 段一定会洗牌 ⇒ 必然回第 1 段）。
    /// </summary>
    private static void FireHeavy(long now, int draw)
    {
        long elapsedMs = (now - _heavyArmedUsec) / 1000L;
        _heavyArmed = false;
        _heavyFiredUsec = now;
        _finaleUsec = now;                     // 锁定窗口从**落点**起算（淡出 → 回第 1 段这段）

        // ① 戛然而止：当前段摘到 _fading 上，0.18 s 压到 −80 dB
        DetachCurrentForTransition(now, HeavyFadeSec);

        // ② 重击（两个来源叠在一起；原版事件没有素材前置 ⇒ 再推 0.20 s 与落点重合）
        string sfxNote = "只有素材层（原版事件未播）";
        if (_heavy != null)
        {
            PlaySfx(_heavy, HeavyDb);
            // ★ v0.2.1252：长度与落点不再写死，跟着素材/常量走（用户两次说"太短、偏早"）
            double heavyLen = 0.0;
            try { heavyLen = _heavy.GetLength(); } catch { /* 取不到就不写长度 */ }
            sfxNote = "heavy.pcm（" + heavyLen.ToString("0.00") + " s，落点在 +"
                      + HeavyImpactAtSec.ToString("0.00") + " s，音量 +" + HeavyDb.ToString("0.0")
                      + " dB）+ 原版 vantom_dismember（同落点）";
        }
        _vantomAtUsec = now + (long)(HeavyImpactAtSec * 1_000_000.0);

        // ③ 不回衔接、直接回第 1 段 —— ★ v0.2.1254：要等**重音独奏**结束（`HeavySoloSec`）才回，
        //    以前是 0.18 s（= HeavyFadeSec）就回，第 1 段当场把这记重音的厚体盖掉（"半秒都没有"）。
        _pendingBand = 0;
        _pendingStartUsec = now + (long)(HeavySoloSec * 1_000_000.0);
        _pendingLog = "华丽收场重击之后 ⇒ 直接回第 1 段（4→1 不衔接）";
        _idx = -1;

        Logger.Log("[CharBoss] BGM(华丽猎)：华丽收场重击 —— 到点播（排程到现在实际经过 " + elapsedMs
                   + " ms，应为 " + (int)((HeavyImpactDelaySec - HeavyImpactAtSec) * 1000) + " ms）⇒ "
                   + sfxNote + "；第 4 段 " + HeavyFadeSec.ToString("0.00")
                   + " s 快淡出「戛然而止」，**重音独奏 " + HeavySoloSec.ToString("0.00")
                   + " s 之后**才回第 1 段（这一次 4→1 **不播衔接**）；此刻抽牌堆 " + draw + " 张");
    }

    // ══════════════════════════════════════════════════════════════════════
    // 每帧
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>每帧调用一次（挂在 `BossFrameTickPatch` 里，与 `WatcherLayersTick` 并列）。</summary>
    internal static void Tick(System.Collections.Generic.IReadOnlyList<Monsters.CharBossMonster>? bosses)
    {
        if (!_active) return;
        try
        {
            // 战斗结束 / 换了遭遇 ⇒ 本系统退场，交还原版
            if (!CombatInProgress()
                || !string.Equals(BossBgm.CurrentEncounterEntry, EncounterEntry, StringComparison.Ordinal))
            {
                Stop("战斗结束或遭遇变化");
                return;
            }

            // 找到她（本场只有一只华丽猎）
            Monsters.CharBossMonster? me = null;
            if (bosses != null)
            {
                foreach (var b in bosses)
                {
                    if (b == null) continue;
                    if (GrandFinaleSilentScript.IsGrandFinale(b)) { me = b; break; }
                }
            }
            if (me == null) return;

            int draw = DrawCountOf(me);
            long now = (long)Godot.Time.GetTicksUsec();
            TickFade(now);

            // ★ v0.2.1237：**排好的「华丽收场」重音到点就响**（排程见 OnBossCardPlayed）。
            //   放在最前面：到点这一刻要把「重音 + 戛然而止 + 回第 1 段」一次做完并排好下一段，
            //   这一帧后面的普通分段逻辑一律不参与（返回）。
            if (_heavyArmed && now >= _heavyAtUsec)
            {
                FireHeavy(now, draw);
                _lastDraw = draw;
                return;
            }

            // 原版「肢解」事件（`event:/sfx/enemy/enemy_attacks/vantom/vantom_dismember`）
            // 没有素材前置 ⇒ 比 heavy.pcm 晚 0.20 s，排到**同一个落点**才响。
            if (_vantomAtUsec > 0 && now >= _vantomAtUsec)
            {
                _vantomAtUsec = 0;
                try
                {
                    MegaCrit.Sts2.Core.Commands.SfxCmd.Play(VantomDismemberSfx, 0.75f);
                    Logger.Log("[CharBoss] BGM(华丽猎)：重音落点 —— 原版「肢解」事件同刻播出"
                               + "（heavy.pcm 的 0.20 s 前置刚好走到冲击点）");
                }
                catch (Exception se)
                {
                    Logger.Log("[CharBoss] BGM(华丽猎) 原版「肢解」事件播放失败（只留素材层）: " + se.Message);
                }
            }

            // ① 有排好的「衔接/重击之后从 0 起某段」⇒ 等它到点
            if (_pendingStartUsec > 0)
            {
                if (now < _pendingStartUsec) return;
                _pendingStartUsec = 0;
                int band = _pendingBand >= 0 ? _pendingBand : 0;
                _pendingBand = -1;
                StartSegmentWithFade(band, 0.0, now);
                _lastLoggedBand = band;
                Logger.Log($"[CharBoss] BGM(华丽猎)：{_pendingLog}（此刻抽牌堆 {draw} 张）");
                _pendingLog = string.Empty;
                _lastDraw = draw;
                return;
            }

            if (draw < 0) return;

            // ② 华丽收场之后：她的抽牌堆还停在 0~6 张（洗牌要等她下一次抽牌），
            //    这段时间**按住第 1 段**，否则下一帧就会把 3→4 衔接又播一遍。
            if (_holdSeg1)
            {
                bool released;
                if (BandOf(draw) <= 2)
                {
                    released = true;      // 洗过牌了（张数涨回 7 张以上）
                }
                else if (now - _finaleUsec > (long)(HoldSeg1MaxSec * 1_000_000.0))
                {
                    released = true;      // 兜底：别永远停在第 1 段
                }
                else
                {
                    _lastDraw = draw;
                    return;
                }
                if (released)
                {
                    _holdSeg1 = false;
                    Logger.Log($"[CharBoss] BGM(华丽猎)：抽牌堆回到 {draw} 张 ⇒ 解除「华丽收场后按住第 1 段」，"
                               + "恢复正常分段");
                }
            }

            int target = BandOf(draw);

            // ③ 4→1：洗牌（她打出大量攻击牌把牌堆抽空）—— 重击那条路已经在 ① 里排好了，这里只处理洗牌
            if (_idx == 3 && target <= 2)
            {
                if (now - _finaleUsec < (long)(AfterFinaleLockSec * 1_000_000.0))
                {
                    _lastDraw = draw;
                    return;                       // 刚放完华丽收场：交给 ①
                }
                PlayShuffleTransition(now, target, draw);
                _lastDraw = draw;
                return;
            }

            // ④ 3→4：要衔接
            if (target == 3 && _idx >= 0 && _idx <= 2)
            {
                PlayEnterTransition(now, draw);
                _lastDraw = draw;
                return;
            }

            // ⑤ 前三段之间：直接切，但**切到同一播放位置**（同一时间轴、同一主旋律）
            if (target == _idx)
            {
                _lastDraw = draw;
                return;
            }
            if (_idx >= 0 && _idx <= 2 && target <= 2)
            {
                double pos = Position();
                PlaySegment(target, pos);
                LogBand(target, draw, "切段不切位置（主旋律连续，只多一个声部）");
            }
            else
            {
                // 兜底（例如 _idx == -1 却没有任何待启动）
                StartSegmentWithFade(target, 0.0, now);
                LogBand(target, draw, "兜底换段（从头起）");
            }
            _lastDraw = draw;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 每帧检查失败: " + e.Message);
        }
    }

    private static void LogBand(int band, int draw, string how)
    {
        // 只在段号真的变了时打（同一段里抽牌堆一直在掉，不该刷屏）
        if (band == _lastLoggedBand) return;
        _lastLoggedBand = band;
        Logger.Log($"[CharBoss] BGM(华丽猎)：切到{BandName(band)} —— 抽牌堆 {draw} 张（{how}）");
    }

    // ══════════════════════════════════════════════════════════════════════
    // 播放器 / 淡出工具
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>播一次性素材（衔接 / 洗牌过渡 / 重击）—— 用独立的播放器，不打断当前段。</summary>
    private static void PlaySfx(AudioStreamWav stream, float extraDb = 0f)
    {
        try
        {
            if (_sfxPlayer == null || !GodotObject.IsInstanceValid(_sfxPlayer))
            {
                _sfxPlayer = new AudioStreamPlayer { VolumeDb = PlayerDb + extraDb };
                _controller?.AddChild(_sfxPlayer);
            }
            try { _sfxPlayer.Stop(); } catch { /* 忽略 */ }
            _sfxPlayer.VolumeDb = PlayerDb + extraDb;   // ★ 三类素材各自补偿（见 TransDb/ShuffleDb/HeavyDb）
            _sfxPlayer.Stream = stream;
            _sfxPlayer.Play();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 一次性素材播放失败: " + e.Message);
        }
    }

    /// <summary>
    /// 衔接/重击专用：把当前正在播的那一段摘到 `_fading` 上做**快淡出**，`_player` 让位
    /// （衔接之后的新段会重新建一个）。用户口径：衔接期间原来的音乐不该还在响。
    /// </summary>
    private static void DetachCurrentForTransition(long now, double fadeSec)
    {
        try
        {
            if (_player == null || !GodotObject.IsInstanceValid(_player) || !_player.Playing)
            {
                _player = null;
                return;
            }
            if (_fading != null && GodotObject.IsInstanceValid(_fading))
            {
                try { _fading.Stop(); _fading.QueueFree(); } catch { /* 忽略 */ }
            }
            _fading = _player;
            _fadeStartUsec = now;
            _fadeLenSec = fadeSec;
            _player = null;
        }
        catch { _player = null; }
    }

    /// <summary>换段并让上一段淡出（衔接/重击之后、以及兜底换段用）。</summary>
    private static void StartSegmentWithFade(int idx, double pos, long now)
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player) && _player.Playing)
            {
                if (_fading != null && GodotObject.IsInstanceValid(_fading))
                {
                    try { _fading.Stop(); _fading.QueueFree(); } catch { /* 忽略 */ }
                }
                _fading = _player;
                _fadeStartUsec = now;
                _fadeLenSec = FadeSec;
                _player = null;
            }
            PlaySegment(idx, pos);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(华丽猎) 淡入淡出失败: " + e.Message);
        }
    }

    /// <summary>逐帧把 `_fading` 压到 −80 dB 然后回收（每帧都会调）。</summary>
    private static void TickFade(long now)
    {
        if (_fading == null) return;
        try
        {
            if (!GodotObject.IsInstanceValid(_fading)) { _fading = null; return; }
            double t = (now - _fadeStartUsec) / 1_000_000.0 / Math.Max(0.01, _fadeLenSec);
            if (t >= 1.0)
            {
                try { _fading.Stop(); _fading.QueueFree(); } catch { /* 忽略 */ }
                _fading = null;
                return;
            }
            _fading.VolumeDb = PlayerDb - (float)(74.0 * t);
        }
        catch { _fading = null; }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 退场
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>本系统退场：停播放器、清状态（不影响原版音乐控制器）。</summary>
    internal static void Stop(string reason)
    {
        if (!_active) return;
        _active = false;
        // ★ v0.2.1237：「华丽收场」这一击常常是**致死一击** —— 战斗结束时重音可能刚响（尾巴 1.40 s
        //   还没走完），这时**不要**把它掐掉（用户要的就是「砸下去」那一下，哪怕玩家当场死了）。
        //   播放器节点留着（不 QueueFree）：下一次 PlaySfx 会原样复用（`Stop()` + 换 Stream 再 `Play()`），
        //   不会堆积节点；`Begin` 重新接管时若它已空转完，也只是闲置一个 AudioStreamPlayer。
        bool keepHeavyTail = false;
        try
        {
            // ★ v0.2.1254：窗口跟着素材长度走（v0.2.1253 写死 1.5 s，而素材已 3.6 s）。
            double keepSec = HeavyTailKeepSecFallback;
            try
            {
                if (_heavy != null)
                {
                    double len = _heavy.GetLength();
                    if (len > 0.2) keepSec = len + 0.2;
                }
            }
            catch { /* 取不到长度就用兜底值 */ }
            keepHeavyTail = _heavyFiredUsec > 0
                            && (long)Godot.Time.GetTicksUsec() - _heavyFiredUsec < (long)(keepSec * 1_000_000.0);
        }
        catch { keepHeavyTail = false; }
        try { if (_player != null && GodotObject.IsInstanceValid(_player)) { _player.Stop(); _player.QueueFree(); } } catch { /* 忽略 */ }
        if (!keepHeavyTail)
        {
            try { if (_sfxPlayer != null && GodotObject.IsInstanceValid(_sfxPlayer)) { _sfxPlayer.Stop(); _sfxPlayer.QueueFree(); } } catch { /* 忽略 */ }
            _sfxPlayer = null;
        }
        else if (_sfxPlayer != null && !GodotObject.IsInstanceValid(_sfxPlayer)) _sfxPlayer = null;
        try { if (_fading != null && GodotObject.IsInstanceValid(_fading)) { _fading.Stop(); _fading.QueueFree(); } } catch { /* 忽略 */ }
        _player = null;
        // ⚠ 重音尾巴还在时**保留引用**（否则节点失去引用的同时又没 QueueFree ⇒ 白留在 _controller 下面）
        if (!keepHeavyTail) _sfxPlayer = null;
        _fading = null;
        _segs = null;
        _trans = null;
        _shuffle = null;
        _heavy = null;
        _controller = null;
        _idx = -1;
        _claimedCombat = null;
        _pendingStartUsec = 0;
        _pendingBand = -1;
        _pendingLog = string.Empty;
        _finaleUsec = 0;
        _heavyArmed = false;
        _heavyAtUsec = 0;
        _heavyArmedUsec = 0;
        _heavyArmedDraw = -1;
        _vantomAtUsec = 0;
        _heavyFiredUsec = 0;
        _holdSeg1 = false;
        _lastDraw = -1;
        _lastLoggedBand = -99;
        Logger.Log($"[CharBoss] BGM(华丽猎)：四段音乐退场（{reason}）");
    }

    /// <summary>现在是否处在任何战斗里（原版 <c>CombatManager.IsInProgress</c>）。</summary>
    private static bool CombatInProgress()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true; }
        catch { return false; }
    }

    /// <summary>当前这一份战斗状态（只当「这是哪一场」的身份用）。</summary>
    private static object? CurrentCombatState()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState(); }
        catch { return null; }
    }
}
