using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **主界面音乐**的四处切点（逻辑全在 <see cref="MenuBgm"/>，这里只做接线）。
///
///   ① `NMainMenu._Ready`（postfix）—— 主菜单**每次**回主菜单都会重建，是最稳的「进主界面」时机
///      （配置入口 `BossConfigRegisterMainMenuPatch` 用的也是这一个切点）；
///   ② `NAudioManager.PlayMusic(string)`（**prefix 返回 false**）—— 原版主界面曲
///      `event:/music/menu_update` 就是在 `NMainMenu._Ready` 里由它起播的；我们接管时直接跳过原方法
///      ⇒ 那颗 FMOD 事件根本不会响（这是「压掉原版」最干净的做法，不用先起后停）；
///   ③ `NAudioManager.StopMusic()`（prefix）—— 「继续单人游戏」进 run 时原版会先停音乐，
///      那一刻我们要跟着闭嘴，别把主界面曲拖进 run；仍在主界面时则忽略；
///   ④ `NAudioManager.SetBgmVol / SetMasterVol`（postfix）—— 原版音量只作用于 FMOD，
///      我们自己的 `AudioStreamPlayer` 得自己换算，玩家拖动音量条时跟着走。
///
/// ⚠ **每一个都写死参数类型**（见 `MusicTracePatch.cs` 里那次实机事故：同名重载会让
///   Harmony 抛 `AmbiguousMatchException` ⇒ 整个 `PatchAll` 中断 ⇒ 本模组所有补丁都没挂上）。
///   上面这几个经过反编译核对都只有一份，但仍然显式给出类型，避免以后游戏加重载时炸掉。
/// </summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready), new Type[0])]
internal static class MenuBgmMainMenuReadyPatch
{
    [HarmonyPostfix]
    public static void Postfix(NMainMenu __instance)
    {
        try { MenuBgm.OnMainMenuReady("NMainMenu._Ready"); }
        catch (Exception e) { Logger.Log("[CharBoss] 主界面音乐：主菜单切点异常（忽略）: " + e.Message); }
    }
}

/// <summary>原版要起播一条音乐：我们要接管主界面曲时**跳过原方法**（返回 false）。</summary>
[HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.PlayMusic), new[] { typeof(string) })]
internal static class MenuBgmSuppressVanillaPatch
{
    [HarmonyPrefix]
    public static bool Prefix(string music)
    {
        try { return MenuBgm.SuppressVanillaMenuMusic(music); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 主界面音乐：PlayMusic 拦截异常（照常放原版）: " + e.Message);
            return true;
        }
    }
}

/// <summary>原版要停音乐：如果它是「进 run」时停的，我们也跟着停。</summary>
[HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.StopMusic), new Type[0])]
internal static class MenuBgmFollowStopPatch
{
    [HarmonyPrefix]
    public static void Prefix()
    {
        try { MenuBgm.OnVanillaStopMusic(); }
        catch (Exception e) { Logger.Log("[CharBoss] 主界面音乐：跟随停音乐异常（忽略）: " + e.Message); }
    }
}

/// <summary>音乐 / 主音量设置变化 ⇒ 重算我们自己播放器的 `VolumeDb`。</summary>
[HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.SetBgmVol), new[] { typeof(float) })]
internal static class MenuBgmBgmVolumePatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        try { MenuBgm.SyncVolume(); } catch { /* 忽略 */ }
    }
}

/// <summary>同理：主音量变化。</summary>
[HarmonyPatch(typeof(NAudioManager), nameof(NAudioManager.SetMasterVol), new[] { typeof(float) })]
internal static class MenuBgmMasterVolumePatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        try { MenuBgm.SyncVolume(); } catch { /* 忽略 */ }
    }
}
