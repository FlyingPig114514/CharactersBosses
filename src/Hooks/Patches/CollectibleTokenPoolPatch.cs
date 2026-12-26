#if STS2_113
using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardLibrary;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1641（用户 2026-12-25「我没在衍生里看到他们」）：**让奥斯提 / 瓦皮两张藏品出现在图鉴「衍生」页**。
///
/// 为什么前两版没成（反编译 + 实机日志实证）：
///   · 图鉴 `NCardLibrary._Ready` 是 `foreach (CardModel c in ModelDb.AllCards)` 现列牌的，
///     而 `ModelDb.AllCards` = 各卡池 `AllCards` 拼起来 + 角色初始卡组 ⇒ **牌必须先进某个卡池**
///     （衍生 = `TokenCardPool`）；「衍生」页那个筛选器其实是**按稀有度**筛
///     （`(uint)(rarity - 6) <= 4`，Token=7 正好在里面），所以稀有度没问题、卡池没进就看不见。
///   · 而上一版把登记放在 `BossFrameTickPatch` 的帧回调里 —— 帧回调只在**进了存档之后**才跑
///     （日志里那条 `帧驱动源已生效` 是进局 30 秒后才出现的），图鉴却是从**主菜单**打开的
///     ⇒ 那边一次都没执行过（mod_log 里连一条 `藏品卡池：…` 都没有）。
///
/// 这里两条路，都在「图鉴列牌之前」：
///   ① 官方正门 `ModHelper.AddModelToPool`（挂在 `ModelDb.Init` 前缀，必须早于卡池第一次被枚举）；
///   ② `NCardLibraryGrid._Ready` 前缀保底手动补进 `TokenCardPool._allCards`（官方那条被别家模组抢先冻结时的兜底）。
///
/// ⚠ v0.2.1641 踩过的坑：列牌的是**网格** `NCardLibraryGrid`（`_allCards` / `_seenCards` / `_unlockedCards`
///   都是它的私有字段），`NCardLibrary` 只是那个屏幕壳（筛选器挂在它身上）。挂在壳的 `_Ready` 上
///   什么也补不到 —— 第一次实测就是我把它挂错类，日志打出「图鉴列的牌共 0 张」。
/// </summary>
[HarmonyPatch]
internal static class CollectibleTokenPoolPatch
{
    /// <summary>卡池冻结之前把两张藏品挂进「衍生」池（官方 `AddModelToPool`）。</summary>
    [HarmonyPatch(typeof(ModelDb), "Init", new Type[] { typeof(Type[]) })]
    [HarmonyPrefix]
    private static void BeforeModelDbInit()
    {
        try { Cards.CollectiblePetArt.RegisterInTokenPoolOfficially(); } catch { /* 忽略 */ }
    }

    /// <summary>图鉴网格列牌之前补登记（保底），列完再体检一次写日志。</summary>
    [HarmonyPatch(typeof(NCardLibraryGrid), "_Ready", new Type[0])]
    [HarmonyPrefix]
    private static void BeforeCardLibraryGridReady()
    {
        try { Cards.CollectiblePetArt.EnsureInTokenPool(); } catch { /* 忽略 */ }
    }

    [HarmonyPatch(typeof(NCardLibraryGrid), "_Ready", new Type[0])]
    [HarmonyPostfix]
    private static void AfterCardLibraryGridReady(NCardLibraryGrid __instance)
    {
        try { Cards.CollectiblePetArt.LogLibraryProbe(__instance); } catch { /* 忽略 */ }
    }
}
#endif
