using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗兽场里「对手」到底是谁** —— 让我们的 Boss 真能打到对面的 Boss（v0.2.1120）。
///
/// ============ 日志实证：目标已经选对了，但伤害还是 0 ============
/// v0.2.1119 那局（17:53）目标解析已经正常：
/// <code>
/// 竞技场阵营： P#101309(side=Player,非怪,hp=56/70) | 愚者(side=Enemy,monster,hp=557/557) | 红蓝观(side=Enemy,monster,hp=583/583)
/// 选靶(竞技场): self=WatcherRushdownBoss(Enemy) -> FoolTarotBoss(Enemy)
/// 选靶(竞技场): self=FoolTarotBoss(Enemy)        -> WatcherRushdownBoss(Enemy)
/// </code>
/// 但两只 Boss 的血量一直满着，用户也看到「攻击像全在打自己、没伤害（充能球也没有）」。
///
/// ============ 机制原因 ============
/// 反编译已知两点（见 `CombatSidePatches.cs` 里那一串注释）：
/// <list type="number">
///   <item>`AttackCommand.Execute` 的随机/多目标选靶用的是
///     <c>validTargets = _combatState.GetOpponentsOf(Attacker)</c>；</item>
///   <item>「对所有敌人」类效果走 <c>CombatState.HittableEnemies</c>。</item>
/// </list>
/// 而这两者在竞技场里都只会给出**玩家侧**——因为斗兽场把**两侧都放进 `_enemies`**
/// （`CombatSide` 都是 `Enemy`），「对面阵营」在 `Side` 维度上根本不存在，
/// 原版算出来的对手就是那个**看戏的真人玩家**（而竞技场把打他的伤害结算成 0）。
/// ⇒ 我们自己选的 `target` 传进去之后被这份白名单过滤掉了 ⇒ 0 伤害。
///
/// ============ 本文件的修法 ============
/// 只在**竞技场**（`ArenaCompat.NoRealPlayers`，正常对局恒 false）里把这两处改成「另一阵营的怪物」：
/// <list type="bullet">
///   <item>`CombatState.GetOpponentsOf(creature)` → postfix：`creature` 是怪物时，对手 = 异阵营的怪；</item>
///   <item>`CombatState.HittableEnemies` → 优先级最高的 prefix：直接返回「异阵营的怪」（排除正在出牌的那只）。</item>
/// </list>
/// 「阵营」按斗兽场自己的 `ClonedCreatureIds`（克隆方 / 原版方）区分，见 `ArenaCompat.ArenaOpponents`。
/// ⚠ 正常对局里 `NoRealPlayers` 恒 false ⇒ 下面两个补丁**直接 return**，一个字节都不改。
/// </summary>
internal static class ColosseumArenaTargetingPatch
{
    private static int _logCount;

    /// <summary>怪的稳定排序键（CombatId，拿不到就用 HashCode）。</summary>
    private static uint IdOf(Creature? c)
    {
        try { return c?.CombatId ?? 0u; } catch { return 0u; }
    }

    /// <summary>
    /// `CombatState.GetOpponentsOf(Creature)`：竞技场里，把「对手」换成**异阵营的怪**。
    /// </summary>
    [HarmonyPatch(typeof(CombatState), nameof(CombatState.GetOpponentsOf))]
    internal static class OpponentsPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Creature creature, ref IReadOnlyList<Creature> __result)
        {
            try
            {
                if (creature == null) return;
                if (creature.Monster == null) return;                      // 只改「怪物当出手方」的情形
                if (!Core.ArenaCompat.NoRealPlayers) return;

                var opp = Core.ArenaCompat.ArenaOpponents(creature);
                if (opp.Count == 0) return;
                __result = opp;

                if (_logCount++ < 12)
                {
                    string names = "";
                    foreach (var c in opp) names += (names.Length > 0 ? " | " : "") + (c.Name ?? "?");
                    Logger.Log($"[CharBoss] 竞技场对手表：{creature.Name} 的对手 = [{names}]" +
                               "（异阵营的怪；原版会算成玩家侧 ⇒ 伤害结算成 0）");
                }
            }
            catch { /* 纯兜底，失败就走原版 */ }
        }
    }

    /// <summary>
    /// `CombatState.get_HittableEnemies`：竞技场里，「对所有敌人」直接指向**异阵营的怪**。
    ///
    /// ⚠ 必须 `Priority.First`：`CombatSidePatches.HittableEnemiesSidePatch` 也是这条 getter 的 prefix，
    ///   它会把「敌人」翻成玩家侧（正常对局那是正确的）；竞技场里我们要抢在它前面。
    /// </summary>
    [HarmonyPatch(typeof(CombatState), "get_HittableEnemies")]
    [HarmonyPriority(Priority.First)]
    internal static class HittableEnemiesPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(CombatState __instance, ref IReadOnlyList<Creature> __result)
        {
            try
            {
                if (!Core.ArenaCompat.NoRealPlayers) return true;      // 正常对局：交给原来的逻辑

                // 谁是「出手方」：①正在出牌的那只 Boss；②斗兽场自己的 CurrentActorId
                //   （回合开始类效果也算得出来——水银沙漏就是这种）。
                // ⚠ 都拿不到时**退回原版**，绝不能「把所有人都给出去」：
                //   v0.2.1120 就是这么让愚者的水银沙漏把自己也打了（用户实测）。
                var actor = Core.ArenaCompat.CurrentActor(__instance);
                if (actor == null) return true;

                var targets = new List<Creature>();
                var combat = __instance;
                foreach (var c in combat.Creatures)
                {
                    if (c == null || c.Monster == null) continue;
                    try { if (c.IsDead || !c.IsAlive) continue; } catch { /* 忽略 */ }
                    try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                    if (actor != null && ReferenceEquals(c, actor)) continue;    // 不打自己
                    // ★ v0.2.1658：同阵营判据统一走 `ArenaCompat.SameFaction`（斗兽场按克隆方、
                    //   斗蛐蛐按 duel side）。以前这里是 `IsCloneMonster(c) == IsCloneMonster(actor)`，
                    //   在斗蛐蛐里全员 `false` ⇒ 每个候选都被当成同阵营跳掉 ⇒ `targets` 空 ⇒ 退回原版
                    //   ⇒ 群攻全落到那个被藏起来的假玩家身上（伤害 0）。
                    if (actor != null && Core.ArenaCompat.SameFaction(c, actor)) continue;
                    targets.Add(c);
                }

                if (targets.Count == 0) return true;      // 没别怪 ⇒ 走原版（可能确实是正常战斗）

                // ★★ v0.2.1162（用户 2026-12-09，斗蛐蛐系列 PS）：
                //   「**原版 boss 的攻击都应该是单体**」。
                //   竞技场里我们这条前缀会给「群攻」返回**整条异阵营列表**（对角色 Boss 是对的：
                //   他在联机里就该按群体结算）。但**原版怪物**出手时不该这样 —— 它的攻击应只落在
                //   一只对手身上。这里对「出手方不是我们的 Boss」的情形收窄成**一只**
                //   （按 CombatId 升序取第一，两端/多帧都拿同一个，不会分叉）。
                bool actorIsOurBoss = false;
                try { actorIsOurBoss = actor?.Monster is Monsters.CharBossMonster; } catch { actorIsOurBoss = false; }
                // ★★★ v0.2.1659（用户 2026-12-26）：**斗蛐蛐**里再细一档 ——
                //   「只限制攻势：本回合意图含攻势的怪，攻击与策略一起收窄成一只；纯策略的保持群攻；
                //     用户点名的几招（仪式兽横冲直撞等）算群攻」。角色 Boss 不走这条（它按打出的牌算）。
                //   斗兽场（mvm）那条老口径不动（仍然「原版怪一律单体」）。
                bool shouldNarrow = !actorIsOurBoss;
                try
                {
                    if (Core.ArenaCompat.CricketArena)
                        shouldNarrow = CricketSingleTargetPatch.ShouldNarrow(actor?.Monster);
                }
                catch { /* 判不了就按老口径 */ }
                if (shouldNarrow && targets.Count > 1)
                {
                    // ★ v0.2.1164（用户 2026-12-09 #7「仆从储 vs 无厌沙虫」）：
                    //   「让沙虫**优先打储君**但吃他的仆从」—— 原版怪收窄成一只时，
                    //   **优先挑我们的角色 Boss**（仆从/召唤物排在它后面），
                    //   于是沙虫的攻击落在储君身上；「吃仆从」那是它自己那套召唤物逻辑，不去动它。
                    targets.Sort((x, y) =>
                    {
                        bool bx = x?.Monster is Monsters.CharBossMonster;
                        bool by = y?.Monster is Monsters.CharBossMonster;
                        if (bx != by) return bx ? -1 : 1;         // 我们的 Boss 优先
                        return IdOf(x).CompareTo(IdOf(y));        // 其它按 CombatId 稳定排序
                    });
                    var narrowed = new List<Creature> { targets[0] };
                    if (_logCount++ < 12)
                    {
                        Logger.Log($"[CharBoss] 竞技场 HittableEnemies（原版怪单体化）：{actor?.Name ?? "?"} 的" +
                                   $"{targets.Count} 个候选收窄成 1 个 ⇒ [{narrowed[0].Name}]" +
                                   "（用户口径：原版 Boss 的攻击都应该是单体、优先打角色 Boss）");
                    }
                    targets = narrowed;
                }

                __result = targets;

                if (_logCount++ < 12)
                {
                    string names = "";
                    foreach (var c in targets) names += (names.Length > 0 ? " | " : "") + (c.Name ?? "?");
                    Logger.Log($"[CharBoss] 竞技场 HittableEnemies：⇒ [{names}]" +
                               $"（出手方={actor?.Name ?? "未知"}；原版会算成玩家侧 ⇒ 群攻/充能球打空）");
                }
                return false;
            }
            catch { return true; }
        }
    }
}
