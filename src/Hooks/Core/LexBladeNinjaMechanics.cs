using System;
using System.Collections.Generic;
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
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **刀忍的机制层**（native port 阶段 B-1，v0.2.1383）：
/// 作者 `BossTurnTick` / `PlayerAttackWatch` / `NoRetaliationTurnEnd` 里跟刀忍有关的那部分，
/// 加上我们之前在 `NinjaKela` / `NinjaMuCompat` 里为它写的那些规则，一起落在下面。
///
/// <list type="number">
///   <item><b>回合开始</b>（<see cref="LexBladeTurnPatch"/>，`CharBossMonster.PrepareTurn` 后缀）：
///         状态复位、特殊效果 Power、太痛苦了、恐惧模式额外遗物（手里剑 + 苦无）、
///         把「握握手 / 暗秽爬行 / 人民收米术」这几种牌在本回合升一次级、把冷却数字同步到 Power 上；</item>
///   <item><b>攻击牌记账</b>（<see cref="NinjaAttackWatchPatch"/>，`Hook.AfterCardPlayed` 后缀）：
///         真人玩家打出攻击牌就记一笔（「我们谁也别还手」与「蕾忍的支配」都要用）；</item>
///   <item><b>我们谁也别还手</b>（<see cref="LexBladeTurnEndPatch"/>，`Hook.AfterSideTurnEnd` 后缀）：
///         敌方回合结束时判定 —— 冷却中递减；不在冷却且玩家本回合没打过攻击牌 ⇒ 玩家 1 层无实体、
///         蕾忍 2 层无实体、进 3 回合冷却。</item>
/// </list>
///
/// 血量不在这里：走 `NinjaBossRules.HpFor`（涅奥口径 = 角色基础 68 + 涅奥的祝福 120 = 188）。
/// 蕾克拉也不在这里：`NinjaKela`（忍术扣费 / 藕盒开战 +2 / 回合返还 1 点 / 显示对齐 / 徽章）已经在管。
/// </summary>
internal static class LexBladeNinjaMechanics
{
    private static int _logs;

    internal static bool IsBlade(CharBossMonster? boss) => boss is NinjaBladeBoss;

    // ── ① 回合开始 ──────────────────────────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class LexBladeTurnPatch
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
        if (boss is not NinjaBladeBoss blade) return;
        var self = blade.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = blade.TurnNumber; } catch { turn = 0; }

        var state = NinjaStates.Of(blade);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            // 新的一场战斗
            state.Cooldown = 0;
            state.Turns = 0;
            state.PainApplied = false;
            state.SpecialPowerApplied = false;
            state.LastUpgradeTurn = -1;
            state.LastHp = -1;
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;
        state.Turns++;

        // 特殊效果 Power（我们自己的那颗，显示机制说明 + 冷却数字）
        if (!state.SpecialPowerApplied)
        {
            state.SpecialPowerApplied = true;
            NinjaShared.ApplyPower(typeof(Powers.NoRetaliationPower), self, 1m);
            NinjaShared.ApplyPower(typeof(Powers.KelaPower), self, 1m);
        }

        // 太痛苦了
        if (!state.PainApplied)
        {
            state.PainApplied = true;
            NinjaShared.ApplyPain(self);
        }

        // 恐惧模式的额外遗物：手里剑 + 苦无（作者写在附属的 BossTurnTick 里）
        if (turn <= 1 && NinjaShared.DreadActive)
        {
            var shadow = NinjaShared.ShadowOf(blade);
            NinjaShared.GiveRelic(shadow, NinjaTypes.Any("Shuriken"));
            NinjaShared.GiveRelic(shadow, NinjaTypes.Any("Kunai"));
        }

        // 握握手 / 暗秽爬行 / 人民收米术：每回合把这几种牌在手牌里升一次级（作者的口径）
        UpgradeScriptedHand(blade, turn, state);

        // 冷却数字同步到 Power 上（层数 = 剩余冷却）
        SetCooldown(blade, state.Cooldown);
    }

    /// <summary>把冷却回合数写到「我们谁也别还手」那颗 Power 的层数上（给玩家看的那个数字）。</summary>
    internal static void SetCooldown(CharBossMonster? boss, int turns)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null) return;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != nameof(Powers.NoRetaliationPower)) continue;
                p.SetAmount(Math.Max(0, turns), false);
                return;
            }
        }
        catch (Exception e) { Log("同步冷却数字失败: " + e.Message); }
    }

    private static void UpgradeScriptedHand(CharBossMonster boss, int turn, NinjaBossState state)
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
                if (!entry.Contains("SHAKE", StringComparison.OrdinalIgnoreCase)
                    && !entry.Contains("DARKNESS_CRAWL", StringComparison.OrdinalIgnoreCase)
                    && !entry.Contains("GET_PEOPLE", StringComparison.OrdinalIgnoreCase)
                    && !entry.Contains("PEOPLE_TAX", StringComparison.OrdinalIgnoreCase)) continue;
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

    // ── ①b 玩家回合开始 ⇒ 「本回合打过攻击牌」清零（v0.2.1536）────────────────
    /// <summary>
    /// 用户 2026-12-21：「刀忍的特殊效果怎么不触发了？」
    /// 根因不是判定没跑（实机 `刀忍：我们谁也别还手：玩家打过攻击牌，不触发` 每回合都在打），
    /// 而是旧判据 `lastTurn == turn || lastTurn == turn - 1` 的「上一回合也算」把**没打攻击牌的
    /// 那一回合**也判成「打过」（第 3 回合打过 ⇒ 第 4 回合只出格挡牌仍然不触发）。
    /// 现在：玩家回合一开始就把这个玩家的「本回合打过攻击牌」清零（`NinjaStates.ResetAttack`）。
    /// ⚠ `Hook.AfterPlayerTurnStart(ICombatState, PlayerChoiceContext, Player)` —— 已用本模组
    ///   `PlayerTurnStartTracePatch` 同一个签名核对过（它挂的就是这个方法）。
    /// </summary>
    [HarmonyPatch(typeof(Hook), "AfterPlayerTurnStart")]
    internal static class LexBladeTurnStartResetPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Player? player)
        {
            try
            {
                if (player == null) return;
                NinjaStates.ResetAttack(player);
            }
            catch { /* 纯记账，失败不影响战斗 */ }
        }
    }

    // ── ② 攻击牌记账 ────────────────────────────────────────────────────────
    /// <summary>
    /// 真人玩家打出**攻击牌**就记一笔（作者 `PlayerAttackWatch`）。判据三条：
    /// 出牌的是真人（`Creature.Monster == null` 且活着）、牌的主人是本人、`CardType.Attack`。
    /// </summary>
    [HarmonyPatch(typeof(Hook), "AfterCardPlayed")]
    internal static class NinjaAttackWatchPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CardPlay cardPlay)
        {
            try
            {
                if (cardPlay == null) return;
                var player = cardPlay.Player;
                if (player == null) return;
                var creature = player.Creature;
                if (creature == null || !creature.IsAlive || creature.Monster != null) return;
                var card = cardPlay.Card;
                if (card == null || card.Owner != player) return;
                if (card.Type != CardType.Attack) return;
                NinjaStates.NoteAttack(player);
                NinjaDominion.NotePlayerAttack(player, card);   // 恐惧模式的「蕾忍的支配」（1 层要排除岚刀一直切 ⇒ 把牌也传过去）
            }
            catch { /* 计数失败不影响战斗 */ }
        }
    }

    // ── ③ 我们谁也别还手（**玩家回合结束**时判定）──────────────────────────
    /// <summary>★ v0.2.1537（用户 2026-12-21：「很明显不对，触发时机错了」）：
    /// 文案是「**在你的回合结束时**，若你本回合没有打出过攻击牌…」，所以判定挂在
    /// `AfterSideTurnEnd(side == Player)`，不是在敌方回合结束时。
    ///
    /// 反编译实证（`IntangiblePower.AfterSideTurnEnd`）：**无实体只在 `side == Enemy` 那一侧回合结束时减 1 层**
    /// （对所有人都一样）。所以判定点一挪：
    ///   · 玩家 1 层无实体 → 覆盖接下来那一整个**敌方回合**（蕾忍打你每下只掉 1）→ 敌方回合结束正好减掉 ✓；
    ///   · 蕾忍 2 层无实体 → 覆盖你接下来的**两个回合**（你打每下只掉 1）✓。
    /// 以前挂敌方回合结束：玩家那 1 层无实体是盖在**自己的回合**上的（那个回合根本没人打你）⇒ 白给一层，
    /// 这也是用户看到「不对劲」的地方。
    /// ⚠ `Hook.AfterSideTurnEnd(ICombatState combatState, CombatSide side, IEnumerable&lt;Creature&gt; participants)`。
    /// </summary>
    [HarmonyPatch(typeof(Hook), "AfterSideTurnEnd")]
    internal static class LexBladeTurnEndPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ICombatState? combatState, CombatSide side)
        {
            try
            {
                if (side != CombatSide.Player || combatState == null) return;
                foreach (var c in combatState.Creatures)
                {
                    if (c?.Monster is NinjaBladeBoss blade && c.IsAlive) Judge(blade);
                }
            }
            catch (Exception e) { Log("「我们谁也别还手」结算失败: " + e.Message); }
        }
    }

    private static void Judge(NinjaBladeBoss boss)
    {
        try
        {
            var state = NinjaStates.Of(boss);
            if (state.Turns < 1) return;

            var locked = NinjaShared.LockedPlayerOf(boss);
            bool attacked = NinjaStates.ConsumeAttack(locked);

            // ★ v0.2.1538（用户 2026-12-21：「我测了，触发时间没问题，但冷却是不是长了一回合」）：
            //   以前是「冷却 > 0 就只递减、这一回合不再判」，于是
            //     触发(T1, cd=3) → T2 剩 2 → T3 剩 1 → **T4 剩 0 但依然不触发** → T5 才触发
            //   ⇒ 玩家看到图标都 0 了还白等一回合（冷却实际是 4 个回合的间隔）。
            //   现在**先递减、再判**：cd 3→2（T2 挡）、2→1（T3 挡）、1→0（T4 直接触发）
            //   ⇒ 触发间隔正好 3 回合（T1 / T4 / T7 …），与「冷却 3 回合」一致。
            if (state.Cooldown > 0) state.Cooldown--;

            if (state.Cooldown == 0 && !attacked)
            {
                state.Cooldown = 3;
                GiveIntangible(boss, locked);
            }
            else if (state.Cooldown > 0)
            {
                Log($"我们谁也别还手：冷却中（还剩 {state.Cooldown} 回合）");
            }
            else
            {
                Log($"我们谁也别还手：玩家本回合打过 {NinjaStates.AttackCountOf(locked)} 张攻击牌，不触发");
            }
            SetCooldown(boss, state.Cooldown);
        }
        catch (Exception e) { Log("「我们谁也别还手」判定异常: " + e.Message); }
    }

    /// <summary>触发：每名受它影响的真人玩家各 1 层无实体，蕾忍自己 2 层。</summary>
    private static void GiveIntangible(NinjaBladeBoss boss, Player? locked)
    {
        try
        {
            var ctx = new BlockingPlayerChoiceContext();
            var self = boss.Creature;
            int players = 0;
            var all = (boss as MonsterModel)?.CombatState?.Players;
            if (all != null)
            {
                foreach (var p in all)
                {
                    var c = p?.Creature;
                    if (c == null || !c.IsAlive) continue;
                    if (!NinjaShared.SpecialAppliesTo(boss, p)) continue;
                    NinjaShared.Fire(PowerCmd.Apply<IntangiblePower>(ctx, c, 1m, self, null, false));
                    players++;
                    // ★ v0.2.1741 诊断（用户 2026-12-30：「刀忍在左侧时…给予自己 1 层无实体而给予敌方 2 层」）：
                    //   先看清这一层到底落在谁身上（影子玩家 / 看客 / 对面斗士）。
                    Log($"我们谁也别还手·玩家分支：{WhoIs(c)} ← 1 层" +
                        $"（Player={p?.NetId} 是影子={ReferenceEquals(p, NinjaShared.ShadowOf(boss))} 是锁定={ReferenceEquals(p, locked)}）");
                }
            }
            if (self != null) NinjaShared.Fire(PowerCmd.Apply<IntangiblePower>(ctx, self, 2m, self, null, false));
            Log($"我们谁也别还手：触发（玩家 {players} 人各 1 层 / 蕾忍 2 层，锁定 {locked?.NetId.ToString() ?? "无"}），进入 3 回合冷却");
            DumpIntangible(boss, "触发后");
        }
        catch (Exception e) { Log("「我们谁也别还手」触发失败: " + e.Message); }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 160) return;
            Logger.Log("[CharBoss] 刀忍：" + message);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>诊断用（v0.2.1741）：一只生物的描述（名字 / 阵营 / 是不是怪 / NetId）。</summary>
    private static string WhoIs(Creature? c)
    {
        try
        {
            if (c == null) return "（空）";
            string side = "?";
            try { side = c.Side.ToString(); } catch { /* 忽略 */ }
            return $"{c.Name}（side={side} 怪={(c.Monster != null)} NetId={c.CombatId}）";
        }
        catch { return "?"; }
    }

    /// <summary>诊断用（v0.2.1741）：把全场每只生物身上的「无实体」层数打一遍。</summary>
    private static void DumpIntangible(CharBossMonster? boss, string tag)
    {
        try
        {
            var me = boss?.Creature;
            var combat = me?.CombatState;
            if (combat == null) return;
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                int amt = 0;
                try { amt = (int)Math.Round((double)c.GetPowerAmount<IntangiblePower>()); } catch { amt = 0; }
                if (sb.Length > 0) sb.Append(" ｜ ");
                sb.Append($"{WhoIs(c)} 无实体={amt}");
                if (++n >= 12) break;
            }
            Log($"我们谁也别还手·{tag}全场无实体：{sb}");
        }
        catch { /* 纯诊断 */ }
    }
}

/// <summary>
/// 刀忍（以及后续三只蕾忍）的**本地化注入**：我们自己的 Boss 类名带 `LEX_` 前缀 ⇒ 模型 id 变了，
/// 文案也得跟着我们自己的 id 走（附属那套 `NINJA_BLADE_BOSS.*` 是它自己的）。
/// 幂等；由 `LocTableOverrideApplyPatch` 在每次「本地化表建好」之后调。
/// </summary>
internal static class LexNinjaLoc
{
    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_BLADE_BOSS.name"] = "蕾忍",
        ["NINJA_BLADE_BOSS.special"] =
            "我们谁也别还手：在你的回合结束时，若你本回合没有打出过攻击牌，你获得 1 层无实体，蕾忍获得 2 层无实体。冷却 3 回合。",
    };

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["NO_RETALIATION_POWER.title"] = "我们谁也别还手",
        ["NO_RETALIATION_POWER.name"] = "我们谁也别还手",
        ["NO_RETALIATION_POWER.description"] =
            "在你的回合结束时，若你本回合没有打出过攻击牌，你获得 1 层无实体，蕾忍获得 2 层无实体。冷却 3 回合。",
        ["KELA_POWER.title"] = "蕾克拉",
        ["KELA_POWER.name"] = "蕾克拉",
        ["KELA_POWER.description"] = "蕾忍当前持有的蕾克拉。蕾克拉跨回合保留，蕾忍打出需要蕾克拉的牌时从这里扣。",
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
                Logger.Log("[CharBoss] 刀忍：本地化文本已注入（monsters/powers）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 刀忍：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
