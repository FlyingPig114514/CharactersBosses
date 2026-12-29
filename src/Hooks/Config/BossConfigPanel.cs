using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.addons.mega_text;
using CharacterBosses.Core;

namespace CharacterBosses.Config;

/// <summary>
/// **本模组的配置界面 —— 纯构建器**（★ 2026-12-11 路线 B2：与 BaseLib 彻底解耦）。
///
/// 历史：2026-10-28 用户说「自绘面板和原版不契合」⇒ 当时改成继承 BaseLib 的
/// `SimpleModConfig`，让 BaseLib 的「模组配置」子菜单帮我们搭外壳。代价是**程序集里出现了
/// 一个继承 BaseLib 类型的类**，而 BaseLib 在 MLM「隔离模组加载」下会落进可卸载 ALC ⇒
/// `A non-collectible assembly may not reference a collectible assembly` 致命错误。
///
/// 现在改回来：本类**不继承任何 BaseLib 类型**，只负责「把这一屏控件画出来」：
///   · <see cref="Build"/>  造一个填满行的普通 `VBoxContainer`（谁把它塞进哪个窗口都行）；
///   · <see cref="Fill"/>   原来的 `SetupConfigUI` 正文，**逻辑一行没动**，只换了 4 个 helper 的名字
///     （`CreateSectionHeader` / `CreateDividerControl` / `CreateRawLabelControl` / `SetupFocusNeighbors`
///      → <see cref="ConfigWidgets"/> 里的同名副本）。
/// 外壳（标题 / 滚动 / 关闭按钮 / 主菜单入口 / F7）在 <see cref="BossConfigUi"/> 里。
///
/// 数据仍然存在 <see cref="BossConfig"/> 自己的 `charbosses_config.cfg` 里（**路径与键名都没动**），
/// 位置在用户数据目录（`%APPDATA%\SlayTheSpire2\mod_configs\CharacterBosses\`，见 `BossConfig.FilePath`）。
/// 之所以一直没用 BaseLib 的 .cfg 存一份：地图清单是**动态**的（装了加地图的模组会多出条目），
/// 而 BaseLib 的配置项是编译期的属性。
/// </summary>
internal sealed class BossConfigPanel
{
    /// <summary>构建期标记（这段时间里勾选框的程序化赋值不该写配置）。</summary>
    private bool _initializing;

    /// <summary>
    /// 造一屏配置界面并返回（返回的是普通 `VBoxContainer`，调用方自己决定塞进哪儿）。
    /// 每次调用都现读一遍配置 ⇒ 关掉再打开显示的是当前值。
    /// </summary>
    internal static Control Build()
    {
        var body = new VBoxContainer { Name = "BossConfigBody" };
        body.AddThemeConstantOverride("separation", 10);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        new BossConfigPanel().Fill(body);
        return body;
    }

    /// <summary>
    /// 把 A1–A6（+ 斗蛐蛐）所有行画进 <paramref name="optionContainer"/>
    /// —— 这是原来的 `SetupConfigUI`，逻辑与顺序完全不变。
    /// </summary>
    private void Fill(Control optionContainer)
    {
        try
        {
            _initializing = true;
            // 顺序 = 编号顺序 A1 → A2 → A3 → A4（用户 2026-10-29：「你这什么神秘排列顺序…
            // 把顺序调对」—— 之前 A4 是在 A1 里顺手加进去的，所以画面上的编号是 1/4/2/3）。
            // 顺序 = 标题编号顺序 A1 → A2 → A3 → A4 → A5 → A6
            // ★★ v0.2.1183（用户 2026-12-09：「本模组设置页面的顺序是乱的，A1 后面是 A6，然后是 A2」）：
            //   以前 BGM（A6）被塞在 A1 后面、共用匹配池（A2）排在它之后，A3/A4 也是倒的。
            //   现在严格按编号排；「斗蛐蛐」那一节没有编号，放最后（只有装了怪物乱斗才出现）。
            BuildMapAndBossSection(optionContainer);   // A1 · 替换的地图与 Boss 选择
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildSharePoolSection(optionContainer);    // A2 · 与原本 Boss 共用匹配池 / 一定不替换
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildNeowBlessingSection(optionContainer); // A3 · 涅奥的祝福（玩家版）
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildTelemetrySection(optionContainer);    // A4 · 本地对战数据
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildLogSection(optionContainer);          // A5 · 日志在哪里 / 一键导出
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildBgmSection(optionContainer);          // A6 · Boss 战 BGM 来源
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildBackgroundSection(optionContainer);   // A7 · Boss 战背景（v0.2.1726）
            // 用户 2026-11-08：斗蛐蛐专用的那一节，**只有装了怪物乱斗才出现**（无编号，放最后）。
            if (CricketCompat.Installed)
            {
                BuildCricketSection(optionContainer);
                optionContainer.AddChild(ConfigWidgets.Divider());
            }
            optionContainer.AddChild(InfoLabel(ConfigLoc.T("CFG_INFO_SAVED_TO") + BossConfig.DescribeConfigPath() +
                                               ConfigLoc.T("CFG_INFO_SAVED_TO_NOTE")));

            ConfigWidgets.SetupFocusNeighbors(optionContainer);

            Logger.Log($"[CharBoss] 配置界面已由自绘面板构建（容器 {optionContainer?.Name}，" +
                       $"BGM 来源 {BossConfig.DescribeBgmSource(BossConfig.BgmSource)}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置界面构建失败: " + e);
        }
        finally
        {
            _initializing = false;
        }
    }

    // ── 零件 ──────────────────────────────────────────────

    /// <summary>
    /// **一行 = 控件在左 + 文字在右（文字吃掉剩余宽度）**。自己搭 `HBoxContainer`，不用 `NConfigOptionRow`。
    ///
    /// 为什么不用 BaseLib 的 `NConfigOptionRow`：它内部是 `MarginContainer`，左右两个子节点
    /// **共用同一个矩形**、控件靠右 ⇒ 这个窗口尺寸下勾选框的落点是 `x=610..1694`（实测日志），
    /// 乘上实际显示缩放就跑出屏幕了 —— **勾选框完全看不见**（用户 2026-10-28 反复反馈；
    /// 别的模组的 BaseLib 配置页也一样看不见，拿「崩坠」「意图状态机」的页签对照过）。
    ///
    /// ⚠ 排版还有个坑：`CreateRawLabelControl` 造出来的 `MegaRichTextLabel` **最小宽度只有 1px**、
    /// 高度是 0。放在 `HBoxContainer` 里（不像 MarginContainer 会拉伸子节点）如果不给
    /// `ExpandFill`，文字宽度就只剩 1px ⇒ **整行什么都看不见**（实测）。所以这里让**文字**
    /// 吃满剩余宽度、控件固定放最左边 —— 控件永远在屏幕里，文字也正常显示。
    ///
    /// 另外两个坑（都实测过，别再踩）：
    ///   ① `NTickbox` 的初值必须在 `_Ready` 里设，而且 `_Ready` 里**不能**调 `base._Ready()`
    ///      （原版直接抛 `Don't call base._Ready()! Call ConnectSignals() instead.`）；
    ///   ② 每次点击都要**现读配置**再取反，别把构建时的状态捕进闭包
    ///      （旧面板因此「关掉以后开不回来」）。
    /// </summary>
    private static HBoxContainer AddInlineRow(Control container, Control control, Control label, string rowName)
    {
        var row = new HBoxContainer
        {
            Name = rowName,
            CustomMinimumSize = new Vector2(0f, 64f),
        };
        row.AddThemeConstantOverride("separation", 18);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(control);
        row.AddChild(label);
        container.AddChild(row);
        return row;
    }

    /// <summary>
    /// 行内文字标签。
    /// ⚠ `ConfigWidgets.CreateRawLabelControl` 造出来的 `MegaRichTextLabel` **高度是 0**
    /// （`AutoSizeEnabled=false`），不给最小高度就**整块不画**（实测：文字全消失、只剩分割线）。
    /// BaseLib 的 `NConfigOptionRow` 也是内部给 label 设了 `CustomMinimumSize(0,64)` 才显示的。
    /// </summary>
    private static MegaRichTextLabel RowLabel(string text, int fontSize = 28)
    {
        return ConfigWidgets.RowLabelControl(text, fontSize);
    }

    /// <summary>说明性小字（不是行内控件那一列，用 FitContent 让它自己长高）。</summary>
    private static MegaRichTextLabel InfoLabel(string text, int fontSize = 24)
    {
        return ConfigWidgets.InfoLabelControl(text, fontSize);
    }

    // ── A1：要替换的地图 ──────────────────────────────────

    private void BuildMapAndBossSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A1_TITLE")));

        // ★★ v0.2.1180（用户 2026-12-09）：「让装载该模组时 A1 也被接管」——
        //   装了工坊「自定义 Boss 池 (BossPool)」时，每一幕抽谁由它的池子决定（见 Core/BossPoolCompat），
        //   所以 A1 这一整节（地图勾选 + 每张图的 Boss 勾选）**不再生效**。这里在最上面直接说清楚，
        //   免得玩家以为改这里还有用；勾选值本身保留，卸载 BossPool 后立刻恢复作用。
        if (Core.BossPoolCompat.Installed)
        {
            container.AddChild(InfoLabel(
                ConfigLoc.T("CFG_BODY_TAKEOVER") +
                ConfigLoc.T("CFG_A1_BODY_TAKEOVER_2") +
                ConfigLoc.T("CFG_A1_BODY_TAKEOVER_3")));
        }

        container.AddChild(InfoLabel(
            ConfigLoc.T("CFG_A1_BODY_L1") +
            ConfigLoc.T("CFG_A1_BODY_L2") +
            ConfigLoc.T("CFG_A1_BODY_L3") +
            ConfigLoc.T("CFG_A1_BODY_L4") +
            ConfigLoc.T("CFG_A1_BODY_L5") +
            ConfigLoc.T("CFG_A1_BODY_L6") +
            ConfigLoc.T("CFG_A1_BODY_L7") +
            ConfigLoc.T("CFG_A1_BODY_L8")));

        List<BossConfig.MapInfo>[] maps;
        try { maps = BossConfig.MapsByAct(); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置界面：列地图失败: " + e.Message);
            container.AddChild(InfoLabel(ConfigLoc.T("CFG_MAPLIST_FAIL")));
            return;
        }

        string[] actTitles = { ConfigLoc.T("CFG_ACT_1"), ConfigLoc.T("CFG_ACT_2"), ConfigLoc.T("CFG_ACT_3") };
        // ★★ v0.2.1548（用户 2026-12-22）：「在 A1 那一大堆 Boss 前面加一行框：**强韧敌人（进阶 8）/
        //   致命敌人（进阶 9）/ 恐惧**，点右边的会自动勾选左边的（进阶 9 相当于包含进阶 8，恐惧把他们都包含），
        //   格式类似 [☐ 文字 ☐ 文字]；**只影响下面那些 Boss 的意图状态机的显示**，不影响游戏和模组的实际设置。」
        AddPreviewDifficultyRow(container);
        bool any = false;
        for (int act = 0; act < maps.Length; act++)
        {
            if (maps[act] == null || maps[act].Count == 0) continue;
            any = true;
            container.AddChild(InfoLabel("[b]" + actTitles[act] + "[/b]"));
            foreach (var map in maps[act]) AddMapWithPicks(container, act, map);
        }
        if (!any) container.AddChild(InfoLabel(ConfigLoc.T("CFG_MAPLIST_EMPTY")));
    }

    /// <summary>
    /// ★★ v0.2.1548：A1 最上面那一行「**预览难度**」框 —— 强韧敌人（进阶 8）/ 致命敌人（进阶 9）/ 恐惧。
    ///
    /// 用户 2026-12-22 口径：
    ///   · 「在 A1 那一大堆 Boss 前面加一行框，格式类似 [☐ 文字 ☐ 文字]」；
    ///   · 「**点右边的会自动勾选左边的**（因为进阶 9 相当于包含进阶 8 的内容，恐惧把他们都包含）」；
    ///   · 「**只影响下面那些 Boss 的意图状态机的显示**，不影响你游戏和模组的实际设置」。
    ///
    /// ⇒ 这三个框**不写配置**（`BossConfig` 一个字都不碰），只改
    ///   <see cref="BossHoverPreview.DisplayAscension"/> / <see cref="BossHoverPreview.DisplayDread"/>，
    ///   悬停预览建图时用它们顶掉「本局进阶 / 本局是否恐惧」。
    /// </summary>
    private void AddPreviewDifficultyRow(Control container)
    {
        try
        {
            var row = new HBoxContainer { Name = "PreviewDifficultyRow" };
            row.AddThemeConstantOverride("separation", 30);
            row.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

            var boxTough = new CheckBoxButton();
            var boxDeadly = new CheckBoxButton();
            var boxDread = new CheckBoxButton();
            const float boxSize = 44f;
            boxTough.Setup(BossHoverPreview.DisplayAscension >= 8, boxSize);
            boxDeadly.Setup(BossHoverPreview.DisplayAscension >= 9 && !BossHoverPreview.DisplayDread, boxSize);
            boxDread.Setup(BossHoverPreview.DisplayDread, boxSize);

            bool syncing = false;
            void Apply()
            {
                bool dread = boxDread.ButtonPressed;
                bool deadly = boxDeadly.ButtonPressed || dread;
                bool tough = boxTough.ButtonPressed || deadly;
                BossHoverPreview.DisplayDread = dread;
                BossHoverPreview.DisplayAscension = dread ? 10 : deadly ? 9 : tough ? 8 : 0;
            }
            void Sync()
            {
                if (syncing) return;
                syncing = true;
                try
                {
                    // 右边勾上 ⇒ 左边全勾上；左边取消 ⇒ 右边全取消（右边包含左边）
                    if (boxDread.ButtonPressed) { boxDeadly.SetSilently(true); boxTough.SetSilently(true); }
                    else if (boxDeadly.ButtonPressed) { boxTough.SetSilently(true); }
                    if (!boxTough.ButtonPressed)
                    {
                        if (boxDeadly.ButtonPressed) boxDeadly.SetSilently(false);
                        if (boxDread.ButtonPressed) boxDread.SetSilently(false);
                    }
                    Apply();
                }
                finally { syncing = false; }
            }

            boxTough.OnChanged = _ => Sync();
            boxDeadly.OnChanged = _ => Sync();
            boxDread.OnChanged = _ => Sync();

            row.AddChild(MakePreviewBox(boxTough, ConfigLoc.T("CFG_PREVIEW_TOUGH")));
            row.AddChild(MakePreviewBox(boxDeadly, ConfigLoc.T("CFG_PREVIEW_DEADLY")));
            row.AddChild(MakePreviewBox(boxDread, ConfigLoc.T("CFG_PREVIEW_DREAD")));
            row.AddChild(InfoLabel(ConfigLoc.T("CFG_PREVIEW_HINT")));
            container.AddChild(row);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置界面：预览难度那一行挂载失败（忽略）: " + e.Message);
        }
    }

    /// <summary>「☐ 文字」一对（图 2 那个格式）。</summary>
    private static Control MakePreviewBox(CheckBoxButton box, string text)
    {
        var cell = new HBoxContainer { Name = "PreviewDifficultyCell" };
        try { cell.AddThemeConstantOverride("separation", 8); } catch { /* 忽略 */ }
        cell.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        cell.AddChild(box);

        var label = ConfigWidgets.CreateRawLabelControl(text, 26);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.FitContent = true;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.CustomMinimumSize = new Vector2(0f, 44f);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        cell.AddChild(label);
        return cell;
    }

    // ── A2：与原本 Boss 共用匹配池 / 一定不替换（用户 2026-10-29 / 2026-12-03） ────

    /// <summary>这三行互相联动（互斥），改一行要把另外两行的状态文字也刷一遍。</summary>
    private MegaRichTextLabel? _sharePoolLabel;
    private MegaRichTextLabel? _asc10SplitLabel;
    private MegaRichTextLabel? _neverReplaceLabel;

    // ⚠ 这三行原来是 `const string` —— 现在文案要过 ConfigLoc.T() 查表，`const` 不允许方法调用。
    //   用**表达式体属性**（每次现取）而不是 `static readonly`：静态初始化可能早于 LocManager 就绪，
    //   那样会**永久锁成英文**（readonly 只算一次）。
    private static string SharePoolHead => ConfigLoc.T("CFG_ROW_SHARE_POOL");
    private static string Asc10SplitHead => ConfigLoc.T("CFG_ROW_ASC10_SPLIT");
    private static string NeverReplaceHead => ConfigLoc.T("CFG_ROW_NEVER_REPLACE");

    /// <summary>三行互斥 ⇒ 任何一行变了就把三行都重画。</summary>
    private void RefreshPoolRows()
    {
        try { if (_sharePoolLabel != null) _sharePoolLabel.Text = StateText2(SharePoolHead, BossConfig.SharePool); } catch { /* 纯显示 */ }
        try { if (_asc10SplitLabel != null) _asc10SplitLabel.Text = StateText3(Asc10SplitHead, BossConfig.Asc10Act3OneEachRaw); } catch { /* 纯显示 */ }
        try
        {
            if (_neverReplaceLabel != null)
                _neverReplaceLabel.Text = StateTextSimple(NeverReplaceHead, BossConfig.NeverReplace);
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// A2 区块（原来是 A4）。三行**互斥**：
    ///   · 共用匹配池（按种子从「原版 Boss / 角色 Boss」里抽一个）
    ///   · 进阶 10 第三幕固定「一场原本 + 一场角色」（需要上面那项开着）
    ///   · **角色 Boss 一定不替换原本的 Boss**（用户 2026-12-03；默认关，与上面两项互斥）
    /// </summary>
    private void BuildSharePoolSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A2_TITLE")));

        // ★★ v0.2.1184（用户 2026-12-09：「A2 在装 boss 池时也应该注明被接管吧」）：
        //   和 A1 一样给一条**醒目横幅**（以前只有段落末尾一句灰字，很容易漏看）。
        if (Core.BossPoolCompat.Installed)
        {
            container.AddChild(InfoLabel(
                ConfigLoc.T("CFG_BODY_TAKEOVER") +
                ConfigLoc.T("CFG_A2_BODY_TAKEOVER_2") +
                ConfigLoc.T("CFG_A2_BODY_TAKEOVER_3")));
        }

        container.AddChild(InfoLabel(ConfigLoc.T("CFG_A2_BODY_L1") +
                                     ConfigLoc.T("CFG_A2_BODY_L2") +
                                     ConfigLoc.T("CFG_A2_BODY_L3") +
                                     ConfigLoc.T("CFG_A2_BODY_L4") +
                                     ConfigLoc.T("CFG_A2_BODY_L5") +
            ConfigLoc.T("CFG_A2_BODY_L6") +
            ConfigLoc.T("CFG_A2_BODY_L7") +
            ConfigLoc.T("CFG_A2_BODY_L8")));
        AddSharePoolRow(container);
        AddAsc10SplitRow(container);
        AddNeverReplaceRow(container);
    }

    /// <summary>A2 一行：勾选框 + 文字 + 当前状态。</summary>
    private void AddSharePoolRow(Control container)
    {
        bool enabled = BossConfig.SharePool;

        var label = RowLabel(StateText2(SharePoolHead, enabled));
        _sharePoolLabel = label;

        var box = new CheckBoxButton();
        box.Setup(enabled);
        box.OnChanged = on =>
        {
            BossConfig.SetSharePool(on);
            // 互斥：开了共用匹配池 ⇒ 关掉「一定不替换」
            if (on && BossConfig.NeverReplace) BossConfig.SetNeverReplace(false);
            RefreshPoolRows();
        };

        AddInlineRow(container, box, label, "SharePoolRow");
    }

    /// <summary>
    /// A2 的子项（用户 2026-10-29 追加）：**进阶 10 第三幕固定「一场原本 Boss + 一场角色 Boss」**。
    /// 需要混匹开启才生效 —— 混匹关着的时候这一行只显示说明文字（勾上也暂不生效）。
    /// </summary>
    private void AddAsc10SplitRow(Control container)
    {
        bool raw = BossConfig.Asc10Act3OneEachRaw;

        var label = RowLabel(StateText3(Asc10SplitHead, raw));
        _asc10SplitLabel = label;

        var box = new CheckBoxButton();
        box.Setup(raw);
        box.OnChanged = on =>
        {
            BossConfig.SetAsc10Act3OneEach(on);
            if (on && BossConfig.NeverReplace) BossConfig.SetNeverReplace(false);
            RefreshPoolRows();
        };

        AddInlineRow(container, box, label, "Asc10SplitRow");
    }

    /// <summary>
    /// A2 的第三项（用户 2026-12-03）：「**角色 Boss 一定不会替换原本的 Boss**」。
    /// 默认关；打开后模块的其它功能照常，只是这一局里所有幕的 Boss 都保持原版。
    /// 与上面两项互斥（打开它会顺手把上面两项关掉）。
    /// </summary>
    private void AddNeverReplaceRow(Control container)
    {
        bool enabled = BossConfig.NeverReplace;

        var label = RowLabel(StateTextSimple(NeverReplaceHead, enabled));
        _neverReplaceLabel = label;

        var box = new CheckBoxButton();
        box.Setup(enabled);
        box.OnChanged = on =>
        {
            BossConfig.SetNeverReplace(on);
            RefreshPoolRows();
        };

        AddInlineRow(container, box, label, "NeverReplaceRow");
    }

    /// <summary>
    // ── B1 · 斗蛐蛐 ───────────────────────────────────────

    /// <summary>
    /// B1：斗蛐蛐专用的几项（用户 2026-11-08）。
    /// **只有装了怪物乱斗（CricketFightMod）才显示这一节**，否则整个不出现。
    /// </summary>
    private void BuildCricketSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_B1_TITLE")));
        container.AddChild(InfoLabel(
            ConfigLoc.T("CFG_B1_BODY_L1") +
            ConfigLoc.T("CFG_B1_BODY_L2") +
            ConfigLoc.T("CFG_B1_BODY_L3") +
            ConfigLoc.T("CFG_B1_BODY_L4")));

        AddNumberRow(container, "CricketFontRow", BossConfig.CricketPanelFontSize, 9, 28, 1,
            v => BossConfig.CricketPanelFontSize = v,
            v => ConfigLoc.T("CFG_ROW_FONT_SIZE").Replace("{v}", v.ToString()));

        AddToggleRow(container, "CricketFxRow", BossConfig.CricketFxEnabled,
            ConfigLoc.T("CFG_ROW_CRICKET_FX"),
            v => BossConfig.CricketFxEnabled = v);

        AddNumberRow(container, "CricketFlyRow", BossConfig.CricketFxFlyMs, 80, 600, 20,
            v => BossConfig.CricketFxFlyMs = v,
            v => ConfigLoc.T("CFG_ROW_ANIM_FLY").Replace("{v}", v.ToString()));

        AddNumberRow(container, "CricketHoldRow", BossConfig.CricketFxHoldMs, 0, 600, 20,
            v => BossConfig.CricketFxHoldMs = v,
            v => ConfigLoc.T("CFG_ROW_ANIM_HOLD").Replace("{v}", v.ToString()));

        AddNumberRow(container, "CricketFadeRow", BossConfig.CricketFxFadeMs, 60, 500, 20,
            v => BossConfig.CricketFxFadeMs = v,
            v => ConfigLoc.T("CFG_ROW_ANIM_FADE").Replace("{v}", v.ToString()));

        AddToggleRow(container, "CricketOstyFlipRow", BossConfig.CricketOstyFlip,
            ConfigLoc.T("CFG_ROW_CRICKET_OSTY_FLIP"),
            v => BossConfig.CricketOstyFlip = v);
    }

    /// <summary>B1 的一行数字：左边 [−][+]，右边说明 + 当前值。</summary>
    private void AddNumberRow(Control container, string rowName, int value, int min, int max, int step,
                              Action<int> setter, Func<int, string> describe)
    {
        int current = Math.Clamp(value, min, max);
        var label = RowLabel(describe(current));

        var ctl = new HBoxContainer { Name = rowName };
        ctl.AddThemeConstantOverride("separation", 10);

        var minus = new Button { Text = "−", CustomMinimumSize = new Vector2(46, 36) };
        var plus = new Button { Text = "+", CustomMinimumSize = new Vector2(46, 36) };
        ctl.AddChild(minus);
        ctl.AddChild(plus);

        minus.Pressed += () =>
        {
            current = Math.Clamp(current - step, min, max);
            setter(current);
            try { label.Text = describe(current); } catch { /* 改字失败不影响功能 */ }
        };
        plus.Pressed += () =>
        {
            current = Math.Clamp(current + step, min, max);
            setter(current);
            try { label.Text = describe(current); } catch { /* 改字失败不影响功能 */ }
        };

        AddInlineRow(container, ctl, label, rowName + "Inline");
    }

    /// <summary>通用开关的状态文字（就是「开关」两个字，不带任何某一项专用的尾巴）。</summary>
    private static string StateTextSimple(string head, bool enabled)
        => head + (enabled
            ? ConfigLoc.T("CFG_STATE_ON")
            : ConfigLoc.T("CFG_STATE_OFF"));

    /// <summary>B1 的一行开关：勾选框 + 说明。</summary>
    private void AddToggleRow(Control container, string rowName, bool value, string head, Action<bool> setter)
        => AddToggleRowWithBox(container, rowName, value, head, setter);

    /// <summary>同一行开关，但把勾选框返回出去（子开关要按主开关门控时用）。</summary>
    private CheckBoxButton AddToggleRowWithBox(Control container, string rowName, bool value, string head,
                                               Action<bool> setter,
                                               Func<string, bool, string>? format = null)
    {
        // ★ v0.2.1023（玩家截图：A8 两行后面出现了「关（一定是角色 Boss）」）：
        //   以前这里一律用 `StateText2` —— 那是 **A4「混匹」专用**的文案（关 = 一定是角色 Boss）。
        //   通用开关必须用 `StateTextSimple`，否则尾巴写串。原来是 A4 专用尾巴，现在按需传 formatter。
        var fmt = format ?? StateTextSimple;
        var label = RowLabel(fmt(head, value));
        var box = new CheckBoxButton();
        box.Setup(value);
        box.OnChanged = on =>
        {
            setter(on);
            try { label.Text = fmt(head, on); } catch { /* 改字失败不影响功能 */ }
        };
        AddInlineRow(container, box, label, rowName + "Inline");
        return box;
    }

    /// <summary>
    /// A8（用户 2026-11-30）：「**涅奥的祝福**」玩家版的两个开关。
    ///
    ///   · 主开关：让它在涅奥的**第三个先古选项（代价先古）**那一池里参与随机
    ///     （和华美发束 / 诅咒珍珠这些「有代价」的先古遗物同池，不保证每局都有）；
    ///   · 子开关（主开关关闭时不可用）：第三个先古遗物**必定**是「涅奥的祝福」。
    ///
    /// 联机**以房主为准**；旧的文件开关 `charbosses_neow_relic.txt` 仍然兼容（任一开启即生效）。
    /// </summary>
    private void BuildNeowBlessingSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A3_TITLE")));
        container.AddChild(InfoLabel(
            ConfigLoc.T("CFG_A3_BODY_L1") +
            ConfigLoc.T("CFG_A3_BODY_L2") +
            ConfigLoc.T("CFG_A3_BODY_L3") +
            ConfigLoc.T("CFG_A3_BODY_L4") +
            ConfigLoc.T("CFG_A3_BODY_L5")));

        CheckBoxButton? child = null;
        Action syncChild = null;

        var master = AddToggleRowWithBox(container, "NeowBlessingRow", BossConfig.NeowBlessingPlayer,
            ConfigLoc.T("CFG_ROW_NEOW_BLESSING"),
            v =>
            {
                BossConfig.NeowBlessingPlayer = v;
                try { syncChild?.Invoke(); } catch { /* 忽略 */ }
            });

        child = AddToggleRowWithBox(container, "NeowBlessingAlwaysRow", BossConfig.NeowBlessingPlayerAlways,
            ConfigLoc.T("CFG_ROW_NEOW_BLESSING_FORCE"),
            v =>
            {
                if (!BossConfig.NeowBlessingPlayer) return;      // 主开关关着：子开关无效
                BossConfig.NeowBlessingPlayerAlways = v;
            });

        syncChild = () =>
        {
            bool on = BossConfig.NeowBlessingPlayer;
            try { if (child != null) child.Modulate = new Color(1f, 1f, 1f, on ? 1f : 0.45f); } catch { /* 忽略 */ }
        };
        try { syncChild(); } catch { /* 忽略 */ }

        try { NeowBlessingToggle.LogState(); } catch { /* 忽略 */ }
    }

    /// A5（用户 2026-10-30 新增）：**本地对战数据记录**，默认关。
    /// 打开 = 知情同意：只把「我们的 Boss 战结果」与「我们自己的报错行」写进本机文件，
    /// 不联网、不收集身份信息。想帮作者就把文件发出去。
    /// </summary>
    private void BuildTelemetrySection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A4_TITLE")));
        container.AddChild(InfoLabel(
            ConfigLoc.T("CFG_A4_BODY_L1") +
            ConfigLoc.T("CFG_A4_BODY_L2") +
            ConfigLoc.T("CFG_A4_BODY_L3") +
            ConfigLoc.T("CFG_A4_BODY_L4") +
            ConfigLoc.T("CFG_INFO_LOCAL_FILE") + CharacterBosses.Core.Telemetry.DescribePath() + "\n" +
            ConfigLoc.T("CFG_A4_BODY_L5") +
            ConfigLoc.T("CFG_A4_BODY_L6")));
        AddTelemetryRow(container);
        AddTelemetryUploadRow(container);
        AddTelemetryExportRow(container);
    }

    /// <summary>
    /// A6 一行：**要不要把数据上传给作者**（用户 2026-10-30：「不上传我怎么平衡」）。
    /// 只有在作者（模组配置里）填了收集端点时才可能打开；没填就只在本机记录。
    /// </summary>
    private void AddTelemetryUploadRow(Control container)
    {
        bool configured = BossConfig.AnyUploadEndpoint;
        bool enabled = BossConfig.TelemetryUpload;
        string head = ConfigLoc.T("CFG_ROW_TELEMETRY_UPLOAD");

        string State() => head + (!configured
            ? ConfigLoc.T("CFG_STATE_UPLOAD_NO_ENDPOINT")
            : enabled
                ? ConfigLoc.T("CFG_STATE_UPLOAD_ON")
                : ConfigLoc.T("CFG_STATE_UPLOAD_OFF"));

        var label = RowLabel(State());

        var box = new CheckBoxButton();
        box.Setup(enabled);
        box.OnChanged = on =>
        {
            BossConfig.SetTelemetryUpload(on);
            try { label.Text = State(); } catch { /* 改字失败不影响功能 */ }
        };

        AddInlineRow(container, box, label, "TelemetryUploadRow");
    }

    /// <summary>「把数据文件复制到桌面」——不想自动上传的玩家可以手动发给作者。</summary>
    private void AddTelemetryExportRow(Control container)
    {
        string head = ConfigLoc.T("CFG_ROW_TELEMETRY_EXPORT");

        var label = RowLabel(head);

        var box = new CheckBoxButton();
        box.Setup(false);
        box.OnChanged = on =>
        {
            try { box.Setup(false); } catch { /* 忽略 */ }
            if (!on) return;
            var path = CharacterBosses.Core.Telemetry.ExportToDesktop();
            try
            {
                label.Text = path == null
                    ? head + ConfigLoc.T("CFG_STATE_EXPORT_NO_DATA")
                    : head + ConfigLoc.T("CFG_STATE_EXPORTED");
            }
            catch { /* 忽略 */ }
        };

        AddInlineRow(container, box, label, "TelemetryExportRow");
    }

    /// <summary>A5 一行：开关 + 状态文字。</summary>
    private void AddTelemetryRow(Control container)
    {
        bool enabled = BossConfig.TelemetryEnabled;
        string head = ConfigLoc.T("CFG_ROW_TELEMETRY_RECORD");

        var label = RowLabel(head + (enabled
            ? ConfigLoc.T("CFG_STATE_TELEMETRY_ON")
            : ConfigLoc.T("CFG_STATE_TELEMETRY_OFF")));

        var box = new CheckBoxButton();
        box.Setup(enabled);
        box.OnChanged = on =>
        {
            BossConfig.SetTelemetry(on);
            try
            {
                label.Text = head + (on
                    ? ConfigLoc.T("CFG_STATE_TELEMETRY_ON")
                    : ConfigLoc.T("CFG_STATE_TELEMETRY_OFF"));
            }
            catch { /* 改字失败不影响功能 */ }
        };

        AddInlineRow(container, box, label, "TelemetryRow");
    }

    /// <summary>
    /// **A7 · 日志在哪里 + 一键导出**（v0.2.978，用户 2026-11-27：
    /// 「设置里加一个。手机端的日志会导到哪里？在设置那里写一下手机/电脑日志会保存到哪里，方便玩家找到发给我」）。
    ///
    /// 两件事：
    ///   ① 把**本机实测的日志文件夹绝对路径**直接印在设置页上（PC / 手机各自不同，
    ///      所以绝不写死 —— 一律现算 `SafeLogPatch.LogPath` 的目录，玩家照着找就行）；
    ///   ② 一颗 **「导出」按钮** —— 手机没有键盘、按不了 F8，这是手机玩家的唯一入口；
    ///      点完把**结果（行数 + txt 路径 + zip 路径）**直接显示在按钮下面那块文字里，
    ///      玩家不用会看日志也能知道要发哪个文件。
    ///
    /// ⚠ BaseLib 排版那两个坑（见 <see cref="AddInlineRow"/> / <see cref="InfoLabel"/> 的注释）：
    ///   行内控件用普通 `Button`（有文字就一定画得出来）、说明文字用 `InfoLabel`（`FitContent`，自己长高）。
    /// </summary>
    private void BuildLogSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A5_TITLE")));
        container.AddChild(InfoLabel(LogWhereText()));
        BuildLogExportRow(container);

        try
        {
            Logger.Log($"[CharBoss] 配置界面：A7 日志区已构建（日志目录 {RecentLogDumper.LogDirectory()}）");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 「日志存在哪儿」那段说明（内容按本机是电脑还是手机分开写）。
    ///
    /// ★ v0.2.979（用户 2026-11-27：「你这个写的怎么是我电脑上的路径，这不能让玩家看吧」）：
    ///   路径是**运行时**在这台机器上算出来的（不是写死的），但**屏幕上绝不出现用户名** ——
    ///   一律过 <see cref="PathDisplay.Mask"/>，把 `C:\Users\&lt;名字&gt;\AppData\Roaming` 换成 `%APPDATA%`。
    ///   玩家照样能照着找（Win+R 粘 `%APPDATA%\SlayTheSpire2\logs` 就能打开），截图发出去也不会漏自己的名字。
    /// </summary>
    private static string LogWhereText()
    {
        string dir;
        try { dir = RecentLogDumper.LogDirectoryFriendly(); }
        catch { dir = "%APPDATA%\\SlayTheSpire2\\logs"; }

        // ★ v0.2.1105：导出物（txt / 报告包）的落点**可能和日志目录不同**（手机上是公开的下载目录），
        //   所以这里两条都印出来 —— 以前只印日志目录，手机玩家照着找永远找不到 zip。
        string exportDir;
        try { exportDir = RecentLogDumper.ReportDirectoryFriendly(); }
        catch { exportDir = dir; }

        bool mobile;
        try { mobile = LogLoudness.IsMobile; }
        catch { mobile = false; }

        var sb = new System.Text.StringBuilder();
        if (mobile)
        {
            sb.Append(ConfigLoc.T("CFG_A5_BODY_MOBILE_HEAD"));
            sb.Append(dir).Append('\n');
        }
        else
        {
            sb.Append(ConfigLoc.T("CFG_A5_BODY_PC_HEAD"));
            sb.Append(dir).Append('\n');
        }

        sb.Append(ConfigLoc.T("CFG_A5_BODY_MODLOG"));
        if (!string.Equals(exportDir, dir, StringComparison.Ordinal))
        {
            sb.Append(ConfigLoc.T("CFG_A5_BODY_EXPORT_DIR")).Append(exportDir).Append('\n');
        }
        sb.Append(ConfigLoc.T("CFG_A5_BODY_RECENT"));
        sb.Append(ConfigLoc.T("CFG_A5_BODY_REPORT") +
                  ConfigLoc.T("CFG_A5_BODY_SEND_THIS"));

        if (mobile)
        {
            sb.Append(ConfigLoc.T("CFG_A5_BODY_MOBILE_HINT"));
            sb.Append(ConfigLoc.T("CFG_A5_BODY_MOBILE_COPY"));
            sb.Append(ConfigLoc.T("CFG_A5_BODY_ANDROID_NOTE_1")
                      + ConfigLoc.T("CFG_A5_BODY_ANDROID_NOTE_2"));
        }
        else
        {
            sb.Append(ConfigLoc.T("CFG_A5_BODY_PC_HINT"));
            sb.Append(ConfigLoc.T("CFG_A5_BODY_PC_WINR"));
            sb.Append(ConfigLoc.T("CFG_A5_BODY_PC_F8"));
        }

        return sb.ToString();
    }

    /// <summary>「导出」按钮那一行 + 结果文字（结果里带绝对路径，玩家照着去找文件）。</summary>
    private void BuildLogExportRow(Control container)
    {
        // 原来是 `const string head = "..."` —— ConfigLoc.T() 是方法调用，不能是 const（局部用 string 即可）。
        string head = ConfigLoc.T("CFG_ROW_EXPORT_LOGS");

        var label = RowLabel(head);

        var button = new Button
        {
            Text = ConfigLoc.T("CFG_BTN_EXPORT"),
            CustomMinimumSize = new Vector2(110, 44),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.All,
        };

        var result = InfoLabel(ConfigLoc.T("CFG_STATE_EXPORT_NONE"));

        // ★ v0.2.1105（玩家 2026-12-05：「我没有权限访问」）：手机上文件可能根本拿不出来
        //   ⇒ 再加一颗「复制到剪贴板」，粘到 QQ / 微信 就能发，完全不依赖文件系统权限。
        var copyButton = new Button
        {
            Text = ConfigLoc.T("CFG_BTN_COPY"),
            CustomMinimumSize = new Vector2(190, 44),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.All,
        };

        button.Pressed += () =>
        {
            // Dump() 内部全包了 try/catch，这里再兜一层：按钮回调抛异常会打断整页 UI
            try
            {
                string summary = CharacterBosses.Core.RecentLogDumper.Dump();
                try { label.Text = head + ConfigLoc.T("CFG_STATE_EXPORTED"); } catch { /* 忽略 */ }
                result.Text = summary;
            }
            catch (Exception e)
            {
                try { result.Text = ConfigLoc.T("CFG_ERR_EXPORT_FAIL") + e.Message; } catch { /* 忽略 */ }
            }
        };

        copyButton.Pressed += () =>
        {
            try
            {
                result.Text = CharacterBosses.Core.RecentLogDumper.CopyToClipboard();
                try { label.Text = head + ConfigLoc.T("CFG_STATE_COPIED"); } catch { /* 忽略 */ }
            }
            catch (Exception e)
            {
                try { result.Text = ConfigLoc.T("CFG_ERR_COPY_FAIL") + e.Message; } catch { /* 忽略 */ }
            }
        };

        var buttons = new HBoxContainer { Name = "LogExportButtons" };
        buttons.AddThemeConstantOverride("separation", 12);
        buttons.AddChild(button);
        buttons.AddChild(copyButton);

        AddInlineRow(container, buttons, label, "LogExportRow");
        container.AddChild(result);
    }

    /// <summary>A4 的状态文字。
    /// ⚠ 用户 2026-10-29：「你这描述怎么前后矛盾？不勾应该是一定是角色 boss」
    /// —— 以前关的时候写成「勾了就一定是角色 Boss」，正好说反了。现在：
    ///   不勾 = **一定是角色 Boss**（就是完全替换）；勾上 = 原版 Boss 与角色 Boss 混抽。
    /// </summary>
    private static string StateText2(string head, bool enabled)
        => head + (enabled
            ? ConfigLoc.T("CFG_STATE_SHARE_POOL_ON")
            : ConfigLoc.T("CFG_STATE_SHARE_POOL_OFF"));

    /// <summary>A4 子项的状态文字：混匹没开时明确写「暂不生效」。</summary>
    private static string StateText3(string head, bool enabled)
    {
        string state = enabled
            ? ConfigLoc.T("CFG_STATE_ASC10_ON")
            : ConfigLoc.T("CFG_STATE_ASC10_OFF");
        if (!BossConfig.SharePool)
        {
            state += ConfigLoc.T("CFG_STATE_ASC10_NEEDS_SHARE_POOL");
        }
        return head + state;
    }


    /// <summary>行文字 + 当前状态（文字里也写一遍：万一图没加载出来，还能看出开关）。</summary>
    private static string StateText(string head, bool enabled)
        => head + (enabled ? ConfigLoc.T("CFG_STATE_MAP_REPLACED") : ConfigLoc.T("CFG_STATE_MAP_KEEP_VANILLA"));

    /// <summary>
    /// **能打勾的方框** —— 直接用游戏自己的两张勾选框贴图：
    /// `res://images/atlases/ui_atlas.sprites/checkbox_ticked.tres` / `checkbox_unticked.tres`
    /// （就是 `res://scenes/ui/tickbox.tscn` 里用的那两张，也就是原版设置界面里那个方框）。
    ///
    /// 为什么不用原版的 `NTickbox` / BaseLib 的 `NConfigTickbox`：
    ///   · `new NTickbox()` **没有视觉子节点**（`_imageContainer` / `_tickedImage` / `_notTickedImage`
    ///     都来自场景），`ConnectSignals()` 在里面直接空引用 ⇒ 画面上**一个像素都不出**（实测多轮）；
    ///   · `NConfigTickbox.Initialize` 需要一个编译期的 `PropertyInfo`，而我们的地图清单是**动态**的；
    ///   · 而且 BaseLib 的 `NConfigOptionRow` 把控件排在行尾，这个窗口尺寸下控件落在屏幕外
    ///     （实测 x=610..1694），根本点不到。
    /// 用一颗普通的 `Button`（`Flat` + 两张贴图切换）就没有这些坑：一定是原版那张图、
    /// 一定在屏幕里、点击一定生效（`Toggled` 是引擎派发的原生信号）。
    /// </summary>
    private sealed class CheckBoxButton : Button
    {
        private const string TickedTexPath = "res://images/atlases/ui_atlas.sprites/checkbox_ticked.tres";
        private const string UntickedTexPath = "res://images/atlases/ui_atlas.sprites/checkbox_unticked.tres";

        internal Action<bool>? OnChanged;

        private Texture2D? _ticked;
        private Texture2D? _unticked;

        internal void Setup(bool initial, float size = 64f)
        {
            ToggleMode = true;
            Flat = true;
            Text = string.Empty;
            CustomMinimumSize = new Vector2(size, size);
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            FocusMode = Control.FocusModeEnum.All;

            try { _ticked = ResourceLoader.Load<Texture2D>(TickedTexPath); }
            catch (Exception e) { Logger.Log("[CharBoss] 勾选框贴图（已勾）加载失败: " + e.Message); }
            try { _unticked = ResourceLoader.Load<Texture2D>(UntickedTexPath); }
            catch (Exception e) { Logger.Log("[CharBoss] 勾选框贴图（未勾）加载失败: " + e.Message); }

            ButtonPressed = initial;
            Icon = initial ? _ticked : _unticked;
            // ★ 让贴图**跟着按钮尺寸缩放** —— 否则 Icon 的自然尺寸会把「想缩小的格子」又撑回去。
            ExpandIcon = true;

            Toggled += on =>
            {
                Icon = on ? _ticked : _unticked;
                if (_silent) return;
                try { OnChanged?.Invoke(on); } catch { /* 忽略 */ }
            };
        }

        private bool _silent;

        /// <summary>**静默**改状态（不触发 OnChanged）：用于「这个勾不能取消，视觉上弹回去」。</summary>
        internal void SetSilently(bool on)
        {
            _silent = true;
            try
            {
                ButtonPressed = on;
                Icon = on ? _ticked : _unticked;
            }
            finally { _silent = false; }
        }
    }

    // ── A1 的勾选格（v0.2.454）─────────────────────────────

    /// <summary>
    /// **列次序：猎 → 机 → 骨 → 储 → 战**（与 `BossKeys.RosterFor` 的候选顺序一致，
    /// 也和用户给的第三幕样例一致）。同一列 = 同一个角色，一个角色本幕有几只就竖着排几只。
    /// </summary>
    // ★ 2026-11-16（用户：「把塔罗愚放在易伤战的右侧；观者排在愚者右侧；神格观在塔罗愚右侧」）：
    //   列 = 角色下标 ⇒ 猎 → 机 → 骨 → 储 → 战 → **愚者** → **观者**。
    //   观者那一列里按 `BossKeys.RosterFor` 的行序排：神格观（1 号）在上、Ω观（2 号）在下。
    // ⚠ 以前是 `private static readonly int[] PickColumns = { 1, 2, 3, 4, 0, 5, 6 };`（写死 7 列）。
    //   v0.2.1394 起改成按闸门动态算，见 `PickColumnsNow()`。

    /// <summary>
    /// **这一帧实际要画哪几列**（v0.2.1393 起动态）。
    ///
    /// 用户 2026-12-18：「设置里看不到蕾忍 boss，让他和观者一样在装载蕾忍 mod 时显示出来」，
    /// 紧接着问「观者 boss 不装也会显示吗？」——
    /// 答案是：**内容不会显示**（`BossKeys.WatcherRoster*` 也按闸门返回空表），
    /// 但以前那 7 列是写死的 ⇒ 没装观者 mod 时第 7 列是**空白占位**（看不到字，白占约 140 px）。
    /// 现在两列都按各自的闸门决定画不画：
    /// <list type="bullet">
    ///   <item>观者（下标 6）—— `BossKeys.WatcherBossesShown()`（装了观者 mod 且各端同一实现）；</item>
    ///   <item>蕾忍（下标 7）—— `Core.NinjaTypes.Available`（装了蕾忍 mod）。</item>
    /// </list>
    /// </summary>
    private static int[] PickColumnsNow()
    {
        var list = new List<int> { 1, 2, 3, 4, 0, 5 };     // 猎 机 骨 储 战 愚（永远是这几列）
        bool watcher = false;
        try { watcher = BossKeys.WatcherBossesShown(); } catch { watcher = false; }
        if (watcher) list.Add(6);                           // 观者
        bool ninja = false;
        try { ninja = Core.NinjaTypes.Available; } catch { ninja = false; }
        if (ninja) list.Add(7);                             // 蕾忍
        return list.ToArray();
    }

    /// <summary>每格名字列的固定宽度 —— 让「王储」「刀猎」这种两个字的名字也能和三个字的对齐。</summary>
    private const float PickNameWidth = 88f;

    /// <summary>勾选格的方框尺寸（勾选格用的小号；地图那一行仍是默认 64）。</summary>
    private const float PickBoxSize = 46f;

    /// <summary>一张地图：先一行「地图名（勾选框）　已选 N/M」，紧跟一个 5 列 × 若干行的 Boss 勾选格。</summary>
    private void AddMapWithPicks(Control container, int act, BossConfig.MapInfo map)
    {
        string entry = map.Entry;
        int total = BossKeys.RosterFor(act).Length;

        var label = RowLabel(MapRowHead(act, map, entry, total));
        var box = new CheckBoxButton();
        box.Setup(map.Enabled);
        box.OnChanged = on =>
        {
            if (_initializing) return;
            BossConfig.SetMapEnabled(entry, on);
            try { label.Text = MapRowHead(act, map, entry, total); } catch { /* 改字失败不影响功能 */ }
        };
        AddInlineRow(container, box, label, "MapRow_" + entry);

        // 5 列 × 最多 3 行：行优先填，空位用等宽占位，保证每一列都对得齐
        // ★ v0.2.1393：列数按「装没装蕾忍 mod」动态取（见 PickColumnsNow）
        var pickCols = PickColumnsNow();
        var cols = new List<string>[pickCols.Length];
        int rows = 1;
        for (int i = 0; i < pickCols.Length; i++)
        {
            var list = new List<string>();
            foreach (var key in BossKeys.RosterFor(act))
            {
                if (BossKeys.CharacterOf(key) == pickCols[i]) list.Add(key);
            }
            cols[i] = list;
            if (list.Count > rows) rows = list.Count;
        }

        var grid = new GridContainer { Columns = pickCols.Length };
        try
        {
            grid.AddThemeConstantOverride("h_separation", 4);
            grid.AddThemeConstantOverride("v_separation", 2);
        }
        catch { /* 改不了主题常量也无所谓 */ }

        for (int row = 0; row < rows; row++)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                var list = cols[i];
                if (row >= list.Count)
                {
                    grid.AddChild(new Control { CustomMinimumSize = new Vector2(PickNameWidth + PickBoxSize + 6f, 0f) });
                    continue;
                }
                grid.AddChild(BuildPickCell(act, entry, list[row]));
            }
        }
        // ★ 2026-11-06：外面套一层**横向滚动条** —— 5 列已经能一行放下了，但窗口更窄/字体更大时
        //   还能左右拖，不至于把最后一列挤掉。
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        grid.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        scroll.AddChild(grid);
        container.AddChild(scroll);
    }

    /// <summary>一个格子：`名字（勾选框）`；名字列定宽 + 右对齐 ⇒ 两个字的名字也不会把勾选框推歪。</summary>
    private Control BuildPickCell(int act, string entry, string key)
    {
        var cell = new HBoxContainer();
        try { cell.AddThemeConstantOverride("separation", 2); } catch { /* 忽略 */ }

        string capturedKeyForTip = key;
        var label = RowLabel(BossKeys.DesignNameOf(key));
        label.CustomMinimumSize = new Vector2(PickNameWidth, PickBoxSize);
        label.HorizontalAlignment = HorizontalAlignment.Right;
        AttachBossTip(label, capturedKeyForTip, act);
        // ★ 2026-11-06 实测：默认会自动换行 ⇒ 「奇巧/猎」被折成两行。这里**关掉自动换行**，
        //   再配合下面加宽的名字列，三个字一定在同一行。
        try { label.AutowrapMode = TextServer.AutowrapMode.Off; } catch { /* 老版本没有这个属性也无所谓 */ }
        cell.AddChild(label);

        bool on = BossSelection.IsPicked(act, entry, key, forUi: true);
        var box = new CheckBoxButton();
        box.Setup(on, PickBoxSize);
        box.OnChanged = changed =>
        {
            if (_initializing) return;
            if (!BossSelection.SetPicked(act, entry, key, changed))
            {
                box.SetSilently(!changed);          // 被「每角色至少 N 个」挡住 ⇒ 视觉上弹回去
            }
        };
        cell.AddChild(box);
        return cell;
    }

    /// <summary>地图那一行的文字：`密林（OVERGROWTH）　已选 7/7　已替换/保持原版`。</summary>
    private static string MapRowHead(int act, BossConfig.MapInfo map, string entry, int total)
    {
        int picked = total;
        try { picked = BossSelection.AvailableForUi(act, entry).Length; } catch { /* 用总数 */ }
        string state = map.Enabled ? ConfigLoc.T("CFG_STATE_BOSS_REPLACED") : ConfigLoc.T("CFG_STATE_BOSS_KEEP_VANILLA");
        return ConfigLoc.T("CFG_MAP_ROW").Replace("{map.DisplayName}", map.DisplayName).Replace("{entry}", entry).Replace("{picked}", picked.ToString()).Replace("{total}", total.ToString()).Replace("{state}", state);
    }
    // ── 悬停预览（★ v0.2.1547：意图状态机 + 特殊效果描述）────────────────────

    /// <summary>
    /// 鼠标停在名字上 → 显示这只 Boss 的**意图状态机 + 特殊效果描述**
    /// （用户 2026-12-22：「改成这个 boss 的意图状态机 + 特殊效果描述（保证这两个不会重叠），
    /// 而不再是能力面板」）。实现见 <see cref="BossHoverPreview"/>。
    ///
    /// 只有在**显示不出来**时才退回旧的原版说明框（`BossInfoTable` 那张字段表）——
    /// 那种情况只会出现在「没装意图状态机模组、而且这只 Boss 又没有特殊效果文案」时。
    /// </summary>
    private static void AttachBossTip(Control anchor, string key, int act)
    {
        try
        {
            bool previewOn = false;
            bool tipOn = false;

            void Show()
            {
                try
                {
                    if (previewOn || tipOn) return;
                    if (BossHoverPreview.Show(anchor, key, act))
                    {
                        previewOn = true;
                        return;
                    }
                    tipOn = ShowInfoTip(anchor, key);
                }
                catch (Exception e) { Logger.Log("[CharBoss] 配置界面：Boss 悬停显示失败: " + e.Message); }
            }
            void Hide()
            {
                try
                {
                    if (previewOn) { BossHoverPreview.Hide(); previewOn = false; }
                    if (tipOn) { MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.Remove(anchor); tipOn = false; }
                }
                catch { /* 忽略 */ }
            }

            anchor.MouseEntered += Show;
            anchor.MouseExited += Hide;
            // 键盘/手柄也行：拿焦点就显示
            anchor.FocusEntered += Show;
            anchor.FocusExited += Hide;
            anchor.MouseFilter = Control.MouseFilterEnum.Pass;
        }
        catch (Exception e) { Logger.Log("[CharBoss] 配置界面：Boss 悬停预览挂载失败: " + e.Message); }
    }

    /// <summary>兜底：**原版说明框**（`NHoverTipSet`）显示 `BossInfoTable` 那张能力面板字段表。</summary>
    private static bool ShowInfoTip(Control anchor, string key)
    {
        try
        {
            string? body = BossInfoTable.TextOf(key);
            if (string.IsNullOrEmpty(body)) return false;

            // 标题用她那只怪物的名字（原版框需要一个 LocString）；正文是用户给的字段表。
            //
            // ★ v0.2.735（用户 2026-11-17：「如图，为什么观者的能力面板顶部写的是静默猎手？」）：
            //   这个 switch 的兜底是 `_ => SILENT_BOSS`，而观者（`WATCHER_*`）和愚者（`FOOL_*`）
            //   两个前缀一直没登记 ⇒ 神格观 / Ω观 / 印牌观 / 保留观 / 塔罗愚的说明框标题全成了「静默猎手」。
            //   现在补齐。⚠ 观者**不能**用 `WATCHER_BOSS.name`（那是设计名「神格观」），
            //   角色名在观者遭遇的 `.title` 里（v0.2.730 按用户要求写成 观者 / The Watcher …）。
            string monsterKey = key switch
            {
                var k when k.StartsWith("SILENT_") => "SILENT_BOSS",
                var k when k.StartsWith("NECROBINDER_") => "NECROBINDER_BOSS",
                var k when k.StartsWith("DEFECT_") => "DEFECT_BOSS",
                var k when k.StartsWith("IRONCLAD_") => "IRONCLAD_BOSS",
                var k when k.StartsWith("REGENT_") => "REGENT_BOSS",
                var k when k.StartsWith("FOOL_") => "FOOL_BOSS",
                _ => "SILENT_BOSS",
            };
            bool watcherFamily = key.StartsWith("WATCHER_", StringComparison.Ordinal);

            var title = watcherFamily
                ? new MegaCrit.Sts2.Core.Localization.LocString("encounters", "WATCHER_DIVINITY_BOSS_ENCOUNTER.title")
                : new MegaCrit.Sts2.Core.Localization.LocString("monsters", monsterKey + ".name");
            var tip = new MegaCrit.Sts2.Core.HoverTips.HoverTip(
                title, BossKeys.DesignNameOf(key) + "\n" + body, null);
            MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.CreateAndShow(
                anchor, new MegaCrit.Sts2.Core.HoverTips.IHoverTip[] { tip },
                MegaCrit.Sts2.Core.HoverTips.HoverTipAlignment.Right);
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置界面：Boss 信息框显示失败: " + e.Message);
            return false;
        }
    }
    // ── A3：Boss 战 BGM 来源 ──────────────────────────────

    private void BuildBgmSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A6_TITLE")));

        int current = BossConfig.BgmSource;
        AddBgmRow(container, ConfigLoc.T("CFG_ROW_BGM_VANILLA"), BossConfig.BgmVanillaOtherBoss, current);
        AddBgmRow(container, ConfigLoc.T("CFG_ROW_BGM_GEN1"), BossConfig.BgmGen1Boss, current);

        // ③ 改成**可用的附加开关**（用户 2026-12-13）：不是第三单选，和上面 ①② 同时成立。
        //   开 ⇒ 有自制曲的 Boss（目前只有神格观）用本模组自制的四段 BGM，优先于 ①②；
        //   关 ⇒ 完全按 ①② 走。默认开。
        AddToggleRow(container, "BgmRow_ModCustom", BossConfig.CustomBgm,
                     ConfigLoc.T("CFG_ROW_BGM_MOD"), on => BossConfig.CustomBgm = on);
    }

    /// <summary>
    /// ★ v0.2.1726（2026-12-27 工坊留言：「你好作者，能不能给 boss 战背景加个开关，现在一进 boss 就开始卡」）：
    /// A7 · **Boss 战动态背景的开关**。关掉 ⇒ `BossRoomBackgroundPatch` 直接 return ⇒ 原版背景（
    /// 着色器 / SubViewport / 愚者花海一个都不装）。
    /// </summary>
    private void BuildBackgroundSection(Control container)
    {
        container.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A7_TITLE")));
        container.AddChild(InfoLabel(ConfigLoc.T("CFG_A7_BODY_L1")));
        AddToggleRow(container, "BossBgRow", BossConfig.BossBattleBackground,
                     ConfigLoc.T("CFG_ROW_BOSS_BG"), on => BossConfig.BossBattleBackground = on);
    }

    private void AddBgmRow(Control container, string text, int value, int current)
    {
        bool selected = current == value;
        var label = RowLabel(text + (selected ? ConfigLoc.T("CFG_STATE_CURRENT") : ""));

        // 三选一也用同一种「原版勾选框」：点一下就把别的取消（radio 行为），
        // 好处是**一定看得见、一定点得到**（BaseLib 的按钮控件同样有「没有视觉子节点」的风险）。
        var box = new CheckBoxButton();
        box.Setup(selected);
        box.OnChanged = on =>
        {
            if (_initializing) return;
            if (!on) { Refresh(container); return; }      // 不许把「当前」取消成空，重新画回选中态
            BossConfig.BgmSource = value;
            Refresh(container);                            // 重建一屏，别的那两颗自动取消
        };

        AddInlineRow(container, box, label, "BgmRow_" + value);
    }

    /// <summary>清空容器再重建（容器就是个普通 VBox，重建是安全的）。</summary>
    private void Refresh(Control container)
    {
        try
        {
            foreach (var child in container.GetChildren())
            {
                if (child is not Node node) continue;
                container.RemoveChild(node);
                node.QueueFree();
            }
            Fill(container);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 配置界面刷新失败: " + e.Message); }
    }
}
