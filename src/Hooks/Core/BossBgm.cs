using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace CharacterBosses.Core;

/// <summary>
/// **Boss 战背景音乐**（用户 2026-10-28 定稿；对照表见 <c>docs/plans/config-ui-and-bgm.md</c> §B）。
///
/// 三种来源（配置项 A3，见 <see cref="BossConfig.BgmSource"/>）：
///   ① **原版其他 Boss 的音乐**（默认）—— 走二代 FMOD：`PlayCustomMusic(事件名)`；
///   ② **一代 Boss 音乐** —— 三首 ogg（打进 PCK），自己建 `AudioStreamPlayer` 播，同时压掉 FMOD；
///   ③ 自制音乐 —— 锁定关闭，按①处理。
///
/// ── 实证（反编译 `NRunMusicController` / 各原版 Boss 的 `EncounterModel.CustomBgm`）──
///   · 战斗开始时 `CombatManager` 若 `Encounter.HasBgm` 就 `PlayCustomMusic(Encounter.CustomBgm)`；
///   · `PlayCustomMusic(s)` = `stop_music` + `update_music(s)`，**传的是完整事件名**，例如
///     `event:/music/act1_boss_the_kin`（这些字符串直接把原版遭遇的 `CustomBgm` 抄过来了，不是猜的）；
///   · **曲目分段**走 `UpdateMusicParameter("<boss>_progress", 值)` → `update_music_parameter`：
///       - 女王 `queen_progress`：1 = 一阶段（火炬头还活着）、2 = 火炬头死后（二阶段）、5 = 死亡；
///       - 无厌沙虫 `insatiable_progress`：原版只在死亡时写 10（0→10 是「越来越激昂」的层进）；
///       - 墨影幻灵 `vantom_progress`：1 = 平静、2/3 = 蓄力、**3 = 肢解的重音**、5 = 死亡。
///     ⚠ 这些分段参数**实测对「我们自己播的曲目」完全无效**（2026-10-28 三场），
///       见文件下方「曲目分段」那一段的说明 —— 唯一有效的手段是换曲目。
///     （以上取值全部来自反编译原版 Boss 的 `UpdateMusicParameter` 调用点，不是估的。）
///
/// ⚠ **幕次守卫**：这些事件分别只存在于 `actN_*.bank` 里（`ActModel.MusicBankPaths` 只会加载**当前幕**
///   的 bank），所以「第二幕的事件名在第一幕硬播」= 找不到事件。一旦先 `stop_music` 再播不出来，
///   结果就是**整场没音乐**（用户 2026-10-28 实测过一模一样的症状）。因此这里每一首曲目都带
///   「它属于第几幕」，幕不对就**不接管**，让原版音乐继续放。
/// </summary>
public static class BossBgm
{
    /// <summary>
    /// 一条二代曲目：FMOD 事件名 + 它所在的幕（-1 = 任何幕都能播）+ 中文名（写日志用）。
    /// </summary>
    private readonly record struct Track(string Event, int Act, string Name)
    {
        /// <summary>「不接管」：留空事件名，让原版音乐照常播放。</summary>
        public bool IsKeepVanilla => string.IsNullOrEmpty(Event);
    }

    /// <summary>不接管（保持原版默认 Boss 音乐）。</summary>
    private static readonly Track KeepVanilla = new(string.Empty, -1, "（保持原版默认 Boss 音乐）");

    /// <summary>
    /// A3 选项①：**我们的遭遇 → 原版其他 Boss 的曲目**（用户 2026-10-28 的对照表，逐行对应）。
    ///
    /// 事件名一律取自原版同类遭遇的 `CustomBgm`：
    ///   同族小队 `the_kin` / 墨影幻灵 `vantom` / 瀑布巨兽 `waterfall_giant` / 灵魂异鱼 `soul_fysh`
    ///   / 帝皇蟹 `kaiser_crab` / 无厌沙虫 `the_insatiable` / 女王 `queen`。
    ///
    /// 「其余全部 ⇒ 永世沙漏」：原版 `AeonglassBoss.CustomBgm` 就是 `act3_boss_queen`
    /// 没有单独指定曲目的 Boss 走 <see cref="DefaultForAct"/>（一层瀑布巨兽 / 二层帝皇蟹 / 三层女王）。
    /// </summary>
    private static readonly Dictionary<string, Track> FmodByEncounter = new(StringComparer.Ordinal)
    {
        // ── 第一幕 ──
        ["IRONCLAD_ANGER_BOSS_ENCOUNTER"]     = new("event:/music/act1_boss_the_kin",            0, "同族小队"),
        // ★★★ 2026-12-15（用户：「让碎屑储会使用墨影幻灵的 bgm，且一样随回合变化
        //   （这两个 boss 的攻击节奏很像）」）——**换回墨影幻灵**（v0.2.378 曾因为它那套
        //   `vantom_progress` 参数在「我们自己播的曲目」上不生效而换成瀑布巨兽；
        //   本版改用它的原曲 `act1_boss_vantom` + 它自己的参数名，见下面的 `VantomParam`）。
        ["REGENT_DEBRIS_BOSS_ENCOUNTER"]      = new("event:/music/act1_boss_vantom",            0, "墨影幻灵"),
        ["DEFECT_DARK_BOSS_ENCOUNTER"]        = new("event:/music/act1_b_boss_waterfall_giant",   0, "瀑布巨兽"),
        // ★ 2026-12-11（用户：「让轰击储 boss 战用仪式兽的音乐，进二阶段后改用仪式兽 2 阶段的音乐」）：
        //   仪式兽是原版**第一幕** Boss，`CustomBgm = event:/music/act1_boss_ceremonial_beast`
        //   （和轰击储同属第一幕 ⇒ 同一套 bank，守卫不会拒）。二阶段用它的
        //   `ceremonial_beast_progress` 参数切段 —— ⚠ 这首的段号是「一阶段 0 / 二阶段 1 / 死亡 5」，
        //   和女王那首的 1 / 2 不一样，见 `CeremonialPhase1` 的说明（v0.2.1302 订正）。
        ["REGENT_BOMBARD_BOSS_ENCOUNTER"]     = new("event:/music/act1_boss_ceremonial_beast",    0, "仪式兽"),
        // ★★ v0.2.1260（用户 2026-12-17：「不能用乐加维林族母或者永世沙漏的音乐吗？」）：
        //   **恢复**第一幕这六只（灾厄骨 / 血肉骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观）用
        //   `event:/music/act1_b_boss_lagavulin_matriarch`（「乐加维林族母」）。
        //
        //   v0.2.1259 判它「放不出声、没有专属曲」是**错的**，真正坏掉的是我们自己的 bank 探测：
        //     · 探 bank 用的 `load_act_bank(bank, 事件)` 会把本幕**已经载着**的 bank 再载一次 ⇒ FMOD 拒收 ⇒
        //       proxy 打 `music bank failed to load: res://banks/desktop/act1_a1.bank`，
        //       并且本幕自己的 bank 被换掉 ⇒ 战后还原报 `cannot find music path: event:/music/act1_a1_v1`，
        //       整张地图没音乐。**症状全是我们探坏了 bank 造成的**，不是这首曲子放不出声。
        //     · 这首事件**真实存在**。权威依据：用游戏自带的 `fmodstudio.dll` 逐个 bank 枚举事件
        //       （`.tmp\acestep-bank-events.py`，脚本输出见 `docs\plans\sts2-vanilla-music-extraction.md`）——
        //       `event:/music/act1_b_boss_lagavulin_matriarch` 同时存在于 **`act1_b1.bank` 与 `act1_b2.bank`**；
        //       抽取产物里也有它的三个 cue：`STS2_Underdocks_LagavulinMatriarch_Main_v1`（196.61 s）/
        //       `_Sleeping_v1`（65.54 s）/ `_Transit_v1`（`D:\AI\acestep\vanilla\wav\manifest.tsv`）。
        //     · ⚠ 更正（v0.2.1575 复核，用户 2026-12-23 问「原版每个 Boss 都有独属于自己的胜利音乐吗」时
        //       顺手把 12 个原版 Boss 遭遇全反编译了一遍）：`LagavulinMatriarchBoss` **是**写了 `CustomBgm`
        //       的 —— `public override string CustomBgm => "event:/music/act1_b_boss_lagavulin_matriarch";`
        //       （和其余 11 个原版 Boss 遭遇一样）。这里以前写的「没写 CustomBgm」是**错的**。
        //       原版 12 个 Boss 遭遇**每一个**都 override 了 `CustomBgm`，各自一支曲 + 各自一个
        //       `*_progress` 参数（`lagavulin_progress` / `the_kin_progress` / `vantom_progress` /
        //       `ceremonial_beast_progress` / `waterfall_giant_progress` / `soulfysh_progress` /
        //       `kaiser_crab_progress` / `insatiable_progress` / `knowledge_demon_progress` /
        //       `queen_progress` / `test_subject_progress` / `aeonglass_progress`），
        //       死亡时把**自己的**那一个写成 5 = 属于它自己的胜利/死亡段。
        //   ⇒ bank 侧的处理见 <see cref="EventBanks"/> / <see cref="EventAvailable"/>：按静态表定位 bank，
        //     **本幕已载的 bank 里就有的事件一律不再调 `load_act_bank`**（那次「探测」就是事故根因）。
        ["NECROBINDER_DOOM_BOSS_ENCOUNTER"]   = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),
        ["NECROBINDER_FLESH_BOSS_ENCOUNTER"]  = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),
        ["SILENT_SLY_BOSS_ENCOUNTER"]         = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),
        ["SILENT_SNAKEBITE_BOSS_ENCOUNTER"]   = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),
        ["WATCHER_FORESIGHT_BOSS_ENCOUNTER"]  = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),
        ["WATCHER_FLURRY_BOSS_ENCOUNTER"]     = new("event:/music/act1_b_boss_lagavulin_matriarch", 0, "乐加维林族母"),

        // 一层「奇巧猎」：**v0.2.514 起不再保持原版**。
        // 原版的乐加维林族母没有专属曲目（进 Boss 房放的是本幕默认音乐），而用户 2026-11-08 要求
        // 「所有**没有单独指定**音乐的 Boss 都要在 Boss 战里放音乐，默认一层=瀑布巨兽 / 二层=帝皇蟹 / 三层=女王」
        // ⇒ 这里删掉 KeepVanilla，让它走 <see cref="DefaultForAct"/>（一层 = 瀑布巨兽）。
        // ⚠ 保持原版时有一个副作用：我们自己不接管音乐 ⇒ `_playing` 为空 ⇒ 打死 Boss 时
        //   `OnLastBossDied` 直接返回，**死亡/胜利段落（胜利音效）也不会播**。
        //   仆从储就是这么暴露出来的（用户 2026-11-08：「击败仆从储时没有放胜利音效」）。

        // ── 第二幕（用户 2026-10-28 定稿：**二层全部 Boss 统一用帝皇蟹**）──
        // 原本「物理机 / 放血战 = 无厌沙虫（按玩家血量驱动 progress）」，但实测两条参数路线
        // （事件内 `update_music_parameter`、全局 `update_global_parameter`）都是「返回成功、
        // 音乐毫无变化」—— 沙虫那首的 5 个 Layer 是同一事件内部的层，原版只在死亡时写一次 10，
        // 很可能那条也没接线。所以这一档按用户口径改成帝皇蟹（唯一确认有效的手段是换曲目）。
        ["SILENT_ENVENOM_BOSS_ENCOUNTER"]     = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        ["NECROBINDER_SOUL_BOSS_ENCOUNTER"]   = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        ["REGENT_FORGE_BOSS_ENCOUNTER"]       = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        // 二层储君的第二套设计「征服者储君」（用户 2026-11-02）：沿用二层统一的帝皇蟹
        ["REGENT_KING_BOSS_ENCOUNTER"]   = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        ["DEFECT_CLAW_BOSS_ENCOUNTER"]        = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        ["IRONCLAD_BLOOD_BOSS_ENCOUNTER"]     = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        // 二层铁甲战士的第二套设计「杂耍战」（用户 2026-11-02）：沿用二层统一的帝皇蟹
        ["IRONCLAD_JUGGLER_BOSS_ENCOUNTER"]  = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),
        ["SILENT_SNECKO_BOSS_ENCOUNTER"]      = new("event:/music/act2_boss_kaiser_crab",        1, "帝皇蟹"),

        // ── 第三幕 ──
        ["SILENT_BREWER_BOSS_ENCOUNTER"]      = new("event:/music/act3_boss_queen",              2, "女王"),
        ["IRONCLAD_VULN_BOSS_ENCOUNTER"]      = new("event:/music/act3_boss_queen",              2, "女王"),
        // 三层亡灵契约师的第二套设计「养手骨」（用户 2026-11-03）：沿用三层女王
        ["NECROBINDER_OSTY_BOSS_ENCOUNTER"]   = new("event:/music/act3_boss_queen",              2, "女王"),

        // ★★ v0.2.1260：**恢复**第三幕储君 / 观者系用 `event:/music/act3_boss_aeonglass`（「永世沙漏」）。
        //   同一个误判：v0.2.1259 只看「原版 `AeonglassBoss.CustomBgm` 写的是 `act3_boss_queen`」
        //   就断言「根本没有 aeonglass 这个事件」—— 错。权威依据（`.tmp\acestep-bank-events.py`
        //   用游戏自带 `fmodstudio.dll` 逐 bank 枚举）：
        //     `event:/music/act3_boss_aeonglass` 同时存在于 **`act3_a1.bank` 与 `act3_a2.bank`**；
        //     抽取产物里有它的 cue：`STS2_Glory_AeonGlass_v1_Loop`（196.61 s）+ `_v3_Intro`（8.19 s）。
        //   ⇒ 而且这两份正是第三幕自己加载的 bank，**播它根本不用换 bank**（见 <see cref="EventAvailable"/>）。
        //   原版只是「自己选了女王那首给永世沙漏用」，事件本身一直在。
        //   ⚠ 神格观这一行只有在**没开本模组的自制音乐**（`BossConfig.CustomBgm` 关闭）时才会用到 ——
        //     开着的时候她会在 `Begin()` 里被四段自制曲抢先接管（见上面那道闸门之前的判断）。
        ["REGENT_COLORLESS_BOSS_ENCOUNTER"]   = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
        ["REGENT_STAR_BOSS_ENCOUNTER"]        = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
        ["REGENT_CHOICE_BOSS_ENCOUNTER"]      = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
        ["WATCHER_DIVINITY_BOSS_ENCOUNTER"]   = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
        ["WATCHER_OMEGA_BOSS_ENCOUNTER"]      = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
        ["WATCHER_RUSHDOWN_BOSS_ENCOUNTER"]   = new("event:/music/act3_boss_aeonglass",           2, "永世沙漏"),
    };

    /// <summary>
    /// **没有单独指定曲目的 Boss 用的默认曲**（用户 2026-11-08）：
    ///   第一幕 = 瀑布巨兽 / 第二幕 = 帝皇蟹 / 第三幕（及以后）= 女王。
    ///
    /// 以前这里只有一条「其余全部 ⇒ 永世沙漏」（= 女王那首，属于第三幕）⇒ **第二幕那些没指定曲目的
    /// Boss（例如仆从储）会因为「曲目属于别的幕」被判成不接管**：
    ///   · 整场没有我们的音乐（日志：`曲目「永世沙漏」属于第 3 幕，当前是第 2 幕 ⇒ 不接管`）；
    ///   · 而且连带 **没有胜利音效** —— 死亡段落（胜利音）是靠 `_playing` 那首曲子发
    ///     `<boss>_progress = 5` 的，没接管就没有 `_playing`，`OnLastBossDied` 直接返回。
    /// </summary>
    private static Track DefaultForAct(int act)
    {
        if (act <= 0) return new("event:/music/act1_b_boss_waterfall_giant", 0, "瀑布巨兽");
        if (act == 1) return new("event:/music/act2_boss_kaiser_crab", 1, "帝皇蟹");
        return new("event:/music/act3_boss_queen", 2, "女王");
    }

    // ══════════════════════════════════════════════════════════════════════
    // ★★ v0.2.1260：**FMOD 曲目白名单**（防「接管了却没声」再发生）
    //
    // 事故（用户 2026-12-16：「刚刚我打 1 层预见观怎么没 bgm？」）：
    //   · `PlayCustomMusic(x)` = `stop_music` + `update_music(x)` —— **先把原版音乐停掉**；
    //   · 一旦 `x` 这一场真放不出来，整场就是**一声不响**（原版被停 + 我们的没有）。
    //
    // ★★ v0.2.1259 对这起事故的归因**是错的**：当时说「乐加维林族母 / 永世沙漏这两首根本不存在、
    //   放不出声」，于是把它们从表里删了。实际证据（v0.2.1260 复查）：
    //     · 用游戏自带的 `fmodstudio.dll` 逐个 bank 枚举事件（`.tmp\acestep-bank-events.py`）⇒
    //       `event:/music/act1_b_boss_lagavulin_matriarch` 在 `act1_b1.bank` + `act1_b2.bank`；
    //       `event:/music/act3_boss_aeonglass` 在 `act3_a1.bank` + `act3_a2.bank` —— **两首都在**；
    //     · 抽取产物 `D:\AI\acestep\vanilla\wav\` 里有这两首的 cue（`manifest.tsv`：LagavulinMatriarch
    //       Main/Sleeping/Transit、Glory_AeonGlass_v1_Loop/v3_Intro）；
    //     · 真正的故障是**我们自己的 bank 探测**：`load_act_bank` 会把本幕已载的 bank 再载一次 ⇒
    //       `music bank failed to load: .../act1_a1.bank` + 本幕 bank 被换掉 ⇒ 战后地图没音乐。
    //   （「原版 `LagavulinMatriarchBoss` 没有 `CustomBgm`」这条**是错的** —— v0.2.1575 复核：
    //     它 `public override string CustomBgm => "event:/music/act1_b_boss_lagavulin_matriarch";`
    //     「原版 `AeonglassBoss.CustomBgm`」是 `"event:/music/act3_boss_aeonglass"`，也不是女王那首。
    //     12 个原版 Boss 遭遇全都 override 了 `CustomBgm`。）
    //
    // ⇒ 白名单的用途不变：**只允许填下面这几首「确认存在于某个 bank 且能放出声」的事件**。
    //   底表见 <see cref="EventBanks"/>（事件 → 所在 bank，来自上面那次枚举）。
    //   表里出现名单外的事件时：不接管、**连 bank 都不去探**，改落本幕默认曲，并打一行醒目的日志。
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>**已确认能出声**的二代 FMOD 曲目（白名单）。表里只能用这些。</summary>
    private static readonly HashSet<string> VerifiedEvents = new(StringComparer.Ordinal)
    {
        // 第一幕：原版同族小队 / 墨影幻灵 / 仪式兽 / 瀑布巨兽 / 灵魂异鱼 / **乐加维林族母**
        //   （后三首是「b」套 bank `act1_b1/b2` 的；前三首在 `act1_a1/a2`）
        "event:/music/act1_boss_the_kin",
        "event:/music/act1_boss_vantom",
        "event:/music/act1_boss_ceremonial_beast",
        "event:/music/act1_b_boss_waterfall_giant",
        "event:/music/act1_b_boss_soul_fysh",
        "event:/music/act1_b_boss_lagavulin_matriarch",   // ★ v0.2.1260 恢复（act1_b1.bank / act1_b2.bank）
        // 第二幕
        "event:/music/act2_boss_kaiser_crab",
        "event:/music/act2_boss_knowledge_demon",
        "event:/music/act2_boss_the_insatiable",
        // 第三幕
        "event:/music/act3_boss_queen",
        "event:/music/act3_boss_test_subject",
        "event:/music/act3_boss_aeonglass",               // ★ v0.2.1260 恢复（act3_a1.bank / act3_a2.bank）
    };

    /// <summary>这首事件在白名单里吗（不在 ⇒ 绝不接管）。</summary>
    private static bool IsVerifiedEvent(string? evt)
        => !string.IsNullOrEmpty(evt) && VerifiedEvents.Contains(evt!);

    /// <summary>「表里填了白名单以外的曲目」这条告警每个遭遇只打一次。</summary>
    private static readonly HashSet<string> WarnedUnverified = new(StringComparer.Ordinal);


    /// <summary>
    /// A3 选项②：一代曲目（PCK 里的 `res://` 路径）。
    ///
    /// ★ 用户 2026-10-31：「选②时**所有** boss 都用一代音乐，而不是只有三个机器人；都用自己所在层的」。
    ///   ⇒ 默认按**幕**选：一层 → `STS_Boss1`、二层 → `STS_Boss2`、三层 → `STS_Boss3`（四层及以后沿用三层）。
    ///   下面这张表只是**个别覆盖**（现有三只故障机器人正好与按幕一致，留着以备以后要特例）。
    /// </summary>
    private static readonly Dictionary<string, string> OggByEncounter = new(StringComparer.Ordinal)
    {
        ["DEFECT_DARK_BOSS_ENCOUNTER"] = Gen1Ogg(0),
        ["DEFECT_CLAW_BOSS_ENCOUNTER"] = Gen1Ogg(1),
        ["DEFECT_AI_BOSS_ENCOUNTER"]   = Gen1Ogg(2),
    };

    /// <summary>第几次幕（0 起）对应的一代曲；PCK 里只有三首，幕数超了沿用第三首。</summary>
    private static string Gen1Ogg(int act)
    {
        int a = act < 0 ? 0 : (act > 2 ? 2 : act);
        return $"res://CharacterBosses/audio/STS_Boss{a + 1}_NewMix_v1.ogg";
    }

    /// <summary>这个遭遇该用哪首一代曲：先查覆盖表，再按幕。</summary>
    private static string Gen1OggFor(string? encounterEntry, int act)
    {
        if (!string.IsNullOrEmpty(encounterEntry)
            && OggByEncounter.TryGetValue(encounterEntry!, out var hit)) return hit;
        return Gen1Ogg(act);
    }

    // ── 曲目分段（FMOD 事件内参数） ─────────────────────────
    //
    // ⚠ 2026-10-28 实测结论：这些 `<boss>_progress` 参数在**我们自己播的曲目上不起作用**
    //   （事件内 `update_music_parameter` 与全局 `update_global_parameter` 都返回成功、音乐毫无变化；
    //    无厌沙虫那首的 5 个 Layer 本就在同一个事件内部，原版也只在死亡时写一次 10）。
    //   保留女王这一处调用是为了**和原版保持一致**（原版 Boss 也是这么写的），
    //   但**不要**再基于它设计新效果 —— 唯一确认有效的手段是换曲目（`PlayCustomMusic`）。
    //   （碎屑储原来还有一处 `vantom_progress` 的「彗星重音」，同理无效，2026-10-28 已删。）

    private const string QueenParam = "queen_progress";

    /// <summary>乐加维林族母曲目的分段参数（★ v0.2.1610：默认 0 = 沉睡段，几乎没声音；1 = 正曲）。</summary>
    private const string LagavulinParam = "lagavulin_progress";

    /// <summary>乐加维林族母曲目「战斗段」（离线实测唯一有声音的那一段）。</summary>
    private const float LagavulinFightSection = 1f;

    /// <summary>墨影幻灵曲目的分段参数（1 = 平静 / 2 = 蓄力 / 3 = 重音（肢解=她的彗星）/ 5 = 死亡）。</summary>
    // ★★★ 2026-12-15：**改回 `vantom_progress`**（原来这里被临时写成 `waterfall_giant_progress`，
    //   那是 v0.2.379 换成瀑布巨兽时的权宜之计）。现在碎屑储用的就是墨影幻灵的原曲
    //   `event:/music/act1_boss_vantom`（在 `act1_a1/a2.bank`，已进 `VerifiedEvents` 与 `EventBanks`；
    //   本幕若是 b 套 bank，`EventAvailable` 会走「额外载一份 bank」那条路），
    //   参数自然是它自己的 `vantom_progress`（反编译 `Vantom`：1 / 2 / 3 / 5）。
    private const string VantomParam = "vantom_progress";

    /// <summary>女王的「一阶段」（火炬头还活着）。</summary>
    private const float QueenPhase1 = 1f;

    /// <summary>女王的「二阶段」（火炬头死后）—— 炼药猎喝了/触发了瓶中精灵就切这一段。</summary>
    private const float QueenPhase2 = 2f;

    /// <summary>
    /// 仪式兽那首的段落参数（★ 2026-12-11，轰击储用它）。
    ///
    /// ⚠⚠ **v0.2.1302 订正：这首曲子的段号和女王那首不是同一套编号，不能照抄「1 → 2」。**
    ///   用户 2026-12-15：「轰击储怎么一进战斗就开始放仪式兽 2 阶段的音乐了」——
    ///   根因就是 v0.2.1211 按「女王 1 → 2」的语义给这首曲子发 1，而仪式兽的 **1 恰好就是二阶段**。
    ///
    /// 权威依据（反编译 + 游戏自带 `fmodstudio.dll` 读参数描述，脚本 `.tmp/bgm-param-labels.py`）：
    ///   ① FMOD 参数描述：`ceremonial_beast_progress` = **连续浮点 0~5、默认 0**（没有 label、不是量化参数；
    ///      同一首的另一个参数 `ringing` 是 0~1 的昏鸣音效开关）。
    ///   ② 原版 `NCeremonialBeastBgVfx.UpdateVfxAndMusic`（背景特效）**进二阶段之后才写这个参数**：
    ///      `creature.Monster is CeremonialBeast { IsInSecondPhase: false }` ⇒ **直接 return，一个字节都不写**
    ///      （一阶段音乐 = 参数默认值 0）；进了二阶段（`CeremonialBeast.SetStunned` 里
    ///      `IsInSecondPhase = true`，即被犁砸晕那一刻）才写 **1**（HP > 33% 写 1、≤ 33% 也写 1）；
    ///      倒下才写 **5**。⇒ **0 = 一阶段、1 = 二阶段、5 = 死亡**。
    ///   ③ 对照同一套参数机制的原版 Boss：`queen_progress` 在 `AfterAddedToRoom` 写 **1**、火炬头死后 2、
    ///      自己死 5；`vantom_progress` 写 1（常态）/ 2（`InkyLanceMove` 蓄力）/ 3（重击肢解）/
    ///      5（`AfterDeath`）。⇒ 只有仪式兽这首是「一阶段不发（默认 0）、二阶段发 1」。
    /// </summary>
    private const string CeremonialParam = "ceremonial_beast_progress";

    /// <summary>仪式兽的一阶段 = **0**（原版一阶段根本不下发这个值，默认就是 0）。</summary>
    private const float CeremonialPhase1 = 0f;

    /// <summary>仪式兽的二阶段（`IsInSecondPhase` 之后原版写的就是 1）。</summary>
    private const float CeremonialPhase2 = 1f;

    // ── 运行期状态 ─────────────────────────────────────────

    private static AudioStreamPlayer? _player;

    /// <summary>我们起的曲目（FMOD 事件名 / ogg 路径）。非空 ⇒ FMOD 那边**可能还在响**，迟早要还原。</summary>
    private static string? _playing;

    /// <summary>这一场我们「算不算」还占着音乐（分段推进、重复切换判定用它）。</summary>
    private static bool _claimed;

    private static string? _playingEncounter;
    private static bool _queenPhase2;

    /// <summary>仪式兽那首是不是已经切到二阶段（轰击储醒来之后）。</summary>
    private static bool _ceremonialPhase2;

    /// <summary>延迟还原的截止时刻（<c>Time.GetTicksUsec()</c>，0 = 没有待办）。</summary>
    private static long _restoreAtUsec;

    /// <summary>我们是在**哪一份战斗状态**里接管的（用来区分「同一场」和「新的另一场」）。</summary>
    private static object? _claimedCombat;

    /// <summary>「本幕音乐库」这行诊断每局只打一次。</summary>
    private static bool _loggedBanks;

    /// <summary>「本场遭遇自己有专属曲目」这条日志每局只打一次（不然多 Boss 会刷屏）。</summary>
    private static bool _loggedVanillaBgmFight;

    /// <summary>
    /// 历史遗留：v0.2.209 曾用它做「死亡后延迟 N 毫秒才还原」，实测**没有胜利音乐**（见
    /// <see cref="OnLastBossDied"/> 的说明），现已改为当场还原。保留常量只为让老注释还能读懂。
    /// </summary>
    private const int VictoryKeepMs = 0;

    /// <summary>本次战斗我们接管了音乐没有（没接管就什么都不做，让原版照常放）。</summary>
    internal static bool Active => _claimed && !string.IsNullOrEmpty(_playing);

    /// <summary>战斗开始：按遭遇 + 配置项 A3 切曲目。拿不到控制器就静默跳过。</summary>
    internal static void OnCombatStart(string? encounterEntry)
    {
        try
        {
            // ★★★ v0.2.1624（用户 2026-12-25 联机实测：「有时最后一个 boss 死亡不放胜利音乐」）：
            //   **多人时这个函数一场会被调用 N 次** —— 每只 Boss 的战斗开始钩子都会走进来
            //   （日志实证：10:25:22 一场 7 只，`BGM(华丽猎)` 是 1 次「接管成功」+ 6 次「这一场已经接管过了」）。
            //   而下面这一整块「本场状态清零」以前是**无条件**跑的 ⇒ 第 2~7 次把第 1 次里
            //   `PublishCustomClaim`（自制四段曲接管时）置上的 `_customLayerFight` 清成了 false ⇒
            //   战斗结束时 `PlayDeathSectionThenRestore` 里那句
            //   `if (_customLayerFight && TryPlayCustomVictorySting(reason))` 整段跳过
            //   ⇒ 自制曲那三位（华丽猎《谢幕》/ 神格观《登神》/ 根除骨《肃清》）在多人局里**没有胜利音乐**
            //   （日志实证：10:32:26 直接落到「这首曲目没有已知的死亡段落参数 ⇒ 立刻还原原版音乐」那一支）。
            //   单人只有 1 只 Boss ⇒ 只调 1 次 ⇒ 一直是好的 ⇒ 用户看到的就是「有时」。
            //   ⇒ 同一场战斗里的重复调用一律不碰这些记账（下面那道「这一场已经接管过了」会直接返回）。
            var combatNow = CurrentCombatState();
            bool sameFightAsClaimed = combatNow != null && _claimed
                && string.Equals(_playingEncounter, encounterEntry, StringComparison.Ordinal)
                && ReferenceEquals(_claimedCombat, combatNow);
            if (!sameFightAsClaimed)
            {
                _restoreAtUsec = 0;                       // 又开打了：取消任何待还原
                _fallbackLogged = false;
                _foreignBankLoaded = false;               // 本场还没动过 bank
                // ★ 新的一场战斗 ⇒ 上一场的「死亡段落待还原」全部作废（进阶 10 的三层是连着打两场，
                //   上一场遗留的 `_deathPendingRestore` / 旧计时器会把这一场的胜利音切掉）。
                _deathPendingRestore = false;
                _deathPlaybackScheduled = false;
                _restoreGen++;
                // ★ v0.2.1570：新的一场 ⇒ 清掉上一场「自制曲要补胜利音乐」的记账，嘉豪那场的音乐记账也归零。
                _customLayerFight = false;
                try { Core.NinjaJiahaoBgm.Disarm(); } catch { /* 忽略 */ }
            }
            if (string.IsNullOrEmpty(encounterEntry)) { _playingEncounter = encounterEntry; _queenPhase2 = false; _ceremonialPhase2 = false; return; }

            // ★ 神格观：自制四段分层音乐（2026-12-12）。必须放在下面那道
            //   「遭遇自带专属 BGM ⇒ 不接管」闸门**之前** —— 神格观自己是有 CustomBgm 的，
            //   不抢在前面就会被那道闸门放过去，四段曲一次都不会响。
            _playingEncounter = encounterEntry;

            // ★ v0.2.1348（用户 2026-12-17）：「嘉豪（三层蕾忍）这场战斗不播放 BGM」——
            //   他打出「艾伦·沃克」时那张牌自己会放音乐，我们再来一首就是二重奏 ⇒ 本场整段不接管。
            //   ★★ v0.2.1572（用户 2026-12-23：「嘉豪忍现在好像在用荣耀普通的音乐。要不给嘉豪忍加上音乐，
            //     **就一直用墨影幻灵最低的那一段**，等艾伦沃克开始放音乐自然就被盖住了」）：
            //     改成给他一首**很轻的底噪式 BGM**（墨影幻灵那首 + 分段固定 0）—— 见
            //     `JiahaoQuietVantomBegin`。他打「艾伦·沃克」时那首照旧自己响，两层叠着听，
            //     他的自然压过这一层。
            if (string.Equals(encounterEntry, NinjaJiahaoBossEncounter, StringComparison.Ordinal))
            {
                // ★★ v0.2.1570：上膛 —— 他倒下 / 战斗结束时把 `NinjaAudio` 那两首自建播放器停掉
                //   （那是蕾忍 mod 自己的播放器、自循环，退战斗都不会停），见 `NinjaJiahaoBgm`。
                try { Core.NinjaJiahaoBgm.Arm(); } catch { /* 纯音频 */ }
                if (BossConfig.BgmSource != BossConfig.BgmGen1Boss)
                {
                    JiahaoQuietVantomBegin(encounterEntry);
                    return;
                }
                // 玩家把 BGM 源选成了「一代 Boss 音乐」⇒ 尊重配置，落到下面通用分支（按幕 = STS_Boss3）。
                Logger.Log("[CharBoss] BGM：嘉豪（NINJA_JIAHAO）＋ BGM 源 = 一代 Boss 音乐 ⇒ 走通用分支");
            }

            // A6 的附加开关（用户 2026-12-13，默认开）：关掉就完全按 ①② 走 ——
            // 不接管，落到下面正常的「① 原版其他 Boss / ② 一代曲」分支。
            if (BossConfig.CustomBgm
                && string.Equals(encounterEntry, WatcherEncounter, StringComparison.Ordinal))
            {
                WatcherLayersBegin(encounterEntry);
                return;
            }

            // ★ 华丽猎（三层静默猎手 3 号，`SILENT_GRAND_FINALE`）：自制四段分层音乐（2026-12-14）。
            //   与上面神格观那条**并列**：按她抽牌堆剩余张数分四段、前三段同一主旋律加声部、
            //   第四段换主旋律、3→4 有衔接、打出华丽收场时一记重击后戛然而止回第 1 段。
            //   实现全在 `SlyBgm.cs`，观者那套 `WatcherXxx` 一个字节都不动。
            //   同样必须放在下面那道「遭遇自带专属 BGM ⇒ 不接管」闸门**之前**。
            if (BossConfig.CustomBgm
                && string.Equals(encounterEntry, SlyBgm.EncounterEntry, StringComparison.Ordinal))
            {
                SlyBgm.Begin(encounterEntry);
                return;
            }

            // ★ 根除骨（三层亡灵契约师 3 号，`NECROBINDER_ERADICATE`）：自制音乐《肃清》（v0.2.1336）。
            //   与上面两条**并列**，实现在 `EradicateBgm.cs`：按**回合**切五段（1/5、2/6、3、4、7），
            //   再按「预借时间」的**计数**叠一条同步循环的声部（10~7 / 6~4 / 3~1 / 触发），
            //   触发时一记重音并锁住「触发」声部到该玩家回合结束。
            //   同样必须放在下面那道「遭遇自带专属 BGM ⇒ 不接管」闸门**之前**。
            if (BossConfig.CustomBgm
                && string.Equals(encounterEntry, EradicateBgm.EncounterEntry, StringComparison.Ordinal))
            {
                EradicateBgm.Begin(encounterEntry);
                return;
            }

            // ⚠ 原版这只 Boss **自己有专属曲目**（`EncounterModel.CustomBgm` 非空 ⇒ `HasBgm`）⇒ 音乐本来
            //   就是它自己在管，我们不要抢。「与原本 Boss 共用匹配池」打开时对手可能是原版女王 / 无厌沙虫 /
            //   墨影幻灵…，抢过来就等于把人家那一首换成我们的兜底曲；往昔之章之类模组的遭遇同理。
            //   （我们自己的遭遇一个都没写 `CustomBgm`，所以正常流程走不到这里。）
            // ★ v0.2.870（用户 2026-11-21：「设置中音乐开启 1 代音乐好像有问题，开启后似乎并不是每场 boss 战
            //   都会把 bgm 替换为 1 代音乐」）：
            //   原因就是下面这道「遭遇自带专属 BGM ⇒ 不接管」的闸门 —— 选②一代曲时它仍然把一部分战斗放过去了
            //   （原版自己的 Boss / 别的模组的遭遇都算「自带 BGM」）⇒ 那些场次照旧放原曲。
            //   既然用户明确选了「一代 Boss 音乐」，就让它**优先于**这道闸门；只有非②模式才继续礼让。
            bool forceGen1 = BossConfig.BgmSource == BossConfig.BgmGen1Boss;
            if (!forceGen1 && CurrentEncounterHasBgm(out string vanillaBgm))
            {
                if (!_loggedVanillaBgmFight)
                {
                    _loggedVanillaBgmFight = true;
                    Logger.Log($"[CharBoss] BGM：本场遭遇自己有专属曲目（{vanillaBgm}）⇒ 不接管，" +
                               "让原版/那个模组自己放（胜利段落也由它自己走）");
                }
                _playingEncounter = encounterEntry;
                return;
            }

            // ⚠ 多人 / 多 Boss 时，**每只 Boss 的战斗开始钩子都会调到这里**（实测 4 只 ⇒ 同一秒 4 行 BGM 日志）。
            //   以前每调一次就 `PlayCustomMusic` 一次，而它是 `stop_music` + `update_music` ⇒ 音乐被从头切 4 遍。
            //   同一场（同一份战斗状态 + 同一个遭遇）已经接管过就直接返回。
            //   ⚠ 必须连**战斗状态**一起比：只比遭遇名的话，中途退出再开一局抽到同一只 Boss 会被误判成
            //     「已经接管过了」⇒ 整场没音乐。
            if (_claimed
                && string.Equals(_playingEncounter, encounterEntry, StringComparison.Ordinal)
                && ReferenceEquals(_claimedCombat, CurrentCombatState()))
            {
                Logger.Log($"[CharBoss] BGM：{encounterEntry} 这一场已经接管过了 ⇒ 不重复切换（{DescribeState()}）");
                return;
            }

            _playingEncounter = encounterEntry;
            _queenPhase2 = false;
            _ceremonialPhase2 = false;
            // ★ v0.2.1329：新的一场 ⇒ 「这一回合的重音 3 已经写过了」的记录必须清掉，否则下一场
            //   打到同一个回合号（第 3 / 7 / 11 … 回合）时会被当成「已经写过」而漏掉重音。
            _vantomAccentTurn = -1;

            // 诊断（每场一次）：本幕用的是哪一套音乐库 —— 决定「战斗结束过渡（Progress=7）」到底存不存在。
            if (!_loggedBanks)
            {
                _loggedBanks = true;
                string loadedBank = "<未知>";
                try { var c0 = FindController(); if (c0 != null) loadedBank = CurrentActBank(c0) ?? "<未知>"; } catch { /* 忽略 */ }
                Logger.Log($"[CharBoss] BGM 本幕音乐库：{string.Join(" | ", StageMusicBanks())}" +
                           $"（此刻载着：{System.IO.Path.GetFileName(loadedBank)}）");
            }

            if (BossConfig.BgmSource == BossConfig.BgmGen1Boss)
            {
                // 用户 2026-10-31：选②一代曲时**所有** Boss 都用一代曲，按它自己所在的幕挑
                // （一层 Boss1 / 二层 Boss2 / 三层 Boss3），不再只限那三只故障机器人。
                if (TryPlayGen1(encounterEntry, CurrentActIndex())) return;
                // 极少数情况（ogg 载入失败）才退回①的对照表
            }

            PlayVanillaOther(encounterEntry!, CurrentActIndex());
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 切换失败: " + e.Message); }
    }

    /// <summary>Boss 回合开始（<c>PrepareTurn</c> 里调）：按回合推进曲目分段。</summary>
    internal static void OnBossTurn(int turnNumber)
    {
        if (!Active)
        {
            if (turnNumber <= 1)
            {
                Logger.Log($"[CharBoss] BGM 分段：这一场我们没接管音乐（_playing 为空）⇒ 不推进分段" +
                           $"（encounter={_playingEncounter ?? "<空>"}）");
            }
            return;
        }
        try
        {
            // 女王那首 = 第三幕的兜底曲（永世沙漏 / 刀猎 / 巨石战 / 能力机 …）
            // 以前只给「易伤战 / 炼药猎」两个 encounter 发参数，其它走女王曲的 Boss 一次也没发过。
            // ⚠ 2026-10-28 实测：这个参数对我们自己播的曲目听不出变化（保留只为与原版一致），
            //   但一旦哪天它真的起作用，那「一次都没发」就是「整场没声音」。
            if (IsQueenTrack()) SetParam(QueenParam, _queenPhase2 ? QueenPhase2 : QueenPhase1);
            // ★ 2026-12-11：轰击储用的是**仪式兽**的曲子 ⇒ 按它自己的段落参数发段
            //   ⚠ v0.2.1302 订正取值：一阶段 = **0**（原版一阶段不下发，默认 0）、二阶段 = **1**
            //   （原版 `IsInSecondPhase` 之后写的就是 1）。千万别再照女王的 1 / 2 填。
            if (IsCeremonialTrack())
            {
                float v = _ceremonialPhase2 ? CeremonialPhase2 : CeremonialPhase1;
                SetParam(CeremonialParam, v);
            }
            // ★ v0.2.378（用户 2026-11-04）：「碎屑储君的意图循环和墨影幻灵同类（4 回合循环、第 3 回合重击）」
            //   ⇒ 用它的曲子，并按同一个语义切段：平静 1 / 蓄力 2 / 重音 3（肢解 ↔ 她的彗星）。
            //   她的剧本是 5～8 回合循环（`DebrisRegentScript.LoopFrom=5, LoopLength=4`）⇒ 先折回 1..4。
            // ★★★ 2026-12-15：碎的曲子改回墨影幻灵原曲（`act1_boss_vantom`）+ 它自己的参数名
            //   （`vantom_progress`）⇒ 这套「随回合切段」终于发在**对的曲子**上。
            //
            // ⚠⚠ v0.2.1324（用户 2026-12-16：「碎屑储用的墨影幻灵的音乐不对，**提前了一回合**，错位了」）：
            //   **这一段从这里搬走了** —— 墨影幻灵那首的写点现在分三处（v0.2.1329 定稿）：
            //     · **重音 3**：`OnCometLanded` —— 彗星**命中玩家**那一刻（`Creature.LoseHpInternal` /
            //       `DamageBlockInternal` 前缀，见 `Patches/VantomCometAccentPatch`）；
            //     · **1 / 2 / 1**（循环内第 1 / 2 / 4 回合）：`OnBossTurnEnd` —— 她这一手全部结算完之后；
            //     · **开场 0**：`PlayVanillaOther` 接管那一刻（+ 玩家第 1 回合再补一次，`OnPlayerTurnStart`）。
            //   为什么不能留在 `OnBossTurn`：它是 `PrepareTurn` 里调的，而 `PrepareTurn` 发生在
            //   **玩家回合开始时**（原版 `RollMove` 排意图那一刻）⇒ 音乐会整整提前一个玩家回合。
            //   ⚠ 女王（`_queenPhase2`）/ 仪式兽（`_ceremonialPhase2`）那两条是**状态型**（由瓶子精灵 /
            //   醒来事件当场写），与回合号无关，所以照旧留在 `OnBossTurn` 里做每回合兜底。
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 分段失败: " + e.Message); }
    }

    /// <summary>
    /// 碎屑储的段号：她的剧本是 5～8 回合循环（`DebrisRegentScript.LoopFrom=5, LoopLength=4`）⇒ 折回 1..4。
    /// 循环内 **3 = 她唯一的彗星回合**（剧本第 3 / 第 7 / 第 11 … 回合）= 原版墨影幻灵的**重击**（肢解）。
    /// </summary>
    private static int VantomCycleRel(int turnNumber) => ((turnNumber - 5) % 4 + 4) % 4 + 1;

    /// <summary>
    /// 碎屑储的**重音 3** 已经把「命中那一刻」写过了没有（存的是回合号，防同一回合多段重复写）。
    /// </summary>
    private static int _vantomAccentTurn;

    /// <summary>她**开始出牌**那一刻的时间戳（Stopwatch），用来实测「出牌 → 命中」有多久。</summary>
    private static long _cometPlayStartTicks;

    /// <summary>
    /// 实测「碎屑储开始出牌 → 彗星命中」的毫秒数（自适应，每次命中都重新量一次）。
    /// 首次用 <see cref="CometLeadDefaultMs"/>（用户机器上量的：1326 早 0.5 秒 + 1329 晚 0.3 秒 = **800ms**）。
    /// </summary>
    private static double _cometLeadMs;

    /// <summary>实测默认值：从她开始出牌到掉血数字落地 = 800ms。</summary>
    private const double CometLeadDefaultMs = 800;

    /// <summary>
    /// 重音要**比命中早**多少毫秒。用户 2026-12-16 连着量了三版：
    ///   · 写在命中那一刻 ⇒ 「晚了 0.3s 左右」；
    ///   · 写在命中前 300ms（v0.2.1330，实测那次「出牌→命中」= 860ms，所以实际写点 = 命中前 360ms）
    ///     ⇒ 「**晚了约 0.2s**」；
    ///   ⇒ 「`UpdateMusicParameter` → 耳朵听到重音」的固有延迟约 **560ms**（FMOD 段落切换不是瞬时的，
    ///   而且每次会有一点抖动，两版量出来的 300 / 560 并不完全一致）。
    ///   所以这里取 **500ms**：写点 = 命中前 500ms（比上一版再提前 200ms，正是用户要的那 0.2 秒）。
    /// </summary>
    private const double CometAccentLeadMs = 500;

    /// <summary>
    /// **玩家回合一开始**（`Hook.AfterPlayerTurnStart` 开头，玩家正在抽牌那一刻）：
    /// 这里现在只干一件事 —— **玩家第 1 回合再补写一次 0**（见下）。
    ///
    /// 历史（同一个 bug 的完整轨迹，别再绕）：
    ///   · v0.2.1323 写点 = `PrepareTurn`（玩家回合开始）⇒ 提前一整回合；
    ///   · v0.2.1324 三个值全塞她回合开始 ⇒ 2 / 1 早了她出牌那一整段（「错位半个」）；
    ///   · v0.2.1325 把 2 / 1 挪到回合收尾、3 留在她回合开始；
    ///   · v0.2.1326 补回循环内第 1 回合的 1、3 挪到出牌循环前 ⇒ 用户量出「重音比命中早了约 0.5 秒」；
    ///   · v0.2.1327 / 1328 把 3 提前到**这里**（用户当时说「进肢解音乐偏晚，应该在玩家抽牌时就进」）
    ///     ⇒ 用户听完纠正：「**重音比彗星命中早一整个回合是何意味，肯定是要和彗星命中匹配啊**」；
    ///   · **v0.2.1329：重音 3 改到「彗星正中玩家」那一刻发**（<see cref="OnCometLanded"/>），这里不再写 3。
    /// </summary>
    internal static void OnPlayerTurnStart(int herTurnNumber)
    {
        if (!Active) return;
        try
        {
            // ★ v0.2.1610：乐加维林族母那首（第一幕 6 只 Boss）—— 开场那一下可能与新音乐实例
            //   同一帧发出去而写空 ⇒ 玩家第 1 回合再补一次 1（那一段才是正曲）。
            if (IsLagavulinTrack())
            {
                if (herTurnNumber == 1)
                {
                    SetParam(LagavulinParam, LagavulinFightSection);
                    Logger.Log("[CharBoss] BGM：玩家第 1 回合一开始 ⇒ 再补写一次 lagavulin_progress=1" +
                               "（开场那一下可能落在上一首音乐的实例上；不写就是沉睡段＝听不见）");
                }
                return;
            }
            if (!IsVantomTrack()) return;
            // ★ v0.2.1328 保险：**开场那一下再补写一次 0**。
            //   战斗一开始 `PlayCustomMusic` 与我们的 `SetParam(0)` 是同一帧发的，而那一帧新的
            //   音乐实例可能还没建起来 ⇒ 写空了。玩家**第 1 回合**的正确值就是原版那个默认 **0**
            //   （原版开场谁都没写），所以这里补一次必然是对的、也是最后一次机会
            //   （她的第 1 回合收尾就会写 1）。
            if (herTurnNumber == 1)
            {
                SetParam(VantomParam, 0f);
                Logger.Log("[CharBoss] BGM：玩家第 1 回合一开始 ⇒ 再补写一次 vantom_progress=0" +
                           "（开场那一下可能落在上一首音乐的实例上；原版这一回合就是默认 0）");
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 分段（玩家回合开始）失败: " + e.Message); }
    }

    /// <summary>
    /// **她开始打彗星那一刻**（出牌循环前一行，和 v0.2.1326 那个写点是同一处）：记时 + 排一个「延迟写」。
    ///
    /// ★★★★ v0.2.1330：用户 2026-12-16 量了两版 —— v0.2.1326（写在出牌前）「**重音过早了（约 0.5s）**」、
    ///   v0.2.1329（写在掉血那一刻）「**重音晚了 0.3s 左右**」。
    ///   两式相减 ⇒ **「开始出牌 → 掉血数字」= 0.8 秒**，而「写下去 → 耳朵听到重音」本身还有约 0.3 秒
    ///   的固有延迟 ⇒ **重音要写在命中前 0.3 秒**，也就是「开始出牌后 0.5 秒」。
    ///   所以这里不再当场写，而是按 **实测提前量**（<see cref="_cometLeadMs"/>，每次命中都会重新量）
    ///   减掉 <see cref="CometAccentLeadMs"/> 之后延迟写。
    ///
    /// 兜底：延迟写万一没赶上（这一手彗星没造成伤害 = 钩子不触发；或者延迟被暂停拉长），
    /// 就由 <see cref="OnCometLanded"/>（命中那一刻）当场补写，至少还有声音。
    /// </summary>
    internal static void OnCometPlayStart(int turnNumber)
    {
        if (!Active) return;
        try
        {
            if (!IsVantomTrack()) return;
            if (VantomCycleRel(turnNumber) != 3) return;
            if (_vantomAccentTurn == turnNumber) return;      // 这一回合已经写过了
            _cometPlayStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            double lead = _cometLeadMs > 0 ? _cometLeadMs : CometLeadDefaultMs;
            double delay = Math.Max(0, lead - CometAccentLeadMs);
            Logger.Log($"[CharBoss] BGM：碎屑储第 {turnNumber} 回合开始出牌（彗星）⇒ 排一个 {delay:0}ms 之后的重音写入" +
                       $"（实测「出牌→命中」{lead:0}ms − 提前量 {CometAccentLeadMs:0}ms）");
            _ = DelayedAccentAsync(turnNumber, delay);
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 重音排程失败: " + e.Message); }
    }

    /// <summary>延迟到「命中前 <see cref="CometAccentLeadMs"/> 毫秒」再写重音 3。</summary>
    private static async System.Threading.Tasks.Task DelayedAccentAsync(int turnNumber, double delayMs)
    {
        try
        {
            if (delayMs > 1) await System.Threading.Tasks.Task.Delay(TimeSpan.FromMilliseconds(delayMs)).ConfigureAwait(false);
            if (!Active || !IsVantomTrack()) return;
            if (_vantomAccentTurn == turnNumber) return;
            _vantomAccentTurn = turnNumber;
            SetParam(VantomParam, 3f);
            Logger.Log($"[CharBoss] BGM：碎屑储第 {turnNumber} 回合 ⇒ vantom_progress=3" +
                       $"（出牌后 {delayMs:0}ms 写 = 比命中早约 {CometAccentLeadMs:0}ms；用户 2026-12-16 口径）");
        }
        catch { /* 绝不打断游戏 */ }
    }

    /// <summary>
    /// **彗星的伤害真正落到玩家身上的那一刻**：量一下「出牌 → 命中」有多久（喂给下一发），
    /// 以及**兜底** —— 延迟写没赶上时在这里当场补写重音 3。
    ///
    /// ★★★★ v0.2.1329（用户 2026-12-16：「**重音比彗星命中早一整个回合是何意味，肯定是要和彗星命中
    ///   匹配啊**」）：写点挂在**伤害真落地**的那两个原版内部入口上（`Patches/VantomCometAccentPatch`）：
    ///   · `<c>Creature.LoseHpInternal</c>` —— 掉血（含「命中数字」那一下）；
    ///   · `<c>Creature.DamageBlockInternal</c>` —— 先吃格挡时走它（**全挡也算命中**，不然玩家把彗星全
    ///     挡住就永远听不到重音）。
    ///
    /// 判据（缺一不可，避免误触发）：
    ///   ① 这一场放的是墨影幻灵那一首、且我们接管了（`Active` + `IsVantomTrack`）；
    ///   ② **她正在执行自己这一手**（`CharBossMonster.TurnExecuting`）—— 玩家自己回合的自伤 / 中毒 /
    ///      荆棘反伤一律不算；
    ///   ③ 挨打的必须是**真人玩家那一侧**（`victim.Player != null`）—— 她自己掉血 / 反伤不算命中；
    ///   ④ 这一手是**循环内第 3 回合**（她的彗星回合）；
    ///   ⑤ 同一回合只写一次（多人局彗星打多个玩家）。
    ///
    /// ⚠ 若这一回合彗星**一点伤害都没打出**（她被「时间扭曲」打断 / 牌没打出去），命中钩子不会触发 ——
    ///   那时由 `OnBossTurnEnd`（回合收尾）补一次 3，别让音乐停在 2 条。
    /// </summary>
    internal static void OnCometLanded(MegaCrit.Sts2.Core.Entities.Creatures.Creature? victim)
    {
        if (!Active) return;
        try
        {
            if (!IsVantomTrack()) return;
            var boss = Monsters.CharBossMonster.TurnExecuting;
            if (boss == null) return;
            try { if (victim?.Player == null) return; } catch { return; }
            int turn = boss.TurnNumber;
            if (VantomCycleRel(turn) != 3) return;
            // ★ v0.2.1330：顺手量一下「开始出牌 → 命中」的真实毫秒数（下一发按它排提前量）。
            try
            {
                if (_cometPlayStartTicks != 0)
                {
                    double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _cometPlayStartTicks)
                                * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    _cometPlayStartTicks = 0;
                    if (ms > 50 && ms < 5000)
                    {
                        _cometLeadMs = ms;
                        Logger.Log($"[CharBoss] BGM：实测「碎屑储开始出牌 → 彗星命中」= {ms:0}ms" +
                                   $"（下一发按「命中前 {CometAccentLeadMs:0}ms 写」排）");
                    }
                }
            }
            catch { /* 忽略 */ }
            if (_vantomAccentTurn == turn) return;      // 延迟写已经发过了（正常情况走这条）
            _vantomAccentTurn = turn;
            SetParam(VantomParam, 3f);
            string who = "?";
            try { who = victim!.Name ?? "?"; } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] BGM：⚠ 延迟写没赶上 ⇒ 碎屑储第 {turn} 回合的彗星**正中**「{who}」时才写 " +
                       "vantom_progress=3（会比命中晚一点）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 分段（彗星命中）失败: " + e.Message); }
    }

    /// <summary>
    /// **她这一手全部结算完之后**（`CharBossMonster` 回合收尾、`LastCompletedTurn` 那一行之前 ——
    /// 此刻她的牌已经打完、玩家的下一回合还没开始）：发原版那三个「招式后半」的写点。
    ///
    /// ★★★ v0.2.1325（用户 2026-12-16：「第二回合他出牌就切第三回合的音乐了，**原本应该玩家第三回合再切**」）
    /// ★★★★ v0.2.1326：补回循环内第 1 回合的 **1**（原版 `InkBlotMove` 在攻击 + 1 秒之后写 1）。三个写点：
    ///   · 循环内第 1 回合（↔ `InkBlotMove` 墨点）⇒ **1**
    ///   · 循环内第 2 回合（↔ `InkyLanceMove` 蓄力）⇒ **2**
    ///   · 循环内第 4 回合（↔ `PrepareMove` 准备）⇒ **1**
    ///   · 循环内第 3 回合 ⇒ 平时**不写**（3 由 <see cref="OnCometLanded"/> 在彗星命中那一刻写）；
    ///     **只有这一回合的彗星一点伤害都没打出去**（被打断 / 牌没打出去 ⇒ 命中钩子没触发）时，
    ///     这里才补一次 3，别让音乐停在 2 条。
    ///
    /// ⇒ 写点顺序与时刻逐格等于原版（1 → 2 → 3 → 1），其中 3 由「招式第一行」改到「命中那一刻」
    /// （v0.2.1329 用户口径：「重音肯定是要和彗星命中匹配」）。
    /// </summary>
    internal static void OnBossTurnEnd(int turnNumber)
    {
        if (!Active) return;
        try
        {
            if (!IsVantomTrack()) return;
            int rel = VantomCycleRel(turnNumber);
            if (rel == 3)
            {
                if (_vantomAccentTurn == turnNumber)
                {
                    Logger.Log($"[CharBoss] BGM：碎屑储第 {turnNumber} 回合收尾（循环内第 {rel} 回合）⇒ 不写参数" +
                               "（重音 3 已在彗星命中那一刻写过）");
                    return;
                }
                SetParam(VantomParam, 3f);
                _vantomAccentTurn = turnNumber;
                Logger.Log($"[CharBoss] BGM：⚠ 碎屑储第 {turnNumber} 回合（循环内第 {rel} 回合）收尾时**命中钩子" +
                           "没触发**（彗星没造成任何伤害：被打断 / 没打出去）⇒ 这里补写 vantom_progress=3");
                return;
            }
            float? v = rel == 2 ? 2f : (rel == 1 || rel == 4 ? 1f : (float?)null);
            if (v == null) return;
            SetParam(VantomParam, v.Value);
            string why = rel == 2
                ? "`InkyLanceMove` 攻击结算之后写 2"
                : (rel == 1 ? "`InkBlotMove` 攻击 + 1 秒之后写 1" : "`PrepareMove` 动画之后写 1");
            Logger.Log($"[CharBoss] BGM：碎屑储第 {turnNumber} 回合收尾（循环内第 {rel} 回合）⇒ " +
                       $"vantom_progress={v.Value}（照原版 {why} ⇒ 玩家下一回合一开始就听到新段）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 分段（她回合收尾）失败: " + e.Message); }
    }

    /// <summary>
    /// 炼药猎的「瓶中精灵」救了她一命 ⇒ 切女王二阶段音乐（<see cref="Patches.FairyInABottleMusicPatch"/>）。
    /// </summary>
    internal static void OnBrewerFairySaved()
    {
        if (!Active) return;
        if (!string.Equals(_playingEncounter, "SILENT_BREWER_BOSS_ENCOUNTER", StringComparison.Ordinal)) return;
        try
        {
            _queenPhase2 = true;
            SetParam(QueenParam, QueenPhase2);
            Logger.Log("[CharBoss] BGM：瓶中精灵救下炼药猎 → 女王二阶段音乐（queen_progress=2）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 二阶段切换失败: " + e.Message); }
    }

    /// <summary>
    /// **轰击储进入二阶段**（玩家在 5 个回合内打出无色牌 ⇒ 储君醒来）⇒ 把仪式兽那首切到二阶段段落。
    /// 由 <see cref="Powers.BossOrbitalBombardPower"/> 在 `WakeTurn` 落地的那一刻调用（两端同一时点）。
    /// 只有「这一场确实是我们用仪式兽的曲子接管了音乐」时才动，别的遭遇零影响。
    /// </summary>
    internal static void OnBombardWoke()
    {
        try
        {
            if (!Active)
            {
                Logger.Log("[CharBoss] BGM：轰击储醒来，但这一场我们没接管音乐 ⇒ 不做二阶段切换");
                return;
            }
            if (!IsCeremonialTrack())
            {
                Logger.Log($"[CharBoss] BGM：轰击储醒来，但当前曲目不是仪式兽那首（{_playing}）⇒ 不做二阶段切换");
                return;
            }
            _ceremonialPhase2 = true;
            SetParam(CeremonialParam, CeremonialPhase2);
            Logger.Log("[CharBoss] BGM：轰击储进入二阶段（醒来）⇒ 仪式兽二阶段音乐" +
                       $"（ceremonial_beast_progress={CeremonialPhase2:0.#}；原版仪式兽进二阶段写的就是这个值）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 轰击储二阶段切换失败: " + e.Message); }
    }

    /// <summary>我们现在是不是正在播仪式兽那首（= 轰击储）。</summary>
    private static bool IsCeremonialTrack()
    {
        try { return _playing != null && _playing.IndexOf("ceremonial_beast", StringComparison.OrdinalIgnoreCase) >= 0; }
        catch { return false; }
    }

    /// <summary>我们现在是不是正在接管音乐（日志/判断用）。</summary>
    internal static bool IsPlaying => _playing != null;

    /// <summary>我们是不是「算」还占着这条曲目（胜利段落期间会被标成 false）。</summary>
    internal static bool Claiming => _claimed;

    /// <summary>
    /// 还有没有「我们起的曲目还没还原」（便宜判断，给每帧驱动做兜底用）。
    ///
    /// ⚠ 三个条件都要满足：真的占着曲目、**不在还原中**、而且**不是死亡段落在放**。
    ///   最后一条很关键：`Restore()` 内部会调 `UpdateTrack()`，而音乐追踪补丁在它的 postfix 里
    ///   就用这个属性决定要不要再调 `TickRestore()` —— 以前没排除「还原中/死亡段落」，
    ///   于是形成 `Restore → UpdateTrack(postfix) → TickRestore → Restore …` 的**无限递归**。
    /// </summary>
    internal static bool HasPendingRestore => _playing != null && !_restoring && !_deathPlaybackScheduled;

    /// <summary>
    /// **最后一只 Boss 倒下的那一帧**（<c>BossFrameTickPatch</c> 里调）⇒ **立刻还原原版音乐**。
    ///
    /// ⚠ 这里走过两个反方向的弯路，实测结论（用户 2026-10-30，`mod_log.txt` 实证）：
    ///   · v0.2.176～0.2.208：死亡这一帧就 `StopCustomMusic()` ⇒ 胜利音乐**有**（之后很久没人报这个 bug）；
    ///   · v0.2.209～0.2.212：改成「死亡时不停、4 秒后再还原」，理由是「战斗结束游戏会
    ///     `UpdateTrack()` 给当前曲目设 `Progress=7` 切出胜利段落」⇒ 实测**没有胜利音乐**：
    ///     ```
    ///     [10:17:20] ♪ UpdateTrack（调用者 EndCombatInternal）… 曲目=event:/music/act1_boss_the_kin
    ///                                                              | _currentTrack=event:/music/act1_a1_v1
    ///     [10:17:36] ♪ StopMusic（调用者 CloseToMenu）… 待还原=-11392ms 后还原
    ///     ```
    ///     也就是说：那个 `Progress=7` 是给**本幕地图音乐**（`_currentTrack`）用的段落参数，
    ///     Boss 那首自定义曲目（the_kin / queen / kaiser_crab）**不响应**它 ⇒ 一声不响；
    ///     而「4 秒后还原」也根本没跑到（战斗内每帧驱动已停、地图节点在奖励界面还没实例化）。
    ///
    /// ⇒ 正确做法就是**当场还原**：`StopCustomMusic()` = `stop_music` + 把 `_currentTrack`
    ///   （本幕地图音乐）重新放起来 + `Progress=7`（CombatEnd）—— 战斗结束/胜利那段音乐正是在这里出来的。
    /// </summary>
    internal static void OnLastBossDied()
    {
        if (_playing == null) { _claimed = false; return; }
        // ★★ v0.2.1709（本地 0.115 实战日志实证）：这个方法**是每帧被调的**
        //   （`BossFrameTickPatch` 在「最后一只 Boss 已死 + 没有别的 Boss 活着」期间每帧都进）
        //   ⇒ 以前没有幂等闸门：那一场 6 秒里跑了 **336 次** ——
        //   336 次 `set_parameter(死亡段落=5)` + 336 个 20 秒 `SceneTreeTimer`（`SceneTreeTimer #9..#344`）。
        //   本场已经发过死亡段落 / 已经在等还原 ⇒ 直接返回。
        if (_deathPlaybackScheduled) return;
        _claimed = false;
        _queenPhase2 = false;
        _bossDiedThisFight = true;
        PlayDeathSectionThenRestore("最后一只 Boss 倒下");
    }

    /// <summary>
    /// **本场 Boss 战真的结束了**（Boss 被移出房间）。
    /// 如果死亡那一帧已经把「死亡段落」发出去并排好了还原，这里就只记一行；
    /// 否则（被移出房间时还没走过帧驱动）也走同一条路。
    /// </summary>
    internal static void OnFightEnded(string reason, bool bossDied = true)
    {
        try
        {
            if (_playing == null) { _claimed = false; _claimedCombat = null; return; }

            // 没打死就结束（快捷 SL/回滚、弃档、房间被拆…）⇒ **不发死亡段落**（那就是胜利音）
            if (!bossDied)
            {
                _bossDiedThisFight = false;
                Logger.Log($"[CharBoss] BGM：{reason}，但 Boss **还活着**（快捷 SL/回滚一类）⇒ " +
                           "静默还原，不播死亡/胜利段落（" + DescribeState() + "）");
                Stop(reason);
                return;
            }
            _bossDiedThisFight = true;
            if (_deathPlaybackScheduled)
            {
                Logger.Log($"[CharBoss] BGM：{reason}（死亡段落已在放，按计划还原；{DescribeState()}）");
                return;
            }
            _claimed = false;
            PlayDeathSectionThenRestore(reason);
        }
        catch { /* 忽略 */ }
    }

    // ── Boss「死亡段落」 ─────────────────────────────────────
    //
    // 用户 2026-10-30：「这两场 boss 战胜利后都没有播放原版的 boss 战胜利音效，
    //   而有点像打完小怪的音效（音乐淡出）」。
    //
    // 反编译实证（这才是原版 Boss 胜利音的来源）：
    //   `MegaCrit.Sts2.Core.Models.Monsters.WaterfallGiant / SoulFysh` 等原版 Boss 在**死亡**时调
    //     `NRunMusicController.Instance?.UpdateMusicParameter("<boss>_progress", 5f)`
    //   —— 也就是给它**自己那首曲目**切到「死亡 / 收尾」段落（5 = 死亡；1/2 = 一阶段/二阶段）。
    //   `sts2.dll` 里全部进度参数名（实测枚举）：`the_kin_progress` / `queen_progress` /
    //   `kaiser_crab_progress` / `waterfall_giant_progress` / `soulfysh_progress`（注意**没有下划线**）/
    //   `vantom_progress` / `ceremonial_beast_progress`。
    //
    // 我们的 Boss 是角色，不是那些原版 Boss ⇒ 没有人发这个参数 ⇒ 死亡时曲目只会被我们切回本幕音乐
    // ⇒ 听起来就是「小怪战斗结束」那种淡出。所以现在由我们在最后一只 Boss 倒下时补发 `5`，
    // 让那首曲目把死亡段落放完（`DeathPlaybackSeconds` 秒）再还原原版音乐。
    // 计时用 `SceneTreeTimer`（不依赖战斗内每帧驱动 —— 战斗一结束那些驱动就停，v0.2.209 那次
    // 「4 秒后还原」就是因此从来没跑起来）。

    /// <summary>原版 Boss 死亡时写的段落值。</summary>
    private const float DeathProgress = 5f;

    /// <summary>
    /// 死亡段落的**兜底**还原时长（秒）。正常情况不用它 —— 玩家一离开战斗房（进入下一个房间）
    /// 就会立刻还原（`OnRoomEntered`）；这个计时器只是防止「一直停在结算界面」时曲目无限循环。
    /// ⚠ 以前这里是 5 秒，用户 2026-10-30 实测「胜利音效没播完就戛然而止」⇒ 死亡段落比 5 秒长。
    /// </summary>
    private const double DeathPlaybackSeconds = 20.0;

    private static bool _deathPlaybackScheduled;

    /// <summary>「死亡段落在放，等玩家离开战斗房再还原」这个待办是否挂着。</summary>
    private static bool _deathPendingRestore;

    /// <summary>这一场到底有没有**打死** Boss（决定还原时要不要放"战斗结束/胜利"那段）。</summary>
    /// <remarks>
    /// ⚠ v0.2.257（用户 2026-10-31：「多人使用快捷 SL 时会播放 boss 战胜利音效」）：
    ///   快捷 SL / 回滚会把当前战斗**拆掉重来**，Boss 是"活着被移出房间"的 —— 以前那条路也会走
    ///   `PlayDeathSectionThenRestore`（发 `<x>_progress = 5`）⇒ 一听就是胜利音。
    ///   现在只有**真打死**才放死亡段落；否则静默还原（`StopMusic + UpdateMusic`，不放 CombatEnd 段）。
    /// </remarks>
    private static bool _bossDiedThisFight;

    /// <summary>是否正在执行 <see cref="Restore(string)"/>（防重入：`UpdateTrack` 的补丁会回调进来）。</summary>
    private static bool _restoring;

    /// <summary>「兜底还原」这行日志本场只打一次（以前每帧一行，1 秒 9621 行把游戏写死）。</summary>
    private static bool _fallbackLogged;

    /// <summary>曲目事件名 → 原版那首曲子的进度参数名（拿不到返回 null）。</summary>
    /// <remarks>
    /// ★★ v0.2.1586（用户 2026-12-23：「辉星储死了怎么也没有胜利音乐」）：
    ///   这里原来只认 **7 首**（the_kin / queen / kaiser_crab / waterfall_giant / soul_fysh / vantom /
    ///   ceremonial_beast），另外 5 首落在「没有已知的死亡段落参数 ⇒ 立刻还原原版音乐」那一支
    ///   ⇒ **打死时没有死亡/胜利段**。辉星储正是其中之一：她（以及无色储 / 抉择储 / 三只观者）
    ///   这一档用的第 3 幕曲是 `event:/music/act3_boss_aeonglass`（永世沙漏），`DeathParamOf` 认不出它。
    ///   同一批漏掉的还有 `act1_b_boss_lagavulin_matriarch`（**第一幕那 6 只都用它**：
    ///   灾厄骨 / 血肉骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观）、`act2_boss_knowledge_demon`、
    ///   `act3_boss_test_subject`、`act2_boss_the_insatiable`。
    ///   参数名逐个来自反编译（各原版 Boss 的 `AfterDeath` 里 `UpdateMusicParameter(...)`）：
    ///     · `Aeonglass.AfterDeath` → `aeonglass_progress = 5`；
    ///     · `LagavulinMatriarch.AfterDeath` → `lagavulin_progress = 5`；
    ///     · `KnowledgeDemon` → `knowledge_demon_progress = 5`；
    ///     · `TestSubject.AfterDeath` → `test_subject_progress = 5`；
    ///     · `TheInsatiable.AfterDeath` → `insatiable_progress = ` **10**（唯一不是 5 的，见 <see cref="DeathValueOf"/>）。
    /// </remarks>
    private static string? DeathParamOf(string? track)
    {
        if (string.IsNullOrEmpty(track)) return null;
        if (track!.EndsWith("act1_boss_the_kin", StringComparison.Ordinal)) return "the_kin_progress";
        if (track.EndsWith("act3_boss_queen", StringComparison.Ordinal)) return "queen_progress";
        if (track.EndsWith("act2_boss_kaiser_crab", StringComparison.Ordinal)) return "kaiser_crab_progress";
        if (track.EndsWith("waterfall_giant", StringComparison.Ordinal)) return "waterfall_giant_progress";
        if (track.EndsWith("soul_fysh", StringComparison.Ordinal)) return "soulfysh_progress";  // 原版没有下划线
        // ★★ v0.2.1302：补上 v0.2.1298 换回来的两首（碎屑储 = 墨影幻灵、轰击储 = 仪式兽）。
        //   它们一直落在「没有已知的死亡段落参数 ⇒ 立刻还原」那一支 ⇒ 打死时听不到这两首的
        //   死亡/胜利段落（原版就是靠 5f 放的：`Vantom.AfterDeath` 写 `vantom_progress = 5`、
        //   `NCeremonialBeastBgVfx` 在仪式兽倒下时写 `ceremonial_beast_progress = 5`）。
        if (track.EndsWith("act1_boss_vantom", StringComparison.Ordinal)) return "vantom_progress";
        if (track.EndsWith("act1_boss_ceremonial_beast", StringComparison.Ordinal)) return "ceremonial_beast_progress";
        // ★★ v0.2.1586：把剩下的 5 首补齐（12 个原版 Boss 曲目 -> 12 个参数，一个都不漏）。
        //   （`soul_fysh` 上面那行 `EndsWith("soul_fysh")` 已经覆盖了 `act1_b_boss_soul_fysh`。）
        if (track.EndsWith("act3_boss_aeonglass", StringComparison.Ordinal)) return "aeonglass_progress";
        if (track.EndsWith("act1_b_boss_lagavulin_matriarch", StringComparison.Ordinal)) return "lagavulin_progress";
        if (track.EndsWith("act2_boss_knowledge_demon", StringComparison.Ordinal)) return "knowledge_demon_progress";
        if (track.EndsWith("act3_boss_test_subject", StringComparison.Ordinal)) return "test_subject_progress";
        if (track.EndsWith("act2_boss_the_insatiable", StringComparison.Ordinal)) return "insatiable_progress";
        return null;
    }

    /// <summary>
    /// 这一首曲子的「死亡段落」要写几（默认 5）。
    /// ⚠ 例外：`TheInsatiable.AfterDeath` 写的是 **10f**（不是 5f）—— 照着原版写，别一律写 5。
    /// </summary>
    private static float DeathValueOf(string? track)
    {
        try
        {
            if (!string.IsNullOrEmpty(track) &&
                track!.EndsWith("act2_boss_the_insatiable", StringComparison.Ordinal)) return 10f;
        }
        catch { /* 忽略 */ }
        return DeathProgress;
    }

    /// <summary>
    /// ★★ v0.2.1587（用户 2026-12-23：「原版永世沙漏和乐加维林族母没有自己的胜利音乐吗？」）：
    /// 哪些曲目的 `*_progress = 死亡值` **换不出可听的收尾段**（FMOD 离线渲染实测，`.tmp\fmod-probe.py`）：
    ///   · 乐加维林族母 `act1_b_boss_lagavulin_matriarch`：写 5 / 3 / 10 **与什么都不写逐段相同** ——
    ///     这条事件只接了 1 = 主曲（写 1 音量从 −57 dB 抬到 −18 dB）。
    ///     （顺带：它默认 0 = 「沉睡」段，−55 dB 极轻 ⇒ 这一档播它时几乎是听不见的音乐。）
    ///   · 女王 `act3_boss_queen`：写 1 才是换段（整段 +7~10 dB，一阶段那段）；**写 2 / 写 5 与不写逐点相同**。
    ///     受影响的是**所有放女王那首的三层 Boss**（表里写死 3 只 + `DefaultForAct(2)` 兜的 9 只 = 12 只）。
    ///   · ★★ v0.2.1603 更正：**永世沙漏 `act3_boss_aeonglass` 不该在这张名单上** —— 它写 5 切到的就是
    ///     那条原版共用的 Boss 战败 stinger（频带形状相关 0.988）；v0.2.1587 判它「只淡出」是误判
    ///     （共用 stinger 的电平比它自己的循环低约 1 dB，听着像淡出）。已从下面拿掉。
    /// ⇒ 上面这两首改走 <see cref="TryPlaySharedDefeatStinger"/>（放原版共用的那条 13.65 s stinger）。
    /// </summary>
    private static bool HasOwnDeathSection(string? track)
    {
        try
        {
            if (string.IsNullOrEmpty(track)) return false;
            // ★★ v0.2.1603（用户 2026-12-24）：**永世沙漏拿掉了** —— 重新量过：它写 5 切到的就是那条
            //   原版共用的 Boss 战败 stinger（频带形状相关 0.988），v0.2.1587 判它「只淡出」是误判
            //   （共用 stinger 的电平比它自己的循环低 ~1 dB，听着像淡出而已）。
            //   ⇒ 让它照原版写 5 就行，不用借别人的。
            if (track!.EndsWith("act1_b_boss_lagavulin_matriarch", StringComparison.Ordinal)) return false;
            // ★ v0.2.1602：女王那首的 5 是空写（实测与不写逐点相同）⇒ 走 `TryPlaySharedDefeatStinger`。
            if (track.EndsWith("act3_boss_queen", StringComparison.Ordinal)) return false;
            return true;
        }
        catch { return true; }
    }

    /// <summary>最后一只 Boss 倒下：给曲目发「死亡段落」，放完再还原原版音乐。</summary>
    private static void PlayDeathSectionThenRestore(string reason)
    {
        try
        {
            string? param = DeathParamOf(_playing);
            float deathValue = DeathValueOf(_playing);
            if (param != null && HasOwnDeathSection(_playing) && SetParam(param, deathValue))
            {
                _deathPlaybackScheduled = true;
                _deathPendingRestore = true;
                Logger.Log($"[CharBoss] BGM：{reason} ⇒ 给「{param}」发死亡段落 {deathValue:0.#}" +
                           $"（原版 Boss 死亡就是这么放的；**等玩家离开这个房间**再还原原版音乐，" +
                           $"{DeathPlaybackSeconds:0.#} 秒兜底）（{DescribeState()}）");
                ScheduleRestore(DeathPlaybackSeconds);
                return;
            }

            // ★★★ v0.2.1603（用户 2026-12-24）：**除了 轰击储（仪式兽曲）/ 碎屑储（墨影幻灵曲）/
            //   三个自制曲 Boss 之外，其它 Boss 的胜利音乐统一用「原版共用的那条 Boss 战败 stinger」。**
            //   实测（.tmp/verify-stinger-identity.py + make-listen-clips.py）：原版大多数 Boss 曲在
            //   `*_progress` 写到死亡值时，切到的都是同一条 13.65 s 的
            //   `STS2_Overgrowth_Boss_Defeat_Stinger_2_v2`；只有仪式兽（自己的 WinStinger）和
            //   墨影幻灵（自己那首的 A2 段）例外；女王 / 乐加维林族母写 5 什么都不发生。
            //   ⇒ 走到这里的那两位（女王曲的 12 只、乐加维林族母曲的 6 只）就别再借墨影幻灵了，
            //     改播一首「写 5 = 共用 stinger」的曲目并立刻写 5（见 `TryPlaySharedDefeatStinger`）。
            if (param != null)
            {
                Logger.Log($"[CharBoss] BGM：{reason} ⇒ 这首曲子（{_playing}）的死亡段落「{param}={deathValue:0.#}」" +
                           "**没有可听的收尾段**（离线渲染实测：女王写 5 / 乐加维林族母写 5 都与不写逐点相同）" +
                           "⇒ 放**原版共用的 Boss 战败 stinger**");
                if (TryPlaySharedDefeatStinger(reason)) return;
                Restore(reason);
                return;
            }
            // ★★ v0.2.1575（用户 2026-12-23：「是他们的胜利音乐也需要自制吗？」→ 选：
            //   「用嘉豪忍的胜利音乐就行（你看看是哪个原版音乐）」）：
            //
            //   **自制曲那三位（神格观《登神》/ 华丽猎《谢幕》/ 根除骨《肃清》）没有死亡段可切** ——
            //   他们放的是我们自己渲染的 PCM，没有 `*_progress` 参数 ⇒ 走到下面那条
            //   「立刻还原原版音乐」⇒ 玩家听到的就是「类似击败小怪背景音乐淡出」那段（用户原话）。
            //
            //   嘉豪忍那场的「胜利音乐」是**墨影幻灵那首的死亡段**：`event:/music/act1_boss_vantom`
            //   ＋ `vantom_progress = 5`（嘉豪那场放的就是这首最轻的一段，倒下时走通用的
            //   `DeathParamOf` → 5；用户认可这段，要求自制曲那三位照它来）。
            //   ⇒ 这里就借它：先停掉自制曲的播放器，再把墨影幻灵起播并写 `vantom_progress = 5`，
            //     然后照原样「等玩家离开战斗房再还原」（`Restore` 会把本幕 bank 载回来 +
            //     `StopCustomMusic` + `Progress=7`，和嘉豪那场 22:47:25 那条已验证的路一模一样）。
            // ★★★ v0.2.1604（用户 2026-12-24）：「目前有自己音乐的 3 个 boss 没有播放自己的自制的死亡音乐」
            //   ⇒ 自制曲那三位（神格观《登神》/ 华丽猎《谢幕》/ 根除骨《肃清》）先试**各自的**自制胜利段
            //   （`tools\art\audio\custom\victory\*.pcm`，2026-12-23 渲染好的那三首）；
            //   拿不到再退回「借墨影幻灵那一声」（v0.2.1575 的老路）。
            if (_customLayerFight && TryPlayCustomVictorySting(reason)) return;
            if (_customLayerFight && TryPlayVantomVictorySting(reason)) return;
            Logger.Log($"[CharBoss] BGM：{reason} ⇒ 这首曲目没有已知的死亡段落参数 ⇒ 立刻还原原版音乐" +
                       $"（{DescribeState()}）");
            Restore(reason);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM 死亡段落失败（改为立刻还原）: " + e.Message);
            Restore(reason);
        }
    }

    /// <summary>
    /// ★★★ v0.2.1603（用户 2026-12-24）：**放「原版共用的 Boss 战败 stinger」** ——
    /// 给那些「自己那首曲子的死亡段是空的」的 Boss（女王曲 12 只、乐加维林族母曲 6 只）补胜利音乐。
    ///
    /// 为什么这样做（离线实测，`.tmp\verify-stinger-identity.py` / `make-listen-clips.py`）：
    ///   · 原版**大多数** Boss 曲在 `*_progress` 写到死亡值时，切到的都是**同一条** 13.65 s 的
    ///     `STS2_Overgrowth_Boss_Defeat_Stinger_2_v2`（每幕 bank 里都有）—— 波形级命中 0.85~0.99；
    ///   · 例外只有：仪式兽（自己的 `CeremonialBeast_WinStinger`）、墨影幻灵（自己那首的 A2 段）；
    ///   · 女王 / 乐加维林族母写 5 **什么都不发生**（因此这两位的 Boss 没有胜利音乐）。
    ///   ⇒ 这里按当前幕挑一首「写 5 = 那条共用 stinger」的曲目当**载体**，起播后立刻写它的 5。
    ///     离线实测：连「Start 之前就写 5」都能直接进共用 stinger（波形相关 0.92），
    ///     所以不会先响一截别人的循环再切。
    /// </summary>
    private static bool TryPlaySharedDefeatStinger(string reason)
    {
        // 载体：一层 同族小队 / 二层 帝皇蟹 / 三层 永世沙漏 —— 三首的死亡值都是那条共用 stinger。
        string evt, param;
        int act = 0;
        try { act = CurrentActIndex(); } catch { act = 0; }
        // ★★★ v0.2.1611（2026-12-24，查「还有哪些 Boss 有同类问题」时发现）：
        //   第一幕有 **7 只** Boss 的曲子出自 **b 套 bank**（乐加维林族母那 6 只 + 黑球机的瀑布巨兽），
        //   在 Overgrowth 地图下我们为了让它们出声，把 `act1_b1.bank` 换进来了（本幕的 a 套被顶掉）。
        //   于是死亡时选的载体 `act1_boss_the_kin` **不在此刻的 bank 里** ⇒ godot.log：
        //   `cannot find music path: event:/music/act1_boss_the_kin` / `missing music track: …`
        //   ⇒ 这 7 只的胜利音乐是**没有声音**的。载体必须挑「跟这一场同一套 bank」的那一首：
        //   b 套里写 5 同样是共用 stinger 的是「瀑布巨兽」（离线实测：`waterfall_giant_progress=5`
        //   切到的就是那条 13.65 s stinger）。
        bool bSuite = _playing != null
                      && (_playing.EndsWith("act1_b_boss_lagavulin_matriarch", StringComparison.Ordinal)
                          || _playing.EndsWith("act1_b_boss_waterfall_giant", StringComparison.Ordinal)
                          || _playing.EndsWith("act1_b_boss_soul_fysh", StringComparison.Ordinal));
        bool carrierAlreadyLoaded = false;
        if (act <= 0)
        {
            if (bSuite)
            {
                evt = "event:/music/act1_b_boss_waterfall_giant";
                param = "waterfall_giant_progress";
                carrierAlreadyLoaded = true;   // b 套 bank 本场就载着 ⇒ 绝不能再去探/载一次
            }
            else { evt = "event:/music/act1_boss_the_kin"; param = "the_kin_progress"; }
        }
        else if (act == 1) { evt = "event:/music/act2_boss_kaiser_crab"; param = "kaiser_crab_progress"; }
        else { evt = "event:/music/act3_boss_aeonglass"; param = "aeonglass_progress"; }
        try
        {
            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM：想放共用 Boss 战败 stinger，但找不到 NRunMusicController ⇒ 立刻还原");
                return false;
            }
            string how = "本场 bank（act1_b1，本幕 a 套被换掉）里就有 ⇒ 不探 bank";
            if (!carrierAlreadyLoaded && !EventAvailable(controller, evt, out how))
            {
                Logger.Log($"[CharBoss] BGM：想放共用 Boss 战败 stinger，但这一幕拿不到 {evt}（{how}）⇒ 立刻还原");
                return false;
            }
            try { StopCustomLayers(reason + "（转共用胜利音乐）"); } catch { /* 忽略 */ }
            try { controller.PlayCustomMusic(evt); }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] BGM：PlayCustomMusic(共用 stinger 载体) 失败 ⇒ 立刻还原: " + e.Message);
                return false;
            }
            _playing = evt;
            _customLayerFight = false;      // `GiveVictoryMusicBack` 不再插手
            _deathPlaybackScheduled = true;
            _deathPendingRestore = true;
            bool wrote = SetParam(param, DeathProgress);
            ScheduleRestore(DeathPlaybackSeconds);
            Logger.Log($"[CharBoss] BGM：{reason} ⇒ 这首曲子没有收尾段 ⇒ **放原版共用的 Boss 战败 stinger**：" +
                       $"{evt} ＋ {param}={DeathProgress:0.#} {(wrote ? "已写" : "⚠ 没写出去")}" +
                       $"（bank：{how}；等玩家离开战斗房再还原原版音乐，{DeathPlaybackSeconds:0.#} 秒兜底）");
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM：放共用 Boss 战败 stinger 失败（改为立刻还原）: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// ★★★ v0.2.1604（用户 2026-12-24：「目前有自己音乐的 3 个 boss 没有播放自己的自制的死亡音乐」）：
    /// **自制曲那三位各自的胜利段**（`.dist\victory-stings\` 那三首，2026-12-23 渲染好、这次接进模组）：
    ///   · 神格观（`WATCHER_DIVINITY_BOSS_ENCOUNTER`）→《登神·荣光》`ascend.pcm`（10.50 s）
    ///   · 华丽猎（`SILENT_GRAND_FINALE_BOSS_ENCOUNTER`）→《谢幕·安可》`curtain.pcm`（12.50 s）
    ///   · 根除骨（`NECROBINDER_ERADICATE_BOSS_ENCOUNTER`）→《肃清·终》`purge.pcm`（11.93 s）
    ///
    /// 做法与四条自制曲的播放器同一套（裸 PCM 44.1 kHz 立体声 16 bit → `AudioStreamWav`，
    /// 见 <see cref="LoadWatcherPcm"/>）：先 `StopCustomLayers` 停掉 Boss 战的循环播放器，
    /// 再用自己的 `AudioStreamPlayer` 放这一段（**不循环**），照旧「等玩家离开战斗房再还原」。
    /// 素材在 `tools\art\audio\custom\victory\`，由 `tools\art\pck_extras.txt` 打进 PCK。
    /// </summary>
    private static bool TryPlayCustomVictorySting(string reason)
    {
        try
        {
            string enc = _playingEncounter ?? string.Empty;
            string res;
            string who;
            if (enc.StartsWith("SILENT_GRAND_FINALE", StringComparison.Ordinal))
            { res = "res://CharacterBosses/audio/custom/victory/curtain.pcm"; who = "华丽猎《谢幕·安可》"; }
            else if (enc.StartsWith("NECROBINDER_ERADICATE", StringComparison.Ordinal))
            { res = "res://CharacterBosses/audio/custom/victory/purge.pcm"; who = "根除骨《肃清·终》"; }
            else if (enc.StartsWith("WATCHER_DIVINITY", StringComparison.Ordinal))
            { res = "res://CharacterBosses/audio/custom/victory/ascend.pcm"; who = "神格观《登神·荣光》"; }
            else return false;      // 其它自制曲（不是这三位）⇒ 交给调用方退回老路

            var wav = LoadWatcherPcm(res, loop: false, loopFrames: 0);
            if (wav == null)
            {
                Logger.Log($"[CharBoss] BGM：{who} 的自制胜利段读不到（{res}）⇒ 退回借墨影幻灵那一声");
                return false;
            }
            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM：想放自制胜利段，但找不到 NRunMusicController ⇒ 退回老路");
                return false;
            }

            try { StopCustomLayers(reason + "（转自制胜利段）"); } catch { /* 忽略 */ }
            StopCustomVictoryPlayer();
            _victoryPlayer = new AudioStreamPlayer { Stream = wav, VolumeDb = -6f };
            controller.AddChild(_victoryPlayer);
            _victoryPlayer.Play();

            _playing = res;
            _customLayerFight = false;      // `GiveVictoryMusicBack` 不再插手
            _deathPlaybackScheduled = true;
            _deathPendingRestore = true;
            ScheduleRestore(DeathPlaybackSeconds);
            Logger.Log($"[CharBoss] BGM：{reason} ⇒ 放**自制胜利段**：{who}（{System.IO.Path.GetFileName(res)}，" +
                       $"{(double)(wav.Data?.Length ?? 0) / 4.0 / WatcherRate:0.##} s；等玩家离开战斗房再还原原版音乐，" +
                       $"{DeathPlaybackSeconds:0.#} 秒兜底）");
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM：放自制胜利段失败（退回老路）: " + e.Message);
            return false;
        }
    }

    /// <summary>自制胜利段的播放器：停掉并释放（幂等）。停的时候打一行日志，方便分辨「谁掐的」。</summary>
    private static void StopCustomVictoryPlayer(string why = "重播前")
    {
        try
        {
            if (_victoryPlayer != null && GodotObject.IsInstanceValid(_victoryPlayer))
            {
                bool wasPlaying = false;
                try { wasPlaying = _victoryPlayer.Playing; } catch { /* 忽略 */ }
                _victoryPlayer.Stop();
                _victoryPlayer.QueueFree();
                Logger.Log($"[CharBoss] BGM：自制胜利段播放器已停止（{why}；当时{(wasPlaying ? "还在放" : "已放完")}）");
            }
        }
        catch { /* 忽略 */ }
        _victoryPlayer = null;
    }

    /// <summary>自制胜利段的播放器（神格观 / 华丽猎 / 根除骨 各一段）。</summary>
    private static AudioStreamPlayer? _victoryPlayer;

    /// <summary>
    /// ★★ v0.2.1575：**自制曲那三位（神格观《登神》/ 华丽猎《谢幕》/ 根除骨《肃清》）的胜利音乐
    /// = 借嘉豪忍那一段**（用户 2026-12-23 选：「用嘉豪忍的胜利音乐就行（你看看是哪个原版音乐）」）。
    ///
    /// 查清楚了：嘉豪那场放的是 `event:/music/act1_boss_vantom`（墨影幻灵）最轻的一段
    /// （v0.2.1572，`vantom_progress` 固定 0），他倒下时通用链路
    /// `OnLastBossDied → DeathParamOf("…act1_boss_vantom") → vantom_progress = 5`
    /// —— **那一声就是「胜利音乐」**（反编译原版 `Vantom.AfterDeath` 写的就是 5）。
    /// 自制曲那三位放的是我们自己渲染的 PCM（`res://CharacterBosses/audio/custom/...`），
    /// 没有 `*_progress` 参数可切 ⇒ 以前只能「立刻还原原版音乐」，听感就是「打完小怪的淡出」。
    ///
    /// 做法（照嘉豪那条已验证的路）：
    ///   ① `StopCustomLayers`（停《登神》/《谢幕》/《肃清》的自建播放器，幂等）；
    ///   ② `EventAvailable(act1_boss_vantom)` —— 这三位都在第三幕，而这首曲子的 bank 是
    ///      `act1_a1/a2.bank` ⇒ 走「额外载一份 bank」（`_foreignBankLoaded = true`，
    ///      之后 `Restore` 会把本幕 bank 整个载回来）；
    ///   ③ `PlayCustomMusic(evt)` + `vantom_progress = 5` → 死亡段（胜利音乐）；
    ///   ④ 把 `_playing` 记成这首（`Restore` 才会照嘉豪那条路还原），
    ///      `_customLayerFight` 清零 ⇒ `GiveVictoryMusicBack` 不再插手（否则它的
    ///      `StopCustomMusic` 会把刚起的死亡段掐掉）；
    ///   ⑤ 照原样挂「等玩家离开战斗房再还原」（20 秒兜底）。
    ///
    /// ⚠ `_playingEncounter` **不动**（还是那三位各自的遭遇）⇒ `IsVantomTrack()` 仍为 false
    ///   （碎屑储那套「按回合切 1/2/3」的写点不会跑到这一场来）。
    /// 返回 false = 没接管成功，调用方照旧走「立刻还原」。
    /// </summary>
    private static bool TryPlayVantomVictorySting(string reason)
    {
        const string evt = "event:/music/act1_boss_vantom";
        try
        {
            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM：自制曲那一场想借墨影幻灵的胜利段，但找不到 NRunMusicController ⇒ 立刻还原");
                return false;
            }
            if (!EventAvailable(controller, evt, out string how))
            {
                Logger.Log($"[CharBoss] BGM：自制曲那一场想借墨影幻灵的胜利段，可这一幕拿不到 {evt}（{how}）⇒ 立刻还原");
                return false;
            }

            try { StopCustomLayers(reason + "（转胜利音乐）"); } catch { /* 忽略 */ }
            try { controller.PlayCustomMusic(evt); }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] BGM：自制曲那一场 PlayCustomMusic(墨影幻灵) 失败 ⇒ 立刻还原: " + e.Message);
                return false;
            }

            _playing = evt;
            _customLayerFight = false;      // `GiveVictoryMusicBack` 不再插手（避免掐掉刚起的死亡段）
            _deathPlaybackScheduled = true;
            _deathPendingRestore = true;
            bool wrote = SetParam(VantomParam, DeathProgress);
            ScheduleRestore(DeathPlaybackSeconds);
            Logger.Log($"[CharBoss] BGM：{reason} ⇒ 自制曲那一场没有死亡段 ⇒ **借嘉豪忍的胜利音乐**：" +
                       $"{evt} ＋ {VantomParam}={DeathProgress:0.#} {(wrote ? "已写" : "⚠ 没写出去")}" +
                       $"（bank：{how}；等玩家离开战斗房再还原原版音乐，{DeathPlaybackSeconds:0.#} 秒兜底）");
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM：借墨影幻灵胜利段失败（改为立刻还原）: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// **玩家离开战斗房、进入下一个房间**（挂在 `RunManager.EnterMapPointInternal` 前缀）：
    /// 如果 Boss 死亡段落还在放 / 还等着还原，就在这一刻把原版音乐还回去。
    ///
    /// 为什么不用固定计时器（用户 2026-10-30：「胜利音效没完全播完就戛然而止」）：
    /// 死亡段落有多长事先不知道，固定 5 秒会把它切断；而「玩家自己离开房间」这个时机
    /// 天然就是段落的终点 ⇒ 既不切歌，也不会让 Boss 曲目拖进地图。
    /// </summary>
    internal static void OnRoomEntered()
    {
        try
        {
            if (!_deathPendingRestore) return;
            if (_playing == null) { _deathPendingRestore = false; return; }
            Logger.Log($"[CharBoss] BGM：离开战斗房 → 还原原版音乐（死亡段落已完整放完）（{DescribeState()}）");
            Restore("离开战斗房");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>用 `SceneTreeTimer` 安排一次**兜底**还原（不依赖任何每帧驱动，战斗结束后也一定跑）。</summary>
    ///
    /// ⚠⚠ **每个计时器都带一个代号（generation），旧的自动失效**（用户 2026-10-30：
    ///   「进阶 10 三层第二只 Boss 死亡时没播胜利音乐」，实测日志里 `已安排 2 秒后还原` 每 2 秒刷一次，
    ///   然后第二只 Boss 刚发完死亡段落，**上一场遗留的旧计时器**立刻触发 `Restore` 把它切掉了）。
    ///   现在：① 每次安排都把代号 +1，旧计时器的回调一进来就发现代号对不上、直接返回；
    ///   ② 计时器到点时如果还在战斗/结算流程里，**不再自己重排**（以前每 2 秒重排一次 ⇒ 刷屏 + 埋雷）。
    private static int _restoreGen;

    private static void ScheduleRestore(double seconds)
    {
        int gen = ++_restoreGen;
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null) { _deathPlaybackScheduled = false; Restore("拿不到 SceneTree，立刻还原"); return; }
            var timer = tree.CreateTimer(seconds);
            if (timer == null) { _deathPlaybackScheduled = false; Restore("拿不到计时器，立刻还原"); return; }
            timer.Timeout += () =>
            {
                try
                {
                    if (gen != _restoreGen) return;             // 旧计时器：这一场已经不是它管了
                    if (_playing == null) { _deathPlaybackScheduled = false; return; }
                    if (CombatInProgress()) return;              // 还在战斗/结算：交给「离开房间」那条路
                    _deathPlaybackScheduled = false;
                    Restore("Boss 死亡段落播完");
                }
                catch { /* 忽略 */ }
            };
            Logger.Log($"[CharBoss] BGM：已安排 {seconds:0.#} 秒后还原原版音乐（SceneTreeTimer #{gen}）");
        }
        catch (Exception e)
        {
            _deathPlaybackScheduled = false;
            Logger.Log("[CharBoss] BGM 安排还原失败（立刻还原）: " + e.Message);
            Restore("计时器失败，立刻还原");
        }
    }

    // ── 本幕音乐库诊断 ──────────────────────────────────────

    /// <summary>取本幕的音乐库路径（拿不到返回空数组）。同时打一行诊断，方便下次看是哪一套音乐。</summary>
    private static string[] StageMusicBanks()
    {
        try { return ActBankPaths() ?? Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// 兜底：任何时机的「还有没还原的曲目就还原它」。
    ///
    /// ⚠ 三重保护（用户 2026-10-30 实机崩溃就是这里炸的）：
    ///   ① **正在还原中**（`_restoring`）⇒ 立刻返回，绝不重入；
    ///   ② **死亡段落在放**（`_deathPlaybackScheduled`）⇒ 交给 `SceneTreeTimer`，不要提前切掉；
    ///   ③ 日志只打一次（`_fallbackLogged`）—— 以前每帧打一行，1 秒 9621 行直接把游戏写死。
    /// </summary>
    internal static void TickRestore(long nowUsec)
    {
        try
        {
            if (_restoring) return;
            if (_playing == null) { _restoreAtUsec = 0; return; }
            if (_deathPlaybackScheduled) return;        // Boss 死亡段落在放，等计时器
            if (CombatInProgress()) return;             // 新的一场已经开打：交给这一场自己管
            if (!_fallbackLogged)
            {
                _fallbackLogged = true;
                Logger.Log($"[CharBoss] BGM：兜底还原（{DescribeState()}）");
            }
            Restore("兜底还原");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 兜底还原失败: " + e.Message); }
    }

    /// <summary>立刻还原（换曲目 / 幕次守卫 / 用户手动切源时用）。</summary>
    internal static void Stop(string reason)
    {
        _restoreAtUsec = 0;
        Restore(reason);
    }

    /// <summary>真正执行还原：停掉我们起的 ogg，并把原版音乐要回来。</summary>
    ///
    /// ⚠⚠ **必须防重入，而且要在动手之前就把 `_playing` 清掉**（用户 2026-10-30 实机崩溃）：
    ///   本方法内部会调 `controller.UpdateTrack()`，而音乐追踪补丁在 `UpdateTrack` 的 postfix 里
    ///   会问「还有没有没还原的曲目」→ 以前 `_playing` 是**最后**才清的 ⇒ 那次 postfix 又走进
    ///   `TickRestore → Restore → UpdateTrack → …`，**无限递归**：
    ///   `mod_log.txt` 里 1 秒内 `BGM：兜底还原` 打了 **9621 行**，游戏直接卡死崩溃。
    ///   现在的顺序：先 `_playing = null`（+ `_restoring` 互斥），再动 FMOD。
    private static void Restore(string reason)
    {
        if (_restoring) return;                      // 已经在还原中（含补丁回调重入）⇒ 直接忽略
        _restoring = true;

        string? was = _playing;
        // ★ 先清状态：之后任何回调再问「还占着吗」都会得到「没有」
        _playing = null;
        _claimed = false;
        _claimedCombat = null;
        _playingEncounter = null;
        _queenPhase2 = false;
        _restoreAtUsec = 0;
        _deathPlaybackScheduled = false;
        _deathPendingRestore = false;
        _fallbackLogged = false;

        // ★★★ v0.2.1300（用户 2026-12-15：「神格观和华丽猎的 bgm 在她们死后还在播放
        //   （也没播放 boss 战胜利音效）」）：**两条自制曲流必须在这里显式停掉**。
        //   它们用的是**自建的 `AudioStreamPlayer`**、不走 FMOD ⇒ 下面那句
        //   `controller.StopCustomMusic()`（原版那只控制器）**管不到它们**，
        //   而它们原本唯一的「退场」路径写在 `SlyBgm.Tick` / `WatcherLayersTick` 里 ——
        //   那两条 tick 挂在 `BossFrameTick` 的 `if (boss == null) return;` **之后**
        //   ⇒ 她死掉、面板一释放（`BossHandUi.EndFight` 把 `CurrentBoss` 置空）就再也不跑
        //   ⇒ 自制曲一直循环，原版那记胜利段落被压在下面（听感就是「没有胜利音效」）。
        //   放在这里 = 「只要还原原版音乐就一定先停自制曲」，死亡/退房/换遭遇三种路径全覆盖。
        try { StopCustomLayers(reason); } catch { /* 绝不阻塞还原 */ }
        // ★ v0.2.1605：自制胜利段（神格观 / 华丽猎 / 根除骨 那三首）也是自建播放器，
        //   还原原版音乐时在这里停它（`StopCustomLayers` 里不能停 —— 见那边的说明）。
        try { StopCustomVictoryPlayer("还原原版音乐"); } catch { /* 绝不阻塞还原 */ }

        try
        {
            if (was == null) return;
            StopOgg();
            var controller = FindController();
            if (controller != null)
            {
                bool quiet = !_bossDiedThisFight;
                if (quiet)
                {
                    // ★ v0.2.257：这一场**没打死** Boss（快捷 SL/回滚、弃档、房间被拆）⇒
                    //   `StopCustomMusic()` 会「重播当前曲目 + Progress=7(CombatEnd)」，
                    //   听起来就是 Boss 战胜利音 —— 这里改用「停掉 + 让原版重新按房间解析 BGM」。
                    try { controller.StopMusic(); } catch { /* 忽略 */ }
                    try { controller.UpdateMusic(); } catch { /* 忽略 */ }
                    Logger.Log("[CharBoss] BGM：静默还原（本场没有打死 Boss）⇒ StopMusic + UpdateMusic，" +
                               "不放 CombatEnd/胜利段落");
                }
                else
                {
                    // ★★ v0.2.1259：本场播的是**另一套 bank** 的曲子（一层「b」套：瀑布巨兽 / 灵魂异鱼）时，
                    //   我们探 bank 用的 `load_act_bank` 已经把**本幕自己的 bank 换掉**了 ⇒
                    //   `StopCustomMusic()` 只会发 `stop_music` + `update_music(_currentTrack)`，
                    //   而那首事件在未加载的 bank 里 ⇒ 游戏打一行
                    //     `cannot find music path: event:/music/act1_a1_v1`（21:59 那场实测），
                    //   **打完 Boss 之后整张地图没有音乐**（直到下次换房间才被重新 UpdateMusic）。
                    //   修法：先把 `_currentTrack`（和 `_failedTrack`）清空，让游戏自己
                    //   `UpdateMusic()` → `ResolveMusic` → `LoadActBank(本幕 bank, 本幕曲子)` 把它整个载回来，
                    //   再补 `UpdateTrack()`（下面统一那一次）把 Progress 写成 CombatEnd(7) = 胜利段落。
                    bool reloaded = false;
                    if (_foreignBankLoaded && ResetCurrentTrack(controller))
                    {
                        try { controller.UpdateMusic(); } catch { /* 忽略 */ }
                        reloaded = CurrentTrackOf(controller) != null;
                        if (reloaded)
                        {
                            Logger.Log("[CharBoss] BGM：本场播的是「b」套 bank 的曲子 ⇒ 本幕自己的 bank 已被换掉，" +
                                       "还原时先清空 _currentTrack 让游戏重新 ResolveMusic + LoadActBank（把本幕音乐载回来），" +
                                       "再走原来的 StopCustomMusic（胜利段落 / Progress=7 一字不动）");
                        }
                        else
                        {
                            Logger.Log("[CharBoss] BGM：⚠ 让游戏重新载本幕 bank 没成功（_currentTrack 仍为空）⇒ 照旧走 StopCustomMusic");
                        }
                    }
                    try { controller.StopCustomMusic(); } catch { /* 忽略 */ }
                }

                // ⚠ **一代音乐（A3 = ②）这条路会留下「战斗结束后整段没音乐」**：
                //   `TryPlayGen1` 为了压掉原版音乐调了 `StopMusic()`，而它是
                //   `stop_music` + `stop_ambience` + **`_currentTrack = null`** + 卸载这一幕的 bank。
                //   于是回头 `StopCustomMusic()` 只发 `stop_music`，`_currentTrack` 为空它**什么都不放回来**
                //   ⇒ 打完那三只故障机器人（黑球机 / 物理机 / 能力机）之后没有 BGM、也没有环境音。
                //   这里补一次 `UpdateMusic()`：重新按本局种子解析这一幕的 BGM、载回 bank、并刷环境音。
                if (!quiet && CurrentTrackOf(controller) == null)
                {
                    try { controller.UpdateMusic(); } catch { /* 忽略 */ }
                    Logger.Log("[CharBoss] BGM：还原时发现 _currentTrack 为空（一代音乐那条路会这样）" +
                               "⇒ 补一次 UpdateMusic() 把这一幕的 BGM 与环境音重新载回来");
                }

                // ⚠ 再补一次 `UpdateTrack()`：`StopCustomMusic()` 内部是「stop_music → 重新 update_music →
                //   设 Progress=7」，参数是紧跟着新起的那个事件实例设下去的，有可能被吞掉（用户 2026-10-30：
                //   「音乐有切换但并不是胜利音效」）。`UpdateTrack()` 是游戏自己在战斗结束时做的同一件事
                //   （`update_global_parameter("Progress", GetTrack(现在这个房间))`），补一次只是同值重复，无副作用。
                //   ⚠ 它的 postfix 会调 `TickRestore`，靠上面的 `_restoring` + 已清空的 `_playing` 拦住。
                try { controller.UpdateTrack(); } catch { /* 忽略 */ }
            }
            _bossDiedThisFight = false;          // 还原完就归零（下一场重新判）
            _loggedVanillaBgmFight = false;      // 下一场「人家自己有专属曲目」还能再报一次
            _foreignBankLoaded = false;          // 本幕 bank 已交还给原版（下一场重新记）
            Logger.Log($"[CharBoss] BGM：还原原版音乐（{reason}；原来在放 {was}）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM 停止失败: " + e.Message); }
        finally { _restoring = false; }
    }

    /// <summary>诊断用：一句话说清 BGM 的状态（写进日志，方便下次只凭日志判断）。</summary>
    internal static string DescribeState()
    {
        try
        {
            string pending = _restoreAtUsec == 0
                ? "无"
                : ((_restoreAtUsec - (long)Time.GetTicksUsec()) / 1000L) + "ms 后还原";
            return $"曲目={_playing ?? "<空>"} 占着={(_claimed ? "是" : "否")} 待还原={pending} " +
                   $"encounter={_playingEncounter ?? "<空>"}";
        }
        catch { return "曲目=<读数失败>"; }
    }

    /// <summary>现在是否处在任何战斗里（原版 <c>CombatManager.IsInProgress</c>）。</summary>
    private static bool CombatInProgress()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true; }
        catch { return false; }
    }

    /// <summary>我们现在放的是不是第三幕那首「女王」（永世沙漏的兜底也是它）。</summary>
    private static bool IsVantomTrack()
    {
        // 碎屑储君是**我们自己**把曲子指定成墨影幻灵那一首的 ⇒ 直接按「这一场是哪个遭遇」判断最稳
        // （BossBgm 里没有 `_currentTrack` 这个字段，那是游戏自己的）。
        try { return _playingEncounter != null && _playingEncounter.Contains("REGENT_DEBRIS"); }
        catch { return false; }
    }

    private static bool IsQueenTrack()
        => _playing != null && _playing.EndsWith("act3_boss_queen", StringComparison.Ordinal);

    /// <summary>
    /// ★★★ v0.2.1610（用户 2026-12-24：「我打血肉骨怎么没 bgm？」）：
    /// **乐加维林族母那首曲子的默认参数段是「沉睡」，几乎听不见** —— 离线渲染实测
    /// （`.tmp/audit-default-param-rms.py`）：
    ///   · `lagavulin_progress` 不写（默认 0）⇒ 连续 80 秒 RMS 都在 0.001~0.004（约 −54 dB）＝ 没音乐；
    ///   · 写 **1** ⇒ 立刻进正曲（RMS 0.03~0.13，能一直放下去）。
    /// 原版 `LagavulinMatriarch` 只在死亡时写 5（`docs/plans/sts2-vanilla-music-extraction.md` §12），
    /// 其它值一个都不发 —— 也就是说**原版那场战斗自己在原版里也是先沉睡**（它本来就是「睡着的乐加维林」）。
    /// 我们把这个事件借给**第一幕 6 只 Boss**用，谁都不去写参数 ⇒ 全场停在沉睡段 ＝ 用户听到的「没 BGM」。
    /// ⇒ 接管的那一刻（+ 玩家第 1 回合兜底）直接写 1。
    /// </summary>
    private static bool IsLagavulinTrack()
        => _playing != null && _playing.EndsWith("act1_b_boss_lagavulin_matriarch", StringComparison.Ordinal);

    // ── 内部实现 ───────────────────────────────────────────

    /// <summary>
    /// A3 选项②：播一代 ogg。★ 用户 2026-10-31 起**所有** Boss 都走这条（按自己所在幕挑曲），
    /// 只有 ogg 载入失败时才返回 false 让调用方退回别的方案。
    /// </summary>
    private static bool TryPlayGen1(string? encounterEntry, int act)
    {
        var resPath = Gen1OggFor(encounterEntry, act);
        if (string.IsNullOrEmpty(resPath)) return false;

        var controller = FindController();
        if (controller == null) { Logger.Log("[CharBoss] BGM：没找到 NRunMusicController，跳过"); return false; }

        StopOgg();

        // ⚠ 先**载入成功**再压掉原版音乐 —— 否则一旦 ogg 读不出来，
        // 就变成「原版音乐被停掉 + 我们的也没响」= 整场没有音乐（用户 2026-10-28 实测愤怒战无音乐）。
        AudioStream? stream = null;
        try { stream = AudioStreamOggVorbis.LoadFromFile(resPath); }
        catch (Exception le) { stream = null; Logger.Log("[CharBoss] BGM：ogg 载入异常 " + le.Message); }
        if (stream == null)
        {
            try { stream = ResourceLoader.Load<AudioStream>(resPath); } catch { stream = null; }
        }
        if (stream == null)
        {
            Logger.Log($"[CharBoss] BGM：ogg 载入失败（保持原版音乐）{resPath}");
            return false;
        }

        try { controller.Call("StopMusic"); } catch { /* 版本差异不致命 */ }
        try { if (stream is AudioStreamOggVorbis oggStream) oggStream.Loop = true; } catch { /* 忽略 */ }

        _player = new AudioStreamPlayer { Stream = stream, VolumeDb = -6f, Autoplay = true };
        controller.AddChild(_player);
        _player.Play();
        _playing = resPath;
        _claimed = true;
        _claimedCombat = CurrentCombatState();
        Logger.Log($"[CharBoss] BGM：{encounterEntry} → 播一代 {System.IO.Path.GetFileName(resPath)}（A3 = ②）");
        return true;
    }

    /// <summary>
    /// **嘉豪忍（`NINJA_JIAHAO`）那一场：一首很轻的底噪式 BGM**
    /// （★★ v0.2.1572，用户 2026-12-23：「嘉豪忍现在好像在用荣耀普通的音乐。要不给嘉豪忍加上音乐，
    ///   **就一直用墨影幻灵最低的那一段**，等艾伦沃克开始放音乐自然就被盖住了」）。
    ///
    /// 做法：放墨影幻灵那首 `event:/music/act1_boss_vantom`，并把它的分段参数
    /// `vantom_progress` **固定在 0** —— 原版墨影幻灵开场一个字节都不写、默认就是 0，
    /// 听感就是「很轻」那一段（用户 2026-12-16 的原版实测原话：「第一回合（墨点）似乎用的是 1
    /// 准备的音乐（很轻）」；反编译写点见 `VantomParam` 的说明：1 = 平静 / 2 = 蓄力 / 3 = 重音 / 5 = 死亡）。
    ///   · 这一场**没有任何地方**再写这个参数 —— 按回合的切段（1 → 2 → 3 → 1）只认碎屑储，
    ///     判据是 <see cref="IsVantomTrack"/>（`_playingEncounter` 含 `REGENT_DEBRIS`）；
    ///   · 他打出「艾伦·沃克」时，蕾忍 mod 会自己放 `Faded.mp3`（自建 `AudioStreamPlayer`）——
    ///     两层同时响，他那首自然压过这一层（用户口径「自然就被盖住了」）；
    ///   · 倒下时走**通用**链路：`OnLastBossDied` → `DeathParamOf` 认出这是墨影幻灵那首
    ///     ⇒ 写 `vantom_progress = 5`（死亡段落）→ `Restore` 还原本幕音乐 + 胜利段落；
    ///     「艾伦·沃克」那首的收尾仍由 <see cref="NinjaJiahaoBgm"/> 负责。
    ///
    /// ⚠ 他是**第三幕** Boss，而这支曲子在 `act1_a1/a2.bank` 里 ⇒ <see cref="EventAvailable"/>
    ///   走「额外载一份 bank」（`_foreignBankLoaded = true`，战后 `Restore` 把本幕 bank 整个载回来，
    ///   和第一幕用 b 套 bank 那三首是同一条已验证的路）。
    ///   载不出来时**不接管** —— 保持 v0.2.1571 之前的行为（让原版音乐继续放），
    ///   **绝不退回本幕默认那首「女王」**（那首很响，和「很轻的底」正好相反）。
    /// </summary>
    private static void JiahaoQuietVantomBegin(string encounterEntry)
    {
        const string evt = "event:/music/act1_boss_vantom";
        _playingEncounter = encounterEntry;
        _queenPhase2 = false;
        _ceremonialPhase2 = false;
        _vantomAccentTurn = -1;

        var controller = FindController();
        if (controller == null)
        {
            Logger.Log("[CharBoss] BGM：没找到 NRunMusicController ⇒ 嘉豪那场跳过（保持原版音乐）");
            return;
        }

        if (!EventAvailable(controller, evt, out string how))
        {
            Logger.Log($"[CharBoss] BGM：嘉豪（NINJA_JIAHAO）要放的「墨影幻灵」{evt} 这一幕拿不到（{how}）" +
                       " ⇒ **不接管**，保持原版音乐（不退回本幕默认那首女王）");
            return;
        }

        StopOgg();
        try { controller.PlayCustomMusic(evt); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM：嘉豪那场 PlayCustomMusic 失败（保持原版音乐）: " + e.Message);
            return;
        }

        _playing = evt;
        _claimed = true;
        _claimedCombat = CurrentCombatState();
        // 告诉 `NinjaJiahaoBgm`：这一场的死亡/胜利段落由通用链路走（它只负责停「艾伦·沃克」那两首）。
        try { Core.NinjaJiahaoBgm.NoteBossBgmClaimed(); } catch { /* 纯音频 */ }
        // 固定停在最轻那一段（0）。之后这一场没人再写它。
        SetParam(VantomParam, 0f);
        Logger.Log($"[CharBoss] BGM：嘉豪（NINJA_JIAHAO）→ 「墨影幻灵 · 最轻那一段」{evt}" +
                   $"（vantom_progress 固定 0；bank：{how}）—— 他打「艾伦·沃克」时那首会盖在这上面");
    }

    /// <summary>A3 选项①：按对照表播原版其他 Boss 的 FMOD 曲目。</summary>
    private static void PlayVanillaOther(string encounterEntry, int act)
    {
        var track = Lookup(encounterEntry, act);
        if (track.IsKeepVanilla)
        {
            Stop("这一场保持原版默认 Boss 音乐");
            Logger.Log($"[CharBoss] BGM：{encounterEntry} → {track.Name}");
            return;
        }
        if (track.Act >= 0 && track.Act != act)
        {
            // 硬播别的幕的事件 = 找不到事件（那个 bank 没加载）⇒ 会变成整场没音乐，所以宁可不接管
            Stop("曲目属于别的幕，不接管");
            Logger.Log($"[CharBoss] BGM：{encounterEntry} 的曲目「{track.Name}」属于第 {track.Act + 1} 幕，" +
                       $"当前是第 {act + 1} 幕 ⇒ 不接管，保持原版音乐");
            return;
        }

        var controller = FindController();
        if (controller == null) { Logger.Log("[CharBoss] BGM：没找到 NRunMusicController，跳过"); return; }

        // ⚠ 先确认**这一幕的 bank 里真的有这个事件**再切（用户 2026-10-30 的 `godot (5).log` 实证）：
        //     `cannot find music path: event:/music/act1_b_boss_waterfall_giant`
        //   一代二幕有两套 bank（`act1_*` / `act1_b_*`），哪一套被加载取决于**这张地图用哪套配乐**，
        //   所以「幕次对」并不等于「事件存在」。而 `PlayCustomMusic` 是 `stop_music` + `update_music` ——
        //   事件找不到时原版音乐已经被停了 ⇒ **那一整场没音乐**。
        //   现在用游戏自己的 `ActBankLoadRetry`（3 次 × 50ms）问一遍 proxy：`load_act_bank(bank, 事件)` 为真
        //   才算「这首歌这一幕确实能放」。
        //
        // ★ v0.2.270（用户 2026-10-31：「修 4」）：找不到时**不再直接放弃**，而是按顺序退让：
        //   ① 同一首曲换 bank 命名（`act1_b_boss_x` ↔ `act1_boss_x`）；
        //   ② 本模组自带的一代 ogg（PCK 里的资源，任何幕都能播）；
        //   ③ 表里其它曲目（挑这一幕 bank 里真有的，按表顺序，结果稳定）；
        //   ④ 全都不行才不接管、留原版音乐。
        string chosen = null;
        string chosenHow = "";
        foreach (var candidate in EventCandidates(track.Event, act))
        {
            if (EventAvailable(controller, candidate, out string how))
            {
                chosen = candidate;
                chosenHow = how;
                break;
            }
        }

        if (chosen == null)
        {
            // ② 自带 ogg：资源文件，不依赖这一幕的 bank
            if (TryPlayGen1(encounterEntry, act))
            {
                Logger.Log($"[CharBoss] BGM：{encounterEntry} 的曲目「{track.Name}」在 FMOD 里找不到" +
                           $"（{chosenHow}）⇒ 改播**本模组自带的一代曲目**（不依赖 bank）");
                return;
            }

            Stop("这一幕的 bank 里没有可用曲目，不接管");
            Logger.Log($"[CharBoss] BGM：{encounterEntry} 的曲目「{track.Name}」{track.Event} 在 FMOD 里找不到" +
                       $"（{chosenHow}），本模组也没有这一场的自带曲目 ⇒ 不接管，保持原版音乐" +
                       "（⚠ 直接切会变成整场没音乐）");
            return;
        }

        if (!string.Equals(chosen, track.Event, StringComparison.Ordinal))
        {
            Logger.Log($"[CharBoss] BGM：{encounterEntry} 的原曲「{track.Name}」{track.Event} 在本幕 bank 里没有" +
                       $"（{chosenHow}）⇒ 改用 {chosen}");
        }

        StopOgg();
        try { controller.PlayCustomMusic(chosen); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM：PlayCustomMusic 失败（保持原版）: " + e.Message); return; }

        _playing = chosen;
        _claimed = true;
        _claimedCombat = CurrentCombatState();
        Logger.Log($"[CharBoss] BGM：{encounterEntry} → 「{track.Name}」{chosen}（A3 = {BossConfig.DescribeBgmSource(BossConfig.BgmSource)}；bank：{chosenHow}）");

        // 女王那首：开局就把分段参数写成「一阶段」，与「原版女王自己会发的那一次」对齐。
        // （以前只有 IRONCLAD_VULN / SILENT_BREWER 两个 encounter 会发，其余走这首曲的 Boss 一次也没发过。）
        if (IsQueenTrack())
        {
            try { controller.UpdateMusicParameter(QueenParam, QueenPhase1); } catch { /* 忽略 */ }
        }

        // ★★★ v0.2.1610（用户 2026-12-24：「我打血肉骨怎么没 bgm？」）：乐加维林族母那首的
        //   **默认段是「沉睡」，约 −54 dB ＝ 听不见**（离线渲染：默认 80 秒全是 0.001~0.004，
        //   写 1 立刻进正曲）。原版那场本来就是「睡着的乐加维林」，它只在死亡时写 5；
        //   我们把这事件借给第一幕 6 只 Boss、谁都不写参数 ⇒ 整场停沉睡段 ＝ 没 BGM。
        if (IsLagavulinTrack())
        {
            try { controller.UpdateMusicParameter(LagavulinParam, LagavulinFightSection); } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] BGM：乐加维林族母那首开场写 lagavulin_progress={LagavulinFightSection:0.#}" +
                       "（离线实测：默认 0 = 沉睡段，80 秒 RMS 0.001~0.004 ≈ 听不见；1 才是战斗段）");
        }

        // ★★ v0.2.1302（用户 2026-12-15：「轰击储怎么一进战斗就开始放仪式兽 2 阶段的音乐了」）：
        //   **接管的那一刻就把分段参数摆到一阶段**，不再只依赖 `OnBossTurn` 那一次（它排在
        //   `PrepareTurn` 里，万一这次没被调到、或者晚于前几帧，前几秒就是上一场残留的段号）。
        //   仪式兽这首的「一阶段」是 **0**（原版一阶段根本不发这个值 ⇒ 默认 0），二阶段才是 1
        //   —— 详见 <see cref="CeremonialPhase1"/> 的说明。
        if (IsCeremonialTrack())
        {
            _ceremonialPhase2 = false;
            SetParam(CeremonialParam, CeremonialPhase1);
            Logger.Log($"[CharBoss] BGM：仪式兽那首开场分段 = 一阶段（ceremonial_beast_progress=" +
                       $"{CeremonialPhase1:0.#}；0 才是原版一阶段，1 是二阶段）");
        }

        // 墨影幻灵那首（碎屑储）：★ v0.2.1327 起开场摆回**默认 0**，不再是 1。
        // 用户 2026-12-16（v0.2.1326 实机）：「**战斗一开始就是 2**（长枪/蓄力那一段）」——
        // 根因就是我们开场写了 1。原版墨影幻灵**开场一个字节都不写**，参数停在默认值 0，
        // 而 0 听感就是「很轻」那一段（用户在原版那场亲口说的「第一回合很轻」）；
        // 写 1 会被听成「长枪 / 蓄力」那一段。这也解释了更早那句
        // 「似乎第一回合就开始放第二回合的音乐了」（v0.2.1324 反馈）——同一个根因。
        if (IsVantomTrack())
        {
            SetParam(VantomParam, 0f);
            Logger.Log("[CharBoss] BGM：墨影幻灵开场分段 = 默认 0（原版开场谁都没写 ⇒ 就是 0；" +
                       "1 会被听成「长枪/蓄力」那一段）");
        }
    }

    /// <summary>
    /// 曲目候选（按顺序去重）：
    ///   ① 这首事件本身（**必须在白名单里**，不在 ⇒ 一个候选都不给）；
    ///   ② 本幕默认曲（白名单成员）；
    ///   ③ 表里其它**白名单**曲目（按表顺序，结果稳定）。
    /// 调用方逐个问 `EventAvailable`，第一个"这一幕真能播"的就是答案。
    ///
    /// ★★ v0.2.1259：**删掉**了原来的「换 bank 命名再来一次」（`act1_b_boss_x` ↔ `act1_boss_x`）——
    ///   游戏的 FMOD 里这两套名字是**不同的事件**（存在的那一套才有音频，另一套根本不存在），
    ///   把它当候选只会去探一个不存在的事件（白探 3 次 + 打一堆 `music bank failed to load`）。
    ///   真正要换的是**bank**（a 套 / b 套），那件事在 <see cref="EventAvailable"/> 里按事件名分流。
    /// </summary>
    private static IEnumerable<string> EventCandidates(string preferred, int act)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (IsVerifiedEvent(preferred) && seen.Add(preferred)) yield return preferred;

        var def = DefaultForAct(act);
        if (IsVerifiedEvent(def.Event) && seen.Add(def.Event)) yield return def.Event;

        foreach (var other in FmodByEncounter.Values)
        {
            if (!IsVerifiedEvent(other.Event)) continue;
            if (seen.Add(other.Event)) yield return other.Event;
        }
    }

    /// <summary>
    /// 遭遇 → 曲目。
    ///   ① 表里有 → 用它（**但必须是白名单里的事件**；不在名单 ⇒ 不接管，改落 ②）；
    ///   ② 表里没有 → <see cref="DefaultForAct"/>（一层瀑布巨兽 / 二层帝皇蟹 / 三层女王）。
    /// ★★ v0.2.1259：② 与「表里有但没通过白名单」都**换成本幕默认曲**（不是 KeepVanilla）——
    ///    因为 `DefaultForAct` 那三首本身就是白名单成员（实机放过声），换过去一定有声；
    ///    直接 KeepVanilla 会让这只 Boss 退回「原版默认 Boss 音乐」，而原版 Boss 房本来就没有
    ///    专属曲（放的是本幕地图曲），等于又回到「boss 战没音乐」。
    /// </summary>
    private static Track Lookup(string encounterEntry, int act)
    {
        if (FmodByEncounter.TryGetValue(encounterEntry, out var track))
        {
            if (IsVerifiedEvent(track.Event)) return track;
            if (WarnedUnverified.Add(encounterEntry))
            {
                Logger.Log($"[CharBoss] BGM：⚠ {encounterEntry} 在对照表里填的是「{track.Name}」{track.Event}，" +
                           "**不在已验证曲目白名单里** ⇒ 拒绝接管（改落本幕默认曲）。" +
                           "要换曲子只能填 VerifiedEvents 里那几首");
            }
        }
        var def = DefaultForAct(act);
        return IsVerifiedEvent(def.Event) ? def : KeepVanilla;
    }


    /// <summary>
    /// ★★ v0.2.1260：**事件 → 它所在 bank** 的静态底表（**权威依据**）。
    ///
    /// 来源：用游戏自带的 `fmodstudio.dll`（FMOD Studio Core API）先载 `Master.strings.bank`（事件名表），
    /// 再逐个载 `res://banks/desktop/*.bank`，用 `Bank_GetEventList` + `EventDescription_GetPath`
    /// 把每个 bank 里的事件全名读出来。脚本：`.tmp\acestep-bank-events.py`（本表就是它的输出）。
    /// 与抽取产物 `D:\AI\acestep\vanilla\wav\manifest.tsv` 的 bank 列完全一致。
    ///
    /// ⚠ 这张表是**唯一**的「某个事件在哪个 bank」依据 —— **绝不再靠 `load_act_bank` 去试**
    ///   （那次试探会把本幕已载的 bank 再载一次 ⇒ `music bank failed to load` ⇒ 本幕 bank 被换掉
    ///    ⇒ 战后 `cannot find music path: event:/music/act1_a1_v1`，整张地图没音乐）。
    /// </summary>
    private static readonly Dictionary<string, string[]> EventBanks = new(StringComparer.Ordinal)
    {
        // ── 第一幕 ──
        // `act1_a1_v1` 只在 act1_a1 / `act1_a2_v2` 只在 act1_a2（地图曲每次只载其中一份）
        ["event:/music/act1_boss_the_kin"]                    = new[] { Bank("act1_a1"), Bank("act1_a2") },
        ["event:/music/act1_boss_vantom"]                     = new[] { Bank("act1_a1"), Bank("act1_a2") },
        ["event:/music/act1_boss_ceremonial_beast"]           = new[] { Bank("act1_a1"), Bank("act1_a2") },
        // ★ 这三个是「b」套（Underdocks）：**只**在 act1_b1 / act1_b2 里。
        //   Overgrowth 地图载的是 a 套 ⇒ 播它们**必须**额外把 act1_b1.bank 载进来。
        ["event:/music/act1_b_boss_waterfall_giant"]          = new[] { Bank("act1_b1"), Bank("act1_b2") },
        ["event:/music/act1_b_boss_soul_fysh"]                = new[] { Bank("act1_b1"), Bank("act1_b2") },
        ["event:/music/act1_b_boss_lagavulin_matriarch"]      = new[] { Bank("act1_b1"), Bank("act1_b2") },
        // ── 第二幕：三首 boss 曲在 act2_a1 / act2_a2 里都各有一份 ⇒ 永不需要额外载 bank ──
        ["event:/music/act2_boss_kaiser_crab"]                = new[] { Bank("act2_a1"), Bank("act2_a2") },
        ["event:/music/act2_boss_knowledge_demon"]            = new[] { Bank("act2_a1"), Bank("act2_a2") },
        ["event:/music/act2_boss_the_insatiable"]             = new[] { Bank("act2_a1"), Bank("act2_a2") },
        // ── 第三幕：三首 boss 曲（含**永世沙漏**）都在 act3_a1 / act3_a2 里 ⇒ 也不需要额外载 bank ──
        ["event:/music/act3_boss_queen"]                      = new[] { Bank("act3_a1"), Bank("act3_a2") },
        ["event:/music/act3_boss_test_subject"]               = new[] { Bank("act3_a1"), Bank("act3_a2") },
        ["event:/music/act3_boss_aeonglass"]                  = new[] { Bank("act3_a1"), Bank("act3_a2") },
    };

    private static string Bank(string name) => "res://banks/desktop/" + name + ".bank";

    /// <summary>这个事件可能在哪些 bank 里（不在表里 ⇒ 空数组）。</summary>
    private static string[] BanksForEvent(string evt)
        => EventBanks.TryGetValue(evt, out var b) ? b : Array.Empty<string>();

    /// <summary>
    /// **本幕此刻真正载着的那一份 bank**（`ResolveMusic` 每次只载 `MusicBankPaths[num]` 一份）。
    ///
    /// 两路都问不到返回 null：
    ///   ① 先看游戏自己的 `NRunMusicController._currentTrack`（它等于 `BgMusicOptions` 的第几项，
    ///      就对应 `MusicBankPaths` 的第几项）—— 这是**已经发生过的事实**，最准；
    ///   ② `_currentTrack` 为空（静默还原后 / 一代曲占着的时候）⇒ 拿游戏自己的
    ///      `ResolveMusic(null, 选项, bank, 种子)` 算一遍（它是纯函数，按 `Rng(seed,"bg_music")` 定 index），
    ///      得到的就是游戏下次 `UpdateMusic()` 会载的那一份。
    /// </summary>
    private static string? CurrentActBank(NRunMusicController controller)
    {
        try
        {
            var act = MultiBossPlan.RunStateOrNull()?.Act;
            if (act == null) return null;
            var options = act.BgMusicOptions;
            var banks = act.MusicBankPaths;
            if (options == null || banks == null || options.Length == 0 || banks.Length != options.Length) return null;

            string? current = CurrentTrackOf(controller);
            if (!string.IsNullOrEmpty(current))
            {
                for (int i = 0; i < options.Length; i++)
                {
                    if (string.Equals(options[i], current, StringComparison.Ordinal)) return banks[i];
                }
            }

            var seed = MultiBossPlan.RunStateOrNull()!.Rng.Seed;
            var selection = NRunMusicController.ResolveMusic(null, options, banks, seed);
            return selection?.BankPath;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★★ v0.2.1260 重写：**不再「试载 bank 问一句」**，改成「按静态表定位 + 只在必要时载一次额外 bank」。
    ///
    /// 事故回顾（v0.2.1259 的 `load_act_bank` 探测把音乐弄坏的那次）：
    ///   proxy 的 `load_act_bank(bank, 事件)` 会**真的去载 bank**；本幕自己的 bank 已经载着 ⇒
    ///   再载一次 FMOD 拒收 ⇒ `music bank failed to load: res://banks/desktop/act1_a1.bank`
    ///   （外面还套了 `ActBankLoadRetry`，重试 3 次后打出
    ///    `Act music bank load failed after 3 attempts`）；更要命的是这中间**本幕自己的 bank 被卸掉**，
    ///   于是战斗结束还原时 `event:/music/act1_a1_v1` 找不到 ⇒ **整张地图没有音乐**。
    ///   ⇒ 结论：**绝不对「本幕已载的 bank」调 `load_act_bank`**。
    ///
    /// 现在的判定（全部来自 <see cref="EventBanks"/> 与 <see cref="CurrentActBank"/>）：
    ///   ① 白名单外的事件 ⇒ 不接管、什么都不碰；
    ///   ② 事件所在的某一份 bank **就是本幕此刻载着的那一份** ⇒ 直接可用，**一个 bank 调用都不发**
    ///      （覆盖：第二幕全部、第三幕全部（含**永世沙漏**）、第一幕 a 套三首、Underdocks 地图下的 b 套三首）；
    ///   ③ 否则（只可能是「Overgrowth 地图 + 第一幕 b 套事件」：瀑布巨兽 / 灵魂异鱼 / **乐加维林族母**）⇒
    ///      **只载那一份需要的 bank 一次**（优先本幕 `MusicBankPaths` 里那一份 b 套，否则表里第一份），
    ///      载成功就记 `_foreignBankLoaded = true`，战斗结束时 <see cref="Restore"/> 会把本幕 bank 整个载回来；
    ///   ④ 载不出来 ⇒ 返回 false，调用方退回本幕默认曲（那首一定在本幕 bank 里）。
    /// </summary>
    private static bool EventAvailable(NRunMusicController controller, string evt, out string detail)
    {
        detail = "未检查";
        try
        {
            // ① 白名单之外的事件一律不碰（连 bank 都不去探）。
            if (!IsVerifiedEvent(evt)) { detail = "不在已验证曲目白名单里 ⇒ 不接管、不探 bank"; return false; }

            var eventBanks = BanksForEvent(evt);
            if (eventBanks.Length == 0) { detail = "事件不在「事件→bank」底表里 ⇒ 不接管"; return false; }

            var own = ActBankPaths() ?? Array.Empty<string>();

            // ② 事件就落在**本幕的 bank 集合**里 ⇒ 一定放得出来，**一个 bank 调用都不发**。
            //   为什么「集合里有」就等于「载着的那份里有」：`MusicBankPaths` 列的是**同一幕的整套 bank**
            //   （第一幕 a1+a2 / 第一幕 b1(+b2) / 第二幕 a1+a2 / 第三幕 a1+a2），`ResolveMusic` 每次只载其中
            //   一份（`bankPaths[num]`），而**同一套的两份含同样的事件**（见 <see cref="EventBanks"/>）⇒
            //   不管游戏选了哪一份，事件都在。
            foreach (var b in eventBanks)
            {
                foreach (var o in own)
                {
                    if (string.Equals(b, o, StringComparison.OrdinalIgnoreCase))
                    {
                        detail = $"本幕 bank 集合里有（{System.IO.Path.GetFileName(b)}；本幕载着的就是这一套）";
                        return true;
                    }
                }
            }

            // ③ 只可能是「Overgrowth 地图（a 套 bank）+ 第一幕 b 套事件（瀑布巨兽 / 灵魂异鱼 / 乐加维林族母）」：
            //    这种必须**额外载一份 bank**（`load_act_bank` 会把本幕那份换掉 ⇒ 记 `_foreignBankLoaded`，
            //    战后 `Restore` 会把本幕 bank 整个载回来）。
            string need = eventBanks[0];
            var proxy = ProxyOf(controller);
            if (proxy == null) { detail = "拿不到 proxy，没法额外载 bank ⇒ 不接管"; return false; }

            bool ok;
            try
            {
#if STS2_107
                ok = proxy.Call("load_act_bank", need, evt).AsBool();
#else
                ok = MegaCrit.Sts2.Core.Nodes.Audio.ActBankLoadRetry.Run(
                    need, () => proxy.Call("load_act_bank", need, evt).AsBool());
#endif
            }
            catch (Exception le) { detail = $"额外载 {System.IO.Path.GetFileName(need)} 异常：{le.Message}"; return false; }

            if (!ok)
            {
                detail = $"额外 bank {System.IO.Path.GetFileName(need)} 载不出来（本幕 bank 集合里没有这个事件）";
                return false;
            }

            _foreignBankLoaded = true;      // 本幕 bank 被换掉了 ⇒ 战后还原要重新载回来
            detail = $"额外载入 {System.IO.Path.GetFileName(need)}（本幕 bank 被换掉，战后还原）";
            return true;
        }
        catch (Exception e) { detail = "检查异常（按不接管处理）" + e.Message; return false; }
    }

    /// <summary>
    /// 这一场有没有为了播曲子而加载**本幕以外的那套 bank**（`act1_b1.bank`）。
    /// 有 ⇒ `load_act_bank` 已经把本幕自己的 bank 顶掉了，战斗结束时 `_currentTrack` 那首放不出来
    /// （实测 `godot.log`：`cannot find music path: event:/music/act1_a1_v1`）⇒ 还原时要重新 Resolve + 载 bank。
    /// </summary>
    private static bool _foreignBankLoaded;

    /// <summary>`NRunMusicController._proxy`（私有字段）：真正跟 FMOD 打交道的那颗节点。</summary>
    private static Godot.Node? ProxyOf(NRunMusicController controller)
    {
        try
        {
            _proxyField ??= HarmonyLib.AccessTools.Field(typeof(NRunMusicController), "_proxy");
            return _proxyField?.GetValue(controller) as Godot.Node;
        }
        catch { return null; }
    }

    private static System.Reflection.FieldInfo? _proxyField;

    /// <summary>本幕的 FMOD bank 路径表（`ActModel.MusicBankPaths`）。</summary>
    private static string[]? ActBankPaths()
    {
        try { return MultiBossPlan.RunStateOrNull()?.Act?.MusicBankPaths; }
        catch { return null; }
    }

    /// <summary>给当前正在播的曲目设一个事件内参数（拿不到控制器 / 事件还没起就静默忽略）。</summary>
    /// <returns>是否真的把调用发出去了。</returns>
    private static bool SetParam(string label, float value)
        => TryController(c => c.UpdateMusicParameter(label, value));

    private static bool TryController(Action<NRunMusicController> action)
    {
        try
        {
            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM：拿不到 NRunMusicController，参数没发出去");
                return false;
            }
            action(controller);
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] BGM：调用失败 {e.Message}");
            return false;
        }
    }

    /// <summary>当前是第几幕（0 起）。拿不到按 0。</summary>
    private static int CurrentActIndex()
        => BossActIndex.Resolve(() => MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState());

    /// <summary>当前这一份战斗状态（**只当「这是哪一场」的身份用** —— 同一场里每只 Boss 拿到的都是同一个对象）。</summary>
    private static object? CurrentCombatState()
    {
        try { return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState(); }
        catch { return null; }
    }

    /// <summary>本场遭遇 entry（`OnCombatStart` 时记下的那个）。自制分层音乐系统用它对账。</summary>
    internal static string? CurrentEncounterEntry => _playingEncounter;

    /// <summary>
    /// 自制分层音乐（神格观 / 华丽猎）的播放器要挂在哪 —— 就是原版那个音乐控制器。
    /// 给 `SlyBgm` 复用，省得它再抄一份「先问 Instance、再扫场景树」的查找逻辑。
    /// </summary>
    internal static NRunMusicController? FindControllerForLayers() => FindController();

    /// <summary>
    /// 自制分层音乐接管时，把「这一场我们占着音乐」登记到通用状态里。
    ///
    /// 为什么必须登记：`_playing == null` 时 <see cref="OnLastBossDied"/> 会**直接返回**，
    /// 于是打死 Boss 之后既不放死亡段落也不还原 —— 用户 2026-11-08 报过的
    /// 「击败仆从储时没有放胜利音效」就是这个成因。登记之后它走通用还原路径
    /// （`DeathParamOf` 认不出我们自己的 pcm ⇒「没有已知的死亡段落参数 ⇒ 立刻还原原版音乐」，
    /// 正是我们要的行为：自制曲没有死亡段落，打死了就当场交还原版）。
    /// </summary>
    internal static void PublishCustomClaim(string playingRes)
    {
        _claimed = true;
        _claimedCombat = CurrentCombatState();
        _playing = playingRes;
        // ★ v0.2.1570：记下「这一场是自制曲接管的」⇒ 战斗真正结束时补一次胜利音乐
        //   （见 GiveVictoryMusicBack 的说明）。
        _customLayerFight = true;
    }

    /// <summary>
    /// 本场是不是「自制曲」（《登神》/《谢幕》/《肃清》）接管的 —— 战斗结束时靠它决定要不要补胜利音乐。
    /// </summary>
    private static bool _customLayerFight;

    /// <summary>`NRunMusicController._currentTrack` 的对外只读入口（给 `NinjaJiahaoBgm` 用）。</summary>
    internal static string? CurrentTrackOfPublic(NRunMusicController controller) => CurrentTrackOf(controller);

    /// <summary>
    /// ★★★ v0.2.1570（用户 2026-12-23：「**有自制 bgm 的 boss 死亡后好像不会正常播放胜利 bgm，
    /// 只是他们自己的 bgm 结束。修一下**」）：**战斗真正结束后**，把自制曲那几位的胜利音乐补回来。
    ///
    /// 根因链（反编译实证）：
    ///   · 三位自制曲 Boss（神格观《登神》/ 华丽猎《谢幕》/ 根除骨《肃清》）接管时都调过
    ///     `NRunMusicController.StopMusic()` ⇒ 它里面有 `_currentTrack = null` + `UnloadActBanks()`；
    ///   · 胜利音乐的唯一来源是 `StopCustomMusic()`：`stop_music` + **`if (_currentTrack != null)`**
    ///     `update_music(_currentTrack)` + `Progress = 7`（CombatEnd）。`_currentTrack` 是 null ⇒
    ///     **只发了 stop_music，胜利段一声不响**（这就是「他们自己的 bgm 一结束就没了」）。
    ///   · `Restore()` 虽然会补一次 `UpdateMusic()`，但那是在**她倒下那一帧**（`IsInProgress` 还是 true）
    ///     ⇒ `UpdateTrack()` 算出来是 Enemy/Elite 段，不是胜利段（CombatEnd 只在
    ///     `GetTrack` 的 `roomType.IsCombatRoom() && !CombatManager.IsInProgress` 分支里）。
    ///
    /// 现在：`Hook.AfterCombatEnd` / `AfterCombatVictory`（`EndCombatInternal` 里 `IsInProgress = false`
    /// 之后、游戏自己那句 `UpdateTrack()` 之前）→ `BossHandUi.EndFight` → 调这里：
    ///   ① `_currentTrack == null` ⇒ `UpdateMusic()`（重新载 bank + 拿回本幕曲子）
    ///   ② `StopCustomMusic()` = stop_music + update_music(_currentTrack) + **Progress = 7（胜利段）**
    ///   ③ `UpdateTrack()`（此刻 `GetTrack` 会算成 CombatEnd）
    /// 只对「本场自制曲接管过」生效，普通 Boss 一个字节都不碰；幂等（`_customLayerFight` 用后清零）。
    /// </summary>
    internal static void GiveVictoryMusicBack(string reason)
    {
        try
        {
            if (!_customLayerFight) return;
            _customLayerFight = false;
            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM：自制曲那一场结束，但找不到 NRunMusicController ⇒ 补不了胜利音乐");
                return;
            }
            bool hadTrack;
            try { hadTrack = CurrentTrackOf(controller) != null; } catch { hadTrack = true; }
            if (!hadTrack)
            {
                try { controller.UpdateMusic(); } catch (Exception e) { Logger.Log("[CharBoss] BGM：UpdateMusic 失败: " + e.Message); }
                Logger.Log("[CharBoss] BGM：自制曲那一场结束 ⇒ _currentTrack 为空（StopMusic 清过）" +
                           "⇒ 先 UpdateMusic() 把本幕音乐载回来");
            }
            try { controller.StopCustomMusic(); } catch (Exception e) { Logger.Log("[CharBoss] BGM：StopCustomMusic 失败: " + e.Message); }
            try { controller.UpdateTrack(); } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] BGM：自制曲那一场结束（{reason}）⇒ 已补胜利音乐" +
                       $"（{(_currentTrackNull(controller) ? "UpdateMusic+StopCustomMusic+UpdateTrack" : "StopCustomMusic+UpdateTrack")}）" +
                       $"｜此刻 _currentTrack={CurrentTrackOf(controller) ?? "<空>"} 战斗中={CombatInProgress()} 房间={RoomTypeName()}");

            // ★★ v0.2.1574（用户 2026-12-23：「自制音乐的 boss 战斗结束时还是没有正常放胜利音乐
            //   （我刚刚试了根除骨就是这样）」）：同步那一串**不够** —— 再延迟补写两次。
            //   为什么：自制曲那几位接管时调过 `StopMusic()`，它把 `_currentTrack` 清空 + **卸载了本幕 bank**，
            //   所以上面那次 `UpdateMusic()` 是「刚把 bank 载回来 + 刚 update_music 起播」，
            //   而 `Progress=7`（胜利段）是在**同一帧**紧跟着写的 —— 反编译 `UpdateMusic` 里那句
            //   `_proxy.Call(update_global_parameter, "Progress", 0)` 也是同一形态 ⇒ 这种
            //   「刚起播就写参数」会被 FMOD 吞掉（本文件 `Restore` 那段注释早就记过同一个坑）。
            //   普通 Boss 没这个毛病：他们的 bank 一直是载着的、音乐一直在响，写 7 就生效。
            //   ⇒ 等 0.35s / 0.95s，等这一首真的在响之后再各写一次全局 `Progress=7`
            //     （直接写全局参数，不走 `UpdateTrack()` —— 它要按房间类型推算，此刻算出来可能是
            //       Elite/Boss(6) 或 Init(0)，反而把 7 盖掉）。
            //   纯音频、不碰任何战斗状态；只对「本场自制曲接管过」生效（`_customLayerFight` 已清零 ⇒ 只排一次）。
            _ = VictoryCueReassertAsync(controller, reason);
        }
        catch (Exception e) { Logger.Log("[CharBoss] BGM：补胜利音乐失败: " + e.Message); }
    }

    /// <summary>
    /// 延迟补写胜利段落（`Progress=7`）两次（0.35s / 0.95s）。纯音频，绝不打断游戏。
    /// 详见 <see cref="GiveVictoryMusicBack"/> 里 v0.2.1574 那段说明。
    /// </summary>
    private static async System.Threading.Tasks.Task VictoryCueReassertAsync(NRunMusicController? controller, string reason)
    {
        try
        {
            await System.Threading.Tasks.Task.Delay(350);
            for (int i = 0; i < 2; i++)
            {
                if (i > 0) await System.Threading.Tasks.Task.Delay(600);
                try
                {
                    var c = NRunMusicController.Instance ?? controller;
                    if (c == null) return;
                    bool reloaded = false;
                    if (CurrentTrackOf(c) == null)
                    {
                        try { c.UpdateMusic(); } catch { /* 忽略 */ }
                        reloaded = true;
                    }
                    bool wrote = SetGlobalProgress(c, (float)MusicProgressCombatEnd);
                    Logger.Log($"[CharBoss] BGM：胜利段落补写第 {i + 1} 次（{reason}）⇒ Progress={MusicProgressCombatEnd} " +
                               $"{(wrote ? "已写" : "⚠ 没写出去")}{(reloaded ? "（先补了一次 UpdateMusic）" : string.Empty)}" +
                               $"｜_currentTrack={CurrentTrackOf(c) ?? "<空>"} 战斗中={CombatInProgress()} 房间={RoomTypeName()}" +
                               $" 游戏自己调 UpdateTrack 的次数={Patches.MusicTrace.UpdateTrackCalls}");
                }
                catch { /* 纯音频 */ }
            }
        }
        catch { /* 纯音频 */ }
    }

    /// <summary>原版 `MusicProgressTrack.CombatEnd` = <c>7</c>（反编译 `NRunMusicController.MusicProgressTrack`）。</summary>
    private const int MusicProgressCombatEnd = 7;

    /// <summary>
    /// 直接写 FMOD 全局参数 `Progress`（= 原版 `NRunMusicController.UpdateTrack()` 内部那一步，
    /// 私有重载 `UpdateTrack(string label, float trackIndex)` → `update_global_parameter(label, value)`）。
    /// 与公开的 `UpdateTrack()` 不同：**不按房间类型推算**，所以不会被「此刻的战斗/房间状态」改成别的段。
    /// </summary>
    private static bool SetGlobalProgress(NRunMusicController controller, float value)
    {
        try
        {
            _updateTrackPrivate ??= HarmonyLib.AccessTools.Method(typeof(NRunMusicController), "UpdateTrack",
                new[] { typeof(string), typeof(float) });
            if (_updateTrackPrivate == null)
            {
                Logger.Log("[CharBoss] BGM：找不到私有 UpdateTrack(string, float) ⇒ 写不了全局 Progress");
                return false;
            }
            _updateTrackPrivate.Invoke(controller, new object[] { "Progress", value });
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM：写全局 Progress 失败: " + e.Message);
            return false;
        }
    }

    private static System.Reflection.MethodInfo? _updateTrackPrivate;

    /// <summary>此刻 `_runState.CurrentRoom.RoomType` 的名字（诊断用，拿不到返回 `?`）。</summary>
    private static string RoomTypeName()
    {
        try { return MultiBossPlan.RunStateOrNull()?.CurrentRoom?.RoomType.ToString() ?? "<空>"; }
        catch { return "?"; }
    }

    private static bool _currentTrackNull(NRunMusicController controller)
    {
        try { return CurrentTrackOf(controller) == null; } catch { return false; }
    }

    /// <summary>本场遭遇是不是自带专属曲目（`EncounterModel.HasBgm`；原版/别的模组的 Boss 会有）。</summary>
    private static bool CurrentEncounterHasBgm(out string customBgm)
    {
        customBgm = string.Empty;
        try
        {
            var encounter = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState()?.Encounter;
            if (encounter == null) return false;
            var bgm = encounter.CustomBgm;
            if (string.IsNullOrEmpty(bgm)) return false;
            customBgm = bgm;
            return true;
        }
        catch { return false; }
    }

    /// <summary>`NRunMusicController._currentTrack`（私有字段）。它为空时 `StopCustomMusic()` **不会**放出音乐。</summary>
    private static string? CurrentTrackOf(NRunMusicController controller)
    {
        try
        {
            _currentTrackField ??= HarmonyLib.AccessTools.Field(typeof(NRunMusicController), "_currentTrack");
            return _currentTrackField?.GetValue(controller) as string;
        }
        catch { return null; }
    }

    private static System.Reflection.FieldInfo? _currentTrackField;

    private static System.Reflection.FieldInfo? _failedTrackField;

    /// <summary>
    /// 把 `NRunMusicController._currentTrack`（+ `_failedTrack`）**清空**，好让 `UpdateMusic()` 重新
    /// `ResolveMusic` → `LoadActBank(本幕 bank, 本幕曲子)` → `update_music`。
    ///
    /// 为什么需要：`UpdateMusic()` 里 `ResolveMusic(_currentTrack, …)` 在「解出来的曲目 == `_currentTrack`」
    /// 时**直接返回 null**（什么都不做）⇒ 本幕 bank 被我们换掉之后，光调 `UpdateMusic()` 不会重新载 bank。
    /// 清空之后它才会走完整的「载 bank + 播 + Progress=0 + 刷环境音」那条原版路径。
    /// 拿不到字段就返回 false（调用方退回原来的 `StopCustomMusic()`）。
    /// </summary>
    private static bool ResetCurrentTrack(NRunMusicController controller)
    {
        try
        {
            _currentTrackField ??= HarmonyLib.AccessTools.Field(typeof(NRunMusicController), "_currentTrack");
            if (_currentTrackField == null) return false;
            _currentTrackField.SetValue(controller, null);
            try
            {
                _failedTrackField ??= HarmonyLib.AccessTools.Field(typeof(NRunMusicController), "_failedTrack");
                _failedTrackField?.SetValue(controller, null);
            }
            catch { /* 忽略 */ }
            return true;
        }
        catch { return false; }
    }

    private static void StopOgg()
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player))
            {
                _player.Stop();
                _player.QueueFree();
            }
        }
        catch { /* 忽略 */ }
        _player = null;
    }

    /// <summary>拿音乐控制器：先问 <see cref="NRunMusicController.Instance"/>，拿不到再在场景树里找。</summary>
    private static NRunMusicController? FindController()
    {
        try
        {
            var direct = NRunMusicController.Instance;
            if (direct != null) return direct;
        }
        catch { /* 退回场景树 */ }

        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            var root = tree?.Root;
            return root == null ? null : FindIn(root);
        }
        catch { return null; }
    }

    private static NRunMusicController? FindIn(Node node)
    {
        try
        {
            if (node is NRunMusicController c) return c;
            foreach (var child in node.GetChildren())
            {
                if (child is not Node n) continue;
                var found = FindIn(n);
                if (found != null) return found;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    // ══════════════════════════════════════════════════════════════════════
    // 神格观（WATCHER_DIVINITY_BOSS_ENCOUNTER）四段分层音乐（2026-12-12 用户规格）
    //
    // 四段与切换规则（用户原话口径）：
    //   · 真言 0~3 ⇒ 第 1 段；4~6 ⇒ 第 2 段；7~9 ⇒ 第 3 段；进神格 ⇒ 第 4 段。
    //   · 前三段之间**直接切**，且**切到切换前相同的播放位置** —— 四段是同一个 64 拍
    //     时间轴、同一主旋律，所以同位播放时旋律连续，只有其他声部在变。
    //   · 进神格：先播 1.5 s 衔接，再让第四段**从头**开始（不需要位置连续）。
    //   · 神格期间一直播第四段，**不因真言变化而切**。
    //   · 「她本来在神格、真言又满 10 层 ⇒ 先退姿态再重新进神格」那种情况
    //     **不换音乐**：靠 _wInDivinity 只认稳态 + 0.3 s 退出防抖实现。
    //   · 画圈为空 / 警惕 等真正退出神格后，再按当前真言层数切回前三段。
    //
    // 素材是 44.1 kHz 16 bit 立体声**裸 PCM**（不是 ogg）：本机 libsndfile 的 Vorbis
    // 编码器会栈溢出（0xC00000FD），PyAV 这版又没有 libvorbis。裸 PCM 无损、无编码风险，
    // 代价是体积（四段约 40 MB）。
    //
    // ★ v0.2.1230：四段不再等长 —— 主旋律换成用户在 Cubase 里改的那一版（19 小节）后：
    //   · 第 1~3 段（真言 0~3 / 4~6 / 7~9）：4/4、92 BPM、**19 小节 = 76 个四分音符
    //     = 49.5652 s = 2185826 帧**
    //   · 第 4 段（神格）：**25 小节 = 100 个四分音符 = 65.2174 s = 2876087 帧**
    //     （前 19 小节是同一主旋律，后 6 小节是繁复展开，含尖塔完整动机 B–C–D–C–B）
    //   前三段必须等长（它们之间是「切段不切位置」的硬切）；第四段是进神格后从头播放，
    //   所以可以更长 ⇒ `LoopEnd` 必须**按每段自己的帧数**设（`LoadWatcherPcm` 的 loopFrames 形参）。
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>四段自制曲目只给这一场用（神格观）。</summary>
    private const string WatcherEncounter = "WATCHER_DIVINITY_BOSS_ENCOUNTER";

    /// <summary>嘉豪（三层蕾忍 `NINJA_JIAHAO`）的遭遇 —— 本场**不接管** BGM（见 <see cref="OnCombatStart"/>）。</summary>
    private const string NinjaJiahaoBossEncounter = "NINJA_JIAHAO_BOSS_ENCOUNTER";

    private const int WatcherRate = 44100;

    /// <summary>
    /// 第 1~3 段的循环长度：4/4、92 BPM、19 小节 = 76 个四分音符 = 49.5652 s =
    /// 2185826 帧（与 seg1~3.pcm 的裁剪长度一致）。前三段**必须**共用这一个值。
    /// </summary>
    private const int WatcherBandLoopFrames = 2185826;

    /// <summary>
    /// 第 4 段（神格）自己的循环长度：19 小节主旋律 + 6 小节繁复展开 = 25 小节 =
    /// 100 个四分音符 = 65.2174 s = 2876087 帧（与 seg4.pcm 一致）。
    /// 它比前三段长 6 小节 —— 这正是「LoopEnd 按段设」要解决的事。
    /// </summary>
    private const int WatcherDivinityLoopFrames = 2876087;

    /// <summary>每段自己的循环帧数（前三段相同，第四段更长）。</summary>
    private static readonly int[] WatcherSegLoopFrames =
    {
        WatcherBandLoopFrames,     // seg1（真言 0~3）
        WatcherBandLoopFrames,     // seg2（真言 4~6）
        WatcherBandLoopFrames,     // seg3（真言 7~9）
        WatcherDivinityLoopFrames, // seg4（神格）
    };

    private static readonly string[] WatcherSegRes =
    {
        "res://CharacterBosses/audio/custom/watcher/seg1.pcm",   // 真言 0~3
        "res://CharacterBosses/audio/custom/watcher/seg2.pcm",   // 真言 4~6
        "res://CharacterBosses/audio/custom/watcher/seg3.pcm",   // 真言 7~9
        "res://CharacterBosses/audio/custom/watcher/seg4.pcm",   // 神格
    };

    private const string WatcherTransRes = "res://CharacterBosses/audio/custom/watcher/trans.pcm";

    /// <summary>
    /// 退出神格的衔接：下行 A5→G5→F5→**落 E5**。
    /// 落 E5 不是随便挑的 —— 前三段都是从第 1 小节的主旋律 E5 起唱（`MOTIV[0]`），
    /// 所以同一段衔接能自然接进第 1 / 2 / 3 段的任意一段（用户 2026-12-13）。
    /// </summary>
    private const string WatcherExitRes = "res://CharacterBosses/audio/custom/watcher/exit.pcm";

    /// <summary>神格里「先退再进」不应重放衔接，用这个冷却把那种抖动吃掉。</summary>
    private const double WatcherDivReentryCooldownSec = 2.5;
    /// <summary>退出神格的防抖窗口（比进神格宽，因为退→进可能隔着一次 await）。</summary>
    private const long WatcherDivExitDebounceUsec = 600_000;

    private static AudioStreamWav?[]? _wSegs;
    private static AudioStreamWav? _wTrans;
    private static AudioStreamWav? _wExit;
    private static long _wExitEndsUsec;
    private static int _wPendingBand = -1;
    private static long _wLastDivEnterUsec;
    /// <summary>诊断日志剩余条数（只在前几帧打，避免刷屏）。</summary>
    private static int _wDiagLeft;
    private static AudioStreamPlayer? _wPlayer;
    private static AudioStreamPlayer? _wTransPlayer;
    private static NRunMusicController? _wController;
    private static int _wIdx = -1;
    private static bool _wActive;
    private static bool _wInDivinity;
    private static long _wDivLeftUsec;
    private static long _wTransEndsUsec;
    private static int _wLastBand = -99;

    /// <summary>正在淡出的上一段播放器（换段时用，避免硬切爆音/断层）。</summary>
    private static AudioStreamPlayer? _wFading;
    private static long _wFadeStartUsec;
    /// <summary>这次淡出用多长（换段 0.80 s；进/退神格的衔接用 0.25 s 快淡出）。</summary>
    private static double _wFadeLenSec = WatcherFadeSec;
    private const double WatcherFadeSec = 0.80;
    /// <summary>衔接开始前把当前段压掉用的快淡出时长（用户：衔接时原来的音乐不该继续响）。</summary>
    private const double WatcherQuickFadeSec = 0.25;
    /// <summary>
    /// 衔接**只留这么一点点**和下一段重叠（用户 2026-12-13：「进和退神格的衔接音色有些尖锐，
    /// 并且衔接播放时原本音乐还在播放，感觉非常怪异，应该是 3-衔接-4 这 3 段无缝衔接的」）。
    /// 以前是 0.40 s：衔接的尾巴和第四段的头叠在一起两边同时响 ⇒ 听感就是「原来的音乐还在放」。
    /// 现在只为吃掉逐帧检测可能造成的 1~2 帧缝隙，留 50 ms。
    /// </summary>
    private const double WatcherTransOverlapSec = 0.05;

    /// <summary>
    /// 把裸 PCM 包成可循环的 AudioStreamWav（无头文件，格式固定）。
    /// <paramref name="loopFrames"/> = 这一段的循环长度（帧）—— 每段各自不同，见
    /// <see cref="WatcherSegLoopFrames"/>：前三段 2185826、第四段 2876087。
    /// 0 表示不循环（衔接素材）。
    /// </summary>
    private static AudioStreamWav? LoadWatcherPcm(string resPath, bool loop, int loopFrames)
    {
        try
        {
            byte[]? bytes = Godot.FileAccess.GetFileAsBytes(resPath);
            if (bytes == null || bytes.Length < 4)
            {
                Logger.Log($"[CharBoss] BGM(观者)：{System.IO.Path.GetFileName(resPath)} 读不到 ⇒ 放弃自制曲");
                return null;
            }
            var wav = new AudioStreamWav
            {
                Data = bytes,
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = WatcherRate,
                Stereo = true,
            };
            if (loop)
            {
                wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
                wav.LoopBegin = 0;
                // 16 bit 立体声 ⇒ 一帧 4 字节；素材比循环点长的话（渲染尾巴）不能按帧数越界
                int framesInData = bytes.Length / 4;
                wav.LoopEnd = loopFrames > 0 && loopFrames < framesInData ? loopFrames : framesInData;
            }
            return wav;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者)：PCM 载入失败 " + e.Message);
            return null;
        }
    }

    /// <summary>这一场是不是神格观。是就接管音乐并播第一段。</summary>
    internal static void WatcherLayersBegin(string? encounterEntry)
    {
        try
        {
            if (!string.Equals(encounterEntry, WatcherEncounter, StringComparison.Ordinal)) return;

            var controller = FindController();
            if (controller == null)
            {
                Logger.Log("[CharBoss] BGM(观者)：没找到 NRunMusicController ⇒ 保持原版音乐");
                return;
            }

            var segs = new AudioStreamWav?[WatcherSegRes.Length];
            for (int i = 0; i < segs.Length; i++)
                segs[i] = LoadWatcherPcm(WatcherSegRes[i], loop: true, loopFrames: WatcherSegLoopFrames[i]);
            if (segs[0] == null)
            {
                Logger.Log("[CharBoss] BGM(观者)：第一段载不出来 ⇒ 回退原版音乐");
                return;
            }

            StopOgg();                                  // 别和一代曲播放器抢
            try { controller.Call("StopMusic"); } catch { /* 版本差异不致命 */ }

            _wController = controller;
            _wSegs = segs;
            _wTrans = LoadWatcherPcm(WatcherTransRes, loop: false, loopFrames: 0);
            _wExit = LoadWatcherPcm(WatcherExitRes, loop: false, loopFrames: 0);
            _wActive = true;
            _wInDivinity = false;
            _wDivLeftUsec = 0;
            _wTransEndsUsec = 0;
            _wLastBand = -99;
            _wIdx = -1;
            _claimed = true;
            _claimedCombat = CurrentCombatState();
            // 不能留空：留空会让旧的「曲目分段」逻辑每回合喊一次「没接管音乐⇒不推进分段」，
            // 那段逻辑用 _playing 非空来判「这一场我们占着音乐」。
            _playing = WatcherSegRes[0];
            // ★ v0.2.1570：神格观这条不走 `PublishCustomClaim` ⇒ 这里也要记「本场是自制曲接管的」
            //   （战斗结束时靠它补胜利音乐，见 `GiveVictoryMusicBack`）。
            _customLayerFight = true;

            _wDiagLeft = 3;
            PlayWatcherSegment(0, 0.0);
            Logger.Log("[CharBoss] BGM(观者)：《登神》接管成功，播第 1 段（真言 0~3）"
                       + (_wTrans == null ? "；⚠ 衔接素材缺失，进神格将直接跳第四段" : ""));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 接管失败: " + e.Message);
        }
    }

    /// <summary>换段；<paramref name="pos"/> = 从该播放位置开始（前三段之间保持位置一致）。</summary>
    private static void PlayWatcherSegment(int idx, double pos)
    {
        try
        {
            if (_wSegs == null || idx < 0 || idx >= _wSegs.Length) return;
            var stream = _wSegs[idx];
            if (stream == null) return;

            if (_wPlayer == null || !GodotObject.IsInstanceValid(_wPlayer))
            {
                _wPlayer = new AudioStreamPlayer { VolumeDb = -6f };
                _wController?.AddChild(_wPlayer);
            }
            _wPlayer.Stream = stream;
            if (pos < 0) pos = 0;
            // 回绕按**目标段自己的**长度算：前三段之间切段时 pos 来自同一长度的时间轴
            // （所以「切段不切位置」仍然精确）；第四段更长，但它只从 0 起播，
            // 不会把前三段的位置带进来。
            double segSec = (double)WatcherSegLoopFrames[idx] / WatcherRate;
            if (pos > segSec) pos = 0;
            _wPlayer.Play((float)pos);
            _wIdx = idx;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 换段失败: " + e.Message);
        }
    }

    /// <summary>真言层数 → 段索引（0~2）。</summary>
    private static int WatcherBandOf(int mantra) => mantra >= 7 ? 2 : (mantra >= 4 ? 1 : 0);

    private static double WatcherPosition()
    {
        try
        {
            if (_wPlayer != null && GodotObject.IsInstanceValid(_wPlayer) && _wPlayer.Playing)
                return _wPlayer.GetPlaybackPosition();
        }
        catch { /* 忽略 */ }
        return 0.0;
    }

    /// <summary>进神格：停当前段 → 播衔接 → 衔接放完再由 Tick 起第四段（从头）。</summary>
    private static void WatcherPlayTransition()
    {
        try
        {
            long nowUs = (long)Godot.Time.GetTicksUsec();
            // ★ 已经播着第四段、或刚进过神格 ⇒ **不重放衔接**，继续第四段。
            //   用户 2026-12-13：「她处于神格时再次满 10 层真言进神格（代码是先退神格再进
            //   神格），还是会导致衔接再放一遍」。退→进之间可能隔着一次 await（>0.3 s），
            //   所以光靠退出防抖不够，这里用「已经在第四段 / 进入冷却」两道判据兜住。
            if (_wIdx == 3
                || (_wLastDivEnterUsec > 0
                    && nowUs - _wLastDivEnterUsec < (long)(WatcherDivReentryCooldownSec * 1_000_000.0)))
            {
                if (_wIdx != 3) PlayWatcherSegment(3, 0.0);
                Logger.Log("[CharBoss] BGM(观者)：已在神格（或刚进过）⇒ 不重放衔接，继续第四段");
                return;
            }
            _wLastDivEnterUsec = nowUs;

            if (_wTrans == null) { StartSegmentWithFade(3, 0.0, nowUs); return; }
            // ★★ v0.2.1219（用户：「衔接播放时原本音乐还在播放，感觉非常怪异，应该是 3-衔接-4 无缝衔接」）：
            //   衔接一开始就**把当前段快速淡出**（0.25 s，不硬停，避免爆音）⇒ 听感是
            //   「第三段 → 只剩衔接 → 第四段」，两段音乐不再同时响。
            //   第四段在衔接结束前 50 ms 起来（`WatcherTransOverlapSec`），只为吃掉帧缝隙。
            DetachCurrentForTransition(nowUs, WatcherQuickFadeSec);

            if (_wTransPlayer == null || !GodotObject.IsInstanceValid(_wTransPlayer))
            {
                _wTransPlayer = new AudioStreamPlayer { VolumeDb = -6f };
                _wController?.AddChild(_wTransPlayer);
            }
            _wTransPlayer.Stream = _wTrans;
            _wTransPlayer.Play();
            double dur = 1.5;
            try { dur = _wTrans.GetLength(); } catch { /* 用默认 */ }
            if (dur <= 0.05) dur = 1.5;
            // 提前 WatcherTransOverlapSec 起第四段：余音还没散就把新段的头垫进去
            double lead = Math.Max(0.0, dur - WatcherTransOverlapSec);
            _wTransEndsUsec = (long)Godot.Time.GetTicksUsec() + (long)(lead * 1_000_000.0);
            _wIdx = -1;
            Logger.Log($"[CharBoss] BGM(观者)：进神格 ⇒ 播衔接 {dur:F2}s，之后第四段从头开始");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 衔接失败: " + e.Message);
        }
    }

    /// <summary>每帧调用一次（挂着 BossFrameTick 里，不靠自己的 Godot 回调）。</summary>
    internal static void WatcherLayersTick(System.Collections.Generic.IReadOnlyList<Monsters.CharBossMonster>? bosses)
    {
        // v0.2.1218：原来那三行一次性「BGM(观者)诊断」已经完成使命（确认过每帧入口会被调到），
        // 按交付口径删掉，不再往玩家日志里写这些中间态。
        if (!_wActive) return;
        try
        {
            // 战斗结束 / 换了房间 / 换了遭遇 ⇒ 本系统退场，交还原版
            if (!CombatInProgress()
                || !string.Equals(_playingEncounter, WatcherEncounter, StringComparison.Ordinal))
            {
                WatcherLayersStop("战斗结束或遭遇变化");
                return;
            }

            // 找到她：本场只有一只神格观，取第一个有影子玩家的
            MegaCrit.Sts2.Core.Entities.Players.Player? shadow = null;
            if (bosses != null)
            {
                foreach (var b in bosses)
                {
                    if (b == null) continue;
                    var s = b.Shadow;
                    if (s != null) { shadow = s; break; }
                }
            }
            if (shadow == null) return;

            bool inDiv = WatcherCards.InDivinity(shadow);
            int mantra = WatcherCards.MantraOf(shadow);
            long now = (long)Godot.Time.GetTicksUsec();
            TickFade(now);

            // 衔接还在放 ⇒ 等它放完（提前 0.25 s），再让第四段从头起、第三段淡出
            if (_wTransEndsUsec > 0)
            {
                if (now < _wTransEndsUsec) return;
                _wTransEndsUsec = 0;
                StartSegmentWithFade(3, 0.0, now);
                LOG_BAND(3);
                return;
            }

            // 退出衔接还在放 ⇒ 等它放完，再让目标段从头起（衔接的落点是它的第一个音）
            if (_wExitEndsUsec > 0)
            {
                if (now < _wExitEndsUsec) return;
                _wExitEndsUsec = 0;
                int bandOut = _wPendingBand >= 0 ? _wPendingBand : WatcherBandOf(mantra);
                _wPendingBand = -1;
                StartSegmentWithFade(bandOut, 0.0, now);
                LOG_BAND(bandOut);
                return;
            }

            if (inDiv)
            {
                _wDivLeftUsec = 0;                 // 在神格里：退出计时清零
                if (!_wInDivinity)
                {
                    _wInDivinity = true;
                    WatcherPlayTransition();
                }
                return;                            // 神格期间不因真言变化而切
            }

            // 不在神格
            if (_wInDivinity)
            {
                // 退出防抖：她「先退姿态再重新进神格」会在同一瞬间先 false 再 true，
                // 那种情况用户要求**不换音乐**；只有真正持续退出 0.3 s 才认。
                if (_wDivLeftUsec == 0) { _wDivLeftUsec = now; return; }
                if (now - _wDivLeftUsec < WatcherDivExitDebounceUsec) return;
                _wInDivinity = false;
                _wDivLeftUsec = 0;
                _wLastDivEnterUsec = 0;      // 真退出了，冷却作废
                // ★ 真退出神格：放一段下行衔接（落 E5）再接回第 1/2/3 段，
                //   目标段按**当前真言**选，且从头起 —— 见 WatcherExitRes 的注释。
                _wPendingBand = WatcherBandOf(mantra);
                WatcherPlayExitTransition(now);
                return;
            }

            int band = WatcherBandOf(mantra);
            if (band == _wIdx) { _wLastBand = band; return; }

            // 前三段之间：直接切，但**切到同一播放位置**，保证主旋律接得上
            double pos = (_wIdx >= 0 && _wIdx <= 2) ? WatcherPosition() : 0.0;
            PlayWatcherSegment(band, pos);
            LOG_BAND(band);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 每帧检查失败: " + e.Message);
        }
    }

    private static void LOG_BAND(int band)
    {
        if (band == _wLastBand) return;
        _wLastBand = band;
        string name = band == 0 ? "《登神》第 1 段（真言 0~3）"
                    : band == 1 ? "《登神》第 2 段（真言 4~6）"
                    : band == 2 ? "《登神》第 3 段（真言 7~9）"
                                : "《登神》第 4 段（神格）";
        Logger.Log($"[CharBoss] BGM(观者)：切到{name}");
    }

    /// <summary>退出神格：第四段继续垫在下面，下行衔接盖上去，落 E5 后接目标段（从头起）。</summary>
    private static void WatcherPlayExitTransition(long now)
    {
        try
        {
            if (_wExit == null) { StartSegmentWithFade(_wPendingBand, 0.0, now); return; }
            // ★ v0.2.1219：和进神格一样 —— 退神格时第四段**先快速淡出**，衔接单独响，
            //   衔接落点到了再接第 1/2/3 段（从头起），三段一条直线，不叠在一起响。
            DetachCurrentForTransition(now, WatcherQuickFadeSec);
            if (_wTransPlayer == null || !GodotObject.IsInstanceValid(_wTransPlayer))
            {
                _wTransPlayer = new AudioStreamPlayer { VolumeDb = -6f };
                _wController?.AddChild(_wTransPlayer);
            }
            try { _wTransPlayer.Stop(); } catch { }
            _wTransPlayer.Stream = _wExit;
            _wTransPlayer.Play();
            double dur = 1.2;
            try { dur = _wExit.GetLength(); } catch { /* 用默认 */ }
            if (dur <= 0.05) dur = 1.2;
            double lead = Math.Max(0.0, dur - WatcherTransOverlapSec);
            _wExitEndsUsec = now + (long)(lead * 1_000_000.0);
            Logger.Log($"[CharBoss] BGM(观者)：退出神格 ⇒ 播下行衔接 {dur:F2}s，"
                       + $"之后接着第 {_wPendingBand + 1} 段（从头起）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 退出衔接失败: " + e.Message);
        }
    }

    /// <summary>
    /// 衔接专用：把当前正在播的那一段摘到 `_wFading` 上做**快淡出**，`_wPlayer` 让位
    /// （衔接之后的新段会重新建一个）。用户口径：衔接期间原来的音乐不该还在响。
    /// </summary>
    private static void DetachCurrentForTransition(long now, double fadeSec)
    {
        try
        {
            if (_wPlayer == null || !GodotObject.IsInstanceValid(_wPlayer) || !_wPlayer.Playing)
            {
                _wPlayer = null;
                return;
            }
            if (_wFading != null && GodotObject.IsInstanceValid(_wFading))
            {
                try { _wFading.Stop(); _wFading.QueueFree(); } catch { }
            }
            _wFading = _wPlayer;
            _wFadeStartUsec = now;
            _wFadeLenSec = fadeSec;
            _wPlayer = null;
        }
        catch { _wPlayer = null; }
    }

    /// <summary>
    /// 换段并让上一段淡出（只用在 S3→S4 这一处）。前三段之间仍是同位硬切 —— 那是对齐的
    /// 时间轴，硬切反而让「只多了声部」这件事更明显；只有进神格换了时间位置，才需要淡。
    /// </summary>
    private static void StartSegmentWithFade(int idx, double pos, long now)
    {
        try
        {
            if (_wPlayer != null && GodotObject.IsInstanceValid(_wPlayer) && _wPlayer.Playing)
            {
                // 旧的先摘到 _wFading 上继续响，由 TickFade 逐帧压下去
                if (_wFading != null && GodotObject.IsInstanceValid(_wFading))
                {
                    try { _wFading.Stop(); _wFading.QueueFree(); } catch { }
                }
                _wFading = _wPlayer;
                _wFadeStartUsec = now;
                _wFadeLenSec = WatcherFadeSec;
                _wPlayer = null;              // 让 PlayWatcherSegment 新建一个给新段
            }
            PlayWatcherSegment(idx, pos);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] BGM(观者) 淡入淡出失败: " + e.Message);
        }
    }

    /// <summary>逐帧把 _wFading 压到 -80 dB 然后回收（每帧都会调）。</summary>
    private static void TickFade(long now)
    {
        if (_wFading == null) return;
        try
        {
            if (!GodotObject.IsInstanceValid(_wFading)) { _wFading = null; return; }
            double t = (now - _wFadeStartUsec) / 1_000_000.0 / Math.Max(0.01, _wFadeLenSec);
            if (t >= 1.0)
            {
                try { _wFading.Stop(); _wFading.QueueFree(); } catch { }
                _wFading = null;
                return;
            }
            _wFading.VolumeDb = -6f - (float)(74.0 * t);
        }
        catch { _wFading = null; }
    }

    /// <summary>
    /// 把**我们自己那两条自制曲流**停掉（★ v0.2.1300）：
    ///   · 华丽猎《谢幕》= <see cref="SlyBgm"/>（它自己的 `AudioStreamPlayer`）
    ///   · 神格观《登神》= 本文件里的 `_wPlayer` / `_wTransPlayer` / `_wFading`
    ///
    /// 为什么必须单独有这么一处：这两条**不走 FMOD** ⇒ 原版 `NRunMusicController.StopCustomMusic()`
    /// 停不掉它们；而它们原本只在自己那条「每帧 tick」里退场，那条 tick 挂在 `BossFrameTick` 的
    /// `if (boss == null) return;` **之后** ⇒ Boss 一死、面板一释放就再也不跑 ⇒ 曲子一直循环。
    /// 调用点：<see cref="Restore"/>（还原原版音乐那一步）＋ `BossHandUi.EndFight`（战斗结束兜底）。
    /// 两者都是幂等的（各自开头有 `if (!_active) return;`），重复调没事。
    /// </summary>
    internal static void StopCustomLayers(string reason)
    {
        // ⚠⚠ v0.2.1605（用户 2026-12-24：「我一点胜利音乐都没听到」）：
        //   **这里绝对不能停「自制胜利段」那个播放器** —— `BossHandUi.EndFight`（战斗结束钩子）
        //   会调 `StopCustomLayers("战斗结束")`，而它紧跟在 Boss 倒下之后 ⇒ 刚起播的胜利段
        //   在同一帧就被掐掉，日志照写「已放自制胜利段」而玩家一个字都听不到。
        //   自制胜利段只由 `Restore`（离开战斗房 / 20 秒兜底）与下一次起播前停。
        try { SlyBgm.Stop(reason + "（停《谢幕》）"); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM：停《谢幕》失败（忽略）: " + e.Message); }
        try { WatcherLayersStop(reason + "（停《登神》）"); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM：停《登神》失败（忽略）: " + e.Message); }
        try { EradicateBgm.Stop(reason + "（停《肃清》）"); }
        catch (Exception e) { Logger.Log("[CharBoss] BGM：停《肃清》失败（忽略）: " + e.Message); }
    }

    /// <summary>本系统退场：停播放器、清状态（不影响原版音乐控制器）。</summary>
    internal static void WatcherLayersStop(string reason)
    {
        if (!_wActive) return;
        _wActive = false;
        try { if (_wPlayer != null && GodotObject.IsInstanceValid(_wPlayer)) { _wPlayer.Stop(); _wPlayer.QueueFree(); } } catch { }
        try { if (_wTransPlayer != null && GodotObject.IsInstanceValid(_wTransPlayer)) { _wTransPlayer.Stop(); _wTransPlayer.QueueFree(); } } catch { }
        try { if (_wFading != null && GodotObject.IsInstanceValid(_wFading)) { _wFading.Stop(); _wFading.QueueFree(); } } catch { }
        _wFading = null;
        _wPlayer = null;
        _wTransPlayer = null;
        _wSegs = null;
        _wTrans = null;
        _wExit = null;
        _wExitEndsUsec = 0;
        _wPendingBand = -1;
        _wLastDivEnterUsec = 0;
        _wController = null;
        _wIdx = -1;
        _wInDivinity = false;
        _wDivLeftUsec = 0;
        _wTransEndsUsec = 0;
        _wLastBand = -99;
        Logger.Log($"[CharBoss] BGM(观者)：四段音乐退场（{reason}）");
    }
}

