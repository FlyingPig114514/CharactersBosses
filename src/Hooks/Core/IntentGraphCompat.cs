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
internal static class IntentGraphCompat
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
                if (pi?.GetValue(v) is Godot.Node panel && !_panels.Contains(panel)) _panels.Add(panel);
            }
        }
        catch { /* 纯显示 */ }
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

    private static bool DrawGlowPrefix(object __instance, object[] __args)
    {
        try
        {
            if (_mDrawMoveGlow == null || __instance == null || __args == null || __args.Length == 0) return true;
            if (__args[0] is not System.Collections.IList moves || moves.Count == 0) return true;
            var monsterProp = __instance.GetType().GetProperty("Monster",
                BindingFlags.Public | BindingFlags.Instance);
            if (monsterProp?.GetValue(__instance) is not Monsters.CharBossMonster boss) return true;   // 不是我们的 Boss ⇒ 交回原版

            var script = boss.Def?.ScriptForAct(boss.ActIndex);
            if (script == null) return true;
            int turn = Math.Max(1, boss.TurnNumber) - 1;          // 0 起；玩家回合里 TurnNumber 已经是「即将到来的那一回合」
            int n = moves.Count;
            if (turn < 0) turn = 0;
            if (turn >= n) turn = n - 1;
            string id = TurnLabel(turn, script.LoopFrom, script.LoopLength);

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
    private const int MaxLabelHalfChars = 20;    // 标签每行最多「半角字数」（汉字算 2）⇒ 10 个汉字
    // ⚠ 不要给备注设长度上限（v0.2.1415）：用户 2026-12-19「为什么有的写一半就省略号了」——
    //   原版 `DrawLabel` 本来就支持 `\n` 多行，折行就够了，截断是我自己多加的，已去掉。
    private const float MaxRowWidth = 16f;       // 一行的最大宽度（格）⇒ 1280 px（v0.2.1426：10.5 时回合铺太多行，面板顶到屏幕外）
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
    }

    private static object? BuildGraph(CharBossMonster boss)
    {
        if (_tGraph == null || _cMove == null || _cIcon == null) return null;
        var def = boss.Def;
        if (def == null) return null;
        string key = def.Key ?? string.Empty;
        if (SkipDefKeys.Contains(key)) return null;                 // R11
        var script = def.ScriptForAct(boss.ActIndex);
        if (script == null) return null;                            // 没剧本（姆忍那类）已跳过；其余 AI Boss 先不接管
        var turns = script.Turns;
        if (turns.Count == 0) return null;

        int n = turns.Count;

        // ① 每个回合的图标（布局要用到宽度）+ 标签文字（要按行数占高度）
        var specsByTurn = new List<List<IconSpec>>(n);
        var labelLines = new List<List<string>>(n);
        var turnWidth = new float[n];
        var labelWidth = new float[n];
        for (int i = 0; i < n; i++)
        {
            specsByTurn.Add(Aggregate(boss, turns[i], i));
            string id = TurnLabel(i, script.LoopFrom, script.LoopLength);
            var lines = BuildLabelLines(id, turns[i]);
            labelLines.Add(lines);
            float lw = 0f;
            foreach (var ln in lines) lw = Math.Max(lw, TextWidthCells(ln));
            labelWidth[i] = lw;
            turnWidth[i] = Math.Max(MoveWidth(specsByTurn[i].Count), lw);
        }

        // ② 布局（单位 = 格）：一行放不下就换行；每行上面先放「标签块」再放图标格
        var pos = new (float X, float LabelY, float IconY, float W)[n];
        float maxX = 0f, maxY = 0f, cursorY = 0f;
        int rowStart = 0;
        while (rowStart < n)
        {
            int rowEnd = rowStart;
            float x = 0f;
            while (rowEnd < n)
            {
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
                pos[i] = (xx, labelY, iconY, turnWidth[i]);
                xx += turnWidth[i] + BlockGap;
                if (xx - BlockGap > maxX) maxX = xx - BlockGap;
            }
            cursorY = iconY + 1f + RowGap;
            if (cursorY > maxY) maxY = cursorY;
            rowStart = rowEnd;
        }

        // ★ 诊断（每只 Boss 每档只打一次）：图里到底聚合出了哪些图标
        LogSpecsOnce(key, boss.ActIndex, turns, specsByTurn);

        var moves = new List<object>(n);
        var arrows = new List<object>();
        var labels = new List<object>();
        for (int i = 0; i < n; i++)
        {
            var turn = turns[i];
            var icons = MakeIcons(specsByTurn[i], pos[i].X, pos[i].IconY);
            string id = TurnLabel(i, script.LoopFrom, script.LoopLength);
            var move = MakeMove(id, id, pos[i].X, pos[i].IconY, icons);
            if (move != null) moves.Add(move);
            // 标签左对齐（原版多行 + center 会把整段宽算错），X 自己居中到回合块上
            float labelX = pos[i].X + (pos[i].W - labelWidth[i]) / 2f;
            var label = MakeLabel(labelX, pos[i].LabelY, string.Join("\n", labelLines[i]));
            if (label != null) labels.Add(label);
        }

        // 箭头：顺序链 + 循环回边（R1）
        for (int i = 0; i + 1 < n; i++) AddArrow(arrows, pos[i], pos[i + 1]);
        int loopFrom = script.LoopFrom, loopLen = script.LoopLength;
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
            return graph;
        }
        catch { return null; }
    }

    /// <summary>一个回合占的宽度（格）。照原版 <c>GetMoveWidth</c>：图标重叠 0.33 格。</summary>
    private static float MoveWidth(int iconCount)
    {
        if (iconCount <= 0) return 1f;
        return iconCount + (iconCount - 1) * -0.33f;
    }

    private static readonly HashSet<string> _specLogged = new(StringComparer.Ordinal);

    /// <summary>
    /// 诊断：每只 Boss 每档只打一次，把「每回合聚合出哪些图标」写进 mod_log（用户 2026-12-19：
    /// 「攻势呢？伤害呢？」—— 用来分辨是**没聚合出来**还是**聚合了但界面没画**）。
    /// </summary>
    private static void LogSpecsOnce(string key, int act, List<BossTurn> turns, List<List<IconSpec>> specsByTurn)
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
    private static List<string> BuildLabelLines(string id, BossTurn? turn)
    {
        var lines = new List<string> { id };
        string text = (turn?.Note ?? string.Empty).Trim();
        // ★ v0.2.1414/1416（用户 2026-12-19：「第一回合的卡牌名字没有显示」「这怎么只有煤灰，牌呢？」）：
        //   备注**只有**剧本作者写的那句（第 1 回合直接是空串、第 6 回合只写「洗牌：大～抱抱…」），
        //   所以现在把**这一回合的卡牌名字**也补进去：备注里已经点过名的不重复加，
        //   没点过的（空备注 / 只写了特殊效果的那几回合）就另起一行补上。
        string cards = NoteFromCards(turn);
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
        if (text.Length == 0) return lines;

        foreach (var seg in text.Split('\n'))
        {
            float used = 0f;
            string cur = string.Empty;
            foreach (char c in seg)
            {
                float w = c > 0x2E80 ? 2f : 1f;              // 半角字数
                if (used + w > MaxLabelHalfChars && cur.Length > 0)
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
    /// 这张剧本牌**会不会被打出去**（用户 2026-12-19：「只应该写会被打出的卡牌」）。
    /// 不会打的四种：留到下回合（`HoldInstead`）、被丢掉（`DiscardInstead*`）、被烧掉（`Burned`）、
    /// 纯展示牌（`DisplayOnly` 且没写 `AutoPlayed`）。
    /// </summary>
    private static bool WillBePlayed(ScriptCard? sc)
    {
        try
        {
            if (sc == null) return false;
            if (sc.HoldInstead) return false;
            if (sc.DiscardInstead || sc.DiscardInsteadWhenMultiplayer || sc.DiscardInsteadSingleOnly) return false;
            if (sc.Burned) return false;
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

    /// <summary>一张剧本牌的中文名（升级带 `+`）。</summary>
    private static string CardTitle(ScriptCard? sc)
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
        if (one.Length > 0 && sc.Upgraded) one += "+";
        return one;
    }

    /// <summary>这一回合**真会被打出**的卡牌名字（`强撑、防御`）—— 留手 / 被丢 / 被烧 / 纯展示的不列。</summary>
    private static string NoteFromCards(BossTurn? turn)
    {
        try
        {
            if (turn?.Cards == null || turn.Cards.Count == 0) return string.Empty;
            var names = new List<string>();
            foreach (var sc in turn.Cards)
            {
                if (!WillBePlayed(sc)) continue;
                string one = CardTitle(sc);
                if (one.Length > 0) names.Add(one);
            }
            return string.Join("、", names);
        }
        catch { return string.Empty; }
    }

    private static string TurnLabel(int index, int loopFrom, int loopLength)
    {
        int turn = index + 1;
        if (loopFrom > 0 && loopLength > 0 && turn >= loopFrom)
        {
            int offset = turn - loopFrom;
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
                        case "ImageResourcePath": args[k] = s.ImagePath ?? string.Empty; break;
                        case "MoveDetailType":
                            args[k] = (s.ImagePath != null && s.ImagePath.Length > 0)
                                ? Enum.Parse(pt, "Power")
                                : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
                            break;
                        default: args[k] = pt.IsValueType ? Activator.CreateInstance(pt) : null; break;
                    }
                }
                arr.SetValue(_cIcon.Invoke(args), i);
            }
            catch { /* 这个图标跳过 */ }
        }
        return arr;
    }

    // ── 图标聚合（R2–R7）──────────────────────────────────────────────────
    private static List<IconSpec> Aggregate(CharBossMonster boss, BossTurn turn, int turnIndex = -1)
    {
        // ★★ v0.2.1427（用户 2026-12-19）：**当前回合直接用规划器算好的那份意图**
        //   （`BossScriptPlanner.Plan` 的 `PlannedPlay.Intents` —— 带全套「本回合累计」上下文：
        //     临时集中 / 临时力量 / 冰雹风暴 / 雷霆 / 弹幕齐射段数 / 开信刀 / 烟囱 …）。
        //   其余回合没有对应的 `PlayerCombatState`，仍旧走下面那套近似。
        //   用户口径：**只算本回合内的临时加成**，不算永久力量 / 永久集中，铸造也不计 ——
        //   规划器本身就是这么算的（它只把「本回合计划里会到账的」预补进去）。
        List<List<AbstractIntent>>? exact = null;
        try
        {
            if (turnIndex >= 0 && boss.TurnNumber > 0 && turnIndex == boss.TurnNumber - 1)
            {
                var plan = boss.Plan;
                if (plan != null && plan.Count > 0)
                {
                    exact = new List<List<AbstractIntent>>(plan.Count);
                    foreach (var play in plan) exact.Add(play?.Intents ?? new List<AbstractIntent>());
                }
            }
        }
        catch { exact = null; }
        int playOrd = 0;
        var specs = new List<IconSpec>();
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

        // ★ v0.2.1414（用户 2026-12-19：「没有显示烟囱的伤害」）：
        //   以前 `IntentsFor(card, target, 0, 0)` 把**所有累计参数都写成 0** ⇒ 烟囱 / 开信刀 / 塞状态牌
        //   这些「按本回合前面几张牌累出来的数」全丢了。这里照 `BossScriptPlanner` 逐张牌累计同一套账。
        int smStackThisTurn = 0;    // 烟囱：本回合打出去之后，每生成 1 张状态牌打多少
        int statusesThisTurn = 0;   // 本回合已经/将要生成的状态牌张数
        int skillsThisTurn = 0;     // 本回合已经打出的技能牌张数（开信刀的计数）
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
        Type[]? upgradesThisTurn = null;
        try
        {
            var def2 = boss.Def;
            var sc2 = def2?.ScriptForAct(boss.ActIndex);
            if (sc2 != null)
            {
                var list = new List<Type>();
                try { foreach (var t in sc2.UpgradeSetFor(sc2.CycleAt(Math.Max(1, turnIndex + 1)))) if (t != null) list.Add(t); }
                catch { /* 忽略 */ }
                try { foreach (var t in boss.AscensionUpgradeTypes()) if (t != null && !list.Contains(t)) list.Add(t); }
                catch { /* 忽略 */ }
                // ⚠ `PersistentlyUpgradedTypes()` 是 protected，这里取不到 —— 少这一项只影响
                //   「跨回合常驻升级」那种牌（能量汲取），先不接。
                if (list.Count > 0) upgradesThisTurn = list.ToArray();
            }
        }
        catch { upgradesThisTurn = null; }

        // ★★ v0.2.1425（用户 2026-12-19：「故障机器人 boss 的意图中没有包含充能球的伤害」）：
        //   **充能球那一段不在 `IntentsFor` 里** —— 激发 / 生成球的伤害是 `BossScriptPlanner`
        //   用 `BossOrbSim` 按剧本逐张牌 `Predict` 再 `AppendIntents` 追加的，
        //   而状态机图只调 `IntentsFor` ⇒ 球伤全丢（图上只剩守势 / 强化）。
        //   这里照规划器同一套做：每回合一份 `BossOrbSim`，按剧本顺序模拟。
        BossOrbSim? orbSim = null;
        int orbEnergy = 0;
        try
        {
            var pcs = boss.Shadow?.PlayerCombatState;
            if (pcs != null) orbSim = new BossOrbSim(boss.Creature, pcs.OrbQueue);
            orbEnergy = Math.Max(0, turn.Energy);
        }
        catch { orbSim = null; }

        foreach (var sc in turn.Cards)
        {
            if (sc == null || sc.Card == null) continue;
            CardModel? card = null;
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
                bool playedHere = WillBePlayed(sc);
                bool usedExact = exact != null && playedHere && playOrd < exact.Count;
                var intents = usedExact
                    ? exact![playOrd]
                    : SafeIntents(card, target, owner,
                        smokePerHit: smStackThisTurn,
                        smokeHits: Core.StatusBossMath.StatusCardsGenerated(card),
                        letterOpenerHit: Core.StatusBossMath.IsSkillForLetterOpener(card, skillsThisTurn) ? loDamage : 0,
                        pendingStatusCards: statusesThisTurn,
                        etherealBefore: etherealPlanned,
                        starHits: SafeEntryOf(card) == "RADIATE" ? starsGainedThisTurn : -1,
                        xHits: IsXCost(card) ? Math.Max(1, orbEnergy) : 0,
                        // ★ v0.2.1430（用户 2026-12-19：「没有考虑**弹幕齐射**的段数，类似散射炮」）：
                        //   `Barrage` 的段数 = **她此刻场上充能球数**，由原版 `CalculatedHits` 乘子读
                        //   **真实球队列**算 —— `BossOrbSim` 的模拟没参与 ⇒ 图上拿到的是「此刻」的球数。
                        //   这里把「模拟到这张牌时的球数 − 此刻球数」的差补进 `extraHits`（`hits += extraHits`）。
                        //   ⚠ 只补正差：模拟后球变少（被激发）时 `extraHits` 会被 `Math.Max(0,…)` 夹掉，
                        //   那种回合仍会高估（下轮再改成直接覆盖 `hits`）。
                        extraHits: BarrageDelta(card, orbSim));
                if (playedHere) playOrd++;
                // 充能球（激发 / 生成）—— 照 `BossScriptPlanner` 同一套模拟，把球伤挂到这张牌底下
                // （**当前回合用的就是规划器那份**，球伤已经在里面了，再加就双份 ⇒ 跳过 AppendIntents，
                //   但 `Predict` 还是要跑：下面算「回合结束的球被动」要用它。）
                if (orbSim != null)
                {
                    try
                    {
                        int xE = 0;
                        try { if (card.EnergyCost.CostsX) xE = Math.Max(1, orbEnergy); } catch { xE = 0; }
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
                        if (dmg <= 0) dmg = (int)Math.Round(ReadVar(card, "Damage"));
                        // ★★ v0.2.1433（用户 2026-12-19 截图：「意图状态机界面里无来源伤害是有两把短剑」）：
                        //   `Icon.ImageResourcePath` 在 Intent Graph 里是**叠在原版图标上的附加图**
                        //   （`DrawIcon` 先画按 IntentType 的原版图标，再 `TryDrawDetailedIconIntent` 画这张），
                        //   **替换不了** ⇒ 那一格变成「原版攻势短剑 + 我们的图（里面又是一把匕首+徽章）」=两把短剑。
                        //   所以图里**不再填 ImagePath**，回原版攻势图标（一格一个，干净）；
                        //   手牌栏那边仍然是「剑 + 为你而死徽章 + 红斜杠」那个图标（`GetAnimation`/`IntentAnimData`）。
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
            try
            {
                statusesThisTurn += Core.StatusBossMath.StatusCardsGenerated(card);
                if (Core.StatusBossMath.IsSkill(card)) skillsThisTurn++;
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
                // 粗略扣能量（只用来给 X 费牌估 X）
                try
                {
                    if (!IsXCost(card))
                    {
                        int c = 0;
                        try { if (card.DynamicVars.TryGetValue("Cost", out var cv) && cv != null) c = (int)Math.Round(cv.BaseValue); }
                        catch { c = 0; }
                        if (c > 0) orbEnergy = Math.Max(0, orbEnergy - c);
                    }
                    else orbEnergy = 0;
                }
                catch { /* 忽略 */ }
                if (smStackThisTurn <= 0 && Core.StatusBossMath.IsSmokestackCard(card))
                    smStackThisTurn = Core.StatusBossMath.CardSmokestackDamage(card);
            }
            catch { /* 纯显示 */ }
        }
        // ★ v0.2.1426（用户 2026-12-19：「没显示这 4 点」——那 4 点是**回合结束的充能球被动**）：
        //   球被动不在任何一张牌下面（原版画在手牌栏的「独立意图」行）⇒ 图里那一回合单独补一个图标。
        if (orbSim != null)
        {
            try
            {
                int passiveSingle = 0, passiveAoe = 0;
                foreach (var orb in orbSim.RemainingOrbs)
                {
                    if (orb == null) continue;
                    int v = 0;
                    try { v = (int)Math.Round((double)orb.PassiveVal); } catch { v = 0; }
                    if (v <= 0) continue;
                    if (orb is MegaCrit.Sts2.Core.Models.Orbs.GlassOrb) passiveAoe += v;
                    else if (orb is MegaCrit.Sts2.Core.Models.Orbs.LightningOrb) passiveSingle += v;
                }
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
        return specs;
    }

    private static CardModel? ResolveCard(ScriptCard sc, CharBossMonster? boss)
    {
        try
        {
            var type = sc.Card;
            if (type == null) return null;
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
            try { if (sc.Upgraded && !probe.IsUpgraded) probe.UpgradeInternal(); } catch { /* 忽略 */ }
            try { if (sc.DamageOverride > 0) probe.DynamicVars.Damage.BaseValue = sc.DamageOverride; } catch { /* 忽略 */ }
            try { if (sc.BlockOverride > 0) probe.DynamicVars["Block"].BaseValue = sc.BlockOverride; } catch { /* 忽略 */ }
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
    /// </summary>
    private static int BarrageDelta(CardModel? card, BossOrbSim? orbSim)
    {
        try
        {
            if (orbSim == null || SafeEntryOf(card) != "BARRAGE") return 0;
            int simOrbs = orbSim.RemainingOrbs.Count;
            int realOrbs = 0;
            try { realOrbs = card?.Owner?.PlayerCombatState?.OrbQueue?.Orbs?.Count ?? 0; } catch { realOrbs = 0; }
            return Math.Max(0, simOrbs - realOrbs);
        }
        catch { return 0; }
    }

    private static List<AbstractIntent> SafeIntents(CardModel card, Creature? target, Creature? owner,
        int smokePerHit = 0, int smokeHits = 0, int letterOpenerHit = 0, int pendingStatusCards = 0,
        int etherealBefore = 0, int starHits = -1, int xHits = 0, int extraHits = 0)
    {
        try
        {
            if (target == null || owner == null) return new List<AbstractIntent>();
            var list = BossIntentBuilder.IntentsFor(card, target, 0, 0,
                smokePerHit: smokePerHit, smokeHits: smokeHits,
                letterOpenerHit: letterOpenerHit, pendingStatusCards: pendingStatusCards,
                etherealBefore: etherealBefore, starHits: starHits, xHits: xHits,
                extraHits: extraHits,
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
