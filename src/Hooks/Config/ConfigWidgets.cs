using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.addons.mega_text;

namespace CharacterBosses.Config;

/// <summary>
/// **配置面板的零件工厂**（★ 2026-12-11，路线 B2：配置页与 BaseLib 解耦）。
///
/// 背景：本模组的配置页以前是 `BossConfigModConfig : BaseLib.Config.SimpleModConfig`，
/// 外壳（标题字、分割线、焦点环、文字控件）都借 BaseLib 的 helper。但那些 helper
/// **没有一个真需要 BaseLib** —— 反编译（BaseLib v3.4.9）逐个看下来，它们的函数体
/// 只用 Godot + 原版 sts2 的类型：
///
/// | BaseLib 的 | 它内部实际用到的 |
/// |---|---|
/// | `ModConfig.CreateRawLabelControl(text, size)` | `PreloadManager.Cache.GetAsset&lt;Font&gt;` + `MegaRichTextLabel` + Godot 主题覆盖 |
/// | `ModConfig.CreateDividerControl()` | 一个 `ColorRect`（7 行） |
/// | `SimpleModConfig.CreateSectionHeader(text)` | `CreateRawHeaderLabel` + `MarginContainer`（上下 margin 16） |
/// | `SimpleModConfig.CreateRawHeaderLabel(text)` | `[b]…[/b]`、字号 40、居中、`FitContent` |
/// | `SimpleModConfig.SetupFocusNeighbors(c)` | 遍历子树里 `FocusMode == All` 的控件，top/bottom 首尾成环，left/right = `NodePath(".")` |
/// | `BaseLib.Extensions.AddThemeFontSizeOverrideAll(c, n)` | 对 6 个字号主题键各调一次 Godot 的 `AddThemeFontSizeOverride` |
///
/// ⇒ 逐字照抄到本类，**一行 BaseLib 引用都不留**（验收指标：Impl 程序集的 TypeRef 里
///   不许再出现 `BaseLib.Config.*`）。数值/尺寸/主题路径全部与 BaseLib 原文一致，
///   所以画出来的东西和以前**逐像素相同**（那些尺寸是踩过坑才定下来的，别改）。
/// </summary>
internal static class ConfigWidgets
{
    /// <summary>行高（BaseLib 的 `NConfigOptionRow` 与我们的行都锁 64 —— label 不给最小高度就整块不画）。</summary>
    internal const float RowHeight = 64f;

    /// <summary>标题字体资源（与原版设置页同一个主题链）。</summary>
    private const string LineHeaderTheme = "res://themes/settings_screen_line_header.tres";
    private const string KreonRegular = "res://themes/kreon_regular_shared.tres";
    private const string KreonBold = "res://themes/kreon_bold_shared.tres";

    /// <summary>
    /// 一段富文本（等价于 BaseLib 的 `ModConfig.CreateRawLabelControl`）。
    ///
    /// ⚠ 两个必须保留的细节（都是实测踩出来的）：
    ///   · `AutoSizeEnabled = false` ⇒ 高度是 0，调用方**必须**给 `CustomMinimumSize`（见 <see cref="RowLabelControl"/>）；
    ///   · `AutowrapMode` 默认会换行，配置页里「奇巧/猎」这种名字会被折成两行，需要时由调用方关掉。
    /// </summary>
    internal static MegaRichTextLabel CreateRawLabelControl(string labelText, int fontSize)
    {
        var label = new MegaRichTextLabel
        {
            Name = "Label",
            AutoSizeEnabled = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None,
            BbcodeEnabled = true,
            ScrollActive = false,
            VerticalAlignment = VerticalAlignment.Center,
            Text = labelText,
        };

        // 主题/字体都是原版资源，正常一定在缓存里；万一还没预载到（极端早的时机）就退回默认主题 ——
        // 宁可字丑一点，也不要让整块面板因为一次 GetAsset 抛异常而画不出来。
        var theme = LoadAsset<Theme>(LineHeaderTheme);
        if (theme != null) label.Theme = theme;
        var font = LoadAsset<Font>(KreonRegular);
        if (font != null) label.AddThemeFontOverride("normal_font", font);
        var bold = LoadAsset<Font>(KreonBold);
        if (bold != null) label.AddThemeFontOverride("bold_font", bold);

        AddThemeFontSizeOverrideAll(label, fontSize);
        return label;
    }

    /// <summary>从原版资源缓存取东西，取不到就返回 null（绝不抛）。</summary>
    private static T? LoadAsset<T>(string path) where T : Resource
    {
        try { return PreloadManager.Cache.GetAsset<T>(path); }
        catch { return null; }
    }

    /// <summary>行内文字（固定 64 高，垂直居中）—— 文字吃满剩余宽度，控件固定在最左。</summary>
    internal static MegaRichTextLabel RowLabelControl(string text, int fontSize = 28)
    {
        var label = CreateRawLabelControl(text, fontSize);
        label.CustomMinimumSize = new Vector2(0f, RowHeight);
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    /// <summary>说明性小字（自己长高，不占固定行高）。</summary>
    internal static MegaRichTextLabel InfoLabelControl(string text, int fontSize = 24)
    {
        var label = CreateRawLabelControl(text, fontSize);
        label.FitContent = true;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }

    /// <summary>
    /// 章节大标题（等价于 BaseLib 的 `SimpleModConfig.CreateSectionHeader(text)`，
    /// 用的是**居中**那个重载 + `alignToTop = false` ⇒ 上 margin 16、下 margin 16）。
    /// </summary>
    internal static MarginContainer SectionHeader(string text)
    {
        var label = CreateRawHeaderLabel(text);
        var box = new MarginContainer { Name = "Container_" + Slug(text) };
        box.AddThemeConstantOverride("margin_top", 16);
        box.AddThemeConstantOverride("margin_bottom", 16);
        box.AddChild(label);
        return box;
    }

    /// <summary>章节标题字（`[b]` 包住、字号 40、水平居中）。</summary>
    private static MegaRichTextLabel CreateRawHeaderLabel(string text)
    {
        var label = CreateRawLabelControl("[b]" + text + "[/b]", 40);
        label.Name = "SectionLabel_" + Slug(text);
        label.CustomMinimumSize = new Vector2(0f, RowHeight);
        label.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        label.FitContent = true;
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        return label;
    }

    /// <summary>一条分割线（等价于 BaseLib 的 `ModConfig.CreateDividerControl`，颜色取自原版设置页）。</summary>
    internal static ColorRect Divider()
    {
        return new ColorRect
        {
            Name = "Divider",
            CustomMinimumSize = new Vector2(0f, 2f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = new Color(0.909804f, 0.862745f, 0.745098f, 0.25098f),
        };
    }

    /// <summary>
    /// 把容器里所有可聚焦控件的上/下邻居串成一个环，左右指回自己
    /// （等价于 BaseLib 的 `SimpleModConfig.SetupFocusNeighbors`）。
    ///
    /// 为什么要这么做：`ScrollContainer` 里的控件默认「往下走」时会走到容器外的原版按钮上
    /// （主菜单/设置页背景里的那些），键盘玩家一路 Tab/方向键就把焦点弄丢了。
    /// 左右指 `"."`（自己）= 不许横向跳出，这正是 BaseLib 的做法。
    /// </summary>
    internal static void SetupFocusNeighbors(Control? optionContainer)
    {
        try
        {
            var list = new System.Collections.Generic.List<Control>();
            CollectFocusables(optionContainer, list);
            if (list.Count == 0) return;

            var self = new NodePath(".");
            for (int i = 0; i < list.Count; i++)
            {
                var control = list[i];
                if (!GodotObject.IsInstanceValid(control)) continue;
                var prev = i == 0 ? list[list.Count - 1] : list[i - 1];
                var next = i == list.Count - 1 ? list[0] : list[i + 1];
                control.FocusNeighborTop = prev.GetPath();
                control.FocusNeighborBottom = next.GetPath();
                control.FocusNeighborLeft = self;
                control.FocusNeighborRight = self;
            }
        }
        catch { /* 焦点环只是锦上添花，失败绝不影响界面 */ }
    }

    /// <summary>深度优先收集可聚焦控件（遇到 `FocusMode == All` 就不再往下钻，与 BaseLib 一致）。</summary>
    private static void CollectFocusables(Node? node, System.Collections.Generic.List<Control> into)
    {
        if (node == null) return;
        if (node is Control control)
        {
            if (control.FocusMode == Control.FocusModeEnum.All)
            {
                into.Add(control);
                return;
            }
        }
        foreach (var child in node.GetChildren())
            CollectFocusables(child, into);
    }

    /// <summary>
    /// 把 6 个字号主题键都设成同一个值（等价于 BaseLib 的 `AddThemeFontSizeOverrideAll`）。
    /// 只给 `font_size` 不行：`MegaRichTextLabel` 走的是 `normal_font_size` / `bold_font_size` 这一套。
    /// </summary>
    internal static void AddThemeFontSizeOverrideAll(Control control, int fontSize)
    {
        string[] keys =
        {
            "font_size", "normal_font_size", "bold_font_size",
            "italics_font_size", "bold_italics_font_size", "mono_font_size",
        };
        foreach (var key in keys)
        {
            try { control.AddThemeFontSizeOverride(key, fontSize); } catch { /* 忽略 */ }
        }
    }

    /// <summary>节点名里不能有空格/标点 ⇒ 把标题压成一个安全片段（BaseLib 只去掉空格，这里多去几个）。</summary>
    private static string Slug(string text)
    {
        if (string.IsNullOrEmpty(text)) return "Section";
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            if (sb.Length >= 24) break;
        }
        return sb.Length == 0 ? "Section" : sb.ToString();
    }
}
