using System;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// ★★★ v0.2.1721（用户 2026-12-27：「Vantom-Fool-Meadow.zip 墨影幻灵作者给的愚者 boss 的 boss 战背景，加上」）：
/// **愚者 Boss 战背景** = 合作方（墨影幻灵 / Vantom）给的「愚者《天地为弦》/ 微风花海」动态场景。
/// 素材由他们提供（`Vantom-Fool-Meadow.zip`），工程已打进 PCK 的 `res://CharacterBosses/vantom_fool/`
/// （转换脚本：`.tmp\prep-vantom-fool.py`）。
///
/// 与另外五个角色那套（`domain_background.gd`）**不是同一个机制**，两点不同：
///   <item>① 它是 `FoolRoom.gd`（`extends ColorRect`）+ 自己的着色器：把 `seed_panorama.png` 那张全景
///     和 SubViewport 里实时画的花海合成出来 ⇒ **不 reparent 原版背景**，节点是**叠加**上去的；
///     ★ v0.2.1732（用户 2026-12-29：「墨影幻灵作者更新了愚者 boss 的背景，换一下」）：
///     作者换成了**盛夏树荫 · 抽枝成弓**版（`Vantom-Fool-Summer.zip`）—— 资源名跟着改了
///     （`seed_theater.png` → `seed_panorama.png`、`meadow_flowers.png` → `meadow_blossoms.png`、
///     新增 `meadow_crown.png` 与 `meadow_air.gdshader`），**入场时长 2.45 s → 4.1 s**；
///     接口一字未变（`open_domain` / `set_origin` / `play_voice` / `wilt_flowers` / `close_domain`），
///     所以这里只改注释与日志文案。转换脚本：`.tmp\prep-vantom-fool.py`（**整目录替换**，作者 README 要求）；</item>
///   <item>② 挂法按他们 README：**原背景之上、角色与 UI 之下** ⇒ 挂 `NCombatRoom` 上、`MoveChild` 到
///     原版背景那一层的**后面一位**；原版背景**不藏**（花海是叠加层，一铺满就整个盖住它）。</item>
///
/// 他们定的接口：`open_domain(origin, instant)` / `set_origin(p)` / `play_voice(0|1|2)` /
/// `wilt_flowers()` / `close_domain()`。我们的用法：
///   · 进场**立刻** `open_domain(默认落点, true)` —— `instant = true` ⇒ **不播 4.1 秒入场动画**，
///     一进场就是满开的树荫（用户 2026-12-29：「其它 Boss 都没用入场动画，把这个去掉」；
///     另外五个角色那套 `BossRoomBackgroundPatch` 里也恒传 `true`）；随后等 Boss 节点出现再 `set_origin`；
///   · 她**每打出一张牌** ⇒ `play_voice(...)`：攻击牌 = 哇(0/玫红)、技能牌 = 啾(1/青蓝)、能力牌 = 叽(2/明黄)；
///   · **玩家回合结束**（= 她下个回合开始）⇒ `wilt_flowers()`（花散、草坡留着；v0.2.1734 起，
///     以前是「她的回合结束」——那样玩家整个回合都看不到花）；
///   · 房间没了随父节点释放（他们也是这么设计的）。
/// </summary>
internal static class FoolMeadow
{
    /// <summary>场景入口脚本（PCK 里）。</summary>
    internal const string ScriptPath = "res://CharacterBosses/vantom_fool/FoolRoom.gd";

    /// <summary>我们挂上去的节点名（重进同一间房时按它清旧的）。</summary>
    internal const string NodeName = "CharacterBossesFoolMeadow";

    /// <summary>愚者那套默认的落点（他们 README 的示例值：右侧、视口中线）。找不到 Boss 节点时用这个。</summary>
    private static readonly Vector2 DefaultOrigin = new(0.72f, 0.50f);

    private static Control? _field;
    private static int _logs;
    private static bool _cardLogs;

    /// <summary>这一场的遭遇是不是愚者（`FOOL_` 前缀：塔罗愚 `FOOL_TAROT_BOSS_ENCOUNTER`）。</summary>
    internal static bool IsFoolEntry(string? entry)
        => !string.IsNullOrEmpty(entry) && entry!.StartsWith("FOOL_", StringComparison.Ordinal);

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 愚者花海： " + message); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// 把她那套花海挂上去（`BossRoomBackgroundPatch` 在 `SetUpBackground` 之后调）。
    /// 失败返回 false ⇒ 调用方保持原版背景。
    /// </summary>
    internal static bool TryOpen(NCombatRoom room, string entry)
    {
        try
        {
            if (room == null || !GodotObject.IsInstanceValid(room)) return false;
            if (!Godot.FileAccess.FileExists(ScriptPath))
            {
                if (_logs++ < 6) Log($"{ScriptPath} 不在 PCK 里 ⇒ 保持原版背景");
                return false;
            }

            // 清掉上一次的（同一间房重进 / 重复 SetUpBackground）
            try
            {
                foreach (var child in room.GetChildren())
                {
                    if (child is Node n && string.Equals(n.Name?.ToString(), NodeName, StringComparison.Ordinal))
                    {
                        room.RemoveChild(n);
                        n.QueueFree();
                    }
                }
            }
            catch { /* 忽略 */ }
            _field = null;

            var res = ResourceLoader.Load(ScriptPath);
            if (res == null)
            {
                if (_logs++ < 6) Log($"{ScriptPath} 加载不到（GDScript 不可用？）⇒ 保持原版背景");
                return false;
            }
            GodotObject? made = null;
            if (res is GDScript gd)
            {
                try { made = gd.New().AsGodotObject(); } catch { made = null; }
            }
            if (made == null)
            {
                try { made = res.Call("new").AsGodotObject(); } catch { made = null; }
            }
            var node = made as Control;
            if (node == null)
            {
                if (_logs++ < 6) Log("脚本 new 出来不是 Control ⇒ 保持原版背景");
                return false;
            }

            node.Name = NodeName;
            room.AddChild(node);
            try { node.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); } catch { /* 忽略 */ }
            // ★★★ v0.2.1722（实机两轮截图：**花海把整屏盖住，愚者和玩家都不见了**）：
            //   房间顶层子节点查出来是 `CombatSceneContainer=-10 / 我们=-10 / CombatVfxContainer=-9 /
            //   CombatUi=0 …` —— **原版背景和生物容器都在 `CombatSceneContainer` 里面**，
            //   而同级 z 之间按**树序**画 ⇒ 我们挂在房间上、排在它后面 ⇒ 照样盖住生物。
            //   正解：**也挂进 `CombatSceneContainer`**，插在「原版背景那一层」的紧后面
            //   （同 z、树序在背景之后、生物之前 = 原版背景之上、生物之下）。
            try
            {
                var scene = room.FindChild("CombatSceneContainer", true, false) as Control;
                if (scene != null && GodotObject.IsInstanceValid(scene))
                {
                    room.RemoveChild(node);
                    scene.AddChild(node);
                    node.ZAsRelative = true;
                    node.ZIndex = 0;
                    int idx = TopLevelIndexOf(scene, room.Background);
                    int want = idx >= 0 ? Math.Min(idx + 1, scene.GetChildCount() - 1) : 0;
                    if (want >= 0) scene.MoveChild(node, want);
                }
                else
                {
                    // 兜底（没找到那个容器）：留在房间上，压到生物容器那一档
                    node.ZAsRelative = false;
                    node.ZIndex = -10;
                }
            }
            catch { /* 摆不到那个位置也不致命 */ }
            // ★★★ v0.2.1722（用户 2026-12-27 截图：「这为啥没铺满？」）：
            //   房间只有 **1920×1080**，窗口是 16:10（2560×1600）⇒ 四周留出黑边（那是原版背景的
            //   「房间外」区域），而花海是挂在 `CombatSceneContainer` 里的 ⇒ 只跟着房间的 1920×1080，
            //   于是黑边露出来了。**铺满的做法**：把我们的矩形按「视口整块」反算到父节点坐标系
            //   （`GetViewportRect()` 经父节点的全局变换求逆），并跟着窗口尺寸变化重算。
            FitToScreen(node);
            try
            {
                var vp = node.GetViewport();
                if (vp != null) vp.SizeChanged += () => { try { FitToScreen(node); } catch { /* 忽略 */ } };
            }
            catch { /* 忽略 */ }
            _field = node;

            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null) return true;
            // ★★★ v0.2.1727（用户：「每次刚进 boss 战都是原版背景，过了 0.5s 才变成动态背景」）：
            //   以前这里等 0.5 秒才 `open_domain`（只为拿她的位置当花海中心）⇒ 前 0.5 秒看到的是原版背景。
            //   现在**立刻就用默认落点打开**（花海马上就有），再用 0.05 秒一次的短轮询等 Boss 节点出现，
            //   一出现就 `set_origin(她的 위치)` 把中心挪过去（他们 README 本来就给了 `set_origin`）。
            try
            {
                FitToScreen(node);
                // ★★★ v0.2.1733（用户 2026-12-29：「目前这个愚者背景似乎是包含入场动画的（之前那个愚者动画也
                //   是）（其它 boss 动画目前都没用入场动画），能把这个入场动画去掉吗？」）：
                //   `open_domain(origin, instant)` 的第二个参数就是入场动画开关 ——
                //   `instant = true` ⇒ 直接把合成进度推到 1.0（满开）并跳过那 4.1 秒的 tween，
                //   和另外五个角色那套（`BossRoomBackgroundPatch` 里恒传 `true`）保持一致。
                node.Call("open_domain", DefaultOrigin, true);
                if (_logs++ < 6)
                {
                    Log($"{entry} ⇒ 挂上「愚者《天地为弦》/ 盛夏树荫 · 抽枝成弓」（默认落点 {DefaultOrigin}，" +
                        $"**不要入场动画**（instant=true，一进场就是满开的树荫）；Boss 节点一出现再把中心挪到她身上）");
                }
                LogLayers(room, node);
                int tries = 0;
                System.Action poll = null!;
                poll = () =>
                {
                    try
                    {
                        if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return;
                        if (!GodotObject.IsInstanceValid(room)) return;
                        var o = OriginOf(room);
                        bool got = !o.IsEqualApprox(DefaultOrigin);
                        if (got || ++tries >= 12)
                        {
                            node.Call("set_origin", o);
                            if (_logs++ < 6) Log($"花海中心 → {o}（Boss 节点{(got ? "已就位" : "还是拿不到，用默认")}）");
                            return;
                        }
                        var t3 = (Engine.GetMainLoop() as SceneTree)?.CreateTimer(0.05);
                        if (t3 != null) t3.Timeout += () => poll();
                    }
                    catch { /* 纯表现 */ }
                };
                var tp = tree.CreateTimer(0.05);
                tp.Timeout += () => poll();
            }
            catch (Exception e)
            {
                if (_logs++ < 6) Log("open_domain 失败（保持原版背景）: " + e.Message);
            }
            // 1.6 s 后把「实际排好的矩形 + 敌方容器里的生物」再打一行（入场 4.1 s 之后）
            try
            {
                var t2 = tree.CreateTimer(1.6);
                if (t2 != null)
                {
                    t2.Timeout += () =>
                    {
                        try
                        {
                            if (!GodotObject.IsInstanceValid(node)) return;
                            LogRects(room, node);
                        }
                        catch { /* 纯诊断 */ }
                    };
                }
            }
            catch { /* 纯诊断 */ }
            return true;
        }
        catch (Exception e)
        {
            Log("安装失败（保持原版背景）: " + e.Message);
            return false;
        }
    }

    /// <summary>画布上的「有效 z」（沿父链累加相对 z，遇到 `ZAsRelative = false` 就停）。</summary>
    private static int EffectiveZ(CanvasItem? item)
    {
        int z = 0;
        Node? n = item;
        int guard = 0;
        while (n is CanvasItem ci && guard++ < 64)
        {
            z += ci.ZIndex;
            if (!ci.ZAsRelative) break;
            n = ci.GetParent();
        }
        return z;
    }

    /// <summary>排障：把「谁在谁上面」打一行（第一次实机就是靠它发现 z 问题的）。</summary>
    private static void LogLayers(NCombatRoom room, Control node)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"[CharBoss] 愚者花海：层次 — 我们 在「{node.GetParent()?.Name}」第 {node.GetIndex()} 位 " +
                      $"z={node.ZIndex}{(node.ZAsRelative ? "相" : "绝")}(有效 {EffectiveZ(node)})；");
            string List(Node? parent, string label, int max)
            {
                if (parent == null) return label + "=<无>；";
                var t = new System.Text.StringBuilder(label + ": ");
                int n = 0;
                foreach (var child in parent.GetChildren())
                {
                    if (n++ >= max) { t.Append(" …"); break; }
                    var ci = child as CanvasItem;
                    t.Append(child.Name).Append('=').Append(ci == null ? "?" : $"{EffectiveZ(ci)}").Append("  ");
                }
                return t.ToString();
            }
            sb.Append(List(room, "房间顶层", 10));
            sb.Append('｜').Append(List(room.FindChild("CombatSceneContainer", true, false), "CombatSceneContainer 内", 10));
            Logger.Log(sb.ToString().TrimEnd());
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>排障：我们节点的实际矩形 + 生物容器里的孩子（第一次实机就是靠它看「人怎么不见了」）。</summary>
    private static void LogRects(NCombatRoom room, Control node)
    {
        try
        {
            var parent = node.GetParent() as Control;
            var sb = new System.Text.StringBuilder();
            sb.Append($"[CharBoss] 愚者花海：矩形 — 我们 pos={node.Position} size={node.Size} " +
                      $"global={node.GlobalPosition} 锚={node.AnchorLeft:0.##}/{node.AnchorTop:0.##}/" +
                      $"{node.AnchorRight:0.##}/{node.AnchorBottom:0.##} 可见={node.Visible} " +
                      $"父={(parent == null ? "?" : parent.Name.ToString())}" +
                      $"{(parent == null ? "" : $" pos={parent.Position} size={parent.Size} global={parent.GlobalPosition}")}");
            foreach (var cname in new[] { "AllyContainer", "EnemyContainer" })
            {
                var box = room.FindChild(cname, true, false) as Control;
                if (box == null) { sb.Append($"｜{cname}=<无>"); continue; }
                int n = 0;
                var inner = new System.Text.StringBuilder();
                foreach (var ch in box.GetChildren())
                {
                    if (n++ >= 6) { inner.Append(" …"); break; }
                    var cv = ch as CanvasItem;
                    var c2 = ch as Control;
                    inner.Append(ch.Name).Append(cv == null ? "?" : (cv.Visible ? "可见" : "隐"))
                         .Append(c2 == null ? "" : $"@{c2.GlobalPosition}").Append("  ");
                }
                sb.Append($"｜{cname} pos={box.Position} size={box.Size} global={box.GlobalPosition} 孩子[{inner}]");
            }
            Logger.Log(sb.ToString());
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// ★ v0.2.1722：把花海矩形撑到**整个视口**（不只是房间里那 1920×1080）。
    ///
    /// 为什么需要：房间是 1920×1080，窗口往往是 16:10 ⇒ 房间四周有「房间外」的黑边（原版背景在那里），
    /// 而花海是 `CombatSceneContainer` 的子节点 ⇒ 尺寸跟着房间走 ⇒ 黑边露出来（用户截图）。
    /// 算法：把视口矩形的两个角经**父节点的全局变换求逆**换算到父节点坐标系，直接写 Position/Size
    /// （锚点全清零，免得布局把那两个值又改回去）。任何一步拿不到就保持原样（不会更差）。
    /// </summary>
    private static void FitToScreen(Control node)
    {
        try
        {
            if (node == null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return;
            var parent = node.GetParent() as Control;
            if (parent == null) return;
            var vp = node.GetViewportRect().Size;
            if (vp.X < 8f || vp.Y < 8f) return;

            var inv = parent.GetGlobalTransform().AffineInverse();
            var a = inv * Vector2.Zero;
            var b = inv * vp;
            var pos = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y));
            var size = new Vector2(Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y));
            if (size.X < 8f || size.Y < 8f) return;

            node.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            node.Position = pos;
            node.Size = size;
            if (_fitLogs++ < 4)
            {
                Logger.Log($"[CharBoss] 愚者花海：铺满视口 — 视口 {vp.X:0}×{vp.Y:0} ⇒ " +
                           $"父({parent.Name}) 局部 pos={pos} size={size}");
            }
        }
        catch { /* 纯表现 */ }
    }

    private static int _fitLogs;

    /// <summary>原版背景所在的**顶层**子节点在房间里的下标（背景可能挂在 `%BgContainer` 里面）。</summary>
    private static int TopLevelIndexOf(Node room, Node? background)
    {
        try
        {
            var n = background;
            int guard = 0;
            while (n != null && guard++ < 16)
            {
                var p = n.GetParent();
                if (p == null || ReferenceEquals(p, room)) break;
                n = p;
            }
            if (n == null || !ReferenceEquals(n.GetParent(), room)) return -1;
            return n.GetIndex();
        }
        catch { return -1; }
    }

    /// <summary>愚者（主 Boss）在视口里的位置比例（左上 (0,0)、右下 (1,1)）。拿不到就用默认值。</summary>
    private static Vector2 OriginOf(NCombatRoom room)
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (combat != null)
            {
                MegaCrit.Sts2.Core.Entities.Creatures.Creature? pick = null;
                foreach (var c in combat.Creatures)
                {
                    if (c?.Monster is not CharBossMonster bm) continue;
                    if (!IsFoolKey(bm.Def?.Key)) continue;
                    pick = c;
                    if (bm.IsMainBossOfFight) break;
                }
                if (pick != null)
                {
                    var cn = room.GetCreatureNode(pick);
                    if (cn != null && GodotObject.IsInstanceValid(cn))
                    {
                        var sz = room.Size;
                        if (sz.X > 1f && sz.Y > 1f)
                        {
                            var p = cn.GlobalPosition;
                            float x = Mathf.Clamp(p.X / sz.X, 0.05f, 0.95f);
                            return new Vector2(x, DefaultOrigin.Y);
                        }
                    }
                }
            }
        }
        catch { /* 拿不到就用默认 */ }
        return DefaultOrigin;
    }

    private static bool IsFoolKey(string? key)
        => !string.IsNullOrEmpty(key) && key!.StartsWith("FOOL_", StringComparison.Ordinal);

    /// <summary>
    /// 她打出一张牌 ⇒ 让花海开一朵对应颜色的花。
    /// 映射（我们定的，好看优先）：**攻击 = 哇(0/玫红)、技能 = 啾(1/青蓝)、能力 = 叽(2/明黄)**。
    /// </summary>
    internal static void OnBossCardPlayed(CharBossMonster? boss, MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try
        {
            var field = _field;
            if (field == null || !GodotObject.IsInstanceValid(field) || !field.IsInsideTree()) return;
            if (!IsFoolKey(boss?.Def?.Key)) return;
            if (card == null) return;

            int voice = 0;
            try
            {
                var t = card.Type;
                if (t == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack) voice = 0;
                else if (t == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill) voice = 1;
                else if (t == MegaCrit.Sts2.Core.Entities.Cards.CardType.Power) voice = 2;
                else return;                       // 状态 / 诅咒 / 任务：不开花
            }
            catch { return; }

            field.Call("play_voice", voice);
            if (!_cardLogs)
            {
                _cardLogs = true;
                Log($"第一朵花：{SafeEntry(card)}（{card.Type}）⇒ play_voice({voice})");
            }
        }
        catch { /* 纯表现 */ }
    }

    private static string SafeEntry(MegaCrit.Sts2.Core.Models.CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>花散（草坡留着）—— 由 <see cref="FoolMeadowTurnEndPatch"/> 在**玩家回合结束**（= 她下个回合开始）时调。</summary>
    internal static void Wilt()
    {
        try
        {
            var field = _field;
            if (field == null || !GodotObject.IsInstanceValid(field) || !field.IsInsideTree()) return;
            field.Call("wilt_flowers");
        }
        catch { /* 纯表现 */ }
    }

    /// <summary>战斗结束 / 换房间：让花海退场（1.78 秒后自己隐藏）。</summary>
    internal static void Close()
    {
        try
        {
            var field = _field;
            _field = null;
            if (field == null || !GodotObject.IsInstanceValid(field)) return;
            field.Call("close_domain");
        }
        catch { /* 纯表现 */ }
    }
}

/// <summary>
/// 花谢的时点（v0.2.1734）。
///
/// 用户 2026-12-29：「把花凋谢的时间延迟到愚者 Boss 的下个回合开始时（即玩家回合结束时）」——
/// 以前挂的是 `side == Enemy`（她的回合**结束**那一刻），于是玩家自己那一整个回合都看不到花；
/// 现在改成 `side == Player`（玩家回合结束 = 她下个回合**开始**那一瞬）。
/// 反编译核对过两个调用点（`CombatManager.EndPlayerTurnPhaseTwoInternal` / `EndEnemyTurnInternal`，
/// 传的都是 `CurrentSide`），所以这一支就是「玩家回合结束」。
/// 花**出现**的时机与条件不动（仍是 `play_voice`，她每打出一张牌开一朵）。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "AfterSideTurnEnd")]
internal static class FoolMeadowTurnEndPatch
{
    private static int _wiltLogs;

    [HarmonyPostfix]
    private static void Postfix(ICombatState? combatState, CombatSide side)
    {
        try
        {
            if (side != CombatSide.Player) return;
            Core.FoolMeadow.Wilt();
            if (_wiltLogs++ < 8)
            {
                Logger.Log("[CharBoss] 愚者花海： 玩家回合结束（AfterSideTurnEnd, side=Player）⇒ 花谢 wilt_flowers()" +
                           "（她下个回合开始那一刻；v0.2.1734 起不再在「她的回合结束」就谢）");
            }
        }
        catch { /* 纯表现 */ }
    }
}
