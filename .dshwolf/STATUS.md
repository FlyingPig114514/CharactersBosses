# 状态（2026-12-15 23:45，v0.2.1294 已发布会话结束时）

> ## 🚀 Next phase
> 先读 `docs/plans/HANDOVER-grand-finale-100pct.md`（本会话结论全在里面）。
> 还欠的只有**实机确认**：开一局华丽猎，`mod_log.txt` 里应看到
> `给「杂技/后空翻/投掷匕首/早有准备/逃脱计划」打上「保留」` 与
> `回合开始时留下 N 张「保留」的牌`（N 稳定 5~6）。

## 当前版本：v0.2.1294 —— 已装机 / 已上传创意工坊 / 已推 GitHub
| 环节 | 结果 |
|---|---|
| 构建 | 111 / 113 / 115 三份，0 error；`[verify] 3 份实现的版本串都是 v0.2.1294 OK` |
| 装机 | `install-mod.bat`（游戏目录 mods\CharacterBosses） |
| 打包 | `tools\pack-dist.ps1` → `workshop\content\CharacterBosses`（7 文件）+ `.dist\CharacterBosses-v0.2.1294.zip`（102.84 MB） |
| 工坊 | 条目 3830639796，23:40:51 OK（第一次 23:38:30 传的那份清单是乱码，已重传，manifest 8440596986224007907） |
| GitHub | commit `8587de5`，`main` 与 origin 同步 |
| wiki | `docs/wiki/boss-table.md` / `boss-table.en.md` / `index.html` + `tools/wiki/data.json` + `玩家角色当Boss——Boss意图表.v2.xlsx` 全部重新生成 |

## 本会话结论（数字先说）
| 口径 rows（2 种子 × 200 节奏 × 14 回合） | 结果 |
|---|---|
| 改前（旧口径，保留被模拟器钩子吃掉 = 等于不保留） | 1761/1778 = **99.04%**，失败分布 {3:1, 6:16} |
| 改后（v0.2.1293 已装机那套：五张抽牌卡一律保留） | **2098/2098 = 100.00%**，失败分布 {} |
| 大样本（10 种子 × 500 节奏 = 7 万回合） | 26222/26222 = **100.00%**，落地/场 4.40 → 5.25 |

- **不用改玩法代码**：v0.2.1293 已装机的「五张抽牌卡 `EnsureRetain`」就是那条通路。
- **99.04% 是模拟器 bug**：`sly-v1278-menus.py` 的 `KEEP` 后钩子每回合末重造 `self.retain`
  ⇒ 把 cfg 里的 `retain_all_drawers=True` 整个吃掉 ⇒ 所有「保留」对照跑的都是「不保留」。
- **交接文档原 §4 推荐的路（零件回抽牌堆）走不通**：单开 100%/落地 3.81，叠加保留反而 97.08%。
- 本版实际改动：①特殊效果文案补「她所有抽牌卡获得保留」（16 语言 × 4 键）②**关掉 v0.2.1271 的录视频
  临时开关 `BossLineups.VideoPromoPin`**（否则玩家被锁在三层固定华丽猎/神格观的录制阵容里）
  ③**修 `src/CharacterBosses.json` 的清单乱码**（name 曾是「鐜╁瑙掕壊Boss」、author「椋炵尓」，已从 HEAD 还原）。

## 踩到的坑（已进 cerebrum / buglog）
- 打包前先跑 `.tmp/scan-mojibake.py` 扫私有区字符：清单 JSON 被历史会话的 PowerShell 读写毁过一次。
- 改 `src/CharacterBosses.json` 的 version 用 `.tmp/fix-manifest-version.py`（utf-8-sig），别用 edit 工具（掉 BOM）。

## 已知历史遗留（未动）
- `MYTHIC_FORM_POWER.title` 只有 zhs 有（15 语言缺）；`tha` 的 `relics/ECHO_SWEEP.sep` 空文案
  （`tools/check-localization.ps1` 一直报这 17 处，与本版无关）。
