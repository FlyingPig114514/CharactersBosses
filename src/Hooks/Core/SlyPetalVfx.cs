using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CharacterBosses.Core;

/// <summary>
/// **华丽猎打出「华丽收场」时的花瓣飘落**（用户 2026-12-17：
/// 「把塔 1 打华丽收场的动画（花瓣飘落）搞过来，当华丽猎打华丽收场时和 2 代特效一起播放」）。
///
/// 素材来源：**1 代本体** `desktop-1.0.jar` 的 `images/vfx/petal/petal1..4.png`
/// （那 4 张 32×32 的白色花瓣，1 代 `PetalEffect` / `GrandFinalEffect` 用的就是它们），
/// 已 base64 内嵌在本文件里 —— 不再需要往 PCK 里加任何资源。
///
/// ★★ v0.2.1274：宿主从**她的生物节点**换成自建 HUD 层 <see cref="UI.BossHudLayer"/>
///   （`CanvasLayer`、屏幕坐标、盖在战斗 UI 上）⇒ 不再跟着她缩放/位移，也不再只在她附近。
///
/// ★★★ v0.2.1275（用户 2026-12-15：「花瓣的下落似乎过快。你看看能不能**完全照搬 1 代的效果**」）：
///   动画**整段搬进 <see cref="SlyPetalLayer"/>** —— 片数（80）、节奏（每 0.1 s 4 片 × 2.0 s）、
///   单片寿命（4.0 s）、速度（(200~300)×(1.0~2.5)×k px/s）、**方向（1 代是从屏幕下方往上飘）**、
///   12 帧贴图动画、加色混合、最后 1 秒淡出，全部按 1 代 `PetalEffect` / `GrandFinalEffect`
///   的反编译逐行照抄（本机 JDK 的 `javap -c -p`，产物在 `.tmp\sts1jar\`）。
///   v0.2.1274 那版「110 片、向下 600~1000 px/s、带缓动与自转」是我们自己编的 ⇒ 已删除。
///   本文件只剩两件事：**挂在哪**（HUD 层）、**素材从哪来**（1 代 `images/vfx/petal/petal1..4.png`，base64 内嵌）。
///   纯本地表现：不参与任何确定性 / 联机逻辑，随机种子只用于「每场长得一样」。
/// </summary>
internal static class SlyPetalVfx
{
    /// <summary>四张花瓣（PNG 的 base64，来自 1 代本体）。</summary>
    private static readonly string[] PetalPng =
    {
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAMAAABEpIrGAAAAclBMVEUAAAD///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////9eWEHEAAAAJXRSTlMAkmQ1He/VxL63m42ASOLQh3p0aEsuJRIPA/r359zPrKZdTUQn8U3MqgAAAQFpVFh0WE1MOmNvbS5hZG9iZS54bXAAAAAAADw/eHBhY2tldCBiZWdpbj0i77u/Ij8+PHI6UkRGIHhtbG5zOnI9Imh0dHA6Ly93d3cudzMub3JnLzE5OTkvMDIvMjItcmRmLXN5bnRheC1ucyMiPjxyOkRlc2NyaXB0aW9uIHhtbG5zOng9Imh0dHA6Ly9ucy5hZG9iZS5jb20veGFwLzEuMC8iPjx4OkNyZWF0ZURhdGU+MjAxOC0xMC0xM1QxMzo0MjoyNS0wMDowMDwveDpDcmVhdGVEYXRlPjwvcjpEZXNjcmlwdGlvbj48L3I6UkRGPjw/eHBhY2tldCBlbmQ9InIiPz7rWQjDAAAAoklEQVQ4y83RVw7CMBBF0UkjvZGQQm9v/1tEAmPHZkZ8wvm9I0tPpr8z+lkSp95l5vPURHg5+Fy/VjDiwc3hCZYosHsfwbENl93Hp5qMApxO9zVYq1D1OwTvsS0EnjpIvh0cIcjVQQ1Bpg5iCAp7pTxzAs/8Rs72lrSZG9rQ0tnNVUm2zu75SK5gZ3K6IUagc0+88rndu5Eo2xfqbcFQ0k88AKmsPO2EH54QAAAAAElFTkSuQmCC",
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAMAAABEpIrGAAAAb1BMVEUAAAD///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////8v0wLRAAAAJHRSTlMAn2nu5olaUDouG/330K2mmY54ZEY+NQ0IA93c1Me+uracmpL2GNTCAAABAWlUWHRYTUw6Y29tLmFkb2JlLnhtcAAAAAAAPD94cGFja2V0IGJlZ2luPSLvu78iPz48cjpSREYgeG1sbnM6cj0iaHR0cDovL3d3dy53My5vcmcvMTk5OS8wMi8yMi1yZGYtc3ludGF4LW5zIyI+PHI6RGVzY3JpcHRpb24geG1sbnM6eD0iaHR0cDovL25zLmFkb2JlLmNvbS94YXAvMS4wLyI+PHg6Q3JlYXRlRGF0ZT4yMDE4LTEwLTEzVDEzOjQyOjI1LTAwOjAwPC94OkNyZWF0ZURhdGU+PC9yOkRlc2NyaXB0aW9uPjwvcjpSREY+PD94cGFja2V0IGVuZD0iciI/PutZCMMAAACXSURBVDjL3dJXDsIwEEXRsUmxUyEhjV7e/teIkAaME88CyPm9T1Fsmf7OZBKtddJPQt+rKAeQH1Qayv0FTpksuobvmvk9xlzkLZ5YOo6uVwjZfbtCUNFxbyGIeXCGQPGghKDmwQlM+sta6IXhgUVYSx93+QzyRWw0/eoq+FRGM/bmavSwFNDwt7dmlF7Uu6YDydJmoHV6AePvMUI2wHImAAAAAElFTkSuQmCC",
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAMAAABEpIrGAAAAZlBMVEUAAAD///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////+Vn2moAAAAIXRSTlMAYi31y7uWjoZrQiP97dzXxHNwSjsVEL+vo6B/cVI4IgRmkf4qAAABAWlUWHRYTUw6Y29tLmFkb2JlLnhtcAAAAAAAPD94cGFja2V0IGJlZ2luPSLvu78iPz48cjpSREYgeG1sbnM6cj0iaHR0cDovL3d3dy53My5vcmcvMTk5OS8wMi8yMi1yZGYtc3ludGF4LW5zIyI+PHI6RGVzY3JpcHRpb24geG1sbnM6eD0iaHR0cDovL25zLmFkb2JlLmNvbS94YXAvMS4wLyI+PHg6Q3JlYXRlRGF0ZT4yMDE4LTEwLTEzVDEzOjQyOjI1LTAwOjAwPC94OkNyZWF0ZURhdGU+PC9yOkRlc2NyaXB0aW9uPjwvcjpSREY+PD94cGFja2V0IGVuZD0iciI/PutZCMMAAABxSURBVDjL7c85EkVQEEDRfvPkm/kzev+bFDwKpYVK4qQ3unA7wcArVn6tLZkPRO7dJxMYPaRmzTZXrwS3hG6X/FdISOsp8yfSFEQpHvhB9KZzXsPMil3NjIeVxhdaJvOjMo4DITiJuWFdC4d4EeB2mRGl3hTbIREJpwAAAABJRU5ErkJggg==",
        "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAMAAABEpIrGAAAAVFBMVEUAAAD///////////////////////////////////////////////////////////////////////////////////////////////////////////8wXzyWAAAAHHRSTlMA3tnW0czFrpMkwLygj27w5+W4tK+Zg3VyaVMa42ub7AAAAQFpVFh0WE1MOmNvbS5hZG9iZS54bXAAAAAAADw/eHBhY2tldCBiZWdpbj0i77u/Ij8+PHI6UkRGIHhtbG5zOnI9Imh0dHA6Ly93d3cudzMub3JnLzE5OTkvMDIvMjItcmRmLXN5bnRheC1ucyMiPjxyOkRlc2NyaXB0aW9uIHhtbG5zOng9Imh0dHA6Ly9ucy5hZG9iZS5jb20veGFwLzEuMC8iPjx4OkNyZWF0ZURhdGU+MjAxOC0xMC0xM1QxMzo0MjoyNS0wMDowMDwveDpDcmVhdGVEYXRlPjwvcjpEZXNjcmlwdGlvbj48L3I6UkRGPjw/eHBhY2tldCBlbmQ9InIiPz7rWQjDAAAAQ0lEQVQ4y+3KtRGAQBAAwJfTN9z77xMCElpgbuN15meu89hW4USIEIN/hIiJl6Zv0FbLnAnC0PU+AuVx4iJSd3XGfN2ObQITvmBgnQAAAABJRU5ErkJggg=="
    };

    private static Texture2D?[]? _tex;
    private static CanvasItemMaterial? _additive;
    private static int _logs;

    /// <summary>整屏花瓣雨（只对华丽猎的「华丽收场」生效，其它牌内部先比 entry ⇒ 零开销）。</summary>
    internal static void Play(Monsters.CharBossMonster? boss, string? entry)
    {
        try
        {
            if (boss == null) return;
            if (!string.Equals(entry, "GRAND_FINALE", StringComparison.Ordinal)) return;

            var creature = boss.Creature;

            // 宿主：**屏幕坐标的 HUD 层**（不再挂在她身上 —— 见类注释「v0.2.1274 整场花瓣」）。
            Node? host = null;
            try { host = UI.BossHudLayer.Get(); } catch { host = null; }
            if (host == null)
            {
                // 兜底：拿不到 CanvasLayer 就退回战斗房节点（这时坐标是场景坐标，下面按视口尺寸铺）
                var room = NCombatRoom.Instance;
                host = (Node?)room?.GetCreatureNode(creature) ?? room;
            }
            if (host == null)
            {
                if (_logs++ < 3) Logger.Log("[CharBoss] 花瓣特效：找不到可挂的节点 ⇒ 跳过");
                return;
            }

            // 视口尺寸（花瓣铺满整屏用它）
            Vector2 size = new(1920f, 1080f);
            try
            {
                var vp = (host as Node)?.GetViewport();
                var rect = vp?.GetVisibleRect().Size ?? Vector2.Zero;
                if (rect.X > 100f && rect.Y > 100f) size = rect;
            }
            catch { /* 用默认 1920×1080 */ }

            _tex ??= BuildTextures();
            if (_tex == null || _tex.Length == 0) return;

            // ★★★ v0.2.1275（用户 2026-12-15：「花瓣的下落似乎过快。你看看能不能**完全照搬 1 代的效果**」）：
            //   以前这 110 片花瓣是我们自己写的（从上往下 600~1000 px/s、1.5~3.6 秒、还带缓动和自转）。
            //   现在整段搬进 `SlyPetalLayer`（1 代 `PetalEffect` / `GrandFinalEffect` 的数字逐行照抄，
            //   依据见那个文件的类注释；反编译产物在 `.tmp\sts1jar\PetalEffect.txt`）
            //   —— 本方法只负责「挂在哪、播多久、种子是什么」。种子仍按她的 CombatId 固定（纯本地表现）。
            var layer = new SlyPetalLayer { Name = "CharBossPetalVfx" };
            host.AddChild(layer);
            layer.Begin(size, 0x5A1B + (int)(creature?.CombatId ?? 0), _tex,
                        _additive ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add });

            if (_logs++ < 6)
            {
                Logger.Log($"[CharBoss] 花瓣特效（**照搬 1 代** PetalEffect / GrandFinalEffect）：" +
                           $"每 {SlyPetalLayer.SpawnEverySec:0.0} s 出 {SlyPetalLayer.PetalsPerTick} 片 × " +
                           $"{SlyPetalLayer.SpawnTicks} 拍 = {SlyPetalLayer.PetalsPerTick * SlyPetalLayer.SpawnTicks} 片；" +
                           $"单片活 {SlyPetalLayer.PetalLifeSec:0.0} s、**从屏幕下方往上飘**（1 代就是往上，不是下落）；" +
                           $"速度 (200~300)×(1.0~2.5)×k px/s、k = 视口宽/1920 = {(size.X / 1920f):0.000}；" +
                           $"12 帧贴图动画 + 加色混合 + 最后 1 秒淡出 ⇒ 整组 {SlyPetalLayer.TotalSec:0.0} 秒" +
                           $"（视口 {size.X:0}×{size.Y:0}，素材 = 1 代 petal1..4）");
            }
        }
        catch (Exception e)
        {
            if (_logs++ < 3) Logger.Log("[CharBoss] 花瓣特效失败（不影响战斗）: " + e.Message);
        }
    }

    private static Texture2D?[]? BuildTextures()
    {
        try
        {
            var list = new System.Collections.Generic.List<Texture2D>();
            foreach (var b64 in PetalPng)
            {
                try
                {
                    var img = new Image();
                    if (img.LoadPngFromBuffer(Convert.FromBase64String(b64)) != Error.Ok) continue;
                    list.Add(ImageTexture.CreateFromImage(img));
                }
                catch { /* 单张失败不影响其它 */ }
            }
            return list.Count == 0 ? null : list.ToArray();
        }
        catch { return null; }
    }
}
