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
| `sts2_111.dll` | **`41cef1ea`** | **0.111.0**（2026-11-05 取的；`godot-browse-recon.md:161` 记着与当时安装版 v0.111.0 字节一致） | 9,757,184 |
| `sts2_113.dll` | `a7b9a9c0` | 0.113.x | 10,700,288 |
| `sts2_115.dll` | `5b7e59a8` | 0.115.0 | 10,914,816 |

其它备份：`sts2_111_old113.dll`=`d09d48e5`、`sts2_113_0_backup.dll`=`16ac0fe3`。

### 玩家那一份

日志里 `游戏=0.1.0+cc1f9462ca6c602e88f83f3bd7e2d084d4d4f8d7`。

- 不是 `41cef1ea` ⇒ **不是我们编 Impl111 用的那份 0.111.0**；
- 0.111 这一代官方只有 `.0`（11 月上旬的 0.111 分支构建）和 **`.1`（Major Update #3，2026-11-17 上线，
  见 [Spire Codex](https://spire-codex.com/zhs/news/1849458702691833) / [17173 公告](https://news.17173.com/content/11172026/151643990.shtml)）**；
- ⇒ 他**几乎肯定是 0.111.1**（要用他的 `release_info.json` / payload 目录名才能钉死）。

**⚠ 现状：我们所有 0.111 玩家（占绝大多数）跑的正式版 0.111.1，我们从来没拿它的 DLL 编过。**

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
  现在认不出来就明说「⚠ 未识别的游戏构建 …」，兼容层那一行也带上识别结果。
  **0.111.1 的 commit 还没登记**（等确认后加进 `GameCompat.KnownBuild`）。

## 3. 新工具：`tools\scan-patch-params.py`

Harmony 按**参数名**绑定 ⇒ 参数名写错 / 目标有重载却没写死类型数组，都会让**整类补丁静默失效**。
这个脚本把「所有 `[HarmonyPatch]` 类的方法参数名」与「目标方法（111 / 115 参考库）的参数名」逐一对账：

```
python tools\scan-patch-params.py both      # 或 111 / 115
```

本轮跑出来（修完）：**327 个补丁类 × 111/115 = 0 条问题**。改完代码、换参考库之后都该跑一遍。
（已处理：注释里的属性块、挂在补丁方法上的属性块、`#if` 分支按目标版本裁、`new Type[…]` 也算写死类型。）

## 4. 目前状态

- 源码改完，**111 / 113 / 115 三个目标 0 错误**；版本串三处同步到 `v0.2.1703`；
  `install-mod.bat` 已跑（`[verify] 3 份实现的版本串都是 v0.2.1703  OK`），本地提交 `9ecd577`，
  未 push / 未打包 / 未上传工坊。
- **等 0.111.1 的 `sts2.dll`**（见 §5）——那之后才算"0.111.1 适配验完"。
- 闪退：**仍无证据**（见 §6）。

## 5. 拿到 0.111.1 的 `sts2.dll` 之后要做的事

1. 归档：`.refs\sts2_111_0_backup.dll` ← 现在的 `sts2_111.dll`；新 DLL 存成 `.refs\sts2_111.dll`。
2. 核 `0.1.0+<commit>`（应为 `cc1f9462…`）；把该 commit 加进 `GameCompat.KnownBuild`（标 `0.111.1`）。
3. 重编 111 目标：**0 错误** ⇒ 没有硬 API 断裂；再跑 `python tools\scan-patch-params.py 111`。
4. 元数据级 diff（0.115 那次用的那套工具：`tools\tmp\apidiff\run-diff.ps1`，
   见 `docs\plans\game-115-diff.md`）：0.111.0 ↔ 0.111.1 的类型/成员/枚举值差异 + 补丁目标体检。
5. 按 diff 补 `#if` 分支，`install-mod.bat`（`[verify] 3 份实现的版本串都是 vX.Y.ZZZZ  OK`）。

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
