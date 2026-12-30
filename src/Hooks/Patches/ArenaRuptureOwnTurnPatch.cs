using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1758（用户 2026-12-30：「放血战的撕裂在斗蛐蛐时判定有问题吧，怎么敌方打他也加力量」）：
/// **竞技场（斗蛐蛐 / 斗兽场）里「撕裂」只在他自己出手的那一会儿触发，被对手打不涨力量。**
///
/// ## 反编译（0.111 / 0.113 / 0.115 三个版本一致）`RupturePower.AfterDamageReceived`
/// <code>
/// if (target == Owner &amp;&amp; result.UnblockedDamage &gt; 0 &amp;&amp; CombatState.CurrentSide == Owner.Side)
///     PowerCmd.Apply&lt;StrengthPower&gt;(…, Amount, …);
/// </code>
/// 原版语义（真人玩家）：`CurrentSide == Owner.Side` 就等于「你自己的回合」⇒ 只有自己回合内掉血才涨力量 ✓。
///
/// ## 竞技场里为什么对手打他也涨
/// 竞技场里**两只斗士都在 `CombatSide.Enemy`**（斗蛐蛐按 `DuelSlot` 分边、斗兽场靠克隆方），
/// 于是整轮里 `CurrentSide` 都是 `Enemy` ⇒ `CurrentSide == Owner.Side` **恒真**
/// ⇒ 对面那只打过来（不在他的回合）也照涨力量。
/// 日志实证（20:33，斗蛐蛐 放血战 vs 腐化之心）：
/// `带毒刺击：腐化之心 对 放血战 造成未格挡伤害 3` → 紧接着放血战的 `STRENGTH_POWER +1`。
///
/// ## 修法
/// 前缀拦一下：竞技场里「目标是他 + 有未被格挡的伤害」这一档，改问
/// <see cref="ArenaCompat.CurrentActor"/>「现在是谁在出手」（斗蛐蛐是 `CricketArena.IsPerforming`、
/// 斗兽场是 `CurrentActorId`、牌在结算时是 `BossCardSelector.ActingBoss`）：
///   · 出手的是**他自己这只 Boss**（怪物生物或它的影子玩家生物都算同一只）⇒ 交原版照跑（含
///     「由牌造成的掉血先记账、等那张牌打完再给力量」那套逻辑）；
///   · 出手的是别人 ⇒ 跳过（不涨力量）；
///   · 认不出谁在出手 ⇒ 也交原版（宁可不动）。
/// ⚠ 正常对局 `NoRealPlayers` 恒 false ⇒ 一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class ArenaRuptureOwnTurnPatch
{
    private static int _logs;

    [HarmonyPatch(typeof(RupturePower), nameof(RupturePower.AfterDamageReceived))]
    [HarmonyPrefix]
    private static bool AfterDamageReceivedPrefix(RupturePower __instance, Creature? target,
                                                  DamageResult result, ref Task __result)
    {
        // ★★★ v0.2.1759（用户 2026-12-30：「怎么心脏的连击打放血战打了两下就没有了？后面的十几下呢？」）：
        //   上一版这里 `return false` 时**没有给 `__result` 赋值** —— 被跳过的原方法返回 `Task`，
        //   不赋值就是 **null**；`Hook.AfterDamageReceived` 那条链 `await` 它 ⇒
        //   `Hook+<AfterDamageReceived>d__30.MoveNext` 抛 NullReferenceException
        //   ⇒ 整个 `AttackCommand.Execute`（心脏的 `BLOOD_SHOTS_MOVE`，多段连击）当场中断
        //   ⇒ 实机就是「连击打了两下就没了」。跳过必须 `__result = Task.CompletedTask`。
        try
        {
            if (__instance == null) return true;
            if (!ArenaCompat.NoRealPlayers) return true;                  // 正常对局：原版

            var owner = __instance.Owner;
            if (owner == null || !ReferenceEquals(target, owner)) return true;   // 不是他自己掉血 ⇒ 原版也不理
            int unblocked = 0;
            try { unblocked = result.UnblockedDamage; } catch { unblocked = 0; }
            if (unblocked <= 0) return true;

            var actor = ArenaCompat.CurrentActor(__instance.CombatState);
            if (actor == null) return true;                               // 认不出谁在出手 ⇒ 交原版

            if (SameBossSide(owner, actor)) return true;                  // 确实是他自己这一手 ⇒ 原版照跑

            if (_logs++ < 20)
            {
                string who = "?", by = "?";
                try { who = owner.Name ?? "?"; } catch { /* 忽略 */ }
                try { by = actor.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 竞技场撕裂：{who} 掉了 {unblocked} 点未被格挡的生命，" +
                           $"但此刻出手的是 {by}（不是他自己的回合）⇒ **不涨力量**" +
                           "（竞技场里双方都在 Enemy 侧 ⇒ 原版 `CurrentSide == Owner.Side` 恒真会误触发）");
            }
            __result = Task.CompletedTask;      // ⚠ 跳过必须给返回值，否则 await null → NRE（v0.2.1759）
            return false;
        }
        catch { return true; }
    }

    /// <summary>这两只生物是不是「同一只 Boss」（怪物生物 ↔ 它的影子玩家生物都算同一只）。</summary>
    private static bool SameBossSide(Creature? a, Creature? b)
    {
        try
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            var ba = BossOf(a);
            var bb = BossOf(b);
            return ba != null && bb != null && ReferenceEquals(ba, bb);
        }
        catch { return false; }
    }

    /// <summary>这个生物是某只我们角色 Boss 的（怪物生物或它的影子生物）。</summary>
    private static CharBossMonster? BossOf(Creature? creature)
    {
        try
        {
            if (creature == null) return null;
            if (creature.Monster is CharBossMonster direct) return direct;
            var combat = creature.CombatState;
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not CharBossMonster boss) continue;
                try { if (ReferenceEquals(boss.Shadow?.Creature, creature)) return boss; }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
