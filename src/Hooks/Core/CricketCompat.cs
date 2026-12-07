using System;
using System.Linq;

namespace CharacterBosses.Core;

/// <summary>
/// 和「怪物乱斗 / 斗蛐蛐（CricketFightMod）」的联动检测。
///
/// 用户 2026-11-08：配置界面里专门开一节斗蛐蛐的设置，**只有装了怪物乱斗才显示**；
/// 没装就整节不出现，避免给不玩斗蛐蛐的人塞一堆看不懂的选项。
/// </summary>
internal static class CricketCompat
{
    private static bool? _installed;
    private static string _version = "";

    /// <summary>本机有没有装斗蛐蛐（按已加载程序集判断，比扫目录可靠）。</summary>
    public static bool Installed
    {
        get
        {
            if (_installed is bool known) return known;
            bool found = false;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string? name = null;
                    try { name = asm.GetName().Name; } catch { /* 动态程序集 */ }
                    if (name == null) continue;
                    if (!IsCricket(name, asm)) continue;
                    found = true;
                    try { _version = asm.GetName().Version?.ToString() ?? ""; } catch { /* 忽略 */ }
                    break;
                }
            }
            catch { /* 忽略 */ }

            _installed = found;
            if (found)
            {
                try { Logger.Log($"[CharBoss] 斗蛐蛐：已检测到（{_matchedName} {_version}）"); }
                catch { /* 忽略 */ }
            }
            return found;
        }
    }

    /// <summary>命中的那个程序集名（日志用）。</summary>
    private static string _matchedName = "";

    /// <summary>
    /// 这个程序集是不是「斗蛐蛐 / 斗兽场」。
    ///
    /// ★ v0.2.1108（用户 2026-12-07 截图：工坊模组「【鲲冥fish】斗兽场 / Colosseum」，id 3776808522）：
    ///   那个模组的**程序集名是 `mvm`**（命名空间 `Test.Scripts.*`），而我们以前只认
    ///   `CricketFightMod` ⇒ 装的是斗兽场时下面这 5 处适配**全部静默失效**：
    ///   配置页的斗蛐蛐那一节、观者的 `WatcherCricketRule`、手牌栏出牌动画（`BossHandPlayFx`）、
    ///   特殊效果自改自绘说明框（`BossSpecialUi`）、以及出牌队列的残留卡面回收。
    ///   现在两种名字都认，另外按**类型探测**兜一层（对方改程序集名也还能认出）。
    /// </summary>
    private static bool IsCricket(string assemblyName, System.Reflection.Assembly asm)
    {
        if (assemblyName.Equals("CricketFightMod", StringComparison.OrdinalIgnoreCase)
            || assemblyName.Equals("mvm", StringComparison.OrdinalIgnoreCase))
        {
            _matchedName = assemblyName;
            return true;
        }

        // 类型探测：斗兽场自己一定会带这些类型之一（命名空间 Test.Scripts.*）
        try
        {
            foreach (var probe in new[] { "Test.Scripts.Entry", "Test.Scripts.Patches.MvSFightConsoleCmd", "Test.Scripts.Patches.ChaosBattleGenerator" })
            {
                if (asm.GetType(probe, throwOnError: false) != null)
                {
                    _matchedName = assemblyName + "（按类型 " + probe + " 认出）";
                    return true;
                }
            }
        }
        catch { /* 忽略 */ }

        return false;
    }

    /// <summary>斗蛐蛐版本号（拿不到就是空串），只用于配置界面显示。</summary>
    public static string Version => Installed ? _version : "";
}
