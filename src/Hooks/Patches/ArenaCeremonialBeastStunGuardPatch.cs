using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐：拦掉仪式兽「过早的二阶段」。**
///
/// 反编译（0.113）给出的唯一触发链：
/// <code>
/// PlowPower.AfterDamageReceived                       // PlowPower.cs:269（override）
///   条件：target == Owner &amp;&amp; result.UnblockedDamage &gt; 0 &amp;&amp; target.CurrentHp &lt;= Amount
///   → 移除力量 / 临时力量 → CeremonialBeast.SetStunned() → CreatureCmd.Stun(owner, StunnedMove, BEAST_CRY)
/// </code>
/// `SetStunned()`（`CeremonialBeast.cs:1095`，**public、只有一个重载**）里只有两句关键赋值：
/// <code>
/// IsStunnedByPlowRemoval = true;   // :596
/// IsInSecondPhase        = true;   // :597  ← 「全类只在这里设置」，与血量百分比无关
/// </code>
///
/// 也就是说**原版的语义本身就已经是「HP ≤ 犁层数」**。所以这里的拦截口径与它完全一致：
/// <list type="bullet">
/// <item>`CurrentHp &gt; 犁层数` ⇒ 这**不是**原版会发生的时机（只有犁被叠爆 / 血量被别的模组改写才会出现）
///   ⇒ 拦下来，打一行「拦掉了仪式兽的过早二阶段」；</item>
/// <item>`CurrentHp &lt;= 犁层数` ⇒ 原版时机 ⇒ 放行，打一行「二阶段放行」（每场一次）。</item>
/// </list>
///
/// ⚠ 只在竞技场（<see cref="ArenaCompat.NoRealPlayers"/>）生效 ⇒ 正常对局一个字节都不变。
/// ⚠ 主修在 <see cref="ArenaCeremonialBeastPlowPatch"/>（把被重复叠上去的犁压回原版数值），
///   本文件是**第二道保险**：万一犁哪天以别的方式被叠爆、或者反射读不到原版数值，
///   至少不会让它在满血时进二阶段。
/// </summary>
[HarmonyPatch(typeof(CeremonialBeast), nameof(CeremonialBeast.SetStunned), new Type[0])]
internal static class ArenaCeremonialBeastStunGuardPatch
{
    private static int _blockLogs;
    private static int _allowLogs;

    /// <summary>
    /// 返回 false 时原方法（`SetStunned`）整个不跑 ⇒ `IsInSecondPhase` 不会被改。
    ///
    /// ⚠ `SetStunned()` 是 **async**、返回 `Task`：Prefix 跳过时**必须把 `__result` 填成已完成的任务**，
    ///   否则调用方 `PlowPower.AfterDamageReceived` 里的 `SetStunned().GetAwaiter()` 会拿到 null
    ///   ⇒ NullReferenceException（把敌方回合整条任务打挂）。
    /// </summary>
    [HarmonyPrefix]
    private static bool Prefix(CeremonialBeast __instance, ref global::System.Threading.Tasks.Task __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;       // 正常对局：原样

            Creature? creature = __instance?.Creature;
            if (creature == null) return true;

            int plow = 0;
            try
            {
                PlowPower? power = creature.GetPower<PlowPower>();
                if (power != null) plow = (int)power.Amount;
            }
            catch { plow = 0; }

            // 犁不在身上 / 层数读不到 ⇒ 原版那条判定本来就不可能触发，交还原版
            if (plow <= 0) return true;

            int hp = 0, maxHp = 0;
            try { hp = creature.CurrentHp; maxHp = creature.MaxHp; } catch { /* 忽略 */ }

            if (hp <= plow)
            {
                if (_allowLogs++ < 2)
                {
                    Logger.Log($"[CharBoss] 仪式兽二阶段放行（HP {hp}/{maxHp} 已经 ≤ 犁 {plow}）" +
                               "⇒ 与原版同一个时机，按正常时序进二阶段");
                }
                return true;
            }

            if (_blockLogs++ < 8)
            {
                Logger.Log($"[CharBoss] 拦掉了仪式兽的过早二阶段（HP {hp}/{maxHp} 仍高于犁 {plow}" +
                           $" ⇒ 这不是原版「HP 被犁顶掉」的时机，多半是犁被重复叠爆）" +
                           $"⇒ 等 HP ≤ {plow} 再放行");
            }
            __result = global::System.Threading.Tasks.Task.CompletedTask;   // ★ 必须补：async 方法跳过时不能给 null
            return false;
        }
        catch { return true; }        // 判不出来就交还原版
    }
}
