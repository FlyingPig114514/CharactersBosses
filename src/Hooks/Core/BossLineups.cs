using System;
using System.Collections.Generic;

namespace CharacterBosses.Core;

/// <summary>
/// **每一层到底上哪些 Boss、按什么顺序**（用户 2026-10-23 的新规则）。
///
/// ## 用户口径
/// - **单人**：每层的 Boss **等概率**出现。
///   1 层候补 = 战 / 骨 / 储 / 猎（愤怒战、灾厄骨、碎屑储君、**奇巧猎** —— 用户 2026-10-26 新增奇巧猎）；
///   2 层候补 = 猎 / 机 / 骨 / 储（涂毒猎、**物理机**、灵魂骨、铸剑储君 —— 用户 2026-10-24 新增物理机）；
///   3 层候补 = 刀猎 / 能力机 / 根除骨 / 无色储君 / **易伤战**（用户 2026-10-24：改成五选一，
///     多人从 5 个里挑 2 个；站位按 `Act3Roster` 顺序，**易伤战永远最右**）。
/// - **双人**：
///   · 1 层：从「战骨储」3 个里随机挑 **2** 个，**站位按「战→骨→储」的固定次序**（缺哪个就把哪个去掉）；
///   · 2 层：从「猎机骨储」4 个里随机挑 2 个，站位按「猎→机→骨→储」；
///   · 3 层：从 5 个里随机挑 2 个（同上，易伤战最右）；进阶 10 时**两场都打**，第二场避开与第一场相同的搭配。
/// - 3～4 人：用户明确「未实现」，沿用双人规则（先能跑，别乱加）。
///
/// ## 为什么必须「确定性随机」
/// 联机两端各自算一遍，必须得到同一个结果（否则进 Boss 房就「多人数据不同步」）。
/// 所以随机数**只用「本局 RNG 种子 + 幕 + 用途 salt」**算（和 <see cref="BossLockOn"/> 里那套一致），
/// 结果按 (幕, 第几场) 缓存在内存里，同一局里反复问都得到同一套阵容。
/// </summary>
internal static class BossLineups
{
    // 角色下标：0 铁甲 / 1 静默 / 2 故障 / 3 亡灵 / 4 储君（与 CharBossEncounters 一致）
    private const int Ironclad = 0, Silent = 1, Defect = 2, Necrobinder = 3, Regent = 4;

    private static readonly Dictionary<(ulong Seed, int Act, int Fight), string[]> Cache = new();

    /// <summary>本局用的阵容随机种子（第一次算阵容时定下来；之后一旦能读到真实种子会重新对齐）。</summary>
    private static ulong _runSeed;

    /// <summary>
    /// **临时开关**（用户 2026-10-26）：「暂时把二层 Boss 固定为灵魂骨，我看看效果」——
    /// 二层第一场的**主 Boss** 固定成这个 Key（`NECROBINDER_SOUL` = 灵魂骨，二层亡灵契约师）。
    ///
    /// 只钉主位，多人的伙伴照旧从其余候补里随机 ⇒ 2/3 人局里灵魂骨一定在场，但不会顶替别人。
    /// **恢复随机只要把它改成 `null`**（不需要动别的地方）。
    /// </summary>
    private static readonly string? ForcedMainBossAct2 = null;   // 用户 2026-10-26：看完图标了，恢复随机

    // ═══════════════════════════════════════════════════════════════════════
    // ★★ 临时开关（用户 2026-12-15：「我准备录个视频，宣传神格观和华丽猎这两个 boss」）
    //
    //   打开（= true）时：
    //     · 第三幕第 1 场主 Boss **固定** = 华丽猎（`SILENT_GRAND_FINALE`）；
    //     · 第三幕第 2 场（进阶 10 的第二只）主 Boss **固定** = 神格观（`WATCHER_DIVINITY`）；
    //     · 前两幕的名册只留 **战(0) / 机(2) / 骨(3) / 储(4)** —— 把静默猎手(1) 与观者(6)
    //       从一、二层的候补里剔掉（否则一二层可能抽到猎人/观者，视频里就串味了）；
    //     · 顺手把 A4「共用匹配池」那两条抽签也按「不替换成原版 Boss」处理，
    //       免得某一幕抽到原版 Boss（否则第三幕两场可能少一场我们的 Boss）。
    //
    //   **复原只要把这一个常量改回 `false`**（其余一行都不用动）。
    //
    //   ★★ v0.2.1294（2026-12-15 深夜，打包上传工坊前）：**已关掉**（= false）。
    //      用户录完宣传视频、这版要发工坊 ⇒ 不能把玩家锁在「三层固定华丽猎/神格观、
    //      前两层只有战/机/骨/储、永不出原版 Boss」这个录制用阵容里。
    //      要再录视频，把它改回 true 再编一份即可（其余一行都不用动）。
    //
    //   ★★★ v0.2.1301（2026-12-15 深夜，用户：「把那个替换 3 层 boss 为华丽猎和神格观的测试用的
    //      先装回来，我要拍视频，**下次打包删掉**」）：**又打开了**（= true）。
    //      ⚠⚠ 那一版只能自己录视频用、绝不能发出去：
    //        · `tools/pack-dist.ps1` 有一道硬闸 —— 检测到这个常量为 true 就**拒绝打包**；
    //        · 打包前把它改回 `false`、重新编译三份实现、再 `install-mod.bat` + `pack-dist.ps1`。
    //
    //   ★★★ v0.2.1321（2026-12-16，用户：「**撤掉对 3 层 boss 的锁定**」）：**关掉了**（= false）。
    //      三层恢复「两套组合等概率」的随机阵容、前两层恢复六个角色（静默猎手 / 观者回到候补里）、
    //      A4 共用匹配池那两条抽签也恢复「可以换回原版 Boss」。录视频用的常量与配表**留着不删**
    //      （要再录把这一行改回 true 即可，其余一行都不用动）。
    // ═══════════════════════════════════════════════════════════════════════
    internal const bool VideoPromoPin = false;

    /// <summary>第三幕两场的主 Boss（下标 0 = 第 1 场，下标 1 = 第 2 场 = 进阶 10 的第二只）。</summary>
    private static readonly string[] VideoPromoAct3Main = { "SILENT_GRAND_FINALE", "WATCHER_DIVINITY" };

    /// <summary>前两幕只允许这四个角色：战 0 / 机 2 / 骨 3 / 储 4（没有静默猎手 1、没有观者 6）。</summary>
    private static readonly int[] VideoPromoEarlyChars = { Ironclad, Defect, Necrobinder, Regent };

    // ═══════════════════════════════════════════════════════════════════════
    // ★★★ 临时（用户 2026-12-23：「我要测试一下 boss。暂时做如下更改：一层正常随机，
    //     2 层固定为姆忍，3 层固定为嘉豪忍和根除骨（进阶 10）。随时做好撤销准备」）
    //
    //   下标 = [幕(0 起), 场(0 起)]，`null` = 不钉、照常随机。
    //   · 第 1 层：`null`      ⇒ 什么都不改，照常随机
    //   · 第 2 层：`NINJA_MU`  ⇒ 姆忍
    //   · 第 3 层：`NINJA_JIAHAO` + `NECROBINDER_ERADICATE`（第 2 只只在进阶 10 才有）
    //
    //   ⚠ **撤销就一行**：把下面这一行改成 `private static readonly string?[,]? TempPinnedMain = null;`
    //     （其余代码自动走原来的随机逻辑，`TempPinnedMain != null` 那一支整体不会被走到）。
    //   ⚠ 钉住的主 Boss **绕过「本幕勾选」和「角色整局不重复」**（用户要它一定出现；
    //     这里姆忍和嘉豪都是蕾忍同一个角色号 7，不绕过的话第 3 层会被规则顶掉）。
    // ═══════════════════════════════════════════════════════════════════════
    // ★★ v0.2.1576（用户 2026-12-23：「把临时测试关了再传」）：**已撤销** —— 改回 `null`，
    //    阵容恢复「按幕随机 / 按勾选 / 角色整局不重复」的正式逻辑（`TempPinnedMain != null` 那一支走不到了）。
    //    要再钉死时把下面那张表填回去即可（下标 [幕, 场]，写法见上面那段注释）。
    private static readonly string?[,]? TempPinnedMain = null;

    /// <summary>
    /// 本局种子。**必须两端一致**，否则同一场战斗在两边是不同的 Boss
    /// （用户 2026-10-24 联机日志 `mod_log (3).txt`：`阵容随机种子 = 1874266711334065713（来源：本地随机）`
    /// 出现在一场 **2 人局**里 ⇒ 两个客户端各摇各的 ⇒ 进 Boss 房「多人数据不同步」）。
    ///
    /// 规则（按优先级）：
    ///   1. **能读到 `RunState.Rng.Seed` 就用它**（两端读同一个 RunState ⇒ 必然一致）；
    ///      而且每次调用都会重试 —— 早先的实现只在第一次读一次，那时 `RunManager.State` 还是 null，
    ///      于是一整局都用本地随机种子，之后再也不会纠正。
    ///   2. 读不到时：
    ///      · **确认是单人局**（能读到 `Players.Count == 1`）→ 本地随机（保持「每局阵容不同」）；
    ///      · **其它情况（多人，或连人数都读不到）→ 用固定种子 1**：
    ///        宁可「这一局不随机」，也绝不能两端算出不同阵容。
    /// </summary>
    /// <summary>
    /// 本局种子（**给别的模块做「稳定随机」用**）—— 与阵容随机用的是同一个值。
    ///
    /// 用户 2026-11-13：「让耗能增加的牌不因 SL 变化」。
    /// 任何「随机挑一张牌/一个目标」的效果都**不能**用 `Random.Shared`（SL 之后重跑会换一个、
    /// 联机两端也会各算各的）⇒ 拿来当种子做确定性哈希。
    /// </summary>
    internal static ulong RunSeed => CurrentSeed();

    /// <summary>
    /// 客人端：采用**房主广播下来的**阵容随机种子（<c>BossPicksSync</c> 的 <c>Settings</c> 里 <c>seed=</c>）。
    ///
    /// 为什么需要：玩家反馈 2026-11-21「联机时只有我看到的是猎手，别人看到的是骨头」+ 日志实证
    /// <c>阵容随机种子 = 1（**固定值**：读不到本局种子，人数=4）</c>。以前客人自己读
    /// <c>RunState.Rng.Seed</c>，某些客户端读不到就退到常量 1 ⇒ 两端按不同种子排阵容 ⇒
    /// **场上的 Boss 都不一样** ⇒ 进战斗立刻分叉。现在以房主的种子为准。
    /// </summary>
    internal static void AdoptHostSeed(ulong hostSeed)
    {
        if (hostSeed == 0) return;
        if (hostSeed == _runSeed) return;
        bool changed = _runSeed != 0;
        _runSeed = hostSeed;
        lock (Cache) { Cache.Clear(); }
        Logger.Log($"[CharBoss] 阵容随机种子 = {_runSeed}（来源：**房主广播**" +
                   (changed ? $"，覆盖本机算出来的 {_runSeed} 之前的值" : string.Empty) +
                   "）—— 两端必须按同一条阵容排 Boss，否则进战斗立刻不同步");
    }

    private static ulong CurrentSeed()
    {
        var state = MultiBossPlan.RunStateOrNull();
        ulong read = ReadSeed(state);

        // ① 能读到本局种子：以它为准（换局/首次读到都走这里，顺手清缓存）
        if (read != 0)
        {
            if (read != _runSeed)
            {
                bool realign = _runSeed != 0;
                _runSeed = read;
                Cache.Clear();
                ResetPlayerCountMemory();      // 换局：人数也要重新读，别把上局的人数带过来
                try { Encounters.CharBossEncounters.ResetSharePoolLog(); } catch { /* 忽略 */ }
                try { Core.BossPicksSync.ResetForNewRun(); } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 阵容随机种子 = {_runSeed}（来源：RunState.Rng.Seed）" +
                           (realign ? "（重新对齐：之前用的是本地随机，联机必须两端一致）" : string.Empty));
                try
                {
                    Logger.Log($"[CharBoss] 共用匹配池 = {(BossConfig.SharePool ? "**开**" : "关")}" +
                               $"（种子 {_runSeed}；开=每幕按种子在「原版 Boss / 角色 Boss」里抽一边）");
                }
                catch { /* 忽略 */ }
            }
            return _runSeed;
        }

        // ② 读不到：已经定过就不再换（换只会让两端更可能不同）
        if (_runSeed != 0) return _runSeed;

        int players;
        try { players = state?.Players?.Count ?? -1; }
        catch { players = -1; }

        if (players == 1)
        {
            _runSeed = FreshSeed();
            Logger.Log($"[CharBoss] 阵容随机种子 = {_runSeed}（本地随机；确认是单人局）");
        }
        else
        {
            _runSeed = 1;
            Logger.Log($"[CharBoss] 阵容随机种子 = 1（**固定值**：读不到本局种子，人数={players}）" +
                       "—— 多人局两端必须一致，所以不用本地随机");
        }
        Cache.Clear();
        return _runSeed;
    }

    /// <summary>从 RunState 读种子；多个候选属性/字段都试一遍（版本差异时不至于全废）。</summary>
    private static ulong ReadSeed(object? state)
    {
        if (state == null) return 0;

        // ★ v0.2.285：**先用强类型路径**（`IRunState.Rng.Seed`，和 `Telemetry.SafeSeed` 同一条，
        //   实测能拿到真实种子）。以前只走反射 + `Convert.ToInt64`，遇到 `ulong` 超出 long 范围就直接抛异常
        //   ⇒ 退回常量种子 ⇒ 共用匹配池/阵容随机全部固定（用户 2026-10-31 反馈的现象）。
        try
        {
            if (state is MegaCrit.Sts2.Core.Runs.IRunState run)
            {
                ulong typed = unchecked((ulong)run.Rng.Seed);
                if (typed != 0) return typed;
            }
        }
        catch { /* 继续试反射 */ }

        try
        {
            var rng = state.GetType().GetProperty("Rng")?.GetValue(state);
            if (rng != null)
            {
                var seedObj = rng.GetType().GetProperty("Seed")?.GetValue(rng);
                if (seedObj != null) return ToSeed(seedObj);
            }
        }
        catch { /* 继续试 */ }
        foreach (var name in new[] { "Seed", "RunSeed", "RandomSeed" })
        {
            try
            {
                var v = state.GetType().GetProperty(name)?.GetValue(state);
                if (v != null) return ToSeed(v);
            }
            catch { /* 继续试 */ }
        }
        return 0;
    }

    /// <summary>把读到的种子对象安全转成 ulong（ulong/long/int/字符串都认，绝不靠 Convert 抛异常）。</summary>
    private static ulong ToSeed(object? v)
    {
        try
        {
            switch (v)
            {
                case ulong u: return u;
                case long l: return unchecked((ulong)l);
                case int i: return unchecked((ulong)i);
                case uint ui: return ui;
                case string s when ulong.TryParse(s, out var parsed): return parsed;
                default: return unchecked((ulong)Convert.ToDecimal(v));
            }
        }
        catch { return 0; }
    }

    /// <summary>
    /// 拿不到本局种子的**兜底**种子。
    /// ⚠ 以前是 `Random.Shared.NextInt64() ^ TickCount64` —— **每台机器都不一样**，
    /// 多人时两端算出的阵容可能不同 ⇒ 直接掉线（用户 2026-10-28 反馈「打冷光会不同步」，
    /// 客户端/房主的日志里都有 `State divergence detected`）。
    /// 现在改成**确定性常量**：宁可所有人都抽到同一套「默认阵容」，也绝不让两端分叉。
    /// </summary>
    private static ulong FreshSeed() => 0x5EED_0000_0000_0001UL;

    /// <summary>
    /// 这一幕**这一场**要上的 Boss（**Boss 标识**数组，<c>[0]</c> = 主 Boss）。
    /// <paramref name="fight"/> = 0 第一场、1 第二场（只有进阶 10 的第三幕有第二场）。
    ///
    /// 条数 = <see cref="PlayersPerFight"/>（1～3 人 ⇒ 1～3 只），用户 2026-10-26：
    /// 「为了支持更多人联机…进阶 10 三层会有两个 boss，需要的 boss 数量变成了人数 × 2」。
    /// 第三幕现在有 6 个 Boss（刀猎 / 能力机 / 根除骨 / 无色储君 / 易伤战 / **炼药猎**）
    /// ⇒ 三人联机 3 只 × 2 场 = 6，刚好用满。
    /// </summary>
    internal static string[] For(int act, int fight)
    {
        // ★★★ v0.2.1710（用户 2026-12-27：「目前不要让本模组影响到其它模组的第四幕」）：
        //   **第 4 层及以后（任何模组加出来的幕，例如 Act4Heart 的 THE_ENDING）一律不排阵容**。
        //   以前 `For(3, 0)` 照常抽出「第 4 层第 1 场主 Boss = SILENT_BREWER」⇒
        //     · 顶栏 Boss 图标被换成我们的角色头像（实际打的是原版心脏，显示不一致）；
        //     · 勾选同步 / 阵容预览里也冒出我们的 Boss。
        //   「Boss 替换」那条早就拦了（`CharBossEncounters.ForVanillaBossCore` 的 `act.Index >= 3` ⇒ 不替换），
        //   差的就是这里。
        if (act >= 3)
        {
            if (ActBeyondLogged.Add(act))
            {
                Logger.Log($"[CharBoss] 第 {act + 1} 层不在本模组覆盖范围内（只做前 3 层）⇒ " +
                           "不排阵容、不替换 Boss；顶栏图标 / BGM / 支配也一律保持原版");
            }
            return Array.Empty<string>();
        }

        // ★ v0.2.535：房主在这里顺手把 pickset 广播一次（内容没变就不发；单人/客人什么都不做）。
        //   放这里是因为「算阵容」这一刻必然已经有 RunManager + NetService，不需要额外的时机钩子。
        try { Core.BossPicksSync.BroadcastIfHost(); } catch { /* 忽略 */ }

        var key = (CurrentSeed(), act, fight);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;

            // ★★ v0.2.515（用户 2026-11-09「进战斗的时候游戏怎么崩了？」—— 日志尾部几千行
            //   `第 3 层第 2 场主 Boss = …` 刷屏）：
            //   **重入会无限递归**。链路：`For(act,1)` → `Build` → ⑥ `SyncedMainCharacter` 读
            //   `act.SecondBossEncounter` → 那个 getter 被我们自己的 `SecondBossEncounterGetPatch`
            //   改成「按当前版本重算」→ `ForVanillaBoss` → 又回到 `BossLineups.For(act,1)`；
            //   此时缓存还没写（Build 没返回）⇒ 再一次 Build ⇒ 递归到栈溢出、日志被刷爆、游戏崩。
            //   这里加**重入保护**：同一 (幕, 场) 已在计算中就直接返回固定表（只影响这一次嵌套调用）。
            if (!Computing.Add((act, fight)))
            {
                if (_reentryLogged.Add((act, fight)))
                {
                    Logger.Log($"[CharBoss] 阵容重入保护：第 {act + 1} 层第 {fight + 1} 场正在计算中" +
                               "（触发源：`SecondBossEncounter` 读取兜底回调）⇒ 本次返回固定表，避免无限递归");
                }
                return Fallback(act);
            }

            try
            {
                string[] result;
                // ★★ v0.2.802（用户 2026-11-19「这怎么就一个boss了」）：**客人直接照抄房主的整条阵容**。
                //   以前客人按它自己的玩家数重算 —— 那个数可能是过时的 1 ⇒ 只排 1 条 ⇒ 3 人局场上 1 只 Boss
                //   （`mod_log (41)` 23:19:44 `玩家=1`，23:21 结算「共 1 只 Boss」，而房主那边 3 只）。
                //   房主每 5 秒重播一次结论，所以这里拿到的就是房主刚算完的那条。
                string[]? hostLineup = null;
                try { hostLineup = Core.BossPicksSync.HostLineupOf(act, fight); } catch { hostLineup = null; }
                if (hostLineup != null && hostLineup.Length > 0)
                {
                    result = hostLineup;
                    Logger.Log($"[CharBoss] 第 {act + 1} 层第 {fight + 1} 场阵容：**按房主广播的整条阵容**" +
                               $"（本机玩家数读到 {PlayerCount()}，不再自己重算）" +
                               $"[{string.Join(" | ", System.Array.ConvertAll(result, k => BossKeys.LabelOf(k)))}]");
                }
                else
                {
                    try { result = Build(act, fight); }
                    catch (Exception e)
                    {
                        Logger.Log("[CharBoss] 阵容随机失败，退回固定表: " + e.Message);
                        result = Fallback(act);
                    }
                }
                // ★★★ v0.2.1735（玩家反馈 2026-12-29：**联机 进阶 10 三层两场 Boss 一模一样**
                //   ——「都是欧米伽观 / 都是印牌储 / 都是主宰战」，3 人局「三个人三个 boss 全一样」）：
                //   兜底闸门 —— 第二场（fight ≥ 1）的阵容里**绝不能出现上一场已有的 Key**，
                //   不管这个结果是「房主广播的阵容」还是本机 `Build` 出来的。
                //   撞上了就忽略它、本机按确定性规则重算（`Build` 本来就会排除上一场的 Key），并大声记一行。
                //   ⚠ 两端都会走同一条确定性重算 ⇒ 联机不会因此分叉。
                if (fight >= 1 && result != null && result.Length > 0)
                {
                    try
                    {
                        string[] prev = For(act, fight - 1);
                        if (prev != null && prev.Length > 0)
                        {
                            var prevSet = new HashSet<string>(prev, StringComparer.Ordinal);
                            var dup = new List<string>();
                            foreach (var k in result) if (prevSet.Contains(k)) dup.Add(k);
                            if (dup.Count > 0)
                            {
                                if (_dupFightLogs++ < 20)
                                {
                                    Logger.Log($"[CharBoss] ⚠ 第 {act + 1} 层第 {fight + 1} 场阵容与上一场重复" +
                                               $"（{string.Join(",", dup)}）⇒ 忽略这份结果、本机按确定性规则重算" +
                                               $"（上一场 [{string.Join(",", prev)}]，这份 [{string.Join(",", result)}]）");
                                }
                                var again = Build(act, fight);
                                if (again != null && again.Length > 0) result = again;
                            }
                        }
                    }
                    catch (Exception e) { Logger.Log("[CharBoss] 第二场阵容查重失败: " + e.Message); }
                }
                if (Cache.Count > 64) Cache.Clear();      // 长期在同一进程里反复开局别把字典撑爆
                Cache[key] = result;
                // ★ v0.2.802：房主把「算完的整条阵容」记下来，随「每场最终遭遇」一起广播（客人照抄）。
                //   ⚠ 必须在 `Cache[key] = result` **之后**调：它会触发广播，而广播会回头读阵容（缓存已在）。
                try { Core.BossPicksSync.NoteHostLineup(act, fight, result); } catch { /* 纯同步用 */ }
                if (hostLineup == null)
                {
                    Logger.Log($"[CharBoss] 第 {act + 1} 层第 {fight + 1} 场阵容：" +
                               $"（{PlayerCount()} 人局，进阶 {Ascension()}，种子 {CurrentSeed()}，指纹 {FingerprintOf(result)}）" +
                               $"[{string.Join(" | ", System.Array.ConvertAll(result, k => BossKeys.LabelOf(k)))}]");
                    LogInputs(act, fight, result);
                }
                return result;
            }
            finally { Computing.Remove((act, fight)); }
        }
    }

    /// <summary>
    /// 清空阵容缓存（勾选变了 / 收到房主的勾选之后调）。
    /// ★ v0.2.535：客人收到房主 pickset 时用它 —— 之前算过的阵容是按「整张候补表」算的，必须重算。
    /// </summary>
    internal static void InvalidateCache()
    {
        try { lock (Cache) Cache.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>正在计算中的 (幕, 场) —— 重入保护用（见 <see cref="For"/>）。</summary>
    private static readonly HashSet<(int Act, int Fight)> Computing = new();

    /// <summary>「第 N 层不在覆盖范围内」这行日志每个幕只打一次（v0.2.1710）。</summary>
    private static readonly HashSet<int> ActBeyondLogged = new();

    /// <summary>「第二场阵容与上一场重复」这条日志的计数（v0.2.1735）。</summary>
    private static int _dupFightLogs;

    /// <summary>重入保护日志每个 (幕, 场) 只打一次。</summary>
    private static readonly HashSet<(int Act, int Fight)> _reentryLogged = new();

    /// <summary>
    /// **一行诊断：把「决定阵容的全部输入」打在同一行**（2026-11-16 自检多人不同步时新增）。
    ///
    /// 背景：有玩家在工坊评论里报「新版多人联机 n10 第三幕第二个 boss 不同步（房主俩玩家 Boss、
    /// 客人一个原来的 Boss）」，但**没有日志**。阵容本身是 (种子, 幕, 场) 的纯函数，
    /// 可它前面还有三处**每台机器可能不一样**的输入：
    ///   ① 候补表 `BossKeys.RosterFor(act)` —— **观者模组装没装会改变三层的候补条数**（只有第三幕受影响）；
    ///   ② 勾选 `BossSelection.AvailableFor` —— 多人靠房主广播（`BossPicksSync`，需要 BaseLib），
    ///      **没收到就退回整张候补表**；
    ///   ③ 地图 id + 该图的「替换」开关 —— 客人端默认值：原版图 = 替换、模组加的图 = **不替换**。
    /// 三者任一不同 ⇒ 两端算出不同的 Boss。有了这一行，两份日志并排一比就知道是谁不同。
    /// </summary>
    private static void LogInputs(int act, int fight, string[] result)
    {
        try
        {
            string role = Core.NetRole.Type.ToString();
            int players = PlayerCount();
            int asc = Ascension();
            ulong seed = CurrentSeed();

            string mapEntry = "?";
            bool mapOn = false;
            try
            {
                mapEntry = Core.BossSelection.MapEntryOfAct(act) ?? "?";
                var state = MultiBossPlan.RunStateOrNull();
                if (state != null && state.CurrentActIndex == act) mapOn = Core.BossConfig.IsMapEnabledForGameplay(state.Act);
                else mapOn = Core.BossConfig.IsMapEnabledById(mapEntry);
            }
            catch { /* 保留 ? / false */ }

            int roster = 0;
            try { roster = BossKeys.RosterFor(act).Length; } catch { /* 忽略 */ }
            bool watcher = false;
#if STS2_111
            try { watcher = Core.WatcherModPresence.Usable; } catch { /* 忽略 */ }
#endif
            int cand = 0;
            try { cand = Core.BossSelection.AvailableFor(act, mapEntry).Length; } catch { /* 忽略 */ }

            bool picksReceived = false, settingsReceived = false;
            try { picksReceived = Core.BossPicksSync.Received; } catch { /* 忽略 */ }
            try { settingsReceived = Core.BossPicksSync.HostSettingsReceived; } catch { /* 忽略 */ }

            bool sharePool = false;
            try { sharePool = Core.BossConfig.SharePoolForGameplay; } catch { /* 忽略 */ }

            if (_inputLogs++ < 24)
            {
                Logger.Log($"[CharBoss] ※阵容输入※ 第 {act + 1} 层第 {fight + 1} 场 · 本机={role} · 玩家={players} · " +
                           $"进阶={asc} · 种子={seed} · 地图={mapEntry}（替换={mapOn}）· 候补表={roster} 条" +
                           $"（含观者={watcher}）· 勾选后候选={cand} 条 · 已收到房主勾选={picksReceived}" +
                           $"（玩法设置={settingsReceived}）· 共用匹配池={sharePool} · 指纹={FingerprintOf(result)}" +
                           "（两端这一行不同 ⇒ 就是它导致 Boss 不同）");
            }
        }
        catch { /* 纯诊断 */ }
    }

    private static int _inputLogs;

    /// <summary>
    /// 阵容的**短指纹**（只用于联机对表）：两台机器的这一行必须完全一样。
    /// 用 FNV-1a 把每个 Key 折进去 —— 同阵容必然同值，不同阵容几乎不可能撞。
    /// </summary>
    internal static string FingerprintOf(string[]? lineup)
    {
        try
        {
            if (lineup == null || lineup.Length == 0) return "empty";
            ulong h = 14695981039346656037UL;
            foreach (var key in lineup)
            {
                foreach (char c in key ?? "?") h = unchecked((h ^ c) * 1099511628211UL);
                h = unchecked((h ^ '|') * 1099511628211UL);
            }
            return (h & 0xFFFFFFFFUL).ToString("X8");
        }
        catch { return "?"; }
    }

    /// <summary>
    /// **一场战斗里最多上几只 Boss**（= 最多几个人玩）。
    ///
    /// 原版联机上限是 4，但社区有模组能放宽到 5（用户 2026-11-11：「适配一下 5 人联机…5 个 boss 的站位是 w 型」）。
    /// 我们这一套本来就是「Boss 数 = 玩家数、每个角色最多一只」⇒ 5 人时正好是**5 个角色各一只**。
    /// ⚠ 这个常量必须和 <see cref="Core.MultiBossPlan.PartnersForWithKeys"/> 里用的上限**是同一个**，
    ///   否则会出现「阵容按 5 只算、实际只造了 4 只」的半截状态。
    /// </summary>
    /// <summary>
    /// 这一场最多上几只 Boss（= 有几个「不同角色」可用，因为同一场里**每个角色最多一只**）。
    ///
    /// ★★ v0.2.988（用户 2026-11-27：「我记得我说过装了观者mod后要支持6人联机的，怎么还是5个boss？」）：
    ///   这个上限以前是**写死的常量 5**（v0.2.585 抬到 5 人联机之后就停了）⇒ 6 人房只出 5 只 Boss，
    ///   而「6 只 Boss」的代码其实**早就写好了**：`BossFrameTickPatch.SixBossFight()`（判 `PlayersPerFight() >= 6`，
    ///   用来放宽手机上的每帧预算与慢车道间隔）、`BossEnemySpreadPatch` 里 6 只的「**平行四边形 3 行 2 列**」站位
    ///   —— 因为这里永远返回 ≤5，**它们一次都没被走到过**（面板本身是按只数逐只挂的，没有写死 5）。
    ///
    ///   为什么 6 只要靠观者 mod：Boss 数 = 玩家数、**同一场每个角色最多一只**，而原版只有 5 个角色
    ///   ⇒ 第 6 只必须是第 6 个角色 = **观者**（`BossKeys.RosterFor` 里的 `WatcherRosterAct1/2/3`
    ///   只在 <see cref="WatcherModPresence.Usable"/> 为真时才进候选表）。
    ///   所以：观者 mod 可用 ⇒ 上限 6；没装 / 装了但用不了 ⇒ 仍是 5。
    ///   （6 人但没装观者时，多出来的那位玩家只会被群攻和锁定影响，没有专属 Boss —— 与以前一致。）
    ///
    /// ⚠ 这个值必须和 <see cref="Core.MultiBossPlan.PartnersForWithKeys"/> 里用的上限**是同一个**，
    ///   否则会出现「阵容按 6 只算、实际只造了 5 只」的半截状态。
    /// </summary>
    /// ★★ v0.2.1617（用户 2026-12-24）：「让模组在同时装载**观者**和**蕾忍** mod 时兼容 **7 人联机**
    ///   （可以理解为这两个每装一个上限 +1，基础为 5，不过装 2 个观者 mod 上限也只会 +1 不会 +2）」。
    ///   ⇒ 基础 5 + 观者 mod 可用（+1，只加一次）+ 蕾忍 mod 可用（+1）= **最多 7**。
    ///   「只加一次」天然成立：`WatcherModPresence.Usable` 是个布尔（不管装了 A / B 哪一份、装几份都只算 1）。
    internal static int MaxPlayersPerFight => 5 + WatcherBonus() + NinjaBonus();

    /// <summary>观者 mod 能用来当 Boss 吗（+1；0.111 之前的构建没有观者 Boss ⇒ 恒 0）。</summary>
    private static int WatcherBonus()
    {
#if STS2_111
        try { return WatcherModPresence.Usable ? 1 : 0; } catch { return 0; }
#else
        return 0;
#endif
    }

    /// <summary>
    /// 蕾忍 mod 能用来当 Boss 吗（+1）。
    /// 判据比 `NinjaTypes.Available` 严一点：**还要解析得到蕾忍的角色类型**（`LexNinja2`）——
    /// 和观者那条 `WatcherModPresence.Usable` 同一个道理（拿不到角色类型 ⇒ 立绘会退化成占位愚者）。
    /// </summary>
    private static int NinjaBonus()
    {
        try
        {
            if (!NinjaTypes.Available) return 0;
            return NinjaTypes.T("LexNinja2") != null ? 1 : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这一场同时上几只 Boss = **玩家数（1～<see cref="MaxPlayersPerFight"/>）**。
    ///
    /// ⚠ 这里以前夹到 3（"4 人暂不支持"），于是四人联机只出 **3 只 Boss**（用户 2026-10-29 实测：
    /// "只看到 3 个 boss"）。改成 4 之后：一层/二层候补各 5 只、三层 8 只，凑 4 只不成问题；
    /// v0.2.585 又抬到 5（5 人联机）—— 各幕每个角色至少 2 只候补，进阶 10 的两场各 5 只也凑得齐。
    /// 至于「同角色不复用」「两场不重复」这些约束，下面的 ⑥/② 遍会自动让步（极端情况才降级）。
    /// </summary>
    internal static int PlayersPerFight() => Math.Clamp(PlayerCount(), 1, MaxPlayersPerFight);

    private static bool _loggedSix;

    /// <summary>6 / 7 人联机时打一行，方便一眼确认走的是 6 只 / 7 只那条路。</summary>
    private static void NoteSixBosses(int need)
    {
        if (need < 6 || _loggedSix) return;
        _loggedSix = true;
        try
        {
            if (need >= 7)
            {
                Logger.Log($"[CharBoss] 7 人联机（观者 mod + 蕾忍 mod 都可用）⇒ 这一场要上 **{need} 只** Boss" +
                           "（多出来的两个角色 = 观者 + 蕾忍；站位 = 6 只那张表 + 第一行最右再加一格）");
            }
            else
            {
                Logger.Log($"[CharBoss] 6 人联机（观者 / 蕾忍 mod 之一可用）⇒ 这一场要上 **{need} 只** Boss" +
                           "（第 6 个角色用那个 mod 的角色；站位走 6 只的「平行四边形 3 行 2 列」）");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 生成某一幕某一场的阵容（Boss 标识数组，`[0]` = 站位/行动里的第 1 只，也就是**主 Boss**）。
    ///
    /// ★ 2026-11-05（用户口径，两轮澄清后的最终版）：
    ///   1. Boss **只按层数分**，同一个角色的几个设计**完全平权**，只在**角色内部**排号
    ///      （猎人 1 号刀猎 / 2 号炼药猎；故障 1~3 号能力机 / 事件机 / 状态机）；
    ///   2. **同一场战斗里，每个角色最多出现一只** —— 不会同时出刀猎和炼药猎
    ///      （`_ = 0` 那句用户原话：「多人时同一场战斗每个角色还是最多只能出现一个」）；
    ///   3. **主 Boss 的角色整局不重复**（跨幕 + 本幕前面各场都不重复）；
    ///   4. 只数 = 玩家数；进阶 10 同一幕的两场之间不复用同一个 Key。
    ///
    /// 做法：先把候补**按角色分桶**（每桶 = 该角色在本幕的若干编号），
    /// 角色次序与桶内编号都用「本局种子 + 幕 + 场」派生的确定性次序（<see cref="RankOf"/>）
    /// ⇒ 同种子结果固定、联机两端一致。
    /// </summary>
    /// <summary>
    /// 名册里只留下指定角色的那些 Key（保持原顺序）。**临时开关 `VideoPromoPin` 专用**
    /// （前两幕只留 战/机/骨/储）。滤空了就原样返回 —— 宁可什么都不动也别把候补抽干。
    /// </summary>
    private static string[] OnlyCharacters(string[] roster, int[] characters)
    {
        try
        {
            var keep = new HashSet<int>(characters);
            var list = new List<string>(roster.Length);
            foreach (var key in roster)
            {
                if (keep.Contains(BossKeys.CharacterOf(key))) list.Add(key);
            }
            return list.Count > 0 ? list.ToArray() : roster;
        }
        catch { return roster; }
    }

    /// <summary>「塔罗愚」的 Key（愚者只有这一只 Boss，第三幕 1 号）。</summary>
    private const string FoolKey = "FOOL_TAROT";

    /// <summary>
    /// **「塔罗愚」的频率闸**（用户 2026-12-23：「减少塔罗愚的出现频率，减少到现在的三分之一左右」）。
    ///
    /// 原来的频率 = 「它在候补里、并且按种子排到本场第一个」的概率（约 1/角色数）。
    /// 现在多抽一次签：`RankOf(种子, 幕, 场, "#fool_frequency_roll") % 3 == 0` 才让它留在候补里
    /// ⇒ 出现概率正好是原来的 **1/3 左右**（3 局里约 1 局）。
    /// 抽签完全由 `RankOf`（本局种子派生）决定 ⇒ **联机两端同一结果**，不影响确定性。
    /// ⚠ 主 Boss 表和搭子表都滤（当搭子同样算「出现」）。
    /// ⚠ 滤掉之后剩下的**角色数**若不够凑齐本场 Boss 数（`need`），就**不滤**——
    ///   宁可让塔罗愚出现，也不能少一只 Boss（那是更严重的 bug）。
    /// </summary>
    private static string[] ApplyFoolFrequency(string[] roster, int act, int fight, int need)
    {
        try
        {
            if (roster == null || roster.Length == 0) return roster ?? Array.Empty<string>();
            bool hasFool = false;
            for (int i = 0; i < roster.Length; i++)
            {
                if (roster[i] == FoolKey) { hasFool = true; break; }
            }
            if (!hasFool) return roster;
            if (FoolFrequencyRoll(act, fight)) return roster;      // 抽中（约 1/3）⇒ 照常出现

            var kept = new List<string>(roster.Length);
            foreach (var key in roster)
            {
                if (key != FoolKey) kept.Add(key);
            }
            var chars = new HashSet<int>();
            foreach (var key in kept)
            {
                int ch = BossKeys.CharacterOf(key);
                if (ch >= 0) chars.Add(ch);
            }
            if (chars.Count < need) return roster;                 // 剔了不够凑 ⇒ 保留
            Logger.Log($"[CharBoss] 塔罗愚频率闸：第 {act + 1} 层第 {fight + 1} 场这次没抽中（1/3 才出现）" +
                       $"⇒ 本轮候补里去掉 {FoolKey}（剩 {kept.Count} 条 / {chars.Count} 个角色）");
            return kept.ToArray();
        }
        catch { return roster; }
    }

    /// <summary>这一次（本局种子, 幕, 场）塔罗愚抽中了吗 —— 约 1/3（`% 3 == 0`）。</summary>
    private static bool FoolFrequencyRoll(int act, int fight)
        => RankOf(act, fight, "#fool_frequency_roll") % 3UL == 0UL;

    private static string[] Build(int act, int fight)
    {
        int need = PlayersPerFight();
        NoteSixBosses(need);

        // ★ v0.2.453（A2 改成「每张地图的 Boss 勾选」）：
        //   · **主 Boss** 从「房主勾选过的候补」里抽；
        //   · **搭子**（第 2、3 只）**永远从整张候补表**抽 —— 搭子一旦掺进各机自己的配置文件，
        //     两端就会算出不同阵容 ⇒ 又是不不同步。单人局只有 1 只 Boss，勾选照样 100% 生效。
        // ★ v0.2.503（玩家实测的不同步，两端日志一对比就实锤）：
        //   房主 `※本机生成※ … → 怪物 2 只 [IRONCLAD_BOSS,REGENT_BOSS]`，
        //   客人 `→ 怪物 3 只 [REGENT_BOSS,IRONCLAD_BOSS,NECROBINDER_BOSS]`。
        //   原因：**多人时主 Boss 的候选表也读「本机勾选」**（房主挑过勾 ⇒ 某个角色一只都不剩），
        //   而客人按规则不读本机勾选、永远拿整张表 ⇒ 两端阵容长度都不一样 ⇒ 轮次 1 立刻分叉。
        //   修法：**多人局（≥2 名玩家）一律用整张花名册**（房主的勾选只影响单人局）。
        //
        // ★★ v0.2.535（用户 2026-11-09：「多人时所有 boss 都只用房主勾选的」）：
        //   上面那条「多人一律用整张花名册」让勾选在多人里**完全失效**（用户：「那这勾不勾没啥区别」）。
        //   现在房主通过 BaseLib 的自定义网络消息把 pickset 广播给所有客人（见 `Core/BossPicksSync.cs`），
        //   两端拿到**同一套**候选 ⇒ 主 Boss 与搭子**都**按房主勾选来抽，仍然是确定性纯函数。
        //   客人还没收到消息时 `AvailableFor` 返回整张表（旧行为，不会算错也不会卡住），
        //   收到后会清缓存重算。
        bool multiplayer = false;
        try { multiplayer = Core.MultiBossPlan.WantsSecondBoss(out int mpPlayers) && mpPlayers >= 2; }
        catch { multiplayer = false; }

        // 这一场对应的**地图 id**（按幕取，避免「预告第 2、3 幕时却读了当前幕的地图」）
        string? mapEntry = null;
        try { mapEntry = Core.BossSelection.MapEntryOfAct(act); } catch { mapEntry = null; }

        var mainRoster = Core.BossSelection.AvailableFor(act, mapEntry);
        var partnerRoster = mainRoster;      // v0.2.535：搭子也用同一套（房主勾选 / 单人勾选 / 未收到时的整张表）

        // ★★ 临时（录宣传视频）：前两幕只留 战/机/骨/储 —— 把静默猎手与观者从候补里剔掉。
        if (VideoPromoPin && act <= 1)
        {
            var filtered = OnlyCharacters(mainRoster, VideoPromoEarlyChars);
            mainRoster = filtered;
            partnerRoster = filtered;
        }

        // ★★ v0.2.1562（用户 2026-12-23：「减少塔罗愚的出现频率，减少到现在的三分之一左右」）：
        //   塔罗愚（`FOOL_TAROT` —— 愚者只有这一只 Boss、只在第三幕）用**确定性抽签**过滤：
        //   每 (种子, 幕, 场) 抽一次（`RankOf` 派生 ⇒ 两端抽到同一个结果，联机确定性不受影响），
        //   **只有 1/3 抽中才让它进候补** ⇒ 出现频率降到原来的约 1/3。
        //   ⚠ 主 Boss 与搭子两张表都滤（当搭子也算「出现」）；滤完若剩下的角色数不够凑齐本场 Boss 数就不滤。
        mainRoster = ApplyFoolFrequency(mainRoster, act, fight, need);
        partnerRoster = ApplyFoolFrequency(partnerRoster, act, fight, need);

        // ② 本幕前面那几场已经上过的 Key 全部排除（进阶 10 的两场：任何 Boss 都不重复）
        var usedInThisAct = new HashSet<string>(StringComparer.Ordinal);
        for (int earlier = 0; earlier < fight; earlier++)
        {
            foreach (var key in For(act, earlier)) usedInThisAct.Add(key);
        }

        // ③ 主 Boss 的角色整局不重复：前面各幕的主 Boss + 本幕前面各场的主 Boss
        var mainTaken = MainCharactersBefore(act);
        for (int earlier = 0; earlier < fight; earlier++)
        {
            try
            {
                var prev = For(act, earlier);
                if (prev.Length > 0)
                {
                    int ch = BossKeys.CharacterOf(prev[0]);
                    if (ch >= 0) mainTaken.Add(ch);
                }
            }
            catch { /* 算不出来就少避一个，不影响确定性 */ }
        }

        // 按角色分桶：主 Boss 用「勾选过的候补」，搭子用整张候补表（两套桶，规则完全一样）
        var (characters, buckets) = Bucketize(act, fight, mainRoster, usedInThisAct);
        var (partnerChars, partnerBuckets) = Bucketize(act, fight, partnerRoster, usedInThisAct);

        var picked = new List<string>(need);

        // ④（**临时**开关，默认 null）二层第 1 场把某个 Key 钉到主位
        //
        // ★★ v0.2.1271（用户 2026-12-15 录宣传视频）：`VideoPromoPin` 打开时第三幕两场分别钉
        //   华丽猎 / 神格观。**不管勾选/名册里有没有它都钉**（这是临时的强制开关，用户就是要它一定出现），
        //   但神格观要观者 mod 才存在 ⇒ 先看 `RosterFor(2)` 里有没有它，没有就退回随机。
        string? pinnedMain = null;
        string pinnedWhy = string.Empty;
        if (VideoPromoPin && act >= 2)
        {
            string want = fight <= 0 ? VideoPromoAct3Main[0] : VideoPromoAct3Main[1];
            bool available = true;
            if (want == "WATCHER_DIVINITY")
            {
                // 观者 Boss 只在装了观者 mod 时才进候补表（`BossKeys.RosterFor` 里按运行期探测过滤）
                available = Array.IndexOf(BossKeys.RosterFor(2), want) >= 0;
                if (!available)
                {
                    Logger.Log("[CharBoss] 宣传视频固定：没装观者 mod（候补里没有神格观）⇒ 第 3 层第 2 场仍按随机");
                }
            }
            if (available)
            {
                pinnedMain = want;
                pinnedWhy = "录宣传视频：3 层第 " + (fight <= 0 ? "1" : "2") + " 场";
            }
        }
        else if (TempPinnedMain != null)
        {
            // ★★★ 临时（用户 2026-12-23：「我要测试一下 boss。暂时做如下更改：一层正常随机，
            //   2 层固定为姆忍，3 层固定为嘉豪忍和根除骨（进阶 10）。随时做好撤销准备」）：
            //   **撤销 = 把 `TempPinnedMain` 那一行改成 `null`（或整个表清空）**，其它什么都不用动。
            int ta = Math.Max(0, Math.Min(act, TempPinnedMain.GetLength(0) - 1));
            int tf = Math.Max(0, Math.Min(fight, TempPinnedMain.GetLength(1) - 1));
            string? want = TempPinnedMain[ta, tf];
            if (!string.IsNullOrEmpty(want))
            {
                bool available = true;
                if (want!.StartsWith("WATCHER_", StringComparison.Ordinal))
                {
                    available = Array.IndexOf(BossKeys.RosterFor(act), want) >= 0;
                }
                if (available)
                {
                    pinnedMain = want;
                    pinnedWhy = $"临时测试固定（第 {act + 1} 层第 {fight + 1} 场，撤销：BossLineups.TempPinnedMain = null）";
                }
            }
        }
        else if (act == 1 && fight == 0 && ForcedMainBossAct2 != null)
        {
            pinnedMain = ForcedMainBossAct2;
            pinnedWhy = "二层临时固定";
        }

        if (pinnedMain != null && !usedInThisAct.Contains(pinnedMain))
        {
            int forcedCh = BossKeys.CharacterOf(pinnedMain);
            if (forcedCh >= 0)
            {
                if (buckets.TryGetValue(forcedCh, out var fb)) fb.Remove(pinnedMain);
                characters.Remove(forcedCh);
                picked.Add(pinnedMain);
                Logger.Log($"[CharBoss] 第 {act + 1} 层第 {fight + 1} 场 Boss 已**临时固定**为 " +
                           $"{BossKeys.LabelOf(pinnedMain)}（{pinnedWhy}；" +
                           "把 BossLineups.VideoPromoPin 改成 false 即可恢复随机）");
            }
        }

        // ⑤ 主 Boss：角色整局没当过主 Boss 的优先
        if (picked.Count == 0)
        {
            int mainIdx = -1;
            for (int i = 0; i < characters.Count; i++)
            {
                if (mainTaken.Contains(characters[i])) continue;
                mainIdx = i;
                break;
            }
            if (mainIdx < 0 && characters.Count > 0) mainIdx = 0;   // 避不开就让步
            if (mainIdx >= 0)
            {
                int ch = characters[mainIdx];
                picked.Add(buckets[ch][0]);
                characters.RemoveAt(mainIdx);
                if (mainTaken.Count > 0)
                {
                    Logger.Log($"[CharBoss] 第 {act + 1} 层第 {fight + 1} 场主 Boss = {BossKeys.LabelOf(picked[0])}" +
                               $"（避开了本局已当过主 Boss 的角色下标：{string.Join('/', mainTaken)}）");
                }
            }
        }

        // ⑥ 搭子：**每个角色最多一只** ⇒ 从**整张候补表**的桶里取 1 号键（桶内已按种子排好）。
        //
        // ★★ v0.2.526（玩家 2026-11-09 上报的多人不同步，`mod_log (25).txt`）：
        //   这里**不再**去读「同步遭遇」里的主角色（原来的 `SyncedMainCharacter`）——
        //   那个值来自 `act.BossEncounter` / `act.SecondBossEncounter`，而这两个 getter
        //   我们自己的补丁会「按当前版本重算」，且**客人端不写同步状态、房主端会写**
        //   ⇒ 同一时刻两端读到的可能不同 ⇒ 主角色判错 ⇒ 搭子没有跳过主角色 ⇒
        //   阵容里出现**同一只 Boss 两次**。实测日志（同一名玩家、v0.2.513）：
        //     第 2 层第 1 场阵容 … [故障 2 号（DEFECT_RAINBOW） | 故障 2 号（DEFECT_RAINBOW）]
        //     第 3 层第 1 场阵容 … [猎人 1 号（SILENT_SHIV）  | 猎人 1 号（SILENT_SHIV）]
        //   而 `MultiBossPlan.PartnersForWithKeys` 会跳过「与我同 Key」的条目
        //   ⇒ **2 人局只出 1 只 Boss**，一人有锁定图标、另一人 0 个；
        //   更糟的是两端一旦在这一步分叉，就是「房主 2 只 / 客人 1 只」那种轮次 1 校验和不同步。
        //   ⇒ 现在阵容**只由（种子, 幕, 场）决定**：主角色直接用本机刚抽中的那只
        //     （它本身就是种子派生的、两端必然一致），同步值只用来打诊断日志。
        int mainChar = picked.Count > 0 ? BossKeys.CharacterOf(picked[0]) : -1;

        try
        {
            int syncedCh = SyncedMainCharacter(act, fight, -1);
            if (syncedCh >= 0 && mainChar >= 0 && syncedCh != mainChar)
            {
                Logger.Log($"[CharBoss] ⚠ 阵容自检：第 {act + 1} 层第 {fight + 1} 场「同步遭遇的主角色」={syncedCh}、" +
                           $"「本机抽到的主角色」={mainChar} ⇒ **以本机为准**" +
                           "（同步值只用于诊断，不再参与排阵容；以前它会让我们把同一只 Boss 排两次）");
            }
        }
        catch { /* 纯诊断 */ }

        var takenKeys = new HashSet<string>(picked, StringComparer.Ordinal);
        foreach (var ch in partnerChars)
        {
            if (picked.Count >= need) break;
            if (ch == mainChar) continue;
            var bucket = partnerBuckets[ch];
            if (bucket.Count == 0) continue;
            // 同一个 Key 绝不重复 —— 重复会让「只数 = 玩家数」直接落空（见上面的注释）
            string? choice = null;
            foreach (var candidate in bucket)
            {
                if (takenKeys.Contains(candidate)) continue;
                choice = candidate;
                break;
            }
            if (choice == null) continue;
            takenKeys.Add(choice);
            picked.Add(choice);
        }

        // ★ v0.2.894（玩家 2026-11-22 截图：「3 人局怎么就 2 个 boss（本机是客机）」，日志实证：
        //   `多人(3 人)：这一幕同时上 2 只 Boss —— 我=REGENT_CHOICE，伙伴=DEFECT_STATUS=DEFECT_BOSS`
        //   `※本机生成※ REGENT_CHOICE_BOSS_ENCOUNTER → 怪物 2 只`）：
        //   ⑥ 那遍是「**每个角色最多一只**」，某个角色的桶被 `usedInThisAct` 清空、
        //   或它唯一那个 Key 已经被 `takenKeys` 占掉时，那一格就永久丢了 ⇒ 场上 Boss 数 < 玩家数。
        //   这里补一遍**放宽角色去重**（仍然不重复 Key）：先排除与主 Boss 同角色，还差才允许同角色。
        //   硬规则是「Boss 数 = 玩家数」，宁可同角色也不能少一只。
        if (picked.Count < need)
        {
            for (int pass = 0; pass < 2 && picked.Count < need; pass++)
            {
                foreach (var ch in partnerChars)
                {
                    if (picked.Count >= need) break;
                    if (pass == 0 && ch == mainChar) continue;      // 第一遍仍避开主 Boss 的角色
                    if (!partnerBuckets.TryGetValue(ch, out var bucket2) || bucket2.Count == 0) continue;
                    foreach (var candidate in bucket2)
                    {
                        if (takenKeys.Contains(candidate)) continue;
                        takenKeys.Add(candidate);
                        picked.Add(candidate);
                        Logger.Log($"[CharBoss] 阵容补齐：第 {act + 1} 层第 {fight + 1} 场少一只 ⇒ " +
                                   $"补上「{BossKeys.LabelOf(candidate)}」" +
                                   (pass == 1 ? "（已放宽角色去重）" : "") +
                                   "——宁可同角色也不能少于玩家数");
                        break;
                    }
                }
            }
        }
        if (picked.Count == 0) return Fallback(act);

        // ★ v0.2.585（5 人联机）：`need >= 5` 时补一条**构成自检** ——
        //   用户口径是「5 个 boss 分别是那 5 个原版角色，不重复也不少」。
        //   规则上 ⑥ 那遍「每个角色最多一只、逐角色各取一只」本来就是这个结果，
        //   但换阵容 / 进阶 10 第二场 / 某个角色候补被 `usedInThisAct` 清空时会降级 ⇒ 这里喊出来，
        //   免得又出现「场上两只猎人、没有故障机器人」这种只有实机才看得见的问题。
        if (need >= 5)
        {
            var chars = new List<int>(picked.Count);
            foreach (var key in picked)
            {
                int ch = BossKeys.CharacterOf(key);
                if (ch >= 0) chars.Add(ch);
            }
            int distinct = chars.Distinct().Count();
            string detail = string.Join(", ", picked);
            if (picked.Count < need || distinct != picked.Count)
            {
                Logger.Log($"[CharBoss] ⚠ 5 人局阵容不完整：想要 {need} 只、实得 {picked.Count} 只，" +
                           $"角色去重后 {distinct} 个 ⇒ [{detail}]" +
                           "（正常应是 5 个角色各一只 ⇒ 检查各幕候补 / usedInThisAct 是否把某角色清空了）");
            }
            else
            {
                Logger.Log($"[CharBoss] {need} 人局阵容构成自检通过：{picked.Count} 只、{distinct} 个角色各一只 ⇒ [{detail}]");
            }
        }
        return picked.ToArray();
    }

    /// <summary>
    /// 把一张候补表按**角色**分桶（v0.2.453 抽出来的：主 Boss 与搭子各用一张表）。
    /// 返回角色列表（登场次序由种子派生）+ 每个角色自己的 Key 桶（桶内也按种子排好）；
    /// 空桶（本幕这一场已经没得选）直接踢掉。
    /// </summary>
    private static (List<int> Characters, Dictionary<int, List<string>> Buckets)
        Bucketize(int act, int fight, string[] roster, HashSet<string> excluded)
    {
        var characters = new List<int>();
        var buckets = new Dictionary<int, List<string>>();
        foreach (var key in roster)
        {
            int ch = BossKeys.CharacterOf(key);
            if (ch < 0) continue;
            if (!buckets.TryGetValue(ch, out var bucket))
            {
                bucket = new List<string>();
                buckets[ch] = bucket;
                characters.Add(ch);
            }
            if (!excluded.Contains(key)) bucket.Add(key);
        }

        characters.RemoveAll(ch => buckets[ch].Count == 0);
        foreach (var ch in characters)
        {
            var bucket = buckets[ch];
            bucket.Sort((a, b) => RankOf(act, fight, a).CompareTo(RankOf(act, fight, b)));
        }
        characters.Sort((a, b) => RankOf(act, fight, "#char" + a).CompareTo(RankOf(act, fight, "#char" + b)));
        return (characters, buckets);
    }

    /// <summary>
    /// 本场**主 Boss 的角色**，取**同步数据**里的那个（`act.BossEncounter` / `act.SecondBossEncounter`），
    /// 拿不到才退回本机自己抽出来的那个。用途见 `Build` ⑥：搭子要跳过主 Boss 的角色，两端必须跳过同一个。
    /// </summary>
    private static int SyncedMainCharacter(int act, int fight, int fallback)
    {
        try
        {
            var actModel = MultiBossPlan.RunStateOrNull()?.Act;
            if (actModel == null) return fallback;
            // ★★ v0.2.515：这里**必须读存档里的原值**，不能走 `actModel.SecondBossEncounter` ——
            //   那个 getter 被 `SecondBossEncounterGetPatch` 改成了「按当前版本重算」，
            //   而重算会回来调 `For(act, 1)`，我们正处在 `Build(act,1)` 里面 ⇒ 无限递归（崩溃）。
            //   原值在 `act._rooms.Boss / .SecondBoss`（反射读，见 `RawBossEncounters`）。
            var (rawBoss, rawSecond) = RawBossEncounters(actModel);
            var encounter = fight <= 0
                ? (rawBoss ?? actModel.BossEncounter)
                : (rawSecond ?? actModel.SecondBossEncounter);
            int ch = BossKeys.CharacterOf(BossKeys.KeyOfEncounter(encounter));
            return ch >= 0 ? ch : fallback;
        }
        catch { return fallback; }
    }

    private static System.Reflection.FieldInfo? _roomsField2;
    private static System.Reflection.PropertyInfo? _roomBossProp;
    private static System.Reflection.PropertyInfo? _roomSecondProp;
    private static bool _roomsSearched2;

    /// <summary>反射读 `act._rooms.Boss / .SecondBoss`（**绕过**我们自己的 getter 补丁）。</summary>
    private static (MegaCrit.Sts2.Core.Models.EncounterModel? Boss,
                    MegaCrit.Sts2.Core.Models.EncounterModel? Second) RawBossEncounters(
                    MegaCrit.Sts2.Core.Models.ActModel act)
    {
        try
        {
            if (!_roomsSearched2)
            {
                _roomsSearched2 = true;
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                _roomsField2 = typeof(MegaCrit.Sts2.Core.Models.ActModel).GetField("_rooms", flags);
                var roomSet = typeof(MegaCrit.Sts2.Core.Rooms.RoomSet);
                _roomBossProp = roomSet.GetProperty("Boss", flags);
                _roomSecondProp = roomSet.GetProperty("SecondBoss", flags);
                if (_roomsField2 == null || _roomBossProp == null || _roomSecondProp == null)
                    Logger.Log("[CharBoss] 读不到 RoomSet.Boss/SecondBoss（阵容主角色改用补丁后的 getter，已加重入保护）");
            }
            if (_roomsField2 == null || _roomBossProp == null || _roomSecondProp == null) return (null, null);
            var rooms = _roomsField2.GetValue(act);
            if (rooms == null) return (null, null);
            return (_roomBossProp.GetValue(rooms) as MegaCrit.Sts2.Core.Models.EncounterModel,
                    _roomSecondProp.GetValue(rooms) as MegaCrit.Sts2.Core.Models.EncounterModel);
        }
        catch { return (null, null); }
    }
    /// <summary>Key 的确定性排序权重（同种子下固定）。</summary>
    private static ulong RankOf(int act, int fight, string key)
    {
        ulong seed = CurrentSeed();
        ulong h = unchecked(seed * 6364136223846793005UL
                            + (ulong)(act + 7) * 1442695040888963407UL
                            + (ulong)(fight + 3) * 2862933555777941757UL
                            + (ulong)(key.Length + 1) * 0x9E3779B97F4A7C15UL);
        foreach (char c in key)
        {
            h = unchecked((h ^ c) * 1099511628211UL);
        }
        h ^= h >> 33;
        h *= 0xff51afd7ed558ccdUL;
        h ^= h >> 33;
        return h;
    }

    /// <summary>拿不到 RunState 时的保底（就是改动前那套固定表，别让整局起不来）。</summary>
    private static string[] Fallback(int act)
        => act >= 2 ? new[] { "NECROBINDER_ERADICATE", "REGENT_COLORLESS" } : new[] { BossSelection.AvailableFor(act)[0] };

    /// <summary>
    /// 在「第 act 幕」之前各幕的**主 Boss 角色**（用户 2026-11-05 重申的规则：
    /// 「主 boss 仍然整局不重复」⇒ 每一幕的主 Boss 角色都要避开这些）。
    /// </summary>
    private static HashSet<int> MainCharactersBefore(int act)
    {
        var used = new HashSet<int>();
        for (int earlier = 0; earlier < act; earlier++)
        {
            try
            {
                var lineup = For(earlier, 0);
                if (lineup.Length > 0)
                {
                    int ch = BossKeys.CharacterOf(lineup[0]);
                    if (ch >= 0) used.Add(ch);
                }
            }
            catch { /* 单幕算不出来就少避一个，不影响确定性 */ }
        }
        return used;
    }

    /// <summary>
    /// 给「第二场主 Boss 和第一场同角色」这种情况换一只**别的角色**的 Boss（**确定性**：按 RankOf 排）。
    ///
    /// 为什么还要它（用户 2026-11-05 重申「主 Boss 整局不重复」）：单人进阶 10 的三层，
    /// 地图预告是「静默猎手 + 亡灵契约师」，但中途更新过一版 mod —— 第一场的 Boss 早已写进存档，
    /// 而 `SecondBossEncounter` 的读取兜底（`SecondBossEncounterGetPatch`）**每次读取都用当前版本重算**，
    /// 重算出来的第二场可能又落回同一个角色 ⇒ 两场主 Boss 同角色。
    /// 所以这里以**存档里真实的第一场 Boss** 为准，同角色就换一只（排除本场已经排好的那几只）。
    ///
    /// ⚠ 只换**主位**，且换到的一定是**别的角色**（同角色在场最多一只这条不能破）。
    /// </summary>
    /// <param name="avoidCharacter">要避开的角色下标（第一场主 Boss 的角色）。</param>
    /// <param name="excluded">这一场已经排上的 Key（主 Boss 自己 + 搭子），不能重复选。</param>
    internal static string? AlternativeMainKey(int act, int fight, int avoidCharacter, IEnumerable<string>? excluded)
    {
        try
        {
            var skip = new HashSet<string>(StringComparer.Ordinal);
            // 本场已经排上的那几只 ⇒ 它们的**角色**也不能再被选（同场每角色最多一只）
            var skipChars = new HashSet<int>();
            if (excluded != null)
            {
                foreach (var k in excluded)
                {
                    skip.Add(k);
                    int c = BossKeys.CharacterOf(k);
                    if (c >= 0) skipChars.Add(c);
                }
            }

            var pool = new List<string>();
            foreach (var key in BossSelection.AvailableFor(act))    // v0.2.453：换上主 Boss 也要听 A2 的勾选
            {
                if (skip.Contains(key)) continue;
                int ch = BossKeys.CharacterOf(key);
                if (ch < 0 || ch == avoidCharacter) continue;
                if (skipChars.Contains(ch)) continue;
                pool.Add(key);
            }
            if (pool.Count == 0) return null;

            pool.Sort((a, b) => RankOf(act, fight, a).CompareTo(RankOf(act, fight, b)));
            return pool[0];
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 换主 Boss 失败: " + e.Message);
            return null;
        }
    }
    /// <summary>本局玩家数（拿不到就按单人算）。</summary>
    /// <summary>
    /// 三层**静默猎手的档位设计**是不是「炼药猎」（用户 2026-10-25：刀猎 / 炼药猎 **50/50**）。
    ///
    /// 只用「本局种子 + salt」算 ⇒ 同一个种子结果固定、联机两端一致（和阵容那套一样）。
    /// 刀猎的档位是 `(1, 2)`：`Roll(2, 41, 2) == 1` 就是炼药猎。
    /// ⚠ 这一条只用来**决定阵容里放哪个遭遇**（`CharBossEncounters.TierEncounterFor`）；
    /// 「这一场用哪套设计」请看 <see cref="BrewerActive"/>（以房间遭遇为准，控制台点名时才不会被种子覆盖）。
    /// </summary>
    internal static bool SilentBrewerAt3()
    {
        try
        {
            return Roll(2, 41, 2) == 1;
        }
        catch { return false; }
    }

    /// <summary>
    /// **这一场战斗实际用哪套三层静默猎手设计**（炼药猎 or 刀猎）。
    ///
    /// 用户 2026-10-25 实测问题：控制台 `fight SILENT_BREWER_BOSS_ENCOUNTER` 打出来的是**刀猎**
    /// —— 因为设计只看了种子（种子判给刀猎），和房间遭遇无关。
    /// 现在改成：**战斗内以房间遭遇为准**（遭遇是炼药猎 ⇒ 用炼药猎那套卡组/剧本/药水），
    /// 只有在拿不到遭遇时（战斗外、开局自检 dump）才退回按种子算。结果由 <see cref="Latched"/> 本场锁定。
    /// </summary>
    /// <summary>
    /// 三层观者的第二套设计「**Ω观**」（设计 Key `WATCHER_OMEGA`，用户 2026-11-16）。
    ///
    /// 判据只看「本场遭遇是谁」：两只观者各有自己的遭遇类
    /// （`WATCHER_DIVINITY_BOSS_ENCOUNTER` / `WATCHER_OMEGA_BOSS_ENCOUNTER`），
    /// 而造怪时 `WatcherOmegaBoss` 还会把 `SpawnVariantKey` / `PinnedVariantKey` 钉成 `WATCHER_OMEGA`
    /// ⇒ 这里不需要（也不该）有按种子的 50/50 兜底：认不出就明确「不是 Ω观」。
    /// </summary>
    internal static bool WatcherOmegaActive() => Latched("WATCHER_OMEGA", ComputeWatcherOmega);

    /// <summary>
    /// **二层 1 号「印牌观」这套设计**（设计 Key `WATCHER_CREATE`，用户 2026-11-16）。
    ///
    /// 与 Ω观 同一套判据：只看「本场遭遇是谁」—— 印牌观有自己专属的遭遇
    /// （`WATCHER_CREATE_BOSS_ENCOUNTER`），造怪时 `WatcherCreateBoss` 还会把
    /// `SpawnVariantKey` / `PinnedVariantKey` 钉成 `WATCHER_CREATE` ⇒ 认不出就明确「不是印牌观」，
    /// **不按种子 50/50 兜底**（否则控制台点名 / 读档会串到别的观者设计上）。
    /// </summary>
    internal static bool WatcherCreateActive() => Latched("WATCHER_CREATE", ComputeWatcherCreate);

    private static (bool Value, bool Decisive) ComputeWatcherCreate()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_CREATE_BOSS_ENCOUNTER") return (true, true);
                if (entry.StartsWith("WATCHER_", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 往下走 */ }
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_CREATE", StringComparison.Ordinal)) return (true, true);
            }
        }
        catch { /* 忽略 */ }
        return (false, false);
    }

    /// <summary>
    /// **二层 2 号「保留观」这套设计**（设计 Key `WATCHER_RETAIN`，用户 2026-11-17）。
    ///
    /// 与印牌观同层（都是 `ExtraVariants[1]`），判据同样只看「本场遭遇是谁」：
    /// 保留观有自己专属的遭遇（`WATCHER_RETAIN_BOSS_ENCOUNTER`），造怪时 `WatcherRetainBoss`
    /// 会把 `SpawnVariantKey` / `PinnedVariantKey` 钉成 `WATCHER_RETAIN` ⇒ 认不出就明确「不是保留观」。
    /// </summary>
    internal static bool WatcherRetainActive() => Latched("WATCHER_RETAIN", ComputeWatcherRetain);

    private static (bool Value, bool Decisive) ComputeWatcherRetain()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_RETAIN_BOSS_ENCOUNTER") return (true, true);
                if (entry.StartsWith("WATCHER_", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 往下走 */ }
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_RETAIN", StringComparison.Ordinal)) return (true, true);
            }
        }
        catch { /* 忽略 */ }
        return (false, false);
    }

    /// <summary>
    /// **一层 1 号「预见观」这套设计**（设计 Key `WATCHER_FORESIGHT`，用户 2026-11-17）。
    ///
    /// 判据与其它观者设计同一套：只看「本场遭遇是谁」—— 预见观有自己专属的遭遇
    /// （`WATCHER_FORESIGHT_BOSS_ENCOUNTER`），造怪时 `WatcherForesightBoss` 会把
    /// `SpawnVariantKey` / `PinnedVariantKey` 钉成 `WATCHER_FORESIGHT`；认不出就明确「不是预见观」。
    /// </summary>
    /// <summary>
    /// **三层 3 号「红蓝观」这套设计**（设计 Key `WATCHER_RUSHDOWN` = 猛虎下山，用户 2026-11-18）。
    /// 与神格观 / Ω观同一个 `Def.Key` ⇒ 只能用「本场遭遇 / 钉死的变体 key」判定，
    /// 认不出就明确「不是红蓝观」（别抢别人的特殊效果与说明框位置）。
    /// </summary>
    internal static bool WatcherRushdownActive() => Latched("WATCHER_RUSHDOWN", ComputeWatcherRushdown);

    private static (bool Value, bool Decisive) ComputeWatcherRushdown()
    {
        // ① **先看场上那只怪钉死的变体 key**（最可靠：造怪时 `WatcherRushdownBoss` 就把
        //    `PinnedVariantKey` 钉成 `WATCHER_RUSHDOWN`）。以前这条排在最后，而且兜底返回
        //    `(false, true)`（= 决断为「不是」）⇒ 第一次太早判定就把 false **锁死**，
        //    于是特殊效果「节制」根本没被挂到她身上（用户 2026-11-18：「特殊效果没有正确计数」
        //    以及「不惧妖邪不进平静」——那条闸门也要看身上有没有「节制」）。
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_RUSHDOWN", StringComparison.Ordinal)) return (true, true);
                if (!string.IsNullOrEmpty(pinned) && pinned.StartsWith("WATCHER", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 继续往下 */ }

        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_RUSHDOWN_BOSS_ENCOUNTER") return (true, true);
                if (entry.StartsWith("WATCHER_", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 继续往下 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "WATCHER_RUSHDOWN") return (true, true);
                    if (k.StartsWith("WATCHER", StringComparison.Ordinal)) return (false, true);
                }
            }
        }
        catch { /* 继续 */ }

        // ⚠ 什么都不知道 ⇒ **不决断**（别把 false 锁死）
        return (false, false);
    }

    /// <summary>
    /// **一层 2 号「疾风观」这套设计**（设计 Key `WATCHER_FLURRY` = 疾风连击，用户 2026-11-23）。
    /// 与预见观同幕 ⇒ 判据只能是「本场遭遇 / 钉死的变体 key」。
    /// </summary>
    internal static bool WatcherFlurryActive() => Latched("WATCHER_FLURRY", ComputeWatcherFlurry);

    private static (bool Value, bool Decisive) ComputeWatcherFlurry()
    {
        // ① 先看场上那只怪钉死的变体 key（造怪时 `WatcherFlurryBoss` 就钉成 `WATCHER_FLURRY`）
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_FLURRY", StringComparison.Ordinal)) return (true, true);
            }
        }
        catch { /* 继续往下 */ }

        // ② 再看房间遭遇
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_FLURRY_BOSS_ENCOUNTER") return (true, true);
                if (entry.StartsWith("WATCHER_", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 继续往下 */ }

        // ③ 最后看阵容
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "WATCHER_FLURRY") return (true, true);
                    if (k.StartsWith("WATCHER", StringComparison.Ordinal)) return (false, true);
                }
            }
        }
        catch { /* 继续 */ }

        // ⚠ 什么都不知道 ⇒ **不决断**（别把 false 锁死）
        return (false, false);
    }

    internal static bool WatcherForesightActive() => Latched("WATCHER_FORESIGHT", ComputeWatcherForesight);

    private static (bool Value, bool Decisive) ComputeWatcherForesight()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_FORESIGHT_BOSS_ENCOUNTER") return (true, true);
                if (entry.StartsWith("WATCHER_", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 往下走 */ }
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_FORESIGHT", StringComparison.Ordinal)) return (true, true);
            }
        }
        catch { /* 忽略 */ }
        return (false, false);
    }
    private static (bool Value, bool Decisive) ComputeWatcherOmega()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "WATCHER_OMEGA_BOSS_ENCOUNTER") return (true, true);
                if (entry == "WATCHER_DIVINITY_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 往下走 */ }
        // 拿不到遭遇：靠 Boss 身上钉的变体 Key 兜底（`PinnedVariantKey` / `SpawnVariantKey`）
        try
        {
            foreach (var c in MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Enemies
                                ?? (IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature>)Array.Empty<MegaCrit.Sts2.Core.Entities.Creatures.Creature>())
            {
                if (c?.Monster is not Monsters.CharBossMonster boss) continue;
                string? pinned = boss.PinnedVariantKey ?? boss.SpawnVariantKey;
                if (string.Equals(pinned, "WATCHER_OMEGA", StringComparison.Ordinal)) return (true, true);
                if (string.Equals(pinned, "WATCHER_DIVINITY", StringComparison.Ordinal)) return (false, true);
            }
        }
        catch { /* 忽略 */ }
        return (false, true);
    }

    internal static bool BrewerActive() => Latched("SILENT_BREWER", ComputeBrewer);

    private static (bool Value, bool Decisive) ComputeBrewer()
    {
        // ① 当前遭遇直接说明了（主 Boss 是自己的遭遇时最准）
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "SILENT_BREWER_BOSS_ENCOUNTER") return (true, true);
                if (entry == "SILENT_SHIV_BOSS_ENCOUNTER") return (false, true);
                // ★ v0.2.520（用户 2026-11-09：ight SILENT_GRAND_FINALE_BOSS_ENCOUNTER 打成了炼药猎）：
                //   炼药猎是 VariantsByAct[2]，**先于** ExtraVariants[2]（华丽猎）被问到；
                //   以前它遇到新遭遇时 ①② 都不命中，就落到 ③ 按种子随机 ⇒ 一半概率抢走这一场。
                //   现在把新遭遇显式判否，控制台点名就一定是华丽猎。
                if (entry == "SILENT_GRAND_FINALE_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // ② 从**存档里的主 Boss 遭遇**反查这一场阵容（同步数据）
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "SILENT_BREWER") return (true, true);
                    if (k == "SILENT_SHIV") return (false, true);
                    // ★ v0.2.1271：阵容里点名了**华丽猎** ⇒ 明确判否（不然会掉到按种子的 50/50 兜底，
                    //   把这一场抢成炼药猎）。上面那条 `SILENT_GRAND_FINALE_BOSS_ENCOUNTER` 的显式判否
                    //   只在「遭遇已就绪」时生效，地图预告阶段靠的就是这一行。
                    if (k == "SILENT_GRAND_FINALE") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // ③ 种子兜底（不可靠、不锁定，见 Latched 注释）
        return (SilentBrewerAt3(), false);
    }

    /// <summary>
    /// 三层静默猎手的**第三套设计「华丽猎」**（Key `SILENT_GRAND_FINALE`，用户 2026-11-09）。
    /// 判据同 `BrewerActive`：以**房间遭遇**为准（控制台 `fight SILENT_GRAND_FINALE_BOSS_ENCOUNTER`
    /// 点名也才会真的是华丽猎），拿不到遭遇才按种子兜底。
    /// 注意判定顺序：`VariantsByAct[2]`（炼药猎）先问，问不到才轮到 `ExtraVariants[2]` 这一套。
    /// </summary>
    internal static bool GrandFinaleActive() => Latched("SILENT_GRAND_FINALE", ComputeGrandFinale);

    private static (bool Value, bool Decisive) ComputeGrandFinale()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "SILENT_GRAND_FINALE_BOSS_ENCOUNTER") return (true, true);
                if (entry == "SILENT_SHIV_BOSS_ENCOUNTER") return (false, true);
                if (entry == "SILENT_BREWER_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "SILENT_GRAND_FINALE") return (true, true);
                    if (k == "SILENT_SHIV") return (false, true);
                    if (k == "SILENT_BREWER") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // 种子兜底：与炼药猎**错开**（那边用 salt 41，这里用 42，且只在炼药猎判否时才会被问到）
        try { return (Roll(2, 42, 2) == 1, false); } catch { return (false, false); }
    }

    /// <summary>
    /// 二层亡灵契约师的**第二套设计「虚无骨」**（Key `NECROBINDER_ETHEREAL`，用户 2026-11-09）。
    /// 判据与炼药猎/华丽猎同一套：**以房间遭遇为准**（控制台 `fight NECROBINDER_ETHEREAL_BOSS_ENCOUNTER`
    /// 点名也才会真的是虚无骨），拿不到遭遇才按种子兜底（与灵魂骨 50/50）。
    ///
    /// ⚠ 用户 2026-11-09 特别提醒「别和同层的灵魂骨搞串」⇒ 这里把灵魂骨/养手骨/根除骨三个遭遇
    ///   **显式判否**，免得按种子兜底时把别的场次抢走。
    /// </summary>
    internal static bool EtherealActive() => Latched("NECROBINDER_ETHEREAL", ComputeEthereal);

    private static (bool Value, bool Decisive) ComputeEthereal()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "NECROBINDER_ETHEREAL_BOSS_ENCOUNTER") return (true, true);
                if (entry == "NECROBINDER_SOUL_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_FLESH_BOSS_ENCOUNTER") return (false, true);   // 一层血肉骨（用户 2026-11-10）
                if (entry == "NECROBINDER_OSTY_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_ERADICATE_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_DOOM_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "NECROBINDER_ETHEREAL") return (true, true);
                    if (k == "NECROBINDER_SOUL") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // 种子兜底（仅在拿不到遭遇/阵容时才走到这里）：与灵魂骨 50/50
        try { return (Roll(1, 51, 2) == 1, false); } catch { return (false, false); }
    }

    /// <summary>
    /// 第一幕**亡灵契约师**这一档用哪套设计：「灾厄骨」（主，<c>NECROBINDER_DOOM</c>）/
    /// 「**血肉骨**」（用户 2026-11-10，<c>NECROBINDER_FLESH</c>）。
    /// 与虚无骨同一套机制：以**房间遭遇**为准，拿不到遭遇/阵容时才按种子 50/50 兜底。
    /// ⚠ 同层与二层/三层的亡灵契约师遭遇必须**显式判否**，别把别的场次抢走。
    /// </summary>
    internal static bool FleshActive() => Latched("NECROBINDER_FLESH", ComputeFlesh);

    private static (bool Value, bool Decisive) ComputeFlesh()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "NECROBINDER_FLESH_BOSS_ENCOUNTER") return (true, true);
                if (entry == "NECROBINDER_DOOM_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_SOUL_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_ETHEREAL_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_OSTY_BOSS_ENCOUNTER") return (false, true);
                if (entry == "NECROBINDER_ERADICATE_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "NECROBINDER_FLESH") return (true, true);
                    if (k == "NECROBINDER_DOOM") return (false, true);
                    if (k == "NECROBINDER_SOUL") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // 种子兜底：与灾厄骨 50/50
        try { return (Roll(0, 71, 2) == 1, false); } catch { return (false, false); }
    }

    /// <summary>
    /// 三层**铁甲战士**的档位设计是不是「巨石战」（易伤战 / 巨石战 **50/50**）。
    ///
    /// ⚠ **用户 2026-10-27：暂时恒 false** ——「巨石战」先不进正常对局，只能用控制台点名
    ///   （`fight IRONCLAD_BOULDER_BOSS_ENCOUNTER`）。要放回随机池就改成
    ///   `return Roll(2, 43, 2) == 1;`，并把 `BossKeys.RosterFor(2)` 里的 `"IRONCLAD_BOULDER"` 加回去。
    /// </summary>
    internal static bool BoulderAt3()
    {
        // 用户 2026-10-28：巨石战**放进三层正常对局**（与易伤战 50/50，salt 43 与本局种子绑定）
        try { return Roll(2, 43, 2) == 1; }
        catch { return false; }
    }

    /// <summary>
    /// 三层**储君**的档位设计是不是「**辉星储**」（无色储君 / 辉星储 **50/50**，用户 2026-10-28）。
    /// 只用「本局种子 + salt」算 ⇒ 同种子固定、联机两端一致（与刀猎/炼药猎、易伤战/巨石战同一套）。
    /// </summary>
    internal static bool RegentStarAt3()
    {
        try { return Roll(2, 47, 2) == 1; }
        catch { return false; }
    }

    /// <summary>
    /// 「**与原本 Boss 共用匹配池**」（用户 2026-10-29 新增的配置项）里，这一场是不是仍然上
    /// **这张地图原本的（原版）Boss**。
    ///
    /// 语义：开启该配置后，开了替换的地图不再「单纯被替换」，而是从
    /// 「这张地图原本的 Boss」和「这一幕本模组的 Boss」里**随机抽一个**。
    /// 这里只负责那次抽取 —— `true` = 这一场保持原版 Boss，`false` = 换成本模组的角色 Boss
    /// （此时和完全替换一样：主 Boss 是本模组的，Boss 数 = 玩家数）。
    ///
    /// ⚠ 抽取**只用「本局种子 + 幕 + 场」**算 ⇒
    ///   · 同一局里结果固定，**一幕开始（生成房间）时就已经定下来**，
    ///     所以地图预告与实际 Boss 永远一致；
    ///   · 联机两端算出同一个结果（不会不同步）。
    /// </summary>
    internal static bool SharePoolPicksVanilla(int act, int fight)
    {
        // ★★ 临时（录宣传视频）：不许抽到原版 Boss —— 两场都要是我们的（见 `VideoPromoPin`）。
        if (VideoPromoPin) return false;
        try
        {
            // salt 61 专用于「共用匹配池」的抽取；+fight 让同一幕的两场各自抽一次
            return Roll(Math.Clamp(act, 0, 2), 61 + Math.Clamp(fight, 0, 1), 2) == 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// **进阶 10 第三幕固定「一场原本 Boss + 一场角色 Boss」**（用户 2026-10-29 追加，需要混匹开启）。
    ///
    /// 和 <see cref="SharePoolPicksVanilla"/> 的区别：那个是「每场各抽各的」（可能两场都是原版、
    /// 也可能两场都是角色）；这里改成**整幕只抽一次**，两场互补 ⇒ 一定是一场原版、一场角色。
    ///
    /// 哪一场是原版由种子（salt 63）决定 ⇒ 一幕开始时就定好、联机两端一致、预告 = 实际。
    /// </summary>
    internal static bool Asc10Act3PicksVanilla(int fight)
    {
        // ★★ 临时（录宣传视频）：同上 —— 进阶 10 第三幕「一场原版 + 一场角色」那条规则也先关掉，
        //   否则两场里的某一场会变成原版 Boss（见 `VideoPromoPin`）。
        if (VideoPromoPin) return false;
        try
        {
            bool firstVanilla = Roll(2, 63, 2) == 0;
            return fight <= 0 ? firstVanilla : !firstVanilla;
        }
        catch { return false; }
    }

    /// <summary>
    /// **变体判定「本场锁定」**（用户 2026-10-29 实测：「储君第一回合是辉星储的意图，第二回合就开始打炸弹
    /// （无色储君的剧本）了」）。
    ///
    /// 原因：`BossDefinition.ActiveVariant` 每帧都会去问 `StarRegentActive` 这类委托，而它的判据
    /// 在**战斗刚开始那一小段时间里会变**（`CombatManager` 的 state / `Encounter` 还没就绪）。
    ///
    /// 两道保险：
    ///   1. 判据本身只用**联机同步的数据**（房间遭遇 / 存档里的主 Boss 遭遇 + 由它反推出的那一场阵容），
    ///      最后才退回种子；
    ///   2. **只有「决定性」的答案才会被锁定**（`Decisive = true`）。退回种子得到的答案是**不可靠**的
    ///      （战斗还没开始、遭遇还没写进去时就会走这条路），所以那种答案**不缓存**、下一次调用再算，
    ///      等真数据到了自然就对了。
    ///
    /// ⚠ 2026-10-29 修：以前把种子答案也锁进表里，于是「谁先问谁说了算」——
    /// 两个客户端问的时机不同就会拿到不同剧本 ⇒ 多人**数据不同步**
    /// （`mod_log (12).txt` 里同一秒内 `REGENT_STAR = True` 紧接着 `= False` 就是这个坑）。
    /// </summary>
    private static bool Latched(string key, Func<(bool Value, bool Decisive)> compute)
    {
        object? state = null;
        try { state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState(); }
        catch { state = null; }

        lock (LatchTable)
        {
            if (!ReferenceEquals(state, _latchState))
            {
                bool had = LatchTable.Count > 0;
                _latchState = state;
                LatchTable.Clear();
                if (had)
                {
                    try { Logger.Log("[CharBoss] 变体判定：战斗状态对象变了 ⇒ 锁定清空（换场/新战斗）"); }
                    catch { /* 忽略 */ }
                }
            }
            if (LatchTable.TryGetValue(key, out bool cached)) return cached;

            bool value = false, decisive = false;
            try
            {
                (value, decisive) = compute();
            }
            catch { value = false; decisive = false; }

            if (decisive)
            {
                LatchTable[key] = value;
                try
                {
                    Logger.Log($"[CharBoss] 变体判定（本场锁定）：{key} = {value}" +
                               "（来自同步数据；换场后才会重算）");
                }
                catch { /* 忽略 */ }
            }
            return value;
        }
    }

    /// <summary>
    /// 当前这一场的阵容（**从同步数据推**）：拿存档里的主 Boss 遭遇 → 反查是哪一场的阵容。
    /// 拿不到返回 null。这样「第几场」不再依赖本机记账（`_currentFightAct`），两端一致。
    /// </summary>
    /// <summary>当前这一场的阵容（拿不到就 null）—— 给顶栏头像这类 UI 用。</summary>
    internal static string[]? LineupNow() => CurrentFightLineup();

    /// <summary>
    /// ★ v0.2.1615（用户 2026-12-24）：「**多人时 Boss 战背景 / BGM 取决于玩家进入时锁定起的 Boss**」。
    /// 当前**这一场是第几场**（0 = 本幕第一场，1 = 第三幕第二场）—— 判据与 <see cref="CurrentFightLineup"/> 同源：
    /// 先按**房间遭遇**在阵容里反查，再退回存档里的主 Boss 槽。推不出来返回 -1。
    /// </summary>
    internal static int CurrentFightIndexNow()
    {
        try
        {
            var act = MultiBossPlan.RunStateOrNull()?.Act;
            if (act == null) return -1;
            int actIndex = act.Index;

            string? encKey = BossKeys.KeyOfEncounterEntry(CurrentEncounterEntry());
            if (!string.IsNullOrEmpty(encKey))
            {
                for (int fight = 0; fight < 2; fight++)
                {
                    var lineup = For(actIndex, fight);
                    if (lineup == null || lineup.Length == 0) continue;
                    if (Array.IndexOf(lineup, encKey) >= 0) return fight;
                }
            }

            string? mainKey = BossKeys.KeyOfEncounter(act.BossEncounter);
            if (!string.IsNullOrEmpty(mainKey))
            {
                for (int fight = 0; fight < 2; fight++)
                {
                    var lineup = For(actIndex, fight);
                    if (lineup == null || lineup.Length == 0) continue;
                    if (Array.IndexOf(lineup, mainKey) >= 0) return fight;
                }
            }
        }
        catch { /* 推不出来 */ }
        return -1;
    }

    private static string[]? CurrentFightLineup()
    {
        try
        {
            var act = MultiBossPlan.RunStateOrNull()?.Act;
            if (act == null) return null;
            int actIndex = act.Index;

            // ★★ v0.2.261（用户 2026-11-01：「进阶10 第三幕两场战斗里都出现了炼药猎和易伤战，
            //   储君却没重复（一个辉星一个无色）」）：
            //   **先用「房间遭遇」反查这一场是哪一场**。以前只用 `act.BossEncounter`（存档里的第一个 Boss 槽），
            //   可第二场开打时那个槽里**还是第一场的主 Boss**（第二场存在 `SecondBossEncounter` 里）
            //   ⇒ 反查永远落到第一场的阵容 ⇒ 第二场的静默猎手/铁甲战士被判成**第一场的变体**
            //   （炼药猎 / 易伤战），而储君因为「房间遭遇」直接就能说清（REGENT_COLORLESS）所以没重复。
            string? encKey = BossKeys.KeyOfEncounterEntry(CurrentEncounterEntry());
            if (!string.IsNullOrEmpty(encKey))
            {
                for (int fight = 0; fight < 2; fight++)
                {
                    var lineup = For(actIndex, fight);
                    if (lineup == null || lineup.Length == 0) continue;
                    if (Array.IndexOf(lineup, encKey) >= 0) return lineup;
                }
            }

            // ② 退回旧判据：存档里的主 Boss（第一场开打时它是对的）
            string? mainKey = BossKeys.KeyOfEncounter(act.BossEncounter);
            if (string.IsNullOrEmpty(mainKey)) return null;

            for (int fight = 0; fight < 2; fight++)
            {
                var lineup = For(actIndex, fight);
                if (lineup == null || lineup.Length == 0) continue;
                foreach (var k in lineup) if (k == mainKey) return lineup;
            }
        }
        catch { /* 推不出来就返回 null */ }
        return null;
    }

    private static readonly Dictionary<string, bool> LatchTable = new(StringComparer.Ordinal);
    private static object? _latchState;

    /// <summary>
    /// **这一场战斗实际用哪套三层储君设计**（无色储君 / 辉星储）。
    /// 判据全部来自同步数据：① 房间遭遇；② 存档里的主 Boss 遭遇 → 反查这一场阵容；③ 才退回种子（不可靠、不锁定）。
    /// </summary>
    /// <summary>
    /// **一层的储君用哪套设计**：第一套「碎屑储君」还是第二套「**轰击储**」（用户 2026-11-04）。
    /// 判据同 <see cref="StarRegentActive"/>：以**房间遭遇**为准，拿不到遭遇再按种子 50/50。
    /// </summary>
    internal static bool BombardActive() => Latched("REGENT_BOMBARD", ComputeBombard);

    private static (bool Value, bool Decisive) ComputeBombard()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "REGENT_BOMBARD_BOSS_ENCOUNTER") return (true, true);
                if (entry == "REGENT_DEBRIS_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // ② 从存档里的主 Boss 遭遇反查这一场阵容（同步数据）
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "REGENT_BOMBARD") return (true, true);
                    if (k == "REGENT_DEBRIS") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // ③ 最后才按种子算（此时遭遇/阵容都还读不到 ⇒ 不锁定）
        try { return (Roll(0, 48, 2) == 1, false); }
        catch { return (false, false); }
    }

    internal static bool StarRegentActive() => Latched("REGENT_STAR", ComputeStarRegent);

    private static (bool Value, bool Decisive) ComputeStarRegent()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "REGENT_STAR_BOSS_ENCOUNTER") return (true, true);
                if (entry == "REGENT_COLORLESS_BOSS_ENCOUNTER") return (false, true);
                // ★ 2026-11-10：三层储君现在有**第三套**「抉择储」⇒ 点名它时必须让路
                if (entry == "REGENT_CHOICE_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // ② 从**存档里的主 Boss 遭遇**反查这一场阵容（同步数据；不依赖本机记账）
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "REGENT_STAR") return (true, true);
                    if (k == "REGENT_COLORLESS") return (false, true);
                    if (k == "REGENT_CHOICE") return (false, true);   // 第三套在场 ⇒ 不是辉星储
                }
            }
        }
        catch { /* 继续兜底 */ }

        // ③ 最后才按种子算 —— 这是**不可靠**的答案（此时遭遇/阵容都还读不到），所以不锁定
        return (RegentStarAt3(), false);
    }

    /// <summary>
    /// **这一场战斗实际用哪套三层储君设计里的第三套「抉择储」**（用户 2026-11-10）。
    /// 判据同 <see cref="StarRegentActive"/>：① 房间遭遇；② 存档里的主 Boss 遭遇反查阵容；
    /// ③ 拿不到再按种子。只有**点名遭遇 / 阵容里真有它**时才会是 true，绝不随机抢走另外两套的位置。
    /// </summary>
    internal static bool ChoiceActive() => Latched("REGENT_CHOICE", ComputeChoice);

    private static (bool Value, bool Decisive) ComputeChoice()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "REGENT_CHOICE_BOSS_ENCOUNTER") return (true, true);
                if (entry == "REGENT_COLORLESS_BOSS_ENCOUNTER") return (false, true);
                if (entry == "REGENT_STAR_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // ② 从**存档里的主 Boss 遭遇**反查这一场阵容（同步数据）
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                bool hasChoice = false, hasOther = false;
                foreach (var k in lineup)
                {
                    if (k == "REGENT_CHOICE") hasChoice = true;
                    else if (k == "REGENT_COLORLESS" || k == "REGENT_STAR") hasOther = true;
                }
                if (hasChoice) return (true, true);
                if (hasOther) return (false, true);
            }
        }
        catch { /* 继续兜底 */ }

        // ③ 拿不到遭遇/阵容 ⇒ 不认（这三套是**平权**的，随机挑会把另两套挤掉）
        return (false, false);
    }

    /// <summary>
    /// **这一场战斗实际用哪套三层铁甲战士设计**（易伤战 / 巨石战）。判据同 <see cref="StarRegentActive"/>。
    /// </summary>
    internal static bool BoulderActive() => Latched("IRONCLAD_BOULDER", ComputeBoulder);

    /// <summary>
    /// 二层**铁甲战士**这一档用哪套设计：**放血战**（第一套）还是**杂耍战**（第二套，用户 2026-11-02）。
    /// 判据同 <see cref="BoulderActive"/>：以**房间遭遇**为准（控制台点名 `IRONCLAD_JUGGLER_BOSS_ENCOUNTER`
    /// 也才会真的是杂耍战），拿不到遭遇才按种子 50/50。
    /// </summary>
    internal static bool JugglerActive() => Latched("IRONCLAD_JUGGLER", ComputeJuggler);

    private static (bool Value, bool Decisive) ComputeJuggler()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "IRONCLAD_JUGGLER_BOSS_ENCOUNTER") return (true, true);
                if (entry == "IRONCLAD_BLOOD_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // 存档里的主 Boss 遭遇反查（后缀剥离规则见 BossKeys）
        try
        {
            string? k = BossKeys.KeyOfEncounterEntry(CurrentEncounterEntry());
            if (k == "IRONCLAD_JUGGLER") return (true, true);
            if (k == "IRONCLAD_BLOOD") return (false, true);
        }
        catch { /* 继续往下判断 */ }

        // 都拿不到 ⇒ 按「本局种子 + salt 53」确定性 50/50（联机两端一致）
        try { return (Roll(1, 53, 2) == 1, false); }
        catch { return (false, false); }
    }


    /// <summary>
    /// 二层**储君**这一档用哪套设计：**铸剑储君**（第一套）还是**征服者储君**（第二套，用户 2026-11-02）。
    /// 判据同 <see cref="JugglerActive"/>：以**房间遭遇**为准（控制台点名
    /// `REGENT_KING_BOSS_ENCOUNTER` 也才会真的是征服者储君），拿不到遭遇才按种子 50/50。
    /// </summary>
    internal static bool KingActive() => Latched("REGENT_KING", ComputeKing);

    private static (bool Value, bool Decisive) ComputeKing()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "REGENT_KING_BOSS_ENCOUNTER") return (true, true);
                if (entry == "REGENT_FORGE_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        // 存档里的主 Boss 遭遇反查（后缀剥离规则见 BossKeys）
        try
        {
            string? k = BossKeys.KeyOfEncounterEntry(CurrentEncounterEntry());
            if (k == "REGENT_KING") return (true, true);
            if (k == "REGENT_FORGE") return (false, true);
        }
        catch { /* 继续往下判断 */ }

        // 都拿不到 ⇒ 按「本局种子 + salt 54」确定性 50/50（联机两端一致）
        try { return (Roll(1, 54, 2) == 1, false); }
        catch { return (false, false); }
    }

    /// <summary>
    /// 三层**亡灵契约师**这一档用哪套设计：**根除骨**（第一套）还是**养手骨**（第二套，用户 2026-11-03）。
    /// 判据同 <see cref="BoulderActive"/>：以**房间遭遇**为准，拿不到遭遇才按种子 50/50（salt 55）。
    /// </summary>
    internal static bool OstyActive() => Latched("NECROBINDER_OSTY", ComputeOsty);

    /// <summary>
    /// 二层**静默猎手**这一档用哪套设计：**涂毒猎**（第一套）还是**蛇眼猎**（第二套，用户 2026-11-03）。
    /// 判据同 <see cref="OstyActive"/>：以**房间遭遇**为准，拿不到遭遇才按种子 50/50（salt 56）。
    /// </summary>
    internal static bool SneckoActive() => Latched("SILENT_SNECKO", ComputeSnecko);

    /// <summary>一层静默猎手用哪套设计：奇巧猎（主）还是**蛇咬猎**（用户 2026-11-08）。</summary>
    internal static bool SnakeBiteActive() => Latched("SILENT_SNAKEBITE", ComputeSnakeBite);

    private static (bool Value, bool Decisive) ComputeSnakeBite()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "SILENT_SNAKEBITE_BOSS_ENCOUNTER") return (true, true);
                if (entry == "SILENT_SLY_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "SILENT_SNAKEBITE") return (true, true);
                    if (k == "SILENT_SLY") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }
        try { return (Roll(0, 63, 2) == 1, false); } catch { return (false, false); }
    }

    /// <summary>
    /// 三层**故障机器人**这一档用哪套设计：**能力机**（第一套）还是**事件机**（第二套，用户 2026-11-03）。
    /// 判据同 <see cref="OstyActive"/>：以**房间遭遇**为准，拿不到遭遇才按种子 50/50（salt 57）。
    /// </summary>
    internal static bool EventMachineActive() => Latched("DEFECT_EVENT", ComputeEventMachine);

    /// <summary>
    /// 三层故障机器人的**第三套设计「状态机」**（Key `DEFECT_STATUS`，用户 2026-11-05；同层还有「能力机」「事件机」）。
    /// 判据同 <see cref="EventMachineActive"/>：以**房间遭遇**为准，拿不到遭遇才按种子 50/50（salt 58）。
    /// </summary>
    internal static bool StatusActive() => Latched("DEFECT_STATUS", ComputeStatus);
    /// <summary>一层故障机器人用哪套设计：黑球机（主）还是**电球机**（用户 2026-11-05）。</summary>
    internal static bool ThunderActive() => Latched("DEFECT_THUNDER", ComputeThunder);

    /// <summary>一层铁甲战士用哪套设计：愤怒战（主）还是**打击战**（用户 2026-11-07）。</summary>
    internal static bool StrikeActive() => Latched("IRONCLAD_STRIKE", ComputeStrike);

    private static (bool Value, bool Decisive) ComputeStrike()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "IRONCLAD_STRIKE_BOSS_ENCOUNTER") return (true, true);
                if (entry == "IRONCLAD_ANGER_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "IRONCLAD_STRIKE") return (true, true);
                    if (k == "IRONCLAD_ANGER") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }
        try { return (Roll(0, 62, 2) == 1, false); } catch { return (false, false); }
    }
    /// <summary>二层故障机器人用哪套设计：物理机（主）还是**彩虹机**（用户 2026-11-07）。</summary>
    internal static bool RainbowActive() => Latched("DEFECT_RAINBOW", ComputeRainbow);

    private static (bool Value, bool Decisive) ComputeRainbow()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "DEFECT_RAINBOW_BOSS_ENCOUNTER") return (true, true);
                if (entry == "DEFECT_CLAW_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "DEFECT_RAINBOW") return (true, true);
                    if (k == "DEFECT_CLAW") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }
        try { return (Roll(0, 61, 2) == 1, false); } catch { return (false, false); }
    }

    private static (bool Value, bool Decisive) ComputeThunder()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "DEFECT_THUNDER_BOSS_ENCOUNTER") return (true, true);
                if (entry == "DEFECT_DARK_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "DEFECT_THUNDER") return (true, true);
                    if (k == "DEFECT_DARK") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }
        try { return (Roll(0, 59, 2) == 1, false); } catch { return (false, false); }
    }

    /// <summary>二层储君用哪套设计：铸剑储君（主）/ 王储 / **仆从储**（用户 2026-11-05）。</summary>
    internal static bool MinionActive() => Latched("REGENT_MINION", ComputeMinion);

    private static (bool Value, bool Decisive) ComputeMinion()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "REGENT_MINION_BOSS_ENCOUNTER") return (true, true);
                if (entry == "REGENT_FORGE_BOSS_ENCOUNTER") return (false, true);
                if (entry == "REGENT_KING_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }
        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "REGENT_MINION") return (true, true);
                    if (k == "REGENT_FORGE") return (false, true);
                    if (k == "REGENT_KING") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }
        try { return (Roll(1, 60, 2) == 1, false); } catch { return (false, false); }
    }

    private static (bool Value, bool Decisive) ComputeStatus()
    {
        // ★ 2026-11-05：状态机挪到**三层**以后，同层故障机器人有 3 个设计
        //   （能力机 `DEFECT_AI` / 事件机 `DEFECT_EVENT` / 状态机 `DEFECT_STATUS`）。
        //   判据必须把「同层另外两个」都当作**决定性的否**，否则会掉到种子兜底、
        //   把一只能力机的战斗错认成状态机（剧本/卡组全错）。
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "DEFECT_STATUS_BOSS_ENCOUNTER") return (true, true);
                if (entry == "DEFECT_AI_BOSS_ENCOUNTER") return (false, true);
                if (entry == "DEFECT_EVENT_BOSS_ENCOUNTER") return (false, true);
                if (entry == "DEFECT_CLAW_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "DEFECT_STATUS") return (true, true);
                    if (k == "DEFECT_AI") return (false, true);
                    if (k == "DEFECT_EVENT") return (false, true);
                    if (k == "DEFECT_CLAW") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        try { return (Roll(2, 58, 2) == 1, false); }
        catch { return (false, false); }
    }
    private static (bool Value, bool Decisive) ComputeEventMachine()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "DEFECT_EVENT_BOSS_ENCOUNTER") return (true, true);
                if (entry == "DEFECT_AI_BOSS_ENCOUNTER") return (false, true);
                if (entry == "DEFECT_STATUS_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "DEFECT_EVENT") return (true, true);
                    if (k == "DEFECT_AI") return (false, true);
                    if (k == "DEFECT_STATUS") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        try { return (Roll(2, 57, 2) == 1, false); }
        catch { return (false, false); }
    }

    private static (bool Value, bool Decisive) ComputeSnecko()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "SILENT_SNECKO_BOSS_ENCOUNTER") return (true, true);
                if (entry == "SILENT_ENVENOM_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "SILENT_SNECKO") return (true, true);
                    if (k == "SILENT_ENVENOM") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        try { return (Roll(1, 56, 2) == 1, false); }
        catch { return (false, false); }
    }
    private static (bool Value, bool Decisive) ComputeOsty()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "NECROBINDER_OSTY_BOSS_ENCOUNTER") return (true, true);
                if (entry == "NECROBINDER_ERADICATE_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "NECROBINDER_OSTY") return (true, true);
                    if (k == "NECROBINDER_ERADICATE") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        try { return (Roll(2, 55, 2) == 1, false); }
        catch { return (false, false); }
    }
    private static (bool Value, bool Decisive) ComputeBoulder()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "IRONCLAD_BOULDER_BOSS_ENCOUNTER") return (true, true);
                if (entry == "IRONCLAD_VULN_BOSS_ENCOUNTER") return (false, true);
                // ★ 2026-11-29（三层 3 号「添柴战」`IRONCLAD_EMBER`）：三层铁甲战士现在有**三套**设计
                //   （易伤战 / 巨石战 / 添柴战）。添柴战的遭遇也必须是巨石的「决定性的否」——
                //   否则会掉到下面的种子兜底 `BoulderAt3()`，一旦种子判给巨石战，
                //   添柴战的这一场就会被"巨石战"接管（判定顺序里 `VariantsByAct[2]` 排在 `ExtraVariants[2]` 前面）。
                if (entry == "IRONCLAD_EMBER_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "IRONCLAD_BOULDER") return (true, true);
                    if (k == "IRONCLAD_VULN") return (false, true);
                    if (k == "IRONCLAD_EMBER") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        return (BoulderAt3(), false);
    }

    /// <summary>
    /// **三层 3 号「添柴战」**（设计 Key `IRONCLAD_EMBER`，用户 2026-11-29 转述的粉丝投稿；
    /// 设计稿 <c>docs/plans/boss-ironclad-ember.md</c>）。
    ///
    /// 它是三层铁甲战士的**第三套**设计（易伤战 / 巨石战 / 添柴战），挂在 `ExtraVariants[2]` 上，
    /// 判据与巨石战、状态机那几套完全一样：**以房间遭遇 / 存档主 Boss 反查出的阵容为准**，
    /// 认不出来就明确「不是添柴战」（三套平权，不能靠种子兜底把某一套硬塞进去 ——
    /// 否则控制台点名 `fight IRONCLAD_EMBER_BOSS_ENCOUNTER`、或者读档回到那一场时会串成巨石战）。
    /// 联机两端读的是同一份同步数据 ⇒ 结论必然一致。
    /// </summary>
    internal static bool EmberActive() => Latched("IRONCLAD_EMBER", ComputeEmber);

    private static (bool Value, bool Decisive) ComputeEmber()
    {
        try
        {
            string? entry = CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(entry))
            {
                if (entry == "IRONCLAD_EMBER_BOSS_ENCOUNTER") return (true, true);
                // 同层另外两套铁甲设计 ⇒ 决定性的否（见 ComputeStatus 里同一套写法）
                if (entry == "IRONCLAD_VULN_BOSS_ENCOUNTER") return (false, true);
                if (entry == "IRONCLAD_BOULDER_BOSS_ENCOUNTER") return (false, true);
            }
        }
        catch { /* 继续往下判断 */ }

        try
        {
            var lineup = CurrentFightLineup();
            if (lineup != null)
            {
                foreach (var k in lineup)
                {
                    if (k == "IRONCLAD_EMBER") return (true, true);
                    if (k == "IRONCLAD_VULN" || k == "IRONCLAD_BOULDER") return (false, true);
                }
            }
        }
        catch { /* 继续兜底 */ }

        // 拿不到遭遇/阵容 ⇒ 不认（三层铁甲三套设计平权，随机挑会把另外两套挤掉）
        return (false, false);
    }

    /// <summary>最近一次「正在生成 BOSS」的那一场（由 <see cref="NoteCurrentFight"/> 记录）。</summary>
    private static int _currentFightAct = -1;
    private static int _currentFightIndex;

    /// <summary>
    /// 记下「现在正在生成第 act 幕第 fight 场的 BOSS」。
    ///
    /// ⚠ 2026-10-29：**变体判定已经不再用它了**（那是本地记账，两端时机不同 ⇒ 不同步；
    /// 现在改成从同步数据推，见 `CurrentFightLineup`）。保留这个方法只是因为别处还在调用，
    /// 目前只用于诊断日志与「这一次生成时用的是哪一场」的记录。
    /// </summary>
    internal static void NoteCurrentFight(int act, int fight)
    {
        _currentFightAct = act;
        _currentFightIndex = fight;
    }

    /// <summary>
    /// **本场正在生成的遭遇**（由 <c>EncounterRunStateCapturePatch</c> 在
    /// `EncounterModel.GenerateMonstersWithSlots` 的**前缀**里记录）。
    ///
    /// ★ v0.2.417（用户实测：`fight DEFECT_EVENT_BOSS_ENCOUNTER` 打出来的是**能力机**）：
    ///   原因就是**时序** —— 卡组/遗物/剧本是在「创建怪物」那一刻定的，
    ///   而那时 `CombatManager` 的 `state.Encounter` **还没赋值**
    ///   （日志同屏还有 `act index via combat state failed … Creature was accessed before it was set`）。
    ///   ⇒ `CurrentEncounterEntry()` 返回 null ⇒ 变体判定掉到「按种子 50/50」⇒ 控制台点名也未必生效
    ///   （这次 `DEFECT_EVENT` 落到 false，于是用了同层的 1 号设计＝能力机；
    ///    而 `DEFECT_STATUS` 稍后一瞬再问时遭遇已经就绪，才被判成 False 并锁定）。
    ///
    ///   现在改成：**生成遭遇时就把它记下来**，判定优先用它 —— 那一刻它一定是对的，
    ///   而且对正常流程没有任何影响（正常流程里它和 `state.Encounter` 是同一个）。
    /// </summary>
    private static string? _fightEncounterEntry;

    /// <summary>记下「本场正在生成的遭遇 id」（见 <see cref="_fightEncounterEntry"/> 的说明）。</summary>
    internal static void NoteFightEncounter(string? entry)
    {
        if (string.IsNullOrEmpty(entry)) return;
        _fightEncounterEntry = entry;

        // ★ v0.2.418：新的一场开始了 ⇒ **把变体判定的本场锁定清掉**。
        //   否则「上一场/开场前一瞬」用旧遭遇算出来的答案会留在这张表里，
        //   等真正的遭遇记进来时已经晚了（用户实测：`fight DEFECT_EVENT_BOSS_ENCOUNTER` 打成能力机）。
        try
        {
            lock (LatchTable)
            {
                if (LatchTable.Count > 0) Logger.Log("[CharBoss] 变体判定：本场遭遇已确定 ⇒ 锁定清空（重新判定）");
                LatchTable.Clear();
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>当前这一场的遭遇 id（拿不到返回 null）。</summary>
    internal static string? CurrentEncounterEntry()
    {
        // ① **生成遭遇时记下的**（造怪物那一刻它一定是最新的；而 `state.Encounter` 那一刻还是**上一场**的
        //   ⇒ 2026-11-06 用户实测：`fight DEFECT_EVENT_BOSS_ENCOUNTER` 又变回能力机，就是因为读到上一场（电球机）的遭遇）。
        //   它由 `GenerateMonsters` 开头写入、战斗结束时 `BeforeRemovedFromRoom` 清空 ⇒ 不会串场。
        try
        {
            if (!string.IsNullOrEmpty(_fightEncounterEntry)) return _fightEncounterEntry;
        }
        catch { /* 往下走 */ }

        // ② 战斗状态里的（战斗开始后与 ① 等价，作兜底）
        try
        {
            var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            return state?.Encounter?.Id.Entry;
        }
        catch { return null; }

        return null;
    }

    /// <summary>战斗结束时把「本场遭遇」清掉（防止串到下一场的变体判定）。</summary>
    internal static void ClearFightEncounter() => _fightEncounterEntry = null;

    /// <summary>最近一次成功读到的玩家数（同一局人数不会变；读不到时用它，见下）。</summary>
    private static int _lastKnownPlayers;

    /// <summary>
    /// 本局玩家数。
    ///
    /// ★ 2026-11-05（自检「多人会不会因为两端抽到的 Boss 不同而不同步」）：
    ///   阵容的**条数**就等于玩家数，所以这个数一旦一端读到 2、另一端读不到退回 1，
    ///   就会出现「房主 2 只、客人 1 只」—— 那正是 2026-10-30 那次不同步的形态。
    ///   以前读不到就 `?? 1`（**默认单人**，等于主动制造差异）；现在改成：
    ///   读不到就沿用**最近一次成功读到的值**，只有从没读到过才退回 1。
    /// </summary>
    internal static int PlayerCount()
    {
        // ★ v0.2.795（两端日志对表实证：第 3 层第 2 场 房主 `玩家=2 阵容=[FOOL_TAROT,REGENT_CHOICE]`、
        //   客人 `玩家=3 阵容=[SILENT_SHIV,IRONCLAD_BOULDER,REGENT_STAR]` ⇒ 整场 Boss 都不一样）：
        //   阵容条数 = 玩家数，而玩家掉线/重连那一刻两端 `RunState.Players.Count` 会短时间不一致。
        //   ⇒ **客人端只认房主广播的人数**（`BossPicksSync.HostPlayersPerFight`，随玩法设置一起下发），
        //   与「勾选 / 共用匹配池 / 每场最终遭遇都以房主为准」同一条原则。
        //   房主自己、单人、以及还没收到房主数据时，行为与以前完全一致。
        try
        {
            if (Core.NetRole.IsGuest && Core.BossPicksSync.HostPlayersPerFight is int hostPc && hostPc > 0)
            {
                _lastKnownPlayers = hostPc;
                return hostPc;
            }
        }
        catch { /* 忽略：拿不到就按本机数 */ }

        int n = 0;
        try { n = MultiBossPlan.RunStateOrNull()?.Players?.Count ?? 0; } catch { n = 0; }

        // ★ v0.2.797（用户 2026-11-19：「中途有人离开游戏后，Boss 房变成 4v4，
        //   多出来那只面对一个没人操控的角色 ⇒ 剩下的人结束不了回合」）：
        //   `RunState.Players` 会把**已经离开/掉线的人**留在里面 ⇒ 我们照着造了 4 只 Boss。
        //   ⇒ **房主端**按「最近 30 秒内说过话」重新数（`BossPicksSync.LivePlayerCount`），
        //   客人端仍然只认房主广播的人数（下面那一段），两端一起就是 3v3。
        //   单人 / 还什么消息都没收到 / 全都活着 ⇒ 与以前完全一致。
        try
        {
            if (!Core.NetRole.IsGuest && n > 1)
            {
                int live = Core.BossPicksSync.LivePlayerCount(n);
                if (live > 0 && live < n) n = live;
            }
        }
        catch { /* 忽略：算不出来就用原值 */ }

        if (n > 0)
        {
            _lastKnownPlayers = n;
            return n;
        }
        return _lastKnownPlayers > 0 ? _lastKnownPlayers : 1;
    }

    /// <summary>换局（种子变了）时把「记住了几个人」也清掉，免得上局的人数漏到下一局。</summary>
    private static void ResetPlayerCountMemory() { _lastKnownPlayers = 0; }

    /// <summary>当前进阶等级（拿不到按 0）。</summary>
    internal static int Ascension()
    {
        try { return MultiBossPlan.RunStateOrNull()?.AscensionLevel ?? 0; }
        catch { return 0; }
    }

    /// <summary>
    /// 确定性随机：只用「本局 RNG 种子 + 幕 + 用途 salt」算，两端一致、同一局里稳定。
    /// </summary>
    private static int Roll(int act, int salt, int count)
    {
        if (count <= 1) return 0;
        ulong seed = CurrentSeed();

        ulong h;
        unchecked
        {
            h = seed * 6364136223846793005UL
                + (ulong)(act + 7) * 1442695040888963407UL
                + (ulong)(salt + 13) * 2862933555777941757UL;
            h ^= h >> 33;
            h *= 0xff51afd7ed558ccdUL;
            h ^= h >> 33;
            // ★ v0.2.285（用户 2026-10-31「共用匹配池好像不起作用，一直给替换的 boss」）：
            //   以前直接 `h % count` 取的是**最低比特**，而输入里三项系数都是奇数 ⇒
            //   当种子退化成常量（读不到本局种子时是 `1` 或 `FreshSeed()`）时，
            //   奇偶性被 (1 + act + salt) 决定 ⇒ **三幕会一起落到同一侧**（实测 seed=1 → 1,1,1 = 全是角色 Boss）。
            //   再加一轮强混合（并把结果取到高位），常量种子下也能拉开分布。
            h ^= h >> 29;
            h *= 0xc2b2ae3d27d4eb4fUL;
            h ^= h >> 32;
        }

        return (int)(h % (ulong)count);
    }

}
