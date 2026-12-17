using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Powers;

/// <summary>
/// 厨忍的**蕾克拉**展示 buff：层数 = 影子玩家当前的蕾克拉。
///
/// 作者的原样（`CharBossesChef.ChefKelaPower`）—— 名字保持一模一样，
/// 因为 <see cref="Core.NinjaKela.Mirror"/> 就是按类型名 `ChefKelaPower` 找它、每帧把数字对齐真实值的。
/// </summary>
public sealed class ChefKelaPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

/// <summary>
/// 厨忍的专属机制说明 buff：**肯德基**（纯展示 + 机制说明，真正的结算在 `Core/ChefMechanics.cs`）。
/// 也是特殊效果栏那一颗（`BossDefinition.SpecialPowerByAct`）。
/// </summary>
public sealed class ChefKfcPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

/// <summary>
/// 这两颗 buff 的图标（本模组没有它们的 pck 资源）：
/// 蕾克拉借蕾忍模组自己的那张（`res://LexNinja2/images/secondary_resource/LexKela.png`），
/// 肯德基借原版「好奇」那颗灯泡。和作者的做法一致。
/// </summary>
[HarmonyPatch]
internal static class ChefPowerIconPatch
{
    private const string KelaIcon = "res://LexNinja2/images/secondary_resource/LexKela.png";

    [HarmonyPatch(typeof(PowerModel), "get_PackedIconPath")]
    [HarmonyPostfix]
    private static void PackedIconPostfix(PowerModel __instance, ref string __result)
    {
        var path = IconFor(__instance, big: false);
        if (!string.IsNullOrEmpty(path)) __result = path!;
    }

    [HarmonyPatch(typeof(PowerModel), "get_ResolvedBigIconPath")]
    [HarmonyPostfix]
    private static void BigIconPostfix(PowerModel __instance, ref string __result)
    {
        var path = IconFor(__instance, big: true);
        if (!string.IsNullOrEmpty(path)) __result = path!;
    }

    private static string? IconFor(PowerModel? power, bool big)
    {
        try
        {
            // 蕾克拉那几颗都借蕾忍模组自己的那张图
            if (power is ChefKelaPower || power is KelaPower) return KelaIcon;
            // 「肯德基」（厨忍）与「我们谁也别还手」（刀忍）都借原版「好奇」那颗灯泡（作者原样）
            // ★ v0.2.1386：姆忍的三颗 —— 哈姆的哈贝贝 / 哈姆杀所有 借「好奇」灯泡，辉星借原版辉星图标
            if (power is HamoodStarsPower)
            {
                var star = ModelDb.Power<StarNextTurnPower>();
                return star == null ? null : (big ? star.ResolvedBigIconPath : star.PackedIconPath);
            }
            if (power is ChefKfcPower || power is NoRetaliationPower
                || power is HamoodBellyPower || power is HamoodCursePower)
            {
                var curious = ModelDb.Power<CuriousPower>();
                return curious == null ? null : (big ? curious.ResolvedBigIconPath : curious.PackedIconPath);
            }
        }
        catch { /* 拿不到就用原版的默认拼法 */ }
        return null;
    }
}
