using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **「预借时间」（`BORROWED_TIME` / `BorrowedTimePower`）在斗兽场里的两套语义**。
///
/// 用户 2026-12-07 口径：
/// > 「怪物获得预借时间时，眩晕一回合。角色boss获得时卡牌耗能应当正常增加，
/// >   这也可能导致其当回合有牌打不出来」
///
/// 背景（反编译 + 本仓 `docs/plans/cards-necrobinder.md`）：
/// 原版这张牌 = 「获得 1（能量）；**所有卡牌在本回合耗能增加** [ExtraCost]」，
/// 它靠 <c>BorrowedTimePower.TryModifyEnergyCostInCombat</c> 提高卡牌费用、在
/// <c>AfterSideTurnEnd</c> 里掉层。问题是 ——— **原版怪物没有「能量/卡牌」这个概念**，
/// 这个能力挂在怪物身上等于什么都不做（等于白送一个负面），所以在怪物互殴的竞技场里
/// 改成「眩晕一回合」才有实际意义。
///
/// 本文件只管**前半条**（原版怪 ⇒ 眩晕一回合）：
/// <list type="bullet">
///   <item>作用对象必须是**怪物**、且**不是我们的 <see cref="CharBossMonster"/>**；</item>
///   <item>只在**竞技场**（<see cref="Core.ArenaCompat.NoRealPlayers"/>）里生效
///     —— 正常对局恒 false，行为零变化；</item>
///   <item>眩晕走 <see cref="ArenaStunNextMove"/>：原版自己的 `CreatureCmd.Stun(creature, nextMoveId)`，
///     但第二参是「**晕完之后回到哪一招**」（`FollowUpStateId`）而**不是**眩晕态的 id
///     （v0.2.1702：以前传 `"STUNNED"` ⇒ 下一轮 `RollMove` 抛 `no valid state found: STUNNED`
///       ⇒ 回合循环 Task 死掉 ⇒ 全场卡死）。</item>
/// </list>
///
/// ⚠ 后半条（**我们的角色 Boss** 拿到它时「卡牌耗能正常增加」）不在本文件 ——
///   我们的能量是剧本自己记账的（`PlayerCombatState.Energy` 由 `PrepareTurn` 硬覆盖），
///   要让「耗能增加」真的影响规划，得在 `BossScriptPlanner` 的预算判定里加这笔，
///   见 `docs/plans/colosseum-intent-cost.md` §1.2 的后续项。
/// </summary>
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.AfterApplied))]
internal static class ArenaBorrowedTimeAdaptPatch
{
    /// <summary>`Creature.IsStunned =&gt; Monster?.NextMove.Id == "STUNNED"`（眩晕态的判据；⚠ 但那个 id
    /// **不能**当成 `CreatureCmd.Stun` 的第二参传回去，见 <see cref="ArenaStunNextMove"/>）。</summary>
    private const string StunnedMoveId = "STUNNED";

    /// <summary>
    /// 这只生物身上「预借时间」让它**每张牌多花几点能量**（用户口径：「角色 boss 获得时卡牌耗能
    /// 应当正常增加」）。给 <see cref="Core.BossScriptPlanner"/> 的预算判定用。
    /// 没有这个能力 ⇒ 0（正常对局恒 0）。
    /// </summary>
    internal static int ExtraCostFor(Creature? creature)
    {
        try
        {
            int direct = BorrowedAmountOf(creature);
            if (direct > 0) return direct;

            // ★★★ v0.2.1749（用户 2026-12-30：「斗兽场做过根除骨的斗蛐蛐适配，现在这个模组好像没有？」）——
            //   斗蛐蛐里**对面那只角色 Boss 的 power 挂在它的「影子生物」上**（`BorrowedTimeBossPower`
            //   给 `actor.Creature` 上「预借时间」，而斗蛐蛐里 actor = 对面 Boss 的影子 Player），
            //   可这里原来只读**怪物生物**身上的 `BorrowedTimePower` ⇒ 永远读到 0
            //   ⇒ 「角色 Boss 拿到预借时间，卡牌耗能 +N」这一半在斗蛐蛐里等于没生效
            //   （而 `ArenaBorrowedTimeAdaptPatch` 又明确不给角色 Boss 眩晕）。
            if (creature?.Monster is CharBossMonster boss)
            {
                try
                {
                    int viaShadow = BorrowedAmountOf(boss.Shadow?.Creature);
                    if (viaShadow > 0) return viaShadow;
                }
                catch { /* 忽略 */ }
            }
            return 0;
        }
        catch { return 0; }
    }

    /// <summary>这只生物身上「预借时间」的层数（没有就 0）。</summary>
    private static int BorrowedAmountOf(Creature? creature)
    {
        try
        {
            var power = creature?.GetPower<BorrowedTimePower>();
            if (power == null) return 0;
            return Math.Max(0, (int)Math.Round((double)power.Amount));
        }
        catch { return 0; }
    }

    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(PowerModel __instance)
    {
        try
        {
            // 只认「预借时间」这一个能力（`BorrowedTimePower` 没有重写 `AfterApplied`，
            // 所以打在基类上的这条 postfix 一定能收到它）。
            if (__instance is not BorrowedTimePower) return;

            // 只在竞技场：正常对局里这条链根本走不到（我们的根除骨是把这张牌给真人玩家的）
            if (!Core.ArenaCompat.NoRealPlayers) return;

            var owner = __instance.Owner;
            if (owner == null) return;
            if (owner.Monster == null) return;                          // 不是怪物 ⇒ 什么都不做
            if (owner.Monster is CharBossMonster) return;               // 我们的角色 Boss ⇒ 不眩晕（耗能那条另做）

            // 原版怪：眩晕一回合
            // ★ v0.2.1702：改走 `ArenaStunNextMove` —— 以前这里传 `"STUNNED"`（那是眩晕态的名字，
            //   不是「晕完之后回哪一招」），下一轮 `RollMove` 会抛 `no valid state found: STUNNED`
            //   ⇒ 回合循环 Task 死掉、全场卡死（与红蓝观时间扭曲同一个坑）。
            if (ArenaStunNextMove.TryStun(owner) && _logs++ < 12)
            {
                Logger.Log($"[CharBoss] 竞技场：原版怪「{owner.Name}」获得「预借时间」⇒ 眩晕一回合" +
                           "（怪物没有能量/卡牌，这个能力挂在它身上等于什么都不做）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 竞技场：预借时间⇒眩晕失败（不影响结算）: " + e.Message);
        }
    }
}
