using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Patches;

/// <summary>
/// **我们 Boss 手牌的「卡面伤害数字」自己算**（用户 2026-12-16 截图：
/// 「戳击的伤害预览会错误的因为亡灵契约师失去力量而降低（并且牌面上这个 11 的数值显然也不对）」）。
///
/// 截图里的两个错数字是两条不同的路：
///   · 卡面（`NCard` 用原版 `DynamicVar.UpdateCardPreview`）显示 **11**；
///   · 卡下面的意图（我们自己的 <c>BossIntentBuilder</c> → <c>BossDamagePredictor.OstyFinalDamage</c>）显示 **0**。
///
/// ① **11 是怎么来的**（原版 `OstyDamageVar.UpdateCardPreview`，反编译 115 第 426–450 行）：
/// <code>
///   num = Hook.ModifyDamage(run, combat, target, card.Owner.Osty /* 没有奥斯提 ⇒ null */, 6, …);
///   var results = CreatureCmd.GetDamageResultsPreview(run, combat, target, num, props,
///                                                     card.Owner.Creature, card, Immediate);
///   PreviewValue = results.Sum(d =&gt; d.TotalDamage + d.OverkillDamage);
/// </code>
///   玩家那侧有带「为你而死」的随从（这一局是玩亡灵契约师的真人玩家自己的奥斯提，**1 血**）时，
///   `GetDamageResultsPreview` 会先把它算成一条「承伤重定向」记录：奥斯提吃 6 点 ⇒
///   `UnblockedDamage = 1`、`OverkillDamage = 5`（1 + 5 = 6）；然后把「溢出的 5 点」接着走玩家那一侧
///   （玩家当时 10 格挡 ⇒ `BlockedDamage = 5`）⇒ 又一条 5。
///   两条相加 = **11** —— 同一笔 6 点伤害被数了两遍。
///   只有「重定向目标被打穿 + 溢出的那部分落在格挡/血量上」时才会翻倍，所以这个坑平时看不见。
///
/// ② **0 是怎么来的**：见 `BossDamagePredictor.OstyFinalDamage`（那里已改成「没有奥斯提就传 null 出手者」）。
///
/// 本文件只做一件事：**我们 Boss 的牌**在跑卡面预览时，只跑 `Hook.ModifyDamage`
/// （`ModifyDamageHookType.All` = Additive + Multiplicative + **Cap**（无实体那类上限就在这里）），
/// **不跑**上面那一步 `GetDamageResultsPreview` 的求和 ⇒
///   · 数字不再被「为你而死」重定向重复计数；
///   · 和卡下面那条意图用的是**同一套算法**（`ViewDamage` → `FinalDamage`），两者不会再互相打脸；
///   · 顺带少跑一次原版命令（v0.2.1049 记过：`GetDamageResults` 会滚随机数，是联机不同步的嫌疑源）。
///
/// 玩家自己的牌（真人玩家的手牌）**一个字节都不碰** —— 判据是 `Owner.Creature.Monster is CharBossMonster`，
/// 不成立就 `return true` 交还原版（原版那套照旧，包括它自己的求和）。
/// </summary>
internal static class BossCardFaceDamagePatch
{
    private static int _logs;

    /// <summary>这张牌是不是「我们 Boss 的影子玩家」手里的牌。</summary>
    private static bool IsOurBossCard(CardModel? card)
    {
        try { return card?.Owner?.Creature?.Monster is Monsters.CharBossMonster; }
        catch { return false; }
    }

    /// <summary>
    /// 算卡面上的数字并写进 <c>PreviewValue</c>。
    /// </summary>
    /// <returns><c>true</c> = 我们接管了（前缀返回 false 跳过原版）；<c>false</c> = 交还原版。</returns>
    /// <param name="var">哪个变量（`OstyDamage` / `Damage` / `CalculatedDamage`）。</param>
    /// <param name="baseValueOverride">`CalculatedDamageVar` 要先 `Calculate(target)`；其余传 null = 用 `BaseValue`。</param>
    /// <param name="fromOsty">出手者是不是**奥斯提本人**（⇒ 她自己的力量/虚弱一个都不能进来）。</param>
    private static bool Apply(DynamicVar var, CardModel? card, CardPreviewMode previewMode, Creature? target,
                              bool runGlobalHooks, ValueProp props, bool fromOsty, decimal? baseValueOverride)
    {
        if (!IsOurBossCard(card)) return false;
        try
        {
            var c = card!;
            decimal num = baseValueOverride ?? var.BaseValue;

            // 附魔：照抄原版那一段（我们的 Boss 牌目前没有附魔，写法和它保持一致，免得将来漏）
            try
            {
                var enchantment = c.Enchantment;
                if (enchantment != null)
                {
                    num += enchantment.EnchantDamageAdditive(num, props);
                    num *= enchantment.EnchantDamageMultiplicative(num, props);
                    if (!c.IsEnchantmentPreview) var.EnchantedValue = num;
                }
            }
            catch { /* 附魔算不出来就按白板 */ }

            if (runGlobalHooks)
            {
                var owner = c.Owner;
                var combat = c.CombatState ?? owner?.Creature?.CombatState;
                var run = owner?.RunState;
                if (combat != null && run != null)
                {
                    // ★ 出手者：奥斯提的牌 = 奥斯提本人（没有奥斯提就是 **null** —— 绝不退回她，
                    //   否则她的负力量会算进奥斯提的攻击，正是截图里那个 0 的成因）。
                    Creature? dealer = fromOsty ? owner?.Osty : owner?.Creature;
                    // 钙化（CalcifyPower）只在「dealer 是奥斯提」时由管道加；奥斯提还没上场（她第 1 回合
                    // 开始才召唤第一只）时管道加不到 —— 真出手时它是加上的，所以这里补一次
                    // （和意图那条 `BossDamagePredictor.OstyFinalDamage` 完全同一个口径）。
                    decimal baseForPipeline = var.BaseValue;
                    if (fromOsty && dealer == null) baseForPipeline += Core.BossDamagePredictor.OstyCalcifyBonus(c);
                    num = Core.GameCompat.ModifyDamage(run, combat, target, dealer!, baseForPipeline, props, c,
                        ModifyDamageHookType.All, previewMode, out _);
                    if (_logs++ < 24)
                    {
                        Logger.Log($"[CharBoss] 卡面伤害预览（我们自己算）{SafeEntry(c)}: 牌面 {var.BaseValue}" +
                                   $" → {Math.Max(0m, Math.Floor(num))}（出手者=" +
                                   $"{(dealer == null ? "无（奥斯提不在场）" : SafeName(dealer))}" +
                                   $"，{props}，目标={SafeName(target)}）");
                    }
                }
            }

            var.PreviewValue = Math.Max(0m, Math.Floor(num));
            return true;
        }
        catch (Exception e)
        {
            if (_logs++ < 24) Logger.Log($"[CharBoss] 卡面伤害预览接管失败（交还原版）: {e.Message}");
            return false;
        }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id?.Entry ?? "?"; } catch { return "?"; }
    }

    private static string SafeName(Creature? creature)
    {
        try { return creature?.Name ?? "(无名)"; } catch { return "(无名)"; }
    }

    // ── 奥斯提的牌（戳击 / 重压 / 击掌 / 响指 …）────────────────────────────
    [HarmonyPatch(typeof(OstyDamageVar), nameof(OstyDamageVar.UpdateCardPreview),
        new[] { typeof(CardModel), typeof(CardPreviewMode), typeof(Creature), typeof(bool) })]
    internal static class OstyDamageVarPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(OstyDamageVar __instance, CardModel card, CardPreviewMode previewMode,
                                  Creature? target, bool runGlobalHooks)
            => !Apply(__instance, card, previewMode, target, runGlobalHooks, __instance.Props,
                      fromOsty: true, baseValueOverride: null);
    }

    // ── 普通伤害牌（打击 / 死亡使者 / 华丽收场 …）────────────────────────────
    [HarmonyPatch(typeof(DamageVar), nameof(DamageVar.UpdateCardPreview),
        new[] { typeof(CardModel), typeof(CardPreviewMode), typeof(Creature), typeof(bool) })]
    internal static class DamageVarPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(DamageVar __instance, CardModel card, CardPreviewMode previewMode,
                                  Creature? target, bool runGlobalHooks)
        {
            // 群攻牌（`ValueProp.IsAoe`）原版传的是 null 目标（不吃单体易伤那类）—— 照抄。
            // ⚠ `ValueProp.IsAoe` 是 0.115 才有的（113/111 的 `DamageVar` 也没这一段，直接把 target 传下去）。
            Creature? victim = target;
#if STS2_115
            if (__instance.Props.HasFlag(ValueProp.IsAoe)) victim = null;
#endif
            return !Apply(__instance, card, previewMode, victim, runGlobalHooks, __instance.Props,
                          fromOsty: false, baseValueOverride: null);
        }
    }

    // ── 计算型伤害牌（出击 / 守护者 / 榨取 …）────────────────────────────────
    [HarmonyPatch(typeof(CalculatedDamageVar), nameof(CalculatedDamageVar.UpdateCardPreview),
        new[] { typeof(CardModel), typeof(CardPreviewMode), typeof(Creature), typeof(bool) })]
    internal static class CalculatedDamageVarPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(CalculatedDamageVar __instance, CardModel card, CardPreviewMode previewMode,
                                  Creature? target, bool runGlobalHooks)
        {
            decimal baseValue;
            try { baseValue = __instance.Calculate(target); }
            catch { return true; }        // 算不出来就交还原版
            return !Apply(__instance, card, previewMode, target, runGlobalHooks, __instance.Props,
                          fromOsty: __instance.IsFromOsty, baseValueOverride: baseValue);
        }
    }
}
