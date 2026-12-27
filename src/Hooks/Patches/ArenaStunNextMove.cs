using System;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;

namespace CharacterBosses.Patches;

/// <summary>
/// 竞技场里给**原版怪**上眩晕的**唯一正确写法**（v0.2.1702；用户 2026-12-26：
/// 「红蓝观在斗蛐蛐里把对面打晕之后战斗卡死」）。
///
/// ==================== 根因（`godot.log` 实证，不是猜的） ====================
/// <code>
/// [INFO]  [CricketFight] monster CORRUPT_HEART performing move STUNNED
/// [INFO]  [CricketFight] monster WATCHER_RUSHDOWN_BOSS performing move CHARBOSS_PLAY
/// [ERROR] Combat #1 turn loop died while its combat is in progress; the combat is stuck
///         until the room is restarted: System.InvalidOperationException: no valid state found: STUNNED
///   at MonsterMoveStateMachine.FindNextMoveState ← RollMove ← MonsterModel.RollMove
///   ← Creature.PrepareForNextTurn ← CombatManager.StartTurn ← StartCombatInternal
///   ← CombatManager.ExecuteEnemyTurn → EndEnemyTurn（换边之后的下一轮）
/// </code>
/// 我们以前写的是 `CreatureCmd.Stun(c, "STUNNED")`，而 `Creature.StunInternal` 的第二个参数
/// 是 **眩晕结束之后要回到哪一招**（`FollowUpStateId`），不是「眩晕态的 id」：
/// <code>
/// MoveState state = new MoveState("STUNNED", stunMove, new StunIntent()) {
///     FollowUpStateId = nextMoveId, MustPerformOnceBeforeTransitioning = true };
/// Monster.SetMoveImmediate(state);
/// </code>
/// 那个临时造出来的 `STUNNED` 招式**没有注册进** `MonsterMoveStateMachine.States`（`RegisterStates`
/// 只在状态机构造时跑一次）⇒ 眩晕那一手走完后，下一次 `RollMove`（原版在**玩家回合开始**给所有敌人
/// 掷招）里 `FindNextMoveState` 拿 `FollowUpStateId = "STUNNED"` 去查 `States` 查不到 ⇒ 抛
/// `no valid state found: STUNNED` ⇒ **整个回合循环的那个 Task 死掉** ⇒ 谁都不再动（看门狗报
/// 「战斗 N 秒没有任何推进」、`side=Player`）。
/// v0.2.1700 只是把 `"STUN_MOVE"` 改成 `"STUNNED"`，同一个坑一个样（日志里两条都出现过）。
///
/// ==================== 正确口径 ====================
/// 原版自己传的是 **null**：`StunInternal` 于是取 `StateLog.Last().Id`，也就是
/// 「眩晕完回到**被顶掉的那一招**」（那一招被推迟一个回合，招式表/内部计数器原样不动）。
/// 这里照抄这个口径，并额外要求那个 id **必须在 `States` 里注册过**；
/// 万一读不到合法 id ⇒ **宁可不眩晕**（打一行日志），绝不把回合循环打挂。
/// </summary>
internal static class ArenaStunNextMove
{
    private static int _logs;
    private static int _skipLogs;

    /// <summary>
    /// 眩晕这只**原版怪**（它当前这一手会被 `STUNNED` 顶掉，下一回合回到本来那一招）。
    /// 返回是否真的眩晕了；拿不到合法的「晕完之后回哪一招」时返回 false 且**什么都不做**。
    /// ⚠ 别拿我们的 <see cref="Monsters.CharBossMonster"/> 进来 —— 它们的移动状态机是自己那套，
    ///   要打断请走 `CharBossMonster.RequestInterrupt` / `CharBossMonster.ApplyPendingStunIfAny`。
    /// </summary>
    internal static bool TryStun(Creature? creature)
    {
        try
        {
            if (creature?.Monster == null) return false;
            if (creature.Monster is Monsters.CharBossMonster) return false;

            string? next = FollowUpMoveId(creature);
            if (next == null)
            {
                if (_skipLogs++ < 12)
                {
                    Logger.Log($"[CharBoss] 眩晕：{SafeName(creature)} 找不到「晕完之后回哪一招」" +
                               "（状态机里没有注册过的招式 id）⇒ 这一只**不眩晕**，" +
                               "免得下一轮 RollMove 抛 no valid state found 把回合循环打挂");
                }
                return false;
            }

            // 第二个参数 = `FollowUpStateId`（晕完之后回到哪一招）。传注册过的招式 id，绝不传 "STUNNED"。
            TaskHelper.RunSafely(MegaCrit.Sts2.Core.Commands.CreatureCmd.Stun(creature, next));
            return true;
        }
        catch (Exception e)
        {
            if (_logs++ < 12) Logger.Log($"[CharBoss] 眩晕 {SafeName(creature)} 失败: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 「眩晕完回到哪一招」—— 等价于原版 `StunInternal(nextMoveId: null)` 的取法（`StateLog.Last().Id`），
    /// 但多一道 `States.ContainsKey` 校验。
    /// </summary>
    internal static string? FollowUpMoveId(Creature? creature)
    {
        try
        {
            var monster = creature?.Monster;
            var machine = monster?.MoveStateMachine;
            var states = machine?.States;
            if (monster == null || machine == null || states == null) return null;

            // ① 原版取法：状态日志里最后掷出来的那一招（= 当前这一招，会被这一下眩晕顶掉、下回合回来）
            var log = machine.StateLog;
            if (log.Count > 0)
            {
                string id = "";
                try { id = log[log.Count - 1]?.Id ?? ""; } catch { id = ""; }
                if (id.Length > 0 && id != "STUNNED" && states.ContainsKey(id)) return id;
            }

            // ② 退一步：当前计划的那一招（同样必须注册过、且不是 STUNNED 自己）
            string cur = "";
            try { cur = monster.NextMove?.Id ?? ""; } catch { cur = ""; }
            if (cur.Length > 0 && cur != "STUNNED" && states.ContainsKey(cur)) return cur;

            return null;
        }
        catch { return null; }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }
}
