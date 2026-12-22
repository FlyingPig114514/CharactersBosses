using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// ★ v0.2.1547：**设置界面悬停预览用的「意图状态机」数据**（不依赖第三方模组，自己算 + 自己画）。
///
/// 用户 2026-12-22：
/// > 「你不能搞成和游戏内看到的那个是一样的吗（**当然要保证不装意图状态机也能正常显示**）
/// >   （没准可以借鉴一下实现方法？）」
///
/// 所以这里把战斗里那张图（<see cref="BuildGraph"/>）的**同一条口径**再算一遍，
/// 但结果放进我们自己的模型（<see cref="PvGraph"/>）⇒ 不装 `intentgraph2` 也能画：
///   · 逐回合的图标 = <see cref="Aggregate"/>（和战斗里同一个函数：能量账 / 跨回合 buff / 球模拟 /
///     同类合并 / 塞状态牌累加 / 给牌 / 无来源伤害 全都在里面）；
///   · 标签 = <see cref="BuildLabelLines"/>（T1、x+1… + 那回合会打的牌名）；
///   · 排版 = 与 <see cref="BuildGraph"/> 同一套「格」（80px 一格、MaxRowWidth 换行、平衡分行、
///     阶段行 / 循环另起一行）、同一套箭头几何（顺序链 + 循环回边 + 自环）。
///
/// ⚠ 与 <see cref="BuildGraph"/> 是**两份代码**（那边还要给模组造 `Graph/Move/Icon` 对象）。
///   改动图里的排版 / 箭头几何时**两边一起改**，否则设置界面里看到的图和战斗里那张会不一样。
/// </summary>
internal static partial class IntentGraphCompat
{
    /// <summary>一个图标（单位：格）。</summary>
    internal sealed class PvIcon
    {
        internal float X, Y;
        internal IntentType Type;
        internal int? Value;
        internal int Times = 1;
        internal bool Sourceless;      // 「无来源攻势」：用我们离线拼好的那张（攻势 + 为你而死徽章 + 红斜杠）
        internal bool GiveCards;       // 「给牌」：用我们那张白卡
    }

    /// <summary>一段标签（单位：格；`\n` 多行，左对齐 —— 居中已在 X 里算好）。</summary>
    internal sealed class PvLabel
    {
        internal float X, Y;
        internal string Text = string.Empty;
    }

    /// <summary>一条箭头（折线顶点，单位：格）。</summary>
    internal sealed class PvArrow
    {
        internal List<(float X, float Y)> Points = new();
    }

    /// <summary>整张图（单位：格；×80 = 像素）。</summary>
    internal sealed class PvGraph
    {
        internal float Width = 1f, Height = 1f;
        internal readonly List<PvIcon> Icons = new();
        internal readonly List<PvLabel> Labels = new();
        internal readonly List<PvArrow> Arrows = new();
        internal int Turns;
    }

    /// <summary>预览：这一回合她会打完几张牌（= 之后那些回合「累计出牌数」的增量）。</summary>
    private static int CountPlaysInTurn(BossTurn? turn, CharBossMonster boss, int turnIndex)
    {
        try
        {
            if (turn?.Cards == null) return 0;
            int n = 0;
            foreach (var sc in turn.Cards)
            {
                if (sc == null) continue;
                try { if (WillBePlayed(sc, boss, turnIndex)) n++; } catch { /* 忽略 */ }
            }
            return n;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 预览用的回合表：和战斗一样走 `Resolve`（运行期改写要生效），
    /// 但 `Resolve` 因为**战斗状态**返回「击晕」而静态表那一回合本来有牌时，退回静态表
    /// （典型：轰击储还没被唤醒 ⇒ 二阶段的 x+1 / x+2 会全变成击晕）。
    /// </summary>
    private static List<BossTurn> PreviewTurns(BossScript script)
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

    /// <summary>
    /// 给一只**不在战斗里的 Boss** 算出一张预览图。算不出来（不接管 / 没剧本）返回 null。
    /// </summary>
    internal static PvGraph? BuildPreviewGraphData(CharBossMonster boss)
    {
        try
        {
            var def = boss?.Def;
            if (def == null) return null;
            string key = def.Key ?? string.Empty;
            if (SkipDefKeys.Contains(key)) return null;                 // R11：华丽猎 / 姆忍 不接管
            var script = def.ScriptForAct(boss!.ActIndex);
            if (script == null) return null;
            // ★★ v0.2.1547（用户 2026-12-22 截图：「**这轰击储怎么 2 阶段也在晕**」）：
            //   预览用的是 `Resolve`（和战斗同一个入口），但有些 `Resolve` 的答案**取决于战斗状态** ——
            //   轰击储要等玩家打出过 5 个无色回合才「醒」，设置界面里当然没这回事
            //   ⇒ `Awake == false` ⇒ 后面每一回合都返回「被击晕」，把设计的二阶段（x+1 / x+2 的 A/B 循环）
            //   整片盖掉。这里补一条：**`Resolve` 说「击晕」而静态表那一回合是有牌的 ⇒ 预览退回静态表**
            //   （战斗里那张图仍旧走 `GraphTurns` 原样不动）。
            var turns = PreviewTurns(script);
            if (turns.Count == 0) return null;

            int n = turns.Count;

            // ① 行划分（与 BuildGraph 同一套）
            (int From, int To, int LoopTo)[]? graphRows = null;
            try
            {
                bool dreadNow = false;
                try { dreadNow = Core.DreadMode.IsActive; } catch { dreadNow = false; }
                graphRows = dreadNow ? (script.GraphRowsDread ?? script.GraphRows) : script.GraphRows;
            }
            catch { graphRows = null; }
            var rowStartAt = new HashSet<int>();
            var phaseStartAt = new HashSet<int>();
            if (graphRows != null)
            {
                foreach (var r in graphRows)
                {
                    int st = Math.Max(0, r.From - 1);
                    if (st > 0 && st < n) { rowStartAt.Add(st); phaseStartAt.Add(st); }
                }
            }
            int loopFromEff = script.LoopFrom;
            try
            {
                if (loopFromEff > 0 && script.LoopLength > 0 && loopFromEff + script.LoopLength == n)
                    loopFromEff += 1;
            }
            catch { /* 忽略 */ }
            try { if (loopFromEff > 0 && loopFromEff - 1 < n) rowStartAt.Add(loopFromEff - 1); }
            catch { /* 忽略 */ }

            // ② 每回合的图标 + 标签
            var specsByTurn = new List<List<IconSpec>>(n);
            var labelLines = new List<List<string>>(n);
            var turnWidth = new float[n];
            var labelWidth = new float[n];
            var buffsByTurn = ComputeTurnBuffs(boss, script);
            // 球位模拟：预览里没有 `OrbQueue`，按角色的基础球位数给容量
            // （否则球系 Boss 的**激发 / 回合结束球被动**图标一个都不会有）
            BossOrbSim? sharedOrbSim = null;
            try
            {
                int slots = 0;
                try
                {
                    var chType = def.CharacterType;
                    if (chType != null)
                    {
                        var ch = MegaCrit.Sts2.Core.Models.ModelDb.GetById<MegaCrit.Sts2.Core.Models.CharacterModel>(
                            MegaCrit.Sts2.Core.Models.ModelDb.GetId(chType)!);
                        if (ch != null) slots = ch.BaseOrbSlotCount;
                    }
                }
                catch { slots = 0; }
                // ★★ v0.2.1552（用户 2026-12-22：「**塔罗愚的意图状态机没有算他通过魔术师生成的充能球产生的被动伤害**」）：
                //   以前 `slots > 0` 才建球模拟 ⇒ 塔罗愚（愚者角色，基础球位 0）根本没有模拟器，
                //   「魔术师」加球位 + 生球那一路（`BossOrbSim` 里已经单独处理了 `THE_MAGICIAN`）
                //   就一步都没跑 ⇒ 图上没有球的被动伤害。现在**一律建**，容量从 0 起、由牌自己涨。
                sharedOrbSim = new BossOrbSim(null!, null);
                sharedOrbSim.SetPreviewCapacity(slots);
            }
            catch { sharedOrbSim = null; }

            bool oldNoCreature = PreviewNoCreature;
            PreviewNoCreature = true;      // ★ 没有生物也照算（否则一个图标都出不来）
            var oldBossRef = PreviewBossRef;
            PreviewBossRef = boss;         // ★ v0.2.1552：有些判定要看 Boss（例：欧米伽观的「斋戒」）
            int playsSoFar = 0;            // 到这一回合之前她已经打完了几张牌（金斧类「累计出牌」伤害要用）
            try
            {
                for (int i = 0; i < n; i++)
                {
                    PreviewPlaysBeforeTurn = playsSoFar;
                    specsByTurn.Add(Aggregate(boss, turns[i], i,
                        i < buffsByTurn.Count ? buffsByTurn[i] : null, sharedOrbSim));
                    playsSoFar += CountPlaysInTurn(turns[i], boss, i);
                    string id = TurnLabel(i, loopFromEff, script.LoopLength, script.LoopLabelOffset);
                    var lines = BuildLabelLines(id, turns[i], boss, i);
                    labelLines.Add(lines);
                    float lw = 0f;
                    foreach (var ln in lines) lw = Math.Max(lw, TextWidthCells(ln));
                    labelWidth[i] = lw;
                    turnWidth[i] = Math.Max(MoveWidth(specsByTurn[i].Count), lw);
                }
            }
            finally
            {
                PreviewNoCreature = oldNoCreature;
                PreviewBossRef = oldBossRef;
                try { BossDamagePredictor.PreviewBossPlaysOverride = -1; } catch { /* 忽略 */ }
                try { BossDamagePredictor.VirtualCalcifyBonus = 0; } catch { /* 忽略 */ }
            }

            // ③ 排版（单位 = 格；与 BuildGraph 逐行一致）
            var pos = new (float X, float LabelY, float IconY, float W)[n];
            float maxX = 0f, maxY = 0f, cursorY = 0f;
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
                    float linesI = Math.Max(1, labelLines[i].Count) * LabelLinePx / 80f;
                    float labelYi = iconY - LabelLineGap - linesI;
                    if (labelYi < labelY) labelYi = labelY;
                    pos[i] = (xx, labelYi, iconY, turnWidth[i]);
                    xx += turnWidth[i] + BlockGap;
                    if (xx - BlockGap > maxX) maxX = xx - BlockGap;
                }
                cursorY = iconY + 1f + RowGap;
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

            // ④ 图标 / 标签（单位和 BuildGraph 一样：格）
            var graph = new PvGraph { Turns = n };
            float[] iconX = new float[n];
            float[] iconW = new float[n];
            for (int i = 0; i < n; i++)
            {
                iconW[i] = MoveWidth(specsByTurn[i].Count);
                iconX[i] = pos[i].X + Math.Max(0f, (pos[i].W - iconW[i]) / 2f);
                for (int k = 0; k < specsByTurn[i].Count; k++)
                {
                    var s = specsByTurn[i][k];
                    graph.Icons.Add(new PvIcon
                    {
                        X = iconX[i] + k * IconStep,
                        Y = pos[i].IconY,
                        Type = s.Type,
                        Value = s.Value,
                        Times = Math.Max(1, s.Times),
                        Sourceless = s.Sourceless,
                        GiveCards = s.GiveCards,
                    });
                }
                float labelX = pos[i].X + (pos[i].W - labelWidth[i]) / 2f;
                if (labelLines[i].Count > 0)
                    graph.Labels.Add(new PvLabel { X = labelX, Y = pos[i].LabelY, Text = string.Join("\n", labelLines[i]) });
            }

            // ⑤ 箭头：顺序链 + 循环回边 / 自环（几何与 BuildGraph 完全相同）
            for (int i = 0; i + 1 < n; i++)
            {
                if (phaseStartAt.Contains(i + 1)) continue;
                AddPvArrow(graph.Arrows,
                    (iconX[i], pos[i].LabelY, pos[i].IconY, iconW[i]),
                    (iconX[i + 1], pos[i + 1].LabelY, pos[i + 1].IconY, iconW[i + 1]));
            }
            int loopFrom = loopFromEff, loopLen = script.LoopLength;
            if (graphRows != null)
            {
                foreach (var r in graphRows)
                {
                    int to = r.LoopTo - 1, from = Math.Min(n - 1, r.To - 1);
                    if (to < 0 || from < 0 || from >= n || to >= n) continue;
                    if (from == to)
                    {
                        float cx = pos[from].X + pos[from].W / 2f, cy = pos[from].IconY + 1f;
                        float rail = cy + RowGap * 0.5f + 0.35f;
                        AddPvArrowPath(graph.Arrows, cx + 0.35f, cy, new[] { cy, cx + 0.85f, rail, cx - 0.45f, cy });
                        if (rail + 0.3f > maxY) maxY = rail + 0.3f;
                    }
                    else
                    {
                        float fx = pos[from].X + pos[from].W / 2f, fy = pos[from].IconY + 1f;
                        float tx = pos[to].X + pos[to].W / 2f, ty = pos[to].IconY + 1f;
                        float rail = pos[from].IconY + 1f + RowGap * 0.5f + 0.3f;
                        if (ty + 0.05f > rail) rail = ty + 0.05f;
                        AddPvArrowPath(graph.Arrows, fx, fy, new[] { rail, tx, ty });
                        if (rail + 0.2f > maxY) maxY = rail + 0.2f;
                    }
                }
                loopFrom = 0; loopLen = 0;
            }
            if (loopFrom > 0 && loopLen > 0)
            {
                int from = Math.Min(n - 1, loopFrom + loopLen - 2);
                int to = loopFrom - 1;
                if (from >= 0 && to >= 0 && from < n && to < n && from != to)
                {
                    float fx = pos[from].X + pos[from].W / 2f, fy = pos[from].IconY + 1f;
                    float tx = pos[to].X + pos[to].W / 2f, ty = pos[to].IconY + 1f;
                    float rail = pos[from].IconY + 1f + RowGap * 0.5f + 0.3f;
                    if (ty + 0.05f > rail) rail = ty + 0.05f;
                    AddPvArrowPath(graph.Arrows, fx, fy, new[] { rail, tx, ty });
                    if (rail + 0.2f > maxY) maxY = rail + 0.2f;
                }
            }

            graph.Width = Math.Max(1f, maxX + PadRight);
            graph.Height = Math.Max(1f, maxY);

            int iconsTotal = 0;
            foreach (var g in graph.Icons) if (g != null) iconsTotal++;
            // 逐回合的图标清单（和战斗里那条「意图状态机图（…）：10 个回合 —— T1=[…]」一个格式，
            // 方便一眼比对「设置界面里的图和战斗里那张一不一样」）
            string perTurn = string.Empty;
            try
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    sb.Append(" T").Append(i + 1).Append("=[");
                    var sp = specsByTurn[i];
                    for (int k = 0; k < sp.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        sb.Append(sp[k].Type);
                        if (sp[k].Value.HasValue) sb.Append(' ').Append(sp[k].Value);
                        if (sp[k].Times > 1) sb.Append('x').Append(sp[k].Times);
                        if (sp[k].Sourceless) sb.Append("(无来源)");
                        if (sp[k].GiveCards) sb.Append("(给牌)");
                    }
                    sb.Append(']');
                }
                perTurn = sb.ToString();
            }
            catch { perTurn = string.Empty; }
            Logger.Log($"[CharBoss] 悬停预览图 {key}#{boss.ActIndex}：{n} 回合 " +
                       $"W={graph.Width:0.##}格 H={graph.Height:0.##}格 图标={iconsTotal} " +
                       $"标签={graph.Labels.Count} 箭头={graph.Arrows.Count} 球位={sharedOrbSim != null}");
            Logger.Log($"[CharBoss] 悬停预览图（{key}#{boss.ActIndex}）逐回合 ——{perTurn}");
            return graph;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 悬停预览图构建失败: " + e.GetType().Name + ": " + e.Message);
            return null;
        }
    }

    // ── 箭头的几何（与 BuildGraph 的 AddArrow / AddArrowPath 同一条公式）──────

    /// <summary>两个回合块之间的顺序箭头（同一行 = 一条横线；换行 = 落轨再横再落）。</summary>
    private static void AddPvArrow(List<PvArrow> arrows,
        (float X, float LabelY, float IconY, float W) from, (float X, float LabelY, float IconY, float W) to)
    {
        float x1 = from.X + from.W;
        float y1 = from.IconY + 0.5f;
        float x2 = to.X;
        float y2 = to.IconY + 0.5f;
        if (Math.Abs(from.IconY - to.IconY) < 0.01f)
        {
            AddPvArrowPath(arrows, x1, y1, new[] { y1, x2 });
            return;
        }
        float rail = from.IconY + 1f + RowGap * 0.5f;
        AddPvArrowPath(arrows, x1, y1, new[] { rail, x2, y2 });
    }

    /// <summary>
    /// 起点 (x0,y0)，<paramref name="rest"/> 依次是「新的 Y、新的 X、新的 Y …」（先竖后横）——
    /// 与模组的 `Arrow.Path` 编码一致，只是这里直接存成折线顶点。
    /// </summary>
    private static void AddPvArrowPath(List<PvArrow> arrows, float x0, float y0, float[] rest)
    {
        if (rest == null || rest.Length == 0) return;
        var a = new PvArrow();
        float nx = x0, ny = y0;
        a.Points.Add((nx, ny));
        for (int i = 0; i < rest.Length; i++)
        {
            if (i % 2 == 0) ny = rest[i]; else nx = rest[i];
            a.Points.Add((nx, ny));
        }
        arrows.Add(a);
    }
}
