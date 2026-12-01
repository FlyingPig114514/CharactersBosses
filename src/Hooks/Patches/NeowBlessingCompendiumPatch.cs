using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Unlocks;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 让「涅奥的祝福」进**遗物图鉴**（用户 2026-12-03）：
///
/// > 让涅奥的祝福的稀有度变成先古，图鉴中放在涅奥先古里面，
/// > 玩家打一次角色 boss 或拾起过一次就会解锁。
///
/// 反编译 `NRelicCollectionCategory.LoadRelicNodes`：
/// <code>
/// ModelVisibility v = !unlockedRelics.Contains(relic) ? ModelVisibility.Locked
///                   : seenRelics.Contains(relic)     ? ModelVisibility.Visible
///                                                    : ModelVisibility.NotSeen;
/// </code>
/// 其中 `unlockedRelics` = `UnlockState.Relics`（**池子里**的遗物），
/// `seenRelics` = `SaveManager.Instance.Progress.DiscoveredRelics`。
///
/// 我们的遗物不在任何池子里（只由「涅奥的诅咒池补丁」按开关塞进去）⇒ 图鉴里它是 `Locked`（看不见）。
/// 所以这里做两件事：
///   1. 后置 `UnlockState.get_Relics`，把我们的遗物并进「可展示」集合 ⇒ 图鉴的先古分类里会出现它
///      （稀有度已经是 <c>RelicRarity.Ancient</c>，所以正好落在「先古」那一栏）；
///   2. 提供 <see cref="MarkSeen"/>：拾起过一次、或者打过一次角色 Boss，就把它标成「已见过」⇒ 解锁。
/// </summary>
[HarmonyPatch(typeof(UnlockState), "get_Relics")]
internal static class NeowBlessingCompendiumPatch
{
    private static bool _logged;
    private static bool _seenMarked;

    [HarmonyPostfix]
    private static void Postfix(ref IEnumerable<RelicModel> __result)
    {
        try
        {
            var ours = Ours();
            if (ours == null) return;

            var list = __result == null ? new List<RelicModel>() : new List<RelicModel>(__result);
            if (list.Any(r => r != null && r.GetType() == ours.GetType())) { __result = list; return; }
            list.Add(ours);
            __result = list;

            if (!_logged)
            {
                _logged = true;
                Logger.Log("[CharBoss] 图鉴：涅奥的祝福已并入「先古」遗物集合（未见过时显示为未解锁卡片）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 图鉴：并入涅奥的祝福失败（忽略）: " + e.Message);
        }
    }

    /// <summary>我们的遗物模型（取不到返回 null）。</summary>
    private static RelicModel? Ours()
    {
        try
        {
            var id = ModelDb.GetId(typeof(Relics.NeowBlessing));
            return id == null ? null : ModelDb.GetByIdOrNull<RelicModel>(id);
        }
        catch { return null; }
    }

    /// <summary>
    /// 把「涅奥的祝福」标成**已见过** ⇒ 图鉴里从「未解锁/未见过」变成正常卡片。
    /// 调用点：拾起时（`NeowBlessing.AfterObtained`）、以及角色 Boss 登场时（`CharBossMonster.AfterAddedToRoom`）。
    /// 只影响玩家进度，不碰战斗状态；失败一律静默。
    /// </summary>
    internal static void MarkSeen(string why)
    {
        try
        {
            var id = ModelDb.GetId(typeof(Relics.NeowBlessing));
            if (id == null) return;

            var progress = MegaCrit.Sts2.Core.Saves.SaveManager.Instance?.Progress;
            if (progress == null) return;

            bool changed;
            try { changed = progress.MarkRelicAsSeen(id); } catch { changed = false; }

            if (changed || !_seenMarked)
            {
                _seenMarked = true;
                Logger.Log($"[CharBoss] 图鉴：涅奥的祝福 → 已见过（{why}）" + (changed ? "，本次新解锁" : "，之前就解锁过"));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 图鉴：标记涅奥的祝福已见过失败（忽略）: " + e.Message);
        }
    }
}
