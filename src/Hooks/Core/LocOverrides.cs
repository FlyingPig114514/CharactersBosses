using System;
using System.Collections.Generic;
using System.Text;
using MegaCrit.Sts2.Core.Localization;

namespace CharacterBosses.Core;

/// <summary>
/// **塔罗牌卡面文案的运行时表覆盖**（`docs/plans/colosseum-tarot-loc.md`）。
///
/// ==================== 为什么必须运行时覆盖 ====================
/// 斗兽场（`mvm`）的 pck 里带了一份**整张** `localization/zhs/cards.json`（它自己那个时间点的快照），
/// 同名文件在 Godot 的虚拟文件系统里会顶掉原版那一份 ⇒ 0.114 才加进来的塔罗牌条目查不到，
/// 卡面就显示原始键（`cards.MYTHIC_FORM.description`）。
///
/// 我们自己 `content/localization/zhs/cards.json` 也会被合进去，但**合并顺序是斗兽场在后**
/// （`LocManager.LoadTablesFromPath`：原版文件 → override 目录 → foreach 模组表 `MergeWith`，
///  而 `LocTable.MergeWith` 是 `_translations[key] = value`，后合并者赢）
/// ⇒ 斗兽场快照里**有**的键我们写多少遍都被盖掉，只有它**没有**的键才生效。
///
/// 所以这里在 `LocManager` 建完表的**最后一步之后**（`SetLanguageInternal` 的 Postfix）再合并一次，
/// 我们的值永远压在最上面。
///
/// ==================== 升级版文案：没有「+ 键」 ====================
/// 反编译 `CardModel`：`Description => new LocString("cards", Id.Entry + ".description")`（恒定一个键），
/// `Title` 只是在升级后**拼一个加号**。描述里升级前后的差异**全部**靠 DynamicVar
/// （`GetDescriptionForPile` 会 `DynamicVars.AddTo(...)` + 加 `IfUpgradedVar`）⇒
/// 文案里写 `{Cards:diff()}` / `{Damage:diff()}` / `{Energy:energyIcons()}` 这类占位符，升级后数字自动变大；
/// 需要整句不一样时用原版自带的 `{IfUpgraded:show(升级时这段话)}`（格式化器见
/// `Localization.Formatters.ShowIfUpgradedFormatter`）。
///
/// ⚠ 关键字（消耗/保留/虚无…）由卡面自己按 `CanonicalKeywords` 追加，**绝对不能写进描述**：
///   神话形态的「虚无」是 `CardKeyword.Ethereal`，升级时 `OnUpgrade → RemoveKeyword(Ethereal)`，
///   之前写进描述才会出现「神话形态+ 还带着虚无」。
///
/// ⚠ 本表只有中文 ⇒ **只在 `Language == "zhs"` 时应用**，其它语言打一行日志跳过。
/// </summary>
internal static class LocOverrides
{
    private const string LocTableName = "cards";
    private const string ChineseLanguage = "zhs";

    /// <summary>
    /// 24 张塔罗牌（22 张大阿卡纳 + 神话形态 + 灵魂）的文案。
    /// 值里的 `{}` 全部是 `MegaCrit.Sts2.Core.Models.Cards.*` 的 CanonicalVars（见计划文件 §4 的表）。
    /// 数值出处都写在 `docs/plans/colosseum-tarot-loc.md`，改文案前先看那张表。
    /// </summary>
    private static readonly Dictionary<string, string> Cards = new(StringComparer.Ordinal)
    {
        // ---- 神话形态 / 灵魂：0.114 新增、斗兽场快照里没有 ----
        ["MYTHIC_FORM.title"] = "神话形态",
        ["MYTHIC_FORM.description"] = "在你的回合开始时，将一张随机塔罗牌加入你的手牌。",
        ["SOUL.title"] = "灵魂",
        ["SOUL.description"] = "抽{Cards:diff()}张牌。",

        // ---- 22 张大阿卡纳 ----
        ["THE_FOOL.title"] = "愚者",
        ["THE_FOOL.description"] = "打出你手牌中的随机{Cards:diff()}张牌。",
        ["THE_MAGICIAN.title"] = "魔术师",
        ["THE_MAGICIAN.description"] = "获得{Repeat:diff()}个充能球位。生成{Repeat:diff()}个随机充能球。",
        ["THE_HIGH_PRIESTESS.title"] = "女祭司",
        ["THE_HIGH_PRIESTESS.description"] = "抽{Cards:diff()}张牌。",
        ["THE_EMPRESS.title"] = "皇后",
        ["THE_EMPRESS.description"] = "给予{Power:diff()}层[gold]虚弱[/gold]。给予{Power:diff()}层[gold]易伤[/gold]。",
        ["THE_EMPEROR.title"] = "皇帝",
        ["THE_EMPEROR.description"] = "获得{Energy:energyIcons()}。",
        ["THE_HIEROPHANT.title"] = "教皇",
        ["THE_HIEROPHANT.description"] = "将{Cards:diff()}张随机无色牌加入你的手牌。",
        ["THE_LOVERS.title"] = "恋人",
        ["THE_LOVERS.description"] = "用其他角色的牌填满你的手牌。",
        ["THE_CHARIOT.title"] = "战车",
        ["THE_CHARIOT.description"] = "对所有敌人造成{Damage:diff()}点伤害。",
        ["STRENGTH.title"] = "力量",
        ["STRENGTH.description"] = "获得{StrengthPower:diff()}点[gold]力量[/gold]。",
        ["THE_HERMIT.title"] = "隐者",
        ["THE_HERMIT.description"] = "丢弃一张牌。抽{Cards:diff()}张牌。被如此丢弃的诅咒牌会被消耗。",
        ["WHEEL_OF_FORTUNE.title"] = "命运之轮",
        ["WHEEL_OF_FORTUNE.description"] = "丢弃你的手牌。抽{Cards:diff()}张牌。",
        ["JUSTICE.title"] = "正义",
        ["JUSTICE.description"] = "造成{Damage:diff()}点伤害。",
        ["THE_HANGED_MAN.title"] = "倒吊人",
        ["THE_HANGED_MAN.description"] = "失去{HpLoss:diff()}点生命。在本回合结束后，额外进行一个回合。",
        ["DEATH.title"] = "死神",
        ["DEATH.description"] = "给予{DoomPower:diff()}层[gold]灾厄[/gold]。",
        ["TEMPERANCE.title"] = "节制",
        ["TEMPERANCE.description"] = "获得{Block:diff()}点[gold]格挡[/gold]。",
        ["THE_DEVIL.title"] = "恶魔",
        ["THE_DEVIL.description"] = "消耗你的手牌。每如此消耗一张牌，升级并打出你抽牌堆顶的一张牌。",
        ["THE_TOWER.title"] = "高塔",
        ["THE_TOWER.description"] = "造成{ExtraDamage:diff()}×当前楼层数的伤害。",
        ["THE_STAR.title"] = "星星",
        ["THE_STAR.description"] = "在下个回合获得{Energy:energyIcons()}并抽{Cards:diff()}张牌。",
        ["THE_MOON.title"] = "月亮",
        ["THE_MOON.description"] = "用小刀填满你的手牌。",
        ["THE_SUN.title"] = "太阳",
        ["THE_SUN.description"] = "抽{Cards:diff()}张牌。获得{Energy:energyIcons()}。在你的抽牌堆里加入2张煤灰。",
        ["JUDGEMENT.title"] = "审判",
        ["JUDGEMENT.description"] = "如果目标敌人的生命值小于等于{Threshold:diff()}点，则将其生命值变为0。",
        ["THE_WORLD.title"] = "世界",
        ["THE_WORLD.description"] = "将你弃牌堆中的随机{Cards:diff()}张牌放入你的手牌。",
    };

    private static bool _done;
    private static bool _busy;
    private static bool _skipLogged;

    /// <summary>
    /// 热路径（`LocManager.SmartFormat` 前缀）用的入口：**没做过就做一次**，做过就直接返回。
    /// 为什么要这条：`LocManager.Initialize()` 可能在我们的 `PatchAll` **之前**就跑完了
    /// （那时 `SetLanguageInternal` 的 Postfix 还没挂上），光靠那条钩子会漏掉整个启动期。
    /// </summary>
    internal static void EnsureApplied()
    {
        if (_done) return;
        LocManager? mgr = null;
        try { mgr = LocManager.Instance; } catch { /* 早期还没建好 */ }
        if (mgr == null) return;
        Apply(mgr);
    }

    /// <summary>
    /// 把 <see cref="Cards"/> 合并进 `cards` 表（幂等；`SetLanguageInternal` 的 Postfix 每次语言变化都会调）。
    /// 只碰本表登记过的键。
    /// </summary>
    internal static void Apply(LocManager? mgr)
    {
        if (mgr == null || _busy) return;
        _busy = true;
        try
        {
            string lang = "";
            try { lang = mgr.Language ?? ""; } catch { /* 忽略 */ }
            if (!string.Equals(lang, ChineseLanguage, StringComparison.OrdinalIgnoreCase))
            {
                // 本表只有中文文案 ⇒ 别的语言不应用（否则英文/日文客户端会看到中文）。
                if (!_skipLogged)
                {
                    _skipLogged = true;
                    Logger.Log($"[CharBoss] 本地化覆盖：当前语言={lang}，塔罗牌中文文案表跳过（本表只有 zhs 文案）");
                }
                _done = true;
                return;
            }

            LocTable table;
            try { table = mgr.GetTable(LocTableName); }
            catch (Exception e)
            {
                Logger.Log($"[CharBoss] 本地化覆盖：拿不到 {LocTableName} 表（{e.GetType().Name}: {e.Message}）⇒ 本次跳过");
                return;
            }

            // 覆盖前的差异（用来实证「斗兽场快照里到底有没有这个键」——上一版就是在这里判断错过）
            var missing = new List<string>();
            var rewritten = new List<string>();
            foreach (var kv in Cards)
            {
                try
                {
                    if (!table.HasEntry(kv.Key)) { missing.Add(kv.Key); continue; }
                    string old = table.GetRawText(kv.Key) ?? "";
                    if (!string.Equals(old, kv.Value, StringComparison.Ordinal))
                        rewritten.Add(kv.Key + " ⇒ 原为「" + Excerpt(old) + "」");
                }
                catch { /* 单键异常不影响整体 */ }
            }

            try { table.MergeWith(Cards); }
            catch (Exception e)
            {
                Logger.Log($"[CharBoss] 本地化覆盖：合并失败（{e.GetType().Name}: {e.Message}）⇒ 塔罗牌文案仍是旧表");
                return;
            }

            _done = true;
            Logger.Log($"[CharBoss] 本地化覆盖：{LocTableName} 表已合并 {Cards.Count} 键（语言={lang}）——" +
                       $"表里原本缺 {missing.Count} 键、被我们改写 {rewritten.Count} 键");
            if (missing.Count > 0)
                Logger.Log("[CharBoss] 本地化覆盖：原本缺失的键 = " + string.Join("、", missing));
            foreach (var line in rewritten) Logger.Log("[CharBoss] 本地化覆盖：" + line);
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 本地化覆盖异常（忽略，不影响游戏）：{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>日志用：原文截一小段（换行去掉），避免一行日志刷屏。</summary>
    private static string Excerpt(string s)
    {
        if (string.IsNullOrEmpty(s)) return "（空）";
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (sb.Length >= 40) { sb.Append('…'); break; }
            sb.Append(c == '\n' ? '⏎' : c);
        }
        return sb.ToString();
    }

    // ── 自检（只在**战斗里**跑一次）────────────────────────────────────────────
    //
    // 为什么放在战斗里：卡面文案里的 `{Damage:diff()}` / `{Energy:energyIcons()}` /
    // `{IfUpgraded:show(...)}` 只有在「真的有一张卡 + 有 DynamicVars + 有战斗」时才格式化得出来，
    // 主菜单阶段调 `GetDescriptionForPile` 会因为没有 RunState/战斗而报一堆假错。
    //
    // 这一步是整件事的**验收点**：它用原版自己的格式化链把 24 张牌的描述各算一遍
    // （普通版 + 升级预览版），结果直接进 mod_log。日志里看到中文就说明文案与占位符都对；
    // 看到原始键（`cards.XXX.description`）或带花括号的原文，就说明那一条格式化失败了
    // （此时 LocManager 自己也会打 `Localization formatting error!`，两种信号一起看）。

    private static bool _selfTested;

    internal static void SelfTestOnce(Func<bool> inCombat)
    {
        if (_selfTested) return;
        try { if (!inCombat()) return; } catch { return; }
        _selfTested = true;
#if STS2_113
        int ok = 0, raw = 0, missing = 0;
        foreach (var key in Cards.Keys)
        {
            // 每张卡有 title / description 两个键，只拿 description 那一半做自检
            if (!key.EndsWith(".description", StringComparison.Ordinal)) continue;
            string entry = key.Substring(0, key.Length - ".description".Length);
            try
            {
                // 按 id 在「全部卡牌」里找那张（模型 id 就是类名 Slugify，见 BossDefValidator 的注释）
                MegaCrit.Sts2.Core.Models.CardModel? card = null;
                try
                {
                    foreach (var each in MegaCrit.Sts2.Core.Models.ModelDb.AllCards)
                    {
                        if (each == null) continue;
                        if (string.Equals(each.Id.Entry, entry, StringComparison.Ordinal)) { card = each; break; }
                    }
                }
                catch { card = null; }
                if (card == null) { missing++; continue; }

                string normal = Safe(() => card.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.None));
                string upgraded = Safe(() => card.GetDescriptionForUpgradePreview());
                // ★ 真正的「升级版」：`GetDescriptionForUpgradePreview()` 只是把 IfUpgraded 切成预览，
                //   DynamicVar 的数值**不会**变成升级值（预览更新要调用方自己 UpdateCardPreview）
                //   ⇒ 再拿一份可变副本真的升级一次，这样 `{Cards:diff()}` 这类数字的正确性才验得到。
                string upgradedReal = "<跳过>";
                try
                {
                    var copy = card.ToMutable();
                    if (copy != null)
                    {
                        copy.UpgradeInternal(true);
                        upgradedReal = Safe(() => copy.GetDescriptionForPile(MegaCrit.Sts2.Core.Entities.Cards.PileType.None))
                                       + (copy.IsUpgraded ? "" : "（⚠ 副本没进升级态）");
                    }
                }
                catch (Exception e2) { upgradedReal = "<异常:" + e2.GetType().Name + ">"; }

                if (LooksUnformatted(normal) || LooksUnformatted(upgraded)) raw++; else ok++;
                Logger.Log($"[CharBoss] 文案自检 {entry}：普通「{Excerpt(normal)}」/ 升级预览「{Excerpt(upgraded)}」" +
                           $"/ 真升级「{Excerpt(upgradedReal)}」");
            }
            catch (Exception e)
            {
                missing++;
                Logger.Log($"[CharBoss] 文案自检 {entry} 失败：{e.GetType().Name}: {e.Message}");
            }
        }
        Logger.Log($"[CharBoss] 文案自检汇总：正常 {ok} 张、疑似未格式化 {raw} 张、" +
                   $"取不到卡模型 {missing} 张（取不到多半是当前版本没有这套牌，例如 0.111）");
#else
        // 0.111 目标没有塔罗牌这套类型 ⇒ 自检无意义。
#endif
    }

    /// <summary>格式化失败的典型样子：还带着花括号，或者干脆就是原始键。</summary>
    private static bool LooksUnformatted(string? text)
    {
        if (string.IsNullOrEmpty(text)) return true;
        if (text.Contains('{') || text.Contains('}')) return true;
        return text.StartsWith("cards.", StringComparison.Ordinal);
    }

    private static string Safe(Func<string?> f)
    {
        try { return f() ?? ""; } catch (Exception e) { return "<异常:" + e.GetType().Name + ">"; }
    }
}
