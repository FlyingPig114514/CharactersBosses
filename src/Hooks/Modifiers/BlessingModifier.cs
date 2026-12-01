using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using CharacterBosses.Core;

namespace CharacterBosses.Modifiers;

/// <summary>
/// 自定模式（Custom Run）里的**负面修饰符**「**祝福**」（用户 2026-11-30：
/// 「在自定模式中，添加负面选项：祝福：在游戏开始时获得涅奥的祝福」）。
///
/// 效果 = 开局直接拿到「涅奥的祝福」这条先古遗物（含它在涅奥选项里那套特殊效果表）。
/// 从**自定模式**开局时原版不会经过涅奥事件 ⇒ 这里在 `AfterRunCreated` 里直接发给每位玩家。
/// </summary>
public sealed class BlessingModifier : ModifierModel
{
    public override LocString Title
    {
        get
        {
            try { return new LocString("relics", "NEOW_BLESSING_MODIFIER.title"); }
            catch { return base.Title; }
        }
    }

    public override LocString Description
    {
        get
        {
            try { return new LocString("relics", "NEOW_BLESSING_MODIFIER.description"); }
            catch { return base.Description; }
        }
    }

    protected override void AfterRunCreated(RunState runState)
    {
        try
        {
            if (runState?.Players == null) return;
            foreach (var player in runState.Players)
            {
                if (player?.Creature == null) continue;
                try
                {
                    var id = ModelDb.GetId(typeof(Relics.NeowBlessing));
                    if (id == null) continue;
                    var proto = ModelDb.GetById<RelicModel>(id);
                    if (proto == null) continue;
                    // ★ v0.2.1034：索引用「当前遗物数」（追加到末尾）—— 以前传 -1，遗物会没有合法栏位
                    //   ⇒ 观感上图标是空的（用户报「葬礼面具没有贴图」就是这条链路的同一个坑）。
                    int index = 0;
                    try { index = player.Relics.Count; } catch { index = 0; }
                    player.AddRelicInternal(proto.ToMutable(), index, false);
                    _ = NeowBlessingPlayer.GrantPermanent(player);   // 这是同步上下文，fire-and-forget
                    Logger.Log("[CharBoss] 自定模式「祝福」：已发放涅奥的祝福（含第 1 层特殊效果）");
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 自定模式「祝福」：给一位玩家发放失败: " + e.Message);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 自定模式「祝福」发放失败: " + e.Message);
        }
    }
}
