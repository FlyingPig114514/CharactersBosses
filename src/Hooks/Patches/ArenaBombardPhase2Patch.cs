using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #2「轰击储 vs 仪式兽」：仪式兽首次使用「野兽咆哮」⇒ 轰击储立刻进入二阶段**
/// （用户 2026-12-09 原话见 `BossOrbitalBombardPower.ForceAwake` 的注释；
/// 用户 2026-12-10 再次确认口径 B：「正确时机 = 仪式兽**第一次打出野兽咆哮**」）。
///
/// 挂点：`MonsterModel.PerformMove()` **后置** —— 读完这一招的 `NextMove.StateId`。
/// 反编译 `CeremonialBeast.GenerateMoveStateMachine`（:983-1004）的动作 id 只有
/// `STAMP_MOVE` / `PLOW_MOVE` / `STUN_MOVE` / **`BEAST_CRY_MOVE`（野兽咆哮）** /
/// `STOMP_MOVE` / `CRUSH_MOVE`。
///
/// ★★ v0.2.1196（用户 2026-12-10：「检查会不会被**别的怪的招式 id** 误命中」）：判据收紧了两处 ——
/// <list type="number">
/// <item><b>`__instance` 必须真的是 `CeremonialBeast`</b>。以前只要求「不是我们自己的 Boss」，
///   也就是**竞技场里任何原版怪**的招式 id 只要含 `BEAST_CRY` 都会把她唤醒
///   （斗兽场里可以出现别的模组的 Boss，例如 Downfall 那批）。</item>
/// <item><b>字符串从 `Contains` 改成 `StartsWith`</b>：`Contains` 会命中
///   `"X_BEAST_CRY"` / `"NOT_BEAST_CRY"` 这类前缀不同的 id，`StartsWith` 才是「这一招就是野兽咆哮」。</item>
/// </list>
/// 核对结果（反编译全量 grep）：`BEAST_CRY` 在**原版**只出现于 `CeremonialBeast.cs:989`
/// 一处；在 `mvm` 与 `Downfall` 的反编译源码里一次都没出现 ⇒ 收紧之后不会漏掉真正的野兽咆哮。
///
/// ⚠ 两个前提：①竞技场（<see cref="ArenaCompat.NoRealPlayers"/>）；②场上真有**轰击储**（挂着
/// `BossOrbitalBombardPower` 的我们的 Boss）。正常对局 / 别的 Boss 战一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove), new Type[0])]
internal static class ArenaBombardPhase2Patch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(MonsterModel __instance)
    {
        try
        {
            if (__instance == null) return;
            // ★ v0.2.1196：只认**仪式兽本人**（不是「任意原版怪」）
            if (__instance is not CeremonialBeast beast) return;
            if (!ArenaCompat.NoRealPlayers) return;

            string stateId = "";
            try { stateId = __instance.NextMove?.StateId ?? ""; } catch { stateId = ""; }
            if (stateId.Length == 0) return;
            // ★ v0.2.1196：`StartsWith` 而不是 `Contains`
            if (!stateId.StartsWith("BEAST_CRY", StringComparison.OrdinalIgnoreCase)) return;

            var boss = FindBombardBoss(beast.Creature);
            if (boss == null) return;

            // 让兜底知道「二阶段早已发生过」（它只在仪式兽迟迟不喊时才用得上）
            try { Powers.BossOrbitalBombardPower.NoteBeastCryUsed(boss.TurnNumber); } catch { /* 忽略 */ }

            if (_logs++ < 4)
                Logger.Log("[CharBoss] 仪式兽使用了「野兽咆哮」⇒ 通知轰击储进二阶段");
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
