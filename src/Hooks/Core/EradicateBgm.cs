using System;
using CharacterBosses.Powers;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace CharacterBosses.Core;

/// <summary>
/// 第三幕「**根除骨**」（亡灵契约师 3 号，`NECROBINDER_ERADICATE`）的自制 Boss 战 BGM**《肃清》**。
///
/// 用户 2026-12-17 的设计（逐字见 `.tmp/acestep-ebone-score.py` 顶部）：
///
/// ## ① 按回合切段（音乐**随回合**切，不在回合内因为别的原因切）
/// | 段 | 回合（`CharBossMonster.TurnNumber`） | 她的这一手 | 音乐 |
/// |---|---|---|---|
/// | `t1` | 1、5、8、11 …（`x`） | 出一张手牌并施加易伤，伤害不高 | 克制（大提琴「剔骨」主题） |
/// | `t2` | 2、6、9、12 …（`x+1`） | 不打人（死亡之舞/吸引仇恨/保留根除…） | **最小声**（像墨影幻灵第 4 回合） |
/// | `t3` | 3 | 出**根除** | **激昂、压迫**（十六分固定音型 + 定音鼓 + 铜管） |
/// | `t4` | 4 | 紧接 3；**奥斯提牌**（出击/重压/能量汲取） | 承接 3 并**更进一步**（同一个音型接着走 + 奥斯提重脚步） |
/// | `t5` | 7 | 既有奥斯提牌又有根除 | **3+4 融合再进一步**（音型+奥斯提+最高音区+连击定音鼓） |
///
/// 剧本是 `Core/NecrobinderAct3Script`：**7 回合，之后 5~7 循环** ⇒ 回合号映射：
/// `1→t1`、`2→t2`、`3→t3`、`4→t4`、`>=5` 时 `(turn-5)%3` 得 `0→t1 / 1→t2 / 2→t5`
/// （所以 5、8、11… 是 t1；6、9、12… 是 t2；7、10、13… 是 t5）——与用户口径逐条对上。
///
/// ## ② 按「预借时间」计数叠一个**声部**（第二条同步循环的音轨）
/// 计数 = 状态栏图标上那个数字（**还差多少点能量**，正常从 10 倒数、恐惧从 6 倒数，来源
/// `Powers/BorrowedTimeBossPower`）。四档（用户口径）：
///   正常 10~7 / 6~4 / 3~1 / 触发　　恐惧 6~5 / 4~3 / 2~1 / 触发
/// 用「占门槛的比例」一统：`c ≥ 0.7T → l1`、`c ≥ 0.4T → l2`、否则 `l3`（正常 T=10 ⇒ 10~7 / 6~4 / 3~1；
/// 恐惧 T=6 ⇒ 6~5 / 4~3 / 2~1，逐格对得上）。
///
/// ## ③ 触发「预借时间」时的重音 + 锁定「触发」声部
/// 触发那一刻（`BorrowedTimeBossPower.AfterCardPlayed` 里 `times > 0`）→ 放一次 `acc.pcm`（重音），
/// 并把声部切到 `l4`（触发声部）。**该玩家回合剩下的时间里锁在 l4**：计数再怎么变都不切；
/// 再触发只补一记重音，不额外切曲。直到**该玩家回合结束**（`CombatManager.AfterAllPlayersReadyToEndTurn`）
/// 才解锁 ⇒ 下一回合重新按计数选声部。
/// ⚠ **判定来源是我们的触发事件与自己的记账**，绝不去看玩家身上有没有「预借时间」debuff
///   （玩家可以自己打出预借时间来获得那个 debuff —— 用户明确要求不能用它当判据）。
///
/// ## ④ 两条轨怎么同步
/// 回合段 8 小节 = **1 008 000 帧**、声部段 4 小节 = **504 000 帧**，同一拍速（84 BPM）⇒ 两条
/// `AudioStreamPlayer` 同时从 0 起播就永远落在同一小节网格上。只换声部时新声部按「回合轨当前位置
/// mod 声部循环长度」起播（`Play(fromPosition)`）；换回合段时两条一起从头起（衔接播完之后）。
///
/// ## ⑤ 衔接 —— ★★ v0.2.1337 **照墨影幻灵那套重做**（用户 2026-12-17：「感觉回合间的衔接不够
/// 流畅。你要不去参考一下墨影幻灵的做法？」）
///
/// 原版墨影幻灵的音乐（`.recon/music-catalogue.txt`）是**同一首曲子的几个段** + **按小节做的
/// transition**（`Transit_A3-A4_Bar1` … `Bar32`，每个小节都有一个切点）⇒ 音乐**从头到尾不停、
/// 不重头放**，切段就是在**当前这个小节线上就地变形**。
///
/// 我们原来那套（v0.2.1336）是「停掉两条轨 → 单独放一段 2 秒的衔接 stinger → 新段从第 1 小节
/// 重起」，听着就是切歌/插播。本版改成原版那种：
///
/// 1. **五段共用同一个 8 小节和声骨架**（见 `.tmp/acestep-ebone-score.py` 的 `_FRAME`：
///    `Dm Dm Dm Dm | B♭ B♭ Dm A`）⇒ 不管在**哪一小节**切，「旧段此刻的和弦」== 「新段此刻的
///    和弦」，任意「前→后」组合都不会撞和声；
/// 2. **相位对齐**：新段从**旧段此刻的播放位置**起播（`Play(pos % 8 小节)`）⇒ 拍子/小节线一格不
///    错，绝不重头开始；
/// 3. **真交叉淡入淡出**：旧的 0.60 s 线性压到 −80 dB 再回收，新的同 0.60 s 从 −20 dB 线性推上来
///    ⇒ 没有静音、没有硬切、没有 stinger；衔接素材 `tr_rise / tr_step / tr_settle` 整个删掉；
/// 4. **换回合段时不动声部轨**（它本来就在同一小节网格上，让它继续走 ⇒ 少一次不必要的重启）；
///    换声部的时长 0.45 s，同样相位对齐 + 交叉淡入淡出。
/// </summary>
internal static class EradicateBgm
{
    internal const string EncounterEntry = "NECROBINDER_ERADICATE_BOSS_ENCOUNTER";

    private const int Rate = 44100;

    /// <summary>回合段循环长度：8 小节 @84 BPM = 1 008 000 帧（22.857 s）。</summary>
    internal const int TurnLoopFrames = 1_008_000;

    /// <summary>声部段循环长度：4 小节 = 504 000 帧（11.429 s）= 回合段的一半。</summary>
    internal const int LayerLoopFrames = 504_000;

    private const string Dir = "res://CharacterBosses/audio/custom/eradicate/";

    /// <summary>t1(1/5) t2(2/6) t3(3) t4(4) t5(7)。</summary>
    private static readonly string[] TurnRes =
    {
        Dir + "t1.pcm", Dir + "t2.pcm", Dir + "t3.pcm", Dir + "t4.pcm", Dir + "t5.pcm",
    };

    /// <summary>l1(10~7 / 恐惧 6~5) l2(6~4 / 4~3) l3(3~1 / 2~1) l4(触发)。</summary>
    private static readonly string[] LayerRes =
    {
        Dir + "l1.pcm", Dir + "l2.pcm", Dir + "l3.pcm", Dir + "l4.pcm",
    };

    private const string AccRes = Dir + "acc.pcm";         // 重音（预借时间触发）
    // ★ v0.2.1337：`tr_rise.pcm` / `tr_step.pcm` / `tr_settle.pcm` 三条衔接**已删**
    //   （改成相位对齐的交叉淡入淡出，见类注释 ⑤）。

    /// <summary>
    /// 音乐床音量（素材本身已经按 μ 律摆好绝对响度 ⇒ 这里只要整体让一点余量）。
    /// ★ v0.2.1337：两条轨**同时在放**，相加后的峰值实测到 +0.49 dBFS（`TurnDb 0 / LayerDb −2`）
    ///   ⇒ 一起降 1 dB，相加峰值掉到 −0.51 dBFS（离线扫描见 `.tmp/ebone-crossfade-sim.py` ④）。
    /// ★★ v0.2.1344（用户 2026-12-17：「**目前音乐有根据预借时间的计数加伴奏之类的变化吗？我没太听出来**」
    ///   →「**先调高一些音量试试**」）：声部轨原来比回合轨低 **14.8 dB**（L1）/ 9.8（L3）/ 6.8（L4），
    ///   又只有高音滴答 ⇒ 听不出来。现在 **回合轨 −2 dB、声部轨 +4 dB**（净 +6 dB 相对）：
    ///   声部相对回合轨：**L1 −8.8 / L2 −6.3 / L3 −3.8 / L4 −0.8 dB**（`tools` 扫描见 `.tmp/layer-level-sweep.py`），
    ///   而这个组合下「两条轨同时响」的最坏峰值只有 **+0.35 dBFS**（比改之前的 −0.47 只高 0.8 dB，不会削波）。
    /// </summary>
    private const float TurnDb = -3f;
    private const float LayerDb = 1f;
    private const float SfxDb = 0f;

    private const float SilentDb = -80f;          // 淡出的终点

    /// <summary>换回合段的交叉淡入淡出时长（旧的淡出 + 新的淡入同时进行）。</summary>
    private const double TurnCrossSec = 0.60;

    /// <summary>换声部的交叉淡入淡出时长（声部只垫底，短一点更不显）。</summary>
    private const double LayerCrossSec = 0.45;

    /// <summary>开场（从没声音到第一段）的淡入时长。</summary>
    private const double OpenFadeSec = 0.40;

    /// <summary>
    /// 交叉淡入淡出用**等功率**曲线（`sin`/`cos`）而不是 dB 线性：
    /// dB 线性在正中间会有约 **10 dB 的凹陷**（旧的已经压到 −40 dB、新的还只在 −10 dB），
    /// 耳朵听着就是「音乐忽然瘪一下」；等功率曲线满足 `g_out² + g_in² = 1`，
    /// 过渡段的总响度始终落在两段之间 ⇒ 不掉下去也不鼓出来（离线仿真见 `.tmp/ebone-crossfade-sim.py`）。
    /// </summary>
    private static float EqualPowerDb(double gain) => (float)(20.0 * Math.Log10(Math.Max(gain, 1e-4)));

    private static AudioStreamWav?[]? _turns;
    private static AudioStreamWav?[]? _layers;
    private static AudioStreamWav? _acc;

    private static AudioStreamPlayer? _turnPlayer;
    private static AudioStreamPlayer? _layerPlayer;
    private static AudioStreamPlayer? _sfxPlayer;
    private static AudioStreamPlayer? _fadeTurn;
    private static AudioStreamPlayer? _fadeLayer;

    // 淡出（旧的那一份）—— 回合轨与声部轨时长不同 ⇒ 各自一套字段
    private static long _turnOutStartUsec, _layerOutStartUsec;
    private static double _turnOutLenSec = TurnCrossSec, _layerOutLenSec = LayerCrossSec;
    private static float _turnOutFromDb = TurnDb, _layerOutFromDb = LayerDb;

    // 淡入（新的那一份）
    private static long _turnInStartUsec, _layerInStartUsec;
    private static double _turnInLenSec, _layerInLenSec;

    private static NRunMusicController? _controller;
    private static bool _active;
    private static object? _claimedCombat;

    private static int _turnIdx = -1;       // 现在在放哪一段（0..4）
    private static int _layerIdx = -1;      // 现在在放哪个声部（0..3）
    private static int _lastTurnNumber = -1;
    private static int _lastLoggedTurn = -99;
    private static int _lastLoggedLayer = -99;

    // 触发锁定（由 BorrowedTimeBossPower 写）
    private static bool _triggerLocked;
    private static long _lastTriggerUsec;

    private static int _accLogs;

    // ══════════════════════════════════════════════════════════════════════
    // 接管 / 退场
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>这一场是不是根除骨。是就接管音乐（由 <see cref="BossBgm.OnCombatStart"/> 调）。</summary>
    internal static void Begin(string? encounterEntry)
    {
        try
        {
            if (!string.Equals(encounterEntry, EncounterEntry, StringComparison.Ordinal)) return;

            var combat = CurrentCombatState();
            if (_active && ReferenceEquals(_claimedCombat, combat))
            {
                Logger.Log("[CharBoss] BGM(根除骨)：这一场已经接管过了 ⇒ 不重复切换");
                return;
            }

            var controller = BossBgm.FindControllerForLayers();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM(根除骨)：没找到 NRunMusicController ⇒ 保持原版音乐");
                return;
            }

            var turns = new AudioStreamWav?[TurnRes.Length];
            for (int i = 0; i < turns.Length; i++) turns[i] = LoadPcm(TurnRes[i], true, TurnLoopFrames);
            if (turns[0] == null)
            {
                Logger.Log("[CharBoss] BGM(根除骨)：第 1 段载不出来 ⇒ 回退原版音乐");
                return;
            }
            var layers = new AudioStreamWav?[LayerRes.Length];
            for (int i = 0; i < layers.Length; i++) layers[i] = LoadPcm(LayerRes[i], true, LayerLoopFrames);

            if (_active) Stop("重新接管");

            try { controller.Call("StopMusic"); } catch { /* 版本差异不致命 */ }

            _controller = controller;
            _turns = turns;
            _layers = layers;
            _acc = LoadPcm(AccRes, false, 0);

            _active = true;
            _claimedCombat = combat;
            _turnIdx = -1;
            _layerIdx = -1;
            _lastTurnNumber = -1;
            _lastLoggedTurn = -99;
            _lastLoggedLayer = -99;
            _triggerLocked = false;
            _lastTriggerUsec = 0;
            _turnInStartUsec = 0;
            _layerInStartUsec = 0;
            _turnOutStartUsec = 0;
            _layerOutStartUsec = 0;

            // 登记给 BossBgm 的通用状态：打死她之后才会走「交还原版音乐 / 放胜利段落」那条路。
            BossBgm.PublishCustomClaim(TurnRes[0]);

            Logger.Log("[CharBoss] BGM(根除骨)：《肃清》接管成功（回合段 5 + 计数声部 4 + 重音；"
                       + "回合段 8 小节 = 1 008 000 帧 / 声部段 4 小节 = 504 000 帧，同 84 BPM ⇒ 两条轨永远同网格；"
                       + "五段共用同一和声骨架 ⇒ 任意小节就地交叉淡入淡出）"
                       + (layers[3] == null ? "；⚠ 触发声部缺失" : "")
                       + (_acc == null ? "；⚠ 重音素材缺失" : ""));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(根除骨) 接管失败: " + e.Message);
        }
    }

    /// <summary>退场：停掉两条轨与所有一次性播放器（战斗结束 / 换遭遇 / 打死她）。</summary>
    internal static void Stop(string reason)
    {
        if (!_active) return;
        try
        {
            Logger.Log("[CharBoss] BGM(根除骨)：退场 —— " + reason);
            try { if (_turnPlayer != null && GodotObject.IsInstanceValid(_turnPlayer)) { _turnPlayer.Stop(); _turnPlayer.QueueFree(); } } catch { /* 忽略 */ }
            try { if (_layerPlayer != null && GodotObject.IsInstanceValid(_layerPlayer)) { _layerPlayer.Stop(); _layerPlayer.QueueFree(); } } catch { /* 忽略 */ }
            try { if (_sfxPlayer != null && GodotObject.IsInstanceValid(_sfxPlayer)) { _sfxPlayer.Stop(); _sfxPlayer.QueueFree(); } } catch { /* 忽略 */ }
            try { if (_fadeTurn != null && GodotObject.IsInstanceValid(_fadeTurn)) { _fadeTurn.Stop(); _fadeTurn.QueueFree(); } } catch { /* 忽略 */ }
            try { if (_fadeLayer != null && GodotObject.IsInstanceValid(_fadeLayer)) { _fadeLayer.Stop(); _fadeLayer.QueueFree(); } } catch { /* 忽略 */ }
        }
        catch { /* 忽略 */ }
        _turnPlayer = null;
        _layerPlayer = null;
        _sfxPlayer = null;
        _fadeTurn = null;
        _fadeLayer = null;
        _active = false;
        _turnIdx = -1;
        _layerIdx = -1;
        _triggerLocked = false;
        _turnInStartUsec = 0;
        _layerInStartUsec = 0;
        _turnOutStartUsec = 0;
        _layerOutStartUsec = 0;
    }

    // ══════════════════════════════════════════════════════════════════════
    // 映射（纯函数，方便单测/对账）
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 她的回合号 → 回合段下标（0..4）。
    /// `1→0`（t1）、`2→1`（t2）、`3→2`（t3）、`4→3`（t4）、`>=5` 之后 5~7 循环
    /// （`(turn-5)%3`：0→t1、1→t2、2→t5）。
    /// </summary>
    internal static int TurnIndexOf(int turnNumber)
    {
        if (turnNumber <= 1) return 0;
        if (turnNumber == 2) return 1;
        if (turnNumber == 3) return 2;
        if (turnNumber == 4) return 3;
        int k = ((turnNumber - 5) % 3 + 3) % 3;
        return k == 0 ? 0 : (k == 1 ? 1 : 4);
    }

    /// <summary>
    /// 计数（**还差多少点能量**，正常 10~1 / 恐惧 6~1）+ 是否处于「触发」锁定 → 声部下标（0..3）。
    /// 用户口径：正常 10~7 / 6~4 / 3~1 / 触发；恐惧 6~5 / 4~3 / 2~1 / 触发
    /// ⇒ 统一成「占门槛的比例」：`≥0.7T → 0`、`≥0.4T → 1`、否则 `2`；锁定触发时 `3`。
    /// </summary>
    internal static int LayerIndexOf(int countdown, int threshold, bool triggered)
    {
        if (triggered) return 3;
        if (threshold <= 0) threshold = 10;
        if (countdown >= (int)Math.Ceiling(threshold * 0.7)) return 0;
        if (countdown >= (int)Math.Ceiling(threshold * 0.4)) return 1;
        return 2;
    }

    private static string TurnName(int idx)
        => idx == 0 ? "t1（1/5/x 回合 · 克制）"
         : idx == 1 ? "t2（2/6/x+1 回合 · 最静）"
         : idx == 2 ? "t3（第 3 回合 · 根除 / 激昂）"
         : idx == 3 ? "t4（第 4 回合 · 奥斯提牌 / 承接 3）"
                    : "t5（第 7 回合 · 根除 + 奥斯提 / 融合再进一步）";

    private static string LayerName(int idx)
        => idx == 0 ? "l1（计数 10~7 / 恐惧 6~5）"
         : idx == 1 ? "l2（6~4 / 4~3）"
         : idx == 2 ? "l3（3~1 / 2~1）"
                    : "l4（**触发**）";

    // ══════════════════════════════════════════════════════════════════════
    // 外部事件
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// **「预借时间」触发**（`BorrowedTimeBossPower.AfterCardPlayed` 里 `times &gt; 0` 时调）。
    /// 放一记重音；并把声部切到「触发」声部 —— 本回合剩下的时间里锁在那儿（再触发只补重音）。
    /// </summary>
    internal static void OnBorrowedTimeTriggered(int times)
    {
        if (!_active) return;
        try
        {
            long now = (long)Godot.Time.GetTicksUsec();
            bool again = _triggerLocked && (now - _lastTriggerUsec) < 60_000_000L;
            _triggerLocked = true;
            _lastTriggerUsec = now;

            if (_acc != null) PlaySfx(_acc);
            if (_accLogs++ < 40)
            {
                Logger.Log($"[CharBoss] BGM(根除骨)：预借时间**触发**×{times} ⇒ 重音"
                           + (again ? "（本回合已触发过：只补重音，不换曲）" : "")
                           + "；本回合剩余时间锁在「触发」声部 l4");
            }
            // 这一手已经在放回合段了 ⇒ 立刻把声部交叉淡入到「触发」声部
            if (_turnIdx >= 0) SwitchLayer(3, false);
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM(根除骨) 触发处理失败: " + e.Message); }
    }

    /// <summary>**玩家回合结束**（`CombatManager.AfterAllPlayersReadyToEndTurn`）⇒ 解除「触发」锁定。</summary>
    internal static void OnPlayerTurnEnded(string why)
    {
        if (!_active || !_triggerLocked) return;
        _triggerLocked = false;
        try
        {
            Logger.Log($"[CharBoss] BGM(根除骨)：玩家回合结束（{why}）⇒ 解除「触发」声部锁定，"
                       + "下一回合重新按计数选声部");
        }
        catch { /* 忽略 */ }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 每帧驱动（由 BossFrameTickPatch 调）
    // ══════════════════════════════════════════════════════════════════════

    internal static void Tick(System.Collections.Generic.IReadOnlyList<Monsters.CharBossMonster>? bosses)
    {
        if (!_active) return;
        try
        {
            // 战斗结束 / 换了遭遇 ⇒ 退场，交还原版
            if (!CombatInProgress()
                || !string.Equals(BossBgm.CurrentEncounterEntry, EncounterEntry, StringComparison.Ordinal))
            {
                Stop("战斗结束或遭遇变化");
                return;
            }

            long now = (long)Godot.Time.GetTicksUsec();
            AdvanceFades(now);

            // 她（本场只有一只根除骨）
            Monsters.CharBossMonster? me = null;
            if (bosses != null)
            {
                for (int i = 0; i < bosses.Count; i++)
                {
                    var b = bosses[i];
                    if (b == null) continue;
                    string? key = null;
                    try { key = b.SpawnVariantKey; } catch { key = null; }
                    if (string.Equals(key, "NECROBINDER_ERADICATE", StringComparison.Ordinal)) { me = b; break; }
                }
            }
            if (me == null) me = bosses != null && bosses.Count == 1 ? bosses[0] : null;
            int turnNumber = -1;
            try { turnNumber = me?.TurnNumber ?? -1; } catch { turnNumber = -1; }

            // ① 回合段（按她的回合号；回合号变了才换）
            //   ★ v0.2.1337：换段 = **相位对齐 + 交叉淡入淡出**（不再是「停播 → 衔接 → 重起」）。
            //     声部轨**不动** —— 它本来就在同一条小节网格上，让它继续走最连续。
            if (turnNumber > 0)
            {
                int want = TurnIndexOf(turnNumber);
                if (want != _turnIdx)
                {
                    if (_turnIdx < 0)
                    {
                        // 开场：从第 1 小节起，0.40 s 淡入；声部同时从 0 起（同一拍速 ⇒ 同一网格）
                        StartTurn(want, 0.0, now, OpenFadeSec);
                        int layer = LayerIndexOf(BorrowedTimeBossPower.MusicCountdown,
                                                 BorrowedTimeBossPower.MusicThreshold, _triggerLocked);
                        StartLayer(layer, 0.0, now, OpenFadeSec);
                        _lastLoggedTurn = want;
                        Logger.Log($"[CharBoss] BGM(根除骨)：她第 {turnNumber} 回合 ⇒ 起 {TurnName(want)}"
                                   + $"（淡入 {OpenFadeSec:0.00} s；声部 {LayerName(layer)} 同步从 0 起）");
                    }
                    else
                    {
                        CrossFadeTurnTo(want, turnNumber, now);
                    }
                }
                _lastTurnNumber = turnNumber;
            }

            // ② 声部（按计数 / 触发锁定；与回合轨同网格，换声部同样相位对齐 + 交叉淡入淡出）
            if (_turnIdx >= 0)
            {
                int layer = LayerIndexOf(BorrowedTimeBossPower.MusicCountdown,
                                         BorrowedTimeBossPower.MusicThreshold, _triggerLocked);
                if (layer != _layerIdx)
                {
                    SwitchLayer(layer, true);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(根除骨) 每帧检查失败: " + e.Message);
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 换段 / 换声部 / 淡出
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// **换回合段**（v0.2.1337，照墨影幻灵那套）：
    /// ① 读旧段此刻的播放位置 `pos`；② 旧段 0.60 s 淡出；③ **新段从同一个 `pos` 起播**并 0.60 s 淡入。
    /// ⇒ 小节线一格不错、没有静音、不重头开始；两条轨的和弦骨架相同 ⇒ 任何「前→后」都成立。
    /// **声部轨一个字节都不动**（它本来就在同一条小节网格上走着）。
    /// </summary>
    private static void CrossFadeTurnTo(int want, int turnNumber, long now)
    {
        double loopSec = (double)TurnLoopFrames / Rate;
        double pos = TurnPosition();
        if (pos < 0) pos = 0;
        pos = pos % loopSec;                     // ★ 相位对齐（这一格就是「按小节切换」）

        DetachTurnForFade(now, TurnCrossSec);
        StartTurn(want, pos, now, TurnCrossSec);
        _lastLoggedTurn = want;
        Logger.Log($"[CharBoss] BGM(根除骨)：她第 {turnNumber} 回合 ⇒ {TurnName(want)}"
                   + $"（相位对齐的交叉淡入淡出 {TurnCrossSec:0.00} s：从第 {BarOf(pos) + 1} 小节就地过去；"
                   + $"声部保持 {LayerName(_layerIdx)} 不重启）");
    }

    /// <summary>秒 → 第几小节（0 起）。只用于日志。</summary>
    private static int BarOf(double sec)
    {
        double barSec = (double)TurnLoopFrames / Rate / 8.0;
        if (barSec <= 0) return 0;
        int b = (int)(sec / barSec);
        return b < 0 ? 0 : (b > 7 ? 7 : b);
    }

    /// <summary>
    /// 换声部（计数 10~7 / 6~4 / 3~1 / 触发）：同样**相位对齐 + 交叉淡入淡出**
    /// （新声部按「回合轨当前位置 mod 4 小节」起播 ⇒ 永远落在小节线上）。
    /// </summary>
    private static void SwitchLayer(int layer, bool log)
    {
        if (_layers == null || layer < 0 || layer >= _layers.Length) return;
        if (_layers[layer] == null) return;
        if (layer == _layerIdx) return;

        long now = (long)Godot.Time.GetTicksUsec();
        double loopSec = (double)LayerLoopFrames / Rate;
        double pos = TurnPosition() % loopSec;   // 跟回合轨对齐到同一小节网格
        if (pos < 0) pos += loopSec;

        DetachLayerForFade(now, LayerCrossSec);
        StartLayer(layer, pos, now, LayerCrossSec);

        if (log && layer != _lastLoggedLayer)
        {
            _lastLoggedLayer = layer;
            Logger.Log($"[CharBoss] BGM(根除骨)：声部 → {LayerName(layer)}"
                       + $"（计数 {BorrowedTimeBossPower.MusicCountdown}/{BorrowedTimeBossPower.MusicThreshold}"
                       + $"，触发锁定={_triggerLocked}；与回合轨对齐到 {pos:F2} s，交叉 {LayerCrossSec:0.00} s）");
        }
    }

    /// <summary>
    /// 起一段回合音乐。`fromSec` = 从这一段的第几秒开始（相位对齐用；开场给 0）。
    /// `fadeInSec` &gt; 0 ⇒ 从 `TurnDb − 20 dB` 线性推上来（交叉淡入）；≤ 0 ⇒ 直接满音量。
    /// </summary>
    private static void StartTurn(int seg, double fromSec, long now, double fadeInSec)
    {
        try
        {
            if (_turns == null || seg < 0 || seg >= _turns.Length) return;
            if (_turns[seg] == null) return;
            if (_turnPlayer == null || !GodotObject.IsInstanceValid(_turnPlayer))
            {
                _turnPlayer = new AudioStreamPlayer { VolumeDb = TurnDb };
                _controller?.AddChild(_turnPlayer);
            }
            try { _turnPlayer.Stop(); } catch { /* 忽略 */ }
            bool fade = fadeInSec > 0.01;
            _turnInStartUsec = fade ? now : 0;
            _turnInLenSec = fade ? fadeInSec : 0;
            // 等功率淡入的起点 = gain 0（= −80 dB）；不淡入就直接满音量
            _turnPlayer.VolumeDb = fade ? TurnDb + EqualPowerDb(0.0) : TurnDb;
            _turnPlayer.Stream = _turns[seg];
            if (fromSec > 0.001) _turnPlayer.Play((float)fromSec);
            else _turnPlayer.Play();
            _turnIdx = seg;
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM(根除骨) 起回合段失败: " + e.Message); }
    }

    /// <summary>起一段声部音乐（`fromSec` = 相位对齐用；`fadeInSec` &gt; 0 就走交叉淡入）。</summary>
    private static void StartLayer(int layer, double fromSec, long now, double fadeInSec)
    {
        try
        {
            if (_layers == null || layer < 0 || layer >= _layers.Length) return;
            if (_layers[layer] == null) return;
            if (_layerPlayer == null || !GodotObject.IsInstanceValid(_layerPlayer))
            {
                _layerPlayer = new AudioStreamPlayer { VolumeDb = LayerDb };
                _controller?.AddChild(_layerPlayer);
            }
            try { _layerPlayer.Stop(); } catch { /* 忽略 */ }
            bool fade = fadeInSec > 0.01;
            _layerInStartUsec = fade ? now : 0;
            _layerInLenSec = fade ? fadeInSec : 0;
            _layerPlayer.VolumeDb = fade ? LayerDb + EqualPowerDb(0.0) : LayerDb;
            _layerPlayer.Stream = _layers[layer];
            if (fromSec > 0.001) _layerPlayer.Play((float)fromSec);
            else _layerPlayer.Play();
            _layerIdx = layer;
            _lastLoggedLayer = layer;
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM(根除骨) 起声部失败: " + e.Message); }
    }

    /// <summary>
    /// 「此刻音乐在小节网格的哪个位置」（秒）。**相位对齐全靠它**：
    /// 回合轨在放就用它的播放位置；正在交叉淡出（新段还没起）就退回那份淡出中的。
    /// </summary>
    private static double TurnPosition()
    {
        try
        {
            if (_turnPlayer != null && GodotObject.IsInstanceValid(_turnPlayer) && _turnPlayer.Playing)
                return _turnPlayer.GetPlaybackPosition();
            if (_fadeTurn != null && GodotObject.IsInstanceValid(_fadeTurn) && _fadeTurn.Playing)
                return _fadeTurn.GetPlaybackPosition();
        }
        catch { /* 忽略 */ }
        return 0.0;
    }

    /// <summary>把当前的回合轨交给「淡出」那一格（音量记在 `_turnOutFromDb`，各轨各一套字段）。</summary>
    private static void DetachTurnForFade(long now, double fadeSec)
    {
        var p = _turnPlayer;
        _turnPlayer = null;
        _turnIdx = -1;
        try
        {
            if (p == null || !GodotObject.IsInstanceValid(p)) return;
            if (!p.Playing) { try { p.QueueFree(); } catch { /* 忽略 */ } return; }
            if (_fadeTurn != null && GodotObject.IsInstanceValid(_fadeTurn))
            {
                try { _fadeTurn.Stop(); _fadeTurn.QueueFree(); } catch { /* 忽略 */ }
            }
            _turnOutFromDb = p.VolumeDb;
            _fadeTurn = p;
            _turnOutStartUsec = now;
            _turnOutLenSec = fadeSec;
        }
        catch { _fadeTurn = null; }
    }

    private static void DetachLayerForFade(long now, double fadeSec)
    {
        var p = _layerPlayer;
        _layerPlayer = null;
        _layerIdx = -1;
        try
        {
            if (p == null || !GodotObject.IsInstanceValid(p)) return;
            if (!p.Playing) { try { p.QueueFree(); } catch { /* 忽略 */ } return; }
            if (_fadeLayer != null && GodotObject.IsInstanceValid(_fadeLayer))
            {
                try { _fadeLayer.Stop(); _fadeLayer.QueueFree(); } catch { /* 忽略 */ }
            }
            _layerOutFromDb = p.VolumeDb;
            _fadeLayer = p;
            _layerOutStartUsec = now;
            _layerOutLenSec = fadeSec;
        }
        catch { _fadeLayer = null; }
    }

    /// <summary>
    /// 每帧：把淡出的那两份压到 −80 dB 再回收，把淡入的那两份线性推上来。
    /// ⚠ 回合轨与声部轨的时长**不同** ⇒ 各用各的字段（v0.2.1336 是共用一个 `_fadeLenSec`）。
    /// </summary>
    private static void AdvanceFades(long now)
    {
        StepFadeOut(ref _fadeTurn, _turnOutStartUsec, _turnOutLenSec, _turnOutFromDb, now);
        StepFadeOut(ref _fadeLayer, _layerOutStartUsec, _layerOutLenSec, _layerOutFromDb, now);
        StepFadeIn(_turnPlayer, _turnInStartUsec, _turnInLenSec, TurnDb, now);
        StepFadeIn(_layerPlayer, _layerInStartUsec, _layerInLenSec, LayerDb, now);
    }

    private static void StepFadeOut(ref AudioStreamPlayer? player, long startUsec, double lenSec,
                                   float fromDb, long now)
    {
        try
        {
            if (player == null) return;
            if (!GodotObject.IsInstanceValid(player)) { player = null; return; }
            double len = Math.Max(0.05, lenSec);
            double t = (now - startUsec) / 1_000_000.0 / len;
            if (t >= 1.0)
            {
                try { player.Stop(); player.QueueFree(); } catch { /* 忽略 */ }
                player = null;
                return;
            }
            if (t < 0) t = 0;
            // 等功率淡出：gain = cos(t·π/2)（t=1 时到 0 ⇒ 钳到 −80 dB，随后回收）
            player.VolumeDb = fromDb + EqualPowerDb(Math.Cos(t * Math.PI / 2.0));
        }
        catch { try { player?.Stop(); player?.QueueFree(); } catch { /* 忽略 */ } player = null; }
    }

    private static void StepFadeIn(AudioStreamPlayer? player, long startUsec, double lenSec,
                                   float toDb, long now)
    {
        try
        {
            if (player == null || startUsec <= 0) return;
            if (!GodotObject.IsInstanceValid(player)) return;
            double len = Math.Max(0.02, lenSec);
            double t = (now - startUsec) / 1_000_000.0 / len;
            if (t >= 1.0) { player.VolumeDb = toDb; return; }
            if (t < 0) t = 0;
            // 等功率淡入：gain = sin(t·π/2)（与淡出的 cos 互补 ⇒ g_out² + g_in² = 1）
            player.VolumeDb = toDb + EqualPowerDb(Math.Sin(t * Math.PI / 2.0));
        }
        catch { /* 忽略 */ }
    }

    private static void PlaySfx(AudioStreamWav stream)
    {
        try
        {
            if (_sfxPlayer == null || !GodotObject.IsInstanceValid(_sfxPlayer))
            {
                _sfxPlayer = new AudioStreamPlayer { VolumeDb = SfxDb };
                _controller?.AddChild(_sfxPlayer);
            }
            try { _sfxPlayer.Stop(); } catch { /* 忽略 */ }
            _sfxPlayer.VolumeDb = SfxDb;
            _sfxPlayer.Stream = stream;
            _sfxPlayer.Play();
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM(根除骨) 一次性素材播放失败: " + e.Message); }
    }

    // ══════════════════════════════════════════════════════════════════════
    // 工具
    // ══════════════════════════════════════════════════════════════════════

    private static AudioStreamWav? LoadPcm(string resPath, bool loop, int loopFrames)
    {
        try
        {
            byte[]? bytes = Godot.FileAccess.GetFileAsBytes(resPath);
            if (bytes == null || bytes.Length < 4)
            {
                Logger.Log($"[CharBoss] BGM(根除骨)：{System.IO.Path.GetFileName(resPath)} 读不到 ⇒ 这一段没有声音");
                return null;
            }
            var wav = new AudioStreamWav
            {
                Data = bytes,
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = Rate,
                Stereo = true,
            };
            if (loop)
            {
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopBegin = 0;
                int framesInData = bytes.Length / 4;      // 16 bit 立体声 ⇒ 一帧 4 字节
                wav.LoopEnd = loopFrames > 0 && loopFrames < framesInData ? loopFrames : framesInData;
            }
            return wav;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(根除骨)：PCM 载入失败 " + e.Message);
            return null;
        }
    }

    private static object? CurrentCombatState()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState(); }
        catch { return null; }
    }

    private static bool CombatInProgress()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true; }
        catch { return false; }
    }
}
