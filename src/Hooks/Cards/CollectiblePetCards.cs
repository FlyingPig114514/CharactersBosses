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
    // ★ v0.2.1639：卡面改成「紫底 + 怪物本体（会动）」的 overlay（见 Patches/CollectibleCardOverlayPatch）；
    //   这里的静态图只是叠不上时的兜底 ⇒ 用那张紫色漩涡，不要再拿别的牌的原版卡图。
    internal const string OstyPng = "res://CharacterBosses/images/cards/collectible_purple_swirl.png";
    internal const string WappyPng = "res://CharacterBosses/images/cards/collectible_purple_swirl.png";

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
    /// **卡池 = 原版的「衍生」池**（`TokenCardPool`）。
    /// 崩坠自己的藏品牌挂的是它自家的 `CollectibleCardPool`，而玩家翻的那一页「衍生」
    /// 列的是 `TokenCardPool` 的成员 ⇒ 只有放进这个池，图鉴里才找得到（用户 2026-12-25 反馈）。
    /// 拿不到就退回「皇帝」那张牌所在的池（同样是 token）。
    /// </summary>
    internal static CardPoolModel? TokenPool()
    {
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool);
            var inst = ModelDb.AllCardPools?.FirstOrDefault(p => p != null && p.GetType() == t);
            if (inst != null) return inst;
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

    private static bool _poolRegistered;

    /// <summary>
    /// ★★★ v0.2.1639：**把两张新藏品塞进「衍生」池的成员表**。
    /// `CardPoolModel.AllCardIds` 是从私有 `_allCards`（`CardModel[]`）现算的
    /// ⇒ 直接追加这两张的 canonical 实例进 `_allCards`、再把 `_allCardIds` 清掉让它重算。
    /// 只做一次；失败只记一行日志，绝不影响战斗。
    /// </summary>
    internal static void EnsureInTokenPool()
    {
        if (_poolRegistered) return;
        _poolRegistered = true;
        try
        {
            var pool = TokenPool();
            if (pool == null)
            {
                Logger.Log("[CharBoss] 藏品卡池：找不到「衍生」(TokenCardPool) ⇒ 图鉴里看不到这两张");
                return;
            }
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            var fCards = typeof(CardPoolModel).GetField("_allCards", F);
            var fIds = typeof(CardPoolModel).GetField("_allCardIds", F);
            if (fCards == null)
            {
                Logger.Log("[CharBoss] 藏品卡池：反射不到 _allCards ⇒ 放弃登记");
                return;
            }

            var add = new List<CardModel>();
            foreach (var t in new[] { typeof(OstieCollectible), typeof(WappyCollectible) })
            {
                try
                {
                    var id = ModelDb.GetId(t);
                    var inst = id == null ? null : ModelDb.GetById<CardModel>(id);
                    if (inst != null) add.Add(inst);
                }
                catch { /* 忽略这一张 */ }
            }
            if (add.Count == 0)
            {
                Logger.Log("[CharBoss] 藏品卡池：ModelDb 里拿不到我们的藏品实例 ⇒ 跳过登记");
                return;
            }

            var cur = fCards.GetValue(pool) as CardModel[] ?? Array.Empty<CardModel>();
            if (cur.Any(c => c != null && add.Any(a => a != null && a.Id == c.Id))) return;
            var merged = cur.Concat(add).ToArray();
            fCards.SetValue(pool, merged);
            try { fIds?.SetValue(pool, null); } catch { /* 让它自己重算 */ }
            Logger.Log($"[CharBoss] 藏品卡池：已把 {add.Count} 张新藏品（奥斯提 / 瓦皮）加进「衍生」池" +
                       $"（成员 {cur.Length} → {merged.Length}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品卡池：登记失败（忽略）: " + e.Message);
        }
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
    public override CardPoolModel Pool { get { CollectiblePetArt.EnsureInTokenPool(); return CollectiblePetArt.TokenPool()!; } }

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
    public override CardPoolModel Pool { get { CollectiblePetArt.EnsureInTokenPool(); return CollectiblePetArt.TokenPool()!; } }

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
