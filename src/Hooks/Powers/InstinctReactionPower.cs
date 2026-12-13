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

            // ★★ v0.2.1219（用户口径：「我希望她的抽牌仍然保持实时结算，并且不会导致联机不同步」）：
            //   **牌堆操作当场做**（丢 1 + 抽 1，她手里那张立刻换成新抽的），只有「重算计划/意图」看情况推后。
            //   为什么这样不会再分叉：`AfterCardPlayed` 是逐张牌派发、两端顺序完全相同，而丢哪张
            //   （`GrandFinaleSilentScript.DiscardPriority` 是写死的表）、抽到什么（同步牌堆 + 同步洗牌）
            //   都是**纯同步状态**推出来的 ⇒ 两端逐字节一致。
            //   v0.2.1170 复盘时真正会分叉的那一步其实不是牌堆操作，而是 `ReplanFromRealHand`：
            //   它在别人那张牌**还没收尾**时读她的手牌 —— 一端已把这张牌移出手、另一端还在手里
            //   ⇒ 两端算出的计划不同 ⇒ 她那一回合出招段数 8 vs 15。
            //   所以现在是：单人局两件都当场做（压根不涉及同步）；联机局当场改牌堆、把重算
            //   留给她自己回合开始的 `PrepareTurn`（`BossScriptPlanner.Plan` 本来就会按真实手牌算一遍）。
            bool multiplayer = true;
            try { multiplayer = Core.MultiplayerCardSwap.IsMultiplayer(boss); }
            catch { /* 判不出来就按联机处理，最保守 */ }

            SettleOne(boss, SafeEntry(cardPlay.Card));

            // ★★ v0.2.1220（用户：「联机局也都要即时刷新」）：
            //   **两种局都当场重算**计划/意图 —— 盘面/意图在你打出攻击牌的那一刻就变。
            //   仍然安全的原因：牌堆与手牌在两个客户端逐字节一致（丢弃优先级写死的表、
            //   抽牌走同步牌堆/同步洗牌），`ReplanFromRealHand` 只吃这些同步量与同步的剧本数据
            //   ⇒ 同一份输入推同一份计划；v0.2.1170 复盘时两端日志里「丢牌/抽牌逐字一致」，
            //   说明触发次数与结果本来就同步。为防万一，这里打一行「计划段数 before→after」，
            //   下次万一再分叉，两端一比就能立刻看出是哪一侧算出来的段数不同。
            int beforeCount = -1;
            try { beforeCount = boss.Plan.Count; } catch { /* 取不到就算了 */ }
            try { boss.ReplanFromRealHand("本能反应：手牌变了"); }
            catch (Exception e) { Logger.Log("[CharBoss] 本能反应：重规划失败（不影响战斗）: " + e.Message); }
            try
            {
                int afterCount = boss.Plan.Count;
                if (_logs++ < 60)
                    Logger.Log($"[CharBoss] 本能反应：当场重算计划 {beforeCount} → {afterCount} 段" +
                               $"（{(multiplayer ? "联机局" : "单人局")}；两端这一行应当完全一致）");
            }
            catch { /* 忽略 */ }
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

    // ── ★ v0.2.1219：单笔实时结算（用户口径：抽牌必须实时看到）────────────────

    /// <summary>
    /// 结算**一笔**「本能反应」：按丢弃优先级丢 1 张 + 真抽 1 张 + 记账（谋杀/成长用的抽牌数）。
    /// 由 `AfterCardPlayed` **当场**调用 —— 玩家打出攻击牌的那一刻就能看到她手里少一张、多一张。
    /// </summary>
    private void SettleOne(Monsters.CharBossMonster boss, string playedEntry)
    {
        var pcs = boss.Shadow?.PlayerCombatState;
        if (pcs == null) return;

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
        try { InvokeDisplayAmountChanged(); } catch { /* 只是图标 */ }
        if (_logs++ < 60)
            Logger.Log($"[CharBoss] 本能反应：她打出攻击牌「{playedEntry}」的对手出牌 ⇒ 当场丢弃 [{discarded}]、" +
                       $"抽 1 张 [{drawn}]（手牌 {pcs.Hand.Cards.Count}、抽牌堆 {after}、" +
                       $"弃牌堆 {pcs.DiscardPile.Cards.Count}" +
                       (reshuffled ? "、**中途洗牌**" : string.Empty) + $"）第 {_triggers} 次");
    }

    /// <summary>
    /// **兜底**：v0.2.1220 起，人级/联机局都在 `AfterCardPlayed` 里**当场**重算计划了，
    /// 所以这里有笔数的机会几乎为零。留着是因为它只读一个计数、不改任何状态，
    /// 万一某条路径又把结算推后，也不会变成「改了牌堆但意图不更新」。
    /// 调用点：`CharBossMonster.PrepareTurn`（她自己回合开始，两端必经的确定时点）。
    /// </summary>
    internal static void ApplyPending(Monsters.CharBossMonster? boss, bool replan = true)
    {
        try
        {
            var power = boss?.Creature?.GetPower<InstinctReactionPower>();
            if (power == null || power._pending <= 0) return;

            int n = power._pending;
            power._pending = 0;
            if (_logs++ < 60)
                Logger.Log($"[CharBoss] 本能反应：本回合玩家打出 {n} 张攻击牌 ⇒ 她的牌堆已实时改完，" +
                           "现在按真实手牌重算计划/意图（联机口径：牌堆操作当场、重算留到这个确定时点）");

            if (!replan) return;
            try { boss!.ReplanFromRealHand("本能反应：手牌变了"); }
            catch (Exception e) { Logger.Log("[CharBoss] 本能反应：重规划失败（不影响战斗）: " + e.Message); }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：补结算入口异常（不影响战斗）: " + e.Message);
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
