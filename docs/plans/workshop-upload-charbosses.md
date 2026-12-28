# CharacterBosses 创意工坊发布记录

> 与 `docs/plans/workshop-upload.md`（那个是 **CriticalCinematic** 项目的）区分开，本文件专记**本模组**。

## 关键信息

| 项 | 值 |
|---|---|
| 工坊物品 id | **3830639796**（存在 `workshop\mod_id.txt`，别删） |
| 游戏 AppID | 2868840（上传器目录里的 `steam_appid.txt`） |
| 账号 | 飞猪 |
| 工作区目录 | `workshop\`（`workshop.json` + `image.png` + `previews\` + `content\CharacterBosses\`） |
| 依赖 | BaseLib `3737335127`（`workshop.json.dependencies`） |
| 可见性 | 由 Steam 网页侧维护（`workshop.json` 里不写 ⇒ 上传不会改动） |

## 打包

> ★ **用户 2026-11-06 定的规则**：只有**明确说「打包」/「上传」时**才生成 `.dist` 里那份 zip。
> 日常 `install-mod.bat` **不再自动打包**（以前每次部署都打一份，`.dist` 堆了 94 个中间版本 zip，
> 全是带 bug 的中间态、没有价值）。现在要打包必须显式带 `pack`：

```powershell
install-mod.bat pack                       # 安装 + 打包（默认游戏路径）
install-mod.bat "D:\...\Slay the Spire 2" pack   # 指定游戏路径 + 打包
install-mod.bat                            # 只安装，不打包
```

**只打包、不重新安装**（改完已经部署过时用这个，最快）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\pack-dist.ps1
```

产物：
- `workshop\content\CharacterBosses\` —— 工坊上传的实际内容（6 个文件）
- `.dist\CharacterBosses-v<版本>.zip` —— 给「工坊连不上」的玩家手动安装用
- `.dist\` 现在只保留**已发布过**的 zip（0.2.406 / v0.2.416 / v0.2.451）。

打包前务必确认 **`docs\安装说明.txt` 的版本号与实际版本一致**（它是 zip 里的说明文件，
pack-dist 会把它原样复制进包里）。本次已把标题行与「本包是 vX」两处更新到 v0.2.451。

## 更新说明（`workshop\changenote.txt`）怎么写 —— 2026-12-26 用户明确要求

> 用户原话：「你这更新的东西别一版本一写啊，我每次上传中间差了几十个版本，这么详细超 steam 上限
> 最后只能显示出几个版本的更新内容。你应该写的更概括一些，浓缩一些，保证玩家能大概看出来更新啥了
> 同时不超字数上限。让所有会话记住这一点」

- **一次上传 = 一段概括**。用户可能隔几十个版本才上传一次 ⇒ 把那几十个 v0.2.XXXX 合并成
  3~5 个板块（例：`【斗蛐蛐适配】/【收藏家藏品】/【其它】`），每块下面 2~4 条面向玩家的短句。
- **上限 4000 字节（UTF-8，约 1300 汉字）**，实际控制在 1~2 KB 最好。
  `tools\mk-workshop-json.ps1` 会硬拦 > 8000 字节、> 4000 字节打黄字告警。
  写之前先问用户「上次发的是哪一版」，用下面「已发布版本」表确定起点。
- **逐版本细节不上传**：全文存档在 `docs\plans\changenote-full-archive.md`
  （v0.2.1698 之前那 155 条、180 KB 的原文都在里面），另有 git 提交信息。
- 面向玩家写「现在用起来是什么样」，不要写类名、日志原文、排障过程。
- 历史教训：v0.2.1635→1698 之间写了 63 条逐版本说明（`changeNote` 涨到 128 KB），
  工坊页面显示不全，玩家反而看不到重点。

## 上传

```powershell
cd sts2-mod-uploader-main\sts2-mod-uploader-main
$env:DOTNET_ROLL_FORWARD = "LatestMajor"     # 上传器是 net8.0，本机只有 .NET 9/10 运行时
& ".\bin\Release\net8.0\ModUploader.exe" upload -w "D:\...\workshop"
```

- 直接跑预编译的 `bin\Release\net8.0\ModUploader.exe`（需要同目录的 `steam_api64.dll`）。
  用 `dotnet run` 也可以，但要能编译 net8.0 目标。
- **Steam 必须先启动并登录**（上传器走 Steamworks 原生 API，读的是已登录会话）。
- 成功标志：控制台最后一行
  `Successfully uploaded '玩家角色Boss / Characters Bosses' to the workshop with id 3830639796!`
  以及 `C:\Program Files (x86)\Steam\logs\workshop_log.txt` 末尾
  `[...] Upload finished for workshop item 3830639796 : OK`

### 踩到的坑：`k_EResultFail`（2026-11-06 首次尝试）

现象：内容上传到 100% 之后 `k_EItemUpdateStatusInvalid` + `Result: k_EResultFail`。
真因在 **Steam 自己的日志**里（上传器的日志只有一句 EResultFail，看不出原因）：

```
[.../logs/workshop_log.txt]
[2026-11-06 21:25:52] [AppID 2868840] Upload workshop item 3830639796 failed (Timeout uploading manifest (size 1777))
```

⇒ **Steam 后端上传 manifest 超时**，与内容无关（13 MB 远低于工坊 100 MB 上限）。
**隔 20 秒重试一次就成功了**（21:27:46 完成）。以后再遇到 EResultFail：
先看 `workshop_log.txt` 那一行的括号内原因，再决定是重试还是查内容（预览图 >1MB、描述超 8000 字等）。

## 已发布版本

| 版本 | 时间 | 备注 |
|---|---|---|
| v0.2.1725 | 2026-12-28 23:22 | 愚者（塔罗愚）Boss 战背景换成**墨影幻灵作者给的「愚者《天地为弦》/ 微风花海」**（动态，她打牌即开花、回合末凋谢，且铺满整个视口）；**装「观者形态与受伤外观」皮肤时朝向修好**：2/3 阶段、以及平静/愤怒/神格切换后都能正对玩家（判据改成看全局矩阵 × 骨架自带符号，皮肤换姿态时的 180° 转场当帧抵消）；轰击储的瓦皮不再跑到玩家那边、也不会多出一只；敌方「佩尔的士兵」不再错误显示血条 |
| v0.2.1717 | 2026-12-28 00:36 | 0.111 正式版适配（炼药猎格挡挡下失去生命 / 得到所有手伤害累计 / 碎屑储彗星重音 / 观者许愿固定永生不死）；普通战斗不再参与状态栏图标增删；同时装联机类模组时取生物名不再空引用；第四幕（心脏模组）进火堆不再闪退 + 胜利音乐不再重放几百遍；第四幕及以后完全不插手；手机「复制日志到剪贴板」按聊天长度打包并带崩溃记录与崩前几十行；无色储「超质量体」不再卡在半空（兜住别的模组的空引用，这张牌能正常结算）；二层「彩虹机」的原版抽牌真正拦住；观者美化/形态类皮肤下观者 Boss 朝向正常；多人（≥3 人）降频优化（意图/面板指纹隔帧、图标对账减半，唯一会改状态的换手重排仍在闸门外每帧跑 ⇒ 不影响同步） |
| v0.2.1698 | 2026-12-26 23:09 | 斗蛐蛐（CricketFight）适配一大轮：回合 1 卡死 / 招架盾打自己 / 覆甲 / 血肉戏法 / 灵魂异鱼无实体层数 / 观者模型愚者 / 战士支配 / 涂毒猎进阶 / 毒雾自毒 / 带毒刺击转移 / 帝皇蟹夹击 / 仆从储 / 沙虫吞仆从 / 群蛇形态打假玩家 / 负面无视人工制品 / 无实体与实验体三阶段换靶 / 无色储缚魂锁链逐回合锁牌表（并前掉斗蛐蛐的魂缚击晕摘锁链）/ 红蓝观节制与时间扭曲的阵营判据 / 鬼祟 / 休眠 …；藏家藏品补虚无消耗 + 标记名登记进网络 SavedProperty 表（修「思维抽取打出后卡在手牌里」）；塔罗愚死神形态攻击预览段数翻倍；16 语言若干文案修正 |
| v0.2.513 | 2026-11-08 22:21 | 新增「蛇咬猎」（共 30 个：一层 10／二层 9／三层 11）；斗蛐蛐适配（30 档各暴露成独立怪物类）；修 Boss 杂交 / 面板不显示 / 飞镖预览偏低 / 多人不同步 |
| v0.2.451 | 2026-11-06 21:27 | 新增「电球机」「仆从储」（共 27 个）；三层事件机首次真正可遇到；意图/联机一批修复 |
| v0.2.416 | 2026-11-05 | 三层「状态机」、Boss 改成「按层数 + 同角色编号」 |
