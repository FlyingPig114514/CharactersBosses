using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using CharacterBosses.Core;

namespace CharacterBosses.Monsters;

/// <summary>
/// <see cref="CharBossMonster"/> 的「回合准备」部分：算这一回合的手牌、能量、计划，把计划写进招式。
/// 拆出来纯粹是为了单文件 200 行以内。
/// </summary>
public abstract partial class CharBossMonster
{
    /// <summary>在玩家回合开始前跑一次：抽牌/造牌 → 选牌 → 把计划写进招式（意图即实际计划）。</summary>
    /// <summary>「同回合重复推进被跳过」的日志计数（v0.2.1171）。</summary>
    private static int _dupPrepareSkipLogs;

    /// <summary>「存费闸门」诊断行计数（v0.2.1729）。</summary>
    private static int _carryGateLogs;

    /// <summary>
    /// 此刻的**战斗回合号**（`CombatState.RoundNumber`）。读不到就返回 0。
    ///
    /// ⚠ 斗兽场里这个数以前会一直卡在 1（原版唯一的 `+1` 在 `CombatManager.SwitchSides` 的
    ///   「敌方侧 → 玩家侧」那一支，斗兽场那一支可能整轮跑不到）。现在由
    ///   `Patches/ColosseumRoundAdvancePatch` 在原版没推进时补上 ⇒ 这里读到的才是真回合号。
    /// </summary>
    internal int ArenaRoundNow()
    {
        try
        {
            var combat = CombatState;
            if (combat == null) return 0;
            return combat.RoundNumber;
        }
        catch { return 0; }
    }

    internal void PrepareTurn()
    {
        // ★★ v0.2.1171（用户 2026-12-09 斗蛐蛐实测：「boss 在左边时，第一回合会被行动 2 次」）：
        //   左边 = 克隆方 ⇒ 斗兽场会给克隆方**额外派一次**回合推进，于是「PrepareTurn（重算计划）
        //   → PerformMove」会来回两遍。`PlayPlannedCards` 里 v0.2.1124 那道闸门只挡
        //   「计划已空 && 未就绪」的重复派发，而这里**重新算出了计划** ⇒ 闸门失效 ⇒ 她真的打两轮。
        //   所以要在源头挡住：本回合她已经完整跑完过 ⇒ **不再为她重算计划**。
        //   只在斗兽场生效（正常对局一个字节都不变）。
        // ★★ v0.2.1192（用户实测：**斗蛐蛐里她只打第一手就再也不出牌**）：
        //   上面那道闸门是**死锁**：`TurnNumber` 唯一的 ++ 就在**本方法内部**（下面第 `TurnNumber++`
        //   那一行），而闸门的条件是 `LastCompletedTurn == TurnNumber` ⇒ 她跑完第 1 回合之后
        //   每一次 `PrepareTurn` 都被挡回去 ⇒ `TurnNumber` 永远是 1 ⇒ 计划再也不重算。
        //   日志实证（v0.2.1191，20:57:46 / 20:57:51 / 20:57:55 / 20:57:59 / 20:58:04 / 20:58:08 …）：
        //   <code>
        //   REGENT_BOSS：第 1 回合已经完整行动过（斗兽场给克隆方又派了一次回合推进）⇒ 跳过重算计划
        //   </code>
        //   连续 6 次以上 —— 那根本不是「同一回合重复派发」，而是**新的一轮被当成了重复派发**。
        //   修法：闸门再加一条「**战斗回合号也没变**」—— 斗兽场里 `CombatState.RoundNumber`
        //   现在由 `Patches/ColosseumRoundAdvancePatch` 兜底推进（原版自己推进时不插手），
        //   于是「真的重复派发」（同一轮里被问第二次）与「新的一轮」终于能区分开：
        //   · 同一轮 ⇒ 回合号相同 ⇒ 跳过（原意保留）；
        //   · 新的一轮 ⇒ 回合号变了 ⇒ **放行**，`TurnNumber` 正常 +1。
        //   回合号读不到（0/负数）时退回旧行为，绝不因此多打一轮。
        try
        {
            int arenaRound = ArenaRoundNow();
            bool sameRound = arenaRound <= 0 || arenaRound == PlannedArenaRound;
            if (Core.ArenaCompat.NoRealPlayers && LastCompletedTurn > 0 && LastCompletedTurn == TurnNumber
                && sameRound)
            {
                if (_dupPrepareSkipLogs++ < 12)
                {
                    Logger.Log($"[CharBoss] {SafeEntryName()}：第 {TurnNumber} 回合已经完整行动过" +
                               $"（战斗回合号仍是 {arenaRound} ⇒ 同一轮里的重复派发）⇒ 跳过重算计划，避免一回合行动两次");
                }
                return;
            }
        }
        catch { /* 判不出来就照原逻辑走 */ }

        // ★ v0.2.872（玩家反馈：「多人模式的毒杀死对面其中一个会导致回合无法结束」）：
        //   她**已经死了**就不要再替她算下一手 —— 单人局里她死=打完，这条路根本走不到；
        //   多人局里另一只 Boss 还活着、战斗继续，原版仍可能在玩家回合开始时替她 `RollMove`。
        //   那时给她重建手牌/能量/计划，等于让一具尸体再去碰战斗状态，是这类「回合卡住」的常见来源。
        //   保守口径见 `DeadForThisTurn`：查不出来就当作活着，绝不误跳过。
        if (DeadForThisTurn(out string deadWhy))
        {
            PlanReady = false;
            MarkStage("已阵亡跳过规划");
            Logger.Log($"[CharBoss] {SafeEntryName()} 已经倒下（{deadWhy}）⇒ 不再为她规划下一手" +
                       "（多人局里别的 Boss 还要继续打，这里只清掉她自己的计划状态）");
            return;
        }

        // ★★ v0.2.1170（多人不同步；玩家 2026-12-09：「这次出问题的变量就是华丽猎」）：
        //   把「本能反应」攒下来的笔数统一补结算。
        //   为什么必须放到这个时点：它是两端必经的确定时点（玩家回合开始 → RollMove），
        //   此时玩家那边打过的攻击牌早已**全部**结算完毕，我们改她的真实牌堆
        //   不会再插进「别人的牌 + 瓦皮替伤链」的结算中间 ⇒ 两端她那一回合的出招段数一致。
        // ★★ v0.2.1218（玩家实测「打出攻击牌华丽猎不抽牌」）：
        //   ⚠ **不能在这里结算 `InstinctReactionPower`** —— 这个位置之后还有
        //   `BossPiles.DiscardHand(pcs)`（弃掉上一手）和 `BossScriptRunner.BuildHand`（整手重建）。
        //   在这里丢/抽，抽进来的那张两步之内就被丢掉、丢出去的那张也白丢 ⇒ 净效果「什么都没发生」，
        //   正是玩家报的现象。现在挪到「手牌造好之后、算计划之前」（见下面 `ApplyPending(this, false)` 那一段）。
        try { CharacterBosses.Powers.SharedFatePower.ApplyPending(this); } catch { /* 绝不影响战斗 */ }

        // ★★ v0.2.1171：竞技场 #12（无色储 vs 女王）—— 原版不会把缚魂锁链发给我们的 Boss，
        //   这里在**她回合开始**补挂一次（挂上后由 ArenaChainsOfBindingPatch 刷新牌/计划/意图）。
        try { Core.ArenaBindings.EnsureApplied(this); } catch { /* 忽略 */ }

        // ★ 击晕闸门（用户 2026-11-04）：被击晕时**绝不能重建计划**，否则「下回合补打被打断的那一套」就没了。
        //
        // 为什么这道闸门正好只在「她上一轮被晕」时成立（反编译实证，见 docs/plans/stun-behavior.md）：
        //   · `PrepareTurn` 只从 `BossThinkState.GetNextState` 进来，而那条链只由玩家回合开始时的
        //     `PrepareForNextTurn → RollMove` 触发；
        //   · 玩家这一回合的吹哨一定发生在 `RollMove` **之后** ⇒ 走到这里时 `Creature.IsStunned`
        //     为 true ⟺ 她在**上一个玩家回合**里被晕过（STUNNED 那个 MoveState 还没被换掉）。
        // 被晕时 vanilla 已经替我们跳过了她的出牌（`PerformMove` 跑的是 STUNNED 的空 Task，
        // `PlayPlannedCards` 根本不会进），所以这里什么都不做就是正确行为：
        // `Plan` / `PlanReady` / `TurnNumber` / 手牌 全部保持「被打断的那一回合」的样子。
        // ★★ v0.2.932（用户 2026-11-24：「boss 因为失衡在回合内被击晕时，后续回合都没有意图」）：
        //   这道闸门以前**无条件** return —— 而她可能在自己回合里被晕（失衡：她打出的伤害被完全格挡
        //   ⇒ 原版当场给她自己上 STUNNED），那时这一回合的牌已经打光（`Plan.Count == 0`）
        //   ⇒ 一份**空计划**被原样保留，屏幕上从此再没有意图。
        //   现在只在「**真的有牌可补打**」时才保留；否则照常规划（她这一回合仍然会因为 STUNNED 不行动，
        //   但下一回合就有正常意图了）。回合内那次击晕本身也已经由 `BossStunWhileExecutingPatch`
        //   推迟到下一个回合，所以正常流程根本走不到「空计划」这一步。
        if (Stunned)
        {
            if (Plan.Count > 0)
            {
                Logger.Log($"[CharBoss] 击晕：跳过本回合的规划重建（待执行计划保留 {Plan.Count} 张，" +
                           $"TurnNumber 停在 {TurnNumber}，PlanReady={PlanReady}）");
                return;
            }
            Logger.Log($"[CharBoss] 击晕：没有可补打的计划（Plan 空、PlanReady={PlanReady}）⇒ " +
                       "照常规划，避免后续回合一直显示不出意图");
        }

        // ★ v0.2.848（用户 2026-11-21：「装了『小姐姐』之后，boss 第一回合的意图变成第七回合的」）
        //
        // `PrepareTurn` 唯一的入口是 `BossThinkState.GetNextState`，正常一回合只进一次。
        // 但「小小姐的战斗提示」那类模组会为了显示提示**反复询问怪物的下一次行动** ⇒ 这里被多调几次
        // ⇒ `TurnNumber++` 连跳（实测跳到第 7 回合）⇒ 剧本按错的回合取牌 ⇒ 意图整段错位。
        //
        // 闸门：以**真人玩家的回合号**为幂等判据 —— 同一个真人回合里再进来就整段跳过，
        // 计划/手牌/回合号原样保留（和上面「被击晕」那条闸门同一性质）。多 Boss 时每只各记各的。
        try
        {
            int realTurn = 0;
            try
            {
                var anyPlayer = System.Linq.Enumerable.FirstOrDefault(
                    CombatState?.Players ?? System.Array.Empty<global::MegaCrit.Sts2.Core.Entities.Players.Player>());
                realTurn = anyPlayer?.PlayerCombatState?.TurnNumber ?? 0;
            }
            catch { realTurn = 0; }

            // ★ v0.2.851（用户 2026-11-21：「怎么 boss 的意图还在变，而且是在我打出腾跃之后？
            //   难道是观者 mod 引起的问题？」）
            //
            //   腾跃 / 龙涎香 / 倒吊人 / 佩尔之眼给的是**额外回合**：玩家那条命没过去，怪物也不该多算一回合。
            //   原版自己就是这么做的（反编译 `CombatManager.StartTurn` 5316 行）：
            //     `if (!isExtraPlayerTurn) foreach (敌人) enemy.PrepareForNextTurn(playerCreatures);`
            //   而**额外回合照样会把真人玩家的 `PlayerCombatState.TurnNumber` +1**（同方法 5311 行读它画回合横幅）
            //   ⇒ 只要有任何模组在额外回合里问一次「怪物下一步干什么」（`RollMove`→`GetNextState`），
            //   下面那道「真人回合号变了」的幂等闸门就会**放行** ⇒ `TurnNumber++` ⇒ 她凭空跳过一回合的剧本
            //   ⇒ 玩家看到的就是「打出腾跃之后意图变了」，而且等真·下一回合开始时**又变一次**。
            //   所以这里补一道**额外回合闸门**（与「被击晕」同一性质：整段跳过，计划原样保留）。
            bool extraTurn = false;
            try { extraTurn = Core.ExtraTurnWatch.IsExtraPlayerTurn; } catch { extraTurn = false; }
            if (extraTurn && PlanReady)
            {
                Logger.Log($"[CharBoss] 额外回合：这次「玩家回合开始」是额外回合" +
                           $"（腾跃/龙涎香/倒吊人/佩尔之眼）⇒ 她这一回合不重排" +
                           $"（真人第 {realTurn} 回合，她第 {TurnNumber} 回合，保留 {Plan.Count} 张）" +
                           $" | 调用者:" + TopFrames());
                return;
            }

            if (realTurn > 0)
            {
                if (realTurn == PreparedRealTurn)
                {
                    Logger.Log($"[CharBoss] 同一回合里被重复要求规划（真人第 {realTurn} 回合，她第 {TurnNumber} 回合，" +
                               $"额外回合={(extraTurn ? "是" : "否")}）" +
                               $"⇒ 跳过重建，按**原计划**重刷意图（{Plan.Count} 张）" +
                               $"（多半是「小小姐的战斗提示」这类模组在反复询问意图）");
                    // ★ v0.2.850（用户 2026-11-21 第二轮：「装载小姐姐时 boss 的意图又在回合中变化了」）：
                    //   光 return 不够 —— 外部那次重掷可能已经把 `NextMove` / 它的意图清掉或换掉，
                    //   于是玩家这一回合里看到的意图会「变」。这里按**当前 Plan** 重刷一次（幂等），
                    //   把显示钉回她这一回合真正会打的东西。
                    try { PublishVanillaIntents(); } catch { /* 忽略 */ }
                    return;
                }
                PreparedRealTurn = realTurn;
            }
            // ★ v0.2.851 诊断：她**真的**按新回合重排时打一行（正常每回合 1 行；被打断的回合里会有多行，
            //   那就说明有别的东西在反复触发重排）。带调用栈 ⇒ 下次复现能一眼看出是谁。
            Logger.Log($"[CharBoss] 准备回合重建：真人第 {realTurn} 回合 → 她第 {TurnNumber + 1} 回合" +
                       $"（额外回合={(extraTurn ? "是" : "否")}）| 调用者:" + TopFrames());
        }
        catch { /* 读不到真人回合号就按老逻辑走 */ }

        Plan.Clear();
        PlanReady = true;
        // ★ v0.2.1192：记下「这份计划是哪一轮排的」—— 上面那道「同回合重复派发」闸门用它区分
        //   「同一轮被问第二次」与「新的一轮」（见方法开头那段注释）。
        try { PlannedArenaRound = ArenaRoundNow(); } catch { /* 纯记账 */ }
        try
        {
            Shadow ??= ShadowPlayerFactory.Attach(this);
            BossRunStats.Ensure(CombatState, Shadow);   // 每层/每回合都确认一次（统计表会按地图点重建）
            // 进房时 CombatState 还没接上、幕数拿不到，血量可能是错的；第一个回合这里一定拿得到，补正一次
            FixActHp();

            // 战斗开始类遗物（裂核引导球、锚给格挡、弹珠袋上易伤……）必须在玩家第 1 回合就生效，
            // 而不是等到 Boss 自己回合开始；这里只触发一次。
            if (!CombatStartFired)
            {
                CombatStartFired = true;
                BossHookBridge.FireCombatStartWithoutAwait(this);
            }

            var pcs = Shadow?.PlayerCombatState;
            if (pcs == null)
            {
                Logger.Log("[CharBoss] PrepareTurn: no shadow player available");
                return;
            }

            // 药水（炼药猎的「调制」）：补栏位 + 发初始药水，整场只做一次。
            // 原版不会替影子玩家准备药水栏位（`MaxPotionCount` 是 0），所以必须我们自己补。
            EnsurePotionsOnce(Shadow!);

            // ★ v0.2.1167（用户 2026-12-09，斗蛐蛐 #4）：「乐加维林族母的覆甲给予她格挡的时机不对」
            //   竞技场里改成「**对面开始行动时**给对面的覆甲怪补一次格挡」——
            //   原版那笔发在「这一方回合结束」，而竞技场双方同阵营，发完马上被下一次回合开始清掉。
            //   见 Core/ArenaPlating / Patches/ArenaFleshAndPlatingPatch。
            try { Core.ArenaPlating.TopUpOpposing(Creature); } catch { /* 纯格挡 */ }

            // ★ 2026-12-03（华丽猎重做成**真牌堆** Boss）：这一套设计有真的抽牌堆/手牌/弃牌堆，
            //   而「华丽收场」没打出去时要留在手里 ⇒ 丢手牌要认「保留」关键字。
            //   其它 Boss 仍走原来的 `DiscardHand`（一个字节不变）。
            if (GrandFinaleSilentBrain.Matches(this))
            {
                BossPiles.DiscardHandKeepingRetain(pcs, out int kept, this);
                if (kept > 0) Logger.Log($"[CharBoss] 华丽猎：回合开始时留下 {kept} 张「保留」的牌没弃");
            }
            else
            {
                BossPiles.DiscardHand(pcs);
            }

            // 天赋君权（DivineRight）本来是「进入房间时 +3 辉星」，但那是走真人玩家的房间事件 →
            // 影子玩家收不到 ⇒ 他的星恒为 0，吃星的牌（群星斗篷 1 星、陨星 2 星）全都打不出（用户实测）。
            // 规划前先补齐，否则意图里连这些牌都不会出现。
            // 多人「跟踪锁定」：每回合幂等地确认「这只 Boss 锁定了谁」（单人时就是唯一玩家，无副作用）。
            Core.BossLockOn.EnsurePower(this);

            EnsureStarterStars(pcs);
            // 能量 = 定义值 + 遗物带来的增减（涅奥祝福 -1、低语耳环 +1 …）。
            // 遗物那部分直接问影子 Player 的 MaxEnergy 与角色基础能量之差，这样加/减费遗物都自动生效；
            // 涅奥祝福的少抽 2 张牌仍然手动记账（Boss 不走原版抽牌管线）。
            var blessing = Def.CarriesNeowBlessing;
            int handSize = Def.HandSizeForAct(ActIndex) - (blessing ? Relics.NeowBlessing.DrawPenalty : 0);
            int relicEnergy = 0;
            try { relicEnergy = pcs.MaxEnergy - Shadow!.Character.MaxEnergy; }
            catch { /* 取不到就按 0 算 */ }
            int energy = Def.EnergyForAct(ActIndex) + relicEnergy;

            // ★ 2026-12-03（华丽猎重做成真牌堆 Boss，用户第 3 条口径）：
            //   「前两回合每回合回 2 费，第三回合开始因为佩尔的肉变成每回合 3 费。
            //     除了第一回合以外（因为有蛇之戒指第一回合会抽五），每回合抽 3」
            //   ⇒ 这一幕**写死**成 2 / 2 / 3 / 3…（此时 `TurnNumber` 还没 ++，所以 +1 就是即将到来的回合）。
            //
            // ★★ v0.2.1240（用户 2026-12-14：「佩尔之肉 → **烫嘴可可**（第一回合获得 4 费）、
            //   布质果实 → **带刺手甲**（每回合加一费，但**能力牌的耗能增加 1**）」）：
            //   能量表**整块搬进 `GrandFinaleSilentScript.EnergyForTurn`**（唯一权威），
            //   这里只负责把它写进 `pcs.Energy` 并打日志 —— 因为 `GrandFinaleSilentBrain`
            //   预测「保留到下回合」时也要用同一张表，两处各写一份必然会走偏（v0.2.1239 就差点）。
            //
            //   新表（反编译依据见 `GrandFinaleSilentScript.Relics()` 的注释）：
            //     基础 2（角色 3 − 涅奥祝福 1）+ 带刺手甲 1（每回合）+ 烫嘴可可 4（只在第 1 回合）
            //     ⇒ **第 1 回合 7、第 2 回合 3、第 3 回合起 3**（旧表是 2 / 2 / 3）。
            //   为什么这两件都得手动补：可可那条 `AfterSideTurnStart` 即便真的跑到，也是在她回合
            //   **开始之后**才到账（计划早排完了，而且下面 `pcs.Energy = …` 会盖掉）；手甲的
            //   `ModifyMaxEnergy` 虽然真会生效，但下面这张写死的表把 `relicEnergy` 整个覆盖了。
            //   原版可可那条已由 `BossRelicSuppressVeryHotCocoaPatch` 压掉 ⇒ **恰好一次**。
            if (GrandFinaleSilentBrain.Matches(this))
            {
                int upcoming = TurnNumber + 1;
                bool gauntlets = GrandFinaleSilentScript.OwnsRelic(this, "SPIKED_GAUNTLETS");
                bool cocoa = upcoming <= 1 && GrandFinaleSilentScript.OwnsRelic(this, "VERY_HOT_COCOA");
                energy = GrandFinaleSilentScript.EnergyForTurn(this, upcoming);
                // ★★★ v0.2.1287（用户 2026-12-15：「**先回退到抽 3 吧**（把两个先古遗物改回去，灯笼去掉）」）：
                //   v0.2.1283 的「佩尔之血（每回合多抽 1）⇒ 起手 6 / 之后 4」整组撤回 ⇒ 回到 **5 / 3**。
                handSize = upcoming == 1 ? 5 : 3;

                // ★★★ v0.2.1275（用户 2026-12-15：「她的强度明显超标了（快赶上 1 代最终 boss 心脏了），
                //   能不能把她的**准备背包**删掉的同时保证她第一回合也能华出来？」）：
                //   这里原来有一段「按遗物表给第 1 回合补 +2 张起手（准备背包）」的记账 —— **已整段删除**
                //   （遗物表里那件遗物也删了，见 `GrandFinaleSilentScript.Relics()`）。
                //   ⚠ 「第 1 回合能不能华」跟准备背包无关（第 1 回合抽牌堆 16~18 张，窗口只有 0~6）。
                Logger.Log($"[CharBoss] 华丽猎：第 {upcoming} 回合预算 = {energy} 能量 / 抽 {handSize} 张" +
                           $"（基础 2 = 角色 3 − 涅奥祝福 1" +
                           (gauntlets ? "；带刺手甲 +1（每回合）" : string.Empty) +
                           (cocoa ? "；烫嘴可可 +4（仅第 1 回合）" : string.Empty) +
                           "；第一回合蛇之戒指抽 5，之后每回合 3；★ v0.2.1275 起**没有准备背包**）");
                if (cocoa)
                {
                    Logger.Log("[CharBoss] 烫嘴可可：第 1 回合额外 +4 能量" +
                               "（原版 AfterSideTurnStart 对影子玩家到账太晚/会被覆盖 ⇒ 已压掉原版那条，" +
                               "改由本预算给一次）⇒ 本回合能量 2 → " + energy);
                }
                if (gauntlets)
                {
                    Logger.Log($"[CharBoss] 带刺手甲：每回合 +1 能量（能力牌耗能 +1）⇒ " +
                               $"去掉可可那 4 点后，本回合能量 = 2 + 1 = {(cocoa ? energy - 4 : energy)}" +
                               "（速行者 = 能力牌 ⇒ 2 → 3 费）");
                }
            }

            // 灯笼：**第 1 回合 +1 能量**。它是战斗内一次性加成、不走 MaxEnergy，
            // 所以上面那笔「MaxEnergy 差值」读不到它（用户实测：面板 3 费，第 1 回合四张牌打不完）。
            //
            // ★ v0.2.681（用户 2026-11-16 第 1 条：「第一回合灯笼的加费没有被提前计算」）：
            //   以前观者这只**不加**这笔，靠原版 `Relics.Lantern.AfterSideTurnStart` 到账 —— 但那一笔是
            //   **她回合开始之后**才落地的，而计划是在**玩家回合**就算好的（当时 `pcs.Energy` 只有 2）
            //   ⇒ 面板显示「只打打击」、实际她打完打击又用补打通道打出了警惕（用户实测就是这个）。
            //   现在反过来：**预算里加**（规划期就能看到 3 费 ⇒ 正确计划是「只打许愿」），
            //   同时把原版那条钩子对观者压掉（见 `BossRelicSuppressLanternForWatcherPatch`），不重复。
            try
            {
                if (TurnNumber == 0)   // 这里还没 ++，第 1 回合就是 0
                {
                    var relicsOfBoss = Shadow?.Relics;
                    for (int i = 0; i < (relicsOfBoss?.Count ?? 0); i++)
                    {
                        var entry = relicsOfBoss![i]?.Id.Entry;
                        if (entry == "LANTERN") { energy += 1; break; }
                    }
                }
            }
            catch { /* 忽略 */ }

            // ★ v0.2.774（用户 2026-11-19 截图：「第 12 回合我不打攻击牌就已经变成用不惧妖邪了」）：
            //   「玩家打出过攻击牌」这个标记必须**每轮清零**。它以前从不清（v0.2.769 当时怕「清早了」），
            //   于是第 11 回合打过的攻击牌会一路带到第 12 回合 ⇒ 她一进第 12 回合就直接切成
            //   「不惧妖邪无限」。现在在 `PrepareTurn`（玩家回合开始、计划重排**之前**）把它和
            //   「本回合已切换」一起清掉；这一轮里真的打出攻击牌时，`RebuildForSwitch` 会当场切回来。
            try { Def?.ScriptForAct(ActIndex)?.ResetSwitchForNewRound(); } catch { /* 忽略 */ }

            // 有剧本的 Boss 不抽牌堆：手牌由剧本直接造出来（意图因此完全固定）
            TurnNumber++;
            // 新回合的记账从 0 起：本回合「她自己的回合内抽牌」与「打出的灵魂」都还没发生
            // （意图里会提前把这两笔补进去，之后每真的发生一次就收回来一张）
            HerOwnDrawsThisTurn = 0;
            SoulsPlayedThisTurn = 0;
            OstyHpGainedThisTurn = 0;
            PlannedStrengthGainedThisTurn = 0;
            PendingReturnStrength = 0;     // 「一心化万」的待结算力量池：每回合从 0 起
            PotionsDrunkThisTurn = 0;      // 本回合还没喝药（爬行动物饰品的力量预补要用，见 BladesGrowth）
            // ★ 2026-11-14（用户「塔罗愚」）：「第九回合还有本身的 2+1 费…」
            //   「佩尔之泪」= 「如果你在拥有未花费能量的情况下结束回合，则下个回合额外获得 2 能量」。
            //   反编译它挂的是 `BeforeSideTurnEnd`（记 `HadLeftoverEnergy`）+ `AfterSideTurnStart`（发能量），
            //   而影子玩家两条都不派发；更要紧的是下面 `pcs.Energy = …` 会把任何到账的能量硬覆盖掉。
            //   所以在这里按「上一回合**实际**还剩多少」自己记账，再补进本回合预算：
            //   `CardCmd.AutoPlay` 不扣费 ⇒ 真实剩余 = 上一回合设的能量 − 逐张记账花掉的（`ScriptEnergySpent`）。
            //   ⚠ 必须在这行清零**之前**算。
            //   ★ v0.2.1729（用户 2026-12-29：「根除骨 1、2 回合不论触发多少次预借时间，
            //     第三回合的根除都会是 3 段」）：`ScriptEnergySpent` 里有**已经扣过**的那部分
            //     （`PlayOne` 末尾那句 `pcs.LoseEnergy`），`pcs.Energy` 里已经不含它们 ⇒ 再减一次
            //     就是**双重扣费**（日志实证：`done FRIENDSHIP: energy=5`，预算 2 费只实扣 1 ⇒ 剩 4 算成 3）。
            //     现在只减「记了账但没真扣掉」的那部分（`ScriptEnergyPaid` = 真扣过的）。
            try
            {
                LeftoverEnergyLastTurn = Math.Max(0, pcs.Energy
                    - Math.Max(0, ScriptEnergySpent - ScriptEnergyPaid));
            }
            catch { LeftoverEnergyLastTurn = 0; }
            _extraTurnFired = false;   // 「倒吊人额外回合」每回合重置
            _extraTurnDoubled = 0;     // ★ v0.2.1195：重打判据已改成「剧本点名的牌名」，这里只重置去重计数
            _extraTurnPendingDouble = false;
            ScriptEnergySpent = 0;         // ★ v0.2.532：本回合「已花能量」从 0 起（补打重算预算要用）
            ScriptEnergyPaid = 0;          // ★ v0.2.1729：真扣掉的那部分也一起清（见 LeftoverEnergyLastTurn）
            var script = Def.ScriptForAct(ActIndex);
            var scriptedTurn = script?.TurnAt(TurnNumber);

            // 本回合计划喝的药水（炼药猎）：UI 用它决定在药水图标下面写不写「强化」。
            try
            {
                PlannedPotions = new List<Type>();
                foreach (var sp in scriptedTurn?.Potions ?? new List<ScriptPotion>())
                    if (sp?.Potion != null) PlannedPotions.Add(sp.Potion);

                // 炼制药水要炼哪几瓶（按剧本顺序排队，出牌时逐张取）
                PlannedBrews = new Queue<Type>();
                // 「打这张牌之前先喝哪瓶」（复制药水夹在牌中间那种），按 (牌, 药水) 排队
                PlannedDrinks = new Queue<(Type Card, Type Potion)>();
                foreach (var sc in scriptedTurn?.Cards ?? new List<ScriptCard>())
                {
                    if (sc?.BrewPotion != null) PlannedBrews.Enqueue(sc.BrewPotion);
                    if (sc?.DrinkBefore != null && sc.Card != null)
                        PlannedDrinks.Enqueue((sc.Card, sc.DrinkBefore));
                }
            }
            catch
            {
                PlannedPotions = new List<Type>();
                PlannedBrews = new Queue<Type>();
                PlannedDrinks = new Queue<(Type Card, Type Potion)>();
            }
            // 剧本可以按回合覆盖能量（用户设计里「第 7 回合起多一费」这种）
            if (scriptedTurn != null && scriptedTurn.Energy > 0) energy = scriptedTurn.Energy;
            // 也支持**强制 0 费**（黑球机第 1 回合：3 − 涅奥祝福 1 − 面包 2 = 0）。
            // `Energy = 0` 表示「不覆盖」，所以 0 费用这个单独的标记。
            if (scriptedTurn != null && scriptedTurn.ForceZeroEnergy) energy = 0;

            // 「吊灯」（Chandelier）：卡面是「在你的第 3 回合开始时获得 3 点能量」。
            // 反编译它的钩子是 `AfterSideTurnStart`，条件 `participants.Contains(Owner.Creature)`
            // —— 对影子玩家不生效（下面第 129 行的 `pcs.Energy = …` 还会把任何到账的能量硬覆盖掉），
            // 于是三层「易伤战」第 3 回合只有 3 费、打不出「主宰」（用户 2026-10-25 实测）。
            // 这里按卡面直接补进本回合预算（原版那条已被 BossRelicSuppressChandelierPatch 压掉，不会双份）。
            // ── 观者（神格观）的能量账（用户 2026-11-16：「你别给她补，用她原版的加费就行」）──
            //   这里**一笔都不加**了。反编译实证（`3747526116\Watcher.dll`）：
            //     · `Divinity.<AfterApplied>d__8.MoveNext` 里就是 `PlayerCmd.GainEnergy(3m, Owner.Player)`
            //       ⇒ 她进神格的那一刻，**原版自己**把那 3 点加到了影子玩家的 `pcs.Energy` 上；
            //     · 所以我们原来在这里补的「神格 +3」（`_pendingEnergy`）是**第二份**，
            //       而用户实测的「第 2 回合 5 费」= 基础 2 + 这第二份 3（v0.2.679 日志 9513 行）。
            //   基础能量仍来自 `BossDefs.Watcher.Energy = 3`（涅奥的祝福每回合 −1 ⇒ 实际 2），
            //   第 1 回合灯笼那 1 点也已由上面的 `LANTERN` 分支算进 `energy`。
            // 「佩尔之泪」：上回合结束时还有未花费能量 ⇒ 本回合 +2（自己记账，见上面 LeftoverEnergyLastTurn）
            try
            {
                int tears = BossHookBridge.PaelsTearsBonus(this);
                if (tears > 0) { energy += tears; Logger.Log($"[CharBoss] 佩尔之泪：上回合还剩 {LeftoverEnergyLastTurn} 能量 ⇒ 本回合 +{tears} 能量"); }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 佩尔之泪加费失败: " + e.Message); }
            // ★ 用户 2026-11-14：「记得考虑天人形态的加费」——
            //   `天人形态`（我们自造的 `TarotDevaPower`）挂的是 `AfterEnergyReset(Player)`，
            //   影子玩家收不到；而且下面 `pcs.Energy = …` 会把任何到账的能量硬覆盖掉 ⇒
            //   必须自己算进预算并按卡面递增（`Amount` 就写着「这一回合会给多少」）。
            try
            {
                var deva = Creature?.GetPower<Powers.TarotDevaPower>();
                if (deva != null)
                {
                    int gain = Math.Max(1, (int)Math.Round((double)deva.Amount));
                    energy += gain;
                    try { deva.SetAmount(gain + 1, true); } catch { /* 只是图标数字 */ }
                    Logger.Log($"[CharBoss] 天人形态：本回合 +{gain} 能量（下一回合 {gain + 1}）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 天人形态加费失败: " + e.Message); }
            try { energy += BossHookBridge.ChandelierEnergyBonusAtTurnStart(this, pcs, TurnNumber); }
            catch (Exception e) { Logger.Log("[CharBoss] 吊灯加费失败: " + e.Message); }
            // ★★ v0.2.1532：黑球机的「船舵」（第 3 回合开始 +18 格挡）
            try
            {
                int wheel = BossHookBridge.CaptainsWheelBlockAtTurnStart(this, TurnNumber);
                if (wheel > 0)
                {
                    var self = Creature;
                    if (self != null)
                    {
                        var grant = MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(
                            self, wheel, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, null, false);
                        if (grant != null) _ = grant.ContinueWith(t => Logger.Log("[CharBoss] 船舵给格挡失败: " + t.Exception?.Message));
                    }
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 船舵给格挡失败: " + e.Message); }

            // 「明耀酊剂」留下的 `RadiancePower`：**每个回合开始时 +1 能量**（用户 2026-10-25）。
            // ⚠ 只在剧本**没有**逐回合写死能量时才补这一笔：炼药猎的剧本现在整轮写死 3 费
            //   （用户 2026-10-25 订正：明耀酊剂无限续杯 ⇒ 每回合都按 3 费规划，上限仍是 2），
            //   再叠这 +1 就会变成 4 费。
            // 原版那条 `AfterEnergyReset` 对我们是压掉的（BossRadianceSuppressPatch），所以不会双份。
            if (scriptedTurn == null || scriptedTurn.Energy <= 0)
            {
                try
                {
                    var radiance = Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.RadiancePower>();
                    if (radiance != null)
                    {
                        int bonus = 1;
                        try { bonus = radiance.DynamicVars.Energy.IntValue; } catch { /* 用 1 */ }
                        energy += bonus;
                        Logger.Log($"[CharBoss] 明耀酊剂：本回合 +{bonus} 能量（规划期算入）");
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 明耀酊剂加费失败: " + e.Message); }
            }

            // 「明耀酊剂」的**层数要在她每回合开始时 -1**（用户 2026-10-26 实测：计数一直不减）。
            // 原版是 `RadiancePower.AfterEnergyReset` 里「GainEnergy + Decrement」，而那条钩子对影子玩家
            // 根本不派发（见 `BossRadianceSuppressPatch`：我们不让她真的加能量，因为能量由剧本写死），
            // 于是连 Decrement 也一起没了 ⇒ 图标上的层数永远停在那里。
            // 这里把「计时」补回来：只减层数（到 0 时 `PowerCmd.Decrement` 会自己移除这层）。
            // ⚠ 上面那段 +1 能量只在剧本没写死能量时才加，所以不会因为这次减层而少算费。
            try
            {
                var radianceNow = Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.RadiancePower>();
                if (radianceNow != null)
                {
                    int before = 0;
                    try { before = (int)radianceNow.Amount; } catch { before = 0; }
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Decrement(radianceNow);
                    Logger.Log($"[CharBoss] 明耀酊剂：本回合开始计数 {before} → {before - 1}" +
                               "（原版 AfterEnergyReset 对影子玩家不派发，这里手动走同一套 Decrement）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 明耀酊剂减层失败: " + e.Message); }

            // 本回合还会发生几次「印牌」（共鸣）：她回合开始 1 次 + 剧本里打君权自授/发现各 1 次。
            // 超质量体的意图要提前把这些算进去（每发生一次再收回去，见 NoteGenerationFired）。
            try
            {
                int planned = 1;
                foreach (var sc in scriptedTurn?.Cards ?? new List<ScriptCard>())
                {
                    var name = sc.Card?.Name ?? string.Empty;
                    if (name == "ManifestAuthority" || name == "Discovery") planned++;
                }
                PendingGenerations = planned;
            }
            catch { PendingGenerations = 0; }
            if (scriptedTurn != null)
            {
                // 循环进阶：每轮循环按剧本设定额外升级一对牌（用户设计）
                var cycleUpgrades = script!.UpgradeSetFor(script.CycleAt(TurnNumber));
                // 进阶加成（例如进阶 8 的厄运之衣+、进阶 9 的友谊+/无处可逃+/荒疫打击+）
                // 也要作用到**剧本造出来的手牌**上 —— 否则牌面上看不到升级版。
                var ascensionUpgrades = AscensionUpgradeTypes();
                var merged = new List<Type>(cycleUpgrades);
                foreach (var t in ascensionUpgrades) if (!merged.Contains(t)) merged.Add(t);
                // 「能量汲取」升级过的牌：之后的循环要用**升级版**造手牌（用户要求），
                // 否则弃牌堆里明明是升级版、手里却又冒出未升级的原版。
                foreach (var t in PersistentlyUpgradedTypes()) if (!merged.Contains(t)) merged.Add(t);
                BossScriptRunner.BuildHand(CombatState, Shadow, pcs, scriptedTurn, merged.ToArray());
            }
            else
            {
                // ★ 2026-12-03（华丽猎）：她的卡组顺序是**设计的一部分**（用户口径：「这里的卡牌顺序
                //   也是每次洗牌后洗入抽牌堆的顺序」）⇒ 每回合抽牌前先把抽牌堆按设计表排一遍，
                //   等价于「每次洗牌都按设计顺序」。其它 Boss 不排（`Matches` 为假时什么都不做）。
                // ★★★ v0.2.1243：再加一道**尾段锚定** —— 把设计表最后的
                //   `GrandFinaleSilentScript.TailTemplateCount` 格钉在当前抽牌堆**最底部**。
                //   ★ v0.2.1245：格数 **9 → 7**（尾段就是用户点名的最后 7 张，见那边的注释；
                //     整场模拟里 7 格与 9 格结果完全相同）。
                //   为什么非加不可、以及 75.3% → 99.9% 的模拟数据，见 `BossPiles.OrderDrawPile` 的注释。
                if (GrandFinaleSilentBrain.Matches(this))
                {
                    BossPiles.OrderDrawPile(pcs, GrandFinaleSilentScript.DrawOrder(),
                                             GrandFinaleSilentScript.TailTemplateCount);
                }

                int drawCount = Math.Max(1, handSize);
                if (GrandFinaleSilentBrain.Matches(this))
                {
                    // ★ 用户第 4 条：抽牌要正常触发「速行者」（每抽 1 张对所有敌人 2 点伤害）
                    //   + 补战斗历史（谋杀按「她本场抽过几张」加伤）
                    BossPiles.DrawWithHooks(this, pcs, drawCount, true, "回合起手");
                    GrandFinaleSilentBrain.NoteDrawn(this, drawCount);
                }
                else
                {
                    // v0.2.1250：`boss` 参数只是老签名的残留（「洗牌 +1 力量」那条效果已整条删除），
                    //   传 `this` 无害，改成 `null` 也可以 —— 故意不动调用形态，少牵连。
                    BossPiles.Draw(pcs, drawCount, this);
                }
            }

            // ★★ v0.2.1218（玩家实测：「打出攻击牌华丽猎不抽牌」）：
            //   本回合手牌**已经造好了**（上面 `BuildHand` / 回合起手抽牌），计划还没算 ⇒
            //   就在这一步把「本能反应」攒下的笔数结算掉：每笔丢 1 张（丢的是这一手本来要打的牌）+ 抽 1 张，
            //   抽到的那张会真的留在手里并参与后面的 `BossScriptPlanner.Plan`。
            //   时点仍是两端必经的确定位置（`PrepareTurn` 只由玩家回合开始的 RollMove 进来），
            //   所以 v0.2.1170「不许插进别人的卡结算中间」这个目的照样达到了。
            //   `replan: false` —— 紧接着第 562 行的 `Plan` 本来就会按这份新牌算一遍。
            try { CharacterBosses.Powers.InstinctReactionPower.ApplyPending(this, false); }
            catch { /* 绝不影响战斗 */ }

#if STS2_111
            // ★ v0.2.724（用户 2026-11-16：「这A版的至纯之水能生效，B版的至纯之水不能」→ 上一版补了但没看见）：
            //   **必须在她手牌建好之后补**。`FireCombatStart` 早于 `PrepareTurn`，而 `PrepareTurn` 开头就是
            //   `BossPiles.DiscardHand(pcs)` ⇒ 在 FireCombatStart 里补的那张，下一步就被丢进弃牌堆了。
            //   日志实证（v0.2.723，21:46:53 印牌观）：
            //     `至纯之水…⇒ 战斗开始自己补 1 张「奇迹」到她手里`
            //     → `手牌栏：1 张里有 1 张本回合不会打 [WATCHER-MIRACLE]`
            //     → `重建手牌：清掉上一批「打击」旧牌 3 张` → `剧本手牌(4)`、`discard=1`（那张奇迹在里面）
            //   A 版（Boninall）之所以能看见，是因为它的 `BeforeCombatStart` 派发得**更晚**
            //   （在 `PrepareTurn` 之后，21:34:29 手牌才从 4 变 5）⇒ 正好躲过了这次弃牌。
            //   现在把补牌挪到这里（建完手牌的第一时间），两版看到她第 1 回合的手牌就都是 5 张。
            try
            {
                if (TurnNumber == 1) Core.WatcherCards.EnsurePureWaterMiracle(Shadow, CombatState);
            }
            catch (Exception e) { Logger.Log("[CharBoss] 至纯之水补「奇迹」失败: " + e.Message); }
#endif

            // 「等离子球回合开始 +1 能量」和「充电：下回合 +1 能量」都在这里补进预算
            int plasma = BossOrbMath.PlasmaEnergyFor(pcs.OrbQueue);
            int charged = NextTurnEnergyBonus;
            NextTurnEnergyBonus = 0;
            // 「拖延 / 汇流」这类牌的「下回合 +N 能量」：只对定义里声明要兑现的幕生效
            int delayed = PendingNextTurnEnergyCredit();
            // ★★ v0.2.1345（用户 2026-12-17：「我触发她的特殊效果**预借时间**之后她下次**根除的段数**怎么不增加？
            //   **她通过特殊效果获得的能量没有被冰激凌成功保留**？」）：
            //   根除（`Eradicate`）是 X 费牌 → 段数 = `ResolveEnergyXValue()` = 打出那一刻的**剩余能量**
            //   （反编译 `Eradicate.OnPlay`：`WithHitCount(ResolveEnergyXValue())`）；
            //   根除骨带**冰淇淋**（`IceCream`，`ShouldPlayerResetEnergy(player) => false` ⇒ 原版**不清零**、留到下回合）。
            //   可我们这一行一直**硬覆盖** `pcs.Energy = 本回合预算` ⇒ 上回合剩下的能量（含预借时间多给的那几点）
            //   一到她回合开始就被抹掉 ⇒ 下一发根除自然还是 3 段。
            //   现在照原版那道闸门办：`Hook.ShouldPlayerResetEnergy(combat, Shadow)` 说「不用清」时**接着往下加**。
            int carry = 0;
            try
            {
                // ★★ v0.2.1729（用户 2026-12-29：「根除骨 1、2 回合不论触发多少次**预借时间**，
                //   第三回合的根除都会是 3 段；只有第三回合当回合触发才会加段」）：
                //   冰淇淋那道闸门**并不只是「永远不清零」** —— 反编译
                //   `IceCream.ShouldPlayerResetEnergy(player)`：
                //     · `player != Owner` ⇒ **true（清零）**；
                //     · `Owner.PlayerCombatState.TurnNumber == 1` ⇒ **仍然清零**（第 1 回合本来没得留）。
                //   而影子玩家的 `TurnNumber` 要到**本方法末尾**（`AlignTurnNumber`）才对上 ⇒
                //   这里问闸门时它还停在 1 ⇒ **第 2 回合一定被判成「清零」** ⇒ 第 1、2 回合
                //   预借时间给的能量全被抹掉。日志实证（10:52 那场）：
                //     `done FRIENDSHIP: energy=5`（预借时间给的 4 点还在）→ 下一行 `turn 2: energy=3/3`。
                //   修法：**先把回合数对齐，再问闸门**（末尾那次 `AlignTurnNumber` 留着，
                //   它还要在回合数处理别的事之后保持同一个值）。
                try { BossHookBridge.AlignTurnNumber(this, pcs); } catch { /* 对齐失败就按旧值问 */ }
                bool resetEnergy = MegaCrit.Sts2.Core.Hooks.Hook.ShouldPlayerResetEnergy(CombatState, Shadow!);
                // ★★ v0.2.1508（用户 2026-12-20：「根除骨 18/3 能量，很明显没修好」）：
                //   `pcs.Energy` **不会随她出牌减少** —— `CardCmd.AutoPlay` 不扣费，我们只用
                //   `ScriptEnergySpent` 记账（见上面第 366-370 行那条注释）。
                //   所以 v0.2.1345 里「`carry = pcs.Energy`」等于把**整份预算**每回合重复累加：
                //   实测 3 → 7 → 12 → 15 → 18 → 22 → 25…（冰淇淋 + 根除骨 X 费的根除直接 11×18）。
                //   正确的「上回合实际剩多少」在 `PrepareTurn` 开头就算好了：`LeftoverEnergyLastTurn`
                //   （算完才把 ScriptEnergySpent 归零）。
                if (!resetEnergy) carry = Math.Max(0, LeftoverEnergyLastTurn);
                if (_carryGateLogs++ < 60)
                {
                    int shadowTurn = -1;
                    try { shadowTurn = BossHookBridge.ShadowTurnNumberOf(pcs); } catch { shadowTurn = -1; }
                    Logger.Log($"[CharBoss] 存费闸门：影子回合数={shadowTurn} 本次回合号={TurnNumber} " +
                               $"清零={resetEnergy} 上回合剩={LeftoverEnergyLastTurn} " +
                               $"(实扣 {ScriptEnergyPaid}/记账 {ScriptEnergySpent} ≡ {pcs.Energy}) ⇒ 结转 {carry} 点" +
                               $" → 本回合 {carry + Math.Max(0, energy)} 点");
                }
            }
            catch (Exception e)
            {
                carry = 0;
                Logger.Log("[CharBoss] 存费闸门判定失败（按清零处理）: " + e.Message);
            }
            pcs.Energy = carry + Math.Max(0, energy) + plasma + charged + delayed;
            TurnStartEnergyBudget = pcs.Energy;   // ★ v0.2.1785：X 费牌预览要用（见字段注释）
            if (carry > 0)
            {
                Logger.Log($"[CharBoss] 能量保留（冰淇淋/同类遗物）：上回合剩 {carry} 点 ⇒ " +
                           $"本回合 {carry} + {Math.Max(0, energy)}" +
                           $"{(plasma > 0 ? $" + 等离子 {plasma}" : string.Empty)}" +
                           $"{(charged > 0 ? $" + 充电 {charged}" : string.Empty)}" +
                           $"{(delayed > 0 ? $" + 拖延/汇流 {delayed}" : string.Empty)} = {pcs.Energy} 点");
            }
            if (plasma > 0) Logger.Log($"[CharBoss] 等离子球 +{plasma} 能量");
            if (charged > 0) Logger.Log($"[CharBoss] 充电 +{charged} 能量");
            if (delayed > 0) Logger.Log($"[CharBoss] 「下回合 +{delayed} 能量」到账（EnergyNextTurnPower）→ 本回合 {pcs.Energy} 点");

            // ★ v0.2.905（用户 2026-11-23：「她还是没有免疫斋戒给自己上的能量降低」）：
            //   观者的「斋戒」会给持有者叠一层 `EnergyDownPower`，它在**她自己的回合开始时**
            //   （`AfterEnergyReset`）扣 1 点能量 —— 而上面这行是在**玩家**回合开始就把她的能量
            //   重新算好的 ⇒ 那一扣会落在我们算完之后，等于每回合白少 1 费。
            //   Harmony 那条前缀（`InstallFastingNoEnergyDown`）依赖「观者 mod 已加载 + 挂得上」，
            //   断了用户也看不出来，所以这里再加一道**与补丁无关**的兜底：直接把这类 power 摘掉。
            try { Core.WatcherRuntimePatches.StripFastingEnergyDown(this); } catch { /* 忽略 */ }

            // 「下回合获得 N 点辉星」（StarNextTurnPower）：原版是靠
            // <c>StarNextTurnPower.AfterEnergyReset(Player)</c> 里 <c>PlayerCmd.GainStars</c> 结算的，
            // 而那个钩子只对 <c>CombatState.Players</c> 里的人触发 —— 影武者不在里面，星永远不到账
            //（用户实测：下回合辉星的 buff 不给她加星；第二幕铸剑储君同款问题）。
            // 这里在能量重置点手动结算一次，然后把这一层移除（原版结算完也是移除自己）。
            // ⚠ 只在**他的**回合开始结算「下回合辉星」（用户 2026-10-28：仍过早 —— 这段代码在玩家回合的能量重置也会跑）。
            try { if (Creature?.CombatState == null || Creature.CombatState.CurrentSide == Creature.Side) SettleStarNextTurnPower(); }
            catch { SettleStarNextTurnPower(); }            // 影子玩家的回合数要跟着 Boss 递增：遗物里「本场第一次」类条件用的是 TurnNumber <= 1，
            // 不递增的话红面具/裂核会每回合都触发一次（用户实测：红面具每回合给虚弱）。
            // ⚠ 不能递增成「比真实回合多 1」：船夹板/闪亮口红是 AfterBlockCleared 里比对
            // PlayerCombatState.TurnNumber == 2 / == 3 的，多 1 就整体提前一回合（用户反复实测）。
            // 直接对齐成 Boss 自己的回合数。
            try { BossHookBridge.AlignTurnNumber(this, pcs); }
            catch (Exception e) { Logger.Log("[CharBoss] 回合数对齐失败: " + e.Message); }

            // MaxEnergy 会走 Hook.ModifyMaxEnergy（遍历所有监听者），第三方 mod 出问题时它会抛异常。
            // 所以这里取一次「安全值」用于日志，避免日志把整个 PrepareTurn 带崩（踩过）。
            int maxEnergy = pcs.Energy;
            try { maxEnergy = pcs.MaxEnergy; } catch { /* 忽略 */ }

            Logger.Log($"[CharBoss] {Def.Key} turn {pcs.TurnNumber}: hand={pcs.Hand.Cards.Count} " +
                       $"energy={pcs.Energy}/{maxEnergy} draw={pcs.DrawPile.Cards.Count} " +
                       $"discard={pcs.DiscardPile.Cards.Count} 祝福={blessing} 剧本={scriptedTurn != null}");

            if (scriptedTurn != null)
            {
                Plan.AddRange(BossScriptPlanner.Plan(this, pcs, scriptedTurn, TurnNumber));
                // ★★ v0.2.1552（杂耍战新机制）：玩家「杂耍」复制过来的攻击牌 —— 追加到计划**末尾**
                //   （= 剧本那几张之后、惊逃之前打出；意图 / 手牌栏 / 伤害预览都读 Plan，所以自动正确）
                try { Core.JugglingCopies.AppendPlannedPlays(this, pcs, Plan); } catch { /* 忽略 */ }
            }
            else if (GrandFinaleSilentBrain.Matches(this))
            {
                // 华丽猎（真牌堆 Boss）：自己的 AI —— 凑「华丽收场」+ 贪心出牌（见 GrandFinaleSilentBrain）
                Plan.AddRange(GrandFinaleSilentBrain.Plan(this, pcs, Def));
            }
            else { Plan.AddRange(BossPlanner.Plan(this, pcs, Def)); }

            // BGM（用户 2026-10-28）：推进曲目分段 —— 现在只剩「女王一阶段 / 二阶段」
            //（炼药猎触发瓶中精灵后切二阶段；易伤战恒一阶段）。
            // ⚠ 其它档位的分段都已经删掉：`<boss>_progress` 那类 FMOD 参数对我们播的曲目
            //   完全不起作用（详见 BossBgm 顶部注释），二层改成统一帝皇蟹、碎屑储改成瀑布巨兽。
            try
            {
                BossBgm.OnBossTurn(TurnNumber);
            }
            catch (Exception e) { Logger.Log("[CharBoss] BGM 分段切换失败: " + e.Message); }

            // 小刀流：按计划重算**每张牌自己的**意图 ——
            //   · 手里剑「每 3 张攻击牌 +1 力量」的成长要按出牌顺序累加（否则越靠后的攻击预览越低）；
            //   · 终结技段数＝本回合在它之前打出的攻击数（原版 CalculatedHits 规划时是 0）。
            BladesGrowth.RecomputeAll(this, Plan);
            try
            {
                Logger.Log($"[CharBoss] 规划期 力量={Creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>()}" +
                           $" 补正={BossIntentBuilder.PendingRise(Creature)}");
            }
            catch { /* 忽略 */ }

            CharacterBosses.UI.BossHandUi.Refresh(this);
            // ★ 2026-12-03（华丽猎）：她的手牌区下方挂「抽牌堆 / 弃牌堆」按钮（只有真牌堆 Boss 才有）
            try { CharacterBosses.UI.BossPileButtons.Refresh(this); } catch { /* 纯显示 */ }

            if (MoveStateMachine != null)
            {
                MoveStateMachine.States[PlayStateId] = BuildMoveState();
            }

            // 把这一回合的意图立刻写进原版 `MoveState.Intents` / `NextMove.Intents`：
            // 玩家是在**自己的回合**里打出「眼部攻击」这类牌，那时第三方会问
            // `MonsterModel.IntendsToAttack`（= `NextMove.Intents` 里有没有 Attack/DeathBlow）。
            // 以前只在「她回合开始」发布一次 ⇒ 玩家的整个回合里那条一直是旧的（甚至空）⇒ 判成「不攻击」。
            PublishVanillaIntents();

            // 一层「黑球机」：**本回合的计划里有「眼部攻击」⇒ 她现在就获得「眼部攻击」buff**
            //（玩家看到这层 buff 就知道「这回合我要打过她，她那记眼部攻击就会给我虚弱」）。
            // 目视可见的 Power，她那回合结束时由它自己移除（见 Powers/GoForTheEyesAimPower）。
            try
            {
                bool aimsWithEyes = false;
                foreach (var play in Plan)
                {
                    string entry = string.Empty;
                    try { entry = play?.Card?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                    if (entry == "GO_FOR_THE_EYES") { aimsWithEyes = true; break; }
                }
                if (aimsWithEyes && Creature != null &&
                    Creature.GetPower<Powers.GoForTheEyesAimPower>() == null)
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<Powers.GoForTheEyesAimPower>(
                        new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                        Creature, 1m, Creature, null, false);
                    Logger.Log("[CharBoss] 她的计划里有「眼部攻击」→ 给她挂上「眼部攻击」buff" +
                               "（本回合玩家若打过她，那记眼部攻击就额外给 1 层虚弱）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 挂「眼部攻击」buff 失败: " + e.Message); }


#if STS2_111
            // 三层 2 号「Ω观」：**本回合的计划里有「不惧妖邪」⇒ 现在就挂上它的预示 buff**（用户 2026-11-16）。
            // 与上面「眼部攻击」完全同一套做法：玩家看到这层 buff 就知道「这回合我打攻击牌 ⇒
            // 她那记不惧妖邪会进平静」。buff 由 `WatcherFearNoEvilAimPower` 记「被锁玩家打过攻击牌」，
            // 她自己回合结束时摘掉。
            try
            {
                bool fearsNoEvil = false;
                foreach (var play in Plan)
                {
                    string entry = string.Empty;
                    try { entry = play?.Card?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                    if (Monsters.CharBossMonster.WatcherIdIs(entry, "FEAR_NO_EVIL")) { fearsNoEvil = true; break; }
                }
                if (fearsNoEvil && Creature != null
                    && Creature.GetPower<Powers.WatcherFearNoEvilAimPower>() == null)
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<Powers.WatcherFearNoEvilAimPower>(
                        new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                        Creature, 1m, Creature, null, false);
                    Logger.Log("[CharBoss] 她的计划里有「不惧妖邪」→ 给她挂上预示 buff"
                               + "（本回合被锁定的玩家若打出攻击牌，她那记不惧妖邪就进「平静」）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 挂「不惧妖邪」buff 失败: " + e.Message); }

            // ★ v0.2.777（用户 2026-11-19）：「新增一个 buff，也叫不惧妖邪，也用不惧妖邪的图标，
            //   在且只在红蓝观 12 及之后的**重复回合**出现，描述为：如果你在本回合打出攻击牌，
            //   观者会改为使用不惧妖邪进行无限。」
            //   与上面那个**不是同一个 buff**：上面那个有实际作用（记「被锁玩家打过攻击牌」⇒ 决定进不进平静），
            //   这一个纯提示；第 12 回合起上面那个会被置为**不显示**（`WatcherFearNoEvilAimPower.IsVisibleInternal`），
            //   所以状态栏上永远只有一个同图标同名字的 buff。
            try
            {
                // ★★ v0.2.1134（斗兽场，用户：「第12回合观者的意图还是不会因为对手攻击而切换」）：
                //   竞技场里没有「玩家打出攻击牌」这回事，判据换成**对面那只角色 Boss 本回合的意图含攻击**。
                try
                {
                    var swArena = Def?.ScriptForAct(ActIndex);
                    if (swArena?.SwitchTurn != null
                        && TurnNumber >= swArena.SwitchFromTurn
                        && Core.ArenaCompat.NoRealPlayers
                        && SwitchRebuiltForTurn != TurnNumber
                        && ArenaOpponentWantsAttack())
                    {
                        Logger.Log($"[CharBoss] 第 {TurnNumber} 回合：**对面那只 Boss 本回合意图含攻击** " +
                                   "⇒ 切成「不惧妖邪无限」");
                        RebuildForSwitch("竞技场：对手意图含攻击");
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 竞技场不惧妖邪切换失败: " + e.Message); }
                var switchScript = Def?.ScriptForAct(ActIndex);
                if (switchScript?.SwitchTurn != null && TurnNumber >= switchScript.SwitchFromTurn
                    && Creature != null
                    && Creature.GetPower<Powers.WatcherFearNoEvilHintPower>() == null)
                {
                    _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<Powers.WatcherFearNoEvilHintPower>(
                        new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                        Creature, 1m, Creature, null, false);
                    Logger.Log($"[CharBoss] 第 {TurnNumber} 回合（{switchScript.SwitchFromTurn} 起的循环段）" +
                               "⇒ 挂上提示 buff「不惧妖邪」（你打攻击牌 ⇒ 她切成不惧妖邪无限）");
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 挂「不惧妖邪」提示 buff 失败: " + e.Message); }
#endif
            // 新回合：冷却剂的「本回合黑球不打被动」清掉（上一回合用过就算了）
            DarkPassiveSuppressed = false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] PrepareTurn failed: " + e);
        }
    }

    /// <summary>
    /// 药水（炼药猎「调制」）：整场只做一次 —— 补药水栏位到设计值 + 发初始药水。
    /// 药水相关的人设（栏位数 / 初始药水 / 每瓶回血）都在 <c>BossDefinition</c> 的按幕字段里。
    /// </summary>
    private void EnsurePotionsOnce(MegaCrit.Sts2.Core.Entities.Players.Player shadow)
    {
        if (PotionsPrepared) return;
        PotionsPrepared = true;
        try
        {
            int slots = Def.PotionSlotsForAct(ActIndex);
            if (slots <= 0) return;      // 这个设计不用药水
            BossPotions.EnsureSlots(shadow, slots);
            foreach (var potion in Def.PotionsForAct(ActIndex))
            {
                if (potion != null) BossPotions.Give(shadow, potion);
            }
            int healPerPotion = Def.HealPerPotionForAct(ActIndex);
            Logger.Log($"[CharBoss] 药水就绪：栏位 {shadow.MaxPotionCount} 个，" +
                       $"带着 {BossPotions.Held(shadow).Count} 瓶" +
                       (healPerPotion > 0 ? $"（调制：每瓶回 {healPerPotion} 点生命）" : "（调制：不回血）"));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 药水初始化失败: " + e.Message);
        }
    }

    /// <summary>
    /// **玩家回合里她又拿到了能量**（神格观：进神格 ⇒ 原版 `Divinity.AfterApplied` 给 +3）⇒ 整块重规划。
    ///
    /// 为什么不能只调 <see cref="RefreshPlannedIntents"/>（v0.2.679 的死角，用户 2026-11-16 第 2 条）：
    /// 那个方法只是「拿**现有的** `Plan` 重算意图」，而 `Plan` 是**玩家回合开始前**按当时的能量排好的
    /// ⇒ 多出来的 3 点能量永远不会让它多出一张牌，面板上看到的还是旧计划。
    /// 这里按**此刻真实的** `pcs.Energy` 重跑一遍 `BossScriptPlanner.Plan`（等同 `PrepareTurn` 那条规划路径），
    /// 于是「有费就打」的牌会真的进 `Plan`（也就会真的被打出，见 `PlayPlannedCards` 的补打通道）。
    ///
    /// 位置：`TurnNumber` 在玩家回合里已经 `++` 到她**即将到来的**那一回合，所以剧本取的是同一回合。
    /// </summary>
    internal void ReplanForExtraEnergy(string why)
    {
        var pcs = Shadow?.PlayerCombatState;
        if (pcs == null) return;

        try
        {
            // 被击晕：本回合她一张都不会打，计划必须原封不动（见 `PrepareTurn` 顶部那条闸门）
            if (Stunned) return;

            var turn = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            if (turn == null)
            {
                try { RefreshPlannedIntents(); } catch { /* 下一帧兜底 */ }
                return;
            }

            // `ScriptEnergySpent` = 本回合（她的回合）已经花掉的能量；玩家回合里它刚被清零过，
            // 万一这次调用发生在她的回合中途，扣掉已花的部分才是正确预算（与补打通道同一口径）。
            var fresh = BossScriptPlanner.Plan(this, pcs, turn, TurnNumber, ScriptEnergySpent, ScriptEnergyPaid);
            Plan.Clear();
            Plan.AddRange(fresh);
            Logger.Log($"[CharBoss] {why} ⇒ 按当前能量 {pcs.Energy} 整块重规划第 {TurnNumber} 回合：" +
                       $"{Plan.Count} 张 [{string.Join(",", Plan.ConvertAll(p => p.Card.Id.Entry))}]" +
                       $"（记账 {ScriptEnergySpent}/实扣 {ScriptEnergyPaid}）");

            try { BladesGrowth.RecomputeAll(this, Plan); } catch { /* 纯显示 */ }
            PublishVanillaIntents();
            try { CharacterBosses.UI.BossHandUi.RefreshForce(this); } catch { /* 纯显示 */ }
        }
        catch (Exception e) { Logger.Log($"[CharBoss] {why} 重规划失败: " + e.Message); }
    }

    /// <summary>
    /// 按**她此刻的真实手牌**重算本回合计划并重发意图（华丽猎专用入口，2026-12-03）。
    ///
    /// 与 <see cref="ReplanForExtraEnergy"/> 的区别：那个是「能量变了、照剧本重排」，
    /// 这个是「**手牌本身变了**」—— 她的特殊效果「本能反应」会在**玩家的回合里**丢弃 1 张、抽 1 张，
    /// 手牌一变，这一回合要打什么就全变了（尤其「凑华丽」的计划）。
    /// </summary>
    internal void ReplanFromRealHand(string why)
    {
        var pcs = Shadow?.PlayerCombatState;
        if (pcs == null) return;

        try
        {
            if (Stunned) return;

            var turn = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            List<PlannedPlay> fresh;
            if (turn != null) fresh = BossScriptPlanner.Plan(this, pcs, turn, TurnNumber, ScriptEnergySpent, ScriptEnergyPaid);
            else if (GrandFinaleSilentBrain.Matches(this)) fresh = GrandFinaleSilentBrain.Plan(this, pcs, Def);
            else fresh = BossPlanner.Plan(this, pcs, Def);

            Plan.Clear();
            Plan.AddRange(fresh);
            Logger.Log($"[CharBoss] {why} ⇒ 按当前手牌 {pcs.Hand.Cards.Count} 张重规划第 {TurnNumber} 回合：" +
                       $"{Plan.Count} 张 [{string.Join(",", Plan.ConvertAll(p => p.Card.Id.Entry))}]");

            try { BladesGrowth.RecomputeAll(this, Plan); } catch { /* 纯显示 */ }
            PublishVanillaIntents();
            try { CharacterBosses.UI.BossHandUi.RefreshForce(this); } catch { /* 纯显示 */ }
            try { CharacterBosses.UI.BossPileButtons.Refresh(this); } catch { /* 纯显示 */ }
        }
        catch (Exception e) { Logger.Log($"[CharBoss] {why} 重规划失败: " + e.Message); }
    }

    /// <summary>
    /// 重算「还没打出的牌」的意图 —— 供 Boss 自己回合开始时调一次。
    ///
    /// 为什么需要：偏差认知（<c>BiasedCognitionPower</c>）在 **Boss 回合开始**掉 1 点集中（力量跟着镜像），
    /// 而意图是在**玩家回合开始**就算死的，那时这笔还没扣，所以规划时先用
    /// <see cref="BossIntentBuilder.PendingDrop"/> 从基础值里减掉 1（意图节点渲染时会再补当前力量，正好抵消）。
    /// 等 Boss 回合真的开始时，这 1 点已经扣掉了 → 必须**把基础值还原**（<c>pendingDrop = 0</c>），
    /// 否则意图节点会用「已经降过的力量」再加一次扣减，行动时显示偏低（用户实测）。
    /// </summary>
    internal void RefreshPlannedIntents()
    {
        var pcs = Shadow?.PlayerCombatState;
        if (pcs == null || Plan.Count == 0) return;

        try
        {
            // 静默猎手这类「没有充能球」的 Boss：交给成长修正统一重算
            //（它会把手里剑成长与终结技段数一起算对，并且用**真实当前力量**）
            if ((pcs.OrbQueue.Capacity) == 0)
            {
                BladesGrowth.RecomputeAll(this, Plan, planTime: false);
                Logger.Log($"[CharBoss] 意图已按真实力量重算（{Plan.Count} 张，无球）");
                PublishVanillaIntents();
                return;
            }

            var sim = new BossOrbSim(Creature, pcs.OrbQueue);
            // 「螺旋钻击」的段数 = 本回合已花费的能量之和 ⇒ 按计划顺序边算边累加（她这个时候还一张都没打，
            // 历史里没有 `EnergySpentEntry`，只能这样预判；用户 2026-10-24 报的就是它没被当成多段）。
            int spentEnergy = 0;
            // 「爪击」第二张起要把前一张的成长先算进意图（同 BossScriptPlanner 里那笔 clawPending）。
            int clawPending = 0;
            // ★ v0.2.357（用户 2026-11-04：「伤害预览没有计算它通过把弃牌堆的牌返回手牌、
            //   由特殊效果获得的力量」）：
            //   这条「有球」分支以前把 `extraDamage` 只传了 clawPending ⇒ **本回合会到账但还没到账的力量
            //   全部丢掉**（疯狂进食 / 一心化万返手 …）。而同文件的另一条分支
            //   （无球 Boss，走 `BladesGrowth.RecomputeAll`）是算这笔的，所以只有故障机器人两套 Boss 偏低。
            //   现在按剧本顺序照同一把尺子（`BossDamagePredictor.StrengthGainOfPlanned`）累加，
            //   再减掉本回合**已经真的到账**的那部分（`PlannedStrengthGainedThisTurn`）——
            //   与 `BladesGrowth` 里 `strengthPending` 的口径完全一致。
            int plannedStrength = 0;
            foreach (var play in Plan)
            {
                string entry = string.Empty;
                try { entry = play.Card.Id.Entry; } catch { /* 忽略 */ }
                int strengthPending = Math.Max(0, plannedStrength - PlannedStrengthGainedThisTurn);
                var intents = BossIntentBuilder.IntentsFor(play.Card, play.Target, 0, 0,
                    (entry == "CLAW" ? clawPending : 0) + strengthPending,
                    BossScriptPlanner.HelixExtraHits(play.Card, spentEnergy),
                    // ★ v0.2.412（用户实测：开信刀的 5 在几次重算之间从全息影像跳到高速脱离、再跳到防御）：
                    //   烟囱段数 / 开信刀档位 / 散射炮的「本回合前面会生成几张状态牌」都在**规划期**就定死了，
                    //   这里原样再用。不传的话会退化成「从剩余计划里重新数第几张技能牌」⇒ 牌一打出去序号就前移。
                    smokePerHit: play.SmokePerHit,
                    smokeHits: play.SmokeHits,
                    letterOpenerHit: play.LetterOpenerHit,
                    pendingStatusCards: play.PendingStatusCards,
                    // ★ v0.2.527：钢铁风暴的段数（= 本回合丢掉的张数）牌面上没有变量，
                    //   规划期由剧本算好存进 `GeneratedShivs`；这条重算路以前没传 ⇒ 面板只剩「强化」。
                    shivOverride: entry == "STORM_OF_STEEL" ? Math.Max(0, play.GeneratedShivs) : 0,
                    // ★ 2026-11-10：星尘/辐射的段数（辉星口径）在规划期定死，这里原样再用
                    starHits: play.StarHits,
                    // ★ 2026-11-14：群蛇形态的「这张牌会因此多打 N」（规划期定死，这里原样再用）
                    serpentDamage: play.SerpentDamage,
                    // ★ v0.2.691：姿态倍率 / 本回合前面点穴叠的印记（规划期定格）
                    stanceMul: Math.Max(1, play.StanceMul),
                    pendingMarks: Math.Max(0, play.PendingMarks),
                    // ★ v0.2.1101：精准（`Accuracy`）本回合到这张牌出手时会上身多少层小刀加伤 ——
                    //   规划期由 `BladesGrowth` 按计划走一遍算好存进 `PendingAccuracy`，这里原样复用
                    pendingAccuracy: Math.Max(0, play.PendingAccuracy),
                    playCount: Math.Max(1, play.PlayCount),   // 回响形态重打（群蛇那条要 ×2）
                    // ★ v0.2.1408：全身撞击 / 罗汉手 / 水之砂暴 的「出手时的格挡（沙壁）」基数 ——
                    //   以前这条重算路径**没传**，一律落成 -1 ⇒ 日志里全是「计划里先给的格挡 -1」。
                    bodySlamBlock: play.BodySlamBlock,
                    aoeFromCaller: true);
                // ★ 2026-11-10（用户：「暴风雨激发电球的 8×2 意图被吃掉了（回合开始时闪了一下）」）：
                //   `BossOrbSim.Predict(card, xEnergy)` 的 **X 是参数**，默认 0 —— 规划期
                //   （`BossScriptPlanner`）会传「这张 X 费牌出手时还剩多少能量」，这里以前没传 ⇒
                //   「暴风雨」重算时被当成生成 **0 颗**闪电球 ⇒ 激发意图整条消失。
                //   所以规划期能看到 8×2、紧接着一重算就没了（用户看到的"闪一下"）。
                //   规划期存的 `play.Cost` 对 X 费牌就是那个 X（见 BossScriptPlanner 的 IsXCost 分支：
                //   `if (IsXCost(card)) cost = Math.Max(0, energy);`）。
                int xEnergyForOrbs = 0;
                try { if (play.Card.EnergyCost.CostsX) xEnergyForOrbs = Math.Max(1, play.Cost); }
                catch { xEnergyForOrbs = 0; }
                BossOrbSim.AppendIntents(intents, sim.Predict(play.Card, xEnergyForOrbs), 0,
                                         BossIntentBuilder.RandomAimIsElsewhere(play.Card));
                play.Intents = intents;
                try
                {
                    spentEnergy += Math.Max(0, play.Cost);
                    if (entry == "CLAW")
                        clawPending += (int)Math.Round((double)play.Card.DynamicVars["Increase"].BaseValue);
                    plannedStrength += BossDamagePredictor.StrengthGainOfPlanned(play.Card, this);
                }
                catch { /* 忽略 */ }
            }
            if (plannedStrength > 0)
            {
                Logger.Log($"[CharBoss] 意图已按「集中已扣」重算（{Plan.Count} 张；本回合待到手力量 {plannedStrength}，" +
                           $"已到账 {PlannedStrengthGainedThisTurn}）");
            }
            else
            {
                Logger.Log($"[CharBoss] 意图已按「集中已扣」重算（{Plan.Count} 张）");
            }
            PublishVanillaIntents();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 意图重算失败: " + e.Message);
        }
    }

    /// <summary>
    /// 把当前计划的意图**顺带写进原版 <c>MoveState.Intents</c>**，让别的 mod 也能看见。
    ///
    /// 起因：薄荷尖塔那种「把本回合将受到的总伤害显示在玩家血条右侧」的 mod，是靠读原版意图
    /// （<c>MonsterModel.GetIntents()</c> → 当前 <c>MoveState.Intents</c>）来算的。我们这排意图是
    /// 自己画在手牌栏里的，原版那条一直是空的 ⇒ 它算不到角色 Boss 的伤害（用户实测）。
    /// 这里只是把计划里已有的意图原样搬进原版字段，不新增/不改变任何战斗行为。
    /// </summary>
    /// <summary><c>MoveState.Intents</c> 的后备字段（只反射查一次，拿到就缓存）。</summary>
    private static System.Reflection.FieldInfo? IntentsBackingField;

    internal void PublishVanillaIntents()
    {
        try
        {
            var machine = MoveStateMachine;
            var log = machine?.StateLog;
            if (log == null || log.Count == 0) return;

            MoveState? state = null;
            for (int i = log.Count - 1; i >= 0 && i >= log.Count - 4; i--)
            {
                if (log[i] is MoveState move) { state = move; break; }
            }

            var all = new List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent>();
            // 被击晕（吹哨等）：这一回合她一张牌都不会打 ⇒ 发布**空意图**。
            // 为什么不是直接 return：那样会把上一回合的旧意图留在 `state` / `NextMove` 上，
            // 第三方模组（薄荷尖塔那种「本回合将受到多少伤害」）就会照旧报出伤害 —— 那是假的。
            // 也不能把计划里的意图照旧发出去：她不会打，发出去同样是在骗第三方。
            bool stunned = Stunned;
            if (!stunned && Plan != null)
            {
                foreach (var play in Plan)
                {
                    if (play?.Intents == null) continue;
                    all.AddRange(play.Intents);
                }
            }

            // ⚠ 光写「状态机日志里那个 MoveState」**不够**（用户 2026-10-26 报的 bug）：
            //   「Boss 要打攻击牌时不算作攻击意图 ⇒ 眼部攻击上不了虚弱，别的模组的同类牌也一样」。
            // 反编译：`GoForTheEyes.OnPlay` 判断的是 `cardPlay.Target.Monster.IntendsToAttack`，而
            // <code>
            // MonsterModel.IntendsToAttack => NextMove.Intents.Any(i => i.IntentType is Attack or DeathBlow)
            // </code>
            // 也就是说别人问的是 **`NextMove`**，而 `NextMove` 是 `RollMove` 那一刻定下的实例 ——
            // 我们每回合 `States[PlayStateId] = BuildMoveState()` 换的是**新实例**，
            // `NextMove` 很可能还指着上一轮那个（甚至是我们还没填意图的那个）⇒ 意图虽然画出来了，
            // 但「他这一手是不是攻击」对第三方永远是否。
            // 所以这里**同时**写两处：日志里那个 state + `NextMove`（真正被问的那个）。
            // 展示牌（所向无敌 / 被烧掉后回合结束自动打出的彼岸咆哮…）的意图也要并进来，
            // 否则第三方问 `IntendsToAttack` 拿不到那条攻击意图。
            if (!stunned && DisplayPlays != null)
            {
                foreach (var displayPlay in DisplayPlays)
                {
                    if (displayPlay?.Intents == null) continue;
                    all.AddRange(displayPlay.Intents);
                }
            }

            // ★★ v0.2.1268 → v0.2.1269（用户 2026-12-15 两次追问）：
            //   「它是不是读不到机器人 boss 的充能球，一点不带防的」
            //   「这里要挨 20 它防了 16 就不防了（还有费），是充能球伤害读不全吗」
            //   ⇒ 她**不靠牌**造成的那一整组伤害（我们手牌栏最左侧的「独立意图」：冰雹风暴 / 炸弹 /
            //     充能球被动 / 药水 / 抱抱先生 / 水银沙漏 / 黑洞 / 欧米伽）以前**从不进 `NextMove.Intents`**
            //     ⇒ 只读原版意图的第三方（SpireAdvisor / 薄荷尖塔 / 随机数预测）一个数都算不到。
            //     实机那一回合（彩虹，剧本 [热修复, 全息图, 热修复]，一张攻击牌都没有）：实际要挨
            //     冰雹风暴 8 + 闪电球 6 + 玻璃球 6 = 20，而原版意图里只有 0 ⇒ 顾问以为「不用挡」。
            //   现在整组发布成**一条原版攻击意图**（`Core/BossSourcelessDamage` 汇总）：
            //   她的原版意图条本来就被我们隐藏（日志「已隐藏原版意图条」）⇒ 玩家界面不会多出图标，
            //   纯粹给第三方读；也不做 `RandomAimIsElsewhere` 这种本地判断，保证两端一致。
            //   ⚠ 薄荷尖塔/随机数预测那边手工补的那几笔**同时撤掉**（它们自己读意图就算上了，不撤就是双份）。
            try
            {
                if (!stunned)
                {
                    int sourceless = Core.BossSourcelessDamage.Total(this, out string orbBreak);
                    if (sourceless > 0)
                    {
                        // v0.2.1418：这条汇总也是无来源伤害 —— 这一份给第三方读（薄荷尖塔 / 随机数预测 / AI 顾问），
                        // 换成新意图后 `IntentType` 仍是 `Attack`（用户口径：「它本来就应该被算做即将受到的伤害」）。
                        // 这一整组多数是全体（冰雹风暴 / 炸弹 / 球被动群体 / 水银沙漏 / 黑洞 / 欧米伽）⇒ aoe: true。
                        all.Add(Core.SourcelessAttack.Make(sourceless, 1, aoe: true));
                        if (_orbIntentLogs++ < 10)
                        {
                            Logger.Log($"[CharBoss] 原版意图：补进无来源伤害 {sourceless} 点（{orbBreak}）" +
                                       "—— 只读原版意图的第三方（AI 顾问 / 薄荷尖塔 / 随机数预测）本来一个数都看不到");
                        }
                    }
                }
            }
            catch { /* 纯显示数据：算不出来就当没有这一条 */ }

            var field = IntentsBackingField ??= typeof(MoveState).GetField("<Intents>k__BackingField",
                             System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        ?? typeof(MoveState).GetField("_intents",
                             System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field == null)
            {
                Logger.Log("[CharBoss] 发布原版意图失败：找不到 MoveState.Intents 的后备字段");
                return;
            }

            // ★ v0.2.851（用户 2026-11-21：「boss 的意图还在变」的**显示侧**那一半）：
            //   以前只要 `Plan` 暂时为空就发一份**空意图**出去 —— 而那行日志实证（14:38:41 / 14:38:57）：
            //     `⚠ 意图在她第 1 回合**内**变化：[DefendIntent|] → []`
            //   就发生在「她这一手的最后一张牌刚打完」那一刻（面板同时打了「计划 0 张」）。
            //   玩家眼里就是意图图标**先消失再出现**（= 变了一次），第三方（薄荷尖塔）也会瞬间清零。
            //   现在：**计划为空不等于「她没有任何意图」** —— 除非她被击晕（那种情况空意图才是真的）。
            //   保留上一次发布的内容，等下一次真·重排再覆盖。
            bool publishEmpty = all.Count == 0 && !stunned;
            if (publishEmpty)
            {
                if (_emptyPublishLogs++ < 4)
                {
                    Logger.Log("[CharBoss] 计划暂时为空 ⇒ **不清空**已发布的原版意图" +
                               "（避免回合内意图「消失再出现」）");
                }
            }
            else if (state != null) field.SetValue(state, all);

            // ★ v0.2.850（用户 2026-11-21：「装载小姐姐时，boss 的意图又在回合中变化了」）：
            //   把**同一回合内**意图内容的变化抓出来 —— 谁把意图改了、从什么变成什么。
            //   只在她这一回合还没结束、且内容真的变了的时候打一行（每条最多几次），
            //   下一次复现时这一行就能指出是「我们自己的重算」还是「外部模组改的」。
            if (!publishEmpty)
            {
                try
                {
                    var fp = new System.Text.StringBuilder();
                    foreach (var it in all) fp.Append(FpOf(it)).Append('|');
                    string now = fp.ToString();
                    if (TurnNumber == _lastPublishedTurn && _lastPublishedFp != null && _lastPublishedFp != now &&
                        _intentChangeLogs++ < 12)
                    {
                        Logger.Log($"[CharBoss] ⚠ 意图在她第 {TurnNumber} 回合**内**变化：" +
                                   $"[{_lastPublishedFp}] → [{now}] | 调用栈:" + TopFrames());
                    }
                    _lastPublishedFp = now;
                    _lastPublishedTurn = TurnNumber;
                }
                catch { /* 诊断失败忽略 */ }
            }

            MoveState? next = null;
            try { next = NextMove; } catch { next = null; }
            if (next != null && !ReferenceEquals(next, state))
            {
                if (!publishEmpty)
                {
                    field.SetValue(next, all);
                    if (_nextMoveMismatchLogs++ < 8)
                    {
                        Logger.Log("[CharBoss] 原版意图：NextMove 与状态机日志里那个 MoveState **不是同一个实例** ⇒ " +
                                   "已把本回合意图同时写进 NextMove（否则「他这一手算不算攻击」对第三方恒为否）");
                    }
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 发布原版意图失败: " + e.Message);
        }

        // ★ v0.2.1267（用户 2026-12-15）：「把意图表（大部分 boss 的意图都是固定的）喂给它」
        //   ⇒ 顺手把**下一回合**的预览意图写进 `CHARBOSS_THINK`（第三方 AI 顾问 SpireAdvisor 的
        //   「下一手预测」读的就是它 —— 见 Core/BossNextTurnPreview.cs）。
        PublishThinkPreview();
    }

    /// <summary>上一次算「下一回合预览」时的回合号（每回合只算一次；新战斗要清零）。</summary>
    private int _thinkPreviewTurn = -1;

    /// <summary>
    /// 「她**下一回合**的意图」写进 <see cref="ThinkStateId"/> 那个状态 —— 第三方 AI 顾问
    /// （SpireAdvisor）的预测表会顺着 `NextMove.FollowUpStateId` 走到它，把它的 `Intents` 记成
    /// 「下一回合会发生什么」。0.2.1265 起那里放的是占位 `UnknownIntent`，现在是**真的剧本意图**。
    ///
    /// 只改 THINK 状态的意图，本回合的意图（`NextMove` / `StateLog`）一个字不动 ⇒ 玩家看到的面板、
    /// 薄荷尖塔/随机数预测算的本回合伤害都不受影响。每回合只算一次（要造卡的副本）。
    /// </summary>
    internal void PublishThinkPreview()
    {
        try
        {
            var machine = MoveStateMachine;
            if (machine == null) return;
            if (!machine.States.TryGetValue(ThinkStateId, out var think) || think == null) return;

            int wantTurn = TurnNumber + 1;
            if (_thinkPreviewTurn == wantTurn) return;      // 本回合已经算过

            var preview = Core.BossNextTurnPreview.For(this, wantTurn);
            var field = IntentsBackingField ??= typeof(MoveState).GetField("<Intents>k__BackingField",
                             System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                         ?? typeof(MoveState).GetField("_intents",
                             System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field == null) return;

            field.SetValue(think, preview);
            _thinkPreviewTurn = wantTurn;

            if (_thinkPreviewLogs++ < 12)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var it in preview) sb.Append(FpOf(it)).Append('|');
                Logger.Log($"[CharBoss] 下一回合预览（喂给 AI 顾问的预测）：第 {wantTurn} 回合 → [{sb}]");
            }
        }
        catch (Exception e)
        {
            if (_thinkPreviewLogs++ < 4)
            {
                Logger.Log("[CharBoss] 下一回合预览失败（忽略）: " + e.Message);
            }
        }
    }

    /// <summary>「下一回合预览」这条日志最多打几次。</summary>
    private static int _thinkPreviewLogs;

    /// <summary>「补进充能球被动」这条日志最多打几次。</summary>
    private static int _orbIntentLogs;

    /// <summary>「NextMove 与日志里的 MoveState 不是同一个实例」这条诊断最多打几次。</summary>
    private static int _nextMoveMismatchLogs;

    // ── 意图「回合内变化」诊断（v0.2.850）────────────────────────────
    private string? _lastPublishedFp;
    private int _lastPublishedTurn = -1;
    private int _intentChangeLogs;

    /// <summary>「计划暂时为空 ⇒ 不清空意图」这条诊断最多打几次（v0.2.851）。</summary>
    private static int _emptyPublishLogs;

    /// <summary>一个意图的短指纹（类型 + 常见数值字段），只用于比较「变没变」。</summary>
    private static string FpOf(MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent? it)
    {
        if (it == null) return "-";
        var t = it.GetType();
        string s = t.Name;
        foreach (var name in new[] { "Damage", "Amount", "Repeat", "Hits" })
        {
            try
            {
                var p = t.GetProperty(name, System.Reflection.BindingFlags.Instance |
                                            System.Reflection.BindingFlags.Public |
                                            System.Reflection.BindingFlags.NonPublic);
                if (p == null || p.GetIndexParameters().Length > 0) continue;
                var v = p.GetValue(it);
                if (v != null) s += ":" + name + "=" + v;
            }
            catch { /* 忽略 */ }
        }
        return s;
    }

    /// <summary>调用栈前几帧（跳过我们自己的诊断方法），用来说明「谁改的意图」。</summary>
    private static string TopFrames()
    {
        try
        {
            var lines = Environment.StackTrace.Split('\n');
            var sb = new System.Text.StringBuilder();
            int taken = 0;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.Contains("FpOf") || line.Contains("TopFrames") || line.Contains("PublishVanillaIntents")) continue;
                sb.Append(" « ").Append(line.Length > 90 ? line.Substring(0, 90) : line);
                if (++taken >= 3) break;
            }
            return sb.ToString();
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// 她**这一手会不会真的打出攻击牌**（给 `BossIntendsToAttackPatch` 用）。
    ///
    /// 用户 2026-10-26 的口径：「只看打没打攻击牌，而不是意图里包不包含攻势」——
    /// 因为她有「群蛇形态」这类**每张牌都补一条攻势意图**的效果，用意图判断会把
    /// 「只出技能牌的回合」也说成攻击（眼部攻击就能白上虚弱了）。
    ///
    /// 算进来的一律是**真会打出去的攻击牌**：
    ///   · 计划里类型为 Attack 的牌；
    ///   · 会生成小刀的那类牌（小刀当回合就会被逐把打出去，刀也是攻击牌）；
    ///   · 展示牌（奇巧被丢弃后自动打出）里是攻击牌的（例如翻越撑击 / 连续反弹）；
    ///   · 她手牌里已经躺着的小刀（回合末会打出去，见 `SilentBlades.FrontloadRealShivs`）。
    /// </summary>
    internal bool PlansToAttackWithCards()
    {
        try
        {
            if (Plan != null)
            {
                foreach (var play in Plan)
                {
                    if (play?.Card == null) continue;
                    try { if (play.Card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) return true; }
                    catch { /* 单张读不到就跳过 */ }
                    if (play.GeneratedShivs > 0) return true;
                }
            }

            if (DisplayPlays != null)
            {
                foreach (var play in DisplayPlays)
                {
                    if (play?.Card == null) continue;
                    try { if (play.Card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) return true; }
                    catch { /* 忽略 */ }
                }
            }

            var hand = Shadow?.PlayerCombatState?.Hand?.Cards;
            if (hand != null)
            {
                foreach (var card in hand)
                {
                    if (card == null) continue;
                    if (ShivPlays.IsShiv(card)) return true;
                }
            }

            // 回合结束会自动打出的那张（彼岸咆哮）：本身是攻击牌 ⇒ 这一手就算攻击
            // （用户 2026-10-31：要能被「眼部攻击」这类判定认出来）。
            try
            {
                var autoType = AutoPlayFromExhaustCardType();
                if (autoType != null)
                {
                    var model = MegaCrit.Sts2.Core.Models.ModelDb.GetById<MegaCrit.Sts2.Core.Models.CardModel>(
                        MegaCrit.Sts2.Core.Models.ModelDb.GetId(autoType));
                    if (model != null &&
                        model.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) return true;
                }
            }
            catch { /* 忽略 */ }
        }
        catch { /* 读不到就按「不攻击」——宁可少判也不误判 */ }
        return false;
    }

    /// <summary>
    /// 这一回合「**被烧掉、回合结束会在消耗牌堆里自动打出**」的那张剧本牌的**类型**
    /// （例如彼岸咆哮 <c>HowlFromBeyond</c>）；没有就返回 null。
    ///
    /// 依据是剧本的 <see cref="BossTurn.FreePlayExhaustEntry"/>：它写着「回合结束从消耗牌堆自动打出的那张牌
    /// 的 entry」，这里按 entry 在当回合的剧本牌里找回**是哪张牌**，用来发布攻击意图 / 判定攻击
    /// （用户 2026-10-31：这张牌也要有群伤攻击意图，并且能被「眼部攻击」之类认成攻击）。
    /// </summary>
    private Type? AutoPlayFromExhaustCardType()
    {
        try
        {
            var script = Def?.ScriptForAct(ActIndex);
            if (script == null) return null;

            // ⚠ v0.2.259：**不能只看 `TurnNumber`** —— 玩家回合里显示的是她**下一手**的意图，
            //   那时 `TurnNumber` 还是上一个回合 ⇒ 取错剧本 ⇒ 意图里没有彼岸咆哮（用户 2026-10-31 实测「还是没有」）。
            //   所以两个都试：当前回合优先，其次下一回合。
            foreach (int turn in new[] { TurnNumber, TurnNumber + 1 })
            {
                var turnScript = script.TurnAt(turn);
                string? entry = turnScript?.FreePlayExhaustEntry;
                if (string.IsNullOrEmpty(entry) || turnScript?.Cards == null) continue;

                foreach (var sc in turnScript.Cards)
                {
                    if (sc?.Card == null) continue;
                    string cardEntry;
                    try { cardEntry = MegaCrit.Sts2.Core.Models.ModelDb.GetId(sc.Card).Entry ?? ""; }
                    catch { continue; }
                    if (cardEntry == entry)
                    {
                        if (_autoPlayIntentLogs++ < 6)
                        {
                            Logger.Log($"[CharBoss] 自动打出牌定位：她用第 {turn} 回合的剧本 ⇒ {cardEntry}" +
                                       $"（当前 TurnNumber={TurnNumber}）");
                        }
                        return sc.Card;
                    }
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>「自动打出牌定位」日志最多打几次。</summary>
    private static int _autoPlayIntentLogs;

    /// <summary>
    /// 招式本体：故意不带意图 —— Boss 头顶那排意图会和手牌栏里每张牌下方的意图重复，
    /// 所以意图只在手牌栏里显示（见 <c>BossHandPanel</c>）。
    /// </summary>
    private MoveState BuildMoveState()
        => new(PlayStateId, PlayPlannedCards) { FollowUpStateId = ThinkStateId };

    /// <summary>
    /// 天赋君权（<c>DivineRight</c>）：原版靠「进入房间时 +3 辉星」（<c>AfterRoomEntered</c>），
    /// 而影子玩家收不到房间事件 ⇒ 他的星恒为 0，吃星的牌（群星斗篷 1 星、陨星 2 星）全都打不出。
    /// 这里每回合把他补到遗物给的数量（默认 3 星），直接写后备字段以保证规划前就生效。
    /// </summary>
    /// <summary>本场战斗的「天赋君权 +3 星」是否已经给过（只给一次，别每回合抬）。</summary>
    private bool _starterStarsGiven;

    private void EnsureStarterStars(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs)
    {
        try
        {
            // ⚠ 只在**本场战斗开始时**给一次（用户 2026-10-28 实测：每回合抬到 3 星会让
            //   「花掉星以后」又被补回来 —— 第 1 回合结束剩 2 星，他回合开始被抬成 3，
            //   再叠加汇流+的下回合 +2 就成了 5 星，而正确应该是 2 + 2 = 4 星）。
            if (_starterStarsGiven) return;

            int want = 0;
            var relics = Shadow?.Relics;
            for (int i = 0; i < (relics?.Count ?? 0); i++)
            {
                var relic = relics![i];
                if (relic == null) continue;
                string entry;
                try { entry = relic.Id.Entry; } catch { continue; }
                if (entry != "DIVINE_RIGHT") continue;
                try { want = Math.Max(0, (int)relic.DynamicVars["Stars"].BaseValue); }
                catch { want = 3; }
                break;
            }
            if (want <= 0) { _starterStarsGiven = true; return; }
            _starterStarsGiven = true;
            if (pcs.Stars >= want) return;

            int before = pcs.Stars;
            // Stars 是公开可写的（内部就是 `Stars = ...`），日志里能看到 0 → 3
            pcs.Stars = want;
            Logger.Log($"[CharBoss] 天赋君权：辉星 {before} → {pcs.Stars}（原版进入房间 +{want}，影子玩家收不到）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 天赋君权补星失败: " + e.Message);
        }
    }

    /// <summary>
    /// 她**出牌阶段开始前**用当前真实能量重规划一次（`PlayPlannedCards` 里调用）。
    ///
    /// 为什么需要（用户 2026-10-23 实测：「意图显示要打的牌最后她没打」）：
    /// 计划是在**玩家回合里**算的，而有些牌的**耗能会变** ——
    /// 例如「忧郁 `Melancholy`：每当有任何生物死亡，这张牌的耗能 -1」。
    /// 玩家在回合里杀掉召唤物后，它的耗能就降了，计划里却还按旧值记账
    /// ⇒ 计划以为打得起、实际打不出（出牌前的资源兜底会把牌拦掉）。
    /// 此刻 `pcs.Energy` 正是本回合的能量，所以重新规划得到的计划才与真正的执行一致。
    /// </summary>
    internal void ReplanAtPlayStart()
    {
        try
        {
            // ⚠ **只给灵魂骨**（身上有「灵魂绑定」）。别的 Boss 的剧本是按回合初那份计划调好的，
            // 这里重算会改变它们的节奏（用户要求：别的 Boss 别动）。
            if (Creature?.GetPower<Powers.BossSoulBoundPower>() == null) return;

            var pcs = Shadow?.PlayerCombatState;
            var turn = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            if (pcs == null || turn == null) return;

            var fresh = Core.BossScriptPlanner.Plan(this, pcs, turn, TurnNumber);
            Plan.Clear();
            Plan.AddRange(fresh);
            Logger.Log($"[CharBoss] 出牌前按真实能量重规划：{Plan.Count} 张 " +
                       $"[{string.Join(",", Plan.ConvertAll(p => p.Card.Id.Entry))}]（能量 {pcs.Energy}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 出牌前重规划失败: " + e.Message);
        }
    }

    /// <summary>
    /// **第 12 回合起「玩家打出攻击牌 ⇒ 当回合立刻换成『不惧妖邪无限』」**（用户 2026-11-19）。
    ///
    /// 把这一回合的**手牌 + 计划 + 意图 + 手牌栏**当场按切换段重建一遍。
    ///
    /// 为什么必须连手牌一起重建（只换 `Plan` 不够）：
    /// `PrepareTurn` 是在**玩家回合开始**那一刻由 `MonsterModel.RollMove` 触发的，它已经按
    /// **默认段**把第 12 回合的手牌造好了（暴怒+/供奉/内心宁静…）。而切换段打的是
    /// 「暴怒+ / 供奉 / **不惧妖邪**」⇒ 手里根本没有不惧妖邪，只换计划的话
    /// `BossScriptPlanner.Matches` 会把它们全判成「不在手牌」，等于一张都打不出来。
    ///
    /// 走的是 `PrepareTurn` 里**同一条**造手牌的路（循环进阶 + 进阶加成 + 已被能量汲取升级的），
    /// 所以升级状态、附魔、`HoldInstead` 这些都和正常回合完全一致。
    /// </summary>
    internal void RebuildForSwitch(string why) => RebuildForSwitch(why, null);

    /// <summary>
    /// v0.2.1142：允许**显式指定**用哪一段剧本重建。竞技场里 `TurnAt` 就算置了 `PlayerAttackWatch.Flag`
    /// 也仍然返回「普通回合」（日志实证：换段后还是 12 张 WATCHER_ERUPTION_P…）⇒ 直接传 `SwitchTurn`。
    /// </summary>
    internal void RebuildForSwitch(string why, Core.BossTurn? useTurn)
    {
        try
        {
            var pcs = Shadow?.PlayerCombatState;
            var script = Def?.ScriptForAct(ActIndex);
            if (pcs == null || script == null || Shadow == null) return;

            var turn = useTurn ?? script.TurnAt(TurnNumber);
            if (turn == null) { try { RefreshPlannedIntents(); } catch { /* 忽略 */ } return; }

            // ① 手牌按切换段重建（与 PrepareTurn 第 259~269 行同一套合并规则）
            var merged = new List<Type>(script.UpgradeSetFor(script.CycleAt(TurnNumber)));
            foreach (var t in AscensionUpgradeTypes()) if (!merged.Contains(t)) merged.Add(t);
            foreach (var t in PersistentlyUpgradedTypes()) if (!merged.Contains(t)) merged.Add(t);
            BossScriptRunner.BuildHand(CombatState, Shadow, pcs, turn, merged.ToArray());

            // ② 计划重排（`BossScriptPlanner` 自己会把「打不起 / 不在手牌」的剔掉并打日志）
            Plan.Clear();
            Plan.AddRange(BossScriptPlanner.Plan(this, pcs, turn, TurnNumber));

            // ③ 意图 + 手牌栏
            try { BladesGrowth.RecomputeAll(this, Plan); } catch { /* 纯显示 */ }
            PublishVanillaIntents();
            try { CharacterBosses.UI.BossHandUi.RefreshForce(this); } catch { /* 纯显示 */ }

            SwitchRebuiltForTurn = TurnNumber;
            Logger.Log($"[CharBoss] {why} ⇒ 第 {TurnNumber} 回合当场换成切换段：" +
                       $"{Plan.Count} 张 [{string.Join(",", Plan.ConvertAll(p => p.Card.Id.Entry))}]" +
                       $"（手牌 {pcs.Hand.Cards.Count} 张）");
        }
        catch (Exception e) { Logger.Log($"[CharBoss] {why} 重建失败: {e.Message}"); }
    }

    /// <summary>这张牌是不是「充电」（下回合 +1 能量，需要自己记账）。</summary>
    private static bool IsChargeBattery(CardModel card){
        try { return card.Id.Entry == "CHARGE_BATTERY"; }
        catch { return false; }
    }

    /// <summary>
    /// 「下回合 +N 能量」（<c>EnergyNextTurnPower</c>：「拖延」「汇流」这类牌给的）手动结算 ——
    /// 只有定义里 <see cref="BossDefinition.HonorsNextTurnEnergyActs"/> 声明过的幕才真的兑现。
    ///
    /// 原版到期是靠 <c>EnergyNextTurnPower.AfterEnergyReset(player)</c>，而那个钩子只对
    /// <c>CombatState.Players</c> 里的人派发，影子 Player 不在里面 ⇒ 既不兑现也永不过期
    /// （<c>BossHookBridge.RemoveNextTurnPowers</c> 在它回合开始只负责删）。
    /// 二层灵魂骨的「拖延+」= 下回合 2 费，第 2 回合「守墓人(1)+死者苏生(3)+死亡行军(0)」正好靠它凑够 5 点。
    /// ★ 0.115（2026-12-11）：死亡行军 1 费 → **0 费** ⇒ 那一套只要 4 点，多出来的 1 点剧本明确不打牌
    ///   （见 `SoulBoneScript.TurnEnergy` 的对账注释）。这里只负责把能量发到位，**不按牌费推算数额**。
    ///
    /// ⚠ 必须在**这里**（算本回合能量的那一处）读，因为剧本第 3 回合的 <c>Energy</c> 覆盖要能叠加它。
    /// </summary>
    private int PendingNextTurnEnergyCredit()
    {
        try
        {
            if (!Def.HonorsNextTurnEnergyForAct(ActIndex)) return 0;

            var power = Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.EnergyNextTurnPower>();
            if (power == null) return 0;
            if (ReferenceEquals(power, _creditedNextTurnEnergy)) return 0;   // 同一层只补一次
            _creditedNextTurnEnergy = power;

            int amount = Math.Max(0, (int)Math.Round((double)power.Amount));
            // 先清零再移除：PowerCmd.Remove 没 await，移除没落地时下回合会再结算一次
            //（用户 2026-10-28：汇流的下回合辉星被提前/重复结算、星数对不上）。
            try { power.SetAmount(0); } catch { /* 忽略 */ }
            _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Remove(power);          // 结算完就移除（原版也是）
            return amount;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 下回合能量结算失败: " + e.Message);
            return 0;
        }
    }

    /// <summary>已经补过能量的那一层「下回合 +N 能量」（防止同一回合被重复补算）。</summary>
    private MegaCrit.Sts2.Core.Models.Powers.EnergyNextTurnPower? _creditedNextTurnEnergy;

    // ── 灵魂绑定（二层灵魂骨）的抽牌记账 ───────────────────────────────────────
    //
    // 用户 2026-10-23 的口径：
    //   · 玩家**回合内额外抽牌** → 自动化计数 + 死亡行军增伤；**回合开始补手牌不算**；
    //   · 她**自己回合开始抽的牌**（每回合 3 张 = 手牌 5 − 涅奥的祝福 2）→ 只加自动化计数，不加死亡行军；
    //   · 她**回合内额外抽牌** → 自动化计数 + 死亡行军增伤（牌本身不搬，见 ShadowBossNoDrawPatch）。

    /// <summary>玩家上个回合内额外抽了几张（她回合开始时折算成「她自己也抽了这么多张」）。</summary>
    internal int PendingDrawCredits;

    /// <summary>她**本回合**已经真的发生的「回合内抽牌」次数（把意图里预补的那部分收回来）。</summary>
    internal int HerOwnDrawsThisTurn;

    /// <summary>意图需要重算（抽牌数 / 奥斯提生命变了）。由每帧驱动做，避免在结算中途重排 UI。</summary>
    internal bool IntentsDirty;

    /// <summary>
    /// 她**本回合**已经真的打出的「灵魂」张数。
    /// 灵魂风暴的伤害 = 消耗牌堆里每张灵魂 +4，而「灵魂」是 Exhaust 牌 ⇒ 打一张就多一张。
    /// 意图在规划期已把这回合**将要**打出的灵魂提前算进去了，这里记账后把预补的那份收回来。
    /// </summary>
    internal int SoulsPlayedThisTurn;

    /// <summary>
    /// 她**本回合**已经真的给奥斯提加了多少生命（召唤 / 灵魂×吞噬生命）。
    /// 「出击」的伤害 = base + 1 × 奥斯提生命，意图里已按剧本把这回合**将要**加的生命提前补了，
    /// 这里记账后把预补的那份收回来（用户 2026-10-23 要求出击要提前算吞噬生命与灵魂加的生命）。
    /// </summary>
    internal int OstyHpGainedThisTurn;

    // ── 意图「预补池」 ───────────────────────────────────────────────────────
    //
    // 用户 2026-10-23 的口径（原话）：
    //   「对她伤害意图的『补偿』应该在伤害确实增加后再撤回来，增加多少撤多少」，
    //   「别让她的伤害在她出牌过程中来回闪」。
    //
    // 所以预补不再每帧按剧本重算，而是在**规划期一次性冻结**成这几个数字；
    // 之后每有一笔真实增量到账，就按「每单位多少」从池子里扣掉同样的量。
    // 这样任何时候「显示值 = 真实值 + 池子里剩的」，两边同步移动 ⇒ 数字只会单向变化，不会闪。

    /// <summary>死亡行军：本回合她「还没真的抽到」的那几张牌带来的加伤（真的抽到一张就扣一点）。</summary>
    internal int DrawCompensation;

    /// <summary>灵魂风暴：本回合她「还没打出的灵魂」带来的加伤。</summary>
    internal int SoulStormCompensation;

    /// <summary>出击：本回合「还没给奥斯提加到」的生命带来的加伤。</summary>
    internal int UnleashCompensation;

    /// <summary>每抽 1 张牌给死亡行军加多少（牌面的 `ExtraDamage`，通常 4）。</summary>
    internal int DeathMarchPerDraw;

    /// <summary>每张灵魂给灵魂风暴加多少（`ExtraDamage`，未升级 4 / 升级 6）。</summary>
    internal int SoulStormPerSoul;

    /// <summary>每 1 点奥斯提生命给出击加多少（`ExtraDamage`，出击是 1）。</summary>
    internal int UnleashPerOstyHp;

    /// <summary>
    /// 她**本回合**已经真的从剧本牌身上拿到的力量（烙印「获得 1 点力量」这类）。
    /// 意图里已经把「本回合将要拿到的力量」提前补进攻击预览了，这里真的到账多少就撤多少
    /// （用户 2026-10-23：烙印加力量要把伤害预览也提前补上，加上力量后再撤回去）。
    /// </summary>
    internal int PlannedStrengthGainedThisTurn;

    /// <summary>她本回合真的多抽了 <paramref name="draws"/> 张 → 从死亡行军的预补里撤掉同样的量。</summary>
    internal void WithdrawDrawCompensation(int draws)
    {
        if (draws <= 0 || DrawCompensation <= 0) return;
        int amount = Math.Min(DrawCompensation, Math.Max(1, DeathMarchPerDraw) * draws);
        DrawCompensation -= amount;
        Logger.Log($"[CharBoss] 死亡行军预补 {amount} 已撤回（真的抽到 {draws} 张，剩余预补 {DrawCompensation}）");
    }

    /// <summary>她本回合真的打出 <paramref name="souls"/> 张灵魂 → 从灵魂风暴的预补里撤掉同样的量。</summary>
    internal void WithdrawSoulCompensation(int souls)
    {
        if (souls <= 0 || SoulStormCompensation <= 0) return;
        int amount = Math.Min(SoulStormCompensation, Math.Max(1, SoulStormPerSoul) * souls);
        SoulStormCompensation -= amount;
        Logger.Log($"[CharBoss] 灵魂风暴预补 {amount} 已撤回（真的打出 {souls} 张灵魂，剩余预补 {SoulStormCompensation}）");
    }

    /// <summary>奥斯提真的涨了 <paramref name="hpGain"/> 点生命 → 从出击的预补里撤掉同样的量。</summary>
    internal void WithdrawOstyCompensation(int hpGain)
    {
        if (hpGain <= 0 || UnleashCompensation <= 0) return;
        int amount = Math.Min(UnleashCompensation, Math.Max(1, UnleashPerOstyHp) * hpGain);
        UnleashCompensation -= amount;
        Logger.Log($"[CharBoss] 出击预补 {amount} 已撤回（奥斯提真的 +{hpGain} 生命，剩余预补 {UnleashCompensation}）");
    }

    /// <summary>玩家回合内额外抽到一张（死亡行军的伤害预览要「随时」跟着涨）。</summary>
    internal void NotePlayerInTurnDraw()
    {
        PendingDrawCredits++;
        // 直接进「死亡行军预补池」：预览立即 +每张数值；
        // 她回合开始时把这几张折算成真实历史条目、同时把池子扣回去 ⇒ 显示值连续、不跳。
        if (DeathMarchPerDraw > 0) DrawCompensation += DeathMarchPerDraw;
        IntentsDirty = true;
    }

    /// <summary>她本回合又额外抽了几张（意图里预补的那份要相应收回去）。</summary>
    internal void NoteHerOwnInTurnDraw(int count)
    {
        if (count <= 0) return;
        HerOwnDrawsThisTurn += count;
        WithdrawDrawCompensation(count);
        // ⚠ 这里**不**打 IntentsDirty：她出牌过程中重算会让数字先弹一下再落回来（用户实测「来回闪」）。
        // 稳定点是每张牌打出前（PlayPlannedCards 里的 RecomputeAll）和回合结束，届时都已经是真实值。
    }

    /// <summary>
    /// 「下回合辉星」（<c>StarNextTurnPower</c>）手动结算。
    /// 原版 <c>AfterEnergyReset(Player)</c> 里做的是 <c>PlayerCmd.GainStars(Amount, player)</c> 再移除自己，
    /// 但那个钩子只对参战玩家列表里的人触发，影武者不在 ⇒ 星永远不到账
    ///（用户实测：下回合辉星的 buff 不给她加星；第二幕铸剑储君同款问题）。
    /// </summary>
    /// <summary>手动结算「下回合辉星」并把这一层移除（BossHookBridge 的到期移除路径也调它）。</summary>
    internal void SettleStarNextTurnPower()
    {
        try
        {
            var power = Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.StarNextTurnPower>();
            if (power == null) return;
            var pcs = Shadow?.PlayerCombatState;
            if (pcs == null) return;

            int amount = Math.Max(0, (int)Math.Round((double)power.Amount));
            if (amount > 0)
            {
                // 影子玩家的星只能自己写（PlayerCmd.GainStars 依赖参战玩家上下文，拿到的是她而不是影武者）
                int before = pcs.Stars;
                pcs.Stars = before + amount;
                Logger.Log($"[CharBoss] 下回合辉星 +{amount}：{before} → {pcs.Stars}" +
                           "（原版 AfterEnergyReset 钩子对影武者不触发）");
                // 「黑洞」靠 `Hook.AfterStarsGained` 派发 ⇒ 这笔手动加星也要补一次广播（用户 2026-10-28 实测）
                try
                {
                    var cs = Creature?.CombatState;
                    if (cs != null && Shadow != null)
                        // 不能广播 Hook.AfterStarsGained：黑洞会按 HittableEnemies 解析成敌方阵营、打到自己
                        // 黑洞：**下回合辉星到账这一刻**也要结算（不能广播原版钩子 —— 会按 HittableEnemies 打到自己）
                        try
                        {
                            int bh = 0;
                            try { bh = Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.BlackHolePower>() ?? 0; }
                            catch { bh = 0; }
                            if (bh > 0 && cs != null)
                            {
                                var victims = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
                                foreach (var real in CharacterBosses.Core.BossLockOn.RealPlayers(cs))
                                {
                                    if (real?.Creature == null || !real.Creature.IsAlive) continue;
                                    victims.Add(real.Creature);
                                }
                                if (victims.Count > 0)
                                {
                                    _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                                        new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                                        victims, bh, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, Creature);
                                    // ★ v0.2.731（用户 2026-11-17）：这一笔已经结算 ⇒ 最左列那条
                                    // 「黑洞（下回合辉星到账）」意图当场撤掉（下一回合再出现）。
                                    BlackHoleFiredForTurn = Math.Max(BlackHoleFiredForTurn, TurnNumber);
                                    Logger.Log($"[CharBoss] 黑洞：下回合辉星 +{amount} 到账 → 对 {victims.Count} 名玩家各 {bh} 点（无来源）");
                                }
                            }
                        }
                        catch { /* 忽略 */ }
                        _ = cs;
                }
                catch { /* 广播失败不影响加星 */ }
            }
            // 先清零再移除：PowerCmd.Remove 没 await，移除没落地时下回合会再结算一次
            //（用户 2026-10-28：汇流的下回合辉星被提前/重复结算、星数对不上）。
            try { power.SetAmount(0); } catch { /* 忽略 */ }
            _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Remove(power);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 下回合辉星结算失败: " + e.Message);
        }
    }

    /// <summary>
    /// 竞技场里「**对面那只角色 Boss 这一回合的意图里含攻击**」——红蓝观第 12 回合起据此切成「不惧妖邪无限」。
    /// 判据用对方**本回合计划打出的牌**里有没有攻击牌（用户 2026-12-07 口径：「意图中包含攻击牌，这个我规定过」）。
    /// </summary>
    internal bool ArenaOpponentWantsAttack()
    {
        try
        {
            var combat = CombatState;
            if (combat == null) return false;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not CharBossMonster other) continue;
                if (ReferenceEquals(other, this)) continue;
                foreach (var play in other.Plan)
                {
                    try
                    {
                        if (play?.Card != null
                            && play.Card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                            return true;
                    }
                    catch { /* 忽略单张 */ }
                }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
}
