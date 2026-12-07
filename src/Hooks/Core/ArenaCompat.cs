using System;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗兽场（`mvm` / Colosseum）怪物互殴模式**的判定。
///
/// 用户 2026-12-07 要求：「AB 都做，但 B 不简化意图，不用原版模式，仍使用卡牌意图，
/// 与平时玩家在战斗中遇到的应该完全相同，不应该有删减。不要影响正常模式」。
///
/// == 现场（日志实证，2026-12-07 16:41–16:43 那局 红蓝观 vs 塔罗愚）==
/// <code>
/// PLAY WATCHER_RUSHDOWN … self=WatcherRushdownBoss(side=Enemy) -> 红蓝观(side=Enemy)
/// PLAY MYTHIC_FORM     … self=FoolTarotBoss(side=Enemy)     -> 愚者(side=Enemy)
/// ⚠ 战斗 84 秒没有任何推进：side=Enemy … 她这一手停在「回合收尾完成(第1回合)」
///    场上 Boss：[WATCHER_DIVINITY … planReady=False plan=0 turn=1] [FOOL_BOSS … plan=0 turn=1]
/// </code>
/// 两只 Boss **都在 Enemy 侧**、场上 **0 个真人玩家**：
/// <list type="bullet">
/// <item>第 1 回合的剧本手牌能规划、也能打出去（说明影子玩家/卡组/剧本本身是好的）；</item>
/// <item>但它们互相「打自己」（目标是 `side=Enemy` 的自己）—— 因为
///       <see cref="BossPlanner.ChooseTarget"/> 只接受**对面阵营**的生物，竞技场里没有对面阵营；</item>
/// <item>第 2 回合起 `plan=0`、整场再没推进。</item>
/// </list>
///
/// 本类只负责**判定**「现在是不是这种无真人对局」，其它地方据此走竞技场分支；
/// **正常对局（有真人玩家）一律走原路径，行为零变化**。
/// </summary>
internal static class ArenaCompat
{
    /// <summary>缓存（同一场战斗里不该反复扫玩家表）。</summary>
    private static ICombatState? _cachedCombat;
    private static bool _cachedNoRealPlayers;
    private static long _cachedAt;

    /// <summary>
    /// 场上**一个真人玩家都没有** —— 斗兽场/怪物互殴就是这样。
    /// ⚠ 只在「有战斗状态」时才判；主菜单、结算界面一律 false。
    /// </summary>
    public static bool NoRealPlayers
    {
        get
        {
            try
            {
                var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
                if (combat == null) return false;

                // 同一场战斗只算一次（战斗状态引用不变就复用）
                if (ReferenceEquals(combat, _cachedCombat)) return _cachedNoRealPlayers;

                bool noReal = true;
                try { noReal = BossLockOn.RealPlayerCount(combat) == 0; }
                catch { noReal = false; }

                _cachedCombat = combat;
                _cachedNoRealPlayers = noReal;
                _cachedAt = Environment.TickCount64;
                if (noReal)
                {
                    try
                    {
                        Logger.Log("[CharBoss] 竞技场模式：本场**没有真人玩家** ⇒ 走「怪物互殴」分支" +
                                   "（目标解析改吃同场怪物；特殊效果框不再自绘）");
                        LogArenaFactions(null);
                    }
                    catch { /* 忽略 */ }
                }
                return noReal;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 竞技场里「她的对手」：同场**另一只**怪物（不是自己、不是自己的随从）。
    /// 排序必须确定（先按阵营、再按 CombatId）：两端/多帧调用要拿到同一个目标。
    /// </summary>
    public static Creature? OpponentOf(CharBossMonster? boss)
    {
        try
        {
            var self = boss?.Creature;
            var combat = boss?.CombatState;
            if (self == null || combat == null) return null;

            Creature? best = null;
            foreach (var creature in combat.Creatures)
            {
                if (creature == null) continue;
                if (ReferenceEquals(creature, self)) continue;
                if (creature.IsDead || !creature.IsAlive) continue;
                if (creature.Monster == null) continue;                 // 只打怪物
                try { if (creature.PetOwner != null) continue; } catch { /* 忽略 */ }

                if (best == null) { best = creature; continue; }
                // 确定性排序：CombatId 小的优先（拿不到就比较哈希）
                long a = IdOf(creature), b = IdOf(best);
                if (a < b) best = creature;
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>
    /// **阵营诊断**（B 第二步要看的就是这个）：竞技场里每只怪在**哪一阵营**。
    ///
    /// 怀疑（待这份日志确认）：斗兽场把「克隆方 / 非克隆方」分到两个阵营，
    /// 而它的回合靠两边交替推进；如果**我们两只 Boss 都被塞进了同一侧**（都是 `Enemy`），
    /// 那么敌方回合收尾之后就没有另一侧可以接手 ⇒ 整场停摆（正好对上 16:42 那次的现场）。
    /// </summary>
    internal static void LogArenaFactions(CharBossMonster? boss)
    {
        try
        {
            var combat = boss?.CombatState ?? MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            var sb = new System.Text.StringBuilder();
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(c.Name ?? "?");
                sb.Append("(side=").Append(c.Side);
                sb.Append(c.Monster != null ? ",monster" : ",非怪");
                try { if (c.PetOwner != null) sb.Append(",pet"); } catch { /* 忽略 */ }
                sb.Append(",hp=").Append(c.CurrentHp).Append("/").Append(c.MaxHp);
                if (ReferenceEquals(c, boss?.Creature)) sb.Append(",★我");
                sb.Append(')');
            }
            Logger.Log("[CharBoss] 竞技场阵营： " + sb);
        }
        catch { /* 纯诊断 */ }
    }
    private static long IdOf(Creature creature)
    {
        try { return creature.CombatId ?? long.MaxValue; } catch { return long.MaxValue; }
    }

    /// <summary>日志用：这场是不是竞技场（含对手名字），只在首次判定时打一行。</summary>
    internal static void LogOnceIfArena(CharBossMonster? boss)
    {
        try
        {
            if (!NoRealPlayers) return;
            var opp = OpponentOf(boss);
            Logger.Log($"[CharBoss] 竞技场模式：{(boss?.Creature?.Name ?? "?")} 的对手={(opp?.Name ?? "（还没找到）")}" +
                       $"（同场怪物 {CountMonsters(boss)} 只）");
        }
        catch { /* 纯诊断 */ }
    }

    private static int CountMonsters(CharBossMonster? boss)
    {
        try
        {
            var combat = boss?.CombatState;
            if (combat == null) return 0;
            int n = 0;
            foreach (var c in combat.Creatures) if (c?.Monster != null) n++;
            return n;
        }
        catch { return 0; }
    }
}
