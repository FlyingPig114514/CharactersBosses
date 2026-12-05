using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// Boss 自己的牌堆操作。
///
/// 为什么不用原版的 <c>CardPileCmd.Draw</c> / <c>Shuffle</c>：那些会走「本地玩家」的动画与 UI 路径，
/// 而 Boss 的牌堆挂在影子 Player 上、没有对应的界面节点。这里直接操作 <see cref="CardPile"/> 的
/// internal 增删（<c>silent: true</c>），只动数据不出动画。
/// </summary>
public static class BossPiles
{
    /// <summary>把手牌全部丢进弃牌堆（回合结束时用）。</summary>
    public static void DiscardHand(PlayerCombatState pcs)
    {
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    /// <summary>
    /// 把手里**除 token 小刀以外**的牌丢掉。
    ///
    /// 为什么单独留一手：静默猎手的剧本每回合会重建手牌，而「袖里乾坤」是在**玩家回合**里
    /// 往她手上塞 3 张小刀的 —— 照原样清空就白塞了（用户设计里那 3 张是要打出来的）。
    /// </summary>
    public static void DiscardHandExceptTokens(PlayerCombatState pcs)
    {
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            if (ShivPlays.IsShiv(card)) continue;
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    /// <summary>抽 N 张；抽牌堆空了就先把弃牌堆洗回去。</summary>
    public static void Draw(PlayerCombatState pcs, int count, Monsters.CharBossMonster? boss = null)
    {
        for (int i = 0; i < count; i++)
        {
            if (pcs.DrawPile.IsEmpty) Reshuffle(pcs, boss);
            if (pcs.DrawPile.IsEmpty) return;

            var card = pcs.DrawPile.Cards[0];
            pcs.DrawPile.RemoveInternal(card, true);
            pcs.Hand.AddInternal(card, -1, true);
        }
    }

    /// <summary>
    /// 把弃牌堆洗回抽牌堆。
    /// ★ 2026-12-04（用户：「每当她洗牌时，她获得 1 点力量」）：这里就是真牌堆 Boss 的「洗牌」，
    ///   所以洗完照会一声 —— 只有华丽猎会真的加力量（<c>InstinctReactionPower.OnSheShuffled</c> 里判变体）。
    ///   <paramref name="boss"/> 允许为 null（老的调用点不需要这个副作用）。
    /// </summary>
    private static void Reshuffle(PlayerCombatState pcs, Monsters.CharBossMonster? boss = null)
    {
        foreach (var card in pcs.DiscardPile.Cards.ToList())
        {
            pcs.DiscardPile.RemoveInternal(card, true);
            pcs.DrawPile.AddInternal(card, -1, true);
        }
        try { Powers.InstinctReactionPower.OnSheShuffled(boss); } catch { /* 忽略 */ }
    }

    // ── 2026-12-03（华丽猎重做成真牌堆 Boss）新增的三个操作 ─────────────────────

    /// <summary>
    /// 把手牌丢进弃牌堆，但**带「保留」关键字的牌留下**（原版回合结束的弃手牌也是这个规则）。
    ///
    /// 为什么要单独一个版本：华丽猎的「华丽收场」没打出去时要留在手里（用户 2026-12-03 口径），
    /// 而 `PrepareTurn` 开头那句 `DiscardHand` 会把它一起丢掉。其它 Boss 仍走原来的
    /// <see cref="DiscardHand"/>，一个字节不变。
    /// </summary>
    public static void DiscardHandKeepingRetain(PlayerCombatState pcs, out int keptCount)
    {
        keptCount = 0;
        foreach (var card in pcs.Hand.Cards.ToList())
        {
            if (HasRetain(card)) { keptCount++; continue; }
            pcs.Hand.RemoveInternal(card, true);
            pcs.DiscardPile.AddInternal(card, -1, true);
        }
    }

    private static bool HasRetain(CardModel? card)
    {
        try { return card?.Keywords != null && card.Keywords.Contains(CardKeyword.Retain); }
        catch { return false; }
    }

    /// <summary>
    /// 按「丢弃优先级」丢掉手里**优先级最高**的那一张（0 = 永不丢），返回它的 entry。
    ///
    /// 用途：华丽猎的特殊效果「本能反应」（你每打出一张攻击牌，她丢 1 抽 1）。
    /// 平局按**手牌顺序**取靠前的那张（确定性 —— 多人局各端算出来的必须是同一张）。
    /// </summary>
    public static string DiscardOneByPriority(PlayerCombatState pcs, Func<string, int> priority)
    {
        try
        {
            var worst = WorstOf(pcs, priority);
            if (worst == null) return "（没有可丢的牌）";

            string name;
            try { name = worst.Id.Entry; } catch { name = "?"; }
            pcs.Hand.RemoveInternal(worst, true);
            pcs.DiscardPile.AddInternal(worst, -1, true);
            return name;
        }
        catch (Exception e)
        {
            Log("按优先级丢牌失败: " + e.Message);
            return "?";
        }
    }

    /// <summary>
    /// 把她的抽牌堆按 <paramref name="order"/>（entry 表）**稳定**排序 —— 下标越小越靠上（先抽到）。
    /// 表里没有的牌（小刀之类后生成的 token）排在最后，保持它们原来的相对顺序。
    ///
    /// 用途：华丽猎的卡组顺序是**设计的一部分**（用户 2026-12-03：「这里的卡牌顺序也是
    /// 每次洗牌后洗入抽牌堆的顺序」）。每回合开始前调一次，就等价于「每次洗牌都按设计顺序」。
    /// </summary>
    public static void OrderDrawPile(PlayerCombatState pcs, IReadOnlyList<string> order)
    {
        try
        {
            if (order == null || order.Count == 0) return;
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < order.Count; i++)
                if (!rank.ContainsKey(order[i])) rank[order[i]] = i;

            var cards = pcs.DrawPile.Cards.ToList();
            if (cards.Count <= 1) return;

            int RankOf(CardModel c)
            {
                try
                {
                    var e = c?.Id.Entry;
                    if (e != null && rank.TryGetValue(e, out var r)) return r;
                }
                catch { /* 忽略 */ }
                return int.MaxValue;
            }

            // OrderBy 是稳定排序 ⇒ 同一张牌出现两次（打击/防御）时保持它们在表里的先后
            var wanted = cards.OrderBy(RankOf).ToList();
            bool same = true;
            for (int i = 0; i < cards.Count && same; i++)
                if (!ReferenceEquals(cards[i], wanted[i])) same = false;
            if (same) return;

            foreach (var card in wanted) pcs.DrawPile.RemoveInternal(card, true);
            foreach (var card in wanted) pcs.DrawPile.AddInternal(card, -1, true);
            Log($"抽牌堆已按设计顺序排好（{wanted.Count} 张）：" +
                $"[{string.Join(",", wanted.Select(c => SafeEntry(c)))}]");
        }
        catch (Exception e)
        {
            Log("排抽牌堆失败: " + e.Message);
        }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 牌堆：" + message); } catch { /* 忽略 */ }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 2026-12-03（用户第 4 条修正）：她的抽牌 / 弃牌要**正常触发**
    //   · 奇巧（`CardKeyword.Sly`：被丢弃时自动打出）
    //   · 绷带（`ToughBandages.AfterCardDiscarded`：每次弃牌获得格挡）
    //   · 速行者（`SpeedsterPower.AfterCardDrawn`：每抽一张对所有敌人 2 点伤害）
    //
    // 为什么不能只搬牌：上面三样全靠**钩子**。而影子玩家不在 `CombatState.Players` 里，
    // 原版 `CardPileCmd` 那条路对她是半残的（还可能建本地玩家的卡牌动画节点）⇒ 仍然用静默搬牌，
    // 但每搬一张就**照原版派发一次同样的钩子**（`Hook.AfterCardDrawn` / `Hook.AfterCardDiscarded`
    // + 她自己的遗物那几层，因为遗物钩子本来就不派发给影子玩家）+ 补一条战斗历史（`CardDrawnEntry`）。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>按丢弃优先级挑出**最该丢**的那张（0 = 永不丢；平局按手牌顺序，确定性）。</summary>
    public static CardModel? WorstOf(PlayerCombatState pcs, Func<string, int> priority)
    {
        CardModel? worst = null;
        int worstPriority = int.MinValue;
        foreach (var card in pcs.Hand.Cards)
        {
            if (card == null) continue;
            string entry;
            try { entry = card.Id.Entry; } catch { continue; }
            int p = priority(entry);
            if (p <= 0) continue;
            if (p > worstPriority) { worstPriority = p; worst = card; }
        }
        return worst;
    }

    /// <summary>
    /// 她**真抽 N 张**（含奇巧/绷带/速行者要的那套钩子）。返回真的进了她手里的那些牌
    /// （给「拦掉原版抽牌后自己补」那条路用 —— 原版调用方要拿到抽到的牌继续算效果）。
    /// <paramref name="boss"/> 用来取「她的生物」与「她的遗物」；拿不到就只搬牌。
    /// </summary>
    public static List<CardModel> DrawWithHooks(Monsters.CharBossMonster? boss, PlayerCombatState pcs, int count,
                                                bool fromHandDraw, string why)
    {
        var drawn = new List<CardModel>();
        if (pcs == null) return drawn;
        for (int i = 0; i < count; i++)
        {
            if (pcs.DrawPile.IsEmpty) Reshuffle(pcs, boss);
            if (pcs.DrawPile.IsEmpty) return drawn;

            var card = pcs.DrawPile.Cards[0];
            pcs.DrawPile.RemoveInternal(card, true);
            pcs.Hand.AddInternal(card, -1, true);
            drawn.Add(card);
            FireDrawn(boss, card, fromHandDraw, why);
        }
        return drawn;
    }

    /// <summary>
    /// 按丢弃优先级丢一张（含奇巧自动打出 / 绷带 / 弃牌钩子）。
    /// 返回丢掉那张的 entry（没有可丢的返回说明串）。
    /// </summary>
    public static string DiscardOneByPriorityWithHooks(Monsters.CharBossMonster? boss, PlayerCombatState pcs,
                                                      Func<string, int> priority, string why)
    {
        try
        {
            var worst = WorstOf(pcs, priority);
            if (worst == null) return "（没有可丢的牌）";

            string name;
            try { name = worst.Id.Entry; } catch { name = "?"; }

            pcs.Hand.RemoveInternal(worst, true);
            pcs.DiscardPile.AddInternal(worst, -1, true);
            FireDiscarded(boss, worst, why);
            return name;
        }
        catch (Exception e)
        {
            Log("按优先级丢牌失败（带钩子版）: " + e.Message);
            return "?";
        }
    }

    /// <summary>派发「她抽到一张牌」：战斗历史 + 钩子 + 她的遗物。</summary>
    private static void FireDrawn(Monsters.CharBossMonster? boss, CardModel card, bool fromHandDraw, string why)
    {
        try
        {
            var combat = boss?.CombatState;
            if (combat == null) return;

            // ① 战斗历史（谋杀按「她本场抽过几张」加伤、自动化、死亡行军都读它）
            try { MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.CardDrawn(combat, card, fromHandDraw); }
            catch (Exception e) { Log("补抽牌历史失败: " + e.Message); }

            // ② 原版钩子（速行者 `SpeedsterPower.AfterCardDrawn` 等就挂在这里）
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Hooks.Hook.AfterCardDrawn(combat, ctx, card, fromHandDraw)
                .ContinueWith(t => Log("AfterCardDrawn 派发异常: " + t.Exception?.GetBaseException().Message),
                              System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);

            // ③ 她自己的遗物（遗物钩子不派发给影子玩家，这里手动补齐）
            FireHerRelicHook(boss, m => m.AfterCardDrawn(ctx, card, fromHandDraw));

            // ④ ★ v0.2.1066（用户：「速行者有的时候不会触发（在触发她的特殊效果时）」）：
            //   速行者是**能力**（`SpeedsterPower`），上面那条 `Hook.AfterCardDrawn` 会调到它，
            //   但原版的条件是（反编译实证）：
            ///   `if (!fromHandDraw && card.Owner.Creature == Owner
            ///        && card.Owner.Creature.CombatState.CurrentSide == card.Owner.Creature.Side)`
            //   ⇒ 两条都可能让原版进不去：① 抽的是**回合起手**那种 `fromHandDraw = true` 的抽牌；
            //   ② 「本能反应」的抽牌发生在**玩家回合**（`CurrentSide == Player`、她在 Enemy 侧）。
            //   而用户看到的「有的时候不触发」正是第 ② 条：她自己回合里由牌抽的能触发，
            //   本能反应抽的一律不触发。
            //   与「绷带」同一个做法（见 `GrantBandagesBlock`）：**只在原版那条进不去时补跑一份**，
            //   不重复结算；`fromHandDraw` 那条也必须照抄 —— **回合起手的手牌刷新不给这份群伤**
            //   （v0.2.1069：用户实测「她的回合结束时怎么有 3×3 的伤害」，根因就是这里漏了 `!fromHandDraw`）。
            GrantSpeedsterDamage(boss, card, fromHandDraw, why);
        }
        catch (Exception e) { Log("派发抽牌钩子失败: " + e.Message); }
    }

    /// <summary>
    /// 速行者（`SpeedsterPower`）的**影子玩家补跑**：她每抽 1 张牌 ⇒ 对所有玩家造成 `层数` 点无来源伤害。
    ///
    /// 反编译 `SpeedsterPower.AfterCardDrawn`：
    /// <code>
    /// if (!fromHandDraw &amp;&amp; card.Owner.Creature == Owner
    ///     &amp;&amp; card.Owner.Creature.CombatState.CurrentSide == card.Owner.Creature.Side)
    ///     await CreatureCmd.Damage(ctx, CombatState.HittableEnemies, Amount, ValueProp.Unpowered, Owner);
    /// </code>
    /// ⇒ 原版只在「**非回合起手**的抽牌 + 她那一侧行动时」结算；「本能反应」在她的对手回合抽牌
    /// ⇒ 永远不结算。这里补上缺的那一半：条件与原版**互补**，不会双重结算。
    ///
    /// ★ v0.2.1069（用户：「为什么她的回合结束时会有 3×3 的伤害？你让她回合开始时的抽牌也触发速行者了？」）：
    ///   上一版漏抄了 `!fromHandDraw` ⇒ 她每回合**起手抽 3 张**（那 3 张是按 `fromHandDraw = true` 抽的）
    ///   也各打了 3 点，于是她回合结束时（= 玩家回合开始时刷新手牌的那一刻）冒出「3×3」。
    ///   现在照抄那一条：`fromHandDraw` 的抽牌**不给**这份群伤，只有真的「在回合中因为牌/触发而抽」的才算。
    ///
    /// ⚠ `HittableEnemies` 要**强制按「她出手」解析**（= 玩家侧全体）：本能反应发生在玩家回合，
    ///   默认语义会把「敌方」解析成她自己那一侧（同一坑见 `BossPotions.DrinkAsync`）。
    /// </summary>
    private static void GrantSpeedsterDamage(Monsters.CharBossMonster? boss, CardModel card,
                                            bool fromHandDraw, string why)
    {
        try
        {
            // ① 原版对「回合起手」这类抽牌**明确不结算**（`!fromHandDraw`）⇒ 跟着不算
            if (fromHandDraw) return;

            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive) return;

            var combat = creature.CombatState;
            if (combat == null) return;
            // ② 原版那条能跑 ⇒ 交给原版，绝不重复
            if (combat.CurrentSide == creature.Side) return;

            var power = creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.SpeedsterPower>();
            if (power == null) return;

            int amount = 0;
            try { amount = (int)power.Amount; } catch { amount = 0; }
            if (amount <= 0) amount = 3;                    // 取不到层数时的兜底（速行者本体就是 3）

            // ★★ v0.2.1079（用户：「能不能从根上解决」）：**不再借用全局翻侧开关**。
            //   这条效果要打的是「所有真人玩家」，那就直接把玩家列表算出来传进去 ——
            //   既不需要翻 `HittableEnemies`、也不会因为谁忘了复位而污染玩家自己的牌
            //   （玩家 2026-12-03：「大限已至」把伤害算成了玩家自己的灾厄层数，正是全局开关被污染的样子）。
            var targets = new List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
            try
            {
                foreach (var player in Core.BossLockOn.RealPlayers(combat))
                {
                    var c = player?.Creature;
                    if (c != null && c.IsAlive && !ReferenceEquals(c, creature)) targets.Add(c);
                }
            }
            catch { /* 取不到就走下面的兜底 */ }

            if (targets.Count == 0)
            {
                // 兜底：退回原版语义（这一条只在「拿不到真人玩家列表」时才会走到）
                try
                {
                    foreach (var c in combat.HittableEnemies)
                        if (c != null && c.IsAlive && !ReferenceEquals(c, creature)) targets.Add(c);
                }
                catch { /* 忽略 */ }
            }
            if (targets.Count == 0)
            {
                Log($"速行者：{SafeEntry(card)} 抽上来时找不到可命中的玩家 ⇒ 这份群伤这次不结算");
                return;
            }

            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                    ctx, targets, amount, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, creature)
                .ContinueWith(t => Log("速行者群伤异常: " + t.Exception?.GetBaseException()),
                              System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
            Log($"速行者：她抽到 {SafeEntry(card)} ⇒ 对 {targets.Count} 名玩家各 {amount} 点群伤" +
                $"（{why}；原版那条只在她自己回合、且非回合起手时结算，这里是影子玩家补跑）");
        }
        catch (Exception e) { Log("速行者补跑失败: " + e.Message); }
    }

    /// <summary>派发「她被丢掉一张牌」：钩子 + 她的遗物 + 奇巧自动打出。</summary>
    private static void FireDiscarded(Monsters.CharBossMonster? boss, CardModel card, string why)
    {
        try
        {
            var combat = boss?.CombatState;
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();

            // ① 原版钩子（弃牌类能力）
            if (combat != null)
            {
                _ = MegaCrit.Sts2.Core.Hooks.Hook.AfterCardDiscarded(combat, ctx, card)
                    .ContinueWith(t => Log("AfterCardDiscarded 派发异常: " + t.Exception?.GetBaseException().Message),
                                  System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
            }

            // ② 她的遗物（绷带 `ToughBandages.AfterCardDiscarded` 就挂在这里）
            FireHerRelicHook(boss, m => m.AfterCardDiscarded(ctx, card));
            // ②′ 绷带**影子玩家专属补跑**（用户 2026-12-03 第 B 条口径）：
            //    原版绷带的条件是 `card.Owner == Owner && Owner.Creature.Side == CurrentSide`
            //    ⇒ 只在「她自己那一侧行动时」给格挡；而「本能反应」发生在**你的回合**里，条件不成立。
            //    用户口径：「她每次弃牌都给格挡，但**她自己回合结束时的弃牌不算**」
            //    ⇒ 这里直接补一份（回合结束时走的是 `DiscardHand*`，那条路根本不调本方法 ⇒ 天然不算）。
            GrantBandagesBlock(boss, card);

            // ③ 奇巧（`CardKeyword.Sly`）：被丢弃时**自动打出**
            if (IsSly(card))
            {
                // ⚠ 必须给**目标**并且 `skipCardPileVisuals: true`：影子玩家没有对应的卡牌节点，
                //   原版 AutoPlay 在搬牌/找 UI 那步会 NRE（v0.2.1064 实测：
                //   `奇巧自动打出异常: Object reference not set to an instance of an object`，
                //   于是「触不可及」被丢掉却没自动打出、也没拿到格挡）。
                MegaCrit.Sts2.Core.Entities.Creatures.Creature? target = null;
                try { target = BossPlanner.ChooseTarget(boss!, card); } catch { /* 无目标就传 null */ }
                _ = MegaCrit.Sts2.Core.Commands.CardCmd.AutoPlay(
                        ctx, card, target, MegaCrit.Sts2.Core.Entities.Cards.AutoPlayType.SlyDiscard,
                        skipXCapture: false, skipCardPileVisuals: true)
                    .ContinueWith(t => Log("奇巧自动打出异常: " + t.Exception?.GetBaseException()),
                                  System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                Log($"奇巧：{SafeEntry(card)} 被丢弃 ⇒ 自动打出（{why}；目标={(target != null ? "有" : "无")}）");
            }
        }
        catch (Exception e) { Log("派发弃牌钩子失败: " + e.Message); }
    }

    private static bool IsSly(CardModel card)
    {
        try
        {
            if (card.Keywords != null && card.Keywords.Contains(CardKeyword.Sly)) return true;
            return card.IsSlyThisTurn;
        }
        catch { return false; }
    }

    /// <summary>
    /// 绷带（`ToughBandages`）的影子玩家补跑：她弃一张牌就给格挡。
    ///
    /// 原版条件（反编译）：`card.Owner == Owner && Owner.Creature.Side == CurrentSide`
    /// ⇒ 只在「她自己那一侧行动时」给；而「本能反应」在**你的回合**里触发，条件不成立。
    /// 用户 2026-12-03 口径：「她每次弃牌都给格挡，但**她自己回合结束时的弃牌不算**」。
    /// 回合结束那条路走 `DiscardHand*`（不调 <see cref="FireDiscarded"/>）⇒ 天然不算。
    /// </summary>
    private static void GrantBandagesBlock(Monsters.CharBossMonster? boss, CardModel card)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive) return;
            var relics = boss!.Shadow?.Relics;
            if (relics == null) return;

            for (int i = 0; i < relics.Count; i++)
            {
                if (relics[i] is not MegaCrit.Sts2.Core.Models.Relics.ToughBandages bandages) continue;

                decimal amount = 0m;
                try { amount = bandages.DynamicVars["Block"].BaseValue; } catch { amount = 0m; }
                if (amount <= 0m) amount = 3m;                  // 取不到数值时的兜底（塔1/塔2 都是 3）

                var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
                _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(
                        creature, amount, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, null)
                    .ContinueWith(t => Log("绷带给格挡异常: " + t.Exception?.GetBaseException()),
                                  System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
                Log($"绷带：她弃掉 {SafeEntry(card)} ⇒ +{amount} 格挡" +
                    "（影子玩家补跑；她回合结束的弃牌不给，按用户口径）");
                return;
            }
        }
        catch (Exception e) { Log("绷带补跑失败: " + e.Message); }
    }

    /// <summary>把她每一个遗物模型的某个钩子跑一遍（没装那个遗物自然什么都不会发生）。</summary>
    private static void FireHerRelicHook(Monsters.CharBossMonster? boss,
        Action<MegaCrit.Sts2.Core.Models.AbstractModel> call)
    {
        try
        {
            var relics = boss?.Shadow?.Relics;
            if (relics == null) return;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic is MegaCrit.Sts2.Core.Models.AbstractModel model)
                {
                    try { call(model); } catch { /* 单个遗物失败不影响其它 */ }
                }
            }
        }
        catch (Exception e) { Log("跑她遗物钩子失败: " + e.Message); }
    }
}
