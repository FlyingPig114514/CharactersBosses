using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;
using HarmonyLib;

namespace CharacterBosses.Patches;

/// <summary>
/// **逐次 HP / 格挡变化追踪**（v0.2.449，为联机不同步排查加的**只读**探针）。
///
/// ## 为什么需要
/// 2026-11-06 的 RitsuLib 诊断包（`ritsulib_state_divergence_20261106_150225…zip`）复盘结论是：
/// 两端**动作完全一致**（同 id、同卡、同目标，连「弃牌选择」都逐字相同），
/// 分叉发生在「**同一个已执行动作的结算**」上 —— 奇巧自动打出的「翻越撑击」7 点群体伤害
/// 在房主身上赶在 `After enemy turn end` 校验和之前落地，在客人身上没有落地（或晚于它）。
/// 而那份包里**一条伤害/格挡记录都没有**（`damage`/`LoseHp`/`ApplyPower` 命中数全是 0）
/// ⇒ 只能靠两份状态快照反推，永远差最后一步。
///
/// 所以这里给两个**唯一的数值入口**各挂一条日志：
///   · <see cref="Creature.LoseHpInternal"/>（掉血的必经之路：伤害、反伤、自伤都走它）；
///   · <see cref="Creature.GainBlockInternal"/>（获得格挡的必经之路）。
/// 两端都记 ⇒ 两份 `mod_log.txt` 按时间对齐一比，就能看出**同一笔伤害在哪一端、落没落地**。
///
/// ## 为什么它自己是安全的
///   · **只读 + 只写日志**，绝不修改任何战斗状态（帧回调里改状态正是历史几次不同步的根因）；
///   · 只在本场战斗**有我们这个模组的 Boss** 时才记（普通战斗一行都不打）；
///   · 有硬上限（<see cref="Trace.MaxLines"/>），每行都很短 —— 不会把日志撑爆、也不会拖慢回合。
/// </summary>
internal static class Trace
{
    /// <summary>总共最多打多少行（防止长局把 mod_log 撑爆）。</summary>
    internal const int MaxLines = 4000;

    /// <summary>
    /// ★★ v0.2.1632：**预演（`dryRun`）单独一份预算**。
    /// 2026-12-25 三次联机不同步的日志里，4000 行预算有 **3800+ 行**是预演伤害
    /// （意图预览 / 伤害预测每帧都在算），把真正需要的「谁的血/格挡真的变了」全挤掉了 ⇒
    /// 最后一次（21:56 华丽猎）连实际伤害数字都查不出来。现在预演另算上限、且不计入 4000 行。
    /// </summary>
    internal const int MaxDryLines = 1200;

    private static int _lines;
    private static int _dryLines;
    private static bool _roleLogged;

    internal static bool Enabled => _lines < MaxLines;
    internal static bool DryEnabled => _dryLines < MaxDryLines;

    /// <summary>「最近的真实改动」环形缓冲（预演不算）—— 不同步摘要里会把最后 24 条打出来
    /// （v0.2.1632：两端一 diff 就知道是哪个生物/玩家的哪一笔改动先分叉的）。</summary>
    private static readonly List<string> _recent = new();
    private const int RecentCap = 80;

    private static string? _clock;
    private static int _clockFrame = -1;

    internal static void LogDry(string body)
    {
        if (Core.LogLoudness.Verbose && _dryLines < MaxDryLines) { _dryLines++; }
        Log(body, dry: true);
    }

    internal static void Log(string body, bool dry = false)
    {
        // ★ v0.2.805：手机上不打（实测 3,671 行，纯诊断；抓不同步时用 PC 端日志即可）
        if (!Core.LogLoudness.Verbose) return;
        if (dry)
        {
            if (_dryLines >= MaxDryLines) return;
            _dryLines++;
        }
        else
        {
            if (_lines >= MaxLines) return;
            _lines++;
        }
        try
        {
            if (!_roleLogged)
            {
                _roleLogged = true;
                string role;
                try { role = Core.NetRole.IsGuest ? "客人" : Core.NetRole.Type.ToString(); }
                catch { role = "?"; }
                Logger.Log($"[CharBoss] 效果追踪：本机角色={role}（两端各一份 mod_log，按时间对齐比对）");
            }
            Logger.Log($"[CharBoss] 效果追踪 {body}");
            if (!dry)
            {
                try
                {
                    lock (_recent)
                    {
                        _recent.Add($"{Clock()} {body}");
                        if (_recent.Count > RecentCap) _recent.RemoveAt(0);
                    }
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
    }

    /// <summary>当前时刻 `HH:mm:ss`（每帧最多取一次，纯日志用）。</summary>
    internal static string Clock()
    {
        try
        {
            int f = (int)Godot.Engine.GetFramesDrawn();
            if (_clock == null || f != _clockFrame)
            {
                _clockFrame = f;
                _clock = DateTime.Now.ToString("HH:mm:ss");
            }
            return _clock!;
        }
        catch { return "??:??:??"; }
    }

    /// <summary>把最近 <paramref name="n"/> 条**真实**改动打成一个多行字符串（不同步摘要用）。</summary>
    internal static string RecentDump(int n)
    {
        try
        {
            lock (_recent)
            {
                if (_recent.Count == 0) return string.Empty;
                int from = Math.Max(0, _recent.Count - n);
                var sb = new System.Text.StringBuilder();
                for (int i = from; i < _recent.Count; i++)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append("    ").Append(_recent[i]);
                }
                return sb.ToString();
            }
        }
        catch { return string.Empty; }
    }

    /// <summary>本场战斗里有没有我们的 Boss（没有就整段静音，普通战斗零开销）。</summary>
    internal static bool OurFight()
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return false;
            foreach (var c in combat.Enemies)
            {
                if (c?.Monster is CharBossMonster) return true;
            }
        }
        catch { /* 拿不到就不记 */ }
        return false;
    }

    /// <summary>叫她一个短名字（怪物 id 优先 / 角色名 / NetId），两端必须一致。</summary>
    internal static string NameOf(Creature? creature)
    {
        try
        {
            if (creature == null) return "?";
            string? entry = null;
            try { entry = creature.Monster?.Id.Entry; } catch { entry = null; }
            if (!string.IsNullOrEmpty(entry)) return entry!;
            try
            {
                var p = creature.Player;
                if (p != null)
                {
                    var ch = p.Character;
                    return ch != null ? ch.GetType().Name : ("NetId=" + p.NetId);
                }
            }
            catch { /* 忽略 */ }
            return creature.Name ?? "?";
        }
        catch { return "?"; }
    }

    /// <summary>
    /// 调用栈线索（只留前三层「像调用方」的帧），用来区分
    /// 「卡牌伤害 / 荆棘反伤 / 我们自己的遗物桥 / 充能球 / 状态牌」。
    /// </summary>
    internal static string Hint()
    {
        try
        {
            var frames = Environment.StackTrace.Split('\n');
            var parts = new List<string>();
            foreach (var raw in frames)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.Contains("CharacterBosses.Patches.Trace")) continue;
                if (line.Contains("LoseHpTracePatch")) continue;
                if (line.Contains("GainBlockTracePatch")) continue;
                if (line.Contains("System.Environment")) continue;

                // ★ v0.2.1577（玩家反馈「回合开始挨了 3 点」定不到来源）：以前只留 3 帧、
                //   而且还只认几个白名单类名 —— 停在 `CreatureCmd.Damage` 就断了，看不出**谁**调它。
                //   现在留 8 帧，并放开到**所有 `MegaCrit` / `CharacterBosses` 的帧**
                //   ⇒ 日志里直接出现 `XXXPower.AfterPlayerTurnStart` / `XXXRelic.…` / `XXXCard.OnPlay`。
                //   纯日志，不改任何状态。
                if (line.Contains("CharacterBosses")
                    || line.Contains("MegaCrit")
                    || line.Contains("ThornsPower")
                    || line.Contains("CreatureCmd")
                    || line.Contains("CardCmd")
                    || line.Contains("OrbCmd")
                    || line.Contains("PowerCmd"))
                {
                    int at = line.IndexOf(" at ", StringComparison.Ordinal);
                    string trimmed = at >= 0 ? line.Substring(at + 4) : line;
                    int paren = trimmed.IndexOf('(');
                    if (paren > 0) trimmed = trimmed.Substring(0, paren);
                    parts.Add(trimmed);
                    if (parts.Count >= 8) break;
                }
            }
            return parts.Count > 0 ? string.Join(" < ", parts) : "?";
        }
        catch { return "?"; }
    }
}

/// <summary>掉血的唯一入口（伤害 / 荆棘反伤 / 自伤都走它）。</summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseHpInternal))]
internal static class LoseHpTracePatch
{
    // ★ v0.2.940（游戏 v0.114.0）：`Creature.LoseHpInternal` 的 `ValueProp props` 参数被**删掉**了
    //   （现在签名是 `LoseHpInternal(decimal amount, bool dryRun)`）⇒ 这里再声明 props 会让整类补丁挂不上
    //   （Harmony：`Parameter "props" not found in method`）。纯诊断补丁，直接按新签名收窄。
    // ★★ v0.2.1703：反过来也一样 —— **0.111（0.111.0/0.111.1）没有 dryRun**，声明它同样让整类挂不上
    //   （玩家日志实证）。所以按目标版本拆两份，两边各自绑得到。
#if STS2_113
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount, bool dryRun)
    {
        Note(__instance, amount, dryRun);
    }
#else
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        Note(__instance, amount, false);      // 0.111 没有预演那种调用
    }
#endif

    private static void Note(Creature __instance, decimal amount, bool dryRun)
    {
        try
        {
            if (!Trace.OurFight()) return;
            if (dryRun ? !Trace.DryEnabled : !Trace.Enabled) return;

            // ★ v0.2.1630：**预演（dryRun）要标出来**。`LoseHpInternal(decimal, bool dryRun = false)`
            //   被我们的伤害预览/意图预测大量调用（一次预演一次），日志里和真伤害长得一模一样
            //   ⇒ 查不同步时全是刷屏、看不出谁真的改了血量（2026-12-22 那次就是被这层盖住的）。
            // ★ v0.2.1632：预演改走**独立预算**（`LogDry`），不再吃真实改动那 4000 行；
            //   真实改动同时进「最近改动」环形缓冲，会写进不同步摘要。
            string line = $"HP  {Trace.NameOf(__instance)} −{amount:0.##}" +
                          $"（格挡 {__instance.Block} HP {__instance.CurrentHp}/{__instance.MaxHp}）" +
                          (dryRun ? "（预演·不改状态）" : string.Empty) +
                          $"← {Trace.Hint()}";
            if (dryRun) Trace.LogDry(line); else Trace.Log(line);
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// ★★★ v0.2.1764（2026-12-30 23:47 联机不同步，三层「养手骨」）：
/// **回血 / 直接写血量** 也要留痕 —— 到这一版为止，`HP` 只有「掉血」（`LoseHpInternal`）一条路被记录，
/// 那次不同步里两端的 1727 条 `效果追踪` 逐条一致（连 `HP NECROBINDER_BOSS −9（格挡 0 HP 529/546）`
/// 都一模一样），可原版状态转储里那只 Boss 却是 **520（房主）/ 511（客人）** ⇒
/// 多出来的那 9 点**根本没走掉血那条路**（要么一端「回血」了 9，要么有人直接写了血量）。
/// 这两条入口以前看不见，现在各挂一条只读日志：
///   · `Creature.HealInternal` → `HP+ <谁> +N`；
///   · `Creature.SetCurrentHpInternal` → `HP= <谁> → N`。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.HealInternal))]
internal static class HealTracePatch
{
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (!Trace.Enabled || amount == 0m) return;
            if (!Trace.OurFight()) return;
            Trace.Log($"HP+ {Trace.NameOf(__instance)} +{amount:0.##}（原 HP {__instance.CurrentHp}/{__instance.MaxHp}）← {Trace.Hint()}");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>直接写血量（`SetCurrentHpInternal`）—— 见上一条注释。</summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.SetCurrentHpInternal))]
internal static class SetHpTracePatch
{
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (!Trace.Enabled) return;
            if (!Trace.OurFight()) return;
            Trace.Log($"HP= {Trace.NameOf(__instance)} → {amount:0.##}（原 HP {__instance.CurrentHp}/{__instance.MaxHp}）← {Trace.Hint()}");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>获得格挡的唯一入口。</summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.GainBlockInternal))]
internal static class GainBlockTracePatch
{
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (!Trace.Enabled) return;
            if (!Trace.OurFight()) return;

            Trace.Log($"BLK {Trace.NameOf(__instance)} +{amount:0.##}（原格挡 {__instance.Block}）← {Trace.Hint()}");
        }
        catch { /* 忽略 */ }
    }
}

/// <summary>
/// ★★★ v0.2.1762（2026-12-30 联机不同步，用户 4 人局 21:57 那次）：**「凭空少了格挡」也要留痕**。
///
/// 那次的两种快照（原版 `StateDivergenceMessage` 的 LOCAL/REMOTE STATE DUMP）唯一差异是
/// 玩家「静默猎」的格挡 **13（房主） vs 17（客人）**，上下文 `After enemy turn end`。
/// 逐笔追踪显示：一串 5 点群攻里，客人那边他 18 → 13（正好 5），房主那边却是 18 → 9（**多吃 4 点**），
/// 而房主**没有任何一条 `HP …` 记录**对应那 4 点 ⇒ 它不是掉血，而是**有人直接扣了格挡**
/// （`Creature.LoseBlockInternal`）—— 我们的追踪以前只记 `LoseHpInternal` 与 `GainBlockInternal`，
/// 扣格挡这条完全看不见。这里补一条只读日志（`BLK−`），下次复现就能看到是谁、从哪儿扣的 4 点。
/// </summary>
[HarmonyPatch(typeof(Creature), nameof(Creature.LoseBlockInternal))]
internal static class LoseBlockTracePatch
{
    [HarmonyPrefix]
    public static void Prefix(Creature __instance, decimal amount)
    {
        try
        {
            if (!Trace.Enabled) return;
            if (!Trace.OurFight()) return;
            if (amount <= 0m) return;

            Trace.Log($"BLK− {Trace.NameOf(__instance)} −{amount:0.##}（原格挡 {__instance.Block}）← {Trace.Hint()}");
        }
        catch { /* 忽略 */ }
    }
}
