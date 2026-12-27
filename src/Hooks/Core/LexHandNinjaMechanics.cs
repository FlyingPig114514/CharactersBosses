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
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **手忍的机制层**（native port 阶段 B-3，v0.2.1385）：「**得到所有手**」，照作者 `HandNinjaMechanic` 逐条搬。
///
/// <list type="bullet">
///   <item><b>偷牌</b>：她每打出 **10 张手系忍术**（带 `NinjaKeyword.Hand` 关键字的牌）就自动从被锁定玩家的
///         **抽牌堆**（空了就看**弃牌堆**）按 `(累计打出数 + 已偷张数×3) % 张数` 的**确定性**下标偷走 1 张
///         （`CardPileCmd.RemoveFromCombat`）；</item>
///   <item><b>还牌</b>：玩家**累计对她造成 50 点伤害**或**累计施加 50 层灾厄** ⇒ 把偷走的牌全部塞回原主手牌、
///         计数清零；</item>
///   <item>能力条上那颗「得到所有手」的层数 = 已打出的手系忍术张数、并列出被拿走的牌
///         （我们的 `NinjaHandStolen` 会把清单接在说明后面）；</item>
///   <item><b>回合开始</b>（<see cref="LexHandTurnPatch"/>）：状态复位、特殊效果 Power、太痛苦了、
///         恐惧模式的额外遗物（★ v0.2.1397 补回：金刚杵 + 意外光滑的石头 —— 作者的
///         `BossTurnTick.InjectDreadRelics` 里**有**这一支，之前看漏了）、把上面那张表里的牌补升级。</item>
/// </list>
/// </summary>
internal static class LexHandNinjaMechanics
{
    private static int _logs;

    internal static bool IsHand(CharBossMonster? boss) => boss is NinjaHandBoss;

    // ── ① 回合开始 ──────────────────────────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class LexHandTurnPatch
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
        if (boss is not NinjaHandBoss hand) return;
        var self = hand.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = hand.TurnNumber; } catch { turn = 0; }

        var state = NinjaStates.Of(hand);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            state.PainApplied = false;
            state.SpecialPowerApplied = false;
            state.LastUpgradeTurn = -1;
            state.LastHp = -1;
            state.LastDoom = -1;
            state.HandPlayed = 0;
            state.PayCounter = 0;
            state.Stolen.Clear();
            state.StolenOwners.Clear();
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;
        state.Turns++;

        if (!state.SpecialPowerApplied)
        {
            state.SpecialPowerApplied = true;
            NinjaShared.ApplyPower(typeof(Powers.AllHandsPower), self, 1m);
            NinjaShared.ApplyPower(typeof(Powers.KelaPower), self, 1m);
        }
        if (!state.PainApplied)
        {
            state.PainApplied = true;
            NinjaShared.ApplyPain(self);
        }

        // ★ v0.2.1397（用户 2026-12-18：「手忍恐惧模式下怎么不获得金刚杵和意外光滑的石头了？」）：
        //   **恐惧模式的额外遗物**：金刚杵（力量 +1）+ 意外光滑的石头（敏捷 +1）。
        //   作者附属的 `BossTurnTick.InjectDreadRelics` 里**有**这一支
        //   （`else if (boss is NinjaHandBoss) { GiveRelic(Vajra); GiveRelic(OddlySmoothStone); }`），
        //   native port 阶段 B-3 只搬了刀忍（手里剑+苦无）和嘉豪（钨合金棒），**手忍这一支漏了**
        //   —— 上一版注释还写着「作者对手忍没有额外遗物」，那是看漏了。
        //   ⚠ 遗物给出去之后 +1 力量 / +1 敏捷 由 `BossHookBridge.EnsureStartRelics`（v0.2.1378 加的账本）
        //     在下一帧补上（恐惧模式的遗物是**追加**的，晚于「战斗开始」那一轮补触发）。
        if (turn <= 1 && NinjaShared.DreadActive)
        {
            var shadow = NinjaShared.ShadowOf(hand);
            NinjaShared.GiveRelic(shadow, NinjaTypes.Any("Vajra"));
            NinjaShared.GiveRelic(shadow, NinjaTypes.Any("OddlySmoothStone"));
        }

        UpgradeHand(hand, turn, state);
        SyncAllHands(hand, state);
        TickDoom(hand, state);
    }

    /// <summary>把表里那些牌在手牌里补成升级版（作者 `UpgradeHandNinjaHand`；每回合只跑一次）。</summary>
    private static void UpgradeHand(CharBossMonster boss, int turn, NinjaBossState state)
    {
        if (state.LastUpgradeTurn == turn) return;
        state.LastUpgradeTurn = turn;
        try
        {
            var hand = NinjaShared.HandOf(boss);
            if (hand == null) return;
            int upgraded = 0;
            foreach (var card in hand)
            {
                if (card == null) continue;
                string entry = NinjaShared.EntryOf(card);
                bool hit = false;
                foreach (var key in LexHandNinjaDef.HandUpgradeEntries)
                {
                    if (entry.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) { hit = true; break; }
                }
                if (!hit) continue;
                try
                {
                    if (!card.IsUpgraded) { card.UpgradeInternal(); upgraded++; }
                }
                catch { /* 单张失败不影响其它 */ }
            }
            if (upgraded > 0) Log($"第 {turn} 回合手牌升级 {upgraded} 张");
        }
        catch (Exception e) { Log("手牌升级失败: " + e.Message); }
    }

    // ── ② 手系忍术的判定 + 计数 ─────────────────────────────────────────────
    private static bool _keywordProbed;
    private static object? _handKeyword;      // CardKeyword.Hand（LexNinja2 的扩展关键字，运行期取）

    /// <summary>这张牌是不是「手系忍术」（带蕾忍模组的 `Hand` 关键字）。</summary>
    internal static bool IsHandCard(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            if (!_keywordProbed)
            {
                _keywordProbed = true;
                try
                {
                    var t = NinjaTypes.T("NinjaKeyword");
                    _handKeyword = t?.GetField("Hand", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                    if (_handKeyword == null) NinjaTypes.NoteMissing("NinjaKeyword.Hand（手系忍术关键字）");
                }
                catch { _handKeyword = null; }
            }
            if (_handKeyword == null) return false;
            var keywords = card.Keywords;
            if (keywords == null) return false;
            foreach (var k in keywords)
            {
                if (k.Equals(_handKeyword)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>嘉豪/手忍出牌后的入口（由 `CharBossMonster.PlayOne` 的后置调）：手系忍术计数 + 每 10 张偷一张。</summary>
    internal static void OnHandCardPlayed(NinjaHandBoss boss, CardModel? card)
    {
        try
        {
            if (card == null || !IsHandCard(card)) return;
            var state = NinjaStates.Of(boss);
            state.HandPlayed++;
            Log($"得到所有手：手系忍术第 {state.HandPlayed} 张（{NinjaShared.EntryOf(card)}）");
            if (state.HandPlayed % 10 == 0) _ = StealOneAsync(boss, state);
            SyncAllHands(boss, state);
        }
        catch (Exception e) { Log("得到所有手：计数失败: " + e.Message); }
    }

    /// <summary>出牌后挂钩：只对**手忍**生效（`PlayOne` 的后置，和嘉豪那条同一个挂点）。</summary>
    [HarmonyPatch(typeof(CharBossMonster), "PlayOne")]
    internal static class LexHandPlayPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance, object[] __args, object? __result)
        {
            try
            {
                if (__instance is not NinjaHandBoss boss) return;
                var card = FindCard(__args);
                if (card == null) return;
                OnHandCardPlayed(boss, card);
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

    // ── ③ 偷一张 ────────────────────────────────────────────────────────────
    private static async Task StealOneAsync(NinjaHandBoss boss, NinjaBossState state)
    {
        try
        {
            var owner = NinjaShared.LockedPlayerOf(boss);
            if (owner == null) { Log("得到所有手：拿不到玩家状态，跳过这次拾取"); return; }

            var pool = PileCards(owner, wantDraw: true);
            string pileName = "抽牌堆";
            if (pool.Count == 0)
            {
                pool = PileCards(owner, wantDraw: false);
                pileName = "弃牌堆";
            }
            if (pool.Count == 0) { Log("得到所有手：两个牌堆都是空的，这次没得拿"); return; }

            int index = (state.HandPlayed + state.Stolen.Count * 3) % pool.Count;
            var pick = pool[index];
            if (pick == null) return;

            await CardPileCmd.RemoveFromCombat(pick, false);
            state.Stolen.Add(pick);
            state.StolenOwners.Add(owner);
            Log($"得到所有手：从{pileName}拾取「{NinjaShared.EntryOf(pick)}」" +
                $"（第 {state.Stolen.Count} 张，累计伤害/灾厄 {state.PayCounter}/50）");
            SyncAllHands(boss, state);
            // 演出：卡从牌堆按钮飞到 Boss 立绘上方再消失（`UI/BossStealVfx`，和附属那只手共用一套）
            try { UI.BossStealVfx.PlayFor(boss, pick); } catch { /* 纯演出 */ }
        }
        catch (Exception e) { Log("得到所有手：拾取失败: " + e.Message); }
    }

    private static List<CardModel> PileCards(Player player, bool wantDraw)
    {
        var list = new List<CardModel>();
        try
        {
            var pcs = player.PlayerCombatState;
            if (pcs == null) return list;
            var pile = wantDraw ? pcs.DrawPile?.Cards : pcs.DiscardPile?.Cards;
            if (pile == null) return list;
            foreach (var c in pile) if (c != null) list.Add(c);
        }
        catch { /* 忽略 */ }
        return list;
    }

    // ── ④ 还牌（累计 50 伤害 / 50 灾厄）─────────────────────────────────────
    private static async Task ReturnStolenAsync(NinjaHandBoss boss, NinjaBossState state)
    {
        try
        {
            var cards = new List<CardModel>(state.Stolen);
            var owners = new List<Player>(state.StolenOwners);
            state.Stolen.Clear();
            state.StolenOwners.Clear();
            state.PayCounter = 0;

            int back = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                if (card == null) continue;
                try { card.HasBeenRemovedFromState = false; } catch { /* 忽略 */ }
                try { await CardPileCmd.Add(card, PileType.Hand, CardPilePosition.Bottom, null, false); back++; }
                catch (Exception e) { Log($"得到所有手：还牌失败: {e.Message}"); }
            }
            Log($"得到所有手：累计到 50 ⇒ 归还 {back} 张牌，计数清零");
            SyncAllHands(boss, state);
        }
        catch (Exception e) { Log("得到所有手：还牌异常: " + e.Message); }
    }

    /// <summary>回合开始看一次「灾厄有没有被施加」——多了就把差值记进累计伤害/灾厄。</summary>
    internal static void TickDoom(NinjaHandBoss boss, NinjaBossState state)
    {
        try
        {
            var self = boss.Creature;
            if (self == null) return;
            int hp = self.CurrentHp;
            int doom = 0;
            try
            {
                var p = self.GetPower<DoomPower>();
                if (p != null) doom = (int)Math.Round((double)p.Amount);
            }
            catch { doom = 0; }

            Log($"得到所有手结算：HP {hp}（上次 {state.LastHp}），灾厄 {doom}（上次 {state.LastDoom}），" +
                $"已拾取 {state.Stolen.Count} 张，累计 {state.PayCounter}/50");
            state.LastHp = hp;
            if (state.LastDoom >= 0 && doom > state.LastDoom)
            {
                int add = doom - state.LastDoom;
                state.PayCounter += add;
                Log($"得到所有手：被施加 {add} 层灾厄 ⇒ 累计 {state.PayCounter}/50");
            }
            state.LastDoom = doom;
            if (state.PayCounter >= 50 && state.Stolen.Count > 0) _ = ReturnStolenAsync(boss, state);
            SyncAllHands(boss, state);
        }
        catch (Exception e) { Log("得到所有手：结算失败: " + e.Message); }
    }

    /// <summary>她吃下伤害 ⇒ 累计（作者 `HandDamageWatch`，挂在 `Creature.LoseHpInternal` 后缀）。</summary>
    internal static void OnBossHurt(NinjaHandBoss boss, int hpLost)
    {
        try
        {
            if (hpLost <= 0) return;
            var state = NinjaStates.Of(boss);
            state.PayCounter += hpLost;
            Log($"得到所有手：他吃下 {hpLost} 点伤害 ⇒ 累计 {state.PayCounter}/50（已拾取 {state.Stolen.Count} 张）");
            if (state.PayCounter >= 50 && state.Stolen.Count > 0) _ = ReturnStolenAsync(boss, state);
            SyncAllHands(boss, state);
        }
        catch (Exception e) { Log("得到所有手：伤害记账失败: " + e.Message); }
    }

#if STS2_113
    [HarmonyPatch(typeof(Creature), "LoseHpInternal")]
    internal static class LexHandDamageWatchPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Creature __instance, bool dryRun, MegaCrit.Sts2.Core.Entities.Creatures.HpLossResult __result)
        {
            try
            {
                if (dryRun || __result.hpLost <= 0) return;
                if (__instance?.Monster is NinjaHandBoss boss) OnBossHurt(boss, __result.hpLost);
            }
            catch { /* 忽略 */ }
        }
    }
#else
    /// <summary>
    /// ★★ v0.2.1703（0.111 正式版 = 0.111.0/0.111.1 适配）：那两代的签名是
    /// <c>LoseHpInternal(decimal amount, ValueProp props)</c> 返回 <c>DamageResult</c>，**没有** dryRun。
    /// 以前这里（`#else` 分支）照抄了 0.113 的 `bool dryRun` ⇒ Harmony 绑不到参数 ⇒ 整类挂不上
    /// （玩家日志实证）⇒ 0.111 正式版上「得到所有手」的伤害累计从来没记过账。
    /// 这两代没有预演调用，所以不需要 dryRun 闸门。
    /// </summary>
    [HarmonyPatch(typeof(Creature), "LoseHpInternal")]
    internal static class LexHandDamageWatchPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Creature __instance, DamageResult __result)
        {
            try
            {
                if (__result == null) return;
                int lost = (int)Math.Round((double)__result.UnblockedDamage);
                if (lost <= 0) return;
                if (__instance?.Monster is NinjaHandBoss boss) OnBossHurt(boss, lost);
            }
            catch { /* 忽略 */ }
        }
    }
#endif

    // ── ⑤ 能力条同步（层数 = 已打出的手系忍术张数 + 被拿走的牌清单）─────────
    internal static void SyncAllHands(CharBossMonster? boss, NinjaBossState state)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null) return;
            PowerModel? power = null;
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == nameof(Powers.AllHandsPower)) { power = p; break; }
            }
            if (power == null)
            {
                NinjaShared.ApplyPower(typeof(Powers.AllHandsPower), creature, 1m);
                foreach (var p in creature.Powers)
                {
                    if (p != null && p.GetType().Name == nameof(Powers.AllHandsPower)) { power = p; break; }
                }
            }
            if (power == null) return;
            try { power.SetAmount(Math.Max(0, state.HandPlayed), false); } catch { /* 忽略 */ }
            if (power is Powers.AllHandsPower own)
            {
                own.StolenCards.Clear();
                own.StolenCards.AddRange(state.Stolen);
            }
        }
        catch (Exception e) { Log("同步得到所有手数字失败: " + e.Message); }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 120) return;
            Logger.Log("[CharBoss] 手忍：" + message);
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>手忍的本地化注入（键用我们自己的模型 id）。</summary>
internal static class LexHandLoc
{
    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_HAND_BOSS.name"] = "蕾忍",
        ["NINJA_HAND_BOSS.special"] =
            "得到所有手：蕾忍每打出 10 张手系忍术，就会自动从你的抽牌堆或弃牌堆拾取 1 张牌。" +
            "你对他累计造成 50 点伤害或累计施加 50 层灾厄后，被拾取的牌返还。",
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["ALL_HANDS_POWER.title"] = "得到所有手",
        ["ALL_HANDS_POWER.name"] = "得到所有手",
        ["ALL_HANDS_POWER.description"] =
            "蕾忍每打出 10 张手系忍术，就会自动从你的抽牌堆或弃牌堆拾取 1 张牌；" +
            "你对他累计造成 50 点伤害或累计施加 50 层灾厄后，被拾取的牌返还。",
    };

    private static bool _applied;

    internal static void Apply(LocManager? mgr)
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
                Logger.Log("[CharBoss] 手忍：本地化文本已注入（monsters/powers）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
