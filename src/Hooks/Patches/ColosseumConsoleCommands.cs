using System;
using System.Reflection;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CharacterBosses.Patches;

/// <summary>
/// 把「斗兽场 / Colosseum（`mvm`）」那几个控制台命令**重新接到 0.114 的命令派发上**。
///
/// == 为什么它的命令会「不存在」==
/// 它是用 Harmony 前缀拦 `RoomConsoleCmd.Process` 来实现 `mvsfight` 的（见
/// `Test.Scripts.Patches.MvSFightConsoleCmd`）。而 **0.114.0 的命令派发已经改成「按名字查字典」**：
/// <code>
/// // DevConsole（0.114.0）
/// foreach (Type item in AbstractConsoleCmdSubtypes.All
///              .Concat(ReflectionHelper.GetSubtypesInMods&lt;AbstractConsoleCmd&gt;()))
///     RegisterCommand((AbstractConsoleCmd)Activator.CreateInstance(item));   // _commands[CmdName] = cmd
/// ...
/// if (_commands.TryGetValue(cmdName.ToLowerInvariant(), out var cmd)) ...
/// else → "The command 'mvsfight' does not exist."
/// </code>
/// `mvsfight` 从来没被注册成命令名 ⇒ `RoomConsoleCmd.Process` 那个前缀**永远收不到它** ⇒ 报不存在。
/// （注意：它的模组本身**已经初始化成功**了 —— 我们的改名表补丁生效后，它的
/// `[MVM] Public compatibility build` / `Harmony installation verified: True` 都打出来了。）
///
/// == 本文件做的事 ==
/// 在**我们自己的程序集**里注册几个真正的 `AbstractConsoleCmd` 子类 —— 0.114 的
/// `GetSubtypesInMods&lt;AbstractConsoleCmd&gt;()` 会自动扫描到它们 —— `Process` 里把参数原样
/// 转发给 mvm 自己的 `MvSFightConsoleCmd.Prefix`（反射调用，拿不到就老实报「未安装」）。
/// 这样命令名、参数解析、执行逻辑仍然全是它自己的代码，我们只补「注册」这一环。
///
/// ⚠ 只在装了斗兽场时才有意义；没装的时候这几条命令会回一句「斗兽场未安装」。
/// ⚠ 与「斗蛐蛐（`CricketFightMod`）」无关。
/// </summary>
internal static class ColosseumConsoleForward
{
    private const string CommandTypeName = "Test.Scripts.Patches.MvSFightConsoleCmd";

    /// <summary>反射取到它那个 `Prefix(ref CmdResult, Player?, string[])`。</summary>
    private static MethodInfo? ResolvePrefix()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = null;
                try { name = asm.GetName().Name; } catch { /* 动态程序集 */ }
                if (name == null || !name.Equals("mvm", StringComparison.OrdinalIgnoreCase)) continue;

                var type = asm.GetType(CommandTypeName, throwOnError: false);
                var method = type?.GetMethod("Prefix",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (method == null) continue;

                var ps = method.GetParameters();
                if (ps.Length == 3 && ps[1].ParameterType == typeof(Player)
                    && ps[2].ParameterType == typeof(string[])) return method;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 把 `mvsfight …` 这一串原样交给斗兽场自己的实现。
    /// <paramref name="args"/> 是**去掉命令名之后**的参数（0.114 的 `Process` 就是这么给的），
    /// 这里再把它拼回它期望的 `[cmd, …]` 形式。
    /// </summary>
    internal static CmdResult Forward(string cmd, Player issuingPlayer, string[]? args)
    {
        try
        {
            var prefix = ResolvePrefix();
            if (prefix == null) return new CmdResult(false, "斗兽场（mvm）未安装，或它的控制台补丁结构变了 ⇒ 这条命令不可用");

            var full = new string[(args?.Length ?? 0) + 1];
            full[0] = cmd;
            if (args != null) Array.Copy(args, 0, full, 1, args.Length);

            object?[] argv = { null, issuingPlayer, full };
            object? handled = prefix.Invoke(null, argv);
            if (argv[0] is CmdResult result) return result;
            if (handled is bool b && !b) return new CmdResult(true, "");
            return new CmdResult(false, "斗兽场没有返回结果（它的 Prefix 签名可能变了）");
        }
        catch (Exception e)
        {
            try { Logger.Log($"[CharBoss] 斗兽场命令转发失败（{cmd}）: {e.GetType().Name}: {e.Message}"); } catch { }
            return new CmdResult(false, "斗兽场命令执行失败：" + e.Message);
        }
    }
}

/// <summary>`mvsfight &lt;克隆方…&gt; vs &lt;非克隆方…&gt;` —— 让指定怪物互打（转发给斗兽场）。</summary>
public sealed class MvSFightConsoleCommand : AbstractConsoleCmd
{
    public override string CmdName => "mvsfight";
    public override string Args => "<克隆方怪物...> vs <非克隆方怪物...>";
    public override string Description => "斗兽场：让指定怪物互打（转发给 mvm 自己的实现）";
    public override bool IsNetworked => false;
    public override bool DebugOnly => false;
    public override CmdResult Process(Player issuingPlayer, string[] args)
        => ColosseumConsoleForward.Forward("mvsfight", issuingPlayer, args);
}

/// <summary>`mvsfightencounter &lt;克隆方…&gt; vs &lt;原版遭遇ID&gt;`。</summary>
public sealed class MvSFightEncounterConsoleCommand : AbstractConsoleCmd
{
    public override string CmdName => "mvsfightencounter";
    public override string Args => "<克隆方怪物...> vs <原版遭遇ID>";
    public override string Description => "斗兽场：让指定怪物去打一个原版遭遇（转发给 mvm 自己的实现）";
    public override bool IsNetworked => false;
    public override bool DebugOnly => false;
    public override CmdResult Process(Player issuingPlayer, string[] args)
        => ColosseumConsoleForward.Forward("mvsfightencounter", issuingPlayer, args);
}

/// <summary>`mvsfirst &lt;originals|clones&gt;` —— 固定哪一方先手。</summary>
public sealed class MvSFirstConsoleCommand : AbstractConsoleCmd
{
    public override string CmdName => "mvsfirst";
    public override string Args => "<originals|clones>";
    public override string Description => "斗兽场：固定哪一方先手（转发给 mvm 自己的实现）";
    public override bool IsNetworked => false;
    public override bool DebugOnly => false;
    public override CmdResult Process(Player issuingPlayer, string[] args)
        => ColosseumConsoleForward.Forward("mvsfirst", issuingPlayer, args);
}

/// <summary>`mvsforcevote &lt;clones|originals&gt;` —— 下注时强行投票。</summary>
public sealed class MvSForceVoteConsoleCommand : AbstractConsoleCmd
{
    public override string CmdName => "mvsforcevote";
    public override string Args => "<clones|originals>";
    public override string Description => "斗兽场：下注时强行把票投给某一方（转发给 mvm 自己的实现）";
    public override bool IsNetworked => false;
    public override bool DebugOnly => false;
    public override CmdResult Process(Player issuingPlayer, string[] args)
        => ColosseumConsoleForward.Forward("mvsforcevote", issuingPlayer, args);
}
