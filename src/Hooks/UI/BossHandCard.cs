using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.UI;

/// <summary>
/// 手牌栏里「一个格子」的构建：一张卡面 + 它下方一排意图（一张牌可能有多个效果，
/// 例如痛击 = 攻击 8 + 2 层易伤，就会显示两个图标）。
/// 拆出来是因为这里有三个必须记住的坑（都写在注释里），与面板的布局逻辑关系不大。
/// </summary>
public static partial class BossHandCard
{
    // 卡面缩放：0.34 → 显示尺寸 ≈ 95×133（原版手牌是 1.0，Boss 这边要同时塞下遗物条/意图/球位）
    public const float CardScale = 0.34f;
    public const float NativeWidth = 280f;        // 卡牌原始尺寸（缩放前的坐标系）
    public const float NativeHeight = 392f;
    public const string IntentsRowName = "Intents";


    // 悬停放大 / 拆格子时的 MouseExited 见 BossHandCard.Hover.cs（用户明确要求的功能）

    /// <summary>在 <paramref name="parent"/>（必须已经在场景树里）里建一个格子。</summary>
    /// <param name="bright">
    /// 画亮还是压暗。**不等同于 <paramref name="planned"/> != null**：
    /// 所向无敌是「展示牌 + 回合结束免费打出」，不在 Plan 里但该亮（用户实测要求）。
    /// </param>
    public static Control BuildCell(Control parent, CharBossMonster boss, CardModel card, PlannedPlay? planned,
                                    bool bright)
    {
        var cell = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        // 先把 cell 挂进树：子节点的 _Ready 才会跑（NCard 的视觉、NIntent 的内部字段都靠它）
        parent.AddChild(cell);
        BuildCardFace(cell, card, planned, bright);
        BuildIntentRow(cell, boss, planned);
        return cell;
    }

    /// <summary>卡面本体。悬停放大（WireHover）在 BossHandCard.Hover.cs 里。</summary>
    ///
    /// ★ v0.2.791（玩家反馈 2026-11-19：「装了卡厄斯皮肤会看不到 boss 手牌」）：
    ///   卡面完全依赖 `NCard.Create` + `UpdateVisuals`，而**卡图/皮肤类模组**（例如工坊的
    ///   「亡灵契约者卡图 卡厄斯修女奥尔莱亚」）正是接管这两步去换贴图的 —— 一旦它在我们的
    ///   语境里抛异常，这里以前只打一行 `NCard.Create failed: …` 然后**什么都不画**
    ///   ⇒ 玩家看到的就是「看不到 boss 手牌」。
    ///   现在三层兜底：
    ///     ① 原版路径（Create + UpdateVisuals）；
    ///     ② 换一张新节点、**跳过 UpdateVisuals**（皮肤换图那步不做，至少卡牌本体还在）；
    ///     ③ 还不行 ⇒ 画一块**纯文本占位**（卡牌 id），保证玩家总能看见她手里有什么牌。
    ///   每次都把「哪一步、什么异常」记一行日志，下次反馈一眼能定位是哪个模组掐的。
    private static void BuildCardFace(Control cell, CardModel card, PlannedPlay? planned, bool bright)
    {
        string entry = SafeEntry(card);
        // ★★ v0.2.1134（用户截图：卡面显示 `cards.WHEEL_OF_FORTUNE.title+` 这种**原始本地化键**）
        //   ⇒ 先看清「这张牌是哪个程序集造出来的」。这个 id 在整个安装目录里都搜不到，只能这样定位。
        try
        {
            if (_faceDiagLogs++ < 60)
            {
                var ty = card?.GetType();
                string asmName = "";
                try { asmName = ty?.Assembly.GetName().Name ?? ""; } catch { asmName = ""; }
                string title = "";
                try { title = card?.Title ?? ""; } catch { title = ""; }
                Logger.Log($"[CharBoss] 卡面诊断：entry={entry} 类型={ty?.FullName ?? "?"} 程序集={asmName} 标题={title}");
                string desc = "";
                // ★ v0.2.1148：以前直接 `Description.GetFormattedText()` —— 那**没有** DynamicVars，
                //   文案里带 `{Cards}` / `{Energy:energyIcons()}` / `{IfUpgraded:show(...)}` 的牌
                //   在这里会抛格式化错误（LocManager 会打一行 Localization formatting error 日志）。
                //   改走原版「按牌堆算描述」的公开入口：它会把 DynamicVars + IfUpgradedVar 都加进去。
                try { desc = card?.GetDescriptionForPile(PileType.Hand) ?? ""; } catch { desc = ""; }
                if (desc.Length > 40) desc = desc.Substring(0, 40);
                Logger.Log($"[CharBoss] 卡面描述诊断：entry={entry} 描述={desc}");
            }
        }
        catch { /* 纯诊断 */ }

        string? why = null;
        if (TryBuildCardNode(cell, card, planned, bright, skipVisuals: false, ref why))
        {
            FaceFailedEntries.Remove(entry);
            return;
        }

        if (TryBuildCardNode(cell, card, planned, bright, skipVisuals: true, ref why))
        {
            if (FaceFailedEntries.Add(entry))
                Logger.Log($"[CharBoss] 手牌卡面：{entry} 的「刷新视觉」这一步被别的模组掐了" +
                           $"（{why}）⇒ 已退回「只放卡牌本体、不刷新贴图」的画法" +
                           "（多半是卡图/皮肤类模组改了 NCard）");
            return;
        }

        if (FaceFailedEntries.Add(entry))
            Logger.Log($"[CharBoss] 手牌卡面渲染失败：{entry}（{why}）⇒ 改成文本占位" +
                       "（多半是卡图/皮肤类模组改了 NCard；把这行发我就能定位）");
        BuildTextFallback(cell, card, entry);
    }

    /// <summary>已经退到「备用画法」的卡（每个 id 只打一行日志）。</summary>
    private static readonly HashSet<string> FaceFailedEntries = new(StringComparer.Ordinal);

    /// <summary>★ v0.2.1503 诊断：每条「手牌栏意图行」只记一次。</summary>
    private static readonly HashSet<string> _rowLogs = new(StringComparer.Ordinal);

    /// <summary>建一张卡面并刷新视觉；成功返回 true。失败时 <paramref name="why"/> 里是原因。</summary>
    private static bool TryBuildCardNode(Control cell, CardModel card, PlannedPlay? planned, bool bright,
                                         bool skipVisuals, ref string? why)
    {
        try
        {
            var cardNode = NCard.Create(card, ModelVisibility.Visible);
            if (cardNode == null) { why = "NCard.Create 返回 null"; return false; }

            cell.AddChild(cardNode);
            WireHover(cell, cardNode);
            // 池子里回收的 NCard 尺寸被重置成 0，而卡面内部节点是按锚点撑满父级的
            // —— 父级 0 尺寸会让整张卡塌成看不见，必须显式给回卡牌原始尺寸。
            cardNode.Size = new Vector2(NativeWidth, NativeHeight);
            cardNode.Scale = new Vector2(CardScale, CardScale);
            // 要接收鼠标事件才能做「悬停放大」（用户要求的功能）
            cardNode.MouseFilter = Control.MouseFilterEnum.Stop;
            cardNode.Visible = true;

            // 要打的牌（含「回合结束会自动打出」的展示牌）保持原色；真打不出的压暗
            cardNode.Modulate = bright ? Colors.White : DimColor;

            // 卡面上的伤害/格挡数字是「对着目标算出来的」：
            // 不告诉节点预览目标，「欺凌」这类按目标易伤层数加伤的牌只会显示基础值。
            // 注意 CardModel.CurrentTarget 是只读的，得走 NCard.SetPreviewTarget。
            if (planned != null)
            {
                try { cardNode.SetPreviewTarget(planned.Target); }
                catch (Exception e) { why = "SetPreviewTarget: " + e.Message; }
            }

            // Create 只从池子里取节点并设 Model，不会刷视觉，必须显式刷一次
            //（这一步正是「卡图/皮肤模组」接管的地方 ⇒ 单独兜一层，它炸了也别把整张卡丢掉）
            if (!skipVisuals)
            {
                try { cardNode.UpdateVisuals(PileType.Hand, CardPreviewMode.Normal); }
                catch (Exception e)
                {
                    why = (why == null ? string.Empty : why + " / ") +
                          "UpdateVisuals: " + e.GetType().Name + ": " + e.Message;
                    return false;
                }
            }
            return true;
        }
        catch (Exception e)
        {
            why = (why == null ? string.Empty : why + " / ") + e.GetType().Name + ": " + e.Message;
            return false;
        }
    }

    /// <summary>最后的兜底：一块纯文本占位（卡牌 id），保证手牌栏不是空的。</summary>
    /// <summary>
    /// 卡面上要显示的文字：**取卡牌自己的本地化标题**（v0.2.1131）。
    /// 以前这里直接显示 `entry`（如 `THE_EMPEROR`），用户看到的就是「英文」——
    /// 而实际上塔罗牌是有官方中文的（中央那张打出的牌就是中文），只是我们这条**占位文本**路径没用标题。
    /// </summary>
    private static string? SafeTitle(CardModel? card)
    {
        try
        {
            string? t = card?.Title;
            if (!string.IsNullOrWhiteSpace(t)) return t;
            return null;
        }
        catch { return null; }
    }
    private static void BuildTextFallback(Control cell, CardModel? card, string entry)
    {
        try
        {
            var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            cell.AddChild(panel);
            panel.Size = new Vector2(NativeWidth * CardScale, NativeHeight * CardScale);
            panel.Position = Vector2.Zero;

            var label = new Label
            {
                Text = SafeTitle(card) ?? entry,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            label.AddThemeFontSizeOverride("font_size", 18);
            panel.AddChild(label);
        }
        catch { /* 连占位都建不出来就算了，绝不影响战斗 */ }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 意图排成一行放在卡面正下方：**与卡牌左侧对齐**，顶端贴着卡牌底端（由面板负责定位）。
    /// 只有「本回合要打」的牌才有。
    /// </summary>
    internal static void BuildIntentRow(Control cell, CharBossMonster boss, PlannedPlay? planned)
    {
        if (planned == null) return;
        // 意图一条都没有、但有「天际钻头预告」的牌（星位序列）也要建这一行 —— 否则标签没地方挂
        if (planned.Intents.Count == 0 && planned.DrillPerHit <= 0) return;

        // ★★ v0.2.1504（用户 2026-12-20：「用快速 SL 的**重启房间**之后，手牌栏的无来源伤害变成 6 6 / 6 6 6」）：
        //   以前这里直接 `cell.AddChild(row)`，而 `RefreshIntents` 只按 `Name == IntentsRowName` 删**一个**。
        //   一旦同一格上出现第二行，Godot 会把重名的子节点自动改名（`@HBoxContainer@123`）⇒
        //   之后再也匹配不上那个名字 ⇒ **旧的意图行永远留在格子里**，与新行叠着画
        //   （两个徽章叠在一起 = 「6 6」「6 6 6」）。
        //   这里先把自己以前建过的意图行**统统清掉**（按「是 HBoxContainer」认，不依赖名字），再建新的。
        RemoveIntentRows(cell);

        var row = new HBoxContainer
        {
            Name = IntentsRowName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Begin,   // 左对齐卡牌
        };
        // 收紧同一张牌内多个意图的间距（用户：原来太散，容易压到右侧卡牌的意图上）
        row.AddThemeConstantOverride("separation", BossHandPanel.IntentSeparation);
        cell.AddChild(row);

        var targets = new List<Creature> { planned.Target };

        // 顺序（用户 2026-10-29）：「**防御排最后**，否则翻越撑击的伤害数字会被挡住」。
        // 意图行是从卡牌左侧往右排的，越靠右越容易被右边的卡面/邻座面板压住；
        // 格挡图标只有一个箭头、几乎不带数字信息，压住它损失最小 ⇒ 把所有 `DefendIntent`
        // 挪到这一行的末尾（其余意图保持原顺序：先牌本身的、再激发球的）。
        var ordered = new List<AbstractIntent>(planned.Intents.Count);
        // ★ 2026-11-10：只有**这一行里有攻击意图**时才需要把守势挪到最后（原意是不让格挡挡住伤害数字）。
        //   三层「抉择储」的候选牌是「守势+强化」这种纯功能行，用户要的就是守势在前 ⇒ 保持原顺序。
        bool hasAttack = false;
        foreach (var intent in planned.Intents)
        {
            if (intent is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent
                || intent is MegaCrit.Sts2.Core.MonsterMoves.Intents.MultiAttackIntent) { hasAttack = true; break; }
        }
        if (!hasAttack)
        {
            ordered.AddRange(planned.Intents);
        }
        else
        {
            foreach (var intent in planned.Intents)
            {
                if (intent is DefendIntent) continue;
                ordered.Add(intent);
            }
            foreach (var intent in planned.Intents)
            {
                if (intent is DefendIntent) ordered.Add(intent);
            }
        }

        foreach (var intent in ordered)
        {
            // ★ v0.2.1503 诊断（用户：「用快速 SL 之后意图状态机和无来源伤害就坏了」）：
            //   把「这一格到底画了哪几条意图」记一行，用来分清是**计划里就多了一条**还是**画了两遍**。
            try
            {
                string sig = SafeEntry(planned.Card) + "/T" + boss.TurnNumber + "/" + planned.Intents.Count;
                if (_rowLogs.Add(sig))
                {
                    var desc = new List<string>(planned.Intents.Count);
                    foreach (var one in planned.Intents)
                    {
                        string d = one?.GetType().Name ?? "null";
                        try
                        {
                            if (one is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent ai)
                                d += $"({ai.GetSingleDamage(targets, boss.Creature)}×{ai.Repeats})";
                        }
                        catch { /* 诊断 */ }
                        desc.Add(d);
                    }
                    Logger.Log($"[CharBoss] 手牌栏意图行：{SafeEntry(planned.Card)}（第 {boss.TurnNumber} 回合）" +
                               $"共 {planned.Intents.Count} 条 → [{string.Join(",", desc)}]");
                }
            }
            catch { /* 诊断而已 */ }
            AddIntent(boss, intent, targets, row);
        }
        // ★ 彩虹机（用户 2026-11-07）：「会触发节拍器的那张牌」下面再标一条**30 无来源群伤**。
        //   游戏里这 30 点确实会打出来（节拍器第 5 颗球），以前意图上完全看不见。
        try { AddExtraAoeLabel(boss, planned, row); } catch (Exception e) { Logger.Log("[CharBoss] 额外群伤标记失败: " + e.Message); }
        // ★ 2026-11-10（三层「抉择储」）：「星位序列」下面画出「选它之后天际钻头会多打多少」，
        //   例如第一回合 **8×12** —— 用的是**原版的意图节点**（`MultiAttackIntent` → `NIntent`），
        //   不是自造的 Label（用户 2026-11-10：「你用原版的，别自己瞎搞」）。
        //   ⚠ 但它**不进** `planned.Intents` ⇒ 也就不会进原版 `MoveState.Intents`，
        //   薄荷尖塔（读 `NextMove.Intents` 统计本回合总伤害）不会把它算进去（用户要求只改这一点）。
        try { AddDrillGainIntent(boss, planned, targets, row); }
        catch (Exception e) { Logger.Log("[CharBoss] 天际钻头预告意图失败: " + e.Message); }
        // ★ v0.2.1066（华丽猎）：**虚意图** —— 画出来但压淡（用户口径：「显示的意图应该是虚的，
        //   类似抉择储第一回合天际钻头的意图，显示伤害但不被薄荷尖塔计算」）。
        //   「不被薄荷尖塔计算」不靠这里，靠的是它**不在 Plan / DisplayPlays 里**
        //   （`CharBossMonster.HollowPlays`，见 `PublishVanillaIntents` 只发那两份）。
        try
        {
            if (planned.HollowIntent) row.Modulate = new Color(1f, 1f, 1f, 0.5f);
        }
        catch { /* 纯显示 */ }
        try { ApplyIntentShift(boss, row); } catch { /* 忽略 */ }
        // ★ v0.2.1503 诊断：这一格**实际画了几个徽章**（用来分辨「多画了」还是「计划里就多」）
        try
        {
            string sig2 = "N/" + SafeEntry(planned.Card) + "/T" + boss.TurnNumber + "/" + row.GetChildCount();
            if (_rowLogs.Add(sig2))
                Logger.Log($"[CharBoss] 手牌栏意图行节点数：{SafeEntry(planned.Card)}（第 {boss.TurnNumber} 回合）" +
                           $"计划 {planned.Intents.Count} 条 ⇒ 徽章 {row.GetChildCount()} 个");
        }
        catch { /* 诊断 */ }
        try { ApplyCrowdedIntentFade(boss, planned, row); } catch { /* 忽略 */ }

        // 激发球的意图（攻势 / `伤害×次数` / 守势）已经在计划阶段由 BossOrbSim 算好并塞进 Intents，
        // 这里不再自己拼 —— 顺序才是对的（先牌本身的意图，再激发的意图）。
    }

    /// <summary>
    /// **Boss ≥ 3 只、且某只本回合展示超过 3 张牌时，把它的「卡牌」压成半透明**
    /// （用户 2026-11-28 二次订正 + v0.2.1070/1071/1073 三次改口径）：
    /// > 「大于等于 4 个 boss 时，除了最左侧 boss，其它 boss 的意图中的牌数量大于 3 时**卡牌**应该半透明」
    /// > 2026-12-03：「把 boss 最低数量调成 3」「boss 本回合展示的所有牌 > 3」「亮的暗的都算」
    /// > 2026-12-03 二次订正：**「我是希望上面的卡牌是半透明的而不是下面的意图是半透明的」**
    ///
    /// ⇒ 判据（不是「第 4 张及以后」，而是**整只 Boss 的所有卡**）：
    ///   1. 场上活着的我们的 Boss **≥ 3 只**；
    ///   2. 这只 Boss 本回合**一共展示超过 3 张牌**（手牌栏里所有格子：亮的暗的都算，
    ///      见 <see cref="ShownCardCount"/>）；
    ///   3. **最左侧那只 Boss 不做**；
    ///   4. ★ v0.2.1073：半透明作用在**卡面节点**（`NCard.Modulate.a *= 0.45`）上，
    ///      **意图行保持完全不透明** —— 玩家要看的就是那排伤害/格挡数字，糊掉就没意义了
    ///      （v0.2.998~1072 一直糊的是意图行，所以用户说「似乎没实现」其实是「糊错了东西」）。
    /// 只在重建意图行时算一次，不是每帧。
    /// </summary>
    internal static void ApplyCrowdedIntentFade(CharBossMonster boss, PlannedPlay? planned, Control row)
    {
        try
        {
            if (boss == null || row == null || !GodotObject.IsInstanceValid(row)) return;
            var cell = row.GetParent() as Control;

            bool wantFade = false;
            int bossCount = AliveBossCount(boss);
            if (bossCount >= 3)
            {
                int cards = ShownCardCount(boss);
                if (cards <= 3)
                {
                    DiagOnce(boss, bossCount, cards, false, "展示牌数≤3");
                }
                else if (IsLeftmostBoss(boss))
                {
                    DiagOnce(boss, bossCount, cards, true, "最左侧不受限");
                }
                else
                {
                    wantFade = true;
                    DiagOnce(boss, bossCount, cards, false, "已把**卡牌**设为半透明 0.45（意图行保持清晰）");
                }
            }

            ApplyCardFade(cell, planned, row, wantFade);
        }
        catch { /* 纯表现层，出问题就按原样显示 */ }
    }

    /// <summary>卡牌半透明时的不透明度（用户口径：卡面糊、意图不糊）。</summary>
    private const float CardFadeAlpha = 0.45f;

    /// <summary>
    /// 「本回合不会打」的牌压暗成什么颜色（`BuildCardFace` 与 <see cref="ApplyCardFade"/> 共用同一个基数）。
    ///
    /// ★★★ v0.2.1258（图 2：**奇巧牌仍无金框**）：**alpha 由 0.85 改成 1.0**。
    ///
    /// 为什么（这是 v0.2.1255 / 1256 那两次「反向补偿 modulate」都没治好金框的**真正**原因）：
    /// 原版框是 `%Highlight`（`NCardHighlight`），它用的是 `shaders/card_ripple.gdshader`，里面：
    /// <code>
    /// float brightness = COLOR.a - sdf_alpha + easeAmount;      // COLOR = 贴图 × modulate 链
    /// COLOR.a = smoothstep(1.0 - width, 1.0, brightness);
    /// </code>
    /// ⇒ **框亮不亮由 `COLOR.a` 决定**，而 `COLOR.a` = 贴图 alpha × **卡面 modulate 的 alpha** ×
    ///   框自己的 modulate alpha。`NCardHighlight.gold/red` 的 alpha 都是 0.98（要 `brightness ≈ 0.98`
    ///   才过 `smoothstep(0.925, 1.0)` 那道坎）。
    /// 卡面被压暗时 alpha = 0.85 ⇒ 框的最终 alpha 只能到 0.85（**钳在 1 也补不回来**：
    /// `clamp(0.98/0.85)=1.0`，乘回去还是 0.85）⇒ `brightness ≈ 0.83~0.85` ⇒
    /// `smoothstep(0.925, 1.0, 0.84) = 0` ⇒ **整条框完全透明**。
    /// 这正好解释了两件事：①**亮着的牌**（modulate 白、alpha=1）上红/金框都看得见；
    /// ②**压暗的牌**上红框、金框**一个都看不见**（用户看到的「奇巧牌没有金框」就是这一类）。
    ///
    /// ⇒ 压暗只压 RGB（0.42/0.42/0.48，还是明显更暗），**alpha 保持 1.0**，
    ///   框的 `COLOR.a` 才能回到 0.98；配合 <see cref="SetCardFrame"/> 里**不钳位**的反向补偿，
    ///   最终画出来的就是**原版那个金 (1, 0.784, 0) / 红 (0.83, 0, 0.33)**。
    /// </summary>
    internal static readonly Color DimColor = new Color(0.42f, 0.42f, 0.48f, 1.0f);

    // ── ★ v0.2.1258：框色反向补偿的缓存（「modulate 变了才算」） ────────────────────

    /// <summary>反向补偿的上限：允许 >1（Godot 的 modulate 是浮点通道，不钳到 1）。</summary>
    private const float TintCeil = 4f;

    /// <summary>一格卡面的框色补偿记录。</summary>
    private struct FrameTint
    {
        public int Kind;
        public Color Carrier;
        public Color Applied;
    }

    private static readonly Dictionary<ulong, FrameTint> FrameTintCache = new();

    private static int _tintLogs;

    private static bool SameColor(Color a, Color b)
        => Math.Abs(a.R - b.R) < 0.002f && Math.Abs(a.G - b.G) < 0.002f
        && Math.Abs(a.B - b.B) < 0.002f && Math.Abs(a.A - b.A) < 0.002f;

    /// <summary>★ v0.2.1258：这一格拆掉/换节点时把框色缓存一起清掉（由 `BossSlyPreview.Forget` 调）。</summary>
    internal static void ForgetFrameTint(ulong instanceId)
    {
        try { FrameTintCache.Remove(instanceId); } catch { /* 纯显示 */ }
    }

    private static void Log(string message)
    {
        try { Logger.Log(message); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// 把这一格的**卡面节点**设成半透明 / 还原。
    ///
    /// ⚠ 基数必须和 <see cref="BuildCardFace"/> 里那一套一致（亮牌 = 纯白；不打的牌 = 那层灰蓝），
    /// 否则「还原」时会把本来该压暗的牌刷成纯白。
    /// </summary>
    private static void ApplyCardFade(Control? cell, PlannedPlay? planned, Control row, bool wantFade)
    {
        try
        {
            if (cell == null || !GodotObject.IsInstanceValid(cell)) return;

            var cardNode = CardNodeOf(cell, row);
            if (cardNode == null) return;

            bool bright = planned != null && !planned.DimWhenShown;
            var baseColor = bright ? Colors.White : DimColor;
            cardNode.Modulate = wantFade
                ? new Color(baseColor.R, baseColor.G, baseColor.B, baseColor.A * CardFadeAlpha)
                : baseColor;
        }
        catch { /* 纯表现 */ }
    }

    /// <summary>
    /// ★★ v0.2.1254（用户）：给这一格的卡面**亮原版的框** —— 红框（这张牌当前无效）或金框
    /// （会触发额外效果）。由 <see cref="BossSlyPreview"/> 每帧调（它算「接下来会被本能反应丢掉的那张牌」）。
    ///
    /// 用的全是**原版零件**（没有自绘贴图）：
    ///   · 节点 = 卡面场景里的 `%Highlight`（`NCard.CardHighlight`，原版 <c>NCardHighlight : TextureRect</c>）；
    ///   · 颜色 = 原版常量 `NCardHighlight.red` / `NCardHighlight.gold`
    ///     （`NCard.ActivateRewardScreenGlow` 给稀有/罕见卡上色用的就是这两个）；
    ///   · 动画 = `AnimShow()` / `AnimHideInstantly()`（补间 shader 的 `width` 参数）。
    /// `kind`：0 = 无框、1 = 红框、2 = 金框（见 <see cref="BossSlyPreview"/>）。
    /// </summary>
    internal static bool SetCardFrame(Control cell, int kind)
    {
        try
        {
            if (cell == null || !GodotObject.IsInstanceValid(cell)) return false;
            MegaCrit.Sts2.Core.Nodes.Cards.NCard? cardNode = null;
            foreach (var child in cell.GetChildren())
            {
                if (child is MegaCrit.Sts2.Core.Nodes.Cards.NCard nc && GodotObject.IsInstanceValid(nc))
                {
                    cardNode = nc;
                    break;
                }
            }
            if (cardNode == null) return false;

            // ⚠★★ v0.2.1255（图 4「铭记死亡没有金框」的根因之一）：**必须先拿到 `%Highlight` 再记录状态**。
            //   `NCard.CardHighlight` 是 `NCard._Ready` 里 `GetNode("%Highlight")` 赋的 —— 池子里刚取出来、
            //   还没进树的那一帧它是 **null**。v0.2.1254 的写法是「先 `ShouldTouch` 记下状态、再取 highlight」，
            //   于是那一帧 `highlight == null` 直接 return，而状态**已经记成「亮金框」** ⇒
            //   此后每一帧 `ShouldTouch` 都说「没变」⇒ **框永远不亮**（除非那一格后来被重建）。
            var highlight = cardNode.CardHighlight;
            if (highlight == null || !GodotObject.IsInstanceValid(highlight)) return false;   // 不记状态，下一帧再试

            // ★★★ v0.2.1257（用户截图：**扫腿该红框、却完全没有框**）：
            //   **不再相信缓存说「已经亮了」** —— 每帧直接读原版 `NCardHighlight` 那个 shader 的
            //   `width` 参数（`AnimShow` 补间到 0.075、`AnimHideInstantly` 归零）。
            //   读不到（拿不到 ShaderMaterial）就按「已画好」算 ⇒ 退回 v0.2.1256 的行为（只比种类）。
            float width = FrameWidthOf(highlight);
            bool readable = width >= 0f;
            bool drawnNow = !readable || width >= 0.02f;
            ulong nodeId = cardNode.GetInstanceId();
            long frame = 0;
            try { frame = (long)Engine.GetFramesDrawn(); } catch { frame = 0; }

            if (kind == BossSlyPreview.FrameNone)
            {
                if (BossSlyPreview.ShouldHide(nodeId, drawnNow && readable))
                {
                    highlight.Visible = true;
                    highlight.AnimHideInstantly();
                }
                return false;
            }

            // ⚠★★ v0.2.1255（图 4 的根因之二，也是**主要**那一个）：
            //   框节点 `%Highlight` 是 `CardContainer`（= `NCard.Body`）的**子节点**，而「本回合不会打」
            //   的牌整张被 `cardNode.Modulate = (0.42, 0.42, 0.48, 0.85)` 压成暗灰 ⇒ 框的最终颜色是
            //   `父 modulate × 自己` —— 金框 (1, 0.784, 0) × 0.42 = (0.42, 0.33, 0)（暗褐），
            //   红框 (0.83, 0, 0.33) × 0.42 = (0.35, 0, 0.14)（暗紫红）⇒ **玩家根本看不出有框**。
            //   而「会被本能反应丢掉的那张」几乎总是「不打的牌」（铭记死亡/触不可及这类奇巧牌就是在
            //   虚意图里、`DimWhenShown = true` 被压暗的）⇒ 图 4 那张金框永远看不见。
            //   ⇒ 这里把框的颜色**按卡面的 modulate 反向补偿**（分量相除、钳到 1）
            //     ：0.42 的框被压回来就是满饱和的金/红，卡面本身仍然是暗的（不破坏「这张牌不打」的观感）。
            //
            // ★★★ v0.2.1256（用户：「压暗与标框互不影响…顺序上先决定压暗、再按最终 modulate 补偿框色」）：
            //   补偿**每帧都跟着当前 modulate 重算**，不再只在「框的种类变了」那一帧算一次。
            //   为什么必须：压暗（`cardNode.Modulate`）可能**晚于**框被设上 ——
            //   手牌栏重建/意图原地刷新（`ApplyCardFade`）/ 多 Boss 半透明（`CardFadeAlpha`）
            //   都会重写卡面 modulate；旧写法此时 `ShouldTouch` 说「框的种类没变」⇒ 直接 return
            //   ⇒ 框用的是**旧 modulate** 算出来的颜色，一被新 modulate 相乘又变回看不见（或反过来过曝）。
            //   ⇒ 现在的顺序固定为：①先由 `BossHandPanel`/`BuildCardFace`/`ApplyCardFade` 定压暗，
            //     ②再到本函数按**此刻**的 `cardNode.Modulate` 补偿框色（不会去改压暗）。
            // ★★★ v0.2.1258（用户：「而且还有点卡」+ 图 2「铭记死亡还是没金框」）：
            //
            // ① **补偿不再钳到 1**（`TintCeil = 4`）：
            //    v0.2.1255/1256 是 `clamp(want / carrier, 0, 1)` —— 金 (1, 0.784, 0) ÷ 0.42 = (2.38, 1.87, 0)
            //    被钳成 (1, 1, 0)，乘回 0.42 ⇒ (0.42, 0.42, 0)：**既不金、也发白**；
            //    更要命的是 **alpha**：0.98 ÷ 0.85 = 1.15 被钳成 1.0，乘回 0.85 ⇒
            //    原版 `card_ripple` shader 的 `brightness ≈ 0.85` ⇒ `smoothstep(0.925, 1.0, 0.84) = 0`
            //    ⇒ **框整条透明**（见 <see cref="DimColor"/> 的说明）。
            //    Godot 4 的 `modulate` 走**浮点**通道（不钳位），所以直接给 >1 的值：
            //    乘回父级 modulate 之后正好等于原版常量 gold / red（RGB 与 alpha 都对）。
            // ② **modulate 没变就不再算/不再写**（用户口径：「modulate 变了才算」）：
            //    `FrameTintCache` 按卡面节点实例 id 记住「上一次的 kind + 承载 modulate + 写下去的值」，
            //    三者都没变 ⇒ **连 `highlight.Modulate` 都不读**（那是原生调用）。
            var want = kind == BossSlyPreview.FrameGold
                ? MegaCrit.Sts2.Core.Nodes.Cards.NCardHighlight.gold
                : MegaCrit.Sts2.Core.Nodes.Cards.NCardHighlight.red;
            var carrier = cardNode.Modulate;
            bool tinted;
            if (FrameTintCache.TryGetValue(nodeId, out var tint)
                && tint.Kind == kind && SameColor(tint.Carrier, carrier))
            {
                tinted = true;          // 已经补过、而且承载颜色没变 ⇒ 一个字节不动
            }
            else
            {
                tinted = false;
                var target = new Color(
                    Math.Clamp(want.R / Math.Max(0.05f, carrier.R), 0f, TintCeil),
                    Math.Clamp(want.G / Math.Max(0.05f, carrier.G), 0f, TintCeil),
                    Math.Clamp(want.B / Math.Max(0.05f, carrier.B), 0f, TintCeil),
                    Math.Clamp(want.A / Math.Max(0.05f, carrier.A), 0f, TintCeil));
                try
                {
                    highlight.Modulate = target;
                    FrameTintCache[nodeId] = new FrameTint { Kind = kind, Carrier = carrier, Applied = target };
                    tinted = true;
                }
                catch { /* 补偿失败就按上一帧的颜色 */ }
            }
            if (tinted && _tintLogs++ < 24)
            {
                Log($"[CharBoss] 手牌标框（{(kind == BossSlyPreview.FrameGold ? "金框" : "红框")}）：" +
                    $"承载 modulate=({carrier.R:0.00},{carrier.G:0.00},{carrier.B:0.00},{carrier.A:0.00})" +
                    $" ⇒ 框色反向补偿为 {highlight.Modulate}（目标 {want}，**不钳到 1**，乘回后应等于原版常量）");
            }

            // ★★★ v0.2.1257：这里原来是 `if (!changed) return;` —— 缓存说「种类没变」就
            //   **在 AnimShow 之前 return**，于是「框其实已被归零」（`NCard.OnReturnedFromPool`
            //   的 `AnimHideInstantly` 等）这一格就永远没有框且没有任何日志。
            //   现在改成 `ShouldShow`：种类变了 **或**（此刻没画出来 且 不在补间宽限期内）都重放。
            bool show = BossSlyPreview.ShouldShow(nodeId, kind, drawnNow, frame);
            if (!show) return drawnNow;

            highlight.Visible = true;

            // ★ v0.2.1255：`AnimShow()` 依赖 `NCardHighlight._Ready` 缓存的 `_shaderMaterial`；
            //   万一那一帧还没跑（框不会亮），就**直接写 shader 参数**兜底 —— 两条路都保证框出现。
            bool shown = false;
            try { highlight.AnimShow(); shown = true; }
            catch { shown = false; }
            try
            {
                if (!shown && highlight.Material is ShaderMaterial mat)
                    mat.SetShaderParameter("width", 0.075f);
            }
            catch { /* 兜底也失败就算了：至少 Modulate 已经设好 */ }
            return true;      // 本帧已经请求显示 ⇒ 上游「本次实际画框的节点数」把它算上
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手牌标框失败（纯显示）: " + e.Message);
        }
        return false;
    }

    /// <summary>
    /// ★ v0.2.1257：读这一格 `%Highlight` 那个 shader 的 `width` 参数
    /// （原版 `NCardHighlight.AnimShow` 补间到 0.075、`AnimHideInstantly()` 写 0）。
    /// 返回 **&lt; 0 = 读不到**（不是 `ShaderMaterial` / `GetShaderParameter` 抛异常）。
    /// </summary>
    private static float FrameWidthOf(MegaCrit.Sts2.Core.Nodes.Cards.NCardHighlight highlight)
    {
        try
        {
            if (highlight.Material is ShaderMaterial mat)
            {
                var v = mat.GetShaderParameter("width");
                return v.AsSingle();
            }
        }
        catch { /* 读不到就走「按已画好算」的旧口径 */ }
        return -1f;
    }

    /// <summary>这一格里的卡面节点（优先 `NCard`；退到自绘占位那种第一块不是意图行的 Control）。</summary>
    private static Control? CardNodeOf(Control cell, Control row)
    {
        try
        {
            foreach (var child in cell.GetChildren())
            {
                if (child is MegaCrit.Sts2.Core.Nodes.Cards.NCard card && GodotObject.IsInstanceValid(card))
                    return card;
            }
            foreach (var child in cell.GetChildren())
            {
                if (child is Control c && GodotObject.IsInstanceValid(c) && !ReferenceEquals(c, row))
                    return c;
            }
        }
        catch { /* 纯表现 */ }
        return null;
    }

    /// <summary>
    /// 这只 Boss 本回合**一共展示了几张牌**（手牌栏里所有格子，**亮的暗的都算**）。
    ///
    /// ★ v0.2.1071（用户订正）：「不是亮着的牌数，是它一共展示的牌数，亮的暗的都算」
    /// ⇒ 就数手牌栏真正摆出来的那些卡：她的**整副手牌**（本回合要打的和不打的都在上面），
    ///   再加上「这一手会抽到的牌」那几张**预览暗卡**（华丽猎；已在手里的不重复数，
    ///   与 `BossHandUi.Refresh` 里剔重的那一套保持一致）。
    /// 拿不到手牌时退回 `Plan ∪ DisplayPlays`（至少不会比以前更死）。
    /// </summary>
    private static int ShownCardCount(CharBossMonster boss)
    {
        try
        {
            var hand = boss.Shadow?.PlayerCombatState?.Hand.Cards;
            if (hand == null) return Math.Max(SafeCount(boss.Plan), SafeCount(boss.DisplayPlays));

            int n = 0;
            var shown = new System.Collections.Generic.HashSet<MegaCrit.Sts2.Core.Models.CardModel>();
            foreach (var card in hand)
            {
                if (card == null) continue;
                shown.Add(card);
                n++;
            }

            // 预览暗卡（她这一手会抽到的牌）也算「展示出来的牌」
            try
            {
                foreach (var card in Core.GrandFinaleSilentBrain.PeekedCards(boss))
                {
                    if (card == null) continue;
                    if (shown.Add(card)) n++;
                }
            }
            catch { /* 纯显示 */ }

            return n;
        }
        catch
        {
            return Math.Max(SafeCount(boss.Plan), SafeCount(boss.DisplayPlays));
        }
    }

    private static int SafeCount(System.Collections.Generic.List<PlannedPlay>? list)
    {
        try { return list?.Count ?? 0; } catch { return 0; }
    }

    /// <summary>
    /// 每只 Boss **只在结论变化时**打一行诊断（用户报「似乎没实现」时，这行能直接说明卡在哪一步）。
    ///
    /// ★ v0.2.1070：原来是「每只 Boss 一辈子只打一次」—— 于是第一次那句 `牌数≤3` 把后面
    /// 真正生效的那次盖掉了（实机日志里 24 条全是早期的 `牌数≤3`，看不出后来到底糊没糊）。
    /// 现在按结论变化打：`≥3 只` 时每次从「不糊」跳到「糊」都会留一行。
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<CharBossMonster, string> _fadeLast = new();

    private static int _faceDiagLogs;
    private static int _fadeLogs;

    private static void DiagOnce(CharBossMonster boss, int bossCount, int cards, bool leftmost, string what)
    {
        try
        {
            string line = $"场上 {bossCount} 只、本回合展示 {cards} 张牌、最左={leftmost}）⇒ {what}";
            if (_fadeLast.TryGetValue(boss, out var prev) && string.Equals(prev, line, StringComparison.Ordinal))
                return;
            _fadeLast[boss] = line;
            if (_fadeLogs++ > 200) return;
            Logger.Log($"[CharBoss] 意图半透明：Boss={SafeName(boss)}（{line}");
        }
        catch { /* 纯诊断 */ }
    }

    private static string SafeName(CharBossMonster? boss)
    {
        try { return boss?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>场上**活着的**我们的 Boss 有几只（拿不到返回 0 ⇒ 不启用半透明）。</summary>
    private static int AliveBossCount(CharBossMonster boss)
    {
        try
        {
            var combat = boss.CombatState;
            if (combat == null) return 0;
            int n = 0;
            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is not CharBossMonster) continue;
                if (!c.IsAlive || c.IsDead) continue;
                n++;
            }
            return n;
        }
        catch { return 0; }
    }

    /// <summary>这只 Boss 是不是场上**最靠左**的那只（按生物节点的屏幕 X）。</summary>
    private static bool IsLeftmostBoss(CharBossMonster boss)
    {
        try
        {
            float? mine = ScreenX(boss.Creature);
            if (mine == null) return false;                    // 量不到 ⇒ 当成「不是最左」（保守：宁可半透明）

            var combat = boss.CombatState;
            if (combat == null) return true;
            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is not CharBossMonster other) continue;
                if (ReferenceEquals(other, boss)) continue;
                if (!c.IsAlive || c.IsDead) continue;
                float? x = ScreenX(c);
                if (x != null && x.Value < mine.Value - 1f) return false;
            }
            return true;
        }
        catch { return false; }
    }

    private static float? ScreenX(Creature? creature)
    {
        try
        {
            if (creature == null) return null;
            var node = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.GetCreatureNode(creature);
            if (node == null || !GodotObject.IsInstanceValid(node)) return null;
            return node.GlobalPosition.X;
        }
        catch { return null; }
    }

    /// <summary>这一回合的意图栏整体左移（用户 2026-11-07：彩虹机第 7/12 回合意图太多被屏幕边缘切掉）。</summary>
    private static void ApplyIntentShift(CharBossMonster boss, Control row)
    {
        try
        {
            int shift = Core.RainbowMimic.IntentShiftFor(boss);
            if (shift <= 0) return;
            row.Position = new Vector2(row.Position.X - shift, row.Position.Y);
        }
        catch { /* 忽略：挪不动就按原位显示 */ }
    }
    /// <summary>
    /// 「这张牌还会额外造成 N 点**无来源群体伤害**」的小标记（当前只有彩虹机第 8 回合那张「彩虹+」）。
    /// 画成红底小方块 + 数字，并带悬停说明；位置照旧在卡面下方那一行的末尾。
    /// </summary>
    private static void AddExtraAoeLabel(CharBossMonster boss, PlannedPlay planned, Control row)
    {
        int aoe = Core.RainbowMimic.ExtraAoeFor(boss, planned?.Card);
        if (aoe <= 0) return;
        var label = new Label
        {
            Text = aoe.ToString(),
            MouseFilter = Control.MouseFilterEnum.Stop,
            TooltipText = "无来源群体伤害（节拍器）：对所有敌人造成 " + aoe + " 点伤害，"
                        + "不吃力量/集中，也不会被「为你而死」吸收",
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(30f, 0f),        // 不给最小宽度的话会被压成 0 宽 ⇒ 看不见
        };
        label.AddThemeColorOverride("font_color", new Color(1f, 0.32f, 0.32f));
        label.AddThemeFontSizeOverride("font_size", 22);      // 默认字号太小，和意图图标不搭
        row.AddChild(label);
    }

    /// <summary>
    /// 三层「抉择储」：「**星位序列**」这一格下面画出「选它之后天际钻头会**多打**多少」，形如 <c>8×12</c>
    /// （用户 2026-11-10：「例如第一回合星位序列下面就显示 8*12」）。
    ///
    /// 用户 2026-11-10 第二轮口径：「**你用原版的，别自己瞎搞。只改一下不让薄荷尖塔记录就行了**」
    /// ⇒ 这里直接用原版 <c>MultiAttackIntent</c> 走同一个 <see cref="AddIntent"/>
    /// （和别的意图一模一样的节点/图标/字体），**不用自造的 Label**。
    ///
    /// 唯一「不让薄荷尖塔记录」的做法：它**不放进 `PlannedPlay.Intents`**
    /// ⇒ 也就不会被 <c>CharBossMonster.PublishVanillaIntents</c> 写进原版 `MoveState.Intents`，
    /// 而薄荷尖塔只读那里（见 <c>Core/MintySpireDamagePreviewCompat</c> 顶部注释）⇒ 不会重复统计。
    /// </summary>
    private static void AddDrillGainIntent(CharBossMonster boss, PlannedPlay? planned,
                                           List<Creature> targets, Control row)
    {
        if (planned == null || planned.DrillPerHit <= 0) return;
        int hits = Math.Max(0, planned.DrillGainHits);
        if (hits <= 0) return;

        AddIntent(boss, new MegaCrit.Sts2.Core.MonsterMoves.Intents.MultiAttackIntent(
                            planned.DrillPerHit, hits), targets, row);
    }

    /// <summary>
    /// **原地刷新**某一格的意图行（用户 2026-10-26：出牌时整排重建会闪、会卡）。
    /// 只销毁并重建这一格的「意图行」子节点，**卡面 NCard 节点保留不动** ⇒ 卡面不再闪。
    /// 任何异常都退化成「不动」（下次整排重建会补齐）。
    /// </summary>
    internal static void RefreshIntents(Control cell, CharBossMonster boss, PlannedPlay? planned)
    {
        try
        {
            if (cell == null || !GodotObject.IsInstanceValid(cell)) return;
            // ★ v0.2.1504：删**所有**旧意图行（不再只认第一个同名节点、也不再 break）
            RemoveIntentRows(cell);
            BuildIntentRow(cell, boss, planned);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 原地刷新意图失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 把这一格上**所有**旧的意图行摘掉（★ v0.2.1504）。
    ///
    /// 认法：`Name` 等于 `IntentsRowName` 或者**以它开头**（Godot 给重名子节点自动改名时会在后面加数字），
    /// 以及**任何 HBoxContainer** —— 这格里的 HBoxContainer 只有意图行一种。
    /// </summary>
    internal static void RemoveIntentRows(Control cell)
    {
        try
        {
            if (cell == null || !GodotObject.IsInstanceValid(cell)) return;
            var doomed = new List<Godot.Node>();
            foreach (var child in cell.GetChildren())
            {
                if (child is not Godot.Node node || !GodotObject.IsInstanceValid(node)) continue;
                string nm = string.Empty;
                try { nm = node.Name?.ToString() ?? string.Empty; } catch { nm = string.Empty; }
                bool ours = node is HBoxContainer
                            || nm == IntentsRowName
                            || nm.StartsWith(IntentsRowName, StringComparison.Ordinal);
                if (!ours) continue;
                doomed.Add(node);
            }
            foreach (var node in doomed)
            {
                cell.RemoveChild(node);
                node.QueueFree();
            }
            if (doomed.Count > 1 && _rowLogs.Add("RM/" + doomed.Count))
            {
                // 只在真的发现「不止一行」时记一行 —— 这就是那个 SL 之后图标叠在一起的现场
                Logger.Log($"[CharBoss] 手牌栏：清掉同一格上叠着的 {doomed.Count} 条旧意图行（重名节点被 Godot 改过名，以前删不掉）");
            }
        }
        catch { /* 纯 UI，失败就交给下次重建 */ }
    }

    private static void AddIntent(CharBossMonster boss, AbstractIntent intent, List<Creature> targets, Control row)
    {
        NIntent? node = null;
        try
        {
            node = NIntent.Create(0f);
            if (node != null)
            {
                // 必须先入树（_Ready 建好内部节点）再 UpdateIntent，否则空引用
                row.AddChild(node);
                node.UpdateIntent(intent, targets, boss.Creature);
                // 「牺牲」= 强化的蓝箭头翻转；「诱惑」= 策略的红箭头翻转（用户 2026-11-13）
                if (intent is SacrificeIntent || intent is TemptationIntent) FlipIconDown(node);
                return;
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] NIntent failed, falling back to label: " + e.Message);
            if (node != null && GodotObject.IsInstanceValid(node)) node.QueueFree();
        }

        try
        {
            var label = new Label
            {
                Text = IntentText(intent, boss, targets),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            label.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
            row.AddChild(label);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] intent label failed: " + e.Message);
        }
    }

    /// <summary>
    /// 「牺牲」意图的图标 = 强化那个蓝色向上箭头**上下翻转**（用户指定）。
    /// <c>NIntent</c> 的图标就是个 <c>Sprite2D</c> 字段，翻 <c>FlipV</c> 即可 ——
    /// 不动数字标签、不用自造美术。
    /// </summary>
    private static void FlipIconDown(NIntent node)
    {
        try
        {
            if (IntentSpriteField?.GetValue(node) is Sprite2D sprite)
            {
                sprite.FlipV = true;
                // 翻转后视觉重心可能和强化箭头对不齐 → 给一个可实机调的偏移
                float gap = BossUiTuning.SacrificeIconY;
                if (Math.Abs(gap) > 0.01f) sprite.Position = sprite.Position + new Vector2(0f, gap);
            }
            else Logger.Log("[CharBoss] 牺牲意图：拿不到 _intentSprite，图标未能翻转");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 牺牲意图图标翻转失败: " + e.Message);
        }
    }

    private static readonly System.Reflection.FieldInfo? IntentSpriteField =
        typeof(NIntent).GetField("_intentSprite",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>意图节点建不出来时的退路：用文字（「攻势 4」这种）表示。</summary>
    private static string IntentText(AbstractIntent intent, CharBossMonster boss, List<Creature> targets)
    {
        string label;
        try { label = intent.GetIntentLabel(targets, boss.Creature).GetFormattedText(); }
        catch { label = intent.IntentType.ToString(); }

        int damage = intent switch
        {
            SingleAttackIntent single => single.GetTotalDamage(targets, boss.Creature),
            MultiAttackIntent multi => multi.GetTotalDamage(targets, boss.Creature),
            _ => 0,
        };
        return damage > 0 ? $"{label} {damage}" : label;
    }
}
