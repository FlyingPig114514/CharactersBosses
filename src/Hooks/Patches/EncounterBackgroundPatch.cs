using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;

namespace CharacterBosses.Patches;

/// <summary>
/// **把碎屑储 / 轰击储的战斗房背景换成原版那两只 Boss 的**（用户 2026-12-16：
/// 「把碎屑储的战斗房换为墨影幻灵的，把轰击储的战斗房换为仪式兽的」）。
///
/// 原版怎么挑战斗房（反编译 `EncounterModel`）：
///   · `GetBackgroundAssets(act, rng)`：`HasCustomBackground` 为真 ⇒ 走
///     `CreateBackgroundAssetsForCustom(rng)` = `new BackgroundAssets(base.Id.Entry.ToLowerInvariant(), rng)`；
///     为假 ⇒ 用本幕的通用背景 `parentAct.GenerateBackgroundAssets(rng)`；
///   · `BackgroundAssets(title, rng)` 完全由 **title** 决定：
///       - 分层：`res://scenes/backgrounds/&lt;title&gt;/layers` 里的 `*_bg_NN_*` / `*_fg_*`；
///       - 场景：`res://scenes/backgrounds/&lt;title&gt;/&lt;title&gt;_background`。
///   ⇒ 把 title 换成原版那只 Boss 的**遭遇 id 小写**（`vantom_boss` / `ceremonial_beast_boss`），
///     背景图、分层、前景、`.tscn` 就整套换成原版那一间屋子（已确认两个目录都在游戏 PCK 里）。
///
/// 打点是 `GetBackgroundAssets`（私有）的**前缀**：命中我们这两个遭遇就直接把结果换掉。
/// 为什么打这里而不是 `CreateBackgroundAssetsForCustom`：
///   · `GetBackgroundAssets` 同时喂给 `CreateBackground`（建房间）与 `GetAssetPaths`（预载）⇒ 一处两处都对，
///     预载和实际用的**是同一份** `BackgroundAssets`（同一组随机分层）；
///   · 这条前缀**不需要**改 `HasCustomBackground`（那个一改，万一本补丁没挂上就会去读
///     `backgrounds/regent_debris_boss_encounter/…` 这个不存在的目录 ⇒ 建房间直接抛异常）。
///     现在补丁挂了才换背景，没挂就还是本幕通用背景 —— 最坏情况只是没换成。
/// </summary>
[HarmonyPatch(typeof(EncounterModel), "GetBackgroundAssets")]
internal static class EncounterBackgroundPatch
{
    private static int _logs;

    /// <summary>我们这两个遭遇 ⇒ 借用的原版遭遇 id（小写 = `BackgroundAssets` 的 title）。</summary>
    private static string? VanillaTitleOf(string entry) => entry switch
    {
        "REGENT_DEBRIS_BOSS_ENCOUNTER" => "vantom_boss",            // 墨影幻灵那一间
        "REGENT_BOMBARD_BOSS_ENCOUNTER" => "ceremonial_beast_boss", // 仪式兽那一间
        _ => null,
    };

    /// <summary>按 title 缓存：预载与建房间必须拿到**同一份**（随机分层一致）。</summary>
    private static readonly Dictionary<string, BackgroundAssets> Cache = new(StringComparer.Ordinal);

    [HarmonyPrefix]
    public static bool Prefix(EncounterModel __instance, Rng rng, ref BackgroundAssets __result)
    {
        try
        {
            string entry = __instance?.Id.Entry ?? "";
            string? title = VanillaTitleOf(entry);
            if (title == null) return true;                 // 别的遭遇一个字都不碰

            if (!Cache.TryGetValue(title, out var assets) || assets == null)
            {
                assets = new BackgroundAssets(title, rng);
                Cache[title] = assets;
            }
            __result = assets;

            if (_logs++ < 8)
            {
                Logger.Log($"[CharBoss] 战斗房背景：{entry} ⇒ 原版「{title}」那一间" +
                           $"（{assets.BackgroundScenePath}；背景层 {assets.BgLayers.Count} 张）");
            }
            return false;
        }
        catch (Exception e)
        {
            // 换不了就退回原版流程（本幕通用背景），绝不因为背景把房间建坏。
            Logger.Log("[CharBoss] 战斗房背景替换失败（退回本幕通用背景）: " + e.Message);
            return true;
        }
    }
}
