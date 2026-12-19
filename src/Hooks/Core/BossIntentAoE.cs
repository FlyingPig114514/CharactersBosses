using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// **「这条意图打的是不是所有人」标记** —— 用户 2026-12-18：
/// &gt; 「群体/单体攻击牌 + 新意图的『所有人』改按**单体/群体**判定，不再取决于是否多人」
///
/// 背景：原版 `intents.ATTACK.description` 里那三个字是 `{IsMultiplayer:所有人|}`，而
/// `AbstractIntent.GetIntentDescription` 把 `IsMultiplayer` 填成
/// `combatState.RunState.Players.Count &gt; 1` —— 也就是说**联机时连单体攻击都写着「所有人」**，
/// 单人时连群体攻击都不写。这在我们的 Boss 上尤其错：它们的「打谁」是**剧本**决定的
/// （跟踪锁定 / 群蛇形态收窄到她锁的那位 / 刀扇之后小刀变全体…），和人数没关系。
///
/// 做法：我们的每个攻势意图都带一个 <see cref="HitsAllTargets"/> 标记
/// （`null` = 还没定，这时保持原版行为 ⇒ 零回归），由造意图的那一层按**牌的多目标与否**填：
/// <list type="bullet">
///   <item>`BossIntentBuilder.IntentsFor`：`IsAoE(card) || aoeFromCaller`；</item>
///   <item>`BossPotionRow.IntentFor`：爆裂安瓿 = 全体 / 火焰药水 = 单体；</item>
///   <item>`BossOrbSim.AppendIntents`：玻璃球激发 = 全体，闪电 / 暗黑 = 单体；</item>
///   <item>`SourcelessAttackIntent` 由构造参数直接给死（群蛇形态 / 遗忘之魂 = 单体…）。</item>
/// </list>
/// 然后挂一个 `AttackIntent.GetIntentDescription` 的**后置**，把 `IsMultiplayer` 覆盖成这个标记
/// （`LocString.Add` 对同名键是**覆盖**，见 `LocString.AddObj` 的 `TryAdd` 分支）。
/// 只对我们的意图生效（`__instance is IAllTargetsIntent`）⇒ 原版怪一个字都没动。
/// </summary>
internal interface IAllTargetsIntent
{
    /// <summary>true = 打所有人（描述里写「所有人」）；false = 单体；null = 不接管（按原版多人判断）。</summary>
    bool? HitsAllTargets { get; set; }
}

internal static class BossIntentAoE
{
    private static int _logs;

    /// <summary>给一条意图打标记（已经定了的不覆盖 —— 例如群蛇形态永远是单体）。</summary>
    internal static void Mark(AbstractIntent? intent, bool aoe)
    {
        try
        {
            if (intent is IAllTargetsIntent m && m.HitsAllTargets == null) m.HitsAllTargets = aoe;
        }
        catch { /* 纯显示 */ }
    }

    internal static void Mark(IEnumerable<AbstractIntent>? intents, bool aoe)
    {
        if (intents == null) return;
        foreach (var it in intents) Mark(it, aoe);
    }

    internal static void LogOnce(string what, bool aoe)
    {
        if (_logs++ < 30) Logger.Log($"[CharBoss] 「所有人」判定（按单体/群体，不看人数）：{what} → {(aoe ? "全体" : "单体")}");
    }

    internal static bool Installed { get; private set; }

    internal static void TryInstall()
    {
        if (Installed) return;
        try
        {
            var target = AccessTools.Method(typeof(MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent),
                                           "GetIntentDescription");
            if (target == null)
            {
                Logger.Log("[CharBoss] 「所有人」按单体/群体判定：找不到 AttackIntent.GetIntentDescription，保持原版（按人数）");
                return;
            }
            var harmony = new Harmony("CharacterBosses.IntentAoE");
            harmony.Patch(target, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(BossIntentAoEPatch), nameof(BossIntentAoEPatch.Postfix))));
            Installed = true;
            Logger.Log("[CharBoss] 「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 「所有人」按单体/群体判定安装失败（保持原版按人数）：" + e.Message);
        }
    }
}

/// <summary>把描述里的 `IsMultiplayer` 覆盖成我们自己的「打不打所有人」。</summary>
internal static class BossIntentAoEPatch
{
    private static int _errLogs;

    internal static void Postfix(AbstractIntent __instance, ref LocString? __result)
    {
        try
        {
            if (__result == null) return;
            if (__instance is not IAllTargetsIntent m) return;
            if (m.HitsAllTargets is not bool aoe) return;
            __result.Add("IsMultiplayer", aoe);
        }
        catch (Exception e)
        {
            if (_errLogs++ < 4) Logger.Log("[CharBoss] 「所有人」判定后置失败（按原版）：" + e.Message);
        }
    }
}
