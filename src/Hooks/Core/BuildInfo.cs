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
    /// <summary>构建指纹（日志/数据表里用）。每次改动都要 +0.0.1 并写一句 —— **只写这一句**（见下面的 v0.2.1339 口径）。</summary>
    public const string Tag = "v0.2.1570 / 2026-12-23（**三条**（用户 2026-12-23）：①**姆忍加上华丽猎同款「下 2 张牌」展示**（`BossSlyPreview` 扩到姆忍：只画抽牌堆顶 2 张小卡面，不碰红/金框那条）②**嘉豪忍那场的「艾伦·沃克」音乐**（蕾忍 mod 的 `NinjaAudio.PlayLooped(Faded.mp3)`，自建 `AudioStreamPlayer` 会自循环 ⇒ 退战斗也不停）：新增 `NinjaJiahaoBgm` —— 他倒下 / 战斗结束时反射调 `NinjaAudio.Stop` + 清 `ActivePlayers`，再 `StopCustomMusic()` 把胜利音乐要回来 ③**有自制 bgm 的 Boss（神格观/华丽猎/根除骨）死亡后不播胜利 bgm**：新增 `BossBgm.GiveVictoryMusicBack`，在 `Hook.AfterCombatEnd/AfterCombatVictory`（`IsInProgress=false` 之后）补 `UpdateMusic`(若 `_currentTrack` 为空) + `StopCustomMusic` + `UpdateTrack`）。v0.2.1569 / 2026-12-23（**★ 临时：测 Boss 用**（用户 2026-12-23：「一层正常随机，2 层固定为姆忍，3 层固定为嘉豪忍和根除骨（进阶 10）。随时做好撤销准备」）：`BossLineups.TempPinnedMain` 表把主 Boss 钉死 —— 第 1 层 null（照常随机）/ 第 2 层 `NINJA_MU` / 第 3 层 `NINJA_JIAHAO` + `NECROBINDER_ERADICATE`；**撤销只需把该表改成 null**）。v0.2.1568 / 2026-12-23（**把姆忍的 `KelaPower`（蕾克拉）挂回去**（用户 2026-12-23：「蕾克拉不要去掉，去掉了他就没蕾克拉用了」）——1567 把它和另两颗纯展示徽章一起撤了，导致她没法用蕾克拉；现在只撤 `HamoodStarsPower`（辉星）/`HamoodCursePower`（哈姆杀所有）两颗，`KelaPower` 保留）。v0.2.1567 / 2026-12-23（**姆忍身上只留「哈姆的哈贝贝」一颗 power**（用户 2026-12-23：「只保留哈姆的哈贝贝」）：撤掉三颗纯展示徽章 —— `KelaPower`（蕾克拉）、`HamoodStarsPower`（辉星 999）、`HamoodCursePower`（哈姆杀所有 999/9999）；真实数值照旧锁死（`pcs.Stars=999`、`LexKela.Set(shadow,999)`）。「哈姆的哈贝贝」描述按用户原话改写，并把「哈姆杀所有」那 999 的规则并进去）。v0.2.1566 / 2026-12-23（**姆忍卡组调整**（用户 2026-12-23）：删掉启动流程 `BootSequence` 与究极防御 `UltimateDefend`；塞入 1 张血墙 `BloodWall`、2 张流光溢彩 `Glitterstream`、2 张群星斗篷 `CloakOfStars`、2 张残影 `Blur`、2 张火焰屏障 `FlameBarrier`、2 张暗影之盾 `ShadowShield`、2 张冰川 `Glacier`、2 张回响斩击 `EchoingSlash`、2 张冲刺 `Dash`（38+17=55 张内容牌 + 8 张基础牌 = 63）；新增 `LexMuNinjaMechanics.ArrangeDeckAlternating` 在建牌堆时按真实 `CardType` 重排成「攻击/技能交替、诅咒等距插入」，让攻击牌与技能牌尽量均匀分布）。v0.2.1565 / 2026-12-23（**姆忍「哈姆杀所有」的 999 真正画到界面上**（用户 2026-12-23：「没有意图」）：上一版只是把 `MoveState.Intents` 里的 `DeathBlowIntent` 换成无来源攻势意图，而**我们的手牌栏意图行根本不读 `MoveState.Intents`**（它按 `Plan` + 「独立意图」两列自己画）⇒ 玩家看不到。现在那一发 999/9999 走「独立意图」管道：`BossHandPanel.Extra` 的 `damages`（画成无来源攻势意图、带数字 999）＋ `BossSourcelessDamage.Total`（发布给第三方）；`KillAllIntentDamage(boss)` 只在「她是姆忍且哈姆杀所有还在她手上」时返回 999/9999）。v0.2.1564 / 2026-12-23（**姆忍「哈姆杀所有」的 999 意图改用本模组的无来源攻势意图**（用户 2026-12-23：「目前这个致死意图不太对（只有一个小镰刀，没数字），你把它改成本模组的无来源伤害意图」）：`LexMuCurseIntentPatch` 以前补的是原版 `DeathBlowIntent`（只画镰刀、不显示数字），现在改成 `SourcelessAttack.Make(999/9999, 1, aoe: true)`——和灾厄骨/奥斯提/欧米伽同一个图标，数字照常显示）。v0.2.1563 / 2026-12-23（**姆忍的抽牌堆/弃牌堆按钮补上**（用户 2026-12-23 截图：「姆忍的抽牌堆和弃牌堆怎么不见了？」）：`BossPileButtons` 那对原版牌堆按钮以前只给华丽猎接（`GrandFinaleSilentBrain.Matches` 一道闸），而姆忍本来就是真牌堆 Boss（42 张牌库、每回合抽 5 张、挨打丢1抽1）⇒ 新增 `IsRealPileBoss`（华丽猎 || 姆忍），两个入口都改用它）。v0.2.1562 / 2026-12-23（**把塔罗愚的出现频率降到约三分之一**（用户 2026-12-23）：`BossLineups.Build` 里对 `FOOL_TAROT` 加一道**确定性抽签**闸（`RankOf(种子,幕,场,＃fool_frequency_roll) % 3 == 0` 才让它进候补；主 Boss 表与搭子表都滤；滤掉后角色数不够凑齐本场 Boss 数就不滤））。v0.2.1561 / 2026-12-23（**修联机击杀黑球机时不同步**（玩家 godot.log 实证：`Checksum ID 53` + STATE DUMP 房主 1 只双尾鼠 / 客人 2 只）：黑球机死亡后「鼠消失 / 转阵营」的收尾全程改成**同步**（不再 `await PowerCmd.Remove` —— 它里面有 `Cmd.CustomScaledWait(0.2~0.4s)`，两边醒来的时刻不同 ⇒ 校验和分叉），只调同步的 `RemoveInternal()`；「逐只驱动双尾鼠」也从 fire-and-forget 改成 `__result = ChainAsync(...)` 接进原版 `AfterAllPlayersReadyToEndTurn` 的 await 链）。v0.2.1560 / 2026-12-23（**砂忍和厨忍的恐惧支配也并进按幕分层**（用户：「让砂忍和厨忍也用 3 层的恐惧支配（即回合结束时 1 脆弱那个）」）：砂忍的遭遇不再返回 `SAND_NINJA_DOMINION`（沙壁那条模型保留 id、只是不再被返回；砂忍自己的牌/能力给的沙壁不变）、厨忍以前**根本没覆写 `GetDominion()`** ⇒ 基类按角色号查不到 ⇒ 返回 null（这一幕完全没有支配）；现在六只蕾忍的遭遇都返回 `LEX_NINJA_DOMINION`，并加一行「6 只蕾忍的支配挂载核对」诊断日志）。v0.2.1559 / 2026-12-22（蕾忍的支配 2 层发牌时机改成 `BeforeSideTurnStart`（**起手抽牌之前**，和原版愚者的支配一致）⇒ 蚊子手/哈姆杀所有 有可能直接进起手手牌）。v0.2.1558 / 2026-12-22（给「支配描述按层取」加一行实机核对日志：`支配描述（第 N 层）= [...]`，确认真取到了当层那一句而不是原始键）。v0.2.1557 / 2026-12-22（蕾忍的支配 1 层的攻击牌计数**改成跨回合累计**（用户：「你这个怎么不跨回合计数？」）——整场战斗一直数，只在进房时清零）。v0.2.1556 / 2026-12-22（蕾忍的支配 1 层**改成发「岚刀」**（用户更正：不是岚刀一直切；岚刀不触发该效果）+ **塞牌有动画**（照原版「塞牌给玩家」：`AddGeneratedCardToCombat` → `CardCmd.Preview(0.75s)` → `Cmd.Wait(0.8s)`）+ **支配描述只显示当层那一句**（`NinjaDreadLayers.LayerDescription` 按幕取 `DREAD.NINJA_DOMINION.description_L1/L2/L3`）；另加调试开关 `charbosses_ninja_layer.txt` 强制层数便于实机验证）。v0.2.1555 / 2026-12-22（**蕾忍的支配改成按幕分层**（用户 2026-12-22）：1 层 = 每打出 2 张攻击牌就把 1 张「岚刀一直切」塞进弃牌堆（岚刀一直切本身不算）；2 层 = 战斗开始时把 1 张「蚊子手」+ 1 张「哈姆杀所有」塞进抽牌堆；3 层 = 你的回合结束时获得 1 层脆弱（照原版诅咒「羞耻」的做法置 `SkipNextDurationTick`，所以下回合开始时还在；旧版挂在敌方侧回合结束、脆弱其实是上给敌人的）。四只蕾忍（刀忍/手忍/姆忍/嘉豪）的遭遇现在都返回同一只 `DOMINION.LEX_NINJA`，另外三个旧模型保留 id、行为转调同一份实现）。v0.2.1554 / 2026-12-22（**修「双尾鼠对我打出了双倍的伤害」**：`DriveAsync` 以前用 `AllRats`（只看类型名）⇒ 原版普通遭遇 `TWO_TAILED_RATS_NORMAL` 里的三只双尾鼠，我们在「玩家结束回合后」先驱动一次、原版敌方回合又跑一次 ⇒ 每只鼠每回合出手两次。现在驱动/朝向/意图刷新/死亡结算一律只碰 `ManagedRats`（`_managedRats` 里我们召的那些）；`AfterAllPlayersReadyToEndTurn` 那道闸也补上了）。v0.2.1553 / 2026-12-22（**杂耍战「燃烧契约」把复制品真正塞进她的影子的手牌**：`CardPileCmd.AddGeneratedCardsToCombat` 落哪个牌堆看的是 `card.Owner`，`CreateClone()` 会沿用原主人（真人玩家）⇒ 复制品跑到玩家手里、日志里一直是「这张克隆不在她手牌里」；改用 `CreateCloneForPlayer(boss.Shadow)`；触发器也从 `Hook.AfterCardPlayed`（实测一次都没响）换成**原版 `JugglingPower.AfterCardPlayed` 的前缀**，读它内部 `cardToClone` 精确判定「这一次真的要复制」）。另：**特殊效果文案集体修订**（用户 2026-12-22 逐条给的新文案，中文 + 英文）：奇巧猎「命运同担」改成「你在下回合开始时丢弃 1/2 张牌」、蛇咬猎恐惧「三→3」、电球机「引雷针」改成「每在一回合内打出 3/5 张牌就失去 1 点集中」+ 恐惧版暴风雨已升级、涂毒猎恐惧**新增**一条「毒雾已升级、蜃景换成触媒+」（新键 `SILENT_BOSS.special_act2_dread`）、灾厄骨/铸剑储/仆从储/放血战/蛇眼猎/血肉骨/灵魂骨/无色储君/炼药猎的恐惧版按新口径删改、能力机把「祭仪/火热研究」改成「非衍生的能力牌」、杂耍战改成「战斗开始时你获得 1/2 层杂耍 + 复制攻击牌时也给铁甲战士 1 张本回合免费的复制品」；另：**恐惧版引雷针移除每回合最多一次的限制**、**意图图里仆从俯冲在恐惧下按 16 算**、顺手修了 eng 里「时候未到」两条被 `s→u` 写坏的键）";

    // ★★ v0.2.1339 口径（用户 2026-12-17 定）：
    //   `Tag` **只写本版这一句**（「版本号 / 日期（一句话）」），**不要**再把上一版的正文接在后面 ——
    //   那样每版累加，到 v0.2.1338 已经 153,119 字：本机 telemetry 一行 511 KB、
    //   启动横幅每次往 mod_log.txt 里灌几十万字节。
    //   历史说明写进 `workshop\changenote.txt`（面向玩家）与 `docs/plans/changelog-history.md`；
    //   到 v0.2.1338 为止的 Tag 原文另存 `docs/plans/buildinfo-tag-archive.md`。;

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
        // ★ v0.2.1409（用户 2026-12-18）：「兼容一下意图状态机 mod，让其能正常显示本模组 boss 的意图」
        //   —— 反射挂 `IntentGraphGenerator.GenerateGraph` / `GenerateAndCacheGraphForCreature` 的后置，
        //   把我们的剧本（每回合一个节点 + 聚合好的图标 + 箭头 + 回合标签）交给它画。
        try { Core.IntentGraphCompat.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 意图状态机兼容安装失败（忽略）: " + e.Message); } catch { } }
        // ★ v0.2.1419（用户 2026-12-18）：「所有人」在意图描述里改成按**单体 / 群体**显示，不再按玩家人数。
        //   v0.2.1410 那版是无差别打标（单体也写成所有人）⇒ 已整体回滚；这版是白名单。
        try { Core.BossIntentAoE.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 「所有人」按单体/群体 安装失败（忽略）: " + e.Message); } catch { } }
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

        // ★ v0.2.1545（用户 2026-12-22）：「收藏家藏品堆是**检索式取出**（不走原版抽牌）⇒ 观者「机械将神」
        //   取出时不触发 `AfterCardDrawn`、少给 2 张奇迹」⇒ 启动就挂一次（它自己 2 秒节流；崩坠排在后面时
        //   由 `BossFrameTick` 里的重试继续探）。
        try { Patches.DownfallCollectibleDrawCompat.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 收藏家藏品·机械将神 补丁安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1246（用户 2026-12-14：「兼容一下**随机数预测**的伤害预览（之前只兼容了薄荷尖塔的）」）：
        //   随机数预测（RandomForeseer，工坊 3747531952）同样按「意图」算回合结束伤害，
        //   我们那几笔「无来源伤害」它也看不见 ⇒ 反射给它的 `CombatPredictionProjector` 挂后置补丁
        //   （没装就安静跳过；它比我们晚加载时由 `BossFrameTick` 的 4Hz 慢车道继续重试）。
        //   详见 `Patches/RandomForeseerDamagePreviewCompat.cs`。
        try { Patches.RandomForeseerDamagePreviewCompat.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 随机数预测兼容安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1267（用户 2026-12-15：「怎么让 AI 顾问认识我们模组的 Boss / 把意图表和特殊效果喂给它」）：
        //   SpireAdvisor 把我们的 356 个模型一律编码成 `<UNK>`（它自己的日志：`they will safely encode as <UNK>`）。
        //   反射给它的词表类 `SpireHost.Obs.Vocab.VocabSet` 挂前缀 ⇒ 把我们的**特殊效果**翻译成
        //   原版里语义最接近的那个 power（映射表 `Core/AdvisorVocabAlias`）。没装就安静跳过。
        try { Patches.SpireAdvisorVocabAliasPatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] AI 顾问词表别名安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1270（用户 2026-12-15：「即使她挡下了所有毒伤，似乎还是会播放受伤动画并跳出伤害数字」）：
        //   炼药猎用格挡吃「失去生命」的那条补丁挂在最后一步 `LoseHpInternal` 上，而原版在更早的
        //   `CreatureCmd.GetDamageResults` 里就把这一笔算成「全额掉血」了（数字 + 受击动画那时就演完了）
        //   ⇒ 现在在 GetDamageResults 上再挂一个前缀，把她有格挡时的 `Unblockable` 摘掉，
        //   让原版自己按「被格挡」结算/演出。找不到方法就安静跳过（仍有 LoseHpInternal 兜底）。
        try { Patches.BrewerBossBlockablePipelinePatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] 炼药猎格挡画面补丁安装失败（忽略）: " + e.Message); } catch { } }

        // ★ v0.2.1272（用户 2026-12-15：「这 AI 有的时候让我打奥斯提，但是敌方奥斯提是不可选中的」）：
        //   只改顾问的**候选动作**（`CombatDecision.IsHittable`）—— 敌方奥斯提/随从不再被当成可选目标。
        //   游戏本体逻辑一个字不动（用户明确要求）。
        try { Patches.SpireAdvisorUnselectablePetPatch.TryInstall(); }
        catch (Exception e) { try { Logger.Log("[CharBoss] AI 顾问目标过滤安装失败（忽略）: " + e.Message); } catch { } }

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
