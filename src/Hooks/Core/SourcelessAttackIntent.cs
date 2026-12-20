using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// 新意图「**无来源攻势**」的图标（v0.2.1417 重做）。
///
/// 用户 2026-12-19 的原话：
/// > 新的无来源伤害意图属于攻势的一种（名字显示为攻势），描述不同，
/// > 图标是在原版的攻势意图基础上在左下角加上原版 buff 为你而死的图标并画一道斜的红杠
/// > （表示该伤害不能被这些随从承担），图标仍根据伤害的大小变化（意味着你要拼出来多个图标）。
///
/// 做法（**全部原版素材，离线拼好随 PCK 发布**，运行时只 `ResourceLoader.Load`，不做任何像素合成）：
///   · 底图 = 原版 `res://images/packed/intents/attack/intent_attack_{1..5}.png`（144×144，就是 `AttackIntent.GetTexture` 那一套）；
///   · 左下角 = 原版能力图标「为你而死」（`power_atlas.png` 里 `die_for_you_power` 那一格 60×64，缩到 62%）；
///   · 斜杠 = 叠在徽章上的一条红杠（深色描边 + 红色芯，端点圆头）。
/// 五档的分档阈值完全照抄原版 `AttackIntent.GetTexture`：
///   `<5 → 1`、`<10 → 2`、`<20 → 3`、`>=40 → 5`、其余（20~39）`→ 4`。
/// 生成脚本：`.tmp\make-sourceless-icons.ps1`；注册进 PCK：`tools\art\register-intent-icon.ps1`。
/// </summary>
internal static class SourcelessAttackIcon
{
    private const string PathPrefix = "res://CharacterBosses/images/intents/sourceless_attack_";

    private static readonly Texture2D?[] _cache = new Texture2D?[6];   // 下标 1..5

    /// <summary>原版 `AttackIntent.GetTexture` 的伤害分档。</summary>
    internal static int TierOf(int totalDamage)
    {
        if (totalDamage < 5) return 1;
        if (totalDamage < 10) return 2;
        if (totalDamage < 20) return 3;
        if (totalDamage >= 40) return 5;
        return 4;
    }

    /// <summary>那一档的图标；加载失败返回 null（调用方退回原版攻势图标）。</summary>
    /// <remarks>
    /// ★★ v0.2.1505：缓存里的贴图**要先验活**。快速 SL（「重启房间」）会释放上一场战斗的贴图资源，
    /// 静态缓存里那份就成了「已释放对象」⇒ `NIntent.UpdateVisuals` 抛 `ObjectDisposedException`
    /// （日志 `NIntent failed, falling back to label: Cannot access a disposed object.`），
    /// 于是意图徽章退化成文字、无来源那串 6 叠在一起。
    /// </remarks>
    internal static Texture2D? For(int totalDamage)
    {
        int tier = TierOf(totalDamage);
        var hit = _cache[tier];
        if (hit != null && GodotObject.IsInstanceValid(hit)) return hit;
        try
        {
            var tex = ResourceLoader.Load<Texture2D>(PathPrefix + tier + ".png");
            if (tex != null) _cache[tier] = tex;
            return tex;
        }
        catch { return null; }
    }

    /// <summary>那一档图标的 res:// 路径（给 Intent Graph 的 `Icon.ImageResourcePath` 用）。</summary>
    internal static string PathFor(int totalDamage) => PathPrefix + TierOf(totalDamage) + ".png";

    /// <summary>
    /// ★ v0.2.1489（用户 2026-12-20：「**无来源伤害的图标**」）：按**档位**取图标
    /// —— Intent Graph 那边只拿到我们塞的标记路径（`…sourceless_attack_3.png`），从这里换成真纹理。
    /// </summary>
    internal static Texture2D? ByTier(int tier)
    {
        tier = Math.Clamp(tier, 1, 5);
        var hit = _cache[tier];
        if (hit != null && GodotObject.IsInstanceValid(hit)) return hit;   // ★ v0.2.1505 验活
        try
        {
            var tex = ResourceLoader.Load<Texture2D>(PathPrefix + tier + ".png");
            if (tex != null) _cache[tier] = tex;
            return tex;
        }
        catch { return null; }
    }

    /// <summary>给 Intent Graph 认的标记前缀（我们自己的图，见 `IntentGraphCompat.DrawNormalIconPrefix`）。</summary>
    internal const string MarkerPrefix = PathPrefix;

    /// <summary>原版攻势图标（拿不到自己的图标时兜底）。</summary>
    internal static Texture2D? VanillaAttack(int totalDamage)
        => new SingleAttackIntent(totalDamage).GetTexture(System.Array.Empty<Creature>(), null!);

    // ── 真正决定「玩家看到的图标」的那条路 ──────────────────────────────────
    // ⚠ 反编译 `NIntent.UpdateVisuals`：
    //     string animation = _intent.GetAnimation(_targets, _owner);
    //     for (int i = 0; i < animationFrameCount; i++)
    //         _animationFrames.Add(PreloadManager.Cache.GetTexture2D(IntentAnimData.GetAnimationFrame(animation, i)));
    //     _intentParticle.Texture = _intent.GetTexture(_targets, _owner);   // ← GetTexture 只喂给「粒子」！
    //     …
    //     _intentSprite.Texture = _animationFrames[num];                    // ← 图标本体来自动画帧
    // 所以只覆盖 `GetTexture` 根本改不了图标（v0.2.1417 第一版就踩了这个坑，截图里还是原来的红剑）。
    // 动画帧来自 `IntentAnimData._data`（私有静态 `Dictionary<string, InternalData>`，
    // `InternalData.frames` 是图集路径数组）。这里**往那张表里注册**我们自己的 5 个动画
    // `sourceless_attack_1..5`，帧 = 我们离线拼好的那张图。
    private const string AnimPrefix = "sourceless_attack_";
    private static bool _animRegistered;
    private static bool _animOk;

    /// <summary>这一档该用的动画名；没注册成功就退回原版 `attack_N`。</summary>
    internal static string AnimName(int totalDamage)
    {
        EnsureAnimations();
        int tier = TierOf(totalDamage);
        return _animOk ? (AnimPrefix + tier) : ("attack_" + tier);
    }

    private static void EnsureAnimations()
    {
        if (_animRegistered) return;
        _animRegistered = true;
        try
        {
            var t = typeof(MegaCrit.Sts2.Core.Entities.Intents.IntentAnimData);
            var f = t.GetField("_data",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (f?.GetValue(null) is not System.Collections.IDictionary dict) return;
            var entryType = t.GetNestedType("InternalData",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (entryType == null) return;
            var framesField = entryType.GetField("frames",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (framesField == null) return;

            int added = 0;
            for (int tier = 1; tier <= 5; tier++)
            {
                var entry = System.Activator.CreateInstance(entryType);
                if (entry == null) continue;
                framesField.SetValue(entry, new[] { PathPrefix + tier + ".png" });
                dict[AnimPrefix + tier] = entry;
                added++;
            }
            _animOk = added == 5;
            Logger.Log($"[CharBoss] 无来源攻势意图：往 IntentAnimData 注册了 {added} 个动画（{AnimPrefix}1..5 ⇒ 原版攻势图标 + 为你而死徽章 + 红斜杠）");
        }
        catch (System.Exception e)
        {
            _animOk = false;
            Logger.Log("[CharBoss] 无来源攻势意图：注册动画失败（退回原版攻势图标）: " + e.GetType().Name + ": " + e.Message);
        }
    }
}

/// <summary>
/// 「**无来源攻势**」（单段）—— 属于「攻势」的一种，但描述说明「这是无来源伤害、不能由其它单位代替承担」。
///
/// ⚠ 刻意**只覆盖 `GetTexture` 和 `GetIntentDescription` 两个口子**，其余全部交给原版那条链路
///   （`RawAttackIntent` = 原版 `SingleAttackIntent` + 原样数字）：
///   · `IntentPrefix` 不动（仍是 `ATTACK`）⇒ 名字仍显示「**攻势**」（用户要求）、
///     `GetAnimation` 仍是原版 `attack_1..5`（图标上下浮动的动画不断）；
///   · `IntentLabelFormat` / `Repeats` / `GetTotalDamage` / `GetIntentLabel` 一律不动
///     ⇒ 数字贴在哪、用什么字体、多段怎么显示，和以前**一模一样**。
///
/// 这正是 v0.2.1410 那次翻车的地方：那版直接继承 `AttackIntent` 并自己拼字，结果整排意图错位。
/// 这次改成继承我们自己的 <see cref="RawAttackIntent"/>（= 原版 `SingleAttackIntent`）。
/// </summary>
internal sealed class SourcelessAttackIntent : RawAttackIntent, IAllTargetsIntent
{
    /// <summary>这条攻势是不是**打所有人**（描述里要不要出现「所有人」）。见 <see cref="BossIntentAoE"/>。</summary>
    public bool? HitsAllTargets { get; set; }

    public SourcelessAttackIntent(int damage, bool? aoe = null, bool hideNumber = false)
        : base(damage, hideNumber)
    {
        HitsAllTargets = aoe;
    }

    /// <summary>图标：原版攻势图标（按伤害分档）+ 左下角「为你而死」徽章 + 红斜杠。</summary>
    public override Texture2D? GetTexture(IEnumerable<Creature> targets, Creature owner)
    {
        int total;
        try { total = GetTotalDamage(targets, owner); } catch { total = 0; }
        return SourcelessAttackIcon.For(total) ?? base.GetTexture(targets, owner);
    }

    /// <summary>图标本体（`NIntent` 显示的就是这条动画的第 0 帧）—— 见 <see cref="SourcelessAttackIcon"/> 里的说明。</summary>
    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        int total;
        try { total = GetTotalDamage(targets, owner); } catch { total = 0; }
        return SourcelessAttackIcon.AnimName(total);
    }

    /// <summary>描述：用我们自己的 `intents.SOURCELESS_ATTACK.description`（标题仍是原版的「攻势」）。</summary>
    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
        => SourcelessAttackLoc.Build(targets, owner, this);

    public override string ToString() => $"SourcelessAttackIntent({GetTotalDamage(System.Array.Empty<Creature>(), null!)})";
}

/// <summary>「无来源攻势」（多段，`x×y`）。和单段那个完全对称，只是基类换成 <see cref="RawMultiAttackIntent"/>。</summary>
internal sealed class SourcelessMultiAttackIntent : RawMultiAttackIntent, IAllTargetsIntent
{
    private readonly int _perHit;

    public bool? HitsAllTargets { get; set; }

    public SourcelessMultiAttackIntent(int perHit, int times, bool? aoe = null)
        : base(perHit, times)
    {
        _perHit = System.Math.Max(0, perHit);
        HitsAllTargets = aoe;
    }

    public override Texture2D? GetTexture(IEnumerable<Creature> targets, Creature owner)
    {
        int total;
        try { total = GetTotalDamage(targets, owner); } catch { total = 0; }
        return SourcelessAttackIcon.For(total) ?? base.GetTexture(targets, owner);
    }

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        int total;
        try { total = GetTotalDamage(targets, owner); } catch { total = 0; }
        return SourcelessAttackIcon.AnimName(total);
    }

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
        => SourcelessAttackLoc.Build(targets, owner, this);

    public override string ToString() => $"SourcelessMultiAttackIntent({_perHit}×{Repeats})";
}

/// <summary>把两条「无来源攻势」的描述拼出来（`Damage` / `Repeat` / `IsAoE` 三个占位符）。</summary>
internal static class SourcelessAttackLoc
{
    internal static LocString Build(IEnumerable<Creature> targets, Creature owner, AbstractIntent intent)
    {
        var loc = new LocString("intents", "SOURCELESS_ATTACK.description");
        int damage = 0, repeats = 1;
        bool aoe = false;
        try
        {
            switch (intent)
            {
                case RawAttackIntent one:
                    damage = one.GetTotalDamage(targets, owner);
                    repeats = 1;
                    break;
                case RawMultiAttackIntent many:
                    repeats = System.Math.Max(1, many.Repeats);
                    damage = many.GetTotalDamage(targets, owner) / repeats;
                    break;
            }
        }
        catch { /* 拿不到就按 0 / 1 显示 */ }
        try
        {
            aoe = intent switch
            {
                SourcelessAttackIntent a => a.HitsAllTargets ?? false,
                SourcelessMultiAttackIntent b => b.HitsAllTargets ?? false,
                _ => false,
            };
        }
        catch { aoe = false; }

        try { loc.Add("Damage", damage); } catch { /* 忽略 */ }
        try { loc.Add("Repeat", repeats); } catch { /* 忽略 */ }
        try { loc.Add("IsAoE", aoe); } catch { /* 忽略 */ }
        return loc;
    }
}

/// <summary>
/// 造「无来源攻势」的统一出口：段数 ≤ 1 退回单段（和 <see cref="AttackIntent.Multi"/> 同一套口径），
/// 免得某处漏写三元表达式又多出一个「×1」。
/// </summary>
internal static class SourcelessAttack
{
    internal static AbstractIntent Make(int perHit, int times, bool? aoe = null)
    {
        int p = System.Math.Max(0, perHit);
        int t = System.Math.Max(1, times);
        return t > 1 ? new SourcelessMultiAttackIntent(p, t, aoe) : new SourcelessAttackIntent(p, aoe);
    }
}
