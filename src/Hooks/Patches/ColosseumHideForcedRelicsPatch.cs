using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Relics;

namespace CharacterBosses.Patches;

/// <summary>
/// **把「斗兽场 / Colosseum（`mvm`）」硬塞给玩家的遗物从遗物栏里藏起来**。
///
/// 用户 2026-12-07（截图里那两个金色遗物）：
/// > 「把那两个斗兽场给玩家硬塞的遗物从他们的遗物中移除」
///
/// 它们其实是斗兽场自己发的一类「状态遗物」（`Test.Scripts.Events` 命名空间下：
/// `CurrentWagerRelic`（当前押注）、`PublicReliefFundRelic`（公共救济金）、`ScoreboardRelic`（记分板）；
/// 启动日志里还能看到它用 `MVM_CLASSIC_MODE_MARKER` / `MVM_TARGET_SINGLE_MARKER` 存模式）。
///
/// ⚠ **只隐藏界面节点，不动数据**：这些遗物是斗兽场自己的记账载体（下注/记分/模式恢复都靠它们），
///   真从玩家身上删掉会把它的逻辑弄坏。所以这里在「加进遗物栏」之后把那个 `NRelic` 节点
///   设成不可见 + 不接收鼠标；Godot 的容器会跳过不可见子节点，所以也不会留空位。
///
/// ⚠ 只对**命名空间以 `Test.Scripts` 开头**的遗物生效（那就是斗兽场自己的遗物）；
///   我们自己的遗物、原版遗物一律不动。
/// </summary>
[HarmonyPatch(typeof(NRelicInventory), "Add",
    new[] { typeof(RelicModel), typeof(bool), typeof(int) })]
internal static class ColosseumHideForcedRelicsPatch
{
    private static int _hidden;

    [HarmonyPostfix]
    private static void Postfix(NRelicInventory __instance, RelicModel relic)
    {
        try
        {
            if (__instance == null || relic == null) return;

            string? ns = null;
            try { ns = relic.GetType().Namespace; } catch { ns = null; }
            if (ns == null || !ns.StartsWith("Test.Scripts", StringComparison.Ordinal)) return;

            bool hid = false;
            foreach (var child in __instance.GetChildren())
            {
                if (child is not NRelic node) continue;
                bool same = false;
                try { same = ReferenceEquals(node.Model, relic); } catch { same = false; }
                if (!same) continue;
                node.Visible = false;
                node.MouseFilter = Control.MouseFilterEnum.Ignore;
                hid = true;
            }

            if (hid && _hidden++ < 8)
            {
                try
                {
                    Logger.Log($"[CharBoss] 斗兽场：已把它的状态遗物「{relic.Id?.Entry ?? relic.GetType().Name}」" +
                               "从遗物栏藏起来（只隐藏界面，数据留着给它自己用）");
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 纯显示，失败不影响任何东西 */ }
    }
}
