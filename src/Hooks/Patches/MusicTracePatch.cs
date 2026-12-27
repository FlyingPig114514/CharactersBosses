using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Audio;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **Boss 战期间，谁在动音乐**（用户 2026-10-30：「三层 Boss 战 BGM 放一会就没了」）。
///
/// ## 为什么要这个
/// 我们能停音乐的入口只有三处（`BeforeRemovedFromRoom` 两次 + 最后一只 Boss 倒下那一帧），
/// 而那一场的日志里**一条**「BGM：最后一只 Boss 倒下」都没有 ⇒ 说明不是我们停的
/// （或者停的时候 `_playing` 已经是空的），也就是**别人**在动 `NRunMusicController`：
///   · 原版：`PlayCustomMusic` / `StopCustomMusic` / `UpdateMusic`（换 BGM，`update_music` 会顶掉当前曲目）/
///     `UpdateTrack`（`update_global_parameter("Progress", …)`）/ `StopMusic`（`stop_music` + **卸载 bank**，
///     一旦 bank 被卸，我们那条事件就再也放不出来）；
///   · 别的模组：往昔之章 / 第四幕心脏 / 崩坠 / RitsuLib 都可能自己切音乐。
///
/// ## 做法
/// **纯观察**：全是 void 前缀，从不跳过原版方法（不返回 false、不改 `__result`），
/// 只在「正在战斗或我们占着音乐」时打一行：
///   `[CharBoss] ♪ 音乐调用 UpdateMusic（调用者 …）| 曲目=… 占着=… | _currentTrack=…`
/// 其中调用者取自调用栈里第一个「不是我们、也不是 NRunMusicController」的帧，
/// 一眼就能看出是原版哪一步、还是哪个模组干的。
///
/// ⚠ 频率限制：每个方法 1.5 秒最多一行，全场上限 200 行（诊用；不会刷爆 `mod_log.txt`）。
/// </summary>
[HarmonyPatch]
internal static class MusicTrace
{
    private const long IntervalUsec = 1_500_000;   // 同一方法 1.5 秒最多一行
    private const int MaxLines = 200;              // 全场总上限

    private static readonly Dictionary<string, long> LastLogUsec = new(StringComparer.Ordinal);
    private static int _lines;

    /// <summary>只关心战斗期间（战斗外换 BGM 是正常的）。</summary>
    private static bool Wanted()
    {
        if (_lines >= MaxLines) return false;
        try { if (BossBgm.IsPlaying || BossBgm.Claiming) return true; } catch { /* 忽略 */ }
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true; }
        catch { return false; }
    }

    private static bool Due(string key)
    {
        long now = (long)Godot.Time.GetTicksUsec();
        if (LastLogUsec.TryGetValue(key, out long last) && now - last < IntervalUsec) return false;
        LastLogUsec[key] = now;
        return true;
    }

    /// <summary>游戏自己（或我们）调 `UpdateTrack()` 的**累计次数**（诊断：胜利段落补写时用它确认
    /// 原版那一次 CombatEnd 有没有发生过）。见 `BossBgm.VictoryCueReassertAsync` 的日志。</summary>
    internal static int UpdateTrackCalls;

    internal static void Log(string call, NRunMusicController? controller, string detail)
    {
        try
        {
            if (!Wanted()) return;
            if (!Due(call)) return;
            if (++_lines > MaxLines)
            {
                Logger.Log($"[CharBoss] ♪ 音乐调用追踪已达上限（{MaxLines} 行），后续不再记录");
                return;
            }
            Logger.Log($"[CharBoss] ♪ 音乐调用 {call}{detail}（调用者 {Caller()}）| {BossBgm.DescribeState()}" +
                       $" | _currentTrack={CurrentTrack(controller) ?? "<空>"}");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>`NRunMusicController._currentTrack`（私有字段）：`StopCustomMusic` 只有它非空才会把原版音乐放回来。</summary>
    private static string? CurrentTrack(NRunMusicController? controller)
    {
        try
        {
            if (controller == null) return null;
            _currentTrackField ??= AccessTools.Field(typeof(NRunMusicController), "_currentTrack");
            return _currentTrackField?.GetValue(controller) as string;
        }
        catch { return null; }
    }

    private static FieldInfo? _currentTrackField;

    /// <summary>调用栈里第一个「不是我们 / 不是 NRunMusicController」的帧，例如 <c>CombatManager.EndCombatInternal</c>。</summary>
    private static string Caller()
    {
        try
        {
            var trace = new StackTrace(false);
            var sb = new StringBuilder();
            int shown = 0;
            for (int i = 1; i < trace.FrameCount && shown < 3; i++)
            {
                var method = trace.GetFrame(i)?.GetMethod();
                if (method == null) continue;
                string owner = method.DeclaringType?.Name ?? "?";
                if (owner.Contains("MusicTrace") || owner == "NRunMusicController") continue;
                if (shown > 0) sb.Append(" ← ");
                sb.Append(owner).Append('.').Append(method.Name);
                shown++;
            }
            return shown == 0 ? "?" : sb.ToString();
        }
        catch { return "?"; }
    }

    // ── 原版 `NRunMusicController` 的每一个会动音乐的方法 → 只观察，不改行为 ──
    //
    // ⚠⚠ **每一个都要写死参数类型**（用户 2026-10-30 实机：模组 DLL 初始化失败）。
    //   反编译实证 `NRunMusicController` 有**两个** `UpdateTrack`：
    //     `public void UpdateTrack()` 和 `private void UpdateTrack(string label, float trackIndex)`；
    //   只写 `nameof(...UpdateTrack)` 时 Harmony 抛
    //     `HarmonyException: Ambiguous match … AmbiguousMatchException: Ambiguous match found for 'Void UpdateTrack()'`
    //   ⇒ 整个 `PatchAll` 中断，**本模组所有补丁都没挂上**，游戏弹出「程序集DLL初始化失败」。
    //   所以这里全部显式给出参数类型，绝不留歧义。

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.PlayCustomMusic),
        new[] { typeof(string) })]
    internal static class PlayCustomMusicPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance, string customMusic)
            => Log("PlayCustomMusic", __instance, $"({"→ 播放 " + customMusic})");
    }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.StopCustomMusic), new Type[0])]
    internal static class StopCustomMusicPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance)
            => Log("StopCustomMusic", __instance, "（= stop_music + 按 _currentTrack 重播 + Progress=7）");
    }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.StopMusic), new Type[0])]
    internal static class StopMusicPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance)
            => Log("StopMusic", __instance, "（= stop_music + 停环境音 + **_currentTrack 清空 + 卸载这一幕的 bank**）");
    }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateMusic), new Type[0])]
    internal static class UpdateMusicPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance)
            => Log("UpdateMusic", __instance, "（换 BGM：命中新曲目会 update_music 顶掉当前曲目）");
    }

    /// <summary>⚠ `UpdateTrack` 有两份重载，**必须**指定「无参」那一份（有参那份是私有的封装）。</summary>
    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateTrack), new Type[0])]
    internal static class UpdateTrackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(NRunMusicController __instance)
        {
            // ★★ v0.2.1593（用户 2026-12-23：「怎么进游戏后黑屏了」）：
            //   实机 godot.log：点「继续」→ `RunManager.EnterRoomInternal` → `NRunMusicController.UpdateTrack()`
            //   → **NullReferenceException** → 整条 EnterRoom 中断 ⇒ **黑屏**。
            //   反编译原版 `UpdateTrack()` 只有一句 `UpdateTrack(_runState.CurrentRoom.RoomType)` ——
            //   也就是说那一刻 `_runState` 或 `CurrentRoom` 还是空的（读档进房时原版自己就会踩）。
            //   这里在**进原版之前**先看一眼：读不到房间就跳过这一次（音乐本来就还没起来，跳过无害），
            //   绝不能因为一句音乐更新把整局读档打黑。
            try
            {
                if (RunStateOrRoomMissing(__instance))
                {
                    Logger.Log("[CharBoss] BGM：UpdateTrack 时 _runState/CurrentRoom 还是空的 ⇒ 跳过这一次" +
                               "（否则原版在 EnterRoom 里会 NRE ⇒ 点「继续」直接黑屏）");
                    return false;
                }
            }
            catch { /* 判不出来就照常放行 */ }

            // ★★ v0.2.1709（用户 2026-12-27 本地实战：Windows 事件日志 `.NET Runtime` 1026 给了完整托管栈）：
            //   **第 4 幕（Act4Heart 的 THE_ENDING）进火堆必崩**，coreclr 0xc0000005：
            //     GodotObject.Call ← NRunMusicController.UpdateTrack(RoomType) ← 本补丁 ← EnterRoomInternal
            //   反编译 `UpdateTrack(RoomType)`：
            //     if (_runState.CurrentRoom is RestSiteRoom)
            //         ((GodotObject)_proxy).Call(_updateCampfireAmbienceCallback, 0);   ← 就是这一句
            //   而那一幕的音乐 bank 加载失败（godot.log：`Act music bank failed to load after 3 attempts;
            //   path=res://banks/desktop/Act4Heart/Act4Heart.bank` —— 那个文件不在 Act4Heart.pck 里）
            //   ⇒ 原生层去调 update_campfire_ambience 时踩空。
            //   ⇒ 闸门：**当前房间是火堆** 且 **当前幕的 `MusicBankPaths` 一个都不存在** ⇒ 跳过原版这次更新。
            //   （只有这种「bank 缺失 + 火堆」的组合会被跳过，普通三幕与其它房间一个字节都不改。）
            if (CampfireWithMissingActBank(__instance))
            {
                Logger.Log("[CharBoss] BGM：火堆 + 本幕音乐 bank 缺失 ⇒ 跳过原版 UpdateTrack" +
                           "（原版那句 update_campfire_ambience 会在原生层崩：coreclr 0xc0000005）");
                return false;
            }

            // ⚠ 计数要在频率限制（`Due`）**之前**累加 —— 1.5 秒内可能有好几次，日志只留一行，但次数要准。
            try { UpdateTrackCalls++; } catch { /* 忽略 */ }
            Log("UpdateTrack", __instance, "（update_global_parameter Progress：战斗开始时=Elite/Boss、结束时=CombatEnd 7）");
            return true;
        }

        /// <summary>
        /// 「**当前房间是火堆，而且当前幕的音乐 bank 文件一个都不存在**」—— v0.2.1709 的崩溃闸门。
        /// 见 <see cref="Prefix"/> 里的说明：那个组合下原版 `UpdateTrack(RoomType)` 的
        /// `Call(update_campfire_ambience)` 会在原生层崩。
        /// 判不出来（反射拿不到 / 读不到 act）一律返回 false（照常放行，行为不变）。
        /// </summary>
        internal static bool CampfireWithMissingActBank(NRunMusicController? controller)
        {
            try
            {
                if (controller == null) return false;
                _runStateField ??= AccessTools.Field(typeof(NRunMusicController), "_runState");
                object? runState = _runStateField?.GetValue(controller);
                if (runState == null) return false;

                var t = runState.GetType();
                object? room = null;
                try { room = t.GetProperty("CurrentRoom")?.GetValue(runState); } catch { /* 忽略 */ }
                if (room == null)
                {
                    try { room = t.GetField("CurrentRoom")?.GetValue(runState); } catch { /* 忽略 */ }
                }
                if (room == null) return false;
                // 只认火堆（`RestSiteRoom`；按类型名判，避免跨版本类型差异）
                string roomName = room.GetType().Name;
                if (roomName.IndexOf("RestSite", StringComparison.OrdinalIgnoreCase) < 0) return false;

                // 当前幕 = Acts[CurrentActIndex]
                object? act = null;
                try
                {
                    object? idxObj = t.GetProperty("CurrentActIndex")?.GetValue(runState);
                    int idx = idxObj is int i ? i : -1;
                    var acts = t.GetProperty("Acts")?.GetValue(runState) as System.Collections.IList;
                    if (acts != null && idx >= 0 && idx < acts.Count) act = acts[idx];
                }
                catch { /* 忽略 */ }
                if (act == null) return false;

                string[]? paths = null;
                try { paths = act.GetType().GetProperty("MusicBankPaths")?.GetValue(act) as string[]; } catch { /* 忽略 */ }
                if (paths == null) return false;
                if (paths.Length == 0) return true;                  // 这一幕压根没声明 bank ⇒ 当缺失
                foreach (var p in paths)
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    try { if (Godot.FileAccess.FileExists(p)) return false; } catch { /* 忽略 */ }
                }
                return true;        // 一个都找不到 ⇒ bank 缺失
            }
            catch { return false; }
        }

        /// <summary>`_runState` / `CurrentRoom` 是不是还是空的（原版 `UpdateTrack()` 会直接 NRE）。</summary>
        private static bool RunStateOrRoomMissing(NRunMusicController? controller)
        {
            try
            {
                if (controller == null) return true;
                _runStateField ??= AccessTools.Field(typeof(NRunMusicController), "_runState");
                object? runState = _runStateField?.GetValue(controller);
                if (runState == null) return true;

                var t = runState.GetType();
                object? room = null;
                try { room = t.GetProperty("CurrentRoom")?.GetValue(runState); } catch { /* 忽略 */ }
                if (room == null)
                {
                    try { room = t.GetField("CurrentRoom")?.GetValue(runState); } catch { /* 忽略 */ }
                }
                return room == null;
            }
            catch { return false; }
        }

        private static FieldInfo? _runStateField;

        /// <summary>战斗结束那一次 `UpdateTrack` 正是胜利段落的起点 —— 顺手推一下延迟还原的时钟。</summary>
        [HarmonyPostfix]
        public static void Postfix()
        {
            try { if (BossBgm.HasPendingRestore) BossBgm.TickRestore((long)Godot.Time.GetTicksUsec()); }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// 同一个崩溃闸门也挂在 `UpdateTrack(RoomType)` 这个重载上（有人直接调它时同样要挡）。
    /// ⚠ 必须写死参数类型数组 —— `UpdateTrack` 有 3 个重载（无参 / RoomType / (string,float)），
    ///   只写 nameof 会 AmbiguousMatch。
    /// </summary>
    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateTrack),
        new[] { typeof(MegaCrit.Sts2.Core.Rooms.RoomType) })]
    internal static class UpdateTrackRoomTypePatch
    {
        [HarmonyPrefix]
        public static bool Prefix(NRunMusicController __instance)
            => !UpdateTrackPatch.CampfireWithMissingActBank(__instance);
    }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateMusicParameter),
        new[] { typeof(string), typeof(float) })]
    internal static class UpdateMusicParameterPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance, string label, float trackIndex)
            => Log("UpdateMusicParameter", __instance, $"({label}={trackIndex})");
    }

    [HarmonyPatch(typeof(NRunMusicController), nameof(NRunMusicController.UpdateCustomTrack),
        new[] { typeof(string), typeof(float) })]
    internal static class UpdateCustomTrackPatch
    {
        [HarmonyPrefix]
        public static void Prefix(NRunMusicController __instance, string customTrack, float label)
            => Log("UpdateCustomTrack", __instance, $"({customTrack}={label})");
    }
}

/// <summary>
/// **BGM 战后延迟还原的备用驱动**（用户 2026-10-30）。
///
/// 我们自己的战斗内每帧驱动（辉星/能量球/君王剑）在**离开战斗房之后就不跑了**，
/// 而「战斗结束后再放 4 秒才还原」这件事恰好发生在那个空档里 —— 只靠它有可能还原不了，
/// 于是 Boss 的音乐会一直拖进地图。
///
/// 这里挂原版 `NMapScreen._Process`（地图界面节点在整局里常驻，`_Process` 每帧都跑；
/// 它内部自己判断可见性，战斗期间也照跑），只在**确实有待办**时才做一次 long 比较，开销可忽略。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen),
    nameof(MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen._Process), new[] { typeof(double) })]
internal static class MusicRestoreDriverPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        try
        {
            if (!BossBgm.HasPendingRestore) return;
            BossBgm.TickRestore((long)Godot.Time.GetTicksUsec());
        }
        catch { /* 忽略 */ }
    }
}
