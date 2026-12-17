using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// **第三方皮肤 mod 兼容（第四层，v0.2.1338）** —— 用户 2026-12-17：
/// 「与工坊『夜隐猫忍（静默猎手皮肤/卡图）』兼容：它会导致静默猎手 Boss 的模型变成空气」。
///
/// ## 为什么前三层都救不了它（反编译 `ATA_Silent.dll` v0.1.6）
/// 1. 它把 `CharacterModel.VisualsPath` 改成
///    `res://ATA_Silent/scenes/creature_visuals/silent.tscn` ⇒ **第一/二层已经生效**
///    （我们的 Boss 确实拿到了它的场景，所以才会「没模型」而不是「原版模型」）。
/// 2. 但「给这只生物**套上皮肤 / 起 Idle 动画**」那一步，它写在
///    <c>SilentSpineRuntime.TryInitCombat(NCreature)</c> / <c>Main.TryAttachSilentCombatSkinController(NCreature)</c>
///    里，而**两个入口的第一道判据都是**：
///    <code>
///    IsSilentCreature(creature) = creature.Player != null &amp;&amp; creature.Player.Character.Id.Entry == "silent"
///    </code>
///    我们的 Boss 是**怪物**：`NCreature` 建节点那一刻 `Creature.Player` 还是 null
///    （影子玩家是进房之后 `AfterAddedToRoom` 才绑的，见 <see cref="SkinReadyPatchReplay"/> 的说明）
///    ⇒ 它一律 return。它的场景 <c>silent.tscn</c> 自带的脚本 <c>SilentCreatureVisuals._Ready</c>
///    只有在 <c>NCreatureVisuals.SpineBody != null</c> 时才会去套 skin1，而 vanilla
///    `NCreatureVisuals._Ready` 只在 `%Visuals` 本身是 SpineSprite 时才给 `SpineBody` 赋值
///    ⇒ 它这套「自己套皮肤」的路对 Boss 也可能整条不成立。
///    **骨架没套皮肤 ⇒ 一个附件都画不出来 ⇒ 玩家看到的就是「空气」。**
/// 3. `SkinReadyPatchReplay` 只能补跑**挂在 `NCreature._Ready` 上的后置补丁**；
///    这个 mod 是 `_harmony.PatchAll()` + 自己一套运行时，补跑不到。
///
/// ## 这层做什么
/// ① 影子玩家绑好之后，**直接调用那个 mod 自己的公开入口**（反射 + 类型名，没装就一个字节都不动）：
///    `SilentSpineRuntime.TryInitCombat(node)`（套皮肤 + 起 Idle）＋
///    `Main.TryAttachSilentCombatSkinController(node)`（挂上它自己的血量切换皮肤控制器）。
/// ② **通用自愈**：任何第三方立绘场景，只要骨架「画不出东西」（`GetBounds()` 是 0 面积），
///    就把它自己的 skin 逐个试一遍（`SetSkinByName` + `SetSlotsToSetupPose`），第一个画得出来的留下。
/// ③ 无论成没成，都记一行**骨架诊断**（视觉脚本类名 / spine 节点 / `SpineBody` 是否为空 /
///    动画数 / bounds 面积）⇒ 下次再出问题，日志直接指路。
/// </summary>
internal static class BossThirdPartySkinCompat
{
    private const BindingFlags StaticAny =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed class Pending
    {
        internal NCreature Node = null!;
        internal string Key = string.Empty;
        internal long DueUsec;
        internal int Stage;
    }

    private static readonly List<Pending> Waiting = new();
    private static int _logged;
    private static int _healed;

    /// <summary>战斗换了就清账（避免把上一场的节点引用留着）。</summary>
    internal static void ResetForNewFight()
    {
        try { Waiting.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>影子玩家绑好之后调（`CharBossMonster.AfterAddedToRoom`）。</summary>
    internal static void AfterShadowBound(Monsters.CharBossMonster boss, NCreature? node, string why)
    {
        try
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            var visuals = node.Visuals;
            if (visuals == null) return;

            // ① 那个 mod 自己的入口（没有这个类型就什么都不做）
            bool called = CallSilentSkinMod(node);

            // ② 骨架诊断（只读）
            var spine = FindSpineSprite(visuals);
            var mega = spine != null ? ToMegaSprite(spine) : null;
            if (_logged++ < 12 || called)
            {
                _logged++;
                Logger.Log($"[CharBoss] 立绘兼容({why})：{boss.Def.Key} 视觉脚本={visuals.GetType().Name}" +
                           $"、spine 节点={(spine == null ? "<没找到>" : spine.Name + "/" + spine.GetClass())}" +
                           $"、NCreatureVisuals.SpineBody={(visuals.SpineBody == null ? "空" : "有")}" +
                           $"{Describe(mega)}" +
                           (called ? "；已调用第三方皮肤 mod 的初始化入口（ATA_Silent）" : string.Empty));
            }

            // ③ 通用自愈：骨架画不出东西 ⇒ 逐个 skin 试（1.2 s 后再看一次，等资源/皮肤就位）
            Waiting.Add(new Pending
            {
                Node = node,
                Key = boss.Def.Key + "/" + (boss.Creature?.CombatId.ToString() ?? "?"),
                DueUsec = (long)Time.GetTicksUsec() + 1_200_000L,
            });
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 立绘兼容失败（忽略）: " + e.Message);
        }
    }

    /// <summary>每帧（`BossFrameTickPatch` 里）跑一次到期的自愈检查。</summary>
    internal static void Tick()
    {
        if (Waiting.Count == 0) return;
        try
        {
            long now = (long)Time.GetTicksUsec();
            for (int i = Waiting.Count - 1; i >= 0; i--)
            {
                var w = Waiting[i];
                if (now < w.DueUsec) continue;
                Waiting.RemoveAt(i);
                TryHeal(w);
            }
        }
        catch { /* 忽略 */ }
    }

    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 调 `ATA_Silent`（夜隐猫忍 / 忍者阿塔）自己的两个入口。
    /// 反编译原文：`SilentSpineRuntime.TryInitCombat(NCreature)`（public static）、
    /// `Main.TryAttachSilentCombatSkinController(NCreature)`（private static）。
    /// </summary>
    private static bool CallSilentSkinMod(NCreature node)
    {
        bool ok = false;
        try
        {
            var runtime = Core.ModTypeFinder.Find("ATA_Silent.Main.SilentSpineRuntime")
                          ?? Core.ModTypeFinder.Find("ATA_Silent.SilentSpineRuntime");
            var init = runtime?.GetMethod("TryInitCombat", StaticAny, null, new[] { typeof(NCreature) }, null);
            if (init != null)
            {
                init.Invoke(null, new object[] { node });
                ok = true;
            }

            var main = Core.ModTypeFinder.Find("ATA_Silent.Main");
            var attach = main?.GetMethod("TryAttachSilentCombatSkinController", StaticAny, null,
                new[] { typeof(NCreature) }, null);
            if (attach != null)
            {
                attach.Invoke(null, new object[] { node });
                ok = true;
            }
        }
        catch (Exception e)
        {
            if (_logged < 6)
            {
                Logger.Log("[CharBoss] 调第三方皮肤 mod 初始化失败（忽略）: " +
                           (e.InnerException?.Message ?? e.Message));
            }
        }
        return ok;
    }

    private static void TryHeal(Pending w)
    {
        try
        {
            if (w.Node == null || !GodotObject.IsInstanceValid(w.Node)) return;
            var visuals = w.Node.Visuals;
            if (visuals == null) return;
            var spineNode = FindSpineSprite(visuals);
            var spine = spineNode != null ? ToMegaSprite(spineNode) : null;
            if (spine == null) return;

            var skel = spine.GetSkeleton();
            var data = skel?.GetData();
            if (skel == null || data == null) return;

            if (!LooksEmpty(skel)) return;         // 画得出来 ⇒ 不碰

            // 画不出东西 ⇒ 把它自己的 skin 逐个试
            string? prev = null;
            try { prev = CurrentSkinName(skel); } catch { /* 忽略 */ }
            var tried = new List<string>();
            foreach (var skinObj in GetSkins(data))
            {
                string? name = SkinNameOf(skinObj);
                if (string.IsNullOrEmpty(name) || name == prev) continue;
                if (tried.Contains(name)) continue;
                tried.Add(name);
                try
                {
                    skel.SetSkinByName(name!);
                    skel.SetSlotsToSetupPose();
                }
                catch { continue; }
                if (LooksEmpty(skel)) continue;

                _healed++;
                Logger.Log($"[CharBoss] 立绘自愈：{w.Key} 的骨架原 skin（{prev ?? "<未知>"}）" +
                           $"画不出东西 ⇒ 换成 skin「{name}」后正常（试过：{string.Join("/", tried)}）");
                return;
            }

            if (_healed < 8)
            {
                Logger.Log($"[CharBoss] ⚠ 立绘自愈：{w.Key} 的骨架画不出东西，{tried.Count} 个 skin 全试过都不行" +
                           $"（原 skin={prev ?? "<未知>"}；脚本={visuals.GetType().Name}" +
                           $"、SpineBody={(visuals.SpineBody == null ? "空" : "有")}）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 立绘自愈失败（忽略）: " + e.Message);
        }
    }

    // ── 骨架状态小工具 ────────────────────────────────────────────────────

    private static string Describe(MegaSprite? spine)
    {
        try
        {
            if (spine == null) return "、骨架=<拿不到 MegaSprite>";
            var skel = spine.GetSkeleton();
            var data = skel?.GetData();
            if (skel == null || data == null) return "、骨架数据=null";
            var b = skel.GetBounds();
            int anims = 0;
            try { anims = data.GetAnimationNames()?.Count ?? 0; } catch { /* 忽略 */ }
            return $"、动画 {anims} 个、bounds {b.Size.X:0}x{b.Size.Y:0}、skin={CurrentSkinName(skel) ?? "?"}" +
                   $"{(LooksEmpty(skel) ? "（⚠ 0 面积 = 什么都画不出来）" : string.Empty)}";
        }
        catch { return string.Empty; }
    }

    private static bool LooksEmpty(MegaSkeleton skel)
    {
        try
        {
            var b = skel.GetBounds();
            return b.Size.X * b.Size.Y < 1f;
        }
        catch { return false; }
    }

    private static string? CurrentSkinName(MegaSkeleton skel)
    {
        try
        {
            // ⚠ `MegaSpineBinding.Call` 是 protected ⇒ 走它的 `BoundObject`（Godot 原生对象）
            var bound = skel.BoundObject;
            if (bound == null) return null;
            var v = bound.Call("get_skin");
            var skin = v.AsGodotObject();
            if (skin == null) return null;
            return SkinNameOf(skin);
        }
        catch { return null; }
    }

    private static Godot.Collections.Array<GodotObject>? GetSkins(MegaSkeletonDataResource data)
    {
        try { return data.GetSkins(); }
        catch { return null; }
    }

    private static string? SkinNameOf(Godot.GodotObject? skin)
    {
        if (skin == null) return null;
        foreach (var m in new[] { "get_name", "GetName", "name" })
        {
            try
            {
                var v = skin.Call(m);
                var s = v.AsString();
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch { /* 试下一个 */ }
        }
        return null;
    }

    /// <summary>按**类名**找 Boss 立绘里的 SpineSprite（跟 `ATA_Silent` 自己那套一致，不靠节点名）。</summary>
    private static Node2D? FindSpineSprite(Node root)
    {
        try
        {
            foreach (var child in root.GetChildren(false))
            {
                if (child is Node2D n2 && n2.GetClass() == "SpineSprite") return n2;
            }
            foreach (var child in root.GetChildren(false))
            {
                if (child is Node c && c.GetChildCount() > 0)
                {
                    var deep = FindSpineSprite(c);
                    if (deep != null) return deep;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static MegaSprite? ToMegaSprite(Node2D node)
    {
        try { return new MegaSprite((Variant)(GodotObject)node); }
        catch { return null; }
    }
}
