# 0.111 正式版（0.111.0 / 0.111.1）适配记录

> 起因：玩家（手机版）报「和联机大厅同时装、在小怪房打一张就闪退」，附了一份 330 行 `mod_log`
> （覆盖 14:36:07→14:40:40，**只贴了启动那 50 行**，闪退那一刻不在里面）。
> 从那份日志里查出来的**真问题**不是闪退，而是「我们按 0.111.0 编的 `Impl111` 在正式版上有一批补丁
> 静默挂不上」。本轮（v0.2.1703）把它们修了。**闪退仍待证据**（见 §6）。

## 1. 怎么认版本：串里只有 commit，没有版本号

`sts2.dll` 的 `AssemblyInformationalVersion` 一律是 **`0.1.0+<commit 40 位>`**（`GameCompat.ReadGameVersion`
读的就是它，Loader 那句 `游戏=…` 也是）——**版本号永远 0.1.0，认构建只能靠 commit**。
官方版本号（`v0.111.0` / `v0.111.1` / `v0.115.0`…）在游戏目录的 `release_info.json` 里：

```json
{ "commit": "5b7e59a8", "version": "v0.115.0", "date": "2026-12-10T22:46:58+00:00", "branch": "v0.115.0" }
```

本机 0.115 实机核对过：DLL 里的串 `0.1.0+5b7e59a8…` ↔ `release_info.json` 的 `commit 5b7e59a8` ✓。

### 我们手上这几份参考库（`.refs\`，读 DLL 里那个串得到的）

| 文件 | commit | 是哪一版 | 字节数 |
|---|---|---|---|
| `sts2_107.dll` | `59260271` | 0.107.x | 9,364,480 |
| `sts2_111.dll` | **`cc1f9462`** | **0.111.1**（2026-12-27 从切到 v0.111.1 的安装版拷的；`release_info.json` = `commit cc1f9462 / version v0.111.1 / 2026-11-13T12:26:17-08:00`） | 9,757,184 |
| `sts2_111_0_backup.dll` | `41cef1ea` | 0.111.0（2026-11-05 那份，已换下） | 9,757,184 |
| `sts2_113.dll` | `a7b9a9c0` | 0.113.x | 10,700,288 |
| `sts2_115.dll` | `5b7e59a8` | 0.115.0 | 10,914,816 |

其它备份：`sts2_111_old113.dll`=`d09d48e5`、`sts2_113_0_backup.dll`=`16ac0fe3`。
`.refs\sts2_111_1.release_info.json` = 0.111.1 的 `release_info.json` 原件（留证）。

### ★ 0.111.0 → 0.111.1：**元数据零差异**（2026-12-27 实测）

用 `tools\tmp\apidiff\run-diff.ps1 -Old .refs\sts2_111_0_backup.dll -New .refs\sts2_111_1.dll -Out tools\tmp\apidiff\out-111`：

```
types        old=9761 new=9761 added=0 removed=0
members      added=0 removed=0 sigChanged(same name)=0 renameLikely=0
enum changes 0
--- targets that differ between 0.111.0 and 0.111.1 --- none - every patch target resolves identically
```

- 两个 DLL **只有 148 个字节不同**（都是版本戳：PE 时间戳 / `InformationalVersion` 的 commit 串之类），
  文件大小一模一样（9,757,184）。
- 340 个补丁目标、218 个 `override` 的判定在 0.111.0 与 0.111.1 上**逐条相同**。
- ⇒ **0.111.1 不需要任何额外代码改动**；v0.2.1703 修的那些（§2）已经覆盖它。
  本轮只做两件事：参考库换成 0.111.1（`.refs\sts2_111.dll`），把 `cc1f9462` 登记进
  `GameCompat.KnownBuild`（⇒ 玩家那份日志里不会再有「未识别的游戏构建」警告）。

### 玩家那一份（**已确认 = 0.111.1**）

日志里 `游戏=0.1.0+cc1f9462ca6c602e88f83f3bd7e2d084d4d4f8d7`。2026-12-27 把本机 Steam 切到 v0.111.1
后核对：`release_info.json` 就是 `commit cc1f9462 / version v0.111.1`，`sts2.dll` 的串与玩家那份**一字不差**。

- 不是 `41cef1ea` ⇒ **不是我们编 Impl111 用的那份 0.111.0**；
- 0.111 这一代官方只有 `.0`（11 月上旬的 0.111 分支构建）和 **`.1`（Major Update #3，2026-11-17 上线，
  见 [Spire Codex](https://spire-codex.com/zhs/news/1849458702691833) / [17173 公告](https://news.17173.com/content/11172026/151643990.shtml)）**。

## 2. 从那份日志查出来的真问题（都已修，v0.2.1703）

### 2.1 `Creature.LoseHpInternal` 的签名：0.111 与 0.113+ **不一样**

| 参考库 | 签名 |
|---|---|
| `sts2_111.dll`（0.111.x） | `DamageResult LoseHpInternal(decimal amount, ValueProp props)` |
| `sts2_113.dll` / `sts2_115.dll` | `HpLossResult LoseHpInternal(decimal amount, bool dryRun)` |

我们源码里有 3 处**写死了 0.113+ 那份**（v0.2.940 改 0.114 时直接改的，没留 `#if`）：
`BrewerBossBlockableHpLossPatch`、`LoseHpTracePatch`、`LexHandNinjaMechanics.LexHandDamageWatchPatch`（`#else` 分支）。
Harmony **按参数名绑定** ⇒ `Parameter "dryRun" not found in method` ⇒ **整类补丁挂不上**
（玩家日志逐条实证）。后果（0.111 玩家一直是这样）：

- 「炼药猎用格挡挡下『失去生命』」**从来没生效**；
- 掉血 trace / 蕾忍「得到所有手」的伤害记账**从来没跑**。

修法：三处一律按 `#if STS2_113 … #else … #endif` 拆成两套签名（0.111 那套不带 `dryRun`）。
`ShadowPetDamageProbePatch` 早就拆好了，这次是补齐另外三处。

### 2.2 三个「参数名写错 ⇒ 从落地起就没挂上」的补丁（**所有版本**都坏）

| 类 | 目标 | 写错 → 应为 |
|---|---|---|
| `DebrisCometSfxPatch` | `Hook.AfterDamageGiven` | `card` → **`cardSource`**（碎屑储彗星那记「肢解」重音从没响过） |
| `WatcherWishLowLevelChoicePatch` | `CardSelectCmd.FromChooseACardScreen` | `choiceContext`/`cancelable` → **`context`/`canSkip`**（lamali 版观者「许愿固定选永生不死」从没生效） |
| `BossRatPackPatches.BossRatPlayerHpLossTracePatch` | `Creature.LoseHpInternal` | 0.111 分支的 `dryRun` 一并去掉（该类 v0.2.1541 已停用，只是别再埋雷） |

### 2.3 诊断能力（这次吃亏吃出来的）

- 补丁挂载失败的日志**只打 `e.Message`** ⇒ `HarmonyException: Patching exception in method X` 的真正原因
  （`Parameter "xxx" not found in method` / `AmbiguousMatch` / 类型加载失败）在 `InnerException` 里，全丢了。
  现在打 `InnerException` 链 + 前三帧，并多一行「本次没挂上的补丁类：A, B, C」汇总。
- `GameCompat` 的版本自检只认 `41cef1ea`(111.0) / `59260271`(107) ⇒ 没见过的构建静默按 111 兜底。
  现在认不出来就明说「⚠ 未识别的游戏构建 …」，兼容层那一行也带上识别结果；
  **`cc1f9462`（0.111.1）已登记**（v0.2.1704），实测那行打成 `识别的构建=0.111.1`。

## 3. 新工具：`tools\scan-patch-params.py`

Harmony 按**参数名**绑定 ⇒ 参数名写错 / 目标有重载却没写死类型数组，都会让**整类补丁静默失效**。
这个脚本把「所有 `[HarmonyPatch]` 类的方法参数名」与「目标方法（111 / 115 参考库）的参数名」逐一对账：

```
python tools\scan-patch-params.py both      # 或 111 / 115
```

本轮跑出来（修完）：**327 个补丁类 × 111/115 = 0 条问题**。改完代码、换参考库之后都该跑一遍。
（已处理：注释里的属性块、挂在补丁方法上的属性块、`#if` 分支按目标版本裁、`new Type[…]` 也算写死类型。）

### 实机验证（2026-12-27，本机 Steam 切到 v0.111.1 后跑了一遍，跑完已关游戏）

```
[15:04:52] [Loader] 双版本外壳：游戏=0.1.0+cc1f9462…（探测到 0.111 正式版）⇒ 加载实现 CharacterBosses.Impl111.dll
[15:04:52] [CharacterBosses] Mod loaded! Hooks active.（打上的补丁目标 396 个，失败补丁类 14 个）   ← 玩家那份是 19 个
[15:04:52] [CharBoss] 兼容层：游戏版本 0.1.0+cc1f9462…（本 dll 构建目标=111，识别的构建=0.111.1） ⇒ … LegacyDraw=无
```

**玩家那份失败的那 5 个（我们自己的 bug）现在一个都不在了**：`BrewerBossBlockableHpLossPatch`、
`LoseHpTracePatch`、`LexHandDamageWatchPatch`、`DebrisCometSfxPatch`、`WatcherWishLowLevelChoicePatch`。
剩下 14 个里 11 个是「那个模组没装」（`ArgumentException: Undefined target method`），
2 个是别的模组/地图档的（`BossSlotGenerateRoomsPatch`、`BossIntentAoE`），
**最后 1 个是 `LocFormatWatchPatch` —— 谜团解开了：不是我们的问题**：

```
HarmonyException: Patching exception in method …LocManager::SmartFormat(LocString locString,
  Dictionary<string,object> variables) ⟵ InvalidOperationException: Incorrect code generation
  for exception block
```

Harmony/MonoMod 在这一版**没法给带 try/catch 的方法重建 detour**（`Incorrect code generation for
exception block`）⇒ 不是参数名、不是版本差异，**这个类在哪儿都挂不上、改不了**。
它只是「卡死时能看出在格式化哪个 LocString」的纯诊断 ⇒ 保持现在这样（跳过即可）。
真想要那点诊断力，得换成别的挂点（例如 `LocString` 自己的取值方法），不值得为它花时间。

## 4. 目前状态

- 源码改完，**111 / 113 / 115 三个目标 0 错误**；版本串三处同步到 `v0.2.1704`；

- 源码改完，**111 / 113 / 115 三个目标 0 错误**；版本串三处同步到 `v0.2.1704`；
  `install-mod.bat` 已跑（`[verify] 3 份实现的版本串都是 v0.2.1704  OK`），本地提交见 `git log`，
  未 push / 未打包 / 未上传工坊。
- **0.111.1 已核对完（元数据零差异，见 §1）** ⇒ 适配结束。
- 闪退：**仍无证据**（见 §6）。

## 5. 0.111.1 的核对流程（2026-12-27 已走完一遍，留着备下次用）

1. 归档：`sts2_111_0_backup.dll` ← 旧 `sts2_111.dll`；新 DLL 存成 `.refs\sts2_111.dll`。
2. 核 `0.1.0+<commit>` + `release_info.json`；把该 commit 加进 `GameCompat.KnownBuild`。
3. 重编 111 目标：0 错误 ⇒ 没有硬 API 断裂；跑 `python tools\scan-patch-params.py 111`。
4. 元数据级 diff：`powershell -ExecutionPolicy Bypass -File tools\tmp\apidiff\run-diff.ps1
   -Old .refs\sts2_111_0_backup.dll -New .refs\sts2_111.dll -Out tools\tmp\apidiff\out-111`
   （输出看 `out-111\diff-summary.txt`、`members-changes.tsv`、`enum-changes.tsv`、
   `check-115.tsv`（两份比一比）、`overrides-115.tsv`）。
5. 有差异就补 `#if` 分支；没有就只登记 commit，然后 `install-mod.bat`。

## 6. 闪退还缺什么（跟本次修复无关，别混在一起）

玩家那份日志**只有启动段**，闪退那一刻和 `godot.log` 都没有。要定位需要：

1. 日志**最后 30–60 行**（闪退那一刻），关键词 `未观察` / `Exception` / `ERROR` / `⚠`；
2. 手机 `godot.log`（同一 logs 目录，硬闪退只有它有）；
3. 配置页「一键导出」报告包 / `characterbosses_recent.txt`；
4. A/B：只留本模组（卸掉联机大厅）在小怪房打一张还闪不闪。

补充事实：他那些「补丁类挂载失败」和**本机 0.115 健康环境**里的清单几乎逐条相同
（`method null` 那批是「别的模组没装」；`LocFormatWatchPatch` 连本机每次启动都挂不上）
⇒ **那批失败不是闪退原因，也不是手机/联机大厅特有**。
`LocFormatWatchPatch` 挂不上的原因（参数名对得上，本机可复现）有了 §2.3 的 InnerException 日志后
下次启动就能一眼看到。
