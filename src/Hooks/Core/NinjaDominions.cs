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
/// **蕾忍的支配（按幕分层）** —— 用户 2026-12-22 的原话：
/// <code>
/// 1 层：你每打出 2 张攻击牌，就将 1 张「岚刀一直切」加入你的弃牌堆（岚刀一直切不会触发此效果）。
/// 2 层：战斗开始时，将 1 张「蚊子手」和 1 张「哈姆杀所有」加入你的抽牌堆。
/// 3 层：在你的回合结束时，获得 1 层脆弱。
/// </code>
/// （「3 层的你稍微改一下脆弱的获得时间，改成和羞耻的一样，保证玩家下回合开始时还会有」⇒
///   照抄原版诅咒「羞耻（<c>Shame</c>）·`OnTurnEndInHand`」那一招：本来身上没有脆弱时把
///   `SkipNextDurationTick` 置 true，跳过**这一次**衰减 —— 反编译确认 `FrailPower` 的衰减是
///   `if (side == CombatSide.Enemy) await PowerCmd.TickDownDuration(this)`，也就是「敌方回合结束」才掉；
///   玩家回合结束时刚上的 1 层脆弱如果不跳过这次衰减，敌方回合结束就掉光了，玩家下回合根本看不到。）
///
/// 层数取 <see cref="DreadActScaling.ActNumber"/>（1 / 2 / 3 幕 = 1 / 2 / 3 层），
/// 与猎人 / 机器人 / 储君 / 愚者那几条支配**同一套分档**。
///
/// 四只蕾忍（刀忍 / 手忍 / 姆忍 / 嘉豪）的遭遇现在**都返回同一个模型** `LexNinjaDominion`
/// （`DOMINION.LEX_NINJA`）；另外三个旧模型类名与 id 一个都没动，行为全部转调这里
/// （老存档里记着的 id 还能解析，文案键也照旧在）。
/// </summary>
internal static class NinjaDreadLayers
{
    /// <summary>日志前缀（四条旧支配都用同一个标题，因为它们现在是同一只支配）。</summary>
    internal const string Who = "蕾忍的支配";

    /// <summary>1 层：每几张攻击牌发 1 张「岚刀一直切」。</summary>
    internal const int AttacksPerBlade = 2;

    /// <summary>3 层：回合结束给几层脆弱。</summary>
    internal const int FrailStacks = 1;

    private static bool _armed;

    /// <summary>1 层：每位玩家「**本回合**打出的攻击牌数」（回合开始清零，和旧版一样按回合数）。</summary>
    private static readonly Dictionary<Player, int> Attacks = new();

    /// <summary>2 层：这场战斗里已经发过「蚊子手 + 哈姆杀所有」的玩家。</summary>
    private static readonly HashSet<Player> Layer2Given = new();

    /// <summary>当前是第几层（= 第几幕，1 / 2 / 3）。</summary>
    internal static int Layer
    {
        get
        {
            try
            {
                int forced = ForcedLayer();
                if (forced >= 1 && forced <= 3) return forced;
                return DreadActScaling.ActNumber();
            }
            catch { return 1; }
        }
    }

    private static int _forcedLayer;
    private static bool _forcedChecked;

    /// <summary>
    /// 调试开关（自动化验证用）：DLL 同目录放 `charbosses_ninja_layer.txt`（内容 1 / 2 / 3）
    /// ⇒ 强制用那一层。这样不用真打到第三幕就能分别验 2 层（发牌）和 3 层（脆弱时间点）。
    /// 和 `charbosses_open_config.txt` 同一个套路；不放这个文件就完全走正常按幕分档。
    /// </summary>
    private static int ForcedLayer()
    {
        if (_forcedChecked) return _forcedLayer;
        _forcedChecked = true;
        try
        {
            var dir = System.IO.Path.GetDirectoryName(typeof(NinjaDreadLayers).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) return 0;
            var path = System.IO.Path.Combine(dir!, "charbosses_ninja_layer.txt");
            if (!System.IO.File.Exists(path)) return 0;
            var text = System.IO.File.ReadAllText(path).Trim();
            if (int.TryParse(text, out var n) && n >= 1 && n <= 3)
            {
                _forcedLayer = n;
                NinjaDominionUtil.Note($"蕾忍的支配：调试开关 charbosses_ninja_layer.txt ⇒ 强制用第 {n} 层（正常按幕分档）");
            }
        }
        catch { /* 忽略 */ }
        return _forcedLayer;
    }

    internal static void Reset()
    {
        _armed = false;
        Attacks.Clear();
        Layer2Given.Clear();
    }

    /// <summary>进房：清账 + 判断这个房间能不能上膛（只认恐惧模式 + 非本幕 Boss 房）。</summary>
    internal static Task Room(AbstractRoom? room, string who)
    {
        Reset();
        try
        {
            ProbeEncountersOnce();
            if (!NinjaDominionUtil.ArmedFor(room, who)) return Task.CompletedTask;
            _armed = true;
            NinjaDominionUtil.Note($"{who}：本房已上膛（第 {Layer} 层" +
                                   $"：{LayerName(Layer)}）");
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{who}：进房处理失败 {e.Message}"); }
        return Task.CompletedTask;
    }

    private static bool _probed;

    /// <summary>
    /// 一次性诊断（v0.2.1560）：把六只蕾忍的遭遇 `GetDominion()` 各自返回什么打出来 ——
    /// 用户 2026-12-23「让砂忍和厨忍也用 3 层的恐惧支配」之后，六只都应当是 `LEX_NINJA_DOMINION`
    /// （厨忍在 1560 之前是 `null`，砂忍在 1560 之前是 `SAND_NINJA_DOMINION`）。
    /// </summary>
    private static void ProbeEncountersOnce()
    {
        if (_probed) return;
        _probed = true;
        try
        {
            var parts = new List<string>();
            foreach (var t in new[]
                     {
                         typeof(CharacterBosses.Encounters.NinjaBladeBossEncounter),
                         typeof(CharacterBosses.Encounters.NinjaHandBossEncounter),
                         typeof(CharacterBosses.Encounters.NinjaMuBossEncounter),
                         typeof(CharacterBosses.Encounters.NinjaJiahaoBossEncounter),
                         typeof(CharacterBosses.Encounters.NinjaChefBossEncounter),
                         typeof(CharacterBosses.Encounters.NinjaSandBossEncounter),
                     })
            {
                string got;
                try
                {
                    var enc = ModelDb.GetById<EncounterModel>(ModelDb.GetId(t));
                    got = enc?.GetDominion()?.Id?.Entry ?? "null";
                }
                catch (Exception e) { got = "err:" + e.Message; }
                parts.Add($"{t.Name}={got}");
            }
            NinjaDominionUtil.Note("6 只蕾忍的支配挂载核对：" + string.Join("，", parts));
        }
        catch { /* 纯诊断 */ }
    }

    internal static string LayerName(int layer) => layer switch
    {
        1 => "每 2 张攻击牌发 1 张「岚刀」进弃牌堆",
        2 => "战斗开始时发 1 张蚊子手 + 1 张哈姆杀所有进抽牌堆",
        _ => "回合结束时获得 1 层脆弱（时间点同「羞耻」）",
    };

    /// <summary>
    /// 当前那一层的**支配描述**（用户 2026-12-22：「只显示当层的支配，不要把三层的都堆在一起显示」）。
    /// 键 `DREAD.NINJA_DOMINION.description_L1 / L2 / L3`（由 `NinjaFamilyLoc` 注入 ascension 表）。
    /// </summary>
    internal static MegaCrit.Sts2.Core.Localization.LocString LayerDescription(
        MegaCrit.Sts2.Core.Localization.LocString fallback)
    {
        try
        {
            int layer = Layer;
            if (layer < 1 || layer > 3) layer = 1;
            var desc = new MegaCrit.Sts2.Core.Localization.LocString(
                "ascension", $"DREAD.NINJA_DOMINION.description_L{layer}");
            if (!_descLogged.Contains(layer))
            {
                _descLogged.Add(layer);
                string raw = "?";
                try { raw = desc.GetRawText(); } catch { /* 忽略 */ }
                NinjaDominionUtil.Note($"支配描述（第 {layer} 层）= [{raw}]");
            }
            return desc;
        }
        catch { return fallback; }
    }

    private static readonly HashSet<int> _descLogged = new();

    /// <summary>
    /// **玩家回合开始之前**（`BeforeSideTurnStart`，在**起手抽牌之前**）—— 2 层发牌，每场战斗一次。
    /// ⚠ 为什么不用 `AfterPlayerTurnStart`：那时起手 5 张已经抽完了，两张牌会晚一轮才可能摸到；
    ///   原版「战斗开始时把牌塞进抽牌堆」的支配（愚者的支配 `FoolDominionPower`）用的就是
    ///   `BeforeSideTurnStart(side == Player)`，这里保持一致 ⇒ 两张牌**有可能直接进起手手牌**。
    /// ⚠ **1 层的攻击牌计数不在这里清零** —— 用户 2026-12-22：「你这个怎么不跨回合计数？」
    ///   所以 1 层的「每 2 张攻击牌」是**整场战斗累计**（`Attacks` 只在进房 <see cref="Reset"/> 时清）。
    /// </summary>
    internal static async Task BeforeSideTurnStartAsync(CombatSide side, IReadOnlyList<Creature>? participants,
                                                        ICombatState? combatState)
    {
        try
        {
            if (!_armed || !DreadMode.IsActive) return;
            if (side != CombatSide.Player) return;
            if (Layer != 2) return;                            // 只有 2 层才发牌
            if (combatState == null || participants == null) return;

            var seen = new HashSet<Player>();
            foreach (var c in participants)
            {
                if (c == null || !c.IsAlive) continue;
                if (c.Monster != null) continue;               // 影子玩家 / 怪物不算
                var player = c.Player;
                if (player == null || !seen.Add(player)) continue;
                if (!Layer2Given.Add(player)) continue;        // 每场战斗只发一次
                await GiveToDrawPileAsync(combatState, player, "MosquitoHand", "蚊子手");
                await GiveToDrawPileAsync(combatState, player, "HamoodKillAll", "哈姆杀所有");
            }
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{Who}：回合开始前发牌失败 {e.Message}"); }
    }

    /// <summary>
    /// 1 层：玩家又打了一张攻击牌（`LexBladeNinjaMechanics.NinjaAttackWatchPatch` 喂进来）。
    /// 每 <see cref="AttacksPerBlade"/> 张 ⇒ 往**弃牌堆**塞 1 张「**岚刀**」（用户 2026-12-22 更正：
    /// 「我写错了，应该塞的是岚刀，而不是岚刀一直切。**岚刀不触发该效果**」）。
    ///
    /// ★ 计数**跨回合累计**（用户 2026-12-22：「你这个怎么不跨回合计数？」）——
    ///   整场战斗一直累加，只在进房时清零；所以每 2 张攻击牌（不分回合）就发 1 张岚刀。
    /// </summary>
    internal static void OnPlayerAttack(Player? player, CardModel? card)
    {
        try
        {
            if (player == null || card == null || !_armed || !DreadMode.IsActive) return;
            if (Layer != 1) return;
            var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (run?.Dominion is not LexNinjaDominion) return;  // 本幕的支配不是蕾忍 ⇒ 不记账
            if (IsGeneratedBlade(card)) return;                 // 「岚刀 / 岚刀一直切 不触发此效果」

            Attacks.TryGetValue(player, out var n);
            n++;
            Attacks[player] = n;
            NinjaDominionUtil.Note($"{Who}（1 层）：该玩家本场战斗累计第 {n} 张攻击牌");
            if (n % AttacksPerBlade != 0) return;
            _ = GiveBladeAsync(player);
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{Who}（1 层）：计数失败 {e.Message}"); }
    }

    private static async Task GiveBladeAsync(Player? player)
    {
        try
        {
            var combat = player?.Creature?.CombatState;
            if (combat == null || player == null) return;
            var type = NinjaTypes.T(LexBladeNinjaDef.CLanBlade);
            if (type == null) { NinjaTypes.NoteMissing("牌 LanBlade（岚刀）"); return; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            if (proto == null) return;
            var made = combat.CreateCard(proto, player);
            if (made == null) return;
            var added = await CardPileCmd.AddGeneratedCardToCombat(made, PileType.Discard, player, CardPilePosition.Random);
            // ★ 动画（用户 2026-12-22：「塞的时候要有动画」）：照原版「塞牌给玩家」那一套
            //   —— 牌此刻已经在弃牌堆里了，`CardCmd.Preview` 把它居中按正常大小亮一下、再飞进弃牌堆
            //   （`IroncladRagePower` 里塞「愤怒」用的就是这两句）。`PreviewCardPileAdd` 是兜底。
            try
            {
                CardCmd.Preview(made, 0.75f);
                await Cmd.Wait(0.8f);
            }
            catch { try { CardCmd.PreviewCardPileAdd(added); } catch { /* 动画失败不影响效果 */ } }
            int done = Attacks.TryGetValue(player, out var k) ? k : 0;
            NinjaDominionUtil.Note($"{Who}（1 层）：玩家本场战斗累计第 {done} 张攻击牌" +
                                   $" ⇒ 往弃牌堆加入 1 张「岚刀」");
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{Who}（1 层）：塞「岚刀一直切」失败 {e.Message}"); }
    }

    /// <summary>
    /// 这张牌是不是**岚刀系**的（「岚刀」`LanBlade` / 「岚刀一直切」`LanBladeCutting`）——
    /// 用户 2026-12-22：「**岚刀不触发该效果**」（否则每 2 张岚刀又发 1 张岚刀，会无限滚）。
    /// 按类型比；拿不到类型就退回 id / 类名兜底。
    /// </summary>
    internal static bool IsGeneratedBlade(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            var blade = NinjaTypes.T(LexBladeNinjaDef.CLanBlade);
            if (blade != null && blade.IsInstanceOfType(card)) return true;
            var cutting = NinjaTypes.T(LexBladeNinjaDef.CLanBladeCutting);
            if (cutting != null && cutting.IsInstanceOfType(card)) return true;
            string entry = card.Id?.Entry ?? string.Empty;
            if (entry.IndexOf("LAN_BLADE", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string typeName = card.GetType().Name;
            return string.Equals(typeName, "LanBlade", StringComparison.Ordinal)
                   || string.Equals(typeName, "LanBladeCutting", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private static async Task GiveToDrawPileAsync(ICombatState? combat, Player player, string shortName, string label)
    {
        try
        {
            if (combat == null) return;
            var type = NinjaTypes.T(shortName);
            if (type == null) { NinjaTypes.NoteMissing($"牌 {shortName}（{label}）"); return; }
            var proto = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            if (proto == null) return;
            var made = combat.CreateCard(proto, player);
            if (made == null) return;
            var added = await CardPileCmd.AddGeneratedCardToCombat(made, PileType.Draw, player, CardPilePosition.Random);
            try { CardCmd.PreviewCardPileAdd(added); } catch { /* 动画失败不影响发牌 */ }
            NinjaDominionUtil.Note($"{Who}（2 层）：战斗开始时，把 1 张「{label}」加入抽牌堆");
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{Who}（2 层）：塞「{label}」失败 {e.Message}"); }
    }

    /// <summary>
    /// 3 层：**玩家**回合结束时给每位真人玩家 1 层脆弱。
    /// ⚠ 原来（嘉豪的支配）挂的是 `side == CombatSide.Enemy`，那样 `participants` 是**敌方**生物 ⇒
    ///   脆弱其实上给了敌人，而且玩家回合结束上的脆弱会在敌方回合结束被 `TickDownDuration` 掉光。
    ///   现在：只在**玩家侧**回合结束上，并照「羞耻」跳过这一次衰减。
    /// </summary>
    internal static async Task PlayerTurnEndAsync(PlayerChoiceContext? choiceContext, CombatSide side,
                                                  IEnumerable<Creature>? participants)
    {
        try
        {
            if (!_armed || !DreadMode.IsActive) return;
            if (Layer != 3) return;
            if (side != CombatSide.Player) return;
            if (participants == null) return;

            var ctx = choiceContext ?? new ThrowingPlayerChoiceContext();
            int n = 0;
            foreach (var c in participants)
            {
                if (c == null || !c.IsAlive) continue;
                if (c.Monster != null) continue;                 // 只给真人玩家
                bool already = false;
                try { already = c.GetPower<FrailPower>() != null; } catch { already = false; }
                PowerModel? applied = null;
                try
                {
                    applied = await PowerCmd.Apply<FrailPower>(ctx, c, (decimal)FrailStacks, null, null, false);
                }
                catch (Exception e) { NinjaDominionUtil.Note($"{Who}（3 层）：给 {c.Name} 上脆弱失败 {e.Message}"); }
                // ★ 和原版诅咒「羞耻」一模一样：本来没有脆弱 ⇒ 跳过这一次衰减（下回合开始时还在）
                if (applied != null && !already)
                {
                    try { applied.SkipNextDurationTick = true; } catch { /* 忽略 */ }
                }
                n++;
            }
            if (n > 0)
                NinjaDominionUtil.Note($"{Who}（3 层）：玩家回合结束 ⇒ {n} 人各获得 {FrailStacks} 层脆弱" +
                                       $"（跳过本次衰减，下回合开始时仍在）");
        }
        catch (Exception e) { NinjaDominionUtil.Note($"{Who}（3 层）：结算失败 {e.Message}"); }
    }
}

/// <summary>
/// **蕾忍的支配（`DOMINION.LEX_NINJA`）** —— 按幕分层，实现全在 <see cref="NinjaDreadLayers"/>。
///
/// 历史：v0.2.1388 起它是「玩家一回合打出 3 张攻击牌 ⇒ 所有敌人 +1 力量」；
/// v0.2.1555（用户 2026-12-22）改成按幕三层，并**接管原来手忍 / 姆忍 / 嘉豪各自那只支配**。
/// </summary>
public sealed class LexNinjaDominion : DominionModel
{
    /// <summary>只显示**当前这一层**的支配描述（用户 2026-12-22：「只显示当层的支配，不要把三层的都堆在一起显示」）。</summary>
    public override MegaCrit.Sts2.Core.Localization.LocString Description
        => NinjaDreadLayers.LayerDescription(base.Description);

    public override Task AfterRoomEntered(AbstractRoom room)
        => NinjaDreadLayers.Room(room, "蕾忍的支配");

    public override Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                       IReadOnlyList<Creature> participants, ICombatState combatState)
        => NinjaDreadLayers.BeforeSideTurnStartAsync(side, participants, combatState);

    public override Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                          IEnumerable<Creature> participants)
        => NinjaDreadLayers.PlayerTurnEndAsync(choiceContext, side, participants);

    /// <summary>攻击牌记账入口（`LexBladeNinjaMechanics.NinjaAttackWatchPatch` 调）。</summary>
    internal static void NotePlayerAttack(Player? player, CardModel? card)
        => NinjaDreadLayers.OnPlayerAttack(player, card);
}

/// <summary>
/// **手忍的支配（`DOMINION.HAND_NINJA`）** —— 保留类名与 id（老存档还能解析），
/// 行为已并入按幕分层的 <see cref="NinjaDreadLayers"/>（用户 2026-12-22）。
/// </summary>
public sealed class HandNinjaDominion : DominionModel
{
    /// <summary>只显示**当前这一层**的支配描述（用户 2026-12-22：「只显示当层的支配，不要把三层的都堆在一起显示」）。</summary>
    public override MegaCrit.Sts2.Core.Localization.LocString Description
        => NinjaDreadLayers.LayerDescription(base.Description);

    public override Task AfterRoomEntered(AbstractRoom room)
        => NinjaDreadLayers.Room(room, "手忍的支配");

    public override Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                       IReadOnlyList<Creature> participants, ICombatState combatState)
        => NinjaDreadLayers.BeforeSideTurnStartAsync(side, participants, combatState);

    public override Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                          IEnumerable<Creature> participants)
        => NinjaDreadLayers.PlayerTurnEndAsync(choiceContext, side, participants);
}

/// <summary>
/// **嘉豪的支配（`DOMINION.JIAHAO_NINJA`）** —— 同上，行为并入 <see cref="NinjaDreadLayers"/>。
/// </summary>
public sealed class JiahaoNinjaDominion : DominionModel
{
    /// <summary>只显示**当前这一层**的支配描述（用户 2026-12-22：「只显示当层的支配，不要把三层的都堆在一起显示」）。</summary>
    public override MegaCrit.Sts2.Core.Localization.LocString Description
        => NinjaDreadLayers.LayerDescription(base.Description);

    public override Task AfterRoomEntered(AbstractRoom room)
        => NinjaDreadLayers.Room(room, "嘉豪的支配");

    public override Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                       IReadOnlyList<Creature> participants, ICombatState combatState)
        => NinjaDreadLayers.BeforeSideTurnStartAsync(side, participants, combatState);

    public override Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                          IEnumerable<Creature> participants)
        => NinjaDreadLayers.PlayerTurnEndAsync(choiceContext, side, participants);
}

/// <summary>
/// **姆忍的支配（`DOMINION.MU_NINJA`）** —— 同上，行为并入 <see cref="NinjaDreadLayers"/>。
///
/// ⚠ 旧的「第 1、2 回合各塞 1 张哈姆杀所有进**手牌**」（<see cref="NinjaMuDread"/>）不再上膛：
///   `NinjaMuDread.Arm()` 没人调了 ⇒ <see cref="NinjaMuDreadPatch"/> 那个全局后缀就成了空转。
///   现在由 2 层统一发「蚊子手 + 哈姆杀所有」进**抽牌堆**。
/// </summary>
public sealed class MuNinjaDominion : DominionModel
{
    /// <summary>只显示**当前这一层**的支配描述（用户 2026-12-22：「只显示当层的支配，不要把三层的都堆在一起显示」）。</summary>
    public override MegaCrit.Sts2.Core.Localization.LocString Description
        => NinjaDreadLayers.LayerDescription(base.Description);

    public override Task AfterRoomEntered(AbstractRoom room)
        => NinjaDreadLayers.Room(room, "姆忍的支配");

    public override Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                       IReadOnlyList<Creature> participants, ICombatState combatState)
        => NinjaDreadLayers.BeforeSideTurnStartAsync(side, participants, combatState);

    public override Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                          IEnumerable<Creature> participants)
        => NinjaDreadLayers.PlayerTurnEndAsync(choiceContext, side, participants);
}

/// <summary>姆忍旧支配的塞牌（作者 `MuNinjaDread`）—— 现在没人上膛，保留只为不动 id / 不删历史代码。</summary>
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
