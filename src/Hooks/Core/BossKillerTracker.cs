using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 「这个玩家是被**哪一只** Boss 打死的」——多人同场两只 Boss 时，死亡提示要报**凶手**，
/// 而不是这一场的主 Boss（用户 2026-10-23）。
///
/// 数据来源：原版 <c>Hook.AfterDamageGiven(ctx, combatState, dealer, results, props, target, cardSource)</c>
/// 是**每一次伤害结算后**的钩子，把 (受伤的玩家 → 出手的那只 Boss) 记下来即可
/// （挂载见 <c>Patches/BossLossMessagePatches.cs</c>）。
///
/// 「出手方」有三种可能，都要认：
///   1. 她本人（`dealer.Monster is CharBossMonster`）—— 奥斯提/遗物这类直接伤害；
///   2. 她的随从（奥斯提、佩尔的士兵）—— 看 `PetOwner` / `Player`；
///   3. 她的**影子玩家**替她出牌（卡牌攻击的 dealer 是影子 Player 的生物）——
///      反查「哪个 Boss 的 `Shadow` 是这位玩家」。
/// `cardSource` 再兜一次底（中毒/持续伤害这类 dealer 可能是 null，但牌还在）。
///
/// 每场战斗一张新表（换战斗时清空）。
/// </summary>
public static class BossKillerTracker
{
    private static readonly Dictionary<Creature, CharBossMonster> LastKiller = new();

    /// <summary>
    /// ★ v0.2.1008（用户 2026-11-29）：「涂毒猎用『狩猎』杀死玩家时，死亡提示改成
    /// `{character} 成为了静默猎手卡组中一张新的稀有牌。`」
    /// ⇒ 除了凶手，还要记下**最后那次伤害是哪张牌打出来的**（`cardSource`）。
    ///   死亡是由最后一次伤害造成的，所以「最后一张牌」就是凶器；拿不到牌（中毒/持续伤害这类
    ///   `cardSource == null`）就写 null ⇒ 死亡提示保持原本那句（不算被狩猎杀死，符合口径）。
    /// </summary>
    private static readonly Dictionary<Creature, string?> LastKillerCard = new();

    /// <summary>
    /// 同一件事的**类型名**版（★ v0.2.1381，厨忍的败北彩蛋用）。
    ///
    /// 为什么另存一份：`Id.Entry` 是各模组自己起的（比如黑字斩是 `LEX_NINJA2_CARD_DARK_SOUL_CUT`），
    /// 而**原版牌**（狂宴 = `MegaCrit.Sts2.Core.Models.Cards.Feed`）的 entry 我们不想硬编码两套；
    /// 类型名 `Feed` / `DarkSoulCut` 两边都唯一、一眼能认，判断写成白名单最省事。
    /// </summary>
    private static readonly Dictionary<Creature, string?> LastKillerCardType = new();

    private static object? _combatKey;

    /// <summary>记录凶手那一场战斗的**遭遇 id**（原版 `<encounter>.loss` 的键）。</summary>
    private static string? _combatEncounterEntry;

    /// <summary>记录凶手那一场战斗所属的**这一局**（换局后旧记录一律不算）。</summary>
    private static MegaCrit.Sts2.Core.Runs.IRunState? _combatRun;

    /// <summary>「不是死亡那一场」的提示只各打一行日志（诊断用，防刷屏）。</summary>
    private static readonly HashSet<string> _skipLogged = new(StringComparer.Ordinal);

    /// <summary>记一笔「谁打了他」。只在确实能认出是哪只 Boss 时才写。</summary>
    internal static void Note(Creature? dealer, Creature? target, CardModel? cardSource)
    {
        try
        {
            if (target == null) return;
            if (target.Player == null) return;            // 只关心玩家被打（影子玩家也会进来，靠下面 BossOf 过滤）

            object? key = null;
            try { key = target.CombatState; } catch { /* 忽略 */ }
            if (key != null && !ReferenceEquals(key, _combatKey))
            {
                _combatKey = key;
                LastKiller.Clear();
                LastKillerCard.Clear();
                LastKillerCardType.Clear();

                // ★ v0.2.788：顺手记下这一场战斗的「遭遇」与「这一局」——
                //   死亡提示只允许在**这一场**用凶手改写（见 IsDeathCombat）。
                try
                {
                    _combatEncounterEntry = target.CombatState?.Encounter?.Id.Entry;
                    _combatRun = target.CombatState?.RunState;
                }
                catch { _combatEncounterEntry = null; _combatRun = null; }
            }

            var boss = BossOf(dealer) ?? BossOf(cardSource?.Owner?.Creature);
            if (boss == null) return;
            if (ReferenceEquals(boss.Shadow, target.Player)) return;   // 影子玩家自己掉血不算

            LastKiller[target] = boss;

            // 顺手记下「这一刀是哪张牌打出来的」（见 LastKillerCard 的注释）
            try
            {
                string? entry = null;
                try { entry = cardSource?.Id?.Entry; } catch { entry = null; }
                LastKillerCard[target] = entry;
                // 类型名版：跨模组的牌（黑字斩）与原版牌（狂宴 = Feed）都能一眼认出来
                string? typeName = null;
                try { typeName = cardSource?.GetType().Name; } catch { typeName = null; }
                LastKillerCardType[target] = typeName;
            }
            catch { /* 绝不影响战斗 */ }
        }
        catch { /* 绝不影响战斗 */ }
    }

    /// <summary>
    /// 这个角色**最后是被哪张牌打死的**（拿不到就 null）。
    /// 键与 <see cref="KillerOf"/> 同一套「先找已经不在世的、角色对得上的玩家生物，再退回任意一条记录」。
    /// </summary>
    internal static string? KillerCardOf(CharacterModel? character)
    {
        if (character == null) return null;
        try
        {
            string? fallback = null;
            bool fallbackSet = false;
            foreach (var pair in LastKiller)
            {
                var victim = pair.Key;
                if (victim == null || pair.Value == null) continue;
                if (!SameCharacter(victim.Player, character)) continue;
                bool has = LastKillerCard.TryGetValue(victim, out var card);
                if (!victim.IsAlive) return has ? card : null;
                if (!fallbackSet) { fallback = has ? card : null; fallbackSet = true; }
            }
            return fallback;
        }
        catch { return null; }
    }

    /// <summary>同 <see cref="KillerCardOf"/>，但返回的是那张牌**类型名**（`Feed` / `DarkSoulCut` 这类）。</summary>
    internal static string? KillerCardTypeOf(CharacterModel? character)
    {
        if (character == null) return null;
        try
        {
            string? fallback = null;
            bool fallbackSet = false;
            foreach (var pair in LastKiller)
            {
                var victim = pair.Key;
                if (victim == null || pair.Value == null) continue;
                if (!SameCharacter(victim.Player, character)) continue;
                bool has = LastKillerCardType.TryGetValue(victim, out var typeName);
                if (!victim.IsAlive) return has ? typeName : null;
                if (!fallbackSet) { fallback = has ? typeName : null; fallbackSet = true; }
            }
            return fallback;
        }
        catch { return null; }
    }

    /// <summary>
    /// **当前战斗的身份**（换一场战斗就换一个对象）。
    /// 用途：死亡提示彩蛋那种「一次死亡只掷一次骰子」的场景拿它做键 —— 同一个 token 内结果稳定，
    /// 结算界面与历史界面看到的是同一句（见 <c>Patches/BossLossMessagePatches.BossLossEggPatch</c>）。
    /// </summary>
    internal static object? CombatToken => _combatKey;

    /// <summary>
    /// **这条死亡提示对应的就是「记录凶手的那一场战斗」吗？**
    ///
    /// ★ v0.2.788（用户 2026-11-19：「这不同的几局怎么都显示灵魂被亡灵契约师收走了（只有最后一局是死于灵魂骨的）」）
    ///   日志实证（同一秒里几十行）：
    ///   <code>
    ///   死亡提示按凶手显示：NECROBINDER_SOUL_BOSS_ENCOUNTER（本场遭遇是 SILENT_SNECKO_BOSS_ENCOUNTER）
    ///   死亡提示按凶手显示：NECROBINDER_SOUL_BOSS_ENCOUNTER（本场遭遇是 SPINY_TOAD_NORMAL）
    ///   </code>
    ///   根因：**结算/历史界面会为「本局每一场战斗」各问一次 `GetLossMessageFor`**，而我们的补丁
    ///   不区分「这一格是哪一场」——拿到的永远是 tracker 里**上一场（甚至是上一局）**记下的凶手
    ///   ⇒ 历史里每一格都被改写成同一句「灵魂被亡灵契约师收走了」。
    ///   现在两条判据都满足才改：**遭遇 id 与记录那一场相同** 且 **还是同一局**；
    ///   不满足就保持原版（原版本来就按每一格自己的遭遇取 `<Id>.loss`，是对的）。
    /// </summary>
    internal static bool IsDeathCombat(ModelId? encounterId)
    {
        try
        {
            string? entry = encounterId?.Entry;
            if (string.IsNullOrEmpty(entry)) return false;
            if (string.IsNullOrEmpty(_combatEncounterEntry)) return false;

            bool sameEncounter = string.Equals(entry, _combatEncounterEntry, StringComparison.Ordinal);
            if (!sameEncounter)
            {
                if (_skipLogged.Add(entry!))
                    Logger.Log($"[CharBoss] 死亡提示：{entry} 不是记录凶手的那一场" +
                               $"（那一场是 {_combatEncounterEntry}）⇒ 保持原版提示");
                return false;
            }

            // 同一局？（换局之后旧记录一律不算，否则上一局打死的 Boss 会一直冒充这一局的凶手）
            var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (run == null) return false;
            return ReferenceEquals(run, _combatRun);
        }
        catch { return false; }
    }

    /// <summary>
    /// 这个角色是被谁打死的（认不出来就返回 null = 保持原版提示）。
    /// 先找「已经不在世的、角色对得上的玩家生物」，再退回「角色对得上的任意一条记录」。
    /// </summary>
    public static CharBossMonster? KillerOf(CharacterModel? character)
    {
        if (character == null) return null;
        try
        {
            CharBossMonster? fallback = null;
            foreach (var pair in LastKiller)
            {
                var victim = pair.Key;
                if (victim == null || pair.Value == null) continue;
                if (!SameCharacter(victim.Player, character)) continue;
                if (!victim.IsAlive) return pair.Value;
                fallback ??= pair.Value;
            }
            return fallback;
        }
        catch { return null; }
    }

    private static bool SameCharacter(Player? player, CharacterModel character)
    {
        try
        {
            if (player?.Character == null) return false;
            if (ReferenceEquals(player.Character, character)) return true;
            return player.Character.Id == character.Id;
        }
        catch { return false; }
    }

    /// <summary>「这个出手方属于哪只 Boss」——她自己 / 她的随从 / 她的影子玩家。</summary>
    public static CharBossMonster? BossOf(Creature? creature)
    {
        try
        {
            if (creature == null) return null;

            if (creature.Monster is CharBossMonster direct) return direct;

            // 她的随从（奥斯提、佩尔的士兵）：PetOwner 最权威，取不到再看 Player
            var owner = creature.PetOwner ?? creature.Player;
            if (owner?.Creature?.Monster is CharBossMonster viaOwner) return viaOwner;

            // 她的影子玩家替她出牌：反查谁 Shadow 是这位玩家
            if (creature.Player != null) return BossOwningShadow(creature.Player);
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static CharBossMonster? BossOwningShadow(Player shadow)
    {
        try
        {
            var combat = shadow.Creature?.CombatState;
            if (combat == null) return null;

            foreach (var list in new[] { combat.Enemies, combat.Allies })
            {
                if (list == null) continue;
                foreach (var creature in list)
                {
                    if (creature?.Monster is CharBossMonster boss && ReferenceEquals(boss.Shadow, shadow))
                        return boss;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
