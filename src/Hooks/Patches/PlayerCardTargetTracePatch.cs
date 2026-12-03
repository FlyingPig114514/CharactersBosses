using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CharacterBosses.Patches;

/// <summary>
/// **只读探针**：抓「真人玩家的牌被塞了一个**玩家侧**生物当预览目标 / 目标」这种结构上不该出现的事。
///
/// 为什么加它（用户 2026-12-03，第三次反馈）：「大限已至」的伤害 = **目标身上的灾厄层数**，
/// 而她本人有 92 / 135 层，预览却一直是 **15** —— 正好等于**玩家自己**身上的灾厄层数。
/// 反编译 `NCard.UpdateVisuals`：
/// <code>
/// Creature target = _previewTarget ?? Model.CurrentTarget;     // ← 预览用的目标
/// Model.UpdateDynamicVarPreview(previewMode, target, Model.DynamicVars);
/// </code>
/// 也就是说卡面数字（甚至那次「粘住」的结算值）都取决于这两个字段里存的是谁。
/// 原版里「真人玩家的攻击牌」**永远不该**把**自己这一侧**的生物当成目标 —— 一旦出现，
/// 就说明某处（我们的翻侧窗口、或别的模组）把选靶语义改坏了。
///
/// ⇒ 这里只在「出现了那种不该有的赋值」时打一行，最多 20 行/场，**不改任何状态**。
/// </summary>
internal static class PlayerCardTargetTracePatch
{
    private static int _logs;

    private static bool ShouldReport(CardModel? card, Creature? creature)
    {
        try
        {
            if (card == null || creature == null) return false;
            var owner = card.Owner?.Creature;
            if (owner == null) return false;
            if (owner.Monster != null) return false;               // 我们自己的 Boss 的牌 —— 那是我们故意设的
            if (creature.Side != owner.Side) return false;         // 跨侧（打敌人）是正常的
            return true;                                            // 同侧 = 结构上不该出现
        }
        catch { return false; }
    }

    private static void Report(string where, CardModel? card, Creature? creature)
    {
        try
        {
            if (_logs >= 20) return;
            _logs++;
            string entry = "?";
            try { entry = card?.Id.Entry ?? "?"; } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] ⚠ 目标探针（{where}）：真人玩家的牌 {entry} 被设成了**同一侧**的生物 " +
                       $"{SafeName(creature)}（牌主={SafeName(card?.Owner?.Creature)}）" +
                       $"⇒ 原版永远不会这样，说明选靶/翻侧被改坏了（第 {_logs} 次，最多 20 次）" +
                       $"｜翻侧状态：{FlipState()}");
        }
        catch { /* 纯诊断 */ }
    }

    private static string FlipState()
    {
        try
        {
            string side = "?";
            try
            {
                var st = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
                if (st != null) side = st.CurrentSide.ToString();
            }
            catch { /* 忽略 */ }
            return $"回合={side}、BossActingDepth={HittableEnemiesSidePatch.BossActingDepth}、" +
                   $"ForceRelativeHold={HittableEnemiesSidePatch.ForceRelativeHold}、" +
                   $"ForceRelativeSide={HittableEnemiesSidePatch.ForceRelativeSide}";
        }
        catch { return "?"; }
    }

    private static string SafeName(Creature? creature)
    {
        try
        {
            if (creature == null) return "null";
            string side = "?";
            try { side = creature.Side.ToString(); } catch { /* 忽略 */ }
            return $"{creature.Name}({side})";
        }
        catch { return "?"; }
    }

    /// <summary>`NCard.SetPreviewTarget` —— 卡面预览用的目标就是从这儿设进去的。</summary>
    [HarmonyPatch(typeof(NCard), nameof(NCard.SetPreviewTarget))]
    internal static class PreviewTargetPatch
    {
        private static void Postfix(NCard __instance, Creature? creature)
        {
            try
            {
                CardModel? card = null;
                try { card = __instance.Model; } catch { /* 忽略 */ }
                if (!ShouldReport(card, creature)) return;
                Report("NCard.SetPreviewTarget", card, creature);
            }
            catch { /* 纯诊断 */ }
        }
    }

    /// <summary>`CardModel.CurrentTarget` 的 setter —— 预览目标为空时回落到它。</summary>
    [HarmonyPatch(typeof(CardModel), "set_CurrentTarget")]
    internal static class CurrentTargetPatch
    {
        private static void Postfix(CardModel __instance, Creature? __0)
        {
            try
            {
                if (!ShouldReport(__instance, __0)) return;
                Report("CardModel.CurrentTarget", __instance, __0);
            }
            catch { /* 纯诊断 */ }
        }
    }
}
