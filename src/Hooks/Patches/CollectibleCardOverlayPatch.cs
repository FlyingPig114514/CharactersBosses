#if STS2_113
using System;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1639（用户 2026-12-25）：「**别乱用卡图**，就像崩坠作者做的其它藏品牌一样，
/// 图上的生物甚至是会动的（播放自己的待机动画）」。
///
/// 原版的卡面机制（反编译 `NCard.ReloadOverlay` / `CardModel.CreateOverlay`）：
/// <code>
/// if (Model.HasBuiltInOverlay) _cardOverlay = Model.CreateOverlay();
/// public Control CreateOverlay() => PreloadManager.Cache.GetScene(OverlayPath).Instantiate&lt;Control&gt;();
/// public string OverlayPath => SceneHelper.GetScenePath("cards/overlays/" + Id.Entry.ToLowerInvariant());
/// </code>
/// ⇒ **藏品牌那张「紫底 + 怪物」就是它自己的 overlay 场景**，崩坠把怪物骨架（会播 idle）做在里面。
/// 我们的两张藏品是原版 `CardModel` 子类、做不出那样的场景 ⇒ 这里在 `ReloadOverlay` 之后
/// 自己往 `OverlayContainer` 里塞一层：
///   · 底：`collectible_purple_swirl.png`（我们画的紫色漩涡，和崩坠藏品牌那张同气质）；
///   · 上面：**这只怪自己的 `NCreatureVisuals`**（`res://scenes/creature_visuals/osty.tscn` /
///     `wuppy.tscn`，原版就有），摆中间、能播 idle 就播 idle ⇒ 图上是活的。
/// 只对这两张牌生效；别的牌一格都不动。
/// </summary>
[HarmonyPatch]
internal static class CollectibleCardOverlayPatch
{
    private const string SwirlPng = "res://CharacterBosses/images/cards/collectible_purple_swirl.png";
    private const string OstyVisualScene = "res://scenes/creature_visuals/osty.tscn";
    private const string WappyVisualScene = "res://scenes/creature_visuals/wuppy.tscn";
    private const string RootName = "CharBossCollectibleOverlay";

    private static MethodBase? Target()
    {
        try
        {
            return AccessTools.Method(typeof(NCard), "ReloadOverlay");
        }
        catch { return null; }
    }

    private static bool Prepare() => Target() != null;

    private static MethodBase? TargetMethod() => Target();

    [HarmonyPostfix]
    public static void Postfix(NCard __instance)
    {
        try
        {
            if (__instance == null) return;
            CardModel? model = null;
            try { model = __instance.Model; } catch { model = null; }
            if (model == null) return;

            bool osty = model is CharacterBosses.Cards.OstieCollectible;
            bool wappy = model is CharacterBosses.Cards.WappyCollectible;
            if (!osty && !wappy) return;

            var container = __instance.OverlayContainer;
            if (container == null || !GodotObject.IsInstanceValid(container)) return;

            // 先清掉我们上一次加的（ReloadOverlay 会重建，别叠层）
            foreach (var child in container.GetChildren())
            {
                if (child?.Name == RootName) { child.QueueFree(); }
            }

            var root = new Control
            {
                Name = RootName,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            root.SetAnchorsPreset(Control.LayoutPreset.FullRect);

            // ① 紫色漩涡底
            var swirl = LoadPngTexture(SwirlPng);
            if (swirl != null)
            {
                var bg = new TextureRect
                {
                    Name = "Swirl",
                    Texture = swirl,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                root.AddChild(bg);
            }

            // ② 怪物本体（原版 creature_visuals 场景，会自己播 idle）
            var scene = GD.Load<PackedScene>(osty ? OstyVisualScene : WappyVisualScene);
            if (scene != null)
            {
                var vis = scene.Instantiate();
                if (vis is Node2D n2)
                {
                    n2.Name = "PetVisuals";
                    root.AddChild(n2);
                    try
                    {
                        // 摆到卡面中间并缩到合适大小（原版怪物是「战场尺寸」，卡面小得多）
                        n2.Position = new Vector2(250f, 210f);
                        n2.Scale = new Vector2(0.45f, 0.45f);
                        foreach (var m in new[] { "PlayIdle", "PlayIdleAnim", "PlayAnimation" })
                        {
                            if (n2.HasMethod(m))
                            {
                                if (m == "PlayAnimation") n2.Call(m, "idle");
                                else n2.Call(m);
                                break;
                            }
                        }
                    }
                    catch { /* 纯表现 */ }
                }
                else
                {
                    try { vis.QueueFree(); } catch { /* 忽略 */ }
                }
            }

            container.AddChild(root);
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 藏品卡面 overlay 失败（忽略）: " + e.Message); } catch { /* 忽略 */ }
        }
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
#endif
