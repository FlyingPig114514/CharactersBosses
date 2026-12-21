using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 与「**随机数预测**」（RandomForeseer，工坊 id <c>3747531952</c>，程序集 <c>RandomForeseer</c>，
/// 作者 hotwords123，依赖 STS2-RitsuLib）的**回合结束伤害预览**兼容。
///
/// 用户 2026-12-14：「兼容一下**随机数预测**的伤害预览（之前只兼容了薄荷尖塔的）」。
///
/// ═══════════════════════════════════════════════════════════════════════
/// ## 它怎么算「结束回合后会受到多少伤害」（反编译 0.19.0 的 `lib/0.19.0/RandomForeseer.dll`）
///
///   1. `RandomForeseer.InCombat.EndTurnPrediction.Predict(CombatState)` 开一个**战斗镜像模拟**
///      （`CombatPredictionSession` → `CombatPredictionSimulator`），先 `SimulateEndPlayerTurn()`，
///      再 `SimulateEnemyTurn(localPlayer)`；
///   2. `SimulateEnemyTurn` 里对每只敌人调 `SimulateMonsterMove(monster)`，而它**只做一件事**：
///      <code>
///      foreach (var intent in monster.NextMove.Intents.OfType&lt;AttackIntent&gt;())
///          DamageCmd.Attack(intent.DamageCalc.Invoke()).WithHitCount(intent.Repeats).FromMonster(monster).Simulate(this);
///      </code>
///      ⇒ 跟我们 Boss 相关的数字**全部来自 `NextMove.Intents`**（我们由
///      `CharBossMonster.PublishVanillaIntents` 每回合写进去的那一排），多段按 `Repeats` 展开；
///   3. `CombatPredictionProjector.Project` / `ProjectTurnEndDamage` 把模拟历史投影成
///      `DamageProjection` → `DamagePrediction`（`ByTarget`：目标 → `TargetDamagePrediction`）
///      → 每个 `DamagePredictionEntry` 在 UI 里就是**一行**
///      （`EndTurnPredictionCreatureHoverTips.FormatDamageLine`：`Source` = 出伤害的那一方，
///      `Damage` = 这一笔伤害），标题里的合计 = `TargetDamagePrediction.TotalDamage`（= 各行之和）。
///
/// ## 所以我们缺的到底是什么
///   · **意图里的伤害它自己会算**（`DamageCalc × Repeats`，再走它镜像出来的易伤/虚弱/力量管道）
///     ⇒ 用户截图里「静默猎手：22 点伤害 … 9 点伤害，合计 31」**是对的**（31 = 22 + 9）；
///   · 缺的是和薄荷尖塔**完全同一类**的「**无来源伤害**」——它既不在 `NextMove.Intents` 里、
///     也不在那条模拟路径上：冰雹风暴 / 炸弹 / 充能球被动 / 药水 / 抱抱先生 / 水银沙漏 /
///     黑洞下回合那一笔 / 欧米伽，以及**玩家身上的中毒**与恐惧模式故障机器人的「支配」。
///     （这几笔的口径与算法**逐条复用** `MintySpireDamagePreviewCompat` 那一套，见下面的调用点 ——
///      **不另写一套公式**，保证「薄荷尖塔的 ←N」「随机数预测的合计」「我们手牌栏的意图」三个数字永远不打架。）
///
/// ## 做法（只加算术，不动任何游戏状态）
///   反射给 `CombatPredictionProjector` 的两个投影方法挂**后置补丁**：
///     · `Project(CombatPredictionHistory, PredictionTraceFrame, Player)`（结束回合提示那条）
///     · `ProjectTurnEndDamage(CombatPredictionHistory, int)`（血条 / 伤害浮层那条）
///   补丁在**目标为真人玩家**的 `TargetDamagePrediction.Entries` 末尾**追加一条**
///   `DamagePredictionEntry`（`Type = Damage`、`Source` = 我们那只 `CharBossMonster`）⇒
///   行数 +1（写明是谁打的）、合计跟着变大，而对不上的时候一个字都不加。
///
/// ## 安全性 / 兜底
///   · **懒探测**：类型与成员全部按名字反射（不引用它的程序集）；未安装 / 改版 ⇒ 找一次就安静退出，
///     之后每次 `TryInstall` 都在「程序集数量没变」时立刻早退，零开销；
///   · 只在我们自己的 <see cref="CharacterBosses.Monsters.CharBossMonster"/> 在场时才可能加到数
///     （那几个辅助函数自带这条闸门）⇒ 原版战斗、别的模组怪物一个字节都不动；
///   · 追加的条目是 `UnblockedDamage = Damage`（这几笔本来就都是无来源 / 无视格挡的，
///     与薄荷尖塔那边「只加总数」的口径一致）；
///   · 全部包在 try/catch 里，任何异常只写日志。
///
/// ## 装在哪
///   · `BuildInfo.LogOnce()`（程序集都到位后一次性尝试）+ `BossFrameTick` 的 4Hz 慢车道重试
///     （它可能比我们**晚**加载；`TryInstall` 幂等且带「程序集数量没变就直接返回」的短路）。
/// </summary>
internal static class RandomForeseerDamagePreviewCompat
{
    /// <summary>它那个「把模拟历史投影成伤害预览」的类（全名，反射用）。</summary>
    private const string ProjectorTypeName = "RandomForeseer.InCombat.Projection.CombatPredictionProjector";

    /// <summary>程序集名（只在日志里用；找不到类型时也靠它说清「装没装」）。</summary>
    private const string AssemblyName = "RandomForeseer";

    private static bool _installed;

    /// <summary>重试计数（只在前 3 次失败时记日志，避免刷屏）。</summary>
    private static int _attempts;

    /// <summary>上次扫描时「已加载程序集」的数量 —— 数量没变就说明不可能冒出新类型，直接返回。</summary>
    private static int _lastScannedAsmCount = -1;

    private static int _scanMisses;

    /// <summary>「我们补了多少」这条日志最多打几次。</summary>
    private static int _loggedAdds;

    /// <summary>`AssemblyLoad` 事件是否已经订上。</summary>
    private static bool _hookedAssemblyLoad;

    /// <summary>补丁是否已挂上（诊断用）。</summary>
    internal static bool Installed => _installed;

    /// <summary>装一次就够；没装成会一直重试（对方可能比我们晚加载）。</summary>
    internal static void TryInstall()
    {
        if (_installed) return;

        // ★ v0.2.1246（实机日志：`随机数预测（RandomForeseer）暂时没找到 ⇒ 稍后重试` 之后就再没有下文）：
        //   `BossFrameTick` 的 4Hz 慢车道**只在战斗里走**，而本模组启动（`BuildInfo.LogOnce`）那一刻
        //   随机数预测的**载荷程序集**（`lib/<版本>/RandomForeseer.dll`，由它自己的
        //   `WorkshopLoader.Bootstrap` 后加载）还没进 AppDomain ⇒ 只靠那条慢车道要等到进战斗才补上。
        //   这里直接订 `AppDomain.AssemblyLoad`：**只要新程序集进来就立刻再看一眼**（幂等、O(1) 快路径）。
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
                    Logger.Log($"[CharBoss] 随机数预测（{AssemblyName}）仍未加载 ⇒ 兼容继续等它出现" +
                               "（有新的程序集加载时会再找）");
                }
                return;
            }
            _lastScannedAsmCount = asmCount;
            _scanMisses = 0;

            var projector = FindType(ProjectorTypeName);
            if (projector == null)
            {
                if (_attempts <= 3)
                {
                    Logger.Log($"[CharBoss] 随机数预测（{AssemblyName}）暂时没找到 ⇒ 稍后重试「伤害预览」兼容" +
                               $"（已加载程序集 {asmCount} 个，其中名字含 Foreseer 的：{ForeseerAssemblyNames()}）");
                }
                return;
            }

            // 两个方法的签名都按**名字 + 参数个数**定位（不写死参数类型，免得它小改一下就整块挂不上；
            // 同时避免 `GetMethod(name)` 在多重重载时抛 AmbiguousMatchException —— 那条坑我们踩过）。
            var turnEnd = FindStaticMethod(projector, "ProjectTurnEndDamage");
            var project = FindStaticMethod(projector, "Project");

            var turnEndPostfix = new HarmonyMethod(typeof(RandomForeseerDamagePreviewCompat)
                .GetMethod(nameof(OnProjectedTurnEnd), BindingFlags.Static | BindingFlags.NonPublic)!);
            var projectPostfix = new HarmonyMethod(typeof(RandomForeseerDamagePreviewCompat)
                .GetMethod(nameof(OnProjectedWhole), BindingFlags.Static | BindingFlags.NonPublic)!);

            int patched = 0;
            var patchedNames = new List<string>();
            foreach (var (method, label, postfix) in new[]
                     {
                         (turnEnd, "ProjectTurnEndDamage", turnEndPostfix),
                         (project, "Project", projectPostfix),
                     })
            {
                if (method == null) continue;
                try
                {
                    // harmony id 带上方法名 ⇒ 两个补丁互不覆盖，也方便在日志里分辨
                    new Harmony($"CharacterBosses.randomforeseer.damagepreview.{label}")
                        .Patch(method, postfix: postfix);
                    patched++;
                    patchedNames.Add(label);
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 随机数预测兼容：挂 {label} 失败（忽略）: {e.Message}");
                }
            }

            if (patched == 0)
            {
                Logger.Log($"[CharBoss] 随机数预测兼容：找到了 {ProjectorTypeName} 但没挂上任何投影方法" +
                           "（版本不符）⇒ 跳过（不影响对方功能）");
                return;
            }

            _installed = true;
            Logger.Log($"[CharBoss] 随机数预测兼容：已挂载（{AssemblyName} 0.19.x 的 combat damage projection：" +
                       $"{string.Join(" + ", patchedNames)}）—— 把本模组 Boss 的**无来源伤害**" +
                       "（冰雹风暴 / 炸弹 / 充能球被动 / 药水 / 抱抱先生 / 水银沙漏 / 黑洞 / 欧米伽 / 中毒 / 支配）" +
                       "追加成她那一行预览里的一条；只加数字，不改任何游戏逻辑");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 随机数预测兼容挂载失败（忽略，不影响任何一方）: " + e.Message);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 「新程序集进来就再看一眼」
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 任何新程序集载入时立刻检查它是不是随机数预测的载荷（它的 `Bootstrap` 会把
    /// `lib/&lt;版本&gt;/RandomForeseer.dll` 在初始化后加载，比我们晚）。
    ///
    /// 便宜的做法：先用全名 `GetType`（O(1)）；只有**程序集名里带 Foreseer / Random** 时才做
    /// `GetTypes()` 兜底扫描（防止它改了命名空间）。这样启动期几十个程序集载入时几乎零开销。
    /// </summary>
    private static void OnAssemblyLoaded(object? sender, AssemblyLoadEventArgs e)
    {
        if (_installed) return;
        try
        {
            var asm = e.LoadedAssembly;
            if (asm == null) return;
            if (asm.GetType(ProjectorTypeName, throwOnError: false) == null)
            {
                string name;
                try { name = asm.GetName().Name ?? string.Empty; } catch { name = string.Empty; }
                bool likely = name.IndexOf("Foreseer", StringComparison.OrdinalIgnoreCase) >= 0
                              || name.IndexOf("Random", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!likely) return;
                bool found = false;
                try
                {
                    foreach (var candidate in asm.GetTypes())
                    {
                        if (candidate != null && candidate.Name == "CombatPredictionProjector") { found = true; break; }
                    }
                }
                catch { /* 类型加载不全就看下次 */ }
                if (!found) return;
            }

            // 命中了 ⇒ 把「程序集数量没变就早退」那条短路复位，重新走一遍完整安装
            _lastScannedAsmCount = -1;
            TryInstall();
        }
        catch { /* 绝不影响加载流程 */ }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 反射查找
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>诊断用：已加载程序集里名字带 <c>Foreseer</c> 的那些（一行日志说清「它到底进没进 AppDomain」）。</summary>
    private static string ForeseerAssemblyNames()
    {
        try
        {
            var names = new List<string>();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var n = asm.GetName().Name ?? string.Empty;
                    if (n.IndexOf("Foreseer", StringComparison.OrdinalIgnoreCase) >= 0) names.Add(n);
                }
                catch { /* 忽略 */ }
            }
            return names.Count == 0 ? "一个都没有" : string.Join(",", names);
        }
        catch { return "?"; }
    }

    /// <summary>在所有已加载的程序集里找这个类型（含「按简单类名兜底」——它改过命名空间也能认出来）。</summary>
    private static Type? FindType(string fullName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = asm.GetType(fullName, throwOnError: false);
                    if (type != null) return type;

                    const string shortName = "CombatPredictionProjector";
                    foreach (var candidate in asm.GetTypes())
                    {
                        try
                        {
                            if (candidate != null && candidate.Name == shortName) return candidate;
                        }
                        catch { /* 忽略 */ }
                    }
                }
                catch { /* 忽略这一个程序集 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>按名字找一个静态方法（重载时取参数最少的那个 —— 这两个方法在本版本里都只有一个重载）。</summary>
    private static MethodInfo? FindStaticMethod(Type type, string name)
    {
        try
        {
            return type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == name && !m.IsGenericMethodDefinition)
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 后置补丁
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// `ProjectTurnEndDamage(history, startIndex)` 的后置补丁 —— 这条**一定**是「结束回合后会挨多少」
    /// （`EndTurnPrediction.ContinueAfterAction` 用它刷新血条/伤害浮层）。
    ///
    /// ⚠ **方法名不能叫 `Postfix` / `Prefix` / `Transpiler`**：`ModEntry.Initialize` 会
    /// `foreach (type in 全部类型) harmony.CreateClassProcessor(type).Patch()`，而 Harmony 会把
    /// 「名字以 Prefix/Postfix 开头的方法」当成补丁方法去解析、又因为没有 `[HarmonyPatch]` 目标而抛
    /// `HarmonyException: Patching exception in method null` ⇒ 日志里会多出一条
    /// 「补丁类 RandomForeseerDamagePreviewCompat 挂载失败（已跳过）」（薄荷尖塔那个兼容就是这么被
    /// 误报的）。叫 `OnProjected*` 就不会被 Harmony 认成补丁方法，日志干净。
    /// </summary>
    private static void OnProjectedTurnEnd(object? __result)
    {
        try
        {
            if (__result == null) return;
            ApplyTo(__result);
        }
        catch { /* 忽略：出问题就维持它原来的数字 */ }
    }

    /// <summary>
    /// `Project(history, rootFrame, playerFilter)` 的后置补丁 —— 这个方法**两种用途共用**：
    ///   · `EndTurnPrediction.Predict` 传 **`rootFrame = null`** ⇒ 这就是「结束回合后」的整场投影
    ///     （截图里那个「结束回合后，观者会受到 N 点伤害」浮层就是它，用户要补的就是这一条）；
    ///   · 卡牌/药水的**行动预测**会传一个非 null 的 `rootFrame` ⇒ 那条只描述「这一张牌打下去会怎样」，
    ///     而我们的「无来源伤害 / 中毒 / 支配」发生在回合结束时，**不是这张牌造成的** ——
    ///     更要紧的是对方的 `DamagePredictionHealthBarForecast.Set(action, turnEnd)` 会把
    ///     `action` 与 `turnEnd` 两个投影的伤害**加起来**画在血条上 ⇒ 若两条都补一次，
    ///     血条上的数字就会**翻倍**。
    ///   ⇒ 所以这里只在 `__1 == null`（= 结束回合那条）时才动手。
    /// </summary>
    private static void OnProjectedWhole(object? __result, object? __1)
    {
        try
        {
            if (__result == null) return;
            if (__1 != null) return;      // 行动预测（rootFrame 非 null）⇒ 不补，避免血条双算
            ApplyTo(__result);
        }
        catch { /* 忽略：出问题就维持它原来的数字 */ }
    }

    private static void ApplyTo(object projection)
    {
        var prediction = FindDamagePrediction(projection);
        if (prediction == null) return;

        var byTargetObj = GetProp(prediction, "ByTarget");
        if (byTargetObj is not IDictionary byTarget) return;

        // 我们要追加的「条目类型」与「目标聚合类型」都从它自己的程序集里按名字拿（不硬引用）。
        var asm = prediction.GetType().Assembly;
        var entryType = asm.GetType("RandomForeseer.InCombat.Projection.DamagePredictionEntry", throwOnError: false);
        var targetType = asm.GetType("RandomForeseer.InCombat.Projection.TargetDamagePrediction", throwOnError: false);
        if (entryType == null || targetType == null) return;

        // 先收集（不能在遍历 IDictionary 的同时改它），再统一写回。
        var pending = new List<(object Key, object? Agg, int Extra, Creature Target)>();
        foreach (DictionaryEntry kv in byTarget)
        {
            if (kv.Key is not Creature creature) continue;
            if (!IsRealPlayer(creature)) continue;
            int extra = OurExtraDamage(creature, kv.Value);
            if (extra <= 0) continue;
            pending.Add((kv.Key, kv.Value, extra, creature));
        }

        // 目标是我们、但它这一帧**一条伤害都没模拟出来**（`ByTarget` 里没有这个 key）时也要能显示：
        // 用本机玩家补一个 key（拿不到战斗状态就跳过 —— 那种情况连 extras 都算不出来）。
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            var me = combat == null ? null : MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature;
            if (me != null && IsRealPlayer(me) && !byTarget.Contains(me) &&
                !pending.Any(p => ReferenceEquals(p.Target, me)))
            {
                int extra = OurExtraDamage(me, null);
                if (extra > 0) pending.Add((me, null, extra, me));
            }
        }
        catch { /* 忽略 */ }

        if (pending.Count == 0) return;

        var source = OurBossModel();
        // 模板条目（拿 `TurnSide` / `TurnPhase` 的枚举值用；拿不到就留默认值，行还是会显示）。
        object? template = TemplateEntry(byTarget);

        foreach (var (key, agg, extra, target) in pending)
        {
            try
            {
                var entry = Activator.CreateInstance(entryType);
                if (entry == null) continue;
                SetEnum(entry, "Type", "Damage");
                SetProp(entry, "Damage", (decimal)extra);
                SetProp(entry, "UnblockedDamage", (decimal)extra);
                if (template != null)
                {
                    CopyEnums(template, entry, "TurnSide", "TurnPhase");
                }
                if (source != null) SetProp(entry, "Source", source);

                if (agg != null && AppendToEntries(agg, entry)) { LogAdd(extra); continue; }
                if (agg != null && RebuildAggregate(byTarget, key, agg, targetType, entry, extra)) continue;
                if (agg == null && CreateAggregate(byTarget, key, targetType, entryType, entry)) continue;
            }
            catch (Exception e)
            {
                if (_loggedAdds++ < 3)
                {
                    Logger.Log($"[CharBoss] 随机数预测兼容：给 {SafeName(target)} 追加预览失败（忽略）: {e.Message}");
                }
            }
        }
    }

    /// <summary>
    /// 我们额外要补的那几笔 —— **逐条复用**薄荷尖塔兼容那套（同一条路径、同一套公式，
    /// 所以两个模组的数字永远一致）。只对真人玩家、且场上真有我们自己的 Boss 时才可能 &gt; 0。
    ///
    /// ⚠ **去重（重要）**：随机数预测**自己会模拟中毒**（反编译证据：
    /// `DamagePredictionHealthBarForecast.AddPrediction` 里专门认
    /// `Source is PoisonPower &amp;&amp; TurnSide == 目标侧 &amp;&amp; TurnPhase == TurnStart` 的条目，
    /// 并把它折进 `Forecast.PoisonDamage`；`EndTurnPoisonForecastPatch` 再拿这个数接管原版毒伤预览）
    /// ⇒ 它的投影里**已经有毒伤那一条**，我们再加就是双份。
    /// 所以中毒这一项只有在「它的投影里找不到任何来自 `PoisonPower` 的条目」时才补
    /// （`<paramref name="aggregate"/>` 为 null = 它这一帧没有任何条目，那就照补）。
    /// ★ v0.2.1530：这两个分支现在都认**触媒**（`Accelerant`）——
    ///   · 我们自己补的那条走 `MintySpireDamagePreviewCompat.PoisonIncomingDamage`，已经按
    ///     `min(层数, 1 + Σ 对手触媒层数)` 把每一跳都加起来；
    ///   · 它自己投影里那份（`HasPoisonEntry == true` 时我们不插手）也认触媒 ——
    ///     反编译 `RandomForeseer.InCombat.Mirrors.Shared.PoisonPowerMirrors.Trigger`：
    ///     `num2 = min(层数, 1 + Σ 存活对手的 AccelerantPower)`，循环 `num2` 次、每次打「当前层数」再 −1。
    ///   ⇒ 用户 2026-12-21 报的「开触媒后预测不正确」是我们那条补的数字只算了 1 跳，已修。
    /// 其余几笔（冰雹 / 炸弹 / 球被动 / 药水 / 抱抱先生 / 水银沙漏 / 黑洞 / 欧米伽 / 支配）都是
    /// **我们自己的模型和脚本路径**，它那条「只跑 `NextMove.Intents` 里的 AttackIntent」的模拟
    /// 一条都碰不到，所以照补。
    /// </summary>
    private static int OurExtraDamage(Creature? player, object? aggregate)
    {
        if (player == null || !player.IsAlive) return 0;
        try
        {
            int sourceless = MintySpireDamagePreviewCompat.PendingSourcelessDamage(player);
            int dominion = MintySpireDamagePreviewCompat.DreadDominionDamage(player);
            int poison = HasPoisonEntry(aggregate) ? 0 : MintySpireDamagePreviewCompat.PoisonIncomingDamage(player);

            if (HasPoisonEntry(aggregate) && _poisonDedupLogs++ < 3)
            {
                Logger.Log("[CharBoss] 随机数预测兼容：它的投影里已经模拟出毒伤那一条 ⇒ 我们不再重复补中毒");
            }

            // 与薄荷尖塔那边同一条口径：方外人「旁观」免疫来自我们 Boss 的干涉 ⇒ 那两笔按 0 显示，
            // 中毒照算（它走 dealer = null 的伤害，挡不住）。
            if ((sourceless > 0 || dominion > 0) && OutsiderCompat.IsBystander(player))
            {
                sourceless = 0;
                dominion = 0;
            }
            return Math.Max(0, sourceless) + Math.Max(0, poison) + Math.Max(0, dominion);
        }
        catch { return 0; }
    }

    /// <summary>「中毒重复」这条日志最多打几次。</summary>
    private static int _poisonDedupLogs;

    /// <summary>它的投影里，这位目标身上是不是**已经**有一条来自 <c>PoisonPower</c> 的伤害条目。</summary>
    private static bool HasPoisonEntry(object? aggregate)
    {
        try
        {
            if (aggregate == null) return false;
            if (GetProp(aggregate, "Entries") is not IEnumerable entries) return false;
            foreach (var e in entries)
            {
                if (e == null) continue;
                if (GetProp(e, "Source") is MegaCrit.Sts2.Core.Models.Powers.PoisonPower) return true;
            }
        }
        catch { /* 忽略：拿不到就按「没有」处理（宁可照补，也不让玩家少看一笔） */ }
        return false;
    }

    private static bool IsRealPlayer(Creature? creature)
    {
        try { return creature != null && creature.IsAlive && creature.Monster == null && creature.Player != null; }
        catch { return false; }
    }

    /// <summary>我们场上那只 Boss 的模型（给 `DamagePredictionEntry.Source` 用 ⇒ 那一行会写她的名字）。</summary>
    private static AbstractModel? OurBossModel()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return null;
            foreach (var enemy in combat.Enemies)
            {
                if (enemy == null || !enemy.IsAlive) continue;
                if (enemy.Monster is CharacterBosses.Monsters.CharBossMonster) return enemy.Monster;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static object? TemplateEntry(IDictionary byTarget)
    {
        try
        {
            foreach (DictionaryEntry kv in byTarget)
            {
                if (kv.Value == null) continue;
                if (GetProp(kv.Value, "Entries") is not IEnumerable entries) continue;
                foreach (var e in entries)
                    if (e != null) return e;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 结构操作（全部走反射 + 接口转换）
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 顺着 `DamageProjection` / `CombatPredictionProjection` 摸到 `DamagePrediction`。
    /// 两个类型的取法不同（前者是属性、后者是 `GetDamageProjection()` 方法），都试一遍。
    /// </summary>
    private static object? FindDamagePrediction(object projection)
    {
        try
        {
            var direct = GetProp(projection, "DamagePrediction");
            if (direct != null) return direct;

            var type = projection.GetType();
            var getter = type.GetMethod("GetDamageProjection",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (getter != null && getter.GetParameters().Length == 0)
            {
                var damageProjection = getter.Invoke(projection, null);
                if (damageProjection != null) return GetProp(damageProjection, "DamagePrediction") ?? damageProjection;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>把条目追加进 `TargetDamagePrediction.Entries`（它背后是 `List&lt;DamagePredictionEntry&gt;`）。</summary>
    private static bool AppendToEntries(object aggregate, object entry)
    {
        try
        {
            if (GetProp(aggregate, "Entries") is IList list)
            {
                list.Add(entry);
                return true;
            }
        }
        catch { /* 落到重建那条路 */ }
        return false;
    }

    /// <summary>
    /// `Entries` 不是可变列表（版本换了数据结构）时的兜底：新建一份列表 + 新建一个
    /// `TargetDamagePrediction(...)`，再写回 `ByTarget`。
    /// </summary>
    private static bool RebuildAggregate(IDictionary byTarget, object key, object oldAgg,
                                         Type targetType, object entry, int extra)
    {
        try
        {
            if (GetProp(oldAgg, "Entries") is not IEnumerable old) return false;
            var listType = typeof(List<>).MakeGenericType(entry.GetType());
            if (Activator.CreateInstance(listType) is not IList fresh) return false;
            foreach (var e in old) if (e != null) fresh.Add(e);
            fresh.Add(entry);

            bool wasKilled = false;
            try { wasKilled = GetProp(oldAgg, "WasTargetKilled") is bool b && b; } catch { }
            int? doom = null;
            try { doom = GetProp(oldAgg, "DoomAmount") as int?; } catch { }

            var rebuilt = Activator.CreateInstance(targetType, fresh, wasKilled, doom);
            if (rebuilt == null) return false;
            byTarget[key] = rebuilt;
            LogAdd(extra);
            return true;
        }
        catch { return false; }
    }

    /// <summary>`ByTarget` 里根本没有这个目标时，直接造一条聚合（`Entries` 只有我们这一笔）。</summary>
    private static bool CreateAggregate(IDictionary byTarget, object key, Type targetType,
                                        Type entryType, object entry)
    {
        try
        {
            var listType = typeof(List<>).MakeGenericType(entryType);
            if (Activator.CreateInstance(listType) is not IList fresh) return false;
            fresh.Add(entry);
            object? agg = null;
            try { agg = Activator.CreateInstance(targetType, fresh, false, (int?)null); } catch { agg = null; }
            if (agg == null) return false;
            byTarget[key] = agg;
            return true;
        }
        catch { return false; }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // 小工具
    // ═══════════════════════════════════════════════════════════════════════

    private static object? GetProp(object target, string name)
    {
        try
        {
            var p = target.GetType().GetProperty(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p == null || p.GetIndexParameters().Length > 0) return null;
            return p.GetValue(target);
        }
        catch { return null; }
    }

    private static void SetProp(object target, string name, object? value)
    {
        try
        {
            var p = target.GetType().GetProperty(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p == null || !p.CanWrite || p.GetIndexParameters().Length > 0) return;
            p.SetValue(target, value);
        }
        catch { /* 忽略：少设一个字段不影响总数 */ }
    }

    /// <summary>把枚举属性设成给定的名字（名字对不上就留默认值）。</summary>
    private static void SetEnum(object target, string name, string enumName)
    {
        try
        {
            var p = target.GetType().GetProperty(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p == null || !p.CanWrite) return;
            var t = p.PropertyType;
            if (!t.IsEnum) return;
            if (Enum.GetNames(t).Contains(enumName))
            {
                p.SetValue(target, Enum.Parse(t, enumName));
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>把模板条目上的枚举字段原样抄给新条目（`TurnSide` / `TurnPhase` 决定它排在哪个时序段）。</summary>
    private static void CopyEnums(object from, object to, params string[] names)
    {
        foreach (var name in names)
        {
            try
            {
                var v = GetProp(from, name);
                if (v == null) continue;
                SetProp(to, name, v);
            }
            catch { /* 忽略 */ }
        }
    }

    private static string SafeName(Creature? creature)
    {
        try { return creature?.Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 「我们补了多少」—— 只在前几次打一行，方便玩家/作者分辨「没装上」和「装上了但算 0」。
    /// </summary>
    private static void LogAdd(int extra)
    {
        if (_loggedAdds++ >= 3) return;
        try
        {
            Logger.Log($"[CharBoss] 随机数预测：给「结束回合后受到的伤害」追加 {extra} 点" +
                       "（无来源伤害 + 中毒 + 支配；与薄荷尖塔那边同一套算法）");
        }
        catch { /* 忽略 */ }
    }
}
