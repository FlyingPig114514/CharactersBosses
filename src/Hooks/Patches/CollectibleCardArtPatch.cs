#if STS2_113
using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1642 ~ 1647（用户 2026-12-25 / 26）：宠物藏品的**卡面** = 紫色星芒底 + 这只怪自己
/// （原版 `creature_visuals/{osty,wuppy,paels_legion}.tscn`，会播待机动画），不能偏出肖像格、不能消失。
/// 现有三种：奥斯提 / 瓦皮 / 佩尔的士兵（v0.2.1647 加的）。
///
/// 走过的弯路（都记下来，别再踩）：
///   · **BETA 占位图**：卡面肖像来自 `CardModel.Portrait`（非 virtual）= `ResourceLoader.Load&lt;Texture2D&gt;(PortraitPath)`；
///     我们随 PCK 打的是**原始 PNG（没有 .import）** ⇒ `ResourceLoader.Exists` 为 false ⇒ 退回
///     `MissingPortraitPath`。⇒ 只能自己在 `NCard.UpdatePortrait` 之后把 `_portrait.Texture` 换成
///     `Image.LoadPngFromBuffer` 现建的 ImageTexture（大图界面走 `SetPortraitTexture`，那边也要盖）。
///   · **怪物飘出卡框**：不能挂在 `NCard.OverlayContainer`（那是普通 `Node`，`FullRect` 锚点没参照）；
///     要挂成**卡面（Control）的直接子节点**，矩形从 `_portrait` 的变换算出来，并 `ClipContents`。
///   · **包围盒别用场景里的 `Bounds`**：它把火焰挂点 / 特效也算进去（奥斯提那个框比实际大好几倍）。
///     用骨架自己的 `Skeleton.getBounds()` —— 那才是「此刻画出来的东西」的范围。
///   · **骨架刚进树时姿态还没生效**：进树第一帧量到的是 setup pose ⇒ 量完先摆一次，
///     再等两拍（0.05s / 0.45s）按真实姿态重摆。
///   · 图鉴的卡面节点是**复用**的（同一张 NCard 会换成另一张牌）：不是我们的牌必须把图层拆掉；
///     在三种宠物之间切换时立绘也要跟着换（node meta `cbKind` 记种类）。
/// </summary>
[HarmonyPatch]
internal static class CollectibleCardArtPatch
{
    private const string SwirlPng = "res://CharacterBosses/images/cards/collectible_purple_swirl.png";
    private const string RootName = "CharBossCollectibleArt";
    private const string PetName = "CharBossCollectiblePet";
    private const string AnimMeta = "cbAnim";
    private const string KindMeta = "cbKind";

    private const string KindOsty = "osty";
    private const string KindWappy = "wappy";
    private const string KindPael = "pael";

    /// <summary>
    /// 立绘最多占肖像格的多少。★ v0.2.1645：0.92 → 0.68 —— 用户拿崩坠的藏品牌对比
    /// （蛇行扼杀者 / 盛碗虫 / 树叶史莱姆），人家的立绘只占肖像格 6~7 成、四周留紫底边，
    /// 我们 0.92 顶到卡框、显得「有点大」。
    /// ★ v0.2.1648：**佩尔的士兵单独再小一档**（0.55）—— 它骨架本身是个实心大肉团，
    ///   同样 0.68 的占比看着比奥斯提 / 瓦皮大一圈（用户实机反馈「有点大了」）。
    /// </summary>
    private const float Fill = 0.68f;

    private const float FillPael = 0.55f;

    private static float FillOf(string kind) => kind == KindPael ? FillPael : Fill;

    private static Texture2D? _swirl;
    private static FieldInfo? _fPortrait;
    private static readonly Dictionary<string, int> _fitLogs = new();
    private static readonly HashSet<string> _animLogged = new();

    private static MethodBase? Target() => AccessTools.Method(typeof(NCard), "UpdatePortrait", new Type[0]);
    private static bool Prepare() => Target() != null;
    private static MethodBase? TargetMethod() => Target();

    /// <summary>这张牌要不要我们画卡面？返回宠物种类（不认识就 null）。</summary>
    private static string? KindOf(CardModel? model)
    {
        if (model is CharacterBosses.Cards.OstieCollectible) return KindOsty;
        if (model is CharacterBosses.Cards.WappyCollectible) return KindWappy;
        if (model is CharacterBosses.Cards.PaelsLegionCollectible) return KindPael;
        return null;
    }

    private static string SceneOf(string kind) => kind switch
    {
        KindOsty => "res://scenes/creature_visuals/osty.tscn",
        KindWappy => "res://scenes/creature_visuals/wuppy.tscn",
        _ => "res://scenes/creature_visuals/paels_legion.tscn",
    };

    /// <summary>兜底包围盒（骨架还没准备好时用；抄自各原版场景的 Bounds / CenterPos）。</summary>
    private static Vector2 FallbackSize(string kind) => kind switch
    {
        KindOsty => new Vector2(232f, 408f),
        KindWappy => new Vector2(164f, 123f),
        _ => new Vector2(154f, 94f),
    };

    private static Vector2 FallbackCenter(string kind) => kind switch
    {
        KindOsty => new Vector2(-15f, -109f),
        KindWappy => new Vector2(5f, -134f),
        _ => new Vector2(3f, -42f),
    };

    private static string LabelOf(string kind) => kind switch
    {
        KindOsty => "奥斯提",
        KindWappy => "瓦皮",
        _ => "佩尔的士兵",
    };

    private static readonly string[] IdleCandidates = { "idle_loop", "idle", "Idle", "idle_start", "revive" };

    [HarmonyPostfix]
    public static void Postfix(NCard __instance)
    {
        try
        {
            if (__instance == null) return;
            CardModel? model = null;
            try { model = __instance.Model; } catch { model = null; }

            string? kind = KindOf(model);

            // 卡面节点是复用的 ⇒ 换成别的牌了就把我们的图层拆掉（否则别的牌上会留一只怪）
            if (kind == null)
            {
                var stale = __instance.GetNodeOrNull<Control>(RootName);
                if (stale != null) { try { stale.QueueFree(); } catch { /* 忽略 */ } }
                return;
            }

            var portrait = PortraitOf(__instance);
            if (portrait == null) return;

            // ① 把那张 BETA 占位图换成我们画的紫色星芒
            var swirl = _swirl ??= LoadPngTexture(SwirlPng);
            if (swirl != null && !ReferenceEquals(portrait.Texture, swirl)) portrait.Texture = swirl;

            // ② 肖像格在**卡面本地坐标**里的矩形（卡会被缩放/旋转，所以走变换算）
            Vector2 boxPos, boxSize;
            try
            {
                Transform2D rel = __instance.GetGlobalTransform().AffineInverse() * portrait.GetGlobalTransform();
                boxPos = rel.Origin;
                boxSize = portrait.Size * rel.Scale;
            }
            catch { return; }
            if (boxSize.X < 8f || boxSize.Y < 8f) return;

            // ③ 我们自己的图层：卡面的直接子节点（Control），裁在肖像格里 ⇒ 不会溢出卡框
            var root = __instance.GetNodeOrNull<Control>(RootName);
            if (root == null || !GodotObject.IsInstanceValid(root))
            {
                root = new Control
                {
                    Name = RootName,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    ClipContents = true,
                };
                __instance.AddChild(root);
            }
            root.Position = boxPos;
            root.Size = boxSize;

            // ④ 这只怪自己的立绘（原版场景，Spine 骨架）
            //   ⚠ 卡面节点是复用的：它上一张可能正好是我们的**另一张**牌（奥斯提 ⇄ 瓦皮 ⇄ 佩尔的士兵）
            //     ⇒ 立绘也要跟着换（v0.2.1645 修：之前 O→W 会在瓦皮卡上留一只奥斯提）。
            var pet = root.GetNodeOrNull<Node2D>(PetName);
            if (pet != null && GodotObject.IsInstanceValid(pet))
            {
                string haveKind = "";
                try { if (pet.HasMeta(KindMeta)) haveKind = pet.GetMeta(KindMeta).AsString(); } catch { /* 忽略 */ }
                if (haveKind != kind)
                {
                    try { root.RemoveChild(pet); pet.QueueFree(); } catch { /* 忽略 */ }
                    pet = null;
                }
            }
            bool fresh = false;
            if (pet == null || !GodotObject.IsInstanceValid(pet))
            {
                var scene = GD.Load<PackedScene>(SceneOf(kind));
                if (scene == null) return;
                var inst = scene.Instantiate();
                pet = inst as Node2D;
                if (pet == null)
                {
                    try { inst?.QueueFree(); } catch { /* 忽略 */ }
                    return;
                }
                pet.Name = PetName;
                try { pet.SetMeta(KindMeta, kind); } catch { /* 忽略 */ }
                root.AddChild(pet);
                fresh = true;
            }

            Fit(root, pet, kind, fresh);
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 藏品卡面 overlay 失败（忽略）: " + e.Message); } catch { /* 忽略 */ }
        }
    }

    /// <summary>按骨架当前的包围盒把立绘摆进肖像格（等比缩放 + 居中对齐）。</summary>
    private static void Fit(Control root, Node2D pet, string kind, bool fresh)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(root) || !GodotObject.IsInstanceValid(pet)) return;
            if (!root.IsInsideTree() || !pet.IsInsideTree()) return;

            // 待机动画：进树后立刻播（骨架也没别的姿态来源）
            if (!pet.HasMeta(AnimMeta)) TryPlayIdle(pet, kind);

            Vector2 boxSize = root.Size;
            if (boxSize.X < 8f || boxSize.Y < 8f) return;

            Rect2 content;
            bool exact = TryContentRect(pet, out content);
            if (!exact)
            {
                Vector2 natSize = FallbackSize(kind);
                Vector2 natCenter = FallbackCenter(kind);
                content = new Rect2(natCenter - natSize * 0.5f, natSize);
            }

            float fill = FillOf(kind);
            float s = Mathf.Min(boxSize.X * fill / Mathf.Max(1f, content.Size.X),
                                boxSize.Y * fill / Mathf.Max(1f, content.Size.Y));
            pet.Scale = new Vector2(s, s);
            pet.Position = boxSize * 0.5f - content.GetCenter() * s;

            LogFit(kind, exact, boxSize, content, s, fresh);

            // 刚进树那一帧骨架还是 setup pose ⇒ 等两拍按真实姿态再摆（v0.2.1644）
            if (fresh)
            {
                ScheduleRefit(root, pet, kind, 0.05);
                ScheduleRefit(root, pet, kind, 0.45);
            }
        }
        catch { /* 纯表现 */ }
    }

    private static void ScheduleRefit(Control root, Node2D pet, string kind, double seconds)
    {
        try
        {
            var tree = pet.GetTree();
            if (tree == null) return;
            var timer = tree.CreateTimer(seconds);
            if (timer == null) return;
            timer.Timeout += () =>
            {
                try
                {
                    if (!GodotObject.IsInstanceValid(root) || !GodotObject.IsInstanceValid(pet)) return;
                    Fit(root, pet, kind, false);
                }
                catch { /* 忽略 */ }
            };
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 立绘**当前画出来的范围**（pet 本地坐标、不含 pet 自己的缩放）：
    /// `MegaSprite.GetSkeleton().GetBounds()` 是骨架单位，再乘上骨架节点相对 pet 的变换。
    /// </summary>
    private static bool TryContentRect(Node2D pet, out Rect2 rect)
    {
        rect = default;
        try
        {
            var cv = pet as NCreatureVisuals;
            var body = cv?.SpineBody;
            if (body == null) return false;
            var skel = body.GetSkeleton();
            if (skel == null) return false;
            Rect2 sb = skel.GetBounds();
            if (sb.Size.X < 2f || sb.Size.Y < 2f) return false;

            var node = body.BoundObject as Node2D;
            Transform2D rel = node != null
                ? pet.GetGlobalTransform().AffineInverse() * node.GetGlobalTransform()
                : Transform2D.Identity;

            Vector2 a = rel * sb.Position;
            Vector2 b = rel * (sb.Position + sb.Size);
            Vector2 mn = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y));
            Vector2 mx = new Vector2(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y));
            if (mx.X - mn.X < 2f || mx.Y - mn.Y < 2f) return false;
            rect = new Rect2(mn, mx - mn);
            return true;
        }
        catch { return false; }
    }

    /// <summary>让立绘播待机动画（Spine）。名字逐个试 —— 三个场景的 preview 都是 `idle_loop`。</summary>
    private static void TryPlayIdle(Node2D pet, string kind)
    {
        try
        {
            var cv = pet as NCreatureVisuals;
            if (cv == null) return;
            var body = cv.SpineBody;
            if (body == null) return;          // 骨架还没挂上 ⇒ 下次再试

            string chosen = null;
            foreach (var n in IdleCandidates)
            {
                try { if (body.HasAnimation(n)) { chosen = n; break; } } catch { /* 试下一个 */ }
            }
            if (chosen == null)
            {
                pet.SetMeta(AnimMeta, "none");
                LogAnims(kind, null);
                return;
            }

            var acc = cv.SpineAnimation;
            if (!acc.IsValid) return;
            acc.SetAnimation(chosen, true, 0);
            pet.SetMeta(AnimMeta, chosen);
            LogAnims(kind, chosen);
        }
        catch { /* 纯表现 */ }
    }

    private static void LogAnims(string kind, string chosen)
    {
        try
        {
            if (!_animLogged.Add(kind)) return;
            Logger.Log($"[CharBoss] 藏品卡面：{LabelOf(kind)} 立绘待机动画 = {chosen ?? "（没找到可用动画）"}");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>每种宠物最多打 3 行：肖像格 / 骨架内容 / 缩放（调摆位直接看数字，不用猜）。</summary>
    private static void LogFit(string kind, bool exact, Vector2 boxSize, Rect2 content, float s, bool fresh)
    {
        try
        {
            _fitLogs.TryGetValue(kind, out int n);
            if (n >= 3) return;
            _fitLogs[kind] = n + 1;
            Logger.Log($"[CharBoss] 藏品卡面：{LabelOf(kind)} 立绘摆位#{n + 1}" +
                       $"{(fresh ? "(新建)" : "")}{(exact ? "" : "(兜底包围盒)")}" +
                       $" 格 {boxSize.X:0}×{boxSize.Y:0}、骨架内容 {content.Size.X:0}×{content.Size.Y:0}" +
                       $" @({content.Position.X:0},{content.Position.Y:0})、缩放 {s:0.000}");
        }
        catch { /* 忽略 */ }
    }

    private static TextureRect? PortraitOf(NCard card)
    {
        try
        {
            _fPortrait ??= typeof(NCard).GetField("_portrait", BindingFlags.Instance | BindingFlags.NonPublic);
            return _fPortrait?.GetValue(card) as TextureRect;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★ v0.2.1645：**大图查看界面会绕过 `UpdatePortrait`** ——
    /// `NInspectCardScreen.UpdateCardDisplay` 是 `_card.SetPortraitTexture(model.BigPortrait)`，
    /// 而 `BigPortrait` 在「没有 .import 的原始 PNG」上同样只能退回 BETA 占位图。
    /// 这里把肖像再换回我们的紫底（只对我们的藏品）。
    /// </summary>
    internal static void SwapSwirl(NCard? card)
    {
        try
        {
            if (card == null) return;
            CardModel? model = null;
            try { model = card.Model; } catch { model = null; }
            if (KindOf(model) == null) return;
            var portrait = PortraitOf(card);
            if (portrait == null) return;
            var swirl = _swirl ??= LoadPngTexture(SwirlPng);
            if (swirl != null && !ReferenceEquals(portrait.Texture, swirl)) portrait.Texture = swirl;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>我们随 PCK 打的是**原始 PNG**（没有 .import）⇒ 直接按字节建 ImageTexture。</summary>
    private static Texture2D? LoadPngTexture(string path)
    {
        try
        {
            if (!Godot.FileAccess.FileExists(path)) return null;
            var bytes = Godot.FileAccess.GetFileAsBytes(path);
            if (bytes == null || bytes.Length == 0) return null;
            var img = new Image();
            if (img.LoadPngFromBuffer(bytes) != Error.Ok) return null;
            return ImageTexture.CreateFromImage(img);
        }
        catch { return null; }
    }
}

/// <summary>
/// 大图查看界面（`NInspectCardScreen`）走的是 `NCard.SetPortraitTexture` —— 不经过 `UpdatePortrait`，
/// 所以在那边也要把肖像换回我们的紫底（见 `CollectibleCardArtPatch.SwapSwirl`）。
/// `SetPortraitTexture` 在 0.113 那份引用里可能不存在 ⇒ `Prepare()` 拿不到目标就整类跳过，不会报错。
/// </summary>
[HarmonyPatch]
internal static class CollectibleCardPortraitPatch
{
    private static MethodBase? Target()
    {
        try { return AccessTools.Method(typeof(NCard), "SetPortraitTexture", new Type[] { typeof(Texture2D) }); }
        catch { return null; }
    }

    private static bool Prepare() => Target() != null;

    private static MethodBase? TargetMethod() => Target();

    [HarmonyPostfix]
    private static void Postfix(NCard __instance)
    {
        CollectibleCardArtPatch.SwapSwirl(__instance);
    }
}
#endif
