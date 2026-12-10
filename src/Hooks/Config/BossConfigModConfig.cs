using System;
using System.Collections.Generic;
using BaseLib.Config;
using BaseLib.Config.UI;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.addons.mega_text;
using CharacterBosses.Core;

namespace CharacterBosses.Config;

/// <summary>
/// **本模组的配置界面** —— 交给 BaseLib 的「模组配置」子菜单渲染（用户 2026-10-28 要求：
/// 之前自绘的那块面板和原版不契合，改用 BaseLib）。
///
/// 外壳、标题、字体、主题、返回/恢复默认都是 BaseLib 用原版控件搭的，我们只往容器里塞行。
/// 数据存在 <see cref="BossConfig"/> 自己的 `charbosses_config.cfg` 里，**位置在用户数据目录**
/// （`%APPDATA%\SlayTheSpire2\mod_configs\CharacterBosses\`，见 `BossConfig.FilePath`）——
/// 以前写在模组目录（DLL 同目录），上创意工坊后那个目录是 workshop 的，更新会覆盖、也可能只读。
/// **不**用 BaseLib 自己的 .cfg 存一份，理由：
///   · 地图清单是**动态**的（装了加地图的模组会多出条目），而 BaseLib 的配置项是编译期的属性；
///   · 没装 BaseLib 的玩家也得能玩（那种情况下界面不可用，但手改同一个 JSON 照样生效）。
///
/// 入口：主菜单 →「模组配置」，见 <see cref="BossConfigBaseLibBootstrap"/>。
/// </summary>
public sealed class BossConfigModConfig : SimpleModConfig
{
    // 注：`SimpleModConfig` 只有无参构造，BaseLib 用**根命名空间**给 .cfg 定名
    // ⇒ 配置文件是 `%APPDATA%\SlayTheSpire2\mod_configs\CharacterBosses.cfg`。
    // 本类一个配置属性都没有，那个文件实际是空的；真正的数据在 charbosses_config.cfg。

    /// <summary>
    /// 本类**没有任何配置属性**（全部内容是动态行），而 BaseLib 的注册条件是
    /// 「有可见属性」或「有按钮」—— 两个都不满足就不会出现在模组列表里，所以这里直接放行。
    /// </summary>
    public override bool VisibleInModList() => true;

    /// <summary>构建期标记（这段时间里勾选框的程序化赋值不该写配置）。</summary>
    private bool _initializing;

    public override void SetupConfigUI(Control optionContainer)
    {
        try
        {
            _initializing = true;
            // 顺序 = 编号顺序 A1 → A2 → A3 → A4（用户 2026-10-29：「你这什么神秘排列顺序…
            // 把顺序调对」—— 之前 A4 是在 A1 里顺手加进去的，所以画面上的编号是 1/4/2/3）。
            BuildMapAndBossSection(optionContainer);   // v0.2.454：A1 与 A2 合并成一节
            optionContainer.AddChild(CreateDividerControl());
            optionContainer.AddChild(CreateDividerControl());
            BuildBgmSection(optionContainer);
            optionContainer.AddChild(CreateDividerControl());
            BuildSharePoolSection(optionContainer);
            optionContainer.AddChild(CreateDividerControl());
            BuildTelemetrySection(optionContainer);
            optionContainer.AddChild(CreateDividerControl());
            // A7（用户 2026-11-27：「设置里加一个。手机端的日志会导到哪里？在设置那里写一下手机/电脑日志会保存到哪里」）
            BuildLogSection(optionContainer);
            optionContainer.AddChild(CreateDividerControl());
            // 用户 2026-11-08：斗蛐蛐专用的那一节，**只有装了怪物乱斗才出现**。
            if (CricketCompat.Installed)
            {
                BuildCricketSection(optionContainer);
                optionContainer.AddChild(CreateDividerControl());
            }
            // ★ v0.2.1022（用户 2026-11-30）：「涅奥的祝福」玩家版的开关（A8）
            BuildNeowBlessingSection(optionContainer);
            optionContainer.AddChild(CreateDividerControl());
            optionContainer.AddChild(InfoLabel("改动立刻保存到：" + BossConfig.DescribeConfigPath() +
                                               "\n（用户数据目录，**不在**模组文件夹里 —— 创意工坊更新模组不会覆盖你的设置）"));

            SetupFocusNeighbors(optionContainer);

            Logger.Log($"[CharBoss] 配置界面已由 BaseLib 构建（容器 {optionContainer?.Name}，" +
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
    /// ⚠ `ModConfig.CreateRawLabelControl` 造出来的 `MegaRichTextLabel` **高度是 0**
    /// （`AutoSizeEnabled=false`），不给最小高度就**整块不画**（实测：文字全消失、只剩分割线）。
    /// BaseLib 的 `NConfigOptionRow` 也是内部给 label 设了 `CustomMinimumSize(0,64)` 才显示的。
    /// </summary>
    private static MegaRichTextLabel RowLabel(string text, int fontSize = 28)
    {
        var label = ModConfig.CreateRawLabelControl(text, fontSize);
        label.CustomMinimumSize = new Vector2(0f, 64f);
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    /// <summary>说明性小字（不是行内控件那一列，用 FitContent 让它自己长高）。</summary>
    private static MegaRichTextLabel InfoLabel(string text, int fontSize = 24)
    {
        var label = ModConfig.CreateRawLabelControl(text, fontSize);
        label.FitContent = true;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }

    // ── A1：要替换的地图 ──────────────────────────────────

    private void BuildMapAndBossSection(Control container)
    {
        container.AddChild(CreateSectionHeader("A1 · 替换的地图与 Boss 选择"));
        container.AddChild(InfoLabel(
            "**勾上地图** ⇒ 这张地图的 Boss 会被换掉；它下面那一片勾选决定「这一幕会遇到哪些」。\n" +
            "· 同一**列** = 同一个角色。每个角色至少留 1 个，**第三幕至少留 2 个** ——\n" +
            "　 取消到下限以下会被直接拦住（一层/二层全场至少 5 个，三层至少 10 个）。\n" +
            "· 没勾的地图，它下面的勾选**暂不生效**（但会保留，随时勾回来）。\n" +
            "· ⚠ 多人联机时**以房主的设置为准**（主 Boss 与第 2、3 只「搭子」**都**按房主的勾选抽）：\n" +
            "　 房主会在开局时把这份勾选同步给所有客人，两端算出的阵容因此完全一致。\n" +
            "　 客人自己那一份勾选在「自己当房主」时才会生效。\n" +
            "· 单人局只有 1 只 Boss ⇒ 这里的勾选 100% 生效。"));

        List<BossConfig.MapInfo>[] maps;
        try { maps = BossConfig.MapsByAct(); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 配置界面：列地图失败: " + e.Message);
            container.AddChild(InfoLabel("（读取地图清单失败，详见 mod_log.txt）"));
            return;
        }

        string[] actTitles = { "第一幕", "第二幕", "第三幕" };
        bool any = false;
        for (int act = 0; act < maps.Length; act++)
        {
            if (maps[act] == null || maps[act].Count == 0) continue;
            any = true;
            container.AddChild(InfoLabel("[b]" + actTitles[act] + "[/b]"));
            foreach (var map in maps[act]) AddMapWithPicks(container, act, map);
        }
        if (!any) container.AddChild(InfoLabel("（没读到任何地图模型）"));
    }

    // ── A2：与原本 Boss 共用匹配池 / 一定不替换（用户 2026-10-29 / 2026-12-03） ────

    /// <summary>这三行互相联动（互斥），改一行要把另外两行的状态文字也刷一遍。</summary>
    private MegaRichTextLabel? _sharePoolLabel;
    private MegaRichTextLabel? _asc10SplitLabel;
    private MegaRichTextLabel? _neverReplaceLabel;

    private const string SharePoolHead = "与原本 Boss 共用匹配池";
    private const string Asc10SplitHead = "进阶 10 第三幕固定「一场原本 + 一场角色」";
    private const string NeverReplaceHead = "角色 Boss 一定不替换原本的 Boss";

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
        container.AddChild(CreateSectionHeader("A2 · 与原本 Boss 共用匹配池 / 一定不替换"));
        container.AddChild(InfoLabel("开启「共用匹配池」后：勾了替换的地图不再「一定是角色 Boss」，而是从" +
                                     "「这张地图原本的 Boss」和「本模组的角色 Boss」里按本局种子随机抽一个。\n" +
                                     "抽取在一幕开始时就定好 ⇒ 地图预告与实际 Boss 一致；联机两端也一致。\n" +
                                     "开启最后一项「一定不替换」后：**所有幕都保持原版 Boss**（角色 Boss 一次都不出现）。\n" +
                                     "这三项互斥（后两项依赖第一项）；多人时**以房主的这一组为准**（音乐除外）。\n" +
            "⚠ 装了工坊的「**自定义 Boss 池 (BossPool)**」时，本模组会**整层让位**：每一幕抽谁由它的池子决定，" +
            "上面这些开关（换不换、混不混匹、一定不替换）**都不再决定 Boss 结果**。\n" +
            "两者是二选一：想用我们的混匹 ⇒ 在 BossPool 里别勾我们的 Boss；想让 BossPool 管 ⇒ 我们的开关留作备用即可。"));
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
        container.AddChild(CreateSectionHeader("B1 · 斗蛐蛐（怪物乱斗）"));
        container.AddChild(InfoLabel(
            "这一节只在装了「怪物乱斗 / 斗蛐蛐（CricketFightMod）」时出现，调的是**斗蛐蛐战斗里**这套 UI 的表现。\n" +
            "说明面板：左右上角那块小面板，按住可以拖动，位置会记住。\n" +
            "出牌动画：Boss 打出一张牌时，那张牌从手牌栏飞向屏幕中间再淡出的节奏；\n" +
            "默认 200 / 180 / 200 毫秒就是原版 AnimCardToPlayPile 的参数。"));

        AddNumberRow(container, "CricketFontRow", BossConfig.CricketPanelFontSize, 9, 28, 1,
            v => BossConfig.CricketPanelFontSize = v,
            v => $"说明文字字号：{v}（9~28）");

        AddToggleRow(container, "CricketFxRow", BossConfig.CricketFxEnabled,
            "斗蛐蛐里播放 Boss 出牌动画",
            v => BossConfig.CricketFxEnabled = v);

        AddNumberRow(container, "CricketFlyRow", BossConfig.CricketFxFlyMs, 80, 600, 20,
            v => BossConfig.CricketFxFlyMs = v,
            v => $"出牌动画飞行时长：{v} 毫秒（越小越快）");

        AddNumberRow(container, "CricketHoldRow", BossConfig.CricketFxHoldMs, 0, 600, 20,
            v => BossConfig.CricketFxHoldMs = v,
            v => $"出牌动画停留时长：{v} 毫秒（0 = 不停顿）");

        AddNumberRow(container, "CricketFadeRow", BossConfig.CricketFxFadeMs, 60, 500, 20,
            v => BossConfig.CricketFxFadeMs = v,
            v => $"出牌动画淡出时长：{v} 毫秒");

        AddToggleRow(container, "CricketOstyFlipRow", BossConfig.CricketOstyFlip,
            "奥斯提（骨妹召唤物）额外翻转一次：画反了才勾",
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
            ? "　[b]开[/b]"
            : "　[color=#8a8a8a]关[/color]");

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
        container.AddChild(CreateSectionHeader("A3 · 涅奥的祝福（玩家版）"));
        container.AddChild(InfoLabel(
            "开启后，使用**原版角色或观者**开局时，涅奥的第三个先古选项（代价先古）有机会是「涅奥的祝福」：\n" +
            "拾起时 +120 最大生命、失去所有药水栏位，并按**当前幕**获得该角色的专属特殊效果\n" +
            "（拾起=第 1 层，进第二幕再叠第 2 层，进第三幕再叠第 3 层；buff 类每场战斗开始时重新获得）。\n" +
            "⚠ 它同时带有代价：每回合少抽 2 张牌、少 1 点能量。\n" +
            "多人联机时**以房主的设置为准**。"));

        CheckBoxButton? child = null;
        Action syncChild = null;

        var master = AddToggleRowWithBox(container, "NeowBlessingRow", BossConfig.NeowBlessingPlayer,
            "让「涅奥的祝福」出现在涅奥的第三个先古选项（代价先古）",
            v =>
            {
                BossConfig.NeowBlessingPlayer = v;
                try { syncChild?.Invoke(); } catch { /* 忽略 */ }
            });

        child = AddToggleRowWithBox(container, "NeowBlessingAlwaysRow", BossConfig.NeowBlessingPlayerAlways,
            "↑ 开启后：第三个先古遗物[b]必定[/b]是「涅奥的祝福」",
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
        container.AddChild(CreateSectionHeader("A4 · 本地对战数据（默认关）"));
        container.AddChild(InfoLabel(
            "开启后：每场**本模组的 Boss 战**结束时，把结果记一行到本机文件 ——\n" +
            "幕/场、遭遇、进阶、人数、Boss 血量与剩余、回合数、胜负、本局种子，以及当时几项设置；\n" +
            "同时把我们自己的异常 / 失败日志也记一份，方便作者做强度平衡与修 bug。\n" +
            "**不收集 SteamID 或昵称**；随时可以关掉（关掉后不再写任何数据）。\n" +
            "本机文件 → " + CharacterBosses.Core.Telemetry.DescribePath() + "\n" +
            "上传去处（作者在 charbosses_config.cfg 里配，默认全空 = 不联网）：telemetryUrl（自建/Worker）/\n" +
            "feishuBotUrl（飞书群机器人）/ feishuAppId+appSecret+bitableAppToken+tableId（飞书多维表格）。"));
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
        string head = "上传游玩数据给作者（匿名对战数据）";

        string State() => head + (!configured
            ? "　[color=#8a8a8a]（作者未配置收集端点 ⇒ 只在本机记录）[/color]"
            : enabled
                ? "　[b]开（上传到作者配置的收集端点）[/b]"
                : "　[color=#8a8a8a]关（只在本机记录）[/color]");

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
        string head = "把数据文件复制到桌面（方便手动发给作者）";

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
                    ? head + "　[color=#8a8a8a]（还没有数据文件）[/color]"
                    : head + "　[b]已导出[/b]";
            }
            catch { /* 忽略 */ }
        };

        AddInlineRow(container, box, label, "TelemetryExportRow");
    }

    /// <summary>A5 一行：开关 + 状态文字。</summary>
    private void AddTelemetryRow(Control container)
    {
        bool enabled = BossConfig.TelemetryEnabled;
        string head = "记录本地对战数据（帮助作者平衡与修 bug）";

        var label = RowLabel(head + (enabled
            ? "　[b]开（写入本机文件）[/b]"
            : "　[color=#8a8a8a]关（不记录任何数据）[/color]"));

        var box = new CheckBoxButton();
        box.Setup(enabled);
        box.OnChanged = on =>
        {
            BossConfig.SetTelemetry(on);
            try
            {
                label.Text = head + (on
                    ? "　[b]开（写入本机文件）[/b]"
                    : "　[color=#8a8a8a]关（不记录任何数据）[/color]");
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
        container.AddChild(CreateSectionHeader("A5 · 日志在哪里 / 一键导出（报 bug 用）"));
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
            sb.Append("[b]日志就存在这个文件夹里（本机实测）[/b]\n");
            sb.Append(dir).Append('\n');
        }
        else
        {
            sb.Append("[b]日志就存在这个文件夹里[/b]（下面这行粘到 Win+R 里就能打开）\n");
            sb.Append(dir).Append('\n');
        }

        sb.Append("· [b]mod_log.txt[/b] —— 整份日志，会一直变大，[color=#8a8a8a]不用整份发[/color]\n");
        if (!string.Equals(exportDir, dir, StringComparison.Ordinal))
        {
            sb.Append("[b]上面那颗「导出」按钮生成的文件在[/b]\n").Append(exportDir).Append('\n');
        }
        sb.Append("· [b]characterbosses_recent.txt[/b] —— 最近约 1 小时的日志（按 F8 / 点下面的「导出」生成）\n");
        sb.Append("· [b]characterbosses_report_日期_时间.zip[/b] —— 上面那份 + 崩溃面包屑 / 停摆 / 不同步报告，" +
                  "[b]发这个最省事[/b]\n");

        if (mobile)
        {
            sb.Append("\n[b]手机[/b]：没有键盘、按不了 F8 ⇒ 请用下面那颗「导出」按钮，点完这里会写出文件路径。\n");
            sb.Append("[b]文件实在翻不到？用「复制到剪贴板」，粘到 QQ / 微信 直接发我 —— 那条路不需要任何权限。[/b]\n");
            sb.Append("[color=#8a8a8a]（Android 11 起系统文件管理器看不到 Android/data；应用私有目录更是没 root/adb 进不去，"
                      + "所以我们把导出物尽量放到公开的「下载/CharacterBosses」里）[/color]");
        }
        else
        {
            sb.Append("\n[b]电脑[/b]：也是 %APPDATA%\\SlayTheSpire2\\logs —— \n");
            sb.Append("Win+R → 粘贴 %APPDATA%\\SlayTheSpire2\\logs → 回车，直接打开这个文件夹。\n");
            sb.Append("游戏里也可以随时按 [b]F8[/b] 导出最近日志（F9 是导出界面节点树，一般不用发）");
        }

        return sb.ToString();
    }

    /// <summary>「导出」按钮那一行 + 结果文字（结果里带绝对路径，玩家照着去找文件）。</summary>
    private void BuildLogExportRow(Control container)
    {
        const string head = "导出最近日志（最近约 1 小时）+ 报告包";

        var label = RowLabel(head);

        var button = new Button
        {
            Text = "导出",
            CustomMinimumSize = new Vector2(110, 44),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            FocusMode = Control.FocusModeEnum.All,
        };

        var result = InfoLabel("[color=#8a8a8a]（还没导出过：点左边的「导出」；电脑上也可以随时按 F8）[/color]");

        // ★ v0.2.1105（玩家 2026-12-05：「我没有权限访问」）：手机上文件可能根本拿不出来
        //   ⇒ 再加一颗「复制到剪贴板」，粘到 QQ / 微信 就能发，完全不依赖文件系统权限。
        var copyButton = new Button
        {
            Text = "复制到剪贴板",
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
                try { label.Text = head + "　[b]已导出[/b]"; } catch { /* 忽略 */ }
                result.Text = summary;
            }
            catch (Exception e)
            {
                try { result.Text = "导出失败：" + e.Message; } catch { /* 忽略 */ }
            }
        };

        copyButton.Pressed += () =>
        {
            try
            {
                result.Text = CharacterBosses.Core.RecentLogDumper.CopyToClipboard();
                try { label.Text = head + "　[b]已复制[/b]"; } catch { /* 忽略 */ }
            }
            catch (Exception e)
            {
                try { result.Text = "复制失败：" + e.Message; } catch { /* 忽略 */ }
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
            ? "　[b]开（原版 Boss 与角色 Boss 混抽）[/b]"
            : "　[color=#8a8a8a]关（一定是角色 Boss）[/color]");

    /// <summary>A4 子项的状态文字：混匹没开时明确写「暂不生效」。</summary>
    private static string StateText3(string head, bool enabled)
    {
        string state = enabled
            ? "　[b]开（第三幕一场原版、一场角色）[/b]"
            : "　[color=#8a8a8a]关（两场各抽各的）[/color]";
        if (!BossConfig.SharePool)
        {
            state += "　[color=#8a8a8a]（需要开启「与原本 Boss 共用匹配池」才生效）[/color]";
        }
        return head + state;
    }


    /// <summary>行文字 + 当前状态（文字里也写一遍：万一图没加载出来，还能看出开关）。</summary>
    private static string StateText(string head, bool enabled)
        => head + (enabled ? "　[b]已替换[/b]" : "　[color=#8a8a8a]保持原版[/color]");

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
    private static readonly int[] PickColumns = { 1, 2, 3, 4, 0, 5, 6 };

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
        var cols = new List<string>[PickColumns.Length];
        int rows = 1;
        for (int i = 0; i < PickColumns.Length; i++)
        {
            var list = new List<string>();
            foreach (var key in BossKeys.RosterFor(act))
            {
                if (BossKeys.CharacterOf(key) == PickColumns[i]) list.Add(key);
            }
            cols[i] = list;
            if (list.Count > rows) rows = list.Count;
        }

        var grid = new GridContainer { Columns = PickColumns.Length };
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
        AttachBossInfoTip(label, capturedKeyForTip);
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
        string state = map.Enabled ? "[b]已替换[/b]" : "[color=#8a8a8a]保持原版[/color]";
        return $"[b]{map.DisplayName}[/b]（{entry}）　已选 {picked}/{total}　{state}";
    }
    // ── Boss 信息框（用户 2026-11-07：鼠标停在名字上，用原版说明框显示）──────

    /// <summary>鼠标停在名字上 → 用**原版说明框**（`NHoverTipSet`）显示这个 Boss 的信息。</summary>
    private static void AttachBossInfoTip(Control anchor, string key)
    {
        try
        {
            string? body = BossInfoTable.TextOf(key);
            if (string.IsNullOrEmpty(body)) return;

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

            bool shown = false;
            void Show()
            {
                try
                {
                    if (shown) return;
                    var title = watcherFamily
                        ? new MegaCrit.Sts2.Core.Localization.LocString("encounters", "WATCHER_DIVINITY_BOSS_ENCOUNTER.title")
                        : new MegaCrit.Sts2.Core.Localization.LocString("monsters", monsterKey + ".name");
                    var tip = new MegaCrit.Sts2.Core.HoverTips.HoverTip(
                        title, BossKeys.DesignNameOf(key) + "\n" + body, null);
                    MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.CreateAndShow(
                        anchor, new MegaCrit.Sts2.Core.HoverTips.IHoverTip[] { tip },
                        MegaCrit.Sts2.Core.HoverTips.HoverTipAlignment.Right);
                    shown = true;
                }
                catch (Exception e) { Logger.Log("[CharBoss] 配置界面：Boss 信息框显示失败: " + e.Message); }
            }
            void Hide()
            {
                try
                {
                    if (!shown) return;
                    MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet.Remove(anchor);
                    shown = false;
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
        catch (Exception e) { Logger.Log("[CharBoss] 配置界面：Boss 信息框挂载失败: " + e.Message); }
    }
    // ── A3：Boss 战 BGM 来源 ──────────────────────────────

    private void BuildBgmSection(Control container)
    {
        container.AddChild(CreateSectionHeader("A6 · Boss 战 BGM 来源"));

        int current = BossConfig.BgmSource;
        AddBgmRow(container, "① 原版其他 Boss 的音乐（默认）", BossConfig.BgmVanillaOtherBoss, current);
        AddBgmRow(container, "② 一代 Boss 战的音乐", BossConfig.BgmGen1Boss, current);

        // ③ 锁定关闭：只显示，不给按钮
        container.AddChild(InfoLabel("[color=#8a8a8a]③ 本模组自制的音乐 —— 不可用（暂无）[/color]"));
    }

    private void AddBgmRow(Control container, string text, int value, int current)
    {
        bool selected = current == value;
        var label = RowLabel(text + (selected ? "　[b]当前[/b]" : ""));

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

    /// <summary>清空容器再重建（BaseLib 给的容器就是个普通 VBox，重建是安全的）。</summary>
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
            SetupConfigUI(container);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 配置界面刷新失败: " + e.Message); }
    }
}
