using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **兼容「意图状态机」（Intent Graph 2 / `intentgraph2`）** —— 让它的状态机视图能正常显示本模组 Boss 的意图。
/// 规格与调研见 `docs\plans\intentgraph-compat.md`（用户 2026-12-18 口述的 4 条规则全在 §1）。
///
/// 为什么以前显示不出来：Intent Graph 的图是**读怪物的招式状态机**（`MonsterModel.MoveStateMachine` →
/// 每个 `MoveState` 的 `Move.Intents`）画出来的，而我们的 <see cref="CharBossMonster"/> 只有两个状态
/// （`BossThinkState` + 一个空的 `PlayState`）⇒ 它只画出一个空壳。
///
/// 做法：反射在 `IntentGraph2.Utils.GraphGenerator.IntentGraphGenerator` 的两个入口上挂**后置**，
/// 对 `CharBossMonster` 直接返回我们自己搭的 `Graph`（**每回合一个节点** + 该回合的图标 + 箭头 + 回合标签）。
/// 没装 Intent Graph 时 `TryInstall` 打一行日志就退出（同 `MintySpireDamagePreviewCompat` 的套路）。
///
/// 用户规则（R1–R11）的落点：
/// <list type="bullet">
///   <item><b>R1</b> 每回合 = 1 个节点（`Move`）；</item>
///   <item><b>R2</b> 攻势以外的同类意图一回合只留**一个**；</item>
///   <item><b>R3/R4</b> 「塞状态牌」（`StatusCard`）**累加张数**、并与「施加负面」（`Debuff`）**分开**；</item>
///   <item><b>R5</b> 攻势**每张攻击牌一个**；</item>
///   <item><b>R6</b> 多段无来源伤害**按种类合并**（群蛇形态 / 黑洞…），单段的（炸弹）各自一个；</item>
///   <item><b>R7</b> 充能球**按球种**分：同种球的**激发**与**被动**各自合并成一个，不同种独立；</item>
///   <item><b>R8/R9</b> 新增「给牌」意图（图标借 `StatusCard`，文案另配）—— 本片先不改文案（见 §4 片 2）；</item>
///   <item><b>R11</b> 华丽猎（`SILENT_GRAND_FINALE`）与姆忍（`NINJA_MU`）**不接管**。</item>
/// </list>
/// </summary>
internal static partial class IntentGraphCompat
{
    private const string GeneratorTypeName = "IntentGraph2.Utils.GraphGenerator.IntentGraphGenerator";

    /// <summary>R11：这两套设计不兼容（保持它自己画的样子）。</summary>
    private static readonly HashSet<string> SkipDefKeys = new(StringComparer.Ordinal)
    {
        "SILENT_GRAND_FINALE",
        "NINJA_MU",
    };

    private static bool _installed;
    private static bool _loggedNoMod;

    /// <summary>
    /// ★ v0.2.1547：**「意图状态机」模组（`intentgraph2`）在不在**。
    /// 设置界面的悬停预览（<see cref="CharacterBosses.Config.BossHoverPreview"/>）靠它决定要不要建图。
    /// </summary>
    /// <summary>
    /// ★ v0.2.1547：**「意图状态机」模组（`intentgraph2`）在不在**。
    /// 设置界面的悬停预览**不依赖**它（自己画），但日志里用来区分问题出在哪一边。
    /// </summary>
    internal static bool ModAvailable { get; private set; }

    /// <summary>
    /// ★ v0.2.1547：**建图时没有战斗生物也照算**（设置界面的悬停预览：用户 2026-12-22
    /// 「你不能搞成和游戏内看到的那个是一样的吗（当然要保证不装意图状态机也能正常显示）」）。
    ///
    /// 预览用的是一只「不在战斗里的 Boss」⇒ `boss.Creature` / 玩家生物都取不到。
    /// `SafeIntents` 原来在 `target == null || owner == null` 时直接返回空表（战斗里确实取不到就是没意图），
    /// 那条闸门会把预览变成**一张一个图标都没有的空图**（v0.2.1547 第一版实测：`T1=[] T2=[] …`、`图标=0`）。
    /// 打开这个开关后：照旧调 `BossIntentBuilder.IntentsFor(card, null, …)`，
    /// 数值走「卡面兜底」（`Aggregate` 里 `dmg <= 0 → ReadVar(card,"Damage")` 那一条本来就在）。
    /// ⚠ 只在预览建图的那一下同步置位、`finally` 复位。
    /// </summary>
    internal static bool PreviewNoCreature;

    /// <summary>
    /// ★★ v0.2.1552：**设置界面悬停预览时那只「不在战斗里的 Boss」**。
    /// 有些意图的判定要看 Boss 身上有什么（例：欧米伽观的点穴 / 欧米伽都只在她有「斋戒」时才画，
    /// 而 `IntentsForCore` 只能从 `card.Owner?.Creature?.Monster` 拿到 Boss —— 预览里这两样都没有）。
    /// 预览建图期间把它挂上，`BossIntentBuilder` 那边就能照样判。
    /// </summary>
    internal static CharBossMonster? PreviewBossRef;

    /// <summary>★ v0.2.1547：预览里「这一回合**之前**她已经打完了几张牌**。</summary>
    internal static int PreviewPlaysBeforeTurn;

    private static int _previewNoDmgLogs;
    private static int _sandWallLogs;

    /// <summary>
    /// ★ v0.2.1547：**设置界面悬停预览建图**（用户 2026-12-22：「改成这个 boss 的意图状态机 + 特殊效果描述」）。
    ///
    /// 直接复用战斗里那条建图口径（<see cref="BuildGraph"/>）⇒ 图标、数字、箭头、回合标签、循环折回
    /// 与战斗里看到的那一份**完全一致**。传进来的是一只用 `GetUninitializedObject` 造的
    /// 「不在战斗里的 Boss」（`Creature` / `Shadow` 都没有）。
    /// ⚠ 这条要**装了意图状态机模组**才有模型类型；没装走 <see cref="BuildPreviewGraphData"/>。
    /// </summary>
    internal static object? BuildPreviewGraph(CharBossMonster boss)
    {
        try { return BuildGraph(boss); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 预览建图失败: " + e.GetType().Name + ": " + e.Message);
            return null;
        }
    }

    // ── 反射缓存（Intent Graph 的模型）──────────────────────────────────────
    private static Type? _tGraph, _tMove, _tIcon, _tArrow, _tLabel;
    private static ConstructorInfo? _cMove, _cIcon, _cArrow, _cLabel;

    internal static void TryInstall()
    {
        if (_installed) return;
        Type? gen = null;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { gen = asm.GetType(GeneratorTypeName, false); } catch { gen = null; }
                if (gen != null) break;
            }
        }
        catch { gen = null; }

        if (gen == null)
        {
            if (!_loggedNoMod)
            {
                _loggedNoMod = true;
                Logger.Log("[CharBoss] 意图状态机（Intent Graph）兼容：没检测到 IntentGraph2 ⇒ 不接管（装上后再启动即生效）");
            }
            return;
        }
        try
        {
            if (!ResolveModels(gen.Assembly)) return;
            ModAvailable = true;        // ★ v0.2.1547：设置界面的悬停预览要用它决定建不建图
            var harmony = new Harmony(ModEntry.ModId);
            int patched = 0;

            // ① GenerateGraph(MonsterModel, IntentDefinition?, IReadOnlyDictionary<string,string>?, bool)
            var genGraph = gen.GetMethod("GenerateGraph", BindingFlags.Public | BindingFlags.Static);
            var postGraph = typeof(IntentGraphCompat).GetMethod(nameof(GenerateGraphPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (genGraph != null && postGraph != null)
            {
                harmony.Patch(genGraph, postfix: new HarmonyMethod(postGraph));
                patched++;
            }

            // ② GenerateAndCacheGraphForCreature(Creature) —— 战斗内入口（带 ConditionalWeakTable 缓存）
            var genCached = gen.GetMethod("GenerateAndCacheGraphForCreature", BindingFlags.Public | BindingFlags.Static);
            var postCached = typeof(IntentGraphCompat).GetMethod(nameof(GenerateForCreaturePostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (genCached != null && postCached != null)
            {
                harmony.Patch(genCached, postfix: new HarmonyMethod(postCached));
                patched++;
            }

            // ③ IntentGraphHost.Create(NCreature) —— 面板被建出来的那一刻登记它，好让我们每帧把它提到最上层
            //    （用户 2026-12-19：「让玩家的鼠标移动到 boss 身上时，意图状态机的意图界面始终在最上层」）
            try
            {
                var tHost = gen.Assembly.GetType("IntentGraph2.Utils.IntentGraphHost", false);
                if (tHost != null)
                {
                    _fAvailable = tHost.GetField("availableIntentGraphs",
                        BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    var hostCreate = tHost.GetMethod("Create", BindingFlags.Public | BindingFlags.Static);
                    var postCreate = typeof(IntentGraphCompat).GetMethod(nameof(HostCreatePostfix),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (hostCreate != null && postCreate != null)
                    {
                        harmony.Patch(hostCreate, postfix: new HarmonyMethod(postCreate));
                        patched++;
                    }
                }
            }
            catch { /* 没有这个入口也不影响建图 */ }

            // ④ NIntentGraphCanvas.DrawGlow(List<Move>) —— **当前回合那一格高亮/闪烁**
            //   原版是拿「状态机日志里的 state.Id」去比对 `Move.Ids`；我们的图是按剧本回合合成的，
            //   永远匹配不上 ⇒ 一格都不亮。用户 2026-12-19：「让对应当前回合的意图会闪烁（原本的功能）」。
            try
            {
                var tCanvas = gen.Assembly.GetType("IntentGraph2.Scenes.NIntentGraphCanvas", false);
                if (tCanvas != null)
                {
                    _mDrawMoveGlow = tCanvas.GetMethod("DrawMoveGlow",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var drawGlow = tCanvas.GetMethod("DrawGlow",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var preGlow = typeof(IntentGraphCompat).GetMethod(nameof(DrawGlowPrefix),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (drawGlow != null && preGlow != null && _mDrawMoveGlow != null)
                    {
                        harmony.Patch(drawGlow, prefix: new HarmonyMethod(preGlow));
                        patched++;
                    }

                    // ⑤ ★★ v0.2.1483：**「给牌」意图的白卡图标**（用户 2026-12-19）
                    //   它的 `ImageResourcePath` 只能叠图（44.2px + 原版小徽章）⇒ 换不掉底图的紫焰。
                    //   所以按标记接管 `DrawNormalIconIntent(Icon)`：认出标记就**整格 72px** 画我们的白卡。
                    var drawNormal = tCanvas.GetMethod("DrawNormalIconIntent",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var preNormal = typeof(IntentGraphCompat).GetMethod(nameof(DrawNormalIconPrefix),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (drawNormal != null && preNormal != null)
                    {
                        harmony.Patch(drawNormal, prefix: new HarmonyMethod(preNormal));
                        patched++;
                    }
                }
            }
            catch { /* 没有这个入口也不影响建图 */ }

            _installed = patched > 0;
            Logger.Log($"[CharBoss] 意图状态机（Intent Graph）兼容：已挂上 {patched} 个入口（" +
                       "每回合 1 个节点；攻势每张牌一个；其余同类合并；塞状态牌累加；充能球按球种分激发/被动；" +
                       "华丽猎 / 姆忍 不接管）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 意图状态机兼容安装失败（忽略，不影响游戏）: " + e.GetType().Name + ": " + e.Message);
        }
    }

    private static bool ResolveModels(Assembly ig)
    {
        try
        {
            _tGraph = ig.GetType("IntentGraph2.Models.Graph", false);
            _tMove = ig.GetType("IntentGraph2.Models.Move", false);
            _tIcon = ig.GetType("IntentGraph2.Models.Icon", false);
            _tArrow = ig.GetType("IntentGraph2.Models.Arrow", false);
            _tLabel = ig.GetType("IntentGraph2.Models.Label", false);
            if (_tGraph == null || _tMove == null || _tIcon == null) return false;

            _cMove = PickCtor(_tMove, t => t == typeof(string));
            _cIcon = PickCtor(_tIcon, t => t == typeof(IntentType));
            if (_tArrow != null) _cArrow = PickCtor(_tArrow, t => t == typeof(float[]));
            if (_tLabel != null) _cLabel = PickCtor(_tLabel, t => t == typeof(string));
            return _cMove != null && _cIcon != null;
        }
        catch { return false; }
    }

    /// <summary>挑那个「参数里含 <paramref name="marker"/>"的构造函数（records 会生成一个全参构造）。</summary>
    private static ConstructorInfo? PickCtor(Type t, Func<Type, bool> hasMarker)
    {
        try
        {
            foreach (var c in t.GetConstructors(BindingFlags.Public | BindingFlags.Instance))
            {
                var ps = c.GetParameters();
                if (ps.Any(p => hasMarker(p.ParameterType))) return c;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ── 两个后置 ────────────────────────────────────────────────────────────
    private static void GenerateGraphPostfix(MonsterModel? monster, ref object? __result)
    {
        try
        {
            if (monster is not CharBossMonster boss) return;
            var graph = BuildGraph(boss);
            if (graph != null) __result = graph;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 意图状态机：建图失败（交回原版）: " + e.GetType().Name + ": " + e.Message);
        }
    }

    private static void GenerateForCreaturePostfix(Creature? creature, ref object? __result)
    {
        try
        {
            if (creature?.Monster is not CharBossMonster boss) return;
            var graph = BuildGraph(boss);
            if (graph != null) __result = graph;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 意图状态机：战斗内建图失败（交回原版）: " + e.GetType().Name + ": " + e.Message);
        }
    }

    // ── 把意图状态机的面板一直压在最上层（用户 2026-12-19）────────────────────
    //   Intent Graph 2 把面板挂进 `NCombatRoom.Ui`（钉住时）或 `NGame.HoverTipsContainer`（默认），
    //   之后同容器里再新加进来的悬停提示会盖住它。`IntentGraphHost.availableIntentGraphs`
    //   是 `Dictionary<NCreature, IntentGraphItem>`（私有静态），我们从那里把面板捞出来，
    //   **每帧** `MoveToFront()` + 抬 `ZIndex` —— 它只在战斗里的兄弟节点之间比较，
    //   不会跑到地图 / 设置上面去（和「我们自己的 UI 绝不抬 ZIndex」那条教训不冲突：那是我们自己的节点）。
    private static FieldInfo? _fAvailable;
    private static readonly List<Godot.Node> _panels = new();

    private static void HostCreatePostfix() => RegisterPanels();

    private static void RegisterPanels()
    {
        try
        {
            if (_fAvailable == null) return;
            if (_fAvailable.GetValue(null) is not System.Collections.IDictionary dict) return;
            foreach (var v in dict.Values)
            {
                if (v == null) continue;
                var pi = v.GetType().GetProperty("IntentGraphPanel",
                    BindingFlags.Public | BindingFlags.Instance);
                if (pi?.GetValue(v) is Godot.Node panel && !_panels.Contains(panel))
                {
                    _panels.Add(panel);
                    // ★ v0.2.1463 诊断（用户：「嘉豪忍 / 辉星储 **没有意图状态机**」）：
                    //   面板到底建没建、在哪、多大、可见不可见 —— 每次登记时打一行。
                    try
                    {
                        if (_panelLogs++ < 40 && panel is Godot.Control c0)
                            Logger.Log($"[CharBoss] 意图状态机面板：pos={c0.Position} size={c0.Size} " +
                                       $"visible={c0.Visible} inTree={c0.IsVisibleInTree()} " +
                                       $"parent={(c0.GetParent()?.Name ?? "?")} z={c0.ZIndex}");
                    }
                    catch { /* 纯诊断 */ }
                }
            }
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// ★★ v0.2.1469（用户 2026-12-19 截图：**嘉豪忍 / Ω观 / 辉星储** 三只的意图状态机「看不见」）：
    ///   日志证明图面板**建出来了**（`visible=True inTree=True`），但屏幕上只看到**我们自己的手牌栏**
    ///   （图被它压在下面）。这三只的共同点是「手里牌多、手牌栏大」。
    ///   ⇒ 两者互斥：**图面板可见时，把手牌栏整块藏起来**（图一收就自动回来）。
    /// </summary>
    /// <summary>★ v0.2.1477：我们有没有为「当前这只 Boss」建出过图（`SkipDefKeys` 那几只建不出来）。</summary>
    internal static bool GraphBuiltForCurrent;

    internal static bool AnyPanelVisible() => AnyPanelOverlapping(null);

    /// <summary>★ v0.2.1477：只有**图真的建出来了**（华丽猎 / 姆忍 那几只我们跳过、图是空的）才让手牌栏让位，
    /// 否则会出现「悬停一下所有意图都消失」。</summary>
    internal static bool AnyPanelOverlappingWithGraph(Godot.Rect2? myRect) => GraphBuiltForCurrent && AnyPanelOverlapping(myRect);

    /// <summary>
    /// v0.2.1470（用户：「这个时候他的意图怎么不显示了？」）：上一版只要图可见就把整块手牌栏藏掉
    /// ⇒ 每张牌下面的意图都看不见了。现在只在图**真的压到手牌栏那块矩形**时才让位。
    /// </summary>
    internal static bool AnyPanelOverlapping(Godot.Rect2? myRect)
    {
        try
        {
            for (int i = _panels.Count - 1; i >= 0; i--)
            {
                var p = _panels[i];
                if (p == null || !Godot.GodotObject.IsInstanceValid(p)) { _panels.RemoveAt(i); continue; }
                if (p is not Godot.CanvasItem ci) { _panels.RemoveAt(i); continue; }
                try
                {
                    if (!ci.IsVisibleInTree()) continue;
                    if (myRect == null) return true;
                    if (ci is not Godot.Control ctrl) return true;
                    var g = ctrl.GetGlobalRect();
                    if (g.Intersects(myRect.Value)) return true;
                }
                catch { _panels.RemoveAt(i); }
            }
        }
        catch { /* 纯显示 */ }
        return false;
    }

    /// <summary>每帧调一次：把意图状态机的面板提到最上层。没有面板时是一句空判断。</summary>
    internal static void KeepPanelOnTop()
    {
        if (_panels.Count == 0) return;
        for (int i = _panels.Count - 1; i >= 0; i--)
        {
            var p = _panels[i];
            try
            {
                if (p == null || !Godot.GodotObject.IsInstanceValid(p)) { _panels.RemoveAt(i); continue; }
                if (p is not Godot.CanvasItem ci) { _panels.RemoveAt(i); continue; }
                if (!ci.IsVisibleInTree()) continue;
                // ★ v0.2.1421：**只在真的需要时才动**。以前每帧都 `ZIndex = 4096` + `MoveToFront()`，
                //   等于每帧改一次节点顺序 / 属性 ⇒ 面板每帧被标脏重绘，这正是「画面闪」的一个来源。
                if (ci.ZIndex != 4096) ci.ZIndex = 4096;
                var parent = p.GetParent();
                if (parent != null && p.GetIndex() != parent.GetChildCount() - 1) ci.MoveToFront();
            }
            catch { _panels.RemoveAt(i); }
        }
    }

    // ── 当前回合那一格的高亮（闪烁）──────────────────────────────────────────
    //   原版 `NIntentGraphCanvas.DrawGlow(List<Move>)`：从 `StateLogPatches.FullStateLog` 里取状态机的
    //   历史 state.Id，再拿 `Move.Ids` 去匹配，**恰好匹配到一个**就画那一格的光晕
    //   （光晕透明度是 `0.3 + 0.4*sin(t)` ⇒ 看着就是「闪烁」）。
    //   我们的图没有对应的 `MoveState`（怪物状态机只有 BossThinkState / 一个空 PlayState），
    //   所以永远匹配不上 ⇒ 一格都不亮。这里直接用前缀接管：按 `boss.TurnNumber` 找到当前回合那个 Move，
    //   调它自己的 `DrawMoveGlow` 画出来。
    private static MethodInfo? _mDrawMoveGlow;

    /// <summary>上一次记过的「高亮落在哪一格」（只在变化时打日志，避免每帧刷屏）。</summary>
    private static string _glowLogged = string.Empty;
    private static bool _glowEnterLogged;

    /// <summary>
    /// 把「她此刻的第几回合」（1 起，可能是循环之后的第 12、13… 回合）**折成图里的格子下标**（0 起）。
    ///
    /// ★★ v0.2.1500（用户 2026-12-20）：以前高亮 / 当前回合判定都用 `TurnNumber - 1` 直接夹到最后一格 ⇒
    ///   进入循环并走完第一个循环后，高亮永远停在循环最后一回合（嘉豪忍 = 第 11 格）。
    ///   这里照 `BossScript.TurnAt` 的公式折回，并按 `LoopFrom` 的 0 起 / 1 起判据（同建图那边）对齐。
    /// </summary>
    private static int GraphTurnIndex(CharBossMonster boss, int n, out int loopFromEff)
    {
        loopFromEff = 0;
        int loopLen = 0;
        try
        {
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            loopFromEff = script?.LoopFrom ?? 0;
            loopLen = script?.LoopLength ?? 0;
            // 与建图那边同一套「0 起 / 1 起」判据（见 v0.2.1470 的注释）
            if (loopFromEff > 0 && loopLen > 0 && loopFromEff + loopLen == n) loopFromEff += 1;
        }
        catch { /* 忽略 */ }

        int turnNo = Math.Max(1, boss.TurnNumber);
        int turn = turnNo - 1;
        if (loopFromEff > 0 && loopLen > 0 && turnNo >= loopFromEff)
            turn = loopFromEff - 1 + (turnNo - loopFromEff) % loopLen;
        if (turn < 0) turn = 0;
        if (n > 0 && turn >= n) turn = n - 1;
        return turn;
    }

    private static bool DrawGlowPrefix(object __instance, object[] __args)
    {
        try
        {
            if (!_glowEnterLogged)
            {
                _glowEnterLogged = true;
                Logger.Log("[CharBoss] 意图状态机高亮：DrawGlow 被调用（前缀已生效）");
            }
            if (_mDrawMoveGlow == null || __instance == null || __args == null || __args.Length == 0) return true;
            if (__args[0] is not System.Collections.IList moves || moves.Count == 0) return true;
            var monsterProp = __instance.GetType().GetProperty("Monster",
                BindingFlags.Public | BindingFlags.Instance);
            if (monsterProp?.GetValue(__instance) is not Monsters.CharBossMonster boss) return true;   // 不是我们的 Boss ⇒ 交回原版

            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            if (script == null) return true;
            int n = moves.Count;
            // ★★ v0.2.1500（用户 2026-12-20）：「**意图状态机的高亮（表示所处意图），进循环并完成第一个循环后
            //   就一直停在循环的最后一回合了**」。
            //   以前是 `turn = TurnNumber - 1` 再 `if (turn >= n) turn = n - 1` —— 直接把超出的回合号
            //   **夹到最后一格**，于是第 12 回合以后（嘉豪忍 11 回合、循环 7~11）永远亮在最后一格。
            //   现在先按 `LoopFrom / LoopLength` **折回循环**（与 `BossScript.TurnAt` 同一条公式），再夹。
            int turn = GraphTurnIndex(boss, n, out int loopFromEff);
            string id = TurnLabel(turn, loopFromEff, script.LoopLength, script.LoopLabelOffset);
            if (!string.Equals(_glowLogged, id + "@" + boss.TurnNumber, StringComparison.Ordinal))
            {
                _glowLogged = id + "@" + boss.TurnNumber;
                Logger.Log($"[CharBoss] 意图状态机高亮：她第 {boss.TurnNumber} 回合 ⇒ 点亮第 {turn + 1} 格（{id}）");
            }

            foreach (var m in moves)
            {
                if (m == null) continue;
                var idProp = m.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.Instance);
                if (idProp?.GetValue(m) is not string mid || !string.Equals(mid, id, StringComparison.Ordinal)) continue;
                _mDrawMoveGlow.Invoke(__instance, new[] { m });
                break;
            }
            return false;   // 画过了，不再走原版（原版那条对我们永远匹配不到）
        }
        catch { return true; }
    }

    // ── ★★ v0.2.1483（用户 2026-12-19）：「给牌」意图的**白卡图标** ──────────────────
    //   反编译 `intentgraph2core.dll` v1.8.1 的 `NIntentGraphCanvas`：
    //     DrawIcon(icon):
    //       if (MoveDetailType == None || !TryDrawDetailedIconIntent(icon)) DrawNormalIconIntent(icon);
    //       …再在 (X*80+12, Y*80+71) 画数字（Value / Value×Times）
    //     DrawNormalIconIntent(icon):  DrawTextureRect(GetIconTexture(icon), (X*80+4, Y*80, 72, 72))
    //     TryDrawDetailedIconIntent(icon): 只在 `ImageResourcePath` 非空时 → 画 44.2px + 右下角 36px 原版徽章
    //   ⇒ `ImageResourcePath` 是**叠图**，换不掉底图（v0.2.1433 的教训）。
    //   所以：给牌那格留 `MoveDetailType = None`，`ImageResourcePath` 只当标记，
    //   由这里接管 `DrawNormalIconIntent` —— 认出标记就整格 72px 画我们的白卡（无紫焰），
    //   数字仍由它自己在左下角画（用户要求「保留左下角的数字」）。
    private static readonly Dictionary<string, bool> _giveCardMarkCache = new(StringComparer.Ordinal);

    private static bool DrawNormalIconPrefix(object __instance, object? icon)
    {
        try
        {
            if (__instance is not Godot.CanvasItem canvas || icon == null) return true;
            var t = icon.GetType();
            string? path = null;
            float x = 0f, y = 0f;
            try
            {
                path = t.GetProperty("ImageResourcePath", BindingFlags.Public | BindingFlags.Instance)?
                        .GetValue(icon) as string;
                x = Convert.ToSingle(t.GetProperty("X", BindingFlags.Public | BindingFlags.Instance)?.GetValue(icon) ?? 0f);
                y = Convert.ToSingle(t.GetProperty("Y", BindingFlags.Public | BindingFlags.Instance)?.GetValue(icon) ?? 0f);
            }
            catch { return true; }
            if (!string.Equals(path, GiveCardsIcon.Path, StringComparison.Ordinal)
                && !(path ?? string.Empty).StartsWith(Core.SourcelessAttackIcon.MarkerPrefix, StringComparison.Ordinal))
                return true;

            Godot.Texture2D? tex;
            string what;
            if (string.Equals(path, GiveCardsIcon.Path, StringComparison.Ordinal))
            {
                tex = GiveCardsIcon.Tex();
                what = "「给牌」白卡（give_cards.png）";
            }
            else
            {
                // 「无来源伤害」：标记路径就是对应档位的 sourceless_attack_N.png
                int tier = 1;
                try
                {
                    string tail = (path ?? string.Empty).Substring(Core.SourcelessAttackIcon.MarkerPrefix.Length);
                    int dot = tail.IndexOf('.');
                    if (dot > 0) tail = tail.Substring(0, dot);
                    if (!int.TryParse(tail, out tier)) tier = 1;
                }
                catch { tier = 1; }
                tex = Core.SourcelessAttackIcon.ByTier(tier);
                what = "「无来源伤害」图标（sourceless_attack_" + Math.Clamp(tier, 1, 5) + ".png）";
            }
            if (tex == null) return true;

            // 非攻势图标的格子：`DrawNormalIconIntent` 里是 (X*80+4, Y*80, 72, 72)
            canvas.DrawTextureRect(tex, new Godot.Rect2(x * 80f + 4f, y * 80f, 72f, 72f), false, null, false);

            if (!_giveCardMarkCache.ContainsKey("log/" + what))
            {
                _giveCardMarkCache["log/" + what] = true;
                Logger.Log($"[CharBoss] 意图状态机图：{what} ⇒ 整格 72px 自己画（不叠原版图标）");
            }
            return false;      // 画过了 ⇒ 不再画原版那张
        }
        catch { return true; }
    }

    // ── 建图 ────────────────────────────────────────────────────────────────
    // ⚠⚠ v0.2.1412（2026-12-19）：**图里的坐标 / Width / Height 一律是「格」，不是像素！**
    //   Intent Graph 2 的 `NIntentGraph.Graph` setter 与 `NIntentGraphCanvas._Draw` 都这么算（反编译原文）：
    //     CustomMinimumSize = new Vector2(80f * graph.Width, 80f * graph.Height) * graphScale;   // NIntentGraph
    //     icon.X * 80f + 4f, icon.X * 80f + 4f, 72f, 72f                                        // 图标 72px 画在 1 格里
    //     label.X * 80f, label.Y * 80f                                                          // 标签
    //     arrow.Path 也是格（num * 80f - 5f）
    //   v0.2.1409 那版把 `NodeW = 130f` 这种**像素**当格填进去 ⇒ 面板 = 80 × 730 = **58,400 px 宽**，
    //   盖住整屏、还把战斗 UI 的布局撑飞；`IntentGraphHost.OnIntentGraphPanelResized` 里
    //   `Math.Clamp(..., 0f, x - Size.X)` 拿到负数上限 ⇒ godot.log 每帧刷
    //   `'0' cannot be greater than -56552`。这就是用户说的「意图状态机窗口特别大」。
    //   下面全部改回**格**，并照原版 `IntentGraphLayouter` 的间距口径：
    //     图标间距 1 + IconPaddingInMove(-0.33) = 0.67；回合之间空 0.35；行距 1.5；回合名标签
    //     放在 (x + 宽/2, y + 0.2)，Align="center"、字号 15（= 原版 AddMoveName 的写法）。
    private const float IconStep = 0.67f;        // 原版 IconPaddingInMove = -0.33f
    private const float BlockGap = 0.5f;         // 两个回合之间的空隙（格）
    private const float RowGap = 0.8f;           // 一行的图标格下面留的空隙（格）——要放两条「轨」
    private const float LabelLineGap = 0.06f;    // 标签块与图标格之间
    private const float LabelFontPx = 15f;       // 原版 AddMoveName 的字号
    private const float LabelLinePx = 17f;       // 原版 DrawLabel 的行距 = fontSize + 2
    private const int MaxLabelHalfChars = 16;    // 标签每行最多「半角字数」（汉字算 2）⇒ 8 个汉字（v0.2.1520：20 → 16）
    /// <summary>
    /// ★★ v0.2.1521：一个回合的标签最多几行（含第 1 行的回合号）。
    /// 塔罗愚一回合十几张牌 ⇒ 标签十几行 ⇒ 整张图 1232px 高、掉出屏幕（用户 2026-12-20 截图）。
    /// 限到 5 行，多出来的压进最后一行加「…」。
    /// </summary>
    /// <summary>
    /// ★★ v0.2.1552（用户 2026-12-22：「**厨忍意图状态机中卡名显示不全**」）：5 行不够 —— 厨忍一回合
    /// 好几张科学忍具牌、卡名又长，第 6 行起就被压进最后一行加「…」了。放到 7 行
    /// （塔罗愚那种十几张牌的还是会被截，那是有意的：整张图不能再高到掉出屏幕）。
    /// </summary>
    private const int MaxLabelLines = 7;
    // ⚠ 不要给备注设长度上限（v0.2.1415）：用户 2026-12-19「为什么有的写一半就省略号了」——
    //   原版 `DrawLabel` 本来就支持 `\n` 多行，折行就够了，截断是我自己多加的，已去掉。
    // ★ v0.2.1441（用户 2026-12-19 截图：塔罗愚 x+2 那一行 19 个图标，**冲出面板右边界**）：
    //   v0.2.1437 补上「群蛇形态」之后，一个回合最多能有近 20 个图标 ⇒ 一行 16 格放不下、
    //   而布局又不会把「单独一个超宽回合」拆开 ⇒ 那一行直接铺到面板外面。
    //   这里把上限提到 22 格（1760 px，仍在 2562 宽的窗口内），并把「单回合最宽的块」也当作上限基准。
    // ★★ v0.2.1468（用户 2026-12-19：「**你能不能不要把这些箭头搞得那么长**？比如把循环引到新的一行，
    //   或者让一行能包含的意图少一些」）：22 格时一条回边要横跨半个屏幕。收到 **12 格**（960px）——
    //   一行最多 6 个回合左右，循环回边就不会拖得那么长。
    private const float MaxRowWidth = 22f;
    private const float PadRight = 0.2f;         // 图宽右留白（格）

    // ⚠ v0.2.1413（用户 2026-12-19 截图：「这箭头不对吧」）：**`Arrow.Path` 不是 (x,y) 成对，是「交替拐点」**。
    //   反编译 `NIntentGraphCanvas.DrawArrow` 的循环（i 从 3 起，每轮翻转一次方向）：
    //     flag = path[0] == 0f;         // true = 先横着走；false（非 0）= 先竖着走
    //     num = path[1]; num2 = path[2];  // 起点 (X, Y)
    //     flag 为 false 的那一轮：path[i] 是新的 Y（画竖线，X 不变）；flag 为 true 的那一轮：path[i] 是新的 X（画横线）
    //     flag = !flag; num = num4; num2 = num5;
    //   ⇒ 编码 = `[非0哑元, X, Y, Y, X, Y, X, …]`，**每推进一个拐点只给一个数**。
    //   我 v0.2.1412 按 (x1,y1,x2,y2) 成对塞进去 ⇒ 它把 Y 当 X、X 当 Y 乱连，画成满屏黄线。
    //   末段的走向决定箭头尖（0 上 / 1 右 / 2 下 / 3 左），所以最后一段要落成「朝目标格子」的方向。

    /// <summary>
    /// ★ v0.2.1489：这一回合的剧本里有没有**真的会打出**的「艾伦·沃克」（用来判断「以前的回合是不是已经带着那层能力」）。
    /// `HoldInstead` / `DisplayOnly` / `Burned` 那些不出，不算。
    /// </summary>
    private static bool AwPlayedInTurn(BossTurn? t)
    {
        try
        {
            if (t?.Cards == null) return false;
            foreach (var sc in t.Cards)
            {
                if (sc == null) continue;
                if (sc.HoldInstead || sc.DisplayOnly || sc.Burned) continue;
                if (string.Equals(EntryOfScriptType(sc.Card), "LEX_NINJA2_CARD_ALAN_WALKER",
                        StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>一个图标的规格（聚合产物）。</summary>
    private struct IconSpec
    {
        internal IntentType Type;
        internal int? Value;
        internal int Times;
        internal string ValueText;
        internal string TimesText;

        /// <summary>
        /// v0.2.1427：这条图标要**换图**（目前只有「无来源攻势」用它 —— 原版攻势图标 + 为你而死徽章 + 红斜杠）。
        /// 填的是 `Icon.ImageResourcePath`，`NIntentGraphCanvas.TryDrawDetailedIconIntent` 会优先照它画。
        /// </summary>
        internal string ImagePath;

        /// <summary>
        /// ★ v0.2.1483：「给牌」那一格。Intent Graph 的 `ImageResourcePath` 是**叠在原版图标上的附加图**
        /// （`TryDrawDetailedIconIntent` 按 44.2px 画，还会在右下角再画一个原版小徽章）⇒ 换不掉底图。
        /// 所以白卡图标由我们在 `DrawNormalIconPrefix` 里**整格 72px** 画，
        /// 这里只把 `ImageResourcePath` 当成「这格是给牌」的标记（`MoveDetailType` 保持 None）。
        /// </summary>
        internal bool GiveCards;

        /// <summary>
        /// ★★ v0.2.1489（用户 2026-12-20：「**无来源伤害的图标**」）：这一格是**无来源伤害**
        /// ⇒ 图标要用我们离线拼好的那张（原版攻势 + 「为你而死」徽章 + 红斜杠），不是普通红剑。
        /// 走的是和「给牌」同一条路：`ImageResourcePath` 只当标记，由 `DrawNormalIconPrefix` 整格 72px 画。
        /// （v0.2.1433 之所以把它去掉，是因为 Intent Graph 会把 `ImageResourcePath` **叠在**原版图标上
        ///   ⇒ 变成「两把短剑」；现在我们是自己画，不再叠。）
        /// </summary>
        internal bool Sourceless;
    }

    /// <summary>
    /// ★★ v0.2.1517：**逐回合问 `BossScript.Resolve`**（运行期改写）—— 图里的回合表要跟
    /// 造手牌 / 规划器拿到的那一份**完全一致**。
    ///   · 养手骨恐惧模式第 5 回合 = 「钙化+(1) + 来生 + 死亡之舞」（静态表是普通模式的「来生 + 来生 + 死亡之舞」）；
    ///   · 其它 Boss（轰击储 / 辉星储 / 涂毒猎 / 华丽猎 / 塔罗愚 / 抉择储…）也都有 `Resolve` 改写的回合。
    /// ⚠ 这里**不走 `TurnAt()`**：那个还会处理「玩家打出攻击牌 ⇒ 换成切换段（红蓝观）」并**带副作用**
    ///   （会置位 `_switchLocked` 并打日志）⇒ 悬停一次就改状态。
    /// </summary>
    private static List<BossTurn> GraphTurns(BossScript script)
    {
        var list = new List<BossTurn>();
        try
        {
            int n = script.Turns.Count;
            for (int i = 0; i < n; i++)
            {
                BossTurn? stat = script.Turns[i];
                BossTurn? custom = null;
                try { if (script.Resolve != null) custom = script.Resolve(i + 1); }
                catch { custom = null; }
                BossTurn? pick = custom ?? stat;
                // ★★★ v0.2.1728（用户 2026-12-28 截图：「轰击储的意图状态机怎么又坏了，**2 阶段也是击晕**」）：
                //   和预览（`IntentGraphCompat.Preview.PreviewTurns`，v0.2.1547 那条）同一个坑 ——
                //   有些 `Resolve` 的答案**取决于战斗状态**：轰击储要等玩家打出过 5 个无色回合才「醒」，
                //   没醒时 `Resolve` 对之后每一回合都返回「被击晕（轰击在消耗牌堆里复燃）」⇒
                //   状态机上 **x+1 / x+2（唤醒后 A / B）整片被「被击晕」盖掉**。
                //   这里补同一条：`Resolve` 说「击晕」而**静态表那一回合有牌** ⇒ 状态机按静态表画。
                //   （真正「就是击晕」的那一格在静态表里也是 `Stunned = true` ⇒ 不受影响。）
                try
                {
                    bool statHasCards = stat?.Cards != null && stat.Cards.Count > 0;
                    if (pick != null && pick.Stunned && stat != null && !stat.Stunned && statHasCards)
                        pick = stat;
                }
                catch { /* 判不出来就算了 */ }
                if (pick != null) list.Add(pick);
            }
        }
        catch { /* 推不出来就用已经加进去的那些 */ }
        return list;
    }

    private static object? BuildGraph(CharBossMonster boss)
    {
        GraphBuiltForCurrent = false;   // ★ v0.2.1477：先清，建成功才置 true
        if (_tGraph == null || _cMove == null || _cIcon == null) return null;
        var def = boss.Def;
        if (def == null) return null;
        string key = def.Key ?? string.Empty;
        if (SkipDefKeys.Contains(key)) return null;                 // R11
        var script = def.ScriptForAct(boss.ActIndex);
        if (script == null) return null;                            // 没剧本（姆忍那类）已跳过；其余 AI Boss 先不接管
        // ★★ v0.2.1517（用户 2026-12-20：「此时是恐惧模式，但第五回合的第一张来生没有被替换为钙化+」）：
        //   以前这里直接读**静态**回合表 `script.Turns` ⇒ 运行期改写（`BossScript.Resolve`）
        //   一个都不生效（养手骨恐惧第 5 回合 / 轰击储 / 辉星储 / 涂毒猎 / 华丽猎 / 塔罗愚 …全靠它）。
        var turns = GraphTurns(script);
        if (turns.Count == 0) return null;
        // ★ v0.2.1728 诊断（最多 6 行）：状态机每一格到底是「击晕」还是哪几张牌 ——
        //   轰击储二阶段那种「Resolve 说击晕、静态表有牌」的兜底有没有生效，看这一行就知道。
        try
        {
            if (_graphTurnsLogs++ < 6)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < turns.Count; i++)
                {
                    var t = turns[i];
                    string one = "?";
                    if (t != null)
                    {
                        if (t.Stunned) one = "击晕";
                        else
                        {
                            var ids = new List<string>();
                            try
                            {
                                foreach (var c in t.Cards)
                                {
                                    string e = "?";
                                    try { e = (c.Card?.Name ?? c.Card?.ToString() ?? "?"); } catch { /* 忽略 */ }
                                    ids.Add(e);
                                    if (ids.Count >= 3) break;
                                }
                            }
                            catch { /* 忽略 */ }
                            one = ids.Count == 0 ? "空过" : string.Join("+", ids);
                        }
                    }
                    sb.Append($"T{i + 1}={one}  ");
                }
                Logger.Log($"[CharBoss] 意图状态机回合表（{key}）：{sb}");
            }
        }
        catch { /* 纯诊断 */ }

        int n = turns.Count;

        // ① 每个回合的图标（布局要用到宽度）+ 标签文字（要按行数占高度）
        // ★ v0.2.1457（用户：「轰击储 写法参考仪式兽，分 2 行」）：阶段/行划分
        (int From, int To, int LoopTo)[]? graphRows = null;
        try
        {
            bool dreadNow = false;
            try { dreadNow = Core.DreadMode.IsActive; } catch { dreadNow = false; }
            graphRows = dreadNow ? (script.GraphRowsDread ?? script.GraphRows) : script.GraphRows;
        }
        catch { graphRows = null; }
        // 哪些回合（0 起下标）必须另起一行
        var rowStartAt = new HashSet<int>();
        // v0.2.1472（用户 2026-12-19：「**循环开始前一回合还是要有一个箭头指向循环开始的那个回合**
        //   （不然就变成轰击储那样有 2 阶段了）」）：换行不等于阶段 —— 只有 GraphRows（真正的阶段）
        //   才不画顺序箭头；循环开头那种「为了排版另起一行」仍要画一条顺序箭头指过去。
        var phaseStartAt = new HashSet<int>();
        // ★★ v0.2.1471（用户 2026-12-19：「**把循环外和循环内搞成不同行**」——箭头的问题要靠排版解决，
        //   不是把箭头画短）：循环（x / x+1 / …）总是**另起一行** ⇒ 那条「从行尾一路拉回循环开头」的
        //   超长箭头就没了；循环外太长（如涂毒猎 7 回合）会自动再折成两行，循环内照旧一行。
        if (graphRows != null)
        {
            foreach (var r in graphRows)
            {
                int st = Math.Max(0, r.From - 1);
                if (st > 0 && st < n) { rowStartAt.Add(st); phaseStartAt.Add(st); }
            }
        }
        // v0.2.1471（用户 2026-12-19：「**把循环外和循环内搞成不同行**」）：
        //   循环（x/x+1/...）总是另起一行 ⇒ 那条「从行尾一路拉回循环开头」的超长箭头就没了；
        //   循环外太长（例如涂毒猎 7 回合）会自动再折成两行，循环内照旧一行。
        var specsByTurn = new List<List<IconSpec>>(n);
        var labelLines = new List<List<string>>(n);
        var turnWidth = new float[n];
        var labelWidth = new float[n];
        var buffsByTurn = ComputeTurnBuffs(boss, script);      // ★ v0.2.1437：跨回合 buff
        // ★★ v0.2.1470（用户 2026-12-19：「**为什么他的第八回合还是不在循环内？他的循环一直都是 5~8 啊！**」）：
        //   各剧本的 `LoopFrom` **约定不统一**：塔罗愚写 10（1 起）、辉星储写 4（0 起，注释「之后 5～8 循环」）、
        //   巨石战写 5（注释「之后 6～8 循环」也是 0 起）。图里以前一律按 1 起算 ⇒ 辉星储把第 4 回合也当成 x、
        //   第 9 格多出个 x+4。
        //   判据：`LoopFrom + LoopLength == 回合数` ⇒ 那是**0 起**（正好铺到最后）；否则按 1 起。
        int loopFromEff = script.LoopFrom;
        try
        {
            if (loopFromEff > 0 && script.LoopLength > 0 && loopFromEff + script.LoopLength == n)
                loopFromEff += 1;
        }
        catch { /* 忽略 */ }
        try { if (loopFromEff > 0 && loopFromEff - 1 < n) rowStartAt.Add(loopFromEff - 1); }
        catch { /* 忽略 */ }
        // ★ v0.2.1449：**整份剧本共用一份球模拟**（球列要跨回合累计：第 3 回合打进的黑球，第 4/5 回合才激发）
        BossOrbSim? sharedOrbSim = null;
        try
        {
            var pcs0 = boss.Shadow?.PlayerCombatState;
            if (pcs0 != null) sharedOrbSim = new BossOrbSim(boss.Creature, pcs0.OrbQueue);
        }
        catch { sharedOrbSim = null; }
        for (int i = 0; i < n; i++)
        {
            specsByTurn.Add(Aggregate(boss, turns[i], i,
                i < buffsByTurn.Count ? buffsByTurn[i] : null, sharedOrbSim));
            string id = TurnLabel(i, loopFromEff, script.LoopLength, script.LoopLabelOffset);
            var lines = BuildLabelLines(id, turns[i], boss, i);
            labelLines.Add(lines);
            float lw = 0f;
            foreach (var ln in lines) lw = Math.Max(lw, TextWidthCells(ln));
            labelWidth[i] = lw;
            turnWidth[i] = Math.Max(MoveWidth(specsByTurn[i].Count), lw);
        }

        // ② 布局（单位 = 格）：一行放不下就换行；每行上面先放「标签块」再放图标格
        var pos = new (float X, float LabelY, float IconY, float W)[n];
        float maxX = 0f, maxY = 0f, cursorY = 0f;
        // 平衡分行（循环外一片、循环内一片）：见下面那个 plannedEnd 的注释
        List<(int From, int ToExcl)>? plannedRows = null;
        try
        {
            if (graphRows == null && n > 0)
            {
                plannedRows = new List<(int From, int ToExcl)>();
                int loopStart0 = loopFromEff > 0 ? Math.Min(loopFromEff - 1, n) : n;
                AddBalancedRows(plannedRows, 0, loopStart0, turnWidth);
                if (loopStart0 < n) AddBalancedRows(plannedRows, loopStart0, n, turnWidth);
            }
        }
        catch { plannedRows = null; }
        int rowStart = 0;
        while (rowStart < n)
        {
            int rowEnd = rowStart;
            float x = 0f;
            // ★★ v0.2.1473（用户 2026-12-19：「**能不能分的均匀一点**？欧米伽观 1~4 一行、5~8 一行、9~12 一行」）：
            //   以前是**贪心填满**（一行塞到 22 格为止）⇒ 8 回合的循环外会挤成 7+1，留一个孤零零的 T8。
            //   现在先按 plannedRows（**平衡分行**：循环外一片、循环内一片，各自均分成几行）走。
            int plannedEnd = rowStart;
            if (plannedRows != null)
            {
                for (int k = 0; k < plannedRows.Count; k++)
                {
                    if (plannedRows[k].From != rowStart) continue;
                    plannedEnd = plannedRows[k].ToExcl;
                    break;
                }
            }
            while (rowEnd < n)
            {
                if (plannedEnd > rowStart) { if (rowEnd >= plannedEnd) break; }
                // ★ v0.2.1457：阶段边界强制换行（`GraphRows`）—— 一阶段一行，不再自动把两个阶段挤到同一行
                if (rowEnd > rowStart && rowStartAt.Contains(rowEnd)) break;
                float w = turnWidth[rowEnd];
                if (rowEnd > rowStart && x + w > MaxRowWidth) break;
                x += w + BlockGap;
                rowEnd++;
            }
            int maxLines = 1;
            for (int i = rowStart; i < rowEnd; i++) maxLines = Math.Max(maxLines, labelLines[i].Count);
            float labelBlockH = maxLines * LabelLinePx / 80f;
            float labelY = cursorY;
            float iconY = cursorY + labelBlockH + LabelLineGap;
            float xx = 0f;
            for (int i = rowStart; i < rowEnd; i++)
            {
                // ★ v0.2.1474（用户截图：「这里为啥要空一块」——短标签下面是空的）：
                //   图标仍按本行最高的标签对齐；每格标签贴着自己那格的图标往上放，行数少的就不再留空白。
                float lines_i = Math.Max(1, labelLines[i].Count) * LabelLinePx / 80f;
                float labelYi = iconY - LabelLineGap - lines_i;
                if (labelYi < labelY) labelYi = labelY;
                pos[i] = (xx, labelYi, iconY, turnWidth[i]);
                xx += turnWidth[i] + BlockGap;
                if (xx - BlockGap > maxX) maxX = xx - BlockGap;
            }
            cursorY = iconY + 1f + RowGap;
            // ★★ v0.2.1467（用户截图：「还是不太对」——自环箭头压到**下一行的标签**上）：
            //   自环要往下多占半格多（出去 → 折回 → 朝上指回自己），而游标只按「一格 + RowGap」推进
            //   ⇒ 下一行的卡名标签正好长在那个小圈里。这一行有自环就多留一点空。
            try
            {
                bool selfLoopHere = false;
                if (graphRows != null)
                {
                    foreach (var r in graphRows)
                    {
                        if (r.LoopTo != r.To) continue;
                        int idx = r.To - 1;
                        if (idx >= rowStart && idx < rowEnd) { selfLoopHere = true; break; }
                    }
                }
                if (selfLoopHere) cursorY += 0.75f;
            }
            catch { /* 忽略 */ }
            if (cursorY > maxY) maxY = cursorY;
            rowStart = rowEnd;
        }

        // ★ 诊断（每只 Boss 每档只打一次）：图里到底聚合出了哪些图标
        // ★ v0.2.1445：日志 tag 要带上**变体指纹** —— 同一幕里多只 Boss 共用 `Def.Key`
        //   （故障机器人那几只都是 `DEFECT_BOSS`）⇒ 只按 `Key#幕` 去重的话，后面的 Boss 一条日志都不打。
        string variant = string.Empty;
        try
        {
            var firstTurn = turns[0];
            if (firstTurn?.Cards != null && firstTurn.Cards.Count > 0)
                variant = EntryOfScriptType(firstTurn.Cards[0]?.Card);
        }
        catch { variant = string.Empty; }
        // ★ v0.2.1509：tag 里再带上**难度档**（进阶 ≤7 / 进阶 8 / 进阶 9~10 / 恐惧）——
        //   同一只 Boss 在不同难度下是 4 份不同的意图状态机，日志也要分得开。
        LogSpecsOnce(key + (variant.Length > 0 ? ":" + variant : string.Empty) + "@" + DifficultyTierTag(boss),
            boss.ActIndex, turns, specsByTurn, buffsByTurn);

        var moves = new List<object>(n);
        var arrows = new List<object>();
        var labels = new List<object>();
        // ★★ v0.2.1520（用户 2026-12-20：「这里怎么还是空了一块」）：
        //   一列的宽度 = max(图标宽度, 标签宽度)。像养手骨 T5 那样只出 1 个图标、标签却有 10 个字时，
        //   列宽被标签撑到 ~9.5 格，而图标以前**贴在最左边** ⇒ 右边整片空着。
        //   现在两件事一起改：
        //     ① 图标在那一段里**居中**（标签本来就是居中的）；
        //     ② 顺序箭头的起止点改成按**图标组的左右边缘**连（不再连块边缘）。
        float[] iconX = new float[n];
        float[] iconW = new float[n];
        for (int i = 0; i < n; i++)
        {
            var turn = turns[i];
            iconW[i] = MoveWidth(specsByTurn[i].Count);
            iconX[i] = pos[i].X + Math.Max(0f, (pos[i].W - iconW[i]) / 2f);
            var icons = MakeIcons(specsByTurn[i], iconX[i], pos[i].IconY);
            // ★ v0.2.1517 诊断（用户 2026-12-20 截图：养手骨 T5 那格「空了一块」）：
            //   `MakeIcons` 里某格构造失败会留 null ⇒ 那一格什么都不画。这里把差额打出来。
            try
            {
                int made = 0;
                for (int k = 0; k < icons.Length; k++) if (icons.GetValue(k) != null) made++;
                if (made != specsByTurn[i].Count && _iconMakeLogs++ < 40)
                    Logger.Log($"[CharBoss] 意图状态机图：T{i + 1} 计划 {specsByTurn[i].Count} 个图标、" +
                               $"实际造出 {made} 个（差额 = MakeIcons 构造失败）");
            }
            catch { /* 纯诊断 */ }
            string id = TurnLabel(i, loopFromEff, script.LoopLength, script.LoopLabelOffset);
            var move = MakeMove(id, id, iconX[i], pos[i].IconY, icons);
            if (move != null) moves.Add(move);
            // 标签左对齐（原版多行 + center 会把整段宽算错），X 自己居中到回合块上
            float labelX = pos[i].X + (pos[i].W - labelWidth[i]) / 2f;
            var label = MakeLabel(labelX, pos[i].LabelY, string.Join("\n", labelLines[i]));
            if (label != null) labels.Add(label);
        }

        // 箭头：顺序链 + 循环回边（R1）
        for (int i = 0; i + 1 < n; i++)
        {
            if (phaseStartAt.Contains(i + 1)) continue;    // ★ 只有真正的阶段边界才不画顺序箭头
            // ★ v0.2.1520：按**图标组**边缘连（图标居中后，块边缘是内边距）
            AddArrow(arrows,
                (iconX[i], pos[i].LabelY, pos[i].IconY, iconW[i]),
                (iconX[i + 1], pos[i + 1].LabelY, pos[i + 1].IconY, iconW[i + 1]));
        }
        int loopFrom = loopFromEff, loopLen = script.LoopLength;
        if (graphRows != null)
        {
            // ★ v0.2.1457：每一行各自一条回边（例：轰击储 第 1 行「轰击」自环、第 2 行「x+1 ← x+2」）
            foreach (var r in graphRows)
            {
                int to = r.LoopTo - 1, from = Math.Min(n - 1, r.To - 1);
                if (to < 0 || from < 0 || from >= n || to >= n) continue;
                if (from == to)
                {
                    // ★★ v0.2.1459（用户 2026-12-19 截图：「轰击储一阶段那个轰击指向自己的箭头**没有完全指向自己**，
                    //   参考仪式兽」）—— 原版仪式兽那种自环是：**从格子底下出去 → 往右 → 下折一层 → 再往左 →
                    //   **在最下面朝上**指回同一格**（箭头尖必须落在格子正下方中线）。
                    //   以前这条路径最后一竖落在 `cx + 0.8`（格子右侧）⇒ 箭头尖斜着指向右边，看着没指回自己。
                    float cx = pos[from].X + pos[from].W / 2f, cy = pos[from].IconY + 1f;
                    float rail = cy + RowGap * 0.5f + 0.35f;         // 底下那条横轨
                    // ★ v0.2.1467（用户又贴了仪式兽的图：「还是不太对」）——
                    //   照仪式兽的样子：**从格子右下方出去 → 往右 → 往下 → 往左拉一条长的 → 最后在**左下方朝上**。
                    //   编码必须先竖后横 ⇒ 头一截给个 0 长的竖段（和 `AddArrow` 那条链一样）。
                    AddArrowPath(arrows, cx + 0.35f, cy, new[] { cy, cx + 0.85f, rail, cx - 0.45f, cy });
                    if (rail + 0.3f > maxY) maxY = rail + 0.3f;
                }
                else
                {
                    float fx = pos[from].X + pos[from].W / 2f, fy = pos[from].IconY + 1f;
                    float tx = pos[to].X + pos[to].W / 2f, ty = pos[to].IconY + 1f;
                    float rail = pos[from].IconY + 1f + RowGap * 0.5f + 0.3f;
                    if (ty + 0.05f > rail) rail = ty + 0.05f;
                    AddArrowPath(arrows, fx, fy, new[] { rail, tx, ty });
                    if (rail + 0.2f > maxY) maxY = rail + 0.2f;
                }
            }
            loopFrom = 0; loopLen = 0;      // 已经用 GraphRows 画过回边，别再画默认那条
        }
        if (loopFrom > 0 && loopLen > 0)
        {
            int from = Math.Min(n - 1, loopFrom + loopLen - 2);
            int to = loopFrom - 1;
            if (from >= 0 && to >= 0 && from < n && to < n && from != to)
            {
                // 循环回边：从「from」格子底边下行，走「比换行轨更低」的那条轨横着回去，再往上进「to」格子底边
                //（⚠ 两条轨不能同高，否则回边的箭头尖会压在换行轨上，看着像换行线中途冒了个箭头）
                float fx = pos[from].X + pos[from].W / 2f, fy = pos[from].IconY + 1f;
                float tx = pos[to].X + pos[to].W / 2f, ty = pos[to].IconY + 1f;
                float rail = pos[from].IconY + 1f + RowGap * 0.5f + 0.3f;
                if (ty + 0.05f > rail) rail = ty + 0.05f;
                AddArrowPath(arrows, fx, fy, new[] { rail, tx, ty });
                if (rail + 0.2f > maxY) maxY = rail + 0.2f;
            }
        }

        try
        {
            var graph = Activator.CreateInstance(_tGraph);
            if (graph == null) return null;
            SetProp(graph, "Width", Math.Max(1f, maxX + PadRight));
            SetProp(graph, "Height", Math.Max(1f, maxY));
            SetList(graph, "Moves", _tMove!, moves);
            SetList(graph, "Arrows", _tArrow, arrows);
            SetList(graph, "Labels", _tLabel, labels);
            GraphBuiltForCurrent = true;   // ★ v0.2.1477：图真建出来了
            // ★ v0.2.1454 诊断（用户：「嘉豪忍和辉星储**没有意图状态机**」）：把图的最终尺寸打出来，
            //   和能正常显示的 Boss（如塔罗愚）对比，就能看出是尺寸异常还是别的。
            try
            {
                int iconsTotal = 0;
                foreach (var s in specsByTurn) iconsTotal += s?.Count ?? 0;
                if (_sizeLogs++ < 80)
                    Logger.Log($"[CharBoss] 意图状态机图尺寸 {boss.Def?.Key}#{boss.ActIndex}：W={Math.Max(1f, maxX + PadRight):0.##}格 " +
                               $"H={Math.Max(1f, maxY):0.##}格 回合={n} 图标={iconsTotal} moves={moves.Count} arrows={arrows.Count} labels={labels.Count}");
            }
            catch { /* 纯诊断 */ }
            return graph;
        }
        catch { return null; }
    }

    private static int _sizeLogs;
    private static int _panelLogs;

    /// <summary>
    /// ★ v0.2.1473：把 [from, to) 这一片回合**均分**成几行（每行宽度不超过 MaxRowWidth）。
    /// 行数 = ceil(总宽 / MaxRowWidth)，然后**按回合数均分**，不会出现「7 个 + 1 个」那种别扭排法。
    /// </summary>
    private static void AddBalancedRows(List<(int From, int ToExcl)> rows, int from, int toExcl, float[] width)
    {
        try
        {
            if (rows == null || width == null || toExcl <= from) return;
            float total = 0f;
            for (int i = from; i < toExcl; i++) total += width[i] + BlockGap;
            if (total > 0f) total -= BlockGap;
            int lines = Math.Max(1, (int)Math.Ceiling(total / Math.Max(1f, MaxRowWidth)));
            int count = toExcl - from;
            int per = Math.Max(1, (int)Math.Ceiling(count / (double)lines));
            for (int i = from; i < toExcl; i += per)
                rows.Add((i, Math.Min(toExcl, i + per)));
        }
        catch { /* 忽略 */ }
    }
    /// <summary>一个回合占的宽度（格）。照原版 <c>GetMoveWidth</c>：图标重叠 0.33 格。</summary>
    private static float MoveWidth(int iconCount)
    {
        if (iconCount <= 0) return 1f;
        return iconCount + (iconCount - 1) * -0.33f;
    }

    private static readonly HashSet<string> _specLogged = new(StringComparer.Ordinal);
    private static int _graphTurnsLogs;

    /// <summary>
    /// 诊断：每只 Boss 每档只打一次，把「每回合聚合出哪些图标」写进 mod_log（用户 2026-12-19：
    /// 「攻势呢？伤害呢？」—— 用来分辨是**没聚合出来**还是**聚合了但界面没画**）。
    /// </summary>
    private static void LogSpecsOnce(string key, int act, List<BossTurn> turns, List<List<IconSpec>> specsByTurn,
                                     List<TurnBuffs>? buffsByTurn = null)
    {
        try
        {
            string tag = key + "#" + act;
            if (!_specLogged.Add(tag)) return;
            var parts = new List<string>();
            for (int i = 0; i < specsByTurn.Count && i < turns.Count; i++)
            {
                var icons = new List<string>();
                foreach (var s in specsByTurn[i])
                {
                    string one = s.Type.ToString();
                    if (s.Value.HasValue) one += " " + s.Value.Value;
                    if (s.Times > 1) one += "×" + s.Times;
                    icons.Add(one);
                }
                parts.Add($"T{i + 1}=[{string.Join(",", icons)}]");
            }
            Logger.Log($"[CharBoss] 意图状态机图（{tag}）：{turns.Count} 个回合 —— {string.Join(" ", parts)}");
            // ★★ v0.2.1510 诊断：跨回合的**永久力量账**（可为负）—— 用来核对「后面几回合的伤害被低估」有没有修好
            if (buffsByTurn != null && buffsByTurn.Count > 0)
            {
                var sp = new List<string>();
                var fd = new List<string>();
                for (int i = 0; i < buffsByTurn.Count; i++)
                {
                    sp.Add($"T{i + 1}={buffsByTurn[i].Strength:+#;-#;0}");
                    if (buffsByTurn[i].FocusDecay > 0) fd.Add($"T{i + 1}=-{buffsByTurn[i].FocusDecay}");
                }
                Logger.Log($"[CharBoss] 意图状态机图（{tag}）跨回合力量账：{string.Join(" ", sp)}"
                           + (fd.Count > 0 ? $"｜偏差认知每回合掉集中：{string.Join(" ", fd)}" : string.Empty));
            }
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// 一段文字占多宽（格）。原版用的是 <c>kreon_bold_glyph_space_one.tres</c> 那套像素字体，
    /// 字号 15 实测**中文约 16.5px/字**、西文约 9px/字（2026-12-19 截图实测：列宽按 15px 估会偏窄，
    /// 相邻两列的卡名会叠在一起）。这里按 18 / 9 估、再留一点余量。
    /// </summary>
    private static float TextWidthCells(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float px = 0f;
        foreach (char c in text) px += c > 0x2E80 ? 20f : 11f;
        return px / 80f;
    }

    /// <summary>
    /// 标签文字 = 第一行回合号 + 后面把备注按 <see cref="MaxLabelHalfChars"/> 折行。
    /// 原版 <c>NIntentGraphCanvas.DrawLabel</c> 本来就是按 <c>'\n'</c> 拆行画（行距 fontSize+2），
    /// 所以只要我们自己插换行符，名字就不会溢出框外。
    /// </summary>
    private static List<string> BuildLabelLines(string id, BossTurn? turn, CharBossMonster? boss = null, int turnIndex = -1)
    {
        var lines = new List<string> { id };
        string text = (turn?.Note ?? string.Empty).Trim();
        // ★ v0.2.1414/1416（用户 2026-12-19：「第一回合的卡牌名字没有显示」「这怎么只有煤灰，牌呢？」）：
        //   备注**只有**剧本作者写的那句（第 1 回合直接是空串、第 6 回合只写「洗牌：大～抱抱…」），
        //   所以现在把**这一回合的卡牌名字**也补进去：备注里已经点过名的不重复加，
        //   没点过的（空备注 / 只写了特殊效果的那几回合）就另起一行补上。
        string cards = NoteFromCards(turn, boss, turnIndex);
        // ★★ v0.2.1423（用户 2026-12-19：「有牌的名字被简写了，我希望都是完整名字」）：
        //   剧本备注里的卡名是**简称**（「握手+暗秽」「沙防」「炎龙+离子」「一字切」）——
        //   玩家要的是**完整卡名**。所以：
        //     · 备注在讲牌 ⇒ **整条换成完整卡名表**（不再重复、也不留简写）；
        //     · 备注不是讲牌（状态机第 6 回合那种「洗牌：大～抱抱…」）⇒ 保留备注、另起一行补完整卡名；
        //     · 备注为空 ⇒ 直接就是完整卡名。
        if (cards.Length > 0)
        {
            if (NoteMentionsAnyCard(text, turn)) text = cards;
            else text = text.Length == 0 ? cards : text + "\n" + cards;
        }
        // ★★ v0.2.1458（用户 2026-12-19：「**炼药猎**应该要写她**喝的药水**，并且注明在喝**混沌药水**的回合
        //   如果她没有瓶中精灵则会酿一瓶并喝掉」）：把这一回合要喝的药水名字写进标签。
        string potionText = string.Empty;
        try { potionText = PotionNote(turn); } catch { potionText = string.Empty; }
        if (potionText.Length > 0)
            text = text.Length == 0 ? potionText : text + "\n" + potionText;
        if (text.Length == 0) return lines;

        foreach (var seg in text.Split('\n'))
        {
            // ★★ v0.2.1520（用户 2026-12-20：「这里怎么还是空了一块」）：
            //   以前是**贪心填满**（每行塞到上限）⇒ 常常剩一个孤零零的字
            //   （养手骨 T5「钙化+、来生、死亡之」/「舞」）⇒ 那一列被撑得很宽，图标却只有一个。
            //   现在：先按上限算出要几行，再把总宽**均分**到各行（不留孤字），上限也从 20 收到 16 半角（8 个汉字）。
            int totalHalf = 0;
            foreach (char c0 in seg) totalHalf += (c0 > 0x2E80 ? 2 : 1);
            int lineCount = Math.Max(1, (int)Math.Ceiling((double)totalHalf / MaxLabelHalfChars));
            int perLine = (int)Math.Ceiling((double)totalHalf / lineCount);
            float used = 0f;
            string cur = string.Empty;
            foreach (char c in seg)
            {
                float w = c > 0x2E80 ? 2f : 1f;              // 半角字数
                if (used + w > perLine && cur.Length > 0)
                {
                    lines.Add(cur);
                    cur = string.Empty;
                    used = 0f;
                }
                cur += c;
                used += w;
            }
            if (cur.Length > 0) lines.Add(cur);
        }
        // ★★ v0.2.1521（用户 2026-12-20：「塔罗愚意图太长了，下界超出了屏幕范围」）：
        //   整张图的高度 = 各行「行内最高标签的行数」累加；塔罗愚一回合十几二十张牌 ⇒ 标签 10+ 行
        //   ⇒ 面板 1232px 高，屏幕只有 ~1080（实测 `意图状态机面板：size=(1653, 1232)`）⇒ 下半截看不见。
        //   这里给标签**行数**封顶：最多 `MaxLabelLines` 行（第 1 行是 T9/x+2 这种回合号），
        //   超出的全部压进最后一行并加「…」（**按半角宽度截断，不会把字切一半**）。
        if (lines.Count > MaxLabelLines)
        {
            var clipped = new List<string>();
            for (int k = 0; k < MaxLabelLines - 1; k++) clipped.Add(lines[k]);
            var rest = new System.Text.StringBuilder();
            for (int k = MaxLabelLines - 1; k < lines.Count; k++) rest.Append(lines[k]);
            var tail = new System.Text.StringBuilder();
            int budget = MaxLabelHalfChars - 2;      // 给「…」留 2 半角
            int used2 = 0;
            foreach (char c2 in rest.ToString())
            {
                int w2 = c2 > 0x2E80 ? 2 : 1;
                if (used2 + w2 > budget) break;
                tail.Append(c2);
                used2 += w2;
            }
            tail.Append('…');
            clipped.Add(tail.ToString());
            return clipped;
        }
        return lines;
    }

    /// <summary>
    /// 备注里是不是**已经在讲牌**了。是 ⇒ 不再追加卡表（用户 2026-12-19：「有的卡牌写了 2 遍」——
    /// 剧本备注爱用简称（「木乃伊+罗汉手」「炎龙+离子+打击一字切」），以前逐张比全名比不出来，
    /// 就整条卡表又追加了一遍）。
    ///
    /// 判据放宽成「**点到任意一张牌就算讲牌**」：
    ///   · 手忍 `T2 木乃伊+罗汉手` 里含「罗汉手」⇒ 讲牌 ⇒ 只显示备注；
    ///   · 状态机第 6 回合 `洗牌：大～抱抱将一张煤灰…` 一张牌名都没提 ⇒ 不是讲牌 ⇒ 补一行卡表。
    /// </summary>
    private static bool NoteMentionsAnyCard(string note, BossTurn? turn)
    {
        try
        {
            if (string.IsNullOrEmpty(note) || turn?.Cards == null || turn.Cards.Count == 0) return false;
            foreach (var sc in turn.Cards)
            {
                string one = CardTitle(sc);
                if (one.Length == 0) continue;
                string bare = one.TrimEnd('+');
                if (bare.Length < 2) continue;
                if (note.IndexOf(bare, StringComparison.Ordinal) >= 0) return true;
                // 备注爱用简称：「握手+暗秽」对不上「握握手」「暗秽爬行+」——
                // 再拿**两字窗口**比一次（「握手」在「握握手」里），比得中就算讲牌。
                for (int i = 0; i + 1 < bare.Length; i++)
                {
                    string gram = bare.Substring(i, 2);
                    if (note.IndexOf(gram, StringComparison.Ordinal) >= 0) return true;
                }
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 被烧掉、但**回合结束会从消耗牌堆自动打出**的那张（剧本 `FreePlayExhaustEntry`，例如彼岸咆哮）。
    /// ★ v0.2.1435（用户 2026-12-19 第 11 条：「彼岸咆哮因为被消耗而打出时**名字没显示**（伤害有）」）。
    /// </summary>
    private static bool BurnedAutoPlayed(CharBossMonster boss, int turnIndex, ScriptCard? sc)
    {
        try
        {
            if (sc?.Card == null || boss == null) return false;
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            string? entry = script?.TurnAt(turnIndex + 1)?.FreePlayExhaustEntry;
            if (string.IsNullOrEmpty(entry)) return false;
            var id = ModelDb.GetId(sc.Card);
            return id != null && string.Equals(id.Entry, entry, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>
    /// 这张剧本牌**会不会被打出去**（用户 2026-12-19：「只应该写会被打出的卡牌」）。
    /// 不会打的四种：留到下回合（`HoldInstead`）、被丢掉（`DiscardInstead*`）、被烧掉（`Burned`）、
    /// 纯展示牌（`DisplayOnly` 且没写 `AutoPlayed`）。
    /// ⚠ 例外：被烧掉但回合结束自动打出的那张（`BurnedAutoPlayed`）**确实会打出去** ⇒ 算「会打」。
    /// </summary>
    private static bool WillBePlayed(ScriptCard? sc, CharBossMonster? boss = null, int turnIndex = -1)
    {
        try
        {
            if (sc == null) return false;
            if (sc.HoldInstead) return false;
            if (sc.DiscardInstead || sc.DiscardInsteadWhenMultiplayer || sc.DiscardInsteadSingleOnly) return false;
            if (sc.Burned) return boss != null && turnIndex >= 0 && BurnedAutoPlayed(boss, turnIndex, sc);
            if (sc.DisplayOnly && !sc.AutoPlayed) return false;
            // ★ v0.2.1424（用户 2026-12-19：「为什么有受伤」）：
            //   「受伤」（`Injury`）这类牌**打不出来**（`CardKeyword.Unplayable`），剧本里就是拿它
            //   充当「这一手有一张不出的牌」⇒ 它不该进「会被打出的牌」那张表。
            //   判据沿用 `BossScriptPlanner` / `BossPlanner` 那一套：`card.Keywords.Contains(Unplayable)`。
            try
            {
                var id = ModelDb.GetId(sc.Card);
                if (id != null)
                {
                    var proto = ModelDb.GetById<CardModel>(id);
                    if (proto?.Keywords != null
                        && proto.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Unplayable))
                        return false;
                }
            }
            catch { /* 取不到就按会打出处理 */ }
            return true;
        }
        catch { return true; }
    }

    /// <summary>一瓶药水的显示名（读不到就空串）。</summary>
    private static string PotionTitle(Type? potion)
    {
        try
        {
            if (potion == null) return string.Empty;
            var id = ModelDb.GetId(potion);
            if (id == null) return string.Empty;
            var canon = ModelDb.GetById<MegaCrit.Sts2.Core.Models.PotionModel>(id);
            string t = string.Empty;
            // ★ v0.2.1459：`Title` 是 **LocString**，直接 `ToString()` 会拿到
            //   「LocString table potions entry CLARITY.title」这种原始键（用户截图里那一串）
            //   ⇒ 必须走 `GetFormattedText()` 才是真正的显示名。
            try { if (canon?.Title != null) t = canon.Title.GetFormattedText() ?? string.Empty; }
            catch { t = string.Empty; }
            if (t.Length > 0) return t;
            return potion.Name ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// 这一回合她**先喝的药水**（`BossTurn.Potions`，炼药猎那套「药水先、牌后」）。
    /// 喝**混沌药水**（`EntropicBrew`）的那回合再补一句：没有瓶中精灵就会先酿一瓶并喝掉。
    /// </summary>
    private static string PotionNote(BossTurn? turn)
    {
        try
        {
            var potions = turn?.Potions;
            if (potions == null || potions.Count == 0) return string.Empty;
            var names = new List<string>();
            bool chaos = false;
            foreach (var p in potions)
            {
                var type = p?.Potion;
                if (type == null) continue;
                bool isChaos = string.Equals(type.Name, "EntropicBrew", StringComparison.OrdinalIgnoreCase);
                string t = PotionTitle(type);
                if (t.Length == 0) t = isChaos ? "混沌药水" : (type.Name ?? string.Empty);
                if (t.Length == 0) continue;
                if (isChaos) chaos = true;
                names.Add(t);
            }
            if (names.Count == 0) return string.Empty;
            string s = "药水：" + string.Join("、", names);
            if (chaos) s += "（喝混沌药水这回合：若她没有瓶中精灵，会先酿一瓶并喝掉）";
            return s;
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// 这张牌会给多少**辉星**。★ v0.2.1461：除了 `Stars` / `Star` 两个老名字，
    /// 还把**任何名字里带 star 的变量**（例如 `ChildOfTheStars` 那张牌自己的变量）也算进来 ——
    /// 碎屑储第 3 回合的彗星差的那 1 颗星就是这么漏的。
    /// </summary>
    private static int StarGainOf(CardModel? card)
    {
        int n = 0;
        try
        {
            if (card == null) return 0;
            n += Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")));
            n += Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
            try
            {
                foreach (var kv in card.DynamicVars)
                {
                    string k = kv.Key ?? string.Empty;
                    if (k.Length == 0) continue;
                    if (!k.Contains("star", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(k, "Stars", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(k, "Star", StringComparison.OrdinalIgnoreCase)) continue;
                    if (k.Contains("Cost", StringComparison.OrdinalIgnoreCase)) continue;
                    var v = kv.Value;
                    if (v == null) continue;
                    int one = Math.Max(0, (int)Math.Round((double)v.BaseValue));
                    if (one > n) n = Math.Max(n, one);
                }
            }
            catch { /* 忽略 */ }
        }
        catch { /* 忽略 */ }
        return Math.Max(0, n);
    }

    /// <summary>
    /// ★★★ v0.2.1613（用户 2026-12-24：「碎屑储的意图状态机好像没考虑其在进阶9升级的那张碰撞轨迹」）：
    /// **按张的「进阶 N 起升级」**（<see cref="ScriptCard.UpgradeMinAscension"/>）在状态机图里从来没算过。
    ///
    /// 真手牌那条路是 `BossScript` 造牌时判的：
    /// `entry.Upgraded || IsIn(extraUpgrades, …) || (entry.UpgradeMinAscension > 0 &amp;&amp; AscensionOf(shadow) >= …)`；
    /// 而图里只认 `sc.Upgraded`（`ResolveCard` 末段）＋ `UpgradeSetForTurn`（剧本循环升级 + `AscensionUpgradeTypes`，**不含按张那一种**）
    /// ⇒ 碎屑储第 2 / 6 回合那张「碰撞轨迹」（进阶 9 起升级）、抉择储的润锋 / 冲击波 / 聚光 / 群星之子、
    /// 彩虹机 / 奇巧猎 / 5 只观者 / 炼药猎 / 王储 里所有按张升级的牌，图上的数字都是**没升级**的。
    /// </summary>
    private static bool AscensionUpgrades(ScriptCard? sc, CharBossMonster? boss)
    {
        try
        {
            if (sc == null || sc.UpgradeMinAscension <= 0) return false;
            // `boss.AscensionLevel` 会尊重预览覆盖（`PreviewAscensionOverride`）⇒ 设置界面按档位预览也对
            return (boss?.AscensionLevel ?? 0) >= sc.UpgradeMinAscension;
        }
        catch { return false; }
    }

    /// <summary>一张剧本牌的中文名（升级带 `+`）。</summary>
    private static string CardTitle(ScriptCard? sc, CharBossMonster? boss = null)
    {
        if (sc?.Card == null) return string.Empty;
        string one = string.Empty;
        try
        {
            var id = ModelDb.GetId(sc.Card);
            if (id != null)
            {
                var proto = ModelDb.GetById<CardModel>(id);
                if (proto != null) one = proto.Title ?? string.Empty;
            }
        }
        catch { one = string.Empty; }
        if (one.Length == 0) { try { one = sc.Card.Name; } catch { one = string.Empty; } }
        if (one.Length > 0 && (sc.Upgraded || AscensionUpgrades(sc, boss))) one += "+";
        return one;
    }

    /// <summary>这一回合**真会被打出**的卡牌名字（`强撑、防御`）—— 留手 / 被丢 / 被烧 / 纯展示的不列。</summary>
    private static string NoteFromCards(BossTurn? turn, CharBossMonster? boss = null, int turnIndex = -1)
    {
        try
        {
            if (turn?.Cards == null || turn.Cards.Count == 0) return string.Empty;
            // ★★ v0.2.1521（用户 2026-12-20：「塔罗愚意图太长了，下界超出了屏幕范围」）：
            //   **同名卡合并成「名×N」**（塔罗愚 T1 是「神话形态」×3、T9 二十多张牌里还重复好几张）
            //   ⇒ 信息一点不丢，但标签短一大截（整张图的高度主要就是被标签行数撑起来的）。
            var order = new List<string>();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var sc in turn.Cards)
            {
                if (!WillBePlayed(sc, boss, turnIndex)) continue;
                string one = CardTitle(sc, boss);
                if (one.Length <= 0) continue;
                if (!counts.ContainsKey(one)) { counts[one] = 0; order.Add(one); }
                counts[one] = counts[one] + 1;
            }
            var parts = new List<string>();
            foreach (var n in order) parts.Add(counts[n] > 1 ? n + "×" + counts[n] : n);
            return string.Join("、", parts);
        }
        catch { return string.Empty; }
    }

    private static string TurnLabel(int index, int loopFrom, int loopLength, int labelOffset = 0)
    {
        int turn = index + 1;
        if (loopFrom > 0 && loopLength > 0 && turn >= loopFrom)
        {
            // ★ v0.2.1465（用户：「轰击储第二行是**击晕 → x+1 → x+2**」）：`LoopLabelOffset`
            //   （剧本里本来就有这个字段，只是图里没用）把循环段第一格的标签从 `x` 挪成 `x+1`。
            int offset = turn - loopFrom + Math.Max(0, labelOffset);
            return offset == 0 ? "x" : ("x+" + offset);
        }
        return "T" + turn;
    }

    /// <summary>相邻两个回合之间的箭头（格坐标）：同一行画直线，换行就折到下一行。</summary>
    private static void AddArrow(List<object> arrows, (float X, float LabelY, float IconY, float W) from, (float X, float LabelY, float IconY, float W) to)
    {
        float x1 = from.X + from.W;              // 「from」图标格右边
        float y1 = from.IconY + 0.5f;            // 「from」图标格中线
        float x2 = to.X;                         // 「to」图标格左边
        float y2 = to.IconY + 0.5f;              // 「to」图标格中线
        if (Math.Abs(from.IconY - to.IconY) < 0.01f)
        {
            // 同一行：先给一个 0 长的竖段（原版编码必须先竖后横），再横着走到目标
            AddArrowPath(arrows, x1, y1, new[] { y1, x2 });
            return;
        }
        // 换行：从「from」右边 ↧ 落到两行之间那条轨，↦ 横着到「to」左上，↧ 落进目标格
        float rail = from.IconY + 1f + RowGap * 0.5f;
        AddArrowPath(arrows, x1, y1, new[] { rail, x2, y2 });
    }

    /// <summary>
    /// 按原版的「交替拐点」编码拼 <c>Arrow.Path</c>：起点 (x0,y0)，之后 <paramref name="rest"/> 依次是
    /// 「新的 Y、新的 X、新的 Y …」（先竖后横，和 <c>DrawArrow</c> 的循环一致）。
    /// </summary>
    private static void AddArrowPath(List<object> arrows, float x0, float y0, float[] rest)
    {
        if (_cArrow == null || rest == null || rest.Length < 2) return;
        var path = new float[rest.Length + 3];
        path[0] = x0 != 0f ? x0 : 0.001f;        // 非 0 ⇒ 原版按「先竖后横」解码
        path[1] = x0;
        path[2] = y0;
        for (int k = 0; k < rest.Length; k++) path[3 + k] = rest[k];
        try
        {
            // Arrow(float[] Path, string? RelativeTo)：Path 见上面那段注释，单位 = 格
            var ps = _cArrow.GetParameters();
            var args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                args[i] = i == 0 ? path
                    : pt == typeof(string) ? null
                    : pt.IsValueType ? Activator.CreateInstance(pt) : null;
            }
            arrows.Add(_cArrow.Invoke(args));
        }
        catch { /* 箭头画不出来不影响节点 */ }
    }

    private static object? MakeMove(string id, string note, float x, float y, Array icons)
    {
        if (_cMove == null) return null;
        try
        {
            var ps = _cMove.GetParameters();
            var args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                string name = ps[i].Name ?? string.Empty;
                if (name == "Id") args[i] = id;
                else if (name == "Ids") args[i] = new[] { note };
                else if (name == "X") args[i] = x;
                else if (name == "Y") args[i] = y;
                else if (name == "Icons") args[i] = icons;
                else args[i] = pt.IsValueType ? Activator.CreateInstance(pt) : null;
            }
            return _cMove.Invoke(args);
        }
        catch { return null; }
    }

    private static object? MakeLabel(float x, float y, string text)
    {
        if (_cLabel == null || string.IsNullOrEmpty(text)) return null;
        try
        {
            var ps = _cLabel.GetParameters();
            var args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                string name = ps[i].Name ?? string.Empty;
                if (name == "X") args[i] = x;
                else if (name == "Y") args[i] = y;
                else if (name == "Text") args[i] = text;
                // ⚠ 必须写 "left"：`DrawLabel` 里 `Align != "left"` 会用
                //   `labelFont.GetStringSize(**整段含 \n 的 text**)` 的一半去左移每一行，
                //   多行时那个宽度不是「本行宽」⇒ 最左那一列的名字会被推到框外（用户 2026-12-19 截图）。
                //   文本块的居中我们自己按 `labelX = X + (W - 标签宽)/2` 算好了。
                else if (name == "Align") args[i] = "left";
                else if (name == "FontSize") args[i] = 15;
                else args[i] = pt.IsValueType ? Activator.CreateInstance(pt) : null;
            }
            return _cLabel.Invoke(args);
        }
        catch { return null; }
    }

    private static Array MakeIcons(List<IconSpec> specs, float baseX, float baseY)
    {
        var arr = Array.CreateInstance(_tIcon!, specs.Count);
        if (_cIcon == null) return arr;
        for (int i = 0; i < specs.Count; i++)
        {
            try
            {
                var s = specs[i];
                var ps = _cIcon.GetParameters();
                var args = new object?[ps.Length];
                for (int k = 0; k < ps.Length; k++)
                {
                    var pt = ps[k].ParameterType;
                    string name = ps[k].Name ?? string.Empty;
                    switch (name)
                    {
                        case "X": args[k] = baseX + i * IconStep; break;
                        case "Y": args[k] = baseY; break;
                        case "IntentType": args[k] = s.Type; break;
                        case "Value": args[k] = s.Value; break;
                        case "Times": args[k] = s.Times; break;
                        case "ValueText": args[k] = s.ValueText ?? string.Empty; break;
                        case "TimesText": args[k] = s.TimesText ?? string.Empty; break;
                        case "VolatileValueText": args[k] = string.Empty; break;
                        case "ImageResourcePath":
                            // ★ v0.2.1483：「给牌」那格只把它当**标记**用（见 IconSpec.GiveCards）
                            // ★ v0.2.1489：「无来源伤害」那格同理（标记 = 对应档位的 sourceless 路径）
                            args[k] = s.GiveCards
                                ? GiveCardsIcon.Path
                                : s.Sourceless
                                    ? Core.SourcelessAttackIcon.PathFor(
                                        (s.Value ?? 0) * Math.Max(1, s.Times))
                                    : (s.ImagePath ?? string.Empty);
                            break;
                        case "MoveDetailType":
                            // ⚠ 给牌 / 无来源那两格必须留 None ⇒ `DrawIcon` 会走 `DrawNormalIconIntent`，
                            //   由我们的前缀整格画我们的图（走 TryDrawDetailed 的话只剩 44.2px + 原版徽章）。
                            args[k] = (!s.GiveCards && !s.Sourceless
                                       && s.ImagePath != null && s.ImagePath.Length > 0)
                                ? Enum.Parse(pt, "Power")
                                : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
                            break;
                        default: args[k] = pt.IsValueType ? Activator.CreateInstance(pt) : null; break;
                    }
                }
                arr.SetValue(_cIcon.Invoke(args), i);
            }
            catch
            {
                // ★ v0.2.1517 诊断：哪一格、什么类型、为什么构造失败（`MakeIcons` 以前默默跳过 ⇒ 图上空一格）
                try
                {
                    if (_iconFailLogs++ < 40)
                        Logger.Log($"[CharBoss] 意图状态机图：图标构造失败 x={baseX + i * IconStep} y={baseY} " +
                                   $"type={specs[i].Type} value={specs[i].Value} times={specs[i].Times} " +
                                   $"img={specs[i].ImagePath ?? "<null>"} give={specs[i].GiveCards} " +
                                   $"sourceless={specs[i].Sourceless}");
                }
                catch { /* 纯诊断 */ }
            }
        }
        return arr;
    }

    private static int _iconFailLogs;
    private static int _iconMakeLogs;

    // ── 图标聚合（R2–R7）──────────────────────────────────────────────────
    private static List<IconSpec> Aggregate(CharBossMonster boss, BossTurn turn, int turnIndex = -1,
        TurnBuffs? buffs = null, BossOrbSim? sharedOrbSim = null)
    {
        // ★★ v0.2.1427（用户 2026-12-19）：**当前回合直接用规划器算好的那份意图**
        //   （`BossScriptPlanner.Plan` 的 `PlannedPlay.Intents` —— 带全套「本回合累计」上下文：
        //     临时集中 / 临时力量 / 冰雹风暴 / 雷霆 / 弹幕齐射段数 / 开信刀 / 烟囱 …）。
        //   其余回合没有对应的 `PlayerCombatState`，仍旧走下面那套近似。
        //   用户口径：**只算本回合内的临时加成**，不算永久力量 / 永久集中，铸造也不计 ——
        //   规划器本身就是这么算的（它只把「本回合计划里会到账的」预补进去）。
        List<List<AbstractIntent>>? exact = null;
        var exactEntries = new List<string>();      // ★ v0.2.1434：`boss.Plan` 里那些牌的 entry（判「这张会不会打」）
        try
        {
            // ★ v0.2.1500：这里的「当前回合」也要按**折回循环后**的下标比 —— 否则第二个循环开始后
            //   （TurnNumber 已 ≥ 12）`turnIndex == TurnNumber - 1` 永远不成立 ⇒ 循环里的当前回合
            //   拿不到规划器那份精确意图，数值退回近似值。
            int nTurns = 0;
            try { nTurns = boss.Def?.ScriptForAct(boss.ActIndex)?.Turns.Count ?? 0; } catch { nTurns = 0; }
            if (turnIndex >= 0 && boss.TurnNumber > 0 &&
                turnIndex == GraphTurnIndex(boss, nTurns > 0 ? nTurns : turnIndex + 1, out _))
            {
                var plan = boss.Plan;
                if (plan != null && plan.Count > 0)
                {
                    exact = new List<List<AbstractIntent>>(plan.Count);
                    foreach (var play in plan)
                    {
                        exact.Add(play?.Intents ?? new List<AbstractIntent>());
                        string e = string.Empty;
                        try { e = play?.Card?.Id?.Entry ?? string.Empty; } catch { e = string.Empty; }
                        exactEntries.Add(e);
                    }
                }
            }
        }
        catch { exact = null; exactEntries.Clear(); }
        int playOrd = 0;
        var specs = new List<IconSpec>();
        // ★★ v0.2.1457（用户 2026-12-19：「它意图中**击晕**就直接用了击晕的图标」——指原版仪式兽）：
        //   被击晕的那一回合用**原版击晕图标**（`IntentType.Stun`，贴图 `intent_stun`、文案 `STUN`）画一格，
        //   而不是「空回合、什么都没画」（轰击储第 1 回合以前就是空的）。
        if (turn != null && turn.Stunned)
        {
            try { specs.Add(new IconSpec { Type = MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Stun, Times = 1 }); }
            catch { /* 忽略 */ }
            return specs;
        }
        if (turn?.Cards == null) return specs;

        Creature? owner = null, target = null;
        try
        {
            owner = boss.Creature;
            var players = (boss as MonsterModel)?.CombatState?.Players;
            if (players != null)
            {
                foreach (var p in players)
                {
                    if (p?.Creature != null && p.Creature.Monster == null) { target = p.Creature; break; }
                }
            }
        }
        catch { /* 图鉴 / 非战斗状态：没有 creature，走卡面兜底 */ }

        // 非攻势的「同类只留一个」（R2）：按 IntentType 记第一次出现的那个
        var seenNonAttack = new HashSet<IntentType>();
        int statusCards = 0;        // R3：塞状态牌累加
        bool hasStatus = false;
        // ★★ v0.2.1483（用户 2026-12-19）：R8 的「给牌」意图（这个敌人将会给你 X 张牌）。
        //   和「塞状态牌」**分开累加、分开出图标**（塞的是非状态牌时才走这一条）。
        int giveCards = 0;
        bool hasGiveCards = false;

        // ★ v0.2.1414（用户 2026-12-19：「没有显示烟囱的伤害」）：
        //   以前 `IntentsFor(card, target, 0, 0)` 把**所有累计参数都写成 0** ⇒ 烟囱 / 开信刀 / 塞状态牌
        //   这些「按本回合前面几张牌累出来的数」全丢了。这里照 `BossScriptPlanner` 逐张牌累计同一套账。
        int smStackThisTurn = 0;    // 烟囱：本回合打出去之后，每生成 1 张状态牌打多少
        int statusesThisTurn = 0;   // 本回合已经/将要生成的状态牌张数
        int skillsThisTurn = 0;     // 本回合已经打出的技能牌张数（开信刀的计数）
        // ★ v0.2.1650：她回合进行中时，起点补上原版遗物已经数过的那几张（回合中途重规划也不会错位）。
        try
        {
            var csNow = boss?.Creature?.CombatState;
            if (boss != null && csNow != null && boss.Creature != null && csNow.CurrentSide == boss.Creature.Side)
            {
                int realLo = Core.StatusBossMath.RealLetterOpenerCount(boss);
                if (realLo > 0) skillsThisTurn = realLo;
            }
        }
        catch { /* 忽略 */ }
        int loDamage = Core.StatusBossMath.LetterOpenerDamage(boss);

        // ★ v0.2.1429（用户 2026-12-19）：**非当前回合**也要把规划器那几个「本回合累计」量算上。
        //   照 `BossScriptPlanner.Plan` 的写法抄（行号见 STATUS）：
        //     · etherealPlanned      :288 / :763 / :865-871 —— 本回合打出的虚无牌数（亡魂牵引的段数）
        //     · starsGainedThisTurn  :1001-1005           —— 本回合获得的辉星（辐射的段数）
        //     · xHits                :653 / :726           —— X 费牌的段数
        //   ⚠ 按用户口径：只算**本回合内**会到账的临时加成，永久力量 / 永久集中一律不算
        //     （这几个量本身都是「本回合累计」，天然符合）。
        int etherealPlanned = 0;
        int starsGainedThisTurn = 0;

        // ★★ v0.2.1431（用户 2026-12-19：「有的 boss 恐惧模式下和普通模式下的意图不一样，进阶间的也不完全一样，
        //   可能需要分成几个档」）：
        //   `CharBossMonster.PrepareTurn` 造手牌时用的升级集 =
        //     `script.UpgradeSetFor(script.CycleAt(turnNumber))`（循环升级）
        //   + `AscensionUpgradeTypes()`（进阶升级，**恐惧模式下还含 `DreadUpgrades`**）
        //   + `PersistentlyUpgradedTypes()`（常驻升级）。
        //   以前图里只看剧本牌自己的 `sc.Upgraded` ⇒ 进阶 / 恐惧带来的数值差**一个都没体现**。
        // ⚠ `PersistentlyUpgradedTypes()` 是 protected，这里取不到 —— 少这一项只影响
        //   「跨回合常驻升级」那种牌（能量汲取），先不接。
        Type[]? upgradesThisTurn = null;
        try
        {
            var scriptNow = boss.Def?.ScriptForAct(boss.ActIndex);
            if (scriptNow != null)
            {
                var ups = UpgradeSetForTurn(boss, scriptNow, Math.Max(1, turnIndex + 1));
                if (ups.Length > 0) upgradesThisTurn = ups;
            }
        }
        catch { upgradesThisTurn = null; }

        // ★★ v0.2.1517（用户 2026-12-20：「开致死性后意图状态机没有计算致死性的伤害加成」）：
        //   致死性 = **每回合第一张攻击牌 +N%**。`buffs.Lethality` = 这一回合开始时已经上身的百分比；
        //   本回合内先打出致死性的（养手骨第 4 回合就是「致死性 → 击掌」），从后面那张起算。
        //   逐张牌判断「这是不是本回合第一张攻击牌」，再经 `BossIntentBuilder.PlannedLethalityPct` 喂进去。
        int lethalityHere = 0;
        bool attackSeenThisTurn = false;
        try { if (buffs != null) lethalityHere = Math.Max(0, buffs.Lethality); } catch { /* 忽略 */ }

        // ★★ v0.2.1425（用户 2026-12-19：「故障机器人 boss 的意图中没有包含充能球的伤害」）：
        //   **充能球那一段不在 `IntentsFor` 里** —— 激发 / 生成球的伤害是 `BossScriptPlanner`
        //   用 `BossOrbSim` 按剧本逐张牌 `Predict` 再 `AppendIntents` 追加的，
        //   而状态机图只调 `IntentsFor` ⇒ 球伤全丢（图上只剩守势 / 强化）。
        //   这里照规划器同一套做：每回合一份 `BossOrbSim`，按剧本顺序模拟。
        // ★★ v0.2.1449（用户第 3 条：「黑球被激发的伤害没显示」）：球模拟改成**整份剧本一份**（见 `BuildGraph`），
        //   以前每个回合各新建一份、都从「此刻的真实队列」起算 ⇒ 打进第 3 回合的黑球在 T4/T5 的模拟里根本不存在
        //   ⇒ 那些回合的激发/被动全按「只有她此刻那几颗球」算。
        BossOrbSim? orbSim = sharedOrbSim;
        try
        {
            if (orbSim != null) orbSim.BeginTurn();
            else
            {
                var pcs = boss.Shadow?.PlayerCombatState;
                if (pcs != null)
                {
                    orbSim = new BossOrbSim(boss.Creature, pcs.OrbQueue);
                    orbSim.BeginTurn();
                }
            }
        }
        catch { /* 忽略 */ }

        // ★★ v0.2.1434（用户 2026-12-19 第 6 / 9 / 11 / 15 / 17 条）：**本回合的能量 / 辉星账**。
        //   付不起的牌本回合不会被打出 ⇒ 不给它任何意图（以前照样算伤害）。
        var ledger = new TurnLedger
        {
            Energy = TurnEnergyOf(boss, turn),
            Stars = TurnStarsOf(boss),
        };
        // 当前回合：她此刻的真实能量 / 辉星才对（规划器用的就是 `pcs.Energy`）
        if (exact != null)
        {
            try
            {
                var pcs2 = boss.Shadow?.PlayerCombatState;
                if (pcs2 != null)
                {
                    ledger.Energy = Math.Max(0, pcs2.Energy);
                    ledger.Stars = Math.Max(0, pcs2.Stars);
                }
            }
            catch { /* 忽略 */ }
        }
        try { ledger.Kela = NinjaKela.ReadKela(boss.Shadow); } catch { ledger.Kela = -1; }
        try { ledger.WatcherCalm = WatcherCards.InCalm(boss.Shadow); } catch { ledger.WatcherCalm = false; }
        try { ledger.IvoryTile = BossScriptPlanner.HasIvoryTile(boss); } catch { ledger.IvoryTile = false; }
        try { ledger.Subroutine = BossScriptPlanner.HasPower<MegaCrit.Sts2.Core.Models.Powers.SubroutinePower>(boss); }
        catch { ledger.Subroutine = false; }
        try { ledger.Corruption = BossScriptPlanner.HasPower<MegaCrit.Sts2.Core.Models.Powers.CorruptionPower>(boss); }
        catch { ledger.Corruption = false; }

        // ★★ v0.2.1436：这一回合的「意图推演状态」（照规划器同名局部变量抄）
        var sim = NewSim(boss, ledger.Energy);
        var budgetTrace = new List<string>();      // ★ v0.2.1438 诊断：第 1 回合逐张牌的「能量账」
        int serpentTurnValue = 0, serpentTurnTriggers = 0;   // ★ v0.2.1442：群蛇形态（整回合合成一条）
        // ★ v0.2.1485：艾伦·沃克（嘉豪忍）的无来源伤害 —— 整回合合成一条 `6×N`
        int awTurnValue = 0, awTurnTriggers = 0;
        const string AlanWalkerEntry = "LEX_NINJA2_CARD_ALAN_WALKER";
        const int AlanWalkerValue = 6;
        bool isJiahao = boss is Monsters.NinjaJiahaoBoss;
        bool awSeenThisTurn = false;
        // 「以前的回合已经打过艾伦·沃克」⇒ 那层能力一直在 ⇒ 本回合每张牌都触发
        bool awPowerBeforeTurn = false;
        if (isJiahao && turnIndex > 0)
        {
            try
            {
                var allTurns = boss.Def?.ScriptForAct(boss.ActIndex)?.Turns;
                if (allTurns != null)
                {
                    for (int t = 0; t < turnIndex && t < allTurns.Count; t++)
                    {
                        if (AwPlayedInTurn(allTurns[t])) { awPowerBeforeTurn = true; break; }
                    }
                }
            }
            catch { awPowerBeforeTurn = false; }
        }
        // ★★ v0.2.1437：跨回合 buff（群蛇形态层数 / 姿态倍率）—— 现场值与剧本推演值取**较大**那个
        //   （推演从「此刻」的真值起算，所以两者同源不会互相翻倍）
        if (buffs != null)
        {
            try { sim.SerpentNow = Math.Max(sim.SerpentNow, buffs.Serpent); } catch { /* 忽略 */ }
            try { sim.PlannedStanceMul = Math.Max(sim.PlannedStanceMul, buffs.StanceMul); } catch { /* 忽略 */ }
            try { if (buffs.Corruption) ledger.Corruption = true; } catch { /* 忽略 */ }
            try { sim.HailstormStacks = Math.Max(sim.HailstormStacks, buffs.Hailstorm); } catch { /* 忽略 */ }
            try
            {
                sim.Calcify = Math.Max(sim.Calcify, buffs.Calcify);
                sim.Accuracy = Math.Max(sim.Accuracy, buffs.Accuracy);
                sim.Phantom = Math.Max(sim.Phantom, buffs.Phantom);
                sim.Thunder = Math.Max(sim.Thunder, buffs.Thunder);
                // ★★ v0.2.1510：跨回合**永久力量账**（可为负；本回合内新获得的临时力量在 `InTurnStrength`）
                //   走 `pendingRise` 这条通道（和规划器的「到出手前会涨的力量」同一条）——
                //   它**只加在普通攻击牌 / 小刀**上：奥斯提的牌（吃钙化）、充能球（吃集中）、
                //   无来源伤害（两样都不吃）都不会被加上。
                sim.Strength = buffs.Strength;
                sim.PendingRise = buffs.Strength;
                // ★★ v0.2.1513：**偏差认知**每回合掉的集中 —— 球模拟也要扣（充能球伤害吃集中）：
                //   以前集中只加不减 ⇒ 能力机的球伤 / 雷霆越往后越虚高。
                try
                {
                    if (orbSim != null && buffs.FocusDecay > 0) orbSim.ApplyFocusDecay(buffs.FocusDecay);
                }
                catch { /* 忽略 */ }
                // ★ v0.2.1447：烟囱跨回合（前面某回合打出来的能力，后面每回合都挂这条伤害）
                if (buffs.Smokestack > smStackThisTurn) smStackThisTurn = buffs.Smokestack;
                // ★★ v0.2.1552：砂忍「水之砂暴」的伤害基数 —— 用跨回合推演的沙壁（没有生物时是 0 + 剧本推演）
                try { if (buffs.SandWall >= 0) sim.SimSandWall = buffs.SandWall; } catch { /* 忽略 */ }
                // ★ v0.2.1455：君王之剑的跨回合「铸造 / 剑圣」—— 剑圣打出后，后面每一回合的君王之剑多打 1 次
                if (buffs.BladeDamage > sim.BladeDamage) sim.BladeDamage = buffs.BladeDamage;
                if (buffs.BladeHits > sim.BladeHits) sim.BladeHits = buffs.BladeHits;
                // ★ v0.2.1461：这一回合**开始时**的辉星（跨回合攒的）—— 彗星要 5 颗星才打得出来
                if (buffs.Stars > ledger.Stars) ledger.Stars = buffs.Stars;
            }
            catch { /* 忽略 */ }
        }
        try { sim.StormDiscards = StormDiscardsOf(boss, turn); } catch { sim.StormDiscards = 0; }

        // ★ v0.2.1444：图里的「钙化」推演值先清一次（上一次调用万一中途抛异常也不会漏下来）
        BossDamagePredictor.VirtualCalcifyBonus = 0;
        // ★★ v0.2.1652：这一格的**虚弱推演值**（上一回合结束时还留在手里的「疑虑」给的）与
        //   **状态牌张数推演值**（散射炮的段数）—— 两个都由 `ComputeTurnBuffs` 按剧本推。
        try { BossDamagePredictor.SimulatedSelfWeak = buffs?.Weak ?? 0; }
        catch { BossDamagePredictor.SimulatedSelfWeak = 0; }
        try { BossIntentBuilder.StatusCardsOverride = buffs?.StatusCards ?? -1; }
        catch { BossIntentBuilder.StatusCardsOverride = -1; }
        // ★ v0.2.1446：图构建期间，`IntentsFor` 不许再从 `boss.Plan` 里数「猛晃」的奥斯提攻击次数
        //   （图里自己按剧本顺序数过一遍了，双算会让段数多 1）。
        BossIntentBuilder.InGraphBuild = true;
        foreach (var sc in turn.Cards)
        {
            if (sc == null || sc.Card == null) continue;
            CardModel? card = null;
            bool playedHere = false;        // ★ v0.2.1434：这张牌本回合真的会打出（下面 try 里定）
            int echoPlayCountOut = 1;       // ★ v0.2.1436：这一张会不会被「回响形态」打两次
            try
            {
                card = ResolveCard(sc, boss);
                if (card == null) continue;
                // 进阶 / 恐惧 / 循环升级作用到剧本牌上（`PrepareTurn` 的同一条口径）
                if (upgradesThisTurn != null && !card.IsUpgraded)
                {
                    try
                    {
                        if (Array.IndexOf(upgradesThisTurn, sc.Card) >= 0) card.UpgradeInternal();
                    }
                    catch { /* 忽略 */ }
                }
                var before = statusCards;
                // ★★ v0.2.1434：这张牌本回合**真的会打出**吗？
                //   · 当前回合（`exact != null`）：以规划器 `boss.Plan` 的名单为准（它已经算过能量账）。
                //   · 其余回合：`WillBePlayed` + 我们自己那本能量账（和规划器同一套加减）。
                bool usedExact = false;
                bool consumedPlan = false;
                int xValue = 0;
                List<AbstractIntent>? displayIntents = null;
                if (exact != null)
                {
                    bool onPlan = playOrd < exactEntries.Count
                                  && MatchesPlanEntry(sc, card, boss, exactEntries[playOrd]);
                    playedHere = onPlan;
                    if (onPlan)
                    {
                        usedExact = true;
                        consumedPlan = true;
                        // 账照走（只为算 X 费牌的 X），不再做拦截
                        TrySpend(boss, sc, card, ledger, out xValue, out _);
                    }
                    else if (BurnedAutoPlayed(boss, turnIndex, sc))
                    {
                        // ★ v0.2.1435（用户 2026-12-19 第 11 条）：被烧掉后**回合结束会自动打出**的那张
                        //   （彼岸咆哮）不在 `Plan` 里，但确实会打出去 ⇒ 用手牌栏那份 `DisplayPlays` 意图。
                        playedHere = true;
                        displayIntents = DisplayIntentsOf(boss, card);
                        if (displayIntents == null) TrySpend(boss, sc, card, ledger, out xValue, out _);
                    }
                    else if (!WillBePlayed(sc, boss, turnIndex))
                    {
                        ApplySlyGain(sc, card, ledger);
                    }
                }
                else
                {
                    playedHere = WillBePlayed(sc, boss, turnIndex);
                    if (playedHere)
                    {
                        if (!TrySpend(boss, sc, card, ledger, out xValue, out string why))
                        {
                            playedHere = false;
                            string key = (boss.Def?.Key ?? "?") + "#" + boss.ActIndex + "/T" + (turnIndex + 1)
                                         + "/" + SafeEntryOf(card);
                            if (_budgetLogs.Count < 400 && _budgetLogs.Add(key))
                                Logger.Log($"[CharBoss] 意图状态机图：{key} 本回合**打不出**（{why}）⇒ 不给它意图");
                        }
                    }
                    else
                    {
                        // ★ v0.2.1460 诊断（用户：「**碎屑储的彗星**在意图状态机中不显示」）：
                        //   打出是哪一条被否掉（`WillBePlayed` 的四种 / 不可打出 / 被预见丢弃）。
                        try
                        {
                            string k3 = (boss.Def?.Key ?? "?") + "#" + boss.ActIndex + "/T" + (turnIndex + 1)
                                        + "/" + SafeEntryOf(card);
                            if (_budgetLogs.Count < 400 && _budgetLogs.Add("why/" + k3))
                                Logger.Log($"[CharBoss] 意图状态机图：{k3} 不算「会打出」" +
                                           $"（Hold={sc.HoldInstead} Discard={sc.DiscardInstead}/" +
                                           $"{sc.DiscardInsteadWhenMultiplayer}/{sc.DiscardInsteadSingleOnly} " +
                                           $"Burned={sc.Burned} DisplayOnly={sc.DisplayOnly}/{sc.AutoPlayed}）");
                        }
                        catch { /* 纯诊断 */ }
                        ApplySlyGain(sc, card, ledger);
                    }
                }
                // ★★ v0.2.1436：把规划器 `Plan` 那一整套「本回合累计」上下文按同一口径塞进 `IntentsFor`
                //   （临时力量 / 回合格挡 / 姿态倍率 / 群蛇形态 / 铸造 / 奥斯提生命 / 爪击 / 丢弃张数 / 回响重打…）
                string ent = SafeEntryOf(card);
                echoPlayCountOut = sim.EchoCardsLeft > 0 ? 2 : 1;
                // ★ v0.2.1501：忍机兵·烧油Machine —— 本回合第一张**真会打出**的科学忍具牌打两遍
                if (playedHere && sim.MachineArmed && Core.NinjaKela.IsScienceCard(card))
                {
                    sim.MachineArmed = false;
                    echoPlayCountOut = Math.Max(echoPlayCountOut, 2);
                }
                // ★★ v0.2.1524（用户 2026-12-20）：「多人组队」`TagTeamPower` —— 玩家身上那层 ⇒
                //   她的**下一张攻击牌**（AnyEnemy / AllEnemies）多打 `Amount` 次（打完即移除）。
                //   只在**当前这一格**（她马上要打的回合）生效，后面几回合那层早用掉了。
                if (playedHere && sim.TagTeamArmed && turnIndex == sim.TagTeamTurn
                    && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                {
                    sim.TagTeamArmed = false;
                    echoPlayCountOut += sim.TagTeamAmount;
                }
                if (budgetTrace.Count < 40)
                {
                    string tn2 = SafeEntryOf(card);
                    budgetTrace.Add($"{tn2}(费{ledger.LastCost}→余{ledger.Energy}" +
                                    (playedHere ? string.Empty : "/打不出") +
                                    (xValue > 0 ? $" X={xValue}" : string.Empty) + ")");
                }
                int echoPlayCount = echoPlayCountOut;
                int serpentHere = 0, serpentForMoon = -1;
                try
                {
                    int moonShivs = string.Equals(ent, "THE_MOON", StringComparison.Ordinal)
                        ? BossIntentBuilder.ShivsFrom(card) : 0;
                    if (moonShivs > 0)
                    {
                        echoPlayCount = Math.Max(echoPlayCount, 1) * (moonShivs + 1);
                        serpentForMoon = sim.SerpentNow + sim.SerpentSoFar;
                    }
                    int serpentGain = BossScriptPlanner.SerpentGainOf(card);
                    if (serpentGain > 0) sim.SerpentSoFar += serpentGain;
                    else serpentHere = sim.SerpentNow + sim.SerpentSoFar;
                }
                catch { serpentHere = 0; }
                int bodySlamBlock =
                    ent == "BODY_SLAM" ? sim.SimBlock
                    // ★★ v0.2.1448（用户第 17 条：「**罗汉手**变成了一把没有数字的小刀」）：
                    //   罗汉手的伤害 = 出手那一刻的格挡，而她的格挡**不止**「计划里前面那些牌给的」
                    //   （`sim.SimBlock`）—— 还有「忍术给的 6+敏捷」「啊木乃伊给的 4」这几笔，
                    //   手牌栏那边由 `NinjaPreviewBonus.LiveBlockBase` 现场算（见它的注释：
                    //   回合开始先清成 0 → 啊木乃伊 +7 → 花蕾克拉 木乃伊 +4 → 忍术 6+敏捷 1 → 18）。
                    //   图里只喂了 `sim.SimBlock`（对这只 Boss 恒为 0）⇒ 基数 0 ⇒ 整条攻势不画（= 之前
                    //   「一把没有数字的小刀」）。这里把 `LiveBlockBase` 那三项也并进来（plannedAdd 传 0，
                    //   计划那部分我们自己已经算在 `sim.SimBlock` 里了，不会双算）。
                    : ent == "LEX_NINJA2_CARD_MONK_HAND"
                        ? sim.SimBlock + NinjaBlockExtra(card, owner)
                    : ent == "LEX_NINJA2_CARD_WATER_SAND_STORM" ? sim.SimSandWall : -1;
                int extraDamage = 0, extraHitsSim = 0;
                try
                {
                    extraDamage =
                        (BossScriptPlanner.IsBlade(card) ? sim.BladeDamage : 0)
                        + (ent == "SUPERMASSIVE"
                            // ★ v0.2.1546（用户 2026-12-22）：「超质量体没有考虑他自己生成的牌的增伤」——
                            //   原版是**累计**（历史里 Creator == 她 的 CardGeneratedEntry 张数），
                            //   图里的副本 `Owner == null` ⇒ 那个乘数恒为 0；以前只补「本回合还剩几次印牌」。
                            //   现在走 `SimulatedGenerations`：历史已发生的 + 从当前格往后按剧本推的。
                            ? SimulatedGenerations(boss, turnIndex)
                              * Math.Max(1, (int)Math.Round(ReadVar(card, "ExtraDamage")))
                            : 0)
                        + (BossScriptPlanner.XtraOstyHpBonus(card) * sim.PlannedOstyHp)
                        + (ent == "CLAW" ? sim.ClawPending : 0);
                    extraHitsSim =
                        (BossScriptPlanner.IsBlade(card) ? sim.BladeHits : 0)
                        + BossScriptPlanner.HelixExtraHits(card, sim.EnergyAtStart - ledger.Energy)
                        + (ent == "RATTLE" ? sim.OstyAttacks : 0);
                }
                catch { /* 推演失败就按 0 算 */ }
                bool minionSummonHere = false;
                try { minionSummonHere = BossScriptPlanner.IsMinionSummonHere(card, boss, ref sim.PlannedMinions); }
                catch { minionSummonHere = false; }
                // ★ v0.2.1444：把这一回合的跨回合推演值喂进伤害计算
                // ★ v0.2.1510：跨回合**永久力量**（`sim.Strength`，可为负）也在下面那条 `strengthBonus` 里
                try
                {
                    BossDamagePredictor.VirtualCalcifyBonus = sim.Calcify;
                    if (orbSim != null) orbSim.VirtualThunder = sim.Thunder;
                }
                catch { /* 忽略 */ }
                // ★★ v0.2.1517：致死性 —— 本回合内打出它就从后面那张起算；本回合**第一张攻击牌**吃 +N%
                int lethalityForCard = 0;
                try
                {
                    if (playedHere && string.Equals(ent, "LETHALITY", StringComparison.Ordinal))
                    {
                        int p = (int)Math.Round(ReadVar(card, "Lethality"));
                        if (p <= 0) p = (int)Math.Round(ReadVar(card, "LethalityPower"));
                        if (p <= 0) p = 50;
                        lethalityHere = Math.Max(lethalityHere, p);
                    }
                    if (playedHere && !attackSeenThisTurn
                        && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                    {
                        attackSeenThisTurn = true;
                        lethalityForCard = lethalityHere;
                    }
                }
                catch { /* 纯推演 */ }
                try { BossIntentBuilder.PlannedLethalityPct = lethalityForCard; } catch { /* 忽略 */ }
                // ★★★ v0.2.1488（用户 2026-12-19：「**艾伦沃克的伤害呢？仅第一回合不显示**」）：
                //   `exact` 里装的是**规划器 `Plan` 的那份 intent 列表实例**（手牌栏也在读它）。
                //   下面「群蛇 / 艾伦·沃克整回合合并」会用 `ExtractSerpentRows` **把这行从列表里删掉**
                //   ⇒ 当前回合那份 plan 的艾伦·沃克 6 点被图**删没了** ⇒ 手牌栏里第 1 回合（只有当前回合走 exact）
                //   就再也看不到 6，其它回合是图自己新造的列表所以照常显示。
                //   ⇒ 这里**先拷一份**再交给图用，图怎么摘都不影响规划器 / 手牌栏那份。
                // ★★ v0.2.1547：预览建图（没有战斗历史）时，把「到这张牌为止她打完了多少张牌」喂给
                //   `CountOurBossPlays`（金斧这类 `CalculatedDamageVar` 的伤害倍率）。
                try
                {
                    // ⚠ `sim.Played`（本回合已经打出去的那几张）由 `GoldAxeDamage` 的 `pendingPlays`
                    //   再加一遍 ⇒ 这里只给「**以前的回合**打完的牌数」，不然本回合的会被算两遍。
                    BossDamagePredictor.PreviewBossPlaysOverride = PreviewNoCreature
                        ? Math.Max(0, PreviewPlaysBeforeTurn) : -1;
                }
                catch { /* 纯显示 */ }
                var intents = !playedHere
                    ? new List<AbstractIntent>()
                    : usedExact
                    ? new List<AbstractIntent>(exact![playOrd])
                    : displayIntents ?? SafeIntents(card, target, owner,
                        pendingDrop: sim.PendingDrop,
                        pendingRise: sim.PendingRise,
                        extraDamage: extraDamage,
                        bodySlamBlock: bodySlamBlock,
                        strengthBonus: sim.InTurnStrength + sim.PendingBruise,
                        stanceMul: sim.PlannedStanceMul,
                        pendingMarks: sim.PlannedMarks,
                        pendingAccuracy: sim.Accuracy,   // ★ v0.2.1444：精准（小刀 +N）
                        shivBonus: sim.Phantom,          // ★ v0.2.1444：幻影之刃（每回合第一把小刀 +N）
                        serpentDamage: 0,     // ★ v0.2.1442：整回合合成一条（见下面 `serpentTurnValue`）
                        playCount: echoPlayCount,
                        playsBeforeThisTurn: sim.Played,
                        discardsThisTurn: sim.DiscardsThisTurn,
                        shivOverride: ent == "STORM_OF_STEEL" ? sim.StormDiscards : 0,
                        minionSummon: minionSummonHere,
                        smokePerHit: smStackThisTurn,
                        smokeHits: Core.StatusBossMath.StatusCardsGenerated(card),
                        letterOpenerHit: Core.StatusBossMath.IsSkillForLetterOpener(card, skillsThisTurn) ? loDamage : 0,
                        pendingStatusCards: statusesThisTurn,
                        etherealBefore: etherealPlanned,
                        starHits: ent == "RADIATE" ? starsGainedThisTurn : -1,
                        xHits: IsXCost(card) ? BossScriptPlanner.XHitBonus(card, xValue) : 0,
                        // ★ v0.2.1430（用户 2026-12-19：「没有考虑**弹幕齐射**的段数，类似散射炮」）：
                        //   `Barrage` 的段数 = **她此刻场上充能球数**，由原版 `CalculatedHits` 乘子读
                        //   **真实球队列**算 —— `BossOrbSim` 的模拟没参与 ⇒ 图上拿到的是「此刻」的球数。
                        //   这里把「模拟到这张牌时的球数 − 此刻球数」的差补进 `extraHits`（`hits += extraHits`）。
                        //   ⚠ 只补正差：模拟后球变少（被激发）时 `extraHits` 会被 `Math.Max(0,…)` 夹掉，
                        //   那种回合仍会高估（下轮再改成直接覆盖 `hits`）。
                        extraHits: extraHitsSim + BarrageDelta(card, orbSim));
                try { BossIntentBuilder.PlannedLethalityPct = 0; } catch { /* 忽略 */ }
                if (consumedPlan) playOrd++;
                // ★★ v0.2.1442：群蛇形态——把这张牌下面那一行摘出来，整回合合成一条 `伤害×次数`
                if (playedHere)
                {
                    try
                    {
                        int serpVal = serpentForMoon >= 0 ? serpentForMoon : serpentHere;
                        if (serpVal > 0)
                        {
                            int capped = BossDamagePredictor.ExtraRowDamage(card, serpVal);
                            if (Core.BossIntentBuilder.RandomAimIsElsewhere(card)) capped = 0;
                            if (capped > 0)
                            {
                                serpentTurnValue = capped;
                                serpentTurnTriggers += usedExact
                                    ? ExtractSerpentRows(intents, capped, owner, target)
                                    : Math.Max(1, echoPlayCount);
                            }
                        }
                    }
                    catch { /* 纯显示 */ }
                }
                // ★★ v0.2.1485（用户 2026-12-19：「**让他的艾伦沃克的伤害像群蛇形态一样在意图状态机里叠成 6*x**」）：
                //   嘉豪忍的「艾伦·沃克」那 6 点**无来源**伤害（她每打一张牌都再打一次）以前是**一张牌挂一个 6**
                //   ⇒ 一回合能出现 6 个 6（图里一排红剑）。现在照群蛇形态那一套：把这一回合里所有的
                //   `SourcelessAttackIntent(6)` 摘出来，**整回合合成一条 `6×N`**（N = 本回合触发次数）。
                //   与本条重复的那一行由 `ExtractSerpentRows` 负责删除（它只认 `SourcelessAttackIntent`
                //   且单体伤害正好等于 6 ⇒ 不会误伤小刀 4/6、群蛇等别的攻势）。
                if (playedHere && isJiahao)
                {
                    try
                    {
                        // ★★ v0.2.1489（用户 2026-12-20「艾伦沃克的伤害呢？仅第一回合不显示」之后的对账）：
                        //   以前这里用 `BossIntentBuilder.AlanWalkerValueOf`（靠 `boss.Plan` 前瞻），
                        //   可**图里的 card 实例和 Plan 里那份不是同一个** ⇒ `ReferenceEquals` 认不出「走到自己」，
                        //   于是**艾伦·沃克之前**的牌也被算上了（T1 数成 6×5，实际只有 3 次）。
                        //   现在改成**按剧本顺序自己数**（确定、和实例无关）：
                        //     · 本回合**前面**已经打出过艾伦·沃克 ⇒ 这张牌触发；
                        //     · **这张牌自己**就是艾伦·沃克 ⇒ 触发（它本体也打 6）；
                        //     · **以前的回合**打过艾伦·沃克 ⇒ 那层能力一直在 ⇒ 每张牌都触发。
                        //   行照旧一律摘掉（不管算不算），免得图里又冒出单独的 6。
                        bool isAwCard = string.Equals(ent, AlanWalkerEntry, StringComparison.Ordinal);
                        int rows = ExtractSerpentRows(intents, AlanWalkerValue, owner, target);
                        bool active = isAwCard || awSeenThisTurn || awPowerBeforeTurn;
                        if (active)
                        {
                            awTurnValue = AlanWalkerValue;
                            awTurnTriggers += Math.Max(1, rows);
                        }
                        if (isAwCard) awSeenThisTurn = true;
                    }
                    catch { /* 纯显示 */ }
                }
                // 充能球（激发 / 生成）—— 照 `BossScriptPlanner` 同一套模拟，把球伤挂到这张牌底下
                // （**当前回合用的就是规划器那份**，球伤已经在里面了，再加就双份 ⇒ 跳过 AppendIntents，
                //   但 `Predict` 还是要跑：下面算「回合结束的球被动」要用它。）
                // ★ v0.2.1434：只模拟**真会打出**的牌 —— 打不出的牌不会激发球。
                if (orbSim != null && playedHere)
                {
                    try
                    {
                        int xE = xValue;
                        var evoke = orbSim.Predict(card, xE);
                        if (!usedExact)
                            BossOrbSim.AppendIntents(intents, evoke, 0,
                                Core.BossIntentBuilder.RandomAimIsElsewhere(card));
                    }
                    catch { /* 球模拟失败不影响别的图标 */ }
                }
                foreach (var it in intents)
                {
                    if (it == null) continue;
                    var type = it.IntentType;
                    if (type == IntentType.Attack)
                    {
                        // R5：每张攻击牌一个图标
                        // ⚠ 必须写全名：我们自己的命名空间里也有一个 `CharacterBosses.Core.AttackIntent`（同名）。
                        int hits = 1, dmg = 0;
                        try { hits = Math.Max(1, (it as MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent)?.Repeats ?? 1); } catch { hits = 1; }
                        try
                        {
                            if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent ai)
                            {
                                var targets = target != null ? new[] { target } : Array.Empty<Creature>();
                                dmg = owner != null ? ai.GetSingleDamage(targets, owner) : 0;
                            }
                        }
                        catch { dmg = 0; }
                        // ★★ v0.2.1547：预览里没有 `owner`（她的生物）⇒ `GetSingleDamage` 那条路一律 0，
                        //   而「金斧」这种**活算意图**（`LiveDelegateSingleAttackIntent`：每帧调委托现算）
                        //   的数字只在委托里 ⇒ 图上只剩一把没数字的红剑（用户 2026-12-22：「金斧没修好」）。
                        //   这里在预览模式下直接拿空目标 / 空 owner 去问一次（委托内部自己兜底）。
                        if (dmg <= 0 && PreviewNoCreature)
                        {
                            var none = Array.Empty<Creature>();
                            // ⚠ 先问 `GetTotalDamage`：原版 `AttackIntent.GetSingleDamage` 会走
                            //   `Hook.ModifyDamage(... owner.CombatState ...)`，owner 是 null 会**直接抛**，
                            //   以前两条写在同一个 try 里 ⇒ 后面这条永远轮不到（用户 2026-12-22：
                            //   「灾厄和奥斯提的攻势怎么都没有数字」——其实 intent 里数字是有的：6 / 13 / 21 / 10）。
                            try
                            {
                                if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent aiT && hits > 0)
                                {
                                    int tot = aiT.GetTotalDamage(none, null!);
                                    if (tot > 0) dmg = Math.Max(1, tot / hits);
                                }
                            }
                            catch { /* 忽略 */ }
                            if (dmg <= 0)
                            {
                                try
                                {
                                    if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent aiP)
                                        dmg = Math.Max(0, aiP.GetSingleDamage(none, null!));
                                }
                                catch { /* 预览：真算不出来就不显示数字 */ }
                            }
                        }
                        // ★★ v0.2.1547：「金斧」在预览里连活算委托那条路也走不通（`ViewDamage` 要目标，
                        //   预览没有目标 ⇒ 仍然 0）。这里直接按我们自己那条公式算：
                        //   （Base+Extra）×（**她打完的牌数**）—— 历史数由 `PreviewBossPlaysOverride` 按剧本推。
                        if (dmg <= 0 && PreviewNoCreature
                            && string.Equals(SafeEntryOf(card), "GOLD_AXE", StringComparison.Ordinal))
                        {
                            try
                            {
                                int goldPlays = Math.Max(0, sim.Played);
                                int gold = BossDamagePredictor.GoldAxeDamage(card, goldPlays);
                                if (gold > 0) dmg = gold;
                            }
                            catch { /* 忽略 */ }
                        }
                        if (dmg <= 0) dmg = (int)Math.Round(ReadVar(card, "Damage"));
                        // ★ v0.2.1438 诊断：**多段但每段 ≤ 1 点** ⇒ 一定是我们取数取错了
                        //   （用户第 8 条：「月亮那个 1×10 是错的（小刀伤害 4、升级 6）」）。
                        //   把小刀 / 群蛇这类「活算」意图（`Live*AttackIntent` 走委托）的类型与两种取数都打出来。
                        if (hits > 1 && dmg <= 1 && _suspiciousLogs < 80)
                        {
                            _suspiciousLogs++;
                            int total2 = 0;
                            try
                            {
                                var ts2 = target != null ? new[] { target } : Array.Empty<Creature>();
                                if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent a2 && owner != null)
                                    total2 = a2.GetTotalDamage(ts2, owner);
                            }
                            catch { total2 = -1; }
                            Logger.Log($"[CharBoss] ⚠ 图攻势数值可疑：{boss.Def?.Key}#{boss.ActIndex}" +
                                       $"/T{turnIndex + 1}/{SafeEntryOf(card)} {it.GetType().Name}" +
                                       $" single={dmg} total={total2} repeats={hits}");
                        }
                        // ★★ v0.2.1440（用户第 8 条）：**活算意图只能信 `GetTotalDamage`**
                        //   （小刀 / 群蛇这类 `Live*AttackIntent` 的每段伤害是渲染时才调委托算的，
                        //    `GetSingleDamage` 那条路拿到的是 1 ⇒ 图上写成 `1×10`）。这里用
                        //   `总伤害 ÷ 段数` 再校一次，取较大的那个。
                        try
                        {
                            if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent ai3
                                && owner != null && hits >= 1)
                            {
                                var ts3 = target != null ? new[] { target } : Array.Empty<Creature>();
                                int total3 = ai3.GetTotalDamage(ts3, owner);
                                int per = total3 / Math.Max(1, hits);
                                // ★★ v0.2.1510：**活算意图（`Live*AttackIntent`）以它为准，高也好低也好**。
                                //   以前只在 `per > dmg` 时才采用 ⇒ 跨回合力量账为**负**时
                                //   （「友谊」失去力量 ⇒ `pendingRise` = −1），上面那条
                                //   `ReadVar(card,"Damage")` 兜底抓到的旧牌面值（根除 11）反而赢，
                                //   于是 X 费的「根除」怎么都掉不下来（日志实证：
                                //   `图攻势明细 …/T3/ERADICATE 值=11×3 … rise=-1`）。
                                bool liveCalc = it.GetType().Name.StartsWith("Live", StringComparison.Ordinal);
                                if (per > 0 && (liveCalc || per > dmg)) dmg = per;
                            }
                        }
                        catch { /* 忽略 */ }
                        // ★★ v0.2.1510（用户 2026-12-20 改口径）：
                        //   以前（v0.2.1442）这里会把她的**永久力量**从图和数值里减掉
                        //   （当时的规则是「不算永久力量 / 永久集中」，起因是塔罗愚的贤者之石 +1）。
                        //   用户现在明确要反过来：**永久力量和集中都要算进意图状态机**——
                        //   「原版 boss 一般战斗开始就处在循环开始，而角色 boss 分启动和循环两段，
                        //     导致越往后的意图伤害被低估得越严重，玩家会被信息差骗到」。
                        //   ⇒ 这一段减法**删掉**；她此刻真实的力量 / 集中本来就该显示在图上。
                        //   （"还没到账"的那部分由 `TurnBuffs.Strength` → `pendingRise` 补，见上面那条注释。）
                        // ★ v0.2.1442 诊断（用户：「为什么塔罗愚的所有伤害数值都错误的大了 1？」）：
                        //   把这条攻势数值的每个加数都打出来，一眼看出是哪个 knob 多给了 1。
                        if (_attackLogs < 120
                            && (hits > 1 || string.Equals(boss.Def?.Key, "FOOL_BOSS", StringComparison.Ordinal)))
                        {
                            _attackLogs++;
                            Logger.Log($"[CharBoss] 图攻势明细 {boss.Def?.Key}#{boss.ActIndex}/T{turnIndex + 1}" +
                                       $"/{SafeEntryOf(card)} {it.GetType().Name} 值={dmg}×{hits}" +
                                       $" 牌面={ReadVar(card, "Damage")} 临时力量={sim.InTurnStrength}" +
                                       $" 瘀伤={sim.PendingBruise} 额外伤害={extraDamage} 额外段={extraHitsSim}" +
                                       $" 奥斯提攻击过={sim.OstyAttacks}" +
                                       $" drop={sim.PendingDrop} rise={sim.PendingRise} 姿态×{sim.PlannedStanceMul}");
                        }
                        // ★★ v0.2.1433（用户 2026-12-19 截图：「意图状态机界面里无来源伤害是有两把短剑」）：
                        //   `Icon.ImageResourcePath` 在 Intent Graph 里是**叠在原版图标上的附加图**
                        //   （`DrawIcon` 先画按 IntentType 的原版图标，再 `TryDrawDetailedIconIntent` 画这张），
                        //   **替换不了** ⇒ 那一格变成「原版攻势短剑 + 我们的图（里面又是一把匕首+徽章）」=两把短剑。
                        //   所以图里**不再填 ImagePath**，回原版攻势图标（一格一个，干净）；
                        //   手牌栏那边仍然是「剑 + 为你而死徽章 + 红斜杠」那个图标（`GetAnimation`/`IntentAnimData`）。
                        // ★ v0.2.1549 诊断：预览里还是量不出数字的攻势，把牌名 / 变量 / 各条取值打出来
                        if (dmg <= 0 && PreviewNoCreature && _previewNoDmgLogs < 40)
                        {
                            _previewNoDmgLogs++;
                            string varNames = "?";
                            try
                            {
                                var keys = new List<string>();
                                foreach (var kv in card.DynamicVars) keys.Add(kv.Key + "=" + kv.Value?.BaseValue);
                                varNames = string.Join(",", keys);
                            }
                            catch { varNames = "?"; }
                            int totalProbe = -1;
                            try
                            {
                                if (it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent aiD)
                                    totalProbe = aiD.GetTotalDamage(Array.Empty<Creature>(), null!);
                            }
                            catch { totalProbe = -2; }
                            Logger.Log($"[CharBoss] 悬停预览：{SafeEntryOf(card)}（T{turnIndex + 1}）的攻势量不出数字" +
                                       $"（intent={it.GetType().Name} Repeats={hits} 牌面={ReadVar(card, "Damage")} " +
                                       $"Hit={BossDamagePredictor.HitDamage(card, null)} intent总伤={totalProbe} 变量[{varNames}]）");
                        }
                        string srcImg = null;
                        specs.Add(new IconSpec
                        {
                            Type = IntentType.Attack,
                            Value = dmg > 0 ? dmg : null,
                            Times = hits,
                            ImagePath = srcImg,
                        });
                        continue;
                    }
                    // ★★ v0.2.1483：R8「给牌」（继承 `StatusIntent`，所以必须在 `StatusCard` 那条**之前**判）
                    if (it is GiveCardsIntent give)
                    {
                        hasGiveCards = true;
                        giveCards += Math.Max(1, give.Cards);
                        continue;
                    }
                    if (type == IntentType.StatusCard)
                    {
                        // R3：塞状态牌 —— 累加张数，整个回合只出一个
                        hasStatus = true;
                        // 优先用意图自己带的张数（`StatusIntent.CardCount`，和原版行一致）；
                        // 取不到再退回卡面的 `Cards` 变量，最后才按 1 张。
                        int n = 0;
                        try
                        {
                            n = (it as MegaCrit.Sts2.Core.MonsterMoves.Intents.StatusIntent)?.CardCount ?? 0;
                        }
                        catch { n = 0; }
                        if (n <= 0) n = Math.Max(1, StatusCountOf(card));
                        statusCards += n;
                        continue;
                    }
                    // R2：其余同类只留一个（Debuff 与 StatusCard 天然分开 ⇒ R4 满足）
                    if (seenNonAttack.Add(type))
                    {
                        specs.Add(new IconSpec { Type = type, Value = null, Times = 1 });
                    }
                }
                if (statusCards == before) { /* 没有塞牌 */ }
            }
            catch { /* 单张牌算不出来就跳过 */ }

            // 照 `BossScriptPlanner` 顺序累计（必须放在上面算完意图之后，和规划器一致）
            // ★ v0.2.1434：**打不出的牌不参与累计** —— 规划器付不起就 `continue`，
            //   它既不扣费也不产生「本回合累计」（状态牌 / 技能牌 / 虚无牌 / 辉星 / 烟囱）。
            if (!playedHere) continue;
            try
            {
                statusesThisTurn += Core.StatusBossMath.StatusCardsGenerated(card);
                if (Core.StatusBossMath.IsSkill(card))
                {
                    // ★ v0.2.1649：开信刀对账诊断（图的「第几张技能牌」vs 遗物真实计数）
                    try { Core.StatusBossMath.NoteLetterOpenerCounted(boss, "图", turnIndex + 1, card, skillsThisTurn); }
                    catch { /* 纯诊断 */ }
                    skillsThisTurn++;
                }
                // 虚无牌 / 本回合获得的辉星（照 `BossScriptPlanner` :866-875 / :1001-1005）
                try
                {
                    if (card.Keywords != null
                        && card.Keywords.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Ethereal))
                        etherealPlanned++;
                }
                catch { /* 忽略 */ }
                try
                {
                    int gained = Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")))
                                 + Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
                    starsGainedThisTurn += gained;
                }
                catch { /* 忽略 */ }
                // ★ v0.2.1434：能量记账已交给 `TrySpend` 那本真账（原来这里自己粗扣一份，X 费的 X 也是它给的）
                // ★★ v0.2.1436：把「这张牌打完之后的推演状态」往前推一格（照规划器同一顺序）
                try { AdvanceSim(sim, boss, card, echoPlayCountOut); } catch { /* 纯推演 */ }
                if (smStackThisTurn <= 0 && Core.StatusBossMath.IsSmokestackCard(card))
                    smStackThisTurn = Core.StatusBossMath.CardSmokestackDamage(card);
            }
            catch { /* 纯显示 */ }
        }
        // ★★ v0.2.1444（用户第 9 条：「这类的遗物伤害（**开信刀 / 水银沙漏 / 抱抱先生 / 遗忘之魂 / 招架盾**）
        //   都要用「无来源攻势」新意图」）：
        //   手牌栏那两排「独立意图」（最左列 + 回合结束那一排）里的**不靠牌**的伤害，图里以前一条都没有。
        //   这里按同一批函数算一遍（水银沙漏 / 抱抱先生 / 塔罗愚的滚石）。
        try
        {
            int extras = TurnSourcelessExtras(boss, turnIndex, exact != null);
            if (extras > 0)
                specs.Add(new IconSpec
                {
                    Type = IntentType.Attack, Value = extras, Times = 1,
                    Sourceless = true,     // ★ v0.2.1489：这些本来就是「无来源伤害」
                });
        }
        catch { /* 纯显示 */ }
        // ★★ v0.2.1552（用户 2026-12-22：「**欧米伽观意图状态机中没有显示欧米伽和点穴的伤害**」）：
        //   欧米伽（`OmegaPower`）是她**回合结束**对所有敌人打的那一条（无来源伤害）——
        //   以前图里一条都没有（那条意图的造法某次清理时丢了）。这里照「群蛇形态 / 艾伦·沃克」那套
        //   在回合末尾单独补一个图标，数值来自 `TurnBuffs.OmegaDamage`（按剧本推）。
        try
        {
            int omegaHere = buffs?.OmegaDamage ?? 0;
            if (omegaHere > 0)
                specs.Add(new IconSpec
                {
                    Type = IntentType.Attack, Value = omegaHere, Times = 1,
                    Sourceless = true,     // 欧米伽是无来源伤害（特殊效果说明里就这么写）
                });
        }
        catch { /* 纯显示 */ }
        // ★★ v0.2.1442（用户 2026-12-19：「同一个能力造成的伤害应该写成多段，而不是那一大堆 5」）：
        //   「群蛇形态」的伤害**整回合合成一条** `伤害×触发次数`，不再每张牌下面各挂一个 5。
        if (serpentTurnTriggers > 0 && serpentTurnValue > 0)
            specs.Add(new IconSpec
            {
                Type = IntentType.Attack,
                Value = serpentTurnValue,
                Times = Math.Max(1, serpentTurnTriggers),
                Sourceless = true,     // ★ v0.2.1489：群蛇形态是无来源伤害
            });
        // ★★ v0.2.1485（用户 2026-12-19：「让他的艾伦沃克的伤害像群蛇形态一样在意图状态机里叠成 6*x」）：
        //   嘉豪忍「艾伦·沃克」的无来源伤害同样是**整回合合成一条** `6×N`（不再一张牌挂一个 6）。
        if (awTurnTriggers > 0 && awTurnValue > 0)
            specs.Add(new IconSpec
            {
                Type = IntentType.Attack,
                Value = awTurnValue,
                Times = Math.Max(1, awTurnTriggers),
                Sourceless = true,     // ★ v0.2.1489：艾伦·沃克那 6 点是无来源伤害
            });
        // ★ v0.2.1438 诊断：逐张「能量账」打一行（★ v0.2.1445：**每个回合**都打，不再只打 T1）
        if (budgetTrace.Count > 0)
        {
            string key = (boss.Def?.Key ?? "?") + "#" + boss.ActIndex;
            // ★ v0.2.1446：同一幕多只 Boss 共用 `Def.Key`（两只亡灵契约师都是 `NECROBINDER_BOSS`）
            //   ⇒ 能量账 tag 也带上变体指纹，否则第二只的账会被第一只占掉。
            try
            {
                var ft = turn?.Cards != null && turn.Cards.Count > 0
                    ? EntryOfScriptType(turn.Cards[0]?.Card) : string.Empty;
                if (ft.Length > 0) key += ":" + ft;
            }
            catch { /* 忽略 */ }
            if (_budgetLogs.Count < 400 && _budgetLogs.Add("trace/" + key + "/T" + (turnIndex + 1)))
                Logger.Log($"[CharBoss] 图能量账 {key}/T{turnIndex + 1}：起始 费{TurnEnergyOf(boss, turn)}" +
                           $"/星{TurnStarsOf(boss)} 腐化={ledger.Corruption} 蕾克拉={ledger.Kela} ⇒ " +
                           string.Join(" → ", budgetTrace));
        }
        // ★ v0.2.1426（用户 2026-12-19：「没显示这 4 点」——那 4 点是**回合结束的充能球被动**）：
        //   球被动不在任何一张牌下面（原版画在手牌栏的「独立意图」行）⇒ 图里那一回合单独补一个图标。
        if (orbSim != null)
        {
            try
            {
                // ★★ v0.2.1442（用户第 1 / 2 / 5 / 7 条）：球被动改走 `BossOrbSim.EndOfTurnPassive` ——
                //   和手牌栏那条「充能球被动」同一口径（模拟新建的球不再被当成 0、**镀金缆线**翻倍、
                //   本回合投射的集中算进来、玻璃球被动单独一条）。
                bool cables = false;
                try { cables = BossScriptPlanner.HasRelicOf(boss, "GOLD_PLATED_CABLES"); }
                catch { cables = false; }
                int bonusFocus = 0;
                try
                {
                    // 特殊效果「彩虹」：第 3 / 8 回合她生成够 5 颗球 ⇒ 回合结束的球被动按 +1 集中算
                    //（和 `BossHandPanel.OrbPassiveDamageCore` 同一条口径）
                    if (boss.Creature?.GetPower<CharacterBosses.Powers.BossRainbowPower>() != null
                        && (turnIndex + 1 == 3 || turnIndex + 1 == 8))
                        bonusFocus = 1;
                }
                catch { bonusFocus = 0; }
                // ★ v0.2.1448 诊断（用户第 3 条：「黑球被激发的伤害没显示（黑球激发伤害固定写 6）」）：
                //   把这回合模拟结束时队列里还剩哪些球打出来，方便判断「黑球到底有没有被激发」。
                if (_orbLogs < 80)
                {
                    _orbLogs++;
                    var names = new List<string>();
                    foreach (var orb in orbSim.RemainingOrbs)
                    {
                        string nm = "?";
                        try { nm = orb?.GetType().Name ?? "null"; } catch { nm = "?"; }
                        int pv = 0;
                        try { pv = (int)Math.Round((double)orb!.PassiveVal); } catch { pv = 0; }
                        int ev = 0;
                        try { ev = BossOrbMath.EvokeDamageOf(orb, 0); } catch { ev = 0; }
                        names.Add($"{nm}(被动{pv}/激发{ev})");
                    }
                    Logger.Log($"[CharBoss] 图球模拟 {boss.Def?.Key}#{boss.ActIndex}/T{turnIndex + 1}：" +
                               $"结束队列 {orbSim.RemainingOrbs.Count} 颗 [{string.Join(", ", names)}]" +
                               $" 本回合激发 {orbSim.Evoked.Count} 颗 缆线={cables} 集中补={bonusFocus}");
                }
                var (passiveSingle, passiveAoe) = orbSim.EndOfTurnPassive(cables, bonusFocus);
                // ★ v0.2.1550 诊断（用户 2026-12-22：「电球机的伤害后面真有这么离谱吗？你是把已经激发的球的
                //   被动也算上了吗？」）：把「回合结束球被动」这一条单独打出来（还剩几颗 / 集中多少 / 结果）。
                if (_orbLogs < 80)
                    Logger.Log($"[CharBoss] 图球被动 {boss.Def?.Key}#{boss.ActIndex}/T{turnIndex + 1}：" +
                               $"剩 {orbSim.RemainingOrbs.Count} 颗 " +
                               $"集中={orbSim.FocusNow}（永久 {orbSim.FocusParts.Permanent} + " +
                               $"本回合临时 {orbSim.FocusParts.Temporary}）" +
                               $"⇒ 单体 {passiveSingle} / 群攻 {passiveAoe}" +
                               $"（已激发的不算在内：激发时会从队列里移走）");
                if (passiveAoe > 0)
                    specs.Add(new IconSpec { Type = IntentType.Attack, Value = passiveAoe, Times = 1 });
                if (passiveSingle > 0)
                    specs.Add(new IconSpec { Type = IntentType.Attack, Value = passiveSingle, Times = 1 });

                // ★ v0.2.1428（用户 2026-12-19：「意图似乎没考虑**冰雹风暴**…这些条件攻击能力的伤害」）：
                //   冰雹风暴（`HailstormPower`）也是**回合结束**那一下、不在任何一张牌下面
                //   （原版画在「独立意图」行）⇒ 和球被动一样，这一回合单独补一个图标。
                //   条件照 `BossHandPanel.HailstormDamage`：有冰球才打，伤害 = 层数。
                try
                {
                    var hp = owner?.GetPower<MegaCrit.Sts2.Core.Models.Powers.HailstormPower>();
                    int hs = hp == null ? 0 : (int)Math.Round((double)hp.Amount);
                    // ★ v0.2.1442（用户第 1 条）：跨回合 + 本回合累计的层数（现场值和推演值取大的那个）
                    hs = Math.Max(hs, sim.HailstormStacks) + sim.HailstormThisTurn;
                    if (hs > 0)
                    {
                        int frost = 0;
                        foreach (var orb in orbSim.RemainingOrbs)
                            if (orb is MegaCrit.Sts2.Core.Models.Orbs.FrostOrb) frost++;
                        if (frost > 0)
                            specs.Add(new IconSpec { Type = IntentType.Attack, Value = hs, Times = 1 });
                    }
                }
                catch { /* 纯显示 */ }
            }
            catch { /* 纯显示 */ }
        }
        if (hasStatus)
        {
            specs.Insert(0, new IconSpec
            {
                Type = IntentType.StatusCard,
                Value = Math.Max(1, statusCards),
                Times = 1,
            });
        }
        // ★★ v0.2.1483（用户 2026-12-19）：R8「给牌」—— 和「塞状态牌」**同一个位置、同一个数字位置**，
        //   只是图标换成**去掉紫焰的白卡**（`GiveCardsIcon.Path`，由下面 `DrawNormalIconPrefix` 画上去）。
        if (hasGiveCards)
        {
            specs.Insert(0, new IconSpec
            {
                Type = IntentType.StatusCard,
                Value = Math.Max(1, giveCards),
                Times = 1,
                GiveCards = true,
            });
        }
        // ★ v0.2.1444：推演值用完必须清掉（否则实战预览会跟着多吃一份钙化 / 雷霆）
        BossDamagePredictor.VirtualCalcifyBonus = 0;
        // ★★ v0.2.1652：虚弱推演值 / 状态牌推演值同样必须清掉（否则实战预览会白吃一层虚弱 / 数错段数）
        BossDamagePredictor.SimulatedSelfWeak = 0;
        BossIntentBuilder.StatusCardsOverride = -1;
        if (orbSim != null) orbSim.VirtualThunder = 0;
        BossIntentBuilder.InGraphBuild = false;      // ★ v0.2.1446
        return specs;
    }

    // ── 本回合的「能量 / 辉星账」（v0.2.1434）───────────────────────────────
    /// <summary>
    /// 一回合的能量 / 辉星账本 —— 照 <c>BossScriptPlanner.Plan</c> 的**同一套记账**走一遍。
    ///
    /// ★★ v0.2.1434（用户 2026-12-19 第 6 / 9 / 11 / 15 / 17 条）：
    ///   「第 1 回合不打的散射炮、根除也被算了伤害」「愤怒战被烧掉的牌也算了伤害」
    ///   「巨石战不出的巨石也被算了」「血骨战图里一堆没有数值的小刀」「手忍的罗汉手变没数字的小刀」——
    ///   根因是**图里完全不看能量账**：规划器付不起就 `continue`（`BossScriptPlanner.cs:576`），
    ///   那张牌本回合**根本不会被打出**，当然也不该有攻势意图。
    /// </summary>
    private sealed class TurnLedger
    {
        internal int Energy;
        internal int Stars;
        internal int Kela = -1;
        internal int AttacksPlanned;
        internal bool OstyAttacked;
        internal bool WatcherCalm;
        internal bool IvoryTile;
        internal bool Subroutine;

        /// <summary>
        /// 腐化（<c>CorruptionPower</c>）：**技能牌耗能变 0**。
        /// 原版靠 `ModifyEnergyCostInCombat` 改的是**真实手牌**的费用，而图里那份是
        /// `canonical.ToMutable()` 的干净副本 ⇒ 读到的还是原费（1 费防御被当成 1 费）⇒
        /// 巨石战第 4 回合的「彼岸咆哮（3 费）」被误判成费不够、整张丢掉。这里自己补上这条规则。
        /// </summary>
        internal bool Corruption;

        /// <summary>上一张牌实际记了多少费（诊断用）。</summary>
        internal int LastCost;
    }

    /// <summary>这一回合她有多少能量（`turn.Energy` = 0 表示「不覆盖」，要用 `EnergyForAct`）。</summary>
    private static int TurnEnergyOf(CharBossMonster boss, BossTurn? turn)
    {
        try
        {
            int declared;
            if (turn != null)
            {
                if (turn.ForceZeroEnergy) return 0;
                declared = turn.Energy > 0
                    ? turn.Energy
                    : Math.Max(0, boss?.Def?.EnergyForAct(boss.ActIndex) ?? 3);
            }
            else
            {
                var def = boss?.Def;
                declared = def != null ? Math.Max(0, def.EnergyForAct(boss!.ActIndex)) : 3;
            }
            // ★★ v0.2.1450：**撤掉 v0.2.1446 的 "MaxEnergy 封顶"** —— 它被实机证伪了。
            //   用户第 13 条说「根除初始段数多 1（怀疑误以为基础能量是 3）」，我据此按 `pcs.MaxEnergy`（= 2）
            //   给剧本声明的能量封了顶，于是根除从 11×3 变成 11×2。
            //   但真实规划器的日志写着：
            //     `剧本第 3 回合: 打 [CALCIFY,ERADICATE,DEFY] 跳过 [CLEANSE(仅显示意图)] 余费=0`
            //   算一遍就知道只有 **X=3** 才可能：3 −1(钙化) = 2 → +1(附魔播种) = 3 → 根除吃光 = 0
            //   → 象牙麻将牌（耗能 ≥3 回 1 费）= 1 → 违逆 1 = 0 ✓。
            //   （X=2 的话违逆那 1 费根本出不来。）
            //   ⇒ 她这一回合真的是 3 费，**剧本声明的能量就是对的**，图按声明值算才对。
            return Math.Max(0, declared);
        }
        catch { /* 忽略 */ }
        return 3;
    }

    private static int _energyClampLogs;

    /// <summary>她此刻身上的辉星（不是当前回合时只能拿「现在的」，是个近似 —— 与其它非当前回合口径一致）。</summary>
    private static int TurnStarsOf(CharBossMonster boss)
    {
        try
        {
            var pcs = boss?.Shadow?.PlayerCombatState;
            if (pcs != null) return Math.Max(0, pcs.Stars);
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 这张剧本牌本回合**付不付得起**（照 `BossScriptPlanner.Plan` :528-582 的同一套加减）。
    /// 付得起就把账往前推（扣费 / 结算这张牌自己给的能量与辉星 / 蕾克拉 / 踩踏与重压的计数），
    /// 返回 true；付不起返回 false 且**账一分不动**（和规划器 `continue` 一致：那张牌不打）。
    /// </summary>
    private static bool TrySpend(CharBossMonster boss, ScriptCard sc, CardModel card,
        TurnLedger ledger, out int xValue, out string why)
    {
        xValue = 0;
        why = string.Empty;
        try
        {
            // ★★ v0.2.1453（用户 2026-12-19 亲口：「第三回合**吸引仇恨の耗能被书签降至了 0**，所以都能打」）：
            //   剧本里「本回合实际费用」有两种写法：`CostOverride`（全程）和 **`CostThisTurn`**（只本回合）。
            //   规划器手上是**真实手牌**（剧本已经把 `CostThisTurn` 写进 `EnergyCost`），所以 `CostOf` 读到的是改过的费；
            //   图里是 `ToMutable()` 的干净副本 ⇒ 读到的是原费（吸引仇恨 2 费）⇒ 把 0 费那一步算成 2 费、
            //   费被吃光 ⇒ 后面的「友谊 / 出击」被误判成打不出（用户第 13 条「让出击要显示最低伤害 7」就卡在这）。
            int cost = sc.CostOverride >= 0 ? sc.CostOverride
                     : sc.CostThisTurn >= 0 ? sc.CostThisTurn
                     : BossPlanner.CostOf(card);
            if (sc.StampedePlay) cost = 0;                      // 惊逃打出的那张不花能量
            if (SafeEntryOf(card) == "STOMP" && ledger.AttacksPlanned > 0)
                cost = Math.Max(0, cost - ledger.AttacksPlanned);
            if (BossScriptPlanner.CostsNothingWithOsty(card) && ledger.OstyAttacked) cost = 0;
            bool xCost = IsXCost(card);
            if (xCost || sc.SpendsAllEnergy) cost = Math.Max(0, ledger.Energy);
            bool starX = false;
            try { starX = BossScriptPlanner.IsStarXCost(card); } catch { starX = false; }
            int starCost = starX ? Math.Max(0, ledger.Stars) : BossPlanner.StarCostOf(card);
            if (!xCost && !sc.SpendsAllEnergy)
            {
                // 「预借时间」：本回合所有牌耗能 +N
                int borrowed = CharacterBosses.Patches.ArenaBorrowedTimeAdaptPatch.ExtraCostFor(boss.Creature);
                if (borrowed > 0) cost += borrowed;
            }
            // 「科学忍具」：费用 = 原费 − 当前蕾克拉
            if (ledger.Kela > 0 && NinjaKela.IsScienceCard(card))
                cost = Math.Max(0, cost - ledger.Kela);
            // 腐化：技能牌耗能 0（图里那份是干净副本，读不到原版对手牌的费用修改）
            try
            {
                if (cost > 0 && ledger.Corruption
                    && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill)
                    cost = 0;
            }
            catch { /* 忽略 */ }
            if (cost > ledger.Energy || starCost > ledger.Stars)
            {
                why = $"费 {cost}>{ledger.Energy} / 星 {starCost}>{ledger.Stars}";
                ledger.LastCost = cost;
                return false;
            }
            // ★ v0.2.1582：**不许再强行抬到 1** —— 能量被前面的牌（完美打击那种「花光全部能量」的）
            //   花光时，X 费牌出手那一刻 X 就是 0（`ResolveEnergyXValue()` 返回 0 ⇒ 0 段、0 伤害）。
            //   以前 `Math.Max(1, …)` 会把它画成至少 1 段（用户截图：根除 15×3 其实打不出来）。
            if (xCost) xValue = Math.Max(0, ledger.Energy);
            ledger.LastCost = cost;

            ledger.Energy -= cost;
            ledger.Stars -= starCost;
            // 这张牌自己给的能量 / 辉星（拖延 / 汇流那种「下回合才到账」的不算）
            int gainedStars = Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")))
                              + Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
            try { if (BossScriptPlanner.DeferredStarCard(card)) gainedStars = 0; } catch { /* 忽略 */ }
            ledger.Stars += gainedStars;
            try
            {
                if (!BossScriptPlanner.DeferredEnergyCard(card))
                    ledger.Energy += Math.Max(0, (int)Math.Round(ReadVar(card, "Energy")));
            }
            catch { /* 忽略 */ }
            if (sc.SpendsAllEnergy) ledger.Energy = 0;
            // ★★ v0.2.1533（黑球机重做）：双倍能量翻倍 + 分离击杀双尾鼠 +3
            //   （超临界态那 +4 由上面那条通用的 `ReadVar(card,"Energy")` 自动算进）
            try
            {
                string e2 = SafeEntryOf(card);
                if (string.Equals(e2, "DOUBLE_ENERGY", StringComparison.Ordinal))
                {
                    ledger.Energy = Math.Max(0, ledger.Energy) * 2;
                }
                else if (string.Equals(e2, "SUNDER", StringComparison.Ordinal))
                {
                    // ★ v0.2.1623：原来只看「场上有活着的双尾鼠」就 +3，与 `BossScriptPlanner` 的口径
                    //   （`WouldSunderKillPetRat`：伤害 − 玩家格挡 ≥ 老鼠血量）**不一致** ⇒ 意图状态机里
                    //   双持 / 缓冲一直被画成「打得出」。现在两边同一把尺子。
                    int sunderDamage = 26;
                    try { sunderDamage = (int)Math.Round(ReadVar(card, "Damage")); } catch { /* 用 26 */ }
                    if (BossRats.WouldSunderKillPetRat(boss?.Creature?.CombatState, sunderDamage, out _))
                        ledger.Energy += 3;
                }
            }
            catch { /* 记账失败不影响图 */ }
            if (string.Equals(SafeEntryOf(card), "CORRUPTION", StringComparison.Ordinal)) ledger.Corruption = true;
            if (sc.EnchantSown) ledger.Energy += 1;
            if (cost >= 3 && ledger.IvoryTile) ledger.Energy += 1;
            if (ledger.Subroutine && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Power)
                ledger.Energy += 1;
            // 观者姿态：离开「平静」原版 +2 能量（`BossScriptPlanner` :959-977 同一套）
            try
            {
                string e = SafeEntryOf(card);
                if ((CharBossMonster.WatcherIdIs(e, "EMPTY_FIST")
                     || CharBossMonster.WatcherIdIs(e, "EMPTY_BODY")) && ledger.WatcherCalm)
                {
                    ledger.WatcherCalm = false;
                    ledger.Energy += 2;
                }
                else if (CharBossMonster.WatcherIdIs(e, "VIGILANCE")
                         || CharBossMonster.WatcherIdIs(e, "INNER_PEACE")
                         || CharBossMonster.WatcherIdIs(e, "MEDITATE")
                         || CharBossMonster.WatcherIdIs(e, "TRANQUILITY")
                         || CharBossMonster.WatcherIdIs(e, "FEAR_NO_EVIL"))
                {
                    ledger.WatcherCalm = true;
                }
            }
            catch { /* 忽略 */ }
            // 蕾克拉账（科学忍具的减费要靠它）
            if (ledger.Kela >= 0)
            {
                try
                {
                    if (SafeEntryOf(card) == "LEX_NINJA2_CARD_POWER_JESUS") ledger.Kela *= 2;
                    int gain = NinjaKela.KelaGainOf(card);
                    if (gain > 0)
                    {
                        if (xCost || sc.SpendsAllEnergy) gain *= Math.Max(1, cost);
                        ledger.Kela += gain;
                    }
                    int spend = NinjaKela.NinjutsuCost(card);
                    if (spend > 0 && ledger.Kela >= spend) ledger.Kela -= spend;
                }
                catch { /* 忽略 */ }
            }
            // 踩踏的减费 / 重压的 0 费要看「本回合已经打出的攻击牌 / 奥斯提攻击过没有」
            if (!sc.StampedePlay && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                ledger.AttacksPlanned++;
            if (BossScriptPlanner.IsOstyAttack(card)) ledger.OstyAttacked = true;
            return true;
        }
        catch
        {
            return true;            // 算不出来就按「打得出」处理：宁可多显示，别让牌凭空消失
        }
    }

    /// <summary>被丢弃的「奇巧」牌会免费打出并给能量 / 辉星（`BossScriptPlanner` :456-490 同一条）。</summary>
    private static void ApplySlyGain(ScriptCard sc, CardModel card, TurnLedger ledger)
    {
        try
        {
            bool discarded = sc.DiscardInstead || sc.DiscardInsteadWhenMultiplayer || sc.DiscardInsteadSingleOnly;
            if (!discarded) return;
            if (card.Keywords?.Contains(MegaCrit.Sts2.Core.Entities.Cards.CardKeyword.Sly) != true) return;
            ledger.Energy += Math.Max(0, (int)Math.Round(ReadVar(card, "Energy")));
            ledger.Stars += Math.Max(0, (int)Math.Round(ReadVar(card, "Stars")))
                            + Math.Max(0, (int)Math.Round(ReadVar(card, "Star")));
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 这一回合**不靠牌**就会造成、且不在任何一张牌意图里的伤害合计（用户第 9 条）。
    /// 口径与手牌栏 `BossHandPanel.BuildExtraIntents` 的「最左列 / 回合结束那一排」一致：
    ///   · **水银沙漏**（`MERCURY_HOURGLASS`）：她回合开始对全体 `Damage`（默认 3）点 —— 每回合都有；
    ///   · **抱抱先生**（`MR_STRUGGLES`）：她回合开始对全体造成「她的回合号」点；
    ///   · **塔罗愚的滚石**：第 12 回合起每回合 20 点（卡面 `RollingBoulder.Damage`）。
    /// ⚠ `isCurrentTurn` 时，已经结算过的那一笔要撤掉（照面板的 `…FiredForTurn` 闸门）。
    /// </summary>
    /// <summary>
    /// **炸弹**（`TheBomb`）在未来某一格会造成的**无来源伤害**（用户 2026-12-22：
    /// 「无色储的意图状态机没有显示炸弹会在 2 回合后造成的 40/50 点无来源伤害」）。
    ///
    /// 规则（反编译 `TheBombPower`；`BossHandPanel.BombDamage` 的注释同一口径）：
    /// `TheBombPower.Amount` = 剩余回合数，**剩 1 回合 ⇒ 那一回合结束就炸** ⇒ 打出「炸弹」之后
    /// **第 2 个回合**结束时炸；伤害 **40**（进阶 9 起 **50** —— 进阶 9 把炸弹升级了）。
    /// 以前 `TurnSourcelessExtras` 只在**当前回合**读 live 的 power ⇒ 未来的格子一条都不画。
    /// 这里按剧本推：看「2 格之前」那一格有没有**真的会打出去**的炸弹（循环段按闭环往回数）。
    /// </summary>
    private static int SimulatedBombDamage(CharBossMonster boss, int turnIndex)
    {
        try
        {
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            if (script == null) return 0;
            var turns = GraphTurns(script);
            int n = turns.Count;
            if (n <= 0) return 0;

            int loopFromEff = script.LoopFrom, loopLen = script.LoopLength;
            if (loopFromEff > 0 && loopLen > 0 && loopFromEff + loopLen == n) loopFromEff += 1;
            int loopStart = (loopFromEff > 0 && loopLen > 0) ? loopFromEff - 1 : -1;

            int from;
            if (loopStart >= 0 && turnIndex >= loopStart)
            {
                int k = (turnIndex - loopStart - 2) % loopLen;
                if (k < 0) k += loopLen;
                from = loopStart + k;
            }
            else from = turnIndex - 2;
            if (from < 0 || from >= n) return 0;

            var src = turns[from];
            if (src?.Cards == null) return 0;
            foreach (var sc in src.Cards)
            {
                if (sc == null || sc.Card == null) continue;
                if (!WillBePlayed(sc, boss, from)) continue;
                CardModel? c2 = null;
                try { c2 = ResolveCard(sc, boss); } catch { c2 = null; }
                if (c2 == null) continue;
                if (!string.Equals(SafeEntryOf(c2), "THE_BOMB", StringComparison.Ordinal)) continue;
                int dmg = 40;
                try { dmg = boss.AscensionLevel >= 9 ? 50 : 40; } catch { dmg = 40; }
                return dmg;
            }
        }
        catch { /* 纯显示 */ }
        return 0;
    }

    /// <summary>
    /// 超质量体（`Supermassive`）的倍率：**本场战斗里「她自己生成的牌」张数（累计）**。
    /// 用户 2026-12-22：「超质量体**没有考虑他自己生成的牌的增伤**」。
    ///
    /// 反编译原版倍率：`CalculatedDamageVar(...).WithMultiplier((card, _) =>
    ///   CombatManager.Instance.History.Entries.OfType&lt;CardGeneratedEntry&gt;().Count(c =&gt; c.Creator == card.Owner))`
    /// ⇒ **累计**、且只数 `Creator == Owner`（她自己）。而图里那张是 `ToMutable()` 副本、`Owner` 是 null
    /// ⇒ 那个乘数恒为 0；我们以前只补 `PendingGenerations + plannedGenerations`（**本回合**还剩几次印牌）
    /// ⇒ 前面几个回合生成的牌一张都没算进去（图里的数比实机小一大截）。
    /// 现在：① 历史里已经发生的（按 `Creator == 她的影子玩家` 数）＋ ② 从当前格往后到目标格，按剧本推。
    /// </summary>
    private static int SimulatedGenerations(CharBossMonster boss, int turnIndex)
    {
        int total = 0;
        try
        {
            var shadow = boss?.Shadow;
            var history = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.History;
            if (history != null && shadow != null)
            {
                foreach (var entry in history.Entries)
                {
                    if (entry is not MegaCrit.Sts2.Core.Combat.History.Entries.CardGeneratedEntry gen) continue;
                    if (ReferenceEquals(gen.Creator, shadow)) total++;
                }
            }
        }
        catch { /* 纯显示 */ }

        try
        {
            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            if (script == null) return Math.Max(0, total);
            var turns = GraphTurns(script);
            int n = turns.Count;
            if (n <= 0) return Math.Max(0, total);
            int curCell = GraphTurnIndex(boss, n, out _);
            int upto = Math.Min(Math.Max(turnIndex, 0), n - 1);
            for (int i = curCell + 1; i <= upto; i++)
            {
                total += 1;                 // 她回合开始的那一次印牌（`CharBossMonster.Turn.cs` 里 `planned = 1`）
                var t = turns[i];
                if (t?.Cards == null) continue;
                foreach (var sc in t.Cards)
                {
                    if (sc == null || sc.Card == null) continue;
                    if (!WillBePlayed(sc, boss, i)) continue;
                    try
                    {
                        var card = ResolveCard(sc, boss);
                        if (card != null) total += GeneratedByCard(card);
                    }
                    catch { /* 忽略 */ }
                }
            }
        }
        catch { /* 纯显示 */ }
        return Math.Max(0, total);
    }

    private static int TurnSourcelessExtras(CharBossMonster boss, int turnIndex, bool isCurrentTurn)
    {
        int total = 0;
        int turn = turnIndex + 1;
        try
        {
            int hg = 0;
            try { hg = UI.BossHandPanel.MercuryHourglassDamage(boss); } catch { hg = 0; }
            if (isCurrentTurn && boss.TurnNumber <= boss.HourglassFiredForTurn) hg = 0;
            total += Math.Max(0, hg);
        }
        catch { /* 忽略 */ }
        try
        {
            int cud = 0;
            if (Core.MrStrugglesPlays.Has(boss))
            {
                cud = Math.Max(0, turn);
                if (isCurrentTurn && boss.TurnNumber <= boss.MrStrugglesFiredForTurn) cud = 0;
            }
            total += cud;
        }
        catch { /* 忽略 */ }
        // ★★ v0.2.1452（用户第 9 条剩下的几条）：**当前回合**再补上「招架盾 / 黑洞 / 炸弹 / 欧米伽」——
        //   它们读的都是**此刻**的战斗状态（她的格挡、`TheBombPower` 的倒计时、辉星到账、斋戒的奇偶回合），
        //   只有当前回合的数是准的；别的回合照旧不画（宁可少画也不写错数）。
        if (isCurrentTurn)
        {
            try
            {
                int parry = 0;
                try { parry = Core.FleshBone.ParryDamage(boss); } catch { parry = 0; }
                total += Math.Max(0, parry);
            }
            catch { /* 忽略 */ }
            try
            {
                int bh = 0;
                try { bh = UI.BossHandPanel.BlackHoleAtTurnStart(boss); } catch { bh = 0; }
                if (boss.TurnNumber <= boss.BlackHoleFiredForTurn) bh = 0;
                total += Math.Max(0, bh);
            }
            catch { /* 忽略 */ }
            try
            {
                int bomb = 0;
                try { bomb = UI.BossHandPanel.BombDamage(boss); } catch { bomb = 0; }
                total += Math.Max(0, bomb);
            }
            catch { /* 忽略 */ }
            try
            {
                int omega = 0;
                try { omega = UI.BossHandPanel.OmegaRowDamage(boss); } catch { omega = 0; }
                total += Math.Max(0, omega);
            }
            catch { /* 忽略 */ }
        }
        else
        {
            // ★ v0.2.1546（用户 2026-12-22）：「无色储的意图状态机**没有显示炸弹会在 2 回合后造成的
            //   40/50 点无来源伤害**」—— 上面那一整段只在**当前回合**读 live 的 `TheBombPower`，
            //   未来的格子一条都没画过。现在按剧本推：看「2 格之前」那一格有没有真的打出炸弹。
            try { total += Math.Max(0, SimulatedBombDamage(boss, turnIndex)); }
            catch { /* 忽略 */ }
        }
        try
        {
            bool fool = false;
            try { fool = boss.Def?.Key == "FOOL_BOSS"; } catch { fool = false; }
            if (fool && turn >= 12)
            {
                int boulder = 0;
                try
                {
                    var canon = MegaCrit.Sts2.Core.Models.ModelDb
                        .Card<MegaCrit.Sts2.Core.Models.Cards.RollingBoulder>();
                    if (canon != null) boulder = (int)Math.Round(canon.DynamicVars.Damage.BaseValue);
                }
                catch { boulder = 0; }
                if (boulder <= 0) boulder = 20;
                total += boulder;
            }
        }
        catch { /* 忽略 */ }
        return total;
    }

    /// <summary>
    /// 罗汉手（`MONK_HAND`）在「计划里前面那些牌给的格挡」之外还有的那几笔 ——
    /// 直接复用 `NinjaPreviewBonus.LiveBlockBase(card, owner, plannedAdd: 0)`（她此刻的格挡 + 忍术 6+敏捷 + 木乃伊）。
    /// </summary>
    private static int NinjaBlockExtra(CardModel? card, Creature? owner)
    {
        try { return Math.Max(0, NinjaPreviewBonus.LiveBlockBase(card, owner, 0)); }
        catch { return 0; }
    }

    private static readonly HashSet<string> _budgetLogs = new(StringComparer.Ordinal);
    private static int _suspiciousLogs;
    private static int _orbLogs;
    private static int _attackLogs;

    /// <summary>
    /// 把「群蛇形态」那一行从这张牌的意图里摘出来（★ v0.2.1442）。
    /// 用户口径：「**同一个能力造成的伤害应该写成多段**，而不是那一大堆 5」——
    /// 摘出来的次数累加到一个回合一条的 `伤害×次数` 上。
    /// 只有**当前回合**（用规划器那份意图）才需要摘：其余回合我们根本不传 `serpentDamage`。
    /// </summary>
    private static int ExtractSerpentRows(List<AbstractIntent>? intents, int expectedPerHit,
        Creature? owner, Creature? target)
    {
        int triggers = 0;
        try
        {
            if (intents == null || expectedPerHit <= 0 || owner == null) return 0;
            var ts = target != null ? new[] { target } : Array.Empty<Creature>();
            for (int i = intents.Count - 1; i >= 0; i--)
            {
                var it = intents[i];
                if (it == null) continue;
                if (it.IntentType != IntentType.Attack) continue;
                // ★★ v0.2.1502：**多段版的「无来源」意图也要认** ——
                //   `SourcelessAttack.Make(6, 2)` 返回的是 `SourcelessMultiAttackIntent`（不是
                //   `SourcelessAttackIntent` 的子类）⇒ 以前这里认不出来：
                //   被「打两遍」的那张牌的艾伦·沃克 6×2 既不会并进整回合的 `6×N`，也不计入总次数
                //   （恐惧模式实测：T4 显示 6×2 + 6×4，正确应为 6×5）。
                if (!(it is Core.SourcelessAttackIntent) && !(it is Core.SourcelessMultiAttackIntent)) continue;
                if (!(it is MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent ai)) continue;
                if (ai.GetSingleDamage(ts, owner) != expectedPerHit) continue;
                triggers += Math.Max(1, ai.Repeats);
                intents.RemoveAt(i);
            }
        }
        catch { /* 纯显示 */ }
        return triggers;
    }

    /// <summary>
    /// 当前回合：在手牌栏那份「展示牌」名单（<c>boss.DisplayPlays</c>）里按 entry 找这张牌的意图。
    /// 用于**被烧掉后回合结束自动打出**的牌（彼岸咆哮）——它在 `Plan` 里没有，但手牌栏会画亮+画意图。
    /// </summary>
    private static List<AbstractIntent>? DisplayIntentsOf(CharBossMonster boss, CardModel card)
    {
        try
        {
            var plays = boss?.DisplayPlays;
            if (plays == null) return null;
            string entry = SafeEntryOf(card);
            if (entry.Length == 0) return null;
            foreach (var play in plays)
            {
                var c = play?.Card;
                if (c == null) continue;
                if (!string.Equals(SafeEntryOf(c), entry, StringComparison.Ordinal)) continue;
                var list = play!.Intents;
                if (list != null && list.Count > 0) return list;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }


    /// <summary>当前回合：这张剧本牌在不在规划器 `boss.Plan` 里（规划器才是「会不会打出」的权威）。</summary>
    private static bool MatchesPlanEntry(ScriptCard sc, CardModel card, CharBossMonster boss, string planEntry)
    {
        try
        {
            if (string.IsNullOrEmpty(planEntry)) return false;
            if (string.Equals(SafeEntryOf(card), planEntry, StringComparison.Ordinal)) return true;
            // 多人 / 恐惧换牌后的那张（`BossScriptPlanner.Matches` 用的是换过的类型）
            var t = MultiplayerCardSwap.Resolve(sc.Card, boss);
            if (t != null)
            {
                var id = ModelDb.GetId(t);
                if (id != null && string.Equals(id.Entry, planEntry, StringComparison.Ordinal)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    // ── 一回合的「意图推演状态」（v0.2.1436）─────────────────────────────────
    /// <summary>
    /// 照 <c>BossScriptPlanner.Plan</c> 里那些**同名局部变量**抄一份（v0.2.1436）。
    ///
    /// ★★ 用户 2026-12-19 清单里「段数 / 数值来源 / 增伤能力牌」那几条，根因都在这里：
    ///   规划器逐张牌按剧本顺序把这些量往前推（临时力量、本回合格挡、姿态倍率、群蛇形态、
    ///   铸造、奥斯提生命、爪击成长、丢弃张数、回响重打…），而**图里一个都没推**
    ///   （`SafeIntents` 以前只传了 4 个参数）⇒ 非当前回合的数值系统性偏低：
    ///     · 第 10 条 全身撞击（x+1 回合）不看本回合格挡；
    ///     · 第 12 条 预备打击的临时力量、旋风斩段数；
    ///     · 第 13 条 猛晃段数少 1 / 让出击的最低伤害；
    ///     · 第 8 条 群蛇形态「完全没写」（`serpentDamage` 没传 ⇒ 落到读现场层数 = 0）；
    ///     · 第 4 条 事件机的临时力量；
    ///     · 第 16 条 刀忍「磨刀我杀他去」的铸造加成。
    /// </summary>
    private sealed class TurnSim
    {
        internal int PendingDrop;
        internal int PendingRise;
        internal int PendingBruise;
        internal int InTurnStrength;
        internal int PlannedGenerations;
        internal int ClawPending;
        internal int PlannedOstyHp;
        internal int PlannedDevour;
        internal int SerpentNow;
        internal int SerpentSoFar;
        internal int PlannedStanceMul = 1;
        internal int PlannedMarks;
        internal int BladeDamage;
        internal int BladeHits;
        internal int SimBlock;
        internal int SimSandWall = -1;
        internal int DiscardsThisTurn;
        internal int StormDiscards;
        internal int EchoCardsLeft;
        /// <summary>★ v0.2.1501：本回合的「忍机兵·烧油Machine」额度还在（第一张科学忍具牌打两遍）。</summary>
        internal bool MachineArmed;
        /// <summary>
        /// ★★ v0.2.1524（用户 2026-12-20）：「多人组队」`TagTeamPower`（挂在玩家身上）⇒
        /// 她的**下一张攻击牌**多打 `TagTeamAmount` 次；只在 `TagTeamTurn` 那一格生效。
        /// </summary>
        internal bool TagTeamArmed;
        internal int TagTeamAmount;
        internal int TagTeamTurn = -1;
        internal int PlannedMinions;
        internal int EnergyAtStart;
        internal int OstyAttacks;
        internal int AttackCounter;
        internal int Played;
        internal int HailstormStacks;      // 回合开始时身上已有的冰雹风暴层数（含跨回合推演）
        internal int HailstormThisTurn;    // 本回合剧本里打出的冰雹风暴累计层数
        // ★ v0.2.1444：增强自己伤害的能力牌（跨回合推演值）
        internal int Calcify, Accuracy, Phantom, Thunder;
        /// <summary>
        /// ★★ v0.2.1510：**永久力量账**（跨回合，可为负）—— 前面几个回合打出的
        /// 「获得/失去 N 点力量」累计到**这一回合开始**时的净值。
        /// 和 <see cref="InTurnStrength"/>（本回合内的临时力量）是两笔不重叠的账。
        /// </summary>
        internal int Strength;
    }

    // ★★ v0.2.1437：**跨回合的 buff 层数**（用户全局规则：「计算其它 boss 增强自己伤害的能力牌
    //   ……处于愤怒也算」）。
    /// <summary>
    /// 一回合**开始时**已经到手的跨回合状态（照剧本顺序从第 1 回合推过来）：
    ///   · <c>Serpent</c>  —— 「群蛇形态」层数（用户清单第 8 条：塔罗愚第 15 回合月亮 4×10 完全没写；
    ///     原因就是图建在她**还没拿到群蛇形态**的那一回合 ⇒ 现场层数 = 0）；
    ///   · <c>StanceMul</c> —— 姿态倍率（**处于愤怒 ×2**）。观者的姿态会跨回合保持：
    ///     前面某回合「暴怒 / 渐强 / 义愤填膺」进了愤怒，后面就一直是 ×2，直到某张牌退出/平静。
    /// </summary>
    private sealed class TurnBuffs
    {
        internal int Serpent;
        internal int StanceMul = 1;
        internal bool Corruption;

        /// <summary>
        /// **冰雹风暴**（<c>HailstormPower</c>）层数 —— 用户第 1 条：「很多回合没考虑冰雹风暴（即使有冰球）」。
        /// 牌是剧本里前面某回合打的 ⇒ 图建在第 1 回合时她身上还没有这层 Power，只能按剧本顺序累出来。
        /// </summary>
        internal int Hailstorm;

        // ★★ v0.2.1444（用户全局规则：「计算其它 boss **增强自己伤害的能力牌**（比如精准、幻影之刃、
        //   **钙化**、冰雹风暴、**雷霆**、致死性等）」）——
        //   这些都是**能力牌**，前几回合才打出去 ⇒ 图建在第 1 回合时她身上还没有，
        //   后面整整一串回合的数值全少算。这里按剧本顺序把它们累出来。
        internal int Calcify;      // 钙化：奥斯提的攻击额外 +N
        internal int Accuracy;     // 精准：小刀 +N
        internal int Phantom;      // 幻影之刃：每回合第一把小刀 +N
        internal int Thunder;      // 雷霆：每次激发闪电球额外 +N

        /// <summary>
        /// ★★ v0.2.1510（用户 2026-12-20）：「让**永久力量**和**集中**也会影响意图状态机中的伤害 ——
        ///   原版 boss 一般战斗开始就处在循环开始，而角色 boss 分『启动』和『循环』两段 ⇒
        ///   越往后的意图伤害被低估得越严重」。
        /// <c>Strength</c> = 前面几个回合打出的「获得/失去力量」**累计净值**（这一回合开始时的），
        /// 含**恶魔形态**这类「每回合开始 +N」以及 烘焙手套 / 闪亮口红 / 迷你储君 那些遗物给的成长。
        /// ⚠ 只加在**普通攻击牌**上（走 `strengthBonus`）—— 奥斯提的牌吃钙化、充能球吃集中、
        ///   无来源伤害两样都不吃。
        /// </summary>
        internal int Strength;

        /// <summary>
        /// **烟囱**（`SmokestackPower`）：每生成一张状态牌打全体 N 点。
        /// ★ v0.2.1447（用户第 6 条：「除第 1 回合，其余回合**烟囱**不显示」）：
        ///   它是**前面某回合打出的能力牌**，能力一上身就一直生效 ⇒ 后面每个回合都要挂这条伤害。
        ///   图建在第 1 回合时还没这层 Power，只能按剧本顺序推。
        /// </summary>
        internal int Smokestack;

        /// <summary>
        /// **君王之剑**（`SOVEREIGN_BLADE`）的两笔跨回合加成（铸剑储 / 辉星储）：
        ///   · <c>BladeDamage</c> —— **铸造**（`Forge`）：前面某回合「锻打成型 / 追踪之刃」铸出来的，剑一直带着；
        ///   · <c>BladeHits</c> —— **剑圣**（`SwordSage`）：打出后君王之剑**重放 +N**（用户 2026-12-19：
        ///     「铸剑储 x+1 回合显示为 2 段是因为他出了剑圣，其它 boss 的不变」）。
        /// 以前这两个只在**同一回合内**累（`TurnSim`），跨回合就丢了 ⇒ x+1 那一格只有 1 段、伤害也不含铸造。
        /// </summary>
        internal int BladeDamage;
        internal int BladeHits;

        /// <summary>
        /// **辉星**（`pcs.Stars`）在**这一回合开始时**该有多少。
        /// ★★ v0.2.1461（用户 2026-12-19：「**碎屑储的彗星**在意图状态机中不显示」）：
        ///   彗星要 **5 颗辉星**，而图里每个回合都直接用「她此刻的辉星」（3）⇒ 判成星不够、整条丢掉。
        ///   辉星是**跨回合攒的**（星星/隐秘藏品这些牌会给），所以要按剧本顺序一路累下来。
        /// </summary>
        internal int Stars;

        /// <summary>
        /// ★★ v0.2.1552（用户 2026-12-22：「**砂忍的水之砂暴没显示伤害**」）：
        /// **沙壁**（砂忍 `NINJA_SAND`）在她**这一回合出手时**该有多少层 ——
        /// 「水之砂暴」的伤害就是这个数。跨回合账：她回合开始先按层数获得格挡再衰减
        /// （有「寒砂碧泪凝」−1，否则减半），本回合的「沙防掩意手 / 水之砂暴」忍术再 +N。
        /// </summary>
        internal int SandWall;

        /// <summary>
        /// ★★ v0.2.1552（用户 2026-12-22：「**欧米伽观意图状态机中没有显示欧米伽和点穴的伤害**」）：
        /// 欧米伽（`OmegaPower`）**她回合结束**对所有敌人打的那一条（= power 的 `Amount`）。
        /// 0 = 这一回合不触发（还没打出欧米伽 / 斋戒隔一回合）。
        /// </summary>
        internal int OmegaDamage;

        /// <summary>
        /// ★★ v0.2.1513（用户 2026-12-20：「这伤害不对吧，你考虑它**偏差认知减少的集中**吗？」）：
        /// 「偏差认知」（<c>BiasedCognitionPower</c>，反编译 `AfterSideTurnStart` →
        /// `PowerCmd.Apply&lt;FocusPower&gt;(-Amount)`）在**她每个回合开始**掉 N 点集中 ——
        /// 以前图里一分钱都没扣（力量账只加不减、球模拟也只加不减）⇒ 能力机（力量与集中恒等）越往后越虚高。
        /// 值 = 每回合要掉的集中（0 = 没有这层 power）；第 1 回合不扣（那是她第 1 回合开始前的事）。
        /// </summary>
        internal int FocusDecay;

        /// <summary>
        /// ★★ v0.2.1517（用户 2026-12-20：「开致死性后意图状态机没有计算致死性的伤害加成」）：
        /// 「致死性」（<c>LethalityPower</c>）= **每回合第一张攻击牌 +N%**。
        /// 值 = 这一回合开始时已经上身的百分比（前面某回合打的 / 此刻身上就有的）。
        /// 图里由 `Aggregate` 逐张牌判断「这是不是本回合第一张攻击牌」，再经
        /// `BossIntentBuilder.PlannedLethalityPct` 喂进去（正常代码路径只看 live power /
        /// 本回合的 `boss.Plan`，后续回合两样都不满足）。
        /// </summary>
        internal int Lethality;

        /// <summary>
        /// ★★ v0.2.1652（用户 2026-12-26：「状态机里的第四回合和它实际的第四回合不一样（散射炮的伤害）」
        ///   +「散射炮前一回合固定疑虑，把这个虚弱算上」）：
        /// **她这一回合开始时带着几层虚弱**（0 = 没有）。来源只有一个：上一回合**打完牌之后手里还留着**
        /// 「疑虑」（`Doubt`，Unplayable 诅咒）⇒ 原版 `Doubt.OnTurnEndInHand` 给她自己挂 1 层
        /// （`SkipNextDurationTick = true` ⇒ 正好盖住这一回合），她的攻击每段 ×0.75。
        /// 由 `Aggregate` 经 `BossDamagePredictor.SimulatedSelfWeak` 乘进伤害（见 `Core.WeakLookahead`）。
        /// </summary>
        internal int Weak;

        /// <summary>
        /// ★★ v0.2.1652：**她这一回合开始时牌堆里有几张状态牌**（含「此刻」现场已有的那张底）——
        /// 散射炮（`FLAK_CANNON`）的段数。状态牌是**跨回合攒的**（强撑 2 / 超频 1 / 内核加速 1 /
        /// 高速脱离 1 / 污秽攻击 1 / 洗牌时大抱抱塞的煤灰 1），而**打完散射炮会把它们全部消耗掉**。
        /// 图里以前只数「现场 + 本回合新生成的」⇒ 状态机 T4 数成 4，实战是 8。
        /// `-1` = 推不出来（照现场数）。
        /// </summary>
        internal int StatusCards = -1;
    }

    /// <summary>这张牌会给多少层 <paramref name="powerType"/>（读牌面的 `PowerVar&lt;T&gt;`，读不到 0）。</summary>
    private static int PowerGainOf(CardModel? card, Type powerType)
    {
        try
        {
            if (card == null) return 0;
            foreach (var v in card.DynamicVars.Values)
            {
                if (v == null) continue;
                var vt = v.GetType();
                if (!vt.IsGenericType) continue;
                if (vt.GetGenericTypeDefinition()
                    != typeof(MegaCrit.Sts2.Core.Localization.DynamicVars.PowerVar<>)) continue;
                if (vt.GetGenericArguments()[0] != powerType) continue;
                return Math.Max(0, (int)Math.Round((double)v.BaseValue));
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>一张「冰雹风暴」牌给多少层（卡面 `PowerVar&lt;HailstormPower&gt;`，读不到按 6）。</summary>
    private static int HailstormStacksOf(CardModel? card)
    {
        try
        {
            if (card == null) return 0;
            if (!string.Equals(SafeEntryOf(card), "HAILSTORM", StringComparison.Ordinal)) return 0;
            int n = (int)Math.Round(ReadVar(card, "HailstormPower"));
            return n > 0 ? n : 6;
        }
        catch { return 0; }
    }

    /// <summary>按剧本顺序推一遍「跨回合 buff」（第 i 项 = 第 i+1 回合**开始**时的值）。</summary>
    private static List<TurnBuffs> ComputeTurnBuffs(CharBossMonster boss, BossScript script)
    {
        var list = new List<TurnBuffs>();
        try
        {
            int serpent = 0, mul = 1, hail = 0;
            int calcify = 0, accuracy = 0, phantom = 0, thunder = 0, smoke = 0;
            int bladeDamage = 0, bladeHits = 0;
            int starsRun = 0;
            // ★★ v0.2.1652（散射炮段数 / 虚弱）：两条**跨回合账**
            //   · `statusRun` = 她这一回合**开始时**牌堆里的状态牌张数（散射炮的段数，现场已有的当底）
            //   · `weakRun`   = 她这一回合**开始时**带着几层虚弱（上一回合结束时还留在手里的「疑虑」给的）
            int statusRun = -1;
            try { statusRun = BossIntentBuilder.CountOwnStatusCards(boss); } catch { statusRun = -1; }
            int weakRun = 0;
            // ★★ v0.2.1510：**永久力量账**（跨回合，可为负）+ 每回合固定增长。
            //   `strengthPerTurn` = 每回合**开始**固定 +N（恶魔形态 / 烘焙手套 / 迷你储君）；
            //   `strengthDelta` = 到今天为止累计到的净值（这一回合开始时她比「此刻」多多少力量）。
            int strengthDelta = 0;
            int strengthPerTurn = 0;
            bool rougeDone = false, mittensSeen = false;
            // 迷你储君（`MiniRegent`）：每回合第一次花星 ⇒ +N 力量
            int miniStrength = 0;
            try
            {
                var mini = BossScriptPlanner.FindRelic(boss, "MINI_REGENT");
                if (mini != null)
                {
                    miniStrength = 1;
                    try { miniStrength = Math.Max(0, (int)Math.Round((double)mini.DynamicVars["Strength"].BaseValue)); }
                    catch { miniStrength = 1; }
                }
            }
            catch { miniStrength = 0; }
            // 手里剑（`SHURIKEN`）：**每回合**打出的第 N 张攻击牌 ⇒ +M 力量（**永久**）。
            // ★ v0.2.1512（用户 2026-12-20：根除骨 T3 根除 10×3、T7 根除该回到 11×3 ——
            //   「后面就该因为手里剑（第 4 回合触发 1 次）涨回来了」）：
            //   以前手里剑只在**同一回合内**记（`TurnSim.InTurnStrength`），跨回合就丢了
            //   ⇒ 第 1 回合「友谊」扣掉的 −1 永远补不回来。
            int shurikenEvery = 0, shurikenEach = 0;
            try
            {
                var sh = BossScriptPlanner.FindRelic(boss, "SHURIKEN");
                if (sh != null)
                {
                    shurikenEvery = Math.Max(1, (int)Math.Round(
                        BossScriptPlanner.ReadVarOr(sh.DynamicVars, "Cards", 3)));
                    shurikenEach = Math.Max(0, (int)Math.Round(
                        BossScriptPlanner.ReadVarOr(sh.DynamicVars, "Strength", 1)));
                }
            }
            catch { shurikenEvery = 0; }
            // ★★ v0.2.1513：**偏差认知每回合掉的集中**（`BiasedCognitionPower.Amount`）——
            //   她自己打出的「偏差认知」牌会给这层 power（卡面 `BiasedCognition=1`），已在她身上的也算。
            int focusDecay = 0;
            bool focusMirrors = false;      // 能力机：力量与集中数值恒等（`DeviationPower`）
            try
            {
                var bcNow = boss.Creature?
                    .GetPower<MegaCrit.Sts2.Core.Models.Powers.BiasedCognitionPower>();
                if (bcNow != null) focusDecay = Math.Max(0, (int)Math.Round((double)bcNow.Amount));
            }
            catch { /* 忽略 */ }
            try { focusMirrors = boss.Creature?.GetPower<CharacterBosses.Powers.DeviationPower>() != null; }
            catch { focusMirrors = false; }
            bool corrupt = false;
            try { starsRun = TurnStarsOf(boss); } catch { starsRun = 0; }
            // ① 已经在她身上的「每回合 +N」：恶魔形态（`DemonFormPower.Amount`）
            try
            {
                var demonNow = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.DemonFormPower>();
                if (demonNow != null) strengthPerTurn += Math.Max(0, (int)Math.Round((double)demonNow.Amount));
            }
            catch { /* 忽略 */ }
            // ② 遗物给的「每回合 +N」/ 一次性 +N
            try
            {
                var mittens = BossScriptPlanner.FindRelic(boss, "TOASTY_MITTENS");
                if (mittens != null)
                {
                    int n = 1;
                    try { n = Math.Max(0, (int)Math.Round((double)mittens.DynamicVars["Strength"].BaseValue)); }
                    catch { n = 1; }
                    strengthPerTurn += n;      // 烘焙手套：每回合开始 +N
                    mittensSeen = true;
                }
            }
            catch { /* 忽略 */ }
            try { bladeDamage = BossScriptPlanner.PendingFurnaceForge(boss); } catch { bladeDamage = 0; }
            try
            {
                var smp = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.SmokestackPower>();
                if (smp != null) smoke = Math.Max(0, (int)Math.Round((double)smp.Amount));
            }
            catch { smoke = 0; }
            try
            {
                calcify = Math.Max(0, (int)Math.Round((double)(boss.Creature?
                    .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.CalcifyPower>() ?? 0)));
            }
            catch { calcify = 0; }
            try
            {
                accuracy = Math.Max(0, (int)Math.Round((double)(boss.Creature?
                    .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.AccuracyPower>() ?? 0)));
            }
            catch { accuracy = 0; }
            try
            {
                var tp = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.ThunderPower>();
                if (tp != null) thunder = Math.Max(0, (int)Math.Round((double)tp.Amount));
            }
            catch { thunder = 0; }
            try { serpent = BossScriptPlanner.SerpentStacksOf(boss.Creature); } catch { /* 忽略 */ }
            try { mul = Math.Max(1, BossIntentBuilder.StanceMultiplierOf(boss.Creature)); } catch { mul = 1; }
            // ★★ v0.2.1517（用户 2026-12-20：「开致死性后意图状态机没有计算致死性的伤害加成」）：
            //   致死性（`LethalityPower`）= **每回合第一张攻击牌 +N%**。此刻身上有就按它起算，
            //   前面某个回合打出的致死性由下面扫剧本时累进来（从下一回合起生效）。
            int lethalityPct = 0;
            try
            {
                lethalityPct = Math.Max(0, (int)Math.Round((double)(boss.Creature?
                    .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.LethalityPower>() ?? 0)));
            }
            catch { lethalityPct = 0; }
            try { corrupt = BossScriptPlanner.HasPower<MegaCrit.Sts2.Core.Models.Powers.CorruptionPower>(boss); }
            catch { corrupt = false; }
            try
            {
                var hpp = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.HailstormPower>();
                if (hpp != null) hail = Math.Max(0, (int)Math.Round((double)hpp.Amount));
            }
            catch { hail = 0; }
            // ★★ v0.2.1552（砂忍「水之砂暴」的伤害 = 出手时的**沙壁层数**）：
            //   以前这里只读「她此刻的沙壁」（`NewSim` → `SandWallAtHerTurn(creature)`）⇒
            //   ① 设置界面的预览没有生物 ⇒ 恒 0 ⇒ 水之砂暴一个数字都没有；
            //   ② 战斗里也只按「此刻」算，后面回合的沙壁增长/衰减一个都没算。
            //   现在按剧本一路推：起算 = 她下回合开始时的沙壁（有「寒砂碧泪凝」−1，否则减半），
            //   每回合加上「沙防掩意手 / 水之砂暴」的忍术（+6/+3，升级 9/4）。
            int sandWall = -1;
            bool sandWallOnlyOne = false;
            try
            {
                // ⚠ `boss.Creature` 在预览里**会抛异常**（不是返回 null）⇒ 必须先挡一层 try，
                //    不然整段掉进下面的 catch，`sandWall` 永远停在 -1、后面那条 else 分支一次都跑不到。
                bool hasCreature = false;
                try { hasCreature = boss?.Creature != null; } catch { hasCreature = false; }
                if (hasCreature)
                {
                    sandWall = Math.Max(0, BossScriptPlanner.SandWallAtHerTurn(boss!.Creature));
                    foreach (var pw in boss.Creature.Powers)
                    {
                        if (pw == null) continue;
                        if (pw.GetType().Name == "BuildSandWallPower") { sandWallOnlyOne = true; break; }
                    }
                }
                else if (boss?.Def != null
                         && (SandNinjaDef.Key.Equals(boss.Def.Key, StringComparison.Ordinal)
                             || string.Equals(boss.SpawnVariantKey, "NINJA_SAND", StringComparison.Ordinal)))
                {
                    sandWall = 0;      // 预览：没有生物 ⇒ 从 0 起，由剧本里的忍术往上加
                }
            }
            catch { sandWall = -1; }
            // ★★ v0.2.1552（欧米伽观）：欧米伽那一条按剧本推 —— 她打出「欧米伽」的那一回合起，
            //   每回合结束对所有敌人打 power 的 `Amount`（斋戒：隔一回合；恐惧：每回合都触发）。
            int omegaDmg = 0;
            bool isOmegaBoss = false;
            bool omegaFasting = false;
            try
            {
                isOmegaBoss = string.Equals(boss?.Def?.Key, "WATCHER_OMEGA", StringComparison.Ordinal)
                              || string.Equals(boss?.SpawnVariantKey, "WATCHER_OMEGA", StringComparison.Ordinal);
                omegaFasting = boss?.Def?.SpecialPowerForAct(boss.ActIndex)
                               == typeof(Powers.WatcherFastingPower);
                if (isOmegaBoss) omegaDmg = Math.Max(0, WatcherOmegaMechanics.OmegaDamage(boss));
            }
            catch { omegaDmg = 0; }
            bool omegaDread = false;
            try { omegaDread = DreadMode.IsActive; } catch { omegaDread = false; }
            var resolvedTurns = GraphTurns(script);     // ★ v0.2.1517：跟造手牌同一份（含 Resolve 改写）
            for (int i = 0; i < resolvedTurns.Count; i++)
            {
                // ★ v0.2.1510：回合开始先结算「每回合固定 +N 力量」（第 1 回合不算，那时还没到账）
                if (i > 0) strengthDelta += strengthPerTurn;
                // ★★ v0.2.1513：**她回合开始先掉「偏差认知」那 N 点集中**（第 1 回合不扣）。
                //   能力机「力量与集中恒等」⇒ 掉集中同时掉同样多的力量。
                if (i > 0 && focusDecay > 0 && focusMirrors) strengthDelta -= focusDecay;
                bool miniArmed = miniStrength > 0;      // 这一回合还没花过星
                int attackCount = 0;                    // 这一回合已打出的攻击牌数（手里剑）
                // ★ v0.2.1510：闪亮口红（`SparklingRouge`）—— 她**第 3 回合**格挡清空那一刻 +N 力量（一次性）
                if (!rougeDone && i == 2)
                {
                    rougeDone = true;
                    try
                    {
                        var rouge = BossScriptPlanner.FindRelic(boss, "SPARKLING_ROUGE");
                        if (rouge != null)
                        {
                            int rg = 1;
                            try { rg = Math.Max(0, (int)Math.Round((double)rouge.DynamicVars["Strength"].BaseValue)); }
                            catch { rg = 1; }
                            strengthDelta += rg;
                        }
                    }
                    catch { /* 忽略 */ }
                }
                // ★★ v0.2.1552（砂忍「水之砂暴」）：她回合开始先衰减（有「寒砂碧泪凝」−1，否则减半），
                //   然后本回合的「沙防掩意手 / 水之砂暴」忍术再 +N 层（和规划器同一口径）。
                if (i > 0 && sandWall >= 0)
                    sandWall = sandWallOnlyOne ? Math.Max(0, sandWall - 1) : Math.Max(0, sandWall - sandWall / 2);
                if (sandWall >= 0)
                {
                    try
                    {
                        foreach (var scSw in resolvedTurns[i].Cards)
                        {
                            if (scSw == null) continue;
                            string swE = EntryOfScriptType(scSw.Card);
                            if (swE != "LEX_NINJA2_CARD_SAND_DEFEND_HAND"
                                && swE != "LEX_NINJA2_CARD_WATER_SAND_STORM") continue;
                            var cSw = ResolveCard(scSw, boss);
                            if (cSw == null) continue;
                            int gSw = (int)Math.Round(ReadVar(cSw, "SandWall"));
                            if (gSw > 0) sandWall += gSw;
                        }
                    }
                    catch { /* 纯推演 */ }
                }
                // ★ v0.2.1552 欧米伽：本回合她手里有没有那张「欧米伽」⇒ 记下它的伤害
                if (isOmegaBoss)
                {
                    try
                    {
                        foreach (var scOm in resolvedTurns[i].Cards)
                        {
                            if (scOm == null) continue;
                            if (!CharBossMonster.WatcherIdIs(EntryOfScriptType(scOm.Card), "OMEGA")) continue;
                            var cOm = ResolveCard(scOm, boss);
                            if (cOm == null) continue;
                            int dOm = (int)Math.Round(ReadVar(cOm, "OmegaPower"));
                            if (dOm <= 0) dOm = (int)Math.Round(ReadVar(cOm, "MagicNumber"));
                            if (dOm > 0) omegaDmg = dOm;
                        }
                    }
                    catch { /* 纯推演 */ }
                }
                int omegaThisTurn = 0;
                if (isOmegaBoss && omegaDmg > 0)
                {
                    // 斋戒：只在她**奇数回合**结束结算；恐惧：每回合都算
                    bool fires = omegaDread || !omegaFasting || ((i + 1) % 2 == 1);
                    if (fires) omegaThisTurn = omegaDmg;
                }
                if (sandWall >= 0 && _sandWallLogs++ < 60)
                    Logger.Log($"[CharBoss] 砂忍沙壁账 T{i + 1}：{sandWall} 层（跨回合推演：衰减 + 本回合忍术）");
                // ★★ v0.2.1652：这一回合的剧本标了洗牌 ⇒ 「大抱抱」往她的抽牌堆塞 1 张煤灰（状态牌）
                //   ⇒ 散射炮的段数 +1（反编译 `BiiigHug.AfterShuffle`：`shuffler == Owner` 时生成 1 张）。
                if (statusRun >= 0 && resolvedTurns[i].ShuffleDrawPile)
                {
                    try { if (BossScriptPlanner.HasRelicOf(boss, "BIIIG_HUG")) statusRun += 1; }
                    catch { /* 忽略 */ }
                }
                list.Add(new TurnBuffs
                {
                    Serpent = serpent, StanceMul = mul, Corruption = corrupt, Hailstorm = hail,
                    Calcify = calcify, Accuracy = accuracy, Phantom = phantom, Thunder = thunder,
                    Smokestack = smoke, BladeDamage = bladeDamage, BladeHits = bladeHits,
                    Stars = starsRun, Strength = strengthDelta, FocusDecay = i > 0 ? focusDecay : 0,
                    Lethality = lethalityPct, SandWall = sandWall, OmegaDamage = omegaThisTurn,
                    Weak = weakRun, StatusCards = statusRun,
                });
                // ★ v0.2.1509：这一回合的难度升级（循环 + 进阶 + 恐惧）要作用到剧本牌副本上 ——
                //   不然「钙化」在进阶 9~10 / 恐惧下也按基础值 +4 累，其实应该是 +6（钙化+）。
                Type[]? upsHere = null;
                try
                {
                    var upsT = UpgradeSetForTurn(boss, script, i + 1);
                    if (upsT.Length > 0) upsHere = upsT;
                }
                catch { upsHere = null; }
                // ★★ v0.2.1652：散射炮的段数账要用**同一本能量账**（`Aggregate` 用的就是 `TrySpend`）——
                //   不然 T1 那张「付不起所以不会打出」的散射炮也会把状态牌账清零
                //   （实测第一版：T4 基数算成 2，最终 4 段；实战 8 段）。
                var statusLedger = new TurnLedger
                {
                    Energy = TurnEnergyOf(boss, resolvedTurns[i]),
                    Stars = TurnStarsOf(boss),
                };
                try { statusLedger.Kela = NinjaKela.ReadKela(boss.Shadow); } catch { statusLedger.Kela = -1; }
                try { statusLedger.WatcherCalm = WatcherCards.InCalm(boss.Shadow); } catch { statusLedger.WatcherCalm = false; }
                try { statusLedger.IvoryTile = BossScriptPlanner.HasIvoryTile(boss); } catch { statusLedger.IvoryTile = false; }
                try { statusLedger.Subroutine = BossScriptPlanner.HasPower<MegaCrit.Sts2.Core.Models.Powers.SubroutinePower>(boss); }
                catch { statusLedger.Subroutine = false; }
                try { statusLedger.Corruption = BossScriptPlanner.HasPower<MegaCrit.Sts2.Core.Models.Powers.CorruptionPower>(boss); }
                catch { statusLedger.Corruption = false; }
                foreach (var sc in resolvedTurns[i].Cards)
                {
                    if (sc?.Card == null) continue;
                    if (!WillBePlayed(sc, boss, i)) continue;
                    try
                    {
                        var card = ResolveCard(sc, boss);
                        if (card != null)
                        {
                            try
                            {
                                if (!card.IsUpgraded && upsHere != null && Array.IndexOf(upsHere, sc.Card) >= 0)
                                    card.UpgradeInternal();
                            }
                            catch { /* 忽略 */ }
                            int gain = BossScriptPlanner.SerpentGainOf(card);
                            if (gain > 0) serpent += gain;
                            if (string.Equals(SafeEntryOf(card), "CORRUPTION", StringComparison.Ordinal))
                                corrupt = true;
                            hail += HailstormStacksOf(card);
                            // ★ v0.2.1444：增强自己伤害的能力牌（跨回合累）
                            calcify += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.CalcifyPower));
                            accuracy += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.AccuracyPower));
                            phantom += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.PhantomBladesPower));
                            thunder += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.ThunderPower));
                            // 烟囱：从它打出的那一回合起，后面每个回合都生效
                            if (Core.StatusBossMath.IsSmokestackCard(card))
                                smoke = Math.Max(smoke, Core.StatusBossMath.CardSmokestackDamage(card));
                            // ★★ v0.2.1652（用户 2026-12-26：「状态机里的第四回合和它实际的第四回合不一样
                            //   （散射炮的伤害）」）：散射炮的段数账（跨回合）。
                            //   · 打完散射炮 ⇒ 她牌堆里的状态牌**全部被消耗**（`FlakCannon.OnPlay` 先算段数
                            //     再把状态牌逐张 Exhaust）⇒ 归零；
                            //   · 其它会生成状态牌的牌（强撑 2 / 超频 1 / 内核加速 1 / 高速脱离 1 / 污秽攻击 1）
                            //     往上加（和 `Aggregate` 里的 `pendingStatusCards` 同一把尺子）。
                            //   ⚠ 「压缩」（`Compact`）把**手牌里**的状态牌变成「燃料」（Skill）——
                            //     手里到底有几张状态牌这里推不出来，按 0 计（实测 T3 打压缩后她牌堆里的
                            //     状态牌数没变：T4 开局现场 6 张 = 2 煤灰 + 强撑 2 + 污秽 1 + 高速脱离 1）。
                            if (statusRun >= 0)
                            {
                                // ⚠ 只算**这一回合真付得起、真会打出**的牌（和 `Aggregate` 同一本能量账）
                                bool payable = TrySpend(boss, sc, card, statusLedger, out _, out _);
                                if (payable)
                                {
                                    if (string.Equals(SafeEntryOf(card), "FLAK_CANNON", StringComparison.Ordinal))
                                        statusRun = 0;
                                    else
                                        statusRun += Core.StatusBossMath.StatusCardsGenerated(card);
                                }
                            }
                            // ★ v0.2.1461：辉星跨回合累计（花掉的扣、赚到的加）—— 彗星要 5 颗星
                            try
                            {
                                starsRun += StarGainOf(card);
                                int cost2 = 0;
                                try { cost2 = BossPlanner.StarCostOf(card); } catch { cost2 = 0; }
                                starsRun = Math.Max(0, starsRun - Math.Max(0, cost2));
                                // ★ v0.2.1510：「迷你储君」（`MiniRegent`）—— 每回合第一次花星 ⇒ +N 力量
                                if (cost2 > 0 && miniArmed) { miniArmed = false; strengthDelta += miniStrength; }
                            }
                            catch { /* 忽略 */ }
                            // ★★ v0.2.1510：**永久力量**（可为负 —— 友谊失去 2 点）与「往后每回合 +N」（恶魔形态）
                            try { strengthDelta += BossDamagePredictor.PermanentStrengthDeltaOf(card, boss); }
                            catch { /* 忽略 */ }
                            // ★ v0.2.1512：手里剑——每回合第 N 张攻击牌 +M 力量（**永久**，下一回合起算）
                            try
                            {
                                if (shurikenEvery > 0
                                    && card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
                                {
                                    attackCount++;
                                    if (attackCount % shurikenEvery == 0) strengthDelta += shurikenEach;
                                }
                            }
                            catch { /* 忽略 */ }
                            try { strengthPerTurn += BossDamagePredictor.StrengthPerTurnOf(card); }
                            catch { /* 忽略 */ }
                            // ★ v0.2.1517：她打出「致死性」⇒ 从**下一回合**起每回合第一张攻击牌 +N%
                            try
                            {
                                if (string.Equals(SafeEntryOf(card), "LETHALITY", StringComparison.Ordinal))
                                {
                                    int p = (int)Math.Round(ReadVar(card, "Lethality"));
                                    if (p <= 0) p = (int)Math.Round(ReadVar(card, "LethalityPower"));
                                    if (p <= 0) p = 50;
                                    lethalityPct = Math.Max(lethalityPct, p);
                                }
                            }
                            catch { /* 忽略 */ }
                            // ★ v0.2.1513：「偏差认知」牌打出去 ⇒ 往后她每个回合开始掉 N 点集中
                            try
                            {
                                if (string.Equals(SafeEntryOf(card), "BIASED_COGNITION", StringComparison.Ordinal))
                                {
                                    int decay = PowerGainOf(card,
                                        typeof(MegaCrit.Sts2.Core.Models.Powers.BiasedCognitionPower));
                                    if (decay <= 0) decay = (int)Math.Round(ReadVar(card, "BiasedCognition"));
                                    if (decay <= 0) decay = 1;
                                    focusDecay = Math.Max(focusDecay, decay);
                                }
                            }
                            catch { /* 忽略 */ }
                            // ★ v0.2.1455：君王之剑的跨回合「铸造 / 剑圣」（x+1 那一格的 2 段 + 铸造加成）
                            try
                            {
                                int fg = Math.Max(0, (int)Math.Round(ReadVar(card, "Forge")));
                                // 「锻打成型」的铸造变量叫 `CalculatedForge`（卡面：铸造[CalculatedForge]）
                                if (fg <= 0) fg = Math.Max(0, (int)Math.Round(ReadVar(card, "CalculatedForge")));
                                if (fg > 0
                                    && card.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Power)
                                    bladeDamage += fg;
                                if (string.Equals(SafeEntryOf(card), "SWORD_SAGE", StringComparison.Ordinal)
                                    || string.Equals(SafeEntryOf(card), "SWORD_SAGE_P", StringComparison.Ordinal))
                                    bladeHits += Math.Max(0, (int)Math.Round(ReadVar(card, "SwordSagePower")));
                            }
                            catch { /* 忽略 */ }
                        }
                    }
                    catch { /* 忽略 */ }
                    try
                    {
                        string e = EntryOfScriptType(sc.Card);
                        if (CharBossMonster.WatcherIdIs(e, "ERUPTION") || CharBossMonster.WatcherIdIs(e, "CRESCENDO")
                            || CharBossMonster.WatcherIdIs(e, "INDIGNATION"))
                            mul = 2;
                        else if (CharBossMonster.WatcherIdIs(e, "TRANQUILITY") || CharBossMonster.WatcherIdIs(e, "MEDITATE")
                                 || CharBossMonster.WatcherIdIs(e, "VIGILANCE")
                                 || CharBossMonster.WatcherIdIs(e, "FEAR_NO_EVIL")
                                 || CharBossMonster.WatcherIdIs(e, "INNER_PEACE")
                                 || CharBossMonster.WatcherIdIs(e, "EMPTY_BODY")
                                 || CharBossMonster.WatcherIdIs(e, "EMPTY_FIST"))
                            mul = 1;
                    }
                    catch { /* 忽略 */ }
                }
                // ★★ v0.2.1652（用户 2026-12-26：「散射炮前一回合固定疑虑，把这个虚弱算上」）：
                //   这一回合**打完之后**还留在手里的「疑虑」（`Doubt`，Unplayable 诅咒）⇒
                //   原版 `Doubt.OnTurnEndInHand` 给她自己挂 1 层虚弱（`SkipNextDurationTick` 让它撑过
                //   本次回合末结算）⇒ **下一回合**她的攻击每段 ×0.75。
                weakRun = 0;
                try
                {
                    foreach (var scW in resolvedTurns[i].Cards)
                    {
                        if (scW?.Card == null) continue;
                        if (WillBePlayed(scW, boss, i)) continue;      // 打得出去的牌不留手里
                        var cW = ResolveCard(scW, boss);
                        int stW = Core.WeakLookahead.SelfWeakStacksOf(cW);
                        if (stW > 0) weakRun = Math.Max(weakRun, stW);
                    }
                }
                catch { weakRun = 0; }
            }
        }
        catch { /* 推不出来就空着（各回合按现场值） */ }
        return list;
    }

    /// <summary>这一回合的推演起点（= 规划器 `Plan` 开头那几行）。</summary>
    private static TurnSim NewSim(CharBossMonster boss, int energy)
    {
        var s = new TurnSim { EnergyAtStart = Math.Max(0, energy) };
        // ★★ v0.2.1513：图里**不再用**现场的 `PendingDrop`（偏差认知那 N 点集中）——
        //   它只算「她这一个回合前会掉多少」，而图要跨整个剧本逐回合扣
        //   ⇒ 由 `ComputeTurnBuffs` 的 `FocusDecay`（力量账 + 球模拟各扣一次）统一负责，
        //   两处都算会双计。
        s.PendingDrop = 0;
        // ★★ v0.2.1510：图里**不再用** `PendingRise` 的现场估值（烘焙手套 / 闪亮口红 / 恶魔形态）——
        //   它只算「这一个回合前会涨多少」，而图要跨整个剧本累计 ⇒ 由 `ComputeTurnBuffs` 的
        //   **永久力量账**（`TurnBuffs.Strength`，经 `sim.Strength` → `strengthBonus`）统一负责，
        //   两处都算会双计（烘焙手套的 +1 每回合会多算一份）。
        s.PendingRise = 0;
        try { s.PendingBruise = BossIntentBuilder.PendingBruise(boss.Creature); } catch { /* 忽略 */ }
        try { s.PlannedDevour = BossDamagePredictor.DevourAmountOf(boss); } catch { /* 忽略 */ }
        try { s.SerpentNow = BossScriptPlanner.SerpentStacksOf(boss.Creature); } catch { /* 忽略 */ }
        try { s.PlannedStanceMul = Math.Max(1, BossIntentBuilder.StanceMultiplierOf(boss.Creature)); }
        catch { s.PlannedStanceMul = 1; }
        try { s.BladeDamage = BossScriptPlanner.PendingFurnaceForge(boss); } catch { /* 忽略 */ }
        try { s.SimBlock = BossScriptPlanner.TurnStartBlockOf(boss.Creature); } catch { /* 忽略 */ }
        try { s.DiscardsThisTurn = BossScriptPlanner.HasToolsOfTrade(boss) ? 1 : 0; } catch { /* 忽略 */ }
        try { s.EchoCardsLeft = BossScriptPlanner.EchoFormCardsLeft(boss); } catch { /* 忽略 */ }
        // ★ v0.2.1501：忍机兵·烧油Machine（恐惧模式）—— 每回合第一张科学忍具牌打两遍
        try { s.MachineArmed = LexJiahaoMechanics.MachineNinjaArmed(boss); } catch { s.MachineArmed = false; }
        // ★★ v0.2.1524：「多人组队」（玩家身上）⇒ 她的下一张攻击牌多打 N 次；只在「当前这一格」算
        try
        {
            int tt = NinjaShared.TagTeamExtra(boss);
            s.TagTeamAmount = tt;
            s.TagTeamArmed = tt > 0;
            s.TagTeamTurn = tt > 0 ? GraphTurnIndex(boss, 0, out _) : -1;
        }
        catch { s.TagTeamArmed = false; }
        try { s.PlannedMinions = Monsters.BossMinionMonster.CountAlive(boss); } catch { /* 忽略 */ }
        try
        {
            if (boss.Def != null && SandNinjaDef.Key.Equals(boss.Def.Key, StringComparison.Ordinal))
                s.SimSandWall = BossScriptPlanner.SandWallAtHerTurn(boss.Creature);
        }
        catch { s.SimSandWall = -1; }
        return s;
    }

    /// <summary>
    /// 钢铁风暴的段数（= 剧本里排在它**后面**、会被丢掉的张数）。
    /// 照 `BossScriptPlanner` :290-313 同一套写法。
    /// </summary>
    private static int StormDiscardsOf(CharBossMonster boss, BossTurn turn)
    {
        try
        {
            bool multiNow = MultiplayerCardSwap.IsMultiplayer(boss);
            bool afterStorm = false;
            int n = 0;
            foreach (var each in turn.Cards)
            {
                if (!afterStorm)
                {
                    if (EntryOfScriptType(each.Card) == "STORM_OF_STEEL") afterStorm = true;
                    continue;
                }
                if (each.ToolsDiscard) continue;
                bool discardNow = each.DiscardInstead
                                  || (each.DiscardInsteadWhenMultiplayer && multiNow)
                                  || (each.DiscardInsteadSingleOnly && !multiNow);
                if (discardNow) n++;
            }
            return n;
        }
        catch { return 0; }
    }

    private static string EntryOfScriptType(Type? t)
    {
        try
        {
            if (t == null) return string.Empty;
            var id = ModelDb.GetId(t);
            return id?.Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>这一回合里「这张牌打出**之后**」要往前推的那几笔（照规划器 `Plan` 的顺序）。</summary>
    private static void AdvanceSim(TurnSim s, CharBossMonster boss, CardModel card, int echoPlayCount)
    {
        try
        {
            string e = SafeEntryOf(card);
            if (card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) s.AttackCounter++;
            // 姿态推演 / 点穴印记（`BossScriptPlanner` :829-855）
            if (CharBossMonster.WatcherIdIs(e, "ERUPTION") || CharBossMonster.WatcherIdIs(e, "CRESCENDO")
                || CharBossMonster.WatcherIdIs(e, "INDIGNATION"))
                s.PlannedStanceMul = 2;
            else if (CharBossMonster.WatcherIdIs(e, "TRANQUILITY") || CharBossMonster.WatcherIdIs(e, "MEDITATE")
                     || CharBossMonster.WatcherIdIs(e, "VIGILANCE")
                     || CharBossMonster.WatcherIdIs(e, "FEAR_NO_EVIL")
                     || CharBossMonster.WatcherIdIs(e, "INNER_PEACE")
                     || CharBossMonster.WatcherIdIs(e, "EMPTY_BODY")
                     || CharBossMonster.WatcherIdIs(e, "EMPTY_FIST"))
                s.PlannedStanceMul = 1;
            if (CharBossMonster.WatcherIdIs(e, "PRESSURE_POINTS"))
                s.PlannedMarks += Math.Max(0, Core.WatcherCards.PressurePointsMarks(card));

            // 临时力量：这张牌给自己多少力量（预备打击 / 疯狂进食…）+ 一心化万返手（`BossScriptPlanner` :885-909）
            int add = Math.Max(0, BossDamagePredictor.StrengthGainOf(card));
            if (add > 0) s.InTurnStrength += add * Math.Max(1, echoPlayCount);
            // ★★ v0.2.1652（用户 2026-12-26：「状态机里的第四回合和它实际的第四回合不一样（散射炮的伤害）」）：
            //   v0.2.1651 只给规划器（`BossScriptPlanner`）/`StrengthGainOfPlanned` 补了「一心化万」闸门，
            //   **图里这一条漏了** ⇒ 状态机 / 能力机 / 电球机打一张全息影像，图里后面的攻击凭空 +1
            //   （状态机 T4 散射炮因此显示 9×N，实战牌面就是 8）。
            bool oneForAll = BossDamagePredictor.HasOneForAll(boss);
            int ret = oneForAll ? BossDamagePredictor.DiscardReturnStrengthOf(card, boss) : 0;
            if (ret > 0) s.InTurnStrength += ret;
            // 手里剑：每 3 张攻击牌 +1 力量（第 3 张打完才到账 ⇒ 第 4 张吃得到）
            if (card.Type == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack
                && BossScriptPlanner.HasRelicOf(boss, "SHURIKEN"))
            {
                int every = 3, each = 1;
                var relic = BossScriptPlanner.FindRelic(boss, "SHURIKEN");
                if (relic != null)
                {
                    every = Math.Max(1, (int)Math.Round(BossScriptPlanner.ReadVarOr(relic.DynamicVars, "Cards", 3)));
                    each = Math.Max(0, (int)Math.Round(BossScriptPlanner.ReadVarOr(relic.DynamicVars, "Strength", 1)));
                }
                if (s.AttackCounter % every == 0) s.InTurnStrength += each;
            }
            // 奥斯提攻击过没有 / 几次（重压的 0 费、猛晃的段数）
            if (BossScriptPlanner.IsOstyAttack(card)) s.OstyAttacks++;
            // 本回合格挡（全身撞击 / 罗汉手 / 水之砂暴）
            s.SimBlock += BossScriptPlanner.BlockGainOf(card);
            // 铸造 / 剑圣（君王之剑）
            int forge = Math.Max(0, (int)Math.Round(ReadVar(card, "Forge")));
            if (forge <= 0) forge = Math.Max(0, (int)Math.Round(ReadVar(card, "CalculatedForge")));
            s.HailstormThisTurn += HailstormStacksOf(card);
            // ★ v0.2.1444：本回合里打出的能力牌也算（后面的牌就吃得到）
            s.Calcify += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.CalcifyPower));
            s.Accuracy += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.AccuracyPower));
            s.Phantom += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.PhantomBladesPower));
            s.Thunder += PowerGainOf(card, typeof(MegaCrit.Sts2.Core.Models.Powers.ThunderPower));
            if (forge > 0 && card.Type != MegaCrit.Sts2.Core.Entities.Cards.CardType.Power) s.BladeDamage += forge;
            if (string.Equals(e, "SWORD_SAGE", StringComparison.Ordinal))
                s.BladeHits += Math.Max(0, (int)Math.Round(ReadVar(card, "SwordSagePower")));
            // 爪击成长 / 超质量体的印牌数 / 出击的奥斯提生命（`BossScriptPlanner` :984-992）
            if (string.Equals(e, "CLAW", StringComparison.Ordinal))
                s.ClawPending += (int)Math.Round(ReadVar(card, "Increase"));
            s.PlannedGenerations += GeneratedByCard(card);
            if (string.Equals(e, "DEVOUR_LIFE", StringComparison.Ordinal))
                s.PlannedDevour = Math.Max(s.PlannedDevour, BossDamagePredictor.DevourLifeCardAmount(card));
            s.PlannedOstyHp += BossDamagePredictor.OstyHpGainOf(card, s.PlannedDevour);
            if (s.EchoCardsLeft > 0) s.EchoCardsLeft--;
            s.Played++;
        }
        catch { /* 纯推演 */ }
    }

    /// <summary>这张牌会生成几张牌（超质量体的加伤）—— 照 `BossScriptPlanner.GeneratedBy`。</summary>
    private static int GeneratedByCard(CardModel card)
    {
        try
        {
            string e = SafeEntryOf(card);
            if (e == "MANIFEST_AUTHORITY" || e == "DISCOVERY") return 1;
            if (e == "SPECTRUM_SHIFT") return Math.Max(0, (int)Math.Round(ReadVar(card, "Cards")));
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// ★★ v0.2.1509（用户 2026-12-20：「根除骨的手牌伤害在意图状态机里**固定在开钙化后 +4**，
    ///   但进阶 9 及以上是 **+6**（钙化+）—— 进阶 ≤7 / 进阶 8 / 进阶 9~10 / 恐惧 要分成 4 个意图状态机」）：
    ///   图里那份 `ToMutable()` 副本必须跟 `CharBossMonster.PrepareTurn` 造手牌时**同一套升级集** ——
    ///     · `script.UpgradeSetFor(script.CycleAt(第几回合))`（循环升级）
    ///     · `boss.AscensionUpgradeTypes()`（进阶升级；恐惧模式下它已经含 `DreadUpgrades`）
    ///   以前只有主循环（`Aggregate`）应用了这套升级，`ComputeTurnBuffs` 的**跨回合 buff 推演**没应用 ⇒
    ///   `PowerGainOf(牌, CalcifyPower)` 读到的是基础值 4 ⇒ 「钙化」在后面每一回合都按 +4 算（其实该 +6）。
    /// </summary>
    private static Type[] UpgradeSetForTurn(CharBossMonster? boss, BossScript? script, int turnNumber)
    {
        try
        {
            if (boss == null || script == null) return Array.Empty<Type>();
            var list = new List<Type>();
            try
            {
                foreach (var t in script.UpgradeSetFor(script.CycleAt(Math.Max(1, turnNumber))))
                    if (t != null) list.Add(t);
            }
            catch { /* 忽略 */ }
            try
            {
                foreach (var t in boss.AscensionUpgradeTypes())
                    if (t != null && !list.Contains(t)) list.Add(t);
            }
            catch { /* 忽略 */ }
            return list.ToArray();
        }
        catch { return Array.Empty<Type>(); }
    }

    /// <summary>
    /// 难度档（只用于日志 tag / 去重，不参与计算）：进阶 ≤7 / 进阶 8 / 进阶 9~10 / 恐惧。
    /// 用户 2026-12-20：「这 4 个要分成 4 个意图状态机」。
    /// </summary>
    private static string DifficultyTierTag(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return "?";
            bool dread = false;
            try { dread = Core.DreadMode.IsActive; } catch { dread = false; }
            if (dread) return "恐惧";
            int asc = 0;
            try { asc = boss.AscensionLevel; } catch { asc = 0; }
            if (asc >= 9) return "进阶9-10";
            if (asc == 8) return "进阶8";
            return "进阶≤7";
        }
        catch { return "?"; }
    }

    private static CardModel? ResolveCard(ScriptCard sc, CharBossMonster? boss)
    {
        try
        {
            var type = sc.Card;
            if (type == null) return null;
            // ★★ v0.2.1464（用户第 2 条：「物理机**多人/单人意图表要分开**」）：
            //   多人换牌表 `MultiplayerCardSwap`（例：物理机第 4 回合 冷却剂 → **一心化万**）在规划器那边
            //   是用「换上来的那张牌」比对的；图里以前一律按剧本那张（单人版）解析 ⇒ 多人局显示的还是单人的牌。
            try
            {
                if (boss != null && MultiplayerCardSwap.IsMultiplayer(boss))
                {
                    var swapped = MultiplayerCardSwap.Resolve(type, boss);
                    if (swapped != null) type = swapped;
                }
            }
            catch { /* 换牌表读不到就按原样 */ }
            var id = ModelDb.GetId(type);
            if (id == null) return null;
            var canonical = ModelDb.GetById<CardModel>(id);
            if (canonical == null) return null;

            // ★★ v0.2.1413（用户 2026-12-19：「攻势呢？伤害呢？」）——**必须用 `ToMutable()` 的副本**。
            //   以前直接拿 `ModelDb.GetById<CardModel>()` 那个**原版模型（canonical）**去算意图，
            //   一到**攻击牌 / 塞状态牌**（要读卡面 DynamicVars）就抛
            //     CanonicalModelException: Canonical model of type …FlakCannon used in incorrect place.
            //   被下面的 catch 吞掉 ⇒ 那一整张牌一个意图都产不出来 ⇒ 图里只剩守势 / 强化 / 减益，
            //   攻势与「塞状态牌」全不见了。副本跟 `BossNextTurnPreview` 走同一套（升级 / 伤害 / 格挡覆盖）。
            var probe = canonical.ToMutable();
            if (probe == null) return null;
            // ★★ v0.2.1416（用户 2026-12-19：「散射跑的段数好像不对」）：
            //   `BossIntentBuilder` 里散射炮的段数 = `CountOwnStatusCards(card.Owner?.Creature?.Monster as CharBossMonster)`
            //   + 本回合已生成的张数。副本 `ToMutable()` 出来**没有 Owner** ⇒ 那一项恒为 0 ⇒ 少算她牌堆里
            //   本来就在的状态牌（疑虑 / 之前的煤灰…）。这里把影子玩家挂上去，两条路走同一份数据。
            try { if (boss?.Shadow != null) probe.Owner = boss.Shadow; } catch { /* 忽略 */ }
            // ★★ v0.2.1547（用户 2026-12-22 截图：「**金斧没修好**」—— 图上只有一把没数字的红剑）：
            //   金斧的伤害是 `CalculatedDamageVar(倍率 = 本场她打完的牌数)`，而这张 `ToMutable()` 副本
            //   用的是**原版倍率**（读 `CombatManager.History`）⇒ 设置界面的预览里没有战斗 ⇒ 恒为 0。
            //   把它换成我们那条「只数她自己打的牌」的倍率（战斗里 `PrepareTurn` 对真实手牌做的同一件事），
            //   预览再把「按剧本推的已出牌数」喂进去（见 `PreviewBossPlaysOverride`）。
            try
            {
                if (string.Equals(probe.Id?.Entry, "GOLD_AXE", StringComparison.Ordinal))
                    BossDamagePredictor.MakeGoldAxeCountOwnerOnly(probe);
            }
            catch { /* 忽略 */ }
            try { if ((sc.Upgraded || AscensionUpgrades(sc, boss)) && !probe.IsUpgraded) probe.UpgradeInternal(); } catch { /* 忽略 */ }
            // ★★ v0.2.1552（用户 2026-12-22：「仆从储…**其意图状态机中仆从俯冲的伤害没有因为特殊效果变为 16**」）：
            //   恐惧版「征召上前」会把「仆从俯冲」的伤害还原成 16 —— 那一步只做在**真手牌**那张实例上
            //   （见 `BossScript` 里的 `MINION_DIVE_BOMB`），图里这份 `ToMutable()` 副本没有 ⇒ 图上还是 11/13。
            //   这里照同一口径给副本也写上 16（升级版同样 16）。⚠ 必须放在 `UpgradeInternal` **之后**。
            try
            {
                if (Core.DreadMode.IsActive
                    && string.Equals(probe.Id?.Entry, "MINION_DIVE_BOMB", StringComparison.Ordinal))
                    probe.DynamicVars.Damage.BaseValue = 16m;
            }
            catch { /* 忽略 */ }
            try { if (sc.DamageOverride > 0) probe.DynamicVars.Damage.BaseValue = sc.DamageOverride; } catch { /* 忽略 */ }
            try { if (sc.BlockOverride > 0) probe.DynamicVars["Block"].BaseValue = sc.BlockOverride; } catch { /* 忽略 */ }
            // ★★ v0.2.1440（用户 2026-12-19 第 12 条：「**完美打击**没算自己卡组里的打击数」）：
            //   她的特殊效果「痛击」会把「你卡组里名字含打击的牌数」写进**真实牌实例**的
            //   `CalculationBase`（`BossScript.ApplyBashToPerfectStrike`）—— 而图里这份是
            //   `ToMutable()` 的干净副本 ⇒ 拿到的是基础值 6，实战面板是 45。这里把真实实例那个数抄过来。
            try
            {
                if (boss != null && string.Equals(probe.Id?.Entry, "PERFECTED_STRIKE", StringComparison.Ordinal))
                {
                    int live = BossScriptRunner.BashCalcSnapshot(boss);
                    if (live > 0) probe.DynamicVars["CalculationBase"].BaseValue = live;
                }
            }
            catch { /* 忽略 */ }
            return probe;
        }
        catch { return null; }
    }

    private static readonly HashSet<string> _intentErrLogged = new(StringComparer.Ordinal);
    private static int _perCardLogs;

    /// <summary>牌面 entry（读不到就空串）—— 给 `Aggregate` 里判「辐射」这类特例用。</summary>
    private static string SafeEntryOf(CardModel? card)
    {
        try { return card?.Id?.Entry ?? string.Empty; } catch { return string.Empty; }
    }

    /// <summary>是不是 X 费牌（`EnergyCost.CostsX`）。</summary>
    private static bool IsXCost(CardModel? card)
    {
        try { return card != null && card.EnergyCost != null && card.EnergyCost.CostsX; }
        catch { return false; }
    }

    /// <summary>
    /// 「弹幕齐射」（`Barrage`）的段数修正量 = **模拟到这张牌时的球数 − 此刻真实球数**。
    /// 段数本身是原版 `CalculatedHits` 读真实球队列算的，`BossOrbSim` 的模拟没参与。
    /// ★ v0.2.1442（用户第 5 条）：**可以为负** —— 本回合前面的牌把球激发掉时，
    ///   实际段数比此刻少（`BossIntentBuilder` 那边已改成 `hits = Max(1, hits + extraHits)`）。
    /// </summary>
    private static int BarrageDelta(CardModel? card, BossOrbSim? orbSim)
    {
        try
        {
            if (orbSim == null || SafeEntryOf(card) != "BARRAGE") return 0;
            int simOrbs = orbSim.RemainingOrbs.Count;
            int realOrbs = 0;
            try { realOrbs = card?.Owner?.PlayerCombatState?.OrbQueue?.Orbs?.Count ?? 0; } catch { realOrbs = 0; }
            return simOrbs - realOrbs;
        }
        catch { return 0; }
    }

    private static List<AbstractIntent> SafeIntents(CardModel card, Creature? target, Creature? owner,
        int smokePerHit = 0, int smokeHits = 0, int letterOpenerHit = 0, int pendingStatusCards = 0,
        int etherealBefore = 0, int starHits = -1, int xHits = 0, int extraHits = 0,
        // ★★ v0.2.1436（用户 2026-12-19 清单里的「段数 / 数值来源」几条）：
        //   这几项以前**一个都没传**（规划器那条路全传了）⇒ 非当前回合的图在这些地方系统性偏低/偏高：
        //     · pendingDrop / pendingRise      —— 她出手前会掉/涨的力量（偏差认知 / 烘焙手套）
        //     · extraDamage                    —— 刀系铸造（磨刀 → 君刃）、超质量体、出击的奥斯提生命、爪击成长
        //     · bodySlamBlock                  —— **全身撞击 / 罗汉手 / 水之砂暴**「伤害 = 出手那一刻的格挡」
        //     · strengthBonus                  —— 本回合**临时力量**（预备打击 / 疯狂进食 / 一心化万）
        //     · stanceMul                      —— 姿态倍率（**处于愤怒 ×2** 也算）
        //     · serpentDamage                  —— **群蛇形态**（塔罗愚：月亮 4×10 / 恐惧 6×10）
        //     · playCount                      —— 回响形态重打
        //     · playsBeforeThisTurn / discardsThisTurn / shivOverride / minionSummon / pendingMarks / pendingAccuracy
        int pendingDrop = 0,
        int pendingRise = 0,
        int extraDamage = 0,
        int bodySlamBlock = -1,
        int strengthBonus = 0,
        int stanceMul = 1,
        int serpentDamage = 0,
        int playCount = 1,
        int playsBeforeThisTurn = 0,
        int discardsThisTurn = -1,
        int shivOverride = 0,
        int pendingMarks = 0,
        int pendingAccuracy = 0,
        int shivBonus = 0,
        bool minionSummon = false)
    {
        try
        {
            // ★ v0.2.1547：预览建图（`PreviewNoCreature`）没有战斗生物也照算，否则整张图一个图标都没有。
            if (!PreviewNoCreature && (target == null || owner == null)) return new List<AbstractIntent>();
            var list = BossIntentBuilder.IntentsFor(card, target, pendingDrop, pendingRise,
                extraDamage: extraDamage,
                smokePerHit: smokePerHit, smokeHits: smokeHits,
                letterOpenerHit: letterOpenerHit, pendingStatusCards: pendingStatusCards,
                etherealBefore: etherealBefore, starHits: starHits, xHits: xHits,
                extraHits: extraHits,
                bodySlamBlock: bodySlamBlock,
                strengthBonus: strengthBonus,
                shivBonus: shivBonus,
                stanceMul: stanceMul,
                pendingMarks: pendingMarks,
                pendingAccuracy: pendingAccuracy,
                serpentDamage: serpentDamage,
                playCount: playCount,
                playsBeforeThisTurn: playsBeforeThisTurn,
                discardsThisTurn: discardsThisTurn,
                shivOverride: shivOverride,
                minionSummon: minionSummon,
                aoeFromCaller: true);
            if ((list == null || list.Count == 0) && _intentErrLogged.Count < 40)
            {
                string e0 = "?"; try { e0 = card.Id?.Entry ?? "?"; } catch { }
                if (_intentErrLogged.Add("empty:" + e0))
                    Logger.Log($"[CharBoss] 意图状态机图：{e0} 没造出任何意图（owner={owner != null} target={target != null}）");
            }
            return list ?? new List<AbstractIntent>();
        }
        catch (Exception ex)
        {
            try
            {
                string e0 = "?"; try { e0 = card.Id?.Entry ?? "?"; } catch { }
                if (_intentErrLogged.Add("err:" + e0) && _intentErrLogged.Count <= 40)
                    Logger.Log($"[CharBoss] 意图状态机图：{e0} 造意图抛异常 —— {ex.GetType().Name}: {ex.Message}");
            }
            catch { /* 纯诊断 */ }
            return new List<AbstractIntent>();
        }
    }

    private static int StatusCountOf(CardModel card)
    {
        try
        {
            int n = (int)Math.Round(ReadVar(card, "Cards"));
            if (n > 0) return n;
        }
        catch { /* 忽略 */ }
        return 1;
    }

    private static double ReadVar(CardModel card, string name)
    {
        try
        {
            if (card.DynamicVars.TryGetValue(name, out var v) && v != null) return (double)v.BaseValue;
        }
        catch { /* 忽略 */ }
        return 0d;
    }

    // ── 反射小工具 ──────────────────────────────────────────────────────────
    private static void SetProp(object obj, string name, object? value)
    {
        try
        {
            var p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.CanWrite) p.SetValue(obj, value);
            else
            {
                var f = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                f?.SetValue(obj, value);
            }
        }
        catch { /* 忽略 */ }
    }

    private static void SetList(object obj, string name, Type? elemType, List<object> items)
    {
        if (elemType == null) return;
        try
        {
            var listType = typeof(List<>).MakeGenericType(elemType);
            var list = Activator.CreateInstance(listType);
            var add = listType.GetMethod("Add");
            foreach (var it in items) add?.Invoke(list, new[] { it });
            SetProp(obj, name, list);
        }
        catch { /* 忽略 */ }
    }
}
