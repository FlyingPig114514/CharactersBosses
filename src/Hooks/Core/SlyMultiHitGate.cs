using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// ★★★ v0.2.1257（用户原话，逐字）：
/// <code>
/// 「玩家打出攻击牌使她**用奇巧打出连续反弹**时，只要玩家手速够快打出**防御**牌，
///   就能用刚获得的格挡挡住连续反弹的**后面几段伤害**，我推测这极易引发多人不同步。修复一下」
/// </code>
///
/// ═══════════════════════════════════════════════════════════════════════
/// 一、根因（**已用反编译核实**，不是猜的）
///
///   · **连续反弹 `Ricochet`**（`MegaCrit.Sts2.Core.Models.Cards.Ricochet`，2 费、`TargetType.RandomEnemy`、
///     关键字 `CardKeyword.Sly`（奇巧）、`CanonicalVars = DamageVar(3, Move) + RepeatVar(4)`）：
///     `OnPlay` 只有**一句** ——
///     <code>DamageCmd.Attack(Damage).WithHitCount(Repeat.IntValue).FromCard(card, cardPlay)
///           .TargetingRandomOpponents(CombatState).WithHitFx("vfx/vfx_attack_slash").Execute(choiceContext)</code>
///     ⇒ 原版**确实**是「一次 `Execute()` 承下全部段数」（用户问的那句「`WithHitCount` 是否本来就是一次链」：
///       **是**），所以「把 4 段拆成 4 次调用」这件事**原版没有**，我们也**不需要**去改原版。
///   · 但 `AttackCommand.Execute`（反编译 `AttackCommand.cs:969-1126`）是：
///     <code>
///     decimal attackCount = Hook.ModifyAttackHitCount(combatState, this, _hitCount);
///     for (int i = 0; i &lt; attackCount; i++) {
///         await Cmd.CustomScaledWait(_waitBeforeHit[0], _waitBeforeHit[1]);   // ← 每段之间**让出帧**
///         ...
///         await CreatureCmd.Damage(choiceContext2, ..., amount, ...);          // ← 每段一次 await
///     }
///     </code>
///     ⇒ **段与段之间是异步让出的**（那是原版多段攻击的演出节奏），不是一条不让出控制权的链。
///   · 她的奇巧自动打出是我们在 `BossPiles.FireDiscarded` 里**fire-and-forget** 起的
///     （`_ = CardCmd.AutoPlay(...)`，`BossPiles.cs:688`）—— 它**不在 `ActionQueue` 里**，
///     而真人玩家出牌是**进队列**的 ⇒ 段间那几次 await 里，玩家那张「防御」**真的能在中间结算**
///     （一人一句 `CreatureCmd.GainBlock`）⇒ 后几段伤害被刚拿到的格挡吃掉。
///   · 联机里为什么危险：每个客户端各自跑同一条 `AfterCardPlayed` 钩子 → 各自起这条自动出牌链，
///     但**帧时序不同** ⇒ 「玩家的防御插在第 2 段与第 3 段之间」这件事在**一端成立、另一端不成立**
///     ⇒ 格挡 / 血量当场分叉（和 v0.2.1170 / v0.2.1173 是同一种病）。
///
/// 二、修法（**只针对我们这只 Boss 的多段奇巧自动出牌**，原版行为一个字节没动）
///
///   **闸门 = 原版自己的 `CombatManager.PlayerActionsDisabled`**（`NPlayerHand.CanPlayCards()`
///   → `AreCardActionsAllowed()` → `!CombatManager.Instance.PlayerActionsDisabled`，反编译
///   `NPlayerHand.cs:1116-1140`）。我们在**它的 getter 上挂 postfix**，闸门关着时把结果改成 `true`
///   ⇒ 玩家点牌 / 拖牌 / 快捷键 **一律进不去 `StartCardPlay`**（不只是「点了没用」——
///   连 `PlayCardAction` 都不会产生，所以**不会**往同步动作流里塞任何东西）。
///
///   **开关点（用户要求的「两端同一逻辑时点」）**：
///     · **开** = `CardCmd.AutoPlay(...)` 被调用的那一刻（`BossPiles.FireDiscarded`，判据是
///       「这张奇巧牌是多段攻击」= `Repeat > 1`，目前只有连续反弹，升级后 4→5 段）；
///     · **关** = **同一条 await 链的 `Task.IsCompleted`**（每帧看一次，见 <see cref="Tick"/>）。
///     ⇒ 两个端点都是**同一条 await 链**上的同步状态（链的起、链的止），**没有任何墙钟**、
///       也没有「等 N 毫秒」。两端各自跑同一条链 ⇒ 两端各自的开关点一一对应
///       （哪怕两端的绝对时刻差几帧，判据仍然都是「这条链跑完了没有」）。
///
///   **为什么两端一定一致**：闸门里那个 bool 是**本机纯显示/输入闸**，
///   `get_PlayerActionsDisabled` 的返回值**不进任何校验和、不改任何战斗状态**。
///   它拦下来的是「本机玩家此刻按下的一次出牌」—— 拦住了就**没有** `PlayCardAction` 产生，
///   于是同步动作流里少一条动作；放行了就产生一条**两端都会按同一个顺序结算**的正常动作。
///   换句话说：闸门只能决定「玩家这一次按下去算不算数」，**不会**制造两端不同的状态。
///   反过来说，没有这道闸门时那笔「防御」会插进**两个端点不同的段间位置** ⇒ 才是真分叉。
///
///   **刻意不做的事**（用户要求「确认这不是把她的其它牌（单段/群体）也一起改坏」）：
///     · 只对**奇巧（`CardKeyword.Sly`）** 且 **多段（`Repeat > 1`）** 的自动出牌开闸门
///       ⇒ 翻越撑击（7 群体，单段）/ 铭记死亡（19 单段）/ 触不可及（技能）**完全不受影响**；
///     · 不碰原版 `AttackCommand` / `Ricochet` / `CardCmd.AutoPlay`；
///     · 她**自己回合**里打的牌（`PlayOne` 那条队列入队路径）**不受影响** —— 那条本来就在
///       `PlayerActionsDisabled` 的语义里（她的回合玩家本来就不能行动）。
/// ═══════════════════════════════════════════════════════════════════════
internal static class SlyMultiHitGate
{
    /// <summary>正在结算的多段自动出牌链（null = 没有）。</summary>
    private static Task? _chain;

    /// <summary>闸门是否关着（= 本机玩家不可行动）。</summary>
    private static bool _closed;

    private static string _entry = string.Empty;
    private static int _hits;
    private static int _logs;

    /// <summary>闸门关着 = 本机玩家此刻点不出牌（`PlayerActionsDisabled` 的 getter 被改成 true）。</summary>
    internal static bool GateClosed
    {
        get
        {
            try { Tick(); } catch { /* 纯闸门 */ }
            return _closed;
        }
    }

    /// <summary>
    /// 一张奇巧牌会被自动打出几段（`Repeat` 动态变量；读不到 / 没有 `Repeat` 就按 1 段）。
    /// 连续反弹（`Ricochet`）的 `CanonicalVars` 是 `DamageVar(3, Move) + RepeatVar(4)`
    /// ⇒ 未升级 4 段、进阶 9 升级后 5 段。
    /// </summary>
    internal static int HitCountOf(CardModel? card)
    {
        try
        {
            var vars = card?.DynamicVars;
            if (vars == null) return 1;
            var v = vars["Repeat"];
            if (v == null) return 1;
            int n = (int)Math.Round((double)v.BaseValue);
            return Math.Max(1, n);
        }
        catch { return 1; }
    }

    /// <summary>
    /// 开始一次奇巧自动打出。<paramref name="chain"/> = 原版 `CardCmd.AutoPlay(...)` 返回的那条 Task；
    /// <paramref name="hits"/> &gt; 1 才真的关闸门（单段 / 群体 / 技能牌一律直接放过去）。
    /// </summary>
    internal static void Begin(Task? chain, string entry, int hits)
    {
        try
        {
            if (chain == null || hits <= 1) return;
            _chain = chain;
            _entry = entry ?? "?";
            _hits = hits;
            _closed = true;
            if (_logs++ < 40)
            {
                Logger.Log($"[CharBoss] 连续反弹：{_entry} {_hits} 段开始一次性结算" +
                           "（段间不让玩家行动；闸门=原版 PlayerActionsDisabled，开关点=本条 await 链的起止，不用墙钟）");
            }
        }
        catch { /* 纯闸门 */ }
    }

    /// <summary>
    /// 每帧（`BossFrameTick.Tick` 调）：链跑完 ⇒ 开闸门。
    /// 判据是**这条 await 链自己的完成状态**（`IsCompleted`），不是计时器。
    /// </summary>
    internal static void Tick()
    {
        try
        {
            if (!_closed) return;
            var chain = _chain;
            if (chain != null && !chain.IsCompleted && !chain.IsFaulted && !chain.IsCanceled) return;

            _closed = false;
            _chain = null;
            if (_logs++ < 40)
            {
                Logger.Log($"[CharBoss] 连续反弹：{_hits} 段一次性结算完（段间不让玩家行动）" +
                           $"｜牌={_entry} 闸门已开（链 IsCompleted；两端同一个逻辑终点）");
            }
        }
        catch { /* 纯闸门 */ }
    }

    /// <summary>换局/离场时清干净（闸门必须开回来，否则玩家永远点不出牌）。</summary>
    internal static void Reset()
    {
        _closed = false;
        _chain = null;
        _entry = string.Empty;
        _hits = 0;
    }
}

/// <summary>
/// 闸门本体：把原版的 `CombatManager.PlayerActionsDisabled`（`private set`，我们**不改字段**）
/// 在 getter 上按 <see cref="SlyMultiHitGate.GateClosed"/> 改成 `true`。
///
/// 为什么改 getter 而不是改字段：这个 setter 是 `private`，而且它还会 `Invoke(PlayerActionsDisabledChanged)`
/// —— 我们去改字段等于伪造一次原版的状态切换；只改 getter 的返回值则是**纯输入闸**，
/// 原版的状态机一个字节没动，任何一端算出来的战斗状态都不受它影响。
/// </summary>
[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.PlayerActionsDisabled), MethodType.Getter)]
public static class SlyMultiHitPlayerGatePatch
{
    [HarmonyPostfix]
    public static void Postfix(ref bool __result)
    {
        try
        {
            if (SlyMultiHitGate.GateClosed) __result = true;
        }
        catch { /* 纯闸门 */ }
    }
}
