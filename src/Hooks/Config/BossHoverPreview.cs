using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Localization;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Config;

/// <summary>
/// 设置界面里「**鼠标停在 Boss 名字上**」的悬停预览（★ v0.2.1547，按用户 2026-12-22 的反馈重做）。
///
/// 用户口径：
/// > 「把设置中玩家把鼠标放到 boss 名字上时显示的**改成这个 boss 的意图状态机 + 特殊效果描述**
/// >   （**保证这两个不会重叠**），而不再是能力面板。」
/// > 「这不对啊，意图图标都没了，并且这个框很大而且也不是原版的。你不能搞成和游戏内看到的那个是一样的吗
/// >   （**当然要保证不装意图状态机也能正常显示**）（没准可以借鉴一下实现方法？）」
///
/// 所以这一版：
///   ① **自己画**意图状态机（借鉴「意图状态机」模组 `NIntentGraphCanvas` 的画法：80px 一格、
///      图标 72px 画在格子里、数字压在左下角、黄色折线箭头、回合标签是 15 号字）——
///      **不依赖**那个模组（没装也照画）；数据来自 <see cref="IntentGraphCompat.BuildPreviewGraphData"/>，
///      和战斗里那张图走同一条口径（同一个 `Aggregate` + 同一套排版 / 箭头几何）。
///   ② 外框用**原版说明框**（`res://scenes/ui/hover_tip.tscn` 的 `%Bg` / 它自己的 Theme）的样式，
///      并且**按内容大小**摆（以前那版是一个 1900×1000 的大黑框，用户说「框很大而且也不是原版的」）。
///   ③ 上下两块是 `VBoxContainer` 里的**两个兄弟节点** ⇒ 结构上不可能重叠。
///
/// 预览用的是「不在战斗里的 Boss」：档位类的**空壳实例**（`GetUninitializedObject`，
/// 见 <see cref="PreviewBoss"/>；直接 `new` 会撞 `ModelDb` 的 `DuplicateModelException`）
/// + 幕数 / 进阶两个覆盖（<see cref="CharBossMonster.PreviewActOverride"/> /
/// <see cref="CharBossMonster.PreviewAscensionOverride"/>）。
/// </summary>
internal static class BossHoverPreview
{
    private const string PanelName = "BossHoverPreviewPanel";
    private const string VanillaTipScene = "res://scenes/ui/hover_tip.tscn";

    /// <summary>一格 = 80px（原版 `NIntentGraph.GridSize`）。</summary>
    private const float Cell = 80f;

    private static Control? _panel;
    private static string _shown = string.Empty;

    /// <summary>
    /// ★★ v0.2.1548：**预览难度**（A1 最上面那一行框控制的，只影响这里的建图，不写配置、不影响真实游戏）。
    /// `DisplayAscension`：0 = 普通 / 8 = 强韧敌人 / 9 = 致命敌人 / 10 = 恐惧里的那一档；
    /// `DisplayDread`：恐惧模式（恐惧把进阶 8 / 9 的内容都包含）。
    /// </summary>
    internal static int DisplayAscension;
    internal static bool DisplayDread;

    // ── 缓存 ────────────────────────────────────────────────────────────────
    private static readonly Dictionary<string, CharBossMonster?> _bossCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, IntentGraphCompat.PvGraph?> _graphCache = new(StringComparer.Ordinal);
    private static int _failLogs;
    private static int _fitLogs;

    /// <summary>
    /// 鼠标停在 <paramref name="anchor"/>（Boss 名字）上时调用。
    /// 返回 true = 我们自己的预览已经显示；false = 显示不出来（调用方退回原版说明框）。
    /// </summary>
    internal static bool Show(Control anchor, string key, int act)
    {
        try
        {
            if (string.IsNullOrEmpty(key)) return false;
            var overlay = BossConfigUi.OverlayNode;
            if (overlay == null) return false;

            string tag = key + "@" + act;
            if (_panel != null && GodotObject.IsInstanceValid(_panel)
                && _panel.GetParent() == overlay && string.Equals(_shown, tag, StringComparison.Ordinal))
            {
                _panel.Visible = true;
                Return();
                return true;
            }

            Hide();

            var graph = PreviewGraph(key, act);
            string special = SpecialText(key, act);
            if (graph == null && string.IsNullOrWhiteSpace(special)) return false;

            var built = Build(key, act, overlay, graph, special);
            if (built == null) return false;
            overlay.AddChild(built);
            Place(built, overlay, anchor);
            FitToContent(built, anchor);
            _panel = built;
            _shown = tag;
            Logger.Log($"[CharBoss] 设置界面：悬停预览已显示（{tag}；意图状态机=" +
                       (graph != null ? $"{graph.Turns} 回合/{graph.Icons.Count} 图标" : "无") +
                       $"，特殊效果 {(string.IsNullOrWhiteSpace(special) ? "无" : special.Length + " 字")}）");
            return true;
        }
        catch (Exception e)
        {
            if (_failLogs++ < 10)
                Logger.Log("[CharBoss] 设置界面：Boss 悬停预览显示失败: " + e.GetType().Name + ": " + e.Message);
            return false;
        }
    }

    /// <summary>鼠标离开名字 / 面板关闭时调用。</summary>
    internal static void Hide()
    {
        try
        {
            _shown = string.Empty;
            var p = _panel;
            _panel = null;
            if (p != null && GodotObject.IsInstanceValid(p)) p.QueueFree();
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 把鼠标「还给」正在悬停的那个名字。<br/>
    /// ⚠ 面板不抢鼠标（全链 `MouseFilter = Ignore`），但 Godot 只在鼠标**移动**时重算命中 ⇒
    ///   面板一出现就把原来的 hover 吃掉了，`MouseExited` 随即触发、面板闪一下就没。
    ///   往右挪 2px 再挪回来，逼 Godot 重新广播一次 `mouse_entered`（`capture.ps1` 里对原版提示也这么干）。
    /// </summary>
    private static void Return()
    {
        try
        {
            var pos = DisplayServer.MouseGetPosition();
            DisplayServer.WarpMouse(new Vector2I(pos.X + 1, pos.Y + 1));
            DisplayServer.WarpMouse(pos);
        }
        catch { /* 忽略 */ }
    }

    // ── 面板本体 ────────────────────────────────────────────────────────────

    private static Control? Build(string key, int act, Control overlay, IntentGraphCompat.PvGraph? graph,
        string special)
    {
        Vector2 screen = overlay.Size;
        if (screen.X < 200f || screen.Y < 200f) screen = new Vector2(1920f, 1080f);
        // 允许的最大内容尺寸（留一点边距，别顶到屏幕边）
        float maxW = Mathf.Clamp(screen.X - 160f, 480f, 1760f);
        float maxH = Mathf.Clamp(screen.Y - 120f, 360f, 1200f);

        float pad = 18f;
        float availableW = maxW - pad * 2f;

        MegaRichTextLabel? body = null;
        if (!string.IsNullOrWhiteSpace(special))
        {
            body = ConfigWidgets.CreateRawLabelControl(special, 22);
            body.Name = "SpecialBody";
            body.FitContent = true;
            body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }

        // ① 内容宽度：**下限 640**（图窄的时候也把面板撑到这个宽度，否则说明文字会被挤成
        //    一条很高的竖条 ⇒ 整块面板高过屏幕、最后几行就看不见了 —— 用户 2026-12-22「显示不全」）
        float graphW = graph != null ? graph.Width * Cell : 0f;
        float graphH = graph != null ? graph.Height * Cell : 0f;
        float innerW = Mathf.Min(availableW, Mathf.Max(graphW, 640f));
        // ② 先按内容宽度估说明文字的高度，再拿剩下的高度定图的缩放
        float textH = body != null ? EstimateTextHeight(special, innerW, 22) : 0f;
        float scale = 1f;
        if (graph != null)
        {
            float roomH = Math.Max(160f, maxH - pad * 2f - 42f - (textH > 0f ? textH + 12f : 0f));
            scale = Mathf.Min(1f, Mathf.Min(innerW / graphW, roomH / graphH));
            scale = Mathf.Clamp(scale, 0.18f, 1f);
        }
        Control? canvas = null;
        if (graph != null)
        {
            canvas = new Control
            {
                Name = "IntentGraphCanvas",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Size = new Vector2(graphW, graphH),
                CustomMinimumSize = new Vector2(graphW, graphH),
                Scale = new Vector2(scale, scale),
            };
        }
        float shownW = graph != null ? graphW * scale : 0f;
        float shownH = graph != null ? graphH * scale : 0f;

        var panel = new PanelContainer
        {
            Name = PanelName,
            MouseFilter = Control.MouseFilterEnum.Ignore,      // 不抢鼠标（见 Return 的注释）
            CustomMinimumSize = new Vector2(innerW + pad * 2f,
                pad * 2f + Mathf.Max(shownH, 0f) + textH + (graph != null ? 42f : 0f)),
        };
        ApplyVanillaLook(panel);

        var margin = new MarginContainer { Name = "Margin", MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.AddThemeConstantOverride("margin_left", (int)pad);
        margin.AddThemeConstantOverride("margin_right", (int)pad);
        margin.AddThemeConstantOverride("margin_top", (int)pad);
        margin.AddThemeConstantOverride("margin_bottom", (int)pad);
        panel.AddChild(margin);

        var column = new VBoxContainer { Name = "Column", MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 8);
        margin.AddChild(column);

        // ① 标题：设计名
        var title = ConfigWidgets.CreateRawLabelControl("[b]" + Esc(BossKeys.DesignNameOf(key)) + "[/b]", 26);
        title.Name = "Title";
        title.AutowrapMode = TextServer.AutowrapMode.Off;
        title.FitContent = true;
        title.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        title.CustomMinimumSize = new Vector2(0f, 34f);
        column.AddChild(title);

        // ② 意图状态机（自绘；标签是子节点，保证中文字体跟界面一致）
        if (canvas != null && graph != null)
        {
            var host = new Control
            {
                Name = "GraphHost",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ClipContents = true,
                CustomMinimumSize = new Vector2(shownW, shownH),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
                SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            };
            column.AddChild(host);
            host.AddChild(canvas);
            try
            {
                AddArrows(canvas, graph);
                AddIcons(canvas, graph);
                AddLabels(canvas, graph, scale);
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 设置界面：预览图画节点失败: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // ③ 特殊效果描述（自己长高；与上面那块是兄弟节点 ⇒ 不会重叠）
        if (body != null)
        {
            column.AddChild(ConfigWidgets.Divider());
            column.AddChild(body);
        }

        // ④ 尺寸校正放在「挂进场景树排过版之后」（见 Show 里的 FitToContent）：
        //   ⚠ 这里**不能**当场量：刚造出来的 `RichTextLabel` 宽度还是 0，自动换行会变成「一个字一行」
        //     ⇒ `GetCombinedMinimumSize()` 报出 4080 这种离谱高度（v0.2.1547 实测：面板被压成 0.26 倍）。
        return panel;
    }

    /// <summary>
    /// 排完版之后按容器的**实际**最小尺寸校正面板（估高不准时不会「显示不全」）。
    /// ⚠ 只能在面板**已经进树、宽度确定了**之后调（见 <see cref="Show"/>）。
    ///
    /// ⚠⚠ v0.2.1547 踩的坑（实测日志 `panel=676x4461 panelMin=676x1037`）：
    ///   构造时（宽度还是 0）Godot 会把 `RichTextLabel` 的最小高度按「一个字一行」算成 3600+，
    ///   而 `set_size` **只会把 Size 顶到最小尺寸、不会自己缩回来** ⇒ 面板永久停在 4461 高、
    ///   被当成超高、整体缩到 0.24 倍（用户：「？这啥啊，根本看不清」）。
    ///   所以这里**主动把 Size 改回真正的最小尺寸**（带宽高合理性检查，避免又用上那个虚高值）。
    /// </summary>
    private static void FitToContent(Control panel, Control? anchor)
    {
        try
        {
            void Fit()
            {
                try
                {
                    if (panel == null || !GodotObject.IsInstanceValid(panel)) return;
                    var want = panel.GetCombinedMinimumSize();
                    // 合理性检查：宽度 0 那会儿报出来的高度会离谱地大 ⇒ 那种值直接丢掉
                    bool sane = want.X > 80f && want.Y > 80f && want.X < 3000f && want.Y < 2600f;
                    if (_fitLogs++ < 40)
                        Logger.Log($"[CharBoss] 设置界面：预览排版 panel={panel.Size.X:0}x{panel.Size.Y:0} " +
                                   $"min={want.X:0}x{want.Y:0} 采用={sane}");
                    if (sane)
                    {
                        var size = new Vector2(want.X, want.Y);
                        if (Mathf.Abs(size.X - panel.Size.X) >= 1f || Mathf.Abs(size.Y - panel.Size.Y) >= 1f)
                        {
                            panel.CustomMinimumSize = size;
                            panel.Size = size;
                            if (anchor != null)
                            {
                                var parent = panel.GetParent() as Control;
                                if (parent != null) Place(panel, parent, anchor);
                            }
                        }
                    }
                    ClampInto(panel);
                }
                catch { /* 忽略 */ }
            }
            // 下一帧一次（等布局过）+ 0.15s 一次（等字体替换生效）+ 0.4s 一次（兜底）
            Callable.From(Fit).CallDeferred();
            var tree = panel.GetTree();
            if (tree != null)
            {
                foreach (float t in new[] { 0.15f, 0.4f })
                {
                    var timer = tree.CreateTimer(t);
                    if (timer != null) timer.Timeout += Fit;
                }
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 把面板夹回屏幕里（长高之后可能顶出屏幕）；**实在塞不下就整体等比缩小**
    /// —— 用户 2026-12-22：「有的时候显示不全」：说明文字一长、面板比屏幕还高，最后几行就被屏幕切掉了。
    /// </summary>
    private static void ClampInto(Control panel)
    {
        try
        {
            var parent = panel.GetParent() as Control;
            if (parent == null) return;
            Vector2 screen = parent.Size;
            if (screen.X < 200f || screen.Y < 200f) return;
            var size = panel.Size;
            float roomW = Mathf.Max(160f, screen.X - 24f);
            float roomH = Mathf.Max(160f, screen.Y - 24f);
            float k = Mathf.Min(1f, Mathf.Min(roomW / Mathf.Max(1f, size.X), roomH / Mathf.Max(1f, size.Y)));
            if (k < 0.999f)
            {
                panel.Scale = new Vector2(k, k);
                panel.PivotOffset = Vector2.Zero;
            }
            else if (panel.Scale.X < 0.999f)
            {
                panel.Scale = Vector2.One;
            }
            var shown = size * panel.Scale;
            panel.Position = new Vector2(
                Mathf.Clamp(panel.Position.X, 0f, Mathf.Max(0f, screen.X - shown.X)),
                Mathf.Clamp(panel.Position.Y, 0f, Mathf.Max(0f, screen.Y - shown.Y)));
            if (_fitLogs++ < 40)
                Logger.Log($"[CharBoss] 设置界面：预览面板 screen={screen.X:0}x{screen.Y:0} " +
                           $"size={size.X:0}x{size.Y:0} 缩放={panel.Scale.X:0.##} " +
                           $"位置={panel.Position.X:0},{panel.Position.Y:0}");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>把回合标签做成子节点（`MegaRichTextLabel`，字体 / 语言跟着界面走，才有中文）。</summary>
    private static void AddLabels(Control canvas, IntentGraphCompat.PvGraph graph, float scale)
    {
        foreach (var lb in graph.Labels)
        {
            if (lb == null || string.IsNullOrEmpty(lb.Text)) continue;
            var label = ConfigWidgets.CreateRawLabelControl(Esc(lb.Text), 15);
            label.Name = "TurnLabel";
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.FitContent = true;
            label.Position = new Vector2(lb.X * Cell, lb.Y * Cell);
            label.CustomMinimumSize = Vector2.Zero;
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            canvas.AddChild(label);
        }
    }

    /// <summary>
    /// 换成**原版**说明框的样子：直接借 `hover_tip.tscn` 的 `%Bg`（背景）+ 它的 Theme（字体颜色）。
    /// 借不到（不该发生）就退回一个深色圆角框。
    /// </summary>
    private static void ApplyVanillaLook(PanelContainer panel)
    {
        bool ok = false;
        try
        {
            var scene = PreloadManager.Cache.GetScene(VanillaTipScene) as PackedScene;
            if (scene == null) scene = ResourceLoader.Load(VanillaTipScene) as PackedScene;
            if (scene != null && scene.Instantiate() is Control tip)
            {
                try { if (tip.Theme != null) panel.Theme = tip.Theme; } catch { /* 忽略 */ }
                var bg = tip.GetNodeOrNull<CanvasItem>("%Bg");
                if (bg is Panel bgPanel)
                {
                    var sb = bgPanel.GetThemeStylebox("panel");
                    if (sb != null) { panel.AddThemeStyleboxOverride("panel", sb); ok = true; }
                }
                else if (bg is ColorRect bgColor)
                {
                    var sb = new StyleBoxFlat { BgColor = bgColor.Color };
                    sb.SetCornerRadiusAll(6);
                    panel.AddThemeStyleboxOverride("panel", sb);
                    ok = true;
                }
                else if (bg is NinePatchRect bgPatch && bgPatch.Texture != null)
                {
                    var sb = new StyleBoxTexture { Texture = bgPatch.Texture };
                    sb.TextureMarginLeft = bgPatch.PatchMarginLeft;
                    sb.TextureMarginRight = bgPatch.PatchMarginRight;
                    sb.TextureMarginTop = bgPatch.PatchMarginTop;
                    sb.TextureMarginBottom = bgPatch.PatchMarginBottom;
                    panel.AddThemeStyleboxOverride("panel", sb);
                    ok = true;
                }
                else if (bg is TextureRect bgTex && bgTex.Texture != null)
                {
                    panel.AddThemeStyleboxOverride("panel", new StyleBoxTexture { Texture = bgTex.Texture });
                    ok = true;
                }
                try { tip.QueueFree(); } catch { /* 忽略 */ }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 设置界面：原版说明框样式借用失败（用兜底色）: " + e.Message);
        }
        if (ok) return;
        var flat = new StyleBoxFlat { BgColor = new Color(0.13f, 0.176f, 0.196f, 0.97f) };
        flat.SetCornerRadiusAll(6);
        panel.AddThemeStyleboxOverride("panel", flat);
    }

    /// <summary>把面板摆到鼠标 / 名字旁边，夹在屏幕里。</summary>
    private static void Place(Control panel, Control overlay, Control anchor)
    {
        try
        {
            Vector2 screen = overlay.Size;
            if (screen.X < 200f || screen.Y < 200f) screen = new Vector2(1920f, 1080f);
            Vector2 size = panel.CustomMinimumSize;
            panel.Size = size;

            Vector2 want = new Vector2((screen.X - size.X) * 0.5f, (screen.Y - size.Y) * 0.5f);
            try
            {
                var rect = anchor.GetGlobalRect();          // 名字在屏幕上的位置：贴在它右边
                float x = rect.End.X + 24f;
                if (x + size.X > screen.X - 20f) x = Mathf.Max(20f, rect.Position.X - 24f - size.X);
                want = new Vector2(x, Mathf.Clamp(rect.Position.Y - 40f, 20f, Mathf.Max(20f, screen.Y - size.Y - 20f)));
            }
            catch { /* 用居中兜底 */ }
            panel.Position = new Vector2(Mathf.Clamp(want.X, 0f, Mathf.Max(0f, screen.X - size.X)),
                                         Mathf.Clamp(want.Y, 0f, Mathf.Max(0f, screen.Y - size.Y)));
        }
        catch { /* 忽略 */ }
    }

    // ── 自绘用的节点（借鉴「意图状态机」模组 NIntentGraphCanvas 的画法）────────
    //   ⚠ **不能用 `_Draw`**：本项目自己的节点类拿不到 Godot 的虚函数派发
    //     （本项目的老坑：我们自己的节点 `_Process` 从来不会被调，所以一律靠补丁驱动）。
    //     同理 `_Draw` 也不会被调 —— v0.2.1547 实测：标签（普通子节点）都在、
    //     图标和箭头（`_Draw` 里画的）一个都没有。
    //     ⇒ 全部改成**普通场景节点**：`Line2D`（箭头折线）、`Polygon2D`（箭头尖）、
    //       `TextureRect`（图标）、`MegaRichTextLabel`（数字 / 标签）。这些都是引擎原生节点，画得出来。

    private static readonly Color ArrowColor = new(1f, 0.93f, 0.35f, 0.95f);

    /// <summary>箭头：`Line2D` 折线 + 末端 `Polygon2D` 箭头尖（原版也是尖头落在最后一段的末端）。</summary>
    private static void AddArrows(Control canvas, IntentGraphCompat.PvGraph graph)
    {
        foreach (var a in graph.Arrows)
        {
            if (a?.Points == null || a.Points.Count < 2) continue;
            var pts = new List<Vector2>();
            Vector2 last = Vector2.Zero, dir = Vector2.Right;
            bool hasDir = false;
            for (int i = 0; i < a.Points.Count; i++)
            {
                var p = new Vector2(a.Points[i].X * Cell, a.Points[i].Y * Cell);
                if (pts.Count > 0)
                {
                    var prev = pts[pts.Count - 1];
                    if (prev.DistanceTo(p) > 1f)
                    {
                        last = p;
                        dir = (p - prev).Normalized();
                        hasDir = true;
                    }
                }
                pts.Add(p);
            }
            if (pts.Count < 2) continue;
            var line = new Line2D
            {
                Name = "Arrow",
                Points = pts.ToArray(),
                Width = 4f,
                DefaultColor = ArrowColor,
                Antialiased = true,
                JointMode = Line2D.LineJointMode.Round,
                BeginCapMode = Line2D.LineCapMode.None,
                EndCapMode = Line2D.LineCapMode.None,
            };
            canvas.AddChild(line);
            if (!hasDir) continue;
            var n = new Vector2(-dir.Y, dir.X);
            const float len = 16f, half = 7f;
            var head = new Polygon2D
            {
                Name = "ArrowHead",
                Color = ArrowColor,
                Polygon = new[] { last, last - dir * len + n * half, last - dir * len - n * half },
            };
            canvas.AddChild(head);
        }
    }

    /// <summary>图标（`TextureRect`）+ 左下角的数字（`MegaRichTextLabel`）。</summary>
    private static void AddIcons(Control canvas, IntentGraphCompat.PvGraph graph)
    {
        foreach (var ic in graph.Icons)
        {
            if (ic == null) continue;
            float x = ic.X * Cell, y = ic.Y * Cell;
            var tex = IconTexture(ic);
            if (tex != null)
            {
                // 原版（模组）里：攻势是 (x*80+4, y*80+4, 72, 72)，其余是 (x*80+4, y*80, 72, 72)
                float oy = ic.Type == MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Attack && !ic.Sourceless
                    ? y + 4f : y;
                var sp = new TextureRect
                {
                    Name = "IntentIcon",
                    Texture = tex,
                    Position = new Vector2(x + 4f, oy),
                    Size = new Vector2(72f, 72f),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.Scale,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                canvas.AddChild(sp);
            }
            string txt = NumberText(ic);
            if (txt.Length == 0) continue;
            var num = ConfigWidgets.CreateRawLabelControl("[b]" + txt + "[/b]", 22);
            num.Name = "IntentNumber";
            num.AutowrapMode = TextServer.AutowrapMode.Off;
            num.FitContent = true;
            num.Position = new Vector2(x + 10f, y + 52f);
            num.MouseFilter = Control.MouseFilterEnum.Ignore;
            canvas.AddChild(num);
        }
    }

    private static string NumberText(IntentGraphCompat.PvIcon ic)
    {
        string v = ic.Value.HasValue ? ic.Value.Value.ToString() : string.Empty;
        string t = ic.Times > 1 ? ic.Times.ToString() : string.Empty;
        if (v.Length == 0 && t.Length == 0) return string.Empty;
        if (t.Length == 0) return v;
        return v.Length == 0 ? t : v + "x" + t;
    }

    // ── 图标贴图 ────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, Texture2D?> _texCache = new(StringComparer.Ordinal);

    private static Texture2D? IconTexture(IntentGraphCompat.PvIcon ic)
    {
        try
        {
            int total = Math.Max(0, ic.Value ?? 0) * Math.Max(1, ic.Times);
            if (ic.GiveCards) return Cached("give_cards", () => Core.GiveCardsIcon.Tex());
            if (ic.Sourceless) return Cached("sourceless_" + Core.SourcelessAttackIcon.TierOf(total),
                () => Core.SourcelessAttackIcon.For(total));
            string anim = AnimationOf(ic.Type, total);
            return Cached("anim:" + anim, () => LoadVanillaIntentTexture(anim));
        }
        catch { return null; }
    }

    private static Texture2D? Cached(string key, Func<Texture2D?> make)
    {
        if (_texCache.TryGetValue(key, out var hit) && (hit == null || GodotObject.IsInstanceValid(hit))) return hit;
        Texture2D? tex = null;
        try { tex = make(); } catch { tex = null; }
        _texCache[key] = tex;
        return tex;
    }

    /// <summary>意图类型 → 原版动画名（`IntentAnimData` 里那张表）。</summary>
    private static string AnimationOf(MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType t, int totalDamage)
    {
        var I = MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Attack;
        if (t == I) return "attack_" + Core.SourcelessAttackIcon.TierOf(totalDamage);
        return t switch
        {
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Buff => "buff",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Debuff => "debuff",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.DebuffStrong => "debuff",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Defend => "defend",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Escape => "escape",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Heal => "heal",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Hidden => "hidden",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Summon => "summon",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Sleep => "sleep",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Stun => "stun",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.StatusCard => "status",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.CardDebuff => "card_debuff",
            MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.DeathBlow => "death_blow",
            _ => "unknown",
        };
    }

    private static Texture2D? LoadVanillaIntentTexture(string anim)
    {
        string path = MegaCrit.Sts2.Core.Entities.Intents.IntentAnimData.GetAnimationFrame(anim, 0);
        if (string.IsNullOrEmpty(path)) return null;
        var tex = ResourceLoader.Load<Texture2D>(path);
        if (tex != null) return tex;
        try { return PreloadManager.Cache.GetTexture2D(path); } catch { return null; }
    }

    // ── 预览用的「不在战斗里的 Boss」────────────────────────────────────────

    /// <summary>
    /// 造一只**空壳**预览怪物（设计 Key → 那个怪物类）。
    ///
    /// ⚠ 不能用 `Activator.CreateInstance`：`AbstractModel` 的构造函数会往 `ModelDb` 登记自己的 Id，
    ///   而 `MONSTER.DEFECT_BOSS` 这种已经在表里 ⇒ 直接抛 `DuplicateModelException`
    ///   （v0.2.1547 第一版实测：`设置界面：DefectBoss 造不出来: DuplicateModelException …`，
    ///   于是「已登记 0 只档位 Boss」）。
    ///   走 `RuntimeHelpers.GetUninitializedObject`（**不跑构造函数**的实例）：
    ///   字段全是默认值（`Shadow = null`、`TurnNumber = 0`、`Plan = null`），
    ///   我们再补上 `SpawnVariantKey`（决定是哪一套设计），幕数 / 进阶用两个覆盖顶上去。
    /// </summary>
    private static CharBossMonster? PreviewBoss(string key, int act)
    {
        string tag = key + "@" + act;
        if (_bossCache.TryGetValue(tag, out var hit)) return hit;

        CharBossMonster? made = null;
        try
        {
            var type = BossKeys.MonsterTypeOf(key);
            if (type == null)
            {
                if (_failLogs++ < 10)
                    Logger.Log($"[CharBoss] 设置界面：{key} 没有对应的怪物类（悬停预览只有特殊效果）");
            }
            else if (System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type) is CharBossMonster shell)
            {
                shell.SpawnVariantKey = key;      // 决定是哪一套设计（`Def` 跟着它走）
                shell.DefCache = null;
                made = shell;
            }
        }
        catch (Exception e)
        {
            if (_failLogs++ < 10)
                Logger.Log($"[CharBoss] 设置界面：造预览 Boss 失败（{tag}）: {e.GetType().Name}: {e.Message}");
        }
        _bossCache[tag] = made;
        return made;
    }

    /// <summary>这只 Boss 的意图状态机（自己算，不依赖第三方模组）。算不出来 ⇒ null。</summary>
    private static IntentGraphCompat.PvGraph? PreviewGraph(string key, int act)
    {
        // ★ v0.2.1548：难度用 A1 那一行框选的（普通 / 强韧敌人(8) / 致命敌人(9) / 恐惧），
        //   ⚠ 不再用「本局进阶」—— 用户要的是「能随便切着看这份设计在各档下长什么样」。
        int asc = Math.Max(0, DisplayAscension);
        bool dread = DisplayDread;
        string tag = key + "@" + act + "@A" + asc + (dread ? "@D" : string.Empty);
        if (_graphCache.TryGetValue(tag, out var hit)) return hit;

        IntentGraphCompat.PvGraph? graph = null;
        try
        {
            var boss = PreviewBoss(key, act);
            if (boss != null)
            {
                int oldAsc = CharBossMonster.PreviewAscensionOverride;
                int oldAct = CharBossMonster.PreviewActOverride;
                int oldDread = DreadMode.PreviewOverride;
                CharBossMonster.PreviewAscensionOverride = asc;
                CharBossMonster.PreviewActOverride = act;
                DreadMode.PreviewOverride = dread ? 1 : 0;
                try { graph = IntentGraphCompat.BuildPreviewGraphData(boss); }
                finally
                {
                    CharBossMonster.PreviewAscensionOverride = oldAsc;
                    CharBossMonster.PreviewActOverride = oldAct;
                    DreadMode.PreviewOverride = oldDread;
                }
            }
        }
        catch (Exception e)
        {
            if (_failLogs++ < 10)
                Logger.Log("[CharBoss] 设置界面：预览建图失败（" + tag + "）: " + e.GetType().Name + ": " + e.Message);
            graph = null;
        }
        _graphCache[tag] = graph;
        return graph;
    }

    /// <summary>
    /// ★ v0.2.1552：把文案里那几个**占位符**填上 —— 目前只有愤怒战的 `{Loss}`
    /// （`IroncladRagePower` 的描述用 `{Loss}` 而不是 `{Amount}`；1 人 3 / 2 人 2 / 3 人以上 1）。
    /// 不填的话设置界面的预览里会直接印出 `{Loss}`（截图实证）。
    /// </summary>
    private static string FillPlaceholders(string text)
    {
        try
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;
            int players = 1;
            try
            {
                var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
                if (run != null) { int n = run.Players?.Count ?? 0; if (n > 0) players = n; }
            }
            catch { players = 1; }
            int loss = players >= 3 ? 1 : players == 2 ? 2 : 3;
            return text.Replace("{Loss}", loss.ToString());
        }
        catch { return text; }
    }

    /// <summary>
    /// 调试自检（只在 `charbosses_open_config.txt` 存在时跑）：把几只**第三幕**的设计的预览图建出来并打日志，
    /// 好让自动化在**不去滚列表**的情况下验证它们（用户 2026-12-22 报的
    /// 塔罗愚 / 欧米伽观 / 砂忍 / 厨忍 那几条都在第三幕，而设置面板的列表滚不动）。
    /// </summary>
    internal static void DebugSelfTest()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(typeof(BossHoverPreview).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) return;
            if (!System.IO.File.Exists(System.IO.Path.Combine(dir!, BossConfigUi.AutoOpenFlagFile))) return;
            foreach (var (key, act) in new[]
                     {
                         ("FOOL_TAROT", 2), ("WATCHER_OMEGA", 2), ("NINJA_SAND", 2),
                         ("NINJA_CHEF", 2), ("IRONCLAD_JUGGLER", 1),
                     })
            {
                try
                {
                    var g = PreviewGraph(key, act);
                    Logger.Log($"[CharBoss] 悬停预览自检 {key}@{act}：{(g == null ? "没有图" : $"{g.Turns} 回合 / {g.Icons.Count} 图标")}");
                }
                catch (Exception e) { Logger.Log($"[CharBoss] 悬停预览自检 {key}@{act} 失败: {e.Message}"); }
            }
        }
        catch { /* 自检失败不影响游戏 */ }
    }

    /// <summary>本局当前进阶（没有进行中的局 ⇒ 0）。</summary>
    private static int CurrentAscension()
    {
        try
        {
            var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            if (run != null) return Math.Max(0, run.AscensionLevel);
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>特殊效果描述（16 语言，随当前语言）。没有特殊效果 ⇒ 空串。</summary>
    private static string SpecialText(string key, int act)
    {
        // ★★ v0.2.1551（用户 2026-12-22：「特殊效果没有随着我勾选恐惧而改变成恐惧模式的」）：
        //   `SpecialLocForAct` 里 `DreadMode.IsActive` 决定拿不拿 `_dread` 那条文案 ——
        //   而 `PreviewOverride` 之前在 `PreviewGraph` 里设/复位，**到读文案这一步已经复位了**
        //   ⇒ 勾了恐惧，图是恐惧版、文案还是普通版。这里同样套一次覆盖窗口。
        //   （没有 `_dread` 文案的 Boss 照旧回落到普通版，`SpecialLocForAct` 自己就是这么写的。）
        int oldDread = DreadMode.PreviewOverride;
        try
        {
            DreadMode.PreviewOverride = DisplayDread ? 1 : 0;
            var boss = PreviewBoss(key, act);
            var locKey = boss?.Def?.SpecialLocForAct(act);
            if (string.IsNullOrWhiteSpace(locKey)) return string.Empty;
            var text = new LocString("monsters", locKey!).GetFormattedText();
            text = FillPlaceholders(text ?? string.Empty);
            if (_fitLogs++ < 40)
                Logger.Log($"[CharBoss] 设置界面：特殊效果文案 {key}@{act} 恐惧={DisplayDread} ⇒ " +
                           $"{locKey}（{(text ?? string.Empty).Trim().Length} 字）");
            return (text ?? string.Empty).Trim();
        }
        catch (Exception e)
        {
            if (_failLogs++ < 10)
                Logger.Log("[CharBoss] 设置界面：特殊效果文案读取失败: " + e.Message);
            return string.Empty;
        }
        finally { DreadMode.PreviewOverride = oldDread; }
    }

    /// <summary>说明文字要占多高（估算：半角字 = 0.5×字号，全角字 = 1.0×字号）。</summary>
    private static float EstimateTextHeight(string text, float width, int fontSize)
    {
        try
        {
            // ⚠ 宁可估大：估小了会「显示不全」（排完版还会用 FitToContent 校正一次）
            float charW = Math.Max(6f, fontSize * 0.62f);
            int perLine = Math.Max(8, (int)(width / charW));
            int lines = 0;
            foreach (var raw in text.Split('\n'))
            {
                int units = 0;
                bool inTag = false;
                for (int i = 0; i < raw.Length; i++)
                {
                    char c = raw[i];
                    if (c == '[') inTag = true;
                    else if (c == ']') { inTag = false; continue; }
                    if (inTag) continue;
                    units += c < 128 ? 1 : 2;
                }
                lines += Math.Max(1, (units + perLine - 1) / perLine);
            }
            return lines * (fontSize + 12f) + 10f;
        }
        catch { return 80f; }
    }

    private static string Esc(string s) => (s ?? string.Empty).Replace("[", "[lb]");
}
