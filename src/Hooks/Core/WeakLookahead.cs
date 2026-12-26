#if STS2_111
using System;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **「她下一回合会自己带着虚弱」的前瞻**（用户 2026-12-26）。
///
/// ## 用户口径（原话）
/// > 状态机里的第四回合和它实际的第四回合不一样（散射炮的伤害）
/// > 散射炮前一回合固定疑虑，把这个虚弱算上
///
/// ## 为什么需要它
/// 状态机（意图状态机图）把**后面几个回合**一次性算出来，读的是**此刻**她身上的能力状态 ⇒
/// 它不知道「上一回合结束时还躺在手里的『疑虑』会先给她自己挂 1 层虚弱」。
/// 反编译（0.115）：`Doubt` = `Unplayable` 诅咒、`HasTurnEndInHandEffect = true`，
/// `OnTurnEndInHand` → `PowerCmd.Apply&lt;WeakPower&gt;(Owner, 1)` 且首次施加时
/// `SkipNextDurationTick = true`（所以那一层撑过本次回合末结算，正好盖住**下一回合**）。
/// `WeakPower.ModifyDamageMultiplicative` 只在 `props.IsPoweredAttack()` 时生效 ⇒
/// 她的攻击牌每段 ×0.75（有「摧残」翻倍成 ×0.5；玩家带「纸鹤」再多减 0.15）。
/// 实测（状态机 T4 散射炮）：牌面 8 → **6**（`她虚弱=1`），而图里当时显示 8（还把全息影像的
/// 「一心化万」返手力量错算进来 ⇒ 9）。
///
/// ## 算法
/// ```
/// 剧本里第 i 回合结束时，手牌里还有「回合末给自己上虚弱」的牌（打不出去 ⇒ 必然还在）
///   ⇒ 第 i+1 回合她带 1 层虚弱 ⇒ 那一回合她的攻击牌伤害 ×0.75
/// ```
/// 值由 `IntentGraphCompat.ComputeTurnBuffs` 按剧本推、`Aggregate` 每一格设进
/// <see cref="BossDamagePredictor.SimulatedSelfWeak"/>。
///
/// ## 刻意不处理的几种（保持原样，绝不乱加）
/// · **她此刻就带着虚弱**（`WEAK_POWER` 层数 > 0）：原版管道已经乘过了 ⇒ 这里一律 1.0；
/// · dealer 不是我们的角色 Boss（原版怪物 / 别的 mod）⇒ 1.0，一个字节都不动；
/// · 无来源伤害 / 充能球 / 奥斯提这些不吃虚弱的，本来就不走这条倍率分支（牌面 props 不是 PoweredAttack）。
/// </summary>
internal static class WeakLookahead
{
    private const string WeakEntry = "WEAK_POWER";
    private const string DebilitateEntry = "DEBILITATE_POWER";   // 摧残：虚弱/易伤的效果翻倍
    private const string PaperKraneEntry = "PAPER_KRANE";        // 纸鹤：玩家侧虚弱少减 0.15

    /// <summary>`WeakPower.DamageDecrease` 的卡面值（反编译 `CanonicalVars`）。</summary>
    private const decimal BaseDecrease = 0.75m;

    private static int _logs;

    /// <summary>
    /// 预览倍率：`1.0`（不调整）/ `0.75`（会先吃到 1 层虚弱）/ `0.5`（虚弱 + 摧残）。
    /// 直接乘在**取整之前**的伤害上（调用方拿到的 decimal 还没 floor）⇒ 不会因为取整少 1 点。
    /// </summary>
    internal static decimal MultiplierFor(Creature? dealer, Creature? victim, CardModel? card)
    {
        try
        {
            if (BossDamagePredictor.SimulatedSelfWeak <= 0) return 1m;
            if (dealer == null) return 1m;
            if (dealer.Monster is not CharBossMonster) return 1m;      // 原版怪物 / 别的 mod：不动
            if (PowerOf(dealer, WeakEntry) > 0) return 1m;             // 此刻就有 ⇒ 管道已算，别双算

            decimal num = BaseDecrease;
            if (HasRelic(victim, PaperKraneEntry)) num -= 0.15m;
            // 摧残（`DebilitatePower.ModifyWeakMultiplier`）：`amount - (1 - amount)` ⇒ 0.75 → 0.5
            if (PowerOf(dealer, DebilitateEntry) > 0) num -= (1m - num);

            if (_logs++ < 24)
                Logger.Log($"[CharBoss] 虚弱前瞻：{(card != null ? EntryName(card) : "(无卡源)")} 的伤害预览 ×{num}" +
                           $"（她此刻没有虚弱，但上一回合结束时还留在手里的牌会给她挂 {BossDamagePredictor.SimulatedSelfWeak} 层）");
            return num;
        }
        catch { return 1m; }
    }

    /// <summary>这张牌**回合结束时还在手里**会给她自己上几层虚弱（疑虑 `Doubt` = 1）。</summary>
    internal static int SelfWeakStacksOf(CardModel? card)
    {
        try
        {
            if (card == null) return 0;
            bool has = false;
            try { has = card.HasTurnEndInHandEffect; } catch { has = false; }
            if (!has) return 0;
            // 卡面 `PowerVar<WeakPower>`（`Doubt` 就是 `new PowerVar<WeakPower>(1m)`）
            foreach (var v in card.DynamicVars.Values)
            {
                if (v == null) continue;
                var vt = v.GetType();
                if (!vt.IsGenericType) continue;
                if (vt.GetGenericTypeDefinition()
                    != typeof(MegaCrit.Sts2.Core.Localization.DynamicVars.PowerVar<>)) continue;
                if (vt.GetGenericArguments()[0] != typeof(MegaCrit.Sts2.Core.Models.Powers.WeakPower)) continue;
                return Math.Max(0, (int)Math.Round((double)v.BaseValue));
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static int PowerOf(Creature? creature, string entry)
    {
        try
        {
            if (creature?.Powers == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                string e;
                try { e = p.Id?.Entry ?? string.Empty; } catch { continue; }
                if (string.Equals(e, entry, StringComparison.Ordinal)) return (int)p.Amount;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static bool HasRelic(Creature? creature, string entry)
    {
        try
        {
            var relics = creature?.Player?.Relics;
            if (relics == null) return false;
            foreach (var r in relics)
            {
                if (r == null) continue;
                string e;
                try { e = r.Id?.Entry ?? string.Empty; } catch { continue; }
                if (string.Equals(e, entry, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static string EntryName(CardModel? card)
    {
        try { return card?.Id?.Entry ?? "?"; } catch { return "?"; }
    }
}
#endif
