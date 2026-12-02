using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Core;

/// <summary>
/// **崩坠（Downfall）地精小队**的兼容小工具（用户 2026-12-02）。
///
/// 为什么需要：地精小队在崩坠里的实现是「**一个真战斗生物 + 一堆只登记成宠物的替身**」
/// （反编译 `GremlinsCmd.AddGremlin`：`CombatState.CreateCreature(…, CombatSide.Player, null)`
/// → `PetOwner = player` → `PlayerCombatState.AddPetInternal(…)` → `NCombatRoom.AddCreature(…)`，
/// **从不调用** `CombatState.AddCreature` ⇒ 不进 `_allies`，因此群攻/随机选靶永远看不到它们，
/// 见 `docs/plans/changelog-history.md` 里 v0.2.1040 那条）。
///
/// 战斗里真正的「玩家生物」只有 <c>player.Creature</c>，它的 HP 就是**当前上场那只地精**的：
/// 换人时 `active.SetCurrentHpInternal(player.Creature.CurrentHp)` 把血量存回旧地精、
/// `GremlinsRunModel.SetPlayerHp(player.Creature, 新地精的 HP)` 换到新地精。
///
/// ⚠ 崩坠有两套发行（改版整包 / 官方版拆包），所以这里一律走
/// <see cref="ModTypeFinder"/>（先全名、再简单名+命名空间），不写死程序集。
/// </summary>
internal static class DownfallGremlinCompat
{
    private const string GremlinsCharacterFullName = "Gremlins.GremlinsCode.Core.Gremlins";
    private const string GremlinsMonsterFullName = "Gremlins.GremlinsCode.Core.GremlinsMonsterModel";

    private static bool _charLooked;
    private static Type? _charType;

    private static bool _monsterLooked;
    private static Type? _monsterType;

    private static int _logs;

    /// <summary>崩坠「地精小队」角色模型类型（没装崩坠时为 null）。</summary>
    internal static Type? GremlinsCharacterType
    {
        get
        {
            if (_charLooked) return _charType;
            _charLooked = true;
            try
            {
                // 先看崩坠到底装了没：装都没装就别让 ModTypeFinder 去扫全部程序集的全部类型
                // （它的退化路径是 `assembly.GetTypes()`，第一次调用会明显卡一下）。
                if (!DownfallLoaded)
                {
                    Logger.Log("[CharBoss] 崩坠兼容：没检测到崩坠程序集 ⇒ 地精小队适配不启用");
                    return null;
                }
                _charType = ModTypeFinder.Find(GremlinsCharacterFullName, "Gremlins");
                if (_charType != null)
                    Logger.Log($"[CharBoss] 崩坠兼容：地精小队角色模型 = {_charType.FullName}");
                else
                    Logger.Log("[CharBoss] 崩坠兼容：装了崩坠但没找到地精小队角色类型（版本不同？）⇒ 适配不启用");
            }
            catch (Exception e) { Logger.Log("[CharBoss] 崩坠兼容：找地精小队角色类型失败: " + e.Message); }
            return _charType;
        }
    }

    /// <summary>已加载的程序集里有没有崩坠（改版 `Downfall.dll` / 官方版拆包都叫 Downfall）。</summary>
    private static bool DownfallLoaded
    {
        get
        {
            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string? name;
                    try { name = assembly.GetName().Name; } catch { continue; }
                    if (name != null && name.IndexOf("Downfall", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            catch { /* 忽略 */ }
            return false;
        }
    }

    /// <summary>崩坠「地精」怪物模型基类（每只地精都是一个 `GremlinsMonsterModel`）。</summary>
    internal static Type? GremlinsMonsterType
    {
        get
        {
            if (_monsterLooked) return _monsterType;
            _monsterLooked = true;
            try { _monsterType = ModTypeFinder.Find(GremlinsMonsterFullName, "Gremlins"); }
            catch (Exception e) { Logger.Log("[CharBoss] 崩坠兼容：找地精怪物基类失败: " + e.Message); }
            return _monsterType;
        }
    }

    /// <summary>这个**角色模型**是不是崩坠的地精小队（死亡提示里代词要用复数「它们」）。</summary>
    internal static bool IsGremlinCharacter(MegaCrit.Sts2.Core.Models.CharacterModel? character)
    {
        try
        {
            if (character == null) return false;
            var type = GremlinsCharacterType;
            if (type != null && type.IsInstanceOfType(character)) return true;
            string full = character.GetType().FullName ?? string.Empty;
            return full.IndexOf("Gremlins", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }
    /// <summary>这只生物是不是「玩地精小队的**真人玩家**」的战斗生物（不是宠物、不是 Boss）。</summary>
    internal static bool IsGremlinPlayerCreature(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            if (creature.Monster != null) return false;      // 影子玩家 Boss / 怪物都不算
            if (creature.Player == null) return false;
            if (creature.IsPet) return false;
            var type = GremlinsCharacterType;
            if (type == null) return false;
            var character = creature.Player.Character;
            return character != null && type.IsInstanceOfType(character);
        }
        catch { return false; }
    }

    /// <summary>地精名册里的一格。</summary>
    internal sealed class GremlinSlot
    {
        public string Name = "?";
        public int Hp;
        public int MaxHp;
    }

    private static bool _runModelLooked;
    private static System.Reflection.MethodInfo? _getState;
    private static System.Reflection.PropertyInfo? _benchProp;
    private static int _benchLogs;

    /// <summary>
    /// 这位玩家的**替补席名册**，顺序 = 崩坠的换人顺序（`GremlinState.Bench` = `_rotation.Skip(1)`，
    /// 第一个就是「当前这只死了之后会顶上来的那只」）。
    ///
    /// 反编译 `GremlinsCmd.KillGremlin`：`state.Kill(死的那只)` 把它从 `_gremlins`/`_rotation` 里摘掉，
    /// 然后 `ApplySwap(ctx, player, state, state.Active, Death)` —— 此时 `state.Active` 已经是
    /// `_rotation.First`（也就是原来 Bench 的第一只）⇒ **替补是按 Bench 顺序依次上场的**。
    ///
    /// 不是地精玩家 / 没装崩坠 / 反射失败 ⇒ 返回空表（调用方按「没有换人链」处理）。
    /// </summary>
    internal static List<GremlinSlot> BenchOf(Player? player)
    {
        var slots = new List<GremlinSlot>();
        try
        {
            if (player == null) return slots;
            if (GremlinsCharacterType == null) return slots;

            if (!_runModelLooked)
            {
                _runModelLooked = true;
                try
                {
                    var runModel = ModTypeFinder.Find("Gremlins.GremlinsCode.Core.GremlinsRunModel", "Gremlins");
                    _getState = runModel?.GetMethod("GetState",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                        null, new[] { typeof(Player) }, null);
                    var stateType = _getState?.ReturnType;
                    _benchProp = stateType?.GetProperty("Bench",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (_getState == null || _benchProp == null)
                        Logger.Log("[CharBoss] 崩坠兼容：没找到 GremlinsRunModel.GetState / GremlinState.Bench " +
                                   "⇒ 回响斩击的换人链不参与预测");
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 崩坠兼容：解析地精名册接口失败: " + e.Message);
                }
            }
            if (_getState == null || _benchProp == null) return slots;

            var state = _getState.Invoke(null, new object?[] { player });
            if (state == null) return slots;

            if (_benchProp.GetValue(state) is not System.Collections.IEnumerable bench) return slots;
            foreach (var item in bench)
            {
                if (item is not Creature creature) continue;
                var slot = new GremlinSlot
                {
                    Name = SafeName(creature),
                    Hp = SafeHp(creature),
                    MaxHp = SafeMaxHp(creature),
                };
                if (slot.Hp <= 0) continue;          // 已经躺下的不参与
                slots.Add(slot);
            }

            if (_benchLogs++ < 20)
            {
                var parts = new List<string>();
                foreach (var s in slots) parts.Add($"{s.Name}({s.Hp}/{s.MaxHp})");
                Logger.Log($"[CharBoss] 崩坠兼容：地精替补席 = [{string.Join(" → ", parts)}]" +
                           (slots.Count == 0 ? "（没有替补，这只死了就是真死）" : "（按这个顺序依次上场）"));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 崩坠兼容：读地精替补席失败: " + e.Message);
        }
        return slots;
    }

    private static string SafeName(Creature c)
    {
        try { return c.Name ?? "?"; } catch { return "?"; }
    }

    private static int SafeHp(Creature c)
    {
        try { return c.CurrentHp; } catch { return 0; }
    }

    private static int SafeMaxHp(Creature c)
    {
        try { return c.MaxHp; } catch { return 0; }
    }

    /// <summary>这位玩家的宠物里，还有几只**活着**的地精（= 替补席）。</summary>
    internal static int LivingGremlinPets(Player? player)
    {
        try
        {
            var creature = player?.Creature;
            var monsterType = GremlinsMonsterType;
            if (creature == null || monsterType == null) return 0;

            int count = 0;
            foreach (var pet in creature.Pets)
            {
                if (pet == null || pet.Monster == null) continue;
                if (!monsterType.IsInstanceOfType(pet.Monster)) continue;
                if (pet.CurrentHp <= 0) continue;            // 已经躺下的那只不算
                count++;
            }
            return count;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 把这位玩家（和他的地精替补）身上的**全部灾厄**（<see cref="DoomPower"/>）清掉。
    ///
    /// 用在「某只地精**死于灾厄**」之后：灾厄是挂在 <c>player.Creature</c> 上的能力，
    /// 崩坠换人时只搬 HP（`SetPlayerHp`）不搬/不清能力 ⇒ 不处理的话下一只地精回合结束会**接着死**。
    /// 返清除掉的层数合计（0 = 本来就没什么可清）。
    /// </summary>
    internal static async Task<int> ClearDoomAsync(Player? player)
    {
        if (player == null) return 0;

        var targets = new List<Creature>();
        try
        {
            var creature = player.Creature;
            if (creature != null)
            {
                targets.Add(creature);
                foreach (var pet in creature.Pets) if (pet != null) targets.Add(pet);
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 崩坠兼容：取地精小队生物失败: " + e.Message); }

        int cleared = 0;
        foreach (var target in targets)
        {
            try
            {
                var doom = target.GetPower<DoomPower>();
                if (doom == null) continue;

                decimal amount = 0m;
                try { amount = doom.Amount; } catch { /* 忽略 */ }
                await PowerCmd.Remove(doom);
                cleared += (int)amount;
                Logger.Log($"[CharBoss] 崩坠兼容：地精死于灾厄 ⇒ 清掉 {target.Name} 身上的 {amount} 层灾厄" +
                           $"（不然后面的地精会一只接一只地死）");
            }
            catch (Exception e)
            {
                Logger.Log($"[CharBoss] 崩坠兼容：清灾厄失败（{target.Name}）: " + e.Message);
            }
        }

        if (cleared > 0 && _logs++ < 12)
        {
            Logger.Log($"[CharBoss] 崩坠兼容：本次共清掉 {cleared} 层灾厄（地精小队还剩 {LivingGremlinPets(player)} 只替补）");
        }
        return cleared;
    }
}
