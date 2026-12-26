using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 主菜单一出现就做的四件事（每件都在自己的 try/catch 里，谁炸都不影响其它三件）：
///   ① 预读配置（顺手把旧版 `charbosses_config.json` 迁成 `.cfg` 并删掉旧文件）；
///   ② 把「CharacterBosses · 设置」按钮挂到主菜单按钮列（★ 2026-12-11 起配置页是**我们自己的面板**，
///      不再往 BaseLib 的「模组配置」子菜单里注册 —— 见 <see cref="Config.BossConfigUi"/>）；
///   ③ 首次加载时用原版弹窗问一次「要不要记录本地游玩数据」；
///   ④ 没装前置 BaseLib 时用同一个原版弹窗提醒一次（此时只有**联机勾选同步**不可用，
///      配置界面照常可用）。
///
/// ⚠ 为什么挂 <c>NMainMenu._Ready</c> 而不是别处：模组是在 `NGame` 启动流程里加载的，
///   等我们的 Harmony 补丁生效时 `NGame._Ready` 往往已经在跑了，那一次调用不会再走到新加的后缀
///   （实测：只挂 `NGame._Ready` 时日志里一条都没有）。主菜单是**每次回主菜单都会重新创建**的，
///   所以这个切点稳定可靠。
/// </summary>
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class BossConfigRegisterMainMenuPatch
{
    [HarmonyPostfix]
    public static void Postfix(NMainMenu __instance)
    {
        // ★ v0.2.874（作者 2026-11-22：「新上传的数据只有我自己打的，都有玩家直播玩了」）：
        //   弹「要不要上传数据」的窗口、以及配置入口，全挂在这一个补丁上。
        //   如果游戏改版后 `NMainMenu._Ready` 变了（Harmony 整类失败）或者别的补丁把这里挡掉，
        //   **新玩家就永远等不到那个弹窗** ⇒ 他们不会同意上传 ⇒ 表里只有作者自己的数据。
        //   作者本机看不出问题（他的 cfg 早就 asked=true）。
        //   ⇒ 这里打一行「补丁已生效」，配合 `数据记录询问：…` 那几行就能一眼分清
        //     「补丁没上」还是「弹窗没弹」还是「玩家选了否」。
        LogPatchAliveOnce();

        // 先把配置读一遍：顺手把旧版 `charbosses_config.json` 迁成 `.cfg` 并删掉旧文件
        //（游戏扫描 mod 目录时会把每个 *.json 当清单反序列化，旧文件会一直报警）。
        try { BossConfig.EnsureLoaded(); }
        catch (Exception e) { Logger.Log("[CharBoss] 配置预加载（主菜单）失败（忽略）: " + e.Message); }

        // 配置界面入口：主菜单按钮 + 调试开关（charbosses_open_config.txt）。幂等、零 BaseLib 依赖。
        try { Config.BossConfigUi.Install(__instance); }
        catch (Exception e) { Logger.Log("[CharBoss] 配置入口挂载（主菜单）失败（忽略）: " + e.Message); }

        // 首次加载本模组：用**原版的通用弹窗**问一次「要不要记录本地游玩数据」
        //（用户 2026-10-30；默认关，问过一次就记下来，以后不再打扰。见 UI/TelemetryConsentPrompt.cs）
        try { CharacterBosses.UI.TelemetryConsentPrompt.MaybeAsk(); }
        catch (Exception e) { Logger.Log("[CharBoss] 数据记录询问（补丁）失败（忽略）: " + e.Message); }

        // ★★ v0.2.1653（用户 2026-12-26：「你试着进行一下适配」）：**斗蛐蛐（CricketFight）**的选怪列表
        //   **在主菜单就登记**（幂等；没装它 / 已登记就立刻早退）。放这里而不是只放帧回调：
        //   帧回调挂在战斗 UI 节点上（主菜单不跳），而斗蛐蛐一进战斗房就要拿选怪列表。
        try { Core.CricketDuelCompat.TryInstall(); }
        catch { /* 纯兼容，失败不影响本体 */ }

        // ★ v0.2.587：没装前置 BaseLib 时，用同一个原版弹窗**提醒一次**哪些功能不可用
        //（用户：「改成软依赖，但要在玩家没装 baselib 时警告玩家有的功能不可用」）
        try { CharacterBosses.UI.BaseLibMissingNotice.MaybeWarn(); }
        catch (Exception e) { Logger.Log("[CharBoss] BaseLib 缺失提醒（补丁）失败（忽略）: " + e.Message); }
    }

    private static bool _aliveLogged;

    /// <summary>
    /// 只打一次：证明「主菜单这个切点」在我们的模组里确实跑到了。
    ///
    /// 为什么需要它（v0.2.874）：数据上传全靠这里弹出的同意弹窗。玩家反馈「表里只有作者自己的数据」时，
    /// 有这一行就能立刻分清三种情况：
    ///   · 日志里**没有**这一行 ⇒ 补丁没生效（游戏改版后 `NMainMenu._Ready` 变了 / 被别的模组挡住）；
    ///   · 有这一行、但没有 `数据记录询问：…` ⇒ 询问逻辑自己早退了；
    ///   · 有 `数据记录询问：玩家选择…` ⇒ 弹窗正常，玩家选了「否」。
    /// </summary>
    private static void LogPatchAliveOnce()
    {
        try
        {
            if (_aliveLogged) return;
            _aliveLogged = true;
            Logger.Log("[CharBoss] 主菜单补丁已生效（配置入口 / 数据记录询问 / BaseLib 提醒都在这一帧跑）");
        }
        catch { /* 纯日志 */ }
    }
}
