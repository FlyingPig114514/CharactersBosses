using System;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Powers;

/// <summary>
/// **「护卫」** —— 玩家侧宠物（**只给瓦皮和奥斯提**）身上的一层标记 buff。
///
/// 用户 2026-12-20（逐字）：「新增 buff『护卫』：『敌方的闪电充能球和暗黑充能球会优先攻击{宠物名字}。』
/// 只给我方的奥斯提和瓦皮（玩家同时有两者时先索敌瓦皮）；作用类似『无瑕』，但只有我方的有；
/// 图标从原版 buff 里挑一个合适的。」
///
/// 它和「无瑕」（<see cref="PetDebuffImmunityPower"/>）一样**本身不做任何事**，
/// 只是把「敌方充能球会优先打它」这件事**显示出来**：
///   · 真正的行为在 `Patches/OrbPrefersDieForYouPetPatch`（故障机器人 Boss 的闪电 / 暗黑充能球
///     改打带这层 buff 的宠物）；
///   · 发放判据集中在 `Patches/PetOrbGuard`（只发**玩家侧**的瓦皮 / 奥斯提，敌方那侧不发）；
///   · `StackType.Single` ⇒ 只有一个图标、不显示数字；
///   · 描述里的 <c>{Pet}</c> = 这只宠物自己的名字（`Owner.Name`），拿不到就退回本地化兜底；
///   · 图标借原版「引雷针」（`LightningRodPower`），见 <see cref="Patches.BossSpecialPowerIconPatch"/>。
/// </summary>
public sealed class PetOrbGuardPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    /// <summary>不随人数放大（它只是个标记，不是数值）。</summary>
    public override bool ShouldScaleInMultiplayer => false;

    /// <summary>
    /// 描述里的 <c>{Pet}</c> = **这只宠物自己的名字**。
    ///
    /// ⚠ 规范模型（`ModelDb` 里那一个）上读 `Owner` 会抛 <c>CanonicalModelException</c>，
    /// 所以整段包在 try/catch 里，取不到就退回本地化里的兜底称呼
    /// （`PET_ORB_GUARD_POWER.pet_default`）。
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

    /// <summary>这只宠物的显示名；拿不到就用本地化的兜底称呼。</summary>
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
            var fallback = new LocString("powers", "PET_ORB_GUARD_POWER.pet_default");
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
