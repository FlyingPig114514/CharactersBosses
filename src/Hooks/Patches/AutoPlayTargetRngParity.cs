using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// **把「我们替原版挑目标」偷掉的那一次 <c>Rng.CombatTargets</c> 消耗补回去**（v0.2.1192）。
///
/// ── 事实（全部来自反编译，不靠猜）──────────────────────────────────────────
/// `MegaCrit.Sts2.Core.Random.Rng`：
/// <code>
/// public T? NextItem&lt;T&gt;(IEnumerable&lt;T&gt; items) {
///     int num = Enumerable.Count(items);
///     if (num == 0) return default(T);        // ← 空表：**提前返回**，不碰 _counter
///     int num2 = NextInt(0, num);             // ← 非空：**必定** ++_counter（num==1 也照滚）
///     return ElementAt(items, num2);
/// }
/// public int NextInt(int minInclusive, int maxExclusive) {
///     if (minInclusive &gt;= maxExclusive) throw ...;
///     _counter++;                             // ← 这就是 dump 里的「RNG counter CombatTargets」
///     return _random.Next(minInclusive, maxExclusive);
/// }
/// </code>
/// ⇒ **消耗次数只由两件事决定**：①这一次 `NextItem` 有没有被调用；②传进去的列表**空不空**。
///   列表长度 2 → 1、3 → 1 …**一次都不会少滚**（1 个元素照样 `NextInt(0,1)` 并 ++）。
///   所以「把 <c>HittableEnemies</c> 收窄成 1 个」不会改次数（只改挑到谁），
///   真正会改次数的是「空 ↔ 不空」和「这次调用有没有发生」。
///
/// `MegaCrit.Sts2.Core.Commands.CardCmd.AutoPlay`（`&lt;AutoPlay&gt;d__0.MoveNext`）：
/// <code>
/// if (card.TargetType == TargetType.AnyEnemy) {
///     if (target == null)
///         target = card.Owner.RunState.Rng.CombatTargets.NextItem(combatState.HittableEnemies); // ← 唯一点
///     if (target == null) { MoveToResultPileWithoutPlaying(...); ... }                            //   空表 ⇒ 这张牌干脆不打
/// }
/// </code>
/// ⇒ **只要我们替它把 target 填上，这一次消耗就没了**（0 次而不是 1 次）。
///
/// ── 危险在哪 ─────────────────────────────────────────────────────────────
/// 本模组有好几处「我们自己决定要不要填 target」：
///   · `Patches/AutoPlayTargetForRealPlayerPatch`：轰击 / 倾泻（摸牌堆自动打出）这类
///     `CardCmd.AutoPlay(..., target: null)` —— 填得上就填（跳过原版的滚），填不上就交还原版（滚 1 次）；
///   · `Core/StampedePlays`：`aoe ? null : locked` —— 锁定目标解析得到就填，解析不到就传 null；
///   · `Core/RainbowMimic`：`BossPlanner.ChooseTarget(...)` 可能返回 null。
/// 「填不填得上」取决于**本机**记账（锁定表、`BossOrbitalBombardPower.Awake`、竞技场判定…），
/// 两端只要有一端填得上、另一端填不上，同一张牌的 `CombatTargets` 消耗就是 **1 vs 0**
/// ⇒ 整局随机流错位 ⇒ 血量/格挡分叉（玩家反馈里 `RNG counter CombatTargets` 差 2 的那一局）。
///
/// ── 修法 ────────────────────────────────────────────────────────────────
/// **填 target 的时候，自己先把原版会滚的那一次滚掉**（值丢掉，我们反正要覆盖它）：
///   · 两端都填得上 ⇒ 各滚 1 次 ⇒ 一致（而且和「不填、让原版自己挑」的次数一模一样）；
///   · 一端填得上、一端填不上 ⇒ 都是 1 次 ⇒ 一致。
/// 这样「同一张牌对 `CombatTargets` 的消耗次数」就**不再取决于我们填不填 target**，恒等于原版。
///
/// ⚠ 只在多人局（≥2 名真人玩家）里补：单人/非联机局一个字节都不动（连随机流都不动）。
/// ⚠ 用的是**与 `CardCmd.AutoPlay` 逐字相同的表达式**（`card.CombatState ?? card.Owner.Creature.CombatState`
///   的 `HittableEnemies`）—— 这样「列表空不空」也必然与那一端原版看到的一致，
///   再叠上 `HittableEnemiesSidePatch` 的「空/非空与版本一致」铁律，两端的 ++ 次数就恒等。
/// </summary>
internal static class AutoPlayTargetRngParity
{
    private static int _burns;

    /// <summary>
    /// 我们**即将**把 <paramref name="card"/> 的目标从「没有」改成「有」时调用一次。
    /// <paramref name="targetBefore"/> 必须是我们动手**之前**的 target：
    /// 只有它原本是 null（原版会去滚随机）时才需要补。
    /// </summary>
    internal static void BurnIfWeSupplied(CardModel? card, Creature? targetBefore, string why)
    {
        try
        {
            if (card == null) return;
            if (targetBefore != null) return;                 // 原版本来就不滚（target 已给定）
            if (card.TargetType != TargetType.AnyEnemy) return; // 原版只在 AnyEnemy 这一支滚

            var owner = card.Owner;
            if (owner == null) return;

            ICombatState? combat;
            try { combat = card.CombatState ?? owner.Creature?.CombatState; }
            catch { return; }
            if (combat == null) return;

            // 单人局：不补（连随机流都不动，行为与以前逐字节一致）
            try { if (CharacterBosses.Core.BossLockOn.RealPlayerCount(combat) < 2) return; }
            catch { return; }

            var rng = owner.RunState?.Rng?.CombatTargets;
            if (rng == null)
            {
                if (_burns++ < 8) Logger.Log($"[CharBoss] 自动出牌目标由我们指定（{Entry(card)}）：拿不到 Rng.CombatTargets ⇒ **没有补**（这会让两端次数不同！）");
                return;
            }

            // ★ 2026-12-11：把「补之前/之后」的计数打出来 —— 联机复盘时两端一对就知道
            //   这一笔补偿是否两端都真的发生了（上一份反馈就是卡在「日志说补了、实际行为却不同」）。
            int before = -1, after = -1, cand = -1;
            try { before = CounterOf(rng); } catch { before = -1; }
            try { cand = combat.HittableEnemies?.Count ?? -1; } catch { cand = -1; }

            // ← 与 `CardCmd.AutoPlay` 里那一行逐字等价（空表不滚、非空必滚 1 次）
            rng.NextItem(combat.HittableEnemies);

            try { after = CounterOf(rng); } catch { after = -1; }
            if (_burns++ < 40)
            {
                Logger.Log($"[CharBoss] 随机数指纹：补 CombatTargets {before}→{after}（候选 {cand} 个）← {Entry(card)}｜{why}");
            }

            if (_burns++ < 8)
            {
                Logger.Log($"[CharBoss] 自动出牌目标由我们指定（{Entry(card)}，{why}）⇒ 已补掉原版那一次 " +
                           "「Rng.CombatTargets 随机选目标」的消耗（否则一端替它挑、另一端让它自己挑，" +
                           "两端随机数次数不同 ⇒ 联机不同步）");
            }
        }
        catch { /* 纯兜底：出错就不补，绝不打断出牌 */ }
    }

    /// <summary>读 <c>Rng</c> 的计数器（给别的诊断补丁用，v0.2.1630）。</summary>
    internal static int Counter(object rng) => CounterOf(rng);

    /// <summary>读 <c>Rng</c> 的计数器（反射，跨版本稳；读不到返回 -1）。</summary>
    private static int CounterOf(object rng)
    {
        try
        {
            var t = rng.GetType();
            for (var cur = t; cur != null; cur = cur.BaseType)
            {
                var f = cur.GetField("_counter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (f != null) return Convert.ToInt32(f.GetValue(rng));
                var p = cur.GetProperty("Counter", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (p != null) return Convert.ToInt32(p.GetValue(rng));
            }
        }
        catch { /* 读不到就算 -1 */ }
        return -1;
    }

    private static string Entry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}
