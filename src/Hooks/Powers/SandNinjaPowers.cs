using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 砂忍（第三幕 3 号，`NINJA_SAND`）的专属特殊效果「**sabi**」（v0.2.1406，native port 阶段 F）。
///
/// 作者（虚空大队友 `CharBossesSand` v0.1.13）原话：
/// 「当玩家使用攻击牌未对蕾忍造成伤害时，随机获得 1 种负面状态；
///   当玩家的攻击牌对蕾忍造成伤害时，蕾忍失去 1 层沙壁。」
///
/// 口径（照作者 `SandSabiPower`）：
/// <list type="bullet">
///   <item>只看**玩家的攻击牌**（`CardType.Attack`，且出牌者是真人玩家）；</item>
///   <item>**整张牌**打完比一次血量：没掉血 ⇒ 玩家随机吃 1 层负面；
///         掉血 ⇒ 蕾忍失去 1 层**沙壁**（`LexNinja2` 的 `SandWall`，我们自己不维护这份账）；</item>
///   <item>多段攻击按一张牌算一次（`BeforeCardPlayed` 记血量 / `AfterCardPlayed` 比血量）。</item>
/// </list>
///
/// 为什么这颗 Power 能看见玩家出牌：原版 `Hook.BeforeCardPlayed` / `AfterCardPlayed` 广播给
/// `CombatState.IterateHookListeners()`（每个生物的 `Powers` 都算在内，Boss 在 `_enemies` 里）——
/// 和「愤怒战」的 `IroncladRagePower`、「袖里乾坤」的 `SleeveTrickPower` 走的是同一条路。
/// </summary>
public sealed class SandSabiPower : PowerModel
{
    /// <summary>这一张牌开打前，蕾忍的血量（-1 = 不是玩家的攻击牌，不跟踪）。</summary>
    private int _hpBefore = -1;

    private static int _logs;

    /// <summary>
    /// 负面池。**v0.2.1523（用户 2026-12-20）扩表**：
    /// 从「作者 v0.1.13 的 12 项」换成「**原版全部 debuff 去掉 7 个**」+ 后来补的 9 个临时减益：
    ///   · 去掉（用户点名）：心灵腐化 `MindRotPower`、懒惰 `SlothPower`、衰朽 `WasteAwayPower`、
    ///     失忆 `AmnesiaPower`、孤注一掷 `TheGambitPower`、紧勒 `StranglePower`、永世沙漏的支配 `AeonglassDominionPower`；
    ///   · 保留原版 `PowerType.Debuff` 的另外 44 个；
    ///   · 再加 9 个「类里不写 `PowerType.Debuff`、而是 `TemporaryStrengthPower` 子类 + `IsPositive => false`」
    ///     的临时减益（尖啸 / 王之凝视 / 黑暗镣铐 / 下砸 / 星灭 / 弱化之触 / 凌虐 / 束缚药水 / 超能光束）。
    /// 合计 **53** 项，全部是**原版** Power。
    ///
    /// ⚠ 按**短类名**运行期解析（`NinjaTypes.Any`）：0.111 里没有 `YouAreMinePower`
    /// （0.113/0.115 才有）⇒ 编译期写 `typeof` 会让 111 那份构建炸掉。解析不到的那一项就跳过。
    /// </summary>
    private static readonly (string TypeName, string Zh)[] Debuffs =
    {
        ("BiasedCognitionPower", "偏差认知"),
        ("BorrowedTimePower", "预借时间"),
        ("ChainsOfBindingPower", "魂缚锁链"),
        ("ConfusedPower", "混乱"),
        ("ConquerorPower", "征服者"),
        ("ConstrictPower", "紧缠"),
        ("DampenPower", "抑制"),
        ("DebilitatePower", "摧残"),
        ("DemisePower", "消亡"),
        ("DisintegrationPower", "瓦解"),
        ("DislikeYouPower", "不喜欢你"),
        ("DoomPower", "灾厄"),
        ("EncorePower", "安可"),
        ("FlankingPower", "夹击"),
        ("FrailPower", "脆弱"),
        ("HangPower", "吊杀"),
        ("HexPower", "恶咒"),
        ("ImbalancedPower", "失衡"),
        ("InsatiableDominionPower", "无厌沙虫的支配"),
        ("KnockdownPower", "击倒"),
        ("LagavulinMatriarchDominionPower", "乐加维林族母的支配"),
        ("MagicBombPower", "魔法炸弹"),
        ("NeurosurgePower", "精神过载"),
        ("NoBlockPower", "不可格挡"),
        ("NoDrawPower", "不可抽牌"),
        ("NoEnergyGainPower", "无法获得能量"),
        ("OblivionPower", "湮灭"),
        ("PlowPower", "横冲直撞"),
        ("PoisonPower", "中毒"),
        ("RingingPower", "昏眩"),
        ("ShriekPower", "尖叫"),
        ("ShrinkPower", "缩小"),
        ("SicEmPower", "紧追不放"),
        ("SlowPower", "缓慢"),
        ("SmoggyPower", "烟雾弥漫"),
        ("SurroundedPower", "遭到包围"),
        ("TagTeamPower", "多人组队"),
        ("TaintedPower", "污染"),
        ("TangledPower", "缠结"),
        ("TenderPower", "柔嫩"),
        ("VulnerablePower", "易伤"),
        ("WeakPower", "虚弱"),
        ("WraithFormPower", "幽魂形态"),
        ("YouAreMinePower", "你是我的了"),
        // ── 9 个临时减益（`TemporaryStrengthPower` / `TemporaryFocusPower` 子类，IsPositive=false ⇒ 运行时 Debuff）──
        ("CrushUnderPower", "下砸（本回合失去力量）"),
        ("DarkShacklesPower", "黑暗镣铐（本回合失去力量）"),
        ("DyingStarPower", "星灭（本回合失去力量）"),
        ("EnfeeblingTouchPower", "弱化之触（本回合失去力量）"),
        ("HyperbeamFocusDownPower", "超能光束（本回合失去集中）"),
        ("ManglePower", "凌虐（本回合失去力量）"),
        ("MonarchsGazeStrengthDownPower", "王之凝视（本回合失去力量）"),
        ("PiercingWailPower", "尖啸（本回合失去力量）"),
        ("ShacklingPotionPower", "束缚药水（本回合失去力量）"),
    };

    /// <summary>负面池里**这个版本真能解析到**的那些（按短类名，缓存）。</summary>
    private static Type?[]? _debuffTypes;

    private static Type?[] DebuffTypes()
    {
        if (_debuffTypes != null) return _debuffTypes;
        var list = new List<Type>();
        foreach (var (typeName, _) in Debuffs)
        {
            try
            {
                var t = NinjaTypes.Any(typeName);
                if (t != null) list.Add(t);
            }
            catch { /* 这一项跳过 */ }
        }
        _debuffTypes = list.ToArray();
        return _debuffTypes;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 60) return;
            Logger.Log("[CharBoss] 砂忍 sabi：" + message);
        }
        catch { /* 忽略 */ }
    }

    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        try
        {
            _hpBefore = -1;
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return Task.CompletedTask;
            var card = cardPlay?.Card;
            if (card == null || card.Type != CardType.Attack) return Task.CompletedTask;
            // 只认**真人玩家**打出的攻击牌（她自己的牌不算；影子玩家的 Creature.Monster 不是 null）
            if (!NinjaShared.IsHuman(cardPlay!.Player)) return Task.CompletedTask;
            _hpBefore = owner.CurrentHp;
        }
        catch (Exception e)
        {
            Log("记录失败: " + e.Message);
            _hpBefore = -1;
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        int before = _hpBefore;
        _hpBefore = -1;
        if (before < 0) return;
        try
        {
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return;
            var player = cardPlay?.Player;
            var target = player?.Creature;
            if (target == null) return;

            bool damaged = owner.CurrentHp < before;
            if (damaged)
            {
                // 打穿了 ⇒ 蕾忍失去 1 层沙壁（`SandWall` 是蕾忍模组的 Power，我们运行期按名施放）
                int amount = SandWallAmount(owner);
                if (amount <= 0) { Log("打穿了，但沙壁已经是 0 层"); return; }
                var wall = NinjaTypes.T("SandWall");
                if (wall == null) { NinjaTypes.NoteMissing("Power SandWall（沙壁）"); return; }
                NinjaShared.ApplyPower(wall, owner, -1m);
                Log($"攻击打穿（{before} → {owner.CurrentHp}）⇒ 沙壁 {amount} → {SandWallAmount(owner)}");
                return;
            }

            // 没打穿 ⇒ 玩家随机吃 1 层负面
            var pool = DebuffTypes();
            if (pool.Length == 0) { Log("负面池是空的（原版 Power 一个都没解析到）"); return; }
            int pick = Random.Shared.Next(pool.Length);
            // ★★ v0.2.1524（用户 2026-12-20：「多层的压倒（击倒）能正确影响 boss 的伤害预览」）：
            //   `KnockdownPower`（击倒）的 `ModifyDamageMultiplicative` 返回 `Amount` 当倍率 ⇒
            //   1 层 = ×1（等于没效果）。这里给它 **2 层**（×2），和「夹击 = ×2」同一档；
            //   之后玩家再被打中会继续叠层（StackType.Counter）⇒ 就是「多层」。
            decimal applyAmount = 1m;
            try { if (string.Equals(pool[pick].Name, "KnockdownPower", StringComparison.Ordinal)) applyAmount = 2m; }
            catch { applyAmount = 1m; }
            NinjaShared.ApplyPower(pool[pick], target, applyAmount);
            string debuffName = "?";
            for (int i = 0; i < Debuffs.Length; i++)
            {
                if (Debuffs[i].TypeName == pool[pick].Name) { debuffName = Debuffs[i].Zh; break; }
            }
            string cardEntry = "?";
            try { cardEntry = cardPlay?.Card?.Id.Entry ?? "?"; } catch { /* 用问号 */ }
            Log($"攻击没打穿（{cardEntry}）⇒ {target.Name} 获得 1 层{debuffName}");
        }
        catch (Exception e)
        {
            Log("结算失败: " + e.Message);
        }
        await Task.CompletedTask;
    }

    // ── ★★ v0.2.1522（用户 2026-12-20：「给他特殊效果加一条：**每当你的格挡将要因回合开始而消失时，
    //    它们将抵消等量灾厄**。（恐惧灾厄骨同款）」）──────────────────────────────────────
    //    和 `NotYetPower`（灾厄骨「时候未到」）的第①条**同一套口径**，但**不含**第②条
    //    （「回合结束将死时用格挡/宠物续命」—— 恐惧模式的灾厄骨也没有那一条，用户口径「恐惧灾厄骨同款」）。
    //    实现照抄 NotYetPower①：玩家回合开始读格挡 B ⇒ 灾厄 −B（不低于 0）并把那 B 点格挡扣掉；
    //    格挡万一在钩子之前就被清了，就用上一回合结束时记下的暂存值（`_blockCarry`，**取一次就清**）。

    /// <summary>上一回合结束时玩家的格挡（格挡若在钩子前被清掉，用它兜底）。</summary>
    private readonly Dictionary<Creature, int> _blockCarry = new();

    // ── ★★ v0.2.1523（用户 2026-12-20）：「给他特殊效果加一条：**中毒改为在你的回合结束时结算，
    //    且伤害可以被格挡抵消**。（涂毒猎特殊效果的一部分）」──────────────────────────────
    //    涂毒猎那两半（`PoisonStrikePower`）= ①中毒改到玩家回合结束结算 + 可被格挡；
    //    ②造成未格挡伤害时转移 1 点中毒。用户这次只要**①**，所以这里只照①做：
    //      · `PoisonTimingPatch` / `PoisonTriggerBlockablePatch` 的判据是
    //        `PoisonStrikePower.Applies(combat)` —— 已把它扩成「有 `PoisonStrikePower` **或**
    //        有 `SandSabiPower`」；
    //      · 周期性结算（玩家回合结束、双方）照 `PoisonStrikePower.BeforeSideTurnEnd` 抄一份。
    //    ⚠ 若同一场里真有涂毒猎（`PoisonStrikePower`），就让它去结算，避免结算两遍。

    /// <summary>玩家回合结束 → ①记下玩家格挡（给「格挡抵灾厄」兜底用）②双方中毒统一结算（可被格挡）。</summary>
    public override async Task BeforeSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                                 IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player) return;
        await SaveBlockCarryAsync(participants);
        var combat = Owner?.CombatState;
        if (combat == null) return;
        bool otherHandles = false;
        try
        {
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (c.GetPower<PoisonStrikePower>() != null) { otherHandles = true; break; }
            }
        }
        catch { otherHandles = false; }
        if (otherHandles) return;

        var targets = new List<Creature>();
        try
        {
            if (participants != null)
                foreach (var c in participants)
                    if (c != null && c.IsAlive) targets.Add(c);
            foreach (var c in combat.Creatures)
                if (c != null && c.IsAlive && Owner != null && c.Side == Owner.Side && !targets.Contains(c))
                    targets.Add(c);
        }
        catch (Exception e) { Log("收集中毒目标失败: " + e.Message); }

        foreach (var creature in targets)
        {
            try
            {
                var poison = creature.GetPower<PoisonPower>();
                if (poison == null || poison.Amount <= 0) continue;
                int before = poison.Amount;
                await PoisonStrikePower.TriggerBlockableAsync(poison);
                Log($"毒（回合结束结算）：{creature.Name} 中毒 {before} → {poison.Amount} 层（伤害可被格挡）");
            }
            catch (Exception e) { Log("中毒结算失败: " + e.Message); }
        }
    }

    /// <summary>
    /// ★★ v0.2.1523（用户 2026-12-20：「**魔法炸弹、恶咒、抑制这些会在获得后一直生效吗？如果是的话
    /// 改成砂忍存活时一直生效**」）：
    ///   · `HexPower`（恶咒）= 「**幽灵骑士**存活时，你的所有卡牌获得虚无」；
    ///   · `DampenPower`（抑制）= 「**魔法骑士**存活时，你的所有卡牌被降级」；
    ///   · `MagicBombPower`（魔法炸弹）= 「在你的回合结束时受到 20 点伤害。如果**魔法骑士**死亡，消除这一效果」。
    ///   反编译确认它们的「结束时消除」判据是**施加者（Applier）死亡** / 记下的 caster 死光，
    ///   而我们是「施加者 = 目标玩家自己」⇒ 那两者**整场都不会被移除**（恶咒/抑制会一直挂着），
    ///   魔法炸弹则是回合结束打 1 点后自己消失。
    ///   ⇒ 砂忍一死就把这三层从玩家身上摘掉（= 变成「砂忍存活时一直生效」）。
    /// </summary>
#if STS2_113
    // ⚠ `PowerModel.AfterDeath` 只有 0.113 / 0.115 才有（0.111 的 `PowerModel` 没这个方法，
    //   见 `.refs\sts2_111.dll` 的 members）⇒ 0.111 那份构建不带这条清理。
    public override async Task AfterDeath(PlayerChoiceContext choiceContext, Creature creature, CardModel? source,
                                          bool wasRemovalPrevented, float deathAnimLength)
    {
        if (wasRemovalPrevented) return;
        try
        {
            var owner = Owner;
            if (owner == null || !ReferenceEquals(creature, owner)) return;
            var combat = owner.CombatState;
            if (combat == null) return;
            var names = new List<string>();
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive || c.Side == owner.Side) continue;
                foreach (var p in new List<PowerModel>(c.Powers ?? new List<PowerModel>()))
                {
                    if (p == null) continue;
                    string n = p.GetType().Name;
                    if (n != "HexPower" && n != "DampenPower" && n != "MagicBombPower") continue;
                    await PowerCmd.Remove(p);
                    names.Add(n);
                }
            }
            if (names.Count > 0) Log("砂忍死亡 ⇒ 摘掉「只在她存活时生效」的层：" + string.Join(", ", names));
        }
        catch (Exception e) { Log("砂忍死亡清理失败: " + e.Message); }
    }
#endif

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                                   IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player) return;
        if (participants == null) return;
        foreach (var player in participants)
        {
            if (player == null || !player.IsAlive) continue;
            try
            {
                int block = player.Block;
                bool fromCarry = false;
                if (block <= 0)
                {
                    if (!_blockCarry.TryGetValue(player, out var carried)) continue;
                    _blockCarry.Remove(player);          // 一次性
                    block = Math.Max(0, carried);
                    fromCarry = block > 0;
                }
                else
                {
                    _blockCarry.Remove(player);          // 有真实格挡 ⇒ 旧暂存丢掉
                }
                if (block <= 0) continue;

                int removed = await ReduceDoomAsync(choiceContext, player, block);
                if (removed > 0)
                {
                    try { await CharacterBosses.Core.GameCompatExtra.LoseBlock(choiceContext, player, removed, Owner); }
                    catch (Exception e) { Log("扣格挡失败: " + e.Message); }
                }
                if (_logs++ <= 60)
                    Logger.Log($"[CharBoss] 砂忍 sabi①：玩家格挡 {block}" +
                               (fromCarry ? "(上回合暂存)" : string.Empty) + $" → 抵消灾厄 {removed}");
            }
            catch (Exception e)
            {
                Log("①格挡抵灾厄失败: " + e.Message);
            }
        }
        await Task.CompletedTask;
    }

    /// <summary>记下玩家这一回合结束时的格挡（下一回合开始时若读不到实时格挡就用它）。</summary>
    /// <remarks>★ v0.2.1523：同一个 `BeforeSideTurnEnd` 里也已经把「中毒回合结束结算」做掉了，
    /// 见上面那个 `BeforeSideTurnEnd`（本类只允许有一个）。</remarks>
    private Task SaveBlockCarryAsync(IEnumerable<Creature>? participants)
    {
        if (participants != null)
        {
            foreach (var player in participants)
            {
                if (player == null || !player.IsAlive) continue;
                try { _blockCarry[player] = Math.Max(0, player.Block); } catch { /* 忽略 */ }
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>把玩家的灾厄减掉 <paramref name="amount"/>（不低于 0），返回实际减掉多少。</summary>
    private async Task<int> ReduceDoomAsync(PlayerChoiceContext ctx, Creature player, int amount)
    {
        int doom = 0;
        try { doom = player.GetPower<DoomPower>()?.Amount ?? 0; } catch { doom = 0; }
        int use = Math.Min(doom, Math.Max(0, amount));
        if (use <= 0) return 0;
        try
        {
            var power = player.GetPower<DoomPower>();
            if (power != null)
            {
                power.SetAmount(Math.Max(0, power.Amount - use), true);
                return use;
            }
        }
        catch (Exception e)
        {
            Log("直接减灾厄失败，退回 Apply: " + e.Message);
        }
        try { await PowerCmd.Apply<DoomPower>(ctx, player, -use, Owner, null, false); }
        catch (Exception e) { Log("减灾厄 Apply 失败: " + e.Message); return 0; }
        return use;
    }

    /// <summary>蕾忍身上现在的沙壁层数（拿不到按 0）。</summary>
    internal static int SandWallAmount(Creature? creature)
    {
        try
        {
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "SandWall") continue;
                return (int)Math.Round((double)p.Amount);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }
}
