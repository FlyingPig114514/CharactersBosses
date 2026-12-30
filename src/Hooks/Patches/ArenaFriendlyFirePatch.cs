using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using HarmonyLib;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **竞技场里我们 Boss 的伤害不许落在自己阵营身上**（用户 2026-12-09 斗蛐蛐实测：
/// 「储君炸弹炸自己」）。
///
/// 根因：斗兽场里**双方都是 `CombatSide.Enemy`** ⇒ 我们 Boss 的牌去取「敌方列表」
/// （`CombatState.HittableEnemies` / `GetOpponentsOf` / 自己攒的 `AllEnemies`）时，
/// **同阵营的队友（包括她自己）也会被算进去** ⇒ 炸弹这类「打所有敌人」的牌就炸到自己人。
/// `AutoPlayTargetForRealPlayerPatch` / `CharBossMonster.PlayOne` 只修了**单体**目标，
/// 「打一片」的牌根本不经过它们，所以要在**伤害入口**兜一层（和万向斩那次同一个思路）。
///
/// 只在「竞技场 + 出伤者是我们自己的角色 Boss」时生效：
///   · 把目标列表里**同阵营**的生物剔掉（克隆方 vs 非克隆方，`ArenaCompat.IsCloneMonster`）；
///   · 剔完为空 ⇒ 不动（避免打出空列表导致异常），原样放行。
/// 正常对局、玩家自己打牌、原版怪物一个字节都不碰。
/// </summary>
[HarmonyPatch]
internal static class ArenaFriendlyFirePatch
{
    private static int _logs;

    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    internal static System.Reflection.MethodBase? TargetMethod() => DamageOverload.Find();

    [HarmonyPrefix]
    public static void Prefix(object[] __args)
    {
        try
        {
            if (__args == null || __args.Length < 5) return;
            if (!ArenaCompat.NoRealPlayers) return;                    // 只在竞技场

            var targets = __args[1] as IEnumerable<Creature>;
            if (targets == null) return;
            var dealer = __args[4] as Creature;
            if (dealer?.Monster is not CharBossMonster) return;        // 只认我们 Boss 出的伤

            // ★★★ v0.2.1658：**同阵营判据换成 `ArenaCompat.SameFaction`** —— 斗兽场按克隆方，
            //   斗蛐蛐按它自己的 `DuelSlot`。以前这里写的是 `IsCloneMonster(c) == IsCloneMonster(dealer)`，
            //   而斗蛐蛐里全员都是 `false` ⇒ **每条目标都被判成同阵营** ⇒ 全剔空 ⇒ 「全被剔掉就放行」
            //   那一支生效 ⇒ 这条补丁在斗蛐蛐里等于不存在（用户实测：轰击储的轰击打到自家瓦皮）。
            var keep = new List<Creature>();
            int dropped = 0;
            foreach (var c in targets)
            {
                if (c == null) continue;
                bool sameFaction = true;
                try { sameFaction = ArenaCompat.SameFaction(c, dealer); }
                catch { sameFaction = true; }                          // 判不出来就当同阵营（保守：不动它）
                if (sameFaction) { dropped++; continue; }
                keep.Add(c);
            }

            // ★★★ v0.2.1747（用户 2026-12-30：「欧米伽观击败心脏后，欧米伽观自己的欧米伽触发把自己打死了」）：
            //   以前这里是 `if (dropped == 0 || keep.Count == 0) return;` —— **剔光了反而整条放行**
            //   （当时怕造出空表）。于是「对面已经死了、`HittableEnemies` 只剩她自己」那一刻，
            //   她的群体无来源伤害（Ω / 炸弹 / 群蛇形态…）就原样砸到自己头上，把自己打死。
            //   反编译核对：`CreatureCmd.Damage` 的核心重载对空表有显式分支
            //   （`if (targetList.Count == 0) return results;`）⇒ 传空表安全；
            //   而且走到这里时目标表已经定下来了（不再选目标）⇒ 不影响随机数消耗。
            if (dropped == 0) return;                                  // 什么都没剔 ⇒ 原样放行

            __args[1] = keep;                                          // 允许空表（= 这一笔谁都打不到）
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] 竞技场友伤拦截：{SafeName(dealer)} 的这一笔伤害剔掉了 {dropped} 个同阵营目标" +
                           $"（剩 {keep.Count} 个异阵营）—— 炸弹/群体牌不许炸自己人" +
                           (keep.Count == 0 ? "；**全剔光 ⇒ 这一笔打空**（对面已死时更不许回落到自己身上）" : string.Empty));
            }
        }
        catch { /* 绝不影响战斗 */ }
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Monster?.Id.Entry ?? c?.Name ?? "?"; } catch { return "?"; }
    }
}
