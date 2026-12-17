using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CharacterBosses.Patches;

/// <summary>
/// **「这一场是对着控制台打的」** —— 用户 2026-12-17：
/// 「并非误判，确实是我用控制台打的。**还是让控制台的数据不会被统计吧，避免污染数据**」。
///
/// ## 为什么以前是「猜」的
/// 统计里排除控制台局靠的是 `Telemetry.FinalizeFight` 里那道**间接**判据：
/// 「本场遭遇 id 里含不含本幕阵容的某个 Key」——对**我们自己的** Boss 够用
/// （控制台 `fight &lt;别的幕的遭遇&gt;` 必然对不上本幕阵容）。
/// 但第三方附属模组的 Boss（工坊「玩家boss：蕾忍」的 `LEXNINJA_*`）本来就不在我们的阵容里 ⇒
/// 这条间接判据对它**永远成立**（会把正常遇到的蕾忍也标成控制台局）。
///
/// ## 现在：直接认「是不是控制台开的这一场」
/// 给原版开发控制台的 `fight` 命令（`FightConsoleCmd.Process`，装了 mod 就可用 —— 见
/// `docs/plans/console-boss-debug.md`）挂一个**前缀**，命令跑过就调
/// `Core.Telemetry.NoteConsoleFight(...)` 记一笔 ⇒ `FinalizeFight` 直接把这一场标 `console:`。
/// 判定与「阵容对不对得上」彻底解耦：
///   · 控制台 `fight` 开的局 ⇒ **一定**不统计（`lineup` 前缀 `console:`，统计脚本默认丢掉）；
///   · 正常流程遇到的局（含附属模组的 Boss）⇒ 不标，照常统计。
/// 只加一行静态标记，不改任何战斗状态；类型/方法找不到（旧版没有控制台）就整个补丁不挂。
/// </summary>
[HarmonyPatch]
internal static class ConsoleFightTracePatch
{
    [HarmonyTargetMethod]
    internal static MethodBase? Target()
    {
        try
        {
            var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.DevConsole.ConsoleCommands.FightConsoleCmd");
            if (type == null) return null;
            return type.GetMethod("Process", BindingFlags.Instance | BindingFlags.Public,
                null, new[] { typeof(Player), typeof(string[]) }, null);
        }
        catch { return null; }
    }

    [HarmonyPrefix]
    private static void Prefix(string[]? args)
    {
        try
        {
            string what = "fight";
            if (args != null && args.Length > 0) what = "fight " + string.Join(" ", args);
            Core.Telemetry.NoteConsoleFight(what);
        }
        catch { /* 打标记失败绝不影响控制台命令 */ }
    }
}
