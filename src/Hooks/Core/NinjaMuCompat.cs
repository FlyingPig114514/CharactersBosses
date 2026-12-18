using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **姆忍（`LEXNINJA_MU`）专项兼容**（用户 2026-12-17 第二批）。
///
/// 这一批里属于「运行时行为」的三件事，数据改造在 <see cref="NinjaBossOverrides.PatchMu"/> 里：
/// <list type="number">
///   <item><b>特殊效果文案</b>：改成
///         「蕾忍的蕾克拉和辉星锁定为999。每当他受到攻击牌的伤害时，他随机丢弃1张手牌并抽1张牌。“哈姆杀所有”对蕾忍自己无效。」</item>
///   <item><b>死亡轮盘要可预测</b>：手牌里「下次挨攻击牌伤害时会被丢掉的那张」用**红框**标出来（华丽猎同款原版框），
///         而且**判据只用同步状态**（回合号 + 手牌内容算哈希）⇒ 多人局里各端算出同一张、弃的也是同一张。</item>
///   <item><b>剃刀牙（`RazorTooth`）**：影子玩家收不到遗物钩子 ⇒ 由我们在
///         `Hook.AfterCardPlayed` 的后缀里自己补「打出攻击/技能牌 ⇒ 本场战斗内升级」。</item>
/// </list>
/// </summary>
internal static class NinjaMuCompat
{
    internal const string MuKey = "LEXNINJA_MU";

    /// <summary>用户 2026-12-17 定的新「特殊效果」文案（`monsters.NINJA_MU_BOSS.special`）。</summary>
    private const string SpecialText =
        "蕾忍的[gold]蕾克拉[/gold]和[gold]辉星[/gold]锁定为[blue]999[/blue]。每当他受到[gold]攻击牌[/gold]的伤害时，" +
        "他随机丢弃[blue]1[/blue]张手牌并抽[blue]1[/blue]张牌。「哈姆杀所有」对蕾忍自己无效。";

    private static readonly Dictionary<string, string> MonsterOverrides = new(StringComparer.Ordinal)
    {
        ["NINJA_MU_BOSS.special"] = SpecialText,
    };

    // ── ① 特殊效果文案 ────────────────────────────────────────────────────
    /// <summary>把新文案合并进 `monsters` 表（幂等）。由 `LocTableOverrideApplyPatch` 在每次 `SetLanguageInternal` 之后调。</summary>
    internal static void ApplySpecialText(LocManager? mgr)
    {
        try
        {
            if (mgr == null) return;
            mgr.GetTable("monsters").MergeWith(MonsterOverrides);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 姆忍：特殊效果文案注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    // ── ② 「死亡轮盘」要丢的那张（同步、可预测）────────────────────────────
    /// <summary>
    /// 下一次挨攻击牌伤害时会被丢掉的那张牌。
    /// **只用同步状态算**：回合号 + 手牌各张的 entry（顺序也是同步的）⇒ 各端必然算出同一张。
    /// ⚠ 绝不能用 `string.GetHashCode()`（.NET 里每个进程的种子不同，联机会两端算出不同结果）。
    /// </summary>
    internal static CardModel? DoomedCard(CharBossMonster? boss)
    {
        try
        {
            var pcs = boss?.Shadow?.PlayerCombatState;
            var hand = pcs?.Hand?.Cards;
            if (hand == null || hand.Count == 0) return null;

            int h;
            unchecked
            {
                int acc = 17 + boss!.TurnNumber * 31;
                for (int i = 0; i < hand.Count; i++)
                {
                    string e = hand[i]?.Id?.Entry ?? "?";
                    for (int k = 0; k < e.Length; k++) acc = (acc * 131 + e[k]) & 0x7FFFFFFF;
                    acc = (acc * 131 + 0x2C) & 0x7FFFFFFF;   // 分隔符
                }
                h = acc;
            }
            int index = (h & 0x7FFFFFFF) % hand.Count;
            return hand[index];
        }
        catch { return null; }
    }

    // ── ③ 红框（华丽猎同款原版框）──────────────────────────────────────────
    private static readonly Dictionary<CharBossMonster, string> FrameSig = new();

    /// <summary>每帧刷新（`BossHandPanel.OnFrame` 调）。只有姆忍那一条会走，其余 Boss 一次引用比较就返回。</summary>
    internal static void RefreshFrames(CharBossMonster? boss, UI.BossHandPanel? panel)
    {
        try
        {
            if (boss == null || panel == null || panel.CellCards == null) return;
            if (!IsMu(boss)) return;

            var doomed = DoomedCard(boss);
            string sig = doomed?.Id?.Entry ?? "-";
            bool changed = !FrameSig.TryGetValue(boss, out var prev) || prev != sig;
            if (!changed) return;
            FrameSig[boss] = sig;

            foreach (var (node, card) in panel.CellCards())
            {
                bool hit = doomed != null && ReferenceEquals(card, doomed);
                UI.BossHandCard.SetCardFrame(node, hit ? UI.BossSlyPreview.FrameRed : UI.BossSlyPreview.FrameNone);
            }
            if (doomed != null)
            {
                Logger.Log($"[CharBoss] 姆忍：红框标出「下次挨打会被丢掉的那张」= {sig}（回合 {boss.TurnNumber}）");
            }
        }
        catch { /* 纯显示 */ }
    }

    internal static bool IsMu(CharBossMonster? boss)
    {
        try { return boss?.Def?.Key == MuKey; } catch { return false; }
    }

    // ── ④ 换掉附属的「随机丢 1 抽 1」，改成丢上面那同一张 ───────────────────
    /// <summary>
    /// 给附属的 `MuNinjaWheel.OnHit(CharBossMonster)` 挂前缀（**必须在附属程序集加载之后**调）。
    /// 它原来是「用 `Rng.Shuffle` 随机挑一张手牌丢掉再抽 1」→ 现在改成**丢掉红框标出的那一张**（各端同一张）。
    /// 抽 1 与重算计划仍走我们自己的管道（`BossPiles.DrawWithHooks` + `ReplanFromRealHand`）。
    /// </summary>
    internal static void InstallWheelPatch(Assembly ninjaAsm)
    {
        try
        {
            var type = ninjaAsm.GetType("CharBossesNinja.MuNinjaWheel", throwOnError: false);
            var onHit = type?.GetMethod("OnHit", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (onHit == null)
            {
                Logger.Log("[CharBoss] 姆忍：找不到 MuNinjaWheel.OnHit ⇒ 死亡轮盘仍是原版的随机挑法");
                return;
            }
            var prefix = typeof(NinjaMuCompat).GetMethod(nameof(WheelPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            new Harmony(ModEntry.ModId).Patch(onHit, prefix: new HarmonyMethod(prefix));
            Logger.Log("[CharBoss] 姆忍：死亡轮盘已接管 —— 丢的是红框标出的那一张（各端同一张）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 姆忍：接管 MuNinjaWheel.OnHit 失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>前缀：返回 false 表示不走附属原来那套。</summary>
    private static bool WheelPrefix(CharBossMonster __0)
    {
        Wheel(__0);
        return false;
    }

    /// <summary>
    /// ★ v0.2.1386：「死亡轮盘」的主体（丢红框那张 + 抽 1 + 重算计划）⇒ 抽成一个入口：
    /// 附属那只姆忍走前缀，**我们自己的姆忙（`HamoodBellyPower`）直接调它**。
    /// </summary>
    internal static void Wheel(CharBossMonster? boss)
    {
        try
        {
            var shadow = boss?.Shadow;
            var pcs = shadow?.PlayerCombatState;
            var hand = pcs?.Hand?.Cards;
            if (boss == null || shadow == null || pcs == null || hand == null) return;
            if (hand.Count <= 0) return;            // 空手：原版也是直接返回

            var doomed = DoomedCard(boss);
            if (doomed == null) return;
            try
            {
                pcs.Hand.RemoveInternal(doomed, true);
                pcs.DiscardPile.AddInternal(doomed, -1, true);
            }
            catch (Exception e) { Logger.Log("[CharBoss] 姆忍丢牌失败: " + e.Message); }

            BossPiles.DrawWithHooks(boss, pcs, 1, false, "姆忍：挨打丢1抽1");
            try { boss.ReplanFromRealHand("姆忍：挨打丢1抽1"); }
            catch (Exception e) { Logger.Log("[CharBoss] 姆忍：重算计划失败: " + e.Message); }
            Logger.Log($"[CharBoss] 姆忍挨打：丢掉红框那张 [{doomed.Id.Entry}] 并抽 1（回合 {boss.TurnNumber}）");
        }
        catch { /* 纯机制，出错不影响战斗 */ }
    }

    // ── ⑤ 剃刀牙 ──────────────────────────────────────────────────────────
    /// <summary>
    /// `Hook.AfterCardPlayed` 的后缀：蕾忍 Boss 打出**攻击牌 / 技能牌**后，把它**本场战斗内升级**
    /// （`RazorTooth` 的原版文案就是这样）。影子玩家收不到原版遗物钩子 ⇒ 只有这里补一次。
    /// 升级落在**打出过的那张牌实例**上 ⇒ 它进弃牌堆、下次洗牌回到牌堆/手牌时就是升级版（意图也跟着变）。
    /// </summary>
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "AfterCardPlayed")]
    internal static class NinjaRazorToothPatch
    {
        [HarmonyPostfix]
        private static void Postfix(object? __2)   // 第三个参数 = CardPlay
        {
            try
            {
                var cardPlay = __2;
                if (cardPlay == null) return;
                var card = AccessTools.Property(cardPlay.GetType(), "Card")?.GetValue(cardPlay) as CardModel;
                var owner = card?.Owner;
                if (card == null || owner == null) return;
                var boss = owner.Creature?.Monster as CharBossMonster;
                if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return;

                // ★★ v0.2.1360（用户 2026-12-17 订正）：「我们谁也别还手」这张牌**自己带前提** ——
                //   「如果你**没有**无实体，获得 1 层无实体并消耗这张牌」⇒ 她本来就有无实体时它**什么都不给**，
                //   这时绝不能把层数顶到 2（上一版就是这么错的）。
                //   判据：出牌**前**她有没有无实体（前缀记下来的 `IntangibleBefore`）；
                //   只有「之前没有 ⇒ 这张牌刚给了 1 层」才把它改成 2 层。
                try
                {
                    if (card.Id.Entry == "LEX_NINJA2_CARD_WE_PEACE" && IntangibleBefore == 0)
                    {
                        PowerModel? intangible = null;
                        var creature = boss.Creature;
                        if (creature != null)
                        {
                            foreach (var p in creature.Powers)
                            {
                                if (p != null && p.GetType().Name == "IntangiblePower") { intangible = p; break; }
                            }
                        }
                        if (intangible != null)
                        {
                            int amt = 0;
                            try { amt = (int)intangible.Amount; } catch { amt = 0; }
                            if (amt >= 1 && amt < 2)
                            {
                                try { intangible.SetAmount(2, false); } catch { /* 忽略 */ }
                                Logger.Log("[CharBoss] 我们谁也别还手：原本没有无实体 ⇒ 这张牌给的 1 层改成 2 层");
                            }
                        }
                    }
                    else if (card.Id.Entry == "LEX_NINJA2_CARD_WE_PEACE")
                    {
                        Logger.Log($"[CharBoss] 我们谁也别还手：她原本已有 {IntangibleBefore} 层无实体 ⇒ 前提不成立，这张牌不给无实体（也不改层数）");
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 我们谁也别还手 补无实体失败: " + e.Message); }

                if (!HasRelic(boss, "RazorTooth")) return;

                var type = card.Type;
                if (type != CardType.Attack && type != CardType.Skill) return;
                if (card.IsUpgraded) return;
                card.UpgradeInternal();     // 0.111 无参 / 0.113+ 有参但有默认值 ⇒ 统一写成无参（同 ScriptedCardGenerationPatch）
                Logger.Log($"[CharBoss] 剃刀牙：{card.Id.Entry} 本场战斗内升级（蕾忍 Boss 打出后）");
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 剃刀牙补跑失败: " + e.Message);
            }
        }
    }

    /// <summary>这张牌打出**前**她身上的无实体层数（「我们谁也别还手」的前提判定要用）。</summary>
    internal static int IntangibleBefore;

    internal static bool HasRelic(CharBossMonster boss, string typeName)
    {
        try
        {
            var relics = boss.Shadow?.Relics;
            if (relics == null) return false;
            foreach (var r in relics)
            {
                if (r != null && r.GetType().Name == typeName) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    // ── ⑥ 易伤卡最后出（判据给 BossPlanner 用）─────────────────────────────
    /// <summary>会施加[易伤]的牌（姆忍牌库里出现过的；用户 2026-12-17：这些一定最后出，攻击先于技能）。</summary>
    private static readonly HashSet<string> VulnerableCards = new(StringComparer.Ordinal)
    {
        "YiCut", "GammaBlade", "GammaBlast", "Shockwave", "ShadeCrossSlash", "Break", "MeteorShower", "Squash",
    };

    internal static bool IsVulnerableApplier(string? typeName)
        => typeName != null && VulnerableCards.Contains(typeName);
}

/// <summary>
/// 姆忍「易伤卡最后出」：在 <see cref="BossPlanner.PriorityOf"/> 之后把会施加易伤的牌挪到最后，
/// 其中**攻击牌在前、技能牌在后**（用户 2026-12-17：「能施加易伤的攻击牌和技能牌同时上手的时候，先出攻击再出技能」）。
/// </summary>
internal static class NinjaMuPriorityAdjust
{
    internal static int Adjust(CharBossMonster? boss, CardModel? card, int priority)
    {
        try
        {
            if (card == null || !NinjaMuCompat.IsMu(boss)) return priority;
            if (!NinjaMuCompat.IsVulnerableApplier(card.GetType().Name)) return priority;
            return 90000 + (card.Type == CardType.Attack ? 0 : 1);
        }
        catch { return priority; }
    }
}

/// <summary>
/// **出牌“之前”**记录她身上的无实体层数 —— 「我们谁也别还手」的前提（自己身上不能有无实体）要靠它。
/// ⚠ v0.2.1366（用户 2026-12-17：「瞎说，他身上没无实体只给他 1 层」）：
///   以前把这段记录挂在 `Hook.AfterCardPlayed` 的**前缀**上 —— 可那是**牌已经结算完**的时点，
///   读到的“之前”其实是这张牌刚给的 1 层 ⇒ 判成「原本就有无实体」，2 层永远轮不到。
///   现在移到 `Hook.BeforeCardPlayed`（真正的出牌前）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "BeforeCardPlayed")]
internal static class NinjaIntangibleBeforePatch
{
    [HarmonyPrefix]
    private static void Prefix(object? __1)
    {
        try
        {
            NinjaMuCompat.IntangibleBefore = 0;
            var cardPlay = __1;
            if (cardPlay == null) return;
            var card = AccessTools.Property(cardPlay.GetType(), "Card")?.GetValue(cardPlay) as CardModel;
            var boss = card?.Owner?.Creature?.Monster as CharBossMonster;
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return;   // ★ v0.2.1383：native 化的刀忍也走这条
            var creature = boss.Creature;
            if (creature == null) return;
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == "IntangiblePower")
                {
                    NinjaMuCompat.IntangibleBefore = (int)p.Amount;
                    break;
                }
            }
        }
        catch { NinjaMuCompat.IntangibleBefore = 0; }
    }
}
