using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 第一幕亡灵契约师第二套设计「**血肉骨**」（Key <c>NECROBINDER_FLESH</c>，用户 2026-11-10）的
/// 数值预测：**血肉戏法**的 9 点、**招架盾**的 6 点、以及多人「苦难」传给别人的那几刀。
///
/// 为什么集中在这里：这三笔都**不是牌面变量**，而是「她身上某层能力 / 遗物 + 那份 plan」推导出来的，
/// 而且意图有**三条重算路径**（规划期 / `BladesGrowth.RecomputeAll` / `RefreshPlannedIntents`），
/// 各写一遍必然漏一条（本项目踩过好几次）。所以统一在这里按 `boss.Plan` 现算。
///
/// 反编译依据（`sts2_111.dll`）：
/// <code>
/// // ParryingShield（招架盾）—— 遗物，AfterSideTurnEnd
/// new BlockVar(10m, ValueProp.Unpowered), new DamageVar(6m, ValueProp.Unpowered)
/// if (participants.Contains(Owner.Creature) &amp;&amp; Owner.Creature.Block >= DynamicVars.Block.BaseValue)
///     CreatureCmd.Damage(ctx, HittableEnemies 里随机一个, DynamicVars.Damage, Owner.Creature)
///
/// // IntimidatingHelmet（骇人头盔）—— 遗物，AfterCardPlayed
/// new BlockVar(4m, ValueProp.Unpowered), new EnergyVar(2)
/// if (cardPlay.Card.Owner == Owner &amp;&amp; cardPlay.Resources.EnergyValue >= DynamicVars.Energy.IntValue)
///     CreatureCmd.GainBlock(Owner.Creature, DynamicVars.Block, null)
///
/// // SleightOfFleshPower（血肉戏法）—— 她身上那层能力，AfterPowerAmountChanged
/// if (amount != 0 &amp;&amp; power.GetTypeForAmount(amount) == PowerType.Debuff
///     &amp;&amp; power.Owner.IsEnemy &amp;&amp; applier == Owner &amp;&amp; !(power is ITemporaryPower))
///     CreatureCmd.Damage(ctx, power.Owner, Amount, ValueProp.Unpowered, Owner)   // ← 无来源伤害
/// </code>
/// ⚠ `power.Owner.IsEnemy` 是**绝对阵营**判断（`Side == CombatSide.Enemy`），而我们这只 boss 给的负面
///   落在**玩家**身上（Side == Player）⇒ 原版那层能力对她是**不会触发**的，见
///   <c>Patches.SleightOfFleshBossPatch</c>（先压掉原版、再照原样替她补一次）。
/// </summary>
public static class FleshBone
{
    public const string Key = "NECROBINDER_FLESH";

    /// <summary>招架盾的格挡门槛与伤害（反编译 `ParryingShield` 的 `BlockVar` / `DamageVar`）。</summary>
    public const int ParryBlockThreshold = 10;
    public const int ParryDamageAmount = 6;

    /// <summary>骇人头盔：耗能 ≥ 这个数的牌打出去给 4 点格挡。</summary>
    public const int HelmetEnergyThreshold = 2;
    public const int HelmetBlock = 4;

    /// <summary>「吞噬生命」每次给她多少格挡（用户设计）。</summary>
    public const int DevourBlock = 4;

    /// <summary>
    /// ★ 2026-11-13（恐惧模式「吞噬生命」）：正常 4 点、**恐惧模式 6 点**。
    /// （用户设计表原文：「血肉戏法升级；她给负面 ⇒ **6** 格挡」。）
    /// </summary>
    public const int DevourBlockDread = 6;

    /// <summary>「吞噬生命」这一次实际给多少格挡（按当前模式取）。</summary>
    public static int DevourBlockNow => Core.DreadMode.IsActive ? DevourBlockDread : DevourBlock;

    /// <summary>
    /// 恐惧模式下「血肉戏法」的升级加成（9 → 13，`SleightOfFlesh.OnUpgrade` +4）。
    ///
    /// ⚠ v0.2.798（用户 2026-11-19「恐惧模式下血肉骨的血肉戏法没有升级」）：
    ///   以前是靠 <see cref="SleightNow"/> 在**伤害计算**里手动 +4 来"模拟"升级，而牌本身没升级
    ///   ⇒ 卡面还是未升级、能力层数也还是 9。现在改成真正升级那张牌
    ///   （`BossDefs` 的 `BossVariant.DreadUpgrades = { SleightOfFlesh }`）⇒ 这里**不再参与结算**
    ///   （否则会变成 17，双算），仅留作记录。
    /// </summary>
    public const int SleightUpgradeBonus = 4;

    /// <summary>
    /// 她这层血肉戏法在这一模式下实际的「每次伤害」。
    /// ⚠ v0.2.798 起**没有调用方**（改为真正升级牌面后不再需要手动补差），保留以免别处引用。
    /// </summary>
    public static int SleightNow(int baseAmount)
    {
        try
        {
            if (!Core.DreadMode.IsActive) return baseAmount;
            return baseAmount + SleightUpgradeBonus;
        }
        catch { return baseAmount; }
    }

    /// <summary>这一只 Boss 是不是「血肉骨」。</summary>
    public static bool IsFlesh(CharBossMonster? boss)
    {
        try { return boss != null && string.Equals(boss.SpawnVariantKey, Key, StringComparison.Ordinal); }
        catch { return false; }
    }

    /// <summary>
    /// 这张牌会给**敌人**上几种负面（按种类数，不按层数）。
    ///
    /// 多人「苦难」把被锁定玩家身上的负面**逐种复制**给其他玩家，而每复制一种就触发一次血肉戏法
    /// ⇒ 其他玩家会各自挨 `9 × 种类数`。所以这里按种类数算。
    /// </summary>
    public static int DebuffKinds(CardModel? card)
    {
        if (card == null) return 0;
        int kinds = 0;
        bool selfTargeted = false;
        try
        {
            selfTargeted = card.TargetType == TargetType.Self;
        }
        catch { /* 读不到就当不是 */ }

        try
        {
            foreach (var v in card.DynamicVars.Values)
            {
                var type = v.GetType();
                if (!type.IsGenericType) continue;
                if (type.GetGenericTypeDefinition() != typeof(MegaCrit.Sts2.Core.Localization.DynamicVars.PowerVar<>)) continue;

                var powerType = type.GetGenericArguments()[0];
                var power = ModelDb.GetById<PowerModel>(ModelDb.GetId(powerType));
                if (power == null) continue;

                var amount = v.BaseValue;
                var kind = power.GetTypeForAmount(amount);
                bool harmful = kind == PowerType.Debuff || amount < 0m;
                if (harmful && !selfTargeted) kinds++;
            }
        }
        catch { /* 读不到就当 0 */ }
        return kinds;
    }

    /// <summary>
    /// 她每给一个负面效果，血肉戏法对那个目标造成几点（0 = 她身上没有这层能力）。
    ///
    /// 规划期（她还没打出「血肉戏法」那张牌）也要能算：去 `Plan` 里找排在**这张牌之前**的
    /// 「血肉戏法」，读它的卡面数值（升级版自动算）。与她层数优先，没有再退回计划。
    /// </summary>
    public static int SleightPerHit(CharBossMonster? boss, CardModel? card = null)
    {
        try
        {
            int onHer = boss?.Creature?.GetPowerAmount<SleightOfFleshPower>() ?? 0;
            if (onHer > 0) return onHer;
        }
        catch { /* 继续看计划 */ }

        try
        {
            var plan = boss?.Plan;
            if (plan == null) return 0;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (card != null && ReferenceEquals(planned, card)) break;     // 只算排在前面的
                string entry = string.Empty;
                try { entry = planned.Id.Entry; } catch { continue; }
                if (!string.Equals(entry, "SLEIGHT_OF_FLESH", StringComparison.Ordinal)) continue;

                int value = 0;
                try { value = (int)Math.Round((double)planned.DynamicVars["SleightOfFleshPower"].BaseValue); }
                catch
                {
                    try { value = (int)Math.Round((double)planned.DynamicVars["SleightOfFleshPower"].BaseValue); }
                    catch { value = 0; }
                }
                value = ApplyDreadUpgradeIfPending(boss, planned, value);
                if (value > 0) return value;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// ★★ v0.2.952（用户 2026-11-25：「恐惧模式下血肉戏法会被升级，不能只按 9」）：
    /// 规划期那一手读的是**还没升级**的那张卡（恐惧模式的升级走 `DreadUpgrades` 运行期通道，
    /// 真到打出时才生效）⇒ 预览会一直按 9 算。这里按「这一档在恐惧模式下会不会把这张牌升级」补上差值。
    ///
    /// 血肉戏法：`CanonicalVars = PowerVar&lt;SleightOfFleshPower&gt;(9)`、`OnUpgrade()` 里 **+4**
    /// （反编译核对）⇒ 恐惧版是 **13**。
    /// </summary>
    private static int ApplyDreadUpgradeIfPending(CharBossMonster? boss, CardModel planned, int value)
    {
        try
        {
            if (value <= 0 || boss == null || planned == null) return value;
            if (planned.IsUpgraded) return value;                       // 已经是升级版：读到的就是升级值
            if (!DreadMode.IsActive) return value;                      // 非恐惧模式：原样

            var def = boss.Def;
            if (def == null) return value;
            var list = def.DreadUpgradeTypesFor(boss.ActIndex);
            if (list == null) return value;
            if (!list.Contains(typeof(MegaCrit.Sts2.Core.Models.Cards.SleightOfFlesh))) return value;

            return value + 4;                                           // 血肉戏法升级 = +4（9 → 13）
        }
        catch { return value; }
    }

    /// <summary>
    /// **回合结束时她会有多少格挡**（招架盾的门槛用它）。
    ///
    /// 组成（用户口径：「记得考虑她特殊效果和骇人头盔为她带来的格挡」）：
    ///   · 她**现在**的格挡（她自己回合开始会清零，所以这份只在她的回合里、以及玩家回合的
    ///     "上回合留下的" 情况下有意义 —— 为了保守，只算 0 起算的计划部分 + 当前格挡里未被清掉的部分）；
    ///   · plan 里剩下的牌各自的 `Block` 变量（防御 5 / 违逆 6 / 吸引仇恨 7 …）；
    ///   · 骇人头盔：plan 里耗能 ≥2 的牌，每张 +4；
    ///   · 吞噬生命：plan 里会施加负面的**种类数** ×4。
    /// </summary>
    public static int EndOfTurnBlock(CharBossMonster? boss)
    {
        if (boss == null) return 0;
        int block = 0;

        // ★ 2026-11-10（用户实测：「招架盾预测有误，即使她会获得的格挡不足也会显示要造成伤害」）：
        //   以前无条件把她**当前**格挡也算进去 —— 但格挡是在**她自己回合开始时清空**的，
        //   所以在玩家回合（= 意图显示的时刻）她身上那份是**上回合剩下的、下一回合开始就没了**，
        //   算进去就会虚高。只有「现在正轮到她出手（她自己回合内、每帧重算）」时，当前格挡才是真账。
        bool herTurn = false;
        try
        {
            herTurn = boss.CombatState?.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Enemy;
        }
        catch { herTurn = false; }

        if (herTurn)
        {
            try { block += Math.Max(0, boss.Creature?.Block ?? 0); } catch { /* 忽略 */ }
        }

        bool helmet = HasRelic(boss, "INTIMIDATING_HELMET");
        int fromCards = 0, fromHelmet = 0, fromDevour = 0;
        try
        {
            foreach (var play in boss.Plan)
            {
                var card = play?.Card;
                if (card == null) continue;
                int cardBlock = BossScriptPlanner.BlockGainOf(card);
                fromCards += cardBlock;
                block += cardBlock;

                if (helmet && play.Cost >= HelmetEnergyThreshold)
                {
                    fromHelmet += HelmetBlock;
                    block += HelmetBlock;
                }

                // 吞噬生命：每施加一种负面 = 4 点格挡
                int kinds = DebuffKinds(card);
                if (kinds > 0)
                {
                    fromDevour += DevourBlockNow * kinds;
                    block += DevourBlockNow * kinds;
                }
            }
        }
        catch { /* 忽略 */ }

        if (_blockLogs++ < 30)
        {
            Logger.Log($"[CharBoss] 招架盾预测：{(herTurn ? "她回合内" : "玩家回合")} 当前格挡{(herTurn ? (boss.Creature?.Block ?? 0).ToString() : "不计")}" +
                       $" + 牌 {fromCards} + 骇人头盔 {fromHelmet} + 吞噬生命 {fromDevour} = {block}（门槛 {ParryBlockThreshold}）");
        }
        return block;
    }

    /// <summary>招架盾预测日志限流。</summary>
    private static int _blockLogs;
    /// <summary>招架盾/吞噬生命相关日志的限流计数器（多个类共用一个，别各自刷屏）。</summary>
    internal static int FleshLogs;

    /// <summary>
    /// 招架盾这一手会造成几点伤害（0 = 不显示）。**无来源伤害**（`ValueProp.Unpowered`），
    /// 所以意图用 Raw（不吃力量/易伤，也不是「攻击牌」）。
    /// </summary>
    public static int ParryDamage(CharBossMonster? boss)
    {
        try
        {
            if (!HasRelic(boss, "PARRYING_SHIELD")) return 0;
            // ★ 2026-12-11（用户订正）：判定用的是**她回合开始那一刻的格挡**，
            //   玩家这一回合的攻击会把它削掉 ⇒ 这里读**她此刻的真实格挡**，
            //   玩家打她的时候预览会跟着降，打到 10 以下就不显示这 6 点了。
            int block = 0;
            try { block = (int)(boss!.Creature?.Block ?? 0); } catch { block = 0; }
            return block >= ParryBlockThreshold ? ParryDamageAmount : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 多人：**被这只 Boss 锁定的那位玩家**身上有几种负面（苦难会把它逐种传给其他玩家 ⇒
    /// 每个其他玩家会挨 `血肉戏法 × 种类数`）。
    /// </summary>
    public static int LockedPlayerDebuffKinds(CharBossMonster? boss) => LockedPlayerDebuffKinds(boss, null);

    /// <summary>
    /// 同上，但把「她**本回合还没打出、且排在 <paramref name="upToCard"/> 之前**的牌会给被锁玩家上的负面」
    /// 也算进去（用户 2026-11-12：「记得考虑在本回合刚施加的负面效果」）。
    ///
    /// 为什么要它：意图是在**玩家回合**里画的，那时她这一回合的牌一张都还没打，
    /// `creature.Powers` 里当然只有上回合残留的负面。而苦难真正结算时，
    /// 排在它前面的那几张（摧残 / 违逆 / 恐惧 …）上的负面**已经在她锁定的玩家身上了**，
    /// 苦难会把它们逐种复制给别人 ⇒ 预览必须把它们算进「种类数」。
    ///
    /// 按**类型**去重（同一类型上多少层都只触发一次血肉戏法：原版触发点是
    /// `AfterPowerAmountChanged`，一次施加 = 一次）。
    /// </summary>
    public static int LockedPlayerDebuffKinds(CharBossMonster? boss, CardModel? upToCard)
    {
        try
        {
            var kinds = new HashSet<Type>();

            var locked = BossLockOn.TargetFor(boss!);
            var creature = locked?.Creature;
            if (creature != null)
            {
                foreach (var power in creature.Powers)
                {
                    if (power == null) continue;
                    try
                    {
                        if (power.TypeForCurrentAmount == PowerType.Debuff) kinds.Add(power.GetType());
                    }
                    catch { /* 忽略这一层 */ }
                }
            }

            // 本回合还没打出来、但排在它前面的那些牌会给玩家上的负面（按类型去重）
            if (upToCard != null && boss?.Plan != null)
            {
                try
                {
                    foreach (var play in boss.Plan)
                    {
                        var planned = play?.Card;
                        if (planned == null) continue;
                        if (ReferenceEquals(planned, upToCard)) break;      // 只算排在它前面的
                        foreach (var t in DebuffPowerTypes(planned)) kinds.Add(t);
                    }
                }
                catch { /* 忽略 */ }
            }

            return kinds.Count;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张牌会给**敌人**上哪几种负面（返回 Power 的**类型**，按类型去重）。
    /// 与 <see cref="DebuffKinds"/> 同一套判据（`PowerVar&lt;T&gt;` + 有害），只是要类型而不是个数。
    /// </summary>
    internal static List<Type> DebuffPowerTypes(CardModel? card)
    {
        var types = new List<Type>();
        if (card == null) return types;

        bool selfTargeted = false;
        try { selfTargeted = card.TargetType == TargetType.Self; }
        catch { /* 读不到就当不是 */ }
        if (selfTargeted) return types;

        try
        {
            foreach (var v in card.DynamicVars.Values)
            {
                var type = v.GetType();
                if (!type.IsGenericType) continue;
                if (type.GetGenericTypeDefinition() != typeof(MegaCrit.Sts2.Core.Localization.DynamicVars.PowerVar<>)) continue;

                var powerType = type.GetGenericArguments()[0];
                try
                {
                    var power = ModelDb.GetById<PowerModel>(ModelDb.GetId(powerType));
                    if (power == null) continue;
                    var amount = v.BaseValue;
                    var kind = power.GetTypeForAmount(amount);
                    bool harmful = kind == PowerType.Debuff || amount < 0m;
                    if (harmful && !types.Contains(powerType)) types.Add(powerType);
                }
                catch { /* 忽略这一项 */ }
            }
        }
        catch { /* 读不到就当没有 */ }
        return types;
    }

    /// <summary>她身上有没有某件遗物（按 entry 判）。</summary>
    public static bool HasRelic(CharBossMonster? boss, string entry)
    {
        try
        {
            var relics = boss?.Shadow?.Relics;
            if (relics == null) return false;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic == null) continue;
                try { if (string.Equals(relic.Id.Entry, entry, StringComparison.Ordinal)) return true; }
                catch { /* 忽略这一件 */ }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
}
