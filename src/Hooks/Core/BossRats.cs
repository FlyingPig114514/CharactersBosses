using System;
using Godot;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;
using CharacterBosses.Powers;

namespace CharacterBosses.Core;

/// <summary>
/// 黑球机（第一幕 故障机器人）重做后的特殊效果「**群起攻之**」的**双尾鼠系统**（v0.2.1532）。
/// 用户 2026-12-21 口述，逐字原话见 `docs/plans/boss-defect-blackorb-redo.md` §1：
///
///   ① 战斗开始时，**3 只双尾鼠**（原版 `TwoTailedRat`）为了她那块「天选芝士」来**帮玩家** ——
///      它们是**玩家的宠物**（`PlayerCmd.AddPet&lt;TwoTailedRat&gt;`），身上有
///      「为你而死」（`DieForYouPower`，这里发）、「无瑕」（`PetDebuffImmunityPower`）与
///      「护卫」（`GuardedPower`）—— 后两颗由我们现有的 `PetsDebuffGuard` / `PetOrbGuard`
///      在战斗开始与每回合自动补发（判据就是「玩家侧宠物」+「场上有故障机器人 Boss」）；
///   ② 它们**替你承受未被格挡的伤害**（承伤优先级 **瓦皮＞双尾鼠＞奥斯提** —— 见
///      `Patches/BossRatPackPriorityPatch`），并且**会被故障机器人的暗黑充能球优先锁定**
///      （`OrbPrefersDieForYouPetPatch.FindDieForYouPet` 里插在「瓦皮」之后、「护卫」之前）；
///   ③ 血量 / 意图 / 随进阶的变化**全部走原版 `TwoTailedRat` 自己那套**（`CreatePet` 时由框架按当前进阶
///      取 `MinInitialHp/MaxInitialHp`，意图由原版 `MonsterMoveStateMachine` 掷出）；
///      它会「呼唤同伴」⇒ 原版那句 `CreatureCmd.Add&lt;TwoTailedRat&gt;(combat, nextSlot)` 会被
///      `Patches/BossRatSummonPatch` 接下来、改成**加进玩家宠物**（这样新同伴也是宠物，同样有那三颗 power）；
///   ④ **行动时机**：所有玩家回合结束后、所有敌方回合开始前 —— 挂在
///      `CombatManager.AfterAllPlayersReadyToEndTurn` 之后，逐只 `await rat.TakeTurn()`（原版 AI）；
///   ⑤ 黑球机死亡（`Creature.Died` 事件）：
///        · 若**某位玩家**身上也有「天选芝士」（`CHOSEN_CHEESE`）⇒ 它们**立刻转阵营**（同一场战斗）：
///          从玩家 `Pets` 里摘掉、清掉「为你而死 / 无瑕 / 护卫」、翻到敌方侧；血量与意图不变，开始攻击
///          （多人：只打持有芝士的玩家）；它们与所有 Boss 全死才结束战斗；
///        · 没有任何玩家带天选芝士 ⇒ 它们**直接消失**（从战斗里移除）。
///
/// ⚠ 群攻牌「不会额外对它们生效」：原版 AoE 本来就是「对每个敌人各打一次」，
///   而宠物在玩家侧**不在 `HittableEnemies` 里**（宠物只能被单体指到）⇒ 天然不会被 AoE 多打一次，
///   这一条不需要额外代码（与奥斯提同一口径）。
/// </summary>
internal static class BossRats
{
    /// <summary>战斗开始时给那只（被锁定的）玩家几只双尾鼠（用户：3 只）。</summary>
    internal const int Count = 3;

    /// <summary>★ 恐惧模式只给 **2 只**（用户 2026-12-22：「恐惧模式老鼠变为 2 只」）。</summary>
    internal const int DreadCount = 2;

    /// <summary>「天选芝士」的原版遗物 entry。</summary>
    private const string CheeseEntry = "CHOSEN_CHEESE";

    private static int _logs;
    private static int _driveLogs;
    private static int _enemyDriveDiag;

    private static string SafeHasDieForYou(Creature? c)
    {
        try { return (c?.GetPower<DieForYouPower>() != null).ToString(); } catch { return "?"; }
    }

    private static string SafeHash(object? o)
    {
        try { return o == null ? "null" : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o).ToString(); }
        catch { return "?"; }
    }

    private static string SafeHp4(IReadOnlyList<Player>? players)
    {
        try
        {
            if (players == null) return "null";
            var parts = new List<string>();
            foreach (var p in players)
            {
                if (p == null) continue;
                parts.Add($"{p.Creature?.Name}#{SafeHash(p.Creature)}={p.Creature?.CurrentHp}");
            }
            return "[" + string.Join(";", parts) + "]";
        }
        catch { return "?"; }
    }

    /// <summary>场上还有没有「替玩家作战」的双尾鼠宠物（分离击杀 +3 能量的规划期判据）。</summary>
    internal static bool AnyAlliedRat(ICombatState? combat)
    {
        try
        {
            if (combat == null) return false;
            foreach (var c in combat.Creatures)
            {
                if (IsAlliedRat(c)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
    /// <summary>
    /// v0.2.1534：**战斗现在还不能结束**的兜底判据（给 `Patches/BossRatCombatEndBridgePatch` 用）。
    ///
    /// 为什么需要：黑球机一死，原版 `CombatManager.IsCombatEnding` 立刻判「`Enemies` 里没有活着的
    /// primary 敌人」⇒ 结算、拆房间 ⇒ 双尾鼠（那会儿还是**玩家侧宠物**，不在 `Enemies` 里）
    /// 被一只接一只摘掉（v0.2.1533 实机日志：`死亡诊断…` 之后同一秒就 `数据记录…win` /
    /// `战斗结束（BeforeRemovedFromRoom）`）。
    /// 我们的转阵营现在是**同步**翻名册，正常路径已经抢在判定之前；这一条是兜底：
    /// 只要「场上还有活着的双尾鼠」且「有玩家带天选芝士（待会儿要转阵营打他）」就不许结束。
    /// ⚠ 玩家要输了（`IsAboutToLose`）时**绝不拦**，否则会真的卡死。
    /// </summary>
    internal static bool ShouldKeepCombatAlive()
    {
        try
        {
            var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            if (cm == null) return false;
            try { if (cm.IsAboutToLose) return false; } catch { /* 忽略 */ }
            var combat = cm.DebugOnlyGetState();
            if (combat == null) return false;
            bool anyRatAlive = false;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !IsRat(c)) continue;
                if (c.IsAlive) { anyRatAlive = true; break; }
            }
            if (!anyRatAlive) return false;
            foreach (var p in RealPlayers(combat))
            {
                if (HasCheese(p)) return true;      // 带芝士 ⇒ 它们待会儿要转阵营，战斗不能先结算
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// 一行名册快照（排障用）：`Enemies` / `Allies` 各有几只、双尾鼠在不在里面、侧别是什么。
    /// </summary>
    internal static string RosterDiag()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return "combat=null";
            int ratsInEnemies = 0, ratsInAllies = 0, aliveEnemies = 0, primaryEnemies = 0, ratsAlive = 0;
            string ratSides = "";
            try
            {
                foreach (var e in combat.Enemies)
                {
                    if (e == null) continue;
                    if (e.IsAlive) aliveEnemies++;
                    if (e.IsAlive && e.IsPrimaryEnemy) primaryEnemies++;
                    if (IsRat(e)) { ratsInEnemies++; if (e.IsAlive) ratsAlive++; ratSides += $"{e.Side}/pet={(e.PetOwner != null ? 1 : 0)} "; }
                }
                foreach (var a in combat.Allies)
                {
                    if (a != null && IsRat(a)) ratsInAllies++;
                }
            }
            catch { /* 忽略 */ }
            return $"Enemies={combat.Enemies.Count} 活着={aliveEnemies} primary={primaryEnemies}｜" +
                   $"双尾鼠在敌人侧={ratsInEnemies}（活着 {ratsAlive}）在玩家侧={ratsInAllies} [{ratSides.Trim()}]";
        }
        catch { return "?"; }
    }

    /// <summary>
    /// 「**本模组接管**的双尾鼠」（我们自己召出来的 / 被我们勾过死亡钩子的）。
    /// ⚠ 判据必须用它、不能用 `IsRat` 去闸补丁：原版别的战斗里也有 `TwoTailedRat`，
    ///   那些必须一字不动地走原版（`Creature.TakeTurn` / `CanSummon` 两个补丁都只看这个集合）。
    /// </summary>
    private static readonly HashSet<Creature> _managedRats = new();

    /// <summary>每只双尾鼠被我们驱动过几回合（原版 `TurnsUntilSummonable = 2` 的替代计数）。</summary>
    private static readonly Dictionary<Creature, int> _turnsSeen = new();

    internal static bool IsManagedRat(Creature? creature)
    {
        try { return creature != null && _managedRats.Contains(creature); } catch { return false; }
    }

    /// <summary>
    /// 这只双尾鼠现在能不能「**呼唤同伴**」（给 `Patches/BossRatCanSummonPatch` 挂在原版
    /// `TwoTailedRat.CanSummon` 的前缀上）。
    ///
    /// 为什么必须接管（用户 2026-12-21：「老鼠叛变后…不尝试召唤」）：
    ///   反编译原版 `CanSummon()` 有三条硬闸，其中第 3 条是
    ///   `string.IsNullOrEmpty(CombatState.Encounter?.GetNextSlot(CombatState))` ⇒ 要求**遭遇有空格位**。
    ///   我们替换了每一幕的 Boss 遭遇，而 `CharBossEncounterBase` 没有覆盖 `Slots`（= 空表）
    ///   ⇒ `GetNextSlot` 恒为空 ⇒ 原版判定「没格子」⇒ 召唤分支权重恒为 0（**永远不会掷到召唤**）。
    ///   另外第 4 条会遍历「同侧队友」取 `item.Monster.NextMove` —— 玩家侧宠物那一侧有真人玩家
    ///   （`Monster == null`）⇒ 原版那句会直接 NRE。
    /// 这里改成我们自己的判据（回合数 / 次数 / 同侧不抢），并且**不要求槽位**
    /// （真正的召唤在 `SummonBackupAsync` 里用 `SlotName = null` 自己加，不需要 EncounterSlots 节点）。
    /// </summary>
    internal static bool CanSummonRat(Creature? rat)
    {
        try
        {
            if (rat == null || !rat.IsAlive) return false;
            if (rat.Monster is not TwoTailedRat m) return false;
            int turns = _turnsSeen.TryGetValue(rat, out var n) ? n : 0;
            if (turns < 2) return false;                        // 前两回合不召唤（原版 TurnsUntilSummonable = 2）
            if (m.CallForBackupCount >= 3) return false;        // 每只最多 3 次（原版 _callForBackupLimit）
            var combat = rat.CombatState;
            if (combat == null) return false;
            // 同侧还有别的双尾鼠已经把「呼唤同伴」摆在意图上 ⇒ 这一只不抢（原版同口径）
            foreach (var c in combat.Creatures)
            {
                if (c == null || ReferenceEquals(c, rat) || !c.IsAlive) continue;
                if (!IsRat(c)) continue;
                if (c.Side != rat.Side) continue;
                string? id = null;
                try { id = c.Monster?.NextMove?.Id; } catch { /* 忽略 */ }
                if (string.Equals(id, "CALL_FOR_BACKUP_MOVE", StringComparison.Ordinal)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>我们自己执行「呼唤同伴」（原版 `CallForBackup` 依赖遭遇槽位，在我们的 Boss 战里不可用）。</summary>
    private static async Task SummonBackupAsync(Creature rat, ICombatState? combat)
    {
        try
        {
            if (combat == null) return;
            try { await Cmd.Wait(0.35f); } catch { /* 忽略 */ }
            try { await CreatureCmd.TriggerAnim(rat, "Summon", 0.3f); } catch { /* 忽略 */ }

            var owner = rat.PetOwner;
            if (owner != null)
            {
                // 还在替玩家作战 ⇒ 新同伴**也是玩家的宠物**（用户口径：同样有为你而死 / 无瑕 / 护卫）
                var pet = await AddRatAsync(owner, null);
                Log(pet != null
                    ? $"呼唤同伴：新双尾鼠成为 {PlayerName(owner)} 的宠物（血量 {SafeHp(pet)}）"
                    : "呼唤同伴：玩家侧新同伴没造出来");
            }
            else
            {
                // 已经转阵营 ⇒ 新同伴也是敌人，会一起打持天选芝士的玩家
                var added = await CreatureCmd.Add<TwoTailedRat>(combat, null);
                if (added != null)
                {
                    try { HookRatDeath(added); } catch { /* 忽略 */ }
                    // ★ v0.2.1767：敌方身份的新同伴同样当场发「无瑕 / 宠物球护盾」（见 AddRatAsync 里的说明）。
                    try
                    {
                        if (added.GetPower<Powers.PetDebuffImmunityPower>() == null)
                            await PowerCmd.Apply<Powers.PetDebuffImmunityPower>(new ThrowingPlayerChoiceContext(), added, 1m, added, null, false);
                        if (added.GetPower<Powers.PetOrbGuardPower>() == null)
                            await PowerCmd.Apply<Powers.PetOrbGuardPower>(new ThrowingPlayerChoiceContext(), added, 1m, added, null, false);
                    }
                    catch { /* 忽略 */ }
                    MoveNodeToEnemySide(added, 3 + _summoned++);
                    EnforceRatFacing(added);
                    Log($"呼唤同伴：新双尾鼠以**敌方**身份加入（血量 {SafeHp(added)}）");
                }
            }

            // 原版口径：全体双尾鼠的「已召唤次数」同步成 max+1
            int max = 0;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !IsRat(c)) continue;
                try { if (c.Monster is TwoTailedRat r) max = Math.Max(max, r.CallForBackupCount + 1); } catch { /* 忽略 */ }
            }
            foreach (var c in combat.Creatures)
            {
                if (c == null || !IsRat(c)) continue;
                try { if (c.Monster is TwoTailedRat r) r.CallForBackupCount = max; } catch { /* 忽略 */ }
            }
        }
        catch (Exception e) { Log("呼唤同伴失败: " + e.Message); }
    }

    private static int _summoned;

    private static string SafeHp(Creature? c)
    {
        try { return c == null ? "?" : $"{c.CurrentHp}/{c.MaxHp}"; } catch { return "?"; }
    }

    /// <summary>
    /// ★ v0.2.1540：**分离这一下能不能真的击杀一只双尾鼠宠物**（规划期记账用）。
    ///
    /// 为什么不能只看「场上有活着的双尾鼠」（用户 2026-12-22：「黑球机**即使没有用分离击杀老鼠**
    /// 也会有费打双持和缓冲（没计算玩家的格挡还是什么？）」）：
    /// 分离打的是**被锁定的真人玩家**，伤害会先被玩家的**格挡**吃掉；「为你而死」
    /// （`Hook.ModifyUnblockedDamageTarget`）只转移**未格挡**的那部分 ⇒
    /// 只有 `伤害 − 玩家格挡 ≥ 老鼠当前血量` 那一下才真的会打死它、才会有 +3 能量。
    /// </summary>
    internal static bool WouldSunderKillPetRat(ICombatState? combat, int damage, out int why)
    {
        why = 0;
        try
        {
            if (combat == null) return false;
            foreach (var p in RealPlayers(combat))
            {
                var self = p.Creature;
                if (self == null || !self.IsAlive) continue;
                var pets = self.Pets;
                if (pets == null) continue;
                foreach (var pet in pets)
                {
                    if (pet == null || !pet.IsAlive || !IsRat(pet)) continue;
                    if (pet.Side == CombatSide.Enemy) continue;           // 已转阵营的不算宠物
                    int hp = 22, block = 0;
                    try { hp = pet.CurrentHp; } catch { /* 用默认 */ }
                    try { block = self.Block; } catch { /* 用默认 */ }
                    why = hp + block;                                     // 需要的伤害 = 血量 + 格挡
                    return (damage - block) >= hp;
                }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    internal static bool IsRat(Creature? creature)
    {
        try { return creature?.Monster is TwoTailedRat; }
        catch { return false; }
    }

    /// <summary>这只生物是不是「还在替玩家作战」的双尾鼠宠物。</summary>
    internal static bool IsAlliedRat(Creature? creature)
    {
        try { return creature != null && IsRat(creature) && creature.IsAlive && creature.PetOwner != null; }
        catch { return false; }
    }

    /// <summary>这只生物是不是「已经转阵营、正在打玩家」的双尾鼠。</summary>
    internal static bool IsHostileRat(Creature? creature)
    {
        try
        {
            return creature != null && IsRat(creature) && creature.IsAlive
                   && creature.PetOwner == null && creature.Side == CombatSide.Enemy;
        }
        catch { return false; }
    }

    /// <summary>某位玩家身上有没有「天选芝士」。</summary>
    internal static bool HasCheese(Player? player)
    {
        try
        {
            var relics = player?.Relics;
            if (relics == null) return false;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic == null) continue;
                string entry;
                try { entry = relic.Id.Entry; } catch { continue; }
                if (string.Equals(entry, CheeseEntry, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>玩家名字（`Player` 自己没有 `Name`，走它的生物）。</summary>
    private static string PlayerName(Player? p)
    {
        try { return p?.Creature?.Name ?? "?"; }
        catch { return "?"; }
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 60) return;
            Logger.Log("[CharBoss] 群起攻之：" + message);
        }
        catch { /* 忽略 */ }
    }

    // ═══════════════════════════════════════════════════════════════════
    // ① 战斗开始：发 3 只双尾鼠（每位真人玩家 3 只）
    // ═══════════════════════════════════════════════════════════════════

    internal static async Task SpawnAsync(CharBossMonster? boss, PlayerChoiceContext ctx)
    {
        try
        {
            var combat = boss?.Creature?.CombatState;
            if (combat == null) return;
            // ★ v0.2.1542（用户 2026-12-22）：
            //   ①「**特殊效果应该只给被它锁定的玩家发老鼠**」⇒ 不再给每位真人都发，
            //     只给 `BossLockOn.TargetFor(boss)` 那一位（拿不到就退回第一位真人玩家）；
            //   ②「**恐惧模式老鼠变为 2 只**」⇒ 恐惧模式 2 只、普通 3 只。
            bool dread = false;
            try { dread = DreadMode.IsActive; } catch { dread = false; }
            int count = dread ? DreadCount : Count;

            Player? target = null;
            try { target = boss != null ? BossLockOn.TargetFor(boss) : null; } catch { target = null; }
            if (target == null || target.Creature == null || !target.Creature.IsAlive)
            {
                foreach (var p in RealPlayers(combat)) { target = p; break; }
            }

            int total = 0;
            if (target != null)
            {
                for (int i = 0; i < count; i++)
                {
                    var pet = await AddRatAsync(target, ctx);
                    if (pet != null) total++;
                }
            }
            if (total > 0)
                Log($"战斗开始：只为被锁定的 {PlayerName(target)} 召唤了 {total} 只双尾鼠" +
                    $"（{(dread ? "恐惧模式 2 只" : "普通 3 只")}；宠物；为你而死 + 无瑕 + 护卫）");
            try { foreach (var pl in RealPlayers(combat)) LayoutAlliedRats(pl); } catch { /* 忽略 */ }
        }
        catch (Exception e) { Log("召唤失败: " + e.Message); }
    }

    /// <summary>给某位玩家加一只双尾鼠宠物（并补「为你而死」）。</summary>
    internal static async Task<Creature?> AddRatAsync(Player player, PlayerChoiceContext? ctx)
    {
        try
        {
            if (player == null) return null;
            Creature? pet = null;
            try { pet = await PlayerCmd.AddPet<TwoTailedRat>(player); }
            catch (Exception e) { Log("AddPet 失败: " + e.Message); return null; }
            if (pet == null) return null;

            try { HookRatDeath(pet); } catch { /* 忽略 */ }
            var ratCtx = ctx ?? new ThrowingPlayerChoiceContext();
            try { await PowerCmd.Apply<DieForYouPower>(ratCtx, pet, 1m, null, null); }
            catch (Exception e) { Log("「为你而死」发放失败: " + e.Message); }

            // ★★★ v0.2.1767（玩家反馈 2026-12-30 23:56「黑球机导致联机不同步」）：
            //   原版状态转储里唯一的差异就是**一只双尾鼠**少了「无瑕」`PET_DEBUFF_IMMUNITY_POWER`
            //   与「宠物球护盾」`PET_ORB_GUARD_POWER`（一端 3 个 power、另一端只有 1 个）。
            //   这两个 power 以前只由「战斗开始（await 着发）」与「玩家回合开始（`PetsDebuffStripPatch`
            //   里 fire-and-forget 补发）」两处扫场发放 ⇒ **中途被召出来的鼠**（黑球机的「群起攻之」
            //   是在她的回合里补召的）只能等下一次补发，而不等它完成 ⇒ 一端赶在校验前到账、另一端没赶上。
            //   现在和「为你而死」同一笔 await 着发（已有就跳过）⇒ 两端必然同时到账。
            try
            {
                if (pet.GetPower<Powers.PetDebuffImmunityPower>() == null)
                    await PowerCmd.Apply<Powers.PetDebuffImmunityPower>(ratCtx, pet, 1m, pet, null, false);
                if (pet.GetPower<Powers.PetOrbGuardPower>() == null)
                    await PowerCmd.Apply<Powers.PetOrbGuardPower>(ratCtx, pet, 1m, pet, null, false);
            }
            catch (Exception e) { Log("双尾鼠「无瑕 / 宠物球护盾」发放失败: " + e.Message); }

            try
            {
                string hp = "?";
                try { hp = $"{pet.CurrentHp}/{pet.MaxHp}"; } catch { /* 忽略 */ }
                Log($"双尾鼠上场（{PlayerName(player)} 的宠物，血量 {hp}，当前进阶 {AscensionOf(player)}）");
            }
            catch { /* 纯日志 */ }
            return pet;
        }
        catch (Exception e) { Log("加宠物异常: " + e.Message); return null; }
    }

    private static string AscensionOf(Player? player)
    {
        try { return player?.RunState?.AscensionLevel.ToString() ?? "?"; } catch { return "?"; }
    }

    /// <summary>场上的真人玩家（不含影子玩家 / 别的模组的假玩家）。</summary>
    internal static IEnumerable<Player> RealPlayers(ICombatState? combat)
    {
        var list = new List<Player>();
        try
        {
            if (combat == null) return list;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                var p = c.Player;
                if (p == null) continue;
                if (c.Monster != null) continue;         // 影子玩家（Boss）不算
                if (!list.Contains(p)) list.Add(p);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>
    /// 场上所有还活着的双尾鼠（宠物侧 + 已转阵营的都算）。
    /// ⚠ **这只是一份「类型名册」**：原版自己的战斗（`TWO_TAILED_RATS_NORMAL` 那种三只双尾鼠的普通遭遇）
    ///   里也有 `TwoTailedRat`。**要动手做事一律用 <see cref="ManagedRats"/>**（只认我们召出来的）。
    /// </summary>
    internal static List<Creature> AllRats(ICombatState? combat)
    {
        var list = new List<Creature>();
        try
        {
            if (combat == null) return list;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                if (IsRat(c)) list.Add(c);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>
    /// ★★★ v0.2.1554（玩家 2026-12-22 反馈：「**双尾鼠对我打出了双倍的伤害**」）：
    /// **只认我们自己接管的那几只**（`_managedRats`，见 <see cref="HookRatDeath"/>）。
    ///
    /// 踩过的坑：`DriveAsync`（`CombatManager.AfterAllPlayersReadyToEndTurn` 的后缀驱动）以前用的是
    /// <see cref="AllRats"/>（只看类型名），而它的注释里写着「只在本模组 CharBossMonster 的战斗里动手」——
    /// **代码里没有这道闸**。于是玩家在原版**普通**遭遇 `TWO_TAILED_RATS_NORMAL`（一层三只双尾鼠）里：
    ///   · 我们这边先把三只鼠各驱动一次（`MoveState.PerformMove`，原版**不会**打
    ///     `Monster X performing move Y` 那行日志 ⇒ godot.log 里看不见）；
    ///   · 紧接着原版敌方回合又各跑一次（`BossRatNoVanillaTurnPatch` 只拦 `IsManagedRat` 的鼠）。
    ///   ⇒ 每只鼠每回合出手**两次**，玩家实测就是「一下攻击掉两次血 / 双倍伤害」。
    /// 现在：驱动、朝向、意图刷新一律只碰我们自己的鼠；原版战斗里的双尾鼠一个字都不动。
    /// </summary>
    internal static List<Creature> ManagedRats(ICombatState? combat)
    {
        var list = new List<Creature>();
        try
        {
            if (combat == null) return list;
            foreach (var c in AllRats(combat))
            {
                if (IsManagedRat(c)) list.Add(c);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>这一场里有没有「我们自己接管」的双尾鼠（给各个补丁当闸门用）。</summary>
    internal static bool AnyManagedRat(ICombatState? combat)
    {
        try
        {
            if (combat == null) return false;
            foreach (var c in AllRats(combat))
            {
                if (IsManagedRat(c)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// ★ v0.2.1540（用户 2026-12-22：「**我方老鼠不显示意图（我希望他们显示）**」）：
    /// 原版只在**玩家回合开始**给 `Enemies` 逐只调 `Creature.PrepareForNextTurn(PlayerCreatures)`
    /// （反编译 `CombatManager` 里那一段 `foreach (Creature enemy in turnState.State.Enemies)`），
    /// 它做两件事：`Monster.RollMove(targets)` + `NCreature.RefreshIntents()`（把意图图标画出来）。
    /// 我们的双尾鼠在「替玩家作战」那一段是**玩家侧宠物**（不在 `Enemies` 里）⇒ 谁都不会调它
    /// ⇒ 一颗意图图标都没出现过（`NCreature.UpdateIntent` 本身**没有阵营闸门**，纯粹是没人叫）。
    /// 这里照原版那一句自己做一遍 —— 目标换成**敌方**（老鼠要打的是敌人，不是玩家侧的我们）。
    /// </summary>
    internal static void PrepareAlliedIntents(ICombatState? combat)
    {
        try
        {
            if (combat == null) return;
            foreach (var rat in ManagedRats(combat))
            {
                if (rat == null || !rat.IsAlive || rat.Monster == null) continue;
                if (rat.Side == CombatSide.Enemy) continue;          // 敌方侧由原版自己刷
                var targets = TargetsFor(rat, combat);
                if (targets == null || targets.Count == 0) continue;
                try { rat.PrepareForNextTurn(targets, rollNewMove: true); }
                catch (Exception e) { Log("刷新双尾鼠意图失败: " + e.Message); }
                if (_intentLogs++ < 8)
                    Log($"双尾鼠意图已刷新：{rat.Name} → {string.Join(",", targets.Select(t => t?.Name))}" +
                        $"（下一手 {SafeNextMove(rat)}）");
            }
        }
        catch { /* 纯显示 */ }
    }

    private static int _intentLogs;

    /// <summary>
    /// 双尾鼠这一手该打谁。
    ///   · 还在玩家侧（宠物）⇒ **只打黑球机本人**（v0.2.1623，见下）；
    ///   · **已转阵营**（敌方侧）⇒ 用户口径（2026-12-21）：「多人时它们的意图**只会作用在有天选芝士的
    ///     玩家**身上（与原版不同，并不是攻击所有玩家）」⇒ 只挑带天选芝士的真人玩家；
    ///     万一芝士被摘掉 / 找不到，退回原版对手，免得它们站着不动。
    ///
    /// ★ v0.2.1623（用户 2026-12-25 联机实测）：「黑球机给我方的双尾鼠似乎是群攻的，并且好像没打出来伤害。
    ///   我希望它们的**意图只作用于黑球机**（在我方时）」—— 多人局场上同时有 7 只 Boss，原版
    ///   `GetOpponentsOf(rat)` 给出的是**全部 Boss** ⇒ 尖叫（`SCREECH_MOVE` = 给 `targets` 全体上脆弱）
    ///   一次衰弱 7 只、看着就像「群攻而且没伤害」（原版单只 Boss 时它就是打那唯一一只，所以在单人对局里
    ///   完全看不出问题）。现在按「**挂群起攻之的那只 Boss**」收窄成一只。
    /// </summary>
    internal static IReadOnlyList<Creature> TargetsFor(Creature rat, ICombatState? combat)
    {
        try
        {
            if (combat == null) return Array.Empty<Creature>();
            if (rat.Side == CombatSide.Enemy)
            {
                var cheese = new List<Creature>();
                foreach (var p in RealPlayers(combat))
                {
                    if (!HasCheese(p)) continue;
                    var c = p.Creature;
                    if (c != null && c.IsAlive) cheese.Add(c);
                }
                if (cheese.Count > 0) return cheese;
            }
            else
            {
                // ★ v0.2.1623：我方（玩家侧宠物）只认黑球机 —— 多人局不许群攻到别的 Boss 身上
                var packBoss = RatPackBoss(combat);
                if (packBoss != null) return new List<Creature> { packBoss };
            }
            return combat.GetOpponentsOf(rat);
        }
        catch { /* 忽略 */ }
        try { return combat?.GetOpponentsOf(rat) ?? Array.Empty<Creature>(); } catch { return Array.Empty<Creature>(); }
    }

    /// <summary>
    /// 这场战斗的**东家 Boss** —— 挂着「群起攻之」（`BossRatPackPower`）的那一只（敌方侧、活着）。
    /// v0.2.1623：双尾鼠在玩家侧时的唯一目标（用户：「意图只作用于黑球机」）。
    /// 找不到就返回 null，调用方退回原版「全部对手」。
    /// </summary>
    private static Creature? RatPackBoss(ICombatState? combat)
    {
        try
        {
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                if (c.Side != CombatSide.Enemy) continue;
                try { if (c.GetPower<BossRatPackPower>() != null) return c; }
                catch { /* 换下一只 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 宠物双尾鼠跑一次原版 AI。⚠ `Creature.TakeTurn()` 对**玩家侧宠物**会抛
    /// `Only enemy monsters can take automated turns.`（它内部只有两句：
    /// `if (!Monster.SpawnedThisTurn) await Monster.PerformMove();`）⇒ 这里照它的实质自己做：
    /// 宠物没人替它掷招 ⇒ 先 `RollMove(对手)`，再 `PerformMove()`。
    /// </summary>
    private static async Task PerformRatMoveAsync(Creature rat, ICombatState? combat)
    {
        try
        {
            var monster = rat.Monster;
            if (monster == null || !rat.IsAlive) return;
            try
            {
                bool unset;
                try { unset = monster.NextMove == null || string.Equals(monster.NextMove.Id, "UNSET_MOVE", StringComparison.Ordinal); }
                catch { unset = true; }
                if (unset)
                {
                    var targets = TargetsFor(rat, combat);
                    if (targets != null && targets.Count > 0) monster.RollMove(targets);
                }
            }
            catch (Exception e) { Log("掷招失败: " + e.Message); }
            if (true)   // ⚠ 宠物的 `SpawnedThisTurn` 永远是 true（没人替它清）⇒ 不能拿它当闸门
            {
                // ⚠ 不能调 `monster.PerformMove()`：反编译它里面把目标**写死**成
                //   `combatState.PlayerCreatures`（那是给敌方怪物用的）⇒ 我们的双尾鼠在**玩家侧**，
                //   照它跑就会去打玩家。这里照它的实质自己做：拿**敌方**当目标直接跑 `MoveState.PerformMove`。
                var move = monster.NextMove;
                // ★ v0.2.1534：**呼唤同伴**由我们自己执行（原版那句要找遭遇空格位，我们的 Boss 遭遇没有）
                if (move != null && string.Equals(move.Id, "CALL_FOR_BACKUP_MOVE", StringComparison.Ordinal))
                {
                    if (_driveLogs++ < 60) Log("双尾鼠出手 CALL_FOR_BACKUP_MOVE（呼唤同伴，我们自己接管）");
                    await SummonBackupAsync(rat, combat);
                    try { monster.MoveStateMachine?.OnMovePerformed(move); } catch { /* 忽略 */ }
                    return;
                }
                var opponents = TargetsFor(rat, combat);
                if (move != null && opponents != null && opponents.Count > 0)
                {
                    // 诊断（v0.2.1534）：转阵营后 `SCRATCH_MOVE` 打出去了但**玩家没掉血** ——
                    // 反编译 `AttackCommand.ExecuteInternal` 头两句就是「战斗已结束 ⇒ 直接 return」，
                    // 所以把这两句判据当场打出来（`IsOverOrEnding` = `IsEnding || !IsInProgress`）。
                    if (rat.Side == CombatSide.Enemy && _enemyDriveDiag++ < 8)
                    {
                        var cm = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        string live = "?";
                        try { live = combat != null ? combat.IsLiveCombat().ToString() : "combat=null"; } catch { /* 忽略 */ }
                        Diag($"转阵营出手前：IsInProgress={cm?.IsInProgress} IsEnding={cm?.IsEnding} " +
                             $"IsOverOrEnding={cm?.IsOverOrEnding} IsLiveCombat={live} " +
                             $"我方生物数={combat?.PlayerCreatures.Count} 鼠IsDead={rat.IsDead} " +
                             $"鼠HP={rat.CurrentHp} 目标={string.Join(",", opponents.Select(c => c?.Name))}");
                    }
                    // 诊断（v0.2.1534）：`SCRATCH_MOVE` 走完了但**玩家一点血没掉** ⇒ 打完再读一次血量，
                    // 并自己调一遍原版 `Hook.ModifyDamage` 把「是谁把这一笔改成 0/改给谁」打出来。
                    int hpBefore = 0, hpAfter = 0;
                    bool diagThis = rat.Side == CombatSide.Enemy && _enemyDriveDiag++ < 8;
                    if (diagThis) { try { hpBefore = opponents[0].CurrentHp; } catch { /* 忽略 */ } }
                    // ★ v0.2.1623：我方（玩家侧宠物）时**只打黑球机** —— 尖叫这类「按 targets 生效」的招由上面
                    //   收窄后的 `opponents` 决定；抓 / 咬是 `DamageCmd.Attack(...).FromMonster(rat)`，它的选靶走
                    //   `Patches/BossRatAttackTargetsPatch`（`AttackCommand.GetPossibleTargets` 后缀 → `TargetsFor`），
                    //   所以同一份「只有黑球机」的列表两边都生效，不需要再额外收窄。
                    await move.PerformMove(opponents);
                    if (diagThis)
                    {
                        try { hpAfter = opponents[0].CurrentHp; } catch { /* 忽略 */ }
                        string mods = "?", modAmount = "?";
                        try
                        {
                            var target = opponents[0];
                            var combat2 = target.CombatState;
                            var runState = combat2?.RunState;
                            if (combat2 != null && runState != null)
                            {
                                decimal m = MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(
                                    runState, combat2, target, rat, 9m, ValueProp.Move, null, null,
                                    MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All,
                                    MegaCrit.Sts2.Core.Entities.Cards.CardPreviewMode.None, out var modifiers);
                                modAmount = m.ToString("0.##");
                                mods = string.Join(",", (modifiers ?? Array.Empty<AbstractModel>())
                                    .Select(x => x == null ? "null" : x.Id.Entry));
                            }
                        }
                        catch (Exception ex) { mods = "err:" + ex.Message; }
                        Diag($"出手后：{opponents[0]?.Name} HP {hpBefore} → {hpAfter}（{move.Id}）；" +
                             $"ModifyDamage(9) = {modAmount}，改这笔的监听者 = [{mods}]；" +
                             $"鼠身上还有 DieForYou={SafeHasDieForYou(rat)} PetOwner={(rat.PetOwner != null)} 侧={rat.Side}；" +
                             $"实例#{SafeHash(opponents[0])} Player.Creature#{SafeHash(opponents[0]?.Player?.Creature)} " +
                             $"roster里 Players[0]={SafeHp4(opponents[0]?.CombatState?.Players)}");
                    }
                    try { monster.MoveStateMachine?.OnMovePerformed(move); } catch { /* 忽略 */ }
                    if (_driveLogs++ < 60)
                        Log($"双尾鼠出手 {move.Id} → 目标 {string.Join(",", opponents.Select(c => c?.Name))}" +
                            (rat.Side == CombatSide.Enemy ? "（已转阵营：只打带天选芝士的玩家）" : ""));
                }
            }
        }
        catch (Exception e) { Log("出手失败: " + e.Message); }
        finally { try { EnforceRatFacing(rat); } catch { /* 忽略 */ } }
    }

    /// <summary>
    /// 每帧调用（`BossFrameTick`）：给所有真人的双尾鼠宠物纠偏站位 + 朝向。
    /// v0.2.1534：原版对「本地玩家的宠物」只有**加进战斗那一次**摆位（`NCombatRoom.AddCreature`，
    /// 间距按**主人**立绘宽度算 ⇒ 3 只 72px 一挤就叠在一起）。这里每帧按**每只鼠自己的立绘宽度**
    /// 在屏幕坐标里重排。
    /// </summary>
    internal static void TickLayout()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            // ★ v0.2.1554：只摆弄我们自己的鼠（原版遭遇里的双尾鼠立绘/朝向一个字都不许动）。
            var all = ManagedRats(combat);
            if (all.Count == 0) return;
            if (_tickLogs++ < 3) Diag($"TickLayout 真的在跑（第 {_tickLogs} 次）场上双尾鼠 {all.Count} 只");
            bool anyHostile = false;
            foreach (var r in all) { try { if (r.Side == CombatSide.Enemy) { anyHostile = true; break; } } catch { /* 忽略 */ } }
            if (anyHostile && _nodeDiag++ < 8)
            {
                var room2 = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                var parts = new List<string>();
                foreach (var r in all)
                {
                    try
                    {
                        var nd = room2?.GetCreatureNode(r) as NCreature;
                        string pname = nd?.GetParent()?.Name.ToString() ?? "?";
                        parts.Add($"{r.Name}(Side={r.Side} 父={pname} pos={nd?.Position} gpos={nd?.GlobalPosition})");
                    }
                    catch (Exception ex) { parts.Add("err:" + ex.Message); }
                }
                Diag("节点现状：" + string.Join(" | ", parts));
            }
            foreach (var pl in RealPlayers(combat)) LayoutAlliedRats(pl);
            foreach (var r in all) { try { EnforceRatFacing(r); } catch { /* 忽略 */ } }
        }
        catch { /* 纯显示 */ }
    }
    private static int _tickLogs;
    private static int _nodeDiag;

    /// <summary>
    /// 双尾鼠的**站位与朝向**（用户 2026-12-21：「老鼠都叠在一起了，并且朝左。让它们分开站，不重叠，并且朝右」）。
    ///
    /// 反编译结论（v0.2.1534）：
    ///   · `_allyContainer` **没有镜像**（`AdjustCreatureScaleForAspectRatio` 里 `Scale = Vector2.One * num2`），
    ///     只是它自己在屏幕中线、子节点 X 为**负**（`PositionPlayersAndPets` 算 `0 - targetXPos`）⇒
    ///     **局部 X 越大越靠右**，跟屏幕一致；
    ///   · 但坐标要乘 `容器缩放 × SceneContainer 缩放`（相机缩放可能只有 0.6 左右）⇒ 我们在**局部**坐标里
    ///     写死的 72px 到屏幕上只剩 ~35px，而双尾鼠立绘本身一百多像素 ⇒ 看着就是叠在一起。
    ///   ⇒ 现在一律用**屏幕坐标**（`GlobalPosition`）+ **每只鼠自己的立绘屏幕宽度**排布，跨缩放/分辨率都稳。
    /// </summary>
    internal static void LayoutAlliedRats(Player? player)
    {
        try
        {
            var owner = player?.Creature;
            if (owner == null) return;
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;
            var ownerNode = room.GetCreatureNode(owner) as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
            if (ownerNode == null || !GodotObject.IsInstanceValid(ownerNode)) return;
            var pets = owner.Pets;
            if (pets == null) return;

            var rats = new List<(Creature pet, NCreature node, float w)>();
            foreach (var pet in pets)
            {
                if (pet == null || !pet.IsAlive || !IsRat(pet)) continue;
                if (pet.Side == CombatSide.Enemy) continue;         // 已转阵营的由敌方侧自己排
                var node = room.GetCreatureNode(pet) as NCreature;
                if (node == null || !GodotObject.IsInstanceValid(node)) continue;
                rats.Add((pet, node, NodeWidth(node)));
            }
            if (rats.Count == 0) return;

            float ownerX = ownerNode.GlobalPosition.X;
            float ownerY = ownerNode.GlobalPosition.Y;
            float ownerW = NodeWidth(ownerNode);
            if (!(ownerW > 1f)) ownerW = 120f;

            // 可用空间：从「主人立绘右边缘 + 18」到「屏幕中线 - 60」（再往右就压到敌人了）
            float limitX = ScreenCenterX(ownerNode) - 60f;
            float startX = ownerX + ownerW * 0.5f + 18f;
            if (startX < 40f) startX = 40f;
            float avail = limitX - startX;

            float gap = 16f;
            float sum = 0f;
            foreach (var r in rats) sum += r.w;
            if (rats.Count > 1 && sum + gap * (rats.Count - 1) > avail)
            {
                // 挤不下：先把间隔压到 4，还不够就整体按比例压缩宽度（只缩立绘，不动血条/名字）
                gap = Mathf.Max(4f, (avail - sum) / (rats.Count - 1));
                if (sum + gap * (rats.Count - 1) > avail)
                {
                    float k = Mathf.Max(0.45f, (avail - gap * (rats.Count - 1)) / Mathf.Max(1f, sum));
                    for (int i = 0; i < rats.Count; i++)
                    {
                        var (pet, node, w) = rats[i];
                        try { node.Visuals.Scale = new Vector2(k, 1f); } catch { /* 忽略 */ }
                        rats[i] = (pet, node, w * k);
                    }
                }
            }

            bool log = _layoutDiag++ < 6;
            if (log)
                Diag($"排位：主人 node={ownerNode.Name} gpos={ownerNode.GlobalPosition} 宽={ownerW:0} " +
                     $"父={ParentName(ownerNode)} 父缩放={ParentScaleX(ownerNode):0.000} " +
                     $"屏幕中线={ScreenCenterX(ownerNode):0} 可用宽={avail:0} 鼠数={rats.Count} 间隔={gap:0}");

            float x = startX;
            int idx = 0;
            foreach (var r in rats)
            {
                var node = r.node;
                float cx = x + r.w * 0.5f;
                var target = new Vector2(cx, ownerY + 10f);
                string before = log ? $"排位#{idx} 目标={target} 当前gpos={node.GlobalPosition} " +
                                      $"立绘宽={r.w:0} Visuals.Scale={SafeVisualScale(node)} " +
                                      $"Body={BodyName(node)} Body.Scale={SafeBodyScale(node)} " +
                                      $"净缩放X={GlobalScaleX(node):0.000}" : null;
                try
                {
                    if (node.GlobalPosition.DistanceTo(target) > 3f) node.GlobalPosition = target;
                }
                catch { /* 忽略 */ }
                if (log) Diag(before + $" ⇒ 写完 gpos={node.GlobalPosition}");
                EnforceRatFacing(r.pet);
                x = cx + r.w * 0.5f + gap;
                idx++;
            }
        }
        catch (Exception e) { if (_layoutLogs++ < 4) Log("双尾鼠排位失败: " + e.Message); }
    }

    private static int _layoutLogs;
    private static int _layoutDiag;

    /// <summary>这只双尾鼠节点的**立绘屏幕宽度**（局部 Bounds.Size.X × 全局缩放，负数取绝对值）。</summary>
    private static float NodeWidth(NCreature node)
    {
        try
        {
            var b = node.Visuals?.Bounds;
            if (b == null || !GodotObject.IsInstanceValid(b)) return 0f;
            float w = b.Size.X;
            float s = GlobalScaleX(node);
            if (!(s > 0.0001f)) s = 1f;
            return Mathf.Abs(w * s);
        }
        catch { return 0f; }
    }

    /// <summary>节点的**净（屏幕）缩放 X**：容器缩放 × SceneContainer 缩放 × 自身缩放。</summary>
    private static float GlobalScaleX(Node? n)
    {
        try
        {
            if (n is CanvasItem ci && GodotObject.IsInstanceValid(ci))
                return ci.GetGlobalTransformWithCanvas().Scale.X;
        }
        catch { /* 忽略 */ }
        return 1f;
    }

    /// <summary>屏幕中线（画布坐标）。</summary>
    private static float ScreenCenterX(Node? n)
    {
        try
        {
            if (n is CanvasItem ci && GodotObject.IsInstanceValid(ci))
            {
                var vp = ci.GetViewportRect().Size.X;
                if (vp > 1f) return vp * 0.5f;
            }
        }
        catch { /* 忽略 */ }
        return 960f;
    }

    private static string ParentName(Node? n)
    {
        try { return n?.GetParent()?.Name.ToString() ?? "null"; } catch { return "?"; }
    }

    private static float ParentScaleX(Node? n)
    {
        try { return GlobalScaleX(n?.GetParent()); } catch { return 1f; }
    }

    private static string SafeVisualScale(NCreature node)
    {
        try { return node.Visuals?.Scale.ToString() ?? "null"; } catch { return "?"; }
    }

    private static string BodyName(NCreature node)
    {
        try { var b = node.Body; return b == null ? "null" : b.Name.ToString(); } catch { return "?"; }
    }

    private static string SafeBodyScale(NCreature node)
    {
        try { var b = node.Body; return b == null ? "null" : b.Scale.ToString(); } catch { return "?"; }
    }

    /// <summary>节流诊断日志（只排障用，独立于主日志的 60 行上限）。</summary>
    private static void Diag(string message)
    {
        try
        {
            if (_diagLeft-- <= 0) return;
            Logger.Log("[CharBoss] 群起攻之·排位诊断：" + message);
        }
        catch { /* 忽略 */ }
    }
    private static int _diagLeft = 40;

    /// <summary>
    /// 双尾鼠的**朝向钉成朝右**（它们是玩家侧宠物，敌人在右手边）。
    ///
    /// ⚠ v0.2.1534 反编译 + 实机结论（这是 v0.2.1533「还是朝左」的根因）：
    ///   · 玩家侧容器 **不镜像**（`_allyContainer.Scale` 恒为正），原版也给玩家侧宠物翻过向；
    ///   · 双尾鼠是**敌方怪物立绘**（原版画的就是朝左），放到玩家侧**必须自己翻**；
    ///   · v0.2.1533 的写法 `Body.Scale.X = +|X|` 是**幂等空操作**（`Body.Scale.X` 本来就是正数）⇒
    ///     一行日志都没打、朝向一点没变（实机日志里确实找不到「双尾鼠朝向钉成朝右」）。
    ///   ⇒ 现在：**玩家侧 = 负数（朝右）**、**已转阵营（敌方侧）= 正数（朝左，保持原版）**。
    ///   **只改双尾鼠**（`IsRat`），其它宠物（奥斯提 / 瓦皮 / 别的模组）一个都不碰。
    /// </summary>
    internal static void EnforceRatFacing(Creature? rat)
    {
        try
        {
            if (rat == null || !IsRat(rat)) return;
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;
            var node = room.GetCreatureNode(rat) as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            var body = node.Body;
            if (body == null || !GodotObject.IsInstanceValid(body)) return;

            bool hostile = rat.Side == CombatSide.Enemy || rat.PetOwner == null;
            float wantSign = hostile ? 1f : -1f;          // 敌方侧朝左（原版画法）；玩家侧朝右（翻过去）
            var s = body.Scale;
            float want = wantSign * Math.Abs(s.X);
            if (Mathf.Abs(s.X) > 0.0001f && Math.Abs(s.X - want) <= 0.0001f) return;
            body.Scale = new Vector2(want, s.Y);
            if (_facingLogs++ < 12)
                Diag($"朝向：{(hostile ? "敌方侧朝左" : "玩家侧朝右")} {rat.Name} Body.Scale.X {s.X:0.000} → {want:0.000} " +
                     $"（Visuals.Scale={SafeVisualScale(node)} 净缩放X={GlobalScaleX(node):0.000}）");
        }
        catch (Exception e) { Log("朝向修正失败: " + e.Message); }
    }

    private static int _facingLogs;

    /// <summary>
    /// **双尾鼠死了就把尸体收掉**（用户 2026-12-21：「老鼠死后的尸体怎么不消失，是因为它现在被视为宠物吗？
    /// （只改老鼠别改其它宠物）」）。
    /// 根因：它们身上有「为你而死」（`DieForYouPower`），而那颗 power 的
    /// `ShouldCreatureBeRemovedFromCombatAfterDeath` 对**它的主人**返回 **false**
    /// （原版是留给奥斯提「死了还能复活」）⇒ 尸体留在场上。
    /// 这里只对双尾鼠：一死就 `RemoveCreature` + 从主人的 `_pets` 里摘掉。
    /// </summary>
    internal static void HookRatDeath(Creature rat)
    {
        try
        {
            if (rat == null || !IsRat(rat)) return;
            _managedRats.Add(rat);                      // 「本模组接管」记号（TakeTurn / CanSummon 两个补丁的闸门）
            if (!_deathHooked.Add(rat)) return;
            rat.Died += dead =>
            {
                try
                {
                    var combat = rat.CombatState;
                    try { RemoveFromOwnerPets(rat); } catch { /* 忽略 */ }
                    // ⚠ v0.2.1533 实测：**不能在死亡事件里立刻 `RemoveCreature`** ——
                    //   原版 `kill all` 是 `foreach (e in Enemies.ToList()) Kill(e)`，我们在循环里动名册
                    //   会把后面的目标跳过（实测 3 只只死了 1 只、另外 2 只还活着）。
                    //   ⇒ 延迟一下（`Cmd.Wait`）再收尸。
                    _ = DelayedCorpseCleanupAsync(rat);
                }
                catch (Exception e) { Log("死亡收尸异常: " + e.Message); }
            };
        }
        catch { /* 忽略 */ }
    }

    private static readonly HashSet<Creature> _deathHooked = new();
    private static int _deathLogs;
    /// <summary>延迟收尸：等原版那轮遍历走完再 `RemoveCreature`（立即移除会打断 `kill all` 之类的外层循环）。</summary>
    private static async Task DelayedCorpseCleanupAsync(Creature rat)
    {
        try
        {
            try { await MegaCrit.Sts2.Core.Commands.Cmd.Wait(0.35f); } catch { /* 忽略 */ }
            var combat = rat.CombatState;
            if (combat is CombatState cs)
            {
                try { cs.RemoveCreature(rat, false); } catch (Exception e) { Log("收尸失败: " + e.Message); }
            }
            // ★ v0.2.1543（用户 2026-12-22：「老鼠都死了怎么还显示意图？」「它们死了尸体应该清掉
            //   （是不是因为是宠物系统没有清尸体？）」）：
            //   光从**战斗名册**里摘掉是不够的 —— 立绘节点（`NCreature`）还在场上，它身上挂着
            //   意图图标（`IntentContainer`）⇒ 死了依然显示意图、也依然看得见尸体。
            //   这里把**节点**也收掉：先隐藏意图，再走原版 `NCombatRoom.RemoveCreatureNode`
            //   （把节点从 `_creatureNodes` 挪进 `_removingCreatureNodes`、等死亡动画），
            //   最后 `QueueFree` 兜底（宠物系统不会替我们收，原版那句
            //   `ShouldCreatureBeRemovedFromCombatAfterDeath` 对「为你而死」返回 false ⇒ 尸体留着）。
            int freed = 0;
            try
            {
                var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                if (room != null)
                {
                    var node = room.GetCreatureNode(rat);
                    if (node != null && GodotObject.IsInstanceValid(node))
                    {
                        try { node.IntentContainer.Visible = false; node.IntentContainer.Modulate = new Color(1, 1, 1, 0); }
                        catch { /* 忽略 */ }
                        try { room.RemoveCreatureNode(node); } catch { /* 忽略 */ }
                        try { node.QueueFree(); freed++; } catch { /* 忽略 */ }
                    }
                }
            }
            catch (Exception e) { Log("收尸（节点）失败: " + e.Message); }
            if (_deathLogs++ < 12)
                Log($"双尾鼠死亡 ⇒ 尸体已收掉（{rat.Name}，名册已摘、立绘节点{(freed > 0 ? "已 QueueFree" : "没找到/已释放")}）");
        }
        catch (Exception e) { Log("收尸异常: " + e.Message); }
    }
    // ═══════════════════════════════════════════════════════════════════
    // ② 行动时机：所有玩家回合结束后、所有敌方回合开始前
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>逐只双尾鼠跑一次原版 AI（`Creature.TakeTurn`）。</summary>
    internal static async Task DriveAsync(ICombatState? combat)
    {
        try
        {
            // ★★★ v0.2.1554：**只驱动我们自己接管的那几只**（原版普通遭遇 `TWO_TAILED_RATS_NORMAL`
            //   里的三只双尾鼠必须原封不动走原版，否则它们每回合会出手两次 = 玩家看到的「双倍伤害」）。
            var rats = ManagedRats(combat);
            if (rats.Count == 0) return;
            // ★ v0.2.1533（用户：「老鼠死后的尸体怎么不消失…只改老鼠别改其它宠物」）：
            //   除了死亡事件，这里再兜一道地扫：**每回合都把死了的双尾鼠收掉**
            //   （`Died` 万一不触发 / 宠物被别的路径杀死时也保证不留尸体；只碰我们自己的鼠）。
            try
            {
                foreach (var r in new List<Creature>(combat.Creatures))
                {
                    if (r == null || r.IsAlive || !IsManagedRat(r)) continue;
                    try { RemoveFromOwnerPets(r); } catch { /* 忽略 */ }
                    try { if (combat is CombatState cs0) cs0.RemoveCreature(r, false); } catch { /* 忽略 */ }
                    // ★ v0.2.1543：立绘节点 + 意图图标也要一起收（同 DelayedCorpseCleanupAsync）
                    try
                    {
                        var room0 = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                        var n0 = room0?.GetCreatureNode(r);
                        if (n0 != null && GodotObject.IsInstanceValid(n0))
                        {
                            try { n0.IntentContainer.Visible = false; } catch { /* 忽略 */ }
                            try { room0!.RemoveCreatureNode(n0); } catch { /* 忽略 */ }
                            try { n0.QueueFree(); } catch { /* 忽略 */ }
                        }
                    }
                    catch { /* 忽略 */ }
                    if (_deathLogs++ < 12) Log($"兜底收尸：{r.Name} 已死 ⇒ 名册 + 立绘节点一起移除");
                }
            }
            catch { /* 忽略 */ }
            foreach (var rat in rats)
            {
                try
                {
                    // ⚠ 用户 2026-12-21：「这老鼠怎么死了还行动」⇒ 血量已经 ≤ 0 的（死亡动画/收尸还没走完）一律不再出手
                    if (rat == null || !rat.IsAlive) continue;
                    int hpNow = 0;
                    try { hpNow = rat.CurrentHp; } catch { hpNow = 1; }
                    if (hpNow <= 0) continue;
                    if (rat.Monster == null) continue;
                    var move = "?";
                    try { move = rat.Monster.NextMove?.Id ?? "?"; } catch { /* 忽略 */ }
                    if (_driveLogs++ < 40)
                        Log($"行动：双尾鼠（{(rat.Side == CombatSide.Enemy || rat.PetOwner == null ? "敌方" : "玩家侧宠物")}）出手 {move}");
                    try { _turnsSeen[rat] = (_turnsSeen.TryGetValue(rat, out var seen) ? seen : 0) + 1; } catch { /* 忽略 */ }
                    await PerformRatMoveAsync(rat, combat);
                    try { foreach (var pl in RealPlayers(combat)) LayoutAlliedRats(pl); } catch { /* 忽略 */ }
                }
                catch (Exception e) { Log("单只双尾鼠行动失败: " + e.Message); }
            }
        }
        catch (Exception e) { Log("驱动双尾鼠失败: " + e.Message); }
    }

    // ═══════════════════════════════════════════════════════════════════
    // ③ 黑球机死亡：有天选芝士 ⇒ 转阵营；没人有 ⇒ 消失
    // ═══════════════════════════════════════════════════════════════════

    internal static async Task OnBossDiedAsync(CharBossMonster? boss, PlayerChoiceContext? ctx)
    {
        try
        {
            var combat = boss?.Creature?.CombatState;
            if (combat == null) return;
            // ★ v0.2.1554：只收我们自己的鼠（别把原版遭遇里的双尾鼠拿来转阵营/消失）。
            var rats = ManagedRats(combat);
            if (rats.Count == 0) { Log("她倒下了，但场上没有双尾鼠"); return; }

            var reals = RealPlayers(combat).ToList();
            var cheesePlayers = reals.Where(HasCheese).ToList();
            try
            {
                var relicNames = new List<string>();
                foreach (var p in reals)
                {
                    var rs = p.Relics;
                    if (rs == null) continue;
                    foreach (var r in rs)
                    {
                        if (r == null) continue;
                        string e; try { e = r.Id.Entry; } catch { continue; }
                        if (e.IndexOf("CHEESE", StringComparison.OrdinalIgnoreCase) >= 0) relicNames.Add(p.Creature?.Name + ":" + e);
                    }
                }
                Log($"死亡结算诊断：真人玩家 {reals.Count} 位（{string.Join(",", reals.Select(PlayerName))}），" +
                    $"带天选芝士的 {cheesePlayers.Count} 位；玩家身上含 CHEESE 的遗物 = [{string.Join(",", relicNames)}]");
            }
            catch { /* 纯诊断 */ }
            if (cheesePlayers.Count == 0)
            {
                // 没人有天选芝士 ⇒ 直接消失
                // ★★★ v0.2.1561（玩家 2026-12-22 联机不同步，godot.log 的 STATE DUMP 实证）：
                //   **这一支必须全程同步、一个 await 都不许有**。
                //   以前这里 `await RemoveRatAsync(...)`，而它第一句就是 `await PowerCmd.Remove(p)` ——
                //   反编译 `PowerCmd.Remove` = `power.RemoveInternal(); await Cmd.CustomScaledWait(0.2f, 0.4f); await power.AfterRemoved(...)`
                //   ⇒ **真有 0.2~0.4 秒的等待** ⇒ 房主和客人醒来的时刻不同，而游戏的校验和是「这个动作执行完」就取的
                //   ⇒ 实机两边状态：房主 = 少了 1 只鼠（另 1 只已摘 DieForYou/PetDebuffImmunity），
                //     客人 = 还是 2 只鼠（1 只摘了 power、1 只原封不动）⇒ `Checksum ID 53 doesn't match`。
                int gone = 0;
                foreach (var rat in rats)
                {
                    try
                    {
                        RemoveRatSync(combat, rat);
                        gone++;
                    }
                    catch (Exception e) { Log("移除双尾鼠失败: " + e.Message); }
                }
                Log($"她倒下了、没有玩家带天选芝士 ⇒ {gone} 只双尾鼠直接消失（同步完成）");
                return;
            }

            int flipped = 0;
            // ★★ v0.2.1534（这是 v0.2.1533 实机「一只接一只消失 + 战斗卡住」的根因）：
            //   原版 `CombatManager.IsCombatEnding` = 「`Enemies` 里还有没有活着的 primary 敌人」。
            //   她的 `Died` 事件回调是**先**跑的（实机日志顺序：先「转阵营后把立绘挪到敌方侧」，
            //   再「DEFECT_BOSS 已死：移除 0 只装饰性随从」，最后「数据记录…win」「战斗结束」），
            //   但 `StripPetPowersAsync` 里第一个 `await` 就把我们让出去了 ⇒ 原版立刻判定
            //   「敌人全死」⇒ 结算、拆房间 ⇒ 3 只双尾鼠被**一只接一只**摘掉（用户看到的就是这个），
            //   后面两只的转阵营是在已经拆掉的房间里做的（日志 `死亡结算异常:` 空消息）。
            //   ⇒ 现在**先把名册/侧别同步翻完**（一个 await 都不许有），再慢慢清 power。
            foreach (var rat in rats)
            {
                try
                {
                    if (DetachToEnemySync(combat, rat)) flipped++;
                }
                catch (Exception e) { Log("同步转阵营失败: " + e.Message); }
            }
            Log($"她倒下了、[{string.Join(",", cheesePlayers.Select(p => PlayerName(p)))}] 身上有天选芝士 " +
                $"⇒ {flipped} 只双尾鼠已**同步**翻到敌方名册（抢在原版「战斗结束」判定之前）");
            int fi = 0;
            foreach (var rat in rats)
            {
                try { await FinishFlipAsync(combat, rat, ctx, fi++); }
                catch (Exception e) { Log("转阵营收尾失败: " + e.Message); }
            }
            Log($"转阵营收尾完成（清掉三颗宠物 power、节点挪进敌方容器、意图按持芝士玩家重掷）");
        }
        catch (Exception e) { Log("死亡结算失败: " + e.Message); }
    }

    /// <summary>
    /// 把一只双尾鼠宠物彻底摘出战斗（没人带天选芝士时用）。
    /// ★ v0.2.1561：**全同步**（联机不同步的修法）—— 见 <see cref="OnBossDiedAsync"/> 里的说明。
    /// </summary>
    private static void RemoveRatSync(ICombatState combat, Creature rat)
    {
        try { StripPetPowersSync(rat); } catch { /* 忽略 */ }
        try { RemoveFromOwnerPets(rat); } catch { /* 忽略 */ }   // ⚠ 必须在 PetOwner 置空**之前**读它
        try { rat.PetOwner = null; } catch { /* 忽略 */ }
        // ★ v0.2.1623（用户 2026-12-25 联机实测：「黑球机死后我方的老鼠没有消失」）：
        //   以前这里只把鼠从**战斗名册**里摘掉（`RemoveCreature`），**立绘节点（`NCreature`）没动**
        //   ⇒ 名册里已经没有它，`DriveAsync` 那两道「死了才收尸」的地扫也扫不到（它是**活着被移除**的，
        //   `IsAlive` 还是 true）⇒ 画面上的两只老鼠一直杵在那里直到整场战斗结束。
        //   现在跟 `DelayedCorpseCleanupAsync` 一样把节点也收掉（这一步**必须同步**，见上面的联机说明）。
        try { RemoveRatNode(rat); } catch { /* 忽略 */ }
        try
        {
            if (combat is CombatState cs) cs.RemoveCreature(rat, false);
        }
        catch (Exception e) { Log("RemoveCreature 失败: " + e.Message); }
    }

    /// <summary>
    /// 把一只双尾鼠的**立绘节点**也收掉（隐藏意图图标 → 原版 `NCombatRoom.RemoveCreatureNode` → `QueueFree`）。
    /// v0.2.1623：从 `DelayedCorpseCleanupAsync` 里抽出来的共用实现（那只负责「死了收尸」，
    /// 这里给「活着被移除（黑球机倒下、没人带芝士）」用）。纯同步、不 await。
    /// </summary>
    private static bool RemoveRatNode(Creature rat)
    {
        try
        {
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return false;
            var node = room.GetCreatureNode(rat);
            if (node == null || !GodotObject.IsInstanceValid(node)) return false;
            try { node.IntentContainer.Visible = false; node.IntentContainer.Modulate = new Color(1, 1, 1, 0); }
            catch { /* 忽略 */ }
            try { room.RemoveCreatureNode(node); } catch { /* 忽略 */ }
            try { node.QueueFree(); return true; } catch { /* 忽略 */ }
        }
        catch (Exception e) { Log("收立绘节点失败: " + e.Message); }
        return false;
    }

    /// <summary>
    /// 转阵营的**同步**部分：摘 pets、置空 PetOwner、翻侧别、把名册从 `_allies` 搬到 `_enemies`、
    /// 按「持天选芝士的玩家」重掷意图。返回 true = 这一只确实被翻过去了。
    /// ⚠ 里面**一个 await 都不许有** —— 必须抢在原版 `IsCombatEnding` 判定之前完成。
    /// </summary>
    private static bool DetachToEnemySync(ICombatState combat, Creature rat)
    {
        try
        {
            if (rat == null || !rat.IsAlive) return false;
            if (rat.Side == CombatSide.Enemy && rat.PetOwner == null) return false;   // 已经翻过了
            FlipToEnemyCore(combat, rat);
            return true;
        }
        catch (Exception e) { Log("同步翻名册失败: " + e.Message); return false; }
    }

    /// <summary>转阵营本体（同步）：摘 pets、翻侧别、搬名册、重掷意图。</summary>
    private static void FlipToEnemyCore(ICombatState combat, Creature rat)
    {
        // ★ v0.2.1534：**同步**部分（一个 await 都不许有）—— 抢在原版「战斗结束」判定之前
        //   把侧别 / 名册翻过去，否则战斗会先结算、房间被拆（见 `OnBossDiedAsync` 里的注释）。
        //   ⚠ `RemoveFromOwnerPets` 要读 `rat.PetOwner`，必须在置空**之前**调。
        try { RemoveFromOwnerPets(rat); } catch { /* 忽略 */ }
        try { rat.PetOwner = null; } catch { /* 忽略 */ }

        // `Creature.Side` 是只读属性（`<Side>k__BackingField`）⇒ 反射改；名册从 `_allies` 搬到 `_enemies`
        SetSide(rat, CombatSide.Enemy);
        MoveInRoster(combat, rat, toAllies: false);

        // ★ v0.2.1534：**故意不再清 `SpawnedThisTurn`**。
        //   原版敌方回合是 `enemy.TakeTurn() → if (!Monster.SpawnedThisTurn) PerformMove()`，而
        //   `PerformMove` 把目标**写死**成 `combatState.PlayerCreatures`（全体玩家）—— 用户口径是
        //   「多人时只打带天选芝士的玩家」⇒ 让它们留在 true（＝本回合刚召唤的），原版就跳过它们，
        //   由我们自己的 `DriveAsync` 用 `TargetsFor` 精确选靶（在「玩家回合结束 → 敌方回合开始」之间）。
        SetSpawnedThisTurn(rat, true);

        try { rat.Monster?.RollMove(TargetsFor(rat, combat)); } catch { /* 忽略 */ }
        try { combat.SortEnemiesBySlotName(); } catch { /* 忽略 */ }
        Log($"{rat.Name} 已翻到敌方侧（Side={rat.Side}，意图={SafeNextMove(rat)}）");
    }

    /// <summary>
    /// 转阵营的**收尾**：清三颗宠物 power（★ v0.2.1561 改成**同步**）+ 把立绘节点挪进敌方容器（纯视觉）。
    /// 放在同步翻名册之后跑（那时候「战斗还会继续」已经是既定事实了）。
    /// </summary>
    private static Task FinishFlipAsync(ICombatState combat, Creature rat, PlayerChoiceContext? ctx, int index)
    {
        try { StripPetPowersSync(rat); } catch { /* 忽略 */ }
        MoveNodeToEnemySide(rat, index);
        EnforceRatFacing(rat);      // 敌方侧 = 朝左（原版怪物画法）
        return Task.CompletedTask;
    }

    private static string SafeNextMove(Creature rat)
    {
        try { return rat.Monster?.NextMove?.Id ?? "?"; } catch { return "?"; }
    }

    /// <summary>反射写 `MonsterModel._spawnedThisTurn`（`SpawnedThisTurn` 是只读属性）。</summary>
    private static void SetSpawnedThisTurn(Creature rat, bool value)
    {
        try
        {
            var sf = typeof(MonsterModel).GetField("_spawnedThisTurn", BindingFlags.Instance | BindingFlags.NonPublic);
            if (sf != null && rat.Monster != null) sf.SetValue(rat.Monster, value);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 转阵营后把**节点**挪到敌方一侧（用户实测：名册翻过去了，但立绘还站在玩家旁边）。
    ///
    /// ⚠ v0.2.1534 改正：玩家侧/敌方侧**不是镜像**关系（两个容器缩放都为正、都在屏幕中线，
    ///   区别只是子节点 X 的**符号**：玩家 `0 - targetXPos` 为负、敌人 `+val` 为正）⇒
    ///   v0.2.1533 那句 `x = 1920 - x` 算出来的 2424 是**屏幕外**（实机日志 `x -504 → 2424`）。
    ///   现在照原版 `NCombatRoom.AddCreature` 的做法：**Reparent 到敌方容器**，再用原版
    ///   `PositionEnemies` 的公式（`150 + 序号*(宽+70)`）摆位。
    /// </summary>
    private static void MoveNodeToEnemySide(Creature? rat, int index = -1)
    {
        try
        {
            if (rat == null) return;
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;
            var node = room.GetCreatureNode(rat) as NCreature;
            if (node == null || !GodotObject.IsInstanceValid(node)) return;

            var container = typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom)
                .GetField("_enemyContainer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(room) as Control;
            if (container == null || !GodotObject.IsInstanceValid(container))
            {
                Log("找不到敌方容器 ⇒ 立绘留在原位（只影响观感）");
                return;
            }
            if (node.GetParent() != container)
            {
                try { node.Reparent(container); }
                catch (Exception e) { Log("Reparent 到敌方容器失败: " + e.Message); }
            }
            // 原版 PositionEnemies 的公式（局部坐标，敌方容器在屏幕中线、X 为正）
            float w = 140f;
            try { w = node.Visuals?.Bounds?.Size.X ?? 140f; } catch { /* 忽略 */ }
            if (!(w > 1f)) w = 140f;
            int idx = index >= 0 ? index : 0;
            node.Position = new Vector2(150f + idx * (w + 70f) + w * 0.5f, 200f);
            Log($"转阵营后把 {rat.Name} 的立绘挪进敌方容器（局部 pos={node.Position}）");
        }
        catch (Exception e) { Log("挪位失败: " + e.Message); }
    }

    /// <summary>
    /// 清掉三颗宠物 power：为你而死 / 无瑕 / 护卫。★ v0.2.1561：**同步版**（联机不同步的修法）。
    ///
    /// 为什么不用 `await PowerCmd.Remove(p)`：反编译它 =
    /// <code>
    /// power.RemoveInternal();                       // ← 只有这一句是真的改状态
    /// await Cmd.CustomScaledWait(0.2f, 0.4f);      // ← 纯表演，但有 0.2~0.4 秒真实等待
    /// await power.AfterRemoved(power.Owner);
    /// </code>
    /// 我们以前是 fire-and-forget（`Died` 事件回调里 `_ = OnBossDiedAsync(...)`）⇒ 房主和客人清 power
    /// 的时刻不一样，而游戏在「这个动作执行完」就取校验和 ⇒ 实机 `Checksum ID 53 doesn't match`
    /// （STATE DUMP：房主 1 只鼠、客人 2 只鼠）。现在只调同步的 `RemoveInternal()`。
    /// </summary>
    private static void StripPetPowersSync(Creature rat)
    {
        try
        {
            var powers = new List<PowerModel>(rat.Powers ?? new List<PowerModel>());
            foreach (var p in powers)
            {
                if (p == null) continue;
                string n = p.GetType().Name;
                // ⚠ v0.2.1534：「护卫」在本模组里是 **`PetOrbGuardPower`**（不是原版 `GuardedPower`）。
                //   实机日志证据：转阵营后的 `死亡诊断` 里 `powers=[PET_ORB_GUARD_POWER]` 还在
                //   ⇒ 以前只会摘 DieForYou / PetDebuffImmunity，护卫一颗没摘。两个名字都认。
                if (n != "DieForYouPower" && n != "PetDebuffImmunityPower"
                    && n != "GuardedPower" && n != "PetOrbGuardPower") continue;
                try
                {
                    p.RemoveInternal();
                    Log($"移除 {rat.Name} 身上的 {n}（同步）");
                }
                catch (Exception e) { Log($"移除 {n} 失败: {e.Message}"); }
            }
        }
        catch (Exception e) { Log("清宠物 power 失败: " + e.Message); }
    }

    /// <summary>把它从主人的 `PlayerCombatState._pets` 里摘掉（`GetPet` 不该再返回它）。</summary>
    private static void RemoveFromOwnerPets(Creature rat)
    {
        try
        {
            var owner = rat.PetOwner;
            if (owner == null) return;
            var pcs = owner.PlayerCombatState;
            if (pcs == null) return;
            var f = pcs.GetType().GetField("_pets", BindingFlags.Instance | BindingFlags.NonPublic);
            if (f?.GetValue(pcs) is IList pets) pets.Remove(rat);
        }
        catch { /* 忽略 */ }
    }

    // ═══════════════════════════════════════════════════════════════════
    // ④ 呼唤同伴：原版把它加进「敌方」，这里翻成玩家的宠物
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>这只刚被 `CreatureCmd.Add` 加进来的双尾鼠，要不要翻成玩家宠物？</summary>
    internal static bool NeedPetConversion(Creature? rat)
    {
        try
        {
            if (rat == null || !IsRat(rat)) return false;
            var combat = rat.CombatState;
            if (combat == null) return false;
            if (rat.PetOwner != null) return false;                 // 已经是宠物了
            // 本场是黑球机（带「群起攻之」）且还没转阵营
            bool pack = false;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                if (c.GetPower<BossRatPackPower>() != null) { pack = true; break; }
            }
            return pack;
        }
        catch { return false; }
    }

    /// <summary>把刚召唤出来的双尾鼠翻成玩家的宠物（并补「为你而死」）。</summary>
    internal static async Task ConvertNewRatToPetAsync(Creature rat)
    {
        try
        {
            var combat = rat.CombatState;
            if (combat == null) return;

            // 主人：优先「已经有双尾鼠宠物」的那位；否则第一位真人玩家
            Player? owner = null;
            foreach (var p in RealPlayers(combat))
            {
                var pets = p.Creature?.Pets;
                if (pets != null)
                {
                    foreach (var pet in pets)
                    {
                        if (IsRat(pet)) { owner = p; break; }
                    }
                }
                if (owner != null) break;
                owner ??= p;
            }
            if (owner == null) { Log("新同伴找不到主人 ⇒ 留在敌方"); return; }

            try { rat.PetOwner = owner; } catch { /* 忽略 */ }
            try { owner.PlayerCombatState?.AddPetInternal(rat); } catch (Exception e) { Log("AddPetInternal 失败: " + e.Message); }
            SetSide(rat, CombatSide.Player);
            MoveInRoster(combat, rat, toAllies: true);
            try { await PowerCmd.Apply<DieForYouPower>(new ThrowingPlayerChoiceContext(), rat, 1m, null, null); }
            catch (Exception e) { Log("新同伴「为你而死」失败: " + e.Message); }

            string hp = "?";
            try { hp = $"{rat.CurrentHp}/{rat.MaxHp}"; } catch { /* 忽略 */ }
            Log($"呼唤同伴：新双尾鼠成为 {PlayerName(owner)} 的宠物（血量 {hp}，无瑕/护卫由现有宠物流程自动补）");
        }
        catch (Exception e) { Log("同伴转宠物异常: " + e.Message); }
    }

    /// <summary>反射改 `Creature.Side`（只读属性，靠 backing field）。</summary>
    private static void SetSide(Creature rat, CombatSide side)
    {
        try
        {
            var f = typeof(Creature).GetField("<Side>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            f?.SetValue(rat, side);
        }
        catch (Exception e) { Log("翻侧失败: " + e.Message); }
    }

    /// <summary>名册搬运：`_allies` ⇄ `_enemies`。</summary>
    private static void MoveInRoster(ICombatState combat, Creature rat, bool toAllies)
    {
        try
        {
            var t = combat.GetType();
            var allies = t.GetField("_allies", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(combat) as IList;
            var enemies = t.GetField("_enemies", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(combat) as IList;
            if (toAllies)
            {
                if (enemies != null) enemies.Remove(rat);
                if (allies != null && !allies.Contains(rat)) allies.Add(rat);
            }
            else
            {
                if (allies != null) allies.Remove(rat);
                if (enemies != null && !enemies.Contains(rat)) enemies.Add(rat);
            }
        }
        catch (Exception e) { Log("改战斗名册失败: " + e.Message); }
    }

    // ═══════════════════════════════════════════════════════════════════
    // ⑤ 承伤优先级：瓦皮 ＞ 双尾鼠 ＞ 奥斯提（前缀挂在 Hook.ModifyUnblockedDamageTarget）
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 这只宠物是不是「瓦皮」（按类型名查：`WuppysLoyaltyPower` 只有 0.113+ 才有，不能写 `typeof`）。
    /// </summary>
    private static bool HasWuppyLoyalty(Creature? pet)
    {
        try
        {
            if (pet?.Powers == null) return false;
            foreach (var p in pet.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name == "WuppysLoyaltyPower") return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
    /// <summary>
    /// 挑一只替 <paramref name="target"/> 承伤的双尾鼠（同一主人优先）。
    /// 返回 null = 这次不该由双尾鼠顶（此时交回原版链路）。
    /// </summary>
    internal static Creature? PickRatFor(Creature? target, ValueProp props)
    {
        try
        {
            if (target == null || target.Monster != null) return null;       // 只对真人玩家
            if (target.Player == null) return null;
            if (!props.IsPoweredAttack()) return null;                        // 与「为你而死」同口径

            // 瓦皮优先（有瓦皮就先让瓦皮顶）
            foreach (var pet in target.Pets ?? (IReadOnlyList<Creature>)Array.Empty<Creature>())
            {
                if (pet == null || !pet.IsAlive || !pet.IsHittable) continue;
                if (HasWuppyLoyalty(pet)) return null;   // 瓦皮优先（按类型名查，0.111 里没有这颗 power）
            }

            foreach (var pet in target.Pets ?? (IReadOnlyList<Creature>)Array.Empty<Creature>())
            {
                if (pet == null || !pet.IsAlive || !pet.IsHittable) continue;
                if (!IsRat(pet)) continue;
                if (pet.GetPower<DieForYouPower>() == null) continue;
                return pet;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
