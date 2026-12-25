using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;
namespace CharacterBosses.Patches;

/// <summary>
/// **不同步发生那一刻，把我们自己的状态打进 `mod_log.txt`**（用户 2026-10-29 第二次反馈「有不同步」）。
///
/// ## 为什么要这个
/// `godot.log` 里原版的 `State divergence detected!` 只会给两个**校验和数字**，
/// 另一侧的 `LOCAL STATE DUMP` **只在本机日志里**（我们拿到的 `godot (4).log` 是房主的，
/// 看不到客人 7656119… 的 dump）⇒ 无法逐项对比是哪一份状态不一样。
///
/// 所以这里挂在原版 `ChecksumTracker.LogStateDivergence`（**房主和客人都会走到**）上，
/// 打一行「我们关心的状态」摘要：
///   · 每名真人玩家（按 `NetId` 排序）身上的**锁定图标实例数**、以及每份的施加者（Boss 标识）；
///   · 每只我们的 Boss 的关键 power 层数（袖里乾坤 / 群情激奋 / 偏差认知 / 共鸣 / 带毒刺击 /
///     原始力量 / 命运同担…）+ HP/格挡；
///   · 我们算出来的锁定分配表。
///
/// 两边各自发一份 `mod_log.txt`，把这些行放在一起比，就能立刻看出是哪一项不一样
/// （**锁定图标**最可疑：它是唯一被我们反复 apply/remove 的同步 power）。
/// </summary>
[HarmonyPatch]
internal static class DivergenceStateProbe
{
    private static int _logged;

    /// <summary>
    /// ★★★ v0.2.1632：几条常用随机数流的**计数器**（`RunRngSet` 上那几个属性，反射读 `_counter`）。
    /// 两端这一行必须逐字一致；不一致的那一条就是「谁的随机数多滚了一次」——
    /// 2026-12-25 20:29 那次不同步的真凶（`CombatTargets` 83 vs 82）本来就能在这一行直接看出来。
    /// </summary>
    private static string DescribeRngCounters()
    {
        try
        {
            var rngs = MultiBossPlan.RunStateOrNull()?.Rng;
            if (rngs == null) return string.Empty;
            var parts = new List<string>();
            foreach (var name in new[]
                     { "CombatTargets", "Shuffle", "CombatCardSelection", "CombatCardGeneration",
                       "MonsterAi", "CombatEnergyCosts" })
            {
                object? rng = null;
                try
                {
                    var p = rngs.GetType().GetProperty(name);
                    if (p != null) rng = p.GetValue(rngs);
                }
                catch { rng = null; }
                if (rng == null) continue;
                int c = -1;
                try { c = Patches.AutoPlayTargetRngParity.Counter(rng); } catch { c = -1; }
                parts.Add($"{name}={c}");
            }
            return string.Join(" ", parts);
        }
        catch { return string.Empty; }
    }

    /// <summary>目标方法（私有）：`ChecksumTracker.LogStateDivergence(TrackedChecksum, StateDivergenceMessage, ulong, int)`。</summary>
    private static MethodBase? Target()
    {
        try
        {
            var t = AccessTools.TypeByName("MegaCrit.Sts2.Core.Multiplayer.Game.ChecksumTracker");
            if (t == null) return null;
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (m.Name == "LogStateDivergence") return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static bool Prepare() => Target() != null;

    private static MethodBase? TargetMethod() => Target();

    [HarmonyPrefix]
    public static void Prefix(object[] __args)
    {
        try
        {
            if (_logged++ > 12) return;
            Dump("检测到不同步", DescribeGameContext(__args));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 不同步状态摘要失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 把原版 `LogStateDivergence` 收到的参数（`TrackedChecksum` / `StateDivergenceMessage` / 客户端 id / 校验和 id）
    /// 拼成一行：**这条就是「哪一侧、哪个校验点、两个数字各是多少」**。
    ///
    /// ★ v0.2.946（用户 2026-11-25 联机两次不同步）：以前摘要里没有这一行，
    /// 只知道「不同步了」，不知道是**哪个上下文**（`After player turn start` / 某张牌结算完…）分叉的
    /// —— 而原版的 `Local:`/`Remote:` 只写在 `godot.log` 里，玩家往往只发 `mod_log`。
    /// </summary>
    private static string DescribeGameContext(object[]? args)
    {
        try
        {
            if (args == null || args.Length == 0) return string.Empty;
            var parts = new List<string>();
            foreach (var a in args)
            {
                string s;
                try { s = a?.ToString() ?? "null"; } catch { s = "?"; }
                if (string.IsNullOrWhiteSpace(s) || s == "null") continue;
                if (s.Length > 500) s = s.Substring(0, 500) + "…";
                parts.Add(s);
            }
            return parts.Count == 0 ? string.Empty : string.Join(" | ", parts);
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// **回合快照环形缓冲**（v0.2.448）。
    ///
    /// 为什么要加：RitsuLib 的诊断包只能给出「不同步那一刻」的一张对照表，
    /// 而真正要查的是「**从哪一回合开始不一样**」。有了这条时间线，一份 `mod_log.txt`
    /// 就能看出第一次偏离发生在哪一侧的哪一回合（两端的快照行按时间对齐逐字比对即可）。
    ///
    /// ⚠ 只**读**状态、绝不改状态 —— 写在帧回调里改状态正是历史上几次联机不同步的根因
    /// （见 `ShadowDiamondDiademOncePatch` 的注释）。
    /// </summary>
    private static readonly List<string> History = new();

    private const int HistoryCap = 40;

    /// <summary>上一次记快照时的 CombatState（引用变了 = 换了战斗 ⇒ 清空环）。</summary>
    private static ICombatState? _lastCombat;

    /// <summary>`ICombatState.Creatures` 的反射缓存（接口里没有这个成员）。</summary>
    private static PropertyInfo? _creaturesProp;

    /// <summary>一个**两端都会被 await 的同步时点**：某一方回合开始（含「敌方回合结束之后」）。</summary>
    internal static void RecordSnapshot(ICombatState? combatState, CombatSide side)
    {
        try
        {
            if (combatState == null) return;

            // ★ v0.2.464（2026-11-07，玩家上报的那条不同步摘要）：`History` 是**跨战斗**累积的静态环，
            //   所以摘要里最先出现的 `#1 轮次 1` / `#2 轮次 2` 其实是**上一场**（例如 Boss 前的精英战）
            //   的快照 —— 真正要看的那几个回合被挤到后面，再被字数上限切掉 ⇒ 报告等于没用。
            //   现在引用一换（＝换了一场战斗）就把环清掉，摘要里的快照必然属于本场。
            try
            {
                if (!ReferenceEquals(_lastCombat, combatState))
                {
                    _lastCombat = combatState;
                    lock (History) History.Clear();
                }
            }
            catch { /* 忽略 */ }

            var sb = new StringBuilder();
            sb.Append($"轮次 {combatState.RoundNumber} 侧={side}");
            // ★ v0.2.1003（玩家 2026-11-28 的 4 人恐惧模式不同步报告）：把**本幕支配**也写进每一行快照。
            //   原因：普通战斗里敌人身上的 power 全由「本幕支配」决定（战士=恶魔形态 / 猎人=−1力量+1虚弱 /
            //   观者=虔信真言 / 骨=费用+1 / 机=人工制品…）。两端只要对「本幕该是哪个支配」有一丝分歧，
            //   **整幕每一场普通战斗**的第一个校验和就分叉 —— 而以前的快照只有生物 + power，
            //   看不出到底是支配不一样还是别的不一样。现在两份日志对齐到同一行就能一眼看出。
            sb.Append($" 支配={DominionEntry(combatState)}");
            sb.Append(" |");

            // ── 怪物（含我们的 Boss）──
            foreach (var creature in combatState.Enemies)
            {
                if (creature == null) continue;
                string name = SafeEntry(creature.Monster) ?? SafeCharacterName(creature) ?? "?";
                // ★ v0.2.1168：带上 `CombatId`（两端必须一致；它也是原版校验和的一部分）
                sb.Append($" E:{name}#{SafeCombatId(creature)}={creature.CurrentHp}/{creature.MaxHp}+{creature.Block}");
                AppendPowers(creature, sb);
            }

            // ── 真人玩家（按 NetId 排序 ⇒ 两端顺序一致）──
            var players = BossLockOn.RealPlayers(combatState);
            players.Sort((a, b) =>
            {
                ulong na = 0, nb = 0;
                try { na = a?.NetId ?? 0; } catch { }
                try { nb = b?.NetId ?? 0; } catch { }
                return na.CompareTo(nb);
            });
            foreach (var p in players)
            {
                var creature = p?.Creature;
                if (creature == null) continue;
                sb.Append($" P:{SafeNetId(p)}#{SafeCombatId(creature)}={creature.CurrentHp}/{creature.MaxHp}+{creature.Block}");
                AppendPowers(creature, sb);

                // ★ v0.2.1168（2026-12-09 华丽猎不同步）：遗物清单**以前完全没 dump**，而遗物状态同样进
                //   原版校验和。≤10 件直接列条目，更多就只打「件数 + 顺序指纹」免得把快照行撑爆。
                try
                {
                    var relics = p?.Relics;
                    if (relics != null && relics.Count > 0)
                    {
                        var rs = new List<string>(relics.Count);
                        for (int i = 0; i < relics.Count; i++)
                        {
                            string e2;
                            try { e2 = relics[i]?.Id?.Entry ?? ""; } catch { e2 = "?"; }
                            rs.Add(e2);
                        }
                        sb.Append("|遗物:").Append(rs.Count).Append(':');
                        sb.Append(rs.Count <= 10 ? string.Join(",", rs) : Fnv1a(string.Join(",", rs)));
                    }
                }
                catch { /* 忽略 */ }
            }

            // ★ v0.2.1168：**全体生物清单**（含宠物/召唤物）+ RNG 摘要（都会进校验和、但以前没 dump）
            sb.Append(" | 全体:").Append(CreatureOrderDigest(combatState));
            sb.Append(" 随机:").Append(RngDigest(combatState));

            lock (History)
            {
                History.Add(sb.ToString());
                while (History.Count > HistoryCap) History.RemoveAt(0);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合快照失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// 本幕的**恐惧模式支配**（`RunState.Dominion`）条目名；没有就写 `无`。
    ///
    /// 为什么快照里必须带它（v0.2.1003）：普通战斗里敌人身上的 power 全由支配决定
    /// （战士=恶魔形态 / 猎人=−1 力量+1 虚弱 / 观者=虔信真言 / 骨=费用+1 / 机=人工制品…）。
    /// 两端只要对「本幕该是哪个支配」有分歧，**整幕每一场普通战斗**的第一个校验和就会分叉
    /// （v0.2.780 / v0.2.783 / v0.2.803 一路都在治这个）。带上它以后，把两份 `mod_log.txt` 的快照行
    /// 并排一放，就能一眼排除或锁定这一类。
    /// </summary>
    private static string DominionEntry(MegaCrit.Sts2.Core.Combat.ICombatState? combatState = null)
    {
#if STS2_113
        try
        {
            var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
            var dominion = run?.Dominion;
            string runText = dominion == null ? "无" : (SafeEntry(dominion) ?? dominion.GetType().Name);

            // ★ v0.2.1060（玩家 2026-12-02 的两份不同步报告）：**两份都打出来**。
            //   战斗里挂 power 用的是 `CombatState.Dominion` 那一份，而 `RunState.Dominion` 是另一份；
            //   以前只打 RunState 那份，于是「客人端 `CombatState` 还留着支配」这种情况看不出来。
            //   两个值都写上，两份日志对齐到同一行就能立刻定位是哪一份不一样。
            string combatText = "?";
            try
            {
                // ⚠ `Dominion` 挂在具体类型 `CombatState` 上，`ICombatState` 接口里没有 ⇒ 先转一次。
                var concrete = combatState as MegaCrit.Sts2.Core.Combat.CombatState;
                var d = concrete?.Dominion;
                combatText = d == null ? "无" : (SafeEntry(d) ?? d.GetType().Name);
            }
            catch { combatText = "?"; }

            return $"{runText}|战斗:{combatText}";
        }
        catch { return "?"; }
#else
        return "无（该版本没有恐惧模式）";   // 0.111 没有 Dread/Dominion ⇒ 快照里恒为这一串
#endif
    }

    /// <summary>把这只生物身上的 power 都写进快照（`名称:层数`，**按名字排序**保证两端逐字一致）。</summary>
    private static void AppendPowers(Creature creature, StringBuilder sb)    {
        try
        {
            var parts = new List<string>();
            var raw = new List<string>();
            foreach (var slot in creature.Powers)
            {
                if (slot == null) continue;
                string entry;
                decimal amount;
                try { entry = slot.Id.Entry; } catch { continue; }
                try { amount = slot.Amount; } catch { amount = 0m; }
                string text = $"{entry}:{amount}";
                parts.Add(text);
                raw.Add(text);          // ★ v0.2.1168：**原顺序**（排序前）
            }
            if (parts.Count == 0) return;
            parts.Sort(StringComparer.Ordinal);
            sb.Append('[').Append(string.Join(",", parts)).Append(']');

            // ★ v0.2.1168（2026-12-09 华丽猎不同步）：**排序会藏掉顺序差异**，而原版校验和很可能按列表
            //   顺序算。原顺序和排序结果不一样时才补一段 `|O:[…]`（原顺序）——两端这一段的差异就是顺序分叉。
            if (parts.Count > 1)
            {
                string sortedText = string.Join(",", parts);
                string rawText = string.Join(",", raw);
                if (!string.Equals(sortedText, rawText, StringComparison.Ordinal))
                    sb.Append("|O:[").Append(rawText).Append(']');
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>生物的稳定 id（`Creature.CombatId`，两端必须一致；拿不到写 `-`）。</summary>
    private static string SafeCombatId(Creature creature)
    {
        try { return creature.CombatId?.ToString() ?? "-"; } catch { return "?"; }
    }

    /// <summary>
    /// **全体生物的完整清单**（`ICombatState.Creatures` 的登记顺序，每只 `CombatId:名称=HP/Max+格挡`）。
    ///
    /// ★ v0.2.1168（2026-12-09 华丽猎不同步）：以前快照只按「敌人列表 + 玩家 NetId」分区输出，
    /// **宠物/召唤物根本没打**（`CombatState.Enemies` 里没有玩家的瓦皮/奥斯提，真人玩家那条又只看本人）
    /// —— 而玩家 `godot.log` 里 `LOCAL/REMOTE STATE DUMP` 逐字对比后，这次真正的分叉恰恰是
    /// 「瓦皮 23/30 vs 30/30、静默猎手格挡 0 vs 3、隐士格挡 65 vs 72」，全在我们没打的那些生物上。
    /// 所以这里按 `Creatures` **原顺序**把每只生物的 id + 名称 + HP/格挡全列出来（宠物也算）。
    /// 接口里没有 `Creatures`，按具体类型反射一次（拿到就缓存）。
    /// </summary>
    private static string CreatureOrderDigest(ICombatState combatState)
    {
        try
        {
            var prop = _creaturesProp;
            if (prop == null)
            {
                prop = combatState.GetType().GetProperty("Creatures",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                _creaturesProp = prop;
            }
            var list = prop?.GetValue(combatState) as System.Collections.IEnumerable;
            if (list == null) return "?";

            var parts = new List<string>();
            foreach (var o in list)
            {
                if (o is not Creature c) { parts.Add("?"); continue; }
                if (parts.Count >= 24) { parts.Add("…"); break; }
                string nm = SafeEntry(c.Monster) ?? SafeCharacterName(c) ?? "?";
                string hp, block;
                try { hp = $"{c.CurrentHp}/{c.MaxHp}"; } catch { hp = "?"; }
                try { block = c.Block.ToString(); } catch { block = "?"; }
                parts.Add($"{SafeCombatId(c)}:{nm}={hp}+{block}");
            }
            return parts.Count == 0 ? "空" : string.Join(" ", parts);
        }
        catch { return "?"; }
    }

    /// <summary>32 位 FNV-1a（只为「两端比一下是不是同一份清单」，不做安全用途）。</summary>
    private static string Fnv1a(string text)
    {
        unchecked
        {
            uint h = 2166136261u;
            for (int i = 0; i < text.Length; i++) { h ^= text[i]; h *= 16777619u; }
            return h.ToString("X8");
        }
    }

    /// <summary>
    /// RNG 摘要（判据型 dump）：战斗内 / 本局两个 `Rng` 上的**全部数值属性**一起打（`Seed` 之外若还有
    /// 计数器/消耗次数，就是多人分叉最直接的证据 —— 任一端多消费一次随机数，整局从此分叉）。
    ///
    /// ★ v0.2.1168（2026-12-09 华丽猎不同步）：以前完全不 dump RNG；而我们在 `本能反应`
    /// （对手打攻击牌时改她的真实牌堆）里会走抽牌钩子，只要有一端多/少消费一次就分叉。
    /// </summary>
    private static string RngDigest(ICombatState combatState)
    {
        try
        {
            var sb2 = new StringBuilder();
            AppendRngNumbers(combatState, sb2, "战");
            try
            {
                var run = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState();
                if (run != null) AppendRngNumbers(run, sb2, "局");
            }
            catch { /* 忽略 */ }
            return sb2.Length == 0 ? "?" : sb2.ToString();
        }
        catch { return "?"; }
    }

    private static void AppendRngNumbers(object owner, StringBuilder sb, string tag)
    {
        try
        {
            var rngProp = owner.GetType().GetProperty("Rng",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var rng = rngProp?.GetValue(owner);
            if (rng == null) return;                    // 这个对象没有 Rng ⇒ 这一标就不打

            if (sb.Length > 0) sb.Append('/');
            sb.Append(tag).Append(':');
            foreach (var p in rng.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                try
                {
                    if (p.GetIndexParameters().Length > 0) continue;
                    var t = p.PropertyType;
                    bool numeric = t == typeof(int) || t == typeof(long) || t == typeof(uint) || t == typeof(ulong)
                                || t == typeof(short) || t == typeof(ushort) || t == typeof(byte);
                    if (!numeric) continue;
                    sb.Append(p.Name).Append('=').Append(p.GetValue(rng)).Append(' ');
                }
                catch { /* 单个属性失败不影响别的 */ }
            }
        }
        catch { /* 忽略 */ }
    }

    private static string? SafeEntry(AbstractModel? model)
    {
        try { return model?.Id.Entry; } catch { return null; }
    }

    /// <summary>生物没有 <c>Monster</c> 时（影子玩家/宠物）用它的角色名当标签。</summary>
    private static string? SafeCharacterName(Creature creature)
    {
        try
        {
            var p = creature.Player;
            if (p == null) return null;
            var ch = p.Character;
            return ch != null ? ch.GetType().Name : "Player";
        }
        catch { return null; }
    }

    /// <summary>把最近若干条回合快照倒出来（不同步摘要里用）。</summary>
    private static void AppendHistory(StringBuilder sb)
    {
        try
        {
            string[] copy;
            lock (History) copy = History.ToArray();
            if (copy.Length == 0) return;

            int from = Math.Max(0, copy.Length - 12);
            sb.Append("\n  ── 最近回合快照（两端逐字比对，第一处不同就是分叉点）──");
            for (int i = from; i < copy.Length; i++)
            {
                sb.Append($"\n  #{i + 1 - from,-2} {copy[i]}");
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 本幕 Boss 槽位的**归属 + 房主结论到没到**（v0.2.1062 加固）。
    ///
    /// 为什么（玩家 2026-12-02 的两份联机报告）：16:30:15 那次普通战斗分叉时，
    /// 客人端这一行是 `本幕存档 Boss 槽=WATERFALL_GIANT_BOSS`（**原版**）、房主是
    /// `IRONCLAD_ANGER_BOSS_ENCOUNTER`（我们的），而摘要里看不出「这是没同步还是同步错了」——
    /// 客人直到 16:30:39 收到房主结论才对齐支配。现在把两个判据都写在这一行后面：
    ///   · `是我们=`：本机槽位里的遭遇是不是**我们替换进去的**（`OurEncounterIconPaths.IsOurEncounter`）；
    ///   · `房主结论=`：客人端有没有收到房主对「本幕第 1 场」的结论（没收到 ⇒ 这段本来就在等，属预期）。
    /// 两份日志对齐这一行就能区分「客人还没同步（等一等就好）」与「同步了但错」。
    /// </summary>
    private static string SlotDiagnostics(string actBossEntry)
    {
        try
        {
            var state = MultiBossPlan.RunStateOrNull();
            if (state == null) return string.Empty;

            bool ours = false;
            try
            {
                var id = state.Act?.BossEncounter?.Id;
                ours = id != null && OurEncounterIconPaths.IsOurEncounter(id);
            }
            catch { /* 忽略 */ }

            string hostText = "?";
            try
            {
                int actIdx = state.CurrentActIndex;
                string? key = CharacterBosses.Core.BossPicksSync.HostBossOf(actIdx, 0);
                bool? vanilla = CharacterBosses.Core.BossPicksSync.HostSaysVanilla(actIdx, 0);
                if (!string.IsNullOrEmpty(key)) hostText = $"已收到({key})";
                else if (vanilla == true) hostText = "已收到(保持原版)";
                else hostText = "未收到";
            }
            catch { hostText = "?"; }

            return $"（是我们={(ours ? "是" : "否")}｜房主结论={hostText}）";
        }
        catch { return string.Empty; }
    }

    /// <summary>把「我们关心的状态」打一行（多行文本，前缀统一便于 grep）。</summary>
    internal static void Dump(string reason, string gameContext = "")
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null)
            {
                Logger.Log($"[CharBoss] ⚠ 不同步状态摘要（{reason}）：拿不到战斗状态");
                return;
            }

            var sb = new StringBuilder();
            sb.Append($"[CharBoss] ⚠ 不同步状态摘要（{reason}）：轮次 {combat.RoundNumber}");

            // ★ v0.2.946：原版那个「哪个上下文 / 两个校验和数字」也一起带上
            if (!string.IsNullOrEmpty(gameContext))
                sb.Append($"\n  原版分叉点：{gameContext}");

            // ── 这一场到底是什么遭遇 + 本机是房主还是客人（v0.2.237 追加）──
            // 联机分叉最常见的一种就是「两端根本不是同一场战斗」（客人打了原版 Boss、房主打角色 Boss），
            // 以前摘要里没有遭遇 id，只能靠猜。两个客户端的日志一比这对就出来了。
            try
            {
                string enc = "<空>";
                try { enc = combat.Encounter?.Id.Entry ?? "<空>"; } catch { /* 忽略 */ }
                string role = "?";
                try { role = Core.NetRole.IsGuest ? "客人" : Core.NetRole.Type.ToString(); } catch { /* 忽略 */ }
                string actBoss = "<空>";
                try { actBoss = MultiBossPlan.RunStateOrNull()?.Act?.BossEncounter?.Id.Entry ?? "<空>"; } catch { /* 忽略 */ }
                sb.Append($"\n  遭遇={enc} 本机={role} 本幕存档 Boss 槽={actBoss}{SlotDiagnostics(actBoss)}");
            }
            catch { /* 忽略 */ }

            // ── 多人阵容：阵容指纹 + 场上有几只我们的 Boss（v0.2.526 追加）──
            // 为什么加：不同步最常见的一种是「两端生成的多 Boss 数量/顺序不同」
            // （2026-11-08 那次：房主 2 只、客人 1 只）。可摘要里原来只有**本机**的 Boss 列表，
            // 「该上几只」这件事根本看不到，所以只有一份日志时没法判断 ——
            // 上一轮只能要求玩家「每人各发一份」。现在把**阵容指纹**也写进摘要：
            // 两端这一行不同 ⇒ 就是阵容分叉；相同而 Boss 数不同 ⇒ 是生成阶段分叉。
            try
            {
                int players2 = 0, act2 = 0;
                try
                {
                    var state2 = MultiBossPlan.RunStateOrNull();
                    players2 = state2?.Players?.Count ?? 0;
                    act2 = state2?.CurrentActIndex ?? 0;
                }
                catch { /* 用 0 */ }

                int bosses2 = 0;
                try
                {
                    foreach (var c2 in combat.Enemies)
                        if (c2?.Monster is CharBossMonster) bosses2++;
                }
                catch { /* 用 0 */ }

                string fp = "?";
                try
                {
                    if (act2 >= 0 && act2 <= 2)
                    {
                        var f0 = Core.BossLineups.FingerprintOf(Core.BossLineups.For(act2, 0));
                        var f1 = Core.BossLineups.FingerprintOf(Core.BossLineups.For(act2, 1));
                        fp = $"第1场={f0} 第2场={f1}";
                    }
                }
                catch { fp = "?"; }

                sb.Append($"\n  多人阵容：玩家={players2} 第 {act2 + 1} 层 阵容指纹[{fp}] " +
                          $"场上我方 Boss={bosses2} 只（两端这一行必须一致）");
            }
            catch { /* 忽略 */ }

            // ── v0.2.880：玩家侧牌堆指纹（两端不同 ⇒ 分叉在玩家牌堆，不在 Boss）──
            try
            {
                foreach (var pp in BossLockOn.RealPlayers(combat))
                {
                    ulong id = 0; try { id = pp?.NetId ?? 0; } catch { /* 忽略 */ }
                    sb.Append($"\n  玩家 {id} 牌堆 {Core.DivergenceFingerprint.OfPlayer(pp)}");
                }
            }
            catch { /* 纯诊断 */ }
            // ── 每名真人玩家的锁定图标实例 ──
            var players = BossLockOn.RealPlayers(combat);
            players.Sort((a, b) =>
            {
                ulong na = 0, nb = 0;
                try { na = a?.NetId ?? 0; } catch { }
                try { nb = b?.NetId ?? 0; } catch { }
                return na.CompareTo(nb);
            });

            foreach (var p in players)
            {
                var creature = p?.Creature;
                if (creature == null) continue;

                int count = 0;
                var appliers = new List<string>();
                try
                {
                    foreach (var slot in creature.Powers)
                    {
                        if (slot is not Powers.LockOnPower lockOn) continue;
                        count++;
                        Creature? applier = null;
                        try { applier = lockOn.Applier; } catch { applier = null; }
                        appliers.Add(applier?.Monster is CharBossMonster b ? b.Id.Entry : "<无施加者>");
                    }
                }
                catch { /* 忽略 */ }

                string key = creature.Monster?.Id.Entry ?? "Player";
                sb.Append($"\n  玩家 {key}/NetId={SafeNetId(p)}：锁定图标 {count} 个" +
                          (appliers.Count > 0 ? $" [{string.Join(",", appliers)}]" : string.Empty) +
                          $"；HP {creature.CurrentHp}/{creature.MaxHp} 格挡 {creature.Block}");
            }

            // ── 我们的 Boss：关键 power 层数 ──
            foreach (var creature in combat.Enemies)
            {
                if (creature?.Monster is not CharBossMonster boss) continue;
                var parts = new List<string>();
                AddPower<Powers.SleeveTrickPower>(creature, "袖里乾坤", parts);
                AddPower<Powers.IroncladRagePower>(creature, "群情激奋", parts);
                AddPower<Powers.DeviationPower>(creature, "偏差认知", parts);
                AddPower<Powers.ResonancePower>(creature, "共鸣", parts);
                AddPower<Powers.PoisonStrikePower>(creature, "带毒刺击", parts);
                AddPower<Powers.BossPrimalForcePower>(creature, "原始力量", parts);
                AddPower<Powers.SharedFatePower>(creature, "命运同担", parts);
                AddPower<Powers.BossStellarGatheringPower>(creature, "群星荟萃", parts);
                AddPower<Powers.KnowThyPlacePower>(creature, "何人僭越", parts);
                AddPower<MegaCrit.Sts2.Core.Models.Powers.AccelerantPower>(creature, "触媒", parts);

                // ── 出牌 AI 的可观察状态（v0.2.237 追加）──
                // 两端的剧本（`boss.Plan`）/ 手牌 / 能量只要有一项不一样，下一张牌就会分叉，
                // 而以前摘要里只有 HP 和 power 层数 ⇒ 看不出来。这里把这三样都打上。
                try
                {
                    var pcs = boss.Shadow?.PlayerCombatState;
                    if (pcs != null)
                    {
                        parts.Add($"手牌={pcs.Hand.Cards.Count}/抽={pcs.DrawPile.Cards.Count}" +
                                  $"/弃={pcs.DiscardPile.Cards.Count}/耗={pcs.ExhaustPile.Cards.Count}");
                        // ★ v0.2.878：张数一样不代表牌一样 ⇒ 补「牌堆顺序指纹」（首/尾牌 + 顺序哈希）
                        try { parts.Add("牌堆=" + Core.DivergenceFingerprint.OfPiles(pcs)); } catch { /* 纯诊断 */ }
                        parts.Add($"能量={pcs.Energy}/星={pcs.Stars}");
                    }
                    else
                    {
                        parts.Add("手牌=<无影子玩家>");
                    }
                }
                catch { /* 忽略 */ }
                try
                {
                    if (boss.Plan.Count > 0)
                    {
                        parts.Add("计划=[" + string.Join(",", boss.Plan.ConvertAll(p => p.Card?.Id.Entry ?? "?")) + "]");
                    }
                }
                catch { /* 忽略 */ }

                sb.Append($"\n  Boss {boss.Id.Entry}：HP {creature.CurrentHp}/{creature.MaxHp} 格挡 {creature.Block}" +
                          (parts.Count > 0 ? $"；{string.Join("，", parts)}" : "；（无本模组 power）"));
            }

            // ── 我们算出来的锁定分配表（Boss → 玩家）──
            var assign = new List<string>();
            try
            {
                foreach (var creature in combat.Enemies)
                {
                    if (creature?.Monster is not CharBossMonster b) continue;
                    var victim = BossLockOn.TargetFor(b);
                    string name = "?";
                    try
                    {
                        name = victim?.Creature?.Monster != null
                            ? (victim!.Creature!.Monster!.Id.Entry ?? "?")
                            : (victim?.Character?.GetType().Name ?? "?");
                    }
                    catch { name = "?"; }
                    assign.Add($"{b.Id.Entry}→{name}/NetId={SafeNetId(victim)}");
                }
            }
            catch { /* 忽略 */ }
            if (assign.Count > 0) sb.Append($"\n  锁定分配：{string.Join(" | ", assign)}");

            // ★ v0.2.1046（用户 2026-12-01 报告的第 5 条）：宠物（含原版 0.113 的**瓦皮**）血量 +
            //   「我方 Boss 眼里的对手列表」（确定性排序后的样子）。
            //   这两项正是那次 5 行差异的指标：WUPPY 6/30 vs 0/30、CombatTargets 2 vs 1。
            //   两端这两行必须逐字一致。
            try
            {
                var pets = new List<string>();
                foreach (var pl in BossLockOn.RealPlayers(combat))
                {
                    if (pl?.Creature == null) continue;
                    var one = new List<string>();
                    foreach (var pet in pl.Creature.Pets)
                    {
                        if (pet == null) continue;
                        string entry = "?";
                        try { entry = pet.Monster?.Id.Entry ?? "?"; } catch { /* 忽略 */ }
                        one.Add($"{entry}={pet.CurrentHp}/{pet.MaxHp}" + (pet.IsAlive ? "" : "(死)"));
                    }
                    pets.Add($"P#{SafeNetId(pl)}:[{(one.Count == 0 ? "-" : string.Join(", ", one))}]");
                }
                if (pets.Count > 0) sb.Append($"\n  宠物血量：{string.Join(" | ", pets)}");

                var opponents = new List<Creature>();
                try
                {
                    foreach (var c in combat.GetOpponentsOf(combat.Enemies[0]))
                        if (c != null && c.IsAlive) opponents.Add(c);
                    opponents.Sort(DeterministicTargets.Compare);
                }
                catch { /* 忽略 */ }
                if (opponents.Count > 0)
                    sb.Append($"\n  对手列表(确定性排序)：{DeterministicTargets.Describe(opponents)}");
            }
            catch { /* 忽略 */ }
            // ★ v0.2.1044：把「锁定分配的结构性指纹」也打出来。
            //   两端这一行必须**逐字一致** —— 不一致就说明两端对「谁还活着」的看法已经分叉
            //   （用户 2026-12-01 那次不同步的根因：崩坠地精换人时那 0.5 秒的「HP=0」被判成阵亡）。
            try
            {
                string structureKey = BossLockOn.StructureKeyOf(combat);
                if (!string.IsNullOrEmpty(structureKey))
                    sb.Append($"\n  锁定结构指纹：{structureKey}");
            }
            catch { /* 忽略 */ }

            // ★ v0.2.1045：网络健康 —— 若这一行非空，本次不同步多半是**掉线**（peer 连接丢失）造成的，
            //   而不是我们的规则算错（用户 2026-12-01 第二次报告：房主 21:22:55/21:23:21 就有
            //   Could not find connection for peer P#79ae15!，两端 21:24 才报不同步）。
            try
            {
                string net = NetHealth.Describe();
                if (!string.IsNullOrEmpty(net)) sb.Append($"\n  {net}");
            }
            catch { /* 忽略 */ }

            AppendHistory(sb);

            // ★★★ v0.2.1632：把「随机数流计数」和「最近的真实血量/格挡/能力变化」也写进摘要。
            //   为什么：2026-12-25 三次联机不同步里，两次的真正分叉点都只能靠外部的 RitsuLib 诊断包
            //   （`Rng.CombatTargets` 计数差 1）或几十 MB 的 mod_log 里逐行比对才能看出来；
            //   而 `效果追踪` 的 4000 行预算早就被**预演伤害**（dryRun）刷光了。
            //   现在：计数与最近的真实事件直接进这份十几行的摘要，两端一 diff 就知道是哪一条。
            try
            {
                string rng = DescribeRngCounters();
                if (!string.IsNullOrEmpty(rng)) sb.Append($"\n  随机数流计数：{rng}");
            }
            catch { /* 忽略 */ }
            try
            {
                string recent = Trace.RecentDump(24);
                if (!string.IsNullOrEmpty(recent))
                    sb.Append($"\n  ── 最近的真实改动（最近 24 条；预演伤害已排除）──\n{recent}");
            }
            catch { /* 忽略 */ }

            Logger.Log(sb.ToString());

            // ★ v0.2.946（用户 2026-11-25）：**同时写一份独立小文件**。
            //   为什么：`mod_log.txt` 联机一晚能到 90 MB，让朋友「把日志发来」很不现实，
            //   而我们真正需要的只是这十几行。文件：`%APPDATA%\SlayTheSpire2\logs\characterbosses_desync.txt`
            //   （追加写；两端各发这一份就能逐行 diff）。
            AppendToFile(sb.ToString());
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 不同步状态摘要生成失败: " + e.Message);
        }
    }

    /// <summary>
    /// 把摘要追加进 `characterbosses_desync.txt`（失败一律忽略，绝不影响游戏）。
    ///
    /// ★★ v0.2.980：**以前完全没脱敏**。实测这份文件里有 117 处 17 位 SteamID、40 处 `NetId=数字`
    /// （摘要里到处是「玩家 7656119… / NetId=…」），而 v0.2.976 起它会被打进玩家发给作者的 zip
    /// ⇒ 写之前先过 <see cref="Core.Redact.Text"/>（`P#xxxxxx` 代号规则不变，两端仍然对得上）。
    /// </summary>
    private static void AppendToFile(string text)
    {
        try
        {
            try { text = Core.Redact.Text(text); } catch { /* 脱敏失败也照旧写，不能丢报告 */ }

            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SlayTheSpire2", "logs");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "characterbosses_desync.txt");
            string role;
            try { role = Core.NetRole.IsGuest ? "客人" : "房主"; } catch { role = "?"; }
            string head = $"\n===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}（{role}）=====\n";
            System.IO.File.AppendAllText(path, head + text + "\n", Encoding.UTF8);
            Logger.Log($"[CharBoss] 不同步摘要已写入 {path}（报 bug 时把这个文件发出来就行，不用发整份 mod_log）");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>
    /// 每「某一方回合开始」记一条快照（**两端都会 await 的同步钩子**）。
    /// 107 / 111 都有 `Hook.AfterSideTurnStart(ICombatState, CombatSide, IReadOnlyList&lt;Creature&gt;)`
    /// （`AfterSideTurnEnd` 只有 111 有，所以不含侧别地只用这一个）。
    /// </summary>
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterSideTurnStart),
                  new[] { typeof(ICombatState), typeof(CombatSide), typeof(IReadOnlyList<Creature>) })]
    internal static class SideTurnSnapshotPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ICombatState combatState, CombatSide side)
        {
            try { RecordSnapshot(combatState, side); }
            catch { /* 忽略：快照绝不能影响战斗 */ }
        }
    }

    private static void AddPower<T>(Creature creature, string label, List<string> parts) where T : PowerModel
    {
        try
        {
            var power = creature.GetPower<T>();
            if (power == null) return;
            parts.Add($"{label}={power.Amount}");
        }
        catch { /* 忽略 */ }
    }

    private static string SafeNetId(MegaCrit.Sts2.Core.Entities.Players.Player? player)
    {
        try { return player?.NetId.ToString() ?? "?"; } catch { return "?"; }
    }
}
