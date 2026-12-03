using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using CharacterBosses.Relics;

namespace CharacterBosses.Core;

/// <summary>
/// 三层静默猎手**第三套设计「华丽猎」**（Key `SILENT_GRAND_FINALE`）。
///
/// ★ 2026-12-03 **重做**（用户口径，逐字见 `docs/plans/silent-grand-finale-rework.md`）：
///   从「剧本 Boss」改成**真牌堆 Boss** —— 她有真的抽牌堆 / 手牌 / 弃牌堆（玩家可以点开看），
///   每回合真抽、真丢、真打；特殊效果换成「本能反应」，出牌 AI 见 <see cref="GrandFinaleSilentBrain"/>。
///
///   所以这个文件现在**只负责数据**：
///     · <see cref="Deck"/>：卡组（顺序 = 每次洗牌后洗进抽牌堆的顺序）；
///     · <see cref="DrawOrder"/>：上面那份顺序的 entry 表（给 `BossPiles.OrderDrawPile` 用）；
///     · <see cref="DiscardPriority"/>：被「本能反应」丢弃的优先级（0 = 一定不丢，100 = 最先丢）；
///     · <see cref="Relics"/>：7 件遗物（水银沙漏已换成**锚**）。
///   旧的 10 回合剧本（`Build()`）已整段删除 —— 她现在不用剧本。
/// </summary>
public static class GrandFinaleSilentScript
{
    /// <summary>
    /// 卡组（用户 2026-12-03 给的 24 张，顺序照抄）。
    ///
    /// ⚠ 数进来的只有「第一回合之后还在牌库里的」那些：速行者是能力牌（打完就离场）、
    ///   背刺是消耗牌 —— 它们第一回合打完就不在了，之后洗牌不会再有它们（用户明确说过）。
    ///   `Deck` 里当然还要有它们，否则第一回合根本抽不到。
    /// </summary>
    public static List<Type> Deck() => new()
    {
        typeof(Speedster),        // 1  速行者+（升级版，见 AscensionUpgrades/UpgradedEntries）
        typeof(Backstab),         // 2  背刺（消耗）
        typeof(GrandFinale),      // 3  华丽收场（附魔王室认证）
        typeof(StrikeSilent),     // 4  打击
        typeof(DefendSilent),     // 5  防御
        typeof(FlickFlack),       // 6  翻越撑击
        typeof(EscapePlan),       // 7  逃脱计划
        typeof(Deflect),          // 8  偏折
        typeof(Untouchable),      // 9  触不可及
        typeof(LegSweep),         // 10 扫腿
        typeof(DaggerThrow),      // 11 投掷匕首
        typeof(Murder),           // 12 谋杀
        typeof(Blur),             // 14 残影
        typeof(Survivor),         // 15 生存者
        typeof(MementoMori),      // 16 铭记死亡
        typeof(Neutralize),       // 17 中和
        typeof(Acrobatics),       // 18 杂技
        typeof(Prepared),         // 19 早有准备
        typeof(Backflip),         // 20 后空翻
        typeof(Ricochet),         // 21 连续反弹
        typeof(StrikeSilent),     // 22 打击
        typeof(SuckerPunch),      // 23 突然一拳
        typeof(DefendSilent),     // 24 防御
    };

    /// <summary>天生就是**升级版**的牌（速行者+）。</summary>
    public static List<Type> UpgradedEntries() => new() { typeof(Speedster) };

    /// <summary>
    /// 洗牌后洗进抽牌堆的顺序（= <see cref="Deck"/> 的 entry 表）。
    /// `BossPiles.OrderDrawPile` 只按**这张表的下标**排序，所以重复的牌（打击×2、防御×2）
    /// 会稳定地排在各自第一处的位置上。
    /// </summary>
    public static List<string> DrawOrder() => new()
    {
        "SPEEDSTER", "BACKSTAB", "GRAND_FINALE",
        "STRIKE_SILENT", "DEFEND_SILENT", "FLICK_FLACK", "ESCAPE_PLAN", "DEFLECT", "UNTOUCHABLE",
        "LEG_SWEEP", "DAGGER_THROW", "MURDER", "BLUR", "SURVIVOR",
        "MEMENTO_MORI", "NEUTRALIZE", "ACROBATICS", "PREPARED", "BACKFLIP", "RICOCHET",
        "STRIKE_SILENT", "SUCKER_PUNCH", "DEFEND_SILENT",
    };

    /// <summary>
    /// 「本能反应」丢弃时的**优先级**（用户 2026-12-03；0 = 一定不会被丢弃，100 = 最先丢。隐秘匕首已按用户第 2 轮口径**从卡组删除**）。
    /// 同一张牌出现两次（打击 / 防御）只能有一个数 —— 数值一样，无所谓。
    /// </summary>
    public static int DiscardPriority(string entry)
    {
        switch (entry)
        {
            case "SPEEDSTER": return 0;
            case "BACKSTAB": return 0;
            case "GRAND_FINALE": return 0;
            case "ACROBATICS": return 1;
            case "PREPARED": return 1;
            case "BACKFLIP": return 1;
            case "NEUTRALIZE": return 2;
            case "SUCKER_PUNCH": return 3;
            case "SURVIVOR": return 4;
            case "DEFLECT": return 5;
            case "ESCAPE_PLAN": return 6;
            case "DAGGER_THROW": return 7;
            // ★ v0.2.1066（用户：「降低它被丢弃的优先级（降到 0）」）：谋杀现在**永不**被本能反应丢掉。
            case "MURDER": return 0;
            case "DEFEND_SILENT": return 9;
            case "STRIKE_SILENT": return 10;
            case "BLUR": return 11;
            case "LEG_SWEEP": return 12;
            case "UNTOUCHABLE": return 97;
            case "FLICK_FLACK": return 98;
            case "RICOCHET": return 99;
            case "MEMENTO_MORI": return 100;
            default: return 50;                   // 小刀等 token：中间档
        }
    }

    /// <summary>这张牌是不是「一定不会被丢弃」（优先级 0）。</summary>
    public static bool NeverDiscard(string entry) => DiscardPriority(entry) == 0;

    /// <summary>遗物（7 件）。用户 2026-12-03：水银沙漏 → **锚**（`Anchor`，战斗开始获得格挡）。</summary>
    public static List<Type> Relics() => new()
    {
        typeof(RingOfTheSnake),        // 蛇之戒指
        typeof(NeowBlessing),          // 涅奥的祝福（所有 Boss 都是第 2 件）
        typeof(BagOfMarbles),          // 弹珠袋：战斗开始给所有敌人易伤
        typeof(PaelsFlesh),            // 佩尔之肉
        typeof(ToughBandages),         // 绷带：每次弃牌获得格挡
        typeof(LoomingFruit),          // 布质果实：最大生命 +
        typeof(Anchor),                // 锚：战斗开始获得格挡（换掉水银沙漏）
    };

    /// <summary>现在这一场是不是「华丽猎」（按 Boss 身上钉住的变体 Key 判，最稳）。</summary>
    public static bool IsGrandFinale(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            // ① 造怪时钉下的变体身份（最权威）
            if (string.Equals(boss.SpawnVariantKey, "SILENT_GRAND_FINALE", StringComparison.Ordinal)) return true;
            // ② 兜底：这一幕的特殊效果就是「本能反应」⇒ 一定是华丽猎
            //    （`SpawnVariantKey` 在某些时序里还没钉上，v0.2.1064 实测踩过）
            return boss.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(Powers.InstinctReactionPower);
        }
        catch { return false; }
    }

    /// <summary>
    /// 建卡组那一刻对**单张牌**做的处理（由 `ShadowPlayerFactory.Attach` 调；不是华丽猎就什么都不做）：
    ///   · 「速行者」天生成升级版（速行者+）；
    ///   · 「华丽收场」附魔**王室认证**（`ROYALLY_APPROVED`）。
    /// </summary>
    public static void PrepareCard(MegaCrit.Sts2.Core.Models.CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null || !IsGrandFinale(boss)) return;

        string entry;
        try { entry = card.Id.Entry; } catch { return; }

        if (entry == "SPEEDSTER")
        {
            try
            {
                if (!card.IsUpgraded) card.UpgradeInternal();
                Logger.Log("[CharBoss] 华丽猎：卡组里的「速行者」是升级版（速行者+）");
            }
            catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：升级速行者失败: " + e.Message); }
            return;
        }

        if (entry == "GRAND_FINALE")
        {
            try
            {
                var enchType = ModelLookup.EnchantmentTypeByEntry("ROYALLY_APPROVED");
                var enchId = enchType == null ? null : ModelDb.GetId(enchType);
                var ench = enchId == null ? null : ModelDb.GetById<EnchantmentModel>(enchId);
                if (ench != null)
                {
                    card.EnchantInternal(ench.ToMutable(), 1m);
                    Logger.Log("[CharBoss] 华丽猎：卡组里的「华丽收场」附魔「王室认证」（ROYALLY_APPROVED）");
                }
                else
                {
                    Logger.Log("[CharBoss] 华丽猎：附魔 ROYALLY_APPROVED 找不到 ⇒ 华丽收场按原始版本");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：附魔华丽收场失败: " + e.Message); }
            return;
        }

        // ★ v0.2.1066（用户：「全难度升级谋杀」）：谋杀**所有难度都是升级版**。
        //   走路子和「速行者」一样（建卡组那一刻直接升级），不进 `BossDefs` 的进阶升级表
        //   —— 那张表只管「进阶 8 / 9 才升级的牌」。
        if (entry == "MURDER")
        {
            try
            {
                if (!card.IsUpgraded)
                {
                    card.UpgradeInternal();
                    Logger.Log("[CharBoss] 华丽猎：卡组里的「谋杀」已升级（所有难度都升级）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 华丽猎：升级谋杀失败: " + e.Message); }
        }
    }
}
