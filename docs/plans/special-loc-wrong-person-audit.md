# 「特殊效果文案用错人」全量审计（2026-12-30）

> 起因：用户连续报了两起 —— 「状态机 → 能力机的偏差认知正文」（v0.2.1730 前后）、
> 「Ω观特殊效果说明框显示成疾风观的文案」（v0.2.1745）。用户问：「这似乎已经不是最近我发现的
> 第一次特殊效果描述错误（用错人）了，你看看还有别的出了这种问题吗」。
>
> 结论：**又抓到 2 处**（eng 蛇咬猎·群蛇形态、zht 养手骨·不死），已修（v0.2.1746）。
> 另有 3 类「不是用错人、但也不对」的问题记录在 §4，未改（要动是翻译工程）。

## 1. 为什么这类错会漏过 `tools\check-localization.ps1`

那套检查只保证「16 语言键齐、换行数一致、没有残留汉字」。**文案落到谁身上它不看**。
所以「键在、字数合理、但正文写的是另一只 Boss 的话」会一路通过。

## 2. 审计脚本（都在 `.tmp\`，可复跑）

| 脚本 | 查什么 |
|------|--------|
| `audit-special-loc.py` | 逐条打印 51 组「设计文案键 × 特殊效果 Power」的 own / other 相似度明细（第一版，人工看） |
| `audit-special-loc2.py` | 同上但只报结论：`OTHER`（power 正文最像**别的设计**的文案）、`SWAPPED`（正常/恐惧串了）、`NOMATCH`（都不像，多为「power 正文是设计文案的精简版」） |
| `audit-power-dupes.py` | `powers.json` 内部两条不同 power 正文 ≥0.90（**eng 就是这样抓到群蛇形态 = 炼药猎的**） |
| `audit-design-dupes.py` | `monsters.json` 内部不同设计文案 ≥0.90（多为「共享的 Die for You / Vapi Loyalty 警告样板」误报，已在脚本里靠阈值+肉眼排除） |
| `audit-pair-char.py` | 配对里 power 正文提到**别的角色名**（铁甲战士/静默猎手/故障机器人/亡灵契约师/储君/观者/愚者/蕾忍 + 英文） |
| `audit-missing-dread.py` | 16 语言里 `SpecialLoc*/SpecialPower*` 对应的 `_dread` 键缺不缺（缺了就回落成正常版文案） |
| `audit-zht-simp.py` | zht 文件里其实是简体中文的条目量化 |

配对来源：`src\Hooks\Core\BossDefs.cs` 里每个 `BossDefinition` / `BossVariant` 的
`SpecialLoc` / `SpecialLocDread` / `SpecialPower` / `SpecialPowerDread`（含 `*ByAct` 数组形式），
power 的 loc 键 = 类型名转大写下划线（`WatcherFastingPower` → `WATCHER_FASTING_POWER`）。
现在一共 51 组配对、26 个特殊效果 Power、51 个设计文案键。

## 3. 查出来并已修（v0.2.1745 / v0.2.1746）

| # | 位置 | 问题 | 修法 |
|---|------|------|------|
| 1 | `WATCHER_FASTING_POWER.description_dread`（deu / eng / zhs） | 写成了**疾风观**的恐惧文案（「每当观者将疾风连击返回手牌时…」）。斗蛐蛐整场按恐惧模式跑 ⇒ Ω观的说明框显示疾风观的话 | 逐字节换成同语言的 `WATCHER_OMEGA_BOSS.fasting_dread`（v0.2.1745） |
| 2 | eng `BOSS_SNAKE_FORM_POWER.description_dread` | 整段是**炼药猎（调制）**的恐惧文案（还带个 `Brewi` 标题残片）⇒ 蛇咬猎的群蛇形态显示炼药猎的话 | 换成 eng `SILENT_BOSS.snake_form_dread` 的正文（v0.2.1746） |
| 3 | zht `BOSS_OSTY_UNDYING_POWER.description` | 还是英文，而 zht 的 `NECROBINDER_BOSS.undying` 已有繁体中文 | 换成那份繁体正文（v0.2.1746） |

约定（各语言一致）：**power 正文 = 设计文案去掉首行标题**。

## 4. 不是「用错人」但确实不对（未改，要做是翻译工程）

1. **13 个语言的 `BOSS_BURNING_PACT_POWER.description_dread`** 里多一句英文旧文案
   （「In addition, cards in your piles whose name contains «Strike» also increase his Perfected
   Strike damage…」）—— 设计文案（`IRONCLAD_BOSS.pact_dread`）里没有这句，而且整段是英文（未翻译）。
   看起来是早期「杂耍战抓牌堆里的打击加完美打击伤害」那条设计的残留。
2. **非 zhs / eng 有一批条目仍是英文**（未翻译）：例如 deu/jpn 的 `IRONCLAD_BOSS.pact` / `pact_dread`
   就是英文，而同一语言的 `BOSS_BURNING_PACT_POWER.description` 又是德文/日文 ⇒ 同一只 Boss 一半一半。
3. **zht 有 22 条其实是简体**（`audit-zht-simp.py`：powers 12 / monsters 8 / encounters 2），
   其中 `BREW_MOD_POWER.description_dread` 还比 zht 的设计文案多一句「（每次触发造成的伤害更高）」。
4. `BOSS_OSTY_UNDYING_POWER.description_dread` 与 `NECROBINDER_BOSS.undying_dread` **16 语言全缺**；
   养手骨的「不死」在恐惧模式不变 ⇒ 回落成正常版文案，属预期。

## 5. 下次怎么防

改任何 `*_POWER.description*` 或 `*_BOSS.*_dread` 之后，跑一遍 `.tmp\audit-special-loc2.py`
（期望：除 `NOMATCH` 的「精简版正文」外不要出现 `OTHER`），再跑 `audit-power-dupes.py` 看有没有
新冒出来的 1.00 对（那是真的整段复制）。
