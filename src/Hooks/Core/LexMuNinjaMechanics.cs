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
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **姆忍的机制层**（native port 阶段 B-4，v0.2.1386）：作者 `MuNinjaWatch` / `MuNinjaWheel` /
/// `HamoodCurseSafe` / `MuNinjaCurseIntentPatch` 那一套，加上 `NinjaMuCompat` 里我们为它写的规则。
///
/// <list type="bullet">
///   <item><b>锁资源</b>：`辉星 = 999`（连读的 getter 也拦）、`蕾克拉 = 999`；三颗徽章
///         （哈姆的哈贝贝 / 哈姆杀所有 999 / 辉星 999）；</item>
///   <item><b>死亡轮盘</b>：见 `Powers/HamoodBellyPower` → `NinjaMuCompat.Wheel`
///         （丢红框那张 + 抽 1 + 重算计划）；</item>
///   <item><b>哈姆杀所有</b>：那张诅咒在手上时，**回合结束对全场 999（多人 9999）**，姆忍自己免疫；
///         意图栏补一条 999 致死意图（<see cref="LexMuCurseIntentPatch"/>）；</item>
///   <item><b>多人连带</b>：每有一名蕾忍队友倒下 ⇒ +5 力量 / +5 敏捷；</item>
///   <item>恐惧模式：支配（第 1、2 回合塞哈姆杀所有）暂时借用附属注册的 `MuNinjaDominion`。</item>
/// </list>
/// </summary>
internal static class LexMuNinjaMechanics
{
    private static int _logs;
    private static bool _installed;

    internal static bool IsMu(CharBossMonster? boss) => boss is NinjaMuBoss;

    private static readonly Dictionary<CharBossMonster, int> RageSeen = new();

    // ── ① 回合开始：锁资源 + 徽章 + 队友加成 ───────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class LexMuTurnPatch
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
        if (boss is not NinjaMuBoss mu) return;
        var self = mu.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = mu.TurnNumber; } catch { turn = 0; }

        var state = NinjaStates.Of(mu);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            state.Turns = 0;
            state.PainApplied = false;
            state.SpecialPowerApplied = false;
            state.LastHp = -1;
            RageSeen.Remove(mu);
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;
        state.Turns++;

        if (!state.SpecialPowerApplied)
        {
            state.SpecialPowerApplied = true;
            NinjaShared.ApplyPower(typeof(Powers.HamoodBellyPower), self, 1m);
            // ★★ v0.2.1568（用户 2026-12-23：「**蕾克拉不要去掉，去掉了他就没蕾克拉用了**」）：
            //   `KelaPower` 这颗**必须留着** —— 她（以及所有蕾忍）能花蕾克拉、能被 `NinjaKela.Mirror`
            //   对齐数字，都靠它；v0.2.1567 把它一起撤掉之后她就没法用蕾克拉了。
            //   （撤掉的只该是另外两颗纯展示徽章：`HamoodStarsPower` 辉星 / `HamoodCursePower` 哈姆杀所有 ——
            //     见 `LockResources`。）
            NinjaShared.ApplyPower(typeof(Powers.KelaPower), self, 1m);
        }
        if (!state.PainApplied)
        {
            state.PainApplied = true;
            NinjaShared.ApplyPain(self);
        }

        state.LastHp = self.CurrentHp;
        LockResources(mu);
        TeammateRage(mu);
    }

    /// <summary>蕾克拉 / 辉星锁 999 + 三颗徽章（作者 `MuNinjaWatch.LockResources`）。</summary>
    internal static void LockResources(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            var shadow = NinjaShared.ShadowOf(boss);
            if (shadow == null) return;

            // 辉星：影子玩家的 PlayerCombatState.Stars 直接写 999（读的那一侧也有拦截，见下）
            try
            {
                var pcs = shadow.PlayerCombatState;
                if (pcs != null && pcs.Stars != 999) pcs.Stars = 999;
            }
            catch { /* 忽略 */ }

            // 蕾克拉：LexKela.Set(shadow, 999, null)
            try
            {
                if (NinjaKela.ReadKela(shadow) != 999)
                {
                    var lexKela = NinjaTypes.T("LexKela");
                    var set = lexKela?.GetMethod("Set", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                                 null, new[] { typeof(Player), typeof(int), typeof(AbstractModel) }, null);
                    if (set != null) NinjaShared.Fire(set.Invoke(null, new object?[] { shadow, 999, null }) as Task);
                    else NinjaTypes.NoteMissing("LexKela.Set");
                }
            }
            catch (Exception e) { Log("蕾克拉锁 999 失败: " + e.Message); }

            var self = boss.Creature;
            if (self == null) return;
            // ★★ v0.2.1567（用户 2026-12-23：「只保留哈姆的哈贝贝」）：
            //   以前这里还挂两颗**纯展示徽章** —— `HamoodCursePower`（哈姆杀所有，显示 999 / 9999）与
            //   `HamoodStarsPower`（辉星，显示 999）—— 它们没有任何结算逻辑，只是把数字画成 power 图标。
            //   现在都不挂了：那两条信息写进「哈姆的哈贝贝」的描述里（见下面的 `HAMOOD_BELLY_POWER.description`）。
            //   ⚠ 真实数值照旧锁死：辉星 `pcs.Stars = 999`（上面）、蕾克拉 `LexKela.Set(shadow, 999, null)`（上面）。
            SetBadge(self, typeof(Powers.HamoodBellyPower), 1m);
        }
        catch (Exception e) { Log("锁资源失败: " + e.Message); }
    }

    private static void SetBadge(Creature self, Type powerType, decimal amount)
    {
        try
        {
            PowerModel? power = null;
            foreach (var p in self.Powers)
            {
                if (p != null && p.GetType() == powerType) { power = p; break; }
            }
            if (power == null)
            {
                NinjaShared.ApplyPower(powerType, self, amount);
                foreach (var p in self.Powers)
                {
                    if (p != null && p.GetType() == powerType) { power = p; break; }
                }
            }
            if (power == null) return;
            int want = (int)amount;
            try { if ((int)power.Amount != want) power.SetAmount(want, false); } catch { /* 忽略 */ }
        }
        catch (Exception e) { Log($"挂图标 {powerType.Name} 失败: {e.Message}"); }
    }

    /// <summary>
    /// ★★ v0.2.1566（用户 2026-12-23：「把它们塞入卡组，**让攻击牌和技能牌尽量均匀分布**」）：
    /// 建好她的影子玩家牌堆之后，按**真实 `CardType`** 把整副牌重排成「攻击 / 技能交替」，
    /// 诅咒 / 能力牌（哈姆杀所有 ×5 等）**等距插进去**。
    ///
    /// 为什么放在**建牌堆那一刻**而不是写在定义里：卡牌类型要拿到真的 `CardModel` 才知道
    /// （蕾忍那套牌我们这边没有类型表），`ShadowPlayerFactory` 刚把牌放进 `DrawPile` 时最稳。
    /// 抽牌堆的顺序语义：`Cards[0]` = 下一张要抽的（`BossPiles.Draw` 取 `Cards[0]`）。
    /// </summary>
    internal static void ArrangeDeckAlternating(CharBossMonster? boss, MegaCrit.Sts2.Core.Entities.Players.Player? shadow)
    {
        try
        {
            if (boss == null || shadow == null || !IsMu(boss)) return;
            var pcs = shadow.PlayerCombatState;
            if (pcs == null) return;
            var pile = pcs.DrawPile;
            if (pile == null) return;

            var cards = new List<MegaCrit.Sts2.Core.Models.CardModel>();
            foreach (var c in pile.Cards) { if (c != null) cards.Add(c); }
            if (cards.Count < 6) return;

            var attacks = new List<MegaCrit.Sts2.Core.Models.CardModel>();
            var skills = new List<MegaCrit.Sts2.Core.Models.CardModel>();
            var others = new List<MegaCrit.Sts2.Core.Models.CardModel>();
            foreach (var c in cards)
            {
                MegaCrit.Sts2.Core.Entities.Cards.CardType t;
                try { t = c.Type; } catch { t = MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill; }
                if (t == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) attacks.Add(c);
                else if (t == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill) skills.Add(c);
                else others.Add(c);        // 能力 / 诅咒 / 状态
            }
            if (attacks.Count == 0 || skills.Count == 0) return;   // 类型读不出来就保持原样

            // ① 攻击 / 技能交替（多的那一类先手，少的那类用完就接另一类的余下）
            var seq = new List<MegaCrit.Sts2.Core.Models.CardModel>(cards.Count);
            int ai = 0, si = 0;
            bool wantAttack = attacks.Count >= skills.Count;
            while (ai < attacks.Count || si < skills.Count)
            {
                bool useAttack;
                if (wantAttack) useAttack = ai < attacks.Count;
                else useAttack = si >= skills.Count;
                if (useAttack) seq.Add(attacks[ai++]);
                else seq.Add(skills[si++]);
                wantAttack = !wantAttack;
            }

            // ② 其它牌等距插入（第 k 张放在 round(k*(len)/(others+1)) 处）
            if (others.Count > 0 && seq.Count > 0)
            {
                for (int k = 0; k < others.Count; k++)
                {
                    int pos = (int)Math.Round((k + 1.0) * seq.Count / (others.Count + 1.0));
                    if (pos < 0) pos = 0;
                    if (pos > seq.Count) pos = seq.Count;
                    seq.Insert(pos, others[k]);
                }
            }

            // ③ 写回抽牌堆（Cards[0] = 下一张抽到）
            foreach (var c in cards) { try { pile.RemoveInternal(c, true); } catch { /* 忽略 */ } }
            foreach (var c in seq) { try { pile.AddInternal(c, -1, true); } catch { /* 忽略 */ } }

            var order = new List<string>();
            for (int i = 0; i < seq.Count && i < 80; i++)
            {
                string tag;
                try
                {
                    tag = seq[i].Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack ? "攻"
                        : (seq[i].Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill ? "技" : "其");
                }
                catch { tag = "?"; }
                order.Add($"{tag}:{NinjaShared.EntryOf(seq[i])}");
            }
            Log($"卡组重排（攻击/技能交替、诅咒等距插入）：{seq.Count} 张 = 攻 {attacks.Count} / 技 {skills.Count} / 其它 {others.Count} ｜ {string.Join(" ", order)}");
        }
        catch (Exception e) { Log("卡组重排失败（保持原顺序）: " + e.Message); }
    }

    /// <summary>「哈姆杀所有」的致死伤害：单人 999、多人 9999（作者 `MuNinjaWheel.KillAllDamage`）。</summary>
    internal static decimal KillAllDamage(CharBossMonster? boss)
    {
        try
        {
            if (boss != null && NinjaShared.RealPlayersOf(boss).Count > 1) return 9999m;
        }
        catch { /* 忽略 */ }
        return 999m;
    }

    /// <summary>
    /// ★★ v0.2.1565（用户 2026-12-23：「目前这个致死意图不太对（只有一个小镰刀，没数字），
    /// 你把它改成本模组的无来源伤害意图」+ 追加「没有意图」）：
    /// **她手上还有「哈姆杀所有」时，这一回合要挨的那一发 999（多人 9999）** —— 给
    /// 「独立意图」行用（`BossHandPanel.Extra` 的 `damages`）和「发布原版意图」的合计
    /// （`BossSourcelessDamage.Total`）用；没有那张牌就返回 0。
    ///
    /// 以前（v0.2.1564 之前）这里是把一条原版 `DeathBlowIntent` 塞进 `MoveState.Intents`：
    /// 那玩意儿只画一个镰刀、**不显示数字**，而且我们的手牌栏意图行根本**不读** `MoveState.Intents`
    /// （它自己按 `Plan` + 独立意图那几列画）⇒ 玩家**一个图标都看不到**（用户原话「没有意图」）。
    /// 现在和冰雹风暴 / 炸弹 / 欧米伽 / 水银沙漏放在同一条**无来源攻势意图**管道里。
    /// </summary>
    internal static int KillAllIntentDamage(CharBossMonster? boss)
    {
        try
        {
            if (boss == null || !IsMu(boss)) return 0;
            if (!HandHasKillAll(boss)) return 0;
            return (int)KillAllDamage(boss);
        }
        catch { return 0; }
    }

    /// <summary>多人连带：每有一名**蕾忍**队友倒下 ⇒ +5 力量 / +5 敏捷（作者 `MuNinjaWatch.TeammateRage`）。</summary>
    private static void TeammateRage(CharBossMonster boss)
    {
        try
        {
            var combat = boss.CombatState;
            var self = boss.Creature;
            if (combat == null || self == null) return;
            if (NinjaShared.RealPlayersOf(boss).Count < 2) return;      // 单人局不做

            int dead = 0;
            foreach (var c in combat.Creatures)
            {
                if (c == null || ReferenceEquals(c, self) || c.IsAlive) continue;
                var m = c.Monster;
                if (m == null) continue;
                if (!NinjaBossRules.IsNinjaFamilyBoss(m)) continue;
                dead++;
            }
            if (dead <= 0) return;
            RageSeen.TryGetValue(boss, out var seen);
            if (dead <= seen) return;
            int add = dead - seen;
            RageSeen[boss] = dead;
            for (int i = 0; i < add; i++)
            {
                NinjaShared.ApplyPower(typeof(StrengthPower), self, 5m);
                NinjaShared.ApplyPower(typeof(DexterityPower), self, 5m);
            }
            Log($"{add} 名队友倒下 ⇒ +{5 * add} 力量 / +{5 * add} 敏捷");
        }
        catch (Exception e) { Log("队友加成失败: " + e.Message); }
    }

    // ── ② 辉星 getter 也答 999（作者的 StarsGetPostfix）────────────────────
    [HarmonyPatch(typeof(PlayerCombatState), "get_Stars")]
    internal static class LexMuStarsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PlayerCombatState? __instance, ref int __result)
        {
            try
            {
                if (__result == 999 || __instance == null) return;
                var field = typeof(PlayerCombatState).GetField("_player", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field?.GetValue(__instance) is Player player && player.Creature?.Monster is NinjaMuBoss)
                {
                    __result = 999;
                }
            }
            catch { /* 忽略 */ }
        }
    }

    // ── ③ 哈姆杀所有：她免疫，其余单位吃 999（作者的 HamoodCurseSafe）───────
    /// <summary>由启动钩子调（要等蕾忍模组里的那张诅咒牌解析得到）；幂等。</summary>
    internal static void Install()
    {
        if (_installed || !NinjaTypes.Available) return;
        _installed = true;
        try
        {
            var card = NinjaTypes.T("HamoodKillAll");
            // ⚠ 它是 `protected Task OnTurnEndInHand(PlayerChoiceContext)` —— 有一个参数，按无参找会找不到
            var onEnd = card?.GetMethod("OnTurnEndInHand", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                                        null, new[] { typeof(PlayerChoiceContext) }, null)
                        ?? card?.GetMethod("OnTurnEndInHand", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (onEnd == null) { NinjaTypes.NoteMissing("HamoodKillAll.OnTurnEndInHand"); return; }
            var prefix = typeof(LexMuNinjaMechanics).GetMethod(nameof(HamoodKillAllPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            new Harmony(ModEntry.ModId).Patch(onEnd, prefix: new HarmonyMethod(prefix));
            Logger.Log("[CharBoss] 姆忍：已接管「哈姆杀所有」的回合结束爆炸（她免疫，其余单位吃 999 / 多人 9999）");
        }
        catch (Exception e) { Log("挂「哈姆杀所有」补丁失败: " + e.GetType().Name + ": " + e.Message); }
    }

    private static bool HamoodKillAllPrefix(CardModel __instance, PlayerChoiceContext? choiceContext, ref Task __result)
    {
        try
        {
            var owner = __instance?.Owner?.Creature;
            var combat = owner?.CombatState;
            if (combat == null) return true;

            // 场上必须有姆忍（我们自己的，或附属那只还挂着的）
            bool hasMu = false;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster == null) continue;
                if (c.Monster is NinjaMuBoss || string.Equals(SafeKey(c.Monster), "NINJA_MU", StringComparison.Ordinal))
                {
                    hasMu = true;
                    break;
                }
            }
            if (!hasMu) return true;

            decimal dmg = 999m;
            try
            {
                var calc = __instance!.DynamicVars["CalculatedDamage"] as MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar;
                if (calc != null) dmg = calc.Calculate(null);
            }
            catch { dmg = 999m; }

            var targets = new List<Creature>();
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.IsPet) continue;
                if (c.Monster != null && string.Equals(SafeKey(c.Monster), "NINJA_MU", StringComparison.Ordinal)) continue;
                if (c.Monster is NinjaMuBoss) continue;
                targets.Add(c);
            }
            var ctx = choiceContext ?? new ThrowingPlayerChoiceContext();
            __result = CreatureCmd.Damage(ctx, targets, dmg, ValueProp.Unpowered, owner);
            Log($"哈姆杀所有炸了：姆忍免疫，其余 {targets.Count} 个单位吃 {dmg}");
            return false;
        }
        catch { return true; }
    }

    private static string SafeKey(MonsterModel? monster)
    {
        try { return (monster as CharBossMonster)?.Def?.Key ?? string.Empty; }
        catch { return string.Empty; }
    }

    // ── ④ 意图：手上还有「哈姆杀所有」⇒ 一条**无来源攻势** 999/9999（v0.2.1565 改为独立意图）──
    // ★★ v0.2.1565（用户 2026-12-23：「没有意图」+ 更早：「目前这个致死意图不太对（只有一个小镰刀，没数字）：
    //   你把它改成本模组的无来源伤害意图」）：
    //   这里**不再往 `MoveState.Intents` 里塞东西** —— 我们的手牌栏意图行根本不读它
    //   （它按 `Plan` 的各张牌意图 + 「独立意图」那两列自己画），玩家一个图标都看不到。
    //   现在那一发 999 走到「独立意图」管道里：
    //     · 显示 ⇒ `UI/BossHandPanel.Extra`（`damages.Add((999, "哈姆杀所有（回合结束，全体）"))`，
    //       画成**无来源攻势意图**，带数字）；
    //     · 发布给第三方（AI 顾问 / 薄荷尖塔 / 随机数预测）⇒ 并入 `Core/BossSourcelessDamage.Total`
    //       的合计里（`PublishVanillaIntents` 会把整组无来源伤害发成一条原版攻击意图）。
    //   取值口径 = `KillAllIntentDamage(boss)`：只有「她是姆忍 且 哈姆杀所有还在她手上」时才非 0。

    private static bool HandHasKillAll(CharBossMonster boss)
    {
        try
        {
            var hand = NinjaShared.HandOf(boss);
            if (hand == null) return false;
            foreach (var c in hand)
            {
                if (c == null) continue;
                if (NinjaShared.EntryOf(c).IndexOf("HAMOOD_KILL_ALL", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 120) return;
            Logger.Log("[CharBoss] 姆忍：" + message);
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>姆忍的本地化注入（键用我们自己的模型 id）。</summary>
internal static class LexMuLoc
{
    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_MU_BOSS.name"] = "蕾忍",
        // ★★ v0.2.1567（用户 2026-12-23）：用户改过的**新文案**（和 `HAMOOD_BELLY_POWER.description` 同一段）——
        //   因为「哈姆杀所有」那颗徽章撤掉了，那 999 的规则要写进这段说明里。
        ["NINJA_MU_BOSS.special"] =
            "蕾忍的蕾克拉与辉星锁定为 999。每当蕾忍受到攻击伤害时，他抽一张牌并丢弃一张牌。" +
            "「哈姆杀所有」对蕾忍无效。哈姆杀所有：在你的回合结束时，如果这张牌在你的手牌中，" +
            "所有玩家和敌人受到999点伤害。每有一个玩家，伤害数字多一个9。",
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["HAMOOD_BELLY_POWER.title"] = "哈姆的哈贝贝",
        ["HAMOOD_BELLY_POWER.name"] = "哈姆的哈贝贝",
        // ★★ v0.2.1567（用户 2026-12-23 逐字给的文案；同时撤掉了「蕾克拉 / 辉星 / 哈姆杀所有」三颗徽章 ⇒
        //   「哈姆杀所有」那 999 的规则也并进这一段）
        ["HAMOOD_BELLY_POWER.description"] =
            "蕾忍的蕾克拉与辉星锁定为 999。每当蕾忍受到攻击伤害时，他抽一张牌并丢弃一张牌。" +
            "「哈姆杀所有」对蕾忍无效。哈姆杀所有：在你的回合结束时，如果这张牌在你的手牌中，" +
            "所有玩家和敌人受到999点伤害。每有一个玩家，伤害数字多一个9。",
        ["HAMOOD_CURSE_POWER.title"] = "哈姆杀所有",
        ["HAMOOD_CURSE_POWER.name"] = "哈姆杀所有",
        ["HAMOOD_CURSE_POWER.description"] =
            "蕾忍的回合结束时，只要「哈姆杀所有」还在他手里，对所有单位造成 999 点伤害（联机 9999）。" +
            "打他一次，他就会重洗一次手牌——洗掉这张牌，你就活。",
        ["HAMOOD_STARS_POWER.title"] = "辉星",
        ["HAMOOD_STARS_POWER.name"] = "辉星",
        ["HAMOOD_STARS_POWER.description"] = "哈姆的哈贝贝：蕾忍的辉星锁定为 999。",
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
                Logger.Log("[CharBoss] 姆忍：本地化文本已注入（monsters/powers）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 姆忍：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
