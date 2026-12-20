using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **瓦皮（Wuppy）和奥斯提一样：不会被上 debuff，也不受 debuff 影响。**
///
/// 用户 2026-12-05（逐字）：「算了，这样吧，让瓦皮和奥斯提一样不会被上 debuff，不会受到 debuff 影响」。
/// 这条**推翻**了上一条「让瓦皮中毒时也在回合结束时掉血」（v0.2.1057），改成干脆不吃任何 debuff。
///
/// 两个口子一起堵：
///   ① <see cref="PetsDebuffBlockApplyPatch"/>：拦 <c>PowerCmd.Apply</c> 的**非泛型**重载
///      （所有上 power 路径的汇合点，泛型 <c>Apply&lt;T&gt;</c> 最后都走它 ⇒ 毒雾、弹跳药瓶、涂毒、
///      尖啸、脆弱、易伤…一处全覆盖）。
///   ② <see cref="PetsDebuffStripPatch"/>：玩家侧回合开始（<c>Hook.AfterSideTurnStart(Player)</c>，
///      两端都会 await 的同步固定点）把宠物身上**已经存在**的 debuff 清掉，
///      兜住旧存档 / 别的 mod 直接 <c>AddPowerInternal</c> 绕过 Apply 的情况。
///
/// 只拦 **debuff**：正面效果（奥斯提的「不死」、瓦皮的「忠诚」等）照原版走，不扩大改动面。
/// </summary>
internal static class PetsDebuffGuard
{
    internal static int Logs;

    /// <summary>
    /// 这是不是「不吃 debuff 的宠物」= 该免疫的集合。
    ///
    /// 用户 2026-12-05 的口径：「我方奥斯提和瓦皮等**拥有「为你而死」和「瓦皮的忠诚」**的玩家的召唤物」。
    /// 于是判据是（任一命中）：
    ///   · 身上已经有 <see cref="Powers.PetDebuffImmunityPower"/>（我们发的那层标记，见 <see cref="GrantAsync"/>）；
    ///   · 有原版「为你而死」（<c>DieForYouPower</c>，奥斯提就是它）；
    ///   · 奥斯提本人（`BossOsty.IsAnyOsty`，含她那侧的 —— 与 `BossPetNoStrengthLossPatch` 同一口径，
    ///     两道保险谁先命中谁生效）；
    ///   · 怪物 entry / 身上的 power entry 含 `WUPPY`（原版 0.113 的 `Models.Monsters.Wuppy` +
    ///     `WuppysLoyaltyPower`；0.111 refs 里没有这些类型 ⇒ 只能按 Id 判，
    ///     判据与 <see cref="BossDamagePredictor"/> 的「瓦皮可承受生命」完全一致）。
    ///
    /// ⚠ 只对**宠物**生效（`Monster != null` ⇒ 排除真人玩家本体）。
    /// </summary>
    internal static bool IsProtected(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            if (creature.Monster == null) return false;        // 真人玩家本体不是宠物
            if (HasOurBuff(creature)) return true;
            return IsSummonerPet(creature);
        }
        catch { return false; }
    }

    /// <summary>
    /// 「拥有『为你而死』/『瓦皮的忠诚』的召唤物」—— 也就是**该拿到「无瑕」这层 buff** 的那些。
    /// 与 <see cref="IsProtected"/> 的区别：不看我们发的标记（发放前判断用）。
    /// </summary>
    internal static bool IsSummonerPet(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            if (creature.Monster == null) return false;

            if (BossOsty.IsAnyOsty(creature)) return true;

            try { if (creature.HasPower<MegaCrit.Sts2.Core.Models.Powers.DieForYouPower>()) return true; }
            catch { /* 忽略 */ }

            // 瓦皮：怪物 entry 或身上的 power entry 含 WUPPY（「瓦皮的忠诚」）
            try
            {
                if (EntryContainsWuppy(creature.Monster?.Id.Entry)) return true;
                foreach (var p in creature.Powers)
                    if (p != null && EntryContainsWuppy(EntryOf(p))) return true;
            }
            catch { /* 忽略 */ }

            return false;
        }
        catch { return false; }
    }

    private static bool EntryContainsWuppy(string? entry)
        => !string.IsNullOrEmpty(entry) &&
           entry!.IndexOf("WUPPY", StringComparison.OrdinalIgnoreCase) >= 0;

    internal static bool HasOurBuff(Creature? creature)
    {
        try { return creature != null && creature.HasPower<Powers.PetDebuffImmunityPower>(); }
        catch { return false; }
    }

    /// <summary>本场战斗的敌方里有没有**玩家角色 Boss**（我方召唤物只在 Boss 战里显示「无瑕」）。</summary>
    internal static bool IsBossFight(MegaCrit.Sts2.Core.Combat.ICombatState? combat)
    {
        try
        {
            if (combat == null) return false;
            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                try { if (c.Monster is Monsters.CharBossMonster) return true; } catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// 给**玩家侧的召唤物**发「无瑕」（幂等：已经有了就跳过）。
    ///
    /// 只在「本场战斗里有玩家角色 Boss」时发（用户口径：「boss战时（敌方是玩家角色boss）」）。
    /// 调用点两处：
    ///   · 战斗开始：<see cref="Core.BossHookBridge.FireCombatStart"/>（await 着调，两端一致）；
    ///   · 玩家回合开始：<see cref="PetsDebuffStripPatch"/>（补发中途召唤出来的，fire-and-forget）。
    /// </summary>
    internal static async Task GrantAsync(MegaCrit.Sts2.Core.Combat.ICombatState? combat,
                                          PlayerChoiceContext? ctx)
    {
        try
        {
            if (combat == null || ctx == null) return;
            if (!IsBossFight(combat)) return;

            var seen = new HashSet<Creature>();
            var candidates = new List<Creature>();

            // ① 玩家侧生物本身（有些版本里宠物就在 PlayerCreatures 里）
            List<Creature> owners = new();
            // ★ v0.2.1368（用户 2026-12-17：「让所有敌方奥斯提和瓦皮也都获得无瑕」）：
            //   以前只扫 `combat.PlayerCreatures`（玩家侧）⇒ Boss 自己那侧的奥斯提 / 瓦皮拿不到。
            //   现在把**全场生物**都算进来（下面还有 `IsSummonerPet` 过滤，非宠物不会中）。
            try { foreach (var c in combat.Creatures) if (c != null) owners.Add(c); }
            catch { /* 忽略 */ }
            foreach (var owner in owners)
            {
                candidates.Add(owner);
                // ② 宠物**不在** PlayerCreatures 里（实测），必须再从每个人的 Pets 里捞一遍
                try { foreach (var pet in owner.Pets) if (pet != null) candidates.Add(pet); }
                catch { /* 忽略 */ }
            }

            foreach (var pet in candidates)
            {
                if (!seen.Add(pet)) continue;
                if (!pet.IsAlive) continue;
                if (!IsSummonerPet(pet)) continue;
                if (HasOurBuff(pet)) continue;
                // ★ v0.2.1368：原来这里**跳过 Boss 自己那一侧的召唤物**（「这层 buff 是给玩家看的」）——
                //   用户要求敌方奥斯提 / 瓦皮也要有无瑕 ⇒ 这个跳过删掉。

                Creature applier = pet.PetOwner?.Creature ?? pet;
                await PowerCmd.Apply<Powers.PetDebuffImmunityPower>(ctx, pet, 1m, applier, null, false);
                Logger.Log($"[CharBoss] 「无瑕」：{pet.Name} 获得「不会受到负面效果影响」" +
                           "（Boss 战中的召唤物免疫 debuff）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 「无瑕」发放失败（不影响战斗）: " + e.Message);
        }
    }

    internal static string EntryOf(AbstractModel? model)
    {
        try { return model?.Id.Entry ?? "?"; } catch { return "?"; }
    }
}

/// <summary>
/// ① **不允许给宠物施加 debuff**。
///
/// 为什么切这个重载：`PowerCmd.Apply(ctx, PowerModel, Creature, decimal, Creature, CardModel, bool)`
/// 是**所有**上 power 路径的汇合点（反编译确认：泛型 `Apply&lt;T&gt;(ctx, target, …)` 最后都走到它），
/// 所以毒雾 / 弹跳药瓶 / 致命毒药 / 涂毒 / 尖啸 / 脆弱 / 易伤 全部一次覆盖，不用逐张牌打补丁。
/// 判据用 `GetTypeForAmount(amount)` ⇒ **负数力量**（直接扣力量那类）也算负面。
///
/// ⚠ `return false` 时必须给 `__result`，否则调用方 await 到 null 直接崩。
/// </summary>
[HarmonyPatch(typeof(PowerCmd), nameof(PowerCmd.Apply), new[]
{
    typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature),
    typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool),
})]
internal static class PetsDebuffBlockApplyPatch
{
    [HarmonyPrefix]
    public static bool Prefix(PowerModel power, Creature target, decimal amount, ref Task __result)
    {
        try
        {
            if (power == null || target == null) return true;
            if (!PetsDebuffGuard.IsProtected(target)) return true;

            bool debuff;
            try { debuff = power.GetTypeForAmount(amount) == PowerType.Debuff; }
            catch { debuff = false; }
            // 负数层数（直接扣力量/敏捷那类）同样算负面，即使 power 本身声明成 Buff
            if (!debuff && amount >= 0m) return true;

            __result = Task.CompletedTask;
            if (PetsDebuffGuard.Logs++ < 20)
                Logger.Log($"[CharBoss] 宠物免疫 debuff：跳过给 {target.Name} 施加 " +
                           $"{PetsDebuffGuard.EntryOf(power)} {amount:+0;-0}" +
                           "（瓦皮 / 奥斯提 不吃任何 debuff）");
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 宠物免疫 debuff 拦截失败，按原版执行: " + e.Message);
            return true;
        }
    }
}

/// <summary>
/// ② **清掉宠物身上已经存在的 debuff**，顺手**补发「无瑕」这层标记 buff**。
///
/// 时机选「玩家侧回合开始」：这是两端都会 await 的同步钩子（与「钻石头冠补格挡」同一类），
/// 在里面改战力不会造成分叉。扫的是 `Player.Pets` ——
/// 宠物**不在** `PlayerCreatures` / `CombatState.Creatures` 里（实测：奥斯提只出现在 `Player.Pets` 上）。
///
/// 补发那一步是 fire-and-forget（`PowerCmd.Apply` 是 async，Harmony 后置里没法 await）：
/// 它只是挂一层**不做任何事**的标记 power，两端跑同一个判据、同一批目标 ⇒ 不会影响任何数值结算。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterSideTurnStart),
              new[] { typeof(MegaCrit.Sts2.Core.Combat.ICombatState),
                      typeof(MegaCrit.Sts2.Core.Combat.CombatSide),
                      typeof(IReadOnlyList<Creature>) })]
internal static class PetsDebuffStripPatch
{
    [HarmonyPostfix]
    public static void Postfix(MegaCrit.Sts2.Core.Combat.ICombatState combatState,
                               MegaCrit.Sts2.Core.Combat.CombatSide side)
    {
        try
        {
            if (side != MegaCrit.Sts2.Core.Combat.CombatSide.Player) return;
            if (combatState == null) return;

            var owners = new List<Creature>();
            try { foreach (var c in combatState.PlayerCreatures) if (c != null) owners.Add(c); }
            catch { /* 忽略 */ }

            foreach (var owner in owners) StripPetsOf(owner);

            // 「无瑕」补发：战斗开始那一笔在 `BossHookBridge.FireCombatStart` 里 await 着发过，
            // 这里兜住**战斗中途才召唤出来**的（奥斯提复活 / 缚魂命匣、别的 mod 现召的）。
            try
            {
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    PetsDebuffGuard.GrantAsync(combatState, new ThrowingPlayerChoiceContext()));
            }
            catch { /* 忽略 */ }

            // ★ v0.2.1496：「护卫」同样在这里补发（战斗中途才召出来的我方瓦皮 / 奥斯提）。
            try
            {
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(
                    PetOrbGuard.GrantAsync(combatState, new ThrowingPlayerChoiceContext()));
            }
            catch { /* 忽略 */ }
        }
        catch { /* 绝不影响战斗 */ }
    }

    private static void StripPetsOf(Creature owner)
    {
        try
        {
            var pets = new List<Creature>();
            foreach (var pet in owner.Pets) if (pet != null) pets.Add(pet);
            foreach (var pet in pets) Strip(pet);
        }
        catch { /* 忽略 */ }
    }

    private static void Strip(Creature? pet)
    {
        try
        {
            if (pet == null || !pet.IsAlive || !PetsDebuffGuard.IsProtected(pet)) return;

            var bad = new List<PowerModel>();
            foreach (var slot in pet.Powers)
            {
                if (slot == null) continue;
                bool isDebuff;
                try { isDebuff = slot.Type == PowerType.Debuff; } catch { isDebuff = false; }
                if (isDebuff) bad.Add(slot);
            }
            foreach (var power in bad)
            {
                try { _ = PowerCmd.Remove(power); } catch { /* 忽略 */ }
                if (PetsDebuffGuard.Logs++ < 20)
                    Logger.Log($"[CharBoss] 宠物免疫 debuff：清掉 {pet.Name} 身上残留的 " +
                               $"{PetsDebuffGuard.EntryOf(power)}");
            }
        }
        catch { /* 忽略 */ }
    }
}
