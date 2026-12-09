using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗蛐蛐：指定某只角色 Boss 在竞技场里「专打哪一只原版怪」**（用户 2026-12-09 #1：
/// 「愤怒战会锁定**同族神官**」）。
///
/// 竞技场里没有真人玩家，普通的「跟踪锁定」锁的是玩家（看客）⇒ 这套指定目标就是给
/// **单体攻击 / 单体特殊效果**用的方向标：
///   · `Patches/ColosseumArenaTargetingPatch` 的对手解析（`ArenaCompat.OpponentOf`）之后，
///     `BossPlanner.ChooseTarget` 会先问 <see cref="Get"/>；
///   · 目标死了/离场就自动作废，回到「对面第一只」的默认逻辑。
///
/// 目前登记的规则（都在 <see cref="AutoFocus"/> 里，按需再加）：
///   · **愤怒战（`IRONCLAD_ANGER`）**：优先锁 `KinPriest`（同族神官），没有就锁 `KinFollower`
///     （同族小队 `TheKinBoss` 的另外两种是 CalcifiedCultist / DampCultist，按出现顺序兜底）。
/// </summary>
internal static class ArenaFocus
{
    private static readonly Dictionary<Creature, Creature> Focused = new();

    /// <summary>
    /// 「最近一次扫描」的节流时间戳（按 Boss）：<see cref="AutoFocus"/> 会被
    /// `BossLockOn.TargetFor` 这种**很热**的调用路径反复问到，而候选列表只在开战时变
    /// ⇒ 200ms 内不重复扫场（没锁成功的也照样返回 null，只是这张不扫）。
    /// </summary>
    private static readonly Dictionary<Creature, long> LastScanMs = new();

    /// <summary>换战斗时清空（由 `BossUiSession.Reset` 调）。</summary>
    internal static void Clear()
    {
        try { Focused.Clear(); LastScanMs.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>这只 Boss 现在专打谁（死了/离场就自动清掉并返回 null）。</summary>
    internal static Creature? Get(CharBossMonster? boss)
    {
        try
        {
            var self = boss?.Creature;
            if (self == null) return null;
            if (!Focused.TryGetValue(self, out var target)) return null;
            if (target == null || target.IsDead || !target.IsAlive)
            {
                Focused.Remove(self);
                return null;
            }
            return target;
        }
        catch { return null; }
    }

    /// <summary>显式指定（一般由 <see cref="AutoFocus"/> 调用）。</summary>
    internal static void Set(CharBossMonster? boss, Creature? target)
    {
        try
        {
            var self = boss?.Creature;
            if (self == null) return;
            if (target == null) { Focused.Remove(self); return; }
            Focused[self] = target;
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 按「角色 Boss × 场上原版怪」的规则自动挑一只专打目标；已有有效目标就直接沿用。
    /// 只在竞技场里调用（`ArenaCompat.NoRealPlayers`）。
    /// </summary>
    internal static Creature? AutoFocus(CharBossMonster? boss)
    {
        try
        {
            var existing = Get(boss);
            if (existing != null) return existing;

            var self = boss?.Creature;
            var combat = boss?.CombatState;
            if (self == null || combat == null) return null;

            // 节流：200ms 内不重复扫场（这个入口会被很热的 `TargetFor` 反复调用）
            long now = Environment.TickCount64;
            if (LastScanMs.TryGetValue(self, out long last) && now - last < 200) return null;
            LastScanMs[self] = now;

            string key = "";
            try { key = boss!.Def.Key ?? ""; } catch { key = ""; }

            // 候选：场上活着的、原版怪物（不含我们自己、不含宠物）
            var candidates = new List<Creature>();
            foreach (var c in combat.Creatures)
            {
                if (c == null || c.IsDead || !c.IsAlive) continue;
                if (ReferenceEquals(c, self)) continue;
                if (c.Monster == null) continue;
                if (c.Monster is CharBossMonster) continue;       // 我们的 Boss 不在这里挑
                try { if (c.PetOwner != null) continue; } catch { /* 忽略 */ }
                candidates.Add(c);
            }
            if (candidates.Count == 0) return null;
            candidates.Sort((a, b) => (a.CombatId ?? 0u).CompareTo(b.CombatId ?? 0u));

            Creature? picked = null;
            if (key == "IRONCLAD_ANGER")
            {
                // 用户 #1：「愤怒战会锁定**同族神官**」。
                picked = FirstByType(candidates, "KinPriest")
                         ?? FirstByType(candidates, "KinFollower")
                         ?? candidates[0];
            }
            else if (key == "DEFECT_RAINBOW")
            {
                // ★ v0.2.1164（用户 2026-12-09 #9「彩虹机 vs 帝皇蟹」）：
                //   「彩虹机会锁定**火箭**。火箭死亡后锁定**碾碎爪**」。
                //   帝皇蟹 `KaiserCrabBoss` 的两个部件就是 `Rocket`（火箭）与 `Crusher`（碾碎爪）。
                picked = FirstByType(candidates, "Rocket")
                         ?? FirstByType(candidates, "Crusher")
                         ?? candidates[0];
            }

            if (picked != null)
            {
                Focused[self] = picked;
                Logger.Log($"[CharBoss] 竞技场专打目标：{key} ⇒ {SafeName(picked)}");
            }
            return picked;
        }
        catch { return null; }
    }

    private static Creature? FirstByType(List<Creature> list, string typeName)
    {
        foreach (var c in list)
        {
            try
            {
                var t = c.Monster?.GetType().Name ?? "";
                if (string.Equals(t, typeName, StringComparison.Ordinal)) return c;
            }
            catch { /* 下一只 */ }
        }
        return null;
    }

    private static string SafeName(Creature? c)
    {
        try { return c?.Name ?? "?"; } catch { return "?"; }
    }
}
