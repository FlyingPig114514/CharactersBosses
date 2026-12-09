using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗兽场（`mvm`）在 0.114 上的第三处不兼容：它的「回合场景效果」会让整场战斗死锁。**
///
/// ============ 日志实证（v0.2.1115，16:56:04，红蓝观 vs 塔罗愚） ============
/// <code>
/// 敌方回合结束派发（BeforeSideTurnEnd）：距我们上次回合收尾 +125ms
/// ⚠ 未观察异常全栈：System.MissingMethodException : Method not found:
///     Task&lt;IEnumerable&lt;DamageResult&gt;&gt; CreatureCmd.Damage(
///         PlayerChoiceContext, IEnumerable&lt;Creature&gt;, decimal, ValueProp, Creature, CardModel, CardPlay)
///   ↳ Test.Scripts.Patches.SceneEffectManager.ApplyForRound(CombatState state)
///   ↳ Test.Scripts.Patches.SceneEffectRoundPatch.ApplyAfterTurn(Task original, CombatManager manager)
///   ↳ Test.Scripts.Patches.ToxicPatch.ChainToxicProcessing ← WoundPatch.ChainWoundProcessing
///   ↳ MegaCrit.Sts2.Core.Combat.CombatManager.EndEnemyTurn ← ExecuteEnemyTurn ← StartTurn ← RunTurnLoopAfter
/// </code>
/// 之后整场再无任何推进（`side=Enemy`、两只 Boss `plan=0 turn=1`，再也没有「准备回合重建」）。
/// ⇒ **这才是「第 2 回合起停摆」的真因**，不是交接报告 §2.5 猜的「两只怪同侧」——
/// 反编译 `mvm` 后确认：它本来就把**两侧都放进 `CombatState._enemies`**
/// （靠 `ClonedCreatureIds` 分克隆方/原版方），同侧是它的设计。
///
/// ============ 为什么会抛 ============
/// `SceneEffectManager.ApplyForRound` 调的是 **7 参数**的
/// <c>CreatureCmd.Damage(ctx, IEnumerable&lt;Creature&gt;, decimal, ValueProp, Creature, CardModel, CardPlay)</c>，
/// 而 0.114 里这个多目标重载**已经没有了**（只剩 8 参数版，末尾多 `ModifyDamageHookType`；
/// 用 `ilspy-cli members .refs\sts2_113.dll CreatureCmd` 逐条核对过）。
/// 这是**签名变更、不是改名** ⇒ `AccessTools` 改名表救不了：异常发生在
/// `ApplyForRound` 的 `MoveNext` 被 **JIT 编译**那一刻，方法体一行都还没跑。
///
/// ============ 本文件做什么 ============
/// 在**运行期**（确认斗兽场已加载之后）给它的 `Test.Scripts.Patches.SceneEffectRoundPatch.Postfix`
/// 挂一个返回 false 的 Prefix ⇒ 它不再把 `EndEnemyTurnInternal` 的 `__result` 换成
/// 「原任务 + ApplyAfterTurn」⇒ `ApplyForRound` 永不被调用 ⇒ 不抛 ⇒ `EndEnemyTurn` 跑完 ⇒ 回合继续推进。
///
/// ⚠ **为什么不用 `[HarmonyPatch]` + `[HarmonyPrepare]` 在 `PatchAll` 时装**：
///   本模组的 `PatchAll` 跑在**斗兽场程序集被加载之前**，那时探测必然失败（v0.2.1116 第一次就是这么没挂上，
///   日志：`斗兽场护栏：没装斗兽场 ⇒ 不挂`）。所以改由
///   <see cref="ColosseumEndEnemyTurnGuardPatch"/> 在**真的撞到那个异常时**调用 <see cref="TryInstall"/>。
///
/// ⚠ 为什么挂「它的补丁方法」而不是挂 `EndEnemyTurn` / `ApplyForRound`：
///   · `ApplyForRound` **根本 JIT 不了**，Harmony 建 detour 时就会炸 ⇒ `PatchAll` 中断 ⇒ 全模组补丁失效；
///   · `EndEnemyTurn` 那条护栏在 <see cref="ColosseumEndEnemyTurnGuardPatch"/> 里（吞异常），
///     但它每回合都会白抛一次；这里这一层是**从源头不调用**，两层互为兜底。
///
/// ⚠ 影响面：那个 Postfix 的方法体第一句就是 `if (FirstTurnArrowButtonsPatch.AutoMode)`，
///   也就是**只有斗兽场的怪物互殴模式**才会走到 ⇒ 跳过它**不碰任何正常对局**，也不碰它的下注/记分/结算。
/// ⚠ 代价：竞技场的「每回合场景效果」（例如「本回合所有单位失去等同回合数的生命」）不生效。
///   它在 0.114 上**本来就必抛异常**，所以这不是删功能，而是「把必炸的那一步跳过」。
///   哪天斗兽场自己修好了，把 <see cref="SkipSceneEffects"/> 改成 false 就恢复。
/// </summary>
internal static class ColosseumSceneEffectSkip
{
    /// <summary>关掉它 = 恢复斗兽场自己的回合场景效果（只在它修好 0.114 兼容之后才该关）。</summary>
    internal const bool SkipSceneEffects = true;

    private static bool _tried;
    private static bool _installed;
    private static bool _logged;

    internal static bool Installed => _installed;

    /// <summary>运行期安装（幂等；斗兽场没加载/找不到补丁类就安静地跳过）。</summary>
    internal static void TryInstall()
    {
        if (!SkipSceneEffects) return;
        if (_tried) return;
        _tried = true;

        try
        {
            MethodInfo? target = FindPostfix();
            if (target == null)
            {
                Logger.Log("[CharBoss] 斗兽场护栏：没找到 SceneEffectRoundPatch.Postfix ⇒ 只靠 EndEnemyTurn 那层吞异常兜底");
                return;
            }

            var prefix = new HarmonyMethod(typeof(ColosseumSceneEffectSkip)
                .GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic));
            new Harmony("CharacterBosses.colosseum.sceneeffect").Patch(target, prefix: prefix);
            _installed = true;
            Logger.Log("[CharBoss] 斗兽场护栏（源头层）：已给它的 SceneEffectRoundPatch.Postfix 挂上跳过前缀 ⇒ " +
                       "`SceneEffectManager.ApplyForRound` 不会再被调用（那一步在 0.114 必抛 MissingMethodException）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 斗兽场护栏：运行期安装失败（不影响 EndEnemyTurn 那层兜底）: " + e.Message);
        }
    }

    /// <summary>`void Postfix(CombatManager __instance, ref Task __result)`（斗兽场自己的补丁方法）。</summary>
    private static MethodInfo? FindPostfix()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? t = null;
            try { t = asm.GetType("Test.Scripts.Patches.SceneEffectRoundPatch", throwOnError: false); }
            catch { t = null; }
            if (t == null) continue;

            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.Name != "Postfix") continue;
                var ps = m.GetParameters();
                if (ps.Length != 2) continue;
                if (ps[0].ParameterType != typeof(CombatManager)) continue;
                if (ps[1].ParameterType != typeof(Task).MakeByRefType()) continue;
                return m;
            }
        }
        return null;
    }

    /// <summary>返回 false ⇒ 斗兽场那个 Postfix 不执行（`__result` 就还是原版任务的引用）。</summary>
    private static bool Prefix()
    {
        if (!_logged)
        {
            _logged = true;
            try
            {
                Logger.Log("[CharBoss] 斗兽场护栏：已拦下一次「回合场景效果」pass（`CreatureCmd.Damage` 的 7 参数多目标重载" +
                           "在 0.114 已被移除，调用它必抛）⇒ 这一场之后的回合不再被它炸掉");
            }
            catch { /* 忽略 */ }
        }
        return false;
    }
}
