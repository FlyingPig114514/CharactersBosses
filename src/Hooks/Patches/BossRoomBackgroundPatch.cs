using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1607（用户 2026-12-24）：**原版前五个角色（战 / 猎 / 储 / 骨 / 机）的 Boss 战背景，
/// 换成「Vantom · 主场优势」给的五张图**（合作方提供，素材在 `Vantom-Boss-Rooms\Stills\`）。
///
/// 用户原话：「把这五个角色的 boss 战的背景替换成对应角色的图试一下（**轰击储和碎屑储也换**）
/// （愚者、观者、蕾忍 boss 的 boss 背景不变）」。
///
/// 做法（第一版，**静态图**）：
///   · 挂 `NCombatRoom.SetUpBackground`（原版在这里 `_visuals.Encounter.CreateBackground(...)`
///     并把背景 `AddChild` 到 `%BgContainer`）的 **postfix**；
///   · 按**遭遇 id 的前缀**认角色：`IRONCLAD_` / `SILENT_` / `REGENT_` / `DEFECT_` / `NECROBINDER_`
///     （`REGENT_*` 就包含了轰击储 `REGENT_BOMBARD` 与碎屑储 `REGENT_DEBRIS` ⇒ 用户要的那两条自动成立）；
///     `FOOL_` / `WATCHER_` / `NINJA_` 以及非我们 Boss 的遭遇**一律不动**；
///   · 原版背景（`room.Background`）**藏掉**（`Visible = false`，节点留着 —— 里面的 vfx 脚本照旧跑，
///     包括 `BombardPhase2ScenePatch` 那条），然后在 `%BgContainer` 最底层插一个满屏 `TextureRect`。
///
/// ⚠ 图片走**原始 PNG**（`Godot.FileAccess.GetFileAsBytes` + `Image.LoadPngFromBuffer`），
///   不进 Godot 导入管线 ⇒ 不用 `.import` / `.ctex`；文件由 `tools\art\pck_extras.txt` 打进 PCK
///   （`res://CharacterBosses/images/bg/vantom_*.png`）。
/// ⚠ 合作方那套是**动态**背景（Godot 工程 + 着色器，`domain_background.gd`）；这一版先用静态图试效果，
///   要动效再说。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.SetUpBackground))]
internal static class BossRoomBackgroundPatch
{
    /// <summary>我们插进去的那个节点的名字（重进同一间房时按它清旧的）。</summary>
    internal const string NodeName = "CharacterBossesVantomBg";

    private static readonly (string Prefix, string Res, string Label)[] Table =
    {
        ("IRONCLAD_", "res://CharacterBosses/images/bg/vantom_ironclad.png", "铁甲战士 · 焚营烟火"),
        ("SILENT_", "res://CharacterBosses/images/bg/vantom_silent.png", "静默猎手 · 月下骨庭"),
        ("REGENT_", "res://CharacterBosses/images/bg/vantom_regent.png", "储君 · 星空王庭（含轰击储 / 碎屑储）"),
        ("DEFECT_", "res://CharacterBosses/images/bg/vantom_defect.png", "故障机器人 · 数据空间"),
        ("NECROBINDER_", "res://CharacterBosses/images/bg/vantom_necrobinder.png", "亡灵契约师 · 魔典之中"),
    };

    private static FieldInfo? _visualsField;
    private static bool _resolved;
    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(NCombatRoom __instance)
    {
        try { Apply(__instance); }
        catch (Exception e) { Logger.Log("[CharBoss] Vantom 背景：应用失败（忽略）: " + e.Message); }
    }

    /// <summary>这一场的遭遇 id（`IRONCLAD_ANGER_BOSS_ENCOUNTER` 这种）。拿不到返回空串。</summary>
    private static string EncounterEntry(NCombatRoom room)
    {
        try
        {
            if (!_resolved)
            {
                _resolved = true;
                _visualsField = typeof(NCombatRoom).GetField("_visuals",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (_visualsField == null)
                {
                    Logger.Log("[CharBoss] Vantom 背景：⚠ 反射不到 NCombatRoom._visuals ⇒ 这套不生效");
                }
            }
            var visuals = _visualsField?.GetValue(room);
            var enc = visuals?.GetType().GetProperty("Encounter")?.GetValue(visuals);
            var id = enc?.GetType().GetProperty("Id")?.GetValue(enc);
            string? entry = id?.GetType().GetProperty("Entry")?.GetValue(id) as string;
            if (!string.IsNullOrEmpty(entry)) return entry!;
        }
        catch { /* 走下面的兜底 */ }
        try
        {
            return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?
                .DebugOnlyGetState()?.Encounter?.Id.Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    private static Control? BgContainerOf(NCombatRoom room)
    {
        try { return room.GetNodeOrNull<Control>("%BgContainer"); }
        catch { return null; }
    }

    internal static void Apply(NCombatRoom room)
    {
        if (room == null) return;
        string entry = EncounterEntry(room);
        if (entry.Length == 0) return;

        string? res = null;
        string? label = null;
        foreach (var (prefix, r, l) in Table)
        {
            if (entry.StartsWith(prefix, StringComparison.Ordinal)) { res = r; label = l; break; }
        }
        if (res == null) return;                 // 愚者 / 观者 / 蕾忍 / 普通遭遇 ⇒ 保持原版背景

        var container = BgContainerOf(room);
        if (container == null)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{entry} 找不到 %BgContainer ⇒ 不换背景");
            return;
        }

        // ① 取图（原始 PNG，不进 Godot 导入管线）
        byte[]? bytes = null;
        try { bytes = Godot.FileAccess.GetFileAsBytes(res); } catch { bytes = null; }
        if (bytes == null || bytes.Length < 8)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{res} 读不到（PCK 里没有？）⇒ 不换背景");
            return;
        }
        var img = new Image();
        Error err;
        try { err = img.LoadPngFromBuffer(bytes); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] Vantom 背景：PNG 解码异常: " + e.Message);
            return;
        }
        if (err != Error.Ok)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{res} 解码失败（{err}）⇒ 不换背景");
            return;
        }
        var tex = ImageTexture.CreateFromImage(img);

        // ② 清掉上一次插的（同一间房重进 / 重载）
        try
        {
            foreach (var child in container.GetChildren())
            {
                if (child is Node n && string.Equals(n.Name?.ToString(), NodeName, StringComparison.Ordinal))
                {
                    container.RemoveChild(n);
                    n.QueueFree();
                }
            }
        }
        catch { /* 忽略 */ }

        // ③ 原版背景藏掉（节点留着：里面的 vfx 脚本照旧跑）
        try
        {
            if (room.Background != null && GodotObject.IsInstanceValid(room.Background))
                room.Background.Visible = false;
        }
        catch { /* 忽略 */ }

        // ④ 满屏贴图：**挂在 NCombatRoom 上**（1920×1080），不是 `%BgContainer` ——
        //    实测（v0.2.1607 第一次试）`%BgContainer` 的 Size 恒为 **0×0**（它自己没排过布局），
        //    贴图挂在它下面会被压成 0×0、什么都看不见。挂在房间上、`MoveChild(…, 0)` 放最底层。
        var rect = new TextureRect
        {
            Name = NodeName,
            Texture = tex,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        };
        room.AddChild(rect);
        try { room.MoveChild(rect, 0); } catch { /* 忽略：放不到最底也不致命 */ }
        try { rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); } catch { /* 忽略 */ }

        if (_logs++ < 12)
        {
            string size = "?";
            try { var s = container.Size; size = $"{s.X:0}×{s.Y:0}"; } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] Vantom 背景：{entry} ⇒ 换成「{label}」（{System.IO.Path.GetFileName(res)}，" +
                       $"{img.GetWidth()}×{img.GetHeight()}；容器 {size}；原版背景已隐藏）");
        }
        // ★ 诊断：布局这一拍容器还是 0×0（Control 的尺寸是下一帧才排的）⇒ 1.5 s 后把实际尺寸打一次，
        //   用来判断我们的贴图到底有没有铺满（用户 2026-12-24 第一次试的时候日志里就是「容器 0×0」）。
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree != null)
            {
                var timer = tree.CreateTimer(1.5);
                timer.Timeout += () =>
                {
                    try
                    {
                        var cs = container.Size;
                        var rs = rect.Size;
                        var rp = rect.Position;
                        var roomSize = room.Size;
                        int idx = -1;
                        try { idx = rect.GetIndex(); } catch { /* 忽略 */ }
                        Logger.Log($"[CharBoss] Vantom 背景（1.5s 后尺寸）：贴图 {rs.X:0}×{rs.Y:0} @({rp.X:0},{rp.Y:0})" +
                                   $" ｜ 父={rect.GetParent()?.Name} 第 {idx} 个子节点 ｜ NCombatRoom {roomSize.X:0}×{roomSize.Y:0}" +
                                   $" ｜ %BgContainer {cs.X:0}×{cs.Y:0}" +
                                   $" ｜ 原版背景可见={(room.Background != null && GodotObject.IsInstanceValid(room.Background) && room.Background.Visible ? "是" : "否")}");
                    }
                    catch (Exception e) { Logger.Log("[CharBoss] Vantom 背景尺寸诊断失败: " + e.Message); }
                };
            }
        }
        catch { /* 纯诊断 */ }
    }
}
