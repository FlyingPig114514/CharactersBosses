using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CharacterBosses.Patches;

/// <summary>
/// **只读探针**：卡面刷新时，把「这张牌记着的目标是谁」原样打出来。
///
/// 用户 2026-12-03 第 N 次反馈：他**选中的是亡灵契约师本人**（不是奥斯提，奥斯提身上也不可能有灾厄），
/// 他**自己**身上 15 层灾厄，而「大限已至」写「造成 15 点伤害」。
/// 反编译 `NCard.UpdateVisuals`：卡面数字用的目标就是
/// <code>Creature target = _previewTarget ?? Model.CurrentTarget;</code>
/// ⇒ 只要把这两个字段在**刷新那一刻**的值打出来，就能确定是哪一个被写成了「玩家自己」，
/// 以及随后要不要顺着 `set_CurrentTarget` 的调用栈去抓谁写的。
///
/// ⚠ 纯诊断：只读两个私有字段与卡面数值，不改任何状态。
/// </summary>
[HarmonyPatch(typeof(NCard), nameof(NCard.UpdateVisuals))]
internal static class CardFaceTargetTracePatch
{
    /// <summary>只关心这些牌（现在只有「大限已至」；要查别的往这里加）。</summary>
    private static readonly HashSet<string> Watched = new(StringComparer.Ordinal) { "TIMES_UP" };

    private static FieldInfo? _previewTargetField;
    private static bool _fieldSearched;
    private static int _logs;

    private static Creature? PreviewTargetOf(NCard node)
    {
        try
        {
            if (!_fieldSearched)
            {
                _fieldSearched = true;
                _previewTargetField = typeof(NCard).GetField("_previewTarget",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            }
            return _previewTargetField?.GetValue(node) as Creature;
        }
        catch { return null; }
    }

    private static void Postfix(NCard __instance)
    {
        try
        {
            if (_logs >= 40) return;

            CardModel? card = null;
            try { card = __instance.Model; } catch { /* 忽略 */ }
            if (card == null) return;

            string entry;
            try { entry = card.Id.Entry; } catch { return; }
            if (!Watched.Contains(entry)) return;

            var previewTarget = PreviewTargetOf(__instance);
            var currentTarget = card.CurrentTarget;

            decimal preview = -1m;
            try
            {
                if (card.DynamicVars.TryGetValue("CalculatedDamage", out var v) && v != null)
                    preview = v.PreviewValue;
            }
            catch { /* 忽略 */ }

            _logs++;
            var ownerCreature = card.Owner?.Creature;
            Logger.Log($"[CharBoss] 卡面目标探针：{entry}（牌主={Name(ownerCreature)}" +
                       $"{(ownerCreature?.Monster != null ? "/我方Boss" : "/真人玩家")}）" +
                       $"｜_previewTarget={Name(previewTarget)}（灾厄={Doom(previewTarget)}）" +
                       $"｜CurrentTarget={Name(currentTarget)}（灾厄={Doom(currentTarget)}）" +
                       $"｜CalculatedDamage.PreviewValue={preview}" +
                       $"（第 {_logs} 次，最多 40 次）");
        }
        catch { /* 纯诊断 */ }
    }

    private static int Doom(Creature? c)
    {
        try { return c?.GetPowerAmount<DoomPower>() ?? -1; } catch { return -1; }
    }

    private static string Name(Creature? c)
    {
        try
        {
            if (c == null) return "null";
            string side = "?";
            try { side = c.Side.ToString(); } catch { /* 忽略 */ }
            string kind = c.Monster != null ? "怪" : (c.Player != null ? "玩家" : "其它");
            return $"{c.Name}({side}/{kind})";
        }
        catch { return "?"; }
    }
}
