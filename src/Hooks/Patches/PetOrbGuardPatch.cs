using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Monsters;

namespace CharacterBosses.Patches;

/// <summary>
/// **「护卫」的发放与判定**（用户 2026-12-20）。
///
/// 用户逐字：「新增 buff『护卫』：『敌方的闪电充能球和暗黑充能球会优先攻击{宠物名字}。』
/// 只给我方的奥斯提和瓦皮（玩家同时有两者时先索敌瓦皮）；作用类似『无瑕』，但只有我方的有。」
///
/// 与「无瑕」（<see cref="PetsDebuffGuard"/>）的对照：
///   · 「无瑕」两边都发（v0.2.1368 起连 Boss 那侧的奥斯提 / 瓦皮也有）；
///   · 「护卫」**只发玩家侧** —— `IsOurSidePet` 里 `Side == CombatSide.Player` 一条就把它挡死了。
///
/// 发放时机与「无瑕」完全一致（两端跑同一套判据）：
///   · 战斗开始：`Core.BossHookBridge.FireCombatStart`（await 着发）；
///   · 玩家回合开始：`PetsDebuffStripPatch`（补发战斗中途才召出来的，fire-and-forget）。
///
/// 只有**本场战斗里有故障机器人 Boss**（`DEFECT_*`）时才发 —— 敌方闪电 / 暗黑充能球只有他有
/// （行为在 <see cref="OrbPrefersDieForYouPetPatch"/>），别的 Boss 战里挂这层 buff 只会让人误会。
///
/// ★ v0.2.1626（用户 2026-12-25）：「收藏家的火炬头不具有『护卫』buff」⇒ 上面这条口径改了：
///   **我方宠物一律发**（含收藏家的火炬头 / 异鸟宝宝等别的模组的替伤宠物），不再看对手是不是故障机器人。
/// </summary>
internal static class PetOrbGuard
{
    private static int _logs;

    /// <summary>这只生物是「我方宠物」（真人玩家本体不算、敌方那侧一律不算）。</summary>
    internal static bool IsOurSidePet(Creature? creature)
    {
        try
        {
            if (creature == null || !creature.IsAlive) return false;
            if (creature.Monster == null) return false;                 // 真人玩家本体不是宠物
            if (creature.Side != CombatSide.Player) return false;       // ★ 只给我方的
            if (creature.Player != null && ReferenceEquals(creature.Player.Creature, creature)) return false;
            return true;
        }
        catch { return false; }
    }

    /// <summary>瓦皮（原版 0.113：遗物 + 宠物 `Models.Monsters.Wuppy`）—— 按 Id 判，0.111 refs 没有该类型。</summary>
    internal static bool IsWuppy(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            if (EntryContainsWuppy(creature.Monster?.Id.Entry)) return true;
            foreach (var p in creature.Powers)
                if (p != null && EntryContainsWuppy(p.Id?.Entry)) return true;
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>奥斯提（原版宠物；`DieForYouPower` 是它的「为你而死」）。</summary>
    internal static bool IsOsty(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            if (Core.BossOsty.IsAnyOsty(creature)) return true;
            if (creature.HasPower<DieForYouPower>()) return true;
            string entry = creature.Monster?.Id.Entry ?? string.Empty;
            if (entry.IndexOf("OSTY", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>该拿「护卫」的：**我方任何宠物**（瓦皮 / 奥斯提 / 双尾鼠 / 别的模组的替伤宠物）。
    ///
    /// ★★★ v0.2.1626（用户 2026-12-25：「收藏家的火炬头不具有『护卫』buff」）：
    ///   以前只认瓦皮 / 奥斯提 ⇒ 收藏家那套（**火炬头**、异鸟宝宝…）一颗「护卫」都没有，
    ///   可它们**同样是替主人挡伤害的玩家宠物**，而且坏消息是行为上充能球本来就优先打它们
    ///   （`BossOrbTargeting` 的第三档「其它宠物」）⇒ 出现「球明明在打它、它身上却没有护卫」这种
    ///   说不通的情况。现在凡是我方宠物一律发（索敌顺序不变：瓦皮 ＞ 双尾鼠 ＞ 有护卫 ＞ 其它）。
    /// </summary>
    internal static bool IsGuardedPet(Creature? creature) => IsOurSidePet(creature);

    private static bool EntryContainsWuppy(string? entry)
        => !string.IsNullOrEmpty(entry) &&
           entry!.IndexOf("WUPPY", StringComparison.OrdinalIgnoreCase) >= 0;

    internal static bool HasGuard(Creature? creature)
    {
        try { return creature != null && creature.HasPower<Powers.PetOrbGuardPower>(); }
        catch { return false; }
    }

    /// <summary>本场战斗的敌方里有没有**故障机器人 Boss**（只有他的球是闪电 / 暗黑）。</summary>
    internal static bool HasDefectBoss(ICombatState? combat)
    {
        try
        {
            if (combat == null) return false;
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                try
                {
                    if (c.Monster is CharBossMonster boss)
                    {
                        string key = boss.Def?.Key ?? "";
                        if (key.StartsWith("DEFECT", StringComparison.Ordinal)) return true;
                    }
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// 给我方瓦皮 / 奥斯提发「护卫」（幂等：已经有了就跳过）。
    /// 调用点与「无瑕」相同（战斗开始 + 每个玩家回合开始）。
    /// </summary>
    internal static async Task GrantAsync(ICombatState? combat, PlayerChoiceContext? ctx)
    {
        try
        {
            if (combat == null || ctx == null) return;
            // ★ v0.2.1626：**不再只在「本场有故障机器人 Boss」时发**（用户 2026-12-25 报
            //   「收藏家的火炬头不具有『护卫』buff」——他那一局打的是易伤战（铁甲战士），
            //   按旧口径这颗 buff 只在有电球/黑球的战斗里才挂 ⇒ 平时看不到）。
            //   这层 buff 本身不做任何事（纯标记，行为在 `OrbPrefersDieForYouPetPatch`），
            //   所以「我方宠物一律带护卫」既诚实又不改数值；`HasDefectBoss` 仍留给下面日志用。
            bool hasDefectBoss = HasDefectBoss(combat);

            var seen = new HashSet<Creature>();
            var candidates = new List<Creature>();

            List<Creature> owners = new();
            try { foreach (var c in combat.PlayerCreatures) if (c != null) owners.Add(c); }
            catch { /* 忽略 */ }

            foreach (var owner in owners)
            {
                candidates.Add(owner);
                // 宠物不在 PlayerCreatures 里（实测：奥斯提只出现在 Player.Pets 上）⇒ 必须再捞一遍
                try { foreach (var pet in owner.Pets) if (pet != null) candidates.Add(pet); }
                catch { /* 忽略 */ }
            }

            foreach (var pet in candidates)
            {
                if (!seen.Add(pet)) continue;
                if (!pet.IsAlive) continue;
                if (!IsGuardedPet(pet)) continue;
                if (HasGuard(pet)) continue;

                Creature applier = pet.PetOwner?.Creature ?? pet;
                await PowerCmd.Apply<Powers.PetOrbGuardPower>(ctx, pet, 1m, applier, null, false);
                if (_logs++ < 20)
                    Logger.Log($"[CharBoss] 「护卫」：我方 {pet.Name} 获得「敌方的闪电充能球和暗黑充能球会优先攻击它」" +
                               (hasDefectBoss ? string.Empty : "（本场对手不是故障机器人 ⇒ 这层只是标记，没有电球/黑球会用到）"));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 「护卫」发放失败（不影响战斗）: " + e.Message);
        }
    }
}
