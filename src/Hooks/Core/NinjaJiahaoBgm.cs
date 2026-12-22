using System;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Nodes.Audio;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **嘉豪忍（`NINJA_JIAHAO`）那一场的音乐收尾**（用户 2026-12-23）：
/// <code>
/// 「让嘉豪忍战斗不播放 bgm，因为他打出艾伦沃克后会播放一个 bgm。这个 bgm 即使退出战斗都不会停。
///   让这个 bgm 在嘉豪忍死亡时停止并正常播放胜利 bgm」
/// </code>
///
/// 现状（已核实）：
///   · 我们这边**本来就不接管**嘉豪那场的 BGM（`BossBgm.Begin` 里那条 `NINJA_JIAHAO ⇒ 不接管`，
///     v0.2.1348 加的）——所以「不播放 bgm」这一条已经成立。
///   · 问题在**蕾忍 mod 自己**：他的牌「艾伦·沃克」(`LexNinja2.LexNinja2Code.Cards.Events.AlanWalker`)
///     在 `OnPlay` 里调的是 **`NinjaAudio.PlayLooped("res://LexNinja2/audio/Faded.mp3", 0.6f)`**
///     + `NinjaAudio.Play("res://LexNinja2/audio/AlanWalker.mp3")`（反编译 `LexNinja2.dll` 实证）。
///     `NinjaAudio` 是**自建 `AudioStreamPlayer` 挂在 `SceneTree.Root` 上**、还带 `Finished ⇒ Play()` 自循环
///     ⇒ 不经过原版 `NRunMusicController`，我们/原版停音乐都管不到它 ⇒ 打完战斗还在响。
///
/// 做法（全部走反射 —— 我们的 csproj 不引用 LexNinja2.dll）：
///   ① 嘉豪死亡（以及战斗结束兜底）时：反射调 `NinjaAudio.Stop(path, fade)` 把它那两首停掉；
///      再兜一道：直接读 `NinjaAudio` 的私有静态表 `ActivePlayers`，把还在 `Playing` 的播放器
///      `Stop()` + `QueueFree()`（含 fade 那种 tween 还没来得及停的）。
///   ② 然后把**胜利音乐**要回来：`NRunMusicController.Instance?.StopCustomMusic()` —— 反编译它就是
///      `stop_music` + `update_music(_currentTrack)` + `Progress = 7`（`MusicProgressTrack.CombatEnd` = 胜利段）。
///      `_currentTrack` 为空时先 `UpdateMusic()` 把本幕音乐重新载回来（嘉豪这场我们没动过控制器，
///      正常情况下它就在，所以这一步通常不触发）。
/// </summary>
internal static class NinjaJiahaoBgm
{
    /// <summary>蕾忍 mod 里「艾伦·沃克」那张牌自己放的两首（反编译 `LexNinja2.dll` 的字符串实证）。</summary>
    private static readonly string[] ModMusicPaths =
    {
        "res://LexNinja2/audio/Faded.mp3",
        "res://LexNinja2/audio/AlanWalker.mp3",
    };

    /// <summary>本场是嘉豪忍的战斗（由 `BossBgm.Begin` 的 `NINJA_JIAHAO` 分支登记）。</summary>
    private static bool _armed;

    /// <summary>本场已经收过尾了（死亡那一帧收一次，战斗结束再兜一次 —— 幂等）。</summary>
    private static bool _done;

    /// <summary>
    /// ★ v0.2.1572：这一场的 BGM **已经由 <c>BossBgm</c> 接管**（墨影幻灵那首最轻的一段）。
    /// 有它 ⇒ 死亡段落 + 胜利段落走通用链路（`BossBgm.OnLastBossDied` → `vantom_progress = 5` →
    /// `Restore`），我们**只负责**停掉「艾伦·沃克」那两首 —— 否则这里的 `StopCustomMusic()`
    /// 会把刚发出去的死亡段落当场掐掉（它是 `stop_music` + `update_music(_currentTrack)`）。
    /// </summary>
    private static bool _bossBgmOwnsMusic;

    /// <summary>由 `BossBgm` 在成功接管这一场的音乐之后调用。</summary>
    internal static void NoteBossBgmClaimed()
    {
        _bossBgmOwnsMusic = true;
    }

    private static int _logs;

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 30) return;
            Logger.Log("[CharBoss] 嘉豪忍的音乐：" + message);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>本场战斗开始、且遭遇是嘉豪忍 ⇒ 上膛。</summary>
    internal static void Arm()
    {
        _armed = true;
        _done = false;
        _bossBgmOwnsMusic = false;
        _logs = 0;
        // ★ v0.2.1572：这一场**我们是有 BGM 的**（墨影幻灵那首最轻的一段，见
        //   `BossBgm.JiahaoQuietVantomBegin`）；这里仍然负责「艾伦·沃克」那首的收尾 + 胜利音乐兜底。
        Log("本场是嘉豪忍 ⇒ 上膛（我们放一首很轻的墨影幻灵打底；等「艾伦·沃克」的曲子在收尾时停掉 + 补胜利音乐）");
    }

    /// <summary>战斗开始（别的遭遇）⇒ 清状态。</summary>
    internal static void Disarm()
    {
        _armed = false;
        _done = false;
        _bossBgmOwnsMusic = false;
    }

    /// <summary>嘉豪忍倒下那一刻（`BossFrameTickPatch` 里「最后一只 Boss 倒下」那一处调的）。</summary>
    internal static void OnBossDied(CharBossMonster? boss)
    {
        try
        {
            if (!_armed || _done) return;
            if (boss == null) return;
            if (!IsJiahao(boss)) return;
            _done = true;
            Finish("嘉豪忍倒下");
        }
        catch (Exception e) { Log("死亡收尾异常: " + e.Message); }
    }

    /// <summary>战斗结束兜底（`BossHandUi.EndFight` 调；死亡那一帧没收干净的由这里补）。</summary>
    internal static void OnFightEnded(string reason)
    {
        try
        {
            if (!_armed) return;
            bool first = !_done;
            _done = true;
            if (first || true) Finish(reason);
            _armed = false;
            _done = false;
        }
        catch (Exception e) { Log("战斗结束收尾异常: " + e.Message); }
    }

    private static bool IsJiahao(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            string? key = null;
            try { key = boss.Def?.Key; } catch { key = null; }
            if (string.Equals(key, "NINJA_JIAHAO", StringComparison.Ordinal)) return true;
            return string.Equals(boss.SpawnVariantKey, "NINJA_JIAHAO", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private static void Finish(string reason)
    {
        int stopped = StopModMusic(reason);
        bool victory = PlayVictoryMusic(reason);
        Log($"{reason} ⇒ 停掉「艾伦·沃克」的曲子 {stopped} 个播放器；胜利音乐={(victory ? "已补" : "没补上")}");
    }

    /// <summary>停掉蕾忍 mod `NinjaAudio` 那套自建播放器。返回「被停掉的播放器个数」。</summary>
    private static int StopModMusic(string reason)
    {
        int count = 0;
        try
        {
            var t = NinjaTypes.T("NinjaAudio");
            if (t == null) { Log("找不到 LexNinja2 的 NinjaAudio（没装蕾忍 mod？）"); return 0; }

            // ① 走它自己的 Stop(path, fade)
            try
            {
                var stop = t.GetMethod("Stop", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                       null, new[] { typeof(string), typeof(float) }, null);
                if (stop != null)
                {
                    foreach (var path in ModMusicPaths)
                    {
                        try { stop.Invoke(null, new object?[] { path, 0.6f }); count++; }
                        catch (Exception e) { Log($"NinjaAudio.Stop({path}) 失败: {e.Message}"); }
                    }
                }
                else Log("NinjaAudio 没有 Stop(string, float) 这个重载");
            }
            catch (Exception e) { Log("调 NinjaAudio.Stop 失败: " + e.Message); }

            // ② 兜底：把 ActivePlayers 里还在响的播放器直接停掉 + 释放
            try
            {
                var table = t.GetField("ActivePlayers", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                                ?.GetValue(null) as System.Collections.IDictionary;
                if (table != null)
                {
                    int extra = 0;
                    foreach (System.Collections.DictionaryEntry entry in table)
                    {
                        if (entry.Value is not System.Collections.IEnumerable list) continue;
                        foreach (var item in list)
                        {
                            if (item is not Godot.Node node || !Godot.GodotObject.IsInstanceValid(node)) continue;
                            bool playing = false;
                            try { playing = (bool)node.Get("playing"); } catch { playing = true; }
                            if (!playing) continue;
                            try { node.Call("stop"); } catch { /* 忽略 */ }
                            try { node.QueueFree(); } catch { /* 忽略 */ }
                            extra++;
                        }
                    }
                    if (extra > 0) { count += extra; Log($"ActivePlayers 兜底：又停掉 {extra} 个还在响的播放器"); }
                }
            }
            catch (Exception e) { Log("清 ActivePlayers 失败: " + e.Message); }
        }
        catch (Exception e) { Log("停嘉豪音乐失败: " + e.Message); }
        return count;
    }

    /// <summary>把**胜利音乐**要回来（`StopCustomMusic` = stop_music + update_music(_currentTrack) + Progress=7）。</summary>
    private static bool PlayVictoryMusic(string reason)
    {
        try
        {
            // ★ v0.2.1572：本场 BGM 已由 `BossBgm` 接管（墨影幻灵最轻那段）⇒ 死亡段落 + 胜利段落
            //   由它那条通用链路负责（写 `vantom_progress=5` → `Restore` 还原本幕音乐 + Progress=7）。
            //   这里再调一次 `StopCustomMusic()` 反而会把刚发的死亡段落掐掉。
            if (_bossBgmOwnsMusic)
            {
                Log("本场 BGM 由 BossBgm 接管 ⇒ 死亡段落 / 胜利段落交给它（这里只停「艾伦·沃克」那两首）");
                return true;
            }

            var controller = NRunMusicController.Instance;
            if (controller == null) { Log("找不到 NRunMusicController ⇒ 放不了胜利音乐"); return false; }

            // ① `_currentTrack` 为空（被 StopMusic 清过）⇒ 先把本幕音乐重新载回来
            bool hadTrack = true;
            try { hadTrack = BossBgm.CurrentTrackOfPublic(controller) != null; }
            catch { hadTrack = true; }
            if (!hadTrack)
            {
                try { controller.UpdateMusic(); } catch (Exception e) { Log("UpdateMusic 失败: " + e.Message); }
                Log("还原时发现 _currentTrack 为空 ⇒ 先 UpdateMusic() 把本幕音乐载回来");
            }

            // ② stop_music + update_music(_currentTrack) + Progress = 7（CombatEnd = 胜利段）
            try { controller.StopCustomMusic(); }
            catch (Exception e) { Log("StopCustomMusic 失败: " + e.Message); }
            // ③ 再补一次 UpdateTrack（此刻 IsInProgress=false ⇒ GetTrack 算出来是 CombatEnd）
            try { controller.UpdateTrack(); } catch { /* 忽略 */ }
            return true;
        }
        catch (Exception e)
        {
            Log("补胜利音乐失败: " + e.Message);
            return false;
        }
    }
}
