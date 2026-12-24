using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.sts2.Core.Nodes.TopBar;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1615（用户 2026-12-24：「有玩家反馈多人时在 boss 战前不能知道所有 boss 具体是谁，
///   不好做针对，容易被信息差……并且**也不知道会被谁锁定**（还是信息差）」）：
/// **顶栏 Boss 头像的悬停提示**改成列出「本场全部 Boss + 谁会盯上你」；恐惧模式 1、2 层的
/// 「支配覆盖掉 Boss 遭遇」也改成**两个框**（和三层一样，仍然都是原版那种框）。
///
/// ## 原版怎么拼这段提示（反编译 `NTopBarBossIcon.RefreshBossIcon`，0.115）
/// <code>
/// _hoverTips.Clear();
/// var bossEncounter = _runState.Act.BossEncounter;
/// bool doubleBoss = secondBossEncounter != null &amp;&amp; !ShouldOnlyShowSecondBossIcon;
/// if (doubleBoss) _hoverTips.Add(new HoverTip(DOUBLE_BOSS.title, DOUBLE_BOSS.description));   // {BossName1} &amp; {BossName2}
/// if (_runState.GameMode != GameMode.Dread) { if (!doubleBoss) _hoverTips.Add(new HoverTip(BOSS.title, BOSS.description)); return; }
/// var dominion = _runState.Dominion;
/// if (dominion != null) { _hoverTips.Add(new HoverTip(ascension.DREAD.title, dominion.Description)); ...ExtraHoverTips }
/// else if (!doubleBoss) _hoverTips.Add(new HoverTip(BOSS.title, BOSS.description));
/// </code>
/// ⇒ 恐惧 + 有支配 + 单 Boss 时，**Boss 遭遇那一条被整个跳过**（1、2 层就是这种情况；三层是双 Boss，
///   先加了 `DOUBLE_BOSS` 那条，所以看着是「两个框」）。
///
/// ## 这里改成什么
/// 只接管「本幕的 Boss 遭遇是我们的」那一种情况，接管后把 `_hoverTips` **整份重建**：
///   ① Boss 框：单 Boss ⇒ `BOSS.title` + （多人多 Boss ⇒ 我们的 `CHAR_BOSS_MULTI.description`，
///      单人 ⇒ 原版 `BOSS.description`）；双 Boss ⇒ `DOUBLE_BOSS.title` + （多人 ⇒ 我们的
///      `CHAR_BOSS_MULTI.double_description`，单人 ⇒ 原版 `DOUBLE_BOSS.description`）。
///      多人版文案 = 「在这个阶段的终点，你将和{A}、{B}、{C}战斗。{锁定你的那只}将会盯上你。」
///   ② 支配框（仅恐惧且 `RunState.Dominion != null`）：照原版拼那条 `ascension.DREAD` + `ExtraHoverTips`。
/// ⇒ 恐惧 1、2 层现在是「Boss 框 + 支配框」两个（顺序与三层原版一致：Boss 在前、支配在后）。
///
/// ⚠ 名单里的每个名字都用该 Boss 遭遇的 `Title`（和原版 `{BossName}` 同一份文字）；
///   「谁会盯上你」来自 <see cref="BossLockOn.LockersOfMe"/>（幕开始就算好并冻结，与战斗里的锁定一致）。
/// ⚠ 不动贴图（那条在 <see cref="TopBarBossIconFallbackPatch"/>），也不动原版的框样式。
/// </summary>
[HarmonyPatch(typeof(NTopBarBossIcon), nameof(NTopBarBossIcon.RefreshBossIcon))]
internal static class TopBarBossHoverTipPatch
{
    /// <summary>我们新增的那几个键就放在原版的 `static_hover_tips` 表里（mod 的表按 key 合并进同一张表）。</summary>
    private const string Table = "static_hover_tips";

    private static int _logs;

    /// <summary>「单人 ⇒ 保持原版」这行日志每 (幕, 有没有第二场) 只打一次。</summary>
    private static readonly HashSet<string> SingleLogged = new(StringComparer.Ordinal);

    [HarmonyPostfix]
    public static void Postfix(NTopBarBossIcon __instance)
    {
        try { Rebuild(__instance); }
        catch (Exception e)
        {
            if (_logs++ < 6) Logger.Log("[CharBoss] 顶栏 Boss 悬停提示重建失败（保持原版）: " + e.Message);
        }
    }

    private static void Rebuild(NTopBarBossIcon instance)
    {
        var traverse = Traverse.Create(instance);
        var runState = traverse.Field("_runState").GetValue<IRunState>();
        var act = runState?.Act;
        if (runState == null || act == null) return;

        var enc0 = act.BossEncounter;
        var enc1 = act.SecondBossEncounter;
        // 本幕的 Boss 不是我们的（共用匹配池时打到原版 Boss 等）⇒ 原版提示一个字都不动
        if (!Encounters.CharBossEncounters.IsOurs(enc0) && !Encounters.CharBossEncounters.IsOurs(enc1)) return;

        var tips = traverse.Field("_hoverTips").GetValue<List<IHoverTip>>();
        if (tips == null) return;

        bool onlySecond = false;
        try { onlySecond = traverse.Field("ShouldOnlyShowSecondBossIcon").GetValue<bool>(); }
        catch { /* 拿不到按第一只 */ }

        int actIndex = Math.Max(0, act.Index);
        bool doubleBoss = enc1 != null && !onlySecond;
        int fight = onlySecond ? 1 : 0;

        string[] lineup0 = LineupOf(actIndex, 0);
        string[] lineup1 = enc1 != null ? LineupOf(actIndex, 1) : Array.Empty<string>();

        // ★★ 用户 2026-12-24：「**单人不用改**」⇒ 只有「多人多 Boss」这一种情况才接管；
        //    单人（一场只有 1 只 Boss）**一个字都不动**，原版的提示（含恐惧模式下被支配盖住那条）照旧。
        if (lineup0.Length < 2 && lineup1.Length < 2)
        {
            if (SingleLogged.Add(actIndex + "|" + (enc1 != null ? 1 : 0)))
            {
                Logger.Log($"[CharBoss] 顶栏 Boss 悬停提示：单人（阵容 1 只）⇒ 保持原版提示不动");
            }
            return;
        }

        var rebuilt = new List<IHoverTip>();

        // ① Boss 框
        if (doubleBoss)
        {
            string n0 = TitleOf(enc0);
            string n1 = TitleOf(enc1);
            var title = new LocString(Table, "DOUBLE_BOSS.title");
            title.Add("BossName1", n0);
            title.Add("BossName2", n1);

            LocString desc;
            string multi1 = MultiListText(lineup0);
            string multi2 = MultiListText(lineup1);
            string lockersDouble = DoubleLockersText(actIndex);
            if ((multi1.Length > 0 || multi2.Length > 0) && lockersDouble.Length > 0)
            {
                desc = new LocString(Table, "CHAR_BOSS_MULTI.double_description");
                desc.Add("GroupList1", multi1.Length > 0 ? multi1 : Gold(TitleOf(enc0)));
                desc.Add("GroupList2", multi2.Length > 0 ? multi2 : Gold(TitleOf(enc1)));
                desc.Add("Lockers", lockersDouble);
            }
            else
            {
                desc = new LocString(Table, "DOUBLE_BOSS.description");
                desc.Add("BossName1", n0);
                desc.Add("BossName2", n1);
            }
            rebuilt.Add(new HoverTip(title, desc));
        }
        else
        {
            var enc = fight == 1 ? enc1 : enc0;
            var lineup = fight == 1 ? lineup1 : lineup0;
            string name = TitleOf(enc);

            var title = new LocString(Table, "BOSS.title");
            title.Add("BossName", name);

            LocString desc;
            string multi = MultiListText(lineup);
            string lockers = LockersText(actIndex, fight);
            if (multi.Length > 0 && lockers.Length > 0)
            {
                desc = new LocString(Table, "CHAR_BOSS_MULTI.description");
                desc.Add("BossList", multi);
                desc.Add("Lockers", lockers);
            }
            else
            {
                desc = new LocString(Table, "BOSS.description");
                desc.Add("BossName", name);
            }
            rebuilt.Add(new HoverTip(title, desc));
        }

        // ② 支配框（恐惧 + 有支配）：**照原版的拼法**，位置排在 Boss 框之后（与三层原版顺序一致）
        // ⚠ 恐惧模式（`GameMode.Dread` / `IRunState.Dominion`）只有 0.113+ 有 ⇒ 111 目标整段不编。
#if STS2_113
        try
        {
            if (runState.GameMode == GameMode.Dread)
            {
                var dominion = runState.Dominion;
                if (dominion != null)
                {
                    var dTitle = new LocString("ascension", "DREAD.title");
#if STS2_115
                    // ⚠ `DominionBossEncounter` 只在 0.115 参考程序集里有（0.113 的那个没有）⇒ 只在 115 目标里编
                    var dominionBoss = act.DominionBossEncounter;
                    if (dominionBoss != null) dTitle.Add("BossName", TitleOf(dominionBoss));
#else
                    string dominionName = TitleOf(enc0);
                    if (dominionName.Length > 0) dTitle.Add("BossName", dominionName);
#endif
                    rebuilt.Add(new HoverTip(dTitle, dominion.Description));
                    var extra = dominion.ExtraHoverTips;
                    if (extra != null) foreach (var t in extra) if (t != null) rebuilt.Add(t);
                }
            }
        }
        catch { /* 支配那条拼不出来就只给 Boss 框 */ }
#endif

        tips.Clear();
        tips.AddRange(rebuilt);

        if (_logs++ < 12)
        {
            bool locOk = false;
            try { locOk = LocString.Exists(Table, "CHAR_BOSS_MULTI.description"); } catch { locOk = false; }
            Logger.Log($"[CharBoss] 顶栏 Boss 悬停提示：第 {actIndex + 1} 幕 · " +
                       $"{(doubleBoss ? "双 Boss" : "单 Boss")} · fight={fight} · " +
                       $"阵容0=[{string.Join(",", lineup0)}] 阵容1=[{string.Join(",", lineup1)}] · " +
                       $"框 {rebuilt.Count} 个 · 多语文案={(locOk ? "有" : "缺（static_hover_tips 表没并进来？）")}");
        }
    }

    // ── 小工具 ────────────────────────────────────────────────

    private static string[] LineupOf(int act, int fight)
    {
        try { return BossLineups.For(act, fight) ?? Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>该遭遇的显示名（和原版 `{BossName}` 同一份文字）。</summary>
    private static string TitleOf(EncounterModel? enc)
    {
        try { return enc?.Title?.GetFormattedText() ?? string.Empty; }
        catch { return string.Empty; }
    }

    /// <summary>阵容里这一场**全部 Boss 的名字**（`[gold]名[/gold]` + 分隔符）。</summary>
    private static string MultiListText(string[] lineup)
    {
        try
        {
            if (lineup == null || lineup.Length == 0) return string.Empty;
            var parts = new List<string>();
            foreach (var key in lineup)
            {
                var enc = BossKeys.EncounterOf(key);
                string name = TitleOf(enc);
                if (name.Length == 0) continue;
                parts.Add(Gold(name));
            }
            return string.Join(Sep(), parts);
        }
        catch { return string.Empty; }
    }

    /// <summary>会锁定本机玩家的那几只（`[gold]名[/gold]` + 分隔符）。</summary>
    private static string LockersText(int act, int fight)
    {
        try
        {
            var keys = BossLockOn.LockersOfMe(act, fight);
            if (keys == null || keys.Length == 0) return string.Empty;
            var parts = new List<string>();
            foreach (var key in keys)
            {
                string name = TitleOf(BossKeys.EncounterOf(key));
                if (name.Length == 0) continue;
                parts.Add(Gold(name));
            }
            return string.Join(Sep(), parts);
        }
        catch { return string.Empty; }
    }

    /// <summary>双 Boss 时：「第一场的锁定者 + 与 + 第二场的锁定者」。</summary>
    private static string DoubleLockersText(int act)
    {
        try
        {
            string a = LockersText(act, 0);
            string b = LockersText(act, 1);
            if (a.Length == 0 && b.Length == 0) return string.Empty;
            if (a.Length == 0) return b;
            if (b.Length == 0) return a;
            return a + And() + b;
        }
        catch { return string.Empty; }
    }

    private static string Gold(string name) => $"[gold]{name}[/gold]";

    private static string Sep() => LocText("CHAR_BOSS_MULTI.listsep", "、");

    private static string And() => LocText("CHAR_BOSS_MULTI.and", " & ");

    private static string LocText(string key, string fallback)
    {
        try
        {
            var loc = new LocString(Table, key);
            string text = loc.GetFormattedText();
            if (!string.IsNullOrEmpty(text) && !string.Equals(text, key, StringComparison.Ordinal)) return text;
        }
        catch { /* 落到兜底 */ }
        return fallback;
    }
}
