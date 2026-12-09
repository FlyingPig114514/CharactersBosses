using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Core;

/// <summary>
/// **竞技场里「角色 Boss 的塞牌」改成塞给敌方**（用户 2026-12-09：
/// 「让角色 boss 的塞牌会给敌方塞」，并选定口径「**一律折算成标记**，对面就算也是角色 Boss 也不进他的牌堆」）。
///
/// ==================== 为什么 ====================
/// 斗兽场里那位真人玩家是**看客**（斗兽场把那笔伤害/牌都结算成 0），而我们的 Boss 往「玩家」手里塞的
/// 状态牌/诅咒牌，塞过去等于扔进黑洞：既不污染对手，也没有任何反馈。
///
/// 用户上一轮让我去看斗兽场自己怎么处理塞牌（反编译 `mvm.dll`），它那套是：
/// `AddGeneratedCardToCombat` 前缀把牌**拦下来**，记成「挂在某只生物身上的标记」（每只上限 8 张），
/// 到**敌方回合结束**再逐张折算成小效果（伤口→1 易伤、剧毒→5 伤、感染→3 伤、引诱→6 伤无视格挡、
/// 燃烧→4 伤打全体…）。本文件照这个思路做，但**只用于竞技场**、只用于**我们角色 Boss 塞出去的牌**。
///
/// ==================== 落点 ====================
/// 标记挂在 `ArenaCompat.OpponentOf(塞牌的那只 Boss)` 身上 = 同场**另一只怪**（竞技场里就是"敌方"）。
/// 到 `CombatManager.EndEnemyTurn` 之后（见 `Patches/ArenaShoveConvertPatch`）按下面的表折算：
///
/// | 被塞的牌 | 折算 |
/// |---|---|
/// | `WOUND` 伤口 | +1 层易伤 |
/// | `BURN` 燃烧 | 4 点伤害 |
/// | `TOXIC` 剧毒 | 5 点伤害 |
/// | `INFECTION` 感染 | 3 点伤害 |
/// | `BECKON` 引诱 | 6 点伤害（**无视格挡**） |
/// | `SLIMED` 黏液 | 0 伤害（原版是"受伤时回血"，这里只当普通塞牌清掉） |
/// | `DAZED` 眩晕 | 2 点伤害（原版是"当回合 −2 力量、回合结束归还"，此处折算成伤害） |
/// | 其它（含我们自己的自定义状态牌） | 3 点伤害 |
///
/// 伤害一律 `ValueProp.Unpowered`（**不吃力量/易伤加成，但可被格挡**）—— 和斗兽场一致：
/// 它是"延迟的小惩罚"，不该被对面的成长放大。
///
/// ⚠ 只在 `ArenaCompat.NoRealPlayers` 为真时工作；正常对局（塞给真人玩家）一个字都不改。
/// </summary>
internal static class ArenaShove
{
    /// <summary>每只怪最多挂几张（照抄斗兽场的 8 张上限，防滚雪球）。</summary>
    internal const int MaxMarksPerEnemy = 8;

    /// <summary>敌方 CombatId → 被塞的牌（只要名字，原版卡实例不进任何牌堆）。</summary>
    private static readonly Dictionary<uint, List<string>> Marks = new();

    private static int _logs;

    /// <summary>现在是不是竞技场（竞技场以外整个机制不工作）。</summary>
    internal static bool Active
    {
        get
        {
            try { return ArenaCompat.NoRealPlayers; } catch { return false; }
        }
    }

    /// <summary>把一张「本该塞给玩家」的牌记成 <paramref name="enemy"/> 身上的标记。</summary>
    internal static void Add(Creature? enemy, string? cardEntry)
    {
        try
        {
            if (enemy == null || string.IsNullOrEmpty(cardEntry)) return;
            if (!enemy.IsAlive || enemy.IsDead) return;

            uint id = enemy.CombatId ?? 0u;
            if (!Marks.TryGetValue(id, out var list)) { list = new List<string>(); Marks[id] = list; }
            if (list.Count >= MaxMarksPerEnemy)
            {
                if (_logs++ < 20)
                    Logger.Log($"[CharBoss] 竞技场塞牌：{enemy.Name} 身上已经有 {list.Count} 张标记（上限 {MaxMarksPerEnemy}）⇒ " +
                               $"这一张 {cardEntry} 丢掉");
                return;
            }
            list.Add(cardEntry!);
            if (_logs++ < 30)
                Logger.Log($"[CharBoss] 竞技场塞牌：{cardEntry} → 记成 {enemy.Name} 身上的标记" +
                           $"（现在 {list.Count} 张；看客玩家不收牌，折算见回合结束）");
        }
        catch (Exception e)
        {
            if (_logs++ < 20) Logger.Log("[CharBoss] 竞技场塞牌记录失败（忽略）: " + e.Message);
        }
    }

    /// <summary>这只怪身上现在有几张标记（诊断用）。</summary>
    internal static int CountOf(Creature? enemy)
    {
        try
        {
            if (enemy == null) return 0;
            return Marks.TryGetValue(enemy.CombatId ?? 0u, out var list) ? list.Count : 0;
        }
        catch { return 0; }
    }

    /// <summary>换战斗/离开竞技场时清空。</summary>
    internal static void Clear()
    {
        try { Marks.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// 敌方回合结束之后：把所有标记折算成对那只怪的小惩罚，然后清掉。
    /// 同一只怪的多张标记会**合并结算**（可格挡伤害求和、无视格挡伤害求和、易伤求和），
    /// 这样每次回合结束最多两条伤害 + 一条易伤，不会刷屏。
    /// </summary>
    internal static async Task ConvertAllAsync()
    {
        if (Marks.Count == 0) return;
        if (!Active) { Clear(); return; }

        var ctx = new ThrowingPlayerChoiceContext();
        foreach (var id in new List<uint>(Marks.Keys))
        {
            if (!Marks.TryGetValue(id, out var list) || list == null || list.Count == 0)
            {
                Marks.Remove(id);
                continue;
            }
            Marks.Remove(id);

            Creature? enemy = null;
            try { enemy = FindCreature(id); } catch { enemy = null; }
            if (enemy == null || !enemy.IsAlive || enemy.IsDead)
            {
                Logger.Log($"[CharBoss] 竞技场塞牌：{id} 已经不在了 ⇒ 丢弃 {list.Count} 张标记（{string.Join(",", list)}）");
                continue;
            }

            int blockable = 0, unblockable = 0, vulnerable = 0;
            foreach (var entry in list)
            {
                var e = EffectOf(entry);
                if (e.Unblockable) unblockable += e.Damage;
                else blockable += e.Damage;
                vulnerable += e.Vulnerable;
            }

            string before = $"{enemy.CurrentHp}";
            try
            {
                if (blockable > 0)
                {
                    await CreatureCmd.Damage(ctx, enemy, blockable, ValueProp.Unpowered, (Creature?)null);
                }
                if (unblockable > 0)
                {
                    await CreatureCmd.Damage(ctx, enemy, unblockable,
                        ValueProp.Unpowered | ValueProp.Unblockable, (Creature?)null);
                }
                if (vulnerable > 0 && enemy.IsAlive && !enemy.IsDead)
                {
                    await PowerCmd.Apply<VulnerablePower>(ctx, enemy, vulnerable, null, null, false);
                }
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 竞技场塞牌折算失败（忽略）: " + e.Message);
            }

            Logger.Log($"[CharBoss] 竞技场塞牌折算：{enemy.Name} 吃了 " +
                       $"{blockable} 点（可格挡）+ {unblockable} 点（无视格挡）伤害、" +
                       $"{vulnerable} 层易伤 —— 来自 {list.Count} 张标记 [{string.Join(",", list)}]" +
                       $"（HP {before} → {enemy.CurrentHp}）");
        }
    }

    /// <summary>按 CombatId 找场上的那只怪（竞技场里两只都在 `CombatState.Creatures` 里）。</summary>
    private static Creature? FindCreature(uint combatId)
    {
        try
        {
            var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (state == null) return null;
            foreach (var c in state.Creatures)
            {
                if (c != null && (c.CombatId ?? 0u) == combatId) return c;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private readonly struct Effect
    {
        internal Effect(int damage, bool unblockable, int vulnerable)
        {
            Damage = damage;
            Unblockable = unblockable;
            Vulnerable = vulnerable;
        }
        internal int Damage { get; }
        internal bool Unblockable { get; }
        internal int Vulnerable { get; }
    }

    /// <summary>折算表（数值照抄斗兽场，见类注释里那张表）。</summary>
    private static Effect EffectOf(string? entry) => entry switch
    {
        "WOUND"     => new Effect(0, false, 1),   // 易伤 +1
        "BURN"      => new Effect(4, false, 0),
        "TOXIC"     => new Effect(5, false, 0),
        "INFECTION" => new Effect(3, false, 0),
        "BECKON"    => new Effect(6, true, 0),    // 无视格挡
        "SLIMED"    => new Effect(0, false, 0),
        "DAZED"     => new Effect(2, false, 0),   // 原版是临时 −2 力量，这里折算成 2 点伤害
        _           => new Effect(3, false, 0),   // 其它牌（含我们自己的自定义状态牌）
    };
}
