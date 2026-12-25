using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1635（玩家反馈 2026-12-25）：
/// 「愤怒战使用**烙印**时，**玩家**也会跳出选择烧牌的界面（放血战也有烙印）」。
///
/// `Brand.OnPlay`（反编译）：
/// <code>
/// var picked = (await CardSelectCmd.FromHand(prefs: new CardSelectorPrefs(ExhaustSelectionPrompt, 1),
///                                           context: choiceContext, player: base.Owner, filter: null, source: this))
///              .FirstOrDefault();
/// </code>
/// `FromHand` 里挑谁走哪条路的顺序是：
/// <code>
/// ICardSelector selector = RunManager.Instance.CardSelectorStack.GetSelector(player);
/// if (selector == null) { ReserveChoiceId(player); await context.SignalPlayerChoiceBegun(player, …); }
/// … else if (selector != null) 用选择器自动作答;
///      else if (ShouldSelectLocalCard(player))  ← **弹真界面**
/// </code>
/// 也就是说：**只要 `GetSelector(影子玩家)` 返回 null，就会走到「弹界面」那一支**，
/// 而影子玩家没有 UI ⇒ 界面会挂到本机真人玩家的屏幕上（玩家看到的「选择烧牌的界面」）。
/// 正常情况我们有 <see cref="BossSelectorStackPatch"/> 把 `GetSelector` 接管掉，可那条路依赖
/// 「补丁被装上了 + 没被别的模组抢在前面返回 null」；这里再加一道**不依赖选牌器栈**的兜底：
/// 我们的 Boss 要选牌时，直接在 `FromHand` 这一层用同一个 <see cref="BossCardSelector"/> 作答，
/// 既不弹界面、也不等任何人点。
///
/// ⚠ 唯一的例外仍是「抉择储」的「指导」：那时 `SelectionCompat.IsSuspended(player)` 为真 ⇒ 放行原版；
///   「抉择，抉择」那一次由 `ChoiceRegentPickPatch`（优先级 900）先接管，走不到这里。
/// 真人玩家 / 原版怪物 / 别的模组：一律 `return true`，零回归。
/// </summary>
[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand),
    new[]
    {
        typeof(PlayerChoiceContext), typeof(Player), typeof(CardSelectorPrefs),
        typeof(Func<CardModel, bool>), typeof(AbstractModel),
    })]
[HarmonyPriority(880)]                      // 低于「抉择储」那条（900）；高于 AiTeammate 的 800
internal static class BossBossCardPickPatch
{
    private static int _logs;

    private static bool Prefix(PlayerChoiceContext context, Player player, CardSelectorPrefs prefs,
                               Func<CardModel, bool> filter, AbstractModel source,
                               ref Task<IEnumerable<CardModel>> __result)
    {
        try
        {
            // ① 只接管我们的 Boss（影子玩家）；真人玩家 / 原版怪物原样放行
            if (player?.Creature?.Monster is not Monsters.CharBossMonster) return true;

            // ② 「指导」那一次要真界面 ⇒ 放行（由 ChoiceRegentPickPatch 走 FromChooseACardScreen）
            if (SelectionCompat.IsSuspended(player)) return true;

            // ③ 原版那两道前置闸：战斗结束中 / 她已经死了 ⇒ 一张都不选（与 FromHand 一致）
            bool overOrEnding = false;
            try { overOrEnding = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsOverOrEnding; }
            catch { overOrEnding = false; }
            bool dead = false;
            try { dead = player.Creature.IsDead; } catch { dead = false; }
            if (overOrEnding || dead)
            {
                __result = Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
                return false;
            }

            // ④ 候选牌 = 她手里过一遍原版那个 filter（`FromHand` 用的就是 `PileType.Hand` = 她的手牌）
            var hand = player.PlayerCombatState?.Hand?.Cards;
            if (hand == null)
            {
                __result = Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
                return false;
            }
            var list = new List<CardModel>();
            foreach (var c in hand)
            {
                if (c == null) continue;
                bool ok = true;
                if (filter != null) { try { ok = filter(c); } catch { ok = true; } }
                if (ok) list.Add(c);
            }
            if (list.Count == 0)
            {
                __result = Task.FromResult<IEnumerable<CardModel>>(Array.Empty<CardModel>());
                return false;
            }

            // ⑤ 用同一个自动选择器作答（剧本点名优先 / 价值兜底，和平时出牌选牌完全同一套）
            __result = BossCardSelector.Instance.GetSelectedCards(list, prefs.MinSelect, prefs.MaxSelect);

            if (_logs++ < 30)
            {
                string who = "?";
                try { who = source?.Id?.Entry ?? player.Creature?.Monster?.Id.Entry ?? "?"; } catch { who = "?"; }
                Logger.Log($"[CharBoss] 选牌兜底（不弹界面）：{who} 要从她手里 {list.Count} 张里选 " +
                           $"{prefs.MinSelect}~{prefs.MaxSelect} 张 ⇒ 直接由自动选择器作答" +
                           $"（烙印 / 坚毅 / 弃牌那类都走这条）");
            }
            return false;
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 选牌兜底失败（交还原版）: " + e.Message); } catch { /* 忽略 */ }
            return true;
        }
    }
}
