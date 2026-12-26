using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗蛐蛐 #4 修正：覆甲（`PlatingPower`）在竞技场里的发放时机**。
///
/// ==================== 用户实测（2026-12-09） ====================
/// > 「乐加维林族母的覆甲给予她格挡的时机似乎不对」
///
/// ==================== 根因 ====================
/// 反编译 `PlatingPower`：
/// <list type="bullet">
///   <item>`BeforeSideTurnEndEarly` ⇒ `GainBlock(Amount)`（**这一方回合结束时**发格挡）；</item>
///   <item>`AfterSideTurnStart` ⇒ 每回合按 `Decrement` 掉层。</item>
/// </list>
/// 原版是「玩家 vs 怪物」：怪物在**自己回合结束**拿到格挡，正好挡在下一次玩家攻击之前。
/// 而竞技场里**双方都是 `CombatSide.Enemy`** ⇒ 这一方的「回合结束」发生在**两只怪都打完**之后，
/// 而格挡又在**下一次这一方回合开始**时被清掉 ⇒
/// **格挡从头到尾没和任何一次攻击重叠过**（拿到手就等着被清），所以用户看着像「时机不对」。
///
/// ==================== 修法 ====================
/// 竞技场里**不发**原版那笔（`Patches/ArenaPlatingTimingPatch` 的前缀拦掉），改成
/// **对面阵营开始行动的那一刻**给对面的覆甲怪补一次格挡（<see cref="TopUpOpposing"/>）：
/// 于是「她要打它的时候，它的覆甲格挡已经在身上了」——和原版「轮到我打你之前你已经有格挡」等价。
/// 每只怪每回合最多补一次（按 `CombatState.RoundNumber` 记）。
///
/// ⚠ 只在 `ArenaCompat.NoRealPlayers` 下工作；正常对局一个字节都不动。
/// </summary>
internal static class ArenaPlating
{
    private static readonly Dictionary<Creature, int> GrantedRound = new();

    private static int _logs;

    /// <summary>换战斗时清空（由 `BossUiSession.Reset` 调）。</summary>
    internal static void Clear()
    {
        try { GrantedRound.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// **对面的覆甲怪开始/即将行动**：给「与 <paramref name="actor"/> 异阵营」里每只带覆甲的怪补一次格挡。
    /// </summary>
    internal static void TopUpOpposing(Creature? actor)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return;
            if (actor?.CombatState == null) return;
            var combat = actor.CombatState;
            int round = 0;
            try { round = combat.RoundNumber; } catch { round = 0; }

            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive || c.IsDead) continue;
                if (ReferenceEquals(c, actor)) continue;
                if (c.Monster == null) continue;
                try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }

                // ★ v0.2.1665：同阵营判据统一走 `ArenaCompat.SameFaction`（斗蛐蛐按它自己的 `DuelSlot`）。
                //   以前这里拿 `IsCloneMonster(a) == IsCloneMonster(b)` 判 —— 斗蛐蛐里两只怪都是 `false`，
                //   `false == false` 恒成立 ⇒ **每一次都被当成队友跳过** ⇒ 覆甲格挡一次都没补过
                //   （用户 2026-12-26：「乐加维林族母的覆甲不给予她格挡」，日志里只有「跳过」没有「补」）。
                bool sameFaction;
                try { sameFaction = ArenaCompat.SameFaction(c, actor); } catch { sameFaction = false; }
                if (sameFaction) continue;                             // 只补对面阵营

                var plating = c.GetPower<PlatingPower>();
                if (plating == null) continue;

                if (GrantedRound.TryGetValue(c, out int last) && last == round) continue;   // 这一回合补过
                GrantedRound[c] = round;

                decimal amount = 0m;
                try { amount = (decimal)plating.Amount; } catch { amount = 0m; }
                if (amount <= 0m) continue;

                if (_logs++ < 30)
                {
                    Logger.Log($"[CharBoss] 覆甲（竞技场）：{actor.Name} 要行动 ⇒ 给对面的 {c.Name} 补 " +
                               $"{amount} 点覆甲格挡（原版在「这一方回合结束」发，竞技场里那样永远挡不到任何攻击）");
                }
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    CreatureCmd.GainBlock(c, amount, ValueProp.Unpowered, null));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 覆甲（竞技场）补格挡失败（忽略）: " + e.Message);
        }
    }
}
