using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **黑球机（第一幕 故障机器人）的「双持」不印牌**（v0.2.1531 重做，用户 2026-12-21 原话）：
/// 「双持（有费就出）…**复制缓冲+，不过拦掉原版的印牌，因为我已经把印出来的提前写在意图里了**」。
///
/// 反编译原版 `DualWield.OnPlay`：
/// <code>
/// var selection = (await CardSelectCmd.FromHand(... 只能选攻击/能力牌 ..., 1)).FirstOrDefault();
/// if (selection != null)
///     for (int i = 0; i &lt; DynamicVars.Cards; i++)
///         await CardPileCmd.AddGeneratedCardToCombat(selection.CreateClone(), PileType.Hand, Owner);
/// </code>
/// 对我们这只 Boss 来说那是**多余且会打架**的：剧本手牌是写死的（第 2 / 7 回合手里本来就有两张缓冲+），
/// 再让原版挑一张克隆一张，手牌就多出一张、意图也会和剧本对不上。
/// ⇒ 只要出牌者是**黑球机**（`DEFECT_BOSS` 第 1 幕）就整条跳过（`OnPlay` 直接完成，牌照打、费照付）。
/// 其它 Boss / 真人玩家的「双持」完全不受影响（照样挑牌克隆）。
/// </summary>
[HarmonyPatch]
public static class DefectDarkDualWieldNoPrintPatch
{
    private static int _logs;

    internal static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(DualWield), "OnPlay",
                               new[] { typeof(PlayerChoiceContext), typeof(CardPlay) });

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    public static bool Prefix(DualWield? __instance, ref Task __result)
    {
        try
        {
            if (!DefectDarkCardGate.IsBlackOrbBoss(__instance)) return true;
            __result = Task.CompletedTask;      // 原版那整段「挑牌 + 克隆 + 塞手牌」全部跳过
            if (_logs++ < 8)
                Logger.Log("[CharBoss] 黑球机：双持原版印牌已拦掉（复制出来的缓冲+ 由剧本提前写进手牌/意图里）");
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 双持拦印牌失败，按原版执行: " + e.Message);
            return true;
        }
    }
}

/// <summary>
/// **黑球机（第一幕 故障机器人）的「全息影像」不捞牌**（v0.2.1531，用户 2026-12-21：
/// 「**全息的捞牌记得也拦了**」）。
///
/// 反编译原版 `Hologram.OnPlay`：先 `CreatureCmd.GainBlock(...)`，再
/// `CardSelectCmd.FromCombatPile(弃牌堆, 1)` → `CardPileCmd.Add(card, PileType.Hand)`。
/// 对黑球机：**格挡照给**（卡面 3 点），但「从弃牌堆捞一张」这一步拦掉 ——
/// 她的剧本手牌是写死的（第 5 回合的全息影像只是 3 点格挡），让原版弹一个选牌框会把剧本打乱。
///
/// ⚠ 只拦**黑球机**：三层「能力机」（`DefectScript` 第 5 回合）的「全息影像（捞冰川）」是要真捞的
/// （剧本里那张冰川标着 `From = "hologram"`），所以闸门必须精确到「DEFECT_BOSS 第 1 幕」。
/// </summary>
[HarmonyPatch]
public static class DefectDarkHologramNoPullPatch
{
    private static int _logs;

    internal static MethodBase? TargetMethod()
        => AccessTools.Method(typeof(Hologram), "OnPlay",
                               new[] { typeof(PlayerChoiceContext), typeof(CardPlay) });

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    public static bool Prefix(Hologram? __instance, CardPlay cardPlay, ref Task __result)
    {
        try
        {
            if (!DefectDarkCardGate.IsBlackOrbBoss(__instance)) return true;
            __result = BlockOnlyAsync(__instance!, cardPlay);
            if (_logs++ < 8)
                Logger.Log("[CharBoss] 黑球机：全息影像只给格挡、不捞牌（弃牌堆那张由剧本自己安排）");
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 全息影像拦捞牌失败，按原版执行: " + e.Message);
            return true;
        }
    }

    /// <summary>与原版逐句对应，只保留「获得格挡」那一半。</summary>
    private static async Task BlockOnlyAsync(Hologram card, CardPlay cardPlay)
    {
        try
        {
            await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, cardPlay);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 黑球机 全息影像格挡失败（忽略）: " + e.Message);
        }
    }
}

/// <summary>「出牌者是不是黑球机（`DEFECT_BOSS` 第 1 幕）」的共用闸门。</summary>
internal static class DefectDarkCardGate
{
    internal static bool IsBlackOrbBoss(CardModel? card)
    {
        try
        {
            var monster = card?.Owner?.Creature?.Monster;
            if (monster is not CharBossMonster boss) return false;
            return boss.Def != null
                   && string.Equals(boss.Def.Key, "DEFECT_BOSS", StringComparison.Ordinal)
                   && boss.ActIndex == 0;
        }
        catch { return false; }
    }
}
