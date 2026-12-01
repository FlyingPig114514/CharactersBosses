using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 让「**涅奥的祝福**」进入涅奥的「**代价先古**」池（用户 2026-11-30）。
///
/// ## 反编译（`.refs\sts2_113.dll` 的 `Events.Neow.GenerateInitialOptions`）
/// <code>
/// List&lt;EventOption&gt; val = CurseOptions.ToList();                       // ← 有代价那一池（10 个）
/// val.RemoveAll(r =&gt; r.Relic != null &amp;&amp; !r.Relic.IsAllowedAtNeow(base.Owner));
/// EventOption curse = Rng.NextItem(val);                                 // ← 第三个选项就是从这池随机 1 个
/// …PositiveOptions…（第一、第二个选项）
/// </code>
/// 也就是说：**只要把我们的选项塞进 `CurseOptions`，并且 `IsAllowedAtNeow` 返回 true，
/// 它自然就参与随机**（华美发束 / 诅咒珍珠 / 涅奥的牺牲 都在这一池里）。
///
/// ## 两个开关
///   · 主开关（`BossConfig.NeowBlessingPlayer`）：**追加**到这一池 ⇒ 有机会出现；
///   · 子开关（`BossConfig.NeowBlessingPlayerAlways`）：**只返回**我们这一个 ⇒ 第三个必定是它。
///
/// 选项本身用涅奥自己的私有泛型工厂 `RelicOption&lt;T&gt;()` 造（反射调用），
/// 保证文案 / 图标 / 拾取流程与原版先古遗物完全一致。
/// </summary>
[HarmonyPatch(typeof(Neow), "get_CurseOptions")]
internal static class NeowCurseOptionsBlessingPatch
{
    private static int _logs;
    private static int _entryLogs;

    /// <summary>事件所属玩家的角色 key（拿不到就写 ?，只给日志用）。</summary>
    private static string SafeKey(Neow? neow)
    {
        try
        {
            var key = NeowBlessingPlayer.CharacterKeyOf(neow?.Owner);
            return string.IsNullOrEmpty(key) ? "?" : key;
        }
        catch { return "?"; }
    }

    [HarmonyPostfix]
    private static void Postfix(Neow __instance, ref IEnumerable<EventOption> __result)
    {
        try
        {
            // ★ v0.2.1025：进门先留痕（前 5 次）—— 一眼看出「补丁有没有跑、三个判据各是什么」。
            //   以前只在实际替换/失败时打日志，于是「没跑」和「跑了但提前 return」在日志里长得一样。
            if (_entryLogs++ < 5)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福：代价先古池补丁进入（总开关={NeowBlessingToggle.Enabled}" +
                           $" 必定={NeowBlessingToggle.AlwaysEnabled} 角色={SafeKey(__instance)})");
            }

            if (!NeowBlessingToggle.Enabled) return;

            // 角色门控：只有原版 5 角色 / 观者 / 愚者才给（用户：「原版角色或观者」）
            MegaCrit.Sts2.Core.Entities.Players.Player? player = null;
            try { player = __instance?.Owner; } catch { player = null; }
            if (player != null && !NeowBlessingPlayer.IsSupportedCharacter(player)) return;

            var ours = MakeOption(__instance);
            if (ours == null) return;

            var list = new List<EventOption>(__result ?? Enumerable.Empty<EventOption>());
            list.RemoveAll(o => o?.Relic is Relics.NeowBlessing);      // 幂等

            if (NeowBlessingToggle.AlwaysEnabled)
            {
                __result = new[] { ours };
                if (_logs++ < 3) Logger.Log("[CharBoss] 涅奥的祝福：子开关开启 ⇒ 第三个先古选项**必定**是它");
                return;
            }

            list.Add(ours);
            __result = list;
            if (_logs++ < 3)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福：已加入「代价先古」池（这一池现在 {list.Count} 个）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 涅奥的祝福：塞进选项池失败（保持原版）: " + e.Message);
        }
    }

    /// <summary>
    /// 反射调用涅奥（其实是基类 `AncientEventModel`）的 `RelicOption(RelicModel relic, string pageName)`
    /// 造一个选项。
    ///
    /// ⚠ v0.2.1024 修：以前找的是「无参的 `RelicOption&lt;T&gt;()`」，而反编译显示它是
    /// <code>
    /// protected EventOption RelicOption&lt;T&gt;(string pageName = "INITIAL") where T : RelicModel
    /// protected EventOption RelicOption(RelicModel relic, string pageName = "INITIAL")
    /// </code>
    /// —— 泛型那个**带一个可选参数**，按「零参数」签名当然找不到（日志实证：
    /// `涅奥的祝福：找不到 RelicOption&lt;T&gt;() 工厂（版本不符）⇒ 这次不出现`）。
    /// 现在改用**非泛型的 `(RelicModel, string)` 重载**：自己把遗物模型取出来传进去，签名更稳。
    /// </summary>
    private static EventOption? MakeOption(Neow? neow)
    {
        try
        {
            if (neow == null) return null;

            // 我们的遗物模型（canonical → mutable，原版那几个选项也是这么传的）
            var id = ModelDb.GetId(typeof(Relics.NeowBlessing));
            if (id == null)
            {
                Logger.Log("[CharBoss] 涅奥的祝福：遗物没有 ModelId（模型没注册？）⇒ 这次不出现");
                return null;
            }
            var proto = ModelDb.GetById<RelicModel>(id);
            if (proto == null)
            {
                Logger.Log("[CharBoss] 涅奥的祝福：取不到遗物模型 ⇒ 这次不出现");
                return null;
            }

            MethodInfo? factory = null;
            for (var t = neow.GetType(); t != null && factory == null; t = t.BaseType)
            {
                foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (m.Name != "RelicOption" || m.IsGenericMethodDefinition) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 2
                        && typeof(RelicModel).IsAssignableFrom(ps[0].ParameterType)
                        && ps[1].ParameterType == typeof(string))
                    {
                        factory = m;
                        break;
                    }
                }
            }
            if (factory == null)
            {
                Logger.Log("[CharBoss] 涅奥的祝福：找不到 RelicOption(RelicModel, string)（版本不符）⇒ 这次不出现");
                return null;
            }

            return factory.Invoke(neow, new object?[] { proto.ToMutable(), "INITIAL" }) as EventOption;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 涅奥的祝福：造选项失败: " + e.Message);
            return null;
        }
    }
}
