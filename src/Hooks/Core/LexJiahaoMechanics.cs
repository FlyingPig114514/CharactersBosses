using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **嘉豪的机制层**（native port 阶段 B-2，v0.2.1384）。
///
/// <list type="number">
///   <item><b>I SEE YOU</b>（专属特殊效果）：每当她**生成牌**（印牌 / 塞牌 / 佛和神呐给的菜），
///         就把**同一张的复制品**塞进**所有真人玩家的抽牌堆顶**；
///         做法照作者：出牌前先给她的全部牌拍个快照（`TakeSnapshot`），出牌后再扫一遍
///         （`Scan`）—— 不在快照里、也不是我们复制出来的那些 = 刚生成的 ⇒ 复制给玩家；</item>
///   <item><b>佛和神呐不随机</b>：原版那张牌会被我们的前缀整段跳过（<see cref="LexJiahaoMechanics.Install"/>），
///         改由 <see cref="EnsureGodFood"/> 按剧本回合 + 第几张给出**固定的**食物（T2 第 1 张勒里酥、其余大香蕉、
///         T7/T9/T11 勒里酥 —— 作者原表）；</item>
///   <item><b>回合开始</b>（<see cref="LexJiahaoTurnPatch"/>）：状态复位、特殊效果 Power、太痛苦了、
///         恐惧模式额外遗物（钨合金棍）；</item>
///   <item><b>出牌后</b>（<see cref="LexJiahaoPlayPatch"/>）：拍快照 → 出牌 → 补食物 → 扫一遍并复制。</item>
/// </list>
/// </summary>
internal static class LexJiahaoMechanics
{
    private static int _logs;

    internal static bool IsJiahao(CharBossMonster? boss) => boss is NinjaJiahaoBoss;

    /// <summary>
    /// 她身上有没有「**忍机兵·烧油Machine**」（`LexNinja2.LexNinja2Code.Relics.MachineNinja`，**恐惧模式**才发）。
    ///
    /// 有的话：**每回合第一张「科学忍具」牌会打出两次**。反编译依据：
    /// <code>
    /// BeforeSideTurnStart: if (side != Owner.Creature.Side) return; WasUsedThisTurn = false;   // ← 每回合重置
    /// ModifyCardPlayCount: if (card.Owner != Owner || WasUsedThisTurn || !card.Keywords.Contains(NinjaKeyword.Science))
    ///                          return playCount;
    ///                      WasUsedThisTurn = true; return playCount + 1;                       // ← 打出两次
    /// </code>
    /// ⇒ 规划期 / 意图图都要按「这一张会打两遍」算（`playCount = 2`），见
    /// `BossScriptPlanner` 与 `IntentGraphCompat` 里的 `machineArmed`。
    /// </summary>
    internal static bool MachineNinjaArmed(CharBossMonster? boss)
    {
        try
        {
            var shadow = NinjaShared.ShadowOf(boss);
            if (shadow == null) return false;
            foreach (var r in shadow.Relics)
            {
                if (r == null) continue;
                string tn;
                try { tn = r.GetType().Name; } catch { continue; }
                if (string.Equals(tn, "MachineNinja", StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>「佛和神呐」那张牌的短类名（LexNinja2 的牌）。</summary>
    internal const string GodCard = "GodAndBuddha";

    // ── ① 回合开始 ──────────────────────────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class LexJiahaoTurnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance)
        {
            try { OnBossTurn(__instance); }
            catch (Exception e) { Log("回合开始处理失败: " + e.GetType().Name + ": " + e.Message); }
        }
    }

    private static void OnBossTurn(CharBossMonster? boss)
    {
        if (boss is not NinjaJiahaoBoss jiahao) return;
        var self = jiahao.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = jiahao.TurnNumber; } catch { turn = 0; }

        var state = NinjaStates.Of(jiahao);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            state.Turns = 0;
            state.PainApplied = false;
            state.SpecialPowerApplied = false;
            state.GodTurn = -1;
            state.GodPlays = 0;
            state.FoodSeen = 0;
            GodFoodSnapshot.Remove(jiahao);
            Seen.Remove(jiahao);
            Snapshots.Remove(jiahao);
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;
        state.Turns++;

        if (!state.SpecialPowerApplied)
        {
            state.SpecialPowerApplied = true;
            NinjaShared.ApplyPower(typeof(Powers.SeeYouPower), self, 1m);
            NinjaShared.ApplyPower(typeof(Powers.KelaPower), self, 1m);
        }
        if (!state.PainApplied)
        {
            state.PainApplied = true;
            NinjaShared.ApplyPain(self);
        }
        // 恐惧模式的额外遗物：钨合金棍（作者写在 BossTurnTick 里）
        // ★★ v0.2.1501（用户 2026-12-20）：「恐惧：获得钨合金棍和**忍机兵烧油 machine**」——两件都给。
        if (turn <= 1 && NinjaShared.DreadActive)
        {
            NinjaShared.GiveRelic(NinjaShared.ShadowOf(jiahao), NinjaTypes.Any("TungstenRod"));
            NinjaShared.GiveRelic(NinjaShared.ShadowOf(jiahao), NinjaTypes.Any("MachineNinja"));
        }

        state.FoodSeen = CountFoods(NinjaShared.ShadowOf(jiahao));
        // 作者在她的回合开始也扫一遍（copy: false = 只记账，不复制）
        // ★ v0.2.1480（用户：「嘉豪忍的特殊效果没有生效（没把他生成的牌给玩家）」）：`copy: true` ——
        //   出牌那一瞬没扫到的新牌，这里也补一次（以前 copy:false 只记账，错过就永远不给了）。
        _ = ScanAsync(jiahao, copy: false);   // v0.2.1482：复制改由「她真的印牌那一刻」负责（见 OnPrinted）
    }

    // ── ② 出牌：拍快照 → 出牌 → 补食物 → 扫一遍复制 ─────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PlayOne")]
    internal static class LexJiahaoPlayPatch
    {
        [HarmonyPrefix]
        private static void Prefix(CharBossMonster __instance)
        {
            try
            {
                if (__instance is NinjaJiahaoBoss boss) TakeSnapshot(boss);
            }
            catch { /* 忽略 */ }
        }

        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance, object[] __args, object? __result)
        {
            try
            {
                if (__instance is not NinjaJiahaoBoss boss) return;
                var card = FindCard(__args);
                if (card == null) return;
                // ★★ v0.2.1497：**同步**拍一张「此刻她手里的食物」快照。
                //   为什么要抢在这一刻：`HandleAfterPlayAsync` 里有 `await wait` + 160ms 的等待，
                //   等回来时**下一张牌已经从手牌里拿出去了** —— 实机日志（15:28:44 手牌 6 张含勒里酥，
                //   15:28:45 佛和神呐却「沿用 MENGGU_BANANA」）就是被这个时序坑的。
                if (IsGod(card)) CaptureGodFoods(boss);
                _ = HandleAfterPlayAsync(boss, card, __result as Task);
            }
            catch { /* 忽略 */ }
        }
    }

    private static CardModel? FindCard(object[]? args)
    {
        if (args == null) return null;
        foreach (var a in args)
        {
            if (a == null) continue;
            if (a is CardModel c) return c;
            try
            {
                var p = a.GetType().GetProperty("Card", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p?.GetValue(a) is CardModel c2) return c2;
            }
            catch { /* 继续找 */ }
        }
        return null;
    }

    private static async Task HandleAfterPlayAsync(NinjaJiahaoBoss boss, CardModel card, Task? wait)
    {
        try
        {
            if (wait != null)
            {
                try { await wait; } catch { /* 出牌本身出错就别再补 */ }
            }
            // ★ v0.2.1480：等一小会儿再扫 —— 牌的效果是异步结算的，`wait` 回来那一刻
            //   原版 `佛和神呐` 生成的菜可能还没进手牌（实机日志：打了佛和神呐两次，扫描仍然 新牌=0）。
            try { await Task.Delay(160); } catch { /* 忽略 */ }
            await EnsureGodFoodAsync(boss, card);
            try { await Task.Delay(60); } catch { /* 忽略 */ }
            await ScanAsync(boss, copy: false);   // v0.2.1482：同上，只记账不复制
        }
        catch (Exception e) { Log("出牌后处理失败: " + e.Message); }
    }

    // ── ③ 佛和神呐：固定给食物（作者 JiahaoFoods）────────────────────────────
    private static readonly string[] FoodNames =
    {
        "ColdCopper", "LeLiSu", "Lizhi", "MengguBanana", "PenglaiCan", "SaltyFish", "SpicyChicken", "YeSuanMilk",
    };

    /// <summary>
    /// 这张牌是不是「忍者食物」。
    ///
    /// ★★ v0.2.1497：以前只比 `card.GetType().Name` —— 实机日志（15:25:23 / 15:25:51）证明
    /// **手牌里的「勒里酥」认不出来**（于是佛和神呐每次都「生成」一张新的、而不是沿用手里那张，
    /// 玩家也就拿不到剧本点名的那张）。现在改成**按 entry 判**（`LEX_NINJA2_CARD_LE_LI_SU` 等，
    /// 名字转大写下划线），类型名那一版留作兜底。
    /// </summary>
    private static bool IsFood(CardModel? card)
    {
        if (card == null) return false;
        string entry = NinjaShared.EntryOf(card);
        if (entry.Length > 0)
        {
            foreach (var f in FoodNames)
            {
                if (entry.IndexOf(SnakeOf(f), StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
        }
        string name = card.GetType().Name;
        foreach (var f in FoodNames)
        {
            if (string.Equals(name, f, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>`LeLiSu` → `LE_LI_SU`（蕾忍 token 的 entry 就是这个名字）。</summary>
    private static string SnakeOf(string camel)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < camel.Length; i++)
        {
            char ch = camel[i];
            if (char.IsUpper(ch) && i > 0) sb.Append('_');
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    private static int CountFoods(Player? shadow)
    {
        int n = 0;
        try
        {
            var cards = AllCardsOf(shadow);
            if (cards == null) return 0;
            foreach (var c in cards) if (IsFood(c)) n++;
        }
        catch { /* 忽略 */ }
        return n;
    }

    /// <summary>她的全部牌（手牌 / 抽牌堆 / 弃牌堆 / 消耗堆）。</summary>
    private static List<CardModel> AllCardsOf(Player? shadow)
    {
        var list = new List<CardModel>();
        try
        {
            var pcs = shadow?.PlayerCombatState;
            if (pcs == null) return list;
            AddPile(list, pcs.Hand?.Cards);
            AddPile(list, pcs.DrawPile?.Cards);
            AddPile(list, pcs.DiscardPile?.Cards);
            AddPile(list, pcs.ExhaustPile?.Cards);
        }
        catch { /* 忽略 */ }
        return list;
    }

    private static void AddPile(List<CardModel> into, IReadOnlyList<CardModel>? pile)
    {
        if (pile == null) return;
        foreach (var c in pile) if (c != null) into.Add(c);
    }

    /// <summary>剧本回合号（12 回合以后按循环 7~11 折回）。</summary>
    private static int ScriptTurnOf(int gameTurn)
        => gameTurn <= 11 ? gameTurn : 7 + (gameTurn - 12) % 5;

    /// <summary>
    /// 这一回合第几张佛和神呐该给什么食物。
    ///
    /// ★ v0.2.1497（用户 2026-12-20 的新剧本，**第 2~6 回合的顺序后来又调过一次**）：
    ///   · T3（原 T2）：第 1 张勒里酥、第 2 张大香蕉；
    ///   · T7：勒里酥已换成大香蕉 ⇒ 给大香蕉；
    ///   · T9：勒里酥；
    ///   · **T11：第 1 张内蒙古区的大香蕉、第 2 张好荔枝**（用户 v0.2.1499 订正：第一张从勒里酥换成大香蕉）；
    ///   · 其余回合（T2 / T4 / T6 / T8 / T10）：大香蕉。
    /// </summary>
    private static string FoodForTurn(int scriptTurn, int playIndex)
    {
        switch (scriptTurn)
        {
            case 3: return playIndex == 0 ? "LeLiSu" : "MengguBanana";
            case 9: return "LeLiSu";
            case 11: return playIndex == 0 ? "MengguBanana" : "Lizhi";
            default: return "MengguBanana";
        }
    }

    /// <summary>
    /// 手里已有的忍者食物 —— **优先挑本回合该给的那一种**（`LeLiSu` / `Lizhi` …）。
    ///
    /// ★ v0.2.1497：第 11 回合手牌里同时有「勒里酥」和「好荔枝」，两张佛和神呐要分别给
    /// 勒里酥、好荔枝（用户原话）；以前只按手牌顺序取第一张 ⇒ 两张都挑到同一张。
    /// ★★ 同一版的第二个坑：`NiceFood` 一定要看**出牌那一刻的快照**（<see cref="GodFoodSnapshot"/>），
    ///   不能看实时手牌 —— 那个异步回调回来时下一张牌已经被拿出手牌了。
    /// </summary>
    private static CardModel? NextFoodInHand(CharBossMonster boss, string wantFood)
    {
        IReadOnlyList<CardModel>? hand = null;
        if (GodFoodSnapshot.TryGetValue(boss, out var snap) && snap != null) hand = snap;
        if (hand == null) hand = NinjaShared.HandOf(boss);
        if (hand == null) return null;
        string wantSnake = SnakeOf(wantFood ?? string.Empty);
        CardModel? any = null;
        foreach (var c in hand)
        {
            if (!IsFood(c)) continue;
            any ??= c;
            if (wantSnake.Length > 0 &&
                NinjaShared.EntryOf(c).IndexOf(wantSnake, StringComparison.OrdinalIgnoreCase) >= 0)
                return c;
            if (string.Equals(c.GetType().Name, wantFood, StringComparison.Ordinal)) return c;
        }
        return any;
    }

    /// <summary>出牌那一刻她手里有哪些食物（同步快照，见 <see cref="LexJiahaoPlayPatch"/> 的注释）。</summary>
    private static readonly Dictionary<CharBossMonster, List<CardModel>> GodFoodSnapshot = new();

    private static bool IsGod(CardModel? card)
        => card != null && NinjaShared.EntryOf(card).Contains("GOD_AND_BUDDHA", StringComparison.OrdinalIgnoreCase);

    private static void CaptureGodFoods(CharBossMonster boss)
    {
        try
        {
            var hand = NinjaShared.HandOf(boss);
            var foods = new List<CardModel>();
            if (hand != null)
            {
                foreach (var c in hand) if (IsFood(c)) foods.Add(c);
            }
            GodFoodSnapshot[boss] = foods;
        }
        catch { /* 忽略 */ }
    }

    private static async Task EnsureGodFoodAsync(CharBossMonster boss, CardModel played)
    {
        try
        {
            if (!NinjaShared.EntryOf(played).Contains("GOD_AND_BUDDHA", StringComparison.OrdinalIgnoreCase)) return;
            var shadow = NinjaShared.ShadowOf(boss);
            var combat = boss.CombatState;
            if (shadow == null || combat == null) return;

            var state = NinjaStates.Of(boss);
            if (state.GodTurn != state.Turns)
            {
                state.GodTurn = state.Turns;
                state.GodPlays = 0;
            }
            int scriptTurn = ScriptTurnOf(state.Turns);
            string pick = FoodForTurn(scriptTurn, state.GodPlays);
            state.GodPlays++;

            var existing = NextFoodInHand(boss, pick);
            if (existing != null)
            {
                Log($"佛和神呐（剧本T{scriptTurn} 第{state.GodPlays}张）：沿用手里已有的「{NinjaShared.EntryOf(existing)}」" +
                    "（不重复生成）⇒ I SEE YOU 照样把这张食物复制给所有玩家");
                // ★★ v0.2.1484（用户 2026-12-19：「艾伦沃克能正常塞，其它都不塞」）：
                //   以前这里直接 return —— 因为「印牌那一刻已经复制过了」。可实际上**大多数回合都是走这一支**
                //   （佛和神呐要的食物剧本里本来就在她手上）⇒ 一次「印牌」都没发生 ⇒ 玩家一张食物都拿不到。
                //   现在：只要她打出佛和神呐，就**把这张食物复制给所有玩家**（和真印牌同一时机）。
                await GivePrintedToPlayersAsync(boss, existing);
                return;
            }

            var pickType = NinjaTypes.Any(pick);
            if (pickType == null) { NinjaTypes.NoteMissing("牌 " + pick); return; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(pickType));
            if (proto == null) return;
            var made = combat.CreateCard(proto, shadow);
            if (made == null) return;
            await CardPileCmd.AddGeneratedCardToCombat(made, PileType.Hand, shadow, CardPilePosition.Top);
            state.FoodSeen = CountFoods(shadow);
            Log($"佛和神呐（剧本T{scriptTurn} 第{state.GodPlays}张）：生成「{NinjaShared.EntryOf(made)}」，I SEE YOU 会复制给所有玩家");
        }
        catch (Exception e) { Log("佛和神呐补牌失败: " + e.Message); }
    }

    // ── ④ I SEE YOU：快照 + 扫描 + 复制 ─────────────────────────────────────
    private static readonly Dictionary<CharBossMonster, HashSet<CardModel>> Seen = new();
    private static readonly Dictionary<CharBossMonster, Queue<HashSet<CardModel>>> Snapshots = new();
    private static readonly HashSet<CardModel> Made = new();

    private static void TakeSnapshot(CharBossMonster boss)
    {
        try
        {
            var set = new HashSet<CardModel>(AllCardsOf(NinjaShared.ShadowOf(boss)));
            lock (Seen)
            {
                if (!Snapshots.TryGetValue(boss, out var q))
                {
                    q = new Queue<HashSet<CardModel>>();
                    Snapshots[boss] = q;
                }
                q.Enqueue(set);
                while (q.Count > 8) q.Dequeue();
            }
        }
        catch { /* 忽略 */ }
    }

    private static async Task ScanAsync(CharBossMonster boss, bool copy)
    {
        try
        {
            if (boss is not NinjaJiahaoBoss) return;
            var cards = AllCardsOf(NinjaShared.ShadowOf(boss));
            if (cards.Count == 0) return;

            HashSet<CardModel>? snap = null;
            if (copy)
            {
                lock (Seen)
                {
                    if (Snapshots.TryGetValue(boss, out var q) && q.Count > 0) snap = q.Dequeue();
                }
            }

            HashSet<CardModel> seen;
            lock (Seen)
            {
                if (!Seen.TryGetValue(boss, out var s))
                {
                    s = new HashSet<CardModel>();
                    Seen[boss] = s;
                }
                seen = s;
            }

            var fresh = new List<CardModel>();
            lock (Seen)
            {
                foreach (var c in cards)
                {
                    if (c == null) continue;
                    if (Made.Contains(c)) continue;
                    if (snap != null && snap.Contains(c)) continue;
                    if (seen.Add(c)) fresh.Add(c);
                }
            }
            // v0.2.1479 诊断（用户：「嘉豪忍的特殊效果没有生效（没有把他生成的牌给玩家）」）
            try
            {
                if (copy) Log($"I SEE YOU 扫描：她全部牌={cards.Count} 快照={(snap == null ? "无" : snap.Count.ToString())} 新牌={fresh.Count} 玩家={NinjaShared.RealPlayersOf(boss).Count}");
            }
            catch { /* 诊断 */ }
            if (!copy || fresh.Count == 0) return;

            foreach (var c in fresh)
            {
                await CopyCardToPlayersAsync(boss, c);
            }
        }
        catch (Exception e) { Log("I SEE YOU 扫描失败: " + e.Message); }
    }

    /// <summary>把这张牌的复制品塞进**所有真人玩家**的抽牌堆顶（作者 `CopyCardToPlayers`）。</summary>
    private static async Task CopyCardToPlayersAsync(CharBossMonster boss, CardModel card)
    {
        try
        {
            if (card == null) return;
            var combat = boss.CombatState;
            if (combat == null) return;
            var cardType = card.GetType();
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(cardType));
            if (proto == null) return;
            bool upgraded = false;
            try { upgraded = card.IsUpgraded; } catch { upgraded = false; }

            int n = 0;
            foreach (var target in NinjaShared.RealPlayersOf(boss))
            {
                try
                {
                    if (target?.Creature == null) continue;
                    var clone = combat.CreateCard(proto, target);
                    if (clone == null) continue;
                    if (upgraded)
                    {
                        try { if (!clone.IsUpgraded) clone.UpgradeInternal(); } catch { /* 忽略 */ }
                    }
                    Made.Add(clone);
                    await CardPileCmd.AddGeneratedCardToCombat(clone, PileType.Draw, target, CardPilePosition.Top);
                    n++;
                    try { CardCmd.Preview(clone, 0.75f, CardPreviewStyle.HorizontalLayout); }
                    catch { /* 展示失败不影响塞牌 */ }
                }
                catch (Exception e) { Log("复制给玩家失败: " + e.Message); }
            }
            if (n > 0) Log($"I SEE YOU：把「{NinjaShared.EntryOf(card)}」复制给 {n} 名玩家的抽牌堆顶");
        }
        catch (Exception e) { Log("I SEE YOU 复制失败: " + e.Message); }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 120) return;
            Logger.Log("[CharBoss] 嘉豪：" + message);
        }
        catch { /* 忽略 */ }
    }

    // ── ⑤ v0.2.1482：**她真的印出牌的那一刻**就复制给玩家（用户 2026-12-19）────────
    /// <summary>
    /// 用户口径：「**只印是被她印出来的牌**（第一回合 2 张艾伦沃克、后面的食物牌、变化牌也算），
    /// **印的时机要和她的时机相同**，不要玩家回合开始时一块发，印的牌要和蕾忍印的一样。」
    /// ⇒ 挂在「拦掉蕾忍印牌」的两条补丁上（`NinjaBossNoGeneratedCardPatch(s)`）：
    ///   拦截的那一刻，若印牌的是**嘉豪忍**，就把**同一张牌**立刻塞给所有真人玩家的抽牌堆顶。
    /// </summary>
    internal static void OnPrinted(MegaCrit.Sts2.Core.Entities.Players.Player? printer,
                                   MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            if (card == null) return;
            if (Made.Contains(card)) return;                 // 我们自己塞给玩家的那份 ⇒ 别再复制回去
            var boss = printer?.Creature?.Monster as NinjaJiahaoBoss
                       ?? card.Owner?.Creature?.Monster as NinjaJiahaoBoss;
            if (boss == null) return;
            _ = CopyCardToPlayersAsync(boss, card);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// ★★ v0.2.1484（用户 2026-12-19：「**艾伦沃克能正常塞，其它都不塞**」）：
    /// 凡是「她给出的牌」都从这里复制给所有真人玩家 —— 除了真印牌那一刻（<see cref="OnPrinted"/>），
    /// 还有两条**不走印牌管线**的路：
    /// <list type="bullet">
    ///   <item><b>佛和神呐</b>：食物剧本里本来就在她手上（不新建）⇒ 由 <see cref="EnsureGodFoodAsync"/> 调这里；</item>
    ///   <item><b>拿盐弄模糊不清</b>：它走 `CardCmd.TransformToRandom`（变化），
    ///         由 `Patches/NinjaBossNoDrawPrintPatch` 里的 `NinjaBossTransformCopyPatch` 调这里。</item>
    /// </list>
    /// </summary>
    internal static Task GivePrintedToPlayersAsync(CharBossMonster boss, CardModel? card)
        => CopyCardToPlayersAsync(boss, card!);
}

/// <summary>嘉豪（以及后续蕾忍）的本地化注入（键用我们自己的模型 id）。</summary>
internal static class LexJiahaoLoc
{
    /// <summary>
    /// ★★ v0.2.1521（用户 2026-12-20：「给嘉豪忍补上警告（艾伦沃克是无来源伤害）」）：
    /// 和其它 Boss 同一句口径 —— 宠物（`为你而死` / `瓦皮的忠诚`）不会替玩家承担无来源伤害。
    /// </summary>
    private const string PetWarning =
        "警告：艾伦·沃克属于无来源伤害，带有「为你而死」和「瓦皮的忠诚」的宠物不会替你承受该伤害。";

    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_JIAHAO_BOSS.name"] = "蕾忍",
        ["NINJA_JIAHAO_BOSS.special"] =
            "I SEE YOU：每当蕾忍生成牌（印牌/塞牌），把同一张的复制品塞到所有玩家的抽牌堆顶。\n" + PetWarning,
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["SEE_YOU_POWER.title"] = "I SEE YOU",
        ["SEE_YOU_POWER.name"] = "I SEE YOU",
        ["SEE_YOU_POWER.description"] =
            "每当蕾忍生成牌（印牌/塞牌），把同一张的复制品塞到所有玩家的抽牌堆顶。\n" + PetWarning,
    };

    private static bool _applied;

    internal static void Apply(MegaCrit.Sts2.Core.Localization.LocManager? mgr)
    {
        if (mgr == null) return;
        if (!NinjaTypes.Available) return;
        try
        {
            mgr.GetTable("monsters").MergeWith(MonsterEntries);
            mgr.GetTable("powers").MergeWith(PowerEntries);
            if (!_applied)
            {
                _applied = true;
                Logger.Log("[CharBoss] 嘉豪：本地化文本已注入（monsters/powers）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 嘉豪：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}