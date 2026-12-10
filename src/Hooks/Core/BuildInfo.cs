using System;
using MegaCrit.Sts2.Core.Helpers;
using CharacterBosses;

namespace CharacterBosses.Core;

/// <summary>
/// 构建指纹 + 一次性启动日志。
///
/// 用途：
///   · `Tag` 写进日志与上传数据的 `mod` 字段 ⇒ 拿到玩家日志就能确认「他跑的是哪一版」；
///   · <see cref="LogOnce"/> 由 `BossFrameTickPatch` 在第一帧调一次（那时所有程序集都加载完了），
///     顺手装「薄荷尖塔」的伤害预测兼容（见 <c>Core.MintySpireDamagePreviewCompat</c>）。
///
/// ⚠ 改版本时**两处一起改**：这里 + `src/CharacterBosses.json` 的 `version`。
/// ⚠ `Tag` 里**不能有反斜杠**（构建脚本会失败）——写路径一律用正斜杠。
/// </summary>
public static class BuildInfo
{
    /// <summary>构建指纹（日志/数据表里用）。每次改动都要 +0.0.1 并写一句改了什么。</summary>
    public const string Tag = "v0.2.1196 / 2026-12-10（斗蛐蛐：**轰击储不再提前进二阶段** + 仪式兽逐回合换招 + 三处墙钟清零 + 移除红面具）。①用户：「甚至仪式兽都没进 2 阶段她就进二阶段了（仪式兽只会在 2 阶段使用野兽咆哮）」—— 罪魁是我 v0.2.1192 加的兜底 `ArenaWakeFallbackIfStalled`（只看「空了几回合」就强制唤醒）：新增 `CeremonialBeastInSecondPhase()` 闸门，**仪式兽没进二阶段一律不兜底**；主触发仍是 B（野兽咆哮）。②仪式兽前两回合重复第一回合意图：证据显示是**我们放过的**——`ColosseumRoundAdvancePatch` 在 `EndEnemyTurn` 收尾 +1，那一刻正好落在同一次怪物回合的两次 `PerformMove` 之间 ⇒ 去重键里的回合号已经变了 ⇒ 第二次派发被当成合法新招（日志铁证：`仪式兽的「犁」被重复叠到 320（原版应为 160）`、`STAMP_MOVE` 连跑两次）。改法：去重键改用**只由真实回合边界推进的 epoch**（`Hook.AfterPlayerTurnStart` 与 `Model.RollMove` 各 +1），零墙钟。③三处墙钟清零：`BossHookBridge.RunModelHook`（1.5s）、`CharBossMonster.PlayPlannedCards` 的回合开始钩子链（3s，用户说的「3 秒就放弃」其实是这一处）、`CombatSidePatches._realPlayerAutoPlays`（3s 过期 → 改成「按登记时的回合号，换轮即失效」），全部换成 `WaitSettledAsync` 纯状态判据。④削弱轰击储：全难度移除红面具；另加奥利哈钢（v0.2.1188 起）。上一版 v0.2.1195 / 2026-12-10（联机：**她这一回合打出的牌数两端必须相等** —— 四处墙钟/本机记账落点全改）。实机证据（v0.2.1191，两端日志）：`焚烧（CONFLAGRATION）` 打出后两端**都**报 `⚠ 出牌未完成 6.0s`，且同一段出牌阶段耗时 `1131ms` vs `1645ms` ⇒ 一端提前放弃等待、另一端继续等 ⇒ 下一张牌起跑时刻不同 ⇒ 两张牌并发交错 ⇒ `Rng.CombatTargets` 消耗差 2 次、格挡/血量分叉。改法（本次）：①`Task.WhenAny(playTask, Task.Delay(5000))` 换成 `WaitPlaySettledAsync` 纯状态判据（她死亡 / 战斗结束 / 该牌 `Hook.AfterCardPlayed` 已到且不在结算中连续 3 秒去抖），真卡死时不再 5 秒自救（宁可等，也不两端分叉）；②能量/星闸门不再整张吞牌，改成「照剧本预算扣 + 记一行 `能量记账不一致` 日志」；③目标为空不再跳过，改走**两端同一套**五级确定性兜底链（竞技场对手 → 锁定玩家 → 按 NetId 升序第一个真人 → 同场另一只怪 → 自身无需对手）；④额外回合重打判据从本机 bool 换成**剧本牌名/回合号**。另外同样病症还有 4 处（地狱狂徒 8s、小刀 5s、模仿学习两处 5s）一并改成状态判据。上一版 v0.2.1194 / 2026-12-10（联机：**`Rng.CombatTargets` 消耗次数对齐**）。反编译纠正了一个此前的误判：`Rng.NextItem` 只要列表**非空**就必定 `++_counter`（**1 个元素也照滚**）⇒「候选集缩小 ⇒ 少滚一次」不成立；上一版把 `244 vs 246` 归因给「收窄」也是同一误判（那次真正的伤害是「一端收窄一端没收窄 ⇒ 挑到不同的人」）。能改变**次数**的只有两件事：①`CardCmd.AutoPlay` 的 target **我们填不填**（填了原版就不滚）；②她实际打出的**牌数/段数**不同。本版修①：新增 `Patches/AutoPlayTargetRngParity`（`BurnIfWeSupplied`）—— 当我们替原版指定了目标时，把原版本来会执行的那句 `Rng.CombatTargets.NextItem(HittableEnemies)` **先跑一遍**（值丢弃），使「填不填 target」不再影响消耗次数，且**只在多人局（≥2 真人）生效**；接入 `AutoPlayTargetForRealPlayerPatch`（轰击·已唤醒 / 锁定目标两处）、`StampedePlays`、`RainbowMimic`。同时 `CombatSidePatches` 新增 `VanillaWouldBeEmpty` 闸门：只要原版此刻是**空表**就不许我们造出非空表（0 次不能变 1 次），保住「空/不空」的唯一合法自由度只剩「挑谁」。附带把 `HandOffDepthRelease` 的线程池竞态改成 await + finally。②「牌数不同」这一支**尚未修**，最可疑的是 `CharBossMonster.cs:2477` 的 5 秒墙钟超时（两张牌并发交错）、`:2179` 的能量闸门直接吞牌、`:2171` 目标为空不打、`:1422` 本机 bool 的额外回合重打 —— 留待下一版。上一版 v0.2.1193 / 2026-12-10（斗蛐蛐：**原版怪不再双倍行动**）。用户 2026-12-10 拍板「做」。根因：斗兽场每回合把**每只怪的 `PerformMove` 多派一次**，我们的角色 Boss 早有「同回合重复派发」闸门，**原版怪没人管** ⇒ 整场双倍行动（仪式兽拍地两遍 ⇒ 犁 150+150=300 > 满血 292 ⇒ 满血进二阶段；女王/火炬头的攻击、buff、召唤同样两遍）。新增 `Patches/ArenaVanillaMoveDedupPatch`（`MonsterModel.PerformMove` 前缀）：竞技场里对**原版怪**按 `(CombatId, RoundNumber, NextMove.StateId)` 去重 —— 同一轮同一招第二次派下来直接跳过（填 `Task.CompletedTask` 并 return false）；`RoundNumber` 由 v0.2.1192 的 `ColosseumRoundAdvancePatch` 保证正常推进，换轮自动清表；同一轮**不同招**仍各执行一次，不会误挡。只对原版怪 + 只在 `ArenaCompat.NoRealPlayers`；普通对局、我们的 Boss、真人玩家零改动。异常一律放行（宁可双倍也不卡回合）。上一版 v0.2.1192 / 2026-12-10（斗蛐蛐三个 bug：回合推进 watchdog + 仪式兽犁被叠爆 + 轰击储闸门死锁）。①新增 `ColosseumRoundAdvancePatch`：反编译确认 `CombatState.RoundNumber++` 只在 `CombatManager.SwitchSides` 的 Enemy→Player 分支（同块里还调 `PlayerCombatState.IncrementTurnNumber()`），竞技场里挂 `EndEnemyTurn` 后置**对账补推**（原版自己推进过就一个字节不碰；再用「本轮玩家侧是否开始过」保证一轮只推一次）。②**③ 的真正元凶是我自己 v0.2.1171 加的闸门死锁**：`PrepareTurn` 顶部「本回合已完整行动过就跳过」，而 `TurnNumber` 唯一的 `++` 就在被 `return` 掉的代码里 ⇒ 她永远卡在第 1 回合、`Resolve` 永远返回空回合。现在闸门加一条「战斗回合号也没变」才跳过。③新增 `BossOrbitalBombardPower.ArenaWakeFallbackIfStalled`：等不到野兽咆哮超过 3 回合就兜底唤醒。④仪式兽满血进二阶段：斗兽场每回合把 `PerformMove` 多派一次 ⇒「拍地」两遍 ⇒ 犁 150+150=300 > 满血 292 ⇒ `PlowPower` 的 `CurrentHp <= Amount` 在满血成立（日志 270/292 → 野兽咆哮，算术闭环）；新增 `ArenaCeremonialBeastPlowPatch`（把犁夹回原版 150/160）+ `ArenaCeremonialBeastStunGuardPatch`（按原版条件拦过早二阶段，放行条件就是 HP ≤ 犁层数）。上一版 v0.2.1191 / 2026-12-10（**命运同担改成回合起结算**，修联机不同步）。两端 dump（v0.2.1190）显示：客人端 `SHARED_FATE_DISCARD_POWER: 2`、房主没有，且两端停在不同阶段（Start vs Play、action 144 vs 145）。根因：奇巧猎「本回合第一次弃牌 ⇒ 给被锁定玩家上命运同担」是在**弃牌钩子里当场 Apply**，而钩子的触发次数/时机由本机状态（`_firedThisTurn`）决定 ⇒ 一端挂上、另一端没挂上。现在与「本能反应」同一套：钩子里只**登记**（`_pendingBosses`），等她**自己回合开始**（`CharBossMonster.PrepareTurn`，两端必经的确定时点）由 `SharedFatePower.ApplyPending` 统一施加；层数不变（普通 1 / 恐惧 2）。上一版 v0.2.1190 / 2026-12-10（**不再动真人玩家的自动出牌目标** —— 破灭那条链）。玩家原话：「干嘛老想改人家原版的破灭呀」「原版那个没目标的你不要乱改」。根因：`Patches/AutoPlayTargetForRealPlayerPatch` 有一条分支 —— 凡是**真人玩家的牌被自动打出**（最典型：破灭 `HAVOC` 打出抽牌堆顶那张）且原版没给目标时，我们替它挑了「`combat.Enemies` 里第一个活着的」。后果两件：①卡打到不该打的人；②更严重的是**原版那次 `Rng.CombatTargets` 随机选目标被跳过** ⇒ 两端消耗次数不同 ⇒ 联机不同步（实测 signature：同一事件只差 `RNG counter CombatTargets` 2 vs 4，Context 正是 `PlayCardAction card: CARD.HAVOC … targetid:` 空目标）。现在这一支直接 `return`：真人玩家的自动出牌**一律交还原版**（原版自己挑目标、自己滚随机数，两端天然一致）。我们 Boss 自己的自动出牌（轰击那套，`owner.Monster is CharBossMonster` 分支）不受影响。上一版 v0.2.1189 / 2026-12-10（斗兽场：**关掉它自己给双方的强制加成/减益**）。用户：「关掉斗兽场自己给双方的增强或削弱（包括水银沙漏）」。反编译 mvm（斗兽场 3776808522）确认两件事：①它**从不给生物发遗物**（`RelicCmd.Obtain` 只有三处调用，目标都是玩家的记账遗物 `BettingLedger` / `NeowBlessing`）⇒ 那些状态遗物继续只隐藏 UI、不删数据；②真正的「给双方加成」只有一个入口 `Test.Scripts.Patches.FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()`（私有 static，唯一调用点是 `OnVoted`，即看台投完 Left/Right 之后），它按**看台玩家身上的遗物**用 `PowerCmd.Apply` 给「被支持方 supported / 被反对方 opposed」套力量/敏捷/易伤/虚弱/中毒/荆棘/护甲/再生/人工制品/仪式/无实体/格挡（清单 = `RelicBlacklistPatch.ShopWhitelistedTypes`，效果见 `<ApplySupportRelicEffects>d__94`）。本版新增 `Patches/ColosseumNoForcedBuffsPatch`：运行期给那个入口挂前缀，**只在竞技场（`ArenaCompat.NoRealPlayers` 为真）时整段跳过** ⇒ 效果从未落地、不会留下 buff 残影；顺带关掉 `SceneEffectManager.ApplyForDeaths`（击杀后给存活方全体力量，同样是它给双方的增强）。另：**「水银沙漏」不是它发的**（`mvm.dll` 里 `MERCURY` / `Hourglass` 字符串一个都没有），它是原版遗物（塔罗愚的遗物表里有，或真人玩家自己的），`AfterPlayerTurnStart` 对 `HittableEnemies` 打 3 点，而竞技场两侧的怪都在 `_enemies` 里 ⇒ 会打到对家甚至自己（用户看到的「仪式兽莫名其妙的受到了水银沙漏的伤害」）；新增 `ColosseumMercuryHourglassOffPatch` 在竞技场里不结算这一笔，`BossHandPanel.MercuryHourglassDamage` 同时返回 0 ⇒ 最左列意图与伤害预览不说谎。三处都只在竞技场生效，**普通对局一个字节都没变**。上一版 v0.2.1188 / 2026-12-10（增强轰击储：**全难度获得奥利哈钢**）。用户：「增强轰击储，全难度获得奥利哈刚」—— `Core/RegentBombardScript.RelicsNormal()` 里加 `typeof(Orichalcum)`（奥利哈钢）。因为 `Relics()` 是在 `RelicsNormal()` 的基础上再按恐惧模式追加灯笼，所以普通/恐惧**两种难度都会带**，与药水腰带（v0.2.1156 起全难度）同一个位置。她的遗物现在是：天赋君权 / 涅奥的祝福 / 红面具 / 烛台 / 药水腰带 / 奥利哈钢（恐惧模式再加灯笼）。上一版 v0.2.1187 / 2026-12-09（wiki 导出改回取中文源文本 + 发布）。`Config/ConfigLoc.Language` 现在支持环境变量 `CHARBOSSES_FORCE_LOC` 强制语言；`tools/wiki-dump` 启动时把它钉成 `zhs` ⇒ wiki 的 `data.json` 重新拿到**中文源文本**（上一版把 `BossInfoTable` 接进 ConfigLoc 后，导出会按默认语言取到英文，导致英文页生成器报 `MISSING info = 54`、中文页说明变英文）。重新导出后 `MISSING info` 归零（只剩已知的 `MISSING notes = 1`：马萨雷斯的赠礼那句备注缺英译）。本版同时重新生成 `index.html` / `boss-table(.en).md` / `bosses.md` / xlsx 并发布。上一版 v0.2.1186 / 2026-12-09（设置页收尾：**Boss 设计短名 + 悬停说明框也 16 语言了**）。接上一版把设置页界面键 109 个翻完后，剩下两块中文也接进 `Config/ConfigLoc.cs`：①`BossKeys.DesignNameOf(key)` 改成先查 `DESIGN_<Key>`（43 个设计 × 17 语言列，英文沿用 `tools/wiki/i18n-en.json` 的权威译名，`Ω观` 保留 Ω 符号，繁体用台湾用字），查不到再退回原中文名、最后退回 Key ⇒ 新加设计没翻译时只多一条日志、界面不会露出 `DESIGN_`；②`BossInfoTable.cs` 的 118 条悬停说明字面量（281 处，跨 Boss 复用）全部换成 `INFO_0xx`，`Lines()` 的实参顺序/个数一字未动（替换后归一化比对与旧文件逐字节相同）；顺手修掉一个既有坑：`Info` 原本是 `static readonly Dictionary`，换成 `ConfigLoc.T()` 后会在首次访问时按当时语言永久锁死（LocManager 未就绪就锁成英文、玩家中途换语言也不变）⇒ 改成按当前语言惰性重建。至此设置页**面向玩家的文案已无中文**（剩余 10 处 CJK 字面量全在 `Logger.Log` 里）。上一版 v0.2.1185 / 2026-12-09（**设置页 16 语言化**）。用户：「本模组设置界面支持其它语言吗？」—— 之前不支持：`BossConfigModConfig.cs` 里 119 处中文字面量直接进 BaseLib `SimpleModConfig`，整条路径不过 LocManager。本版按 `docs/plans/config-page-i18n.md` 的方案做了：①新增 `Config/ConfigLoc.cs`（生成器 `tools/gen-configloc.ps1` 从 `tools/tmp/cfg-i18n/lang-final.json` 生成）：**109 个界面键 × 17 个语言列**（eng deu fra ita esp spa ptb jpn kor rus pol tur tha ind zht zhs zh），按 `LocManager.Instance.Language` 现取现切，缺语言回落英文再回落中文并记一次日志；中文码用 **`zhs`**（游戏真实语言码）否则中文玩家会掉到英文。②`BossConfigModConfig.cs` 109 个键 / **113 处调用**全部换成 `ConfigLoc.T(...)`；3 个 `const string` 改为**表达式体属性**（不能 static readonly，否则可能早于 LocManager 就绪锁死英文）、1 个局部 const 去 const、5 处插值串改用 `.Replace(\"{v}\", …)` 模板（`{map.DisplayName}` 这类非数字占位不能用 string.Format）。③10 条日志文案不动。翻译由 4 个子代理并行完成（中英为权威稿，其余 14 种按语言分组），自检覆盖富文本标记/占位符/换行/无中文残留。上一版 v0.2.1184 / 2026-12-09（A2 也加「已被 BossPool 接管」横幅）。用户：「A2 在装boss池时也应该注明被接管吧」—— 以前只在 A2 说明段落末尾有一句灰字，容易漏看；现在与 A1 同样在章节标题下方给一条醒目横幅（`已安装「自定义 Boss 池 (BossPool)」⇒ 本节已被接管`），并写清三项（共用匹配池 / 进阶10固定一场原本 / 一定不替换）都不再决定 Boss 结果、勾选值保留、卸载后立刻恢复。上一版 v0.2.1183 / 2026-12-09（设置页章节顺序改回 A1→A6）。用户：「本模组设置页面的顺序是乱的，A1 后面是 A6，然后是 A2」—— `BossConfigModConfig` 里 BGM（A6）被塞在 A1 之后、共用匹配池（A2）排其后，A3/A4 也是倒的。现在严格按编号：A1 地图与 Boss 选择 → A2 共用匹配池/一定不替换 → A3 涅奥的祝福 → A4 本地对战数据 → A5 日志/一键导出 → A6 Boss 战 BGM 来源 →（装怪物乱斗才有）斗蛐蛐。上一版 v0.2.1182 / 2026-12-09（愚者的「基础遭遇」也删掉了）。用户看 BossPool 列表：「我只设计过塔罗愚这一个愚者boss，另一个是？」—— 另一个是 `FoolBossEncounter`（**盲角色的不分档位兜底遭遇**，类体只有一行继承、生成基类 `FoolBoss`，运行时按本幕默认变体决定设计），与上一版删掉的 5 个是同一种东西，当时漏了愚者这一条。现在同样改成 abstract ⇒ 不再注册进 ModelDb、从 BossPool 列表消失；`FoolTarotBossEncounter`（塔罗愚）与调试用的 `FoolTarotBossNormalEncounter` 不受影响。另：用户问「第一幕电球机为什么没有头像」—— `DefectThunderBossEncounter.BossNodePath` 指向 `defect_thunder.png`，该图确实在 `pck_extras.txt` 与 import_proj 里，但 `.godot/imported/` 目录里留着 `defect_thunder.png-*.ctex~RF518ff77.TMP`（导入中断的残留）⇒ 怀疑那张纹理的导入产物不完整，BossPool 拿不到图。待重跑导入验证。上一版 v0.2.1181 / 2026-12-09（删掉 5 个「基础遭遇」的注册）。用户：「能不能把所有基础都删了？」—— BossPool 列表里 `铁甲战士 · 基础` 这类条目是**不分档位的兜底遭遇**（类体为空、生成基类怪物 `IroncladBoss`，运行时按本幕默认变体决定设计），正常流程不用它。做法：把 `IroncladBossEncounter / SilentBossEncounter / DefectBossEncounter / NecrobinderBossEncounter / RegentBossEncounter` 五个类改成 **abstract** —— abstract 类型不会被 ModelDb 注册 ⇒ 不再出现在 BossPool 的「其它章节/其它模组的 Boss」里；档位遭遇（`*_ANGER_BOSS_ENCOUNTER` 等）与调试用「普通战斗版」都不受影响。唯一依赖它们的兜底数组 `Encounters` 改成「每角色一个代表性档位遭遇」（愤怒战/涂毒猎/物理机/血肉骨/无色储），语义不变。观者本来就没有基础遭遇，现在六角色口径一致。上一版 v0.2.1180 / 2026-12-09（①神格观循环重排 ②BossPool 列表里我们的 Boss 现在能区分：`角色 · 设计名（第N幕）` ③装 BossPool 时 A1 也被接管）。①用户：「调换第 7 和第 8 回合（x 和 x+1）的意图，把第 11 回合放到第 9 回合，9、10 回合后调一回合 ⇒ 循环内变为 8、7、11、9、10」—— `WatcherScript` 的 7~11 循环按「新←旧」= 7←8、8←7、9←11、10←9、11←10 重排；进阶 8 的三张升级牌因此落在第 1/7（警惕）、4/9（欺瞒现实）、5/10（旋身）回合。②用户：「这一大堆机器人 boss 在 boss 池里看不出区别」—— 16 个语言的 `encounters.json` 里我们所有遭遇的 `.title` 都只写了角色名，所以 BossPool 列表里 6 个「故障机器人」长得一样；现在统一成 `角色 · 设计名（第N幕）`（设计名取 `BossKeys`，幕号从 `TierBossMonsters.ActN` 的 `TierAct`+`PinnedVariantKey` 反推，34/43 套拿得到；其余语言用英文设计名 + `(Act N)`），另给 `IRONCLAD_BOSS` 这类基础遭遇补「· 基础」。③用户：「让装载该模组时 A1 也被接管」—— 配置页 A1 顶部在检测到 BossPool 时显示醒目提示：本节已被接管、勾选暂不生效（值保留，卸载即恢复）。上一版 v0.2.1179 / 2026-12-09（模组配置页写明「装了 BossPool ⇒ 我们整层让位」）。用户要求把这条关系写进界面，避免玩家两个都开却以为是同一个东西：A2「与原本 Boss 共用匹配池 / 一定不替换」那一段的说明补了一句 —— 装了工坊「自定义 Boss 池 (BossPool)」时本模组**整层让位**，每一幕抽谁由它的池子决定，换不换/混不混匹/一定不替换这些开关**都不再决定 Boss 结果**；两者二选一。上一版 v0.2.1178 / 2026-12-09（**和工坊「自定义 Boss 池 (BossPool)」兼容**）。玩家 CrazyCatParents 在工坊留言：「hopefully this can get compatibility with boss pool mod and just be added into the pool of available bosses, and not just take them all over」。反编译 `BossPool.dll`（作者 Coliber，v0.1.4，依赖 BaseLib ≥3.3.8）确认它的机制：`AllBossEncountersPatch` 枚举**所有** Boss 遭遇（含其它模组加的）、`DiscoveryOrderBossPoolPatch` 接管「这一幕抽谁」、`BossPool*MusicPatch` 按抽中的 Boss 放 BGM。所以它**能发现我们**，冲突的真因是**我们抢 Boss 槽**（`ForVanillaBossCore` 每幕强制替换 + `BossSlotPatches` 写存档槽）⇒ 它抽出来的东西被我们覆盖。新增 `Core/BossPoolCompat`（按 id/类型名**懒探测**，不硬引用它的程序集）：检测到 BossPool 就**让它说了算** —— 本层返回「不替换」，每一幕交给它的池子；我们的遭遇仍在 `ModelDb` 里 ⇒ 自动出现在它的设置界面可勾选。没装它的玩家零影响。上一版 v0.2.1177 / 2026-12-09（`CharBossMonster.CurrentPlayingEntry` 改成**栈式作用域**）。它原来是个裸静态字段「出牌入口 set、finally 置 null」，单层没问题，但一张牌的 `OnPlay` 里再触发另一张牌（或与她某个异步效果交错）时，内层收尾会把外层的值一起清掉 ⇒ 外层剩下的「印牌拦截 / 同侧判定」失效；两端交错顺序不同就会一端拦、一端不拦 ⇒ 生成牌与 `CombatCardGeneration` 计数分叉（实机：客人端多一张 `SLIMEBOSS-SPLIT`、194 vs 195）。现在改成 `_playingStack` + `PushPlayingEntry/PopPlayingEntry`：内层只弹自己那层，外层窗口不受影响；`CurrentPlayingEntry` 仍是同名只读属性，所有读取方零改动。上一版 v0.2.1176 / 2026-12-09（①**群攻意图逐玩家独立预览** ②「旁观」补上单张重载的塞牌拦截）。①用户口径：「肯定是对不同玩家独立显示，因为每个玩家身上的 buff 不同，可能有的有易伤有的没有，肉盾同理」—— 以前整张意图只按 `displayTarget` 算一份数，别人的易伤/肉盾（×1.5）全被抹掉；现在 `BossScriptPlanner` 里群攻牌（`TargetType.AllEnemies`）改用**本机玩家**当**预览**目标，每个客户端算自己那份（易伤/力量/虚弱/肉盾自动算进去，走同一条伤害管道），`Target`（真正出牌目标）不动。②v0.2.1175 实测复现后只剩一个缺陷：客人端多生成一张 `SLIMEBOSS-SPLIT`、`RNG counter CombatCardGeneration` 194 vs 195 —— 落点在「生成牌」这条链；`OutsiderBystanderNoShovePatch` 以前**只覆盖列表重载**，新增单张重载 `AddGeneratedCardToCombat` 的拦截（判据同列表重载，纯同步状态）。上一版 v0.2.1175 / 2026-12-09（联机不同步：**墙钟不许决定状态** —— 休眠冰球格挡的放行窗口改成纯状态判据）。两端 godot 日志同一事件里最扎眼的一项是**隐士格挡 59 vs 52（差 7）**、两只瓦皮 30/30 vs 23/30 —— 7 正好是冰球格挡的数值。根因：`HibernateFrostBlockPatch.OwnFrostInFlight` 用 `Time.GetTicksUsec()` 卡 1.5 秒判断「这笔格挡是不是玩家自己那颗冰球发的」，而它决定的是**拦不拦**：拦住就改发给我方 Boss、放行就给玩家 ⇒ 直接改状态。两端帧时序不同，同一笔格挡可能一端还在窗口内、另一端已出去 ⇒ 一端转给 Boss、另一端发给玩家 ⇒ 格挡当场分叉。现在把窗口换成**纯状态判据**：记 `(回合号, 被动值, 激发值)`，同回合内数值对得上才放行；换回合即作废。与时间无关，两端必然一致。上一版 v0.2.1174 / 2026-12-09（联机不同步：**把我们自己用的本机随机全部去掉**）。顺着「两端随机数消耗/结果必须一致」这条线全仓扫了一遍真实代码（不含注释），我们自己的随机只剩三处，其中两处会改真实状态：①`Powers/BossOmnisciencePower` 通晓万物从玩家抽牌堆弃一张 —— 原来用 `Rng.Chaotic.NextInt(draw.Count)`，而 `Rng.Chaotic` 是**本机随机、不联网** ⇒ 两端弃掉的牌不同；②`Powers/NeowBlessingSpecialPower` 猎人「涅奥的祝福」把本回合手牌最高费随机成 0~3 费 —— 同样用 `Rng.Chaotic` ⇒ 两端费用不同。两处都改成**只由同步状态算**（出牌者 NetId + `CombatState.RoundNumber` + 手牌/抽牌堆张数取模），两端必然同一个结果、且不再消耗任何随机数。第三处 `WatcherLessonLearnedSafePatch` 用的是**共享且带计数器**的 `Rng.Niche`（同步 RNG，两端各跑一次即一致），保留。上一版 v0.2.1173 / 2026-12-09（联机不同步：**收窄窗口不再跨 await**）。两端 godot 日志在**同一个事件**（`After player turn phase one end`，镜像校验和）上 dump 长度相同、差异只有 6 行：隐士格挡 59 vs 52、两只瓦皮 30/30 vs 23/30、静默猎手格挡 3 vs 0 —— 同事件两端 `RNG counter CombatTargets` = **244 vs 246**。根因：`HittableEnemiesSidePatch.PushNarrowTo/PopNarrowTo` 是**本机静态状态、不联网**，而 `StampedePlays` 把它**跨 `await CardCmd.AutoPlay(...)`** 包着；那段时间原版牌效（闪电球/暗黑球/蛇形形态/招架盾…全都走 `Rng.CombatTargets.NextItem(HittableEnemies)`）在窗口里跑 ⇒ 一端收窄、一端没收窄，走的分支不同 ⇒ 随机数消耗次数不同 ⇒ 目标落到不同人身上、格挡与宠物血量当场分叉。本版把惊逃的收窄去掉（目标早就显式钉成她锁定的那位并直接传给 AutoPlay），随机流两端一致；`PushNarrowTo` 现已无调用点。上一版 v0.2.1172 / 2026-12-09（缚魂锁链不再把无色储整手锁死）。用户实测：「储君被上魂缚锁链后就不出牌了，意图那都空了」。原因：§1.1 那张锁/不锁表是按设计稿的手牌条目写的，只要这一回合实际条目对不上（换牌/恐惧模式/表没覆盖到），过滤会把**整手**都锁掉 ⇒ 她空过一整回合。现在 `BossScript.BuildHand` 里做保全：过滤后一张都不剩就**放弃过滤**（回落成不锁）并打日志。上一版 v0.2.1171 / 2026-12-09（竞技场站位：**对面那一侧的原版怪也铺开**）。用户截图：同族小队（神官+信徒+邪教徒 5 只）在斗兽场里挤成一堆，而原版是分开站的。查 mvm（斗兽场 `3776808522`）反编译结论：作者确实做了大量站位适配（`PositionCreaturesWithSlots_Fix` 完全接管 `NCombatRoom.PositionCreaturesWithSlots`，另有 `NCombatRoom_AddCreature_SlotFix` / `_DefensiveSlotFix` / `_PositionCloneSummon`），但**逻辑槽只有 first/second/third/fourth 四个**（`ChaosLogicalSlotPatch`），而 `mvsfight` 点名的怪没有遭遇给的 `SlotName` ⇒ 超过 4 只就落到同一锚点。我们这边 `SpreadForArena` 以前只摆自己的角色 Boss。本版：新增 `SpreadArenaOpponents` —— 竞技场里把**对面那一侧**的原版怪也在他们自己的半场按 `CombatId` 均匀铺开（上下交替、遵守「原版在左/角色在右」），我们自己的侍从/召唤物走原有逻辑不重复动；只在竞技场生效，正常对局零改动。另修两条斗蛐蛐实测问题：①**缚魂锁链对无色储不生效** —— 原版那层 debuff 只发给真人玩家，竞技场没有真人 ⇒ 一次都没挂上，v0.2.1165 的逐回合锁牌表一直空转；现在 `Core/ArenaBindings.EnsureApplied` 在她回合开始主动挂 1 层（挂上后照旧由 `ArenaChainsOfBindingPatch` 重建手牌/计划/意图）。②**储君炸弹炸自己** —— 竞技场双方都是 `CombatSide.Enemy`，群体牌取「敌方列表」时把同阵营也算进去；新增 `Patches/ArenaFriendlyFirePatch`（`CreatureCmd.Damage` 列表重载前缀）在竞技场里剔掉我们 Boss 伤害目标里的同阵营生物（剔空就放行，不制造空列表）。上一版 v0.2.1170 联机不同步：**改的就是华丽猎自己的「本能反应」**）。用户指出「这次出问题的变量就是华丽猎，不是别人导致的」—— 复盘证据支持他：两端 godot 日志里同 checksum 的差异只在我方 Boss 与玩家/瓦皮的格挡血量上，而两端「本能反应」的丢牌/抽牌逐字一致、她的手牌/计划/意图/牌堆/RNG 计数也全同 ⇒ 唯一没被记录、却确实每次都在场的就是**它的执行时机**：以前她一被触发就**当场**改真实牌堆（丢 1 抽 1）并 `ReplanFromRealHand` 当场重算计划，而这一切发生在**别人那张攻击牌的结算中间**（`AfterCardPlayed`）。玩家的牌还在跑原版伤害/格挡/瓦皮替伤链，我们插进去改状态 ⇒ 两端只要落点差一帧，她那一回合的出招**段数**就不同（实机同一次出招：一端 8 段、另一端 15 段；另一端 3 条评估 vs 20 条），玩家与瓦皮挨的伤害、我方 Boss 的格挡于是当场分叉。本版改成：触发时只**记一笔**（`_pending`），等到**她自己回合开始**（`CharBossMonster.PrepareTurn`，两端必经的确定时点、此时玩家那边的牌已全部结算完）再统一补结算（每笔丢 1 抽 1，全部结算完重算一次计划/意图）。功能与数值完全不变，只是把「改她牌堆」挪出了别人的结算窗口。上一版 v0.2.1169（休眠冰球格挡的转发代表改成按 NetId 认 —— 同一路径上确实存在「谁算这一圈第一个」的顺序依赖，顺手修掉；用户怀疑不是它，保留为确定性加固）。上一版 v0.2.1168（诊断补强：不同步摘要补打全体生物 HP/格挡（含宠物瓦皮）、buff 原顺序、遗物清单、Rng 数值属性）。";

    private static bool _logged;

    /// <summary>打一行「构建：…」，并第一次装上运行时才能装的东西（薄荷尖塔兼容等）。只做一次。</summary>
    public static void LogOnce()
    {
        if (_logged) return;
        _logged = true;

        // ★ v0.2.834：**先**装启动期异常快照器（FirstChanceException）——
        //   玩家那个「致命错误！在游戏启动期间遇到了问题」的弹窗来自游戏自己的
        //   `NGame.GameStartupWrapper`（它 catch 之后又 throw），所以之前交上来的日志里什么都看不到。
        //   装上之后，启动期任何被游戏 catch 掉的异常都会在 mod_log 里留一行「⚠ 启动期异常#N」。
        // ★ v0.2.839：第一件事就是装「崩溃面包屑」（同步落盘，进程被强杀也留得住）
        try { CrashTrace.Install(); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("BuildInfo.LogOnce 开始（第一帧）"); } catch { /* 忽略 */ }
        try { StartupWatchdog.Install(); }
        catch { /* 忽略 */ }
        // ★ v0.2.966（用户 2026-11-26：「你试试加诊断补丁」）：
        //   主线程停摆看门狗的心跳 —— 挂 `SceneTree.process_frame`（主菜单也在跳，
        //   不能只靠 BossFrameTick：那个只在战斗里有节点时才被调到）。
        try { StallWatchdog.EnsureHooked(); } catch { /* 忽略 */ }
        // ★ v0.2.983（用户 2026-11-27：「观者mod有bug，打勤学精进会卡住」）：
        //   观者那张牌的「防卡死补丁」也在启动第一帧就找一遍 —— 它挂的是 SceneTree.process_frame，
        //   与战斗 HUD 无关（`BossFrameTick` 只在战斗里才被驱动，不该让「修别人 bug」依赖它）。
        try { WatcherLessonLearnedSafePatch.EnsureHooked(); } catch { /* 忽略 */ }
        // ★ v0.2.996（用户 2026-11-28）：观者「以手拒之」的格挡返还 —— 别返还给被上 debuff 的 Boss
        try { WatcherBlockReturnFix.EnsureHooked(); } catch { /* 忽略 */ }

        try { Logger.Log($"[CharBoss] ===== CharacterBosses 构建：{Tag} ====="); }
        catch { /* 忽略 */ }

        // 启动阶段标记：万一以后又死在初始化中间，日志最后一行就能告诉我们是哪一步
        try { Logger.Log("[CharBoss] 启动阶段 1/5：遥测补发"); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("启动阶段 1/5"); } catch { /* 忽略 */ }


        // 双版本兼容层（v0.107 正式版 / v0.111 beta）：把游戏版本和各项 API 探测结果打出来，
        // 以后一看日志就知道这一把跑在哪个版本、哪些功能被跳过了。
        // 上次没发出去的遥测记录：启动就补发一次（用户 2026-11-20：「加上下次重试」）
        try { Telemetry.RetryPendingUploads(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 启动补发失败（忽略）: " + e.Message); } catch { } }
        try { Logger.Log("[CharBoss] 启动阶段 2/5：小小姐护栏"); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("启动阶段 2/5"); } catch { /* 忽略 */ }
        // 与「小小姐的战斗提示」(XiaoSpireHint) 的互操作护栏：别让它的自动选牌 AI 接管角色 Boss 的选牌/出牌
        try { Patches.XiaoHintBossShield.TryApply(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 小小姐护栏安装异常（忽略）: " + e.Message); } catch { } }
        try { Logger.Log("[CharBoss] 启动阶段 3/5：兼容层探测"); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("启动阶段 3/5"); } catch { /* 忽略 */ }
        try { Core.GameCompat.LogOnce(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 兼容层探测失败（忽略）: " + e.Message); } catch { } }
        try { Logger.Log("[CharBoss] 启动阶段 4/5：手写补丁安装"); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("启动阶段 4/5"); } catch { /* 忽略 */ }

        // ★★ v0.2.533（玩家 2026-11-09：「炼药猎的**群蛇形态多人时会打其他玩家**」）：
        //   `SerpentFormLockOnPatch` / `DarkOrbLockOnPatch` / `PlayerEffectExemption` / `BossBlockAbsorbPatch`
        //   这几套是**手写 Harmony**（要挂 async 状态机的 `MoveNext`，没法用 `[HarmonyPatch]` 特性），
        //   靠自己的 `TryInstall()` 安装 —— 而**这四个 TryInstall 一个调用点都没有**，
        //   也就是说它们**从来没生效过**（日志里也从来没有「已挂 N 个状态机」那一行）。
        //   ⇒ 「多人时群蛇形态随机打人」就是收窄逻辑压根没挂上。
        //
        //   只安装**明确对应「随机/球被动只打被锁定那位」**的两套（用户口径）：
        //     · SerpentFormLockOnPatch：群蛇形态（炼药猎的「蛇形」牌）
        //     · DarkOrbLockOnPatch：黑暗充能球的被动
        //   `BossBlockAbsorbPatch` **故意不装**：用户明确要求「只有炼药猎能挡失去生命」，
        //   那件事由 `BrewerBossBlockableHpLossPatch` 负责（装了这个就变成所有 Boss 都能挡）。
        //   `PlayerEffectExemption` 也先不装（会改变「玩家施加的效果打谁」，需要单独确认）。
        try { Patches.SerpentFormLockOnPatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 群蛇形态锁定补丁安装失败（忽略）: " + e.Message); } catch { } }
        try { Patches.DarkOrbLockOnPatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 黑暗球锁定补丁安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.896：纯诊断（玩家 2026-11-23「抉择储的天际钻头好像不会优先攻击瓦皮」）。
        //   瓦皮承伤是**原版钩子**（`WuppysLoyaltyPower.ModifyPreBlockDamageTarget`）干的，
        //   我们的选靶补丁改不动它 ⇒ 先照出「是被哪一条挡下」（目标/强化攻击/瓦皮已死），再决定要不要动行为。
        try { Patches.WuppyRedirectTracePatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 瓦皮承伤诊断安装失败（忽略）: " + e.Message); } catch { } }

        // 薄荷尖塔（MintySpire2）的「即将受到的伤害」兼容：它可能排在我们后面加载，
        // 所以等所有程序集都到位后再反射挂补丁（拿不到就安静跳过）。
        try { Core.MintySpireDamagePreviewCompat.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 薄荷尖塔兼容安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1098（用户 2026-12-05「你能不能兼容你说的反馈作者的部分」）：
        //   弹幕尖塔（DanmakuSpire）把**玩家侧宠物**当成「被击杀的怪物」——它判的是原版
        //   `Creature.IsMonster`（`Monster != null`，只看模型、不看阵营），
        //   而亡灵契约师的爪牙奥斯提本身就是 MonsterModel ⇒ 玩亡灵契约师时几乎每场打完都刷
        //   A4「二审维持原判 / 再审维持原判」。等所有程序集到位后反射挂它那个死亡补丁
        //   （没装弹幕尖塔 = 一行日志安静跳过；版本对不上也跳过）。详见
        //   `Patches/DanmakuSpireDeathFactsCompat.cs`。
        try { Patches.DanmakuSpireDeathFactsCompat.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 弹幕尖塔兼容安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1109（用户 2026-12-07：「之前兼容的斗蛐蛐模组和这个斗兽场不是同一个，别搞混了」）：
        //   斗兽场（程序集 `mvm`）与斗蛐蛐（程序集 `CricketFightMod`）是**两个不同模组**。
        //   这里只打一行「检测到了」的日志，**不启用任何行为适配** ——
        //   要不要像斗蛐蛐那样改手牌栏出牌动画 / 特殊效果说明框 / 出牌队列回收，
        //   得先在实机上看清斗兽场到底改了什么，再一处一处接（不能照另一个模组猜）。
        try { Core.ColosseumCompat.LogOnce(); } catch { /* 忽略 */ }

        // ★ v0.2.1110（用户 2026-12-07：「作者似乎暂时没有兼容最新版的打算，你试着修修？」）：
        //   斗兽场（`mvm`）在 0.114.0 上初始化失败 —— 它的 `SealOfGoldLotteryPatch` 要找的
        //   `MerchantRelicEntry.OnTryPurchase` 在新版被改名成 `OnTryPurchaseInternal`。
        //   我们不动它的文件，只在运行期把它 `TargetMethod()` 的返回值换掉。详见
        //   `Patches/ColosseumLegacyLookupCompat.cs`（未装 `mvm` 时什么都不做）。
        try { Patches.ColosseumLegacyLookupCompat.TryInstall(); } catch { /* 忽略 */ }

        // ★★ v0.2.903（用户 2026-11-23「疾风观」订正时发现）：
        //   `Core.WatcherRuntimePatches.TryInstall()` **一直没有调用点** —— 和上面 v0.2.533 记的那四个
        //   一模一样的毛病：神格不退 / 许愿固定选 / 真言满 10 层接管 / B 版姿态伤害兜底 这些
        //   运行期补丁**从来没被安装过**（日志里也没有「已挂上…」那几行）。
        //   现在补上调用；它内部对「观者 mod 没装」是**安全跳过 + 下次再试**的（`ModAssembly() == null` 直接 return），
        //   所以 0.107 / 没装观者的玩家完全不受影响。
        //   新增的「斋戒不再使她失去能量」也挂在这批里（`InstallFastingNoEnergyDown`）。
        try { Core.WatcherRuntimePatches.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 观者运行期补丁安装失败（忽略）: " + e.Message); } catch { } }

        try { Logger.Log("[CharBoss] 启动阶段 5/5：完成（如果日志停在这之前，就说明死在对应那一步）"); } catch { /* 忽略 */ }
        try { CrashTrace.Mark("启动阶段 5/5"); } catch { /* 忽略 */ }
    }
}
