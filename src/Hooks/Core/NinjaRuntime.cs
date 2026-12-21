using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 一只蕾忍 Boss 的运行时状态（每场战斗一份，第 1 回合清空）。
///
/// 对应作者 `CharBossesNinja.NinjaBossState`（native port 的一部分）：我们把 5 只蕾忍逐个搬进本模组之后，
/// 这套账本也归我们了。字段按「谁用得上」逐个搬，注释里写清各自的用途。
/// </summary>
internal sealed class NinjaBossState
{
    // 刀忍「我们谁也别还手」的冷却（挂在 `NoRetaliationPower.Amount` 上一起显示）
    internal int Cooldown;

    internal int TurnSeen = -1;
    internal int Turns;

    internal bool PainApplied;
    internal bool SpecialPowerApplied;
    internal int LastUpgradeTurn = -1;

    internal int LastHp = -1;

    // 嘉豪（v0.2.1384）：佛和神呐固定给食物的计数（同一回合第几张 / 手牌里已有的食物数）
    internal int GodTurn = -1;
    internal int GodPlays;
    internal int FoodSeen;

    // 手忍（v0.2.1385）：「得到所有手」——已打出的手系忍术张数 / 累计伤害与灾厄 / 被拿走的牌与其原主
    internal int LastDoom = -1;
    internal int HandPlayed;
    internal int PayCounter;
    internal readonly List<CardModel> Stolen = new();
    internal readonly List<Player> StolenOwners = new();
}

/// <summary>
/// **蕾忍系的公共账本**：每只 Boss 的状态、真人玩家 / 锁定玩家、攻击牌计数、施放 Power。
///
/// 攻击牌计数是「我们谁也别还手」和「蕾忍的支配」都要用的：玩家每打出一张**攻击牌**记一笔
/// （按回合号分桶），`ConsumeAttack` 判断「这个回合他打过攻击牌没有」。
/// </summary>
internal static class NinjaStates
{
    private static readonly Dictionary<CharBossMonster, NinjaBossState> Map = new();

    private static readonly Dictionary<Player, int> AtkTurnOf = new();
    private static readonly Dictionary<Player, int> AtkCountOf = new();

    /// <summary>
    /// ★ v0.2.1536（用户 2026-12-21：「刀忍的特殊效果怎么不触发了？」）：
    /// **「该玩家在这一整个玩家回合里打过攻击牌没有」** —— 由 `Hook.AfterPlayerTurnStart` 清空、
    /// 由 `NoteAttack` 置位。判据只看这一个集合，**不再做回合号算术**（见 <see cref="ConsumeAttack"/>）。
    /// </summary>
    private static readonly HashSet<Player> AttackedThisTurn = new();

    /// <summary>玩家回合开始 ⇒ 这个玩家的「本回合打过攻击牌」清零（`LexBladeTurnStartResetPatch` 调）。</summary>
    internal static void ResetAttack(Player? player)
    {
        if (player == null) return;
        try
        {
            lock (AtkCountOf)
            {
                AttackedThisTurn.Remove(player);
                AtkCountOf[player] = 0;
                AtkTurnOf[player] = -999;
            }
        }
        catch { /* 忽略 */ }
    }

    internal static NinjaBossState Of(CharBossMonster boss)
    {
        lock (Map)
        {
            if (!Map.TryGetValue(boss, out var state))
            {
                state = new NinjaBossState();
                Map[boss] = state;
            }
            return state;
        }
    }

    /// <summary>玩家这一回合打出的攻击牌张数（读不到回合号按 -1）。</summary>
    internal static int AttackCountOf(Player? player)
    {
        if (player == null) return 0;
        lock (AtkCountOf)
        {
            return AtkCountOf.TryGetValue(player, out var n) ? n : 0;
        }
    }

    private static int TurnOf(Player player)
    {
        try { return player.PlayerCombatState?.TurnNumber ?? -1; }
        catch { return -1; }
    }

    /// <summary>记一笔「这个玩家打出了一张攻击牌」。</summary>
    internal static void NoteAttack(Player? player)
    {
        if (player == null) return;
        try
        {
            int turn = TurnOf(player);
            lock (AtkCountOf)
            {
                AttackedThisTurn.Add(player);        // ★ 判据只看它（见 ConsumeAttack）
                AtkTurnOf.TryGetValue(player, out var lastTurn);
                AtkCountOf.TryGetValue(player, out var count);
                int now = lastTurn != turn ? 1 : count + 1;
                AtkTurnOf[player] = turn;
                AtkCountOf[player] = now;
            }
        }
        catch { /* 计数失败不影响战斗 */ }
    }

    /// <summary>
    /// 「这个玩家的**本回合**打过攻击牌吗」—— 返回 true = 打过（「我们谁也别还手」就不触发）。
    ///
    /// ★★ v0.2.1536 修正（用户 2026-12-21：「刀忍的特殊效果怎么不触发了？」）：
    ///   以前是 `count > 0 && (lastTurn == turn || lastTurn == turn - 1)` —— **那个「上一回合也算」的
    ///   宽容把每个攻击回合的下一回合也毒掉了**（实机铁证：第 3 回合玩家打过攻击牌、第 4 回合只出了
    ///   3 张格挡牌（日志 `效果追踪 BLK Silent +1` ×3、boss 只掉 1 点），21:58:12 的判定仍然说
    ///   「玩家打过攻击牌，不触发」）。
    ///   现在判据改成**一个集合**：玩家回合开始（`Hook.AfterPlayerTurnStart` → `ResetAttack`）清空，
    ///   打出攻击牌（`NoteAttack`）置位 ⇒ 不做任何回合号算术，**不可能差一**。
    /// </summary>
    internal static bool ConsumeAttack(Player? player)
    {
        if (player == null) return false;
        try
        {
            lock (AtkCountOf)
            {
                return AttackedThisTurn.Contains(player);
            }
        }
        catch { return false; }
    }
}

/// <summary>蕾忍系的小工具（真人玩家 / 锁定玩家 / 手牌 / 施放 Power / 挂遗物）。</summary>
internal static class NinjaShared
{
    internal static Player? ShadowOf(CharBossMonster? boss)
    {
        try { return boss?.Shadow; } catch { return null; }
    }

    /// <summary>这只 Boss 锁定的真人玩家（多人时其他人不受它的特殊效果影响）。</summary>
    internal static Player? LockedPlayerOf(CharBossMonster boss)
    {
        try
        {
            var locked = BossLockOn.TargetFor(boss);
            if (IsHuman(locked)) return locked;
        }
        catch { /* 忽略 */ }
        try
        {
            foreach (var p in RealPlayersOf(boss)) return p;
        }
        catch { /* 忽略 */ }
        return null;
    }

    internal static bool IsHuman(Player? player)
    {
        try
        {
            var c = player?.Creature;
            return c != null && c.IsAlive && c.Monster == null;
        }
        catch { return false; }
    }

    internal static List<Player> RealPlayersOf(CharBossMonster boss)
    {
        var list = new List<Player>();
        try
        {
            var players = (boss as MonsterModel)?.CombatState?.Players;
            if (players == null) return list;
            foreach (var p in players)
            {
                var c = p?.Creature;
                if (c != null && c.Monster == null) list.Add(p);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>这只 Boss 的特殊效果对这名玩家生不生效（多人时只有被锁定的那位；同 <see cref="BossLockOn"/>）。</summary>
    internal static bool SpecialAppliesTo(CharBossMonster boss, Player? player)
    {
        try
        {
            if (BossLockOn.SpecialEffectAppliesTo(boss, player)) return true;
        }
        catch { /* 忽略 */ }
        return player != null;
    }

    internal static string EntryOf(CardModel? card)
    {
        try { return card?.Id?.Entry ?? string.Empty; }
        catch { return string.Empty; }
    }

    internal static IReadOnlyList<CardModel>? HandOf(CharBossMonster? boss)
    {
        try { return boss?.Shadow?.PlayerCombatState?.Hand?.Cards; }
        catch { return null; }
    }

    /// <summary>
    /// ★★ v0.2.1524（用户 2026-12-20：「让玩家身上的**多人组队**、夹击、多层的压倒能正确影响 boss 的伤害预览」）：
    /// 玩家身上挂着「多人组队」（`TagTeamPower`）⇒ **她的下一张攻击牌会多打 Amount 次**。
    /// 反编译 `TagTeamPower.ModifyCardPlayCount`：
    /// <code>
    /// if (card.Type != Attack) return playCount;
    /// if (card.Owner.Creature == Applier) return playCount;              // 施加者自己的牌不算
    /// if (card.TargetType == AnyEnemy &amp;&amp; target != Owner) return playCount;
    /// if ((uint)(TargetType - 2) > 1u) return playCount;                 // 只认 AnyEnemy(2) / AllEnemies(3)
    /// return playCount + Amount;                                        // 之后 `AfterModifyingCardPlayCount` 立刻 Remove
    /// </code>
    /// 我们施加时 Applier = 被挂的那个玩家自己 ⇒ 她的牌全都符合条件（她不是 Applier）⇒ 打两遍。
    /// 返回玩家侧那些层的**合计**（没有就 0）。
    /// </summary>
    internal static int TagTeamExtra(CharBossMonster? boss)
    {
        try
        {
            var me = boss?.Creature;
            var combat = me?.CombatState;
            if (me == null || combat == null) return 0;
            int total = 0;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                if (ReferenceEquals(c, me) || c.Side == me.Side) continue;
                foreach (var p in c.Powers)
                {
                    if (p == null) continue;
                    if (p.GetType().Name != "TagTeamPower") continue;
                    total += Math.Max(0, (int)Math.Round((double)p.Amount));
                }
            }
            return total;
        }
        catch { return 0; }
    }

    /// <summary>施放任意 Power 子类型（蕾忍的 Power 基类不在本程序集里，泛型约束过不去 ⇒ 运行期闭合）。</summary>
    internal static void ApplyPower(Type? powerType, Creature? target, decimal amount)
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
            Logger.Log($"[CharBoss] 蕾忍：找不到可用的 PowerCmd.Apply 重载（{powerType.Name}）");
        }
        catch (Exception e) { Logger.Log($"[CharBoss] 蕾忍：施放 {powerType.Name} 失败: {e.InnerException?.Message ?? e.Message}"); }
    }

    internal static void Fire(object? maybeTask)
    {
        if (maybeTask is Task t)
        {
            _ = t.ContinueWith(x => Logger.Log("[CharBoss] 蕾忍：异步命令异常: " + x.Exception?.GetBaseException()?.Message),
                               TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    /// <summary>「太痛苦了」：挂在蕾忍身上的 `LexNinja2…Powers.Pain`（每只蕾忍各一次）。</summary>
    internal static void ApplyPain(Creature? creature)
    {
        try
        {
            if (creature == null) return;
            var pain = NinjaTypes.T("Pain");
            if (pain == null) { NinjaTypes.NoteMissing("Power Pain（太痛苦了）"); return; }
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == "Pain") return;
            }
            ApplyPower(pain, creature, 1m);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>恐惧模式（`DreadMode`）—— 只有 0.113 构建里才有这个模式。</summary>
    internal static bool DreadActive
    {
        get
        {
            try { return DreadMode.IsActive; }
            catch { return false; }
        }
    }

    /// <summary>给影子玩家挂一件遗物（恐惧模式的额外遗物用；已经有了就不动）。</summary>
    internal static void GiveRelic(Player? shadow, Type? relicType)
    {
        try
        {
            if (shadow == null || relicType == null) return;
            var id = ModelDb.GetId(relicType);
            if (id == null) return;
            if (shadow.GetRelicById(id) != null) return;
            var canonical = ModelDb.GetById<RelicModel>(id);
            if (canonical == null) return;
            int index = shadow.Relics?.Count ?? 0;
            shadow.AddRelicInternal(canonical.ToMutable(), index, true);
            try { shadow.ActivateHooks(); } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] 蕾忍 · 恐惧模式：挂上遗物 {relicType.Name}");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 蕾忍：挂遗物失败: " + e.Message); }
    }
}
