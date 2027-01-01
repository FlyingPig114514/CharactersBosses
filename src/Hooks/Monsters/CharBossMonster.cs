using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Runs;
using CharacterBosses.Core;

namespace CharacterBosses.Monsters;

/// <summary>
/// 「原版角色当 Boss」的怪物基类。
/// 本体仍是一只普通怪物（Side=Enemy），但它额外持有一个影子 Player：
/// 卡组 / 手牌 / 能量 / 遗物 都挂在影子 Player 上，出牌走原版卡牌效果。
/// </summary>
public abstract partial class CharBossMonster : MonsterModel
{
    /// <summary>
    /// ★ v0.2.1612（2026-12-24）：**死亡音效一律不要再去找**。
    ///
    /// 原版 `NCreature.StartDeathAnim` 里 `if (monster != null &amp;&amp; monster.HasDeathSfx) SfxCmd.PlayDeath(...)`，
    /// 而 `HasDeathSfx` 默认值推出的路径是 `event:/sfx/enemy/enemy_attacks/{ModelId.Entry}/{Entry}_die`
    /// —— 我们的怪物 id 是 `NECROBINDER_BOSS` / `SILENT_BOSS` 这种**本模组自己造的** id，
    /// 游戏 bank 里根本没有这条事件 ⇒ 每次 Boss 死亡 FMOD 都要白找一次，`godot.log` 里留一条
    /// `cannot find sfx path: …_die`（RitsuLib 记的 WARN），一声都不会响。
    /// 以前只有 `IroncladBoss`（它自己播一代死亡语音）和四只忍者覆写了 false，其余角色漏了
    /// ⇒ 现在统一在基类压掉。（铁甲战士死亡语音由 `Patches.IroncladBossDeathVoicePatch` 单独管，
    /// 与这个开关无关，不受影响。）
    /// </summary>
    public override bool HasDeathSfx => false;

    /// <summary>
    /// ★★★ v0.2.1697（用户截图：思维抽取打出后卡在手牌里）：**这个属性存在的唯一目的，是让
    /// `CharacterBossesCollectibleCopy` 这个名字进游戏的「SavedProperty 名字 → 网络 ID」表**。
    ///
    /// `ModelIdSerializationCache.Init()` 会遍历 `ModelDb.All` 里每个模型、把带 `[SavedProperty]`
    /// 的属性名登记进 `_propertyNameToNetIdMap`；而 `SavedProperties.WritePropertyName` 遇到
    /// **没登记的名字**直接抛 `ArgumentException: SavedProperty name … could not be mapped to any net ID!`
    /// ⇒ 我们写进 `SerializableCard.Props.bools` 的那枚「藏品份」标记
    /// （`Patches/CollectibleCopyMarker`）会让**联机校验和 / 战斗状态序列化**炸掉 ——
    /// 日志实证：`ChecksumTracker.GenerateChecksum ← NetFullCombatState.CardState.Serialize ←
    /// SerializableCard.Serialize ← SavedProperties.WritePropertyName`，表现就是牌打出后卡在手牌里。
    ///
    /// 挂在基类上是因为它三个目标构建都在（`Cards/CollectiblePetCards.cs` 那几张藏品卡是 113 才有的），
    /// 而名字登记是**全局**的：只要有一个模型声明过就行。`SaveIfNotPropertyDefault` + 永远 false
    /// ⇒ 这个属性本身永远不会被写进任何存档。
    /// </summary>
    [MegaCrit.Sts2.Core.Saves.Runs.SavedProperty(
        MegaCrit.Sts2.Core.Saves.Runs.SerializationCondition.SaveIfNotPropertyDefault)]
    public bool CharacterBossesCollectibleCopy { get; set; }

    /// <summary>
    /// ★ v0.2.1614（用户 2026-12-24）：「**多人时 boss 战背景固定使用主 Boss 的背景**」。
    /// 多人局一场会造出 2~3 只 Boss（主 Boss + 伙伴，「主 Boss」由 <see cref="Core.BossLineups"/> 抽），
    /// 而场上按职业次序重排过 ⇒ 「列表里第一只」不等于主 Boss。这里给主 Boss 那一只打标，
    /// 背景（`Patches.BossRoomBackgroundPatch`）与动态背景的画面中心都按它取。单人局
    /// 只有一只 ⇒ 它就是主 Boss，行为不变。
    /// </summary>
    internal bool IsMainBossOfFight;

    internal Player? Shadow;
    internal readonly List<PlannedPlay> Plan = new();

    /// <summary>
    /// 本回合**计划要喝的药水**（炼药猎）：`PrepareTurn` 里从剧本的 `BossTurn.Potions` 抄一份，
    /// 药水栏用它在对应图标下面标「强化」（用户 2026-10-25）。空列表 = 这回合不喝药。
    /// </summary>
    internal List<Type> PlannedPotions = new();

    /// <summary>
    /// 本场战斗里「杂耍」生成过多少张**带 Strike 标签**的复制牌（二层「杂耍战」）。
    /// 完美打击的伤害按「卡组里的打击 + 这个数」算（见 BossScriptRunner.TakeOverPerfectedStrike）。
    /// </summary>
    internal int StrikeCopiesMade;

    /// <summary>
    /// 本回合**计划里第一张攻击牌**（规划期由 <c>BossScriptPlanner.Plan</c> 填入）。
    ///
    /// 用途：「致死性」（`LethalityPower`：只让每回合第一张攻击牌增伤 50%）的**意图预览**。
    /// 原版靠战斗历史判断「是不是第一张」，而意图是在玩家回合里算的、那时历史里一张牌都还没打
    /// ⇒ 补丁 `Patches/LethalityFirstAttackOnlyPatch` 要自己判断，可它在**规划期**读不到
    /// `Plan`（那时还在构建）⇒ 之前把每一张攻击牌的 50% 都压掉了（用户 2026-11-03 实测：
    /// 「伤害预览没有计算致死性的加成」）。规划器把这个字段填上，补丁就能在规划期认出第一张。
    /// </summary>
    internal MegaCrit.Sts2.Core.Models.CardModel? PlannedFirstAttackCard;

    /// <summary>
    /// 她**自己回合开始时**的生命值（遗物「情感芯片」用：下一个回合开始若比它低 = 上一回合掉过血）。
    /// 0 = 还没记过（第 1 回合）。
    /// </summary>
    internal int HpAtOwnTurnStart;

    /// <summary>
    /// 「情感芯片」用的**战斗历史游标**：上次她回合开始时历史里有多少条。
    /// 下一个回合开始只看游标之后的 `DamageReceivedEntry` ⇒ 不依赖生命快照也不会重复计数。
    /// （2026-11-04 加：生命快照那条判据实测一次都没触发过，用历史并联兜底。）
    /// </summary>
    internal int EmotionChipHistoryMark;

    /// <summary>
    /// 「无界命匣」的**战斗开始召唤 5** 是否已经给过（用户 2026-11-04 要求改到战斗开始那一刻）。
    /// 由 `BossOsty.TryCombatStartSummon` 在「战斗真的开始了」的第一帧置位，一只 Boss 每场只给一次。
    /// </summary>
    internal bool CombatStartSummonDone;

    /// <summary>
    /// 本场战斗里她**一共拿到过多少张牌**（= 剧本每回合重建的手牌数累加）。
    ///
    /// 用途：「谋杀」（`Murder`）的伤害是「1 + 每张抽到的牌 +1」，而她的手牌是剧本重建的、
    /// 从不走原版抽牌 ⇒ 战斗历史里一条 `CardDrawnEntry` 都没有，原版公式永远是 1 点。
    /// 由 `BossScriptRunner.BuildHand` 记账（用户 2026-11-03：「谋杀没有根据她抽牌数量增伤」）。
    /// </summary>
    internal int CardsDrawnThisCombat;

    /// <summary>
    /// 「谋杀」（Murder）用的加伤计数：**每回合真正新进她手牌的张数**累加。
    /// ★ v0.2.523（用户 2026-11-09 给的算法 1+5+8+3+3 ⇒ 第 4 回合 20；再 +4+4+7+7 ⇒ 第 8 回合 42）：
    ///   · **夜魇复制出来的牌不算**（ScriptCard.NotDrawn）；
    ///   · **被「计划妥当」留在手上的牌不算**（上一回合就已经在手、类型相同的那几张）。
    /// </summary>
    internal int MurderDrawnCounter;

    /// <summary>上一回合「保留不出」的牌类型（用来判断这一回合哪些保留牌是新来的）。</summary>
    internal HashSet<Type> LastKeptTypes = new();

    /// <summary>
    /// 「谋杀」（`Murder`）**已经见过它在手牌里**没有（-1 时代已废弃，见下面两个字段）。
    /// </summary>
    internal int MurderDrawBaseline = -1;

    /// <summary>
    /// 「谋杀」是否**已经在手牌里出现过**一次（= 加伤进度从此开始累积）。
    /// </summary>
    internal bool MurderSeenInHand;

    /// <summary>
    /// 「谋杀」的**加伤进度**：她在**保留着谋杀的那几个回合**里一共抽到多少张牌
    /// （每张 = +1 伤害，卡面 `ExtraDamage`）。
    ///
    /// ★ v0.2.363（用户 2026-11-04：「谋杀的伤害好像还是不是只在手牌中被保留时抽牌才增伤，好像偏高了」）：
    ///   旧写法是 `累计 = 上回合累计 + 本回合手牌数`，**无条件**累加，
    ///   于是「谋杀已经打出去、手里没有它的那几个回合」抽的牌也被算进去了 ⇒ 伤害偏高。
    ///   现在只在**这一手她手里确实还有谋杀**的时候才把 `handNow` 加进来；
    ///   它第一次进手的那一手不计（起点归零），之后只增不减（与她设计稿一致）。
    /// </summary>
    internal int MurderDrawProgress;

    /// <summary>
    /// 「一心化万」里**还没结算**的「弃牌堆 → 手牌」张数（三层「事件机」）。
    ///
    /// `Patches/BossDiscardToHandStrengthPatch` 只在这里 `++`（它不能自己起异步链去加力量，
    /// 那会和出牌队列互相等 ⇒ 她的回合卡死，用户 2026-11-03 报的「没法结束回合」），
    /// 真正「所有单位 +N 力量」在 `PlayOne` 里、和她这一手出牌同一个 await 链里做。
    /// </summary>
    internal int PendingReturnStrength;

    /// <summary>
    /// 「抱抱先生」这一笔伤害**最后一次是哪个回合**打出去的（0 = 还没打过）。
    ///
    /// 用途（用户 2026-11-03）：那笔伤害在她**回合开始**结算，结算完就不该再挂在意图里，
    /// 等下个回合规划（`TurnNumber` ++）再显示新的数字 ⇒ <c>MrStrugglesPlays.UpcomingDamage</c> 拿它判。
    /// </summary>
    internal int MrStrugglesFiredForTurn;

    // ★ v0.2.731（用户 2026-11-17）：
    //   > 「能不能让哪些在 boss 回合开始时造成的伤害在结算后马上从伤害预览中移除，
    //   >   就像是那些攻击牌一样打一张对应的意图就消失（回合开始的伤害意图有水银沙漏、抱抱先生、
    //   >   黑洞+下回合辉星（辉星储）、大抱抱+烟囱（状态机）等）」
    //   ⇒ 与上面 `MrStrugglesFiredForTurn` 同一套口径：每个来源记「最后一次结算是在第几回合」，
    //     手牌栏最左列那条独立意图据此判断——`TurnNumber <= 记录值` 就说明这一手已经打过了，不再显示。
    //     （`TurnNumber` 在 `PrepareTurn` 里 ++ ⇒ 下一回合自然又变成「未结算」，意图重新出现。）

    /// <summary>「水银沙漏」这一笔（她回合开始对全体玩家的无来源伤害）最后结算于第几回合。</summary>
    internal int HourglassFiredForTurn;

    /// <summary>「黑洞」因**下回合辉星到账**触发的那一笔最后结算于第几回合。</summary>
    internal int BlackHoleFiredForTurn;

    /// <summary>「大抱抱」的煤灰经「烟囱」触发的那一笔最后结算于第几回合。</summary>
    internal int BigHugFiredForTurn;


    /// <summary>
    /// 这张牌是不是「本回合计划里的**第一张攻击牌**」（给「致死性」用）。
    ///
    /// 两级判据（和补丁/意图构造两侧共用，避免两边各写一套）：
    ///   ① 规划期：`Plan` 还在构建 ⇒ 用规划器记下的 <see cref="PlannedFirstAttackCard"/>；
    ///   ② 计划已填好（出牌期重算意图）：按 `Plan` 顺序找第一张非「惊逃」的攻击牌。
    /// </summary>
    internal bool IsFirstPlannedAttackCard(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card == null) return false;
        try
        {
            var hint = PlannedFirstAttackCard;
            if (hint != null) return ReferenceEquals(hint, card);
        }
        catch { /* 忽略 */ }
        try
        {
            foreach (var play in Plan)
            {
                var c = play?.Card;
                if (c == null) continue;
                if (play!.StampedeOnly) continue;
                MegaCrit.Sts2.Core.Entities.Cards.CardType type;
                try { type = c.Type; } catch { continue; }
                if (type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) continue;
                return ReferenceEquals(c, card);
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>计划里是不是**确实有这张刀牌**（按实例比对）。</summary>
    internal bool PlanContainsShivCard(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card == null) return false;
        try
        {
            foreach (var play in Plan)
            {
                if (play?.Card != null && ReferenceEquals(play.Card, card)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// 这张刀牌是不是「本回合计划里的**第一把刀**」。
    ///
    /// 用途（用户 2026-11-03 的玩家反馈：「幻刃的增伤会错误的显示到后续小刀上导致预计伤害存在误差」）：
    /// 「幻影之刃」的增伤只给**每回合第一把小刀**（反编译 `PhantomBladesPower.ModifyDamageAdditive`
    /// 靠「本回合还没有刀打完」判断），可意图是在她出手**之前**算的、历史里一把刀都没有
    /// ⇒ 它会给**每一把刀**都 +9。补丁 `Patches/PhantomBladesFirstShivPatch` 用这里的判据把后面的压回 0。
    /// </summary>
    internal bool IsFirstPlannedShivCard(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card == null) return false;
        try
        {
            foreach (var play in Plan)
            {
                var c = play?.Card;
                if (c == null) continue;
                bool shiv;
                try { shiv = Core.ShivPlays.IsShiv(c) || play!.GeneratedShivs > 0; }
                catch { shiv = false; }
                if (!shiv) continue;
                return ReferenceEquals(c, card);
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
    /// <summary>
    /// 本回合**计划里排在 <paramref name="card"/> 之前**的「奥斯提攻击」张数（猛晃的段数要用）。
    ///
    /// 为什么要按计划数：反编译 `Rattle.CalculatedHits` 数的是战斗历史里「本回合奥斯提攻击过几次」，
    /// 而意图是在她还没出手时算的（历史是空的）⇒ 永远显示 1 段
    /// （用户 2026-11-03：「猛晃不会正确显示它被打出的段数」）。
    /// 规划期 `Plan` 还是空的，那边由 <c>BossScriptPlanner</c> 自己的计数器补（见那里的 extraHits）。
    /// </summary>
    internal int OstyAttacksBefore(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        if (card == null) return 0;
        int n = 0;
        try
        {
            foreach (var play in Plan)
            {
                var c = play?.Card;
                if (c == null) continue;
                if (ReferenceEquals(c, card)) return n;
                if (Core.BossScriptPlanner.IsOstyAttack(c) && !play!.StampedeOnly) n++;
            }
        }
        catch { /* 忽略 */ }
        return n;
    }

    /// <summary>
    /// 「杂耍」造出来的**复制牌实例**（引用集合）。
    ///
    /// 用途：`BuildHand` 每回合都会**重新创建**剧本牌，旧的那批会留在弃牌堆里
    /// ⇒ 完美打击（数 `AllCards` 里带 Strike 标签的牌）会把这些陈年副本也算进去（虚高）。
    /// 所以每回合重建手牌前，把「带 Strike 标签、但不是这里登记的复制牌」的旧实例从各牌堆里清掉
    /// ⇒ 牌堆里始终只有「这套牌的 6 张」+「杂耍真正生成的复制」（后者正是设计要的每循环 +1）。
    /// </summary>
    internal readonly HashSet<MegaCrit.Sts2.Core.Models.CardModel> StrikeCopyInstances =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 「王者之拳」（<c>KinglyPunch</c>）在本场战斗里累计成长了多少伤害（二层「征服者储君」，用户 2026-11-02）。
    ///
    /// 原版（反编译 `KinglyPunch.AfterCardDrawn`）：**每当你抽到这张牌**，就把
    /// `DynamicVars["Increase"]`（未升级 4 / 升级 6）加到这张牌的 `Damage` 上，本场永久有效。
    /// 而我们的手牌每回合都是 `BuildHand` **新建实例** ⇒ 抽牌钩子根本不触发、成长全丢
    /// （用户实测：「王者之拳没有在每次抽到时增加伤害」）。
    /// 所以改成记在 Boss 身上：每次造这张牌时先把累计值补进 `Damage`，再把这次的 `Increase` 累计进去
    /// （＝原版「抽到就涨」的语义：**第一次抽到那一手也已经在卡面上涨过了**）。
    /// </summary>
    internal int KinglyPunchBonus;

    /// <summary>
    /// **这只是哪一套设计**（<c>BossKeys</c> 的 Key，例如 `SILENT_BREWER` / `REGENT_KING` / `IRONCLAD_JUGGLER`），
    /// 由**生成它的那个遭遇**在 `GenerateMonsters` 里写下（主 Boss 与伙伴都会写）。
    ///
    /// 为什么必须记下来（v0.2.333，用户 2026-11-03：「炼药猎死亡提示不对，显示成刀猎的了」）：
    /// 死亡提示 / 跟踪锁定的名字 / 地图徽章原来都是「按 (角色, 幕) 再算一次变体」
    /// （<c>CharBossEncounters.TierEncounterFor</c> 里的 `SilentBrewerAt3()` / `KingActive()` …），
    /// 而那些判据是**本场锁定 + 从当前 CombatState 的房间遭遇读**——玩家死亡那一刻战斗正在结束，
    /// CombatState 已经换了/空了 ⇒ 锁定表被清空、重新算就落到同一档的**主变体**上
    /// （炼药猎 → 刀猎、王储 → 铸剑储君、杂耍战 → 放血战…）。
    /// 记在实例上就没有这个问题：它跟着这只 Boss 出生，永不重算。
    /// </summary>
    private string? _spawnVariantKey;

    /// <summary>
    /// 这只 Boss **出生时钉下的设计 Key**（来自本场遭遇，见 `CharBossEncounterBase.GenerateMonsters`）。
    ///
    /// ★★ v0.2.930（用户 2026-11-24：「我使用思维抽取从王储身上获得了仆从储的藏品」，
    ///   日志：`藏品判定：REGENT_BOSS act2 变体=REGENT_MINION ⇒ Guards`，而**场上打的却是王储**）：
    ///   以前 `Def` 只看 `PinnedVariantKey`（那是 `XxxBoss` 暴露类自己钉的死值），
    ///   而**正常流程造怪用的是角色基类**（`RegentBoss` 等）+ 这个 `SpawnVariantKey`
    ///   ⇒ `Def` 拿不到 pin，`ActiveVariant` 退回「按 `Enabled()` 判定」（种子 + 遭遇推断），
    ///   一旦那一层判成兄弟设计（王储 / 仆从储、刀猎 / 炼药猎…），**打的那只**和
    ///   **归档身份（遭遇 / 藏品 / 死亡提示）**就对不上了。
    ///   现在赋值时清掉 `Def` 缓存，让 `Def` 跟着它走（见 `Descriptor.cs` 的 `Def`）。
    /// </summary>
    internal string? SpawnVariantKey
    {
        get => _spawnVariantKey;
        set
        {
            if (string.Equals(_spawnVariantKey, value, StringComparison.Ordinal)) return;
            _spawnVariantKey = value;
            DefCache = null;     // ★ Def 依赖它 ⇒ 一变就重算（以前缓存的可能是主设计）
        }
    }

    /// <summary>这场战斗的药水栏位/初始药水是否已经处理过（只做一次）。</summary>
    internal bool PotionsPrepared;

    /// <summary>
    /// 本回合**已经喝掉几瓶药水**（`PrepareTurn` 清零，`BossPotions.DrinkAsync` 每喝一瓶 +1）。
    ///
    /// 用途：爬行动物饰品「每喝一瓶本回合 +3 力量」那笔力量，
    /// 意图里既要提前补上（否则玩家回合看到的攻击意图全都低 9 点），
    /// 又要在她真的喝下去之后**撤掉同样的量** —— 否则「预补 + 真实力量」会叠成 +18，
    /// 面板先高 9 点再跳回去（用户 2026-10-26 实测「修正后的伤害基础上 +9 然后再跳回去」）。
    /// 见 <c>Core/BladesGrowth.PotionStrengthRise</c>。
    /// </summary>
    internal int PotionsDrunkThisTurn;

    /// <summary>本回合「炼制药水」要炼的几瓶（按剧本顺序排队，出牌时逐张取）。</summary>
    internal Queue<Type> PlannedBrews = new();

    /// <summary>本回合「打某张牌之前先喝哪瓶」（复制药水夹在牌中间）。</summary>
    internal Queue<(Type Card, Type Potion)> PlannedDrinks = new();

    /// <summary>
    /// 本回合手牌里那些**不在 <see cref="Plan"/> 里、但确实会被打出去**的展示牌
    /// （目前只有所向无敌：回合结束从摸牌堆顶免费打出）。
    ///
    /// 复用 <see cref="PlannedPlay"/> 只为了带上它的 <c>Intents</c>：手牌栏要把这张牌
    /// **下面的意图**（所向无敌 = 守势）画出来（用户实测要求），但出牌阶段不会打它。
    /// 由 <see cref="Core.BossScriptPlanner.Plan"/> 每回合重填；有它在就画亮。
    /// </summary>
    internal readonly List<PlannedPlay> DisplayPlays = new();

    /// <summary>
    /// 本回合的「**虚意图**」：手牌里**会出现在面板上、但不会被她主动打出**的牌，
    /// 仍然要把它的意图画出来（用户 2026-12-03 对华丽猎的两条口径）：
    ///   · **奇巧 / Sly 攻击牌**（翻越撑击 / 连续反弹 / 铭记死亡）：她的「本能反应」会按丢弃优先级把它们丢掉，
    ///     一被丢掉就**自动打出** ⇒ 玩家有权在**你出牌之前**看到那份伤害。没有费、本回合不会主动出时，
    ///     这份意图是「虚的」（画出来但压淡）；
    ///   · **这一手会抽到的牌**（预览暗卡，例如逃脱计划会抽到的偏折）：抽上来之后会打的格挡/伤害也要能看见。
    ///
    /// ⚠ 与 <see cref="DisplayPlays"/> 的关键区别：**这一份绝不进原版意图表**
    /// （<see cref="PublishVanillaIntents"/> 只发 `Plan` + `DisplayPlays`），
    /// 所以「薄荷尖塔」这类读 `NextMove.Intents` 统计本回合伤害的模组**不会**把它算进去
    /// —— 与抉择储第一回合那张「天际钻头预告」同一个做法（见 `BossHandCard.AddDrillGainIntent` 的注释）。
    ///
    /// 由 <see cref="Core.GrandFinaleSilentBrain"/> 每回合（以及每次重规划）重填；其它 Boss 恒为空。
    /// </summary>
    internal readonly List<PlannedPlay> HollowPlays = new();

    /// <summary>
    /// 本回合**还没发生的「印牌事件」次数**（共鸣：她回合开始 1 次 + 本回合打君权自授/发现各 1 次）。
    ///
    /// 用途：「超质量体」的伤害按"自己生成过几张牌"加伤，而意图要**提前**把这回合还会发生的
    /// 印牌算进去；每真的发生一次就减 1（补多少收多少），减完重算意图。
    /// 用户实测要求：一回合印两次就分两次收。
    /// </summary>
    internal int PendingGenerations;

    /// <summary>一次「印牌」给超质量体加的伤害（超质量体+ 的 ExtraDamage = 4）。</summary>
    internal const int GenerationBonusPer = 4;

    /// <summary>一次印牌事件真的发生了：把提前补的那份收回去，并重算意图。</summary>
    internal void NoteGenerationFired()
    {
        try
        {
            if (PendingGenerations <= 0) return;
            PendingGenerations--;
            RefreshPlannedIntents();
            CharacterBosses.UI.BossHandUi.RefreshForce(this);
            Logger.Log($"[CharBoss] 印牌已发生：超质量体回收 {GenerationBonusPer} 点预补，剩余预补 " +
                       $"{PendingGenerations} 次");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 印牌后重算意图失败: " + e.Message);
        }
    }

    /// <summary>这一场战斗是否已经替影子 Player 触发过「战斗开始」类遗物钩子。</summary>
    internal bool CombatStartFired;

    /// <summary>本场战斗内的回合序号（1 起，剧本按它取回合）。</summary>
    internal int TurnNumber;

    /// <summary>
    /// 上一次真的重建计划时，**真人玩家**的回合号（幂等闸门用）。
    /// 见 <c>PrepareTurn</c> 顶部：装了「小小姐的战斗提示」这类会反复询问怪物下一次行动的模组时，
    /// <c>PrepareTurn</c> 会在同一回合里被多调几次 ⇒ <c>TurnNumber</c> 连跳 ⇒ 剧本取到后面的回合。
    /// </summary>
    internal int PreparedRealTurn = -1;

    /// <summary>
    /// 上一次真的重算计划时，**战斗回合号**（`CombatState.RoundNumber`）。
    ///
    /// ★ v0.2.1192（斗蛐蛐：她只打第一手就再也不出牌）：
    ///   `PrepareTurn` 开头那道「同回合重复派发」闸门原来只看 `LastCompletedTurn == TurnNumber`，
    ///   而 `TurnNumber` 的唯一 `++` 就在被它挡住的代码里 ⇒ **死锁**。
    ///   现在闸门再加一条「回合号也没变」，与 `Patches/ColosseumRoundAdvancePatch` 配套。
    ///   默认 -1 = 还没排过（第一次一定放行）。
    /// </summary>
    internal int PlannedArenaRound = -1;

    /// <summary>**这一回合**她已经打出的攻击牌张数（终结技段数要用它，见 <see cref="Core.BladesGrowth"/>）。</summary>
    internal int AttacksPlayed;

    /// <summary>
    /// 铁甲战士系列的攻击语音「待播」标记：本回合已经打出那 8 张牌之一，但**伤害还没落地**
    /// （用户 2026-11-10：「等他的攻击牌造成伤害的时候再放」）。
    /// 由 <c>Patches.IroncladBossAttackVoicePatch</c> 的 AutoPlay 前缀置位、`Hook.AfterDamageGiven` 前缀清掉。
    /// </summary>
    internal bool VoiceArmed;

    /// <summary>本回合的语音已经喊过了（每回合最多一次，`PrepareTurn` 清零）。</summary>
    internal bool VoiceFiredThisTurn;

    /// <summary>
    /// 她**回合开始时**（手套那 +1 已到账之后）的力量快照。
    /// 出牌期算"手里剑这把到底涨了多少"时靠它：<c>当前力量 − 快照</c> 才是本回合真实获得的量，
    /// 补正只补"还没到账"的部分（获得几点撤几点）。
    /// </summary>
    internal int StrengthAtTurnStart;

    /// <summary>
    /// **本场战斗爪击累计涨了多少伤害**（爪击原版把成长记在每张卡实例上，而我们的手牌每回合重建
    /// ⇒ 必须记在 Boss 身上，造新手牌时补上）。见 <see cref="Core.BossScriptRunner.BuildHand"/>。
    /// </summary>
    internal int ClawBonus;

    /// <summary>「充电」这类「下回合 +N 能量」的累计，下个 PrepareTurn 用掉后清零。</summary>
    internal int NextTurnEnergyBonus;

    /// <summary>上一回合结束时**实际**还剩多少能量（「佩尔之泪」据此给本回合 +2，见 BossHookBridge.PaelsTearsBonus）。</summary>
    internal int LeftoverEnergyLastTurn;

    /// <summary>本回合的「倒吊人额外回合」是否已经触发过（每回合开始清零）。</summary>
    internal bool _extraTurnFired;

    /// <summary>
    /// 额外回合之后的那一张牌**这一回合已经重打过几次**（v0.2.1195 起只是去重计数，每回合清零）。
    ///
    /// 以前这里是 `_doubleNextCardOnce`（bool）——「要不要重打」由它决定，而它是**本机状态**：
    /// 哪一端没走到、或者顺序差一点，两端判断就不再一致（本次要修的联机不同步）。
    /// 现在「要不要重打」由**剧本**决定（<see cref="ScriptExtraTurnDoubleEntry"/>：额外回合点名
    /// 第 N 张，则第 N+1 张要重打），这个计数只保证额外回合那一张不会被打第三遍。
    /// </summary>
    internal int _extraTurnDoubled;

    /// <summary>
    /// 「额外回合刚刚开过 ⇒ **下一张**牌要重打」的一次性兜底标记（v0.2.1195）。
    ///
    /// 主判据是**剧本牌名**（<see cref="ScriptExtraTurnDoubleEntry"/>），这个标记只在
    /// 「剧本 entry 与卡实例 entry 对不上」时接管（否则额外回合的第一张就白丢了）。
    /// 一次性：下一张牌处理完（无论有没有重打）就清掉。
    /// </summary>
    internal bool _extraTurnPendingDouble;

    /// <summary>
    /// **本回合剧本里「额外回合」点名在第几张之后**（-1 = 本回合没有）。
    /// 两端都从剧本读，不依赖任何本机状态（v0.2.1195）。
    /// </summary>
    internal int ScriptExtraTurnAfterCard()
    {
        try { return Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber)?.ExtraTurnAfterCard ?? -1; }
        catch { return -1; }
    }

    /// <summary>
    /// **本回合剧本第 <paramref name="index"/> 张牌的 entry 名**（0 起；越界/读不到 → 空串）。
    /// 用途：「额外回合」的触发与重打判据都认这个名字，于是两端结论必然一致（v0.2.1195）。
    /// </summary>
    internal string ScriptCardEntryAt(int index)
    {
        try
        {
            var cards = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber)?.Cards;
            if (cards == null || index < 0 || index >= cards.Count) return string.Empty;
            var type = cards[index]?.Card;
            if (type == null) return string.Empty;
            return MegaCrit.Sts2.Core.Models.ModelDb.GetId(type).Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>额外回合之后**要重打的那张牌**的 entry（= 剧本第 N+1 张；本回合没有额外回合 → 空串）。</summary>
    internal string ScriptExtraTurnDoubleEntry()
    {
        int after = ScriptExtraTurnAfterCard();
        return after < 0 ? string.Empty : ScriptCardEntryAt(after + 1);
    }

    /// <summary>
    /// 「能量 / 星 记账不一致」日志的配额（v0.2.1195，每类 ≤8 行）。
    /// 这两类日志是**联机对账**用的：玩家复测时两端日志里这两行的**条数是否相等**，
    /// 就能看出「谁的记账先飘了」（牌数则已经不再受它影响）。
    /// </summary>
    private static int _energyMismatchLogs;
    private static int _energySkipLogs;
    private static int _starMismatchLogs;

    /// <summary>「目标为空 ⇒ 走兜底链」日志的配额（v0.2.1195，≤8 行）。</summary>
    private static int _targetFallbackLogs;

    /// <summary>「不再等这张牌收尾」日志的配额（v0.2.1195，≤8 行）。</summary>
    private static int _playGiveUpLogs;

    /// <summary>「PLAY 结算自身抛异常」的日志上限（v0.2.1711：带上短栈，仍要限量）</summary>
    private static int _playFaultLogs;

    /// <summary>本回合的计划是否已经算过（即使算出来是空的也算）。用于读档等「没走过 RollMove」的情况。</summary>
    internal bool PlanReady;

    /// <summary>
    /// **红蓝观：玩家刚打出攻击牌 ⇒ 请帧回调把「这一回合」的手牌/计划/意图当场换成切换段**
    /// （用户 2026-11-19：「第12回合及以后，玩家打出攻击牌不会替换当回合的意图，而是会替换下回合的意图」）。
    ///
    /// 为什么必须**中途重建**：她那一回合的计划/手牌是由 `PrepareTurn`（挂 `MonsterModel.RollMove`，
    /// 也就是**玩家回合开始**那一刻）一次性算死的；玩家在**这之后**才打攻击牌 ⇒ 不重建的话
    /// 切换只能等到下个回合的 `PrepareTurn` 才生效（正是用户看到的一回合延迟）。
    /// 由 `Patches.BossFrameTickPatch` 消费（4Hz，最多晚 250ms），不在出牌钩子里直接动 UI。
    /// </summary>
    internal bool SwitchReplanPending;

    /// <summary>已经为哪个回合号重建过切换段（同一个回合里连打多张攻击牌只重建一次）。</summary>
    internal int SwitchRebuiltForTurn = -1;

    /// <summary>
    /// 她此刻是否处于**击晕**状态（用户 2026-11-04：「被吹哨等牌击晕时立刻压暗所有牌、撤掉所有意图、
    /// 本回合不行动；下回合补打上回合没完成的那份计划」）。
    ///
    /// 反编译依据（`references/sts2.dll`）：
    /// <code>
    /// public bool IsStunned => Monster?.NextMove.Id == "STUNNED";     // Creature.get_IsStunned
    /// </code>
    /// 击晕 = 把移动状态机切到一个 `MoveState("STUNNED", 空 Task)`（`Creature.StunInternal`）。
    /// 我们这只 Boss 因此**天然**做到了「本回合不行动」：`TakeTurn → PerformMove` 跑的是那个空 Task，
    /// `PlayPlannedCards` 根本没进 ⇒ `Plan` / `PlanReady` / `TurnNumber` / 手牌原封不动，
    /// 这就是「下回合补打」所需要的全部前提（详见 `docs/plans/stun-behavior.md`）。
    /// 唯一需要自己拦的是 `PrepareTurn`（见那里的闸门）。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.932（用户 2026-11-24）：「boss 因为失衡在回合内被击晕时，后续回合都没有意图」。
    /// 详见 <c>Patches/BossStunWhileExecutingPatch</c>：
    ///   · <see cref="TurnExecuting"/> = 此刻正在执行自己回合的那只 Boss（同一时间只有一只）；
    ///   · <see cref="PendingStun"/>   = 「她在自己回合里被击晕，等这回合打完再补」的待办。
    /// </summary>
    internal static CharBossMonster? TurnExecuting;

    internal bool PendingStun;

    /// <summary>
    /// 把这回合打完时补上被推迟的那次击晕（见 <see cref="PendingStun"/>）。
    ///
    /// ⚠ 必须显式把 `nextMoveId` 指定成 <see cref="ThinkStateId"/>：`CreatureCmd.Stun(creature)`
    /// 默认拿「状态栈最后一个」当后续状态，而她那会儿正在跑 `CHARBOSS_PLAY` ⇒ 晕完之后直接回到 PLAY
    /// （不经过 THINK）⇒ 再也没有人替她排计划、屏幕上永远没有意图。
    /// 指定成 THINK 之后：晕完 → THINK → `PrepareTurn` 重新规划 ⇒ 一切照常。
    /// </summary>
    internal void ApplyPendingStunIfAny()
    {
        if (!PendingStun) return;
        PendingStun = false;
        try
        {
            var creature = Creature;
            if (creature == null || !creature.IsAlive) return;
            Logger.Log($"[CharBoss] {SafeEntryName()} 回合结束 ⇒ 补上回合内那次击晕（下一个回合不行动，之后回到正常规划）");
            _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Stun(creature, ThinkStateId);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 补击晕失败（忽略）: " + e.Message);
        }
    }

    internal bool Stunned
    {
        get
        {
            try { return Creature?.IsStunned == true; }
            catch { return false; }   // NextMove 还没建好等边缘情况：当作没被晕
        }
    }

    private bool _darkPassiveSuppressed;

    /// <summary>
    /// 「本回合她的**暗黑充能球不使用被动**」（一层「黑球机」的冷却剂：玩家打出「冷光」时置位）。
    /// 由 <c>Powers/CoolantPower</c> 置位、她那回合结束时清零，
    /// 拦截点在 <c>Patches/DarkOrbPassiveSuppressPatch</c>（`DarkOrb.BeforeTurnEndOrbTrigger` 前缀）。
    ///
    /// ★ v0.2.469（用户 2026-11-07 的「彩虹机」设计：「**黑暗充能球的被动不会触发**」）：
    ///   这一幕挂着 `BossRainbowPower` 时**恒为 true** —— 即她的黑暗球整场不打被动，
    ///   不再需要等玩家打冷光。
    /// </summary>
    internal bool DarkPassiveSuppressed
    {
        get
        {
            if (_darkPassiveSuppressed) return true;
            try { return Def?.SpecialPowerForAct(ActIndex) == typeof(Powers.BossRainbowPower); }
            catch { return false; }
        }
        set => _darkPassiveSuppressed = value;
    }

    /// <summary>
    /// 正在打出的这张牌**要不要拦掉它自己的抽牌**（用户 2026-10-27：三层「巨石战」的「战斗专注」）。
    ///
    /// 为什么只按牌拦、不打开整个 Boss 的 <c>BlocksVanillaDraw</c>：巨石战那张「祭品」也会抽 3 张，
    /// 用户只要求拦「战斗专注」，所以这里做成**逐张牌**的开关 —— 出牌期间置位、
    /// <c>ShadowBossNoDraw.ShouldBlock</c> 看到非空就拦（只拦这一次出牌里的抽牌）。
    /// </summary>
    internal string? DrawBlockEntry;

    /// <summary>
    /// **正在打出的那张牌的 entry**（出牌期间置位、打完清掉）。
    ///
    /// 用途：给「按牌判断」的补丁一个窗口 —— 例如「切断」（`SEVERANCE`）会印 3 张灵魂，
    /// 而剧本里已经写好了那张灵魂（用户 2026-10-29：「把切断的印牌拦了」），
    /// `SeveranceNoCardGenerationPatch` 靠它判断「现在被打的是不是被点名的牌」。
    /// </summary>
        /// <summary>「她正在打哪张牌」的**栈**（v0.2.1177）。
    ///
    /// 以前是一个裸静态字段：出牌入口 set、`finally` 里置 null。单层没问题，但
    /// **嵌套/重入**时（一张牌的 `OnPlay` 里又触发另一张牌、或她的牌与某个异步效果交错）
    /// 内层收尾会把外层的值一起清掉 ⇒ 外层剩下的「印牌拦截」「同侧判定」全失效，
    /// 而两端交错顺序不同 ⇒ 一端拦、一端不拦 ⇒ 生成牌/随机数计数分叉
    /// （实机：客人端多一张 `SLIMEBOSS-SPLIT`、`CombatCardGeneration` 194 vs 195）。
    /// 改成栈以后，内层只弹出自己那一层，外层窗口不会被破坏。
    /// </summary>
    private static readonly System.Collections.Generic.List<string?> _playingStack = new();

    /// <summary>当前正在打出的牌（栈顶；没有就是 null）。读取方保持不变。</summary>
    internal static string? CurrentPlayingEntry
    {
        get
        {
            try
            {
                var s = _playingStack;
                return s.Count > 0 ? s[s.Count - 1] : null;
            }
            catch { return null; }
        }
    }

    /// <summary>进入一张牌的出牌窗口（与 <see cref="PopPlayingEntry"/> 成对，必须写在 finally 里）。</summary>
    internal static void PushPlayingEntry(string? entry)
    {
        try { _playingStack.Add(entry); } catch { /* 忽略 */ }
    }

    /// <summary>退出出牌窗口：只弹掉自己那一层。</summary>
    internal static void PopPlayingEntry()
    {
        try { if (_playingStack.Count > 0) _playingStack.RemoveAt(_playingStack.Count - 1); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// ★★ v0.2.1506（用户 2026-12-20：「快速 SL 还会导致本模组出现别的问题吗？」）：
    /// **清空「她正在打哪张牌」的栈** —— 每场战斗开始时调（见 `BossHookBridge.FireCombatStart`）。
    ///
    /// 为什么需要：快速 SL（「重启房间」/ 读档）会**中途掐断**上一场战斗，`PlayOne` 的 `finally`
    /// 不一定跑得到 ⇒ 栈里留着上一张牌的 entry。残留会让「当前正在打哪张牌」判据全线错位：
    ///   · `SeveranceNoCardGenerationPatch`（印牌拦截）误拦 / 漏拦；
    ///   · `OrbPrefersDieForYouPetPatch` 里 `playing.Length > 0` 直接 return ⇒「充能球改打替身」整条失效。
    /// </summary>
    internal static void ResetPlayingStack()
    {
        try { _playingStack.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// **印牌要被拦掉的牌**（按 entry 点名）：它们生成出来的牌，剧本里已经摆好了，
    /// 再印一张就会让手牌/计划对不上。
    ///   · 「切断」（`SEVERANCE` → 3 张灵魂：抽牌堆随机一张 / 弃牌堆一张 / **手牌一张**）；
    ///   · 观者「**欺瞒现实**」（`WATCHER_DECEIVE_REALITY`，用户 2026-11-16：「平安不知道为什么会被打两次」）
    ///     —— 反编译 `WatcherDeceiveReality.OnPlay`：`GainBlock(4)` + `AddGeneratedCardToCombat(CreateCard&lt;WatcherSafety&gt;(), (PileType)2, …)`
    ///     即**往手牌里再塞一张「平安」**。而剧本第 4 / 11 回合本来就写着「平安」，
    ///     多出来的那张会在补打重规划时按类型又被匹配一次 ⇒ 平安打两次。
    ///     拦掉那张 token，欺瞒现实自己那 4 点格挡照旧（它走 `GainBlock`，不走印牌）。
    /// </summary>
    internal static readonly HashSet<string> BlocksGeneratedCardsEntries = new(StringComparer.Ordinal)
    {
        "SEVERANCE",
        "WATCHER_DECEIVE_REALITY",
        "WATCHER-DECEIVE_REALITY",
        // ★ v0.2.712（二层 1 号「印牌观」，用户 2026-11-16）：「改造现实」同样会印一张「惩恶」，
        //   而剧本第 1 / 6 回合本来就写着「惩恶+」⇒ 拦掉原版那份，改由
        //   `Powers.BossMasterRealityPower.TriggerPrintAsync` 手动补结算「生成了一张牌」
        //   （触发她的「创世之柱」+格挡 /「武器库」+力量）。
        "WATCHER_CARVE_REALITY",
        "WATCHER-CARVE_REALITY",
    };

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        // ★ v0.2.1043（用户 2026-12-03）：打过一次角色 Boss ⇒ 图鉴里「涅奥的祝福」解锁
        try { Patches.NeowBlessingCompendiumPatch.MarkSeen("遇到了角色 Boss"); } catch { /* 忽略 */ }
        CombatStartFired = false;   // 新的一场战斗
        TurnNumber = 0;
        PreparedRealTurn = -1;      // 幂等闸门跟着新战斗清零
        PlannedArenaRound = -1;     // ★ v0.2.1192：竞技场「同回合重复派发」闸门的回合号也跟着清零
        _thinkPreviewTurn = -1;     // ★ v0.2.1267：新战斗 ⇒ 「下一回合预览」重算（否则沿用上一场那回合的）
        NextTurnEnergyBonus = 0;
        // ★ v0.2.573：「能量汲取」的升级进度也必须每场清零。
        //   怪物 Model 在同一次运行里会被复用（上面那行 `CombatStartFired = false` 就是为此），
        //   而 `_persistentlyUpgraded` 会让 BuildHand 把「上一场升过的牌」继续按升级版造出来，
        //   `DrainUpgradeStep` 残留则让下一场第 1 次能量汲取直接跳到第 2 组。
        //   用户 2026-11-11 实测（mod_log 钉住）：20:58 那场第 4 回合 能量汲取升级了 FEAR、POKE，
        //   紧接着 21:00 那场**第 1 回合**手牌就是 [POKE+,FEAR+,FRIENDSHIP+]，而当时的卡组是
        //   `deck(12): POKE,FEAR,FRIENDSHIP+,…` —— 卡组没升级，是这份残留状态补上去的。
        _persistentlyUpgraded.Clear();
        DrainUpgradeStep = 0;
        FixActHp();                 // 按真实幕数校正血量（创建生物时拿不到幕数，只能在这里补）
        try
        {
            Shadow = ShadowPlayerFactory.Attach(this);
            // 影子 Player 不在 RunState.Players 里，必须先补一条本层统计，
            // 否则玩家打 Boss 时伤害结算会在「查玩家统计」处抛异常、牌卡在半空（实测）
            BossRunStats.Ensure(CombatState, Shadow);
            // 「跟踪锁定」跨战斗不能带过来：残留会让层数越叠越多，而两边历史不同
            // ⇒ 联机校验时 LOCK_ON_POWER 的层数不一致 → 状态分歧掉线（2026-10-22 实测）。
            Core.BossLockOn.CleanupStaleForNewFight(this);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] shadow player setup failed: " + e);
        }

        // ★ 用户 2026-11-14：调试开关打开时把真人玩家的血量调到 10000 —— 塔罗愚的「死亡」会上 8 层灾厄，
        //   而灾厄**无视缓冲**直接秒人（用户原话：「不是 bug，是机制」）⇒ 测试会提前结束。
        //   只在 charbosses_debug.txt 存在时生效。
        try { Core.DebugMode.TestPlayerHp(CombatState); } catch { /* 调试用，失败不影响战斗 */ }

        // 角色立绘是朝右画的，站到敌方一侧后会背对玩家 → 水平镜像
        BossVisuals.FaceThePlayer(this);

        // 充能球：用原版球位节点（我们这只怪被判成「不是玩家」，原版不会替它挂球位）
        CharacterBosses.UI.BossOrbDisplay.Attach(this);

        // ★ 2026-11-04（玩家反馈「铁甲战士皮肤『绯刃战姬』换不了 Boss 的皮肤」）：
        //   有一类皮肤 mod **根本不用** `CharacterModel.VisualsPath` / `CreateVisuals()`，
        //   而是在 `NCreature._Ready` 的后置补丁里判 `entity.Player?.Character.Id.Entry`
        //   然后把自己的场景塞进立绘节点。而我们在 `_Ready` 那一刻 `Entity.Player` 还是 null
        //   （影子玩家刚在上面的 try 里才绑上）⇒ 它们一律 return，Boss 永远是原版模型。
        //   这里在影子玩家绑好之后，把那些补丁对这只 Boss 的节点**补跑一次**。
        //   （为什么不干脆提前绑玩家：见 SkinReadyPatchReplay 的说明 ——
        //     `Creature.IsPlayer => Player != null` 会让原版挂球位管理器、隐藏血条、把 Boss 摆到玩家侧。）
        if (Shadow != null)
        {
            var skinNode = MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.GetCreatureNode(Creature);
            try
            {
                Patches.SkinReadyPatchReplay.Replay(skinNode, "AfterAddedToRoom");
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 皮肤补跑（立绘）失败（忽略）: " + e.Message);
            }

            // ★ v0.2.1338（第四层兼容，用户 2026-12-17：「夜隐猫忍」皮肤让静默猎手 Boss 变成空气）：
            //   那一类 mod 的「给生物套皮肤 / 起 Idle」写在**它自己的运行时**里，判据是
            //   `creature.Player != null && Player.Character.Id.Entry == "silent"` —— 而我们的 Boss
            //   在 `NCreature` 建节点那一刻 `Player` 还是 null ⇒ 它一律 return ⇒ 骨架没套皮肤 ⇒ 画不出东西。
            //   影子玩家此刻已经绑好 ⇒ 直接调它自己的入口补做一遍（反射 + 类型名，没装就什么都不做），
            //   顺手做骨架诊断与「skin 画不出来就换一个」的自愈。
            try { Patches.BossThirdPartySkinCompat.AfterShadowBound(this, skinNode, "AfterAddedToRoom"); }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 第三方皮肤补做失败（忽略）: " + e.Message);
            }
        }

        // ★ v0.2.1584（玩家反馈：装了「kobold狗头人猎人 - Koboldified Silence」皮肤后**静默猎手 Boss 背对玩家**）：
        //   上面那段「皮肤补跑」会替皮肤 mod 重建/替换立绘节点（有的还会把 Visuals 的缩放翻个符号），
        //   而我们的朝向是**在这之前**（744 行）做的 ⇒ 补跑之后朝向就丢了/反了。
        //   所以这里**在皮肤补跑之后再确认一次**（净朝向判据见 BossVisuals.FaceThePlayer）；
        //   帧回调里还会每帧兜一次（皮肤可能随时重新建节点）。
        BossVisuals.FaceThePlayer(this);
    }

    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var think = new BossThinkState();
        var seed = new MoveState(PlayStateId, _ => Task.CompletedTask) { FollowUpStateId = ThinkStateId };
        return new MonsterMoveStateMachine(new MonsterState[] { think, seed }, think);
    }

    /// <summary>
    /// 按本回合剧本的顺序喝药（炼药猎）。栏位里没有那一瓶就跳过（并记日志）。
    /// 「强化类」药水的意图由药水栏负责显示，这里只管真的喝下去。
    ///
    /// ⚠ 每喝一瓶都要**立刻刷面板 + 停一下**（用户 2026-10-26：「喝多瓶时喝第一瓶，这回合要喝的药就全没了」）。
    /// 原因：三瓶 `OnUseWrapper` 之间没有任何等待，引擎在**同一帧**就把三瓶全结算了，
    /// 于是界面只看到「8 瓶 + 3 个意图」直接跳到「5 瓶 + 0 个意图」，中间那两瓶像凭空消失。
    /// 现在每瓶之间隔 <see cref="PotionDrinkGapSeconds"/>，一瓶一瓶消失。
    /// </summary>
    private const float PotionDrinkGapSeconds = 0.45f;

    private async Task DrinkPlannedPotionsAsync(PlayerChoiceContext ctx, Player shadow)
    {
        try
        {
            if (PlannedPotions == null || PlannedPotions.Count == 0) return;
            if (shadow == null) return;
            int heal = Def.HealPerPotionForAct(ActIndex);
            foreach (var potionType in PlannedPotions.ToList())
            {
                if (potionType == null) continue;
                PotionModel? match = null;
                foreach (var held in BossPotions.Held(shadow))
                {
                    if (held != null && held.GetType() == potionType) { match = held; break; }
                }
                if (match == null)
                {
                    Logger.Log($"[CharBoss] 剧本要喝 {potionType.Name}，但栏位里没有 → 跳过");
                    // 这一瓶「处理完了」（不会有它的力量），计数也要往前走，
                    // 否则爬行动物饰品的预补会一直替它留一份 +3（见 BladesGrowth.PotionStrengthRise）
                    PotionsDrunkThisTurn++;
                    continue;
                }
                await BossPotions.DrinkAsync(ctx, shadow, match, heal, Def.PotionsForAct(ActIndex));
                await ShowPotionGoneAsync();
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 喝药水阶段失败: " + e.Message);
        }
    }

    /// <summary>喝完一瓶之后：立刻重画状态条，并停一小会儿让对方**看得见这一瓶消失**。</summary>
    private async Task ShowPotionGoneAsync()
    {
        // ⚠ 顺序很关键：**先按新的真实力量重算意图，再重画**。
        // 少这一句就会「预补的那笔力量 + 已经真到账的力量」叠在一起 ⇒ 攻击意图先高出一截再跳回去
        // （用户 2026-10-26 实测：喝 3 瓶药水时精确切击的伤害 +9 之后又跳回）。
        try { RefreshPlannedIntents(); }
        catch { /* 重算失败也不影响战斗 */ }
        try
        {
            CharacterBosses.UI.BossHandUi.Refresh(this);
        }
        catch { /* 画不出来不影响战斗 */ }
        try { await Cmd.Wait(PotionDrinkGapSeconds); }
        catch { /* 同上 */ }
    }

    /// <summary>
    /// 「夜魇」（`NightmarePower`）：原版 `BeforeHandDraw` 里「把选中的牌复制 `Amount` 张进手牌，然后移除自己」。
    /// 那条钩子只派发给 `CombatState.Players` 里的玩家 ⇒ **影子玩家收不到** ⇒ power 永远挂着不消失
    /// （用户 2026-10-25：「夜魇 buff 不会清除」）。
    ///
    /// 这里在她回合开始时替它结算一次：
    ///   · 用反射读 power 的内部数据（`GetInternalData&lt;Data&gt;().selectedCard`）拿到那张被选中的牌；
    ///   · 复制 `Amount` 张进手牌（照抄原版 `CreateClone` + `AddGeneratedCardToCombat(..., PileType.Hand, player)`）；
    ///   · 无论如何都把 power 移除（读不到选中牌也至少让 buff 不再残留）。
    /// </summary>
    private async Task SettleNightmareAsync(PlayerChoiceContext ctx)
    {
        try
        {
            var power = Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.NightmarePower>();
            if (power == null || Shadow == null) return;

            // ★ v0.2.520（用户 2026-11-09：「拦掉夜魇印牌，因为印的杂技我都在剧本里写好了」）：
            //   「华丽猎」这一套的剧本已经把复制品写在后面几回合了 ⇒ 这里**只把 power 移除**，
            //   不再凭空往手牌里塞 N 张复制（否则手牌里会多出一份，剧本的点名就对不上了）。
            bool noClones = false;
            try { noClones = Def?.BlocksNightmareClonesFor(ActIndex) == true; } catch { noClones = false; }

            int amount = 0;
            try { amount = (int)power.Amount; } catch { amount = 0; }
            MegaCrit.Sts2.Core.Models.CardModel? selected = SelectedCardOf(power, Shadow);

            if (noClones)
            {
                Logger.Log("[CharBoss] 夜魇：这套设计拦掉复制印牌（复制品已写在剧本里）⇒ 只移除这层 power");
                await PowerCmd.Remove(power);
                return;
            }

            if (selected != null && amount > 0)
            {
                for (int i = 0; i < amount; i++)
                {
                    var clone = selected.CreateClone();
                    await MegaCrit.Sts2.Core.Commands.CardPileCmd.AddGeneratedCardToCombat(
                        clone, MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand, Shadow);
                }
                Logger.Log($"[CharBoss] 夜魇：复制 {selected.Id.Entry} ×{amount} 进手牌，并移除这层 power");
            }
            else
            {
                Logger.Log($"[CharBoss] 夜魇：读不到被选中的牌（或层数 0）→ 只移除这层 power");
            }
            await PowerCmd.Remove(power);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 夜魇结算失败: " + e.Message);
        }
    }

    /// <summary>反射读 `NightmarePower` 内部数据里的 `selectedCard`（拿不到返回 null）。</summary>
    private static MegaCrit.Sts2.Core.Models.CardModel? SelectedCardOf(
        MegaCrit.Sts2.Core.Models.Powers.NightmarePower power, Player shadow)
    {
        try
        {
            var dataType = typeof(MegaCrit.Sts2.Core.Models.Powers.NightmarePower)
                .GetNestedType("Data", System.Reflection.BindingFlags.NonPublic);
            var getter = typeof(MegaCrit.Sts2.Core.Models.PowerModel)
                .GetMethod("GetInternalData", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (dataType == null || getter == null) return null;

            var data = getter.MakeGenericMethod(dataType).Invoke(power, null);
            if (data == null) return null;

            var cardField = dataType.GetField("selectedCard");
            return cardField?.GetValue(data) as MegaCrit.Sts2.Core.Models.CardModel;
        }
        catch { return null; }
    }

    /// <summary>
    /// 诊断：她出手前打一行「玩家侧都有谁、还剩多少血/格挡、身上挂没挂『为你而死』」。
    ///
    /// 起因（用户 2026-11-04）：「我的奥斯提有的时候不能成功替我承担伤害」——
    /// 光看现有日志只能看到「奥斯提 死亡」这种**结果**，看不到「她这一手之前奥斯提还在不在、有几滴血」，
    /// 于是没法判断是「它已经不在了」还是「这一手的伤害本来就不归它挡」。
    /// 只读、只打一行，不改变任何战斗行为。
    /// </summary>
    private void LogPlayerSideSnapshot()
    {
        try
        {
            var combat = CombatState;
            if (combat == null) return;
            var parts = new List<string>();
            var seen = new HashSet<Creature>();
            foreach (var creature in combat.PlayerCreatures)
            {
                AppendPlayerSideCreature(parts, seen, creature, "真人在列");
                // ⚠ 玩家的**宠物/召唤物不在 `PlayerCreatures` 里**（实测：奥斯提只出现在 `Player.Pets` 上）
                //   —— 而「奥斯提还在不在、有几滴血」正是这一行要回答的东西，必须单独走一遍 Pets。
                try
                {
                    foreach (var pet in creature.Pets)
                        AppendPlayerSideCreature(parts, seen, pet, "宠物");
                }
                catch { /* 忽略 */ }
            }
            Logger.Log($"[CharBoss] 玩家侧快照（她第 {TurnNumber} 回合出手前）：" +
                       (parts.Count == 0 ? "（没有活着的玩家侧生物）" : string.Join(" | ", parts)));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 玩家侧快照失败（不影响战斗）: " + e.Message);
        }
    }

        /// <summary>
    /// 把她**消耗牌堆**里那些「回合开始时自动复燃」的牌打出来。
    ///
    /// 原版钩子：<c>AbstractModel.AfterAutoPrePlayPhaseEnteredEarly(ctx, player)</c>
    /// （反编译 `Bombardment` 的实现：`if (Pile?.Type == Exhaust &amp;&amp; player == Owner) await CardCmd.AutoPlay(ctx, this, null);`）。
    /// 派发对象是 `CombatState.Players` 里的真人玩家 ⇒ 影子玩家永远收不到，所以这里自己扫一遍。
    /// 只读消耗牌堆、逐个 try/catch：一张出事不影响其它的。
    /// </summary>
    private async Task PlayExhaustPrePlayCardsAsync(PlayerChoiceContext ctx, MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState pcs)
    {
        try
        {
            if (pcs == null || Shadow == null) return;
            List<MegaCrit.Sts2.Core.Models.CardModel> cards;
            try { cards = new List<MegaCrit.Sts2.Core.Models.CardModel>(pcs.ExhaustPile.Cards); }
            catch { return; }
            if (cards.Count == 0) return;

            foreach (var card in cards)
            {
                if (card == null) continue;
                if (Creature == null || Creature.IsDead) return;
                // ★ v0.2.716（用户 2026-11-16「印牌观」）：「奇迹」**不再每回合复燃**。
                //   「至纯之水」给的那张奇迹打完就进消耗堆，而它的复燃钩子**每回合白送 1 点能量**
                //   ⇒ 她的能量永远比剧本多 1（日志铁证：`回合开始复燃：WATCHER-MIRACLE（在消耗牌堆里）
                //   已按其自身钩子打出`，紧接着那一回合 `剧本第 9 回合 … 余费=1`，多打出一张「惩恶」）。
                //   她每一回合的能量必须严格等于剧本值，否则「没费」的牌就会被打出来。
                string skipEntry = string.Empty;
                try { skipEntry = card.Id?.Entry ?? string.Empty; } catch { skipEntry = string.Empty; }
                if (skipEntry.IndexOf("MIRACLE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (_miracleSkipLogs++ < 5)
                        Logger.Log("[CharBoss] 消耗牌堆复燃：跳过「奇迹」（否则每回合白送 1 点能量，剧本能量就对不上了）");
                    continue;
                }
                try
                {
                    // ★ v0.2.1054（玩家 2026-12-02 报告「第三回合轰击储不同步」）：
                    //   这条「消耗牌堆复燃」是**我们自己扫的**（原版只派发给 `CombatState.Players` 里的真人），
                    //   而「轰击」的钩子内部是 `CardCmd.AutoPlay(...)` —— 一张真牌真的再打一遍。
                    //   两端只要对这个动作的执行次数/时点有任何差异，能量·星·血量就会当场分叉
                    //   （现场：她第 3 回合 host 能量=2 / guest 能量=5，正是这一手）。
                    //   这里把「打之前 / 打之后」的能量、星、消耗堆张数、手牌数都记下来，用来定位是哪一端没打/多打。
                    string entryName = SafeEntryOfCard(card);
                    int e0 = -1, s0 = -1, ex0 = -1, hand0 = -1;
                    try { e0 = pcs.Energy; } catch { e0 = -1; }
                    try { s0 = (int)pcs.Stars; } catch { s0 = -1; }
                    try { ex0 = pcs.ExhaustPile.Cards.Count; } catch { ex0 = -1; }
                    try { hand0 = pcs.Hand.Cards.Count; } catch { hand0 = -1; }

                    await card.AfterAutoPrePlayPhaseEnteredEarly(ctx, Shadow);

                    int e1 = -1, s1 = -1, ex1 = -1, hand1 = -1;
                    try { e1 = pcs.Energy; } catch { e1 = -1; }
                    try { s1 = (int)pcs.Stars; } catch { s1 = -1; }
                    try { ex1 = pcs.ExhaustPile.Cards.Count; } catch { ex1 = -1; }
                    try { hand1 = pcs.Hand.Cards.Count; } catch { hand1 = -1; }

                    Logger.Log($"[CharBoss] 回合开始复燃：{entryName}（在消耗牌堆里）已按其自身钩子打出" +
                               $"（第 {TurnNumber} 回合；能量 {e0}→{e1}、星 {s0}→{s1}、" +
                               $"消耗堆 {ex0}→{ex1}、手牌 {hand0}→{hand1}）");
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 回合开始复燃失败（{SafeEntryOfCard(card)}）: {e.Message}");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 消耗牌堆复燃扫描失败: " + e.Message);
        }
    }

    /// <summary>调试用的安全取牌名。</summary>
    private static int _miracleSkipLogs;

    private static string SafeEntryOfCard(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>快照里的一行：名字 / 阵营 / 血量 / 格挡 / 全部 power（含「为你而死」）。</summary>
    private static void AppendPlayerSideCreature(List<string> parts, HashSet<Creature> seen,
                                                 Creature? creature, string source)
    {
        try
        {
            if (creature == null || creature.IsDead) return;
            if (!seen.Add(creature)) return;
            string powers;
            // ★ v0.2.514（用户 2026-11-08：「仆从储也会给玩家加力量」）：把**层数**也打出来 ——
            //   以前只打能力名，看不出「力量到底涨没涨、涨了几点」，定位不了是谁给的。
            try { powers = string.Join(",", creature.Powers.Select(p => p.Id.Entry + ":" + p.Amount)); }
            catch { powers = "?"; }
            string who = creature.Monster == null ? "真人玩家" : source;
            parts.Add($"{creature.Name}({who}) hp={creature.CurrentHp}/{creature.MaxHp} " +
                      $"格挡={creature.Block} powers=[{powers}]");
        }
        catch { /* 单个失败不影响其它 */ }
    }

    /// <summary>
    /// 这一张是不是剧本里标了「出手前先清空她的抽牌堆」的（`ScriptCard.EmptyDrawPileFirst`）。
    /// 目前只有「华丽猎」第 9 回合的「华丽收场」（原版要求抽牌堆为空才能打出）。
    /// </summary>
    private bool ScriptCardWantsEmptyDrawPile(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            var turn = Def?.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            if (turn?.Cards == null) return false;
            var type = card.GetType();
            foreach (var sc in turn.Cards)
            {
                if (!sc.EmptyDrawPileFirst) continue;
                if (sc.Card == type) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>把她自己的抽牌堆整堆挪进弃牌堆（为了让「华丽收场」满足「抽牌堆为空」）。</summary>
    private void EmptyOwnDrawPile()
    {
        try
        {
            var pcs = Shadow?.PlayerCombatState;
            if (pcs == null) return;
            var draw = new List<CardModel>();
            foreach (var c in pcs.DrawPile.Cards) if (c != null) draw.Add(c);
            if (draw.Count == 0) return;
            foreach (var c in draw)
            {
                try
                {
                    pcs.DrawPile.RemoveInternal(c, true);
                    pcs.DiscardPile.AddInternal(c, -1, true);
                }
                catch { /* 单张失败不影响其它 */ }
            }
            Logger.Log($"[CharBoss] 华丽收场：先把她的抽牌堆清空（{draw.Count} 张进弃牌堆）⇒ 满足原版出牌条件");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 清空抽牌堆失败: " + e.Message); }
    }

    private static int _deadTurnSkipLogs;

    /// <summary>
    /// 最近一次**完整跑完**的回合号（v0.2.1124）。用来挡住斗兽场「同一回合把 PerformMove 派两次」：
    /// 第二次进来时 `Plan` 已空、`PlanReady=false`、回合号没变 ⇒ 整手跳过，不重跑回合开始钩子。
    /// </summary>
    private int LastCompletedTurn;

    private static int _dupTurnSkipLogs;

    /// <summary>
    /// **「打断这只 Boss 的回合」的一次性请求**（v0.2.1127）。
    /// 目前唯一来源：恐惧模式下**红蓝观的时间扭曲**数满 12 张，打断她对面的那只角色 Boss
    /// （用户口径：「给敌方角色 boss 计数并打断其回合，就像打断玩家的那样」）。
    /// 出牌循环每张牌之间检查一次；`PlayPlannedCardsCoreAsync` 收尾时清掉，不会串到下一回合。
    /// </summary>
    internal bool InterruptRequested;

    /// <summary>请求打断这只 Boss 这一回合剩下的出牌（幂等）。</summary>
    internal void RequestInterrupt(string why)
    {
        InterruptRequested = true;
        Logger.Log($"[CharBoss] {SafeEntryName()}：收到打断请求（{why}）⇒ 这一回合剩下的牌不再打");
    }

    /// <summary>
    /// 她**是不是已经死了**（v0.2.872）。
    ///
    /// 保守口径：**查不出来就当作还活着**（拿不到 `Creature`、属性读取抛异常都算「活着」），
    /// 绝不因为查询失败就跳过她的一整手 —— 那道闸门只负责挡「确定已经死亡」的情况。
    /// </summary>
    internal bool DeadForThisTurn(out string why)
    {
        why = string.Empty;
        try
        {
            var creature = Creature;
            if (creature == null) { why = "拿不到生物"; return false; }

            bool dead = creature.IsDead || !creature.IsAlive;
            if (!dead) return false;

            int hp = -1;
            try { hp = creature.CurrentHp; } catch { /* 忽略 */ }
            why = $"IsDead={creature.IsDead} IsAlive={creature.IsAlive} HP={hp}";
            return true;
        }
        catch (Exception e)
        {
            why = "查询失败: " + e.Message;
            return false;
        }
    }

    internal string SafeEntryName()
    {
        try { return Def?.Key ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 「她这一手走到哪一步了」的进度标记（v0.2.872，纯诊断）。
    ///
    /// 用途：玩家报「回合卡住」时，日志里没卡住前的最后一行，`ProbeTurnStall` 会把这个标记打出来，
    /// 于是下一份日志就能直接看出是卡在**出牌前 / 药水 / 哪一张牌 / 回合收尾**哪一步。
    /// 只在内存里留一个字符串，不写文件、不影响任何逻辑。
    /// </summary>
    internal static string StageMarker = "-";

    internal static void MarkStage(string stage)
    {
        try { StageMarker = stage; } catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// 她这一手**整体兜底**（v0.2.872）。真正的实现在 <see cref="PlayPlannedCardsCoreAsync"/>。
    ///
    /// 为什么要在外面再包一层：她这一手是**原版敌方回合任务 await 的**（`MoveState` 的委托）。
    /// 里面只要有一句抛出去（异体生物已死、选牌器拿不到、某个 mod 的钩子炸了……），
    /// 异常就会一路冒到原版那条敌方回合的任务里 —— 表现就是「回合结束不了」而不是一句报错。
    /// 所以这里把所有异常吞掉并记日志：这一手该画的没画完，但**回合一定走完**（与 mod 一贯口径一致）。
    /// </summary>
    private async Task PlayPlannedCards(IReadOnlyList<Creature> targets)
    {
        // ★ v0.2.932（用户 2026-11-24）：标记「她正在执行自己的回合」——
        //   `BossStunWhileExecutingPatch` 靠它把「回合内的击晕」（失衡那类：她打出的伤害被完全格挡
        //   ⇒ 原版当场把她自己打晕）推迟到下一个回合，保证这一回合的牌照常打完。
        TurnExecuting = this;
        try
        {
            await PlayPlannedCardsCoreAsync(targets);
        }
        catch (Exception e)
        {
            PlanReady = false;
            MarkStage("整手异常");
            if (_turnCrashLogs++ < 20)
            {
                Logger.Log("[CharBoss] ⚠ 她这一手整体抛异常（已吞掉，避免把原版的敌方回合任务打挂）: " + e);
            }
        }
        finally
        {
            if (ReferenceEquals(TurnExecuting, this)) TurnExecuting = null;
            // 这回合的牌打完了 ⇒ 补上被推迟的那次击晕（下个回合不行动，之后回到正常规划）
            if (PendingStun) ApplyPendingStunIfAny();
        }
    }

    private static int _turnCrashLogs;

    private async Task PlayPlannedCardsCoreAsync(IReadOnlyList<Creature> targets)
    {
        // ★ v0.2.351：进这个方法的**第一行**就记日志 —— 事件机上「回合卡住」时，
        //   有这行说明卡在她自己的出牌流程里；没有这行就说明游戏根本没把她这一手派下来。
        Logger.Log($"[CharBoss] 敌方行动入口：PlayPlannedCards（第 {TurnNumber} 回合，Plan={Plan.Count} 张）");
        MarkStage($"出牌入口(第{TurnNumber}回合)");

        // ★★ v0.2.1124（斗兽场：**同一回合被派下来两次**）
        //   日志实证（v0.2.1123，第 1 回合）：
        //     19:22:04 敌方行动入口（第 1 回合，Plan=3）   ← 红蓝观正常这一手
        //     19:22:07 敌方行动入口（第 1 回合，Plan=1）   ← 愚者正常这一手
        //     19:22:10 敌方行动入口（第 1 回合，Plan=0）   ← **又进来一次**
        //     19:22:10 敌方行动入口（第 1 回合，Plan=0）   ← 另一只也又进来一次
        //   第二次是空的（计划已在第一次打完并清掉），但**「回合开始钩子」会被重跑一遍**
        //   ⇒ 水银沙漏第一回合打两次（用户实测：「一次在他回合开始时，一次在结束时」），
        //     观感上也就是「一方连续行动两次」。
        //   闸门：**同一回合、计划已空、且上一手已经收尾完成** ⇒ 整手跳过（连钩子都不跑）。
        //   ⚠ 不影响「补打」：补打时 `Plan.Count > 0`；也不影响「额外回合」——
        //     那是本方法**内部**显式重跑 `FireTurnStart`，不是再进来一次。
        if (Plan.Count == 0 && !PlanReady && LastCompletedTurn == TurnNumber && TurnNumber > 0)
        {
            MarkStage($"同回合重复派发已跳过(第{TurnNumber}回合)");
            if (_dupTurnSkipLogs++ < 12)
            {
                Logger.Log($"[CharBoss] {SafeEntryName()}：第 {TurnNumber} 回合的行动被**重复派发**了" +
                           "（斗兽场每回合会把每只怪的 PerformMove 再跑一遍）⇒ 这一手整手跳过，" +
                           "不重跑「回合开始钩子」（否则水银沙漏这类效果会一回合触发两次）");
            }
            return;
        }

        // ★ v0.2.872（玩家反馈：「多人模式的毒杀死对面其中一个会导致回合无法结束」）：
        //   单人局里她死了就是这一场打完 —— 这一手永远不会被派下来；
        //   多人局里**另一只 Boss 还活着、战斗继续**，原版仍可能把她这一回合的行动派下来。
        //   而这时她是个尸体：手牌/牌堆/能量/药水/选牌全都不该再动。以前这里没有这道闸门，
        //   她能在一个已经死亡的状态下跑完整个剧本（喝药、AutoPlay、等选牌……），
        //   任何一步等不到结果或抛异常，都会把原版那条敌方回合任务挂住 ⇒ 回合结束不了。
        //   ⇒ 死了就整手跳过，只留一行日志。真活着的 Boss 一行代码都没变。
        if (DeadForThisTurn(out string deadWhy))
        {
            PlanReady = false;
            MarkStage("已阵亡跳过");
            if (_deadTurnSkipLogs++ < 20)
            {
                Logger.Log($"[CharBoss] {(SafeEntryName())} 已经倒下（{deadWhy}）⇒ 跳过她这一手，" +
                           "不再动任何战斗状态（多人局里别的 Boss 还要继续打）");
            }
            return;
        }

        // ★★★ v0.2.1324（用户 2026-12-16：「碎屑储用的墨影幻灵的音乐不对，**提前了一回合**，错位了」）：
        //   「随回合切段」这件事从这里搬走了三种写法，现在的落点见下面「招式开始 / 回合收尾」两处：
        //     · v0.2.1324：三个值全在**她回合开始时**发（`PrepareTurn` → 这里）；
        //     · v0.2.1325：只把「重音 3」留在回合开始发，2 / 1 挪到回合收尾；
        //     · v0.2.1326（用户 2026-12-16：「**肢解的重音偏早了**」）：回合开始还不够晚 ——
        //       本方法一进门到真正打出第一张牌之间还隔着 `FireTurnStart`（回合开始钩子 / 回能 / 抽牌 /
        //       奥斯提收尾 / 彩虹机模仿学习…）。原版 `DismemberMove` 是把 3 写在**它那一招的第一行**，
        //       紧贴攻击动画 ⇒ 我们改到「她真要出牌」那一刻（出牌循环前面那一行）。

        // ★ v0.2.1138：**无条件**打出三个闸门值 —— 前面几版把日志打在 if 里面，闸门不成立时一行都看不到。
        try
        {
            var swDiag = Def?.ScriptForAct(ActIndex);
            if (ActIndex >= 0 && Core.ArenaCompat.NoRealPlayers)
            {
                Logger.Log($"[CharBoss] 切换闸门(第{TurnNumber}回合)：SwitchTurn={(swDiag?.SwitchTurn == null ? "空" : "有")} SwitchFromTurn={swDiag?.SwitchFromTurn} 已重建过={SwitchRebuiltForTurn == TurnNumber} 对面含攻击={ArenaOpponentWantsAttack()}");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 切换闸门诊断失败: " + e.Message); }

        // ★★ v0.2.1136（斗兽场，用户：「意图还是不换不惧妖邪」）：把切换判定从**规划期**挪到**出牌前**。
        //   规划期她可能比对面先算，那时对面 `Plan` 还是空的 ⇒ `ArenaOpponentWantsAttack()` 恒 false
        //   （v0.2.1134 那版就是因此在日志里一行都没打出来）。出牌前两边意图都已经发布，判据才可靠。
        try
        {
            var swNow = Def?.ScriptForAct(ActIndex);
            if (swNow?.SwitchTurn != null && TurnNumber >= swNow.SwitchFromTurn
                && Core.ArenaCompat.NoRealPlayers && SwitchRebuiltForTurn != TurnNumber)
            {
                bool foeAttacks = ArenaOpponentWantsAttack();
                Logger.Log($"[CharBoss] 第 {TurnNumber} 回合（出牌前判定切换）：对面意图含攻击={foeAttacks}"
                           + $"（切换段从第 {swNow.SwitchFromTurn} 回合起，已重建过={SwitchRebuiltForTurn == TurnNumber}）");
                if (foeAttacks)
                {
                    // ★★ v0.2.1140（用户：「12回合不惧妖邪相关刚刚没生效」）：
                    //   `BossScript.TurnAt` 换不换 `SwitchTurn` 真正的开关是 `PlayerAttackWatch.Flag`。
                    //   我前面只调了 `RebuildForSwitch`（它内部仍然走 `TurnAt`），而竞技场里真人玩家没打过攻击牌
                    //   ⇒ Flag=false ⇒ 拿到的还是**普通回合**（日志里那 12 张 WATCHER_ERUPTION_P 就是普通回合）。
                    //   ⇒ 先把 Flag 置上，再重建。
                    try { Core.PlayerAttackWatch.Flag = true; } catch { /* 忽略 */ }
                    Logger.Log($"[CharBoss] 第 {TurnNumber} 回合：**对面那只 Boss 本回合意图含攻击** ⇒ 切成「不惧妖邪无限」");
                    RebuildForSwitch("竞技场：对手意图含攻击（出牌前）", swNow.SwitchTurn);
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场不惧妖邪切换失败: " + e.Message); }

        // 读档续战等情况下可能没走过 RollMove（没算过计划），这里补算一次，
        // 否则 Boss 会白站一回合。注意用 PlanReady 区分「算过了但没牌可打」。
        if (!PlanReady)
        {
            Logger.Log("[CharBoss] perform move without a plan (reloaded?), planning now");
            PrepareTurn();
        }

        var pcs = Shadow?.PlayerCombatState;
        if (pcs == null)
        {
            Logger.Log("[CharBoss] perform move: no shadow player");
            PlanReady = false;
            return;
        }

        var ctx = new BlockingPlayerChoiceContext();

        // ★ 2026-11-05（用户设计）：三层「状态机」第 6 回合那个「洗牌」要**真的洗**
        //   —— 她的「大～抱抱」是在 `AfterShuffle` 里生成煤灰的；顺带按用户要求给每位真人玩家也塞 1 张煤灰。
        try { await DoScriptedShuffleAsync(ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 剧本洗牌失败（忽略）: " + e.Message); }

#if STS2_107
        // ★ 2026-11-05（用户实测 107）：烘焙手套在 v0.107 走 `BeforeHandDraw` —— 那时她的手牌还没重建、是空的
        //   ⇒ 原版「+1 力量」给不到她、「烧 1 张」也烧不动（日志：`此刻她手牌为空 ⇒ 跳过原版的烧牌`）。
        //   后果两个：① 涂毒猎每回合少了 +1 力量；② 本该被烧掉的那张还留在手里，等「生存者」丢弃时
        //   被我们的选牌器误选 ⇒ 奇巧的「连续反弹」没被丢掉、也就没被免费打出（用户：第二回合不打连续反弹）。
        //   ⇒ 旧版由我们自己补：先 +1 力量，再消耗剧本点名的那张。
        try { await ApplyToastyMittensForLegacy(ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 烘焙手套（旧版补）：失败 " + e.Message); }
#endif

        // Boss 出牌期间顶上自动选择器：让「抽 3 弃 1」这类需要选择的牌自动结算，
        // 否则它会等一个永远不到来的玩家选择，把整回合挂死。using 保证一定弹出。
        using var selectorScope = BossCardSelector.Push(Shadow);

        // 替影子 Player 补触发「玩家回合开始」的钩子：它的遗物/能力（召 Osty、给辉星、
        // 下回合加抽/加能量…）都挂在这上面，而它不在 CombatState.Players 里，原版不会替它触发。
        // ⚠ v0.2.351（用户 2026-11-03：「我回合结束按钮呢？事件机怎么还是不让我结束回合？」）：
        //   她的回合必须**一定能走完** ⇒ 必须有「不再等它」的退路。
        //
        // ★★ v0.2.1196（用户 2026-12-10）：「**绝不能用墙钟决定战斗状态**」。
        //   以前这里是 `Task.WhenAny(turnStartTask, Task.Delay(3000))` —— 3 秒到点就往下走，
        //   **但那条钩子链还在后台继续跑** ⇒ 它会插进「她的牌」中间结算 ⇒ 随机消耗顺序、段数两端分叉
        //   （一端到点、另一端没到点）。现在改成**纯状态判据**（与 `WaitPlaySettledAsync` 同一套，
        //   两端在同一游戏时刻得出同一个结论）：她死了 / 战斗结束 / 钩子确已收尾 /
        //   战斗进度指纹连续 45 组零变化。判据实现见 `BossHookBridge.WaitSettledAsync`。
        // ★★★ v0.2.1760（用户 2026-12-30：「斗蛐蛐时放血战的自成型黏土给格挡的时间好像晚了一回合」）：
        //   斗蛐蛐里**右边（后手）**那只的清格挡发生在「她出手前」（对面已经打完），而原版
        //   `Hook.AfterBlockCleared` 是在回合刚开始派的 ⇒ 黏土/坚韧这类「下一回合格挡」提前发下来、
        //   先被对面吃掉或白清。补派放在「回合开始钩子」**之前** —— 和玩家那边
        //   「清格挡 → AfterBlockCleared（发下一回合格挡）→ 回合开始钩子」同一顺序。
        try { await Patches.CricketRightDuelistNextTurnBlockPatch.FireDeferredAsync(this); }
        catch { /* 纯补派，失败不影响这一手 */ }

        {
            var turnStartTask = BossHookBridge.FireTurnStart(this, ctx);
            string giveUp = await BossHookBridge.WaitSettledAsync(turnStartTask, Shadow);
            if (giveUp.Length > 0)
            {
                if (_turnStartGiveUpLogs++ < 8)
                {
                    Logger.Log($"[CharBoss] 回合开始钩子等不到收尾 ⇒ {giveUp}" +
                               "（不再等它，继续这一回合）");
                }
            }
            else await turnStartTask;
        }
        Logger.Log("[CharBoss] 步骤：回合开始钩子完成");
        // ★ v0.2.1784：回合开始钩子跑完之后她的真实能量（灯笼 / 吊灯这类遗物钩子会再加一次 ——
        //   与 `PrepareTurn` 预算对比就能看出"是不是被算了两次"）。
        try { Logger.Log($"[CharBoss] 回合开始后真实能量={Shadow?.PlayerCombatState?.Energy} 星={Shadow?.PlayerCombatState?.Stars}"); }
        catch { /* 只是探针 */ }

        // 「情感芯片」（EmotionChip）：她上一回合掉过血 ⇒ 本回合开始触发所有充能球的被动
        // （原版那条按「上一个玩家回合」判历史，对影子玩家从不成立，所以自己记账，见 Core/EmotionChipPlays）。
        try { await Core.EmotionChipPlays.RunAtOwnTurnStart(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 情感芯片结算失败: " + e.Message); }
        Logger.Log("[CharBoss] 步骤：情感芯片完成");

        // 药水先喝（用户设计：炼药猎每回合都是「药水 → 牌」）：按剧本顺序喝她栏位里有的那几瓶。
        await DrinkPlannedPotionsAsync(ctx, Shadow);
        MarkStage($"药水完成(第{TurnNumber}回合)");   // v0.2.872 诊断标记
        // 喝完药水立刻刷新一次面板/状态条：状态条是按「内容指纹」节流重建的，
        // 指纹里没包含药水列表 ⇒ 不主动刷这一下，药水的增减就不会实时更新（用户 2026-10-26 实测）。
        try { CharacterBosses.UI.BossHandUi.RefreshForce(this); CharacterBosses.UI.BossHandUi.Refresh(this); } catch { /* 忽略 */ }

        // 「夜魇」：原版在 `BeforeHandDraw` 里复制选中的牌再**移除自己**，而那条钩子只派发给
        // `CombatState.Players` ⇒ 影子玩家收不到 ⇒ 用户 2026-10-25 实测「夜魇 buff 不会清除」。
        // 这里在她回合开始替它结算一次（复制 N 张进手牌 + 移除这层 power）。
        await SettleNightmareAsync(ctx);


        // 袖里乾坤的「每回合一次」以**她自己的回合**为界重置
        //（用户 2026-10-24：玩家拿到额外回合时以前每个玩家回合都重置一次，一次塞 6 把刀）。
        try { Creature?.GetPower<Powers.SleeveTrickPower>()?.ResetForBossTurn(); }
        catch (Exception e) { Logger.Log("[CharBoss] 袖里乾坤重置失败: " + e.Message); }

        // 「命运同担」（一层奇巧猎）的「她这回合第一次弃牌」同样以她自己的回合为界重置
        try { Creature?.GetPower<Powers.SharedFatePower>()?.ResetForBossTurn(); }
        catch (Exception e) { Logger.Log("[CharBoss] 命运同担重置失败: " + e.Message); }

        // 偏差认知刚刚在「Boss 回合开始」扣掉了集中（力量镜像跟着扣）→
        // 把规划时预扣的那一点从意图里还原，否则行动时显示会偏低一点（用户实测）。
        // 奥斯提收尾（清尸体 / 爪牙标记 / 镜像站位）—— 必须在 FireTurnStart 的召唤之后
        CharacterBosses.Core.BossOsty.Update(this, ctx);
        Logger.Log("[CharBoss] 步骤：奥斯提收尾完成");

        // ★ 2026-11-04（用户：「我的奥斯提有的时候不能成功替我承担伤害，是不是…」）：
        //   把**玩家侧**每个生物在「她出手前」的 HP/格挡/关键 power 打一行。
        //   以后再有人说「奥斯提没替我挡」，看这一行 + 后面那张牌的日志就能直接判定：
        //     · 奥斯提不在了（hp=0 或者压根没列出来）⇒ 前一回合就已经死了；
        //     · 奥斯提在、但这一手的伤害是 `Unpowered`（黑洞/群蛇/球被动/炸弹/冰雹…）
        //       ⇒ 原版「为你而死」只挡**有力量加成的攻击**（`props.IsPoweredAttack()`），它本来就不挡；
        //     · 奥斯提在、被这一手打死 ⇒ 下一个回合就没有它了。
        LogPlayerSideSnapshot();

        AttacksPlayed = 0;   // 新的一回合：攻击牌计数从 0 开始（终结技段数靠它）
        // 语音（铁甲战士系列）：每回合最多喊一次，待播标记也一起清掉
        VoiceArmed = false;
        VoiceFiredThisTurn = false;
        // 力量快照要在 FireTurnStart 之后取：烘焙手套每回合那 +1 已经到账，
        // 这样"本回合真实获得的力量"就只反映手里剑这类出牌过程中触发的成长。
        StrengthAtTurnStart = Core.BladesGrowth.CurrentStrength(this);

        // 出牌前**用真实能量重规划一次**（用户 2026-10-23：意图显示了要打、最后没打）。
        // 原因：牌面耗能会变（例：忧郁 `Melancholy`「每当有生物死亡，耗能 -1」），
        // 而计划是**玩家回合里**算的，那时读到的耗能与她真正出牌时可能差 1 点
        // ⇒ 计划里留着实际打不出的牌。此刻 `pcs.Energy` 正是本回合能量，重算才与执行一致。
        ReplanAtPlayStart();

        // 她回合真的开始了：「缚魂命匣」这类「回合开始时给奥斯提加生命」已经到账 ⇒
        // 以**此刻**的真实值为基准重新冻结预补（否则出击会少算回合开始那一笔，用户实测差 1）。
        // 此时她一张牌都还没打，三份「已实现」计数都还是 0，重新冻结是安全的。
        try { Core.BladesGrowth.RefreshCompensation(this, Plan); }
        catch (Exception e) { Logger.Log("[CharBoss] 重新冻结意图预补失败: " + e.Message); }
        RefreshPlannedIntents();
        // 意图刚被重算过（她回合开始已拿到力量 → 撤掉规划期"提前补的那点"）
        // ⇒ 必须整排重建手牌栏，否则增量同步会留下规划期的旧数字（用户实测）。
        CharacterBosses.UI.BossHandUi.RefreshForce(this);

        var swAll = System.Diagnostics.Stopwatch.StartNew();
        long lastMs = 0;
        Logger.Log($"[CharBoss] 回合准备完成（第 {TurnNumber} 回合）：开始逐张出牌");
        Logger.Log("[CharBoss] 出牌阶段开始");

        // ★ 一层「轰击储」：原版 `CardModel.AfterAutoPrePlayPhaseEnteredEarly(ctx, player)` 这条钩子
        //   我们**从来没接管过**（只接管了 `AfterAutoPostPlayPhaseEntered` 那一族）。而「轰击」
        //   （`Bombardment`）正是靠它在**回合开始、出牌之前**把自己从消耗牌堆里再打一遍
        //   （反编译：`if (Pile?.Type == Exhaust && player == Owner) await CardCmd.AutoPlay(ctx, this, null);`）。
        //   影子玩家不在 `CombatState.Players` 里 ⇒ 原版不会派发 ⇒ 必须自己扫一遍她的消耗牌堆。
        await PlayExhaustPrePlayCardsAsync(ctx, pcs);

        // ★ 彩虹机：先把「模仿学习」攒下的复制品（以及「无尽刀刃」那张小刀）免费打出
        try { await Core.RainbowMimic.PlayPendingAsync(this, pcs, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 彩虹机·模仿学习结算失败: " + e.Message); }

        // ★★★★ v0.2.1330（用户 2026-12-16：「重音晚了 0.3s 左右」，前一版写在她命中那一刻）：
        //   重音 3 现在是「**出牌后 0.5 秒**」发 —— 实测「开始出牌 → 掉血数字」= 800ms（1326 早 0.5s ＋
        //   1329 晚 0.3s 两式相减），而「写下去 → 听到重音」本身还有约 300ms 固有延迟
        //   ⇒ 写在**命中前 300ms**。这里只**排程**（`BossBgm.OnCometPlayStart`：记时 + 延迟写），
        //   到点由 `DelayedAccentAsync` 写；命中那一刻（`VantomCometAccentPatch` ⇒ `OnCometLanded`）
        //   负责量提前量 + 兜底补写。第 1 / 2 / 4 回合的 1 / 2 / 1 仍在**回合收尾**（`OnBossTurnEnd`）。
        try { Core.BossBgm.OnCometPlayStart(TurnNumber); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 重音排程（出牌前）失败: " + e.Message); }

        int playedIndex = 0;   // 已打出的张数（「倒吊人的额外回合」按它触发）
        foreach (var play in Plan.ToList())
        {
            if (Creature.IsDead) break;
            // ★ v0.2.1127（恐惧模式 + 竞技场）：红蓝观的时间扭曲计数满 12 ⇒ **打断**这只角色 Boss 的回合。
            //   用户口径：「让红蓝观能在恐惧模式下给敌方角色 boss 计数并打断其回合，就像打断玩家的那样」。
            if (InterruptRequested)
            {
                Logger.Log($"[CharBoss] {SafeEntryName()}：回合被「时间扭曲」打断（还剩 {Plan.Count - playedIndex} 张不打）");
                MarkStage($"被时间扭曲打断(第{TurnNumber}回合)");
                break;
            }
            try
            {
                // 「惊逃」那张：留着不动，回合结束由 StampedePlays 打出去
                //（它在 Plan 里只是为了和普通出牌共用意图重算 / 预补撤回逻辑）
                if (play.StampedeOnly) continue;
                // 计划里的牌必须还在手牌里（回合中可能被弃掉/消耗掉）→ 不在就跳过
                if (!pcs.Hand.Cards.Any(c => ReferenceEquals(c, play.Card)))
                {
                    Plan.Remove(play);
                    continue;
                }

                // ★★★ v0.2.1241（华丽猎 · 出牌阶段防漂移）：**每打一张之前**复核一次
                //   「计划里那张【华丽收场】现在还打得出来吗」。
                //
                // 为什么需要：计划算在**玩家回合**里，而她真正出牌在自己回合开始之后。这之间只要
                // 有一次「抽牌堆张数变了」，计划的算术就对不上 —— 实机踩到过的三种：
                //   ① `杂技` 抽 3 之后**弃 1 张**，把本来排在后面的那张抽牌牌弃掉了（净抽少了）；
                //   ② `逃脱计划` 出牌前往堆顶塞一张「防御」（`PlayOne` 里那段），堆顶顺序变了；
                //   ③ 抽空 ⇒ `BossPiles.Reshuffle` 把弃牌堆洗回来（堆反而变大）。
                // 原版 `GrandFinale.IsPlayable` 要求 `DrawPile.Count == 0`，对不上就**打不出来**
                // ⇒ 旧版玩家看到的是「意图挂着华丽收场、实际她一张都不打」。
                //
                // 这里做的只是：不能打就把它**从计划里摘掉**，剩下的牌照常一张张打完。
                // 判据纯同步（当前抽牌堆张数 + 计划里还没打的抽牌牌的净减少量），
                // **不 await、不重算整份计划、不碰任何计时器** ⇒ 绝不会拖住/卡住回合。
                if (Core.GrandFinaleSilentBrain.Matches(this))
                {
                    Core.GrandFinaleSilentBrain.PruneUnplayableGrandFinale(this, pcs, Plan);
                    if (!Plan.Contains(play)) continue;      // 刚被摘掉（比如那张华丽收场）
                }

                // 打这一张**之前**再按当前真实力量重算一遍意图：
                // 上一张牌触发手里剑（+1 力量）是异步到账的，若只在"打完"时重算，
                // 屏幕上可能有一瞬间还挂着上一轮的补正（用户看到的"残留 +1"）。
                // ★ v0.2.358（用户 2026-11-04：「补偿疯狂进食和一心化万获得了力量后，
                //   没有在力量实际到账后移除补偿。参考一下其他 boss」）：
                //   走到这里**有球 / 没球要分开**：没球的 Boss 走 `BladesGrowth.RecomputeAll`（那一套是
                //   为小刀/君王之剑写的）；**有球的 Boss 必须走它自己那套** `RefreshPlannedIntents`
                //   —— 后者会一并把「本回合待到手的力量」（疯狂进食 / 一心化万返手）算进去，
                //   并且减掉**已经真到账**的那部分（`PlannedStrengthGainedThisTurn`），
                //   同时保住「本回合会激发哪颗球」的意图。以前两条路都用 `RecomputeAll`
                //   ⇒ 有球的 Boss 既丢了激发意图、又把这份力量算错。
                bool orbBoss = false;
                try { orbBoss = pcs.OrbQueue.Capacity > 0; } catch { orbBoss = false; }
                if (orbBoss) RefreshPlannedIntents();
                else BladesGrowth.RecomputeAll(this, Plan, planTime: false);

                await PlayOne(ctx, pcs, play);

#if STS2_111
                // ★ v0.2.712（用户 2026-11-16「印牌观」）：「每当她打出改造现实和欺瞒现实时都会“印牌”，
                //   此时要触发创世之柱和武器库（如果她有）」。
                //   那两张牌原版会往手牌里塞一张惩恶 / 平安，而那次生成被 `BlocksGeneratedCardsEntries`
                //   拦掉了（剧本里本来就写着那两张，不拦会多一份）⇒ 原版 `AfterCardGeneratedForCombat`
                //   也就不会派发 ⇒ 这里手动补结算一次。
                try
                {
                    string entry = SafeEntryOf(play.Card) ?? string.Empty;
                    if (entry.IndexOf("CARVE_REALITY", StringComparison.Ordinal) >= 0 ||
                        entry.IndexOf("DECEIVE_REALITY", StringComparison.Ordinal) >= 0)
                    {
                        await Powers.BossMasterRealityPower.TriggerPrintAsync(this, entry);
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 印牌触发失败: " + e.Message); }
#endif
                // 额外回合的第一张牌：**真的再打一遍**（用户 2026-11-14）
                //
                // ★★ v0.2.1195（联机不同步）：判据**不再是本机 bool `_doubleNextCardOnce`**，
                //   而是**剧本里点名的那张牌**：「额外回合点名第 N 张（`ExtraTurnAfterCard`）」之后的那一张
                //   = 剧本第 N+1 张。两端都从**剧本**读同一个牌名 ⇒ 判断必然一致
                //   （本机 bool 一旦哪一端少打/多打一张就再也不会同步回来）。
                //   `_extraTurnDoubled` 只是「本回合已经重打过一次了」的去重计数，每回合清零。
                string doubleEntry = ScriptExtraTurnDoubleEntry();
                bool doubleNameHit = doubleEntry.Length > 0
                                     && string.Equals(SafeEntryOf(play.Card), doubleEntry, StringComparison.Ordinal);
                // 兜底（`_extraTurnPendingDouble`）：剧本牌名万一和卡实例的 entry 对不上，
                // 「额外回合开过之后打出的**第一张**」照样要重打（= 以前那个本机 bool 的语义）。
                bool doubleByOrder = _extraTurnPendingDouble;
                _extraTurnPendingDouble = false;      // 一次性：无论重打与否，都只管这一张
                if (((doubleNameHit && _extraTurnFired) || doubleByOrder) && _extraTurnDoubled == 0
                    && !Creature.IsDead)
                {
                    _extraTurnDoubled++;
                    try
                    {
                        Logger.Log($"[CharBoss] 额外回合：{SafeEntryOf(play.Card)} 再打一遍" +
                                   $"（回响形态式重打；判据={(doubleNameHit ? "剧本牌名 " + doubleEntry : "额外回合后第一张")}）");
                        await MegaCrit.Sts2.Core.Commands.CardCmd.AutoPlay(
                            ctx, play.Card, (MegaCrit.Sts2.Core.Entities.Creatures.Creature?)null,
                            AutoPlayType.Default);
                    }
                    catch (Exception e) { Logger.Log("[CharBoss] 额外回合重打失败: " + e.Message); }
                }
                try { Core.RainbowMimic.OnCardPlayed(this, play.Card); } catch { /* 忽略 */ }
                // 「抉择储」：玩家在「抉择，抉择」里选完之后，把「只有挑了那张才打得出」的牌接着打出去
                //（第 1 回合的天际钻头；见 CharBossMonster.Choice.cs）。其它 Boss / 其它回合是空操作。
                // ★ 2026-11-14（用户）：「倒吊人并没有真的给他一个额外回合」——
                //   `TheHangedMan` 只给自己挂 `ExtraTurnPower`，而发额外回合的 `CombatManager` 只在
                //   `CombatState.Players` 里问 `Hook.ShouldTakeExtraTurn`，**影子玩家不在里面**。
                //   所以「额外回合」实现在同一个 Boss 回合里：打完剧本标记的那一张之后，
                //   把「他的回合开始」的钩子**重跑一遍**（水银沙漏再打一次、恶魔形态再 +N 力量…），
                //   然后接着打后面的牌。剧本见 `TarotFoolScript` 第 14 回合。
                playedIndex++;
                try
                {
                    // ★★ v0.2.1195（联机不同步）：**触发判据从「本机张数」改成「剧本点名的牌名」**。
                    //   以前是 `playedIndex > extraAfter`（本机计数器）—— 只要某一端的计划里少了一张
                    //   （资源门吞牌 / 兜底目标为空 …），额外回合就会落到**不同那张牌**之后
                    //   ⇒ 后面重跑一次「回合开始」钩子的时机不同 ⇒ 力量/球/沙漏的段数两端全不一样。
                    //   现在：剧本 `ExtraTurnAfterCard = N` ⇒ 打完**剧本第 N 张**（牌名匹配）才触发。
                    //   两端读同一份剧本，判据完全一致。
                    //
                    // ⚠ 牌名匹配是**主判据**，张数判据留着当**兜底**（`|| playedIndex > extraAfter`）：
                    //   万一某个 Boss 的卡实例 entry 与剧本里那个类型算出来的 entry 对不上
                    //   （自定义卡 / 前缀），不能因此把「额外回合」整个丢掉 —— 那时退回旧张数判据，
                    //   至少行为和以前一样（这两条**同时**满足去重：`_extraTurnFired` 每回合只放行一次）。
                    int extraAfter = ScriptExtraTurnAfterCard();
                    string pointEntry = extraAfter >= 0 ? ScriptCardEntryAt(extraAfter) : string.Empty;
                    bool nameHit = pointEntry.Length > 0
                                   && string.Equals(SafeEntryOf(play.Card), pointEntry, StringComparison.Ordinal);
                    bool byCount = extraAfter >= 0 && playedIndex > extraAfter;
                    bool atPointCard = extraAfter >= 0 && (nameHit || byCount);
                    if (atPointCard && !_extraTurnFired)
                    {
                        _extraTurnFired = true;
                        _extraTurnPendingDouble = true;   // ← 「额外回合之后的第一张」的重打兜底（见下面的重打块）
                        Logger.Log($"[CharBoss] 倒吊人的额外回合：打完剧本第 {extraAfter + 1} 张" +
                                   $"（{pointEntry}；判据={(nameHit ? "剧本牌名" : "已打张数")}）" +
                                   "⇒ 重跑一次「回合开始」钩子" +
                                   "（水银沙漏 / 恶魔形态 / 遗物…），再补一份本回合能量");
                        await Core.BossHookBridge.FireTurnStart(this, ctx);
                        // ★ 用户 2026-11-14：额外回合 = 「又一个回合」⇒
                        //   ① 回响形态的「本回合前 N 张重打」计数**清零** ⇒ 额外回合的第一张也会被打两次；
                        //   ② 充能球在**这个回合结束时也结算 1 次**被动（正常回合结束时那一次照旧）。
                        // 用户 2026-11-14：额外回合开始时，他身上的「额外回合」buff 要消失
                        //（那层 `ExtraTurnPower` 是我们替他兑现完的，留着只会挂个假图标）。
                        try
                        {
                            // ⚠ 按 entry 名找（`ExtraTurnPower` 这个类型在 107 的引用里不一定存在，
                            //   而我们只需要「把他身上那层假图标摘掉」，用名字更稳）。
                            foreach (var pw in new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.PowerModel>(Creature.Powers))
                            {
                                string entry = string.Empty;
                                try { entry = pw.Id.Entry ?? string.Empty; } catch { continue; }
                                if (!entry.Contains("EXTRA_TURN", StringComparison.Ordinal)) continue;
                                try { pw.SetAmount(0); } catch { /* 忽略 */ }
                                _ = MegaCrit.Sts2.Core.Commands.PowerCmd.Remove(pw);
                                Logger.Log($"[CharBoss] 额外回合：移除他身上的「额外回合」层（{entry}）");
                            }
                        }
                        catch (Exception e) { Logger.Log("[CharBoss] 移除额外回合层失败: " + e.Message); }

                        // 用户 2026-11-14：「第 14 回合额外回合的第一张牌塔没有被打出两次」——
                        // 回响形态的「本回合前 N 张重打」计数在影子玩家身上读不到/清不掉（`Data` 是 private 嵌套类），
                        // 所以不靠它：额外回合之后**剧本点名的那一张**（第 N+1 张）由我们自己再打一遍。
                        // ★ v0.2.1195：这里不再打「本机 bool 标记」，改由 `ScriptExtraTurnDoubleEntry()`
                        //   在出牌那一刻从剧本里读牌名（见上面重打那块），两端判据一致。
                        Logger.Log($"[CharBoss] 额外回合：重打判据 = 剧本第 {extraAfter + 2} 张" +
                                   $"（{ScriptExtraTurnDoubleEntry()}）；再补一份本回合能量");
#if STS2_111
                        try { Core.EchoFormTurnReset.ResetForNewTurn(this); } catch { /* 忽略 */ }
                        try { await Core.OrbPassiveTick.RunAsync(this, ctx); } catch (Exception e) { Logger.Log("[CharBoss] 额外回合结算球被动失败: " + e.Message); }
#endif
                        try { pcs.Energy += Math.Max(0, Def.EnergyForAct(ActIndex)); } catch { /* 忽略 */ }
                        ScriptEnergySpent = 0;      // 额外回合的钱重新记账
                        ScriptEnergyPaid = 0;       // ★ v0.2.1729：跟着一起清（见 LeftoverEnergyLastTurn）
                        try { CharacterBosses.UI.BossHandUi.RefreshForce(this); } catch { /* 忽略 */ }
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 额外回合失败: " + e.Message); }
                try { await RunChoiceFollowUpsAsync(ctx, pcs, play.Card); }
                catch (Exception e) { Logger.Log("[CharBoss] 抉择补打失败: " + e.Message); }
                lastMs = swAll.ElapsedMilliseconds;      // ← 之前一直没赋值（日志里「最后一张牌后」永远等于总时长）

                // 小刀流：**生成刀的那张牌打出之后**，刀才进手牌 → 这时把它们摆到最前面
                //（亮起、每把刀下面各自的攻势）并立刻打掉 —— 塔 1 就是这个观感。
                if (play.GeneratedShivs > 0)
                {
                    var shivPlays = SilentBlades.FrontloadRealShivs(this, planTime: false);
                    CharacterBosses.UI.BossHandUi.Refresh(this);
                    foreach (var shivPlay in shivPlays)
                    {
                        if (Creature.IsDead) break;
                        if (!pcs.Hand.Cards.Any(c => ReferenceEquals(c, shivPlay.Card))) continue;
                        await PlayOne(ctx, pcs, shivPlay);
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log($"[CharBoss] play {play.Card.Id.Entry} FAILED: {e}");
            }
        }

        // 「有的时候有费不出牌」（用户 2026-10-23）：
        // 计划是**回合开始前**按当时的能量算的，而她在出牌过程中可能又拿到能量
        //（自动化：每抽 10 张 +1 —— 灵魂绑定让计数飞涨；鬼火 +1 等）。
        // 那些当时因「费不够」被跳过的牌（用户写「有费就打」的正是这种）不会自动补上，
        // 于是回合结束时手里还留着、能量也还剩。这里按剧本顺序**重算一次并补打**：
        // 已经打出去的牌不在手上了，所以重算出来的就是「还没打且现在打得起的」那些。
        //
        // ⚠ **只给灵魂骨用**（身上有「灵魂绑定」）。别的 Boss 的剧本是照着「没费就打不出来」写的
        // （储君第三幕的防御、根除骨第 3 回合的洁净+、能力机的打击…），对它们补打等于改设计。
        // ★ v0.2.338（用户 2026-11-03）：「让其它 3 层 boss 在第三回合加一个判定：没费的牌有费就打」
        //   ⇒ **所有第三幕 Boss 的第 3 回合**也走这条补打（其余回合仍只有灵魂骨）。
        try
        {
            bool act3Turn3 = ActIndex == 2 && TurnNumber == 3;
            bool honorLeftoverReplay = Creature?.GetPower<Powers.BossSoulBoundPower>() != null || act3Turn3
#if STS2_111
                // ★ 观者：进神格会多 3 点能量 ⇒ 本回合里也要按剧本把「有费就打」的牌补上
                || Creature?.GetPower<Powers.BossDevotionPower>() != null
#endif
                ;
            var scriptedTurn = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            if (honorLeftoverReplay && scriptedTurn != null && !Creature.IsDead
                && pcs.Hand.Cards.Count > 0 && pcs.Energy > 0)
            {
                // ★ v0.2.532：把「本回合已经花掉的能量」扣掉再重算 —— `CardCmd.AutoPlay` 不扣费，
                //   而已经打出去的牌又「不在手牌」⇒ 不扣的话它们的费用等于被退还，
                //   第一回合就会凭空多打出「切断」+「防御」（玩家 2026-11-09 报的就是这个）。
                var extra = Core.BossScriptPlanner.Plan(this, pcs, scriptedTurn, TurnNumber, ScriptEnergySpent, ScriptEnergyPaid);
                if (extra.Count > 0)
                {
                    Logger.Log($"[CharBoss] 回合中又拿到资源 → 按剧本补打" +
                               $"{(act3Turn3 ? "（三层第 3 回合：没费的牌有费就打）" : string.Empty)}： " +
                               $"[{string.Join(",", extra.ConvertAll(x => x.Card.Id.Entry))}]" +
                               $"（当前能量 {pcs.Energy} − 记账未实扣 {Math.Max(0, ScriptEnergySpent - ScriptEnergyPaid)} = " +
                               $"{Math.Max(0, pcs.Energy - Math.Max(0, ScriptEnergySpent - ScriptEnergyPaid))}）");
                    // ★ 2026-11-15（用户：「观者进入神格后意图预览仍然没有重算」）：补打的这几张必须**并进 Plan**，
                    //   否则 `RefreshPlannedIntents` 只是拿旧 Plan 重算一遍，意图里还是原来那几张。
                    try { foreach (var planned in extra) if (!Plan.Contains(planned)) Plan.Add(planned); }
                    catch { /* 纯显示 */ }
                    foreach (var extraPlay in extra)
                    {
                        if (Creature.IsDead) break;
                        if (!pcs.Hand.Cards.Any(c => ReferenceEquals(c, extraPlay.Card))) continue;
                        await PlayOne(ctx, pcs, extraPlay);
                    }
                // ★ 2026-11-15（用户：「进神格确实能让她打出额外的牌，但意图没有刷新她要打额外的牌」）：
                //   补打之后必须重排意图并重画手牌栏，否则玩家看到的还是「只打原来那几张」。
                try { RefreshPlannedIntents(); } catch { /* 下一帧兜底 */ }
                try { CharacterBosses.UI.BossHandUi.RefreshForce(this); } catch { /* 纯显示 */ }
                    CharacterBosses.UI.BossHandUi.RefreshForce(this);
                }
                }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 补打（余费）失败: " + e.Message);
        }

        // 保险：手牌里还剩的小刀（例如袖里乾坤在别处塞的），有多少打多少
        try
        {
            var leftovers = SilentBlades.FrontloadRealShivs(this, planTime: false);
            foreach (var shivPlay in leftovers)
            {
                if (Creature.IsDead) break;
                if (!pcs.Hand.Cards.Any(c => ReferenceEquals(c, shivPlay.Card))) continue;
                await PlayOne(ctx, pcs, shivPlay);
            }
            if (leftovers.Count > 0) Logger.Log($"[CharBoss] 补充打出 {leftovers.Count} 张小刀");
            CharacterBosses.UI.BossHandUi.Refresh(this);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 额外小刀结算失败: " + e.Message);
        }

        // 第一回合出完牌后说一句话（用户设计：能力机＝低语耳环那句「这样才对」）。
        // 原版低语耳环就是 `TalkCmd.Play(new LocString("relics", "WHISPERING_EARRING.approval"),
        // Owner.Creature, VfxColor.Purple)` —— 文本本身带 [red][shake] 样式，气泡颜色是紫色。
        SayFirstTurnLine();

        // 「惊逃」（STAMPEDE，二层「杂耍战」）：回合结束时随机打出手牌里的攻击牌（不花能量）。
        // 原版这条钩子只派发给 CombatState.Players 里的真人，影子玩家收不到 ⇒ 手动调它自己的实现。
        // 必须在**丢掉手牌之前**、也在「杂耍复制牌」（带虚无+消耗）还在手里的时候跑。
        try { await Core.StampedePlays.RunAtTurnEnd(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 惊逃（回合结束）失败: " + e.Message); }

        // 「所向无敌」（I_AM_INVINCIBLE）：用户设计 —— 他回合结束时这张牌正好躺在摸牌堆顶 → 免费打出。
        // 原版这张牌自己就实现了这件事：IAmInvincible.AfterAutoPostPlayPhaseEntered 里判断
        // 「自己是不是摸牌堆顶」→ 是就 CardPileCmd.AutoPlayFromDrawPile 免费打出。
        // 但那条钩子只对真 Player 触发，影子玩家没注册成监听者 ⇒ 收不到（和天赋君权同一类问题）。
        // 所以在剧本标了 FreePlayTopEntry 的回合：把那张真牌挪到堆顶，再直接调它自己的那条钩子。
        try
        {
            var turnScript = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            string? freeEntry = turnScript?.FreePlayTopEntry;
            if (!string.IsNullOrEmpty(freeEntry))
            {
                var freeCard = BossScriptRunner.MoveCardToDrawTop(pcs, freeEntry!);
                if (freeCard == null)
                {
                    Logger.Log($"[CharBoss] {freeEntry}：牌堆里没找到这张牌，跳过回合结束免费打出");
                }
                else
                {
                    int energyBefore = pcs.Energy, starsBefore = pcs.Stars;
                    await freeCard.AfterAutoPostPlayPhaseEntered(ctx, Shadow!);
                    Logger.Log($"[CharBoss] 回合结束免费打出 {freeEntry}（摸牌堆顶）：" +
                               $"能量 {energyBefore}→{pcs.Energy}，辉星 {starsBefore}→{pcs.Stars}");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合结束免费打出失败: " + DescribePlayFailure(e));
        }

        // 「彼岸咆哮」（HOWL_FROM_BEYOND）：用户设计（三层「巨石战」）——
        // 「在你的回合结束时，如果这张牌在你的消耗牌堆中，则将其打出」。
        // 那条实现写在 HowlFromBeyond.AfterAutoPostPlayPhaseEntered 里，只对真人玩家派发 ⇒ 手动调。
        try
        {
            var turnScript2 = Def.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            string? exhaustEntry = turnScript2?.FreePlayExhaustEntry;
            if (!string.IsNullOrEmpty(exhaustEntry))
            {
                var exhaustCard = BossScriptRunner.FindInExhaust(pcs, exhaustEntry!);
                if (exhaustCard == null)
                {
                    Logger.Log($"[CharBoss] {exhaustEntry}：消耗牌堆里没找到，跳过回合结束自动打出");
                }
                else
                {
                    await exhaustCard.AfterAutoPostPlayPhaseEntered(ctx, Shadow!);
                    Logger.Log($"[CharBoss] 回合结束自动打出 {exhaustEntry}（来自消耗牌堆）");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合结束从消耗牌堆自动打出失败: " + DescribePlayFailure(e));
        }
        // 球的被动结算在**Boss 自己的回合结束**（原版时机），而不是玩家回合结束时
        Logger.Log($"[CharBoss] 出牌阶段结束: 共 {swAll.ElapsedMilliseconds}ms（最后一张牌后 {swAll.ElapsedMilliseconds - lastMs}ms）" +
                   $"（此段含：补打/回合结束免费打出/消耗堆自动打出）");
        var swEnd = System.Diagnostics.Stopwatch.StartNew();
        await CharacterBosses.UI.BossOrbDisplay.ResolveTurnEnd(this, ctx);
        long orbMs = swEnd.ElapsedMilliseconds;
        Logger.Log($"[CharBoss] 回合结束耗时: 球结算 {orbMs}ms");

        // 她**遗物**的「回合结束」钩子（奥利哈钢：回合结束没有格挡 → +6 格挡）。
        // 影子玩家的遗物收不到原版派发（只派发给 CombatState.Players 的遗物）⇒ 这里手动跑一次。
        // 只有 BossDefinition.FireBossRelicHooks = true 的 Boss（目前是愤怒战）才生效。
        var swRelic = System.Diagnostics.Stopwatch.StartNew();
        try { await CharacterBosses.Patches.BossRelicHookBridge.FireSideTurnEnd(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 回合结束遗物钩子失败: " + e.Message); }

        // ★★★ v0.2.1748（用户 2026-12-30：「欧米伽观在左边时，如水给她格挡的时机过晚了」）：
        //   斗蛐蛐里**左边（先手）**的 Boss，她自己那些「回合结束」钩子（`BeforeSideTurnEnd` /
        //   `AfterSideTurnEnd`：如水、奥利哈钢、炸弹……）原版要等到**整轮末尾**（对面也动完）才派发
        //   ⇒ 一律晚一拍。这里在**她出手结束时**（对面还没动手 = 正常玩家的回合结束时点）先结一次，
        //   晚的那次派发由 `CricketLeftBossTurnEndPatch` 把她滤掉（不重复触发）。
        //   正常对局 / 斗兽场 / 右边（后手）在这条里是空操作。
        try { await CharacterBosses.Patches.CricketLeftBossTurnEndPatch.FireEarlyAsync(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 斗蛐蛐回合结束提前结失败: " + e.Message); }

        // 「斗篷扣」（CloakClasp，二层「蛇眼猎」的遗物）：回合结束时「每张手牌 → N 点格挡」。
        // 原版挂在 `BeforeSideTurnEnd`，影子玩家收不到那条广播 ⇒ 这里照卡面补一次。
        // ⚠ 必须在**丢掉手牌之前**（`BossPiles.DiscardHand` 在后面），否则手里已经没牌了。
        try { await Core.CloakClaspPlays.RunAtTurnEnd(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 斗篷扣结算失败: " + e.Message); }
        // ★ v0.2.314（用户 2026-11-02：「第二回合打击因为虚无在他回合结束时消耗然后因为无惧疼痛起甲
        //   是和奥利哈钢的起甲时机相同的，所以那一回合他应该会获得 6+3 或 4 点格挡」）：
        //   **must 放在奥利哈钢之后** —— 奥利哈钢的条件是「回合结束时**没有**格挡」，
        //   若先把「虚无消耗 → 无惧疼痛」给的这 3 点算上，奥利哈钢那 6 点就永远拿不到了。
        //   （第三回合那张是被「惊逃」**打出**时消耗的，发生在她出牌阶段 ⇒ 天然早于奥利哈钢，
        //    所以那一回合仍是「只有无惧疼痛的 3/4 点」，维持现状。）
        try { await Core.EtherealHandExhaust.RunAtTurnEnd(this, ctx); }
        catch (Exception e) { Logger.Log("[CharBoss] 虚无消耗（回合结束）失败: " + e.Message); }

        // 诅咒「羞耻」这类「回合结束时若在手牌」的效果：原版由 CombatManager 对
        // CombatState.Players 的手牌派发 `OnTurnEndInHand`，影子玩家不在里面 ⇒ 永远不触发（用户实测）。
        // 必须放在丢手牌之前结算。
        var swCurse = System.Diagnostics.Stopwatch.StartNew();
        await RunCurseTurnEndHooks(ctx, pcs);
        long relicMs = swRelic.ElapsedMilliseconds, curseMs = swCurse.ElapsedMilliseconds;

        Plan.Clear();
        PlanReady = false;
        MarkStage($"出牌阶段结束(第{TurnNumber}回合)");   // v0.2.872 诊断标记
        var swDiscard = System.Diagnostics.Stopwatch.StartNew();
        // ★ 2026-12-03（华丽猎）：她回合结束时**认「保留」**（否则华丽收场会被一起丢进弃牌堆 ——
        //   用户实测「华丽收场怎么被扔进弃牌堆了」）。其它 Boss 仍走原来的全清。
        if (GrandFinaleSilentBrain.Matches(this))
        {
            BossPiles.DiscardHandKeepingRetain(pcs, out int keptAtEnd, this);
            if (keptAtEnd > 0)
                Logger.Log($"[CharBoss] 华丽猎：回合结束时留下 {keptAtEnd} 张「保留」的牌（华丽收场）没弃");
        }
        else
        {
            BossPiles.DiscardHand(pcs);
        }

        // 用户 2026-10-29：「炸弹/冰雹风暴的结算在最后一个 Boss 出完牌后又隔了快 2 秒」
        // ⇒ 这一行把**我们这边**回合收尾的每一段耗时都摊开；日志里「炸弹巡检」那行的时间戳
        //    与本行对比，就能看出那 2 秒到底花在我们这里、还是花在原版（我们返回之后）。
        Logger.Log($"[CharBoss] 回合收尾耗时: 球 {orbMs}ms / 遗物 {relicMs}ms / 诅咒 {curseMs}ms / " +
                   $"弃手牌 {swDiscard.ElapsedMilliseconds}ms（我们这边总计 {swAll.ElapsedMilliseconds}ms）");

        // 记一个时间戳：原版派发「敌方回合结束」（炸弹/冰雹风暴等）时会打出与这里的差值，
        // 用来分辨那 2 秒的延迟是在我们这边还是在原版（见 SideTurnEndTimingPatch）。
        // ★★★ v0.2.1325（用户 2026-12-16：「第二回合他出牌就切第三回合的音乐了，**原本应该玩家第三回合再切**」）：
        //   「随回合切段」的曲目在这里再发一次 —— 她这一手的牌**已经全部结算完**，
        //   而玩家的下一回合**还没开始**。
        // ★★★★ v0.2.1326（用户打完原版墨影幻灵：「第一回合（墨点）似乎用的是 1 准备的音乐（很轻）」）：
        //   原版循环是 **1 → 2 → 3 → 1** 四个写点，其中 **1 写两次**（`InkBlotMove` 墨点写 1、
        //   `PrepareMove` 准备写 1）；这里对着循环内的第 **1 / 2 / 4** 回合发 1 / 2 / 1，
        //   第 3 回合的 3 由**彗星命中那一刻**发（`Patches/VantomCometAccentPatch` ⇒ `BossBgm.OnCometLanded`），
        //   只有「这一回合彗星一点伤害都没打出去」时这里才补一次 3。
        //   ⇒ 写点的顺序与时刻逐格等于原版（3 从「招式第一行」改到「命中那一刻」，v0.2.1329 用户口径）。
        try { Core.BossBgm.OnBossTurnEnd(TurnNumber); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 分段（她回合收尾）失败: " + e.Message); }
        CharacterBosses.Patches.SideTurnEndTimingPatch.MarkOwnTurnEnded();
        LastCompletedTurn = TurnNumber;                   // v0.2.1124：这一回合已经跑完了（同回合重复派发会被挡掉）
        InterruptRequested = false;                       // v0.2.1127：打断是一次性的，不串到下一回合
        MarkStage($"回合收尾完成(第{TurnNumber}回合)");   // v0.2.872 诊断标记
    }

    /// <summary>
    /// 自动打出 / 免费打出失败时的日志文本（**带归因**）。
    ///
    /// ★ v0.2.465（2026-11-07 玩家上报的那条）：
    /// `KeyNotFoundException: The given key 'MegaCrit.Sts2.Core.Entities.Players.Player' was not present
    ///  in the dictionary. at YuYuYu.Scripts.Singletons.CardsSeenSingleton.AfterCardPlayed(...)`
    /// —— 这是**别的模组**在「一张牌被打出之后」的钩子里拿 Player 去查它自己维护的字典，
    /// 而我们的 Boss 用的是**影子 Player**（不在 `RunState.Players` 里）⇒ 字典里没这个键。
    /// 它炸在我们 `AfterAutoPostPlayPhaseEntered` 返回之后 ⇒ **这张牌本身已经结算完了**，
    /// 坏的只是那个模组自己的统计。所以这里把栈里第一个「既不是我们、也不是原版」的帧当成抛出方。
    /// </summary>
    private static string DescribePlayFailure(Exception e)
    {
        try
        {
            string text = e.GetType().Name + ": " + e.Message;
            string stack = e.StackTrace ?? "";

            string? foreign = null;
            foreach (string raw in stack.Split('\n'))
            {
                string line = raw.Trim();
                int at = line.IndexOf("at ", StringComparison.Ordinal);
                if (at < 0) continue;
                string rest = line.Substring(at + 3).Trim();
                int dot = rest.IndexOf('.');
                if (dot <= 0) continue;
                string root = rest.Substring(0, dot);
                if (root == "CharacterBosses" || root == "MegaCrit" || root == "System" ||
                    root == "HarmonyLib" || root == "Godot" || root == "Microsoft") continue;
                foreign = rest;
                break;
            }

            if (foreign != null)
            {
                return text + " ⇒ 由**第三方模组**抛出（" + foreign + "）：它拿影子玩家去查自己的字典/表，" +
                       "而影子玩家不在原版 Players 列表里。这张牌/这次自动打出的**本体效果已结算完毕**，" +
                       "炸掉的只是那个模组自己的统计，可以忽略。";
            }

            string frames = "";
            string[] lines = stack.Split('\n');
            for (int i = 0; i < lines.Length && i < 3; i++)
            {
                string t = lines[i].Trim();
                if (t.Length > 0) frames += " | " + t;
            }
            return text + frames;
        }
        catch { return e.GetType().Name + ": " + e.Message; }
    }

    /// <summary>
    /// 回合结束时**手牌里**的诅咒/状态效果（原版钩子：<c>CardModel.OnTurnEndInHand</c>）。
    ///
    /// 为什么要自己跑：原版 `CombatManager.DoTurnEnd` 是遍历 **`CombatState.Players` 的手牌**、
    /// 只对 `HasTurnEndInHandEffect == true` 的牌派发 `OnTurnEndInHandWrapper` 的；
    /// 影子 Player 不在那个列表里 ⇒ 她手牌里的这类牌**一个都不会触发**
    /// （用户 2026-10-23 实测：羞耻不给脆弱）。
    ///
    /// 所以这里按**同一套判定**（`HasTurnEndInHandEffect`）对手牌逐张调它们**自己的**实现
    /// `OnTurnEndInHandWrapper` —— 用户要求「先提前把所有类似诅咒都做一下」，
    /// 目前原版这一族有：羞耻 <c>Shame</c>（+1 脆弱）、厄运 <c>BadLuck</c>、召唤 <c>Beckon</c>、
    /// 灼烧 <c>Burn</c>、债务 <c>Debt</c>、腐朽 <c>Decay</c>、怀疑 <c>Doubt</c>、感染 <c>Infection</c>；
    /// 以后原版再加新的一种也**自动生效**，不需要改这里。
    ///
    /// 必须在**丢掉手牌之前**调用（她回合结束时的 `BossPiles.DiscardHand`）。
    /// </summary>
    private async Task RunCurseTurnEndHooks(PlayerChoiceContext ctx, PlayerCombatState pcs)
    {
        try
        {
            if (Creature == null) return;

            // ★ v0.2.465（2026-11-07 玩家上报：「回合结束手牌效果失败: Collection was modified;
            //   enumeration operation may not execute.」）：这些诅咒/状态牌的 `OnTurnEndInHandWrapper`
            //   **会真的改动手牌**（摧毁自己、塞新牌、转化自己…），所以不能直接 foreach 活的手牌集合。
            //   先拍一份快照再遍历；每张牌结算前再确认它「还在手牌里」，避免对已经被吃掉/变形的牌重复结算。
            var snapshot = new List<MegaCrit.Sts2.Core.Models.CardModel>();
            try
            {
                foreach (var c in pcs.Hand.Cards) if (c != null) snapshot.Add(c);
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 回合结束手牌效果：读手牌失败（跳过）: " + e.Message);
                return;
            }

            foreach (var card in snapshot)
            {
                bool stillInHand;
                try { stillInHand = pcs.Hand.Cards.Contains(card); } catch { stillInHand = false; }
                if (!stillInHand) continue;

                bool has;
                string entry;
                try
                {
                    has = card.HasTurnEndInHandEffect;
                    entry = card.Id.Entry;
                }
                catch { continue; }
                if (!has) continue;

                try
                {
                    await card.OnTurnEndInHandWrapper(ctx);
                    Logger.Log($"[CharBoss] 回合结束手牌效果：{entry} 已对 {Id.Entry} 结算" +
                               "（原版 OnTurnEndInHand 只对 CombatState.Players 的手牌派发）");
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 回合结束手牌效果 {entry} 结算失败: {e.Message}");
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合结束手牌效果失败: " + e.Message);
        }
    }

    /// <summary>
    /// 「恶魔护盾」要给谁：**同一侧的友方 Boss**里，挑「格挡最少」的那一位。
    ///
    /// 用户 2026-10-27 的口径：
    ///   · 只给**已经行动过**的友方 —— 否则他这回合结束就会把格挡清掉，等于白给；
    ///   · 储君（`RegentBoss`）在她之后行动，所以**除非队友只剩储君**，否则不给储君；
    ///   · 友方全倒了 ⇒ 返回 null（调用方会跳过这张牌）。
    /// 实现取「同一侧、活着的其它 CharBossMonster」，按上面两条排序后取格挡最少的。
    /// </summary>
    /// <summary>快照「所有真人玩家 → 当前生命」（给「原始力量」判定未被格挡伤害用）。</summary>
    private System.Collections.Generic.Dictionary<MegaCrit.Sts2.Core.Entities.Creatures.Creature, int> SnapshotRealPlayerHp()
    {
        var map = new System.Collections.Generic.Dictionary<MegaCrit.Sts2.Core.Entities.Creatures.Creature, int>();
        try
        {
            foreach (var p in Core.BossLockOn.RealPlayers(CombatState))
            {
                var c = p?.Creature;
                if (c == null) continue;
                map[c] = c.CurrentHp;
            }
        }
        catch { /* 忽略 */ }
        return map;
    }

    private MegaCrit.Sts2.Core.Entities.Creatures.Creature? ChooseDemonicShieldTarget()
    {
        try
        {
            var combat = CombatState;
            var me = Creature;
            if (combat == null || me == null) return null;

            var others = new List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
            foreach (var list in new[] { combat.Enemies, combat.Allies })
            {
                if (list == null) continue;
                foreach (var c in list)
                {
                    if (c == null || ReferenceEquals(c, me) || !c.IsAlive) continue;
                    if (c.Monster is not CharBossMonster) continue;      // 只认友方 Boss
                    try { if (c.Side != me.Side) continue; } catch { continue; }
                    if (!others.Contains(c)) others.Add(c);
                }
            }
            if (others.Count == 0) return null;

            // ① 先把储君排到最后（除非只剩他）
            var nonRegent = new List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
            foreach (var c in others)
            {
                try { if (c.Monster is RegentBoss) continue; } catch { /* 忽略 */ }
                nonRegent.Add(c);
            }
            var pool = nonRegent.Count > 0 ? nonRegent : others;

            // ② 取格挡最少的那位（同格挡时按 NetId，保证两端一致）
            MegaCrit.Sts2.Core.Entities.Creatures.Creature? best = null;
            foreach (var c in pool)
            {
                if (best == null) { best = c; continue; }
                int a = 0, b = 0;
                try { a = c.Block; } catch { a = 0; }
                try { b = best.Block; } catch { b = 0; }
                if (a < b) best = c;
                else if (a == b)
                {
                    try { if (c.Player != null && best.Player != null && c.Player.NetId < best.Player.NetId) best = c; }
                    catch { /* 忽略 */ }
                }
            }
            return best;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 恶魔护盾选友方失败: " + e.Message);
            return null;
        }
    }
    /// <summary>
    /// 打出一张计划里的牌（主循环与小刀子循环共用）。
    /// </summary>
    /// <summary>
    /// **本回合她已经「花掉」多少能量**（`PlayOne` 每打一张就按 `play.Cost` 累加，`PrepareTurn` 清零）。
    ///
    /// ★ v0.2.532（玩家 2026-11-09：「灵魂骨第一回合会打切断，可她那会儿还没打出自动化、费用不够」）：
    ///   `CardCmd.AutoPlay` 不走原版的扣费流程 ⇒ 打完牌之后 `pcs.Energy` 仍然是本回合的总能量。
    ///   而「回合中又拿到资源 → 按剧本补打」会在回合中途重跑一次剧本规划，
    ///   那些**已经打出去**的牌因为「不在手牌」被跳过、费用也就没被扣 ⇒ 等于把预算退回来，
    ///   于是后面的牌凭空变得「费够」。这个计数器就是用来把那笔预算补扣回去的。
    /// </summary>
    internal int ScriptEnergySpent;

    /// <summary>
    /// **本回合她的牌真的从 `pcs.Energy` 扣掉了多少**（v0.2.1729）。
    ///
    /// `PlayOne` 末尾那句 `pcs.LoseEnergy(spendEnergy)` 才是真扣，而有些牌在结算时
    /// 「已经不在手牌 / play 堆」（实测：飞溅、吸引仇恨）⇒ 那一笔不扣。
    /// 冰淇淋（`IceCream`）的存费 = 上回合结束时 `pcs.Energy` 里还剩下的那几点，
    /// 所以「上回合剩多少」只能减掉**没真扣**的部分（`ScriptEnergySpent − 本字段`）。
    /// </summary>
    internal int ScriptEnergyPaid;

    /// <summary>
    /// **本回合 `PrepareTurn` 写进 `pcs.Energy` 的那份预算**（v0.2.1785）。
    ///
    /// 用来算「她这一回合中途额外拿到的能量」= `pcs.Energy − 本字段`。
    /// 起因（用户 2026-12-31：「第 13 回合天际钻头预览 2 段、实际 1 段」）：`BladesGrowth.RecomputeAll`
    /// 在**玩家回合**（`planTime`）里把 X 费牌的段数算成 `max(计划成本, 当前真实能量)`，
    /// 而此时的 `pcs.Energy` 是**整回合预算**（还没减去排在它前面那几张牌的费用）
    /// ⇒ 第 13 回合预算 2、崇拜要花 1、钻头实际只剩 1（1 段），预览却按 2 算成 2 段。
    /// 现在规划期改成 `计划成本 + max(0, 真实能量 − 预算)`：中间真的多到账的能量照样算得进来，
    /// 但「本该由前面那些牌花掉的」不再被当成钻头的 X。
    /// </summary>
    internal int TurnStartEnergyBudget;

    /// <summary>
    /// **把「翻侧计数」的减号交给 <paramref name="playTask"/> 的完成时刻**（v0.2.1190）。
    ///
    /// 起因：`PlayOne` 里那 5 秒兜底 `Task.WhenAny(playTask, Task.Delay(5000))` 用的是**墙钟** ——
    /// 它以前直接决定了 `BossActingDepth / PlayerSideBossDepth / MultiTargetCardDepth` 什么时候归零。
    /// 两端帧时序不同 ⇒ 同一张牌在两端「翻侧窗口」的边界落在不同时刻 ⇒ 那一段里任何一次
    /// `HittableEnemies` 读取就不一样 ⇒ 原版 `Rng.CombatTargets` 的消耗次数不同（两端 dump 里
    /// 唯一那行差异就是这么来的）。现在超时只表示「不再等这张牌」，减计数改成跟着**牌自己的完成**走。
    ///
    /// 续延不再用 `ContinueWith(…, TaskScheduler.Default)` —— 那个续延跑在**线程池**上，
    /// 改静态计数的时刻与游戏自己的 await 链无关（v0.2.1190 在
    /// `Patches/AutoPlayFromDrawPileSideHoldPatch` 里踩过同一个坑，那边已经换成 await 包装，
    /// 这里同步照做，v0.2.1192）。现在 `await` 之后在 `finally` 里减：顺序由 await 链本身决定。
    ///
    /// 万一 `playTask` 永远不完成，`PlayOne` 下次开头的「深度 &gt; 4 就归零」兜底会收干净。
    /// </summary>
    private static void HandOffDepthRelease(Task? playTask, bool playerSideBoss, bool multiTargetCard)
    {
        try
        {
            if (playTask == null)
            {
                ReleaseSideDepth(playerSideBoss, multiTargetCard);
                return;
            }
            _ = AwaitThenReleaseAsync(playTask, playerSideBoss, multiTargetCard);
            Logger.Log("[CharBoss] 不再等这张牌 ⇒ 翻侧计数改为跟随这张牌的完成时刻（墙钟不决定状态）");
        }
        catch
        {
            ReleaseSideDepth(playerSideBoss, multiTargetCard);
        }
    }

    /// <summary>
    /// 等这张牌**真的**结算完再把三个翻侧计数减回去（异常也成对，绝不吞掉状态）。
    ///
    /// ⚠ v0.2.1192：以前这里是 `ContinueWith(…, TaskScheduler.Default)`，续延落在**线程池**上
    /// ⇒ 减计数的时刻与游戏 await 链无关，而且是在非主线程上改静态 int（非原子、与主线程的 `++` 竞速）。
    /// 换成本方法后：续延注册在 `await` 之前，顺序由 await 链决定；`finally` 保证成对。
    /// </summary>
    private static async Task AwaitThenReleaseAsync(Task playTask, bool playerSideBoss, bool multiTargetCard)
    {
        try
        {
            await playTask.ConfigureAwait(true);
        }
        catch
        {
            /* 这张牌自己失败了：计数照样要收（吞掉即可 —— 调用方已经不再等它） */
        }
        finally
        {
            ReleaseSideDepth(playerSideBoss, multiTargetCard);
        }
    }

    /// <summary>成对地把 `PlayOne` 抬起来的那三个翻侧计数减回去（全部带下界保护，幂等）。</summary>
    private static void ReleaseSideDepth(bool playerSideBoss, bool multiTargetCard)
    {
        try
        {
            if (Patches.HittableEnemiesSidePatch.BossActingDepth > 0)
                Patches.HittableEnemiesSidePatch.BossActingDepth--;
            if (playerSideBoss && Patches.HittableEnemiesSidePatch.PlayerSideBossDepth > 0)
                Patches.HittableEnemiesSidePatch.PlayerSideBossDepth--;
            if (multiTargetCard && Patches.HittableEnemiesSidePatch.MultiTargetCardDepth > 0)
                Patches.HittableEnemiesSidePatch.MultiTargetCardDepth--;
        }
        catch { /* 纯记账 */ }
    }

    /// <summary>轮询间隔：只是**采样频率**，绝不参与任何战斗状态判断（v0.2.1195）。</summary>
    private const int PlayWaitPollMs = 100;

    /// <summary>「这张牌自己已经收尾了」这个放弃理由的字面量（<see cref="PlayWaitGiveUpReason"/> 返回它时要去抖）。</summary>
    private const string PlayGiveUpSettled = "这张牌已结算完";

    /// <summary>「回合开始钩子等不到收尾」这一类日志的行数上限（v0.2.1196，每类 ≤8 行）。</summary>
    private static int _turnStartGiveUpLogs;

    /// <summary>「已经收尾」这个判据要连续命中多少次才真的放弃（见 `PlayOne` 里的去抖注释）。</summary>
    private const int PlayGiveUpSettledPolls = 30;

    /// <summary>
    /// **最后退路**的判据：`playTask` 一直不完成、又没有同步状态可判定时，
    /// 「战斗进度指纹连续这么多组（每组 10 次采样 ≈ 1 秒）一个字节都没变」才允许放弃。
    /// 45 秒是刻意选的**大**值：它只用来救「真的死掉了」的那张牌，绝不能因为「慢」就提前放弃。
    /// </summary>
    private const int PlayGiveUpStallSeconds = 45;

    /// <summary>最后退路的理由字面量（两端逐字可比）。</summary>
    private const string PlayGiveUpStall = "45 秒战斗进度一个字节都没变（这张牌不可能再结算）";

    /// <summary>
    /// **战斗进度指纹**（v0.2.1195）：只由**游戏状态**组成 —— 当前侧 / 玩家是否都已结束回合 /
    /// 我们自己的路标 / 场上每个生物的名字·HP·格挡 / 每只 Boss 的回合号与计划张数。
    ///
    /// 为什么要它：`WaitPlaySettledAsync` 的最后退路需要一个「这张牌是不是已经死了」的判据，
    /// 而**墙钟不能当判据**（一端到点、另一端没到点 ⇒ 两端走不同退路）。指纹里全是同步状态，
    /// 两端在同一游戏时刻算出来**逐字相同** ⇒ 只要它长时间不变，两端就会得出同一个结论：
    /// 「这张牌已经不可能再产出任何结算」—— 此时放弃**不会**造成并发交错（它什么都不会再做了）。
    ///
    /// ⚠ 纯判据：不 await、不改任何状态、不参与伤害/胜负计算。
    /// </summary>
    internal static string CombatProgressFingerprint()
    {
        var sb = new System.Text.StringBuilder(128);
        try
        {
            var mgr = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            var combat = mgr?.DebugOnlyGetState();
            if (combat == null) return "no-combat";

            sb.Append(combat.CurrentSide).Append('|').Append(StageMarker).Append('|');
            try { sb.Append(mgr!.AllPlayersReadyToEndTurn() ? '1' : '0'); } catch { sb.Append('?'); }
            sb.Append('|');
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                int hp = -1;
                decimal block = -1m;
                try { hp = c.CurrentHp; } catch { /* 忽略 */ }
                try { block = c.Block; } catch { /* 忽略 */ }
                sb.Append(c.Name ?? "?").Append(':').Append(hp).Append('+').Append(block).Append(' ');
                if (c.Monster is CharBossMonster cb)
                {
                    try
                    {
                        sb.Append("t").Append(cb.TurnNumber)
                          .Append("p").Append(cb.Plan?.Count ?? 0).Append(' ');
                    }
                    catch { /* 忽略 */ }
                }
            }
        }
        catch { sb.Append("err"); }
        return sb.ToString();
    }

    /// <summary>
    /// **等一张牌真的结算完**，返回放弃的理由（空串 = 等到了）。纯状态判据，墙钟不参与
    /// （判据见 <see cref="PlayWaitGiveUpReason"/>）。
    ///
    /// v0.2.1195：`PlayOne`（原来的 5 秒）与 `Core.HellraiserPlays`（原来的 8 秒）共用这一套 ——
    /// 两个墙钟是同一个病：一端到点、另一端没到点 ⇒ 下一张牌提前开始 ⇒ 两张牌并发交错。
    /// </summary>
    internal static async Task<string> WaitPlaySettledAsync(CharBossMonster boss, Task task, MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            if (task == null) return "没有可等的任务";
            int sawFinished = 0;
            int pollsSinceFp = 0;
            int noProgressGroups = 0;
            string fp0 = boss == null ? string.Empty : CombatProgressFingerprint();
            while (!task.IsCompleted)
            {
                string why = boss?.PlayWaitGiveUpReason(card) ?? string.Empty;
                if (why.Length > 0)
                {
                    // 「已经收尾」这条要**连续**看到足够多次才算数：回响形态这类「一张牌打两遍」的牌，
                    // 两遍之间 `AfterCardPlayed` 已经派发过、第二遍的 `BeforeCardPlayed` 还没进来
                    // ⇒ 单次采样会把它误判成「打完了」，于是下一张牌和第二遍并发（正是要修的东西）。
                    // 3 秒的连续窗口（30 × 100ms）远大于那两遍之间的间隔；真正卡死的牌是**永远**
                    // 停在这个状态，多等这 3 秒不影响任何结论。
                    if (why == PlayGiveUpSettled)
                    {
                        if (++sawFinished >= PlayGiveUpSettledPolls) return why;
                    }
                    else return why;
                }
                else sawFinished = 0;

                // ★ 最后退路（v0.2.1195）：`playTask` 一直不完成、`PlayWaitGiveUpReason` 又给不出
                //   「同步状态」判据时，用**战斗进度指纹**兜底。判据是「连续 45 组（≈45 秒）采样
                //   战斗状态一个字节都没变」，而这份指纹**两端算出来逐字相同** ⇒ 两端会走**同一条**退路
                //   （不会出现「一端放弃、另一端还在等」）。而且既然 45 秒里什么都没发生，说明这张牌
                //   已经不可能再产出任何结算，此时放弃**不会**让两张牌并发交错。
                if (++pollsSinceFp >= 10)
                {
                    pollsSinceFp = 0;
                    string fp = CombatProgressFingerprint();
                    if (string.Equals(fp, fp0, StringComparison.Ordinal))
                    {
                        if (++noProgressGroups >= PlayGiveUpStallSeconds) return PlayGiveUpStall;
                    }
                    else { fp0 = fp; noProgressGroups = 0; }   // 有推进 ⇒ 重新计时
                }
                await Task.Delay(PlayWaitPollMs);      // 只是采样间隔，不参与任何战斗状态判断
            }
            return string.Empty;
        }
        catch { return string.Empty; }
    }
    ///
    /// <summary>
    /// **「不再等这张牌」的判据** —— 全部是**同步状态**，墙钟一个都不许参进来（v0.2.1195）。
    ///
    /// 为什么必须全部是同步状态：以前这里是 `Task.WhenAny(playTask, Task.Delay(5000))`，
    /// 两端帧时序不同 ⇒ 一端「已经放弃、开始打下一张」，另一端「还在等这一张」
    /// ⇒ 两张牌并发交错 ⇒ **同一回合打出的牌数 / 段数两端不同**（本次要修的联机不同步）。
    ///
    /// 三个判据（任一成立才放弃，否则一直等）：
    ///   ① 她已经不在场上了（死亡 = 这名 Boss 的回合马上结束，再等也没有意义）；
    ///   ② 战斗已经结束（`CombatState` 没了）；
    ///   ③ 这张牌**自己已经收尾**（`Hook.AfterCardPlayed` 到过、且此刻不在结算中）
    ///      —— 这是**游戏事件**，两端在同一游戏时刻派发，所以两端判据同时成立。
    ///
    /// 三个都不成立时**一直等**；万一 playTask 永远不完成，退路见
    /// <see cref="WaitPlaySettledAsync"/> 尾部的「45 秒战斗进度指纹没变」（同样是同步判据）。
    ///
    /// 返回空串 = 继续等。
    /// </summary>
    private string PlayWaitGiveUpReason(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            if (Creature == null) return "她已不在场上";
            try
            {
                if (Creature.IsDead || !Creature.IsAlive) return "她已死亡";
            }
            catch { /* 读不到就按「没死」 */ }

            if (CombatState == null) return "战斗已结束";

            // ③ 这张牌自己的结算已经收尾（只剩动画/音效没回去）。两端都由同一个游戏事件决定。
            if (Patches.CardPlayWatchdog.HasSettled(card) && !Patches.CardPlayWatchdog.IsPending(card))
                return PlayGiveUpSettled;

            return string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// **目标解析不到时的确定性兜底链**（v0.2.1195）。
    ///
    /// 以前 `PlayOne` 里是 `if (target == null) return;` —— 而「解析不到」用到的全是**本机状态**
    /// （跟踪锁定表、玩家集合、竞技场判定），两端各算一遍就可能一端有、一端没有
    /// ⇒ 同一回合打出的牌数两端不同（本次要修的联机不同步）。
    ///
    /// 这里把兜底链钉死成**同一个顺序**，两端必然选出同一个目标：
    ///   ① 竞技场（`ArenaCompat.NoRealPlayers`）里：同场另一只怪物（`ArenaCompat.OpponentOf`）；
    ///   ② 跟踪锁定到的那名玩家（`BossLockOn.TargetFor`；必须活着、且不同阵营）；
    ///   ③ 场上第一个活着的真人玩家（按 **NetId 升序** —— 两端顺序完全一致）；
    ///   ④ 非竞技场也兜一次「同场另一只怪物」（斗蛐蛐那种全员同阵营的场合）；
    ///   ⑤ 这张牌本来就不需要对手（`WantsOpponent == false`）⇒ 目标就是她自己
    ///      （与规划期 `BossPlanner.ChooseTarget` 的结论一致）。
    /// 五级全空才返回 null（= 真的一个候选都没有，这时才允许跳过这张牌）。
    /// </summary>
    private Creature? DeterministicTargetFallback(MegaCrit.Sts2.Core.Models.CardModel? card, out string how)
    {
        how = string.Empty;
        try
        {
            var self = Creature;

            // ① 竞技场：同场另一只怪物优先（和 `BossPlanner.ChooseTarget` 的顺序一致）
            try
            {
                if (Core.ArenaCompat.NoRealPlayers)
                {
                    var arenaOpp = Core.ArenaCompat.OpponentOf(this);
                    if (arenaOpp != null && arenaOpp.IsAlive && !arenaOpp.IsDead)
                    {
                        how = "①竞技场对手（同场另一只怪物）";
                        return arenaOpp;
                    }
                }
            }
            catch { /* 忽略 */ }

            // ② 跟踪锁定
            try
            {
                var locked = Core.BossLockOn.TargetFor(this)?.Creature;
                if (locked != null && locked.IsAlive && !locked.IsDead
                    && (self == null || locked.Side != self.Side))
                {
                    how = "②跟踪锁定的玩家";
                    return locked;
                }
            }
            catch { /* 忽略 */ }

            // ③ 第一个活着的真人玩家（NetId 升序 ⇒ 两端顺序一致）
            try
            {
                var candidates = new List<Creature>();
                foreach (var p in Core.BossLockOn.RealPlayers(CombatState))
                {
                    var c = p?.Creature;
                    if (c == null) continue;
                    if (!c.IsAlive || c.IsDead) continue;
                    if (self != null && c.Side == self.Side) continue;
                    candidates.Add(c);
                }
                if (candidates.Count > 0)
                {
                    candidates.Sort((a, b) => NetIdOf(a).CompareTo(NetIdOf(b)));
                    how = candidates.Count == 1
                        ? "③唯一的真人玩家"
                        : "③第一个真人玩家（按 NetId 升序）";
                    return candidates[0];
                }
            }
            catch { /* 忽略 */ }

            // ④ 非竞技场也兜一次同场另一只怪物（斗蛐蛐：全员同阵营，玩家侧没有对手）
            try
            {
                var anyOpp = Core.ArenaCompat.OpponentOf(this);
                if (anyOpp != null && anyOpp.IsAlive && !anyOpp.IsDead)
                {
                    how = "④同场另一只怪物";
                    return anyOpp;
                }
            }
            catch { /* 忽略 */ }

            // ⑤ 这张牌不需要对手 ⇒ 她自己（与规划期一致）
            if (!WantsOpponent(card) && self != null)
            {
                how = "⑤她自己（这张牌不需要对手）";
                return self;
            }
        }
        catch { /* 落到 null */ }
        return null;
    }

    /// <summary>真人玩家的 `NetId`（拿不到就给最大值，保证排序稳定且两端一致）。</summary>
    private static ulong NetIdOf(Creature? creature)
    {
        try
        {
            var player = creature?.Player;
            if (player == null) return ulong.MaxValue;
            return player.NetId;
        }
        catch { return ulong.MaxValue; }
    }

    private async Task PlayOne(PlayerChoiceContext ctx, PlayerCombatState pcs, PlannedPlay play)
    {
        // v0.2.872 诊断标记：卡住时日志里能看出停在**哪一张牌**上
        try { MarkStage($"出牌:{play?.Card?.Id?.Entry ?? "?"}(第{TurnNumber}回合)"); }
        catch { /* 纯诊断 */ }

        // ★ v0.2.767：预见观让玩家「预见 2」期间，**她**和同场的其它 Boss 都停在这里，
        //   直到玩家选完、预见界面关掉（闸门由 Core.ScryGate 控制）。单人时它恒为「已放行」。
        try { await Core.ScryGate.WaitAsync(); } catch { /* 忽略 */ }

        // ★ v0.2.1020（方外人 The Outsider 兼容）：从这一刻到这一张牌彻底结算完，都算「**Boss 造成的**」——
        //   `Patches/OutsiderBystanderNoMovePatch` 只在 `BossActing` 为真时才拦「移动旁观玩家的牌」，
        //   玩家自己出牌 / 遗物 / 能力在敌方回合里动牌**完全不受影响**（用户要求「看来源，别用敌方回合判」）。
        //   ⚠ 特意放在 `ScryGate.WaitAsync()` **之后**：那一段是等玩家在预见界面自己选牌，
        //     期间的移动是他自己的操作，不该算在 Boss 头上。
        using var _outsiderBossActing = Core.OutsiderCompat.BossActing();

        // ★ v0.2.853：开始打**下一张**之前，把上一张遗留在展示区（`PlayContainer`）里的卡面收掉。
        //   原版靠「离开 play 堆 ⇒ 从展示区收走」那一步清理，而那一笔只替**本机玩家**的出牌跑
        //   （她是影子玩家、走 `CardCmd.AutoPlay`）⇒ 卡面会永久停在战场中央那张大卡的位置
        //   （玩家 2026-11-21 截图：「碎屑储打出的碰撞轨迹卡在天上」，联机时必现）。
        // ★ v0.2.873：**不能是 0**（立刻全收）—— 上一张牌如果还在播「飞向能力栏」那段动画，
        //   立刻把它 QueueFree 会让原版那句 `PlayAnim` 对着废节点抛异常，而它的拖尾节点每帧再读一次
        //   ⇒ 每帧一条异常、日志暴涨（玩家实测一小时 350 MB ~ 1.6 GB）。给 1.2 秒让动画收尾。
        try { Patches.StrayBossCardQueuePatch.ClearOurCardsFromPlayContainer("她开始打下一张牌", 1_200L); }
        catch { /* 纯显示，失败不影响出牌 */ }

        // 告诉自动选择器「现在是谁的回合」——它按 (Boss, 回合号) 取「点名要丢的牌」，
        // 否则规划下一回合时那次清空会把本回合的点名抹掉（用户 2026-10-29：杂技丢了触不可及）。
        // ★ v0.2.525：连「**是哪一张牌**在选牌」一起告诉它 —— 同一回合里两个丢弃者
        //   （杂技丢战术大师 / 隐秘匕首丢两张防御）不会再互相抢牌，「手上技法」也不会
        //   把别人要丢的那张抢去加奇巧（用户 2026-11-09 的第 4、5 条 bug）。
        try
        {
            Core.BossCardSelector.ActingBoss = this;
            Core.BossCardSelector.ActingTurn = TurnNumber;
            Core.BossCardSelector.ActingCard = play.Card;
            // ★ v0.2.531（用户 2026-11-09：「炼药猎的尖啸怎么给自己减力量了」）：
            //   进入玩家回合时 `CardCmd.AutoPlay` 会登记「真人玩家的牌正在自动打出」，
            //   而有些分支不会派发 `Hook.AfterCardPlayed` ⇒ 登记残留 ⇒ 她打群攻牌时
            //   `HittableEnemies` 走原版语义（= 怪物侧 = 她自己）⇒ 尖啸把她自己的力量减掉。
            //   她**开始打这张牌**的这一刻，上一段遗留的登记已经没用了 ⇒ 清掉。
            Patches.HittableEnemiesSidePatch.ClearAutoPlaysOnBossPlay();
        }
        catch { /* 忽略 */ }

        // ★ 地狱狂徒（用户 2026-11-07）：标了「（地狱狂徒）」的牌由**自动免费打出**通道处理
        //   —— 0 费、只打被锁定的玩家、带特效；成功就返回，不再走普通出牌。
        try
        {
            if (await Core.HellraiserPlays.TryPlayAsync(this, pcs, ctx, play.Card)) return;
        }
        catch (Exception e) { Logger.Log("[CharBoss] 地狱狂徒通道异常（退回普通出牌）: " + e.Message); }

        // ★ v0.2.532：记账 —— 这张牌「花了她多少能量」。`CardCmd.AutoPlay` 不扣费，
        //   所以「回合中又拿到资源 → 按剧本补打」重算预算时必须靠这个数把已花的部分扣回去
        //   （否则第一回合会凭空多打出「切断」+「防御」，见 `ScriptEnergySpent` 的注释）。
        try { ScriptEnergySpent += Math.Max(0, play.Cost); } catch { /* 忽略 */ }

        // ── ★★★ v0.2.1280（用户 2026-12-15：「？**逃脱计划是抽 1 啊**」）──────────────
        //   这里原来是 v0.2.501 按用户 2026-11-08 口径加的「先往抽牌堆顶塞一张新『防御』」——
        //   于是逃脱计划抽到的那 1 张就是这张刚塞进去的防御 ⇒ 对**抽牌堆张数**是 **+1 −1 = 净 0**
        //   （`GrandFinaleSilentBrain.PileReduction` 里那张表就按 0 记的）。
        //   用户这次点破：卡面上它就是「抽 1 张牌」⇒ 应该是**净 1**。
        //   实测（`.tmp\sly-v1280-escape.out.txt`，rows 口径 A，200 节奏 × 14 回合 × 2 种子）：
        //     · 塞防御（净 0）：不保留时覆盖率 **87.7%**，而且 P=1 只能靠「净 1」两张（早准/匕首）；
        //     · **按卡面（净 1）：不保留时覆盖率 98.9%（270/273，只剩 3 个 P=6 的工况）**
        //       ⇒ 不用保留、手牌仍是「华丽收场 + 起手 3 张」，还多出第三张「净 1」。
        //   代价（如实记）：不再「必定抽到技能牌」⇒ 抽到非技能牌（投掷匕首 / 打击 / 反复…）时
        //   吃不到那 3 点格挡。她抽牌堆顶上大概率是技能牌（杂技/后空翻/早有准备/防御都是技能），
        //   所以实战里多数时候照样拿格挡，只是不再「保证」。
        //   ⇒ 这一段（塞防御）**已删除**；逃脱计划现在就是纯纯的「抽 1 张牌」（净 −1）。
        var target = play.Target;
        if (target == null || target.IsDead || !target.IsAlive) target = BossPlanner.ChooseTarget(this, play.Card);

        // ★★ v0.2.1157（用户 2026-12-09：「轰击储和仪式兽对打，为什么储君没法对仪式兽造成伤害」）：
        //   竞技场的判据**开战第一秒内还不成立**（克隆方集合是战斗开始后才加进来的，日志：
        //   `竞技场判定（还没成立）：… 克隆方非空=False` 紧跟 `PLAY BOMBARDMENT -> P#808eb0/看客`），
        //   于是那一回合的计划里 `play.Target` 存的是**看戏的真人玩家**，出牌时又因为下面那道
        //   「竞技场不许按锁定改判」的闸门不会纠正 ⇒ 整发轰击打在看客身上、斗兽场结算成 0 伤害。
        //   这里在**出牌前**补一次纠正：只要场上确实判定成竞技场，且目标根本不是怪物（= 真人玩家），
        //   就改成同场另一只怪物。
        //   ⚠ 正常对局 `NoRealPlayers` 恒 false ⇒ 一个字节都不变。
        try
        {
            if (CharacterBosses.Core.ArenaCompat.NoRealPlayers && target != null && target.Monster == null)
            {
                var arenaOpp = CharacterBosses.Core.ArenaCompat.OpponentOf(this);
                if (arenaOpp != null)
                {
                    Logger.Log($"[CharBoss] 竞技场纠正出牌目标：{play.Card.Id.Entry} " +
                               $"{DescribePlayer(target)} → {arenaOpp.Name}（真人玩家是看客，伤害会被结算成 0）");
                    target = arenaOpp;
                }
            }
        }
        catch { /* 纯纠正，失败就按原目标 */ }

        // ⚠ 出牌这一刻以「**跟踪锁定**」为准，而不是计划里存的那个玩家
        //   （用户 2026-10-29 实测：储君攻击了**被别的 Boss 锁定**的那名玩家，却把碎屑塞给了自己锁的那位）。
        //
        // 为什么两者会不一致：计划是在**玩家回合／她回合开始**算的，而锁定关系在之后可能被改派
        // （`ReassignDeadLocks` / `Rebalance`：有人阵亡、开局分配晚于规划…）。
        // 而「碎屑洗给谁」「生成牌给谁」这类效果用的是**出牌瞬间**的 `TargetFor` ⇒
        // 攻击按旧计划、碎屑按新的锁，同一张牌就打到两个不同的人身上。
        // 所以只要这张牌是「需要对手」的，就用实时的锁重新取一次；取了也不影响群攻（群攻按全体结算）。
        try
        {
            // ★★ v0.2.1121（斗兽场）：**竞技场里不许按锁定改判**。
            //   日志实证（v0.2.1120，18:04:44）：
            //     `竞技场对手表：红蓝观 的对手 = [愚者]`  ← 我们选对了
            //     `WATCHER_BOWLING_BASH 的出牌目标按实时锁定改判：愚者 → P#101309/Collector`  ← 又被改回玩家
            //     `PLAY WATCHER_BOWLING_BASH … -> P#101309/Collector(hp=56 side=Player)` → `Collector −0`
            //   锁定到的「玩家」在竞技场里是**看戏的真人玩家**（Player 侧），与 Boss（Enemy 侧）
            //   不同阵营 ⇒ 下面那道 sameSide 过滤拦不住它 ⇒ 把正确的对手覆盖掉 ⇒ 单体攻击 0 伤害。
            //   群攻不受影响（它按 HittableEnemies 结算，已经能打出伤害了：`FOOL_TAROT_BOSS −16`）。
            if (WantsOpponent(play.Card) && !CharacterBosses.Core.ArenaCompat.NoRealPlayers)
            {
                var live = CharacterBosses.Core.BossLockOn.TargetFor(this)?.Creature;
                // ⚠ 斗蛐蛐里 Boss 可能被塞进玩家侧：此时"锁定到的玩家"和它同阵营，
                //   实时改判会把正确目标（对面那只怪）覆盖成自己人 ⇒ 必须做同阵营过滤。
                bool sameSide = live != null && Creature != null && live.Side == Creature.Side;
                if (sameSide) Logger.Log($"[CharBoss] {play.Card.Id.Entry} 忽略同阵营实时锁定：{DescribePlayer(live)}");
                live = sameSide ? null : live;
                if (live != null && live.IsAlive && !live.IsDead && !ReferenceEquals(live, target))
                {
                    Logger.Log($"[CharBoss] {play.Card.Id.Entry} 的出牌目标按实时锁定改判：" +
                               $"{DescribePlayer(target)} → {DescribePlayer(live)}" +
                               (play.Target != null && ReferenceEquals(play.Target, target) ? "（计划里那份已过期）" : string.Empty));
                    target = live;
                }
            }
        }
        catch { /* 忽略：取不到就用原目标 */ }


        // 「恶魔护盾」（第二幕「放血战」多人换上的那张，用户 2026-10-27 设计）：
        // 效果是「给予**另一位玩家**你当前格挡值的格挡」—— 对我们这只 Boss 来说，
        // 「另一位玩家」应该是**同一侧的友方 Boss**（把格挡给队友，而不是给真人玩家）。
        // 目标规则（用户口径）：给**已行动**的友方里**格挡最少**的那位；
        //   储君（`RegentBoss`）在她之后行动，所以只要还有别的友方就不给他；
        //   友方全倒了 ⇒ **这张牌干脆不出**。
        if (SafeEntryOf(play.Card) == "DEMONIC_SHIELD")
        {
            var allyTarget = ChooseDemonicShieldTarget();
            if (allyTarget == null)
            {
                Logger.Log(CharacterBosses.Core.MultiplayerCardSwap.IsMultiplayer(this)
                    ? "[CharBoss] 恶魔护盾：没有可给的友方 Boss（队友都倒了）→ 这张牌不出"
                    : "[CharBoss] 恶魔护盾：单人局没有友方 Boss → 这张牌不出"
                      + "（单人剧本里本不该有这张；见 BleedIroncladScript 与 MultiplayerCardSwap）");
                return;
            }
            target = allyTarget;
            Logger.Log($"[CharBoss] 恶魔护盾 → 给 {allyTarget.Name}（友方中格挡最少）");
        }
        // ★★ v0.2.1195（联机不同步）：以前这里是 `if (target == null) return;` —— 目标解析不到就**整张不打**。
        //   而「解析不到」依赖本机状态（锁定表、玩家集合、竞技场判定这些每端各算一遍），
        //   一端能解析、另一端解析不到 ⇒ 同一回合的牌数两端不同。
        //   现在走**同一套确定性兜底链**（两端顺序完全一致，见 `DeterministicTargetFallback`），
        //   只有「一个候选都没有」才跳过，并把用了哪一级兜底打进日志。
        if (target == null)
        {
            string how;
            target = DeterministicTargetFallback(play.Card, out how);
            if (target == null)
            {
                if (_targetFallbackLogs < 8)
                {
                    _targetFallbackLogs++;
                    Logger.Log($"[CharBoss] 跳过 {SafeEntryOf(play.Card)}：兜底链全空" +
                               "（锁定玩家 / 真人玩家 / 竞技场对手 / 同场怪物 / 她自己 都没有可用的）");
                }
                return;
            }
            if (_targetFallbackLogs < 8)
            {
                _targetFallbackLogs++;
                Logger.Log($"[CharBoss] {SafeEntryOf(play.Card)} 目标为空 ⇒ 确定性兜底：{how}（两端同一套链）");
            }
        }

        // **执行期资源检查**（用户 2026-10-23：「怎么有的时候有的牌没费也出」）。
        //
        // ★★ v0.2.1195（联机不同步）：**这里不再「资源对不上就整张不打」**。
        //   以前是 `if (play.Cost > pcs.Energy || play.StarCost > pcs.Stars) return;`
        //   —— 而 `pcs.Energy` / `pcs.Stars` 是**本机记账**，两端差 1 点就一端打、一端吞
        //   ⇒ 同一回合她打出的牌数两端不同（本次要修的联机不同步）。
        //   现在：**照剧本预算显式记账**（能量/星星的扣款本来就在本方法末尾按 `play.Cost` /
        //   `play.StarCost` 走 `pcs.LoseEnergy` / `pcs.LoseStars`，即「剧本该扣多少就扣多少」；
        //   `ScriptEnergySpent` 那份剧本台账在方法开头就累加完了），记账与实际不一致时**只打一行日志**。
        //   宁可让她打出一张「按理说打不起」的牌，也不要两端牌数分叉。
        try
        {
            bool shortEnergy = play.Cost > pcs.Energy;
            bool shortStars = play.StarCost > pcs.Stars;
            // ★★ v0.2.1540（用户 2026-12-22：「黑球机**即使没有用分离击杀老鼠**也会有费打双持和缓冲」）：
            //   剧本里标了「**有费就出**」（`WouldPlayIfEnergy`）的牌，**真到出手这一刻费不够就不打**。
            //   根因：规划期把「分离击杀双尾鼠 +3 能量」按乐观口径算进去了（26 伤 vs 22 血「必杀」），
            //   可实际上分离打的是**被锁定的真人玩家**、伤害会先被玩家的**格挡**吃掉，
            //   「为你而死」只转移**未格挡**的那部分 ⇒ 玩家格挡住时老鼠根本没死 ⇒ 没有那 3 点费。
            //   以前这里是「记账不一致只打一行日志、牌照打」⇒ 双持(1) + 缓冲+(2) 凭空打了出来。
            //   注意：只有 `WouldPlayIfEnergy` 那些才跳过（其它牌仍是「宁可打出去也不要两端牌数分叉」，
            //   那句 v0.2.1195 的联机理由对它们照旧有效）。
            if (shortEnergy && play.WouldPlayIfEnergy)
            {
                try { ScriptEnergySpent -= Math.Max(0, play.Cost); } catch { /* 忽略 */ }
                if (_energySkipLogs < 8)
                {
                    _energySkipLogs++;
                    Logger.Log($"[CharBoss] 跳过 {play.Card.Id.Entry}：剧本说「有费就出」，但出手时能量 {pcs.Energy} < 需要 {play.Cost}" +
                               "（多半是「分离击杀双尾鼠 +3」没发生 —— 玩家格挡住了 ⇒ 老鼠没死）");
                }
                return;
            }
            if (shortEnergy || shortStars)
            {
                if (shortEnergy && _energyMismatchLogs < 8)
                {
                    _energyMismatchLogs++;
                    Logger.Log($"[CharBoss] 能量记账不一致：剧本预算 {play.Cost}、实际 {pcs.Energy}（已按剧本扣）" +
                               $"｜{play.Card.Id.Entry} 照常打出（吞牌会让两端牌数分叉）");
                }
                if (shortStars && _starMismatchLogs < 8)
                {
                    _starMismatchLogs++;
                    Logger.Log($"[CharBoss] 星记账不一致：剧本预算 {play.StarCost}、实际 {pcs.Stars}（已按剧本扣）" +
                               $"｜{play.Card.Id.Entry} 照常打出（吞牌会让两端牌数分叉）");
                }
            }
        }
        catch { /* 读不到资源就照旧打 */ }

        // 「炼制药水」：把这一张要炼的那瓶登记给 AlchemizeBrewPatch（剧本顺序排队）。
        try
        {
            // 先处理「打这张牌之前先喝一瓶」（剧本第 4/8 回合：预判 → 喝复制药水 → 坚韧之环被复制）
            if (PlannedDrinks.Count > 0 && Shadow != null)
            {
                var front = PlannedDrinks.Peek();
                if (front.Card == play.Card?.GetType())
                {
                    PlannedDrinks.Dequeue();
                    PotionModel? drink = null;
                    foreach (var p in BossPotions.Held(Shadow))
                        if (p != null && p.GetType() == front.Potion) { drink = p; break; }
                    if (drink != null)
                    {
                        await BossPotions.DrinkAsync(ctx, Shadow, drink, Def.HealPerPotionForAct(ActIndex), Def.PotionsForAct(ActIndex));
                        await ShowPotionGoneAsync();      // 同上：立刻重画 + 停一下，让这一瓶肉眼可见地消失
                    }
                    else
                        Logger.Log($"[CharBoss] 剧本要在 {play.Card?.Id.Entry} 前喝 {front.Potion.Name}，但栏位里没有 → 跳过");
                }
            }

            if (play.Card is MegaCrit.Sts2.Core.Models.Cards.Alchemize
                && PlannedBrews.Count > 0 && Shadow != null)
            {
                BossPotions.PendingBrew[Shadow] = PlannedBrews.Dequeue();
            }
        }
        catch { /* 忽略 */ }

        // 「鞭打」（Scourge）会让牌抽 1~2 张。原版抽的是 DrawPile.Cards[0]，但**牌堆空时
        // ShuffleIfNecessary 会随机洗牌**，提前排好的顺序会被打乱（用户实测：第 12 回合抽到荒疫打击、
        // 第 17 回合抽到碎骨）。所以在真正打出鞭打之前，现场保证"牌堆顶是打击"。
        bool isScourge = false;
        try { isScourge = play.Card.Id.Entry == "SCOURGE"; } catch { }
        if (isScourge)
        {
            int drawCount = 1;
            try
            {
                if (play.Card.DynamicVars.TryGetValue("Cards", out var cardsVar) && cardsVar != null)
                    drawCount = Math.Max(1, (int)cardsVar.BaseValue);
            }
            catch { /* 用 1 */ }
            Core.BossScriptRunner.EnsureStrikesOnTop(pcs, drawCount);
        }

        // 「能量汲取」的升级是**固定顺序**（用户设计），而原版是随机 TakeRandom。
        // 做法：打之前把它的 Cards 变量临时置 0（原版就不升了），打完恢复并由我们按表升级。
        bool isDrainPower = false;
        decimal savedDrainCards = 0m;
        MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar? drainCardsVar = null;
        try
        {
            isDrainPower = play.Card.Id.Entry == "DRAIN_POWER";
            if (isDrainPower && play.Card.DynamicVars.TryGetValue("Cards", out drainCardsVar)
                && drainCardsVar != null)
            {
                savedDrainCards = drainCardsVar.BaseValue;
                drainCardsVar.BaseValue = 0m;
            }
        }
        catch { /* 忽略 */ }

        // 每次出牌前把「收窄选靶」的残留状态清干净（用户 2026-10-29 四人局实测：
        // 群蛇形态那套全局收窄会串到别人的牌上，播种因此只打了一个人）。
        try { CharacterBosses.Patches.HittableEnemiesSidePatch.ResetNarrowing(); } catch { /* 忽略 */ }

        // ★ v0.2.519（华丽猎「华丽收场」）：原版这张牌要求**抽牌堆为空**才能打出，而我们的剧本手牌
        //   是每回合新建的、抽牌堆里还留着开局灌进去的整副卡组 ⇒ 剧本标记了 `EmptyDrawPileFirst` 时
        //   先把她自己的抽牌堆清空（都进弃牌堆），让这张牌真的打得出去。
        try
        {
            if (ScriptCardWantsEmptyDrawPile(play.Card)) EmptyOwnDrawPile();
        }
        catch (Exception e) { Logger.Log("[CharBoss] 清空抽牌堆（华丽收场）失败: " + e.Message); }

        Logger.Log($"[CharBoss] PLAY {play.Card.Id.Entry} (cost {play.Cost}) self={GetType().Name}(side={SafeSide(Creature)}) -> {DescribePlayer(target)}" +
                   $"（hp={target.CurrentHp} side={SafeSide(target)}）");

        // ★★ v0.2.1598 诊断（交接 §4）：黑字斩真正**出手那一刻**牌上变量是多少 ——
        //   反编译 `OnPlay` 是 `CommonActions.CardAttack(card, play, 3)`，每段伤害取自 `DynamicVars.Damage.BaseValue`。
        //   意图期读到的是 0（见 `黑字斩诊断`），这里看出手时是不是还是 0，就能确定「9」是不是在这两步之间写进来的。
        try
        {
            if (play.Card != null && string.Equals(play.Card.GetType().Name, "DarkSoulCut", StringComparison.Ordinal))
            {
                Logger.Log($"[CharBoss] 黑字斩出手：{Core.BossIntentBuilder.DescribeVars(play.Card)}" +
                           $" 她力量={Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>() ?? 0}");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 黑字斩出手诊断失败: " + e.Message); }

        // 出牌动画（用户 2026-11-08：「卡牌没有正确的打出动画」）：把这一格从手牌栏里摘出来飞向目标。
        // 只能在**真的出手这一刻**做 —— 回合结束时 Plan 已清空，Rebuild 那时只能看到「牌少了一张」。
        try { CharacterBosses.UI.BossHandUi.PanelFor(this)?.PlayCardFx(play.Card, target); }
        catch (Exception e) { Logger.Log("[CharBoss] 出牌动画调用失败: " + e.Message); }

        // 群攻牌诊断（用户 2026-10-29：「灾厄骨的播种不群攻」）：
        // 把「这张牌打出那一刻，`HittableEnemies` 到底解析成谁」打出来 ——
        // 我们的影子 Player 在敌方阵营，靠 `HittableEnemiesSidePatch` 在出牌期间翻到玩家侧；
        // 若这里只有 1 个目标（或 0 个），就是翻侧/收窄那条路出问题了，看数字就能定位。
        try
        {
            if (play.Card.TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies)
            {
                var combat = CombatState;
                var hittable = combat?.HittableEnemies;
                var names = new List<string>();
                if (hittable != null)
                {
                    foreach (var c in hittable)
                    {
                        if (c == null) continue;
                        names.Add($"{c.Name}({SafeSide(c)})");
                    }
                }
                Logger.Log($"[CharBoss] 群攻牌 {play.Card.Id.Entry}：HittableEnemies 解析到 {names.Count} 个目标" +
                           $" [{string.Join(" | ", names)}]（翻侧深度={Patches.HittableEnemiesSidePatch.BossActingDepth}" +
                           $"，收窄深度={Patches.HittableEnemiesSidePatch.NarrowToTargetDepth}）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 群攻牌诊断失败: " + e.Message); }

        // 「精确切击」的伤害 = CalculationBase − ExtraDamage × 手牌里的**其他**牌数（反编译，见
        // BossDamagePredictor.PreciseCutDamage）。这里记下**出手时的真实手牌数**，
        // 和意图日志里的 `+手N` 一对照就能确认预测对不对（用户 2026-10-26 两次报「预测 18/16、实打 20」）。
        try
        {
            if (play.Card.Id.Entry == "PRECISE_CUT")
            {
                int handNow = pcs.Hand.Cards.Count;
                Logger.Log($"[CharBoss] 精确切击：出手时真实手牌 {handNow} 张（其他 {Math.Max(0, handNow - 1)} 张）" +
                           $"—— 应等于意图日志里的 +手N");
            }
        }
        catch { /* 诊断而已 */ }
        // 加超时保护：和球相关的牌（引导/激发）内部会 await 球的动画/音效，
        // 一旦某个资源没加载完就可能永远不返回，表现为「牌卡在空中、整回合卡死」。
        // 超时后跳过这张牌继续，至少不锁死战斗。
        //
        // ⚠ 出牌期间才把 `HittableEnemies` 翻成「玩家侧」（用户 2026-10-24 报的两个 bug 就在这条边界上）：
        //   以前判据是「当前阵营 == 敌方」，于是**玩家自己的**延迟效果在她的回合结算时也被翻
        //   （亡灵精通的奥斯提反伤、崩坠「灼魂」引爆都会打到玩家自己）。
        //   现在只在她真的打这张牌的这段时间翻（计数跨越 await，覆盖整个 AutoPlay 生命周期）。
        // ★★ v0.2.1190（联机不同步）：**这一层计数绝不能由墙钟决定何时归零**。
        //   下面 `Task.WhenAny(playTask, Task.Delay(5000))` 那个 5 秒兜底以前会让 `finally`
        //   在「超时那一刻」把 `BossActingDepth` 减回去 —— 可超时是**墙钟**，两端帧时序不同
        //   ⇒ 同一张牌的一端「还在翻侧窗口里」、另一端「已经出窗口」⇒ 那一段里任何一次
        //   `HittableEnemies` 读取两端就不一样（空/非空不同 ⇒ 原版随机次数不同 ⇒ 分叉）。
        //   现在：只有「这张牌真的结算完」才减；超时只是**不再等它**，计数交给 `playTask` 的续延。
        if (Patches.HittableEnemiesSidePatch.BossActingDepth > 4) Patches.HittableEnemiesSidePatch.BossActingDepth = 0;   // 兜底防泄漏
        Patches.HittableEnemiesSidePatch.BossActingDepth++;
        bool depthReleased = false;      // 谁负责把上面这些计数减回去（本方法的 finally / playTask 的续延）
        // 斗蛐蛐红队：她自己就在玩家侧 ⇒ 不能把「可命中敌人」翻成玩家侧，否则打自己（见该字段注释）
        bool playerSideBoss = SafeSide(Creature) == "Player";
        if (playerSideBoss) Patches.HittableEnemiesSidePatch.PlayerSideBossDepth++;
        // 冰寒（Chill）不需要额外处理：用户 2026-10-24 订正为「只检测玩家数量」，
        // 而上面那条翻侧规则本来就把「可命中敌人」解释成**真人玩家**（宠物/召唤物不算），
        // 于是原版 `Chill` 自然就是「每有一名玩家 → 生成 1 个冰霜球」。以前那套
        // 「玩家方单位数（排除佩尔士兵/异鸟宝宝/崩坠史莱姆）」的临时清单已经删掉。
        // ⚠ 「一张牌打几次」**不要自己实现**：原版 `CardModel.OnPlayWrapper` 里已经有这条循环 ——
        // <code>
        // GeneratePlayCount: playCount = GetEnchantedReplayCount() + 1
        //                    → Hook.ModifyCardPlayCount(...)          // 爆发 / 复制药水 在这里 +1
        //                    → Hook.AfterModifyingCardPlayCount(...)  // 并在这里消耗层数
        // OnPlayWrapper:     for (i = 0; i < playCount; i++) { CurrentPlayIndex = i; 打一次 }
        // </code>
        // 而 `CardCmd.AutoPlay` 就是调 `OnPlayWrapper` ⇒ **走 AutoPlay 也会照常打两遍**。
        // 我曾在 v0.2.13~v0.2.19 里手动补了一轮重放（当时误以为 AutoPlay 绕过这条钩子，
        // 因为 `CardCmd` 里搜不到 `ModifyCardPlayCount`），结果是**残影被打出了 3 次**
        // （原版 2 次 + 我补的 1 次，用户 2026-10-26 实测）。现在整段删除，完全交回原版。
        // 意图上那个「4×2」只是显示（见 Core/BladesGrowth 的 playCount），不影响结算。
        Task playTask;
        // 「原始力量」：巨石造成**未被格挡**伤害时该玩家抽 1 张（用出牌前后血量差判定，不依赖伤害钩子）
        var rockHpBefore = SafeEntryOf(play.Card) == "GIANT_ROCK" ? SnapshotRealPlayerHp() : null;
        // 「抽牌卡」的手牌快照（只有声明了 `KeepsScriptedHand` 的 Boss 才有意义）：
        // 一层「奇巧猎」的杂技 / 早有准备 / 后空翻 / 本能反应**必须真的抽牌**
        // —— 速行者（`SpeedsterPower`）就是靠「每抽 1 张 → 对所有敌人 2 点」结算的，
        // 拦掉抽牌就等于把她的群伤也拦掉了。抽完再把这几张放回抽牌堆顶，手牌仍然等于剧本。
        List<MegaCrit.Sts2.Core.Models.CardModel>? handBeforePlay = null;
        if (Def.KeepsScriptedHandForAct(ActIndex) && Shadow != null)
        {
            try { handBeforePlay = BossPotions.SnapshotHandForCards(Shadow); }
            catch { handBeforePlay = null; }
        }
        // 「对所有敌人 / 所有友方」的牌：**整段豁免「只打锁定玩家」的收窄**。
        // 为什么（用户 2026-10-29：播种 Sow 依旧只打一个人）：原版群攻牌的打击列表和
        // 随机单体牌用的是同一个来源 —— `AttackCommand.GetPossibleTargets()` 在多目标时返回
        // `CombatState.GetOpponentsOf(Attacker)`，而我们在那上面做了「只留锁定玩家」的收窄。
        bool multiTargetCard = false;
        try
        {
            var tt = play.Card.TargetType;
            multiTargetCard = tt == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies
                              || tt == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllAllies;
        }
        catch { /* 忽略：读不到就按单目标处理 */ }
        if (multiTargetCard) Patches.HittableEnemiesSidePatch.MultiTargetCardDepth++;
        try
        {
            // 「战斗专注」这类牌：用户要求**拦掉它自己的抽牌**（手牌由剧本给，抽进来的会打乱剧本）
            try
            {
                string playingEntry = play.Card?.Id.Entry ?? string.Empty;
                // 用户 2026-10-28：**祭品**的抽牌也要拦掉（巨石战的剧本手牌写死，抽牌只会打乱它）
                if (playingEntry == "BATTLE_TRANCE" || playingEntry == "OFFERING") DrawBlockEntry = playingEntry;
                // 正在打哪张牌（「切断」的印牌要靠它拦，见 BlocksGeneratedCardsEntries）
                PushPlayingEntry(playingEntry);
                // ★ v0.2.1237：华丽猎「这张牌她本场打出过了」的记账 —— 速行者（能力牌）/ 背刺（消耗）
                //   一旦打过就再也不会回到手里，于是它在 `DiscardPriority` 里那条「永不丢」保护
                //   就只剩「白占一个牌位」这一个作用；记下来之后 `PriorityFor` 会把它们降成可丢。
                //   其它 Boss / 其它牌零开销（内部先比变体，见 GrandFinaleSilentScript.NotePlayed）。
                try { Core.GrandFinaleSilentScript.NotePlayed(this, playingEntry); }
                catch { /* 纯记账，绝不影响出牌 */ }
                // ★ v0.2.1236：华丽猎「打出华丽收场」的那一刻 —— BGM 要一记重击、戛然而止、
                //   然后直接回第 1 段（见 Core/SlyBgm.cs）。跟 PushPlayingEntry 同一处是因为
                //   这里**同步**就知道打的是哪张牌，比每帧去比 CurrentPlayingEntry 可靠。
                //   ★ v0.2.1237：重音本身**延后到原版动画落点**（1.625 s）才响，这里只排程。
                //   其它 Boss / 其它牌一律零开销（内部先比 entry 再比变体）。
                try { Core.SlyBgm.OnBossCardPlayed(this, playingEntry); }
                catch { /* 音乐出问题绝不影响出牌 */ }
                // ★ v0.2.1264（用户：「把塔 1 打华丽收场的动画（花瓣飘落）搞过来，
                //   当华丽猎打华丽收场时和 2 代特效一起播放」）：花瓣素材来自 1 代本体
                //   `desktop-1.0.jar` 的 `images/vfx/petal/petal1..4.png`（已内嵌成 base64），
                //   跟 2 代自己的 `NGrandFinaleVfx` 同时开始飘。其它牌/其它 Boss 内部先比 entry ⇒ 零开销。
                try { Core.SlyPetalVfx.Play(this, playingEntry); }
                catch { /* 纯表现，绝不影响出牌 */ }
                // ★ v0.2.1721（合作方给的愚者 Boss 战背景「天地为弦 / 微风花海」）：
                //   她每打出一张牌就让花海开一朵（攻击=哇 / 技能=啾 / 能力=叽）。
                //   只有愚者 Boss 战、且花海真的挂上了才做事（内部先比 Def.Key 前缀）。
                try { Core.FoolMeadow.OnBossCardPlayed(this, play.Card); }
                catch { /* 纯表现，绝不影响出牌 */ }
            }
            catch { /* 忽略 */ }

            // 「鬼祟」（`SneakyPower`：**每当其他玩家打出攻击牌** → 获得 N 点格挡）：
            // 用户 2026-10-29 实测「真人玩家打出攻击牌会触发，其它 Boss 打出攻击牌不会」——
            // 她这份能力的触发靠原版 `Hook.AfterCardPlayed` 扇出，而我们 Boss 的牌是
            // `CardCmd.AutoPlay` 打出来的、所在生物又不在 `CombatState.Players` 里，扇出会漏掉。
            // 这里在出牌前后各拍一次「持有者格挡」，**原版没给就补上**（给了就不动，避免双份）。
            var sneakyBefore = Patches.SneakyOnBossAttack.Snapshot(this, play.Card, out var sneakyAmount);

            // ★ 2026-11-10（用户需求，第二批改法）：**不再**在出牌前播语音 ——
            //   「音效稍微有点早，等他的攻击牌造成伤害的时候再放」。
            //   现在这里什么都不做，改由 `Patches.IroncladBossAttackVoicePatch`：
            //   ① `CardCmd.AutoPlay` 前缀（本文件下一行）给「本回合第一张 痛击/完美打击/… 那 8 张」挂上待播标记；
            //   ② `Hook.AfterDamageGiven` 前缀在**她的伤害落地那一刻**才真正播。
            //   这样连「彼岸咆哮」那种回合结束从消耗堆自动打出的牌也能覆盖（它不走 PlayOne）。

            // ★ v0.2.643（用户：「让他们的攻击牌的攻击特效朝左」）：这一手出牌期间把「攻击特效镜像」的窗口打开
            //   （见 <see cref="Patches.BossAttackVfxFacing"/>）。
            //
            // ⚠ v0.2.644 修：`targetsSelf` **不能**用「`play.Target == 自己`」判 ——
            //   `BossPlanner.ChooseTarget(...) ?? Creature` 对**群攻牌**（震荡波等 `AllEnemies`）
            //   返回的是 null ⇒ 兜底成她自己 ⇒ 每一张牌都被判成「打自己」⇒ 一次都没镜像。
            // ⚠ v0.2.645 再修：干脆**不再按目标判断**。原版「抉择，抉择」从手牌里挑出来的
            //   **技能牌也会被重复打出**（用户实测：挑的是「震荡波」），而「抉择，抉择」自己是
            //   `TargetType.Self` ⇒ 以前整手都跳过 ⇒ 连它重放出来的震荡波特效也没翻。
            //   现在只有**用户点名的那一个例外**才跳过：轰击储【醒来后】的「轰击」打她自己
            //   （`BossOrbitalBombardPower.Awake`），那一手保持原版方向。
            bool vfxQuiet = false;
            try
            {
                vfxQuiet = SafeEntryOf(play.Card) == "BOMBARDMENT"
                           && Powers.BossOrbitalBombardPower.Awake;
            }
            catch { vfxQuiet = false; }
            Patches.BossAttackVfxFacing.Begin(SafeEntryOf(play.Card), vfxQuiet);
            // 塔罗愚专用出牌日志（用户 2026-11-14 排查「一张牌生效了两次」时加的；
            // 他的牌全是印出来的、不扣费，日志里没有别的痕迹，留着方便以后核对剧本）。
            try
            {
                if (Def.Key == "FOOL_BOSS")
                    Logger.Log($"[CharBoss] 塔罗愚出牌：第 {TurnNumber} 回合 {SafeEntryOf(play.Card)}");
            }
            catch { /* 诊断而已 */ }
            // ★ 2026-12-04：她打出名单里的牌时说一句（<see cref="BossDefinition.CardPlayLines"/>）。
            //   放在 AutoPlay **之前** —— 气泡跟她这一手同时出现，而不是等结算完才冒出来。
            //   目前只有静默猎手填了这张表（用户：「猎人的台词全是『……』」）。
            SayCardPlayLine(play.Card);
            // ★★★ v0.2.1623（用户 2026-12-25 联机实测：「敌方蕾忍 boss 使用**握握手**不会给所有玩家都上虚弱」）：
            //   **群攻牌（`TargetType.AllEnemies`）出手时不带单体目标** —— 真人玩家打这类牌时
            //   `CardPlay.Target` 本来就是 null（枚举 `AllEnemies` / `AllAllies` 走的是「全体」语义），
            //   可我们一直把「锁定那位玩家」当 target 传下去 ⇒ 凡是自己拿 `cardPlay.Target` 判分支的写法
            //   就只结算一个人。实证：蕾忍的「握握手」= `BaseLib.Utils.CommonActions.Apply<WeakPower>(ctx, card, play, silent)`，
            //   反编译它头一句就是 `if (cardPlay.Target != null) ⇒ 只给那一个人`；我们传了 `P#a3b974` ⇒
            //   只有他吃到虚弱（玩家侧快照里其余 6 人 `powers` 里没有 WEAK_POWER）。
            //   传 null 之后它走 `card.GetTargets()`（= `HittableEnemies`，已由翻侧补丁解析成全体真人玩家）。
            //   ⚠ 只有 `AllEnemies` 才传 null：`AllAllies` 有明确友方目标（恶魔护盾）不能丢；
            //     也确认过原版 `CardCmd.AutoPlay` 只在 `AnyEnemy` / `AnyAlly` 时才会自己滚随机目标
            //     ⇒ 传 null 不会多消耗一次 `Rng.CombatTargets`（联机随机次数不变）。
            Creature? autoPlayTarget = target;
            try
            {
                if (play.Card.TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies)
                    autoPlayTarget = null;
            }
            catch { /* 读不到就按原样（带目标） */ }
            try { playTask = CardCmd.AutoPlay(ctx, play.Card, autoPlayTarget, AutoPlayType.Default); }
            catch
            {
                Patches.BossAttackVfxFacing.End();   // 同步就抛了的话窗口没关（下面那段 finally 进不去）
                throw;
            }
            // ★★ v0.2.1195（联机不同步，实机证据 CONFLAGRATION）：**这一手结算完之前，禁止收她的卡面**。
            //
            //   原来的 `HoldReap` 只在「抉择，抉择」等玩家选牌时置上，其它时候慢车道 4 Hz 照常调
            //   `StrayBossCardQueuePatch.Reap()` —— 而它用原版的 `RemoveCardFromQueueForCancellation`
            //   把卡面**从出牌队列里真正摘掉**（那边注释自己写着「等于把她这一手提前打断」）。
            //
            //   玩家的实机日志抓到的是：烈焰（`CONFLAGRATION` = 2 伤 ×4 段、打全体，反编译见
            //   `Models/Cards/Conflagration.OnPlay`：先按 `HittableEnemies` 给每个目标铺一片地火 VFX，
            //   再 `DamageCmd.Attack(2).WithHitCount(4).TargetingAllOpponents(…).WithHitFx(…)`）
            //   这种**合法地要好几秒**的牌，5 秒墙钟一超时就往下走了，于是下一张牌开始、
            //   慢车道又把还在结算的那张卡面摘掉 ⇒ 那条 await 链再也回不来 ⇒
            //   两端 `CardPlay 至今没有收尾`（6.0s 那行日志），而且两端断在不同那一段。
            //
            //   现在：整个「这一手」期间都 HoldReap（`finally` 里恢复），收卡面只发生在
            //   这一手真的结算完之后（本方法末尾那句 `Reap()`），不再有「按帧率断牌」这条路径。
            bool reapHeldHere = false;
            try
            {
                Patches.StrayBossCardQueuePatch.HoldReap = true;
                reapHeldHere = true;
            }
            catch { reapHeldHere = false; }
            // ★ v0.2.450（联机不同步取证）：出牌前后各记一次「翻侧决策的全部输入」。
            //   这套记账（深度计数 + 真人出牌登记 + 15 秒过期）是纯本机的，一旦两端不同，
            //   同一张群攻牌就会一端打玩家、另一端打 Boss。两端 mod_log 逐字一比即可确认。
            try
            {
                Logger.Log($"[CharBoss] 翻侧状态（出牌前 {SafeEntryOf(play.Card)}）：" +
                           Patches.HittableEnemiesSidePatch.SideFlipState());
            }
            catch { /* 忽略 */ }
            // ★ 2026-11-10（用户）：**「抉择，抉择」享有豁免** ——
            //   「如果我选的太慢，他的这个回合会结束并使我的下个回合开始。应该让储君的这张牌不会被提前打断，
            //     玩家选完之前所有其他进程都应该停着。也不要因为这张牌卡了很久就把它当bug。」
            //   原因就在下面那个 5 秒兜底：它本来是防「球的动画/音效不返回把整回合挂死」的，
            //   而这张牌是**在等真人玩家选牌**（可能选很久）⇒ 一超时就把她这一手跳过、于是她回合结束、
            //   玩家的下个回合直接开始。这里对它**不再计时**：一直 await 到玩家选完为止
            //   （期间她整个回合都停在这一句，其它 Boss / 玩家回合自然都排在后面）。
            bool waitsForPlayerChoice = false;
            try
            {
                waitsForPlayerChoice = SafeEntryOf(play.Card) == "DECISIONS_DECISIONS"
                                       && Core.ChoiceRegent.IsChoiceBoss(this);
            }
            catch { waitsForPlayerChoice = false; }

            try
            {
                if (waitsForPlayerChoice)
                {
                    Logger.Log("[CharBoss] 抉择：这张牌要等玩家选完 ⇒ **不计超时**（玩家没选完之前她这一手不会往下走）");
                    // 同时**暂停「出牌队列收卡面」**（慢车道 4Hz 也会调它，而它会把正在执行的卡面从队列里摘掉
                    // ⇒ 等于把她这一手提前打断，用户实测「选慢一点她回合就结束了」）。
                    Patches.StrayBossCardQueuePatch.HoldReap = true;
                    try { await playTask; }
                    finally { Patches.StrayBossCardQueuePatch.HoldReap = false; }
                    Logger.Log("[CharBoss] 抉择：玩家选完了 ⇒ 继续结算这张牌");
                }
                else
                {
                    // ★★ v0.2.1195（联机不同步）：**「5 秒墙钟」这个判据删掉了**。
                    //   以前是 `Task.WhenAny(playTask, Task.Delay(5000))`：一端到点、另一端没到点
                    //   ⇒ 下一张牌在上一张还没结算完时就开始 ⇒ 两张牌并发交错
                    //   ⇒ 段数与随机顺序两端都不同（本仓库铁律：**墙钟不许决定战斗状态**）。
                    //   现在只按**同步状态**放弃，判据见 `PlayWaitGiveUpReason`：
                    //   她死了 / 战斗结束了 / 这张牌自己已经收尾（`Hook.AfterCardPlayed` 到过）。
                    //   三个都不成立就一直等 —— 宁可等，也不要让两端牌数分叉。
                    string giveUp = await WaitPlaySettledAsync(this, playTask, play.Card);
                    if (giveUp.Length > 0)
                    {
                        if (_playGiveUpLogs < 8)
                        {
                            _playGiveUpLogs++;
                            Logger.Log($"[CharBoss] PLAY {play.Card.Id.Entry} 不等它的收尾（{giveUp}）→ 继续下一张" +
                                       "（纯状态判据，不再用 5 秒墙钟）");
                        }
                        // ★ v0.2.1190：翻侧计数跟着 playTask 走，不在这一刻减
                        //   （否则墙钟决定状态 ⇒ 两端翻侧窗口长短不同 ⇒ 随机次数不同）。
                        HandOffDepthRelease(playTask, playerSideBoss, multiTargetCard);
                        depthReleased = true;
                    }
                    else
                    {
                        // 真的等到它结算完。异常照老规矩吞掉：以前 `WhenAny` 那条路也从不观察它。
                        try { await playTask; }
                        catch (Exception e)
                        {
                            // ★★ v0.2.1711（本地 0.115 日志实证：无色储「超质量体」卡在空中）：
                            //   以前这里只打 `e.GetType().Name`（一行 `…: NullReferenceException`）⇒
                            //   知道炸了、不知道炸在哪。现在把消息 + 前 8 帧（短帧）打出来；
                            //   并且**把这张牌登记为「结算已炸」**，让展示区 1 秒后能把它收掉
                            //   （否则 CardPlay 永远不收尾 ⇒ 牌一直留在 Play 堆 ⇒ 卡面停在半空）。
                            if (_playFaultLogs < 12)
                            {
                                _playFaultLogs++;
                                var sb = new System.Text.StringBuilder();
                                sb.Append("[CharBoss] PLAY 结算自身抛异常（已吞掉，继续这一手）: ")
                                  .Append(e.GetType().Name).Append(": ").Append(e.Message)
                                  .Append(" ｜牌=").Append(play.Card?.Id?.Entry ?? "?");
                                if (e.InnerException != null)
                                    sb.Append(" ← ").Append(e.InnerException.GetType().Name)
                                      .Append(": ").Append(e.InnerException.Message);
                                string st = e.StackTrace ?? string.Empty;
                                int kept = 0;
                                foreach (var rawLine in st.Replace("\r", string.Empty).Split('\n'))
                                {
                                    string f = rawLine.Trim();
                                    if (f.Length == 0) continue;
                                    if (kept++ >= 8) break;
                                    sb.Append(" | ").Append(Core.CrashTrace.ShortFrame(f));
                                }
                                Logger.Log(sb.ToString());
                            }
                            try { Patches.StrayBossCardQueuePatch.MarkPlayFaulted(play.Card); } catch { /* 纯显示 */ }
                            // ★ v0.2.1712：既然这一手已经炸了（原版永远不会来收这张卡面），**当场就收**，
                            //   别再等 1.2/1.5 秒冷静期（用户：「超质量体的消失对比其它卡牌还是有延迟」）。
                            try { Patches.StrayBossCardQueuePatch.ClearOurCardsFromPlayContainer("PLAY 结算已炸", 0L); }
                            catch { /* 纯显示 */ }
                        }
                    }
                }
            }
            finally
            {
                // 攻击特效镜像的窗口只包住「这一手」——异常路径也必须关掉，否则会漏到玩家回合
                Patches.BossAttackVfxFacing.End();
                // ★ v0.2.1195：恢复「出牌队列收卡面」（见上面 HoldReap 那段）。
                //   这一手已经结算完（或按同步判据放弃）⇒ 现在让慢车道照常收卡面。
                if (reapHeldHere)
                {
                    try { Patches.StrayBossCardQueuePatch.HoldReap = false; }
                    catch { /* 纯显示 */ }
                }
            }

            try { await Patches.SneakyOnBossAttack.EnsureGrantedAsync(this, play.Card, sneakyBefore, sneakyAmount); }
            catch { /* 忽略：绝不影响出牌 */ }

            // ★★★ v0.2.1249（用户 2026-12-14：「**每当静默猎手打出华丽收场时，将三张小刀加入所有
            //   玩家的弃牌堆**」）：这一手**结算完之后**再塞牌（否则会插进卡牌自己的结算中间）。
            //   只认她打出的 `GRAND_FINALE` + 本场是华丽猎 ⇒ 其它牌 / 其它 Boss 零开销直接返回；
            //   口径与实现见 `GrandFinaleSilentScript.GiveShivsAfterGrandFinaleAsync`。
            try
            {
                await Core.GrandFinaleSilentScript.GiveShivsAfterGrandFinaleAsync(this, SafeEntryOf(play.Card));
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 华丽猎：华丽收场派小刀失败（不影响出牌）: " + e.Message);
            }

            // ★ 2026-11-10（用户：「怎么感觉铸造有问题？」）：把**每一次铸造**和**铸完之后的剑伤**记一行。
            //   君王之剑的伤害 = 10（卡面基础）+ 本场所有铸造之和，用户能直接拿日志对账：
            //   例如 A9 的「淬炼刀刃」升级后铸 12（不是 8）、「大爆炸」铸 5、「击剑指南」战斗开始铸 10。
            try
            {
                int forgedNow = 0;
                try
                {
                    if (play.Card.DynamicVars.TryGetValue("Forge", out var forgeVar) && forgeVar != null)
                        forgedNow = Math.Max(0, (int)Math.Round((double)forgeVar.BaseValue));
                }
                catch { forgedNow = 0; }
                if (forgedNow > 0)
                {
                    string bladeNow = "?";
                    try
                    {
                        foreach (var pile in pcs.AllPiles)
                        {
                            if (pile == null) continue;
                            foreach (var c in pile.Cards)
                            {
                                if (c is not MegaCrit.Sts2.Core.Models.Cards.SovereignBlade) continue;
                                if (c.DynamicVars.TryGetValue("Damage", out var dv) && dv != null)
                                    bladeNow = dv.BaseValue.ToString("0");
                                break;
                            }
                        }
                    }
                    catch { bladeNow = "?"; }
                    Logger.Log($"[CharBoss] 铸造：{play.Card.Id.Entry}（升级={play.Card.IsUpgraded}）铸了 {forgedNow}" +
                               $" ⇒ 君王之剑当前伤害 {bladeNow}（= 卡面 10 + 本场铸造之和）");
                }
            }
            catch { /* 纯诊断 */ }

            // 原版出牌队列会把「怪物打出的牌」当成远程玩家出牌挂一张卡面在屏幕中上方，且没人收走
            // ⇒ 打完之后立刻扫一遍把它藏掉（慢车道 4Hz 只是兜底，见 StrayBossCardQueuePatch）。
            // ★ 2026-11-15（用户：「她打出聚能成刃时，向玩家展示她生成的那一张灭除之刃（要保证段数正确），
            //   用事件机的羽化一样的方法展示」）——
            //   聚能成刃（X 费）打完会在她手里生成一张「灭除之刃」，段数 = 刚才那个 X。
            //   这里照「羽化」的做法用原版预览界面（`BossCardPreview.ShowAsync`）把它亮出来，
            //   牌本身就是带 X 段的那张实体（`WithHitCount(X)` 由观者模组在生成时写死）⇒ 段数天然正确。
#if STS2_111
            // ★ v0.2.680（用户 2026-11-16 第 3/4 条）：这里以前只看「她手牌里有没有灭除之刃」，
            //   而观者模组把生成的那张塞进的是**抽牌堆** ⇒ 一次都没展示过、段数也永远没记上。
            //   现在不管它在哪个堆都找出来：先记段数（后面几回合的剧本牌要用），再亮给玩家看。
            try { NoteWatcherConjuredBlade(play.Card); } catch (Exception e) { Logger.Log("[CharBoss] 灭除之刃展示失败: " + e.Message); }
            // Ω观：打完「阿尔法」/「贝塔」⇒ 把生成的贝塔 / 欧米伽用原版预览界面亮一下（用户 2026-11-16）
                        try { Core.WatcherOmegaMechanics.NoteGeneratedAsync(this, play.Card); } catch { /* 纯展示 */ }
            // ★ v0.2.764（用户 2026-11-18）：「净化+」打完就把它点名的那些牌**真的消耗掉**。
            try { Core.BossPurify.Handle(this, play.Card); } catch { /* 纯记账 */ }
            // ★ v0.2.768（用户 2026-11-18）：①「节制」按她自己打出的牌计数（Power 钩子在她身上不派发）；
            //   ② 玩家本回合打过攻击牌 ⇒ 她这记「不惧妖邪」让她进入平静（第 4 回合那条）。
            try
            {
                var temperCtx = ctx;
                string entryNow = string.Empty;
                try { entryNow = play.Card?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    Powers.BossTemperancePower.NoteCardPlayedAsync(temperCtx, this, play.Card));
                // ★ v0.2.1127：**对面**的红蓝观也要数这一张（恐惧模式 + 竞技场）
                // ★ v0.2.1131：**不再**数进红蓝观的「节制」（用户：「你搞反了」）—— 竞技场里对方 Boss 的牌改由
                //   `BossTimeWarpPower.AfterCardPlayed` 数进她身上的「时间扭曲」。
                if (Monsters.CharBossMonster.WatcherIdIs(entryNow, "FEAR_NO_EVIL") && Shadow != null
                    && !Core.WatcherCards.InCalm(Shadow))
                {
                    if (Core.PlayerAttackWatch.Flag)
                    {
                        _ = Core.WatcherCards.EnterCalmAsync(Shadow);
                        Logger.Log("[CharBoss] 不惧妖邪：玩家本回合打过攻击牌 ⇒ 她进入「平静」");
                    }
                    else if (Creature?.GetPower<Powers.WatcherFearNoEvilAimPower>()?.PlayerAttacked == true)
                    {
                        // 主路径走 `WatcherOmegaMechanics` 的 OnPlay 后缀（它读 buff 上的 `PlayerAttacked`），
                        // 这里只补一条日志让「到底是谁没触发」一眼可查（用户 2026-11-19 第 2 条）。
                        Logger.Log("[CharBoss] 不惧妖邪：buff 上记着「被锁玩家打过攻击牌」" +
                                   "⇒ 平静交给 OnPlay 后缀结算（这条路径没有 PlayerAttackWatch 标记）");
                    }
                    else
                    {
                        Logger.Log("[CharBoss] 不惧妖邪：本回合没有检测到「被锁玩家打出攻击牌」" +
                                   "（PlayerAttackWatch 标记=False、buff 上的 PlayerAttacked=False）⇒ 不进平静");
                    }
                }
            }
            catch { /* 忽略 */ }
#endif
            try { Patches.StrayBossCardQueuePatch.Reap(); } catch { /* 忽略 */ }
        }
        finally
        {
            // ★ v0.2.1190：超时那条路已经把「减计数」交给 playTask 的续延了 ⇒ 这里不能重复减。
            if (!depthReleased)
            {
                Patches.HittableEnemiesSidePatch.BossActingDepth--;
                if (playerSideBoss && Patches.HittableEnemiesSidePatch.PlayerSideBossDepth > 0)
                    Patches.HittableEnemiesSidePatch.PlayerSideBossDepth--;
                if (multiTargetCard && Patches.HittableEnemiesSidePatch.MultiTargetCardDepth > 0)
                    Patches.HittableEnemiesSidePatch.MultiTargetCardDepth--;
            }
            DrawBlockEntry = null;      // 出牌结束就撤掉（只影响这一次出牌里的抽牌）
            PopPlayingEntry();   // 出牌结束就撤掉（印牌拦截只看这一次出牌；栈式，只弹自己这层）
            // 「原始力量」的第二半：巨石的真伤落定后，被砸的玩家各抽 1 张
            try
            {
                if (rockHpBefore != null)
                {
                    foreach (var kv in rockHpBefore)
                    {
                        var victim = kv.Key;
                        int lost = kv.Value - (victim?.CurrentHp ?? kv.Value);
                        if (lost <= 0) continue;
                        if (victim?.Player == null) continue;
                        _ = MegaCrit.Sts2.Core.Commands.CardCmd.DiscardAndDraw(
                                new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                                new System.Collections.Generic.List<MegaCrit.Sts2.Core.Models.CardModel>(), 1);
                        Logger.Log($"[CharBoss] 原始力量：巨石对 {victim.Name} 造成 {lost} 点未被格挡伤害 → 该玩家抽 1 张牌");
                    }
                }
            }
            catch (Exception ex) { Logger.Log("[CharBoss] 原始力量抽牌失败: " + ex.Message); }
            if (handBeforePlay != null && Shadow != null)
            {
                try { BossPotions.KeepScriptedHand(Shadow, handBeforePlay, $"{play.Card.Id.Entry} "); }
                catch (Exception e) { Logger.Log("[CharBoss] 把抽到的牌放回牌堆失败: " + e.Message); }
            }
        }
        // 「眼部攻击」buff 的结算：**牌已经打完**（AutoPlay 已返回）之后才补 1 层虚弱。
        // ⚠ 不能放在 `AfterCardPlayed` 钩子里 await —— 那样牌会停在半空（用户 2026-10-27 实测）。
        try
        {
            if (SafeEntryOf(play.Card) == "GO_FOR_THE_EYES")
            {
                var aim = Creature?.GetPower<Powers.GoForTheEyesAimPower>();
                if (aim != null && aim.PlayerAttackHit && target != null && target.IsAlive)
                {
                    await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<
                        MegaCrit.Sts2.Core.Models.Powers.WeakPower>(ctx, target, 1m, Creature, play.Card);
                    Logger.Log("[CharBoss] 眼部攻击 buff：玩家这回合用攻击牌打到了她 → " +
                               $"她这记眼部攻击补上 1 层虚弱（目标 {target.Name}）");
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 眼部攻击 buff 结算失败: " + e.Message); }

        // ★★★ v0.2.1789（用户 2026-12-31：「加强抉择储：他的震荡波同样会施加脆弱（普通和恐惧都有）」）：
        //   特殊效果「指导」新增一句 —— 剧本里她自己打出的那张震荡波（第 12 / 13 回合）打完，
        //   按牌面 `Power` 变量（未升级 3 / 升级 5）给所有真人玩家补一层 `FrailPower`。
        //   （「抉择」挑出来的那张走 `RunChoiceFollowUpsAsync` 第 ③ 步，见 CharBossMonster.Choice.cs。）
        try
        {
            if (SafeEntryOf(play.Card) == "SHOCKWAVE" && Core.ChoiceRegent.IsChoiceBoss(this))
                await ApplyShockwaveFrailAsync(ctx, play.Card, "剧本里打出的震荡波");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 指导：震荡波补脆弱失败: " + e.Message); }

        // ★ v0.2.338（用户 2026-11-03 的三层「事件机」）：两个「剧本点名」的效果要在**牌打完之后**补结算
        //   —— 它们都要动她的手牌/抽牌堆，而 `CardCmd.AutoPlay` 已经返回、原版那半已经被拦掉了：
        //   · 「万物一心」：原版 Filter 被关（BossAllForOneFilterPatch）⇒ 按剧本名单搬回 0 费攻击牌，
        //     并且每搬回一张就给**所有单位** +1 力量（特殊效果「一心化万」）；
        //   · 「羽化」：原版随机印牌被拦 ⇒ 把剧本点名的 3 张 0 费攻击牌印进抽牌堆，并摆出来给玩家看一眼。
        // 「一心化万」：这一手牌（全息影像这类）可能把牌从弃牌堆捞回手牌 ⇒ 每张给她/玩家 +1 力量。
        // 记账在 BossDiscardToHandStrengthPatch（它只 ++），这里在**同一个 await 链**里结算，
        // 不再从补丁里另起异步链（那会让她的回合卡住，用户 2026-11-03 报的「没法结束回合」）。
        try
        {
            int pendingReturn = PendingReturnStrength;
            // ★ 2026-11-05（用户实测：一层「电球机」打全息影像也给所有单位加力量）：
            //   这段结算属于**事件机专属**的特殊效果「一心化万」，以前却无条件执行 ⇒
            //   任何 Boss 只要有一张牌把弃牌堆的牌捞回手牌（电球机第 5 回合的全息影像）都会误触发。
            //   现在必须她身上真的有 `BossAllForOnePower` 才结算；没有就把池子清零。
            bool hasOneForAll = false;
            try { hasOneForAll = Creature?.GetPower<Powers.BossAllForOnePower>() != null; } catch { hasOneForAll = false; }
            if (!hasOneForAll) PendingReturnStrength = 0;
            if (pendingReturn > 0 && hasOneForAll)
            {
                PendingReturnStrength = 0;
                await Core.EventMachineMechanics.GrantStrengthToAllUnitsAsync(this, ctx, play.Card, pendingReturn);
                Logger.Log($"[CharBoss] 一心化万：本手共 {pendingReturn} 张从弃牌堆回到手牌 ⇒ 所有单位各 +{pendingReturn} 力量");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 一心化万（弃牌堆→手牌）结算失败: " + e.Message); }

        try
        {
            string specialEntry = SafeEntryOf(play.Card);
            if (specialEntry == "ALL_FOR_ONE")
                await Core.EventMachineMechanics.AllForOneReturnsAsync(this, ctx, play.Card);
            else if (specialEntry == "METAMORPHOSIS")
                await Core.EventMachineMechanics.MetamorphosisPrintsAsync(this, ctx, play.Card);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 事件机特殊结算失败: " + e); }

        // AutoPlay 既不扣能量也不扣星星，都得自己记账（扣完再由 PlayerCombatState 广播事件）
        // ★ 2026-11-06（用户：「凡是自动打出的牌都不应该被『预借时间』计算，它说的是『花费 10 能量』」）：
        //   判据从「在消耗牌堆里」推广成「**不是从手牌打出的**」—— 消耗牌堆复燃的「轰击」、
        //   从抽牌堆/弃牌堆被自动打出的牌全都不花她的能量 ⇒ 不扣能量、也不往战斗历史里记
        //   `EnergySpentEntry`（骨妹的「预借时间」正是读这条历史，之前把轰击也算进去了）。
        bool autoPlayedFromPile = false;
        string pileName = "?";
        try
        {
            var pileObj = play.Card?.Pile;
            var pileType = pileObj?.Type ?? MegaCrit.Sts2.Core.Entities.Cards.PileType.Hand;
            pileName = pileObj == null ? "null" : pileType.ToString();
            // ★★★ v0.2.1782（用户 2026-12-31：「抉择储第一回合选择天际钻头显示 8×12、实际 8×16…
            //   那三张牌都确实是 1 费」）：日志实证 `done CHILD_OF_THE_STARS / VENERATE` 打完
            //   `energy=` 还是 3（**这 1 费没扣**），只有 `ROYALTIES` 从 3 掉到 2 ⇒ 出牌时这两张被当成
            //   「不是从手牌/出牌堆打出的」⇒ 命中了下面 `fromExhaust` 的**免费**分支（免扣能量）。
            //   免扣的本意只有一条：**消耗牌堆复燃**（`PileType.Exhaust`）打出的牌不花能量。
            //   现在收窄成只认 Exhaust —— 其它来源（手牌 / 出牌堆 / 选择里被摆出来打 / 别的）一律照费用扣。
            //   （用 ToString 比较，避免这个枚举在 0.111/0.113/0.115 里名字有出入而编译不过。）
            autoPlayedFromPile = string.Equals(pileType.ToString(), "Exhaust", StringComparison.Ordinal);
        }
        catch { autoPlayedFromPile = false; }
        bool fromExhaust = autoPlayedFromPile;   // 变量名沿用，语义已推广
        // ★ v0.2.1195：`LoseEnergy` 自己会把负数夹成 0（见 docs/plans/boss-soul-bone.md §反编译），
        //   所以「剧本预算 > 实际能量」时她最多把这回合的能量花光，不会出现负能量。
        // ★ v0.2.1389（用户）：「他用 X 牌消耗完冰淇淋积攒的费用后，为什么下回合还是有冰淇淋积攒的费用？」
        //   X 费牌的**原版语义**就是「把本回合剩余能量全部花光」（`CardCmd.AutoPlay` 里 `CapturedXValue = pcs.Energy`）。
        //    而 `play.Cost` 是**规划期**算出来的那个 X —— 中途重算过计划、或者能量被别的东西改过时，
        //    它可能比当前真实剩余能量小 ⇒ 只按 `play.Cost` 扣的话，剩下那部分就被冰淇淋带到下回合去了。
        //    现在对 X 费牌直接把**当前剩余能量**全部扣掉。
        int spendEnergy = play.Cost;
        try
        {
            if (Core.BossScriptPlanner.IsXCost(play.Card)) spendEnergy = Math.Max(spendEnergy, Math.Max(0, pcs.Energy));
        }
        catch { /* 读不到就按规划值扣 */ }
        // ★ v0.2.1784：一行「能量结算」探针 —— 段数/余费对不上时（用户 2026-12-31 的抉择储天际钻头）
        //   必须能一眼看出是「哪张牌没扣费」还是「回合开始能量本来就多 1 点」。
        if (true)
        {
            try
            {
                Logger.Log($"[CharBoss] 能量结算 {play.Card.Id.Entry}：牌堆={pileName} 剧本费={play.Cost} " +
                           $"实扣={spendEnergy} 免扣(消耗堆)={fromExhaust} 扣前={pcs.Energy}");
            }
            catch { /* 只是探针 */ }
        }
        if (!fromExhaust && spendEnergy > 0)
        {
            pcs.LoseEnergy(spendEnergy);
            ScriptEnergyPaid += spendEnergy;   // ★ v0.2.1729：这一笔真的从 pcs.Energy 里扣了（见字段注释）
        }
        // ⚠ 还要往**战斗历史**里补一条 `EnergySpentEntry`：原版是玩家真的付钱时记的，
        //   而我们走 `CardCmd.AutoPlay` 从不经过那条路径。读这条历史的牌会因此算错 ——
        //   实测：螺旋钻击（`HelixDrill`）的命中数 = 本回合已花费的能量之和 ⇒ 少了这条就恒为 0 段，
        //   打出去一点伤害都没有（用户 2026-10-24：「螺旋钻机没有正确打出，并且没有被视为多段」）。
        if (!fromExhaust && spendEnergy > 0)   // ★ 消耗牌堆免费复燃打出的牌不算「花了能量」；X 费按真实花掉多少记（v0.2.1391）
        {
            try
            {
                MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.History?
                    .EnergySpent(CombatState, spendEnergy, Shadow);
            }
            catch (Exception e) { Logger.Log("[CharBoss] 记录花费能量失败: " + e.Message); }
        }
        if (play.StarCost > 0)
        {
            // ★ v0.2.1195：星也一样「照剧本扣」，但**扣到 0 为止**（不赌 `LoseStars` 自己夹不夹负数）。
            //   正常的「星够」那一支算出来和以前一模一样（min(预算, 实际) = 预算）。
            int starPay = play.StarCost;
            try { starPay = Math.Min(play.StarCost, Math.Max(0, pcs.Stars)); } catch { starPay = play.StarCost; }
            if (starPay > 0) pcs.LoseStars(starPay);
            // 黑洞：**花星这一刻**也要对真人玩家结算（原版 AfterCardPlayed 那条对影子玩家会按
            // HittableEnemies 解析成敌方阵营 ⇒ 打到自己/友方，玩家这边看不到伤害；用户 2026-10-28 实测）
            try
            {
                int bhSpend = 0;
                try { bhSpend = Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.BlackHolePower>() ?? 0; }
                catch { bhSpend = 0; }
                if (bhSpend > 0)
                {
                    var bhVictims = new System.Collections.Generic.List<MegaCrit.Sts2.Core.Entities.Creatures.Creature>();
                    foreach (var real in BossLockOn.RealPlayers(CombatState))
                    {
                        if (real?.Creature == null || !real.Creature.IsAlive) continue;
                        bhVictims.Add(real.Creature);
                    }
                    if (bhVictims.Count > 0)
                    {
                        await MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                            ctx ?? new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext(),
                            bhVictims, bhSpend, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, Creature);
                        Logger.Log($"[CharBoss] 黑洞：花星 {play.StarCost} → 对 {bhVictims.Count} 名玩家各 {bhSpend} 点（无来源）");
                    }
                }
            }
            catch { /* 忽略 */ }

            // 「迷你储君」(MiniRegent)：**每回合第一次花费辉星时 +1 力量**。
            // 原版靠 <c>Hook.AfterStarsSpent(combat, amount, spender)</c> 派发，而影子 Player
            // 不在 CombatState.Players 里 ⇒ 这条事件永远不落到他身上（用户实测：迷你储君不给力量）。
            // 这里手动替影子玩家广播一次：MiniRegent.AfterStarsSpent 内部有
            // `spender == Owner && !UsedThisTurn` 守卫，所以只会给这一件的持有人加、且每回合只加一次
            //（UsedThisTurn 由 MiniRegent.BeforeSideTurnStart 每回合重置）。
            try { await MegaCrit.Sts2.Core.Hooks.Hook.AfterStarsSpent(CombatState, play.StarCost, Shadow); }
            catch (Exception e) { Logger.Log("[CharBoss] 花费辉星事件失败: " + e.Message); }
        }

        // 这一回合已打出的攻击牌张数（小刀也是攻击牌）—— 终结技的段数靠它，
        // 不然出牌期重算会把"已经打掉的那些"算丢，显示成 9×1（用户实测：段数不对、实际伤害对）。
        try { if (play.Card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) AttacksPlayed++; }
        catch { /* 忽略 */ }

        // 「复制药水 / 爆发」的**重复打出由原版自己完成**（见上面那段注释），这里不再做任何重放。

        // 爪击（Claw）：原版把「本场所有爪击 +Increase 伤害」记在**每张爪击卡实例**上
        // （反编译 `Claw.OnPlay`：`foreach (AllCards.OfType<Claw>()) c.BuffFromClawPlay(Increase)`），
        // 而我们的手牌每回合都是**新建**的卡实例 ⇒ 成长每回合清零
        // （用户 2026-10-24：「爪击的伤害似乎没有正常增加」）。
        // 这里把成长记在 Boss 身上，新建手牌时一次性补上（见 `ClawBonus` 与 BossScriptRunner.BuildHand）。
        try
        {
            if (play.Card.Id.Entry == "CLAW")
            {
                int inc = 0;
                try { inc = (int)Math.Round((double)play.Card.DynamicVars["Increase"].BaseValue); }
                catch { inc = 2; }
                ClawBonus += Math.Max(0, inc);
                Logger.Log($"[CharBoss] 爪击成长：+{inc} ⇒ 本场累计 +{ClawBonus}（新造的爪击会带上这个数）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 记录爪击成长失败: " + e.Message); }

        // 「一心化万」：原版把它挂在**所有玩家**身上，她打出来时该挂给**所有 Boss**
        //（用户 2026-10-24：「物理机多人时的一心化万会给所有玩家而非所有boss提供效果」）。
        try
        {
            // ★ 2026-11-05：**万物一心用的是 1 代老卡 `AllForOne`**（两版都有）；
//   `OneForAll` 是 111 才新增的另一张牌，只在 111 上才需要做「把 power 从玩家改挂到 Boss」这一步。
            if (play.Card.Id.Entry == "ONE_FOR_ALL") await RetargetOneForAll(ctx, play.Card);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 一心化万改挂失败: " + e.Message); }
        // 灵魂风暴的伤害 = 消耗牌堆里每张灵魂 +4（反编译确认 `SoulStorm` 的 multiplier 数 `ExhaustPile` 里的 `Soul`），
        // 而「灵魂」带 `CardKeyword.Exhaust` ⇒ 她本回合打出几张灵魂，消耗牌堆就多几张。
        // 牌已经结算完（上面 await 返回）⇒ 这时候撤预补是安全的：真实值已经涨了，「增加多少撤多少」。
        try
        {
            if (play.Card.Id.Entry == "SOUL")
            {
                SoulsPlayedThisTurn++;
                WithdrawSoulCompensation(1);
            }
        }
        catch { /* 忽略 */ }
        // 「烙印」这类自己加力量的牌：意图里已把这回合**将要**拿到的力量提前补进攻击预览了，
        // 这里真的到账后就把预补撤掉（用户 2026-10-23：加力量后要撤回来）。
        try
        {
            int strGain = BossDamagePredictor.StrengthGainOfPlanned(play.Card, this);
            // 这张牌自己掉血 ⇒ 「撕裂」也已经真的给了力量（用户 2026-10-28：预览要算上这笔，
            // 真的到账后同样要撤回，否则后面的意图会一路叠加）。
            int ruptureGain = 0;
            if (BossDamagePredictor.LosesHp(play.Card))
            {
                try { ruptureGain = Math.Max(0, Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.RupturePower>() ?? 0); }
                catch { ruptureGain = 0; }
            }
            strGain += ruptureGain;
            if (strGain > 0)
            {
                PlannedStrengthGainedThisTurn += strGain;
                Logger.Log($"[CharBoss] {play.Card.Id.Entry} 给了 {strGain} 力量" +
                           (ruptureGain > 0 ? $"（其中撕裂 {ruptureGain}）" : string.Empty) + " → " +
                           $"撤掉意图里预补的同量（本回合已到账 {PlannedStrengthGainedThisTurn}）");
            }
        }
        catch { /* 忽略 */ }
        // 「出击」的伤害吃奥斯提生命：这回合真的加了多少生命要记下来，
        // 并把意图里提前补的那份**按同样的量**撤掉（召唤牌 + 灵魂×吞噬生命）。
        try
        {
            int hpGain = BossDamagePredictor.OstyHpGainOf(play.Card, this);
            if (hpGain > 0)
            {
                OstyHpGainedThisTurn += hpGain;
                WithdrawOstyCompensation(hpGain);
            }
        }
        catch { /* 忽略 */ }
        // 「充电」：下回合 +1 能量（原版那套能量重置对影子玩家不生效，自己记账）
        if (IsChargeBattery(play.Card)) NextTurnEnergyBonus += 1;
                    // 「祭品」这类**立刻回能**的牌：影子玩家的能量原版不加（只加到真 Player 上），
            // 规划期却按牌面 Energy 记了账 ⇒ 出现「意图里有、实际没费打不出」（用户 2026-10-28 实测）。
            // 这里在出牌结束后把牌面的 Energy 变量真实补进 pcs.Energy（下回合类由 PendingNextTurnEnergyCredit 负责）。
            try
            {
                decimal gainE = 0m;
                try { if (play.Card.DynamicVars.TryGetValue("Energy", out var ev) && ev != null) gainE = ev.BaseValue; }
                catch { gainE = 0m; }
                int addE = (int)Math.Round((double)gainE);
                // ★ v0.2.680（用户 2026-11-16：「你别给她补，用她原版的加费就行」）：
                //   观者的牌**自己就会给影子玩家加能量**（反编译 `WatcherMod.WatcherMiracle.OnPlay` =
                //   `PlayerCmd.GainEnergy(DynamicVars.Energy.BaseValue, Owner)`，Owner 就是影子玩家），
                //   这里再补一笔就是双份 —— 实测日志 `WATCHER_MIRACLE 回能 +1 → 本回合能量 4`（2 + 2）。
                //   所以只对观者这只 Boss 关掉这笔补偿；其它 Boss 的行为一个字节都不动。
                bool compensationNeeded = Def.Key != "WATCHER_DIVINITY";
                if (addE > 0 && compensationNeeded && !Core.BossScriptPlanner.DeferredEnergyCard(play.Card))
                {
                    pcs.Energy += addE;
                    Logger.Log($"[CharBoss] {play.Card.Id.Entry} 回能 +{addE} → 本回合能量 {pcs.Energy}");
                }
            }
            catch { /* 忽略 */ }

        Logger.Log($"[CharBoss] done {play.Card.Id.Entry}: bossHp={Creature.CurrentHp} " +
                   $"block={Creature.Block} energy={pcs.Energy} stars={pcs.Stars} " +
                   $"orbs=[{CharacterBosses.UI.BossOrbDisplay.DescribeOrbs(this)}]");

        // 「彗星」：她生成的碎屑要改判给玩家的弃牌堆。
        // 必须在**牌真的结算完**之后搬（生成发生在牌的效果里），而且要 await —— 异步并发搬牌会把
        // 牌堆状态搞坏（用户实测：之后玩家洗不了牌）。
        await CharacterBosses.Patches.CometDebrisRedirect.RedirectDebrisToPlayers(this);
        // 特殊效果「偏差认知」：每打一张牌就对账一次（暴涨 +2 力量 → 集中也 +2）
        await Powers.DeviationPower.ReconcileFor(this);
        // 打出去的牌要从计划里摘掉：球的「待激发」高亮是用计划重新模拟出来的，
        // 留着已打出的牌会让它去激发「下一颗」球，于是那颗球被误标成待激发（用户实测）。
        Plan.Remove(play);

        // 打出去的刀必须离开手牌（AutoPlay 之后它可能还躺在手牌数据里）
        if (ShivPlays.IsShiv(play.Card))
        {
            try
            {
                if (pcs.Hand.Cards.Any(c => ReferenceEquals(c, play.Card)))
                {
                    pcs.Hand.RemoveInternal(play.Card, true);
                    pcs.DiscardPile.AddInternal(play.Card, -1, true);
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 小刀移出手牌失败: " + e.Message); }
        }

        // 「能量汲取」：恢复它的升级数量，然后按**固定表**升级（不是随机），并把升到的牌展示出来。
        // 只展示、不写入任何牌堆（用户要求：别塞进玩家弃牌堆）。
        if (isDrainPower)
        {
            try { if (drainCardsVar != null) drainCardsVar.BaseValue = savedDrainCards; } catch { }

            int want = (int)Math.Max(0m, savedDrainCards);
            var upgraded = UpgradeDrainTargets(pcs, want);

            // 展示交给**原版「怪物往你牌堆里塞牌」那套**（BiiigHug 塞煤灰）：
            //   `CardPileCmd.AddGeneratedCardToCombat(copy, PileType.Discard, 本地玩家)`
            //   → 原版把牌居中展示、再飞进**玩家弃牌堆**；随后 `CardCmd.Preview` 补一次居中展示。
            // ⚠ 用户要求：**她的牌不能留在玩家弃牌堆** ⇒ 塞进去的是「归本地玩家的副本」，
            //   展示完立刻从弃牌堆里静默摘掉，玩家自己的牌堆内容一件不多。
            // 展示：**原版 `CardCmd.Preview(多张, …)`** —— 牌会并排一起出现（用户要求"两张一起"）。
            //   · 副本仍是 `CombatState.CreateCard(canonical, 本地玩家)`（`ToMutable()` 的孤儿模型会被原版拒绝，
            //     而 `CreateCard` 已设好 Owner，**不要再写 copy.Owner**）；
            //   · 原版要求 `card.Pile != null` 才肯展示 ⇒ 先**静默**塞进本地玩家弃牌堆，展示完再 `RemoveFromCombat`；
            //   · 「飞进弃牌堆」那段动画用 `SuppressPreviewFlyPatch` 掐掉（副本登记过就不生成 NCardFlyVfx，
            //     牌展示完原地消失）——「飘向 Boss」做不到，因为飞行目标是"牌主"，而牌主必须是本地玩家。
            try
            {
                var local = LocalRealPlayer();
                var pcsLocal = local?.PlayerCombatState;
                var combatState = local?.Creature?.CombatState;
                if (local == null || pcsLocal == null || combatState == null)
                {
                    Logger.Log("[CharBoss] 能量汲取：取不到本地真人玩家 ⇒ 无法展示（跳过）");
                }
                else
                {
                    var copies = new List<MegaCrit.Sts2.Core.Models.CardModel>();
                    foreach (var shown in upgraded)
                    {
                        MegaCrit.Sts2.Core.Models.CardModel? copy = null;
                        try
                        {
                            var canonical = MegaCrit.Sts2.Core.Models.ModelDb
                                .GetById<MegaCrit.Sts2.Core.Models.CardModel>(shown.Id);
                            copy = combatState.CreateCard(canonical, local);
                            if (copy == null) continue;

                            // 展示的是**升级后**的样子
                            try { if (!copy.IsUpgraded) copy.UpgradeInternal(); } catch { /* 忽略 */ }

                            pcsLocal.DiscardPile.AddInternal(copy, -1, true);   // 静默进堆（只为过原版的 Pile 检查）
                            Patches.SuppressPreviewFlyPatch.Suppress(copy);      // 掐掉飞行动画
                            copies.Add(copy);
                        }
                        catch (Exception e)
                        {
                            Logger.Log($"[CharBoss] 能量汲取：造展示副本失败（{SafeEntryOf(shown)}）: " + e);
                        }
                    }

                    if (copies.Count > 0)
                    {
                        MegaCrit.Sts2.Core.Commands.CardCmd.Preview(
                            copies, 1.4f, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.HorizontalLayout);
                        await Cmd.Wait(1.8f);
                        Logger.Log($"[CharBoss] 能量汲取：已展示 {copies.Count} 张升级牌（并排显示，无飞行动画）");
                    }

                    // 收尾：副本不留在玩家弃牌堆里（用户要求）
                    foreach (var copy in copies)
                    {
                        try
                        {
                            Patches.SuppressPreviewFlyPatch.Release(copy);
                            await MegaCrit.Sts2.Core.Commands.CardPileCmd.RemoveFromCombat(copy, true);
                        }
                        catch (Exception e)
                        {
                            Logger.Log("[CharBoss] 能量汲取：摘掉展示副本失败: " + e.Message);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 能量汲取：展示升级牌失败: " + e);
            }

            var names = new List<string>();
            foreach (var card in upgraded) names.Add(SafeEntryOf(card));
            Logger.Log($"[CharBoss] 能量汲取：按固定顺序升级了 {upgraded.Count} 张（{string.Join(",", names)}）");
        }

        // 打完一张牌：按**真实当前力量 + 已真实获得的成长**重算剩下每张牌的意图。
        // 手里剑每 3 张攻击 +1 力量是在 AutoPlay 里通过遗物钩子**异步**加的 ⇒ 先等一拍再读，
        // 否则读到的仍是旧力量，补正会多留 1 点（用户实测：触发手里剑后那张牌的意图还残留 +1）。
        await Cmd.CustomScaledWait(0.05f, 0.12f);

        // ★ v0.2.450（联机不同步）：**这张牌有没有消耗牌 ⇒「卡戎之灰」的 3 点群伤**必须在
        //   **这张牌真正打完之后的这个同步点**结算。以前它是 `Hook.AfterCardExhausted`（void 钩子）
        //   postfix 里的 `_ = RunCharonsAshesAsync(...)` —— fire-and-forget 的任务会**跨过**
        //   回合结束的校验和：房主赶在 `After enemy turn end` 之前落地、客人没有（玩家 2026-11-06 的
        //   诊断包里两名玩家恰好各差 7 点 = 速行者 4 + 卡戎之灰 3，见 docs/plans/desync-2026-11-06-review.md）。
        //   现在改成「钩子里只登记、这里 await 结算」，两端必然落在同一个代码点。
        try { await CharacterBosses.Patches.BossRelicHookBridge.FlushPendingAsync(this); }
        catch (Exception e) { Logger.Log("[CharBoss] 卡戎之灰结算失败（忽略）: " + e.Message); }

        BladesGrowth.RecomputeAll(this, Plan, planTime: false);

        CharacterBosses.UI.BossHandUi.RefreshForce(this);   // 意图重算过 → 整排重建
    }

    /// <summary>
    /// 「能量汲取」的**固定**升级顺序（用户设计，不是随机）。
    ///
    /// 用户 2026-10-24 改后的顺序：第 1 次 鞭打 + 死亡之门；第 2 次 死亡使者 + **碎骨**；
    /// 第 3 次 荒疫打击 + 无处可逃（**进阶 9 跳过**，那时这两张本来就是升级版）；
    /// **第 4～7 次各升一对「打击+防御」**（卡组里正好 4 对）。
    /// 尖塔的牌只能升级一次 ⇒ 第 8 次起就没有可升的了，能量汲取什么也不升（不会重复升级）。
    /// ★ 0.115（2026-12-11）：`SOW`（播种）涨到 2 费、剧本换成 `BONE_SHARDS`（碎骨，仍是 1 费）
    ///   ⇒ 这里的牌名跟着换成 `BONE_SHARDS`，否则第 4 次能量汲取会升级一张她卡组里已经不存在的牌。
    /// </summary>
    private static readonly string[][] DrainUpgradeOrder =
    {
        // ★ 2026-11-07 用户订正（原顺序不对，而且漏了「出击 / 护卫」这一对）：
        //   鞭打+死亡之门 → 无处可逃+荒疫打击（进阶 9 及以上跳过，因为战斗开始就升过了）
        //   → 出击+护卫 → 碎骨+死亡使者 → 之后每次升级一对「打击+防御」。
        new[] { "SCOURGE", "DEATHS_DOOR" },                     // 第 1 次：鞭打、死亡之门
        new[] { "NO_ESCAPE", "BLIGHT_STRIKE" },                 // 第 2 次：无处可逃、荒疫打击（进阶 9 跳过）
        new[] { "UNLEASH", "BODYGUARD" },                       // 第 3 次：出击、护卫
        new[] { "BONE_SHARDS", "DEATHBRINGER" },                // 第 4 次：碎骨、死亡使者（0.115 起由播种换成碎骨）
        new[] { "STRIKE_NECROBINDER", "DEFEND_NECROBINDER" },   // 第 5 次
        new[] { "STRIKE_NECROBINDER", "DEFEND_NECROBINDER" },   // 第 6 次
        new[] { "STRIKE_NECROBINDER", "DEFEND_NECROBINDER" },   // 第 7 次
        new[] { "STRIKE_NECROBINDER", "DEFEND_NECROBINDER" },   // 第 8 次
    };

    /// <summary>
    /// **第三幕（根除骨）**的「能量汲取」升级顺序（第 4 次之后不再升级）。
    ///
    /// ★ 2026-12-11：0.115 把「恐惧」从攻击牌改成技能牌（7 伤 + 1 易伤 ⇒ 纯 2 层易伤，升级 3 层），
    /// 用户据此重排了根除骨的整条意图链，并给出**只给 115 用**的新升级顺序：
    /// 违逆+飞溅 → 吸引仇恨+戳击 → 根除+重压 → 出击+洁净（第 4 次；洁净与出击一开始都是**未升级**的，
    /// 在这一刻才变成升级版 —— 用户原话「之后才变成升级的而不再是一开始就是升级的」）。
    /// ★ 2026-12-11 后半：用户把「恐惧」换成「飞溅 + 刺杀」⇒ 顺序**回调**成
    /// 违逆+飞溅 → 吸引仇恨+戳击 → 根除+重压（第 4 次「出击+洁净」保留）；
    /// 并且飞溅升级后，它印出来的「刺杀」也要跟着升级（见 <see cref="UpgradeDrainTargets"/>）。
    /// 113 及更早仍用旧顺序：违逆+吸引仇恨 → 恐惧+戳击 → 根除+重压 → 出击。
    /// </summary>
    private static readonly string[][] DrainUpgradeOrderAct3 =
    {
#if STS2_115
        // ★ v0.2.1263（用户：「能量汲取不应该第一次就升级飞溅，升级顺序已经回调了」）：
        //   115 把「恐惧」换成「飞溅 + 刺杀」只是**换了牌**，升级顺序应当回到 113 那一条
        //   （违逆+吸引仇恨 → 恐惧位+戳击 → 根除+重压 → 出击），「飞溅」占的是原来「恐惧」的位置
        //   ⇒ 第 1 次升级 违逆 + **吸引仇恨**，第 2 次才带 飞溅 + 戳击。
        new[] { "DEFY", "PULL_AGGRO" },        // 第 1 次：违逆、吸引仇恨
        new[] { "SPLASH", "POKE" },            // 第 2 次：飞溅（原「恐惧」位）、戳击
        new[] { "ERADICATE", "FLATTEN" },      // 第 3 次：根除、重压
        new[] { "UNLEASH", "CLEANSE" },        // 第 4 次：出击、洁净
#else
        new[] { "DEFY", "PULL_AGGRO" },        // 第 1 次：违逆、吸引仇恨
        new[] { "FEAR", "POKE" },              // 第 2 次：恐惧、戳击
        new[] { "ERADICATE", "FLATTEN" },      // 第 3 次：根除、重压
        new[] { "UNLEASH" },                   // 第 4 次：出击
#endif
    };

    /// <summary>当前进阶下实际生效的升级顺序（进阶 9 去掉「无处可逃+荒疫打击」那一对）。</summary>
    private List<string[]> EffectiveDrainOrder()
    {
        // 第三幕（根除骨）用上面那张专用表 —— 她第一幕那张表里的牌（鞭打/死亡使者…）第三幕卡组完全没有，
        // 之前第三幕一张都匹配不上，能量汲取打完什么也不显示、也不升级（用户实测）。
        if (ActIndex + 1 >= 3)
        {
            var act3 = new List<string[]>(DrainUpgradeOrderAct3);

            // 多人换牌 A2：「吸引仇恨」被换成「骸骨军团」⇒ 它所在的那一组也跟着换
            //（用户要求：`{ "DEFY", "PULL_AGGRO" }` → `{ "DEFY", "LEGION_OF_BONE" }`）。
            // ★ 2026-12-11：115 的升级顺序里「吸引仇恨」从第 1 组挪到了第 2 组
            // ⇒ 这里改成**按牌找组**，不再硬编码下标（113 是第 1 组、115 是第 2 组）。
            // 单人局 IsSwapped 恒为 false，这一段不会改任何东西。
            if (CharacterBosses.Core.MultiplayerCardSwap.IsSwapped(
                    typeof(MegaCrit.Sts2.Core.Models.Cards.PullAggro), this))
            {
                for (int i = 0; i < act3.Count; i++)
                {
                    int at = Array.IndexOf(act3[i], "PULL_AGGRO");
                    if (at < 0) continue;
                    var swapped = (string[])act3[i].Clone();
                    swapped[at] = "LEGION_OF_BONE";
                    act3[i] = swapped;
                    Logger.Log($"[CharBoss] 多人换牌：能量汲取第 {i + 1} 组改为 " + string.Join(" + ", swapped));
                }
            }
            return act3;
        }

        var list = new List<string[]>();
        // 「进阶 9 跳过无处可逃那一对」只对**第一幕（灾厄骨）**成立：
        // 用户 2026-10-24 把「厄运之衣 / 友谊 / 无处可逃 / 荒疫打击」的进阶升级从「所有幕」收窄成
        // 「只有第一幕」，所以第二幕（灵魂骨，用的也是这张表）那两张**没有**预升级，
        // 不能再跳 —— 否则它在进阶 9 会白白少升一对。
        bool skipNoEscapePair = AscensionLevel >= 9 && ActIndex + 1 <= 1;
        foreach (var pair in DrainUpgradeOrder)
        {
            if (skipNoEscapePair && Array.IndexOf(pair, "NO_ESCAPE") >= 0) continue;
            list.Add(pair);
        }
        return list;
    }

    /// <summary>
    /// **招架盾**：她上一回合结束时留下的格挡（0 = 没有待结算的一刀）。
    ///
    /// ★ 2026-12-11（用户：「她的招架盾改为在她回合开始时根据她上回合留存的格挡数触发」）：
    ///   原版是「她这侧回合**结束**时」看当前格挡 ≥ 10 就打 6 点无来源伤害；
    ///   现在改成回合结束时**只记账**（<c>ParryingShieldBossPatch</c>），
    ///   到她**下个回合开始**（<c>ParryingShieldTurnStartPatch</c>）再按这笔账结算。
    ///   意图预览用的也是这个值（<c>FleshBone.ParryDamage</c>）⇒ 显示的和真正打的完全一致。
    /// </summary>
    internal int ParryBlockReady;
    /// <summary>这张能量汲取是第几次（决定升哪一对）。</summary>
    internal int DrainUpgradeStep;

    /// <summary>
    /// 「能量汲取」升级过的卡（按 <c>Id.Entry</c> 记）。手牌每回合是按剧本**重新造**的，
    /// 不记这个的话弃牌堆里已经是升级版、手里却又冒出未升级的原版（用户实测要求：之后的循环用升级版）。
    /// </summary>
    private readonly HashSet<string> _persistentlyUpgraded = new(StringComparer.Ordinal);

    /// <summary>
    /// ★ v0.2.1263：**不在她卡组里、但会被能量汲取带升级的「印刷牌」**（entry → 类型）。
    /// 目前只有「刺杀」：它不是卡组牌，是「飞溅」印出来的（`Printed<Assassinate>()`）；
    /// 飞溅升级时 `UpgradeDrainTargets` 会把 ASSASSINATE 记进 `_persistentlyUpgraded`，
    /// 但 `PersistentlyUpgradedTypes()` 只按卡组遍历 ⇒ 必须在这里补一条才能真的升级。
    /// </summary>
    private static readonly Dictionary<string, Type> PrintedDrainUpgrades = new(StringComparer.Ordinal)
    {
        ["ASSASSINATE"] = typeof(MegaCrit.Sts2.Core.Models.Cards.Assassinate),
    };

    /// <summary>把「已经被能量汲取升级过」的卡类型给回去（给 <see cref="Core.BossScriptRunner.BuildHand"/> 用）。</summary>
    private List<Type> PersistentlyUpgradedTypes()
    {
        var result = new List<Type>();
        if (_persistentlyUpgraded.Count == 0) return result;
        try
        {
            var deck = Def.DeckForAct(ActIndex);
            if (deck == null) return result;
            foreach (var type in deck)
            {
                try
                {
                    if (_persistentlyUpgraded.Contains(MegaCrit.Sts2.Core.Models.ModelDb.GetId(type).Entry))
                        result.Add(type);
                }
                catch { /* 忽略 */ }
            }

            // ★ v0.2.1263（用户实测截图：飞溅升级了，刺杀没有跟着升级）：
            //   上面那段**只遍历她的卡组**，而「刺杀」（`ASSASSINATE`）**不在卡组里** ——
            //   它是「飞溅」印出来的（剧本 `Printed<Assassinate>()` 每回合摆到手上）。
            //   ⇒ `_persistentlyUpgraded` 里虽然有 ASSASSINATE，这里却永远拿不到它的 Type，
            //   印刷版刺杀就一直按未升级造出来。
            //   这里补一张「不在卡组、但也会被能量汲取带升级」的印刷牌表。
            foreach (var kv in PrintedDrainUpgrades)
            {
                try
                {
                    if (_persistentlyUpgraded.Contains(kv.Key) && !result.Contains(kv.Value))
                        result.Add(kv.Value);
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return result;
    }

    /// <summary>按固定顺序升级她弃牌堆里的牌，返回真正被升级的那几张（用于展示）。</summary>
    private List<MegaCrit.Sts2.Core.Models.CardModel> UpgradeDrainTargets(PlayerCombatState pcs, int count)
    {
        var result = new List<MegaCrit.Sts2.Core.Models.CardModel>();
        try
        {
            int want = count > 0 ? count : 2;
            var order = EffectiveDrainOrder();
            // 顺序走完（第 8 次起）就什么都不升 —— 牌只能升级一次，没有"重复升级"这回事。
            if (DrainUpgradeStep >= order.Count)
            {
                Logger.Log($"[CharBoss] 能量汲取：升级顺序已走完（{order.Count} 次），这次不再升级卡牌");
                return result;
            }
            var pair = order[DrainUpgradeStep];
            DrainUpgradeStep++;

            var pile = pcs.DiscardPile.Cards;
            foreach (var entry in pair)
            {
                if (result.Count >= want) break;
                MegaCrit.Sts2.Core.Models.CardModel? target = null;
                foreach (var card in pile)
                {
                    try
                    {
                        if (card == null || card.IsUpgraded) continue;
                        if (card.Id.Entry != entry) continue;
                        target = card;
                        break;
                    }
                    catch { /* 忽略 */ }
                }
                if (target == null) continue;

                MegaCrit.Sts2.Core.Commands.CardCmd.Upgrade(
                    target, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.None);
                result.Add(target);
                try { _persistentlyUpgraded.Add(target.Id.Entry); } catch { /* 忽略 */ }
            }

            // ★ 2026-12-11（用户：「在飞溅升级后，被其印出的刺杀也应该升级」）：
            //   刺杀不在她的卡组里，是被「飞溅」印出来的（剧本第 1/5 回合摆在手上）。
            //   所以飞溅一升级，就把刺杀也记进「持续升级表」⇒ 之后每回合按剧本造手牌时，
            //   那张印刷版刺杀直接是升级版（0 费 13 伤 + 2 层易伤）。
            if (Array.IndexOf(pair, "SPLASH") >= 0)
            {
                try
                {
                    if (_persistentlyUpgraded.Contains("SPLASH") && _persistentlyUpgraded.Add("ASSASSINATE"))
                        Logger.Log("[CharBoss] 能量汲取：飞溅已升级 ⇒ 印出来的「刺杀」也改成升级版");
                }
                catch { /* 忽略 */ }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 能量汲取固定升级失败: " + e.Message);
        }
        return result;
    }

    /// <summary>
    /// 剧本点名「这一回合先洗牌」（状态机第 6 回合）：真洗一次她的抽牌堆
    /// ⇒ 触发她的「大～抱抱」(<c>BiiigHug</c>) 生成煤灰；再按用户要求**给每位真人玩家也塞 1 张煤灰**。
    /// </summary>
    private async Task DoScriptedShuffleAsync(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx)
    {
        var turn = Def?.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
        if (turn?.ShuffleDrawPile != true) return;

        var shadow = Shadow;
        var pcs = shadow?.PlayerCombatState;
        if (shadow == null || pcs == null) return;

        try
        {
            await MegaCrit.Sts2.Core.Commands.CardPileCmd.Shuffle(ctx, shadow);
            Logger.Log("[CharBoss] 剧本洗牌：已洗她的抽牌堆（大抱抱会因此生成煤灰）");
            // ★ v0.2.1250（用户 2026-12-14「另外把那个洗牌获得力量删了」）：这里原本还有
            //   `InstinctReactionPower.OnSheShuffled(this)`（华丽猎洗一次牌 +1 力量）—— 那条效果已整条删除，
            //   洗牌不再附带任何加力量。
            // ★ v0.2.731（用户 2026-11-17）：洗牌 → 大抱抱生成 1 张煤灰 → 烟囱打一次全体。
            //   这一笔已经结算 ⇒ 最左列那条「大抱抱（煤灰，全体）」意图当场撤掉（下一回合再出现）。
            try
            {
                if (Core.BossHookBridge.HasRelicEntry(shadow, "BIIIG_HUG"))
                {
                    BigHugFiredForTurn = Math.Max(BigHugFiredForTurn, TurnNumber);
                    Logger.Log($"[CharBoss] 大抱抱：她第 {TurnNumber} 回合洗牌已出煤灰 ⇒ 该意图从预览里撤掉");
                }
            }
            catch { /* 记账失败不影响战斗 */ }
            // ★ 群蛇形态（用户 2026-11-08）：她洗牌 ⇒ 自己抽牌堆 +1 张蛇咬（不放动画）
            try
            {
                if (Creature?.GetPower<Powers.BossSnakeFormPower>() != null)
                    Powers.BossSnakeFormPower.AddSnakebiteToHer(this);
            }
            catch (Exception e2) { Logger.Log("[CharBoss] 群蛇形态：洗牌加蛇咬失败: " + e2.Message); }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 剧本洗牌：洗牌失败 " + e.Message); }

        // ★ v0.2.474（玩家反馈：「状态机 1 次洗牌会塞 2 张煤灰」）：这里**不再手动塞煤灰**。
        //   洗牌会让「大～抱抱」(BiiigHug) 生成 1 张煤灰，而她的特殊效果「同步」
        //   (`Powers/BossSyncPower.AfterCardGeneratedForCombat`) 本来就会把**她生成的状态牌**复制一份
        //   给被锁定的玩家 ⇒ 手动再塞一张就是**重复实现**，于是玩家收到 2 张。
        //   「只给被锁定的人」这条规则也已经写在 BossSyncPower 里（`SpecialEffectAppliesTo`）。
    }
#if STS2_107
    /// <summary>
    /// 旧版（v0.107）烘焙手套补救：+1 力量 + 消耗剧本点名「被烧掉」的那张。
    ///
    /// 原因：v0.107 的 `ToastyMittens` 挂在 `BeforeHandDraw`（抽牌之前）—— 那一刻她的手牌还是空的，
    /// 原版因此既给不到她力量、也烧不掉牌。连带后果是「本该被烧掉的那张」留在手里，
    /// 被「生存者」的丢弃提示误选（用户实测：涂毒猎第 2 回合不打连续反弹）。
    /// 111 上由原版 `AfterPlayerTurnStart` 正常结算，所以这里只在 107 编译。
    /// </summary>
    private async Task ApplyToastyMittensForLegacy(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx)
    {
        var shadow = Shadow;
        var pcs = shadow?.PlayerCombatState;
        if (shadow == null || pcs == null || Creature == null) return;

        bool has = false;
        decimal amount = 1m;
        try
        {
            foreach (var relic in shadow.Relics)
            {
                if (relic == null) continue;
                string entry;
                try { entry = relic.Id.Entry; } catch { continue; }
                if (entry != "TOASTY_MITTENS") continue;
                has = true;
                try { amount = relic.DynamicVars["Strength"].BaseValue; } catch { /* 用 1 */ }
                break;
            }
        }
        catch { /* 忽略 */ }
        if (!has) return;

        if (amount > 0m)
        {
            await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(
                ctx, Creature, amount, Creature, null);
            Logger.Log($"[CharBoss] 烘焙手套（旧版补）：+{amount:0} 力量（107 原版钩子在她手牌为空时不生效）");
        }

        // 剧本点名「被烧掉」的那张：先消耗掉，后面的丢弃点名就不会误选它
        try
        {
            var turnScript = Def?.ScriptForAct(ActIndex)?.TurnAt(TurnNumber);
            if (turnScript == null) return;
            foreach (var sc in turnScript.Cards)
            {
                if (!sc.Burned) continue;
                string want;
                try { want = ModelDb.GetId(sc.Card).Entry; } catch { continue; }

                MegaCrit.Sts2.Core.Models.CardModel? target = null;
                foreach (var c in pcs.Hand.Cards)
                {
                    try { if (c != null && c.Id.Entry == want) { target = c; break; } } catch { /* 忽略 */ }
                }
                if (target == null) continue;

                await MegaCrit.Sts2.Core.Commands.CardCmd.Exhaust(ctx, target);
                Logger.Log($"[CharBoss] 烘焙手套（旧版补）：烧掉剧本点名的 {want}");
                break;
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 烘焙手套（旧版补）烧牌失败: " + e.Message); }
    }
#endif

    /// <summary>日志用：卡牌条目名。</summary>
    private static string SafeEntryOf(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; }
        catch { return "?"; }
    }

    /// <summary>
    /// 「一心化万」（<c>OneForAll</c>）：原版 `OnPlay` 对 **`CombatState.Players` 里的每一个玩家**
    /// 挂 `OneForAllPower`（卡面 `TargetType.AllAllies` = "所有友方"）。
    /// 但她打出这张牌时，"友方"是**我们这一侧的 Boss**，不是真人玩家
    /// （用户 2026-10-24：「物理机多人时的一心化万会给所有玩家而非所有boss提供效果」）。
    ///
    /// 做法：把刚挂到玩家身上的那层**撤掉**，改成挂给所有 Boss（她自己 + 同一侧的队友 Boss）。
    /// 反编译确认 `OneForAllPower.ModifyDamageAdditive` 要求 `cardSource.Owner.Creature == Owner`
    /// ⇒ 挂在谁身上，就只给谁的 0 费牌加伤。
    /// </summary>
    private async Task RetargetOneForAll(PlayerChoiceContext ctx, CardModel card)
    {
        var combat = CombatState;
        var me = Creature;
        if (combat == null || me == null) return;

        decimal amount = 3m;
        try { amount = card.DynamicVars["OneForAllPower"].BaseValue; } catch { /* 用 3 */ }
        if (amount <= 0m) return;

        // ① 撤掉原版挂在真人玩家身上的那一层
        //    ★ v0.2.1011（玩家 2026-11-30 反馈「一心化万似乎对所有玩家生效了」）：
        //    原版是在**它自己的 await 链**里往 `combat.Players` 挂的，我们和它先后偶尔差一拍
        //    ⇒ 一次撤不干净 ⇒ 现在改成**多轮验证**（每轮之间让出一拍），撤完再验一遍状态。
        var removed = await StripOneForAllFromPlayersAsync();

        // ② 挂给所有 Boss（她自己 + 同侧队友 Boss）
        var targets = new List<Creature> { me };
        try
        {
            foreach (var c in combat.GetTeammatesOf(me))
            {
                if (c == null || !c.IsAlive) continue;
                if (c.Monster is not CharBossMonster) continue;
                if (!targets.Contains(c)) targets.Add(c);
            }
        }
        catch { /* 忽略：至少给自己 */ }

        var applied = 0;
        foreach (var target in targets)
        {
            try
            {
#if STS2_111
                await PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.OneForAllPower>(
                    ctx, target, amount, me, card);
                applied++;
#else
                // 旧版（v0.107）没有 OneForAllPower ⇒ 这一条机制在这版上没有
                await Task.CompletedTask;
                _ = target;
#endif
            }
            catch (Exception e) { Logger.Log("[CharBoss] 一心化万：挂给 Boss 失败: " + e.Message); }
        }

        Logger.Log($"[CharBoss] 一心化万改挂：从 {removed} 名玩家身上撤掉 → 挂给 {applied} 只 Boss" +
                   $"（每张 0 费攻击牌 +{amount}）");

        // ③ 收尾诊断：此刻真人玩家身上还有没有那层、Boss 身上挂到了没有（下一份日志能直接看出来）
        try
        {
            var playersWith = new List<string>();
            foreach (var player in combat.Players)
            {
                var creature = player?.Creature;
                if (creature == null) continue;
#if STS2_111
                if (creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.OneForAllPower>() != null)
                {
                    string who;
                    try { who = creature.Name ?? "?"; } catch { who = "?"; }
                    playersWith.Add(who);
                }
#else
                _ = creature;
#endif
            }
            Logger.Log(playersWith.Count == 0
                ? "[CharBoss] 一心化万收尾：真人玩家身上一层都没有 OK"
                : $"[CharBoss] 一心化万收尾：⚠ 仍有 {playersWith.Count} 名玩家身上挂着那层 " +
                  $"[{string.Join(" | ", playersWith)}]");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 一心化万收尾诊断失败: " + e.Message); }
    }

    /// <summary>
    /// 把原版挂在**真人玩家**身上的「一心化万」那层撤掉。
    ///
    /// 为什么是**多轮**：原版 `OneForAll.OnPlay` 在它自己的 await 链里对 `combat.Players`
    /// 逐个 `PowerCmd.Apply`，我们的 `RetargetOneForAll` 与它是两条链，
    /// 谁先谁后不保证（v0.2.1011 之前只撤一轮，玩家反馈「似乎对所有玩家生效了」）。
    /// 现在：最多撤 4 轮，每轮之间让出一拍，撤到干净（某轮一张都没撤到就停）。
    /// </summary>
    private async Task<int> StripOneForAllFromPlayersAsync()
    {
        int total = 0;
        for (int pass = 1; pass <= 4; pass++)
        {
            var combat = CombatState;
            if (combat == null) break;

            int removedThisPass = 0;
            try
            {
                foreach (var player in combat.Players)
                {
                    var creature = player?.Creature;
                    if (creature == null) continue;
#if STS2_111
                    var power = creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.OneForAllPower>();
                    if (power == null) continue;
                    await PowerCmd.Remove(power);
                    removedThisPass++;
                    string who;
                    try { who = creature.Name ?? "?"; } catch { who = "?"; }
                    Logger.Log($"[CharBoss] 一心化万：第 {pass} 轮从玩家 {who} 身上撤掉那层");
#else
                    // 旧版（v0.107）没有 OneForAllPower ⇒ 没有「一心化万」那层可撤
                    _ = creature;
#endif
                }
            }
            catch (Exception e) { Logger.Log("[CharBoss] 一心化万：撤掉玩家身上的那层失败: " + e.Message); }

            total += removedThisPass;
            if (pass < 4) await Task.Delay(1);      // 让出一拍，看原版那条链会不会再挂一次
            if (removedThisPass == 0 && pass > 1) break;
        }
        return total;
    }

    /// <summary>
    /// 第一回合「出完牌之后」说的那句话（<see cref="BossDefinition.FirstTurnLine"/>）。
    ///
    /// 用法来源：能力机（三层故障机器人）第一回合结束时说低语耳环那句「这样才对」。
    /// 原版低语耳环就是这么做的（反编译 <c>WhisperingEarring</c>）：
    /// <code>
    /// LocString line = new LocString("relics", "WHISPERING_EARRING.approval");
    /// TalkCmd.Play(line, Owner.Creature, VfxColor.Purple);
    /// </code>
    /// 文本本身在游戏本地化里是 <c>[red][shake]这样才对[/shake][/red]</c>，我们只负责把它说出来。
    ///
    /// ⚠ 这是**遗物台词**，所以必须她身上真有那件遗物才说。`BossDefinition` 是**按角色**共用的，
    /// 只看定义的话，同为故障机器人的二层「物理机」（没带低语耳环）也会说这句
    /// （用户 2026-10-24：「它为什么会说'这样才对'？这不是3层带了低语耳环的能力机才有的吗」）。
    /// </summary>
    private void SayFirstTurnLine()
    {
        if (TurnNumber != 1) return;
        var line = Def.FirstTurnLine;
        if (line == null) return;
        if (Creature == null || Creature.IsDead) return;

        string requiredRelic = RelicEntryOfLine(line.Value);
        if (requiredRelic.Length > 0 && !HasRelic(requiredRelic))
        {
            Logger.Log($"[CharBoss] 第一回合台词跳过：她身上没有 {requiredRelic}" +
                       $"（{line.Value.Table}:{line.Value.Key}）");
            return;
        }

        try
        {
            var loc = new LocString(line.Value.Table, line.Value.Key);
            MegaCrit.Sts2.Core.Commands.TalkCmd.Play(loc, Creature, MegaCrit.Sts2.Core.Nodes.Vfx.VfxColor.Purple);
            Logger.Log($"[CharBoss] 第一回合出完牌，说了一句：{line.Value.Table}:{line.Value.Key}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 第一回合台词播放失败: " + e.Message);
        }
    }

    // ── 台词（★ 2026-12-04，用户：「猎人的台词全是『……』最简单，先搞这个」） ───────────────
    //   两条触发时机：
    //     ① 打出 <see cref="BossDefinition.CardPlayLines"/> 里列的那几张牌（`PlayOne` 里、AutoPlay 之前）；
    //     ② 「瓶中精灵」救了她一命（<see cref="BossDefinition.FairySavedLine"/>，由
    //        `Patches.BossFairyInABottlePatch` 在复活成功之后调）。
    //   文案表沿用**已有的** `monsters` 表（模组**不能新开表名**：`LocManager.LoadTablesFromPath`
    //   只合并本体已有的 json 文件名，新开 `dialogue.json` 会被 `LocString` 直接抛 LocException）。
    //   语气依据见 docs/plans/ancients-dialogue.md §4：静默猎手在官方对话里**基本不说话**
    //   —— 9 段里 6 段台词就是一个「……」，其余是 `[i]静默猎手从阴影中走了出来……[/i]` 这种舞台指示。

    /// <summary>
    /// 上一次说台词的**回合号**（<see cref="TurnNumber"/>）。
    /// ★ 2026-12-04（用户：「限制一回合一次」）：一回合最多冒一个气泡 —— 她这一手可能连着打出
    /// 好几张名单里的牌（例如华丽猎的「华丽收场」+「谋杀」同回合），文案又都是同一句「……」，
    /// 再冒第二个气泡只会糊成一团。初始值用 <c>int.MinValue</c>，保证第 1 回合也能说。
    /// </summary>
    private int _lineSaidTurn = int.MinValue;

    /// <summary>
    /// 说一句（气泡）。气泡颜色取**角色自己的** `SpeechBubbleColor`（原版角色有各自的底色；
    /// 拿不到就退回紫色）。注意 <c>TalkCmd.Play</c> 对**已死亡**的生物直接返回 null，所以先判死。
    /// </summary>
    internal void SayLine(string table, string key, string why)
    {
        if (string.IsNullOrEmpty(table) || string.IsNullOrEmpty(key)) return;
        var creature = Creature;
        if (creature == null || creature.IsDead) return;

        // 一回合一次（见字段注释）。放在判死之后：她死着的时候不该占用本回合这一次。
        if (_lineSaidTurn == TurnNumber)
        {
            Logger.Log($"[CharBoss] 台词跳过（本回合第 {TurnNumber} 回合已经说过一句）：{table}:{key}（{why}）");
            return;
        }
        _lineSaidTurn = TurnNumber;

        var color = MegaCrit.Sts2.Core.Nodes.Vfx.VfxColor.Purple;
        try
        {
            var fromChar = Shadow?.Character;
            if (fromChar != null) color = fromChar.SpeechBubbleColor;
        }
        catch { /* 拿不到就用紫色 */ }

        try
        {
            var loc = new LocString(table, key);
            // Short = 1.5 秒（`TalkCmd.GetDuration`）。这里不用默认的 Custom：那是按字数算的，
            // 一句「……」只有 2 个字 ⇒ 0.5 秒，玩家基本看不到（见 TalkCmd 反编译）。
            MegaCrit.Sts2.Core.Commands.TalkCmd.Play(
                loc, creature, color, MegaCrit.Sts2.Core.Nodes.Vfx.VfxDuration.Short);
            Logger.Log($"[CharBoss] 台词（{why}）：{table}:{key}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 台词播放失败: " + e.Message);
        }
    }

    /// <summary>
    /// **「吼叫」时同时说一句**（★ 2026-12-04 用户：「让战士说话的条件和他打出攻击牌时『吼叫』的条件相同
    /// （也就是叫的同时『说话』），每次说的内容从这三句里随机选一句」）。
    ///
    /// 调用点 = `Patches.IroncladBossAttackVoicePatch` 的 `Hook.AfterDamageGiven` 前缀，紧跟在
    /// <c>Core.BossVoice.PlayAttackVoice</c> 后面 ⇒ 「叫」和「说」永远同时发生（每回合最多一次，多段牌只响第一段）。
    /// **死亡不经过这里**（死亡吼叫由 `IroncladBossDeathVoicePatch` 管，用户要求死亡时不说话）。
    ///
    /// 挑选用**确定性哈希**（回合号 + 第几次吼），不用 `Random`：
    ///   · 多人两端必须挑到同一句（虽然只是气泡，但两端不一致会显得像 bug）；
    ///   · 更不能消耗战斗 RNG —— 那会把玩法结算带偏。
    /// </summary>
    internal void SayRoarLine()
    {
        try
        {
            var lines = Def?.RoarLines;
            if (lines == null || lines.Count == 0) return;

            _roarSpoken++;
            uint h = unchecked((uint)TurnNumber * 2654435761u ^ (uint)_roarSpoken * 40503u);
            int pick = (int)(h >> 8) % lines.Count;
            var line = lines[pick];
            SayLine(line.Table, line.Key, $"吼叫（第 {_roarSpoken} 次，挑中第 {pick + 1}/{lines.Count} 条）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 吼叫台词跳过: " + e.Message);
        }
    }

    /// <summary>本场已经「吼叫 + 说话」了几次（只用于台词挑选，不参与任何玩法判定）。</summary>
    private int _roarSpoken;

    /// <summary>打出某张牌时的台词：卡牌 entry 命中 <see cref="BossDefinition.CardPlayLines"/> 才说。</summary>
    private void SayCardPlayLine(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            // 取用顺序 = 变体 > 按幕 > 角色通用（见 BossDefinition.CardPlayLinesForAct 的注释）
            var lines = Def?.CardPlayLinesForAct(ActIndex);
            if (lines == null || lines.Count == 0 || card == null) return;
            string entry = SafeEntryOf(card);
            if (string.IsNullOrEmpty(entry)) return;
            if (!lines.TryGetValue(entry, out var line)) return;
            SayLine(line.Table, line.Key, "打出 " + entry);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 出牌台词跳过: " + e.Message);
        }
    }

    /// <summary>「瓶中精灵」救了她一命之后的台词（<see cref="BossDefinition.FairySavedLine"/>）。</summary>
    internal void SayFairySavedLine()    {
        try
        {
            var line = Def?.FairySavedLine;
            if (line == null) return;
            SayLine(line.Value.Table, line.Value.Key, "瓶中精灵救了她一命");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 瓶中精灵台词跳过: " + e.Message);
        }
    }

    /// <summary>台词 key 里那件遗物的 entry（`WHISPERING_EARRING.approval` → `WHISPERING_EARRING`）。</summary>
    private static string RelicEntryOfLine((string Table, string Key) line)
    {
        try
        {
            if (line.Table != "relics") return string.Empty;      // 不是遗物台词 ⇒ 不设条件
            int dot = line.Key?.IndexOf('.') ?? -1;
            return dot > 0 ? line.Key!.Substring(0, dot) : string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>她身上有没有某件遗物（按模型 id 的 entry 判）。</summary>
    private bool HasRelic(string entry)
    {
        try
        {
            var relics = Shadow?.Relics;
            if (relics == null) return false;
            for (int i = 0; i < relics.Count; i++)
            {
                var relic = relics[i];
                if (relic == null) continue;
                try { if (relic.Id.Entry == entry) return true; } catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }


    /// <summary>
    /// ★ v0.2.1547：**设置界面悬停预览用的进阶覆盖**（-1 = 不覆盖）。
    /// 预览用的是一只「不在战斗里的 Boss」（没有 `Shadow` / `CombatState`）⇒ 不覆盖的话
    /// 意图状态机永远按进阶 0 画，而玩家本局可能是进阶 10（用户口径：图里的数字要和战斗里对得上）。
    /// 只在 `BossHoverPreview` 建图的那一下同步设/复位，别处一律是 -1。
    /// </summary>
    internal static int PreviewAscensionOverride = -1;

    /// <summary>本局的进阶等级（拿不到按 0 算）。</summary>
    internal int AscensionLevel
    {
        get
        {
            if (PreviewAscensionOverride >= 0) return PreviewAscensionOverride;
            // ★★★ v0.2.1662（用户 2026-12-26：「为什么恐惧模式下愤怒战的坚毅未升级？（应当在进阶8升级）」）：
            //   **斗蛐蛐的对局里按最高进阶（10）算** —— 斗蛐蛐自己把 `AscensionHelper.HasAscension`
            //   强制成 true（`CricketFight.Patches.AscensionA10Patch` ⇒ 原版怪吃的是 A10 那一档），
            //   可它造的那一局 `RunState.AscensionLevel` 是 0 ⇒ 我们自己的进阶升级表
            //   （`AscensionUpgradeTypes`：愤怒战 A8 升「坚毅」、A9 升「烙印」……）一条都不生效。
            //   这里补上：对局里一律按 10 算，和我们自己那套进阶升级表对齐原版怪的口径。
            try { if (Core.CricketDuelCompat.ActiveNow) return 10; } catch { /* 忽略 */ }
            try
            {
                var run = Shadow?.RunState ?? CombatState?.RunState;
                if (run != null) return run.AscensionLevel;
            }
            catch { /* 忽略 */ }
            return 0;
        }
    }

    /// <summary>
    /// 当前进阶下需要额外升级的卡（来自 <see cref="BossDefinition.AscensionUpgrades"/>
    /// 与按幕的 <see cref="BossDefinition.AscensionUpgradesByAct"/>）。
    /// </summary>
    internal List<Type> AscensionUpgradeTypes()
    {
        var result = new List<Type>();
        int asc = AscensionLevel;
        foreach (var (minAsc, type) in Def.AscensionUpgrades)
        {
            if (asc >= minAsc && type != null) result.Add(type);
        }
        // 变体（如三层「巨石战」）自己的进阶升级表：接管时只看它，主定义那一幕的行不生效。
        var variantUpgrades = Def.VariantAscensionUpgrades(ActIndex);
        if (variantUpgrades != null)
        {
            foreach (var (minAsc, type) in variantUpgrades)
            {
                if (asc >= minAsc && type != null) result.Add(type);
            }
            AppendDreadUpgrades(result);
            return result;
        }
        int act = ActIndex + 1;   // 按幕的条目用 1 起幕号
        foreach (var (minAsc, byAct, type) in Def.AscensionUpgradesByAct)
        {
            if (asc < minAsc) continue;
            if (byAct != 0 && byAct != act) continue;
            // ★ v0.2.875（用户 2026-11-22：「多人时事件机有时的意图中会错误的包含一心化万」）：
            //   本幕由**变体**接管时，主定义那一幕的进阶升级不该再生效（与遗物那条同一个闸门）。
            //   以前缺这一行 ⇒ 能力机（DEFECT_BOSS 主定义第三幕）进阶 9 的一心化万漏给了同幕的变体事件机。
            if (Def.VariantTakesOver(ActIndex)) continue;
            result.Add(type);
        }
        AppendDreadUpgrades(result);
        return result;
    }

    /// <summary>
    /// ★ 2026-11-13（恐惧模式）：把「恐惧模式专属升级」追加进去
    /// （`BossDefinition.DreadUpgradesByAct` / `BossVariant.DreadUpgrades`）。
    /// 目前用到它的：一层**黑球机**（升级「眼部攻击」）、二层**王储**（升级「王者之拳」）。
    /// </summary>
    private void AppendDreadUpgrades(List<Type> result)
    {
        try
        {
            if (!Core.DreadMode.IsActive) return;
            foreach (var type in Def.DreadUpgradeTypesFor(ActIndex))
            {
                if (type != null) result.Add(type);
            }
        }
        catch { /* 绝不影响卡组构建 */ }
    }


    private static string SafeSide(Creature? creature)
    {
        try { return creature?.Side.ToString() ?? "?"; }
        catch { return "?"; }
    }

    /// <summary>
    /// 日志里描述一名玩家：`<昵称|?>/<角色类名>/NetId=N`。
    ///
    /// 为什么需要（用户 2026-10-29 实测无法核对）：以前日志只打 `Creature.Name`，
    /// 而**远端玩家的名字在本机经常解析不出来**，三个人一起打印全是 `[unknown]`，
    /// 于是「储君打了谁、碎屑给了谁」在日志里完全分不清。加上 NetId 与角色类名才可区分。
    /// </summary>
    internal static string DescribePlayer(Creature? creature)
    {
        try
        {
            if (creature == null) return "?";
            string name = string.Empty;
            try { name = creature.Name ?? string.Empty; } catch { name = string.Empty; }
            name = name.Trim();
            if (name.Length == 0 || name == "[unknown]" || name == "unknown" || name == "__") name = "?";

            string who = "?";
            string netId = "?";
            try
            {
                if (creature.Player != null)
                {
                    who = creature.Player.Character?.GetType().Name ?? "?";
                    netId = creature.Player.NetId.ToString();     // NetId 是 ulong
                }
            }
            catch { /* 忽略 */ }

            return $"{name}/{who}/NetId={netId}";
        }
        catch { return "?"; }
    }

    /// <summary>这张牌是不是「需要一个对手当目标」（与 <see cref="BossPlanner.ChooseTarget"/> 同一判据）。</summary>
    private static bool WantsOpponent(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            if (card == null) return false;
            var t = card.TargetType;
            return t == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy
                || t == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AllEnemies
                || t == MegaCrit.Sts2.Core.Entities.Cards.TargetType.RandomEnemy;
        }
        catch { return false; }
    }

    /// <summary>
    /// 本地那位**真人**玩家（影子 Player 不算；拿不到返回 null）。
    /// 用途：能量汲取要「展示升级的牌」，而原版 `CardCmd.Preview` 只认本地玩家那一侧的牌 ——
    /// 她那几张属于影子 Player，直接预览界面上什么都不出现（用户实测）。
    /// </summary>
    private MegaCrit.Sts2.Core.Entities.Players.Player? LocalRealPlayer()
    {
        try
        {
            var combat = CombatState;
            if (combat == null) return null;
            foreach (var creature in combat.PlayerCreatures)
            {
                var player = creature?.Player;
                if (player == null || creature!.Monster != null) continue;
                return player;      // 单人就是那一位；多人时取第一位（只是用来展示）
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

}
