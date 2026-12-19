using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// **新意图「无来源伤害（攻势型）」**（用户 2026-12-18）——
/// 规格与方案见 `docs\plans\sourceless-attack-intent.md`。
///
/// 用户原话：
/// &gt; 新增一个意图，属于攻势的一种，不过包含除闪电和暗黑充能球外的所有无来源伤害
/// &gt; （包含群蛇形态、炸弹等能力的伤害，施加灾厄的层数），图标为在攻势左下角加一个为你而死的图标
/// &gt; 但是画上一个红色的斜杠（代表不能被奥斯提等随从承担）（图标与攻势一样随伤害变化）
/// &gt; 描述为：这个敌人将要攻击（所有人）造成x点伤害（y次）的无来源伤害，该伤害不能由其它单位代替承担。
/// &gt; 该意图不会被眼部攻击等卡牌判定为攻击，不受力量虚弱易伤等影响（与原来的无来源伤害一样）
///
/// 口径：
/// <list type="bullet">
///   <item><b>算「攻势」</b>（`IntentType.Attack`，用户确认：「它本来就应该被算做即将受到的伤害」）——
///         薄荷尖塔 / 随机数预测 / AI 顾问会把它计入「即将受到的伤害」，这是要的；</item>
///   <item><b>但不算「会打攻击牌」</b>：`Patches/BossIntendsToAttackPatch` 已经把 `IntendsToAttack`
///         改成按「会不会打出攻击牌」回答 ⇒ 眼部攻击（`GoForTheEyes`）之类不会把它当攻击；</item>
///   <item><b>数字原样</b>：`GetTotalDamage` / `GetIntentLabel` 不吃力量 / 虚弱 / 易伤（和原来的无来源伤害一致，
///         沿用 `RawAttackIntent` 那套写法）；</item>
///   <item><b>描述里的「所有人」</b>按 **单体 / 群体** 决定（<c>{IsAoE:所有人|}</c>，不是多人）；</item>
///   <item><b>图标</b> = 原版攻势图标（按伤害分档，直接问基类要）+ 左下角一枚「为你而死」小图标 + 一道红色斜杠。</item>
/// </list>
/// </summary>
internal sealed class SourcelessAttackIntent : MegaCrit.Sts2.Core.MonsterMoves.Intents.AttackIntent, IAllTargetsIntent
{
    private readonly int _damage;
    private readonly int _times;
    private readonly bool _aoe;

    /// <summary>「打所有人」标记（见 <see cref="BossIntentAoE"/>）：构造时就定死，不接受后来覆盖。</summary>
    public bool? HitsAllTargets { get; set; }

    public SourcelessAttackIntent(int damage, int times = 1, bool aoe = false)
    {
        _damage = Math.Max(0, damage);
        _times = Math.Max(1, times);
        _aoe = aoe;
        HitsAllTargets = aoe;
        // 原版 GetSingleDamage 会去 Invoke 这个委托；我们不问它（要原样数字），但别留空。
        DamageCalc = () => (decimal)_damage;
    }

    /// <summary>文案键：`intents` 表里的 `INTENT_SOURCELESS_ATTACK.title` / `.description`。</summary>
    protected override string IntentPrefix => "INTENT_SOURCELESS_ATTACK";

    protected override string SpritePath => "atlases/intent_atlas.sprites/intent_attack.tres";

    /// <summary>牌面数字模板：原版的单段 / 多段伤害模板（`x` 或 `x×y`）。</summary>
    protected override LocString? IntentLabelFormat
        => new LocString("intents", _times > 1 ? "FORMAT_DAMAGE_MULTI" : "FORMAT_DAMAGE_SINGLE");

    public override int Repeats => _times;

    public override int GetTotalDamage(IEnumerable<Creature> targets, Creature owner)
        => _damage * _times;

    /// <summary>牌面数字：单段 `x`／多段 `x` + 次数（和原版攻势一个写法，不吃任何加成）。</summary>
    public override LocString GetIntentLabel(IEnumerable<Creature> targets, Creature owner)
    {
        var fmt = IntentLabelFormat!;
        fmt.Add("Damage", (decimal)_damage);
        if (_times > 1) fmt.Add("Repeat", (decimal)_times);
        return fmt;
    }

    /// <summary>
    /// 描述：「这个敌人将要攻击（所有人）造成 x 点伤害（y 次）的无来源伤害，该伤害不能由其它单位代替承担。」
    /// 用我们自己的键，`{IsAoE}` 由「这条是单体还是群体」决定（不是多人）。
    /// </summary>
    protected override LocString? GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        var ls = new LocString("intents", IntentPrefix + ".description");
        try
        {
            ls.Add("Damage", (decimal)_damage);
            ls.Add("Repeat", (decimal)_times);
            ls.Add("IsAoE", _aoe);
        }
        catch { /* 占位符填不上就按原样显示 */ }
        return ls;
    }

    // ── 图标：攻势图标 + 左下角「为你而死」+ 红斜杠 ─────────────────────────
    private static readonly ConditionalWeakTable<Texture2D, Texture2D> Composite = new();
    private static int _texLogs;
    private static bool _iconProbed;
    private static Texture2D? _dieForYou;

    public override Texture2D GetTexture(IEnumerable<Creature> targets, Creature owner)
    {
        Texture2D? baseTex = null;
        try { baseTex = base.GetTexture(targets, owner); }
        catch { baseTex = null; }
        if (baseTex == null) return null!;
        try
        {
            if (Composite.TryGetValue(baseTex, out var cached) && cached != null) return cached;
            var made = Compose(baseTex);
            if (made != null) Composite.Add(baseTex, made);
            return made ?? baseTex;
        }
        catch (Exception e)
        {
            if (_texLogs++ < 4) Logger.Log("[CharBoss] 无来源意图图标合成失败（用原攻势图标）: " + e.Message);
            return baseTex;
        }
    }

    private static Texture2D? Compose(Texture2D baseTex)
    {
        Image? img = null;
        try { img = baseTex.GetImage(); } catch { img = null; }
        if (img == null) return null;
        try
        {
            if (img.IsCompressed()) img.Decompress();
            img.Convert(Image.Format.Rgba8);
            int w = img.GetWidth(), h = img.GetHeight();
            if (w <= 0 || h <= 0) return null;

            // 左下角那枚「为你而死」：缩到 ~46% 贴上去
            var dfy = DieForYouIcon();
            int sw = 0, sh = 0, ox = 0, oy = 0;
            if (dfy != null)
            {
                var src = dfy.GetImage();
                if (src != null)
                {
                    if (src.IsCompressed()) src.Decompress();
                    src.Convert(Image.Format.Rgba8);
                    sw = Math.Max(1, (int)(w * 0.46f));
                    sh = Math.Max(1, (int)(h * 0.46f));
                    src.Resize(sw, sh, Image.Interpolation.Bilinear);
                    ox = 0;
                    oy = h - sh;
                    img.BlendRect(src, new Rect2I(0, 0, sw, sh), new Vector2I(ox, oy));
                    sw = src.GetWidth(); sh = src.GetHeight();
                }
            }
            else
            {
                sw = Math.Max(1, (int)(w * 0.46f));
                sh = Math.Max(1, (int)(h * 0.46f));
                ox = 0; oy = h - sh;
            }

            // 红斜杠：从左下到右上划一道（盖在那枚小图标上）
            var red = new Color(0.92f, 0.15f, 0.15f, 1f);
            int thick = Math.Max(2, Math.Min(sw, sh) / 8);
            for (int i = 0; i <= Math.Max(sw, sh); i++)
            {
                float t = i / (float)Math.Max(1, Math.Max(sw, sh));
                int px = ox + (int)(t * (sw - 1));
                int py = oy + (sh - 1) - (int)(t * (sh - 1));
                for (int dx = -thick; dx <= thick; dx++)
                {
                    for (int dy = -thick; dy <= thick; dy++)
                    {
                        int x = px + dx, y = py + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        img.SetPixel(x, y, red);
                    }
                }
            }
            return ImageTexture.CreateFromImage(img);
        }
        catch { return null; }
    }

    /// <summary>「为你而死」（`DieForYouPower`）的图标。</summary>
    private static Texture2D? DieForYouIcon()
    {
        if (_iconProbed) return _dieForYou;
        _iconProbed = true;
        try
        {
            var p = ModelDb.Power<DieForYouPower>();
            if (p == null) return _dieForYou = null;
            _dieForYou = p.Icon;
        }
        catch { _dieForYou = null; }
        return _dieForYou;
    }

    public override string ToString()
        => $"SourcelessAttackIntent({_damage}{( _times > 1 ? "×" + _times : "" )}{(_aoe ? "，全体" : "")})";
}
