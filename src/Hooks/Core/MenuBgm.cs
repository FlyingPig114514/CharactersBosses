using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace CharacterBosses.Core;

/// <summary>
/// **主界面音乐**（用户 2026-12-13：「当玩家在设置中选『使用1代boss音乐』时，也把其主界面的音乐
/// 替换为 1 代崩坠的 MenuMusic」）。
///
/// ── 反编译实证（`sts2.dll`）──
///   · 原版主界面音乐是 **FMOD 事件** `event:/music/menu_update`，在
///     `NMainMenu._Ready()` 里由 `NAudioManager.Instance?.PlayMusic("event:/music/menu_update")` 起播；
///     子菜单只是改它的事件内参数（`UpdateMusicParameter("menu_progress", "main"/"timeline")`），不换曲。
///   · 音量设置走 `NAudioManager.SetBgmVol / SetMasterVol` → `_audioNode.Call("set_bgm_volume", volume*volume)`
///     —— 也就是说**只作用于 FMOD**，我们自己用 Godot `AudioStreamPlayer` 播的东西不受它影响
///     ⇒ 这里自己按 `SettingsSave.VolumeBgm / VolumeMaster` 换算一次 `VolumeDb`（变化时同步）。
///
/// ── 做法（与 <see cref="BossBgm"/> 播自制曲那一套完全一致）──
///   ① 「使用 1 代 boss 音乐」= 真 **并且** 当前在主界面（`NGame.MainMenu` 就是当前场景、不在 run 里、
///      不在战斗里）时，把 `res://CharacterBosses/audio/custom/menu/downfall_menu.pcm`
///      （44.1 kHz / 16 bit / 立体声交错裸 PCM）包成 `AudioStreamWav`（`LoopMode.Forward`）循环播；
///   ② 同时**压掉原版主界面曲**：`NAudioManager.PlayMusic` 的**前缀**在「我们要接管」时直接跳过原方法
///      （等效于原版那颗 FMOD 事件根本不会被起播），接管时再补一次 `StopMusic()` 兜底；
///   ③ 离开主界面（进 run / 进战斗 / 关掉这个设置）就停掉我们的播放器，并把原版交还
///      （`PlayMusic("event:/music/menu_update")` 一次 —— 那时前缀已经不会再拦）。
///
/// ── 驱动 ──
///   · 主切点：`NMainMenu._Ready` 之后（主菜单**每次**回主菜单都会重建，和配置入口用的是同一个切点）；
///   · 兜底：`SceneTreeTimer` 0.5 s 自续轮询（进 run 时主菜单节点被销毁，没有任何原版方法会通知我们）；
///   · 战斗内另有 `BossFrameTick.Tick` 里的一行（顺手，不依赖它）。
///
/// ⚠ 全部包 try/catch：音乐出问题只写日志，绝不影响游戏。
/// ⚠ 素材是崩坠（1 代 Downfall）自己的主界面曲：`downfallResources/music/MenuMusic.mp3`
///   （121.15 s / 74.9 BPM / 44.1 kHz 立体声），按乐句裁成 60.802 s 的循环段（见
///   `tools/art/audio/build_menu_pcm.py`）。
/// </summary>
public static class MenuBgm
{
    /// <summary>PCK 里的裸 PCM（44.1 kHz / 16 bit / 立体声 / 交错）。</summary>
    private const string MenuRes = "res://CharacterBosses/audio/custom/menu/downfall_menu.pcm";

    /// <summary>采样率（与 `BossBgm.LoadWatcherPcm` 同一套：`MixRate = 44100`）。</summary>
    private const int MenuRate = 44100;

    /// <summary>
    /// 循环长度（**帧**，不是字节）：裁下来的那一段正好 2681369 帧 = 60.8020 s。
    /// 16 bit 立体声 ⇒ 一帧 4 字节；`LoopBegin = 0`、`LoopEnd = 本值`。
    /// 接缝处做过 100 ms 等功率交叉淡化 ⇒ 循环点无可闻爆音。
    /// </summary>
    internal const int MenuLoopFrames = 2681369;

    /// <summary>原版主界面曲（FMOD 事件名，反编译自 `NMainMenu._Ready`）。</summary>
    internal const string VanillaMenuEvent = "event:/music/menu_update";

    /// <summary>
    /// 基础音量。**v0.2.1235 起 = 0 dB**（原来是 −3 dB）。
    ///
    /// 用户 2026-12-13：「声音似乎太小了」（指主界面音乐）。实测（`.tmp\acestep-loudness-match.py`，
    /// 两侧同一套算法：两声道全部样本 RMS，int16 ÷32768）：
    ///   · 原版主界面曲 `event:/music/menu_update` 的素材 `Master__STS2_Menu_v3_Body.wav`
    ///     （40.96 s 主循环）= **−19.72 dB**；
    ///   · 我们的 `downfall_menu.pcm` 原来是 **−21.65 dB**（素材本身差 1.93 dB），
    ///     再乘这颗 −3 dB ⇒ 有效 −24.65 dB ⇒ **比原版低 4.93 dB**，正是用户听到的「太小」。
    ///
    /// 处置：素材侧用 `.tmp\acestep-menu-loudness.py` 归一化 **+1.93 dB**（对齐 Body，
    /// 峰值 −5.88 → −3.95 dBFS，没削波），这里再把当年那句「主界面该比 Boss 战安静」的
    /// 人为压低 **−3 dB 归 0** ⇒ 合计 +4.93 dB，与原版主界面曲同响度。
    /// 原版主界面曲走 FMOD，是没有预衰减的，所以 0 dB 才等价于「和原版一个音量」。
    ///
    /// 玩家的「音乐 / 主音量」设置仍然在 0 dB 的基础上再叠（见 <see cref="SyncVolume"/>，
    /// 与原版 `set_bgm_volume(volume*volume)` 同一套平方律）。
    /// </summary>
    private const float MenuBaseVolumeDb = 0f;

    /// <summary>兜底轮询间隔（秒）。</summary>
    private const double PollSeconds = 0.5;

    private static AudioStreamWav? _stream;
    private static AudioStreamPlayer? _player;
    private static bool _active;
    private static float _volumeDb = MenuBaseVolumeDb;
    private static int _pollGen;
    private static bool _loggedPcmFail;
    private static bool _loggedNoPlayerNode;

    /// <summary>我们是不是正在放自己的主界面曲（诊断用）。</summary>
    internal static bool Active => _active;

    // ── 状态判断 ───────────────────────────────────────────

    /// <summary>主界面是不是当前场景（`NGame.MainMenu` 就是 `RootSceneContainer.CurrentScene as NMainMenu`）。</summary>
    private static bool MainMenuUp()
    {
        try
        {
            var menu = NGame.Instance?.MainMenu;
            if (menu == null) return false;
            if (!GodotObject.IsInstanceValid(menu)) return false;
            return menu.IsInsideTree();
        }
        catch { return false; }
    }

    /// <summary>是不是在 run 里（`NGame.CurrentRunNode` = 当前场景是 NRun）。</summary>
    private static bool InRunUp()
    {
        try
        {
            var run = NGame.Instance?.CurrentRunNode;
            return run != null && GodotObject.IsInstanceValid(run);
        }
        catch { return false; }
    }

    private static bool CombatInProgress()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true; }
        catch { return false; }
    }

    /// <summary>玩家选的是不是「② 一代 Boss 音乐」。</summary>
    private static bool Wanted()
    {
        try { return BossConfig.BgmSource == BossConfig.BgmGen1Boss; }
        catch { return false; }
    }

    /// <summary>「该由我们接管主界面音乐」的全部条件。</summary>
    private static bool ShouldOwnMenuMusic()
    {
        try
        {
            if (!Wanted()) return false;
            if (!MainMenuUp()) return false;
            if (InRunUp()) return false;
            if (CombatInProgress()) return false;
            return true;
        }
        catch { return false; }
    }

    // ── 对外的三个入口 ─────────────────────────────────────

    /// <summary>主菜单就绪（挂在 `NMainMenu._Ready` 的 postfix 上）。</summary>
    internal static void OnMainMenuReady(string source)
    {
        try
        {
            // 配置可能还没读（`NMainMenu._Ready` 上还有别的 postfix，顺序不受我们控制）⇒ 先确保读一遍。
            try { BossConfig.EnsureLoaded(); } catch { /* 配置失败不影响音乐逻辑 */ }
            ArmPoll();
            Tick(source + "：主菜单就绪");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：主菜单钩子异常（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 原版要起播一条音乐（挂在 `NAudioManager.PlayMusic` 的**前缀**上）。
    /// 返回 <c>false</c> = 跳过原方法（原版那颗 FMOD 事件不会被起播）。
    /// </summary>
    internal static bool SuppressVanillaMenuMusic(string music)
    {
        try
        {
            if (string.IsNullOrEmpty(music)) return true;
            if (!string.Equals(music, VanillaMenuEvent, StringComparison.Ordinal)) return true;   // 别的曲目不管
            if (!ShouldOwnMenuMusic()) return true;                                              // 我们没接管 ⇒ 原版照放
            Logger.Log("[CharBoss] 主界面音乐：压掉原版主界面曲（event:/music/menu_update）");
            // 前缀只负责「别让它响」；真正起播在 Tick 里（主菜单节点这时候可能还没完全建好）
            Godot.Callable.From(() =>
            {
                try { Tick("原版主界面曲被压掉之后"); } catch { /* 忽略 */ }
            }).CallDeferred();
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：拦截原版主界面曲失败（照常放原版）: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// 原版要停音乐（挂在 `NAudioManager.StopMusic` 的前缀上）。
    /// 「继续单人游戏」进 run 时原版会先 `StopMusic()` —— 那一刻我们要立刻闭嘴，别把主界面曲拖进 run。
    /// </summary>
    internal static void OnVanillaStopMusic()
    {
        try
        {
            if (!_active) return;
            if (MainMenuUp()) return;            // 还在主界面：原版停的是它自己那颗（早已被我们拦住）
            Stop("原版停音乐（进 run / 离开主界面）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：跟随原版停音乐时出错（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 每帧 / 定时检查。幂等、便宜（不在主界面时只有几次属性读）。
    /// <paramref name="source"/> 只用于日志。
    /// </summary>
    internal static void Tick(string source)
    {
        try
        {
            bool own = ShouldOwnMenuMusic();
            if (!own)
            {
                if (!_active) return;
                bool onMenu = MainMenuUp();
                Stop(onMenu ? "设置不是「一代 boss 音乐」了" : "离开主界面（进 run / 进战斗）");
                if (onMenu) RestoreVanillaOnMenu("设置改回①之后");
                return;
            }
            if (!_active) { TakeOver(source); return; }
            EnsurePlaying();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：检查出错（忽略）: " + e.Message);
        }
    }

    /// <summary>设置里的「音乐 / 主音量」变了 ⇒ 重算我们的 `VolumeDb`（挂在 `NAudioManager.SetBgmVol/SetMasterVol` 的 postfix 上）。</summary>
    internal static void SyncVolume()
    {
        try
        {
            if (!_active) return;
            ApplyVolume();
            if (_player != null && GodotObject.IsInstanceValid(_player)) _player.VolumeDb = _volumeDb;
        }
        catch { /* 忽略 */ }
    }

    // ── 接管 / 退出 ───────────────────────────────────────

    private static void TakeOver(string source)
    {
        var stream = LoadStream();
        if (stream == null) return;                       // 载不出来就什么都不动（原版照放）

        Node? host = null;
        try { host = NAudioManager.Instance; } catch { host = null; }
        if (host == null || !GodotObject.IsInstanceValid(host))
        {
            try { host = (Engine.GetMainLoop() as SceneTree)?.Root; } catch { host = null; }
        }
        if (host == null)
        {
            if (!_loggedNoPlayerNode)
            {
                _loggedNoPlayerNode = true;
                Logger.Log("[CharBoss] 主界面音乐：拿不到可以挂播放器的节点 ⇒ 放弃接管（保持原版音乐）");
            }
            return;
        }

        AudioStreamPlayer player;
        try
        {
            ApplyVolume();
            player = new AudioStreamPlayer { Stream = stream, VolumeDb = _volumeDb };
            host.AddChild(player);
            player.Play();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：起播失败（保持原版音乐）: " + e.Message);
            return;
        }

        _player = player;
        _active = true;

        // 兜底：万一原版那颗事件已经在响（前缀没拦住 / 版本差异），这里把它停掉
        try { (NAudioManager.Instance)?.StopMusic(); } catch { /* 忽略 */ }

        Logger.Log($"[CharBoss] 主界面音乐：已接管（1代崩坠 MenuMusic）" +
                   $"—— 循环 {MenuLoopFrames} 帧 = {MenuLoopFrames / (double)MenuRate:0.###}s，" +
                   $"音量 {_volumeDb:0.#} dB，原版 event:/music/menu_update 已压掉（{source}）");
    }

    /// <summary>停掉我们的播放器（不动原版）。</summary>
    private static void Stop(string reason)
    {
        bool was = _active;
        _active = false;
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player))
            {
                _player.Stop();
                _player.QueueFree();
            }
        }
        catch { /* 忽略 */ }
        _player = null;
        if (was) Logger.Log($"[CharBoss] 主界面音乐：已交还原版（{reason}）");
    }

    /// <summary>还站在主界面上、但设置已经不是「一代 boss 音乐」了 ⇒ 把原版主界面曲重新起播。</summary>
    private static void RestoreVanillaOnMenu(string reason)
    {
        try
        {
            var audio = NAudioManager.Instance;
            if (audio == null) return;
            audio.PlayMusic(VanillaMenuEvent);          // 此时 Wanted() 已经为假 ⇒ 前缀不会再拦
            Logger.Log($"[CharBoss] 主界面音乐：原版主界面曲已重新起播（{reason}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：重新起播原版主界面曲失败（忽略）: " + e.Message);
        }
    }

    /// <summary>播放器还在但停了（切场景 / 设备变化）⇒ 再起一次。</summary>
    private static void EnsurePlaying()
    {
        try
        {
            if (_player == null || !GodotObject.IsInstanceValid(_player)) { Stop("播放器失效"); TakeOver("播放器失效后重建"); return; }
            if (!_player.Playing) _player.Play();
        }
        catch { /* 忽略 */ }
    }

    // ── 素材 / 音量 ────────────────────────────────────────

    /// <summary>
    /// 把裸 PCM 包成可循环的 <c>AudioStreamWav</c>。
    /// 与 <see cref="BossBgm"/> 里 `LoadWatcherPcm` 完全同一套：16 bit / 立体声 / 44100 / `LoopMode.Forward`。
    /// </summary>
    private static AudioStreamWav? LoadStream()
    {
        if (_stream != null) return _stream;
        try
        {
            byte[]? bytes = Godot.FileAccess.GetFileAsBytes(MenuRes);
            if (bytes == null || bytes.Length < 4)
            {
                if (!_loggedPcmFail)
                {
                    _loggedPcmFail = true;
                    Logger.Log($"[CharBoss] 主界面音乐：{MenuRes} 读不到（PCK 里没有这份 PCM）⇒ 保持原版音乐");
                }
                return null;
            }
            var wav = new AudioStreamWav
            {
                Data = bytes,
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = MenuRate,
                Stereo = true,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward,
                LoopBegin = 0,
            };
            int framesInData = bytes.Length / 4;             // 16 bit 立体声 ⇒ 一帧 4 字节
            wav.LoopEnd = MenuLoopFrames > 0 && MenuLoopFrames <= framesInData ? MenuLoopFrames : framesInData;
            _stream = wav;
            Logger.Log($"[CharBoss] 主界面音乐：PCM 载入成功（{framesInData} 帧 / " +
                       $"{framesInData / (double)MenuRate:0.###}s，循环点 {wav.LoopEnd} 帧）");
            return wav;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：PCM 载入失败（保持原版音乐）" + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 按玩家的「音乐 / 主音量」设置算一个 `VolumeDb`。
    ///
    /// ⚠ 反编译实证：原版是 `_audioNode.Call("set_bgm_volume", volume * volume)` —— 平方后交给 FMOD，
    ///   所以有效增益 ≈ `(VolumeBgm * VolumeMaster)²`。我们的 `AudioStreamPlayer` 不经过 FMOD，
    ///   只能自己换算（读不到设置就用 1.0，退化成只有 <see cref="MenuBaseVolumeDb"/>）。
    /// </summary>
    private static void ApplyVolume()
    {
        try
        {
            float bgm = 1f, master = 1f;
            try
            {
                var save = MegaCrit.Sts2.Core.Saves.SaveManager.Instance?.SettingsSave;
                if (save != null)
                {
                    bgm = save.VolumeBgm;
                    master = save.VolumeMaster;
                }
            }
            catch { bgm = 1f; master = 1f; }

            float gain = Mathf.Clamp(bgm, 0f, 1f) * Mathf.Clamp(master, 0f, 1f);
            gain *= gain;                                            // 与原版 `volume * volume` 对齐
            _volumeDb = gain > 0.0001f ? MenuBaseVolumeDb + Mathf.LinearToDb(gain) : -80f;
        }
        catch { _volumeDb = MenuBaseVolumeDb; }
    }

    // ── 兜底轮询 ──────────────────────────────────────────

    /// <summary>
    /// 每 0.5 秒自续一次的检查。
    ///
    /// 为什么需要：「进 run」时主菜单节点被销毁，**没有任何原版方法会来通知我们**；
    /// 而 `BossFrameTick` 那几个驱动源只在战斗房间里跑。用 `SceneTreeTimer`（`BossBgm` 的
    /// 死亡段落还原已经在用同一套）就不依赖任何 mod 自己的 Godot 回调。
    /// </summary>
    private static void ArmPoll()
    {
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null) return;
            int gen = ++_pollGen;
            var timer = tree.CreateTimer(PollSeconds);
            if (timer == null) return;
            timer.Timeout += () =>
            {
                try
                {
                    if (gen != _pollGen) return;          // 已经有人接了下一轮
                    Tick("定时轮询");
                    ArmPoll();
                }
                catch { /* 轮询异常绝不影响游戏 */ }
            };
        }
        catch { /* 忽略 */ }
    }
}
