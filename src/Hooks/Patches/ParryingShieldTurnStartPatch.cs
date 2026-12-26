using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **招架盾在她回合开始时结算**（★ 2026-12-11，用户两次订正后的最终口径）：
///
/// > 「并不是在她回合结束时记账，而是延迟到和触发时间一致，即下回合开始时。
/// >   玩家是可以通过造成伤害让她的格挡降到 10 以下来规避招架盾的 6 点伤害的。」
/// > 「第一回合因为战斗开始时锚给了 10 格挡，如果不打她招架盾也应该让她对玩家造成 6 点伤害。」
///
/// 所以判定用的是**她回合开始那一刻的格挡**（那时玩家这一回合的攻击已经把它削过，但还没被回合开始清掉）：
///
///   · `Patches/ParryingShieldBossPatch`：把她这一侧回合**结束**时原版那一刀整个压掉（不记账、不结算）；
///   · 本类：`Hook.BeforeSideTurnStart`（敌方一侧 = 她这一侧开始了）里读她**此刻**的格挡 ——
///     够门槛就打 `ParryingShield.Damage`（6，`ValueProp.Unpowered` 无来源伤害），
///     目标固定为她**锁定的那位玩家**（拿不到锁定对象才退回原版口径：`Rng.CombatTargets` 随机）。
///
/// 为什么挂 `BeforeSideTurnStart` 而不是 `AfterSideTurnStart`：回合开始的**清格挡**发生在两者之间，
/// After 一侧读到的格挡已经是 0 了（钻石头冠那次实测就是这么发现的）。
///
/// 为什么用「Prefix 快照 + Postfix 包一层」而不是把整个钩子拦掉：`BeforeSideTurnStart` 还要派发给
/// 毒/再生这些模型，拦掉会破坏它们的结算顺序。Prefix 只把格挡值抄进
/// `CharBossMonster.ParryBlockReady`（同步、不跨 await），Postfix 把原版那串 Task 包一层
/// 「先 await 完原版、再打招架盾」⇒ 钩子顺序不变、两端都在同一个同步点结算。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeSideTurnStart),
    new[] { typeof(ICombatState), typeof(CombatSide), typeof(IReadOnlyList<Creature>) })]
internal static class ParryingShieldTurnStartPatch
{
    /// <summary>她回合开始、清格挡**之前**把格挡抄下来（同步，不跨 await）。</summary>
    [HarmonyPrefix]
    public static void Prefix(ICombatState combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Enemy || combatState == null) return;
            var boss = FindFleshBoss(combatState);
            if (boss == null) return;
            boss.ParryBlockReady = (int)(boss.Creature?.Block ?? 0);
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 招架盾：回合开始抄格挡失败（本次不结算）: " + e.Message); } catch { /* 忽略 */ }
        }
    }

    /// <summary>原版那串钩子跑完之后，再结算招架盾。</summary>
    [HarmonyPostfix]
    public static void Postfix(ICombatState combatState, CombatSide side, ref Task __result)
    {
        try
        {
            if (side != CombatSide.Enemy || combatState == null) return;
            var boss = FindFleshBoss(combatState);
            if (boss == null) return;

            var original = __result;
            __result = RunAsync(original, boss);
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 招架盾：回合开始结算登记失败（本次不结算）: " + e.Message); } catch { /* 忽略 */ }
        }
    }

    private static async Task RunAsync(Task? original, CharBossMonster boss)
    {
        try { if (original != null) await original; } catch { /* 原版自己炸了也照样结算 */ }
        await ParryAsync(boss);
    }

    private static async Task ParryAsync(CharBossMonster boss)
    {
        int block;
        try
        {
            block = boss.ParryBlockReady;
            boss.ParryBlockReady = 0;
        }
        catch { return; }

        try
        {
            if (!FleshBone.IsFlesh(boss)) return;
            if (!FleshBone.HasRelic(boss, "PARRYING_SHIELD")) return;

            int threshold = FleshBone.ParryBlockThreshold;
            int damage = FleshBone.ParryDamageAmount;

            var owner = boss.Creature;
            if (owner == null || !owner.IsAlive) return;

            if (block < threshold)
            {
                if (FleshBone.FleshLogs++ < 20)
                {
                    Logger.Log($"[CharBoss] 招架盾：她回合开始格挡 {block} < 门槛 {threshold} ⇒ 本回合不触发" +
                               "（玩家把她的格挡打下来了）");
                }
                return;
            }

            // 目标：她锁定的那位玩家（多人只打他）；拿不到锁定对象时退回原版口径（随机一个敌方）
            Creature? target = null;
            try { target = BossLockOn.TargetFor(boss)?.Creature; } catch { target = null; }

            // ★ v0.2.1665：**竞技场 / 斗蛐蛐里「随机一个敌方」会随到她自己**。
            //   原因：竞技场里两只怪都在 `CombatSide.Enemy` ⇒ `HittableEnemies` 就是「敌方整边」，
            //   里面包含血肉骨本人（用户 2026-12-26 实测日志：
            //   `招架盾：… ⇒ 对她锁定的 血肉骨 造成 6 点无来源伤害`）；
            //   而 `BossLockOn.TargetFor` 在 `NoRealPlayers` 下只认「对面那只角色 Boss 的影子玩家」，
            //   对面是原版怪（乐加维林族母）时返回 null ⇒ 落进原版那条随机分支。
            //   竞技场里她的对手就是「异阵营的那一只」，直接问 `ArenaCompat.ArenaOpponents`（斗蛐蛐按 duel side）。
            if (target == null && ArenaCompat.NoRealPlayers)
            {
                try
                {
                    var pool = ArenaCompat.ArenaOpponents(owner);
                    if (pool.Count > 0) target = pool[0];
                }
                catch { target = null; }
            }

            if (target == null)
            {
                try
                {
                    var runState = Core.MultiBossPlan.RunStateOrNull();
                    var rng = runState?.Rng?.CombatTargets;
                    var pool = boss.CombatState?.HittableEnemies;
                    if (rng != null && pool != null) target = rng.NextItem(pool);
                }
                catch { target = null; }
            }

            // ★ v0.2.1665：无论走哪条路，**绝不能打自己**（竞技场里她自己也在 `HittableEnemies` 里）。
            if (target != null && ReferenceEquals(target, owner)) target = null;
            if (target == null || !target.IsAlive) return;

            var ctx = new BlockingPlayerChoiceContext();
            await MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(ctx, target, damage, ValueProp.Unpowered, owner);

            if (FleshBone.FleshLogs++ < 20)
            {
                Logger.Log($"[CharBoss] 招架盾：她回合开始格挡 {block} ≥ 门槛 {threshold} ⇒ " +
                           $"对她锁定的 {target.Name} 造成 {damage} 点无来源伤害");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 招架盾（回合开始结算）失败: " + e.Message);
        }
    }

    /// <summary>场上那只「血肉骨」（只有她带招架盾）。</summary>
    private static CharBossMonster? FindFleshBoss(ICombatState combatState)
    {
        try
        {
            var creatures = combatState.Creatures as IEnumerable<Creature> ?? Array.Empty<Creature>();
            foreach (var c in creatures)
            {
                if (c?.Monster is CharBossMonster boss && FleshBone.IsFlesh(boss)) return boss;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
