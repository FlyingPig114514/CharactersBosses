using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Powers;

/// <summary>
/// 第一幕「黑球机」（`DEFECT_DARK`）**重做后的特殊效果「群起攻之」**（v0.2.1531，用户 2026-12-21 口述，
/// 逐字原话见 `docs/plans/boss-defect-blackorb-redo.md` §1）。
///
/// 设计口径（用户）：
///   · 战斗开始时，**3 只双尾鼠**（原版 `TwoTailedRat`）为了获得故障机器人的「天选芝士」来**帮玩家**：
///     它们替玩家承受未被格挡的伤害、会被故障机器人的暗黑充能球优先锁定；
///   · 它们属于**玩家的宠物**，身上有「为你而死」「无瑕」「护卫」；
///     承伤优先级 **瓦皮＞双尾鼠＞奥斯提**；群攻牌不会额外对它们生效；
///   · 它们的血量 / 意图 / 随进阶变化**与原版一致**，会召唤新的同伴（新同伴同样成为玩家的宠物）；
///     行动时机 = **所有玩家回合结束后、所有敌方回合开始前**；
///   · 故障机器人的「分离」击杀宠物同样会为其增加能量（原版 Fatal）；
///   · 故障机器人死亡时：若**某位玩家**身上也有「天选芝士」 ⇒ 它们**立刻转阵营**（同一场战斗）并移除
///     那三颗宠物 power，血量/意图不变，开始攻击（该玩家 / 所有持芝士的玩家）；
///     若没有任何玩家有天选芝士 ⇒ 它们**直接消失**。
///   · 多人：它们转阵营后的意图**只作用在持有天选芝士的玩家**身上（不是全体玩家）；它们与所有 Boss 都死才结束。
///
/// ⚠ **当前落地状态（分阶段）**：本文件目前只挂了那颗特殊效果本体（type / 标题 / 说明），
///   双尾鼠的召唤、AI 驱动、转阵营、以及在意图 / 伤害预览里的账 **还没接**（见 §2 的 B/C/D 三块）。
///   下一步接的落点：
///     1. `AfterApplied` 里 `PlayerCmd.AddPet<TwoTailedRat>(player)` ×3 + `DieForYouPower`（无瑕 / 护卫由
///        `PetsDebuffGuard` / `PetOrbGuard` 自动补）；
///     2. 在 `CombatManager.AfterAllPlayersReadyToEndTurn` 之后 `await rat.TakeTurn()` 驱动它们的原版 AI；
///     3. 黑球机 `AfterDeath`：有玩家带 `ChosenCheese` 就把双尾鼠从 `Pets` 里摘掉、清掉三颗宠物 power、
///        翻到敌方侧；否则直接从战斗里移除；
///     4. `BossScriptPlanner` / `IntentGraphCompat` 的能量账：超临界态 +4、双倍能量翻倍、
///        **分离击杀双尾鼠 +3**。
/// </summary>
public sealed class BossRatPackPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>这场战斗里「群起攻之」是不是已经派过双尾鼠 / 挂过死亡钩子了（幂等）。</summary>
    private static readonly HashSet<Creature> Armed = new();

    /// <summary>
    /// 战斗开始时（框架按 `SpecialPowerByAct[0]` 挂上这颗 power）：
    /// ① 给每位真人玩家召唤 **3 只双尾鼠宠物**（`Core/BossRats.cs`）；
    /// ② 给黑球机自己挂一次「死亡 → 双尾鼠转阵营 / 消失」的事件。
    /// </summary>
    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        try
        {
            var owner = Owner;
            if (owner == null) return;
            if (Armed.Contains(owner)) return;
            Armed.Add(owner);

            // ⚠ v0.2.1533 实测：`AfterApplied` 这一刻战斗还没「进行中」⇒ `PlayerCmd.AddPet` 抛
            //   `Attempted to add a creature outside of combat.` ⇒ 真正的召唤挪到**玩家第一回合开始**
            //   （见下面的 `BeforeSideTurnStart`；那时战斗肯定在跑）。

            try
            {
                owner.Died += dead =>
                {
                    try
                    {
                        var task = BossRats.OnBossDiedAsync(owner.Monster as Monsters.CharBossMonster, null);
                        if (task != null) _ = task.ContinueWith(t => Log("死亡结算异常: " + t.Exception?.Message));
                    }
                    catch (Exception e) { Log("死亡回调异常: " + e.Message); }
                };
            }
            catch (Exception e) { Log("挂死亡事件失败: " + e.Message); }
        }
        catch (Exception e) { Log("AfterApplied 失败: " + e.Message); }
    }

    /// <summary>派过双尾鼠的战斗（幂等，一次就够）。</summary>
    private static readonly HashSet<Creature> Spawned = new();

    /// <summary>
    /// **玩家第一个回合开始**时召唤 3 只双尾鼠宠物。
    /// 为什么不在 `AfterApplied`：那一刻 `CombatManager.IsInProgress` 还是 false ⇒
    /// `PlayerCmd.AddPet` 会抛 `Attempted to add a creature outside of combat.`（v0.2.1532 实测）。
    /// </summary>
    public override async Task BeforeSideTurnStart(
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext choiceContext,
        MegaCrit.Sts2.Core.Combat.CombatSide side,
        IReadOnlyList<Creature> participants,
        MegaCrit.Sts2.Core.Combat.ICombatState combatState)
    {
        try
        {
            if (side != MegaCrit.Sts2.Core.Combat.CombatSide.Player) return;
            var owner = Owner;
            if (owner == null) return;
            if (!Spawned.Add(owner)) return;
            await BossRats.SpawnAsync(owner.Monster as Monsters.CharBossMonster, choiceContext);
        }
        catch (Exception e) { Log("召唤双尾鼠失败: " + e.Message); }
        // ★ v0.2.1540（用户 2026-12-22：「我方老鼠不显示意图（我希望他们显示）」）：
        //   原版只在玩家回合开始给**敌人**刷意图，玩家侧宠物没人刷 ⇒ 这里每回合给我们的双尾鼠补上
        //   （掷下一手 + `NCreature.RefreshIntents()`，见 `BossRats.PrepareAlliedIntents`）。
        //   放在召唤之后（同一钩子），第 1 回合也能立刻显示。
        try
        {
            if (side == MegaCrit.Sts2.Core.Combat.CombatSide.Player)
                BossRats.PrepareAlliedIntents(combatState);
        }
        catch { /* 纯显示 */ }
    }

    private static int _logs;

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 40) return;
            Logger.Log("[CharBoss] 群起攻之：" + message);
        }
        catch { /* 忽略 */ }
    }
}
