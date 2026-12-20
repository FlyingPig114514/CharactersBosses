using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **拦掉 4 只蕾忍 Boss 的「抽牌」与「印牌」**（用户 2026-12-17：
/// 「拦掉这些 boss 原版的抽牌、印牌，改为提前在剧本中写好」）。
///
/// 为什么要拦（和本模组其它 Boss 同一个理由，`ScriptedCardGenerationPatch` 那套）：
/// 蕾忍 Boss 的手牌是**剧本每回合重建**的（`BossScript.BuildHand`，剧本里「摆几只手牌」逐回合写死），
/// 可它们的牌自己还会抽牌 / 印牌 ——
/// <list type="bullet">
///   <item><b>抽牌</b>：勒里酥（抽 2）、离子手（抽 1）、寒泥（抽 1 + 额外 1）、龙火拳忍术（抽 2）、
///         `NinjaHelper.DrawExtra`（寒泥那条），以及姆忍牌库里那些原版抽牌牌；</item>
///   <item><b>印牌</b>：岚刀一直切（印岚刀）、佛和神啊（随机忍者食物）、双持（复制）、拿盐弄模糊不清（变化）。</item>
/// </list>
/// 这些都会让「剧本说的手牌」和「她实际上拿着的手牌」对不上，而且抽/印都吃随机数
/// （联机两端一旦判定不同步就会分叉）。⇒ 一律拦掉，改成把要抽/要印的牌**提前写进剧本**
/// （剧本内容由用户后给，这里先把口子堵上）。
///
/// 拦截点（三个目标 111/113/115 签名一致，已逐个核对）：
/// <list type="number">
///   <item><c>CardPileCmd.Draw(PlayerChoiceContext, Player)</c> —— 单张抽；</item>
///   <item><c>CardPileCmd.Draw(PlayerChoiceContext, decimal, Player, bool)</c> —— 抽 N 张
///         （`BaseLib.Utils.CommonActions.Draw` 与 `NinjaHelper.DrawExtra` 都走它）；</item>
///   <item><c>CardPileCmd.AddGeneratedCardToCombat(CardModel, PileType, Player, CardPilePosition)</c> —— 印一张；</item>
///   <item><c>CardPileCmd.AddGeneratedCardsToCombat(IEnumerable&lt;CardModel&gt;, PileType, Player, CardPilePosition)</c> —— 印一批。</item>
/// </list>
///
/// ⚠ 判据只看**抽牌/印牌的人是不是蕾忍 Boss 的影子玩家**（<see cref="NinjaBossRules.IsNinjaFamilyPlayer"/>，
///   按命名空间 `CharBossesNinja` 认，纯同步状态）⇒ 真人玩家、其它怪、以及本模组别的 Boss 一个字节都不受影响。
/// ⚠ 返回值必须给「合法的空结果」：空抽牌堆时原版本来就会返回 null / 空集合，调用方都能接；
///   印牌的**列表**重载要返回**与输入等长**的失败结果，否则调用方 `(await …)[0]` 会下标越界
///   （本模组在「仆从储」上踩过这个坑，见 `OutsiderBystanderNoShovePatch`）。
/// ⚠ 我们自己的手牌管道（`BossPiles.Draw` / `BossScript.BuildHand` 的 `CreateCard` + `AddInternal`）
///   **不经过**这四个入口，所以剧本照写、姆忍的「挨打丢 1 抽 1」也照旧（那条走 `BossPiles.DrawWithHooks`）。
/// </summary>
internal static class NinjaBossBlockLog
{
    private static int _logs;

    internal static void Note(string what)
    {
        try
        {
            if (_logs++ < 60) Logger.Log("[CharBoss] 内置蕾忍附属：" + what);
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// 抽 N 张但「不阻塞其它玩家」（<c>DrawWithoutBlockingOnOtherPlayers</c>，签名 3 个目标一致：
/// `(PlayerChoiceContext, decimal, Player, CardModel source, bool)`，返回 `Task`）——
/// 它自己另写了一遍搬牌循环，不走上面两个入口，所以单独拦一条。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.DrawWithoutBlockingOnOtherPlayers))]
internal static class NinjaBossNoDrawNoBlockPatch
{
    [HarmonyPrefix]
    private static bool Prefix(decimal count, Player? player, ref Task __result)
    {
        try
        {
            if (!NinjaBossRules.IsNinjaFamilyPlayer(player)) return true;
            NinjaBossBlockLog.Note($"拦掉一次抽牌（{count:0} 张·不阻塞版）—— 剧本里写死手牌，抽牌一律不生效");
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// 单张抽牌（<c>Draw(ctx, player)</c>）—— 蕾忍 Boss 一律抽不到（等价于抽牌堆是空的）。</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Draw), new[] { typeof(PlayerChoiceContext), typeof(Player) })]
internal static class NinjaBossNoDrawSinglePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Player? player, ref Task<CardModel> __result)
    {
        try
        {
            if (!NinjaBossRules.IsNinjaFamilyPlayer(player)) return true;
            NinjaBossBlockLog.Note("拦掉一次抽牌（单张）—— 剧本里写死手牌，抽牌一律不生效");
            __result = Task.FromResult<CardModel>(null!);
            return false;
        }
        catch { return true; }
    }
}

/// <summary>抽 N 张（<c>Draw(ctx, count, player, fromHandDraw)</c>）。</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Draw),
              new[] { typeof(PlayerChoiceContext), typeof(decimal), typeof(Player), typeof(bool) })]
internal static class NinjaBossNoDrawCountPatch
{
    [HarmonyPrefix]
    private static bool Prefix(decimal count, Player? player, ref Task<IEnumerable<CardModel>> __result)
    {
        try
        {
            if (!NinjaBossRules.IsNinjaFamilyPlayer(player)) return true;
            NinjaBossBlockLog.Note($"拦掉一次抽牌（{count:0} 张）—— 剧本里写死手牌，抽牌一律不生效");
            __result = Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
            return false;
        }
        catch { return true; }
    }
}

/// <summary>印一张（<c>AddGeneratedCardToCombat</c>）—— 岚刀／忍者食物／双持复制品都不许再印。</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardToCombat))]
internal static class NinjaBossNoGeneratedCardPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CardModel? card, PileType newPileType, Player? creator, ref Task<CardPileAddResult> __result)
    {
        try
        {
            var owner = card?.Owner;
            if (!NinjaBossRules.IsNinjaFamilyPlayer(owner) && !NinjaBossRules.IsNinjaFamilyPlayer(creator)) return true;

            string entry;
            try { entry = card?.Id.Entry ?? "(null)"; } catch { entry = card?.GetType().Name ?? "(null)"; }
            // ★ v0.2.1482：她印出来的牌 ⇒ **同一时机**给所有真人玩家一张一样的（嘉豪忍 I SEE YOU）
            try { Core.LexJiahaoMechanics.OnPrinted(creator ?? card?.Owner, card); } catch { /* 忽略 */ }
            NinjaBossBlockLog.Note($"拦掉一次印牌：{entry}（{newPileType}）—— 要印的牌应写进剧本");
            __result = Task.FromResult(new CardPileAddResult
            {
                success = false,
                cardAdded = card!,
                oldPile = null,
                targetPile = PileType.None,
                modifyingModels = null,
            });
            return false;
        }
        catch { return true; }
    }
}

/// <summary>印一批（<c>AddGeneratedCardsToCombat</c>）—— 返回与输入等长的失败结果，避免调用方下标越界。</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardsToCombat),
              new[] { typeof(IEnumerable<CardModel>), typeof(PileType), typeof(Player), typeof(CardPilePosition) })]
internal static class NinjaBossNoGeneratedCardsPatch
{
    [HarmonyPrefix]
    private static bool Prefix(IEnumerable<CardModel>? cards, PileType newPileType, Player? creator,
                               ref Task<IReadOnlyList<CardPileAddResult>> __result)
    {
        try
        {
            if (cards == null) return true;
            var input = new List<CardModel>();
            foreach (var c in cards) { if (c != null) input.Add(c); }
            if (input.Count == 0) return true;

            bool mine = false;
            foreach (var c in input)
            {
                if (NinjaBossRules.IsNinjaFamilyPlayer(c.Owner)) { mine = true; break; }
            }
            if (!mine && !NinjaBossRules.IsNinjaFamilyPlayer(creator)) return true;

            var names = new List<string>();
            foreach (var c in input)
            {
                try { names.Add(c.Id.Entry); } catch { names.Add(c.GetType().Name); }
            }
            // ★ v0.2.1482：同上 —— 她印出来的每一张都给玩家一份
            try { foreach (var c in input) Core.LexJiahaoMechanics.OnPrinted(creator ?? c?.Owner, c); } catch { /* 忽略 */ }
            NinjaBossBlockLog.Note($"拦掉一次印牌：{input.Count} 张 [{string.Join(",", names)}]（{newPileType}）" +
                                   "—— 要印的牌应写进剧本");

            var stub = new List<CardPileAddResult>(input.Count);
            foreach (var c in input)
            {
                stub.Add(new CardPileAddResult
                {
                    success = false,
                    cardAdded = c,
                    oldPile = null,
                    targetPile = PileType.None,
                    modifyingModels = null,
                });
            }
            __result = Task.FromResult<IReadOnlyList<CardPileAddResult>>(stub);
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// **掠牌**（用户 2026-12-17：「拦掉该 boss 原版的抽牌、印牌、**掠牌**」）：
/// 把**已经在场**的牌（弃牌堆 / 抽牌堆 / 消耗堆）塞回蕾忍 Boss 的**手牌**——
/// 走的是 `CardPileCmd.Add(card(s), PileType.Hand, …)`（和抽牌 / 印牌不是同一个入口）。
/// 同样只管蕾忍系（`IsNinjaFamilyPlayer`）；真人玩家、其它 Boss、以及我们自己的“还牌”（手忍把偷走的牌还给玩家，
/// 那张牌的 Owner 是玩家）一律不受影响。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add),
              new[] { typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) })]
internal static class NinjaBossNoFetchSinglePatch
{
    [HarmonyPrefix]
    private static bool Prefix(CardModel? card, PileType newPileType, ref Task<CardPileAddResult> __result)
    {
        try
        {
            if (newPileType != PileType.Hand) return true;
            if (!NinjaBossRules.IsNinjaFamilyPlayer(card?.Owner)) return true;
            NinjaBossBlockLog.Note($"拦掉一次掠牌：{card?.Id?.Entry ?? "?"}（→ 手牌）—— 要掠的牌应写进剧本");
            __result = Task.FromResult(new CardPileAddResult
            {
                success = false,
                cardAdded = card!,
                oldPile = null,
                targetPile = PileType.None,
                modifyingModels = null,
            });
            return false;
        }
        catch { return true; }
    }
}

/// <summary>同上，一批掠牌（返回与输入等长的失败结果，避免调用方下标越界）。</summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Add),
              new[] { typeof(IEnumerable<CardModel>), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool) })]
internal static class NinjaBossNoFetchManyPatch
{
    [HarmonyPrefix]
    private static bool Prefix(IEnumerable<CardModel>? cards, PileType newPileType, ref Task<IReadOnlyList<CardPileAddResult>> __result)
    {
        try
        {
            if (newPileType != PileType.Hand || cards == null) return true;
            var input = new List<CardModel>();
            foreach (var c in cards) { if (c != null) input.Add(c); }
            if (input.Count == 0) return true;

            bool mine = false;
            foreach (var c in input) { if (NinjaBossRules.IsNinjaFamilyPlayer(c.Owner)) { mine = true; break; } }
            if (!mine) return true;

            NinjaBossBlockLog.Note($"拦掉一次掠牌：{input.Count} 张（→ 手牌）—— 要掠的牌应写进剧本");
            var stub = new List<CardPileAddResult>(input.Count);
            foreach (var c in input)
            {
                stub.Add(new CardPileAddResult
                {
                    success = false,
                    cardAdded = c,
                    oldPile = null,
                    targetPile = PileType.None,
                    modifyingModels = null,
                });
            }
            __result = Task.FromResult<IReadOnlyList<CardPileAddResult>>(stub);
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// **把牌「给」某个玩家**（<c>GiveToAnotherPlayer</c>，`(CardModel, Player 收牌人, PileType, CardPilePosition, AbstractModel)`）——
/// 收牌人是蕾忍 Boss、且塞进**手牌**时，等同于一次掠牌，拦掉。
/// ⚠ 反方向（蕾忍把偷来的牌**还给**真人玩家）不收手：那时 `player` 是真人，`IsNinjaFamilyPlayer` 为 false。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.GiveToAnotherPlayer))]
internal static class NinjaBossNoGiveToHandPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CardModel? card, Player? player, PileType pileType, ref Task __result)
    {
        try
        {
            if (pileType != PileType.Hand) return true;
            if (!NinjaBossRules.IsNinjaFamilyPlayer(player)) return true;
            NinjaBossBlockLog.Note($"拦掉一次掠牌（GiveToAnotherPlayer）：{card?.Id?.Entry ?? "?"}（→ 手牌）—— 要掠的牌应写进剧本");
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// ★★ v0.2.1484（用户 2026-12-19：「**艾伦沃克能正常塞，其它都不塞**」）：
/// **「拿盐弄模糊不清」（`SaltStealth`）的变化牌也要给玩家**。
///
/// 反编译 `LexNinja2.LexNinja2Code.Cards.Commons.SaltStealth.OnPlay`：
///   `CommonActions.CardBlock(...)` → 选一张手牌 → `CardCmd.TransformToRandom(选中的牌, Rng.CombatCardGeneration, HorizontalLayout)`
/// 它**不走**印牌管线（既不 `AddGeneratedCardToCombat`，也不 `Add(..., Hand)` ——
/// 实测日志里没有任何「拦掉一次印牌/掠牌」），所以 v0.2.1482 的 I SEE YOU 抓不到它。
/// 这里改成：**变化完成之后**，把变出来的那张牌复制给所有真人玩家（嘉豪忍的 I SEE YOU）。
/// ⚠ 只管**嘉豪忍**（`NinjaJiahaoBoss`）—— 别的蕾忍 Boss 没有 I SEE YOU，一张都不发。
/// </summary>
[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.TransformToRandom))]
internal static class NinjaBossTransformCopyPatch
{
    [HarmonyPostfix]
    private static void Postfix(CardModel? original, ref Task<CardPileAddResult> __result)
    {
        try
        {
            // ★ v0.2.1499：「拿盐固定变化」那条补丁（`NinjaSaltTransformFixPatch`）接管了这一次调用时，
            //   复制由它自己做（它手里有那张牌的实例，不依赖返回值）⇒ 这里让开，免得重复塞两张。
            if (NinjaSaltTransformFixPatch.HandledThisCall)
            {
                NinjaSaltTransformFixPatch.HandledThisCall = false;
                return;
            }
            if (original == null) return;
            if (original.Owner?.Creature?.Monster is not Monsters.NinjaJiahaoBoss boss) return;
            var task = __result;
            if (task == null) return;
            _ = CopyAfterTransformAsync(boss, task);
        }
        catch { /* 纯展示/纯赠送，失败不影响任何结算 */ }
    }

    private static async Task CopyAfterTransformAsync(Monsters.CharBossMonster boss,
                                                     Task<CardPileAddResult> task)
    {
        try
        {
            var res = await task;
            var made = res.cardAdded;
            if (made == null) return;
            await Core.LexJiahaoMechanics.GivePrintedToPlayersAsync(boss, made);
        }
        catch { /* 忽略 */ }
    }
}

// ⚠ 曾经还想拦 `CardPileCmd.AddToCombatAndPreview<T>(…)`（「印 N 张随机牌到战斗里」），
//   **挂不上**：它在 111/113/115 三版里都是**泛型方法**
//   （`AddToCombatAndPreview<T>(IEnumerable<Creature> targets, PileType, int count, Player? creator, CardPilePosition) where T : CardModel`），
//   Harmony 解析到的是**开放泛型定义**，无法打补丁 ⇒ 日志里那两行
//   `补丁类 NinjaBossNoAddToCombatMany/SinglePatch 挂载失败 … Patching exception in method static Task …AddToCombatAndPreview(...)`
//   就是它（v0.2.1389 实测，已删除这两个补丁类）。
//   不影响拦截效果：它内部生成完牌之后仍然要落到 `AddGeneratedCardToCombat` / `AddGeneratedCardsToCombat`
//   或 `Add(cards, PileType.Hand, …)` 上，**这三处上面都已拦掉**。
