using System;
using System.Collections.Generic;

namespace CharacterBosses.Core;

/// <summary>
/// 「把我们的**特殊效果**翻译成原版概念」的对照表 —— 给第三方 AI 顾问 **SpireAdvisor** 用（用户 2026-12-15：
/// 「把意图表（大部分 boss 的意图都是固定的）和**特殊效果的具体效果**喂给它」）。
///
/// 为什么只能做成「翻译表」而不是「新词条」：
///   · 它的词表 `vocab/vocab.json` 里 `entries` 的**顺序就是 token id**（`&lt;PAD&gt;`=0、`&lt;UNK&gt;`=1），
///     模型的 embedding 表按 id 索引 ⇒ 加一条新词只会拿到**没训练过的权重**；
///   · 服务端 `server/infer.py` 里 `COMPATIBLE_VOCAB_HASHES = {V01140, V01131, V01130}` 硬校验哈希，
///     vocab.json 改一个字节 checkpoint 就拒绝加载；
///   · C# 侧 `VocabSet.Id/ModelIdOf` 查不到名字一律 `return 1`（= `&lt;UNK&gt;`）。
///   所以「喂 wiki」唯一能生效的形式：**把我们每个特殊效果映射到它词表里语义最接近的原版 id**。
///
/// 它自己的启动日志已经把这件事说穿了（`%LOCALAPPDATA%\SpireAdvisor\advisor.log`）：
/// <code>
/// detected 356 modded model(s) outside base vocabulary (e.g. relic:NEOW_BLESSING,
/// power:BORROWED_TIME_BOSS_POWER, power:BOSS_ALL_FOR_ONE_POWER, …); they will safely encode as &lt;UNK&gt;
/// </code>
///
/// ⚠ 这张表是**人工挑选的高置信度映射**：只写「机制家族真的对得上」的（例：`BOSS_VOID_CALL_POWER`
///   把玩家所有牌变成「虚无」直到她死 ↔ 原版 `HEX_POWER`「While Spectral Knight is alive, ALL your
///   cards are Ethereal」）。对不上的**宁可不写** —— 留着 `&lt;UNK&gt;` 只是「不知道」，
///   乱映射会让它的模型拿原版经验做错误推断。
/// 映射在 `Patches/SpireAdvisorVocabAliasPatch.cs` 里生效（前缀补 `VocabSet.Id` / `ModelIdOf`）。
/// </summary>
internal static class AdvisorVocabAlias
{
    /// <summary>
    /// 键 = `类别|我们的 entry`（和 `VocabSet` 的 category 名一致：power / monster / encounter / relic），
    /// 值 = 原版词表里语义最接近的 entry。
    /// </summary>
    private static readonly Dictionary<string, string> Table = new(StringComparer.Ordinal)
    {
        // ── 能量 / 费用类 ────────────────────────────────────────────────
        // 你每花 10 能量 → 你本回合的牌贵 1 + 她 +1 能量（原版「牌本回合贵 1 费」）
        ["power|BORROWED_TIME_BOSS_POWER"] = "BORROWED_TIME_POWER",
        // 回合开始时你随机 1 张手牌费用 +1（原版「攻击牌本回合贵 1 费」）
        ["power|NECROBINDER_DOMINION_POWER"] = "TANGLED_POWER",
        // 回合开始时你最高费的那张牌费用随机 0~3（原版「抽到的牌费用在 0~3 间随机」）
        ["power|SILENT_BLESSING_COST_POWER"] = "CONFUSED_POWER",
        // 每回合你首次打出 ≥2 费的牌 → 给小刀（原版「每回合开始加一把小刀」—— 同为「送小刀」家族）
        ["power|SLEEVE_TRICK_POWER"] = "INFINITE_BLADES_POWER",
        // 下回合失去 {N} 能量（原版「本回合少 1 能量」）
        ["power|FLURRY_DRAINED_POWER"] = "AMNESIA_POWER",
        // 回合开始你 -{N} 能量（原版「每回合少 1 能量」）
        ["power|TAROT_ENERGY_DOWN_POWER"] = "WASTE_AWAY_POWER",
        // 回合开始获得**递增**能量（原版「每回合开始 +1 能量」）
        ["power|TAROT_DEVA_POWER"] = "FRIENDSHIP_POWER",
        // 本回合抽到的前 4 张可打牌费用 -{N}（原版「每回合前 2 张牌免费」）
        ["power|TAROT_ETERNAL_POWER"] = "VOID_FORM_POWER",

        // ── 卡牌数量限制类 ──────────────────────────────────────────────
        // 你每打出 12 张牌 → 强制结束回合（原版「每回合不能打超过 3 张牌」—— 同为「打牌张数上限」）
        ["power|BOSS_TIME_WARP_POWER"] = "SLOTH_POWER",
        // 她每打出 12 张牌 → 强制结束她自己的回合（原版「本回合只能再打 1 张牌」）
        ["power|BOSS_TEMPERANCE_POWER"] = "RINGING_POWER",

        // ── 「你的牌被降级 / 变虚无 / 被变形」类 ─────────────────────────
        // 你战斗中生成的牌被降级 + 获得消耗（原版「你的所有牌被完全降级」）
        ["power|BOSS_MASTER_REALITY_POWER"] = "DAMPEN_POWER",
        // 她首次女妖之嚎 → 你所有牌获得「虚无」直到她死（原版「某怪活着时你的牌全是虚无」）
        ["power|BOSS_VOID_CALL_POWER"] = "HEX_POWER",
        // 回合开始把你 1 张牌变化成碎屑（原版「回合开始随机变化你 1 张牌」）
        ["power|REGENT_DOMINION_POWER"] = "ENTROPY_POWER",
        // 战斗开始把 {N} 张「悲伤」洗进你的抽牌堆 / 她打华丽收场就往你牌堆顶塞虚空
        //（原版「回合开始往你抽牌堆顶塞 1 张凋零」—— 同为「往你牌堆里灌垃圾」）
        ["power|FOOL_DOMINION_POWER"] = "AEONGLASS_DOMINION_POWER",
        ["power|BOSS_SUPPRESSION_POWER"] = "AEONGLASS_DOMINION_POWER",

        // ── 「你的牌/手牌被保留、被弃」类 ───────────────────────────────
        // 她每回合首次抽到 3 费牌 → 保留（原版「回合结束不再弃掉手牌」—— 同为「保留」）
        ["power|BOSS_WELL_LAID_PLANS_POWER"] = "WELL_LAID_PLANS_POWER",
        // 她获得保留手牌 → 全体也获得保留手牌与下回合能量
        ["power|BOSS_STELLAR_GATHERING_POWER"] = "RETAIN_HAND_POWER",

        // ── 伤害增减 / 增伤惩罚类 ───────────────────────────────────────
        // 你本回合下一张攻击伤害 -{N}%（原版「这个生物的牌伤害 -30% 三回合」）
        ["power|PARALYSIS_POWER"] = "SHRINK_POWER",
        // 被攻击时多受 {N} 伤害（原版「本回合从攻击受到的伤害增加」）
        ["power|TAROT_BRUISE_POWER"] = "TAINTED_POWER",
        // 她本回合攻击三倍 / 愤怒姿态双倍（原版「本回合攻击造成双倍伤害」）
        ["power|DOMINION_DIVINITY_POWER"] = "DOUBLE_DAMAGE_POWER",
        ["power|WATCHER_DOMINION_DEVOTION_POWER"] = "DOUBLE_DAMAGE_POWER",
        ["power|WRATH_STANCE_POWER"] = "DOUBLE_DAMAGE_POWER",

        // ── 「她挨打/掉血/被上负面 → 有回报」类 ─────────────────────────
        // 她给予负面效果时 +4 格挡（原版「每当你上灾厄 → 获得 3 格挡」）
        ["power|BOSS_DEVOUR_LIFE_POWER"] = "SHROUD_POWER",
        // 她造成未被格挡伤害 → 回血（原版「每回合结束回复生命」）
        ["power|BOSS_RENDING_POWER"] = "REGEN_POWER",
        // 她每回合开始给所有敌人瘀伤（原版「回合开始给所有敌人 2 中毒」—— 同为「AoE 持续 debuff」）
        ["power|TAROT_BRAWL_POWER"] = "NOXIOUS_FUMES_POWER",
        // 她每打 3 张/你打 3 张 → 掉集中（原版「回合开始失去 1 集中」）
        ["power|BOSS_LIGHTNING_ROD_POWER"] = "BIASED_COGNITION_POWER",
        // ★ v0.2.1268（用户 2026-12-15 打「彩虹」时）：球类 Boss 的规则也和充能球/集中挂钩
        //   （彩虹：每 5 个球 +1 集中、黑暗球不触发被动；拜球机：凑齐 5 种球 +1 集中）
        ["power|BOSS_RAINBOW_POWER"] = "FOCUS_POWER",
        ["power|DEFECT_BLESSING_ORB_POWER"] = "FOCUS_POWER",
        // 打能力牌 → 她的偏差认知本回合不生效（原版就是「偏差认知」本身）
        ["power|DEVIATION_POWER"] = "BIASED_COGNITION_POWER",

        // ── 「免疫 / 抵消伤害」类 ────────────────────────────────────────
        // 格挡在本该消失时抵消等量灾厄；回合末将死时用格挡/召唤物抵消（原版「挡掉下一次掉血」）
        ["power|NOT_YET_POWER"] = "BUFFER_POWER",
        // 炼药猎：有格挡时失去生命改为花格挡（同一家族）
        ["power|BREW_MOD_POWER"] = "BUFFER_POWER",
        // {Pet} 不受负面效果影响（原版「免疫下一次负面效果」）
        ["power|PET_DEBUFF_IMMUNITY_POWER"] = "ARTIFACT_POWER",
        // 她战斗开始时获得 3 层人工制品（原版就是「人工制品」本身）
        ["power|SYNTHESIS_POWER"] = "ARTIFACT_POWER",
        ["power|SYNTHESIS_DREAD_POWER"] = "ARTIFACT_POWER",
        // 奥斯提不会死、替你承伤到 1 血（原版「奥斯提吸收所有未被格挡的攻击伤害」）
        ["power|BOSS_OSTY_UNDYING_POWER"] = "DIE_FOR_YOU_POWER",

        // ── 「她生成牌 → 触发/给东西」类 ────────────────────────────────
        // 你打能力牌 → 你 +1 集中（原版「你打能力牌 → 生成 1 颗闪电球」—— 同为「打能力牌的回报」）
        ["power|DEFECT_BLESSING_FOCUS_POWER"] = "STORM_POWER",
        // 你每回合首次抽到状态牌 → 消耗 + 抽 1 + 1 能量（原版「每回合首次抽到状态牌 → 多抽牌」）
        ["power|BOSS_SYNC_POWER"] = "ITERATION_POWER",
        ["power|DEFECT_BLESSING_STATUS_POWER"] = "ITERATION_POWER",
        // 你生成牌 → 也触发她的「创世之柱」（原版「你生成牌 → 获得格挡」）
        ["power|RESONANCE_POWER"] = "PILLAR_OF_CREATION_POWER",
        // 你打「万物一心」那一路 0 费攻击（原版「0 费攻击造成更多伤害」—— 同为「万物一心」家族）
        ["power|BOSS_ALL_FOR_ONE_POWER"] = "ONE_FOR_ALL_POWER",
        // 中毒改在你回合结束结算且可被格挡（原版就是「中毒」本身）
        ["power|POISON_STRIKE_POWER"] = "POISON_POWER",
        // 回合结束每有一名敌人你受 3 伤害（原版「回合结束按回合数受到伤害」）
        ["power|DEFECT_DOMINION_POWER"] = "INSATIABLE_DOMINION_POWER",
    };

    /// <summary>表里的条目数（日志用）。</summary>
    internal static int Count => Table.Count;

    /// <summary>
    /// 把「我们的 entry」翻成原版 entry；没有对应就返回 null（调用方照旧走 `&lt;UNK&gt;`）。
    /// ⚠ 每次 `VocabSet.Id/ModelIdOf` 都会过这里 ⇒ 必须 O(1)、不分配字符串以外的东西。
    /// </summary>
    internal static string? Translate(string? cat, string? entry)
    {
        if (string.IsNullOrEmpty(cat) || string.IsNullOrEmpty(entry)) return null;
        // 快筛：表里第一段（类别）只有 power —— 其它类别直接放行，省掉一次字符串拼接
        if (cat!.Length != 5 || cat[0] != 'p' || cat[1] != 'o') return null;
        return Table.TryGetValue(cat + "|" + entry, out var vanilla) ? vanilla : null;
    }
}
