using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #12：无色储一拿到「缚魂锁链」就立刻刷新当回合的手牌与意图**
/// （用户 2026-12-09：「当然，他身上没有缚魂锁链时牌不会被锁，**获得该 debuff 后立刻刷新当回合意图**」）。
///
/// 挂点：`PowerModel.AfterApplied(applier, cardSource)` **后置** —— 这是所有 power 施加完都会走的一步；
/// 只认 `ChainsOfBindingPower` + 主人是我们的「无色储」（`Core/ArenaBindings.Applies`）。
/// 刷新动作复用 `CharBossMonster.RebuildForSwitch`（重建剧本手牌 + 重排计划 + 重算意图 + 刷手牌栏）,
/// 而 `BossScriptRunner.BuildHand` 里已经接了锁牌表 ⇒ 重建出来就是「只剩这一回合能打的那些牌」。
///
/// ⚠ 只在竞技场语义下有意义，但这里不额外判竞技场（`ArenaBindings` 只认「无色储 + 有锁链」；
/// 正常对局里锁链是给真人玩家的，不会挂到我们 Boss 身上 ⇒ 天然不触发）。
/// </summary>
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.AfterApplied))]
internal static class ArenaChainsOfBindingPatch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(PowerModel __instance, Task __result)
    {
        try
        {
            if (__instance is not ChainsOfBindingPower) return;
            if (__instance.Owner?.Monster is not CharBossMonster boss) return;
            if (!ArenaBindings.Applies(boss)) return;

            if (_logs++ < 8)
                Logger.Log($"[CharBoss] #12 缚魂锁链挂上了（{boss.Id.Entry}）⇒ 一帧后重建当回合手牌/意图");
            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(RefreshSoon(boss));
        }
        catch (Exception e)
        {
            if (_logs++ < 8) Logger.Log("[CharBoss] #12 缚魂锁链刷新失败（忽略）: " + e.Message);
        }
    }

    private static async Task RefreshSoon(CharBossMonster boss)
    {
        try
        {
            await Task.Delay(60);            // 让施加流程先跑完，再重建手牌/计划
            ArenaBindings.OnBindingApplied(boss);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] #12 缚魂锁链：延迟刷新失败（忽略）: " + e.Message);
        }
    }
}
