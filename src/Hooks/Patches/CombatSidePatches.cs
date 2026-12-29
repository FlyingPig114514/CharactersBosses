using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// 让 <c>CombatState.HittableEnemies</c> 变成**相对出手方**的语义。
///
/// 原版实现是 <c>Enemies.Where(e =&gt; e.IsHittable)</c> —— 永远是「敌方阵营」，
/// 因为原版里出牌的永远是玩家。但角色 Boss 在敌方阵营、用玩家卡牌出牌，
/// 于是所有走 <c>HittableEnemies</c> 的「对所有敌人/随机敌人」效果都会打到 **Boss 自己**：
///   · 弹跳药瓶 → 给自己上毒
///   · 下砸    → 给自己减力量
///   · 回响斩击 → 打自己
/// 修法：敌方回合（也就是 Boss 出牌的时段）把「可命中的敌人」解释成**玩家侧**；
/// 玩家回合保持原样，所以玩家侧一切行为不受影响。
///
/// ★★ v0.2.1192 —— **随机数消耗次数的铁律**（联机不同步「同一次事件两端 `RNG counter CombatTargets` 差 2」）：
///   反编译 `MegaCrit.Sts2.Core.Random.Rng`：
/// <code>
/// public T? NextItem&lt;T&gt;(IEnumerable&lt;T&gt; items) {
///     int num = Enumerable.Count(items);
///     if (num == 0) return default(T);   // 空表 ⇒ 提前返回，**不** ++_counter（0 次消耗）
///     int num2 = NextInt(0, num);        // 非空 ⇒ **必** ++_counter（**1 个元素也照滚**）
/// }
/// </code>
///   ⇒ 「原版随机选目标」的消耗次数**只**取决于 ①这次调用发生了没有、②传进去的列表**空不空**。
///     **列表长度（3→2→1）一次都不会少滚**，所以我们「收窄成 1 个 / 只留真人玩家 / 翻成玩家侧」
///     这些动作本身**不会**改变次数（它们只改变「挑到谁」，也就是谁掉血、谁得格挡）。
///     会改变次数的只有两种：把非空变空（1→0 次）、把空变非空（0→1 次）。
///   ⇒ 本补丁因此承担一条硬约束：**`HittableEnemies` 的空 / 不空必须与原版一致**
///     （见 <see cref="VanillaWouldBeEmpty"/> 与 `Prefix` 里那几处 `VanillaEmptyNow()` 闸门）。
///     唯一例外是「玩家侧已无活人 ⇒ 返回空表」（用户点名的「打空不打她自己」），
///     那个条件来自**同步状态**（谁死了），两端必然一致，所以不构成不对称。
///   另一半在 <see cref="AutoPlayTargetRngParity"/>：我们替原版填目标时会把那一次消耗补回去。
/// </summary>
[HarmonyPatch(typeof(CombatState), "get_HittableEnemies")]
public static class HittableEnemiesSidePatch
{
    /// <summary>
    /// 手动替影子 Player 触发遗物钩子时用的强制开关。
    /// 那种时候当前阵营还是「玩家回合」，但语义上应该是「Boss 自己出手」，
    /// 所以要把「可命中敌人」解释成玩家侧（例如弹珠袋应该给玩家上易伤，而不是给 Boss 自己）。
    /// </summary>
    public static bool ForceRelativeSide;

    /// <summary>
    /// 「她正在出牌」的嵌套深度（&gt; 0 = 这次读取 `HittableEnemies` 是她打出的牌在找目标）。
    ///
    /// 为什么不能再用「当前阵营 == 敌方」当判据（用户 2026-10-24 实测的两个 bug）：
    ///   · 玩家（亡灵契约师）打出「亡灵精通」后，**自己**的奥斯提掉血 → 那张 power 是
    ///     `CreatureCmd.Damage(ctx, CombatState.HittableEnemies, …)`，在她的回合结算 ⇒ 被翻成玩家侧
    ///     ⇒ 伤害打在玩家自己身上；
    ///   · 玩家（六火亡魂）引爆「灼魂」：崩坠 `SoulBurnPower.AfterSideTurnStart` 同样是
    ///     `Damage(ctx, CombatState.HittableEnemies, …)`，在**敌方回合开始**结算 ⇒ 同样炸到自己。
    /// 这两者的共同点：**效果属于玩家那一侧**，只是碰巧在她的回合结算。原版语义里
    /// `HittableEnemies` 就是「敌方阵营」（= 她），对它们是正确的。
    /// 所以只有「她自己在出手」时才需要翻：出牌期间（本计数）、她的遗物钩子（<see cref="ForceRelativeSide"/>）、
    /// 以及少数她自己的回合边界效果（用 <see cref="RequestRelativeSideOnce"/> 一次性标记）。
    /// </summary>
    internal static int BossActingDepth;

    /// <summary>
    /// 「正在出牌的 Boss **本身就在玩家侧**」的嵌套深度（斗蛐蛐红队：2026-11-08 用户实测
    /// 「刀猎的伤害打在自己身上」）。
    ///
    /// 斗蛐蛐里红队战士是玩家侧的宠物，于是 <c>HittableEnemies</c>（= `Enemies`）**本来就是对面的
    /// 蓝队 Boss** —— 这时再按「翻成玩家侧」去解析，就变成「打自己这一边」：
    /// 群攻牌 <c>FAN_OF_KNIVES</c> 的目标直接选中了她自己。
    /// 判据很简单：<c>BossActingDepth &gt; 0</c> 且出手的这只 Boss 的 <c>Side == Player</c> ⇒ 走原版。
    /// </summary>
    internal static int PlayerSideBossDepth;

    /// <summary>
    /// 「**接下来这一段（可能跨 await/多帧）都按玩家侧解析 `HittableEnemies`**」的计数。
    ///
    /// ★ v0.2.308（玩家反馈：「倾泻打出巨石会打自己」）：
    /// 「倾泻」（`Cascade`）的实现是
    /// <c>CardPileCmd.AutoPlayFromDrawPile(ctx, owner, n, Top, forceExhaust:false)</c> ——
    /// 从**摸牌堆顶**把牌自动打出去（巨石 `GiantRock` 就是这种 `TargetType.AnyEnemy` 的 token）。
    /// 这条路径可能在**她自己回合的边界之后**才真正结算（而且是一条自己 await 的链），
    /// 那时 `CurrentSide` 已经翻成 Player ⇒ 我们的「敌方回合才翻侧」判据不成立
    /// ⇒ 巨石的选靶按**敌方阵营**解析 = **打她自己**（和当年「红面具的虚弱加到自己身上」同一类）。
    ///
    /// 所以这里给 `AutoPlayFromDrawPile` 单独开一个**计数**（计数而不是 bool：可能嵌套/并发），
    /// 整条任务跑完再减回去（见 `Patches/AutoPlayFromDrawPileSideHoldPatch`）。
    /// </summary>
    internal static int ForceRelativeHold;

    private static int _narrowConsumedLogs;
    private static int _vanillaOnceFrame = -1;

    /// <summary>「这一场没有角色 Boss ⇒ 走原版」这条日志最多打几次（免得普通战斗刷屏）。</summary>
    private static int _noBossSkipLogged;

    /// <summary>
    /// **豁免**：接下来那一两次读取 `HittableEnemies` 强制走原版（敌方阵营 = 她），只在这两帧内有效。
    ///
    /// ⚠ 这个「时间窗」版本对**异步结算**不可靠（伤害常在 `Cmd.Wait`/动画之后，早就过了两帧），
    /// 现在真正的豁免走 <see cref="PlayerEffectExemption"/> 的 `PushPlayerEffect`/`PopPlayerEffect`
    /// （挂在状态机 MoveNext 上，覆盖整个方法体）。这个 API 留着给「同步、立刻读」的场合。
    /// </summary>
    internal static void RequestVanillaOnce()
    {
        try { _vanillaOnceFrame = (int)Godot.Engine.GetFramesDrawn(); }
        catch { _vanillaOnceFrame = 0; }
    }

    private static bool ConsumeVanillaOnce()
    {
        if (_vanillaOnceFrame < 0) return false;

        int now;
        try { now = (int)Godot.Engine.GetFramesDrawn(); }
        catch { now = _vanillaOnceFrame; }

        int requested = _vanillaOnceFrame;
        _vanillaOnceFrame = -1;                 // 一次性：用过就清
        return now - requested <= 2;            // 超过两帧还没被用到就作废，免得漏到后面的读取
    }

    /// <summary>
    /// 「玩家施加的效果正在结算」的嵌套深度（&gt; 0 时 `HittableEnemies` 走原版）。
    /// 由 <see cref="PlayerEffectExemption"/> 挂在那些 power 的 async 状态机上，进出成对。
    /// </summary>
    internal static int PlayerEffectDepth;

    /// <summary>
    /// ★★★ v0.2.1631（2026-12-25 21:39 四人联机不同步 —— RitsuLib 包定位到「束缚药水」）：
    /// 「**她自己**在做一件不是牌的事（喝药水）」的嵌套深度 —— 这段窗口里 `HittableEnemies`
    /// **必须**按玩家侧解析，优先级高于 ①a「这张牌谁在打」与 ①b「真人出牌登记」。
    ///
    /// 为什么：`真人出牌登记`（<see cref="RealPlayerCardDepth"/>）**天生会残留**（玩家那些牌常常等不到
    /// `Hook.AfterCardPlayed`，原因见那儿的注释）；只要残留还在 15 秒内，①b 就成立
    /// ⇒ 她喝的「对所有敌方生效」的药水被解析成**她自己那一侧**。
    /// 实机日志（客机 214027）：
    ///   `翻侧状态（出牌前 NIGHTMARE）：BossActingDepth=1 … 真人出牌登记=2/自动=0 … 最近登记=2.1s前`
    ///   `药水命中列表：SHACKLING_POTION ⇒ 4 只 [静默猎手(怪),故障机器人(怪),愚者(怪),铁甲战士(怪)]`
    /// 那 4 只是**Boss**，不是 4 名玩家 ⇒ 房主/另一台客机是「4 名玩家掉 7 力量」，
    /// 这一台是「4 只 Boss 掉 7 力量」⇒ 力量与后续伤害当场分叉。
    /// 药水不是牌 ⇒ 这段窗口里残留的「真人出牌登记」一定与药水无关，必须压过去。
    /// </summary>
    internal static int BossOwnActionDepth;

    internal static void PushBossOwnAction()
    {
        if (BossOwnActionDepth > 16) BossOwnActionDepth = 0;      // 兜底：异常时不让它永久卡住
        BossOwnActionDepth++;
    }

    internal static void PopBossOwnAction()
    {
        if (BossOwnActionDepth > 0) BossOwnActionDepth--;
    }

    internal static void PushPlayerEffect()
    {
        // 兜底：万一某次 postfix 没跑到（异常），不让深度永久卡住把翻侧整场关掉
        if (PlayerEffectDepth > 16) PlayerEffectDepth = 0;
        PlayerEffectDepth++;
    }

    internal static void PopPlayerEffect()
    {
        if (PlayerEffectDepth > 0) PlayerEffectDepth--;
    }

    /// <summary>
    /// 「**真人玩家自己的牌正在结算**」的嵌套深度（&gt; 0 时 `HittableEnemies` 走原版）。
    ///
    /// ★ v0.2.293（玩家 2026-11-02 反馈：「玩家战士打了地狱狂徒，被 boss 击中触发遗物百年积木的效果，
    ///   积木抽上来的打击牌会**自动对玩家打出**而非对 boss 打出」）——**这是真 bug，我们这边**。
    ///
    /// 链路（全部反编译核对过）：
    ///   1. 玩家身上「地狱狂徒」`HellraiserPower`：`AfterCardDrawnEarly` 里
    ///      `CardCmd.AutoPlay(choiceContext, card, target: null)` —— **不给目标**；
    ///   2. 原版帮它选目标的那段（`CardCmd.AutoPlay` 里的过滤委托）是
    ///      `HittableEnemies` 里挑 `c.IsPlayer &amp;&amp; c != card.Owner.Creature`；
    ///   3. 玩家被打 ⇒ 遗物「百年积木」`CentennialPuzzle` 在**敌方回合**里抽 3 张 ⇒ 抽到「打击」⇒ 走 1；
    ///   4. 而我们在**敌方回合**把 `HittableEnemies` 翻成了「玩家侧」⇒ 第 2 步只能在**玩家**里挑
    ///      ⇒ 玩家自己的打击打到了玩家自己（单人时就是他自己）。
    ///
    /// 判据：这张牌是**真人玩家**的（`cardPlay.Player.Creature.Monster == null`）⇒ 那一刻的
    /// `HittableEnemies` 必须保持原版语义（对手 = Boss 侧），跟原版单机一模一样。
    /// 她自己（影子玩家）的牌不算，照旧翻成玩家侧。
    ///
    /// ⚠ **登记点必须在 `CardCmd.AutoPlay` 的入口**（用户 2026-11-02 本机实测：
    ///   「第一张剑柄打击还是会打自己」）——说明**目标是在 `AutoPlay` 内部、`Hook.BeforeCardPlayed`
    ///   **之前**就选好的 ⇒ 只挂 BeforeCardPlayed 会漏掉每一串自动出牌的**第一张**
    ///   （后面几张靠前一张还没注销的登记侥幸生效）。所以现在两根钩子都挂：
    ///     · `CardCmd.AutoPlay` 前缀（按**卡牌实例**登记）—— 覆盖目标选择那一段；
    ///     · `Hook.BeforeCardPlayed` 前缀（按 `CardPlay` 实例登记）—— 覆盖结算过程中的嵌套读取。
    ///   注销都在 `Hook.AfterCardPlayed` 后缀（两种键各摘一次）。
    ///
    /// 为什么用「记实例」而不是简单计数：钩子是配对的，但中间抛异常就可能只进不出；
    /// 记实例能在 After 里精确摘掉那一个，再加一条「超过 15 秒还没等到 After 就整段作废」的兜底，
    /// 确保不会把翻侧永久关掉（翻侧关掉的后果是她自己的 AOE 打自己）。
    /// </summary>
    internal static int RealPlayerCardDepth
    {
        get
        {
            PruneAutoPlays();
            return _realPlayerPlays.Count + _realPlayerAutoPlays.Count;
        }
    }

    /// <summary>`Hook.BeforeCardPlayed` 登记的 `CardPlay` 实例（**有配对注销**，可以活到整段结算结束）。</summary>
    private static readonly HashSet<object> _realPlayerPlays = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// `CardCmd.AutoPlay` 入口登记的**卡牌**实例 → **登记那一刻的 `CombatState.RoundNumber`**。
    ///
    /// ★★ v0.2.531（用户 2026-11-09：「炼药猎的**尖啸怎么给自己减力量了**？」）——
    ///   **这条登记天生没有配对注销**：`CardCmd.AutoPlay` 里的很多分支（打不出的牌、预览/弃置路径、
    ///   被后续逻辑吞掉的那几张）**根本不会派发 `Hook.AfterCardPlayed`** ⇒ 登记表只进不出。
    ///   实测日志（她第 1 回合打尖啸那一刻）：
    ///   <code>
    ///   翻侧状态（出牌前 PIERCING_WAIL）：BossActingDepth=1 MultiTargetCardDepth=1
    ///     真人出牌登记=0/自动=4 最近登记=8.7s前
    ///   群攻牌 PIERCING_WAIL：HittableEnemies 解析到 1 个目标 [静默猎手(Enemy)]   ← 她自己
    ///   </code>
    ///   ⇒ `RealPlayerCardDepth = 4 > 0` 且「距上次登记 8.7s < 15s」⇒ 走「真人玩家出牌豁免」= 原版语义
    ///     ⇒ 原版 `HittableEnemies` 恒等于**怪物侧** ⇒ 尖啸把她自己的力量减了。
    ///
    /// ★★ v0.2.1196（用户 2026-12-10：「**把 3 秒过期换成游戏事件驱动** —— 这条登记直接决定
    ///   `HittableEnemies` 翻不翻侧，从而影响『挑到谁』，绝不能让墙钟参与」）：
    ///   以前是 `Dictionary&lt;object,double&gt;` + 「3 秒过期」。两端帧时序不同 ⇒ 一端还认这条登记、
    ///   另一端已经作废 ⇒ 同一张群攻牌在**一端挑 Boss、一端挑玩家**。
    ///   现在记的是**登记时的回合号**，`PruneAutoPlays()` 只做「**不是本轮登记的 ⇒ 摘掉**」——
    ///   **彻底没有墙钟**。语义上它比墙钟更准：一张牌的结算**不可能跨回合**，
    ///   所以「换轮」就是把残留登记作废的那个游戏事件（同一时刻两端都能看到）。
    ///   另外两条**真正的游戏事件**清理仍然照旧、而且更早生效：
    ///   · `Hook.AfterCardPlayed`（<see cref="PopRealPlayerCard"/>）—— 正常收尾立刻摘；
    ///   · 她开始出牌（<see cref="ClearAutoPlaysOnBossPlay"/>）—— 上一段残留一律清掉。
    /// </summary>
    private static readonly Dictionary<object, int> _realPlayerAutoPlays =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 当前的战斗回合号（拿不到 ⇒ -1）。**只用来判断「这条登记是不是本轮的」**，
    /// 它与 `HittableEnemies` 的翻侧结果无关，两端读的是同一份同步状态。
    /// </summary>
    private static int CurrentRound()
    {
        try { return CombatManager.Instance?.DebugOnlyGetState()?.RoundNumber ?? -1; }
        catch { return -1; }
    }

    private static double _realPlayerPlayAt;          // 最近一次登记的秒数（含兜底过期）

    /// <summary>
    /// 把**不属于本轮**的 AutoPlay 登记摘掉（每次查询都顺手做一次，成本可忽略）。
    /// **没有任何墙钟**：判据只有「登记时的回合号 != 现在的回合号」（v0.2.1196）。
    /// </summary>
    private static void PruneAutoPlays()
    {
        try
        {
            if (_realPlayerAutoPlays.Count == 0) return;
            int round = CurrentRound();
            if (round <= 0) return;                 // 读不到回合号：这次不动它（绝不猜）
            List<object>? dead = null;
            int deadFrom = int.MinValue;
            foreach (var kv in _realPlayerAutoPlays)
            {
                if (kv.Value == round) continue;
                (dead ??= new List<object>()).Add(kv.Key);
                if (deadFrom == int.MinValue) deadFrom = kv.Value;
            }
            if (dead == null) return;
            foreach (var k in dead) _realPlayerAutoPlays.Remove(k);
            if (_prunedLogged++ < 5)
            {
                Logger.Log($"[CharBoss] 真人玩家自动出牌登记作废 {dead.Count} 条" +
                           $"（登记在第 {deadFrom} 轮、现在是第 {round} 轮 ⇒ 换轮即失效，" +
                           "不再用墙钟）⇒「可命中敌人」恢复翻成玩家侧");
            }
        }
        catch { /* 忽略 */ }
    }

    private static int _prunedLogged;

    /// <summary>
    /// **她开始出牌之前**调（由 <c>CharBossMonster.PlayOne</c> 调）：把「真人玩家自动出牌登记」清空。
    ///
    /// ★ v0.2.531：这些登记是「进入 `CardCmd.AutoPlay` 时记、结算结束才摘」，而有些 AutoPlay 分支
    ///   根本不会派发 `Hook.AfterCardPlayed` ⇒ 会残留几条。她**开始打自己一张牌**的这一刻，
    ///   上一段遗留的登记一定已经没用了（那一张牌的目标早选完了）⇒ 直接清掉，
    ///   免得「尖啸」这类群攻牌因为残留登记而走原版语义、把她自己的力量减掉。
    ///   （她这次出牌**期间**新产生的登记不受影响：那些是在清空之后才写进来的。）
    /// </summary>
    internal static void ClearAutoPlaysOnBossPlay()
    {
        try
        {
            // ★ v0.2.1004：她开始出牌时把「正在结算的牌」也清一遍 —— 上一次出牌若中途抛异常漏了 pop，
            //   残留的「敌方侧」会让**下一张牌**（哪怕是她自己的）多翻一次；清掉最保守。
            try { _activePlays.Clear(); } catch { /* 忽略 */ }
            if (_realPlayerAutoPlays.Count == 0) return;
            int n = _realPlayerAutoPlays.Count;
            _realPlayerAutoPlays.Clear();
            if (_clearedLogged++ < 5)
            {
                Logger.Log($"[CharBoss] 她开始出牌 ⇒ 清掉残留的 {n} 条「真人玩家自动出牌登记」" +
                           "（否则她的群攻牌会走原版语义、打到自己身上）");
            }
        }
        catch { /* 忽略 */ }
    }

    private static int _clearedLogged;

    // ─────────────────────────────────────────────────────────────
    // ★★ v0.2.1004（用户 2026-11-29：「改成『这张牌谁在打』会更一劳永逸」）：
    //     **正在结算的这张牌是谁的** —— 用它当 HittableEnemies 翻不翻侧的**首要判据**。
    //
    // 为什么（两份玩家日志的实证）：4 人恐惧模式里，我们的储君 Boss 打「下砸」（`CrushUnder`，
    // `TargetType.AllEnemies` ⇒ `PowerCmd.Apply<CrushUnderPower>(ctx, CombatState.HittableEnemies, …)`）
    // 这**一手牌**，两端解析出了不同的目标集：
    //   · 客人 `群攻牌 CRUSH_UNDER：HittableEnemies 解析到 4 个目标 [静默猎手(Enemy) | 故障机器人(Enemy) | …]`
    //   · 房主 `… 解析到 4 个目标 [P#57bd8c(Player) | P#d91244(Player) | …]`
    // ⇒ 临时减力量那一层一端挂在 4 只 Boss 身上、另一端挂在 4 名玩家身上 ⇒ 力量差 1 ⇒ 校验和分叉 ⇒ 踢人。
    // 根因是「翻不翻侧」由**本地嵌套计数 + 时间窗**（BossActingDepth / MultiTargetCardDepth /
    // ForceRelativeHold / 真人出牌登记…）决定，而这些都是各客户端自己的记账，跨 await 后必然可能不同步。
    //
    // 「这张牌是谁在打」则完全来自**联机同步的数据**（`CardPlay` 由双方各自执行同一份动作），
    // 所以两端必然算出同一个答案：牌的拥有者在敌方侧 ⇒ 翻成玩家侧；在玩家侧 ⇒ 原版语义。
    // 计数那一套降级成**兜底**（覆盖非卡牌效果：充能球、被动、延迟结算的状态机…）。
    // ─────────────────────────────────────────────────────────────

    /// <summary>正在结算的牌（`Hook.BeforeCardPlayed` 进、`Hook.AfterCardPlayed` 出；最后一条 = 最内层）。</summary>
    private static readonly List<(MegaCrit.Sts2.Core.Entities.Cards.CardPlay play, double at)> _activePlays = new();

    private static int _cardOwnerLogs;

    /// <summary>「她自己喝药水 ⇒ 按玩家侧解析」那条日志的条数上限（v0.2.1631）。</summary>
    private static int _ownActionLogs;

    /// <summary>登记「这张牌开始结算」（由 `Hook.BeforeCardPlayed` 前缀调，**所有**牌都登记）。</summary>
    internal static void NoteActiveCardPlay(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            if (cardPlay == null) return;
            PruneActivePlays();
            if (_activePlays.Count > 16) _activePlays.Clear();      // 兜底：明显卡住了就重来
            _activePlays.Add((cardPlay, NowSeconds()));
        }
        catch { /* 忽略 */ }
    }

    /// <summary>「这张牌结算完了」（由 `Hook.AfterCardPlayed` 后缀调）。按引用摘掉，嵌套时内层先出。</summary>
    internal static void ForgetActiveCardPlay(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            if (cardPlay == null) return;
            for (int i = _activePlays.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_activePlays[i].play, cardPlay)) { _activePlays.RemoveAt(i); break; }
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>当前有没有「正在结算的牌」；有的话顺便给出**牌主的阵营**与牌名（最内层优先）。</summary>
    internal static bool TryActiveCardSide(out CombatSide side, out string entry)
    {
        side = CombatSide.Player;
        entry = "?";
        try
        {
            PruneActivePlays();
            double now = NowSeconds();
            CombatSide current;
            try { current = CombatManager.Instance?.DebugOnlyGetState()?.CurrentSide ?? CombatSide.Enemy; }
            catch { current = CombatSide.Enemy; }

            for (int i = _activePlays.Count - 1; i >= 0; i--)
            {
                var play = _activePlays[i].play;
                var creature = CharacterBosses.Core.GameCompat.ActorOf(play)?.Creature;
                if (creature == null) continue;
                // ★ v0.2.1004 安全阀：**敌方侧的登记在玩家回合里最多只算 2.5 秒**。
                //   正常情况下一张牌的结算远短于这个窗口（超时说明漏了 pop）；不设这道闸的话，
                //   一条残留的「敌方侧」会让玩家回合里的非卡牌效果（充能球/被动）误翻成玩家侧。
                if (creature.Side == CombatSide.Enemy && current == CombatSide.Player
                    && now - _activePlays[i].at > 2.5) continue;
                side = creature.Side;
                try { entry = play?.Card?.Id?.Entry ?? "?"; } catch { entry = "?"; }
                return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>只关心阵营的简化版（旧的调用点）。</summary>
    internal static bool TryActiveCardSide(out CombatSide side) => TryActiveCardSide(out side, out _);

    /// <summary>超过 30 秒还没被摘掉 ⇒ 认作漏了 pop（多半是那条 await 链抛异常），直接作废。</summary>
    private static void PruneActivePlays()
    {
        try
        {
            double now = NowSeconds();
            _activePlays.RemoveAll(e => now - e.at > 30.0);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>这张牌是不是**真人玩家**打出的（不是她/影子玩家的）。</summary>
    internal static bool IsRealPlayerCard(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)    {
        try
        {
            var creature = CharacterBosses.Core.GameCompat.ActorOf(cardPlay)?.Creature;
            if (creature == null) return false;
            if (creature.Monster != null) return false;        // 怪物 / 我们的影子玩家
            return creature.Player != null;
        }
        catch { return false; }
    }

    /// <summary>这张**卡牌**是不是真人玩家名下的（`CardCmd.AutoPlay` 入口用的判据）。</summary>
    internal static bool IsRealPlayerCardModel(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            var creature = card?.Owner?.Creature;
            if (creature == null) return false;
            if (creature.Monster != null) return false;
            return creature.Player != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// <c>CardCmd.AutoPlay</c> 前缀里调：登记「真人玩家的这张牌要自动打出」。
    /// **必须在目标选择之前**——原版 `AutoPlay` 是先挑目标、再走 `BeforeCardPlayed`。
    /// </summary>
    internal static void PushRealPlayerAutoPlay(object? card, MegaCrit.Sts2.Core.Combat.ICombatState? combat)
    {
        try
        {
            if (card == null) return;
            PruneAutoPlays();
            if (_realPlayerAutoPlays.Count > 32) _realPlayerAutoPlays.Clear();   // 兜底
            // ★ v0.2.1196：记「登记时的回合号」而不是时刻 —— 换轮即作废，**不用墙钟**
            _realPlayerAutoPlays[card] = CurrentRound();
            _realPlayerPlayAt = NowSeconds();
            LogRealPlayerCardInEnemyTurn(combat, SafeEntry(card));
        }
        catch { /* 忽略 */ }
    }

    /// <summary><c>Hook.AfterCardPlayed</c> 后缀里调：这张牌结算完了，把两种登记都摘掉。</summary>
    internal static void PopRealPlayerCard(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            if (cardPlay == null) return;
            _realPlayerPlays.Remove(cardPlay);
            var card = cardPlay.Card;
            if (card != null) _realPlayerAutoPlays.Remove(card);
        }
        catch { /* 忽略 */ }
    }

    /// <summary><c>Hook.BeforeCardPlayed</c> 里调：登记「真人玩家的这张牌开始结算」。</summary>
    internal static void PushRealPlayerCard(MegaCrit.Sts2.Core.Combat.ICombatState? combat,
                                            MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            if (!IsRealPlayerCard(cardPlay)) return;
            if (_realPlayerPlays.Count > 32) _realPlayerPlays.Clear();     // 兜底：明显卡住了就重来
            _realPlayerPlays.Add(cardPlay!);
            _realPlayerPlayAt = NowSeconds();

            string entry = "?";
            try { entry = cardPlay!.Card?.Id.Entry ?? "?"; } catch { }
            LogRealPlayerCardInEnemyTurn(combat, entry);
        }
        catch { /* 忽略 */ }
    }

    private static int _realPlayerCardLogs;

    /// <summary>只有在**敌方回合**里才有意义（玩家回合本来就不翻侧）—— 记几行方便玩家复验。</summary>
    private static void LogRealPlayerCardInEnemyTurn(MegaCrit.Sts2.Core.Combat.ICombatState? combat, string entry)
    {
        try
        {
            bool enemyTurn;
            try { enemyTurn = combat != null && combat.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Enemy; }
            catch { enemyTurn = false; }
            if (!enemyTurn || _realPlayerCardLogs++ >= 5) return;
            Logger.Log($"[CharBoss] 真人玩家的牌在敌方回合里结算：{entry} ⇒ 这一段「可命中敌人」走原版" +
                       "（否则原版会在这份列表里挑玩家当目标，玩家自己的牌就打到自己身上）");
        }
        catch { /* 忽略 */ }
    }

    private static string SafeEntry(object? card)
    {
        try
        {
            if (card is MegaCrit.Sts2.Core.Models.CardModel model) return model.Id.Entry;
        }
        catch { /* 忽略 */ }
        return "?";
    }

    /// <summary>登记表是否已经过期（超过 15 秒没动静 ⇒ 一定是有 After 没跑到）。</summary>
    internal static bool RealPlayerCardStale()    {
        PruneAutoPlays();                       // ★ v0.2.531：先做逐条过期（AutoPlay 那半边）
        if (_realPlayerPlays.Count == 0 && _realPlayerAutoPlays.Count == 0) return false;
        if (NowSeconds() - _realPlayerPlayAt < 15.0) return false;
        _realPlayerPlays.Clear();
        _realPlayerAutoPlays.Clear();
        Logger.Log("[CharBoss] 真人玩家出牌登记超时（15s）⇒ 已清空，避免「可命中敌人」整场不翻侧");
        return false;
    }

    private static double NowSeconds()
    {
        try { return Godot.Time.GetTicksUsec() / 1_000_000.0; }
        catch { return 0.0; }
    }

    /// <summary>
    /// **「可命中敌人」翻侧决策的全部输入**（v0.2.450，联机不同步取证用，只读）。
    ///
    /// 为什么值得单独打一行：这套翻侧是**纯本机记账**（深度计数 + 登记表 + 15 秒过期兜底），
    /// 而它决定 `HittableEnemies` 把「敌人」解释成哪一边 —— 一旦两端记账不同，
    /// 同一张群攻牌就会在**一端打玩家、另一端打 Boss**，表现正好是「玩家血没动、Boss 掉血」。
    /// 两端各一份 `mod_log` 把这一行逐字一比，就能确认是不是这个原因。
    /// 日志里那条 `真人玩家出牌登记超时（15s）` 就是这套记账存在时间敏感路径的直接证据。
    /// </summary>
    internal static string SideFlipState()
    {
        try
        {
            int plays = 0, autos = 0, autosThisRound = 0;
            double age = 0;
            try
            {
                PruneAutoPlays();
                plays = _realPlayerPlays.Count;
                autos = _realPlayerAutoPlays.Count;
                age = _realPlayerPlayAt > 0 ? Math.Max(0, NowSeconds() - _realPlayerPlayAt) : -1;
                // 其中有多少条是**本轮**登记的 —— 这条记录就是「她的群攻会不会打自己」的直接线索
                int round = CurrentRound();
                if (round > 0)
                {
                    foreach (var kv in _realPlayerAutoPlays)
                    {
                        if (kv.Value == round) autosThisRound++;
                    }
                }
            }
            catch { /* 忽略 */ }
            return $"BossActingDepth={BossActingDepth} MultiTargetCardDepth={MultiTargetCardDepth} " +
                   $"NarrowToTargetDepth={NarrowToTargetDepth} 真人出牌登记={plays}/自动={autos} " +
                   $"玩家效果深度={PlayerEffectDepth} " +
                   $"最近登记={age:0.0}s前" +
                   (autos > 0 ? $"（其中本轮登记 {autosThisRound} 条；不是本轮登记的一律作废，不用墙钟）" : string.Empty);
        }
        catch { return "?"; }
    }

    /// <summary>
    /// 「随机一名敌人」收窄成**一个具体目标**的嵌套深度（&gt; 0 时 `HittableEnemies` 只返回
    /// <see cref="NarrowTarget"/>）。
    ///
    /// 用途（用户 2026-10-26）：「多人时，让群蛇形态的伤害也受跟踪锁定影响，只攻击被锁定目标」。
    /// `SerpentFormPower.AfterCardPlayed` 的原版写法是
    /// <c>Rng.CombatTargets.NextItem(CombatState.HittableEnemies)</c> —— 多人时会在**所有真人玩家**里随机，
    /// 那就等于无视了「跟踪锁定」。这里由 <c>SerpentFormLockOnPatch</c> 挂在那条状态机上，
    /// 进出成对设置「只打这位」。
    /// </summary>
    internal static int NarrowToTargetDepth;

    internal static Creature? NarrowTarget;

    /// <summary>
    /// &gt; 0 表示**正在打一张「对所有敌人 / 所有友方」的牌**，这段里**禁止**收窄选靶。
    ///
    /// 为什么（用户 2026-10-29 第三次实测：播种依旧只打一个人）：
    /// `Sow.OnPlay` 是 `DamageCmd.Attack(...).FromCard(sow, cardPlay).TargetingAllOpponents(combat)`，
    /// 而 `AttackCommand.GetPossibleTargets()` 在「多目标」时返回的就是
    /// <c>_combatState.GetOpponentsOf(Attacker)</c> ——
    /// **群攻牌的打击列表和随机单体牌用的是同一个来源**。所以对 `GetOpponentsOf` 做收窄，
    /// 必然把群攻牌一起变成单体（`NarrowToLockedPlayer` 干的就是这件事）。
    ///
    /// 结论：**只在「单目标 / 随机单体」的时候收窄**，群攻牌整段豁免。
    /// 由 `CharBossMonster` 在 `CardCmd.AutoPlay` 前后成对加减（try/finally）。
    /// </summary>
    internal static int MultiTargetCardDepth;

    /// <summary>
    /// &gt; 0 表示**我们自己正在取一次「不该被收窄」的对手列表**，`NarrowToLockedPlayer` 直接返回原结果。
    ///
    /// 与 <see cref="MultiTargetCardDepth"/> 的分工：
    ///   · 那个是「**我们**正在打一张群攻牌」（在 `CharBossMonster` 的 `CardCmd.AutoPlay` 前后成对加减）；
    ///   · 这个是「第三方替我们**重算**对手列表」时的临时豁免（见
    ///     <see cref="AoeAttackNotNarrowedPatch"/>），只在一次同步调用内有效。
    /// </summary>
    internal static int SkipNarrowDepth;

    /// <summary>
    /// ★★ v0.2.1731（玩家反馈「联机触媒不能触发；锁定我的可以触发，锁定好友的无法触发」）：
    /// **不要收窄**的对手列表 —— 临时把「跟踪锁定」那道收窄关掉再问一次原版。
    ///
    /// 为什么必须有：<c>CombatState.GetOpponentsOf</c> 上挂着
    /// <see cref="ShadowPetNotAnOpponentPatch"/>（把我们的 Boss 的对手列表收窄成「只留锁定玩家」），
    /// 而原版**大量「对对手求和」的判据**也在读同一份列表 —— 最典型的是
    /// <c>PoisonPower.TriggerCount = min(层数, 1 + Σ 对手身上的 AccelerantPower(触媒))</c>：
    /// 收窄之后只剩锁定玩家那一份触媒 ⇒ 别人身上的触媒一律不算
    /// （日志实证：17:19:01 `选靶收窄：WATCHER_FORESIGHT_BOSS 的对手列表只留锁定玩家（原来 2 项 → 1）`，
    /// 同一秒玩家刚打出触媒）。
    /// 「选靶」要收窄，「求和」不能收窄 —— 求和的地方用这个入口取列表。
    /// </summary>
    internal static IReadOnlyList<Creature> UnnarrowedOpponentsOf(Creature? creature)
    {
        try
        {
            var combat = creature?.CombatState;
            if (creature == null || combat == null) return Array.Empty<Creature>();
            SkipNarrowDepth++;
            try { return combat.GetOpponentsOf(creature); }
            finally { if (SkipNarrowDepth > 0) SkipNarrowDepth--; }
        }
        catch { return Array.Empty<Creature>(); }
    }

    internal static void PushNarrowTo(Creature? target)
    {
        if (NarrowToTargetDepth > 16) { NarrowToTargetDepth = 0; NarrowTarget = null; }   // 兜底防卡死
        NarrowToTargetDepth++;
        NarrowTarget = target;
    }

    /// <summary>
    /// **一次性**收窄：只对**紧接着的那一次** `HittableEnemies` 读取生效（两帧内有效）。
    ///
    /// 为什么要有这个（用户 2026-10-29 四人局实测）：`PushNarrowTo/PopNarrowTo` 用的是**作用域**，
    /// 而群蛇形态的收窄是**全局**的 —— 多人同场时它串到了别的牌身上：
    /// 日志里 `PLAY SOW`（对所有敌人）之后紧跟着
    /// `选靶收窄：NECROBINDER_BOSS 的对手列表只留锁定玩家` ⇒ 播种只打了一个人。
    /// 群蛇形态那条状态机读完 `NextItem(HittableEnemies)` 就不再需要收窄了，
    /// 所以改成「读一次就失效」最安全。
    /// </summary>
    internal static void RequestNarrowOnce(Creature? target)
    {
        NarrowOnceTarget = target;
        try { _narrowOnceFrame = (int)Godot.Engine.GetFramesDrawn(); }
        catch { _narrowOnceFrame = 0; }
    }

    private static Creature? NarrowOnceTarget;
    private static int _narrowOnceFrame = -1;

    /// <summary>吃掉「一次性收窄」（两帧内有效，过期作废）。</summary>
    internal static bool ConsumeNarrowOnce(out Creature? target)
    {
        target = null;
        if (_narrowOnceFrame < 0 || NarrowOnceTarget == null) return false;

        int now;
        try { now = (int)Godot.Engine.GetFramesDrawn(); }
        catch { now = _narrowOnceFrame; }
        int requested = _narrowOnceFrame;
        _narrowOnceFrame = -1;
        var t = NarrowOnceTarget;
        NarrowOnceTarget = null;
        // ★ v0.2.885：2 帧太紧 —— 群蛇形态那条状态机在读完目标前会先 `await Cmd.CustomScaledWait(0.1f, 0.2f)`，
        //   超过 2 帧（33ms）就过期 ⇒ 收窄白设、`NextItem` 拿原版列表（甚至空）⇒ 看起来「完全没伤害」。
        //   放宽到 8 帧（约 130ms）仍然只覆盖「刚设完就立刻读」这一小段，不会串到别人的牌上。
        // ★ v0.2.887：群蛇那条状态机在挑目标前会 await 0.1~0.2 秒（30fps 下 6 帧、更慢时更多），
        //   所以窗口放宽到 20 帧（≈0.33s @60fps）。不会误伤：调用方（群蛇）现在只在
        //   `SerpentFormPower.amountsForPlayedCards` 还有条目时才设收窄 ⇒ 窗口内一定就是那次结算。
        if (now - requested > 2) return false;      // 超过两帧还没被用到 ⇒ 作废（v0.2.890 回到 2 帧：放宽到 20 帧会串到玩家自己的球被动）
        target = t;
        // ★ v0.2.887 诊断：收窄**真的被读走了**才说明这条通道通着（单人也打这行，便于不进联机就能验）。
        try
        {
            if (BossActingDepth > 0 || ForceRelativeSide || ForceRelativeHold > 0)
            {
                if (_narrowConsumedLogs < 10)
                {
                    _narrowConsumedLogs++;
                    Logger.Log($"[CharBoss] 选靶收窄被消费：{t?.Name}（她要打的就是这一位）");
                }
            }
        }
        catch { /* 纯诊断 */ }
        return true;
    }

    /// <summary>把收窄状态整个清掉（每次出牌前调，防止任何泄漏串到下一张牌）。</summary>
    internal static void ResetNarrowing()
    {
        NarrowToTargetDepth = 0;
        NarrowTarget = null;
        NarrowOnceTarget = null;
        _narrowOnceFrame = -1;
    }

    internal static void PopNarrowTo()
    {
        if (NarrowToTargetDepth > 0) NarrowToTargetDepth--;
        if (NarrowToTargetDepth == 0) NarrowTarget = null;
    }

    [HarmonyPrefix]
    public static bool Prefix(CombatState __instance, ref IReadOnlyList<Creature> __result)
    {
        try
        {
            // ★★ v0.2.1079：`ForceRelativeSide` 改成**按「阵营」锚定**（不再用计时器）。
            //   用户：「你怎么这么喜欢什么 3 秒 5 秒的开关，这我要打牌打快了是不是就不生效了，能不能从根上解决？」
            //   ⇒ 计时器确实会误伤（打快了就得清），已经删掉。现在改成**语义判据**：
            //   这个开关只在「它被设上时的那一侧」仍然有效；一旦战斗的 `CurrentSide` 换了，
            //   它就一定是一条**没来得及复位**的残留（她的遗物/药水效果都在同一侧内结算完），
            //   于是直接忽略并复位 —— 与手速无关，只与「回合有没有换过」有关。
            bool forceSide = UpdateForceSide(__instance);

            // ★★ v0.2.1192 —— **消耗次数铁律**（联机不同步「`RNG counter CombatTargets` 差 2」）：
            //
            // 反编译事实（`MegaCrit.Sts2.Core.Random.Rng`，见 Patches/AutoPlayTargetRngParity 的注释）：
            //   `NextItem` 在**列表为空**时提前 return（**不** ++`_counter`），列表非空时**必定**
            //   `NextInt(0, num)` ⇒ ++`_counter`（**只有 1 个元素也照样滚**）。
            // ⇒ 原版随机选目标的**消耗次数**只取决于「这一次调用发生了没有」和「列表空不空」，
            //   与我们「挑到谁」无关。所以本补丁（以及收窄）唯一**不允许**改的就是「空 / 不空」。
            //
            // 以前的漏洞：我们一边收窄/翻侧（只改挑谁，安全），一边在**少数分支里凭空造出**或
            // **凭空抹掉**非空列表（危险）—— 只要两端那一刻进的分支不同，同一张牌就会一端滚一次、
            // 另一端一次都不滚。这里把「空 / 不空」**钉成原版说了算**：原版这一刻是空表，我们就
            // 一律交还原版（返回空表），绝不凭空造人；原版非空时我们也不会返回空表
            // （唯一例外见下面两处「玩家侧已无活人」，那是同步状态，两端必然一致）。
            bool vanillaEmptyKnown = false, vanillaEmpty = false;
            bool VanillaEmptyNow()
            {
                if (!vanillaEmptyKnown)
                {
                    vanillaEmptyKnown = true;
                    vanillaEmpty = VanillaWouldBeEmpty(__instance);
                }
                return vanillaEmpty;
            }

            // ⓪ 「只打被锁定的那位」（群蛇形态的随机敌人）：优先级最高，直接给那一个。
            //    作用域版（Push/Pop）现在只剩兼容用；真正生效的是**一次性**版，
            //    这样它不会串到别人的牌上（播种只打一个人那次事故）。
            if (NarrowToTargetDepth > 0)
            {
                var only = NarrowTarget;
                if (only != null && only.IsAlive)
                {
                    if (VanillaEmptyNow()) return true;      // 原版此刻就是空表 ⇒ 不许我们造出 1 个
                    __result = new List<Creature> { only };
                    return false;
                }
            }

            if (ConsumeNarrowOnce(out var once) && once != null && once.IsAlive)
            {
                if (VanillaEmptyNow()) return true;          // 同上
                __result = new List<Creature> { once };
                return false;
            }

            // ① 豁免优先：「玩家施加、在她回合结算」的效果要打她，不能翻
            if (PlayerEffectDepth > 0) return true;
            if (ConsumeVanillaOnce()) return true;

            // ①-0 ★★★ v0.2.1631：**她自己喝药水**那些窗口里，残留的「真人出牌登记」不算数。
            //   药水不是牌 ⇒ 那段登记一定与药水无关；不压过去的话，`HittableEnemies` 会被
            //   ①a/①b 判成原版语义（= 她自己那一侧）⇒ 「对所有敌方生效」的药水打到自己人身上
            //   （2026-12-25 21:39 联机不同步就是这个）。这里与 ①a 用同一套写法（空表铁律照旧）。
            if (BossOwnActionDepth > 0)
            {
                var ownTargets = PlayerCharacters(__instance);
                if (ownTargets.Count == 0) ownTargets = PlayerCharacters(__instance, requireHittable: false);
                if (ownTargets.Count == 0)
                {
                    __result = Array.Empty<Creature>();
                    if (_ownActionLogs++ < 40)
                        Logger.Log("[CharBoss] 可命中敌人（她自己喝药水）：玩家侧已无活人 ⇒ 返回空表（打空，不打她自己）");
                    return false;
                }
                if (VanillaEmptyNow()) return true;          // 原版此刻是空表 ⇒ 不许我们造出非空
                __result = ownTargets;
                if (_ownActionLogs++ < 40)
                    Logger.Log($"[CharBoss] 可命中敌人（她自己喝药水）：按**玩家侧**解析 {ownTargets.Count} 名" +
                               $"（压过残留的真人出牌登记={RealPlayerCardDepth}）");
                return false;
            }

            // ①a ★★ v0.2.1005（玩家 2026-11-29 实测「亡灵契约师给队友上了灾厄」）：
            //     **正在结算的这张牌是谁的** —— 唯一完全由**联机同步数据**决定的判据，放在**所有豁免之前**。
            //
            // 为什么必须这么靠前（活日志 L25612/L25613，v0.2.1004 那一版）：
            //   `PLAY DEATHBRINGER (cost 2) self=NecrobinderBoss(side=Enemy) -> …`
            //   `群攻牌 DEATHBRINGER：HittableEnemies 解析到 4 个目标 [故障机器人(Enemy) | 亡灵契约师(Enemy) | …]`
            //   `翻侧状态（出牌前 DEATHBRINGER）：BossActingDepth=1 MultiTargetCardDepth=1 … 真人出牌登记=1 … 最近登记=2.3s前`
            //   ⇒ 「真人出牌登记」里残留着 2.3 秒前那局**玩家**的牌（它的 pop 漏了），
            //     ①b 的 `RealPlayerCardDepth > 0 && !RealPlayerCardStale()` 于是成立 ⇒ 走原版语义
            //     ⇒ 死亡使者的 21 层灾厄砸在**队友 Boss**身上（玩家看到的就是「给队友上了灾厄」）。
            //   牌主的阵营不会残留：`CardPlay` 一结算完就 pop，且由两端各自执行同一份动作 ⇒ 天然一致。
            if (TryActiveCardSide(out var cardSide, out var cardEntry))
            {
                if (cardSide != CombatSide.Enemy)
                {
                    if (_cardOwnerLogs++ < 200)
                        Logger.Log($"可命中敌人按「这张牌谁在打」解析：{cardEntry} 是玩家侧的牌 ⇒ 原版语义");
                    return true;
                }

                var targets = PlayerCharacters(__instance);
                if (targets.Count == 0) targets = PlayerCharacters(__instance, requireHittable: false);
                if (targets.Count == 0)
                {
                    // ★ v0.2.1042（用户 2026-12-02）：「所有地精都被斩死后，回响斩击的最后一段伤害会斩到
                    //   涂毒猎自己。应该直接打空」——玩家侧**一个活人都没有**了（崩坠地精小队被杀光 /
                    //   玩家全灭）时，交回原版就会把「敌人」解释成她自己那一侧 ⇒ 那一段打她自己。
                    //   这种情况一律返回空表（真的打空），不再交原版。
                    __result = Array.Empty<Creature>();
                    if (_cardOwnerLogs++ < 200)
                        Logger.Log($"[CharBoss] 可命中敌人：{cardEntry} 结算时玩家侧**已无活人** ⇒ 返回空表（打空，不打她自己）");
                    return false;
                }

                // ★★ v0.2.1192：原版此刻没有可命中的敌人（`Enemies` 里全都 `IsHittable == false`）
                //   ⇒ 交还原版返回**空表**。这是「空/不空」铁律的另一半：不许我们把 0 次消耗变成 1 次。
                if (VanillaEmptyNow()) return true;

                __result = targets;
                if (_cardOwnerLogs++ < 200)
                {
                    string overrideNote = (RealPlayerCardDepth > 0 && !RealPlayerCardStale())
                        ? "，**并覆盖了残留的「真人出牌登记」**" : string.Empty;
                    Logger.Log($"[CharBoss] 可命中敌人按「这张牌谁在打」解析：{cardEntry} 的牌主在敌方侧 ⇒ 翻成玩家侧" +
                               $" {targets.Count} 名{overrideNote}");
                }
                return false;
            }

            // ①b ★ v0.2.293：**真人玩家自己的牌正在结算** ⇒ 一律走原版，不翻。
            //     （玩家被打 →「百年积木」在敌方回合抽牌 →「地狱狂徒」自动打出那几张打击，
            //      若不豁免就会在「玩家侧」里选靶 ⇒ 玩家自己的打击打自己；
            //      详见 RealPlayerCardDepth 的注释）
            //     ⚠ v0.2.1005：这条只是「没有正在结算的牌」时的兜底 —— 上面的 ①a 已经用牌主阵营
            //       覆盖了「确实是玩家的牌」的情形；这里剩下的意义是**玩家侧的非卡牌效果**。
            if (RealPlayerCardDepth > 0 && !RealPlayerCardStale()) return true;

            // ①c ★ 2026-11-08（斗蛐蛐红队实测「打自己」）：出手的 Boss 本身在**玩家侧**时，
            //     `HittableEnemies` 的原版语义（`Enemies` = 对面蓝队）已经是正确的，
            //     再翻成「玩家侧」就等于让她打自己和队友。⇒ 这段窗口里一律走原版。
            if (PlayerSideBossDepth > 0) return true;

            // ② 敌方回合（她出牌的时段）才翻；玩家回合一律走原版
            // ★ v0.2.308：除了「敌方回合」，**她在出手的窗口内**（`BossActingDepth > 0`，覆盖
            //   AutoPlay 整条 await 链）和「摸牌堆自动打出」窗口（`ForceRelativeHold > 0`）也要翻
            //   —— 否则「倾泻」这类延迟结算的自动出牌会在阵营已经翻回玩家之后才选靶，
            //   于是按敌方阵营解析 ⇒ 打她自己。
            // ★ v0.2.1079：这里读的是 `forceSide`（已按阵营锚定校验过的那个），不是裸的 bool。
            if (!forceSide && ForceRelativeHold <= 0
                && BossActingDepth <= 0
                && __instance.CurrentSide != CombatSide.Enemy) return true;

            // ②b ★ v0.2.238（玩家 2026-10-30 反馈「小怪关不同步」时查出来的）：**只有我们的角色 Boss
            //    在场时**才允许翻。以前这里没有任何闸门 ⇒ **普通战斗**的敌方回合也会把「可命中敌人」
            //    翻成玩家侧，等于替所有怪物 / 别的模组改了选靶语义：
            //      · 单机时只是「行为与原版不同」（还顺手盖掉了一些别的模组的选靶 bug，所以没人发现）；
            //      · **联机时它会变成不同步的源头** —— 只要有一台机器没装本模组 / 版本不同 /
            //        本模组没加载成功，两端在敌方回合算出来的目标就不是同一批 ⇒ 战斗状态必然分叉。
            //    正常 Boss 战不受影响（她一定在 `Enemies` 里）；普通战斗现在 100% 走原版。
            if (!forceSide && ForceRelativeHold <= 0 && BossActingDepth <= 0
                && !CharacterBosses.Core.BossShadowPets.BossFightActive(__instance))
            {
                if (_noBossSkipLogged++ < 3)
                {
                    Logger.Log("[CharBoss] 这一场没有角色 Boss（普通战斗 / 别的模组的战斗）⇒ " +
                               "HittableEnemies 走原版，不做「翻成玩家侧」的改动");
                }
                return true;
            }

            // ③ 翻成**真人玩家**（细节见下面注释）
            //
            // ⚠ 只挑真人玩家，**不带上玩家侧的召唤物/宠物**（用户 2026-10-24 实测：
            //   玩家玩「猫坠」的史莱姆老大，分裂出来的小史莱姆被她的毒牌一起上了毒）。
            //   `PlayerCreatures` 是「玩家侧的所有生物」（真人 + 他们的宠物），
            //   直接用它当靶子就等于「她的 AOE/随机选靶会波及玩家的召唤物」——
            //   而设计上她的牌只该打玩家本人。判据：`Player != null && Monster == null`。
            var players = PlayerCharacters(__instance);

            // 「可命中」在**战斗刚开始**时可能对玩家也是 false（那时还没有真正进入出牌阶段），
            // 于是原版分支会把「敌人」解释回 Boss 自己这边 → 红面具的虚弱加到了她自己身上、
            // 玩家身上一层都没有（用户实测：战斗第一回合 weak=0）。
            // 兜底：只要玩家侧有活着的真人玩家，就用它们 —— 反正语义上这里就是要打玩家。
            if (players.Count == 0)
                players = PlayerCharacters(__instance, requireHittable: false);

            // 玩家侧**一个活人都没有了**（崩坠地精小队被杀光 / 玩家全灭）⇒ 打空，绝不交原版
            //（交原版就会把「敌人」解释成她自己那一侧，最后一段变成打她自己 —— 用户 2026-12-02）。
            if (players.Count == 0)
            {
                __result = Array.Empty<Creature>();
                if (_noBossSkipLogged++ < 3)
                    Logger.Log("[CharBoss] 可命中敌人：玩家侧已无活人 ⇒ 返回空表（打空）");
                return false;
            }

            // ★★ v0.2.1192：同上 —— 原版此刻是空表时不许我们造出非空表（会把 0 次消耗变成 1 次）。
            if (VanillaEmptyNow()) return true;

            __result = players;
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static CombatSide? _forceSideAnchor;
    private static bool _forceSideSeen;
    private static int _forceSideStaleLogs;

    /// <summary>
    /// 读一次 `ForceRelativeSide`，并**按阵营锚定**（v0.2.1079，取代 v0.2.1078 那个 3 秒计时器）。
    ///
    /// 用户：「你怎么这么喜欢什么 3 秒 5 秒的开关，这我要打牌打快了是不是就不生效了，能不能从根上解决？」
    /// —— 对，计时器会误伤。这里换成**纯语义**判据，和手速 / 帧数 / 时间都无关：
    ///
    /// 这个开关只服务于「她自己的遗物 / 药水效果在**同一侧的行动窗口内**结算」
    /// （`BossPotions.DrinkAsync`、`BossHookBridge` 战斗开始的遗物钩子）。
    /// 这类效果**绝不跨阵营** ⇒ 只要 `CombatState.CurrentSide` 从「设开关时那一侧」变了，
    /// 那条开关就一定是**没跑到 finally 的残留**（唯一的例外是跨 await 的挂死），忽略并复位。
    ///
    /// 这样：手快手慢都无影响（同一侧内一直有效）；残留最多活到「本侧结束」，
    /// 不会再污染下一回合玩家自己的牌（用户遇到的「大限已至按玩家自己的灾厄算」就是污染下一回合的样子）。
    /// </summary>
    private static bool UpdateForceSide(CombatState state)
    {
        try
        {
            if (!ForceRelativeSide)
            {
                _forceSideSeen = false;      // 下一次被设上时重新锚定
                _forceSideAnchor = null;
                return false;
            }

            if (!_forceSideSeen)
            {
                _forceSideSeen = true;
                _forceSideAnchor = state.CurrentSide;   // 刚被设上 ⇒ 钉住当时的阵营
                return true;
            }

            if (_forceSideAnchor.HasValue && _forceSideAnchor.Value != state.CurrentSide)
            {
                ClearStaleForceRelativeSide();
                return false;
            }
            return true;
        }
        catch { return ForceRelativeSide; }
    }

    /// <summary>阵营换过 ⇒ 这条开关是残留，复位并记一行（每场前 5 次）。</summary>
    private static void ClearStaleForceRelativeSide()
    {
        try
        {
            var anchor = _forceSideAnchor;
            ForceRelativeSide = false;
            _forceSideAnchor = null;
            _forceSideSeen = false;
            if (_forceSideStaleLogs++ < 5)
            {
                Logger.Log($"[CharBoss] 翻侧开关 ForceRelativeSide 跨了阵营（设开关时={anchor?.ToString() ?? "?"}、" +
                           "现在已换侧）⇒ 判定为「finally 没跑到」的残留，忽略并复位。" +
                           "若不复位，玩家自己的牌在预览/选靶时会把「敌人」解析成玩家侧" +
                           "（用户 2026-12-03：大限已至读成了玩家自己的灾厄层数）");
            }
        }
        catch { /* 纯兜底 */ }
    }

    /// <summary>
    /// **原版这一刻的 `HittableEnemies` 会不会是空表**（= `CombatState.Enemies.Where(e =&gt; e.IsHittable)` 有没有元素）。
    ///
    /// 为什么必须问这一句（v0.2.1192，反编译实证）：
    /// <code>
    /// // MegaCrit.Sts2.Core.Random.Rng
    /// public T? NextItem&lt;T&gt;(IEnumerable&lt;T&gt; items) {
    ///     int num = Enumerable.Count(items);
    ///     if (num == 0) return default(T);   // 空表 ⇒ **不** ++_counter（0 次消耗）
    ///     int num2 = NextInt(0, num);        // 非空 ⇒ **必** ++_counter（1 个元素也滚）
    ///     ...
    /// }
    /// </code>
    /// 于是「消耗次数」只取决于**空 / 不空**和**调用发生没发生**，与列表长度、与我们挑到谁完全无关。
    /// 原版这条判据用的是**同步数据**（谁死了、谁 `IsHittable`），两端必然一致；
    /// 而本模组「翻不翻侧 / 收不收窄」用的是**本机记账**（深度计数、时间窗、出牌登记…），两端可能不同。
    /// ⇒ 只要把「空 / 不空」钉成「原版说了算」，本补丁就再也不可能改变随机数的消耗次数。
    /// </summary>
    internal static bool VanillaWouldBeEmpty(CombatState state)
    {
        try
        {
            var enemies = state.Enemies;
            if (enemies == null) return false;
            for (int i = 0; i < enemies.Count; i++)
            {
                var each = enemies[i];
                if (each == null) continue;
                try { if (each.IsHittable) return false; }
                catch { return false; }        // 读不出来 ⇒ 按「非空」处理（保持原行为）
            }
            if (_emptyParityLogs++ < 3)
            {
                Logger.Log("[CharBoss] 可命中敌人：原版这一刻**本来就没有**可命中的敌人" +
                           "（Enemies 里全都 IsHittable=false）⇒ 原样交还原版。" +
                           "这样「空 / 不空」两端都与原版一致，Rng.CombatTargets 的消耗次数才恒等");
            }
            return true;
        }
        catch { return false; }
    }

    private static int _emptyParityLogs;

    /// <summary>玩家侧的**真人玩家**生物（排除宠物/召唤物）。</summary>
    private static List<Creature> PlayerCharacters(CombatState state, bool requireHittable = true)
    {
        var list = new List<Creature>();
        try
        {
            // ★ v0.2.529（玩家 2026-11-09 反馈「炼药猎的部分药水效果会翻倍，比如镣铐药水」）：
            //   「对所有敌方生效」的药水（镣铐药水 / 爆炸安瓿…）在反编译里都是
            //   `PowerCmd.Apply<X>(ctx, combatState.HittableEnemies, …)` / `Damage(… HittableEnemies …)`，
            //   也就是**这份列表里有几只就结算几次**。以前这里没有任何去重 ⇒ 只要 `PlayerCreatures`
            //   里同一个生物出现两次（或某个宠物没被 `Monster != null` / `IsPet` 两条判据挡住），
            //   那位玩家身上就会吃到**两份**药水效果（镣铐 = 力量 -7 变 -14，正是玩家说的「翻倍」）。
            //   这里按**引用**去重：同一只生物在一份「敌人列表」里出现两次永远是 bug。
            var seen = new HashSet<Creature>();
            foreach (var creature in state.PlayerCreatures)
            {
                if (creature == null || creature.Monster != null || creature.Player == null) continue;  // 宠物/召唤物跳过
                // 再明确排一次「宠物」（玩家侧的奥斯提、召唤物…）。`Creature.IsPet` 看的是 `PetOwner`，
                // 比 `Player == null` 更准（有些宠物身上也带着 Player 引用）——
                // 用户 2026-10-27 让核对「群蛇形态会不会打到玩家的奥斯提/火炬头」时补的这一道。
                try { if (creature.IsPet) continue; } catch { /* 忽略 */ }
                if (requireHittable ? !creature.IsHittable : (!creature.IsAlive || creature.IsDead)) continue;
                if (!seen.Add(creature)) continue;     // ★ 同一只只算一次
                list.Add(creature);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }
}

/// <summary>
/// 让 Boss 名下的**装饰性随从**（佩尔的士兵）不再是「可命中敌人」。
///
/// 用户实测反馈原话：「我不是让你把佩尔的士兵单独搞成一个敌人……它不应该是能承伤的」。
/// 它放在 Boss 这一侧（＝真实玩家眼里的敌方侧），所以默认会进 <c>HittableEnemies</c>：
/// 玩家能点它、AOE 会扫到它、它头上还挂着血条 —— 看起来就是个独立敌人。
/// 这里把「已登记为影子随从」的生物从结果里摘掉（登记见 <c>BossShadowPets</c>），
/// 于是它打不到、也不再是合法目标，只剩形象。
///
/// 注意：**奥斯提不算**（它是真随从，该承伤），见 <c>BossShadowPets.Update</c> 里的跳过分支。
/// </summary>
[HarmonyPatch(typeof(CombatState), "get_HittableEnemies")]
public static class ShadowPetNotHittablePatch
{
    [HarmonyPostfix]
    public static void Postfix(CombatState __instance, ref IReadOnlyList<Creature> __result)
    {
        try
        {
            if (__result == null || __result.Count == 0) return;
            // 零开销闸门：既没有登记过的装饰性随从、这间房里也没有我们的角色 Boss → 直接放行。
            // ⚠ 以前只看 `HasKnownPets`：亡灵契约师**没有**装饰性随从（她只有奥斯提，不登记进 Known），
            //   于是这里一直放行 ⇒ 她的奥斯提留在「可命中敌人」里，被崩坠「转嫁疼痛」
            //   （随机取一只 HittableEnemies）选中并掉血（测试玩家 2026-10-23 实测）。
            if (!CharacterBosses.Core.BossShadowPets.HasKnownPets &&
                !CharacterBosses.Core.BossShadowPets.BossFightActive(__instance)) return;

            List<Creature>? kept = null;
            for (int i = 0; i < __result.Count; i++)
            {
                var creature = __result[i];
                // 奥斯提（她真正的随从）也不能被点到/被群攻波及 ——
                // 用户设计：只有「替亡灵契约师挡下未被格挡的攻击伤害」时它才掉血。
                bool isOsty = CharacterBosses.Core.BossOsty.IsBossOsty(creature);
                // ★ v0.2.1377（用户 2026-12-17：「群攻牌会错误的使瓦皮受到双倍伤害。
                //   应该像奥斯提一样不受群攻影响（不可被选中，只会承伤）」）：
                //   瓦皮被《瓦皮的忠诚》吸伤 ⇒ 它**不能再自己出现在群攻目标表里**，
                //   否则同一张群攻牌打两遍（一遍打主人被转嫁过来、一遍直接打它）。
                //   和奥斯提同一处理：从 `HittableEnemies` 里摘掉（伤害照旧由转嫁入口结算）。
                bool isWuppy = CharacterBosses.Core.BossWuppy.IsBossWuppy(creature);
                bool drop = creature == null || !creature.IsAlive
                            || CharacterBosses.Core.BossShadowPets.IsShadowPet(creature)
                            || isOsty
                            || isWuppy;
                if (isOsty && NoteOstyDropped())
                {
                    Logger.Log("[CharBoss] 奥斯提已从「可命中敌人」里摘掉" +
                               "（选靶不会再挑它；本场只报一次）");
                }
                if (drop && kept == null)
                {
                    kept = new List<Creature>(__result.Count);
                    for (int j = 0; j < i; j++) kept.Add(__result[j]);
                }
                else if (!drop && kept != null)
                {
                    kept.Add(creature);
                }
            }

            if (kept == null) return;          // 一个都没摘掉 → 保持原结果
            if (kept.Count == 0) return;       // 摘空了就别摘（免得出现「谁都打不到」的死结）
            __result = kept;
        }
        catch
        {
            /* 出错就用原结果，绝不影响战斗 */
        }
    }

    /// <summary>「奥斯提被摘掉」的日志只报一次（每场战斗重置见 <c>ResetDroppedLog</c>）。</summary>
    private static bool _ostyDroppedLogged;

    private static bool NoteOstyDropped()
    {
        if (_ostyDroppedLogged) return false;
        _ostyDroppedLogged = true;
        return true;
    }

    /// <summary>每场战斗重新允许报一次（由 <c>BossShadowPets.ResetDiagnostics</c> 调）。</summary>
    internal static void ResetDroppedLog() => _ostyDroppedLogged = false;
}

/// <summary>
/// 更根本的一刀：让装饰性随从（佩尔的士兵）在**任何**判定里都「不可被命中」。
///
/// 为什么光过滤 <c>HittableEnemies</c> 不够（用户实测：「随机攻击牌（如连续反弹）有可能攻击到
/// 储君的佩尔的士兵」）：那张牌的选靶是
/// <code>
/// enemy = Owner.RunState.Rng.CombatTargets.NextItem(CombatState.HittableEnemies);
/// </code>
/// 一旦有任何一条路径绕过那个属性（或者取到的是缓存的旧列表），我们就拦不住。
/// 而 <c>Creature.IsHittable</c> 的定义是
/// <code>
/// get { if (IsDead) return false; if (!Hook.ShouldAllowHitting(CombatState, this)) return false; return true; }
/// </code>
/// 所以在这里把它按成 false，等于**所有**选靶路径（手动点选、随机选靶、群体扫射）都拿不到它。
/// 判据仍是「已登记的影子随从」，奥斯提不登记，不受影响。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.ShouldAllowHitting))]
public static class ShadowPetNeverHittablePatch
{
    [HarmonyPostfix]
    public static void Postfix(Creature creature, ref bool __result)
    {
        try
        {
            if (!__result) return;                       // 本来就不让打 → 不用管
            if (!CharacterBosses.Core.BossShadowPets.IsShadowPet(creature)) return;

            __result = false;
            if (CharacterBosses.Core.BossShadowPets.NoteBlockedHit(creature))
            {
                Logger.Log($"[CharBoss] {creature.Name} 被判定为不可命中（装饰性随从，本场只报一次）");
            }
        }
        catch
        {
            /* 出错就保持原结果 */
        }
    }
}

/// <summary>
/// 「给它加个爪牙」——直接在**判定层**把装饰性随从算成次要敌人，不依赖那层 MinionPower。
///
/// 反编译：
/// <code>
/// public bool IsSecondaryEnemy => Side == Enemy &amp;&amp; Powers.Any(p => p.OwnerIsSecondaryEnemy);
/// public bool IsPrimaryEnemy   => Side != Enemy ? false : !IsSecondaryEnemy;
///
/// // CombatManager.IsCombatEnding
/// if (State.Enemies.Any(e => e != null &amp;&amp; e.IsAlive &amp;&amp; e.IsPrimaryEnemy)) return false;
/// </code>
/// 原来我们是靠 <c>PowerCmd.Apply&lt;MinionPower&gt;</c>（异步 fire-and-forget）来达成同一条判定，
/// 但它没落地时士兵就还是 primary enemy ⇒ 储君死了战斗也不结束（用户实测两次）。
/// 这里直接把 <c>IsSecondaryEnemy</c> 按成 true：等价于「官方爪牙」，
/// 不改任何其它行为（不加攻击、不加血、不影响承伤逻辑）。
/// </summary>
[HarmonyPatch(typeof(Creature), "get_IsSecondaryEnemy")]
public static class ShadowPetIsSecondaryEnemyPatch
{
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, ref bool __result)
    {
        try
        {
            if (__result) return;                                    // 本来就是次要敌人 → 不用管
            if (CharacterBosses.Core.BossShadowPets.IsShadowPet(__instance)) __result = true;
        }
        catch
        {
            /* 保持原结果 */
        }
    }
}

/// <summary>
/// 同一件事再堵一层，直接堵 <c>IsPrimaryEnemy</c> 本身。
///
/// 为什么要重复：<c>IsPrimaryEnemy => Side==Enemy &amp;&amp; !IsSecondaryEnemy</c>，
/// 而 JIT 很可能把那个属性 getter **内联**进 <c>IsPrimaryEnemy</c> 里 ——
/// Harmony 补的是方法入口，内联掉的调用就绕过了补丁。直接补「被读的那一个」最稳。
/// </summary>
[HarmonyPatch(typeof(Creature), "get_IsPrimaryEnemy")]
public static class ShadowPetNotPrimaryEnemyPatch
{
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, ref bool __result)
    {
        try
        {
            if (!__result) return;
            if (CharacterBosses.Core.BossShadowPets.IsShadowPet(__instance)) __result = false;
        }
        catch
        {
            /* 保持原结果 */
        }
    }
}

/// <summary>
/// ★ v0.2.1583 兜底：**她已经倒下之后，剩下的装饰性随从绝不能拦住战斗结算**。
///
/// 反编译 <c>CombatManager.IsCombatEnding</c>（整场胜负的唯一判据）：
/// <code>
/// if (!turnState.IsInProgress) return false;
/// if (turnState.PendingLoss != null) return true;
/// if (State.Enemies.Any(e =&gt; e != null &amp;&amp; e.IsAlive &amp;&amp; e.IsPrimaryEnemy)) return false;
/// if (Hook.ShouldStopCombatFromEnding(State)) return false;
/// return true;
/// </code>
/// 「佩尔的士兵」只要还活着、又没吃到爪牙标记，最后那一行就永远轮不到 ——
/// 玩家会卡在「她死了但这一场不结算」的空回合里（2026-12-23 手机端实测：
/// 她 16:46:31 就倒了，玩家又白拿了 3 个空回合，`godot.log` 里
/// `Monster PAELS_LEGION performing move NOTHING_MOVE` 一直刷，整场没有一次
/// `Wrote … current_run.save` ⇒ `EndCombatInternal` 根本没跑）。
///
/// 前面两层（`BossShadowPets.KillShadowPet` 真的把它弄死 + 登记表不再中途清空）是主修；
/// 这里在**判定点**再兜一刀：场上已有我们一只**死掉**的 Boss、其余活着的敌人全是她的随从、
/// 而且原版没有「不许结束」的否决 ⇒ 直接按「可以结束」算。
/// 她活着时一行都不碰（`bossDead` 不成立就直接返回）。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "IsCombatEnding")]
public static class BossDeadPetsDoNotBlockWinPatch
{
    // ⚠ `CombatTurnState` 在游戏程序集里是 internal ⇒ 这里参数声明成 object，
    //   成员靠反射读（这条补丁只是兜底，读不到就当没发生）。
    [HarmonyPostfix]
    public static void Postfix(object turnState, ref bool __result)
    {
        try
        {
            if (__result) return;                                   // 原版已经说「可以结束」
            if (turnState == null) return;

            var t = turnState.GetType();
            if (t.GetProperty("IsInProgress")?.GetValue(turnState) is not bool inProgress || !inProgress) return;
            if (t.GetProperty("PendingLoss")?.GetValue(turnState) != null) return;
            if (t.GetProperty("State")?.GetValue(turnState) is not ICombatState state) return;

            bool bossDead = false;
            bool otherPrimary = false;
            foreach (var e in state.Enemies)
            {
                if (e == null) continue;
                if (e.Monster is CharacterBosses.Monsters.CharBossMonster)
                {
                    if (!e.IsAlive) bossDead = true;
                    else otherPrimary = true;                       // 她还活着 ⇒ 当然不能结束
                    continue;
                }
                if (!e.IsAlive) continue;
                if (e.IsPrimaryEnemy && !IsHerAdd(e)) otherPrimary = true;
            }
            if (!bossDead || otherPrimary) return;
            if (MegaCrit.Sts2.Core.Hooks.Hook.ShouldStopCombatFromEnding(state)) return;

            __result = true;
            Logger.Log("[CharBoss] 结算兜底：她已经倒下、敌人里只剩她的随从 ⇒ 判定这一场可以结束" +
                       "（否则玩家会卡在「她死了却结算不了」的空回合里）");
        }
        catch { /* 出错就用原结果 */ }
    }

    /// <summary>这只敌方生物是不是「我们 Boss 带出来的东西」（佩尔的士兵 / 她召的仆从 / 影子玩家的宠物）。</summary>
    private static bool IsHerAdd(Creature e)
    {
        try
        {
            if (CharacterBosses.Core.BossShadowPets.IsShadowPet(e)) return true;
            string entry = e.Monster?.Id.Entry ?? e.Name ?? string.Empty;
            if (entry.Contains("PAELS", System.StringComparison.OrdinalIgnoreCase)) return true;
            if (entry.Contains("MINION", System.StringComparison.OrdinalIgnoreCase)) return true;
            return e.PetOwner != null;
        }
        catch { return false; }
    }
}

/// <summary>
/// 装饰性随从（佩尔的士兵）不属于任何人的「对手」—— 这是随机/弹跳类攻击的真实选靶来源。
///
/// 探针实测（用户反馈「连续反弹还是打得到佩尔的士兵」，日志抓到的其实是另一张牌）：
/// <code>
/// [Hook] BeforeCardPlayed card=RICOCHET … perHit=2.25 hits=4 targets=2
/// [CharBoss] ⚠ 佩尔的士兵 受到了伤害 2.25（未格挡=2，props=Move）
/// </code>
/// 反编译 <c>AttackCommand.Execute</c>：随机选靶用的是
/// <code>
/// validTargets = _combatState.GetOpponentsOf(Attacker);   // ← 不是 HittableEnemies！
/// singleTarget = combatTargets.NextItem(validTargets);
/// </code>
/// 所以只拦 <c>HittableEnemies</c> / <c>IsHittable</c> 都拦不住弹跳类牌 ——
/// 必须把「谁的对手列表里」这一层也摘掉。
/// </summary>
[HarmonyPatch(typeof(CombatState), nameof(CombatState.GetOpponentsOf))]
public static class ShadowPetNotAnOpponentPatch
{
    private static int _narrowed;

    [HarmonyPostfix]
    public static void Postfix(Creature creature, ref IReadOnlyList<Creature> __result)
    {
        try
        {
            // ① 摘掉装饰性随从 / 奥斯提（原逻辑）
            //    闸门同时认「有我们的 Boss」：亡灵契约师没有装饰性随从，只看 HasKnownPets
            //    会让这段整段跳过 ⇒ 她的奥斯提进「对手列表」被随机攻击/转嫁疼痛选中。
            bool bossFight = CharacterBosses.Core.BossShadowPets.BossFightActive(creature?.CombatState);
            if (__result != null && __result.Count > 0
                && (CharacterBosses.Core.BossShadowPets.HasKnownPets || bossFight))
            {
                List<Creature>? kept = null;
                for (int i = 0; i < __result.Count; i++)
                {
                    var each = __result[i];
                    if (each != null && each.IsAlive
                        && !CharacterBosses.Core.BossShadowPets.IsShadowPet(each)
                        && !CharacterBosses.Core.BossOsty.IsBossOsty(each)    // 奥斯提同样不算「可打的对手」
                        && !CharacterBosses.Core.BossWuppy.IsBossWuppy(each)) // 瓦皮同理：只承伤、不可被选中
                    {
                        kept?.Add(each);
                        continue;
                    }
                    if (kept == null)
                    {
                        kept = new List<Creature>(__result.Count);
                        for (int j = 0; j < i; j++) kept.Add(__result[j]);
                    }
                }
                if (kept != null && kept.Count > 0) __result = kept;   // 一个都没摘 / 摘空了 → 保持原结果
            }

            // ② 多人「跟踪锁定」：我们 Boss 的**对手列表只保留它锁定的那名玩家**。
            //
            // 为什么在这里拦（反编译确认过的两条路径都走它）：
            //   · `AttackCommand.Execute` 的**随机**选靶：`validTargets = GetOpponentsOf(Attacker)`；
            //   · 充能球（闪电 / 黑暗）的选靶：`GetOpponentsOf(orb.Owner.Creature).Where(IsHittable)` 再随机取一个。
            // 以前这两处会从「所有玩家」里随机挑 ⇒ 没被锁定的玩家也会被充能球打（用户实测）。
            //
            // ⚠ **群攻不受影响**：已核对 CrushUnder / Thunderclap / DaggerSpray / EchoingSlash 四张，
            //   它们走的是 `HittableEnemies` + `TargetingAllOpponents`，根本不经过这条。
            NarrowToLockedPlayer(creature, ref __result);

            // ③ ★ v0.2.841（玩家 2026-11-20：「我用机宝对战打击战的时候电球怎么电自己了」）：
            //    **真人玩家**的「对手列表」里绝不该出现**别的真人玩家**。
            //    闪球的被动/激发就是拿这份列表随机取一个目标（反编译 `LightningOrb.ApplyLightningDamage`：
            //    `GetOpponentsOf(Owner.Creature).Where(IsHittable)` → `NextItem`）⇒ 一旦这份列表里
            //    混进了玩家侧的自己人（我们为角色 Boss 做的翻侧/收窄窗口在某些时序下会漏到这条路径上），
            //    表现就是「电球电自己」。这里按「同侧 + 没有怪物（= 真人玩家）」摘掉，宠物不受影响。
            DropSameSideRealPlayers(creature, ref __result);
        }
        catch
        {
            /* 出错就用原结果 */
        }
    }

    /// <summary>
    /// 「真人玩家的对手列表里不能有别的真人玩家」（v0.2.841）。
    /// 判据收到最紧：**提出询问的必须是真人玩家**（`Monster == null && Player != null`），
    /// 被摘掉的必须是**同一侧且没有怪物**的生物（= 真人玩家本人；宠物 / 我们的影子玩家都不动）。
    /// </summary>
    private static int _sameSideDropLogs;

    private static void DropSameSideRealPlayers(Creature creature, ref IReadOnlyList<Creature> result)
    {
        try
        {
            if (result == null || result.Count == 0) return;
            if (creature?.Monster != null || creature.Player == null) return;   // 只针对真人玩家提问

            List<Creature>? kept = null;
            for (int i = 0; i < result.Count; i++)
            {
                var c = result[i];
                bool drop = c != null && c.Monster == null && c.Side == creature.Side
                            && !ReferenceEquals(c, creature);
                if (drop && kept == null)
                {
                    kept = new List<Creature>(result.Count);
                    for (int j = 0; j < i; j++) kept.Add(result[j]);
                }
                else if (!drop && kept != null)
                {
                    kept.Add(c);
                }
            }
            if (kept == null || kept.Count == 0) return;   // 没摘 / 摘空了 → 保持原结果

            result = kept;
            if (_sameSideDropLogs++ < 10)
            {
                Logger.Log("[CharBoss] 选靶兜底：真人玩家的「对手列表」里混进了同侧真人玩家 ⇒ 已摘掉" +
                           "（充能球被动/激发就是从这份列表里随机取目标的，不摘就会「电自己」）");
            }
        }
        catch { /* 忽略，保持原结果 */ }
    }
    /// <summary>把「我们 Boss 的对手列表」收窄成它锁定的那名玩家（单人局不做任何事）。</summary>
    private static void NarrowToLockedPlayer(Creature creature, ref IReadOnlyList<Creature> result)
    {
        try
        {
            if (result == null || result.Count <= 1) return;
            if (creature?.Monster is not CharacterBosses.Monsters.CharBossMonster boss) return;
            if (CharacterBosses.Core.BossLockOn.RealPlayerCount(creature.CombatState) < 2) return;   // 单人：原样

            // ⚠ v0.2.162：**这里不再看 `MultiTargetCardDepth`**。
            //
            // 以前「正在打一张群攻牌时，整段不许收窄」（v0.2.141）—— 那会的豁免是**按时间窗**给的，
            // 于是那张群攻牌结算过程中**嵌套触发**的任何随机伤害（充能球被动、别的随机单体）
            // 也一起被放宽了，等于让随机伤害打到了没被锁的人。
            // 现在豁免改在**攻击本身**上判（`AoeAttackNotNarrowedPatch`：只有真正的
            // `TargetingAllOpponents` 才把结果恢复成全部对手；`IsRandomlyTargeted` 一律不放宽），
            // 所以收窄这里是**唯一口径**：单体、随机单体、随机多段统统只留锁定玩家。
            // `MultiTargetCardDepth` 仍由 `CharBossMonster` 递增/递减，但**不再参与判定**（留作诊断）。
            if (HittableEnemiesSidePatch.SkipNarrowDepth > 0) return;

            var victim = CharacterBosses.Core.BossLockOn.TargetFor(boss)?.Creature;
            if (victim == null || !victim.IsAlive) return;             // 锁的人没了：交给原版
            if (!result.Contains(victim)) return;                      // 他本来就不在候选里：别硬塞

            bool hasOther = false;
            foreach (var c in result)
            {
                if (ReferenceEquals(c, victim)) continue;
                hasOther = true;
                break;
            }
            if (!hasOther) return;

            int before = result.Count;
            result = new List<Creature> { victim };
            if (_narrowed++ < 40)
            {
                Logger.Log($"[CharBoss] 选靶收窄：{boss.Id.Entry} 的对手列表只留锁定玩家" +
                           $"（原来 {before} 项 → 1）");
            }
        }
        catch { /* 忽略，保持原结果 */ }
    }
}

/// <summary>
/// **群攻攻击一律不被「跟踪锁定」收窄** —— 判据是**这次攻击本身是不是多目标**，
/// 而不是「这张牌是不是我们自己的代码打出去的」。
///
/// 为什么必须有这一层（用户 2026-10-29 追问「翻越撑击不是群攻」暴露出来的漏洞）：
///   v0.2.141 的豁免只写在 `CharBossMonster` 的 `CardCmd.AutoPlay` 前后
///   （`HittableEnemiesSidePatch.MultiTargetCardDepth`），也就是**只覆盖我们主动打出的牌**。
///   而「奇巧」（`CardKeyword.Sly`）牌是**被丢弃后由原版自己打出去的** ——
///   反编译 `CardCmd.&lt;DiscardAndDraw&gt;d__4`：
///   <code>
///   foreach (CardModel sly in slyCards)
///       await AutoPlay(choiceContext, sly, null, AutoPlayType.SlyDiscard);
///   </code>
///   这条路径完全在我们的 `AutoPlay` 包装之外 ⇒ 那一刻 `MultiTargetCardDepth == 0`
///   ⇒ 翻越撑击（`FlickFlack`：`TargetType.AllEnemies`、「对所有敌人造成 7 点伤害」、
///   带 `CardKeyword.Sly`，由「早有准备」丢掉后免费打出）被收窄成**只打被锁定的那名玩家**。
///   同一个漏洞还覆盖：爆发/复制药水的重放、瓶中精灵、任何别的 mod 代打、以及将来新增的
///   自动打出机制 —— 所以豁免必须挂在**攻击经过的那个唯一汇合点**上。
///
/// 汇合点（反编译 `AttackCommand.GetPossibleTargets`）：
/// <code>
/// if (IsSingleTargeted) return new ReadOnlySingleElementList&lt;Creature&gt;(_singleTarget);
/// if (IsMultiTargeted) {
///     if (_sourceType == SourceType.Monster) return _combatState.PlayerCreatures;
///     return _combatState.GetOpponentsOf(Attacker);      // ← 群攻牌走这条，被我们收窄了
/// }
/// </code>
/// 这里 Postfix：**多目标攻击**的结果如果退化成了 1 个对手，就用「暂停收窄」的方式重算一次完整列表。
/// 只认 `IsMultiTargeted`，所以单目标 / 随机单体攻击照旧跟着锁定走（那是设计要的行为）。
/// </summary>
[HarmonyPatch(typeof(AttackCommand), "GetPossibleTargets")]
public static class AoeAttackNotNarrowedPatch
{
    private static readonly System.Reflection.FieldInfo? CombatStateField =
        typeof(AttackCommand).GetField("_combatState",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private static int _fixed;

    [HarmonyPostfix]
    public static void Postfix(AttackCommand __instance, ref IReadOnlyList<Creature> __result)
    {
        try
        {
            // 只处理「多目标」攻击：`TargetingAllOpponents` 之后 `IsMultiTargeted == true`。
            if (__instance == null || !__instance.IsMultiTargeted) return;

            // ⚠ **随机目标**不算群攻！`TargetingRandomOpponents` 也是把 `_combatState` 填上
            //   ⇒ `IsMultiTargeted` 同样为 true，但它其实每次只打**一个**随机对手
            //   （连续反弹 Ricochet 就是这种）。收窄成「只打被锁定的那位」是**设计要的**行为，
            //   绝不能在这里被「恢复成全部对手」——用户 2026-10-29 实测：连续反弹打到了没被锁的玩家。
            //   原版给了现成的判据 `IsRandomlyTargeted`（反编译 `TargetingRandomOpponents` 里置 true）。
            try { if (__instance.IsRandomlyTargeted) return; } catch { /* 读不到就按群攻处理 */ }

            // 单人局没有任何收窄，不用管。
            var attacker = __instance.Attacker;
            if (attacker?.Monster is not CharacterBosses.Monsters.CharBossMonster boss) return;

            var combat = CombatStateField?.GetValue(__instance) as ICombatState;
            if (combat == null) return;
            if (CharacterBosses.Core.BossLockOn.RealPlayerCount(combat) < 2) return;

            // 只在「确实被收窄了」时动手：原结果只剩 1 个目标，而完整对手列表更多。
            int have = __result?.Count ?? 0;
            if (have > 1) return;        // 没被收窄（或本来就多于 1 个）⇒ 原样

            IReadOnlyList<Creature>? full = null;
            HittableEnemiesSidePatch.SkipNarrowDepth++;
            try { full = combat.GetOpponentsOf(attacker); }
            finally
            {
                if (HittableEnemiesSidePatch.SkipNarrowDepth > 0) HittableEnemiesSidePatch.SkipNarrowDepth--;
            }
            if (full == null || full.Count <= have) return;

            // ★ v0.2.1046（多人不同步：WUPPY 替伤链）：
            //   恢复出来的列表以前直接就是 `GetOpponentsOf` 的原始顺序、而且还**带着宠物**
            //   （3 玩家 + 3 只 WUPPY = 6 项），可另一条路径 `BossAttackRealPlayersOnlyPatch`
            //   只留真人玩家 ⇒ 同一个「多目标攻击」在两端可能是 6 项 vs 3 项、顺序也不同
            //   ⇒ 随机选靶落点不同、`Rng.CombatTargets` 抽取次数也不同（用户 2026-12-01 报告：
            //   WUPPY 6/30 vs 0/30、CombatTargets 2 vs 1、两人血量分叉）。
            //   现在两条路径统一成**同一份确定性列表**：只留真人玩家 + 按固定键排序。
            var unified = new List<Creature>(full.Count);
            foreach (var c in full)
            {
                if (c == null) continue;
                if (c.Monster != null) continue;      // 宠物/召唤物（含 WUPPY、地精替身、佩尔的士兵）
                if (c.Player == null) continue;
                unified.Add(c);
            }
            if (unified.Count == 0) return;
            unified.Sort(DeterministicTargets.Compare);

            __result = unified;
            if (_fixed++ < 30)
            {
                Logger.Log($"[CharBoss] 群攻豁免：{boss.Id.Entry} 的多目标攻击被收窄成 {have} 个目标" +
                           $"⇒ 恢复成 {unified.Count} 名真人玩家（统一列表 {DeterministicTargets.Describe(unified)}）");
            }
        }
        catch { /* 出错就用原结果 */ }
    }
}

/// <summary>
/// 探针：如果这只装饰性随从**仍然**掉了血，立刻把「掉了多少 / 什么属性」打出来。///
/// 用来定位「到底哪条路径绕过了不可命中」（用户反馈：随机攻击牌仍可能打到佩尔的士兵）。
/// 有了这行日志，再对上时间点前面那行 <c>[Hook] BeforeCardPlayed card=...</c> 就能认出是哪张牌。
/// 正常情况下它**一次都不应该出现**。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
public static class ShadowPetDamageProbePatch
{
    // ★ v0.2.940（游戏 v0.114.0）：`LoseHpInternal` 的返回类型从 `DamageResult` 变成了 **`HpLossResult`**
    //   （`decimal amount, bool dryRun`），字段也换成了 `hpLost / killed / overkillAmount` ⇒ 探针按新类型改。
    //   ⚠ 0.111 目标（稳定分支）还是老签名 ⇒ 两个版本各写一份。
#if STS2_113
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, decimal amount,
                               MegaCrit.Sts2.Core.Entities.Creatures.HpLossResult __result)
    {
        try
        {
            if (!CharacterBosses.Core.BossShadowPets.IsShadowPet(__instance)) return;
            Logger.Log($"[CharBoss] ⚠ {__instance.Name} 受到了伤害 {amount}" +
                       $"（实际掉血={__result.hpLost}，致死={__result.killed}）" +
#else
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, decimal amount, DamageResult __result)
    {
        try
        {
            if (!CharacterBosses.Core.BossShadowPets.IsShadowPet(__instance)) return;
            Logger.Log($"[CharBoss] ⚠ {__instance.Name} 受到了伤害 {amount}" +
                       $"（未格挡={__result?.UnblockedDamage}，props={__result?.Props}）" +
#endif
                       " —— 有路径绕过了「不可命中」，请对照上一行的 BeforeCardPlayed");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// **最后一层硬闸**：装饰性随从（佩尔的士兵）掉血时把伤害按成 0。
///
/// ★ v0.2.376（玩家反馈，经飞书 diag 定位：`props=Move` 的牌伤 15.75 仍然落在了佩尔的士兵身上）：
///   前四层（`Hook.ShouldAllowHitting` / `CombatState.GetOpponentsOf` / `IsSecondaryEnemy` /
///   `IsPrimaryEnemy`）拦的都是**选靶阶段**。而**第三方模组**的牌完全可以自己算出目标列表
///   （例如直接读 `CombatState.Enemies`、或把目标列表缓存下来再调 `CreatureCmd.Damage(list, …)`），
///   这样一条都不经过 ⇒ 照样能打到它。玩家那局带的是「Hikari - 光 (Arcaea)」角色模组。
///
/// 所以这里不再试图猜路径，直接**在掉血那一刻**把它按成 0：
///   `Creature.LoseHpInternal(decimal amount, ValueProp props)` 是**所有**掉血的唯一终点，
///   前缀把 `amount` 改成 0 ⇒ 原版照常结算出一个「0 点、无格挡」的 DamageResult，
///   不扣血、不破格挡、也不会给调用方留下一个假的/空的返回值（比 return false 安全得多）。
/// 只对**已登记的影子随从**生效（`BossShadowPets.IsShadowPet`）；奥斯提、真人玩家、其它怪物都不受影响。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
public static class ShadowPetNoDamagePatch
{
    private static int _zeroed;

    [HarmonyPrefix]
    public static void Prefix(Creature __instance, ref decimal amount)
    {
        try
        {
            if (amount <= 0m) return;
            if (!CharacterBosses.Core.BossShadowPets.IsShadowPet(__instance)) return;
            // ★ v0.2.1583：**我们自己要处死它**的时候必须放行 —— 否则 `BossOsty.PurgeAllOnFightEnd`
            //   那句 `pet.LoseHpInternal(pet.CurrentHp)` 会被这里改成 0，随从 HP 一点不掉、
            //   一直活着 ⇒ `CombatManager.IsCombatEnding` 永远 false ⇒ 战斗不结算
            //   （玩家 2026-12-23 手机端·保留观 实测：她死了之后还白拿 3 个空回合）。
            if (CharacterBosses.Core.BossShadowPets.ForceKilling(__instance)) return;
            amount = 0m;
            if (_zeroed++ < 10)
            {
                Logger.Log($"[CharBoss] {__instance.Name} 是装饰性随从 ⇒ 这次伤害按 0 处理" +
                           "（第三方模组的牌绕过了选靶拦截，这里兜底）");
            }
        }
        catch { /* 出错就按原样扣血 */ }
    }
}

/// <summary>
/// 冰雹风暴（<c>HailstormPower</c>）在**她的回合结束**结算，走的是
/// `CreatureCmd.Damage(ctx, CombatState.HittableEnemies, Amount, Unpowered, Owner)`。
/// 敌方回合的默认规则（见 <see cref="HittableEnemiesSidePatch"/>）本来就会把它翻成玩家侧，
/// **不需要**额外补丁 —— 之前那版「只在她出牌时翻」时才要一次性开关，已随那次回退一起删掉。
/// </summary>
internal static class BossHailstormRelativeSideNote
{
    // 占位：留个说明免得以后又有人加一次多余的一次性开关。
}
