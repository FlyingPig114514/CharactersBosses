using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐的「魂缚」击晕：别把我们的 Boss 身上的缚魂锁链摘掉**（v0.2.1690，用户 2026-12-26：
/// 「储君被击晕了一下，然后魂缚锁链消失了。是不是斗蛐蛐模组干的？」——是）。
///
/// ==================== 反编译 `CricketFight.Patches.QueenBindingPatch.OnAttackAsync` ====================
/// <code>
/// if (CricketModState.Active &amp;&amp; !CricketArena.BattleOver) {
///     binding = attacker.GetPower&lt;ChainsOfBindingPower&gt;();
///     if (binding == null) return;
///     if (binding.Amount &lt;= 1) {
///         await CreatureCmd.Stun(attacker, nextMoveId);   // 「3 次攻击后被魂缚锁链击晕」
///         await PowerCmd.Remove(binding);                 // ← 锁链被**整个摘掉**
///     } else {
///         await PowerCmd.Decrement(binding);              // 每次出手 −1 层
///     }
/// }
/// </code>
/// 调用点：`MonsterMovePatch.PerformCricketMoveAsync` 在怪物**打完之后**（`Intents` 里有 `AttackIntent`）调它。
/// 原版 `ChainsOfBindingPower` 没有任何 `Decrement` / `TickDownDuration` ⇒ **它不会衰减**
/// （用户 2026-12-26 指正）—— 那 3→2→1 再消失，全是斗蛐蛐这条补丁干的：
///   · 我们身上的 `ArenaBindings` 锁/不锁表靠「她身上有没有锁链」判断 ⇒ 锁链被摘掉那一回合表直接失效；
///   · 玩家看到的也是「被击晕一下，然后锁链就没了」。
///
/// 所以这里把 `OnAttackAsync` 整个前掉（`__result = Task.CompletedTask`）：**不扣层、不击晕、不摘锁链**，
/// 锁链就像原版一样留到战斗结束。只针对我们的 `CharBossMonster`（别人家的怪照斗蛐蛐原样走）。
/// 没装斗蛐蛐时找不到类型 ⇒ 什么都不做。
/// </summary>
// 注意：**不加 `[HarmonyPatch]`** —— 目标是别人家程序集里的方法，靠 `InstallIfNeeded` 手工 Patch；
// 加了这个特性 ModEntry 的逐类 PatchAll 会把它当成本程序集的补丁类去挂，报「找不到目标」噪音。
internal static class CricketSoulboundKeepChainsPatch
{
    private const string QueenBindingPatchType = "CricketFight.Patches.QueenBindingPatch";
    private const string QueenBindingPatchMethod = "OnAttackAsync";

    private static bool _probed;
    private static bool _installed;
    private static int _logs;

    /// <summary>慢车道里反复调（幂等）：装了斗蛐蛐就把它的魂缚扣层补丁前掉。</summary>
    internal static void InstallIfNeeded()
    {
        if (_probed) return;
        try
        {
            var type = AccessTools.TypeByName(QueenBindingPatchType);
            if (type == null) return;                       // 没装斗蛐蛐
            _probed = true;

            var target = AccessTools.Method(type, QueenBindingPatchMethod);
            if (target == null)
            {
                Logger.Log($"[CharBoss] 斗蛐蛐魂缚：找不到 {QueenBindingPatchType}.{QueenBindingPatchMethod}" +
                           "（对方可能改过名）⇒ 不改它的行为");
                return;
            }

            var prefix = new HarmonyMethod(typeof(CricketSoulboundKeepChainsPatch), nameof(Prefix));
            new Harmony("CharacterBosses.cricket.soulboundkeepchains").Patch(target, prefix: prefix);
            _installed = true;
            Logger.Log("[CharBoss] 斗蛐蛐魂缚：已接管 QueenBindingPatch.OnAttackAsync ⇒ " +
                       "我们的 Boss 出手不再被扣锁链层数、不再被魂缚击晕、锁链不会消失" +
                       "（原版 ChainsOfBindingPower 不衰减；斗蛐蛐 3 次攻击后 Stun + PowerCmd.Remove）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 斗蛐蛐魂缚补丁挂载失败: " + e.Message); }
    }

    // Harmony 按名字匹配原方法参数（`attacker`, `move`）：这里只声明要用的那个。
    private static bool Prefix(Creature attacker, ref Task __result)
    {
        try
        {
            if (!_installed) return true;
            if (attacker?.Monster is not Monsters.CharBossMonster) return true;   // 不是我们的 Boss ⇒ 照斗蛐蛐原样

            __result = Task.CompletedTask;
            if (_logs++ < 30)
            {
                int amount = 0;
                try
                {
                    var p = attacker.GetPower<MegaCrit.Sts2.Core.Models.Powers.ChainsOfBindingPower>();
                    if (p != null) amount = p.Amount;
                }
                catch { /* 纯日志 */ }
                Logger.Log($"[CharBoss] 斗蛐蛐魂缚：{attacker.Name} 带着 {amount} 层缚魂锁链出手 ⇒ " +
                           "跳过斗蛐蛐的扣层/击晕/摘锁链（锁链保持不动）");
            }
            return false;
        }
        catch { return true; }
    }
}
