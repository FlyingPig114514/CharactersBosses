#if STS2_113
using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Powers;

/// <summary>
/// ★★★ v0.2.1638（用户 2026-12-25）：**无界命匣**（与同名遗物 `PhylacteryUnbound` 同名的自创 buff）。
/// 效果：**在你的回合开始时，召唤 X**（X = 层数）。
/// 图标用原版遗物「无界命匣」那张 —— 见 `Patches.BossPowerIcons` 的借用表。
/// 只在藏品「奥斯提」打出时挂给玩家，1 层 = 每回合召唤 1…层数由卡面给（2 / 升级 3）。
/// </summary>
public sealed class PhylacteryUnboundPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool ShouldScaleInMultiplayer => false;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        try
        {
            if (player?.Creature == null || Owner == null) return;
            if (!ReferenceEquals(player.Creature, Owner)) return;      // 只在自己的回合开始时

            int amount = 0;
            try { amount = (int)Amount; } catch { amount = 0; }
            if (amount <= 0) return;

            await OstyCmd.Summon(choiceContext, player, amount, this);
            Logger.Log($"[CharBoss] 无界命匣：{player.Creature.Name} 回合开始 ⇒ 召唤 {amount}");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 无界命匣：回合开始召唤失败: " + e.Message);
        }
    }
}
#endif
