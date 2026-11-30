using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Powers;

/// <summary>
/// 三层 3 号「**添柴战**」（铁甲战士，设计 Key <c>IRONCLAD_EMBER</c>）的特殊效果「**灰烬之灵**」。
/// 用户原话（2026-11-29 转述的粉丝投稿，见 <c>docs/plans/boss-ironclad-ember.md</c> §1）：
///
/// > 灰烬之灵：**你**消耗堆中的牌也会增加铁甲战士的灰烬打击的伤害，但每一张只会增加 **1** 点。
/// > 恐惧提升：更改特殊效果 → 你消耗堆中的牌也会增加铁甲战士的灰烬打击的伤害。
/// > PS：即与灰烬打击原本相同，每张 **+3**。
///
/// 也就是说「灰烬打击」原本就有的那一份（**她自己的**消耗堆，每张 +3）**不变**，
/// 我们另外把**每位真人玩家**的消耗堆也折算进去。
///
/// ## ★ v0.2.1017（用户 2026-11-30）：「削弱添柴战」
/// > 特殊效果：灰烬之灵：你消耗堆中的**非衍生牌**也会增加铁甲战士的灰烬打击的伤害，但每一张只会增加 1 点伤害。
/// > 恐惧增强：修改特殊效果：你消耗堆中的牌也会增加铁甲战士的灰烬打击的伤害，
/// > 但其中的**衍生牌**每一张只会增加 1 点伤害。
///
/// ⇒
///   · **普通模式**：只有**非衍生牌**（`CardRarity.Token` 之外）计入，每张 **+1**；衍生牌（小刀/灰烬/奇迹…）**一张都不算**；
///   · **恐惧模式**：所有牌都计入，但**非衍生**每张 **+3**、**衍生**每张 **+1**。
///
/// ## 怎么落地的（为什么这个 Power 里没有 `AfterCardPlayed`）
/// 反编译 `AshenStrike`（0.111 / 0.113 一致）：
/// <code>
/// CanonicalVars = { CalculationBaseVar(6), ExtraDamageVar(3),
///                   CalculatedDamageVar(Move).WithMultiplier((card, _) =&gt; PileType.Exhaust.GetPile(card.Owner).Cards.Count) }
/// 伤害 = CalculationBase + ExtraDamage × 她消耗堆张数
/// </code>
/// 她的牌每回合都是 `BossScriptRunner.BuildHand` **新建实例**的 ⇒ 造牌那一刻把
/// `<c>CalculationBase += 各真人玩家消耗堆张数 × PerCard</c>` 写进**这一张实例**
/// （见 <see cref="ApplyToAshenStrike"/>，调用点在 `BossScriptRunner.BuildHand` 里，
/// 与「痛击改完美打击的 CalculationBase」同一套写法）。这样做的好处：
///   · **实伤**：她打出去时 `CalculatedDamage` 读的就是这个 CalculationBase ⇒ 真的多那么多；
///   · **意图预览**：`BossDamagePredictor` 走 `UpdateDynamicVarPreview` 读的也是同一个变量
///     ⇒ 卡面下方的攻击意图自动同步，不需要在 `BossIntentBuilder` 里再补一条（补了就是双算）。
/// 玩家侧的消耗堆在她回合里不会变（这期间只有她在出牌）⇒ 造牌时算一次就够。
///
/// ⚠ 本 Power 自己**没有任何钩子**：它只负责「图标 / 层数 / 描述文案」+ 提供静态的数值与折算。
///   这是有意的 —— 伤害走的是卡实例上的变量，而不是 `ModifyDamage` 钩子
///   （钩子那条路只能改实伤，意图那边要么双算、要么另开一条预览分支，两边很容易对不上）。
/// </summary>
public sealed class EmberSpiritPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>
    /// 图标上显示数字（`NPower.RefreshAmount` 只在 `StackType == Counter` 时画数字）。
    /// 数字 = 「**你**每有一张消耗掉牌，她的灰烬打击 +几点」⇒ 普通 1 / 恐惧 3。
    ///
    /// ⚠ 不要把人数换算值塞进 `Amount`（用户 2026-10-29 在「群情激奋」上踩过）：
    ///   描述里的 `{Amount}` 会跟着变成层数，而不是每张的加成。
    /// </summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>层数不随人数放大：它自己按人数/消耗堆算。</summary>
    public override bool ShouldScaleInMultiplayer => false;

    public override bool ShouldPlayVfx => false;

    /// <summary>图标数字 = 每张消耗牌给她灰烬打击的加成（普通 1 / 恐惧 3）。</summary>
    public override int DisplayAmount => PerCard;

    /// <summary>
    /// 描述里的 `{Per}`：本地化文案用 `{Per}` 而不是 `{Amount}`
    /// （`{Amount}` 是原版层数，改它会被别处（层数结算）跟着变）。
    /// </summary>
    public override LocString Description
    {
        get
        {
            var description = base.Description;
            try { description.Add("Per", PerCard.ToString()); }
            catch { /* 忽略：取不到就显示文案里的占位符 */ }
            return description;
        }
    }

    /// <summary>
    /// 每张「你消耗掉的牌」给她灰烬打击加多少伤害：**非衍生牌** 普通 **1** / 恐惧 **3**。
    /// （★ v0.2.1017：普通模式只算非衍生牌；恐惧模式非衍生 3、衍生 1，见 <see cref="PerTokenCard"/>。）
    /// </summary>
    internal static int PerCard => Core.DreadMode.IsActive ? 3 : 1;

    /// <summary>
    /// 每张「**衍生牌**」（`CardRarity.Token`：小刀 / 灰烬 / 奇迹这类）加多少：
    /// 普通 **0**（根本不计入）/ 恐惧 **1**（用户 2026-11-30：「其中的衍生牌每一张只会增加 1 点伤害」）。
    /// </summary>
    internal static int PerTokenCard => Core.DreadMode.IsActive ? 1 : 0;

    /// <summary>
    /// 这一场是不是「添柴战」的特殊效果（变体经由 `SpecialPowerForAct` 解析，控台点名 / 读档都对）。
    /// </summary>
    internal static bool IsEmberFight(Monsters.CharBossMonster? boss)
    {
        try { return boss?.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(EmberSpiritPower); }
        catch { return false; }
    }

    /// <summary>
    /// **各真人玩家**消耗堆里的牌一共多少张（影子的那位不算：那是她自己的，原版公式已经在算了）。
    /// </summary>
    internal static int RealPlayersExhaustCount(Creature? her)
    {
        var (nonToken, token) = RealPlayersExhaustCounts(her);
        return nonToken + token;
    }

    /// <summary>
    /// **各真人玩家**消耗堆里的牌，按「非衍生 / 衍生」分开数（★ v0.2.1017：
    /// 普通模式只算非衍生牌；恐惧模式非衍生每张 +3、衍生每张 +1）。
    /// </summary>
    internal static (int NonToken, int Token) RealPlayersExhaustCounts(Creature? her)
    {
        try
        {
            var combat = her?.CombatState;
            if (combat == null) return (0, 0);
            int nonToken = 0, token = 0;
            foreach (var creature in combat.PlayerCreatures)
            {
                var player = creature?.Player;
                if (player == null) continue;
                if (creature!.Monster != null) continue;      // 影子 Player（她自己）
                bool pet = false;
                try { pet = creature.IsPet; } catch { /* 读不到就按不是宠物 */ }
                if (pet) continue;
                ExhaustCountsOf(player, out int nt, out int tk);
                nonToken += nt;
                token += tk;
            }
            return (nonToken, token);
        }
        catch { return (0, 0); }
    }

    /// <summary>某个玩家的消耗堆：非衍生张数 / 衍生张数（拿不到就是 0 / 0）。</summary>
    private static void ExhaustCountsOf(Player player, out int nonToken, out int token)
    {
        nonToken = 0;
        token = 0;
        try
        {
            var pile = player.PlayerCombatState?.ExhaustPile?.Cards;
            if (pile == null) return;
            foreach (var card in pile)
            {
                if (card == null) continue;
                bool isToken = false;
                try { isToken = card.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Token; }
                catch { /* 读不到稀有度就按非衍生算 */ }
                if (isToken) token++;
                else nonToken++;
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 这一手她该额外拿到多少伤害：
    /// 普通 = **非衍生牌**张数 × 1（衍生牌一张都不算）；
    /// 恐惧 = 非衍生张数 × 3 + 衍生张数 × 1。
    /// </summary>
    internal static int BonusFor(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (!IsEmberFight(boss)) return 0;
            var (nonToken, token) = RealPlayersExhaustCounts(boss!.Creature);
            return Math.Max(0, nonToken) * Math.Max(0, PerCard)
                 + Math.Max(0, token) * Math.Max(0, PerTokenCard);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 把「灰烬之灵」的那一份加成写进**这一张**「灰烬打击」实例。
    /// 只做两件事：认牌（`ASHEN_STRIKE`）+ 认 Boss（添柴战）⇒ `CalculationBase += bonus`。
    ///
    /// ⚠ 只加在 `CalculationBase` 上：`ExtraDamage`（每张 +3）保持原样，
    ///   卡面文案继续写「你的消耗牌堆中每有一张牌，伤害增加 3」，不会变成「+0」。
    /// </summary>
    internal static void ApplyToAshenStrike(CardModel? card, Monsters.CharBossMonster? boss)
    {
        try
        {
            if (card == null || boss == null) return;
            string entry;
            try { entry = card.Id.Entry ?? string.Empty; } catch { return; }
            if (!string.Equals(entry, "ASHEN_STRIKE", StringComparison.Ordinal)) return;
            if (!IsEmberFight(boss)) return;

            int bonus = BonusFor(boss);
            if (bonus <= 0) return;

            card.DynamicVars["CalculationBase"].BaseValue += bonus;
            var (nonToken, token) = RealPlayersExhaustCounts(boss.Creature);
            int calcNow = (int)Math.Round((double)card.DynamicVars["CalculationBase"].BaseValue);
            Logger.Log($"[CharBoss] 灰烬之灵：各真人玩家消耗堆 非衍生 {nonToken} 张 × {PerCard}" +
                       $" + 衍生 {token} 张 × {PerTokenCard} = +{bonus} 点" +
                       $"⇒ 这张灰烬打击的 CalculationBase 现在是 {calcNow}" +
                       "（她自己消耗堆那部分仍由原版公式按「每张 +3」算）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 灰烬之灵加成失败（按原版算）: " + e.Message);
        }
    }
}
