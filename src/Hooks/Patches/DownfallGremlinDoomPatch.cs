using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **崩坠（Downfall）地精小队 × 灾厄** 的适配（用户 2026-12-02）：
///
/// > 当有一只地精死于灾厄时，清除地精小队身上的所有灾厄（不然后面就会一只接着一只死）；
/// > 如果是被攻击给打死了的话就保留灾厄。
///
/// 为什么必须专门处理：灾厄（<see cref="DoomPower"/>）是挂在 <c>player.Creature</c> 上的**能力**，
/// 而地精小队换人时崩坠只搬血量（`active.SetCurrentHpInternal(player.Creature.CurrentHp)` +
/// `GremlinsRunModel.SetPlayerHp(player.Creature, 下一只的 HP)`），**能力层数原样留在
/// `player.Creature` 上** ⇒ 下一只地精回合结束时又满足「灾厄 ≥ 生命值」⇒ 一只接一只地死。
///
/// 判据（只认「死于灾厄」这一条路，被打死不碰）：
///   反编译 `DoomPower`：`BeforeSideTurnEnd`（玩家侧）/ `AfterSideTurnEnd`（敌方侧）→
///   `GetDoomedCreatures(side)`（`CurrentHp &lt;= Amount` 的那些）→ **`DoomKill(creatures)`** →
///   逐个 `CreatureCmd.Kill`。所以只要挂在 `DoomKill` 上，拿到的就是「因为灾厄而死」的名单，
///   而普通攻击打死的走的是 `CreatureCmd.Damage` → `Kill`，**不会**经过这里。
///
/// 时序：`DoomKill` 是 async，Harmony 的 postfix 在它*拿到 Task*时就跑了 ——
/// 所以这里**把 Task 包一层**，等 `DoomKill` 真正跑完（此时崩坠的死亡拦截器已经换完人）
/// 再清灾厄，避免在它还没走完换人流程时动能力。
/// </summary>
[HarmonyPatch(typeof(DoomPower), nameof(DoomPower.DoomKill))]
internal static class DownfallGremlinDoomPatch
{
    [HarmonyPrefix]
    private static void Prefix(IReadOnlyList<Creature> creatures)
    {
        try
        {
            if (creatures == null || creatures.Count == 0) return;
            if (DownfallGremlinCompat.GremlinsCharacterType == null) return;   // 没装崩坠 ⇒ 直接不管

            foreach (var creature in creatures)
            {
                if (!DownfallGremlinCompat.IsGremlinPlayerCreature(creature)) continue;
                Logger.Log($"[CharBoss] 崩坠兼容：地精 {creature.Name} 死于灾厄（还剩 " +
                           $"{DownfallGremlinCompat.LivingGremlinPets(creature.Player)} 只替补）" +
                           " ⇒ DoomKill 结束后清掉灾厄");
                break;
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 崩坠兼容：DoomKill 前缀失败: " + e.Message); }
    }

    /// <summary>
    /// 把 `__result` 换成一个「先 await 原 `DoomKill`，再清灾厄」的 Task。
    /// ⚠ 不能写成普通 postfix 里直接 `await`（postfix 是 void），也不能 fire-and-forget（顺序会乱）——
    ///   原调用方 `await DoomKill(...)`，它 await 的必须是我们返回的这个包装 Task。
    /// </summary>
    [HarmonyPostfix]
    private static void Postfix(ref Task __result, object[] __args)
    {
        try
        {
            if (__result == null) return;
            if (DownfallGremlinCompat.GremlinsCharacterType == null) return;

            var doomed = (__args != null && __args.Length > 0) ? __args[0] as IReadOnlyList<Creature> : null;
            if (doomed == null || doomed.Count == 0) return;

            // 先把「因为灾厄死的玩家」挑出来（DoomKill 内部会把 creature 干掉 / 换人，之后再看就得岔了）
            var victims = new List<MegaCrit.Sts2.Core.Entities.Players.Player>();
            foreach (var creature in doomed)
            {
                if (!DownfallGremlinCompat.IsGremlinPlayerCreature(creature)) continue;
                var player = creature.Player;
                if (player != null && !victims.Contains(player)) victims.Add(player);
            }
            if (victims.Count == 0) return;

            __result = WrapAsync(__result, victims);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 崩坠兼容：DoomKill 后置失败（不改原 Task）: " + e.Message);
        }
    }

    private static async Task WrapAsync(Task inner, List<MegaCrit.Sts2.Core.Entities.Players.Player> victims)
    {
        try
        {
            if (inner != null) await inner;
        }
        catch
        {
            // 原逻辑炸了也要照常清灾厄（finally 里做）
        }
        finally
        {
            foreach (var player in victims)
            {
                try { await DownfallGremlinCompat.ClearDoomAsync(player); }
                catch (Exception e) { Logger.Log("[CharBoss] 崩坠兼容：清灾厄失败: " + e.Message); }
            }
        }
    }
}
