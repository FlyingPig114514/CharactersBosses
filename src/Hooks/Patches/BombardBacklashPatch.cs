using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CharacterBosses.Powers;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// **轰击储醒来之后，轰击的伤害必须落在地自己身上**（用户 2026-12-16：
/// 「轰击储醒后它的轰击应该转为打自己啊，怎么还打玩家？」）。
///
/// ## 两次实机定位（都是日志铁证）
/// 第一次（v0.2.1332，23:47:13）：
/// ```
/// 环绕轨道·轰击目标：… 已唤醒=True … 本机目标=她自己（反噬）     ← AutoPlay 前缀确实改了 target
/// 效果追踪 HP  Silent −11.25 ← CreatureCmd.Damage              ← 掉血的却是玩家
/// ```
/// 第二次（v0.2.1333，探针①/②）：
/// ```
/// 轰击探针①：BeforeCardPlayed 时 cardPlay.Target=P#cbb87c（Awake=True）
/// 轰击探针②：AttackCommand.Execute 开始 —— SingleTarget=P#cbb87c（单目标/多目标/随机 = True/False/False）
/// ```
/// ⇒ ① `AutoPlay` 那个 `ref Creature target` 的写入**没到 `cardPlay`**（进 `BeforeCardPlayed` 时已经是玩家了）；
///    ② v0.2.1333 打的 `CreatureCmd.Damage(…, IEnumerable&lt;Creature&gt; targets, …)` 重载**根本没被调到** ——
///    反编译 115 的 `AttackCommand.Execute`：它走的是
///    `CreatureCmd.Damage(amount, choiceContext, **targetData: IEnumerable&lt;DamageTargetData&gt;**, props,
///    dealer: Attacker, cardSource: ModelSource as CardModel, cardPlay)`，
///    而 `DamageTargetData` 那个重载是**自成一套**的实现（按 `d.target` 逐个算），
///    **不会**转调 `IEnumerable&lt;Creature&gt;` 那个。
///
/// ## 所以这里改成：把**所有** `CreatureCmd.Damage` 重载一起挂上
/// `TargetMethods()` 返回 `CreatureCmd` 里全部 `Damage` 重载（115 有 11 个，111/113 也各自有），
/// 前缀用 `__originalMethod` 的**参数名**认出「目标参数 / dealer / cardSource」三个位置，
/// 再把「目标参数」按它自己的形状换掉：
///   · `Creature`（单目标）⇒ 换成 `dealer`（她自己）；
///   · `IEnumerable&lt;Creature&gt;` ⇒ 换成 `[她自己]`；
///   · `IEnumerable&lt;DamageTargetData&gt;` 这类别的元素类型 ⇒ 用反射造一个同类型元素
///     （`Activator` 找「第一个参数是 Creature」的 ctor、其余参数给默认值）再包成 `List<T>`。
///
/// 判据（缺一不可，所以不会误伤）：
///   ① `BossOrbitalBombardPower.Awake`（她醒了）；
///   ② 卡源是 `BOMBARDMENT`；
///   ③ 出手的是**我们的轰击储**（`SpawnVariantKey == 「REGENT_BOMBARD」`）。
/// 没醒 ⇒ 一个字节都不改（照旧打玩家）；别的 Boss / 原版怪 / 玩家自己打轰击 ⇒ 不碰；
/// 目标本来就是她自己 ⇒ 幂等放过。整个前缀只改 `__args` 里的目标参数，**不碰任何战斗状态**。
/// </summary>
[HarmonyPatch]
internal static class BombardBacklashPatch
{
    private static int _logs;

    internal static IEnumerable<MethodBase> TargetMethods()
    {
        var list = new List<MethodBase>();
        try
        {
            foreach (var m in typeof(CreatureCmd).GetMethods(
                         BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic))
            {
                if (m.Name == "Damage") list.Add(m);
            }
        }
        catch { /* 拿不到就一个都不挂 */ }
        return list;
    }

    [HarmonyPrefix]
    private static void Prefix(MethodBase? __originalMethod, object[]? __args)
    {
        try
        {
            if (__originalMethod == null || __args == null) return;
            if (!BossOrbitalBombardPower.Awake) return;                 // 没醒：照旧打玩家

            var ps = __originalMethod.GetParameters();
            if (ps.Length > __args.Length) return;

            int iTarget = -1, iDealer = -1, iCard = -1;
            for (int i = 0; i < ps.Length; i++)
            {
                switch (ps[i].Name)
                {
                    case "target":
                    case "targets":
                    case "targetData":
                        if (iTarget < 0) iTarget = i;
                        break;
                    case "dealer":
                        iDealer = i;
                        break;
                    case "cardSource":
                        iCard = i;
                        break;
                }
            }
            if (iTarget < 0 || iDealer < 0 || iCard < 0) return;

            if (__args[iCard] is not CardModel card) return;
            string entry;
            try { entry = card.Id.Entry; } catch { return; }
            if (!string.Equals(entry, "BOMBARDMENT", StringComparison.Ordinal)) return;

            if (__args[iDealer] is not Creature dealer) return;
            if (dealer.Monster is not Monsters.CharBossMonster boss) return;
            string? variant = null;
            try { variant = boss.SpawnVariantKey; } catch { variant = null; }
            if (!string.Equals(variant, "REGENT_BOMBARD", StringComparison.Ordinal)) return;

            object? arg = __args[iTarget];
            if (arg == null) return;                                    // 空目标：原版自己会当成「没得打」

            // ── 形状 ①：单目标 `Creature` ────────────────────────────────
            if (arg is Creature single)
            {
                if (ReferenceEquals(single, dealer)) return;
                __args[iTarget] = dealer;
                Log(entry, Describe(arg), dealer);
                return;
            }

            // ── 形状 ②③：集合（`IEnumerable<Creature>` / `IEnumerable<DamageTargetData>` …）──
            var targetParamType = ps[iTarget].ParameterType;
            Type? elem = ElementTypeOf(targetParamType) ?? ElementTypeOf(arg.GetType());
            if (elem == null) return;

            if (AlreadyHers(arg, dealer, elem)) return;

            object? replacement = BuildSingle(elem, dealer);
            if (replacement == null) return;
            __args[iTarget] = replacement;
            Log(entry, Describe(arg), dealer);
        }
        catch { /* 判不出来就交回原版 */ }
    }

    private static void Log(string entry, string from, Creature dealer)
    {
        if (_logs++ >= 24) return;
        string her = "?";
        try { her = dealer.Monster?.Id.Entry ?? dealer.Name ?? "?"; } catch { /* 忽略 */ }
        Logger.Log($"[CharBoss] 环绕轨道·反噬：{entry} 的目标从 {from} 改成**她自己**（{her}。" +
                   "醒着 ⇒ 这一发打储君本人；`CreatureCmd.Damage` 前缀兜底）");
    }

    /// <summary>集合参数的「元素类型」（`IEnumerable&lt;T&gt;` / 数组 / 其它泛型集合都认）。</summary>
    private static Type? ElementTypeOf(Type? t)
    {
        try
        {
            if (t == null) return null;
            if (t == typeof(Creature)) return null;
            if (t.IsArray) return t.GetElementType();
            if (t.IsGenericType)
            {
                var args = t.GetGenericArguments();
                if (args.Length == 1) return args[0];
            }
            foreach (var itf in t.GetInterfaces())
            {
                if (itf.IsGenericType && itf.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                {
                    return itf.GetGenericArguments()[0];
                }
            }
            return null;
        }
        catch { return null; }
    }

    /// <summary>目标集合里**只有她一个**就算已经对了（幂等）。</summary>
    private static bool AlreadyHers(object arg, Creature dealer, Type elem)
    {
        try
        {
            int n = 0;
            foreach (var item in (System.Collections.IEnumerable)arg)
            {
                n++;
                if (n > 1) return false;
                object? target = item;
                if (elem == typeof(Creature)) target = item;
                else
                {
                    // 结构体（DamageTargetData 之类）：找那个名叫 target 的字段/属性
                    var f = elem.GetField("target",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var prop = elem.GetProperty("target",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    target = f != null ? f.GetValue(item) : prop?.GetValue(item);
                }
                if (!ReferenceEquals(target, dealer)) return false;
            }
            return n == 1;
        }
        catch { return false; }
    }

    /// <summary>造一份「只有她」的目标集合（元素类型按参数自己的来：`Creature` 或 `DamageTargetData` 等）。</summary>
    private static object? BuildSingle(Type elem, Creature dealer)
    {
        try
        {
            object? item;
            if (elem == typeof(Creature)) item = dealer;
            else
            {
                var ctor = elem.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(c => c.GetParameters().Length > 0
                                && typeof(Creature).IsAssignableFrom(c.GetParameters()[0].ParameterType))
                    .OrderBy(c => c.GetParameters().Length)
                    .FirstOrDefault();
                if (ctor == null) return null;
                var cps = ctor.GetParameters();
                var cargs = new object?[cps.Length];
                cargs[0] = dealer;
                for (int k = 1; k < cps.Length; k++)
                {
                    cargs[k] = cps[k].HasDefaultValue
                        ? cps[k].DefaultValue
                        : (cps[k].ParameterType.IsValueType
                            ? Activator.CreateInstance(cps[k].ParameterType)
                            : null);
                }
                item = ctor.Invoke(cargs);
            }

            var listType = typeof(List<>).MakeGenericType(elem);
            var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
            list.Add(item);
            return list;
        }
        catch { return null; }
    }

    /// <summary>
    /// 备用：如果 `cardPlay.Target` 还没改过来，就在 `Hook.BeforeCardPlayed` 那一刻改（见
    /// <see cref="BombardBacklashCardPlayTargetPatch"/>）。这里只负责读参数名用的那几个反射工具。</summary>
    internal static string DescribeArg(object? arg) => Describe(arg);

    private static string Describe(object? arg)
    {
        try
        {
            if (arg == null) return "空";
            if (arg is Creature c) return "[" + (c.Monster?.Id.Entry ?? c.Name ?? "?") + "]";
            var names = new List<string>();
            foreach (var item in (System.Collections.IEnumerable)arg)
            {
                Creature? t = item as Creature;
                if (t == null && item != null)
                {
                    var ty = item.GetType();
                    var f = ty.GetField("target",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var p = ty.GetProperty("target",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    t = (f != null ? f.GetValue(item) : p?.GetValue(item)) as Creature;
                }
                names.Add(t?.Monster?.Id.Entry ?? t?.Name ?? "?");
            }
            return "[" + string.Join(",", names) + "]";
        }
        catch { return "?"; }
    }
}

/// <summary>
/// **动画 / 落点 VFX 也要打在储君自己身上**（v0.2.1335，用户 2026-12-16：
/// 「怎么 2 阶段轰击的动画还是打玩家（虽然伤害确实打在储君自己身上）」）。
///
/// 原因（反编译 `Bombardment.OnPlay`）：
/// <code>
/// ArgumentNullException.ThrowIfNull(cardPlay.Target, "cardPlay.Target");
/// var node = NCombatRoom.Instance?.GetCreatureNode(cardPlay.Target);      // ← 落点节点取的是 cardPlay.Target
/// var vfx  = NLargeMagicMissileVfx.Create(node.GetBottomOfHitbox(), …);   // ← 导弹就冲那儿飞
/// DamageCmd.Attack(baseDamage).FromCard(bombardment, cardPlay).Targeting(cardPlay.Target)…
/// </code>
/// 伤害那一笔已经由 <see cref="BombardBacklashPatch"/> 在 `CreatureCmd.Damage` 上兜成了「打她自己」，
/// 可 `cardPlay.Target` 还是玩家（`CardCmd.AutoPlay` 前缀里那个 `ref Creature target` 没写进去；
/// 探针① 抓到的就是这一行：`BeforeCardPlayed 时 cardPlay.Target=P#cbb87c（Awake=True）`）
/// ⇒ 导弹飞行 + 命中特效照旧冲玩家。
///
/// 这里挂 `Hook.BeforeCardPlayed` 的**前缀** —— `OnPlayWrapper` 里它正好跑在 `card.OnPlay(...)` 之前
/// ⇒ 把 `cardPlay.Target` 改成她本人，落点 VFX / 命中特效 / 攻击指令的目标就一起对上了。
/// ⚠ `CardPlay.Target` 是 `init`-only（反编译：`public Creature? Target { get; init; }`）⇒ C# 里不能再赋值，
///   只能反射（先试属性 setter，再退回 `&lt;Target&gt;k__BackingField`）。
///
/// 判据与 <see cref="BombardBacklashPatch"/> 完全一致（`Awake` ＋ 卡源 `BOMBARDMENT` ＋
/// `SpawnVariantKey == REGENT_BOMBARD`）：没醒不碰、别的牌不碰、别的 Boss 不碰。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.BeforeCardPlayed))]
internal static class BombardBacklashCardPlayTargetPatch
{
    private static int _logs;
    private static bool _resolved;
    private static PropertyInfo? _targetProp;
    private static FieldInfo? _targetField;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Entities.Cards.CardPlay);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            _targetProp = t.GetProperty("Target", F);
            _targetField = t.GetField("<Target>k__BackingField", F);
        }
        catch { /* 纯反射，失败就放弃 */ }
    }

    private static void SetTarget(MegaCrit.Sts2.Core.Entities.Cards.CardPlay play, Creature value)
    {
        try
        {
            if (_targetProp != null && _targetProp.CanWrite) { _targetProp.SetValue(play, value); return; }
        }
        catch { /* 退回字段 */ }
        try { _targetField?.SetValue(play, value); } catch { /* 忽略 */ }
    }

    [HarmonyPrefix]
    public static void Prefix(MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        try
        {
            if (cardPlay == null) return;
            if (!BossOrbitalBombardPower.Awake) return;

            var card = cardPlay.Card;
            if (card == null) return;
            string entry;
            try { entry = card.Id.Entry; } catch { return; }
            if (!string.Equals(entry, "BOMBARDMENT", StringComparison.Ordinal)) return;

            var owner = card.Owner?.Creature;
            if (owner?.Monster is not Monsters.CharBossMonster boss) return;
            string? variant = null;
            try { variant = boss.SpawnVariantKey; } catch { variant = null; }
            if (!string.Equals(variant, "REGENT_BOMBARD", StringComparison.Ordinal)) return;

            var target = cardPlay.Target;
            if (ReferenceEquals(target, owner)) return;                 // 已经是她自己

            Resolve();
            SetTarget(cardPlay, owner);
            if (_logs++ < 24)
            {
                Logger.Log("[CharBoss] 环绕轨道·反噬（画面）：BeforeCardPlayed 时把 cardPlay.Target 从 " +
                           BombardBacklashPatch.DescribeArg(target) + " 改成**她自己**（" +
                           (owner.Monster?.Id.Entry ?? "?") + "）" +
                           " ⇒ 导弹落点 / 命中特效 / 攻击指令的目标一起对上");
            }
        }
        catch { /* 纯画面修正，失败不影响伤害那道兜底 */ }
    }
}
