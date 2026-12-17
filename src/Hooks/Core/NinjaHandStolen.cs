using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **手忍「得到所有手」的被拿走卡牌列表**（用户 2026-12-17：「悬停在他的特殊效果上，并不能看到被他拿走的卡牌」）。
///
/// 附属把被拿走的牌存在它自己的能力 `AllHandsPower.StolenCards`（`List&lt;CardModel&gt;`，由
/// `BossStatus.SyncAllHands` 同步过去）。我们的「特殊效果说明框」（`UI/BossSpecialTip`）渲染的是
/// `power.HoverTips` → `PowerModel.Description` → `powers` 表的 `ALL_HANDS_POWER.description`，
/// 所以只要在那条描述后面**追一行「已拿走：…」**就行（同 `DreadSpecialPowerDescriptionPatch` 那套做法）。
///
/// 做法：`PowerModel.Description` 后置里，若这张能力是 `ALL_HANDS_POWER` 且当前能读到它的 `StolenCards`，
/// 就把「基础文案 + 已拿走列表」写进 `powers/ALL_HANDS_POWER.description_stolen` 并返回那个 LocString。
/// 列表为空 ⇒ 原样返回（一个字节都不动）。
/// </summary>
[HarmonyPatch(typeof(PowerModel), nameof(PowerModel.Description), MethodType.Getter)]
internal static class NinjaHandStolenDescriptionPatch
{
    private const string Entry = "ALL_HANDS_POWER";

    /// <summary>★ v0.2.1385：native 化的手忍那颗叫 `ALL_HANDS_POWER`（同样带 `StolenCards`）。</summary>
    private const string OwnEntry = "ALL_HANDS_POWER";
    private const string Table = "powers";
    private const string StolenKey = Entry + ".description_stolen";
    private const string OwnStolenKey = OwnEntry + ".description_stolen";

    private static int _logs;
    private static string _lastSig = string.Empty;

    [HarmonyPostfix]
    public static void Postfix(PowerModel __instance, ref LocString __result)
    {
        try
        {
            string entry;
            try { entry = __instance?.Id?.Entry ?? string.Empty; }
            catch { return; }
            bool own = entry == OwnEntry;
            if (entry != Entry && !own) return;

            var names = StolenNames(__instance);
            if (names.Count == 0) return;

            string baseText = string.Empty;
            try
            {
                var mgr = LocManager.Instance;
                if (mgr != null) baseText = mgr.GetTable(Table).GetRawText((own ? OwnEntry : Entry) + ".description") ?? string.Empty;
            }
            catch { /* 忽略 */ }
            if (string.IsNullOrEmpty(baseText))
            {
                baseText = "蕾忍每打出 10 张手系忍术，就会自动从你的抽牌堆或弃牌堆拾取 1 张牌；" +
                           "你对他累计造成 50 点伤害或累计施加 50 层灾厄后，被拾取的牌返还。";
            }

            var sb = new StringBuilder(baseText.TrimEnd());
            sb.Append("\n[gold]已被拿走（").Append(names.Count).Append(" 张）[/gold]：");
            sb.Append(string.Join("、", names));

            var mgr2 = LocManager.Instance;
            if (mgr2 == null) return;
            string key = own ? OwnStolenKey : StolenKey;
            mgr2.GetTable(Table).MergeWith(new Dictionary<string, string> { [key] = sb.ToString() });
            __result = new LocString(Table, key);

            string sig = string.Join(",", names);
            if (sig != _lastSig && _logs++ < 40)
            {
                _lastSig = sig;
                Logger.Log($"[CharBoss] 手忍「得到所有手」说明框：列出被拿走的 {names.Count} 张（{sig}）");
            }
        }
        catch { /* 纯提示文本，绝不影响渲染 */ }
    }

    /// <summary>读 `AllHandsPower.StolenCards`（`List&lt;CardModel&gt;`）里的卡名。</summary>
    private static List<string> StolenNames(PowerModel power)
    {
        var result = new List<string>();
        try
        {
            object? list = null;
            var t = power.GetType();
            var f = t.GetField("StolenCards", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f != null) list = f.GetValue(power);
            else
            {
                var p = t.GetProperty("StolenCards", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (p != null) list = p.GetValue(power);
            }
            if (list is not IEnumerable en) return result;
            foreach (var item in en)
            {
                if (item is not CardModel card) continue;
                string name;
                try { name = card.Id.Entry; } catch { name = card.GetType().Name; }
                result.Add(name);
                if (result.Count >= 12) break;
            }
        }
        catch { /* 忽略 */ }
        return result;
    }
}
