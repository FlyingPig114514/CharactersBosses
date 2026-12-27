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
        var failedNames = new List<string>();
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
                try { failedNames.Add(type.Name); } catch { /* 忽略 */ }
                try
                {
                    // ★ v0.2.1703（玩家 111 日志实证）：`HarmonyException: Patching exception in method X`
                    //   的**真正原因在 InnerException 里**（`Parameter "xxx" not found in method` /
                    //   `AmbiguousMatchException` / 类型加载失败…）。以前只打 `e.Message` ⇒
                    //   看到日志也不知道为什么挂不上（那一轮排查等于白跑）。现在把内层链 + 前三帧一起打。
                    Logger.Log($"[{ModName}] 补丁类 {type.Name} 挂载失败（已跳过，不影响其它补丁）: {Describe(e)}");
                }
                catch { /* 忽略 */ }
            }
        }

        Logger.Log($"[{ModName}] Mod loaded! Hooks active.（打上的补丁目标 {patched} 个，失败补丁类 {failed} 个）");
        if (failedNames.Count > 0)
        {
            // ★ v0.2.1703：一行汇总 —— 玩家复制日志时不容易漏，也方便两端对比「谁多挂了/少挂了一个」。
            try
            {
                Logger.Log($"[{ModName}] 本次没挂上的补丁类（{failedNames.Count} 个，" +
                           "「别的模组没装」属正常，其余要么等那个模组要么等我们修）: " +
                           string.Join(", ", failedNames));
            }
            catch { /* 忽略 */ }
        }

        // 启动就把「构建指纹 + 游戏版本 + 兼容层探测结果」写进 mod_log，
        // 这样排查双版本问题时不用等某个钩子先触发。
        try { Core.BuildInfo.LogOnce(); } catch { /* 忽略 */ }

#if STS2_107
        // 107 调试用：给「BeforeCardPlayed」的每个监听者挂 enter/leave 日志（定位卡死用）
        try { CharacterBosses.Patches.BeforeCardPlayedListenerTrace.Install(); } catch { /* 忽略 */ }
#endif
    }

    /// <summary>
    /// 把补丁挂载失败的**真正原因**拼出来（v0.2.1703）：`HarmonyException` 的壳子只有一句
    /// `Patching exception in method X`，真因在 `InnerException`（Harmony 会把
    /// `Parameter "props" not found in method` 这类塞进去）。带上前三帧便于定位是哪个补丁方法。
    /// </summary>
    private static string Describe(Exception e)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(e.GetType().Name).Append(": ").Append(e.Message);
            var inner = e.InnerException;
            for (int i = 0; inner != null && i < 3; i++, inner = inner.InnerException)
            {
                sb.Append(" ⟵ ").Append(inner.GetType().Name).Append(": ").Append(inner.Message);
            }
            string st = e.StackTrace ?? "";
            if (st.Length > 0)
            {
                string[] frames = st.Split('\n');
                for (int i = 0; i < frames.Length && i < 3; i++)
                {
                    string f = frames[i].Trim();
                    if (f.Length > 0) sb.Append(" ‹ ").Append(f);
                }
            }
            return sb.ToString();
        }
        catch { return e.GetType().Name + ": " + e.Message; }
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

