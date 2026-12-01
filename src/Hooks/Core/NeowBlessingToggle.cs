using System;
using System.IO;

namespace CharacterBosses.Core;

/// <summary>
/// 「涅奥的祝福」出现开关（玩家版）。
///
/// 历史：
///   · 以前只有一个**文件开关**：mod 目录下存在 <c>charbosses_neow_relic.txt</c> 才让它出现在涅奥选项里；
///   · ★ v0.2.1022（用户 2026-11-30）：改成**设置页开关**（两个）：
///       ① <see cref="SettingEnabled"/>（`BossConfig.NeowBlessingPlayer`）：开启后它参与涅奥第三个先古选项
///          （「代价先古」）那一池的随机 —— 和华美发束 / 诅咒珍珠这些「有代价」的先古遗物同池，不保证每局都有；
///       ② <see cref="AlwaysEnabled"/>（子开关，主开关关闭时无效）：第三个先古遗物**必定**是「涅奥的祝福」。
///   · **联机以房主为准**（本模组其它影响游戏的设置同一套口径）。
///   · 旧文件开关**仍然兼容**（任一开启即生效），免得老玩家升级后设置被重置。
///
/// ⚠ 角色 Boss 侧的携带不受这个开关影响 —— Boss 永远带着它。
/// </summary>
public static class NeowBlessingToggle
{
    public const string FileName = "charbosses_neow_relic.txt";

    private static bool _loaded;
    private static bool _fileEnabled;

    /// <summary>旧的文件开关（兼容用）。</summary>
    public static bool FileEnabled
    {
        get
        {
            if (_loaded) return _fileEnabled;
            _loaded = true;
            try
            {
                var dir = Path.GetDirectoryName(typeof(NeowBlessingToggle).Assembly.Location);
                _fileEnabled = !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, FileName));
                Logger.Log($"[CharBoss] 涅奥的祝福：文件开关 {( _fileEnabled ? "存在" : "不存在")}");
            }
            catch
            {
                _fileEnabled = false;
            }
            return _fileEnabled;
        }
    }

    /// <summary>设置页主开关（联机时非房主读房主的值 —— 见 <see cref="BossPicksSync.HostNeowBlessing"/>）。</summary>
    public static bool SettingEnabled
    {
        get
        {
            try
            {
                // ★ v0.2.1022：房主广播过就以房主为准（用户：「联机时这个选项以房主为准」）
                if (BossPicksSync.HostNeowBlessing is bool host) return host;
                return BossConfig.NeowBlessingPlayer;
            }
            catch { return false; }
        }
    }

    /// <summary>设置页子开关：第三个先古遗物**必定**是它（主开关关闭时永远 false）。</summary>
    public static bool AlwaysEnabled
    {
        get
        {
            try
            {
                bool master = SettingEnabled;
                bool always = BossPicksSync.HostNeowBlessingAlways is bool hostAlways
                    ? hostAlways
                    : BossConfig.NeowBlessingPlayerAlways;
                return master && always;
            }
            catch { return false; }
        }
    }

    /// <summary>总开关：设置页主开关 **或** 旧文件开关。</summary>
    public static bool Enabled => SettingEnabled || FileEnabled;

    /// <summary>启动时打一行汇总（谁开了、是否必定出现），方便对日志。</summary>
    internal static void LogState()
    {
        try
        {
            Logger.Log($"[CharBoss] 涅奥的祝福：设置={(SettingEnabled ? "开" : "关")} 文件={(FileEnabled ? "有" : "无")}" +
                       $" 必定出现={(AlwaysEnabled ? "开" : "关")} ⇒ 总开关={(Enabled ? "开" : "关")}（联机以房主为准）");
        }
        catch { /* 忽略 */ }
    }
}
