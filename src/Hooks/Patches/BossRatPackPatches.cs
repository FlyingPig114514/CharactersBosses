using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// 「群起攻之」双尾鼠的**行动时机**：所有玩家回合结束后、所有敌方回合开始前。
/// 挂 `CombatManager.AfterAllPlayersReadyToEndTurn`（= 玩家们全点了结束回合之后、敌方回合开始之前）的**后缀**，
/// 逐只 `await rat.TakeTurn()`（原版 `TwoTailedRat` 自己那套 AI：抓 / 咬 / 尖啸 / 呼唤同伴）。
/// 只在本模组 <see cref="CharBossMonster"/> 的战斗里、且场上真有双尾鼠时才动手（其它战斗零开销）。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "AfterAllPlayersReadyToEndTurn")]
public static class BossRatPackTurnPatch
{
    private static int _logs;

    /// <summary>
    /// ★★★ v0.2.1561（玩家 2026-12-22 联机不同步）：**把驱动接进游戏自己的 await 链**，
    /// 不再 fire-and-forget。
    ///
    /// 以前 `_ = BossRats.DriveAsync(state)` —— 我们启动一个「谁也不 await」的任务，让它在
    /// 「玩家结束回合之后」**和原版敌方回合赛跑**。单机无所谓，联机里两边跑完的时刻不一样，
    /// 而游戏在固定节点取校验和 ⇒ 状态对不上（`Checksum ID 53 doesn't match`，STATE DUMP 里
    /// 房主 1 只双尾鼠、客人 2 只）。现在改成 `__result = ChainAsync(__result, state)`
    /// —— 原版 `EndPlayerTurnPhaseOneInternal` 会 `await AfterAllPlayersReadyToEndTurn(...)`
    /// ⇒ 我们的鼠**一定**在原版敌方回合开始之前、两端同一位置跑完。
    /// （同一个套路：`BossRatSummonPatch` 也是 `__result = WrapAsync(...)`。）
    /// </summary>
    [HarmonyPostfix]
    public static void Postfix(CombatManager __instance, ref Task __result)
    {
        try
        {
            if (__instance == null) return;
            // ★★★ v0.2.1554：**这道闸以前漏了**。原版普通遭遇 `TWO_TAILED_RATS_NORMAL`（一层三只双尾鼠）
            //   里也有 `TwoTailedRat`，于是我们在「玩家结束回合之后」先驱动一次、原版敌方回合又跑一次
            //   ⇒ 每只鼠每回合出手两次 = 玩家反馈的「**双尾鼠对我打出了双倍的伤害**」。
            //   现在：这一场里没有「我们自己接管」的双尾鼠 ⇒ 什么都不做（原样交给原版）。
            var state = __instance.DebugOnlyGetState();
            if (!BossRats.AnyManagedRat(state))
            {
                int rats = BossRats.AllRats(state).Count;
                if (rats > 0 && _logs++ < 6)
                    Logger.Log($"[CharBoss] 群起攻之：这一场有 {rats} 只原版双尾鼠，但都不是我们接管的 ⇒ 不驱动（交给原版，避免每回合出手两次）");
                return;
            }
            __result = ChainAsync(__result, state);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：驱动双尾鼠异常（忽略）: " + e.Message); }
    }

    private static async Task ChainAsync(Task? inner, ICombatState? state)
    {
        try { if (inner != null) await inner; } catch { /* 原版自己报 */ }
        try { await BossRats.DriveAsync(state); }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：驱动双尾鼠异常（忽略）: " + e.Message); }
    }
}

/// <summary>
/// v0.2.1534：**双尾鼠一律由我们自己驱动**，不给原版敌方回合再打一次。
///
/// 为什么（用户 2026-12-21：「老鼠叛变后每回合意图都会执行 2 次」）：
///   转阵营后它们在 `Enemies` 里，原版敌方回合 `foreach (enemy in Enemies.ToList()) await enemy.TakeTurn()`
///   也会跑一遍；而我们自己在 `AfterAllPlayersReadyToEndTurn` 之后已经跑过一遍
///   （为了按「只打带天选芝士的玩家」精确选靶）⇒ 每回合**两次**，而且后来发现原版那句
///   `PerformMove()` 的目标是写死的全体玩家（`combatState.PlayerCreatures`）。
///   原来想靠 `SpawnedThisTurn = true` 让原版跳过它，实测仍会跑 ⇒ 直接在 `TakeTurn` 前缀里拦掉。
/// ⚠ 闸门用 `IsManagedRat`（只认我们自己召出来的那几只）：原版别的战斗里的双尾鼠照旧走原版。
/// ⚠ `Creature.TakeTurn` 只有一个重载（`TakeTurn()`，无参）。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.TakeTurn), new Type[0])]
public static class BossRatNoVanillaTurnPatch
{
    private static int _logs;

    [HarmonyPrefix]
    public static bool Prefix(Creature __instance, ref Task __result)
    {
        try
        {
            if (!BossRats.IsManagedRat(__instance)) return true;
            // ⚠⚠ 必须自己给 `__result`（`TakeTurn` 是 **async Task**）：
            //   前缀 return false 之后原方法（连着它的状态机）整个不跑 ⇒ 返回值保持 **null**
            //   ⇒ 调用方 `await enemy.TakeTurn()` 会抛 NullReferenceException
            //   ⇒ 实测（v0.2.1534 第一版）godot.log 直接写
            //     「Combat #1 turn loop died while its combat is in progress; the combat is stuck
            //       until the room is restarted: System.NullReferenceException at
            //       CombatManager.ExecuteEnemyTurn」⇒ **敌方回合整条挂掉、战斗卡住**。
            __result = Task.CompletedTask;
            if (_logs++ < 12)
                Logger.Log($"[CharBoss] 群起攻之：拦掉原版 TakeTurn（{__instance.Name}，Side={__instance.Side}）—— 双尾鼠只由我们的驱动出手一次");
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// v0.2.1535：**「呼唤同伴」的判定换成我们自己的**（`TwoTailedRat.CanSummon` 前缀）。
///
/// 实机症状（用户 2026-12-21）：「叛变后…不尝试召唤」。
/// 反编译原版 `CanSummon()` 的三条闸：
///   · `TurnsUntilSummonable > 0` ⇒ false；
///   · `CallForBackupCount >= 3` ⇒ false；
///   · **`string.IsNullOrEmpty(CombatState.Encounter?.GetNextSlot(CombatState))` ⇒ false**
///     —— 我们替换了每一幕的 Boss 遭遇，而 `CharBossEncounterBase` 没覆盖 `Slots`（空表）
///     ⇒ `GetNextSlot` 恒为空 ⇒ 权重恒为 0 ⇒ **永远掷不到召唤**（宠物侧、敌方侧都一样）。
///   顺带第 4 条还会遍历同侧队友取 `item.Monster.NextMove`，玩家侧那一半是真人玩家（`Monster == null`）⇒ NRE。
/// 现在判定走 `BossRats.CanSummonRat`，真正的召唤也由 `BossRats.SummonBackupAsync` 自己加
/// （`SlotName = null`，不需要 `EncounterSlots` 里的 Marker2D 节点）。
/// ⚠ `TwoTailedRat.CanSummon` 只有一个重载（无参、private）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat), "CanSummon")]
public static class BossRatCanSummonPatch
{
    private static int _logs;

    [HarmonyPrefix]
    public static bool Prefix(MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat __instance, ref bool __result)
    {
        try
        {
            var creature = __instance?.Creature;
            if (!BossRats.IsManagedRat(creature)) return true;      // 原版战斗里的双尾鼠 → 原版
            __result = BossRats.CanSummonRat(creature);
            if (_logs++ < 12)
                Logger.Log($"[CharBoss] 群起攻之：CanSummon（{creature?.Name}，Side={creature?.Side}）= {__result}" +
                           $"（已召唤次数={SafeBackupCount(__instance)}）");
            return false;
        }
        catch { return true; }
    }

    private static string SafeBackupCount(MegaCrit.Sts2.Core.Models.Monsters.TwoTailedRat r)
    {
        try { return r.CallForBackupCount.ToString(); } catch { return "?"; }
    }
}

/// <summary>
/// **纯诊断**（v0.2.1534）：转阵营的双尾鼠 `SCRATCH_MOVE` 跑完了、`Hook.ModifyDamage` 算出来也是 9，
/// 可玩家血量 54 → 54（一点没掉）。这里盯 `AttackCommand.Execute`：进去时把
/// 「每段伤害 / 段数 / 属性标志」打出来，出来时把**异常**（如果有）打出来
/// —— 原版很多地方是 fire-and-forget，异常只会变成「未观察的任务异常」，看不到栈。
/// ⚠ `AttackCommand.Execute` 只有一个重载（`Execute(PlayerChoiceContext?)`）；
///   字段全部反射读（`_damagePerHit` / `_hitCount` 都是 private，且跨版本签名会变）。
/// </summary>
// ⚠ v0.2.1541：**停用**（保留代码当参考）。用户 2026-12-21 22:26 黑球机战斗**打到一半游戏无响应/退出**，
//   日志最后一行就是它附近（`AttackCommand.Execute 进入 attacker=双尾鼠`）。
//   这些纯诊断探针（`new StackTrace(true)` + 每次攻击挂一个 ContinueWith + 日志）是这一轮新加的、
//   离现场最近的东西 ⇒ 先全部摘掉，把现场收窄回「游戏本身的逻辑」。
// [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), nameof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand.Execute))]
public static class BossRatAttackTracePatch
{
    private static int _logs;

    [HarmonyPrefix]
    public static void Prefix(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance)
    {
        try
        {
            var attacker = __instance?.Attacker;
            if (attacker == null || !BossRats.IsManagedRat(attacker)) return;
            if (_logs++ >= 12) return;
            var t = typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand);
            string perHit = "?", hits = "?", props = "?";
            try
            {
                perHit = (t.GetField("_damagePerHit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(__instance) ?? "?").ToString()!;
                hits = (t.GetField("_hitCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(__instance) ?? "?").ToString()!;
                props = (t.GetProperty("DamageProps")?.GetValue(__instance) ?? "?").ToString()!;
            }
            catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] 群起攻之·诊断：AttackCommand.Execute 进入 attacker={attacker.Name} " +
                       $"每段={perHit} 段数={hits} 属性={props}");
        }
        catch { /* 忽略 */ }
    }

    [HarmonyPostfix]
    public static void Postfix(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance, ref Task __result)
    {
        try
        {
            var task = __result;
            if (task == null) return;
            var attacker = __instance?.Attacker;
            if (attacker == null || !BossRats.IsManagedRat(attacker)) return;
            _ = task.ContinueWith(t =>
            {
                try
                {
                    if (_logs++ >= 12) return;
                    string state = t.IsFaulted ? "**异常** " + t.Exception?.InnerException?.GetType().Name + ": " + t.Exception?.InnerException?.Message
                                 : t.IsCanceled ? "被取消" : "正常完成";
                    Logger.Log($"[CharBoss] 群起攻之·诊断：AttackCommand.Execute 结束 attacker={attacker.Name} ⇒ {state}");
                }
                catch { /* 忽略 */ }
            });
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// **纯诊断**（v0.2.1534）：转阵营的双尾鼠攻击**打中了却 0 掉血**。
/// `AttackCommand.Execute` 正常完成、每段 9、属性 Move、`Hook.ModifyDamage` 也返回 9 ⇒
/// 只能是在 `Creature.LoseHpInternal` 这一层被吃掉。这里把「真人玩家的每次 LoseHpInternal」
/// （amount / dryRun / 实际掉血）打出来。
/// </summary>
// ⚠ v0.2.1541 停用（同 BossRatAttackTracePatch：这一轮的纯诊断探针，先摘掉）
// [HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
public static class BossRatPlayerHpLossTracePatch
{
    private static int _logs;

#if STS2_113
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, decimal amount, bool dryRun,
                               MegaCrit.Sts2.Core.Entities.Creatures.HpLossResult __result)
    {
        try
        {
            if (amount <= 0m) return;
            var p = __instance?.Player;
            if (p == null) return;
            if (_logs++ >= 20) return;
            Logger.Log($"[CharBoss] 群起攻之·诊断：玩家 LoseHpInternal amount={amount} dryRun={dryRun} " +
                       $"实际掉血={__result.hpLost} 致死={__result.killed} 格挡剩={__instance!.Block} " +
                       $"⇒ 调用后 CurrentHp={__instance.CurrentHp}");
        }
        catch { /* 忽略 */ }
    }
#else
    // ★ v0.2.1703：0.111 的签名是 `LoseHpInternal(decimal amount, ValueProp props)`，**没有** dryRun
    //   （本类在 v0.2.1541 已停用，这里只是别让它万一被重新打开时又挂不上）。
    [HarmonyPostfix]
    public static void Postfix(Creature __instance, decimal amount, DamageResult __result)
    {
        try
        {
            if (amount <= 0m) return;
            var p = __instance?.Player;
            if (p == null) return;
            if (_logs++ >= 20) return;
            Logger.Log($"[CharBoss] 群起攻之·诊断：玩家 LoseHpInternal amount={amount} " +
                       $"未格挡={__result?.UnblockedDamage} 属性={__result?.Props}");
        }
        catch { /* 忽略 */ }
    }
#endif
}

/// <summary>
/// **纯诊断**（v0.2.1534）：真人玩家的 `CurrentHp` 每次被写就打一行**调用栈**
/// —— 抓「谁把掉下去的血又写回去了」。
/// （实机：`LoseHpInternal(9, dryRun=False)` 明确 `hpLost=9`，但随后读到的 `CurrentHp` 还是 54。）
/// ⚠ `CurrentHp` 是 `private set` ⇒ 方法名 `set_CurrentHp`；只有一个。
/// </summary>
// ⚠ v0.2.1541 停用（同 BossRatAttackTracePatch）
// [HarmonyPatch(typeof(Creature), "set_CurrentHp")]
public static class BossRatPlayerHpWriteTracePatch
{
    private static int _logs;

    [HarmonyPrefix]
    public static void Prefix(Creature __instance, int value)
    {
        try
        {
            if (__instance?.Player == null) return;
            if (_logs++ >= 24) return;
            string stack;
            try
            {
                var st = new System.Diagnostics.StackTrace(true).ToString();
                stack = st.Length > 900 ? st.Substring(0, 900) : st;
            }
            catch { stack = "?"; }
            Logger.Log($"[CharBoss] 群起攻之·诊断：写玩家 CurrentHp = {value}（原 {__instance.CurrentHp}）" +
                       $"实例#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance)} " +
                       $"Player.Creature#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance.Player.Creature ?? __instance)}\n{stack}");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// **承伤优先级**：瓦皮 ＞ 双尾鼠 ＞ 奥斯提（用户 2026-12-21 原话）。
///
/// 原版链路（反编译 `Hook.ModifyUnblockedDamageTarget`）：把 current target 依次喂给每个
/// `ModifyUnblockedDamageTarget` 监听者，而 `DieForYouPower` 只在
/// 「`target == Owner.PetOwner?.Creature`」时把目标换成**它自己** ⇒ 谁先被轮到就谁顶。
/// ⇒ 我们在这里先自己算一遍：有双尾鼠可顶（且没有瓦皮）时直接返回双尾鼠，跳过原版那条链。
/// 没双尾鼠 / 有瓦皮 / 不是攻击伤害 ⇒ `return true`，原版链路一个字节都不动。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyUnblockedDamageTarget))]
public static class BossRatPackPriorityPatch
{
    private static int _dealerLogs;

    [HarmonyPrefix]
    public static bool Prefix(Creature originalTarget, ValueProp props, Creature? dealer, ref Creature __result)
    {
        try
        {
            // ★ v0.2.1539（用户 2026-12-21：「黑球机战斗中老鼠怎么打另一只老鼠」）：
            //   **出刀的是我们自己的双尾鼠时，绝不让「为你而死」把这一笔转给另一只鼠**。
            //   原版 `DieForYouPower.ModifyUnblockedDamageTarget` 只看「被打的是不是主人」，
            //   不看是谁出的刀 ⇒ 老鼠打到自己人这边时，就会被转到另一只鼠身上（友军互殴）。
            //   （更根本的选靶问题在 `BossRatAttackTargetsPatch` 里一并修了，这一条是兜底。）
            if (dealer != null && BossRats.IsManagedRat(dealer))
            {
                if (_dealerLogs++ < 8)
                    Logger.Log($"[CharBoss] 群起攻之：{dealer.Name} 出的这一刀**不做「为你而死」转移**" +
                               $"（原始目标 {originalTarget?.Name}）");
                __result = originalTarget;   // 谁挨打就是谁挨打：不换目标，也不让原版那条链再换
                return false;
            }
            var rat = BossRats.PickRatFor(originalTarget, props);
            if (rat == null) return true;
            __result = rat;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>
/// ★ v0.2.1539（用户 2026-12-21：「黑球机战斗中老鼠怎么打另一只老鼠」）：
/// **双尾鼠的「攻击牌」选靶改成我们自己给**。
///
/// 根因（反编译 `AttackCommand.GetPossibleTargets`）：
/// <code>
/// if (IsMultiTargeted) {
///     if (_sourceType == SourceType.Monster) return _combatState.PlayerCreatures;   // ← 双尾鼠走这条
///     return _combatState.GetOpponentsOf(Attacker);
/// }
/// </code>
/// 双尾鼠的 `ScratchMove` / `DiseaseBiteMove` 都是 `DamageCmd.Attack(n).FromMonster(this)` ⇒
/// `_sourceType = Monster`、`TargetingAllOpponents(combat)` ⇒ 取的是 **`PlayerCreatures`**
/// （＝真人玩家，**不分敌我**）。
/// 而双尾鼠在「替玩家作战」那一段是 **玩家侧**（`Side = Player`）⇒
///   · 它出刀 → 目标是**它的主人**（自己这边）；
///   · 主人身上有「为你而死」（`DieForYouPower.ModifyUnblockedDamageTarget` 只看「被打的是不是主人」
///     不看谁出的刀）⇒ 这笔伤害被转到**另一只双尾鼠**身上
///   ⇒ 实机就是用户看到的「**老鼠打另一只老鼠**」。
/// 现在：攻击者是我们的双尾鼠时，选靶直接用 `BossRats.TargetsFor`（
/// 玩家侧 ⇒ 敌方全体；已转阵营 ⇒ 只挑带天选芝士的玩家），与 `PerformRatMoveAsync` 里
/// 传给 `MoveState.PerformMove` 的那份列表**完全一致**。
/// ⚠ `AttackCommand.GetPossibleTargets` 上已经有另外两条我们的后缀（都只认 `CharBossMonster` 的刀），
///   互不冲突；这里是第三个（只认 `BossRats.IsManagedRat`）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), "GetPossibleTargets")]
public static class BossRatAttackTargetsPatch
{
    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance,
                               ref IReadOnlyList<Creature> __result)
    {
        try
        {
            Creature? attacker;
            try { attacker = __instance?.Attacker; } catch { return; }
            if (attacker == null || !BossRats.IsManagedRat(attacker)) return;

            var want = BossRats.TargetsFor(attacker, attacker.CombatState);
            if (want == null || want.Count == 0) return;

            int before = __result?.Count ?? 0;
            __result = want;
            if (_logs++ < 12)
                Logger.Log($"[CharBoss] 群起攻之：{attacker.Name}（Side={attacker.Side}）攻击选靶" +
                           $"由原版 PlayerCreatures（{before} 个）改成 " +
                           $"[{string.Join(",", want.Select(c => c?.Name))}]" +
                           (attacker.Side == CombatSide.Enemy ? "（已转阵营：只打带天选芝士的玩家）" : "（玩家侧：打敌方）"));
        }
        catch { /* 绝不影响战斗 */ }
    }
}

/// <summary>
/// v0.2.1534：**别让原版在黑球机一死就结算战斗**（兜底桥）。
///
/// 原版 `CombatManager.IsCombatEnding`：`Enemies` 里没有「活着的 primary 敌人」⇒ 返回 true
/// ⇒ 立刻结算、拆房间。黑球机死的那一刻，双尾鼠还是**玩家侧宠物**（不在 `Enemies` 里）
/// ⇒ v0.2.1533 实机就是「她倒下 → 同一秒 win/战斗结束 → 3 只双尾鼠被一只接一只摘掉 + 战斗卡住」。
///
/// 正常路径已经由 `BossRats.DetachToEnemySync`（**同步**翻名册）抢在判定之前修掉；
/// 这里再兜一道：`IsCombatEnding` 已经是 true、但「场上还有活着的双尾鼠 + 有玩家带天选芝士」
/// 时把它按回 false（只影响带「群起攻之」的这一场；其它战斗原样返回）。
/// ⚠ 已用 `ilspycli members` 数过：`CombatManager` 里叫 `IsCombatEnding` 的方法**只有一个**
///   （`private bool IsCombatEnding(CombatTurnState)`）⇒ 按名字挂不会撞 AmbiguousMatchException。
/// </summary>
[HarmonyPatch(typeof(CombatManager), "IsCombatEnding")]
public static class BossRatCombatEndBridgePatch
{
    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(ref bool __result)
    {
        try
        {
            bool before = __result;
            bool keep = false;
            if (__result)
            {
                keep = BossRats.ShouldKeepCombatAlive();
                if (keep) __result = false;
            }
            if (_logs++ < 12)
                Logger.Log($"[CharBoss] 群起攻之·诊断：IsCombatEnding → {before}" +
                           (before ? $"，ShouldKeepCombatAlive={keep} ⇒ 最终 {__result}" : "") +
                           $" ｜{BossRats.RosterDiag()}");
        }
        catch { /* 绝不打断原版判定 */ }
    }
}

/// <summary>
/// **纯诊断**（v0.2.1534）：`EndCombatInternal` 到底是被谁调起来的。
/// 实机日志：3 只双尾鼠已经同步翻进 `Enemies`（`死亡诊断` 里 `alive=True primary=True`），
/// 战斗**仍然**结束了 ⇒ 要么 `IsCombatEnding` 不是这条路的判定，要么有别的东西直接调了这个方法。
/// ⚠ 用 `TargetMethods()`（按反射枚举同名方法）而不是按名字猜：`EndCombatInternal` **有两个重载**。
/// </summary>
// ⚠ v0.2.1541 停用（同 BossRatAttackTracePatch）
// [HarmonyPatch]
public static class BossRatCombatEndTracePatch
{
    private static int _logs;

    internal static IEnumerable<MethodBase> TargetMethods()
    {
        var list = new List<MethodBase>();
        try
        {
            foreach (var m in typeof(CombatManager).GetMethods(
                         BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (m.Name == "EndCombatInternal") list.Add(m);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethods() != null;

    [HarmonyPrefix]
    public static void Prefix()
    {
        try
        {
            if (_logs++ >= 4) return;
            string stack;
            try
            {
                var st = new System.Diagnostics.StackTrace(true).ToString();
                stack = st.Length > 1400 ? st.Substring(0, 1400) : st;
            }
            catch { stack = "?"; }
            Logger.Log($"[CharBoss] 群起攻之·诊断：EndCombatInternal 被调用！｜{BossRats.RosterDiag()}\n{stack}");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// 双尾鼠的「**呼唤同伴**」也要变成**玩家的宠物**（用户：会召唤新的同伴，它们也会成为你的宠物）。
///
/// 反编译原版 `TwoTailedRat.CallForBackup`：`await CreatureCmd.Add&lt;TwoTailedRat&gt;(CombatState, nextSlot)`
/// —— 那是**加进敌方**的。这里在 `CreatureCmd.Add(Creature)` 的**后缀**里补一刀：
/// 黑球机在场 + 方案还没转阵营时，把刚加进来的双尾鼠**翻成玩家宠物**
/// （`PetOwner` / `_pets` / 侧别 / 名册 全部搬过去，并补「为你而死」）。
/// </summary>
[HarmonyPatch]
public static class BossRatSummonPatch
{
    internal static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.Add), new[] { typeof(Creature) });

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    public static void Postfix(Creature? creature, ref Task __result)
    {
        try
        {
            if (creature == null) return;
            if (creature.Monster is not TwoTailedRat) return;
            if (__result == null) return;
            if (!BossRats.NeedPetConversion(creature)) return;
            __result = WrapAsync(__result, creature);
        }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：同伴转宠物补丁异常（忽略）: " + e.Message); }
    }

    private static async Task WrapAsync(Task inner, Creature rat)
    {
        try { await inner; } catch { /* 原版自己报 */ }
        try { await BossRats.ConvertNewRatToPetAsync(rat); }
        catch (Exception e) { Logger.Log("[CharBoss] 群起攻之：把新同伴翻成宠物失败: " + e.Message); }
    }
}
