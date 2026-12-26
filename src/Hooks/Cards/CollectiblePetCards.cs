#if STS2_113
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Powers;

namespace CharacterBosses.Cards;

/// <summary>
/// ★★★ v0.2.1638（用户 2026-12-25）：**为一层的敌方奥斯提 / 瓦皮也做收藏家藏品**。
///
/// 两张都是「衍生」牌（`CardRarity.Token`，和崩坠自己的藏品牌一样），
/// 关键词照我们藏品的统一规则：**都有虚无**；非能力牌再加**消耗**
/// （所以 奥斯提（能力）= 只有虚无；瓦皮（技能）= 虚无 + 消耗）。
///
/// 掉落口径（用户原话）：「只有战斗中**敌方**奥斯提/瓦皮死亡才会出现，
/// 同一只奥斯提即使死亡多次也只会掉一张藏品」——落地在
/// `Core.DownfallCollectibleCompat.NoteEnemyPetDied` + `EnsurePetDeathHooks`。
/// </summary>
internal static class CollectiblePetArt
{
    internal const string OstyPng = "res://CharacterBosses/images/cards/collectible_osty.png";
    internal const string WappyPng = "res://CharacterBosses/images/cards/collectible_wappy.png";

    internal static string ExistingOrMissing(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && Godot.ResourceLoader.Exists(path)) return path;
        }
        catch { /* 走缺图 */ }
        return CardModel.MissingPortraitPath;
    }

    /// <summary>
    /// 卡池：**优先用崩坠的「藏品池」**（藏品牌那套紫色框就是它画的）；
    /// 拿不到就退回原版 token 池（至少不空指针）。
    /// </summary>
    internal static CardPoolModel? CollectiblePool()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? t = null;
                try { t = asm.GetType("Collector.CollectorCode.Core.CollectibleCardPool", false); }
                catch { t = null; }
                if (t == null) continue;
                var inst = ModelDb.AllCardPools?.FirstOrDefault(p => p != null && p.GetType() == t);
                if (inst != null) return inst;
            }
        }
        catch { /* 走下面的兜底 */ }
        try
        {
            var id = ModelDb.GetId(typeof(MegaCrit.Sts2.Core.Models.Cards.TheEmperor));
            var emperor = id == null ? null : ModelDb.GetById<CardModel>(id);
            return emperor?.Pool;
        }
        catch { return null; }
    }
}

/// <summary>
/// **奥斯提 · 藏品**（1 费 · 能力 · 衍生）：虚无。
/// 召唤 5（升级 7）；在你的回合开始时，召唤 2（升级 3）；在你的回合开始时，将 1 张扫荡凝视加入你的手牌。
/// 三段分别对应：`OstyCmd.Summon` / 我们自己的 `PhylacteryUnboundPower`（无界命匣）/ 原版 `SentryModePower`。
/// </summary>
public sealed class OstieCollectible : CardModel
{
    public override string PortraitPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.OstyPng);
    protected override string PortraitPngPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.OstyPng);
    public override CardPoolModel Pool => CollectiblePetArt.CollectiblePool()!;

    public OstieCollectible() : base(1, CardType.Power, CardRarity.Token, TargetType.Self) { }

    protected override IEnumerable<DynamicVar> CanonicalVars
        => new DynamicVar[]
        {
            new DynamicVar("Summon", 5m),          // 打出时召唤 5（升级 +2 → 7）
            new DynamicVar("Unbound", 2m),         // 「无界命匣」层数 2（升级 +1 → 3）
        };

    /// <summary>能力牌：只有**虚无**（不带消耗，和藏品统一规则一致）。</summary>
    public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Ethereal };

    protected override void OnUpgrade()
    {
        DynamicVars["Summon"].UpgradeValueBy(2m);      // 5 → 7
        DynamicVars["Unbound"].UpgradeValueBy(1m);     // 2 → 3
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            var owner = Owner;
            var me = owner?.Creature;
            if (owner == null || me == null) return;

            decimal summon = DynamicVars["Summon"].BaseValue;
            decimal unbound = DynamicVars["Unbound"].BaseValue;

            // ① 直接召唤 5（升级 7）
            await OstyCmd.Summon(choiceContext, owner, summon, this);

            // ② 无界命匣（每回合开始召唤 X）
            await PowerCmd.Apply<PhylacteryUnboundPower>(choiceContext, me, unbound, me, this);

            // ③ 原版「哨卫模式」1 层（回合开始给 1 张扫荡凝视）
            await PowerCmd.Apply<SentryModePower>(choiceContext, me, 1m, me, this);

            Logger.Log($"[CharBoss] 藏品·奥斯提：召唤 {summon} ＋ 无界命匣 {unbound} 层 ＋ 哨卫模式 1 层");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品·奥斯提 打出失败: " + e.Message);
        }
    }
}

/// <summary>
/// **瓦皮 · 藏品**（3 费 · 技能 · 衍生，升级 2 费）：虚无 + 消耗。
/// 召唤一只 30/30 的瓦皮；若你已有瓦皮，改为将其复活并恢复其全部生命值。
/// </summary>
public sealed class WappyCollectible : CardModel
{
    public override string PortraitPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.WappyPng);
    protected override string PortraitPngPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.WappyPng);
    public override CardPoolModel Pool => CollectiblePetArt.CollectiblePool()!;

    public WappyCollectible() : base(3, CardType.Skill, CardRarity.Token, TargetType.Self) { }

    public override IEnumerable<CardKeyword> CanonicalKeywords
        => new[] { CardKeyword.Ethereal, CardKeyword.Exhaust };

    protected override void OnUpgrade()
    {
        // 3 费 → 2 费：`CardEnergyCost._base` 是私有的，只能反射改（改完刷一次面板）
        try
        {
            var f = typeof(CardEnergyCost).GetField("_base",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (f != null)
            {
                f.SetValue(EnergyCost, 2);
                InvokeEnergyCostChanged();
                return;
            }
        }
        catch { /* 走下面的兜底 */ }
        try { EnergyCost.SetThisCombat(2, true); } catch { /* 忽略 */ }
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            var player = Owner;
            var me = player?.Creature;
            var combat = me?.CombatState;
            if (player == null || me == null || combat == null) return;

            // ① 已经有活着的瓦皮 ⇒ 回满血（= 用户口径「已有瓦皮就复活并恢复全血」；
            //    已经死掉的那只在原版里会被移除，用下面同一条路重新召一只即可）
            Creature? existing = null;
            try { existing = playerCombatPets(player).FirstOrDefault(c => IsWuppy(c) && !c.IsDead); }
            catch { existing = null; }
            if (existing != null)
            {
                try
                {
                    existing.SetMaxHpInternal(Math.Max(existing.MaxHp, 30));
                    existing.SetCurrentHpInternal(existing.MaxHp);
                    Logger.Log($"[CharBoss] 藏品·瓦皮：已有瓦皮 ⇒ 恢复满血（{existing.CurrentHp}/{existing.MaxHp}）");
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 藏品·瓦皮 回血失败: " + e.Message);
                }
                return;
            }

            // ② 没有 ⇒ 照原版「瓦皮」遗物的做法召一只 30/30
            var monster = ModelDb.Monster<MegaCrit.Sts2.Core.Models.Monsters.Wuppy>().ToMutable();
            var wappy = combat.CreateCreature(monster, me.Side, null);
            await PowerCmd.Apply<WuppysLoyaltyPower>(choiceContext, wappy, 1m, null, null);
            wappy.SetMaxHpInternal(30);
            wappy.SetCurrentHpInternal(30);
            await PlayerCmd.AddPet(wappy, player);
            Logger.Log($"[CharBoss] 藏品·瓦皮：召唤 30/30 瓦皮（{wappy.CurrentHp}/{wappy.MaxHp}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品·瓦皮 打出失败: " + e.Message);
        }
    }

    private static IEnumerable<Creature> playerCombatPets(Player player)
    {
        var pcs = player.PlayerCombatState;
        if (pcs == null) yield break;
        var f = typeof(PlayerCombatState).GetField("_pets", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? typeof(PlayerCombatState).GetField("Pets", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (f?.GetValue(pcs) is IEnumerable<Creature> pets)
        {
            foreach (var c in pets) if (c != null) yield return c;
        }
    }

    private static bool IsWuppy(Creature? c)
    {
        try
        {
            if (c == null) return false;
            var t = c.Monster?.GetType().FullName ?? string.Empty;
            return t.Contains("Wuppy", StringComparison.OrdinalIgnoreCase)
                   || t.Contains("Wappy", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}
#endif
