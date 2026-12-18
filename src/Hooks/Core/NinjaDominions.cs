#if STS2_113
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Dread;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **恐惧模式「支配」—— 四只蕾忍各自的**（native port 阶段 C，v0.2.1388）。
///
/// 这四个模型原本是作者附属注册的（`CharBossesNinja.LexNinjaDominion` 等），附属删掉之后归我们。
/// 类名与作者的一模一样 ⇒ 模型 id 也一模一样（`DOMINION.LEX_NINJA` 之类），文案键
/// `DREAD.LEX_NINJA.description` 等照旧有效。
///
/// 共同前提：**只有恐惧模式（`GameMode.Dread`）里才生效**，而且**本幕 Boss 房里一律不生效**
/// （原版就是这样：进 Boss 房会把支配清掉 —— 见 `DreadMode.IsActBossRoom`）。
/// </summary>
internal static class NinjaDominionUtil
{
    /// <summary>进房时能不能把这条支配「上膛」（只认恐惧模式 + 非本幕 Boss 房）。</summary>
    internal static bool ArmedFor(AbstractRoom? room, string who)
    {
        try
        {
            if (room is not CombatRoom) return false;
            if (!DreadMode.IsActive) return false;
            if (DreadMode.IsActBossRoom(room)) return false;
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] {who}：进房处理失败 " + e.Message);
            return false;
        }
    }

    internal static void Note(string message)
    {
        try { Logger.Log("[CharBoss] " + message); } catch { /* 忽略 */ }
    }
}

/// <summary>
/// **刀忍的支配**：玩家一回合内累计打出 **3 张攻击牌** ⇒ **所有敌人** +1 力量。
/// 攻击牌计数在 `LexBladeNinjaMechanics.NinjaAttackWatchPatch`（`Hook.AfterCardPlayed`）里喂给
/// <see cref="NotePlayerAttack"/>。
/// </summary>
public sealed class LexNinjaDominion : DominionModel
{
    private static bool _armed;
    private static readonly Dictionary<Player, int> Hits = new();
    private static readonly HashSet<Player> Fired = new();
    private static ICombatState? _combat;

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        _armed = false;
        Hits.Clear();
        Fired.Clear();
        try
        {
            if (!NinjaDominionUtil.ArmedFor(room, "蕾忍的支配")) return Task.CompletedTask;
            _combat = (room as CombatRoom)?.CombatState;
            _armed = true;
        }
        catch { /* 忽略 */ }
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        try
        {
            if (combatState != null) _combat = combatState;
            if (side == CombatSide.Enemy)
            {
                var players = combatState?.Players;
                if (players == null) { Hits.Clear(); Fired.Clear(); return Task.CompletedTask; }
                foreach (var p in players)
                {
                    if (p?.Creature == null) continue;
                    if (participants != null && participants.Count > 0 && !Contains(participants, p.Creature)) continue;
                    Hits.Remove(p);
                    Fired.Remove(p);
                }
            }
        }
        catch { /* 忽略 */ }
        return Task.CompletedTask;
    }

    private static bool Contains(IReadOnlyList<Creature> list, Creature c)
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], c)) return true;
        return false;
    }

    /// <summary>玩家又打了一张攻击牌（由 `LexBladeNinjaMechanics` 调）。够 3 张 ⇒ 所有敌人 +1 力量。</summary>
    internal static void NotePlayerAttack(Player? player)
    {
        try
        {
            if (player == null || !_armed || !DreadMode.IsActive) return;
            var run = RunManager.Instance?.DebugOnlyGetState();
            if (run?.Dominion is not LexNinjaDominion || Fired.Contains(player)) return;
            Hits.TryGetValue(player, out var n);
            n++;
            Hits[player] = n;
            NinjaDominionUtil.Note($"蕾忍的支配：该玩家本回合第 {n} 张攻击牌");
            if (n >= 3)
            {
                Fired.Add(player);
                _ = BuffEnemiesAsync(_combat);
            }
        }
        catch (Exception e) { NinjaDominionUtil.Note("蕾忍的支配：计数失败 " + e.Message); }
    }

    private static async Task BuffEnemiesAsync(ICombatState? combat)
    {
        try
        {
            await Task.Delay(120);
            var state = combat ?? CombatManager.Instance?.DebugOnlyGetState();
            if (state == null) return;
            int n = 0;
            foreach (var c in state.Creatures)
            {
                if (c == null || !c.IsAlive || c.Side != CombatSide.Enemy) continue;
                try
                {
                    await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), c, 1m, null, null, false);
                    n++;
                }
                catch (Exception e) { NinjaDominionUtil.Note($"蕾忍的支配：给 {c.Name} 加力量失败 {e.Message}"); }
            }
            NinjaDominionUtil.Note($"蕾忍的支配：玩家一回合打出 3 张攻击牌 ⇒ {n} 个敌人各 +1 力量");
        }
        catch (Exception e) { NinjaDominionUtil.Note("蕾忍的支配：结算失败 " + e.Message); }
    }
}

/// <summary>**手忍的支配**：玩家的回合开始时，把一张「蚊子手」加入其手牌。</summary>
public sealed class HandNinjaDominion : DominionModel
{
    private static bool _armed;

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        _armed = NinjaDominionUtil.ArmedFor(room, "手忍的支配");
        return Task.CompletedTask;
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (!_armed || !DreadMode.IsActive) return;
            var c = player?.Creature;
            if (c == null || !c.IsAlive) return;
            var combat = c.CombatState;
            if (combat == null) return;
            var type = NinjaTypes.T("MosquitoHand");
            if (type == null) { NinjaTypes.NoteMissing("牌 MosquitoHand（蚊子手）"); return; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            if (proto == null) return;
            var card = combat.CreateCard(proto, player);
            if (card == null) return;
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, player, CardPilePosition.Top);
            NinjaDominionUtil.Note("手忍的支配：往手牌塞了一张「蚊子手」");
        }
        catch (Exception e) { NinjaDominionUtil.Note("手忍的支配：塞蚊子手失败 " + e.Message); }
    }
}

/// <summary>**嘉豪的支配**：玩家的回合结束时，获得 2 层**脆弱**。</summary>
public sealed class JiahaoNinjaDominion : DominionModel
{
    private static bool _armed;

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        _armed = NinjaDominionUtil.ArmedFor(room, "嘉豪的支配");
        return Task.CompletedTask;
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side, IEnumerable<Creature> participants)
    {
        try
        {
            if (!_armed || !DreadMode.IsActive || side != CombatSide.Enemy || participants == null) return;
            int n = 0;
            var ctx = new ThrowingPlayerChoiceContext();
            foreach (var c in participants)
            {
                if (c == null || !c.IsAlive) continue;
                try
                {
                    await PowerCmd.Apply<FrailPower>(ctx, c, 2m, null, null, false);
                    n++;
                }
                catch (Exception e) { NinjaDominionUtil.Note($"嘉豪的支配：给 {c.Name} 上脆弱失败 {e.Message}"); }
            }
            NinjaDominionUtil.Note($"嘉豪的支配：玩家回合结束 ⇒ {n} 人各获得 2 层脆弱");
        }
        catch (Exception e) { NinjaDominionUtil.Note("嘉豪的支配：结算失败 " + e.Message); }
    }
}

/// <summary>
/// **姆忍的支配**：玩家的第 1、第 2 回合开始时，手牌里各加入 **1 张「哈姆杀所有」**
/// （`Hook.BeforeSideTurnStart` 后缀，每个「玩家 + 回合号」只塞一次）。
/// </summary>
public sealed class MuNinjaDominion : DominionModel
{
    public override Task AfterRoomEntered(AbstractRoom room)
    {
        if (NinjaDominionUtil.ArmedFor(room, "姆忍的支配")) NinjaMuDread.Arm();
        return Task.CompletedTask;
    }
}

/// <summary>姆忍支配的实际塞牌（作者 `MuNinjaDread`）。</summary>
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "BeforeSideTurnStart")]
internal static class NinjaMuDreadPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ICombatState? combatState, CombatSide side, IReadOnlyList<Creature>? participants)
    {
        try { NinjaMuDread.Tick(combatState, side, participants); }
        catch (Exception e) { NinjaDominionUtil.Note("姆忍的支配：塞哈姆杀所有失败 " + e.Message); }
    }
}

internal static class NinjaMuDread
{
    private static bool _armed;
    private static readonly HashSet<(Player, int)> Given = new();

    internal static void Arm()
    {
        _armed = true;
        Given.Clear();
    }

    internal static void Tick(ICombatState? combatState, CombatSide side, IReadOnlyList<Creature>? participants)
    {
        if (side != CombatSide.Enemy || !_armed || !DreadMode.IsActive) return;
        var players = combatState?.Players;
        if (players == null) return;
        foreach (var player in players)
        {
            if (player?.Creature == null) continue;
            if (participants != null && participants.Count > 0 && !Contains(participants, player.Creature)) continue;
            int turn = 0;
            try { turn = player.PlayerCombatState?.TurnNumber ?? 0; } catch { turn = 0; }
            if (turn > 2) continue;
            if (!Given.Add((player, turn))) continue;
            _ = GiveAsync(combatState, player);
        }
    }

    private static bool Contains(IReadOnlyList<Creature> list, Creature c)
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], c)) return true;
        return false;
    }

    private static async Task GiveAsync(ICombatState? combatState, Player player)
    {
        try
        {
            if (combatState == null) return;
            var type = NinjaTypes.T("HamoodKillAll");
            if (type == null) { NinjaTypes.NoteMissing("牌 HamoodKillAll（哈姆杀所有）"); return; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            if (proto == null) return;
            var made = combatState.CreateCard(proto, player);
            if (made == null) return;
            await CardPileCmd.AddGeneratedCardToCombat(made, PileType.Hand, player, CardPilePosition.Top);
            NinjaDominionUtil.Note("姆忍的支配：给玩家塞了一张哈姆杀所有");
        }
        catch (Exception e) { NinjaDominionUtil.Note("姆忍的支配：塞牌失败 " + e.Message); }
    }
}
/// <summary>
/// **砂忍的支配**（恐惧模式，v0.2.1407）——
/// 照作者「虚空大队友」`CharBossesSand` **v0.1.16** 的 `SandDominion` 搬过来：
/// **玩家每打出 1 张牌 ⇒ 所有敌人各获得 1 层沙壁**（只认真人玩家的牌）。
///
/// 配套（缺一不可）：`SandNinjaMechanics.Install()` 里的 **`SandWallMonsterPatch`** ——
/// `LexNinja2` 的 `SandWall.AfterPlayerTurnStart` 只判 `player == Owner.Player`，
/// 而**普通怪物的 `Owner.Player` 是 null** ⇒ 沙壁挂在怪身上只会堆层、不结算格挡也不衰减。
/// 那个前缀给「Owner 不是玩家」的沙壁补上：玩家回合开始按层数给格挡，再照原版规则衰减
/// （有「寒砂碧泪凝」`BuildSandWallPower` 就 −1，否则减半）。
///
/// 生效范围与另外四条蕾忍支配一致：只有恐惧模式、且**只在本幕的普通战斗房**（Boss 房没有支配）。
/// </summary>
public sealed class SandNinjaDominion : DominionModel
{
    private static bool _armed;
    private static ICombatState? _combat;

    public override Task AfterRoomEntered(AbstractRoom room)
    {
        _armed = false;
        _combat = null;
        try
        {
            if (!NinjaDominionUtil.ArmedFor(room, "砂忍的支配")) return Task.CompletedTask;
            _combat = (room as CombatRoom)?.CombatState;
            _armed = true;
            NinjaDominionUtil.Note("砂忍的支配：本房已就位（普通战斗房）");
        }
        catch { /* 忽略 */ }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (!_armed || !DreadMode.IsActive) return;
            if (cardPlay?.Card == null) return;
            if (!NinjaShared.IsHuman(cardPlay.Player)) return;
            var combat = _combat ?? cardPlay.Player?.Creature?.CombatState;
            if (combat == null) return;

            int n = 0;
            foreach (var enemy in combat.Enemies)
            {
                if (enemy == null || !enemy.IsAlive) continue;
                await ApplySandWallAsync(choiceContext, enemy, 1m);
                n++;
            }
            if (n > 0)
            {
                string entry = "?";
                try { entry = cardPlay.Card.Id.Entry; } catch { /* 用问号 */ }
                NinjaDominionUtil.Note($"砂忍的支配：{entry} ⇒ {n} 个敌人各 +1 沙壁");
            }
        }
        catch (Exception e) { NinjaDominionUtil.Note("砂忍的支配：结算失败 " + e.Message); }
    }

    /// <summary>
    /// 给一只生物施放「沙壁」并**等它真的落地**（`SandWall` 是蕾忍模组的 Power ⇒ 泛型运行期闭合）。
    /// 不用 `NinjaShared.ApplyPower` 是因为那是「发出去就不管」，支配要按顺序逐个 +1 层。
    /// </summary>
    private static async Task ApplySandWallAsync(PlayerChoiceContext ctx, Creature target, decimal amount)
    {
        try
        {
            var wallType = NinjaTypes.T("SandWall");
            if (wallType == null) { NinjaTypes.NoteMissing("Power SandWall（沙壁）"); return; }
            foreach (var m in typeof(PowerCmd).GetMethods(System.Reflection.BindingFlags.Static
                                                          | System.Reflection.BindingFlags.Public
                                                          | System.Reflection.BindingFlags.NonPublic))
            {
                if (m.Name != "Apply" || !m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                if (ps.Length < 3 || ps.Length > 6) continue;
                if (ps[0].ParameterType != typeof(PlayerChoiceContext)) continue;
                if (ps[1].ParameterType != typeof(Creature)) continue;
                if (ps[2].ParameterType != typeof(decimal)) continue;

                var closed = m.MakeGenericMethod(wallType);
                var cps = closed.GetParameters();
                var args = new object?[cps.Length];
                args[0] = ctx;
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
                if (closed.Invoke(null, args) is Task t) await t;
                return;
            }
            NinjaTypes.NoteMissing("PowerCmd.Apply（施放沙壁用）");
        }
        catch (Exception e) { NinjaDominionUtil.Note("砂忍的支配：施放沙壁失败 " + e.Message); }
    }
}
#endif
