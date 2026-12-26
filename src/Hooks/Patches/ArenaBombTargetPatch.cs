using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using MegaCrit.Sts2.Core.Helpers;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 / 竞技场：储君的「炸弹」只炸对面**（用户 2026-12-26：「储君炸弹怎么炸自己？」+
/// 「但是我刚刚看到储君身上也有被炸的特效」）。
///
/// ==================== 反编译 `TheBombPower.BeforeSideTurnEnd` ====================
/// <code>
/// if (!participants.Contains(base.Owner)) return;
/// if (base.Amount > 1) { await PowerCmd.Decrement(this); return; }
/// Flash();  await Cmd.CustomScaledWait(0.2f, 0.4f);
/// foreach (var e in base.CombatState.HittableEnemies)      // ← ① 冒烟特效（**在伤害之前**）
///     NCombatRoom.Instance?.CombatVfxContainer.AddChildSafely(NFireSmokePuffVfx.Create(e));
/// await Cmd.CustomScaledWait(0.2f, 0.4f);
/// await CreatureCmd.Damage(choiceContext, base.CombatState.HittableEnemies, base.DynamicVars.Damage, base.Owner);  // ← ② 伤害
/// await PowerCmd.Remove(this);
/// </code>
/// 竞技场里 `HittableEnemies` 是**两边一起**（那一刻认不出出手方）⇒
/// ① 那份**冒烟特效**会先在**她自己**身上点一次（`Patches/ArenaFriendlyFirePatch` 只拦得住 ② 的伤害
///   ⇒ 所以用户看到「储君身上也有被炸的特效」却没掉血）；
/// ② 伤害那条虽然被友伤补丁剔掉了自己，但既然要动，就**整段接管**：特效与伤害都只落在**对面那一侧**。
///
/// 只在竞技场（`ArenaCompat.NoRealPlayers`）里接管；正常对局一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(TheBombPower), nameof(TheBombPower.BeforeSideTurnEnd))]
internal static class ArenaBombTargetPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(TheBombPower __instance, PlayerChoiceContext choiceContext, CombatSide side,
                               IEnumerable<Creature> participants, ref Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;                 // 正常对局：原版

            var owner = __instance?.Owner;
            if (owner == null || participants == null) return true;

            bool participating = false;
            try { participating = System.Linq.Enumerable.Contains(participants, owner); }
            catch { participating = false; }
            if (!participating) { __result = Task.CompletedTask; return false; }   // 原版同样直接 return

            var targets = ArenaCompat.ArenaOpponents(owner);
            if (targets == null || targets.Count == 0) return true;      // 认不出对手 ⇒ 交回原版

            __result = BoomAsync(__instance!, choiceContext, owner, targets);
            return false;
        }
        catch { return true; }
    }

    private static async Task BoomAsync(TheBombPower power, PlayerChoiceContext ctx, Creature owner,
                                        List<Creature> targets)
    {
        try
        {
            if (power.Amount > 1)
            {
                await PowerCmd.Decrement(power);
                return;
            }

            await Cmd.CustomScaledWait(0.2f, 0.4f);

            // 冒烟特效只点在对面上（原版点的是 HittableEnemies —— 竞技场里连她自己一起点）
            foreach (var t in targets)
            {
                if (t == null) continue;
                try
                {
                    var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                    var node = MegaCrit.Sts2.Core.Nodes.Vfx.NFireSmokePuffVfx.Create(t);
                    if (room?.CombatVfxContainer != null && node != null)
                        room.CombatVfxContainer.AddChildSafely(node);
                }
                catch { /* 纯表现 */ }
            }

            await Cmd.CustomScaledWait(0.2f, 0.4f);
            await CreatureCmd.Damage(ctx, targets, power.DynamicVars.Damage, owner);
            await PowerCmd.Remove(power);

            if (_logs++ < 20)
            {
                string names = "";
                foreach (var t in targets) names += (names.Length > 0 ? " | " : "") + (t?.Name ?? "?");
                Logger.Log($"[CharBoss] 竞技场炸弹：{owner.Name} 的炸弹只炸对面 [{names}]" +
                           $"{power.DynamicVars.Damage.BaseValue} 点（原版取 `HittableEnemies` ⇒ " +
                           "竞技场里连她自己身上都会先点一次冒烟特效，然后再被友伤补丁剔掉伤害）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场炸弹结算失败: " + e.Message); }
    }
}
