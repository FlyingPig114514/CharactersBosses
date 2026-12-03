using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// **只读探针**：「大限已至」（<c>TIMES_UP</c>）的伤害到底按谁身上的灾厄算的。
///
/// 起因（用户 2026-12-03）：她身上 **92 层灾厄**，玩家自己身上 **15 层**（精神过载），
/// 手里「大限已至」卡面写「造成 **15** 点伤害」，实际打出去也按 ~15 结算（×致死后 ≈22）。
/// 反编译 `TimesUp.CanonicalVars`：
/// <code>
/// new CalculationBaseVar(0m),
/// new ExtraDamageVar(1m),
/// new CalculatedDamageVar(ValueProp.Move).WithMultiplier((CardModel _, Creature? target) =&gt;
///     target?.GetPowerAmount&lt;DoomPower&gt;() ?? 0)
/// </code>
/// ⇒ 伤害 = **传入的那个目标**身上的灾厄。显示 15 就意味着「传进去的目标不是她，而是某个有 15 层灾厄的生物」。
/// 但「为什么目标会传错」光看代码推不出来（可能是预览目标、可能是我们的翻侧/收窄残留、
/// 也可能是别的模组），所以这里**只记录事实**：每次 <c>CalculatedVar.Calculate</c> 与
/// <c>TimesUp.OnPlay</c> 都把「目标是谁 / 它身上几层灾厄 / 算出多少」打一行（各上限 20 行/场）。
///
/// ⚠ 纯诊断：**不改任何状态、不改任何数值**，算出来的东西原样返回。
/// </summary>
[HarmonyPatch]
internal static class TimesUpDamageTracePatch
{
    private const string TimesUp = "TIMES_UP";

    private static int _calcLogs;
    private static int _playLogs;

    private static FieldInfo? _ownerField;
    private static bool _ownerSearched;

    private static AbstractModel? OwnerOf(DynamicVar? v)
    {
        try
        {
            if (v == null) return null;
            if (!_ownerSearched)
            {
                _ownerSearched = true;
                _ownerField = typeof(DynamicVar).GetField("_owner",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (_ownerField == null)
                    Logger.Log("[CharBoss] 大限已至探针：读不到 DynamicVar._owner ⇒ 关掉这条探针");
            }
            return _ownerField?.GetValue(v) as AbstractModel;
        }
        catch { return null; }
    }

    /// <summary>`CalculatedVar.Calculate(Creature)` —— 卡面预览与真实结算都走它。</summary>
    internal static IEnumerable<MethodBase> TargetMethods()
    {
        var m = AccessTools.Method(typeof(CalculatedVar), "Calculate", new[] { typeof(Creature) });
        if (m != null) yield return m;
    }

    private static void Postfix(CalculatedVar __instance, Creature? target, ref decimal __result)
    {
        try
        {
            if (_calcLogs >= 200) return;
            var owner = OwnerOf(__instance) as CardModel;
            if (owner == null) return;
            string entry;
            try { entry = owner.Id.Entry; } catch { return; }
            if (!string.Equals(entry, TimesUp, StringComparison.Ordinal)) return;

            _calcLogs++;
            Logger.Log($"[CharBoss] 大限已至探针·试算：目标={Describe(target)}、她/他身上的灾厄={DoomOf(target)}、" +
                       $"牌主={Describe(owner.Owner?.Creature)}（{(owner.Owner?.Creature?.Monster != null ? "怪物/Boss" : "真人玩家")}）" +
                       $"⇒ 算出 {__result}｜翻侧状态：{FlipState()}" +
                       $"（第 {_calcLogs} 次，最多 20 次）");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// 那一刻 `HittableEnemies` 的翻侧状态（v0.2.1078）——
    /// 如果这里显示 `ForceRelativeSide=True` / `BossActingDepth>0` 而当前其实是玩家回合，
    /// 就说明「玩家自己的牌在预览时被翻侧了」，那正是目标解析到她/他自己的那种情况。
    /// </summary>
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

            return $"回合={side}、BossActingDepth={Patches.HittableEnemiesSidePatch.BossActingDepth}、" +
                   $"ForceRelativeHold={Patches.HittableEnemiesSidePatch.ForceRelativeHold}、" +
                   $"ForceRelativeSide={Patches.HittableEnemiesSidePatch.ForceRelativeSide}";
        }
        catch { return "?"; }
    }

    private static int DoomOf(Creature? creature)
    {
        try { return creature?.GetPowerAmount<DoomPower>() ?? 0; } catch { return -1; }
    }

    private static string Describe(Creature? creature)
    {
        try
        {
            if (creature == null) return "null";
            string name;
            try { name = creature.Name; } catch { name = "?"; }
            string side = "?";
            try { side = creature.Side.ToString(); } catch { /* 忽略 */ }
            string kind = creature.Monster != null ? "怪" : (creature.Player != null ? "玩家" : "其它");
            return $"{name}({side}/{kind})";
        }
        catch { return "?"; }
    }

    /// <summary>
    /// **伤害入口探针**：`CreatureCmd.Damage(ctx, targets, amount, props, dealer, cardSource, cardPlay, hookType)`。
    ///
    /// 为什么要它：反编译 `AttackCommand` 第 514 行（2026-12-03 实证）——
    /// <code>
    /// amount: (_calculatedDamageVar == null) ? _damagePerHit : _calculatedDamageVar.Calculate(singleTarget)
    /// </code>
    /// ⇒ 出牌时**是会按目标重算的**，所以「卡上存着旧值」那个理论也不对。
    /// 那就只剩：算出来的数在这条管道里被改小了，或者目标在这条管道里被换掉了。
    /// 这里只记录**进入管道那一刻的数量与目标**（纯只读），与后面实际的掉血一对比就知道是哪一半。
    /// </summary>
    [HarmonyPatch]
    internal static class DamageEntryTrace
    {
        private static int _logs;

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            // ★ v0.2.1084：v0.2.1083 只挂了「8 参数」那一个重载，而 `AttackCommand` 实际调的是**7 参数**那个
            //   ⇒ 一条都没记到。现在把**所有带 decimal amount 的 Damage 重载**都挂上，运行时按类型取参数。
            var t = typeof(MegaCrit.Sts2.Core.Commands.CreatureCmd);
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Damage") continue;
                bool hasDecimal = false, hasTargets = false;
                foreach (var p in m.GetParameters())
                {
                    if (p.ParameterType == typeof(decimal)) hasDecimal = true;
                    if (p.ParameterType == typeof(IEnumerable<Creature>)) hasTargets = true;
                }
                if (hasDecimal && hasTargets) yield return m;
            }
        }

        private static void Prefix(object[] __args)
        {
            try
            {
                if (_logs >= 40 || __args == null) return;

                decimal amount = -1m;
                object? targetsRaw = null;
                CardModel? cardSource = null;
                Creature? dealer = null;
                foreach (var a in __args)
                {
                    if (a is decimal d && amount < 0m) amount = d;
                    else if (a is IEnumerable<Creature> list && targetsRaw == null) targetsRaw = list;
                    else if (a is CardModel cm && cardSource == null) cardSource = cm;
                    else if (a is Creature c && dealer == null) dealer = c;
                }

                string entry = "?";
                try { entry = cardSource?.Id.Entry ?? "?"; } catch { /* 忽略 */ }
                if (!string.Equals(entry, TimesUp, StringComparison.Ordinal)) return;

                _logs++;
                string targets = "?";
                try
                {
                    if (targetsRaw is IEnumerable<Creature> l)
                        targets = string.Join("、", l.Select(Describe));
                }
                catch { /* 忽略 */ }

                Logger.Log($"[CharBoss] 大限已至探针·伤害入口：amount={amount}、目标=[{targets}]、" +
                           $"dealer={Describe(dealer)}（第 {_logs} 次，最多 40 次）");
            }
            catch { /* 纯诊断 */ }
        }
    }

    /// <summary>
    /// **卡面文本探针**：`CardModel.GetDescriptionForPile(pileType, target)` —— 卡面「（造成 N 点伤害）」
    /// 就是它算的。把「它拿到的目标是谁」记下来，才能解释为什么她 37 层灾厄、卡面却写 16。
    /// </summary>
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.GetDescriptionForPile),
        new[] { typeof(MegaCrit.Sts2.Core.Entities.Cards.PileType), typeof(Creature) })]
    internal static class DescriptionTrace
    {
        private static int _logs;

        private static void Postfix(CardModel __instance, Creature __1)
        {
            try
            {
                if (_logs >= 30) return;
                string entry;
                try { entry = __instance.Id.Entry; } catch { return; }
                if (!string.Equals(entry, TimesUp, StringComparison.Ordinal)) return;

                _logs++;
                Logger.Log($"[CharBoss] 大限已至探针·卡面文本：它拿到的目标={Describe(__1)}" +
                           $"（灾厄={DoomOf(__1)}）、牌主={Describe(__instance.Owner?.Creature)}" +
                           $"（第 {_logs} 次，最多 30 次）");
            }
            catch { /* 纯诊断 */ }
        }
    }

    /// <summary>
    /// `TimesUp.OnPlay` —— 真正打出去那一刻，手里这张牌拿到的目标是谁。
    /// </summary>
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Cards.TimesUp), "OnPlay")]
    internal static class OnPlayTrace
    {
        private static void Prefix(MegaCrit.Sts2.Core.Models.Cards.TimesUp __instance,
                                   MegaCrit.Sts2.Core.Entities.Cards.CardPlay __1)
        {
            try
            {
                if (_playLogs >= 20) return;
                _playLogs++;
                var target = __1?.Target;
                // ★ v0.2.1082：**出牌那一刻**自己再算一遍公式，并把卡上存着的值一起打出来 ——
                //   日志已经证明「目标对、灾厄对、Calculate 也对」，可伤害却按一个更早的数字结算
                //   （22:20 她 22 层时算出 22，22:21 出牌时她 117 层，实际只扣了 22）。
                //   所以现在要分清：是**出牌时公式没重算**（存着旧值），还是算对了但被打折。
                decimal calc = -1m;
                try
                {
                    if (__instance.DynamicVars.TryGetValue("CalculatedDamage", out var dv) && dv is CalculatedVar cv)
                        calc = cv.Calculate(target);
                }
                catch { /* 纯诊断 */ }

                decimal preview = -1m, baseValue = -1m;
                try
                {
                    if (__instance.DynamicVars.TryGetValue("CalculatedDamage", out var dv2) && dv2 != null)
                    { preview = dv2.PreviewValue; baseValue = dv2.BaseValue; }
                }
                catch { /* 纯诊断 */ }

                Logger.Log($"[CharBoss] 大限已至探针·出牌：目标={Describe(target)}、目标身上的灾厄={DoomOf(target)}、" +
                           $"牌主={Describe(__instance.Owner?.Creature)}" +
                           $"、牌上留着的 CurrentTarget={Describe(__instance.CurrentTarget)}" +
                           $"（其中灾厄={DoomOf(__instance.CurrentTarget)}）" +
                           $"｜现算 Calculate(目标)={calc}、卡上 PreviewValue={preview}、BaseValue={baseValue}" +
                           $"（第 {_playLogs} 次，最多 20 次）");

                // ⚠ v0.2.1083（用户 2026-12-03：「你不会是把原版的这张牌的逻辑改了然后在这里瞎算吧」）：
                //   v0.2.1082 那段「用真实目标重算这张牌」的写法**已删除** —— 那是基于猜测往原版卡的
                //   DynamicVars 里写值，用户实测卡面数字反而变成了另一个对不上的数（37 层灾厄显示 16）。
                //   ⇒ 这个文件恢复成**纯只读探针**，一行状态都不改。真正的修法要等看清
                //   `DamageCmd.Attack(DynamicVar)` 到底取哪个字段（BaseValue / PreviewValue / Calculate）。
            }
            catch { /* 纯诊断 */ }
        }
    }
}
