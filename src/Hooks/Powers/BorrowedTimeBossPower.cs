using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Powers;

/// <summary>
/// 第三幕「根除骨」的特殊效果「**预借时间**」。
///
/// 用户设计：**你每花费 10 能量**，你本回合所有牌的耗能就增加 1 能量（＝给玩家 1 层原版
/// <see cref="BorrowedTimePower"/>），并使亡灵契约师获得 1 能量（她带冰淇淋，多余能量会存到下回合）。
/// **累计触发、可触发多次、回合内可叠加**。
///
/// 实现：Boss 身上的 Power 能看到玩家出牌，所以在 <see cref="AfterCardPlayed"/> 里
/// 按这张牌的**耗能**累加；每满 10 点就结算一次（while 循环，花 20 点就结算两次）。
/// 累加是「跨回合累计」的 —— 用户说的是"每花费 10 能量"，没有说每回合清零。
/// </summary>
public sealed class BorrowedTimeBossPower : PowerModel
{
    private const int Threshold = 10;

    /// <summary>
    /// ★ 2026-11-13（恐惧模式「预借时间」）：正常门槛 **10** 点能量，
    /// **恐惧模式 6** 点（用户设计表原文：「你每花 6 能量 ⇒ 你本回合所有牌 +1 费，且她 +1 能量」）。
    /// 「玩家本回合所有牌 +1 费 + 她 +1 能量」本来就已在正常模式实现了 ⇒ 恐惧版落在**门槛更低**上。
    /// </summary>
    private const int ThresholdDread = 6;

    /// <summary>这一模式下的实际门槛。</summary>
    private static int ThresholdNow => Core.DreadMode.IsActive ? ThresholdDread : Threshold;

    // ─────────────────────────────────────────────────────────────────────
    // 给「根除骨」的自制 BGM 用的两个只读读数（v0.2.1336）
    //
    // 用户 2026-12-17：音乐要按「预借时间」的**计数**叠声部（正常 10~7 / 6~4 / 3~1 / 触发，
    // 恐惧 6~5 / 4~3 / 2~1 / 触发），触发时来一记重音并锁住「触发」声部到该玩家回合结束。
    // ⚠ 判据必须是**我们自己的记账 / 触发事件** —— 用户明确要求**不要**去看玩家身上有没有
    //   「预借时间」debuff（玩家可以自己打出预借时间拿到那个 debuff）。
    //
    // `MusicCountdown` = 状态栏图标上那个数字（**还差多少点能量**；= 离触发最近的那位玩家的余量，
    // 与 `SyncIconAmount()` 同口径 ⇒ 两端天然一致）；`MusicThreshold` = 这一模式下的门槛（10 / 6）。
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>BGM 用的计数：还差多少点能量触发（0 = 还没算过，按门槛算）。</summary>
    internal static int MusicCountdown = 10;

    /// <summary>BGM 用的门槛（正常 10 / 恐惧 6）。</summary>
    internal static int MusicThreshold = 10;

    public override PowerType Type => PowerType.Buff;

    /// <summary>Counter：状态栏图标上会显示一个数字 —— 就是「还差多少能量她回费」。</summary>
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool ShouldPlayVfx => false;

    /// <summary>
    /// 挂上去的那一刻把图标数字刷成 10。原版按 Apply 的 amount 先写 1 → 进入战斗时状态栏
    /// 显示「1」，但这里语义是「还差 10 点能量」（用户实测：刚进战斗应该显示 10）。
    /// </summary>
    public override Task AfterApplied(MegaCrit.Sts2.Core.Entities.Creatures.Creature applier,
                                      MegaCrit.Sts2.Core.Models.CardModel cardSource)
    {
        try { SetAmount(ThresholdNow, true); } catch { /* 忽略 */ }
        // v0.2.1336：刚挂上去 = 还没人花过能量 ⇒ 给根除骨的 BGM 公布「满格」，
        // 否则上一场留下的旧值（可能只剩 1 点 / 恐惧门槛 6）会让声部一开场就选错档。
        MusicCountdown = ThresholdNow;
        MusicThreshold = ThresholdNow;
        return Task.CompletedTask;
    }

    /// <summary>
    /// 每个玩家各自已经累计花掉多少点能量（图标上的数字，**从 0 数到 10**，到 10 就结算并留余数）。
    ///
    /// 多人「每玩家版」（设计见 multiplayer-lockon.md §阶段 4）：能量是各花各的，
    /// 所以门槛也必须各算各的 —— 两个人各花 6 点不该凑成一次触发。
    /// 单人（只有一条记录）时行为与原来完全一致。
    /// </summary>
    private readonly System.Collections.Generic.Dictionary<ulong, int> _spentByNetId = new();

    /// <summary>
    /// ★★★ v0.2.1750（用户 2026-12-30）：「预借时间」在**竞技场里对面是原版怪**时的累计
    /// （原版怪没有手牌/能量 ⇒ 上面那条「玩家出牌」的记账永远不动）。
    /// 键是那只怪的 `CombatId`，值是它**累计的意图费用**（`ArenaIntentCost`：基础 1/1.5/2 + 修正 + 复合 +1，休眠 0）。
    /// </summary>
    private readonly System.Collections.Generic.Dictionary<uint, decimal> _spentByArenaMonster = new();

    /// <summary>原版怪打出一招 ⇒ 把这一招的「意图费用」记进预借时间（由 `Patches/ArenaIntentSpendPatch` 调）。</summary>
    internal void NoteArenaOpponentSpend(Creature? monster, decimal cost)
    {
        try
        {
            if (monster == null || Owner == null) return;
            if (cost <= 0m) return;

            uint id = monster.CombatId ?? 0u;
            decimal spent = (_spentByArenaMonster.TryGetValue(id, out var prev) ? prev : 0m) + cost;

            int threshold = ThresholdNow;
            int times = 0;
            while (spent >= threshold) { spent -= threshold; times++; }
            _spentByArenaMonster[id] = spent;

            SyncIconAmount();                       // 图标数字跟着走（还差多少点触发）

            if (times > 0)
            {
                Flash();
                Logger.Log($"[CharBoss] 预借时间（原版怪意图费用）：{monster.Name} 这一招 {cost} 点 ⇒ 累计满 {threshold} ×{times}" +
                           $" ⇒ 它 +{times} 层预借时间（原版怪 ⇒ 眩晕一回合），亡灵契约师 +{times} 能量");
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(SettleArenaAsync(monster, times));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 预借时间（原版怪意图费用）结算失败: " + e.Message);
        }
    }

    /// <summary>真正发下去：给那只原版怪「预借时间」（⇒ 眩晕一回合）、给根除骨 +N 能量、再重算根除段数。</summary>
    private async Task SettleArenaAsync(Creature monster, int times)
    {
        try
        {
            var ctx = new BlockingPlayerChoiceContext();
            for (int i = 0; i < times; i++)
            {
                await PowerCmd.Apply<BorrowedTimePower>(ctx, monster, 1m, Owner, null, false);
                var bossPlayer = Owner?.Player;
                if (bossPlayer != null) await PlayerCmd.GainEnergy(1m, bossPlayer);
            }
            await RefreshXCostIntents();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 预借时间（原版怪意图费用）发放失败: " + e.Message);
        }
    }


    /// <summary>
    /// 取某玩家当前的累计值（没有就是 0）。
    ///
    /// ★★ 2026-12-12（玩家反馈 checksum 612/2/3/42 全部只差 `BORROWED_TIME_BOSS_POWER` 的 Amount，
    ///   `5 vs 1` ⇒ 两端累计出来的「已花能量」一个 5 一个 9）：**键必须用 NetId**。
    ///   以前用 `Player` 引用做键 —— 引用是**本机对象**，重连/影子玩家/顺序不同都可能让同一个玩家落到
    ///   不同槽位，`SyncIconAmount` 取「离触发最近的那个」就会算出不同的数字，而 Amount 是**进校验和**的。
    /// </summary>
    private int SpentOf(ulong netId) => _spentByNetId.TryGetValue(netId, out int v) ? v : 0;

    /// <summary>状态栏图标上的数字 = **离触发最近的那个玩家**还差多少点能量。</summary>
    private void SyncIconAmount()
    {
        try
        {
            int best = ThresholdNow;          // 默认显示满格（还没有人开始攒）
            foreach (var kv in _spentByNetId)
            {
                int remain = Math.Clamp(ThresholdNow - kv.Value, 1, ThresholdNow);
                if (remain < best) best = remain;
            }
            // v0.2.1750：竞技场里对面是原版怪时，把它的「意图费用」累计也算进图标
            foreach (var kv in _spentByArenaMonster)
            {
                int remain = Math.Clamp(ThresholdNow - (int)Math.Floor(kv.Value), 1, ThresholdNow);
                if (remain < best) best = remain;
            }
            SetAmount(best, true);
            // v0.2.1336：把「还差多少点能量 + 当前门槛」公布给根除骨的 BGM（它按这个叠声部）
            MusicCountdown = best;
            MusicThreshold = ThresholdNow;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>数量为 0 时别让原版把这条特殊效果移除掉（它要一直挂在状态栏上，从 0 开始数）。
    /// <c>PowerModel.ShouldRemoveDueToAmount()</c> 不是 virtual，覆盖不了 → 改成显示 <c>1 + _spent</c>… 
    /// 不行，那会污染读数；所以采用「数量永远 ≥ 1」的做法：0 时显示 1，其余显示真实值。</summary>

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner == null || cardPlay?.Card == null) return;

            // ★★ 2026-12-12（玩家反馈：四批分叉只差 `BORROWED_TIME_BOSS_POWER` 的 Amount，5 vs 1）。
            //   根因：这个记账器以前混用了**一堆本机判断**，而 Amount 是**进校验和**的 ⇒ 两端一抖就分叉。
            //   现在只吃「同步值」，一项本机判断都不留：
            //     · `cardPlay.IsFirstInSeries`（= 同步的 `PlayIndex == 0`）⇒ 重放系列只算第一次
            //       （以前用「CardModel 实例 + 本机回合号」的字典去重，实例/回合号都可能两端不同）；
            //     · `cardPlay.Resources.EnergySpent`（同步、init-only）⇒ 真正花掉的能量；
            //       自动打出 / 重放 / 0 费牌本来就是 0 ⇒ **不需要再看 `IsAutoPlay`**，
            //       以前那个 `IsAutoPlay` 跳过就是差 4 点的那一刀（一端当自动打出跳过、另一端照常计）；
            //     · **不再退回牌面耗能** `CostOf(card)`：那个回退把「实际花 0」和「牌面 4 费」混为一谈，
            //       而 `GetAmountToSpend()` 的取值时机两端也可能不同；
            //     · 玩家身份/键一律用 **NetId**（`Player` 引用不是同步量）。
            if (!cardPlay.IsFirstInSeries)
            {
                if (_skipLogs++ < 20)
                {
                    Logger.Log($"[CharBoss] 预借时间：{cardPlay.Card.Id.Entry} 是**重放**系列的第 " +
                               $"{cardPlay.PlayIndex + 1}/{cardPlay.PlayCount} 次 ⇒ 只算第一次（重放不花能量）");
                }
                return;
            }

            var actor = CharacterBosses.Core.GameCompat.ActorOf(cardPlay);
            if (actor == null) return;
            if (ReferenceEquals(actor.Creature, Owner)) return;      // 只统计玩家的花费

            // **对应型**（多人）：只统计「锁定这只 Boss」的真人玩家的花费
            //（单人恒为 true；其它 Boss 影子 Player 的出牌一律不算）
            // ★ 2026-12-12：不适用时也落一行（限流）—— 若这条闸门两端判定不同，
            //   就会一端计、一端不计（那正是「差 4 点」的另一种可能），有日志才好定性。
            if (!Core.BossLockOn.SpecialEffectAppliesTo(Owner.Monster as Monsters.CharBossMonster, actor))
            {
                if (_gateLogs++ < 40)
                {
                    ulong skipNet = 0;
                    try { skipNet = actor.NetId; } catch { skipNet = 0; }
                    Logger.Log($"[CharBoss] 预借时间：P#{skipNet:x6} 的出牌不计入（他没锁定这只 Boss）" +
                               $" —— {cardPlay.Card.Id.Entry}");
                }
                return;
            }

            int cost = 0;
            try { cost = Math.Max(0, cardPlay.Resources.EnergySpent); } catch { cost = 0; }
            if (cost <= 0) return;          // 自动打出 / 重放 / 0 费牌：本来一分能量都没花

            ulong netId = 0;
            try { netId = actor.NetId; } catch { netId = 0; }

            int spent = SpentOf(netId) + cost;

            int times = 0;
            var ctx = new BlockingPlayerChoiceContext();
            while (spent >= ThresholdNow)
            {
                spent -= ThresholdNow;
                times++;

                // 给玩家 1 层原版「预借时间」：本回合所有牌耗能 +1（可叠加）
                await PowerCmd.Apply<BorrowedTimePower>(ctx, actor.Creature, 1m, Owner, null, false);

                // 亡灵契约师获得 1 能量（冰淇淋会把它存到下回合）
                var bossPlayer = Owner.Player;
                if (bossPlayer != null) await PlayerCmd.GainEnergy(1m, bossPlayer);

                // 她多 1 点能量 → 「根除」这种 X 费牌的 X（＝段数）跟着变，意图必须重算，
                // 否则手牌栏里还是按原来的能量画的段数（用户实测：要重新计算根除的段数）。
                await RefreshXCostIntents();
            }
            _spentByNetId[netId] = spent;

            // 图标上的数字 = **还差多少点能量**（10 → 1 倒计时，到 0 就结算并重置回 10）
            SyncIconAmount();

            // ★ 2026-12-12：记账行（两端逐字可比）—— 下次谁多算/少算，一贴日志就看得见。
            if (_bookLogs++ < 120)
            {
                int amount = 0;
                try { amount = (int)Amount; } catch { amount = -1; }
                Logger.Log($"[CharBoss] 预借时间记账：P#{netId:x6} {cardPlay.Card.Id.Entry} " +
                           $"EnergySpent={cost} 自动={cardPlay.IsAutoPlay} 序={cardPlay.PlayIndex + 1}/{cardPlay.PlayCount} " +
                           $"⇒ 累计={spent} 图标={amount}");
            }
            if (times > 0)
            {
                Flash();
                Logger.Log($"[CharBoss] 预借时间：玩家花费满 {ThresholdNow} 点能量 ×{times} → 玩家 +{times} 层预借时间，" +
                           $"亡灵契约师 +{times} 能量（该玩家本轮已花 {spent}）");
                // ★ v0.2.1336：根除骨的 BGM —— 触发时一记**重音**，并把这个玩家回合剩余的声部锁到「触发」。
                //   判据就是这里的 `times > 0`（我们自己的触发事件），**不看**玩家身上的预借时间 debuff。
                try { CharacterBosses.Core.EradicateBgm.OnBorrowedTimeTriggered(times); }
                catch { /* BGM 失败绝不影响战斗 */ }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 预借时间触发失败: " + e.Message);
        }
    }

    /// <summary>重放/自动打出的跳过次数（只为日志限流）。</summary>
    private int _skipLogs;

    /// <summary>记账行条数上限（纯诊断）。</summary>
    private int _bookLogs;

    /// <summary>「没锁定这只 Boss ⇒ 不计」的诊断行上限。</summary>
    private int _gateLogs;

    /// <summary>
    /// 她刚拿到 1 点能量 → 重算意图。为什么必须重算：意图是**玩家回合开始时**算好的，
    /// 而「根除」是 X 费牌，X＝打出时花掉的全部剩余能量，也等于**伤害段数**。
    /// 这笔 +1 能量发生在规划之后，不重算的话手牌栏还按旧的段数画（用户实测）。
    /// </summary>
    private async Task RefreshXCostIntents()
    {
        try
        {
            if (Owner?.Monster is not Monsters.CharBossMonster boss) return;
            boss.RefreshPlannedIntents();
            UI.BossHandUi.RefreshForce(boss);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 预借时间：重算意图失败: " + e.Message);
        }
        await Task.CompletedTask;
    }
}
