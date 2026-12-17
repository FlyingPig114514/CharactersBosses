using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using CharacterBosses.Core;

namespace CharacterBosses.UI;

/// <summary>
/// **蕾克拉（Kela）徽章** —— 蕾忍 Boss 的副资源，像储君的辉星那样挂在**能量球旁边**（用户 2026-12-17：
/// 「让蕾忍的蕾克拉会像储君的辉星一样显示在他能量的旁边（不止显示在 buff 栏）」）。
///
/// 与 <see cref="ShowStars"/> 同一套做法（都是「贴在能量球上、只在数值变化时改文字」），差别有三：
/// <list type="bullet">
///   <item>图标用**蕾忍模组自己的那张**：`res://LexNinja2/images/secondary_resource/LexKela.png`
///         （日志里一直被报 `Asset not cached` 的那个路径；`GD.Load` 取不到时用 `FileAccess` + `Image` 自己解码，同附属的做法）；</item>
///   <item>位置放**能量球右下角**（左下角给原版辉星，姆忍同时有 999 辉星，不能打架）；</item>
///   <item>数值从 `NinjaKela.ReadKela(shadow)`（= `LexKela.Get`）读，每帧比对，变了才改文字。</item>
/// </list>
/// </summary>
public static partial class BossStatusRow
{
    private const string KelaNodeName = "BossKelaBadge";
    private const string KelaIconRes = "res://LexNinja2/images/secondary_resource/LexKela.png";

    private static readonly Dictionary<Control, (int Value, string Sig)> KelaState = new();

    /// <summary>清掉指向已释放节点的登记（面板/能量球每场战斗都会重建）。</summary>
    private static void PruneDeadKelaBindings()
    {
        try
        {
            if (KelaState.Count == 0) return;
            var dead = new List<Control>();
            foreach (var key in KelaState.Keys)
            {
                if (key == null || !GodotObject.IsInstanceValid(key)) dead.Add(key!);
            }
            foreach (var key in dead) KelaState.Remove(key);
        }
        catch { /* 忽略 */ }
    }
    private static Texture2D? _kelaIcon;
    private static bool _kelaIconTried;
    private static bool _kelaLogged;
    private static int _kelaFailLogs;

    /// <summary>在能量球右下角画/更新蕾克拉徽章（<see cref="Fill"/> 末尾调，紧跟 <c>ShowStars</c>）。</summary>
    private static void ShowKela(Player shadow, PlayerCombatState pcs, Control? row)
    {
        try
        {
            // ★ v0.2.1354：先把指向已释放节点的登记清掉（上一版就是在 `KelaState.Remove` / `GetNodeOrNull`
            //   上连打 `Cannot access a disposed object` ⇒ 徽章只在第一帧出现过一次，之后就再也不更新/不重建）。
            PruneDeadKelaBindings();

            var energy = EnergyOf(row);
            if (energy == null || !GodotObject.IsInstanceValid(energy)) return;

            int value = NinjaKela.ReadKela(shadow);
            bool isNinja = false;
            try
            {
                var boss = shadow?.Creature?.Monster as Monsters.CharBossMonster;
                // ★ v0.2.1379：厨忍（CharBossesChef）也挂蕾克拉徽章
                isNinja = boss != null && NinjaBossRules.IsNinjaFamilyBoss(boss);
            }
            catch { /* 忽略 */ }

            if (!isNinja || value < 0)
            {
                // 不是蕾忍 / 读不到：把上一场留下的徽章摘掉（只在真的挂着时动）
                var stale = energy.GetNodeOrNull<Control>(KelaNodeName);
                if (stale != null && GodotObject.IsInstanceValid(stale))
                {
                    energy.RemoveChild(stale);
                    stale.QueueFree();
                }
                KelaState.Remove(energy);
                return;
            }

            string sig = "k" + value;
            if (KelaState.TryGetValue(energy, out var prev) && prev.Sig == sig)
            {
                var node = energy.GetNodeOrNull<Control>(KelaNodeName);
                if (node != null && GodotObject.IsInstanceValid(node)) return;   // 没变 ⇒ 什么都不做
            }
            KelaState[energy] = (value, sig);

            var badge = energy.GetNodeOrNull<Control>(KelaNodeName);
            if (badge == null || !GodotObject.IsInstanceValid(badge))
            {
                // ★ v0.2.1355（用户 2026-12-17 截图）：**直接实例化原版辉星那颗计数器**（`star_counter.tscn`），
                //   把 `Icon` 的贴图换成蕾克拉那张、把两层旋转的星星层藏掉、数字写进它的 `CountLabel`
                //   ⇒ 字体/字号(36)/描边/呼吸 shader 全是原版的，不再是自绘的 Label。
                var built = BuildVanillaBadge(energy, value);
                if (built != null) badge = built;
            }
            else
            {
                SetBadgeText(badge, value);
            }
        }
        catch (Exception e)
        {
            if (_kelaFailLogs++ < 5) Logger.Log("[CharBoss] 蕾克拉徽章失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// 造一个**原版辉星计数器**（`star_counter.tscn`）改造成蕾克拉徽章：
    /// `Icon` 换成蕾克拉贴图、藏掉两层旋转的星星、数字写进 `CountLabel`（MegaRichTextLabel / 字号 36 = 原版风格）。
    /// 位置放**能量球右上角**（原版辉星在右下角 `(0.44, 0.44)`，姆忍两只都有，不能叠）。
    /// </summary>
    private static Control? BuildVanillaBadge(Control energy, int value)
    {
        try
        {
            // ★★ v0.2.1356（用户截图）：上一版直接改原版 `star_counter.tscn` 的 `Icon` / `CountLabel`，
            //   结果**图被那颗计数器自己刷回蓝色星星**、数字跑到左边且字号不对（没调 `Initialize`，
            //   它的布局/字体都没生效）⇒ 改成**自己搭一个**：图标用蕾克拉那张、数字用原版那份字体
            //   （`noto_sans_mono_cjksc_regular_shared.tres` / 字号 36 / 白字黑描边），整体缩放 0.62
            //   对齐辉星的观感，位置放能量球**右上角**（辉星在右下）。
            // ★ v0.2.1365（用户 2026-12-17：「太大了，改回原来大小的同时保持锐利、清晰」）：
            //   上一版把整张徽章 `Scale` 缩到 0.62 ⇒ 贴图降采样发虚；这一版**不缩放节点**，
            //   而是把**贴图本身**用 Lanczos 重采样到 79px（= 128×0.62）再按 1:1 画 ⇒ 既回到那一版的大小、又清晰。
            const float side = 79f;
            var badge = new Control
            {
                Name = KelaNodeName,
                CustomMinimumSize = new Vector2(side, side),
                Size = new Vector2(side, side),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };

            var tex = LoadKelaIconAt((int)side);
            if (tex != null)
            {
                badge.AddChild(new TextureRect
                {
                    Texture = tex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    Position = new Vector2(0f, 0f),
                    Size = new Vector2(side, side),
                    CustomMinimumSize = new Vector2(side, side),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                });
            }

            // ★ v0.2.1361（用户 2026-12-17）：数字要**正压在图标正中间**，字体用原版那份。
            //   整张徽章缩放 0.62 ⇒ 字号得按比例放大（36 / 0.62 ≈ 58）才和辉星那个数字看起来一样大。
            var label = new Label
            {
                Text = value.ToString(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Position = Vector2.Zero,
                Size = new Vector2(side, side),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            var font = LoadVanillaNumberFont();
            // 字体单独包一层：字体资源万一失效，徽章本身仍然要搭出来（退回默认字体，不让整块消失）
            try { if (font != null) label.AddThemeFontOverride("font", font); }
            catch (Exception fe) { Logger.Log("[CharBoss] 蕾克拉徽章：挂字体失败（用默认字体）: " + fe.Message); font = null; }
            // ★ v0.2.1364（用户截图对比：玩家那颗清晰、Boss 这颗「比较虚」）：
            //   虚是因为我把整张徽章 `Scale = 0.62` 缩小 —— 128px 的贴图被降采样 ⇒ 糊。
            //   改成**不缩放（1.0）**，尺寸就按原生 128 来（和玩家那颗同大）；字号/描边回到原版那颗的 36 / 8。
            label.AddThemeFontSizeOverride("font_size", 36);
            label.AddThemeColorOverride("font_color", new Color(1f, 0.97f, 0.92f));
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 1f));
            label.AddThemeConstantOverride("outline_size", 10);
            badge.AddChild(label);

            var orb = energy.Size;
            if (orb.X < 1f || orb.Y < 1f) orb = new Vector2(128f, 128f);

            // ★★ 位置（用户要求）：让**徽章中心**落在「能量图标中心 → 右上 45°」那条线上，
            //   距离取和辉星一样的 `0.44 × 边长`（辉星在 (0.44, 0.44) 右下）。
            //   ⚠ Godot 的 `Position` 是**左上角**，`Scale` 又按左上角为原点缩放 ⇒
            //     视觉中心 = Position + (side*scale/2, side*scale/2)，这里反过来算 Position。
            //   ★ v0.2.1364：scale 改回 1.0（不缩放 ⇒ 贴图清晰），位置公式不变（中心仍在右上 45° 线上）。
            const float scale = 1f;
            badge.Scale = new Vector2(scale, scale);
            float half = side * scale * 0.5f;
            var orbCenter = new Vector2(orb.X * 0.5f, orb.Y * 0.5f);
            float dist = orb.X * 0.44f;
            var wantCenter = new Vector2(orbCenter.X + dist, orbCenter.Y - dist);   // 右上 45°
            badge.Position = wantCenter - new Vector2(half, half);
            badge.ZIndex = 0;

            energy.AddChild(badge);
            if (!_kelaLogged)
            {
                _kelaLogged = true;
                Logger.Log($"[CharBoss] 蕾克拉徽章：自绘（图标={(tex != null ? "有" : "缺")}，字体={(font != null ? "原版 mono" : "默认")}，" +
                           $"字号 36，缩放 0.62）offset={badge.Position}");
            }
            return badge;
        }
        catch (Exception e)
        {
            if (_kelaFailLogs++ < 5) Logger.Log("[CharBoss] 蕾克拉徽章：搭建失败 " + e.Message);
            return null;
        }
    }

    private static Font? _kelaNumberFont;
    private static bool _kelaFontTried;

    /// <summary>原版那颗辉星数字用的字体（`MegaRichTextLabel` 里就是这一份，字号 36）。</summary>
    private static Font? LoadVanillaNumberFont()
    {
        if (_kelaFontTried && _kelaNumberFont != null && !GodotObject.IsInstanceValid(_kelaNumberFont))
        {
            _kelaNumberFont = null;
            _kelaFontTried = false;
        }
        if (_kelaFontTried) return _kelaNumberFont;
        _kelaFontTried = true;
        try { _kelaNumberFont = GD.Load<Font>("res://themes/fonts/zhs/noto_sans_mono_cjksc_regular_shared.tres"); }
        catch { /* 忽略 */ }
        return _kelaNumberFont;
    }

    /// <summary>找到原版计数器里的数字节点（`MarginContainer/CountLabel`）。</summary>
    private static Control? FindCountLabel(Node? root)
    {
        try
        {
            if (root == null) return null;
            var direct = root.GetNodeOrNull<Control>("MarginContainer/CountLabel");
            if (direct != null) return direct;
            foreach (var child in root.GetChildren())
            {
                var hit = FindCountLabel(child);
                if (hit != null) return hit;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>把数字写进徽章（`Label` / `MegaRichTextLabel` / `MegaLabel` 都兼容）。</summary>
    private static void SetBadgeText(Control badge, int value)
    {
        try
        {
            string text = value.ToString();
            Control? label = null;
            foreach (var child in badge.GetChildren())
            {
                if (child is Label || child is MegaCrit.Sts2.addons.mega_text.MegaRichTextLabel
                    || child is MegaCrit.Sts2.addons.mega_text.MegaLabel)
                {
                    label = child as Control;
                    break;
                }
            }
            label ??= FindCountLabel(badge);
            if (label == null) return;
            if (label is MegaCrit.Sts2.addons.mega_text.MegaRichTextLabel rtl) { if (rtl.Text != text) rtl.Text = text; }
            else if (label is MegaCrit.Sts2.addons.mega_text.MegaLabel ml) { ml.SetTextAutoSize(text); }
            else if (label is Label lb) { if (lb.Text != text) lb.Text = text; }
            if (!badge.Visible) badge.Visible = true;
        }
        catch { /* 纯显示 */ }
    }

    private static readonly Dictionary<int, Texture2D> KelaIconCache = new();

    /// <summary>
    /// 蕾克拉图标，**按目标像素尺寸用 Lanczos 重采样**后返回（1:1 绘制 ⇒ 不糊）。
    /// 缓存按尺寸分开存；每次取用前校验资源是否还活着（换场景后会被释放）。
    /// </summary>
    private static Texture2D? LoadKelaIconAt(int side)
    {
        try
        {
            if (KelaIconCache.TryGetValue(side, out var cached))
            {
                if (cached != null && GodotObject.IsInstanceValid(cached)) return cached;
                KelaIconCache.Remove(side);
            }

            // 原图：先试 GD.Load，拿不到就自己解码 PNG
            Image? img = null;
            try
            {
                var full = LoadKelaIcon();
                if (full != null) img = full.GetImage();
            }
            catch { img = null; }
            if (img == null)
            {
                try
                {
                    var bytes = Godot.FileAccess.GetFileAsBytes(KelaIconRes);
                    if (bytes != null && bytes.Length > 0)
                    {
                        var decoded = new Image();
                        if (decoded.LoadPngFromBuffer(bytes) == Error.Ok) img = decoded;
                    }
                }
                catch { /* 忽略 */ }
            }
            if (img == null) return LoadKelaIcon();

            try
            {
                if (img.GetWidth() != side || img.GetHeight() != side)
                {
                    img.Resize(side, side, Image.Interpolation.Lanczos);
                }
                var tex = ImageTexture.CreateFromImage(img);
                if (tex != null) KelaIconCache[side] = tex;
                return tex;
            }
            catch
            {
                return LoadKelaIcon();
            }
        }
        catch { return LoadKelaIcon(); }
    }

    /// <summary>蕾忍模组的蕾克拉图标（先 `GD.Load`，取不到就自己解码 PNG，不碰游戏资产缓存）。</summary>
    private static Texture2D? LoadKelaIcon()
    {
        // ★ v0.2.1363（用户截图：第二场起徽章整个消失 —— 日志 `蕾克拉徽章：搭建失败 Cannot access a disposed object`）：
        //   图标/字体是 Godot 资源，**换场景/换战斗后会被释放**，静态缓存里就剩个已释放对象 ⇒ 再次挂上去直接抛异常。
        //   所以每次用之前先验一下还活着没有，死了就重新加载。
        if (_kelaIconTried && _kelaIcon != null && !GodotObject.IsInstanceValid(_kelaIcon))
        {
            _kelaIcon = null;
            _kelaIconTried = false;
        }
        if (_kelaIconTried) return _kelaIcon;
        _kelaIconTried = true;
        try
        {
            _kelaIcon = GD.Load<Texture2D>(KelaIconRes);
            if (_kelaIcon != null) return _kelaIcon;
        }
        catch { /* 落到自己解码 */ }
        try
        {
            var bytes = Godot.FileAccess.GetFileAsBytes(KelaIconRes);
            if (bytes != null && bytes.Length > 0)
            {
                var img = new Image();
                var err = img.LoadPngFromBuffer(bytes);
                if (err == Error.Ok) _kelaIcon = ImageTexture.CreateFromImage(img);
            }
        }
        catch { /* 忽略 */ }
        if (_kelaIcon == null) Logger.Log($"[CharBoss] 蕾克拉图标取不到（{KelaIconRes}）⇒ 只显示数字");
        return _kelaIcon;
    }
}
