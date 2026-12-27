using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Patches;

/// <summary>
/// **碎屑储的「彗星」砸到玩家身上时，播墨影幻灵（`Vantom`）那一记「肢解」重音**
/// （用户 2026-12-15：「让碎屑储会使用墨影幻灵的 bgm，且一样随回合变化（这两个boss的攻击节奏很像）
///   （碎屑储的彗星落在玩家身上时，记得播放墨影幻灵肢解的重音）」）。
///
/// 音效事件取自反编译的 `Vantom`：
/// <code>
///   private const string _dismemberSfx = "event:/sfx/enemy/enemy_attacks/vantom/vantom_dismember";
///   .WithHitFx("vfx/vfx_giant_horizontal_slash", "event:/sfx/enemy/enemy_attacks/vantom/vantom_dismember")
/// </code>
/// 也就是说原版这记重音是**挂在伤害落点上**的（`WithHitFx`）⇒ 这里照同一个时点：
/// 挂 `Hook.AfterDamageGiven`（那正是「这一下真的打到人」的那一刻），
/// 只有当 dealer 是碎屑储、打出的牌是 **彗星 `COMET`**、而且受击者是玩家时才播。
///
/// 只挂 Prefix、从不 `return false`（`AfterDamageGiven` 是 async 返回 Task，
/// 前缀返 false 又不给 `__result` 会 NRE —— 本项目踩过）；纯音效，绝不改任何战斗状态
/// ⇒ 联机确定性零影响（两端各自播同一个音效）。
/// </summary>
[HarmonyPatch(typeof(Hook), "AfterDamageGiven",
    new[]
    {
        typeof(PlayerChoiceContext), typeof(ICombatState), typeof(Creature), typeof(DamageResult),
        typeof(ValueProp), typeof(Creature), typeof(CardModel),
    })]
internal static class DebrisCometSfxPatch
{
    /// <summary>她的那张群体/单体重击牌 —— 彗星（0 费，33 伤 + 3 虚弱 + 3 易伤）。</summary>
    private const string CometEntry = "COMET";

    /// <summary>墨影幻灵「肢解」的重音（与 <c>Core.SlyBgm</c> 里华丽猎用的那个事件同一个）。</summary>
    private const string VantomDismemberSfx = "event:/sfx/enemy/enemy_attacks/vantom/vantom_dismember";

    private static int _logs;

    /// <summary>
    /// ⚠ 参数名必须逐字等于原版的：`AfterDamageGiven(choiceContext, combatState, dealer, results,
    ///   props, target, cardSource)` —— **Harmony 是按参数名绑定的**。
    ///   v0.2.1703 修：以前这里写的是 `CardModel card`（原版叫 `cardSource`）⇒ 整个补丁类一直挂不上
    ///   （本机日志每次启动都有 `补丁类 DebrisCometSfxPatch 挂载失败 … Patching exception in method
    ///   …Hook::AfterDamageGiven(…)`），这记「肢解」重音从来没响过。
    /// </summary>
    private static void Prefix(Creature target, Creature dealer, CardModel cardSource)
    {
        try
        {
            if (dealer == null || cardSource == null) return;
            if (dealer.Monster is not Monsters.CharBossMonster boss) return;
            if (!IsDebrisRegent(boss)) return;
            if (!string.Equals(cardSource.Id?.Entry, CometEntry, StringComparison.Ordinal)) return;

            // 「落在玩家身上」：受击者是玩家那一侧（她的影子玩家 / 怪物都不算）
            if (target == null || target.Monster != null) return;

            MegaCrit.Sts2.Core.Commands.SfxCmd.Play(VantomDismemberSfx, 0.75f);
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] 碎屑储：彗星砸到 {(target.Name ?? "玩家")} 身上 ⇒ 播墨影幻灵「肢解」的重音" +
                           $"（{VantomDismemberSfx}）");
            }
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 碎屑储彗星重音播放失败（不影响战斗）: " + e.Message); } catch { /* 忽略 */ }
        }
    }

    /// <summary>这只是不是碎屑储（变体 key 或她身上的「彗星」特殊效果，两条任一成立）。</summary>
    private static bool IsDebrisRegent(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            if (string.Equals(boss.SpawnVariantKey, "REGENT_DEBRIS", StringComparison.Ordinal)) return true;
            return boss.Creature?.GetPower<Powers.CometBossPower>() != null;
        }
        catch { return false; }
    }
}
