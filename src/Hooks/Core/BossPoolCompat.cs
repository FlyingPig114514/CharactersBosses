using System;
using HarmonyLib;

namespace CharacterBosses.Core;

/// <summary>
/// 与工坊模组「**自定义 Boss 池**」（`BossPool`，作者 Coliber，id 3800044671）的兼容。
///
/// 用户 2026-12-09 转来的玩家留言：
/// <code>
/// hopefully this can get compatibility with boss pool mod and just be added into the pool of
/// available bosses, and not just take them all over
/// </code>
///
/// ## BossPool 是怎么工作的（反编译 `BossPool.dll` 实证）
///   · `BossPool.Code.Patches.AllBossEncountersPatch` —— 枚举**所有** Boss 遭遇（含其它模组加的）
///   · `BossPool.Code.Patches.DiscoveryOrderBossPoolPatch` —— 接管「这一幕抽哪个 Boss」
///   · `BossPool.Code.Patches.RememberGenerationRngPatch` —— 记住生成用的 RNG
///   · `BossPool.Code.BossPoolSettings` / `ActEditor` / `BossPoolUI` —— 设置界面里按幕配池
///   · `BossPool.Code.Patches.BossPool*MusicPatch` ×4 —— 按抽中的 Boss 放对应 BGM
///
/// ## 为什么装了它就冲突
/// 不是它发现不了我们（我们的遭遇都在 `ModelDb` 里，它会自动列出来），
/// 而是**我们抢了 Boss 槽**：`CharBossEncounters.ForVanillaBossCore` 会在每一幕**强制替换**成
/// 我们的角色 Boss，`BossSlotPatches` 还会把结论写进存档槽 ⇒ BossPool 抽出来的东西随后被覆盖，
/// 玩家体感就是「这个模组把所有 Boss 全顶掉了」。
///
/// ## 兼容口径（用户 2026-12-09 认可）
/// **检测到 BossPool 就让它说了算** —— 我们这一层直接返回「不替换」，把每一幕的 Boss 交给它的池子；
/// 我们的 12+ 套遭遇照旧留在 `ModelDb`，于是会**自动出现在它的设置界面**里，玩家想抽就勾上。
/// 我们自己「按幕 / 按地图 / 模式」的开关不受影响（它只能让位，不能强迫我们替换）。
///
/// ⚠ 只用**按 id / 类型名探测**：BossPool 依赖 `BaseLib`，我们**不依赖**它，也不能硬引用它的程序集
///   （否则没装它的玩家会加载失败）。
/// </summary>
internal static class BossPoolCompat
{
    private const string MainType = "BossPool.Code.BossPoolMain";
    private const string StoreType = "BossPool.Code.BossPoolStore";

    private static bool _probed;
    private static bool _installed;
    private static bool _logged;

    /// <summary>BossPool 装了没有（懒探测，只做一次；任何时候调用都安全）。</summary>
    internal static bool Installed
    {
        get
        {
            if (_probed) return _installed;
            _probed = true;
            try
            {
                // ① 先看已加载的程序集名
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string name;
                    try { name = asm.GetName().Name ?? ""; } catch { continue; }
                    if (string.Equals(name, "BossPool", StringComparison.OrdinalIgnoreCase))
                    {
                        _installed = true;
                        break;
                    }
                }

                // ② 再看类型（有时候程序集名被宿主改过）
                if (!_installed)
                {
                    _installed = AccessTools.TypeByName(MainType) != null
                                 || AccessTools.TypeByName(StoreType) != null;
                }
            }
            catch { _installed = false; }
            return _installed;
        }
    }

    /// <summary>
    /// 这一幕的 Boss 要不要**让给 BossPool** 决定（true = 我们不再替换，保持它的池子结论）。
    /// 只在前 3 幕生效的判定仍然由调用方管，这里不做幕数判断。
    /// </summary>
    internal static bool ShouldYieldToBossPool(int actIndex, bool secondBoss)
    {
        try
        {
            if (!Installed) return false;
            if (!_logged)
            {
                _logged = true;
                Logger.Log("[CharBoss] 检测到「自定义 Boss 池 (BossPool)」⇒ 每一幕的 Boss 交给它的池子决定" +
                           "（我们不再强制替换；我们的遭遇仍在它的 Boss 列表里，勾上就会抽到）");
            }
            return true;
        }
        catch { return false; }
    }
}
