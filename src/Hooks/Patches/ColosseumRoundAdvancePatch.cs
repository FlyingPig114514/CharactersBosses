using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗兽场里的「战斗回合号」由我们兜底推进。**
///
/// ============ 反编译实证（0.113，行号见 `report`） ============
/// `CombatState.RoundNumber` 是**公共可写的自动属性**（`CombatState.cs:602-608`，
/// 构造里 `RoundNumber = 1`，`CombatState.cs:672`）。**全程序集里只有一处写它**：
/// <code>
/// // CombatManager.SwitchSides(CombatTurnState turnState)   ← CombatManager.cs:7501
/// if (State.CurrentSide == CombatSide.Player &amp;&amp; !extraTurn)
///     State.CurrentSide = CombatSide.Enemy;                  // 不推进
/// else
/// {
///     State.CurrentSide = CombatSide.Player;
///     if (!extraTurn) State.RoundNumber++;                   // ← :7537 唯一的 +1
///     foreach (p in Players) p.PlayerCombatState.IncrementTurnNumber();   // ← :7545
/// }
/// </code>
/// 也就是说：**「一轮」的计数只在「敌方侧 → 玩家侧」这一次换边里 +1**，
/// 而且 `PlayerCombatState.TurnNumber`（`PlayerCombatState.cs:49-55`，独立字段、
/// 只在 `IncrementTurnNumber()` 里 +1）**和它同一条语句块**。
///
/// 斗兽场里这一支可能整轮跑不到（它自己导演换边 / ping 结算），于是
/// **`RoundNumber` 与真人玩家的 `TurnNumber` 一起卡住**。这不是猜的 ——
/// 本模组自己那行诊断就能当证据（v0.2.1191 实机日志，20:56:53 与 20:57:37 两场）：
/// <code>
/// 准备回合重建：真人第 1 回合 → 她第 1 回合        ← 每场只出现一次
/// REGENT_BOSS：第 1 回合已经完整行动过 …          ← 之后每一轮都是「第 1 回合」
/// </code>
/// 真人玩家的 `TurnNumber` 一直停在 1 ⇒ 我们的 Boss 的 `PreparedRealTurn` 幂等闸门
/// 认为「还是同一个玩家回合」⇒ 整场不再重算计划 ⇒ 她只打第一手（用户报的 ③）。
///
/// ============ 本补丁怎么做 ============
/// <list type="number">
/// <item><b>Prefix</b>（`CombatManager.EndEnemyTurn`）：记下此刻的 `RoundNumber`。</item>
/// <item><b>Postfix</b>：把返回的 `Task` 包一层，等**敌方回合真正跑完**之后再对账。</item>
/// <item>对账规则（**绝不重复推进**）：<br/>
///   · 若 `RoundNumber` 已经变了 ⇒ **原版自己推进了** ⇒ 我们一个字节都不碰，只打一行诊断；<br/>
///   · 若没变 ⇒ 用原版 `SwitchSides` 那一支**同样的两步**补上
///     （`RoundNumber = n + 1` 且每个玩家 `IncrementTurnNumber()`），
///     并打 `[CharBoss] 竞技场回合推进：n → n+1`。</item>
/// <item>「一轮只推进一次」由 `Hook.AfterPlayerTurnStart` 的一个标记保证：
///   只有「玩家侧回合开始过」之后的那一次 `EndEnemyTurn` 才允许推进（斗兽场第 1 回合
///   会把敌方回合派**两次**，没有这个标记就会一轮跳两级）。</item>
/// </list>
///
/// ⚠ 判据全部挂在 <see cref="ArenaCompat.NoRealPlayers"/> 后面 ⇒ **正常对局一个字节都不变**。
/// ⚠ 和斗兽场自己的轮转不打架：它维护的是 `Orchestrator._clonesFirst` / `_monstersThatHaveActed`
///   （谁先谁后、谁这轮动过），**不读也不写** `CombatState.RoundNumber`
///   （`mvm.dll` 里 `RoundNumber` 的 15 处引用全是读：日志、结算参数、`IsFirstTurn() => RoundNumber &lt;= 1`
///   的投票闸门）⇒ 我们推进它不影响它的编排；反过来它是只读的，所以不会跟我们抢着 +1。
/// </summary>
[HarmonyPatch]
internal static class ColosseumRoundAdvancePatch
{
    /// <summary>上一场战斗的引用（换战斗 ⇒ 本补丁的所有记账清零）。</summary>
    private static ICombatState? _combat;

    /// <summary>「玩家侧回合开始过」⇒ 下一次 `EndEnemyTurn` 收尾时可以推进一次。</summary>
    private static bool _pendingAdvance;

    private static int _advanceLogs;
    private static int _vanillaLogs;
    private static int _errorLogs;

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    /// <summary>
    /// `private Task CombatManager.EndEnemyTurn(CombatTurnState)`。
    /// `CombatTurnState` 是内部类型 ⇒ 写死签名会编译不过，所以按「名字 + 返回 `Task`」挑
    /// （与 <see cref="ColosseumEndEnemyTurnGuardPatch"/> / <see cref="ArenaShoveConvertPatch"/> 同一套找法）。
    /// </summary>
    internal static MethodBase? TargetMethod()
    {
        try
        {
            foreach (var m in typeof(CombatManager).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Instance | BindingFlags.Static))
            {
                if (m.Name != "EndEnemyTurn") continue;
                if (m.ReturnType != typeof(Task)) continue;
                return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    [HarmonyPrefix]
    private static void Prefix(out int __state)
    {
        __state = -1;
        try
        {
            if (!ArenaCompat.NoRealPlayers) return;
            var live = LiveState();
            if (live == null) return;
            ResetIfNewCombat(live);
            __state = live.RoundNumber;
        }
        catch { __state = -1; }
    }

    [HarmonyPostfix]
    private static void Postfix(ref Task __result, int __state)
    {
        try
        {
            if (__result == null) return;
            if (__state < 0) return;                  // 不是竞技场 / 读不到回合号 ⇒ 不碰
            __result = AdvanceAfter(__result, __state);
        }
        catch { /* 绝不打断战斗 */ }
    }

    /// <summary>等敌方回合真正跑完再对账。**原任务的异常原样往上抛**（交给护栏/原版）。</summary>
    private static async Task AdvanceAfter(Task inner, int roundAtEnter)
    {
        try { await inner; }
        catch { throw; }

        try
        {
            if (!ArenaCompat.NoRealPlayers) return;

            var live = LiveState();
            if (live == null) return;
            ResetIfNewCombat(live);

            int now = live.RoundNumber;

            // ① 原版自己推进了 ⇒ 我们什么都不做（这就是「不重复推进」的硬保证）
            if (now != roundAtEnter)
            {
                _pendingAdvance = false;
                if (_vanillaLogs++ < 3)
                {
                    Logger.Log($"[CharBoss] 竞技场回合推进：原版自己已经推进（{roundAtEnter} → {now}）" +
                               "⇒ 本补丁不动它，绝不重复 +1");
                }
                return;
            }

            // ② 还没轮到「新的一轮」（玩家侧还没开始过）⇒ 这一轮不推
            //    （斗兽场第 1 回合会把敌方回合派两次，没有这道闸门会一轮跳两级）
            if (!_pendingAdvance) return;
            _pendingAdvance = false;

            int next = now + 1;
            live.RoundNumber = next;
            int bumped = BumpPlayerTurns(live, now);

            if (_advanceLogs++ < 40)
            {
                Logger.Log($"[CharBoss] 竞技场回合推进：{now} → {next}" +
                           $"（斗兽场里原版那条 Enemy→Player 的 +1 没跑到 ⇒ 我们照 `SwitchSides` 同一套补上；" +
                           $"同时把 {bumped} 个玩家的 TurnNumber 对齐）");
            }
        }
        catch (Exception e)
        {
            if (_errorLogs++ < 4) Logger.Log("[CharBoss] 竞技场回合推进失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 照抄原版 `SwitchSides` 的第二笔：`foreach (p in Players) p.PlayerCombatState.IncrementTurnNumber()`。
    ///
    /// ⚠ **必须一起补**：本模组 `CharBossMonster.PrepareTurn` 的幂等闸门用的是
    ///   「真人玩家的 `TurnNumber`」，只推 `RoundNumber` 的话她仍然认为「还是同一个玩家回合」⇒ ③ 不会好。
    /// 只在 `TurnNumber` 与旧回合号**一致**时才 +1（已经领先的不动 ⇒ 天然幂等）。
    /// </summary>
    private static int BumpPlayerTurns(ICombatState live, int oldRound)
    {
        int n = 0;
        try
        {
            var players = live.Players;
            if (players == null) return 0;
            for (int i = 0; i < players.Count; i++)
            {
                Player? p = players[i];
                if (p == null) continue;
                var pcs = p.PlayerCombatState;
                if (pcs == null) continue;
                if (pcs.TurnNumber != oldRound) continue;      // 已经领先/落后 ⇒ 不碰
                pcs.IncrementTurnNumber();
                n++;
            }
        }
        catch { /* 忽略 */ }
        return n;
    }

    private static CombatState? LiveState()
    {
        try { return CombatManager.Instance?.DebugOnlyGetState(); } catch { return null; }
    }

    private static void ResetIfNewCombat(ICombatState live)
    {
        if (ReferenceEquals(live, _combat)) return;
        _combat = live;
        _pendingAdvance = false;
        _advanceLogs = 0;
        _vanillaLogs = 0;
    }

    /// <summary>
    /// 「玩家侧回合开始过」的标记（`Hook.AfterPlayerTurnStart` 后置）。
    /// 只做一件事：允许**下一次** `EndEnemyTurn` 收尾时推进一次回合号。
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart))]
    internal static class PlayerTurnStartedPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ICombatState combatState, PlayerChoiceContext choiceContext, Player player)
        {
            try
            {
                if (!ArenaCompat.NoRealPlayers) return;
                var live = LiveState();
                if (live != null) ResetIfNewCombat(live);
                _pendingAdvance = true;         // 新的一轮开始了 ⇒ 这一轮结束时要 +1
            }
            catch { /* 忽略 */ }
        }
    }
}
