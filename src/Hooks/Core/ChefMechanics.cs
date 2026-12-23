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
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>一只厨忍的运行时状态（每场战斗一份，第 1 回合清空）。</summary>
internal sealed class ChefState
{
    internal int TurnSeen = -1;
    internal bool Buffed;
    internal bool PainApplied;
    internal int DarkSoulUses;
    internal int LastHp = -1;
    internal bool KfcPending;
}

/// <summary>
/// **厨忍的机制层**（native port 阶段 A，v0.2.1382）：作者的 `ChefTick` / `ChefKfc` / `ChefPatches` /
/// `ChefRelics` / `ChefLoss` 的等价实现，逐条照搬（原文在 `.tmp/chef-src/`），判据换成我们自己的类型。
///
/// 为什么我们还要自己写一份：那 5 只蕾忍的机制原本都在作者的二进制里（`CharBossesChef.dll`）。
/// 用户 2026-12-17：「能不能把它和其它蕾忍 boss 都彻底变成本模组的一部分（就像观者 boss 那样）」⇒
/// 现在厨忍整套都在本模组源码里，不再加载作者的 dll（见 `docs/plans/ninja-native-port.md`）。
///
/// 分工：
/// <list type="bullet">
///   <item><b>回合开始</b>（<see cref="ChefTurnPatch"/>，挂在 `CharBossMonster.PrepareTurn`）：血量收口、
///         展示 buff（蕾克拉 + 肯德基 + 太痛苦了）、肯德基开饭登记、黑字斩 3 次上限；</item>
///   <item><b>进食结算</b>（<see cref="ChefFoodWatchPatch"/>，挂在 `Hook.AfterCardPlayed`）：
///         厨忍每打出一张「食物牌」就按牌给一份增益（<see cref="OnEaten"/>）；</item>
///   <item><b>开饭播报</b>（<see cref="ChefKfcVoicePatch"/>，挂在 `Hook.AfterSideTurnStart`）：
///         蕾忍**回合真正开始**那一刻播 `KFC.mp3` 并闪一下遗物；</item>
///   <item><b>运行时补丁</b>（<see cref="Install"/>）：佛和神呐不随机发食物、肯德基遗物不再自己发牌；</item>
///   <item><b>克隆附魔</b>（<see cref="PrepareHand"/>，在建手牌那一刻由 `BossScriptRunner.BuildHand` 调）；</item>
///   <item><b>遗物顺序</b>（<see cref="ReorderRelics"/>，建影子玩家之后由 `ShadowPlayerFactory.Attach` 调）。</item>
/// </list>
/// 败北彩蛋（狂宴 / 黑字斩斩杀 ⇒「厨师长的食材」）不在这里 —— 那一条走我们自己的
/// `Patches/BossLossMessagePatches.ApplyChefCookedMessage`（v0.2.1381 已做）。
/// </summary>
internal static class ChefMechanics
{
    private const string KfcVoicePath = "res://LexNinja2/audio/KFC.mp3";
    private const string GodVoicePath = "res://LexNinja2/audio/GodAndBuddha.mp3";

    /// <summary>狂宴给「两张忍者食物」时的池子（0 费 Token）。</summary>
    private static readonly string[] FoodPool =
    {
        ChefNinjaDef.CLeLiSu, ChefNinjaDef.CLizhi, ChefNinjaDef.CSpicyChicken, ChefNinjaDef.CColdCopper,
        ChefNinjaDef.CMengguBanana, ChefNinjaDef.CPenglaiCan, ChefNinjaDef.CYeSuanMilk, ChefNinjaDef.CSaltyFish,
    };

    private static readonly Dictionary<CharBossMonster, ChefState> States = new();
    private static int _logs;

    internal static bool IsChef(CharBossMonster? boss) => boss is NinjaChefBoss;

    /// <summary>这只生物是不是厨忍的影子玩家（出牌 / 遗物钩子的判据）。</summary>
    internal static bool IsChefShadow(Creature? creature) => creature?.Monster is NinjaChefBoss;

    private static ChefState StateOf(CharBossMonster boss)
    {
        if (!States.TryGetValue(boss, out var state))
        {
            state = new ChefState();
            States[boss] = state;
        }
        return state;
    }

    // ── ① 回合开始（作者 ChefTurnTick）──────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class ChefTurnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance)
        {
            try { OnBossTurn(__instance); }
            catch (Exception e) { Log("厨忍回合结算失败: " + e.GetType().Name + ": " + e.Message); }
        }
    }

    private static void OnBossTurn(CharBossMonster? boss)
    {
        if (boss is not NinjaChefBoss chef) return;
        var self = chef.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = chef.TurnNumber; } catch { turn = 0; }

        var state = StateOf(chef);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            // 新的一场战斗：状态清空
            state.Buffed = false;
            state.PainApplied = false;
            state.DarkSoulUses = 0;
            state.LastHp = -1;
            state.KfcPending = false;
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;

        EnsureHp(chef, self, state);
        EnsurePowers(chef, self, state);
        KfcTurn(chef, turn, state);
        LogHand(chef, turn);
        LimitDarkSoulCut(chef, state);
    }

    /// <summary>
    /// 血量收口：**只在第一次（第 1 回合）收一次到 650**。
    ///
    /// ★ v0.2.1389（用户）：「让多人时如果厨忍用狂宴或暗魂影术十字斩这两张牌斩杀了玩家，真的让厨忍根据牌的
    /// 规则获得最大生命值」—— 那点加血上限必须**留得住**：以前每回合都按 `HpFor` 硬收口（500 时代），
    /// 隔一回合就把狂宴加的血抹掉。而且现在血量是固定 650（不再随进阶 / 恐惧变），所以之后也不必再校正。
    /// </summary>
    private static void EnsureHp(NinjaChefBoss boss, Creature self, ChefState state)
    {
        int target = ChefNinjaDef.HpFor(boss);
        // ★ v0.2.1594：就算 state 里有上一场的残留（LastHp >= 0），只要现在**低于**固定值也必须抬上去
        //   —— 否则读档 / 重开一场时会被 FixActHp 的旧值（548）留在那儿不动。
        if (self.MaxHp < target)
        {
            self.SetMaxHpInternal(target);
            self.SetCurrentHpInternal(target);
            state.LastHp = target;
            Log($"血量校正为 {target}（原来 {self.MaxHp}）");
            return;
        }
        if (state.LastHp >= 0) return;                 // 已经校正过 ⇒ 之后的血量（含击杀加的上限）一律不动
        // ★ v0.2.1590（用户 2026-12-23：「他战斗开始时是 700，战斗中获得最大生命值只会更多，
        //   你这在瞎限制什么？」）：**只兜底往上抬，绝不往下压**。
        //   以前是无条件 SetMaxHpInternal(固定值) ⇒ 他带的那 6 件加血上限的遗物（火龙果/草莓/
        //   梨子/芒果/布质果实/芙芳蘑菇，合计 +100 多）先加到上限上，到了他回合开始被这一句压回去
        //   ⇒ 玩家看到的就是「第二回合血上限少了 100 多」。
        if (self.MaxHp >= target)
        {
            state.LastHp = self.MaxHp;
            Log($"血量已 ≥ 固定值 {target}（现在 {self.CurrentHp}/{self.MaxHp}）⇒ 不再收口");
            return;
        }
        self.SetMaxHpInternal(target);
        self.SetCurrentHpInternal(target);
        state.LastHp = target;
        Log($"血量校正为 {target}");
    }

    /// <summary>展示 buff：蕾克拉 + 肯德基（特殊效果栏那颗由框架在战斗开始就挂了）+ 太痛苦了。</summary>
    private static void EnsurePowers(NinjaChefBoss boss, Creature self, ChefState state)
    {
        if (!state.Buffed)
        {
            state.Buffed = true;
            ApplyPower(typeof(Powers.ChefKelaPower), self, 1m);
            if (FindPower(self, "ChefKfcPower") == null) ApplyPower(typeof(Powers.ChefKfcPower), self, 1m);
            Log("展示 buff 已挂：蕾克拉=" + (FindPower(self, "ChefKelaPower") != null)
                + "，肯德基=" + (FindPower(self, "ChefKfcPower") != null));
        }
        if (state.PainApplied) return;
        state.PainApplied = true;
        var pain = NinjaTypes.T("Pain");
        if (pain == null) { NinjaTypes.NoteMissing("Power Pain（太痛苦了）"); return; }
        if (FindPower(self, "Pain") == null) ApplyPower(pain, self, 1m);
    }

    private static PowerModel? FindPower(Creature creature, string typeName)
    {
        try
        {
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == typeName) return p;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>肯德基遗物：只在第 1/4/7… 回合开饭（先登记，等蕾忍回合开始再播报）。</summary>
    private static void KfcTurn(NinjaChefBoss boss, int turn, ChefState state)
    {
        if (!ChefNinjaDef.KfcTurn(turn)) return;
        state.KfcPending = true;
        Log($"肯德基：第 {turn} 回合登记开饭，等蕾忍回合开始播");
    }

    internal static bool TakeKfcPending(CharBossMonster boss)
    {
        var state = StateOf(boss);
        if (!state.KfcPending) return false;
        state.KfcPending = false;
        return true;
    }

    /// <summary>蕾忍回合真正开始那一刻播报（`KFC.mp3` + 遗物闪一下）。</summary>
    internal static void PlayKfc(NinjaChefBoss boss)
    {
        try
        {
            var relic = FindRelic(boss.Shadow, "KFC");
            if (relic != null)
            {
                // 把计数拨到「差一回合就发」，这样闪光是亮的（它自己的发牌也被我们拦了）
                try
                {
                    var prop = relic.GetType().GetProperty("TurnsSeen", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var field = relic.GetType().GetField("TurnsSeen", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var threshold = 0;
                    try
                    {
                        var tp = relic.GetType().GetProperty("TurnsThreshold", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                                 ?? relic.GetType().GetField("TurnsThreshold", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                        threshold = Convert.ToInt32(relic.GetType().GetField("TurnsThreshold", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null)
                                                    ?? relic.GetType().GetProperty("TurnsThreshold", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null)
                                                    ?? 0);
                    }
                    catch { threshold = 0; }
                    object? value = threshold > 0 ? threshold - 1 : 1;
                    if (prop != null && prop.CanWrite) prop.SetValue(relic, value);
                    else if (field != null) field.SetValue(relic, value);
                }
                catch { /* 计数器改不动就算了，不影响播报 */ }
                try { relic.Flash(); } catch { /* 忽略 */ }
            }
            PlayVoice(KfcVoicePath);
            Log("肯德基开饭（蕾忍回合开始）" + (relic == null ? "（遗物栏里没找到 KFC 遗物）" : string.Empty));
        }
        catch (Exception e) { Log("肯德基播报失败: " + e.Message); }
    }

    /// <summary>打出手牌里到底是哪几张（对照剧本核意图）。</summary>
    private static void LogHand(NinjaChefBoss boss, int turn)
    {
        if (_logs++ > 40) return;
        try
        {
            var hand = boss.Shadow?.PlayerCombatState?.Hand?.Cards;
            var names = new List<string>();
            if (hand != null) foreach (var c in hand) names.Add(c == null ? "(空)" : c.GetType().Name);
            Log($"第 {turn} 回合手牌（{names.Count}）：{string.Join("、", names)}");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>暗魂影术黑字斩全场只出 3 次：第 4 次起在手里直接变成「一字切」。</summary>
    private static void LimitDarkSoulCut(NinjaChefBoss boss, ChefState state)
    {
        try
        {
            var hand = boss.Shadow?.PlayerCombatState?.Hand?.Cards;
            if (hand == null) return;
            CardModel? darkSoul = null;
            foreach (var c in hand)
            {
                if (c == null) continue;
                if (c.GetType().Name == ChefNinjaDef.CDarkSoulCut) { darkSoul = c; break; }
            }
            if (darkSoul == null) return;
            if (state.DarkSoulUses < 3)
            {
                state.DarkSoulUses++;
                Log($"黑字斩第 {state.DarkSoulUses} 次");
                return;
            }
            var yiCut = NinjaTypes.Any(ChefNinjaDef.CYiCut);
            if (yiCut == null) { NinjaTypes.NoteMissing("牌 " + ChefNinjaDef.CYiCut); return; }
            var combat = boss.CombatState;
            var owner = darkSoul.Owner;
            CardModel? proto = null;
            try { proto = ModelDb.GetById<CardModel>(ModelDb.GetId(yiCut)); } catch { proto = null; }
            if (proto == null || owner == null) return;
            var made = combat.CreateCard(proto, owner);
            // ⚠ 0.115 的 `CardCmd.TransformTo` 不是泛型（`TransformTo<T>` 在别的版本才有）⇒ 用 `Transform(原牌, 替换牌, 样式)`
            Fire(CardCmd.Transform(darkSoul, made, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.HorizontalLayout));
            Log("黑字斩已满 3 次，这次换成一字切");
        }
        catch (Exception e) { Log("黑字斩次数上限处理失败: " + e.Message); }
    }

    // ── ② 进食结算（作者 ChefKfc.FoodWatch）────────────────────────────────
    [HarmonyPatch(typeof(Hook), "AfterCardPlayed")]
    internal static class ChefFoodWatchPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CardPlay cardPlay)
        {
            try
            {
                var card = cardPlay?.Card;
                if (card == null) return;
                // 只有厨忍本人的影子玩家打牌才算「蕾忍进食」；真人玩家吃食物不触发
                if (cardPlay!.Player?.Creature?.Monster is not NinjaChefBoss boss) return;
                OnEaten(boss, card);
            }
            catch (Exception e) { Log("进食判定异常: " + e.Message); }
        }
    }

    /// <summary>肯德基的实际结算：按打出的那张食物牌给一份增益（表就是下面这一串 if）。</summary>
    private static void OnEaten(NinjaChefBoss boss, CardModel card)
    {
        try
        {
            var self = boss.Creature;
            var combat = self?.CombatState;
            if (self == null || combat == null) return;
            var victim = TargetPlayer(boss);
            string name = card.GetType().Name;

            switch (name)
            {
                case "FeedingFrenzy":
                    ApplyPower(typeof(MegaCrit.Sts2.Core.Models.Powers.StrengthPower), self, 1m);
                    break;

                case "Lizhi":
                    // 好荔枝：恢复 10 点生命
                    Fire(CreatureCmd.Heal(self, 10m, true));
                    Log($"好荔枝：回血 10，现在 {self.CurrentHp}/{self.MaxHp}");
                    break;

                case "SpicyChicken":
                    if (victim != null) Fire(PutInDiscardPile(combat, victim, typeof(MegaCrit.Sts2.Core.Models.Cards.Burn)));
                    break;

                case "LeLiSu":
                    Fire(CreatureCmd.GainBlock(self, 15m, ValueProp.Move, null));
                    break;

                case "ColdCopper":
                    ApplyPower(typeof(MegaCrit.Sts2.Core.Models.Powers.DexterityPower), self, 1m);
                    break;

                case "MengguBanana":
                    ApplyPower(typeof(MegaCrit.Sts2.Core.Models.Powers.RegenPower), self, 5m);
                    break;

                case "PenglaiCan":
                    if (victim != null) Fire(PutInDiscardPile(combat, victim, typeof(MegaCrit.Sts2.Core.Models.Cards.Void)));
                    break;

                case "YeSuanMilk":
                    // 酸奶油：蕾克拉翻倍
                    {
                        var bank = boss.Shadow;
                        int kela = NinjaKela.ReadKela(bank);
                        if (bank != null && kela > 0)
                        {
                            NinjaKela.Gain(bank, kela, null);
                            Log($"酸奶油：蕾克拉 {kela} → {NinjaKela.ReadKela(bank)}");
                        }
                        break;
                    }

                case "SaltyFish":
                    if (victim != null) DumpDrawPileToDiscard(victim);
                    break;

                case "Feed":
                    {
                        // 狂宴：玩家和蕾忍各得两张忍者食物
                        var bank = boss.Shadow;
                        for (int i = 0; i < 2; i++)
                        {
                            var foodForVictim = RandomFood();
                            if (victim != null && foodForVictim != null) PutInHand(combat, victim, foodForVictim);
                            var foodForBoss = RandomFood();
                            if (bank != null && foodForBoss != null) PutInHand(combat, bank, foodForBoss);
                        }
                        break;
                    }
            }
        }
        catch (Exception e) { Log("肯德基结算失败: " + e.Message); }
    }

    private static Type? RandomFood()
    {
        var name = FoodPool[Random.Shared.Next(FoodPool.Length)];
        var t = NinjaTypes.Any(name);
        if (t == null) NinjaTypes.NoteMissing("牌 " + name);
        return t;
    }

    // ── ②b 击杀奖励：狂宴 / 暗魂影术黑字斩斩杀玩家 ⇒ 她获得最大生命值（v0.2.1389）────
    /// <summary>
    /// 用户 2026-12-17：「**让多人时如果厨忍用狂宴或暗魂影术十字斩这两张牌斩杀了玩家（奥斯提和瓦皮之类的随从不算），
    /// 真的让厨忍根据牌的规则获得最大生命值**」。
    ///
    /// 原版那两张牌的「击杀奖励」是写在它们自己 `OnPlay` 里的：
    /// <code>
    /// bool shouldTriggerFatal = target.Powers.All(p =&gt; p.ShouldOwnerDeathTriggerFatal());
    /// var attack = await DamageCmd.Attack(...).Execute(ctx);
    /// if (shouldTriggerFatal &amp;&amp; attack.Results.Any(r =&gt; r.WasTargetKilled))
    ///     await CreatureCmd.GainMaxHp(Owner.Creature, DynamicVars.MaxHp.IntValue);
    /// </code>
    /// 单人局那条路是好的；**多人局里玩家被打倒之后 `WasTargetKilled` 并不成立**（倒下的玩家不算「被击杀的目标」
    /// ⇒ 两条都不给加血）。所以这里自己补一遍，判据只认**真人玩家**（宠物/随从不算）：
    /// <list type="number">
    ///   <item>这次出的牌是 `Feed`（狂宴）或 `DarkSoulCut`（暗魂影术黑字斩）；</item>
    ///   <item>出牌**之前**还活着的真人玩家，出牌**之后**死了至少一个；</item>
    ///   <item>她自己的最大生命**没有**因为原版那条路变高（变高了就说明原版给过了，不重复给）；</item>
    ///   <item>按那张牌的 `MaxHp`（读不到就按狂宴的基础 +3）给她加最大生命。</item>
    /// </list>
    /// </summary>
    [HarmonyPatch(typeof(CharBossMonster), "PlayOne")]
    internal static class ChefKillBonusPatch
    {
        private static readonly Dictionary<CharBossMonster, int> HpBefore = new();
        private static readonly Dictionary<CharBossMonster, List<Player>> AliveBefore = new();

        [HarmonyPrefix]
        private static void Prefix(CharBossMonster __instance)
        {
            try
            {
                if (__instance is not NinjaChefBoss boss) return;
                HpBefore[boss] = boss.Creature?.MaxHp ?? -1;
                var alive = new List<Player>();
                foreach (var p in NinjaShared.RealPlayersOf(boss))
                {
                    try { if (p?.Creature != null && p.Creature.IsAlive) alive.Add(p); } catch { /* 忽略 */ }
                }
                AliveBefore[boss] = alive;
            }
            catch { /* 忽略 */ }
        }

        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance, object[] __args, object? __result)
        {
            try
            {
                if (__instance is not NinjaChefBoss boss) return;
                var card = FindPlayedCard(__args);
                if (card == null) return;
                string name = card.GetType().Name;
                if (name != "Feed" && name != "DarkSoulCut") return;

                HpBefore.TryGetValue(boss, out var hpBefore);
                AliveBefore.TryGetValue(boss, out var alive);
                _ = AfterKillCardAsync(boss, card, name, hpBefore, alive ?? new List<Player>(), __result as Task);
            }
            catch { /* 忽略 */ }
        }

        private static CardModel? FindPlayedCard(object[]? args)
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

        private static int KillBonusAmount(CardModel card)
        {
            try
            {
                foreach (var key in new[] { "MaxHp", "MaxHpVar", "HitPoint", "HpGain", "MaxHpGain" })
                {
                    try
                    {
                        if (!card.DynamicVars.TryGetValue(key, out var v) || v == null) continue;
                        int n = (int)Math.Round((double)v.BaseValue);
                        if (n > 0) return n;
                    }
                    catch { /* 试下一个键 */ }
                }
            }
            catch { /* 忽略 */ }
            return 3;        // 狂宴（原版）的基础值
        }

        private static async Task AfterKillCardAsync(NinjaChefBoss boss, CardModel card, string cardName,
                                                     int hpBefore, List<Player> aliveBefore, Task? wait)
        {
            try
            {
                if (wait != null) { try { await wait; } catch { /* 出牌本身失败就别再补 */ } }

                var self = boss.Creature;
                if (self == null) return;
                if (hpBefore >= 0 && self.MaxHp > hpBefore) return;      // 原版那条已经给了（单人局）

                int killed = 0;
                foreach (var p in aliveBefore)
                {
                    try { if (p?.Creature != null && p.Creature.CurrentHp <= 0) killed++; } catch { /* 忽略 */ }
                }
                if (killed <= 0) return;                                   // 没打死真人玩家（宠物 / 随从不算）

                int gain = KillBonusAmount(card);
                if (gain <= 0) return;
                await CreatureCmd.GainMaxHp(self, gain);
                Log($"{cardName} 斩杀 {killed} 名玩家 ⇒ 按牌面规则获得 +{gain} 最大生命（现 {self.MaxHp}/{self.CurrentHp}）");
            }
            catch (Exception e) { Log("击杀加血上限失败: " + e.Message); }
        }
    }

    // ── ③ 开饭播报（作者 KfcVoicePatch）────────────────────────────────────
    [HarmonyPatch(typeof(Hook), "AfterSideTurnStart")]
    internal static class ChefKfcVoicePatch
    {
        [HarmonyPostfix]
        private static void Postfix(CombatSide side, IReadOnlyList<Creature> participants)
        {
            try
            {
                if (side != CombatSide.Enemy || participants == null) return;
                foreach (var c in participants)
                {
                    if (c?.Monster is not NinjaChefBoss boss) continue;
                    if (!TakeKfcPending(boss)) continue;
                    PlayKfc(boss);
                }
            }
            catch (Exception e) { Log("肯德基播报异常: " + e.Message); }
        }
    }

    /// <summary>拦下往厨忍手牌里印牌（他的手牌是剧本写死的，一张多的都不能进）。</summary>
    [HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardToCombat))]
    internal static class ChefNoPrintToHandPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(CardModel? card, PileType newPileType, Player? creator, ref Task<CardPileAddResult> __result)
        {
            try
            {
                if (newPileType != PileType.Hand) return true;
                if (creator?.Creature?.Monster is not NinjaChefBoss) return true;
                Log("拦下印牌：" + (card == null ? "?" : card.GetType().Name) + " → 蕾忍手牌");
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

    // ── ④ 运行时补丁（要等蕾忍模组里的类型解析得到才挂）───────────────────
    private static bool _installed;

    /// <summary>由 `NinjaTypes` 可用之后的启动钩子调（幂等）。挂了两个：佛和神呐不随机、肯德基遗物不自己发牌。</summary>
    internal static void Install()
    {
        if (_installed) return;
        if (!NinjaTypes.Available) return;
        _installed = true;
        var harmony = new Harmony(ModEntry.ModId);

        // 佛和神呐：作者口径 —— 「厨忍吃什么是剧本写死的」，所以掐掉原版的随机发食物，只补语音。
        // 优先级 High：别的模组（老蕾忍附属）也在这个方法上挂了固定发牌的前缀，要抢在它前面。
        try
        {
            var god = NinjaTypes.T(ChefNinjaDef.CGodAndBuddha);
            var onPlay = god?.GetMethod("OnPlay", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (onPlay != null)
            {
                var prefix = typeof(ChefMechanics).GetMethod(nameof(GodAndBuddhaPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(onPlay, prefix: new HarmonyMethod(prefix) { priority = Priority.High });
                Log("已接管「佛和神呐」的随机发食物（厨忍手里不随机，只播语音）");
            }
            else NinjaTypes.NoteMissing("GodAndBuddha.OnPlay");
        }
        catch (Exception e) { Log("挂「佛和神呐」补丁失败: " + e.GetType().Name + ": " + e.Message); }

        // 肯德基遗物在厨忍身上只播语音、不发牌（发牌由我们按第 1/4/7… 回合自己跑）
        try
        {
            var kfc = NinjaTypes.T("KFC");
            var hook = kfc?.GetMethod("AfterSideTurnStart", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (hook != null)
            {
                var prefix = typeof(ChefMechanics).GetMethod(nameof(KfcSilentPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(hook, prefix: new HarmonyMethod(prefix));
                Log("肯德基遗物：厨忍身上不再自己发牌（只播语音）");
            }
            else NinjaTypes.NoteMissing("KFC.AfterSideTurnStart");
        }
        catch (Exception e) { Log("挂肯德基遗物补丁失败: " + e.GetType().Name + ": " + e.Message); }
    }

    private static bool GodAndBuddhaPrefix(CardModel __instance, ref Task __result)
    {
        try
        {
            var boss = __instance?.Owner?.Creature?.Monster as CharBossMonster;
            // ★ v0.2.1384：这个前缀现在管**所有蕾忍系** Boss（作者原版也是对任何蕾忍 Boss 一律截断）——
            //   厨忍：播语音；嘉豪：静默截断（食物由 `LexJiahaoMechanics` 按剧本固定补）。
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return true;
            if (boss is NinjaChefBoss)
            {
                PlayVoice(GodVoicePath);
                Log("佛和神呐：语音已播（跳过随机食物）");
            }
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }

    private static bool KfcSilentPrefix(RelicModel __instance, ref Task __result)
    {
        try
        {
            if (!IsChefShadow(__instance?.Owner?.Creature)) return true;
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }

    // ── ⑤ 克隆附魔（作者 GodAndBuddhaClone）：建手牌那一刻补一次 ─────────────
    /// <summary>「佛和神呐」本场带**克隆**附魔（用户/作者口径）。由 `BossScriptRunner.BuildHand` 在建完手牌后调。</summary>
    internal static void PrepareHand(CharBossMonster? boss, PlayerCombatState? pcs)
    {
        try
        {
            if (boss is not NinjaChefBoss || pcs == null) return;
            var hand = pcs.Hand?.Cards;
            if (hand == null) return;
            foreach (var card in hand)
            {
                if (card == null) continue;
                if (card.GetType().Name != ChefNinjaDef.CGodAndBuddha) continue;
                if (card.Enchantment != null) continue;
                try
                {
                    var canonical = ModelDb.Enchantment<MegaCrit.Sts2.Core.Models.Enchantments.Clone>();
                    card.EnchantInternal(canonical.ToMutable(), 1m);
                }
                catch (Exception e) { Log("克隆附魔失败: " + e.Message); }
            }
        }
        catch { /* 纯增强，失败不影响战斗 */ }
    }

    // ── ⑥ 遗物顺序（作者 ChefRelicPatch）：把影子玩家的遗物按作者的顺序排一遍 ──
    internal static void ReorderRelics(CharBossMonster? boss, Player? shadow)
    {
        try
        {
            if (boss is not NinjaChefBoss || shadow == null) return;
            var field = typeof(Player).GetField("_relics", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(shadow) is not List<RelicModel> list || list.Count < 2) return;

            var sorted = new List<RelicModel>(list);
            sorted.Sort((a, b) => RankOf(a).CompareTo(RankOf(b)));
            list.Clear();
            list.AddRange(sorted);

            var names = new List<string>();
            foreach (var r in list) names.Add(r?.GetType().Name ?? "?");
            Log("遗物已按剧本顺序排好：" + string.Join(" / ", names));
        }
        catch (Exception e) { Log("遗物排序失败: " + e.Message); }
    }

    private static int RankOf(RelicModel? relic)
    {
        if (relic == null) return ChefNinjaDef.OrderedRelicNames.Length;
        string name = relic.GetType().Name;
        for (int i = 0; i < ChefNinjaDef.OrderedRelicNames.Length; i++)
        {
            var want = ChefNinjaDef.OrderedRelicNames[i];
            if (name == want) return i;
            if (want == "Neow" && name.Contains("Neow", StringComparison.OrdinalIgnoreCase)) return i;
        }
        return ChefNinjaDef.OrderedRelicNames.Length;
    }

    // ── 工具 ────────────────────────────────────────────────────────────────
    /// <summary>这只 Boss 打的是哪位**真人**玩家（影子玩家 Monster 不为空 ⇒ 跳过）。</summary>
    internal static Player? TargetPlayer(CharBossMonster boss)
    {
        try
        {
            var locked = BossLockOn.TargetFor(boss);
            if (IsHuman(locked)) return locked;
            var players = (boss as MonsterModel)?.CombatState?.Players;
            if (players != null)
            {
                foreach (var p in players)
                {
                    if (IsHuman(p)) return p;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static bool IsHuman(Player? player)
    {
        try
        {
            var c = player?.Creature;
            return c != null && c.IsAlive && c.Monster == null;
        }
        catch { return false; }
    }

    /// <summary>施放任意 Power 子类型（蕾忍的 Power 基类不在本程序集里，泛型约束过不去 ⇒ 运行期闭合）。</summary>
    internal static void ApplyPower(Type? powerType, Creature target, decimal amount)
    {
        if (powerType == null || target == null) return;
        try
        {
            foreach (var m in typeof(PowerCmd).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "Apply" || !m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                if (ps.Length < 3 || ps.Length > 6) continue;
                if (ps[0].ParameterType != typeof(PlayerChoiceContext)) continue;
                if (ps[1].ParameterType != typeof(Creature)) continue;
                if (ps[2].ParameterType != typeof(decimal)) continue;

                var closed = m.MakeGenericMethod(powerType);
                var cps = closed.GetParameters();
                var args = new object?[cps.Length];
                args[0] = new BlockingPlayerChoiceContext();
                args[1] = target;
                args[2] = amount;
                for (int i = 3; i < cps.Length; i++)
                {
                    var pt = cps[i].ParameterType;
                    args[i] = pt == typeof(Creature) ? target
                        : pt == typeof(CardModel) ? null
                        : pt == typeof(bool) ? false
                        : pt.IsValueType ? Activator.CreateInstance(pt) : null;
                }
                Fire(closed.Invoke(null, args) as Task);
                return;
            }
            Log($"找不到可用的 PowerCmd.Apply 重载（{powerType.Name}）");
        }
        catch (Exception e) { Log($"施放 {powerType.Name} 失败: {e.InnerException?.Message ?? e.Message}"); }
    }

    private static CardModel? CreateCard(ICombatState combat, Type cardType, Player owner)
    {
        var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(cardType));
        if (proto == null) { NinjaTypes.NoteMissing("牌 " + cardType.Name); return null; }
        return combat.CreateCard(proto, owner);
    }

    /// <summary>给某个玩家的弃牌堆加一张状态牌，并在屏幕中间亮一下。</summary>
    private static async Task PutInDiscardPile(ICombatState combat, Player player, Type cardType)
    {
        var made = CreateCard(combat, cardType, player);
        if (made == null) return;
        var result = await CardPileCmd.AddGeneratedCardToCombat(made, PileType.Discard, player, CardPilePosition.Bottom);
        Log($"弃牌堆 +1 张 {cardType.Name}（给 {PlayerName(player)}）");
        try
        {
            if (!result.success) return;
            CardCmd.PreviewCardPileAdd(result, 1.2f);
            await Cmd.Wait(0.45f);
        }
        catch { /* 展示失败不影响塞牌 */ }
    }

    /// <summary>给某个玩家的手牌加一张指定的牌（狂宴的「两张忍者食物」用）。</summary>
    private static void PutInHand(ICombatState combat, Player player, Type cardType)
    {
        var made = CreateCard(combat, cardType, player);
        if (made == null) return;
        Fire(CardPileCmd.AddGeneratedCardToCombat(made, PileType.Hand, player, CardPilePosition.Top));
    }

    /// <summary>把某个玩家的抽牌堆整个倒进弃牌堆（咸鱼回转）。</summary>
    private static void DumpDrawPileToDiscard(Player player)
    {
        try
        {
            var cards = player.PlayerCombatState?.DrawPile?.Cards;
            if (cards == null || cards.Count == 0) return;
            var list = new List<CardModel>(cards);
            Log($"咸鱼回转：目标 {PlayerName(player)}，抽牌堆 {list.Count} 张");
            Fire(CardPileCmd.Add(list, PileType.Discard, CardPilePosition.Bottom, null, false));
        }
        catch (Exception e) { Log("咸鱼回转失败: " + e.Message); }
    }

    internal static void PlayVoice(string path, float volume = 1f)
    {
        try
        {
            var stream = Godot.GD.Load<Godot.AudioStream>(path);
            if (stream == null) { Log("音频加载失败: " + path); return; }
            if (Godot.Engine.GetMainLoop() is not Godot.SceneTree tree || tree.Root == null) return;
            var player = new Godot.AudioStreamPlayer
            {
                Stream = stream,
                VolumeDb = Godot.Mathf.LinearToDb(volume <= 0f ? 0.001f : volume),
                Autoplay = true,
            };
            tree.Root.AddChild(player);
            player.Finished += () => player.QueueFree();
        }
        catch (Exception e) { Log("播放音频失败: " + path + " → " + e.Message); }
    }

    private static string PlayerName(Player? player)
    {
        try { return player?.Creature?.Name ?? "(无)"; }
        catch { return "(未知)"; }
    }

    private static RelicModel? FindRelic(Player? shadow, string typeName)
    {
        try
        {
            var relics = shadow?.Relics;
            if (relics == null) return null;
            foreach (var r in relics)
            {
                if (r != null && r.GetType().Name == typeName) return r;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static void Fire(object? maybeTask)
    {
        if (maybeTask is Task t)
        {
            _ = t.ContinueWith(x => Log("异步命令异常: " + x.Exception?.GetBaseException()?.Message),
                               TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 厨忍：" + message); } catch { /* 忽略 */ }
    }
}

/// <summary>
/// 厨忍的**本地化注入**（作者 `CharBossesChef.LocInject` 的等价物）：本模组没有它的 pck，
/// 所以 Boss 名 / 机制说明 / 战斗标题 / 败北台词全在运行期塞进 `monsters` / `powers` / `encounters` 三张表。
/// 幂等；由 `LocTableOverrideApplyPatch` 在每次「本地化表建好」之后调。
/// </summary>
internal static class ChefLoc
{
    /// <summary>
    /// ★ v0.2.1585（用户 2026-12-23：「厨忍的特殊效果在 wiki 上怎么没写全？」）：
    ///   以前 `NINJA_CHEF_BOSS.special` 只写了「肯德基：蕾忍进食（打出食物牌）时会获得对应增益。」这一句**概括**，
    ///   完整清单（10 条食物增益）只在 `CHEF_KFC_POWER.description` 里。
    ///   游戏内的**特殊效果说明框**读的是那个 power 的 `HoverTips`（`BossSpecialTip`）⇒ 游戏里一直是全的；
    ///   而**百科页 / 配置界面的悬浮预览 / 地图悬停**读的都是这一句 `special` ⇒ 只有概括句，看着就是「没写全」。
    ///   （手忍 / 姆忍 / 砂忍 / 嘉豪那几只的 `special` 本身就写全了，所以只有厨忍这一只显得缺。）
    ///   现在两边共用下面两个常量，`special` 也写全，行为和那几只对齐。
    /// </summary>
    private const string ChefBlockLine = "每当蕾忍在拥有格挡时将要失去生命，改为使用等量格挡抵消伤害。";

    /// <summary>「蕾忍进食」的 10 条增益清单（`special` 与 `CHEF_KFC_POWER.description` 共用这一份）。</summary>
    private const string ChefFoodList =
        "疯狂进食：获得1点力量\n好荔枝：恢复10点生命\n辣翅：向玩家的弃牌堆中加入一张灼伤\n" +
        "勒里酥：获得15点格挡\n凉拌铜块：获得1点敏捷\n内蒙古区的大香蕉：获得5层再生\n蓬莱罐头：向玩家的弃牌堆中加入一张虚空\n" +
        "酸奶油：蕾克拉翻倍\n咸鱼回转：将玩家的抽牌堆全部置入弃牌堆\n狂宴：你和蕾忍各获得两张忍者食物";

    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_CHEF_BOSS.name"] = "蕾忍",
        // ★ v0.2.1389（用户）：「给他特殊效果中加上炼药猎同款有格挡时用格挡挡失去生命
        //   （描述中直接加一句和炼药猎一样的，在最顶上一行）」⇒ 顶上这一行逐字照炼药猎那句。
        // ★ v0.2.1585：概括句后面补上完整清单（以前只写「会获得对应增益」，百科页看着就是没写全）。
        ["NINJA_CHEF_BOSS.special"] =
            "肯德基：蕾忍进食（打出食物牌）时会获得对应增益：\n" + ChefFoodList,
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["CHEF_KFC_POWER.title"] = "疯狂进食",
        ["CHEF_KFC_POWER.name"] = "疯狂进食",
        ["CHEF_KFC_POWER.description"] =
            // ★ v0.2.1389：顶上第一行 = 炼药猎同款「有格挡时用格挡挡失去生命」（机制见 BrewerBossBlockableHpLossPatch）
            // ★ v0.2.1585：清单抽成常量 `ChefFoodList`，与 `NINJA_CHEF_BOSS.special` 共用一份，免得两边走样。
            "蕾忍进食时会获得对应增益：\n" + ChefFoodList,
        ["CHEF_KELA_POWER.title"] = "蕾克拉",
        ["CHEF_KELA_POWER.name"] = "蕾克拉",
        ["CHEF_KELA_POWER.description"] = "蕾忍当前持有的蕾克拉。蕾克拉跨回合保留，蕾忍打出需要蕾克拉的牌时从这里扣。",
    };

    private static readonly Dictionary<string, string> EncounterEntries = new(StringComparer.Ordinal)
    {
        // ★ v0.2.1494（用户 2026-12-20「让蕾忍 boss 与其它 boss 对齐」）：遭遇标题统一成
        //   `角色 · 设计名（第N幕）`（和 zhs/encounters.json 里 `静默猎手 · 刀猎（第三幕）` 同一格式）。
        ["NINJA_CHEF_BOSS_ENCOUNTER.title"] = "蕾忍 · 厨忍（第三幕）",
        ["NINJA_CHEF_BOSS_ENCOUNTER.description"] = "蕾忍端着盘子，说这顿他请。",
        // ★ v0.2.1588（用户 2026-12-23）：死亡提示改成「{角色}被蕾忍做成了{食物}。」——
        //   和塔罗愚那套一个玩法：**角色 → 这道菜**（对应表在 `Patches.BossLossMessagePatches.FoodFor`）。
        //   被「狂宴 / 暗魂影术·黑字斩」斩杀时，尾巴再加一句「并被他端上了餐桌。」（`…loss_food_cooked`）。
        //   `{food}` 是运行期填进去的（`LocString.Add("food", …)`），所以只能由我们的补丁挑 key；
        //   这里保留旧的 `.loss` / `.loss_cooked` 当兜底（补丁万一没装上时仍显示一句人话）。
        ["NINJA_CHEF_BOSS_ENCOUNTER.loss"] = "{character}被[gold]蕾忍[/gold]用食物淹没。",
        ["NINJA_CHEF_BOSS_ENCOUNTER.loss_food"] =
            "{character}被[gold]蕾忍[/gold]做成了[gold]{food}[/gold]。",
        ["NINJA_CHEF_BOSS_ENCOUNTER.loss_food_cooked"] =
            "{character}被[gold]蕾忍[/gold]做成了[gold]{food}[/gold]，并被他端上了餐桌。",
        ["NINJA_CHEF_BOSS_ENCOUNTER.loss_cooked"] = "{character}竟成为了厨师长的食材。",
    };

    private static bool _applied;

    internal static void Apply(LocManager? mgr)
    {
        if (mgr == null) return;
        if (!NinjaTypes.Available) return;    // 没装蕾忍 ⇒ 这只 Boss 不存在，不用塞文案
        try
        {
            mgr.GetTable("monsters").MergeWith(MonsterEntries);
            mgr.GetTable("powers").MergeWith(PowerEntries);
            mgr.GetTable("encounters").MergeWith(EncounterEntries);
            if (!_applied)
            {
                _applied = true;
                Logger.Log("[CharBoss] 厨忍：本地化文本已注入（monsters/powers/encounters）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 厨忍：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
