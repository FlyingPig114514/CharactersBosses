using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>本回合要打出的一张牌（牌 + 目标 + 花费 + 预告意图）。</summary>
public sealed class PlannedPlay
{
    public required CardModel Card { get; init; }
    public required Creature Target { get; init; }
    public required int Cost { get; init; }
    public required int StarCost { get; init; }

    /// <summary>
    /// 这张牌**她自己不花能量打**，而是由「惊逃」（`StampedePower`）在回合结束打出去
    /// （二层「杂耍战」，用户 2026-11-02）。
    ///
    /// 关键：它**照样进 `Plan`** —— 于是意图渲染、每打一张牌之后的
    /// `BladesGrowth.RecomputeAll(planTime:false)` 重算、以及「力量到账后把预补撤回去」
    /// 全都和普通出牌走**同一条路**。出牌阶段只跳过它（见 CharBossMonster 的播放循环）。
    ///
    /// 之前是塞进 `DisplayPlays` 单独算一份意图 ⇒ 力量真到账之后那笔预补不会被撤回，
    /// 于是惊逃那张的预览「直接叠加起来」（用户 2026-11-02 实测）。
    /// </summary>
    public bool StampedeOnly { get; init; }

    /// <summary>
    /// 剧本里标了「**有费就出**」（`ScriptCard.WouldPlayIfEnergy`）的牌。
    /// ★ v0.2.1540（用户 2026-12-22：「黑球机即使没有用分离击杀老鼠也会有费打双持和缓冲」）：
    /// 出一张牌那一刻**真的**没费就不打（判据在 `CharBossMonster.PlayOne` 的资源检查里）。
    /// 以前是「照剧本预算硬打、只打一行『能量记账不一致』」⇒ 规划期乐观地把
    /// 「分离击杀双尾鼠 +3 能量」算进去了，可实际上那一下被玩家的**格挡**吃掉、老鼠没死
    /// ⇒ 她手里根本没那 3 点费，双持 / 缓冲+ 却照打（用户实测看到的）。
    /// </summary>
    public bool WouldPlayIfEnergy { get; init; }
    /// <summary>这张牌会显示的全部意图（可能不止一个：痛击 = 攻击 + 易伤）。</summary>
    public List<AbstractIntent> Intents { get; set; } = new();

    /// <summary>
    /// 这张牌打完之后会往她手里塞几张小刀（静默猎手的小刀流）。
    /// 意图里已经按「小刀 ×N」显示；出牌阶段这张牌结算后，
    /// 真刀进手牌 → 由 <see cref="SilentBlades.FrontloadRealShivs"/> 摆出来并立刻打掉。
    /// 0 = 不是小刀牌。
    /// </summary>
    public int GeneratedShivs { get; init; }

    /// <summary>
    /// 这张牌激发的充能球一共造成多少伤害（0 = 不激发球）。
    /// 只用来在手牌栏的意图下方标一个括号数字 —— 激发伤害走的是球自己的结算，
    /// 和目标无关，所以不进 <see cref="Intents"/>。
    /// </summary>
    public int EvokeDamage { get; init; }

    // ───────── ★ v0.2.412：烟囱 / 开信刀 / 散射炮 的三个数在**规划那一刻定死并存下来** ─────────
    //
    // 用户实测（日志 [21:56:57]~[21:57:00]）：同一条「开信刀 5 点」在几次重算之间
    // 从 `HOLOGRAM` 跳到 `BOOST_AWAY`、再跳到 `DEFEND_DEFECT` —— 因为每次重算都是
    // **重新从剩余计划里数**「这是本回合第几张技能牌」，牌一打出去序号就整体前移。
    // 现在这三个数在规划期算好存这里，重算只更新力量/集中那些会变的量。

    /// <summary>烟囱：这张牌打出时**每张**生成的状态牌造成的全体伤害（0 = 她这一手还没上烟囱）。</summary>
    public int SmokePerHit { get; init; }

    /// <summary>这张牌会生成几张状态牌（强撑 = 2、高速脱离 = 1、超频 = 1…）⇒ 烟囱打几段。</summary>
    public int SmokeHits { get; init; }

    /// <summary>开信刀：这张牌正好凑够「每 3 张技能牌」那一档时要打的全体伤害（0 = 这一手不触发）。</summary>
    public int LetterOpenerHit { get; init; }

    /// <summary>本回合排在它前面、会生成的状态牌张数 —— 散射炮的段数要加这一笔。</summary>
    public int PendingStatusCards { get; init; }

    /// <summary>
    /// ★ v0.2.1101（用户 2026-12-05：「恐惧模式刀猎开精准那回合刀的伤害预览没有计算精准」）：
    /// 到这张牌出手那一刻为止、**本回合已经打出去的「精准」（`Accuracy`）会给她多少层 AccuracyPower**。
    ///
    /// 由 <see cref="Core.BladesGrowth"/> 在按计划走一遍时算好（和 `StarHits`/`PendingMarks` 一样
    /// 「规划期定死、重算原样复用」），`BossIntentBuilder` 把它加进小刀的基础伤害：
    /// 精准是能力牌，power 一上身原版管道（`AccuracyPower.ModifyDamageAdditive`）自己会算，
    /// 只有「她本回合才打出精准」的那一回合、在它真正结算之前，预览得先补上这一笔。
    /// 0 = 这张牌之前没有精准要上身。
    /// </summary>
    public int PendingAccuracy { get; set; }

    // ───────── ★ 2026-11-10：三层「抉择储」的展示牌（那 5 张候选技能牌） ─────────

    /// <summary>
    /// 这张展示牌**要压暗**（它本回合不会被她打出去，但玩家要看到它的意图）。
    ///
    /// 手牌栏原来用「在不在 `Plan` / `DisplayPlays` 里」决定亮暗 ⇒ 进了 `DisplayPlays` 就一定画亮。
    /// 三层「抉择储」的 5 张候选牌正相反：**暗着**，但要把「选它会怎样」的意图画出来
    /// （用户 2026-11-10 原话：「可以选的那 5 张牌是暗的，但是显示意图」）。
    /// </summary>
    public bool DimWhenShown { get; init; }

    /// <summary>
    /// 这条是「**虚意图**」（用户 2026-12-03，华丽猎）：
    /// 牌会出现在手牌栏里，但它**不在本回合计划里、也不会被原版意图表发布**
    /// （<see cref="Monsters.CharBossMonster.HollowPlays"/>），只是把「真会发生的那份伤害/格挡」
    /// 提前画给玩家看 ⇒ 意图行画出来但**压淡**（虚的），薄荷尖塔也不会统计它。
    /// </summary>
    public bool HollowIntent { get; init; }

    /// <summary>「星位序列」那条：天际钻头每段多少伤害（0 = 这张牌不显示天际钻头的预告）。</summary>
    public int DrillPerHit { get; init; }

    /// <summary>同上：**多出来**的段数（= 选了星位序列之后的段数 − 天际钻头原本的段数）。</summary>
    public int DrillGainHits { get; init; }

    /// <summary>同上（悬停说明用）：天际钻头原本的段数。</summary>
    public int DrillBaseHits { get; init; }

    /// <summary>同上（悬停说明用）：选了星位序列之后天际钻头的总段数。</summary>
    public int DrillTotalHits { get; init; }

    /// <summary>
    /// 这张牌的段数按**辉星口径**算（-1 = 不管）：
    ///   · 星尘 `Stardust`（X 星费）= 出手那一刻她**身上所有星**（一星一段）；
    ///   · 辐射 `Radiate` = **本回合获得过的辉星数**。
    ///
    /// ★ 2026-11-10（用户「辐射仍没有提前计算本回合会获得的辉星数。星尘仍然没有正确显示段数」）：
    ///   这两个数只有在**规划期**按剧本顺序走得出来（战斗历史那时是空的）。
    ///   可 `PrepareTurn` 规划完**紧接着**就会调 `BladesGrowth.RecomputeAll` 重算一次、
    ///   出牌期每张牌前还会再重算 ⇒ 不把这个数存进计划里，就会被重算路径用「历史口径」覆盖回 1 段。
    ///   所以规划期把它定死存在这里，重算原样再用（和 `SmokePerHit` / `LetterOpenerHit` 同一套做法）。
    /// </summary>
    public int StarHits { get; init; } = -1;


    /// <summary>
    /// ★ v0.2.691（用户截图：「第四回合的第二张打击是在进入愤怒后打出的，应为 14，而不是 7」）：
    /// **这张牌被打出时**她的姿态倍率（1 = 无姿态 / 2 = 愤怒 / 3 = 神格）。
    /// 规划期按剧本顺序推演（暴怒/渐强 → 愤怒；安宁/冥想/警惕 → 平静；化体为空 → 退出），
    /// 重算路径原样再用 —— 否则同一回合里「先打暴怒、再打打击」的那张打击会因为
    /// 读取的是**此刻**（还没进愤怒）的姿态而少算一半。
    /// </summary>
    public int StanceMul { get; init; } = 1;

    /// <summary>
    /// ★ v0.2.691（用户截图：「点穴的伤害没有考虑本回合会施加的印记」）：
    /// 本回合剧本里排在它**前面**的点穴一共会给目标叠多少层印记 —— 后面那张点穴的伤害要算进去。
    /// </summary>
    public int PendingMarks { get; init; }
    /// <summary>
    /// 这张牌**打出去时**群蛇形态会额外造成的伤害（0 = 不画那一条）。
    ///
    /// ★ 2026-11-14（用户「塔罗愚」口径）：「获得群蛇形态之后，他每张牌下面都要加上『因此牌会造成的群蛇伤害』
    ///   （参考炼药猎那套做法）」。
    ///   炼药猎靠 `BladesGrowth.RecomputeAll` 顺手算这一条，但那条路**有球位就直接 return**
    ///   （塔罗愚第 4 回合打出「魔术师」之后就永久有球位了）⇒ 他第 9 回合拿到群蛇形态后，
    ///   意图里一条群蛇伤害都不会出现。所以和 <see cref="StarHits"/> 一样：**规划期按剧本顺序
    ///   把每张牌那一刻的层数存进计划**，两条重算路径（`BladesGrowth` / 有球那条 `RefreshPlannedIntents`）
    ///   都原样再用。
    /// </summary>
    public int SerpentDamage { get; init; }

    /// <summary>
    /// 这张牌本回合**会被打出几次**（1 = 正常；2 = 回响形态 / 爆发 / 复制药水这类重打一次）。
    /// 用途：意图里的「群蛇形态因此牌造成的伤害」要画成 `4×2`，而「这张牌给的力量」也要按次数累计。
    /// ★ 2026-11-14（用户：「回响形态被打出两次的牌下方因为群蛇形态造成的伤害并没有标成 4*2（恐惧则为 6*2）」）。
    /// </summary>
    public int PlayCount { get; init; } = 1;

    /// <summary>
    /// ★★ v0.2.1408：「**伤害 = 出手那一刻的格挡 / 沙壁**」那类牌（全身撞击 / 罗汉手 / 水之砂暴）在**规划期**
    /// 算出来的基数（-1 = 这张牌不适用）。
    ///
    /// 为什么要存进计划：出牌期的第二条重算路径（`CharBossMonster.RefreshPlannedIntents`，
    /// 她每打完一张牌之后重画意图）以前**没把这个参数传下去** ⇒ 落到默认 -1 ⇒
    /// `LiveBlockAttackIntent` 的「计划里先给的格挡」变成 0，日志里那一串
    /// `罗汉手意图：每帧按格挡重算（计划里先给的格挡 -1）` 就是它。
    /// </summary>
    public int BodySlamBlock { get; init; } = -1;
}

/// <summary>
/// Boss 的出牌 AI：按 <see cref="BossDefinition.Priority"/> 排序，贪心地在能量预算内选牌。
/// 第一批实现刻意保持简单可预测 —— 计划一旦定下就不再改，所以意图是精确的。
/// </summary>
public static class BossPlanner
{
    public static List<PlannedPlay> Plan(CharBossMonster boss, PlayerCombatState pcs, BossDefinition def)
    {
        var result = new List<PlannedPlay>();
        int energy = pcs.Energy;
        int stars = pcs.Stars;
        var hand = pcs.Hand.Cards.ToList();
        var skipped = hand.Where(c => IsSkipped(def, c)).Select(c => c.Id.Entry).ToList();
        // 球位模拟器：按出牌顺序推进队列，判断哪几张牌会（因为球位已满）激发球
        var orbSim = new BossOrbSim(boss.Creature, pcs.OrbQueue);
        // 到 Boss 出手前还会掉的力量/集中（偏差认知），意图要先扣掉它
        int pendingDrop = BossIntentBuilder.PendingDrop(boss.Creature);
        // 她出手前还会涨的力量（烘焙手套每回合 +1）→ 预览先补上，她回合开始后再抹掉
        int pendingRise = BossIntentBuilder.PendingRise(boss.Creature);
        Logger.Log($"[CharBoss] planning: energy={energy} stars={stars} hand={hand.Count} " +
                   $"[{string.Join(",", hand.Select(c => c.Id.Entry))}]" +
                   (skipped.Count > 0 ? $" skip=[{string.Join(",", skipped)}]" : ""));

        // ★ v0.2.698（用户 2026-11-16：「打击和不惧妖邪的预览还是没有翻倍」）：
        //   这条**通用规划路**（没有剧本的 Boss、以及某些帧里被当成「预演计划」跑的那一路）
        //   以前完全不传姿态倍率 ⇒ 它造出来的意图烤进去的是 1，渲染时自然不翻倍。
        //   现在和剧本规划期一样，按出牌顺序推演「这张牌打出时她是几倍姿态」并一路传下去。
        int stanceMul = Math.Max(1, BossIntentBuilder.StanceMultiplierOf(boss.Creature));

        foreach (var card in hand.OrderBy(c => PriorityOf(def, c)).ThenBy(c => CostOf(c)))
        {
            if (!IsUsable(def, card)) continue;

            int cost = CostOf(card);
            int starCost = StarCostOf(card);
            if (cost > energy || starCost > stars) continue;

            var target = ChooseTarget(boss, card);
            if (target == null) continue;

            // 先按顺序推进球位模拟（会激发球的话，意图里要补上攻势/守势）
            var intents = BossIntentBuilder.IntentsFor(card, target, pendingDrop, pendingRise, stanceMul: stanceMul);
            var evoke = orbSim.Predict(card);
            BossOrbSim.AppendIntents(intents, evoke, pendingDrop, BossIntentBuilder.RandomAimIsElsewhere(card));

            result.Add(new PlannedPlay
            {
                Card = card,
                Target = target,
                Cost = cost,
                StarCost = starCost,
                Intents = intents,
                EvokeDamage = evoke.TotalDamage,
                GeneratedShivs = BossIntentBuilder.ShivsFrom(card),
                StanceMul = stanceMul,
            });
            stanceMul = BossIntentBuilder.StanceAfterPlay(stanceMul, card);
            energy -= cost;
            stars -= starCost;
        }

        Logger.Log($"[CharBoss] planned {result.Count} card(s): " +
                   $"[{string.Join(",", result.Select(p => p.Card.Id.Entry))}] vars=" +
                   $"[{string.Join(" ", result.Select(p => BossIntentBuilder.DescribeVars(p.Card)))}]" +
                   (result.Any(p => p.EvokeDamage > 0)
                       ? $" evoke=[{string.Join(",", result.Where(p => p.EvokeDamage > 0).Select(p => $"{p.Card.Id.Entry}:{p.EvokeDamage}"))}]"
                       : string.Empty));
        return result;
    }

    /// <summary>星星费用（储君的牌会用）。<c>AutoPlay</c> 同样不会替我们扣，所以要自己记账。</summary>
    public static int StarCostOf(CardModel card)
    {
        try { return Math.Max(0, card.GetStarCostWithModifiers()); }
        catch { return 0; }
    }

    /// <summary>优先级：Priority 表里的下标；不在表里按卡牌类型兜底。</summary>
    public static int PriorityOf(BossDefinition def, CardModel card)
    {
        // ★ v0.2.1349（用户 2026-12-17，姆忍）：**会施加[易伤]的牌一定最后出**，
        //   而且「攻击牌」先于「技能牌」（同时上手时先打攻击、再打技能，好让易伤加成落在后面的牌上）。
        //   判据只按牌的类型名认（纯同步状态），其它 Boss 一个字节都不受影响。
        try
        {
            if (def != null && def.Key == NinjaMuCompat.MuKey && NinjaMuCompat.IsVulnerableApplier(card.GetType().Name))
            {
                return 90000 + (card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack ? 0 : 1);
            }
        }
        catch { /* 忽略 */ }

        try
        {
            // 多人换牌换上的那张**排最前**：它比原牌贵，按原牌的能量剧本会被同档更便宜的防御挤掉，
            // 效果就永远看不到（用户口径：2 费打出去 → 后面的防御自然打不出）。单人时不会出现这种牌。
            if (MultiplayerCardSwap.IsSwappedIn(card.GetType())) return -1;
        }
        catch { /* 忽略，走正常优先级 */ }

        try
        {
            var id = ModelDb.GetId(card.GetType());
            for (int i = 0; i < def.Priority.Count; i++)
            {
                if (ModelDb.GetId(def.Priority[i]) == id) return i;
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] priority lookup failed for {card.Id.Entry}: {e.Message}");
        }

        return 100 + card.Type switch
        {
            CardType.Power => 0,
            CardType.Attack => 1,
            CardType.Skill => 2,
            _ => 3,
        };
    }

    public static int CostOf(CardModel card)
    {
        try { return Math.Max(0, card.EnergyCost.GetAmountToSpend()); }
        catch { return 0; }
    }

    private static bool IsUsable(BossDefinition def, CardModel card)
    {
        if (card.Type is CardType.Status or CardType.Curse or CardType.Quest) return false;
        if (card.Keywords.Contains(CardKeyword.Unplayable)) return false;
        if (IsSkipped(def, card)) return false;

        // X 费牌先排除：AutoPlay 会把 X 按「当前全部能量」capture，
        // 而我们只按 CostOf 记账 —— 放进来等于让 Boss 白嫖一大截伤害。
        try { if (card.EnergyCost.CostsX) return false; } catch { /* 忽略 */ }
        try { if (card.HasStarCostX) return false; } catch { /* 忽略 */ }

        // 需要玩家做选择（选牌/选生物）的牌在没有真实选择上下文时会空转，先排除
        if (card.TargetType is TargetType.TargetedNoCreature or TargetType.Osty) return false;

        return true;
    }

    /// <summary>用户在设计里明确禁用的牌（<see cref="BossDefinition.SkipCards"/>）。</summary>
    private static bool IsSkipped(BossDefinition def, CardModel card)
    {
        if (def.SkipCards.Count == 0) return false;
        try
        {
            var id = ModelDb.GetId(card.GetType());
            foreach (var skipped in def.SkipCards)
            {
                if (ModelDb.GetId(skipped) == id) return true;
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] skip lookup failed for {card.Id.Entry}: {e.Message}");
        }
        return false;
    }

    /// <summary>
    /// Boss 的「敌人」= 玩家侧；需要目标时挑血最少的玩家。
    /// 安全网：**排除自己和自己的阵营**。影子 Player 挂在 Boss 生物上，一旦哪天 IsPlayer 的隔离补丁失效，
    /// <c>PlayerCreatures</c> 就会把 Boss 自己也列进去，"血最少优先"会让它打自己。
    /// </summary>
    private static string Name(MegaCrit.Sts2.Core.Entities.Creatures.Creature? c)
        => c == null ? "null" : (c.Monster?.GetType().Name ?? c.Name ?? "?");
    public static Creature? ChooseTarget(CharBossMonster boss, CardModel card)
    {
        var combat = boss.CombatState;
        if (combat == null) return null;

        var self = boss.Creature;
        bool wantsOpponent = card.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies or TargetType.RandomEnemy;
        if (!wantsOpponent) return self;

        // ★★ v0.2.1118（斗兽场 / 怪物互殴）**必须排在最前面**，不能只当兜底。
        //
        // 反编译 + 日志结论：竞技场里斗兽场把**两侧都放进 `CombatState._enemies`**（Side 都是 Enemy），
        // 靠 `ClonedCreatureIds` 分克隆方/原版方 ⇒ 真人玩家**生物还在场上**（日志：
        // `玩家侧快照 … P#101309(真人玩家) hp=56/70`），只是被斗兽场自动结束回合、从不行动。
        //
        // v0.2.1117 把这条兜底放在**最后**，结果下面「锁定玩家」/「玩家侧」那两条**先命中**了：
        // `PLAY WATCHER_ERUPTION_P … -> P#101309/Collector(hp=56 side=Player)` ——
        // 两只 Boss 全在打那个**看戏的真人玩家**，而竞技场把那笔伤害结算成 0
        // （`效果追踪 HP Collector −0`）⇒ 用户看到的「攻击牌都没造成伤害」。
        // ⇒ 竞技场里**先**把对手定为「同场另一只怪物」，后面的玩家侧逻辑一律不走。
        // ⚠ 正常对局 `NoRealPlayers` 恒 false ⇒ 下面一个字节都不变。
        try
        {
            if (Core.ArenaCompat.NoRealPlayers)
            {
                // ★★ v0.2.1163（用户 2026-12-09 #1「愤怒战锁定同族神官」）：
                //   竞技场里可以给某只 Boss 指定「专打哪一只原版怪」（`Core/ArenaFocus`）。
                //   有有效指定就先用它；目标死了/离场自动作废，回到下面「对面第一只」的默认逻辑。
                var focused = Core.ArenaFocus.AutoFocus(boss);
                if (focused != null)
                {
                    Logger.Log($"[CharBoss] 选靶(竞技场·专打): self={Name(self)}({self?.Side}) -> {Name(focused)}" +
                               "（`ArenaFocus` 指定的原版怪）");
                    return focused;
                }

                // ★★ v0.2.1166（S7）：多人内战**集火** —— 所有 Boss 打同一只（优先级见 `ArenaCompat.FocusTargetOf`）
                var focusOpp = Core.ArenaCompat.FocusTargetOf(boss);
                if (focusOpp != null)
                {
                    Logger.Log($"[CharBoss] 选靶(竞技场·集火): self={Name(self)}({self?.Side}) -> {Name(focusOpp)}" +
                               "（观者＞愚者＞储君＞猎人＞机器人＞战士，敌方含放血战优先他）");
                    return focusOpp;
                }

                var arenaOpp = Core.ArenaCompat.OpponentOf(boss);
                if (arenaOpp != null)
                {
                    Logger.Log($"[CharBoss] 选靶(竞技场): self={Name(self)}({self?.Side}) -> {Name(arenaOpp)}({arenaOpp.Side})" +
                               "（本场是斗兽场的怪物互殴 ⇒ 打同场另一只怪物，不打看戏的真人玩家）");
                    return arenaOpp;
                }
                Logger.Log("[CharBoss] 选靶(竞技场): 没找到同场另一只怪物 ⇒ 落到后面的原路径");
            }
        }
        catch { /* 忽略 */ }

        // 多人「跟踪锁定」：单体/随机攻击**只打锁定这只 Boss 的玩家**（设计见 multiplayer-lockon.md §阶段 1）。
        // 单人时锁定的就是唯一玩家，和原来的「血最少」结果一致，行为不变。
        // ⚠ 斗蛐蛐里 Boss 会被塞进「玩家侧」（作为玩家的宠物），此时锁定到的"玩家"和它同一阵营，
        // 打过去就是"打自己人"（用户实测：左边那只怪一直打自己）。所以同阵营的锁定一律不采纳。
        var locked = BossLockOn.TargetFor(boss)?.Creature;
        if (locked != null && locked.IsAlive && !locked.IsDead && (self == null || locked.Side != self.Side))
        {
            Logger.Log($"[CharBoss] 选靶(锁定): self={Name(self)}({self?.Side}) lock={Name(locked)}({locked.Side})");
            return locked;
        }

        var picked = combat.PlayerCreatures
            .Where(c => c.IsAlive && !c.IsDead)
            .Where(c => !ReferenceEquals(c, self) && (self == null || c.Side != self.Side))
            .OrderBy(c => c.CurrentHp)
            .FirstOrDefault();
        if (picked != null)
        {
            Logger.Log($"[CharBoss] 选靶(玩家侧): self={Name(self)}({self?.Side}) -> {Name(picked)}({picked.Side})");
            return picked;
        }

        // 全员同阵营（斗蛐蛐：对面那队才是真正的对手）→ 退回「真正意义上的敌方」。
        try
        {
            var opp = combat.GetOpponentsOf(self)
                .Where(c => c != null && c.IsAlive && !c.IsDead)
                .OrderBy(c => c.CurrentHp)
                .FirstOrDefault();
            Logger.Log($"[CharBoss] 选靶(对手侧): self={Name(self)}({self?.Side}) -> {Name(opp)}({opp?.Side})");
            if (opp != null) return opp;
        }
        catch { /* 落到下面的竞技场分支 */ }

        // ★ 竞技场那一段已经**提到方法最前面**了（见上面的「选靶(竞技场)」块）：
        //   v0.2.1117 把它放在这里当兜底，结果「锁定玩家」那条先命中 ⇒ 两只 Boss 全在打看戏的真人玩家
        //   且伤害被竞技场结算成 0。所以这里不再重复。

        return null;
    }
}