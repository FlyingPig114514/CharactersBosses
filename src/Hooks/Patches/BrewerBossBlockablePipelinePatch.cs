using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 炼药猎的「**格挡吃下失去生命**」要让**画面**也跟着对（用户 2026-12-15：
/// 「即使她挡下了所有毒伤，似乎还是会播放受伤（生命值减少）的动画并跳出对应的伤害数字
/// （即使其被完全格挡了），看上去就好像她没挡住」）。
///
/// 为什么之前画面不对：<see cref="BrewerBossBlockableHpLossPatch"/> 挂在 **`Creature.LoseHpInternal`** 上，
/// 那已经是**最后一步**了 —— 在那之前原版早就把这一笔结算成
/// 「`DamageResult.UnblockedDamage = 全额`」（反编译 `CreatureCmd.Damage` / `GetDamageResults`）：
/// <code>
/// CreatureCmd.Damage(...)                      // ① 先算出 DamageResult（此时还不知道我们会用格挡吃）
///   foreach (var item in results) {
///       if (item.WasFullyBlocked) continue;      // 全挡 ⇒ 不弹数字、不放受击动画
///       int damage = item.UnblockedDamage + item.OverkillDamage;
///       if (damage > 0) { NDamageNumVfx.Create(...);  TriggerAnim(receiver, "Hit"); }   // ② 数字 + 受击动画
///   }
///   await ApplyDamageResults(...)                // ③ 这里才真的 DamageBlockInternal + LoseHpInternal
/// </code>
/// ⇒ 我们到 ③ 才把血改成用格挡抵消，可 ② 已经按「全额掉血」演完了：数字照弹、受击动画照放。
///
/// ## 改法：把 `Unblockable` 那一位**提前摘掉**，让原版自己走格挡流程
/// 挂在 `CreatureCmd.GetDamageResults` 的前缀上（它同时服务真实结算 `Damage` 与预览
/// `GetDamageResultsPreview`，所以预览/意图/别的模组读到的数字也一起变对）：
///   · 目标不是**炼药猎本体** ⇒ 一个字不动（零回归）；
///   · 她没有格挡（`Block &lt;= 0`）⇒ 一个字不动（这时候本来就该全额掉血）；
///   · 这一笔没有 `Unblockable` ⇒ 一个字不动（普通攻击本来就走格挡）；
///   · 否则把 `Unblockable` 摘掉（**保留 `Unpowered`** —— 毒伤是 `Unblockable|Unpowered`，
///     保留它才能保证力量/易伤不会突然加到毒伤上）。
/// 之后原版自己算：`BlockedDamage = min(格挡, 伤害)`、`UnblockedDamage = 余量`、
/// `WasFullyBlocked = 全挡住` ⇒ 全挡时**不弹数字、不放受击动画**（和原版「被格挡」一模一样），
/// 部分挡住时数字只显示真正掉的那部分。格挡也由原版 `ApplyDamageResults` 扣。
///
/// ⚠ 原来那条 `LoseHpInternal` 前缀**保留**当兜底：不走 `CreatureCmd.Damage` 的掉血
///   （别的模组直接调 `LoseHpInternal`）仍然靠它吃格挡；走正常管道的那些到这里格挡已经被原版扣光 ⇒ 不双吃。
/// </summary>
internal static class BrewerBossBlockablePipelinePatch
{
    private static bool _installed;
    private static int _logs;

    internal static bool Installed => _installed;

    /// <summary>装一次就够（幂等）。找不到方法就安静跳过 —— 那时还有 `LoseHpInternal` 那条兜底。</summary>
    internal static void TryInstall()
    {
        if (_installed) return;
        try
        {
            // `private static DamageResults GetDamageResults(IRunState, ICombatState?, Creature, decimal, ValueProp,
            //   Creature?, CardModel?, DamagePreviewTiming)` —— 按名字 + 参数个数找，避免写死参数类型
            var target = typeof(MegaCrit.Sts2.Core.Commands.CreatureCmd)
                .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "GetDamageResults" && !m.IsGenericMethodDefinition
                                     && m.GetParameters().Length == 8);
            if (target == null)
            {
                Logger.Log("[CharBoss] 炼药猎：找不到 CreatureCmd.GetDamageResults ⇒ 只保留 LoseHpInternal 兜底" +
                           "（数值对，但全挡时仍会弹伤害数字/受击动画）");
                return;
            }

            var prefix = new HarmonyMethod(typeof(BrewerBossBlockablePipelinePatch)
                .GetMethod(nameof(OnGetDamageResults), BindingFlags.Static | BindingFlags.NonPublic)!);
            new Harmony("CharacterBosses.brewer.blockablepipeline").Patch(target, prefix: prefix);
            _installed = true;
            Logger.Log("[CharBoss] 炼药猎：已挂 GetDamageResults 前缀 —— 她用格挡吃「失去生命」时，" +
                       "画面按原版「被格挡」走（全挡 ⇒ 不弹数字、不放受击动画）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 炼药猎：挂 GetDamageResults 前缀失败（忽略，仍有 LoseHpInternal 兜底）: " + e.Message);
        }
    }

    /// <summary>
    /// `CreatureCmd.GetDamageResults(..., Creature target, decimal damage, ValueProp props, ...)` 的前缀：
    /// 炼药猎**有格挡**时把 `Unblockable` 摘掉，让原版自己算「挡掉多少 / 还剩多少」。
    /// ⚠ 方法名不能叫 `Prefix` / `Postfix`（`ModEntry.Initialize` 会把所有类型丢给
    ///   `harmony.CreateClassProcessor`，那种名字会被当成补丁方法解析并刷一条 HarmonyException 日志）。
    /// </summary>
    private static void OnGetDamageResults(Creature? target, ref ValueProp props)
    {
        try
        {
            if (target == null) return;
            if ((props & ValueProp.Unblockable) == 0) return;       // 本来就吃格挡的伤害：放行
            if (target.Block <= 0) return;                          // 没格挡：本来就该全额掉血

            if (target.Monster is not CharBossMonster) return;      // 只碰我们的 Boss
            if (!BrewerBossBlockableHpLossPatch.IsBrewerBoss(target)) return;   // 只碰炼药猎本体

            props &= ~ValueProp.Unblockable;                        // 保留 Unpowered：力量/易伤不会加到毒伤上
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] 炼药猎：这一笔「失去生命」改走原版格挡流程" +
                           $"（格挡 {target.Block}）⇒ 全挡时不弹数字、不放受击动画，溢出部分照常显示");
            }
        }
        catch { /* 绝不影响战斗结算 */ }
    }
}
