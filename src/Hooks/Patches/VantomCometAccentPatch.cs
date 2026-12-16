using System;
using CharacterBosses.Monsters;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// 碎屑储的**彗星命中**探针（v0.2.1329）：她那张彗星真正落到玩家身上的那一刻，通知 BGM 去写重音 3。
///
/// 用户口径（2026-12-16）：「**重音比彗星命中早一整个回合是何意味，肯定是要和彗星命中匹配啊**」。
/// 前几版写点全在「她出手之前」（`PlayPlannedCards` 入口 / 出牌循环前）⇒ 实测比命中早约 0.5 秒
/// （用户量的），用户要的是**同刻**。
///
/// 挂在两个「伤害真的落地」的唯一入口上（都是原版内部方法，签名跨版本稳定，且**不碰任何状态**）：
///   · <see cref="Creature.LoseHpInternal"/> —— 掉血（伤害 / 失血 / 反伤都走它）；
///   · <see cref="Creature.DamageBlockInternal"/> —— 伤害先吃格挡时走它（**全挡也算命中**，
///     否则玩家把彗星全挡住就永远听不到重音）。
/// 具体判据与去重都在 <see cref="Core.BossBgm.OnCometLanded"/> 里。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
internal static class VantomCometLoseHpPatch
{
    // ⚠ 只声明 `__instance` / `amount`：游戏 v0.114 起这个方法的 props 参数被删了，
    //   多声明一个参数会让整个补丁类挂不上（见 `LoseHpTracePatch` 那段注释）。
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (amount <= 0) return;
            Core.BossBgm.OnCometLanded(__instance);
        }
        catch { /* 绝不打断游戏 */ }
    }
}

/// <summary>伤害吃格挡的那一刻（全挡时 <see cref="Creature.LoseHpInternal"/> 不会被调到，这里补上）。</summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.DamageBlockInternal))]
internal static class VantomCometBlockPatch
{
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (amount <= 0) return;
            Core.BossBgm.OnCometLanded(__instance);
        }
        catch { /* 绝不打断游戏 */ }
    }
}
