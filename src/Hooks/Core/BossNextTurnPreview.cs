using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 「她**下一回合**要干什么」的预览意图（用户 2026-12-15：「把**意图表**（大部分 boss 的意图都是固定的）
/// 和特殊效果的具体效果喂给它」）。
///
/// 为什么需要它：第三方 AI 顾问 **SpireAdvisor** 的「下一手预测」（反编译 `ObsEncoder.ForecastWalk`）
/// 从 `NextMove.FollowUpStateId` 顺着状态机往前走一步 —— 对我们就是 `CHARBOSS_THINK`
/// （见 `Monsters/BossThinkState.cs`）。0.2.1265 起它读到的是一个占位的 `UnknownIntent`
/// （「诚实但没用」）。而**我们的 Boss 绝大多数是按剧本出牌的**（`BossScript` 逐回合写死），
/// 所以下一回合打什么其实是**已知的** —— 这里把那一回合的剧本牌换成意图列表，交给 THINK 状态去发布。
///
/// 口径（都包在 try/catch 里，任何一步失败就退回「未知」）：
///   · 只做**剧本型** Boss（真牌堆 brain 例如华丽猎、以及贪心 AI 一律未知 —— 那要等真手牌才知道）；
///   · 逐条走 `BossTurn.Cards`，跳过「这一回合不会真的打出去」的条目
///     （`ScriedFromDraw` / `HoldInstead` / `DiscardInstead*` / 没被点名的 `DisplayOnly`）+ 出牌顺序照剧本；
///   · 每张牌用**与战斗无关的副本**（`canonical.ToMutable()`）算意图：升级、`DamageOverride`、
///     `BlockOverride` 都按剧本盖上去，再走 `BossIntentBuilder.IntentsFor` —— 和玩家在面板上看到的
///     是同一把尺子（力量/虚弱/易伤/姿态… 都在那条管道里）；
///   · 最多 <see cref="MaxIntents"/> 条（顾问的预测表一行一个意图，别撑爆它的帧）。
/// </summary>
internal static class BossNextTurnPreview
{
    /// <summary>最多发几条意图（顾问的 forecast 表 `ForecastMaxCand` 是 6、`ForecastMaxRows` 是 256）。</summary>
    internal const int MaxIntents = 4;

    /// <summary>
    /// 第 <paramref name="bossTurn"/> 回合（她的回合号）的预览意图。
    /// 返回 **空列表** 只在「剧本明写这一回合她什么都不打」时出现（`Resolve` 返回空 `BossTurn`）；
    /// 算不出来一律返回 `[UnknownIntent]`（顾问据此记「未知」，不会当成 0 伤害）。
    /// </summary>
    internal static List<AbstractIntent> For(CharBossMonster? boss, int bossTurn)
    {
        try
        {
            if (boss?.Def == null) return Unknown();

            // 真牌堆 Boss（华丽猎那类）：下一回合的计划要看届时的牌堆/手牌 ⇒ 现在不可知
            if (GrandFinaleSilentBrain.Matches(boss)) return Unknown();

            var script = boss.Def.ScriptForAct(boss.ActIndex);
            var turn = script?.TurnAt(bossTurn);
            if (turn == null) return Unknown();

            // 「这一回合她什么都不打」（`BossScript.Resolve` 返回空 BossTurn 的写法）
            if (turn.Cards == null || turn.Cards.Count == 0) return new List<AbstractIntent>();

            int pendingDrop = 0, pendingRise = 0;
            try { pendingDrop = BossIntentBuilder.PendingDrop(boss.Creature); } catch { /* 当 0 */ }
            try { pendingRise = BossIntentBuilder.PendingRise(boss.Creature); } catch { /* 当 0 */ }
            var target = LocalPlayerCreature(boss);
            bool multiHere = false;
            try { multiHere = MultiplayerCardSwap.IsMultiplayer(boss); } catch { /* 当单人 */ }

            var result = new List<AbstractIntent>();
            foreach (var entry in turn.Cards)
            {
                if (result.Count >= MaxIntents) break;
                try
                {
                    if (entry?.Card == null) continue;
                    if (entry.ScriedFromDraw) continue;                       // 从抽牌堆直接丢，不打
                    if (entry.HoldInstead && !entry.StampedePlay) continue;    // 留到下回合
                    bool discardHere = entry.DiscardInstead
                                       || (entry.DiscardInsteadWhenMultiplayer && multiHere)
                                       || (entry.DiscardInsteadSingleOnly && !multiHere);
                    if (discardHere) continue;                                 // 被丢掉（奇巧那张单独算，这里保守跳过）
                    if (entry.DisplayOnly && !entry.AutoPlayed && entry.ForceIntents == BossIntentTag.None) continue;

                    // 剧本点名的「画这几种意图」（展示牌用）
                    if (entry.ForceIntents != BossIntentTag.None)
                    {
                        var forced = BossScriptPlanner.ForcedIntents(entry.ForceIntents);
                        if (forced != null) result.AddRange(forced);
                        continue;
                    }

                    var type = entry.Card;
                    try { type = MultiplayerCardSwap.Resolve(entry.Card, boss); } catch { type = entry.Card; }

                    var canonical = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
                    if (canonical == null) continue;

                    // 与战斗无关的副本：不改牌堆、不注册任何计数器（只借它算意图）
                    var probe = canonical.ToMutable();
                    if (probe == null) continue;
                    // ★ v0.2.1613：跟 `IntentGraphCompat.AscensionUpgrades` 同一个漏 —— 剧本里按张标的
                    //   「进阶 N 起升级」（`ScriptCard.UpgradeMinAscension`，如碎屑储第 2/6 回合的碰撞轨迹）以前没算。
                    try
                    {
                        bool ascUp = entry.UpgradeMinAscension > 0
                                     && (boss?.AscensionLevel ?? 0) >= entry.UpgradeMinAscension;
                        if ((entry.Upgraded || ascUp) && !probe.IsUpgraded) probe.UpgradeInternal();
                    }
                    catch { /* 忽略 */ }
                    try
                    {
                        if (entry.DamageOverride > 0) probe.DynamicVars.Damage.BaseValue = entry.DamageOverride;
                    }
                    catch { /* 忽略 */ }
                    try
                    {
                        if (entry.BlockOverride > 0) probe.DynamicVars["Block"].BaseValue = entry.BlockOverride;
                    }
                    catch { /* 忽略 */ }

                    var built = BossIntentBuilder.IntentsFor(probe, target, pendingDrop, pendingRise);
                    if (built != null) result.AddRange(built);
                }
                catch { /* 单张算不出来就跳过它 */ }
            }

            while (result.Count > MaxIntents) result.RemoveAt(result.Count - 1);
            return result.Count > 0 ? result : Unknown();
        }
        catch
        {
            return Unknown();
        }
    }

    /// <summary>「未知」：原版 `UnknownIntent`（顾问的模型认这个意图类型）。</summary>
    internal static List<AbstractIntent> Unknown()
        => new() { new UnknownIntent() };

    /// <summary>本机真人玩家的生物（多人各算自己那份；拿不到就用第一个真人玩家）。</summary>
    private static Creature? LocalPlayerCreature(CharBossMonster boss)
    {
        try
        {
            var combat = boss.Creature?.CombatState;
            if (combat == null) return null;
            try
            {
                var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature;
                if (me != null && me.IsAlive) return me;
            }
            catch { /* 落回下面 */ }
            foreach (var creature in combat.PlayerCreatures)
            {
                if (creature == null) continue;
                if (creature.Monster != null) continue;
                return creature;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
