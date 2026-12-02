using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Powers;

/// <summary>
/// **「无瑕」** —— 玩家侧召唤物（奥斯提、瓦皮……）身上的免疫标记
/// （用户 2026-12-05：「boss战时（敌方是玩家角色boss），我方奥斯提和瓦皮等拥有为你而死和瓦皮的忠诚的
/// 玩家的召唤物获得buff，效果描述是：{召唤物名字}不会受到负面效果影响。」）。
///
/// 它本身**不做任何事**：真正的免疫在 <see cref="Patches.PetsDebuffBlockApplyPatch"/> 里
/// （拦 `PowerCmd.Apply`）与 <see cref="Patches.PetsDebuffStripPatch"/> 里（清残留）。
/// 这一层 power 只是把「这只召唤物不吃负面效果」这件事**显示出来**，
/// 所以：
///   · `StackType.Single`：只有一个图标、不显示数字；
///   · 描述里的 <c>{Pet}</c> = 这只 summon 自己的名字（`Owner.Name`）；
///   · 图标借原版「人工制品」（同样表示「挡掉负面效果」），见
///     <see cref="Patches.BossSpecialPowerIconPatch"/>。
///
/// 发放在「本场战斗里有玩家角色 Boss」的战斗开始（<see cref="Core.BossHookBridge.FireCombatStart"/>）
/// 以及每个玩家回合开始（补发中途召唤出来的）—— 判据集中在 <see cref="Patches.PetsDebuffGuard"/>。
/// </summary>
public sealed class PetDebuffImmunityPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>不随人数放大（它只是个标记，不是数值）。</summary>
    public override bool ShouldScaleInMultiplayer => false;

    /// <summary>
    /// 描述里的 <c>{Pet}</c> = **这只召唤物自己的名字**。
    ///
    /// ⚠ 规范模型（`ModelDb` 里那一个）上读 `Owner` 会抛 <c>CanonicalModelException</c>
    /// （v0.2.1052 那次卡死的根因就是同类调用），所以整段包在 try/catch 里，
    /// 取不到就退回本地化里的兜底称呼（`PET_DEBUFF_IMMUNITY_POWER.pet_default`）。
    /// </summary>
    public override LocString Description
    {
        get
        {
            var description = base.Description;
            try { description.Add("Pet", PetName()); }
            catch { /* 填不进去就用原文（不会影响战斗） */ }
            return description;
        }
    }

    /// <summary>这只召唤物的显示名；拿不到就用本地化的兜底称呼。</summary>
    private string PetName()
    {
        try
        {
            string? name = Owner?.Name;
            if (!string.IsNullOrEmpty(name)) return name!;
        }
        catch { /* 规范模型上没有 Owner */ }

        try
        {
            var fallback = new LocString("powers", "PET_DEBUFF_IMMUNITY_POWER.pet_default");
            if (fallback.Exists())
            {
                string text = fallback.GetFormattedText();
                if (!string.IsNullOrEmpty(text)) return text;
            }
        }
        catch { /* 忽略 */ }
        return string.Empty;
    }
}
