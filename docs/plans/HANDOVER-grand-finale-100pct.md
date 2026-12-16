# 交接：华丽猎「抽牌堆 ≤6 张 ∧ 华丽收场在手 ⇒ 一定华得出来」= **100.00%**

> ## ⚠️ 2026-12-16（v0.2.1320）：这条「100%」曾经是**测错的**，实机只有 96.71%
>
> 用户实机截图（回合 11、手牌 `[华丽收场, 后空翻, 独门技术, 扫腿]`、抽牌堆 1 张）：「？？？你不是说 100% 吗」。
> 那一手**确实凑不出**（后空翻/独门技术都是净 2，P=1 多抽一张就洗牌）。
>
> **根因 = 模拟器的丢弃优先级表是手抄的**：v0.2.1295~1316 的测量一律用
> `prio_policy="cand-net1-0"`（只把 `DAGGER_THROW` / `PREPARED` 提到 0 档），
> `ESCAPE_PLAN` 用的还是模拟器 `PRIO` 里的 **1 档**；而 v0.2.1244 的**实机表**
> （`GrandFinaleSilentScript.DiscardPriority`）把逃脱计划写成 **6**（「优先当弃牌喂料」）。
> 于是「实机丢的是 P=1 的唯一解（逃脱计划），模拟器丢的是独门技术」。
>
> 实测（`.tmp/sly-v1318-ship.py`）：ESCAPE_PLAN=6 ⇒ **1410/1458 = 96.71%**（失败 `{1:33, 6:15}`，大样本 97.07%）；
> =1 ⇒ **1446/1446 = 100.00%**（大样本 17680/17680）。`.tmp/sly-v1319-prio-sweep.py` 全扫：
> 0（永不丢）90.09% / 2 → 96.57% / 3·4·5·6 → 96.71% ⇒ **只有 1 档能到 100%**。
> ⇒ v0.2.1320 把 `DiscardPriority("ESCAPE_PLAN")` **6 → 1**（撤回 v0.2.1244 那条）。
>
> ⚠⚠ **以后测覆盖率一律用 `.tmp/sly-v1320-verify.py`**：它**从 C# 源码解析** `DiscardPriority` /
> `PriorityFor` 两张表喂给模拟器，并逐项对比模拟器的 `PRIO`（这次就抓到 `DAGGER_THROW`/`PREPARED` 的口径差）。
> 别再手抄表再测 —— 这一课就是手抄表断链造成的。
>
> 下面是 v0.2.1295 时期的原文（数字口径仍是「模拟器表 = 实机表」时的结论，其余结论仍有效）。

> 2026-12-15 23:5x 更新（**第三版**）。**当前已装机 / 已传工坊：v0.2.1295** —— 走的是
> 「**不打保留**、尾段一格放独门技术」那条路（用户 2026-12-15 点名）。
> v0.2.1294 及以前走的是「五张抽牌卡一律打保留」，用户让改回来（「把她的特殊效果改回去，
> 去掉保留抽牌卡那部分」），**代码与 16 语言文案都已撤回**。

## 0. 一句话现状（v0.2.1295）

- **口径**：rows（每回合**最终**那份计划）、2 种子 × 200 节奏 × 14 回合。
- **改前**（不保留、尾段是两张防御）：**1761/1778 = 99.04%**，失败分布 `{3: 1, 6: 16}`。
- **改后**（v0.2.1295：尾段下标 19 的防御 → **独门技术**）：**1773/1773 = 100.00%**，失败分布 `{}`。
- 大样本（10 种子 × 500 节奏 = 5000 场 × 14 回合 = 7 万回合）：**22505/22505 = 100.00%**。
- **落地/场 4.43**（上一版「五张保留」是 5.25 ⇒ 保留那版她打出华丽的次数更多）。
- **窗口没有放宽**：落地那一刻的抽牌堆张数只出现 0~6；「P=7 且华丽在手」的 4173 个回合里
  **数学上凑得出的 0 个**（`FinaleWindowMax = 6` 一个字没动）。
- 脚本：`.tmp/sly-v1314-order.out.txt`（按 C# 的 DrawCardOrder 顺序复测 = 100%）／
  `.tmp/sly-v1308-final.out.txt`（五档对照 + 大样本）／`.tmp/sly-v1309-diag.out.txt`（保留那条为何掉分）。

## 1. v0.2.1295 到底改了什么（7 处）

| 文件 | 改动 |
|---|---|
| `Core/GrandFinaleSilentScript.cs` `Deck()` | 第 3 张 `DefendSilent` → **`Expertise`**（牌组仍 23 张、防御 3 → 2） |
| 同上 `DrawOrder()` | **下标 19** `"DEFEND_SILENT"` → `"EXPERTISE"` ⇒ 尾段 7 格 = 杂技3 / 后空翻2 / 匕首1 / **独门2** / 防御 / 早准1 / 逃脱1 |
| 同上 `DiscardPriority` | `case "EXPERTISE": return 1;`（与另外四张抽牌牌同档） |
| 同上 `IsDrawCardEntry` | 收 `EXPERTISE`（动态保护 / 抽牌牌判定都认它） |
| `Core/GrandFinaleSilentBrain.cs` `DrawsOf` | `case "EXPERTISE": return 2;` |
| 同上 `DrawCardOrder` / `IsDrawCardEntry` | 独门技术排在「后空翻」之后；两个 `IsDrawCardEntry`（脚本 + 大脑）都收它 |
| 同上 `Plan` | **删掉 v0.2.1292 那五条 `EnsureRetain`**（五张抽牌卡不再打保留） |
| `Core/BossPiles.cs` `DiscardHandKeepingRetain` | **删掉 v0.2.1289 的 `RetainHandPower` 那一支**（她不再因为独门技术整手留牌） |
| `content/localization/*/{monsters,powers}.json` | 16 语言 × 4 键撤回「她所有抽牌卡获得保留」那一句 |

**原理（为什么多了张净 2 就行）**：老失败 17 例全是同一形态 —— `P=6`、手里只有杂技(3)、
堆里只有匕首(1)+早准(1) ⇒ `3+1+1 = 5` 凑不满 6。尾段多一张净 2 的抽牌牌之后，
链变成 `杂技3 → 独门2 → 早准1` = **6 正好**（模拟里这类回合只有 16 个/400 场，位置一一对应）。

**为什么删 `RetainHandPower`**：把独门技术那句「本回合保留你的手牌」**照实建模**后覆盖率
100.00% → **99.45%**（10 例失败：垃圾留手把零件挤出牌位）。而且该 Power 在她回合结束
`AfterSideTurnEnd` 就到期，而丢手牌发生在她回合之后的 `PrepareTurn` ⇒ 本来就几乎走不到。

## 2. 被撤掉的那条路（v0.2.1292~1294）：五张抽牌卡一律保留

- 数值：**2098/2098 = 100.00%**（大样本 26222/26222），落地/场 **5.25**（比现在的 4.43 高）。
- 为什么当时没被发现：v0.2.1278 之后**每一版**的「保留」对照都把 `retain_all_drawers=True` 塞进 cfg，
  而 `sly-v1278-menus.py` 的 `KEEP` 后钩子每回合末**重造 `self.retain`** ⇒ 被整个吃掉 ⇒
  跑出来的都是「不保留」。**测「保留」必须用 `menus.KEEP["set"]`**（`.tmp/sly-v1302-verify.py` 已对账）。
- 用户 2026-12-15 明确改口：不要这条（「把她的特殊效果改回去」），改走独门技术。

## 3. ⚠ 模拟器两个大坑（都踩过、都写进了 cerebrum / buglog）

1. **`gf.DECK` 陷阱**：`pile_from_draw_order` 是「把 `DECK`（23 张牌组常量）按 `order` 里的 rank 排序」
   ⇒ **只改 `ORDER`（牌序）不改 `DECK`，要加的牌根本不会进抽牌堆**。
   v0.2.1276~1291 那批「加牌没用」「独门技术放前段 98.89% / 放尾段 94.20%」「尾段 7 格全换零件 85.5%」
   **全部作废**（它们实际只改了牌的排序位置）。测加牌必须像 `.tmp/sly-v1305-expertise.py` 那样传 `deck=`。
2. **`KEEP` 钩子**：见 §2。想测「保留」只能走 `menus.KEEP["set"]`。
3. 另外：`Battle2._plan` 要挂在 `sim.s1255.Battle2._plan`（自己再 importlib 载一份是**另一个类**）；
   「判定那一刻的堆面」要在 `_plan` 里记（记在 `turn` 之后会被本回合打出的牌污染）。

## 4. 其它可选路线（都实测过，都 100%，但没落地）

尾段下标 19 的防御换成下面任意一张（牌组同步 -1 防御 +1 那张），**全程不保留**：

| 换成 | 结果 | 落地/场 | 备注 |
|---|---|---|---|
| **独门技术**（本版） | 1773/1773 = 100.00% | 4.43 | 抽牌卡 6 张不重复（杂技/后空翻/匕首/独门/早准/逃脱） |
| 后空翻 | 1773/1773 = 100.00% | 4.43 | 后空翻 ×2，无卡面矛盾 |
| 逃脱计划 | 1774/1774 = 100.00% | 4.43 | 逃脱 ×2 |
| 独门技术 + 后空翻（换**两张**防御） | 1773/1773 = 100.00% | 4.43 | 保留照实生效也 100%，但独门技术 0/2800 回合被打（后空翻抢了它） |

不行的：杂技（92.29%）、早有准备（95.67%）、投掷匕首（95.40%）、净 0 垃圾（= 99.04%）。
独门技术放**前段**（下标 15）+「凑不出就打它保手牌」= 99.49%（12 例精确和凑不出）。

## 5. 用户口径（硬约束，一直有效）

- **可用抽牌卡**（含升级版）：杂技 `ACROBATICS`、本能反应 `REFLEX`、早有准备 `PREPARED`、
  投掷匕首 `DAGGER_THROW`、独门技术 `EXPERTISE`、逃脱计划 `ESCAPE_PLAN`、后空翻 `BACKFLIP`
- **可用额外能力牌**：必备工具 `TOOLS_OF_THE_TRADE`；**可用额外遗物**：佩尔之血 `PAELS_BLOOD`
- **基础**：每回合抽 3、回 2 费（+1 加费遗物 ⇒ 实际 3 费）
- **不许用**：计划妥当、计算下注、观者的牌；其它角色牌「实在没招也可以用」，优先静默猎手 + 无色
- **不要给抽牌卡打保留**（2026-12-15 定）；**不要手牌常驻 5 张**；
  **窗口只要 0~6**（P=7 不许凑出 —— 现在数学上也凑不出，见 §0）
- 「保留」只表示**回合末不弃手牌**，跟「本能反应能不能丢它」是两件事（用户纠正过）
- 之前否掉的：准备背包（已删）、兔脚/灯笼那套遗物改动（已回退）、每回合抽 4（已回退）

## 6. 代码地图（只列会用到的）

| 文件 | 用处 |
|---|---|
| `src/Hooks/Core/GrandFinaleSilentScript.cs` | `Deck()` / `DrawOrder()`（尾段 7 格，下标 19 = `EXPERTISE`）/ `TailTemplateCount=7` / `Relics()` / `EnergyForTurn` / `DiscardPriority` / `IsDrawCardEntry` / `PriorityFor` |
| `src/Hooks/Core/GrandFinaleSilentBrain.cs` | `Plan`（凑华丽窗口 `drawLeft ≤ FinaleWindowMax(6)`、`TryPlanGrandFinaleDraws` / `TryFindExactChain`）、`DrawsOf` / `PileReduction`、`DrawCardOrder`、`IsDrawCardEntry`、`HoldDrawCardsForNextTurn` |
| `src/Hooks/Core/BossPiles.cs` | `OrderDrawPile`（尾段锚定，重复牌按「entry+第几次」消费）、`Reshuffle`、`DrawWithHooks`、`DiscardOneByPriority`、`DiscardHandKeepingRetain`（**只认卡面「保留」关键字**） |
| `src/Hooks/Monsters/CharBossMonster.Turn.cs` | `PrepareTurn`：`handSize = upcoming == 1 ? 5 : 3`、能量预算、`DiscardHandKeepingRetain` |
| `src/Hooks/Monsters/CharBossMonster.cs` | `PlayOne`（出牌落点 / 塞牌拦截等） |
| `src/Hooks/Powers/InstinctReactionPower.cs` | 特殊效果「本能反应」：丢 1 抽 1 |
| `src/Hooks/Core/BossDefs.cs` | `SpecialLoc = "SILENT_BOSS.instinct"` / `SpecialLocDread` |

**版本号**：`src/Hooks/Core/BuildInfo.cs` 的 `Tag`（新增文本放开头、旧的降为「上一版 …」，
`Tag` 里不能有反斜杠）＋ `src/CharacterBosses.json` 的 `"version"`（**用 `.tmp/fix-manifest-version.py`
改，别用 edit 工具 —— 会掉 BOM；这个文件历史上还被 PowerShell 读写毁成 GBK 乱码过一次**）。当前 **v0.2.1295**。

**编译 / 安装**（安装前**必须先关游戏**、先问用户）：
```powershell
tools\dotnet\dotnet.exe build src\CharacterBosses.csproj -c Release -p:Sts2Target=115
install-mod.bat                     # 三份实现 + 重打 PCK；看到 [verify] ... OK
powershell -ExecutionPolicy Bypass -File tools\launch_sts2.ps1
```
日志：`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`。

## 7. 模拟器（务必先用它验，再改代码）

Python 用 `D:\AI\acestep\.venv\Scripts\python.exe`（控制台是 GBK，中文 print 会炸 ⇒
脚本都写 UTF-8 结果文件出来看）：

| 脚本 | 作用 |
|---|---|
| `.tmp/sly-grandfinale-feasibility.py` | 底层模型：`Battle`、`assemble()`、`PRIO_POLICIES`、`NET` / `COST` |
| `.tmp/sly-v1255-sim.py` | `Battle2`（`pile_finale` / `reshuffle_top` / `reshuffle_reorder`） |
| `.tmp/sly-v1276-sim.py` | `CFG1275`、`run_one`、`pile_with_tail`、`plan_log` |
| `.tmp/sly-v1278-menus.py` | `measure()`（rows 口径）+ `KEEP`（保留钩子 —— 见 §3） |
| `.tmp/sly-v1280-escape.py` | 逃脱计划按卡面净 1（当前口径） |
| `.tmp/sly-v1281-gap.py` | `collect()`（rows 口径全量；`gap.gf/sim/menus` 的入口） |
| **`.tmp/sly-v1305-expertise.py`** | 独门技术当零件的那套测量（**带 `deck=` 参数**，测加牌/换牌的模板） |
| **`.tmp/sly-v1308-final.py`** | 定稿复测：五档对照 + 大样本 + 「P=7 能不能凑」 |
| `.tmp/sly-v1314-order.py` | 按 C# `DrawCardOrder` 顺序复测（= 要落地的那版，100%） |
| `.tmp/sly-v1309-diag.py` | 为什么「保留照实生效」掉到 99.45% |
| `.tmp/sly-v1302-verify.py` / `sly-v1303-final.py` / `sly-v1304-margin.py` | 「保留」那条线的对账 / 定稿 / 裕度 |
| `.tmp/sly-v1301-recycle.py` | 「零件回抽牌堆」那条路（100%/落地 3.81，叠加保留 97.08%） |

⚠ `sim.run_one(order, attacks, cfg)` 里的 `cfg` 是 `Battle2` 的构造参数；`menus.KEEP` 是**后钩子**，
两者互相覆盖（见 §3）。加牌必须改 `gf.DECK`。

## 8. 还没做的

- **实机确认**（唯一还欠的）：装 v0.2.1295 打一局华丽猎，确认真实每回合「抽牌堆 ≤6 且华丽在手」
  都能打出华丽收场；日志里应看到 `抽牌堆已按设计顺序排好（23 张，尾段锚定）：[…,DAGGER_THROW,EXPERTISE,DEFEND_SILENT,PREPARED,ESCAPE_PLAN]`
  和 `凑华丽 ⇒ 打 EXPERTISE`。
- ⚠ 模拟器与 C# 还有一处已知的**保真差**（一直存在、非本版引入）：C# 的 `HoldDrawCardsForNextTurn`
  会在「凑不出但下回合能凑」时给那几张零件打「保留」，而模拟器的 `KEEP` 后钩子把 `self.retain`
  整个重造了 ⇒ 这一步没建模（真实游戏只会**多**留几张零件，方向上是更保守）。
- 顺手可做：`MYTHIC_FORM_POWER.title` 只有 zhs 有（15 语言缺）、`tha` 的 `relics/ECHO_SWEEP.sep` 空文案。
