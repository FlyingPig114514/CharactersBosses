using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Powers;

/// <summary>
/// 蕾忍（刀忍 / 手忍 / 姆忍 / 嘉豪）的**蕾克拉**展示 buff（native port 用；厨忍用的是自己那颗
/// <see cref="ChefKelaPower"/>）。层数 = 影子玩家当前真实蕾克拉，由 `NinjaKela.Mirror` 每帧对齐。
/// </summary>
public sealed class KelaPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>
/// 刀忍（第一幕）的专属特殊效果「**我们谁也别还手**」（用户/作者设计）：
/// 在你的回合结束时，若你本回合**没有打出过攻击牌** ⇒ 你获得 1 层无实体、蕾忍获得 2 层无实体；冷却 3 回合。
///
/// 这颗 Power 本身就是那行说明 + 冷却数字的载体（层数 = 剩余冷却回合数，见
/// `Core/LexBladeNinjaMechanics.SetCooldown`）；真正的结算在 `LexBladeNinjaMechanics.Judge`。
/// </summary>
public sealed class NoRetaliationPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>
/// 嘉豪（第三幕）的专属特殊效果「**I SEE YOU**」：每当她生成牌（印牌 / 塞牌 / 佛和神呐给的菜），
/// 就把同一张的复制品塞进所有玩家的抽牌堆顶。
/// 这颗 Power 只是那行说明的载体（真正的复制逻辑见 `Core/LexJiahaoMechanics`）。
/// </summary>
public sealed class SeeYouPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

/// <summary>
/// 手忍（第二幕）的专属特殊效果「**得到所有手**」：层数 = 已打出的手系忍术张数，
/// <see cref="StolenCards"/> = 被拿走的牌（`NinjaHandStolen` 会把清单接在说明后面）。
/// </summary>
public sealed class AllHandsPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>被拿走的牌（给「悬停特殊效果看清单」用；实账在 `NinjaStates.Of(boss).Stolen`）。</summary>
    internal readonly System.Collections.Generic.List<CardModel> StolenCards = new();
}
