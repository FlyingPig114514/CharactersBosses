using System;
using System.Text;
using CharacterBosses.Monsters;
using CharacterBosses.UI;

namespace CharacterBosses.Core;

/// <summary>
/// 「**独立意图**」那一组（我们手牌栏最左侧画的无来源伤害）的合计 —— 和 `BossHandPanel` 画出来的
/// 是同一套算法，**只在这里汇总**，给「发布原版意图」用。
///
/// 为什么要有这个类（用户 2026-12-15 两次追问）：
///   · 「它是不是读不到机器人 boss 的充能球，一点不带防的」→ v0.2.1268 先把**充能球被动**发进原版意图；
///   · 「这里要挨 20 它防了 16 就不防了（还有费），是充能球伤害读不全吗」→ 实机那一回合
///     彩虹的剧本是 [热修复, 全息图, 热修复]（**一张攻击牌都没有**），20 点全部来自无来源那一组：
///     冰雹风暴 8 + 闪电球被动 6 + 玻璃球被动 6 ⇒ v0.2.1268 只发了 12（两张球）⇒
///     AI 顾问以为「12 < 16 格挡、已经挡满」，于是建议结束回合。
///   ⇒ 这一版把**整组**都发布成一条原版攻击意图（`PublishVanillaIntents`），别再一项一项漏。
///
/// ⚠ 这里**不做**「只有被锁定的玩家才算」这类本地判断（`RandomAimIsElsewhere`）：
///   发布出去的是两端都可能读的数据，必须两端一致（联机不同步就麻烦了）。
///   薄荷尖塔/随机数预测那边同理 —— 它们现在自己按意图算就含着这一笔，
///   所以 `MintySpireDamagePreviewCompat.PendingOf` 里手工补的那几笔全部撤掉了（否则双份）。
/// </summary>
internal static class BossSourcelessDamage
{
    /// <summary>
    /// 这一回合她**不靠牌**就会造成的伤害合计（无来源那一组）。
    /// <paramref name="breakdown"/> 只用于日志（例：`冰雹风暴 8 + 充能球被动 6+6`）。
    /// </summary>
    internal static int Total(CharBossMonster? boss, out string breakdown)
    {
        breakdown = string.Empty;
        if (boss == null) return 0;

        int total = 0;
        var sb = new StringBuilder();

        void Add(string label, int value)
        {
            if (value <= 0) return;
            total += value;
            sb.Append(sb.Length == 0 ? "" : " + ").Append(label).Append(' ').Append(value);
        }

        // 冰雹风暴：她回合结束按层数打全场（不吃力量/集中）
        try { Add("冰雹风暴", BossHandPanel.HailstormDamage(boss)); } catch { /* 忽略 */ }

        // 炸弹：剩 1 回合就炸，打全场
        try { Add("炸弹", BossHandPanel.BombDamage(boss)); } catch { /* 忽略 */ }

        // 充能球被动（单体闪电/群攻玻璃拆开算，这里要「总共会挨多少」⇒ 一起加）
        try
        {
            int single = BossHandPanel.OrbPassiveDamage(boss, true, out int aoe);
            if (single > 0 || aoe > 0)
            {
                total += Math.Max(0, single) + Math.Max(0, aoe);
                sb.Append(sb.Length == 0 ? "" : " + ")
                  .Append("充能球被动 ").Append(Math.Max(0, single));
                if (aoe > 0) sb.Append('+').Append(aoe);
            }
        }
        catch { /* 忽略 */ }

        // 药水（炼药猎）：她在回合开始先喝药再出牌
        try
        {
            var (area, single) = BossPotionRow.PlannedDirectDamage(boss);
            Add("药水", Math.Max(0, area) + Math.Max(0, single));
        }
        catch { /* 忽略 */ }

        // 抱抱先生（王储的奖励遗物）：她回合开始对全体造成「她的回合数」点
        try { Add("抱抱先生", MrStrugglesPlays.UpcomingDamage(boss)); } catch { /* 忽略 */ }

        // 水银沙漏：她回合开始对全体造成无来源伤害
        try { Add("水银沙漏", BossHandPanel.MercuryHourglassDamage(boss)); } catch { /* 忽略 */ }

        // 黑洞的下回合辉星到账那一下
        try { Add("黑洞", BossHandPanel.BlackHoleAtTurnStart(boss)); } catch { /* 忽略 */ }

        // 欧米伽（Ω观）：她回合结束打全场（斋戒让它隔一回合结算）
        try { Add("欧米伽", BossHandPanel.OmegaRowDamage(boss)); } catch { /* 忽略 */ }

        // ★ v0.2.1565：姆忍「哈姆杀所有」——那张诅咒还在她手上 ⇒ 她回合结束对全场 999（多人 9999）
        try { Add("哈姆杀所有", LexMuNinjaMechanics.KillAllIntentDamage(boss)); } catch { /* 忽略 */ }

        breakdown = sb.ToString();
        return total;
    }

    internal static int Total(CharBossMonster? boss) => Total(boss, out _);
}
