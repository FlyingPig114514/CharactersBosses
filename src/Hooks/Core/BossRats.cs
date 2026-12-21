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
    /// <summary>战斗开始时给每位玩家几只双尾鼠（用户：3 只）。</summary>
    internal const int Count = 3;

    /// <summary>「天选芝士」的原版遗物 entry。</summary>
    private const string CheeseEntry = "CHOSEN_CHEESE";

    private static int _logs;
    private static int _driveLogs;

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
            int total = 0;
            foreach (var player in RealPlayers(combat))
            {
                for (int i = 0; i < Count; i++)
                {
                    var pet = await AddRatAsync(player, ctx);
                    if (pet != null) total++;
                }
            }
            if (total > 0)
                Log($"战斗开始：为玩家们召唤了 {total} 只双尾鼠（宠物；为你而死 + 无瑕 + 护卫）");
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
            try { await PowerCmd.Apply<DieForYouPower>(ctx ?? new ThrowingPlayerChoiceContext(), pet, 1m, null, null); }
            catch (Exception e) { Log("「为你而死」发放失败: " + e.Message); }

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

    /// <summary>场上所有还活着的双尾鼠（宠物侧 + 已转阵营的都算）。</summary>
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
                    var targets = combat?.GetOpponentsOf(rat);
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
                var opponents = combat?.GetOpponentsOf(rat);
                if (move != null && opponents != null && opponents.Count > 0)
                {
                    await move.PerformMove(opponents);
                    try { monster.MoveStateMachine?.OnMovePerformed(move); } catch { /* 忽略 */ }
                    if (_driveLogs++ < 60) Log($"双尾鼠出手 {move.Id} → 目标 {string.Join(",", opponents.Select(c => c?.Name))}");
                }
            }
        }
        catch (Exception e) { Log("出手失败: " + e.Message); }
        finally { try { EnforceRatFacing(rat); } catch { /* 忽略 */ } }
    }

    /// <summary>
    /// 每帧调用（`BossFrameTick`）：给所有真人的双尾鼠宠物纠偏站位 + 朝向。
    /// 原版对「本地玩家的宠物」每帧都会重算位置（只按一只宠物算）⇒ 我们写一次立刻被盖掉。
    /// </summary>
    internal static void TickLayout()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            if (AllRats(combat).Count == 0) return;
            foreach (var pl in RealPlayers(combat)) LayoutAlliedRats(pl);
        }
        catch { /* 纯显示 */ }
    }
    /// <summary>
    /// 双尾鼠的**站位与朝向**（用户 2026-12-21：「老鼠都叠在一起了，并且朝左。让它们分开站，不重叠，并且朝右」）。
    /// 原版只给「主人 + 一只宠物」算过相对位置 ⇒ 3 只宠物会叠在同一点。
    /// 这里按序号把它们在**主人右侧**依次排开（间隔 72px），并把立绘翻成朝右；只碰 `IsRat`。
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
            var basePos = ownerNode.Position;
            int idx = 0;
            foreach (var pet in pets)
            {
                if (pet == null || !pet.IsAlive || !IsRat(pet)) continue;
                var node = room.GetCreatureNode(pet) as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
                if (node == null || !GodotObject.IsInstanceValid(node)) { idx++; continue; }
                var target = new Vector2(basePos.X + 96f + idx * 72f, basePos.Y);
                try
                {
                    if (node.Position.DistanceTo(target) > 4f) node.Position = target;
                }
                catch { /* 忽略 */ }
                EnforceRatFacing(pet);
                idx++;
            }
        }
        catch (Exception e) { if (_layoutLogs++ < 4) Log("双尾鼠排位失败: " + e.Message); }
    }

    private static int _layoutLogs;
    /// <summary>
    /// 双尾鼠的**朝向钉成朝右**（它们是玩家侧宠物，敌人在右手边）。
    /// 原版只有「主人 + 全部宠物一起翻」（`SurroundedPower.FaceDirection`）⇒ 当宠物在玩家侧时会被翻成朝左。
    /// **只改双尾鼠**（`IsRat`），其它宠物（奥斯提 / 瓦皮 / 别的模组）一个都不碰。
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
            var s = body.Scale;
            float want = Math.Abs(s.X);
            if (Mathf.Abs(s.X) > 0.0001f && Mathf.Abs(s.X - want) <= 0.0001f) return;
            body.Scale = new Vector2(want, s.Y);
            if (_facingLogs++ < 12)
                Log($"双尾鼠朝向钉成朝右: {rat.Name} Scale.X {s.X:0.000} → {want:0.000}");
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
            if (_deathLogs++ < 12) Log($"双尾鼠死亡 ⇒ 尸体已收掉（{rat.Name}）");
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
            var rats = AllRats(combat);
            if (rats.Count == 0) return;
            // ★ v0.2.1533（用户：「老鼠死后的尸体怎么不消失…只改老鼠别改其它宠物」）：
            //   除了死亡事件，这里再兜一道地扫：**每回合都把死了的双尾鼠收掉**
            //   （`Died` 万一不触发 / 宠物被别的路径杀死时也保证不留尸体；只碰 `IsRat`）。
            try
            {
                foreach (var r in new List<Creature>(combat.Creatures))
                {
                    if (r == null || r.IsAlive || !IsRat(r)) continue;
                    try { RemoveFromOwnerPets(r); } catch { /* 忽略 */ }
                    try { if (combat is CombatState cs0) cs0.RemoveCreature(r, false); } catch { /* 忽略 */ }
                    if (_deathLogs++ < 12) Log($"兜底收尸：{r.Name} 已死 ⇒ 从战斗里移除");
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
                        Log($"行动：双尾鼠（{(rat.PetOwner != null ? "玩家侧宠物" : "敌方")}）出手 {move}");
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
            var rats = AllRats(combat);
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
                int gone = 0;
                foreach (var rat in rats)
                {
                    try
                    {
                        await RemoveRatAsync(combat, rat);
                        gone++;
                    }
                    catch (Exception e) { Log("移除双尾鼠失败: " + e.Message); }
                }
                Log($"她倒下了、没有玩家带天选芝士 ⇒ {gone} 只双尾鼠直接消失");
                return;
            }

            int flipped = 0;
            foreach (var rat in rats)
            {
                try
                {
                    if (rat.PetOwner == null) continue;          // 已经在敌方了
                    await FlipToEnemyAsync(combat, rat, ctx);
                    flipped++;
                }
                catch (Exception e) { Log("转阵营失败: " + e.Message); }
            }
            Log($"她倒下了、[{string.Join(",", cheesePlayers.Select(p => PlayerName(p)))}] 身上有天选芝士 " +
                $"⇒ {flipped} 只双尾鼠立刻转阵营（血量/意图不变，宠物 power 已移除）");
        }
        catch (Exception e) { Log("死亡结算失败: " + e.Message); }
    }

    /// <summary>把一只双尾鼠宠物彻底摘出战斗（没人带天选芝士时用）。</summary>
    private static async Task RemoveRatAsync(ICombatState combat, Creature rat)
    {
        try { await StripPetPowersAsync(rat); } catch { /* 忽略 */ }
        try { RemoveFromOwnerPets(rat); } catch { /* 忽略 */ }   // ⚠ 必须在 PetOwner 置空**之前**读它
        try { rat.PetOwner = null; } catch { /* 忽略 */ }
        try
        {
            if (combat is CombatState cs) cs.RemoveCreature(rat, false);
        }
        catch (Exception e) { Log("RemoveCreature 失败: " + e.Message); }
        
    }

    /// <summary>转阵营：摘 pets、清三颗宠物 power、翻到敌方侧、登记进 `_enemies`。</summary>
    private static async Task FlipToEnemyAsync(ICombatState combat, Creature rat, PlayerChoiceContext? ctx)
    {
        try { await StripPetPowersAsync(rat); } catch { /* 忽略 */ }
        try { RemoveFromOwnerPets(rat); } catch { /* 忽略 */ }   // ⚠ 必须在 PetOwner 置空**之前**读它
        try { rat.PetOwner = null; } catch { /* 忽略 */ }

        // `Creature.Side` 是只读属性（`<Side>k__BackingField`）⇒ 反射改；名册从 `_allies` 搬到 `_enemies`
        SetSide(rat, CombatSide.Enemy);
        MoveInRoster(combat, rat, toAllies: false);
        try { rat.Monster?.OnSideSwitch(); } catch { /* 忽略 */ }
        // ★ 转阵营后要让**原版敌方回合**真的驱动它：`Creature.TakeTurn()` 里有闸门
        //   `if (!Monster.SpawnedThisTurn) await Monster.PerformMove();`，而宠物的 SpawnedThisTurn
        //   一直是 true（没人替它清）⇒ 必须手动清掉，否则它们被当成「本回合刚召唤的」永远不出手
        try
        {
            // `SpawnedThisTurn` 是只读属性（`_spawnedThisTurn` 私有字段）⇒ 反射清掉
            var sf = typeof(MonsterModel).GetField("_spawnedThisTurn", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (sf != null && rat.Monster != null) sf.SetValue(rat.Monster, false);
        }
        catch { /* 忽略 */ }
        try { rat.Monster?.RollMove(combat.GetOpponentsOf(rat)); } catch { /* 忽略 */ }
        try { combat.SortEnemiesBySlotName(); } catch { /* 忽略 */ }
        MirrorNodeToEnemySide(rat);
    }

    /// <summary>
    /// 转阵营后把**节点**挪到敌方一侧（用户实测：名册翻过去了，但立绘还站在玩家旁边）。
    /// 玩家侧在左、敌方侧在右，两边基本镜像 ⇒ 以父容器宽度做 X 镜像（只碰双尾鼠）。
    /// </summary>
    private static void MirrorNodeToEnemySide(Creature? rat)
    {
        try
        {
            if (rat == null) return;
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;
            var node = room.GetCreatureNode(rat) as MegaCrit.Sts2.Core.Nodes.Combat.NCreature;
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            var vp = node.GetViewportRect().Size.X;
            if (!(vp > 1f)) return;
            var pos = node.Position;
            node.Position = new Vector2(vp - pos.X, pos.Y);
            Log($"转阵营后把 {rat.Name} 的立绘挪到敌方侧（x {pos.X:0} → {node.Position.X:0}）");
        }
        catch (Exception e) { Log("挪位失败: " + e.Message); }
    }

    /// <summary>清掉三颗宠物 power：为你而死 / 无瑕 / 护卫。</summary>
    private static async Task StripPetPowersAsync(Creature rat)
    {
        try
        {
            var powers = new List<PowerModel>(rat.Powers ?? new List<PowerModel>());
            foreach (var p in powers)
            {
                if (p == null) continue;
                string n = p.GetType().Name;
                if (n != "DieForYouPower" && n != "PetDebuffImmunityPower" && n != "GuardedPower") continue;
                try
                {
                    await PowerCmd.Remove(p);
                    Log($"移除 {rat.Name} 身上的 {n}");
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
