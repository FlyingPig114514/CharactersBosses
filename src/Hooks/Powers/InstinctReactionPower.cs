using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Powers;

/// <summary>
/// 三层 3 号静默猎手「华丽猎」（`SILENT_GRAND_FINALE`）的特殊效果「**本能反应**」
/// （用户 2026-12-03 重做口径）：
///
/// > 本能反应（单体特殊效果）：你每打出一张攻击牌，静默猎手就丢弃 1 张牌并抽 1 张牌。
///
/// ## 实现
/// · 挂在**她**身上（变体的 `SpecialPower`）；Buff、计数显示（= 本场触发次数）。
/// · `AfterCardPlayed` 里判三件事：① 出牌者是**真人玩家**（`Creature.Monster == null`，
///   影子玩家 / 别的 Boss 的牌一律不算）；② 这张牌是**攻击牌**；③ 出牌者是**她锁定的那位**
///   （单体口径 —— 多人局里其余玩家打攻击牌不触发；单人局兜底就是那唯一一位）。
/// · 触发 ⇒ ① 按丢弃优先级丢她手里最高的那张（优先级 0 的永不丢，见
///   `GrandFinaleSilentScript.DiscardPriority`）；② `BossPiles.Draw(pcs, 1)` 真抽一张；
///   ③ `CharBossMonster.ReplanFromRealHand` 按**新的手牌**重算本回合计划并重发意图。
///
/// ⚠ 丢弃/抽取用的是静默牌堆操作（不走原版 `CardPileCmd`），所以「弃牌触发」类遗物
///   （绷带等）第一版**不**补跑；这是有意的取舍，见 `docs/plans/silent-grand-finale-rework.md` §8。
/// </summary>
public sealed class InstinctReactionPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>计数型显示（真正的数字走 `DisplayAmount`）。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool ShouldPlayVfx => false;

    /// <summary>
    /// 本场触发次数。⚠ **不能用 `Amount` 存计数**：`PowerCmd.ModifyAmount` 把它改成 0 时，
    /// 原版 `ShouldRemoveDueToAmount()` 会把整条 power 移除（同一坑见 `BossTemperancePower`）。
    /// </summary>
    private int _triggers;

    /// <summary>
    /// **还没结算的「本能反应」笔数**（★ v0.2.1170）。
    ///
    /// 为什么要有这个（2026-12-09 多人不同步，玩家直指「就是华丽猎」）：
    /// 以前她一被触发就**当场**改她的真实牌堆（丢 1 抽 1）并 `ReplanFromRealHand` 重算计划 ——
    /// 而这一切发生在**别人那张攻击牌的结算过程中间**（`AfterCardPlayed`）。
    /// 那张牌自己还在跑原版伤害/格挡/瓦皮替伤链，我们插在里面改状态，
    /// 两端只要落点差一帧（本地玩家结算得早、远端玩家结算得晚），
    /// 后续她那一回合的**出招段数**就会不一样（实机：同一次出招一端 8 段、另一端 15 段），
    /// 玩家/瓦皮挨的伤害与格挡于是**当场分叉**。
    /// 现在改成：被触发时只**记一笔**，等到**她自己的回合开始**（`PrepareTurn`，两端都会经过的确定时点）
    /// 再一次性补结算 —— 那时别人的牌早就结算完了，且她的计划本来就要重算。
    /// </summary>
    private int _pending;

    public override int DisplayAmount => Math.Clamp(_triggers, 0, 999);

    private static int _logs;
    private static int _skipLogs;

    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner == null || cardPlay?.Card == null) return Task.CompletedTask;

            var boss = Owner.Monster as Monsters.CharBossMonster;
            if (boss == null) return Task.CompletedTask;                  // 这层 buff 只挂在我们自己的 Boss 身上

            var shooter = cardPlay.Card.Owner;
            if (shooter?.Creature == null) return Task.CompletedTask;

            // ① 她自己的牌、以及别的 Boss 的影子玩家的牌，都不算「玩家出牌」
            if (shooter.Creature.Monster != null) return Task.CompletedTask;

            // ② 只认攻击牌
            bool attack = false;
            try { attack = cardPlay.Card.Type == CardType.Attack; } catch { attack = false; }
            if (!attack) return Task.CompletedTask;

            // ③ 单体口径：只数被她锁定的那位
            var victim = ResolveVictim(boss);
            if (victim == null)
            {
                if (_skipLogs++ < 6)
                    Logger.Log("[CharBoss] 本能反应：还没确定锁定目标（玩家尚未到齐）⇒ 这一次先不触发");
                return Task.CompletedTask;
            }
            if (!SamePlayer(victim, shooter))
            {
                if (_skipLogs++ < 12)
                    Logger.Log($"[CharBoss] 本能反应：不触发 {Core.BossLockOn.DescribeTarget(shooter)} 的攻击牌" +
                               $"（她锁定的是 {Core.BossLockOn.DescribeTarget(victim)}）");
                return Task.CompletedTask;
            }

            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null) return Task.CompletedTask;

            // ★★ v0.2.1170（多人不同步：玩家「这次出问题的变量就是华丽猎」）：
            //   这里**不再当场动她的牌堆**。以前是「丢弃 1 张 + 抽 1 张 + 当场重算计划」全在
            //   别人那张攻击牌的结算中间做完 —— 两端落点差一帧，她那一回合的出招段数就不同
            //   （实机同一次出招：一端 8 段、另一端 15 段 ⇒ 玩家/瓦皮的伤害与格挡当场分叉）。
            //   现在只记一笔，等她自己回合开始（`PrepareTurn`，两端必经的确定时点）统一补结算。
            _pending++;
            try { InvokeDisplayAmountChanged(); } catch { /* 只是图标 */ }
            if (_logs++ < 60)
                Logger.Log($"[CharBoss] 本能反应：{Core.BossLockOn.DescribeTarget(shooter)} 打出攻击牌" +
                           $"「{SafeEntry(cardPlay.Card)}」⇒ 记 1 笔（本回合累计 {_pending} 笔待结算，" +
                           "等她回合开始再丢牌/抽牌）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：记账失败（不影响战斗）: " + e.Message);
        }

        return Task.CompletedTask;
    }

    // ── ★ 2026-12-04（用户）：增强华丽猎 —— 「每当她洗牌时，她获得 1 点力量。」 ────────────

    private static int _shuffleLogs;

    /// <summary>
    /// **她洗一次牌 ⇒ 获得 1 点力量**（用户 2026-12-04 给「本能反应」追加的一条）。
    ///
    /// 调用点两处，都是「她真的洗了一次牌」：
    ///   · <see cref="Core.BossPiles"/> 的 `Reshuffle`：抽牌堆抽空 ⇒ 把弃牌堆洗回抽牌堆
    ///     （真牌堆 Boss 的日常洗牌；「本能反应」抽牌、她回合起手抽牌都可能触发）；
    ///   · `CharBossMonster.DoScriptedShuffleAsync`：剧本点名 `ShuffleDrawPile` 的那一次
    ///     （走原版 `CardPileCmd.Shuffle`）。
    ///
    /// ⚠ 用原版 `StrengthPower`（永久力量，跟「斋戒」那张牌同一个 API），**不碰**任何
    ///   「算数字」的钩子（`ModifyHpLoss*` / `Calculate` / `GetDescriptionForPile` 里落真实效果是踩过的坑）。
    /// ⚠ 这里**不**调 `ReplanFromRealHand`：触发它的两条路径（本能反应 / 回合起手抽牌）随后自己会重算，
    ///   在这里再算一次只会重复；而且 `Reshuffle` 可能在算计划的过程里被调到，重入没必要。
    /// </summary>
    public static void OnSheShuffled(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (!Core.GrandFinaleSilentScript.IsGrandFinale(boss)) return;   // 只有华丽猎有这一条
            var creature = boss.Creature;
            if (creature == null || creature.IsDead) return;

            var ctx = new BlockingPlayerChoiceContext();
            _ = MegaCrit.Sts2.Core.Commands.PowerCmd
                    .Apply<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(ctx, creature, 1m, creature, null)
                    .ContinueWith(t => Logger.Log("[CharBoss] 本能反应：洗牌 +1 力量失败: "
                                                  + t.Exception?.GetBaseException().Message),
                                  TaskContinuationOptions.OnlyOnFaulted);

            _shuffleLogs++;
            if (_shuffleLogs <= 40)
            {
                int now = 0;
                try { now = creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(); }
                catch { /* 取不到就不写具体数字 */ }
                Logger.Log($"[CharBoss] 本能反应：她洗了一次牌 ⇒ +1 力量（现在 {now}，本场第 {_shuffleLogs} 次洗牌）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：洗牌加力量异常（不影响战斗）: " + e.Message);
        }
    }

    // ── ★ v0.2.1170：补结算（在她自己回合开始时统一做）──────────────────────────

    /// <summary>
    /// 把「本能反应」攒下的笔数一次性结算掉：每笔 = 按丢弃优先级丢 1 张 + 真抽 1 张，
    /// 全部结算完再重算一次计划/意图。调用点：`CharBossMonster.PrepareTurn`（她自己回合开始）。
    /// </summary>
    internal static void ApplyPending(Monsters.CharBossMonster? boss)
    {
        try
        {
            var power = boss?.Creature?.GetPower<InstinctReactionPower>();
            if (power == null || power._pending <= 0) return;
            power.ApplyPendingInternal(boss!);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：补结算入口异常（不影响战斗）: " + e.Message);
        }
    }

    private void ApplyPendingInternal(Monsters.CharBossMonster boss)
    {
        int n = _pending;
        _pending = 0;
        try
        {
            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null) return;

            for (int i = 0; i < n; i++)
            {
                string discarded = Core.BossPiles.DiscardOneByPriorityWithHooks(
                    boss, pcs, Core.GrandFinaleSilentScript.DiscardPriority, "本能反应");
                int before = pcs.DrawPile.Cards.Count;
                Core.BossPiles.DrawWithHooks(boss, pcs, 1, false, "本能反应");
                int after = pcs.DrawPile.Cards.Count;
                bool reshuffled = after > before;
                string drawn = pcs.Hand.Cards.Count > 0
                    ? SafeEntry(pcs.Hand.Cards[pcs.Hand.Cards.Count - 1])
                    : "?";
                Core.GrandFinaleSilentBrain.NoteDrawn(boss, 1);

                _triggers++;
                if (_logs++ < 60)
                    Logger.Log($"[CharBoss] 本能反应：回合起补结算 {i + 1}/{n} ⇒ 她丢弃 [{discarded}]、抽 1 张 [{drawn}]" +
                               $"（手牌 {pcs.Hand.Cards.Count}、抽牌堆 {after}、弃牌堆 {pcs.DiscardPile.Cards.Count}" +
                               (reshuffled ? "、**中途洗牌**" : string.Empty) + $"）第 {_triggers} 次");
            }

            try { InvokeDisplayAmountChanged(); } catch { /* 只是图标 */ }
            try { boss.ReplanFromRealHand("本能反应：手牌变了"); }
            catch (Exception e) { Logger.Log("[CharBoss] 本能反应：重规划失败（不影响战斗）: " + e.Message); }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：补结算异常（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>这只 Boss 现在锁定的是谁（与 `BossTimeWarpPower` 同一套取法）。</summary>
    private static Player? ResolveVictim(Monsters.CharBossMonster boss)
    {
        try
        {
            var victim = Core.BossLockOn.TargetFor(boss);
            if (victim != null) return victim;
        }
        catch { /* 继续往下兜 */ }

        try
        {
            var victim = Core.BossLockOn.PureVictim(boss, boss?.CombatState);
            if (victim != null) return victim;
        }
        catch { /* 继续往下兜 */ }

        try
        {
            var real = Core.BossLockOn.RealPlayers(boss?.CombatState);
            if (real.Count == 1) return real[0];
        }
        catch { /* 忽略 */ }

        return null;
    }

    /// <summary>这两个 `Player` 是不是同一个人（引用相同 **或** `NetId` 相同）。</summary>
    private static bool SamePlayer(Player? a, Player? b)
    {
        if (a == null || b == null) return false;
        if (ReferenceEquals(a, b)) return true;
        try { return a.NetId != 0UL && a.NetId == b.NetId; }
        catch { return false; }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}
