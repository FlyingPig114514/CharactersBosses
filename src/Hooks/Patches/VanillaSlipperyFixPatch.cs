using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Patches;

/// <summary>
/// **原版修复**：滑溜（<see cref="SlipperyPower"/>）的一层应当「**只值一次**」，
/// 而不是「只要没真的掉到血，就把后面每一次掉血都压成 1」。
///
/// 用户 2026-12-05 报的问题（配「给敌人格挡」的符文后满地都是）：
/// > 「那个滑溜 1 层就能免疫多段攻击（应该只能使一次伤害降低至 1，但它的一层能让怪承受 3 次中毒伤害
/// >   一滴血都不掉）…… 根据描述，它实际应该和缓冲类似，不应当降低被格挡的伤害。修了吧」
///
/// ## 原版为什么会出现「一层白嫖多次」
///
/// 反编译（0.114）相关三处：
/// <code>
/// // SlipperyPower
/// ModifyHpLostAfterOsty(...)                 : amount &gt;= 1 ⇒ 返回 1m            // 早于「格挡之后」的其它减伤
/// AfterDamageReceived(..., DamageResult result, ...)   // 只有 result.UnblockedDamage &gt;= 1 才 Decrement
/// // BufferPower（用户要求对齐的那个）
/// ModifyHpLostAfterOstyLate(...) =&gt; 0m                  // 用**后期**钩子
/// AfterModifyingHpLostAfterOsty() =&gt; Decrement          // 只有真的改到了 HP 损失才扣层
/// </code>
/// 伤害管道的实际顺序（`CreatureCmd.GetDamageResults`）：**先扣格挡** → `ModifyHpLost(BeforeOsty)`
/// → 「为你而死」改目标 → `ModifyHpLost(AfterOsty)`（滑溜在这里把 HP 损失压成 1）
/// → 其它同相位的减伤（**钨合金棍** `TungstenRod` 也是这个相位，`Math.Max(0, amount - 1)`）→ 真正扣血。
///
/// 于是有两种「压过但最终没掉血」的情形，`UnblockedDamage` 会是 0 ⇒ **原版不扣层** ⇒
/// 那一层就一直挂着，把后面每一次伤害都压成 1（带格挡的敌人 = 一点血都不掉）：
///   ① 压成 1 之后被**格挡**吃掉（格挡按原始伤害扣，但 HP 损失那 1 点被吃掉）；
///   ② 压成 1 之后被**钨合金棍**之类同一相位的减伤再减到 0。
///
/// ## 修法（不改原版文件、纯 Harmony，对所有生物生效）
///
/// 把「扣层」的判据从「**未格挡伤害 ≥ 1**」换成「**这一笔真的被滑溜压小过**」：
///   ① `ModifyHpLostAfterOsty` 后置：`amount ≥ 1` 且 `结果 < amount` ⇒ 记账（说明这一层用掉了）；
///   ② `AfterDamageReceived` 后置：如果这笔已记账，而原版因为 `UnblockedDamage &lt; 1` 没扣层
///      ⇒ 我们补扣一次（`__result` 后面接一个 `PowerCmd.Decrement`）。
///      已经由原版扣过的（`UnblockedDamage ≥ 1`）就只清账，绝不重复扣。
///   ③ 每次 `CreatureCmd.Damage` 入口清一次账（结算完的残留不会带到下一笔上）。
///
/// 这样：**完全被格挡的伤害根本不触发滑溜**（那时 HP 损失本来就是 0，`amount &lt; 1` 直接返回，
/// 不记账、不扣层）—— 正好是用户要的「和缓冲类似，不降低被格挡的伤害」；
/// 而「压过就必须扣一层」保证了一层只顶一次。
///
/// ⚠ 只碰 `SlipperyPower` 自己；别的减伤/格挡/缓冲一个字节都不改。
/// </summary>
internal static class VanillaSlipperyFix
{
    /// <summary>「这一笔伤害里，这些滑溜真的把 HP 损失压小过」（按实例记账）。</summary>
    private static readonly HashSet<SlipperyPower> Capped = new();

    private static int _logs;

    internal static void Reset() { try { Capped.Clear(); } catch { /* 忽略 */ } }

    internal static void Mark(SlipperyPower power) { try { Capped.Add(power); } catch { /* 忽略 */ } }

    internal static bool TakeCapped(SlipperyPower power)
    {
        try { return Capped.Remove(power); } catch { return false; }
    }

    internal static void Log(string message)
    {
        try
        {
            if (_logs >= 40) return;
            _logs++;
            Logger.Log("[CharBoss] 原版修复「滑溜」：" + message + (_logs == 40 ? "（后续同类日志省略）" : string.Empty));
        }
        catch { /* 忽略 */ }
    }

    /// <summary>把「补扣一层」接在原版那个 Task 后面（保持 async 顺序，不打断结算）。</summary>
    internal static async Task AppendDecrement(Task original, SlipperyPower power)
    {
        try { await original; } catch { /* 原版自己抛了就继续补扣 */ }
        try
        {
            await PowerCmd.Decrement(power);
            Log($"这一笔被压过却没掉到血 ⇒ 补扣 1 层（现在剩 {SafeAmount(power)}）");
        }
        catch (Exception e)
        {
            Log("补扣层数失败: " + e.Message);
        }
    }

    private static string SafeAmount(SlipperyPower power)
    {
        try { return ((int)power.Amount).ToString(); } catch { return "?"; }
    }

    /// <summary>① 记账：这一笔 HP 损失**真的被滑溜压小**了。</summary>
    // ★★ 0.115（`docs\plans\game-115-diff.md` §3 P0-②）：官方在这条「生命损失」链末尾追加了
    //   `DamagePreviewTiming`（6 参）⇒ 显式类型数组必须跟着变成 6 个。
    //   否则 Harmony 按类型数组解析目标得到 null ⇒ **本补丁类静默挂载失败**（不崩、不报错，但滑溜修复整套失效）。
#if STS2_115
    [HarmonyPatch(typeof(SlipperyPower), nameof(SlipperyPower.ModifyHpLostAfterOsty),
        new[] { typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(Creature), typeof(CardModel),
                typeof(DamagePreviewTiming) })]
#else
    [HarmonyPatch(typeof(SlipperyPower), nameof(SlipperyPower.ModifyHpLostAfterOsty),
        new[] { typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(Creature), typeof(CardModel) })]
#endif
    internal static class MarkPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SlipperyPower __instance, Creature target, decimal amount, ref decimal __result
#if STS2_115
            , DamagePreviewTiming timing
#endif
            )
        {
            try
            {
                if (__instance?.Owner == null) return;
                if (target == null || !ReferenceEquals(target, __instance.Owner)) return;
#if STS2_115
                // ★ 预览（`Immediate` / `Poison`）**不记账**：预览里记的账会被「下一笔真实伤害的 AfterDamageReceived」
                //   误当成自己的、从而多扣一层。这比下面靠 `amount < 1m` 猜准得多（真扣血一律是 `None`）。
                if (timing != DamagePreviewTiming.None) return;
#endif
                if (amount < 1m) return;          // 本来就没有 HP 损失（格挡吃光了 / 本来就是 0）⇒ 滑溜没出力，不记账
                if (__result >= amount) return;   // 没被压小（例如别的减伤已经压得更低）⇒ 也不算它
                Mark(__instance);
            }
            catch { /* 判不出来就不动 */ }
        }
    }

    /// <summary>② 补扣：原版只在「未格挡伤害 ≥ 1」时扣层，压过但没掉血的那种由我们补。</summary>
    [HarmonyPatch(typeof(SlipperyPower), nameof(SlipperyPower.AfterDamageReceived),
        new[] { typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext), typeof(Creature),
                typeof(DamageResult), typeof(ValueProp), typeof(Creature), typeof(CardModel) })]
    internal static class ConsumePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SlipperyPower __instance, Creature target, DamageResult result, ref Task __result)
        {
            try
            {
                if (__instance?.Owner == null) return;
                if (target == null || !ReferenceEquals(target, __instance.Owner)) return;
                if (!TakeCapped(__instance)) return;        // 这一笔没被滑溜压过 ⇒ 交给原版
                if (result.UnblockedDamage >= 1) return;    // 原版已经扣过了 ⇒ 不重复
                __result = AppendDecrement(__result, __instance);
                Log($"目标 {SafeName(target)} 本应掉血但被格挡/其它减伤吃掉（未格挡伤害 {result.UnblockedDamage}）");
            }
            catch { /* 判不出来就不动 */ }
        }

        private static string SafeName(Creature c)
        {
            try { return c.Name ?? "?"; } catch { return "?"; }
        }
    }

    /// <summary>③ 每一笔伤害开始前清账（`AfterDamageReceived` 没跑到的残留不会带到下一笔）。</summary>
    [HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.Damage),
        new[] { typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext), typeof(IEnumerable<Creature>),
                typeof(decimal), typeof(ValueProp), typeof(Creature), typeof(CardModel),
                typeof(MegaCrit.Sts2.Core.Entities.Cards.CardPlay) })]
    internal static class ResetPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            try { Reset(); } catch { /* 忽略 */ }
        }
    }
}
