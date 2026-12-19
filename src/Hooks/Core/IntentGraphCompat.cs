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
    private const float NodeW = 130f;
    private const float NodeH = 120f;
    private const float IconGap = 34f;
    private const int PerRow = 5;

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
        var moves = new List<object>(n);
        var arrows = new List<object>();
        var labels = new List<object>();

        var pos = new (float X, float Y)[n];
        for (int i = 0; i < n; i++)
        {
            int row = i / PerRow, col = i % PerRow;
            pos[i] = (col * NodeW + 40f, row * NodeH + 70f);
        }

        for (int i = 0; i < n; i++)
        {
            var turn = turns[i];
            var specs = Aggregate(boss, turn);
            var icons = MakeIcons(specs, pos[i].X, pos[i].Y);
            string id = TurnLabel(i, script.LoopFrom, script.LoopLength);
            var move = MakeMove(id, turn.Note ?? id, pos[i].X, pos[i].Y, icons);
            if (move != null) moves.Add(move);
            var label = MakeLabel(pos[i].X, pos[i].Y - 22f, id + (string.IsNullOrEmpty(turn.Note) ? "" : "· " + turn.Note));
            if (label != null) labels.Add(label);
        }

        // 箭头：顺序链 + 循环回边（R1）
        for (int i = 0; i + 1 < n; i++) AddArrow(arrows, pos[i], pos[i + 1], i + 1 < n - 1 ? i + 1 : -1);
        int loopFrom = script.LoopFrom, loopLen = script.LoopLength;
        if (loopFrom > 0 && loopLen > 0)
        {
            int from = Math.Min(n - 1, loopFrom + loopLen - 2);
            int to = loopFrom - 1;
            if (from >= 0 && to >= 0 && from < n && to < n && from != to) AddArrow(arrows, pos[from], pos[to], to);
        }

        try
        {
            var graph = Activator.CreateInstance(_tGraph);
            if (graph == null) return null;
            int rows = (n + PerRow - 1) / PerRow;
            SetProp(graph, "Width", PerRow * NodeW + 80f);
            SetProp(graph, "Height", rows * NodeH + 140f);
            SetList(graph, "Moves", _tMove!, moves);
            SetList(graph, "Arrows", _tArrow, arrows);
            SetList(graph, "Labels", _tLabel, labels);
            return graph;
        }
        catch { return null; }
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

    private static void AddArrow(List<object> arrows, (float X, float Y) from, (float X, float Y) to, int toIndexOut)
    {
        if (_cArrow == null) return;
        try
        {
            // Arrow(float[] Path, string? RelativeTo)：折线（起 → 折点 → 终）
            bool sameRow = Math.Abs(from.Y - to.Y) < 1f;
            float[] path;
            if (sameRow)
            {
                path = new[] { from.X, from.Y, to.X, to.Y };
            }
            else
            {
                float midX = from.X + NodeW * 0.5f;
                float midY = to.Y + NodeH * 0.5f;
                path = new[] { from.X, from.Y, midX, midY, to.X, to.Y };
            }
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
                else if (name == "Align") args[i] = "left";
                else if (name == "FontSize") args[i] = 14;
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
                        case "X": args[k] = baseX + i * IconGap; break;
                        case "Y": args[k] = baseY + 40f; break;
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
