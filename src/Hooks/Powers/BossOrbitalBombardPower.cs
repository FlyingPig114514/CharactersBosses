using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 一层「**轰击储**」的特殊效果「**环绕轨道**」（用户 2026-11-04 设计）。
///
/// 原话：
/// > 环绕轨道：你以一层光谱偏移开始战斗。储君第一回合被击晕，在打出轰击后被击晕
/// > 直到你在打出过无色牌的第五个回合，此后储君反而受到轰击的伤害。
///
/// 拆成三块：
///  1. **开局给玩家 1 层「光谱偏移」**（`SpectrumShiftPower`：每回合摸 1 张随机无色牌）
///     —— 落地在 `BossHookBridge` 的战斗开始段（`SpecialPowerForAct == 本类型` 时给真人玩家上）。
///  2. **计数**：玩家**打出过无色牌**的回合数（同一回合打多张只算 1 回合）。
///     这里挂在 `Hook.AfterCardPlayed` 上自己数（与 `PlayerCardPlayedTracker` 同一个钩子），
///     数到 <see cref="TurnsToWake"/> 就把 <see cref="WakeTurn"/> 定成「下一次规划」的回合号。
///  3. **反噬**：唤醒之后轰击的伤害改成打**她自己**。
///     落地在 `Patches/AutoPlayTargetForRealPlayerPatch`（轰击是靠 `CardCmd.AutoPlay(card, null)`
///     自动打出的 ⇒ 在那里把目标从「真人玩家」改成她本人）。
///
/// ⚠ 联机口径：这是「数玩家打出的牌」——两端**都**从同步的 `AfterCardPlayed` 里数同一批出牌，
///   所以结果天然一致（和本项目其它「数出牌」的记账同一套依据）。真正影响战斗状态的是
///   `Awake`（只喂给剧本选择与轰击目标），不做任何本机独有的分支。
/// </summary>
public sealed class BossOrbitalBombardPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    /// <summary>
    /// **计数是倒数**（用户 2026-11-05：「因为计数好像不支持 0，改成倒数吧，5 开始，在变为 1 后再 -1 就直接不显示计数了」）：
    /// 层数 = **还差几个「打出过无色牌的回合」他就醒**（5 → 4 → … → 1）。
    /// 醒来之后（层数会变成 0）就切回 `Single` ⇒ 图标上**不再显示数字**。
    /// </summary>
    public override PowerStackType StackType =>
        Awake ? PowerStackType.Single : PowerStackType.Counter;

    public override bool ShouldScaleInMultiplayer => false;

    /// <summary>「打出过无色牌的回合」要攒到几个才唤醒她（用户：第五个回合）。</summary>
    internal const int TurnsToWake = 5;

    // ── 本场战斗的环绕轨道状态（静态：一个进程里同一时刻只有一场战斗） ──

    /// <summary>已经有多少个「玩家打出过无色牌的回合」。</summary>
    internal static int ColorlessTurns;

    /// <summary>她**真正开始行动**的那个剧本回合号（0 = 还没唤醒）。</summary>
    internal static int WakeTurn;

    internal static bool Awake => WakeTurn > 0;

    /// <summary>
    /// ★ v0.2.1055（用户 2026-12-05：「改动就是只给被他锁定的玩家 1 层光谱偏移；
    /// 另外当他切换目标时，给予新被他锁定的玩家 1 层光谱偏移」）：
    /// 上一次把「光谱偏移」发给谁（按 `NetId`）。只有换人才补发，避免每回合重复叠加。
    /// </summary>
    internal static ulong SpectrumGivenTo;

    /// <summary>
    /// 把 1 层「光谱偏移」发给**被他锁定的那位玩家**（换人时也补发）。
    /// 幂等：同一个人只发一次（`SpectrumGivenTo` 记账）。
    /// </summary>
    internal static async Task EnsureSpectrumForLockedAsync(
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx, Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss?.Creature == null || ctx == null) return;
            var locked = Core.BossLockOn.TargetFor(boss);
            var target = locked?.Creature;
            if (target == null || !target.IsAlive) return;
            if (target.Monster != null) return;                 // 只给真人玩家

            ulong netId = 0;
            try { netId = locked!.NetId; } catch { netId = 0; }
            if (netId != 0 && netId == SpectrumGivenTo) return;  // 还是同一个人 ⇒ 不重复发

            await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.SpectrumShiftPower>(
                ctx, target, 1m, boss.Creature, null, false);
            SpectrumGivenTo = netId;

            Logger.Log($"[CharBoss] 环绕轨道：给**被他锁定的**玩家 {target.Name}" +
                       $"（NetId=P#{netId}）1 层「光谱偏移」（每回合多摸 1 张随机无色牌）" +
                       "—— 其它玩家不再获得");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 环绕轨道：给锁定玩家上光谱偏移失败: " + e.Message);
        }
    }

    internal static void ResetForNewFight()
    {
        ColorlessTurns = 0;
        WakeTurn = 0;
        CountedTurn = -1;
        SpectrumGivenTo = 0;
        ResetPhase2Booking();          // ★ v0.2.1196：兜底用的「进二阶段回合」按场清零
    }

    /// <summary>还差几个「打出过无色牌的回合」他就醒（5 → 4 → … → 1；到 0 就醒了）。</summary>
    internal static int Remaining(int colorlessTurns) => Math.Max(0, TurnsToWake - colorlessTurns);

    /// <summary>
    /// 把图标层数同步成**倒数**。0 层 Counter 不显示/会被移除 ⇒ 用 `SetAmount(1)` 兜底，
    /// 而 `StackType` 已经是 `Single` ⇒ 不画数字（用户口径：倒数到 0 就干脆不显示计数）。
    /// </summary>
    private static void SyncAmount(Monsters.CharBossMonster? boss)
    {
        try
        {
            var power = boss?.Creature?.GetPower<BossOrbitalBombardPower>();
            if (power == null) return;
            power.SetAmount(Math.Max(1, Remaining(ColorlessTurns)));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 环绕轨道：同步计数层数失败（不影响唤醒）: " + e.Message);
        }
    }

    /// <summary>
    /// ★★ v0.2.1192 加的兜底；**v0.2.1196 按用户口径收紧**（用户 2026-12-10：
    /// 「轰击储**在仪式兽还没进二阶段时就自己进了二阶段**」+「正确时机 = 仪式兽第一次打出野兽咆哮」）。
    ///
    /// 实机证据（v0.2.1195，`mod_log.txt` 23:26:38 / 23:26:57，同一场「轰击储 vs 仪式兽」）：
    /// <code>
    /// 23:26:38 轰击储：等不到野兽咆哮 ⇒ 兜底唤醒（她的回合=5、打轰击回合=1、已空 4 回合 &gt; 3）
    /// 23:26:38 环绕轨道：等不到野兽咆哮（打完轰击后已空 4 回合） ⇒ **立刻进入二阶段**（她的回合=5、WakeTurn=6）
    /// </code>
    /// 而整场**没有任何一行** `仪式兽使用了「野兽咆哮」` —— 那一刻仪式兽 HP 195/292、犁 160、
    /// 还在 PLOW 阶段（二阶段要等 HP ≤ 犁才由 `SetStunned()` 触发）
    /// ⇒ **这条兜底就是「它还没进二阶段、她却先醒了」的元凶**。
    /// （23:26:57 那次是她阵亡、`ResetForNewFight` 把 `WakeTurn` 清 0 之后 `Resolve` 又跑一遍 ⇒ 同一假判据又唤醒了一次。）
    ///
    /// 现在兜底改成**纯同步状态**，而且只在仪式兽**确实已经进了二阶段**之后才可能生效：
    /// <list type="number">
    /// <item>场上得找得到原版「仪式兽」（`CeremonialBeast`），否则这条兜底不适用；</item>
    /// <item>它**必须**已经 `IsInSecondPhase == true`（反编译：全类只在 `SetStunned()` 里置 true，
    ///   而 `SetStunned()` 唯一调用者是 `PlowPower.AfterDamageReceived`）；
    ///   还没进二阶段 ⇒ **绝不唤醒**，只记一行「等它的野兽咆哮」；</item>
    /// <item>进二阶段之后又空过 <see cref="ArenaWakeFallbackAfterPhase2Rounds"/> 个她的回合
    ///   仍然没等到 `BEAST_CRY` ⇒ 才兜底（只救「它进了二阶段却卡在 STUN/CRY 之间」这种真卡死）。</item>
    /// </list>
    /// `IsInSecondPhase` 与「她的剧本回合号」都是**同步状态** ⇒ 两端必然同时成立，不会一端唤醒一端不醒。
    ///
    /// ⚠ 只在竞技场（`ArenaCompat.NoRealPlayers`）生效 —— 正常对局里她的唤醒完全由
    ///   「玩家打出过无色牌的 5 个回合」决定（<see cref="NoteColorlessPlay"/>），一行都不改。
    /// </summary>
    internal static void ArenaWakeFallbackIfStalled(int scriptTurn, int bombardTurn)
    {
        try
        {
            if (Awake) return;                                   // 醒了就别管
            if (!Core.ArenaCompat.NoRealPlayers) return;          // 只有斗蛐蛐
            if (bombardTurn <= 0) return;                        // 还没到打轰击那一回合

            // ① 场上那只**原版仪式兽** —— 找不到就没有「等野兽咆哮」这回事，绝不兜底
            var beast = FindCeremonialBeast();
            if (beast == null) return;

            // ② 它到底进二阶段了没有（同步状态）
            bool phase2 = BeastInSecondPhase(beast);
            if (phase2 && _beastPhase2SeenTurn <= 0) _beastPhase2SeenTurn = Math.Max(1, scriptTurn);

            if (!phase2)
            {
                // ★ 还没进二阶段 ⇒ **绝不唤醒**（用户口径 B：只有「仪式兽的野兽咆哮」才算）
                if (_notYetPhase2Logs++ < 1)
                {
                    Logger.Log("[CharBoss] 轰击储：仪式兽还没进二阶段 ⇒ 不兜底唤醒（等它的野兽咆哮）");
                }
                return;
            }

            // ③ 进二阶段之后又空过 N 个她的回合还没等到 BEAST_CRY ⇒ 才允许兜底
            int afterPhase2 = scriptTurn - _beastPhase2SeenTurn;
            if (afterPhase2 <= ArenaWakeFallbackAfterPhase2Rounds) return;

            var boss = FindBombardBoss(scriptTurn);
            if (boss == null) return;

            if (_fallbackLogs++ < 4)
            {
                Logger.Log($"[CharBoss] 轰击储：仪式兽进了二阶段 {afterPhase2} 个回合仍没等到野兽咆哮 ⇒ 兜底唤醒" +
                           $"（她的回合={scriptTurn}、打轰击回合={bombardTurn}、进二阶段的回合={_beastPhase2SeenTurn}）");
            }
            ForceAwake(boss, $"仪式兽已进二阶段但 {afterPhase2} 回合没喊野兽咆哮");
        }
        catch { /* 绝不影响战斗 */ }
    }

    /// <summary>
    /// 场上的**原版仪式兽**（`CeremonialBeast`）。竞技场里两侧都在 `Enemies` 里，所以遍历它。
    /// 找不到 ⇒ null（= 这一场没有「等野兽咆哮」这回事）。
    /// </summary>
    private static MegaCrit.Sts2.Core.Models.Monsters.CeremonialBeast? FindCeremonialBeast()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return null;
            foreach (var enemy in combat.Enemies)
            {
                try
                {
                    if (enemy == null || enemy.IsDead) continue;
                    if (enemy.Monster is MegaCrit.Sts2.Core.Models.Monsters.CeremonialBeast beast) return beast;
                }
                catch { /* 单只读不到就跳过 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 读 `CeremonialBeast.IsInSecondPhase`（public 只读）。反编译：全类只在 `SetStunned()` 里置 true。
    /// ⇒ 它就是「仪式兽真的进了二阶段」的**同步状态**判据。
    /// </summary>
    private static bool BeastInSecondPhase(MegaCrit.Sts2.Core.Models.Monsters.CeremonialBeast? beast)
    {
        try { return beast != null && beast.IsInSecondPhase; }
        catch { return false; }
    }

    /// <summary>
    /// 「仪式兽已经喊过野兽咆哮」的记账（由 `Patches/ArenaBombardPhase2Patch` 调）。
    /// 只用来让兜底知道二阶段早已发生过 —— 真正的唤醒走 <see cref="ForceAwake"/>。
    /// </summary>
    internal static void NoteBeastCryUsed(int scriptTurn)
    {
        try
        {
            if (_beastPhase2SeenTurn <= 0) _beastPhase2SeenTurn = Math.Max(1, scriptTurn);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>「仪式兽第一次被观察到进二阶段」的那一个她的回合号（0 = 还没见过；换战斗清零）。</summary>
    private static int _beastPhase2SeenTurn;

    /// <summary>换战斗清零。</summary>
    private static void ResetPhase2Booking() => _beastPhase2SeenTurn = 0;
    /// <summary>在本场战斗里找那只「轰击储」（挂着本 Power 的我们的 Boss）。</summary>
    private static CharBossMonster? FindBombardBoss(int scriptTurn)
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return null;
            foreach (var enemy in combat.Enemies)
            {
                if (enemy?.Monster is not CharBossMonster boss) continue;
                if (boss.Creature == null) continue;
                if (boss.Creature.GetPower<BossOrbitalBombardPower>() == null) continue;
                // 只在「她自己的剧本回合号对得上」时才认（同时场上不会有两个轰击储，纯保险）
                if (boss.TurnNumber != scriptTurn) continue;
                return boss;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 「仪式兽进二阶段之后」还要再空过几个她的回合才允许兜底唤醒（v0.2.1196，用户口径：
    /// 只有「它确实进了二阶段、此后又空了 N 回合没有野兽咆哮」才兜底）。
    /// </summary>
    private const int ArenaWakeFallbackAfterPhase2Rounds = 3;

    private static int _fallbackLogs;

    /// <summary>「仪式兽还没进二阶段 ⇒ 不兜底唤醒」这条日志的次数（用户要求**一次即可**）。</summary>
    private static int _notYetPhase2Logs;

    /// <summary>
    /// ★★ v0.2.1162（用户 2026-12-09，斗蛐蛐 #2「轰击储 vs 仪式兽」）：
    /// 外部强制进入二阶段（= 唤醒态）。用户原话：
    /// <code>
    /// 仪式兽首次使用「野兽咆哮」的那回合开始进入 2 阶段（当回合轰击改打自己，下回合开始使用 2 阶段意图。
    /// 因为野兽咆哮获得昏鸣的那一个回合因为轰击占用了唯一的出牌机会，所以当回合其它牌都不出）
    /// </code>
    /// 做法：把 <see cref="WakeTurn"/> 定成「她的下一个回合」——
    ///   · `Awake => WakeTurn > 0` ⇒ **当回合**轰击就已经反过来打她自己；
    ///   · 剧本那边（`RegentBombardScript.Resolve`）看到 `turn &lt; WakeTurn` ⇒ 这一回合**一张牌都不出**
    ///     （她在「昏鸣」里，只有复燃的那发轰击），下一份计划起才走唤醒后的两回合循环。
    /// 由 `Patches/ArenaBombardPhase2Patch` 在仪式兽首次出「野兽咆哮」（`BEAST_CRY_MOVE`）时调。
    /// </summary>
    internal static void ForceAwake(CharBossMonster boss, string why)
    {
        try
        {
            if (boss?.Creature == null) return;
            if (Awake) return;                                   // 已经醒了：不重复
            ColorlessTurns = TurnsToWake;
            WakeTurn = Math.Max(1, boss.TurnNumber) + 1;
            // ★ 2026-12-11（用户）：进二阶段 ⇒ BGM 切到仪式兽二阶段（两端同一时点）
            try { Core.BossBgm.OnBombardWoke(); } catch { /* BGM 失败绝不影响战斗 */ }
            // ★ v0.2.1332（用户 2026-12-16：「让轰击储进二阶段时场景会像仪式兽进 2 阶段那样变化」）：
            //   战斗房背景（仪式兽那一间）里的 `NCeremonialBeastBgVfx` 显式刷一次 —— 它会按
            //   「已进二阶段 + 血量」播泛光 / 骷髅 / 长花，和原版仪式兽一模一样。
            try { Patches.BombardPhase2ScenePatch.RefreshNow(); } catch { /* 场景失败绝不影响战斗 */ }
            SyncAmount(boss);
            Logger.Log($"[CharBoss] 环绕轨道：{why} ⇒ **立刻进入二阶段**" +
                       $"（她的回合={boss.TurnNumber}、WakeTurn={WakeTurn}；" +
                       "当回合轰击改打她自己，这一回合不出别的牌，下一份计划起走唤醒后循环）");
            try { Core.CrashTrace.Mark($"环绕轨道：{why} 强制唤醒（她的回合={boss.TurnNumber}）"); }
            catch { /* 纯诊断 */ }
            try { UI.BossHandUi.RefreshForce(boss); }
            catch (Exception e) { Logger.Log("[CharBoss] 环绕轨道：强制唤醒后刷新意图失败（忽略）: " + e.Message); }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 环绕轨道：强制唤醒失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 记一个「玩家打出过无色牌的回合」。同一回合重复调用只算一次。
    /// 由 <see cref="CountColorlessTurnPatch"/> 调。
    /// </summary>
    internal static void NoteColorlessPlay(int playerTurnNumber, CharBossMonster boss)
    {
        try
        {
            if (Awake) return;                       // 已经唤醒：不再数
            if (CountedTurn == playerTurnNumber) return;   // 这个回合已经算过
            CountedTurn = playerTurnNumber;

            ColorlessTurns++;
            Logger.Log($"[CharBoss] 环绕轨道：第 {playerTurnNumber} 回合打出了无色牌（去重键=她的回合号） ⇒ " +
                       $"已累计 {ColorlessTurns}/{TurnsToWake} 个回合（计数倒数到 {Remaining(ColorlessTurns)}）");

            // 层数是**倒数**：5 → 4 → … → 1（用户 2026-11-05：「计数好像不支持 0，改成倒数吧」）。
            SyncAmount(boss);

            if (ColorlessTurns < TurnsToWake) return;

            // 唤醒：她的下一份计划（= 下一个玩家回合开始时的规划）就用「唤醒后 A」。
            // 计划是按 `TurnNumber` 取的，而这个数在她回合结束前不会变 ⇒ +1 正好是下一份计划。
            WakeTurn = Math.Max(1, boss.TurnNumber) + 1;
            // ★ 2026-12-11（用户）：进二阶段 ⇒ BGM 切到仪式兽二阶段（两端同一时点）
            try { Core.BossBgm.OnBombardWoke(); } catch { /* BGM 失败绝不影响战斗 */ }
            // ★ v0.2.1332：场景也一起变（战斗房里那具背景特效骨架，原版仪式兽进二阶段就是这么演的）
            try { Patches.BombardPhase2ScenePatch.RefreshNow(); } catch { /* 场景失败绝不影响战斗 */ }
            Logger.Log($"[CharBoss] 环绕轨道：无色牌回合攒够 {TurnsToWake} 个 ⇒ **她醒了**" +
                       $"（下一份计划起用唤醒后循环；此后轰击反过来打她自己）");
            // ★ v0.2.1107：同步落盘的面包屑（玩家 2026-12-06：「轰击储联机醒来卡退」）——
            //   进程被强杀/闪退时 mod_log 的缓冲会丢，`characterbosses_trace.txt` 不会。
            try { Core.CrashTrace.Mark($"环绕轨道：她醒了（她的回合={boss.TurnNumber}，WakeTurn={WakeTurn}）"); }
            catch { /* 纯诊断 */ }

            // 倒数减到 0 ⇒ **不再显示数字**（`StackType` 已经由 `Awake` 切回 `Single`）。
            // 同时刷一次左侧意图栏：**这一回合**轰击就已经反过来打她自己了，那条「轰击」意图必须立刻消失
            //（用户 2026-11-05：「计数满了 5 的那回合，轰击的意图应该消失」）。
            SyncAmount(boss);
            try { UI.BossHandUi.RefreshForce(boss); }
            catch (Exception e) { Logger.Log("[CharBoss] 环绕轨道：刷新意图栏失败（忽略）: " + e.Message); }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 环绕轨道计数失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 她（敌方侧）回合开始时对一次账：锁定的玩家换了就补发 1 层「光谱偏移」。
    /// 放在这里而不是帧回调里，是因为它必须**两端同时且只发生一次**。
    /// </summary>
    public override async Task AfterSideTurnStart(MegaCrit.Sts2.Core.Combat.CombatSide side,
                                                 IReadOnlyList<Creature> participants,
                                                 MegaCrit.Sts2.Core.Combat.ICombatState combatState)
    {
        try
        {
            if (Owner == null) return;
            if (side != Owner.Side) return;             // 只在**她这一侧**回合开始
            var boss = Owner.Monster as Monsters.CharBossMonster;
            if (boss == null) return;
            await EnsureSpectrumForLockedAsync(
                new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext(), boss);
        }
        catch { /* 绝不影响战斗 */ }
    }

    /// <summary>上一次计数的玩家回合号（同一回合重复出无色牌只算 1 次）。</summary>
    private static int CountedTurn = -1;

    /// <summary>
    /// `Hook.AfterCardPlayed` 前缀：**真人玩家**打出**无色牌**时记一个回合。
    /// 只对我们这只「轰击储」生效（按 `SpecialPowerForAct` 判断，其它 Boss 零影响）。
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
    internal static class CountColorlessTurnPatch
    {
        [HarmonyPrefix]
        public static void Prefix(CardPlay cardPlay)
        {
            try
            {
                var card = cardPlay?.Card;
                if (card == null) return;

                // ★ v0.2.1107（玩家 2026-12-06：「破灭闪退」）：破灭（`HAVOC`，铁甲战士：打出抽牌堆顶的牌
                //   并消耗）走的是 `CardCmd.AutoPlay` —— 正是我们 `AutoPlayTargetForRealPlayerPatch` 动过的那条链。
                //   这里在**打出瞬间**同步落盘一行：崩溃后 `characterbosses_trace.txt` 的最后一行如果是它，
                //   就说明崩在破灭的自动出牌链里，而不是别的地方。
                try
                {
                    string havocEntry = string.Empty;
                    try { havocEntry = card.Id?.Entry ?? string.Empty; } catch { havocEntry = string.Empty; }
                    if (havocEntry == "HAVOC")
                        Core.CrashTrace.Mark("破灭（HAVOC）打出 ⇒ 接下来是自动出牌链");
                }
                catch { /* 纯诊断 */ }

                var owner = card.Owner?.Creature;
                if (owner == null) return;
                if (owner.Monster != null) return;            // 她（影子玩家）自己打的不算，宠物也不算

                // 只认「无色牌」：卡池是 `ColorlessCardPool`
                bool colorless = false;
                try { colorless = card.Pool is ColorlessCardPool; } catch { colorless = false; }
                if (!colorless) return;

                var boss = FindBombardBoss(owner);
                if (boss == null) return;                    // 场上没有「轰击储」⇒ 什么都不做

                // ★ 用户 2026-11-05：「轰击储的特殊效果也是单体的」⇒ 只数**被她锁定的**那位玩家的无色牌
                if (!Core.BossLockOn.SpecialEffectAppliesTo(boss, owner.Player)) return;

                // ★ v0.2.1056（用户 2026-12-05：「我怀疑主机和客机的计数不同（比如有一端算成了
                //   所有人打无色牌的回合数）」）：去重用的「回合号」以前取的是**玩家自己的**
                //   `PlayerCombatState.TurnNumber` —— 多人时那是**按人**编号的，两个客户端在不同时刻
                //   读到的值可能不一样/交错，于是同一轮可能被算成两轮 ⇒ 一端提前攒满 5 个回合 ⇒
                //   他第 3 回合就开始打自己（另一端还在第 5 回合）⇒ 不同步。
                //   现在改用**她的**回合号（`boss.TurnNumber`，同一只生物、两端同步）作为去重键，
                //   两端必然算出同一串递增序号。
                int herTurn = 0;
                try { herTurn = boss.TurnNumber; } catch { herTurn = 0; }
                if (herTurn <= 0)
                {
                    try { herTurn = owner.Player?.PlayerCombatState?.TurnNumber ?? 0; } catch { herTurn = 0; }
                }
                NoteColorlessPlay(herTurn, boss);
            }
            catch { /* 绝不影响战斗 */ }
        }

        /// <summary>场上有没有「轰击储」（带有 <see cref="BossOrbitalBombardPower"/> 的我们的 Boss）。</summary>
        private static CharBossMonster? FindBombardBoss(Creature anyPlayerCreature)
        {
            try
            {
                var combat = anyPlayerCreature.CombatState;
                if (combat == null) return null;
                foreach (var enemy in combat.Enemies)
                {
                    if (enemy?.Monster is not CharBossMonster boss) continue;
                    if (boss.Creature == null) continue;
                    if (boss.Creature.GetPower<BossOrbitalBombardPower>() == null) continue;
                    return boss;
                }
            }
            catch { /* 忽略 */ }
            return null;
        }
    }
}
