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
    private const float BlockGap = 0.35f;        // 两个回合之间的空隙（格）
    private const float RowStep = 1.5f;          // 行距（格）
    private const float LabelOffset = 0.2f;      // 回合名标签相对回合格子的 Y 偏移
    private const float MaxRowWidth = 7f;        // 一行的最大宽度（格）⇒ 560 px
    private const float PadRight = 0.2f;         // 图宽右留白（格）

    /// <summary>一个图标的规格（聚合产物）。</summary>
    private struct IconSpec
    {
        internal IntentType Type;
        internal int? Value;
        internal int Times;
        internal string ValueText;
        internal string TimesText;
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

        // ① 先把每个回合的图标聚合出来（布局要用到每回合的宽度）
        var specsByTurn = new List<List<IconSpec>>(n);
        for (int i = 0; i < n; i++) specsByTurn.Add(Aggregate(boss, turns[i]));

        // ② 布局（单位 = 格）：一行放不下就换行
        var pos = new (float X, float Y, float W)[n];
        float cursorX = 0f, maxX = 0f, maxY = 0f;
        int row = 0;
        for (int i = 0; i < n; i++)
        {
            float w = MoveWidth(specsByTurn[i].Count);
            if (cursorX > 0f && cursorX + w > MaxRowWidth) { row++; cursorX = 0f; }
            float y = row * RowStep;
            pos[i] = (cursorX, y, w);
            cursorX += w + BlockGap;
            if (cursorX > maxX) maxX = cursorX;
            if (y + RowStep > maxY) maxY = y + RowStep;
        }

        var moves = new List<object>(n);
        var arrows = new List<object>();
        var labels = new List<object>();
        for (int i = 0; i < n; i++)
        {
            var turn = turns[i];
            var specs = specsByTurn[i];
            var icons = MakeIcons(specs, pos[i].X, pos[i].Y);
            string id = TurnLabel(i, script.LoopFrom, script.LoopLength);
            var move = MakeMove(id, turn.Note ?? id, pos[i].X, pos[i].Y, icons);
            if (move != null) moves.Add(move);
            string text = id + (string.IsNullOrEmpty(turn.Note) ? "" : "· " + turn.Note);
            float labelX = pos[i].X + pos[i].W / 2f;
            var label = MakeLabel(labelX, pos[i].Y + LabelOffset, text);
            if (label != null)
            {
                labels.Add(label);
                float right = labelX + LabelWidth(text) / 2f;
                if (right > maxX) maxX = right;
            }
        }

        // 箭头：顺序链 + 循环回边（R1）—— 坐标同样是「格」
        for (int i = 0; i + 1 < n; i++)
        {
            AddArrow(arrows, pos[i], pos[i + 1]);
        }
        int loopFrom = script.LoopFrom, loopLen = script.LoopLength;
        if (loopFrom > 0 && loopLen > 0)
        {
            int from = Math.Min(n - 1, loopFrom + loopLen - 2);
            int to = loopFrom - 1;
            if (from >= 0 && to >= 0 && from < n && to < n && from != to)
            {
                // 循环回边：从「from」格子底边走一格下行，横着回到「to」格子底下再上去
                float fx = pos[from].X + pos[from].W / 2f, fy = pos[from].Y + 1f;
                float tx = pos[to].X + pos[to].W / 2f, ty = pos[to].Y + 1f;
                float rail = Math.Max(fy, ty) + 0.35f;
                AddArrowPath(arrows, new[] { fx, fy, fx, rail, tx, rail, tx, ty });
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

    /// <summary>标签文字大致占多宽（格）。字号 15：中文约 15px/字、西文约 8px/字。</summary>
    private static float LabelWidth(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float px = 0f;
        foreach (char c in text) px += c > 0x2E80 ? 15f : 8f;
        return px / 80f;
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

    /// <summary>相邻两个回合之间的箭头（格坐标）：同一行画直线，换行就折下去。</summary>
    private static void AddArrow(List<object> arrows, (float X, float Y, float W) from, (float X, float Y, float W) to)
    {
        float x1 = from.X + from.W, y1 = from.Y + 0.5f;
        float x2 = to.X, y2 = to.Y + 0.5f;
        if (Math.Abs(from.Y - to.Y) < 0.01f)
        {
            AddArrowPath(arrows, new[] { x1, y1, x2, y2 });
        }
        else
        {
            // 换行：从「from」右边出来 → 往下到下一行的中线 → 再向右进「to」左边
            float midX = x1 + 0.15f;
            AddArrowPath(arrows, new[] { x1, y1, midX, y1, midX, y2, x2, y2 });
        }
    }

    private static void AddArrowPath(List<object> arrows, float[] path)
    {
        if (_cArrow == null || path == null || path.Length < 4) return;
        try
        {
            // Arrow(float[] Path, string? RelativeTo)：折线（成对的 {x,y}，单位 = 格）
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
                else if (name == "Align") args[i] = "center";   // 原版 AddMoveName 就是这么写的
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
    private static List<IconSpec> Aggregate(CharBossMonster boss, BossTurn turn)
    {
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

        foreach (var sc in turn.Cards)
        {
            if (sc == null || sc.Card == null) continue;
            CardModel? card = null;
            try
            {
                card = ResolveCard(sc, owner);
                if (card == null) continue;
                var before = statusCards;
                var intents = SafeIntents(card, target, owner);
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
                        specs.Add(new IconSpec
                        {
                            Type = IntentType.Attack,
                            Value = dmg > 0 ? dmg : null,
                            Times = hits,
                        });
                        continue;
                    }
                    if (type == IntentType.StatusCard)
                    {
                        // R3：塞状态牌 —— 累加张数，整个回合只出一个
                        hasStatus = true;
                        statusCards += Math.Max(1, StatusCountOf(card));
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

    private static CardModel? ResolveCard(ScriptCard sc, Creature? owner)
    {
        try
        {
            var type = sc.Card;
            if (type == null) return null;
            var id = ModelDb.GetId(type);
            if (id == null) return null;
            var proto = ModelDb.GetById<CardModel>(id);
            return proto;
        }
        catch { return null; }
    }

    private static List<AbstractIntent> SafeIntents(CardModel card, Creature? target, Creature? owner)
    {
        try
        {
            if (target == null || owner == null) return new List<AbstractIntent>();
            return BossIntentBuilder.IntentsFor(card, target, 0, 0) ?? new List<AbstractIntent>();
        }
        catch { return new List<AbstractIntent>(); }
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
