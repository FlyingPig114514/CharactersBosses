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
            SetBadge(self, typeof(Powers.HamoodBellyPower), 1m);
            SetBadge(self, typeof(Powers.HamoodCursePower), KillAllDamage(boss));
            SetBadge(self, typeof(Powers.HamoodStarsPower), 999m);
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
                if (c.Monster is NinjaMuBoss || string.Equals(SafeKey(c.Monster), "LEXNINJA_MU", StringComparison.Ordinal))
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
                if (c.Monster != null && string.Equals(SafeKey(c.Monster), "LEXNINJA_MU", StringComparison.Ordinal)) continue;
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

    // ── ④ 意图：手上还有「哈姆杀所有」⇒ 补一条 999 致死意图（作者 MuNinjaCurseIntentPatch）──
    [HarmonyPatch(typeof(CharBossMonster), "PublishVanillaIntents")]
    internal static class LexMuCurseIntentPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance)
        {
            try
            {
                if (__instance is not NinjaMuBoss mu) return;
                if (!HandHasKillAll(mu)) return;
                decimal dmg = KillAllDamage(mu);

                var machine = (mu as MonsterModel)?.MoveStateMachine;
                var log = machine?.StateLog;
                if (log == null) return;
                MoveState? move = null;
                for (int i = log.Count - 1; i >= 0 && i >= log.Count - 4; i--)
                {
                    if (log[i] is MoveState ms) { move = ms; break; }
                }
                if (move == null) return;

                var field = typeof(MoveState).GetField("<Intents>k__BackingField", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                            ?? typeof(MoveState).GetField("_intents", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null) return;
                var intents = field.GetValue(move) as List<AbstractIntent>;
                if (intents == null)
                {
                    if (field.GetValue(move) is IEnumerable<AbstractIntent> seq)
                    {
                        intents = new List<AbstractIntent>(seq);
                        field.SetValue(move, intents);
                    }
                }
                if (intents == null) return;
                intents.Add(new DeathBlowIntent(() => dmg));
            }
            catch (Exception e) { Log("补致死意图失败: " + e.Message); }
        }
    }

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
        // 用户 2026-12-17 定的新文案（和 `NinjaMuCompat` 给附属那只用的同一条）
        ["NINJA_MU_BOSS.special"] =
            "蕾忍的[gold]蕾克拉[/gold]和[gold]辉星[/gold]锁定为[blue]999[/blue]。每当他受到[gold]攻击牌[/gold]的伤害时，" +
            "他随机丢弃[blue]1[/blue]张手牌并抽[blue]1[/blue]张牌。「哈姆杀所有」对蕾忍自己无效。",
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["HAMOOD_BELLY_POWER.title"] = "哈姆的哈贝贝",
        ["HAMOOD_BELLY_POWER.name"] = "哈姆的哈贝贝",
        ["HAMOOD_BELLY_POWER.description"] =
            "蕾克拉与辉星锁定为 999。受到攻击牌伤害时丢1抽1（洗掉手里一张牌）。「哈姆杀所有」对蕾忍无效。",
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
