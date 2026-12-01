using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 把「**祝福**」负面修饰符塞进自定模式的负面列表（用户 2026-11-30）。
///
/// 反编译 `ModelDb.BadModifiers`：它是**写死的一串**（`Modifier&lt;DeadlyEvents&gt;()` … `Modifier&lt;Terminal&gt;()`，共 7 个），
/// 不会自动收编我们的新类型 ⇒ 只能在这里后置追加。
/// 自定模式界面（`NCustomRunModifiersList.GetAllModifiers`）列的就是
/// `ModelDb.GoodModifiers + ModelDb.BadModifiers`，所以追加到这里就等于出现在「负面」那一栏。
/// </summary>
[HarmonyPatch(typeof(ModelDb), "get_BadModifiers")]
internal static class BlessingModifierRegisterPatch
{
    private static ModifierModel? _ours;

    [HarmonyPostfix]
    private static void Postfix(ref IReadOnlyList<ModifierModel> __result)
    {
        try
        {
            // ★ v0.2.1043（用户 2026-12-03）：「自定义模式的负面选项中似乎没有添加祝福，添加一下」
            //   根因就是这一行 —— 以前只在「涅奥的祝福」总开关开着时才把它塞进负面列表，
            //   而那个开关**默认是关**的 ⇒ 自定模式里永远看不到它。
            //   自定模式的这一项是独立开关（勾了就开局直接发遗物），不该受涅奥选项那个开关影响。
            // （下面那句 `NeowBlessingToggle.Enabled` 的旧闸门已删除）
            _ours ??= ModelDb.GetId(typeof(Modifiers.BlessingModifier)) is { } id
                ? ModelDb.GetById<ModifierModel>(id)
                : null;
            if (_ours == null)
            {
                Logger.Log("[CharBoss] 自定模式「祝福」：取不到修饰符模型 ⇒ 不注册");
                return;
            }

            var list = new List<ModifierModel>(__result ?? Enumerable.Empty<ModifierModel>());
            if (list.Any(m => m != null && m.GetType() == _ours.GetType())) { __result = list; return; }
            list.Add(_ours);
            __result = list;
            Logger.Log($"[CharBoss] 自定模式「祝福」：已加入负面修饰符列表（现在 {list.Count} 个）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 自定模式「祝福」注册失败（忽略）: " + e.Message);
        }
    }
}
