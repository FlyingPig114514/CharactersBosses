using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx.Backgrounds;

namespace CharacterBosses.Patches;

/// <summary>
/// **轰击储进二阶段时，战斗房场景像原版仪式兽进二阶段那样变化**（用户 2026-12-16）。
///
/// ## 原版是怎么变的（反编译 `NCeremonialBeastBgVfx`，`.tmp/CeremonialBgVfx.cs`）
/// 仪式兽那间战斗房（`res://scenes/backgrounds/ceremonial_beast_boss/…`）里带一个
/// `SpineSprite` + 挂在它下面的 `NCeremonialBeastBgVfx`：
///   · `_Ready`：把父节点（那具 Spine）**藏起来**；
///   · 之后每次 `CombatStateChanged` 跑 `UpdateVfxAndMusic`：
///       - 场上**没有** `CeremonialBeast` ⇒ 写 `ceremonial_beast_progress=5` + `PlayFlowers()`；
///       - 有但它**还没进二阶段**（`IsInSecondPhase == false`）⇒ 保持隐藏、什么都不写；
///       - 进了二阶段 ⇒ **显示**那具 Spine，然后按血量挑动画：
///           `HP > 33%` ⇒ `PlayGlow()`（`glow_spawn` → `glow_idle`，背景泛光）；
///           `HP ≤ 33%` 且还活着 ⇒ `PlaySkulls()`（`skulls_spawn` → `glow_and_skulls_idle`，再加骷髅）；
///           已阵亡 ⇒ `PlayFlowers()`（`plants_spawn`，长花）。
///
/// ## 我们这边为什么不能直接用
/// 它第一步就 `FirstOrDefault(c => c.Monster is CeremonialBeast)` —— 轰击储是**我们的**储君
/// （`CharBossMonster`，`SpawnVariantKey == "REGENT_BOMBARD"`），不是原版那只，所以它**永远走「没有
/// 仪式兽」那条**：不显示 Spine、还会一直写 `ceremonial_beast_progress=5`（把音乐顶到死亡段落）。
///
/// ## 这个前缀做什么
/// 1. 场上**有**原版仪式兽 ⇒ 原样交给原版（那一场本来就是原版在管）；
/// 2. 场上**有**我们的轰击储 ⇒ 接管：
///      - 没醒（`BossOrbitalBombardPower.Awake == false`）⇒ 保持隐藏（和原版一阶段一样）；
///      - 醒了（二阶段）⇒ 显示 + 按血量播 `PlayGlow/PlaySkulls/PlayFlowers`，**与原版逐条对齐**；
///    ⚠ 这里**不写** `ceremonial_beast_progress` —— 那个参数由 `Core.BossBgm` 独家管
///      （`OnBombardWoke` 写 1、`DeathParamOf` 写 5、接管那一刻写 0），两边都写会打架；
/// 3. 其余情况 ⇒ 原样交给原版。
///
/// 另外提供 <see cref="RefreshNow"/>：`BossOrbitalBombardPower` 在「醒来」那一刻显式刷一次，
/// 不依赖 `CombatStateChanged` 那一拍（它未必正好在那一瞬间发）。
/// </summary>
[HarmonyPatch(typeof(NCeremonialBeastBgVfx), "UpdateVfxAndMusic")]
internal static class BombardPhase2ScenePatch
{
    private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;

    private static FieldInfo? _parentField;
    private static FieldInfo? _glowOnField;
    private static FieldInfo? _skullsOnField;
    private static MethodInfo? _playGlow;
    private static MethodInfo? _playSkulls;
    private static MethodInfo? _playFlowers;
    private static MethodInfo? _updateState;
    private static bool _resolved;

    private static int _logs;

    /// <summary>我们的轰击储那只怪（`SpawnVariantKey == "REGENT_BOMBARD"`）。</summary>
    private static Creature? FindBombard(CombatState? combat)
    {
        if (combat == null) return null;
        try
        {
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is Monsters.CharBossMonster cb
                    && string.Equals(cb.SpawnVariantKey, "REGENT_BOMBARD", StringComparison.Ordinal))
                {
                    return c;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static bool HasVanillaCeremonialBeast(CombatState? combat)
    {
        if (combat == null) return false;
        try
        {
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is CeremonialBeast) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        try
        {
            var t = typeof(NCeremonialBeastBgVfx);
            _parentField = t.GetField("_parent", Priv);
            _glowOnField = t.GetField("_isGlowOn", Priv);
            _skullsOnField = t.GetField("_areSkullsOn", Priv);
            _playGlow = t.GetMethod("PlayGlow", Priv);
            _playSkulls = t.GetMethod("PlaySkulls", Priv);
            _playFlowers = t.GetMethod("PlayFlowers", Priv);
            _updateState = t.GetMethod("UpdateState", Priv);
            if (_parentField == null || _playGlow == null || _playSkulls == null || _playFlowers == null)
            {
                Logger.Log("[CharBoss] 轰击储二阶段场景：⚠ 反射不到 NCeremonialBeastBgVfx 的私有成员 ⇒ 这套不生效" +
                           $"（parent={_parentField != null} glow={_playGlow != null} skulls={_playSkulls != null} " +
                           $"flowers={_playFlowers != null}）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 轰击储二阶段场景：反射失败: " + e.Message); }
    }

    [HarmonyPrefix]
    public static bool Prefix(NCeremonialBeastBgVfx __instance, CombatState? combatState)
    {
        try
        {
            if (combatState == null) return true;
            if (HasVanillaCeremonialBeast(combatState)) return true;      // 原版那一场：原样走
            var boss = FindBombard(combatState);
            if (boss == null) return true;                                // 不是轰击储这场：原样走

            Resolve();
            var parent = _parentField?.GetValue(__instance) as Node2D;
            if (parent == null) return true;

            bool phase2 = Powers.BossOrbitalBombardPower.Awake;
            if (!phase2)
            {
                if (parent.Visible)
                {
                    parent.Visible = false;
                    if (_logs++ < 12) Logger.Log("[CharBoss] 轰击储二阶段场景：还没醒（一阶段）⇒ 背景特效保持隐藏");
                }
                return false;                                             // 跳过原版（它会当成「没有仪式兽」）
            }

            parent.Visible = true;
            string what;
            decimal hp = boss.CurrentHp, max = boss.MaxHp;
            if (max > 0 && hp > max * 0.33m)
            {
                _playGlow!.Invoke(__instance, null);
                what = "泛光（glow_spawn → glow_idle，HP > 33%）";
            }
            else if (boss.IsAlive)
            {
                _playSkulls!.Invoke(__instance, null);
                what = "泛光 + 骷髅（skulls_spawn → glow_and_skulls_idle，HP ≤ 33%）";
            }
            else
            {
                _playFlowers!.Invoke(__instance, null);
                what = "长花（plants_spawn，已阵亡）";
            }
            if (_logs++ < 12)
            {
                Logger.Log($"[CharBoss] 轰击储二阶段场景：**已进二阶段** ⇒ 显示背景特效并播「{what}」" +
                           $"（HP {hp:0}/{max:0}；照原版 `NCeremonialBeastBgVfx` 那一套）");
            }
            return false;                                                 // 跳过原版那一整段
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 轰击储二阶段场景：前缀异常（交回原版）: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// 「醒来」那一刻显式刷一次（`BossOrbitalBombardPower` 里调）：在场景树里找到那具
    /// `NCeremonialBeastBgVfx`，直接喊它跑一遍 `UpdateState(战斗状态)`。
    /// 不依赖 `CombatStateChanged` 那一拍 —— 它未必正好在醒来那一瞬间发。
    /// </summary>
    internal static void RefreshNow()
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            var room = NCombatRoom.Instance;
            if (combat == null || room == null) return;
            Resolve();
            if (_updateState == null) return;
            var vfx = FindVfx(room);
            if (vfx == null)
            {
                if (_logs++ < 12) Logger.Log("[CharBoss] 轰击储二阶段场景：这一间房里没找到 NCeremonialBeastBgVfx 节点" +
                                            "（战斗房背景不是仪式兽那一间？）⇒ 只能等状态变化时那一拍");
                return;
            }
            _updateState.Invoke(vfx, new object?[] { combat });
        }
        catch (Exception e) { Logger.Log("[CharBoss] 轰击储二阶段场景：显式刷新失败: " + e.Message); }
    }

    private static NCeremonialBeastBgVfx? FindVfx(Node node)
    {
        try
        {
            if (node is NCeremonialBeastBgVfx hit) return hit;
            foreach (var child in node.GetChildren())
            {
                var found = FindVfx(child);
                if (found != null) return found;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
}
