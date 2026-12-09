using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using CharacterBosses.Monsters;

namespace CharacterBosses.UI;

/// <summary>
/// **竞技场（斗兽场自动对局）里也显示「原版说明框」** —— 用户 2026-12-07 的原话：
/// 「玩家鼠标指向他们身上的特殊效果时，特殊效果描述框就会显示。你看可不可以把这个框常显并搬到合适的位置？」
/// 也就是：**不要自绘面板，要原版那个深色圆角框**，常显，摆在对应 Boss 旁边
/// （左边那只的框在它左边，右边那只的在右边）。
///
/// ==================== 为什么不能直接复用 BossSpecialTip ====================
/// <list type="number">
///   <item><see cref="BossSpecialTip"/> 是**单例**（一个 `_anchor` + 一个 `_tipSet`），
///     只适合「单人一只 Boss」；竞技场是两只 ⇒ 第二只会把第一只的框顶掉（`ReplaceExistingTip`）。</item>
///   <item>它固定 `HoverTipAlignment.Right`，而用户要求左 Boss 的框在**左边**。</item>
///   <item>它要求战斗 UI 可见（原版战斗 UI 是这个框的父层）；竞技场把 `NCombatRoom.Ui` 整层隐藏了。</item>
/// </list>
///
/// ==================== 做法 ====================
/// 仍然用原版 <see cref="NHoverTipSet"/>（字体/配色/边距/图标全是原版，我们一个像素都不画），只做三件事：
/// <list type="bullet">
///   <item>**每只 Boss 一份**：锚点 + 说明框按 `CombatId` 存进字典，互不干扰；</item>
///   <item>**按屏幕左右定方向**：Boss 生物中心在屏幕左半边 ⇒ `HoverTipAlignment.Left`（框往左长），
///     右半边 ⇒ `Right`；锚点贴在立绘包围盒的左/右缘外侧；</item>
///   <item>**父层兜底**：`NHoverTipSet.HoverTipsContainer` 取的是 `NGame.Instance.HoverTipsContainer`，
///     竞技场里它可能整层不可见 ⇒ 建框的那一瞬间把
///     <c>NHoverTipSet.ContainerForTests</c>（原版自己留的公共可写容器，见反编译 `P Godot.Node
///     ContainerForTests { get; set; }`）指到我们自己的 `BossHudLayer`，用完立刻还原。
///     这样框直接生成在**我们自己的可见层**里，不依赖战斗 UI 是否被斗兽场藏掉。</item>
/// </list>
///
/// ⚠ 反编译依据（111/113 一致，`MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet`）：
/// <code>
/// public static NHoverTipSet? CreateAndShow(Control owner, IEnumerable&lt;IHoverTip&gt; hoverTips, HoverTipAlignment alignment)
/// public void SetAlignment(Control node, HoverTipAlignment alignment)      // Left = 往左长
/// public void SetFollowOwner()                                            // _Process 里跟着 owner 走
/// public static void Remove(Control owner)
/// private static Node HoverTipsContainer =&gt; ContainerForTests ?? NGame.Instance.HoverTipsContainer;
/// </code>
/// </summary>
internal static class BossSpecialVanillaUi
{
    private sealed class State
    {
        public Control? Anchor;
        public NHoverTipSet? Tip;
        public string? PowerEntry;
        public bool LeftSide;
        /// <summary>已经因为「不可见」重建过几次（只用于日志降噪）。</summary>
        public int Rebuilds;

        /// <summary>
        /// 位置是否已「钉死」。★ v0.2.1151（用户 2026-12-09：「左边的怎么一直在抽动」）：
        /// 说明框是**常显提示**，不是跟随 HUD —— 每回合手牌张数变化时手牌栏宽度会变，
        /// 如果一直按手牌栏边缘重算，框就会跟着左右滑。所以**第一次量到真实手牌栏之后就把位置钉死**，
        /// 之后只写这个固定值（Boss 立绘的呼吸/攻击动画、手牌增减都不再影响它）。
        /// 重建成新框（`st.Tip = null`）时清掉，重新量一次。
        /// </summary>
        public bool Pinned;
        public Vector2 PinnedAt;

        /// <summary>上一帧量到的框高：用来等「高度不再变化」再钉死（第一帧量到的是布局前的偏小值）。</summary>
        public float LastH;
    }

    private static readonly Dictionary<ulong, State> _states = new();

    /// <summary>「暂时不可见」时的重试间隔（与 <see cref="BossSpecialTip"/> 同一口径）。</summary>
    private const long RetryIntervalMs = 400;
    private static readonly System.Diagnostics.Stopwatch _retryClock = System.Diagnostics.Stopwatch.StartNew();

    private static int _spawnLogs;
    private static int _failLogs;

    /// <summary>
    /// 给一只 Boss 摆一块原版说明框（幂等，4Hz 慢车道每帧调一次）。
    /// 返回 **true = 这块框由原版说明框负责**（调用方不要再画自绘面板）；
    /// false = 现在拿不到/建不出来，调用方可以退回自绘面板。
    /// </summary>
    public static bool Ensure(CharBossMonster boss)
    {
        try
        {
            if (boss?.Creature == null) return false;

            // 不在战斗屏（地图/设置/图例盖着）⇒ 一律收掉。判据复用 BossSpecialTip 那一套。
            if (!BossSpecialTip.CombatScreenActive()) { HideAll(); return true; }

            var powerType = boss.Def.SpecialPowerForAct(boss.ActIndex);
            if (powerType == null) { Hide(boss); return true; }        // 这一幕没有特殊效果

            var power = FindPower(boss, powerType);
            if (power == null) return true;      // Power 还没施加上 → 下次 4Hz 再试（别退回自绘面板，否则会闪）

            ulong key = KeyOf(boss);
            if (!_states.TryGetValue(key, out var st)) { st = new State(); _states[key] = st; }

            // 锚点：跟着 Boss 走。每帧重算位置（Boss 会被布局/站位补丁挪动）。
            if (st.Anchor == null || !GodotObject.IsInstanceValid(st.Anchor))
            {
                st.Anchor = MakeAnchor();
                if (st.Anchor == null) return false;
                st.Tip = null;
                st.Pinned = false;
            }
            st.LeftSide = Place(boss, st);

            // 已经有了且可见 ⇒ 只要内容对就行（内容变了重建）
            if (st.Tip != null && GodotObject.IsInstanceValid(st.Tip))
            {
                bool visible = false;
                try { visible = st.Tip.IsVisibleInTree(); } catch { }
                if (visible && string.Equals(st.PowerEntry, power.Id.Entry, StringComparison.Ordinal)) return true;

                // 不可见：原版把我们这块收掉了（或者父层被隐藏）⇒ 按间隔重建
                if (!visible)
                {
                    var since = _retryClock.ElapsedMilliseconds;
                    if (since < RetryIntervalMs) return true;
                    _retryClock.Restart();
                }
                try { NHoverTipSet.Remove(st.Anchor); } catch { /* 忽略 */ }
                try { if (GodotObject.IsInstanceValid(st.Tip)) st.Tip.QueueFree(); } catch { /* 忽略 */ }
                st.Tip = null;
                st.Pinned = false;      // 新框重新量一次位置（尺寸可能不同）
            }

            var tips = power.HoverTips?.ToList();
            if (tips == null || tips.Count == 0) return true;

            var alignment = st.LeftSide ? HoverTipAlignment.Left : HoverTipAlignment.Right;
            st.Tip = CreateInOurOwnLayer(st.Anchor, tips, alignment);
            if (st.Tip == null)
            {
                if (_failLogs++ < 6)
                    Logger.Log("[CharBoss] 竞技场说明框：原版 NHoverTipSet 建不出来 ⇒ 这一帧退回自绘面板");
                return false;
            }
            st.PowerEntry = power.Id.Entry;
            st.Rebuilds++;

            // 常显：不参与鼠标命中，也不该压在别的交互界面之上（框在我们自己的层里，
            // 层号 80 = 手牌栏那层；这里只用「同层内排最后」之外的兜底 —— 不抬 ZIndex）。
            try
            {
                st.Tip.MouseFilter = Control.MouseFilterEnum.Ignore;
                st.Tip.SetFollowOwner();
            }
            catch { /* 纯外观 */ }

            if (_spawnLogs++ < 12)
            {
                Logger.Log($"[CharBoss] 竞技场说明框：{boss.Id.Entry} 的特殊效果「{power.Id.Entry}」" +
                           $"已常显在{(st.LeftSide ? "左" : "右")}侧（{tips.Count} 条，" +
                           $"锚点={st.Anchor.Position} 框位={SafeGlobal(st.Tip)} 重建第 {st.Rebuilds} 次）");
            }
            return true;
        }
        catch (Exception e)
        {
            if (_failLogs++ < 6) Logger.Log("[CharBoss] 竞技场说明框失败: " + e);
            return false;
        }
    }

    /// <summary>这一场收掉（离开战斗 / 换场景）。</summary>
    public static void Hide(CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null) return;
            ulong key = KeyOf(boss);
            if (!_states.TryGetValue(key, out var st)) return;
            _states.Remove(key);
            Destroy(st);
        }
        catch { /* 纯外观 */ }
    }

    public static void HideAll()
    {
        foreach (var st in _states.Values) Destroy(st);
        _states.Clear();
    }

    private static void Destroy(State st)
    {
        try
        {
            if (st.Anchor != null && GodotObject.IsInstanceValid(st.Anchor))
            {
                try { NHoverTipSet.Remove(st.Anchor); } catch { /* 兜底在下面 */ }
                st.Anchor.QueueFree();
            }
        }
        catch { /* 忽略 */ }
        try
        {
            if (st.Tip != null && GodotObject.IsInstanceValid(st.Tip))
            {
                // ★ 和 BossSpecialTip.Hide 同一条教训：原版说明框挂在**全局**提示层上，
                //   只按锚点 Remove 有时收不掉（锚点已经随房间释放）⇒ 对框本身也动手。
                st.Tip.Visible = false;
                st.Tip.QueueFree();
            }
        }
        catch { /* 忽略 */ }
        st.Anchor = null;
        st.Tip = null;
    }

    /// <summary>
    /// 建一块原版说明框，**父层指到我们自己的可见层**。
    /// 关键在原版那个容器覆盖点：
    /// <c>private static Node HoverTipsContainer =&gt; ContainerForTests ?? NGame.Instance.HoverTipsContainer;</c>，
    /// 而 `ContainerForTests` 是 **internal** 的自動属性（反射拿它的后备字段）
    /// ⇒ 建之前指到我们的层，建完立刻还原（同一线程、中间不会插进别人的建框）。
    /// 万一反射失败（字段名变了）：先按原版层建，再检查父链可见性，不可见就 `Reparent` 到我们的层。
    /// </summary>
    private static NHoverTipSet? CreateInOurOwnLayer(Control anchor, List<IHoverTip> tips, HoverTipAlignment alignment)
    {
        var layer = BossHudLayer.Get();
        var field = ContainerField();
        object? previous = null;
        bool redirected = false;
        try
        {
            if (layer != null && field != null)
            {
                try
                {
                    previous = field.GetValue(null);
                    field.SetValue(null, layer);
                    redirected = true;
                }
                catch { redirected = false; }
            }

            var set = NHoverTipSet.CreateAndShow(anchor, tips, alignment);
            if (set == null) return null;

            // 兜底：没重定向成功、而且原版容器这条链不可见 ⇒ 把框挪到我们自己的层，重新对齐再跟随。
            if (!redirected && layer != null && !ParentChainVisible(set))
            {
                try
                {
                    set.Reparent(layer, keepGlobalTransform: false);
                    set.SetAlignment(anchor, alignment);
                    Logger.Log("[CharBoss] 竞技场说明框：原版容器不可见 ⇒ 已把说明框挪到自建 HUD 层");
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 竞技场说明框：挪到自建 HUD 层失败（" + e.Message + "），先按原样显示");
                }
            }
            return set;
        }
        finally
        {
            if (redirected)
            {
                try { field!.SetValue(null, previous); } catch { /* 忽略 */ }
            }
        }
    }

    /// <summary>`NHoverTipSet.ContainerForTests`（internal 自动属性）的后备字段，只找一次。</summary>
    private static System.Reflection.FieldInfo? _containerField;
    private static bool _containerFieldLookedUp;

    private static System.Reflection.FieldInfo? ContainerField()
    {
        if (_containerFieldLookedUp) return _containerField;
        _containerFieldLookedUp = true;
        try
        {
            const System.Reflection.BindingFlags F =
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public;
            _containerField = typeof(NHoverTipSet).GetField("<ContainerForTests>k__BackingField", F)
                              ?? typeof(NHoverTipSet).GetField("ContainerForTests", F);
            if (_containerField == null)
                Logger.Log("[CharBoss] 竞技场说明框：没找到 NHoverTipSet.ContainerForTests 的后备字段 ⇒ 走「先建再挪」的兜底");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 竞技场说明框：反射容器字段失败（" + e.Message + "）⇒ 走「先建再挪」的兜底");
        }
        return _containerField;
    }

    /// <summary>父链上每一层 `Visible` 是不是都开着（Godot 的 `IsVisibleInTree` 只对节点自己，这里要看整条链）。</summary>
    private static bool ParentChainVisible(Node node)
    {
        try
        {
            Node? cur = node;
            int guard = 0;
            while (cur != null && guard++ < 64)
            {
                if (cur is CanvasItem ci && !ci.Visible) return false;
                cur = cur.GetParent();
            }
            return true;
        }
        catch { return true; }
    }

    /// <summary>锚点挂**战斗房 UI 根节点**（变换为单位矩阵 ⇒ Position 就是屏幕坐标）。</summary>
    private static Control? MakeAnchor()
    {
        var ui = NCombatRoom.Instance?.Ui;
        if (ui == null) return null;
        var anchor = new Control
        {
            Name = "BossArenaSpecialAnchor",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Size = Vector2.One,
        };
        ui.AddChild(anchor);
        return anchor;
    }

    /// <summary>
    /// 摆位置并决定方向：Boss 生物中心在屏幕左半边 ⇒ 框往**左**长，否则往右。返回 true 表示「左」。
    ///
    /// ★★ v0.2.1150（用户 2026-12-09 第二轮反馈：「右边的正常了，左边的怎么一直在抽动」）：
    ///   上一版把「让开手牌栏」和「立绘位置」两个来源混在一起取 min/max
    ///   （`min(立绘左缘−14, 手牌栏左缘−14)`）—— 而立绘包围盒在**攻击/受击动画里每帧都在变**
    ///   ⇒ 左边那只算出来的 x 每帧跳一下，看起来就是「一直在抽动」。右边那只没这个问题，
    ///   因为它的 `max(...)` 恒等于手牌栏右缘（手牌栏一直铺到屏幕右边缘）。
    ///
    /// 所以现在的口径改成：**只要有手牌栏，就完全按手牌栏定位**（手牌栏的矩形在一次出牌里是稳定的）：
    ///   · 左边那只：x = 手牌栏左缘 − 间距（框的右缘贴着手牌栏左边）；
    ///   · 右边那只：x = 手牌栏右缘 + 间距（框的左缘贴着手牌栏右边）；
    ///   · y = 手牌栏底部 + 间距 —— 永远在卡面和意图行下面，怎么动画都不会压上去也不会抽动；
    ///   · 夹进屏幕后如果仍然压着手牌栏（外面确实没地方），也还是用「手牌栏下方」这一档。
    /// 只有**没有手牌栏**时才退回原来的「立绘右缘 + 框宽」摆法。
    ///
    /// 另外加了 **6px 死区**：目标位置和当前锚点差不到 6px 就不动，
    /// 免得手牌栏每次重建（宽度差 1~2px）也跟着抖。
    /// </summary>
    private static bool Place(CharBossMonster boss, State st)
    {
        bool left = false;
        try
        {
            var node = boss.Creature != null ? NCombatRoom.Instance?.GetCreatureNode(boss.Creature) : null;
            if (node == null || !GodotObject.IsInstanceValid(node) || st.Anchor == null) return st.LeftSide;

            // 已经钉死 ⇒ 直接写回固定位置（立绘动画/手牌增减都不再影响它，绝不会抽动）
            if (st.Pinned)
            {
                if (st.Anchor.Position.DistanceTo(st.PinnedAt) > 0.5f) st.Anchor.Position = st.PinnedAt;
                return st.LeftSide;
            }

            // 立绘包围盒（屏幕坐标）；取不到就用节点自己的位置/尺寸顶一下。
            var rect = new Rect2(node.GlobalPosition, node.Size);
            try
            {
                var bounds = node.Visuals?.Bounds;
                if (bounds != null && GodotObject.IsInstanceValid(bounds) && bounds.Size.X > 1f)
                    rect = bounds.GetGlobalRect();
            }
            catch { /* 用节点自身的矩形 */ }

            float viewportW = 1920f, viewportH = 1080f;
            try
            {
                var vp = st.Anchor.GetViewportRect().Size;
                if (vp.X > 100f) viewportW = vp.X;
                if (vp.Y > 100f) viewportH = vp.Y;
            }
            catch { /* 默认 */ }
            left = rect.Position.X + rect.Size.X * 0.5f < viewportW * 0.5f;

            // 这一只的手牌栏（含意图行）在屏幕上的矩形 —— 说明框优先按它定位。
            //
            // ⚠ v0.2.1155（用户 2026-12-09：「最左边的意图会被挡住」）：不能只用
            //   `panel.GetGlobalRect()` —— 那是**面板自己**那个 Control 的矩形，而卡面格子 / 意图行
            //   是**画在它外面的**（格子用绝对坐标摆放、会溢出面板）：实测面板报 x=587，
            //   而卡片实际从 x≈422 开始 ⇒ 框压住了最左边那张卡下面的意图行。
            //   改用「面板 + 它所有子孙 Control」的并集（深度限 5；只在首次定位时算一次）。
            Rect2? panelRect = null;
            try
            {
                var panel = BossHandUi.PanelFor(boss);
                if (panel != null && GodotObject.IsInstanceValid(panel))
                {
                    var r = VisualRect(panel, 5);
                    if (r.HasValue && r.Value.Size.X > 8f && r.Value.Size.Y > 8f) panelRect = r;
                }
            }
            catch { panelRect = null; }

            // 真实的框矩形（量不到就退回经验值：宽 360 = 原版 hoverTipWidth、高 340）
            var measuredRect = BoxRect(st);
            bool hasSize = measuredRect.HasValue;
            float boxW = hasSize ? measuredRect!.Value.Size.X : 360f;
            float boxH = hasSize ? measuredRect!.Value.Size.Y : 340f;
            const float gap = 14f;

            // ① 竖直位置仍按立绘高度 26%（和正常局的说明框同一口径，用户对这一档没意见）
            float y = rect.Position.Y + rect.Size.Y * 0.26f;
            BossUiTuning.Refresh();
            if (UsesLongSpecialText(boss)) y += BossUiTuning.BrewSpecialY;

            // ② 水平位置：**只用稳定的来源**（手牌栏矩形），不再和立绘取 min/max
            float x;
            if (panelRect.HasValue)
            {
                var pr = panelRect.Value;
                x = left ? pr.Position.X - gap : pr.End.X + gap;   // 框的右缘/左缘贴着手牌栏
                if (left)  x = Math.Max(x, boxW + 8f);             // 不许出屏（左缘 ≥ 8）
                else       x = Math.Min(x, viewportW - 8f - boxW); // 不许出屏（右缘 ≤ 屏宽−8）
                x = Math.Max(8f, Math.Min(x, viewportW - 8f));

                // ③ 夹完还压着手牌栏（外面真没地方）⇒ 整块放到手牌栏下方
                var boxRect = left
                    ? new Rect2(new Vector2(x - boxW, y), new Vector2(boxW, boxH))
                    : new Rect2(new Vector2(x, y), new Vector2(boxW, boxH));
                if (boxRect.Intersects(pr))
                {
                    y = pr.End.Y + gap;
                    if (y + boxH > viewportH - 8f) y = Math.Max(8f, viewportH - 8f - boxH);
                }
            }
            else
            {
                // 还没有手牌栏：按立绘摆（右边的框往右多让一个框宽，别压住 Boss）
                x = left ? rect.Position.X - gap : rect.End.X + gap + boxW;
                x = Math.Max(8f, Math.Min(x, viewportW - 8f - boxW));
            }

            // ④ ★ v0.2.1152（用户 2026-12-09：「左边的框把观者的格挡值挡住了」）：
            //   说明框不许压住 Boss 的**血量/格挡数字**。那两个数字不在生物节点原点，
            //   而在它下面一层（实测路径 `HealthBar/HealthBar/HpBarContainer/HpLabel` 与
            //   `…/BlockContainer/BlockLabel`，y≈715~791）⇒ 直接取这两个 label 的屏幕矩形。
            //   压住了就把框整体上移到它们上方；框高用 max(量到的, 340) 保守估计
            //   （第一帧量到的是布局前的偏小值）。
            //   ⚠ 只有**横向真的重叠**（≥24px）才算压住：右边那只的框贴在屏幕右缘，
            //     和血量数字只擦到 2px，不该因此把它整个抬上去。
            Rect2? vital = VitalRect(node);
            float estH = Math.Max(boxH, 340f);   // 量不到时按 340 保守估计
            if (vital.HasValue)
            {
                var v = vital.Value;
                float overlapW = Math.Min(x + (left ? 0f : boxW), v.End.X) - Math.Max(x - (left ? boxW : 0f), v.Position.X);
                bool hit = overlapW >= 24f;
                if (hit && y + estH > v.Position.Y - 8f)
                {
                    float ny = Math.Max(8f, v.Position.Y - 8f - estH);
                    if (_placeLogs < 12)
                    {
                        _placeLogs++;
                        Logger.Log($"[CharBoss] 竞技场说明框：{boss.Id.Entry} 的框底会压住血量/格挡" +
                                   $"（框高按 {estH:0}、数字矩形 y {v.Position.Y:0}~{v.End.Y:0}、" +
                                   $"横向重叠 {overlapW:0}px）⇒ 上移到 y={ny:0}");
                    }
                    y = ny;
                }
            }

            // 6px 死区：手牌栏重建时宽度差几像素、立绘呼吸动画的亚像素抖动都不会让框来回挪
            var cur = st.Anchor.Position;
            if (Math.Abs(cur.X - x) < 6f) x = cur.X;
            if (Math.Abs(cur.Y - y) < 6f) y = cur.Y;
            st.Anchor.Position = new Vector2(x, y);

            // 量到真实手牌栏、框已建出来、**而且框高已经稳定**（连续两次量到同一个值）之后才钉死位置。
            // 第一帧量到的框高是布局前的偏小值，用它算「别压住血量条」会算错 ⇒ 多等一拍（4Hz 的下一拍）。
            bool heightStable = hasSize && boxH > 100f && Math.Abs(boxH - st.LastH) < 1f;
            st.LastH = boxH;
            if (panelRect.HasValue && st.Tip != null && GodotObject.IsInstanceValid(st.Tip) && heightStable)
            {
                st.Pinned = true;
                st.PinnedAt = new Vector2(x, y);
            }

            if (_placeLogs < 6)
            {
                _placeLogs++;
                Logger.Log($"[CharBoss] 竞技场说明框定位：{boss.Id.Entry} ⇒ {(left ? "左" : "右")}侧 " +
                           $"锚点=({x:0},{y:0}) 框宽={boxW:0} 框高={boxH:0}" +
                           (panelRect.HasValue
                               ? $"（手牌栏 x {panelRect.Value.Position.X:0}~{panelRect.Value.End.X:0}，" +
                                 $"底 {panelRect.Value.End.Y:0}）"
                               : "（没有手牌栏，按立绘摆）"));
            }
        }
        catch (Exception e)
        {
            if (_failLogs++ < 6) Logger.Log("[CharBoss] 竞技场说明框定位失败: " + e.Message);
        }
        return left;
    }

    private static int _placeLogs;

    /// <summary>
    /// Boss 血量/格挡数字所在的屏幕矩形（两者的并集）。路径是实测出来的
    /// （`scene_tree_combat.txt`：`<NCreature>/HealthBar/HealthBar/HpBarContainer/HpLabel`
    /// 与 `…/BlockContainer/BlockLabel`）。量不到就返回 null（那就跳过这道限制）。
    /// </summary>
    private static Rect2? VitalRect(Node creatureNode)
    {
        try
        {
            Rect2? acc = null;
            foreach (string path in new[] { "HealthBar/HealthBar/HpBarContainer/HpLabel",
                                            "HealthBar/HealthBar/BlockContainer/BlockLabel" })
            {
                var label = creatureNode.GetNodeOrNull<Control>(path);
                if (label == null || !GodotObject.IsInstanceValid(label)) continue;
                var r = label.GetGlobalRect();
                if (r.Size.X < 2f || r.Size.Y < 2f) continue;
                acc = acc.HasValue ? Union(acc.Value, r) : r;
            }
            return acc;
        }
        catch { return null; }
    }

    private static Rect2 Union(Rect2 a, Rect2 b)
    {
        float x1 = Math.Min(a.Position.X, b.Position.X);
        float y1 = Math.Min(a.Position.Y, b.Position.Y);
        float x2 = Math.Max(a.End.X, b.End.X);
        float y2 = Math.Max(a.End.Y, b.End.Y);
        return new Rect2(new Vector2(x1, y1), new Vector2(x2 - x1, y2 - y1));
    }

    /// <summary>
    /// **界面上真正占位的矩形**：节点自己 + 它所有子孙 `Control` 的屏幕矩形并集
    /// （跳过 `Visible=false` 的子孙）。
    ///
    /// 为什么需要它：我们手牌栏的卡面格子/意图行是**用绝对坐标摆放、并溢出面板本身**的
    /// （面板那个 Control 的 `Size` 不含它们），只取面板自己的矩形会让说明框压住最左边的意图行。
    /// `depth` 限 5 层足够（面板 → 格子 → 卡面/意图行 → 意图图标）。
    /// </summary>
    private static Rect2? VisualRect(Control root, int depth)
    {
        try
        {
            Rect2? acc = null;
            var own = root.GetGlobalRect();
            if (own.Size.X > 1f && own.Size.Y > 1f) acc = own;
            if (depth > 0)
            {
                foreach (var child in root.GetChildren())
                {
                    if (child is not Control c || !GodotObject.IsInstanceValid(c)) continue;
                    if (!c.Visible) continue;
                    var sub = VisualRect(c, depth - 1);
                    if (sub.HasValue) acc = acc.HasValue ? Union(acc.Value, sub.Value) : sub;
                }
            }
            return acc;
        }
        catch { return null; }
    }

    /// <summary>说明框宽度（量不到就用原版常量 <c>NHoverTipSet.hoverTipWidth = 360</c>）。</summary>
    private static float BoxWidth(State st)
    {
        var r = BoxRect(st);
        return r.HasValue ? r.Value.Size.X : 360f;
    }

    /// <summary>说明框高度（量不到就给个经验值）。</summary>
    private static float BoxHeight(State st)
    {
        var r = BoxRect(st);
        return r.HasValue ? r.Value.Size.Y : 220f;
    }

    /// <summary>
    /// **说明框真正的屏幕矩形**。
    ///
    /// ⚠ v0.2.1153 实测：`NHoverTipSet` 本体（那个 Control）的 `Size` 一直是 0
    /// —— 真正有大小的是它内部的两个容器（`textHoverTipContainer` / `cardHoverTipContainer`，
    /// 反编译里就是这两个 StringName）。所以以前量到的「框高 220」是兜底值，
    /// 而节制那种长文案真实高度 ≈ 485 ⇒ 「别压住血量/格挡」那道限制算少了一半。
    /// </summary>
    private static Rect2? BoxRect(State st)
    {
        try
        {
            var tip = st.Tip;
            if (tip == null || !GodotObject.IsInstanceValid(tip)) return null;
            Rect2? acc = null;
            foreach (string name in new[] { "textHoverTipContainer", "cardHoverTipContainer" })
            {
                var c = tip.GetNodeOrNull<Control>(name);
                if (c == null || !GodotObject.IsInstanceValid(c)) continue;
                var r = c.GetGlobalRect();
                if (r.Size.X < 2f || r.Size.Y < 2f) continue;
                acc = acc.HasValue ? Union(acc.Value, r) : r;
            }
            return acc;
        }
        catch { return null; }
    }

    /// <summary>说明特别长、需要整块上移的那几只（口径同 <see cref="BossSpecialTip"/>）。</summary>
    private static bool UsesLongSpecialText(CharBossMonster boss)
    {
        try
        {
            var power = boss.Def.SpecialPowerForAct(boss.ActIndex);
            return power == typeof(Powers.BrewModPower)
                || power == typeof(Powers.BossDevotionPower)
                || power == typeof(Powers.WatcherFastingPower);
        }
        catch { return false; }
    }

    private static PowerModel? FindPower(CharBossMonster boss, Type powerType)
    {
        var powers = boss.Creature?.Powers;
        if (powers == null) return null;
        for (int i = 0; i < powers.Count; i++)
        {
            var power = powers[i];
            if (power != null && powerType.IsInstanceOfType(power)) return power;
        }
        return null;
    }

    private static ulong KeyOf(CharBossMonster boss)
    {
        try { return boss.Creature?.CombatId ?? 0; } catch { return 0; }
    }

    private static string SafeGlobal(NHoverTipSet? tip)
    {
        try { return tip == null ? "-" : tip.GlobalPosition.ToString(); } catch { return "-"; }
    }
}
