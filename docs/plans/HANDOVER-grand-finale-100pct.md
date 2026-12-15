# 交接：华丽猎「抽牌堆 ≤6 张 ∧ 华丽收场在手 ⇒ 一定华得出来」= **100.00%（已达成）**

> 2026-12-15 23:2x 更新（原稿写于同日 23:20）。**结论翻案**：这条**已经做到了 100%**，
> 而且**玩法代码一个字都不用改** —— v0.2.1293 已装机的「五张抽牌卡一律 `EnsureRetain`」
> 就是那条通路。之前的 99.04%（1761/1778）是**模拟器的钩子把「保留」吃掉了**造出来的假基线。
> 本版（**v0.2.1294**）只补了「特殊效果文案那一句」（16 语言）。

## 0. 一句话现状

- **口径**：rows（每回合**最终**那份计划）、2 种子 × 200 节奏 × 14 回合。
- **改前 / 「旧口径」= 不保留**：**1761/1778 = 99.04%**，失败分布 `{3: 1, 6: 16}`。
- **改后 / v0.2.1293 已装机那套（五张抽牌卡保留）**：**2098/2098 = 100.00%**，失败分布 `{}`。
  落地/场 **4.40 → 5.25**，手牌最多 9 张（原版上限 10）。
- 大样本（10 种子 × 500 节奏 = 5000 场 × 14 回合 = 7 万回合）：**26222/26222 = 100.00%**。
- 脚本：`.tmp/sly-v1303-final.py`（定稿复测）／`.tmp/sly-v1302-verify.py`（破案）／
  `.tmp/sly-v1304-margin.py`（裕度）／`.tmp/sly-v1301-recycle.py`（回抽牌堆那条路）。

## 1. 破案：为什么以前每一版都测出「保留 vs 不保留 数字逐位相同」

`sly-v1278-menus.py` 给 `gf.Battle.turn` 挂了一个后钩子 `KEEP`：

```python
def _turn(self, t):
    _orig_turn(self, t)
    keep = set(KEEP["set"])
    self.retain = ["GRAND_FINALE"] if "GRAND_FINALE" in self.hand else []
    for e in DRAWERS_ALL:
        if e in keep and e in self.hand: self.retain.append(e)
```

它**每回合末重造 `self.retain`**。而 v0.2.1278 之后所有测「保留」的脚本都是把
`retain_all_drawers=True` 塞进 cfg 交给 `sim.run_one`（= `Battle` 的构造参数）——
构造时设完、回合末立刻被后钩子覆盖 ⇒ **每一组「保留」跑的都是「不保留」**。
`.tmp/sly-v1302-verify.out.txt` 里的对账（同一次运行内）：

| 写法 | 结果 |
|---|---|
| A 不保留（`KEEP=∅`） | 1761/1778 = 99.04% |
| B `cfg` 里写 `retain_all_drawers=True`（旧脚本写法） | **逐位相同 1761/1778** |
| C `KEEP["set"] = 五张抽牌牌`（= C# 真正的行为） | **2098/2098 = 100.00%** |

⇒ 想测「保留」，**必须走 `KEEP["set"]`**（或别用 menus 这个钩子），别再往 cfg 里塞
`retain_all_drawers`。

## 2. 为什么「保留」就是那条通路（C# 侧现状，v0.2.1293 已装机、未改）

`src/Hooks/Core/GrandFinaleSilentBrain.cs` 的 `Plan` 开头：

```csharp
foreach (var drawerEntry in new[] { "ACROBATICS", "BACKFLIP", "DAGGER_THROW", "PREPARED", "ESCAPE_PLAN" })
{
    var drawerCard = FindInHand(hand, drawerEntry);
    if (drawerCard != null) EnsureRetain(drawerCard);   // CardCmd.ApplyKeyword(card, CardKeyword.Retain)
}
```

- `BossPiles.DiscardHandKeepingRetain` 认 `CardKeyword.Retain` ⇒ 回合末不弃这些牌；
- 「本能反应」（`BossPiles.DiscardOneByPriority`）**不认**保留关键字（保留 ≠ 不能弃，用户口径）
  ⇒ 模拟器也照这个建模（弃牌路径不看 retain）；
- 于是零件只在「手牌 ↔ 抽牌堆」之间流转，`sly-v1277-guarantee.py` 的 27/27 覆盖成立；
- 实测裕度（`.tmp/sly-v1304-margin.out.txt`，判定那一刻「手里+堆里的净抽总和 − 堆数」）：
  - 不保留：最小 **−1**（174 例，正好 = 174 例失败）；
  - 五张保留：最小 **0**（42 例），其余 1~8 ⇒ 从不出现「账面都不够」；
    弃牌堆里零件数 0 张 83% / 1 张 14% / 2 张 2.6% / 3 张 0.3%（从不 4、5 张）。

## 3. 交接文档原 §4 推荐的那条路：**实测走不通**（已经试过，别再试）

「零件被打出 / 被弃之后不进弃牌堆，而是洗回抽牌堆」（`.tmp/sly-v1301-recycle.py`，
在 `PrepareTurn` 重排那一步之前把弃牌堆里的零件收回抽牌堆）：

| 配置 | 结果 |
|---|---|
| R-prepare 五张（不保留） | 1523/1523 = 100%，但**落地/场 3.81**（基线 4.40）⇒ 赢的次数反而更少 |
| R-prepare 五张 **+ 五张保留** | **1965/2024 = 97.08%**（失败分布 `{5: 17, 6: 42}`）⇒ 叠加反而更差 |

为什么会更差：回收把零件塞回抽牌堆后，尾段锚定会把**垃圾顶到堆底**，
`P=6` 时账面净抽（1+2+1+1=5）反而凑不满 6。

其它仍然成立的历史结论（都在 `.tmp/*.out.txt` 里，别再重跑）：
尾段 7 张 2520 种排列一格都救不回来（`sly-v1281-gap.out.txt`）、加牌/加无色牌/独门技术/箭雨
都不涨（`sly-v1282/1288/1289/1290/1291`）、每回合抽 4 更差（`sly-v1296`）、
五张全 0 档崩到 ~80%（`sly-v1294`）、把「抽牌卡」提到 0 档同样崩。

## 4. 本版（v0.2.1294）改了什么

**只改文案**：把用户 v0.2.1292 点名要的「她所有抽牌卡获得保留」补进**特殊效果**说明
（v0.2.1292 的 BuildInfo 里就写着「③还欠」）。落点（`BossDefs.cs` 的 `SpecialLoc` /
`SpecialLocDread` 指的就是这两个键）：

- `content/localization/<lang>/monsters.json` → `SILENT_BOSS.instinct` / `SILENT_BOSS.instinct_dread`
- `content/localization/<lang>/powers.json` → `INSTINCT_REACTION_POWER.description` / `.description_dread`

16 语言 × 4 键 = 64 条，句子插在**最后一个 `\n` 分段之前**（紧跟「丢 1 张抽 1 张」那句）。
脚本 `.tmp/sly-v1294-loc.py`（幂等；备份在 `.tmp/loc-backup-v1293/`），
校验 `.tmp/sly-v1294-loc-verify.py`（32 个文件 JSON 全绿、键集合与备份一致、
每条只多一行）。`tools/check-localization.ps1` 仍报 17 处 —— **改动前就存在**
（`MYTHIC_FORM_POWER.title` 只有 zhs 有、`tha` 的 `relics/ECHO_SWEEP.sep` 空文案），与本次无关。

译文（新增那一句）：zhs「她的所有抽牌卡获得保留（回合结束时不会被弃掉）。」／
eng「All of her draw cards are Retained (they are not discarded at the end of her turn).」／
其余 14 种按各自 `well_laid`（计划妥当）里已有的「保留」动词写，
词形与相邻段落一致（fra/pol/ptb/tur 那几段本来是去变音的，新句子也跟着去变音）。

## 5. 用户口径（硬约束，一直有效）

- **可用抽牌卡**（含升级版）：杂技 `ACROBATICS`、本能反应 `REFLEX`、早有准备 `PREPARED`、
  投掷匕首 `DAGGER_THROW`、独门技术 `EXPERTISE`、逃脱计划 `ESCAPE_PLAN`、后空翻 `BACKFLIP`
- **可用额外能力牌**：必备工具 `TOOLS_OF_THE_TRADE`；**可用额外遗物**：佩尔之血 `PAELS_BLOOD`
- **基础**：每回合抽 3、回 2 费（+1 加费遗物 ⇒ 实际 3 费）
- **不许用**：计划妥当、计算下注、观者的牌；其它角色牌「实在没招也可以用」，优先静默猎手 + 无色
- 「保留」只表示**回合末不弃手牌**，跟「本能反应能不能丢它」是两件事（用户纠正过）
- 之前否掉的：准备背包（已删）、兔脚/灯笼那套遗物改动（已回退）、每回合抽 4（已回退）、
  计算下注、计划妥当；**手牌常驻 5 张本来也被否过（v0.2.1279），但用户 v0.2.1292 明确改口选了它换 100%**

## 6. 代码地图（只列会用到的）

| 文件 | 用处 |
|---|---|
| `src/Hooks/Core/GrandFinaleSilentBrain.cs` | 出牌 AI：`Plan`（开头给五张抽牌卡 `EnsureRetain`）、③′ 凑华丽窗口 `drawLeft ≤ FinaleWindowMax(6)`、`TryPlanGrandFinaleDraws` / `TryFindExactChain`、`DrawsOf` / `PileReduction`、`HandDrawsForTurn` |
| `src/Hooks/Core/GrandFinaleSilentScript.cs` | `Deck()` / `DrawOrder()` / `TailTemplateCount=7` / `Relics()` / `EnergyForTurn` / `DiscardPriority` / `PriorityFor` |
| `src/Hooks/Core/BossPiles.cs` | `OrderDrawPile`（尾段锚定）、`Reshuffle`、`DrawWithHooks`、`DiscardOneByPriority`（**不看保留**）、`DiscardHandKeepingRetain`（**看保留**） |
| `src/Hooks/Monsters/CharBossMonster.Turn.cs` | `PrepareTurn`：`handSize = upcoming == 1 ? 5 : 3`、能量预算、`DiscardHandKeepingRetain` |
| `src/Hooks/Monsters/CharBossMonster.cs` | `PlayOne`（出牌落点 / 塞牌拦截等） |
| `src/Hooks/Powers/InstinctReactionPower.cs` | 特殊效果「本能反应」：丢 1 抽 1（含「没有可丢的牌 ⇒ 仍然抽 1」兜底） |
| `src/Hooks/Core/BossDefs.cs` | `SpecialLoc = "SILENT_BOSS.instinct"` / `SpecialLocDread`（文案挂这里） |

**版本号**：改 `src/Hooks/Core/BuildInfo.cs` 的 `Tag`（新增文本放开头、旧的降为「上一版 …」，
`Tag` 里不能有反斜杠）＋ `src/CharacterBosses.json` 的 `"version"`。当前 **v0.2.1294**。

**编译 / 安装**（安装前**必须先关游戏**，用户的游戏不能随便关 —— 先问）：
```powershell
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=115
install-mod.bat            # 三份实现 + 重打 PCK；输出要看到 [verify] 3 份实现的版本串都是 vX  OK
powershell -ExecutionPolicy Bypass -File tools\launch_sts2.ps1
```
日志：`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`（`华丽猎：给「…」打上「保留」` /
`回合开始时留下 N 张「保留」的牌` 这两行能直接确认实机在生效）。

## 7. 模拟器（务必先用它验，再改代码）

Python 用 `D:\AI\acestep\.venv\Scripts\python.exe`（控制台是 GBK，中文 print 会炸 ⇒
脚本都写 UTF-8 结果文件出来看）：

| 脚本 | 作用 |
|---|---|
| `.tmp/sly-grandfinale-feasibility.py` | 底层模型：`Battle`、`assemble()`、`PRIO_POLICIES`、`NET` / `COST` |
| `.tmp/sly-v1255-sim.py` | `Battle2`（`pile_finale` / `reshuffle_top` / `reshuffle_reorder`） |
| `.tmp/sly-v1276-sim.py` | `CFG1275`、`run_one`、`pile_with_tail`、`plan_log` |
| `.tmp/sly-v1278-menus.py` | `measure()`（rows 口径）+ **`KEEP`（保留钩子 —— 见 §1，别再用 `retain_all_drawers`）** |
| `.tmp/sly-v1280-escape.py` | 把逃脱计划改成按卡面净 1（当前线上口径） |
| `.tmp/sly-v1281-gap.py` | `collect()`（rows 口径全量；也是 `gap.gf/sim/menus` 的入口） |
| **`.tmp/sly-v1302-verify.py`** | **破案**：`retain_all_drawers`（cfg）vs `KEEP`（后钩子）逐位对账 |
| **`.tmp/sly-v1303-final.py`** | **定稿复测**：改前 99.04% / 改后 100.00% ＋ 手牌上限 10 照实建模 ＋ 大样本 |
| `.tmp/sly-v1304-margin.py` | 裕度：判定那一刻「手里+堆里的净抽总和 − 堆数」分布 ＋ 弃牌堆里几张零件 |
| `.tmp/sly-v1301-recycle.py` | 「零件回抽牌堆」那条路（100%/3.81、叠加保留 97.08%） |
| `.tmp/sly-v1277-guarantee.py` | 27 状态可解性证明（只要零件不在弃牌堆 ⇒ 全解） |

典型跑法：
```python
import importlib.util, pathlib
HERE = pathlib.Path(r'.tmp')
def L(n, f):
    s = importlib.util.spec_from_file_location(n, HERE / f)
    m = importlib.util.module_from_spec(s); s.loader.exec_module(m); return m
gap = L('gap', 'sly-v1281-gap.py')      # 自带 escape=净1 + CFG1275，并做好 KEEP 钩子
ok, core, dist = gap.menus.measure((777, 20261214), 200, gap.sim.TAIL_CUR,
                                   dict(prio_policy='cand-net1-0'))
gap.menus.KEEP["set"] = {"ACROBATICS", "BACKFLIP", "DAGGER_THROW", "PREPARED", "ESCAPE_PLAN"}
```

⚠ **踩过的坑**（除了 §1 那个大的）：

- `sly-v1255-sim.py` 自己 importlib 载了一份 `sly-grandfinale-feasibility.py`
  ⇒ 补丁要打在 `s1255.gf` 那**同一个模块对象**上；同理要给 `Battle2._plan` 挂钩必须挂
  `sim.s1255.Battle2._plan`（自己再载一份是**另一个类**，`.tmp/sly-v1304-margin.py` 第一版就栽在这）。
- 别用 `menus.KEEP` 判断「保留有没有用」时又往 cfg 塞 `retain_all_drawers`（会互相覆盖）。
- 加牌类测试记得检查 `build()` 里的替换真的生效了。
- 记「判定那一刻的堆面」要在 `_plan` 里记，记在 `turn` 之后会被本回合打出的牌污染。

## 8. 还没做的 / 下一步

- **实机确认**（唯一还欠的）：v0.2.1294 装上去打一局华丽猎，mod_log 里应能看到
  `给「杂技/后空翻/投掷匕首/早有准备/逃脱计划」打上「保留」` 和
  `回合开始时留下 N 张「保留」的牌`（N 应该稳定在 5~6）。
- 顺手可做的历史遗留：`MYTHIC_FORM_POWER.title` 只有 zhs 有（15 种语言缺），
  `tha` 的 `relics/ECHO_SWEEP.sep` 是空文案（`check-localization.ps1` 一直在报）。
