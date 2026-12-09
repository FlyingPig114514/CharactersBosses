using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #2「轰击储 vs 仪式兽」：仪式兽首次使用「野兽咆哮」⇒ 轰击储立刻进入二阶段**
/// （用户 2026-12-09 原话见 `BossOrbitalBombardPower.ForceAwake` 的注释，
/// 全文在 `docs/plans/arena-matchups.md` §1 第 2 条）。
///
/// 挂点：`MonsterModel.PerformMove()` **后置** —— 读完这一招的 `NextMove.StateId`：
/// 反编译 `CeremonialBeast` 的动作 id 是
/// `STAMP_MOVE` / `PLOW_MOVE` / `STUN_MOVE` / **`BEAST_CRY_MOVE`（野兽咆哮）** /
/// `STOMP_MOVE` / `CRUSH_MOVE`，所以按 `BEAST_CRY` 认即可（不写死完整 id，免得它哪天改后缀）。
///
/// ⚠ 两个前提：①竞技场（`ArenaCompat.NoRealPlayers`）；②场上真有**轰击储**（挂着
/// `BossOrbitalBombardPower` 的我们的 Boss）。正常对局 / 别的 Boss 战一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
internal static class ArenaBombardPhase2Patch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(MonsterModel __instance)
    {
        try
        {
            if (__instance == null) return;
            if (__instance is Monsters.CharBossMonster) return;          // 只看原版怪物（仪式兽）
            if (!ArenaCompat.NoRealPlayers) return;

            string stateId = "";
            try { stateId = __instance.NextMove?.StateId ?? ""; } catch { stateId = ""; }
            if (stateId.Length == 0) return;
            if (!stateId.Contains("BEAST_CRY", StringComparison.OrdinalIgnoreCase)) return;

            var boss = FindBombardBoss(__instance.Creature);
            if (boss == null) return;

            if (_logs++ < 4)
                Logger.Log($"[CharBoss] 仪式兽使用了「野兽咆哮」（stateId={stateId}）⇒ 通知轰击储进二阶段");
            Powers.BossOrbitalBombardPower.ForceAwake(boss, "仪式兽首次使用「野兽咆哮」");
        }
        catch (Exception e)
        {
            if (_logs++ < 6) Logger.Log("[CharBoss] #2 二阶段触发失败（忽略）: " + e.Message);
        }
    }

    /// <summary>找场上那只轰击储（挂着 <see cref="Powers.BossOrbitalBombardPower"/> 的我们的 Boss）。</summary>
    private static Monsters.CharBossMonster? FindBombardBoss(Creature? anyEnemy)
    {
        try
        {
            var combat = anyEnemy?.CombatState;
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                if (c.GetPower<Powers.BossOrbitalBombardPower>() == null) continue;
                return boss;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
