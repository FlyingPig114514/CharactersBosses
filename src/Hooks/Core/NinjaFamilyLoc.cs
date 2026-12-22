using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Localization;

namespace CharacterBosses.Core;

/// <summary>
/// **4 只蕾忍（刀忍 / 手忍 / 嘉豪 / 姆忍）的「遭遇文案 + 恐惧支配文案」**（v0.2.1392）。
///
/// 为什么单独一个类：native port 阶段只搬了 `monsters` / `powers` 两张表
/// （`LexNinjaLoc` / `LexHandLoc` / `LexJiahaoLoc` / `LexMuLoc`），作者附属
/// `CharBossesNinja.LocInject` 里还有两张表**漏搬了**：
/// <list type="bullet">
///   <item><b>encounters 表</b> —— 4 只的遭遇标题 / 描述 / 败北台词（`NINJA_BLADE_BOSS_ENCOUNTER.loss` 等）。
///         漏搬的后果：游戏里这 4 只的遭遇标题与败北提示显示成**裸 key**；</item>
///   <item><b>ascension 表</b> —— 4 个恐惧支配的描述（`DREAD.LEX_NINJA.description` 等）。</item>
/// </list>
/// 文案逐字照作者 `CharBossesNinja.LocInject` 的静态字典（见 `.tmp/ninja-src/_types/CharBossesNinja/LocInject.cs`），
/// 厨忍那套在 `ChefLoc` 里（作者 `CharBossesChef` 的等价物）。
/// 幂等；由 `LocTableOverrideApplyPatch` 在每次「本地化表建好」之后调。
/// </summary>
internal static class LexNinjaEncounters
{
    private static readonly Dictionary<string, string> EncounterEntries = new(StringComparer.Ordinal)
    {
        // ★★ v0.2.1494（用户 2026-12-20：「**让蕾忍 boss 与其它 boss 对齐**」）：
        //   遭遇标题改成和其它 49 套**同一格式** `角色 · 设计名（第N幕）`
        //   （对照 zhs/encounters.json：`"SILENT_SHIV_BOSS_ENCOUNTER.title": "静默猎手 · 刀猎（第三幕）"`）。
        //   作者原来这 4 只的标题只有一个「蕾忍」—— v0.2.1180 起其它 boss 全改成了长标题，
        //   于是本幕 Boss 预告 / BossPool 的设置列表里，只剩这几只还只有角色名、彼此分不清。
        //   ⚠ 败北台词里的 `{encounter}` 是**遭遇标题**，标题一长那几句就会变成「蕾忍 · 嘉豪忍（第三幕）看着…」；
        //     其它 boss 的败北台词本来就是**直接写角色名**（例：`{character} 被[gold]静默猎手[/gold]的刀雨淹没了。`）
        //     ⇒ 这里同样把 `{encounter}` 换成「蕾忍」，让死亡提示读起来和以前一模一样。
        ["NINJA_BLADE_BOSS_ENCOUNTER.title"] = "蕾忍 · 刀忍（第一幕）",
        ["NINJA_HAND_BOSS_ENCOUNTER.title"] = "蕾忍 · 手忍（第二幕）",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.title"] = "蕾忍 · 嘉豪忍（第三幕）",
        ["NINJA_MU_BOSS_ENCOUNTER.title"] = "蕾忍 · 姆忍（第二幕）",
        ["NINJA_BLADE_BOSS_ENCOUNTER.description"] = "蕾忍把刀架在你脖子上，问你要不要先还手。",
        ["NINJA_HAND_BOSS_ENCOUNTER.description"] = "蕾忍伸手，说这些都是他的。",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.description"] = "蕾忍看见了。",
        ["NINJA_MU_BOSS_ENCOUNTER.description"] = "蕾忍手里捏着一封信，信封上写着你的名字。",
        ["NINJA_BLADE_BOSS_ENCOUNTER.loss"] = "{character}被[gold]蕾忍[/gold]握了握手，然后就没有然后了。",
        ["NINJA_HAND_BOSS_ENCOUNTER.loss"] = "{character}的手被[gold]蕾忍[/gold]收走了，牌也是。",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.loss"] = "[gold]蕾忍[/gold]看着{character}倒下，说：I SEE YOU。",
        ["NINJA_MU_BOSS_ENCOUNTER.loss"] = "哈姆 哈姆 哈姆的哈贝贝哈姆 哈姆的哈贝贝",
    };

    /// <summary>
    /// 蕾忍的支配文案。★ v0.2.1555（用户 2026-12-22）：**按幕分层**，而且**只显示当前那一层**
    /// （用户：「只显示当层的支配，不要把三层的都堆在一起显示」）——
    /// 由 `NinjaDreadLayers.LayerDescription` 按 `DreadActScaling.ActNumber()` 挑
    /// `DREAD.NINJA_DOMINION.description_L1 / L2 / L3`。
    ///
    /// 另外四个旧模型 id 的 `DREAD.<ID>.description` 保留成**第 1 层**那句（老存档 / 兜底用），
    /// 因为四个模型的 `Description` 都已经改成按层取上面那三个键。
    /// </summary>
    private const string NinjaDominionL1 =
        "支配：你每打出 2 张攻击牌，就将 1 张「岚刀」加入你的弃牌堆（岚刀不会触发此效果）。";

    private const string NinjaDominionL2 =
        "支配：战斗开始时，将 1 张「蚊子手」和 1 张「哈姆杀所有」加入你的抽牌堆。";

    private const string NinjaDominionL3 =
        "支配：在你的回合结束时，获得 1 层脆弱。";

    private static readonly Dictionary<string, string> DominionEntries = new(StringComparer.Ordinal)
    {
        // ★ 按层取（四个模型通用，见 NinjaDreadLayers.LayerDescription）
        ["DREAD.NINJA_DOMINION.description_L1"] = NinjaDominionL1,
        ["DREAD.NINJA_DOMINION.description_L2"] = NinjaDominionL2,
        ["DREAD.NINJA_DOMINION.description_L3"] = NinjaDominionL3,

        // 兜底（老存档 / 游戏自己按 id 拼键时）
        ["DREAD.LEX_NINJA.description"] = NinjaDominionL1,
        ["DREAD.LEX_NINJA_DOMINION.description"] = NinjaDominionL1,
        ["DREAD.HAND_NINJA.description"] = NinjaDominionL1,
        ["DREAD.HAND_NINJA_DOMINION.description"] = NinjaDominionL1,
        ["DREAD.MU_NINJA.description"] = NinjaDominionL1,
        ["DREAD.MU_NINJA_DOMINION.description"] = NinjaDominionL1,
        ["DREAD.JIAHAO_NINJA.description"] = NinjaDominionL1,
        ["DREAD.JIAHAO_NINJA_DOMINION.description"] = NinjaDominionL1,
    };

    private static bool _applied;

    internal static void Apply(LocManager? mgr)
    {
        if (mgr == null) return;
        if (!NinjaTypes.Available) return;    // 没装蕾忍 ⇒ 这 4 只不存在，不用塞文案
        try
        {
            mgr.GetTable("encounters").MergeWith(EncounterEntries);
            try { mgr.GetTable("ascension").MergeWith(DominionEntries); }
            catch (Exception e) { Logger.Log("[CharBoss] 蕾忍：支配文案注入失败（忽略）: " + e.Message); }
            if (!_applied)
            {
                _applied = true;
                Logger.Log("[CharBoss] 蕾忍 4 只：遭遇文案 + 支配文案已注入（encounters/ascension）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 蕾忍：遭遇文案注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
