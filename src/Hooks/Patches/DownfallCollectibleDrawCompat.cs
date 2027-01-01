using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// 崩坠「**收藏家藏品堆**」的抽牌特判（v0.2.1545，用户 2026-12-22）。
///
/// 用户原话：「目前进入收藏家藏品堆（不在创意工坊的那个 downfall 的机制）的**机械将神**（观者 mod）
/// 在被从收藏堆中抽出时不会变成 2 张奇迹，疑似是收藏堆用的是检索导致的。能不能做特判？」
///
/// 反编译实证（`mods_disabled\Downfall\Downfall.dll`）：
/// <code>
/// CollectorCmd.DrawCollected(ctx, player)        → DownfallCardCmd.DrawFromCustomPile(ctx, player, CollectorPile.Collected)
/// CollectorCmd.DrawCollected(ctx, player, amount)→ DownfallCardCmd.DrawFromCustomPile(ctx, player, CollectorPile.Collected, amount)
/// // DrawFromCustomPile 内部：取自定义牌堆里的牌 → ApplyAfflictionsFromEnemies →
/// //   DownfallHook.AfterCustomDraw(...) → CardPileCmd.Add(card, PileType.Hand, …)
/// </code>
/// ⇒ **不经过原版抽牌流程**，所以 `Hook.AfterCardDrawn` 一次都不会广播；而观者的「机械将神」把它写成
/// `AfterCardDrawn(choiceContext, drawnCard, fromHandDraw)`：抽到时给 `DynamicVars.Cards`（= 2）张「奇迹」，
/// 再把自己消耗掉（`Watcher.Code.Cards.Rare.DeusExMachina` / `WatcherMod.WatcherDeusExMachina`，两个观者 mod 各一份，
/// 类名相同）。所以藏品取出来只有 1 张牌、没有 2 张奇迹。
///
/// 做法（**只特判这一张牌**）：给 `DownfallCardCmd.DrawFromCustomPile` 的两个重载挂 Harmony 后缀，
/// 等它真的把牌塞进手牌后，检查 `CardPileAddResult.cardAdded`：类型名是 `DeusExMachina` 时，
/// **反射调它自己的 `AfterCardDrawn(ctx, card, false)`**（照它原版那一刻会做的事：2 张奇迹 + 消耗自己）。
///  • 幂等：`Done` 集合按**牌实例**去重 ⇒ 「取出」与之后万一被正常抽到不会各触发一次（变 4 张奇迹）；
///  • 其它藏品卡一个字节都不动；
///  • 崩坠没装（找不到 `DownfallCardCmd`）⇒ 什么都不做，2 秒后再探一次。
/// </summary>
internal static class DownfallCollectibleDrawCompat
{
    private const string CardCmdFullName = "Downfall.DownfallCode.Commands.DownfallCardCmd";

    private static bool _installed;
    private static long _lastProbeMs;
    private static bool _loggedMissing;
    private static int _logs;

    /// <summary>已经补触发过的牌实例（幂等账本；引用相等即可，牌实例每场都是新的）。</summary>
    private static readonly HashSet<CardModel> Done = new();

    private static long _lastSweepMs;

    /// <summary>
    /// ★★★ v0.2.1778（用户 2026-12-31：「我本机复现了一下，你自己看日志」+ 截图）：
    ///   日志实证：`已挂上 2 个 DrawFromCustomPile 补丁` 但**一次都没触发**（取机械降神时没有「补跑」那行）
    ///   ⇒ 这一版崩坠的「收藏堆检索取出」不走 `DrawFromCustomPile`。
    ///   所以加**兜底**：不管补丁有没有挂上，每 200ms 扫一遍真人的手牌，看到「藏品份的机械将神」就补跑它自己的
    ///   `AfterCardDrawn`（给 2 张奇迹 + 消耗自己；`Done` 集合按牌实例去重，一张只补一次）。
    /// </summary>
    private static void SweepHands()
    {
        try
        {
            long now = System.Environment.TickCount64;
            if (now - _lastSweepMs < 200) return;
            _lastSweepMs = now;

            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            foreach (var player in combat.Players)
            {
                var hand = player?.PlayerCombatState?.Hand?.Cards;
                if (hand == null) continue;
                foreach (var card in hand)
                {
                    if (card == null || Done.Contains(card)) continue;
                    string n = "", entry = "";
                    try { n = card.GetType().Name; entry = card.Id.Entry; } catch { continue; }
                    // ★ v0.2.1779：B 版观者的类名是 `WatcherMod.WatcherDeusExMachina`（不是 `DeusExMachina`）
                    //   ⇒ 按**牌名 entry** 认（日志里就是 `WATCHER_DEUS_EX_MACHINA`），不再只比类名。
                    if (!string.Equals(entry, "WATCHER_DEUS_EX_MACHINA", StringComparison.Ordinal)
                        && n.IndexOf("DeusExMachina", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    // ★ v0.2.1780（用户 2026-12-31：「你这是不再限制它在收藏堆了吗？…我们只是做这一个特殊兼容，
                    //   而不是要改这张牌的效果」）：**必须仍然是「藏品份」**才补 —— 只修「收藏堆检索取出不走抽牌」
                    //   这一个场景，玩家牌组里/别的来源的机械降神照原版走。
                    // ★ v0.2.1781（用户 2026-12-31：「我用控制台往手里放了一张机械将神，怎么也直接变奇迹了」）：
                    //   `IsOurCollectible(entry)` 只是**按牌名**比收藏家的掉落表 ⇒ 任何来源的机械降神都能通过
                    //   ⇒ 改成认**牌实例上的藏品标记**（`CollectibleCopyMarker.IsMarked`，存读档也带着）：
                    //   只有真正从收藏堆取出来的那一份才补，控制台/牌组/别的模组给的照原版。
                    if (!CollectibleCopyMarker.IsMarked(card)) continue;
                    var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
                    MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(FixAsync(card, ctx, player!));
                    if (_logs++ < 8)
                        Logger.Log($"[CharBoss] 收藏家藏品·机械将神：手牌里发现藏品份的 {card.Id.Entry} ⇒ " +
                                   "补跑它自己的 AfterCardDrawn（2 张奇迹）");
                }
            }
        }
        catch { /* 纯兜底，失败不影响战斗 */ }
    }

    internal static void TryInstall()
    {
        try { SweepHands(); } catch { /* 忽略 */ }
        if (_installed) return;
        try
        {
            long nowMs = Environment.TickCount64;
            if (_lastProbeMs != 0 && nowMs - _lastProbeMs < 2000) return;
            _lastProbeMs = nowMs;
        }
        catch { /* 忽略 */ }

        try
        {
            var type = FindType();
            if (type == null)
            {
                if (!_loggedMissing)
                {
                    _loggedMissing = true;
                    Logger.Log("[CharBoss] 收藏家藏品·机械将神：没找到 DownfallCardCmd（未安装崩坠，跳过）");
                }
                return;
            }

            var harmony = new Harmony("CharacterBosses.collectibledraw");
            int n = 0;
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!string.Equals(m.Name, "DrawFromCustomPile", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length == 3)
                {
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(DownfallCollectibleDrawCompat), nameof(PostfixOne)));
                    n++;
                }
                else if (ps.Length == 4)
                {
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(DownfallCollectibleDrawCompat), nameof(PostfixMany)));
                    n++;
                }
            }
            if (n == 0) return;      // 这版崩坠签名变了 ⇒ 不锁死，2 秒后再探
            _installed = true;
            Logger.Log($"[CharBoss] 收藏家藏品·机械将神：已挂上 {n} 个 DrawFromCustomPile 补丁" +
                       "（藏品「检索式取出」不走抽牌 ⇒ 取出这两张时补跑它自己的 AfterCardDrawn = 2 张奇迹）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 收藏家藏品·机械将神：安装失败（忽略）: " + e.Message);
        }
    }

    private static Type? FindType()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try { name = asm.GetName().Name ?? string.Empty; }
                catch { continue; }
                if (name.IndexOf("Downfall", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var t = asm.GetType(CardCmdFullName, false);
                if (t != null) return t;
            }
        }
        catch { /* 找不到就当没有 */ }
        return null;
    }

    // ── 两个重载的后缀：把返回的 Task 包一层，等牌真的进手牌后再补效果 ─────────
    [HarmonyPostfix]
    private static void PostfixOne(ref Task<CardPileAddResult> __result, PlayerChoiceContext ctx, Player player,
                                   PileType pileType)
    {
        try
        {
            if (__result == null) return;
            __result = WrapOneAsync(__result, ctx, player);
        }
        catch { /* 绝不影响原版 */ }
    }

    [HarmonyPostfix]
    private static void PostfixMany(ref Task<IReadOnlyList<CardPileAddResult>> __result, PlayerChoiceContext ctx,
                                    Player player, PileType pileType)
    {
        try
        {
            if (__result == null) return;
            __result = WrapManyAsync(__result, ctx, player);
        }
        catch { /* 绝不影响原版 */ }
    }

    private static async Task<CardPileAddResult> WrapOneAsync(Task<CardPileAddResult> inner,
                                                              PlayerChoiceContext ctx, Player player)
    {
        var r = await inner;
        try { await FixAsync(r.cardAdded, ctx, player); } catch { /* 忽略 */ }
        return r;
    }

    private static async Task<IReadOnlyList<CardPileAddResult>> WrapManyAsync(Task<IReadOnlyList<CardPileAddResult>> inner,
                                                                             PlayerChoiceContext ctx, Player player)
    {
        var list = await inner;
        try
        {
            if (list != null)
            {
                foreach (var r in list) await FixAsync(r.cardAdded, ctx, player);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>只对「机械将神」补跑一遍它自己的 `AfterCardDrawn`（给 2 张奇迹并消耗自己）。</summary>
    private static async Task FixAsync(CardModel? card, PlayerChoiceContext ctx, Player player)
    {
        if (card == null) return;
        string n;
        try { n = card.GetType().Name; } catch { return; }
        string en = "";
        try { en = card.Id.Entry; } catch { en = ""; }
        if (!string.Equals(en, "WATCHER_DEUS_EX_MACHINA", StringComparison.Ordinal)
            && n.IndexOf("DeusExMachina", StringComparison.OrdinalIgnoreCase) < 0) return;   // 只特判这一张
        if (!CollectibleCopyMarker.IsMarked(card)) return;   // ★ v0.2.1781：认「牌实例上的藏品标记」，不再只按牌名
        if (!Done.Add(card)) return;                                                // 幂等：一张牌只补一次

        var m = card.GetType().GetMethod("AfterCardDrawn",
            new[] { typeof(PlayerChoiceContext), typeof(CardModel), typeof(bool) });
        if (m == null)
        {
            if (_logs++ < 4)
                Logger.Log($"[CharBoss] 收藏家藏品·机械将神：{n} 没有 AfterCardDrawn(PlayerChoiceContext, CardModel, bool)" +
                           "（这个观者版本签名不同）⇒ 没补");
            return;
        }
        object? res;
        try { res = m.Invoke(card, new object?[] { ctx, card, false }); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 收藏家藏品·机械将神：AfterCardDrawn 调用失败: " + e.Message);
            return;
        }
        if (res is Task t) { try { await t; } catch { /* 原版自己报 */ } }
        if (_logs++ < 8)
            Logger.Log($"[CharBoss] 收藏家藏品·机械将神：藏品取出时已补跑 AfterCardDrawn（{PlayerName(player)}）" +
                       "⇒ 应得 2 张「奇迹」并把这张牌消耗掉");
    }

    private static string PlayerName(Player? p)
    {
        try { return p?.Creature?.Name ?? "?"; } catch { return "?"; }
    }
}
