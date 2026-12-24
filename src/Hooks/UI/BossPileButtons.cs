using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using CharacterBosses.Monsters;

namespace CharacterBosses.UI;

/// <summary>
/// 给**真牌堆 Boss**（目前只有华丽猎）用的「抽牌堆 / 弃牌堆」按钮（2026-12-03）。
///
/// 用户口径：「为她建立真正的抽牌堆手牌和弃牌堆（**能让玩家点开看**）」+ 后续补充
/// 「抽牌堆和弃牌堆**用原版的贴图**，不要自己创造」。
///
/// 做法（反编译实证）：
///   · 原版这两个按钮就是 `NDrawPileButton` / `NDiscardPileButton`（基类 `NCombatCardPile`），
///     场景里有 `Icon` 与 `CountContainer/Count` 两个子节点；
///   · `NCombatCardPile.Initialize(Player)` 只做一件事：`_pile = Pile.GetPile(player)` +
///     订阅牌堆增减事件 + 刷新计数 ⇒ **给它她的影子玩家，它就变成「她的抽牌堆按钮」**；
///   · 点击仍是基类的 `OnRelease` → `NCardPileScreen.ShowScreen(_pile, Hotkeys)`
///     —— 反编译实证这个入口收的是**牌堆本身**，所以点开看到的就是她的牌。
///
/// ⇒ 这里不再自己画按钮：从战斗 UI 里**借一个原版节点**拿到 `SceneFilePath`，
///   用同一个场景实例化一份、`Initialize(她的影子玩家)`，贴到她手牌栏下方 ⇒ 贴图 / 计数 / 点击全走原版。
///   只有拿不到原版场景时才退回自绘的文本框（斗蛐蛐隐藏 UI 之类）。
/// </summary>
internal static class BossPileButtons
{
    private const string WidgetName = "CharacterBossesPileButtons";

    private static readonly Dictionary<CharBossMonster, PileWidget> Widgets = new();

    /// <summary>
    /// 这一只是不是「**真牌堆 Boss**」——有**真的抽牌堆 / 弃牌堆**、能让玩家点开看。
    ///
    /// 现在两位：
    ///   · **华丽猎**（`SILENT_GRAND_FINALE`，v0.2.1087 重做成真牌堆 Boss）；
    ///   · **姆忍**（`NINJA_MU`）—— ★ v0.2.1563（用户 2026-12-23 截图：「姆忍的抽牌堆和弃牌堆怎么不见了？」）：
    ///     她本来就有真牌堆（42 张牌库、每回合从真抽牌堆抽 5 张、按优先级贪心出牌；
    ///     「挨打丢 1 抽 1」也是 `BossPiles.DrawWithHooks` + 真手牌），
    ///     只是这两个按钮以前**只给华丽猎接了** ⇒ 她那一场从来不显示。
    ///
    /// 剧本型 Boss（刀忍 / 手忍 / 嘉豪 等）的手牌是剧本 `BuildHand` 摆好的 ⇒ 没有真牌堆可点，不建这两个按钮。
    /// </summary>
    private static bool IsRealPileBoss(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            if (Core.GrandFinaleSilentBrain.Matches(boss)) return true;
            try { if (Core.LexMuNinjaMechanics.IsMu(boss)) return true; } catch { /* 忽略 */ }
            return false;
        }
        catch { return false; }
    }

    /// <summary>让她这一场的两个牌堆按钮跟着刷新（不存在就创建）。</summary>
    public static void Refresh(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (!IsRealPileBoss(boss)) return;
            if (boss.Shadow?.PlayerCombatState == null) return;
            if (boss.Creature == null || !boss.Creature.IsAlive) { Release(boss); return; }

            if (Widgets.TryGetValue(boss, out var existing) && GodotObject.IsInstanceValid(existing))
            {
                existing.Sync(boss);
                existing.TickFrame();
                return;
            }

            var parent = BossHudLayer.Resolve(out string why);
            if (parent == null) return;

            var widget = new PileWidget { Name = WidgetName, MouseFilter = Control.MouseFilterEnum.Ignore };
            parent.AddChild(widget);
            widget.Sync(boss);
            widget.TickFrame();          // 建好当场就把真实张数写进去（不等下一帧）
            Widgets[boss] = widget;
            Logger.Log($"[CharBoss] 牌堆按钮已创建（{why}）：点开可以看她的抽牌堆 / 弃牌堆");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 创建牌堆按钮失败（不影响战斗）: " + e.Message);
        }
    }

    /// <summary>
    /// **每帧驱动**（由 <c>BossFrameTickPatch</c> 直接调用）。
    ///
    /// ★ 2026-12-03（用户：「牌堆按钮的数字要实时刷新」）：根因是**我们自己 `new` 的 Godot 节点
    ///   收不到 `_Process`**（本项目老坑，见 <c>Core/TimeWarpFx</c> 顶部注释：实机量过
    ///   <c>has_method(_input)=False</c>）⇒ <see cref="PileWidget._Process"/> 一行都不会跑，
    ///   数字与位置只在 <see cref="PileWidget.Sync"/> 那一次算过（所以停在「抽牌堆 18 / 弃牌堆 0」）。
    ///   现在改成由项目里**已经在每帧跑**的那条 Harmony 驱动（<c>BossFrameTick</c>）来调这里
    ///   —— 命中缓存时只是「一次字典查找 + 两次张数比对」，开销可忽略。
    /// </summary>
    public static void TickFor(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (!IsRealPileBoss(boss)) return;                       // 只有真牌堆 Boss 才需要（华丽猎 / 姆忍）
            // 已经建好 ⇒ 只刷数字/位置；没建（面板比 PrepareTurn 晚就绪）⇒ 顺手补建（内部幂等）
            Refresh(boss);
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// **每帧**确认牌堆按钮还挂在「想要的父节点」下面，变了就搬过去。
    ///
    /// 用户 2026-12-05（「让华丽猎的牌堆按钮也能正常显示」）：SilentFX「子弹时间」把
    /// `NCombatUi.PlayContainer` 的 `Modulate.a` 推到 0（整层淡出，持续到本回合结束），
    /// 而 `IsVisibleInTree()` **不看 alpha** ⇒ 牌堆按钮以前只在**创建时**挑过一次父节点，
    /// 冻结期间整回合看不见。手牌栏/卡面意图已由 `BossHandUi.EnsureParentFresh` 处理，
    /// 这里是同一套逻辑的牌堆按钮版（由帧驱动每帧调一次，`Reparent` 保留全局坐标）。
    /// </summary>
    public static void EnsureParentFresh()
    {
        try
        {
            if (Widgets.Count == 0) return;
            var want = BossHudLayer.Resolve(out _);
            if (want == null || !GodotObject.IsInstanceValid(want)) return;
            foreach (var widget in Widgets.Values)
            {
                if (widget == null || !GodotObject.IsInstanceValid(widget)) continue;
                if (widget.GetParent() == want) continue;
                widget.Reparent(want);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 牌堆按钮父节点自检失败（纯显示）: " + e.Message);
        }
    }

    /// <summary>战斗结束 / 她离场时释放。</summary>
    public static void Release(CharBossMonster? boss)
    {
        if (boss == null) return;
        try
        {
            if (Widgets.TryGetValue(boss, out var widget))
            {
                Widgets.Remove(boss);
                if (widget != null && GodotObject.IsInstanceValid(widget)) widget.QueueFree();
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>整场清掉（换局 / 回主菜单 / ★ v0.2.1606：战斗结束）。</summary>
    public static void Clear()
    {
        try
        {
            int freed = 0;
            foreach (var widget in Widgets.Values)
            {
                if (widget != null && GodotObject.IsInstanceValid(widget)) { widget.QueueFree(); freed++; }
            }
            Widgets.Clear();
            if (freed > 0)
                Logger.Log($"[CharBoss] 牌堆按钮：清掉 {freed} 个（战斗结束/换局）⇒ 不会留在屏幕上");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 这一堆**是不是华丽猎的抽牌堆**（★ v0.2.1296，给 <see cref="Patches.SlyDrawPileOrderPatch"/> 用）。
    ///
    /// 判据 = 引用相等：`PileType.Draw.GetPile(player)` 拿到的就是 `player.PlayerCombatState.DrawPile`
    /// （反编译 `CardPile.Get` 第 221 行），而我们的原版按钮也是 `Initialize(她的影子玩家)` ⇒
    /// 点开她那一堆时 `NCardPileScreen.Pile` 与这里的对象是同一个。
    ///
    /// 为什么用 `Widgets`（而不是记一张牌堆表）：这个字典本来就是「这场战斗里她那两个按钮」的登记处，
    /// 换局/她离场时由 `Release`/`Clear` 一起清掉 ⇒ 不会留下悬空引用，也不用另做生命周期管理。
    /// </summary>
    internal static bool IsHerDrawPile(MegaCrit.Sts2.Core.Entities.Cards.CardPile? pile)
    {
        if (pile == null) return false;
        try
        {
            foreach (var boss in Widgets.Keys)
            {
                var pcs = boss?.Shadow?.PlayerCombatState;
                if (pcs == null) continue;
                if (ReferenceEquals(pcs.DrawPile, pile)) return true;
            }
        }
        catch { /* 认不出来就当不是 */ }
        return false;
    }
}

/// <summary>
/// 两个按钮 + 每帧跟着她的手牌栏刷新位置。
/// 优先用**原版场景**实例化（贴图 / 计数 / 点击都是原版的）；拿不到才自绘。
/// </summary>
public sealed partial class PileWidget : Control
{
    private Control? _draw;
    private Control? _discard;
    private CharBossMonster? _boss;
    private bool _vanilla;                       // 这一份是不是原版场景实例
    private int _lastDraw = -1;
    private int _lastDiscard = -1;

    public override void _Process(double delta) => TickFrame();

    /// <summary>
    /// 每帧真正要做的两件事：**刷数字 + 摆位置**。
    ///
    /// ⚠ 不要只写在 <see cref="_Process"/> 里：我们自己 `new` 的 Godot 节点收不到 `_Process`
    /// （本项目老坑，见 <c>Core/TimeWarpFx</c> 顶部注释）。真正的驱动是
    /// <see cref="BossPileButtons.TickFor"/>（由 <c>BossFrameTickPatch</c> 每帧调用）。
    /// </summary>
    public void TickFrame()
    {
        try
        {
            if (_boss == null) return;
            if (_boss.Creature == null || !_boss.Creature.IsAlive || _boss.Shadow?.PlayerCombatState == null)
            {
                QueueFree();
                return;
            }
            if (!_vanilla) UpdateCounts();       // 原版节点：数字由我们自己刷（见下）
            else UpdateVanillaCounts();
            UpdatePosition();
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>绑到某只 Boss（幂等；重复调只是换绑）。</summary>
    public void Sync(CharBossMonster boss)
    {
        _boss = boss;
        if (_draw == null || !GodotObject.IsInstanceValid(_draw) ||
            _discard == null || !GodotObject.IsInstanceValid(_discard))
        {
            ClearChildren();
            _vanilla = TryBuildVanilla(boss);
            if (_vanilla)
            {
                Logger.Log("[CharBoss] 牌堆按钮：用**原版场景**（NDrawPileButton / NDiscardPileButton）建好");
            }
            else
            {
                BuildFallback(boss);
                Logger.Log("[CharBoss] 牌堆按钮：拿不到原版场景 ⇒ 退回自绘文本框");
            }
        }
        UpdatePosition();
    }

    private void ClearChildren()
    {
        foreach (var child in GetChildren())
        {
            if (child is Node node && GodotObject.IsInstanceValid(node)) node.QueueFree();
        }
        _draw = null;
        _discard = null;
    }

    /// <summary>
    /// 用原版场景建两个按钮：从战斗 UI 里找一个现成的同类节点，拿它的 `SceneFilePath` 重新实例化，
    /// 然后 `Initialize(她的影子玩家)`。
    /// </summary>
    private bool TryBuildVanilla(CharBossMonster boss)
    {
        try
        {
            var shadow = boss.Shadow;
            if (shadow == null) return false;

            var root = NCombatRoom.Instance?.Ui;
            if (root == null) return false;

            var drawSample = FindSample(root, wantDraw: true, depth: 0);
            var discardSample = FindSample(root, wantDraw: false, depth: 0);
            if (drawSample == null || discardSample == null)
            {
                Logger.Log("[CharBoss] 牌堆按钮：战斗 UI 里找不到原版漂牌堆按钮节点");
                return false;
            }

            _draw = SpawnPileNode(drawSample, shadow, new Vector2(0, 0));
            _discard = SpawnPileNode(discardSample, shadow, new Vector2(126, 0));
            if (_draw == null || _discard == null) return false;
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 牌堆按钮：建原版节点失败（退回自绘）: " + e.Message);
            return false;
        }
    }

    /// <summary>用 <paramref name="sample"/> 的场景实例化一份，绑到 <paramref name="player"/> 的牌堆上。</summary>
    private Control? SpawnPileNode(NCombatCardPile sample, Player player, Vector2 at)
    {
        try
        {
            string scenePath = sample.SceneFilePath;
            if (string.IsNullOrEmpty(scenePath))
            {
                Logger.Log("[CharBoss] 牌堆按钮：原版节点没有 SceneFilePath");
                return null;
            }
            var scene = GD.Load<PackedScene>(scenePath);
            if (scene == null)
            {
                Logger.Log($"[CharBoss] 牌堆按钮：加载原版场景失败 {scenePath}");
                return null;
            }
            var node = scene.Instantiate() as NCombatCardPile;
            if (node == null)
            {
                Logger.Log($"[CharBoss] 牌堆按钮：场景不是 NCombatCardPile {scenePath}");
                return null;
            }

            node.Name = sample.Name + "ForBoss";
            node.MouseFilter = Control.MouseFilterEnum.Stop;
            // 原版 `AnimIn` 会把节点 tween 回 `_showPosition`（场景里的默认坐标）
            // ⇒ 先把这两个私有字段改成我们想要的位置，再进树。
            SetPrivateVector(node, "_showPosition", at);
            SetPrivateVector(node, "_hidePosition", at + new Vector2(-150, 100));
            node.Position = at;

            // ⚠ 顺序很重要：**先进树**（`_Ready` → `ConnectSignals` 才把 `_icon` / `_countLabel`
            //   取出来）→ 再 `Initialize(她)`，否则 `Initialize` 里 `_countLabel.SetTextAutoSize(...)`
            //   直接 NRE（v0.2.1064 实测：「实例化原版节点失败: Object reference not set」）。
            AddChild(node);
            node.Initialize(player);          // ← 关键：绑到她的影子玩家的牌堆
            return node;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 牌堆按钮：实例化原版节点失败: " + e.Message);
            return null;
        }
    }

    private static void SetPrivateVector(object target, string field, Vector2 value)
    {
        try
        {
            var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            f?.SetValue(target, value);
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>在战斗 UI 树里找第一个 `NDrawPileButton` / `NDiscardPileButton`（原版那两个按钮）。</summary>
    private static NCombatCardPile? FindSample(Node node, bool wantDraw, int depth)
    {
        if (node == null || depth > 24) return null;
        if (node is NDrawPileButton && wantDraw) return node as NCombatCardPile;
        if (node is NDiscardPileButton && !wantDraw) return node as NCombatCardPile;
        foreach (var child in node.GetChildren())
        {
            var found = FindSample(child, wantDraw, depth + 1);
            if (found != null) return found;
        }
        return null;
    }

    // ── 兜底：拿不到原版场景时自绘两个文本框 ─────────────────────────────

    private void BuildFallback(CharBossMonster boss)
    {
        _vanilla = false;
        _draw = MakeButton("抽牌堆 ?", () => OpenDrawOrDiscard(true));
        _discard = MakeButton("弃牌堆 ?", () => OpenDrawOrDiscard(false));
        _draw.Position = new Vector2(0, 0);
        _discard.Position = new Vector2(118, 0);
        AddChild(_draw);
        AddChild(_discard);
        UpdateCounts();
    }

    private Button MakeButton(string text, Action onPressed)
    {
        var button = new Button
        {
            Text = text,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(112, 34),
            TooltipText = "点击查看她的牌堆（华丽猎有真正的抽牌堆 / 弃牌堆）",
        };
        button.Pressed += () =>
        {
            try { onPressed(); }
            catch (Exception e) { Logger.Log("[CharBoss] 打开牌堆界面失败: " + e.Message); }
        };
        return button;
    }

    private void UpdateCounts()
    {
        try
        {
            var pcs = _boss?.Shadow?.PlayerCombatState;
            if (pcs == null) return;
            int draw = pcs.DrawPile.Cards.Count;
            int discard = pcs.DiscardPile.Cards.Count;
            bool changed = false;
            if (draw != _lastDraw)
            {
                _lastDraw = draw;
                if (_draw is Button b && GodotObject.IsInstanceValid(b)) b.Text = $"抽牌堆 {draw}";
                changed = true;
            }
            if (discard != _lastDiscard)
            {
                _lastDiscard = discard;
                if (_discard is Button b2 && GodotObject.IsInstanceValid(b2)) b2.Text = $"弃牌堆 {discard}";
                changed = true;
            }
            if (changed) LogCountChange(draw, discard);
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// 原版节点的数字**自己不会跟**：`Initialize(player)` 只是订阅了
    /// `DrawPile.CardAddFinished / CardRemoveFinished` 两个事件，而她的牌堆是我们**静默搬**的
    /// （`RemoveInternal` / `AddInternal` 不发事件）⇒ 数字永远停在初始化那一刻。
    /// ⇒ 每帧比对一次真实张数，变了就把数字写进原版的 `_countLabel`（顺便同步 `_currentCount`，
    ///   那一个是悬浮提示用的）。
    /// </summary>
    private void UpdateVanillaCounts()
    {
        try
        {
            var pcs = _boss?.Shadow?.PlayerCombatState;
            if (pcs == null) return;
            int draw = pcs.DrawPile.Cards.Count;
            int discard = pcs.DiscardPile.Cards.Count;
            bool changed = false;
            if (draw != _lastDraw) { _lastDraw = draw; SetVanillaCount(_draw, draw); changed = true; }
            if (discard != _lastDiscard) { _lastDiscard = discard; SetVanillaCount(_discard, discard); changed = true; }
            if (changed) LogCountChange(draw, discard);
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// 数字真的变了就留一行（**只记前 5 次**）—— 用户 2026-12-03 要求「在日志里能看出它是实时刷的」。
    /// 前 5 次之后静默：一场战斗里她的牌堆每回合都要动好几次，全打出来就是刷屏。
    /// </summary>
    private void LogCountChange(int draw, int discard)
    {
        if (_countLogs >= 5) return;
        _countLogs++;
        Logger.Log($"[CharBoss] 牌堆按钮：数字刷新 抽={draw} 弃={discard}" +
                   "（帧驱动写入；本场只记前 5 次）");
    }

    private int _countLogs;

    private static void SetVanillaCount(Control? node, int count)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;
        try
        {
            // ① 直接按原版 `ConnectSignals` 的路径取那个数字标签（`GetNode<MegaLabel>("CountContainer/Count")`），
            //    用**强类型**调用它的 `SetTextAutoSize`（走反射太容易静默失败，v0.2.1064 实测数字不动）。
            var label = node.GetNodeOrNull<MegaCrit.Sts2.addons.mega_text.MegaLabel>("CountContainer/Count")
                        ?? FindLabel(node);
            if (label != null)
            {
                label.SetTextAutoSize(count.ToString());
                _labelOk = true;
            }
            else if (_labelMiss++ < 3)
            {
                Logger.Log("[CharBoss] 牌堆按钮：原版节点的 CountContainer/Count 没找到（数字可能不更新）");
            }

            // ② `_currentCount`（悬浮提示里那个数）一起同步，避免 tooltip 和图标对不上
            FindFieldInHierarchy(node.GetType(), "_currentCount")?.SetValue(node, count);
        }
        catch (Exception e)
        {
            if (_labelMiss++ < 3) Logger.Log("[CharBoss] 牌堆按钮：写数字失败: " + e.Message);
        }
    }

    private static bool _labelOk;
    private static int _labelMiss;

    /// <summary>兜底：节点树里第一个 `MegaLabel`（原版的数字就是它）。</summary>
    private static MegaCrit.Sts2.addons.mega_text.MegaLabel? FindLabel(Node node, int depth = 0)
    {
        if (node == null || depth > 8) return null;
        if (node is MegaCrit.Sts2.addons.mega_text.MegaLabel label) return label;
        foreach (var child in node.GetChildren())
        {
            var found = FindLabel(child, depth + 1);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>私有字段在基类里（`NCombatCardPile`），必须沿继承链找。</summary>
    private static FieldInfo? FindFieldInHierarchy(Type? type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
        {
            var f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f != null) return f;
        }
        return null;
    }

    /// <summary>
    /// 摆位：**高度和原来相同**（贴在她手牌栏的正下方），水平方向**以猎人为中线左右对称**。
    ///   右 = 弃牌堆（`cx + gap`），左 = 抽牌堆（`cx - gap - 自己宽度`）。
    /// 用户口径：脚下太低了（跑到屏幕外/压住玩家手牌），高度要跟原来一样；两个不要挨太近。
    ///
    /// ★★ v0.2.1254（用户：她意图/手牌**张数变多**时，下面这两个牌堆按钮会**往左偏**）：
    ///   根因就是这个方法的 ② —— 以前的中线 `cx` 有三级回退，而**前两级在这只 Boss 身上都不成立**：
    ///     · 第一级 `NCombatRoom.GetCreatureNode(她的生物)` 拿到的 `NCreature` **Size 是 (0,0)**
    ///       （实机日志：`anchor=creature=(1440, 680)/(0, 0)`）⇒ `Size.X > 6f` 永远不成立，直接跳过；
    ///     · 第二级退回「手牌栏矩形的中心」`panel.GlobalPosition.X + panel.Size.X*0.5` —— 而这两项
    ///       **都随牌数变**：3 张时面板没被夹、中心 = 立绘中心 + 固定偏移（≈1497.7）；
    ///       12 张时面板宽 1228、右边界夹到 `maxX`（1920−1228−8−62=622）⇒ 中心变成 622+614=**1236**
    ///       —— 按钮整体左移 260 px，正好是用户看到的「越变越多越往左」。
    ///   现在中线只认**与牌数无关**的基准：她立绘包围盒中心（`BossHandAnchor.Resolve`，实时量可视化包围盒）
    ///   + 手牌栏的固定右移量（`BossHandPanel.AnchorCenterOffsetX` = PanelOffsetX × 卡宽，卡宽与张数无关）。
    ///   ⇒ 牌 3 张和 12 张算出来的 `cx` / 最终 `Position` **完全相同**（核对方式见 <see cref="LogPlacement"/>）。
    /// </summary>
    private void UpdatePosition()
    {
        try
        {
            var viewport = GetViewportRect().Size;

            // ① 高度：手牌栏正下方（原来的位置）。⚠ 面板可能整体缩小（`Scale`），要用**缩放后**的高度，
            //    否则牌多的时候两个按钮会掉到面板视觉底边下面去。
            float y = float.NaN;
            var panel = BossHandUi.PanelFor(_boss);
            if (panel != null && GodotObject.IsInstanceValid(panel))
            {
                float scale = panel.Scale.Y > 0.01f ? panel.Scale.Y : 1f;
                float h = Math.Max(0f, panel.Size.Y * scale);
                if (h < 40f) h = 327f;
                y = panel.GlobalPosition.Y + h + 6f;
            }
            if (float.IsNaN(y))
            {
                var (left, top, width, height) = BossHandAnchor.ResolveRect(_boss, viewport);
                if (width > 40) y = top + height + 6f;
            }

            // ② 水平中线：**只认她角色节点那条固定基准**（立绘包围盒中心 + 手牌栏固定右移量）。
            //    立绘中心来自 `Visuals.Bounds`（与牌数无关），拿不到时 Resolve 会退回屏幕中线 —— 仍是常数。
            float cx = float.NaN;
            var (anchorX, _, anchorDebug, _) = BossHandAnchor.Resolve(_boss, viewport);
            if (!float.IsNaN(anchorX))
            {
                cx = anchorX + (panel != null && GodotObject.IsInstanceValid(panel) ? panel.AnchorCenterOffsetX : 0f);
            }

            if (float.IsNaN(cx)) { Position = new Vector2(16, 96); return; }
            if (float.IsNaN(y)) y = 96f;
            LayoutAround(cx, y, viewport);
            LogPlacement(cx, y, anchorX, anchorDebug, viewport);
        }
        catch { Position = new Vector2(16, 96); }
    }

    /// <summary>
    /// 摆位核对日志（v0.2.1254）——**用来证明「牌 3 张和 12 张时按钮位置一致」**。
    ///
    /// 只要「张数」或「算出来的 cx」变了就打一行，最多 24 行：
    /// <code>
    /// [CharBoss] 牌堆按钮定位：手牌 12 张 ⇒ 基准 cx=1497.7（立绘中心 1464.4 + 固定偏移 33.3），
    ///           最终 pos=(1391.7, 462.8)（抽=… 尺寸 96）｜旧口径(手牌栏矩形中心)=1236.0
    /// </code>
    /// 核对方式：打出几张牌/换几手牌后看这几行，**`基准 cx` 与 `pos` 必须逐字相同**；
    /// 只有 `手牌 N 张` 和 `旧口径` 那两项会变（旧口径就是修掉之前导致左偏的数）。
    /// </summary>
    private void LogPlacement(float cx, float y, float anchorX, string anchorDebug, Vector2 viewport)
    {
        try
        {
            int cards = -1;
            try { cards = _boss?.Shadow?.PlayerCombatState?.Hand?.Cards?.Count ?? -1; } catch { /* 忽略 */ }
            bool changed = cards != _lastLoggedCards || Math.Abs(cx - _lastLoggedCx) > 0.5f;
            if (!changed) return;
            _lastLoggedCards = cards;
            _lastLoggedCx = cx;
            if (_placementLogs++ >= 24) return;

            // 「旧口径」= 修掉之前那条会随牌数漂移的算法（手牌栏矩形的中心），只用于对照。
            float old = float.NaN;
            var panel = BossHandUi.PanelFor(_boss);
            if (panel != null && GodotObject.IsInstanceValid(panel))
                old = panel.GlobalPosition.X + Math.Max(60f, panel.Size.X) * 0.5f;

            Logger.Log($"[CharBoss] 牌堆按钮定位：手牌 {cards} 张 ⇒ 基准 cx={cx:0.0}" +
                       $"（立绘中心 {anchorX:0.0} + 固定偏移 {cx - anchorX:0.0}，{anchorDebug}），" +
                       $"最终 pos=({Position.X:0.0}, {Position.Y:0.0})（视口 {viewport.X:0}x{viewport.Y:0}）" +
                       $"｜旧口径(手牌栏矩形中心)={(float.IsNaN(old) ? "n/a" : old.ToString("0.0"))}");
        }
        catch { /* 纯诊断 */ }
    }

    private int _lastLoggedCards = -2;
    private float _lastLoggedCx = float.NaN;
    private int _placementLogs;

    /// <summary>
    /// 以 <paramref name="cx"/> 为中线摆这两个按钮：**弃牌堆**在中线右侧 <c>HalfGap</c>，
    /// **抽牌堆**在左侧、而且比弃牌堆离中线**更远**（用户 2026-12-03：「抽牌堆应该再往左一些」，
    /// 弃牌堆的位置他认可不动）。两侧各用各的偏移量，见 <c>LeftGap</c>。
    /// </summary>
    private void LayoutAround(float cx, float y, Vector2 viewport)
    {
        float wDraw = _draw is { } d && GodotObject.IsInstanceValid(d) ? d.Size.X : 0f;
        if (wDraw < 40f) wDraw = 96f;

        const float HalfGap = 62f;               // 弃牌堆：中线到它的左边缘（用户：别挨太近）
        // ★ v0.2.1065（用户：「抽牌堆图标再往左挪一些」）：左边单独加 44px。
        //   两个图标因此不再「一边比另一边贴中线」，抽牌堆会明显退到猎人的左手边外侧。
        const float LeftExtra = 44f;
        const float LeftGap = HalfGap + LeftExtra;

        float leftX = cx - LeftGap - wDraw;      // 抽牌堆左边缘（= 本控件原点）
        float rightX = cx + HalfGap;             // 弃牌堆左边缘（相对本控件）

        if (_draw != null && GodotObject.IsInstanceValid(_draw)) _draw.Position = Vector2.Zero;
        if (_discard is { } disc && GodotObject.IsInstanceValid(disc))
            disc.Position = new Vector2(rightX - leftX, 0f);

        float maxX = Math.Max(8f, viewport.X - 220f);
        float maxY = Math.Max(8f, viewport.Y - 46f);
        Position = new Vector2(Math.Clamp(leftX, 8f, maxX), Math.Clamp(y, 8f, maxY));
    }

    private void OpenDrawOrDiscard(bool draw)
    {
        var pcs = _boss?.Shadow?.PlayerCombatState;
        if (pcs == null)
        {
            Logger.Log("[CharBoss] 打开牌堆界面：拿不到她的 PlayerCombatState");
            return;
        }
        var pile = draw ? pcs.DrawPile : pcs.DiscardPile;
        if (pile == null) return;

        var screen = NCardPileScreen.ShowScreen(pile, PileHotkeys(draw));
        Logger.Log($"[CharBoss] 已打开她的{(draw ? "抽牌堆" : "弃牌堆")}界面" +
                   $"（{pile.Cards.Count} 张，节点={(screen != null ? "ok" : "null")}）");
    }

    /// <summary>
    /// 关闭用的热键：原版按钮把 `MegaInput.viewDrawPile / viewDiscardPile` 传进去。
    /// 那两个常量在游戏程序集里，这里**反射取**（取不到就传空表 —— 界面上还有返回按钮）。
    /// </summary>
    private static string[] PileHotkeys(bool draw)
    {
        try
        {
            var type = typeof(NDrawPileButton).Assembly
                .GetType("MegaCrit.Sts2.Core.ControllerInput.MegaInput");
            var field = type?.GetField(draw ? "viewDrawPile" : "viewDiscardPile",
                BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is string hotkey && hotkey.Length > 0)
                return new[] { hotkey };
        }
        catch { /* 取不到就算了 */ }
        return Array.Empty<string>();
    }
}
