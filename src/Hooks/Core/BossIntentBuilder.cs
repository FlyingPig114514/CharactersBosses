using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// 把一张牌翻译成「卡牌下方要显示的意图」。一张牌可能有多个效果，所以返回列表。
///
/// 判定顺序：攻势（带真实伤害与命中次数）→ 守势 → 策略（施加负面）→ 强化（自我增益）。
/// 伤害走 <see cref="BossDamagePredictor"/>（预览通道 + Hook.ModifyDamage），
/// 增益/减益靠 <c>PowerVar&lt;T&gt;</c> 的泛型参数查 power 的 <see cref="PowerType"/>（并看数值正负）。
/// </summary>
public static class BossIntentBuilder
{
    private static readonly string[] DrawKeys = { "Cards" };
    private static readonly string[] EnergyKeys = { "Energy" };
    private static readonly string[] StarKeys = { "Stars", "Star" };
    /// <summary>
    /// 「黑洞」（`BlackHolePower`）在这张牌下会打多少：**只对会花/得辉星的牌**给数。
    /// 反编译：`BlackHolePower` 在「花费或获得辉星」时对 `HittableEnemies` 造成 `Amount` 点
    /// `Unpowered` 伤害（不吃力量/虚弱）⇒ 这里返回「层数」，画成 Raw 攻势意图。
    /// 判定「这张牌会碰辉星」= 有星费（`CanonicalStarCost`/`StarCost`）或带 `Stars`/`Star` 变量。
    /// </summary>
    internal static int BlackHoleDamageOf(CardModel card)
    {
        try
        {
            if (card == null) return 0;
            var creature = card.Owner?.Creature;
            if (creature == null) return 0;
            int stacks = creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.BlackHolePower>();
            if (stacks <= 0)
            {
                // 规划期他还没打出黑洞（第 1 回合它是第一张）⇒ 按剧本前瞻：排它后面的牌用它的层数
                try
                {
                    if (creature.Monster is CharacterBosses.Monsters.CharBossMonster bhBoss && bhBoss.Plan != null)
                    {
                        int idx = -1, bhIdx = -1, amt = 0;
                        for (int i = 0; i < bhBoss.Plan.Count; i++)
                        {
                            var pc = bhBoss.Plan[i].Card;
                            if (pc == null) continue;
                            if (BossDamagePredictor.EntryOf(pc) == "BLACK_HOLE")
                            {
                                bhIdx = i;
                                amt = Math.Max(0, (int)Math.Round(Var(pc, "BlackHolePower", 0m)));
                            }


                            if (idx < 0 && ReferenceEquals(pc, card)) idx = i;
                        }
                        if (bhIdx >= 0 && idx > bhIdx) stacks = amt;
                    }
                }
                catch { /* 前瞻失败就算了 */ }
            }
            if (stacks <= 0) return 0;

            // ⚠ 「下回合才获得辉星」的牌（汇流）不该在这张牌下面标黑洞 —— 星是**下回合**到账的，
            //    那一刻的伤害由「回合开始那一条」表示（用户 2026-10-28 口径）。
            if (BossDamagePredictor.EntryOf(card) == "CONVERGENCE") return 0;

            bool touchesStars = false;
            try { if (card.GetStarCostWithModifiers() > 0) touchesStars = true; } catch { /* 忽略 */ }
            if (!touchesStars)
            {
                foreach (var key in StarKeys)
                {
                    if (Var(card, key, 0m) != 0m) { touchesStars = true; break; }
                }
            }
            return touchesStars ? stacks : 0;
        }
        catch { return 0; }
    }

    private static readonly string[] HealKeys = { "Heal", "MaxHp", "HpLoss" };

    /// <summary>
    /// 构造意图期间「这张牌打出时的姿态倍率」（由 <see cref="IntentsFor"/> 在入口设好、退出时还原）。
    /// `LiveSingle/LiveMulti/LiveDelegateSingleAttackIntent` 在构造时把它读走并存在自己身上 ——
    /// 这样渲染那一刻不再需要去猜（重规划会换牌实例、`Plan` 也可能已经清掉）。
    /// 见 <c>BossDamagePredictor.ScaleToPlannedStance</c> 上的说明。
    /// </summary>
    [ThreadStatic] internal static int StanceBake;

    /// <summary>
    /// ★★ v0.2.1446（用户：「**猛晃**的段数应该是 3 吧，怎么多了 1」）：
    ///   意图状态机图是在**规划器已经把 `boss.Plan` 填好之后**才跑的，而下面「猛晃」那段会按
    ///   `boss.Plan` 再数一遍「本回合奥斯提攻击过几次」（`OstyAttacksBefore`）——
    ///   图里自己已经按剧本顺序数过一遍并通过 `extraHits` 传进来了 ⇒ **双算**（3 变 4）。
    ///   这里给图一个开关：图构建期间置 true，`IntentsFor` 就**不再**从 `Plan` 里数那一次。
    /// </summary>
    internal static bool InGraphBuild;

    /// <summary>「造意图时的姿态倍率」日志计数器。</summary>
    private static int StanceBakeLogs;

    /// <summary>★ v0.2.1484：「给牌」意图的诊断行**同一个只打一次**（手牌栏每帧都在问意图）。</summary>
    private static readonly HashSet<string> _giveCardsLogged = new(StringComparer.Ordinal);

    public static List<AbstractIntent> IntentsFor(CardModel card, Creature? target, int pendingDrop = 0,
                                                  int pendingRise = 0, int extraDamage = 0, int extraHits = 0,
                                                  int xHits = 0, int shivBonus = 0, bool shivBonusBakedIn = false,
                                                  int handAtPlay = -1, int serpentDamage = 0, int playCount = 1,
                                                  int discardsThisTurn = -1, int bodySlamBlock = -1,
                                                  int strengthBonus = 0, int playsBeforeThisTurn = 0,
                                                  int smokePerHit = 0, int smokeHits = 0,
                                                  int letterOpenerHit = 0, int pendingStatusCards = 0,
                                                  bool aoeFromCaller = false, bool minionSummon = false,
                                                  int shivOverride = 0, int etherealBefore = 0,
                                                  int starHits = -1,
        int stanceMul = 1, int pendingMarks = 0, int pendingAccuracy = 0)
    {
        int savedBake = StanceBake;
        StanceBake = stanceMul > 1 ? stanceMul : 0;
        // ★ 2026-12-13（用户截图）：**灭除之刃**的伤害是它自己的计算型数值，卡面已经含神格
        //   ×3（卡面 45、我们显示 135 = 45×3）⇒ 不能再按姿态缩放。用 -1 当哨兵告诉
        //   `ScaleToPlannedStance` 原样返回（只影响这一种牌，其它牌仍按 stanceMul 走）。
        try
        {
            if (Monsters.CharBossMonster.WatcherIdIs(card?.Id?.Entry, "EXPUNGER")) StanceBake = -1;
        }
        catch { /* 纯显示 */ }
        if (StanceBake > 1 && StanceBakeLogs++ < 30)
        {
            Logger.Log($"[CharBoss] 剧本姿态：{SafeEntry(card)} 造意图时 ×{StanceBake}" +
                       $"（此刻她 ×{StanceMultiplierOf(card?.Owner?.Creature)}）");
        }
        try
        {
            var built = IntentsForCore(card, target, pendingDrop, pendingRise, extraDamage, extraHits, xHits,
                shivBonus, shivBonusBakedIn, handAtPlay, serpentDamage, playCount, discardsThisTurn,
                bodySlamBlock, strengthBonus, playsBeforeThisTurn, smokePerHit, smokeHits, letterOpenerHit,
                pendingStatusCards, aoeFromCaller, minionSummon, shivOverride, etherealBefore, starHits,
                stanceMul, pendingMarks, pendingAccuracy);
            // ★ 用户 2026-12-13（截图）：光辉是**纯攻击牌**，意图里却多出一个「强化」——
            //   分类器把她那个「本场战斗中获得的真言总层数」动态变量当成了自我增益。
            //   只对 BRILLIANCE 剔除 BuffIntent，通用分类逻辑一个字没动。
            try
            {
                if (Monsters.CharBossMonster.WatcherIdIs(card?.Id?.Entry, "BRILLIANCE"))
                    built.RemoveAll(i => i is MegaCrit.Sts2.Core.MonsterMoves.Intents.BuffIntent);
            }
            catch { /* 纯显示 */ }
            // ★ v0.2.1419（用户 2026-12-18 要求 / 2026-12-19 重做）：「所有人」按**单体 / 群体**显示，
            //   不再按玩家人数。这里是**白名单**：只按牌面 `TargetType` 给 100% 确定的结论，
            //   其余（`Self` / `Ally` / `Osty` / `None`）返回 null ⇒ 完全不接管、交回原版。
            //   已经带标记的（我们自己造的「无来源攻势」，例如挂在「强撑」底下的烟囱 5×2）**不覆盖**。
            try
            {
                var cardTarget = card?.TargetType ?? MegaCrit.Sts2.Core.Entities.Cards.TargetType.None;
                var aoe = Core.BossIntentAoE.FromTargetType(cardTarget);
                if (aoe.HasValue)
                {
                    foreach (var it in built)
                    {
                        if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent)
                            Core.BossIntentAoE.Mark(it, aoe);
                    }
                }
            }
            catch { /* 纯显示 */ }
            return built;
        }
        finally { StanceBake = savedBake; }
    }

    private static List<AbstractIntent> IntentsForCore(CardModel card, Creature? target, int pendingDrop = 0,
                                                  int pendingRise = 0, int extraDamage = 0, int extraHits = 0,
                                                  int xHits = 0, int shivBonus = 0, bool shivBonusBakedIn = false,
                                                  int handAtPlay = -1, int serpentDamage = 0, int playCount = 1,
                                                  int discardsThisTurn = -1, int bodySlamBlock = -1,
                                                  int strengthBonus = 0, int playsBeforeThisTurn = 0,
                                                  int smokePerHit = 0, int smokeHits = 0,
                                                  int letterOpenerHit = 0, int pendingStatusCards = 0,
                                                  bool aoeFromCaller = false, bool minionSummon = false,
                                                  int shivOverride = 0, int etherealBefore = 0,
                                                  int starHits = -1,
        int stanceMul = 1, int pendingMarks = 0, int pendingAccuracy = 0)
    {
        var intents = new List<AbstractIntent>();

        var entry = SafeEntry(card);

        // ★ v0.2.701：某些分支已经自己加过「策略/减益」意图（例如 Ω观点穴），
        //   置这个开关让后面通用的 `ClassifyPowers` 减益那一段不要再补一条（B 版会出两个红箭头）。
        bool suppressGenericDebuff = false;

        // ★ 2026-11-05（用户）：「当储君的仆从牌满足召唤仆从的条件时，其意图应该为**召唤**而非攻势/强化/守势。
        //   这个需要根据场上的仆从数量实时计算。」——仆从只会在**她的回合**里被召唤，玩家的回合里数量不变，
        //   所以按当前仆从数判断就等价于实时。
        try
        {
            if (entry == "MINION_STRIKE" || entry == "MINION_DIVE_BOMB" || entry == "MINION_SACRIFICE")
            {
                // 规划期已经把「本回合前面那几张仆从牌会占掉几个召唤名额」算好了（`minionSummon`）；
                // 只有真的没有规划上下文时（比如每帧重算）才退回「按场上现有仆从数」判断。
                bool summon = minionSummon;
                if (!summon)
                {
                    // ★ 2026-11-05（用户：还是不会实时计算）：每帧重算那条路没有规划上下文，
                    //   以前只看「场上现有仆从数」⇒ 同一回合里的两张仆从牌都显示召唤。
                    //   现在自己把**本回合计划**从头走一遍：起始 = 场上现有仆从数，
                    //   每遇到一张排在它前面、会召唤的仆从牌就 +1，于是第二张就正确显示「攻击」。
                    var minionBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                    if (minionBoss?.Creature?.GetPower<Powers.BossCallToArmsPower>() != null)
                    {
                        int planned = Monsters.BossMinionMonster.CountAlive(minionBoss);
                        try
                        {
                            var plan = minionBoss.Plan;
                            if (plan != null)
                            {
                                foreach (var play in plan)
                                {
                                    var planned2 = play?.Card;
                                    if (planned2 == null) continue;
                                    if (string.Equals(planned2.Id.Entry, entry, StringComparison.Ordinal)
                                        && ReferenceEquals(planned2, card)) break;   // 走到它自己就停
                                    if (planned2.Id.Entry != "MINION_STRIKE"
                                        && planned2.Id.Entry != "MINION_DIVE_BOMB"
                                        && planned2.Id.Entry != "MINION_SACRIFICE") continue;
                                    // ★★ v0.2.931（用户 2026-11-24 截图：「恐惧模式下，由于还有一个仆从存活，
                                    //   这里的两个仆从俯冲都应该显示为攻势」）：这里原来写的是**普通模式的 2**
                                    //   （`MinionCap`），而恐惧模式的阈值是 **1**（`MinionCapNow`）
                                    //   ⇒ 场上 1 只仆从时，明明已经够数、会真的打出伤害，却被算成「还会召唤」
                                    //   ⇒ 意图画成强化（蓝箭头）。改成读同一个 `MinionCapNow`，
                                    //   和「真的召唤/真的打」那条路（`MinionSummonPatch` / 规划器）保持一致。
                                    if (planned >= Powers.BossCallToArmsPower.MinionCapNow) break;
                                    planned++;
                                }
                            }
                        }
                        catch { /* 忽略 */ }
                        summon = planned < Powers.BossCallToArmsPower.MinionCapNow;
                    }
                }
                if (summon) return new List<AbstractIntent> { new SummonIntent() };
            }
        }
        catch { /* 判断失败就按原版分类 */ }

        // ★ v0.2.357（用户 2026-11-04：「疯狂科学错误的显示成了攻击意图，应该是守势加强化」）：
        //   「疯狂科学」（`MadScience`）是一张**三套模板合一**的事件牌：它的卡面文本是
        //   `{CardType:choose(Attack|Skill|Power):造成{Damage}点伤害…|获得{Block}点格挡。|…}`
        //   —— 也就是**不管这一场它变成哪种类型，`Damage` 变量一直都在**。
        //   而 `BossDamagePredictor.HitDamage` 会扫所有名字里带 `Damage` 的变量取最大值
        //   ⇒ 它被算成 12 点伤害、画出一个攻击意图（日志实证：
        //   `意图 MAD_SCIENCE: [LiveSingleAttackIntent+DefendIntent+SacrificeIntent+BuffIntent]`，
        //   而它真正的类型是 `Skill`、打出时只给 8 点格挡）。
        //   她这张牌在我们剧本里的 rider 固定是 Chaos（见 `EventMachineScript`），
        //   用户要求意图就显示「**守势 + 强化**」两条 ⇒ 这里按 entry 特判。
        bool madScience = string.Equals(entry, "MAD_SCIENCE", StringComparison.Ordinal);

        // 奥斯提的攻击**不吃她的力量/虚弱/易伤** —— 用户实测：戳击/重压这类用的是 OstyDamage 变量，
        // 之前只把 UNLEASH/BONE_SHARDS 算成「奥斯提的牌」，于是戳击/重压的预览被她的**负力量**和
        // 虚弱一起压低了。所以这里把「数据上是 OstyDamageVar 的牌」也算进来。
        bool fromOsty = OstyAttackCards.Contains(entry) || BossDamagePredictor.HasVar(card, "OstyDamage");

        int damage;
        if (fromOsty && BossDamagePredictor.HasVar(card, "ExtraDamage"))
        {
            // 「出击」：实际伤害 = CalculationBase + ExtraDamage × 奥斯提当前生命（见 OstyScaledDamage）
            damage = Math.Max(0, BossDamagePredictor.OstyScaledDamage(card));
        }
        else if (fromOsty)
        {
            // 戳击/重压这类 OstyDamageVar 牌：**基础值**（不加她的力量 / 虚弱）。
            // ⚠ v0.2.1303：钙化（CalcifyPower）改由 `BossDamagePredictor.OstyFinalDamage` 统一处理 ——
            //   奥斯提在场时原版管道自己会加，这里以前又加了一遍 ⇒ 她身上有钙化时预览多算一个 +4。
            int baseDamage = Math.Max(0, BossDamagePredictor.HitDamage(card, target) - pendingDrop);
            damage = baseDamage;
        }

        // ★★ v0.2.1582（用户 2026-12-23 截图 2/3）：**没有奥斯提、也没有「每回合复活奥斯提」遗物的 Boss**
        //   打奥斯提牌是**没效果**的（杂耍战复制到玩家手里的奥斯提牌就是这样）⇒ 预览按 0 段/0 伤害，
        //   不要画出那张攻击意图。判据见 `OstyUsableBy`（不能只看「此刻有没有奥斯提」——
        //   亡灵契约师系 Boss 的奥斯提每回合都会复活，那样会误判）。
        if (fromOsty && !OstyUsableBy(card))
        {
            if (SpecialDamageLogged.TryAdd(entry + ":nosty", 0))
            {
                Logger.Log($"[CharBoss] 奥斯提牌预览按下 0 段：{entry}（这只 Boss 现在没有奥斯提，" +
                           "身上也没有「每回合复活奥斯提」的遗物 ⇒ 打出去不会有伤害）");
            }
            damage = 0;
        }
        else
        {
            // ⚠ 先算「这张牌本来就有的伤害」，**只有本来就有伤害**才加 <paramref name="pendingRise"/>。
            // 之前先加再判 >0，导致技能/能力牌也被算出 1 点伤害、多出一个攻击意图
            // （用户实测：涂毒、偏折下面冒出小刀/剑图标）。
            //
            // 「精确切击」例外：它的伤害 = 13 − 2 × 打出那一刻手牌里的**其他**牌数（反编译，见
            // BossDamagePredictor.PreciseCutDamage）。玩家回合里手牌是满的 ⇒ 直接读会算得很低，
            // 所以由调用方（BladesGrowth 按计划顺序走一遍）把「打出时的手牌数」传进来（用户 2026-10-26 要求）。
            int baseDamage = (entry == "PRECISE_CUT" && handAtPlay >= 0)
                ? Math.Max(0, BossDamagePredictor.PreciseCutDamage(card, handAtPlay) - pendingDrop)
                // 「铭记死亡」：伤害 = 9 + 4 × **本回合已丢弃的张数**（反编译见 BossDamagePredictor.
                // MementoMoriDamage）。规划期历史里一张弃牌都还没有 ⇒ 不传就会显示 9（实际 17）。
                : (entry == "MEMENTO_MORI" && discardsThisTurn >= 0)
                    ? Math.Max(0, BossDamagePredictor.MementoMoriDamage(card, discardsThisTurn) - pendingDrop)
                    : Math.Max(0, BossDamagePredictor.HitDamage(card, target) - pendingDrop);
            // ★ v0.2.1510：`pendingRise` 现在也装「意图状态机图」的跨回合力量账，**可能为负**
            //   （「友谊」失去 2 点力量）⇒ 只夹下界。
            damage = baseDamage > 0 ? Math.Max(0, baseDamage + pendingRise) : 0;
        }

        // ── 「全身撞击」：伤害 = **出手那一刻**的格挡 ──
        // 反编译：`BodySlam.CanonicalVars` 里是
        //   `CalculatedDamageVar(...).WithMultiplier((card, _) => card.Owner.Creature.Block)`，
        // 也就是预览直接读「现在身上的格挡」。可意图是**玩家回合里**算的：那时他本回合该清的格挡
        // 还没清、本回合的血墙/坚毅/防御也都还没打 ⇒ 显示的是旧值（用户 2026-10-28 实测：
        // 「全身撞击的伤害没有考虑他在本回合会获得的格挡值」）。
        // 所以由调用方（`BossScriptPlanner.Plan` 按剧本顺序走一遍）把「出手时会有多少格挡」算好传进来，
        // 这里直接用它当牌面伤害，后面照常过力量/虚弱/易伤管道。
        // ★ v0.2.1406：砂忍的「水之砂暴」（`LEX_NINJA2_CARD_WATER_SAND_STORM`）与它们同一条路 ——
        //   伤害 = 打出去那一刻的**沙壁层数**（见 `BossScriptPlanner.SandWallAtHerTurn`）。
        if (bodySlamBlock >= 0 && (entry == "BODY_SLAM" || entry == "LEX_NINJA2_CARD_MONK_HAND"
                                   || entry == "LEX_NINJA2_CARD_WATER_SAND_STORM"))
        {
            damage = Math.Max(0, bodySlamBlock);
            // 覆盖牌面之后**不能丢掉待补的正向加成**（力量/手里剑那套 `pendingRise`，
            // 例如本回合前面那张血墙刚给他 +1 力量）—— 否则格挡对了、力量又少了。
            // ★ v0.2.1510：同上，`pendingRise` 可为负（跨回合力量账）
            if (damage > 0) damage = Math.Max(0, damage + pendingRise);
        }

        int hits = BossDamagePredictor.Hits(card, target);

        // ★ 2026-11-10（用户：「星尘和辐射没有正确显示段数。记得计算他在本回合会获得的辉星」）：
        //   · 星尘 `Stardust`：`WithHitCount(ResolveStarXValue())` —— 把身上**所有辉星花光**，一星一段；
        //   · 辐射 `Radiate`：段数 = **本回合获得过的辉星数**（历史里的正数 `StarsModifiedEntry`）。
        //   这两条在意图里靠战斗历史算，而规划期历史是空的 ⇒ 由调用方（`BossScriptPlanner`）
        //   按剧本顺序把数递进来（`starHits`，-1 = 不覆盖）。
        if (starHits >= 0)
        {
            if (hits != starHits)
            {
                Logger.Log($"[CharBoss] {SafeEntry(card)}：本回合辉星口径 {starHits} 段（牌面/历史算出 {hits}）⇒ 意图段数按 {starHits}");
            }
            hits = starHits;
            // 一段都没有（辐射这回合还没拿到星 / 星尘身上没星）⇒ 这张牌打不出伤害，
            // 别画一条「0 点」攻击意图出来。
            if (starHits <= 0
                && (entry == "RADIATE" || entry == "STARDUST"))
            {
                damage = 0;
            }
        }

        // 「天际钻头」`HeavenlyDrill`：造成 8 点伤害 **X 次**，而 X ≥ 4 时照原版**再翻倍**。
        // 调用方给的 `xHits` 是「X − 1」，这里还原成 X 再套翻倍规则。
        if (entry == "HEAVENLY_DRILL" && xHits >= 0)
        {
            int xValue = Math.Max(0, xHits + 1);
            int realHits = xValue <= 0 ? 0 : (xValue >= 4 ? xValue * 2 : xValue);
            if (realHits != hits)
            {
                Logger.Log($"[CharBoss] 天际钻头：X={xValue}{(xValue >= 4 ? "（X≥4 翻倍）" : string.Empty)}" +
                           $" ⇒ 意图段数 {hits} → {realHits}");
            }
            hits = realHits;
        }

        // ★ 2026-11-05（用户设计：三层「状态机」）：「散射炮」（`FLAK_CANNON`）的段数 =
        //   **她自己**牌堆里「状态牌」的数量（不含消耗牌堆）—— 反编译：
        //   `owner.PlayerCombatState.AllCards.Where(c => c.Type == Status && c.Pile.Type != Exhaust)`。
        //   意图在她出手前算，所以这里现数一遍覆盖掉牌面算出来的段数。
        if (entry == "FLAK_CANNON")
        {
            try
            {
                var cannonBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                // ★★ v0.2.1652：图里推演（`TurnBuffs.StatusCards`）时用推演值当基数
                //   （现场数 + 本回合新生成的 `pendingStatusCards` 只是「此刻」的口径，跨回合会少算）。
                int statuses = (StatusCardsOverride >= 0
                                   ? StatusCardsOverride
                                   : CountOwnStatusCards(cannonBoss))
                               + Math.Max(0, pendingStatusCards);
                if (statuses > 0)
                {
                    if (hits != statuses)
                    {
                        Logger.Log($"[CharBoss] 散射炮：她牌堆里 {statuses} 张状态牌 ⇒ 意图段数 {hits} → {statuses}");
                    }
                    hits = statuses;
                }
            }
            catch { /* 数不出来就按原版 */ }
        }

        // ★ 2026-11-10（用户实测：第五回合亡魂牵引预览 7×**3**、真实 6×**4**）：
        //   「亡魂牵引」（`PULL_FROM_BELOW`）的段数 = 本场战斗里**她打出的虚无牌数**
        //   （反编译 `CalculatedHits`：`e.CardPlay.Player == card.Owner && e.WasEthereal`）——
        //   数的是战斗历史。可这条意图是在**玩家回合**里算的：那时她本回合那张「致死性」
        //   （虚无牌）还没打出去，历史里没有它 ⇒ 永远少一段。
        //   ⇒ 把「本回合计划里排在它前面的虚无牌」补上（`PlannedEtherealBefore`）。
        //   注意**不会双算**：她真打完那张牌之后 `CharBossMonster.PlayOne` 会把它从 `Plan` 里摘掉，
        //   而历史里已经记上它了 —— 两个来源在时间上互斥。
        if (entry == "PULL_FROM_BELOW")
        {
            try
            {
                var pullBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                int fromPlan = PlannedEtherealBefore(pullBoss, card);
                // ⚠ **规划期 `boss.Plan` 还是空的**（`BossScriptPlanner.Plan` 先算出 intents、最后才写 Plan），
                //   所以规划期必须用调用方按剧本顺序数好的 `etherealBefore`；
                //   出牌期的「每帧重算」则没有调用方上下文，靠 `Plan` 里的剩余顺序。
                //   两条路取**较大值**而不是相加 —— 同一个来源被两边各数一次时不会翻倍。
                int planned = Math.Max(fromPlan, Math.Max(0, etherealBefore));
                if (planned > 0)
                {
                    Logger.Log($"[CharBoss] 亡魂牵引：本回合排它前面的虚无牌 {planned} 张" +
                               $"（计划内 {fromPlan} / 调用方 {etherealBefore}）⇒ 意图段数 {hits} → {hits + planned}");
                    hits += planned;
                }
            }
            catch { /* 数不出来就按原版 */ }
        }

        // 「疯狂科学」：把那个**假的**攻击伤害清零（它真正的效果是格挡 + Chaos rider）。
        // 清零必须放在下面 `if (damage > 0)` 之前，否则还是会画出攻势意图。
        if (madScience)
        {
            if (damage > 0)
                Logger.Log($"[CharBoss] 疯狂科学：牌面 Damage 变量（{damage}）不是本场效果（它是 {card.Type} 牌）⇒ 不画攻击意图");
            damage = 0;
            hits = 0;
        }

        // ★ v0.2.341（用户 2026-11-03：「猛晃不会正确显示它被打出的段数」）：
        //   「猛晃」（Rattle）的段数 = 1 + 本回合奥斯提**已经攻击过**的次数，而反编译的
        //   `CalculatedHits` 数的是战斗历史 —— 意图是在她出手前算的（历史空）⇒ 永远 1 段。
        //   规划期由 `BossScriptPlanner` 用本地计数器通过 `extraHits` 传进来；
        //   出牌期的重算（`BladesGrowth.RecomputeAll` / `RefreshPlannedIntents`）没有那段代码，
        //   所以这里按 `Plan` 顺序自己数一遍（规划期 `Plan` 是空的 ⇒ 不会和 extraHits 双算）。
        if (entry == "RATTLE" && !InGraphBuild)   // ★ v0.2.1446：图里自带那份计数，别再按 Plan 数一次
        {
            try
            {
                var rattleBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                int before = rattleBoss?.OstyAttacksBefore(card) ?? 0;
                if (before > 0)
                {
                    extraHits += before;
                    Logger.Log($"[CharBoss] 猛晃：本回合奥斯提已经攻击过 {before} 次 ⇒ 意图段数 +{before}");
                }
            }
            catch { /* 忽略 */ }
        }

        // ★ v0.2.388（用户 2026-11-05：「金斧的预览还是偏低，是不是没考虑他的轰击？或者力量？」）：
        //   「金斧」的伤害 = （Base 0 + Extra 1）× **她本场战斗已打完的牌数**
        //   （反编译见 <see cref="BossDamagePredictor.GoldAxeDamage"/>）。
        //   ★ v0.2.516 改口径（用户 2026-11-09：「bug：轰击储的金斧把玩家出牌也算上了」）：
        //   原版倍率数的是 `CardPlaysFinished.Count()`（**全场**，玩家的牌也算），
        //   现在只数**她自己**打完的牌（消耗堆里每回合复燃的「轰击」仍然算她的牌）。
        //   意图是在**玩家回合开始**算的，那时她本回合的牌一张都还没打 ⇒ 牌面缓存值天然偏低。
        //   ⇒ 这条意图改成**每帧现算**（`LiveDelegateSingleAttackIntent`），基础值直接数战斗历史，
        //   再把本回合排在她前面、还没打出去的牌补上（规划期由 `BossScriptPlanner` 传
        //   `playsBeforeThisTurn`，出牌期按 `Plan` 剩余顺序数）。力量/虚弱/易伤仍由
        //   `FinalDamage` 走原版管道算，所以这里喂的是**牌面基础值**，不喂最终值。
        bool isGoldAxe = entry == "GOLD_AXE";
        if (isGoldAxe)
        {
            // 这三个数只影响「她本回合还差几张没打」，和上面的 extraDamage 无关
            Logger.Log($"[CharBoss] 金斧：按战斗历史现算（本回合排它前面还没打的牌 {Math.Max(0, playsBeforeThisTurn)} 张）");
        }

        // ── 「这张牌会被打几次」（复制药水 `DuplicationPower` / 爆发 `BurstPower`）──
        // 用户 2026-10-26：「被复制药水或爆发影响而回打出 2 次的牌应标为 4×2」。
        // 运行时确实会打两遍（`CharBossMonster.PlayOne` 里手动重放），所以最终段数要乘上它；
        // 乘法放在下面**算出全部段数之后**再做（`extraHits` 是牌自己的重放，也要一起翻倍）。
        int plays = Math.Max(1, playCount);

        // ───── F「意图按人清零」（多人）─────
        // 这张牌的单体/随机攻击如果打的是**别人**，那对本地玩家来说它这一手就是 0 伤害
        // → 攻势意图显示 0（用户口径：不会打到我的意图对我显示 0）。
        // **群攻（AllEnemies）永远不清零** —— 它打到所有人，每个人都该看到真实伤害
        // （用户 2026-10-22：「boss 的群攻牌所有玩家都应该能看到正确的伤害预览」）。
        // 单人、或打的就是本地玩家、或目标不是玩家 → 一律原样（零回归）。
        // ⚠ v0.2.156：判据从「计划里存的那个 target」换成「**这只 Boss 此刻的锁定对象**」
        //（用户 2026-10-29 截图：1 号位**就是**被储君锁定的那位、也真的挨了这张 10 点伤害，
        // 可意图上显示 0）。原因：计划里那份 target 是规划期的，中途可能已经改派
        //（`ReassignDeadLocks` / 开局分配晚于规划），而**出牌**在 v0.2.155 起是按实时锁定的 ⇒
        // 显示的判据必须跟着实时锁定走，否则会出现「显示 0、实际挨打」。
        bool aimedElsewhere = !IsAoE(card) && AimedAwayFromLocal(card, target);

#if STS2_111
        // ★ 2026-11-13（用户）：0.113.0 的「铭记死亡」改成「对**生命值最低的玩家**造成 19(23)」
        //   ⇒ 它的意图不该按「锁定对象」清零，而要按「生命值最低的玩家」清零：
        //   那只玩家看得到伤害，其他人看 0。其它牌仍按锁定关系判断（`AimedAwayFromLocal`）。
        if (string.Equals(entry, "MEMENTO_MORI", StringComparison.Ordinal))
        {
            aimedElsewhere = MementoMoriAimedElsewhere(card);
        }
#endif
#if STS2_111
        // ★ v0.2.1305：光辉「她回合开始时**本场累计获得真言**的净变化」补正（含 −loss —— 见下）。
        int watcherMantraDelta = 0;
        // ★ v0.2.681（用户 2026-11-16）：「光辉的伤害预览似乎没有计算虔信、手摇鼓和她特殊效果
        //   （回合开始时扣真言）导致的她在回合开始时的真言变化（光辉的伤害受本场战斗观者获得的真言层数影响）」。
        //
        //   反编译 `WatcherMod.WatcherBrilliance.OnPlay`：
        //     DamageCmd.Attack(DynamicVars.Damage.BaseValue + WatcherCombatHelper.GetTotalMantraGained(owner))
        //   而 `GetTotalMantraGained` = `WatcherStatePower.TotalMantraGainedThisCombat` ⇒ 牌面上没有这个数，
        //   意图必须自己算。观者模组里那个计数器只增不减，但**我们**从 v0.2.1305 起在「她回合开始失去真言」
        //   那一步把它也扣掉（用户 2026-12-16 拍板：「回合开始时她失去的真言确实应该要减少光辉的伤害啊」）
        //   ⇒ 这里就要把这一笔也减掉，和实际一致。
        //   · 「手摇鼓」是 `AfterPlayerTurnStart` 里 +1 真言，我们替她广播那条钩子的时机是**她回合开始**
        //     ⇒ 计划在玩家回合排的时候还差这一层，先当 pending 补上（否则预览永远少 1）。
        //   · 玩家本回合每打一张牌 +1（虔信）由 `TotalMantraGained` 实时读出来，配「能力变化自动重算意图」一起刷新。
        //   ⚠ B 版（lamali）的光辉把真言做进了牌面的计算型伤害里 ⇒ 只对 A 版加，免得双份。
        if (Monsters.CharBossMonster.WatcherIdIs(entry, "BRILLIANCE"))
        {
            try
            {
                var watcherShadow = card.Owner;
                var watcherBoss = watcherShadow?.Creature?.Monster as Monsters.CharBossMonster;

                // 日志：把「真言层数 / 本场累计获得」分开打，再写清楚这一笔是 +gain −loss。
                int cur = Core.WatcherCards.MantraOf(watcherShadow);
                int gainedNow = Core.WatcherCards.TotalMantraGained(watcherShadow);
                watcherMantraDelta = Powers.BossDevotionPower.ProjectTurnStartChange(watcherBoss, watcherShadow);
                if (WatcherBrillianceLogs++ < 24)
                {
                    Logger.Log($"[CharBoss] 光辉：真言层数 {cur}、本场累计获得 {gainedNow}（光辉伤害 = 牌面 + 累计获得）；" +
                               $"她回合开始会让这个计数净变 {watcherMantraDelta}" +
                               $"（虔信 buff + 手摇鼓 是加，回合开始失去的真言由我们扣掉 ⇒ 预览按 {watcherMantraDelta} 算）");
                }
            }
            catch { watcherMantraDelta = 0; }
        }
#endif
#if STS2_111
        // ★ v0.2.683（用户 2026-11-16，三层 2 号「Ω观」）：
        //
        // ## ① 点穴：策略 + 伤害
        //   反编译 `WatcherPressurePoints.OnPlay`：先给目标 Apply `MarkPower`（层数 = `MagicNumber`），
        //   再对**每个有印记的敌人**按「印记层数」受一次伤害。而这张牌的变量是普通
        //   `DynamicVar("MagicNumber")`（不是 `PowerVar<>`）⇒ `ClassifyPowers` 认不出减益，
        //   以前它落到「技能牌兜底 = 强化」。用户要求：意图里除策略外还要写出会造成的伤害
        //   =「目标身上的点穴层数 + 这张点穴会给予的点穴层数」。
        //   （「斋戒」让这一下**可以被格挡**，但数值不变 ⇒ 预览不加也不减。）
        //
        // ## ② 欧米伽：像炸弹那样显示这一下会打多少
        //   它是能力牌，伤害在**她回合结束**由 `OmegaPower.AfterSideTurnEnd` 结算；
        //   「斋戒」让它隔一回合才触发 ⇒ 只有该触发的那一回合才画这条攻势。
        try
        {
            var omegaBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            bool fasting = false;
            try { fasting = card.Owner?.Creature?.GetPower<Powers.WatcherFastingPower>() != null; }
            catch { fasting = false; }
            // ★★ v0.2.1552（用户 2026-12-22：「欧米伽观意图状态机中没有显示欧米伽和点穴的伤害」）：
            //   这两条意图都只在「她身上有斋戒」时才画，而设置界面的预览里没有生物 / Owner
            //   ⇒ `fasting` 恒 false ⇒ 点穴那条攻势整个消失。预览建图期间用「这只 Boss 这一档的
            //   特殊效果是不是斋戒」顶替。
            if (!fasting && Core.IntentGraphCompat.PreviewNoCreature)
            {
                try
                {
                    var pb = omegaBoss ?? Core.IntentGraphCompat.PreviewBossRef;
                    if (pb != null)
                        fasting = pb.Def?.SpecialPowerForAct(pb.ActIndex) == typeof(Powers.WatcherFastingPower);
                }
                catch { /* 判不出来就按 false */ }
            }

            if (fasting && Monsters.CharBossMonster.WatcherIdIs(entry, "PRESSURE_POINTS"))
            {
                // ★ v0.2.701（用户 2026-11-16，B 版实测）：
                //   A 版点穴的层数是普通 `DynamicVar("MagicNumber")`；
                //   B 版（lamali）是 `WithPower&lt;MarkPower&gt;(8, 3)` ⇒ 变量键叫 **`MarkPower`**
                //   ⇒ 以前只读 `MagicNumber` 得到 0：第 1 回合目标没有印记时整条攻势消失、
                //   后面回合只显示「目标已有印记」那一部分，而且「本回合前面那张点穴叠的印记」永远是 0。
                int marksHere = Core.WatcherCards.PressurePointsMarks(card);
                int marksOnTarget = Core.WatcherOmegaMechanics.MarkAmount(target);
                int pressureDamage = Math.Max(0, marksHere + marksOnTarget + Math.Max(0, pendingMarks));
                if (StsOmegaIntentLogs++ < 14)
                {
                    Logger.Log($"[CharBoss] 点穴意图：目标已有印记 {marksOnTarget} + 本回合前面那张 {Math.Max(0, pendingMarks)}" +
                               $" + 这张施加 {marksHere} ⇒ 攻势 {pressureDamage}（可被格挡）+ 策略");
                }
                // ⚠ v0.2.694（用户截图：点穴下面只有一个蓝色强化箭头）：
                //   v0.2.691 清理重复日志时把**真正 Add 意图的两行**一起删掉了，只剩日志 ⇒
                //   意图退化成 `intents.Count == 0` 兜底的 BuffIntent（蓝色上箭头）。补回来：
                //   · 攻势 = 每个有印记的敌人按层数掉血（我们的「斋戒」让它**可被格挡**），
                //     数值不吃力量/虚弱/易伤 ⇒ 走 `RawAttackIntent`；
                //   · 再加一条**策略**（它是减益牌）。
                //
                // ★ v0.2.701（用户 2026-11-16，B 版截图「有 2 个红色策略箭头」）：
                //   B 版的点穴带 `PowerVar<MarkPower>` ⇒ `ClassifyPowers` 自己也会补一条「策略」，
                //   和我们这条重复。这里挂一个开关，让后面的通用减益意图本节跳过（A 版无影响）。
                if (pressureDamage > 0)
                    // v0.2.1418：点穴（印记掉血）是**无来源伤害** ⇒ 新意图「无来源攻势」（打全体）
                    intents.Add(Core.SourcelessAttack.Make(BossDamagePredictor.ExtraRowDamage(card, pressureDamage), 1, aoe: true));
                intents.Add(new MegaCrit.Sts2.Core.MonsterMoves.Intents.DebuffIntent(false));
                suppressGenericDebuff = true;
            }


        }
        catch { /* 纯预览 */ }
#endif
        // 「还没到账的加成」（熔炉铸造 / 剑圣重放）只对本来就有伤害的牌生效，
        // 否则技能牌会被算出一条幻影攻击（踩过）。
        // 这张牌「还没跑力量/虚弱/易伤」的牌面伤害 —— X 费那张（根除）要用它去走原版伤害管道。
        int baseForHooks = damage;

        if (damage > 0)
        {
            damage += Math.Max(0, extraDamage);
#if STS2_111
        // ★ v0.2.1305：光辉「她回合开始累计获得真言的**净变化**」补正（**可为负** —— 她回合开始失去的真言
        //   由我们从计数里扣掉，所以光辉会变小）。
        //   放在 `extraDamage` 之后、姿态缩放之前：它和卡面里那份真言是同一量纲，
        //   神格里后面那一下 ×3 会一起乘上（实测 336→582 的 246 = 3×82 就是这个口径）。
        if (watcherMantraDelta != 0) damage = Math.Max(0, damage + watcherMantraDelta);
#endif
            // ★ v0.2.362（用户 2026-11-04：「出击的伤害预览多了 2」）：
            //   「**她自己的**力量」这部分必须单独传（`strengthBonus`），**奥斯提的牌一律不吃**
            //   （反编译：奥斯提的攻击用的是 OstyDamage / 奥斯提生命那套公式，她的 StrengthPower 不参与）。
            //   以前把它和「奥斯提待加生命」等其他补正一起塞在 `extraDamage` 里 ⇒ 出击多算了她的力量
            //   （日志实证：`意图数值 UNLEASH: 显示 40（预补 8…）`，其中 8 = 奥斯提 +6 + 她的力量 +2，
            //   而真实公式是 6 + 1×26 = 32，正确预览应是 38）。
            // ★★ v0.2.1510：**允许负数**（`strengthBonus` 现在也装「意图状态机图」的跨回合力量账，
            //   而「友谊」这类牌是**失去**力量 ⇒ 后面几个回合的伤害该往下调）。
            //   只夹下界：`damage` 不能变成负数。
            //   ⚠ 仍然**只对非奥斯提的牌生效** —— 奥斯提的攻击吃「钙化」，不吃她的力量。
            if (!fromOsty && strengthBonus != 0) damage = Math.Max(0, damage + strengthBonus);
            // ★★ v0.2.1442（用户第 5 条：「彩虹机**弹幕齐射**段数仍不对」）：
            //   `extraHits` 现在**允许负数** —— 弹幕齐射的段数 = 出手那一刻场上球数，
            //   而图里建在第 1 回合时读到的是「此刻」的球数；本回合前面那些牌若把球**激发掉**，
            //   实际段数会比 `CalculatedHits` 读到的**少**（以前 `Math.Max(0, extraHits)` 把负差夹成 0 ⇒
            //   段数只可能偏高、永远不会修正）。段数本身仍然至少 1 段。
            hits = Math.Max(1, hits + extraHits);
            baseForHooks = damage;
            // ⚠ **不要在这里再手动乘虚弱**（用户 2026-10-26 截图实测：中和意图 6，玩家给她上虚弱后变 3，
            // 精确切击 23 → 12 —— 正好是 ×0.75 乘了两遍）。
            // 原因：原版意图节点渲染时会自己跑一遍
            // <c>Hook.ModifyDamage(..., target = 本机玩家, dealer = owner)</c>，
            // 而 `WeakPower.ModifyDamageMultiplicative` 的条件是 `dealer == Owner`
            // —— 这里传的 dealer 就是她本人 ⇒ **虚弱本来就会被算进去**。
            // （早先那版注释说"节点没算虚弱"，实测已经不对了；力量更是节点算的。）
            // 走 Raw 意图的分支（奥斯提 / X 费 / 群蛇 / 速行者）本来就不吃节点修正，
            // 那些数字是 `ValueProp.Unpowered` 之类的原样值，也不该乘虚弱。
        }
#if STS2_111
        // ★ v0.2.691（用户截图：「第四回合的第二张打击是在进入愤怒后打出的，应为 14 而不是 7」）：
        //   姿态倍率（愤怒 ×2 / 神格 ×3）在**真实结算**里由伤害管道里的 stance 模型生效，
        //   而意图是我们自己按牌面算的 ⇒ 必须自己补。
        //
        // ★ v0.2.696（用户 2026-11-16：「第四回合的打击和第八回合的不惧妖邪的伤害预览**还是**没有翻倍」）：
        //   前三版的做法都**把「计划倍率」当一次性数据传**（先乘牌面 → 再登记到字典里），
        //   而只要有一条重算路（`BossPlanner.Plan` 重新规划剩余手牌）没带上它，
        //   登记就被覆盖回 1 ⇒ 玩家回合里看到的仍然是没翻倍的 7。
        //   现在**不再存任何东西**：渲染那一刻由 `BossDamagePredictor.ApplyPlannedStance` 直接问
        //   `BossIntentBuilder.PlannedStanceAt(她, 这张牌)` —— 拿「她**此刻**的真实姿态」+ 剩余计划
        //   的顺序现推一遍（和剧本规划期同一套规则），谁重新规划都不会丢。
        //   这里保留 `stanceMul` 参数只为 `PlannedPlay.StanceMul` 记账，不再影响意图数字。
#endif
        // ★ 诊断（用户 2026-12-13：神格期间「光辉 / 化拳为空」伤害虚高、「聚能成刃」印出
        //   8 段）。这里的 damage 是**未乘姿态**的值（渲染期由 BossDamagePredictor.ApplyPlannedStance
        //   再乘），所以把「牌面 / 预补 / 力量 / 段数 / 姿态倍率 / 真言两套计数」一次性打出来，
        //   就能判定到底是①真言被算两遍（本场累计 ≈ 层数×2）还是②姿态倍率被乘两次。
        //   只在姿态倍率 > 1 时打 ⇒ 其它 Boss 与平常战斗零日志噪音。
        try
        {
            int diagStanceMul = StanceMultiplierOf(card.Owner?.Creature);
            if (diagStanceMul > 1 && WatcherStanceDiagLogs++ < 40)
            {
                int mNow = 0, mTotal = 0;
                try { mNow = Core.WatcherCards.MantraOf(card.Owner); } catch { }
                try { mTotal = Core.WatcherCards.TotalMantraGained(card.Owner); } catch { }
                Logger.Log($"[CharBoss] 姿态诊断 {entry}: 未乘姿态={damage}"
                           + $"（牌面={damage - extraDamage - strengthBonus} 预补={extraDamage}"
                           + $" 力量={strengthBonus} 段数={hits}）"
                           + $" | 姿态×{stanceMul} ⇒ 应显示≈{damage * stanceMul}"
                           + $" | 真言层={mNow} 本场累计={mTotal}");
            }
        }
        catch { /* 纯诊断 */ }
        LogSpecialDamageOnce(card, damage, extraDamage, hits);
        if (entry == "SUPERMASSIVE") LogSupermassive(card, damage, extraDamage);

        // ★ v0.2.341（用户 2026-11-03：「第四回合开了致死性后每回合的第一张攻击牌的伤害预览
        //   仍然没有正确增加」）：
        //   「致死性」（`LethalityPower`）= 每回合**第一张攻击牌**伤害 +Amount%。
        //   它不是「按牌」的加成，而是 power 里的 `ModifyDamageMultiplicative`，靠**战斗历史**判断
        //   「这是不是本回合第一张」—— 而意图是在她出手前算的，历史里一张牌都没有。
        //   两条渲染路径的处境还不一样：
        //     · 普通攻击牌走 `LiveSingle/MultiAttackIntent` → 渲染时调 `BossDamagePredictor.FinalDamage`
        //       （`Hook.ModifyDamage` 带 cardSource）⇒ 那 50% 由 power 自己加，我们**不能**再乘；
        //     · **奥斯提**那几张（击掌 / 紧追不放 / 猛晃 / 重压…）走 `AttackIntent.Raw`，
        //       渲染时**不过** `Hook.ModifyDamage` ⇒ 不自己乘就永远看不到这 50%（用户这次报的正是它）。
        //   所以只在 `fromOsty` 这一支手动乘一次。
        //
        // ★ 2026-11-10（用户：「第五回合的亡魂牵引没有考虑致死性的增伤」）：
        //   「亡魂牵引」（`PULL_FROM_BELOW`）是**普通攻击牌**，但它的伤害来自
        //   `CalculatedHits`（本场打出过的虚无牌数），而意图是在**玩家回合**里算的 ——
        //   那一刻她本回合的「致死性」还没打出去、power 不在身上 ⇒
        //   `Hook.ModifyDamage` 那一路乘不出那 50%。
        //   所以：**她身上还没有这层 power**（= 只可能是「本回合计划里排在她前面」的那种情况）
        //   且这张是她本回合第一张攻击牌时，也要把这份加成算进预览；
        //   等 power 真上身之后（她回合里的每帧重算）就走上面那条原版管道，绝不双份。
        //
        // ★★ 2026-11-10 第二次修正（用户实测：预览 7×3、真实 6×4）：
        //   **顺序**必须先算力量、**再**乘致死性：真实结算 `(5 + 力量 -1) × 1.5 = 6`，
        //   而我上一版是「先把牌面 ×1.5 再走管道减力量」⇒ 5×1.5=8 → 8−1=7（多了 1 点）。
        //   所以**非奥斯提**这条路不再改 `damage`，而是记下 `pendingLethalityPct`，
        //   到建意图时用「先 `FinalDamage`（含力量/虚弱/易伤）再乘倍率并向下取整」的写法 ——
        //   与真实结算的取整一致（StS2 是向下取整）。
        bool lethalityManual = fromOsty;
        if (!lethalityManual && damage > 0)
        {
            try
            {
                int onHer = card.Owner?.Creature?
                    .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.LethalityPower>() ?? 0;
                lethalityManual = onHer <= 0;      // 还没上身 ⇒ 需要我们补
            }
            catch { lethalityManual = false; }
        }
        int pendingLethalityPct = 0;
        if (lethalityManual && damage > 0)
        {
            try
            {
                var lethalBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                // ★★ v0.2.1517：图里「这是不是本回合第一张攻击牌」由 `IntentGraphCompat` 逐张算好
                //   （`PlannedLethalityPct`）⇒ **不要再问 `IsFirstPlannedAttackCard`** ——
                //   那个只看**当前回合**的 `boss.Plan`，后续回合永远是 false（这正是 v0.2.1516 里
                //   开了致死性却一点加成都没有的原因）。
                bool lethalityFromGraph = PlannedLethalityPct > 0;
                if (lethalBoss != null && (lethalityFromGraph || lethalBoss.IsFirstPlannedAttackCard(card)))
                {
                    int pct = LethalityPercentFor(lethalBoss, card);
                    if (pct > 0)
                    {
                        if (fromOsty)
                        {
                            // ★★ v0.2.1519：**不在这里乘**（钙化还没加）—— 交给 `OstyFinalDamage`
                            //   的最后一步（先加法后乘法、只取整一次），和真实结算同序。
                            pendingLethalityPct = pct;
                            if (lethalityFromGraph)
                            {
                                if (_graphLethalityLogs++ < 40)
                                    Logger.Log($"[CharBoss] 致死性（意图状态机图）：{entry} 是该回合第一张攻击牌 ⇒ " +
                                               $"按 +{pct}% 在钙化之后乘（见 `奥斯提牌伤害管道`）");
                            }
                            else
                            {
                                Logger.Log($"[CharBoss] 致死性：{entry} 是本回合第一张攻击牌 ⇒ 按 +{pct}% 在钙化之后乘");
                            }
                        }
                        else
                        {
                            // 普通攻击牌：留到建意图时**先走管道再乘**（见下面 pendingLethalityPct 的用法）
                            pendingLethalityPct = pct;
                            Logger.Log($"[CharBoss] 致死性：{entry} 是本回合第一张攻击牌 ⇒ 预览将在「力量之后」×" +
                                       $"{(100 + pct) / 100.0:0.##}（+{pct}%，与真实结算同序）");
                        }
                    }
                }
            }
            catch { /* 忽略：算不出就按不加成 */ }
        }
        // ★★ v0.2.951（2026-11-25 用户：「多人时血肉骨的苦难对不被她锁定的玩家显示为 0 伤害，
        //   并没有显示『传染』被她锁定的玩家的负面效果而使血肉戏法造成的伤害」）：
        //   苦难（MISERY）是**单体牌**（反编译 `TargetType.AnyEnemy`，伤害只打被锁定的那位），
        //   但它随后会把被锁玩家身上的负面**逐种复制**给其它所有可命中敌人
        //   （`foreach (enemy in HittableEnemies) foreach (debuff in 目标身上的负面) ModifyAmount(...)`）
        //   ⇒ 每个被传染的玩家各触发一次血肉戏法 ⇒ 没被锁的玩家实际会挨「种类数 × 血肉戏法」。
        //   所以**不能**走下面这条「按人清零」，否则他们那边永远显示 0。
        // ★★ v0.2.1597（用户 2026-12-23：「黑字斩还是不是 3 段，并且伤害预览没有计算辣翅本回合增加的力量」）：
        //   v0.2.1591 把这段塞在 int hits = … 紧后面 —— 那时 damage 还没算出来（日志 3 段 × 0），
        //   后面又会被覆盖 ⇒ 既没显示 3 段、也没把辣翅那 5 点力量带进去。
        //   现在挪到**加意图之前**（此刻 damage 已经定稿、里面含力量与辣翅的临时力量），
        //   只改「段数」和「能不能打」，伤害数字沿用现成的值。
        //   规则照反编译：if (NinjutsuCard.Ninjutsu(play)) → CardAttack(card, play, 3, …) ⇒ 够 3 段 / 不够 0 段。
        if (card != null && string.Equals(card.GetType().Name, "DarkSoulCut", StringComparison.Ordinal))
        {
            bool canCast = NinjutsuCastable(card);
            hits = canCast ? 3 : 0;
            if (!canCast) damage = 0;
            // ★★ v0.2.1599（实测结论，见 HANDOVER-chef-darksoulcut-intent §4）：
            //   LexNinja2 的 `DarkSoulCut.CanonicalVars` 是 `DamageVar(0)` + `NinjutsuVar(3)`
            //   （卡面文本渲染出来就是「忍术3：造成**0**点伤害3次」）⇒ `damage` 恒 0，
            //   每段真实伤害只有「0 + 力量（含辣翅给的临时力量）」那一部分（实测 T4：力量 11 × 易伤 1.5 = 16）。
            //   而下面那条 `if (damage > 0)` 的分派会把 damage=0 的牌整条漏掉 ⇒ 只剩
            //   `intents.Count == 0` 的兜底 `SingleAttackIntent(1)`，再被原版管道加一次力量
            //   ⇒ 屏幕上就是「单段 10」（用户报的正是它）。所以这里自己建 3 段意图，
            //   数值仍走原版伤害管道（允许 0 基数，见 `FinalDamage(…, allowZeroBase)`）。
            if (canCast && damage <= 0)
            {
                // ★ v0.2.1599：多人「这张牌打的是别人 ⇒ 对本地玩家显示 0」照主分派那条同一个口径
                //   （主分派只对 damage > 0 生效，我们这条 damage 恒 0，得自己判）。
                if (aimedElsewhere)
                {
                    intents.Add(new RawAttackIntent(0));
                }
                else
                {
                    int darkHits = 3 * plays;
                    // ★★ v0.2.1600（用户 2026-12-23：「预览显示 9×3、实际 16×3 —— 没算辣翅的临时力量」）：
                    //   牌面基数恒 0 ⇒ 主分派那句 `damage += strengthBonus` 从来没执行到这张牌上
                    //   （那一整块都关在 `if (damage > 0)` 里），于是「本回合还没到账的力量」
                    //   （辣翅的临时力量 5 点 / 手里剑 / 跨回合力量账…）全被丢了 ⇒ 只按她此刻的
                    //   力量 6 算出 9（（0+6）×易伤1.5）。这里把 `strengthBonus` 当**基数**喂进管道
                    //   （管道之后再叠她此刻的真实力量、易伤同理只乘一次）。
                    int darkPendingAtPlan = Math.Max(0, strengthBonus);
                    // ⚠ `basePerHit`（= 原版 `AttackIntent.DamageCalc`）也要给「牌面 + 预补」这一个数：
                    //   原版 `MultiAttackIntent.GetIntentLabel` / 第三方（随机数预测、薄荷尖塔）
                    //   都是读 `GetSingleDamage` → `DamageCalc` + 原版管道的（v0.2.1254 那条口径）。
                    //   传 -1/0 的话我们自己 `ToString()`/诊断日志里看到的还是「9×3」。
                    int darkBase = Math.Max(0, damage + darkPendingAtPlan);
                    intents.Add(new LiveMultiAttackIntent((targets, owner) =>
                    {
                        var victim = FirstPlayerTarget(targets) ?? owner;
                        // ★ v0.2.1601：**预补要按「渲染那一刻」算**，不能把构造时那个数直接喂进去 ——
                        //   玩家回合规划出来的那个意图对象，会一直留到下次重算；而辣翅真的打出后
                        //   她的 `StrengthPower` 已经是 11（6 + 临时 5），预补那 5 点却要等 `PlayOne`
                        //   整张牌结算完才撤回 ⇒ 这一瞬间是「5 + 11 = 16 → ×易伤 = 24」而不是 16
                        //   （实测 23:28:51 那条 `牌面 5 → 24`）。
                        //   `FlexPotionPower` 是 `TemporaryStrengthPower`（只存在这一回合）⇒ 每次渲染都把
                        //   「她身上已经到账的临时力量」从预补里扣掉：没到账时扣 0（规划期照样 +5），
                        //   到账后扣满（不双算），别的来源（疯狂进食 / 手里剑…）不受影响。
                        int flexOnHer = 0;
                        try
                        {
                            flexOnHer = Math.Max(0, card.Owner?.Creature?
                                .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.FlexPotionPower>() ?? 0);
                        }
                        catch { flexOnHer = 0; }
                        int pending = Math.Max(0, darkPendingAtPlan - flexOnHer);
                        int perHit = ViewDamage(card, pending, victim, allowZeroBase: true);
                        return (Math.Max(0, perHit), darkHits);
                    }, darkBase));
                }
            }
            else if (!canCast)
            {
                // 蕾克拉不够 ⇒ `if (NinjutsuCard.Ninjutsu(play))` 整段跳过，一段都不打
                // ⇒ 意图按 0 伤害画（不画的话下面 `intents.Count == 0` 的兜底会补一条
                //   `SingleAttackIntent(1)`，再被原版管道加一次力量，看起来像「还能打」）。
                intents.Add(new RawAttackIntent(0));
            }
            if (_darkSoulLogs++ < 8)
            {
                Logger.Log($"[CharBoss] 黑字斩意图：蕾克拉 {(canCast ? "够" : "不够")}" +
                           $"（忍术代价 {Core.NinjaKela.NinjutsuCost(card)} / 现有 {Core.NinjaKela.ReadKela(card.Owner)}）" +
                           $" ⇒ {(canCast ? $"3 段 × {damage}（牌面基数）+ 本回合未到账力量 {strengthBonus}" : "0 段 / 0 伤害")}" +
                           $"；变量=[{DescribeVars(card)}]");
            }
        }

        int miseryPerHit = MiserySleightPerHit(card);
        bool miseryContagion = miseryPerHit > 0;
        if (damage > 0 && aimedElsewhere && !miseryContagion)
        {
            intents.Add(new RawAttackIntent(0));
            Logger.Log($"[CharBoss] 意图按人清零：{entry} 打的是别人 → 对本地玩家显示 0");
        }
        else if (damage > 0)
        {
            // ★★ v0.2.1401（用户 2026-12-18：「罗汉手 显示 26 实际 19」）：
            //   罗汉手的伤害 = **她出手那一刻的格挡**，而那个数在玩家回合里会变（她自己被打掉格挡）
            //   且她本回合还会先拿格挡 ⇒ 牌面**不能烤死**。改用 `LiveBlockAttackIntent`：
            //   每帧按「此刻格挡 + 计划里前面那些牌会先给的格挡 + 忍术格挡(含敏捷) + 木乃伊格挡」重算。
            if (string.Equals(entry, "LEX_NINJA2_CARD_MONK_HAND", StringComparison.Ordinal))
            {
                intents.Add(new LiveBlockAttackIntent(card, bodySlamBlock));
                Logger.Log($"[CharBoss] 罗汉手意图：每帧按格挡重算（计划里先给的格挡 {bodySlamBlock}）");
            }
            else if (string.Equals(entry, "LEX_NINJA2_CARD_WATER_SAND_STORM", StringComparison.Ordinal))
            {
                // ★ v0.2.1406（砂忍「水之砂暴」）：伤害 = **打出去那一刻的沙壁层数**。
                //   每帧现场读（沙壁在玩家回合里会被 sabi 削），并照 `SandWall.AfterPlayerTurnStart`
                //   先算她回合开始那一次衰减；忍术付得起再加它自己那笔 +3 / +4。
                intents.Add(new LiveDelegateSingleAttackIntent((targets, owner) =>
                {
                    int sand = CharacterBosses.Powers.SandSabiPower.SandWallAmount(owner);
                    bool onlyOne = false;
                    try
                    {
                        if (owner != null)
                        {
                            foreach (var p in owner.Powers)
                            {
                                if (p == null) continue;
                                if (p.GetType().Name == "BuildSandWallPower") { onlyOne = true; break; }
                            }
                        }
                    }
                    catch { /* 忽略 */ }
                    int afterDecay = onlyOne ? Math.Max(0, sand - 1) : Math.Max(0, sand - sand / 2);

                    int grant = 0;
                    try
                    {
                        int cost = Core.NinjaKela.NinjutsuCost(card);
                        int kela = Core.NinjaKela.ReadKela(card?.Owner);
                        if (cost > 0 && kela >= cost && card != null && card.DynamicVars.TryGetValue("SandWall", out var sv) && sv != null)
                            grant = Math.Max(0, (int)Math.Round(sv.BaseValue));
                    }
                    catch { grant = 0; }

                    int baseDamage = Math.Max(0, afterDecay + grant);
                    var victim = FirstPlayerTarget(targets) ?? owner;
                    return Math.Max(0, BossDamagePredictor.FinalDamage(card, baseDamage, victim));
                }));
                Logger.Log($"[CharBoss] 水之砂暴意图：每帧按沙壁重算（规划期沙壁 {bodySlamBlock}）");
            }
            else if (xHits > 0)
            {
                // X 费牌（根除）：段数 = X（＝本回合花掉的能量），必须用 Raw 多段意图才画得出「10×4」；
                // 原版 MultiAttackIntent 的可见文字内部走 GetSingleDamage，在这个手牌栏里只有一段。
                //
                // ⚠ 以前这里是 `damage + CurrentStrengthOf(card)`：**规划期算死 + 只认原版力量**。
                // 于是玩家在她回合外减她力量（尤其崩坠「哀嚎」那种「本回合失去 N 点力量」的临时减力量，
                // `StrengthPower` 层数根本不变），意图纹丝不动（用户 2026-10-23 实测：减了 11 点还显示 10×4）。
                // 现在改成 <see cref="LiveMultiAttackIntent"/>：**每次渲染都重算**，
                // 并且走原版伤害管道 <c>Hook.ModifyDamage</c> ⇒ 任何 mod 的任何增/减伤害都算进来。
                // ★ 2026-11-10：天际钻头（X≥4 翻倍的段数已经算进 `hits`）直接用 `hits`，别再用 `1+xHits`。
                // ★★ v0.2.1582（用户 2026-12-23 截图 4：完美打击花光当回合 2 费 ⇒ 后面两张 X 费「根除」
                //   实机段数是 0、打不出伤害，可预览还是 15×3）：
                //   X 费牌 **X = 0** 时（`xHits` 是 X−1，所以 X=0 就是 `xHits <= 0`）**一段都没有**
                //   ⇒ `times = 0`、预览里也不画攻击意图（`damage` 归零）。
                bool xZero = entry != "HEAVENLY_DRILL" && BossScriptPlanner.IsXCost(card) && xHits <= 0;
                int times = xZero ? 0 : Math.Max(1, entry == "HEAVENLY_DRILL" ? hits : 1 + xHits) * plays;   // 复制药水/爆发 ⇒ 整张牌打两遍，X 也随之翻倍
                int planBase = baseForHooks;
                if (times <= 0)
                {
                    damage = 0;   // X = 0 ⇒ 0 段 / 0 伤害，不画攻击意图
                }
                else if (times <= 1)
                {
                    // X 只花了 1 点（或只有 1 段）⇒ 单段攻击，别画成「10×1」
                    intents.Add(new LiveSingleAttackIntent(card, planBase));
                }
                else
                {
                    intents.Add(new LiveMultiAttackIntent((targets, owner) =>
                    {
                        var victim = FirstPlayerTarget(targets) ?? owner;
                        int perHit = ViewDamage(card, planBase, victim);
                        return (Math.Max(0, perHit), times);
                    }));
                }
            }
            else if (fromOsty)
            {
                // 奥斯提的牌走 Raw 意图（不吃意图节点的 Hook.ModifyDamage）⇒ **上限和易伤都要自己算**。
                // ★ v0.2.362（用户 2026-11-04：「出击…没有计算易伤…伤害被大幅低估了」）：
                //   以前这里只跑 `CapDamage`（只算「无实体」那种上限），**目标身上的易伤 ×1.5 完全没算**
                //   ⇒ 玩家挂着易伤时出击的真实伤害远高于预览。
                //   现在改用 `OstyFinalDamage`：把原版伤害管道整条跑一遍，但 **dealer 换成奥斯提本人**
                //   ⇒ 目标侧的易伤/摧残等等照常生效，而她自己的力量/虚弱/致死性不会误加进来
                //   （致死性由上面那段按「本回合第一张攻击牌」手工乘，`cardSource` 传 null 所以不会双份）。
                // ★ v0.2.1519：致死性（`pendingLethalityPct`）在管道**最后一步**乘（钙化之后），同真实结算
                int capped = BossDamagePredictor.OstyFinalDamage(card, damage, target, pendingLethalityPct);
                // ⚠ 段数 ≤ 1 时必须是**单段**意图：戳击是 1 段，以前无条件建多段 ⇒ 显示成「6×1」
                //（用户 2026-10-28 实测）。
                intents.Add(AttackIntent.Raw(capped, hits * plays));
            }
            else
            {
                int totalHits = hits * plays;      // 复制药水/爆发：整张牌打两遍 ⇒ 段数翻倍（4 → 4×2）
                // ★ v0.2.729（用户 2026-11-17）：「荒疫打击改成显示成多段攻势（基础伤害 ×2）+ 策略（红箭头）」。
                //   反编译 `BlightStrike.OnPlay`：先打一次 `Damage`（8 / 升级 10），再把**这一击实际造成的总伤害**
                //   作为灾厄施加给目标 ⇒ 它的「攻势」总量 = 伤害 + 等量灾厄 = **基础伤害 ×2**
                //   ⇒ 按多段意图画成「8×2」（每段都走原版伤害管道，吃力量/虚弱/易伤，和真实结算同源）。
                if (string.Equals(entry, "BLIGHT_STRIKE", StringComparison.Ordinal))
                    totalHits = Math.Max(2, hits) * plays;
                // ★★ v0.2.1692（用户 2026-12-26：「让塔罗愚开死神形态后，攻击牌的伤害预览的段数翻倍」）：
                //   死神形态（`ReaperFormPower`）= 「每当你的攻击造成伤害时，同时给予等量的灾厄」
                //   （反编译 `ReaperFormPower.AfterDamageGiven`：
                //    `Apply<DoomPower>(target, result.TotalDamage * Amount)`）
                //   ⇒ 她开出它之后，每一手的「攻势总量」= 伤害 + 等量灾厄 = **伤害 ×2**
                //   ⇒ 照同一套「荒疫打击」的画法把段数翻一倍（`hits * 2`，多段牌 4 → 8 同理）。
                //   只在真正挂上这层 power 之后才翻（她本回合还没打出来 ⇒ 段数照牌面）。
                if (totalHits > 0 && BossDamagePredictor.HasReaperForm(card.Owner?.Creature))
                {
                    int reaperBefore = totalHits;
                    totalHits *= 2;
                    if (ReaperHitsLogs++ < 24)
                        Logger.Log($"[CharBoss] 死神形态：{entry} 的攻势段数 {reaperBefore} → {totalHits}" +
                                   "（每段伤害同时施加等量灾厄 ⇒ 攻势总量翻倍，同荒疫打击的画法）");
                }
                if (isGoldAxe)
                {
                    // 每帧现算：基础值 = 战斗历史里已打完的牌数 + 她本回合还差的那几张（见上面 v0.2.388 说明）
                    var goldBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                    int fallbackPlays = Math.Max(0, playsBeforeThisTurn);
                    PlannedCardsBefore(goldBoss, card, out bool goldInPlan);
                    intents.Add(new LiveDelegateSingleAttackIntent((liveTargets, liveOwner) =>
                    {
                        var victim = FirstPlayerTarget(liveTargets) ?? liveOwner;
                        int pending = goldInPlan ? PlannedCardsBefore(goldBoss, card) : fallbackPlays;
                        int liveBase = BossDamagePredictor.GoldAxeDamage(card, pending);
                        return ViewDamage(card, liveBase, victim);
                    }));
                }
                // ⚠ 下面两条都走「渲染时用原版伤害管道算**一次**」的 Live 意图（2026-10-27 根治）：
                //   以前喂的是牌面值、让意图节点自己跑 `Hook.ModifyDamage`，于是「我们这边算过一次」
                //   与「节点再算一次」两条路径并存时，预览就可能和实伤不一致
                //   （彗星吃虚弱后预览 33 → 16）。现在数值只来自 `FinalDamage` 的一次结果，节点不再二次加工。
                // ★ 2026-11-04（用户要求）：「回响斩击」按**斩杀链**显示段数 ——
                //   原版是「对所有敌人造成 10 点伤害；每杀死一名敌人就把这一遍再打一次」，
                //   所以段数 = 1 + 这一手会杀死的玩家方单位数（**含替主人承伤而死的奥斯提**）。
                //   段数会随玩家血量/格挡/奥斯提存亡变化 ⇒ 必须每帧重算。
                else if (entry == "ECHOING_SLASH")
                {
                    int echoBase = damage;
                    intents.Add(new LiveMultiAttackIntent((liveTargets, owner) =>
                    {
                        var victim = FirstPlayerTarget(liveTargets) ?? owner;
                        int perHit = ViewDamage(card, echoBase, victim);
                        int times = BossDamagePredictor.EchoingSlashHits(card, echoBase, victim) * plays;
                        return (Math.Max(0, perHit), Math.Max(1, times));
                    }));
                }
                // ★ 2026-11-10：「致死性」的 +N% 必须**排在力量和易伤之后**（真实结算
                //   `(5 + 力量 -1) × 1.5 = 6`，而先把牌面乘 1.5 再减力量会得到 7）。
                //   所以她身上还没有这层 power（= 本回合计划里排她前面）时，这里改成
                //   「先 `FinalDamage` 跑完整条原版管道，再乘倍率并向下取整」。
                else if (pendingLethalityPct > 0)
                {
                    int lethalBase = damage;
                    int lethalPct = pendingLethalityPct;
                    if (totalHits > 1)
                    {
                        intents.Add(new LiveMultiAttackIntent((targets, owner) =>
                        {
                            var victim = FirstPlayerTarget(targets) ?? owner;
                            int perHit = ViewDamage(card, lethalBase, victim);
                            return (Math.Max(0, ApplyPct(perHit, lethalPct)), totalHits);
                        }));
                    }
                    else
                    {
                        intents.Add(new LiveDelegateSingleAttackIntent((targets, owner) =>
                        {
                            var victim = FirstPlayerTarget(targets) ?? owner;
                            return ApplyPct(ViewDamage(card, lethalBase, victim), lethalPct);
                        }));
                    }
                }
                else if (miseryContagion && totalHits <= 1)
                {
                    // ★ 2026-11-12（用户）：苦难（MISERY）被血肉骨的「血肉戏法」放大时，
                    //   要显示成**一个数**：`苦难基础伤害 + 被锁定玩家的负面种类数 × 9`。
                    //   只有「没被她锁定的玩家」才加这一笔 —— 苦难是把被锁玩家的负面**复制给其他人**，
                    //   被锁那位自己不会因此多挂负面 ⇒ 他只挨苦难的牌面伤害。
                    //   种类数走 `LockedPlayerDebuffKinds(boss, card)`：它把「她本回合还没打出、
                    //   但排在苦难前面的那些牌即将上的负面」（违逆 / 摧残 / 恐惧 …）也按类型算进去。
                    //   ★ v0.2.951：`miseryContagion` / `miseryPerHit` 提到上面统一算（那条「按人清零」
                    //   要用它来决定放不放行）。
                    int miseryBase = damage;
                    int miseryExtra = miseryPerHit;
                    intents.Add(new LiveDelegateSingleAttackIntent((liveTargets, liveOwner) =>
                    {
                        var viewer = FirstPlayerTarget(liveTargets) ?? liveOwner;
                        int total = ViewDamage(card, miseryBase, viewer);
                        try
                        {
                            var boss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                            var lockedCreature = Core.BossLockOn.TargetFor(boss!)?.Creature;
                            bool viewerIsLocked = lockedCreature != null && ReferenceEquals(viewer, lockedCreature);
                            if (!viewerIsLocked)
                                total += miseryExtra * Core.FleshBone.LockedPlayerDebuffKinds(boss, card);
                        }
                        catch { /* 算不出来就只显示牌面伤害 */ }
                        return Math.Max(0, total);
                    }));
                    Logger.Log($"[CharBoss] 苦难意图：牌面 {miseryBase} + 被锁玩家负面种类 × {miseryExtra}" +
                               "（只对没被锁定的玩家显示）");
                }
                else if (PendingTrackingPct(card.Owner?.Creature?.Monster as Monsters.CharBossMonster, card) > 0)
                {
                    // ★ v0.2.953：「追踪」本回合还没上身 ⇒ 不能让意图节点自己算（它读不到那层 power），
                    //   必须走 `ViewDamage`（那里会把「对虚弱目标 ×1.5」提前补进去）。
                    intents.Add(totalHits > 1
                        ? new LiveMultiAttackIntent((targets, owner) =>
                        {
                            var victim = FirstPlayerTarget(targets) ?? owner;
                            return (Math.Max(0, ViewDamage(card, damage, victim)), totalHits);
                        }, damage)   // ★ v0.2.1254：牌面基础值给第三方读（DamageCalc）
                        : new LiveDelegateSingleAttackIntent((targets, owner) =>
                        {
                            var victim = FirstPlayerTarget(targets) ?? owner;
                            return ViewDamage(card, damage, victim);
                        }));
                }
                else intents.Add(totalHits > 1
                    ? new LiveMultiAttackIntent((targets, owner) =>
                    {
                        var victim = FirstPlayerTarget(targets) ?? owner;
                        int perHit = ViewDamage(card, damage, victim);
                        return (Math.Max(0, perHit), totalHits);
                    }, damage)   // ★ v0.2.1254：牌面基础值（第三方读 DamageCalc，见 LiveMultiAttackIntent）
                    : new LiveSingleAttackIntent(card, damage));
            }
        }

        int block = (int)Math.Round(Var(card, "Block", 0) + Var(card, "CalculatedBlock", 0));
        if (block > 0) intents.Add(new DefendIntent());

        // ── 群蛇形态（SerpentFormPower）──
        // 她已经带着（或本回合这张之后会打出来）群蛇形态 ⇒ 每打出一张牌，对**随机一名敌人**造成 4 点伤害
        // （`SerpentFormPower.AfterCardPlayed`：`Card.Owner == Owner.Player` → 随机取 `HittableEnemies` →
        //  `CreatureCmd.Damage(..., ValueProp.Unpowered, Owner)`）。
        // 用户 2026-10-26 要求：**每张牌下面都标一个「打 4」的攻势意图**（群蛇形态自己那张不标），
        // 并且「这个伤害不受力量虚弱等影响」⇒ 用 Raw 意图（不吃 Hook.ModifyDamage）显示原样数字。
        // ⚠ 这里**只画图**，不额外造成任何伤害：真实伤害仍由原版 power 结算（不会重复）。
        // ★ 2026-11-05（用户实测：回合开始时显示一下又没了）：出牌期每帧重算走的是**没有** planner 上下文的
        //   这条路径，所以这里自己再算一遍 —— 烟囱（本牌生成几张状态牌）与开信刀（本回合第 3/6/9 张技能牌）。
        // ★ v0.2.412（用户：「全息影像不应该标注打 5」，日志实证这 5 点会在几次重算之间
        //   从 HOLOGRAM 跳到 BOOST_AWAY、再跳到 DEFEND_DEFECT）：
        //   调用方（规划期 / 每帧重算）现在会在 `PlannedPlay` 里把这三个数**定死**并原样传来，
        //   这时**绝不能再**退回「从剩余计划里重新数第几张技能牌」——牌一打出去序号就整体前移，
        //   于是 5 会一直往后漂。只有真正没有计划上下文的调用（贪心 AI / 临时牌）才走这条兜底。
        if (!aoeFromCaller && smokeHits <= 0 && letterOpenerHit <= 0)
        {
            try
            {
                var syncBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                int times = Core.StatusBossMath.StatusCardsGenerated(card);
                if (times > 0)
                {
                    smokePerHit = Core.StatusBossMath.SmokestackDamage(syncBoss);
                    smokeHits = times;
                }
                int lo = Core.StatusBossMath.LetterOpenerDamage(syncBoss);
                if (lo > 0 && Core.StatusBossMath.IsSkill(card))
                {
                    // ★ v0.2.731（用户 2026-11-17：「状态机第二回合的防御有的时候会错误的显示 5 的攻势，
                    //   但它既没有触发开信刀也没有生成状态牌触发烟囱」）：
                    //   旧代码读不到计划里的序号时会**退回 `playsBeforeThisTurn`**（本回合已经排了几张牌），
                    //   而那个数在「重规划 / 牌已打出后 Plan 收缩」的时刻会把任意一张技能牌凑成第 3 张
                    //   ⇒ 给一张根本没触发开信刀的「防御」挂上 5 点攻势（所以是「有的时候」）。
                    //   现在 `CountSkillsBeforeInPlan` 找不到这张牌就返回 -1，这里**一律不猜**：
                    //   只有真的在计划里数得出序号、且正好是第 3 的倍数时才画。
                    int before = CountSkillsBeforeInPlan(syncBoss, card, -1);
                    if (before >= 0 && (before + 1) % Core.StatusBossMath.LetterOpenerSkillStep == 0)
                        letterOpenerHit = lo;
                }
            }
            catch { /* 忽略 */ }
        }
        // ★ 2026-11-05（用户）：**烟囱 / 开信刀的伤害要挂在触发它的那张牌底下**
        //   （像「激发球的牌」把球的伤害挂在牌下面那样），不再放进左侧独立意图列。
        //
        // ★ 2026-11-05（用户：「第一回合的强撑没有标 5*2」）：烟囱是**每生成一张状态牌打一次**
        //   （反编译 `SmokestackPower.AfterCardGeneratedForCombat` 就是这个语义）⇒ 生成几张就打几段。
        //   以前把「5 × 2 张」压成一个 10 点的单段意图，和实际挨的两下对不上；现在按段数画成「5×2」。
        if (smokePerHit > 0 && smokeHits > 0)
        {
            // ★ v0.2.812：附加行不吃原版管道 ⇒ 自己跑一遍「上限」阶段（无实体 = 1）
            int smokeShown = BossDamagePredictor.ExtraRowDamage(card, smokePerHit);
            // ★ v0.2.1417（用户 2026-12-19 重做）：烟囱这条是**无来源伤害** ⇒ 换成新意图「无来源攻势」
            //   （原版攻势图标 + 左下角「为你而死」徽章 + 红斜杠；名字仍是「攻势」，只有描述不同）。
            //   烟囱打全体 ⇒ aoe: true。
            intents.Add(Core.SourcelessAttack.Make(smokeShown, smokeHits, aoe: true));
            Logger.Log($"[CharBoss] 牌底下挂全体伤害：{entry} → {smokeShown}×{smokeHits} 点" +
                       $"（烟囱：本牌生成 {smokeHits} 张状态牌）");
        }
        if (letterOpenerHit > 0)
        {
            int letterShown = BossDamagePredictor.ExtraRowDamage(card, letterOpenerHit);
            // v0.2.1418：开信刀也是无来源伤害（打全体）⇒ 新意图
            intents.Add(Core.SourcelessAttack.Make(letterShown, 1, aoe: true));
            Logger.Log($"[CharBoss] 牌底下挂全体伤害：{entry} → {letterShown} 点（开信刀）");
        }
        // ★ 2026-11-15（用户：「群蛇形态的伤害怎么把这些卡原本的意图给替换掉了？群蛇形态给这些牌是
        //   **额外**添加一个伤害意图，不会替换卡牌原本的意图，而且应该排在这张牌自己的意图**后面**」）：
        //   根因就是下面的 `if (intents.Count == 0)` 兜底 —— 群蛇 / 开信刀 / 灰烬 / 黑洞 / 速行者
        //   这些「附加伤害行」都是在这之前就 `Add` 进来的，于是纯能力牌（死神形态 / 回响形态 /
        //   天人形态 / 创世之柱 / 非凡技艺 / 虚空形态…）的 `Count` 已经不是 0 ⇒ 自己那条「强化」
        //   兜底意图**永远补不上**，看起来就像被群蛇攻击替换掉了。
        //   现在把这些附加行当成「不算数」的：先按牌自己的意图补兜底，附加行照旧排在它后面。
        // ★ v0.2.685（用户 2026-11-16）：**灾厄骨的灾厄牌**额外画一条「等同于会施加的灾厄层数」的攻势意图。
        //   · 死亡使者 `DEATHBRINGER`（21/26，群体）⇒ 每个玩家都看得到；
        //   · 鞭打 `SCOURGE`（13/16，单体）⇒ 只有被她锁定的那位看到真实数字，其它人看 0；
        //   · 无处可逃 `NO_ESCAPE`（10/15 + 5 × floor(灾厄/阈值)，单体）⇒ 同上，并按用户口径
        //     把**本回合其它灾厄牌**会施加的层数也累计进去；
        //   · 荒疫打击 `BLIGHT_STRIKE`：灾厄 = 它实际造成的伤害（本来就吃力量/虚弱）⇒ 它自己那条
        //     攻势意图已经是这个数，再画一条会让薄荷尖塔把两条相加 ⇒ 跳过。
        //   除荒疫打击外都不吃力量/虚弱/易伤 ⇒ 用 `RawAttackIntent`（数字原样）。
        //   ⚠ 必须放在下面 `intents.Count == 0` 兜底**之前**，否则这三张技能牌会被补一条「强化」。
        //
        // ★ v0.2.728（用户 2026-11-17 给的**意图判定总表**）：
        //   > 「攻势：造成伤害**或施加灾厄**」
        //   ⇒ 不再点名那四张，改成**凡是会施加灾厄的牌**都画一条「攻势 = 灾厄层数」。
        //     这样「死神」（`DEATH`，塔罗愚第 7/14 回合那张 75 层灾厄、本身不造成伤害）也会被带上；
        //     以前它只画策略，玩家看不到 75 点灾厄。
        //   唯一例外仍然是**荒疫打击**：它的灾厄层数就等于它自己的伤害 ⇒ 它自己那条攻势已经是这个数。
        try
        {
            int doom = DoomIntentAmount(card, entry, target);
            bool doomIsOwnDamage = string.Equals(entry, "BLIGHT_STRIKE", StringComparison.Ordinal);
            if (doomIsOwnDamage)
            {
                if (DoomIntentLogs++ < 12)
                    Logger.Log("[CharBoss] 荒疫打击：灾厄层数就等于它自己的伤害 ⇒ 不额外画第二条攻势（否则薄荷尖塔会双算）");
            }
            else if (doom > 0)
            {
                bool groupDoom = entry == "DEATHBRINGER" || IsAoE(card);
                // v0.2.1418：施加灾厄的层数按无来源伤害显示 ⇒ 新意图（群体/单体按 groupDoom）
                if (!groupDoom && aimedElsewhere) intents.Add(Core.SourcelessAttack.Make(0, 1, aoe: false));
                else intents.Add(Core.SourcelessAttack.Make(doom, 1, aoe: groupDoom));
                if (DoomIntentLogs++ < 20)
                    Logger.Log($"[CharBoss] 灾厄牌 {entry}：会施加 {doom} 层灾厄 ⇒ 额外一条" +
                               $"{(groupDoom ? "群体" : "单体")}攻势意图 {doom}（不吃力量/虚弱/易伤）");
            }
        }
        catch { /* 纯预览 */ }

        // ── 碰撞连击（`WATCHER_BOWLING_BASH`）：段数 = **真人玩家数**（用户 2026-11-17）──
        //   反编译观者 A 版：伤害 7（升级 10），「对所有敌人各打一次」。她的「敌人」其实是玩家 ⇒
        //   用户口径：**只数真人玩家**，不算瓦皮 / 奥斯提 / 异鸟宝宝 / 佩尔的士兵这些召唤物
        //   （`BossLockOn.RealPlayers` 本来就只数真人）。
        if (string.Equals(entry, "WATCHER_BOWLING_BASH", StringComparison.Ordinal))
        {
            try
            {
                // ★ v0.2.758（用户 2026-11-18）：段数只数**存活**的真人玩家（死了的不算）。
                int players = 1;
                try
                {
                    var real = CharacterBosses.Core.BossLockOn.RealPlayers(card?.CombatState);
                    int alive = 0;
                    if (real != null)
                    {
                        foreach (var rp in real)
                        {
                            try { if (rp?.Creature != null && rp.Creature.IsAlive) alive++; } catch { /* 忽略 */ }
                        }
                    }
                    if (alive > 0) players = alive;
                }
                catch { players = 1; }

                int perHit = Math.Max(1, damage);
                int bashHits = Math.Max(1, players);
                intents.RemoveAll(i => i is SingleAttackIntent || i is RawAttackIntent || i is RawMultiAttackIntent);
                // ★ v0.2.750（用户实测：卡面 11 点、预览却显示 10）：
                //   以前这里发的是 **Raw** 意图 ⇒ 用的是牌面基础值（升级后 10），
                //   完全没过原版伤害管道，于是**力量（手里剑每 3 张攻击 +1）/ 虚弱 / 易伤**全丢了。
                //   现在改成 `LiveMultiAttackIntent`：渲染那一刻按「看她这位玩家」跑一遍
                //   `BossDamagePredictor.FinalDamage`（和普通攻击牌同一条路径），段数仍是真人玩家数。
                intents.Add(new LiveMultiAttackIntent((targets, owner) =>
                {
                    var victim = FirstPlayerTarget(targets) ?? owner;
                    int live = ViewDamage(card, perHit, victim);
                    return (Math.Max(0, live), bashHits);
                }));
                Logger.Log($"[CharBoss] 碰撞连击：段数按真人玩家数 {players} ⇒ 牌面 {perHit}×{bashHits}（召唤物不算；数字按力量/虚弱/易伤实时算）");
            }
            catch { /* 纯预览，失败就保留原来的意图 */ }
        }

        if (intents.Count == 0)
        {
            intents.Add(card.Type switch
            {
                CardType.Attack => new SingleAttackIntent(Math.Max(1, damage)),
                _ => new BuffIntent(),
            });
        }

        if (serpentDamage > 0)
        {
            // ⚠ 多人：群蛇形态虽然写的是「随机一名敌人」，但在「跟踪锁定」下**随机攻击也只会打被锁定的那位**
            //   （`LOCK_ON_POWER.description`：「{Boss}的单体攻击、随机攻击和充能球只会攻击你」）。
            //   以前这里只看**这张牌自己的目标**（群蛇形态是 Power，target 为 null）⇒ 判定成「打得到本地玩家」，
            //   于是**每个玩家的手牌栏都显示自己会挨这一下**，看起来像群攻（用户 2026-10-27 反馈）。
            //   现在改成按「她锁的是不是本地玩家」判断：非锁定玩家显示 0，和单体攻击同一套规则。
            bool serpentElsewhere = serpentDamage > 0 && RandomAimIsElsewhere(card);
            int serpent = serpentElsewhere ? 0 : BossDamagePredictor.ExtraRowDamage(card, serpentDamage);
            // 被打两遍的牌会让群蛇形态**也触发两次** ⇒ 画成「4×2」
            // v0.2.1418：群蛇形态是**单体**的无来源伤害（只打她锁定的那位）⇒ 新意图，aoe: false
            intents.Add(Core.SourcelessAttack.Make(serpent, plays, aoe: false));
            if (serpentElsewhere)
            {
                Logger.Log($"[CharBoss] 群蛇形态：{entry} 的「打 {serpentDamage}」是随机攻击，她锁的不是本地玩家 → 对本地显示 0");
            }
        }

        // 卡戎之灰（CharonsAshes）：**每消耗一张牌 → 对所有敌人造成 3 点伤害**。
        // 烙印 / 坚毅 打出时会「消耗 1 张牌」⇒ 在它们下面补一条「群攻 3」的攻势意图
        //（用户 2026-10-23 要求）。伤害是 `ValueProp.Unpowered`（不吃力量）⇒ 用 Raw 意图显示原样数字。
        //
        // ★ v0.2.1012（用户 2026-11-30）：「进阶 9 以上时，会消耗牌的牌（添柴）和消耗牌底下
        //   没有写 3 点卡戎之灰的群伤；袖里乾坤也应该额外有 3×3（小刀是消耗牌）」。
        //   ⇒ 以前只认「烙印 / 坚毅 各消耗 1 张」，现在按**这一次出牌到底会消耗几张牌**算总群伤：
        //     自己带「消耗」关键字的牌（小刀 / 灰烬打击…）= 1；
        //     腐化（`CorruptionPower`）在场时的技能牌 = 1（反编译：技能打进 `PileType.Exhaust`）；
        //     烙印 / 坚毅 = 额外 1 张手牌；
        //     添柴 = 剧本点名要烧的那几张（`ScriptCard.ExhaustWith`）；
        //     袖里乾坤 = 3 把小刀各消耗一次。
        int exhausts = ExhaustCountOfThisPlay(card);
        if (exhausts > 0)
        {
            // 卡戎之灰：每张消耗 → 对所有敌人 3 点（Raw 意图：原样数字，不吃力量/易伤）
            int ashesPerHit = RelicDamagePerHit(card, "CHARONS_ASHES", 3);
            if (ashesPerHit > 0)
            {
                int ashesTotal = ashesPerHit * exhausts;
                // v0.2.1418：卡戎之灰是无来源群伤 ⇒ 新意图
                intents.Add(Core.SourcelessAttack.Make(BossDamagePredictor.ExtraRowDamage(card, ashesTotal), 1, aoe: true));
                Logger.Log($"[CharBoss] 卡戎之灰意图：{SafeEntry(card)} 这一次会消耗 {exhausts} 张牌" +
                           $" ⇒ 群伤 {ashesTotal}（{ashesPerHit}×{exhausts}）");
            }

            // ★ v0.2.1016（用户 2026-11-30：「遗忘之魂的伤害应该像卡戎之灰那样显示在会烧牌的牌的下方」）：
            //   遗忘之魂 = 每张消耗 → 单体 `Damage`（原版 1 点、Unpowered）。
            //   ★★ v0.2.1076（用户 2026-12-03：「添柴战的遗忘之魂多人时好像是随机打的」）：
            //     原版是 `Rng.CombatTargets.NextItem(HittableEnemies)` 随机一名，但本模组对
            //     「Boss 的随机敌人效果」一律收窄成她锁定的那位（见
            //     `BossRelicHookBridge.RunForgottenSoulAsync` 的注释）⇒ 现在目标是**确定的**，
            //     这条意图（一张消耗 N 张牌 ⇒ N 点 Raw 伤害）与真实承伤对得上。
            int soulPerHit = RelicDamagePerHit(card, "FORGOTTEN_SOUL", 1);
            if (soulPerHit > 0)
            {
                int soulTotal = soulPerHit * exhausts;
                // v0.2.1418：遗忘之魂是**单体**无来源伤害（打她锁定的那位）⇒ 新意图
                intents.Add(Core.SourcelessAttack.Make(BossDamagePredictor.ExtraRowDamage(card, soulTotal), 1, aoe: false));
                Logger.Log($"[CharBoss] 遗忘之魂意图：{SafeEntry(card)} 这一次会消耗 {exhausts} 张牌" +
                           $" ⇒ 单体 {soulTotal}（{soulPerHit}×{exhausts}，打她锁定的那位）");
            }
        }

        // ── 「黑洞」（BlackHolePower）──
        // 用户 2026-10-28：跟群蛇形态一样，**凡是会花/得辉星的牌**下面都画一条黑洞的群伤意图。
        // 反编译：`BlackHolePower` 每次「花费或获得辉星」都对 `HittableEnemies` 造成 `Amount` 点
        // `Unpowered` 伤害 ⇒ 不吃力量/虚弱，用 Raw 意图显示原样数字。
        int blackHole = BlackHoleDamageOf(card);
        // v0.2.1418：黑洞是无来源群伤 ⇒ 新意图
        if (blackHole > 0) intents.Add(Core.SourcelessAttack.Make(BossDamagePredictor.ExtraRowDamage(card, blackHole), 1, aoe: true));

        // ── 速行者（`SpeedsterPower`）：每抽 1 张牌 → 对所有敌人造成 `Amount` 点伤害 ──
        // 用户 2026-10-26（一层「奇巧猎」）：「给所有抽牌卡加上抽牌数 × 2 的群伤（速行者的伤害），
        // 不要和原版的重复计算」。
        // ⚠ **只画意图，绝不自己造成伤害**：真实伤害由原版 `SpeedsterPower.AfterCardDrawn` 结算
        // （反编译：`!fromHandDraw && card.Owner == Owner && 当前阵营是她这一侧` →
        //  `CreatureCmd.Damage(HittableEnemies, Amount, Unpowered, Owner)`）。她这回合真的会抽牌
        //  （见 `BossDefinition.KeepsScriptedHandByAct`：抽牌照常、只把抽到的牌放回牌堆顶）。
        // 数值是 `Unpowered`（不吃力量/虚弱）⇒ 用 Raw 意图原样显示。
        int drawCount = DrawCountOf(card);
        // ★ v0.2.504（用户 2026-11-08：「逃脱计划、投掷匕首下面没有标速行者的二点伤害」）：
        //   这两张的抽牌写在 OnPlay 里、牌面没有 Cards 变量 ⇒ `DrawCountOf` 读不到。
        //   它们确实各抽 1 张（真实伤害由原版 SpeedsterPower 结算），这里补齐显示。
        if (drawCount == 0 && (entry == "ESCAPE_PLAN" || entry == "DAGGER_THROW")) drawCount = 1;
        if (drawCount > 0)
        {
            int perDraw = SpeedsterAmountOf(card);
            if (perDraw > 0)
            {
                // v0.2.1418：速行者是无来源群伤（每抽 1 张打一次全体）⇒ 新意图
                intents.Add(Core.SourcelessAttack.Make(BossDamagePredictor.ExtraRowDamage(card, perDraw), drawCount, aoe: true));
                Logger.Log($"[CharBoss] 速行者：{entry} 会抽 {drawCount} 张 → 补 {perDraw}×{drawCount} 的群伤意图" +
                           "（真实伤害由原版 SpeedsterPower 结算，这里只是显示）");
            }
        }

        // 「生成刀」的那张牌：它自己不打伤害，但生成的刀当回合就会打出去
        // → 在它下面补一条「小刀 ×N」的攻势意图（用户要求：先制打击 = 「3」+「4*2」）。
        // 小刀是攻击牌，所以也吃 <paramref name="pendingRise"/> 那点成长（力量还没到手的部分）。
        // ⚠ 只有 **N > 1** 才用多段意图：N == 1 时是一个单段攻击，应显示「4」而不是「4×1」
        //（用户实测：斗篷与匕首降级后只给 1 把刀，意图却成了 4×1）。
        // ★ v0.2.521：钢铁风暴（StormOfSteel）的小刀数量是**丢掉几张就生成几把**，牌面上没有变量
        //   ⇒ 由调用方（剧本规划器）按本回合被丢弃的张数传进来。
        int shivs = shivOverride > 0 ? shivOverride : ShivsFrom(card);
        // 小刀默认只打「锁定她的那位玩家」→ 打别人时对本地玩家显示 0；
        // 但**打出「刀扇」之后小刀改成全体攻击**（`FanOfKnivesPower`）⇒ 那时人人都该看到真实伤害。
        bool shivAimedElsewhere = aimedElsewhere && !ShivsHitAll(card);
        if (shivs > 0 && shivAimedElsewhere)
        {
            // 小刀也是朝「锁定她的那位玩家」扔的 → 打的是别人时同样显示 0
            intents.Add(new RawAttackIntent(0));
        }
        else if (shivs > 0)
        {
            // ★ v0.2.366（用户 2026-11-04 截图：玩家身上明明有易伤，刀刃之舞还是显示 4×3）：
            //   真正的根因不是「算错了」，而是**算的时间点**：
            //     · 冲刺这种普通攻击走 `LiveSingleAttackIntent` ⇒ **每帧渲染时重算** ⇒ 玩家后来上的易伤算得进去（显示 15 = 10×1.5）；
            //     · 小刀这条用的 `AttackIntent.Raw` / `RawMultiAttackIntent` 是**常数**，数值在
            //       **规划那一刻**就定死了（日志实证 `小刀预览: 牌面 4 → 4（目标易伤=0）`，那时玩家还没易伤）
            //       ⇒ 之后玩家再上易伤，这条永远是 4。
            //   现在改成 `LiveMultiAttackIntent`：**渲染时**才调 `ShivDamagePerHit`，
            //   于是易伤/力量/虚弱/幻影之刃全都跟普通攻击牌同一时刻取到。
            var shivBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            // ★ v0.2.1510：`pendingRise` 可为负（意图状态机图的跨回合力量账）
            int rise = pendingRise;
            // ★ v0.2.375（用户 2026-11-04：「这回合这两把小刀的实际伤害是 18 和 9」）：
            //   18 / 9 = (6+3+9) / (6+3) —— 小刀基础伤害是 **6**，不是 4！
            //   因为「**隐秘匕首+**」升级时会对它生成的每把小刀执行 `CardCmd.Upgrade(current)`
            //   （反编译 `HiddenDaggers.OnPlay`：`if (hiddenDaggers.IsUpgraded) CardCmd.Upgrade(current);`），
            //   而 `Shiv` 是 4 点、升级 +2 ⇒ 6 点。以前这里把 `ShivBaseDamage = 4` 写死 ⇒ 升级版少算 2 点/刀。
            int shivBase = ShivBaseDamage + (GeneratesUpgradedShivs(card) ? 2 : 0);
            // ★ v0.2.1101（用户 2026-12-05：「恐惧模式刀猎开精准那回合刀的伤害预览没有计算精准，
            //   导致每把刀都少算了 6」）：
            //   精准（`Accuracy`）是**能力牌**，`AccuracyPower.ModifyDamageAdditive` 的条件是
            //   `dealer == Owner && props.IsPoweredAttack() && cardSource.Tags.Contains(Shiv)`
            //   ⇒ power 一上身，这条管道（我们把真的 Shiv 卡实例交给 `ShivDamagePerHit`）自己会算进去；
            //   但「她本回合才打出精准」的那一回合，规划期 / 它结算之前的重算里 power 还没上身
            //   ⇒ 每把小刀少 N（恐惧模式剧本第 4 回合是**精准+** = 6 点）。
            //   `BladesGrowth` 会按幻影之刃同一套口径把「本回合还没打出去的精准」算成 pending 传进来，
            //   打出之后 pending 归零（power 已上身）⇒ 不会双计。加在 `shivBase` 上 ⇒ 下面的
            //   `ShivDamagePerHit` / `CleanShivDamage`（含「第一把」那条）全都自动带上。
            if (pendingAccuracy > 0) shivBase += pendingAccuracy;
            // 幻影之刃（shivBonus > 0）：每回合**第一把**小刀 +N（见 PhantomShivs）；
            // 拆成「第一把」+「其余 N-1 把」两条，不能整排画成「(4+9)×N」（用户 2026-10-28 的口径）。
            // ⚠ 剩下只有 1 把时也必须是单段（否则「隐秘匕首」2 把刀会显示成 16、7×1）。
            //
            // ★ v0.2.374（用户 2026-11-04 截图：刀贼第 4 回合「隐秘匕首+」显示 **`7` 和 `0`**）：
            //   之前用 `shivBonusBakedIn ? -shivBonus : 0` 去「扣回」原版多给的那 9 点，
            //   可 `shivBonusBakedIn`（= `phantomOnHer`）在**幻影之刃还只在手里**时就已经是 true 了，
            //   而那时 `ShivDamagePerHit` 根本没拿到 +9（power 还没上身）⇒ 7 − 9 → 夹成 **0**。
            //   现在改成「先归一、再加一次」：
            //     · `phantomReal` = **真正挂在她身上**的幻影层数（`PhantomShivs.AmountOf`）；
            //     · 把它从 `ShivDamagePerHit` 里减回去，得到**不含幻影**的干净每刀伤害；
            //     · 第一把 +`shivBonus`，其余原样（幻影只加一次，绝不会出现负数）。
            //   `Patches/PhantomBladesFirstShivPatch` 本来也只让第一把吃这 N 点，
            //   所以这里不再需要任何「扣回」逻辑。
            //
            // ★★ v0.2.533（玩家 2026-11-09：「刀扇那回合触发袖里乾坤 ⇒ 刀扇显示 17×4，
            //   把幻影之刃算到每一刀上了；第 7 回合刀刃交响曲显示 20×2（7 力量 + 9 幻影），
            //   应该是 20 和 11」）：
            //   **幻影之刃已经挂在她身上**时（`phantomReal > 0`），`ShivDamagePerHit` 走的是
            //   原版 `PhantomBladesPower.ModifyDamageAdditive` ⇒ **每一刀都 +N**；
            //   而 `shivBonus`（= `BladesGrowth` 算出来的 `phantomHere`）只在「幻影之刃还只在手里」时才 > 0
            //   ⇒ 上一版一旦 power 已经上身就掉进下面那个「不分段」的分支 ⇒ 整排都带 +9。
            //   现在统一：`首刀加成 = max(shivBonus, 真正挂着的层数)`，只要它 > 0 就一律
            //   「第一刀 +N、其余用干净伤害」，不管 power 是已经在身上还是还在手里。
            int phantomNow = 0;
            try { phantomNow = Math.Max(0, Core.PhantomShivs.AmountOf(shivBoss)); }
            catch { phantomNow = 0; }
            int firstShivBonus = Math.Max(shivBonus, phantomNow);

            if (firstShivBonus > 0)
            {
                int phantomBonus = firstShivBonus;
                // 第一把：**单段**（段数 1 不能画成「×1」）
                intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                {
                    // 受害者只认真人玩家（见 ResolvePreviewVictim 的注释）
                    Creature? victim = ResolvePreviewVictim(shivBoss, targets, card);
                    int per = CleanShivDamage(shivBoss, rise, victim, shivBase);
                    return Math.Max(0, per + phantomBonus);
                }));
                if (shivs > 1)
                {
                    int rest = shivs - 1;
                    // ★ v0.2.373：剩下只有 **1 把**刀时必须画成**单段**（`7`），不能画成「7×1」。
                    if (rest > 1)
                    {
                        intents.Add(new LiveMultiAttackIntent((targets, _) =>
                        {
                            Creature? victim = ResolvePreviewVictim(shivBoss, targets, card);
                            return (CleanShivDamage(shivBoss, rise, victim, shivBase), rest);
                        }));
                    }
                    else
                    {
                        intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                        {
                            Creature? victim = ResolvePreviewVictim(shivBoss, targets, card);
                            return CleanShivDamage(shivBoss, rise, victim, shivBase);
                        }));
                    }
                }
            }
            else if (shivs > 1)
            {
                int count = shivs;
                intents.Add(new LiveMultiAttackIntent((targets, _) =>
                {
                    // 受害者只认真人玩家（见 ResolvePreviewVictim 的注释）
                    Creature? victim = ResolvePreviewVictim(shivBoss, targets, card);
                    // ★ v0.2.525（用户 2026-11-09：「隐秘匕首和钢铁风暴还是一个都没有修好，预览仍是 4×2」）：
                    //   这里**漏传了 `shivBase`**（默认值 = 未升级的 4）⇒ 升级版的生成者
                    //   （隐秘匕首+ / 钢铁风暴+ 会给升级小刀，6 点）照样画成 4。
                    //   `shivBase` 在函数上面已经算好了（`ShivBaseDamage + (GeneratesUpgradedShivs ? 2 : 0)`），
                    //   只有「幻影之刃」那一支用到了它 —— 这条与下面那条是同一处遗漏。
                    return (ShivDamagePerHit(shivBoss, rise, victim, shivBase), count);
                }));
            }
            else
            {
                intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                {
                    // 受害者只认真人玩家（见 ResolvePreviewVictim 的注释）
                    Creature? victim = ResolvePreviewVictim(shivBoss, targets, card);
                    return ShivDamagePerHit(shivBoss, rise, victim, shivBase);   // ★ v0.2.525：同上，别漏 shivBase
                }));
            }
        }

        // 多人换牌 A3（斗篷与匕首 → 刀刃交响曲）：每只 Boss（**包括她自己**）各拿 n 把刀，
        // 当场朝「自己跟踪锁定的那位玩家」扔出去（用户 2026-10-22 订正：刀猎自己也要拿到刀，
        // 原版这张牌给的就是「每个队友（含自己）」）。
        // 意图必须提前显示 ⇒ 这里按**各自的**力量算，用 Raw 意图（不吃施法者也就是这个意图节点的加成）。
        if (entry == "BLADE_SYMPHONY")
        {
            int each = (int)Math.Round(Var(card, "Cards", 0));
            if (each > 0)
            {
                foreach (var mate in VolleyBossesOf(card))
                {
                    int mateRise = Math.Max(0, PendingRise(mate.Creature));
                    // 扔刀的目标是**各自的锁定者** —— 如果那不是本地玩家，就对本地玩家显示 0。
                    // ★ v0.2.533：但**刀扇**激活时小刀是群攻（`FanOfKnivesPower`），打到每个人 ⇒ 不能清零
                    //   （与单卡那条 `shivAimedElsewhere = aimedElsewhere && !ShivsHitAll(card)` 同一规矩）。
                    bool mateAimsElsewhere = !ShivsHitAll(card)
                                             && AimsElsewhere(Core.BossLockOn.TargetFor(mate)?.Creature);
                    // 每把刀的伤害同样过一遍伤害管道（含她自己那份「一心化万」的 0 费攻击增伤、
                    // 力量与待到手的成长），与打出时一致 —— 见 ShivDamagePerHit 的注释。
                    // ★ v0.2.366：这里也必须用**渲染时重算**的动态意图（`Raw*` 是算死的常数 ⇒
                    //   玩家事后上的易伤/虚弱不会反映出来）。
                    if (mateAimsElsewhere)
                    {
                        intents.Add(new RawAttackIntent(0));
                        Logger.Log($"[CharBoss] 刀刃交响曲意图：{mate.Id.Entry} 的小刀打的是别人 ⇒ 对本地玩家显示 0");
                        continue;
                    }
                    var mated = mate;
                    int matesRise = mateRise;
                    int mateShivBase = ShivBaseDamage + (GeneratesUpgradedShivs(card) ? 2 : 0);
                    // ★★ v0.2.533：与单卡那条同一个规矩 —— **只有每回合第一把刀**吃幻影之刃的 +N。
                    //   以前这里对每一把都走 `ShivDamagePerHit`（power 一上身就是「每把都 +9」），
                    //   于是「斗篷与匕首+/刀刃交响曲」画成 `20×2`，正确应是 `20` 和 `11`。
                    int matePhantom = 0;
                    try { matePhantom = Math.Max(0, Core.PhantomShivs.AmountOf(mated)); }
                    catch { matePhantom = 0; }
                    if (matePhantom > 0)
                    {
                        int phantomHere = matePhantom;
                        intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                        {
                            Creature? victim = ResolvePreviewVictim(mated, targets, card);
                            return Math.Max(0, CleanShivDamage(mated, matesRise, victim, mateShivBase) + phantomHere);
                        }));
                        if (each > 1)
                        {
                            int restCount = each - 1;
                            if (restCount > 1)
                            {
                                intents.Add(new LiveMultiAttackIntent((targets, _) =>
                                {
                                    Creature? victim = ResolvePreviewVictim(mated, targets, card);
                                    return (CleanShivDamage(mated, matesRise, victim, mateShivBase), restCount);
                                }));
                            }
                            else
                            {
                                intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                                {
                                    Creature? victim = ResolvePreviewVictim(mated, targets, card);
                                    return CleanShivDamage(mated, matesRise, victim, mateShivBase);
                                }));
                            }
                        }
                    }
                    else if (each > 1)
                    {
                        intents.Add(new LiveMultiAttackIntent((targets, _) =>
                        {
                            // 受害者只认真人玩家（见 ResolvePreviewVictim 的注释）
                            Creature? victim = ResolvePreviewVictim(mated, targets, card);
                            return (ShivDamagePerHit(mated, matesRise, victim, mateShivBase), each);
                        }));
                    }
                    else
                    {
                        intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                        {
                            // 受害者只认真人玩家（见 ResolvePreviewVictim 的注释）
                            Creature? victim = ResolvePreviewVictim(mated, targets, card);
                            return ShivDamagePerHit(mated, matesRise, victim, mateShivBase);
                        }));
                    }
                    Logger.Log($"[CharBoss] 刀刃交响曲意图：{mate.Id.Entry} 打 {each} 把小刀（伤害每帧重算）");
                }
            }
        }

        var (hasDebuff, hasBuff, hasSacrifice, hasTemptation) = ClassifyPowers(card);
        // 「疯狂科学」只要「守势 + 强化」两条：牺牲意图也去掉（它是三套模板的混合体，
        // 数据上会带上「失去力量」这类减益变量，画出来就是用户看到的那个多余的下箭头）。
        if (madScience) hasSacrifice = false;

        // ── 「塞状态牌」的两种意图（用户 2026-11-17 的意图判定总表）──
        //   策略（紫灰卡牌）`StatusIntent(数量)` = 给**玩家**塞状态牌；
        //   牺牲（蓝色向下）            = 给**自己**塞状态牌。
        //   具体到四只 Boss（用户逐条点名）：
        //     · 状态机（`DEFECT_STATUS`，特殊效果「同步」`BossSyncPower`）：她生成状态牌时会**复制一份丢进
        //       每位真人玩家的弃牌堆** ⇒ 紫灰 + 牺牲 两个都画。数量：强撑 2 张，其余 1 张。
        //     · 碎屑储（一层 `REGENT_BOSS`）的「碰撞轨迹」：反编译生成的是 `Debris`，
        //       而我们的 `CometDebrisPatch` 会把碎屑**搬进被锁定玩家的抽牌堆**（她自己不留）
        //       ⇒ 只画紫灰（+ 它自己那条攻势），**不画牺牲**。
        //     · 仆从储（`REGENT_MINION`）的「碰撞轨迹」⇒ 攻势 + 牺牲（它自己留着）。
        //     · 能力机（`DEFECT_ABILITY`）的「高速脱离」⇒ 守势 + 牺牲。
        //   ⇒ 统一实现：会生成状态牌 ⇒ 至少「牺牲」；如果这名 Boss 有「同步」（或用的是碎屑储那套
        //     「碎屑改判给玩家」的特殊效果）⇒ 再加一条紫灰。
        int statusCards = 0;
        try { statusCards = Core.StatusBossMath.StatusCardsGenerated(card); } catch { statusCards = 0; }
        bool statusGoesToPlayer = false;
        if (statusCards > 0)
        {
            try
            {
                var statusBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                bool sync = statusBoss?.Creature?.GetPower<Powers.BossSyncPower>() != null;
                string key = statusBoss?.Def?.Key ?? string.Empty;
                // 碎屑储（一层储君第一套设计）：碎屑生成后由 CometDebrisPatch 搬到玩家的抽牌堆
                bool debrisRegent = string.Equals(key, "REGENT_BOSS", StringComparison.Ordinal)
                                    && string.Equals(entry, "COLLISION_COURSE", StringComparison.Ordinal);
                statusGoesToPlayer = sync || debrisRegent;
                if (!debrisRegent) hasSacrifice = true;      // 她自己留一份 ⇒ 牺牲
            }
            catch { hasSacrifice = true; }
            if (statusGoesToPlayer)
            {
                int count = Math.Max(1, statusCards);
                intents.Add(new StatusIntent(count));
                Logger.Log($"[CharBoss] 塞状态牌意图：{entry} ⇒ 紫灰「{count} 张」" +
                           "（同步会把复制品塞进玩家弃牌堆 / 碎屑改判给玩家）");
            }
        }

        // ── ★★ v0.2.1483（用户 2026-12-19）：新意图「**这个敌人将会给你 X 张牌**」──
        //   属于「策略 / 塞牌」那一类（继承原版 `StatusIntent` ⇒ 左下角照样显示张数），
        //   但塞给玩家的**不是状态牌** ⇒ 图标换成**去掉紫焰的白卡**、文案换成那一句。
        //   三处来源（详见 `Core/GiveCardsMath.cs`）：华丽猎·华丽收场（3 张小刀）、
        //   愤怒战·愤怒（群情激奋 ⇒ 1 张愤怒）、嘉豪忍印出来的牌（I SEE YOU ⇒ 每张 1 份）。
        int giveCards = 0;
        try
        {
            var giveBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            giveCards = Core.GiveCardsMath.GivenToPlayers(card, giveBoss);
        }
        catch { giveCards = 0; }
        if (giveCards > 0)
        {
            intents.Add(new GiveCardsIntent(giveCards));
            // 诊断节流：这一行每帧都会被问到（手牌栏每帧重算意图），同一条只打一次
            if (_giveCardsLogged.Add(entry + "|" + giveCards))
                Logger.Log($"[CharBoss] 「给牌」意图：{entry} ⇒ 白卡「{giveCards} 张」" +
                           "（这个敌人将会给你 X 张牌）");
        }

        // ★ v0.2.718：观者「姿态牌」的意图（强化 / 牺牲 / 策略）不再在这里改标志位 ——
        //   前面这些分支和别处都会顺手加意图，改标志位压不住（实测第 8 回合义愤填膺仍出双箭头）。
        //   统一放到函数末尾的 `ApplyWatcherStanceIntents` 按**意图列表**做增删。
        // ★ v0.2.701：Ω观点穴的「策略」我们已经自己加过了（B 版点穴带 `PowerVar<MarkPower>`，
        //   通用分类也会补一条 ⇒ 屏幕上出现两个红箭头）。这里只是不重复加，见上面那段注释。
        if (hasDebuff && !suppressGenericDebuff) intents.Add(new DebuffIntent(false));
        if (hasSacrifice) intents.Add(new SacrificeIntent());   // 付出代价换强力效果（蓝色向下箭头）
        // ★ 2026-11-13（用户新增）：**诱惑** = 以给你正面效果为代价换强力效果（策略图标上下翻转）
        if (hasTemptation) intents.Add(new TemptationIntent());
#if STS2_111
        // ★ 2026-11-13（用户新增）：**审判** = 立刻使你死亡（灾厄图标）。
        //   只在**看意图的这位玩家**真的满足秒杀条件（血量 ≤ 判定的 30 / 40）时才出现。
        if (JudgmentApplies(card, target)) intents.Add(new JudgmentIntent());
#endif

        // ★ 2026-11-10（用户「血肉骨」需求）：「要在会给予负面效果的牌的意图中加上血肉戏法的 9 点伤害」。
        //   「血肉戏法」（`SleightOfFleshPower`）是她身上那层能力：她**每给目标上一个负面**就对那个目标
        //   造成 `Amount` 点**无来源伤害**（反编译是 `ValueProp.Unpowered`）⇒ 意图必须补上这一笔，
        //   否则玩家会少算 9 点。用 Raw 意图：无来源伤害不吃她的力量、也不吃目标的易伤。
        //   ⚠ 数值可能要等这张牌**先打出「血肉戏法」**才上身 ⇒ `FleshBone.SleightPerHit` 会去 Plan 里
        //     找排在这张之前的「血肉戏法」卡面值（规划期也能算对）。
        if (hasDebuff)
        {
            try
            {
                var sleightBoss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                int sleight = Core.FleshBone.SleightPerHit(sleightBoss, card);

                // ★ 2026-11-12（用户）：「血肉骨所有的血肉戏法伤害似乎都被错误的显示成群体伤害，
                //   但实际上血肉戏法本身是单体的」—— 以前这里是无条件 `new RawAttackIntent(sleight)`，
                //   于是**每个玩家的手牌栏都显示自己会挨这一笔**，看起来就像群攻。
                //   真实语义（反编译 `SleightOfFleshPower.AfterPowerAmountChanged`）：
                //   她**每给某个目标上一个负面**就只打**那个目标** ⇒ 单体，目标就是被这只 Boss 锁定的玩家。
                //   ⇒ 现在按「看意图的人是不是被锁的那位」逐帧判断：
                //     · 单体牌（大多数）：只有被锁定的玩家看得到；
                //     · 群体减益牌（对全体上负面，如闪电霹雳）：每个玩家都会挨 ⇒ 都显示；
                //     · 苦难（MISERY）**不在这里**处理 —— 它要把这一笔并进牌面伤害里（见上面那个分支）。
                bool isMisery = string.Equals(entry, "MISERY", StringComparison.Ordinal);
                if (sleight > 0 && !isMisery)
                {
                    int perDebuff = sleight;
                    // ★ 2026-11-12（用户订正）：「命运同担是给敌人上一次给自己上一次，血肉戏法只在给**敌人**
                    //   上 debuff 的时候触发，所以也应该只触发一次」。
                    //   所以这里只数**上给敌人的**负面类型（`DebuffPowerTypes` 会跳过 `TargetType.Self` 的牌、
                    //   并且按类型去重）；反编译核过 `SharedFate.CanonicalVars`：
                    //   `EnemyStrengthLoss` / `PlayerStrengthLoss` 两个都是**普通 DynamicVar**（不是
                    //   `PowerVar<>`）⇒ 本来就不会被数进来，只按「一次触发」算。
                    //   我们卡组里施加减益的牌基本都只上 1 种类型 ⇒ 恒为 1 次；
                    //   真有「一张牌给敌人上两种不同负面」的牌才会是 2 次（原版 `AfterPowerAmountChanged`
                    //   确实是每施加一次算一次）。
                    int kindsOfCard = Math.Max(1, Core.FleshBone.DebuffPowerTypes(card).Count);
                    bool aoeCard = IsAoE(card);
                    intents.Add(new LiveDelegateSingleAttackIntent((targets, _) =>
                    {
                        try
                        {
                            var viewer = FirstPlayerTarget(targets);
                            if (viewer == null) return 0;

                            if (!aoeCard)
                            {
                                var lockedCreature = Core.BossLockOn.TargetFor(sleightBoss!)?.Creature;
                                bool viewerIsLocked = lockedCreature != null && ReferenceEquals(viewer, lockedCreature);
                                if (!viewerIsLocked) return 0;      // 单体：别的玩家看不到这一笔
                            }
                            return perDebuff * kindsOfCard;
                        }
                        catch { return 0; }
                    }));
                    Logger.Log($"[CharBoss] 血肉戏法意图：{entry}（{(aoeCard ? "群攻" : "单体")}）" +
                               $"⇒ 目标挨 {kindsOfCard} 种负面 × {perDebuff}（只对会被打到的人显示）");
                }
            }
            catch { /* 算不出来就不加 */ }
        }

        // 抽牌 / 回能量 / 回星 / 治疗 这类「对自己有利」的效果算强化
        // （小刀牌的 <c>Cards</c> 变量是"塞几把刀"，不是抽牌 → 排除，否则会多一个抽牌意图）
        // 「疯狂科学」恒定要一条强化（Chaos rider = 往手里塞一张牌、还能免费打出）。
        bool selfBenefit = madScience || (!NoBuffIntentCards.Contains(entry) &&
                           ((Var(card, "Cards", 0) > 0 && ShivsFrom(card) == 0) || Var(card, "Energy", 0) > 0
                           || Var(card, "Stars", 0) > 0 || Var(card, "Heal", 0) > 0
                           || Var(card, "MaxHp", 0) > 0 || hasBuff
                           || BuffVarCards.Contains(entry)));
        // ★ v0.2.729（用户 2026-11-17）：「把捞牌、烧牌、返顶也算到强化。牌太多了，你看看能不能自动识别？」
        //   ⇒ 牌面变量读不出来的行为（抽牌 / 印牌 / 捞牌 / 返顶 / 烧牌 / 变牌 / 进入姿态）交给
        //     `CardBehaviorScan` 直接扫这句 `OnPlay` 的 IL（详见那个类的注释）。
        //   ⚠ 这张牌如果是「给自己塞状态牌」的（`statusCards > 0`），它那些 CreateCard/Add(→手牌) 是**牺牲**
        //     而不是强化（用户：「给自己塞牌 = 牺牲」）⇒ 把这两条理由剔除，别重复算。
        if (!selfBenefit && !NoBuffIntentCards.Contains(entry))
        {
            try
            {
                var reasons = Core.CardBehaviorScan.ReasonsOf(card);
                foreach (var r in reasons)
                {
                    if (statusCards > 0 && (r == "印牌" || r == "捞牌")) continue;
                    selfBenefit = true;
                    break;
                }
            }
            catch { /* 扫不出来就当没有 */ }
        }
        if (selfBenefit) intents.Add(new BuffIntent());

        // ★ 2026-11-15（用户：「你这 1 张牌 2 个强化图标是何意味？」）：
        //   上面为了「附加伤害行不吃掉牌自己的意图」先补了一条兜底强化，这里 `selfBenefit`
        //   又补一条 ⇒ 被遗忘的仪式 / 鬼火这类牌出现两个蓝色上箭头。
        //   现在只保留**一条**强化意图（位置不变，仍在附加伤害行之前）。
        DedupeBuffIntent(intents);

        // ★ 苦难（MISERY）的那一笔血肉戏法**已经并进牌面伤害意图**了
        //   （见上面 `MiserySleightPerHit(card) is int miseryPer` 那个分支）——
        //   用户 2026-11-12 要求显示成「苦难基础伤害 + 被锁玩家负面种类数 × 9」这一个数，
        //   所以这里不再额外挂一行。

        if (intents.Count == 0)
        {
            // 什么都没认出来：技能牌默认偏「对自己有利」（如「变化一张手牌」），攻击牌给个攻势兜底
            intents.Add(card.Type switch
            {
                CardType.Attack => new SingleAttackIntent(Math.Max(1, damage)),
                CardType.Power => new BuffIntent(),
                _ => new BuffIntent(),
            });
        }

        // ★ v0.2.727（用户 2026-11-17）：
        //   > 「厄运之衣应当是强化而非守势。所有能力牌的意图都应该是强化（有少数例外，
        //   >   如刀扇和会激发充能球的能力牌会带有攻势意图，但本身也是有强化的）」
        //   ⇒ **能力牌**一律：摘掉「守势」，保证恰好一条「强化」，其它意图（攻势 / 策略 / 牺牲…）原样保留。
        //   实机例子：厄运之衣（`SHROUD`）是 `CardType.Power` + `BlockVar(3)`（`ShroudPower` 每回合给格挡）
        //   ⇒ 以前只画成「守势」；现在画成「强化」。
        if (card.Type == CardType.Power)
        {
            intents.RemoveAll(it => it is DefendIntent);
            EnsureBuffIntent(intents);
        }

        // ★★ v0.2.1352（用户 2026-12-17，嘉豪「艾伦·沃克」）：
        //   它是能力牌（本体 6 点伤害 + 7 点格挡），之后**每打出一张牌**都要再重复一次那 6 点。
        //   用户口径：「第一回合他还没打艾伦·沃克的时候，艾伦·沃克及其后面的牌不会显示艾伦·沃克的伤害，
        //   而且该伤害会错误地因为虚弱降低 —— **该伤害为无来源**（类似群蛇形态），不过这张牌本身也会造成 6 点伤害」。
        //   ⇒ 那 6 点走 `RawAttackIntent`（无来源：不吃虚弱/力量/易伤），并且**提前**按剧情排在它后面的牌都补上
        //   （她此刻还没拿到那层 power 时，靠计划里排在前面 / 就是本张牌来判断）。挂在卡自己那条意图**后面**。
        try
        {
            int aw = AlanWalkerExtra(card);
            // v0.2.1418：艾伦·沃克那 6 点也是无来源（单体）⇒ 新意图
            // ★ v0.2.1501：这张牌被**打出两遍**（回响形态 / 忍机兵·烧油Machine）时，
            //   艾伦·沃克那 6 点也跟着触发两次 —— 段数跟着 `plays` 走（意图画成 6×2）。
            if (aw > 0) intents.Add(Core.SourcelessAttack.Make(aw, plays, aoe: false));
        }
        catch { /* 纯预览 */ }

        ApplyWatcherStanceIntents(intents, card, stanceMul);

        // ★ v0.2.729（用户 2026-11-17）：「保证除攻势外每张卡牌的同一个意图只能有一个，
        //   不能因为一张牌烧牌又印牌就写两个强化意图给一张牌」
        //   ⇒ 最后再收一道：攻势（可能有多条：本体一击 + 附带的群蛇/开信刀/黑洞/速行者/灾厄…）不参与去重，
        //     其它每种**只留第一条**（保留最初插入的位置 = 屏幕上图标顺序不变）。
        DedupeNonAttackIntents(intents);

        // ★ 2026-11-19（用户）：「被拦截者就所有伤害预览全部归 0」——
        //   叠在最后收一道，只把**攻击意图**换成 0 伤害的同类节点（强化/策略/牺牲等一条都不动，
        //   条数也不变 ⇒ 薄荷尖塔那边统计到的意图数量一如既往）。没人在拦截时这一步是纯 no-op。
        try
        {
            intents = Core.InterceptPreview.ZeroAttacks(intents, card?.Owner?.Creature?.CombatState);
        }
        catch { /* 判不出来就原样 */ }

        return intents;
    }

    /// <summary>
    /// 非攻势意图去重：同一种（强化 / 牺牲 / 守势 / 策略 / 塞状态牌 / 诱惑 / 审判）每张牌只留**一条**。
    ///
    /// ⚠ `SacrificeIntent` **继承** `BuffIntent`、`TemptationIntent` / `JudgmentIntent` / `StatusIntent`
    ///   继承或同属 `AbstractIntent` 家族 ⇒ 必须先认子类再认父类，否则「牺牲」会被当成「强化」删掉
    ///   （这正是 v0.2.719 踩过的坑：义愤填膺只剩强化、没有牺牲）。
    /// </summary>
    private static void DedupeNonAttackIntents(List<AbstractIntent> intents)
    {
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = intents.Count - 1; i >= 0; i--)
            {
                var it = intents[i];
                if (it == null) continue;
                string kind = IntentFamily(it);
                if (kind.Length == 0) continue;      // 攻势：不去重
                if (!seen.Add(kind)) intents.RemoveAt(i);
            }
        }
        catch { /* 纯展示 */ }
    }

    /// <summary>意图的「家族」名字（攻势返回空串 = 不参与去重）。</summary>
    private static string IntentFamily(AbstractIntent it)
    {
        if (it is SacrificeIntent) return "sacrifice";
        if (it is TemptationIntent) return "temptation";
#if STS2_111
        if (it is JudgmentIntent) return "judgment";     // 审判意图只在 0.113 构建里存在
#endif
        // ★ v0.2.1483：「给牌」虽然**继承** `StatusIntent`，但它是另一条意图（白卡图标 + 另一句文案）
        //   ⇒ 必须排在 `StatusIntent` **之前**判（否则永远认不出来），而且不能和「塞状态牌」互相去重。
        if (it is GiveCardsIntent) return "givecards";
        if (it is StatusIntent) return "status";
        if (it is BuffIntent) return "buff";
        if (it is DebuffIntent) return "debuff";
        if (it is DefendIntent) return "defend";
        return string.Empty;
    }

    /// <summary>
    /// **观者姿态牌的意图收口**（用户 2026-11-16 反复订正后的最终口径）。
    ///
    /// ★ 为什么放在**最后**再动一遍：前面那些分支（`ClassifyPowers` / `selfBenefit` /
    ///   `intents.Count == 0` 兜底 / 别处补的强化）都可能顺手加一条强化或策略，
    ///   只靠"改标志位"根本压不住（实测第 8 回合的义愤填膺还是 `[BuffIntent+DebuffIntent]`、
    ///   第 7 回合的暴怒只剩牺牲没有强化）。这里按**意图列表**做增删，幂等。
    ///
    /// 口径：
    ///   · **愤怒牌**（暴怒 / 渐强 / 义愤填膺）——「未在愤怒时才会加上强化和牺牲；已经在愤怒
    ///     （比如第四回合的暴怒）就只显示攻势（已经在愤怒了，所以就只打伤害了）」：
    ///       - 未在愤怒 ⇒ 保证**恰好一条强化 + 一条牺牲**；
    ///       - 已在愤怒 ⇒ 暴怒 / 渐强 把强化与牺牲都摘掉（只剩牌面攻势）；
    ///                    义愤填膺 摘掉强化与牺牲、只留策略（它那时只施加易伤）。
    ///   · **平静牌**（警惕 / 安宁 / 冥想 / 内心宁静）⇒ 保证一条强化（用户：「加回来」）。
    ///   · **改造现实 / 欺瞒现实**（印牌）⇒ 保证一条强化（用户要求）。
    ///   · **不惧妖邪**：只在「被锁玩家本回合打出过攻击牌」（`PlayerAttacked`）时才加强化。
    /// </summary>
    private static void ApplyWatcherStanceIntents(List<AbstractIntent> intents, CardModel card, int stanceMul)
    {
#if STS2_111
        try
        {
            string e = string.Empty;
            try { e = card?.Id?.Entry ?? string.Empty; } catch { e = string.Empty; }
            if (string.IsNullOrEmpty(e)) return;

            bool isWrath = Monsters.CharBossMonster.WatcherIdIs(e, "ERUPTION")
                           || Monsters.CharBossMonster.WatcherIdIs(e, "CRESCENDO")
                           || Monsters.CharBossMonster.WatcherIdIs(e, "INDIGNATION");
            bool isCalm = Monsters.CharBossMonster.WatcherIdIs(e, "VIGILANCE")
                          || Monsters.CharBossMonster.WatcherIdIs(e, "TRANQUILITY")
                          || Monsters.CharBossMonster.WatcherIdIs(e, "MEDITATE")
                          || Monsters.CharBossMonster.WatcherIdIs(e, "INNER_PEACE");
            bool isPrint = e.IndexOf("CARVE_REALITY", StringComparison.Ordinal) >= 0
                           || e.IndexOf("DECEIVE_REALITY", StringComparison.Ordinal) >= 0;
            bool isFear = Monsters.CharBossMonster.WatcherIdIs(e, "FEAR_NO_EVIL");
            // ★ v0.2.722（用户 2026-11-16 截图）：「何人僭越错误的显示了强化，应该只有策略」
            //   它是**纯减益**技能牌（给目标 1 层虚弱 + 1 层易伤、消耗）⇒ 只该有一条策略。
            bool isPureDebuff = Monsters.CharBossMonster.WatcherIdIs(e, "KNOW_THY_PLACE");
            if (!isWrath && !isCalm && !isPrint && !isFear && !isPureDebuff) return;

            // 她**这一刻**在不在愤怒：用剧本推演出来的 `stanceMul`（这个数组按出牌顺序推演，
            // 与 `StanceBake` 同一把尺子）。⚠ 不能用「此刻的真实姿态」—— 计划是在她上一回合结束时
            // 就算好的，那时第 4 回合的暴怒还没打出去（用户实测就卡在这里）。
            bool inWrath = stanceMul >= 2;
            bool indignation = Monsters.CharBossMonster.WatcherIdIs(e, "INDIGNATION");

            bool wantBuff;
            bool wantSacrifice;
            if (isPureDebuff)
            {
                wantBuff = false; wantSacrifice = false;      // 纯减益 ⇒ 只有策略
            }
            else if (isWrath)
            {
                wantBuff = !inWrath;
                wantSacrifice = !inWrath;
            }
            else if (isCalm) { wantBuff = true; wantSacrifice = false; }
            else if (isPrint) { wantBuff = true; wantSacrifice = false; }
            else
            {
                // 不惧妖邪
                bool aim = false;
                try
                {
                    var p = BossOf(card)?.GetPower<Powers.WatcherFearNoEvilAimPower>();
                    aim = p != null && p.PlayerAttacked;
                }
                catch { aim = false; }
                wantBuff = aim; wantSacrifice = false;
            }

            // ⚠ `SacrificeIntent` **继承** `BuffIntent`（共用蓝色箭头，UI 翻转让它朝下），
            //   所以不能再走 `DedupeBuffIntent`（它会把「牺牲」当成重复的强化删掉 ——
            //   用户截图「义愤填膺+ 只有强化 + 策略、没有牺牲」就是这么来的）。
            //   这里先按「意图家族」整体清掉，再按需依次放回：强化 → 牺牲。
            intents.RemoveAll(it => it is BuffIntent);
            if (wantBuff) intents.Add(new BuffIntent());
            if (wantSacrifice) intents.Add(new SacrificeIntent());

            // 策略：义愤填膺**只在已经愤怒时**才施加易伤（不在这张表就别动别的牌的策略）
            if (isPureDebuff)
            {
                // 何人僭越：保证**恰好一条**策略（兜底强化已被上面清掉）
                int debuffs = 0;
                for (int i = intents.Count - 1; i >= 0; i--)
                {
                    if (intents[i] is not DebuffIntent) continue;
                    if (debuffs == 0) { debuffs = 1; continue; }
                    intents.RemoveAt(i);
                }
                if (debuffs == 0) intents.Add(new DebuffIntent(false));
            }
            if (indignation)
            {
                if (inWrath)
                {
                    bool hasDebuff = false;
                    foreach (var it in intents) if (it is DebuffIntent) { hasDebuff = true; break; }
                    if (!hasDebuff) intents.Add(new DebuffIntent(false));
                }
                else
                {
                    intents.RemoveAll(it => it is DebuffIntent);
                }
            }
        }
        catch { /* 纯预览 */ }
#endif
    }

    /// <summary>这张牌的主人那只 Boss（拿不到就返回 null）。</summary>
    private static MegaCrit.Sts2.Core.Entities.Creatures.Creature? BossOf(CardModel? card)
    {
        try { return card?.Owner?.Creature; } catch { return null; }
    }

    private static void EnsureBuffIntent(List<AbstractIntent> intents)
    {
        foreach (var it in intents) if (it is BuffIntent) return;
        intents.Add(new BuffIntent());
    }

    private static void EnsureSacrificeIntent(List<AbstractIntent> intents)
    {
        foreach (var it in intents) if (it is SacrificeIntent) return;
        intents.Add(new SacrificeIntent());
    }

    private static void RemoveAll<T>(List<AbstractIntent> intents, bool keepFirst = false) where T : AbstractIntent
    {
        bool kept = false;
        for (int i = intents.Count - 1; i >= 0; i--)
        {
            if (intents[i] is not T) continue;
            if (keepFirst && !kept) { kept = true; continue; }
            intents.RemoveAt(i);
        }
    }

    /// <summary>
    /// 这张牌打出时「**致死性**」会给它多少百分比加成。
    ///
    /// ★ v0.2.360（用户 2026-11-04：「第四回合养手骨的击掌伤害预览没有考虑她刚打出的致死性」）：
    ///   第 4 回合的剧本是 `致死性(1) → 击掌(2) → 增生(0)` —— 致死性**是同一回合先打的**，
    ///   而意图是在**规划期/重算期**算的：那时 `LethalityPower` 还没上身，
    ///   原来只读 `GetPowerAmount&lt;LethalityPower&gt;()` ⇒ 恒为 0 ⇒ 击掌那 50% 永远不显示。
    ///   现在：身上没有这层 power 时，去**本回合计划里**找那张「致死性」，读它的卡面数值（升级版会自动算）。
    ///   ⚠ 只给 `fromOsty`（走 Raw 意图、不过 `Hook.ModifyDamage`）那条路用 —— 普通攻击牌的加成由
    ///     power 自己在渲染期乘，这里再乘就会双份（见上面那段长注释）。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.1517（用户 2026-12-20：「开致死性后意图状态机没有计算致死性的伤害加成」）：
    /// **意图状态机图**逐张牌算好的「这张吃多少致死性」。图的后续回合里
    /// `LethalityPercentFor` 的两条判据都不成立（power 还没上身、`boss.Plan` 只有当前回合）
    /// ⇒ 由调用方（`IntentGraphCompat.Aggregate`）直接给出。
    /// </summary>
    internal static int PlannedLethalityPct;

    private static int _graphLethalityLogs;

    internal static int LethalityPercentFor(Monsters.CharBossMonster? boss, CardModel card)
    {
        try
        {
            // ★ v0.2.1517：意图状态机图的逐张牌口径（0 = 没给）
            if (PlannedLethalityPct > 0) return PlannedLethalityPct;
            int pct = card.Owner?.Creature?
                .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.LethalityPower>() ?? 0;
            if (pct > 0) return pct;      // 已经在身上：直接用它
        }
        catch { /* 读不到就往下走 */ }

        // 还没上身：本回合计划里有没有「致死性」还没打（她这回合会先打它）
        try
        {
            if (boss?.Plan == null) return 0;
            var pcs = boss.Shadow?.PlayerCombatState;
            foreach (var play in boss.Plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (!string.Equals(BossDamagePredictor.EntryOf(planned), "LETHALITY", StringComparison.Ordinal)) continue;
                if (pcs != null && !pcs.Hand.Cards.Contains(planned)) continue;   // 已经打掉了就别重复
                int from = BossDamagePredictor.VarPreviewInt(planned, "Lethality", 0);
                if (from <= 0) from = BossDamagePredictor.VarPreviewInt(planned, "LethalityPower", 0);
                if (from > 0)
                {
                    Logger.Log($"[CharBoss] 致死性：本回合还没打出去（在计划里）⇒ 第一张攻击牌按 +{from}% 预览");
                    return from;
                }
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 「到 Boss 真正出手之前还会掉多少力量/集中」——用来把意图数字提前修正。
    ///
    /// 偏差认知（<c>BiasedCognitionPower</c>）的原版实现：
    /// <code>
    /// // AfterSideTurnStart(side, participants, combatState)
    /// if (participants.Contains(Owner)) await PowerCmd.Apply&lt;FocusPower&gt;(ctx, Owner, -Amount, Owner, null);
    /// </code>
    /// 它在**Boss 自己回合开始**（敌方回合）掉 <c>Amount</c> 点集中，而我们的计划和意图是在
    /// **玩家回合开始**就算死的 —— 那时这笔还没扣，所以所有受力量加成的意图都偏高一点。
    /// 这里把它取出来，规划时先从基础值里减掉（意图节点之后会再补一次力量，正好抵消）。
    /// </summary>
    public static int PendingDrop(Creature? boss)
    {
        if (boss == null) return 0;
        try
        {
            // ★ v0.2.944（用户 2026-11-25）：普通模式下，只要你在本回合打出过能力牌，
            //   她那一次「偏差认知」就不生效 ⇒ 这里**不再预扣**这 N 点集中，
            //   意图/伤害预览也不再显示被削过的那一份（用户 PS：「如果触发了的话，
            //   当回合要把偏差认知的那个伤害预览修正给去掉」）。
            if (Powers.DeviationPower.BiasShieldArmed(boss)) return 0;
            return Math.Max(0, boss.GetPower<BiasedCognitionPower>()?.Amount ?? 0);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 「到 Boss 真正出手之前还会**涨**多少力量」—— <see cref="PendingDrop"/> 的反方向。
    ///
    /// 烘焙手套（<c>ToastyMittens.AfterPlayerTurnStart</c>：每回合开始消耗 1 张手牌、给她 +1 力量，
    /// 反编译确认 `PowerCmd.Apply&lt;StrengthPower&gt;(player.Creature, DynamicVars.Strength, …)`）
    /// 是在**她自己的回合开始**才加力量的，而意图在**玩家回合开始**就算死了 ⇒ 预览比实际低 1
    /// （用户实测：「手套每回合会给她力量，所以伤害预览偏低」）。
    ///
    /// 这里把这 1 点先加进意图的基础值：意图节点之后还会再补一次**当前**力量，
    /// 于是显示的数字 = 基础+1 + 当前力量 = 她出手时的真实伤害。
    /// 等她回合真的加完力量后，<c>RefreshPlannedIntents</c> 会以 0 重新算一遍，不会重复计入。
    /// </summary>
    public static int PendingRise(Creature? boss)
    {
        if (boss == null) return 0;
        int total = 0;
        try
        {
            var relics = boss.Player?.Relics;
            if (relics == null) return 0;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic == null) continue;
                if (relic.Id.Entry == "TOASTY_MITTENS")
                {
                    try { total += Math.Max(0, (int)relic.DynamicVars["Strength"].BaseValue); }
                    catch { total += 1; }
                    continue;
                }
                // ★ v0.2.510（用户 2026-11-08：「第三回合飞镖的伤害预览没有计算口红会给她的力量」）：
                //   闪亮口红（`SparklingRouge`）反编译确认：
                //     AfterBlockCleared(creature) 里 `creature == Owner.Creature
                //       && Owner.PlayerCombatState.TurnNumber == 3` ⇒ +力量 / +敏捷（各 1）。
                //   也就是**她第 3 回合的格挡被清空那一刻**才到账，而规划是在玩家回合开始就做完的
                //   （那时她的格挡还挂着 ⇒ 还没到账）⇒ 所有吃力量的意图都少 1（飞镖这种多段牌最明显）。
                //
                //   判据：① 当前这一手是她第 3 回合（`TurnNumber == 3`）；
                //         ② 她的格挡**还没被清**（`Block > 0`）——格挡已经清空说明这一笔已经到账
                //            （或者这一回合本来没格挡、遗物根本不会触发）⇒ 不再补，避免重复计入。
                if (relic.Id.Entry == "SPARKLING_ROUGE")
                {
                    try
                    {
                        if (boss.Monster is CharacterBosses.Monsters.CharBossMonster charBoss
                            && charBoss.TurnNumber == 3
                            && boss.Block > 0)
                        {
                            int gain = 1;
                            try { gain = Math.Max(0, (int)relic.DynamicVars["Strength"].BaseValue); }
                            catch { gain = 1; }
                            total += gain;
                            Logger.Log($"[CharBoss] 闪亮口红：她第 3 回合的格挡还没清 ⇒ 预览先补 {gain} 点力量" +
                                       $"（当前格挡 {boss.Block}，力量 {SafeStrength(boss)}）");
                        }
                    }
                    catch { /* 读不到就按 0 */ }
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 估算「回合前涨力量」失败: " + e.Message);
        }

        // ★ 2026-11-14（用户「塔罗愚」口径）：「攻击牌伤害预览要先算进**恶魔形态**的增伤（他获得恶魔形态之后）」。
        //   反编译 `DemonFormPower.AfterSideTurnStart`：
        //     `PowerCmd.Apply&lt;StrengthPower&gt;(Owner, Amount, Owner, null)` —— 也就是**他自己回合开始**那一刻
        //     才把 Amount 点力量加上去（`Amount` 就是每回合的力量，塔罗愚第 9 回合拿到的是 3）。
        //   而意图是在**玩家回合**就画好了 ⇒ 所有吃力量的攻击牌预览都少这么多。
        //   判据：只在「玩家侧正在行动」时补 —— 一旦他自己的回合开始、这笔力量真到账，
        //   `CombatState.CurrentSide` 就不是 Player 了，于是不会重复计入。
        try
        {
            bool playerSideActing = false;
            try
            {
                playerSideActing = boss.CombatState?.CurrentSide
                                   == MegaCrit.Sts2.Core.Combat.CombatSide.Player;
            }
            catch { playerSideActing = false; }

            if (playerSideActing)
            {
                var demon = boss.GetPower<DemonFormPower>();
                if (demon != null)
                {
                    int gain = Math.Max(0, (int)Math.Round((double)demon.Amount));
                    if (gain > 0)
                    {
                        total += gain;
                        Logger.Log($"[CharBoss] 恶魔形态：他回合开始会 +{gain} 力量 ⇒ 意图预览先补上" +
                                   $"（当前力量 {SafeStrength(boss)}）");
                    }
                }
            }
        }
        catch { /* 读不到就按 0 */ }

        return total;
    }

    private static int SafeStrength(Creature c)
    {
        try { return c.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(); }
        catch { return 0; }
    }

    /// <summary>
    /// 「牺牲」牌：付出代价换强力效果。数据里能认的规则 + 一张写死的表（反编译逐个核对过）。
    ///
    /// 规则（能自动认的）：
    ///   · <c>HpLoss</c> &gt; 0 —— 扣自己的血（血墙 / 御血术）；
    ///   · 能力变量为**负**且卡牌目标是自己 —— 失去自己的力量/敏捷/集中（友谊 -2 力量）；
    ///   · 能力变量是**减益**且卡牌目标是自己 —— 给自己上负面（偏差认知、精神过载的灾厄）。
    ///
    /// 表（数据里看不出来的）：超能光束（全体伤害 + 失去 3 集中，目标不是自己）、
    /// 子弹时间 / 战斗专注（代价是「本回合不能再抽牌」，没有变量）、
    /// 暴涨（`OrbCmd.RemoveSlots`，代价是失去球位 —— 注意扩容是 **Add**Slots、变量名相同，不能按变量判断）、
    /// 幽魂形态（每回合掉敏捷写在 Power 内部，卡面只有一个「无实体」变量）。
    /// </summary>
    private static readonly HashSet<string> SacrificeCards = new(StringComparer.Ordinal)
    {
        "BIASED_COGNITION", "WRAITH_FORM", "HYPERBEAM", "BULLET_TIME", "BATTLE_TRANCE",
        "FRIENDSHIP", "NEUROSURGE", "BULK_UP",
        // 碎骨：牺牲奥斯提（它先攻击并给格挡，然后死去）
        "BONE_SHARDS",
        // ★ 命运同担（SharedFate）：她自己也要**失去 X 点力量** ⇒ 牺牲（蓝下箭头）。
        //   用户 2026-11-10：「命运同担的意图应该是策略和牺牲」。
        "SHARED_FATE",
        // ★ v0.2.1352（用户 2026-12-17，蕾忍「握握手，握握双手」）：它给**自己**也上 1 层虚弱 ⇒ 牺牲（蓝色向下）。
        "LEX_NINJA2_CARD_SHAKE_SHAKE_HANDS",
    };

    /// <summary>数据里看不出「强化」的牌（例如「能量汲取」升级弃牌堆里的牌）。</summary>
    private static readonly HashSet<string> ForceBuffCards = new(StringComparer.Ordinal)
    {
        "DRAIN_POWER",
        "BEAT_INTO_SHAPE",   // 锻打成型：铸造（数据里没有可识别的增益变量）→ 用户要求给强化意图
        // 主宰（Dominate，三层易伤战）：给敌人 1 层易伤（策略）+ **按敌人身上易伤层数给自己加力量**（强化）。
        // 力量那份是运行时算的（`DynamicVar("StrengthPerVulnerable")`，不是 PowerVar<StrengthPower>）
        // ⇒ 自动认不出强化，只会显示策略。用户 2026-10-25：**两个都要显示**。
        "DOMINATE",
        // ★ v0.2.1352（用户 2026-12-17，蕾忍「握握手，握握双手」）：这张牌 = 给自身与所有敌人 1 层虚弱
        //   （虚弱 ⇒ 策略、给自己也上 ⇒ 牺牲）+ 获得 1 蕾克拉。**蕾克拉是副资源**（不是 PowerVar）
        //   ⇒ 自动认不出「强化」，用户点名要「策略、强化、牺牲」三条 ⇒ 这里补强化。
        "LEX_NINJA2_CARD_SHAKE_SHAKE_HANDS",
    };

    /// <summary>
    /// **不该给「强化」意图**的牌：它们的数据看起来像"给自己好处"，但用户不想要那个蓝色上箭头。
    /// 「如此甚好」（MAKE_IT_SO）就是 —— 它把打出的牌返手（用户实测：不该有强化意图）。
    /// </summary>
    private static readonly HashSet<string> NoBuffIntentCards = new(StringComparer.Ordinal)
    {
        "MAKE_IT_SO",
        // ★ v0.2.760（用户 2026-11-18：「（B 版）迂回的意图错误的包含了强化」）：
        //   迂回（`WATCHER_WEAVE` / B 版 `WATCHER-WEAVE`）是 0 费攻击，卡面只有「造成伤害 + 预见时回手」，
        //   但它身上的某个变量被 `ClassifyPowers` 认成了增益 ⇒ 多一条「强化」。它是纯攻击牌，点名排除。
        "WATCHER_WEAVE",
        "WATCHER-WEAVE",
        // ★ 2026-11-10（用户：「第四回合女妖之嚎的意图应该是攻势+策略，而不是攻势+强化；
        //   第七回合的就只有攻势（没有策略也没有强化）」）：
        //   女妖之嚎（`BansheesCry`）只造成伤害、卡面上没有任何「给自己上能力」的变量，
        //   但 `ClassifyPowers` 把它身上的某个变量认成了增益 ⇒ 多出一条「强化」。
        //   这里点名禁掉；第 4 回合那条「策略」是剧本 `ScriptCard.ForceDebuffIntent` 单独画的。
        "BANSHEES_CRY",
        // ★ v0.2.916（用户 2026-11-23：「疾风连击的意图中错误的包含了强化，应当只有攻势」）：
        //   疾风连击（A 版 `WATCHER_FLURRY_OF_BLOWS` / B 版 `WATCHER-FLURRY_OF_BLOWS`）是 0 费攻击，
        //   卡面只有「造成伤害 + 每次转换姿态时从弃牌堆回手」，但那个「回手」被
        //   `CardBehaviorScan` / `ClassifyPowers` 认成「捞牌 = 强化」⇒ 多一条蓝色上箭头。
        //   它是纯攻击牌，点名排除（和迂回同款）。
        "WATCHER_FLURRY_OF_BLOWS",
        "WATCHER-FLURRY_OF_BLOWS",
        // ★ v0.2.1786（用户 2026-12-31 截图：「震荡波应该只有策略这一个意图，它只会上 debuff」）：
        //   震荡波只给所有敌人上虚弱 + 易伤（反编译：`DynamicVars["Power"]` + `PowerCmd.Apply<WeakPower/VulnerablePower>`），
        //   一个「对自己有利」的效果都没有，但它那个普通 `DynamicVar("Power")` 会被自动判定当成自我增益
        //   ⇒ 意图变成 `[强化 + 策略]`。它已经在 `ForceDebuffCards` 里（保证有策略），这里再禁掉强化。
        "SHOCKWAVE",
    };

    /// <summary>
    /// 「给自己上能力，但牌面上不是 <c>PowerVar&lt;T&gt;</c>」的牌 —— <c>ClassifyPowers</c> 只认泛型
    /// <c>PowerVar&lt;&gt;</c>，这些牌自动识别不到，需要在这里点名补一个「强化」意图。
    ///
    /// · **残影（`BLUR`）**：反编译 `Blur.OnPlay` =
    ///   `CreatureCmd.GainBlock(Block)` + `PowerCmd.Apply&lt;BlurPower&gt;(…, DynamicVars["Blur"].BaseValue, …)`，
    ///   变量名是普通的 `Blur`（不是 `PowerVar&lt;BlurPower&gt;`）⇒ 自动认不出「强化」，
    ///   只显示守势（用户 2026-10-26 要求「为残影的意图添加强化，保留守势」）。
    /// </summary>
    private static readonly HashSet<string> BuffVarCards = new(StringComparer.Ordinal) { "BLUR" };

    /// <summary>数据里看不出「给玩家上负面」的牌（无处可逃/荒疫打击的灾厄是普通 DynamicVar 而不是 PowerVar，认不出来）。
    /// 注意「能量汲取」已从这张表里移除 —— 用户要求它不再显示策略意图。</summary>
    private static readonly HashSet<string> ForceDebuffCards = new(StringComparer.Ordinal)
    {
        "NO_ESCAPE", "BLIGHT_STRIKE",
        // 尖啸（PiercingWail）：变量名是普通的 StrengthLoss（不是 PowerVar），自动认不出来，
        // 会掉到"技能牌兜底 = 强化"上（用户实测：被标成蓝色上箭头，应该是红色下箭头）
        "PIERCING_WAIL",
        // 黑暗镣铐（DarkShackles）：反编译是 `new DynamicVar("StrengthLoss", 9)` + `PowerCmd.Apply<DarkShacklesPower>`
        // （普通 DynamicVar，不是 PowerVar）⇒ 同样自动认不出来，会显示成「强化」。
        // 用户 2026-10-24：它是给**敌人**扣力量的，应为策略（红色下箭头）。
        "DARK_SHACKLES",
        // 女皇（TheEmpress）：`DynamicVar("Power", 3)` 是**普通** DynamicVar（不是 PowerVar&lt;WeakPower&gt; 那种）
        // ⇒ 自动判定认不出来，会掉到「技能牌兜底 = 强化」上（用户 2026-11-15：「女皇的意图应该是策略而非强化」）。
        // 它实际是给敌人上 3 层虚弱 + 3 层易伤 ⇒ 策略（红色下箭头）。
        "THE_EMPRESS",
        // 震荡波（Shockwave）：`PowerVar<WeakPower>` + `PowerVar<FrailPower>` 都是**正数**变量，
        // 自动判定会当成「强化」（用户 2026-11-05 实测：被标成蓝色上箭头）。它是给敌人上虚弱+易伤
        // ⇒ 应为策略（红色下箭头）。
        "SHOCKWAVE",
        // ★ 命运同担（SharedFate，用户 2026-11-10 血肉骨）：「失去 X 点力量；**敌人**失去 Y 点力量」，
        //   两个变量都是普通 `DynamicVar`（`PlayerStrengthLoss` / `EnemyStrengthLoss`，不是 PowerVar）
        //   ⇒ 自动判定什么都认不出来，会掉到「技能牌兜底 = 强化」上（蓝上箭头）。
        //   用户要求：它应该是「**策略 + 牺牲**」（给敌人扣力量 = 策略；自己也扣力量 = 牺牲）。
        "SHARED_FATE",
        // ★ 二层 1 号「印牌观」：**义愤填膺不在这张表里** —— 它的意图是**条件化的**
        //   （不在愤怒 ⇒ 强化「进入愤怒」；已在愤怒 ⇒ 策略「给敌人易伤」），
        //   见上面 `IntentsFor` 里那段按姿态二选一的处理。
        // 何人僭越（本体 `KnowThyPlace`，0 费）：给目标 易伤 + 虚弱 ⇒ 同样是策略。
        "KNOW_THY_PLACE",
        // ★ v0.2.1352（用户 2026-12-17，蕾忍「握握手，握握双手」）：它同时给自己和所有敌人上虚弱
        //   ⇒ `harmful && selfTargeted` 那条会把「策略」吃掉（只留牺牲）。用户点名要「策略、强化、牺牲」
        //   三条都在 ⇒ 这里强制补一条策略。
        "LEX_NINJA2_CARD_SHAKE_SHAKE_HANDS",
        // ★★★ v0.2.1728（用户 2026-12-28 截图：「**星灭的策略呢？**」—— 意图状态机上 星灭 只画了
        //   `Attack 12` + `Buff`（蓝上箭头），没有「策略」那一格）：
        //   和上面 尖啸 / 黑暗镣铐 **同一个坑** —— `DyingStar`（星灭）的减力量是
        //   `new DynamicVar("StrengthLoss", 9m)`（**普通** DynamicVar，不是 `PowerVar<…>`）
        //   + `PowerCmd.Apply<DyingStarPower>`（`TemporaryStrengthPower`，IsPositive=false）
        //   ⇒ 自动判定一个 PowerVar 都认不到，掉到「攻击牌兜底 = 强化」上。
        //   顺手把同一套写法的两张也点名：
        //     · `CrushUnder`（下砸：`new DynamicVar("StrengthLoss", 1m)` + `CrushUnderPower`）；
        //     · `Resonance`（共鸣：自己 +1 力量、**所有敌人 −1 力量** ⇒ 强化 + 策略）。
        "DYING_STAR",
        "CRUSH_UNDER",
        "RESONANCE",
    };

    /// <summary>看这张牌施加的 power 是增益还是减益（数值为负的也算减益，如「下砸」减敌人力量）。</summary>
    private static (bool hasDebuff, bool hasBuff, bool hasSacrifice, bool hasTemptation) ClassifyPowers(CardModel card)
    {
        bool debuff = false, buff = false, sacrifice = false, temptation = false;
        bool selfTargeted = TargetsSelf(card);

        try
        {
            if (SacrificeCards.Contains(card.Id.Entry)) sacrifice = true;
            if (ForceBuffCards.Contains(card.Id.Entry)) buff = true;
            if (ForceDebuffCards.Contains(card.Id.Entry)) debuff = true;
            if (Var(card, "HpLoss", 0) > 0m) sacrifice = true;

            // ★ 2026-11-13（「诱惑」意图）：**给玩家正面效果**的牌。
            //   · 点名表（目前唯一一张）：与我一战 `FIGHT_ME`；
            //   · 通用兜底：变量名里带 `Enemy`（= 作用在对方身上）、且不是 Loss/Down/Reduce 这类
            //     **减少**语义、且数值 > 0 ⇒ 也是给对方的正面效果。
            //     （「命运同担」的两个变量是 `PlayerStrengthLoss` / `EnemyStrengthLoss` ⇒ 含 Loss，
            //       不会被误判成诱惑。）
            if (TemptationCards.Contains(card.Id.Entry)) temptation = true;
            try
            {
                foreach (var kv in card.DynamicVars)
                {
                    string name = kv.Key ?? string.Empty;
                    var v = kv.Value;
                    if (v == null) continue;
                    if (name.IndexOf("Enemy", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (LooksLikeLoss(name)) continue;
                    if (v.BaseValue > 0m) temptation = true;
                }
            }
            catch { /* 变量名字段读不到就算了，点名表那条仍然有效 */ }

            foreach (var v in card.DynamicVars.Values)
            {
                var type = v.GetType();
                if (!type.IsGenericType) continue;
                if (type.GetGenericTypeDefinition() != typeof(PowerVar<>)) continue;

                var powerType0 = type.GetGenericArguments()[0];
                var power = ModelDb.GetById<PowerModel>(ModelDb.GetId(powerType0));
                if (power == null) continue;

                var amount = v.BaseValue;
                var kind = power.GetTypeForAmount(amount);
                bool harmful = kind == PowerType.Debuff || amount < 0m;
                bool beneficial = kind == PowerType.Buff && amount > 0m;

                // 「对自己不利」= 数据上像减益、且这张牌是往自己身上放 → 牺牲；否则才是给玩家的减益
                if (harmful && selfTargeted) sacrifice = true;
                else if (harmful) debuff = true;
                else if (beneficial) buff = true;
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] power 分类失败（{card.Id.Entry}）: {e.Message}");
        }
        return (debuff, buff, sacrifice, temptation);
    }

    /// <summary>
    /// 「诱惑」点名表：会给**对方（玩家）正面效果**的牌。
    /// 目前只有「与我一战」（`FightMe`：给目标 +1 力量，自己 +3 力量）。
    /// </summary>
    private static readonly HashSet<string> TemptationCards = new(StringComparer.Ordinal)
    {
        "FIGHT_ME",
    };

    /// <summary>变量名看起来是「减少 / 下降」（用来把 `EnemyStrengthLoss` 这类排除在「诱惑」之外）。</summary>
    private static bool LooksLikeLoss(string name)
    {
        return name.IndexOf("Loss", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Down", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Reduce", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Minus", StringComparison.OrdinalIgnoreCase) >= 0;
    }

#if STS2_111
    /// <summary>
    /// ★ 2026-11-13（「审判」意图）：这张牌会不会**立刻秒杀**看意图的那位玩家。
    ///
    /// 目前唯一的秒杀牌是 0.113 的衍生牌「审判」（`Judgement`）：
    /// 反编译 `OnPlay` = `if (Target.IsAlive &amp;&amp; Target.CurrentHp &lt;= Threshold)
    /// CreatureCmd.SetCurrentHp(Target, 0)`，而 `Threshold` = `IntVar("Threshold", 30)`、
    /// 升级 `+10 ⇒ 40`。
    ///
    /// 用户口径：「只在符合秒杀条件（被该卡牌使用者锁定的玩家血量不高于 30 或 40）的时候
    /// **对该玩家**显示该意图，否则不显示该意图」。
    /// 传进来的 `target` 就是这只 Boss 锁定/计划打的那位玩家 ⇒ 直接按他的血量判断。
    /// （多人时该意图对所有玩家可见，但判断依据始终是**被锁定的那位**的血量。）
    /// </summary>
    private static bool JudgmentApplies(CardModel? card, Creature? target)
    {
        try
        {
            if (card == null || target == null) return false;
            if (!target.IsAlive) return false;
            if (target.Monster != null) return false;      // 只对真人玩家

            string entry;
            try { entry = card.Id.Entry; } catch { return false; }
            // ★ v0.2.728（用户 2026-11-17 意图判定总表：「审判：满足条件立刻使目标死亡（原版仅审判，
            //   **观者模组中的审判也满足条件**）」）：
            //   三张牌三套写法（反编译核对过）：
            //     · 本体 `Judgement`      → 阈值变量叫 `Threshold`（30 / 升级 40）；
            //     · 观者 A 版 `WatcherMod.WatcherJudgment` → 变量叫 `MagicNumber`（30）；
            //     · 观者 B 版 `Watcher.Code.Cards.Rare.Judgment` → 变量叫 `DamageThreshold`（30 / 升级 +10）。
            //   判据统一成「目标当前生命 ≤ 阈值」，阈值按这三个名字依次找。
            int threshold = (int)Var(card, "Threshold", 0m);
            if (threshold <= 0) threshold = (int)Var(card, "DamageThreshold", 0m);
            bool isVanilla = string.Equals(entry, "JUDGEMENT", StringComparison.Ordinal);
            bool isWatcher = WatcherJudgmentEntry(entry);
            if (threshold <= 0)
            {
                // A 版把阈值放在 MagicNumber 里；本体有些牌也用 MagicNumber，所以只对「认得出来是审判」的牌读
                if (isVanilla || isWatcher) threshold = (int)Var(card, "MagicNumber", 0m);
            }
            if (!isVanilla && !isWatcher) return false;
            if (threshold <= 0) threshold = 30;      // 三张牌的初值都是 30
            return target.CurrentHp <= threshold;
        }
        catch { return false; }
    }
#endif

    /// <summary>由奥斯提出手的牌：意图数字不吃 Boss 的力量/易伤。</summary>
    private static readonly HashSet<string> OstyAttackCards = new(StringComparer.Ordinal)
    {
        "UNLEASH", "BONE_SHARDS",
    };

    // ⚠ v0.2.1303：原来这里有个 `CalcifyAdd(card)`（把「钙化」的 +N 手工加到奥斯提的牌上）。
    //   它已经**删掉**了 —— 奥斯提在场时原版 `CalcifyPower.ModifyDamageAdditive` 自己就会加，
    //   而这条链后面还会跑 `BossDamagePredictor.OstyFinalDamage`（dealer = 奥斯提）⇒ 会加两遍。
    //   现在钙化只在 `OstyFinalDamage` 里补一次（奥斯提不在场时），见那边的说明。

    private static int _superMassiveLogs;

    /// <summary>这张牌的 entry 是不是「观者模组的那张审判」（A 版 `WATCHER_JUDGEMENT` / B 版 `WATCHER-JUDGMENT`，
    /// 去掉 `-`/`_`/空格 再比后缀；也兼容 `_P` 那种玩家版尾巴与 `_WATCHER` 尾巴）。
    /// ⚠ 这里不调用 `CharBossMonster.WatcherIdIs` —— 那个只在 `STS2_111` 构建里存在（107 也要能编译）。</summary>
    private static bool WatcherJudgmentEntry(string entry)
    {
        try
        {
            if (string.IsNullOrEmpty(entry)) return false;
            var sb = new System.Text.StringBuilder(entry.Length);
            foreach (char c in entry)
            {
                if (c == '-' || c == '_' || c == ' ') continue;
                sb.Append(char.ToUpperInvariant(c));
            }
            string e = sb.ToString();
            foreach (var suffix in new[] { "JUDGEMENT", "JUDGMENT" })
            {
                if (e.EndsWith(suffix, StringComparison.Ordinal)) return true;
                if (e.Length > 1 && char.IsLetter(e[e.Length - 1]) &&
                    e.Substring(0, e.Length - 1).EndsWith(suffix, StringComparison.Ordinal)) return true;
                const string Tail = "WATCHER";
                if (e.Length > Tail.Length && e.EndsWith(Tail, StringComparison.Ordinal) &&
                    e.Substring(0, e.Length - Tail.Length).EndsWith(suffix, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 认不出来就当不是 */ }
        return false;
    }

    /// <summary>
    /// 这张牌「会施加多少层灾厄」（反编译：死亡 `Death` 75 / 死亡使者 `Deathbringer` 21 / 鞭打 `Scourge` 13，
    /// 全是 `PowerVar&lt;DoomPower&gt;`）。
    ///
    /// ★ v0.2.727（用户 2026-11-17：「死亡使者、鞭打等牌意图不对，应该是策略+攻势（伤害=施加灾厄层数）」）：
    ///   以前只按**变量名** `"Doom"` 读预览值（`BossDamagePredictor.VarPreviewInt`），实机日志证明
    ///   它读到 **0** —— 于是 `if (doom > 0)` 那条攻势根本不加，牌上只剩「兜底强化 + 通用策略」
    ///   （`意图 DEATHBRINGER: [BuffIntent+DebuffIntent]`、`意图 SCOURGE: [BuffIntent+DebuffIntent]`）。
    ///   变量名不可靠（同一套 `PowerVar&lt;T&gt;` 在不同牌上名字并不总等于 `T` 去掉 `Power`），
    ///   所以这里改成**按泛型类型认**：扫 `DynamicVars` 里所有 `PowerVar&lt;DoomPower&gt;`，
    ///   取 `BaseValue` 与预览值里较大的那个（升级后 27 / 16 也能读到）。
    /// </summary>
    private static int DoomAmountOf(CardModel card)
    {
        int best = 0;
        try
        {
            // ① 先试常见变量名（万一名字就叫 Doom，预览值已经把升级算进去了）
            int byName = BossDamagePredictor.VarPreviewInt(card, "Doom", 0);
            if (byName > 0) return byName;

            var vars = card.DynamicVars;
            try
            {
                vars.ClearPreview();
                card.UpdateDynamicVarPreview(CardPreviewMode.Normal, null, vars);
            }
            catch { /* 预览失败就用 BaseValue */ }

            foreach (var kv in vars)
            {
                var v = kv.Value;
                if (v == null) continue;
                var t = v.GetType();
                if (!t.IsGenericType) continue;
                if (t.GetGenericTypeDefinition() != typeof(PowerVar<>)) continue;
                if (t.GetGenericArguments()[0] != typeof(DoomPower)) continue;

                int bv = 0, pv = 0;
                try { bv = (int)Math.Round((double)v.BaseValue); } catch { bv = 0; }
                try { pv = (int)Math.Round((double)v.PreviewValue); } catch { pv = 0; }
                best = Math.Max(best, Math.Max(bv, pv));
            }
            try { vars.ClearPreview(); } catch { /* 忽略 */ }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 读灾厄层数失败: " + e.Message);
        }
        return Math.Max(0, best);
    }

    /// <summary>灾厄牌「会施加多少层灾厄」——给那条额外攻势意图用（用户 2026-11-16）。</summary>
    private static int DoomIntentAmount(CardModel card, string entry, Creature? target)
    {
        try
        {
            if (entry == "NO_ESCAPE")
            {
                int existing = 0;
                try { existing = target?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.DoomPower>() ?? 0; }
                catch { existing = 0; }
                int turnOther = DoomFromOtherPlannedCards(card);
                int threshold = Math.Max(1, BossDamagePredictor.VarPreviewInt(card, "DoomThreshold", 10));
                int baseValue = Math.Max(0, BossDamagePredictor.VarPreviewInt(card, "CalculationBase", 10));
                int extra = Math.Max(0, BossDamagePredictor.VarPreviewInt(card, "CalculationExtra", 5));
                int total = Math.Max(0, existing + turnOther);
                int amount = baseValue + extra * (total / threshold);
                if (DoomIntentLogs++ < 20)
                    Logger.Log($"[CharBoss] 无处可逃：目标已有灾厄 {existing} + 本回合其它灾厄牌 {turnOther}" +
                               $" = {total}（阈值 {threshold}）⇒ 会施加 {amount} 层");
                return amount;
            }

            // 其它牌一律按牌面/预览的 `PowerVar<DoomPower>` 读（死亡 75 / 死亡使者 21 / 鞭打 13 …）
            return DoomAmountOf(card);
        }
        catch { /* 算不出按 0 */ }
        return 0;
    }

    /// <summary>本回合剧本里**其它**灾厄牌还会施加的灾厄合计（规划期 `Plan` 为空 ⇒ 0）。</summary>
    private static int DoomFromOtherPlannedCards(CardModel self)
    {
        try
        {
            var boss = self?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            var plan = boss?.Plan;
            if (plan == null) return 0;
            int sum = 0;
            foreach (var play in plan)
            {
                var c = play?.Card;
                if (c == null || ReferenceEquals(c, self)) continue;
                string e;
                try { e = c.Id.Entry ?? string.Empty; } catch { continue; }
                if (e == "DEATHBRINGER" || e == "SCOURGE")
                    sum += Math.Max(0, BossDamagePredictor.VarPreviewInt(c, "Doom", 0));
            }
            return sum;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 她**此刻姿态**给攻击牌的伤害倍率（观者：愤怒 ×2 / 神格 ×3；没有姿态 = 1）。
    /// 反编译：A 版 `Wrath` / `Divinity`、B 版 `WrathStance` / `DivinityStance` 都是 power。
    /// </summary>
    /// <summary>按**生物**读姿态倍率（规划期推演的起点用；没有姿态 = 1）。</summary>
    internal static int StanceMultiplierOf(Creature? creature)
    {
        try
        {
            var powers = creature?.Powers;
            if (powers == null) return 1;
            bool wrath = false, divinity = false;
            for (int i = 0; i < powers.Count; i++)
            {
                var p = powers[i];
                if (p == null) continue;
                // ★ v0.2.701：**先看 id**（日志实证她身上的姿态 power 就叫 `WRATH` / `CALM`），
                //   再看类型名（A 版 `Wrath` / B 版 `WrathStance` 一类）—— 两把尺子都试，
                //   以后哪一版改了命名也认得出来。
                string key = string.Empty;
                try { key = (p.Id.Entry ?? string.Empty).ToUpperInvariant(); } catch { key = string.Empty; }
                string name;
                try { name = p.GetType().Name; } catch { name = string.Empty; }
                bool isDiv = key.Contains("DIVINITY") || name == "Divinity" || name == "DivinityStance";
                bool isWrath = key.Contains("WRATH") || name == "Wrath" || name == "WrathStance";
                if (isDiv) divinity = true;
                else if (isWrath) wrath = true;
            }
            if (divinity) return 3;
            if (wrath) return 2;

            // ★ v0.2.706（用户 2026-11-16：「B 版欧米伽观愤怒时打出的攻击牌还是不翻倍」）：
            //   B 版（lamali）的姿态**不在 `Creature.Powers` 里**，而是绑在玩家上的
            //   `SpireField<PlayerCombatState, WatcherStanceModel>`（`WatcherModel.GetStanceModel(player)`）
            //   ⇒ 上面那轮 power 扫描永远是「没姿态」。这里补一条：直接问她自己的 API。
#if STS2_111
            int fromModel = Core.WatcherCards.StanceMultiplierFromModel(creature?.Player);
            if (fromModel > 1) return fromModel;
#endif
        }
        catch { /* 读不到按 1 */ }
        return 1;
    }

    /// <summary>这张牌打出去之后她的姿态倍率会变成多少（暴怒/渐强 ⇒ 2；安宁/冥想/警惕/化体为空/化拳为空 ⇒ 1）。</summary>
    internal static int StanceAfterPlay(int mul, CardModel? played)
    {
#if STS2_111
        try
        {
            string e;
            try { e = played?.Id.Entry ?? string.Empty; } catch { return mul; }
            if (Monsters.CharBossMonster.WatcherIdIs(e, "ERUPTION")
                || Monsters.CharBossMonster.WatcherIdIs(e, "CRESCENDO")) return 2;
            // ★ v0.2.714（用户 2026-11-16「印牌观」第 3 回合）：「义愤填膺」不在愤怒时**进入愤怒**
            //   ⇒ 它后面的攻击（惩恶+）必须按 ×2 预览；已经在愤怒时它只给易伤，倍率不变（同样是 2）✔
            if (Monsters.CharBossMonster.WatcherIdIs(e, "INDIGNATION")) return 2;
            if (Monsters.CharBossMonster.WatcherIdIs(e, "TRANQUILITY")
                || Monsters.CharBossMonster.WatcherIdIs(e, "MEDITATE")
                || Monsters.CharBossMonster.WatcherIdIs(e, "VIGILANCE")) return 1;
            // 内心宁静：不在平静时进入平静（平静不加伤）⇒ 之后按 ×1
            if (Monsters.CharBossMonster.WatcherIdIs(e, "INNER_PEACE")) return 1;
            // ★ v0.2.774：不惧妖邪 ⇒ 进入平静（用户 2026-11-19：「不惧妖邪进了平静，
            //   后面那些暴怒的伤害不应该翻倍，并且应该带有强化和牺牲」）
            if (Monsters.CharBossMonster.WatcherIdIs(e, "FEAR_NO_EVIL")) return 1;
            if (Monsters.CharBossMonster.WatcherIdIs(e, "EMPTY_BODY")
                || Monsters.CharBossMonster.WatcherIdIs(e, "EMPTY_FIST")) return 1;
        }
        catch { /* 忽略 */ }
#endif
        return mul;
    }

    /// <summary>两张牌算不算「同一种牌」（升级版/未升级版、多人换牌都算同一种）。</summary>
    private static bool SameCardKind(CardModel? a, CardModel? b)
    {
        if (a == null || b == null) return false;
        try
        {
            if (ReferenceEquals(a, b)) return true;
            if (a.GetType() == b.GetType()) return true;
            return string.Equals(a.Id.Entry, b.Id.Entry, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// 「这张牌**真的打出去**那一刻，她的姿态倍率是多少」—— 用「她此刻的真实姿态」+ 剩余计划顺序现推。
    ///
    /// 规则与剧本规划期（`BossScriptPlanner` 的 `plannedStanceMul`）逐字相同：
    ///   暴怒 / 渐强 ⇒ ×2；安宁 / 冥想 / 警惕 ⇒ 平静（×1）；化体为空 / 化拳为空 ⇒ 退出姿态（×1）。
    ///
    /// 三级来源（前一级拿不到就用下一级，全部拿不到才退回「此刻姿态」）：
    ///   ① 剩余计划里按**卡实例**定位（最准）；
    ///   ② 实例对不上（重规划换过牌实例）⇒ 按**同一种牌**在计划里定位第一张；
    ///   ③ `Plan` 已经清掉 ⇒ 按**剧本**第 `TurnNumber+1`（她的下一回合，也就是正在预告的那一回合）的顺序推。
    ///
    /// 注：v0.2.697 起首选来源是「造意图时烤进意图对象的倍率」（`StanceBake`），这里只是它缺失时的兜底。
    /// </summary>
    internal static int PlannedStanceAt(Creature? dealer, CardModel? card)
    {
        int start = Math.Max(1, StanceMultiplierOf(dealer));
        if (dealer == null || card == null) return start;
#if STS2_111
        var boss = dealer.Monster as Monsters.CharBossMonster;
        if (boss == null) return start;

        // ① 按实例
        try
        {
            int mul = start;
            bool found = false;
            foreach (var play in boss.Plan)
            {
                var c = play?.Card;
                if (c == null) continue;
                if (ReferenceEquals(c, card)) { found = true; break; }
                mul = StanceAfterPlay(mul, c);
            }
            if (found) return mul;
        }
        catch { /* 继续下一级 */ }

        // ② 按「同一种牌」
        try
        {
            int mul = start;
            bool found = false;
            foreach (var play in boss.Plan)
            {
                var c = play?.Card;
                if (c == null) continue;
                if (SameCardKind(c, card)) { found = true; break; }
                mul = StanceAfterPlay(mul, c);
            }
            if (found) return mul;
        }
        catch { /* 继续下一级 */ }

        // ③ 按剧本
        try
        {
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            if (script == null) return start;
            foreach (int turn in new[] { boss.TurnNumber + 1, boss.TurnNumber })
            {
                var scriptTurn = script.TurnAt(turn);
                if (scriptTurn?.Cards == null) continue;
                int mul = start;
                bool found = false;
                var cardType = card.GetType();
                foreach (var e in scriptTurn.Cards)
                {
                    if (e?.Card == null) continue;
                    bool played = !e.DiscardInstead && !e.Burned && !e.DisplayOnly && !e.HoldInstead;
                    if (!played) continue;
                    if (e.Card == cardType) { found = true; break; }
                    mul = StanceAfterEntry(mul, e);
                }
                if (found) return mul;
            }
        }
        catch { /* 忽略 */ }
#endif
        return start;
    }

    /// <summary>剧本条目打出去之后她的姿态倍率会变成多少（按 `ScriptCard.Card` 的类型判断）。</summary>
    private static int StanceAfterEntry(int mul, ScriptCard entry)
    {
#if STS2_111
        try
        {
            var type = entry?.Card;
            if (type == null) return mul;
            var entryName = MegaCrit.Sts2.Core.Models.ModelDb.GetId(type)?.Entry;
            if (entryName == null) return mul;
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "ERUPTION")
                || Monsters.CharBossMonster.WatcherIdIs(entryName, "CRESCENDO")) return 2;
            // ★ v0.2.714：义愤填膺 ⇒ 进入愤怒（同一套规则，见 `StanceAfterPlay`）
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "INDIGNATION")) return 2;
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "TRANQUILITY")
                || Monsters.CharBossMonster.WatcherIdIs(entryName, "MEDITATE")
                || Monsters.CharBossMonster.WatcherIdIs(entryName, "VIGILANCE")) return 1;
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "INNER_PEACE")) return 1;
            // ★ v0.2.774：不惧妖邪 ⇒ 进入平静（与 `BossScriptPlanner` 的推演口径一致；
            //   用户 2026-11-19 截图：「不惧妖邪进了平静，后面那些暴怒的伤害不应该翻倍」）
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "FEAR_NO_EVIL")) return 1;
            if (Monsters.CharBossMonster.WatcherIdIs(entryName, "EMPTY_BODY")
                || Monsters.CharBossMonster.WatcherIdIs(entryName, "EMPTY_FIST")) return 1;
        }
        catch { /* 忽略 */ }
#endif
        return mul;
    }

    /// <summary>灾厄意图的日志计数器。</summary>
    private static int DoomIntentLogs;
    /// <summary>★ v0.2.1692：死神形态把段数翻倍的日志计数器（最多 24 条）。</summary>
    private static int ReaperHitsLogs;
    /// <summary>★ v0.2.1598：黑字斩（厨忍）意图诊断的日志计数器（最多 8 条）。</summary>
    private static int _darkSoulLogs;
    /// <summary>「姿态诊断」已打条数（上限 40；只在姿态倍率 &gt; 1 时递增）。</summary>
    private static int WatcherStanceDiagLogs;
    /// <summary>Ω观「点穴 / 欧米伽」意图日志（最多 14 条）。</summary>
    private static int StsOmegaIntentLogs;

    /// <summary>观者「光辉」的真言加成日志（最多 12 条）。</summary>
    private static int WatcherBrillianceLogs;

    /// <summary>
    /// 诊断：超质量体的意图数字到底从哪来（用户 2026-10-24：玩家印牌也会涨，还出现两个不一样的红剑）。
    ///
    /// 原版倍率（反编译 <c>Supermassive</c>）：
    /// <c>History.Entries.OfType&lt;CardGeneratedEntry&gt;().Count(c =&gt; c.Creator == card.Owner)</c>。
    /// 所以这里把「她自己印过几张 / 别人生成几张 / 我们的预补几次」摊开打出来，
    /// 一眼就能看出那多出来的伤害是历史计数还是预补带来的。
    /// </summary>
    private static void LogSupermassive(CardModel card, int damage, int extraDamage)
    {
        if (_superMassiveLogs++ >= 12) return;
        try
        {
            var owner = card.Owner;
            int mine = 0, others = 0;
            var history = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.History;
            if (history != null && owner != null)
            {
                foreach (var entry in history.Entries)
                {
                    if (entry is not MegaCrit.Sts2.Core.Combat.History.Entries.CardGeneratedEntry gen) continue;
                    if (ReferenceEquals(gen.Creator, owner)) mine++;
                    else others++;
                }
            }
            Logger.Log($"[CharBoss] 超质量体诊断 {card.Id.Entry}: 意图每段={damage}（含预补 {extraDamage}）" +
                       $" 历史里她自己印={mine} 别人生成={others} 牌主={owner?.Creature?.Name ?? "null"}" +
                       $"{(owner?.Creature?.Monster is Monsters.CharBossMonster ? "（是 Boss 自己）" : "（⚠ 不是 Boss 自己）")}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 超质量体诊断失败: " + e.Message);
        }
    }

    /// <summary>
    /// 意图预览里「这一下会打在谁身上」—— **只能返回真人玩家**，拿不到就返回 null
    /// （null 会让 <c>BossDamagePredictor</c> 自己兜底，最后才退到 dealer）。
    ///
    /// ★ v0.2.372（用户 2026-11-04 录屏：**玩家回合里**刀刃之舞也变成 4×3）：
    ///   日志实证同一秒里 `小刀预览` 在 4 / 6 之间来回跳，而两条都打「目标=静默猎手」——
    ///   因为**她自己也是静默猎手**。v0.2.370 我加的 `?? target` 就是元凶：
    ///   刀刃之舞是**无目标技能牌**，`BossPlanner.ChooseTarget` 给它的 `target` 就是**她自己**
    ///   ⇒ 受害者变成她本人（身上没有易伤）⇒ 4。
    ///   现在改成三级兜底，每一步都校验「不是怪物」（真人玩家 `Monster == null`；
    ///   我们的 Boss 生物挂着影子 Player、`Monster != null`）：
    ///     ① 意图节点给的目标列表里的真人玩家；
    ///     ② 本机玩家（`LocalContext.GetMe`）；
    ///     ③ 她跟踪锁定的那位。
    ///   **不再使用**规划期那个 `target`。
    /// </summary>
    private static Creature? ResolvePreviewVictim(Monsters.CharBossMonster? boss,
                                                   IEnumerable<Creature>? targets,
                                                   CardModel? card)
    {
        var fromTargets = FirstPlayerTarget(targets);
        if (fromTargets != null) return fromTargets;

        try
        {
            var combat = boss?.CombatState ?? card?.Owner?.Creature?.CombatState;
            if (combat != null)
            {
                var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature;
                if (me != null && me.IsAlive && me.Monster == null) return me;
            }
        }
        catch { /* 忽略 */ }

        try
        {
            if (boss != null)
            {
                var locked = Core.BossLockOn.PeekLock(boss)?.Creature;
                if (locked != null && locked.IsAlive && locked.Monster == null) return locked;
            }
        }
        catch { /* 忽略 */ }

        return null;
    }

    /// <summary>
    /// 意图的目标里挑「真正会挨打的那位玩家」—— 动态意图重算时当作 <c>Hook.ModifyDamage</c> 的 target
    /// （易伤、格挡之外的减伤都挂在被打的人身上）。挑不到就返回 null，让调用方退回她本人。
    /// </summary>
    private static Creature? FirstPlayerTarget(IEnumerable<Creature>? targets)
    {
        if (targets == null) return null;
        try
        {
            foreach (var creature in targets)
            {
                if (creature == null || !creature.IsAlive) continue;
                // ★ v0.2.371（用户 2026-11-04 录屏：刀刃之舞在**她的回合**显示 4×3，同一帧冲刺却是 19）
                //   **致命细节**：我们这只 Boss 的生物挂在**影子 Player** 身上 ⇒ `creature.Player != null`
                //   也成立！所以只判 `Player == null` 会把她自己当成「玩家」（她的回合里意图节点给的
                //   targets 往往就包含她自己）⇒ victim = 她本人 ⇒ 她身上没有易伤/虚弱 ⇒ 数字偏低。
                //   原版 `LiveSingleAttackIntent` 的判据是 `t.Monster != null` 就跳过（真人玩家没有 Monster）
                //   ⇒ 这里照抄：**有 Monster 的一律不是玩家**。
                if (creature.Monster != null) continue;
                if (creature.Player == null) continue;     // 只认玩家侧
                return creature;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    ///     /// <summary>
    /// 会往自己手里塞「小刀」的牌（静默猎手，反编译逐个核对过变量名）：
    ///   · <c>BladeDance</c> / <c>CloakAndDagger</c> 用 <c>Cards</c> 变量当刀数；
    ///   · <c>HiddenDaggers</c> / <c>FanOfKnives</c> / <c>LeadingStrike</c> 用 <c>Shivs</c> 变量。
    /// 白名单是必须的：<c>Cards</c> 这个键在别的牌上是「抽几张」（如 BladeSymphony），不能一概而论。
    /// </summary>
    public static readonly HashSet<string> ShivGeneratorCards = new(StringComparer.Ordinal)
    {
        "BLADE_DANCE", "CLOAK_AND_DAGGER", "HIDDEN_DAGGERS", "FAN_OF_KNIVES", "LEADING_STRIKE",
        // ★ 2026-11-29（三层 3 号「添柴战」）：设计稿第 3/5 回合的「袖里乾坤」
        //   （`UP_MY_SLEEVE`，**静默猎手**的牌，2 费技能）是「将 3 张小刀加入你的手牌」，
        //   用户原话「3 小刀，和刀刃之舞之类的刀牌一样处理」⇒ 纳入同一套小刀管线：
        //   意图里画出 3 把刀的伤害、出牌期由 `SilentBlades.FrontloadRealShivs` 真打出去。
        //   它用的是 `CardsVar(3)`（反编译确认），下面 `ShivsFrom` 的 `Cards` 分支正好读到 3。
        "UP_MY_SLEEVE",
    };

    /// <summary>小刀的伤害基础值（<c>Shiv</c> 的 <c>DamageVar(4)</c>；升级 +2，但我们造的都是未升级刀）。</summary>
    public const int ShivBaseDamage = 4;

    /// <summary>每只 Boss 一份「小刀」卡（只用于预览时过伤害管道，缓存避免每次渲染都新建）。</summary>
    private static readonly Dictionary<Monsters.CharBossMonster, MegaCrit.Sts2.Core.Models.CardModel> ShivCardCache = new();

    private static MegaCrit.Sts2.Core.Models.CardModel? ShivCardFor(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return null;
            if (ShivCardCache.TryGetValue(boss, out var cached) && cached != null) return cached;

            var shadow = boss.Shadow;
            var combat = boss.CombatState;
            if (shadow == null || combat == null) return null;

            var card = combat.CreateCard<MegaCrit.Sts2.Core.Models.Cards.Shiv>(shadow);
            if (card != null) ShivCardCache[boss] = card;
            return card;
        }
        catch { return null; }
    }

    /// <summary>
    /// **每把小刀**的伤害（已含力量/虚弱/易伤，以及「一心化万」这类**按牌判定**的增伤）。
    ///
    /// 为什么要专门拿一张「小刀」卡过管道（用户 2026-10-29）：
    /// 「涂毒猎的刀刃之舞没有考虑一心化万的增伤（它本身 1 费，但它印的小刀是 0 费）」——
    /// `OneForAllPower.ModifyDamageAdditive` 判的是 `cardSource`（即**被强化的那张牌**）的费用，
    /// 而小刀是 0 费攻击牌 ⇒ 每把 +N。以前这里用的是「4 + 待到手力量」再交给意图节点，
    /// 节点那一路 `cardSource` 是 null（原版自己的写法）⇒ 这条增伤永远算不到。
    /// </summary>
    private static int ShivDamagePerHit(Monsters.CharBossMonster? boss, int pendingRise, Creature? target,
                                        int shivBase = ShivBaseDamage)
    {
        int baseDamage = Math.Max(0, shivBase + pendingRise);      // ★ v0.2.1510：`pendingRise` 可为负
        try
        {
            // ★ v0.2.365（用户 2026-11-04：「玩家有易伤，刀刃之舞应该显示 6×3 而非 4×3」）：
            //   这条意图是 **Raw**（不吃意图节点自己的 Hook.ModifyDamage），所以力量/虚弱/**易伤**
            //   必须在这里一次算全。以前只有「拿得到真的 Shiv 卡实例」时才走
            //   `FinalDamage(shiv, …)`，拿不到就**直接返回牌面值 4** ⇒ 玩家挂着易伤也只显示 4×3。
            //   现在改成 `FinalDamageFor(dealer = 她, cardSource = 那把 Shiv 或 null, …)`：
            //   dealer 显式给，所以即使造不出 Shiv 卡实例，目标易伤 / 她的力量（虚弱）**照样算进去**。
            var shiv = ShivCardFor(boss);
            int result = BossDamagePredictor.FinalDamageFor(boss?.Creature, shiv, baseDamage, target);
            if (_shivLogs++ < 40)
            {
                int vuln = 0;
                try { vuln = target?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.VulnerablePower>() ?? 0; }
                catch { vuln = 0; }
                Logger.Log($"[CharBoss] 小刀预览: 牌面 {baseDamage} → {result}" +
                           $"（Shiv卡实例={(shiv != null ? "有" : "无")}，目标易伤={vuln}，目标={target?.Name ?? "?"}）");
            }
            return Math.Max(0, result);
        }
        catch { return baseDamage; }
    }

    /// <summary>
    /// 这张**生成小刀的牌**印出来的小刀是**升级版**吗（升级版小刀 6 点，普通 4 点）。
    ///
    /// ★ v0.2.375（用户 2026-11-04：刀贼第 4 回合两把小刀实际打 **18 / 9**）：
    ///   反编译 `HiddenDaggers.OnPlay`：
    ///   <code>
    ///   await Shiv.CreateInHand(Owner, DynamicVars["Shivs"].IntValue, CombatState);
    ///   if (IsUpgraded) foreach (var current in cards) CardCmd.Upgrade(current);   // ← 升级版给升级刀
    ///   </code>
    ///   而 `Shiv.CanonicalVars` = `new DamageVar(4m)`、`OnUpgrade` = `UpgradeValueBy(2m)` ⇒ **6**。
    ///   其它生成刀的牌（刀刃之舞 / 斗篷与匕首 / 先制打击 / 刀扇）升级时改的是**张数或别的数值**，
    ///   小刀本身仍是 4 点 ⇒ 只有「隐秘匕首」按升级状态取 6。
    ///   ⚠ 以后原版若再出现「升级后给升级刀」的牌，在这里加一条即可。
    /// </summary>
    internal static bool GeneratesUpgradedShivs(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            // ★ v0.2.522（用户 2026-11-09：「隐秘匕首+ 和钢铁风暴+ 给的小刀是升级的，基础伤害为 6」）：
            //   这两张牌的**升级版**生成的是升级小刀（Shiv 4 → 6），预览必须跟着 +2。
            string entry = SafeEntry(card);
            bool upgradedGenerator = string.Equals(entry, "HIDDEN_DAGGERS", StringComparison.Ordinal)
                                     || string.Equals(entry, "STORM_OF_STEEL", StringComparison.Ordinal);
            return upgradedGenerator && card.IsUpgraded;
        }
        catch { return false; }
    }

    /// <summary>
    /// **不含幻影之刃加成**的每把小刀伤害。
    ///
    /// 幻影之刃（`PhantomBladesPower.ModifyDamageAdditive`）会给小刀加成，
    /// 而它在「真的挂到她身上」之后，原版伤害管道就已经把它算进 `ShivDamagePerHit` 的结果里了。
    /// 这里把**真正挂着的层数**减回去，得到干净的每刀伤害，
    /// 再由调用方按「每回合第一把 +N、其余不加」的口径重新加一次 ——
    /// 这样无论那一刻 power 在不在身上，都**只会加一次**，也不会出现负数（v0.2.374 的修复）。
    /// </summary>
    private static int CleanShivDamage(Monsters.CharBossMonster? boss, int rise, Creature? victim,
                                        int shivBase = ShivBaseDamage)
    {
        int per = ShivDamagePerHit(boss, rise, victim, shivBase);
        int phantomReal = 0;
        try { phantomReal = Math.Max(0, Core.PhantomShivs.AmountOf(boss)); }
        catch { phantomReal = 0; }
        return Math.Max(0, per - phantomReal);
    }

    /// <summary>小刀预览的日志条数（意图每帧重算，别刷屏）。</summary>
    private static int _shivLogs;

    /// <summary>
    /// 这张牌是不是**群攻**（打到所有人）—— 群攻打到每个人，所以「意图按人清零」不能作用在它身上。
    ///
    /// ★★ v0.2.950（2026-11-25 用户「刀扇、万象斩的伤害预览不被显示为群攻」）：
    ///   `TargetType.AllEnemies` **不足以**描述这两张牌，它们都是「单体牌但实际打所有人」：
    ///
    ///   · **万象斩**（`Omnislice`，`TargetType.AnyEnemy`）：反编译 `Omnislice.OnPlay` ——
    ///     先对目标造成伤害，再把 `damageResult.TotalDamage + OverkillDamage`（**实际打出的那个数**，
    ///     含目标身上的易伤/力量/虚弱）原样溅射给目标的**所有队友**。
    ///     所以对**其它玩家**应当显示「照主目标算出来的那一笔」，而不是 0
    ///     （用户原话：「万象斩的群攻不是一般的群攻，只要目标有易伤，对其他目标也要显示有易伤的伤害」；
    ///     本函数返回 true 后，各端显示的数字正是 `FinalDamage(card, base, 计划目标)` 算出来的那一份）。
    ///
    ///   · **刀扇**（`FanOfKnives`）之后的小刀：她身上有 `FanOfKnivesPower` 时小刀改打全体 ⇒ 同样按群攻显示。
    ///     （`Shiv` 本身是 `AnyEnemy`，以前只在「生成刀的牌」那条支路判了 `ShivsHitAll`，
    ///      真正打出去的**小刀卡**没判 ⇒ 非锁定玩家看到 0。）
    /// </summary>
    private static bool IsAoE(CardModel card)
    {
        try
        {
            if (card == null) return false;
            if (card.TargetType == TargetType.AllEnemies) return true;

            string entry = string.Empty;
            try { entry = card.Id.Entry ?? string.Empty; } catch { entry = string.Empty; }

            // 万象斩：单体起手 + 溅射给目标的所有队友（= 所有其它玩家）
            if (string.Equals(entry, "OMNISLICE", StringComparison.Ordinal)) return true;

            // 小刀 + 刀扇已生效 ⇒ 每一把刀都打全体
            if (string.Equals(entry, "SHIV", StringComparison.Ordinal) && ShivsHitAll(card)) return true;

            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 拦截（联机无色牌「拦截」）在意图上的换算：本地玩家**实际会看到/吃到**的这一段伤害。
    ///
    /// 口径见 <see cref="Core.InterceptPreview"/>：被保护者一律 0；拦截者按**他自己**的易伤/力量算，
    /// 群攻再 ×(护着的人数 + 1)（护 1 人 = 双倍），单体 1 倍（伤害转到他身上）。
    /// 没人在拦截时这个函数就是原样返回 `FinalDamage` 的结果（零回归）。
    /// </summary>
    /// <summary>给别的模块用的「读牌面变量」入口（同 <see cref="Var"/>）。</summary>
    internal static decimal VarOf(CardModel card, string key, decimal fallback) => Var(card, key, fallback);

    /// <summary>
    /// 嘉豪「艾伦·沃克」那张能力牌会给的**无来源**附加伤害（6 点）—— 本张牌是它、或计划里排在它后面时都算；
    /// 她身上已经有那层能力（`AlanWalkerPower`）时也照算（每打一张牌重复一次）。
    /// 不是嘉豪的牌 / 还没轮到它 ⇒ 0。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.1485（用户 2026-12-19：「让他的艾伦沃克的伤害像群蛇形态一样在意图状态机里叠成 6*x」）：
    /// 给意图状态机图用的入口 —— 这张牌会不会带出「艾伦·沃克」那 6 点无来源伤害（会 = 6，不会 = 0）。
    /// </summary>
    internal static int AlanWalkerValueOf(CardModel? card)
    {
        try { return card == null ? 0 : AlanWalkerExtra(card); }
        catch { return 0; }
    }

    private static int AlanWalkerExtra(CardModel card)
    {
        try
        {
            var boss = card?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            if (boss == null) return 0;
            if (boss.Def?.Key != "NINJA_JIAHAO") return 0;

            string entry = string.Empty;
            try { entry = card!.Id.Entry; } catch { entry = string.Empty; }
            const string AW = "LEX_NINJA2_CARD_ALAN_WALKER";

            bool powerOn = false;
            try
            {
                foreach (var p in boss.Creature?.Powers ?? (IReadOnlyList<PowerModel>)Array.Empty<PowerModel>())
                {
                    if (p != null && p.GetType().Name.Contains("AlanWalker", StringComparison.Ordinal)) { powerOn = true; break; }
                }
            }
            catch { powerOn = false; }

            if (powerOn || entry == AW) return 6;

            // ★★ v0.2.1489（用户 2026-12-20：「**第一回合不对**」）：
            //   规划这一回合时 `boss.Plan` 还是**上一回合那份**（这一回合的还没建完）⇒ 下面那段「按 Plan 前瞻」
            //   在**规划期**根本拿不到 ⇒ T1 里排在艾伦·沃克**后面**的牌（握握手 / 重振精神）都没有那 6 点。
            //   这里再退一步：**直接看这一回合剧本的顺序** —— 排在这张牌前面、会打出的牌里有艾伦·沃克 ⇒ 6。
            try
            {
                var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(boss.TurnNumber);
                if (scriptTurn?.Cards != null)
                {
                    var selfType = card.GetType();
                    foreach (var sc in scriptTurn.Cards)
                    {
                        if (sc == null) continue;
                        string e = string.Empty;
                        try { e = ModelDb.GetId(sc.Card)?.Entry ?? string.Empty; } catch { e = string.Empty; }
                        if (e == AW) return 6;              // 前面已经有一张艾伦·沃克
                        if (sc.Card == selfType) return 0;  // 走到自己 ⇒ 还没轮到
                    }
                }
            }
            catch { /* 忽略：这段只是补第一回合的前瞻 */ }

            var plan = boss.Plan;
            if (plan != null)
            {
                foreach (var play in plan)
                {
                    var planned = play?.Card;
                    if (planned == null) continue;
                    if (ReferenceEquals(planned, card)) return 0;      // 走到自己 ⇒ 还没轮到
                    string e = string.Empty;
                    try { e = planned.Id.Entry; } catch { e = string.Empty; }
                    if (e == AW) return 6;
                }
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static int ViewDamage(CardModel? card, int baseDamage, Creature? victim, bool allowZeroBase = false)
    {
        int v = Core.InterceptPreview.ViewDamage(card, baseDamage, victim,
                                                card != null && IsAoE(card), allowZeroBase);

        // ★★ v0.2.953（2026-11-25 用户：「蛇眼猎第五回合开跟踪的时候，如果被她锁定的玩家身上有虚弱，
        //   该玩家的伤害预览并不会提前增加 50%」）：
        //   反编译 `Tracking.OnPlay` ⇒ `PowerCmd.Apply<TrackingPower>(owner, 50)`；
        //   `TrackingPower.ModifyDamageMultiplicative` = 「她的攻击（`IsPoweredAttack` + dealer 是她或她的宠物）
        //   打**带虚弱**的目标 ⇒ ×(1 + 层数/100)」⇒ 50 层 = **×1.5**。
        //   而意图是在**玩家回合**算的，那时「追踪」这一回合还没打出去（她身上没这层 power）
        //   ⇒ `FinalDamage` 里当然没有这一乘。这里按「计划里排在这张牌前面的 TRACKING」提前补上：
        //   只对**带虚弱的那个受害者**乘，且她身上**已经有** TrackingPower 时不再补（管道已经算过，避免双份）。
        try
        {
            if (v > 0 && victim != null)
            {
                var boss = card?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                int pct = PendingTrackingPct(boss, card);
                if (pct > 0)
                {
                    bool weak = false;
                    try { weak = victim.GetPower<MegaCrit.Sts2.Core.Models.Powers.WeakPower>() != null; }
                    catch { weak = false; }
                    if (weak) v = (int)Math.Floor(v * (1m + pct / 100m));
                }
            }
        }
        catch { /* 算不出来就按原样 */ }

        return v;
    }

    /// <summary>刀系忍术（吃 `BladePowerUp` 加成的那些牌，按 entry 点名）。</summary>
    private static bool NinjaBladeCard(string entry)
        => entry == "LEX_NINJA2_CARD_LAN_BLADE"
           || entry == "LEX_NINJA2_CARD_LAN_BLADE_CUTTING"
           || entry == "LEX_NINJA2_CARD_SHARPEN_TO_KILL"
           || entry == "LEX_NINJA2_CARD_BLADE_DEFENCE";

    /// <summary>
    /// 「追踪」（`Tracking` / `TrackingPower`）这一回合是不是**还没上身**、但排在 <paramref name="card"/> 前面。
    /// 返回它会给的百分比（50），0 = 不用补。见 <see cref="ViewDamage"/> 里的说明。
    /// </summary>
    private static int PendingTrackingPct(Monsters.CharBossMonster? boss, CardModel? card)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null) return 0;
            if (creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.TrackingPower>() != null) return 0;   // 已上身：管道会算
            var plan = boss!.Plan;
            if (plan == null) return 0;

            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (card != null && ReferenceEquals(planned, card)) break;      // 只算排在它前面的
                string entry = string.Empty;
                try { entry = planned.Id.Entry ?? string.Empty; } catch { continue; }
                if (string.Equals(entry, "TRACKING", StringComparison.Ordinal)) return 50;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 「铭记死亡」（0.113.0 重做版）对**本地观看者**来说是不是「打到别人身上」。
    ///
    /// ★★★ v0.2.1323（用户 2026-12-16）：「让 Boss 的铭记死亡在多人时不再攻击生命值最低的玩家，
    ///   而是固定为其锁定的玩家」——
    ///   · 本地玩家**就是被她锁定的那位** ⇒ false（显示伤害意图）；
    ///   · 否则 ⇒ true（显示 0）。
    /// 判据与真正结算共用 <see cref="Core.BossLockOn.TargetFor"/>（拿不到锁定对象时两处都退回
    /// <see cref="Core.BossLockOn.LowestHpRealPlayer"/>），所以「显示的」和「真打的」永远一致。
    /// </summary>
    private static bool MementoMoriAimedElsewhere(CardModel? card)
    {
        try
        {
            var boss = card?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            var combat = boss?.CombatState;
            if (combat == null) return false;

            var victim = Core.BossLockOn.TargetFor(boss!)?.Creature
                         ?? Core.BossLockOn.LowestHpRealPlayer(combat)?.Creature;
            var local = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature;
            if (victim == null || local == null) return false;
            return !ReferenceEquals(victim, local);
        }
        catch { return false; }
    }

    /// <summary>
    /// 这张牌是不是**苦难（MISERY）+ 她身上有血肉戏法**，返回血肉戏法每下几点（0 = 不适用）。
    ///
    /// 苦难是唯一需要把血肉戏法**并进牌面伤害**的牌：它会把被锁定玩家身上的负面逐种复制给其他玩家，
    /// 每复制一种就触发一次血肉戏法 ⇒ 其他玩家实际挨的是「苦难牌面 + 种类数 × 血肉戏法每下」。
    /// ⚠ 每下**不是写死的 9**：血肉戏法升级后是 13（`SleightOfFlesh` 的 `OnUpgrade` +4），
    ///   而恐惧模式会把这张牌升级 ⇒ 走 `FleshBone.SleightPerHit`（它读她身上的层数 / 计划里那张牌，
    ///   并对恐惧模式补上升级差值）。
    /// </summary>
    private static int MiserySleightPerHit(CardModel? card)
    {
        try
        {
            if (card == null) return 0;
            if (!string.Equals(card.Id.Entry, "MISERY", StringComparison.Ordinal)) return 0;
            var boss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            if (boss == null) return 0;
            return Core.FleshBone.SleightPerHit(boss, card);
        }
        catch { return 0; }
    }

    /// <summary>这位 Boss 打出的**小刀**现在是不是群攻（她身上有「刀扇」的 FanOfKnivesPower 时是）。</summary>
    private static bool ShivsHitAll(CardModel card)
    {
        try
        {
            var owner = card?.Owner?.Creature;
            return owner != null &&
                   owner.GetPower<MegaCrit.Sts2.Core.Models.Powers.FanOfKnivesPower>() != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// 「**随机目标**的攻击（群蛇形态、闪电球这类）会不会落在本地玩家头上」。
    ///
    /// 依据：多人「跟踪锁定」的文案就是「{Boss}的单体攻击、**随机攻击**和充能球只会攻击你」，
    /// 而且 `HittableEnemies` 在 Boss 出手时被收窄到被锁定的那位 ⇒ 随机攻击实际只打他。
    /// 所以：多人且本地玩家**不是**这只 Boss 锁定的那位 → true（该对本地显示 0）。
    /// 单人恒 false（原样，零回归）。
    /// </summary>
    internal static bool RandomAimIsElsewhere(CardModel? card)
    {
        try { return RandomAimIsElsewhere(card?.Owner?.Creature?.Monster as Monsters.CharBossMonster); }
        catch { return false; }
    }

    /// <summary>
    /// 同上，但直接按**Boss**判定 —— 给「不属于任何一张牌」的无来源单体伤害用
    /// （典型：闪电 / 玻璃充能球的**被动**，见 <c>BossHandPanel.OrbPassiveDamage</c>）。
    ///
    /// 用户 2026-10-29：「故障机器人的闪电充能球被动应该只在被它锁定的人显示正确的伤害，
    /// 但它现在对所有人显示伤害（这和冰雹风暴、炸弹不同，这个无来源伤害是单体的）」——
    /// 冰雹风暴 / 炸弹打的是全体，所以每个客户端都该显示真实数字；球被动是单体随机 ⇒ 只有被锁的人会挨。
    /// </summary>
    internal static bool RandomAimIsElsewhere(Monsters.CharBossMonster? boss)
    {
        try
        {
            var combat = boss?.CombatState;
            if (combat == null) return false;
            if (Core.BossLockOn.RealPlayerCount(combat) < 2) return false;   // 单人：原样

            var locked = Core.BossLockOn.PeekLock(boss);
            if (locked?.Creature == null) return false;   // 还没分配锁 ⇒ 不判（宁可显示真实数字）

            var local = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat);
            if (local?.Creature == null) return false;

            // ★ 拦截：本地被保护着 ⇒ 这一下落在拦截者身上（对本地是 0）；
            //   本地是拦截者且护着这位被锁的玩家 ⇒ 这一下转到他身上（要显示真实伤害）。
            var effective = Core.InterceptPreview.EffectiveTarget(locked.Creature, combat);
            return !ReferenceEquals(effective, local.Creature);
        }
        catch { return false; }
    }
    /// <summary>
    /// ★ v0.2.896：给**外部重算路径**用的同一个判据（目前是 `SilentBlades.RecomputeFinisherIntents`
    /// 的「终结技」—— 用户 2026-11-23：「多人时，刀猎的终结技似乎错误的显示为群伤」）。
    /// 它以前把整份意图覆盖成普通多段意图，于是「按人清零」被抹掉 ⇒ 每个玩家都看到真实数字。
    /// </summary>
    internal static bool IsAimedAwayFromLocal(CardModel? card, Creature? target) => AimedAwayFromLocal(card, target);

    /// <summary>
    /// 「这张牌对**本地玩家**来说是不是 0 伤害」。优先级：
    ///   1. 这只 Boss **此刻锁着谁**（`BossLockOn.PeekLock`，只读、不产生副作用）——
    ///      出牌也按它走（见 `CharBossMonster.PlayOne`），所以显示必须跟它一致；
    ///   2. 没有锁（比如开局玩家还没到齐、或这只 Boss 还没分配）→ 退回旧判据
    ///      <see cref="AimsElsewhere"/>（看计划里的 target），至少不会把真实伤害误判成 0。
    /// </summary>
    private static bool AimedAwayFromLocal(CardModel? card, Creature? target)    {
        try
        {
            var boss = card?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            var combat = boss?.CombatState;
            if (boss != null && combat != null && Core.BossLockOn.RealPlayerCount(combat) >= 2)
            {
                var locked = Core.BossLockOn.PeekLock(boss);
                var local = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat);
                if (locked?.Creature != null && local?.Creature != null)
                {
                    // ★ 拦截（联机无色牌）：本地被保护 ⇒ 「打我」不成立（伤害转到拦截者）；
                    //   本地就是护着被锁玩家的拦截者 ⇒ 这一手确实会落到我身上 ⇒ 显示真实伤害。
                    var effective = Core.InterceptPreview.EffectiveTarget(locked.Creature, combat);
                    return !ReferenceEquals(effective, local.Creature);
                }
            }
        }
        catch { /* 忽略：退回旧判据 */ }
        return AimsElsewhere(target);
    }

    /// <summary>
    /// F「意图按人清零」的判定：这条意图的目标是不是**别的玩家**（对本地玩家来说打不到自己）。
    ///
    /// 为什么只能在渲染侧做：原版 <c>MoveState.Intents</c> 是**每只生物一份、不分观看者**，
    /// 所以「对某人显示 0」这件事没法写进原版字段，只能在我们自己的手牌栏意图里清零。
    ///   · 单人（真人玩家 &lt; 2）→ 恒 false（原样，零回归）；
    ///   · 目标是本地玩家 / 目标不是玩家生物（随从等）→ false；
    ///   · 目标是**另一名**真人玩家 → true。
    /// </summary>
    private static bool AimsElsewhere(Creature? target)
    {
        try
        {
            if (target == null) return false;
            var combat = target.CombatState;
            if (combat == null) return false;
            if (target.Monster != null) return false;             // 目标不是玩家（随从/奥斯提等）
            if (Core.BossLockOn.RealPlayerCount(combat) < 2) return false;   // 单人：原样

            var local = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature;
            if (local == null) return false;

            // ★ 拦截：被保护者看不到伤害（落到拦截者身上）；拦截者看得到「转过来的那一手」。
            var effective = Core.InterceptPreview.EffectiveTarget(target, combat);
            return !ReferenceEquals(effective, local);
        }
        catch { return false; }
    }

    /// <summary>
    /// 施法者的「队友 Boss」—— 同一阵营里**其它** CharBossMonster（不含施法者自己，也不含真人玩家）。
    ///
    /// 用于多人换牌 A3（刀刃交响曲）：原版 <c>GetTeammatesOf</c> 返回的是「同阵营全体」，
    /// 里面既有其它 Boss 也有真人玩家；我们只要 Boss 那几只（效果绝不落到玩家身上）。
    /// 单人局（场上只有一只 Boss）恒为空列表 ⇒ 这条意图不会出现，零回归。
    /// </summary>
    /// <summary>
    /// 「刀刃交响曲」会出刀的那些 Boss：**先她自己，再各队友**（原版这张牌给的是「每个队友（含自己）」）。
    /// 意图与真正的出刀都走这一个列表，免得两边不一致。
    /// </summary>
    public static List<Monsters.CharBossMonster> VolleyBossesOf(CardModel card)
    {
        var list = new List<Monsters.CharBossMonster>();
        try
        {
            var self = card?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
            if (self != null) list.Add(self);
            foreach (var mate in TeammateBossesOf(card))
            {
                if (!list.Contains(mate)) list.Add(mate);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取刀刃交响曲出刀者失败: " + e.Message);
        }
        return list;
    }

    public static List<Monsters.CharBossMonster> TeammateBossesOf(CardModel card)
    {
        var result = new List<Monsters.CharBossMonster>();
        try
        {
            var owner = card?.Owner?.Creature;
            if (owner?.CombatState == null) return result;

            foreach (var c in owner.CombatState.GetTeammatesOf(owner))
            {
                if (c == null || !c.IsAlive) continue;
                if (ReferenceEquals(c, owner)) continue;
                // ⚠ **不能**再要求 c.IsPlayer：影子 Player 不在 CombatState.PlayerCreatures 里
                //    （实测依据见 LegionOfBonePlayPatch 的注释），按 Monster 类型判定才准。
                if (c.Monster is Monsters.CharBossMonster other && !result.Contains(other)) result.Add(other);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取队友 Boss 失败: " + e.Message);
        }
        return result;
    }

    /// <summary>这张牌会塞几张小刀（0 = 不是小刀牌）。</summary>
    public static int ShivsFrom(CardModel card)
    {
        try
        {
            // ★ 2026-11-14（用户「塔罗愚」）：「月亮」要生成并打出**固定的 10 把**小刀。
            //   原版那张牌是「用手牌填满」，牌面没有任何变量 ⇒ 下面按变量名读只会得到 0。
            //   真正生成 10 把的是 `Patches.FoolMoonShivPatch`（接管 `TheMoon.OnPlay`），
            //   这个数字只负责「意图里画几把小刀」+ `PlannedPlay.GeneratedShivs`（出牌阶段打几把）。
#if STS2_113   // 「愚者 / 塔罗牌」只在 0.113 存在
            if (string.Equals(card.Id.Entry, "THE_MOON", StringComparison.Ordinal))
                return CharacterBosses.Patches.FoolMoonShivPatch.ShivCount;
#endif
            if (!ShivGeneratorCards.Contains(card.Id.Entry)) return 0;
            int n = (int)Math.Round(Var(card, "Shivs", -1));
            if (n < 0) n = (int)Math.Round(Var(card, "Cards", 0));
            return Math.Max(0, n);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 会**抽牌**的牌（静默猎手，反编译逐张核对过变量名）：抽几张就是牌面的 `Cards` 变量。
    /// 白名单是必须的 —— `Cards` 在「隐秘匕首」上是**弃几张**、在「刀刃交响曲」上是"给几个队友"，
    /// 一概当成抽牌会凭空多出一条群伤意图。
    /// </summary>
    private static readonly HashSet<string> DrawCards = new(StringComparer.Ordinal)
    {
        "PREPARED",      // 早有准备：抽 Cards（1，升级 2）
        "ACROBATICS",    // 杂技：抽 Cards（3，升级 4）
        "BACKFLIP",      // 后空翻：抽 2
        "REFLEX",        // 本能反应：抽 Cards（2，升级 3）
    };

    /// <summary>这张牌会抽几张（不在白名单里 = 0）。给「速行者」的群伤意图用。</summary>
    public static int DrawCountOf(CardModel card)
    {
        try
        {
            if (card == null) return 0;
            if (!DrawCards.Contains(card.Id.Entry)) return 0;
            return Math.Max(0, (int)Math.Round(Var(card, "Cards", 0)));
        }
        catch { return 0; }
    }

    /// <summary>
    /// 她身上「速行者」（<c>SpeedsterPower</c>）每抽一张牌的群伤（没有这层能力就是 0）。
    ///
    /// 反编译 `Speedster`：`PowerVar&lt;SpeedsterPower&gt;(2)`，**升级只加「固有」**（`AddKeyword(Innate)`）
    /// ⇒ 每抽一张恒为 2 点，和用户写的「抽牌数 × 2」一致。
    /// </summary>
    private static int SpeedsterAmountOf(CardModel card)
    {
        try
        {
            return Math.Max(0, card?.Owner?.Creature?
                .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.SpeedsterPower>() ?? 0);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 「这张牌会消耗 1 张牌，而她又带着卡戎之灰」时，返回那 3 点群攻伤害；否则 0。
    ///
    /// 反编译依据：
    ///   · 烙印 <c>Brand</c> / 坚毅 <c>TrueGrit</c> 的 `OnPlay` 里都有
    ///     `CardSelectCmd.FromHand(CardSelectorPrefs.ExhaustSelectionPrompt, 1)` → 消耗 1 张手牌；
    ///   · 卡戎之灰 <c>CharonsAshes.AfterCardExhausted</c>：
    ///     `CreatureCmd.Damage(ctx, Owner.Creature.CombatState.HittableEnemies, DynamicVars.Damage.BaseValue, Unpowered, Owner.Creature)`
    ///     —— 对所有敌人（= 玩家侧）3 点、不吃力量、可被格挡。
    /// 数值直接读遗物的 `Damage` 变量（基础 3），读不到退回 3。
    /// </summary>
    /// <summary>
    /// 她身上那件遗物给的**单次伤害点数**；没有这件遗物就返回 0（调用方据此不画意图行）。
    /// 数值一律读遗物自己的 `DynamicVars.Damage`（卡戎之灰 3 / 遗忘之魂 1），读不到用调用方给的兜底值。
    /// </summary>
    private static int RelicDamagePerHit(CardModel card, string relicEntry, int fallback)
    {
        try
        {
            var relics = card.Owner?.Relics;
            for (int i = 0; i < (relics?.Count ?? 0); i++)
            {
                var relic = relics![i];
                if (relic == null) continue;
                string entry;
                try { entry = relic.Id.Entry; } catch { continue; }
                if (entry != relicEntry) continue;

                try
                {
                    if (relic.DynamicVars.TryGetValue("Damage", out var v) && v != null)
                        return Math.Max(0, (int)Math.Round((double)v.BaseValue));
                }
                catch { /* 用兜底值 */ }
                return Math.Max(0, fallback);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 这一次**出牌**会让她消耗几张牌（卡戎之灰按「每张」触发，所以张数 = 触发次数）。
    ///
    /// 反编译依据：
    ///   · 卡戎之灰 <c>CharonsAshes.AfterCardExhausted</c>：
    ///     `CreatureCmd.Damage(ctx, Owner.Creature.CombatState.HittableEnemies, DynamicVars.Damage.BaseValue, Unpowered, Owner.Creature)`
    ///     —— **每消耗一张牌**就对所有敌人（= 玩家侧）打一次，不吃力量、可被格挡；
    ///   · 烙印 <c>Brand</c> / 坚毅 <c>TrueGrit</c>：`CardSelectCmd.FromHand(ExhaustSelectionPrompt, 1)` ⇒ 额外 1 张；
    ///   · 腐化 <c>CorruptionPower</c>：技能牌打出后 `location.pileType = PileType.Exhaust` ⇒ 技能本身也算一张；
    ///   · 添柴 <c>Stoke</c>：我们接管后烧哪几张由剧本点名（`ScriptCard.ExhaustWith`）⇒ 按点名张数算；
    ///   · 袖里乾坤 <c>UpMySleeve</c>：3 把小刀，每把打出后消耗 ⇒ 3 张。
    /// </summary>
    private static int ExhaustCountOfThisPlay(CardModel card)
    {
        int n = 0;
        try
        {
            // ① 这张牌自己带「消耗」关键字（小刀 / 灰烬打击这类）
            bool selfExhaust = false;
            try { selfExhaust = card.Keywords?.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Exhaust) == true; }
            catch { /* 读不到就当没有 */ }

            // ② 腐化在场时的技能牌（技能打完进消耗堆 ⇒ 也触发卡戎之灰）
            bool corruptionSkill = false;
            if (!selfExhaust && Core.StatusBossMath.IsSkill(card))
            {
                try
                {
                    var creature = card.Owner?.Creature;
                    corruptionSkill = creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.CorruptionPower>() != null;
                }
                catch { /* 没有这层 power */ }
            }
            if (selfExhaust || corruptionSkill) n += 1;

            // ③ 这张牌额外点名消耗的手牌
            string entry = SafeEntry(card);
            if (entry == "BRAND" || entry == "TRUE_GRIT")
            {
                n += 1;                                     // 消耗 1 张手牌
            }
            else if (entry == "STOKE")
            {
                int scripted = 0;
                try
                {
                    var boss = card.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                    var sc = Core.BossScriptRunner.FindEntry(boss, card);
                    if (sc?.ExhaustWith != null) scripted = sc.ExhaustWith.Length;
                }
                catch { /* 剧本里没点名就退回牌面 */ }
                if (scripted > 0) n += scripted;
                else
                {
                    // 剧本没点名（比如真人玩家版本的添柴）：退回牌面变量，读不到就不加
                    try
                    {
                        if (card.DynamicVars != null && card.DynamicVars.TryGetValue("Cards", out var cv) && cv != null)
                            n += Math.Max(0, (int)Math.Round((double)cv.BaseValue));
                    }
                    catch { /* 猜不到就不加 */ }
                }
            }
            else if (entry == "UP_MY_SLEEVE")
            {
                n += 3;                                     // 3 把小刀，各消耗一次
            }
        }
        catch { /* 忽略 */ }
        return n;
    }

    /// <summary>
    /// 她的本回合计划里，**排在这张牌前面、还没打出来**的牌有几张。
    /// 出牌期 <see cref="Monsters.CharBossMonster.Plan"/> 是实时收缩的（打一张就 Remove 一张），
    /// 所以这个数天然就是「还差几张」。读不到就返回 0。
    /// </summary>
    /// <summary>本回合排在 <paramref name="card"/> 之前**已经打出/已计划**的技能牌张数。
    /// **找不到这张牌就返回 -1**（= 不知道），调用方应当"不猜"而不是拿别的数凑（见 v0.2.731 的注释）。</summary>
    private static int CountSkillsBeforeInPlan(Monsters.CharBossMonster? boss, CardModel card, int fallbackBefore)
    {
        try
        {
            var plan = boss?.Plan;
            if (plan != null && plan.Count > 0)
            {
                int n = 0;
                foreach (var play in plan)
                {
                    if (play == null) continue;
                    if (ReferenceEquals(play.Card, card)) return n;
                    if (Core.StatusBossMath.IsSkill(play.Card)) n++;
                }
            }
        }
        catch { /* 忽略 */ }
        return fallbackBefore < 0 ? -1 : Math.Max(0, fallbackBefore);
    }
    /// <summary>
    /// 把「致死性」的 +<paramref name="pct"/>% 乘到**已经跑完原版伤害管道**的单段伤害上。
    ///
    /// 顺序必须是「力量/虚弱/易伤 → 致死性」，与真实结算同序（`(5 + 力量 -1) × 1.5 = 6`）；
    /// 取整用**向下取整**（原版伤害一律 floor，见 <see cref="BossDamagePredictor.FloorToInt"/>），
    /// 用 `Math.Round` 会在 `.5` 处多给 1 点（用户实测 5×1.5=8 而非 7 的同类问题）。
    /// </summary>
    private static int ApplyPct(int damage, int pct)
    {
        if (damage <= 0 || pct == 0) return Math.Max(0, damage);
        return Math.Max(0, (int)Math.Floor(damage * (100.0 + pct) / 100.0));
    }

    private static int PlannedCardsBefore(Monsters.CharBossMonster? boss, CardModel card)
        => PlannedCardsBefore(boss, card, out _);

    /// <summary>
    /// 「亡魂牵引」的段数补正：**本回合排在它前面、且带「虚无」关键字的牌**有几张。
    ///
    /// 反编译 `PullFromBelow`：`CalculatedHits` 数的是战斗历史里
    /// `e.CardPlay.Player == 卡主 &amp;&amp; e.WasEthereal` 的条目数。而意图是在**玩家回合**里算的 ——
    /// 那一刻她本回合一张牌都还没打，历史里没有「致死性」那张虚无牌 ⇒ 预览少一段。
    /// （用户 2026-11-10：「没有把致死性这张虚无牌算上」，实测预览 3 段、真实 4 段。）
    ///
    /// ★ 为什么放在**这里**而不是由规划器传参：这个数会被**三条路**各算一次
    ///   （规划期 / `BladesGrowth.RecomputeAll` / 有球 Boss 的 `RefreshPlannedIntents`），
    ///   传参只要漏一条，面板显示就不对（v0.2.537 就是这样丢的）。按 `boss.Plan` 自己数，
    ///   三条路都自动一致。
    /// </summary>
    private static int PlannedEtherealBefore(Monsters.CharBossMonster? boss, CardModel card)
    {
        try
        {
            var plan = boss?.Plan;
            if (plan == null || card == null) return 0;
            int n = 0;
            foreach (var play in plan)
            {
                if (play?.Card == null) continue;
                if (ReferenceEquals(play.Card, card)) return n;
                bool ethereal = false;
                try
                {
                    ethereal = play.Card.Keywords != null
                               && play.Card.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Ethereal);
                }
                catch { ethereal = false; }
                if (ethereal) n++;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>同上，另外告诉调用方「这张牌还在计划里吗」（不在 ⇒ 调用方用自己的兜底值）。</summary>
    private static int PlannedCardsBefore(Monsters.CharBossMonster? boss, CardModel card, out bool inPlan)
    {
        inPlan = false;
        try
        {
            var plan = boss?.Plan;
            if (plan == null || card == null) return 0;
            int n = 0;
            foreach (var play in plan)
            {
                if (play == null) continue;
                if (ReferenceEquals(play.Card, card)) { inPlan = true; return n; }
                n++;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 诊断用：把「死亡行军 / 灵魂风暴 / 出击」**显示出来的**伤害记一行日志 —— **只在数值真的变了时记**。
    /// 用户反馈「意图预测不准 / 伤害来回闪」，有了这条一眼就能看出：显示值在哪一步跳、跳了多少、
    /// 和实际打出的伤害差多少（配合 `done <牌>` 与下一张 `PLAY` 里的 hp）。
    /// 同时把**输入**也摊开：死亡行军数本回合抽牌条目、灵魂风暴数消耗牌堆里的灵魂、出击读奥斯提生命 ——
    /// 这样下次对不上时不用再猜是公式错还是输入错。
    /// </summary>
    private static void LogSpecialDamageOnce(CardModel card, int damage, int extraDamage, int hits)
    {
        try
        {
            var entry = SafeEntry(card);
            if (entry != "DEATH_MARCH" && entry != "SOUL_STORM" && entry != "UNLEASH") return;
            if (SpecialDamageLogged.TryGetValue(entry, out int last) && last == damage) return;
            SpecialDamageLogged[entry] = damage;

            string input = entry switch
            {
                "DEATH_MARCH" => $"本回合抽牌条目={DrawnThisTurnCount(card)}",
                "SOUL_STORM" => $"消耗牌堆灵魂={SoulsInExhaust(card)}",
                "UNLEASH" => $"奥斯提生命={OstyHp(card)}",
                _ => string.Empty,
            };
            Logger.Log($"[CharBoss] 意图数值 {entry}: 显示 {damage}（预补 {extraDamage}，段数 {hits}，{input}）");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>死亡行军数的那一类条目：本回合、她当 Actor、不是「回合开始补手牌」。</summary>
    private static int DrawnThisTurnCount(CardModel card)
    {
        try
        {
            var combat = card.CombatState;
            var owner = card.Owner?.Creature;
            if (combat == null || owner == null) return -1;
            int n = 0;
            foreach (var e in MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.Entries)
            {
                if (e is MegaCrit.Sts2.Core.Combat.History.Entries.CardDrawnEntry d
                    && d.HappenedThisTurn(combat) && d.Actor == owner && !d.FromHandDraw) n++;
            }
            return n;
        }
        catch { return -1; }
    }

    /// <summary>灵魂风暴数的那一类：她消耗牌堆里的「灵魂」张数。</summary>
    private static int SoulsInExhaust(CardModel card)
    {
        try
        {
            var pile = card.Owner?.PlayerCombatState?.ExhaustPile?.Cards;
            if (pile == null) return -1;
            int n = 0;
            foreach (var c in pile) if (c is MegaCrit.Sts2.Core.Models.Cards.Soul) n++;
            return n;
        }
        catch { return -1; }
    }

    private static int OstyHp(CardModel card)
    {
        try
        {
            var osty = card.Owner?.Osty;
            return osty != null && osty.IsAlive ? osty.CurrentHp : 0;
        }
        catch { return -1; }
    }

    /// <summary>
    /// ★★ v0.2.1582（用户 2026-12-23 截图 2/3）：**这只 Boss 打得动「奥斯提牌」吗**。
    ///
    /// 口径（用户原话）：
    /// > 「杂耍战获得奥斯提攻击牌时会正常显示伤害，但因为他没有奥斯提所以这些牌实际打出来没效果。
    /// >   （他打奥斯提攻击牌没效果是我期望的，我是希望奥斯提攻击牌在被没有奥斯提的 boss 使用时
    /// >   不显示伤害（如果在多人模式时亡灵契约师 boss 使用骸骨军团让他获得了奥斯提，他就能正常用）
    /// >   （你别直接根据当前他有没有奥斯提检测，不然亡灵契约师 boss 可能被误判，
    /// >   因为她们的奥斯提会在每回合开始时复活（因为她们的初始遗物），即使奥斯提死了下回合也能正常打
    /// >   奥斯提牌，其它 boss 的则不会））」
    ///
    /// ⇒ 两问，任一为真就算「能打」：
    ///   ① **此刻真的有奥斯提**（`Owner.Osty != null`）—— 含多人局里亡灵契约师 Boss
    ///      用「骸骨军团」把奥斯提塞给别的 Boss 的情况（那时候对方是真的有）；
    ///   ② 这只 Boss 身上有「**每回合复活奥斯提**」的来源：缚魂命匣一族的初始遗物
    ///      （`BOUND_PHYLACTERY` / 升阶后的 `PHYLACTERY_UNBOUND`，entry 里都带 `PHYLACTERY`）
    ///      ⇒ 亡灵契约师系 Boss 即使奥斯提刚死，下回合照样能打奥斯提牌。
    /// 两个都不是 ⇒ 按 0 段 / 0 伤害（预览里不画攻击）。
    /// </summary>
    private static bool OstyUsableBy(CardModel? card)
    {
        try { if (card?.Owner?.Osty != null) return true; }
        catch { /* 继续看遗物 */ }
        try
        {
            var relics = card?.Owner?.Relics;
            if (relics != null)
            {
                for (int i = 0; i < relics.Count; i++)
                {
                    var r = relics[i];
                    if (r == null) continue;
                    string entry = string.Empty;
                    try { entry = r.Id?.Entry ?? string.Empty; } catch { continue; }
                    if (entry.IndexOf("PHYLACTERY", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>上次记过日志的「显示伤害」（按牌名），用来去重，避免每次重算都刷一行。</summary>
    private static readonly System.Collections.Generic.Dictionary<string, int> SpecialDamageLogged = new();

    /// <summary>
    /// ★★ v0.2.1652：图里推演出来的「她这一回合牌堆里有几张状态牌」（`-1` = 不覆盖，照现场数）。
    /// 只由 `IntentGraphCompat.Aggregate` 每一格设置、算完立刻清回 -1；平时 -1 ⇒ 实战预览一个字节都不动。
    /// 为什么需要：散射炮的段数 = 她那**一刻**牌堆里的状态牌张数，而状态牌是**跨回合攒的**
    /// （强撑 2 / 超频 1 / 内核加速 1 / 高速脱离 1 / 污秽攻击 1，打完散射炮又全部消耗掉）——
    /// 图里以前只数「此刻现场 + 本回合新生成」⇒ T4 数成 4，实战是 8。
    /// </summary>
    internal static int StatusCardsOverride = -1;

    /// <summary>她自己（影子玩家）牌堆里的**状态牌**数量（不含消耗牌堆）——「散射炮」的段数。</summary>
    internal static int CountOwnStatusCards(Monsters.CharBossMonster? boss)
    {
        try
        {
            var pcs = boss?.Shadow?.PlayerCombatState;
            // ★★ v0.2.1548：设置界面的悬停预览没有影子玩家（`pcs == null`）⇒ 按「这套设计这一档的卡组」
            //   数状态牌（战斗开局时的口径），这样散射炮这类「按她牌堆里的状态牌数」的段数和战斗里一致。
            if (pcs == null)
            {
                if (Core.IntentGraphCompat.PreviewNoCreature) return PreviewStatusCardsInDeck(boss);
                return 0;
            }
            int n = 0;
            foreach (var c in pcs.AllCards)
            {
                try
                {
                    if (c == null) continue;
                    if (c.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Status) continue;
                    if (c.Pile != null && c.Pile.Type == MegaCrit.Sts2.Core.Entities.Cards.PileType.Exhaust) continue;
                    n++;
                }
                catch { /* 忽略 */ }
            }
            return n;
        }
        catch { return 0; }
    }
    /// <summary>★ v0.2.1548：预览用 —— 这套设计这一档的卡组里有几张**状态牌**（按类型缓存）。</summary>
    private static int PreviewStatusCardsInDeck(Monsters.CharBossMonster? boss)
    {
        try
        {
            var def = boss?.Def;
            if (def == null) return 0;
            var types = def.DeckForAct(boss!.ActIndex);
            if (types == null) return 0;
            string tag = (def.Key ?? "?") + "@" + boss.ActIndex;
            if (_previewStatusCount.TryGetValue(tag, out int cached)) return cached;
            int n = 0;
            foreach (var t in types)
            {
                if (t == null) continue;
                try
                {
                    var id = MegaCrit.Sts2.Core.Models.ModelDb.GetId(t);
                    if (id == null) continue;
                    var canonical = MegaCrit.Sts2.Core.Models.ModelDb.GetById<CardModel>(id);
                    if (canonical == null) continue;
                    if (canonical.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Status) n++;
                }
                catch { /* 单张认不出来就跳过 */ }
            }
            _previewStatusCount[tag] = n;
            return n;
        }
        catch { return 0; }
    }

    private static readonly Dictionary<string, int> _previewStatusCount = new(StringComparer.Ordinal);

    private static string SafeEntry(CardModel card)
    {
        try { return card.Id.Entry; } catch { return string.Empty; }
    }

    private static bool TargetsSelf(CardModel card)
    {
        try { return card.TargetType == TargetType.Self; }
        catch { return false; }
    }

    private static decimal Var(CardModel card, string key, decimal fallback)
    {
        try
        {
            if (card.DynamicVars.TryGetValue(key, out var v) && v != null) return v.BaseValue;
        }
        catch { /* 忽略 */ }
        return fallback;
    }

    /// <summary>把一张牌实际带的动态变量名打出来（设计卡组时核对数值用）。</summary>
    public static string DescribeVars(CardModel card)
    {
        try
        {
            var parts = new List<string>();
            foreach (var key in card.DynamicVars.Keys)
            {
                if (card.DynamicVars.TryGetValue(key, out var v) && v != null)
                {
                    parts.Add($"{key}={v.BaseValue}");
                }
            }
            return $"{card.Id.Entry}[{string.Join(",", parts)}]";
        }
        catch
        {
            return card.Id.Entry;
        }
    }

    /// <summary>
    /// 「瘀伤」的**预览补偿**（用户 2026-11-14：「伤害预览似乎没有考虑瘀伤（可能因为在玩家的回合内
    /// 玩家身上没有瘀伤）」）。
    ///
    /// 塔罗愚的「斗殴」(`<see cref="Powers.TarotBrawlPower"/>) 是在**他自己的回合开始**给敌人上瘀伤的，
    /// 而意图是在**玩家回合**就算好的 ⇒ 那时玩家身上还没有瘀伤，每一段攻击都少算了 `瘀伤层数` 点。
    /// 瘀伤在原版是 `ModifyDamageAdditive`（每段 +N），所以把这一笔并进 `strengthBonus` 这个
    /// 「每段固定加值」的口径即可。
    ///
    /// ⚠ 用户 2026-11-15：「有的攻击意图似乎还是没有考虑瘀伤（你要不直接根据自己身上斗殴的层数
    ///   多显示伤害预览吧）」⇒ **取消「只在玩家回合补」的闸门**。原因：意图数字现在全部由我们自己
    ///   的剧本规划器（`BossScriptPlanner`）按牌面 + 力量算，**根本不走原版伤害管线**，
    ///   所以不存在「瘀伤已经算进去」的情况；而他回合内（玩家身上已经有瘀伤时）刷新面板同样要补。
    /// <summary>同一个意图列表里只留一条「强化」（蓝色上箭头），避免兜底 + selfBenefit 各加一条。</summary>
    private static void DedupeBuffIntent(List<AbstractIntent> intents)
    {
        bool seenBuff = false;
        for (int i = 0; i < intents.Count; i++)
        {
            // ★★ v0.2.1352（用户 2026-12-17：「有一些牌的牺牲意图不见了，比如亡灵契约师的友谊」）：
            //   **只能按「意图家族」判，不能用 `is BuffIntent`** —— `SacrificeIntent` 就是继承 `BuffIntent`
            //   来的（共用蓝色箭头、UI 翻成朝下），所以以前 `[强化, 牺牲]` 里的**牺牲**会被这条去重
            //   当成第二个强化删掉 ⇒ 友谊（能力牌：先加一条强化，再按 SacrificeCards 加一条牺牲）就只剩强化了。
            //   `IntentFamily` 里已经把 牺牲 / 诱惑 / 审判 / 塞状态牌 各自单列成一家，这里照它判最稳。
            if (IntentFamily(intents[i]) != "buff") continue;
            if (!seenBuff) { seenBuff = true; continue; }
            intents.RemoveAt(i);
            i--;
        }
    }

    /// </summary>
    public static int PendingBruise(Creature? boss)
    {
        try
        {
            if (boss == null) return 0;
            var brawl = boss.GetPower<CharacterBosses.Powers.TarotBrawlPower>();
            if (brawl == null) return 0;
            return Math.Max(0, (int)Math.Round((double)brawl.Amount));
        }
        catch { return 0; }
    }
    /// <summary>
    /// ★ v0.2.1591：这张牌现在**能不能付得起「忍术」（蕾克拉）**。
    /// 先用牌自己的公开方法 CanCastNinjutsu()（LexNinja2 的 NinjutsuCard），
    /// 拿不到再退回我们自己的 NinjaKela.NinjutsuCost / ReadKela（和水之砂暴同一个判据）。
    /// </summary>
    private static bool NinjutsuCastable(CardModel card)
    {
        try
        {
            var m = card.GetType().GetMethod("CanCastNinjutsu",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (m != null && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0)
                return (bool)(m.Invoke(card, null) ?? false);
        }
        catch { /* 走下面的兜底 */ }
        try
        {
            int cost = Core.NinjaKela.NinjutsuCost(card);
            return cost <= 0 || Core.NinjaKela.ReadKela(card.Owner) >= cost;
        }
        catch { /* 判不出来就按「能打」 */ }
        return true;
    }

}
