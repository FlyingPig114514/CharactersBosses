using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace CharacterBosses;

[ModInitializer("Initialize")]
public static class ModEntry
{
    public static readonly string ModId = "CharacterBosses";
    public static readonly string ModName = "CharacterBosses";

    public static void Initialize()
    {
        var harmony = new Harmony(ModId);

        // ★ 2026-11-05（双版本适配，用户要求 v0.107 正式版 + v0.111 beta 都能用）：
        //   原版这里是 `harmony.PatchAll()` —— 它对每个补丁类调 `PatchClassProcessor.Patch()`，
        //   而**任何一个类挂不上（目标方法在新版/旧版里不存在、或重载解析不到）都会抛 HarmonyException
        //   并中断整轮补丁**，表现就是游戏里那句「模组的程序集DLL初始化失败」，且**后面的补丁一个都没装**。
        //   （实测：107 上 `JugglingNoClonePatch` 打 `JugglingPower.BeforeCardPlayed` —— 这个方法 107 的
        //     JugglingPower 没有声明（只有 111 有），Harmony 按 DeclaredOnly 解析 ⇒ 目标为 null ⇒ 整轮中断。）
        //   所以改成**逐类 try/catch**：挂不上的类记一行日志并跳过，其余补丁照常生效。
        int patched = 0, failed = 0;
        foreach (var type in AccessTools.GetTypesFromAssembly(typeof(ModEntry).Assembly))
        {
            try
            {
                var processor = harmony.CreateClassProcessor(type);
                var result = processor?.Patch();
                if (result != null) patched += result.Count;
            }
            catch (Exception e)
            {
                failed++;
                try
                {
                    Logger.Log($"[{ModName}] 补丁类 {type.Name} 挂载失败（已跳过，不影响其它补丁）: " +
                               $"{e.GetType().Name}: {e.Message}");
                }
                catch { /* 忽略 */ }
            }
        }

        Logger.Log($"[{ModName}] Mod loaded! Hooks active.（打上的补丁目标 {patched} 个，失败补丁类 {failed} 个）");

        // 启动就把「构建指纹 + 游戏版本 + 兼容层探测结果」写进 mod_log，
        // 这样排查双版本问题时不用等某个钩子先触发。
        try { Core.BuildInfo.LogOnce(); } catch { /* 忽略 */ }

#if STS2_107
        // 107 调试用：给「BeforeCardPlayed」的每个监听者挂 enter/leave 日志（定位卡死用）
        try { CharacterBosses.Patches.BeforeCardPlayedListenerTrace.Install(); } catch { /* 忽略 */ }
#endif
    }
}

public static class Logger
{
    /// <summary>
    /// 日志路径（<c>%APPDATA%\SlayTheSpire2\logs\mod_log.txt</c>）。真正的写盘在
    /// <see cref="CharacterBosses.Core.LogSink"/> 里（异步批量 + 5 MB 轮转）。
    /// </summary>
    private static readonly string LogPath;

    static Logger()
    {
        LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SlayTheSpire2", "logs", "mod_log.txt"
        );
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
    }

    /// <summary>
    /// 记一行日志。★ v0.2.1215：**不再每行开→写→关文件**（那在实测里是 0.264 ms/行、
    /// 峰值 493 行/秒 ⇒ 主线程一秒被吞 130 ms，玩家感知成「卡」）。现在只入队，
    /// 由后台线程每 250 ms 用同一个句柄批量落盘。行格式与时间戳一字未改。
    /// </summary>
    public static void Log(string message)
    {
        try
        {
            CharacterBosses.Core.LogSink.Write($"[{DateTime.Now:HH:mm:ss}] {message}");
        }
        catch
        {
            /* 日志绝不影响游戏 */
        }
    }
}

