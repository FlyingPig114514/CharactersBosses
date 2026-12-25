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
/// （用户 2026-12-03 重做口径；**2026-12-14 追加两条**，v0.2.1249；**2026-12-14 再改一条**，v0.2.1250）：
///
/// > 本能反应（单体特殊效果）：战斗开始时，你获得 1 层无尽刀刃（恐惧模式 2 层）。
/// > 你每打出一张攻击牌，静默猎手就丢弃 1 张牌并抽 1 张牌。
/// > 以此法抽或丢弃卡牌被视为在她回合内抽或丢弃卡牌。
/// > 每当静默猎手打出华丽收场时，将三张小刀加入所有玩家的弃牌堆。**恐惧模式改为抽牌堆。**
///
/// ★ v0.2.1250（用户 2026-12-14「另外把那个洗牌获得力量删了」）：
///   这里**原本还有一条**「每当她洗牌时，她获得 1 点力量」（`OnSheShuffled`）—— **已整条删除**，
///   见本文件 `// ── ★ v0.2.1250` 那段说明。现在她的洗牌**不产生任何效果**。
///
/// ## 实现
/// · 挂在**她**身上（变体的 `SpecialPower`）；Buff，**不显示数字**
///   （v0.2.1237 起 `StackType = None`，触发次数只进日志 —— 用户口径「特殊效果似乎不需要计数」）。
/// · ★ v0.2.1249 **战斗开始**：`GrantInfiniteBladesAtCombatStart`（由 `BossHookBridge.FireCombatStart` 调）
///   ⇒ **被她锁定的那位真人玩家**获得 1 层（恐惧 2 层）原版 `InfiniteBladesPower`
///   （= 每层每回合 1 张小刀）。
/// · `AfterCardPlayed` 里判三件事：① 出牌者是**真人玩家**（`Creature.Monster == null`，
///   影子玩家 / 别的 Boss 的牌一律不算）；② 这张牌是**攻击牌**；③ 出牌者是**她锁定的那位**
///   （单体口径 —— 多人局里其余玩家打攻击牌不触发；单人局兜底就是那唯一一位）。
/// · 触发 ⇒ ① 按丢弃优先级丢她手里最高的那张（优先级 0 的永不丢，见
///   `GrandFinaleSilentScript.DiscardPriority`）；② `BossPiles.Draw(pcs, 1)` 真抽一张；
///   ③ `CharBossMonster.ReplanFromRealHand` 按**新的手牌**重算本回合计划并重发意图。
/// · ★ v0.2.1249 **华丽收场**：`GrandFinaleSilentScript.GiveShivsAfterGrandFinaleAsync`
///   （由 `CharBossMonster.PlayOne` 在她那一手结算完之后调）⇒ **所有真人玩家**的弃牌堆各 +3 张「小刀」；
///   ★ v0.2.1250：**恐惧模式**改成塞进**抽牌堆顶部**（`PileType.Draw` + `CardPilePosition.Top`）。
/// · 「以此法抽或丢弃卡牌被视为在她回合内」这句是**给玩家的警告**（用户 2026-12-14：
///   「**目前该效果已经实现，就不用改了**」）—— 它对应的就是下面这段：她的抽/弃都走
///   `BossPiles.DrawWithHooks` / `BossPiles.FireDiscarded`，照原版派发 `Hook.AfterCardDrawn` /
///   `Hook.AfterCardDiscarded` + 她的遗物钩子 ⇒ 速行者（每抽 1 张群伤）/ 奇巧（弃牌自动打出）/
///   绷带（弃牌给格挡）在**玩家回合**里一样触发。**这一段逻辑这次一个字都没改。**
///
/// ⚠ 丢弃/抽取用的是静默牌堆操作（不走原版 `CardPileCmd`），所以「弃牌触发」类遗物
///   （绷带等）第一版**不**补跑；这是有意的取舍，见 `docs/plans/silent-grand-finale-rework.md` §8。
///   ★ v0.2.1249 现状：`BossPiles.GrantBandagesBlock` 会补（她进阶 8 起才带绷带），
///   她的**基础**遗物已经换成斗篷扣（回合结束那一笔，走 `CloakClaspPlays`）。
/// </summary>
public sealed class InstinctReactionPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>
    /// ★ v0.2.1237（用户口径：「她的**特殊效果似乎不需要计数**吧？」）：
    /// 改成 <see cref="PowerStackType.None"/> ⇒ **图标上不再显示任何数字**。
    ///
    /// 反编译依据（`MegaCrit.Sts2.Core.Nodes.Combat.NPower._Ready`，0.111 / 0.113 / 0.115 一致）：
    /// <code>
    /// _amountLabel.SetTextAutoSize(
    ///     (Model.StackType == PowerStackType.Counter) ? Model.DisplayAmount.ToString() : string.Empty);
    /// </code>
    /// ⇒ `PowerStackType` 一共只有 `None / Counter / Single` 三个值，**只有 `Counter` 会画数字**，
    ///   `None` 与 `Single` 都是空白。这里取口径最直白的 `None`（`Counter` 还额外有一条
    ///   「`Counter && AllowNegative && amount &lt; 0` ⇒ 按 Debuff 上色」的分支，`None` 不参与）。
    ///   参考：原版「壁垒」（`BarricadePower`）/「混乱」（`ConfusedPower`）这类**不显示数字**的
    ///   buff 用的是 `Single`；两者在这条渲染上等价（PowerCmd 完全不读 `StackType`，只影响显示）。
    /// </summary>
    public override PowerStackType StackType => PowerStackType.None;

    public override bool ShouldPlayVfx => false;

    /// <summary>
    /// 本场触发次数 —— ★ v0.2.1237 起**只作日志统计**，不进 UI（不再覆盖 `DisplayAmount`）。
    /// ⚠ **不能用 `Amount` 存计数**：`PowerCmd.ModifyAmount` 把它改成 0 时，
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

    private static int _logs;
    private static int _skipLogs;

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner == null || cardPlay?.Card == null) return;

            var boss = Owner.Monster as Monsters.CharBossMonster;
            if (boss == null) return;                  // 这层 buff 只挂在我们自己的 Boss 身上

            var shooter = cardPlay.Card.Owner;
            if (shooter?.Creature == null) return;

            // ① 她自己的牌、以及别的 Boss 的影子玩家的牌，都不算「玩家出牌」
            if (shooter.Creature.Monster != null) return;

            // ② 只认攻击牌
            bool attack = false;
            try { attack = cardPlay.Card.Type == CardType.Attack; } catch { attack = false; }
            if (!attack) return;

            // ③ 单体口径：只数被她锁定的那位
            var victim = ResolveVictim(boss);
            if (victim == null)
            {
                if (_skipLogs++ < 6)
                    Logger.Log("[CharBoss] 本能反应：还没确定锁定目标（玩家尚未到齐）⇒ 这一次先不触发");
                return;
            }
            if (!SamePlayer(victim, shooter))
            {
                if (_skipLogs++ < 12)
                    Logger.Log($"[CharBoss] 本能反应：不触发 {Core.BossLockOn.DescribeTarget(shooter)} 的攻击牌" +
                               $"（她锁定的是 {Core.BossLockOn.DescribeTarget(victim)}）");
                return;
            }

            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null) return;

            // ★★ v0.2.1219（用户口径：「我希望她的抽牌仍然保持实时结算，并且不会导致联机不同步」）：
            //   **牌堆操作当场做**（丢 1 + 抽 1，她手里那张立刻换成新抽的），只有「重算计划/意图」看情况推后。
            //   为什么这样不会再分叉：`AfterCardPlayed` 是逐张牌派发、两端顺序完全相同，而丢哪张
            //   （`GrandFinaleSilentScript.DiscardPriority` 是写死的表；v0.2.1237 起外面再包一层
            //   `PriorityFuncFor(boss)`，只多两条**同步判据**：她本场是否打过这张 + `boss.TurnNumber`，
            //   两者都是同步状态 ⇒ 两端算出来的仍是同一张）、抽到什么（同步牌堆 + 同步洗牌）
            //   都是**纯同步状态**推出来的 ⇒ 两端逐字节一致。
            //   v0.2.1170 复盘时真正会分叉的那一步其实不是牌堆操作，而是 `ReplanFromRealHand`：
            //   它在别人那张牌**还没收尾**时读她的手牌 —— 一端已把这张牌移出手、另一端还在手里
            //   ⇒ 两端算出的计划不同 ⇒ 她那一回合出招段数 8 vs 15。
            //   所以现在是：单人局两件都当场做（压根不涉及同步）；联机局当场改牌堆、把重算
            //   留给她自己回合开始的 `PrepareTurn`（`BossScriptPlanner.Plan` 本来就会按真实手牌算一遍）。
            bool multiplayer = true;
            try { multiplayer = Core.MultiplayerCardSwap.IsMultiplayer(boss); }
            catch { /* 判不出来就按联机处理，最保守 */ }

            // ★ v0.2.1632：SettleOne 现在是 async（要把奇巧那条自动出牌链 await 完）
            await SettleOne(boss, SafeEntry(cardPlay.Card));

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

        return;
    }

    // ── ★★★ v0.2.1249（用户 2026-12-14）：战斗开始 ⇒ 被锁定的玩家获得「无尽刀刃」 ────────

    /// <summary>普通模式开局给几层「无尽刀刃」。</summary>
    private const int InfiniteBladesNormal = 1;

    /// <summary>恐惧模式开局给几层「无尽刀刃」（用户 2026-12-14：「**恐惧模式增强**：战斗开始时，
    /// **你获得 2 层无尽刀刃**」）。</summary>
    private const int InfiniteBladesDread = 2;

    private static int _bladeLogs;

    /// <summary>
    /// ★★★ v0.2.1249（用户 2026-12-14，逐字）：
    ///   「战斗开始时，**你获得 1 层无尽刀刃**。」「**恐惧模式增强**：战斗开始时，**你获得 2 层无尽刀刃**。」
    ///   「**PS：无尽刀刃只给被她锁定的玩家**。」
    ///
    /// ## 「无尽刀刃」到底是什么（反编译实证）
    ///   · 它是**能力牌** `MegaCrit.Sts2.Core.Models.Cards.InfiniteBlades`（`INFINITE_BLADES`，1 费 Power，
    ///     中文名「无尽刀刃」，卡面：「在你的回合开始时，在你的手牌中加入 1 张小刀」）；
    ///   · 打出它只是 `PowerCmd.Apply&lt;InfiniteBladesPower&gt;(ctx, Owner.Creature, 1, Owner.Creature, this)`
    ///     ⇒ 真正给的是 **Power** `MegaCrit.Sts2.Core.Models.Powers.InfiniteBladesPower`
    ///     （`PowerType.Buff`、`PowerStackType.Counter` ⇒ 图标上会显示层数）；
    ///   · `InfiniteBladesPower.BeforeHandDraw(player, …)` 里
    ///     `if (player == Owner.Player) Shiv.CreateInHand(Owner.Player, Amount, combatState)`
    ///     ⇒ **每层每回合给该玩家 1 张小刀**（Amount 就是层数）。
    ///   ⚠ 所以「给 1 层无尽刀刃」= 给这名玩家挂 1 层 `InfiniteBladesPower`（**不是**塞一张能力牌，
    ///     也不是给遗物）—— 效果等价于他开局白赚一次打出「无尽刀刃」。
    ///
    /// ## 给谁（「只给被她锁定的玩家」）
    ///   走 `Core.BossLockOn.SpecialEffectAppliesTo(boss, player)`：
    ///     · 单人局（真人玩家 &lt; 2）⇒ 恒真（就是那唯一一位玩家，和「你」一致）；
    ///     · 多人局 ⇒ 只有 `BossLockOn.TargetFor(boss)` 那位（**被她锁定的那一位**）拿到；
    ///     · 影子玩家 / 其它 Boss 的 Player 一律不算。
    ///   ⇒ 与「冷却剂」（`BossHookBridge.GrantCoolantLuminesceAtCombatStart`）**同一套取法与时机**。
    ///
    /// ## 调用点
    ///   `BossHookBridge.FireCombatStart`（战斗开始时那一笔，玩家第 1 回合开始之前）——
    ///   与「冷却剂发冷光」「弹珠袋上易伤」同一批。**两端都会经过** ⇒ 联机一致。
    ///   纯同步量（DreadMode + 谁被锁定 + 层数写死）⇒ 不碰任何本机随机。
    /// </summary>
    internal static async Task GrantInfiniteBladesAtCombatStart(
        Monsters.CharBossMonster? boss,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx)
    {
        try
        {
            if (boss?.Creature == null) return;
            // 只有带「本能反应」的 Boss（= 华丽猎）才有这一条；其它 Boss 零开销返回
            if (boss.Def.SpecialPowerForAct(boss.ActIndex) != typeof(InstinctReactionPower)) return;

            var combat = boss.CombatState;
            if (combat == null) return;

            int layers = Core.DreadMode.IsActive ? InfiniteBladesDread : InfiniteBladesNormal;
            if (layers <= 0) return;

            int given = 0;
            foreach (var player in Core.BossLockOn.RealPlayers(combat))
            {
                if (player?.Creature == null || !player.Creature.IsAlive) continue;
                if (player.Creature.Monster != null) continue;                 // 影子玩家不算「玩家」
                if (!Core.BossLockOn.SpecialEffectAppliesTo(boss, player)) continue;   // ★ 只给被她锁定的那一位
                try
                {
                    await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.InfiniteBladesPower>(
                        ctx, player.Creature, layers, boss.Creature, null);
                    given++;
                    if (_bladeLogs++ < 40)
                    {
                        Logger.Log($"[CharBoss] 本能反应：战斗开始 ⇒ 被锁定玩家 P#{player.NetId} 获得 " +
                                   $"{layers} 层无尽刀刃（{(Core.DreadMode.IsActive ? "恐惧模式" : "普通模式")}；" +
                                   "每层每回合给他 1 张小刀，反编译 InfiniteBladesPower.BeforeHandDraw）");
                    }
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 本能反应：给玩家 {player.NetId} 挂【无尽刀刃】失败（不影响战斗）: " +
                               e.GetType().Name + ": " + e.Message);
                }
            }

            if (given == 0 && _bladeLogs++ < 40)
                Logger.Log("[CharBoss] 本能反应：战斗开始 ⇒ 还没算出「被她锁定的玩家」⇒ 这一次没给【无尽刀刃】" +
                           $"（真人玩家 {Core.BossLockOn.RealPlayerCount(combat)} 位）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 本能反应：战斗开始给【无尽刀刃】异常（不影响战斗）: " + e.Message);
        }
    }

    // ── ★ v0.2.1250（用户 2026-12-14：「另外把那个洗牌获得力量删了」）────────────────────
    //
    // 这里原本有一条 **2026-12-04 加的 `OnSheShuffled(boss)`** ——「每当她洗牌时，她获得 1 点力量」
    // （给原版 `StrengthPower` +1，调用点是 `Core.BossPiles.Reshuffle` 与
    // `CharBossMonster.DoScriptedShuffleAsync`）。**整条效果已删除**：
    //   · 方法 `OnSheShuffled` + 它的 `_shuffleLogs` 记账字段一起删掉；
    //   · 两个调用点删掉（`BossPiles.Reshuffle` 的签名/参数**故意没动**，只是不再通知谁）；
    //   · `content/localization/*/monsters.json` 的 `SILENT_BOSS.instinct` 与
    //     `SILENT_BOSS.instinct_dread` 里最后那句「每当她洗牌时，她获得 1 点力量。」整句删掉（16 语言）。
    // 别再写回来：用户口径是「删了」，不是「禁用」。

    // ── ★ v0.2.1219：单笔实时结算（用户口径：抽牌必须实时看到）────────────────

    /// <summary>
    /// 结算**一笔**「本能反应」：按丢弃优先级丢 1 张 + 真抽 1 张 + 记账（谋杀/成长用的抽牌数）。
    /// 由 `AfterCardPlayed` **当场**调用 —— 玩家打出攻击牌的那一刻就能看到她手里少一张、多一张。
    /// </summary>
    private async System.Threading.Tasks.Task SettleOne(Monsters.CharBossMonster boss, string playedEntry)
    {
        var pcs = boss.Shadow?.PlayerCombatState;
        if (pcs == null) return;

        System.Threading.Tasks.Task slyChain;
        string discarded = Core.BossPiles.DiscardOneByPriorityWithHooks(
            boss, pcs, Core.GrandFinaleSilentScript.PriorityFuncFor(boss), "本能反应", out slyChain);

        // ★★★ v0.2.1244（用户 2026-12-14：「**抽牌堆剩 3 张之后打攻击牌她怎么不抽牌/弃牌了？**」）：
        //   v0.2.1243 在这里**整笔跳过**（不丢也不抽）是错的。实机 mod_log 12:37:27 / 12:37:29 /
        //   12:37:36 / 12:37:39 / 12:38:15 连续 5 笔全是这一行：
        //     `牌堆：没有可丢的牌（手里 7 张全是优先级 0 / 不可丢）⇒ 这一笔「本能反应」整个跳过`
        //   那一刻她手里恰好是 `[SPEEDSTER, BACKSTAB, GRAND_FINALE, ACROBATICS, BACKFLIP,
        //   PREPARED, DAGGER_THROW]`（三个固定牌位 + 四张抽牌牌 = 全是当时的 0 档）
        //   ⇒ 玩家打多少张攻击牌她都一动不动 —— 正是用户看到的「不抽牌/弃牌了」。
        //
        //   现在两头都改（机制 + 兜底）：
        //     · 机制：`GrandFinaleSilentScript.PriorityFor` 换成**动态保护**（只冻结这一手凑华丽
        //       要用的那 1~3 张，其余抽牌牌可丢；`ESCAPE_PLAN` 专门当弃牌喂料）⇒ 正常工况下
        //       手里永远有东西可丢，根本走不到这里；
        //     · 兜底：真的走到这里（手里只剩三个固定牌位）时，**仍然抽 1 张** ——
        //       用户口径是「每打出一张攻击牌就丢 1 抽 1」，**抽是她的核心收益**；
        //       v0.2.1243 担心的「只抽不丢 ⇒ 手牌每触发一次涨一张」已知且可接受：
        //       手牌上限由原版手牌上限（10）与她自己的回合结算兜住，而「什么都不做」是玩家
        //       看得见的失效（比手牌多一点糟得多）。
        if (discarded == Core.BossPiles.NoDiscardableMarker)
        {
            int handNow = pcs.Hand.Cards.Count;
            int pileNow = pcs.DrawPile.Cards.Count;
            Core.BossPiles.DrawWithHooks(boss, pcs, 1, false, "本能反应（无可丢牌兜底）");
            Core.GrandFinaleSilentBrain.NoteDrawn(boss, 1);
            if (_logs++ < 60)
            {
                Logger.Log($"[CharBoss] 本能反应：这一手没有可丢的牌 ⇒ 只抽 1 张" +
                           $"（手牌 {handNow} → {pcs.Hand.Cards.Count}、抽牌堆 {pileNow} → " +
                           $"{pcs.DrawPile.Cards.Count}）本场第 {_triggers + 1} 次触发" +
                           "（v0.2.1244 兜底：v0.2.1243 的「整笔跳过」已废除）");
            }
            _triggers++;
            try { InvokeDisplayAmountChanged(); } catch { /* 只是图标 */ }
            await slyChain;                    // v0.2.1632：奇巧自动打出要 await（见 BossPiles.FireDiscarded 的注释）
            return;
        }

        int before = pcs.DrawPile.Cards.Count;
        Core.BossPiles.DrawWithHooks(boss, pcs, 1, false, "本能反应");
        int after = pcs.DrawPile.Cards.Count;
        bool reshuffled = after > before;
        string drawn = pcs.Hand.Cards.Count > 0
            ? SafeEntry(pcs.Hand.Cards[pcs.Hand.Cards.Count - 1])
            : "?";
        Core.GrandFinaleSilentBrain.NoteDrawn(boss, 1);

        // ★ v0.2.1237：`_triggers` 现在**只是日志里的统计**（不再有 `DisplayAmount` 覆盖，
        //   `StackType` 也不是 `Counter` ⇒ 图标上不显示任何数字）。`InvokeDisplayAmountChanged()`
        //   留着它对图标无害（NPower 只是重刷一次空白标签）。
        _triggers++;
        try { InvokeDisplayAmountChanged(); } catch { /* 只是图标 */ }
        if (_logs++ < 60)
            Logger.Log($"[CharBoss] 本能反应：她打出攻击牌「{playedEntry}」的对手出牌 ⇒ 当场丢弃 [{discarded}]、" +
                       $"抽 1 张 [{drawn}]（手牌 {pcs.Hand.Cards.Count}、抽牌堆 {after}、" +
                       $"弃牌堆 {pcs.DiscardPile.Cards.Count}" +
                       (reshuffled ? "、**中途洗牌**" : string.Empty) + $"）本场第 {_triggers} 次" +
                       "（计数只进日志，图标不显示数字）");

        // ★★★ v0.2.1632（2026-12-25 21:56 联机不同步）：**奇巧那张自动打出要在这里 await 完**。
        //   以前是 fire-and-forget、又不在 `ActionQueue` 里 ⇒ 两端时点不同：同一个校验点上，
        //   房主那边「翻越撑击已经打完、铁甲战士已死、牌进了弃牌堆」，另一台还没开始。
        //   现在这条 await 挂在原版会 await 的 `AfterCardPlayed` 上 ⇒ 两端一定都在这张牌结算完之前走完。
        await slyChain;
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
