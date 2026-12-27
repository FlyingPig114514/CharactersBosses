using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **#10「红蓝观 vs 永世沙漏」：恐惧模式下的时间扭曲按「意图数量」数普通怪物**
/// （用户 2026-12-09 原话见 `BossTimeWarpPower.NoteVanillaIntents` 的注释，全文在
/// `docs/plans/arena-matchups.md` §4 规则 2）。
///
/// 挂点：`MonsterModel.PerformMove()` **后置** —— 只有**原版怪物**（不是我们的 `CharBossMonster`）
/// 出招时才计数；每次算它这一招的 `NextMove.Intents.Count`：
/// 「复合意图有多个计数」（例如女王「恐惧之初」= 恶意 + 策略 ⇒ +2）。
///
/// 触发（满 <see cref="Powers.BossTemperancePower.Threshold"/> = 12）时：
///   ① 播塔1 那套钟的演出（在 `NoteVanillaIntents` 里）；
///   ② **让所有敌方下回合眩晕**（`CreatureCmd.Stun`：原版怪物走它自己的眩晕动作；
///      我们的角色 Boss 走 `RequestInterrupt` 立刻收掉当前回合）；
///   ③ 「立刻终止所有敌方的回合」—— 原版怪物正在执行的那一招没法中途腰斩，
///      所以这里把**还没行动**的敌方全部眩晕 + 打断我们 Role Boss 的行动，实测效果就是
///      「这一轮敌方剩下的行动全部作废，下一轮全体眩晕」。
///
/// ⚠ 只在 `DreadMode.IsActive && ArenaCompat.NoRealPlayers` 且场上真有红蓝观（带 `BossTimeWarpPower`）时工作；
/// 正常对局 / 普通 Boss 战一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class ArenaTimeWarpIntentsPatch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(MonsterModel __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance is Monsters.CharBossMonster) return;          // 我们自己的 Boss 走「数牌」那条
            if (!ArenaOnly()) return;

            var creature = __instance.Creature;
            if (creature == null || !creature.IsAlive || creature.IsDead) return;

            int intents = 0;
            try { intents = __instance.NextMove?.Intents?.Count ?? 0; } catch { intents = 0; }
            if (intents <= 0) return;

            var watcher = FindTimeWarpHolder(creature);
            if (watcher == null) return;                                  // 场上没有红蓝观 ⇒ 不数

            string who = SafeName(creature);
            watcher.NoteVanillaIntents(intents, who);
        }
        catch (Exception e)
        {
            if (_logs++ < 20) Logger.Log("[CharBoss] 时间扭曲（数意图）异常（忽略）: " + e.Message);
        }
    }

    /// <summary>`DreadMode.IsActive && ArenaCompat.NoRealPlayers`（两条任一不成立就整段不做事）。</summary>
    internal static bool ArenaOnly()
    {
        try
        {
            if (!Core.DreadMode.IsActive) return false;
            return ArenaCompat.NoRealPlayers;
        }
        catch { return false; }
    }

    /// <summary>找场上那只「挂着时间扭曲」的红蓝观。</summary>
    private static Powers.BossTimeWarpPower? FindTimeWarpHolder(Creature anyEnemy)
    {
        try
        {
            var combat = anyEnemy.CombatState;
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.Monster is not Monsters.CharBossMonster) continue;
                var power = c.GetPower<Powers.BossTimeWarpPower>();
                if (power != null) return power;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 满 12 张之后：**让所有敌方下回合眩晕**（原版怪物用 `CreatureCmd.Stun`，
    /// 我们的角色 Boss 用 `RequestInterrupt` 立刻收掉它当前的回合）。
    /// </summary>
    internal static void StunAllEnemies(PowerModel? source)
    {
        try
        {
            var self = source?.Owner;
            var combat = self?.CombatState;
            if (combat == null) return;

            int stunned = 0, interrupted = 0;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive || c.IsDead) continue;
                if (c.Monster == null) continue;                       // 只处理怪物
                try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                // ★ v0.2.1691：斗蛐蛐里两只斗士都不是斗兽场的「克隆方」⇒ 旧的 `IsCloneMonster` 比对恒等
                //   ⇒ 对面全被当成「同阵营」跳过 ⇒ 满 12 张只剩她自己被 `RequestInterrupt`，
                //   对面既不眩晕也不被打断。改走 `SameFaction`（斗蛐蛐按 duel side）。
                bool sameSide = false;
                try { sameSide = ArenaCompat.SameFaction(c, self); } catch { sameSide = false; }
                if (ReferenceEquals(c, self)) continue;                  // ★ v0.2.1701：绝不动自己 —— 她自己正在出手，RequestInterrupt 会把自己的回合掐在半路（用户：改成 STUNNED 后仍卡住）
                if (sameSide) continue;                                 // 只打敌方阵营

                if (c.Monster is Monsters.CharBossMonster boss)
                {
                    try { boss.RequestInterrupt("红蓝观的时间扭曲（意图满 12）"); interrupted++; }
                    catch { /* 忽略 */ }
                    continue;
                }

                try
                {
                    MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                        // ★ v0.2.1700（用户：红蓝观在斗蛐蛐里把「心脏」击晕之后战斗不再推进）：
                        //   眩晕态的判据是 `Creature.IsStunned => Monster?.NextMove.Id == "STUNNED"`
                        //   （`MonsterModel` 里那个常量字段），这里以前写的是 `"STUN_MOVE"` ⇒
                        //   原版认不出这是眩晕态、那只怪也没有可执行的下一招 ⇒ 轮到它就卡住。
                        //   同一个常量在 `ArenaBorrowedTimeAdaptPatch` 里用的就是 `STUNNED`。
                        CreatureCmd.Stun(c, "STUNNED"));
                    stunned++;
                }
                catch (Exception e)
                {
                    if (_logs++ < 20) Logger.Log($"[CharBoss] 时间扭曲：眩晕 {c.Name} 失败: {e.Message}");
                }
            }
            Logger.Log($"[CharBoss] 时间扭曲（意图满 12）：眩晕原版怪 {stunned} 只、打断角色 Boss {interrupted} 只");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 时间扭曲：集体眩晕失败（忽略）: " + e.Message);
        }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }
}
