# 配置页与 BaseLib 解耦（路线 B2）—— 耦合审计 + 改造方案

> 写于 2026-12-11，对应版本 v0.2.1198 之后的一次改造（**尚未装机、尚未打包**）。
> 上游决策：`docs/plans/baselib-dependency.md` §5「路线 B2：改回自绘面板」。
> 本次范围：**只做配置页**（`BossConfigModConfig`）。联机消息那条（路线 A，`BossPicksMessage : ICustomMessage`）**明确不做**。

---

## 0. 一句话结论

配置页对 BaseLib 的依赖只有 **4 个类型 / 7 个成员引用**，而这 4 个类型里 **只有 2 个真基类，另外两个是可以照抄 20 行代码的静态工厂**。
⇒ 把 `BossConfigModConfig : SimpleModConfig` 拆成「纯构建器 + 自己的入口」**几乎没有功能风险**：
1061 行里 **≈98% 是 Godot / 原版控件代码，逐字复用**，真正要重写的只有 **6 个 helper（合计约 70 行）** 和一层入口。

---

## 1. 耦合审计（IL 层证据，不是猜的）

### 1.1 方法

自建工具 `tools/typeref`（`System.Reflection.Metadata` 直读 TypeRef / MemberRef 表，不加载程序集、不需要装游戏）：

```
tools\dotnet\dotnet.exe build tools\typeref\typeref.csproj -c Release
tools\dotnet\dotnet.exe tools\typeref\bin\Release\net10.0\typeref.dll \
    src\bin\Release-113\CharacterBosses.Impl113.dll --filter BaseLib
```

（同目录还有旧的 `tools\refcheck`，那个是查「引用了 sts2 里不存在的东西」，用途不同。）

### 1.2 改之前的完整清单（`CharacterBosses.Impl113.dll`，v0.2.1198 产物）

```
外部程序集引用 22 个：0Harmony, BaseLib, GodotSharp, sts2, System.* ……
TypeDef 1316 / TypeRef 1245 / MemberRef 3601

-- BaseLib  (6 个 TypeRef)
   BaseLib.Abstracts.CustomMessageWrapper           [1 次成员引用: Send]
   BaseLib.Abstracts.ICustomMessage
   BaseLib.Config.ModConfig                         [3 次成员引用: CreateDividerControl, CreateRawLabelControl, SetupConfigUI]
   BaseLib.Config.ModConfigRegistry                 [1 次成员引用: Register]
   BaseLib.Config.SimpleModConfig                   [3 次成员引用: .ctor, CreateSectionHeader, SetupFocusNeighbors]
   BaseLib.Config.UI.NModConfigSubmenu

== 结论 ==  指向 BaseLib 的 TypeRef: 6 个   指向 BaseLib 的 MemberRef: 8 个
```

**逐条归属（哪些是「配置页」、哪些是「路线 A」）**

| TypeRef | MemberRef | 出处 | 本次处置 |
|---|---|---|---|
| `SimpleModConfig` | `.ctor` / `CreateSectionHeader` / `SetupFocusNeighbors` | `Config/BossConfigModConfig.cs`（基类 + 2 个 helper） | **替换** |
| `ModConfig` | `CreateRawLabelControl` / `CreateDividerControl` / `SetupConfigUI` | 同上（2 个静态工厂 + 抽象方法重写） | **替换** |
| `ModConfigRegistry` | `Register` | `Config/BossConfigBaseLibBootstrap.RegisterCore()` | **删除该注册路径** |
| `NModConfigSubmenu` | —（仅泛型实参） | `BossConfigBaseLibBootstrap.MaybeAutoOpen()` 里 `stack.PushSubmenuType<…>()` | **替换成打开自己的面板** |
| `CustomMessageWrapper` | `Send` | `Core/BossPicksSync.cs`（联机勾选广播） | **保留**（路线 A，本次不做） |
| `ICustomMessage` | —（`BossPicksMessage` 实现它） | 同上 | **保留**（路线 A） |

⇒ **配置页侧 = 4 个 TypeRef / 7 个 MemberRef；路线 A = 2 个 TypeRef / 1 个 MemberRef。**

### 1.3 用户点名的那几个名字，其实是「原版 / Godot 的」，不是 BaseLib

审计里特意查了一遍，结论全是**我们自己的或原版的**，可以直接留：

| 名字 | 真实来源 | 证据 |
|---|---|---|
| `CheckBoxButton` | **我们自己的**嵌套类，`Button` 的子类（两张 `res://images/atlases/ui_atlas.sprites/checkbox_*.tres` 贴图切换） | `BossConfigModConfig.cs:772` |
| `MegaRichTextLabel` | `MegaCrit.Sts2.addons.mega_text`（**原版** sts2 程序集） | TypeRef 里挂在 `sts2` scope 下 |
| `RowLabel` / `InfoLabel` / `AddInlineRow` / `CreateSectionHeader` 的**排版** | 我们自己的 `private static` helper | 同上 |
| `Godot.CheckBox` | GodotSharp（**原版引擎**） | `sts2`/`GodotSharp` scope |
| `NModConfigSubmenu` | **这个才是 BaseLib 的**（`BaseLib.Config.UI`） | 已在 §1.2 清单里 |

### 1.4 `BossConfigModConfig.cs`（1061 行）的成分比

| 成分 | 行数量级 | 处置 |
|---|---|---|
| Godot / 原版控件搭建（`HBoxContainer` / `GridContainer` / `ScrollContainer` / `Button` / `ColorRect` / `MegaRichTextLabel`、勾选格、悬停说明框、16 语言取词） | ≈ 1035 行 | **逐字复用**（只换 3 个工厂方法的名字） |
| 2 个基类 override（`VisibleInModList` / `SetupConfigUI`） | ≈ 45 行 | `SetupConfigUI` → 普通方法 `Fill(container)`；`VisibleInModList` 直接删（不再有「模组列表里可不可见」这回事） |
| 3 个 BaseLib 静态 helper 的调用点 | 17 处 | 换成我们自己的 `ConfigWidgets.*` |
| `using BaseLib.Config; / using BaseLib.Config.UI;` | 2 行 | 删 |

**可复用比例 ≈ 98%**。真正必须**重写**的是 BaseLib 那 6 个 helper（用到的部分合计约 70 行）：

```
ModConfig.CreateRawLabelControl(text, size)   —— 原版 Font/Theme 预载 + MegaRichTextLabel，纯原版 API
ModConfig.CreateDividerControl()              —— 一个 ColorRect，7 行
SimpleModConfig.CreateSectionHeader(text)      —— 走 CreateRawHeaderLabel + MarginContainer
SimpleModConfig.CreateRawHeaderLabel(text)     —— [b]…[/b] + 字号 40 + 居中
SimpleModConfig.SetupFocusNeighbors(container) —— 焦点环（left/right = NodePath(".")，top/bottom 首尾相连）
BaseLib.Extensions.AddThemeFontSizeOverrideAll —— 循环 6 个字号键，纯 Godot API
```

上面 5 个都**只碰 Godot / 原版类型**（已逐个反编译确认），所以可以逐字照抄 —— 见 `Config/ConfigWidgets.cs`。

> 反编译来源：`D:\SteamLibrary\steamapps\workshop\content\2868840\3737335127\BaseLib\BaseLib.dll`
> （`ilspycli method … ModConfig CreateRawLabelControl` / `CreateDividerControl` / `SimpleModConfig CreateSectionHeader` / `CreateRawHeaderLabel` / `SetupFocusNeighbors` / `BaseLib.Extensions.ControlExtensions.AddThemeFontSizeOverrideAll`）。

---

## 2. 为什么「装了 BaseLib 也走 BaseLib 注册」做不到

`ModConfigRegistry.Register(string modId, ModConfig config)` 的形参类型就是 **抽象的 `ModConfig`**
⇒ 想登记进去就必须有一个**继承 BaseLib 类型的运行时类型**。三条出路：

| 方案 | 结果 |
|---|---|
| 保留一个 `: SimpleModConfig` 的子类 | TypeRef 里必然留着 `SimpleModConfig` ⇒ **违反「零 BaseLib TypeRef」硬指标** |
| `Reflection.Emit` 现场生成子类 | 就是上游文档的路线 B1：**工作量 2–3 天、风险高**（TypeBuilder 必须指到 BaseLib 所在 ALC、签名手工对齐、BaseLib 改签名就静默失效） |
| **不再往 BaseLib 那张表里登记，配置页一律用我们自己的面板** | **本次采用**。功能上「装了 BaseLib 时配置页照常可用」依旧成立 —— 只是入口从「主菜单 → 模组配置 → CharacterBosses」变成「主菜单 → CharacterBosses · 设置 / F7」，而**没装 BaseLib 的玩家看到的是同一个界面** |

⇒ 用户需求表里的「装了 BaseLib ⇒ 配置页照常可用（**可以**仍然走 BaseLib 注册）」按**后半句可选**处理：功能等价，入口统一。这是本次唯一一处与「原方向」的偏差，理由如上。

---

## 3. 改造后的结构

```
src/Hooks/Config/
├── ConfigWidgets.cs          【新】BaseLib 那 6 个 helper 的本地替身（零 BaseLib 引用，约 110 行）
├── BossConfigPanel.cs        【原 BossConfigModConfig.cs 改名】纯构建器
│      internal static Control Build()            → 造一个填好的 VBoxContainer
│      private void Fill(Control optionContainer)   → 原来的 SetupConfigUI 正文，一行没动
│      private void Refresh(Control)               → 原来是「请 BaseLib 重画」，现在是 Fill 自己
├── BossConfigUi.cs           【新】入口层（约 200 行）：主菜单按钮 + 全屏自绘面板 + F7 + 调试开关
├── ConfigLoc.cs              不动
└── (BossConfigBaseLibBootstrap.cs 删除)
```

### 3.1 构建器骨架（`BossConfigPanel`）

```csharp
internal sealed class BossConfigPanel
{
    private bool _initializing;

    /// <summary>造一屏配置界面（一个普通 VBoxContainer，调用方决定塞进哪儿）。</summary>
    internal static Control Build()
    {
        var body = new VBoxContainer { Name = "BossConfigBody" };
        body.AddThemeConstantOverride("separation", 12);
        new BossConfigPanel().Fill(body);
        return body;
    }

    private void Fill(Control optionContainer)      // ← 原 SetupConfigUI 的正文
    {
        try
        {
            _initializing = true;
            BuildMapAndBossSection(optionContainer);   // A1
            optionContainer.AddChild(ConfigWidgets.Divider());
            BuildSharePoolSection(optionContainer);    // A2
            …
            optionContainer.AddChild(ConfigWidgets.SectionHeader(ConfigLoc.T("CFG_A6_TITLE")));
            …
            ConfigWidgets.SetupFocusNeighbors(optionContainer);
        }
        finally { _initializing = false; }
    }
}
```

`CreateSectionHeader(x)` → `ConfigWidgets.SectionHeader(x)`、`ModConfig.CreateRawLabelControl(x, n)` → `ConfigWidgets.CreateRawLabelControl(x, n)`、`CreateDividerControl()` → `ConfigWidgets.Divider()`、`SetupFocusNeighbors(c)` → `ConfigWidgets.SetupFocusNeighbors(c)`。**其余 1000 行一字未动。**

### 3.2 入口层（`BossConfigUi`）—— 「自己的入口」选的是**方案 2：主菜单按钮**

用户给的三条优先级，逐条评估过：

| 候选 | 结论 |
|---|---|
| **① 复用原版「模组列表/设置」界面的扩展点** | **不可用（有硬证据）**。原版只有一个 `NModdingScreen`（主菜单 → 模组），它的形状是「模组行 `NModMenuRow`（启用/停用）+ 右侧信息面板 `_modInfoContainer`」，**没有任何 per-mod 设置挂点**；唯一能挂的地方是 `OnRowSelected(row)`，挂上去等于把「点我们这一行看到模组信息」改成「点一下弹我们的设置」⇒ 抢原版行为，不做。<br>另外 `NSubmenuStack.PushSubmenuType(Type)` 只认它自己那串 `if (type == typeof(…))` 的内置类型，自定义类型进不去；而 `NSubmenu` 的 `_Ready` 里写着 `throw new InvalidOperationException("Don't call base._Ready()! Call ConnectSignals() instead.")`、`ConnectSignals()` 又硬取 `GetNode<NBackButton>("BackButton")` ⇒ 自己 new 一个 `NSubmenu` 子类会当场抛（和 `NTickbox` 那个坑同一个形状）。**所以子菜单栈这条路整条封死。** |
| **② 主菜单 / 暂停菜单加按钮** | **采用**。切点现成：`NMainMenu._Ready` 我们已经挂了（`BossConfigRegisterPatch`），原版按钮列就是场景里的 `MainMenuTextButtons`（VBoxContainer，`main_menu.tscn` L82），把一颗 `Flat` 的 `Button` 插到 `SettingsButton` 之前即可 —— 不新增任何场景、不改原版节点。 |
| ③ 只给快捷键 | **作为补充**：`HotkeyRouter` 里加 **F7 = 开关配置面板**（F8/F9 那条通道已实测可用），面板挂在场景根上，所以**局内也能开**（改完下次运行生效）。 |

**面板本体**：全屏 `Control`（`MouseFilter=Stop`）→ 半透明 `ColorRect` + `MarginContainer` + `VBoxContainer`（标题 / `ScrollContainer` / 关闭按钮）。
`ScrollContainer.HorizontalScrollMode = Disabled` + `FollowFocus = true` —— 这一条正是治 BaseLib 时代那个「内容比视口宽 ⇒ 面板整体右移、按钮跑到屏幕外」老毛病（`BossConfigBaseLibBootstrap` 里那句 2 秒延迟的注释就是它的遗迹）。

**文案**：不新增任何语言键，直接借原版已翻译好的两串（16 种语言都验过齐全）：

| 用途 | 来源 |
|---|---|
| 按钮 / 面板标题 = `CharacterBosses · <原版 SETTINGS>` | `main_menu_ui` / `SETTINGS`（"设置" / "Settings" / …，16 语言全有） |
| 关闭按钮 | `timeline` / `EPOCH_INSPECT.closeButton`（"关闭" / "Close" / "閉じる" / …，16 语言全有） |

### 3.3 没装 BaseLib 时的降级表现

- 面板**照常有**（它本来就不碰 BaseLib）。
- 只有「多人勾选同步」这条（路线 A）继续依赖 BaseLib；`BaseLibPresence` / `BaseLibMissingNotice` 那套提示保留，但文案要改成「只有联机勾选同步不可用」（配置界面不再受影响）。

---

## 4. 工作量

| 项 | 估计 | 实际 |
|---|---|---|
| 审计（IL + 反编译 5 个 helper + 摸清原版主菜单/子菜单栈） | 0.5 天 | 已完成 |
| `ConfigWidgets` + `BossConfigPanel` 拆分（含 17 处调用点替换） | 0.5 天 | — |
| `BossConfigUi`（按钮 + 面板 + F7 + 调试开关） | 0.5–1 天 | — |
| 三个目标编译 + TypeRef 证明 + 文档 | 0.5 天 | — |
| **实机回归**（进游戏看 A1–A6 有没有错位、勾选框落点、悬停说明框） | 0.5–1 天 | **本次未做（按指示不装机）** |

---

## 5. 风险

| # | 风险 | 影响 | 处置 |
|---|---|---|---|
| R1 | **面板在 0.115 的 UI 上错位**（这是 BaseLib 时代踩过一堆坑的地方：勾选框落点 x=610..1694、label 最小宽度 1px、高度 0 不画） | 中 | 布局代码**逐字复用**（只换工厂方法名，`RowLabel` 仍设 `CustomMinimumSize(0,64)`、勾选框仍是自己画贴图的 `Button`、文字仍吃满宽度）；外层多了「水平滚动关掉」这一层保险。仍需实机确认 |
| R2 | 主菜单多一颗按钮把原版按钮列撑高 | 低 | 原列 8×50=400px，容器 450px；插一颗 44–50px 的按钮 ⇒ 内容 ≈450，`alignment=1` 居中时最多上下各溢出 0–25px。**若实机觉得挤，可把按钮改成锚定在左下角的独立按钮**（一行改动） |
| R3 | 面板挂在主菜单节点下，返回主菜单时菜单被释放 ⇒ 面板跟着释放 | 低 | `BossConfigUi` 每次 `Open()` 都检查 `GodotObject.IsInstanceValid`；主菜单不存在时退回 `SceneTree.Root` |
| R4 | 局内按 F7 打开面板时，面板挡不住原版键盘焦点（左右方向键跑到背景按钮上） | 低 | 打开时 `GrabFocus` 到面板内第一颗可聚焦控件 + 整列 `SetupFocusNeighbors`（left/right = `NodePath(".")`，即不许横向跳出），与原版 BaseLib 页一致 |
| R5 | **联机消息（路线 A）仍是死的** ⇒ 依旧不能用「装 BaseLib 时走 BaseLib 面板」那条 | 中 | 见 §2。要「彻底联动」必须再做路线 A（1–2 天，中高风险），本次不做 |
| R6 | MLM「隔离模组加载」开着时的致命错误 | 中高 | **本次只消灭了一半**：配置页那条「继承 collectible 程序集里的类型」没了，但 `BossPicksMessage : ICustomMessage` **仍然是继承/实现关系** ⇒ 隔离开着时 `A non-collectible assembly may not reference a collectible assembly` **仍可能出现**。彻底解决 = 路线 A 也做完 |

---

## 6. 验收（本次实际跑过的）

### 6.1 改动的文件

| 文件 | 动作 |
|---|---|
| `src/Hooks/Config/ConfigWidgets.cs` | **新增**：BaseLib 那 6 个 helper 的本地替身（零 BaseLib 引用） |
| `src/Hooks/Config/BossConfigPanel.cs` | **由 `BossConfigModConfig.cs` 改名 + 改造**：不再继承 `SimpleModConfig`，`SetupConfigUI` → `Fill`，新增 `Build()`；**1100 行控件代码原样保留** |
| `src/Hooks/Config/BossConfigUi.cs` | **新增**：入口层（主菜单按钮 / 全屏自绘面板 / F7 / ESC / 调试开关） |
| `src/Hooks/Config/BossConfigBaseLibBootstrap.cs` | **删除**（`ModConfigRegistry.Register` + `NModConfigSubmenu` 那套） |
| `src/Hooks/Patches/BossConfigRegisterPatch.cs` | 改调 `BossConfigUi.Install`；删掉只为 BaseLib 注册兜底的 `NGame._Ready` 补丁 |
| `src/Hooks/Core/HotkeyRouter.cs` | 加 **F7 = 开关配置面板**、**ESC = 关面板**（只在面板开着时认 ESC） |
| `src/Hooks/Core/BaseLibPresence.cs` | 只改文案：缺 BaseLib 时不再说「配置界面不可用」 |
| `Core/BossConfig.cs` | **一个字节没改**（`charbosses_config.cfg` 的路径与键名全部保持原样） |

### 6.2 TypeRef 证明（同一个目标 113，改前 vs 改后）

```
改前（v0.2.1198 产物）: 指向 BaseLib 的 TypeRef 6 个 / MemberRef 8 个
改后（本次产物）      : 指向 BaseLib 的 TypeRef 2 个 / MemberRef 1 个
```

改后剩下的 2 个**正是路线 A（联机勾选广播）**，本次按要求没做：

```
-- BaseLib  (2 个 TypeRef)
   BaseLib.Abstracts.CustomMessageWrapper  [1 次成员引用: Send]
   BaseLib.Abstracts.ICustomMessage
```

⇒ **配置页侧已经是 0**（`BaseLib.Config.*` 一个都不剩）；`CharacterBosses.Impl115.dll` 也可以同样复核（结果一致）。
外壳 `CharacterBosses.dll` 一直是 0（6 个类型 / 70 个 TypeRef，程序集引用只有 sts2 + System.*）。

### 6.3 三个编译目标

```
-p:Sts2Target=111  →  0 个错误
-p:Sts2Target=113  →  0 个错误
-p:Sts2Target=115  →  0 个错误
```

（警告数与改前持平：111 = 202 / 113 = 227 / 115 = 227，新文件本身零新增警告。）

### 6.4 没验的

**实机没跑**（按指示不装机、不打包）。所以「面板在 0.115 的真实 UI 上长什么样」仍需一次实机回归，
检查清单：① 主菜单那颗按钮的位置/颜色/点击；② A1 地图行 + 5 列勾选格的落点（历史上最容易跑出屏幕的地方）；
③ 勾选一个 Boss 后配置有没有落盘（`charbosses_config.cfg` 的 mtime 变化）；④ A5「导出/复制」按钮；
⑤ 键盘：方向键在面板内循环、ESC 能关。
