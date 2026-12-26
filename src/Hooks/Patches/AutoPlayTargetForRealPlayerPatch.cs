using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using HarmonyLib;

namespace CharacterBosses.Patches;

/// <summary>
/// **自动出牌「没给目标」时，替它补一个相反阵营的目标** —— 两侧都管。
///
/// 玩家反馈（2026-11-02）：
/// > 「打炼药猎的时候用**倾泻**打**巨石**疑似只打自己。我战士玩的少，倾泻应该不会打自己的吧」
///
/// 链路（反编译核对）：
///   1. 「倾泻」`Cascade.OnPlay` → `CardPileCmd.AutoPlayFromDrawPile(ctx, Owner, N, Top, false)`，
///      从**摸牌堆顶**把牌自动打出去；
///   2. 那些牌走 `CardCmd.AutoPlay(ctx, card, **target: null**)`；
///   3. 原版给 null 目标找靶的条件是 `HittableEnemies` 里
///      `c.IsPlayer && c != card.Owner.Creature` —— **它只对「怪物驾驶的牌」成立**；
///      一旦出牌方是真人玩家（敌方阵营里没有 `IsPlayer` 的候选），就**挑不到人**，
///      于是落回目标 = 自己（这就是「巨石砸自己」）。
///
/// 所以这里统一兜底（只在**没给目标**时动手，有目标一律不碰）：
///   · 拥有者是**真人玩家** ⇒ 补「Boss 侧」里第一个活着的；
///   · 拥有者是**我们的 Boss**（影子玩家）⇒ 补「玩家侧」里第一个活着的
///     （优先它锁定的那位，和跟踪锁定同一口径）；
///   · 其它（原版怪物 / 别的模组）⇒ 不动，保持原样。
///
/// 这样不管「这张牌到底是谁的、从哪个牌堆被自动打出来」，都不会再砸到自己人。
/// </summary>
[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.AutoPlay))]
internal static class AutoPlayTargetForRealPlayerPatch
{
    [HarmonyPrefix]
    public static void Prefix(CardModel card, ref Creature target)
    {
        try
        {
            // ★★ v0.2.1192：动手**之前**的 target。
            //   原版 `CardCmd.AutoPlay` 只在 `target == null` 时才
            //   `Rng.CombatTargets.NextItem(HittableEnemies)`；我们一旦替它填上 target，
            //   那一次消耗就消失了。而「填不填得上」在本模组里依赖本机记账（锁定表 /
            //   `BossOrbitalBombardPower.Awake` / 竞技场判定）⇒ 两端可能一端填、一端不填
            //   ⇒ 同一张牌随机数次数 1 vs 0 ⇒ 联机不同步。
            //   所以凡是我们替它填，都要用 `AutoPlayTargetRngParity` 把那次消耗补回去。
            var targetBefore = target;

            // ★ 一层「轰击储」的「环绕轨道」：**唤醒之后，轰击的伤害反过来打她自己**。
            //   轰击（`Bombardment`）是 `AfterAutoPrePlayPhaseEnteredEarly` 里
            //   `CardCmd.AutoPlay(ctx, this, target: null)` 自动打出来的 ⇒ 这里把目标直接改成她本人，
            //   于是整张牌（攻击动画、力量/易伤、格挡）都按「打她自己」结算。
            //   ⚠ 必须在「target == null」那道检查**之前**判断：原版正是给 null 才走到下面挑玩家那一步。
            //
            // ★ v0.2.1106（玩家 2026-12-06 联机反馈「轰击储醒来时稳定触发」）：
            //   两条分支都记一行「两端逐字可比」的目标判定（锁定对象 / 兜底对象 / 花名册 / 她的回合号）。
            //   以前只打一句「这一发反过来打她自己」，两端一对比什么都看不出来。
            if (SafeEntry(card) == "BOMBARDMENT"
                && card.Owner?.Creature?.Monster is Monsters.CharBossMonster bombardBoss
                && bombardBoss.Creature != null)
            {
                if (CharacterBosses.Powers.BossOrbitalBombardPower.Awake)
                {
                    target = bombardBoss.Creature;
                    // ★ v0.2.1192：Awake 是本机静态状态 ⇒ 必须补掉原版那次随机消耗（见上）
                    AutoPlayTargetRngParity.BurnIfWeSupplied(card, targetBefore, "轰击·环绕轨道已唤醒 → 打她自己");
                    NoteBombardTarget(bombardBoss, "她自己（反噬）");
                    MarkAutoPlay("BOMBARDMENT 已唤醒 ⇒ 目标改成她自己（反噬）");
                    return;
                }
                // ★★★ v0.2.1630（2026-12-22 四人联机不同步，RitsuLib 诊断包实证）：**未唤醒的轰击我们
                //   不再自己填目标**，一律交还原版。
                //
                //   现场（第二回合 `After enemy turn end`，checksum 44）：
                //     · 三端的动作序列逐字一致，`RandomTarget` 只差 **1 次**（客机 83 / 房主 82）；
                //     · 三端都记着「补成玩家侧 <故障机器人>（依据=她锁定的那位）」，可**故障机器人自己
                //       那台机器**上 `Hook.BeforeCardPlayed` 里的 `cardPlay.Target` 已经是**收藏家**
                //       ⇒ 那一发轰击打到了收藏家（收藏家 30 格挡 → 16、故障机器人 12 格挡一点没掉），
                //       房主那边打的是被锁定的故障机器人（12 格挡吃光 + 2 血）。
                //     · 也就是说：**我们替它填上的目标在中途被换成了随机挑的那位，还多滚了一次**
                //       `Rng.CombatTargets` —— 而这只发生在「她锁定的那位正好是本机玩家」的那一端。
                //
                //   所以改成：**不再填** ⇒ 原版 `CardCmd.AutoPlay` 自己滚 1 次 `CombatTargets`
                //   （每端都是 1 次，随机数次数天然一致，不需要 `BurnIfWeSupplied` 补偿）；
                //   真正的落点改到 `Hook.BeforeCardPlayed` 前缀里统一钉成「她锁定的那位」
                //   （见 `BombardVictimPinPatch`）—— 无论中间谁动过 `target`，落点都必然一致。
                //   ⚠ 唤醒（`Awake`）那条「掉头打她自己」不走这里，仍由上面那一支负责（它填的是她本人，
                //     不是随机挑的，必须自己补掉原版那一次滚 —— 见 `BurnIfWeSupplied`）。
                NoteBombardTarget(bombardBoss, "未唤醒 ⇒ 目标交还原版随机（不填），落点由 BeforeCardPlayed 钉成她锁定的那位");
                if (_bombardHandoverLogs++ < 6)
                {
                    Logger.Log("[CharBoss] 轰击（未唤醒）：目标**不再由我们填** ⇒ 交还原版 `Rng.CombatTargets` 滚一次" +
                               "（每端各 1 次 ⇒ 次数恒等），落点稍后在 `Hook.BeforeCardPlayed` 钉成「她锁定的那位」" +
                               $"｜锁定={SafeName(LockedPlayer(bombardBoss))}");
                }
                return;
            }

            if (target != null || card == null) return;                  // 已经有目标：一律不碰

            // ★ v0.2.1107：**同步落盘**的面包屑（缓冲区丢掉时靠它定位崩溃点）。
            //   「破灭（HAVOC）」= 打出抽牌堆顶那张牌并消耗，那条链就是从这里进来的。
            MarkAutoPlay($"{SafeEntry(card)}（拥有者 {SafeName(card.Owner?.Creature)}，原有目标={(target == null ? "无" : SafeName(target))}，" +
                         $"类型={card.TargetType}）");

            if (card.TargetType != TargetType.AnyEnemy) return;          // 只补「需要敌方目标」的攻击牌

            var owner = card.Owner?.Creature;
            if (owner == null) return;

            var combat = owner.CombatState;
            if (combat == null) return;

            Creature? picked = null;
            string side;
            string why = "没判定";
            if (owner.Monster == null && owner.Player != null)
            {
                // ★★ v0.2.1190（玩家 2026-12-10：「干嘛老想改人家原版的破灭呀」「原版那个没目标的你不要乱改」）：
                //   这一支命中的是**真人玩家自己的牌**被自动打出（最典型：破灭 `HAVOC` 打出抽牌堆顶那张）。
                //   原版这种牌本来就「没目标 ⇒ 由原版自己挑」，我们去替他挑会造成两件事：
                //     ① 观感错（打到了不该打的人）；
                //     ② 原版那次「随机选目标」被我们跳过 ⇒ 两端 `Rng.CombatTargets` 消耗次数不同 ⇒ 联机不同步。
                //   所以这里**一律不碰真人玩家的自动出牌**，交还原版。
                MarkAutoPlay($"{SafeEntry(card)}：真人玩家的自动出牌 ⇒ 目标交还原版（我们不参与）");
                return;
            }
            else if (owner.Monster is Monsters.CharBossMonster boss)
            {
                side = "玩家侧";

                // ★★ v0.2.1157（用户 2026-12-09：「轰击储和仪式兽对打，为什么储君没法对仪式兽造成伤害」）：
                //   竞技场里**没有可打的真人玩家** —— 那位是本机玩家/看客，斗兽场把那笔伤害结算成 0
                //   （日志：`自动出牌没给目标：BOMBARDMENT … 补成玩家侧 P#808eb0` ⇒ 仪式兽一点血都不掉）。
                //   轰击的每一次「复燃」都是从这里进来的（`AfterAutoPrePlayPhaseEnteredEarly` →
                //   `CardCmd.AutoPlay(ctx, this, target: null)`）⇒ 必须先问「同场另一只怪物」。
                //   ⚠ 正常对局 `NoRealPlayers` 恒 false ⇒ 下面一个字节都不变。
                if (CharacterBosses.Core.ArenaCompat.NoRealPlayers)
                {
                    var arenaOpp = CharacterBosses.Core.ArenaCompat.OpponentOf(boss);
                    if (arenaOpp != null)
                    {
                        picked = arenaOpp;
                        side = "竞技场对手";
                        why = "竞技场：同场另一只怪物（真人玩家是看客，打过去结算成 0）";
                    }
                }

                // ★★ v0.2.1063（玩家 2026-12-02 第三次联机报告：「觉醒者显示轰击打到自己
                //   （轰击储锁定的不是他），然后他就掉线了」）：
                //   以前这里是 `LockedPlayer(boss) ?? FirstAlivePlayer(combat)` —— 而
                //   `FirstAlivePlayer` 取的是**本机 `combat.Players` 顺序**里的第一个，
                //   那个顺序主客两端不保证一致 ⇒ 锁还没算出来的那一帧（开局 / 有人掉线重连时常见），
                //   两端会各自挑一个不同的人 ⇒ 同一手「轰击」一端打 A、一端打 B ⇒ 血量分叉 ⇒ 掉线。
                //   现在兜底改成 `BossLockOn.StableFirstAlivePlayer`（读 `RunState.Players`、按 NetId 升序）
                //   ⇒ 两端 guaranteed 同一个人。日志里也会写清这次用的是「她锁定的」还是「兜底」。
                if (picked == null)
                {
                    var locked = LockedPlayer(boss);
                    if (locked != null)
                    {
                        picked = locked;
                        why = "她锁定的那位";
                    }
                    else
                    {
                        var stable = Core.BossLockOn.StableFirstAlivePlayer(combat);
                        if (stable?.Creature != null)
                        {
                            picked = stable.Creature;
                            why = "兜底：RunState 花名册按 NetId 升序的第一个活人";
                        }
                        else why = "兜底：找不到可用的真人玩家";
                    }
                }
            }
            else
            {
                return;                                                   // 原版怪物 / 别的模组：不动
            }

            if (picked == null) return;
            target = picked;
            // ★★ v0.2.1192：我们替原版挑了目标 ⇒ 原版那次 `Rng.CombatTargets.NextItem` 不会跑了。
            //   这里把**同一次消耗**补上（值丢弃），于是「我们填」与「原版自己滚」对随机数的
            //   消耗次数一样多 ⇒ 两端不会再因为「谁填得上、谁填不上」而错位。
            AutoPlayTargetRngParity.BurnIfWeSupplied(card, targetBefore, side + "：" + why);
            Logger.Log($"[CharBoss] 自动出牌没给目标：{SafeEntry(card)}（拥有者 {SafeName(owner)}）⇒ " +
                       $"补成{side} {SafeName(picked)}（依据={why}）｜花名册(NetId 升序)={RosterPrint(combat)}");
        }
        catch { /* 忽略：判断不了就留给原版 */ }
    }

    /// <summary>
    /// **联机诊断**（v0.2.1106）：轰击的目标判定打成一行两端逐字可比的话。
    ///
    /// 玩家 2026-12-06 反馈「轰击储醒来时稳定触发（联机 bug）」。醒来前她的轰击打**被锁定的玩家**，
    /// 醒来后反过来打**她自己** —— 两条分支的判定一旦两端不同（锁定对象不同、兜底对象不同、
    /// 或者一端 Awake 一端没醒来），就会一端打 A、另一端打自己 ⇒ 当场分叉。
    /// 这行把「锁定对象 / 兜底对象 / 本机实际目标 / 花名册 / 她的回合号 / Awake 三件套」全打出来，
    /// 两份 mod_log 对齐同一回合一比即可定性。
    /// </summary>
    private static int _bombardLogs;

    /// <summary>「轰击交还原版随机」那条日志的条数上限（v0.2.1630）。</summary>
    private static int _bombardHandoverLogs;

    /// <summary>
    /// ★★★ v0.2.1630：**轰击（未唤醒）该打谁** —— 「她锁定的那位」，拿不到就退回
    /// `BossLockOn.StableFirstAlivePlayer`（读 `RunState` 花名册、按 NetId 升序，两端必然同一个人）。
    /// 两处共用同一份判据：`CardCmd.AutoPlay` 前缀（已不再填）与 `Hook.BeforeCardPlayed` 前缀
    /// （真正把 `cardPlay.Target` 钉成它，见 <see cref="BombardVictimPinPatch"/>）。
    /// </summary>
    internal static Creature? BombardVictim(Monsters.CharBossMonster? boss)
    {
        if (boss == null) return null;
        // ★★★ v0.2.1658（用户 2026-12-26：「仪式兽 vs 轰击储时，储君的轰击怎么会打自己的瓦皮啊？」）：
        //   **怪物互殴（斗兽场 / 斗蛐蛐）里「她锁定的那位玩家」是那个被藏起来的看客** ——
        //   照旧钉成玩家的话，这一发轰击就落在一个不参与战斗的假玩家身上（伤害结算成 0），
        //   而真正的对手靠别的路径才吃到伤害（那一版里连自家瓦皮都被卷进去）。
        //   ⇒ 竞技场里直接钉成「对面那只怪」（`ArenaCompat.OpponentOf`：斗兽场按克隆方、斗蛐蛐按 duel slot）。
        try
        {
            if (CharacterBosses.Core.ArenaCompat.NoRealPlayers)
            {
                var opp = CharacterBosses.Core.ArenaCompat.OpponentOf(boss);
                if (opp != null) return opp;
            }
        }
        catch { /* 判不了就按原来的路 */ }
        var locked = LockedPlayer(boss);
        if (locked != null) return locked;
        try
        {
            var combat = boss.Creature?.CombatState;
            if (combat != null)
            {
                var stable = Core.BossLockOn.StableFirstAlivePlayer(combat);
                if (stable?.Creature != null) return stable.Creature;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>「自动出牌目标」面包屑的条数上限（同步落盘，别无限写）。</summary>
    private static int _marks;

    /// <summary>
    /// **硬崩溃也要留痕**（v0.2.1107，玩家 2026-12-06：「破灭闪退」「轰击储联机醒来卡退」）。
    ///
    /// `Logger.Log` 是**带缓冲**的，进程被强杀/闪退时最后几行会丢；
    /// `CrashTrace.Mark` 是 `WriteThrough + Flush(true)` 的同步落盘 ⇒
    /// 崩溃后看 `characterbosses_trace.txt` 的最后一行，就知道卡在**哪一次自动出牌**上。
    /// 「破灭（`HAVOC`）」正是走这条链（打出抽牌堆顶那张牌 → `CardCmd.AutoPlay`），
    /// 所以这里每次判定都记一行（上限 800 条，纯诊断）。
    /// </summary>
    private static void MarkAutoPlay(string what)
    {
        try
        {
            if (_marks++ > 800) return;
            Core.CrashTrace.Mark("AutoPlay：" + what);
        }
        catch { /* 纯诊断 */ }
    }

    private static void NoteBombardTarget(Monsters.CharBossMonster boss, string chosen)
    {
        try
        {
            if (_bombardLogs++ > 40) return;
            var combat = boss.CombatState;
            ulong lockedNet = 0, stableNet = 0;
            try { lockedNet = Core.BossLockOn.TargetFor(boss)?.NetId ?? 0UL; } catch { lockedNet = 0; }
            try { stableNet = Core.BossLockOn.StableFirstAlivePlayer(combat)?.NetId ?? 0UL; } catch { stableNet = 0; }
            int turn = 0;
            try { turn = boss.TurnNumber; } catch { turn = 0; }
            Logger.Log(
                $"[CharBoss] 环绕轨道·轰击目标：她的回合={turn} 已唤醒={CharacterBosses.Powers.BossOrbitalBombardPower.Awake}" +
                $"（WakeTurn={CharacterBosses.Powers.BossOrbitalBombardPower.WakeTurn}" +
                $" ColorlessTurns={CharacterBosses.Powers.BossOrbitalBombardPower.ColorlessTurns}）" +
                $" | 锁定=P#{lockedNet:x6} 兜底(NetId 升序)=P#{stableNet:x6}" +
                $" | 本机目标={chosen} | 花名册={RosterPrint(combat)}" +
                $" | 她 HP={boss.Creature?.CurrentHp}/{boss.Creature?.MaxHp}");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>两端必须逐字一致的花名册指纹（按 NetId 升序，见 <c>BossLockOn.RealPlayers</c>）。</summary>
    private static string RosterPrint(ICombatState combat)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in Core.BossLockOn.RealPlayers(combat))
            {
                if (p?.Creature == null) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append("P#").Append(p.NetId.ToString("x6"));
                sb.Append(p.Creature.IsAlive ? "+" : "-");
            }
            return sb.Length == 0 ? "-" : sb.ToString();
        }
        catch { return "?"; }
    }

    private static Creature? FirstAlive(IReadOnlyList<Creature>? list)
    {
        try
        {
            if (list == null) return null;
            foreach (var each in list)
            {
                if (each == null) continue;
                try { if (each.IsAlive) return each; } catch { /* 下一个 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>玩家侧第一个活着的**真人玩家**（跳过随从/宠物）。</summary>
    private static Creature? FirstAlivePlayer(ICombatState? combat)
    {
        try
        {
            foreach (var player in Core.BossLockOn.RealPlayers(combat))
            {
                var creature = player?.Creature;
                if (creature == null) continue;
                try { if (creature.IsAlive) return creature; } catch { /* 下一个 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>她锁定的那位玩家（没有就 null）。</summary>
    private static Creature? LockedPlayer(Monsters.CharBossMonster boss)
    {
        try
        {
            var locked = Core.BossLockOn.TargetFor(boss)?.Creature;
            if (locked != null && locked.IsAlive) return locked;
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static string SafeName(Creature? creature)
    {
        try { return creature?.Name ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// **「轰击醒来后反噬」的落点探针**（v0.2.1333，用户 2026-12-16：
/// 「轰击储醒后它的轰击应该转为打自己啊，怎么还打玩家？」）。
///
/// 日志实证（那一场 23:47:13 / 23:47:14）：
///   · `环绕轨道·轰击目标：… 已唤醒=True … 本机目标=她自己（反噬）` —— 上面那个 `AutoPlay` 前缀
///     **确实把 target 改成了她自己**；
///   · 可两秒后 `效果追踪 HP  Silent −11.25` —— 掉血的还是玩家。
/// 也就是说目标在我们**之后**某一步被换掉了（`CardCmd.AutoPlay` → `OnPlayWrapper` →
/// `Bombardment.OnPlay` → `DamageCmd.Attack(...).Targeting(cardPlay.Target)` → `AttackCommand.Execute`
/// → `CreatureCmd.Damage`）。
///
/// 这里就在每个环节各打一行，一眼看出是谁换的：
///   ① `Hook.BeforeCardPlayed`（`cardPlay.Target` 已经定下来那一刻）；
///   ② `AttackCommand.Execute`（攻击指令自己拿到的 `SingleTarget`）。
/// 只在「我们的 Boss 打 BOMBARDMENT」时打，最多 24 行。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeCardPlayed))]
internal static class BombardTargetProbeBeforePlayPatch
{
    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(CardPlay? cardPlay)
    {
        try
        {
            if (_logs > 24) return;
            var card = cardPlay?.Card;
            if (card == null) return;
            if (SafeEntryOf(card) != "BOMBARDMENT") return;
            if (card.Owner?.Creature?.Monster is not Monsters.CharBossMonster boss) return;
            _logs++;
            Logger.Log($"[CharBoss] 轰击探针①：BeforeCardPlayed 时 cardPlay.Target=" +
                       $"{SafeNameOf(cardPlay!.Target)}（她自己={SafeNameOf(boss.Creature)}；" +
                       $"Awake={CharacterBosses.Powers.BossOrbitalBombardPower.Awake}）");
        }
        catch { /* 纯诊断 */ }
    }

    internal static string SafeEntryOf(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    internal static string SafeNameOf(Creature? creature)
    {
        try { return creature?.Monster?.Id.Entry ?? creature?.Name ?? "空"; } catch { return "?"; }
    }
}

/// <summary>
/// 轰击探针②：攻击指令自己拿到的是谁（`AttackCommand.Execute` 一进门就看 `SingleTarget`）。
/// ⚠ `SingleTarget` / `IsSingleTargeted` / `IsMultiTargeted` / `IsRandomlyTargeted` 这几个成员
///   **0.111 / 0.113 上没有**（编译实测 CS1061：`AttackCommand` 未包含 `SingleTarget`），
///   所以这里全走反射 —— 三份实现都能编、拿不到就只打 `单目标=?`。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), nameof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand.Execute))]
internal static class BombardTargetProbeAttackPatch
{
    private static int _logs;
    private static bool _resolved;
    private static System.Reflection.PropertyInfo? _singleTargetProp;
    private static System.Reflection.FieldInfo? _singleTargetField;
    private static System.Reflection.PropertyInfo? _isSingleProp;
    private static System.Reflection.PropertyInfo? _isMultiProp;
    private static System.Reflection.PropertyInfo? _isRandomProp;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand);
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            _singleTargetProp = t.GetProperty("SingleTarget", F);
            _singleTargetField = t.GetField("_singleTarget", F);
            _isSingleProp = t.GetProperty("IsSingleTargeted", F);
            _isMultiProp = t.GetProperty("IsMultiTargeted", F);
            _isRandomProp = t.GetProperty("IsRandomlyTargeted", F);
        }
        catch { /* 纯诊断 */ }
    }

    [HarmonyPrefix]
    public static void Prefix(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance)
    {
        try
        {
            if (_logs > 24) return;
            var attacker = __instance?.Attacker;
            if (attacker?.Monster is not Monsters.CharBossMonster) return;
            var source = __instance!.ModelSource as CardModel;
            if (source == null || BombardTargetProbeBeforePlayPatch.SafeEntryOf(source) != "BOMBARDMENT") return;
            Resolve();
            _logs++;

            Creature? single = null;
            try { single = (_singleTargetProp?.GetValue(__instance) ?? _singleTargetField?.GetValue(__instance)) as Creature; }
            catch { /* 忽略 */ }
            string flags = "?";
            try
            {
                flags = $"{_isSingleProp?.GetValue(__instance)}/{_isMultiProp?.GetValue(__instance)}/" +
                        $"{_isRandomProp?.GetValue(__instance)}";
            }
            catch { /* 忽略 */ }

            Logger.Log($"[CharBoss] 轰击探针②：AttackCommand.Execute 开始 —— SingleTarget=" +
                       $"{BombardTargetProbeBeforePlayPatch.SafeNameOf(single)}" +
                       $"（单目标/多目标/随机 = {flags}）");
        }
        catch { /* 纯诊断 */ }
    }
}

/// <summary>
/// ★★★ v0.2.1630：**把「轰击（未唤醒）」的落点钉死成「她锁定的那位」**（`Hook.BeforeCardPlayed` 前缀）。
///
/// 为什么非在这里不可 —— 2026-12-22 四人联机的 RitsuLib 诊断包（checksum 44，
/// `After enemy turn end`）逐字段比对的结论：
///   · 我们在 `CardCmd.AutoPlay` 前缀里**确实**把 target 填成了故障机器人（三端都记着那行）；
///   · 可**故障机器人自己那台机器**上，`Hook.BeforeCardPlayed` 拿到的 `cardPlay.Target`
///     已经是**收藏家**（随机挑的），而且 `Rng.CombatTargets` 多滚了 1 次（83 vs 82）；
///   · 结果那一发轰击打到收藏家（30 格挡 → 16）、故障机器人的 12 格挡一点没掉；
///     房主与另一台客机打的是故障机器人（12 格挡吃光 + 2 血）⇒ 当场不同步。
///
/// ⇒ 改成两步：
///   ① `AutoPlay` 前缀**不再替它填目标**（交还原版滚 1 次，每端次数恒等）；
///   ② 这里在 `OnPlayWrapper` 刚建好 `CardPlay`、`card.OnPlay(...)` **之前**，把
///      `cardPlay.Target`（和 `CardModel.CurrentTarget`）统一钉成
///      <see cref="AutoPlayTargetForRealPlayerPatch.BombardVictim"/> 算出来的那个人。
///      即使中间有谁把 target 换过，落点也必然一致。
///
/// 只碰「我们的轰击储 · 未唤醒 · 关卡 BOMBARDMENT」；醒着（`Awake`）打她自己那条由
/// `BombardBacklashCardPlayTargetPatch` 负责；其它角色 / 真人玩家自己的「轰击」一个字节都不动。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeCardPlayed))]
internal static class BombardVictimPinPatch
{
    private static int _logs;
    private static bool _resolved;
    private static System.Reflection.PropertyInfo? _targetProp;
    private static System.Reflection.FieldInfo? _targetField;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Entities.Cards.CardPlay);
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            _targetProp = t.GetProperty("Target", F);
            _targetField = t.GetField("<Target>k__BackingField", F);
        }
        catch { /* 纯反射 */ }
    }

    private static void SetTarget(MegaCrit.Sts2.Core.Entities.Cards.CardPlay play, Creature value)
    {
        try
        {
            if (_targetProp != null && _targetProp.CanWrite) { _targetProp.SetValue(play, value); return; }
        }
        catch { /* 退回字段 */ }
        try { _targetField?.SetValue(play, value); } catch { /* 忽略 */ }
    }

    [HarmonyPrefix]
    public static void Prefix(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            var card = cardPlay?.Card;
            if (card == null) return;
            if (BombardTargetProbeBeforePlayPatch.SafeEntryOf(card) != "BOMBARDMENT") return;
            var owner = card.Owner?.Creature;
            if (owner?.Monster is not Monsters.CharBossMonster boss) return;      // 真人玩家自己的轰击不动
            string? variant = null;
            try { variant = boss.SpawnVariantKey; } catch { variant = null; }
            if (!string.Equals(variant, "REGENT_BOMBARD", StringComparison.Ordinal)) return;
            if (CharacterBosses.Powers.BossOrbitalBombardPower.Awake) return;     // 醒着 = 打她自己（另一条补丁）

            var want = AutoPlayTargetForRealPlayerPatch.BombardVictim(boss);
            if (want == null) return;

            var cur = cardPlay!.Target;
            bool changed = !ReferenceEquals(cur, want);
            if (changed)
            {
                Resolve();
                SetTarget(cardPlay, want);
                // 顺带把 `CardModel.CurrentTarget` 也改过来（power / 遗物读的是这一份）。
                // ⚠ 编译期它是只读属性 ⇒ 只能反射写；写不进也不影响伤害落点（落点看 `cardPlay.Target`）。
                try
                {
                    var cp = typeof(CardModel).GetProperty("CurrentTarget",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                        | System.Reflection.BindingFlags.NonPublic);
                    if (cp != null && cp.CanWrite) cp.SetValue(card, want);
                }
                catch { /* 忽略 */ }
            }

            if (_logs++ < 24)
            {
                int counter = -1;
                try
                {
                    var rng = card.Owner?.RunState?.Rng?.CombatTargets;
                    if (rng != null) counter = AutoPlayTargetRngParity.Counter(rng);
                }
                catch { counter = -1; }
                Logger.Log($"[CharBoss] 轰击落点钉定（未唤醒）：cardPlay.Target 原=" +
                           $"{BombardTargetProbeBeforePlayPatch.SafeNameOf(cur)} ⇒ 钉成 " +
                           $"{BombardTargetProbeBeforePlayPatch.SafeNameOf(want)}" +
                           $"（{(changed ? "**换过**：中间有人动过 target" : "本来就对")}）" +
                           $"｜CombatTargets 计数={counter}｜按她锁定的那位");
            }
        }
        catch { /* 纯兜底：判不了就交还原版 */ }
    }
}

