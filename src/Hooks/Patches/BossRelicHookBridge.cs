using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 让 Boss 的**遗物**也能真正生效 —— 目前只服务一层「愤怒战」的两件遗物：
///
/// · **卡戎之灰** `CharonsAshes`：每消耗一张牌 → 对所有敌人 3 点伤害（`Unpowered`，可被格挡）。
///   她的「烙印 / 坚毅」每回合消耗一张手牌，按用户设计这 3 点是要打出来的。
/// · **奥利哈钢** `Orichalcum`：回合结束时若没有格挡 → 获得 6 格挡。
///
/// ## 为什么要「先压制原版、再由我们自己做一次」（2026-10-23 实测教训）
/// 第一版是「只在旁边补跑一次遗物钩子」，结果**玩家吃了两次 3 点伤害**（用户实测：
/// 「卡戎之灰会对玩家造成 3 点伤害 2 次」）—— 说明这两条钩子里至少有一条对影子 Player 的遗物
/// **本来就会派发一次**，我们再补一次就成了两倍。
/// 于是改成**确定性写法**：
///   1. 原版对「我们的 Boss」的这两条遗物钩子一律**压掉**（前缀返回 false）；
///   2. 由本文件**自己实现一次**同样的效果（数值都从遗物自己的 DynamicVar 读）。
/// 这样无论原版派不派发，最终都**恰好一次**。
///
/// ⚠ 只有 `BossDefinition.FireBossRelicHooks = true` 的 Boss（目前只有愤怒战）走这条路
/// ⇒ 真人玩家、其它 Boss 的行为一点不变。
/// </summary>
public static class BossRelicHookBridge
{
    /// <summary>这个遗物的主人是不是「要我们接管遗物钩子」的 Boss（给压制补丁用）。</summary>
    public static bool IsOurBossRelicPublic(RelicModel? relic) => IsOurBossRelic(relic);

    /// <summary>
    /// 这件遗物的主人是不是**任意一只我们的 Boss**（不要求 FireBossRelicHooks）。
    /// 用于「原版钩子必须压掉、效果由我们统一补」的遗物（目前是弹珠袋）。
    /// </summary>
    public static bool IsOwnedByOurBoss(RelicModel? relic)
    {
        try { return relic?.Owner?.Creature?.Monster is CharBossMonster; }
        catch { return false; }
    }

    /// <summary>这个遗物的主人是不是「要我们接管遗物钩子」的 Boss。</summary>
    private static bool IsOurBossRelic(RelicModel? relic)
    {
        try
        {
            if (relic?.Owner?.Creature?.Monster is not CharBossMonster boss) return false;
            return boss.Def != null && boss.Def.FireBossRelicHooks;
        }
        catch { return false; }
    }

    /// <summary>
    /// ★★ v0.2.1742（用户 2026-12-30：「塔罗愚在左边时，奥利哈刚给的格挡刚给就消失」）：
    /// **斗蛐蛐对局里左边（先手）的那只 Boss**。
    ///
    /// 原版把「回合结束」类遗物钩子（`Orichalcum.BeforeSideTurnEnd`）派发在**敌方侧回合结束** ——
    /// 而斗蛐蛐两只斗士同在敌方侧、左边那位先出手 ⇒ 她那一招打完之后**对面还要动一次**，
    /// 一直等到整轮末尾才轮到 `BeforeSideTurnEnd` ⇒ 那 6 点格挡发出来时对面已经打完了，
    /// 紧接着她下一回合开始就被清掉（日志实证 v0.2.1741：`17:51:27 敌方回合结束派发` →
    /// `BLK +6` → `17:51:28 回合开始清掉 6 点`）⇒ 玩家看到的就是「刚给就消失」。
    /// 正常玩家的「回合结束」正好在敌人动手之前 ⇒ 这里改成：左边那只的这条钩子由我们在
    /// **她出手结束时**（`CharBossMonster` 回合收尾，对面还没动）自己结一次，原版那次压掉。
    /// 右边（后手）时机本来就和原版一致，不动。
    /// </summary>
    internal static bool IsCricketLeftBoss(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return false;
            if (!Core.CricketDuelCompat.ActiveNow) return false;
            return Core.CricketDuelCompat.SideOf(boss.Creature) == 0;      // 0 = DuelSide.Left（先手）
        }
        catch { return false; }
    }

    /// <summary>同 <see cref="IsCricketLeftBoss"/>，从遗物这一侧问（压制补丁用）。</summary>
    internal static bool IsCricketLeftBossRelic(RelicModel? relic)
    {
        try { return relic?.Owner?.Creature?.Monster is CharBossMonster boss && IsCricketLeftBoss(boss); }
        catch { return false; }
    }

    private static CharBossMonster? BossOf(RelicModel? relic)
    {
        try
        {
            if (relic?.Owner?.Creature?.Monster is not CharBossMonster boss) return null;
            return boss.Def != null && boss.Def.FireBossRelicHooks ? boss : null;
        }
        catch { return null; }
    }

    private static RelicModel? FindRelic(CharBossMonster boss, string entry)
    {
        try
        {
            var relics = boss.Shadow?.Relics;
            for (int i = 0; i < (relics?.Count ?? 0); i++)
            {
                var relic = relics![i];
                if (relic == null) continue;
                string id;
                try { id = relic.Id.Entry; } catch { continue; }
                if (id == entry) return relic;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── 卡戎之灰：消耗一张牌 → 对所有敌人 N 点伤害 ───────────────────────────

    /// <summary>
    /// **待结算的「卡戎之灰」**（v0.2.450）。
    ///
    /// 为什么要改成「登记 + 稍后 await」而不是当场 `_ = …`：
    /// `Hook.AfterCardExhausted` 是 **void** 钩子，想 await 也 await 不了，于是以前只能 fire-and-forget。
    /// 那个任务会**跨过回合结束的校验和** —— 房主赶在 `After enemy turn end` 之前落地、客人没有，
    /// 直接联机不同步（玩家 2026-11-06 的诊断包：两名玩家恰好各差 7 点 = 速行者 4 + 卡戎之灰 3，
    /// 见 docs/plans/desync-2026-11-06-review.md）。
    /// 现在钩子里**只登记**，由 <see cref="FlushPendingAsync"/> 在
    /// 「她这一张牌打完」/「她回合收尾」这两个**两端都会被 await 的**同步点上结算。
    /// </summary>
    private static readonly List<(CharBossMonster Boss, PlayerChoiceContext Ctx, string Card)> Pending = new();

    /// <summary>消耗一张牌之后，替她**登记**一次「卡戎之灰」（真正的伤害见 <see cref="FlushPendingAsync"/>）。</summary>
    internal static void FireAfterCardExhausted(CardModel? card, PlayerChoiceContext? ctx, bool causedByEthereal)
    {
        try
        {
            if (card?.Owner?.Creature?.Monster is not CharBossMonster boss) return;
            if (boss.Def == null || !boss.Def.FireBossRelicHooks || ctx == null) return;

            bool hasAshes = FindRelic(boss, "CHARONS_ASHES") != null;
            // ★ v0.2.1015（用户 2026-11-30：添柴战进阶 9 改成「遗忘之魂」）：
            //   `ForgottenSoul.AfterCardExhausted` 也是「消耗一张牌 → 出伤」，同样必须由我们
            //   在**同步点**上结算（原版那条已被下面的前缀压掉）。
            bool hasSoul = FindRelic(boss, "FORGOTTEN_SOUL") != null;
            if (!hasAshes && !hasSoul) return;                         // 没这两件遗物就不登记

            string entry;
            try { entry = card!.Id.Entry; } catch { entry = card!.GetType().Name; }

            if (hasAshes)
            {
                lock (Pending)
                {
                    if (Pending.Count >= 16) Pending.RemoveAt(0);      // 极端情况别撑爆
                    Pending.Add((boss, ctx, entry));
                }
                Logger.Log($"[CharBoss] 卡戎之灰：{entry} 被消耗 → **登记**一次（等她这一张牌打完再结算，" +
                           "避免 fire-and-forget 跨过回合结束的校验和）");
            }

            if (hasSoul)
            {
                lock (PendingSoul)
                {
                    if (PendingSoul.Count >= 16) PendingSoul.RemoveAt(0);
                    PendingSoul.Add((boss, ctx, entry));
                }
                Logger.Log($"[CharBoss] 遗忘之魂：{entry} 被消耗 → **登记**一次（同一张牌打完再结算）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 卡戎之灰兜底异常: " + e.Message);
        }
    }

    /// <summary>
    /// 待结算的「**遗忘之魂**」（`ForgottenSoul`，v0.2.1015）：每消耗一张牌 → 单体 `Damage`
    /// （原版 1 点、`Unpowered`）。和卡戎之灰同一套「登记 + 同步点结算」写法。
    ///
    /// ★ v0.2.1076：原版是**随机一名**敌人，本模组按「随机敌人效果收窄成她锁定的那位」统一口径
    ///   ⇒ 实际打谁不再随机（也不再消耗共享 RNG），见 <see cref="RunForgottenSoulAsync"/>。
    /// </summary>
    private static readonly List<(CharBossMonster Boss, PlayerChoiceContext Ctx, string Card)> PendingSoul = new();

    /// <summary>
    /// 把登记的「卡戎之灰」全部结算掉（**必须被 await**）。
    /// <paramref name="onlyFor"/> 非空时只结算这只 Boss 的（别把别人的抢到这个时点）。
    /// </summary>
    internal static async Task FlushPendingAsync(CharBossMonster? onlyFor = null)
    {
        while (TryTake(Pending, onlyFor, out var item))
            await RunCharonsAshesAsync(item.Boss, item.Card, item.Ctx);

        // ★ v0.2.1015：遗忘之魂也在这里一起结清（同一条同步点）
        while (TryTake(PendingSoul, onlyFor, out var soul))
            await RunForgottenSoulAsync(soul.Boss, soul.Card, soul.Ctx);
    }

    /// <summary>从待结算表里取一条（同一张锁；<paramref name="onlyFor"/> 非空时只取这只 Boss 的）。</summary>
    private static bool TryTake(List<(CharBossMonster Boss, PlayerChoiceContext Ctx, string Card)> list,
                                CharBossMonster? onlyFor,
                                out (CharBossMonster Boss, PlayerChoiceContext Ctx, string Card) item)
    {
        lock (list)
        {
            item = default;
            if (list.Count == 0) return false;
            int idx = onlyFor == null ? 0 : list.FindIndex(p => ReferenceEquals(p.Boss, onlyFor));
            if (idx < 0) return false;
            item = list[idx];
            list.RemoveAt(idx);
            return true;
        }
    }

    /// <summary>
    /// 结算一次「遗忘之魂」：反编译 `ForgottenSoul.AfterCardExhausted` 的原版写法是
    /// `Rng.CombatTargets.NextItem(HittableEnemies)` **随机挑一名**，然后
    /// `CreatureCmd.Damage(..., DynamicVars.Damage, ...)`（`DamageVar(1, ValueProp.Unpowered)`：
    /// 不吃力量、可被格挡）。
    ///
    /// ★★ v0.2.1076（用户 2026-12-03：「添柴战的遗忘之魂多人时好像是随机打的」）：
    ///   原版确实随机，但**本模组对「Boss 的随机敌人效果」一律收窄成她锁定的那位**
    ///   （群蛇形态 / 暗黑球 / 招架盾 / 弹跳类全是这条口径，见
    ///   `Patches/SerpentFormLockOnPatch`、`Patches/DarkOrbLockOnPatch`、
    ///   `Patches/ParryShieldBossPatch`）。理由两条：
    ///     ① 单人局她就是只打你；多人局随机打别人会和「跟踪锁定」的显示 / 玩家预期打架
    ///        （`BossDamagePredictor.ExtraRowDamage` 的注释里本来就写着「随机攻击在跟踪锁定下也只打他」）；
    ///     ② **不再消耗 `Rng.CombatTargets`** —— 那是整局共享的 RNG，各端各自 `NextItem` 一次
    ///        很容易在联机里分叉（本项目历史上已因为类似的 fire-and-forget 查过好几轮）。
    /// </summary>
    private static async Task RunForgottenSoulAsync(CharBossMonster boss, string cardEntry, PlayerChoiceContext ctx)
    {
        try
        {
            var relic = FindRelic(boss, "FORGOTTEN_SOUL");
            var me = boss.Creature;
            var combat = me?.CombatState;
            if (relic == null || me == null || combat == null || !me.IsAlive) return;

            var candidates = new List<Creature>();
            try
            {
                foreach (var c in combat.HittableEnemies)
                    if (c != null && c.IsAlive && !ReferenceEquals(c, me)) candidates.Add(c);
            }
            catch { /* 取不到就空 */ }
            if (candidates.Count == 0) return;

            // ① 先取「她锁定的那位」（单人局就是唯一那位玩家）
            Creature? target = null;
            try
            {
                var locked = Core.BossLockOn.TargetFor(boss)?.Creature;
                if (locked != null && locked.IsAlive && candidates.Contains(locked)) target = locked;
            }
            catch { /* 拿不到锁定关系就走下面的兜底 */ }

            // ② 兜底：**确定性**地挑一位（按玩家 NetId 升序，两端必然一致），绝不掷 RNG
            if (target == null)
            {
                target = candidates
                    .OrderBy(c => SafeNetId(c))
                    .ThenBy(c => SafeCreatureName(c), StringComparer.Ordinal)
                    .FirstOrDefault() ?? candidates[0];
                Logger.Log($"[CharBoss] 遗忘之魂：拿不到跟踪锁定 ⇒ 按 NetId 升序取 {target.Name}" +
                           "（不用随机数，避免联机两端分叉）");
            }

            decimal damage = 1m;
            try { damage = relic.DynamicVars.Damage.BaseValue; } catch { /* 用 1 */ }

            Logger.Log($"[CharBoss] 遗忘之魂：{cardEntry} 被消耗 → 对 {target.Name} 造成 {damage} 点伤害" +
                       $"（她锁定的那位；候选 {candidates.Count} 名，**不再随机**）");
            await CreatureCmd.Damage(ctx, target, relic.DynamicVars.Damage, me);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 遗忘之魂兜底失败: " + e.Message);
        }
    }

    private static async Task RunCharonsAshesAsync(CharBossMonster boss, string cardEntry, PlayerChoiceContext ctx)
    {
        try
        {
            var relic = FindRelic(boss, "CHARONS_ASHES");
            var me = boss.Creature;
            var combat = me?.CombatState;
            if (relic == null || me == null || combat == null || !me.IsAlive) return;

            decimal damage = 3m;
            try { damage = relic.DynamicVars.Damage.BaseValue; } catch { /* 用 3 */ }
            if (damage <= 0) return;

            // 照抄原版：对所有「可命中的敌人」造成 Unpowered 伤害（不吃力量、可被格挡）
            var targets = new List<Creature>();
            try
            {
                foreach (var c in combat.HittableEnemies)
                    if (c != null && c.IsAlive && !ReferenceEquals(c, me)) targets.Add(c);
            }
            catch { /* 取不到就空 */ }
            if (targets.Count == 0) return;

            Logger.Log($"[CharBoss] 卡戎之灰：{cardEntry} 被消耗 → 对 " +
                       $"{string.Join(",", targets.ConvertAll(t => t.Name))} 造成 {damage} 点伤害");
            await CreatureCmd.Damage(ctx, targets, damage, ValueProp.Unpowered, me);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 卡戎之灰兜底失败: " + e.Message);
        }
    }

    /// <summary>生物的 NetId（拿不到就 0 —— 只用于「确定性排序」，不参与任何玩法判定）。</summary>
    private static ulong SafeNetId(Creature? creature)
    {
        try { return creature?.Player?.NetId ?? 0UL; } catch { return 0UL; }
    }

    /// <summary>生物名字（拿不到就给空串，同样只用于确定性排序）。</summary>
    private static string SafeCreatureName(Creature? creature)
    {
        try { return creature?.Name ?? string.Empty; } catch { return string.Empty; }
    }

    // ── 奥利哈钢：回合结束没有格挡 → 获得 N 格挡 ─────────────────────────────
    /// <summary>她回合结束：替她结算「奥利哈钢」（原版那条已被本文件压掉）。</summary>
    internal static async Task FireSideTurnEnd(CharBossMonster boss, PlayerChoiceContext ctx)
    {
        // ★ v0.2.450：**先把她这一回合登记过、还没结算的「卡戎之灰」结清**
        //   —— 这是她回合收尾前的最后一个同步点，保证那 3 点群伤一定算在回合结束校验和之内。
        try { await FlushPendingAsync(boss); }
        catch (Exception e) { Logger.Log("[CharBoss] 卡戎之灰收尾结算失败（忽略）: " + e.Message); }

        try
        {
            if (boss?.Def == null) return;
            // ★ v0.2.1742：斗蛐蛐左边的 Boss 也走这条（原版那次派发晚了一整拍，见 IsCricketLeftBoss）
            bool cricketLeft = IsCricketLeftBoss(boss);
            if (!boss.Def.FireBossRelicHooks && !cricketLeft) return;
            var me = boss.Creature;
            if (me == null || !me.IsAlive) return;

            var relic = FindRelic(boss, "ORICHALCUM");
            if (relic == null) return;
            if (me.Block > 0) return;      // 原版条件：回合结束时**没有**格挡才给

            decimal block = 6m;
            try { block = relic.DynamicVars.Block.BaseValue; } catch { /* 用 6 */ }
            if (block <= 0) return;

            await CreatureCmd.GainBlock(me, relic.DynamicVars.Block, null);
            Logger.Log($"[CharBoss] 奥利哈钢：她回合结束没有格挡 → 获得 {block} 点格挡（现在 {me.Block}）" +
                       (cricketLeft ? "【斗蛐蛐左边先手：这一笔在她出手结束时给，对面还没动手；原版那次派发已压掉】" : string.Empty));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 奥利哈钢兜底失败: " + e.Message);
        }
    }
}

/// <summary>压掉原版的「卡戎之灰」——由 <see cref="BossRelicHookBridge"/> 自己做一次。</summary>
[HarmonyPatch(typeof(CharonsAshes), nameof(CharonsAshes.AfterCardExhausted))]
public static class BossRelicSuppressCharonsAshesPatch
{
    [HarmonyPrefix]
    public static bool Prefix(CharonsAshes __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)) return true;
        __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task，留 null 会让调用方 await null 崩
        return false;
    }
}

/// <summary>
/// 压掉原版的「**遗忘之魂**」（`ForgottenSoul`）——v0.2.1015（添柴战进阶 9 改用它）。
/// 由 <see cref="BossRelicHookBridge"/> 自己按同一套「登记 + 同步点结算」做一次，
/// 免得原版那条 fire-and-forget 跨过回合结束的校验和（卡戎之灰踩过的坑）。
/// 反编译 111 / 113 一致：
/// <code>
/// M public override Task AfterCardExhausted(PlayerChoiceContext, CardModel card, bool _)
/// </code>
/// </summary>
[HarmonyPatch(typeof(ForgottenSoul), nameof(ForgottenSoul.AfterCardExhausted))]
public static class BossRelicSuppressForgottenSoulPatch
{
    [HarmonyPrefix]
    public static bool Prefix(ForgottenSoul __instance, ref Task __result)
    {
        try
        {
            if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)) return true;
            __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task
            return false;
        }
        catch { return true; }
    }
}

/// <summary>压掉原版的「奥利哈钢」——由 <see cref="BossRelicHookBridge"/> 自己做一次。</summary>
[HarmonyPatch(typeof(Orichalcum), nameof(Orichalcum.BeforeSideTurnEndVeryEarly))]
public static class BossRelicSuppressOrichalcumVeryEarlyPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Orichalcum __instance, ref Task __result)
    {
        // v0.2.1742：斗蛐蛐左边（先手）的 Boss 也压 —— 原版那次派发要到整轮末尾（对面已打完），
        // 由 BossRelicHookBridge.FireSideTurnEnd 在她出手结束时结。
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)
            && !BossRelicHookBridge.IsCricketLeftBossRelic(__instance)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>压掉原版的「奥利哈钢」（真正加格挡的那一条）。</summary>
[HarmonyPatch(typeof(Orichalcum), nameof(Orichalcum.BeforeSideTurnEnd))]
public static class BossRelicSuppressOrichalcumPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Orichalcum __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)
            && !BossRelicHookBridge.IsCricketLeftBossRelic(__instance)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>压掉原版的「吊灯」——由 <see cref="BossHookBridge.ChandelierEnergyBonusAtTurnStart"/>
/// 在 `PrepareTurn` 里按卡面加进本回合预算（否则可能双份，或者被 `pcs.Energy = …` 覆盖成 0）。</summary>
[HarmonyPatch(typeof(Chandelier), nameof(Chandelier.AfterSideTurnStart))]
public static class BossRelicSuppressChandelierPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Chandelier __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

#if STS2_111
/// <summary>
/// 压掉原版「灯笼」给**观者那只**影子玩家的 +1（用户 2026-11-16 第 1 条）。
///
/// 反编译 `Relics.Lantern.AfterSideTurnStart`：
/// <code>
/// if (participants.Contains(Owner.Creature) &amp;&amp; Owner.PlayerCombatState.TurnNumber &lt;= 1)
///     await PlayerCmd.GainEnergy(1, Owner);
/// </code>
/// 它是在**她回合开始之后**才到账的，而剧本计划早在**玩家回合**就排完了（那时只有 2 费）
/// ⇒ 面板显示「只打打击」、实际她打完打击又用补打通道打出了警惕。
/// 现在这笔由 `PrepareTurn` 的预算统一给（规划期就能看到 3 费），这里把原版这条压掉以免双份。
///
/// ⚠ 只压**观者**（BossDevotionPower 未安装时不生效）—— 其它 32 只 Boss 的能量账一个字节都不动。
///
/// ★★★ v0.2.1283（用户 2026-12-15：「把带刺手甲换成贤者之石，**在贤者之石后面加上灯笼**」）：
///   **华丽猎也带上灯笼了**。她的能量同样是 `PrepareTurn` 里那张写死的预算（`pcs.Energy` 被直接赋值）
///   ⇒ 和观者同一个坑：预算里 +1 之后，原版这条钩子还会在她回合开始时再加 1 ⇒ 必须先压掉，
///   否则第 1 回合会变成 **5 费**（本该 4）。所以判据从「只有观者」扩成「观者 **或** 华丽猎」。
/// </summary>
[HarmonyPatch(typeof(Lantern), nameof(Lantern.AfterSideTurnStart))]
public static class BossRelicSuppressLanternForWatcherPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Lantern __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOwnedByOurBoss(__instance)) return true;
        bool budgeted = false;
        try
        {
            budgeted = __instance.Owner?.Creature?.GetPower<Powers.BossDevotionPower>() != null;
            if (!budgeted)
            {
                budgeted = CharacterBosses.Core.GrandFinaleSilentScript.IsGrandFinale(
                    __instance.Owner?.Creature?.Monster as Monsters.CharBossMonster);
            }
        }
        catch { budgeted = false; }
        if (!budgeted) return true;

        __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task，留 null 会让调用方 await null 崩
        return false;
    }
}
#endif

/// <summary>压掉原版的「佩尔之泪」——由 <see cref="BossHookBridge.PaelsTearsBonus"/> 在
/// `PrepareTurn` 里按卡面加进本回合预算。
///
/// ★ 2026-11-15（用户：「佩尔之泪的加费效果好像被重复实现了，一回合给他加了 4 费」）：
///   反编译 `PaelsTears.AfterSideTurnStart(...)` —— 它是**真的会跑到**的（影子玩家是合法 `Player`，
///   遗物钩子照收），于是它给的那 2 点又叠在我们已经算进预算的那 2 点之上 ⇒ 一共 4 点。
///   和「吊灯」同一类问题，同样处理：**只留我们自己那一次**。
/// </summary>
[HarmonyPatch(typeof(PaelsTears), nameof(PaelsTears.AfterSideTurnStart))]
public static class BossRelicSuppressPaelsTearsPatch
{
    [HarmonyPrefix]
    public static bool Prefix(PaelsTears __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}

/// <summary>
/// 压掉原版「烫嘴可可」给**我们的 Boss**（影子玩家）的那一次 +4 能量。
///
/// ★ v0.2.1240（用户 2026-12-14：「把**佩尔之肉**换成**烫嘴可可**（第一回合获得 4 费）」）。
/// 反编译 `VeryHotCocoa.AfterSideTurnStart`：
/// <code>
/// if (participants.Contains(Owner.Creature) && Owner.PlayerCombatState.TurnNumber &lt;= 1)
///     await PlayerCmd.GainEnergy(DynamicVars.Energy.BaseValue /* 4 */, Owner);
/// </code>
/// 形状和「佩尔之泪 / 吊灯 / 赤牛」**完全一样** ⇒ 反编译实证它们是**真的会跑到**的
/// （影子玩家是合法 `Player`，遗物钩子照收，见上面 `BossRelicSuppressPaelsTearsPatch` 的复盘）。
///
/// 但它到账的时点在她回合开始**之后**，而她的整手计划是在**玩家回合**就排完的
/// （那时 `pcs.Energy` 只有预算值），更要紧的是 `CharBossMonster.PrepareTurn` 里
/// `pcs.Energy = …` 会把任何更早到账的能量硬覆盖掉 ⇒ **不能靠它**。
/// 现在这 +4 由 `GrandFinaleSilentScript.EnergyForTurn` 直接算进第 1 回合预算
/// （`PrepareTurn` 里那张写死的能量表），所以原版这条必须压掉，**保证恰好一次**。
/// 真人玩家的烫嘴可可完全不受影响（只看主人是不是我们的 Boss）。
/// </summary>
[HarmonyPatch(typeof(VeryHotCocoa), nameof(VeryHotCocoa.AfterSideTurnStart))]
public static class BossRelicSuppressVeryHotCocoaPatch
{
    [HarmonyPrefix]
    public static bool Prefix(VeryHotCocoa __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOwnedByOurBoss(__instance)) return true;
        __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task，留 null 会让调用方 await null 崩
        return false;
    }
}

/// <summary>压掉原版的「弹珠袋」——由 <see cref="BossRelicHookBridge"/> 在战斗开始时自己做一次
/// （否则可能和她身上那件一起触发两次易伤）。</summary>
[HarmonyPatch(typeof(BagOfMarbles), nameof(BagOfMarbles.BeforeSideTurnStart))]
public static class BossRelicSuppressBagOfMarblesPatch
{
    [HarmonyPrefix]
    public static bool Prefix(BagOfMarbles __instance, ref Task __result)
    {
        // ★ v0.2.525（用户 2026-11-09 第三次口径：「**你拦掉原版的，然后仿照原版的在战斗开始时触发一次**。
        //   而且你这易伤又持续三回合了」）：
        //   v0.2.524 放行原版是错的 —— 反编译 `BagOfMarbles.BeforeSideTurnStart`：
        //     `participants.Contains(Owner.Creature) && Owner.PlayerCombatState.TurnNumber <= 1`
        //       → 对 `HittableEnemies` 施加易伤
        //   它的判定是「可命中敌人」而不是阵营，而她把影子玩家的遗物也算成监听者
        //   ⇒ 这条在我们**已经在战斗开始补过一次**之后又给玩家加了一层（实测日志同一次战斗里
        //   「施加后 = 1」紧接着「玩家侧快照 = VULNERABLE:2」）。
        //   所以这里必须**压掉**，只留我们自己那一次（见
        //   `BossHookBridge.SideTurn.GrantBagOfMarblesVulnerableAtCombatStart`）。
        if (!BossRelicHookBridge.IsOwnedByOurBoss(__instance)) return true;
        __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task，留 null 会让调用方 await null 崩
        return false;
    }
}

/// <summary>
/// 压掉原版的「覆甲在第 1 回合玩家回合开始给格挡」（`PlatingPower.BeforeSideTurnStart`）。
///
/// 反编译：`if (side != Player) return; if (Owner.IsPlayer) return; if (RoundNumber &gt; 1) return;
///          return CreatureCmd.GainBlock(Owner, Amount, Unpowered, null);`
/// 也就是「敌人身上有覆甲 ⇒ 第 1 回合**玩家**回合开始时给等量格挡」。
///
/// 我们给 Boss 补覆甲（护喉甲）是**异步 fire-and-forget**（`TaskHelper.RunSafely`），
/// 可能晚于这个时点 ⇒ 多人实测「一端 +12 格挡、另一端没有」（10 vs 22）。
/// 改成确定性写法：这条对**我们的 Boss**一律压掉，由
/// <c>BossHookBridge.GrantGorgetPlatingAtCombatStart</c> 在挂上覆甲之后自己补一次等量格挡。
///
/// 对我们 Boss 的其它覆甲来源没有影响：玩家回合永远在第 1 回合**先**于她的回合，
/// 所以「她打出岩石铠甲拿到覆甲」时 `RoundNumber` 早就不满足 `&lt;= 1`，原版本来也不会给这笔格挡。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Powers.PlatingPower),
              nameof(MegaCrit.Sts2.Core.Models.Powers.PlatingPower.BeforeSideTurnStart))]
public static class BossRelicSuppressPlatingTurnStartPatch
{
    [HarmonyPrefix]
    public static bool Prefix(MegaCrit.Sts2.Core.Models.Powers.PlatingPower __instance, ref Task __result)
    {
        try
        {
            if (__instance?.Owner?.Monster is not CharBossMonster) return true;
            __result = Task.CompletedTask;   // ⚠ 必须给：目标返回 Task
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 压掉原版「明耀酊剂」留下的 `RadiancePower.AfterEnergyReset`（每个回合开始 +1 能量）。
///
/// 炼药猎喝「明耀酊剂」后，那 3 个回合每回合 +1 能量。我们是在 `PrepareTurn` 里**主动算进规划**的
/// （否则规划期按 2 费算，第二回合的「夜魇」会被判成打不起 —— 用户 2026-10-25 实测）。
/// 既然规划期已经给了，这里就把原版那条压掉，免得同一回合加两次。
/// 只压**我们的 Boss**，真人玩家喝明耀酊剂一点不变。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Powers.RadiancePower),
              nameof(MegaCrit.Sts2.Core.Models.Powers.RadiancePower.AfterEnergyReset))]
public static class BossRadianceSuppressPatch
{
    [HarmonyPrefix]
    public static bool Prefix(MegaCrit.Sts2.Core.Models.Powers.RadiancePower __instance, ref Task __result)
    {
        try
        {
            if (__instance?.Owner?.Monster is not CharBossMonster) return true;
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 把 `Hook.AfterCardExhausted` 的最后一步接上：每张牌被消耗后，替「我们的 Boss」结算一次卡戎之灰。
/// （原版对遗物的那条已经在上面的前缀里压掉了，所以最终只会结算一次。）
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardExhausted))]
public static class BossRelicExhaustPatch
{
    [HarmonyPostfix]
    public static void Postfix(PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        try { BossRelicHookBridge.FireAfterCardExhausted(card, choiceContext, causedByEthereal); }
        catch (Exception e) { Logger.Log("[CharBoss] 消耗钩子桥接异常: " + e.Message); }
    }
}

/// <summary>
/// 压掉原版「锚」（`Anchor.BeforeCombatStart`）对**我们 Boss** 的那一次 —— 影子玩家本来就收不到
/// 这条广播，而我们在 `BossHookBridge.FireCombatStart` 里按卡面补了一次（见那里的注释）。
/// 万一某个游戏版本开始广播给影子玩家，这里也不会变成双份。
/// </summary>
[HarmonyPatch(typeof(Anchor), nameof(Anchor.BeforeCombatStart))]
public static class BossRelicSuppressAnchorPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Anchor __instance, ref Task __result)
    {
        if (!BossRelicHookBridge.IsOurBossRelicPublic(__instance)) return true;
        __result = Task.CompletedTask;
        return false;
    }
}