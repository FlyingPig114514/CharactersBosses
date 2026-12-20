using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 砂忍（第三幕 3 号，`NINJA_SAND`）的专属特殊效果「**sabi**」（v0.2.1406，native port 阶段 F）。
///
/// 作者（虚空大队友 `CharBossesSand` v0.1.13）原话：
/// 「当玩家使用攻击牌未对蕾忍造成伤害时，随机获得 1 种负面状态；
///   当玩家的攻击牌对蕾忍造成伤害时，蕾忍失去 1 层沙壁。」
///
/// 口径（照作者 `SandSabiPower`）：
/// <list type="bullet">
///   <item>只看**玩家的攻击牌**（`CardType.Attack`，且出牌者是真人玩家）；</item>
///   <item>**整张牌**打完比一次血量：没掉血 ⇒ 玩家随机吃 1 层负面；
///         掉血 ⇒ 蕾忍失去 1 层**沙壁**（`LexNinja2` 的 `SandWall`，我们自己不维护这份账）；</item>
///   <item>多段攻击按一张牌算一次（`BeforeCardPlayed` 记血量 / `AfterCardPlayed` 比血量）。</item>
/// </list>
///
/// 为什么这颗 Power 能看见玩家出牌：原版 `Hook.BeforeCardPlayed` / `AfterCardPlayed` 广播给
/// `CombatState.IterateHookListeners()`（每个生物的 `Powers` 都算在内，Boss 在 `_enemies` 里）——
/// 和「愤怒战」的 `IroncladRagePower`、「袖里乾坤」的 `SleeveTrickPower` 走的是同一条路。
/// </summary>
public sealed class SandSabiPower : PowerModel
{
    /// <summary>这一张牌开打前，蕾忍的血量（-1 = 不是玩家的攻击牌，不跟踪）。</summary>
    private int _hpBefore = -1;

    private static int _logs;

    /// <summary>
    /// 负面池 —— **v0.2.1525（用户 2026-12-21）：「把池子放宽到**所有的 debuff**」** ⇒
    /// 原版 60 个 debuff 全在里面：51 个直接声明 `PowerType.Debuff` 的 + 9 个
    /// 「`TemporaryStrengthPower` / `TemporaryFocusPower` 子类 + `IsPositive => false`」的临时减益
    /// （尖啸 / 王之凝视 / 黑暗镣铐 / 下砸 / 星灭 / 弱化之触 / 凌虐 / 束缚药水 / 超能光束）。
    /// 上一版删掉的 7 个（心灵腐化 / 懒惰 / 衰朽 / 失忆 / 孤注一掷 / 紧勒 / 永世沙漏的支配）已加回来。
    /// 「比较强的那些只生效一回合 / 只在下回合生效一次」由 <see cref="ThisTurnOnly"/> /
    /// <see cref="NextTurnOnly"/> 两张表控制（见 `Expire`）。
    ///
    /// ⚠ 按**短类名**运行期解析（`NinjaTypes.Any`）：0.111 里没有 `YouAreMinePower`
    /// （0.113/0.115 才有）⇒ 编译期写 `typeof` 会让 111 那份构建炸掉。解析不到的那一项就跳过。
    ///
    /// ★★ v0.2.1528 定稿（用户 2026-12-21，原话「**目前就保持这 60 个**」）：
    ///   这是一份**写死的白名单**，就这 60 个原版 debuff，**不加也不减**：
    ///     · 原版 dll 里那 6 个 `Mock*`（单元测试替身，如 `MockModifyEnergyCostPower`）**不收**；
    ///     · 其它模组自己的 debuff（蕾忍 mod 的 `NoLexkelaPower` / `ManTooWeakPower`、
    ///       斗兽场 mvm 的 4 个 `*DominionPower` 与 `TarotEnergyDownPower` / `TarotBruisePower` 等）**不收**。
    ///   覆盖情况由 `AuditPoolOnce()`（每局一次，写 mod_log）保证：它会用游戏自己的
    ///   `ModelDb` 数「原版 `PowerType.Debuff` 的具体 Power」并列出白名单漏掉的项
    ///   （实测 66 个 = 真实 60 + Mock 6 ⇒ 白名单 60 项全部命中）。**游戏更新若新增原版 debuff，
    ///   日志里会直接出现「★白名单漏了 …」** —— 那时再决定要不要补。
    /// </summary>
    private static readonly (string TypeName, string Zh)[] Debuffs =
    {
        ("BiasedCognitionPower", "偏差认知"),
        ("AeonglassDominionPower", "永世沙漏的支配"),
        ("AmnesiaPower", "失忆"),
        ("BorrowedTimePower", "预借时间"),
        ("ChainsOfBindingPower", "魂缚锁链"),
        ("ConfusedPower", "混乱"),
        ("ConquerorPower", "征服者"),
        ("ConstrictPower", "紧缠"),
        ("DampenPower", "抑制"),
        ("DebilitatePower", "摧残"),
        ("DemisePower", "消亡"),
        ("DisintegrationPower", "瓦解"),
        ("DislikeYouPower", "不喜欢你"),
        ("DoomPower", "灾厄"),
        ("EncorePower", "安可"),
        ("FlankingPower", "夹击"),
        ("FrailPower", "脆弱"),
        ("HangPower", "吊杀"),
        ("HexPower", "恶咒"),
        ("ImbalancedPower", "失衡"),
        ("InsatiableDominionPower", "无厌沙虫的支配"),
        ("KnockdownPower", "击倒"),
        ("LagavulinMatriarchDominionPower", "乐加维林族母的支配"),
        ("MagicBombPower", "魔法炸弹"),
        ("MindRotPower", "心灵腐化"),
        ("NeurosurgePower", "精神过载"),
        ("NoBlockPower", "不可格挡"),
        ("NoDrawPower", "不可抽牌"),
        ("NoEnergyGainPower", "无法获得能量"),
        ("OblivionPower", "湮灭"),
        ("PlowPower", "横冲直撞"),
        ("PoisonPower", "中毒"),
        ("RingingPower", "昏眩"),
        ("ShriekPower", "尖叫"),
        ("ShrinkPower", "缩小"),
        ("SicEmPower", "紧追不放"),
        ("SlothPower", "懒惰"),
        ("SlowPower", "缓慢"),
        ("SmoggyPower", "烟雾弥漫"),
        ("StranglePower", "紧勒"),
        ("SurroundedPower", "遭到包围"),
        ("TagTeamPower", "多人组队"),
        ("TaintedPower", "污染"),
        ("TangledPower", "缠结"),
        ("TenderPower", "柔嫩"),
        ("TheGambitPower", "孤注一掷"),
        ("VulnerablePower", "易伤"),
        ("WasteAwayPower", "衰朽"),
        ("WeakPower", "虚弱"),
        ("WraithFormPower", "幽魂形态"),
        ("YouAreMinePower", "你是我的了"),
        // ── 9 个临时减益（`TemporaryStrengthPower` / `TemporaryFocusPower` 子类，IsPositive=false ⇒ 运行时 Debuff）──
        ("CrushUnderPower", "下砸（本回合失去力量）"),
        ("DarkShacklesPower", "黑暗镣铐（本回合失去力量）"),
        ("DyingStarPower", "星灭（本回合失去力量）"),
        ("EnfeeblingTouchPower", "弱化之触（本回合失去力量）"),
        ("HyperbeamFocusDownPower", "超能光束（本回合失去集中）"),
        ("ManglePower", "凌虐（本回合失去力量）"),
        ("MonarchsGazeStrengthDownPower", "王之凝视（本回合失去力量）"),
        ("PiercingWailPower", "尖啸（本回合失去力量）"),
        ("ShacklingPotionPower", "束缚药水（本回合失去力量）"),
    };

    /// <summary>
    /// ★★ v0.2.1525（用户 2026-12-21）：「部分较为强大的效果只会生效一回合或只在下回合生效。」
    /// 两张表按**短类名**列（都是原版 Power）：
    ///   · <see cref="ThisTurnOnly"/>：**只在本回合生效** ⇒ 玩家这一回合结束时移除；
    ///   · <see cref="NextTurnOnly"/>：**只在下回合生效一次** ⇒ 玩家下一回合结束时移除。
    /// 移除走 `PowerCmd.Remove`（恶咒 / 抑制 的原版 `AfterRemoved` 会把附魔 / 升级还原）。
    ///
    /// ★★ v0.2.1526（用户 2026-12-21）两处改动：
    ///   · **失衡**（`ImbalancedPower`）从「原版眩晕 ⇒ 玩家卡死」改成「直接结束玩家当前回合」
    ///     （`Patches/NinjaImbalancedPatch.cs`），并**归类到 `ThisTurnOnly`**（只在本回合生效的强效果）；
    ///   · **失忆**（`AmnesiaPower`）在回合结束时自己就消失了、根本不生效 ⇒ 用户要求
    ///     **移出 `NextTurnOnly`**（留在池子里当无用 debuff）。
    ///
    /// ★★ v0.2.1527（用户 2026-12-21）：
    ///   · 「**恶咒的移除时间过早**，导致玩家回合结束时手里的虚无牌还没被消耗恶咒就没了」
    ///     ⇒ 新增 <see cref="NextTurnStartOnly"/>：**恶咒**改到**玩家下一回合开始时**才摘。
    ///     为什么：`HexPower` 不是自己给牌加虚无，而是给牌上 `Hexed` 附魔 +
    ///     `TryModifyKeywordsInCombat` 在**它还在场时**把 `Ethereal`（虚无）加进关键字；
    ///     一旦 `PowerCmd.Remove`，原版 `AfterRemoved` 会 `CardCmd.ClearAffliction` **立刻把虚无清掉**。
    ///     而 `CombatManager.EndPlayerTurnPhaseOneInternal` 的顺序是
    ///     `Hook.BeforeSideTurnEnd`（我们的到期清理在这里）→ 才跑 flush（手牌的虚无牌**在这之后**才烧掉）
    ///     ⇒ 上一版相当于「先撤恶咒、再烧牌」，手里那些虚无牌就不烧了。
    ///     改成下一回合开始才摘，本回合结束时虚无牌照常烧掉，下一回合的手牌干干净净。
    ///   · **失衡**的接管范围收紧：只有在「**sabi 这一回合真给玩家发过失衡**」时才走
    ///     `Patches/NinjaImbalancedPatch`（`GrantedImbalanced`），原版「盛碗虫石」自己的失衡一律不动。
    /// </summary>
    private static readonly HashSet<string> ThisTurnOnly = new(StringComparer.Ordinal)
    {
        "DampenPower",     // 抑制：所有牌被降级
        "SlothPower",      // 懒惰：每回合最多打 3 张牌
        "TheGambitPower",  // 孤注一掷：本场受到未格挡攻击伤害即死
        "TenderPower",     // 柔嫩：本回合每打一张牌失 1 力量 + 1 敏捷
        "SmoggyPower",     // 烟雾弥漫：每回合只能打 1 张技能牌
        "RingingPower",    // 昏眩：本回合只能打 1 张牌（原版自己也在 AfterSideTurnEnd 移除，这里只求一致）
        "ImbalancedPower", // 失衡：攻击被完全格挡 ⇒ 直接结束玩家回合（见 NinjaImbalancedPatch）
    };

    /// <summary>
    /// 「只在本回合生效、但**必须等到玩家下一回合开始**才摘」的（v0.2.1527，用户报「恶咒移除过早」）。
    /// 只放**不能让原版立刻清掉附魔**的那一类：`HexPower`（恶咒，虚无牌要靠它撑到本回合结束烧牌那一步）。
    /// </summary>
    private static readonly HashSet<string> NextTurnStartOnly = new(StringComparer.Ordinal)
    {
        "HexPower",        // 恶咒：所有牌获得虚无（本回合结束烧牌之后才撤）
    };

    private static readonly HashSet<string> NextTurnOnly = new(StringComparer.Ordinal)
    {
        "AeonglassDominionPower",  // 永世沙漏的支配：回合开始往抽牌堆顶塞 1 张凋萎
        "MindRotPower",            // 心灵腐化：每回合少抽 1 张
        "WasteAwayPower",          // 衰朽：每回合能量 −1
        "WraithFormPower",         // 幽魂形态：回合开始失去 1 敏捷
        "ConfusedPower",           // 混乱：卡牌耗能抽取时随机 0–3
    };

    /// <summary>待移除的「强效果」：`RemoveAtEnd` = 玩家回合结束的第几次（见 `_playerTurnsEnded`）。</summary>
    private readonly List<(Creature Target, string TypeName, int RemoveAtEnd)> _expiring = new();

    /// <summary>等「玩家下一回合开始」才摘的那几层（见 <see cref="NextTurnStartOnly"/>）。</summary>
    private readonly List<(Creature Target, string TypeName)> _expiringAtTurnStart = new();

    /// <summary>已经过去的「玩家回合结束」次数（用来给上面那些排到期时间）。</summary>
    private int _playerTurnsEnded;

    /// <summary>
    /// ★ v0.2.1527：**这一回合 sabi 是否给玩家发过「失衡」**。
    /// 只给 <c>Patches/NinjaImbalancedPatch</c> 当闸门用 —— 用户口径：
    /// 「失衡是盛碗虫石（`BowlbugRock`）自带的吧，你别乱改」⇒
    /// 只有**我们 sabi 发出去的**那层失衡才由我们接管（改成「直接结束玩家当前回合」），
    /// 原版怪物自己的失衡、其它模组给的失衡，一律走原版 `CreatureCmd.Stun`，一个字节都不动。
    /// 回合结束（`ExpireAsync`）/ 下一回合开始（`BeforeSideTurnStart`）时复位。
    /// </summary>
    private bool _grantedImbalanced;

    internal bool GrantedImbalanced => _grantedImbalanced;

    /// <summary>把刚施加的那层按两张表挂号（不在表里的不管，按原版自己的寿命走）。</summary>
    private void ScheduleExpiry(Creature target, string typeName)
    {
        try
        {
            if (NextTurnStartOnly.Contains(typeName))
                _expiringAtTurnStart.Add((target, typeName));   // ★ v0.2.1527：恶咒 ⇒ 下一回合开始才摘
            else if (ThisTurnOnly.Contains(typeName))
                _expiring.Add((target, typeName, _playerTurnsEnded + 1));
            else if (NextTurnOnly.Contains(typeName))
                _expiring.Add((target, typeName, _playerTurnsEnded + 2));
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// ★ v0.2.1527：玩家**下一回合开始**时摘掉 <see cref="NextTurnStartOnly"/> 那几层（恶咒）。
    /// 这时本回合结束的「虚无牌烧掉」那一步已经走完了 ⇒ 才真正等于「只在本回合生效」。
    /// </summary>
    private async Task ExpireAtTurnStartAsync()
    {
        if (_expiringAtTurnStart.Count == 0) return;
        try
        {
            for (int i = _expiringAtTurnStart.Count - 1; i >= 0; i--)
            {
                var (target, typeName) = _expiringAtTurnStart[i];
                _expiringAtTurnStart.RemoveAt(i);
                if (target == null || !target.IsAlive) continue;
                foreach (var p in new List<PowerModel>(target.Powers ?? new List<PowerModel>()))
                {
                    if (p == null || !string.Equals(p.GetType().Name, typeName, StringComparison.Ordinal)) continue;
                    await PowerCmd.Remove(p);
                    Log($"到期（玩家下一回合开始）：移除 {target.Name} 身上的 {typeName}");
                }
            }
        }
        catch (Exception e) { Log("回合开始到期清理失败: " + e.Message); }
    }

    /// <summary>玩家回合结束：把到期的「强效果」摘掉。</summary>
    private async Task ExpireAsync()
    {
        _playerTurnsEnded++;
        _grantedImbalanced = false;      // ★ v0.2.1527：上回合的记账作废
        try
        {
            for (int i = _expiring.Count - 1; i >= 0; i--)
            {
                var (target, typeName, removeAt) = _expiring[i];
                if (removeAt > _playerTurnsEnded) continue;
                _expiring.RemoveAt(i);
                if (target == null || !target.IsAlive) continue;
                foreach (var p in new List<PowerModel>(target.Powers ?? new List<PowerModel>()))
                {
                    if (p == null || !string.Equals(p.GetType().Name, typeName, StringComparison.Ordinal)) continue;
                    await PowerCmd.Remove(p);
                    Log($"到期：移除 {target.Name} 身上的 {typeName}");
                }
            }
        }
        catch (Exception e) { Log("到期清理失败: " + e.Message); }
    }

    // ── ★★ v0.2.1526（用户 2026-12-21：「在蕾忍右侧整一个ui，显示玩家下二次会获得的debuff的图标
    //    （类似华丽猎的下两张卡牌预览）」）─────────────────────────────────────────────
    //    「预览」能成立的前提是**发牌可预测**：原来 `Random.Shared.Next(pool.Length)`
    //    下一秒抽到谁算不出来。现在改成**洗好的队列**（`_bag`）：
    //      ① 池子（能解析到的 60 个 debuff）洗一副 ⇒ 从队头发；
    //      ② 发完一副再洗一副接着发（和抽牌堆一个道理）；
    //      ③ 吃负面 = `TakeNext()`（取队头）；屏幕上的图标 = `PeekNext(2)`（看队头两张）。
    //    ⇒ 屏幕上那两个图标就是接下来**真的会吃到**的两个。
    //    ⚠ 队列挂在**这颗 Power 的实例**上 ⇒ 一场战斗一条队列（换场 / 换局重新洗）。

    /// <summary>洗好的发放队列（队头 = 下一次会吃到的那个）。</summary>
    private readonly List<Type> _bag = new();

    /// <summary>洗牌用的随机源（这颗 Power 第一次用到时才建，随机种子只影响「这副牌怎么洗」）。</summary>
    private Random? _rng;

    /// <summary>
    /// 接下来会吃到的 <paramref name="count"/> 个负面（**只读地看队头，不改队列内容**；
    /// 队列不够长就补洗一副 —— 只补货，不动已经在队头的那几个）。
    /// 屏幕上的「下两次负面」就是它（见 `UI/BossSandPreview`）。
    /// </summary>
    internal List<Type> PeekNext(int count)
    {
        var result = new List<Type>();
        try
        {
            if (count <= 0) return result;
            var pool = DebuffTypes();
            if (pool.Length == 0) return result;
            _rng ??= new Random(unchecked(Environment.TickCount * 397 ^ GetHashCode()));
            int guard = 0;
            while (_bag.Count < count && guard++ < 8)
            {
                var fresh = new List<Type>(pool);
                for (int i = fresh.Count - 1; i > 0; i--)
                {
                    int j = _rng.Next(i + 1);
                    (fresh[i], fresh[j]) = (fresh[j], fresh[i]);
                }
                _bag.AddRange(fresh);
            }
            for (int i = 0; i < count && i < _bag.Count; i++) result.Add(_bag[i]);
        }
        catch (Exception e) { Log("排队失败: " + e.Message); }
        return result;
    }

    /// <summary>吃一个负面：取队头并从队列里摘掉（预览就是按这个顺序看的）。</summary>
    private Type? TakeNext()
    {
        var peek = PeekNext(1);
        if (peek.Count == 0) return null;
        var next = peek[0];
        try { if (_bag.Count > 0) _bag.RemoveAt(0); } catch { /* 忽略 */ }
        return next;
    }

    /// <summary>短类名 → 中文名（日志 / 预览用；查不到返回 null）。</summary>
    internal static string? ZhOf(string typeName)
    {
        try
        {
            for (int i = 0; i < Debuffs.Length; i++)
                if (Debuffs[i].TypeName == typeName) return Debuffs[i].Zh;
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>负面池里**这个版本真能解析到**的那些（按短类名，缓存）。</summary>
    private static Type?[]? _debuffTypes;

    /// <summary>
    /// 这场战斗里有没有砂忍的那颗 `SandSabiPower`（= 「这是砂忍场」的唯一判据）。
    /// 给「只在本模组砂忍场里改原版行为」的补丁当前提用：中毒可格挡、消亡可格挡。
    /// </summary>
    internal static bool AnyIn(ICombatState? combat)
    {
        try
        {
            if (combat == null) return false;
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (c.GetPower<SandSabiPower>() != null) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    // ── ★★ v0.2.1528（用户 2026-12-21：「**你确定你扫全原版所有 debuff 了吗？目前用的是不是白名单？**」）
    //   答案：**是白名单** —— `Debuffs` 表写死 60 个短类名，运行期 `NinjaTypes.Any(短类名)` 解析，
    //   解析不到的那一项跳过（所以 0.111 少一个 `YouAreMinePower` 也不会炸）。
    //   白名单的毛病是「漏了没人知道」⇒ 这里加一条**运行期自检**（每局只跑一次）：
    //   用游戏自己的 `ModelDb` 把**所有具体 PowerModel 子类**过一遍，凡是 `Type == PowerType.Debuff`
    //   的都应该在我们的池子里，缺的直接写进 mod_log。
    //   （不靠反编译猜：这是游戏运行期真实的 `PowerType`。）

    private static bool _poolAudited;

    internal static void AuditPoolOnce()
    {
        if (_poolAudited) return;
        _poolAudited = true;
        try
        {
            var ours = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (typeName, _) in Debuffs) ours.Add(typeName);

            int total = 0, resolved = 0;
            var missing = new List<string>();
            var unresolved = new List<string>();
            var modDebuffs = new List<string>();
            var mocks = new List<string>();
            var vanillaAsm = typeof(PowerModel).Assembly;      // 原版那一份 `sts2`（模组程序集不算）
            foreach (var t in MegaCrit.Sts2.Core.Models.ModelDb.AllAbstractModelSubtypes)
            {
                if (t == null || t.IsAbstract) continue;
                if (!t.IsSubclassOf(typeof(PowerModel))) continue;

                PowerModel? model = null;
                try { model = MegaCrit.Sts2.Core.Models.ModelDb.GetById<PowerModel>(
                                  MegaCrit.Sts2.Core.Models.ModelDb.GetId(t)); }
                catch { model = null; }
                if (model == null) continue;

                PowerType kind;
                try { kind = model.Type; } catch { continue; }
                if (kind != PowerType.Debuff) continue;

                bool vanilla = false;
                try { vanilla = ReferenceEquals(t.Assembly, vanillaAsm); } catch { vanilla = false; }
                if (!vanilla)
                {
                    // 其它模组（蕾忍 / 斗兽场 / …）自己的 debuff：**故意不在池子里**，只报个数
                    if (ours.Contains(t.Name)) modDebuffs.Add(t.Name + "(已在池内)");
                    continue;
                }

                total++;
                if (ours.Contains(t.Name)) { resolved++; continue; }
                // 原版 dll 里那几个 `Mock*`（单元测试用的替身，例如 `MockModifyEnergyCostPower`）
                // 不是真 debuff（也不该发给玩家）⇒ 单独计数、不算「漏」
                if (t.Name.StartsWith("Mock", StringComparison.Ordinal)) { mocks.Add(t.Name); continue; }
                missing.Add(t.Name);
            }

            foreach (var (typeName, _) in Debuffs)
            {
                try { if (NinjaTypes.Any(typeName) == null) unresolved.Add(typeName); }
                catch { unresolved.Add(typeName); }
            }

            Logger.Log($"[CharBoss] 砂忍负面池自检（白名单 {Debuffs.Length} 项）：**原版** `PowerType.Debuff` 的具体 Power 共 {total} 个" +
                       $"（其中 `Mock*` 测试替身 {mocks.Count} 个，不收）⇒ 真实 debuff {total - mocks.Count} 个；" +
                       $"白名单命中 {resolved} 个" +
                       (missing.Count == 0 ? "（**没有漏**）" : "；★白名单漏了 " + missing.Count + " 个 = " + string.Join(", ", missing)) +
                       (unresolved.Count == 0 ? "" : "；本版本解析不到（自动跳过）= " + string.Join(", ", unresolved)) +
                       (modDebuffs.Count == 0 ? "" : "；⚠ 池子里混进了非原版： " + string.Join(", ", modDebuffs)) +
                       (mocks.Count == 0 ? "" : "；Mock = " + string.Join(", ", mocks)));
        }
        catch (Exception e) { Log("负面池自检失败: " + e.Message); }
    }


    private static Type?[] DebuffTypes()
    {
        if (_debuffTypes != null) return _debuffTypes;
        var list = new List<Type>();
        foreach (var (typeName, _) in Debuffs)
        {
            try
            {
                var t = NinjaTypes.Any(typeName);
                if (t != null) list.Add(t);
            }
            catch { /* 这一项跳过 */ }
        }
        _debuffTypes = list.ToArray();
        return _debuffTypes;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 60) return;
            Logger.Log("[CharBoss] 砂忍 sabi：" + message);
        }
        catch { /* 忽略 */ }
    }

    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        try
        {
            _hpBefore = -1;
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return Task.CompletedTask;
            var card = cardPlay?.Card;
            if (card == null || card.Type != CardType.Attack) return Task.CompletedTask;
            // 只认**真人玩家**打出的攻击牌（她自己的牌不算；影子玩家的 Creature.Monster 不是 null）
            if (!NinjaShared.IsHuman(cardPlay!.Player)) return Task.CompletedTask;
            _hpBefore = owner.CurrentHp;
        }
        catch (Exception e)
        {
            Log("记录失败: " + e.Message);
            _hpBefore = -1;
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        int before = _hpBefore;
        _hpBefore = -1;
        if (before < 0) return;
        try
        {
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return;
            var player = cardPlay?.Player;
            var target = player?.Creature;
            if (target == null) return;

            bool damaged = owner.CurrentHp < before;
            if (damaged)
            {
                // 打穿了 ⇒ 蕾忍失去 1 层沙壁（`SandWall` 是蕾忍模组的 Power，我们运行期按名施放）
                int amount = SandWallAmount(owner);
                if (amount <= 0) { Log("打穿了，但沙壁已经是 0 层"); return; }
                var wall = NinjaTypes.T("SandWall");
                if (wall == null) { NinjaTypes.NoteMissing("Power SandWall（沙壁）"); return; }
                NinjaShared.ApplyPower(wall, owner, -1m);
                Log($"攻击打穿（{before} → {owner.CurrentHp}）⇒ 沙壁 {amount} → {SandWallAmount(owner)}");
                return;
            }

            // 没打穿 ⇒ 玩家吃 1 层负面（★ v0.2.1526：不再 `Random.Shared`，从**排队**的队头取
            //   ⇒ 屏幕上「下两次负面」那两个图标就是接下来真会吃到的）
            var pool = DebuffTypes();
            if (pool.Length == 0) { Log("负面池是空的（原版 Power 一个都没解析到）"); return; }
            var after = PeekNext(2);
            string preview = after.Count > 0 ? string.Join(", ", after.ConvertAll(t => ZhOf(t.Name) ?? t.Name)) : "-";
            var chosen = TakeNext();
            if (chosen == null) { Log("队列空了（补货失败）"); return; }
            // ★★ v0.2.1524（用户 2026-12-20：「多层的压倒（击倒）能正确影响 boss 的伤害预览」）：
            //   `KnockdownPower`（击倒）的 `ModifyDamageMultiplicative` 返回 `Amount` 当倍率 ⇒
            //   1 层 = ×1（等于没效果）。这里给它 **2 层**（×2），和「夹击 = ×2」同一档；
            //   之后玩家再被打中会继续叠层（StackType.Counter）⇒ 就是「多层」。
            decimal applyAmount = 1m;
            try { if (string.Equals(chosen.Name, "KnockdownPower", StringComparison.Ordinal)) applyAmount = 2m; }
            catch { applyAmount = 1m; }
            NinjaShared.ApplyPower(chosen, target, applyAmount);
            // ★ v0.2.1525：「比较强的那些只生效一回合 / 只在下回合生效一次」⇒ 挂号到期移除
            ScheduleExpiry(target, chosen.Name);
            // ★ v0.2.1527：记账「这一回合 sabi 发过失衡」——只给 NinjaImbalancedPatch 当闸门
            //   （原版「盛碗虫石」自己的失衡不走我们这条路）
            if (string.Equals(chosen.Name, "ImbalancedPower", StringComparison.Ordinal)) _grantedImbalanced = true;
            string debuffName = ZhOf(chosen.Name) ?? "?";
            string cardEntry = "?";
            try { cardEntry = cardPlay?.Card?.Id.Entry ?? "?"; } catch { /* 用问号 */ }
            Log($"攻击没打穿（{cardEntry}）⇒ {target.Name} 获得 1 层{debuffName}" +
                $"（发牌队列：本次={debuffName}；发之前预览到的接下来两个=[{preview}]）");
        }
        catch (Exception e)
        {
            Log("结算失败: " + e.Message);
        }
        await Task.CompletedTask;
    }

    // ── ★★ v0.2.1522（用户 2026-12-20：「给他特殊效果加一条：**每当你的格挡将要因回合开始而消失时，
    //    它们将抵消等量灾厄**。（恐惧灾厄骨同款）」）──────────────────────────────────────
    //    和 `NotYetPower`（灾厄骨「时候未到」）的第①条**同一套口径**，但**不含**第②条
    //    （「回合结束将死时用格挡/宠物续命」—— 恐惧模式的灾厄骨也没有那一条，用户口径「恐惧灾厄骨同款」）。
    //    实现照抄 NotYetPower①：玩家回合开始读格挡 B ⇒ 灾厄 −B（不低于 0）并把那 B 点格挡扣掉；
    //    格挡万一在钩子之前就被清了，就用上一回合结束时记下的暂存值（`_blockCarry`，**取一次就清**）。

    /// <summary>上一回合结束时玩家的格挡（格挡若在钩子前被清掉，用它兜底）。</summary>
    private readonly Dictionary<Creature, int> _blockCarry = new();

    // ── ★★ v0.2.1523（用户 2026-12-20）：「给他特殊效果加一条：**中毒改为在你的回合结束时结算，
    //    且伤害可以被格挡抵消**。（涂毒猎特殊效果的一部分）」──────────────────────────────
    //    涂毒猎那两半（`PoisonStrikePower`）= ①中毒改到玩家回合结束结算 + 可被格挡；
    //    ②造成未格挡伤害时转移 1 点中毒。用户这次只要**①**，所以这里只照①做：
    //      · `PoisonTimingPatch` / `PoisonTriggerBlockablePatch` 的判据是
    //        `PoisonStrikePower.Applies(combat)` —— 已把它扩成「有 `PoisonStrikePower` **或**
    //        有 `SandSabiPower`」；
    //      · 周期性结算（玩家回合结束、双方）照 `PoisonStrikePower.BeforeSideTurnEnd` 抄一份。
    //    ⚠ 若同一场里真有涂毒猎（`PoisonStrikePower`），就让它去结算，避免结算两遍。

    /// <summary>玩家回合结束 → ①记下玩家格挡（给「格挡抵灾厄」兜底用）②双方中毒统一结算（可被格挡）。</summary>
    public override async Task BeforeSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
                                                 IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player) return;
        await SaveBlockCarryAsync(participants);
        // ★ v0.2.1525：把到期的「强效果」（只本回合 / 只下回合生效一次）摘掉
        await ExpireAsync();
        var combat = Owner?.CombatState;
        if (combat == null) return;
        bool otherHandles = false;
        try
        {
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (c.GetPower<PoisonStrikePower>() != null) { otherHandles = true; break; }
            }
        }
        catch { otherHandles = false; }
        if (otherHandles) return;

        var targets = new List<Creature>();
        try
        {
            if (participants != null)
                foreach (var c in participants)
                    if (c != null && c.IsAlive) targets.Add(c);
            foreach (var c in combat.Creatures)
                if (c != null && c.IsAlive && Owner != null && c.Side == Owner.Side && !targets.Contains(c))
                    targets.Add(c);
        }
        catch (Exception e) { Log("收集中毒目标失败: " + e.Message); }

        foreach (var creature in targets)
        {
            try
            {
                var poison = creature.GetPower<PoisonPower>();
                if (poison == null || poison.Amount <= 0) continue;
                int before = poison.Amount;
                await PoisonStrikePower.TriggerBlockableAsync(poison);
                Log($"毒（回合结束结算）：{creature.Name} 中毒 {before} → {poison.Amount} 层（伤害可被格挡）");
            }
            catch (Exception e) { Log("中毒结算失败: " + e.Message); }
        }
    }

    /// <summary>
    /// ★★ v0.2.1523（用户 2026-12-20：「**魔法炸弹、恶咒、抑制这些会在获得后一直生效吗？如果是的话
    /// 改成砂忍存活时一直生效**」）：
    ///   · `HexPower`（恶咒）= 「**幽灵骑士**存活时，你的所有卡牌获得虚无」；
    ///   · `DampenPower`（抑制）= 「**魔法骑士**存活时，你的所有卡牌被降级」；
    ///   · `MagicBombPower`（魔法炸弹）= 「在你的回合结束时受到 20 点伤害。如果**魔法骑士**死亡，消除这一效果」。
    ///   反编译确认它们的「结束时消除」判据是**施加者（Applier）死亡** / 记下的 caster 死光，
    ///   而我们是「施加者 = 目标玩家自己」⇒ 那两者**整场都不会被移除**（恶咒/抑制会一直挂着），
    ///   魔法炸弹则是回合结束打 1 点后自己消失。
    ///   ⇒ 砂忍一死就把这三层从玩家身上摘掉（= 变成「砂忍存活时一直生效」）。
    /// </summary>
#if STS2_113
    // ⚠ `PowerModel.AfterDeath` 只有 0.113 / 0.115 才有（0.111 的 `PowerModel` 没这个方法，
    //   见 `.refs\sts2_111.dll` 的 members）⇒ 0.111 那份构建不带这条清理。
    public override async Task AfterDeath(PlayerChoiceContext choiceContext, Creature creature, CardModel? source,
                                          bool wasRemovalPrevented, float deathAnimLength)
    {
        if (wasRemovalPrevented) return;
        try
        {
            var owner = Owner;
            if (owner == null || !ReferenceEquals(creature, owner)) return;
            var combat = owner.CombatState;
            if (combat == null) return;
            var names = new List<string>();
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive || c.Side == owner.Side) continue;
                foreach (var p in new List<PowerModel>(c.Powers ?? new List<PowerModel>()))
                {
                    if (p == null) continue;
                    string n = p.GetType().Name;
                    if (n != "HexPower" && n != "DampenPower" && n != "MagicBombPower") continue;
                    await PowerCmd.Remove(p);
                    names.Add(n);
                }
            }
            if (names.Count > 0) Log("砂忍死亡 ⇒ 摘掉「只在她存活时生效」的层：" + string.Join(", ", names));
        }
        catch (Exception e) { Log("砂忍死亡清理失败: " + e.Message); }
    }
#endif

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
                                                   IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player) return;
        // ★ v0.2.1528：每局一次，把「原版 debuff 到底有几个 / 白名单漏没漏」写进日志
        AuditPoolOnce();
        // ★ v0.2.1527：上一回合的「恶咒」到这里才摘（上一回合结束的烧牌那步已经走完）
        await ExpireAtTurnStartAsync();
        _grantedImbalanced = false;      // 新回合 ⇒ 上回合「sabi 发过失衡」的记账作废
        if (participants == null) return;
        foreach (var player in participants)
        {
            if (player == null || !player.IsAlive) continue;
            try
            {
                int block = player.Block;
                bool fromCarry = false;
                if (block <= 0)
                {
                    if (!_blockCarry.TryGetValue(player, out var carried)) continue;
                    _blockCarry.Remove(player);          // 一次性
                    block = Math.Max(0, carried);
                    fromCarry = block > 0;
                }
                else
                {
                    _blockCarry.Remove(player);          // 有真实格挡 ⇒ 旧暂存丢掉
                }
                if (block <= 0) continue;

                int removed = await ReduceDoomAsync(choiceContext, player, block);
                if (removed > 0)
                {
                    try { await CharacterBosses.Core.GameCompatExtra.LoseBlock(choiceContext, player, removed, Owner); }
                    catch (Exception e) { Log("扣格挡失败: " + e.Message); }
                }
                if (_logs++ <= 60)
                    Logger.Log($"[CharBoss] 砂忍 sabi①：玩家格挡 {block}" +
                               (fromCarry ? "(上回合暂存)" : string.Empty) + $" → 抵消灾厄 {removed}");
            }
            catch (Exception e)
            {
                Log("①格挡抵灾厄失败: " + e.Message);
            }
        }
        await Task.CompletedTask;
    }

    /// <summary>记下玩家这一回合结束时的格挡（下一回合开始时若读不到实时格挡就用它）。</summary>
    /// <remarks>★ v0.2.1523：同一个 `BeforeSideTurnEnd` 里也已经把「中毒回合结束结算」做掉了，
    /// 见上面那个 `BeforeSideTurnEnd`（本类只允许有一个）。</remarks>
    private Task SaveBlockCarryAsync(IEnumerable<Creature>? participants)
    {
        if (participants != null)
        {
            foreach (var player in participants)
            {
                if (player == null || !player.IsAlive) continue;
                try { _blockCarry[player] = Math.Max(0, player.Block); } catch { /* 忽略 */ }
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>把玩家的灾厄减掉 <paramref name="amount"/>（不低于 0），返回实际减掉多少。</summary>
    private async Task<int> ReduceDoomAsync(PlayerChoiceContext ctx, Creature player, int amount)
    {
        int doom = 0;
        try { doom = player.GetPower<DoomPower>()?.Amount ?? 0; } catch { doom = 0; }
        int use = Math.Min(doom, Math.Max(0, amount));
        if (use <= 0) return 0;
        try
        {
            var power = player.GetPower<DoomPower>();
            if (power != null)
            {
                power.SetAmount(Math.Max(0, power.Amount - use), true);
                return use;
            }
        }
        catch (Exception e)
        {
            Log("直接减灾厄失败，退回 Apply: " + e.Message);
        }
        try { await PowerCmd.Apply<DoomPower>(ctx, player, -use, Owner, null, false); }
        catch (Exception e) { Log("减灾厄 Apply 失败: " + e.Message); return 0; }
        return use;
    }

    /// <summary>蕾忍身上现在的沙壁层数（拿不到按 0）。</summary>
    internal static int SandWallAmount(Creature? creature)
    {
        try
        {
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "SandWall") continue;
                return (int)Math.Round((double)p.Amount);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }
}
