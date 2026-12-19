using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// 攻击意图只记录**「这条打不打所有人」**（v0.2.1419，重做 v0.2.1410 那条被整体回滚的改动）。
///
/// 原版 `intents` 表里 `ATTACK.description` 长这样（zhs）：
/// <code>
/// 这个敌人将要[gold]攻击[/gold]{IsMultiplayer:所有人|}造成[blue]{Damage}[/blue]点伤害…
/// </code>
/// 那个 `IsMultiplayer` 由 `AbstractIntent.GetIntentDescription` 填成
/// `combatState.RunState.Players.Count &gt; 1` —— 也就是说「所有人」是**按玩家人数**显示的，
/// 跟这条意图到底打单体还是打全体毫无关系。用户 2026-12-18 要求改成按单体/群体。
///
/// ⚠⚠ v0.2.1410 那一版翻车的原因（这次刻意避开）：
///   把 `BossIntentBuilder.IntentsFor` 里的 `IsAoE(card) || aoeFromCaller` **无差别**标上去，
///   覆盖面太宽 ⇒ 罗汉手这种单体也写成「所有人」，用户截图投诉「所有单体的伤害全被你显示成所有人」。
/// 这一版改成**白名单**：
///   · 只有**明确知道**才标（`bool?`：`null` = 不知道 ⇒ **完全不接管**，交回原版按人数显示）；
///   · 标 `true` 的只有两大类：
///       (a) 我们自己的「无来源攻势」意图（每一处构造时都写死了 aoe，见 `SourcelessAttack.Make`）；
///       (b) 原版牌面 `TargetType == AllEnemies` 的牌（`BossIntentBuilder.IntentsFor` 末尾按牌面判）。
///   · 标 `false` 的只有 `TargetType == AnyEnemy / RandomEnemy`（随机在「跟踪锁定」下也只会打一个人）。
///   · 其余一律 `null` —— 不猜。
///   · **已定的标记不覆盖**（例如「强撑」自己是 `Self`，但挂在它底下的烟囱 5×2 是全体，那个 true 要留住）。
/// </summary>
internal interface IAllTargetsIntent
{
    /// <summary>true = 打所有人；false = 单体；null = 不知道（不接管）。</summary>
    bool? HitsAllTargets { get; set; }
}

internal static class BossIntentAoE
{
    private sealed class Flag
    {
        internal bool All;
    }

    /// <summary>给那些没有 <see cref="IAllTargetsIntent"/> 的原版意图类（`SingleAttackIntent` 等）用。</summary>
    private static readonly ConditionalWeakTable<AbstractIntent, Flag> _marks = new();

    private static bool _installed;

    /// <summary>打标记。<paramref name="all"/> 为 null 时**什么都不做**（不猜）。</summary>
    internal static void Mark(AbstractIntent? intent, bool? all)
    {
        if (intent == null || !all.HasValue) return;
        try
        {
            if (intent is IAllTargetsIntent ours)
            {
                if (!ours.HitsAllTargets.HasValue) ours.HitsAllTargets = all;
                return;
            }
            if (_marks.TryGetValue(intent, out _)) return;         // 已经标过 ⇒ 不覆盖
            var f = _marks.GetOrCreateValue(intent);
            f.All = all.Value;
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>这条意图有没有明确的「单体 / 全体」结论。没有就交回原版。</summary>
    internal static bool TryGet(AbstractIntent? intent, out bool all)
    {
        all = false;
        if (intent == null) return false;
        try
        {
            if (intent is IAllTargetsIntent ours)
            {
                if (ours.HitsAllTargets.HasValue) { all = ours.HitsAllTargets.Value; return true; }
                return false;
            }
            if (_marks.TryGetValue(intent, out var f)) { all = f.All; return true; }
        }
        catch { /* 纯显示 */ }
        return false;
    }

    /// <summary>按**牌面 `TargetType`** 给出白名单结论；拿不准就返回 null（交回原版）。</summary>
    internal static bool? FromTargetType(MegaCrit.Sts2.Core.Entities.Cards.TargetType tt)
    {
        switch (tt)
        {
            case MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies:
                return true;                       // 她的「所有敌人」= 所有玩家
            case MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy:
            case MegaCrit.Sts2.Core.Entities.Cards.TargetType.RandomEnemy:
                return false;                      // 随机也只会打被锁定的那位（跟踪锁定）
            default:
                return null;                       // Self / Ally / Osty / None… ⇒ 不猜
        }
    }

    /// <summary>挂 `AttackIntent.GetIntentDescription` 的后置：把 `IsMultiplayer` 换成「打不打所有人」。</summary>
    internal static void TryInstall()
    {
        if (_installed) return;
        try
        {
            // ⚠ 写死参数类型：`GetIntentDescription` 是 virtual + override，按名字找容易撞重载
            //   （项目里踩过：`NRunMusicController` 两个 `UpdateTrack` ⇒ AmbiguousMatchException）。
            // ⚠ 必须写全名：我们自己的命名空间里也有一个静态类 `CharacterBosses.Core.AttackIntent`
            var mi = typeof(MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent).GetMethod("GetIntentDescription",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(IEnumerable<Creature>), typeof(Creature) }, null);
            if (mi == null)
            {
                Logger.Log("[CharBoss] 「所有人」按单体/群体判定：找不到 AttackIntent.GetIntentDescription，跳过");
                return;
            }
            var post = typeof(BossIntentAoE).GetMethod(nameof(Postfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return;
            new Harmony(ModEntry.ModId).Patch(mi, postfix: new HarmonyMethod(post));
            _installed = true;
            Logger.Log("[CharBoss] 「所有人」按单体/群体判定：已挂上 AttackIntent.GetIntentDescription 后置（" +
                       "白名单 —— 只标 100% 确定的群体；猜不到的一律交回原版按人数显示）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 「所有人」按单体/群体判定：安装失败（忽略）: " + e.GetType().Name + ": " + e.Message);
        }
    }

    private static void Postfix(MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent __instance, ref LocString __result)
    {
        try
        {
            if (__result == null) return;
            if (!TryGet(__instance, out bool all)) return;       // 没标 ⇒ 原样交回
            __result.Add("IsMultiplayer", all);                  // 同名键是覆盖
        }
        catch { /* 纯显示 */ }
    }
}
