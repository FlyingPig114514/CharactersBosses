using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1748（用户 2026-12-30：「欧米伽观在左边时，如水给她格挡的时机过晚了」）：
/// **斗蛐蛐里左边（先手）的 Boss，她自己的「回合结束」类效果改在**她出手结束时**（对面还没动手）结算。**
///
/// ## 为什么
/// 原版把 `Hook.BeforeSideTurnEnd` / `Hook.AfterSideTurnEnd` 派发在**敌方侧回合结束**。
/// 斗蛐蛐两只斗士同在 `CombatSide.Enemy`，左边那位**先出手** ⇒ 她打完一招之后对面还要再动一次，
/// 一直到整轮末尾才轮到这两个钩子 ⇒ 她自己的「回合结束」效果全都晚了一拍：
///   · 奥利哈钢（`Orichalcum.BeforeSideTurnEnd`）→ 6 点格挡发出来时对面已经打完（v0.2.1742 单独修过）；
///   · 「如水」（`LikeWaterPower.BeforeSideTurnEnd`：回合结束时若在平静则获得格挡）→ 格挡来得太晚，
///     挡不到对面这一轮的攻击（用户原话：「格挡的时机过晚了」）；
///   · 其它挂在回合结束上的遗物 / 能力同理。
/// 正常玩家的回合结束正好在敌人动手**之前**，所以这里按同一个语义把她的那批钩子提前，并把她从
/// 晚的那次派发里**滤掉**（同一轮不重复触发）。右边（后手）时机本来就和原版一致 ⇒ 不动。
///
/// ## 怎么做的（不复制原版控制流，两个钩子都只做「提前跑 + 过滤」）
/// ① <see cref="FireEarlyAsync"/>：她在 `CharBossMonster` 回合收尾（`PlayPlannedCardsCoreAsync` 里、
///    对面还没动手）时调用 —— 把她**自己的监听者**（她的 Power、她影子玩家的遗物、她自己的怪物模型）
///    依次跑 `BeforeSideTurnEndVeryEarly` → `Early` → `BeforeSideTurnEnd` →
///    `AfterSideTurnEnd` → `AfterSideTurnEndLate`，`side = Enemy`、`participants` = 她的生物；
/// ② 晚的那次派发：`Hook.BeforeSideTurnEnd` / `AfterSideTurnEnd` **前缀**改成「包一层」——
///    先开过滤再 `Invoke` 原方法（`_inWrapper` 重入闸门防止递归），
///    过滤挂在 `Hook.IterateCombatHookListeners` 的**后置**上：这段时间里把她的监听者剔掉。
///    ⚠ 过滤只在「这一轮她已经提前跑过」（`FiredEarlyRound` 记着回合号）时开，其余一切照旧。
///
/// 只在斗蛐蛐对局里、只对 `DuelSide.Left` 的**我方角色 Boss**生效 ⇒ 正常对局 / 斗兽场 / 右边一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketLeftBossTurnEndPatch
{
    /// <summary>这一轮已经「提前」跑过回合结束钩子的左边 Boss → 那一轮的回合号。</summary>
    private static readonly Dictionary<Creature, int> FiredEarlyRound = new(ReferenceEqualityComparer.Instance);

    /// <summary>「正在包晚的那次派发」——重入闸门（内层那次 `Invoke` 直接走真实实现）。</summary>
    private static bool _inWrapper;

    /// <summary>过滤开关：包着的那次派发期间为真。</summary>
    private static bool _filterOn;

    private static int _fireLogs;
    private static int _skipLogs;

    // ── ① 提前跑她自己的回合结束钩子 ─────────────────────────────────────────
    /// <summary>她在 `CharBossMonster` 回合收尾时调用（对面还没动手）。只对斗蛐蛐左边的我方 Boss 生效。</summary>
    internal static async Task FireEarlyAsync(CharBossMonster? boss, PlayerChoiceContext? ctx)
    {
        try
        {
            if (boss?.Creature == null || ctx == null) return;
            if (!CricketDuelCompat.ActiveNow) return;                       // 只在斗蛐蛐对局里
            if (CricketDuelCompat.SideOf(boss.Creature) != 0) return;       // ★ 只改左边（先手）

            var combat = boss.Creature.CombatState;
            if (combat == null) return;

            int round = CricketDuelCompat.DuelRoundNumber();
            if (FiredEarlyRound.TryGetValue(boss.Creature, out int done) && done == round) return;
            FiredEarlyRound[boss.Creature] = round;                         // 先记账：跑一半抛了也不再重跑

            var mine = OwnedListeners(boss, combat);
            if (mine.Count == 0) return;

            var participants = ParticipantsOf(boss);
            var side = CombatSide.Enemy;                                    // 斗蛐蛐里两只都在敌方侧

            foreach (var l in mine)
            {
                await l.BeforeSideTurnEndVeryEarly(ctx, side, participants);
                await l.BeforeSideTurnEndEarly(ctx, side, participants);
                await l.BeforeSideTurnEnd(ctx, side, participants);
            }
            foreach (var l in mine)
            {
                await l.AfterSideTurnEnd(ctx, side, participants);
                await l.AfterSideTurnEndLate(ctx, side, participants);
            }

            if (_fireLogs++ < 16)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐回合结束提前结：{SafeName(boss.Creature)}（左边先手）的 {mine.Count} 个" +
                           "回合结束类监听者已在她出手结束时（对面还没动手）结算；晚的那次派发会把她滤掉");
            }
        }
        catch (Exception e)
        {
            if (_fireLogs++ < 16) Logger.Log("[CharBoss] 斗蛐蛐回合结束提前结失败（忽略）: " + e.Message);
        }
    }

    /// <summary>她的「自己人」监听者：她的 Power、她影子玩家的遗物、她自己的怪物模型。</summary>
    private static List<AbstractModel> OwnedListeners(CharBossMonster boss, ICombatState combat)
    {
        var list = new List<AbstractModel>();
        try
        {
            foreach (var m in combat.IterateHookListeners())
            {
                if (m == null) continue;
                if (OwnedByLeftBoss(m, boss)) list.Add(m);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    private static bool OwnedByLeftBoss(AbstractModel? listener, CharBossMonster? boss)
    {
        try
        {
            if (listener == null || boss == null) return false;

            var monsterCreature = boss.Creature;
            Player? shadow = null;
            try { shadow = boss.Shadow; } catch { shadow = null; }
            Creature? shadowCreature = null;
            try { shadowCreature = shadow?.Creature; } catch { shadowCreature = null; }

            if (listener is PowerModel power)
            {
                var owner = power.Owner;
                if (owner == null) return false;
                if (ReferenceEquals(owner, monsterCreature)) return true;
                if (shadowCreature != null && ReferenceEquals(owner, shadowCreature)) return true;
                return false;
            }
            if (listener is RelicModel relic)
            {
                // ⚠ 这两件遗物的「回合结束」已经是**我们自己在同一时机手动结**的
                //   （奥利哈钢 = `BossRelicHookBridge.FireSideTurnEnd`，斗篷扣 = `CloakClaspPlays.RunAtTurnEnd`
                //   ⇒ 见 `CharBossMonster` 回合收尾那两行，就在本方法调用点之前）
                //   所以这里**不提前跑也不滤掉**它们的原版钩子 ⇒ 效果恰好一次（与本次改动之前一致）。
                if (IsManuallyHandledRelic(relic)) return false;
                return shadow != null && ReferenceEquals(relic.Owner, shadow);
            }
            return ReferenceEquals(listener, boss);                          // 她自己的 MonsterModel
        }
        catch { return false; }
    }

    /// <summary>这一次派发用的 participants：她的两只生物（怪物侧的她自己 + 影子玩家那只）。</summary>
    private static List<Creature> ParticipantsOf(CharBossMonster boss)
    {
        var list = new List<Creature>();
        try
        {
            if (boss.Creature != null) list.Add(boss.Creature);
            var sc = boss.Shadow?.Creature;
            if (sc != null && !list.Contains(sc)) list.Add(sc);
        }
        catch { /* 忽略 */ }
        return list;
    }

    // ── ② 晚的那次派发：把她自己的监听者滤掉 ────────────────────────────────
    [HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnEnd))]
    internal static class BeforeSideTurnEndPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ICombatState combatState, CombatSide side, IEnumerable<Creature> participants,
                                   Action? beforeWaitingForChoices, ref Task __result)
        {
            try
            {
                if (_inWrapper) return true;                                  // 内层调用 ⇒ 走真实实现
                if (!NeedFilter(combatState, side)) return true;
                __result = RunFilteredAsync(
                    AccessTools.Method(typeof(Hook), nameof(Hook.BeforeSideTurnEnd)),
                    new object?[] { combatState, side, participants, beforeWaitingForChoices });
                return false;
            }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterSideTurnEnd))]
    internal static class AfterSideTurnEndPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ICombatState combatState, CombatSide side, IEnumerable<Creature> participants,
                                   ref Task __result)
        {
            try
            {
                if (_inWrapper) return true;
                if (!NeedFilter(combatState, side)) return true;
                __result = RunFilteredAsync(
                    AccessTools.Method(typeof(Hook), nameof(Hook.AfterSideTurnEnd)),
                    new object?[] { combatState, side, participants });
                return false;
            }
            catch { return true; }
        }
    }

    /// <summary>只在「斗蛐蛐 + 敌方侧回合结束 + 左边那只这一轮已经提前跑过」时需要过滤。</summary>
    private static bool NeedFilter(ICombatState? combatState, CombatSide side)
    {
        try
        {
            if (combatState == null || side != CombatSide.Enemy) return false;
            if (!CricketDuelCompat.ActiveNow) return false;
            return LeftBossesFiredEarly(combatState).Count > 0;
        }
        catch { return false; }
    }

    private static List<CharBossMonster> LeftBossesFiredEarly(ICombatState? combatState)
    {
        var list = new List<CharBossMonster>();
        try
        {
            if (combatState == null) return list;
            int round = CricketDuelCompat.DuelRoundNumber();
            foreach (var c in combatState.Creatures)
            {
                if (c?.Monster is not CharBossMonster boss) continue;
                if (!FiredEarlyRound.TryGetValue(c, out int done) || done != round) continue;
                if (CricketDuelCompat.SideOf(c) != 0) continue;
                list.Add(boss);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    private static async Task RunFilteredAsync(MethodInfo? original, object?[] args)
    {
        if (original == null) return;
        _inWrapper = true;
        _filterOn = true;
        try
        {
            var r = original.Invoke(null, args);
            if (r is Task t) await t;
        }
        catch (Exception e)
        {
            if (_skipLogs++ < 8) Logger.Log("[CharBoss] 斗蛐蛐回合结束过滤派发失败（忽略）: " + e.Message);
        }
        finally
        {
            _filterOn = false;
            _inWrapper = false;
        }
    }

    /// <summary>
    /// 过滤点：`Hook.IterateCombatHookListeners`（原版派发就是从这里拿监听者的）。
    /// 只在 <see cref="_filterOn"/> 的那一小段里生效 ⇒ 其它任何钩子派发都不受影响。
    /// </summary>
    [HarmonyPatch(typeof(Hook), "IterateCombatHookListeners")]
    internal static class IterateListenersPostfix
    {
        [HarmonyPostfix]
        private static void Postfix(ICombatState combatState, ref IEnumerable<AbstractModel> __result)
        {
            try
            {
                if (!_filterOn || __result == null) return;
                var bosses = LeftBossesFiredEarly(combatState);
                if (bosses.Count == 0) return;

                var keep = new List<AbstractModel>();
                int dropped = 0;
                foreach (var m in __result)
                {
                    bool mine = false;
                    foreach (var b in bosses)
                    {
                        if (OwnedByLeftBoss(m, b)) { mine = true; break; }
                    }
                    if (mine) { dropped++; continue; }
                    keep.Add(m);
                }
                if (dropped == 0) return;
                __result = keep;

                if (_skipLogs++ < 16)
                {
                    Logger.Log($"[CharBoss] 斗蛐蛐回合结束：晚的那次派发滤掉了左边 Boss 的 {dropped} 个监听者" +
                               "（她这一轮已经在她出手结束时结过了，不重复触发）");
                }
            }
            catch { /* 忽略 */ }
        }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>回合结束那一下已经由别的代码手动结的遗物（不在这里提前跑、不过滤）。</summary>
    private static readonly HashSet<string> ManualRelicEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "ORICHALCUM",       // BossRelicHookBridge.FireSideTurnEnd
        "CLOAK_CLASP",      // CloakClaspPlays.RunAtTurnEnd
    };

    private static bool IsManuallyHandledRelic(RelicModel? relic)
    {
        try
        {
            string entry = relic?.Id.Entry ?? string.Empty;
            return entry.Length > 0 && ManualRelicEntries.Contains(entry);
        }
        catch { return false; }
    }
}
