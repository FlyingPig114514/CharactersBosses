using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.TestSupport;

namespace CharacterBosses.Core;

/// <summary>
/// Boss 出牌期间顶上去的「自动选择器」。
///
/// 为什么需要它：原版所有「让玩家选牌」的入口（<c>CardSelectCmd</c> 的
/// <c>FromHand</c> / <c>FromHandForDiscard</c> / <c>FromCombatPile</c> / <c>FromDeckForUpgrade</c> /
/// <c>FromChooseACardScreen</c> …）都长这样：
/// <code>if (Selector != null) 用选择器; else 弹 UI 等玩家点</code>
/// 我们给 Boss 用的是 <see cref="MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext"/>，
/// 它不会等玩家输入 —— 所以碰上「抽 3 弃 1」这类牌时，牌会卡在选择上把整回合挂死。
/// 推一个选择器进去，这些牌就会自动结算，既不弹玩家 UI 也不卡回合。
///
/// 安全性：<c>Selector</c> 在栈空时返回 null，所以只在 push 期间生效（我们用 using 保证一定弹出，
/// 否则 <c>CardSelectCmd.Reset</c> 会报 "leaked selector"）。
/// </summary>
public sealed class BossCardSelector : ICardSelector
{
    public static readonly BossCardSelector Instance = new();

    /// <summary>
    /// 剧本里明确写了「这张要被上一张牌丢掉」的牌（<see cref="ScriptCard.DiscardInstead"/>）。
    /// 自动选择器遇到「弃 N 张」时优先挑这些。
    ///
    /// ⚠ **必须按 (Boss, 回合号) 分开记**（用户 2026-10-29 实测：奇巧猎第 3 回合「杂技」把
    /// 「触不可及」丢了、连续反弹没被丢掉 ⇒ 奇巧没触发、那张牌没打出去）：
    /// 规划器在**她回合执行期间**还会为**下一回合**再算一次计划，而那一次会调用
    /// `ClearPreferDiscard()` ⇒ 把本回合刚点好的「点名要丢的牌」清空，
    /// 于是选牌退化成「按价值挑」，丢掉的是本来要打出去的牌。
    /// 现在每个回合各存一份：规划第 N+1 回合只会动第 N+1 回合那份，执行中的第 N 回合不受影响。
    /// </summary>
    private static readonly Dictionary<(Monsters.CharBossMonster Boss, int Turn), MarkSet> PreferByTurn = new();

    /// <summary>一份「点名要丢」的名单：实例集合 + 按「牌名+是否升级」的份数。</summary>
    private sealed class MarkSet
    {
        internal readonly HashSet<CardModel> Instances = new();
        internal readonly Dictionary<string, int> Keys = new();
    }

    /// <summary>正在出牌的那只 Boss 与它的回合号（由 <c>CharBossMonster.PlayOne</c> 设置）。</summary>
    internal static Monsters.CharBossMonster? ActingBoss;
    internal static int ActingTurn;

    /// <summary>
    /// **正在打出的那张牌**（由 <c>CharBossMonster.PlayOne</c> 设置）。
    ///
    /// ★ v0.2.525（用户 2026-11-09：「手上技法把奇巧给错牌」「必备工具弃错牌」「杂技丢了生存者的防御」）：
    ///   以前「点名要丢的牌」只有一份**平铺名单**（`PreferByTurn`），于是同一回合里有**两个丢弃者**时
    ///   谁先选谁就抢（华丽猎第 2 回合：杂技该丢战术大师、隐秘匕首该丢两张防御，
    ///   结果杂技抢走了防御、战术大师被隐秘匕首丢掉）。而「手上技法」「夜魇」这类**不丢牌的**选择
    ///   又把名单里最靠后的那张抢走，于是奇巧加到了杂技上。
    ///   ⇒ 现在按「这次选择是**哪张牌**发起的」把名单切成一人一份（见 <see cref="MarksOfDiscarder"/>）。
    /// </summary>
    internal static MegaCrit.Sts2.Core.Models.CardModel? ActingCard;

    /// <summary>取某一回合的名单（没有就 null）。</summary>
    private static MarkSet? BucketOf(Monsters.CharBossMonster? boss, int turn)
    {
        try
        {
            if (boss == null) return null;
            return PreferByTurn.TryGetValue((boss, turn), out var set) ? set : null;
        }
        catch { return null; }
    }

    private static bool IsEmpty(MarkSet? set)
        => set == null || (set.Instances.Count == 0 && set.Keys.Count == 0);

    /// <summary>这批候选项属于哪只 Boss（看卡的 owner；影子 Player 的 Creature 就是那只 Boss）。</summary>
    private static Monsters.CharBossMonster? BossOf(List<CardModel>? options)
    {
        try
        {
            if (options == null) return null;
            foreach (var c in options)
            {
                var boss = c?.Owner?.Creature?.Monster as Monsters.CharBossMonster;
                if (boss != null) return boss;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 取「**这只 Boss 这一回合**」的点名名单。
    ///
    /// ⚠ 必须按「候选项属于谁 + 它现在的 `TurnNumber`」来取，**不能**直接用
    /// `ActingBoss/ActingTurn`（用户 2026-10-29：涂毒猎第 3 回合又开始烧匕首雨）。
    /// 那两个静态字段是 `PlayOne` 出牌期间设的，一旦被「按剧本现算」顺手写死成上一回合，
    /// 下一次（下一个回合、手套消耗那一步）就会拿到**上一回合的旧名单**：
    /// 里面点名的牌（连续反弹/防御）在新手牌里根本不存在 ⇒ 命中 0 张 ⇒ 退化成兜底排序
    /// ⇒ 三张 1 费攻击牌里按牌名挑中 `DAGGER_SPRAY`。
    /// </summary>
    private static MarkSet? LiveMarks(Monsters.CharBossMonster? boss, int turn, List<CardModel> options)
    {
        // ① 出牌期间：`PlayOne` 记下的就是这只 Boss 的这一回合 → 用它（规划器刚点过的名单最准）
        if (boss != null && ReferenceEquals(ActingBoss, boss) && ActingTurn == turn)
        {
            var playing = BucketOf(boss, turn);
            if (!IsEmpty(playing)) return playing;
        }

        // ② 其它情况（手套消耗发生在规划之前 / 跨回合）→ 按剧本现算
        var derived = DeriveFromScript(boss, turn, options);
        if (!IsEmpty(derived)) return derived;

        // ③ 实在没有 → 空
        return BucketOf(boss, turn);
    }

    /// <summary>
    /// 名单为空时，**直接从剧本现算一份**（用户 2026-10-29：涂毒猎第 2 回合「生存者」丢了防御、
    /// 连续反弹没被打出）。
    ///
    /// 为什么需要这个兜底：烘焙手套（<c>ToastyMittens</c>）的「消耗 1 张手牌」发生在**她回合刚开始**，
    /// 很可能**早于**本回合的规划（规划在 `Plan` 里才 `MarkPreferDiscard`）⇒ 那一刻名单是空的，
    /// 选牌就退化成「奇巧优先 → 价值」：**连续反弹是奇巧牌**，于是被**消耗**掉了
    /// （奇巧优先本来是为了「丢弃后免费打出」，用在「消耗」上就变成白扔一张牌），
    /// 之后「生存者」只能去丢防御。
    ///
    /// 这里改为：只要名单为空，就按 (Boss 当前回合号, +1 回合) 的剧本，把
    /// `Burned` / `DiscardInstead` / 多人版标记点名的牌**就地补进名单**（只认候选项里真实存在的实例）。
    /// </summary>
    private static MarkSet? DeriveFromScript(Monsters.CharBossMonster? boss, int turn, List<CardModel> options)
    {
        try
        {
            if (options == null || options.Count == 0) return null;
            boss ??= BossOf(options);
            if (boss == null) return null;

            // ⚠ 返回**真正补到东西的那一回合**的名单（用户 2026-10-29：涂毒猎第 3 回合「匕首雨被手套烧了」
            //   —— 手套那一刻 `TurnNumber` 还是上一回合，于是按第 2 回合补不到、按第 3 回合补到了 打击，
            //   但旧代码却去取「第 2 回合那份（空）」返回 ⇒ 选牌照样退化成兜底排序，
            //   三张都是攻击牌、费用也一样 ⇒ 按牌名序挑中了 DAGGER_SPRAY）。
            for (int t = turn; t <= turn + 1; t++)
            {
                if (!SeededMark(boss, t, options)) continue;
                if (PreferByTurn.TryGetValue((boss, t), out var seeded) &&
                    (seeded.Instances.Count > 0 || seeded.Keys.Count > 0))
                {
                    return seeded;
                }
            }

            return PreferByTurn.TryGetValue((boss, turn), out var result) ? result : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// **按剧本点名「捞回手牌」**（`ScriptCard.ReturnsToHand`，例如红蓝观第 3 回合的冥想捞暴怒+、
    /// 第 10 回合的冥想捞内心宁静）。
    ///
    /// 只在「发起这次选择的那张牌」正好是剧本里点了 `ReturnsToHand` 的那张时生效；
    /// 按 `SameCardType`（认多人换牌 / 升级版）在候选项里找，找到就放进 `picked`。
    /// 返回捞到几张（0 = 剧本没点名或点名的牌不在候选项里 ⇒ 调用方继续走原有兜底）。
    /// </summary>
    private static int TakeReturnsToHand(Monsters.CharBossMonster? boss, int turn,
                                         MegaCrit.Sts2.Core.Models.CardModel? actingCard,
                                         List<CardModel> rest, List<CardModel> picked, int count)
    {
        try
        {
            if (boss == null || actingCard == null || rest == null || picked == null) return 0;
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards == null) return 0;

            foreach (var entry in scriptTurn.Cards)
            {
                if (entry?.Card == null) continue;
                var wants = entry.ReturnsToHand;
                if (wants == null || wants.Length == 0) continue;
                if (!SameCardType(entry.Card, actingCard, boss)) continue;

                int got = 0;
                var names = new List<string>();
                foreach (var want in wants)
                {
                    if (want == null || picked.Count >= count) break;
                    for (int i = 0; i < rest.Count; i++)
                    {
                        if (!SameCardType(want, rest[i], boss)) continue;
                        var card = rest[i];
                        picked.Add(card);
                        rest.RemoveAt(i);
                        got++;
                        try { names.Add(card.Id.Entry); } catch { names.Add("?"); }
                        break;
                    }
                }
                if (got > 0)
                {
                    Logger.Log($"[CharBoss] 冥想/捞牌：按剧本第 {turn} 回合的点名捞回 {got} 张" +
                               $"（[{string.Join(",", names)}]）");
                    return got;
                }
                return 0;      // 剧本点名了但候选里没有 → 交给调用方的兜底
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>把剧本第 <paramref name="turn"/> 回合点名（烧/丢）的牌补进该回合名单；返回是否补到了。</summary>
    private static bool SeededMark(Monsters.CharBossMonster boss, int turn, List<CardModel> options)
    {
        try
        {
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards == null) return false;

            bool multi = MultiplayerCardSwap.IsMultiplayer(boss);
            var used = new HashSet<CardModel>();
            foreach (var entry in scriptTurn.Cards)
            {
                bool mark = entry.Burned || entry.DiscardInstead
                            || (entry.DiscardInsteadWhenMultiplayer && multi)
                            || (entry.DiscardInsteadSingleOnly && !multi);
                if (!mark) continue;

                foreach (var card in options)
                {
                    if (card == null || used.Contains(card)) continue;
                    if (card.GetType() != entry.Card) continue;
                    used.Add(card);
                    MarkPreferDiscard(boss, turn, card);
                    break;
                }
            }
            if (used.Count == 0) return false;

            // ⚠ **不要**在这里写 `ActingBoss/ActingTurn`（用户 2026-10-29：涂毒猎第 3 回合又开始烧匕首雨）。
            //   那两个字段是「正在出牌」的意思，只在 `PlayOne` 里设；在这里顺手写死成某一回合，
            //   下一个回合的手套消耗就会拿到上一回合的旧名单（点名全不命中 ⇒ 退化兜底 ⇒ 烧错牌）。

            // 诊断：以后再看「手套烧错牌」这类问题，一眼能知道是按哪一回合的剧本补的、点了谁
            try
            {
                if (_seededLogged.Add((boss, turn)))
                {
                    var names = new List<string>();
                    foreach (var c in used) names.Add(c.Id.Entry);
                    Logger.Log($"[CharBoss] 自动选择：点名名单为空 ⇒ 按剧本第 {turn} 回合现算" +
                               $"（点名 [{string.Join(",", names)}]；她当前 TurnNumber={boss.TurnNumber}）");
                }
            }
            catch { /* 忽略 */ }
            return true;
        }
        catch { return false; }
    }

    private static readonly HashSet<(Monsters.CharBossMonster Boss, int Turn)> _seededLogged = new();

    // ── 「按丢弃者分桶」的点名名单（v0.2.525） ─────────────────────────────

    /// <summary>两个牌「类型 / 实例」是不是同一张牌（升级版与非升级版算同一种）。</summary>
    private static bool SameCardType(Type? owner, MegaCrit.Sts2.Core.Models.CardModel? card,
                                    Monsters.CharBossMonster? boss = null)
    {
        try
        {
            if (owner == null || card == null) return false;
            var actual = card.GetType();
            if (actual == owner) return true;

            // 多人换牌：剧本写的是「刀刃交响曲」，她手里那张是换上的牌 ⇒ 也要认
            try
            {
                var swapped = MultiplayerCardSwap.Resolve(owner, boss);
                if (swapped != null && swapped != owner && actual == swapped) return true;
            }
            catch { /* 忽略 */ }

            var ownerEntry = MegaCrit.Sts2.Core.Models.ModelDb.GetId(owner)?.Entry;
            return ownerEntry != null && string.Equals(card.Id.Entry, ownerEntry, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// 这一回合的剧本有没有把「被丢弃」**挂到某张会打出的牌上**。
    /// 返回 false 时（没有这类条目，或者条目出现在任何会打出的牌之前）走旧的平铺名单 —— 零回归。
    /// </summary>
    private static bool ScriptBindsDiscardsToCards(Monsters.CharBossMonster? boss, int turn)
    {
        try
        {
            if (boss == null) return false;
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards == null) return false;

            bool multi = MultiplayerCardSwap.IsMultiplayer(boss);
            bool seenPlayed = false;
            foreach (var entry in scriptTurn.Cards)
            {
                bool played = !entry.DiscardInstead && !entry.Burned
                              && !entry.DisplayOnly && !entry.HoldInstead;
                if (played) { seenPlayed = true; continue; }
                if (entry.ToolsDiscard || entry.Burned) continue;
                bool discardNow = entry.DiscardInstead
                                  || (entry.DiscardInsteadWhenMultiplayer && multi)
                                  || (entry.DiscardInsteadSingleOnly && !multi);
                if (discardNow && seenPlayed) return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 取「**某一张牌**这一次要丢的那些牌」：剧本里排在它后面、且标了「被丢弃」的条目。
    ///
    /// 为什么这样切：「某张牌（丢弃 X）」的写法本身就决定了 X 归谁丢 ——
    /// 丢弃条目归属于**它前面最近一张真的会打出的牌**。
    /// `ToolsDiscard`（必备工具在**回合开始**丢的那张）与 `Burned`（手套烧的）不属于任何牌，
    /// 由 <see cref="TakeToolsDiscard"/> / 旧逻辑单独处理。
    ///
    /// <paramref name="actingCard"/> 为 null 时只取「回合开始那一次」的条目；两者都取不到就返回空。
    /// </summary>
    private static MarkSet? MarksOfDiscarder(Monsters.CharBossMonster? boss, int turn,
                                             List<CardModel>? options,
                                             MegaCrit.Sts2.Core.Models.CardModel? actingCard)
    {
        try
        {
            if (boss == null || options == null || options.Count == 0) return null;
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards == null) return null;

            bool multi = MultiplayerCardSwap.IsMultiplayer(boss);
            var set = new MarkSet();
            var used = new HashSet<CardModel>();
            Type? owner = null;

            foreach (var entry in scriptTurn.Cards)
            {
                bool played = !entry.DiscardInstead && !entry.Burned
                              && !entry.DisplayOnly && !entry.HoldInstead;
                if (played) { owner = entry.Card; continue; }

                bool discardNow = entry.DiscardInstead
                                  || (entry.DiscardInsteadWhenMultiplayer && multi)
                                  || (entry.DiscardInsteadSingleOnly && !multi);
                if (!discardNow) continue;

                // 这一步筛出「归这次选择」的条目
                if (actingCard == null)
                {
                    if (!entry.ToolsDiscard && !entry.Burned) continue;   // 回合开始那一次
                }
                else
                {
                    if (entry.ToolsDiscard || entry.Burned) continue;     // 那些不在她手里
                    if (!SameCardType(owner, actingCard, boss)) continue;
                }

                foreach (var card in options)
                {
                    if (card == null || used.Contains(card)) continue;
                    // 多人换牌：候选里那张可能是换上的牌 ⇒ 用同一个判据（也认升级版/未升级版）
                    if (!SameCardType(entry.Card, card, boss)) continue;
                    used.Add(card);
                    set.Instances.Add(card);
                    var key = KeyOf(card);
                    if (key != null)
                    {
                        set.Keys.TryGetValue(key, out int n);
                        set.Keys[key] = n + 1;
                    }
                    break;
                }
            }
            return set;
        }
        catch { return null; }
    }

    public static void MarkPreferDiscard(Monsters.CharBossMonster? boss, int turn, CardModel? card)
    {
        try
        {
            if (boss == null || card == null) return;
            if (!PreferByTurn.TryGetValue((boss, turn), out var set))
            {
                set = new MarkSet();
                PreferByTurn[(boss, turn)] = set;
            }
            set.Instances.Add(card);
            var key = KeyOf(card);
            if (key == null) return;
            set.Keys.TryGetValue(key, out int n);
            set.Keys[key] = n + 1;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>清掉**这一回合**的点名（其它回合的名单不受影响，见字段注释）。</summary>
    public static void ClearPreferDiscard(Monsters.CharBossMonster? boss, int turn)
    {
        try
        {
            if (boss == null) return;
            PreferByTurn.Remove((boss, turn));
        }
        catch { /* 忽略 */ }
    }

    /// <summary>「牌名 + 是否升级」—— 同名的升级版与非升级版算两种。</summary>
    private static string? KeyOf(CardModel? card)
    {
        if (card == null) return null;
        try { return card.Id.Entry + (card.IsUpgraded ? "+" : string.Empty); }
        catch { return null; }
    }

    /// <summary>在 <c>using</c> 里推入自动选择器；作用域结束自动弹出。</summary>
    /// <summary>「必备工具那一次弃牌」是否已经在本回合消费过。</summary>
    private static readonly HashSet<(Monsters.CharBossMonster Boss, int Turn)> ToolsDiscardDone = new();

    /// <summary>取这一次该被「必备工具」丢掉的那张（剧本标了 ToolsDiscard 的）。每回合只给一次。</summary>
    private static CardModel? TakeToolsDiscard(Monsters.CharBossMonster? boss, int turn, List<CardModel> options)
    {
        try
        {
            if (boss == null || options == null || options.Count == 0) return null;
            var key = (boss, turn);
            if (ToolsDiscardDone.Contains(key)) return null;
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards == null) return null;

            // ★ v0.2.527（用户 2026-11-09：「第五回合怎么就打了一张打击？应该打 2 张弃 1 张」）：
            //   以前这里**只按牌名挑第一张**，完全不看计划保留了哪几张实例 ⇒
            //   手上有 3 张打击时，「必备工具」可能丢掉**计划要打的那一张**
            //   ⇒ 出牌循环走到它时发现「这张已经不在手牌里」⇒ 静默跳过 ⇒ 只打出 1 张打击
            //   （日志实证：规划 `打 [STRIKE,STRIKE,DEFEND]`，执行时计划里只剩 `STRIKE,DEFEND`）。
            //   现在优先挑**不在计划里**的那张；一张都没有才退回第一张（宁可丢计划牌也不能一张不丢）。
            var planned = new HashSet<CardModel>();
            try
            {
                foreach (var play in boss.Plan)
                    if (play?.Card != null) planned.Add(play.Card);
            }
            catch { /* 拿不到计划就按旧行为 */ }

            CardModel? fallback = null;
            foreach (var entry in scriptTurn.Cards)
            {
                if (!entry.ToolsDiscard) continue;
                foreach (var card in options)
                {
                    if (card == null) continue;
                    if (card.GetType() != entry.Card) continue;
                    if (planned.Contains(card)) { fallback ??= card; continue; }

                    if (ToolsDiscardDone.Count > 256) ToolsDiscardDone.Clear();
                    ToolsDiscardDone.Add(key);
                    Logger.Log($"[CharBoss] 自动选择：必备工具按剧本点名丢掉 {card.Id.Entry}（第 {turn} 回合；" +
                               $"已避开计划要打的 {planned.Count} 张）");
                    return card;
                }
            }
            if (fallback != null)
            {
                if (ToolsDiscardDone.Count > 256) ToolsDiscardDone.Clear();
                ToolsDiscardDone.Add(key);
                Logger.Log($"[CharBoss] 自动选择：⚠ 必备工具只能丢掉计划里的 {fallback.Id.Entry}（第 {turn} 回合）" +
                           "——手牌里没有别的同名牌，这张这回合将打不出");
                return fallback;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ⚠ 0.113 起选牌器栈改成「按玩家」挂在 `RunManager.Instance.CardSelectorStack` 上
    //   ⇒ 这里必须知道挂在谁身上（= 她的影子玩家）。见 Core/SelectionCompat.cs。
    public static IDisposable Push(MegaCrit.Sts2.Core.Entities.Players.Player? player)
        => SelectionCompat.Push(player, Instance);

    /// <summary>
    /// 剧本「**选择队列**」的游标：每个 (Boss, 回合号) 一份，按顺序消费
    /// <see cref="BossTurn.PickOrder"/> 里的条目。
    ///
    /// 为什么按 (Boss, 回合号) 而不是「每次出牌从头数」：回合号是一直往上加的，
    /// 每个回合只发生一次，所以（Boss, 回合号）天然唯一 —— 不用额外的重置时机会，
    /// 也就不会出现「规划第 N+1 回合顺手把第 N 回合的队列清掉」这类问题
    /// （`PreferByTurn` 踩过同样的坑，见它字段上的注释）。
    /// </summary>
    private static readonly Dictionary<(Monsters.CharBossMonster Boss, int Turn), int> PickCursor = new();

    /// <summary>
    /// 取这一次选牌应该被「剧本点名」挑中的那张牌（没有点名 / 候选项里没有 → null，走兜底逻辑）。
    /// 命中后游标 +1；没命中**不动**游标（这样等真正该选的那次到来时仍能对上）。
    /// </summary>
    private static CardModel? TakeForcedPick(Monsters.CharBossMonster? boss, int turn, List<CardModel> options)
    {
        try
        {
            if (boss == null || options == null || options.Count == 0) return null;

            var order = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn)?.PickOrder;
            if (order == null || order.Count == 0) return null;

            var key = (boss, turn);
            PickCursor.TryGetValue(key, out int cursor);
            if (cursor < 0 || cursor >= order.Count) return null;

            var wanted = order[cursor];
            if (wanted == null) return null;

            // 按「模型 id 的 entry」比：升级版与未升级版的 entry 相同，所以 `+` 也算命中。
            string? wantedEntry = null;
            try { wantedEntry = ModelDb.GetId(wanted)?.Entry; } catch { wantedEntry = null; }

            foreach (var card in options)
            {
                if (card == null) continue;
                bool hit;
                try
                {
                    hit = card.GetType() == wanted
                          || (wantedEntry != null && string.Equals(card.Id.Entry, wantedEntry, StringComparison.Ordinal));
                }
                catch { hit = false; }
                if (!hit) continue;

                if (PickCursor.Count > 256) PickCursor.Clear();
                PickCursor[key] = cursor + 1;
                return card;
            }
            return null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 选择策略：只选「必须选的最少张数」。分三段，越前面越优先：
    ///   ① 剧本点名、**实例还在手里**（规划期那份没被换掉）；
    ///   ② 剧本点名、**实例换了**（手牌被 <c>BuildHand</c> 重建过）→ 按「牌名 + 是否升级」的配额认；
    ///   ③ 兜底：奇巧（丢掉＝白打一次）→ 价值从低到高 → 费用从低到高。
    ///
    /// 为什么②必须有（用户 2026-10-29：第 11 回合「隐秘匕首」丢掉了**中和**）：
    /// 剧本写的是「隐秘匕首（丢打击 ×2）」，但规划期的牌实例到她回合开始时已经被重建，
    /// ① 一个都命中不了，于是全靠③「价值→费用」：中和是 0 费、打击是 1 费 ⇒ 中和先被扔。
    /// 现在②会按牌名把两张打击认出来（奇巧猎第 2/5/6/7/9/11 回合都会踩这个）。
    /// </summary>
    public Task<IEnumerable<CardModel>> GetSelectedCards(IEnumerable<CardModel> options, int minSelect, int maxSelect)
    {
        var list = options?.ToList() ?? new List<CardModel>();
        // ★ v0.2.701（用户 2026-11-16）：「许愿完全无效果（什么都没有获得）」。
        //   反编译 B 版 `WishWatcher.OnPlay`：它把三张许愿牌（BecomeAlmighty / FameAndFortune / LiveForever）
        //   摆出来走 `CardSelectCmd.FromChooseACardScreen(ctx, 三张, owner, false)` —— 那一路进来的
        //   `minSelect` 是 **0**、`maxSelect` 是 **1**，于是我们「只选必须选的最少张数」这条策略
        //   一张都不选 ⇒ 返回 null ⇒ 许愿什么都不给。
        //   现在：**允许选的时候至少选 1 张**（`maxSelect ≥ 1` 就选 1），再往上才按 `minSelect` 走。
        int want = Math.Max(minSelect, maxSelect >= 1 ? 1 : 0);
        int count = Math.Clamp(want, 0, list.Count);

        var picked = new List<CardModel>();
        var rest = new List<CardModel>(list);

        // 点名名单：按「**候选项属于哪只 Boss + 它现在的回合号**」取（见 LiveMarks 的注释：
        // 用 `ActingBoss/ActingTurn` 直接取会拿到上一回合的旧名单）。
        var bossNow = BossOf(list);
        int turnNow = bossNow?.TurnNumber ?? ActingTurn;

        // ★ v0.2.525：先判断「这次选择是**哪张牌**发起的」。
        //   `PlayOne` 会设 `ActingBoss/ActingTurn/ActingCard`；只有三者都对得上才是「她本次出牌」
        //   （回合开始的那些选择 —— 必备工具的弃牌、手套的消耗 —— 仍按 null 处理，走旧路径）。
        MegaCrit.Sts2.Core.Models.CardModel? actingCard = null;
        try
        {
            if (bossNow != null && ReferenceEquals(ActingBoss, bossNow) && ActingTurn == turnNow)
                actingCard = ActingCard;
        }
        catch { actingCard = null; }

        MarkSet? marks;
        bool byOwner = actingCard != null && ScriptBindsDiscardsToCards(bossNow, turnNow);
        if (byOwner)
        {
            // 按丢弃者分桶：杂技只拿「杂技要丢的那张」、隐秘匕首只拿它自己的那些；
            // 「手上技法 / 夜魇」这类不丢牌的选择拿到**空名单** ⇒ 自然落到下面的选择队列（`PickOrder`）。
            marks = MarksOfDiscarder(bossNow, turnNow, list, actingCard);
        }
        else if (actingCard == null && ScriptBindsDiscardsToCards(bossNow, turnNow))
        {
            // 回合开始那一次（必备工具）：先试「回合开始桶」；没有就退回旧的平铺名单（零回归）。
            var turnStart = MarksOfDiscarder(bossNow, turnNow, list, null);
            marks = IsEmpty(turnStart) ? LiveMarks(bossNow, turnNow, list) : turnStart;
        }
        else
        {
            marks = LiveMarks(bossNow, turnNow, list);
        }
        int turnTag = turnNow;

        // 兜底排序要知道「这一回合剧本要打哪些牌」（`Order()` 里用），这里显式传下去
        _orderBoss = bossNow;
        _orderTurn = turnNow;

        // ★ v0.2.702（用户 2026-11-16）：「许愿会错误的选择力大无穷，应固定为永生不死」。
        //   B 版 `WishWatcher.OnPlay` 把三张许愿牌交给 `CardSelectCmd.FromChooseACardScreen`：
        //   `WATCHER-BECOME_ALMIGHTY`（力大无穷）/ `WATCHER-FAME_AND_FORTUNE`（名利双收）/
        //   `WATCHER-LIVE_FOREVER`（永生不死）。用户口径固定拿「永生不死」⇒ 这里显式优先挑它。
        //   （A 版另有 `WatcherRuntimePatches.InstallWishChoice` 直接改 `OnPlay` 的返回值，这里是与版本无关的第二道。）
        if (count > 0)
        {
            for (int i = 0; i < rest.Count && picked.Count < count; i++)
            {
                string e = string.Empty;
                try { e = rest[i].Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                if (e.IndexOf("LIVE_FOREVER", StringComparison.OrdinalIgnoreCase) < 0) continue;
                picked.Add(rest[i]);
                rest.RemoveAt(i);
                i--;
                Logger.Log($"[CharBoss] 许愿：按用户要求固定挑「永生不死」（{e}）");
            }
        }


        // ★ v0.2.779（用户 2026-11-19）：「冥想的捞牌没有具体点名，导致捞的牌错了
        //   （第 3 回合该捞暴怒+、第 10 回合该捞内心宁静）」。
        //   剧本里本来就写了 `Play(Meditate, returns: Eruption / InnerPeace)`（= `ScriptCard.ReturnsToHand`），
        //   但选择器的「点名」只认 **烧 / 丢** 两种标记 ⇒ 冥想这次选择拿到的是**空名单**，
        //   直接退化成兜底挑牌。日志实证（15:27:47、15:29:13）：
        //     `自动选择: 候选 12 个（min=1 max=1）→ 选 [PURITY]
        //      （第 3 回合，发起者=WATCHER_MEDITATE 的点名：0 张按实例 + 0 张按牌名 + 其余 1 张兜底；名单 0 条）`
        //   ⇒ 捞到了「净化+」而不是暴怒+。现在先按剧本的「捞回手牌」点名捞，捞到了就不再走下面的兜底。
        int namedReturns = count > 0
            ? TakeReturnsToHand(bossNow, turnNow, actingCard, rest, picked, count)
            : 0;

        // ★ v0.2.696（用户 2026-11-16：「更改冥想的捞牌，让它一定会捞到点穴」）：
        //   「冥想」是 `CardSelectCmd.FromCombatPile(弃牌堆)`（反编译 `Watcher.Code.Cards.Uncommon.Meditate`：
        //   `FromCombatPile(ctx, GetPile((PileType)3, owner), ...)` ⇒ 从**弃牌堆**捞 N 张回手，然后进平静、结束回合）。
        //   用户要的是「一定捞点穴」⇒ 这一条排在**所有**点名之前：只要候选（= 弃牌堆）里有「点穴」就先拿它。
        //   ⚠ v0.2.779：剧本**明确点名**了的时候（`ReturnsToHand`，例如红蓝观的暴怒+ / 内心宁静）以剧本为准，
        //   这条只当兜底 —— 否则红蓝观的冥想会去捞观者牌堆里根本不存在的「点穴」。
#if STS2_111
        if (count > 0 && actingCard != null && namedReturns == 0)
        {
            string actingEntry = string.Empty;
            try { actingEntry = actingCard.Id.Entry; } catch { /* 忽略 */ }
            if (Monsters.CharBossMonster.WatcherIdIs(actingEntry, "MEDITATE"))
            {
                for (int i = 0; i < rest.Count && picked.Count < count; i++)
                {
                    string entry = string.Empty;
                    try { entry = rest[i].Id.Entry; } catch { /* 忽略 */ }
                    if (!Monsters.CharBossMonster.WatcherIdIs(entry, "PRESSURE_POINTS")) continue;
                    picked.Add(rest[i]);
                    rest.RemoveAt(i);
                    i--;
                    Logger.Log("[CharBoss] 冥想：按用户要求优先捞「点穴」");
                }
                if (picked.Count == 0)
                    Logger.Log("[CharBoss] 冥想：弃牌堆里没有「点穴」⇒ 退回普通挑牌");
            }
        }
#endif

        // ⓠ **必备工具的「回合开始弃 1 张」**：优先挑剧本用 `ToolsDiscard` 点名的那一张
        //   （用户 2026-11-09：「第七回合必备工具弃的牌也不对，提前把要上奇巧的防御给弃掉了」）。
        //   每次 (Boss, 回合) 只消费一次；它排在所有其它点名之前，因为那一次弃牌发生在**出牌之前**。
        if (count > 0)
        {
            var toolsCard = TakeToolsDiscard(bossNow, turnNow, rest);
            if (toolsCard != null)
            {
                picked.Add(toolsCard);
                rest.Remove(toolsCard);
            }
        }

        // ⓪ 剧本点名的「选择队列」（`BossTurn.PickOrder`）—— **只在「这一次选择没有弃牌点名」时才用**。
        //    ★ v0.2.522（用户 2026-11-09：「7、10 回合手上技法错误的给隐秘匕首添加了奇巧」）：
        //      以前它无条件最先消耗，于是**杂技的「弃 1 张」也会把队列里的第一条吃掉**
        //      （华丽猎第 7/10 回合队列 = 防御，本该留给「手上技法」加奇巧）⇒ 手上技法退化成兜底排序、
        //      把奇巧给了隐秘匕首。现在带弃牌点名的选择交给下面的 ①/② 精确命中，队列留给真正需要点名的选择。
        bool hasDiscardMarks = marks != null && (marks.Instances.Count > 0 || marks.Keys.Count > 0);
        if (count > 0 && !hasDiscardMarks)
        {
            var forced = TakeForcedPick(bossNow, turnNow, rest);
            if (forced != null)
            {
                picked.Add(forced);
                rest.Remove(forced);
                string forcedEntry;
                try { forcedEntry = forced.Id.Entry; } catch { forcedEntry = "?"; }
                Logger.Log($"[CharBoss] 自动选择：按剧本**点名**挑中 {forcedEntry}（第 {turnNow} 回合的选择队列）");
            }
        }

        // ① 实例精确命中
        //   ★ v0.2.1247：**华丽收场不许在点名阶段被选走**（它的「保护层级」是 2 ⇒ 永远最后）。
        //   点名阶段不看 `Order`，所以这里显式跳一下；真正兜底的是最后的 `GuardDiscardPick`
        //   （它连将来新增的入口也一起盖住），这里只是让日志里的「按实例 N 张」别把它算进去。
        for (int i = rest.Count - 1; i >= 0 && picked.Count < count; i--)
        {
            if (marks == null || !marks.Instances.Contains(rest[i])) continue;
            if (SelectorTier(bossNow, rest[i]) >= 2) continue;
            picked.Add(rest[i]);
            rest.RemoveAt(i);
        }
        int byInstance = picked.Count;

        // ② 同名配额（实例被换掉时走这条）
        int byKey = 0;
        if (picked.Count < count && marks != null && marks.Keys.Count > 0)
        {
            var budget = new Dictionary<string, int>(marks.Keys);
            foreach (var c in picked)      // ① 已经拿走的要先从配额里扣掉
            {
                var k = KeyOf(c);
                if (k != null && budget.TryGetValue(k, out int n) && n > 0) budget[k] = n - 1;
            }
            foreach (var c in Order(rest))
            {
                if (picked.Count >= count) break;
                var k = KeyOf(c);
                if (k == null || !budget.TryGetValue(k, out int n) || n <= 0) continue;
                budget[k] = n - 1;
                picked.Add(c);
                byKey++;
            }
            if (byKey > 0) rest = rest.Where(c => !picked.Contains(c)).ToList();
        }


        // ③ 兜底之前**再用一次剧本点名**（万一前面几段把游标挡住过）：这样「手上技法给防御加奇巧」
        //    这类点名一定落在那张指定牌上，而不是按牌名首字母挑到「杂技」。
        if (picked.Count < count)
        {
            var forced2 = TakeForcedPick(bossNow, turnNow, rest);
            if (forced2 != null)
            {
                picked.Add(forced2);
                rest.Remove(forced2);
                string n2; try { n2 = forced2.Id.Entry; } catch { n2 = "?"; }
                Logger.Log($"[CharBoss] 自动选择：兜底阶段按剧本**点名**挑中 {n2}（第 {turnNow} 回合的选择队列）");
            }
        }

        // ③ 兜底：奇巧优先 → 价值 → 费用
        if (picked.Count < count)
        {
            foreach (var c in Order(rest))
            {
                if (picked.Count >= count) break;
                picked.Add(c);
            }
        }

        // ★★★ v0.2.1247：**结果层硬规则** —— 华丽收场永远不在可弃候选里（只换不删，见 GuardDiscardPick）。
        //   这一句必须在**所有**阶段之后：①实例点名 / ②同名配额 / ⓠ必备工具 / ⓪③剧本点名 / ③兜底
        //   都不经过 `Order`，只有在这里拦一道才等于「永远不选它」。
        picked = GuardDiscardPick(bossNow, list, picked, out bool gfExcluded, out bool gfForced, out int protSwapped);

        // ★ v0.2.1247（用户要求的可核对日志）：
        //   `华丽猎弃牌：候选 [A,B,C]（已排除【华丽收场】）⇒ 弃 [X]`
        if (count > 0 && bossNow != null && GrandFinaleSilentScript.IsGrandFinale(bossNow))
        {
            try
            {
                string candText = string.Join(",", list.Select(EntryOf));
                string pickText = string.Join(",", picked.Select(EntryOf));
                bool hadGrandFinale = list.Any(c => string.Equals(EntryOf(c), GrandFinaleEntry, StringComparison.Ordinal));
                Logger.Log("[CharBoss] 华丽猎弃牌：候选 [" + candText + "]"
                           + (hadGrandFinale ? "（已排除【华丽收场】）" : string.Empty)
                           + " ⇒ 弃 [" + pickText + "]"
                           + (gfForced ? " ⚠ 其中【华丽收场】**是被迫弃的**（候选里只剩它）"
                                       : (gfExcluded ? "（华丽收场已换成别的牌）" : string.Empty))
                           + (protSwapped > 0 ? $"（另把 {protSwapped} 张保护牌换成更该丢的）" : string.Empty));
            }
            catch { /* 日志失败不影响选牌 */ }
        }

        string actingName;
        try { actingName = actingCard != null ? actingCard.Id.Entry : "（回合开始）"; }
        catch { actingName = "?"; }
        Logger.Log($"[CharBoss] 自动选择: 候选 {list.Count} 个（min={minSelect} max={maxSelect}）" +
                   $"→ 选 [{string.Join(",", picked.Select(c => c.Id.Entry))}]" +
                   $"（第 {turnTag} 回合，发起者={actingName}{(byOwner ? "/按丢弃者分桶" : string.Empty)} 的点名：" +
                   $"{byInstance} 张按实例 + {byKey} 张按牌名 + " +
                   $"其余 {picked.Count - byInstance - byKey} 张兜底；名单 {marks?.Instances.Count ?? 0} 条）");
        return Task.FromResult<IEnumerable<CardModel>>(picked);
    }

    /// <summary>
    /// 兜底排序，从最该被丢掉到最不该：
    ///   ① **剧本这一回合要打出去的牌，一律排到最后**（宁可扔别的，也不要扔掉剧本要打的）；
    ///   ② 奇巧（丢掉＝白打一次）；
    ///   ③ 价值档位 → ④ 费用 → ⑤ 牌名（保证确定性）。
    ///
    /// ① 是用户 2026-10-29「第三回合涂毒猎不打匕首雨（被手套烧了）」之后的保险：
    /// 手套的「消耗」发生在本回合规划之前，那时根本没有点名名单；万一剧本的 `Burned` 也没匹配上，
    /// 兜底排序就会在「三张一模一样的攻击牌」里按牌名挑 —— 匕首雨（DAGGER_SPRAY）排第一，被烧掉。
    /// 现在把「剧本要打的牌」压到最后，就算点名失败也不会烧掉关键牌。
    /// </summary>
    /// <summary>兜底排序时「这一回合」的上下文（由 <c>GetSelectedCards</c> 每次设定）。</summary>
    private static Monsters.CharBossMonster? _orderBoss;
    private static int _orderTurn;

    // ═══════════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1247（用户 2026-12-14：「？？？**第一回合生存者把华丽收场弃掉了**？！
    //   这是**绝对不应该发生**的！」）—— 「弃 1 张」的**硬规则**。
    //
    // ## 根因（实机 mod_log 15:30:21 原样一行就是证据）
    //
    //   `自动选择: 候选 3 个（min=1 max=1）→ 选 [GRAND_FINALE]（第 1 回合，发起者=SURVIVOR 的点名：
    //    0 张按实例 + 0 张按牌名 + 其余 1 张兜底；名单 0 条）`
    //
    //   那一刻手牌 = `[SURVIVOR, DEFLECT, STRIKE_SILENT, GRAND_FINALE]`（日志 3148 行），
    //   本回合计划 = `[SURVIVOR, DEFLECT, STRIKE_SILENT]`（日志 3171 行「计划 3 张」），
    //   于是候选 = `[DEFLECT, STRIKE_SILENT, GRAND_FINALE]`，全部走 ③ 兜底排序。旧排序逐项算：
    //     · 第一键 `playTypes`：华丽猎是**真牌堆 Boss**，没有剧本 ⇒ `PlayTypesFor` 返回空集
    //       ⇒ 三张**全是 0**（这一键对她完全没有区分力）；
    //     · 第二键 `planned`（v0.2.1241 加的「计划里要打的牌排到最后」）：
    //       DEFLECT=1、STRIKE_SILENT=1、**GRAND_FINALE=0** —— 它这回合本来就不打（抽牌堆没空），
    //       于是它成了**唯一一个「不在计划里」的候选** ⇒ 排到**第一个** ⇒ 被生存者丢掉。
    //
    //   ⇒ 也就是说：v0.2.1241 那条为了「别丢链上下一张」加的规则，在「弃 1 张」这条路上
    //     天然把「不在本回合计划里的牌」变成了首选弃牌对象，而**华丽收场永远是那种牌**
    //     （它只在抽牌堆为空的当回合才会进计划）。`GrandFinaleSilentScript.DiscardPriority = 0`
    //     完全救不到这里 —— 那张表只喂 `BossPiles.WorstOf`（「本能反应」那条路径），
    //     生存者 / 杂技 / 早有准备 / 投掷匕首走的是**原版 `CardSelectCmd.FromHandForDiscard`**
    //     → `CardSelectorStack.GetSelector`（被 `BossSelectorStackPatch` 接管）→ 本类的
    //     `GetSelectedCards`，跟那张优先级表**没有任何交集**。
    //
    // ## 修法（两层，覆盖**所有**入口）
    //
    //   ① **排序层**（`Order` 的最外层键 = `SelectorTier`）：层级 2 = 华丽收场，永远排最后；
    //      层级 1 = 上一版在别处视为「保护」的那几张（速行者 / 背刺 / 窗口内的杂技·后空翻 /
    //      这一手凑华丽要用的零件）⇒ 只要还有层级 0 的牌就轮不到它们。
    //   ② **结果层**（`GuardDiscardPick`）：排序之后**再核对一次结果** —— 已经被选中的
    //      华丽收场会被换成「最该丢的那张别的牌」。这一层是**兜底中的兜底**：
    //      ①实例点名 / ②同名配额 / ⓠ必备工具 / ⓪③剧本点名 都不经过 `Order`，
    //      将来新增入口也一样，所以在**最终结果**上再拦一道才真正等于「永远不选它」。
    //
    // ## 兜底（不许让原版卡面报错）
    //
    //   原版 `Survivor.OnPlay` 是 `GainBlock(8)` 之后 `CardSelectCmd.FromHandForDiscard(prefs, 1)`，
    //   `prefs` 要求**恰好弃 1 张**。所以本类**只换不删**：
    //     · 候选里还有别的牌 ⇒ 换一张（张数不变，卡面照常结算）；
    //     · **只剩华丽收场一张** ⇒ 原样返回它（= 按原版行为「被迫弃 1 张」），并打一条醒目日志。
    //   任何异常都 `catch` 成「原样返回」，绝不因为这条规则让卡面取不到牌而卡住。
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>她的「华丽收场」entry。</summary>
    internal const string GrandFinaleEntry = "GRAND_FINALE";

    /// <summary>安全取 entry（取不到给空串）。</summary>
    internal static string EntryOf(CardModel? card)
    {
        try { return card?.Id.Entry ?? string.Empty; } catch { return string.Empty; }
    }

    /// <summary>
    /// 选牌器里的**保护层级**（越小越先被选走 = 越该丢）：
    ///   0 = 普通牌（照旧按 剧本 → 计划 → 奇巧 → 价值 → 费用 → 牌名 排）；
    ///   1 = 上一版视为「保护」的那几张，**只要还有 0 档就不选**；
    ///   2 = 华丽收场，**只要还有别的牌就不选**（0/1 档都算「别的牌」）。
    /// 非华丽猎一律 0（零回归）。
    /// </summary>
    private static int SelectorTier(Monsters.CharBossMonster? boss, CardModel? card)
    {
        try
        {
            if (boss == null || card == null) return 0;
            if (!GrandFinaleSilentScript.IsGrandFinale(boss)) return 0;
            string entry = EntryOf(card);
            if (entry.Length == 0) return 0;
            if (string.Equals(entry, GrandFinaleEntry, StringComparison.Ordinal)) return 2;
            // 1 档 = `PriorityFor` 认为「被本能反应丢弃时永不丢」的那些：
            //   速行者 / 背刺（永久保护）+ 窗口内的杂技·后空翻 + 这一手要用的零件。
            return GrandFinaleSilentScript.PriorityFor(boss, entry) == 0 ? 1 : 0;
        }
        catch { return 0; }
    }

    /// <summary>结果里第一张「层级恰好是 <paramref name="tier"/>」的下标（没有给 -1）。</summary>
    private static int IndexOfTier(List<CardModel> cards, Monsters.CharBossMonster? boss, int tier)
    {
        for (int i = 0; i < cards.Count; i++)
            if (SelectorTier(boss, cards[i]) == tier) return i;
        return -1;
    }

    /// <summary>
    /// 从**没被选中**的候选里挑一张「层级 &lt; <paramref name="belowTier"/>」的最该丢的牌（没有给 null）。
    /// 用 <see cref="Order"/> 排序 ⇒ 挑的是「按现有规则最该被丢掉的那张」。
    /// </summary>
    private static CardModel? SpareFor(List<CardModel> picked, List<CardModel> all,
                                      Monsters.CharBossMonster? boss, int belowTier)
    {
        try
        {
            foreach (var c in Order(all))
            {
                if (c == null) continue;
                if (picked.Contains(c)) continue;
                if (SelectorTier(boss, c) >= belowTier) continue;
                return c;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// ★★★ v0.2.1247：**结果层硬规则** —— 华丽收场永远不在可弃候选里（除非它是唯一候选项）。
    /// 只对华丽猎生效，只**换**不**删**（张数不变 ⇒ 原版「必须弃 1 张」的卡面照常结算）。
    /// </summary>
    private static List<CardModel> GuardDiscardPick(
        Monsters.CharBossMonster? boss, List<CardModel> all, List<CardModel> picked,
        out bool excludedGrandFinale, out bool forcedGrandFinale, out int swappedProtected)
    {
        excludedGrandFinale = false;
        forcedGrandFinale = false;
        swappedProtected = 0;
        try
        {
            if (picked == null) return new List<CardModel>();
            if (picked.Count == 0) return picked;
            if (boss == null || all == null) return picked;
            if (!GrandFinaleSilentScript.IsGrandFinale(boss)) return picked;

            var result = new List<CardModel>(picked);

            // ① 华丽收场：只要还有**任何**别的候选就换掉它。
            for (int guard = 0; guard < result.Count; guard++)
            {
                int at = IndexOfTier(result, boss, 2);
                if (at < 0) break;
                var spare = SpareFor(result, all, boss, 2);
                if (spare == null)
                {
                    forcedGrandFinale = true;
                    Logger.Log("[CharBoss] 华丽猎弃牌：⚠⚠⚠ **被迫弃掉【华丽收场】**——候选里除了它一张牌都没有"
                               + $"（候选 {all.Count} 张，全部都是它）⇒ 按原版「必须弃 1 张」的规则照弃。"
                               + "这一笔之后整条四段 BGM / 重击逻辑会失效，属于设计上的绝境，不是规则失效");
                    break;
                }
                result[at] = spare;
                excludedGrandFinale = true;
            }

            // ② 上一版「保护」的那几张：只要还有 0 档的牌就不选它们。
            for (int guard = 0; guard < result.Count; guard++)
            {
                int at = IndexOfTier(result, boss, 1);
                if (at < 0) break;
                var spare = SpareFor(result, all, boss, 1);
                if (spare == null) break;
                result[at] = spare;
                swappedProtected++;
            }

            return result;
        }
        catch { return picked ?? new List<CardModel>(); }
    }

    /// <summary>
    /// ★★★ v0.2.1256：**只读预测** —— 「她这一笔『弃 N 张』会弃掉谁」。
    ///
    /// 为什么需要（用户澄清，图 3）：「图 3 的框标的没有问题，只是**偏折本来就不会出
    /// （因为会被生存者弃）所以应该是暗的**，但框还是应该标的，这两个不矛盾」。
    /// ⇒ 手牌栏的「亮 / 暗」判据是「在不在 `Plan` 里」（`BossHandPanel.IsBright`），
    ///   而 `Plan` 说她会打「生存者 → 偏折」，可真正出牌时**生存者那一笔弃 1 张**会先把偏折丢掉
    ///   ⇒ 计划里那张牌本回合根本打不出来，却还亮着。修法就是在**计划层**把它摘掉
    ///   （<c>GrandFinaleSilentBrain.PruneSelfDiscarded</c>），于是这里需要一个「会弃掉谁」的预测。
    ///
    /// 判据**完全复用本类自己那套**（`Order` 的排序 + `GuardDiscardPick` 的结果层硬规则），
    /// 一条新规则都没有 ⇒ 预测出来的那张和真正弃掉的那张是同一套口径算的。
    ///
    /// ⚠ 与真正的选择路径**不共用任何状态**：不点名、不消费任何游标/名单、不改 `picked` 记账；
    ///   只临时设置 `_orderBoss / _orderTurn / _predictPlanned`，`finally` 里原样还原。
    /// 纯读同步状态（手牌 + 抽牌堆）⇒ 联机确定性不变、不消耗任何随机数。
    /// </summary>
    internal static CardModel? PredictDiscardPick(Monsters.CharBossMonster? boss, int turn,
        List<CardModel>? candidates, HashSet<CardModel>? planned, int count = 1)
    {
        if (boss == null || candidates == null || candidates.Count == 0) return null;
        var savedBoss = _orderBoss;
        var savedTurn = _orderTurn;
        var savedPlanned = _predictPlanned;
        try
        {
            _orderBoss = boss;
            _orderTurn = turn;
            _predictPlanned = planned;          // ← 让 `Order` 用「即将生效的那份计划」判断保护序

            var all = new List<CardModel>(candidates);
            int want = Math.Max(1, count);
            var picked = new List<CardModel>();
            foreach (var c in Order(all))
            {
                if (picked.Count >= want) break;
                if (c == null) continue;
                picked.Add(c);
            }
            if (picked.Count == 0) return null;

            // 结果层硬规则：华丽收场只要还有别的候选就不选（和真正那条路径同一道闸）。
            picked = GuardDiscardPick(boss, all, picked, out _, out _, out _);
            return picked.Count > 0 ? picked[0] : null;
        }
        catch { return null; }
        finally
        {
            _orderBoss = savedBoss;
            _orderTurn = savedTurn;
            _predictPlanned = savedPlanned;
        }
    }

    /// <summary>
    /// 预测期专用的「本回合计划里要打的牌」（`_predictPlanned` 非空时优先用它）。
    /// 为什么必须能覆盖：规划期算 `Plan` 时 `boss.Plan` 还是**上一回合**那一份，
    /// 拿它去排保护序会用到过期数据（见 <see cref="PredictDiscardPick"/>）。
    /// </summary>
    private static HashSet<CardModel>? _predictPlanned;

    private static IEnumerable<CardModel> Order(IEnumerable<CardModel> cards)
    {
        var playTypes = PlayTypesFor(_orderBoss, _orderTurn);
        var planned = _predictPlanned ?? PlannedInstances(_orderBoss);
        // ★★★ v0.2.1247：**最外层就是保护层级**（华丽猎专用）—— 见 `SelectorTier` 的注释。
        //   层级 2（华丽收场）永远排最后 ⇒ 只要候选里还有**第二张**牌，兜底排序就不会选中它。
        return cards.OrderBy(c => SelectorTier(_orderBoss, c))
                    .ThenBy(c => (playTypes != null && playTypes.Contains(c.GetType())) ? 1 : 0)
                    // ★★★ v0.2.1241（华丽猎「凑华丽」连锁）：**本回合计划里要打的牌排到最后**，
                    //   也就是永远先丢别的。为什么必须加这一条 —— 实机算出来的两个例子：
                    //     · `杂技` 是「抽 3 弃 1」，它抽完 3 张后要弃 1 张；兜底排序按
                    //       「价值档位 → 费用 → 牌名」挑，技能牌里 **0 费的「早有准备」排在最前**
                    //       ⇒ 杂技把自己**刚抽上来的**那张「早有准备」弃掉 ⇒ 后面那条链断掉、
                    //       抽牌堆没被抽空 ⇒ 华丽收场打不出来（计划对、执行错）。
                    //     · 同理 `投掷匕首`（9 伤 + 抽 1 弃 1）也会弃掉链上下一张。
                    //   这些牌本来就在 `boss.Plan` 里 ⇒ 用实例集合精确命中，纯同步、只影响她自己的牌。
                    .ThenBy(c => (planned != null && planned.Contains(c)) ? 1 : 0)
                    .ThenBy(c => IsSly(c) ? 0 : 1)
                    .ThenBy(ValueRank)
                    .ThenBy(CostOf)
                    .ThenBy(c => { try { return c.Id.Entry; } catch { return string.Empty; } },
                            StringComparer.Ordinal);
    }

    /// <summary>
    /// ★ v0.2.1241：这只 Boss **本回合计划里要打的那些牌**（实例集合）。
    /// 只有「真牌堆 Boss」（华丽猎）有 `Plan`；剧本 Boss 的「这一回合要打什么」由
    /// <see cref="PlayTypesFor"/> 按剧本给出（那条路已经在最外层排到最后），这里返回 null 不受影响。
    /// </summary>
    private static HashSet<CardModel>? PlannedInstances(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return null;
            if (!GrandFinaleSilentBrain.Matches(boss)) return null;
            var set = new HashSet<CardModel>();
            foreach (var play in boss.Plan)
            {
                if (play?.Card != null) set.Add(play.Card);
            }
            return set.Count > 0 ? set : null;
        }
        catch { return null; }
    }

    /// <summary>「剧本第 turn 回合**打算打出去**的牌」（按类型；烧/弃/仅显示/保留在手的不算）。</summary>
    private static readonly Dictionary<(Monsters.CharBossMonster Boss, int Turn), HashSet<Type>> PlayTypeCache = new();

    private static HashSet<Type>? PlayTypesFor(Monsters.CharBossMonster? boss, int turn)
    {
        try
        {
            if (boss == null) return null;
            var key = (boss, turn);
            if (PlayTypeCache.TryGetValue(key, out var cached)) return cached;

            var set = new HashSet<Type>();
            var scriptTurn = boss.Def?.ScriptForAct(boss.ActIndex)?.TurnAt(turn);
            if (scriptTurn?.Cards != null)
            {
                bool multi = MultiplayerCardSwap.IsMultiplayer(boss);
                foreach (var entry in scriptTurn.Cards)
                {
                    if (entry.Burned || entry.DisplayOnly || entry.HoldInstead) continue;
                    if (entry.DiscardInstead) continue;
                    if (entry.DiscardInsteadWhenMultiplayer && multi) continue;
                    if (entry.DiscardInsteadSingleOnly && !multi) continue;
                    set.Add(entry.Card);
                }
            }
            if (PlayTypeCache.Count > 256) PlayTypeCache.Clear();
            PlayTypeCache[key] = set;
            return set;
        }
        catch { return null; }
    }

    /// <summary>
    /// 这张牌有没有「**奇巧**」（`CardKeyword.Sly`）—— 被丢弃时会**自动打出**。
    ///
    /// 为什么必须先挑它（用户 2026-10-29 四人局实测）：奇巧猎第 2 回合剧本是
    /// 「早有准备，丢掉鬼祟 + 翻越撑击（两张都有奇巧，都会自动打出）」，
    /// 但自动选择器按「价值从低到高」挑，把两张 0 费防御挑走了 ⇒ **翻越撑击留在手里没被丢**，
    /// 鬼祟自动打出了、翻越撑击没有。丢弃奇巧牌等于白赚一张牌，永远优先丢它。
    /// `IsSlyThisTurn` 覆盖「手上技法 / 谋划专家」临时给的奇巧。
    /// </summary>
    private static bool IsSly(CardModel card)
    {
        try
        {
            if (card.IsSlyThisTurn) return true;
        }
        catch { /* 继续看静态关键字 */ }
        try
        {
            return card.Keywords != null && card.Keywords.Contains(CardKeyword.Sly);
        }
        catch { return false; }
    }

    /// <summary>价值档位（越小越先被舍弃）。</summary>
    private static int ValueRank(CardModel card)
    {
        try
        {
            if (card.Type is CardType.Status or CardType.Curse) return 0;   // 状态/诅咒：先扔
            if (BossDamagePredictor.DealsDamage(card)) return 2;            // 有伤害：留到最后
            return 1;                                                      // 纯技能（防御等）
        }
        catch { return 1; }
    }

    /// <summary>Boss 正常不会走到卡牌奖励；真走到了就返回空选择，别把流程弄崩。</summary>
    public CardRewardSelection GetSelectedCardReward(
        IReadOnlyList<CardCreationResult> options,
        IReadOnlyList<CardRewardAlternative> alternatives)
    {
        Logger.Log($"[CharBoss] 自动选择(卡牌奖励): 候选 {options?.Count ?? 0} 个 → 不选");
        return default;
    }

    private static int CostOf(CardModel card)
    {
        try { return Math.Max(0, card.EnergyCost.GetAmountToSpend()); }
        catch { return 0; }
    }
}
