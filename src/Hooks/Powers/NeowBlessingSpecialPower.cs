using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Powers;

/// <summary>
/// 「涅奥的祝福」玩家版里，**原版没有现成能力**的那四条规则的载体（用户 2026-11-30）。
///
/// 每条规则一个 power（不可见、不叠层），由 <see cref="Core.NeowBlessingPlayer"/> 在每场战斗开始时按层数挂上：
/// <list type="number">
/// <item><b>猎人 2 层</b>：每回合开始，手牌里耗能最高的一张牌，本回合耗能在 0~3 之间随机（<see cref="SilentBlessingCostPower"/>）；</item>
/// <item><b>机器人 2 层</b>：每生成 5 个球，获得 1 点集中（<see cref="DefectBlessingOrbPower"/>，可见，名「彩虹」）；</item>
/// <item><b>战士 3 层</b>：每当你给敌人施加易伤时，再给 1 层虚弱（<see cref="IroncladBlessingVulnWeakPower"/>）；</item>
/// <item><b>机器人 3 层</b>：每打出一张能力牌 +1 集中（<see cref="DefectBlessingPowerFocusPower"/>，可见，名「好奇」）；</item>
/// <item><b>机器人 3 层</b>：每回合第一次抽到状态牌时，把它消耗掉并 +1 能量、+1 抽牌（<see cref="DefectBlessingStatusPower"/>，可见，名「燃料」）。</item>
/// </list>
/// </summary>
internal abstract class NeowBlessingSpecialPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPlayVfx => false;

    protected override bool IsVisibleInternal => false;

    /// <summary>
    /// 这条规则对应的 power 类型（**不要为了拿类型去 new 一个实例**）。
    ///
    /// ⚠ v0.2.1031：以前是 `Create(which)` 先造一个实例再调 `PowerCmd.Apply(power, …)`，
    ///   实机日志报 `ModelDb already contains ID POWER.SILENT_BLESSING_COST_POWER mapped to type
    ///   CharacterBosses.Powers.SilentBlessingCostPower, but you are…` ——
    ///   手工 new 出来的实例会让这个 Id 被登记两次。现在只取 `Type`，
    ///   实例统一由原版 `PowerCmd.Apply<T>` 从 ModelDb 造。
    /// </summary>
    internal static Type? TypeOf(Core.NeowBlessingPlayer.Special which) => which switch
    {
        Core.NeowBlessingPlayer.Special.SilentRandomCost => typeof(SilentBlessingCostPower),
        Core.NeowBlessingPlayer.Special.DefectOrbFocus => typeof(DefectBlessingOrbPower),
        Core.NeowBlessingPlayer.Special.IroncladVulnWeak => typeof(IroncladBlessingVulnWeakPower),
        Core.NeowBlessingPlayer.Special.DefectStatusDraw => typeof(DefectBlessingStatusPower),
        Core.NeowBlessingPlayer.Special.DefectPowerFocus => typeof(DefectBlessingPowerFocusPower),
        _ => null,
    };

    internal static PowerModel? Create(Core.NeowBlessingPlayer.Special which) => which switch
    {
        Core.NeowBlessingPlayer.Special.SilentRandomCost => new SilentBlessingCostPower(),
        Core.NeowBlessingPlayer.Special.DefectOrbFocus => new DefectBlessingOrbPower(),
        Core.NeowBlessingPlayer.Special.IroncladVulnWeak => new IroncladBlessingVulnWeakPower(),
        Core.NeowBlessingPlayer.Special.DefectStatusDraw => new DefectBlessingStatusPower(),
        Core.NeowBlessingPlayer.Special.DefectPowerFocus => new DefectBlessingPowerFocusPower(),
        _ => null,
    };

    /// <summary>这条 power 是不是挂在这位玩家身上（统一判据）。</summary>
    protected bool OwnedBy(Player? player)
    {
        try { return player != null && Owner?.Player != null && ReferenceEquals(player, Owner.Player); }
        catch { return false; }
    }
}

/// <summary>猎人 2 层：每回合开始，手牌里**耗能最高**的一张牌，本回合耗能在 0~3 之间随机。</summary>
internal sealed class SilentBlessingCostPower : NeowBlessingSpecialPower
{
    private int _logs;

    /// <summary>
    /// ★ v0.2.1033（用户 2026-12-01）：「你把那个单独做成一个 buff 显示在玩家 buff 栏里吧，
    /// 图标就用『混乱』的，名字为**蛇眼？？？**」⇒ 这条规则不再隐形，带自己的标题 / 描述 / 图标
    /// （图标由 `BossSpecialPowerIconPatch` 指到原版「混乱」那张图）。
    /// </summary>
    protected override bool IsVisibleInternal => true;

    public override MegaCrit.Sts2.Core.Localization.LocString Title
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "SILENT_BLESSING_COST_POWER.title"); }
            catch { return base.Title; }
        }
    }

    public override MegaCrit.Sts2.Core.Localization.LocString Description
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "SILENT_BLESSING_COST_POWER.description"); }
            catch { return base.Description; }
        }
    }

    public override Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (!OwnedBy(player)) return Task.CompletedTask;
            var hand = player.PlayerCombatState?.Hand?.Cards;
            if (hand == null || hand.Count == 0) return Task.CompletedTask;

            CardModel? best = null;
            int bestCost = -1;
            foreach (var card in hand)
            {
                if (card == null) continue;
                int cost = 0;
                try { cost = card.EnergyCost.GetWithModifiers(CostModifiers.All); } catch { /* 忽略 */ }
                if (cost > bestCost) { bestCost = cost; best = card; }
            }
            if (best == null) return Task.CompletedTask;

            // ★★ v0.2.1174（联机不同步）：`Rng.Chaotic` 是**本机随机、不联网** ⇒ 两端这句牌会被定成
            //   不同的费用 ⇒ 手牌状态当场分叉。改成**只由同步状态算**（出牌者 NetId + 回合号 + 手牌数）。
            int seedMix;
            try { seedMix = (int)((best.Owner?.NetId ?? 0UL) % 100000UL); } catch { seedMix = 0; }
            int roundNo;
            try { roundNo = Math.Max(1, best.Owner?.Creature?.CombatState?.RoundNumber ?? 1); } catch { roundNo = 1; }
            int handCount = 0;
            try { handCount = hand.Count; } catch { handCount = 0; }
            int roll = (((seedMix % 4) + (roundNo * 3) % 4 + (handCount * 17) % 4) % 4 + 4) % 4;   // 0..3，两端一致
            best.EnergyCost.SetThisTurn(roll, false);                          // 可以是 0~3 里的任何值
            if (_logs++ < 12)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福（猎人）：本回合手牌最高费 {SafeEntry(best)}（原 {bestCost}）" +
                           $" ⇒ 随机成 {roll} 费");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福（猎人随机耗能）失败: " + e.Message); }
        return Task.CompletedTask;
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>机器人 2 层：**每凑齐 5 种不同的充能球各一个**，获得 1 点集中。</summary>
/// <remarks>
/// ★ v0.2.1038（用户 2026-12-02）：做成**可见 buff**「彩虹」，
/// 且每次只 +1 集中（原来是 +2，用户要求削弱）。
/// ★ v0.2.1039（用户附截图「彩虹和燃料的图标没有」）：图标**不再自己造**，
/// 统一走 `BossSpecialPowerIconPatch` 的通用规则 ⇒ 原版「好奇」那颗灯泡。
/// ★ v0.2.1043（用户 2026-12-03）：「改成每生成 5 种不同的球获得 1 点集中。你就检测 5 种球各生成了几个，
///   每凑齐一套（每种球一个）就给 1 集中」——所以不再数「任意 5 颗」，而是按**球种计数**：
///   每颗球给对应球种记一笔，一旦「有球种的计数 ≥1 的种数达到 5」，就从其中 5 种各扣 1（= 消耗一套）并 +1 集中。
///   只认过 5 种时也不会被第 6 种（模组加的球）带偏：凑的是「5 种各不相同」。
/// </remarks>
internal sealed class DefectBlessingOrbPower : NeowBlessingSpecialPower
{
    /// <summary>一套需要几种不同的球。</summary>
    private const int OrbKindsPerSet = 5;

    /// <summary>球种 → 还没被消耗掉的计数。</summary>
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    private int _sets;
    private int _logs;

    protected override bool IsVisibleInternal => true;

    public override MegaCrit.Sts2.Core.Localization.LocString Title
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_ORB_POWER.title"); }
            catch { return base.Title; }
        }
    }

    public override MegaCrit.Sts2.Core.Localization.LocString Description
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_ORB_POWER.description"); }
            catch { return base.Description; }
        }
    }

    public override async Task AfterOrbChanneled(PlayerChoiceContext choiceContext, Player player, OrbModel orb)
    {
        try
        {
            if (!OwnedBy(player) || Owner == null) return;

            string kind = OrbKindOf(orb);
            _counts[kind] = _counts.TryGetValue(kind, out var had) ? had + 1 : 1;

            // 有几种球「至少各有一颗」
            int kindsReady = 0;
            foreach (var kv in _counts) if (kv.Value > 0) kindsReady++;
            if (kindsReady < OrbKindsPerSet) return;

            // 凑齐一套：从**计数最多的 5 种**里各扣 1（等价于「每种球一个」），然后 +1 集中
            var pick = new List<KeyValuePair<string, int>>();
            foreach (var kv in _counts) if (kv.Value > 0) pick.Add(kv);
            pick.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < OrbKindsPerSet && i < pick.Count; i++)
            {
                string key = pick[i].Key;
                _counts[key] = Math.Max(0, _counts[key] - 1);
            }

            _sets++;
            await PowerCmd.Apply<FocusPower>(choiceContext, Owner, 1m, Owner, null);
            if (_logs++ < 12)
            {
                var parts = new List<string>();
                foreach (var kv in _counts) parts.Add($"{kv.Key}={kv.Value}");
                Logger.Log($"[CharBoss] 涅奥的祝福（机器人·彩虹）：已凑齐第 {_sets} 套（5 种球各一个）⇒ 获得 1 点集中" +
                           $"（余下计数：{string.Join(" ", parts)}）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福（凑齐 5 种球 +1 集中）失败: " + e.Message); }
    }

    /// <summary>这颗球是哪种（用类型名，不涉及本地化；闪电/冰霜/黑暗/等离子/玻璃…）。</summary>
    private static string OrbKindOf(OrbModel? orb)
    {
        try
        {
            if (orb == null) return "?";
            string name = orb.GetType().Name;
            if (!string.IsNullOrEmpty(name)) return name;
            try { return orb.Id.Entry ?? "?"; } catch { return "?"; }
        }
        catch { return "?"; }
    }
}

/// <summary>机器人 3 层：每打出一张**能力牌**，获得 1 点集中。</summary>
/// <remarks>
/// ★ v0.2.1038（用户 2026-12-02）：做成**可见 buff**「好奇」（图标用原版「好奇」`res://images/powers/curious_power.png`），
/// 但**不是**原版那个好奇心 buff —— 是 Mod 自己的 power，只是借它的图标与名字。
/// </remarks>
internal sealed class DefectBlessingPowerFocusPower : NeowBlessingSpecialPower
{
    private int _logs;

    protected override bool IsVisibleInternal => true;

    public override MegaCrit.Sts2.Core.Localization.LocString Title
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_FOCUS_POWER.title"); }
            catch { return base.Title; }
        }
    }

    public override MegaCrit.Sts2.Core.Localization.LocString Description
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_FOCUS_POWER.description"); }
            catch { return base.Description; }
        }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            if (Owner == null || cardPlay == null) return;
            var card = cardPlay.Card;
            if (card?.Owner == null) return;
            if (!OwnedBy(card.Owner)) return;
            if (card.Type != CardType.Power) return;

            await PowerCmd.Apply<FocusPower>(choiceContext, Owner, 1m, Owner, card);
            if (_logs++ < 12)
            {
                string entry;
                try { entry = card.Id.Entry; } catch { entry = "?"; }
                Logger.Log($"[CharBoss] 涅奥的祝福（机器人·好奇）：打出能力牌 {entry} ⇒ +1 集中");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福（能力牌 +1 集中）失败: " + e.Message); }
    }
}

/// <summary>战士 3 层：每当你给敌人施加**易伤**时，再给 1 层**虚弱**。</summary>
/// <remarks>
/// ★ v0.2.1043（用户 2026-12-03）：「3 层每当你给予易伤时给予 1 层虚弱（也做成独立 buff，
/// 叫**冠军腰带**，图标用好奇）」。所以这条不再是隐形规则，而是带自己名字/描述/图标的可见 buff
/// （图标走 `BossSpecialPowerIconPatch` 的通用规则 = 原版好奇灯泡）。
/// </remarks>
internal sealed class IroncladBlessingVulnWeakPower : NeowBlessingSpecialPower
{
    private int _logs;

    protected override bool IsVisibleInternal => true;

    public override MegaCrit.Sts2.Core.Localization.LocString Title
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "IRONCLAD_CHAMPION_BELT_POWER.title"); }
            catch { return base.Title; }
        }
    }

    public override MegaCrit.Sts2.Core.Localization.LocString Description
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "IRONCLAD_CHAMPION_BELT_POWER.description"); }
            catch { return base.Description; }
        }
    }

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
                                                       decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            if (Owner == null || power == null || applier == null) return;
            if (!ReferenceEquals(applier, Owner)) return;          // 只算「你施加的」
            if (amount <= 0m) return;
            if (power is not VulnerablePower) return;

            var target = power.Owner;
            if (target == null || ReferenceEquals(target, Owner)) return;

            await PowerCmd.Apply<WeakPower>(choiceContext, target, 1m, Owner, null);
            if (_logs++ < 12)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福（战士）：给 {target.Name} 易伤 → 额外 1 层虚弱");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福（易伤追加虚弱）失败: " + e.Message); }
    }
}

/// <summary>机器人 3 层：每回合**第一次**抽到状态牌时，把它消耗掉并 +1 能量、+1 抽牌。</summary>
/// <remarks>
/// ★ v0.2.1038（用户 2026-12-02）：做成**可见 buff**「燃料」。
/// ★ v0.2.1039：图标同样改用原版「好奇」灯泡（走 `BossSpecialPowerIconPatch` 的通用规则）。
/// </remarks>
internal sealed class DefectBlessingStatusPower : NeowBlessingSpecialPower
{
    private bool _usedThisTurn;
    private int _logs;

    protected override bool IsVisibleInternal => true;

    public override MegaCrit.Sts2.Core.Localization.LocString Title
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_STATUS_POWER.title"); }
            catch { return base.Title; }
        }
    }

    public override MegaCrit.Sts2.Core.Localization.LocString Description
    {
        get
        {
            try { return new MegaCrit.Sts2.Core.Localization.LocString("powers", "DEFECT_BLESSING_STATUS_POWER.description"); }
            catch { return base.Description; }
        }
    }

    public override Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try { if (OwnedBy(player)) _usedThisTurn = false; }
        catch { /* 忽略 */ }
        return Task.CompletedTask;
    }

    public override async Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        try
        {
            if (_usedThisTurn || card?.Owner == null || Owner == null) return;
            if (!OwnedBy(card.Owner)) return;

            bool isStatus = false;
            try { isStatus = card.Type == CardType.Status; } catch { /* 忽略 */ }
            if (!isStatus) return;

            _usedThisTurn = true;

            string entry;
            try { entry = card.Id.Entry; } catch { entry = "?"; }

            await CardCmd.Exhaust(choiceContext, card, false, false);

            var player = card.Owner;
            var pcs = player.PlayerCombatState;
            if (pcs != null) pcs.Energy += 1;
            await CardPileCmd.Draw(choiceContext, 1m, player, false);

            if (_logs++ < 12)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福（机器人）：本回合首次抽到状态牌 {entry} ⇒ 消耗掉，+1 能量 +1 抽牌");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福（状态牌换资源）失败: " + e.Message); }
    }
}
