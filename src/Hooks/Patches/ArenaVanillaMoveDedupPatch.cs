using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **竞技场里「同一只原版怪、同一个回合窗口、同一招」只执行一次**（用户 2026-12-10：「做」）。
///
/// ## 为什么需要
/// 斗兽场（`mvm`）每回合会把**每只怪的回合派两次**（本仓库早就有实证：
/// `CharBossMonster.PlayPlannedCardsCoreAsync` 里 v0.2.1124 的注释、`ColosseumTurnOrderPatch`
/// 的「同一只怪连着动两次」）。它的 `MonsterPersonalBlock_TakeTurnPatch` 把
/// `Creature.TakeTurn` 整段换成 `TakeMonsterTurnWithPersonalBlock`，而后者**只调 `PerformMove()`、
/// 从不调 `RollMove()`** ⇒ 一次重复派发用的还是**同一个 `NextMove`** ⇒ 整场双倍行动：
///   · 仪式兽「拍地」一回合拍两遍 ⇒ 犁（`PlowPower`，Counter 叠层）150+150 = 300 > 满血 292 ⇒ 满血进二阶段；
///   · 女王 / 火炬头 / 其它原版 Boss 的攻击、buff、召唤同样每回合两遍 ⇒ 难度和观感一起失真。
///
/// ## ★★ v0.2.1196：键从「回合号」改成「回合窗口 epoch」（用户 2026-12-10 实测 bug）
/// 旧键是 `(CombatId, RoundNumber, StateId)`，**和 `ColosseumRoundAdvancePatch` 打架**：
/// 那个补丁在 `EndEnemyTurn` 收尾时 `RoundNumber++`，而那一刻**正好落在一个怪物回合的两次派发之间**
/// ⇒ 同一招的第二次派发看到的是**新回合号** ⇒ 键不同 ⇒ 被当成合法新招放行。
/// 实机日志（v0.2.1195，`mod_log.txt` 第 57428 行起 + 同场 `godot.log`）：
/// <code>
/// godot.log  Monster CEREMONIAL_BEAST performing move STAMP_MOVE     ← 第 1 次
/// 23:26:20   竞技场回合推进：1 → 2                                   ← 我们夹在中间的 +1
/// godot.log  Monster CEREMONIAL_BEAST performing move STAMP_MOVE     ← 第 2 次（同一个 NextMove）
/// 23:26:21   仪式兽的「犁」被重复叠到 320（原版应为 160）            ← 铁证：STAMP 执行了两遍
/// </code>
/// 全场 7 个玩家回合、8 次 `PerformMove`（`STAMP, STAMP, PLOW×6`）⇒ 只有第 1 回合被派了两次，
/// 而且**去重补丁一行日志都没打**（= 它一次都没拦），所以用户看到的「第 1、2 回合都用第 1 回合意图」
/// **是我们放过的，不是原版没推进**（原版随后照样从 STAMP 走到了 PLOW）。
///
/// ⇒ 判据不再用 `RoundNumber`（那是**我们自己**会在一个怪物回合内部改的值），改成
/// **只由真实回合边界推进的窗口序号 `_epoch`**：
/// <list type="bullet">
/// <item>`Hook.AfterPlayerTurnStart` 之后（每个玩家回合开始一次，斗兽场也派发）；</item>
/// <item>`MonsterModel.RollMove` 之前（**换招的唯一入口** —— `CombatManager.StartTurn` 里
///   `PrepareForNextTurn` → `Creature.RollMove`；mvm 那条路根本不换招）。</item>
/// </list>
/// 键 = `(CombatId, epoch, StateId)`：同一窗口内同一只怪的同一招只执行一次；换窗口自动作废
/// （换回合 / 换招都算），**不需要任何清理，也不需要墙钟**。
/// `PLOW → PLOW` 自循环靠「新回合换了窗口」正常放行，不会被误拦成「永远停在第 1 招」。
///
/// ⚠ 只对**原版怪物**（`MonsterModel` 且不是 `CharBossMonster`）生效，且**只在竞技场**
///   （`ArenaCompat.NoRealPlayers`）。普通对局、我们自己的 Boss、真人玩家一个字节都不碰。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove), new Type[0])]
internal static class ArenaVanillaMoveDedupPatch
{
    private static int _logs;

    /// <summary>已经执行过的招式 id，按生物 CombatId 分组；换窗口整表清掉。</summary>
    private static readonly Dictionary<uint, HashSet<string>> Done = new();

    /// <summary>
    /// **回合窗口序号**（epoch）。只由「玩家回合开始」与「RollMove」推进 —— 两者都是**真实回合边界**，
    /// 绝不会在「同一个怪物回合的两次派发之间」动（`RoundNumber` 会，见类的注释）。
    /// </summary>
    private static int _epoch;

    /// <summary>`Done` 里记的账属于哪个窗口（窗口一变就整表清空 ⇒ 天然作废，且不会无限长）。</summary>
    private static int _doneEpoch = -1;

    /// <summary>上一场战斗（换战斗 ⇒ 窗口清零、记账清空）。</summary>
    private static object? _combat;

    [HarmonyPrefix]
    private static bool Prefix(MonsterModel __instance, ref Task __result)
    {
        try
        {
            if (__instance == null) return true;
            if (__instance is CharBossMonster) return true;         // 我们自己的 Boss 走它自己的闸门
            if (!ArenaCompat.NoRealPlayers) return true;            // 只在竞技场

            var creature = __instance.Creature;
            if (creature == null) return true;

            string stateId;
            try { stateId = __instance.NextMove?.StateId ?? string.Empty; } catch { stateId = string.Empty; }
            if (stateId.Length == 0) return true;                   // 拿不到招式 id：不冒险，放行

            uint id;
            try { id = creature.CombatId ?? 0u; } catch { id = 0u; }
            if (id == 0u) return true;

            int round;                                              // **只用于日志**，不参与判断
            try { round = creature.CombatState?.RoundNumber ?? 0; } catch { round = 0; }

            var combat = SafeCombat(creature);

            lock (Done)
            {
                if (!ReferenceEquals(combat, _combat))
                {
                    _combat = combat;
                    _epoch = 0;
                    _doneEpoch = -1;
                    Done.Clear();
                    _logs = 0;
                }

                // 换窗口 ⇒ 上一窗口的记账全部作废（换回合 / 换招都算），不需要任何清理时机
                if (_epoch != _doneEpoch)
                {
                    _doneEpoch = _epoch;
                    Done.Clear();
                }

                if (!Done.TryGetValue(id, out var set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    Done[id] = set;
                }

                if (!set.Add(stateId))
                {
                    // 同一回合窗口、同一招，第二次派下来 ⇒ 跳过
                    __result = Task.CompletedTask;
                    if (_logs++ < 8)
                    {
                        Logger.Log($"[CharBoss] 斗兽场：{SafeName(__instance)} 在第 {_epoch} 个回合窗口" +
                                   $"（RoundNumber={round}）的「{stateId}」被重复派发 ⇒ 跳过这一次" +
                                   "（原版怪不再双倍行动）");
                    }
                    return false;
                }
            }
            return true;
        }
        catch { return true; }   // 出任何问题都按原版执行（宁可双倍，也别卡住回合）
    }

    private static object? SafeCombat(Creature creature)
    {
        try { return creature.CombatState; } catch { return null; }
    }

    private static string SafeName(MonsterModel? m)
    {
        try { return m?.Id?.Entry ?? m?.GetType().Name ?? "?"; } catch { return "?"; }
    }

    // ─────────────────────────────────────────────────────────────
    // 回合窗口的推进（两处，都只在竞技场）
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 「一个玩家回合开始了」⇒ 开新窗口。这是**原版与斗兽场都会派发**的回合边界
    /// （`ColosseumRoundAdvancePatch.PlayerTurnStartedPatch` 早就靠它算回合推进）。
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPlayerTurnStart),
                  new[] { typeof(MegaCrit.Sts2.Core.Combat.ICombatState),
                          typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext),
                          typeof(MegaCrit.Sts2.Core.Entities.Players.Player) })]
    internal static class PlayerTurnStartedPatch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            try
            {
                if (!ArenaCompat.NoRealPlayers) return;
                lock (Done) { _epoch++; }
            }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// 「这只怪要换招了」⇒ 开新窗口（同一个窗口里**一条 `NextMove` 只执行一次**）。
    ///
    /// 为什么这一条也要：换招是 `NextMove` 变化的**唯一**入口（`MonsterModel.RollMove`），
    /// 换过招之后的第一次 `PerformMove` 一定是新的一手，不能被上一次的记账挡住。
    /// 斗兽场里换招仍然只发生在玩家回合开始（mvm 那条 turn 只 `PerformMove`、不 `RollMove`），
    /// 所以这条与上一条互不冲突，只是多一道「换招即作废」的保险。
    /// </summary>
    [HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.RollMove),
                  new[] { typeof(IEnumerable<Creature>) })]
    internal static class RollMovePatch
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            try
            {
                if (!ArenaCompat.NoRealPlayers) return;
                lock (Done) { _epoch++; }
            }
            catch { /* 忽略 */ }
        }
    }
}
