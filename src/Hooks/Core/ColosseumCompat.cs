using System;

namespace CharacterBosses.Core;

/// <summary>
/// 和「**【鲲冥fish】斗兽场 / Colosseum**」（工坊 id `3776808522`，程序集 `mvm`）的联动检测。
///
/// ⚠⚠ **这不是「斗蛐蛐」**。用户 2026-12-07 明确纠正：
///   > 「之前兼容的斗蛐蛐模组和这个斗兽场不是同一个，你别搞混了，别动和之前那个斗蛐蛐模组的兼容」
///   · 斗蛐蛐 = 程序集 `CricketFightMod` ⇒ 那套适配在 <see cref="CricketCompat"/> 里，**一个字都没动**；
///   · 斗兽场 = 程序集 **`mvm`**（命名空间 `Test.Scripts.*`）⇒ 就是本文件。
///   两者有不同的行为怪癖（例如「隐藏原版 CombatUi」是斗蛐蛐的已知行为，
///   不能想当然地认为斗兽场也一样），所以**必须分开判定、分别决定要不要适配**。
///
/// 本文件目前**只做检测**（`Installed` / `Version`），不挂任何行为分支 ——
/// 斗兽场要不要像斗蛐蛐那样改手牌栏出牌动画 / 特殊效果说明框 / 出牌队列回收，
/// 必须先在实机上看清它到底隐藏了什么、改了什么，再一处一处接，不能照着另一个模组猜。
///
/// 已知的对方接口（反编译 `Test.Scripts.Patches.MvSFightConsoleCmd`，v1.0.1）：
/// <code>
/// mvsfight &lt;克隆方怪物...&gt; vs &lt;非克隆方怪物...&gt;      // 例：mvsfight QUEEN vs FAT_GREMLIN GREMLIN_MERC
/// mvsfightencounter &lt;克隆方怪物...&gt; vs &lt;原版遭遇ID&gt;
/// mvsforcevote &lt;clones|originals&gt;      // 下注：强行投给哪一方
/// mvsfirst &lt;originals|clones&gt;          // 固定哪一方先手
/// </code>
/// 两侧各至少 1 只、可多只 ⇒ 原生支持 N vs M（含 2v2）。
/// </summary>
internal static class ColosseumCompat
{
    private static bool? _installed;
    private static long _lastScanTicks;
    private static string _version = "";
    private static string _matched = "";

    /// <summary>本机有没有装「斗兽场」（按已加载程序集判断）。</summary>
    /// <remarks>
    /// ⚠ **不能把 false 永久缓存**（v0.2.1116 实测踩过这个坑）：本模组的 `PatchAll` 跑在
    /// **斗兽场程序集被加载之前**，那一刻扫出来必然没有 `mvm` ⇒ 若把 false 记死，
    /// 所有斗兽场兼容（护栏、诊断、主菜单提示）会**永久关闭**。
    /// 现在的口径：**找到就永远为真**；没找到则**最多每 0.5 秒重扫一次**（调用点不频繁，够用）。
    /// </remarks>
    public static bool Installed
    {
        get
        {
            if (_installed == true) return true;

            long now = Environment.TickCount64;
            if (now - _lastScanTicks < 500) return false;
            _lastScanTicks = now;

            bool found = false;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string? name = null;
                    try { name = asm.GetName().Name; } catch { /* 动态程序集 */ }
                    if (name == null) continue;
                    if (!IsColosseum(name, asm)) continue;
                    found = true;
                    try { _version = asm.GetName().Version?.ToString() ?? ""; } catch { /* 忽略 */ }
                    _matched = name;
                    break;
                }
            }
            catch { /* 忽略 */ }

            if (found) _installed = true;
            return found;
        }
    }

    /// <summary>斗兽场版本号（拿不到就是空串），只用于日志诊断。</summary>
    public static string Version => Installed ? _version : "";

    /// <summary>命中的程序集名（日志诊断用）。</summary>
    public static string MatchedAssembly => Installed ? _matched : "";

    /// <summary>
    /// 这个程序集是不是「斗兽场」。
    /// 认程序集名 `mvm`；再用类型探测兜一层（对方哪天改了程序集名也还认得出来）。
    /// ⚠ 故意**不认** `CricketFightMod` —— 那是另一个模组（斗蛐蛐），归 <see cref="CricketCompat"/>。
    /// </summary>
    private static bool IsColosseum(string assemblyName, System.Reflection.Assembly asm)
    {
        if (assemblyName.Equals("mvm", StringComparison.OrdinalIgnoreCase)) return true;

        try
        {
            foreach (var probe in new[]
                     {
                         "Test.Scripts.Patches.MvSFightConsoleCmd",
                         "Test.Scripts.Patches.ChaosBattleGenerator",
                         "Test.Scripts.Entry",
                     })
            {
                if (asm.GetType(probe, throwOnError: false) != null) return true;
            }
        }
        catch { /* 忽略 */ }

        return false;
    }

    /// <summary>启动时打一行（只在 `BuildInfo.LogOnce` 里调一次，避免每帧探测）。</summary>
    internal static void LogOnce()
    {
        try
        {
            if (Installed) Logger.Log($"[CharBoss] 斗兽场（Colosseum）：已检测到（程序集 {MatchedAssembly} {Version}）" +
                                      " —— 与「斗蛐蛐 CricketFightMod」是两个不同模组，本模组暂只做识别、未启用任何行为适配");
            // 意图「费用」纯计算的自检（用户 2026-12-07 给的两条口径当断言；只算不显示）
            if (Installed) ArenaIntentCost.SelfCheck();
        }
        catch { /* 纯诊断 */ }
    }
}
