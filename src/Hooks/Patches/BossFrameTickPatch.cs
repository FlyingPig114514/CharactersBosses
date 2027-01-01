using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using CharacterBosses.Core;
using CharacterBosses.Monsters;
using CharacterBosses.UI;

namespace CharacterBosses.Patches;

/// <summary>
/// 每帧驱动 —— **只挂原版每帧一定会跑的方法**，绝不依赖 mod 自己的 Godot 回调。
///
/// 为什么（本轮实机证据）：<c>mod_log.txt</c> 里 <c>帧回调 ok</c>（<see cref="BossHandPanel"/> 的心跳）
/// **一条都没有**，而同期「手牌栏跟随」却有 —— 说明 <c>BossHandPanel.OnFrame</c> 从来没被调用：
///   ① <c>GetTree().ProcessFrame += OnFrame</c>（在 <c>_Ready</c> 里挂的）没生效；
///   ② <c>_Process</c> 重载也没被调到。
/// 于是写在里面的「君王之剑镜像」「随从朝向站位」一次都没跑，诊断日志自然是空的。
/// 本项目所有真正生效的逻辑走的都是 Harmony（<c>OrbLocalVisualPatch</c> 里有同样的教训）。
///
/// 这里挂三个来源，每个**第一次被调到时各打一条日志** —— 这样下一轮日志能直接看出
/// 到底哪个原版每帧方法真的在跑（上一版只挂前两个，结果一条心跳都没有，无法判断是没跑还是没挂上）：
///   · <c>NStarCounter._Process</c>：原版辉星计数器（战斗房间里常驻，负责转光环）
///   · <c>NEnergyCounter._Process</c>：能量球数字补间
///   · <c>NSovereignBladeVfx._Process</c>：君王之剑绕着 Boss 飞 —— **这把剑肉眼可见地在动，
///     所以它一定每帧在跑**，是最可信的那个来源；顺带在这条里直接镜像这一把剑。
/// </summary>
[HarmonyPatch(typeof(NStarCounter), nameof(NStarCounter._Process))]
public static class BossFrameTickStarPatch
{
    [HarmonyPostfix]
    public static void Postfix() => BossFrameTick.Tick(BossFrameTick.SourceStar);
}

/// <summary>备用驱动源：能量球每帧补间。</summary>
[HarmonyPatch(typeof(NEnergyCounter), nameof(NEnergyCounter._Process))]
public static class BossFrameTickEnergyPatch
{
    [HarmonyPostfix]
    public static void Postfix() => BossFrameTick.Tick(BossFrameTick.SourceEnergy);
}

/// <summary>
/// 原版 <c>NSovereignBladeVfx.UpdateHoverTip</c> 把剑牌说明框摆在热区**右侧**
/// （<c>_hitbox.GlobalPosition + Vector2.Right * _hitbox.Size.X</c>）。Boss 的剑在最右边 → 框出屏。
/// 这里在它之后把框挪到热区左侧；玩家的剑不动（判定在 <c>RepositionHover</c> 里）。
/// </summary>
[HarmonyPatch(typeof(NSovereignBladeVfx), "UpdateHoverTip")]
public static class BossBladeHoverPositionPatch
{
    [HarmonyPostfix]
    public static void Postfix(NSovereignBladeVfx __instance)
    {
        BossSovereignBlade.RepositionHover(__instance);
    }
}

/// <summary>
/// 最可信的驱动源 + 精确目标：君王之剑自己的每帧方法。除了驱动统一的 Tick，
/// 还直接把**这一个** <c>NSovereignBladeVfx</c> 的内层骨架镜像掉（不依赖找到 Boss 节点）。
/// </summary>
[HarmonyPatch(typeof(NSovereignBladeVfx), nameof(NSovereignBladeVfx._Process))]
public static class BossFrameTickBladePatch
{
    [HarmonyPostfix]
    public static void Postfix(NSovereignBladeVfx __instance)
    {
        BossSovereignBlade.MirrorOne(__instance);
        BossFrameTick.Tick(BossFrameTick.SourceBlade);
    }
}

/// <summary>
/// 统一的每帧入口：把「跟着 Boss 走 / 君王之剑朝左 / 随从朝向站位」串起来。
/// 只有场上真的有我们的 Boss（<see cref="BossHandUi.CurrentBoss"/>）时才干活。
/// </summary>
public static class BossFrameTick
{
    // ── 每帧预算（2026-11-20：修手机偶发 20~39ms 尖峰）────────────────
    private static int _fpFrame;
    private static bool _phoneLike;
    private static bool IsPhoneLike()
    {
        try
        {
            if (_phoneLike) return true;
            string os = Godot.OS.GetName();
            _phoneLike = os == "Android" || os == "iOS";
            return _phoneLike;
        }
        catch { return false; }
    }
    /// <summary>
    /// 指纹比对类检查：桌面每帧（零回归）；手机隔帧（约 30Hz）。
    ///
    /// ★ v0.2.844（用户 2026-11-21「6 人时可以再降一档」）：**6 只 Boss 同场**时再收紧一档 ——
    ///   手机从「隔 1 帧」变成「每隔 2 帧」（约 20Hz），预算从 6ms 收到 4ms；
    ///   桌面维持每帧（桌面上 6 只也不会掉帧，而且少做一次重算反而可能让意图更新不及时）。
    ///   1～5 人**完全不变**。
    /// </summary>
    private static bool AllowFingerprintChecks(double elapsedMs)
    {
        try
        {
            if (IsPhoneLike())
            {
                bool six = SixBossFight();
                if (elapsedMs > (six ? 4.0 : 6.0)) return false;   // 本帧已花超 ⇒ 顺延下一帧
                _fpFrame++;
                return (_fpFrame % (six ? 3 : 2)) == 0;            // 手机：隔帧；6 只时每隔 2 帧
            }

            // ★ v0.2.1716（玩家反馈：**4 人联机只有 10~30 帧、出牌也卡**，电脑端同样）：
            //   桌面以前这里是「每帧都做」——而这一整块是帧回调里最贵的部分：
            //   5 条「指纹」每条都要**遍历所有受害者**（玩家 + 宠物）各算一遍预演伤害/意图，
            //   人一多、受害者就成倍增加 ⇒ 同样的帧预算下人越多越卡。
            //   现在两个闸门（桌面）：
            //     ① 本帧**已经花超 8ms** ⇒ 这一块顺延下一帧（不要再往慢帧上压活）；
            //     ② **≥3 人**时按隔帧跑（约 30Hz）——意图是数字，30Hz 与 60Hz 肉眼没有差别。
            //   1~2 人完全不变（原来的每帧行为）。
            if (elapsedMs > 8.0) return false;
            if (!ManyPlayersFight()) return true;
            _fpFrame++;
            return (_fpFrame % 2) == 0;
        }
        catch { return true; }
    }

    /// <summary>这一场是不是「≥3 人」（人多时把指纹类检查降到隔帧）。缓存一次，换场时重置。</summary>
    private static int _manyPlayersCacheFrame = -1;
    private static bool _manyPlayersCache;

    private static bool ManyPlayersFight()
    {
        try
        {
            int frame = (int)Engine.GetFramesDrawn();
            if (frame == _manyPlayersCacheFrame) return _manyPlayersCache;
            _manyPlayersCacheFrame = frame;
            _manyPlayersCache = Core.BossLineups.PlayersPerFight() >= 3;
            return _manyPlayersCache;
        }
        catch { return false; }
    }

    /// <summary>这一场是不是「6 只 Boss 同场」（6 人联机）。缓存一次，换场时由 `BossUiSession` 里的重置清掉。</summary>
    private static int _sixBossCacheFrame = -1;
    private static bool _sixBossCache;

    private static bool SixBossFight()
    {
        try
        {
            int frame = (int)Engine.GetFramesDrawn();
            if (frame == _sixBossCacheFrame) return _sixBossCache;
            _sixBossCacheFrame = frame;
            _sixBossCache = Core.BossLineups.PlayersPerFight() >= 6;
            return _sixBossCache;
        }
        catch { return false; }
    }

    internal const string SourceStar = "辉星计数器";
    internal const string SourceEnergy = "能量球";
    internal const string SourceBlade = "君王之剑";

    /// <summary>两次真正执行之间至少间隔的微秒数（多个来源叠加时的节流）。</summary>
    private const ulong MinIntervalUsec = 4000;   // ≤250Hz

    /// <summary>
    /// 状态栏图标节点对账的间隔：5Hz。
    /// 用户看到的残留图标是「多出来一个、一直挂着」而不是闪一下，200ms 收敛已经远超肉眼需求，
    /// 而每次对账只是两次反射取字段 + 一遍小 List，5Hz 的开销可以忽略。
    /// </summary>
    private const ulong PowerIconReconcileIntervalUsec = 200_000;

    private static readonly System.Collections.Generic.HashSet<string> Announced = new();
    private static ulong _lastUsec;

    /// <summary>上一帧已经跑过 Tick 的帧号（同帧多来源去重用，见 TickInner 里的注释）。</summary>
    private static int _lastFrame = -1;

    /// <summary>
    /// 「慢车道」间隔：只纠正显示、不跟手的那几件事（特殊效果说明框 / 第二只状态栏 /
    /// 君王之剑兜底扫描 / 多 Boss 站位记录）合到 4Hz 一起做。
    ///
    /// 为什么（用户反馈「boss 战仍然卡」）：这些活原本挤在**每帧**的同一个
    /// <see cref="Tick"/> 里，其中
    ///   · <c>EnsureSpecialUiForAll</c> 每帧 <c>Place</c> + <c>IsVisibleInTree</c>；
    ///   · <c>BossSovereignBlade.MirrorAllInScene</c> 每 120ms **递归扫整个场景树**；
    ///   · <c>BossExtraStatusRow.Update</c> 自己 5Hz 却仍被每帧调用；
    ///   · 原版 <c>AllBosses</c> 在同一帧里被调用 **5 次**、每次都新建一个 List。
    /// 现在：每帧只跑「跟手」的部分（手牌栏跟随、剑的镜像、奥斯提/随从朝向纠正），
    /// 其余进 4Hz 慢车道；<c>AllBosses</c> 每帧只算一次。
    /// </summary>
    private const ulong SlowIntervalUsec = 250_000;    // 4Hz 足够，用户看不到差别
    /// <summary>6 只 Boss 同场时的慢车道间隔（≈3.3Hz，用户 2026-11-21 同意再降一档）。</summary>
    private const ulong SlowIntervalUsec6 = 300_000;
    private static ulong _lastSlowUsec;

    // 集中变化监控：充能球激发的伤害（以及守势格挡）随集中变化，用户要求「每当获得集中就刷新意图」。
    // ⚠ 多 Boss 同场时**每只各记一份**（以前只有一个 `_focusBoss/_lastFocus`，队友 Boss 拿到集中时
    //   意图不会重算 —— 那正是「激发伤害跟着集中走」这条要求漏掉的那一半）。
    private static readonly System.Collections.Generic.Dictionary<CharBossMonster, int> LastFocus = new();

    /// <summary>战斗结束：把「每只 Boss 的集中基线」清掉（否则整局跑下来会一直攒旧实例）。</summary>
    internal static void ResetForNewFight()
    {
        try
        {
            LastFocus.Clear();
            Announced.Clear();
            try { BombBlink.Reset(); } catch { /* 忽略 */ }
            LastPotionVersion.Clear();
            LastStunned.Clear();
            _lastUsec = 0;
            _lastSlowUsec = 0;
            _perfWindowUsec = 0;
            _fpsMin = int.MaxValue;
            // 状态栏图标对账的登记表（生物节点每场都是新的）
            try { PowerIconNodeReconcile.Reset(); } catch { /* 忽略 */ }
            // ★ v0.2.1257：华丽猎「连续反弹」的玩家输入闸门必须在新战斗里是**开着**的
            //   （否则上一场那条链的残留会把玩家永久闸在「点不出牌」）。
            try { Core.SlyMultiHitGate.Reset(); } catch { /* 忽略 */ }
        }
        catch { /* 忽略 */ }
    }

    private static int _tickCalls;
    private static double _tickSumMs;
    private static double _tickMaxMs;

    /// <summary>
    /// 进战斗房后要重建面板的 Boss（v0.2.805：**每帧只重建 1 只**，避免那一帧 131ms 的一顿）。
    /// </summary>
    private static readonly System.Collections.Generic.List<CharBossMonster> _rebuildQueue = new();

    public static void Tick(string source)
    {
        // ★ v0.2.966（用户 2026-11-26：「你试试加诊断补丁」）：
        //   观者局在骑士精英战里卡死两次（Windows 记 AppHangB1），卡死时**主线程日志全停**，
        //   所以需要一个后台线程在「主线程不说话」时把现场落盘。这里只是每帧写一个 long（零分配），
        //   后台线程自己判断停摆（Core/StallWatchdog.cs）。
        try { Core.StallWatchdog.Beat(); } catch { /* 忽略 */ }
        // ★★★ v0.2.1257：华丽猎「连续反弹」的多段自动出牌 —— 那条 await 链跑完就开闸门
        //   （判据是 `Task.IsCompleted`，不是计时器；见 `Core/SlyMultiHitGate`）。
        try { Core.SlyMultiHitGate.Tick(); } catch { /* 纯闸门 */ }
        // ★ v0.2.1148：塔罗牌文案自检（只在战斗里跑一次，见 Core/LocOverrides.SelfTestOnce）。
        //   用原版自己的格式化链把 24 张牌的描述各算一遍并写进日志 ⇒ 「文案到底对不对」不用再靠截图猜。
        try { Core.LocOverrides.SelfTestOnce(() => MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true); }
        catch { /* 纯诊断 */ }
        // 同一件事的兜底：万一某次 `LocManager` 是在我们 PatchAll **之前**就把表建好了
        // （那时 `SetLanguageInternal` 的后缀还没挂上），这里补一次（幂等，只读一个 static bool）。
        try { CharacterBosses.Patches.LocTableOverrideLazy.EnsureApplied(); } catch { /* 忽略 */ }
        // ★ v0.2.968（用户 2026-11-26：「如果没什么影响，做吧」）：
        //   帧回调的**步骤路标**。每进入一个子步骤只写两个静态字段（零分配、零 IO），
        //   主线程真的卡死时后台看门狗会把「最后进入的步骤」写进停摆报告 ——
        //   于是能一眼分开「卡在我们某个子步骤」还是「我们这帧早就跑完了、卡在帧回调之外」。
        try { Core.TickSteps.Enter("Tick 开始"); } catch { /* 忽略 */ }
        var swTick = System.Diagnostics.Stopwatch.StartNew();
        // ★ v0.2.805：日志现在是缓冲写的（手机省电）⇒ 每帧顺手把到期的缓冲刷下去，
        //   免得「最后几行」一直躺在内存里（战斗结束时尤其明显）。
        try { Core.TickSteps.Enter("日志缓冲刷盘"); } catch { /* 忽略 */ }
        try { Patches.SafeLogPatch.FlushIfDue(); } catch { /* 忽略 */ }
        // ★ v0.2.1234：主界面音乐（「使用 1 代 boss 音乐」时换成崩坠 MenuMusic）。
        //   主切点其实是 `NMainMenu._Ready` + 0.5s 的 SceneTreeTimer 轮询（见 Core/MenuBgm.cs）；
        //   这里这一行只是「战斗内也顺手看一眼」——不在主界面时它只做几次属性读，
        //   顺手保证「万一主界面曲被拖进了战斗/地图」能当场停掉。
        try { Core.MenuBgm.Tick("帧驱动"); } catch { /* 音乐出问题绝不影响游戏 */ }
        // 进新战斗房（斗蛐蛐连打第二场）时，把上一场留下的面板/层/翻侧计数全拆掉。
        try { Core.TickSteps.Enter("UI 会话自检"); } catch { /* 忽略 */ }
        CharacterBosses.UI.BossUiSession.EnsureFresh();
        // ★ v0.2.972（用户 2026-11-27：「统帅模式进 Boss 战，一切换操控的玩家，所有 Boss 的意图都会消失」）：
        //   切视角的模组改的是 `LocalContext.NetId`，并且会把战斗 UI 重新绑定一遍 ⇒ 我们挂在
        //   `%PlayContainer` 下的面板与意图行会跟着旧父节点丢掉。这里每帧比一次 NetId，
        //   变了就收掉旧面板并请求重建（帧驱动按「每帧 1 只」重新挂回来）。
        try { CharacterBosses.UI.BossUiSession.EnsurePerspective(); } catch { /* 忽略 */ }
        // ★ v0.2.1099（用户 2026-12-05：「和 SilentFX 刃雨毒潮 有一点兼容问题，打出子弹时间后
        //   boss 的意图会消失」）：对方的「子弹时间」把 `NCombatUi.PlayContainer` 的 `Modulate.a`
        //   推到 0（整层淡出，持续到本回合结束），而 `IsVisibleInTree()` 不看 alpha ⇒ 我们挂在
        //   PlayContainer 下面的手牌栏 / 卡面意图 / 牌堆按钮整回合都看不见。
        //   这里每帧比一次「想要的父节点」（`BossHudLayer.Resolve` 已把淡出算成不可用），
        //   淡出时临时搬去 CombatUi 根节点，特效结束自动搬回。零重建、只搬节点。
        try { Core.TickSteps.Enter("手牌栏父节点自检"); } catch { /* 忽略 */ }
        try { CharacterBosses.UI.BossHandUi.EnsureParentFresh(); } catch { /* 忽略 */ }
        // 同一件事的牌堆按钮版（华丽猎那两个「抽牌堆 / 弃牌堆」按钮，用户 2026-12-05 要求一起修）
        try { CharacterBosses.UI.BossPileButtons.EnsureParentFresh(); } catch { /* 忽略 */ }
        // ★ v0.2.1110：斗兽场（mvm）的兼容补丁要抢在它自己 PatchAll 之前 —— 它可能比我们晚加载，
        //   所以这里在前 900 帧里反复试一次（内部幂等、装上或判定不可能后就停）。
        try { CharacterBosses.Patches.ColosseumLegacyLookupCompat.TickRetry(); } catch { /* 忽略 */ }
        // ★ v0.2.1189（用户 2026-12-09：「关掉斗兽场自己给双方的增强或削弱（包括水银沙漏）」）：
        //   它的「支援遗物」入口是私有方法，只能等它程序集加载出来再挂（和我们谁先初始化不确定）
        //   ⇒ 同一条重试链（内部前 900 次才真扫类型，装上/判死后立刻早退）。
        try { CharacterBosses.Patches.ColosseumNoForcedBuffs.TickRetry(); } catch { /* 忽略 */ }
        // 场景树导出器（按 F9 导出，幂等挂载；用户 2026-11-11 要「能看各种节点」）
        try { Core.TickSteps.Enter("场景树/日志导出器挂载"); } catch { /* 忽略 */ }
        try { Core.SceneTreeDumper.Ensure(); } catch { /* 忽略 */ }
        // 最近日志导出器（按 F8，幂等挂载；v0.2.900 玩家报 bug 用：不用再发整份 mod_log）
        try { Core.RecentLogDumper.Ensure(); } catch { /* 忽略 */ }
        // ★ v0.2.905（用户 2026-11-23：「她还是没有免疫斋戒给自己上的能量降低」）：
        //   观者那几套运行期补丁**必须等观者模组的程序集加载好**才装得上，而
        //   `BuildInfo.LogOnce` 只在启动时跑一次 —— 那时观者 mod 可能还没加载
        //   ⇒ `TryInstall` 直接 return，之后**再也没有人调它**（`_tried` 也一直是 false）。
        //   现在每帧都试一次（内部 `_tried` 命中后就是一次 bool 判断，零开销）。
        try { Core.TickSteps.Enter("观者运行期补丁"); } catch { /* 忽略 */ }
        try { Core.WatcherRuntimePatches.TryInstall(); } catch { /* 忽略 */ }
        // ★ v0.2.982（用户 2026-11-27：「观者mod有bug，打勤学精进会卡住」）：
        //   给观者模组的「勤学精进（Lesson Learned）」挂安全补丁 —— 空目标兜底 + 出牌内部异常不拖死
        //   动作队列 + 超时 8 秒放行。它内部 5 秒限流重试（观者模组可能比我们晚加载 / 两个版本都试）。
        try { Core.TickSteps.Enter("勤学精进出牌安全补丁"); } catch { /* 忽略 */ }
        // v0.2.983：EnsureHooked 会挂到 SceneTree.process_frame（主菜单也开始装），这里只是兜一次
        try { Core.WatcherLessonLearnedSafePatch.EnsureHooked(); } catch { /* 忽略 */ }
        try { Core.WatcherLessonLearnedSafePatch.TryInstall(); } catch { /* 忽略 */ }
        // ★ v0.2.996（用户 2026-11-28：「以手拒之的格挡返还让被上 debuff 的 Boss 也起甲」）
        try { Core.WatcherBlockReturnFix.EnsureHooked(); } catch { /* 忽略 */ }
        try { Core.WatcherBlockReturnFix.TryInstall(); } catch { /* 忽略 */ }
        // ★ v0.2.936：神格特效的兜底清理（生物死了 / 离场时把眼睛与紫雾收掉）
        try { Core.TickSteps.Enter("神格特效清理"); } catch { /* 忽略 */ }
        try { Core.WatcherDivinityVfx.StopIfDead(); } catch { /* 忽略 */ }
        // ★ v0.2.927：收藏家（崩坠）兼容的安装也放慢车道重试（它自己 2 秒限流、没装崩坠就不锁死）
        try { Core.TickSteps.Enter("收藏家兼容安装"); } catch { /* 忽略 */ }
        try { Core.DownfallCollectibleCompat.TryInstall(); } catch { /* 忽略 */ }
        // ★ v0.2.918（用户 2026-11-23 第二次：「A 版还是 2 张」奇迹）：
        //   至纯之水的奇迹有两个来源，模组那次是**异步**的、可能在我们注入之后才落手；
        //   而玩家第 1 回合就能看到她的手牌 ⇒ 在她的第 1 回合期间每帧兜底修剪一次
        //   （没有观者 Boss / 不是第 1 回合时只是一次空判断）。
        try { Core.TickSteps.Enter("奇迹去重修剪"); } catch { /* 忽略 */ }
        try { Core.WatcherRuntimePatches.TrimDuplicateMiraclesTick(); } catch { /* 忽略 */ }
        try { Core.TickSteps.Enter("TickInner"); } catch { /* 忽略 */ }
        try { TickInner(source); }
        finally
        {
            // 诊断：每 120 帧打一次（avg/max 用来看偶发尖峰）
            try
            {
                double ms = swTick.Elapsed.TotalMilliseconds;
                _tickCalls++;
                _tickSumMs += ms;
                if (ms > _tickMaxMs) _tickMaxMs = ms;
                // v0.2.835：慢帧（≥10ms）立刻打一行分段拆解 —— 只打前 40 行，正常帧零开销
                try { LogSlowFrameBreakdown(ms); } catch { /* 忽略 */ }
                if (_tickCalls % 120 == 0)
                {
                    // ★ v0.2.805：手机上一律不打（这一项实测占整份日志的 29%，203,646 行里 59,064 行），
                    //   但真卡了（单帧 > 20ms）仍然留一行证据。
                    double avgMs = _tickSumMs / 120;
                    Core.LogLoudness.DiagStall(_tickMaxMs, 20.0,
                        $"[CharBoss] 帧回调耗时(每120帧): avg={avgMs:0.000}ms max={_tickMaxMs:0.000}ms");
                    _tickSumMs = 0; _tickMaxMs = 0;
                }
            }
            catch { /* 忽略 */ }
            // ★ v0.2.968：走到这里说明这一帧我们**全部跑完了** ——
            //   卡死报告里若显示「Tick 结束（N ms 前）」，就说明卡点不在我们的帧回调里。
            try { Core.TickSteps.Enter("Tick 结束"); } catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// **面板失踪自愈**（v0.2.972，1Hz）：某只活着的 Boss 的手牌面板不在场景树里 ⇒ 请求重建。
    ///
    /// 为什么需要：切视角的模组会把战斗 UI 重新绑定/替换一遍，我们挂在 `%PlayContainer` 下的面板
    /// 会连同旧父节点一起丢掉（用户 2026-11-27：「统帅模式切操控的玩家后所有 Boss 意图消失」）。
    /// `EnsurePerspective` 只在 `LocalContext.NetId` 变化时触发；这一条不挑机制，任何原因导致面板掉了都能自愈。
    /// </summary>
    private static void EnsurePanelsAttached(List<Monsters.CharBossMonster>? bosses, long nowUsec)
    {
        if (bosses == null || bosses.Count == 0) return;
        if (nowUsec - _lastPanelWatchdogUsec < 1_000_000L) return;
        _lastPanelWatchdogUsec = nowUsec;

        try
        {
            var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (state == null) return;

            foreach (var each in bosses)
            {
                if (each == null) continue;
                var creature = each.Creature;
                if (creature == null) continue;
                bool alive = false;
                try { alive = creature.IsAlive && !creature.IsDead; } catch { alive = false; }
                if (!alive) continue;

                var panel = CharacterBosses.UI.BossHandUi.PanelFor(each);
                bool attached = false;
                try { attached = panel != null && GodotObject.IsInstanceValid(panel) && panel.IsInsideTree(); }
                catch { attached = false; }
                if (attached) continue;

                if (_panelWatchdogLogs++ < 12)
                {
                    Logger.Log($"[CharBoss] 面板失踪自愈：{each.SafeEntryName()} 的手牌面板不在场景树里" +
                               "（切视角/战斗 UI 被重新绑定）⇒ 请求重建");
                }
                // 顺便按「当前的本机玩家」重算它缓存的意图数值（单体攻击"对本地显示 0"那条规则依赖它）
                try { each.RefreshPlannedIntents(); } catch { /* 忽略 */ }
                CharacterBosses.UI.BossUiSession.RequestRebuild("面板失踪自愈");
                return;
            }
        }
        catch { /* 忽略 */ }
    }

    private static long _lastPanelWatchdogUsec;
    private static int _panelWatchdogLogs;

    // ── 出牌队列卡死看门狗（诊断用，1Hz） ──────────────────────

    private static long _lastLeftoverUsec;

    /// <summary>
    /// 1Hz：**战斗已经结束**（`CombatManager.IsInProgress == false`）却还有卡面挂在出牌队列里
    /// ⇒ 说明是「出牌链被战斗结束截断」留下的残留，直接清掉。
    ///
    /// 用户 2026-11-02 实测场景：被 Boss 打中 →「百年积木」抽牌 →「地狱狂徒」自动打出抽到的
    /// 「剑柄打击+」→ 它又抽牌 → 又触发……Boss 在链条中途被打死，剩下的卡面就一直挂在屏幕中间。
    /// </summary>
    private static long _lastEndTurnProbeUsec;
    private static int _endTurnHiddenStreak;
    private static string _lastEndTurnProbeLine = string.Empty;

    /// <summary>
    /// 1Hz：把「结束回合按钮」的全部前置条件打一行（**只在有我们的 Boss 的战斗里**、只在状态变化时打）。
    /// 用户 2026-11-04 报「事件机还是没有结束回合按钮」—— 反编译的前置条件见调用处注释。
    /// </summary>
    private static void ProbeEndTurnButton(long nowUsec)
    {
        if (nowUsec - _lastEndTurnProbeUsec < 1_000_000L) return;
        _lastEndTurnProbeUsec = nowUsec;

        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            var me = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat);

            bool inProgress = false;
            try { inProgress = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress ?? false; } catch { /* 忽略 */ }
            int extraTurnCount = 0;
            bool extraTurnHasMe = false;
            try
            {
                var list = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.PlayersTakingExtraTurn;
                if (list != null)
                {
                    extraTurnCount = list.Count;
                    if (me != null) extraTurnHasMe = list.Contains(me);
                }
            }
            catch { /* 忽略 */ }

            string mode = "?", handMode = "?", inCardPlay = "?", inSelection = "?";
            bool isCurrentScreen = false;
            try { mode = room?.Mode.ToString() ?? "null"; } catch { /* 忽略 */ }
            try
            {
                var hand = room?.Ui?.Hand;
                if (hand != null)
                {
                    handMode = hand.CurrentMode.ToString();
                    inCardPlay = hand.InCardPlay.ToString();
                    inSelection = hand.IsInCardSelection.ToString();
                }
            }
            catch { /* 忽略 */ }
            try
            {
                isCurrentScreen = room != null
                    && MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext.ActiveScreenContext.Instance.IsCurrent(room);
            }
            catch { /* 忽略 */ }

            string buttonState = "?", buttonVisible = "?";
            try
            {
                var btn = room?.Ui?.EndTurnButton;
                if (btn != null)
                {
                    buttonVisible = btn.Visible.ToString();
                    var f = btn.GetType().GetField("_state",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    buttonState = f?.GetValue(btn)?.ToString() ?? "?";
                }
            }
            catch { /* 忽略 */ }

            string meAlive = "?";
            try { meAlive = me?.Creature?.IsAlive.ToString() ?? "null"; } catch { /* 忽略 */ }

            string line = $"inProgress={inProgress} side={combat.CurrentSide} me={(me == null ? "null" : "ok")} " +
                          $"meAlive={meAlive} extraTurns={extraTurnCount}(含我={extraTurnHasMe}) " +
                          $"roomMode={mode} isCurrentScreen={isCurrentScreen} handMode={handMode} " +
                          $"inCardPlay={inCardPlay} inSelection={inSelection} " +
                          $"btnState={buttonState} btnVisible={buttonVisible}";
            // ★ v0.2.354（用户 2026-11-04）：**保险** —— 前置条件全满足、可按钮仍然是 `Hidden` 时，
            //   说明它是被谁藏了之后没人再打开（`RefreshEnabled()` 只会在 `Enabled` 状态上做减法）。
            //   连续 2 次探针（约 2 秒）都这样，就用反射调它自己的 `SetState(State.Enabled)` 把按钮打开。
            //   只在我们 Boss 的战斗里、且玩家还没点过「结束回合」（`AllPlayersReadyToEndTurn() == false`）时才动手。
            try
            {
                if (buttonState == "Hidden" && inProgress
                    && combat.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player
                    && me != null && me.Creature != null && me.Creature.IsAlive
                    && extraTurnCount == 0 && !extraTurnHasMe
                    && mode == "ActiveCombat" && inSelection != "True" && inCardPlay != "True")
                {
                    bool readyToEnd = false;
                    try
                    {
                        readyToEnd = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?
                            .AllPlayersReadyToEndTurn() ?? false;
                    }
                    catch { readyToEnd = false; }

                    // ★ v0.2.700（用户 2026-11-16：「观者出冥想的下个玩家回合开始时，玩家的回合结束按钮会消失」）：
                    //   冥想（`Meditate.OnPlay`）最后会替出牌者 `PlayerCmd.EndTurn` —— 对我们的影子玩家来说
                    //   那是「她这一手还没打完就被人结束回合」⇒ 原版那个「已结束回合」的标记会残留，
                    //   于是 `AllPlayersReadyToEndTurn()` 在我们这边看着像「已经结束」，
                    //   下面那个保险就被 `!readyToEnd` 挡掉、按钮一直 Hidden。
                    //   现在**再问一次「本机玩家自己是不是已经点了结束回合」**：他还没点，就照样把按钮打开。
                    //   （冥想本体那条命令已经由 `ShadowPlayerEndTurnSkipPatch` 吞掉，这里是第二道保险。）
                    bool meReady = false;
                    try
                    {
                        var mgr = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
                        meReady = mgr != null && mgr.IsPlayerReadyToEndTurn(me);
                    }
                    catch { meReady = false; }

                    if (!readyToEnd || !meReady)
                    {
                        if (++_endTurnHiddenStreak >= 2)
                        {
                            _endTurnHiddenStreak = 0;
                            var btn = room?.Ui?.EndTurnButton;
                            if (btn != null)
                            {
                                var setState = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton)
                                    .GetMethod("SetState",
                                        System.Reflection.BindingFlags.Instance
                                        | System.Reflection.BindingFlags.NonPublic);
                                var stateType = typeof(MegaCrit.Sts2.Core.Nodes.Combat.NEndTurnButton)
                                    .GetNestedType("State", System.Reflection.BindingFlags.NonPublic);
                                if (setState != null && stateType != null)
                                {
                                    var enabled = Enum.Parse(stateType, "Enabled");
                                    setState.Invoke(btn, new[] { enabled });
                                    _lastEndTurnProbeLine = string.Empty;     // 让下一行探针把新状态打出来
                                    Logger.Log("[CharBoss] 结束回合按钮保险：条件全部满足但按钮仍是 Hidden ⇒ 已强制打开（Enabled）");
                                }
                            }
                        }
                    }
                    else _endTurnHiddenStreak = 0;
                }
                else _endTurnHiddenStreak = 0;
            }
            catch (Exception e) { Logger.Log("[CharBoss] 结束回合按钮保险失败: " + e.Message); }
            if (line == _lastEndTurnProbeLine) return;      // 状态没变就不刷屏
            _lastEndTurnProbeLine = line;
            // ★ v0.2.805：手机上不打（这一项实测 6,036 行；真出「没有结束回合按钮」时看 PC 端日志即可）
            CharacterBosses.Core.LogLoudness.Diag("[CharBoss] 结束回合按钮探针：" + line);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 结束回合按钮探针失败: " + e.Message);
        }
    }
    // ── 「回合卡住」看门狗（v0.2.872，**纯日志、不改任何状态**） ─────────────

    private static long _lastStallProbeUsec;
    private static string _lastStallFingerprint = string.Empty;
    private static long _stallSinceUsec;
    private static long _lastStallReportUsec;
    private static int _stallReports;

    /// <summary>
    /// 1Hz：**战斗还在进行、玩家也不需要做任何操作**（不是玩家侧，或者玩家已经点了结束回合），
    /// 却连续 12 秒状态一点没变 ⇒ 打一行「卡住」诊断。
    ///
    /// 加这个的原因（v0.2.872，玩家在 Steam 评论区反馈：「多人模式的毒杀死对面其中一个会导致回合无法结束」）：
    /// 那位玩家拿不出日志，而「回合结束不了」在这个 mod 里有好几种可能来源（她这一手没走完 /
    /// 原版某条命令等不到回应 / 联机不同步）。有了这一行，**下一份日志**就能直接看到：
    ///   · 卡住时是哪一侧、玩家是不是已经点了结束回合；
    ///   · `StageMarker` —— 她这一手停在**哪一步**（出牌入口 / 药水 / 某一张牌 / 回合收尾）；
    ///   · 场上每只 Boss 的存活、血量、计划状态，以及每个玩家的血量（=有没有任何推进）。
    ///
    /// ⚠ 只记日志，**绝不自动恢复**：在联机里替玩家强推回合会直接制造不同步，
    ///   宁可留着这一行让人来看。
    /// </summary>
    private static void ProbeTurnStall(long nowUsec)
    {
        if (nowUsec - _lastStallProbeUsec < 1_000_000L) return;
        _lastStallProbeUsec = nowUsec;

        try
        {
            var mgr = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            if (mgr == null) return;
            bool inProgress;
            try { inProgress = mgr.IsInProgress; } catch { return; }
            if (!inProgress) { _lastStallFingerprint = string.Empty; _stallSinceUsec = 0; return; }

            var combat = mgr.DebugOnlyGetState();
            if (combat == null) return;

            // 只在「场上有我们的 Boss」的战斗里工作
            var bossBits = new System.Text.StringBuilder();
            bool hasOurs = false;
            try
            {
                foreach (var creature in combat.Enemies)
                {
                    if (creature?.Monster is not Monsters.CharBossMonster boss) continue;
                    hasOurs = true;
                    bool alive = false;
                    int hp = -1;
                    try { alive = creature.IsAlive; hp = creature.CurrentHp; } catch { /* 忽略 */ }
                    bossBits.Append('[').Append(boss.SafeEntryName())
                           .Append(alive ? " 活" : " 死").Append(" hp=").Append(hp)
                           .Append(" planReady=").Append(boss.PlanReady)
                           .Append(" plan=").Append(boss.Plan?.Count ?? 0)
                           .Append(" turn=").Append(boss.TurnNumber)
                           .Append("] ");
                }
            }
            catch { if (!hasOurs) return; }
            if (!hasOurs) { _lastStallFingerprint = string.Empty; _stallSinceUsec = 0; return; }

            var side = combat.CurrentSide;
            bool ready = false;
            try { ready = mgr.AllPlayersReadyToEndTurn(); } catch { ready = false; }

            // 玩家侧、且玩家还能动手 ⇒ 那是他在思考，不算卡住
            bool playerThinking = side == MegaCrit.Sts2.Core.Combat.CombatSide.Player && !ready;

            // 指纹：任何推进（换侧、掉血、换阶段、计划变化、玩家点结束回合）都会让它变
            var fp = new System.Text.StringBuilder();
            fp.Append(side).Append('|').Append(ready).Append('|')
              .Append(Monsters.CharBossMonster.StageMarker).Append('|').Append(bossBits);
            try
            {
                foreach (var creature in combat.Creatures)
                {
                    if (creature == null) continue;
                    var monster = creature.Monster;
                    if (monster is Monsters.CharBossMonster) continue;      // Boss 已经记在上面
                    int hp = -1;
                    try { hp = creature.CurrentHp; } catch { /* 忽略 */ }
                    fp.Append(monster?.Id.Entry ?? creature.Name).Append('=').Append(hp).Append(' ');
                }
            }
            catch { /* 忽略 */ }

            string fingerprint = fp.ToString();
            if (fingerprint != _lastStallFingerprint)
            {
                _lastStallFingerprint = fingerprint;
                _stallSinceUsec = nowUsec;
                _stallReports = 0;
                return;
            }
            if (playerThinking) { _stallSinceUsec = nowUsec; return; }

            long stuckMs = (nowUsec - _stallSinceUsec) / 1000;
            if (stuckMs < 12_000) return;
            if (_stallReports >= 15) return;
            if (nowUsec - _lastStallReportUsec < 6_000_000L) return;
            _lastStallReportUsec = nowUsec;
            _stallReports++;

            string buttonState = "?";
            try
            {
                var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
                var btn = room?.Ui?.EndTurnButton;
                if (btn != null)
                {
                    var f = btn.GetType().GetField("_state",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    buttonState = $"{f?.GetValue(btn)}(visible={btn.Visible})";
                }
            }
            catch { /* 忽略 */ }

            // ★ v0.2.968：再补两样「卡住时最想知道」的东西 ——
            //   ① 帧回调最后走到哪一步（我们自己拆的路标）；
            //   ② 房间里的卡面概况（总数 / 我方 / Model 已清 / 可疑的那几张在哪个容器）。
            string tickStep = "?";
            try { tickStep = Core.TickSteps.Describe(); } catch { /* 忽略 */ }
            string roomCards = "?";
            try { roomCards = CharacterBosses.Patches.StrayBossCardQueuePatch.RoomCardSummary(); } catch { /* 忽略 */ }

            CharacterBosses.Core.LogLoudness.Diag(
                $"[CharBoss] ⚠ 战斗 {stuckMs / 1000} 秒没有任何推进（不是卡在玩家操作上）：" +
                $"side={side} 玩家已点结束回合={ready} 结束回合按钮={buttonState} " +
                $"她这一手停在「{Monsters.CharBossMonster.StageMarker}」 " +
                $"场上 Boss：{bossBits.ToString().Trim()} " +
                $"｜帧回调最后一步：{tickStep} ｜{roomCards} " +
                "（这一行只用于定位，不改任何状态；请把它连同上下 20 行日志一起反馈）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合卡住看门狗失败（忽略）: " + e.Message);
        }
    }

    private static void SweepLeftoverCardsAfterCombat(long nowUsec)
    {
        if (nowUsec - _lastLeftoverUsec < 1_000_000L) return;
        _lastLeftoverUsec = nowUsec;

        bool inProgress;
        try { inProgress = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress ?? false; }
        catch { return; }                       // 判断不了不动手
        if (inProgress) return;                 // 战斗还在进行：玩家的牌面还在用，绝不能清

        try { StrayBossCardQueuePatch.ReapLeftoversAfterCombat(); } catch { /* 忽略 */ }
    }

    private static readonly System.Collections.Generic.Dictionary<MegaCrit.Sts2.Core.Nodes.Cards.NCard, long> _queueSeen = new();
    private static long _lastWatchUsec;

    /// <summary>
    /// 1Hz 扫一遍 `NCardPlayQueue`：**我们自己的 Boss 打出的牌**滞留超过 3 秒就打一行（每张只报一次）。
    /// 只读、不改任何东西 —— 目的是下次「卡死」时能从日志看出是哪张牌、卡在哪。
    ///
    /// ★ v0.2.292（用户 2026-11-02 从表里看到两条 diag：「出牌队列滞留：SURVIVOR（拥有者 WBZ）」
    ///   与「FUSED_GU_ZHEN_REN_CARD_SHI_BAI_GU…（拥有者 古月方源）」）：
    ///   两条的**拥有者都是真人玩家**，不是我们的 Boss ⇒ 不是本模组的 bug，也根本不是卡死：
    ///     · 生存者 `Survivor.OnPlay` 是 `GainBlock(8)` 之后 `CardSelectCmd.FromHandForDiscard(…, 1)`
    ///       —— **等玩家自己挑一张牌弃掉**，选牌面板开着的时候那张牌的卡面本来就一直挂在出牌队列上，
    ///       玩家想 5 秒就挂 5 秒；
    ///     · 蛊真人那张 `FUSED_…` 是别的模组的融合牌（同类：长演出 / 要选择 / 网络延迟）。
    ///   以前这条看门狗扫的是**整个队列**（谁的牌都报）⇒ 只要玩家手快或者多想一会儿就会被我们记一条 ⚠，
    ///   还会被数据收集收走传进表里。
    ///   现在只看**我们 Boss 的牌**（判据与 <see cref="StrayBossCardQueuePatch.IsOurBossCard"/> 同一个：
    ///   `card.Model.Owner.Creature.Monster is CharBossMonster`）—— 她的牌走 `CardCmd.AutoPlay`、
    ///   选择器由我们自动回答，队列本该秒清，滞留 3 秒才是真线索。
    /// </summary>
    private static void WatchPlayQueue(long nowUsec)
    {
        // ★ v0.2.271（用户 2026-10-31）：看门狗**只在我们的 Boss 战里**跑。
        //   以前是全局扫 NCardPlayQueue ⇒ 玩家在别的模组的幕里（第四幕的 `SUKUNA-SUKUNA_GAU…`、
        //   别的模组角色的 `TOJI-QUICKSTEP（拥有者 伏黑甚尔）`）出牌一慢，我们就报一行 ⚠，
        //   而 ⚠ 会被数据收集收走 ⇒ 别人的幕/遭遇混进我们的表格。与本模组无关的战斗一律不看。
        try
        {
            if (!CharacterBosses.Core.BossShadowPets.BossFightActive(
                    MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()))
            {
                _queueSeen.Clear();
                return;
            }
        }
        catch { /* 判断失败就当不在我们的战斗里 */ _queueSeen.Clear(); return; }

        if (nowUsec - _lastWatchUsec < 1_000_000L) return;
        _lastWatchUsec = nowUsec;

        var queue = MegaCrit.Sts2.Core.Nodes.Combat.NCardPlayQueue.Instance;
        if (queue == null || !GodotObject.IsInstanceValid(queue)) { _queueSeen.Clear(); return; }

        var alive = new System.Collections.Generic.HashSet<MegaCrit.Sts2.Core.Nodes.Cards.NCard>();
        foreach (var child in queue.GetChildren())
        {
            if (child is not MegaCrit.Sts2.Core.Nodes.Cards.NCard card) continue;
            if (!Godot.GodotObject.IsInstanceValid(card)) continue;
            // ★ v0.2.292：**只盯我们 Boss 的牌**。真人玩家的牌会合法地挂在队列里（选牌 / 网络 / 长演出）。
            if (!StrayBossCardQueuePatch.IsOurBossCard(card)) continue;
            alive.Add(card);
            if (!_queueSeen.ContainsKey(card)) { _queueSeen[card] = nowUsec; continue; }

            long age = nowUsec - _queueSeen[card];
            if (age < 3_000_000L) continue;                                  // 3 秒内属正常出牌
            string entry = "?", owner = "?", ages = $"{(age / 1_000_000.0):0.0}s";
            try { entry = card.Model?.Id.Entry ?? "?"; } catch { }
            try { owner = card.Model?.Owner?.Creature?.Name ?? "?"; } catch { }
            // ★ 2026-11-10（用户）：「也不要因为这张牌卡了很久就把它当 bug」——
            //   「抉择，抉择」是在等**真人玩家**选牌（玩家可能想很久），和上面那条「玩家自己在选牌」
            //   同一性质 ⇒ **不报**（否则日志里每 3 秒一条 ⚠，还会被数据收集当成线索）。
            if (string.Equals(entry, "DECISIONS_DECISIONS", StringComparison.Ordinal))
            {
                _queueSeen[card] = nowUsec;
                continue;
            }
            Logger.Log($"[CharBoss] ⚠ 出牌队列滞留：{entry}（拥有者 {owner}）已在队列里 {ages}" +
                       $"，队列内我们 Boss 的卡面 {alive.Count} 个 —— 若随后卡死，这一行就是线索");
            _queueSeen[card] = nowUsec;                                      // 每 3 秒最多报一次，别刷屏
        }

        // 清掉已经离开队列的记录
        if (_queueSeen.Count > alive.Count)
        {
            var gone = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Nodes.Cards.NCard>();
            foreach (var kv in _queueSeen) if (!alive.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var g in gone) _queueSeen.Remove(g);
        }
    }

    // ── 慢帧分段计时（v0.2.835，手机性能） ────────────────────────────────
    //   背景：手机日志里每 120 帧（≈2 秒）一行的 `帧回调耗时` 一直是 avg≈0.5ms / **max≈20~40ms**，
    //   偶尔 70~130ms。originally 怀疑是「主线程写日志」，v0.2.830 把落盘搬到后台线程后
    //   **尖峰一条没少**（本机手机 20:16 之后的中位数还是 31ms）⇒ 假设被证伪，得靠分段计时定位。
    //   只在「单帧 ≥10ms」时打一行拆解，正常帧一分钱都不花（只是 8 次 Time.GetTicksUsec + 加法）。
    private static readonly double[] _segMs = new double[25];
    private static readonly string[] SegNames =
    {
        "前置", "面板", "逐帧", "指纹", "巴什", "显示", "慢车道", "收尾",
        "手牌栏", "炸弹", "滚石", "剑", "随从", "奥斯提-视觉", "奥斯提-站位", "血条",
        "场景剑扫", "多Boss缩放",
        "指纹-焦点", "指纹-抽牌", "指纹-换手", "指纹-能力", "指纹-面板", "指纹-受害者",
        "立绘朝向"
    };
    private static long _segMark;
    private static int _segLogs;

    /// <summary>
    /// ★ v0.2.1788（手机玩家 2026-12-31「卡成PPT」）：4Hz 慢车道内部的**子段计时**。
    /// 那份日志里每一帧慢帧拆解都是 `慢车道 ≈330ms`（`avg=122.778ms max=1688.074ms`），
    /// 但「慢车道」这一整段里塞了十来件事（薄荷/随机预测/收卡面/形态朝向/补球主/写意图/锁均衡/说明框…）
    /// ⇒ 光知道是慢车道没用。这里给每一件事各记一个毫秒数，只有 ≥0.5ms 才出现在拆解行里（`慢-xxx 12.3`）。
    /// </summary>
    private static readonly System.Collections.Generic.List<string> _slowParts = new();
    private static long _slowMark;

    /// <summary>
    /// ★★★ v0.2.1791（手机玩家 2026-12-31「还是 PPT，而且退出战斗后依旧保持 PPT」）：
    /// 慢车道里那 8 件观者/崩坠/斗蛐蛐的「安装重试」改成 **2 秒一次**。
    ///
    /// 手机日志实证（v0.2.1790，一层「故障 1 号」带 3 只双尾鼠，场上一个仆从都没有）：
    /// <code>
    /// 慢帧拆解 372.1ms = … 慢车道343.1 … | 慢-随机预测1.1 慢-顾问词表0.8 慢-顾问宠物0.7 **慢-随从摆位339.8**
    /// </code>
    /// —— 那段 `随从摆位` 的名字是**错怪**了：`#if STS2_111` 这一整块（观者运行期补丁 / Ω 机制 /
    /// 斗蛐蛐 / 崩坠藏品 / 神格特效 / 角色类型刷新）正好夹在「顾问宠物」与「随从摆位」两个计时点之间，
    /// 而 **115 目标同时定义了 `STS2_111`**（见 csproj）⇒ 手机上这块真的在跑。
    /// 其中 `WatcherRuntimePatches.TryInstall` / `WatcherOmegaMechanics.TryInstall` 都是
    /// 「**全部** Install 都成功才 `_tried = true`」⇒ 只要有一条永远装不上（版本对不上之类），
    /// 它就每 0.25 秒把整套反射 + Harmony 尝试重跑一遍（手机上 ~345ms/次 ⇒ 4Hz 掉帧 = PPT）。
    /// 这些都是「重试到装上为止」的幂等活儿 ⇒ 2 秒一次完全够（而且装上后本来就会立刻早退）。
    /// </summary>
    private static ulong _lastWatcherRetryUsec;
    private static ulong _watcherRetryIntervalUsec = 2_000_000;      // 2 秒；实测很贵就自动退到 10 秒
    private const ulong WatcherRetrySlowIntervalUsec = 10_000_000;
    private static int _watcherBackoffLogs;

    private static void SlowStart()
    {
        try { _slowMark = (long)Time.GetTicksUsec(); } catch { _slowMark = 0; }
    }

    /// <summary>记下「上一件慢车道活儿」的耗时并重新起表。</summary>
    private static void SlowStep(string name)
    {
        try
        {
            long t = (long)Time.GetTicksUsec();
            double ms = _slowMark > 0 ? (t - _slowMark) / 1000.0 : 0.0;
            _slowMark = t;
            if (ms >= 0.5) _slowParts.Add(name + ms.ToString("0.0"));
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>切一段：把「上一段到此」的耗时累加进第 i 段。</summary>
    private static void Seg(int i)
    {
        try
        {
            long t = (long)Time.GetTicksUsec();
            if (_segMark != 0) _segMs[i] += (t - _segMark) / 1000.0;
            _segMark = t;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>慢帧（≥10ms）时把 8 段时间拆解打一行；正常帧什么都不打。</summary>
    private static void LogSlowFrameBreakdown(double totalMs)
    {
        try
        {
            if (totalMs < 10.0 || _segLogs >= 40) return;
            _segLogs++;

            var sb = new System.Text.StringBuilder();
            sb.Append("[CharBoss] 慢帧拆解 ").Append(totalMs.ToString("0.0")).Append("ms =");
            for (int i = 0; i < _segMs.Length; i++)
            {
                if (_segMs[i] < 0.05) continue;
                sb.Append(' ').Append(SegNames[i]).Append(_segMs[i].ToString("0.0"));
            }
            // ★ v0.2.1788：慢车道里逐件事的毫秒数（见 _slowParts 的注释）。
            if (_slowParts.Count > 0)
            {
                sb.Append(" | 慢-");
                sb.Append(string.Join(" 慢-", _slowParts));
            }
            Logger.Log(sb.ToString());
        }
        catch { /* 忽略 */ }
    }

    private static void TickInner(string source)
    {
        try
        {
            CharacterBosses.Core.BuildInfo.LogOnce();
#if STS2_113
            // ★ v0.2.1640（用户 2026-12-25：「没在衍生里看到它们」）：**必须在启动时就登记**。
            //   上一版只在两张牌自己的 `Pool` getter 里登记 —— 而图鉴是**先枚举池子**才知道有哪些牌
            //   ⇒ 没人摸过这两张牌 ⇒ getter 从不执行 ⇒ 池子里永远没有它们（日志里真的一条
            //   `藏品卡池：…` 都没有）。这里每帧试着调一次（内部 `_poolRegistered` 命中后就是一次 bool）。
            try { CharacterBosses.Cards.CollectiblePetArt.EnsureInTokenPool(); } catch { /* 忽略 */ }
#endif

            // 「这个来源到底有没有在跑」——每个来源只报一次，用来定位驱动源
            if (Announced.Add(source))
            {
                Logger.Log($"[CharBoss] 帧驱动源已生效: {source}");
            }

            var now = Time.GetTicksUsec();
            ulong _tickStartUsec = Time.GetTicksUsec();   // 本帧预算基准（2026-11-20）

            // 慢帧分段计时的起点（v0.2.835）
            try { System.Array.Clear(_segMs, 0, _segMs.Length); _segMark = (long)now; _slowParts.Clear(); } catch { /* 忽略 */ }

            // ①⓪⓪ 出牌队列卡死看门狗（用户 2026-10-30：「杀个小怪怎么卡死了」，日志停在死亡那一行、
            //   之后连帧回调都没有 ⇒ 主线程卡住）。我们不猜原因，只在有卡面滞留在
            //   `NCardPlayQueue` 里超过 3 秒时打一行（谁的牌、什么牌、多久），下次直接看日志定位。
            //   ⚠ 放在 `boss == null` 早退之前 —— 普通小怪战（没有我们的 Boss）也要能看见。
            try { Core.TickSteps.Enter("WatchPlayQueue 出牌队列看门狗"); } catch { /* 忽略 */ }
            try { WatchPlayQueue((long)now); } catch { /* 忽略 */ }

            // ①⓪⓪a ★ v0.2.1414（用户 2026-12-19）：「意图状态机的意图界面始终在最上层」——
            //   它的面板默认挂在 `HoverTipsContainer` 里，之后新出现的悬停提示会盖上去，所以每帧提一次。
            try { CharacterBosses.Core.IntentGraphCompat.KeepPanelOnTop(); } catch { /* 忽略 */ }

            // ①⓪⓪c ★ v0.2.853：玩家那张卡真正卡住的地方 —— `NCombatRoom/Ui/PlayContainer`
            //   （原版 `NCombatUi.AddToPlayContainer` 把打出去的卡面挂在这儿，靠「离开 play 堆」那步收走，
            //    而那一笔是替**本机玩家**的出牌准备的，不替影子玩家跑）。
            try { Core.TickSteps.Enter("SweepPlayContainer 展示区回收"); } catch { /* 忽略 */ }
            try { CharacterBosses.Patches.StrayBossCardQueuePatch.SweepPlayContainer((long)now); } catch { /* 忽略 */ }

            // ①⓪⓪b ★ v0.2.852（用户 2026-11-21 截图：「碎屑储打出的碰撞轨迹还是会卡在天上」）：
            //   `Reap` 只扫原版出牌队列，而那张大卡根本不在队列里（日志里一条「已从队列里摘掉」都没有）
            //   ⇒ 补一条**房间级**兜底：1Hz 扫 `NCombatRoom`（跳过手牌容器与出牌队列），
            //   我方卡面滞留 ≥2.5s 就隐藏并打一行带节点路径的日志。
            try { Core.TickSteps.Enter("SweepRoom 房间卡面扫描"); } catch { /* 忽略 */ }
            try { CharacterBosses.Patches.StrayBossCardQueuePatch.SweepRoom((long)now); } catch { /* 忽略 */ }

            // ①⓪c ★ v0.2.353（用户 2026-11-04：「事件机还是没有结束回合按钮」）：
            //   把「结束回合按钮该不该出现」的每一个前置条件都打出来（1Hz，只在有我们的 Boss 的战斗里）。
            //   反编译 `NEndTurnButton`：
            //     · 显示条件 = `state.CurrentSide == Player && CombatManager.Instance.IsInProgress
            //                   && PlayerCanTakeAction(localPlayer)`；
            //     · `PlayerCanTakeAction` = 自己活着 && （`PlayersTakingExtraTurn` 为空 或 含自己）；
            //     · `RefreshEnabled` 里还会因为 `NCombatRoom.Mode != ActiveCombat`、
            //       战斗房不是当前 screen context、或 `Ui.Hand.IsInCardSelection` 而**藏掉**按钮。
            //   这些值一打出来就知道是哪一条不成立。
            try { Core.TickSteps.Enter("ProbeEndTurnButton 结束回合按钮探针"); } catch { /* 忽略 */ }
            try { ProbeEndTurnButton((long)now); } catch { /* 忽略 */ }

            // ①⓪d ★ v0.2.872：「回合卡住」看门狗（纯日志）—— 见 ProbeTurnStall 的注释
            try { Core.TickSteps.Enter("ProbeTurnStall 回合卡住看门狗"); } catch { /* 忽略 */ }
            try { ProbeTurnStall((long)now); } catch { /* 忽略 */ }

            // ①⓪b ★ v0.2.295：**战斗结束后**兜一次「出牌队列残留卡面」
            //   （用户 2026-11-02：「一堆剑柄打击+ 把 boss 揍死了，卡还卡在屏幕中间」——
            //    那条自动出牌链被「战斗结束」截断，原版收卡面那一步不跑了；
            //    我们的 Reap 只收她自己打出的牌，玩家的这类残留没人清）。
            //   同样放在 `boss == null` 早退之前：战斗结束时她已经被释放了。
            try { Core.TickSteps.Enter("SweepLeftoverCardsAfterCombat 战后残留卡面"); } catch { /* 忽略 */ }
            try { SweepLeftoverCardsAfterCombat((long)now); } catch { /* 忽略 */ }

            // ⚠ **同一帧只跑一次**：这个 Tick 有 3 个驱动源（辉星计数器 / 能量球 / 君王之剑），
            //   它们各自每帧都会调进来一次 ⇒ 以前一帧最多跑 3 遍（4 只 Boss 时就是 12 份工作）。
            //   用户 2026-10-29 四人局实测 fps 掉到 2~7、单次帧回调最大 131ms。
            //   用「已渲染帧号」当闸门，无论多少个来源、每帧都只做一次。
            try
            {
                int frame = (int)Engine.GetFramesDrawn();
                if (frame == _lastFrame) return;
                _lastFrame = frame;
            }
            catch { /* 拿不到帧号就走时间闸门 */ }

            if (now - _lastUsec < MinIntervalUsec) return;
            _lastUsec = now;

            var boss = BossHandUi.CurrentBoss;
            if (boss == null) return;

            // 性能取样（只读两个数字）：把「这一秒的 fps」和「我们重建了多少次、花了多久」对齐打出来，
            // 用来回答「boss 战掉帧到底是不是本模组造成的」。
            SampleFrameStats();

            // ①⓪ 状态栏图标节点对账（用户 2026-10-29 唯一遗留：一个人身上出现两个「跟踪锁定」图标）。
            //     原版 `NPowerContainer.Add` 不去重、`Remove` 在战斗未进行时整段跳过，
            //     而且按引用只摘第一个匹配项 ⇒ 一旦多出一个节点就永久残留。
            //     这里 5Hz 对账一次，只回收「背后已经没有活 Power」和「同一份 Power 的第二个节点」，
            //     与可见性判定无关（队友身上的图标该不该显示仍由原版 IsVisible 决定）。
            // ★ v0.2.1716：人多（≥3）时对账从 5Hz 降到 2.5Hz —— 它要遍历**所有生物**（4 名玩家 + 宠物 + Boss）
            //   的 power 容器，人多时成本直接翻倍；而它只是「清理多出来的图标」，慢半拍看不出来。
            PowerIconNodeReconcile.Tick(now, ManyPlayersFight()
                ? PowerIconReconcileIntervalUsec * 2
                : PowerIconReconcileIntervalUsec);

            // ①① BGM 战后延迟还原（用户 2026-10-30：三层 Boss 战没有胜利音效）。
            //     战斗结束后我们的曲目要再放几秒（让游戏的 `Progress=7` 胜利段落在它上面播完），
            //     到点且确实不在战斗里才 `StopCustomMusic()`。放在慢车道（4Hz）里跑。
            try { Core.TickSteps.Enter("BossBgm 战后曲目还原"); } catch { /* 忽略 */ }
            try { CharacterBosses.Core.BossBgm.TickRestore((long)now); } catch { /* 忽略 */ }    // 慢帧计时锚点见 Seg()

            Seg(0);

            // 多人「多 Boss 同场」：每帧要处理的**不只是面板上那只** ——
            // 第二只 Boss 的随从/奥斯提/站位/死亡清理同样得跑，否则会漏（设计见 multiplayer-lockon.md）。
            // ⚠ 这一帧里**只算一次**（原来下面被调用 5 次，每次都新建 List 并遍历 Enemies）。
            var everyBoss = AllBosses(boss);

            // ★ v0.2.513：UI 会话刚重置过（进新战斗房的那一帧）⇒ 立刻把面板重建回来。
            //   否则就是「Boss 的卡牌 / 遗物 / 能量整场都没有」（用户 2026-11-08 截图）。
            //
            // ★★ v0.2.805（手机卡顿）：以前这里**在同一帧里**把 N 只 Boss 的面板全重建一遍 ——
            //   实测进 Boss 房那一帧的帧回调能到 **131ms**（常态只有 0.05ms），手机上是明显一顿。
            //   现在改成**排队、每帧只重建 1 只**（4 只 Boss 也就多花 3 帧 ≈ 50ms，肉眼看不出来）。
            if (CharacterBosses.UI.BossUiSession.ConsumeRebuildRequest() && everyBoss.Count > 0)
            {
                _rebuildQueue.Clear();
                foreach (var each in everyBoss) if (each != null) _rebuildQueue.Add(each);
                Logger.Log($"[CharBoss] UI 会话重建：{everyBoss.Count} 只 Boss 的面板" +
                           $"分 {_rebuildQueue.Count} 帧重新挂上（避免进房那一帧一次性卡顿）");
            }
            if (_rebuildQueue.Count > 0)
            {
                var one = _rebuildQueue[0];
                _rebuildQueue.RemoveAt(0);
                try
                {
                    if (one != null && one.Creature != null)
                        CharacterBosses.UI.BossHandUi.RefreshForce(one);
                }
                catch (Exception e) { Logger.Log("[CharBoss] 会话重建面板失败: " + e.Message); }
            }

            // ★★ v0.2.972：**面板失踪自愈**（1Hz，兜底）。
            //   切视角的模组如果换的是别的机制（不是改 LocalContext.NetId），上面那条就不会触发；
            //   这里每秒核一次「每只活着的 Boss 的面板是否还在场景树里」，掉了就请求重建。
            //   只在战斗进行中、且 Boss 活着时判 ⇒ 战斗结束/她阵亡时面板正常被收掉不会误判。
            try { EnsurePanelsAttached(everyBoss, (long)now); } catch { /* 忽略 */ }

            // 药水真正变了（喝掉 / 炼出来 / 混沌药水补满）→ 立刻刷面板。
            // 有了这条，「哪段代码忘了调 Refresh」都不影响实时性：BossPotions.Version 是唯一真相。
            // 用 Refresh（增量）而不是 RefreshForce：只重画状态条与变了的格子，不整排清空。
            foreach (var each in everyBoss) RefreshIfPotionsChanged(each);

            // 被击晕 / 击晕解除（吹哨等）→ 手牌全暗、全部意图撤掉；解除时立刻恢复（用户 2026-11-04）。
            // 每帧只读一个 bool，翻转才重建面板 ⇒ 不需要额外的失效标记。
            foreach (var each in everyBoss) RefreshIfStunnedChanged(each);

            // ★★ v0.2.1272（用户 2026-12-15：「这我把血肉骨的格挡打到 10 以下还是显示招架盾的打 6（虽然实际没打）」）：
            //   招架盾那一刀的数字画在「独立意图」最左列、取的是**她此刻的真实格挡**
            //   （`FleshBone.ParryDamage`：≥10 显示 6，否则不显示）。可面板只在「回合开始 / 计划变 / 能力指纹变」
            //   时重建 —— 玩家把她的格挡从 12 打掉到 6 这种**只改格挡**的动作一条都不触发 ⇒ 屏幕上那个 6 留着不动。
            //   这里每帧读一次那个数（没有招架盾的 Boss 恒为 0，直接返回），**值变了才重建面板**。
            foreach (var each in everyBoss) RefreshIfParryChanged(each);

            Seg(1);   // 面板/药水/晕眩 段结束

            // ───────────────── 每帧（跟手，不能降频） ─────────────────

            foreach (var each in everyBoss)
            {
                try
                {
                    BossShadowPets.RemoveOnBossDeath(each);          // 内部：主人没死立刻返回
                    // ⚠⚠ v0.2.975：**绝对不要在这里把影子玩家的 `IsActiveForHooks` 关掉**
                    //   （v0.2.974 试过「Boss 死 ⇒ DeactivateHooks()」，当天就出事故，见下）。
                    //
                    //   当时的目的：原版 `CombatState.Contains` 里遗物/药水/球/卡的门槛只有
                    //   `Owner.IsActiveForHooks`，尸体挂着遗物就会在每次广播里继续发效果
                    //   （「佩尔的泪」在敌方回合开始给能量 ⇒ `Creature.CombatState` 已是 null ⇒ 原版 NRE）。
                    //
                    //   但同一个开关**也管着能力（Power）**：`Contains(power)` =
                    //   `Owner.CombatState != null && (Owner.Player?.IsActiveForHooks ?? true)`。
                    //   而死亡钩子是这么分发的（反编译实证）：
                    //     `CreatureCmd.KillWithoutCheckingWinCondition`：
                    //       InvokeDiedEvent() → ShouldCreatureBeRemovedFromCombatAfterDeath →
                    //       StartDeathAnim → await Hook.AfterDeath(...) → 之后才 RemoveCreature
                    //     `Hook.AfterDeath` 走的是 `RunState.IterateHookListeners(combatState)`：
                    //       先把**运行级**监听者（遗物/卡组/修正）逐个 await 完，
                    //       **最后**才 `childCombatState.IterateHookListeners()` 建战斗级列表。
                    //   ⇒ 我们一关掉影子玩家的钩子，尸体身上的 Power 就被 `Contains` 过滤掉，
                    //     `ImpaledPower.AfterDeath`（「愚者的箭」扎在被打死的敌人身上时要松脱回收）
                    //     根本不会被调用 ⇒ **箭矢永远不返还**（用户 2026-11-27 当天实测截图）。
                    //   ⇒ 现在改回：影子玩家全程保持「参与钩子」。
                    //   尸体遗物引发的那个 NRE 由 `Patches/HookIterateNullCombatStatePatch`
                    //   与 `GainEnergyWithoutCombatStatePatch` 两处兜底挡住，不需要动这个开关。
                    CharacterBosses.Core.BossOsty.EnsureDeathHook(each);   // 一次性：挂「死→带走奥斯提」
                    // v0.2.1638：敌方奥斯提 / 瓦皮死亡监听（收藏家藏品掉落用；按实例去重，每帧调无妨）
                    try { Core.DownfallCollectibleCompat.EnsurePetDeathHooks(); } catch { /* 忽略 */ }
                    CharacterBosses.Core.BossOsty.RemoveOnBossDeath(each);
                    // 无界命匣的「战斗开始召唤 5」：战斗真的开始了的第一帧补一次（用户 2026-11-04）
                    CharacterBosses.Core.BossOsty.TryCombatStartSummon(each);
                    if (each.Creature == null || each.Creature.IsDead || !each.Creature.IsAlive)
                    {
                        CharacterBosses.Core.BossLockOn.OnBossDied(each);

                        // **最后一只** Boss 倒下的这一刻：**不要停音乐**！
                        // 用户 2026-10-30：「三层 Boss 战 BGM 放一会就没了，也没有胜利音效」。
                        // 反编译实证（`CombatManager.EndCombatInternal`）：战斗一结束它就调
                        // `NRunMusicController.UpdateTrack()` ⇒ `update_global_parameter("Progress", 7)`
                        // （`MusicProgressTrack.CombatEnd`）—— **胜利段落是在「当前正在响的那条曲目」上切出来的**。
                        // 我们以前在这一帧 `StopCustomMusic()`（= `stop_music`）⇒ 刚起的胜利段落被掐掉，
                        // 而且 v0.2.175 把它挪到「移出房间」那步也一样掐（那步同样早于/紧贴战斗结束）。
                        // 现在：只记账 + 曲目再放 4 秒（VictoryKeepMs），由慢车道 `TickRestore` 还原原版音乐。
                        if (!CharacterBosses.Core.MultiBossPlan.AnyOtherBossAlive(each))
                        {
                            CharacterBosses.Core.BossBgm.OnLastBossDied();
                        }
                        // ★ v0.2.1570（用户 2026-12-23）：「嘉豪忍」那一场 —— 他倒下时就把
                        //   「艾伦·沃克」那张牌自己放的音乐停掉，并把胜利音乐要回来（`NinjaJiahaoBgm`）。
                        try { CharacterBosses.Core.NinjaJiahaoBgm.OnBossDied(each); } catch { /* 纯音频 */ }
                    }
                }
                catch { /* 单只失败不影响其它 */ }
            }

            // 多人「跟踪锁定」：Boss 一死就撤掉它那把锁（设计见 multiplayer-lockon.md §阶段 1 第 5 条）
            try
            {
                if (boss.Creature == null || boss.Creature.IsDead || !boss.Creature.IsAlive)
                    CharacterBosses.Core.BossLockOn.OnBossDied(boss);

                // 兜底：主人已死的锁一律清掉（死掉的 Boss 可能不在 Enemies / 面板里，见方法注释）
                CharacterBosses.Core.BossLockOn.PurgeDeadBosses();
            }
            catch { /* 忽略 */ }

            // 集中变了 → 激发意图要重算（力量与集中在本 mod 里恒等，球数值会跟着动）
            // 多 Boss：每只各查一次（每帧遍历 2 只、只读一个 Power 数字，开销可忽略）
            // ★ v0.2.747：联机「每场最终遭遇」的心跳/重发（每秒一次、很便宜）——
            //   玩家反馈「第一幕要重开房间才同步」，根因是开局那条自定义消息丢一次就被去重标记钉死。
            try { CharacterBosses.Core.BossPicksSync.Tick(); } catch { /* 绝不影响战斗 */ }

            Seg(2);   // 逐帧（死亡/随从/锁定/同步）段结束

            // ★ v0.2.1717：**这一条绝对不能进下面的降频闸门** —— 它是这一批里唯一的**真改状态**动作
            //   （`RebuildForSwitch` 会重建她的手牌与 `Plan`），联机两端各算各的、只差一两帧就会在
            //   校验点分叉。它本身很便宜（没有待处理时只是一次 bool 判断），所以照旧**每帧**检查。
            //   用户 2026-12-27 问「会导致不同步吗？」—— 这一行就是为了让答案变成「不会」。
            foreach (var each in everyBoss) ApplyPendingSwitchReplan(each);

            if (AllowFingerprintChecks((Time.GetTicksUsec() - _tickStartUsec) / 1000.0))
            {
            // ★ v0.2.1050：出牌未完成看门狗（纯诊断，不 await、不改状态）
            try { CharacterBosses.Patches.CardPlayWatchdog.Tick(); } catch { /* 忽略 */ }
            foreach (var each in everyBoss) RefreshIntentsIfFocusChanged(each);
            Seg(18);  // 指纹·焦点

            // 灵魂绑定：玩家回合内抽了牌（或她自己又额外抽了牌）→ 死亡行军的伤害预览要跟着变。
            // 放在帧驱动里做（不在抽牌回调里直接重排 UI），并且只在真的有变化时跑一次。
            foreach (var each in everyBoss) RefreshIntentsIfDrawsChanged(each);
            Seg(19);  // 指纹·抽牌

            Seg(20);  // 指纹·（换手重排已移出闸门，见上）

            // 她身上的**能力层数**变了（玩家的减力量/易伤/虚弱、模组的临时减力量…）→ 意图数字要重算。
            // 用户 2026-10-23：崩坠「哀嚎」减了她 11 点力量，意图还挂着 10×4。
            foreach (var each in everyBoss) RefreshIntentsIfPowersChanged(each);
            Seg(21);  // 指纹·能力

            // ★ v0.2.1041（用户 2026-12-02）：「如果玩家在回合内防够了就要及时把意图显示的多段换回一段」
            //   —— 回响斩击的段数取决于「这一手能不能把玩家/奥斯提/地精打死」，而玩家的**格挡**在
            //   自己回合里随时会变（起防、失去格挡、地精换人后的血量…）。
            //   以前这些变化一个都不触发重算 ⇒ 段数停在起手那一刻。这里按指纹兜底一次。
            foreach (var each in everyBoss) RefreshIntentsIfVictimVitalsChanged(each);
            Seg(23);  // 指纹·受害者血量格挡
        // ★ 2026-11-07 用户：「能力机被减力量/集中后，充能球被动的伤害没有及时更新」。
        //   充能球被动那条意图的数字来自面板重建，而面板只在若干事件里重建 ⇒
        //   她身上「力量 / 集中 / 球的构成」被**外部**改动时不刷新。这里按指纹兜底：一变就强制重画。
        foreach (var each in everyBoss) RefreshPanelIfStatsChanged(each);
            Seg(22);  // 指纹·面板
            }

        // ★ v0.2.484（用户 2026-11-08：「为什么我打一张打击伤害−6？」）：
        //   根因是**时序**：打出的那张打击在「出牌中」的短暂几帧里既不在手牌也不在弃牌堆，
        //   于是牌堆统计少 1（−3）、已打出计数又多 1（−3）⇒ 被算成 −6，而且那一刻算出来的数值会**粘住**。
        //   这里改成：**每帧**都按当前真实牌堆重算一次（只对挂着 BossBashPower 的她，成本可忽略），
        //   等那张牌落进弃牌堆后下一帧就会自动修正回 −3。
        foreach (var each in everyBoss)
        {
            try
            {
                if (each?.Creature?.GetPower<CharacterBosses.Powers.BossBashPower>() == null) continue;
                // ★ v0.2.486（用户 2026-11-08：「每回合第一次打出打击伤害会 −6」）：
                //   重算之后必须**把面板也重画**，否则玩家看到的是上一帧那个「出牌中途」的错数（−6）。
                int before = Core.BossScriptRunner.BashCalcSnapshot(each);
                Core.BossScriptRunner.RetuneBashPerfectStrike(each);
                int after = Core.BossScriptRunner.BashCalcSnapshot(each);
                if (before != after && each.Plan.Count > 0)
                {
                    each.RefreshPlannedIntents();
                    BossHandUi.RefreshForce(each);
                }
            }
            catch { /* 忽略 */ }
        }


            Seg(3);   // 指纹（意图/能力/面板）段结束
            Seg(4);   // 巴什重算段结束

            // ① 手牌栏跟随 Boss（原先写在 OnFrame 里，等于从没跑过）
            //    多人「双 Boss 两套面板」：**每只 Boss 各跑一次自己的面板**
            //    （每套面板只跟自己的 Boss，见 BossHandUi 的多实例改造）。
            foreach (var panelBoss in BossHandUi.PanelBosses())
            {
                try
                {
                    var eachPanel = BossHandUi.PanelFor(panelBoss);
                    if (eachPanel != null && GodotObject.IsInstanceValid(eachPanel)) eachPanel.RunFrame();
                Seg(8);   // 手牌栏 RunFrame
                }
                catch { /* 单套失败不影响其它 */ }
            }

            // ①b 「炸弹」倒计时剩 1 ⇒ 让那个能力图标闪烁（用户 2026-10-29，照 1 代崩坠商人的观感）。
            //     每帧跑（要跟手），节点带缓存；没有炸弹的 Boss 直接返回。
            try { BombBlink.Tick(everyBoss); } catch { /* 忽略 */ }
            Seg(9);   // 炸弹闪烁

            // 神格观四段分层音乐：靠这里每帧读一次真言 / 神格状态再决定换不换段。
            // 不用自建 Godot 回调（本项目实测 _Process 从不触发），也不 hook 每张
            // 会退神格的牌 —— 只看稳态，天然覆盖「画圈为空 / 警惕」等所有退出路径。
            try { CharacterBosses.Core.BossBgm.WatcherLayersTick(everyBoss); } catch { /* 忽略 */ }

            // 华丽猎四段分层音乐（v0.2.1236）：每帧读一次她**抽牌堆剩余张数**再决定换不换段。
            // 三条切换路径（前三段同位硬切 / 3→4 走衔接 / 4→1 走洗牌过渡）都在
            // `Core/SlyBgm.Tick` 里；「她打出华丽收场」那一条不走这里，走
            // `CharBossMonster.PlayOne` 的同步钩子。
            try { CharacterBosses.Core.SlyBgm.Tick(everyBoss); } catch { /* 忽略 */ }

            // 根除骨《肃清》（v0.2.1336）：每帧读一次**她的回合号**（换回合段）与
            // **「预借时间」的计数 / 触发锁定**（换声部）。映射与切换全在 `Core/EradicateBgm.Tick` 里。
            try { CharacterBosses.Core.EradicateBgm.Tick(everyBoss); } catch { /* 忽略 */ }
            // ★ v0.2.1354（用户 2026-12-17）：蕾忍 Boss 的**蕾克拉显示每帧对齐真实值** ——
            //   buff 栏那个 `KelaPower` 是附属在「回合开始 / 卡牌给蕾克拉」时才同步一次的，
            //   中途扣掉的显示不出来 ⇒ 用户看着像「忍术不扣蕾克拉 / 只少了 1」。这里只读一个数、不一样才写。
            try { foreach (var nb in everyBoss) CharacterBosses.Core.NinjaKela.Mirror(nb); } catch { /* 纯显示 */ }
            // ★ v0.2.1370（用户 2026-12-17）：Boss 侧的「瓦皮」补全（60 血 / 爪牙 / 无瑕 / 站位）。
            //   不带「瓦皮」遗物的 Boss 第一行就返回。
            try { foreach (var wb in everyBoss) CharacterBosses.Core.BossWuppy.Tick(wb); } catch { /* 忽略 */ }
            // ★ v0.2.1533（黑球机·群起攻之）：双尾鼠的**站位与朝向**每帧钉一次 ——
            //   原版给「本地玩家的宠物」每帧都会算一次相对位置（`GetOstyOffsetFromPlayer` 只算一只），
            //   我们写一次马上会被它盖回去（用户实测：三只叠在一起、还朝左）⇒ 这里每帧纠偏。
            try { CharacterBosses.Core.BossRats.TickLayout(); } catch { /* 忽略 */ }

            // ★ v0.2.1378（用户 2026-12-17：「手忍恐惧模式加的金刚杵和意外光滑的石头没有给他力量和敏捷」）：
            //   这两件遗物在恐惧模式里是**后加**到遗物栏的（战斗开始那一刻还没有）⇒ 战斗开始那轮补触发落空。
            //   这里每帧兜底：遗物在栏里、这一场又没补过就立刻补（账本在 BossHookBridge.StartRelicGranted，
            //   与战斗开始那条路共用 ⇒ 绝不补两次）。没有这两件遗物的 Boss 只做一次集合查询。
            try { foreach (var sb in everyBoss) CharacterBosses.Core.BossHookBridge.EnsureStartRelics(sb); }
            catch { /* 忽略 */ }

            // 第三方皮肤 mod 兼容（v0.2.1338）：1.2 s 后检查一次 Boss 骨架有没有几何（画不出来就换 skin）。
            // 队列空时只做一次 `Count == 0` 判断，开销可忽略。
            try { CharacterBosses.Patches.BossThirdPartySkinCompat.Tick(); } catch { /* 忽略 */ }

            // ①a2 ★ v0.2.1065（用户 2026-12-03：「牌堆按钮的数字要实时刷新」「抽牌堆再往左一些」）：
            //   华丽猎那两个「抽牌堆 / 弃牌堆」按钮是**我们自己 `new` 的 Godot 节点** ⇒
            //   **收不到 `_Process`**（本项目老坑，见 Core/TimeWarpFx 顶部注释：实机量过
            //   `has_method(_input)=False`）⇒ 数字与位置只在创建那一刻算过一次，之后一直停着
            //   （用户看到的就是「抽牌堆 18 / 弃牌堆 0」）。
            //   现在改由这里（项目里唯一已经在每帧跑的 Harmony 路）驱动：
            //   命中缓存时只做「一次字典查找 + 两次张数比对」，开销可忽略。
            foreach (var each in everyBoss)
            {
                try { CharacterBosses.UI.BossPileButtons.TickFor(each); } catch { /* 纯显示 */ }
            }

            // ①b2 「滚石」的滚向（用户 2026-11-15）：原版动画几何写死「向右滚」，她打出来是反的
            //     ⇒ 隐藏原贴图 + 一个镜像替身跟着它每帧对位（伤害仍由原版节点结算，不受影响）。
            //     滚石只有 0.113+ 的塔罗愚会打 ⇒ 这段只在 111 里编译。
#if STS2_111
            try { RollingBoulderFacing.Tick(); } catch { /* 纯外观 */ }
            Seg(10);  // 滚石朝向
#endif

            // ①c 钻石头冠的 20 点格挡**不再在这里补**（v0.2.241）。
            //    以前这里每帧调 `EnsureDiamondDiademBlock`：只要她还没格挡就 `Task.Delay(120)` 后异步补 20 点 ——
            //    而「战斗开始清零」的时序两端不同 ⇒ 有的客户端补到了 20、有的没补到 0
            //    ⇒ 联机时同一只 Boss 两端格挡不同 ⇒ 校验和分叉（2026-10-30 RitsuLib 诊断包实测：
            //    `creatures[6].block: local=20; remote=0`，怪物是 `MONSTER.SILENT_BOSS`）。
            //    **战斗状态绝不能在帧回调里改**。现在它由 `DiademBlockSyncPatch`（同步钩子
            //    `Hook.AfterSideTurnStart(Player)`）在两端一致地补，见 BossHookBridge.GrantDiademBlockSync。

            // ② 君王之剑剑尖朝左
            BossSovereignBlade.Ensure(boss);
            Seg(11);  // 君王之剑朝向

            // ③ 影子玩家名下的随从（佩尔的士兵）：朝向朝左 + 镜像摆位
            //    （朝向必须每帧钉死：原版 SurroundedPower 会随时把它写正，见 BossShadowPets.ForceFaceLeft）
            //    多 Boss：**每只都要跑** —— 以前只给面板上那只跑，队友 Boss 的士兵既不会朝左、
            //    也不会被登记成爪牙（多人同场时那是看得见的错）。
            foreach (var each in everyBoss)
            {
                try { BossShadowPets.Update(each); } catch { /* 单只失败不影响其它 */ }
                Seg(12);  // 影子随从
            }

            // ③b 她自己的朝向：**每帧按净朝向确认**（v0.2.1584）。
            //     玩家反馈装了「kobold狗头人猎人」皮肤后静默猎手 Boss 背对玩家 —— 皮肤会替换立绘节点 /
            //     动 Visuals 的缩放符号，把我们在 AfterAddedToRoom 那一次镜像冲掉或抵消掉。
            //     `FaceThePlayer` 现在算净朝向（Visuals 符号 × Body 符号），只在真的不一致时才动手，
            //     日志每只 Boss 最多 3 行 ⇒ 平时这行就是一次符号比较，零开销。
            foreach (var each in everyBoss)
            {
                try { Monsters.BossVisuals.FaceThePlayer(each); } catch { /* 纯外观，失败不影响战斗 */ }
                Seg(24);  // 立绘朝向
            }

            // ④ 奥斯提：**朝向 + 血条/状态栏每帧确认**（复活出来的节点会被原版写回朝右，
            //    并把「非本地玩家随从」的状态显示整块压掉 → 用户实测：朝右、没有血量和状态栏）。
            //    注：这两条以前每帧各扫一遍整个房间找奥斯提节点，是「boss 战卡」的主因之一；
            //    已在 BossOsty.HerLiveOstyNode 里改成「没有随从就不扫 + 5Hz 节流 + 按 Boss 缓存」。
            //    多 Boss：**每只都要跑** —— 多人换牌 A2（骸骨军团）会给队友 Boss 也召一只奥斯提，
            //    它的爪牙标记/朝向/站位都在这里面（见 docs/plans/multiplayer-cards.md §2）。
            foreach (var each in everyBoss)
            {
                try { BossOsty.EnforceVisuals(each); } catch { /* 单只失败不影响其它 */ }
                Seg(13);  // 奥斯提视觉

                // ⑤ 奥斯提站位：两侧都跑 —— 只在它**跑到 Boss 右手边**时拉回来，
                //    自己出手时的攻击位移不会被插手（用户实测：复活后整个她回合都挂在右边）。
                try { BossOsty.EnforcePlacement(each); } catch { /* 单只失败不影响其它 */ }
                Seg(14);  // 奥斯提站位
                // 血条配色：她有格挡时前景必须是银蓝色（原版 RefreshBlockUi 只在本机玩家的链路上跑，
                // 影子玩家收不到 ⇒ 一直是红的）。用户 2026-11-02：「拥有格挡时，boss 的血条应该是
                // 和格挡一样的银蓝色的」。
                try { Core.BossBlockBarTint.Enforce(each); } catch { /* 纯显示，失败不影响 */ }
                Seg(15);  // 血条着色

                // ★ v0.2.1072（用户 2026-12-03：「敌方 boss 似乎会被判定成一种玩家，导致鼠标移到
                //   boss 身上再移走血条就隐藏了」）：装「穷仔的尖塔搭子」（AiTeammate）时，它的
                //   `CommanderCreatureDisplay.Refresh` 会把「IsPlayer 但不是本机玩家」的生物
                //   （= 我们的影子玩家）重新标成 `NCreature._isRemotePlayerOrPet = true`，
                //   而原版拿这个标志决定「血条只在悬停时显示」⇒ Boss 血条平时看不见。
                //   这里每帧纠正回来（没装那个模组时是空操作）。
                try { CharacterBosses.Compat.AiTeammateBossHpBarCompat.Enforce(each); } catch { /* 纯显示 */ }
            }

            Seg(5);   // 显示（面板跟手/炸弹/剑/随从/奥斯提/血条）段结束

            // ───────────────── 4Hz 慢车道（纯显示纠正 + 重活） ─────────────────
            if (now - _lastSlowUsec < (SixBossFight() ? SlowIntervalUsec6 : SlowIntervalUsec)) return;
            _lastSlowUsec = now;
            SlowStart();   // ★ v0.2.1788：慢车道子段计时起点

            // ★ v0.2.410（用户 2026-11-05：「充能球被动还是没有被薄荷尖塔识别」）：
            //   薄荷尖塔（MintySpire2）**比我们晚加载** ⇒ `BuildInfo.LogOnce` 那一刻它的类型还不在
            //   已加载程序集里，一次失败就再没机会重试（日志实证：只有 `暂时没找到 ⇒ 稍后重试`，
            //   之后永远没有「已给她补上」那一行）。这里放到 4Hz 慢车道里持续重试
            //   （`TryInstall` 内部只在「程序集数量变了」时才真的扫类型，装好之后立刻早退，开销可忽略）。
            try { Core.MintySpireDamagePreviewCompat.TryInstall(); } catch { /* 忽略 */ }
            SlowStep("薄荷");
            // ★ v0.2.1246（用户 2026-12-14）：「随机数预测」（RandomForeseer）的伤害预览兼容 ——
            //   同一个理由（它可能比我们晚加载），同一个 4Hz 慢车道重试；装好后立刻早退，开销可忽略。
            try { RandomForeseerDamagePreviewCompat.TryInstall(); } catch { /* 忽略 */ }
            SlowStep("随机预测");
            // ★ v0.2.1267（用户 2026-12-15）：「AI 顾问（SpireAdvisor）词表别名」——同一个理由
            //   （它可能比我们晚加载），同一个 4Hz 慢车道重试；装好后立刻早退，开销可忽略。
            try { SpireAdvisorVocabAliasPatch.TryInstall(); } catch { /* 忽略 */ }
            SlowStep("顾问词表");
            // ★ v0.2.1272（用户 2026-12-15）：「AI 顾问不要把敌方奥斯提当可选目标」—— 同一个理由（它可能晚加载），
            //   同一个 4Hz 慢车道重试；装好后立刻早退，开销可忽略。
            try { SpireAdvisorUnselectablePetPatch.TryInstall(); } catch { /* 忽略 */ }
            SlowStep("顾问宠物");
#if STS2_111
            // ★★★ v0.2.1791（手机「卡成PPT」根因）：整块加 2 秒闸门，并给每一件各自一个计时点，
            //   下次日志里 `慢-观者补丁 / 慢-Ω机制 / 慢-观者角色 …` 会直接点名是哪一件。
            if (now - _lastWatcherRetryUsec >= _watcherRetryIntervalUsec)
            {
                _lastWatcherRetryUsec = now;
                long watcherBlockStartUsec = (long)Time.GetTicksUsec();
                // 「许愿」固定选「永生不死」：观者模组可能比我们晚加载 ⇒ 放慢车道里重试（幂等）
                try { Core.WatcherRuntimePatches.TryInstall(); } catch { /* 忽略 */ }
                SlowStep("观者补丁");
                // ★ v0.2.936：神格特效的兜底清理（生物死了 / 离场时把眼睛与紫雾收掉）
                try { Core.WatcherDivinityVfx.StopIfDead(); } catch { /* 忽略 */ }
                SlowStep("神格特效");
                // ★ v0.2.927：收藏家（崩坠）兼容的安装也放慢车道重试（它自己 2 秒限流、没装崩坠就不锁死）
                try { Core.DownfallCollectibleCompat.TryInstall(); } catch { /* 忽略 */ }
                SlowStep("崩坠藏品");
                // Ω观的三处接管（欧米伽隔回合触发 / 点穴可被格挡 / 不惧妖邪进平静）：同样幂等、同样要重试
                try { Core.WatcherOmegaMechanics.TryInstall(); } catch { /* 忽略 */ }
                SlowStep("Ω机制");
                // ★★ v0.2.1653（用户 2026-12-26：「你试着进行一下适配」）：**斗蛐蛐（CricketFight）**——
                //   把我们钉死了设计的档位 Boss 登记进它的选怪列表（幂等；没装它 / 已登记就立刻早退）。
                try { Core.CricketDuelCompat.TryInstall(); } catch { /* 忽略 */ }
                // ★ v0.2.1690（用户 2026-12-26：「储君被击晕了一下，然后魂缚锁链消失了」）：斗蛐蛐的
                //   `QueenBindingPatch.OnAttackAsync` 会在我们 Boss 出手后扣锁链层数、末层 Stun + `PowerCmd.Remove`
                //   ⇒ 锁链整个消失（锁/不锁表跟着失效）。装上就把那条前掉（幂等；没装斗蛐蛐就不做）。
                try { CricketSoulboundKeepChainsPatch.InstallIfNeeded(); } catch { /* 忽略 */ }
                // ★ v0.2.1697：自查一次「藏品标记名有没有进网络的 SavedProperty 表」（进不去就宁可不写标记，
                //   否则联机校验和会抛异常 —— 用户截图那次「思维抽取打出后卡在手牌里」就是它）。
                try { CollectibleCopyMarker.LogNetIdCheck(); } catch { /* 忽略 */ }
                SlowStep("斗蛐蛐");
                // ★ v0.2.686（用户实测：「怎么tm是愚者，这是观者boss」）：
                //   `BossDefs.Watcher.CharacterType` 是**愚者占位**，靠 `RefreshWatcherCharacterType()` 在运行期换成
                //   真正的观者角色；只在 `BossDefValidator` 里跑一次，而那一跑常常**早于**观者 mod 的程序集加载
                //   ⇒ 占位符原地保留、之后永不重试（立绘走 creature_visuals/fool.tscn）。
                //   两个函数都是幂等且「只在值真的变了时打日志」⇒ 慢车道里一直重试到解析成功为止。
                try
                {
                    if (Core.BossDefs.Watcher.CharacterType == Core.BossDefs.PlaceholderCharacterType)
                    {
                        Core.BossDefs.RefreshWatcherCharacterType();
                    }
                    // ★ v0.2.1396：**进阶 9 的手摇鼓**要单独重试（角色类型先被别处解析掉时上面那个 if 不进）
                    Core.BossDefs.RefreshWatcherExtras();
                }
                catch { /* 忽略 */ }
                SlowStep("观者角色");

                // ★ v0.2.1791：这一整块要是仍然很贵（手机上实测 ~345ms），就把重试间隔自动退到 10 秒，
                //   免得「一条永远装不上的补丁」每 2 秒卡一次。日志只打前 3 次。
                try
                {
                    long cost = (long)Time.GetTicksUsec() - watcherBlockStartUsec;
                    if (cost > 50_000 && _watcherRetryIntervalUsec < WatcherRetrySlowIntervalUsec)
                    {
                        _watcherRetryIntervalUsec = WatcherRetrySlowIntervalUsec;
                        if (_watcherBackoffLogs++ < 3)
                        {
                            Logger.Log($"[CharBoss] 观者/兼容安装重试这一块要 {cost / 1000.0:0.0}ms ⇒ " +
                                       "重试间隔从 2 秒退到 10 秒（这些本来就是重试到装上为止的幂等活儿）");
                        }
                    }
                }
                catch { /* 纯优化 */ }
            }
#endif
            // ★ 2026-11-05（用户：「召唤的 2 个仆从叠一起了，让它们分开」）：
            //   仆从是战斗中陆续召出来的，`PositionEnemies` 只在进战斗/重排时跑一次 ⇒
            //   后召出来的那只没被摆过，就和前一只重叠。这里放慢车道兜一次（纯坐标，不改状态）。
            try { BossEnemySpreadPatch.PlaceMinions(); } catch { /* 忽略 */ }
            SlowStep("随从摆位");
            // ★★★ v0.2.1658（用户 2026-12-26：「储君的轰击怎么会打自己的瓦皮」）：**斗蛐蛐里把被对面
            //   「收编」走的我方宠物搬回主人那一边**（幂等、只在对局里动手，见 Core.CricketDuelCompat）。
            try { Core.CricketDuelCompat.EnsurePetsOnOwnerSide(); } catch { /* 忽略 */ }
            SlowStep("蛐蛐宠物");
// ★ v0.2.1673（用户 2026-12-26：「能不能让火箭和碾碎爪夹击彩虹机？」）：竞技场里帝皇蟹的
//   两只钳子要真的夹击对面 —— 把「被夹击」(`SurroundedPower`) 贴给异阵营（幂等、只在竞技场动手）。
try { ArenaKaiserCrabSurround.EnsureAll(); } catch { /* 忽略 */ }
            SlowStep("蟹夹击");

            // ★ v0.2.412：开信刀的「真实技能牌计数」诊断（值变了才打一行）——
            //   用户说「全息影像不应该标注打 5」，这一行能直接告诉我们她遗物里的计数器到底走到几。
            foreach (var each in everyBoss)
            {
                try { Core.StatusBossMath.LogLetterOpenerCounter(each); } catch { /* 纯诊断 */ }
            }

            // 2b. 多 Boss 同场：把坐标各记一次（只记录，不改行为；内部有 HashSet，只记一次）
            LogBossPositionsOnce(everyBoss);
            SlowStep("位置记录");

            // 原版「出牌队列」会把**怪物打出**的牌当成「远程玩家出牌」挂成一张卡面，而且没人收走
            // ⇒ 一张大卡永久吊在屏幕中上方（用户 2026-10-29：「奇巧猎的打击停在了空中」）。
            // 这里在慢车道兜一次（出牌那一刻还会立刻扫一遍，见 CharBossMonster.PlayOne）。
            try { StrayBossCardQueuePatch.Reap(); } catch { /* 单次失败不影响其它 */ }
            SlowStep("收残留卡面");

            // 形态特效（群蛇/恶魔/回响/死神/虚空…）：她立绘是靠翻 Body 镜像的，而形态特效挂在独立的 FormVfxHolder 上
            // ⇒ 不继承镜像（默认朝右、背对玩家）。这里 4Hz 兜一次，重建/重置后也能翻回来。
            foreach (var each in everyBoss)
            {
                try { FormVfxFacingPatch.EnsureFacing(each); } catch { /* 单只失败不影响其它 */ }
            }
            SlowStep("形态朝向");

            // ★★ v0.2.898：**给她的充能球补回主人**（`OrbModel.Owner` 为空时 `EvokeVal`/原版 `Evoke`
            //   会在 `Owner.Creature` 上空引用；玩家 2026-11-22 的崩溃日志里这条 canary 出现了 63 次）。
            //   放在慢车道：只在 Owner 真的为空时才动手，正常一帧就是一次空转。
            foreach (var each in everyBoss)
            {
                try { Core.OrbOwnerRepair.Sweep(each); } catch { /* 单只失败不影响其它 */ }
            }
            SlowStep("补球主");

            // 「这一手算不算攻击」对第三方永远可见（用户 2026-10-26：眼部攻击上不了虚弱、别的 mod 同类牌也出问题）。
            // 反编译：`GoForTheEyes` 问的是 `Target.Monster.IntendsToAttack`
            //      ⇒ `NextMove.Intents.Any(i => i.IntentType is Attack or DeathBlow)`。
            // 我们的意图是自己画的，只有把它**写进原版 MoveState.Intents** 第三方才看得见；
            // 而 `NextMove` 会在 `RollMove` 时被换成新实例 ⇒ 4Hz 幂等地重写一遍最省心
            // （只做两次反射赋值，开销可忽略；写得进去就不再有「意图是攻击却判成非攻击」）。
            foreach (var each in everyBoss)
            {
                try { each.PublishVanillaIntents(); } catch { /* 单只失败不影响其它 */ }
            }
            SlowStep("写意图");

            // 多人「跟踪锁定」的均衡分配：**不需要每帧**（锁定关系只在开战与死亡时变），
            // 挪到慢车道省掉每帧那两次小 List 分配。
            try { CharacterBosses.Core.BossLockOn.Rebalance(everyBoss); } catch { /* 忽略 */ }
            SlowStep("锁均衡");

            // 2c. 多 Boss：位置错开改由 `PositionEnemies` 的 postfix 处理（见文件末尾 BossEnemySpreadPatch），
            //     每帧硬写会被原版布局拉回去；每只各自挂特殊效果框的逻辑保留（多人时全部不挂）。
            EnsureSpecialUiForAll(everyBoss);
            SlowStep("说明框");

            Seg(6);   // 4Hz 慢车道段结束

            // 多 Boss：**每只都已经有自己完整的一套面板**（手牌 + 遗物/能量/辉星 + 意图），
            // 所以那条「给面板外那只补一条状态栏」的补丁不再需要 —— 收掉它，避免同一只 Boss 出现两条状态栏。
            try
            {
                if (everyBoss.Count >= 2) CharacterBosses.UI.BossExtraStatusRow.HideAll();
            }
            catch { /* 忽略 */ }

            // 多 Boss 时把我们自己的手牌面板整体缩一点（用户要求：显示空间太紧张）。
            // 只缩我们挂上去的节点，不影响原版 UI；单人恢复 1.0。**每套面板各自缩**。
            try
            {
                foreach (var panelBoss in BossHandUi.PanelBosses())
                {
                    var uiPanel = BossHandUi.PanelFor(panelBoss);
                    if (uiPanel == null || !GodotObject.IsInstanceValid(uiPanel)) continue;

                    // 只在「**同一侧**有两只以上我们的 Boss」时才缩。
                    // 斗蛐蛐是红蓝各一只，按原来的 everyBoss.Count 会误判成多 Boss，
                    // 于是每帧在 0.85 / 1.0 之间来回跳 —— 就是用户看到的「战斗卡回合时 UI 缩放」。
                    int sameSide = 1;
                    try
                    {
                        var combat = panelBoss.Creature?.CombatState;
                        if (combat != null && panelBoss.Creature != null)
                            // ⚠ `GetTeammatesOf` = **同一侧的全部生物（含自己）**，所以单 Boss 时是 1。
                            //   判据要看 `Monster` 是不是我们的 Boss —— PR 原文写的是 `t is CharBossMonster`
                            //   （t 是 Creature，恒为 false）⇒ 多人多 Boss 永远不会缩到 0.85，面板会互相压。
                            sameSide = combat.GetTeammatesOf(panelBoss.Creature).Count(t => t?.Monster is CharBossMonster);
                    }
                    catch { /* 忽略 */ }

                    var want = sameSide >= 2 ? new Vector2(0.85f, 0.85f) : Vector2.One;
                    if (uiPanel.Scale.DistanceTo(want) > 0.001f) uiPanel.Scale = want;
                }
            }
            catch { /* 忽略 */ }

            // 铸造/攻击动画用的剑不是常驻那把节点 → 兜底扫描整个场景把带 Sword/Blade 的节点也翻转
            BossSovereignBlade.MirrorAllInScene();
            Seg(16);  // 场景剑扫

            // ②b 场上**每一只**我们的 Boss 的剑也都要补齐（多 Boss 同场时面板外那只同样需要）
            foreach (var each in everyBoss)
            {
                if (ReferenceEquals(each, boss)) continue;
                try { BossSovereignBlade.Ensure(each); } catch { /* 忽略 */ }
            }
            Seg(7);   // 收尾段结束
            try { Core.TickSteps.Enter("TickInner 结束"); } catch { /* 忽略 */ }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 帧驱动异常: " + e.Message);
            try { Core.TickSteps.Enter("TickInner 抛异常退出"); } catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// 药水一变（<see cref="CharacterBosses.Core.BossPotions.Version"/> 递增）就刷一次面板。
    ///
    /// 为什么放在每帧驱动里：喝药水的路径有三条（回合开始的剧本药水 / 某张牌之前的「先喝一瓶」/
    /// 「炼制药水」炼出来一瓶），三条都改 <c>Player.PotionSlots</c>，但**谁都没义务记得调 Refresh**。
    /// 用户 2026-10-26 报的「喝药后药水栏不实时变化」就是这类漏刷：数据早就对了（日志里「喝药后栏位剩 N 瓶」
    /// 与状态条 <c>held=N</c> 一致），只是没人让界面重画。现在以版本号为准，改完当帧就重画。
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<CharBossMonster, int> LastPotionVersion = new();

    private static void RefreshIfPotionsChanged(CharBossMonster boss)
    {
        try
        {
            if (boss == null) return;
            int version = CharacterBosses.Core.BossPotions.Version;
            if (!LastPotionVersion.TryGetValue(boss, out int last))
            {
                LastPotionVersion[boss] = version;   // 第一次见到这只：只记基线
                return;
            }
            if (last == version) return;
            LastPotionVersion[boss] = version;

            Logger.Log($"[CharBoss] 药水变动（版本 {last}→{version}）→ 重画状态条");
            BossHandUi.Refresh(boss);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 药水变动刷新失败: " + e.Message);
        }
    }

    /// <summary>
    /// 她**被击晕 / 击晕解除**的那一帧 → 重排手牌栏（用户 2026-11-04：击晕时「立刻」让所有牌变暗、
    /// 撤掉所有意图；下回合补打时再亮回来）。
    ///
    /// 判定面是 <c>Creature.IsStunned</c>（反编译：<c>=> Monster?.NextMove.Id == "STUNNED"</c>），
    /// 由吹哨这类牌经 <c>CreatureCmd.Stun → Creature.StunInternal</c> 把移动状态机切到 STUNNED 而来。
    /// 那次切换发生在**玩家回合中途**，没有任何回调通知我们，所以这里按帧比对（一只一份，只读一个 bool）。
    /// 重建本身走 <see cref="BossHandUi.RefreshForce"/>：压暗/撤意图是在 `BossHandPanel.BuildCell`
    /// 里按 <c>boss.Stunned</c> 决定的，必须整排重来，增量同步不会重画已有格子。
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<CharBossMonster, bool> LastStunned = new();

    /// <summary>
    /// 招架盾（血肉骨）那个数字上一次的值（0 / 6）—— 用于「玩家把她的格挡打掉到 10 以下」时立刻重画面板。
    /// 见 <see cref="RefreshIfParryChanged"/>。
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<CharBossMonster, int> LastParry = new();

    /// <summary>
    /// ★★ v0.2.1272（用户 2026-12-15：「这我把血肉骨的格挡打到 10 以下还是显示招架盾的打 6（虽然实际没打）」）：
    /// 招架盾那一刀在「独立意图」最左列画，数字来自 <c>FleshBone.ParryDamage</c>（读她**此刻**的格挡：
    /// ≥10 显示 6，否则不显示）。面板平时只在「回合开始 / 计划变 / 能力指纹变」时重建，
    /// 而玩家把她格挡从 12 打到 6 **只改了格挡**、一条触发都不沾 ⇒ 那个 6 就留在屏幕上。
    /// 这里每帧读一次那个值（没有招架盾的 Boss 恒返回 0，等于零开销），**值变了才整排重画**。
    /// </summary>
    private static void RefreshIfParryChanged(CharBossMonster boss)
    {
        try
        {
            if (boss == null) return;
            int parry = CharacterBosses.Core.FleshBone.ParryDamage(boss);
            if (!LastParry.TryGetValue(boss, out int last))
            {
                LastParry[boss] = parry;      // 第一次见到这只：只记基线
                return;
            }
            if (last == parry) return;
            LastParry[boss] = parry;

            int block = 0;
            try { block = (int)(boss.Creature?.Block ?? 0); } catch { block = 0; }
            Logger.Log($"[CharBoss] 招架盾预测变了（{last} → {parry}；她此刻格挡 {block}，" +
                       $"门槛 {CharacterBosses.Core.FleshBone.ParryBlockThreshold}）⇒ 重画意图" +
                       (parry == 0 ? "（不再显示这一刀）" : "（重新显示）"));
            BossHandUi.RefreshForce(boss);
        }
        catch (Exception e)
        {
            if (_parryRefreshLogs++ < 4) Logger.Log("[CharBoss] 招架盾刷新失败（忽略）: " + e.Message);
        }
    }

    private static int _parryRefreshLogs;

    private static void RefreshIfStunnedChanged(CharBossMonster boss)
    {
        try
        {
            if (boss == null) return;
            bool stunned = boss.Stunned;
            if (!LastStunned.TryGetValue(boss, out bool last))
            {
                LastStunned[boss] = stunned;   // 第一次见到这只：只记基线
                return;
            }
            if (last == stunned) return;
            LastStunned[boss] = stunned;

            if (stunned)
            {
                Logger.Log($"[CharBoss] 击晕：本回合不行动 → 手牌全部压暗、撤掉全部意图" +
                           $"（待执行计划仍保留 {boss.Plan.Count} 张，TurnNumber={boss.TurnNumber}）");
            }
            else
            {
                Logger.Log($"[CharBoss] 击晕解除：恢复意图显示，补打待执行计划 {boss.Plan.Count} 张" +
                           $"（仍是第 {boss.TurnNumber} 回合的那一套）");
            }
            BossHandUi.RefreshForce(boss);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 击晕状态刷新失败: " + e.Message);
        }
    }

    /// <summary>性能统计窗口长度（秒）。</summary>
    private const int PerfWindowSeconds = 5;
    private static ulong _perfWindowUsec;
    private static int _fpsMin = int.MaxValue;

    /// <summary>
    /// 每 5 秒汇总一条性能日志：`fps 现/最低 | 面板重建次数+均耗时 | 状态条重建次数+均耗时`。
    ///
    /// 目的（用户 2026-10-26）：「boss 战第三/四回合掉到十几帧，这总不能是原版导致的吧？」
    /// 之前日志只有「帧回调耗时 avg=0.05ms」，那是**我们自己那点活**的耗时，而重建节点的大头
    /// （遗物/药水图标、卡面格子）根本没被计时 —— 所以永远看不到问题。
    /// 现在把 fps 与「我们这一窗口重建了多少次 / 花了多少毫秒」放在同一行：
    ///   · fps 掉、重建次数也跟着涨 ⇒ 是我们的锅；
    ///   · fps 掉、重建次数是 0 ⇒ 与本模组无关（去看别的 mod / 原版特效）。
    /// </summary>
    private static void SampleFrameStats()
    {
        try
        {
            int fps = (int)Math.Round(Engine.GetFramesPerSecond());   // Godot 返回 double
            var now = Time.GetTicksUsec();

            if (_perfWindowUsec == 0)
            {
                _perfWindowUsec = now;
                _fpsMin = fps > 0 ? fps : int.MaxValue;
                return;
            }
            if (fps > 0 && fps < _fpsMin) _fpsMin = fps;
            if (now - _perfWindowUsec < PerfWindowSeconds * 1_000_000UL) return;

            _perfWindowUsec = now;
            int lowest = _fpsMin == int.MaxValue ? fps : _fpsMin;
            CharacterBosses.Core.LogLoudness.Diag(CharacterBosses.Core.PerfLog.Drain(PerfWindowSeconds, fps, lowest));
            _fpsMin = fps > 0 ? fps : int.MaxValue;
        }
        catch { /* 诊断而已，绝不影响战斗 */ }
    }

    /// <summary>
    /// 多 Boss 同场时把每只 Boss 的屏幕坐标各记一次（**只记一次，不改任何东西**）。
    /// 用途：原版 <c>NCombatRoom.PositionEnemies</c> 是按「只有一只敌人」写的，
    /// 多 Boss 会不会重叠必须靠实机坐标确认 —— 有数据我再决定要不要加偏移（见 multiplayer-lockon.md §5）。
    /// </summary>
    private static readonly System.Collections.Generic.HashSet<int> _loggedBossPos = new();

    private static void LogBossPositionsOnce(System.Collections.Generic.List<Monsters.CharBossMonster> bosses)
    {
        if (bosses.Count < 2) return;   // 单人：不打扰日志
        try
        {
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;

            var parts = new System.Collections.Generic.List<string>();
            foreach (var b in bosses)
            {
                if (b?.Creature == null) continue;
                if (!_loggedBossPos.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b))) continue;
                var node = room.GetCreatureNode(b.Creature);
                parts.Add($"{b.Id.Entry}@{(node != null ? node.GlobalPosition.ToString() : "?")}");
            }
            if (parts.Count > 0)
            {
                Logger.Log($"[CharBoss] 多 Boss 站位（{bosses.Count} 只）：{string.Join(" | ", parts)}");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 多 Boss 站位记录失败: " + e.Message);
        }
    }

    /// <summary>
    /// 多 Boss 同场时把两只**拉开**（用户要求：站得开一点才有位置显示各自的卡牌/遗物/能量）。
    ///
    /// 原版 `NCombatRoom.PositionEnemies` 是按「只有一只敌人」排的，两只 Boss 会几乎重叠。
    /// 做法：第一次见到某只 Boss 时把**原版给它的位置**记成基准，之后每帧按序号把它推到
    /// 「基准 + (i - (n-1)/2) × 间距」—— 不改原版排版逻辑，只是叠加一个稳定偏移。
    /// 单人（1 只）时整段不生效。
    /// </summary>
    // 注意：偏移按「两只见效值」直接给 —— 之前的 (±45, ±31) 太小，两只看着还是平行（用户实测日志）。
    private const float BossSpreadPx = 200f;
    private const float BossSpreadYPx = 140f;

    private static readonly System.Collections.Generic.Dictionary<
        MegaCrit.Sts2.Core.Entities.Creatures.Creature, Vector2> _bossBasePos = new();

    private static void SpreadBosses(System.Collections.Generic.List<Monsters.CharBossMonster> bosses)
    {
        if (bosses.Count < 2) return;
        try
        {
            var room = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
            if (room == null) return;

            for (int i = 0; i < bosses.Count; i++)
            {
                var creature = bosses[i]?.Creature;
                if (creature == null) continue;
                var node = room.GetCreatureNode(creature);
                if (node == null || !GodotObject.IsInstanceValid(node)) continue;

                if (!_bossBasePos.TryGetValue(creature, out var basePos))
                {
                    _bossPosOffset[creature] = new Vector2((i - (bosses.Count - 1) * 0.5f) * BossSpreadPx,
                                                           (i - (bosses.Count - 1) * 0.5f) * BossSpreadYPx);
                    // ⚠ 基准就是**此刻原版给的位置**，不要再减偏移 —— 上一版写成 `current − offset`，
                    // 于是 target = base + offset 又回到原位，等于什么都没动（用户实测：两只还是平行）。
                    basePos = node.GlobalPosition;
                    _bossBasePos[creature] = basePos;
                    Logger.Log($"[CharBoss] 多 Boss 站位基准：{bosses[i].Id.Entry}@{basePos}" +
                               $" 偏移={_bossPosOffset[creature]}（共 {bosses.Count} 只）");
                }

                // 用户要求：一只偏左上、一只偏右下，**竖直方向也要错开**。
                // X 偏移只做小幅（±100，别朝玩家那边挪），Y 偏移给足（±70）让它们上下明显分开。
                var target = basePos + _bossPosOffset[creature];
                if (node.GlobalPosition.DistanceTo(target) > 0.5f)
                {
                    // 同时写全局位置与本地位置：原版布局可能按 local Position 重新算，
                    // 只写 GlobalPosition 时会被它每帧拉回去（上一版实测两只挤在同一列）。
                    node.Position += target - node.GlobalPosition;
                    node.GlobalPosition = target;
                    _spreadWrites++;
                    if (_spreadWrites % 180 == 0)   // 约每 3 秒记一次，确认偏移是否真的站住了
                        Logger.Log($"[CharBoss] 多 Boss 纠偏：{bosses[i].Id.Entry} → {target}" +
                                   $"（实际 {node.GlobalPosition}）");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 多 Boss 拉开站位失败: " + e.Message);
        }
    }

    private static readonly System.Collections.Generic.Dictionary<
        MegaCrit.Sts2.Core.Entities.Creatures.Creature, Vector2> _bossPosOffset = new();

    private static int _spreadWrites;

    /// <summary>多 Boss 时**不显示**特殊效果详细说明框（用户要求：显示空间太紧张；单人不影响）。</summary>
    private static void EnsureSpecialUiForAll(System.Collections.Generic.List<Monsters.CharBossMonster> bosses)
    {
        // 每只各自维护（同阵营多 Boss 的"不显示"规则在 BossSpecialUi.Ensure 里按阵营判断）。
        foreach (var each in bosses)
        {
            try { CharacterBosses.UI.BossSpecialUi.Ensure(each); } catch { /* 单只失败不影响其它 */ }
        }
    }

    /// <summary>
    /// 场上所有「我们的」Boss（多 Boss 同场时会有两只以上）。
    /// 至少要包含面板上那只（<see cref="BossHandUi.CurrentBoss"/>），再并上战斗里所有
    /// <c>CharBossMonster</c> 的生物 —— 这样面板只显示一只也不影响另一只的每帧维护。
    /// </summary>
    private static System.Collections.Generic.List<Monsters.CharBossMonster> AllBosses(Monsters.CharBossMonster panelBoss)
    {
        var list = new System.Collections.Generic.List<Monsters.CharBossMonster> { panelBoss };
        try
        {
            var creatures = panelBoss.CombatState?.Enemies;
            if (creatures != null)
            {
                foreach (var c in creatures)
                {
                    if (c?.Monster is Monsters.CharBossMonster other && !list.Contains(other))
                        list.Add(other);
                }
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>
    /// 集中一变就重算意图并重画手牌栏（用户要求：激发球的伤害/格挡跟着集中走）。
    /// 换 Boss（新战斗）时只记录基线，不触发刷新。
    /// </summary>
    private static void RefreshIntentsIfFocusChanged(CharBossMonster boss)
    {
        int focus;
        try { focus = BossOrbMath.FocusOf(boss.Creature); }
        catch { return; }

        if (!LastFocus.TryGetValue(boss, out int last))
        {
            LastFocus[boss] = focus;      // 第一次见到这只：只记基线，不触发刷新
            return;
        }
        if (focus == last) return;

        Logger.Log($"[CharBoss] {boss.Id.Entry} 集中 {last} → {focus}：重算意图（充能球激发数值随之变化）");
        LastFocus[boss] = focus;
        try
        {
            if (boss.Plan.Count > 0)
            {
                boss.RefreshPlannedIntents();
                BossHandUi.RefreshForce(boss);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 集中变化后重算意图失败: " + e.Message);
        }
    }

    /// <summary>
    /// 她身上的**能力层数**变了 → 重算意图（每帧比对一次「能力指纹」）。
    ///
    /// 为什么需要（用户 2026-10-23 根除骨截图）：意图数字只有在「重算」时才会更新，
    /// 而重算原先只由几种事件触发（回合开始、抽牌数变化、集中变化、她自己出牌…）。
    /// 玩家在她回合外用**任何**手段改她身上的能力（崩坠「哀嚎」这种「本回合失去 N 点力量」的
    /// 临时减力量、原版易伤/虚弱/活力、别 mod 的增伤…）都不会触发 ⇒ 数字停在规划期那套。
    ///
    /// 做法：把「能力的 id + 层数」拼成一个指纹，变了就按已有的 <c>IntentsDirty</c> 流程重算一次
    /// （消费方见 <see cref="RefreshIntentsIfDrawsChanged"/>）。只在**玩家侧行动时**打标 ——
    /// 她自己在出牌的回合里能力层数会不停变（力量/集中成长），那时候重算就是用户抱怨过的「来回闪」。
    /// </summary>
    private static readonly Dictionary<CharBossMonster, string> LastPowerPrint = new();

    private static void RefreshIntentsIfPowersChanged(CharBossMonster boss)
    {
        try
        {
            if (boss == null) return;
            var creature = boss.Creature;
            if (creature == null) return;

            var print = PowerPrintOf(creature);
            // ★ 2026-11-10（用户：「出击的伤害预览怎么不实时变化了？（根据奥斯提血量）」）：
            //   「出击」`UNLEASH` 的伤害是 `CalculationBase + ExtraDamage × **奥斯提当前生命**`
            //   （反编译见 `BossDamagePredictor.OstyScaledDamage`），而意图数字是在**面板重建**时算的。
            //   玩家在她回合外打掉/治好奥斯提，或者奥斯提被召唤/死亡时，能力层数一个都没变
            //   ⇒ 下面那串指纹不变 ⇒ 不重建 ⇒ 数字停在旧值。
            //   所以把**她的奥斯提**（存在与否 + 当前生命 + 最大生命）也拼进指纹：
            //   一有变化就 `IntentsDirty`，下一次面板刷新就会按新血量重算。
            try
            {
                var osty = boss.Shadow?.Osty;
                print += osty != null && osty.IsAlive
                    ? $"|O{osty.CurrentHp}/{osty.MaxHp}"
                    : "|O-";
            }
            catch { /* 拿不到奥斯提就只比能力 */ }
            // ★ v0.2.518（用户 2026-11-09：「玩家在回合内失去易伤（崩坠里有卡牌能减少负面层数）时，
            //   养手骨的奥斯提攻击牌伤害预览不会跟着降」）：
            //   以前指纹只含**她自己**的能力 ⇒ 玩家身上的易伤/无实体等「影响她打出伤害」的东西变了
            //   不会触发重算，意图就停在旧值。现在把每个真人玩家的能力（id+层数）也拼进指纹。
            try
            {
                var combat = boss.CombatState;
                var players = CharacterBosses.Core.BossLockOn.RealPlayers(combat);
                if (players != null)
                {
                    foreach (var p in players)
                    {
                        var pc = p?.Creature;
                        if (pc == null) continue;
                        print += "|P" + (p!.NetId) + ":" + PowerPrintOf(pc);
                    }
                }
            }
            catch { /* 拿不到玩家就只比她自己 */ }
#if STS2_111
            // ★ v0.2.716（用户 2026-11-16）：「如果玩家在观者要打不惧妖邪的回合打出了攻击牌，
            //   为不惧妖邪的意图加上强化并**刷新意图显示**」——
            //   这一刻变的是 `WatcherFearNoEvilAimPower.PlayerAttacked`（能力层数没变）
            //   ⇒ 必须把它拼进指纹，否则面板不会重建、强化图标不会出现。
            try
            {
                var aim = creature.GetPower<CharacterBosses.Powers.WatcherFearNoEvilAimPower>();
                print += aim != null ? (aim.PlayerAttacked ? "|A1" : "|A0") : "|A-";
            }
            catch { /* 没有这只能力就跳过 */ }
#endif

            if (!LastPowerPrint.TryGetValue(boss, out var last))
            {
                LastPowerPrint[boss] = print;      // 第一次见到这只：只记基线
                return;
            }
            if (string.Equals(print, last, StringComparison.Ordinal)) return;
            LastPowerPrint[boss] = print;

            // 她自己回合里：能力层数的变化由出牌本身引起，让原来的流程去处理（避免数字来回闪）
            bool playerSide;
            try { playerSide = boss.CombatState?.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player; }
            catch { playerSide = false; }
            if (!playerSide) return;

            if (boss.Plan.Count > 0)
            {
                boss.IntentsDirty = true;
                if (_ostyReprintLogs++ < 20)
                {
                    // 排查「出击的预览不跟奥斯提血量」用：把变化前后的尾部（含 |O… 段）打出来
                    Logger.Log($"[CharBoss] 意图重算（能力/奥斯提变化）：{TailOf(last)} → {TailOf(print)}");
                }
            }
        }
        catch { /* 忽略：绝不影响战斗 */ }
    }

    /// <summary>意图重算日志限流。</summary>
    private static int _ostyReprintLogs;

    /// <summary>「玩家侧血量/格挡」指纹的上一次值（每只 Boss 一份）。</summary>
    private static readonly Dictionary<CharBossMonster, string> LastVictimPrint = new();

    private static int _victimReprintLogs;

    /// <summary>
    /// **玩家侧的血量 / 格挡 / 地精替补席**变了 ⇒ 重算意图（用户 2026-12-02）。
    ///
    /// 为什么需要：「回响斩击」（<c>EchoingSlash</c>）的段数 = 1 + 这一手能杀死的玩家方单位数
    /// （玩家本人、替主人承伤的奥斯提、崩坠地精小队换上去的每一只），而
    /// <c>BossDamagePredictor.EchoingSlashHits</c> 是拿**此刻**的血量/格挡推演的。
    /// 玩家在自己回合里起防、掉格挡、地精被换上来……这些变化**一个能力层数都不会变**
    /// ⇒ 上面那条「能力指纹」不会触发重算 ⇒ 段数停在起手那一刻（用户实测：防够了还显示多段）。
    ///
    /// 只在**她这一手真有回响斩击**时才做（其它牌不依赖玩家格挡，没必要跟着重建，避免数字来回闪），
    /// 且只在**玩家侧**动手。
    /// </summary>
    private static void RefreshIntentsIfVictimVitalsChanged(CharBossMonster boss)
    {
        try
        {
            if (boss?.Creature == null) return;
            if (!PlansEchoingSlash(boss)) return;

            var combat = boss.CombatState;
            if (combat == null) return;

            var print = new System.Text.StringBuilder();
            try
            {
                foreach (var p in CharacterBosses.Core.BossLockOn.RealPlayers(combat))
                {
                    var pc = p?.Creature;
                    if (pc == null) continue;
                    print.Append('|').Append(p!.NetId).Append(':')
                         .Append(SafeHpOf(pc)).Append('/').Append(SafeBlockOf(pc));

                    // 「为你而死」的宠物（奥斯提）：它会被这一手打死 ⇒ 也算一次击杀
                    int petHp = 0;
                    try
                    {
                        foreach (var pet in pc.Pets)
                        {
                            if (pet == null || !pet.IsAlive) continue;
                            if (!pet.HasPower<MegaCrit.Sts2.Core.Models.Powers.DieForYouPower>()) continue;
                            petHp = Math.Max(0, pet.CurrentHp);
                            break;
                        }
                    }
                    catch { /* 忽略 */ }
                    print.Append("/pet=").Append(petHp);

                    // ★ v0.2.1048：**瓦皮**（原版 0.113 的宠物，接伤优先级最高、且在格挡之前）
                    //   也要进指纹 —— 它被打死会让「回响斩击」的段数少一段，必须立刻重算。
                    try
                    {
                        int wuppy = 0;
                        foreach (var pet2 in pc.Pets)
                        {
                            if (pet2 == null || !pet2.IsAlive) continue;
                            string pe = string.Empty;
                            try { pe = pet2.Monster?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                            if (pe.IndexOf("WUPPY", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            wuppy = Math.Max(0, pet2.CurrentHp);
                            break;
                        }
                        print.Append("/wuppy=").Append(wuppy);
                    }
                    catch { /* 忽略 */ }

                    // 回合结束时会先吃到的自伤（中毒 / 手牌里的灼伤·腐朽·悔恨…）也算进指纹：
                    // 它直接决定「轮到回响斩击时玩家还剩多少血」。
                    try
                    {
                        print.Append("/eot=")
                             .Append(CharacterBosses.Core.BossDamagePredictor.EndOfTurnSelfDamageOf(pc));
                    }
                    catch { /* 忽略 */ }

                    // 崩坠地精小队：替补席（顺序 + 每只血量）一变，斩杀链就得重算
                    try
                    {
                        if (CharacterBosses.Core.DownfallGremlinCompat.IsGremlinPlayerCreature(pc))
                        {
                            print.Append("/G[");
                            bool first = true;
                            foreach (var slot in CharacterBosses.Core.DownfallGremlinCompat.BenchOf(p))
                            {
                                if (!first) print.Append(',');
                                first = false;
                                print.Append(slot.Hp).Append('@').Append(slot.Name);
                            }
                            print.Append(']');
                        }
                    }
                    catch { /* 拿不到名册就只比血量格挡 */ }
                }
            }
            catch { return; }

            string now = print.ToString();
            if (!LastVictimPrint.TryGetValue(boss, out var last))
            {
                LastVictimPrint[boss] = now;      // 第一次见到这只：只记基线
                return;
            }
            if (string.Equals(now, last, StringComparison.Ordinal)) return;
            LastVictimPrint[boss] = now;

            bool playerSide;
            try { playerSide = combat.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player; }
            catch { playerSide = false; }
            if (!playerSide) return;              // 她自己回合里血量本来就在变，交给原来的流程

            if (_victimReprintLogs++ < 20)
                Logger.Log($"[CharBoss] 回响斩击段数重算（玩家侧血量/格挡/替补席变化）：{last} → {now}");

            if (boss.Plan.Count > 0)
            {
                boss.IntentsDirty = true;
                BossHandUi.RefreshForce(boss);
            }
        }
        catch { /* 忽略：绝不影响战斗 */ }
    }

    /// <summary>她这一手（计划或展示牌里）有没有「回响斩击」。</summary>
    private static bool PlansEchoingSlash(CharBossMonster boss)
    {
        try
        {
            if (boss.Plan != null)
            {
                foreach (var play in boss.Plan)
                {
                    if (play?.Card == null) continue;
                    try { if (play.Card.Id.Entry == "ECHOING_SLASH") return true; } catch { /* 忽略 */ }
                }
            }
            if (boss.DisplayPlays != null)
            {
                foreach (var play in boss.DisplayPlays)
                {
                    if (play?.Card == null) continue;
                    try { if (play.Card.Id.Entry == "ECHOING_SLASH") return true; } catch { /* 忽略 */ }
                }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static int SafeHpOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
    {
        try { return c.CurrentHp; } catch { return -1; }
    }

    private static int SafeBlockOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature c)
    {
        try { return c.Block; } catch { return -1; }
    }

    /// <summary>取指纹末尾一段（奥斯提 + 最后一个玩家的能力）用于日志。</summary>
    private static string TailOf(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "(空)";
        int at = s.LastIndexOf("|O", StringComparison.Ordinal);
        if (at < 0) return s.Length <= 40 ? s : s.Substring(s.Length - 40);
        return s.Length - at <= 40 ? s.Substring(at) : s.Substring(at, 40);
    }

    /// <summary>
    /// **她的「攻击性数值」变了就强制重画面板**（用户 2026-11-07：能力机被减力量/集中后，
    /// 充能球被动那条伤害不更新）。
    ///
    /// 为什么需要：球被动/意图的数字都是在**面板重建**时算的，而重建由若干事件触发；
    /// 当玩家在她回合外用卡牌/能力把她的**力量、集中**改小（偏差认知让力量与集中恒等，
    /// 所以减力量就等于减集中），或干脆改了球的构成时，这些事件一个都不会来 ⇒ 数字停在旧值。
    /// 这里每帧比一次「力量 + 集中 + 球序列」的指纹，变了就 `RefreshForce` 一次
    /// （只在**玩家侧**动手，避免她自己出牌那回合数字来回闪）。
    /// </summary>
    private static readonly Dictionary<CharBossMonster, string> LastStatsPrint = new();

    /// <summary>★ v0.2.1768：「力量/集中变化后重画面板」的每只 Boss 冷却（毫秒）。</summary>
    private static readonly Dictionary<CharBossMonster, long> LastPanelRefreshMs = new();
    /// <summary>★ v0.2.1768：「抽牌变化后重算意图」的每只 Boss 冷却（毫秒）。</summary>
    private static readonly Dictionary<CharBossMonster, long> LastDrawRefreshMs = new();

    /// <summary>这一帧能不能重画面板（150ms 冷却，真刷新时才记账）。</summary>
    private static bool PanelRefreshReady(CharBossMonster boss, int minMs)
    {
        try
        {
            long now = System.Environment.TickCount64;
            if (LastPanelRefreshMs.TryGetValue(boss, out long last) && now - last < minMs) return false;
            LastPanelRefreshMs[boss] = now;
            return true;
        }
        catch { return true; }
    }

    /// <summary>这一帧能不能按抽牌变化重算意图（200ms 冷却，真重算时才记账）。</summary>
    private static bool DrawRefreshReady(CharBossMonster boss, int minMs)
    {
        try
        {
            long now = System.Environment.TickCount64;
            if (LastDrawRefreshMs.TryGetValue(boss, out long last) && now - last < minMs) return false;
            LastDrawRefreshMs[boss] = now;
            return true;
        }
        catch { return true; }
    }

    private static void RefreshPanelIfStatsChanged(CharBossMonster boss)
    {
        try
        {
            if (boss?.Creature == null) return;

            string print;
            try
            {
                int strength = boss.Creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>();
                int focus = Core.BossOrbMath.FocusOf(boss.Creature);
                var orbs = boss.Shadow?.PlayerCombatState?.OrbQueue?.Orbs;
                var names = new List<string>();
                if (orbs != null) { foreach (var o in orbs) names.Add(o == null ? "-" : o.GetType().Name); }
                print = strength + "/" + focus + "/" + string.Join(",", names);
                // ★ v0.2.482（用户 2026-11-08：「我打出打击，当回合完美打击的伤害预览不会变，应该实时计算」）：
                //   痛击现在是**按牌堆实时统计**的 ⇒ 把「名字含打击的牌数」也放进指纹。
                //   数字一变就在玩家回合里立刻重算完美打击并重画面板（只对挂着 BossBashPower 的她生效）。
                try
                {
                    if (boss.Creature.GetPower<CharacterBosses.Powers.BossBashPower>() != null)
                        print += "/strike=" + CharacterBosses.Powers.BossBashPower.CountNow(boss);
                }
                catch { /* 忽略 */ }
            }
            catch { return; }

            if (!LastStatsPrint.TryGetValue(boss, out var last)) { LastStatsPrint[boss] = print; return; }
            if (string.Equals(print, last, StringComparison.Ordinal)) return;
            // ★★★ v0.2.1768（用户 2026-12-31：「有刀扇和王之凝视的时候打小刀会非常非常卡，只有几帧」）：
            //   刀扇让小刀**打全体**（4 只 Boss 全中），王之凝视每受一次伤害就给那只 Boss
            //   挂一层 `MonarchsGazeStrengthDownPower`（临时减力量）⇒ **每一段伤害**都改一次力量。
            //   这里的力量指纹一变就 `RefreshPlannedIntents()`（完整重算 + 发布原版意图）+
            //   `BossHandUi.RefreshForce()`（重画整块面板）⇒ 一次小刀能让 4 只 Boss 每帧各刷一遍
            //   ⇒ 帧率掉到个位数。数字晚 0.15 秒看到完全无所谓 ⇒ 给每只 Boss 一个**刷新冷却**。
            //   ⚠ 冷却没到时**不动 `LastStatsPrint`** ⇒ 下一帧还会再来（数字最终还是会对上）。
            if (!PanelRefreshReady(boss, 150)) return;
            LastStatsPrint[boss] = print;

            bool playerSide;
            try { playerSide = boss.CombatState?.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player; }
            catch { playerSide = false; }
            // 打击战：数字变了先把他手上/牌堆里的完美打击按新统计重算，再重画面板
            try
            {
                if (boss.Creature?.GetPower<CharacterBosses.Powers.BossBashPower>() != null)
                    Core.BossScriptRunner.RetuneBashPerfectStrike(boss);
            }
            catch { /* 忽略 */ }

            if (!playerSide) return;      // 她自己回合里数值本来就在变，交给原来的流程

            Logger.Log($"[CharBoss] {boss.Id.Entry} 力量/集中/球 变化（{last} → {print}）⇒ 重画面板（球被动随之更新）");
            if (boss.Plan.Count > 0) boss.RefreshPlannedIntents();
            BossHandUi.RefreshForce(boss);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 力量/集中变化后重画面板失败: " + e.Message);
        }
    }
    /// <summary>她身上所有能力（id + 层数）拼成的指纹；顺序无关（按 id 排序）。</summary>
    private static string PowerPrintOf(MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)
    {
        try
        {
            var powers = creature.Powers;
            if (powers == null || powers.Count == 0) return string.Empty;

            var parts = new List<string>(powers.Count);
            foreach (var power in powers)
            {
                if (power == null) continue;
                string entry;
                int amount;
                try { entry = power.Id.Entry; } catch { continue; }
                try { amount = power.Amount; } catch { amount = 0; }
                parts.Add(entry + "=" + amount);
            }
            parts.Sort(StringComparer.Ordinal);
            return string.Join("|", parts);
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// **红蓝观：第 12 回合起玩家打出攻击牌 ⇒ 当回合就换计划**（用户 2026-11-19）。
    ///
    /// 由 `BossTemperancePower.AfterCardPlayed`（真人玩家打出**攻击牌**那一刻，日志实证它会派发）
    /// 置 <see cref="CharBossMonster.SwitchReplanPending"/>，这里消费一次：
    /// 把这一回合的**手牌**按切换段重建、`Plan` 重排、意图与手牌栏重画。
    ///
    /// 只在**玩家回合**里做 —— 她自己回合里手牌已经摆好，换计划只会变成「不在手牌」的空打
    /// （`剧本第 N 回合: 打 [] 跳过 [… 不在手牌]` 那种）。同一个回合号只重建一次。
    /// </summary>
    private static void ApplyPendingSwitchReplan(CharBossMonster boss)
    {
        try
        {
            if (boss == null || !boss.SwitchReplanPending) return;
            boss.SwitchReplanPending = false;

            if (boss.SwitchRebuiltForTurn == boss.TurnNumber) return;   // 这一回合已经换过了

            bool playerTurn;
            try { playerTurn = boss.CombatState?.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player; }
            catch { playerTurn = true; }
            if (!playerTurn)
            {
                Logger.Log("[CharBoss] 12 回合起换计划：她已经在出牌了 ⇒ 这次不重建（留到下一回合）");
                return;
            }

            boss.RebuildForSwitch("12 回合起玩家打出攻击牌");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 12 回合起换计划失败: " + e.Message);
        }
    }

    /// <summary>
    /// 灵魂绑定：抽牌数变了（玩家回合内抽牌 / 她自己又额外抽了牌）→ 死亡行军的伤害预览要跟着变。
    /// 用户 2026-10-23：「玩家回合内抽牌时要**随时**增加死亡行军的伤害预览」。
    /// 由 <c>CharBossMonster.IntentsDirty</c> 打标，这里消费一次就把标清掉
    /// （不会每帧重算 —— 重算会重建整排手牌栏）。
    /// </summary>
    private static void RefreshIntentsIfDrawsChanged(CharBossMonster boss)
    {
        try
        {
            if (boss == null || !boss.IntentsDirty) return;
            if (boss.Plan.Count == 0) { boss.IntentsDirty = false; return; }
            // ★★★ v0.2.1768（同上的卡顿反馈）：这一步实测一次 **108 ms**（`慢帧拆解 … 指纹-抽牌108.5`，
            //   一帧里 `BladesGrowth.RecomputeAll` + `PublishVanillaIntents` 对 4 只 Boss 各来一遍）。
            //   玩家回合里连着打小刀时每张牌都触发一次抽牌事件 ⇒ 帧率掉到个位数。
            //   改成**每只 Boss 每 200 ms 最多重算一次**；冷却没到就保留 `IntentsDirty`，下一帧再算。
            if (!DrawRefreshReady(boss, 200)) return;
            boss.IntentsDirty = false;

            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs == null) return;

            // 玩家回合里刷新时用**规划期**语义（保留「还没到账的力量/铸造」那类预补）；
            // 她自己的回合里用**出牌期**语义（那些成长已经真到账了）。
            bool playerTurn;
            try { playerTurn = boss.CombatState?.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player; }
            catch { playerTurn = true; }

            if (pcs.OrbQueue.Capacity == 0)
            {
                BladesGrowth.RecomputeAll(boss, boss.Plan, planTime: playerTurn);
                boss.PublishVanillaIntents();
            }
            else
            {
                boss.RefreshPlannedIntents();   // 有球的 Boss：走它自己那套（本功能只对灵魂骨，留个兜底）
            }
            BossHandUi.RefreshForce(boss);
        }
        catch (Exception e)
        {
            boss.IntentsDirty = false;
            Logger.Log("[CharBoss] 抽牌变化后重算意图失败: " + e.Message);
        }
    }
}
