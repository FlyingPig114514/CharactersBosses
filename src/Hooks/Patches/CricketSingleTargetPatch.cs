using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1659（用户 2026-12-26，逐字）：
/// > 「改回单体牌只打一个。让 boss 的大部分攻击变为单体（只限制攻势，策略之类的还是群体，
/// >   但若一个怪本回合的意图包含攻势，则剩余的策略等也变为单体，这条只对怪物生效，
/// >   角色 boss 的意图为单体还是群体取决于他打出的那张牌）
/// >   （仪式兽的横冲直撞、机甲骑士第一回合的意图、帝王蟹的火箭的激光、青蛙骑士的甲虫冲锋、
/// >    魔法骑士的魔法炸弹被视为群攻）」
///
/// ## 为什么需要它
/// 斗蛐蛐自己把 `AttackCommand.GetPossibleTargets` 前缀改成「永远返回对面 slot 的全部活人」
/// （`CricketFight.Patches.AttackTargetPatch`，完全不管这张牌是不是单体）⇒ 斗蛐蛐里
/// **每一次攻击都变成打对面一整边**。单体牌也被拉成群攻，「对面有召唤物时单体攻击打到一片」。
///
/// ## 口径（本文件实现的三条）
/// 1. **角色 Boss**：单体牌只打一个（`IsSingleTargeted` ⇒ 只留 `SingleTarget`）；
///    `TargetType.AllEnemies` 那种群攻牌照旧打对面一整边 —— 「取决于他打出的那张牌」。
/// 2. **原版怪**：本回合的意图里**有攻势**（`AttackIntent`）⇒ 攻/策略一起收窄成一只；
///    **没有攻势**（纯策略 / 强化）⇒ 保持群攻。
/// 3. **例外（点名算群攻）**：见 <see cref="AoeMoves"/> —— 这几招不论意图都保持群攻。
///
/// ## 收窄时挑谁
/// 优先**对面的角色 Boss**（用户 v0.2.1164 的口径「原版怪优先打角色 Boss、吃它的仆从也排在后面」），
/// 其次按 `CombatId` 升序（两端/多帧都拿到同一只，不引入任何本机随机）。
/// ⚠ 只在斗蛐蛐对局里生效（`CricketDuelCompat.ActiveNow`）；正常对局一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketSingleTargetPatch
{
    private static int _logs;

    /// <summary>用户点名「算群攻」的招式：(怪物类型名, 招式 id)。</summary>
    private static readonly (string Monster, string Move)[] AoeMoves =
    {
        ("CeremonialBeast", "PLOW_MOVE"),        // 仪式兽 · 横冲直撞
        ("MechaKnight",     "CHARGE_MOVE"),      // 机甲骑士 · 第一回合的意图（初始状态就是它）
        ("FrogKnight",      "BEETLE_CHARGE"),    // 青蛙骑士 · 甲虫冲锋
        ("MagiKnight",      "MAGIC_BOMB"),       // 魔法骑士 · 魔法炸弹
        // 帝王蟹的「火箭的激光」：原版 `Rocket`（帝王蟹右臂）里没有 laser 招式，
        // 斗蛐蛐那个子模组（CricketKaiserCrab）也没有 —— 等用户给出招式名再补一行。
    };

    /// <summary>她现在这一手（`NextMove` = 正在执行的那招）的 id。</summary>
    internal static string MoveIdOf(MonsterModel? monster)
    {
        try { return monster?.NextMove?.Id ?? string.Empty; }
        catch { return string.Empty; }
    }

    /// <summary>这一招是不是用户点名的「算群攻」。</summary>
    internal static bool IsAoeException(MonsterModel? monster)
    {
        try
        {
            if (monster == null) return false;
            string typeName = monster.GetType().Name;
            string move = MoveIdOf(monster);
            for (int i = 0; i < AoeMoves.Length; i++)
            {
                if (!string.Equals(AoeMoves[i].Monster, typeName, StringComparison.Ordinal)) continue;
                if (string.Equals(AoeMoves[i].Move, move, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>这一招的意图里有没有「攻势」（`AttackIntent` 及其子类）。</summary>
    internal static bool MoveHasAttackIntent(MonsterModel? monster)
    {
        try
        {
            var intents = monster?.NextMove?.Intents;
            if (intents == null) return false;
            for (int i = 0; i < intents.Count; i++)
            {
                if (intents[i] is AttackIntent) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// **这个怪这一手要不要收窄成单体**。
    /// 角色 Boss 一律 false（按它打出的那张牌，见本补丁 `GetPossibleTargets` 那条）。
    /// </summary>
    internal static bool ShouldNarrow(MonsterModel? monster)
    {
        try
        {
            if (monster == null) return false;
            if (monster is CharBossMonster) return false;         // 角色 Boss：看牌
            if (IsAoeException(monster)) return false;            // 点名算群攻
            return MoveHasAttackIntent(monster);                  // 有攻势 ⇒ 全收窄；纯策略 ⇒ 保持群攻
        }
        catch { return false; }
    }

    /// <summary>从一串候选里挑「最该挨这记单体」的那只：角色 Boss 优先，其次 `CombatId` 升序。</summary>
    internal static Creature? PickOne(IReadOnlyList<Creature>? candidates, Creature? exclude = null)
    {
        try
        {
            if (candidates == null) return null;
            Creature? best = null;
            bool bestIsBoss = false;
            uint bestId = uint.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c == null) continue;
                if (exclude != null && ReferenceEquals(c, exclude)) continue;
                try { if (!c.IsAlive || c.IsDead) continue; } catch { continue; }
                bool isBoss = false;
                try { isBoss = c.Monster is CharBossMonster; } catch { isBoss = false; }
                uint id = 0u;
                try { id = c.CombatId ?? uint.MaxValue; } catch { id = uint.MaxValue; }
                if (best == null || (isBoss && !bestIsBoss) || (isBoss == bestIsBoss && id < bestId))
                {
                    best = c; bestIsBoss = isBoss; bestId = id;
                }
            }
            return best;
        }
        catch { return null; }
    }

    // ── AttackCommand.GetPossibleTargets 后置：把斗蛐蛐返回的「对面一整边」收窄 ──────────
    private static bool _resolved;
    private static PropertyInfo? _attackerProp;
    private static PropertyInfo? _singleTargetProp;
    private static PropertyInfo? _isSingleProp;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            _attackerProp = t.GetProperty("Attacker", F);
            _singleTargetProp = t.GetProperty("SingleTarget", F);
            _isSingleProp = t.GetProperty("IsSingleTargeted", F);
        }
        catch { /* 纯反射 */ }
    }

    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), "GetPossibleTargets")]
    [HarmonyPostfix]
    public static void GetPossibleTargetsPostfix(
        MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance,
        ref IReadOnlyList<Creature> __result)
    {
        try
        {
            if (!Core.CricketDuelCompat.ActiveNow) return;          // 只在斗蛐蛐里
            if (__result == null || __result.Count == 0) return;
            Resolve();
            // ★★★ v0.2.1660（用户 2026-12-26：「仪式兽 20 的伤害还是打掉瓦皮 40 血……瓦皮不是应该
            //   不能被索敌吗？」）：**宠物从目标表里剔掉** —— 斗蛐蛐的对手表不筛宠物，
            //   而宠物（瓦皮）在原版是「替主人扛伤」的，从来不是可选中目标
            //   （`ShadowPetNotHittablePatch` 就是在 `HittableEnemies` 上摘它们的）。
            //   不剔的话：横冲直撞（点名算群攻）会「打主人 20（被忠诚转给瓦皮）+ 直接打瓦皮 20」= 40。
            try
            {
                var cleaned = Core.CricketDuelCompat.WithoutPets(__result);
                if (cleaned != null)
                {
                    __result = cleaned;
                    if (_logs++ < 24)
                        Logger.Log($"[CharBoss] 斗蛐蛐单体：{SafeName(_attackerProp == null ? null : (_attackerProp.GetValue(__instance) as Creature))} " +
                                   "这一击的目标里有宠物 ⇒ 已剔掉（宠物只替主人扛伤，不该被索敌）");
                }
            }
            catch { /* 纯兜底 */ }
            if (__result == null || __result.Count == 0) return;
            var attacker = _attackerProp?.GetValue(__instance) as Creature;
            if (attacker?.Monster == null) return;

            // ① 角色 Boss：**按它打出的那张牌** —— 单体牌只打一个
            if (attacker.Monster is CharBossMonster)
            {
                bool single = _isSingleProp?.GetValue(__instance) is bool b && b;
                if (!single) return;                                 // 群攻牌（AllEnemies）照旧
                var target = _singleTargetProp?.GetValue(__instance) as Creature;
                // 目标必须真的在「对面」里（不在的话退回候选里挑一只，别打那个被藏起来的看客玩家）
                Creature? keep = null;
                if (target != null)
                {
                    for (int i = 0; i < __result.Count; i++)
                        if (ReferenceEquals(__result[i], target)) { keep = target; break; }
                }
                keep ??= PickOne(__result);
                if (keep == null) return;
                __result = new List<Creature> { keep };
                if (_logs++ < 24)
                    Logger.Log($"[CharBoss] 斗蛐蛐单体：{SafeName(attacker)} 的单体攻击只打 1 个 ⇒ [{SafeName(keep)}]" +
                               "（斗蛐蛐本来会把每次攻击都摊成「对面一整边」）");
                return;
            }

            // ② 原版怪：这一手「含攻势」才收窄（纯策略/强化保持群攻），点名的几招除外
            if (!ShouldNarrow(attacker.Monster)) return;
            var one = PickOne(__result, attacker);
            if (one == null) return;
            __result = new List<Creature> { one };
            if (_logs++ < 24)
                Logger.Log($"[CharBoss] 斗蛐蛐单体：{SafeName(attacker)}（{MoveIdOf(attacker.Monster)}）收了攻势 ⇒ " +
                           $"收窄成 1 个目标 [{SafeName(one)}]（本来会打对面一整边）");
        }
        catch { /* 纯兜底：判不了就按斗蛐蛐原样 */ }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Monster?.Id?.Entry ?? c?.Name ?? "?"; } catch { return "?"; }
    }
}
