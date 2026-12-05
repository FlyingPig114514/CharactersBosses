using Godot;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CharacterBosses.UI;

/// <summary>
/// 自建 HUD 层（屏幕坐标）+ 战斗内 UI 父节点的统一选择逻辑。
///
/// 以前只在「拿不到战斗房 UI」时才用它；现在多了一个必须用的场合：
/// **斗蛐蛐（CricketFightMod）会把整个 CombatUi 隐藏**（2026-11-08 实测 `CombatUi.Visible=false`），
/// 挂在它下面的手牌栏 / 特殊效果锚点全部 `IsVisibleInTree()=false`，表现为
/// 「Boss 头顶不显示卡牌、遗物不渲染」以及 tooltip 每 400ms 重建一次的闪烁。
/// 所以手牌栏、特殊效果锚点、卡牌展示都改成**按可见性**挑父节点，不可见时统一退回这一层。
/// </summary>
internal static class BossHudLayer
{
    private const int Layer = 80;

    private static CanvasLayer? _layer;

    /// <summary>
    /// 挑战斗内 UI 的父节点：
    /// 战斗房 UI 可见 → 挂它（原版弹窗/提示能盖住我们）；不可见（斗蛐蛐）→ 自建 HUD 层。
    /// </summary>
    public static Node? Resolve(out string why)
    {
        var ui = NCombatRoom.Instance?.Ui;
        var play = ui?.GetNodeOrNull<Control>("%PlayContainer");

        // ★ v0.2.1099（用户 2026-12-05）：SilentFX「子弹时间」把 PlayContainer 的
        //   Modulate.a 推到 0（整层淡出，持续到本回合结束），而 IsVisibleInTree() **不看 alpha**
        //   ⇒ 以前会继续挂在它下面，整回合看不见手牌栏与意图。淡出时退回 CombatUi 根节点。
        bool playUsable = play != null && play.IsInsideTree() && play.IsVisibleInTree() && !FadedOut(play);
        if (playUsable)
        {
            NoteFade(false, 1f);
            why = "战斗房 UI 层";
            return play;
        }
        if (play != null && play.IsInsideTree() && play.IsVisibleInTree())
        {
            NoteFade(true, EffectiveAlpha(play));
            why = $"战斗房 UI 根节点（PlayContainer 被淡出 a={EffectiveAlpha(play):F2}）";
            // 整层淡出时退回根节点：根节点自己是好的，且新挂上去的子节点排在同级最后 ⇒ 画在 PlayContainer 之上。
            if (ui != null && ui.IsInsideTree() && ui.IsVisibleInTree() && !FadedOut(ui)) return ui;
        }
        if (ui != null && ui.IsInsideTree() && ui.IsVisibleInTree() && !FadedOut(ui))
        {
            why = "战斗房 UI 根节点（PlayContainer 不可见）";
            return ui;
        }

        var layer = Get();
        why = ui == null ? "自建 HUD 层：没有战斗房" : "自建 HUD 层：战斗 UI 被隐藏（斗蛐蛐 / 整层淡出）";
        return layer;
    }

    /// <summary>上一次是不是「被淡出」的状态，用来只在切换时打一行日志。</summary>
    private static bool? _lastFaded;

    private static void NoteFade(bool faded, float alpha)
    {
        if (_lastFaded == faded) return;
        _lastFaded = faded;
        Logger.Log(faded
            ? $"[CharBoss] hand ui：PlayContainer 被整层淡出（Modulate.a={alpha:F2}，子弹时间这类特效）" +
              " ⇒ 手牌栏/意图临时改挂 CombatUi 根节点，特效结束自动挂回去"
            : "[CharBoss] hand ui：PlayContainer 恢复可见 ⇒ 手牌栏/意图挂回战斗房 UI 层");
    }

    /// <summary>
    /// 这个 <see cref="CanvasItem"/> 现在是不是**被整层淡出**了（`Modulate` 沿父链相乘后 ≈ 0）。
    ///
    /// Godot 的 `IsVisibleInTree()` 只看 `Visible`、**不看 alpha**；而 SilentFX（刃雨毒潮）的
    /// 「子弹时间」正是把它眼里的「出牌区」= `NCombatUi.PlayContainer` 的 `Modulate` 的 **a 推到 0**
    ///（反编译 `SilentFX.Cards.TimeFreeze`：`_playArea.Modulate = new Color(r, g, b, 0f)`，
    /// 冻结持续到**本回合结束**才还原），于是挂在 PlayContainer 下面的手牌栏、卡面意图、
    /// 牌堆按钮整回合都看不见（用户 2026-12-05 的截图 + F9 场景树导出确认：
    /// `CombatUi/PlayContainer/.../<BossHandPanel>` 路径完整但父节点 alpha 为 0）。
    /// </summary>
    public static bool FadedOut(CanvasItem? item)
    {
        try { return EffectiveAlpha(item) < 0.02f; }
        catch { return false; }
    }

    /// <summary>把父链上的 <c>Modulate.A</c> 一路乘下来（Godot 的 modulate 是往下相乘的）。</summary>
    public static float EffectiveAlpha(CanvasItem? item)
    {
        try
        {
            if (item == null || !GodotObject.IsInstanceValid(item)) return 0f;
            float a = 1f;
            Node? node = item;
            int guard = 0;
            while (node is CanvasItem ci && guard++ < 64)
            {
                a *= Mathf.Max(0f, ci.Modulate.A);
                if (a < 0.02f) return 0f;
                node = ci.GetParent();
            }
            return a;
        }
        catch { return 1f; }
    }

    /// <summary>拿到（必要时创建）共用 HUD 层；没有 SceneTree 时返回 null。</summary>
    public static CanvasLayer? Get()
    {
        if (Engine.GetMainLoop() is not SceneTree tree) return null;

        if (_layer != null && GodotObject.IsInstanceValid(_layer)) return _layer;

        _layer = new CanvasLayer { Name = "CharacterBossesHud", Layer = Layer };
        tree.Root.AddChild(_layer);
        Logger.Log("[CharBoss] 已创建自建 HUD 层 CharacterBossesHud（战斗 UI 不可见时使用）");
        return _layer;
    }

    /// <summary>
    /// 原版战斗 UI 这一帧是不是正常显示（= 正常局）。
    /// `%PlayContainer` 或整层 CombatUi 被隐藏（斗蛐蛐）时返回 false。
    /// </summary>
    public static bool CombatUiVisible()
    {
        try
        {
            var ui = NCombatRoom.Instance?.Ui;
            if (ui == null) return false;
            var play = ui.GetNodeOrNull<Control>("%PlayContainer");
            if (play != null && play.IsInsideTree() && play.IsVisibleInTree()) return true;
            return ui.IsInsideTree() && ui.IsVisibleInTree();
        }
        catch { return false; }
    }

    /// <summary>战斗结束/界面收尾时释放。</summary>
    public static void Release()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        _layer = null;
    }
}
