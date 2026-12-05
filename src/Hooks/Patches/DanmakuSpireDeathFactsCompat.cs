using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// 和「弹幕尖塔（DanmakuSpire）」的兼容补丁 —— 修它把**玩家侧宠物**记成「被击杀的怪物」的问题。
///
/// == 现象（用户 2026-12-05）==
/// 玩亡灵契约师时几乎每场打完都会刷「二审维持原判 / 再审维持原判 / 往期嘉宾退场」（规则 A4 `Reconviction`），
/// 玩其它角色则一切正常。
///
/// == 它的判定链（反编译 DanmakuSpire 1.2.2.1）==
/// 1. <c>GameIntegration.Rules.DeathRulesPatch+InvokeDiedEventPatch.Prefix(Creature)</c> 挂在
///    原版 <c>Creature.InvokeDiedEvent()</c> 上，用
///    <code>bool isMonster = __instance.IsMonster;</code>
///    判断「这是不是怪物死亡」；是就把 <c>__instance.ModelId.Entry</c> 塞进
///    <c>ModRunState.CurrentCombatKilledMonsterTypes</c> / <c>CurrentCombatMonsterTypes</c>
///    并发布 <c>CreatureDeathConfirmedFact</c>。
/// 2. 战斗结束时 <c>PhaseRouter.EvaluateReconviction(CombatEndedFact)</c> 拿
///    「本场击杀的类型集合」 ∩ 「本局之前击杀过的类型集合」
///    （<c>CombatRuleEvaluators.MatchReconvictionMonsterTypes</c>），**非空就发 A4**。
///
/// == 根因（不是我们的 Boss）==
/// 原版 <c>Creature.IsMonster =&gt; Monster != null</c>（见反编译 `Creature.cs:154`）**只看模型类型、不看阵营**，
/// 而亡灵契约师的爪牙奥斯提（Osty）本身就是 <c>MonsterModel</c> ⇒ 玩家自己的随从「倒下」时
/// <c>IsMonster == true</c>。于是玩家每场都会「击杀」一次 `OSTY`，之后任意一场再倒一次就命中 A4。
///
/// 实测证据（`%APPDATA%\SlayTheSpire2\DanmakuSpire\coverage\trace-*.jsonl`）：
/// <list type="bullet">
/// <item>玩家本体是亡灵契约师的那局（<c>"sourceCharacterId":"NECROBINDER"</c>）20 场战斗里 A4 命中 18 次，
///       其中 16 次 <c>matched=OSTY</c>；</item>
/// <item>敌阵只有 <c>PHROG_PARASITE</c> 的那场也出现了
///       <c>{"factType":"CreatureDeathConfirmedFact","creatureId":"OSTY","isPlayer":false}</c>
///       —— 那只 Osty 只可能是玩家自己的爪牙；</item>
/// <item>同一台机器上玩静默猎手的 9 局，A4 全程只命中 1 次（`EXOSKELETON`，普通怪真的重复）。</item>
/// </list>
///
/// == 本补丁做的事 ==
/// 把它的那一个 <c>get_IsMonster</c> 调用点换成 <see cref="CountsAsEnemyMonster"/>：
/// <c>IsMonster &amp;&amp; Side == CombatSide.Enemy</c> ⇒ 玩家侧（Side = Player）的怪物模型不再被当成
/// 「被击杀的怪物」。敌方召唤物（仆从 / 敌方的奥斯提）阵营仍是 Enemy，照旧统计。
///
/// == 安全性 ==
/// <list type="bullet">
/// <item>只在**检测到弹幕尖塔**时才装；没装就是一行日志 + 直接返回。</item>
/// <item>拒绝对不上号的版本：目标类型/方法/参数签名任一不符 ⇒ 不补，只写日志。</item>
/// <item>transpiler 是「把 <c>Creature.get_IsMonster</c> 的调用替换成我们的静态方法」，找不到调用点 ⇒
///       原样返回（等于没装），并记一行 ⚠，方便对方改版后一眼发现。</item>
/// <item>全部包在 try/catch 里，任何异常只写日志，绝不影响我们自己或对方的加载。</item>
/// </list>
///
/// 时机：靠 <see cref="DanmakuSpireDeathFactsCompatBootstrap"/>（优先级 First、挂在同一个
/// <c>Creature.InvokeDiedEvent</c> 上）在**第一次有人死亡之前**懒安装 —— 我们和弹幕尖塔的 mod 初始化
/// 先后顺序不确定，这样两边谁先加载都能补上。
/// </summary>
internal static class DanmakuSpireDeathFactsCompat
{
    /// <summary>弹幕尖塔里负责「死亡 → 记一条击杀」的补丁类（嵌套类型用 <c>+</c> 拼）。</summary>
    private const string TargetTypeName =
        "DanmakuSpire.DanmakuSpireCode.GameIntegration.Rules.DeathRulesPatch+InvokeDiedEventPatch";

    private const string TargetMethodName = "Prefix";

    private const string AssemblyName = "DanmakuSpire";

    private static bool _attempted;
    private static bool _installed;

    /// <summary>兼容补丁是否已生效（诊断用）。</summary>
    internal static bool Installed => _installed;

    /// <summary>
    /// 替代 <c>Creature.get_IsMonster()</c> 的判定：**只有敌方阵营**的怪物模型才算「被击杀的怪物」。
    ///
    /// 原版 <c>IsMonster</c> 只看 <c>Monster != null</c>，玩家侧的奥斯提也是怪物模型；
    /// 而 <c>Side</c> 是阵营（<c>CombatSide.Player</c> / <c>CombatSide.Enemy</c>），正好补上这一刀。
    /// </summary>
    internal static bool CountsAsEnemyMonster(Creature? creature)
    {
        try
        {
            return creature != null && creature.IsMonster && creature.Side == CombatSide.Enemy;
        }
        catch
        {
            // 极端情况下（Creature 正在销毁）退回原版判定，绝不因为我们的兼容层让对方的补丁抛异常。
            return creature != null && creature.IsMonster;
        }
    }

    /// <summary>懒安装：最多尝试一次，失败也记一行，之后不再重试。</summary>
    internal static void TryInstall()
    {
        if (_attempted) return;
        _attempted = true;

        try
        {
            Type? patchType = FindTargetType();
            if (patchType == null)
            {
                Logger.Log($"[CharBoss] 兼容：未检测到「弹幕尖塔」（{AssemblyName}），跳过它的死亡分类兼容补丁。");
                return;
            }

            MethodInfo? prefix = patchType
                .GetMethod(TargetMethodName, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (prefix == null)
            {
                Logger.Log($"[CharBoss] 兼容：弹幕尖塔 {TargetTypeName}.{TargetMethodName} 不存在（版本变了？），跳过。");
                return;
            }

            var parameters = prefix.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Creature))
            {
                Logger.Log($"[CharBoss] 兼容：弹幕尖塔 {TargetMethodName}({string.Join(", ", parameters.Select(p => p.ParameterType.Name))}) " +
                           "签名和预期不符（版本变了？），跳过。");
                return;
            }

            var harmony = new Harmony(ModEntry.ModId);
            harmony.Patch(
                prefix,
                transpiler: new HarmonyMethod(typeof(DanmakuSpireDeathFactsCompat),
                    nameof(ReplaceIsMonsterTranspiler)));

            _installed = true;
            Logger.Log("[CharBoss] 兼容：已修正「弹幕尖塔」的死亡分类 —— 玩家侧宠物（亡灵契约师的奥斯提）" +
                       "不再被记成「被击杀的怪物」，A4「二审维持原判」不会再被它刷出来。");
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 兼容：弹幕尖塔死亡分类补丁安装失败（已忽略，不影响其它功能）: " +
                       $"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// 把目标补丁里的 <c>Creature.get_IsMonster</c> 调用（call / callvirt 都算）换成
    /// <see cref="CountsAsEnemyMonster"/>。找不到调用点就原样返回。
    /// </summary>
    private static IEnumerable<CodeInstruction> ReplaceIsMonsterTranspiler(
        IEnumerable<CodeInstruction> instructions)
    {
        var list = instructions.ToList();
        MethodInfo replacement = AccessTools.Method(typeof(DanmakuSpireDeathFactsCompat),
            nameof(CountsAsEnemyMonster))!;

        int replaced = 0;
        foreach (var code in list)
        {
            if (code.operand is not MethodInfo mi) continue;
            if (mi.DeclaringType != typeof(Creature)) continue;
            if (!string.Equals(mi.Name, "get_IsMonster", StringComparison.Ordinal)) continue;
            if (code.opcode != System.Reflection.Emit.OpCodes.Call &&
                code.opcode != System.Reflection.Emit.OpCodes.Callvirt) continue;

            // 就地改（保留 labels / blocks），不要 new CodeInstruction，否则跳转目标会丢。
            code.opcode = System.Reflection.Emit.OpCodes.Call;
            code.operand = replacement;
            replaced++;
        }

        Logger.Log(replaced > 0
            ? $"[CharBoss] 兼容：弹幕尖塔死亡分类已替换 {replaced} 处 IsMonster 判据。"
            : "[CharBoss] 兼容：⚠ 弹幕尖塔的死亡补丁里没找到 IsMonster 调用点（对方可能已自行修好或重构），本兼容补丁未生效。");

        return list;
    }

    /// <summary>按「已加载程序集」找弹幕尖塔的补丁类型（比扫目录可靠，和 <c>CricketCompat</c> 同一套做法）。</summary>
    private static Type? FindTargetType()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = null;
            try { name = asm.GetName().Name; } catch { /* 动态程序集 */ }
            if (name == null || !name.Equals(AssemblyName, StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                var type = asm.GetType(TargetTypeName, throwOnError: false);
                if (type != null) return type;
            }
            catch { /* 忽略 */ }
        }

        return null;
    }
}

/// <summary>
/// <see cref="DanmakuSpireDeathFactsCompat"/> 的触发器：挂在和对方同一个原版方法
/// <c>Creature.InvokeDiedEvent()</c> 上，优先级 <c>First</c> ⇒ 一定排在它的前缀之前，
/// 于是「第一次有人死亡」时兼容补丁就已经装好，那一场起统计就是对的。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.InvokeDiedEvent))]
[HarmonyPriority(Priority.First)]
internal static class DanmakuSpireDeathFactsCompatBootstrap
{
    // ReSharper disable once UnusedMember.Local
    private static void Prefix() => DanmakuSpireDeathFactsCompat.TryInstall();
}
