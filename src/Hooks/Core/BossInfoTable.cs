using System;
using System.Collections.Generic;

namespace CharacterBosses.Core;

/// <summary>
/// **配置界面里「鼠标停在 Boss 名字上」的那个信息框**（用户 2026-11-07 给的全量数据）。
///
/// 用户口径：通用字段是「循环 / 单体能力 / 群攻能力 / 单体高压回合 / 群体高压回合 / 特殊效果类型」，
/// 外加每个 Boss 自己特有的那一两行（群体增益 / 群体减益 / 塞牌能力 / 启动 / 坦度）。
/// **顺序与用词都照抄用户的原文**，不要自己改写成「中等偏高」这类说法。
///
/// 文案本身不在这里了：每个片段都是 `ConfigLoc.T("INFO_0xx")`，正文由
/// `Config/ConfigLoc.cs` 那张 16 语言表按当前语言给（中文原文仍在表里当兜底）。
/// 显示时用原版的说明框（`NHoverTipSet`）。
///
/// ⚠ 这张表**不能**是 `static readonly` 当场算好 —— 那样第一次被访问就把当时的语言锁死
/// （LocManager 还没就绪时会锁成英文；玩家中途换语言也不会跟着变）。所以改成**按当前语言惰性重建**。
/// </summary>
internal static class BossInfoTable
{
    private static Dictionary<string, string>? _info;
    private static string _infoLang = "";

    private static Dictionary<string, string> Info
    {
        get
        {
            string lang = Config.ConfigLoc.Language;
            if (_info == null || !string.Equals(_infoLang, lang, StringComparison.Ordinal))
            {
                _info = Build();
                _infoLang = lang;
            }
            return _info;
        }
    }

    private static Dictionary<string, string> Build() => new(StringComparer.Ordinal)
    {
        // ── 一层 ──────────────────────────────────────────
        ["SILENT_SLY"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_002"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_004"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006")),

        ["SILENT_SNAKEBITE"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_007"),
            Config.ConfigLoc.T("INFO_008"),
            Config.ConfigLoc.T("INFO_009"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_010")),

        ["NECROBINDER_DOOM"] = Lines(
            Config.ConfigLoc.T("INFO_011"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_013"),
            Config.ConfigLoc.T("INFO_014"),
            Config.ConfigLoc.T("INFO_015")),

        ["DEFECT_DARK"] = Lines(
            Config.ConfigLoc.T("INFO_016"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_017"),
            Config.ConfigLoc.T("INFO_018"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_019")),

        // ★ v0.2.1326（用户 2026-12-16：「能力面板中碎屑储的群攻能力改成无，愤怒战的改成弱」）：
        //   愤怒战的群攻能力「中」→ **弱**（`INFO_003` → `INFO_025`）。她 v0.2.1296 那批削弱里
        //   第 2/5/7/9 回合的**突破**（`BREAKTHROUGH`，唯一的群攻牌）已经换成打击 ⇒ 不能再写「中」。
        ["IRONCLAD_ANGER"] = Lines(
            Config.ConfigLoc.T("INFO_020"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_021"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_015"),
            Config.ConfigLoc.T("INFO_022")),

        // ★ v0.2.1326（同上）：碎屑储的群攻能力「弱」→ **无**（`INFO_025` → `INFO_017`）。
        //   她 v0.2.1296 那批削弱里第 3/6/8 回合的**下砸**（`CRUSH_UNDER`，唯一的群攻牌）已经换成打击
        //   ⇒ 现在一张群攻牌都没有。
        ["REGENT_DEBRIS"] = Lines(
            Config.ConfigLoc.T("INFO_023"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_017"),
            Config.ConfigLoc.T("INFO_026"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_027")),

        ["DEFECT_THUNDER"] = Lines(
            Config.ConfigLoc.T("INFO_028"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_029"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006")),
        ["IRONCLAD_STRIKE"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_008"),
            Config.ConfigLoc.T("INFO_009"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006")),

        ["DEFECT_RAINBOW"] = Lines(
            Config.ConfigLoc.T("INFO_030"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_032"),
            Config.ConfigLoc.T("INFO_033"),
            Config.ConfigLoc.T("INFO_034"),
            Config.ConfigLoc.T("INFO_035")),

        ["REGENT_BOMBARD"] = Lines(
            Config.ConfigLoc.T("INFO_036"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_037"),
            Config.ConfigLoc.T("INFO_038"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_039")),

        // ── 二层 ──────────────────────────────────────────
        ["SILENT_ENVENOM"] = Lines(
            Config.ConfigLoc.T("INFO_040"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_041"),
            Config.ConfigLoc.T("INFO_042"),
            Config.ConfigLoc.T("INFO_043"),
            Config.ConfigLoc.T("INFO_015")),

        ["NECROBINDER_SOUL"] = Lines(
            Config.ConfigLoc.T("INFO_044"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_017"),
            Config.ConfigLoc.T("INFO_045"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006")),

        ["DEFECT_CLAW"] = Lines(
            Config.ConfigLoc.T("INFO_028"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_046"),
            Config.ConfigLoc.T("INFO_047"),
            Config.ConfigLoc.T("INFO_048"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_049")),

        ["IRONCLAD_BLOOD"] = Lines(
            Config.ConfigLoc.T("INFO_016"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_050"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_051")),

        ["REGENT_FORGE"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_052"),
            Config.ConfigLoc.T("INFO_053"),
            Config.ConfigLoc.T("INFO_054"),
            Config.ConfigLoc.T("INFO_015"),
            Config.ConfigLoc.T("INFO_055")),

        ["SILENT_SNECKO"] = Lines(
            Config.ConfigLoc.T("INFO_056"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_057"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_035")),

        ["IRONCLAD_JUGGLER"] = Lines(
            Config.ConfigLoc.T("INFO_058"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_059"),
            Config.ConfigLoc.T("INFO_054"),
            Config.ConfigLoc.T("INFO_035")),

        ["REGENT_KING"] = Lines(
            Config.ConfigLoc.T("INFO_028"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_060"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_015"),
            Config.ConfigLoc.T("INFO_039")),

        ["REGENT_MINION"] = Lines(
            Config.ConfigLoc.T("INFO_061"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_062"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_063"),
            Config.ConfigLoc.T("INFO_064")),

        // ── 三层 ──────────────────────────────────────────
        ["SILENT_SHIV"] = Lines(
            Config.ConfigLoc.T("INFO_011"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_052"),
            Config.ConfigLoc.T("INFO_065"),
            Config.ConfigLoc.T("INFO_066"),
            Config.ConfigLoc.T("INFO_006")),

        ["NECROBINDER_ERADICATE"] = Lines(
            Config.ConfigLoc.T("INFO_016"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_017"),
            Config.ConfigLoc.T("INFO_067"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_068")),

        ["DEFECT_AI"] = Lines(
            Config.ConfigLoc.T("INFO_069"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_070"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_068")),

        // ★ 2026-11-15（用户给的原文，放在「易伤战」右边）：
        ["FOOL_TAROT"] = Lines(
            Config.ConfigLoc.T("INFO_071"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_046"),
            // ★ 2026-11-25（用户）：单体高压 ⇒ 3、5、7、9、12～16；群体高压 ⇒ 4、12。
            Config.ConfigLoc.T("INFO_072"),
            Config.ConfigLoc.T("INFO_073"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_039")),
        ["IRONCLAD_VULN"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_046"),
            Config.ConfigLoc.T("INFO_074"),
            Config.ConfigLoc.T("INFO_054"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_075")),

        ["REGENT_COLORLESS"] = Lines(
            Config.ConfigLoc.T("INFO_061"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_052"),
            Config.ConfigLoc.T("INFO_076"),
            Config.ConfigLoc.T("INFO_077"),
            Config.ConfigLoc.T("INFO_006")),

        ["SILENT_BREWER"] = Lines(
            Config.ConfigLoc.T("INFO_023"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_078"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_075"),
            Config.ConfigLoc.T("INFO_079")),

        // ★ 2026-11-09（用户要求补上）：三层静默猎手的**第三套设计「华丽猎」**。
        //   字段与用词照抄用户原文：「循环：8～10 / 单体能力：极强 / 群攻能力：极强 /
        //   单体高压回合：2、3、8、9 / 群体高压回合：9 / 特殊效果类型：全局」。
        //   「全局」= 特殊效果「压制」（她每打出华丽收场，就把一张虚空塞进**所有玩家**的抽牌堆顶）。
        // ── 观者（用户 2026-11-16 给的原文）──────────────────────────────────────
    ["WATCHER_CREATE"] = Lines(
        Config.ConfigLoc.T("INFO_080"),
        Config.ConfigLoc.T("INFO_012"),
        Config.ConfigLoc.T("INFO_003"),
        Config.ConfigLoc.T("INFO_081"),
        Config.ConfigLoc.T("INFO_082"),
        Config.ConfigLoc.T("INFO_006"),
        Config.ConfigLoc.T("INFO_039")),
    // ★ v0.2.746（用户 2026-11-17 给的数据）：一层 1 号「预见观」。
    //   用户原话：「这里群攻就写集火，因为碰撞连击」⇒ 群攻能力这一栏写「集火」。
    ["WATCHER_FORESIGHT"] = Lines(
        Config.ConfigLoc.T("INFO_044"),
        Config.ConfigLoc.T("INFO_012"),
        Config.ConfigLoc.T("INFO_083"),
        Config.ConfigLoc.T("INFO_050"),
        Config.ConfigLoc.T("INFO_005"),
        Config.ConfigLoc.T("INFO_006")),
    // ★ v0.2.902（用户 2026-11-23）：一层 2 号「疾风观」。
    //   ⚠ 用户只给了剧本**没有给这张能力面板**，下面除「循环」外是我按剧本读出来的暂定值，
    //   等用户给口径直接改这一块即可。
    //   · 循环：用户「之后 6～9 循环」；
    //   · 单体高压回合：用户 2026-11-23 第六轮调成 `3、5、7、9`（第 3 回合那套「化体为空 + 双疾风连击 + 打击」挪上来）；
    //   · 群体高压回合：用户 2026-11-23 订正「改成无」（她的群体伤害只有第 4/7 回合那张 0 费「供奉」）；
    //     特殊效果只在「疾风连击」造成未被格挡伤害时触发 ⇒ 单体。
    ["WATCHER_FLURRY"] = Lines(
        Config.ConfigLoc.T("INFO_001"),
        Config.ConfigLoc.T("INFO_012"),
        Config.ConfigLoc.T("INFO_008"),
        Config.ConfigLoc.T("INFO_084"),
        Config.ConfigLoc.T("INFO_005"),
        Config.ConfigLoc.T("INFO_006")),
    // ★ v0.2.735（用户 2026-11-17 给的数据）：二层 2 号「保留观」。
    //   用户原文的「循环：」后面是空的，按她剧本实际循环的 6～9 填（`WatcherRetainScript.LoopFrom=6, LoopLength=4`），
    //   若口径不同直接改这一行即可。
    ["WATCHER_RETAIN"] = Lines(
        Config.ConfigLoc.T("INFO_001"),
        Config.ConfigLoc.T("INFO_024"),
        Config.ConfigLoc.T("INFO_046"),
        Config.ConfigLoc.T("INFO_085"),
        Config.ConfigLoc.T("INFO_082"),
        Config.ConfigLoc.T("INFO_006")),
    // ★ v0.2.757（用户 2026-11-18 给的数据）：三层 3 号「红蓝观」。
    ["WATCHER_RUSHDOWN"] = Lines(
        Config.ConfigLoc.T("INFO_086"),
        Config.ConfigLoc.T("INFO_024"),
        Config.ConfigLoc.T("INFO_087"),
        Config.ConfigLoc.T("INFO_088"),
        Config.ConfigLoc.T("INFO_089"),
        Config.ConfigLoc.T("INFO_090")),

    ["WATCHER_OMEGA"] = Lines(
        Config.ConfigLoc.T("INFO_091"),
        Config.ConfigLoc.T("INFO_024"),
        Config.ConfigLoc.T("INFO_052"),
        Config.ConfigLoc.T("INFO_092"),
        Config.ConfigLoc.T("INFO_093"),
        Config.ConfigLoc.T("INFO_006")),
    ["WATCHER_DIVINITY"] = Lines(
        Config.ConfigLoc.T("INFO_094"),
        Config.ConfigLoc.T("INFO_024"),
        Config.ConfigLoc.T("INFO_046"),
        Config.ConfigLoc.T("INFO_095"),
        Config.ConfigLoc.T("INFO_096"),
        Config.ConfigLoc.T("INFO_006")),
    // ★ 2026-12-04（用户更新）：华丽猎的能力面板改成以「不定」为主 ——
    //   她走真牌堆 + 自己的 AI，出手顺序由当下手牌决定，循环与高压回合都没法固定列出。
    ["SILENT_GRAND_FINALE"] = Lines(
            Config.ConfigLoc.T("INFO_097"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_052"),
            Config.ConfigLoc.T("INFO_098"),
            Config.ConfigLoc.T("INFO_099"),
            Config.ConfigLoc.T("INFO_006")),

        // ★ 2026-11-10（用户给的能力面板）：二层亡灵契约师 2 号「虚无骨」。
        //   字段与用词照抄用户原文：循环 7～10 / 单体能力 极强 / 群攻能力 很强 /
        //   单体高压回合 4、7、9 / 群体高压回合 4、7 / 特殊效果类型 全局。
        //   「全局」= 特殊效果「虚空之唤」给**所有玩家**的**所有卡牌**上虚无。
        ["NECROBINDER_FLESH"] = Lines(
            Config.ConfigLoc.T("INFO_094"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_046"),
            Config.ConfigLoc.T("INFO_100"),
            Config.ConfigLoc.T("INFO_101"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_063"),
            Config.ConfigLoc.T("INFO_068")),

        ["NECROBINDER_ETHEREAL"] = Lines(
            Config.ConfigLoc.T("INFO_102"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_032"),
            Config.ConfigLoc.T("INFO_103"),
            Config.ConfigLoc.T("INFO_104"),
            Config.ConfigLoc.T("INFO_015")),

        ["NECROBINDER_OSTY"] = Lines(
            Config.ConfigLoc.T("INFO_061"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_025"),
            Config.ConfigLoc.T("INFO_105"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_039")),

        ["DEFECT_EVENT"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_046"),
            Config.ConfigLoc.T("INFO_106"),
            Config.ConfigLoc.T("INFO_107"),
            Config.ConfigLoc.T("INFO_035"),
            Config.ConfigLoc.T("INFO_108")),

        ["IRONCLAD_BOULDER"] = Lines(
            Config.ConfigLoc.T("INFO_044"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_109"),
            Config.ConfigLoc.T("INFO_043"),
            Config.ConfigLoc.T("INFO_006")),

        // ★ 2026-11-29（三层 3 号「添柴战」IRONCLAD_EMBER，粉丝投稿）：
        //   这一栏的数字是**我先按剧本推的占位**（用户还没给正式数据）⇒ 等他给了照抄，格式与其它条目完全一样。
        //   依据：她这一套**一张群攻牌都没有**（灰烬打击 / 欺凌 / 全身撞击 / 双重打击都是单体），
        //   高压回合 = 打「灰烬打击」的 4、6、8、9（伤害随双方消耗堆成长）。
        ["IRONCLAD_EMBER"] = Lines(
            Config.ConfigLoc.T("INFO_110"),
            Config.ConfigLoc.T("INFO_031"),
            Config.ConfigLoc.T("INFO_017"),
            Config.ConfigLoc.T("INFO_111"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_015")),

        ["REGENT_STAR"] = Lines(
            Config.ConfigLoc.T("INFO_023"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_052"),
            Config.ConfigLoc.T("INFO_112"),
            Config.ConfigLoc.T("INFO_113"),
            Config.ConfigLoc.T("INFO_015")),

        // ★ 2026-11-10（用户设计「抉择储」）：这一栏的数字是**我先按剧本推的占位**，
        //   用户还没给正式数据 ⇒ 等他给了照抄（格式与其它条目完全一样）。
        ["REGENT_CHOICE"] = Lines(
            Config.ConfigLoc.T("INFO_114"),
            Config.ConfigLoc.T("INFO_012"),
            Config.ConfigLoc.T("INFO_003"),
            Config.ConfigLoc.T("INFO_115"),
            Config.ConfigLoc.T("INFO_116"),
            Config.ConfigLoc.T("INFO_006")),

        ["DEFECT_STATUS"] = Lines(
            Config.ConfigLoc.T("INFO_001"),
            Config.ConfigLoc.T("INFO_024"),
            Config.ConfigLoc.T("INFO_046"),
            Config.ConfigLoc.T("INFO_117"),
            Config.ConfigLoc.T("INFO_005"),
            Config.ConfigLoc.T("INFO_006"),
            Config.ConfigLoc.T("INFO_118")),
    };

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    /// <summary>这个 Boss 的信息框正文（多行）；没登记返回 null。</summary>
    internal static string? TextOf(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        try { return Info.TryGetValue(key!, out var text) ? text : null; }
        catch { return null; }
    }
}
