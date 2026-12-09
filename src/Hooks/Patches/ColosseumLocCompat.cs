using System;
using System.Collections.Generic;

namespace CharacterBosses.Patches;

/// <summary>
/// **「斗兽场（`mvm`）本地化 114 补丁」** —— 和 `ColosseumAccessToolsCompat` / `ColosseumConsoleCommands`
/// 同一类东西：不改对方文件，只在我们这边把它挡掉的内容补回来。
///
/// ==================== 实证（2026-12-07） ====================
/// `mvm.pck` 里带着**它自己那个版本（0.111）的整张本地化表**：
/// <code>
/// localization/eng/cards.json   localization/eng/powers.json
/// localization/zhs/cards.json   localization/zhs/powers.json
/// </code>
/// 而它这份 `zhs/cards.json` 里**不含** 0.114 才加的条目（实测：不含 `MYTHIC_FORM`、也不含 `THE_EMPEROR`）。
/// 它整表盖住原版的 `cards` 表 ⇒ 0.114 新增条目查不到 ⇒ 卡面直接显示原始键
/// （`cards.MYTHIC_FORM.description` / `cards.THE_EMPEROR.description`）。
/// 用户实证：**卸掉斗兽场后这些牌立刻正常**。
///
/// ==================== 我们的做法 ====================
/// 把「0.114 有、mvm 快照缺」的条目补进我们自己的
/// `content/localization/zhs/cards.json`（本地化表**按键合并**，我们的文件加载在后面，
/// 所以补得进去；已由「神话形态标题能显示」实证）。
///
/// 官方原文在 0.114 里存在但被 mvm 盖掉、读不到 ⇒ 文案按**反编译出的真实行为**重建：
/// <list type="bullet">
///   <item>`TheEmperor.OnPlay → PlayerCmd.GainEnergy(DynamicVars.Energy.IntValue)`，
///     `CanonicalVars = EnergyVar(3)` ⇒ 「获得{Energy}点能量。」</item>
///   <item>`MythicForm.OnPlay → PowerCmd.Apply&lt;MythicFormPower&gt;(…, 1m, …)`，
///     `base(3, CardType.Power, Rarity.Rare, TargetType.Self)` ⇒ 「获得 1 层神话形态。」</item>
/// </list>
///
/// ⚠ 上游修好之后（斗兽场更新它那份快照）本补丁**不需要删**：同键同义，只是兜底。
/// ⚠ 本文件只做**登记 + 一行日志**，真正的数据在 json 里；这样日志里能一眼看出哪些键是「我们补的」。
/// </summary>
internal static class ColosseumLocCompat
{
    /// <summary>
    /// 「0.114 有、mvm 的快照缺」⇒ 我们补的键（只登记用；内容在 `content/localization/zhs/cards.json`）。
    /// 加新条目时**这里也要加一行**，否则日志会漏报。
    /// </summary>
    private static readonly string[] Patched = new[]
    {
        "MYTHIC_FORM.title", "MYTHIC_FORM.description",
        "THE_EMPEROR.title", "THE_EMPEROR.description",
        "THE_FOOL.title", "THE_MAGICIAN.title", "THE_HIGH_PRIESTESS.title", "THE_EMPRESS.title",
        "THE_HIEROPHANT.title", "THE_LOVERS.title", "THE_CHARIOT.title", "THE_HERMIT.title",
        "WHEEL_OF_FORTUNE.title", "JUSTICE.title", "THE_HANGED_MAN.title", "DEATH.title",
        "TEMPERANCE.title", "THE_DEVIL.title", "THE_TOWER.title", "THE_STAR.title",
        "THE_MOON.title", "THE_SUN.title", "JUDGEMENT.title", "THE_WORLD.title",
    };

    private static bool _logged;

    /// <summary>启动/首次判定为竞技场时打一行（幂等）。</summary>
    internal static void LogOnce()
    {
        if (_logged) return;
        _logged = true;
        try
        {
            bool installed = Core.ColosseumCompat.Installed;
            Logger.Log($"[CharBoss] 斗兽场本地化补丁：{(installed ? "斗兽场已装" : "未装斗兽场（补丁闲置，不影响任何东西）")}" +
                       $" —— 已补 {Patched.Length} 个「0.114 有、mvm 的 zhs 快照缺」的 cards 键：" +
                       string.Join("、", Patched) +
                       "。文案按反编译出的真实行为重建（mvm 整表盖掉了原版 cards 表 ⇒ 官方原文读不到）");
        }
        catch { /* 纯诊断 */ }
    }
}
