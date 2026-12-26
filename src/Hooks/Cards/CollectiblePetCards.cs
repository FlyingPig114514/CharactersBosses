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
    private static readonly HashSet<Type> _officiallyAdded = new();
    private static bool _officialLogged;

    private static readonly Type[] OurCardTypes =
    {
        typeof(OstieCollectible), typeof(WappyCollectible), typeof(PaelsLegionCollectible),
    };

    /// <summary>
    /// ★★★ v0.2.1641（用户 2026-12-25「没在衍生里看到它们」）：**走官方接口把两张藏品挂进「衍生」池**
    /// —— `ModHelper.AddModelToPool` 就是游戏的「模组卡牌进卡池」正门
    /// （`CardPoolModel.AllCards` 里的 `ConcatModelsFromMods` 读它；崩坠的 `[Pool(...)]` 也走这里）。
    /// 必须在卡池第一次被枚举（= 冻结）之前调用 ⇒ 挂在 `ModelDb.Init` 前缀上
    /// （见 `Patches/CollectibleTokenPoolPatch`）。失败不抛，还有 `EnsureInTokenPool` 手动补登记兜底。
    /// </summary>
    internal static void RegisterInTokenPoolOfficially()
    {
        try
        {
            int ok = 0;
            foreach (var t in OurCardTypes)
            {
                if (_officiallyAdded.Contains(t)) { ok++; continue; }
                try
                {
                    MegaCrit.Sts2.Core.Modding.ModHelper.AddModelToPool(
                        typeof(MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool), t);
                    _officiallyAdded.Add(t);
                    ok++;
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 藏品卡池：官方登记 {t.Name} 失败: {e.GetType().Name}: {e.Message}");
                }
            }
            if (!_officialLogged && ok > 0)
            {
                _officialLogged = true;
                Logger.Log($"[CharBoss] 藏品卡池：已用 ModHelper.AddModelToPool 登记 {ok} 张新藏品进「衍生」(TokenCardPool)");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品卡池：官方登记整体失败（忽略）: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// ★★★ v0.2.1639/1641：**保底把两张新藏品塞进「衍生」池的成员表**。
    /// 图鉴 `NCardLibrary._Ready` 是从 `ModelDb.AllCards` 现列牌的，而 `ModelDb.AllCards` 又是
    /// 各卡池 `AllCards` 拼出来的 ⇒ 塞进 `TokenCardPool._allCards` 就看得见（`_allCardIds` 清掉让它重算）。
    /// 只做一次；失败**不置位**（下个时机还能重试），绝不影响战斗。
    /// </summary>
    internal static void EnsureInTokenPool()
    {
        if (_poolRegistered) return;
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

            // ⚠ v0.2.1641 修：**必须先让池子自己生成一遍**。`_allCards` 为 null 时 `AllCards` getter 才去调
            //   `GenerateAllCards()`；上一版直接读私有字段拿到 null ⇒ 写成「只有这两张」，
            //   39 张原版衍生牌（含「哨卫模式」要用的扫荡凝视）会被整批冲掉。
            var cur = new List<CardModel>();
            var all = pool.AllCards;
            if (all != null) cur.AddRange(all.Where(c => c != null));

            var ours = new List<CardModel>();
            int missing = 0;
            foreach (var t in OurCardTypes)
            {
                CardModel? inst = null;
                try { inst = ModelDb.GetByIdOrNull<CardModel>(ModelDb.GetId(t)); }
                catch { inst = null; }
                if (inst == null) missing++;
                else ours.Add(inst);
            }
            if (ours.Count == 0)
            {
                Logger.Log($"[CharBoss] 藏品卡池：ModelDb 里拿不到我们的藏品实例（缺 {missing} 张）⇒ 跳过登记");
                return;
            }

            var need = ours.Where(o => !cur.Any(c => c.Id == o.Id)).ToList();
            if (need.Count == 0)
            {
                _poolRegistered = true;
                Logger.Log($"[CharBoss] 藏品卡池：「衍生」池里已经有这两张了（当前成员 {cur.Count}）⇒ 无需补登记");
                return;
            }

            var merged = cur.Concat(need).ToArray();
            fCards.SetValue(pool, merged);
            try { fIds?.SetValue(pool, null); } catch { /* 让它自己重算 */ }
            _poolRegistered = true;
            Logger.Log($"[CharBoss] 藏品卡池：已把 {need.Count} 张新藏品（奥斯提 / 瓦皮 / 佩尔的士兵）手动补进「衍生」池" +
                       $"（成员 {cur.Count} → {merged.Length}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品卡池：登记失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 图鉴**网格** `NCardLibraryGrid._Ready` 之后的体检：从它的 `_allCards` / `_unlockedCards`
    /// 数一下我们的两张牌到底有没有被列进去、会不会被判成「锁住」。只记一次日志 ——
    /// 没截图也能从 mod_log 判断修没修好。
    /// </summary>
    internal static void LogLibraryProbe(object? libraryNode)
    {
        if (_libraryProbeLogged || libraryNode == null) return;
        _libraryProbeLogged = true;
        try
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            var t = libraryNode.GetType();
            var fList = t.GetField("_allCards", F);
            var fUnlocked = t.GetField("_unlockedCards", F);
            var list = fList?.GetValue(libraryNode) as System.Collections.IEnumerable;
            var unlocked = fUnlocked?.GetValue(libraryNode) as System.Collections.IEnumerable;

            int inList = 0, inUnlocked = 0, total = 0;
            var ids = new HashSet<ModelId>();
            foreach (var x in OurCardTypes)
            {
                try { ids.Add(ModelDb.GetId(x)); } catch { /* 忽略 */ }
            }
            int want = OurCardTypes.Length;
            if (list != null)
            {
                foreach (var o in list)
                {
                    if (o is not CardModel c) continue;
                    total++;
                    if (ids.Contains(c.Id)) inList++;
                }
            }
            if (unlocked != null)
            {
                foreach (var o in unlocked)
                {
                    if (o is ModelId id && ids.Contains(id)) inUnlocked++;
                }
            }
            Logger.Log($"[CharBoss] 藏品卡池：图鉴列的牌共 {total} 张，其中我们的藏品 {inList}/{want}（已解锁表 {inUnlocked}/{want}）" +
                       $" ⇒ {(inList == want ? "「衍生」页应能看到它们" : "★ 还是缺 —— 看上面的登记日志")}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品卡池：图鉴体检失败（忽略）: " + e.Message);
        }
    }

    private static bool _libraryProbeLogged;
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
        // 3 费 → 2 费。★ v0.2.1646：走官方 `CardEnergyCost.UpgradeBy(-1)` —— 它会置 `WasJustUpgraded`，
        //   图鉴「显示升级版」时耗能才会像原版那样标绿。上一版是反射硬改私有 `_base`，
        //   数值对、但那个标志没置 ⇒ 卡面上看不出耗能被升级降过。
        try
        {
            EnergyCost.UpgradeBy(-1);
            return;
        }
        catch { /* 走下面的兜底 */ }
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

/// <summary>
/// **佩尔的士兵 · 藏品**（2 费 · 能力 · 衍生，升级 1 费）：虚无。
/// 效果 = 原版「坚定不移」(`Unmovable`)：翻倍你每回合第一次从卡牌中获得的格挡。
///
/// ★★★ v0.2.1647（用户 2026-12-26）：
///   「给佩尔的士兵也加上，其藏品的效果和坚定不移相同，但是多了一条虚无；
///     只在**有佩尔的士兵的** boss 死亡时掉落」。
///   ⇒ 掉落在 `Core.DownfallCollectibleCompat`：本场若出现过敌方的「佩尔的士兵」（`PaelsLegion`），
///     并且确实打死了我们的 Boss，结算时给收藏家这张牌。
///   关键词照藏品统一规则：能力牌只带**虚无**（不加消耗）。
/// </summary>
public sealed class PaelsLegionCollectible : CardModel
{
    public override string PortraitPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.OstyPng);
    protected override string PortraitPngPath => CollectiblePetArt.ExistingOrMissing(CollectiblePetArt.OstyPng);
    public override CardPoolModel Pool { get { CollectiblePetArt.EnsureInTokenPool(); return CollectiblePetArt.TokenPool()!; } }

    public PaelsLegionCollectible() : base(2, CardType.Power, CardRarity.Token, TargetType.Self) { }

    /// <summary>能力牌：只有**虚无**（和另两张宠物藏品一致）。</summary>
    public override IEnumerable<CardKeyword> CanonicalKeywords => new[] { CardKeyword.Ethereal };

    protected override void OnUpgrade()
    {
        // 2 费 → 1 费（和原版「坚定不移」一样），走官方接口才会置 WasJustUpgraded
        try { EnergyCost.UpgradeBy(-1); }
        catch { try { EnergyCost.SetThisCombat(1, true); } catch { /* 忽略 */ } }
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            var owner = Owner;
            var me = owner?.Creature;
            if (owner == null || me == null) return;

            // 和原版 `Unmovable.OnPlay` 一字不差（VFX / 受击动画 / 能力本体）
            try
            {
                MegaCrit.Sts2.Core.Nodes.Vfx.NPowerUpVfx.CreateNormal(me);
                await CreatureCmd.TriggerAnim(me, "PowerUp", owner.Character.PowerUpAnimDelay);
            }
            catch { /* 纯表现 */ }

            await PowerCmd.Apply<UnmovablePower>(choiceContext, me, 1m, me, this);
            Logger.Log("[CharBoss] 藏品·佩尔的士兵：已获得「坚定不移」效果（每回合第一次从卡牌获得的格挡翻倍）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 藏品·佩尔的士兵 打出失败: " + e.Message);
        }
    }
}
#endif
