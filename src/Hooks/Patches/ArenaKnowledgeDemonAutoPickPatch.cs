using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗蛐蛐 #8「放血战 vs 知识恶魔」：知识恶魔的「知识的诅咒」一律选「瓦解」**
/// （用户 2026-12-09：「知识恶魔全选瓦解」）。
///
/// 机制（反编译 `KnowledgeDemon`）：「知识的诅咒」那一招会
/// <code>
/// CardSelectCmd.FromChooseACardScreen(new BlockingPlayerChoiceContext(),
///                                    _curseOfKnowledgeSets[CurseOfKnowledgeCounter], target.Player)
/// </code>
/// 也就是**弹一个选牌界面让"被诅咒的那位"自己挑一张**。竞技场里被选的是我们角色 Boss 的**影子玩家**
/// —— 没人会去点（真人玩家是看客），那一招就卡在那里。
///
/// 这里在 `FromChooseACardScreen` 前缀里替它挑：
///   · 只在竞技场（`ArenaCompat.NoRealPlayers`）且**选择者是我们的角色 Boss 的影子玩家**时才接管；
///   · 优先挑 `Disintegration`（瓦解）；没有就挑第一张。
/// ⚠ 正常对局（真人玩家自己选）一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen),
              new[] { typeof(PlayerChoiceContext), typeof(IReadOnlyList<CardModel>), typeof(Player), typeof(bool) })]
internal static class ArenaKnowledgeDemonAutoPickPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(IReadOnlyList<CardModel> cards, Player? player,
                               ref Task<CardModel?> __result)
    {
        try
        {
            if (!ArenaCompat.NoRealPlayers) return true;                  // 正常对局：不动
            if (player == null || cards == null || cards.Count == 0) return true;

            // 只在「等我们角色 Boss 的影子玩家做选择」时接管
            if (player.Creature?.Monster is not Monsters.CharBossMonster) return true;

            CardModel? pick = null;
            try { pick = cards.FirstOrDefault(c => c is Disintegration); } catch { pick = null; }
            pick ??= cards[0];

            if (_logs++ < 20)
            {
                string who = "?";
                try { who = cards[0]?.Owner?.Creature?.Monster is Monsters.CharBossMonster b ? b.Id.Entry : "?"; }
                catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] #8 知识恶魔：{who} 的选牌由我们代选 ⇒ " +
                           $"{SafeEntry(pick)}（用户口径：全选瓦解）");
            }
            __result = Task.FromResult<CardModel?>(pick);
            return false;
        }
        catch (Exception e)
        {
            if (_logs++ < 20) Logger.Log("[CharBoss] #8 知识恶魔代选失败（交给原版）: " + e.Message);
            return true;
        }
    }

    private static string SafeEntry(CardModel? c)
    {
        try { return c?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}
