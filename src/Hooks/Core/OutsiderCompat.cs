using System;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Core;

/// <summary>
/// 与另一个模组「**方外人**」（The Outsider，源码在 <c>D:\Sts2ModProject\The Outsider</c>）的兼容。
///
/// ## 对方的规则（读它的源码）
/// `TheOutsider.OutsiderBystanderPower`（姿态「**旁观**」）：
///   · <c>ModifyDamageMultiplicative</c>：`target == Owner &amp;&amp; dealer != null &amp;&amp; dealer != Owner`
///     ⇒ **外部伤害一律归零**（所以攻击意图落在本地时本来就显示 0）；
///   · <c>TryModifyPowerAmountReceived</c>：别人给他挂 buff/减益 ⇒ 层数归零；
///   · <c>OutsiderCardShovePatch</c>：别人往他牌堆**塞牌** ⇒ 挡下（但它只挂了
///     `AddGeneratedCardToCombat` 的**单张**重载 ⇒ 我们走列表重载的地方会漏过去）；
///   · 他自己一旦干涉别人（造成伤害 / 挂 power / 塞牌）就退出姿态。
///
/// ## 我们为什么要自己兼容
/// 我们的**伤害预览**是自己算的（`BossIntentBuilder` 的群攻/无来源行、`BossHandPanel` 的独立意图、
/// 薄荷尖塔那笔「←N」），不经过 `ModifyDamageMultiplicative` ⇒ 真实伤害虽然被旁观挡成 0，
/// 预览里还写着原数字（用户 2026-11-30：「boss 的攻击伤害预览确实会显示为 0，
/// 但无来源伤害（比如群蛇形态、充能球等）仍然会显示原数值」）。
///
/// 所以我们只做「**读**」：反射认出 `OutsiderBystanderPower` 在谁身上，然后把预览按 0 显示 /
/// 把准备塞给他的牌丢掉。一个字节都不改对方的实现，也没装方外人时全部静默跳过。
/// </summary>
internal static class OutsiderCompat
{
    private const string BystanderTypeName = "TheOutsider.OutsiderBystanderPower";

    private static Type? _bystanderType;
    private static int _lastAsmCount = -1;
    private static bool _loggedFound;

    /// <summary>方外人这个模组在不在（找到那个 power 类型就算在）。</summary>
    internal static bool Installed => BystanderType != null;

    private static Type? BystanderType
    {
        get
        {
            if (_bystanderType != null) return _bystanderType;
            try
            {
                int asmCount = AppDomain.CurrentDomain.GetAssemblies().Length;
                if (asmCount == _lastAsmCount) return null;   // 没有新程序集 ⇒ 不可能冒出新类型
                _lastAsmCount = asmCount;

                var direct = Type.GetType(BystanderTypeName + ", TheOutsider", false);
                if (direct != null) { Found(direct); return direct; }

                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try { types = asm.GetTypes(); } catch { continue; }
                    foreach (var t in types)
                    {
                        if (t != null && string.Equals(t.Name, "OutsiderBystanderPower", StringComparison.Ordinal))
                        {
                            Found(t);
                            return t;
                        }
                    }
                }
            }
            catch { /* 忽略：拿不到就当没装 */ }
            return null;
        }
    }

    private static void Found(Type t)
    {
        _bystanderType = t;
        if (_loggedFound) return;
        _loggedFound = true;
        Logger.Log("[CharBoss] 方外人（The Outsider）兼容：已认出「旁观」= " + t.FullName +
                   " ⇒ 本地玩家旁观时，无来源伤害预览按 0 显示、准备塞给他的牌不再塞");
    }

    /// <summary>这只生物现在是不是处于「旁观」。</summary>
    internal static bool IsBystander(Creature? creature)
    {
        var type = BystanderType;
        if (type == null || creature == null) return false;
        try
        {
            foreach (var power in creature.Powers)
            {
                if (power == null) continue;
                if (power.GetType() == type) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>本地视角那位玩家现在是不是处于「旁观」（伤害预览要对他显示 0）。</summary>
    internal static bool LocalPlayerIsBystander()
    {
        if (BystanderType == null) return false;
        try
        {
            var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (state == null) return false;
            var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(state);
            return IsBystander(me?.Creature);
        }
        catch { return false; }
    }

    /// <summary>这位玩家现在是不是处于「旁观」（塞牌 / 预览要用）。</summary>
    internal static bool PlayerIsBystander(MegaCrit.Sts2.Core.Entities.Players.Player? player)
    {
        try { return IsBystander(player?.Creature); } catch { return false; }
    }

    /// <summary>场上有没有任何一位真人在旁观（塞牌补丁的快速短路用）。</summary>
    internal static bool AnyBystanderInCombat(MegaCrit.Sts2.Core.Combat.ICombatState? state)
    {
        if (BystanderType == null || state == null) return false;
        try
        {
            foreach (var player in state.Players)
            {
                if (IsBystander(player?.Creature)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    // ── 「这次移动是**谁**造成的」：来源标记 ─────────────────────────────────
    //
    // 用户 2026-11-30：「只要处于旁观，任何干涉都要被拦掉。如果玩家处于旁观，
    // boss 对玩家卡牌位置的移动也要被拦掉，而玩家自己用牌、能力、遗物等造成的卡牌移动不要拦。
    // **不能直接用敌方回合，可能得看来源**」。
    //
    // ⇒ 判据不能是「当前是不是敌方回合」（玩家自己的遗物/能力也会在敌方回合动牌），
    //   而要「这次动牌是不是**我们的 Boss 干的**」。做法：
    //   · `CharBossMonster.PlayOne`（她打出的每一张牌，含它 OnPlay 里那些原版行为）
    //     和少数几个「不在出牌链里」的 Boss 能力（疾风连击捞牌 / 通晓万物弃牌）用
    //     `using (OutsiderCompat.BossActing()) { … }` 圈出来；
    //   · `Patches/OutsiderBystanderNoMovePatch` 只在 `BossIsActing` 为真时动手，
    //     所以玩家自己出牌 / 遗物 / 能力造成的移动**一个字节都不受影响**。
    private static int _bossActingDepth;

    /// <summary>现在是不是「我们的 Boss 正在动东西」（只由本模组自己的代码圈出来）。</summary>
    internal static bool BossIsActing => _bossActingDepth > 0;

    /// <summary>标记「接下来这段代码是 Boss 造成的」；离开 using 作用域自动撤销。</summary>
    internal static IDisposable BossActing()
    {
        System.Threading.Interlocked.Increment(ref _bossActingDepth);
        return new BossActingScope();
    }

    private sealed class BossActingScope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            System.Threading.Interlocked.Decrement(ref _bossActingDepth);
        }
    }
}
