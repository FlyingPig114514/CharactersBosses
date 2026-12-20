using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace CharacterBosses.Core;

/// <summary>
/// ★★ v0.2.1483（用户 2026-12-19）：新意图「**这个敌人将会给你 X 张牌**」（策略 / 塞牌那一类）。
///
/// 用户原话：
/// > 这个新意图是策略的一种，描述为：这个敌人将会给你 x 张牌。
/// > 意图图标把塞状态牌的策略的那个图标（是一个黑色的周围染上了紫色流动的火焰的卡牌）
/// > 周围的紫色火焰去掉，把卡牌变成白色，保留左下角的数字（代表着会塞几张牌）
///
/// 图标是**离线拼好随 PCK 发布**的（`.tmp\intentart\intent_give_cards.png`，
/// 由原版 `res://images/packed/intents/intent_status_card.png` 去掉四周紫焰、把卡面涂白，
/// 再缩到 72×72 放进 `res://CharacterBosses/images/intents/give_cards.png`）。
/// 和「无来源攻势」同一套机制：图标本体来自 `IntentAnimData` 的动画帧，
/// 所以这里往 `IntentAnimData._data` 里注册一个 `give_cards` 动画。
/// </summary>
internal static class GiveCardsIcon
{
    /// <summary>白卡图标（72×72，紫焰已去掉）。</summary>
    internal const string Path = "res://CharacterBosses/images/intents/give_cards.png";
    private const string Anim = "give_cards";
    private static bool _tried;
    private static bool _ok;
    private static Texture2D? _tex;

    internal static Texture2D? Tex()
    {
        // ★★ v0.2.1505（用户 2026-12-20：「用快速 SL 的**重启房间**之后再进战斗，手牌栏的无来源/给牌图标坏掉」）：
        //   `NIntent failed, falling back to label: Cannot access a disposed object.` —— 重启房间会**释放**
        //   上一场战斗的贴图资源，而我们这里静态缓存着那张 `Texture2D` ⇒ 缓存里是**已释放的对象**。
        //   ⇒ 每次用之前先验一下还活着没，不活着就重新 Load。
        if (_tex != null && GodotObject.IsInstanceValid(_tex)) return _tex;
        try { _tex = ResourceLoader.Load<Texture2D>(Path); } catch { _tex = null; }
        return _tex;
    }

    internal static string AnimName()
    {
        Ensure();
        return _ok ? Anim : "status_card";
    }

    private static void Ensure()
    {
        if (_tried) return;
        _tried = true;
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
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic);
            if (framesField == null) return;
            var entry = System.Activator.CreateInstance(entryType);
            if (entry == null) return;
            framesField.SetValue(entry, new[] { Path });
            dict[Anim] = entry;
            _ok = true;
            Logger.Log($"[CharBoss] 「给牌」意图：往 IntentAnimData 注册了动画 {Anim} ⇒ 白卡图标（无紫焰）");
        }
        catch (System.Exception e)
        {
            _ok = false;
            Logger.Log("[CharBoss] 「给牌」意图：注册动画失败（退回原版塞状态牌图标）: " + e.Message);
        }
    }
}

/// <summary>
/// 「**这个敌人将会给你 X 张牌**」—— 属于「策略 / 塞牌」那一类（继承原版 `StatusIntent`，
/// 所以 `IntentType` 仍是 `StatusCard`、左下角照样显示张数），
/// 只把**图标**换成白卡版、**描述**换成这一句。
/// </summary>
internal sealed class GiveCardsIntent : StatusIntent
{
    private readonly int _count;

    internal GiveCardsIntent(int count) : base(count)
    {
        _count = count;
    }

    public int Cards => _count;

    public override Texture2D? GetTexture(IEnumerable<Creature> targets, Creature owner)
    {
        var t = GiveCardsIcon.Tex();
        if (t != null) return t;
        try { return base.GetTexture(targets, owner); } catch { return null; }
    }

    public override string GetAnimation(IEnumerable<Creature> targets, Creature owner)
    {
        string a = GiveCardsIcon.AnimName();
        if (a != "status_card") return a;
        try { return base.GetAnimation(targets, owner); } catch { return "status_card"; }
    }

    protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
    {
        var loc = new LocString("intents", "GIVE_CARDS.description");
        try { loc.Add("Cards", _count); } catch { /* 忽略 */ }
        return loc;
    }

    public override string ToString() => $"GiveCardsIntent({_count})";
}
