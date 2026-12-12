# 手机（Android）升到 0.115.0 本体 —— 2026-12-12 实机记录

对象设备：荣耀 Magic8 Pro（`A3TE026721000487`），包名 `com.megacrit.sts2re`（**不是** `com.megacrit.sts2`）。
启动器：`ModinMobileSTS/Sts2MobileLauncher` v0.1.15（versionCode **117**，已从 v0.1.14/116 覆盖安装，数据保留）。

## 1. 做了什么

| 步骤 | 结果 |
|---|---|
| 启动器 APK v0.1.15 下载 + `adb install -r` | 成功，`dumpsys` 显示 `versionName=v0.1.15 versionCode=117` |
| PC 游戏本体打成 payload zip（`tools\make-phone-body-zip.ps1 -Ver v0.115.0`，**不压缩**） | `.tmp\phone-dl\SlayTheSpire2-v0.115.0.zip` 2,269,475,783 B（213 个文件） |
| 推到手机 `/sdcard/Download/` | 53.5 MB/s，40 秒 |
| 启动器「版本 → 游戏本体 → 导入」走 SAF 选择这个 zip | 导入+打补丁约 6 秒（UFS 直写），生成 `files/payloads/sts2-v0.115.0-5b7e59a8-395dc11003ea/game/`，并被设为当前 |
| 兼容包 | 启动器自动 OTA 到 **v0.8.1**（12 个目标，新增 `v0.115.0`；旧的 v0.8.0 只有 11 个、最高 0.114.0） |
| 本地 Downfall（`D:\SteamLibrary\...\mods\Downfall`，6 个文件）推到 `files/mods/Downfall/` | 成功；`Downfall.dll` 2,394,112 / `Downfall.pck` 98,667,660 / `catfall2.*` 与本地一致 |
| CharacterBosses | 手机本来就是 **v0.2.1214**（`Impl115` 已在包内），无需改 |

本体身份核对（与兼容包 `v0.115.0` 目标声明一致）：
`release_info.json` = `commit 5b7e59a8 / version v0.115.0 / 2026-12-10T22:46:58Z`；
`data_sts2_windows_x86_64\sts2.dll` sha256 = `395dc11003ea6abed934d9ce13cec62c151715b30399a0d7805978a4e3bdbbf0`
（= 兼容索引里 `targets[v0.115.0].sts2_dll_sha256`）。导入后的 `.payload_manifest.json` 记录 `pck_patches` 三项全 `true`（`sentry_autoload_disabled` / `project_binary_patched` / `extension_list_patched`），`pck_sha256_after_patch = bdda0bd7…`。

## 2. 撞到的硬故障：RitsuLib 没有 0.115 变体

第一次启动 0.115 直接弹「致命错误！在游戏启动期间遇到了问题」。`files/logs/sts2.log` 定位到：

```
E godot [ERROR] System.MissingMethodException: Method not found:
  int MegaCrit.Sts2.Core.Saves.CharacterStats.get_TotalWins()
   at ...ProgressSaveManager.LoadProgress_PatchedBy<com.ritsukage.sts2-RitsuLib.framework-core__com.sts2mobile>
```

根因不是我们模组：**RitsuLib 的运行时是按旧版 `sts2.dll` 编的**，它 patch 了 `ProgressSaveManager.LoadProgress`，里面读 `CharacterStats.TotalWins`，而 0.115.0 把存档结构从 v26 分到 v27（`Splitting character stats by mode`）后这个属性没了。

证据（两处都查过，不是版本旧的问题）：

- 手机上的 RitsuLib **0.6.16**：`files/mods/workshop/public-beta/3747602295/compat/` 只有 `0.107.1 / 0.111.0 / 0.113.0 / 0.114.0`
- Steam 创意工坊最新 RitsuLib **0.6.19**（`3747602295`）：`compat/` 同样是这四个，`ritsulib-variants.manifest` 的 `variants` 也只到 `compatTarget: 0.114.0`

⇒ 升 0.6.19 也救不了 0.115，必须等上游出 0.115 变体。顺带一条可选补丁也在这个版本废了：`[Optional] additional_hook_lifecycle_before_turn_end - Failed ✗ / Target method not found: Hook.BeforeSideTurnEnd`。

处理方式：在启动器「模组」页把 **RitsuLib 关掉**（开关状态，不是删文件；文件仍在原位，等上游支持 0.115 后一键打开即可）。
代价：**RandomForeseer（随机数预测）** 依赖 RitsuLib ⇒ 加载时报
`Tried to load mod RandomForeseer, but it depends on mods which have not been loaded: STS2-RitsuLib!`，被跳过（非致命，游戏正常进主菜单）。

## 3. 最终可玩状态（已实测三次启动）

```
[Loader] 双版本外壳：游戏=0.1.0+5b7e59a8…（探测到 0.115 主线）⇒ 加载实现 CharacterBosses.Impl115.dll
[CharBoss] CharacterBosses 构建：v0.2.1214 / 2026-12-12
[Mods] Android mod initialization loaded 10 mods (17 total).
Finished mod initialization for '玩家角色Boss (Characters Bosses)' (CharacterBosses).
Finished mod initialization for 'Downfall' (Downfall).
```

已加载 10 个：BaseLib / BaseLib Compatibility Helper / SilentFX / RegentFX / MintySpire2 / CharacterBosses / Intent Graph / LieRenTVmod / Watcher / **Downfall**。
主菜单出现我们的「角色Boss设置」，Downfall 十套角色模块（Collector/Gremlins/Snecko/SlimeBoss/Hermit/Hexaghost/Champ/Awakened/Automaton/Downfall）全部完成初始化。

启动器里处于「关闭」状态的（用户自己设的，除了 RitsuLib）：NationalSpire(1.1.8) / catfall2(猫坠2 1.0) / BetterAnimation2 / LustTravel2 / RandomMonsterMod。
本次把 **Downfall 打开**了（用户明确要求装这份本地 12-11 构建），**catfall2 保持关闭**。

## 4. 仍然卡着的

- **NationalSpire 1.1.9 装不了**：工坊版 `min_game_version 0.115.0` 且 `dependencies: [{"id":"STS2-RitsuLib","min_version":"0.6.16"}]` —— 本体够了，但 RitsuLib 在 0.115 上跑不起来 ⇒ 手机保持 1.1.8。
- **Downfall 工坊版 0.1.29** 没装：用户指定要 PC `mods\Downfall` 这份本地开发构建（`Downfall.json` 里版本串还是 `0.1.15`，二进制是 2026-12-11 12:54/12:57 重编的）。
- 想要 RandomForeseer / BetterAnimation2 的话：切回「启动配置 → v0.114.0」，再把 RitsuLib 打开（两台配置互不影响，本体两份都在）。

## 5. 设备上留着的文件

- `/sdcard/Download/SlayTheSpire2-v0.115.0.zip`（2.27 GB，导入源，可删）
- `/sdcard/Download/SlayTheSpire2-v0.114.0.zip`（2.26 GB，上一版导入源，回滚用）
- `/sdcard/Download/sts2-android-compat-v0.8.1.zip`（3.2 MB，启动器已自动装好，可删）
- `files/payloads/` 里五份旧本体（0.110.1 / 0.111.0 / 0.113.0 / 0.113.1 / 0.114.0）+ 新的 0.115.0，合计约 12 GB

## 6. 操作口径（下次照抄）

- 导入本体走 UI：`版本` → `游戏本体` → `导入` → SAF 选 `/sdcard/Download` 里的 zip；iOS/系统选择器用 `adb shell input tap` + `uiautomator dump` 定位（本仓库脚本 `.tmp\uidump.ps1`）。
- 模组开关是**启动器设置**（`Skipping loading mod X, it is set to disabled in settings`），移动文件到 `files/mods-disabled/` 只是绕路，正规做法是模组页拨开关。
- adb 在 `.tools\platform-tools\adb.exe`；腾讯 Androws 的 adb 会抢先起 v39 server 导致版本不匹配，先 `adb kill-server` 再连。
- 应用私有目录必须 `run-as com.megacrit.sts2re`；日志在 `files/logs/sts2.log`（本轮，每次启动轮转）与 `files/.config/SlayTheSpire2/logs/mod_log.txt`（我们模组自己的）。
