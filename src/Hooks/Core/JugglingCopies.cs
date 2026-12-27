using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 二层「**杂耍战**」的新版特殊效果「**燃烧契约**」（用户 2026-12-22）：
///
/// > 战斗开始时，你获得 1 层杂耍。铁甲战士通过杂耍生成的牌带有「虚无」和「消耗」。
/// > 每当你通过杂耍复制攻击牌时，也将其的 1 张复制品加入铁甲战士的手牌，且其本回合免费。
/// > （恐惧：战斗开始时你获得 **2** 层杂耍。）
///
/// 用户附注（逐字）：
/// > 「杂耍只给被锁定玩家，战士也只会获得被锁定玩家的杂耍的牌。因为这些牌也是杂耍生成的，
/// >   所以也具有虚无和消耗。这些牌会在通过惊逃打出的牌之前打出。因为是免费，所以一定能打出。
/// >   要保证复制品完全一致，并且伤害预览正确。恐惧模式看似是增强玩家，但这会导致玩家每用杂耍
/// >   复制一次就会给他发两张攻击牌，极大的增加玩家的防御压力」
///
/// 实现三块：
///   ① **战斗开始时给被锁定玩家 `JugglingPower`**（1 层 / 恐惧 2 层）——<see cref="GiveJugglingAsync"/>，
///      由 `Powers/BossBurningPactPower.AfterApplied` 调。
///   ② **玩家那边的杂耍真复制了牌时**（原版 `JugglingPower.AfterCardPlayed` 只在「每回合第 3 张攻击牌」
///      那一刻复制 `Amount` 张）⇒ 我们**照着同一时机**给铁甲战士也发 `Amount` 张同款复制品
///      （`CreateClone()` = **完全一致**；再加「虚无 + 消耗」；放进她的影子玩家手牌）。
///      见 <see cref="NotePlayerCardPlayed"/> / <see cref="JugglingCopyFollowPatch"/>。
///   ③ **她的回合**把这些复制品**追加进 `Plan` 的末尾** ⇒ 顺序天然是「剧本牌 → 复制品 → 惊逃」，
///      而意图 / 手牌栏 / 伤害预览全都走 `Plan` 同一条路（<see cref="AppendPlannedPlays"/>）。
/// </summary>
internal static class JugglingCopies
{
    /// <summary>杂耍战的设计 Key。</summary>
    internal const string JugglerKey = "IRONCLAD_JUGGLER";

    /// <summary>她手里那些「玩家杂耍复制过来的牌」（引用相等）。</summary>
    private static readonly List<CardModel> _copies = new();

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 杂耍复制：" + message); } catch { /* 忽略 */ }
    }

    internal static bool IsCopy(CardModel? card)
    {
        if (card == null) return false;
        for (int i = 0; i < _copies.Count; i++)
            if (ReferenceEquals(_copies[i], card)) return true;
        return false;
    }

    internal static bool IsJuggler(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            if (string.Equals(boss.SpawnVariantKey, JugglerKey, StringComparison.Ordinal)) return true;
            if (string.Equals(boss.PinnedVariantKey, JugglerKey, StringComparison.Ordinal)) return true;
            // 兜底：这套设计的特殊效果就是「燃烧契约」
            return boss.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(Powers.BossBurningPactPower);
        }
        catch { return false; }
    }

    private static CharBossMonster? FindJuggler(MegaCrit.Sts2.Core.Combat.ICombatState? combat)
    {
        try
        {
            if (combat == null) return null;
            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is CharBossMonster b && IsJuggler(b)) return b;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── ① 战斗开始时给被锁定玩家杂耍 ────────────────────────────────────────

    internal static async Task GiveJugglingAsync(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return;
            var target = BossLockOn.TargetFor(boss);
            if (target?.Creature == null)
            {
                Log("拿不到被锁定的玩家 ⇒ 本次不发「杂耍」");
                return;
            }
            int stacks = DreadMode.IsActive ? 2 : 1;
            var ctx = new ThrowingPlayerChoiceContext();
            await PowerCmd.Apply<JugglingPower>(ctx, target.Creature, stacks, boss.Creature, null, false);
            Log($"战斗开始：给被锁定的玩家 {target.Creature?.Name ?? "?"} 挂上 {stacks} 层「杂耍」" +
                $"（恐惧={DreadMode.IsActive}）");
        }
        catch (Exception e) { Log("发「杂耍」失败: " + e.Message); }
    }

    // ── ② 玩家那边的杂耍复制了牌 ⇒ 也给铁甲战士一张 ────────────────────────

    /// <summary>
    /// ★ v0.2.1553：**这条路只是探针**（只记日志、不复制）。
    /// 用户 2026-12-22 实测打出 3 张攻击牌后，`Hook.AfterCardPlayed` 这条后置钩子**一行日志都没出** ⇒
    /// 改走「原版 `JugglingPower.AfterCardPlayed` 的**前缀**」（<see cref="OnVanillaJugglingAboutToCopy"/>），
    /// 那里能精确读到它内部数据里的 `cardToClone`，不需要自己数「本回合第几张攻击牌」。
    /// 这里保留日志，只为下次能一眼看出「Hook 到底有没有被调」。
    /// </summary>
    internal static void NotePlayerCardPlayed(CardPlay? cardPlay)
    {
        try
        {
            var card = cardPlay?.Card;
            if (card == null) return;
            var creature = cardPlay?.Player?.Creature;
            var combat = creature?.CombatState;
            var jp = creature?.GetPower<JugglingPower>();
            int attacks = -1;
            if (jp != null && combat != null)
            {
                try
                {
                    var pl = cardPlay!.Player;
                    attacks = CombatManager.Instance.History.CardPlaysStarted.Count(
                        e => e.CardPlay != null
                             && e.CardPlay.Card != null
                             && e.CardPlay.Card.Type == CardType.Attack
                             && e.CardPlay.Player == pl
                             && e.HappenedThisTurn(combat!));
                }
                catch (Exception e) { Log("[v2] 读历史失败: " + e.Message); }
            }
            var boss = FindJuggler(combat);
            Log($"[v2] Hook.AfterCardPlayed 触发：卡={card.Id?.Entry} 类型={card.Type} " +
                $"生物={creature?.Name ?? "?"} 杂耍={jp?.Amount.ToString() ?? "无"} 本回合攻击数={attacks} " +
                $"找到杂耍战={boss != null}");
        }
        catch (Exception e) { Log("[v2] Hook 探针失败: " + e.Message); }
    }

    /// <summary>
    /// 原版 <c>JugglingPower.AfterCardPlayed</c> 的**前缀**里调（此刻它内部数据的 `cardToClone`
    /// 还没被清空 ⇒ 能精确知道「这一次它真的要复制 3 张里的第 3 张」）。
    /// </summary>
    internal static void OnVanillaJugglingAboutToCopy(JugglingPower? power, CardPlay? cardPlay)
    {
        try
        {
            // ★★ v0.2.1708（玩家 0.111.1 手机版**面包屑**实证：1707 之后这条路径**仍然**抛 NRE，
            //   而且栈里只留了我们这一帧 —— 说明空的是**内联进来的属性/字段**，不是某个方法调用）：
            //   把每一个可能为空的取值都单独兜住，并在**最前面**就把「普通战斗」挡掉。
            //   这一整段只在「场上有我们的杂耍战 Boss」时才有意义，其余情况一律静默 return。
            if (power == null || cardPlay == null) return;
            var owner = TryOwner(power);
            if (owner == null) return;
            if (TryIsMonster(owner)) return;                     // 她 / 随从自己的杂耍由 JugglingNoClonePatch 拦掉

            // 「这一场有没有我们的杂耍战」—— 没有就到此为止（普通战斗永远不会再往下走）
            var boss = FindJuggler(TryCombat(owner));
            if (boss == null) return;

            var card = TryCard(cardPlay);
            if (card == null) return;

            bool willCopy = VanillaWillClone(power, card);
            if (!willCopy) return;

            Log($"[v2] 原版杂耍 AfterCardPlayed 前缀：卡={SafeEntry(card)} 会复制={willCopy} " +
                $"拥有者={SafeOwnerName(owner)} 层数={SafeAmount(power)}");

            // 「战士也只会获得被锁定玩家的杂耍的牌」
            var player = TryPlayer(owner);
            if (player == null || BossLockOn.TargetFor(boss) != player)
            {
                Log("[v2] 杂耍的拥有者不是被锁定玩家 ⇒ 不发复制品");
                return;
            }
            int count = Math.Max(1, (int)SafeAmount(power));
            Fire(CloneForBossAsync(boss, card, count));
        }
        catch (Exception e) { Log("[v2] 原版杂耍前缀判定失败: " + e.Message); }
    }

    // ── 防弹小取值器（v0.2.1708）：这些对象在战斗切换/联机模组环境下都可能取不到 ──
    private static Creature? TryOwner(PowerModel? power) { try { return power?.Owner; } catch { return null; } }
    private static bool TryIsMonster(Creature c) { try { return c.Monster != null; } catch { return true; } }
    private static MegaCrit.Sts2.Core.Combat.ICombatState? TryCombat(Creature c)
    { try { return c.CombatState; } catch { return null; } }
    private static CardModel? TryCard(CardPlay? play) { try { return play?.Card; } catch { return null; } }
    private static Player? TryPlayer(Creature c) { try { return c.Player; } catch { return null; } }
    private static decimal SafeAmount(PowerModel? p) { try { return p?.Amount ?? 0m; } catch { return 0m; } }
    private static string SafeEntry(CardModel? card) { try { return card?.Id?.Entry ?? "?"; } catch { return "?"; } }

    /// <summary>`Creature.Name` 对玩家生物可能抛 NRE（见上面那段注释）⇒ 日志里一律走这个安全的取法。</summary>
    private static string SafeOwnerName(Creature? creature)
    {
        try { return creature?.Name ?? "?"; }
        catch
        {
            try
            {
                var p = creature?.Player;
                string ch = p?.Character?.Id?.Entry ?? "";
                return ch.Length > 0 ? $"玩家({ch})" : "玩家(名字取不到)";
            }
            catch { return "?"; }
        }
    }

    private static readonly FieldInfo? InternalDataField =
        typeof(PowerModel).GetField("_internalData", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// 读原版 `JugglingPower` 内部数据里的 `cardToClone`（反编译：`Data.cardToClone`）。
    /// 只有它 == 刚打出的这张牌时，原版才会在 `AfterCardPlayed` 里复制 `Amount` 张。
    /// </summary>
    internal static bool VanillaWillClone(JugglingPower? power, CardModel? card)
    {
        try
        {
            if (power == null || card == null) return false;
            var data = InternalDataField?.GetValue(power);
            if (data == null) return false;
            var f = data.GetType().GetField("cardToClone",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return f?.GetValue(data) is CardModel pending && ReferenceEquals(pending, card);
        }
        catch { return false; }
    }

    private static async Task CloneForBossAsync(CharBossMonster boss, CardModel source, int count)
    {
        try
        {
            var shadow = boss.Shadow;
            if (shadow == null) { Log("没有影子玩家 ⇒ 不发复制品"); return; }
            int made = 0;
            for (int i = 0; i < count; i++)
            {
                // ★★★ v0.2.1553（2026-12-22 实测踩到的坑，别再走一遍）：
                //   反编译 `CardPileCmd.AddGeneratedCardsToCombat` 里是
                //   `await Add(card, newPileType.GetPile(card.Owner), position)` —— 落哪个牌堆看的是
                //   **`card.Owner`**，第二个参数 `creator` 只管历史记录！
                //   而 `source.CreateClone()` 会**沿用原主人**（真人玩家）⇒ 复制品跑进了**玩家的手牌**
                //   （日志里 `追加计划：这张克隆**不在她手牌里**` 就是这个）。
                //   `CreateCloneForPlayer(shadow)` = `CreateClone()` + `_owner = shadow`（反编译确认），
                //   卡面/升级/附魔一模一样，只是主人换成她的影子玩家 ⇒ 才会落进**她的手牌**。
                var clone = source.CreateCloneForPlayer(shadow);
                if (clone == null) continue;
                // 「这些牌也是杂耍生成的，所以也具有虚无和消耗」
                try { CardCmd.ApplyKeyword(clone, CardKeyword.Ethereal); } catch { /* 忽略 */ }
                try { CardCmd.ApplyKeyword(clone, CardKeyword.Exhaust); } catch { /* 忽略 */ }
                try { clone.SetToFreeThisTurn(); } catch { /* 忽略 */ }
                await CardPileCmd.AddGeneratedCardToCombat(clone, PileType.Hand, shadow);
                _copies.Add(clone);
                // ★★ v0.2.1552：**当场**把它追加进她这一回合的计划（她的 `Plan` 在玩家回合开始时就排好了 ⇒
                //   只在 `PrepareTurn` 里追加会来不及，用户 2026-12-22 实测：「看着没成功让他获得复制品」
                //   —— 牌是进了她的手，但计划里没有 ⇒ 手牌栏不显示、也不会被打出）。
                AppendToPlanNow(boss, clone);
                made++;
            }
            if (made > 0)
            {
                Log($"[v2] 玩家杂耍复制了 {source.Id?.Entry} ⇒ 也给铁甲战士 {made} 张" +
                    $"（完全一致 + 虚无 + 消耗 + 本回合免费）");
                try
                {
                    var cards = boss.Shadow?.PlayerCombatState?.Hand?.Cards;
                    if (cards != null)
                    {
                        var names = new List<string>();
                        foreach (var c in cards) names.Add(c?.Id?.Entry ?? "?");
                        Log($"[v2] 她手牌现在 {names.Count} 张 = [{string.Join(",", names)}]");
                    }
                }
                catch { /* 纯诊断 */ }
            }
        }
        catch (Exception e) { Log("发复制品失败: " + e.Message); }
    }

    /// <summary>
    /// 复制品一到手就**立刻**进她这一回合的计划（+ 重排意图 + 刷新手牌栏）。
    /// 她的 `Plan` 是在**玩家回合开始**时排好的，所以「只在 PrepareTurn 里追加」永远来不及。
    /// </summary>
    private static void AppendToPlanNow(CharBossMonster boss, CardModel clone)
    {
        try
        {
            var pcs = boss.Shadow?.PlayerCombatState;
            var hand = pcs?.Hand?.Cards;
            if (hand == null) { Log("[v2] 追加计划：拿不到她的手牌（pcs/hand=null）⇒ 没加"); return; }
            bool inHand = false;
            int handCount = 0;
            foreach (var c in hand)
            {
                handCount++;
                if (ReferenceEquals(c, clone)) { inHand = true; break; }
            }
            if (!inHand)
            {
                Log($"[v2] 追加计划：这张克隆**不在她手牌里**（手牌 {handCount} 张）⇒ 没加");
                return;
            }

            Creature? target = null;
            try { target = BossLockOn.TargetFor(boss)?.Creature; } catch { target = null; }
            if (target == null) { try { target = boss.Creature; } catch { target = null; } }
            if (target == null) { Log("[v2] 追加计划：拿不到目标生物 ⇒ 没加"); return; }

            List<AbstractIntent> intents = new();
            try { intents = BossIntentBuilder.IntentsFor(clone, target); }
            catch { /* 算不出意图也照样进计划 */ }

            // 已经在计划里就别重复加
            foreach (var p in boss.Plan)
            {
                if (p != null && ReferenceEquals(p.Card, clone))
                {
                    Log("[v2] 追加计划：这张克隆已经在计划里了 ⇒ 不重复加");
                    return;
                }
            }
            boss.Plan.Add(new PlannedPlay
            {
                Card = clone,
                Target = target,
                Cost = 0,
                StarCost = 0,
                Intents = intents ?? new List<AbstractIntent>(),
            });
            try { boss.RefreshPlannedIntents(); } catch { /* 下一帧兜底 */ }
            try { CharacterBosses.UI.BossHandUi.RefreshForce(boss); } catch { /* 纯显示 */ }
            Log($"[v2] 已把 {clone.Id?.Entry} 追加进本回合计划（排在剧本牌之后、惊逃之前；当前计划 {boss.Plan.Count} 张）");
        }
        catch (Exception e) { Log("[v2] 立刻追加计划失败: " + e.Message); }
    }

    // ── ③ 她回合开始：把复制品追加进 Plan 末尾 ─────────────────────────────

    /// <summary>
    /// 在 `CharBossMonster.PrepareTurn` 排完剧本计划之后调。
    /// 追加到**末尾** ⇒ 「剧本那几张 → 玩家杂耍复制品 → 惊逃」这个顺序；
    /// 而且意图 / 手牌栏 / 伤害预览全都读 `Plan`，所以「伤害预览正确」这条自动成立。
    /// </summary>
    internal static void AppendPlannedPlays(CharBossMonster? boss, PlayerCombatState? pcs, List<PlannedPlay>? plan)
    {
        try
        {
            if (boss == null || pcs == null || plan == null) return;
            if (!IsJuggler(boss)) return;
            var hand = pcs.Hand?.Cards;
            if (hand == null) { _copies.Clear(); return; }

            Creature? target = null;
            try { target = BossLockOn.TargetFor(boss)?.Creature; } catch { target = null; }
            if (target == null) { try { target = boss.Creature; } catch { target = null; } }

            int added = 0;
            for (int i = _copies.Count - 1; i >= 0; i--)
            {
                var copy = _copies[i];
                if (copy == null) { _copies.RemoveAt(i); continue; }
                bool inHand = false;
                foreach (var c in hand)
                {
                    if (ReferenceEquals(c, copy)) { inHand = true; break; }
                }
                if (!inHand) { _copies.RemoveAt(i); continue; }   // 已经打完 / 被烧掉 ⇒ 清掉记录

                List<AbstractIntent> intents = new();
                try { intents = BossIntentBuilder.IntentsFor(copy, target); }
                catch { /* 算不出意图也照样进计划 */ }

                plan.Add(new PlannedPlay
                {
                    Card = copy,
                    Target = target!,
                    Cost = 0,
                    StarCost = 0,
                    Intents = intents ?? new List<AbstractIntent>(),
                });
                _copies.RemoveAt(i);
                added++;
            }
            if (added > 0)
                Log($"本回合计划追加 {added} 张「玩家杂耍复制品」（排在剧本牌之后、惊逃之前）");
        }
        catch (Exception e) { Log("追加计划失败: " + e.Message); }
    }

    private static void Fire(Task? task)
    {
        if (task == null) return;
        _ = task.ContinueWith(t => Log("异步命令异常: " + t.Exception?.GetBaseException()?.Message),
            TaskContinuationOptions.OnlyOnFaulted);
    }
}

/// <summary>
/// ★ v0.2.1553 主路径：**原版 `JugglingPower.AfterCardPlayed` 的前缀** ——
/// 它每次「真要复制」的那一刻触发（内部 `cardToClone` 还没被清），我们就在同一时刻给铁甲战士发同样数量的复制品。
/// 比原来挂在 `Hook.AfterCardPlayed` 上自己数「本回合第 3 张攻击牌」可靠得多：实测那条钩子一次都没响。
/// </summary>
[HarmonyPatch]
public static class JugglingCopyOwnerPatch
{
    private static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(JugglingPower), "AfterCardPlayed",
                              new[]
                              {
                                  typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext),
                                  typeof(CardPlay),
                              });

    [HarmonyPrepare]
    public static bool Prepare()
    {
        var target = TargetMethod();
        if (target == null)
            Logger.Log("[CharBoss] 杂耍复制（给铁甲战士）：本版本 JugglingPower 没有 AfterCardPlayed ⇒ 跳过这个补丁");
        return target != null;
    }

    [HarmonyTargetMethod]
    public static MethodBase? Resolve() => TargetMethod();

    [HarmonyPrefix]
    public static void Prefix(JugglingPower __instance, CardPlay cardPlay)
    {
        try { JugglingCopies.OnVanillaJugglingAboutToCopy(__instance, cardPlay); }
        catch { /* 绝不影响出牌流程 */ }
    }
}

/// <summary>诊断探针：`Hook.AfterCardPlayed` 里调（只记日志，不复制）。</summary>
[HarmonyPatch(typeof(Hook), "AfterCardPlayed")]
public static class JugglingCopyFollowPatch
{
    [HarmonyPostfix]
    public static void Postfix(CardPlay cardPlay)
    {
        try { JugglingCopies.NotePlayerCardPlayed(cardPlay); }
        catch { /* 绝不影响出牌流程 */ }
    }
}
