using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.UI;

/// <summary>
/// **华丽猎：手牌红/金框 + 意图右侧的「接下来会抽到的牌」**（v0.2.1254 新增，用户原话）：
/// <code>
/// 「用**红框**（原版的，牌会失效时出现，比如你没有奥斯提时奥斯提牌就会有红框）标记
///   **接下来会因为玩家打出攻击牌会被丢弃的牌**（若这张牌为**奇巧**牌，改为用**金色框**
///   （金色框也是原版的，牌会触发额外效果时出现，比如眼部攻击在有敌人意图是攻击时会亮金框）），
///   然后在她**意图右侧**（能量栏下面，其它 boss 放"回合结束时伤害"的伤害预览的地方）
///   展示**她接下来会因为玩家打出攻击牌会抽上来的牌**」
/// </code>
///
/// ═══════════════════════════════════════════════════════════════════════
/// 一、用的是**原版的框**（没有自己画任何贴图）
///   · 框本体 = 卡面场景里的 `%Highlight` 节点（类 <c>NCardHighlight : TextureRect</c>，
///     带原版 shader），`NCard.CardHighlight` 直接拿得到；
///   · 颜色 = 原版那两个常量：`NCardHighlight.red` / `NCardHighlight.gold`
///     （`NCard.ActivateRewardScreenGlow` 里给稀有/罕见卡上色用的就是这两个）；
///   · 显隐 = 原版动画 `NCardHighlight.AnimShow()` / `AnimHideInstantly()`
///     （它只是把 shader 的 `width` 参数从 0 补间到 0.075 —— 就是原版手牌亮框那个动画）。
///   ⇒ 换句话说是「把原版会亮框的那两个颜色/动画，用在我们要的牌上」，不是自绘。
///
/// 二、**被丢的那张牌**完全复用现有权威逻辑（不另写一套优先级）：
///   · `BossPiles.WorstOf(pcs, GrandFinaleSilentScript.PriorityFuncFor(boss))` ——
///     这正是 `BossPiles.DiscardOneByPriorityWithHooks` 内部那两行（它 = WorstOf + 派发钩子），
///     只是这里**只读**：不改手牌、不派钩子、不抽牌；
///   · 优先级表仍是 `GrandFinaleSilentScript.PriorityFor`（含「凑华丽」那一手的动态保护、
///     `WorstOf` 的「取数值最大、平局按手牌顺序」确定性口径）。
///   ⇒ 屏幕上亮红框的那张，和「玩家此刻打一张攻击牌会被本能反应丢掉的那张」是同一张。
///
/// 三、右侧的抽牌预览：她**抽牌堆顶上那 1~2 张**（`DrawPile.Cards[0..1]`，`0` 就是下一张），
///   画成原版 `NCard` 小卡面（缩放 0.17），摆在与「其它 Boss 的回合结束伤害预览」同一行的
///   位置（能量栏正下方那一行，由 <see cref="BossHandPanel.PlaceExtraIntents"/> 传入坐标）。
///
/// 四、刷新时机：由 `BossHandPanel.OnFrame`（每帧、项目里唯一可靠的那条帧驱动）调用 ——
///   · 框：每帧比对「该亮哪种框」，变了才动节点（`AnimShow` 有补间，不能每帧重放）；
///   · 右侧预览：按「丢谁 / 抽牌堆顶两张 / 手牌张数」拼一个签名，只有签名变了才重建卡面节点。
///   她不在场 / 不是华丽猎 / 拿不到她的 PlayerCombatState ⇒ 全部撤掉（不显示）。
/// 全部 try/catch，异常只写日志。
/// </summary>
internal static class BossSlyPreview
{
    /// <summary>右侧预览条的名字（挂在手牌栏下面，方便诊断时找）。</summary>
    private const string StripName = "SlyDrawPreview";

    /// <summary>小卡面缩放（280×392 → 47.6×66.6）。</summary>
    private const float MiniScale = 0.17f;

    private const float MiniGap = 6f;

    /// <summary>预览几张（用户口径「展示下一张牌」，这里给 1~2 张）。</summary>
    private const int PreviewCount = 2;

    /// <summary>框的三种状态。</summary>
    internal const int FrameNone = 0;
    internal const int FrameRed = 1;      // 非奇巧：会被丢掉（原版「这张牌当前无效」的红框）
    internal const int FrameGold = 2;     // 奇巧：会被丢掉并自动打出（原版「会触发额外效果」的金框）

    private static readonly Dictionary<CharBossMonster, Control> Strips = new();
    private static readonly Dictionary<CharBossMonster, string> StripSignatures = new();

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1257（用户截图：**扫腿本该红框、却完全没有框**）
    //
    // ## 根因（v0.2.1256 的缓存判据把「该亮」当成「已经亮了」）
    //   本类的 `FrameStates` 按**卡面节点实例 id** 记「上一次设的框种类」，
    //   `BossHandCard.SetCardFrame` 里判 `if (!changed) return;` —— **在 `AnimShow()` 之前就 return**。
    //   也就是说：**缓存说「不变」⇒ 一个字节都不动**。可「框到底画没画出来」其实不在缓存里，
    //   而在 `NCardHighlight` 那个 shader 的 `width` 参数上，而它**会被别人改回 0**：
    //     · 反编译 `NCard.OnReturnedFromPool()`（`NCard.cs:1507-1508`，节点从 `NodePool`
    //       取出来时跑的那一段）：`CardHighlight.Modulate = playableColor;` +
    //       `CardHighlight.AnimHideInstantly();` ⇒ **width 归零**；
    //     · 任何一次 `SetCardFrame(kind = FrameNone)` 自己也会 `AnimHideInstantly()`。
    //   ⇒ 只要「这一次」缓存说没变、而框其实已经被归零，那一格就**永久没有框**，
    //     **而且一条日志都不打**（这就是用户看到的「完全没有框」—— 日志里
    //     20:46:56 明明写着 `会被丢的牌=LEG_SWEEP（红框）`，因为算谁被丢那一半一直是对的）。
    //
    // ## 修法（不改权威判据、不新造第二套「谁会被丢」）
    //   ① **每帧核对真实状态**：`BossHandCard.FrameWidthOf` 直接读 `highlight` 的
    //      shader `width`（原版 `AnimShow` 把它补间到 0.075，隐藏时是 0）⇒ `drawnNow`；
    //   ② **自愈**：该亮（kind≠0）+ 此刻没亮 + 也不在补间宽限期内 ⇒ **重放 `AnimShow`**；
    //      （`AnimShow` 是 0.5 s 补间 ⇒ 给 `ShowGraceFrames = 40` 帧宽限，不会每帧重放把补间打断；
    //        宽限按**帧数**算、不用墙钟）；
    //   ③ **格子拆掉时清缓存**（`BossHandCard.ReleaseCell` → `Forget(instanceId)`）：
    //      节点回到 `NodePool` 再被别处取用时不会继承上一张牌的框种类；
    //   ④ **每帧复核 + 可判定日志**（用户要求的口径）：
    //      `本能反应预告 ⇒ 会被丢的牌=X（红框）；本次实际画框的节点数=N（手牌 M 张，应有 N 张）`
    //      + 只要「应有 > 实际」就再打一行 `本能反应预告校验：…漏标=[X]`。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>一格卡面的框状态：上一次设的种类 + 上一次真正请求 `AnimShow` 的帧号。</summary>
    private struct FrameState
    {
        public int Kind;
        public long ShowFrame;
    }

    private static readonly Dictionary<ulong, FrameState> FrameStates = new();

    /// <summary>`NCardHighlight.AnimShow` 的补间时长是 0.5 s ⇒ 给它 40 帧（≈0.67 s @60fps）宽限期。</summary>
    private const int ShowGraceFrames = 40;

    private static int _missLogs;

    // ★★★ v0.2.1256（用户澄清，逐字）：「**图 3 的框标的没有问题**，只是**偏折本来就不会出
    //   （因为会被生存者弃）所以应该是暗的**，但**框还是应该标的**，这两个不矛盾」。
    //
    //   ⇒ v0.2.1255 加的 `SelfDiscardInPlan`（她这一手计划里有 `SURVIVOR / ACROBATICS /
    //     PREPARED / DAGGER_THROW` 就**整手一张框都不标**）那个「保守分支」**整段删掉**，
    //     恢复成**照常标框**：判据仍是权威口径 `BossPiles.WorstOf(pcs, PriorityFuncFor(boss))`
    //     （奇巧 → 金框、其余 → 红框）。
    //   ⇒ 「那一张本来就不会出」这件事归**压暗**管，不归标框管：
    //     修在计划层（`GrandFinaleSilentBrain.PruneSelfDiscarded`）—— 她自己那笔弃牌会弃掉的牌
    //     不再进 `Plan` ⇒ 手牌栏按「不在 Plan ⇒ 压暗」自然变暗，而框照旧亮在它上面。
    //     两件事互不影响（框色按压暗后的卡面 modulate 反向补偿，见 `BossHandCard.SetCardFrame`）。

    private static int _logs;

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ v0.2.1258（用户：「而且还有点卡」）—— **每帧开销降频**
    //
    // ## 改前（v0.2.1257）每帧都在跑什么
    //   ① `BossPiles.WorstOf(pcs, PriorityFuncFor(boss))` —— 遍历手牌 **并逐个跑优先级函数**
    //      （`PriorityFor` 对处于「凑华丽窗口」里的抽牌牌还会**打日志**：实机日志里
    //      `华丽猎丢弃优先级：「BACKFLIP…」` 一秒 21 行、`「ACROBATICS…」` 21 行 —— 那些行
    //      全是从这条每帧路径冒出来的）；
    //   ② 遍历手牌栏每一格 → `SetCardFrame` → 取 `CardHighlight`（原生调用）、
    //      **读 shader `width`**、读 `cardNode.Modulate`、读 `highlight.Modulate`、可能写 modulate；
    //   ③ `TopDraws` 每帧 `new List`；`string.Join` + 拼接拼出**每帧一个新字符串**
    //      （签名里还带 `wantFrames/drawnFrames` ⇒ 漏标时签名每帧翻转 ⇒ 每帧重建卡面节点 + 打日志）；
    //   ④ `Place` 每帧读一遍面板/视口。
    //   ⇒ 实测（v0.2.1257 `mod_log.txt`，战斗中 429 个采样窗口）帧回调 **avg 均值 0.233 ms**，
    //     最后 10 个窗口 avg 0.137~0.311 ms / max 1.8~5.3 ms；`本能反应预告` 相关日志
    //     峰值 **7 行/秒**（整局 67 行）。
    //
    // ## 现在：**状态签名闸门**，签名不变就整段跳过
    //   · `StateSignature` = 手牌（张数 + 顺序 + 每张的 entry 哈希）
    //     + 抽牌堆（张数 + 顶两张 entry 哈希）+ `boss.TurnNumber`
    //     + `GrandFinaleSilentScript.FinalePiecesStamp`（「这一手要保护的抽牌牌」）
    //     + `boss.Plan.Count` + `panel.CellSignature()`（格子数 + 每格节点 id / entry 哈希）。
    //     全部只是**读字段 + 整数哈希**：不 new List、不拼字符串、不遍历节点、不算 WorstOf、不读 shader。
    //   · 签名没变 ⇒ 只跑 `Place`（一次浮点比较，位置没变就一个字节都不写），
    //     **不调 WorstOf、不遍历手牌栏、不碰任何 NCard / NCardHighlight**。
    //   · 签名变了 ⇒ 立刻走一次完整流程（重算 WorstOf、重标框、必要时重建右侧预览）。
    //   · **每 `FullPassEveryFrames`(30) 帧（≈0.5 s）强制走一次完整流程** ——
    //     保留 v0.2.1257 的「读 shader width 自愈」：框被 `NCard.OnReturnedFromPool` 归零时
    //     最迟 0.5 秒内补回来（原来是 1 帧内，用户看不出差别，但省掉了 59/60 的采样）。
    //   · 日志：**只在状态变化那一拍打一行**（带「第 N 次状态变化」计数）；漏标行只在
    //     「从正常变成漏标」或「漏标累计每 100 次」时打 ⇒ 不会出现每秒几十行的诊断刷屏。
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>每多少帧强制走一次完整复核（≈0.5 s @60fps）。</summary>
    private const int FullPassEveryFrames = 30;

    /// <summary>每只 Boss 上一次的「状态签名」。</summary>
    private static readonly Dictionary<CharBossMonster, long> StateSignatures = new();

    /// <summary>状态变化的累计次数（进日志，用来证明「只在变化时打一行」）。</summary>
    private static readonly Dictionary<CharBossMonster, int> StateChangeCounts = new();

    private static long _frameSerial;
    private static int _missTotal;

    /// <summary>廉价状态签名（只读字段 + 整数哈希；只要有一项不同，就该重算预告）。</summary>
    private static long StateSignature(CharBossMonster boss, BossHandPanel panel,
                                       MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs)
    {
        long h = 17;

        var hand = pcs.Hand.Cards;
        int handN = hand.Count;
        h = h * 31 + handN;
        for (int i = 0; i < handN; i++) h = h * 31 + EntryHash(hand[i]);

        var pile = pcs.DrawPile.Cards;
        int pileN = pile.Count;
        h = h * 31 + pileN;
        for (int i = 0; i < PreviewCount && i < pileN; i++) h = h * 31 + EntryHash(pile[i]);

        h = h * 31 + boss.TurnNumber;
        try
        {
            if (GrandFinaleSilentBrain.Matches(boss))
                h = h * 31 + GrandFinaleSilentScript.FinalePiecesStamp(boss);
        }
        catch { /* 取不到就不进签名 */ }
        try { h = h * 31 + boss.Plan.Count; } catch { /* 取不到就不进签名 */ }
        h = h * 31 + panel.CellSignature();
        return h;
    }

    private static long EntryHash(CardModel? card)
    {
        try
        {
            string? e = card?.Id?.Entry;
            return e == null ? 0L : (long)(e.GetHashCode() % 1000003);
        }
        catch { return 0L; }
    }

    /// <summary>每帧刷新（`BossHandPanel.OnFrame` 调）。</summary>
    internal static void Refresh(CharBossMonster? boss, BossHandPanel? panel)
    {
        try
        {
            if (boss == null || panel == null) return;
            // ★★ v0.2.1570（用户 2026-12-23：「**给姆忍加上华丽猎同款下 2 张牌展示**」）：
            //   姆忍也走这一套，但**只要「接下来会抽到的牌」那条预览**（抽牌堆顶 2 张小卡面）；
            //   红/金框那条是华丽猎「本能反应」专属的（要被丢的那张牌），姆忍没有那套丢弃逻辑 ⇒ 不碰框。
            bool sly = GrandFinaleSilentBrain.Matches(boss);
            bool mu = !sly && Core.LexMuNinjaMechanics.IsMu(boss);
            if (!sly && !mu) return;

            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null || boss.Creature == null || !boss.Creature.IsAlive) { ClearFor(boss); return; }

            // ★★★ v0.2.1258：**签名闸门**（见上面那段说明）—— 不变化的帧整段跳过。
            long sig = StateSignature(boss, panel, pcs);
            bool changed = !StateSignatures.TryGetValue(boss, out var prevSig) || prevSig != sig;
            bool due = (_frameSerial++ % FullPassEveryFrames) == 0;
            if (!changed && !due)
            {
                // 位置仍然每帧跟（父布局变了要跟着走）：内部对「位置没变」零写入
                Place(panel, boss, panel.LastIntentTop, panel.LastCardWidth, panel.LastEnergyCenterX);
                return;
            }
            if (changed) StateSignatures[boss] = sig;

            // ① 接下来会被「本能反应」丢掉的那一张（只读，完全复用权威逻辑）—— 只有华丽猎有这一套
            //
            // ★★★ v0.2.1256（用户澄清）：**照常标框** —— v0.2.1255 那个「她这一手自己会弃 1 张
            //     ⇒ 整手不标框」的保守闸门已删除（用户：「图 3 的框标的没有问题，只是偏折本来
            //     就不会出（因为会被生存者弃）所以应该是暗的，但框还是应该标的，这两个不矛盾」）。
            //     「它本回合不会出」由**压暗**表示（`GrandFinaleSilentBrain.PruneSelfDiscarded`
            //     把会被她自己弃掉的牌从 `Plan` 里摘掉 ⇒ 手牌栏按「不在 Plan ⇒ 压暗」画暗）。
            CardModel? discard = null;
            if (sly)
            {
                try { discard = BossPiles.WorstOf(pcs, GrandFinaleSilentScript.PriorityFuncFor(boss)); }
                catch (Exception e) { Log($"[CharBoss] 本能反应预告：算不出「会被丢的牌」（{e.Message}）"); }
            }

            // ② 手牌上标框（红 / 金）+ 复核「真的画出来了」（v0.2.1257 的 shader width 自愈，现在只在完整流程里做）
            int cells = 0, wantFrames = 0, drawnFrames = 0;
            string missed = "-";
            if (sly)
            {
                foreach (var (node, card) in panel.CellCards())
                {
                    cells++;
                    int kind = FrameKindOf(card, discard);
                    bool on = BossHandCard.SetCardFrame(node, kind);
                    if (kind == FrameNone) continue;
                    wantFrames++;
                    if (on) drawnFrames++;
                    else if (missed == "-") missed = Entry(card);
                }
                // ★ v0.2.1258：**日志限流** —— 不再是「每帧核对、每帧可能打一行」。
                //   现在只有「从正常翻成漏标」（边沿）或「漏标累计每 100 次」才写一行，
                //   并带上累计计数（用户要的「状态变化时打一次 + 计数」）。
                if (drawnFrames < wantFrames)
                {
                    _missTotal++;
                    if (_missLogs++ < 20 || (_missTotal % 100) == 0)
                    {
                        Log($"[CharBoss] 本能反应预告校验：应有 {wantFrames} 张亮框，本帧实际画出 {drawnFrames} 张" +
                            $"（手牌 {cells} 张，漏标=[{missed}]；漏标累计第 {_missTotal} 次，日志最多 20 行）" +
                            "⇒ 下一拍完整复核会重放 AnimShow 自愈（每 30 帧核对一次 shader width）");
                    }
                }
            }

            // ③ 右侧「接下来会抽到的牌」—— 只在「内容」变了才重建（签名里**不再带**画框数，
            //   否则漏标/补上会让签名每帧翻转 ⇒ 每帧重建卡面节点）。
            var top = TopDraws(pcs, PreviewCount);
            string sig2 = (discard == null ? "-" : Entry(discard)) + "|" +
                          string.Join(",", top.ConvertAll(Entry)) + "|" + pcs.Hand.Cards.Count;
            if (!StripSignatures.TryGetValue(boss, out var prev) || !string.Equals(prev, sig2, StringComparison.Ordinal))
            {
                StripSignatures[boss] = sig2;
                BuildStrip(boss, panel, top);
                int n = StateChangeCounts.TryGetValue(boss, out var c0) ? c0 + 1 : 1;
                StateChangeCounts[boss] = n;
                if (_logs++ < 40)
                {
                    string who = sly ? "本能反应预告" : "姆忍抽牌预览（华丽猎同款下 2 张）";
                    Log($"[CharBoss] {who} ⇒ 会被丢的牌={(discard == null ? "（没有可丢的）" : Entry(discard) + "（" + (IsSly(discard) ? "奇巧→金框" : "红框") + "）")}" +
                        $"；本次实际画框的节点数={drawnFrames}（手牌 {cells} 张，应有 {wantFrames} 张）" +
                        $"；接下来会抽到=[{string.Join(",", top.ConvertAll(Entry))}]（抽牌堆 {pcs.DrawPile.Cards.Count} 张）" +
                        $"（第 {n} 次状态变化；★ v0.2.1258：签名不变就整段跳过，日志只在变化时打）");
                }
            }

            // ★★★ v0.2.1255（图 1：刚出现时位置偏，打一张攻击牌才归位）：
            //   **每帧都重算一次摆位**，不再只靠 `LayoutCells`（它只在「手牌/状态变了」时才跑）。
            //   根因与修法见 <see cref="Place"/> 的注释。
            Place(panel, boss, panel.LastIntentTop, panel.LastCardWidth, panel.LastEnergyCenterX);
        }
        catch (Exception e)
        {
            Log("[CharBoss] 本能反应预告刷新失败（纯显示）: " + e.Message);
        }
    }

    /// <summary>这一格的牌该亮哪种框。</summary>
    private static int FrameKindOf(CardModel? card, CardModel? discard)
    {
        if (card == null || discard == null) return FrameNone;
        if (!ReferenceEquals(card, discard)) return FrameNone;
        return IsSly(card) ? FrameGold : FrameRed;
    }

    private static bool IsSly(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            if (card.IsSlyThisTurn) return true;
            return card.Keywords != null && card.Keywords.Contains(CardKeyword.Sly);
        }
        catch { return false; }
    }

    /// <summary>她抽牌堆**顶上**那几张（`Cards[0]` 就是下一张）。</summary>
    private static List<CardModel> TopDraws(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs, int count)
    {
        var list = new List<CardModel>();
        try
        {
            var pile = pcs?.DrawPile;
            if (pile == null) return list;
            for (int i = 0; i < pile.Cards.Count && list.Count < count; i++)
            {
                var card = pile.Cards[i];
                if (card != null) list.Add(card);
            }
        }
        catch { /* 纯显示 */ }
        return list;
    }

    /// <summary>重建右侧那排小卡面（只放 0~2 张）+ **正下方居中的「下两张牌 / 下一张牌」文字**。</summary>
    private static void BuildStrip(CharBossMonster boss, BossHandPanel panel, List<CardModel> cards)
    {
        try
        {
            Control? strip = null;
            if (Strips.TryGetValue(boss, out var old) && old != null && GodotObject.IsInstanceValid(old)) strip = old;

            if (strip == null)
            {
                strip = new Control { Name = StripName, MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddChild(strip);
                Strips[boss] = strip;
            }

            // 先清掉旧的卡面
            foreach (var child in strip.GetChildren())
            {
                if (child is Node n && GodotObject.IsInstanceValid(n)) n.QueueFree();
            }

            float miniW = BossHandCard.NativeWidth * MiniScale;
            float miniH = BossHandCard.NativeHeight * MiniScale;
            float x = 0f;
            int shown = 0;
            foreach (var card in cards)
            {
                if (card == null) continue;
                var node = NCard.Create(card, ModelVisibility.Visible);
                if (node == null) continue;
                strip.AddChild(node);
                node.Size = new Vector2(BossHandCard.NativeWidth, BossHandCard.NativeHeight);
                node.Scale = new Vector2(MiniScale, MiniScale);
                node.Position = new Vector2(x, 0f);
                node.MouseFilter = Control.MouseFilterEnum.Ignore;
                node.Visible = true;
                try { node.UpdateVisuals(PileType.Draw, CardPreviewMode.Normal); }
                catch { /* 卡图类模组掐了这一步就只画卡牌本体 */ }
                x += miniW + MiniGap;
                shown++;
            }

            float stripW = Math.Max(1f, x - MiniGap);
            float stripH = miniH;

            // ★★★ v0.2.1255（用户口径）：「在这两张牌下面写「**下两张牌**」四个字」
            //   —— 1 张写「下一张牌」，0 张不显示这段文字。
            //   字体/字号与工程里其它自绘文字一致（`BossHandCard` 的 `Label` + 主题字体 + 字号覆盖）；
            //   位置 = 小卡面**正下方居中**（`HorizontalAlignment.Center` + 与 strip 等宽）。
            if (shown > 0)
            {
                try
                {
                    const float labelH = 20f;
                    var label = new Label
                    {
                        Name = "SlyPreviewLabel",
                        Text = shown >= 2 ? "下两张牌" : "下一张牌",
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Position = new Vector2(0f, miniH + 2f),
                        Size = new Vector2(stripW, labelH),
                    };
                    label.AddThemeFontSizeOverride("font_size", 15);
                    label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.86f));
                    label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.75f));
                    strip.AddChild(label);
                    stripH = miniH + 2f + labelH;
                }
                catch { /* 纯显示：写不出字就算了，卡面照旧 */ }
            }

            strip.Size = new Vector2(stripW, stripH);
            strip.Visible = true;

            // ★★★ v0.2.1255（图 1 的根因之一）：**建完节点立刻摆一次**，不等下一帧的
            //   `LayoutCells`（它只在手牌/状态变了才跑，见 `Place` 的注释）。
            Place(panel, boss, panel.LastIntentTop, panel.LastCardWidth, panel.LastEnergyCenterX);
        }
        catch (Exception e)
        {
            Log("[CharBoss] 本能反应预告：右侧抽牌预览建卡失败（纯显示）: " + e.Message);
        }
    }

    /// <summary>
    /// 摆位：**每帧**由 `Refresh` 与 `BossHandPanel.PlaceExtraIntents`（布局重建时）各调一次。
    /// 位置 = **能量栏正下方那一行**（和「回合结束时会打多少」的独立意图同一行），横向居中在能量栏下。
    ///
    /// ★★★ v0.2.1255（用户图 1：「**意图右侧那两张小卡面位置不对，但打一张攻击牌就对了**」）：
    ///
    ///   **根因**（两个叠加，都在「第一次出现」那一帧）：
    ///     ① v0.2.1254 只在 `BossHandPanel.LayoutCells → PlaceExtraIntents` 里调 `Place`，
    ///        而 `LayoutCells` 只在 `_layoutDirty`（手牌 / 状态条 / 能量真的变了）时才跑；
    ///        可这两张小卡面是 `Refresh`（每帧）**新建**的 —— 建节点的时候**根本没摆过位**，
    ///        `Position` 还是 `(0,0)`（面板左上角）⇒ 那一帧它们出现在「意图右侧偏上」的错位置；
    ///        玩家**打一张攻击牌** ⇒ 「本能反应」丢 1 抽 1 ⇒ 手牌变了 ⇒ `Rebuild` → `LayoutCells`
    ///        → `PlaceExtraIntents` → `Place` ⇒ **位置才归位**（用户看到的「打一张攻击牌就对了」）。
    ///     ② 就算摆过一次，`Place` 用的 `intentTop` / `cardW` / 能量栏中心都是**布局那一刻**的值
    ///        （它们会随「本回合最大手牌数」「整块缩放」变），面板尺寸没算好时还可能读到 0。
    ///
    ///   **修法**：①建完节点立刻 `Place` 一次（`BuildStrip` 末尾已经调）；
    ///            ②`Refresh` **每帧**都重算位置（父布局一变就自动跟，不再等「签名变了才重建」那一路）；
    ///            ③对「父节点 size 为 0 / 坐标取不到」加兜底 —— 用我们自己的锚点推出
    ///              （`panel.LastEnergyCenterX` 拿不到就退回面板宽度的一半，`intentTop` 拿不到就用
    ///               能量栏中心那一行的高度），**不依赖面板 layout 是否已经算完**。
    /// </summary>
    internal static void Place(BossHandPanel panel, CharBossMonster? boss, float intentTop, float cardW,
                                float energyCenterX)
    {
        try
        {
            if (boss == null) return;
            if (!Strips.TryGetValue(boss, out var strip)) return;
            if (strip == null || !GodotObject.IsInstanceValid(strip)) return;

            float w = Math.Max(1f, strip.Size.X);

            // ③ 兜底：拿不到能量栏中心（= 面板还没排版 / 状态条还没建好）就退回面板中心
            float cx = energyCenterX;
            if (!(cx > 1f))
            {
                float panelW = 0f;
                try { panelW = panel.Size.X; } catch { panelW = 0f; }
                if (panelW > 1f) cx = panelW * 0.5f;
                else
                {
                    // 面板自己都还没 size（首次建节点那一帧）⇒ 用 Boss 立绘锚点 + 固定偏移
                    // （与 `BossHandPanel.AnchorCenterOffsetX` 同一套式子，不依赖任何 layout）
                    var (anchorX, _, _, _) = BossHandAnchor.Resolve(boss, panel.GetViewportRect().Size);
                    cx = anchorX + panel.AnchorCenterOffsetX;
                }
            }
            if (!(cx > 1f)) cx = w * 0.5f;              // 最后兜底：贴着原点也要能看

            // `intentTop` 取不到（0）时用「卡宽的一倍」顶一下 —— 至少贴在能量栏下方那一行
            float top = intentTop > 1f ? intentTop - 0.18f * cardW : -0.18f * Math.Max(1f, cardW);

            var target = new Vector2(cx - w * 0.5f, top);
            // ★ v0.2.1258：位置没变就**一个字节都不写**（每帧 `Position = …` 会让 Godot 重排/重绘）。
            if (!float.IsNaN(target.X) && !float.IsNaN(target.Y))
            {
                try
                {
                    var cur = strip.Position;
                    if (Math.Abs(cur.X - target.X) > 0.01f || Math.Abs(cur.Y - target.Y) > 0.01f)
                        strip.Position = target;
                }
                catch { strip.Position = target; }
            }
            if (!strip.Visible) strip.Visible = true;

            if (_placeLogs < 6)
            {
                _placeLogs++;
                Log($"[CharBoss] 本能反应预告定位：能量栏中心 cx={cx:0.#} / 行宽 {w:0.#} / intentTop={intentTop:0.#}"
                    + $" / cardW={cardW:0.#} ⇒ pos={strip.Position}（每帧重算，父布局一变自动跟）");
            }
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>「本能反应预告定位」这条核对日志最多打几条。</summary>
    private static int _placeLogs;

    /// <summary>这只 Boss 的预告全部撤掉（她死了 / 离场）。</summary>
    internal static void ClearFor(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (Strips.TryGetValue(boss, out var strip))
            {
                if (strip != null && GodotObject.IsInstanceValid(strip)) strip.QueueFree();
                Strips.Remove(boss);
            }
            StripSignatures.Remove(boss);
            StateSignatures.Remove(boss);
            StateChangeCounts.Remove(boss);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>整场清掉（换局 / 回主菜单）。</summary>
    internal static void Clear()
    {
        try
        {
            foreach (var strip in Strips.Values)
            {
                if (strip != null && GodotObject.IsInstanceValid(strip)) strip.QueueFree();
            }
            Strips.Clear();
            StripSignatures.Clear();
            StateSignatures.Clear();
            StateChangeCounts.Clear();
            FrameStates.Clear();
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// ★ v0.2.1257：**这一格现在该不该重放 `AnimShow`**。
    /// <paramref name="drawnNow"/> = 此刻真的能看见框（读 shader `width`，读不到时由调用方传「按已画好算」）。
    /// 判据：① 该亮的种类变了 ⇒ 一定重放；② 已经在屏幕上 ⇒ 不动（不打断补间）；
    ///       ③ 正在补间宽限期内 ⇒ 等它补完；④ 否则（该亮、没亮、也没在补间）⇒ 重放（自愈）。
    /// </summary>
    internal static bool ShouldShow(ulong instanceId, int kind, bool drawnNow, long frame)
    {
        if (!FrameStates.TryGetValue(instanceId, out var st)) st = default;
        bool changed = st.Kind != kind;
        bool inGrace = st.ShowFrame > 0 && frame >= st.ShowFrame && frame - st.ShowFrame <= ShowGraceFrames;
        bool show = changed || (!drawnNow && !inGrace);
        FrameStates[instanceId] = new FrameState { Kind = kind, ShowFrame = show ? frame : st.ShowFrame };
        return show;
    }

    /// <summary>★ v0.2.1257：这一格现在该不该把框收掉（缓存说亮过、或此刻真的还亮着）。</summary>
    internal static bool ShouldHide(ulong instanceId, bool drawnNow)
    {
        bool known = FrameStates.TryGetValue(instanceId, out var st) && st.Kind != FrameNone;
        if (known || drawnNow) FrameStates[instanceId] = default;
        return known || drawnNow;
    }

    /// <summary>
    /// ★ v0.2.1257：**格子拆掉时清掉这一格的框缓存**（`BossHandCard.ReleaseCell` 调）。
    /// 为什么必须：`NCard` 是 `IPoolable`，回到 `NodePool` 再被取用时原版
    /// `OnReturnedFromPool()` 会把框 `AnimHideInstantly()`（width → 0），
    /// 缓存若还在就会说「种类没变」⇒ 新那张牌永远没有框。
    /// </summary>
    internal static void Forget(ulong instanceId)
    {
        try
        {
            FrameStates.Remove(instanceId);
            BossHandCard.ForgetFrameTint(instanceId);   // ★ v0.2.1258：框色补偿的缓存一起清
        }
        catch { /* 纯显示 */ }
    }

    private static string Entry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static void Log(string message)
    {
        try { Logger.Log(message); } catch { /* 忽略 */ }
    }
}
