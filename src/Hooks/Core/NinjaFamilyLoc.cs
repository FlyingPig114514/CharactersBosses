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
        ["NINJA_BLADE_BOSS_ENCOUNTER.title"] = "蕾忍",
        ["NINJA_HAND_BOSS_ENCOUNTER.title"] = "蕾忍",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.title"] = "蕾忍",
        ["NINJA_MU_BOSS_ENCOUNTER.title"] = "蕾忍",
        ["NINJA_BLADE_BOSS_ENCOUNTER.description"] = "蕾忍把刀架在你脖子上，问你要不要先还手。",
        ["NINJA_HAND_BOSS_ENCOUNTER.description"] = "蕾忍伸手，说这些都是他的。",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.description"] = "蕾忍看见了。",
        ["NINJA_MU_BOSS_ENCOUNTER.description"] = "蕾忍手里捏着一封信，信封上写着你的名字。",
        ["NINJA_BLADE_BOSS_ENCOUNTER.loss"] = "{character}被[gold]{encounter}[/gold]握了握手，然后就没有然后了。",
        ["NINJA_HAND_BOSS_ENCOUNTER.loss"] = "{character}的手被[gold]{encounter}[/gold]收走了，牌也是。",
        ["NINJA_JIAHAO_BOSS_ENCOUNTER.loss"] = "[gold]{encounter}[/gold]看着{character}倒下，说：I SEE YOU。",
        ["NINJA_MU_BOSS_ENCOUNTER.loss"] = "哈姆 哈姆 哈姆的哈贝贝哈姆 哈姆的哈贝贝",
    };

    private static readonly Dictionary<string, string> DominionEntries = new(StringComparer.Ordinal)
    {
        ["DREAD.LEX_NINJA.description"] = "支配：玩家一回合内累计打出 3 张攻击牌时，所有敌人获得 1 点力量。",
        ["DREAD.LEX_NINJA_DOMINION.description"] = "支配：玩家一回合内累计打出 3 张攻击牌时，所有敌人获得 1 点力量。",
        ["DREAD.HAND_NINJA.description"] = "支配：玩家的回合开始时，将一张「蚊子手」加入其手牌。",
        ["DREAD.HAND_NINJA_DOMINION.description"] = "支配：玩家的回合开始时，将一张「蚊子手」加入其手牌。",
        ["DREAD.MU_NINJA.description"] = "支配：玩家的第一、第二回合开始时，将一张「哈姆杀所有」加入其手牌。",
        ["DREAD.MU_NINJA_DOMINION.description"] = "支配：玩家的第一、第二回合开始时，将一张「哈姆杀所有」加入其手牌。",
        ["DREAD.JIAHAO_NINJA.description"] = "支配：玩家的回合结束时，获得 2 层脆弱。",
        ["DREAD.JIAHAO_NINJA_DOMINION.description"] = "支配：玩家的回合结束时，获得 2 层脆弱。",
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
