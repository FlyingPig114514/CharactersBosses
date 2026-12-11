using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 「**地狱狂徒**」（`Hellraiser`）对**我们的 Boss** 的落地（用户 2026-11-07 的「打击战」）。
///
/// 用户原话：
/// > 5. 地狱狂徒（下回合起，所有名字中包含打击的牌都会被自动免费打出，
/// >    注意多人时要打**被锁定的玩家**，而不是随机的玩家）
/// > 注意被地狱狂徒打出的打击会有特效
///
/// 为什么不能靠原版：这张牌是**能力牌**，它的自动打出挂在「抽到名字含打击的牌」那条钩子上，
/// 而那条钩子只派发给 `CombatState.Players` 里的**真人玩家** —— 影子玩家一辈子收不到
/// （和「缚魂命匣不给奥斯提」同一类问题）。所以由剧本**点名**哪些牌要走这条路
/// （`ScriptCard.HellraiserFree`），这里负责把它们**免费、打向被锁定玩家**地打出去。
///
/// 特效：走 `CardCmd.AutoPlay` 自带的出牌演出（卡面飞出去打人），并在打出前给目标一个受击提示，
/// 这样玩家能看出「这张不是我打的那张，是她自动打出来的」。
/// </summary>
internal static class HellraiserPlays
{
    /// <summary>Boss（CombatId）→ 这一回合里由地狱狂徒自动打出的牌（实例）。</summary>
    private static readonly Dictionary<int, HashSet<CardModel>> Free =
        new Dictionary<int, HashSet<CardModel>>();

    /// <summary>造牌时登记：这张牌由「地狱狂徒」自动免费打出。</summary>
    internal static void MarkFree(CharBossMonster? boss, CardModel? card)
    {
        try
        {
            if (boss?.Creature == null || card == null) return;
            int id = (int)boss.Creature.CombatId;
            if (!Free.TryGetValue(id, out var set))
            {
                set = new HashSet<CardModel>();
                Free[id] = set;
            }
            set.Add(card);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>这张牌是不是「地狱狂徒」要打的那张。</summary>
    internal static bool IsFree(CardModel? card)
    {
        try
        {
            if (card == null) return false;
            foreach (var set in Free.Values)
            {
                if (set.Contains(card)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>回合结束时清掉登记（下一回合会重新造牌、重新登记）。</summary>
    internal static void Clear(int combatId)
    {
        try { Free.Remove(combatId); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// 由地狱狂徒把这张牌打出去：**0 费**、**只打被跟踪锁定的那名玩家**、带一次受击提示。
    /// 返回 true = 已经由这里处理完（调用方不要再走普通出牌流程）。
    /// </summary>
    internal static async Task<bool> TryPlayAsync(CharBossMonster boss, PlayerCombatState pcs,
                                                  PlayerChoiceContext ctx, CardModel? card)
    {
        if (card == null || !IsFree(card)) return false;

        try
        {
            // 目标：**被跟踪锁定的那名玩家**（用户明确要求，不是随机）
            Creature? victim = null;
            try { victim = BossLockOn.TargetFor(boss)?.Creature; } catch { victim = null; }
            if (victim == null || !victim.IsAlive || victim.IsDead)
            {
                try { victim = BossPlanner.ChooseTarget(boss, card); } catch { victim = null; }
            }

            Logger.Log($"[CharBoss] 地狱狂徒：自动免费打出 {card.Id.Entry}" +
                       $" → {(victim == null ? "<无目标>" : victim.Name)}（目标=被锁定玩家）");

            // ★ v0.2.485（用户 2026-11-08：「地狱狂徒打出的打击还是要原版那种铁山靠 + 脚下浮刀的演出」）：
            //   反编译 `HellraiserPower.AfterCardDrawnEarly` 后确认：**原版根本没有单独的 VFX**，
            //   它就是 `CardCmd.AutoPlay(ctx, card, null)` —— 目标传 **null**（自动选），
            //   于是走的是这张打击牌自己的出牌动画（就是我们看到的那套动作）。
            //   我们之前①传了显式目标、②又额外调了 `TriggerAnim(victim, "Hit")`，
            //   后者会把出牌动画顶掉 ⇒ 看起来「没有特效」。现在**完全照原版**来。
            // ★ v0.2.488（用户 2026-11-08 实测：卡牌**卡在空中、不造成伤害**）：
            //   上一版为了「只保留铁山靠」去压 `CreatureCmd.TriggerAnim`，结果**打断出牌动画的等待链** ——
            //   卡面停在空中、伤害不结算。这条路不能走，先撤掉压制，恢复「正常出牌 + 正常伤害」。
            //   专属演出的正确做法留待下一版（需要拿到 `vfx/hellraiser_attack_vfx` 的真实播放入口）。
            // 演出：铁山靠（Cast）+ 脚下一小片刀阵；**不压制任何动画**（压制会卡住出牌链）
            try { CharacterBosses.Patches.HellraiserVfx.Spawn(boss.Creature, victim); }   // 刀阵挂在被打的敌人脚下
            catch { /* 特效失败不影响出牌 */ }
            // ★★ 2026-12-11（玩家联机反馈 v0.2.1206，复盘的铁证见
            //   `docs/plans/desync-2026-12-11-ironclad-strike.md`）：
            //   以前这里是 `AutoPlay(ctx, card, target: **null**)`，靠
            //   `Patches/AutoPlayTargetForRealPlayerPatch` 在前缀里把 target 填成被锁定的玩家，
            //   再用 `AutoPlayTargetRngParity` 把原版那次 `Rng.CombatTargets` 消耗补回去。
            //   实测（客人端）：**填进去的目标有一次没生效** ⇒ 原版自己滚了一次随机、
            //   挑到了没被锁定的 Fool ⇒ 那 4 点伤害从 Silent 的格挡挪到 Fool 的格挡，
            //   同时 `CombatTargets` 计数 +2（客人 14 / 房主 12）。
            //   ⇒ 不再依赖「填 target」这条脆弱链：**目标直接传进去**。
            //   原版只有在 target == null 时才会滚随机，传了目标两端都是 0 次滚，
            //   也就不用再补任何消耗 ⇒ 这一条链从此与随机数无关。
            // ★★ 2026-12-11 晚（自查 v0.2.1212 引入的洞）：**绝不要把 null 传进去**。
            //   原版只有在 `target == null` 时才会 `Rng.CombatTargets.NextItem(HittableEnemies)`；
            //   而「锁定对象解析出来没有」是**本机时点相关**的（战斗开始那一瞬 / 重连 / 有人掉线）。
            //   一旦一端解析到、另一端没解析到，就会变成「一端不滚、一端滚一次」⇒ 回合 1 第一个校验和就分叉。
            //   ⇒ 拿不到锁定对象时用**确定性兜底**（`StableFirstAlivePlayer`：RunState 花名册按 NetId 升序的第一个活人，
            //   两端必然同一个人），永远不给原版留 null。
            if (victim == null || !victim.IsAlive)
            {
                try { victim = BossLockOn.StableFirstAlivePlayer(boss.CombatState)?.Creature; }
                catch { victim = null; }
                if (victim != null)
                {
                    Logger.Log($"[CharBoss] 地狱狂徒：{card.Id.Entry} 拿不到锁定对象 ⇒ 用确定性兜底 " +
                               $"{victim.Name}（NetId 升序第一个活人；绝不传 null 给原版，否则两端随机数次数会差）");
                }
            }
            var task = CardCmd.AutoPlay(ctx, card, victim, AutoPlayType.Default);
            // ★★ v0.2.1195（联机不同步）：这里原来是 `Task.WhenAny(task, Task.Delay(8000))` ——
            //   又一个**墙钟**：一端到点、另一端没到点 ⇒ 下一张牌在上一张还没结算完时就开始
            //   ⇒ 两张牌并发交错 ⇒ 同一回合打出的牌数 / 段数两端不同。
            //   现在和 `PlayOne` 共用同一套**纯状态判据**（她死了 / 战斗结束 / 这张牌自己收尾了）。
            string giveUp = await CharBossMonster.WaitPlaySettledAsync(boss, task, card);
            if (giveUp.Length > 0)
            {
                Logger.Log($"[CharBoss] 地狱狂徒：{card.Id.Entry} 不等它的收尾（{giveUp}）" +
                           "（纯状态判据，不再用 8 秒墙钟）");
            }

            // 打出去的牌从手牌里挪走（AutoPlay 之后它可能还留在手牌栏）
            try
            {
                if (pcs.Hand.Cards.Any(c => ReferenceEquals(c, card)))
                {
                    pcs.Hand.RemoveInternal(card, true);
                    pcs.DiscardPile.AddInternal(card, -1, true);
                }
            }
            catch { /* 忽略 */ }

            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 地狱狂徒：自动打出失败（退回普通出牌: " + e.Message);
            return false;
        }
    }
}
