using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1760（用户 2026-12-30：「斗蛐蛐时放血战的自成型黏土给格挡的时间好像晚了一回合」）：
/// **斗蛐蛐里右边（后手）那只 Boss 的「下一回合格挡」类效果，改成在她**自己出手那一刻**结算。**
///
/// ## 反编译（斗蛐蛐 0.5.25 / 原版 0.115）
/// · 原版 `CombatManager.StartTurn` 对**每个开始回合的生物**无条件派一次
///   `Hook.AfterBlockCleared(combatState, creature)`（**不看它到底清没清格挡**）。
///   自成型黏土 `SelfFormingClayPower` / 坚韧 `ToricToughnessPower` / `BlockNextTurnPower` 这些
///   「下一回合获得格挡」的效果都挂在这个钩子上。
/// · 斗蛐蛐把两只斗士的「清格挡」挪到了 `MonsterMovePatch`（**各自出手前**）：
///   `BlockClearTimingPatch` 整段跳过 `Creature.AfterTurnStart`，而它自己清挡时**不派** `AfterBlockCleared`。
///   ⇒ 清挡时机与 `AfterBlockCleared` 派发时机**对不上**：
///     - **左边（先手）**：出手前清挡就在回合开始那一刻 ⇒ 两者对齐 ✓（v0.2.1740 把那次清挡补成「回合开始清」）；
///     - **右边（后手）**：清挡在**对面打完、她自己要出手之前**，而 `AfterBlockCleared` 却在**回合刚开始**
///       ⇒ 黏土给的格挡提前发下来：先在对面打她时被吃掉，若对面这轮没打人就**白给**，
///       而她自己出手前那次清挡会把它抹掉 ⇒ 玩家看到的「他被打 → 下一轮黏土该给他格挡」对不上账。
///
/// ## 修法（只动右边那只，且只动我们自己的 Boss）
/// ① `Hook.AfterBlockCleared` **前缀**：斗蛐蛐 + 右边（`SideOf == 1`）斗士 ⇒ 记一笔、这次**不派**
///    （她这会儿格挡还没清，与玩家「清完格挡再发」的顺序相反）。⚠ 被跳过的方法返回 `Task`，
///    必须 `__result = Task.CompletedTask`（v0.2.1759 的教训：不赋值就是 null，`await` 会 NRE）。
/// ② 她这一手真正开始时（`CharBossMonster` 的敌方行动入口，紧跟 `FireTurnStart` 之前 —— 此时
///    斗蛐蛐已经把她出手前的格挡清掉了）由 `FireDeferredAsync` 把这一笔补派回去
///    ⇒ 黏土 / 坚韧 / 下一回合格挡就在她自己出手那一刻到手，撑过她这一轮 + 下一轮对面那波攻击。
/// ③ 即使她那会儿格挡是 0（没什么可清）也照派 —— 原版 `StartTurn` 也是无条件的，不然这一轮的黏土就丢了。
///
/// ⚠ 正常对局 / 斗兽场 / 左边（先手）/ 原版怪斗士：一个字节都不改。
/// </summary>
[HarmonyPatch]
internal static class CricketRightDuelistNextTurnBlockPatch
{
    /// <summary>「回合开始那一次 AfterBlockCleared 被我们截下了、等她出手时补派」的右边斗士。</summary>
    private static readonly HashSet<Creature> Deferred = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// ★★★ v0.2.1761（用户 2026-12-30：「？自成型粘土怎么直接不结算了」）：
    /// **「这次派发是我们自己补的」闸门** —— 补派走的是同一个 `Hook.AfterBlockCleared`，
    /// 会被本类的前缀**再拦一次**（又一次挂起、又一次 `return false`）⇒ 黏土永远发不出来。
    /// 补派期间放行（只在同步那一下放行，`await` 期间不放开）。
    /// </summary>
    private static int _passthrough;

    private static int _logs;

    /// <summary>① 回合开始那次派发：右边（后手）斗士先记下，等她出手时再派。</summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterBlockCleared))]
    [HarmonyPrefix]
    private static bool AfterBlockClearedPrefix(ICombatState? combatState, Creature? creature, ref Task __result)
    {
        try
        {
            if (_passthrough > 0) return true;                         // ★ v0.2.1761：我们自己补派的那次，放行
            if (creature == null || creature.Monster == null) return true;
            if (!CricketDuelCompat.ActiveNow) return true;             // 只在斗蛐蛐对局里
            if (CricketDuelCompat.SideOf(creature) != 1) return true;  // ★ 只改右边（后手）；左边 v0.2.1740 已对齐

            Deferred.Add(creature);
            __result = Task.CompletedTask;                             // ⚠ 跳过 Task 方法必须给返回值
            if (_logs++ < 24)
            {
                string who = "?";
                try { who = creature.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐格挡：{who}（右边后手）回合开始那次「清格挡之后」先挂起 ⇒ 等她自己出手时再派" +
                           "（斗蛐蛐把她的清挡放在她出手前 ⇒ 黏土/坚韧这类「下一回合格挡」才不会提前发下来被白清）");
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>
    /// ② 她这一手开始时补派（由 `CharBossMonster` 的敌方行动入口调用，那时她的格挡已经清完了）。
    /// 返回的 Task 可以 await：里面的「下一回合格挡」是同步发的，等它不会拖时间。
    /// </summary>
    internal static async Task FireDeferredAsync(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            var creature = boss.Creature;
            if (creature == null) return;
            if (!CricketDuelCompat.ActiveNow) return;
            if (!Deferred.Remove(creature)) return;                    // 这一轮没被截过（左边 / 普通对局）⇒ 什么都不做

            var combat = creature.CombatState;
            if (combat == null) return;

            // ⚠ v0.2.1761：放行闸门只在**同步那一下**打开（前缀就是在这一刻跑的），`await` 期间不放开。
            Task dispatch;
            _passthrough++;
            try { dispatch = Hook.AfterBlockCleared(combat, creature); }
            finally { _passthrough--; }
            await dispatch;

            if (_logs++ < 24)
            {
                string who = "?";
                try { who = creature.Name ?? "?"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐格挡：{who}（右边后手）出手前把「清格挡之后」那一笔补派回来" +
                           "（此时她出手前的清挡已经做完 ⇒ 黏土/坚韧给的格挡在她自己这一手到手）");
            }
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 斗蛐蛐格挡（右边补派）失败: " + e.Message); } catch { /* 忽略 */ }
        }
    }
}
