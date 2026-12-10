# 设置页（ModConfig）16 语言化 —— 实施方案

> 用户 2026-12-09：「本模组设置界面支持其它语言吗？」→ 结论：**不支持，全是硬编码中文**；
> 用户要求：**全 16 语言**，并让我参考「当初 Boss 特殊效果那轮」的做法（那次是**多子代理并行翻译**）。
> 当前已装机版本 **v0.2.1184**。

## 1. 当初那轮是怎么做的（可作为模板）

见 `docs/plans/boss-watcher-divinity.md` 第 4 轮（2026-11-15）：

- 文案不是塞在 C# 里，而是**进 `content/localization/<loc>/*.json` 的表**（`monsters.json` / `powers.json` / `encounters.json`）；
- 每加一批键就**16 种语言全部补齐**（zhs/zht 中文，其余英文起手，再逐语言翻）；
- 最后跑 `tools/check-localization.ps1` 要求**全绿**（它会检查 16 个语言目录里键是否齐、有没有空值）；
- 具体翻译是靠**多子代理并行**完成的（一种或几种语言一个代理），主代理只负责「抽键 → 合并 → 校验 → 编译」。

## 2. 这次的不同点

设置页的文案在 `src/Hooks/Config/BossConfigModConfig.cs` 里**直接以中文字面量**传给
`CreateSectionHeader / InfoLabel / RowLabel / StateText*`，走的是 BaseLib 的 `SimpleModConfig` 构建路径，
**完全不经过 LocManager** ⇒ 加 loc 表键也不会自动生效。

所以有两条路：

| 方案 | 做法 | 优点 | 缺点 |
|---|---|---|---|
| **A（推荐）** | 新增 `src/Hooks/Config/ConfigLoc.cs`：一张 `key → 16 语言` 的表 + `T(key)`，内部按 `LocManager.Instance.Language` 取，缺语言回落英文；C# 里把所有中文字面量换成 `ConfigLoc.T("CFG_xxx")` | 完全自控、不依赖表加载、不改 pck 的 localizация 结构 | 需要 119 条 × 16 语言的文本 |
| B | 把键塞进现有 loc 表（如 `powers.json`，键名 `CHARBOSSES_CFG.*`），界面用 `new LocString("powers", key)` | 复用现成的 16 语言文件 + `check-localization.ps1` 校验 | 键名语义放错表；且要确认 BaseLib 配置页能拿到 Localized 文本 |

**决定：走 A**，但**键的命名与分组仿照 B 的规范**（`CFG_A1_TITLE` 这种），
并在 `ConfigLoc.cs` 里保留 `zhs/zht` 与 `eng` 两份「权威文本」，其余 14 种与 eng 同结构。

## 3. 已完成的准备工作

- 从 `BossConfigModConfig.cs` 抽出全部含中文的字符串字面量（123 条，去重 **119 条**），写到
  **`tools/tmp/cfg-i18n/keys.json`**（`{"CFG_001": "中文原文", …}`）。
- 其中包含少量**日志/调试**字符串（以 `[CharBoss]` 开头、含 `{}` 占位、含 `#` 的），
  这些**不进翻译**，只翻真正显示在界面上的文案（章节标题、说明段落、行标签、状态词、提示横幅）。

## 4. 分工（并行子代理）

| 代理 | 任务 | 产物 |
|---|---|---|
| 主（我） | 过滤出**界面可见键**、定义最终 key 名、改 C# 取文案方式、编译、装机 | `ConfigLoc.cs` + `BossConfigModConfig.cs` 改造 |
| 子代理 1 | eng / deu / fra / ita / esp / spa / ptb | `tools/tmp/cfg-i18n/lang-set1.json` |
| 子代理 2 | jpn / kor / rus / pol / tur / tha / ind / zht | `tools/tmp/cfg-i18n/lang-set2.json` |

产物格式（flat）：

```json
{ "CFG_A1_TITLE": { "eng": "A1 · Maps & Boss selection", "deu": "…" }, … }
```

## 5. 验收

1. `ConfigLoc.T()` 在 16 种语言下都能取到非空文本（缺键回落英文并写日志）；
2. 111 / 113 两个目标 0 错误；
3. 装机后把游戏语言切成 eng / jpn 各看一次设置页（标题、说明、状态词都不是中文）。
