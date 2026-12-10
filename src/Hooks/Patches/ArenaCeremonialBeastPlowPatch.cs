using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #2「轰击储 vs 仪式兽」：把被重复叠上去的「犁」压回原版数值。**
///
/// ============ 根因（反编译 + 实机日志） ============
/// 用户报：「仪式兽经常在接近满血时就进入 2 阶段」。反编译链条是**唯一的一条**：
/// <code>
/// CeremonialBeast.SetStunned()            // IsInSecondPhase = true 只在这里（SetStunned.cs:597）
///   ↳ PlowPower.AfterDamageReceived(...)  // PlowPower.cs:269
///       if (target == Owner &amp;&amp; result.UnblockedDamage &gt; 0 &amp;&amp; target.CurrentHp &lt;= Amount)
///         { … PowerCmd.Remove&lt;StrengthPower&gt; … SetStunned() … }
/// </code>
/// 也就是说二阶段 = 「**HP 掉到犁的层数以下**」那一刻，与血量百分比无关。
/// `CeremonialBeast.PlowAmount` 是 **150（进阶 160）**、`MinInitialHp == MaxInitialHp == 252`
/// （恐惧模式 +30 ⇒ 292）。单次「拍地（STAMP_MOVE）」只会挂 150 层 ⇒ 正常要等它掉到 150 才进二阶段。
///
/// 但斗兽场**每回合会把每只怪的 `PerformMove` 多派一次**（本模组早有记录：见
/// `CharBossMonster.PlayPlannedCardsCoreAsync` 里 v0.2.1124 那段日志实证，
/// 以及 `Patches/ColosseumTurnOrderPatch` 注释里「同一只怪连着动两次」）。
/// 我们不认识的那只原版怪没人替它挡 ⇒ **「拍地」一回合拍两次 ⇒ 犁 = 150 + 150 = 300**。
/// 300 &gt; 满血 292 ⇒ `CurrentHp &lt;= Amount` **在满血时就成立** ⇒ 之后**任何一次**掉血都立刻触发
/// `SetStunned()` ⇒ 「接近满血就进 2 阶段」。
///
/// 实机日志坐实（v0.2.1191，20:57:16～20:57:21 那场「储君 vs 仪式兽」）：
/// <code>
/// 20:57:16 效果追踪 HP CEREMONIAL_BEAST −3（HP 273/292）
/// 20:57:21 仪式兽使用了「野兽咆哮」（stateId=BEAST_CRY_MOVE）   ← 91% 血就进了二阶段
/// </code>
/// （要把 `BEAST_CRY` 走到，必须先经过 `STUN_MOVE`，而它只由上面那条 `SetStunned()` 触发。）
///
/// ============ 本补丁做什么 ============
/// `MonsterModel.PerformMove()` **后置**：竞技场里，凡是仪式兽身上的「犁」层数**超过原版数值**
/// 就压回原版数值（`CeremonialBeast.PlowAmount`，反射读；读不到时按「不超过自身最大生命」兜底）。
/// 于是 `PlowPower` 自己的判定恢复原版语义 ⇒ **二阶段自然发生在 HP ≤ 犁层数那一刻**。
///
/// ⚠ 只在竞技场（<see cref="ArenaCompat.NoRealPlayers"/>）生效 ⇒ 正常对局一个字节都不变。
/// ⚠ 这条日志同时也就是「① 第 1 回合的意图被重复执行」的**证据行**：它会告诉你这一招被派了几次。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove), new Type[0])]
internal static class ArenaCeremonialBeastPlowPatch
{
    private static int _logs;
    private static int _errorLogs;

    private static bool _probed;
    private static PropertyInfo? _plowAmountProp;

    [HarmonyPostfix]
    private static void Postfix(MonsterModel __instance, ref Task __result)
    {
        try
        {
            if (__result == null || __instance == null) return;
            __result = Chain(__result, __instance);
        }
        catch { /* 绝不打断战斗 */ }
    }

    private static async Task Chain(Task inner, MonsterModel monster)
    {
        await inner;                       // 原任务的异常原样往上抛（交给护栏/原版）
        try { Clamp(monster); } catch { /* 纯数值修正 */ }
    }

    private static void Clamp(MonsterModel? monster)
    {
        try
        {
            if (monster is not CeremonialBeast beast) return;
            if (!ArenaCompat.NoRealPlayers) return;

            Creature? creature = beast.Creature;
            if (creature == null) return;

            PlowPower? plow = creature.GetPower<PlowPower>();
            if (plow == null) return;

            int stacked = 0;
            try { stacked = (int)plow.Amount; } catch { stacked = 0; }
            if (stacked <= 0) return;

            int vanilla = VanillaPlowAmount(beast, creature);
            if (vanilla <= 0) return;
            if (stacked <= vanilla) return;                 // 没叠过头 ⇒ 一个字节都不碰

            try { plow.SetAmount(vanilla); }
            catch (Exception e)
            {
                if (_errorLogs++ < 3) Logger.Log("[CharBoss] 仪式兽的「犁」压回原版数值失败（忽略）: " + e.Message);
                return;
            }

            if (_logs++ < 8)
            {
                Logger.Log($"[CharBoss] 仪式兽的「犁」被重复叠到 {stacked}（原版应为 {vanilla}）" +
                           $"⇒ 已压回 {vanilla}" +
                           "（说明斗兽场把这一招多派了一次；不压回的话它会在满血时就被判成「HP ≤ 犁」⇒ 提前进 2 阶段）");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 原版的犁层数 = `CeremonialBeast.PlowAmount`（`private int PlowAmount => …150 / 进阶 160…`）。
    /// 反射读；读不到就退化成「最大生命的 55%」（原版实际比例 51%～60%），保证一定小于满血。
    /// </summary>
    private static int VanillaPlowAmount(CeremonialBeast beast, Creature creature)
    {
        if (!_probed)
        {
            _probed = true;
            try
            {
                _plowAmountProp = typeof(CeremonialBeast).GetProperty("PlowAmount",
                    BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                Logger.Log(_plowAmountProp != null
                    ? "[CharBoss] 仪式兽：已定位原版犁层数 PlowAmount（用于把被叠爆的犁压回原值）"
                    : "[CharBoss] 仪式兽：没找到 PlowAmount ⇒ 犁层数按「最大生命的 55%」兜底");
            }
            catch { _plowAmountProp = null; }
        }

        try
        {
            if (_plowAmountProp != null && _plowAmountProp.GetValue(beast) is int v && v > 0) return v;
        }
        catch { /* 落到兜底 */ }

        int maxHp = 0;
        try { maxHp = creature.MaxHp; } catch { maxHp = 0; }
        return maxHp > 2 ? Math.Max(1, maxHp * 55 / 100) : 0;
    }
}
