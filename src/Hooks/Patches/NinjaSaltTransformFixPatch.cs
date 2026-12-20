using System;
using System.Diagnostics;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★ v0.2.1497（用户 2026-12-20）：
/// **「拿盐弄模糊不清」变化出来的那张牌固定是「暗秽爬行」**。
///
/// 用户原话：「第二回合和第 x 回合的**拿盐弄模糊不清固定给玩家塞暗秽爬行**」。
///
/// 反编译 `LexNinja2.LexNinja2Code.Cards.Commons.SaltStealth.OnPlay`（0.113/0.115 一致）：
/// <code>
/// await CommonActions.CardBlock(this, play);                                  // 先给格挡
/// CardModel pick = await CommonActions.SelectSingleCard(this, prompt, ctx, (PileType)2);  // 从**她自己的手牌**选 1 张
/// if (pick != null) await CardCmd.TransformToRandom(pick, Owner.RunState.Rng.CombatCardGeneration, (CardPreviewStyle)1);
/// </code>
/// ⇒ 变出哪张全看 `CombatCardGeneration` 随机数。而变出来的这张牌会被
/// `NinjaBossTransformCopyPatch`（v0.2.1484，嘉豪忍的 I SEE YOU）复制给所有玩家 ⇒
/// **玩家拿到的那张就是这次变化的结果**，所以要「固定塞暗秽爬行」就得把随机结果钉死。
///
/// 做法：给 `CardCmd.TransformToRandom(original, rng, style)` 挂前缀，命中时改调
/// `CardCmd.Transform(original, 暗秽爬行, style)`（原版同一条变化管线，只是换牌**不掷骰**），
/// 三个版本的签名逐个核对过，完全一致。
///
/// 判据（两条同时成立才接管，别人/别的牌一律原样）：
///   ① 被变化的这张牌的牌主是**嘉豪忍**（`NinjaJiahaoBoss`，和 `NinjaBossTransformCopyPatch` 同一口径）
///      —— 真人玩家自己打出「拿盐」时牌主是玩家 ⇒ 不受影响；
///   ② 调用栈里有 `SaltStealth`（免得把别的牌触发的变化也一起改了）。
/// </summary>
[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.TransformToRandom))]
internal static class NinjaSaltTransformFixPatch
{
    private const string Target = "DarknessCrawl";      // 暗秽爬行

    private static int _logs;

    /// <summary>
    /// 这一次 `TransformToRandom` 已经被本补丁接管（前缀置位、同一线程的后缀读它）。
    /// 置位后 `NinjaBossTransformCopyPatch`（v0.2.1484 那层「变出来的牌复制给玩家」）就跳过，
    /// 复制改由 <see cref="SwapAsync"/> 用**我们自己造的这张牌**直接做。
    /// </summary>
    internal static bool HandledThisCall;

    [HarmonyPrefix]
    private static bool Prefix(CardModel? original,
                               MegaCrit.Sts2.Core.Random.Rng rng,
                               MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle style,
                               ref Task<CardPileAddResult> __result)
    {
        try
        {
            HandledThisCall = false;
            if (original == null) return true;
            if (original.Owner?.Creature?.Monster is not Monsters.NinjaJiahaoBoss boss) return true;
            if (!FromSaltStealth(out _)) return true;

            var combat = boss.CombatState ?? original.Owner?.Creature?.CombatState;
            var owner = original.Owner;
            if (combat == null || owner == null) return true;

            var type = NinjaTypes.Any(Target);
            if (type == null) { NinjaTypes.NoteMissing("牌 " + Target); return true; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            if (proto == null) return true;

            var made = combat.CreateCard(proto, owner);       // 她的那张（暗秽爬行）
            if (made == null) return true;

            HandledThisCall = true;
            __result = SwapAsync(original, made, style, boss);
            if (_logs++ < 10)
                Logger.Log($"[CharBoss] 拿盐弄模糊不清：变化结果固定成「暗秽爬行」" +
                           $"（原版是随机牌；这张会直接复制给所有真人玩家）");
            return false;
        }
        catch (Exception e)
        {
            HandledThisCall = false;
            Logger.Log("[CharBoss] 拿盐固定变化失败，按原版随机: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// 走原版 `CardCmd.Transform`（指定替换牌 ⇒ 不掷随机数），返回和原方法一样的 <see cref="Task"/>；
    /// 变化完之后**直接把这张牌复制给所有真人玩家**（I SEE YOU）。
    ///
    /// ★★ v0.2.1499（用户 2026-12-20：「**刚刚拿盐弄模糊不清没有给玩家塞暗秽爬行**」）：
    ///   v0.2.1484 那层复制是读 `await 结果.cardAdded` —— 实测 `CardCmd.Transform` 返回的结果里
    ///   `cardAdded` 拿不到牌（日志里只有本补丁那一行、从来没有 `I SEE YOU：把「CRAWL」…`），
    ///   于是玩家一张都没拿到。现在不再依赖返回值，用**我们自己造出来的 `made`** 去复制。
    /// </summary>
    private static async Task<CardPileAddResult> SwapAsync(CardModel original, CardModel replacement,
                                                           MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle style,
                                                           Monsters.NinjaJiahaoBoss boss)
    {
        var res = default(CardPileAddResult);
        try
        {
            var r = await CardCmd.Transform(original, replacement, style);
            res = r ?? default;
            if (_logs++ < 20)
                Logger.Log($"[CharBoss] 拿盐固定变化：Transform 完成 cardAdded=" +
                           $"{(res.cardAdded == null ? "<null>" : NinjaShared.EntryOf(res.cardAdded))}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 拿盐固定变化：Transform 抛异常（当作没变化）: " + e.Message);
        }
        try { await LexJiahaoMechanics.GivePrintedToPlayersAsync(boss, replacement); }
        catch (Exception e) { Logger.Log("[CharBoss] 拿盐：把变化牌塞给玩家失败: " + e.Message); }
        return res;
    }

    /// <summary>
    /// 这次「随机变化」是不是从「拿盐弄模糊不清」的 `OnPlay` 里发出来的。
    /// ⚠ 异步状态机的类型是 `&lt;OnPlay&gt;d__7`，`SaltStealth` 在它的 `DeclaringType` 上 ⇒ 沿声明类型链走。
    /// </summary>
    private static bool FromSaltStealth(out string top)
    {
        top = "?";
        try
        {
            var st = new StackTrace(false);
            for (int i = 0; i < st.FrameCount; i++)
            {
                var m = st.GetFrame(i)?.GetMethod();
                var t = m?.DeclaringType;
                if (i == 0) top = (t?.FullName ?? "?") + "." + (m?.Name ?? "?");
                for (var cur = t; cur != null; cur = cur.DeclaringType)
                {
                    if (cur.Name.IndexOf("SaltStealth", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
        }
        catch { /* 取不到栈就当不是 */ }
        return false;
    }
}
