using System;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.addons.mega_text;
using CharacterBosses.Core;

namespace CharacterBosses.Config;

/// <summary>
/// **配置界面的入口层**（★ 2026-12-11 路线 B2：与 BaseLib 彻底解耦）。
///
/// 以前入口是「BaseLib 的模组配置子菜单」（`ModConfigRegistry.Register` + `NModConfigSubmenu`），
/// 那要求我们**继承 BaseLib 的抽象类** ⇒ 程序集里留下 BaseLib TypeRef ⇒ MLM 隔离加载下出致命错误。
/// 现在改成**自己的入口**，三种都试过，结论写在 `docs/plans/config-page-baselib-decouple.md` §3.2：
///
/// | 候选 | 结论 |
/// |---|---|
/// | 复用原版「模组列表」的扩展点 | **没有**。原版 `NModdingScreen` 只有「模组行 + 右侧信息面板」，没有任何 per-mod 设置挂点；子菜单栈 `PushSubmenuType` 只认它内置的那串类型，而自己 `new NSubmenu()` 会撞 `_Ready` 里的 `throw …Don't call base._Ready()…` + `GetNode&lt;NBackButton&gt;("BackButton")`（和 `NTickbox` 同一个坑）⇒ 整条路封死 |
/// | **主菜单加一颗按钮** | **采用**（主入口）。切点现成：`NMainMenu._Ready` 我们早就挂了（`BossConfigRegisterPatch`），原版按钮列是场景里的 `MainMenuTextButtons`（VBoxContainer）。⚠ **不要 `new Button()`** —— 原版那排是 `NMainMenuTextButton`（Control + MegaLabel + 主题字体）⇒ 自己造的按钮字体/字号/换行全都对不上（2026-12-11 用户截图「格格不入」）。现在改成**复制原版那颗按钮当模板**再换文字 |
/// | 快捷键 | **作为补充**：F7 = 开关面板（`HotkeyRouter` 那条通道已实测可用），挂在场景根上 ⇒ **局内也能开** |
///
/// 面板本体是一块**自绘的全屏 Control**（半透明底 + 标题 + 滚动区 + 关闭按钮），内容由
/// <see cref="BossConfigPanel.Build"/> 现场构建 ⇒ 装不装 BaseLib 都是**同一个界面、同一套数据**
/// （数据仍在 `charbosses_config.cfg`，路径与键名一个字没动）。
///
/// 文案**不新增语言键**：直接借原版已翻译好的两串（16 种语言都验过齐全）——
///   · 标题 / 按钮 = `CharacterBosses · <main_menu_ui:SETTINGS>`（"设置"/"Settings"/"設定"…）；
///   · 关闭按钮 = `<timeline:EPOCH_INSPECT.closeButton>`（"关闭"/"Close"/"閉じる"…）。
/// </summary>
internal static class BossConfigUi
{
    /// <summary>调试开关文件名（放 DLL 同目录 ⇒ 主菜单一出现就自动打开面板，供自动化验证用）。</summary>
    internal const string AutoOpenFlagFile = "charbosses_open_config.txt";

    /// <summary>主菜单按钮列（`main_menu.tscn` 里的 VBoxContainer，见该场景 L82）。</summary>
    private const string ButtonColumnPath = "MainMenuTextButtons";

    /// <summary>我们插进去的按钮名（幂等判据）。</summary>
    private const string ButtonName = "CharacterBossesConfigButton";

    /// <summary>原版按钮列里拿来当模板的那一颗（见 <see cref="CaptureTemplate"/>）。</summary>
    private const string TemplateNodeName = "SettingsButton";

    /// <summary>面板节点名（幂等判据）。</summary>
    private const string OverlayName = "CharacterBossesConfigOverlay";

    private static Node? _mainMenu;
    private static Control? _overlay;
    private static bool _autoOpenArmed;

    /// <summary>
    /// ★ v0.2.1547：面板的**根节点**（全屏 `Control`）。设置界面里「鼠标停在 Boss 名字上」的
    /// 悬停预览（<see cref="BossHoverPreview"/>）要挂在它下面，才盖得住设置内容。
    /// 面板没开着（或者那个节点已经被释放）⇒ null。
    /// </summary>
    internal static Control? OverlayNode
    {
        get
        {
            var o = _overlay;
            if (o == null || !GodotObject.IsInstanceValid(o)) return null;
            try { return o.IsInsideTree() ? o : null; }
            catch { return null; }
        }
    }

    /// <summary>
    /// **原版主菜单按钮的离线副本**，当作模板用（★ v0.2.1200）。
    ///
    /// 为什么非要复制原版节点（用户 2026-12-11：「你这怎么格格不入的」）：
    /// 原版那排按钮**不是** Godot `Button`，而是 `Control`（`NMainMenuTextButton`）+ 一个
    /// `MegaLabel` 子节点，字体是 `main_menu_text_button.tres` 主题 + `MegaLabel` 在本地化时
    /// 调 `FontControlUtils.ApplyLocaleFontSubstitution` 换上的**当前语言字体**，字号 32。
    /// 我们自己 `new Button()` 拿到的是 Godot 默认主题 ⇒ 字体不对、字号偏小、还会在窄列里折行
    /// （截图里「设 / 置」被拆成两行）。复制原版节点 ⇒ 字体、字号、颜色、悬停放大动画、
    /// 焦点准星、最小尺寸（200×50）全都跟原版一模一样。
    ///
    /// 存的是**脱离场景树的副本**：主菜单每次重建都会把原节点释放掉，副本自己活着，
    /// 所以局内按 F7 开面板时（那时主菜单已经不在）也还能造出同款按钮。
    /// </summary>
    private static Control? _template;

    // ── 入口 ──────────────────────────────────────────────

    /// <summary>
    /// 主菜单出现时调用（幂等，可以由多个切点重复调）：挂上按钮 + 处理调试开关。
    /// **不碰任何 BaseLib 类型**，所以装不装 BaseLib 行为一致。
    /// </summary>
    internal static void Install(Node? mainMenu)
    {
        try
        {
            if (mainMenu != null) _mainMenu = mainMenu;
            AddMainMenuButton();
            MaybeAutoOpen();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置面板入口安装失败（不影响游戏）: " + e.Message);
        }
    }

    /// <summary>主菜单按钮：插在原版「设置」按钮**前面**（玩家一眼能找到，且顺序上紧挨着设置）。</summary>
    private static void AddMainMenuButton()
    {
        var menu = _mainMenu;
        if (menu == null || !GodotObject.IsInstanceValid(menu)) return;

        var column = menu.GetNodeOrNull<Control>(ButtonColumnPath);
        if (column == null)
        {
            Logger.Log($"[CharBoss] 配置面板：主菜单里找不到 {ButtonColumnPath}，按钮没挂上（F7 仍然可用）");
            return;
        }
        if (column.HasNode(ButtonName)) return;          // 已经挂过

        CaptureTemplate(column);

        var anchor = column.GetNodeOrNull<Control>(TemplateNodeName);
        var button = NativeTextButton(MenuText, Toggle);
        if (button == null)
        {
            Logger.Log("[CharBoss] 配置面板：造不出原版样式的按钮，本次不挂（F7 仍然可用）");
            return;
        }

        button.Name = ButtonName;
        column.AddChild(button);
        ApplyText(button, MenuText);                    // 入树之后才知道真实尺寸，pivot 才对
        if (anchor != null)
        {
            try { column.MoveChild(button, anchor.GetIndex()); } catch { /* 挪不动就放最后 */ }
        }

        Logger.Log("[CharBoss] 配置面板：已把「" + MenuText + "」按钮挂到主菜单（原版同款，不依赖 BaseLib）");
    }

    /// <summary>
    /// 把原版那颗「设置」按钮**复制一份留在手里**（脱离场景树，主菜单释放了它也不受影响），
    /// 以后所有「原版同款」按钮都从它复制。
    /// </summary>
    private static void CaptureTemplate(Control column)
    {
        var source = column.GetNodeOrNull<Control>(TemplateNodeName);
        if (source == null)
        {
            // 兜底：按钮列里第一个可点的子节点
            foreach (var child in column.GetChildren())
            {
                if (child is Control { } c && c.FocusMode != Control.FocusModeEnum.None) { source = c; break; }
            }
        }
        if (source == null) return;
        if (_template != null && GodotObject.IsInstanceValid(_template)) return;

        try { _template = source.Duplicate() as Control; }
        catch (Exception e) { Logger.Log("[CharBoss] 配置面板：复制原版按钮模板失败: " + e.Message); }
    }

    /// <summary>
    /// 造一颗**与原版菜单按钮完全一致**的按钮：从模板复制（⇒ 主题/字体/字号/最小尺寸/悬停动画
    /// 全都跟原版走），再把文字换掉、把点击接到我们的回调上。
    /// 模板不可用时退回普通 `Button`（样式会差一些，但功能不丢）。
    /// </summary>
    private static Control? NativeTextButton(string text, Action pressed)
    {
        // ① 首选：复制原版模板
        var template = _template;
        if (template != null && GodotObject.IsInstanceValid(template))
        {
            try
            {
                if (template.Duplicate() is Control dup)
                {
                    dup.Connect(NClickableControl.SignalName.Released, Callable.From<NClickableControl>(_ => pressed()));
                    return dup;
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 配置面板：按模板造按钮失败，退回普通按钮: " + e.Message); }
        }

        // ② 兜底：普通 Button（至少字体按当前语言换过）
        try
        {
            var fallback = new Button
            {
                Text = text,
                Flat = true,
                Alignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(200f, 50f),
                FocusMode = Control.FocusModeEnum.All,
            };
            fallback.AddThemeFontSizeOverride("font_size", 32);
            try { fallback.ApplyLocaleFontSubstitution(FontType.Regular, ThemeConstants.Label.Font); } catch { /* 忽略 */ }
            fallback.Pressed += pressed;
            return fallback;
        }
        catch { return null; }
    }

    /// <summary>
    /// 换掉按钮上的文字（模板是「Control + 第 0 个子节点 MegaLabel」这套结构）：
    /// ① 写文字；② 按当前语言换字体（和原版 `RefreshLabel` 里做的是同一句）；
    /// ③ 把 pivot 钉在中心 —— 原版悬停放大是绕中心缩放的，pivot 留在左上角会「往右下角膨胀」。
    /// </summary>
    private static void ApplyText(Control button, string text)
    {
        Label? label = button.GetChildCount() > 0 ? button.GetChild(0) as Label : null;
        if (label == null) return;

        label.Text = text;
        try { label.ApplyLocaleFontSubstitution(FontType.Regular, ThemeConstants.Label.Font); }
        catch { /* 换不了字体也只是字体不对，不影响可点 */ }

        void FixPivot()
        {
            try { label.PivotOffset = label.Size * 0.5f; } catch { /* 忽略 */ }
        }
        FixPivot();
        try { label.Resized += FixPivot; } catch { /* 忽略 */ }
    }

    /// <summary>调试开关：DLL 同目录有 `charbosses_open_config.txt` ⇒ 主菜单出现 2 秒后自动打开面板。</summary>
    private static void MaybeAutoOpen()
    {
        if (_autoOpenArmed) return;
        var dir = System.IO.Path.GetDirectoryName(typeof(BossConfigUi).Assembly.Location);
        if (string.IsNullOrEmpty(dir)) return;
        if (!System.IO.File.Exists(System.IO.Path.Combine(dir!, AutoOpenFlagFile))) return;

        _autoOpenArmed = true;
        try
        {
            // ⚠ 不要在主菜单 `_Ready` 里立刻弹：那一帧菜单还没排过版（旧版吃过这个亏）。
            var tree = (_mainMenu as Node)?.GetTree();
            if (tree == null) return;
            tree.CreateTimer(2.0).Timeout += () =>
            {
                try
                {
                    Open();
                    Logger.Log("[CharBoss] 调试：已自动打开配置面板（" + AutoOpenFlagFile + "）");
                }
                catch (Exception e) { Logger.Log("[CharBoss] 自动打开配置面板失败: " + e.Message); }
            };
        }
        catch (Exception e) { Logger.Log("[CharBoss] 自动打开配置面板（登记）失败: " + e.Message); }
    }

    // ── 开关 ──────────────────────────────────────────────

    /// <summary>F7 / 主菜单按钮：开着就关，关着就开。</summary>
    internal static void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>面板现在是不是开着（`HotkeyRouter` 的 ESC 分支要用）。</summary>
    internal static bool IsOpen
    {
        get
        {
            var overlay = _overlay;
            if (overlay == null) return false;
            if (!GodotObject.IsInstanceValid(overlay)) { _overlay = null; return false; }
            return overlay.Visible;
        }
    }

    /// <summary>打开面板（会在树上现造一屏，读的是当前配置）。任何异常都只记日志。</summary>
    internal static void Open()
    {
        try
        {
            if (IsOpen) return;

            var host = Host();
            if (host == null)
            {
                Logger.Log("[CharBoss] 配置面板：拿不到挂载点（主菜单/场景根都没有），本次跳过");
                return;
            }

            // 老面板（如果还活着）先清掉，保证看到的是最新配置
            var stale = _overlay;
            if (stale != null && GodotObject.IsInstanceValid(stale)) stale.QueueFree();
            _overlay = null;

            var overlay = CreateOverlay();
            host.AddChild(overlay);
            _overlay = overlay;
            GrabFirstFocusable(overlay);

            Logger.Log($"[CharBoss] 配置面板已打开（自绘，不依赖 BaseLib；挂载点 {host.Name}）");
            // ★ v0.2.1552 调试自检：只有自动化用的 charbosses_open_config.txt 在时才跑（见 BossHoverPreview.DebugSelfTest）
            try { BossHoverPreview.DebugSelfTest(); } catch { /* 忽略 */ }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置面板打开失败: " + e);
            Core.CrashTrace.Problem("配置面板打开失败", e);
        }
    }

    /// <summary>关掉面板（面板是每次现造的，直接释放）。</summary>
    internal static void Close()
    {
        try
        {
            var overlay = _overlay;
            _overlay = null;
            if (overlay == null || !GodotObject.IsInstanceValid(overlay)) return;
            overlay.QueueFree();
            Logger.Log("[CharBoss] 配置面板已关闭");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 配置面板关闭失败（忽略）: " + e.Message); }
    }

    /// <summary>
    /// 面板挂哪儿：优先主菜单（和它同一张贴图/同一个缩放），主菜单不在（局内按 F7）就挂场景根。
    /// </summary>
    private static Node? Host()
    {
        var menu = _mainMenu;
        if (menu != null && GodotObject.IsInstanceValid(menu) && menu.IsInsideTree()) return menu;

        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            var root = tree?.Root;
            if (root != null && GodotObject.IsInstanceValid(root)) return root;
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── 面板本体 ──────────────────────────────────────────

    /// <summary>
    /// 全屏面板：半透明底 → 标题 → 滚动区（A1–A6 + 斗蛐蛐）→ 关闭按钮。
    ///
    /// ⚠ 两个布局要点（都是旧版踩过的坑，别再改回去）：
    ///   ① 外层 `ScrollContainer` 的**水平滚动必须关掉** —— 开着时它会按「内容比视口宽」算，
    ///      整个面板会右移、勾选框跑到屏幕外（BaseLib 时代那句「等 2 秒再推子菜单」就是它的遗迹）；
    ///   ② 关掉水平滚动后内容宽度 = 视口宽度，我们的行才有地方撑开（行内文字吃满剩余宽度）。
    /// </summary>
    private static Control CreateOverlay()
    {
        var overlay = new Control
        {
            Name = OverlayName,
            MouseFilter = Control.MouseFilterEnum.Stop,      // 挡住背景里的主菜单按钮
            ZAsRelative = true,
        };
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var dim = new ColorRect
        {
            Name = "Dim",
            Color = new Color(0.043f, 0.043f, 0.055f, 0.94f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.AddChild(dim);

        var frame = new MarginContainer { Name = "Frame" };
        frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        frame.AddThemeConstantOverride("margin_left", 80);
        frame.AddThemeConstantOverride("margin_right", 80);
        frame.AddThemeConstantOverride("margin_top", 48);
        frame.AddThemeConstantOverride("margin_bottom", 40);
        overlay.AddChild(frame);

        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 14);
        frame.AddChild(column);

        column.AddChild(ConfigWidgets.SectionHeader(TitleText));

        var scroll = new ScrollContainer
        {
            Name = "Scroll",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = true,
        };
        column.AddChild(scroll);

        var body = BossConfigPanel.Build();
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(body);

        var closeRow = new HBoxContainer
        {
            Name = "CloseRow",
            Alignment = BoxContainer.AlignmentMode.End,
        };
        // 关闭按钮也用「原版同款」（复制主菜单那颗的样式），免得面板里蹦出一颗 Godot 默认灰按钮
        Control? close = NativeTextButton(CloseText, Close);
        if (close != null)
        {
            close.Name = "CloseButton";
            closeRow.AddChild(close);
            ApplyText(close, CloseText);
        }
        column.AddChild(closeRow);

        // 焦点环把「关闭」也算进去（上/下首尾相连）⇒ 键盘玩家不会把焦点丢到背景的主菜单上
        ConfigWidgets.SetupFocusNeighbors(column);
        return overlay;
    }

    /// <summary>打开后把键盘焦点拿进面板（否则方向键会走到背景按钮上）。</summary>
    private static void GrabFirstFocusable(Node node)
    {
        try
        {
            var found = FindFirstFocusable(node);
            found?.GrabFocus();
        }
        catch { /* 焦点拿不到不算错 */ }
    }

    private static Control? FindFirstFocusable(Node? node)
    {
        if (node == null) return null;
        if (node is Control control && control.FocusMode == Control.FocusModeEnum.All) return control;
        foreach (var child in node.GetChildren())
        {
            var hit = FindFirstFocusable(child);
            if (hit != null) return hit;
        }
        return null;
    }

    // ── 文案（借原版已翻译好的串，不新增语言键）─────────────────

    /// <summary>
    /// 主菜单按钮上的字（★ v0.2.1200 变短了）。
    ///
    /// 原版那排按钮最长也就 6 个汉字（「放弃当前游戏」），而我们的列宽约 269px、字号 32
    /// ⇒ 原来那句「CharacterBosses · 设置」在中文下必然折行（截图里「设 / 置」被拆成两行）。
    /// 现在中文用「角色Boss + 设置」，其它语言用「Boss + Settings」——
    /// 下半句仍然借原版 `main_menu_ui:SETTINGS`（16 语言齐全），所以「设置/Settings/設定/…」自动跟语言走。
    /// </summary>
    private static string MenuText
    {
        get
        {
            var settings = Vanilla("main_menu_ui", "SETTINGS", "Settings");
            var lang = ConfigLoc.Language;
            bool chinese = !string.IsNullOrEmpty(lang) &&
                           lang!.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            return chinese ? "角色Boss" + settings : "Boss " + settings;
        }
    }

    /// <summary>面板标题 = `CharacterBosses · 设置`（面板里空间够，保留完整品牌名）。</summary>
    private static string TitleText => "CharacterBosses · " + Vanilla("main_menu_ui", "SETTINGS", "Settings");

    /// <summary>关闭按钮。</summary>
    private static string CloseText => Vanilla("timeline", "EPOCH_INSPECT.closeButton", "Close");

    /// <summary>取原版文案；拿不到（换语言中间态/表还没建好）就用英文兜底，绝不抛。</summary>
    private static string Vanilla(string table, string key, string fallback)
    {
        try
        {
            var loc = new LocString(table, key);
            if (!loc.Exists()) return fallback;
            var text = loc.GetFormattedText();
            return string.IsNullOrWhiteSpace(text) ? fallback : text!;
        }
        catch { return fallback; }
    }
}
