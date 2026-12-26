using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 / 竞技场：无厌沙虫「吃」的时候先吃仆从储的仆从（一次只吃 1 只），吃不到才吃他本人**
/// （用户 2026-12-26：「让无厌沙虫优先吃他的仆从（1次只吃1个单位），但是攻击只打他」）。
///
/// ==================== 原版「吃」是怎么发生的（反编译） ====================
/// <code>
/// // TheInsatiable.LiquifyMove：给每个 target 生成一份 SandpitPower（沙坑），Target = 那位受害者
/// sandpitPower.Target = target;  PowerCmd.Apply(ctx, sandpitPower, base.Creature, SandpitAmount, base.Creature, null);
///
/// // SandpitPower.AfterRemoved（沙坑倒计时归零 = 开吃）
/// await CreatureCmd.TriggerAnim(base.Owner, "EatPlayerTrigger", 0f);
/// foreach (var c in AllAffectedCreatures)              // = Target.Player.Creature + Target.Pets
///     if (c.IsPlayer || c.Monster is Osty) await CreatureCmd.Kill(c, null, force: true);
/// </code>
/// 竞技场里 `target` 就是我们那只 Boss（`ArenaCompat` 把「对手」算成异阵营的怪）
/// ⇒ 它直接把储君整个人吞了（实测日志：`效果追踪 HP REGENT_MINION_BOSS −308（格挡 0 HP 308/375）`
/// 就是 `CreatureCmd.Kill` 把剩下的血一次性扣光）。
///
/// ==================== 修法 ====================
/// 只在竞技场里接管**这一刻**：如果被吃的那个 Boss 身上还有活着的仆从
/// （<see cref="BossMinionMonster"/>，仆从储召唤的那些），就改吃**一只**仆从
/// （`BossMinionMonster.FirstAlive`，按 CombatId 最小 ⇒ 确定性），Boss 本人这一轮不掉血；
/// 一只仆从都没有时才照原版吃 Boss。
///
/// 至于「攻击只打他」：竞技场里原版怪的攻击本来就被
/// `ColosseumArenaTargetingPatch.HittableEnemiesPatch` 收窄成**优先打我们的角色 Boss**
/// （v0.2.1164 用户口径），所以这一条不需要再动。正常对局一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(SandpitPower), nameof(SandpitPower.AfterRemoved))]
internal static class ArenaInsatiableEatsMinionPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(SandpitPower __instance, Creature oldOwner, ref Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;                       // 正常对局：原版

            var victim = __instance?.Target;
            if (victim == null) return true;
            if (oldOwner == null || victim.IsDead) return true;                // 原版这两种情形也直接 return

            // ⚠ 沙坑也可能直接贴在**仆从**身上（`LiquifyMove` 那回合没有攻击意图 ⇒ 竞技场里
            //   两边都会被贴上）。原版 `AllAffectedCreatures` 要读 `Target.Player.Creature`，
            //   而仆从没有 Player ⇒ 空引用。这里直接按「吃掉这只仆从」结算。
            if (victim.Monster is BossMinionMonster sitting)
            {
                // 沙坑贴在仆从身上 ⇒ 吃掉它，倒计时重新挂在它主人（储君）身上。
                __result = EatMinionAsync(__instance, sitting.Summoner, victim);
                return false;
            }

            if (victim.Monster is not CharBossMonster boss) return true;       // 只接管「被吃的是我们的 Boss」

            var minion = BossMinionMonster.FirstAlive(boss);
            if (minion == null) return true;                                   // 一只仆从都没有 ⇒ 照原版吃 Boss

            __result = EatMinionAsync(__instance, boss, minion);
            return false;
        }
        catch { return true; }
    }

    private static async Task EatMinionAsync(SandpitPower sandpit, CharBossMonster? boss, Creature minion)
    {
        try
        {
            if (_logs++ < 20)
            {
                string who = boss?.Creature == null
                    ? "（沙坑本来就贴在这只仆从身上）"
                    : $"本来要吞掉 {boss.Creature.Name}（剩下 {boss.Creature.CurrentHp} 点血）⇒ ";
                Logger.Log($"[CharBoss] 竞技场开吃：无厌沙虫 {who}改吃仆从 {minion.Name}" +
                           "（一次只吃 1 只；吃完重新挂满层沙坑，倒计时归零再吃下一只）");
            }

            // 原版那一下咬的动画 + 音效（拿不到节点也不影响结果）
            try { SfxCmd.Play("event:/sfx/enemy/enemy_attacks/the_insatiable/the_insatiable_finisher"); }
            catch { /* 纯表现 */ }
            try
            {
                var eater = sandpit?.Owner;
                if (eater != null) await CreatureCmd.TriggerAnim(eater, "EatPlayerTrigger", 0f);
            }
            catch { /* 纯表现 */ }
            await Cmd.Wait(0.5f);

            // ⚠ 别用 `CreatureCmd.Kill(c, null, true)` —— 那个 3 参重载在 0.111 那份参考程序集里没有
            //   （111 目标直接 CS1501）。照 `BossMinionMonster.KillAllOf` 的老办法：一发大伤害收掉。
            await CreatureCmd.Damage(new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext(),
                new[] { minion }, 9999m, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, sandpit?.Owner);

            // ★★★ v0.2.1676（用户 2026-12-26：「让沙虫吃完一只后重新开始沙坑倒计时，倒计时归零后吃下一只」）：
            //   沙坑是「倒计时归零 → 吃一次」。吃完一只仆从之后要**重新挂一份满层沙坑**（和
            //   `TheInsatiable.LiquifyMove` 完全同一套：新建实例 + `Target = 受害者` +
            //   `PowerCmd.Apply(ctx, power, 沙虫, 满层, 沙虫, null)`，Owner 是沙虫、Target 是被吃的那位），
            //   于是：倒计时重新走 → 归零 → 再吃一只（此时 `FirstAlive` 会给出剩下的下一只）；
            //   一只都不剩时，那一次归零就走原版吃储君本人。
            //   倒计时层数照原版：普通 4 / 恐惧 3（`TheInsatiable.SandpitAmount`）；
            //   每「敌方回合开始」减 1（`SandpitPower.AfterSideTurnStartLate`），斗蛐蛐里就是每整轮 −1。
            try
            {
                var worm = sandpit?.Owner;
                var victim = (Creature?)(boss?.Creature ?? sandpit?.Target);
                if (worm != null && victim != null && victim.IsAlive && !victim.IsDead)
                {
                    int amount = SandpitAmountOf(worm);
                    var fresh = (SandpitPower)MegaCrit.Sts2.Core.Models.ModelDb.Power<SandpitPower>().ToMutable();
                    fresh.Target = victim;
                    await PowerCmd.Apply(new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext(),
                        fresh, worm, amount, worm, null);
                    if (_logs <= 20)
                    {
                        Logger.Log($"[CharBoss] 竞技场开吃：沙坑倒计时重新挂上（{victim.Name}，{amount} 层）" +
                                   "—— 归零时会再吃一只仆从，没有仆从了才吃储君本人");
                    }
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 竞技场开吃：重挂沙坑倒计时失败（忽略）: " + e.Message); }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场开吃（改吃仆从）失败: " + e.Message); }
    }

    /// <summary>沙虫的「沙坑倒计时」层数（`TheInsatiable.SandpitAmount`，private：普通 4 / 恐惧 3）。</summary>
    private static int SandpitAmountOf(Creature? worm)
    {
        try
        {
            var monster = worm?.Monster;
            if (monster == null) return 4;
            var prop = monster.GetType().GetProperty("SandpitAmount",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            if (prop != null && prop.GetValue(monster) is int n && n > 0) return n;
        }
        catch { /* 反射不到就用普通档 */ }
        return 4;
    }
}
