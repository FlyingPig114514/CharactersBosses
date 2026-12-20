using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;
using CharacterBosses.Powers;

namespace CharacterBosses.UI;

/// <summary>
/// **砂忍（`NINJA_SAND`）：「玩家接下来会吃到的两个负面」图标预览**
/// （v0.2.1526，用户 2026-12-21：「在蕾忍右侧整一个ui，显示玩家下二次会获得的debuff的图标
///   （类似华丽猎的下两张卡牌预览）」）。
///
/// 一、为什么预览能等于实际 —— 先把「随机」换成**排好队**：
///   原来 `SandSabiPower.AfterCardPlayed` 是 `Random.Shared.Next(pool.Length)`，
///   那东西**没法预览**（下一秒抽到什么都算不出来）。现在那颗 Power 里维护一条
///   **洗好的队列**（<see cref="SandSabiPower.PeekNext"/>）：
///   池子（60 个原版 debuff）洗一副、从前往后发，发完再洗一副接着发。
///   吃负面时**从队头取**、预览**只看队头两张** ⇒ 屏幕上的两个图标就是接下来真会吃的两个。
///
/// 二、画什么 —— 全部用**原版自己的资源**，不新造贴图：
///   · 图标 = `ModelDb.GetById&lt;PowerModel&gt;` 那颗原版 Power 的 `Icon`
///     （就是游戏里它显示在状态栏上的那张图）；
///   · 悬停文字 = 那颗 Power 的 `Title` + `Description`（`LocString.GetFormattedText()`）；
///   · 下面一行字：「下两次负面」/「下一次负面」（和华丽猎那条「下两张牌」同一个口径）。
///
/// 三、摆在哪 —— 和华丽猎那条「下两张牌」**同一行**：
///   手牌栏里、**能量栏正下方**（其它 Boss 放「回合结束伤害预览」的那一行），
///   位置公式直接复用 <see cref="BossSlyPreview.Place"/> 的那套锚点
///   （`panel.LastEnergyCenterX` ← 拿不到就退 `panel.Size.X * 0.5` ← 再退立绘锚点）。
///   若以后要挪到「她右侧」，只改 <see cref="OffsetX"/> 一个常量（正数往右、负数往左）。
///
/// 四、刷新：由 `BossHandPanel.OnFrame` 每帧调 <see cref="Refresh"/>；
///   签名（`下两次是谁 + 张数`）没变就**只跟位**、不重建节点。全部 try/catch，纯显示。
/// </summary>
internal static class BossSandPreview
{
    /// <summary>预览条的名字。</summary>
    private const string StripName = "SandSabiPreview";

    /// <summary>一个图标多大（正方形，像素）。原版 Power 图标是 64×64，这里压到 46 —— 比小卡面（47.6）略窄。</summary>
    private const float IconSize = 46f;

    private const float IconGap = 8f;

    /// <summary>预览几个（用户口径：「下二次会获得的」= 2 个）。</summary>
    private const int PreviewCount = 2;

    /// <summary>整条预览相对「能量栏正中」的水平偏移（0 = 正好在能量栏下面）。</summary>
    private const float OffsetX = 0f;

    /// <summary>垂直微调（和华丽猎那条保持同一行：`0`）。</summary>
    private const float OffsetY = 0f;

    private static readonly Dictionary<CharBossMonster, Control> Strips = new();
    private static readonly Dictionary<CharBossMonster, string> Signatures = new();

    private static int _logs;
    private static int _placeLogs;

    private static void Log(string message)
    {
        try { Logger.Log(message); } catch { /* 忽略 */ }
    }

    /// <summary>每帧刷新（`BossHandPanel.OnFrame` 调）。</summary>
    internal static void Refresh(CharBossMonster? boss, BossHandPanel? panel)
    {
        try
        {
            if (boss == null || panel == null) return;
            var sabi = SabiOf(boss);
            if (sabi == null) { ClearFor(boss); return; }

            List<Type> next = sabi.PeekNext(PreviewCount);
            if (next.Count == 0) { ClearFor(boss); return; }

            var sb = new System.Text.StringBuilder();
            foreach (var t in next) sb.Append(t.Name).Append('|');
            string sig = sb.ToString();
            if (!Signatures.TryGetValue(boss, out var prev) || !string.Equals(prev, sig, StringComparison.Ordinal))
            {
                Signatures[boss] = sig;
                BuildStrip(boss, panel, next);
                if (_logs++ < 40)
                {
                    var names = new List<string>();
                    foreach (var t in next) names.Add(ZhNameOf(t.Name));
                    Log("[CharBoss] 砂忍负面预览 ⇒ 接下来两个 = [" + string.Join(", ", names) + "]" +
                        "（和实际发放同一个队列，见 SandSabiPower.TakeNext）");
                }
            }
            Place(panel, boss);
        }
        catch (Exception e)
        {
            if (_logs++ < 10) Log("[CharBoss] 砂忍负面预览刷新失败（纯显示）: " + e.Message);
        }
    }

    /// <summary>这只 Boss 身上的 `SandSabiPower`（不是砂忍就 null）。</summary>
    private static SandSabiPower? SabiOf(CharBossMonster? boss)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive) return null;
            return creature.GetPower<SandSabiPower>();
        }
        catch { return null; }
    }

    private static string ZhNameOf(string typeName)
    {
        try { return SandSabiPower.ZhOf(typeName) ?? typeName; } catch { return typeName; }
    }

    /// <summary>重建那排图标（0~2 个）+ 正下方居中的「下两次负面 / 下一次负面」。</summary>
    private static void BuildStrip(CharBossMonster boss, BossHandPanel panel, List<Type> types)
    {
        try
        {
            Control? strip = null;
            if (Strips.TryGetValue(boss, out var old) && old != null && GodotObject.IsInstanceValid(old)) strip = old;
            if (strip == null)
            {
                strip = new Control { Name = StripName, MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.AddChild(strip);
                Strips[boss] = strip;
            }

            foreach (var child in strip.GetChildren())
            {
                if (child is Node n && GodotObject.IsInstanceValid(n)) n.QueueFree();
            }

            float x = 0f;
            int shown = 0;
            foreach (var type in types)
            {
                var icon = IconOf(type);
                if (icon == null) continue;

                // 用 PanelContainer/TextureRect：图标本体一个 TextureRect，鼠标穿透关掉（要能悬停看说明）
                var cell = new Control
                {
                    Name = "SabiIcon" + shown,
                    MouseFilter = Control.MouseFilterEnum.Stop,
                    Position = new Vector2(x, 0f),
                    Size = new Vector2(IconSize, IconSize),
                    TooltipText = TooltipOf(type),
                };
                var rect = new TextureRect
                {
                    Name = "Icon",
                    Texture = icon,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Position = Vector2.Zero,
                    Size = new Vector2(IconSize, IconSize),
                };
                cell.AddChild(rect);
                strip.AddChild(cell);
                x += IconSize + IconGap;
                shown++;
            }

            float stripW = Math.Max(1f, x - IconGap);
            float stripH = IconSize;

            if (shown > 0)
            {
                try
                {
                    const float labelH = 20f;
                    var label = new Label
                    {
                        Name = "SabiPreviewLabel",
                        Text = shown >= 2 ? "下两次负面" : "下一次负面",
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Position = new Vector2(0f, IconSize + 2f),
                        Size = new Vector2(stripW, labelH),
                    };
                    label.AddThemeFontSizeOverride("font_size", 15);
                    label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 0.86f));
                    label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.75f));
                    strip.AddChild(label);
                    stripH = IconSize + 2f + labelH;
                }
                catch { /* 纯显示 */ }
            }

            strip.Size = new Vector2(stripW, stripH);
            strip.Visible = true;
            Place(panel, boss);
        }
        catch (Exception e)
        {
            if (_logs++ < 10) Log("[CharBoss] 砂忍负面预览建图标失败（纯显示）: " + e.Message);
        }
    }

    /// <summary>那颗原版 Power 的图标（拿不到就 null ⇒ 这一格不画）。</summary>
    private static Texture2D? IconOf(Type type)
    {
        try
        {
            var model = ModelDb.GetById<PowerModel>(ModelDb.GetId(type));
            if (model == null) return null;
            return model.Icon;
        }
        catch { return null; }
    }

    /// <summary>悬停说明：原版 Power 的名字 + 效果。</summary>
    private static string TooltipOf(Type type)
    {
        try
        {
            var model = ModelDb.GetById<PowerModel>(ModelDb.GetId(type));
            if (model == null) return type.Name;
            string title = string.Empty, desc = string.Empty;
            try { title = model.Title?.GetFormattedText() ?? string.Empty; } catch { title = string.Empty; }
            try { desc = model.Description?.GetFormattedText() ?? string.Empty; } catch { desc = string.Empty; }
            if (title.Length == 0) title = type.Name;
            return desc.Length == 0 ? title : title + "\n" + desc;
        }
        catch { return type.Name; }
    }

    /// <summary>摆位：和华丽猎那条「下两张牌」同一行（能量栏正下方，横向居中）。</summary>
    internal static void Place(BossHandPanel panel, CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (!Strips.TryGetValue(boss, out var strip)) return;
            if (strip == null || !GodotObject.IsInstanceValid(strip)) return;

            float w = Math.Max(1f, strip.Size.X);
            float cx = panel.LastEnergyCenterX;
            if (!(cx > 1f))
            {
                float panelW = 0f;
                try { panelW = panel.Size.X; } catch { panelW = 0f; }
                if (panelW > 1f) cx = panelW * 0.5f;
                else
                {
                    var (anchorX, _, _, _) = BossHandAnchor.Resolve(boss, panel.GetViewportRect().Size);
                    cx = anchorX + panel.AnchorCenterOffsetX;
                }
            }
            if (!(cx > 1f)) cx = w * 0.5f;

            float cardW = panel.LastCardWidth;
            float top = panel.LastIntentTop > 1f ? panel.LastIntentTop - 0.18f * cardW : -0.18f * Math.Max(1f, cardW);

            var target = new Vector2(cx - w * 0.5f + OffsetX, top + OffsetY);
            if (!float.IsNaN(target.X) && !float.IsNaN(target.Y))
            {
                try
                {
                    var cur = strip.Position;
                    if (Math.Abs(cur.X - target.X) > 0.01f || Math.Abs(cur.Y - target.Y) > 0.01f) strip.Position = target;
                }
                catch { strip.Position = target; }
            }
            if (!strip.Visible) strip.Visible = true;

            if (_placeLogs < 6)
            {
                _placeLogs++;
                Log($"[CharBoss] 砂忍负面预览定位：能量栏中心 cx={cx:0.#} / 行宽 {w:0.#} / intentTop={panel.LastIntentTop:0.#}" +
                    $" / cardW={cardW:0.#} ⇒ pos={strip.Position}");
            }
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>这只 Boss 的预览撤掉（她死了 / 离场 / 不是砂忍）。</summary>
    internal static void ClearFor(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return;
            if (Strips.TryGetValue(boss, out var strip))
            {
                if (strip != null && GodotObject.IsInstanceValid(strip)) strip.QueueFree();
                Strips.Remove(boss);
            }
            Signatures.Remove(boss);
        }
        catch { /* 忽略 */ }
    }

    /// <summary>整场清掉（换局 / 回主菜单）。</summary>
    internal static void Clear()
    {
        try
        {
            foreach (var strip in Strips.Values)
            {
                if (strip != null && GodotObject.IsInstanceValid(strip)) strip.QueueFree();
            }
            Strips.Clear();
            Signatures.Clear();
        }
        catch { /* 忽略 */ }
    }
}
