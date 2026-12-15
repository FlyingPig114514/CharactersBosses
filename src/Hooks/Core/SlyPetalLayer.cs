using System;
using System.Collections.Generic;
using Godot;

namespace CharacterBosses.Core;

/// <summary>
/// 华丽猎打出「华丽收场」时的**花瓣**——**逐帧照搬 1 代本体**（v0.2.1275）。
///
/// 用户 2026-12-15：「花瓣的下落似乎过快。你看看能不能**完全照搬 1 代的效果**」。
/// 所以这一版的每个数字都是从 1 代 `desktop-1.0.jar` 里用 `javap -c -p` 读出来的，
/// **一个都没有自己编**（`tools/ilspy-cli` 只认 .NET，1 代是 Java ⇒ 用本机 JDK 的 javap，
/// 反编译产物在 `.tmp\sts1jar\PetalEffect.txt` / `GrandFinalEffect.txt` / `GrandFinale.txt`）。
///
/// ── 1 代原样（`com/megacrit/cardcrawl/vfx/PetalEffect.java`）──────────────────────
///   · 坐标基准：`Settings.scale = Gdx.graphics.getWidth() / 1920f`（`Settings.initialize` 实测），
///     所以 1 代的长度单位是「**1920 宽的逻辑屏**」，本文件用 `k = 视口宽 / 1920` 换算；
///   · 生成点：`x = random(100, 1820) * k`、`y = 屏高 + random(20, 300) * k`
///     ⇒ **从屏幕下方之外起**，横向铺满整屏（左右各留 5%）；
///   · 速度：`vY = random(200, 300) * scale * k`、`vX = random(-100, 100) * scale * k`，
///     其中 `scale = random(1.0, 2.5) * k` ⇒ 越大片飘得越快、横漂越大；
///     `update()` 是 `y -= vY * dt`（libGDX 的 y 朝下）⇒ **花瓣是往上飘的**（1 代就是这么写的，
///     不是下落 —— 我们以前那版「从上往下 600~1000 px/s」是自己写的，难怪看着太快）；
///   · 匀速直线，**没有任何缓动/自转**（`rotation` 只在构造时定：`random(-10, 10)`，
///     一半概率再 `+180`；`update()` 全程不改它）；
///   · 尺寸：`scale` 用 32×32 的贴图 ⇒ 屏幕上是 `32 * scale` px，另加 `scaleY = random(1.0, 1.2)` 压扁；
///   · 颜色：`Color(1, random(0.7, 0.9), random(0.7, 0.9), 1)`，**加色混合**（`setBlendFunction(770, 1)`）；
///   · 寿命 `duration = 4.0` s：`> 1` s 时全不透明，最后 1 秒 `alpha = duration` 线性淡出；
///   · 贴图动画：12 帧循环（`frame` 初值 `random(8)`，`frame++`，`> 11` 归 0），
///     帧间隔 = `0.05 * scale` 秒（`animTimer -= dt / scale`）⇒ 大片换帧更慢；
///     12 帧按 1 代 `render()` 里那张 `tableswitch` 逐帧对：petal 0,1,2,3 → 2,1,0,1 → 2,3 → 2,1，
///     下半圈是上半圈的**镜像翻转**（`flipH = flipV = true`）。
///
/// ── 1 代原样（`com/megacrit/cardcrawl/vfx/combat/GrandFinalEffect.java`）────────────
///   · `duration = 2.0`、`timer = 0.1`；`timer < 0` 时 `timer += 0.1` 并**一次塞 2 片** PetalEffect；
///   · 1 代那张牌的 `use()` 里 `new GrandFinalEffect()` **排了两次**（`javap` 里两处 `new`）
///     ⇒ 每 0.1 秒 **4 片**、持续 2.0 秒 = **80 片**；
///   · 另外它还排了一个 `SpotlightEffect`（3 秒的半透明暗场，让加色花瓣更亮）——
///     那一层**没有搬**：2 代这一侧的画面构图不同，压暗整屏会挡住战斗信息（用户要的是花瓣的观感）。
///
/// ⇒ 总时长 = 2.0（生成）+ 4.0（寿命）= **6.0 秒**（旧版是自己写的 110 片、1.5~3.6 秒就完事）。
/// 纯本地表现：不参与任何确定性 / 联机逻辑；随机种子只用来「同一场长得一样」。
/// </summary>
internal sealed partial class SlyPetalLayer : Node2D
{
    // ── 1 代的数字（全部来自 javap 反编译，别改着玩）────────────────────────────
    /// <summary>每 0.1 秒生成一拍。</summary>
    internal const float SpawnEverySec = 0.1f;
    /// <summary>一拍几片：1 代 `GrandFinalEffect` 每拍 2 片，那张牌一次排了 2 个 ⇒ 4 片。</summary>
    internal const int PetalsPerTick = 4;
    /// <summary>生成 20 拍 = 2.0 秒（`GrandFinalEffect.duration`）。</summary>
    internal const int SpawnTicks = 20;
    /// <summary>单片寿命 4.0 秒（`PetalEffect.duration`），最后 1 秒淡出。</summary>
    internal const float PetalLifeSec = 4.0f;

    /// <summary>整组特效一共多久（生成 2.0 s + 单片最长 4.0 s）。</summary>
    internal const float TotalSec = SpawnTicks * SpawnEverySec + PetalLifeSec;

    /// <summary>1 代 `render()` 的 12 帧表：帧 → （第几张 petal、是否镜像）。</summary>
    private static readonly (int Tex, bool Flip)[] Frames =
    {
        (0, false), (1, false), (2, false), (3, false),
        (2, true),  (1, true),  (0, true),  (1, true),
        (2, true),  (3, true),  (2, false), (1, false),
    };

    private sealed class Petal
    {
        public Sprite2D Sprite = null!;
        public float Vx;
        public float Vy;
        public float SizeK;        // 1 代的 scale（已含 k）
        public float AnimTimer;
        public float Life;
        public int Frame;
    }

    private readonly List<Petal> _live = new();
    private Texture2D?[] _tex = Array.Empty<Texture2D?>();
    // ⚠ Godot 的 CanvasItemMaterial **不会**从父节点继承到子节点 ⇒ 每片 sprite 都得自己挂
    private CanvasItemMaterial? _additive;
    private Vector2 _size = new(1920f, 1080f);
    private float _k = 1f;
    private Random _rng = new(1);
    private float _spawnTimer;
    private float _age;
    private int _ticks;
    private bool _begun;

    /// <summary>
    /// 起播。`seed` 固定（按她的 CombatId）⇒ 同一场里的花瓣长得一样。
    /// `additive` 是 1 代的加色混合（`GL_SRC_ALPHA, GL_ONE`）。
    /// </summary>
    internal void Begin(Vector2 viewportSize, int seed, Texture2D?[]? textures, CanvasItemMaterial? additive)
    {
        if (textures == null || textures.Length == 0) { QueueFree(); return; }
        _tex = textures;
        _size = viewportSize.X > 100f && viewportSize.Y > 100f ? viewportSize : new Vector2(1920f, 1080f);
        _k = _size.X / 1920f;                        // 1 代：Settings.scale = 屏宽 / 1920
        _rng = new Random(seed);
        _spawnTimer = SpawnEverySec;                 // 1 代 timer 初值 = 0.1 ⇒ 第一帧就出第一拍
        _age = 0f;
        _ticks = 0;
        _begun = true;
        _additive = additive;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        try
        {
            if (!_begun) return;
            float dt = (float)delta;
            if (dt <= 0f) return;
            if (dt > 0.1f) dt = 0.1f;                // 掉帧时别一步跳过整个节拍（1 代没有，纯稳妥）
            _age += dt;

            // ── 生成节拍（1 代 GrandFinalEffect.update）──
            if (_ticks < SpawnTicks)
            {
                _spawnTimer += dt;
                while (_spawnTimer >= SpawnEverySec && _ticks < SpawnTicks)
                {
                    _spawnTimer -= SpawnEverySec;
                    _ticks++;
                    for (int i = 0; i < PetalsPerTick; i++) SpawnOne();
                }
            }

            // ── 每片（1 代 PetalEffect.update）──
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var p = _live[i];
                p.Life -= dt;
                // y -= vY * dt（往上）、x += vX * dt（横漂）—— 匀速直线，没有缓动
                p.Sprite.Position += new Vector2(p.Vx, -p.Vy) * dt;

                // 换帧：animTimer -= dt / scale；跨过去就 +0.05、frame++、>11 归 0
                p.AnimTimer -= dt / Math.Max(0.05f, p.SizeK);
                if (p.AnimTimer < 0f)
                {
                    p.AnimTimer += 0.05f;
                    p.Frame++;
                    if (p.Frame > 11) p.Frame = 0;
                    var f = Frames[p.Frame % Frames.Length];
                    p.Sprite.Texture = _tex[Mathf.Clamp(f.Tex, 0, _tex.Length - 1)];
                    p.Sprite.FlipH = f.Flip;
                    p.Sprite.FlipV = f.Flip;
                }

                if (p.Life <= 0f)
                {
                    try { p.Sprite.QueueFree(); } catch { /* 已经没了 */ }
                    _live.RemoveAt(i);
                }
                else if (p.Life < 1f)
                {
                    // 最后 1 秒：1 代直接拿 duration 当 alpha（4.0 → 1.0 之间不透明）
                    var c = p.Sprite.Modulate;
                    c.A = p.Life;
                    p.Sprite.Modulate = c;
                }
            }

            // 全部出完、最后一片也淡完了 ⇒ 自己收摊
            if (_ticks >= SpawnTicks && _live.Count == 0) QueueFree();
        }
        catch
        {
            try { QueueFree(); } catch { /* 纯表现，出错就整组撤掉 */ }
        }
    }

    /// <summary>生成一片（1 代 `PetalEffect()` 构造函数逐行）。</summary>
    private void SpawnOne()
    {
        if (_tex.Length == 0) return;

        float scale = 1.0f + Rand() * 1.5f;          // random(1.0, 2.5)
        float scaleY = 1.0f + Rand() * 0.2f;         // random(1.0, 1.2)
        float x = (100f + Rand() * 1720f) * _k;      // random(100, 1820) * k
        float y = _size.Y + (20f + Rand() * 280f) * _k;   // 屏高 + random(20, 300) * k
        float vY = (200f + Rand() * 100f) * scale * _k;   // random(200, 300) * scale * k（朝上）
        float vX = (Rand() * 200f - 100f) * scale * _k;   // random(-100, 100) * scale * k

        float rotDeg = Rand() * 20f - 10f;           // random(-10, 10)
        if (Rand() < 0.5f) rotDeg += 180f;           // MathUtils.randomBoolean() ⇒ +180

        var color = new Color(1f, 0.7f + Rand() * 0.2f, 0.7f + Rand() * 0.2f, 1f);   // (1, 0.7~0.9, 0.7~0.9, 1)
        int frame = _rng.Next(8);                    // random(8)
        float sizeK = scale * _k;                    // 1 代最后一行：scale *= Settings.scale
        var f = Frames[frame % Frames.Length];

        var sp = new Sprite2D
        {
            Texture = _tex[Mathf.Clamp(f.Tex, 0, _tex.Length - 1)],
            Position = new Vector2(x, y),
            Scale = new Vector2(sizeK, sizeK * scaleY),
            Rotation = rotDeg * Mathf.Pi / 180f,
            Modulate = color,
            FlipH = f.Flip,
            FlipV = f.Flip,
            ZIndex = 200,
            // 1 代的加色混合（GL_SRC_ALPHA, GL_ONE）：每个 sprite 都要自己挂 Material
            Material = _additive,
        };
        AddChild(sp);

        _live.Add(new Petal
        {
            Sprite = sp,
            Vx = vX,
            Vy = vY,
            SizeK = sizeK,
            AnimTimer = 0.05f,
            Life = PetalLifeSec,
            Frame = frame,
        });
    }

    private float Rand() => (float)_rng.NextDouble();
}
