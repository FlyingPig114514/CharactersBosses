# AGENTS.md - AI Agent 规范

本文件是 AI Agent（如 OpenCode）在此脚手架项目中的工作规范。

**在开始开发之前，必须先阅读 [`rules.md`](rules.md)。**

## 项目概览

这是一个 **Slay the Spire 2 Mod 脚手架**，使用 C# + Harmony 进行 Mod 开发。

- **开发规范**: `rules.md` / `rules_en.md` — 必读，约束所有开发行为
- **入口文件**: `src/ModEntry.cs` — 禁止修改
- **Hook 文件**: `src/Hooks/` 目录 — 按功能模块拆分文件
- **清单文件**: `src/com.vibecoding.sts2mod.json` — Mod 元数据（id、名称、版本等）
- **项目文件**: `src/Sts2ModScaffold.csproj` — .NET 10 类库

## 执行流程

### 0. 初始化 Mod 信息（首次必须执行）

**每个新 Mod 的第一步，必须先修改以下文件中的 Mod 身份信息：**

1. `src/com.vibecoding.sts2mod.json` — 修改 `id`（必须与文件夹名/DLL名一致）、`name`、`author`、`description`、`pck_name`
2. `src/ModEntry.cs` — 修改 `ModId`（与 manifest 的 `id` 一致）和 `ModName` 常量
3. 运行 `tools/rename-scaffold.ps1 -NewModName "你的Mod名"` 自动重命名 csproj、namespace、manifest 文件

**规则：**
- `id` 必须与文件夹名、DLL文件名、PCK文件名一致（详见 `rules.md`）
- `ModEntry.cs` 中的 `ModId`（Harmony 补丁 ID）必须与 manifest 的 `id` 一致
- 如果不执行此步骤，Mod 将以 "Sts2ModScaffold" 身份加载，可能与其他 Mod 冲突

### 1. 理解需求

当用户描述一个 Mod 需求时：
1. 使用 **ILSpy MCP** 反编译 `sts2.dll`，找到目标 Hook 的位置和签名
   - `decompile_type`: 查看类结构
   - `decompile_method`: 查看方法签名
   - **不要猜测签名，必须用 MCP 验证**
2. 查阅 `Modding-Tutorial/` 目录中的示例
3. 在 `docs/plans/` 下创建实现计划

### 2. 制定计划

**必须先在 `docs/plans/` 下创建计划文件，再编写代码。**

文件命名：`docs/plans/[功能名].md`

### 3. 编写代码

1. 编辑 `src/Hooks/` 下的 Hook 文件
2. 代码必须与计划一一对应
3. 使用 `Logger.Log()` 记录关键操作

### 4. 代码 Review

编写完代码后，逐条对照计划检查：
- [ ] 每个计划中的 Hook 都已实现
- [ ] 方法签名与 ILSpy MCP 反编译结果一致
- [ ] 代码逻辑与计划一致

### 5. 编译与安装

```powershell
install-mod.bat
```

### 6. 启动游戏并自动测试

**Agent 必须自行完成全部测试流程，使用脚本和 STS2MenuControl + STS2MCP 操作游戏。**

**前置条件：Steam 必须已启动并登录，否则游戏无法启动。启动前先检查 Steam 状态。**

#### 6.1 关闭已运行的游戏

```bash
powershell -ExecutionPolicy Bypass -File "tools\close_sts2.ps1"
```

#### 6.2 清除旧日志

```bash
powershell -Command "Remove-Item \"$env:APPDATA\SlayTheSpire2\logs\mod_log.txt\" -Force -ErrorAction SilentlyContinue; Remove-Item \"$env:APPDATA\SlayTheSpire2\logs\godot.log\" -Force -ErrorAction SilentlyContinue"
```

#### 6.3 启动游戏

**必须使用脚本启动游戏：**

```bash
powershell -ExecutionPolicy Bypass -File "tools\launch_sts2.ps1"
```

#### 6.4 等待游戏启动

```bash
powershell -ExecutionPolicy Bypass -File "tools\wait_sts2.ps1"
```

#### 6.5 使用 STS2MenuControl 控制主菜单

HTTP API on `localhost:8081`：

```bash
# 打开角色选择（单人）
curl -s -X POST http://localhost:8081/api/v1/menu -H "Content-Type: application/json" -d "{\"action\":\"open_character_select\"}"

# 选择角色
curl -s -X POST http://localhost:8081/api/v1/menu -H "Content-Type: application/json" -d "{\"action\":\"select_character\",\"option_index\":0}"

# 开始游戏
curl -s -X POST http://localhost:8081/api/v1/menu -H "Content-Type: application/json" -d "{\"action\":\"embark\"}"

# 创建多人房间（LAN）
curl -s -X POST http://localhost:8081/api/v1/menu -H "Content-Type: application/json" -d "{\"action\":\"open_multiplayer_host\",\"mode\":\"lan\",\"max_players\":4}"

# 标记准备就绪
curl -s -X POST http://localhost:8081/api/v1/menu -H "Content-Type: application/json" -d "{\"action\":\"set_ready\"}"
```

#### 6.6 使用 STS2MCP 操作游戏内

HTTP API on `localhost:15526`：

```bash
# 获取游戏状态
curl -s http://localhost:15526/api/v1/singleplayer

# 出牌
curl -s -X POST http://localhost:15526/api/v1/singleplayer -H "Content-Type: application/json" -d "{\"action\":\"combat_play_card\",\"card_index\":0,\"target\":\"ENEMY_ID\"}"

# 结束回合
curl -s -X POST http://localhost:15526/api/v1/singleplayer -H "Content-Type: application/json" -d "{\"action\":\"combat_end_turn\"}"

# 选择地图节点
curl -s -X POST http://localhost:15526/api/v1/singleplayer -H "Content-Type: application/json" -d "{\"action\":\"choose_map_node\",\"index\":0}"
```

#### 6.7 关闭游戏

```bash
powershell -ExecutionPolicy Bypass -File "tools\close_sts2.ps1"
```

等待进程完全退出（最多 10 秒）。

### 7. 检查日志确认 Mod 加载成功

```bash
powershell -ExecutionPolicy Bypass -File "tools\read_sts2_logs.ps1"
```

需要确认两点：
1. **godot.log** 中有 `Finished mod initialization for` — Mod 被加载
2. **mod_log.txt** 中有 `[Hook]` 开头的日志 — Hook 被触发

## MCP 工具使用

### ILSpy MCP — 代码反编译

用于理解游戏内部实现和验证 Hook 签名。**不要猜测签名，必须用 MCP 验证。**

所有工具都需要传 `assemblyPath` 参数，指向 `references/sts2.dll`。

- `decompile_type(assembly_path, type_name)` — 查看类结构
- `decompile_method(assembly_path, type_name, method_name)` — 查看具体方法签名
- `get_type_members(assembly_path, type_name)` — 快速查看成员列表
- `list_assembly_types(assembly_path)` — 列出程序集中的所有类型

### STS2MenuControl — 主菜单控制（端口 8081）

> 独立仓库：https://github.com/L4ntern0/STS2-MenuControl（install 时从 GitHub 克隆）

用于在主菜单中操作（角色选择、开始游戏、多人模式等）。**Agent 必须使用此 API 进行主菜单操作。**

| Action | 说明 |
|--------|------|
| `open_character_select` | 打开角色选择（单人模式） |
| `open_multiplayer_host` | 创建多人房间 |
| `select_character` | 选择角色 |
| `embark` | 开始新游戏 |
| `continue_run` | 继续存档 |
| `abandon_run` | 放弃存档 |
| `open_timeline` | 打开时间线 |
| `set_ready` / `set_unready` | 多人准备状态 |
| `get_lobby_status` | 查询房间信息 |
| `confirm_modal` / `dismiss_modal` | 弹窗交互 |
| `close_main_menu_submenu` | 关闭子菜单 |
| `return_to_main_menu` | 返回主菜单 |

### STS2MCP — 游戏内控制（端口 15526）

用于游戏中操作（战斗、地图、事件等）。**Agent 必须使用此 API 进行游戏内操作。**

| Action | 说明 |
|--------|------|
| `combat_play_card` | 出牌（需要 card_index，可能需要 target） |
| `combat_end_turn` | 结束回合 |
| `choose_map_node` | 选择地图节点 |
| `choose_event_option` | 选择事件选项 |
| `proceed` | 继续前进（奖励/事件后） |
| `select_card` / `confirm_selection` | 卡牌选择 |
| `skip_card_reward` | 跳过卡牌奖励 |
| `cancel_selection` | 取消选择 |
| `rewards_claim` | 领取奖励 |
| `rest_choose_option` | 休息站选项 |
| `shop_purchase` | 商店购买 |
| `deck_select_card` / `deck_confirm_selection` | 卡组编辑 |

## 红线 / 边界（2026-12-23 与用户逐条敲定）

**读写改删的范围**

- **工作区内**（本仓库）：自由读写改删。
- **工作区外，允许读写改删的只有三处**（用户明确授权）：
  1. `D:\AI\`（ACE-Step、音频渲染/分析产物）；
  2. 塔 1 / 塔 2 的游戏目录（`…\Slay the Spire 2\mods\`、`data_sts2_…\`、存档与 `%APPDATA%\SlayTheSpire2\logs`）；
  3. 打包产物目录 `.dist\`（在工作区内）。
- 其余外部路径**只读**（workshop 内容、游戏 pck、别人的模组 dll 都可以读，别写）。

**杀进程**

- 一般只杀 **SlayTheSpire2**（装机/读档前需要它退出）。
- 自己测试用的东西（卡住的 pwsh/python 脚本、子代理、自己起的临时进程）可以杀。
- **用户说「别杀游戏」时就不要杀**；没说的时候正常杀（杀完在汇报里讲一句）。
- 按 **pid 定点**杀优先；按映像名一刀切只在「就是那只游戏」时用。

**截图（用户让 Agent 自己测试时）**

- 需要看画面就用 `GetWindowRect` / `GetClientRect` + `PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)`，
  **不抢焦点、不动鼠标**；窗口必须不是独占全屏（游戏请用窗口化/无边框）。
- 截不到 / 拿不准就**交用户验收**，不要靠猜画面下结论。
- **结论只能出日志与量化数据**（mod_log / godot.log / 渲染后的 wav 分析），
  画面与手感是否通过一律由用户拍板。

**键鼠模拟**

- 优先走**不抢焦点**的通道：`STS2_MCP`（端口 15526，进程内控制战斗/地图/奖励）
  与我们的开发控制台通道。真正需要模拟键盘鼠标时才用，并且只在已启动的游戏窗口上做。

**Web / 浏览器**

- 本项目不做网页、不做前端，浏览器自动化与无头浏览器那一套**不适用**。

## 工作纪律（2026-12-23 敲定）

- **改完必须跑 `install-mod.bat`**，并确认输出里有
  `[verify] 3 份实现的版本串都是 vX.Y.ZZZZ  OK`。
  （2026-12-23 实测教训：`install-mod.bat` 里 111 目标的编译错误会被 `>nul` 吞掉，
  只有这一行 verify 能抓出「部署版本不一致」。）
  迭代期想省时间可以只 `build -p:Sts2Target=115`，但**装机前必须跑全量三目标**。
- **打包** = `install-mod.bat pack` → `.dist\CharacterBosses-vX.Y.ZZZZ.zip`；
  **上传创意工坊 / git push / GitHub Release 之前必须先问用户**（默认只在本地改动与提交）。
- **代码注释只写「为什么这么改」+ 版本号**（一两句），
  长篇的过程、日志、推断写进 `docs/plans/` 或提交信息 —— 不要把阶段性内容堆在长期文件里。
- `docs/plans/` **先查重再合并**，别无脑追加新文档。
- **用户问「为什么…」通常就是在让你改**；只有明确说「先别动代码」时才只汇报、不动手。

### 创意工坊更新说明（`workshop\changenote.txt`）—— 2026-12-26 用户明确要求（所有会话都要遵守）

> 用户原话：「你这更新的东西别一版本一写啊，我每次上传中间差了几十个版本，这么详细超 steam 上限
> 最后只能显示出几个版本的更新内容。你应该写的更概括一些，浓缩一些，保证玩家能大概看出来更新啥了
> 同时不超字数上限。让所有会话记住这一点」

- **一次上传 = 一段概括**，**不是一版本一条**。中间那几十个 v0.2.XXXX 合并成 3~5 个板块
  （例如「斗蛐蛐适配 / 收藏家藏品 / 其它」），每块下面 2~4 条面向玩家的短句。
- **字数上限：`changenote.txt` ≤ 4000 字节（UTF-8，约 1300 个汉字）**，最好 1~2 KB。
  `tools\mk-workshop-json.ps1` 已经硬拦 > 8000 字节、> 4000 字节会告警。
- **逐版本的细节不上传**：写进 `docs\plans\changenote-full-archive.md`（全文存档）与 git 提交信息。
  改完版本号后只往 `workshop\changenote.txt` 的**那一块**里增补/替换，别往上堆新版本条目。
- 面向玩家：说「现在用起来是什么样」，不要写内部实现、类名、日志原文、排障过程。
- 发布节奏由用户定：他可能隔几十个版本才上传一次，所以写说明时**先问「上次发的是哪版」**
  （当前记录见 `docs\plans\workshop-upload-charbosses.md` 的「已发布版本」表）。

## 文件规则

- **只修改** `src/Hooks/` 目录（和新建的计划文件）
- **首次使用时修改** `src/com.vibecoding.sts2mod.json`、`src/ModEntry.cs` 中的 Mod 身份信息
- **禁止修改** `src/ModEntry.cs` 的代码逻辑（Initialize 方法和 Logger）
- **禁止修改** `src/Sts2ModScaffold.csproj`
- **Mod 清单** 在 `src/*.json`
- **项目代码** 全部在 `src/` 目录下

## 编译与安装

### 首次安装（环境配置）

```powershell
.\install.bat
```

自动安装 .NET 10 SDK、.NET 8 运行时、Godot、ILSpy、STS2MCP、STS2MenuControl，配置 MCP 服务器。只需运行一次。

### 日常开发

```powershell
install-mod.bat
```

重新构建所有 Mod（脚手架 + STS2MenuControl）并安装到游戏。可加参数：`install-mod.bat "游戏路径"`

### 卸载

```powershell
uninstall-mod.bat
```

从游戏目录移除脚手架 Mod、STS2MCP 和 STS2MenuControl。

### 辅助脚本

| 脚本 | 用途 |
|------|------|
| `tools/rename-scaffold.ps1` | 重命名脚手架（自动修改 csproj、namespace、manifest） |
| `tools/launch_sts2.ps1` | 启动游戏 |
| `tools/close_sts2.ps1` | 关闭游戏 |
| `tools/wait_sts2.ps1` | 等待游戏启动（轮询检测） |
| `tools/read_sts2_logs.ps1` | 查看日志 |

## Mod 文件结构

游戏加载 Mod 时的结构要求见 [`rules.md`](rules.md) 规则4。

## 错误排查

### Mod 未加载
- 检查 `godot.log` 中的 `ERROR` 和 `WARNING`
- 确认清单中的 `id` 与文件夹名、DLL文件名一致
- 确认 `has_dll: true` 和 `has_pck: true` 已设置
- 确认 `mod_manifest.json` 包含 `pck_name` 字段
- 确认 DLL 和 PCK 文件都在游戏 `mods/` 目录的子文件夹下
- 注意：首次启动新 Mod 时游戏可能提示 "mods warning"，需在游戏中确认后才加载

### Hook 不生效
- 用 ILSpy MCP 验证方法签名是否匹配
- 检查 `[HarmonyPatch]` 属性是否正确
- 检查 `Logger.Log()` 是否在 `mod_log.txt` 中出现（确认 Hook 被调用）

### 编译失败
- 确认已运行过 `install.bat`（自动安装 .NET 10 SDK）
- 检查 `references/` 下是否有 `sts2.dll`、`0Harmony.dll`、`GodotSharp.dll`
- 检查 csproj 中的 `GameDir` 路径是否指向正确的游戏目录

<!-- dsh-openwolf:start -->
# Code Map
Generated 2026-12-23T14:40:04.411Z · 1117 files · 190683 lines · 0.43s

## ./
- `HOWTO-new-mod.md` — 107 lines · 这个目录是**复用资产库**，不是可以直接开工的项目根 —— 里面的 `src/` 是原始脚手架
- `LICENSE` — 21 lines · MIT License
- `README.md` — 96 lines · 把《杀戮尖塔 2》**每一幕的 Boss 战换成由原版玩家角色扮演的 Boss**。灵感来自 1 代模组「崩坠（Downfall）」。
- `README_en.md` — 105 lines · Replaces **every act boss in Slay the Spire 2 with a boss played by one of the vanilla characters**.
- `characterbosses_desync.txt` — 23 lines · ===== 2026-12-22 15:27:48（房主）=====
- `characterbosses_desync（1）.txt` — 23 lines · ===== 2026-12-22 16:18:46（客人）=====
- `fmodoutput.wav` — 0 lines · [file too large]
- `install-mod.bat` — 262 lines · @echo off
- `install.bat` — 2 lines · @echo off
- `install.ps1` — 972 lines · [CmdletBinding()]
- `open-source.bat` — 23 lines · @echo off
- `open-sts2-project.bat` — 30 lines · @echo off
- `powershell` — 0 lines
- `rules.md` — 256 lines · ```
- `rules_en.md` — 245 lines · ```
- `skin_changer.json` — 549 lines · {
- `uninstall-mod.bat` — 96 lines · @echo off

## content/localization/deu
- `content/localization/deu/ascension.json` — 9 lines · {
- `content/localization/deu/cards.json` — 10 lines · {
- `content/localization/deu/encounters.json` — 133 lines · {
- `content/localization/deu/intents.json` — 10 lines · {
- `content/localization/deu/monsters.json` — 257 lines · {
- `content/localization/deu/powers.json` — 196 lines · {
- `content/localization/deu/relics.json` — 17 lines · {

## content/localization/eng
- `content/localization/eng/ascension.json` — 9 lines · {
- `content/localization/eng/cards.json` — 10 lines · {
- `content/localization/eng/encounters.json` — 132 lines · {
- `content/localization/eng/intents.json` — 10 lines · {
- `content/localization/eng/monsters.json` — 253 lines · {
- `content/localization/eng/powers.json` — 196 lines · {
- `content/localization/eng/relics.json` — 17 lines · {

## content/localization/esp
- `content/localization/esp/ascension.json` — 9 lines · {
- `content/localization/esp/cards.json` — 10 lines · {
- `content/localization/esp/encounters.json` — 133 lines · {
- `content/localization/esp/intents.json` — 10 lines · {
- `content/localization/esp/monsters.json` — 257 lines · {
- `content/localization/esp/powers.json` — 196 lines · {
- `content/localization/esp/relics.json` — 17 lines · {

## content/localization/fra
- `content/localization/fra/ascension.json` — 9 lines · {
- `content/localization/fra/cards.json` — 10 lines · {
- `content/localization/fra/encounters.json` — 133 lines · {
- `content/localization/fra/intents.json` — 10 lines · {
- `content/localization/fra/monsters.json` — 257 lines · {
- `content/localization/fra/powers.json` — 196 lines · {
- `content/localization/fra/relics.json` — 17 lines · {

## content/localization/ind
- `content/localization/ind/ascension.json` — 9 lines · {
- `content/localization/ind/cards.json` — 10 lines · {
- `content/localization/ind/encounters.json` — 133 lines · {
- `content/localization/ind/intents.json` — 10 lines · {
- `content/localization/ind/monsters.json` — 257 lines · {
- `content/localization/ind/powers.json` — 196 lines · {
- `content/localization/ind/relics.json` — 17 lines · {

## content/localization/ita
- `content/localization/ita/ascension.json` — 9 lines · {
- `content/localization/ita/cards.json` — 10 lines · {
- `content/localization/ita/encounters.json` — 133 lines · {
- `content/localization/ita/intents.json` — 10 lines · {
- `content/localization/ita/monsters.json` — 257 lines · {
- `content/localization/ita/powers.json` — 196 lines · {
- `content/localization/ita/relics.json` — 17 lines · {

## content/localization/jpn
- `content/localization/jpn/ascension.json` — 9 lines · {
- `content/localization/jpn/cards.json` — 10 lines · {
- `content/localization/jpn/encounters.json` — 133 lines · {
- `content/localization/jpn/intents.json` — 10 lines · {
- `content/localization/jpn/monsters.json` — 257 lines · {
- `content/localization/jpn/powers.json` — 196 lines · {
- `content/localization/jpn/relics.json` — 17 lines · {

## content/localization/kor
- `content/localization/kor/ascension.json` — 9 lines · {
- `content/localization/kor/cards.json` — 10 lines · {
- `content/localization/kor/encounters.json` — 133 lines · {
- `content/localization/kor/intents.json` — 10 lines · {
- `content/localization/kor/monsters.json` — 257 lines · {
- `content/localization/kor/powers.json` — 196 lines · {
- `content/localization/kor/relics.json` — 17 lines · {

## content/localization/pol
- `content/localization/pol/ascension.json` — 9 lines · {
- `content/localization/pol/cards.json` — 10 lines · {
- `content/localization/pol/encounters.json` — 133 lines · {
- `content/localization/pol/intents.json` — 10 lines · {
- `content/localization/pol/monsters.json` — 257 lines · {
- `content/localization/pol/powers.json` — 196 lines · {
- `content/localization/pol/relics.json` — 17 lines · {

## content/localization/ptb
- `content/localization/ptb/ascension.json` — 9 lines · {
- `content/localization/ptb/cards.json` — 10 lines · {
- `content/localization/ptb/encounters.json` — 133 lines · {
- `content/localization/ptb/intents.json` — 10 lines · {
- `content/localization/ptb/monsters.json` — 257 lines · {
- `content/localization/ptb/powers.json` — 196 lines · {
- `content/localization/ptb/relics.json` — 17 lines · {

## content/localization/rus
- `content/localization/rus/ascension.json` — 9 lines · {
- `content/localization/rus/cards.json` — 10 lines · {
- `content/localization/rus/encounters.json` — 133 lines · {
- `content/localization/rus/intents.json` — 10 lines · {
- `content/localization/rus/monsters.json` — 257 lines · {
- `content/localization/rus/powers.json` — 196 lines · {
- `content/localization/rus/relics.json` — 17 lines · {

## content/localization/spa
- `content/localization/spa/ascension.json` — 9 lines · {
- `content/localization/spa/cards.json` — 10 lines · {
- `content/localization/spa/encounters.json` — 133 lines · {
- `content/localization/spa/intents.json` — 10 lines · {
- `content/localization/spa/monsters.json` — 257 lines · {
- `content/localization/spa/powers.json` — 196 lines · {
- `content/localization/spa/relics.json` — 17 lines · {

## content/localization/tha
- `content/localization/tha/ascension.json` — 9 lines · {
- `content/localization/tha/cards.json` — 10 lines · {
- `content/localization/tha/encounters.json` — 133 lines · {
- `content/localization/tha/intents.json` — 10 lines · {
- `content/localization/tha/monsters.json` — 257 lines · {
- `content/localization/tha/powers.json` — 196 lines · {
- `content/localization/tha/relics.json` — 16 lines · {

## content/localization/tur
- `content/localization/tur/ascension.json` — 9 lines · {
- `content/localization/tur/cards.json` — 10 lines · {
- `content/localization/tur/encounters.json` — 133 lines · {
- `content/localization/tur/intents.json` — 10 lines · {
- `content/localization/tur/monsters.json` — 257 lines · {
- `content/localization/tur/powers.json` — 196 lines · {
- `content/localization/tur/relics.json` — 17 lines · {

## content/localization/zhs
- `content/localization/zhs/ascension.json` — 9 lines · {
- `content/localization/zhs/cards.json` — 10 lines · {
- `content/localization/zhs/encounters.json` — 132 lines · {
- `content/localization/zhs/intents.json` — 10 lines · {
- `content/localization/zhs/monsters.json` — 253 lines · {
- `content/localization/zhs/powers.json` — 197 lines · {
- `content/localization/zhs/relics.json` — 17 lines · {

## content/localization/zht
- `content/localization/zht/ascension.json` — 9 lines · {
- `content/localization/zht/cards.json` — 10 lines · {
- `content/localization/zht/encounters.json` — 133 lines · {
- `content/localization/zht/intents.json` — 10 lines · {
- `content/localization/zht/monsters.json` — 286 lines · {
- `content/localization/zht/powers.json` — 196 lines · {
- `content/localization/zht/relics.json` — 17 lines · {

## docs
- `docs/bosses.md` — 110 lines · > 登记规则：**「第几层 + 某角色的第几号」**。同一角色在同一场战斗里最多一只；主 Boss 的角色整局不重复。
- `docs/index.html` — 20 lines · <!DOCTYPE html>
- `docs/安装说明.txt` — 0 lines · [file too large]

## docs/plans
- `docs/plans/HANDOVER-bgm-and-config.md` — 621 lines · > 本文件是**给新会话看的唯一入口**。先读它，再读 `docs/plans/config-ui-and-bgm.md`（规格原文）
- `docs/plans/HANDOVER-chef-darksoulcut-intent.md` — 130 lines · > 写于 2026-12-23，给新会话的**唯一入口**。本轮上下文已用尽，只差这一件事没做完。
- `docs/plans/HANDOVER-defect-dark-rats.md` — 203 lines · > 写于 2026-12-21。**这份文件是新会话的唯一入口**：读完它 + `docs/plans/boss-defect-blackorb-redo.md`（用户逐字需求在 §1）就能接手。
- `docs/plans/HANDOVER-grand-finale-100pct.md` — 163 lines · > ## ⚠️ 2026-12-16（v0.2.1320）：这条「100%」曾经是**测错的**，实机只有 96.71%
- `docs/plans/HANDOVER-intent-1410-regressions.md` — 319 lines · > 写于 2026-12-18。**这份文件是唯一入口**，读完就能接手。
- `docs/plans/acestep-local-setup.md` — 206 lines · > **一句话**：给本机装一套能用显卡跑的 AI 音乐生成（ACE-Step 3.5B），用来给模组里的 Boss 做**分段** BGM；目前环境搭了一半，卡在 PyTorch cu128 下载太慢。
- `docs/plans/act3-boss-eradicate-bone.md` — 82 lines · > 状态：**待实现**。用户设计，逐字要点见 §1；ID 已核对（§2）。
- `docs/plans/act3-boss-instrumentation.md` — 249 lines · > 只读分析。全部数字来自 `.tmp/analyze-act3-instruments.py`（终端输出同时落盘到 `.tmp/act3-instrument-report.txt`）：
- `docs/plans/act3-meter-analysis.md` — 480 lines · > 写于 2026-12-13。**纯分析文档**：没有改任何 `.cs`、没有改谱、没有重渲染音频、没有动版本号。
- `docs/plans/arena-1173-todo.md` — 63 lines · > 上下文已被本会话耗尽，这份是**可直接执行**的清单。当前已部署版本 **v0.2.1172**。
- `docs/plans/arena-beast-intent-and-wallclock.md` — 194 lines · > 代码落在 v0.2.1195 源码之后（版本号由用户改）。三处改动：
- `docs/plans/arena-colosseum.md` — 57 lines · > 状态：**第一步已落地（v0.2.1114）**，第二步（回合推进）待做。
- `docs/plans/arena-matchups.md` — 137 lines · > 用户 2026-12-09 口述的完整需求。**本文件是唯一权威记录**；§1 是用户原话（逐条），
- `docs/plans/arena-round-and-ceremonial-beast.md` — 128 lines · > 代码落在 **v0.2.1191 源码之后、版本号待用户改**。三处全部挂在 `ArenaCompat.NoRealPlayers`
- `docs/plans/baselib-dependency.md` — 363 lines · > 写于 2026-12-11。**只出结论、不改代码、不动清单**。
- `docs/plans/boss-defect-blackorb-redo.md` — 174 lines · > 用户 2026-12-21 口述设计（逐字保存在 §1）。**进阶 / 恐惧提升暂时不做**（用户：「我先看看强度」）。
- `docs/plans/boss-defect-claw.md` — 77 lines · > 用户 2026-10-24 口述设计。本文件是**唯一权威记录**，改设计先改这里。
- `docs/plans/boss-defect-dark-orb.md` — 262 lines · > 用户 2026-10-26 晚设计稿。卡组 / 遗物 / 剧本 / 特殊效果 / 进阶全部按稿件实现。
- `docs/plans/boss-ethereal-bone.md` — 67 lines · > 用户设计（2026-11-09 口述，逐字原话保存在 `src/Hooks/Core/EtherealBoneScript.cs` 的类注释里）。
- `docs/plans/boss-fool-tarot.md` — 153 lines · > 状态：**需求已收齐，代码在建（分步落地）**。
- `docs/plans/boss-hover-preview.md` — 149 lines · > 写于 2026-12-22。用户需求逐字见 §1。落地代码：`src/Hooks/Config/BossHoverPreview.cs`、
- `docs/plans/boss-ironclad-anger.md` — 97 lines · > 用户口述（2026-10-23），本文件是唯一权威记录。**暂时把一层 Boss 固定成他**。
- `docs/plans/boss-ironclad-bleed.md` — 144 lines · > 用户 2026-10-27 口述设计。**本文件是唯一权威记录**，改设计先改这里。
- `docs/plans/boss-ironclad-boulder-v2.md` — 71 lines · > ⚠ 本文件先记录**用户原话**。实现前需按 `docs/plans/cards-*.md` / `game-object-lookup.tsv` 逐个核对类名（下表「待核对」项）。
- `docs/plans/boss-ironclad-boulder.md` — 106 lines · > 用户 2026-10-27 口述设计。**本文件是唯一权威记录**，改设计先改这里。
- `docs/plans/boss-ironclad-ember.md` — 146 lines · > 状态：**设计已记录，代码未开工**。用户 2026-11-29 转述粉丝投稿，并说「我看着有点儿超模，做好削弱乃至重做的准备」。
- `docs/plans/boss-ironclad-vulnerable.md` — 59 lines · > 用户 2026-10-24 首次设计，**2026-10-25 大改**（本文件记录的是大改后的版本）。
- `docs/plans/boss-juggler.md` — 128 lines · > 用户 2026-11-02 口述设计。**本文件是唯一权威记录**，改设计先改这里。
- `docs/plans/boss-king-regent.md` — 316 lines · > 状态：**已实现**（v0.2.317）。用户 2026-11-02 设计稿原话见 §1，实现落点见 §6。
- `docs/plans/boss-lineups.md` — 75 lines · > 用户 2026-10-23：单人每层 Boss 等概率；双人 1/2 层三选二、3 层两套组合等概率；进阶 10 两场都打、先后随机。
- `docs/plans/boss-necrobinder-flesh.md` — 362 lines · > 用户设计（2026-11-10 口述，逐字原话保存在 `src/Hooks/Core/FleshBoneScript.cs` 的类注释里）。
- `docs/plans/boss-regent-bombard.md` — 113 lines · > 「增强轰击储，他全难度获得药水腰带（使他有2个药水栏位），战斗开始时带有2瓶马萨雷斯的赠礼。
- `docs/plans/boss-regent-choice.md` — 220 lines · > 用户 2026-11-10 设计。状态：**代码已落地，待实机验证**（v0.2.559）。
- `docs/plans/boss-regent-star.md` — 89 lines · > 用户 2026-10-28 口述设计。**本文件是唯一权威记录**，改设计先改这里。
- `docs/plans/boss-selection-a2.md` — 133 lines · > 用户 2026-11-06 的需求原话：
- `docs/plans/boss-silent-bladedancer.md` — 133 lines · > 用户设计。前两个 Boss：灾厄骨（亡灵契约师，第一幕）、能力机（故障机器人，第三幕）。
- `docs/plans/boss-silent-brewer.md` — 145 lines · > 状态：**第一版（药水栏位 + 喝药）已实现**；进阶 / 多人站位**未做**（用户 2026-10-25 明确说先做出来实验）。
- `docs/plans/boss-silent-poisoner.md` — 165 lines · > 用户设计。当前**只做特殊效果**，卡组 / 遗物 / 意图尚未设计（先用占位卡组）。
- `docs/plans/boss-silent-sly.md` — 198 lines · > 用户 2026-10-26 晚给的设计稿。下面是**用户原话**（逐字保留）＋ 已核对过的游戏对象映射＋实现要点。
- `docs/plans/boss-snake-eyes-and-event-machine.md` — 213 lines · > 状态：**已全部落地**。蛇眼猎（`SILENT_SNECKO`）落地 v0.2.337；事件机（`DEFECT_EVENT`）落地 v0.2.338。
- `docs/plans/boss-soul-bone.md` — 259 lines · > 用户口述（2026-10-23）：「暂时先不搞联机（不用每次打包）。继续做新boss。2层boss灵魂骨 … 然后暂时把2层boss固定为她」
- `docs/plans/boss-table-check-2026-11-11.md` — 93 lines · 对象：`玩家角色当Boss——Boss意图表.new.xlsx`（9 个页签）。备份：`.tmp/xlsx_backup.xlsx`（改动前原样）。
- `docs/plans/boss-variants-and-multiplayer-roster.md` — 117 lines · > 用户原话（本次改动的唯一依据）：
- `docs/plans/boss-watcher-divinity.md` — 0 lines · [file too large]
- `docs/plans/boss-watcher-print.md` — 163 lines · > 状态：**已实现并装机**（v0.2.712，107/111 两个目标 0 错误，本地化 16 语言检查全绿）。
- `docs/plans/boss-watcher-rushdown.md` — 100 lines · > 用户设计，2026-11-18 逐字给出。**内部名用「猛虎下山」的英文**（`Rushdown`）。
- `docs/plans/brewer-intent-values-2026-10-26.md` — 446 lines · > 用户原话（这一批需求的来源）：
- `docs/plans/brewer-potion-row-2026-10-26b.md` — 219 lines · > 装机 DLL：`sha256 F16AE2830ABFD2F0CD22AEF7B1C4B6DE1191B3F52EA0FBFC205A9FC4E7FFF401`（**v0.2.12**）。
- `docs/plans/buildinfo-tag-archive.md` — 0 lines · [file too large]
- `docs/plans/cards-colorless.md` — 84 lines · > 自动生成。任何角色都能往卡组里塞无色牌。
- `docs/plans/cards-defect.md` — 146 lines · > 自动生成（`tools\gen-card-lists.ps1`）：费用/类型/稀有度/数值来自 `sts2.dll` 反编译，名字/效果来自游戏官方中文本地化。
- `docs/plans/cards-ironclad.md` — 144 lines · > 自动生成（`tools\gen-card-lists.ps1`）：费用/类型/稀有度/数值来自 `sts2.dll` 反编译，名字/效果来自游戏官方中文本地化。
- `docs/plans/cards-necrobinder.md` — 146 lines · > 自动生成（`tools\gen-card-lists.ps1`）：费用/类型/稀有度/数值来自 `sts2.dll` 反编译，名字/效果来自游戏官方中文本地化。
- `docs/plans/cards-regent.md` — 146 lines · > 自动生成（`tools\gen-card-lists.ps1`）：费用/类型/稀有度/数值来自 `sts2.dll` 反编译，名字/效果来自游戏官方中文本地化。
- `docs/plans/cards-silent.md` — 146 lines · > 自动生成（`tools\gen-card-lists.ps1`）：费用/类型/稀有度/数值来自 `sts2.dll` 反编译，名字/效果来自游戏官方中文本地化。
- `docs/plans/changelog-history.md` — 0 lines · [file too large]
- `docs/plans/character-voice-guide.md` — 186 lines · > 为什么有这份文档：`docs/plans/ancients-dialogue.md` 那份是**游戏本体的逐字原文**
- `docs/plans/charbosses.md` — 0 lines · [file too large]
- `docs/plans/colosseum-intent-cost.md` — 216 lines · > 写于 2026-12-07 深夜。当前已部署 **v0.2.1124**。
- `docs/plans/colosseum-no-forced-buffs.md` — 213 lines · > 状态：**已实现，两个目标 0 error**（v0.2.1189，2026-12-10）。未装机 / 未打包（用户自己做）。
- … 121 more file(s)

## docs/plans/_recon
- `docs/plans/_recon/AttackCommand.txt` — 1143 lines · namespace MegaCrit.Sts2.Core.Commands.Builders;
- `docs/plans/_recon/BWishWatcher.txt` — 187 lines · namespace Watcher.Code.Cards.Rare;
- `docs/plans/_recon/CardCmd.txt` — 0 lines · [file too large]
- `docs/plans/_recon/CardModel.111.txt` — 0 lines · [file too large]
- `docs/plans/_recon/CardPoolModel.111.txt` — 97 lines · namespace MegaCrit.Sts2.Core.Models;
- `docs/plans/_recon/CustomMessageWrapper.txt` — 134 lines · namespace BaseLib.Abstracts;
- `docs/plans/_recon/DarkOrb.txt` — 219 lines · namespace MegaCrit.Sts2.Core.Models.Orbs;
- `docs/plans/_recon/Intents.txt` — 222 lines · namespace MegaCrit.Sts2.Core.MonsterMoves.Intents;
- `docs/plans/_recon/NCard.111.txt` — 0 lines · [file too large]
- `docs/plans/_recon/NGame-members.txt` — 141 lines · M public System.Void _EnterTree()
- `docs/plans/_recon/NPower.txt` — 571 lines · namespace MegaCrit.Sts2.Core.Nodes.Combat;
- `docs/plans/_recon/NPowerContainer.txt` — 249 lines · namespace MegaCrit.Sts2.Core.Nodes.Combat;
- `docs/plans/_recon/NRollingBoulderVfx.txt` — 743 lines · namespace MegaCrit.Sts2.Core.Nodes.Vfx;
- `docs/plans/_recon/NRun-members.txt` — 36 lines · M public static MegaCrit.Sts2.Core.Nodes.NRun Create(MegaCrit.Sts2.Core.Runs.RunState state)
- `docs/plans/_recon/PowerCmd.txt` — 1387 lines · namespace MegaCrit.Sts2.Core.Commands;
- `docs/plans/_recon/PowerModel-methods.txt` — 9 lines · public virtual System.Threading.Tasks.Task AfterApplied(Creature? applier, CardModel? cardSource)
- `docs/plans/_recon/PowerModel.txt` — 738 lines · namespace MegaCrit.Sts2.Core.Models;…
(rendered map truncated at 16384 bytes)
<!-- dsh-openwolf:end -->
