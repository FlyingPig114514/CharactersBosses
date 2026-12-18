using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **蕾忍 Boss 的伤害预览补正**（用户 2026-12-17 第二轮订正）。
///
/// 上一版把这两条塞在 `BossIntentBuilder.ViewDamage` 里，**但单段攻击意图不走那条路** ——
/// 它走 `LiveSingleAttackIntent` → `BossDamagePredictor.FinalDamage` ⇒ 岚刀（4 点）与磨刀我杀他去（9 点）
/// 的预览一个都没变（用户实测「并没有修好」）。现在统一挂到 **`FinalDamageFor` 这个共同漏斗**上，
/// 单段 / 多段 / 群攻三条路都会经过它。
///
/// 两条补正：
/// <list type="number">
///   <item><b>磨刀我杀他去**（`LEX_NINJA2_CARD_SHARPEN_TO_KILL`）→ 刀系忍术加成**：它给自己上
///         `BladePowerUp`（2 点，升级 3）。意图是玩家回合算的，那时它还没打出去 ⇒ 按她 `Plan` 里
///         排在这张牌前面的那一张补上（她已经真的有那层 power 时不补，避免双份）。</item>
///   <item><b>一字切 → 岚刀的[易伤]**：岚刀是在一字切之后才生成并打出的。目标**现在**没有易伤、
///         而计划里前面有一张会施加易伤的牌 ⇒ ×1.5（目标原本就有易伤 ⇒ 不乘，管道已经算过）。</item>
/// </list>
/// 纯数值预览，判据都是同步状态（她自己的 `Plan` 与敌人身上的 power）。
/// </summary>
internal static class NinjaPreviewBonus
{
    private const string EntryLanBlade = "LEX_NINJA2_CARD_LAN_BLADE";
    private const string EntrySharp = "LEX_NINJA2_CARD_SHARPEN_TO_KILL";
    /// <summary>神力大耶稣（`PowerJesus`）：把她的**所有正面效果与蕾克拉翻倍**（力量、敏捷…都 ×2）。</summary>
    private const string EntryPowerJesus = "LEX_NINJA2_CARD_POWER_JESUS";

    /// <summary>刀系忍术（吃 `BladePowerUp` 的那些牌）。</summary>
    private static bool IsBladeCard(string entry)
        => entry == EntryLanBlade
           || entry == "LEX_NINJA2_CARD_LAN_BLADE_CUTTING"
           || entry == "LEX_NINJA2_CARD_SHARPEN_TO_KILL"
           || entry == "LEX_NINJA2_CARD_BLADE_DEFENCE";

    /// <summary>会施加[易伤]的牌（蕾忍的 + 她牌库里那几张原版牌）。</summary>
    private static bool AppliesVulnerable(string entry)
        => entry == "LEX_NINJA2_CARD_YI_CUT"
           || entry == "LEX_NINJA2_CARD_SHADE_CROSS_SLASH"
           || entry == "LEX_NINJA2_CARD_GAMMA_BLADE"
           || entry == "LEX_NINJA2_CARD_GAMMA_BLAST"
           || entry == "SHOCKWAVE" || entry == "BREAK" || entry == "SQUASH" || entry == "METEOR_SHOWER";

    internal static decimal Apply(Creature? dealer, CardModel? cardSource, decimal value, Creature? victim)
    {
        try
        {
            if (value <= 0m || cardSource == null) return value;
            var boss = dealer?.Monster as CharBossMonster;
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return value;

            string entry = string.Empty;
            try { entry = cardSource.Id.Entry; } catch { entry = string.Empty; }
            if (string.IsNullOrEmpty(entry)) return value;

            // ① 磨刀我杀他去 → 刀系忍术加成
            if (IsBladeCard(entry) && entry != EntrySharp)
            {
                int add = PendingBladeUp(boss, cardSource);
                if (add > 0) value += add;
            }

            // ② 前面那张牌的[易伤]（目标身上原本没有才乘）
            if (victim != null && PendingVulnerable(boss, cardSource))
            {
                bool has = false;
                try { has = BossDamagePredictor.HasVulnerable(victim); } catch { has = false; }
                if (!has) value *= 1.5m;
            }

            // ③ ★ v0.2.1398（用户 2026-12-18）：「这里伽马伽马刀的伤害预览要考虑神力大耶稣增加的力量」
            //   神力大耶稣（`POWER_JESUS`）把「你的每种正面效果」翻倍 ⇒ 她当前的力量 S 会变 2S，
            //   排在它后面的攻击牌因此**多打 S 那一下**。意图是玩家回合算的（那时它还没打出去），
            //   所以按她 `Plan` 里排在前面那张神力大耶稣补上（她已经带着那份力量时管道自己会算，这里不补）。
            if (entry != EntryPowerJesus)
            {
                int addStr = PendingStrengthDoubling(boss, cardSource);
                if (addStr > 0) value += addStr;
            }
        }
        catch { /* 纯预览 */ }
        return value;
    }

    private static int PendingBladeUp(CharBossMonster boss, CardModel card)
    {
        try
        {
            var creature = boss.Creature;
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == "BladePowerUp") return 0;   // 已上身：管道会算
            }
            var plan = boss.Plan;
            if (plan == null) return 0;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) return 0;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (e != EntrySharp) continue;
                int amt = 0;
                try
                {
                    var v = planned.DynamicVars;
                    if (v != null)
                    {
                        foreach (var kv in v)
                        {
                            if (kv.Key == null || kv.Key.IndexOf("BladePowerUp", StringComparison.Ordinal) < 0) continue;
                            amt = (int)kv.Value.BaseValue;
                            break;
                        }
                    }
                }
                catch { amt = 0; }
                return amt > 0 ? amt : 2;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 计划里排在这张牌**前面**的「神力大耶稣」会把她的力量翻倍 ⇒ 这张牌多打「她当前力量」那一下。
    ///
    /// 判据都是同步状态：`boss.Plan`（本回合的出牌计划）+ 她身上此刻的 `StrengthPower`。
    /// 注意：**已经打出去之后**（力量真的翻倍了）就不再补 —— 那时 `Plan` 里不再有它，管道自己会算。
    /// </summary>
    private static int PendingStrengthDoubling(CharBossMonster boss, CardModel card)
    {
        try
        {
            var plan = boss.Plan;
            if (plan == null) return 0;
            bool pending = false;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) break;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (e == EntryPowerJesus) { pending = true; break; }
            }
            if (!pending) return 0;

            decimal strength = 0m;
            var creature = boss.Creature;
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "StrengthPower") continue;
                try { strength = p.Amount; } catch { strength = 0m; }
                break;
            }
            return strength > 0m ? (int)strength : 0;
        }
        catch { return 0; }
    }

    private static bool PendingVulnerable(CharBossMonster boss, CardModel card)
    {
        try
        {
            var plan = boss.Plan;
            if (plan == null) return false;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) return false;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (AppliesVulnerable(e)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
}
