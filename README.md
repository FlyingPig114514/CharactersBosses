# 玩家角色Boss / Characters Bosses

把《杀戮尖塔 2》**每一幕的 Boss 战换成由原版玩家角色扮演的 Boss**。灵感来自 1 代模组「崩坠（Downfall）」。

- 创意工坊：**玩家角色Boss (Characters Bosses)** — 物品 id `3830639796`
- **不走创意工坊 / 想装离线包**：从 [**GitHub Releases**](https://github.com/FlyingPig114514/CharactersBosses/releases/latest) 下载 `CharacterBosses-v*.zip`（每个版本都贴在那里）
- 可选联动：**[BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127)** —— 设置界面由本模组自绘（主菜单「角色Boss设置」按钮 / 游戏内 F7），**不装也能玩**；装了只多「多人联机时同步房主设置」。⚠ 用 MLM 模组启动器时别开「隔离模组加载」，否则启动就崩（默认关闭，保持默认即可）
- 一个包同时支持 **0.111（正式）/ 0.113（测试分支）/ 0.115（主线）**（游戏只加载 11 KB 外壳，它探测版本后载入对应实现，你不需要管）

## 这是什么

铁甲战士 / 静默猎手 / 故障机器人 / 亡灵契约师 / 储君 / 愚者 —— 这些原版角色会作为 Boss 站到你对面（另有 7 只**观者** Boss，要先装观者模组）：

- 有**自己的卡组和遗物**（真的会打出自己职业的牌）；
- 出牌由**固定剧本**驱动，意图可预测（不像随机 AI）；
- 每个档位都有一个**独特特殊效果**（例如「引雷针」「征召上前」「一心化万」）；
- 血量按涅奥的祝福逐幕增长，比玩家更肉。

目前共 **43 个档位**，按「**第几层 + 某角色的第几号**」登记：**一层 12 / 二层 13 / 三层 18**。
其中 **7 个是观者 Boss** —— 需要同时装载本模组和 [Boninall 版（3747526116）](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526116) 或 [Lamall 版（3747492505）](https://steamcommunity.com/sharedfiles/filedetails/?id=3747492505) 的观者 mod 才会出现（两者都装时优先用 Boninall 版）。

- 一层：猎人 1 号奇巧猎 / 猎人 2 号蛇咬猎 / 故障 1 号黑球机 / 故障 2 号电球机 / 亡灵 1 号灾厄骨 / 亡灵 2 号血肉骨 / 储君 1 号碎屑储 / 储君 2 号轰击储 / 铁甲 1 号愤怒战 / 铁甲 2 号打击战 / 观者 1 号预见观 / 观者 2 号疾风观
- 二层：猎人 1 号涂毒猎 / 猎人 2 号蛇眼猎 / 故障 1 号物理机 / 故障 2 号彩虹机 / 亡灵 1 号灵魂骨 / 亡灵 2 号虚无骨 / 储君 1 号铸剑储 / 储君 2 号王储 / 储君 3 号仆从储 / 铁甲 1 号放血战 / 铁甲 2 号杂耍战 / 观者 1 号印牌观 / 观者 2 号保留观
- 三层：猎人 1 号刀猎 / 猎人 2 号炼药猎 / 猎人 3 号华丽猎 / 故障 1 号能力机 / 故障 2 号事件机 / 故障 3 号状态机 / 亡灵 1 号根除骨 / 亡灵 2 号养手骨 / 储君 1 号无色储 / 储君 2 号辉星储 / 储君 3 号抉择储 / 铁甲 1 号易伤战 / 铁甲 2 号巨石战 / 铁甲 3 号添柴战 / 愚者 1 号塔罗愚 / 观者 1 号神格观 / 观者 2 号欧米伽观 / 观者 3 号红蓝观

本模组现在还有**附属模组**：[**玩家boss：蕾忍**（3857148371）](https://steamcommunity.com/sharedfiles/filedetails/?id=3857148371) —— 它额外加了 3 只蕾忍 Boss（刀忍 / 手忍 / 嘉豪），需要同时装上本模组和**蕾忍 mod**（[3747530622](https://steamcommunity.com/sharedfiles/filedetails/?id=3747530622)）才能正常使用。

**完整的「Boss ↔ 特殊效果 ↔ 控制台点名指令」表见 [`docs/bosses.md`](docs/bosses.md)。**

## 安装

**创意工坊（推荐）**：订阅本模组（建议顺手订阅 BaseLib，联机同步设置要用），游戏内「模组」里勾上并重启。

**GitHub Releases（离线包）**：到 [Releases](https://github.com/FlyingPig114514/CharactersBosses/releases) 下载最新那版的
`CharacterBosses-v*.zip`，把里面的 `CharacterBosses` 文件夹整个解压到
`<Steam>\steamapps\common\Slay the Spire 2\mods\`（同样要在游戏内「模组」里勾上）。

**手动拼装**：把 `CharacterBosses` 文件夹整个解压到 `<Steam>\steamapps\common\Slay the Spire 2\mods\`，
这几个文件缺一不可（`CharacterBosses.dll` / `CharacterBosses.json` / `CharacterBosses.pck` / `CharacterBosses.Impl111|113|115.dll.bin`）。
详细说明见包内 `安装说明.txt`。

**卸载**：删掉 `mods\CharacterBosses\` 整个文件夹（配置与本机日志在 `%APPDATA%\SlayTheSpire2\` 下）。

## 联机

- 最多 **5 人**（装了观者 mod 可到 **6 人**）。多人时**不增加 Boss 血量**，而是**增加 Boss 数量**（Boss 数 = 玩家数）。
- 每名玩家被一只 Boss **「跟踪锁定」**：该 Boss 的单体攻击、随机攻击、充能球、单体特殊效果只影响这一名玩家；群体攻击照常打所有人。
- 一只 Boss 被打死 → 被它锁定的玩家解除锁定；一名玩家倒下 → 那只 Boss 改锁「锁定层数最少」的幸存者。
- 同一场战斗里**每个角色最多出现一只**（不会同时出刀猎 + 炼药猎）；**主 Boss 的角色整局不重复**。

> ⚠ **联机请所有机器更新到同一版本，并保持同一份玩法设置**。不同版本/不同设置会算出不同阵容 ⇒ 直接「数据不同步」。
> 真遇到不同步，请把**两端的 `mod_log.txt`**（`%APPDATA%\SlayTheSpire2\logs\`）一起发给作者。

## 配置（游戏内「模组配置 → CharacterBosses」，或主菜单「角色Boss设置」/ F7）

| 项 | 说明 |
|---|---|
| A1 · 地图与 Boss 选择 | 按 3 幕列出所有地图（**非原版地图默认关闭**）。勾上的地图会在下面直接展开一片勾选格：**一列 = 一个角色**（猎 → 机 → 骨 → 储 → 战 → 愚者 → 观者），竖着排出它在本幕的所有设计；每个角色至少留 1 个（**第三幕 2 个**），取消到下限以下会被界面拦住。主 Boss 从勾选里抽；多人时以房主为准，第 2 只起的「搭子」仍从整幕候补抽 |
| A2 · 与原本 Boss 共用匹配池 / 一定不替换 | 开启后，被替换的地图改成「原本 Boss / 角色 Boss」随机抽一边；子项可让进阶 10 第三幕固定一场原本、一场角色。（装了工坊「自定义 Boss 池 (BossPool)」时本节整层让位给它的池子） |
| A3 · 涅奥的祝福（玩家版） | 让「涅奥的祝福」也进玩家的先古选项池：主开关 = 在涅奥的第三个（代价）先古选项里参与随机；子开关 = 一定出现 |
| A4 · 本地对战数据（默认关） | 开启后每场 Boss 战记一行到本机文件（幕/场、进阶、人数、Boss 血量、回合数、种子等）；同段里还有「导出对战数据」与「上传数据」（**匿名**，不写 SteamID / 昵称，仅 A4 开启时可用，随时可关） |
| A5 · 日志在哪 / 一键导出 | 显示本机日志路径并一键打包导出（反馈 bug 时发给作者） |
| A6 · Boss 战 BGM 来源 | ①原版其他 Boss 的音乐（默认）②一代 Boss 音乐；另有附加开关「本模组自制的音乐替换部分 boss 战音乐」（默认开，目前作用于神格观 / 华丽猎） |
| B1 · 斗蛐蛐（怪物乱斗） | 只有装了怪物乱斗模组才会出现 |

## 已知问题

- **联机仍可能偶发不同步**：为了兼顾单人与多人，Boss 强度很难平衡，这也是 A5 数据收集存在的原因。
- 与其它模组的兼容性以实际运行为准；出问题时请附 `mod_log.txt`。

## 鸣谢 / 声明

本模组使用了《杀戮尖塔 2》本身的美术资源、《杀戮尖塔》与《杀戮尖塔 2》的音乐，以及《杀戮尖塔》
模组「崩坠（Downfall）」的美术资源。以上素材版权归各自作者（MegaCrit 与崩坠模组作者）所有；
本模组**仅供免费、非商业性使用**，不以任何形式出售或收费，原作者要求时可随时移除相关内容。
除此之外的内容（代码、Boss 设计等）均为原创（仅少量 Boss 参考了崩坠中的设计）。

代码由 DeepSeek-Harness 编写，作者仅负责策划与设计。
感谢所有投稿、测试、反馈的朋友！作者 B 站：**疯狂的飞猪_**

## 开发

- 构建 / 部署 / 打包 / 上传工坊：`install-mod.bat`（默认只安装；带 `pack` 参数才打包）、`tools\pack-dist.ps1`
- 版本管理：见 [`docs/plans/git-github-workflow.md`](docs/plans/git-github-workflow.md)
- 代码规范与目录约定：`AGENTS.md`、`rules.md`、`rules_en.md`
- 各 Boss 设计稿与排查记录：`docs/plans/`
- 多版本实现：`src/CharacterBosses.csproj` 有 `Sts2Target=111|113|115` 三个目标，产物是
  `CharacterBosses.Impl111.dll.bin` / `CharacterBosses.Impl113.dll.bin` / `CharacterBosses.Impl115.dll.bin`，由 `loader/` 的外壳在运行时挑一个加载（`.bin` 扩展名是为了不让 CVC 等扫描器把这些实现当成独立模组）。

## 许可证

见 [`LICENSE`](LICENSE)。
