using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// 告诉第三方 AI 顾问 **SpireAdvisor**：「**敌方奥斯提不可选中**」——
/// 用户 2026-12-15：「这 AI 有的时候让我打奥斯提，但是敌方奥斯提是不可选中的」。
///
/// ⚠ 这条**只改顾问的候选动作**，一个字都不动游戏本体的逻辑（用户的明确要求：
///   「我是让你告诉 AI 敌方奥斯提不能被选中，你别乱改本来的逻辑」）。
///
/// ## 它为什么会提这个动作
/// 反编译 `SpireAdvisor.Decisions.CombatDecision.EnumerateSeat`：它对 `TargetType.AnyEnemy` 的牌
/// 遍历敌方生物，条件是 <c>card.IsValidTarget(creature) &amp;&amp; IsHittable(info, index)</c>；
/// 那个 `IsHittable(info, index)`（私有静态）读 <c>info.Creatures[index]</c> 再问
/// `SpireHost.Driver.HookCache.IsHittable(creature)`（= 原版 <c>Hook.ShouldAllowHitting</c> 那套缓存）。
/// 而她的奥斯提身上只有 `DieForYouPower`（它的 `ShouldAllowHitting` 是 `=> creature.IsAlive`）
/// 与 `MinionPower` ⇒ **逻辑上「可命中」**、但**画面上点不中**（原版把宠物当随从摆位、不可选）。
/// 顾问就是照着「可命中」把它排进了候选 ⇒ 建议「打出 打击 → 奥斯提」。
///
/// ## 挂在哪（最窄的落点）
/// 挂 **`CombatDecision.IsHittable(CombatContext, int)`** 而不是 `HookCache.IsHittable`：
/// 前者只在**枚举候选动作**时被调用（反编译核对：只有 3 处调用，全是 card / potion 的目标枚举）；
/// 后者还被它的编码器与回合模拟用 —— 那边把它当「可命中」才是对的（她的奥斯提确实会替她承伤）。
///
/// 挂上之后：`IsHittable(info, index)` 对「敌方随从（我们的 Boss 的奥斯提 / 其它敌方宠物）」直接返回 false
/// ⇒ 顾问不会再提「打奥斯提」这类做不到的动作；玩家侧的宠物、储君的仆从（普通敌人，可选）不受影响。
/// </summary>
internal static class SpireAdvisorUnselectablePetPatch
{
    private const string DecisionTypeName = "SpireAdvisor.Decisions.CombatDecision";
    private const string ShortTypeName = "CombatDecision";

    private static bool _installed;
    private static int _attempts;
    private static int _lastScannedAsmCount = -1;
    private static int _scanMisses;
    private static int _logs;

    /// <summary>`CombatContext.Creatures`（`List&lt;Creature&gt;`）—— 反射查一次。</summary>
    private static FieldInfo? _creaturesField;

    internal static bool Installed => _installed;

    /// <summary>`AssemblyLoad` 事件是否已经订上（顾问可能比我们晚加载）。</summary>
    private static bool _hookedAssemblyLoad;

    internal static void TryInstall()
    {
        if (_installed) return;

        // ★ 顾问的程序集**比我们晚**进 AppDomain（主菜单阶段就加载，但晚于我们的 `LogOnce`）⇒
        //   第一次 `TryInstall` 一定「没找到」。4Hz 慢车道只在**战斗里**走，而这条补丁要在**第一场战斗开始前**
        //   就位（不然开局那几手顾问还会建议打奥斯提）。所以照 `SpireAdvisorVocabAliasPatch` 的做法
        //   订 `AppDomain.AssemblyLoad`：新程序集一进来就再看一眼（幂等、O(1) 快路径）。
        if (!_hookedAssemblyLoad)
        {
            _hookedAssemblyLoad = true;
            try { AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoaded; } catch { /* 忽略 */ }
        }

        _attempts++;
        try
        {
            int asmCount;
            try { asmCount = AppDomain.CurrentDomain.GetAssemblies().Length; } catch { asmCount = -1; }
            if (asmCount > 0 && asmCount == _lastScannedAsmCount)
            {
                if (++_scanMisses == 3)
                {
                    Logger.Log("[CharBoss] AI 顾问（SpireAdvisor）目标过滤：还没等到它加载（有新程序集时会再看一眼）");
                }
                return;
            }
            _lastScannedAsmCount = asmCount;
            _scanMisses = 0;

            var type = FindType(DecisionTypeName, ShortTypeName);
            if (type == null)
            {
                if (_attempts <= 2)
                {
                    Logger.Log($"[CharBoss] AI 顾问目标过滤：没找到 {DecisionTypeName} ⇒ 跳过（没装这个模组就属正常）");
                }
                return;
            }

            var method = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "IsHittable" && !m.IsGenericMethodDefinition
                                     && m.GetParameters().Length == 2
                                     && m.GetParameters()[0].ParameterType.IsClass);
            if (method == null)
            {
                Logger.Log($"[CharBoss] AI 顾问目标过滤：{DecisionTypeName} 里找不到 IsHittable(CombatContext, int)（版本不符）⇒ 跳过");
                return;
            }

            new Harmony("CharacterBosses.spireadvisor.unselectablepet").Patch(method,
                prefix: new HarmonyMethod(typeof(SpireAdvisorUnselectablePetPatch)
                    .GetMethod(nameof(OnAdvisorTargetHittable), BindingFlags.Static | BindingFlags.NonPublic)!));
            _installed = true;
            Logger.Log("[CharBoss] AI 顾问（SpireAdvisor）目标过滤：已挂上 —— 敌方奥斯提/随从不会再被当作\"可选中目标\"" +
                       "（只改顾问的候选动作，游戏本体逻辑一字未动）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] AI 顾问目标过滤安装失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// `CombatDecision.IsHittable(CombatContext info, int index)` 的前缀：敌方随从 ⇒ 直接答「不可命中」。
    /// ⚠ 方法名不能叫 `Prefix` / `Postfix`（`ModEntry.Initialize` 会把所有类型丢给
    ///   `harmony.CreateClassProcessor`，那种名字会被当成补丁方法解析并刷一条 HarmonyException 日志）。
    /// ⚠ 参数名必须与对方一致：`info`、`index`（Harmony 按名字注入）。
    /// </summary>
    private static bool OnAdvisorTargetHittable(object? info, int index, ref bool __result)
    {
        try
        {
            var creature = CreatureAt(info, index);
            if (creature == null) return true;
            if (!UnselectableForPlayer(creature)) return true;
            if (_logs++ < 12)
            {
                string name = "<未知>";
                try { name = creature.Name ?? name; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] AI 顾问：{name} 是敌方随从而非可选目标 ⇒ 不把它排进候选动作" +
                           "（玩家点不中它，这条建议做不到）");
            }
            __result = false;
            return false;
        }
        catch { return true; }
    }

    /// <summary>程序集加载事件：只要新程序集进来就再看一眼（幂等）。</summary>
    private static void OnAssemblyLoaded(object? sender, AssemblyLoadEventArgs e)
    {
        if (_installed) return;
        try
        {
            var asm = e.LoadedAssembly;
            if (asm == null) return;
            if (asm.GetType(DecisionTypeName, throwOnError: false) == null)
            {
                string name;
                try { name = asm.GetName().Name ?? string.Empty; } catch { name = string.Empty; }
                if (name.IndexOf("SpireAdvisor", StringComparison.OrdinalIgnoreCase) < 0) return;
                bool found = false;
                try
                {
                    foreach (var candidate in asm.GetTypes())
                    {
                        if (candidate != null && candidate.Name == ShortTypeName) { found = true; break; }
                    }
                }
                catch { /* 类型加载不全就看下次 */ }
                if (!found) return;
            }
            _lastScannedAsmCount = -1;      // 复位「程序集数量没变就早退」那条短路
            TryInstall();
        }
        catch { /* 绝不影响加载流程 */ }
    }

    /// <summary>玩家点不中的敌方生物：我们 Boss 的奥斯提 / 其它敌方侧的宠物。</summary>
    private static bool UnselectableForPlayer(Creature creature)
    {
        try
        {
            if (creature.Side != CombatSide.Enemy) return false;      // 玩家侧（含玩家自己的奥斯提）不动
            if (Core.BossOsty.IsBossOsty(creature)) return true;      // 她的奥斯提（PetOwner 可能是 null ⇒ 用它的判据）
            if (Core.BossWuppy.IsBossWuppy(creature)) return true;    // Boss 的瓦皮和奥斯提一样：只承伤、玩家点不中
            if (creature.IsPet) return true;                          // 其它敌方侧宠物同理：不可选中
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>从 `CombatContext` 里按 index 取生物（反射读公开字段 `Creatures`）。</summary>
    private static Creature? CreatureAt(object? info, int index)
    {
        try
        {
            if (info == null) return null;
            var field = _creaturesField ??= info.GetType().GetField("Creatures",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return null;
            if (field.GetValue(info) is not List<Creature> list) return null;
            if (index < 0 || index >= list.Count) return null;
            return list[index];
        }
        catch { return null; }
    }

    private static Type? FindType(string fullName, string shortName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = asm.GetType(fullName, throwOnError: false);
                    if (type != null) return type;
                    foreach (var candidate in asm.GetTypes())
                    {
                        if (candidate != null && candidate.Name == shortName) return candidate;
                    }
                }
                catch { /* 忽略这一个程序集 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
