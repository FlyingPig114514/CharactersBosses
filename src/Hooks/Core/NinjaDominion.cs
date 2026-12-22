using System;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Core;

/// <summary>
/// 恐惧模式「**蕾忍的支配**」的记账入口。
///
/// v0.2.1388 起那只支配模型是**我们自己的** <see cref="LexNinjaDominion"/>（见 `Core/NinjaDominions.cs`）；
/// 恐惧模式本身只有 0.113 构建才有 ⇒ 非 113 目标这里是空实现。
///
/// ★ v0.2.1555（用户 2026-12-22）：蕾忍的支配**按幕分层**了 ——
///   第 1 层是「每打出 2 张攻击牌就把 1 张『岚刀一直切』塞进弃牌堆（岚刀一直切本身不算）」，
///   所以这里要把**打出的那张牌**一起传过去（用来把岚刀一直切排除掉）。
/// </summary>
internal static class NinjaDominion
{
    internal static void NotePlayerAttack(Player? player, CardModel? card = null)
    {
#if STS2_113
        try { LexNinjaDominion.NotePlayerAttack(player, card); }
        catch { /* 记账失败不影响战斗 */ }
#endif
    }
}
