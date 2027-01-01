using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 按**剧本**出牌（<see cref="BossPlanner"/> 的剧本分支，拆出来纯粹是为了单文件 200 行以内）。
///
/// 和贪心 AI 的区别：手牌是 <see cref="BossScriptRunner.BuildHand"/> 按剧本造出来的，
/// 这里只按剧本顺序逐个尝试 —— 能量不够就跳过（这正是设计里那种「这张牌没费打不了」）。
/// 意图因此完全固定、可复现。
/// </summary>
public static class BossScriptPlanner
{
    public static List<PlannedPlay> Plan(CharBossMonster boss, PlayerCombatState pcs,
                                         BossTurn turn, int turnNumber, int spentThisTurn = 0, int paidThisTurn = 0)
    {
#if STS2_111
        // ★ v0.2.680（用户 2026-11-16 第 4 条「灭除之刃段数恒为 1」）：
        //   剧本第 5 / 9 回合的灭除之刃是这里**按类型新造**的一张牌（`Repeat` 默认 1），
        //   而真正的 X 只有她上次打聚能成刃时那张实体才知道（它还在抽牌堆里躺着）。
        //   所以每次规划前先把「她实付过的 X」写进手牌这张的 `Repeat` ——
        //   意图（`BossDamagePredictor.Hits`）和真实结算（牌自己的 `WithHitCount(Repeat)`）读的是同一个变量。
        try { boss.ApplyWatcherConjuredHits(); } catch { /* 纯显示 */ }
#endif
        // ★ 2026-11-05（状态机）：本回合到目前为止「她生成的状态牌张数」与「已打出的技能牌数」，
        //   用来把烟囱 / 开信刀的伤害挂到**触发它的那张牌**底下，并让散射炮算上本回合将生成的状态牌。
        int statusesThisTurn = 0;
        int skillsThisTurn = 0;
        // ★ v0.2.1650：**回合中途重规划**（能量/手牌变了会再调一次本函数）时，把已经打出去的
        //   技能牌数补进起点 —— 否则计数从 0 重来，开信刀那 5 点又会往后错位（和刚修的 off-by-one 同一类）。
        //   取的是原版遗物自己的计数器（此刻就是「本回合她真的打出过几张技能牌」）；
        //   只在**她的回合进行中**才采信：玩家回合里那个数还是她上一回合留下的。
        try
        {
            var csNow = boss?.Creature?.CombatState;
            if (boss != null && csNow != null && boss.Creature != null && csNow.CurrentSide == boss.Creature.Side)
            {
                int real = Core.StatusBossMath.RealLetterOpenerCount(boss);
                if (real > 0) skillsThisTurn = real;
            }
        }
        catch { /* 忽略：拿不到就按 0 起算 */ }
        int smStack = Core.StatusBossMath.SmokestackDamage(boss);
        // ★ v0.2.411（用户实测截图：第 1 回合「强撑」没有 5×2）：
        //   意图是**规划期**算的，而第 1 回合「烟囱」是她这一回合的第一张牌 ——
        //   那一刻 `SmokestackPower` 还没上身，`SmokestackDamage` 读到 0 ⇒ 排在它后面的「强撑」
        //   （2 张伤口）一个 5×2 都挂不上。所以按「本回合**已经计划**打出的牌」实时跟踪：
        //   计划到「烟囱」那一刻起，后面的牌才开始按它的卡面数值算伤害（与致死性/黑洞同一套前瞻口径）。
        // ★ 2026-11-05（用户）：「也要提前计算本回合会召唤的仆从」——
        //   仆从牌是先召唤、召唤满了之后才按原版结算伤害/格挡。
        //   所以按剧本顺序累加：起始 = 场上现有仆从数；每遇到一张「会召唤」的仆从牌就 +1。
        int plannedMinions = 0;
        try { plannedMinions = Monsters.BossMinionMonster.CountAlive(boss); } catch { plannedMinions = 0; }
        int smStackThisTurn = smStack;
        int loDamage = Core.StatusBossMath.LetterOpenerDamage(boss);
        var result = new List<PlannedPlay>();
        // ★★ v0.2.532（玩家 2026-11-09：「灵魂骨第一回合会打切断，可她那会儿还没打出自动化、费用根本不够」）：
        //   `CardCmd.AutoPlay` **不扣费** ⇒ 她打完牌之后 `pcs.Energy` 一直是「本回合的总能量」原值。
        //   而「回合中又拿到资源 → 按剧本补打」会在**回合中途**再跑一次本函数：
        //   已经打出去的牌因为「不在手牌」被跳过、**不记这笔记账** ⇒ 它们的费用等于被退还
        //   ⇒ 剩下的 切断(2)/防御(1) 在新预算里都「打得起了」，于是第一回合凭空多打两张。
        //   实测日志（`mod_log.txt` 125461–125463 行）：
        //     [14:45:21] 剧本第 1 回合: 打 [SEVERANCE,DEFEND_NECROBINDER] 跳过 [Delay(不在手牌),Automation(不在手牌),Dirge(不在手牌)] 余费=0
        //     [14:45:21] 回合中又拿到资源 → 按剧本补打： [SEVERANCE,DEFEND_NECROBINDER]（余费 3）   ← 3 是**没扣过**的总能量
        //   修法：补打时把「本回合已经花掉的能量」从预算里扣掉（`spentThisTurn`，由
        //   `CharBossMonster.ScriptEnergySpent` 逐张累加）。真正中途到账的能量照样算得进来。
        // ★★★ v0.2.1783：`PlayOne` 末尾那句 `pcs.LoseEnergy` 是**真扣**，`pcs.Energy` 里已经不含这笔了
        //   ⇒ 再减一遍 `spentThisTurn` 就是**双重扣费**（`CharBossMonster.Turn.cs` 里 v0.2.1729
        //   为「结转能量」修过一模一样的错）。现在只减「记了账但没真扣掉」的那部分
        //   （`paidThisTurn` = `ScriptEnergyPaid`）。
        //   ⚠ 2026-12-31 更正：这一条**不是**「抉择储第一回合天际钻头段数不符」的根因 ——
        //   真正的根因是灯笼被算了两次（见 `BossRelicSuppressLanternForWatcherPatch` 的 v0.2.1784 注释）；
        //   本行是顺带修掉的口径不一致。
        int energy = Math.Max(0, pcs.Energy
            - Math.Max(0, Math.Max(0, spentThisTurn) - Math.Max(0, paidThisTurn)));
        // ★ 2026-11-14（用户「塔罗愚」）：「第九回合的费用应该够打虚空形态吧，有 2 张皇帝，
        //   上回合有 2 张星星，还有被遗忘的仪式和鬼火」——
        //   `星星`（TheStar）的 3 点能量是 `<c>EnergyNextTurnPower</c>`，**他的回合开始**才兑现
        //   （由 `CharBossMonster.PendingNextTurnEnergyCredit()` 补），而计划是在**玩家回合**就算好的
        //   ⇒ 6 点能量在这里完全看不到，第 9 回合的「虚空形态」被判成没费。
        //   和上面「下回合辉星」同一套处理：规划期先把这笔算进预算。
        //   ⚠ 只对 `KeepsNextTurnEnergyPower` 打开的 Boss 生效（别人的剧本把这笔能量写死在逐回合预算里，
        //     再算一次就会多给）。
        try
        {
            if (boss.Def.KeepsNextTurnEnergyPower)
            {
                var pendingEnergy = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.EnergyNextTurnPower>();
                if (pendingEnergy != null)
                {
                    int gain = Math.Max(0, (int)Math.Round((double)pendingEnergy.Amount));
                    if (gain > 0)
                    {
                        energy += gain;
                        Logger.Log($"[CharBoss] 规划期补算「下回合 +{gain} 能量」（星星这类牌给的，" +
                                   $"他回合开始才真到账）⇒ 本回合预算 {energy}");
                    }
                }
            }
        }
        catch { /* 读不到就当 0 */ }
        // ★ 用户 2026-11-14：「记得考虑天人形态的加费」——他每回合开始会拿到**递增**的能量，
        //   而计划是玩家回合就算好的 ⇒ 这里先把这一笔算进预算（`TarotDevaPower.Amount` 就是本回合那个数）。
        try
        {
            var deva = boss.Creature?.GetPower<Powers.TarotDevaPower>();
            if (deva != null)
            {
                int gain = Math.Max(1, (int)Math.Round((double)deva.Amount));
                energy += gain;
                Logger.Log($"[CharBoss] 规划期补算天人形态 +{gain} 能量 ⇒ 本回合预算 {energy}");
            }
        }
        catch { /* 读不到就当 0 */ }
        // ★ 2026-11-14（用户）：「回响形态被打出两次的牌下方因为群蛇形态造成的伤害并没有标成 4×2
        //   （恐惧则为 6×2）」「力量作为一回合的第一张牌因为回响被复制时，后面攻击牌的伤害预览
        //   只考虑了 1 次力量的增幅」—— 也就是**回响形态的重打**在意图里完全没算。
        //   反编译 `EchoFormPower`：`ModifyCardPlayCount` 对本回合**前 `Amount` 张**牌 +1，
        //   计数在 `AfterCardPlayed` 里推进。规划期从「还剩几张额度」起算，逐张扣。
        int echoCardsLeft = EchoFormCardsLeft(boss);
        // ★★ v0.2.1501（用户 2026-12-20）：「忍机兵·烧油Machine」（恐惧模式才发）——
        //   **每回合第一张「科学忍具」牌会打出两次**（反编译 `MachineNinja.ModifyCardPlayCount`：
        //   `playCount + 1`；`BeforeSideTurnStart` 每回合把 `WasUsedThisTurn` 清掉）。
        //   规划期照同一口径：这张牌还没打出去 ⇒ 它就是「本回合第一张」，记 `playCount = 2`。
        bool machineArmed = LexJiahaoMechanics.MachineNinjaArmed(boss);
        // ★★ v0.2.1524（用户 2026-12-20）：玩家身上的「多人组队」`TagTeamPower` ⇒ **她的下一张攻击牌多打 N 次**
        //   （见 `NinjaShared.TagTeamExtra` 的反编译说明）。只对**本回合第一张会打出的攻击牌**生效。
        int tagTeamAmount = 0;
        try { tagTeamAmount = NinjaShared.TagTeamExtra(boss); } catch { tagTeamAmount = 0; }
        bool tagTeamArmed = tagTeamAmount > 0;
        // 瘀伤：他回合开始才给敌人上，而意图在玩家回合就算好了 ⇒ 每段攻击预览先补上这一笔
        int pendingBruise = BossIntentBuilder.PendingBruise(boss.Creature);        int energyAtStart = energy;      // 螺旋钻击的段数 = 本回合已花费的能量之和（见下面的 HELIX_DRILL）
        // ⚠ 规划发生在**玩家回合**，而「下回合辉星」（StarNextTurnPower）要到他回合开始才到账
        // ⇒ 规划期的星预算必须把这笔算进来，否则第 8 回合的「七星（7 星）」会被判成星不够而不打
        //（用户 2026-10-28 实测：第 8 回合意图里直接没了七星）。
        //
        // ★ 2026-11-10（用户：「第一回合选隐秘藏品的情况下，第二回合的辐射没有计算隐秘藏品在
        //   回合开始时给的星」）：这笔「下回合 +N 星」是**她回合开始时到账**的 ⇒ 对本回合而言它就是
        //   「本回合获得过的辉星」，辐射（`Radiate`）的段数必须把它算上。
        //   所以它同时进 `stars`（预算）与 `starsGainedThisTurn`（辐射的段数口径）。
        int starNextTurn = 0;
        try { starNextTurn = Math.Max(0, boss.Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StarNextTurnPower>() ?? 0); }
        catch { starNextTurn = 0; }
        int stars = pcs.Stars + starNextTurn;
        // ★ 2026-11-10（三层「抉择储」）：**本回合她获得过多少辉星**（辐射的段数靠它）。
        int starsGainedThisTurn = starNextTurn;
        var hand = pcs.Hand.Cards.ToList();
        var used = new HashSet<CardModel>();
        var skipped = new List<string>();

        BossCardSelector.ClearPreferDiscard(boss, turnNumber);   // 只清这一回合的点名单（其它回合各存一份）
        boss.DisplayPlays.Clear();               // 展示牌的「会打出去」名单也每回合重填
        // 「致死性」的意图补正要认「本回合第一张攻击牌」，规划期由这里重填（见下面写入处）
        boss.PlannedFirstAttackCard = null;

        // 「子程序」：每打出一张能力牌 +1 能量。规划时必须算进来，
        // 否则会低估本回合可用能量、把最后一张牌误判成「费不够」（用户实测过）。
        bool hasSubroutine = HasPower<MegaCrit.Sts2.Core.Models.Powers.SubroutinePower>(boss);

        // 「自动化」（Automation）：每抽 10 张牌 +Amount 能量。而她这一回合**确定**会抽的牌是已知的：
        //   ① 回合开始「补手牌」——灵魂绑定替她记 `手牌数 − 涅奥 2` 张（<c>SoulBoundTurnStart</c>）；
        //   ② 剧本里每张「灵魂」抽 `Cards` 张（被拦掉但记账，见 `ShadowBossNoDrawPatch`）。
        // 规划期必须把这两笔会到账的能量算进来 —— 否则计划会因为「当时没费」把牌判成打不出
        // （手牌栏画成暗的），而她真正出牌时能量已经到账并打出去了
        // ⇒ 用户 2026-10-23 实测的「有费不出牌 / 打出去的牌却是暗的」。
        bool soulBound = HasSoulBound(boss);
        int autoAmount = 0, autoCounter = 0;
        try
        {
            var automation = boss.Creature?
                .GetPower<MegaCrit.Sts2.Core.Models.Powers.AutomationPower>();
            if (automation != null)
            {
                autoAmount = Math.Max(0, automation.Amount);
                autoCounter = Math.Max(0, automation.DisplayAmount);   // = 还差几张牌
            }
        }
        catch { /* 没这能力就按 0 */ }

        void NoteAutomationDraws(int draws)
        {
            if (autoAmount <= 0 || draws <= 0) return;
            for (int i = 0; i < draws; i++)
            {
                autoCounter--;
                if (autoCounter > 0) continue;
                energy += autoAmount;      // 原版：减到 0 就给能量并把计数重置为 10
                autoCounter = 10;
                Logger.Log($"[CharBoss] 规划：自动化到账 +{autoAmount} 能量（抽牌计数归零）");
            }
        }

        if (soulBound)
        {
            int turnStartDraws = 0;
            try
            {
                turnStartDraws = boss.Def.HandSizeForAct(boss.ActIndex)
                                 - (boss.Def.CarriesNeowBlessing ? Relics.NeowBlessing.DrawPenalty : 0);
            }
            catch { /* 用 0 */ }
            NoteAutomationDraws(turnStartDraws);   // ① 回合开始那几张在她出牌之前就到账
        }

        // 本回合奥斯提是否已经攻击过 —— 决定「重压」是不是 0 费（见 CostsNothingWithOsty）。
        // 玩家回合开始时她自己的奥斯提通常还没动，先按 false 起步，剧本里打了戳击/出击再置 true。
        bool ostyAttacked = false;
        // 本回合**奥斯提已经攻击过几次** —— 「猛晃」（Rattle）的段数 = 1 + 这几次
        // （反编译 `Rattle.CalculatedHits`：`1 + History.CreatureAttackedEntry` 里 Acto==Osty 且本回合的条数）。
        // 规划期历史里一条都还没有 ⇒ 不自己记账，它的意图就永远显示 1 段（用户实测口径：要显示真实段数）。
        int ostyAttacksThisTurn = 0;

        // 「本回合剧本里**将要**生成的牌数」——超质量体（SUPERMASSIVE）的伤害是
        // 「基础 + 每生成过一张牌 +4」，规划时它排在君权自授/发现/光谱偏移之后，
        // 那些牌**还没真的印出来**，boss.PendingGenerations 里没有它们 → 意图偏低（用户实测）。
        // 所以在规划期把前面的剧本牌会印的牌数先加进去。
        int plannedGenerations = 0;

        // 「本回合剧本里前面那几张爪击带来的成长」——爪击（Claw）打出后会让**所有爪击**的伤害 +Increase，
        // 第二张起就得把前一张的成长先算进意图（卡实例上那份要等前面那张真的打出去才会涨）。
        int clawPending = 0;

        // 「本回合剧本里**将要**给奥斯提加的生命」——「出击」的伤害 = 基础 + 1 × 奥斯提当前生命，
        // 而规划发生在这些牌打出去之前，所以回合内先召唤/加血的牌带来的那部分 HP 还没进公式 → 预览偏低。
        // 注意：**只有出击**吃奥斯提生命，其它奥斯提牌（戳击/重压）不吃，所以只加在出击那条上。
        int plannedOstyHp = 0;
        // 「吞噬生命」可能这回合才打出来 → 边走剧本边带上当前的召唤值（见 BladesGrowth.PlanCompensation）
        int plannedDevour = BossDamagePredictor.DevourAmountOf(boss);

        // 球位模拟器：按剧本出牌顺序推进队列，判断哪几张牌会（因为球位已满）激发球
        // ★ 2026-11-14（用户「塔罗愚」口径）：「获得群蛇形态之后，他每张牌下面都要加上
        //   『因此牌会造成的群蛇伤害』（参考炼药猎那套做法）」。
        //   炼药猎那条是 `BladesGrowth.RecomputeAll` 顺手算的，可它**有球位就直接 return**
        //   （塔罗愚第 4 回合「魔术师」之后就永久有球位）⇒ 必须在规划期按剧本顺序自己算，
        //   并存进 `PlannedPlay.SerpentDamage` 供两条重算路径原样再用。
        int serpentNow = SerpentStacksOf(boss.Creature);   // 身上已有的层数（之前的回合拿到的）
        // ★ v0.2.691（用户截图：同一回合里「先打暴怒、再打打击」时后者少算一半；
        //   以及「点穴的伤害没有考虑本回合会施加的印记」）：规划期按剧本顺序推演两件事 ——
        //   · 她的**姿态倍率**（愤怒 ×2 / 神格 ×3），后面那些牌按打出那一刻的姿态算；
        //   · 本回合前面的点穴已经给目标叠了多少层**印记**，后面那张点穴的伤害要累加。
        //   ⚠ 这两个变量**不能放进 `#if STS2_111`**：`IntentsFor` 与 `PlannedPlay` 是两个版本共用的。
        int plannedStanceMul = BossIntentBuilder.StanceMultiplierOf(boss.Creature);
        int plannedMarks = 0;
#if STS2_111
        // 观者：她的**姿态**会随剧本变化（警惕 = 进平静；化拳为空 = 退出姿态），
        // 而离开平静在原版规则里就是 **+2 能量** —— 见下面「观者姿态」那段记账。
        bool watcherCalm = false;
        try { watcherCalm = Core.WatcherCards.InCalm(boss.Shadow); } catch { watcherCalm = false; }
#endif
        int serpentSoFar = 0;                              // 本回合剧本里、排在当前牌**之前**会拿到的层数

        var orbSim = new BossOrbSim(boss.Creature, pcs.OrbQueue);
        // 到 Boss 出手前还会掉的力量/集中（偏差认知），意图要先扣掉它
        int pendingDrop = BossIntentBuilder.PendingDrop(boss.Creature);
        int pendingRise = BossIntentBuilder.PendingRise(boss.Creature);   // 烘焙手套每回合 +1 力量 → 预览先补

        // 君王之剑的两笔"还没到账"的加成（用户要求意图要准）：
        //   ① 熔炉（FurnacePower）在**他的回合开始**铸造一次，而计划是玩家回合开始前做的 ⇒ 这笔还没进卡面；
        //   ② 追踪之刃（SeekingEdge）在他本回合里铸造 7 —— 若剑在它之后打出，也该算进去；
        //   ③ 剑圣（SwordSage）给他 SwordSagePower → 君王之剑 **重放 +N**（打出次数 = 1+N）。
        int pendingBladeDamage = PendingFurnaceForge(boss);
        int pendingBladeHits = 0;

        // 「全身撞击」的意图：要算上他**本回合**会拿到的格挡（用户 2026-10-28 实测）。
        // 格挡会在他**自己回合开始**清空，所以出手那一刻身上的格挡 =
        //   ① 回合开始到账的（绯红披风 power 每回合给 N 格挡、锚已在此前用掉…）；
        //   ② 本回合剧本里**排在他前面**那些牌给的（血墙 16 / 坚毅 7 / 防御 5 …）。
        int simBlock = TurnStartBlockOf(boss.Creature);

        // ★ v0.2.300（用户 2026-11-02：「第三回合…预备打击1费，打击1费，打完他们之后踩踏降低至1费也可以打出」）：
        //   「踩踏」（STOMP）的实现在**打出时**按「本回合已经打完的攻击牌数」减费
        //   （反编译：`ReduceCostBy(count(CardPlaysFinished 里本人本回合的攻击牌))` →
        //    `EnergyCost.AddThisTurn(-amount)`）。规划期发生在这些牌打出去**之前**，
        //   所以必须自己按剧本顺序记账，否则它永远被判成「3 费打不起」而跳过。
        int attacksPlannedThisTurn = 0;

        // ★ v0.2.1398（用户 2026-12-18）：「伽马伽马刀因为它是科学忍具，所以耗能会被减到 0」
        //   ⇒ 蕾忍模组的 `ScienceSingleton.TryModifyEnergyCostInCombat`：**科学忍具牌的费用 = 原费 − 当前蕾克拉**。
        //   原版那条钩子对**影子玩家的剧本手牌**不生效（我们不走原版出牌管线），所以这里自己按同一语义记账：
        //   `kelaPlan` 起点 = 她此刻真实的蕾克拉，然后随剧本顺序一路上涨/翻倍/扣掉
        //   （`神力大耶稣` 会**翻倍**蕾克拉 —— 用户第 5 回合就靠这个把 6 费的伽马伽马刀打出去）。
        int kelaPlan = -1;
        try { kelaPlan = CharacterBosses.Core.NinjaKela.ReadKela(boss.Shadow); } catch { kelaPlan = -1; }

        // ★ v0.2.1406：**砂忍**（`NINJA_SAND`，第三幕 3 号）——「水之砂暴」的伤害 = **打出去那一刻的沙壁层数**。
        //   规划期必须先把数算出来（卡面没有伤害变数 ⇒ 不算的话连攻击意图都不会画）；
        //   出牌期由 `BossIntentBuilder` 的 `LiveDelegateSingleAttackIntent` 每帧重算
        //   （沙壁在玩家回合里会被 sabi 削：玩家攻击牌打穿 ⇒ −1 层）。
        int simSandWall = -1;
        try
        {
            if (boss.Def != null && SandNinjaDef.Key.Equals(boss.Def.Key, StringComparison.Ordinal))
                simSandWall = SandWallAtHerTurn(boss.Creature);
        }
        catch { simSandWall = -1; }

        // ★ v0.2.302（用户 2026-11-02：①「第二回合的第二张打击（被惊逃打出的）没有算预备打击的临时力量」、
        //   ②「第三回合的第 4 张踩踏没有计算手里剑」）：
        //   本回合**还没到账**的临时力量。两种来源：
        //     · 预备打击（SetupStrike）：打完给自己挂 SetupStrikePower +3 力量（反编译确认加给她自己）；
        //     · 手里剑（Shuriken）：每打出 3 张攻击牌 +1 力量（第 3 张**打完**才到账 ⇒ 第 4 张吃得到）。
        //   意图节点只加「此刻真实存在的力量」，这部分必须由规划期预补，否则后面的意图偏低。
        int inTurnStrength = 0;

        // ★ v0.2.521（用户 2026-11-09：「铭记死亡的伤害预览没有考虑必备工具或杂技的弃牌」/
        //   「钢铁风暴没有显示它生成的刀会造成的伤害」）：
        //   · `discardsThisTurn`：本回合**到当前这张牌为止**已经被/将要被丢掉的张数（铭记死亡 +4 用）；
        //     「必备工具」在她回合开始先丢 1 张 ⇒ 起算值就是 1。
        //   · `stormDiscards`：本回合剧本里标了「被丢弃」的张数 —— 钢铁风暴把手牌全丢掉、
        //     每丢一张生成一把小刀 ⇒ 它的 `x*x` 段数就是这个数（用户给的 5 / 4 张）。
        int discardsThisTurn = HasToolsOfTrade(boss) ? 1 : 0;
        // ★ 2026-11-10（用户：「致死性也算虚无牌」）：「亡魂牵引」的段数要算上**本回合已经打出的虚无牌**，
        //   而规划期战斗历史里还没有它们 ⇒ 这里按剧本顺序累加（只给 PULL_FROM_BELOW 用）。
        int etherealPlanned = 0;
        int stormDiscards = 0;
        {
            bool multiNow = MultiplayerCardSwap.IsMultiplayer(boss);
            // ★ v0.2.525（用户 2026-11-09：「钢铁风暴的 x*x = **丢几张打几刀**」）：
            //   「钢铁风暴」丢的是**它出手那一刻手上剩下的**牌 ⇒ 段数 = 剧本里排在它**后面**、
            //   会被丢掉的张数。
            //   ⚠ 两个坑（旧写法直接数「本回合所有被丢弃的条目」）：
            //     ① 排在她前面的被丢弃条目（已经不在手上了）不该算；
            //     ② 「必备工具」在她**回合开始**就先丢掉 1 张，那张也不在手上了 ⇒ 要排除。
            //   实测（第 10 回合）：旧写法算出 6，而用户设计的口径是 **4**（防御 + 隐秘匕首 + 打击×2）。
            bool afterStorm = false;
            foreach (var eachEntry in turn.Cards)
            {
                if (!afterStorm)
                {
                    if (EntryOfScriptType(eachEntry.Card) == "STORM_OF_STEEL") afterStorm = true;
                    continue;
                }
                if (eachEntry.ToolsDiscard) continue;      // 回合开始就被必备工具丢掉了
                bool discardNow = eachEntry.DiscardInstead
                                  || (eachEntry.DiscardInsteadWhenMultiplayer && multiNow)
                                  || (eachEntry.DiscardInsteadSingleOnly && !multiNow);
                if (discardNow) stormDiscards++;
            }
        }

        foreach (var entry in turn.Cards)
        {
            // ★ v0.2.753（用户 2026-11-18）：被「预见」丢掉的牌是**抽牌堆→弃牌堆**，
            //   压根不在她手牌里 ⇒ 不进计划，也**不算**「不在手牌」那种异常。
            if (entry.ScriedFromDraw)
            {
                skipped.Add(entry.Card.Name + "(被预见丢弃)");
                continue;
            }

            // ⚠ 多人换牌：手里那张是**换上的牌**（休眠 / 骸骨军团 / 刀刃交响曲），
            //   所以「这张剧本牌在不在手牌」必须按**换牌后的类型**比对 ——
            //   以前直接拿原牌类型比，于是日志写着 `PullAggro(不在手牌)`，
            //   换上的那张永远不会被打出去（用户实测：三层根除骨不召唤奥斯提）。
            var card = hand.FirstOrDefault(c => !used.Contains(c) && Matches(c, entry, boss));
            if (card == null)
            {
                skipped.Add(entry.Card.Name + "(不在手牌)");
                continue;
            }

            if (!IsPlayable(card)) { skipped.Add(card.Id.Entry + "(不可打出)"); continue; }

            // ★★★ v0.2.1687（用户 2026-12-26：「剩下的牌我不是希望不显示，而是希望它们以被魂缚侵蚀的样子
            //   继续放在他的手牌里（不出），每回合出的牌中有一张也是魂缚侵蚀的」）：
            //   **被侵蚀的牌现在照样造进手牌**（卡面带 `Bound` 苦痛），所以这里要把「本回合不出」的那些
            //   从计划里剔掉 —— 只留表里点名的那一张被锁牌 + 所有不被锁的牌（生成牌 /〔不锁〕的）。
            if (Core.ArenaBindings.HeldByChains(boss, turn, entry))
            {
                used.Add(card);
                skipped.Add(card.Id.Entry + "(魂缚侵蚀，留着不打)");
                continue;
            }

            // 「抉择储」：这张牌只有在玩家「抉择，抉择」里挑了指定那张时才打得出
            //（第 1 回合的天际钻头 —— 3 点能量被前三张花光，只有玩家选星位序列才有费）。
            // 规划期选择还不知道 ⇒ 跳过（手牌里压暗、没有意图）；选择落地后由
            // `CharBossMonster.RunChoiceFollowUpsAsync` 按剧本补打。
            if (!ChoiceRegent.EntryAllowed(boss, turnNumber, entry))
            {
                skipped.Add(entry.Card.Name + "(等抉择结果)");
                continue;
            }

            // 「惊逃」那张（二层杂耍战）：**不花她的能量**，但**照样按普通出牌规划**
            //（走下面同一条路 ⇒ 意图、每打一张牌后的重算、力量到账后把预补撤回去 全都一致）。
            // 用户 2026-11-02：「你就不能让惊逃的伤害预览计算逻辑和直接打牌一样吗？…
            // 直接打出伤害预览会在力量等加成到账之后就将预览里补的伤害撤回去，惊逃直接叠加起来了」。
            bool stampedeOnly = entry.StampedePlay;
            // 「即使有费也不出、留到下回合再打」（用户设计：根除骨第 2/6 回合的根除）
            // ⚠ 同时标了 StampedePlay 的不算「保留在手」——它虽然也留在手里，但**本回合一定会被惊逃打出去**，
            //   必须继续往下走成「0 费计划牌」，否则既不进 Plan 也没有意图
            //（用户 2026-11-02：「第三回合惊逃打的踩踏又不显示攻击意图了」）。
            if (entry.HoldInstead && !stampedeOnly)
            {
                used.Add(card);
                skipped.Add(card.Id.Entry + "(保留在手)");
                continue;
            }

            // 只用来显示意图的牌（所向无敌：回合结束从摸牌堆顶免费打出）→ 不参与出牌
            if (entry.DisplayOnly)
            {
                used.Add(card);
                // 标了 AutoPlayed 的展示牌**本回合会被打出去** → ①画亮 ②把它下方那排意图也画出来
                //（用户实测：所向无敌下面缺「守势」）。没标的（剑圣：费不够）保持压暗、无意图。
                //
                // ★ 2026-11-10（用户，三层「抉择储」）：那 5 张候选技能牌要**压暗但画意图**
                //   （铸墙 = 守势+强化、隐秘藏品 = 强化、共鸣 = 策略+强化、震荡波 = 策略、
                //     星位序列 = 标出天际钻头会多出多少段）。由剧本点名 → 这里按标签造意图，
                //   并把这一条登记成 `DimWhenShown`（手牌栏据此压暗）。
                bool autoPlayed = entry.AutoPlayed;
                bool forcedHere = entry.ForceIntents != BossIntentTag.None || entry.ShowsDrillGain;
                if (autoPlayed || forcedHere)
                {
                    var displayTarget = BossPlanner.ChooseTarget(boss, card) ?? boss.Creature;

                    // ★★ v0.2.1176（用户 2026-12-09：多人时群攻预览「没显示肉盾导致的增伤」，
                    //   并确认口径「**对不同玩家独立显示**，因为每人身上的 buff 不同 ——
                    //   有的有易伤、肉盾同理」）：
                    //   以前整张意图只按 `displayTarget` 算**一份**数字，别人的易伤 / 肉盾（×1.5）全被抹掉。
                    //   现在群攻牌改用**本机玩家**当**预览**目标 —— 每个客户端算自己那份，
                    //   走的是同一条伤害管道 ⇒ 易伤、力量、虚弱、肉盾全部自动算进去。
                    //   ⚠ 只改预览用的目标；`Target`（真正出牌打谁）保持 `displayTarget` 不变，零战斗风险。
                    var previewTarget = displayTarget;
                    try
                    {
                        bool aoeCard = false;
                        try { aoeCard = card.TargetType == TargetType.AllEnemies; } catch { aoeCard = false; }
                        if (aoeCard)
                        {
                            var me = MegaCrit.Sts2.Core.Context.LocalContext
                                        .GetMe(boss.Creature?.CombatState)?.Creature;
                            if (me != null && !me.IsDead) previewTarget = me;
                        }
                    }
                    catch { /* 拿不到本机玩家就沿用锁定目标 */ }

                    var displayIntents = autoPlayed
                        ? PreviewIntents(card, previewTarget, pendingDrop, pendingRise, inTurnStrength + pendingBruise)
                        : ForcedIntents(entry.ForceIntents);

                    int drillPerHit = 0, drillGain = 0, drillBase = 0, drillTotal = 0;
                    if (entry.ShowsDrillGain)
                    {
                        try
                        {
                            var drill = FindChoiceDrill(boss, turnNumber);
                            if (drill != null)
                            {
                                drillPerHit = Math.Max(0, (int)Math.Round(ReadVar(drill, "Damage")));
                                (drillBase, drillTotal) = DrillHitsPreview(hand, card, energy);
                                drillGain = Math.Max(0, drillTotal - drillBase);
                                Logger.Log($"[CharBoss] 抉择：星位序列预告 —— 天际钻头 {drillPerHit}×{drillBase}" +
                                           $" ⇒ 选它之后 {drillPerHit}×{drillTotal}（多 {drillPerHit}×{drillGain}）" +
                                           $"（当前余费 {energy}）");
                            }
                        }
                        catch (Exception e) { Logger.Log("[CharBoss] 抉择：星位序列预告失败: " + e.Message); }
                    }

                    boss.DisplayPlays.Add(new PlannedPlay
                    {
                        Card = card,
                        Target = displayTarget,
                        Cost = 0,
                        StarCost = 0,
                        Intents = displayIntents,
                        DimWhenShown = !autoPlayed,
                        DrillPerHit = drillPerHit,
                        DrillGainHits = drillGain,
                        DrillBaseHits = drillBase,
                        DrillTotalHits = drillTotal,
                    });
                }
                skipped.Add(card.Id.Entry + (entry.AutoPlayed ? "(仅显示意图/回合结束自动打出)"
                                     : forcedHere ? "(仅显示意图，压暗)" : "(仅显示意图)"));
                continue;
            }

            // 剧本点名「这张要被上一张牌丢掉」的牌：不打出，只登记给自动选择器。
            // ⚠ 第一幕「奇巧猎」第 2 回合单人/多人不一样（单人打出余像并丢防御；多人把余像换成鬼祟+、
            //   改成丢掉它）⇒ 判定要带上「是不是多人局」。
            bool multiHere = MultiplayerCardSwap.IsMultiplayer(boss);
            bool discardHere = entry.DiscardInstead
                               || (entry.DiscardInsteadWhenMultiplayer && multiHere)
                               || (entry.DiscardInsteadSingleOnly && !multiHere);
            if (discardHere)
            {
                BossCardSelector.MarkPreferDiscard(boss, turnNumber, card);
                used.Add(card);
                discardsThisTurn++;      // 铭记死亡的 +4 靠它（本回合到它为止被丢掉的张数）

                // 被丢掉之后**自己会打出去**的牌（「奇巧」/Sly：磨蚀）：
                // 它不在 Plan 里，但本回合确实会打出去 ⇒ 要画亮、并把意图也画出来
                //（用户 2026-10-25：「磨蚀在意图中不亮」）。
                bool sly = false;
                try { sly = card.Keywords?.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Sly) == true; }
                catch { sly = false; }
                if (sly)
                {
                    var slyTarget = BossPlanner.ChooseTarget(boss, card) ?? boss.Creature;
                    var slyIntents = PreviewIntents(card, slyTarget, pendingDrop, pendingRise, inTurnStrength + pendingBruise);
                    boss.DisplayPlays.Add(new PlannedPlay
                    {
                        Card = card,
                        Target = slyTarget,
                        Cost = 0,
                        StarCost = 0,
                        Intents = slyIntents,
                    });

                    // ★ v0.2.520（用户 2026-11-09：「注意肾上腺素和战术大师都会给费」）：
                    //   奇巧牌被丢弃时**会免费打出**，它给的能量/辉星也得记账 ——
                    //   否则后面的牌会被误判成「费不够」而跳过（华丽猎第 2 回合的夜魇+ / 第 8 回合的谋杀）。
                    try
                    {
                        int gained = Math.Max(0, (int)Math.Round(ReadVar(card, "Energy")));
                        if (gained > 0)
                        {
                            energy += gained;
                            Logger.Log($"[CharBoss] 规划：{card.Id.Entry}（奇巧，被丢弃后自动打出）+{gained} 能量");
                        }
                        stars += Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")));
                        stars += Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
                    }
                    catch { /* 忽略 */ }
                }
                skipped.Add(card.Id.Entry + (sly ? "(被丢弃 → 奇巧自动打出)" : "(被丢弃)"));
                continue;
            }

            // 剧本点名「这张会被烘焙手套烧掉」的牌：不打出，登记成优先消耗目标
            //（不然自动选择器会按价值乱烧，烧掉本来要打的牌）
            if (entry.Burned)
            {
                BossCardSelector.MarkPreferDiscard(boss, turnNumber, card);
                used.Add(card);

                // ★ v0.2.260（用户 2026-10-31：「被消耗打出的彼岸咆哮还是没有攻击意图」）：
                //   被烧掉、**回合结束会在消耗牌堆里自动打出**的那张牌（剧本的 `FreePlayExhaustEntry`），
                //   也要在它自己那张牌下面显示意图（群伤攻击）——否则面板上那张牌光秃秃的，
                //   第三方问「他这一手算不算攻击」也得不到真。
                if (IsAutoPlayFromExhaust(boss, turnNumber, card))
                {
                    var burnTarget = BossPlanner.ChooseTarget(boss, card) ?? boss.Creature;
                    var burnIntents = PreviewIntents(card, burnTarget, pendingDrop, pendingRise, inTurnStrength + pendingBruise);
                    boss.DisplayPlays.Add(new PlannedPlay
                    {
                        Card = card,
                        Target = burnTarget,
                        Cost = 0,
                        StarCost = 0,
                        Intents = burnIntents,
                    });
                    skipped.Add(card.Id.Entry + "(被烧掉 → 回合结束自动打出，已画意图)");
                }
                else
                {
                    skipped.Add(card.Id.Entry + "(被烧掉)");
                }
                continue;
            }

            int cost = entry.CostOverride >= 0 ? entry.CostOverride : BossPlanner.CostOf(card);
            if (stampedeOnly) cost = 0;    // 惊逃打出的那张不花能量
            // 「踩踏」：本回合已经计划打出的攻击牌每张让它 -1 费（见上面 attacksPlannedThisTurn 的注释）
            if (string.Equals(SafeEntry(card), "STOMP", StringComparison.Ordinal) && attacksPlannedThisTurn > 0)
            {
                int before = cost;
                cost = Math.Max(0, cost - attacksPlannedThisTurn);
                if (cost != before) skipped.Add($"{card.Id.Entry}(踩踏减费 {before}->{cost})");
            }
            // 重压（Flatten）：本回合奥斯提已经攻击过（戳击/出击在前面打过了）→ 它变 0 费。
            if (CostsNothingWithOsty(card) && ostyAttacked) cost = 0;
            // **X 费牌**（挽歌 Dirge / 根除 Eradicate）：原版 `CardEnergyCost.GetAmountToSpend()`
            // 对 X 费返回**当前** `pcs.Energy`（规划期一分钱都还没扣 ⇒ 永远是满的 3），
            // 而它真正花掉的是「打出那一刻的剩余能量」（`CardCmd.AutoPlay` 里
            // `CapturedXValue = pcs.Energy`）。所以这里必须按**本地剩余 energy** 记账，
            // 否则排在它前面的牌一扣费，它就被判成「费不够 3>1」而永远打不出来。
            // 用户 2026-10-23 的用例：第 1 回合 拖延+(2) + 自动化+(0) ⇒ 挽歌**以 1 费打出**（X=1）。
            if (IsXCost(card) || entry.SpendsAllEnergy) cost = Math.Max(0, energy);
            // **X 星费牌**（星尘 `Stardust`：`HasStarCostX`，把身上**所有**辉星花光，段数 = 花掉的星数）
            // ⇒ 规划期把星费按「当前剩余星」记账并清零，否则后面吃星的牌会被误判成还够。
            bool starX = IsStarXCost(card);
            int starCost = starX ? Math.Max(0, stars) : BossPlanner.StarCostOf(card);
            // ★ v0.2.1125（斗兽场「预借时间」/ 用户 2026-12-07）：
            //   「角色 boss 获得时**卡牌耗能应当正常增加**，这也可能导致其当回合有牌打不出来」。
            //   `BorrowedTimePower` 是「本回合所有卡牌耗能 +N」（原版走
            //   `TryModifyEnergyCostInCombat`，那条钩子对**影子玩家的剧本手牌**不生效 ——
            //   我们不走原版出牌管线），所以在这里按同样的语义把它加进预算判定。
            //   X 费牌（`IsXCost` / `SpendsAllEnergy`）不叠加：它们的费用已经按「剩余能量」记账。
            if (!IsXCost(card) && !entry.SpendsAllEnergy)
            {
                int borrowed = CharacterBosses.Patches.ArenaBorrowedTimeAdaptPatch.ExtraCostFor(boss.Creature);
                if (borrowed > 0)
                {
                    int before = cost;
                    cost += borrowed;
                    if (cost != before)
                        skipped.Add($"{card.Id.Entry}(预借时间 +{borrowed}：{before}->{cost})");
                }
            }
            // ★ v0.2.1398：**科学忍具**（`NinjaKeyword.Science`）—— 费用 = 原费 − 当前蕾克拉
            //   （`LexNinja2.ScienceSingleton.TryModifyEnergyCostInCombat`；用户第 5 回合的伽马伽马刀 6 → 0）。
            if (kelaPlan > 0 && CharacterBosses.Core.NinjaKela.IsScienceCard(card))
            {
                int beforeSci = cost;
                cost = Math.Max(0, cost - kelaPlan);
                if (cost != beforeSci)
                    skipped.Add($"{card.Id.Entry}(科学忍具减费 {beforeSci} − 蕾克拉 {kelaPlan} = {cost})");
            }
            if (cost > energy || starCost > stars)
            {
                // ⚠ 这条消息**也覆盖星费不足**（原来只写 `cost>energy`，看不出到底是费还是星不够 ——
                //   2026-11-05 排查「群星斗篷 0 费却被跳过、日志写 费不够 0>2」时就被它误导过）。
                skipped.Add($"{card.Id.Entry}(费/星不够 费 {cost}>{energy} / 星 {starCost}>{stars})");
                continue;
            }

            var target = BossPlanner.ChooseTarget(boss, card);
            if (target == null) { skipped.Add(card.Id.Entry + "(没目标)"); continue; }

            used.Add(card);

            // ★ v0.2.1406：砂忍 —— 沙防掩意手 / 水之砂暴的**忍术**都会先给沙壁（+6 / +3，升级后 9 / 4）。
            //   忍术付得起（蕾克拉够）才加；加完「水之砂暴」就拿这个数当伤害。
            if (simSandWall >= 0)
            {
                try
                {
                    string swEntry = SafeEntry(card);
                    if (swEntry == "LEX_NINJA2_CARD_SAND_DEFEND_HAND" || swEntry == "LEX_NINJA2_CARD_WATER_SAND_STORM")
                    {
                        int swCost = CharacterBosses.Core.NinjaKela.NinjutsuCost(card);
                        bool swPaid = swCost <= 0 || (kelaPlan >= 0 && kelaPlan >= swCost);
                        if (swPaid)
                        {
                            int swGain = (int)Math.Round(ReadVar(card, "SandWall"));
                            if (swGain > 0)
                            {
                                simSandWall += swGain;
                                Logger.Log($"[CharBoss] 砂忍：{swEntry} 的忍术先 +{swGain} 层沙壁 ⇒ 届时沙壁 {simSandWall}");
                            }
                        }
                    }
                }
                catch { /* 纯预览 */ }
            }

            // ★ v0.2.1398：把这张牌对**蕾克拉**的影响记进 `kelaPlan`（给后面的科学忍具牌算费用用）。
            //   · 神力大耶稣（`POWER_JESUS`）：「你的每种正面效果和蕾克拉**翻倍**」⇒ kelaPlan ×2；
            //   · 握握手 / 离子手：`DynamicVars.LexKela()` 那个数；暗秽爬行是 X 费牌 ⇒ 那个数 × X；
            //   · 忍术牌（一字切 / 罗汉手 / 沙防掩意手）：够就扣掉它的忍术费用。
            if (kelaPlan >= 0)
            {
                try
                {
                    string kelaEntry = SafeEntry(card);
                    if (kelaEntry == "LEX_NINJA2_CARD_POWER_JESUS") kelaPlan *= 2;
                    int kelaGain = CharacterBosses.Core.NinjaKela.KelaGainOf(card);
                    if (kelaGain > 0)
                    {
                        if (IsXCost(card) || entry.SpendsAllEnergy) kelaGain *= Math.Max(1, cost);
                        kelaPlan += kelaGain;
                    }
                    int kelaSpend = CharacterBosses.Core.NinjaKela.NinjutsuCost(card);
                    if (kelaSpend > 0 && kelaPlan >= kelaSpend) kelaPlan -= kelaSpend;
                }
                catch { /* 记账失败就当不知道 */ }
            }
            // ★ v0.2.339（用户 2026-11-03：「伤害预览没有计算致死性的加成」）：
            //   「致死性」（`LethalityPower`）只让**每回合第一张攻击牌**增伤 50%，而它判定
            //   「是不是第一张」靠的是战斗历史（`History.CardPlaysStarted`）—— 规划期历史里一张牌都没打，
            //   于是它对**每一张**攻击牌都返回 ×1.5；我们的补丁
            //   `Patches/LethalityFirstAttackOnlyPatch` 负责把非第一张的压回 ×1，
            //   可它当时只能查 `boss.Plan`，而规划期 `Plan` 还**没填好** ⇒ 全被压回 ×1（= 预览没有加成）。
            //   这里把「计划里的第一张攻击牌」记到 Boss 身上，让补丁在规划期也认得出它。
            try
            {
                if (!stampedeOnly && boss.PlannedFirstAttackCard == null
                    && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                {
                    boss.PlannedFirstAttackCard = card;
                }
            }
            catch { /* 读不到类型就算了 */ }

            // X 费牌（根除）：真的打出去时 X = 花光本回合剩余能量，打 X 次（也就是伤害段数）。
            int xHits = XHitBonus(card, cost);
            // ★ 2026-11-10（用户：「星尘和辐射没有正确显示段数。记得计算他在本回合会获得的辉星」）：
            //   · 星尘 `Stardust`：`WithHitCount(ResolveStarXValue())` = **把身上所有辉星花光、一段一星**；
            //   · 辐射 `Radiate`：段数 = **本回合获得过的辉星数**（战斗历史里的正数 `StarsModifiedEntry`）。
            //   两者的段数在规划期都算不出来（历史空 / 还没花星）⇒ 由这里按剧本顺序把数递进去。
            string entryNow = SafeEntry(card);
            // 观者「聚能成刃」（X 费牌）⇒ 打出时生成一张「灭除之刃」，那张牌的**段数 = 这里的 X**
            // （用户 2026-11-15：奇迹 +1、回合开始 2 费 ⇒ X=3 ⇒ 灭除之刃 3 段；进了神格多 3 费 ⇒ X=6 ⇒ 6 段）。
            // ★ v0.2.680：段数**不再**靠这里递 `xHits` 了 —— 那张剧本牌自己的 `Repeat` 会被
            //   `CharBossMonster.ApplyWatcherConjuredHits()` 改成她实付的 X（跨回合也成立），
            //   而 `xHits` 只在「同一回合里先聚能成刃、再打灭除之刃」时才有意义（剧本里不存在这种回合）。
            //   这里只留一行诊断日志，用于核对规划期的 X 与实付是否一致。
#if STS2_111
            try
            {
                if (CharBossMonster.WatcherIdIs(entryNow, "CONJURE_BLADE"))
                {
                    int conjureX = Math.Max(0, cost);
                    if (conjureX > 0) Logger.Log($"[CharBoss] 聚能成刃：本回合规划 X={conjureX}");
                }
            }
            catch { /* 纯预览 */ }
#endif
            int starHits = -1;
            // 回响形态：这一张会不会被打两次（额度用完就回到 1 次）
            // ★ 用户 2026-11-14：「月亮要把小刀打出时会触发的群蛇形态伤害列出来（4×10 或恐惧 6×10，
            //   不受力量等影响）」——月亮印出 10 把小刀、这 10 把真的会被打出去，等于群蛇形态触发 10 次。
            //   做法：把「这一张的段数」按 10 算（`playCount`），群蛇那一条就会画成 `4×10`。
            //   月亮自己没有攻击伤害，所以放大 `playCount` 不会影响别的数字。
            int moonShivs = 0;
            try { if (string.Equals(card.Id.Entry, "THE_MOON", StringComparison.Ordinal)) moonShivs = BossIntentBuilder.ShivsFrom(card); }
            catch { moonShivs = 0; }            int echoPlayCount = echoCardsLeft > 0 ? 2 : 1;
            // ★ v0.2.1501：忍机兵·烧油Machine —— 本回合**第一张**科学忍具牌打两遍（整张牌两次）。
            if (machineArmed && CharacterBosses.Core.NinjaKela.IsScienceCard(card))
            {
                machineArmed = false;
                echoPlayCount = Math.Max(echoPlayCount, 2);
                skipped.Add($"{card.Id.Entry}(忍机兵·烧油Machine：本回合第 1 张科学忍具 ⇒ 打 2 遍)");
            }
            // 月亮：印出来的 10 把小刀都会被真的打出去 ⇒ 群蛇形态那条按 10 段画
            // 用户 2026-11-14：月亮**本身也算一张牌** ⇒ 10 把小刀 + 月亮自己 = 11 段（4×11 / 恐惧 6×11）
            if (moonShivs > 0) echoPlayCount = Math.Max(echoPlayCount, 1) * (moonShivs + 1);
            // ★★ v0.2.1524（用户 2026-12-20）：「让玩家身上的**多人组队**…能正确影响 boss 的伤害预览」：
            //   砂忍的 sabi 会把「多人组队」`TagTeamPower` 塞给玩家；反编译确认挂在玩家身上的那层
            //   会让**她的下一张攻击牌**（AnyEnemy / AllEnemies）多打 `Amount` 次（打完即移除）。
            //   以前预览只认回响形态 ⇒ 显示 1 次、实际 2 次。这里把它并进 `echoPlayCount`。
            if (tagTeamArmed && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
            {
                tagTeamArmed = false;
                echoPlayCount += tagTeamAmount;
                skipped.Add($"{card.Id.Entry}(多人组队：你身上那层 ⇒ 这张攻击牌多打 {tagTeamAmount} 次)");
            }
            // 月亮自己那一条群蛇伤害：他**打出**月亮时身上已经有群蛇形态（第 9 回合拿到的）
            int serpentForMoon = moonShivs > 0 ? (serpentNow + serpentSoFar) : -1;
            // 群蛇形态：这一张牌**自己**会不会给出层数（群蛇形态那张牌自己不标，之后的牌才吃到）
            int serpentHere = 0;
            try
            {
                int serpentGain = SerpentGainOf(card);
                if (serpentGain > 0) serpentSoFar += serpentGain;
                else serpentHere = serpentNow + serpentSoFar;
            }
            catch { serpentHere = 0; }
            if (starX) starHits = Math.Max(0, starCost);
            else if (entryNow == "RADIATE") starHits = Math.Max(0, starsGainedThisTurn);
            // ★ v0.2.1408：「伤害 = 出手那一刻的格挡 / 沙壁」那类牌的基数（-1 = 不适用）。
            //   以前这个条件表达式只喂给 `IntentsFor`，出牌期的第二条重算路径拿不到 ⇒ 一直是 -1。
            int bodySlamBlockNow =
                SafeEntry(card) == "BODY_SLAM" ? simBlock
                // ★★ v0.2.1401：罗汉手的意图是 `LiveBlockAttackIntent`（每帧重算），这里只递
                //   **计划里排在它前面的牌会先给的格挡**（`simBlock`），其余三项由 `NinjaPreviewBonus.LiveBlockBase` 每帧现场读。
                : (SafeEntry(card) == "LEX_NINJA2_CARD_MONK_HAND" ? simBlock
                // ★ v0.2.1406：砂忍「水之砂暴」同理 —— 伤害 = 打出去那一刻的**沙壁层数**
                : (SafeEntry(card) == "LEX_NINJA2_CARD_WATER_SAND_STORM" ? simSandWall : -1));
            // ★★★ v0.2.1650（用户 2026-12-26：「状态机的开信刀有时不能正确造成伤害」）：
            //   **这一个布尔只算一次**（此刻 `skillsThisTurn` 还没把本张牌算进去）。
            //   以前 769 行（给 `IntentsFor` 的）用「未自增」、848 行（存进 `PlannedPlay` 供每帧重算用的）
            //   用「已自增」⇒ 存下来那份永远多算 1 张 ⇒ 每帧重算把 5 点挂到第 2/5/8 张技能牌上。
            //   实机（第 8 回合 = 火箭飞拳 / 防御 / 压缩 / 疑虑，只有 2 张技能牌）：压缩被标 5 点，
            //   而原版遗物只数到 2 张 ⇒ 那 5 点一次都没打出来（日志：`COMPACT → 5 点（开信刀）`
            //   与 `她的真实计数 = 2`）。
            bool letterOpenerNow = Core.StatusBossMath.IsSkillForLetterOpener(card, skillsThisTurn);
            var intents = BossIntentBuilder.IntentsFor(card, target, pendingDrop, pendingRise,
                // ⚠ v0.2.362：**她自己的力量**单独走 `strengthBonus`（奥斯提的牌不吃）
                extraDamage: (IsBlade(card) ? pendingBladeDamage : 0)
                             + (SafeEntry(card) == "SUPERMASSIVE"
                                    // 超质量体：每「她生成过一张牌」+牌面的 ExtraDamage（反编译：ExtraDamageVar(3)、升级 4；
                                    // 以前这里写死 4，用户实测数值不对）
                                    ? (Math.Max(0, boss.PendingGenerations) + plannedGenerations)
                                      * Math.Max(1, (int)Math.Round(ReadVar(card, "ExtraDamage")))
                                    : 0)
                             // 出击：把本回合前面那些牌会给奥斯提加的生命也算进「1 × 生命」那一段
                             + (XtraOstyHpBonus(card) * plannedOstyHp)
                             // 爪击：前面几张爪击已经让所有爪击 +N 了，这张也得先算上
                             + (SafeEntry(card) == "CLAW" ? clawPending : 0),
                // ★ v0.2.339：猛晃（Rattle）的段数 = 1 + 本回合奥斯提**已经攻击过**的次数。
                //   反编译 `CalculatedHits` 数的是战斗历史，规划期历史是空的 ⇒ 永远 1 段，
                //   而剧本里排在它前面的紧追不放/重压都已经让奥斯提打过了（用户实测口径）。
                extraHits: (IsBlade(card) ? pendingBladeHits : 0) + xHits
                           + HelixExtraHits(card, energyAtStart - energy)
                           + (SafeEntry(card) == "RATTLE" ? ostyAttacksThisTurn : 0),
                // ⚠ 「亡魂牵引」的段数（本回合已打出的虚无牌）走 `etherealBefore`（见函数末尾那个参数）：
                //   规划期 `boss.Plan` 还是空的 ⇒ 只能由这里按剧本顺序数；出牌期的「每帧重算」
                //   则由 `BossIntentBuilder.PlannedEtherealBefore` 按 `Plan` 自己数。两边取较大值，不会双算。
                xHits: xHits,
                // 全身撞击 / 罗汉手 / 水之砂暴：用「出手时会有多少格挡（沙壁）」覆盖牌面（见上面注释）
                bodySlamBlock: bodySlamBlockNow,
                // 她自己的力量（奥斯提的牌不吃，见 IntentsFor 里的说明）
                strengthBonus: inTurnStrength + pendingBruise,   // 后者 = 瘀伤（每段固定加值）
                // ★ 2026-11-05：烟囱 / 开信刀的伤害挂在**触发它的这张牌**底下（不再进左侧独立列）；
                //   烟囱按「本牌生成几张状态牌」打几段（强撑 = 2 张伤口 ⇒ 5×2），开信刀永远是单段。
                //   散射炮把「本回合排在它前面、会生成状态牌的牌」也算进段数。
                smokePerHit: smStackThisTurn,
                smokeHits: Core.StatusBossMath.StatusCardsGenerated(card),
                letterOpenerHit: letterOpenerNow ? loDamage : 0,
                pendingStatusCards: statusesThisTurn,
                aoeFromCaller: true,
                // ★ v0.2.691：这张牌**打出时**的姿态倍率 / 本回合前面点穴叠的印记（见上面 plannedStanceMul）
                stanceMul: plannedStanceMul,
                pendingMarks: plannedMarks,
                // ★ v0.2.388：金斧的伤害 = 本场战斗打出的牌数，而意图是出手前算的
                //   ⇒ 本回合排在它前面、还没打出来的牌要补上（规划期 `Plan` 还是空的，只能这样传）。
                playsBeforeThisTurn: result.Count,
                // 铭记死亡：本回合到它为止已经/将要丢掉的牌数（原版「本回合每丢一张 +4」）
                discardsThisTurn: discardsThisTurn,
                // 钢铁风暴：每丢一张生成一把小刀 ⇒ 段数 = 本回合剧本里被丢弃的张数
                shivOverride: SafeEntry(card) == "STORM_OF_STEEL" ? stormDiscards : 0,
                // ★ 2026-11-10：星尘（花光所有星）/ 辐射（本回合获得的星）的段数（-1 = 不覆盖）
                starHits: starHits,
                serpentDamage: serpentForMoon >= 0 ? serpentForMoon : serpentHere,   // 群蛇形态（月亮：4×10）
                playCount: echoPlayCount,     // 回响形态：群蛇那一条要画成 4×2 / 6×2
                // 仆从储：这一张是不是「召唤」（按本回合前面已计划的仆从数量算）
                minionSummon: IsMinionSummonHere(card, boss, ref plannedMinions),
                // ★ 2026-11-10：亡魂牵引的段数 = 本场打出的虚无牌数，而本回合排它前面的那几张
                //   （例如致死性 `Lethality` 本身就是虚无牌）在规划期战斗历史里还没有 ⇒ 由这里按剧本顺序数给它。
                etherealBefore: etherealPlanned);
            // ★ 2026-11-05：累加「本回合已生成的状态牌 / 已打出的技能牌」，供后面几张牌的意图用
            statusesThisTurn += Core.StatusBossMath.StatusCardsGenerated(card);
            if (Core.StatusBossMath.IsSkill(card))
            {
                // ★ v0.2.1649：开信刀对账诊断（预测用的「第几张技能牌」vs 遗物真实计数）
                try { Core.StatusBossMath.NoteLetterOpenerCounted(boss, "计划", turnNumber, card, skillsThisTurn); }
                catch { /* 纯诊断 */ }
                skillsThisTurn++;
            }
            // ★ v0.2.411：她这一回合打到「烟囱」了 ⇒ 后面的牌开始按烟囱的卡面数值挂全体伤害
            if (smStackThisTurn <= 0 && Core.StatusBossMath.IsSmokestackCard(card))
            {
                smStackThisTurn = Core.StatusBossMath.CardSmokestackDamage(card);
                if (smStackThisTurn > 0)
                {
                    Logger.Log($"[CharBoss] 烟囱：本回合第 {result.Count + 1} 张打出 ⇒ 后面的牌按 {smStackThisTurn} 点/张挂全体伤害");
                }
            }

            // X 费牌（暴风雨）生成的球数 = 出手那一刻的剩余能量（用户 2026-11-05 要求提前算）
            // X 费牌（暴风雨）生成的球数 = **出手那一刻的剩余能量** = 这张牌花掉的 cost。
            // ⚠ 不能用 `xHits`：那是「伤害段数」用的 x−1（根除那套），会把球数少算 1。
            int xEnergyForOrbs = 0;
            try { if (card.EnergyCost.CostsX) xEnergyForOrbs = Math.Max(1, cost); } catch { xEnergyForOrbs = 0; }
            var evoke = orbSim.Predict(card, xEnergyForOrbs);
            BossOrbSim.AppendIntents(intents, evoke, pendingDrop, BossIntentBuilder.RandomAimIsElsewhere(card));
            // ★ 2026-11-09（二层「虚无骨」）：剧本点名要画**策略（减益）意图**的那一张（女妖之嚎第 4 回合）。
            if (entry.ForceDebuffIntent)
            {
                intents.Add(new MegaCrit.Sts2.Core.MonsterMoves.Intents.DebuffIntent(false));
                Logger.Log($"[CharBoss] 剧本点名：{SafeEntry(card)} 额外画一条策略（减益）意图");
            }
            // 诊断（用户 2026-11-09「钢铁风暴的意图还是只有一个强化」/「隐秘匕首+ 还是 4×2」）：
            // 把「剧本会丢几张 / 这张是不是升级版 / 最终意图条数」打出来，一眼能看出是哪一环没接上。
            if (SafeEntry(card) == "STORM_OF_STEEL" || SafeEntry(card) == "HIDDEN_DAGGERS")
            {
                Logger.Log($"[CharBoss] 小刀段数诊断：{SafeEntry(card)}（升级={card.IsUpgraded}）" +
                           $" 剧本丢弃={stormDiscards} 张 ⇒ 意图 {intents.Count} 条" +
                           $"（升级刀基础={BossIntentBuilder.ShivBaseDamage + (BossIntentBuilder.GeneratesUpgradedShivs(card) ? 2 : 0)}）");
            }
            Logger.Log($"[CharBoss] 意图 {SafeEntry(card)}: [{string.Join("+", intents.ConvertAll(i => i.GetType().Name))}]" +
                       $"（预补力量 +{inTurnStrength}、力量遗留 -{pendingDrop}、回合前 +{pendingRise}、费用 {cost}）");
            result.Add(new PlannedPlay
            {
                Card = card,
                Target = target,
                Cost = cost,
                StarCost = starCost,
                Intents = intents,
                EvokeDamage = evoke.TotalDamage,
                WouldPlayIfEnergy = entry.WouldPlayIfEnergy,   // ★ v0.2.1540：出牌那一刻真没费就不打
                GeneratedShivs = BossIntentBuilder.ShivsFrom(card)
                                 + (SafeEntry(card) == "STORM_OF_STEEL" ? stormDiscards : 0),
                StampedeOnly = stampedeOnly,
                // ★ v0.2.412：这三个数存下来，供「每帧重算」原样再用（否则序号会随出牌漂移）
                SmokePerHit = smStackThisTurn,
                SmokeHits = Core.StatusBossMath.StatusCardsGenerated(card),
                LetterOpenerHit = letterOpenerNow ? loDamage : 0,   // ★ v0.2.1650：与上面同一个判定（别在自增后再算一遍）
                PendingStatusCards = statusesThisTurn,
                // ★ 2026-11-10：星尘/辐射的段数（辉星口径）在这里定死，重算路径原样再用
                StarHits = starHits,
                // ★ v0.2.691：姿态倍率与「前面那张点穴已叠的印记」定格存下，供两条重算路径原样再用
                StanceMul = plannedStanceMul,
                PendingMarks = plannedMarks,
                SerpentDamage = serpentHere,   // 群蛇形态（重算路径原样再用）
                PlayCount = echoPlayCount,     // 回响形态（重算路径原样再用）
                BodySlamBlock = bodySlamBlockNow,   // ★ v0.2.1408：「伤害 = 出手时的格挡/沙壁」那份基数（重算路径原样再用）
            });
            // 这张牌真的会打出去 ⇒ 用掉一次「回响形态」的重打额度
            if (echoCardsLeft > 0) echoCardsLeft--;
#if STS2_111
            // ★ v0.2.691：这张牌真的会打出去 ⇒ 推进「姿态推演」与「已叠印记」两个状态
            try
            {
                if (CharBossMonster.WatcherIdIs(entryNow, "ERUPTION") || CharBossMonster.WatcherIdIs(entryNow, "CRESCENDO"))
                    plannedStanceMul = 2;                       // 暴怒 / 渐强 ⇒ 进入愤怒
                // ★ v0.2.714（用户 2026-11-16「印牌观」第 3 回合）：「义愤填膺」不在愤怒时**进入愤怒**
                //   ⇒ 它后面的攻击（惩恶+）要按 ×2 预览；已经在愤怒时它只给易伤，倍率仍是 2 ✔
                else if (CharBossMonster.WatcherIdIs(entryNow, "INDIGNATION"))
                    plannedStanceMul = 2;                       // 义愤填膺 ⇒ 进入愤怒
                else if (CharBossMonster.WatcherIdIs(entryNow, "TRANQUILITY") || CharBossMonster.WatcherIdIs(entryNow, "MEDITATE")
                         || CharBossMonster.WatcherIdIs(entryNow, "VIGILANCE"))
                    plannedStanceMul = 1;                       // 安宁 / 冥想 / 警惕 ⇒ 进入平静（平静不加伤）
                // ★ v0.2.774（用户 2026-11-19 截图）：「除了第一张暴怒以外后面暴怒的伤害不对 ——
                //   不惧妖邪进了平静，所以那些暴怒的伤害不应该翻倍」。
                //   她那条「不惧妖邪」的判据就是「被锁玩家本回合打出过攻击牌 ⇒ 进平静」，
                //   而「不惧妖邪无限」那套计划**正是**因为玩家打了攻击牌才会被切换上来 ⇒
                //   推演时它必然把她带进平静。以前这里漏了它 ⇒ 推演一直以为她还在愤怒 ⇒
                //   后面的暴怒全被按 ×2 画（42），强化/牺牲也被当成「已经在愤怒」摘掉。
                else if (CharBossMonster.WatcherIdIs(entryNow, "FEAR_NO_EVIL"))
                    plannedStanceMul = 1;                       // 不惧妖邪 ⇒ 进入平静（平静不加伤）
                else if (CharBossMonster.WatcherIdIs(entryNow, "INNER_PEACE"))
                    plannedStanceMul = 1;                       // 内心宁静 ⇒ 不在平静时进入平静（不加伤）
                else if (CharBossMonster.WatcherIdIs(entryNow, "EMPTY_BODY") || CharBossMonster.WatcherIdIs(entryNow, "EMPTY_FIST"))
                    plannedStanceMul = 1;                       // 化体为空 / 化拳为空 ⇒ 退出姿态
                if (CharBossMonster.WatcherIdIs(entryNow, "PRESSURE_POINTS"))
                    plannedMarks += Math.Max(0, Core.WatcherCards.PressurePointsMarks(card));
            }
            catch { /* 纯预览 */ }
#endif
            // ★ v0.2.300：「踩踏」的减费看的是「本回合已经打完的攻击牌数」⇒ 每计划一张攻击牌就 +1
            //   （必须在扣费之后记，位置无所谓；放在这里与 energy 记账相邻，方便以后核对）。
            try
            {
                bool isAttack = card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack;
                if (isAttack && !stampedeOnly) attacksPlannedThisTurn++;

                // ★ 2026-11-10：这张牌**是虚无牌**（带「虚无」关键字，例如致死性 `Lethality`）⇒
                //   记一笔，供排在它后面的「亡魂牵引」算段数（见上面 etherealPlanned 的注释）。
                try
                {
                    if (card.Keywords != null
                        && card.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Ethereal))
                    {
                        etherealPlanned++;
                        Logger.Log($"[CharBoss] 规划：{SafeEntry(card)} 是虚无牌 ⇒ 本回合虚无牌累计 {etherealPlanned} 张" +
                                   "（亡魂牵引的段数要算上它）");
                    }
                }
                catch { /* 忽略 */ }

                // 「这张牌打完会给她自己多少力量」⇒ 排在它后面的攻击意图要预补。
                // ★ v0.2.340（用户 2026-11-03：「伤害意图没有计算**疯狂进食**的临时力量」）：
                //   以前只点名处理「预备打击」，其它加力量的牌（疯狂进食 = 本回合 +N 力量、
                //   烙印、献祭之类）全靠 `inTurnStrength` 的少数硬编码 ⇒ 漏一张就偏低。
                //   现在改成**通用**判据 `BossDamagePredictor.StrengthGainOf`（读牌面的 Strength/StrengthPower 变量），
                //   和出牌后「把预补撤回来」用的是同一把尺子（`CharBossMonster.PlayOne` 里那段）。
                {
                    int add = Math.Max(0, BossDamagePredictor.StrengthGainOf(card));
                    if (add > 0)
                    {
                        // 回响形态重打一次 ⇒ 这张牌的力量要算两遍（用户 2026-11-14）
                        inTurnStrength += add * echoPlayCount;
                        Logger.Log($"[CharBoss] 意图预补：{SafeEntry(card)} 给她 {add} 点力量 ⇒ " +
                                   $"本回合后续攻击意图 +{inTurnStrength}");
                    }
                }

                // ★ v0.2.1592（用户 2026-12-23：「黑字斩也没考虑辣翅会为他增加的力量」）：
        //   辣翅（LexNinja2 SpicyChicken）给的不是 StrengthPower，而是
        //   CommonActions.ApplySelf<FlexPotionPower>（**临时力量**，回合结束消失），
        //   卡上那个数是 DynamicVars.Power<FlexPotionPower>() —— 反编译 OnUpgrade 原文：
        //   DynamicVarSetExtensions.Power<FlexPotionPower>(DynamicVars).UpgradeValueBy(3m)。
        //   ⇒ 上面那句通用 StrengthGainOf（只读 Strength / StrengthPower 变量）认不出它，
        //   排在辣翅后面的攻击牌意图就一直少这一截。这里单独补一刀。
        //   ⚠ 疯狂进食（FeedingFrenzy，+1 力量）**已经**被上面的通用规则算过了（v0.2.340），
        //     这里不再重复算它。
        {
            int flex = BossDamagePredictor.FlexPotionStrengthOf(card);   // ★ v0.2.1600：挪去 `BossDamagePredictor` 共用
            if (flex > 0)
            {
                inTurnStrength += flex * echoPlayCount;
                Logger.Log($"[CharBoss] 意图预补：{SafeEntry(card)} 给 {flex} 点临时力量（FlexPotion）⇒ " +
                           $"本回合后续攻击意图 +{inTurnStrength}");
            }
        }

        // ★★★ v0.2.1756（用户 2026-12-30：「巨石战的伤害预览似乎没有提前计算因为其特殊效果打巨石会获得的力量」）：
        //   巨石战的「原始力量」：她打出「巨石」就 +1 力量（`BossPrimalForcePower.AfterCardPlayed`，异步到账）
        //   ⇒ 排在巨石后面的攻击意图要预补这一截（与 `BlendGrowth` / `PlayOne` 撤回走同一个函数）。
        {
            int rock = BossDamagePredictor.PrimalForceRockStrengthOf(card, boss);
            if (rock > 0)
            {
                inTurnStrength += rock * echoPlayCount;
                Logger.Log($"[CharBoss] 意图预补：{SafeEntry(card)} 触发「原始力量」+{rock} 力量 ⇒ " +
                           $"本回合后续攻击意图 +{inTurnStrength}");
            }
        }

        // ★ v0.2.338 / v0.2.359：三层「事件机」的「一心化万」——**每有一张牌从弃牌堆回到手牌**
                //   ⇒ **所有单位** +1 力量（她自己也 +）⇒ 排在它后面的攻击意图要预补这份力量。
                //   来源两类（统一走 `DiscardReturnStrengthOf`，和出牌期/重算期同一把尺子）：
                //     · 万物一心：返手张数由剧本点名（`ScriptCard.ReturnsToHand`）；
                //     · 全息影像：从弃牌堆捞 1 张（搬运已拦，力量照给，见 `HologramNoReturnPatch`）。
                //   早先这里只硬编码了万物一心，于是第 7 回合「疯狂科学 → 全息影像 → 冰之长枪 …」
                //   那两张的攻击预览一直少 1 点（用户 2026-11-04 报的「一心化万的力量还是没被提前计算」）。
                {
                    // ★ v0.2.1651：**先看她的特殊效果真不真**（`BossAllForOnePower` = 事件机的「一心化万」）。
                    //   别的故障 Boss（状态机 / 能力机 / 电球机）也打全息影像，但它们没有这条特殊效果 ⇒
                    //   以前这里无条件 +1 ⇒ 意图里后面的攻击凭空高 1 点（`StrengthGainOf` 里本来就自查了，
                    //   这里漏了同一道闸门）。
                    bool hasOneForAll = BossDamagePredictor.HasOneForAll(boss);
                    int returnStrength = hasOneForAll
                        ? BossDamagePredictor.DiscardReturnStrengthOf(card, boss)
                        : 0;
                    if (returnStrength > 0)
                    {
                        inTurnStrength += returnStrength;
                        Logger.Log($"[CharBoss] 意图预补：{SafeEntry(card)} 触发一心化万返手 {returnStrength} 张 ⇒ " +
                                   $"本回合后续攻击意图 +{inTurnStrength}（所有单位各 +{returnStrength} 力量）");
                    }
                }

                // 手里剑：每打出 3 张攻击牌 +1 力量（第 3 张**打完**才到账 ⇒ 第 4 张吃得到）
                if (isAttack && HasRelicOf(boss, "SHURIKEN"))
                {
                    int every = 3, each = 1;
                    try
                    {
                        var relic = FindRelic(boss, "SHURIKEN");
                        if (relic != null)
                        {
                            every = Math.Max(1, (int)Math.Round(ReadVarOr(relic.DynamicVars, "Cards", 3)));
                            each = Math.Max(0, (int)Math.Round(ReadVarOr(relic.DynamicVars, "Strength", 1)));
                        }
                    }
                    catch { /* 用默认 3 / 1 */ }
                    if (attacksPlannedThisTurn % every == 0)
                    {
                        inTurnStrength += each;
                        Logger.Log($"[CharBoss] 意图预补：手里剑（第 {attacksPlannedThisTurn} 张攻击）⇒ " +
                                   $"本回合后续攻击意图 +{inTurnStrength}");
                    }
                }
            }
            catch { /* 判断不了就不记 */ }

            energy -= cost;
            // ★★ v0.2.1533（用户 2026-12-21，重做黑球机）—— 剧本里的三笔**牌面加费**，
            //   规划期必须记账，否则后面那些「有费就出」的牌会被误判成"费不够"而不打：
            //   · 超临界态 `Supercritical`（0 费）：`PlayerCmd.GainEnergy(4)` ⇒ **+4**；
            //   · 双倍能量 `DoubleEnergy`：`GainEnergy(pcs.Energy)` ⇒ **把当时能量翻倍**（升级后 0 费）；
            //   · 分离 `Sunder`（3 费）：**击杀敌人 +3 能量** —— 用户口径「故障机器人的分离击杀宠物也会
            //     为其增加费用，这个费用增加导致的意图变化要被伤害预览正确显示」⇒ 场上有活着的双尾鼠宠物
            //     就按「这一下打死了它」算 +3（26 伤 vs 双尾鼠 17~22 血，确实必杀）。
            try
            {
                string cardEntry = SafeEntry(card) ?? string.Empty;
                if (cardEntry == "SUPERCRITICAL")
                {
                    int gain = Math.Max(0, (int)Math.Round(ReadVar(card, "Energy")));
                    if (gain > 0) { energy += gain; Logger.Log("[CharBoss] 黑球机：" + $"超临界态：+{gain} 能量 ⇒ 预算 {energy}"); }
                }
                else if (cardEntry == "DOUBLE_ENERGY")
                {
                    int before = energy;
                    energy = Math.Max(0, energy) * 2;
                    Logger.Log("[CharBoss] 黑球机：" + $"双倍能量：{before} → {energy} 能量");
                }
                else if (cardEntry == "SUNDER")
                {
                    // ★ v0.2.1540（用户 2026-12-22：「黑球机**即使没有用分离击杀老鼠**也会有费打双持和缓冲
                    //   （没计算玩家的格挡还是什么？）」）：以前只看「场上有活着的双尾鼠」就 +3（26 伤 vs 22 血
                    //   「必杀」）—— 可分离打的是**被锁定的玩家**，伤害先被玩家的**格挡**吃掉，而「为你而死」
                    //   只转移**未格挡**的那部分 ⇒ 玩家格挡住时老鼠根本没死、也就没有这 3 点费。
                    //   现在按「伤害 − 玩家当前格挡 ≥ 老鼠血量」判（再加上出牌那一刻的资源检查兜底：
                    //   `CharBossMonster.PlayOne` 里 `WouldPlayIfEnergy` 的牌真没费就不打）。
                    int sunderDamage = 26;
                    try { sunderDamage = (int)Math.Round(ReadVar(card, "Damage")); } catch { /* 用 26 */ }
                    if (BossRats.WouldSunderKillPetRat(boss?.Creature?.CombatState, sunderDamage, out int need))
                    {
                        energy += 3;
                        Logger.Log("[CharBoss] 黑球机：" + $"分离击杀双尾鼠宠物：+3 能量 ⇒ 预算 {energy}" +
                                   $"（分离 {sunderDamage} 伤 ≥ 血量+格挡 {need}）");
                    }
                    else
                    {
                        Logger.Log("[CharBoss] 黑球机：" + $"分离**打不死**双尾鼠（分离 {sunderDamage} 伤 < 血量+格挡 {need}）" +
                                   "⇒ 不记那 +3 能量（后面「有费就出」的双持 / 缓冲+ 会被跳过）");
                    }
                }
            }
            catch { /* 记账失败不影响出牌 */ }
            // 「附魔播种」的牌打出时 +1 费 —— 规划阶段必须先把这 1 点算进来，
            // 否则后面那张牌（根除骨的「根除」）会被误判成"费不够"而不打（用户实测）。
            if (entry.EnchantSown) energy += 1;
            // 象牙麻将牌（IvoryTile）：打出的牌**耗能 ≥ 3** 时回 1 费。
            // 根除是 X 费牌（X = 花光本回合剩余能量），打出这一下必然 ≥3 → 回 1 费，
            // 后面那张「违逆」就打得出。游戏里确实回了 1 费，但规划期没记账 → 违逆被跳过（用户实测）。
            if (cost >= 3 && HasIvoryTile(boss)) energy += 1;
#if STS2_111
            // ★ v0.2.680（用户 2026-11-16：「第四回合的欺瞒现实和平安即使没进神格也被打了」）：
            //   **不是多给了能量** —— 是「化拳为空」这个牌本身写着「退出当前姿态」，而观者原版规则里
            //   「离开平静 ⇒ +2 能量」（A 版走 `WatcherCombatHelper.ExitStance` → `OnStanceChanged`）。
            //   实测：她第 4 回合开始时 2 点，打完化拳为空后 `pcs.Energy` 变 4（日志 `done WATCHER_EMPTY_FIST:
            //   energy=4`），所以后面那两张标了「有费就打」的牌真的打得出去 —— 用的就是**她自己的原版加费**
            //   （用户口径：「你别给她补，用她原版的加费就行」）。
            //   这里把这笔算进规划期预算，否则面板会先把它们画成压暗、回合里又补打出去 ⇒ 看着像 bug。
            try
            {
                // ★ v0.2.721（用户 2026-11-16「第六回合的警惕怎么不打了」）：
                //   化拳为空已经换成**化体为空**，而「退出姿态」这条两个都会触发 ⇒ 都要算 +2。
                //   同时把**内心宁静**（不在平静时进入平静）也算进 `watcherCalm`：
                //   她的剧本里进平静靠的正是 内心宁静（第 4 / 8 回合），以前只认「警惕」⇒
                //   规划期以为她一直不在平静 ⇒ 第 6 回合化体为空退出时那 +2 没算 ⇒ 警惕（2 费）被跳过。
                if ((CharBossMonster.WatcherIdIs(entryNow, "EMPTY_FIST")
                     || CharBossMonster.WatcherIdIs(entryNow, "EMPTY_BODY")) && watcherCalm)
                {
                    watcherCalm = false;
                    energy += 2;
                    Logger.Log($"[CharBoss] 观者姿态：{SafeEntry(card)} 退出「平静」⇒ 原版 +2 能量" +
                               $"（规划期算入，之后预算 {energy}）");
                }
                else if (CharBossMonster.WatcherIdIs(entryNow, "VIGILANCE")
                         || CharBossMonster.WatcherIdIs(entryNow, "INNER_PEACE")
                         || CharBossMonster.WatcherIdIs(entryNow, "MEDITATE")
                         || CharBossMonster.WatcherIdIs(entryNow, "TRANQUILITY")
                         // ★ v0.2.774：不惧妖邪同样把她带进平静（同上一条的推演口径）
                         || CharBossMonster.WatcherIdIs(entryNow, "FEAR_NO_EVIL"))
                {
                    watcherCalm = true;
                    Logger.Log($"[CharBoss] 观者姿态：{SafeEntry(card)} ⇒ 进入「平静」" +
                               "（后面那张退出姿态的牌会给她 +2 能量）");
                }
            }
            catch { /* 纯预览 */ }
#endif
            // 奥斯提出过手 → 记下来，后面那张「重压」就是 0 费了
            if (IsOstyAttack(card)) { ostyAttacked = true; ostyAttacksThisTurn++; }
            // 这张牌本回合会印几张牌（给后面的超质量体算加伤）
            plannedGenerations += GeneratedBy(card);
            // 这张爪击打完会让后面的爪击 +Increase（和第二张起用同一把尺子）
            if (SafeEntry(card) == "CLAW") clawPending += (int)Math.Round(ReadVar(card, "Increase"));
            // 这张牌会先给奥斯提加多少生命（给后面的「出击」算加伤）
            // 这张牌会给奥斯提加生命（召唤牌 / 灵魂×吞噬生命）→ 给后面那张出击算加伤
            // （统一走 BossDamagePredictor.OstyHpGainOf，和 BladesGrowth 里的预补用同一把尺子）
            if (SafeEntry(card) == "DEVOUR_LIFE")
                plannedDevour = Math.Max(plannedDevour, BossDamagePredictor.DevourLifeCardAmount(card));
            plannedOstyHp += BossDamagePredictor.OstyHpGainOf(card, plannedDevour);
            // 这张牌打完会给多少格挡 → 记给后面那张「全身撞击」（它排在这张之后才算得到这笔）
            simBlock += BlockGainOf(card);
            stars -= starCost;

            // 剧本里的牌自己会给资源（崇拜 = +2 辉星、某些牌 + 能量）→ 必须记账，
            // 否则后面的牌（例如陨星要 2 辉星）会被误判成不够费/不够星（用户实测：第 3、8 回合不出陨星）。
            // ★ 2026-11-10：**本回合获得的辉星**单独记一份 —— 辐射（`Radiate`）的段数就是它
            //   （用户：「记得计算他在本回合会获得的辉星」）。汇流那种「下回合 +星」不算。
            int gainedStars = Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")))
                              + Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
            if (DeferredStarCard(card)) gainedStars = 0;
            stars += gainedStars;
            starsGainedThisTurn += gainedStars;
            // ⚠ 有些牌的 `Energy` 变量**不是**「现在回能量」：
            //   · 拖延 Delay → 下回合 +N（由 PendingNextTurnEnergyCredit 在下一回合到账）；
            //   · 自动化 Automation → 每抽 10 张才 +N；
            //   · 汇流 Convergence / 淬炼刀刃 RefineBlade → **下回合** +N。
            // 规划期把它们当成立刻回能 ⇒ 多算 1～2 点 ⇒ 后面的牌被误判成打得起，
            // 用户实测就表现为「第 9 / 10 回合那张本该没费的隐秘藏品被画成还能打」。
            if (!DeferredEnergyCard(card))
                energy += Math.Max(0, (int)Math.Round(ReadVar(card, "Energy")));
            // X 费牌（天际钻头）把这一回合剩下的能量**全部花光**：剧本点名的最可靠，
            // 不依赖 `EnergyCost.CostsX` 在规划期猜对（猜错就会把「君王之剑」画成还能打）。
            if (entry.SpendsAllEnergy) energy = 0;

            // 这张牌打出后会让她额外抽几张（「灵魂」）→ 也给「自动化」记账：抽满 10 张就 +能量，
            // 而这份能量在出牌阶段是真会到账的（被拦掉的抽牌照样记自动化计数）
            NoteAutomationDraws(InTurnDrawsOf(card, soulBound));

            // 小刀牌塞的小刀是 0 费，永远打得出去 → 规划时只记数量，真打出去在出牌阶段做
            // （那些 Shiv 卡是这张牌结算时才创建的，规划时手里还不存在）。

            // 能力牌 → 子程序回能（下一张牌用得上）
            if (hasSubroutine && card.Type == CardType.Power) energy += 1;

            // 记账：这张牌给后续「君王之剑」带来的加成（铸造／重放）
            try
            {
                // 「铸造」：追踪之刃 7、**战火铸就 7**（二层「征服者储君」）……
                // 凡是带 `Forge` 变量的**牌**（能力牌除外 —— 熔炉那种是回合开始铸造，
                // 已经由 PendingFurnaceForge 算过）都会让排在它后面那张君王之剑更疼。
                int forge = Math.Max(0, (int)Math.Round(ReadVar(card, "Forge")));
                if (forge > 0 && card.Type != CardType.Power) pendingBladeDamage += forge;
                if (SafeEntry(card) == "SWORD_SAGE")
                    pendingBladeHits += Math.Max(0, (int)Math.Round(ReadVar(card, "SwordSagePower")));
            }
            catch { /* 忽略 */ }
        }

        // 剧本自检（用户 2026-10-29：涂毒猎第 2 回合「生存者」丢了防御、连续反弹没打出去）：
        // 手牌里还剩着的**奇巧牌**（`CardKeyword.Sly`：被丢弃时会免费自动打出）如果既没排进计划、
        // 也没被 `discardInstead` 点名，那它这一回合就白躺了 —— 十有八九是剧本漏写了标记。
        // 只打日志、不改行为。
        try
        {
            var leftovers = new List<string>();
        foreach (var card in hand)
            {
                if (used.Contains(card)) continue;
                bool sly;
                try { sly = card.Keywords != null && card.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Sly); }
                catch { sly = false; }
                if (!sly) continue;

                // 「费不够 / 不可打出」的牌本来就打不出去，不算剧本漏写（避免刷无意义的警告）
                string entry = SafeEntry(card);
                bool justUnaffordable = skipped.Exists(s =>
                    s.StartsWith(entry + "(", StringComparison.Ordinal) &&
                    (s.Contains("费不够") || s.Contains("不可打出") || s.Contains("不在手牌")));
                if (justUnaffordable) continue;

                leftovers.Add(entry);
            }
            if (leftovers.Count > 0)
            {
                Logger.Log($"[CharBoss] ⚠ 剧本自检（第 {turnNumber} 回合）：奇巧牌 " +
                           $"[{string.Join(",", leftovers)}] 既没排进计划、也没被点名丢弃" +
                           "（它本该靠 `discardInstead: true` 被丢掉后免费打出 ⇒ 检查剧本）");
            }
        }
        catch { /* 忽略 */ }

        Logger.Log($"[CharBoss] 剧本第 {turnNumber} 回合: 打 [{string.Join(",", result.Select(p => p.Card.Id.Entry))}]" +
                   (skipped.Count > 0 ? $" 跳过 [{string.Join(",", skipped)}]" : string.Empty) +
                   $" 余费={energy}");
        return result;
    }

    /// <summary>
    /// 「螺旋钻击」（<c>HelixDrill</c>）的**段数补正** —— 用户 2026-10-24：
    /// 「螺旋钻机没有正确打出，并且没有被视为多段」。
    ///
    /// 反编译（`HelixDrill` 的 `CalculatedVars`）：
    /// <code>
    /// new CalculatedVar("CalculatedHits").WithMultiplier((card, _) =&gt; History.OfType&lt;EnergySpentEntry&gt;()
    ///     .Where(e =&gt; e.HappenedThisTurn(card.CombatState) &amp;&amp; e.Actor.Player == card.Owner)
    ///     .Sum(e =&gt; e.Amount));
    /// ```
    /// 也就是**段数 = 本回合已经花掉的能量之和**（不含它自己，它是 0 费）。
    ///   · 出牌期：`PlayOne` 现在会往历史里补 `EnergySpentEntry`（见那里注释），所以预览自己就对；
    ///   · **规划期**（玩家回合、她还没出手）：历史里一笔都没有 ⇒ 这里按「剧本里前面几张已经花掉多少费」预补。
    /// `hits` 的基础值是 `max(1, CalculatedHits)`，所以补 `花掉的能量 - 1`。
    /// </summary>
    internal static int HelixExtraHits(CardModel card, int energySpentSoFar)
    {
        if (SafeEntry(card) != "HELIX_DRILL") return 0;
        return Math.Max(0, energySpentSoFar - 1);
    }

    // ───────── 三层「抉择储」：展示牌的意图与「天际钻头预告」 ─────────

    /// <summary>
    /// 按剧本点名的标签造意图（<see cref="ScriptCard.ForceIntents"/>）。
    /// 顺序固定 **守势 → 策略 → 强化** —— 用户给的口径正是这个顺序
    /// （铸墙 = 守势+强化、共鸣 = 策略+强化、震荡波 = 策略、隐秘藏品 = 强化）。
    /// </summary>
    internal static List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent> ForcedIntents(BossIntentTag tags)
    {
        var list = new List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent>();
        if (tags == BossIntentTag.None) return list;
        if ((tags & BossIntentTag.Defend) != 0)
            list.Add(new MegaCrit.Sts2.Core.MonsterMoves.Intents.DefendIntent());
        if ((tags & BossIntentTag.Debuff) != 0)
            list.Add(new MegaCrit.Sts2.Core.MonsterMoves.Intents.DebuffIntent(false));
        if ((tags & BossIntentTag.Buff) != 0)
            list.Add(new MegaCrit.Sts2.Core.MonsterMoves.Intents.BuffIntent());
        return list;
    }

    /// <summary>
    /// 本回合剧本里那张「天际钻头」（X 费牌）；没有就 null。
    ///
    /// 认法有两条，够用即可：
    ///   · 剧本点名「只有玩家选了某张才打得出」的那张（第 1 回合）；
    ///   · **X 费牌**（第 5 回合的钻头是常驻的、没有 `OnlyIfChosenCard`，但它是 `HasEnergyCostX`）。
    /// </summary>
    private static CardModel? FindChoiceDrill(Monsters.CharBossMonster? boss, int turnNumber)
    {
        try
        {
            var scriptTurn = boss?.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turnNumber);
            var pcs = boss?.Shadow?.PlayerCombatState;
            if (scriptTurn?.Cards == null || pcs == null) return null;
            foreach (var entry in scriptTurn.Cards)
            {
                if (entry?.Card == null) continue;
                var card = FirstHandCardOf(pcs, entry);
                if (card == null) continue;
                bool xCost = false;
                try { xCost = card.EnergyCost.CostsX; } catch { xCost = false; }
                if (entry.OnlyIfChosenCard != null || xCost) return card;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>她手里「是这条剧本牌」的第一张实例（按类型 / 模型 id 比，升级版也算）。</summary>
    private static CardModel? FirstHandCardOf(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs, ScriptCard entry)
    {
        try
        {
            string? wanted = null;
            try { wanted = ModelDb.GetId(entry.Card)?.Entry; } catch { wanted = null; }
            foreach (var card in pcs.Hand.Cards)
            {
                if (card == null) continue;
                try
                {
                    if (card.GetType() == entry.Card) return card;
                    if (wanted == null) continue;
                    string? actual = ModelDb.GetId(card.GetType())?.Entry;
                    if (string.Equals(actual, wanted, StringComparison.Ordinal)) return card;
                }
                catch { /* 单张读不到就跳过 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 天际钻头「原本」与「选了星位序列之后」各打几段（用户 2026-11-10 的口径：
    /// 星位序列被「抉择，抉择」打出 3 次、每次 +2 费 ⇒ 钻头的 X 多 6 点，而 X≥4 时 X 会翻倍）。
    /// 返回 (原本段数, 选它之后段数)；「多出来的」由调用方相减。
    /// </summary>
    private static (int Base, int Total) DrillHitsPreview(List<CardModel> hand, CardModel alignmentCard, int energyLeft)
    {
        // 星位序列每次给多少费（未升级 2、升级 3）
        int perPlay = 2;
        try { perPlay = Math.Max(0, (int)Math.Round(ReadVar(alignmentCard, "Energy"))); }
        catch { perPlay = 2; }

        // 「抉择，抉择」的 Repeat（未升级 3、升级 5 ⇒ 升级后是抽牌数变 5 而不是重复次数）
        int repeat = 3;
        try
        {
            foreach (var card in hand)
            {
                if (card == null) continue;
                if (SafeEntry(card) != "DECISIONS_DECISIONS") continue;
                repeat = Math.Max(1, (int)Math.Round(ReadVar(card, "Repeat")));
                break;
            }
        }
        catch { repeat = 3; }

        int baseX = Math.Max(0, energyLeft);
        int totalX = baseX + Math.Max(0, perPlay) * Math.Max(1, repeat);
        return (DrillHitsForX(baseX), DrillHitsForX(totalX));
    }

    /// <summary>天际钻头的段数 = X（X≥4 时照原版翻倍；X≤0 一段都打不出）。</summary>
    private static int DrillHitsForX(int x)
    {
        if (x <= 0) return 0;
        return x >= 4 ? x * 2 : x;
    }

    /// <summary>这张手牌是不是剧本点名的那张（**多人换牌后的类型**也算命中）。</summary>
    private static bool Matches(CardModel card, ScriptCard entry, Monsters.CharBossMonster? boss = null)    {
        try
        {
            var actual = card.GetType();
            var expected = entry.Card;
            if (ModelDb.GetId(actual) == ModelDb.GetId(expected)) return true;

            // 多人换牌表里的「换上那张」：不打印日志（每次比牌都打一条会刷屏）
            var swapped = boss != null ? MultiplayerCardSwap.ResolveQuiet(expected, boss) : null;
            return swapped != null && swapped != expected && ModelDb.GetId(actual) == ModelDb.GetId(swapped);
        }
        catch { return false; }
    }

    /// <summary>剧本里的牌只排除「根本打不出去」的（状态/诅咒/不可打出），不做 AI 偏好过滤。</summary>
    /// <summary>
    /// 这张剧本牌是不是「被烧掉之后**回合结束会在消耗牌堆里自动打出**」的那张
    /// （剧本 <see cref="BossTurn.FreePlayExhaustEntry"/> 指定的，例如彼岸咆哮）。
    /// </summary>
    private static bool IsAutoPlayFromExhaust(Monsters.CharBossMonster boss, int turnNumber, CardModel card)
    {
        try
        {
            string? entry = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turnNumber)?.FreePlayExhaustEntry;
            if (string.IsNullOrEmpty(entry) || card == null) return false;
            string cardEntry;
            try { cardEntry = card.Id.Entry ?? ""; } catch { return false; }
            return cardEntry == entry;
        }
        catch { return false; }
    }
    internal static bool IsPlayable(CardModel card)
    {
        // 「执迷」（Enthralled）是**可以打出的诅咒**（2 费、带「永恒」：在手牌里就必须先打它），
        // 用户 2026-10-27 要求三层「巨石战」真的把它打出去 ⇒ 单独放行。
        try { if (card.Id.Entry == "ENTHRALLED") return true; } catch { /* 忽略 */ }
        if (card.Type is CardType.Status or CardType.Curse or CardType.Quest) return false;
        try { return !card.Keywords.Contains(CardKeyword.Unplayable); }
        catch { return true; }
    }

    /// <summary>她身上有没有「灵魂绑定」（只有二层灵魂骨有）。</summary>
    private static bool HasSoulBound(CharBossMonster boss)
    {
        try { return boss.Creature?.GetPower<Powers.BossSoulBoundPower>() != null; }
        catch { return false; }
    }

    /// <summary>
    /// 这张剧本牌打出后会让她「额外抽几张」（目前只有「灵魂」：`Cards` 变量）。
    /// 「自动化」靠它算这回合还会到账多少能量（见 <c>NoteAutomationDraws</c>）。
    /// </summary>
    private static int InTurnDrawsOf(CardModel card, bool soulBound)
    {
        try
        {
            if (!soulBound) return 0;
            if (SafeEntry(card) != "SOUL") return 0;
            return Math.Max(0, (int)Math.Round(ReadVar(card, "Cards")));
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张牌是不是 **X 费牌**（X = 打出时花光本回合剩余能量，例如「挽歌」「根除」）。
    /// 判定只能问 `EnergyCost.CostsX` —— 卡牌上的 `HasEnergyCostX` 是 protected，mod 里访问不到。
    /// </summary>
    internal static bool IsXCost(CardModel card)
    {
        try { return card.EnergyCost.CostsX; }
        catch { return false; }
    }

    /// <summary>
    /// 这张牌的 `Energy` 变量**不是**「现在回能量」，规划期不能当成立刻到手：
    ///   · 拖延 <c>Delay</c>：`PowerCmd.Apply&lt;EnergyNextTurnPower&gt;(…, DynamicVars.Energy.IntValue, …)` → **下回合**；
    ///   · 充电 <c>ChargeBattery</c>：同上（反编译 `PowerCmd.Apply&lt;EnergyNextTurnPower&gt;`）→ **下回合**；
    ///     物理机（二层故障机器人）第 4/8 回合都有它，不排除的话这两回合会被判成「多 1 费、打击也打得出去」
    ///     （用户剧本里写的是「打击没费」）；
    ///   · 自动化 <c>Automation</c>：`EnergyVar` 是「每抽 10 张给多少」，不是立刻给；
    ///   · **友谊 <c>Friendship</c>**：反编译是
    ///     `PowerCmd.Apply&lt;FriendshipPower&gt;(…, DynamicVars.Energy.BaseValue, …)`，而
    ///     `FriendshipPower` 只实现 `ModifyMaxEnergy => amount + Amount` —— 它涨的是**每回合的能量上限**，
    ///     不是当场回 1 费。（用户 2026-10-29：灾厄骨第 6 回合用 2 费打出了
    ///     友谊 + 出击 + **护卫** 三张 1 费牌；剧本写的是「护卫没费」，那点凭空多出来的费就是它。）
    /// （鬼火 <c>Wisp</c> 那种 `PlayerCmd.GainEnergy(DynamicVars.Energy.IntValue, owner)` 才是立刻回能，不在此列。）
    ///
    /// 同一份判据同时被**规划期**和**出牌期**用（`CharBossMonster` 的「回能 +N」），
    /// 所以这里加一条，两边就一起对齐了。
    /// </summary>
    internal static bool DeferredEnergyCard(CardModel card)
    {
        string entry = SafeEntry(card);
        return entry == "DELAY" || entry == "CHARGE_BATTERY" || entry == "AUTOMATION"
               || entry == "FRIENDSHIP"
               // ★ 2026-11-10（三层「抉择储」，用户实测第 9 / 10 回合）：
               //   · 汇流 `Convergence`：本回合保留手牌，**下个回合**获得 1 能量；
               //   · 淬炼刀刃 `RefineBlade`：铸造之后**下个回合**获得 1 能量。
               //   不排除的话规划期会当成立刻回 1 费 ⇒ 该回合最后那张「隐秘藏品」被画成还能打。
               || entry == "CONVERGENCE" || entry == "REFINE_BLADE"
// ★★ v0.2.1507（用户 2026-12-20：根除骨 **7/3 能量**，`ERADICATE` 打出 `10×7`）：
//   「死亡之舞」（`DanseMacabre`，亡灵契约师）的 `DynamicVars` 里也有一个 `EnergyVar(2)`，
//   但那是**「每当你打出一张耗能 ≥ N 的牌」的门槛值**，不是「打出就回 2 费」
//   （反编译 `DanseMacabrePower.AfterCardPlayed`：`card.EnergyCost.GetResolved() >= EnergyVar.Amount`
//     → `CreatureCmd.GainBlock(...)`，给的是格挡）。
//   而我们的「回能」补偿对**任何**带 `Energy` 变量的牌都 +N（本意是给「祭品」那种牌）
//   ⇒ 她每打一张死亡之舞凭空多 2 费；根除骨身上还有**冰淇淋**（多余能量留到下回合）
//   ⇒ 那 2 点被存下来 ⇒ 第 3 回合 3 + 4 = **7 费**、X 费的根除打 7 段。
|| entry == "DANSE_MACABRE"
// ★★ v0.2.1623（用户 2026-12-25 联机实测：「黑球机**不击杀老鼠也能打双持和缓冲**（按理说他没能量）」）：
//   「分离」`Sunder` 的 `DynamicVars` 里有一个 `EnergyVar(3)`，但反编译
//   `Sunder.OnPlay` 写着：**只有 `WasTargetKilled` 时才 `PlayerCmd.GainEnergy(DynamicVars.Energy.IntValue, Owner)`**
//   （原版 Fatal）。可这里有两条「通用回能」都只看变量不看条件：
//     ① 规划期 `energy += ReadVar(card,"Energy")`；② 出牌后 `pcs.Energy += addE` 那笔补偿。
//   ⇒ 黑球机每一手「分离」都凭空 +3 能量，于是后面的双持(1) / 缓冲+(2) 照样打得出来
//   （日志实证：`DEFECT_BOSS turn 2 … 分离**打不死**双尾鼠（26 < 53）⇒ 不记那 +3` 之后，
//     计划里却仍是「打 [SUNDER,DUAL_WIELD,BUFFER] 余费=0」——因为那 +3 又从通用那条路进来了）。
//   归到这张表里之后：那 +3 只由 `BossScriptPlanner` 的 SUNDER 分支按「这一下能不能真的打死老鼠」记一次，
//   实际出手时由原版自己 `GainEnergy`（打死了才给）⇒ 预告与实战一致。
|| entry == "SUNDER";
    }

    /// <summary>这张牌的 `Stars` 变量是「**下回合**获得」而不是现在就到手（汇流）。</summary>
    internal static bool DeferredStarCard(CardModel card)
    {
        try { return SafeEntry(card) == "CONVERGENCE"; }
        catch { return false; }
    }

    /// <summary>这张牌是 **X 星费牌**（把身上所有辉星花光，段数 = 花掉的星数；星尘 `Stardust`）。</summary>
    internal static bool IsStarXCost(CardModel card)
    {
        try { return card.HasStarCostX; }
        catch { return false; }
    }

    internal static bool HasPower<TPower>(CharBossMonster boss) where TPower : PowerModel
    {
        try { return boss.Creature?.GetPower<TPower>() != null; }
        catch { return false; }
    }

    /// <summary>读一张牌的某个动态变量（BaseValue）。</summary>
    private static decimal ReadVar(MegaCrit.Sts2.Core.Models.CardModel card, string key)
    {
        try
        {
            if (card.DynamicVars.TryGetValue(key, out var v) && v != null) return v.BaseValue;
        }
        catch { /* 忽略 */ }
        return 0m;
    }

    /// <summary>读卡的某个 DynamicVar（读不到用 <paramref name="fallback"/>）。</summary>
    internal static double ReadVarOr(CardModel? card, string key, double fallback)
    {
        try
        {
            if (card == null) return fallback;
            return card.DynamicVars.TryGetValue(key, out var v) && v != null
                ? (double)v.BaseValue
                : fallback;
        }
        catch { return fallback; }
    }

    /// <summary>读一组 DynamicVars 里的某个键（读不到用 <paramref name="fallback"/>）。</summary>
    internal static double ReadVarOr(MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVarSet? vars, string key, double fallback)
    {
        try
        {
            if (vars == null) return fallback;
            return vars.TryGetValue(key, out var v) && v != null ? (double)v.BaseValue : fallback;
        }
        catch { return fallback; }
    }

    /// <summary>她身上有没有某件遗物（按 Id.Entry 判）。</summary>
    internal static bool HasRelicOf(Monsters.CharBossMonster? boss, string entry) => FindRelic(boss, entry) != null;

    /// <summary>找她身上的某件遗物（找不到返回 null）。</summary>
    internal static MegaCrit.Sts2.Core.Models.RelicModel? FindRelic(Monsters.CharBossMonster? boss, string entry)
    {
        try
        {
            var relics = boss?.Shadow?.Relics;
            if (relics != null)
            {
                for (int i = 0; i < relics.Count; i++)
                {
                    var relic = relics[i];
                    if (relic == null) continue;
                    string e;
                    try { e = relic.Id.Entry; } catch { continue; }
                    if (string.Equals(e, entry, StringComparison.Ordinal)) return relic;
                }
                return null;
            }
            // ★★ v0.2.1548（用户 2026-12-22：「把这个和局内那个（意图状态机模组）**同步**，
            //   保证这两个地方显示的东西是相同的」）：
            //   设置界面的悬停预览**没有影子玩家**（`Shadow == null`）⇒ 原来这里一律 null ⇒
            //   手里剑 / 烘焙手套 / 迷你储君 / 镀金缆线 / 烟囱 这些**靠遗物的跨回合加成**在预览里全丢了
            //   （用户截图：根除骨的力量 / 手里剑没算进去）。
            //   现在改成从「**这套设计这一档的遗物清单**」（`Def.RelicsForAct`）里按 entry 找，
            //   和战斗里拿到的是同一件遗物（同一个 `DynamicVars`）。
            if (Core.IntentGraphCompat.PreviewNoCreature) return PreviewRelic(boss, entry);
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── 预览用的遗物实例（按类型缓存，免得每次建图都新建一遍）──────────────
    private static readonly Dictionary<Type, MegaCrit.Sts2.Core.Models.RelicModel?> _previewRelics = new();

    private static MegaCrit.Sts2.Core.Models.RelicModel? PreviewRelic(Monsters.CharBossMonster? boss, string entry)
    {
        try
        {
            var def = boss?.Def;
            if (def == null) return null;
            var list = def.RelicsForAct(boss!.ActIndex);
            if (list == null) return null;
            foreach (var t in list)
            {
                if (t == null) continue;
                try
                {
                    var id = MegaCrit.Sts2.Core.Models.ModelDb.GetId(t);
                    if (id == null || !string.Equals(id.Entry, entry, StringComparison.Ordinal)) continue;
                    if (_previewRelics.TryGetValue(t, out var cached)) return cached;
                    var canonical = MegaCrit.Sts2.Core.Models.ModelDb.GetById<MegaCrit.Sts2.Core.Models.RelicModel>(id);
                    var inst = canonical?.ToMutable();
                    _previewRelics[t] = inst;
                    return inst;
                }
                catch { /* 单件认不出来就跳过 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
    /// <summary>
    /// 「**即将被打出的牌**」的意图预览 —— 惊逃 / 奇巧 / 彼岸咆哮这三种「特殊打出方式」统一走这里。
    ///
    /// 用户 2026-11-02：
    /// > 「你让惊逃、奇巧、彼岸咆哮这些特殊打出方式的伤害和普通出牌的伤害预览计算方式对齐
    /// >  （你仍可以把他们分成不同的类）。比如这里，按照打出卡牌的预览计算方式是对的，
    /// >  而惊逃的计算方式就是错的（进阶 9~10 升级预备打击，预备打击+ 会提供 4 点临时力量而非 3 点）。」
    ///
    /// 所以：**参数口径与「她自己出牌」那条完全一致**（`pendingDrop` / `pendingRise` /
    /// `extraDamage: inTurnStrength` / `extraHits: 0`），只有「本条路径特有的东西」（X 费段数、
    /// 全身撞击的格挡、爪击成长…）才留各自的分支里。
    /// ⚠ 以前三条路径各写一份参数，`inTurnStrength` 的取法一旦不同就会出现
    /// 「同一张打击，计划里 10、惊逃里 9」这种对不上的情况。
    /// </summary>
    private static List<MegaCrit.Sts2.Core.MonsterMoves.Intents.AbstractIntent> PreviewIntents(
        CardModel card, MegaCrit.Sts2.Core.Entities.Creatures.Creature target,
        int pendingDrop, int pendingRise, int inTurnStrength)
    {
        return BossIntentBuilder.IntentsFor(card, target, pendingDrop, pendingRise,
            extraDamage: 0, extraHits: 0, strengthBonus: inTurnStrength);
    }
    /// <summary>她身上有没有「必备工具」（每回合开始抽 1 丢 1 —— 那份弃牌要算进铭记死亡）。</summary>
    internal static bool HasToolsOfTrade(Monsters.CharBossMonster? boss)
    {
        try
        {
            var powers = boss?.Creature?.Powers;
            if (powers == null) return false;
            foreach (var p in powers)
            {
                string entry;
                try { entry = p?.Id.Entry ?? string.Empty; } catch { continue; }
                if (entry.Contains("TOOLS_OF_THE_TRADE")) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static string SafeEntry(CardModel card)
    {
        try { return card.Id.Entry; }
        catch { return string.Empty; }
    }

    /// <summary>剧本里那一项**声明的类型**对应的模型 entry（不构造卡实例，快且不会失败）。</summary>
    private static string EntryOfScriptType(Type? cardType)
    {
        try
        {
            if (cardType == null) return string.Empty;
            return ModelDb.GetId(cardType)?.Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    internal static bool IsBlade(CardModel card)
        => SafeEntry(card) == "SOVEREIGN_BLADE";

    /// <summary>
    /// **砂忍她下一个回合动手时身上会有多少沙壁**（= 「水之砂暴」的伤害基数）。
    ///
    /// 照作者（虚空大队友）`SandWall.AfterPlayerTurnStart`：她自己回合开始**先按层数获得格挡**、再衰减 ——
    /// 有「寒砂碧泪凝」（`BuildSandWallPower`）只掉 1 层，否则减半（`Amount - Amount / 2`）。
    /// 玩家回合里 sabi 还会因为玩家打穿而 −1 层 ⇒ 规划期只是「此刻往后推一回合」的值，
    /// 出牌期的意图每帧由 `LiveDelegateSingleAttackIntent` 现场重读。
    /// </summary>
    internal static int SandWallAtHerTurn(MegaCrit.Sts2.Core.Entities.Creatures.Creature? creature)
    {
        int now = Powers.SandSabiPower.SandWallAmount(creature);
        bool onlyOne = false;
        try
        {
            if (creature != null)
            {
                foreach (var p in creature.Powers)
                {
                    if (p == null) continue;
                    if (p.GetType().Name == "BuildSandWallPower") { onlyOne = true; break; }
                }
            }
        }
        catch { /* 忽略 */ }
        return onlyOne ? Math.Max(0, now - 1) : Math.Max(0, now - now / 2);
    }

    /// <summary>
    /// 「罗汉手」（`LEX_NINJA2_CARD_MONK_HAND`）的忍术会**先**给一笔格挡（6 点，升级 9），
    /// 而它的伤害 = 出牌时的格挡 ⇒ 这笔格挡要算进伤害预览（用户 2026-12-17）。
    /// 只在「这次忍术付得起」时算：蕾克拉 &gt;= 1（它的忍术费用是 1）。
    /// </summary>
    private static int MonkHandNinjutsuBlock(CardModel card)
    {
        try
        {
            var shadow = (card?.Owner) ?? null;
            if (shadow == null) return 0;
            int kela = Core.NinjaKela.ReadKela(shadow);
            if (kela < 1) return 0;              // 付不起忍术 ⇒ 没有那笔格挡
            int block = (int)System.Math.Floor(Core.BossIntentBuilder.VarOf(card!, "Block", 6m));
            return block > 0 ? block : 6;
        }
        catch { return 0; }
    }

    /// <summary>这张牌是不是 X 费牌（根除）：X 的值 = 打出时花掉的全部剩余能量。</summary>
    internal static int XHitBonus(CardModel card, int cost)
    {
        try
        {
            // 判定只能问 EnergyCost.CostsX ——卡牌上的 HasEnergyCostX 是 protected，mod 里访问不到。
            if (!card.EnergyCost.CostsX) return 0;
            // ⚠ 2026-11-10（用户：「第 13 回合只有两费，崇拜花了一费，天际钻头应该只有一段伤害」）：
            //   以前**优先**用 `ResolveEnergyXValue()`（它读的是「已经捕获的 X」）——
            //   写在意图重算那一刻，这个值可能是上一张牌 / 上一次捕获留下的
            //   ⇒ 明明这一回合只剩 1 费，画面却是 2 段。现在反过来：**规划期算出来的 `cost`
            //   优先**（它才是「出手那一刻的剩余能量」），只有 `cost <= 0`（重算路径没给）才退回
            //   `ResolveEnergyXValue()`，而且要求它自己也 > 0。
            // ★★ v0.2.1582（用户 2026-12-23 截图：完美打击花光 2 费之后，两张 X 费「根除」预览仍是 15×3，
            //   实际打出来段数为 0）：
            //   以前 `cost <= 0` 一律退回 `ResolveEnergyXValue()` —— 而那是**上一张牌/上一次捕获**留下的
            //   陈旧值（`CardCmd.AutoPlay` 里 `CapturedXValue = pcs.Energy`）⇒ 能量已经花光的 X 费牌
            //   预览还是有好几段。现在**只有「调用方没给 cost」（负数哨兵）才退回**；
            //   `cost == 0` 是「出手那一刻确实一点能量都没有」⇒ X=0 ⇒ 0 段。
            int x = cost;
            if (x < 0)
            {
                try { x = card.ResolveEnergyXValue(); } catch { x = 0; }
            }
            x = Math.Max(0, x);
            // 天际钻头「X≥4 时 X 翻倍」由 `IntentsFor` 自己按 `xHits` 还原 X 再处理段数。
            return Math.Max(0, x - 1);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 「重压」（Flatten）的免费条件：**只要本回合奥斯提已经攻击过，它就是 0 费**。
    /// 原版实现（<c>Flatten.AfterAttack</c>）：<c>Attacker == Owner.Osty</c> → <c>EnergyCost.SetThisTurn(0)</c>；
    /// <c>AfterCardEnteredCombat</c> 里若本回合奥斯提已经攻击过，进手牌时也直接变 0 费。
    /// 戳击（Poke）／出击（Unleash）都是 <c>FromOsty</c> 出伤 → 打完之后重压就是 0 费，规划期必须记账
    /// （用户实测：第 7 回合戳击打完重压变 0 费却没打出去）。
    ///
    /// ★ v0.2.339（用户 2026-11-03：「第二回合猛晃和增生应该打出，因为重压在**紧追不放**打出后为 0 费」）：
    ///   这张表以前只有戳击/重压/出击/碎骨，**漏了「紧追不放」（SicEm）、「猛晃」（Rattle）、
    ///   「击掌」（HighFive）、「响指」（Snap）** —— 它们同样是 `<c>OstyDamage</c>` 变量、
    ///   同样由奥斯提出手，可规划期没被算成「奥斯提攻击过」⇒ 重压仍按 2 费记账 ⇒
    ///   后面的猛晃/增生因「费不够」被跳过（用户实测）。
    ///   现在改成**数据判据**：只要这张牌带 <c>OstyDamage</c> 变量就算（<see cref="BossDamagePredictor.HasVar"/>），
    ///   以后原版再加新的奥斯提攻击牌也不用改这里。剩下两张不走 OstyDamage 的（出击 / 碎骨）由名单兜底。
    /// </summary>
    private static readonly HashSet<string> OstyAttackEntries = new(StringComparer.Ordinal)
    {
        "UNLEASH", "BONE_SHARDS",   // 用 CalculatedDamage / 别的变量出伤，不带 OstyDamage
    };

    internal static bool CostsNothingWithOsty(CardModel card)
        => SafeEntry(card) == "FLATTEN";

    internal static bool IsOstyAttack(CardModel card)
    {
        try
        {
            if (OstyAttackEntries.Contains(SafeEntry(card))) return true;
            return BossDamagePredictor.HasVar(card, "OstyDamage");
        }
        catch { return false; }
    }

    /// <summary>
    /// 这张牌打出时会**生成几张牌**（超质量体的加伤按「生成过的牌数 × 4」算，规划期要能预告）。
    /// 数据上能看出来的：君权自授 / 发现 = 1 张；光谱偏移 = 它的 <c>Cards</c> 变量（每回合开始加 N 张）。
    /// </summary>
    private static int GeneratedBy(CardModel card)
    {
        var entry = SafeEntry(card);
        if (entry == "MANIFEST_AUTHORITY" || entry == "DISCOVERY") return 1;
        if (entry == "SPECTRUM_SHIFT") return Math.Max(0, (int)Math.Round(ReadVar(card, "Cards")));
        return 0;
    }

    /// <summary>
    /// 这张牌会给奥斯提加多少生命 —— 统一委托给 <see cref="BossDamagePredictor.OstyHpGainOf"/>：
    /// 召唤牌取 `Summon` 变量，「灵魂」在她有「吞噬生命」时取 `DevourLifePower.Amount`。
    /// 只有「出击」的伤害公式吃奥斯提生命（<c>CalculationBase + ExtraDamage × 奥斯提生命</c>），
    /// 所以这个数只用来补出击的预览。
    /// </summary>
    private static int OstyHpGainOf(CardModel card, CharBossMonster boss)
        => BossDamagePredictor.OstyHpGainOf(card, boss);

    /// <summary>「出击」每一张对应的「1 × 奥斯提生命」系数（ExtraDamage）；其它牌返回 0。</summary>
    internal static int XtraOstyHpBonus(CardModel card)
    {
        try
        {
            if (!BossDamagePredictor.HasVar(card, "ExtraDamage")) return 0;
            if (!BossDamagePredictor.HasVar(card, "OstyDamage") && SafeEntry(card) != "UNLEASH") return 0;
            return Math.Max(0, (int)Math.Round(ReadVar(card, "ExtraDamage")));
        }
        catch { return 0; }
    }

    /// <summary>
    /// 他**回合开始**会到账的格挡 —— 给「全身撞击」的意图用。
    ///
    /// 为什么需要：格挡在**他自己回合开始**清空，所以玩家回合里看到的格挡数并不等于他出手时的格挡。
    /// 目前两处：
    ///   · 「绯红披风」`CrimsonMantlePower` —— 反编译：`AfterPlayerTurnStart` → `CreatureCmd.GainBlock(owner, Amount)`；
    ///   · 「自成型黏土」`SelfFormingClayPower` —— 遗物每次**未格挡伤害 +3 层**，回合开始按层数给格挡
    ///     （放血战一直在自伤/被打，这笔通常不小）。
    /// 以后若再加「回合开始给格挡」的牌/遗物，在这里补一行即可。
    /// </summary>
    internal static int TurnStartBlockOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature? creature)
    {
        if (creature == null) return 0;
        int block = 0;
        try { block += Math.Max(0, creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.CrimsonMantlePower>()); }
        catch { /* 没有这层 power */ }
        try { block += Math.Max(0, creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.SelfFormingClayPower>()); }
        catch { /* 没有这层 power */ }
        // ★ v0.2.1012（用户 2026-11-30：「全身撞击没有考虑他的格挡，是不是只算了本回合的？
        //   但他还有壁垒，会保留上回合的格挡」）：壁垒 <c>BarricadePower</c> 重写了
        //   `ShouldClearBlock(Creature)` ⇒ 她的格挡在**自己回合开始时不清空**，上回合攒下的那笔
        //   会一直留到出「全身撞击」的那一刻。所以带壁垒时，回合开始的格挡 =
        //   她此刻身上的格挡 + 回合开始才到账的那几层（绛红披风 / 自成粘土）。
        try
        {
            if (creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.BarricadePower>() != null)
                block += Math.Max(0, creature.Block);
        }
        catch { /* 没有壁垒这层 power */ }
        return block;
    }

    /// <summary>这张牌打出时会给自己多少格挡（`BlockVar.BaseValue`；没有就 0）。</summary>
    internal static int BlockGainOf(CardModel card)
    {
        try { return Math.Max(0, (int)Math.Round(ReadVar(card, "Block"))); }
        catch { return 0; }
    }
    /// <summary>她有没有象牙麻将牌（IvoryTile）—— 耗能 ≥3 的牌打出后回 1 费。</summary>
    internal static bool HasIvoryTile(CharBossMonster boss)
    {
        try
        {
            var relics = boss.Shadow?.Relics;
            if (relics == null) return false;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic == null) continue;
                if (relic.Id.Entry == "IVORY_TILE") return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// 熔炉（<c>FurnacePower</c>）在他**回合开始**铸造的量 —— 规划发生在玩家回合开始前，
    /// 那笔还没进君王之剑的卡面，所以要自己加到意图里（用户要求：意图能提前算上熔炉的铸造）。
    /// </summary>
    public static int PendingFurnaceForge(CharBossMonster boss)
    {
        try
        {
            var power = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.FurnacePower>();
            if (power == null) return 0;
            return Math.Max(0, (int)Math.Round((double)power.Amount));
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张仆从牌在**这一手**会不会是「召唤」（而不是原版的伤害/格挡）。
    /// 规则（用户 2026-11-05）：仆从数不足 2 就改为召唤 ⇒ 按剧本顺序累加，前两张仆从牌是召唤。
    /// </summary>
    internal static bool IsMinionSummonHere(CardModel? card, Monsters.CharBossMonster boss, ref int planned)
    {
        try
        {
            if (card == null) return false;
            string entry = SafeEntry(card);
            if (entry != "MINION_STRIKE" && entry != "MINION_DIVE_BOMB" && entry != "MINION_SACRIFICE") return false;
            if (boss.Creature?.GetPower<Powers.BossCallToArmsPower>() == null) return false;
            if (planned >= Powers.BossCallToArmsPower.MinionCapNow) return false;
            planned++;
            return true;
        }
        catch { return false; }
    }

    /// <summary>他身上「群蛇形态」的层数（= 每打出一张牌对随机敌人造成多少伤害）；没有就是 0。</summary>
    internal static int SerpentStacksOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature? boss)
    {
        if (boss == null) return 0;
        try { return Math.Max(0, boss.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.SerpentFormPower>()); }
        catch { return 0; }
    }

    /// <summary>
    /// 「群蛇形态」这张牌自己会给多少层（= 之后每张牌打多少）。牌面上是 `PowerVar&lt;SerpentFormPower&gt;`，
    /// key 可能是 `SerpentForm` 或 `SerpentFormPower` ⇒ 两个都试，读不到就当 0（非这张牌）。
    /// </summary>
    internal static int SerpentGainOf(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card == null) return 0;
        try
        {
            int byKey = (int)Math.Round(ReadVar(card, "SerpentForm"));
            if (byKey <= 0) byKey = (int)Math.Round(ReadVar(card, "SerpentFormPower"));
            return Math.Max(0, byKey);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 本回合还剩几张「回响形态」的重打额度（`EchoFormPower.Amount` = 每回合前几张牌会被打出两次）。
    /// 没有这层 power 就是 0。
    /// </summary>
    internal static int EchoFormCardsLeft(CharBossMonster boss)
    {
        try
        {
            var echo = boss?.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.EchoFormPower>();
            if (echo == null) return 0;
            return Math.Max(0, (int)Math.Round((double)echo.Amount));
        }
        catch { return 0; }
    }
    /// <summary>
    /// ★ v0.2.1592 / v0.2.1600：这张牌会给多少**临时力量**（`FlexPotionPower`，辣翅那种）。
    /// 实现已挪到 <see cref="BossDamagePredictor.FlexPotionStrengthOf"/>，让「重算」和「撤回」也能用同一把尺子。
    /// </summary>
    private static int FlexPotionStrengthOf(CardModel? card) => BossDamagePredictor.FlexPotionStrengthOf(card);

}