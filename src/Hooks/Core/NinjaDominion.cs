using System;
using MegaCrit.Sts2.Core.Entities.Players;

namespace CharacterBosses.Core;

/// <summary>
/// 恐惧模式「蕾忍的支配」的记账入口（玩家一回合打出 3 张攻击牌 ⇒ 所有敌人 +1 力量）。
///
/// v0.2.1388 起那只支配模型是**我们自己的** <see cref="LexNinjaDominion"/>（见 `Core/NinjaDominions.cs`）；
/// 恐惧模式本身只有 0.113 构建才有 ⇒ 非 113 目标这里是空实现。
/// </summary>
internal static class NinjaDominion
{
    internal static void NotePlayerAttack(Player? player)
    {
#if STS2_113
        try { LexNinjaDominion.NotePlayerAttack(player); }
        catch { /* 记账失败不影响战斗 */ }
#endif
    }
}
