using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace CharacterBosses.Core;

/// <summary>
/// 伤害预测：给意图（卡牌下方图标）算出「这一击到底打多少」。
///
/// 为什么不能直接读 <c>DynamicVars.Damage</c>：
///   · 「欺凌」这类牌的伤害在 <c>CalculatedDamage</c> 里，而且**只有走预览通道才会按目标易伤层数重算**；
///   · 目标身上的易伤/虚弱、Boss 自己的力量等，都要过 <c>Hook.ModifyDamage</c> 才是最终数字；
///   · 命中次数根本不在数据里（原版也是硬编码表 + 少数例外）。
/// 配方参考同一个作者的上一个模组（Critical Cinematic 大招手演出）的 <c>DamageEstimator</c>：
///   <c>DynamicVars.ClearPreview()</c> → <c>card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, vars)</c>
///   → 取 <c>DamageVar</c>/<c>CalculatedDamageVar</c> 的 <c>BaseValue</c> → <c>Hook.ModifyDamage(..., CardPreviewMode.Normal, ...)</c>。
/// </summary>
public static class BossDamagePredictor
{
    /// <summary>这些牌的 <c>Repeat</c> 变量<b>不是</b>命中次数（如冰之长枪是「生成 3 个冰球 + 打一次」）。</summary>
    private static readonly HashSet<string> RepeatIsNotHits = new(StringComparer.Ordinal)
    {
        "CHAOS", "CONSUMING_SHADOW", "HIBERNATE", "ICE_LANCE", "REFRACT", "CAPACITOR",
        "MODDED", "QUADCAST", "DEATHS_DOOR", "DECISIONS_DECISIONS",
    };

    /// <summary>数据里看不出来、只能写死的命中次数（取自上一个模组实测结论）。</summary>
    private static readonly Dictionary<string, int> FixedHitCounts = new(StringComparer.Ordinal)
    {
        ["REFRACT"] = 2,
        ["ASTRAL_PULSE"] = 2,
        ["DAGGER_SPRAY"] = 2,
        ["MAUL"] = 2,
        ["RIP_AND_TEAR"] = 2,
        ["THRASH"] = 2,
        ["TWIN_STRIKE"] = 2,
        ["UPROAR"] = 2,
    };

    /// <summary>这张牌打几次（同一目标）。</summary>
    public static int Hits(CardModel card) => Hits(card, null);

    /// <summary>
    /// 这张牌对某个目标打几次。
    ///
    /// 命中次数**大多不在数据里**，要靠三种来源：
    ///   1. <c>CalculatedHits</c> 这类**计算出来的**变量（弹幕齐射 = 充能球数量、
    ///      终结技 = 本回合打出的攻击牌数、散射炮 = 消耗的状态牌数、螺旋钻机 = 打出的牌数…）
    ///      —— 它们只有走预览通道才会算出来，所以要跟伤害一样先 <c>UpdateDynamicVarPreview</c>；
    ///   2. <c>Repeat</c> 变量（少数牌直接用它当命中数，排除表里的那些不是）；
    ///   3. 写死的例外表（数据里完全看不出来的）。
    /// 早先只读 <c>Repeat</c>，于是弹幕齐射这类牌只显示 1 段（用户实测）。
    /// </summary>
    public static int Hits(CardModel card, Creature? target)
    {
        var entry = card.Id.Entry;
        int hits = 1;

        // 「拆卸」（Dismantle）：卡面是「造成 8 点伤害；**如果该敌人有易伤**，则攻击两次」——
        // 段数是**运行时**按目标状态决定的，数据里没有（`Repeat`/`CalculatedHits` 都不会告诉意图），
        // 所以意图一直只显示一段（用户 2026-10-24：「拆卸在目标有易伤的时候没有显示为二段伤害」）。
        if (entry == "DISMANTLE" && HasVulnerable(target)) return 2;

        int calculated = (int)Math.Round(PreviewVar(card, target, "CalculatedHits", 0));
        if (calculated > 1) hits = calculated;

        if (hits <= 1 && !RepeatIsNotHits.Contains(entry))
        {
            int repeat = (int)Math.Round(PreviewVar(card, target, "Repeat", 1));
            if (repeat > hits) hits = repeat;
        }

        // ★ v0.2.690（玩家反馈：「辉星储恐惧模式第 4 回合打出的七星伤害预览只显示 1 个 7」）：
        //   反编译 `.refs/sts2_111.dll` 的 `Models.Cards.SevenStars`：
        //     `CanonicalVars` = `DamageVar(7, Move)` + **`DynamicVar("HitCount", 7)`**，
        //     `OnPlay` = `Attack(Damage).WithHitCount(DynamicVars.HitCount.IntValue)`
        //   ⇒ 段数存在 **`HitCount`** 变量里、不是 `Repeat` ⇒ 我们只读 `Repeat` 就永远算 1 段。
        //   普通模式第 4 回合她星不够、打不出七星，所以一直没暴露；恐惧模式把隐秘藏品+ 提到第 3 回合，
        //   七星真打出来了才看见（7×7 被画成一个 7）。
        if (hits <= 1)
        {
            int hitCountVar = (int)Math.Round(PreviewVar(card, target, "HitCount", 1));
            if (hitCountVar > hits) hits = hitCountVar;
        }

        if (FixedHitCounts.TryGetValue(entry, out var fixedHits)) hits = Math.Max(hits, fixedHits);
        return Math.Max(1, hits) * ReplayMultiplier(card);
    }

    /// <summary>
    /// ★★ v0.2.1692（用户 2026-12-26：「让塔罗愚开死神形态后，攻击牌的伤害预览的段数翻倍」）：
    /// 这只生物身上有没有「死神形态」（`ReaperFormPower`）。
    ///
    /// 反编译：`ReaperFormPower.AfterDamageGiven` —— 她（或她的宠物）的**攻击**造成伤害后
    /// `PowerCmd.Apply&lt;DoomPower&gt;(ctx, target, result.TotalDamage * Amount, Owner, null)`
    /// ⇒ 每一段伤害同时施加等量灾厄 ⇒ 这一手的「攻势总量」= 伤害 + 等量灾厄 = **伤害 ×2**。
    /// </summary>
    public static bool HasReaperForm(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            return creature.GetPower<MegaCrit.Sts2.Core.Models.Powers.ReaperFormPower>() != null;
        }
        catch { return false; }
    }

    /// <summary>目标身上有没有易伤（拆卸的「攻击两次」条件）。</summary>
    public static bool HasVulnerable(Creature? target)
    {
        try { return target != null && target.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.VulnerablePower>() > 0; }
        catch { return false; }
    }

    // ───────────────────── 「回响斩击」的斩杀链段数 ─────────────────────

    /// <summary>
    /// 「回响斩击」（<c>EchoingSlash</c>）这一手**实际会打几段**（用户 2026-11-04 要求：提前算出来、
    /// 并且随玩家这边的血量/格挡/奥斯提「动态改变」）。
    ///
    /// 反编译 `EchoingSlash.OnPlay`：
    /// <code>
    /// int attackCount = 1;
    /// while (attackCount &gt; 0) {
    ///     var results = await CreatureCmd.Damage(ctx, CombatState?.HittableEnemies,
    ///                                            DynamicVars.Damage, Owner.Creature, this, cardPlay);
    ///     ctx.AddHit(results);
    ///     attackCount += results.Count(r =&gt; r.WasTargetKilled);   // 每杀掉一个就**多打一整遍**
    ///     attackCount--;
    /// }
    /// </code>
    /// 所以要提前算段数，就得把「每一次挥击会杀死谁」推演出来。三件必须建模的事：
    ///   · **打谁**：只打**真人玩家**（她的群攻只打真人玩家 —— 见 `HittableEnemiesSidePatch.PlayerCharacters`
    ///     与 `BossAttackRealPlayersOnlyPatch`；玩家的奥斯提/召唤物不进这一手的目标列表）；
    ///   · **格挡**：反编译 `CreatureCmd.Damage` 里 `creature = originalTarget.PetOwner?.Creature ?? originalTarget;
    ///     var blockedDamage = creature.DamageBlockInternal(...)` ⇒ 打宠物时格挡取自**主人**；
    ///   · **为你而死**（`DieForYouPower`）：玩家的**未被格挡的攻击伤害**会改指向它那只宠物
    ///     （`if (!props.IsPoweredAttack()) return target;`），而 `DamageResult` 是拿**改派后的目标**
    ///     建的（`unblockedDamageTarget.LoseHpInternal(...)`）⇒ 宠物死 = `WasTargetKilled` 为真
    ///     ⇒ **照样多打一段**。用户 2026-11-04 明确要求把「替主人承伤而死的奥斯提」算进去。
    /// </summary>
    /// <param name="baseDamage">牌面伤害（已经到了「该不该算她力量」的那一步，与单段意图同一个值）。</param>
    public static int EchoingSlashHits(CardModel card, int baseDamage, Creature? localVictim = null)
    {
        try
        {
            var dealer = card?.Owner?.Creature;
            var combat = dealer?.CombatState ?? localVictim?.CombatState;
            if (dealer == null || combat == null) return 1;
            if (baseDamage <= 0) return 1;

            var rows = EchoRowsOf(card, dealer, combat, baseDamage, localVictim);
            if (rows.Count == 0) return 1;

            // 日志用的是**推演之前**的状态快照（以前打印的是跑完之后的值，
            // 「奥斯提=0」到底是一开始就没有、还是被这一手打死的就分不清了 —— 用户实测时被这一点误导过）
            string preState = DescribeRows(rows);

            // ★ v0.2.1041（用户 2026-12-02）：把「现在到回响斩击落地之间」所有会掉血的东西都先扣掉，
            //   否则段数会偏少。顺序按真实流程排：
            //   ① 玩家回合结束时先结算的那两笔（反编译 `CombatManager.EndPlayerTurnPhaseOneInternal`：
            //      `Hook.BeforeSideTurnEnd` 在 2458 行、`DoTurnEnd`（手牌回合末效果）在 2504 行
            //      ⇒ **中毒先、手牌自伤后**）：
            //      · 涂毒猎的「带毒刺击」把玩家侧中毒改到**玩家回合结束**结算（可被格挡）；
            //      · 手里躺着的灼伤 / 腐朽 / 凋萎 / 感染 / 毒素（`HasTurnEndInHandEffect`）在回合末造成伤害
            //        （`DamageVar(2, Unpowered|Move)` ⇒ 不吃力量、**可被格挡**、**不会**被「为你而死」顶）。
            //   ② 她本回合排在回响斩击**前面**的攻击牌（含把玩家的奥斯提先打死的情形）。
            //   ③ 才是回响斩击自己的斩杀链。
            foreach (var row in rows) ApplyHits(row, row.EndOfTurnHits, attack: false);
            string afterEot = DescribeRows(rows);

            int prior = PriorPlannedAttackDamage(card, rows, dealer);
            if (prior > 0) ApplyLumpDamage(rows, prior);

            // 完全照抄原版的循环：预算 1 次；每杀死一个 +1 次
            int hits = 0;
            int budget = 1;
            while (budget > 0 && hits < 20)          // 20 是显示上限，防止极端局面算到天荒地老
            {
                // ★ v0.2.1042（用户 2026-12-02）：「在回响斩击攻击之前地精可能已经因为中毒或前面的攻击死亡，
                //   所以有时显示的伤害段数会比实际的多 1」——最后一击把所有地精都杀光之后，原版循环还会
                //   再跑一遍，可那一遍**一个活人都打不到**（v0.2.1042 起我们把这种情况改成「彻底打空」，
                //   见 `CombatSidePatches`：没有活着的真人玩家时 `HittableEnemies` 返回空表，
                //   而不是交回原版去打她自己）。所以这一遍不该显示。
                if (!AnyLivingTarget(rows)) break;

                hits++;
                budget--;
                int kills = 0;
                foreach (var row in rows) kills += ApplyHit(row, row.PerHit, attack: true);
                budget += kills;
            }
            int result = Math.Max(1, hits);
            LogEchoSim(card, baseDamage, preState, afterEot, prior, result, rows);
            return result;
        }
        catch { return 1; }
    }

    /// <summary>
    /// 模拟里还有没有「打得到的活人」。崩坠地精小队是特例：血量归零那一刻就换下一只上场，
    /// 所以只要替补席还有人，这一行就算**还活着**（<see cref="ApplyHit"/> 已经把血量换成下一只的了，
    /// 这里只兜一次底）。
    /// </summary>
    private static bool AnyLivingTarget(List<EchoRow> rows)
    {
        foreach (var row in rows)
        {
            if (row == null) continue;
            if (row.Hp > 0) return true;
            if (row.IsGremlin && row.BenchHp.Count > 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 回合末自伤的一笔。<paramref name="Blockable"/> 来自卡面伤害属性：
    /// 灼伤/腐朽/凋萎/感染/毒素是 `Unpowered|Move`（**可被格挡**），
    /// 霉运/呼唤/悔恨是 `Unblockable|Unpowered|Move`（**无视格挡**），见 <see cref="EndOfTurnHitsOf"/>。
    /// </summary>
    private struct EotHit
    {
        public int Amount;
        public bool Blockable;
    }

    /// <summary>
    /// 把一串伤害按原版顺序扣到模拟状态上（<paramref name="attack"/> = 是不是「被格挡的攻击伤害」，
    /// 决定「为你而死」的宠物会不会顶锅）。返回本次累计击杀数。
    /// </summary>
    private static int ApplyHits(EchoRow row, List<EotHit>? hits, bool attack)
    {
        if (row == null || hits == null || hits.Count == 0) return 0;
        int kills = 0;
        foreach (var hit in hits) kills += ApplyHit(row, hit.Amount, attack, hit.Blockable);
        return kills;
    }

    /// <summary>
    /// 单笔伤害按原版管道落到一行模拟状态上，返回这一笔**算几次击杀**（0/1/2）。
    ///
    /// 反编译依据（`CreatureCmd.Damage` + `EchoingSlash.OnPlay`）：
    ///   · 格挡取自**玩家本人**（`creature = originalTarget.PetOwner?.Creature ?? originalTarget`）；
    ///   · 「为你而死」只挡**攻击**伤害（`DieForYouPower`：`props.IsPoweredAttack()` 不成立就原样返回），
    ///     宠物被打死 ⇒ 那一笔 `DamageResult` 的 receiver 是宠物、`WasTargetKilled` 为真 ⇒ **算一次击杀**；
    ///     超出宠物剩余生命的**溢出**会再作为第二笔结算给主人（原版 `OverkillDamage`）⇒ 主人被打死再算一次；
    ///   · 地精：主人血量归零那一刻，崩坠的死亡拦截器会换下一只上场（`KillGremlin` → `SetPlayerHp`），
    ///     所以「打了多少就是多少」不再继续扣，**换人后血量 = 下一只地精的存档血量，格挡不重置**。
    /// </summary>
    private static int ApplyHit(EchoRow row, int dmg, bool attack, bool blockable = true)
    {
        if (row == null || dmg <= 0) return 0;

        bool alreadyDead = row.Hp <= 0 && (!row.IsGremlin || row.BenchHp.Count == 0);
        if (alreadyDead) return 0;               // 原版 `if (originalTarget.IsDead) continue;`

        // ① 格挡（`Unblockable` 的那几笔直接跳过这一步）
        if (blockable && row.Block > 0)
        {
            int absorbed = Math.Min(row.Block, dmg);
            row.Block -= absorbed;
            dmg -= absorbed;
        }
        if (dmg <= 0) return 0;

        int kills = 0;

        // ①b ★ v0.2.1048（用户 2026-12-04）：「瓦皮的优先级很高，在格挡之前，格挡又在奥斯提之前」。
        //   两种宠物都**不接无来源伤害**（attack=false 时整段跳过），攻击伤害的接伤顺序是：
        //     瓦皮（WuppysLoyalty，0.113）→ 格挡 → 奥斯提（DieForYou）→ 本人/地精换人。
        //   瓦皮被打死也算**一次击杀** ⇒ 回响斩击会多打一段（用户要求提前算好）。
        if (attack && row.WuppyHp > 0)
        {
            int absorbed = Math.Min(row.WuppyHp, dmg);
            row.WuppyHp -= absorbed;
            dmg -= absorbed;
            if (row.WuppyHp <= 0) { row.WuppyHp = 0; kills++; row.WuppyDeath = true; }
            if (dmg <= 0) return kills;
        }

        // ② 「为你而死」的宠物（只有攻击伤害才会被顶）
        if (attack && row.PetHp > 0)
        {
            int absorbed = Math.Min(row.PetHp, dmg);
            row.PetHp -= absorbed;
            dmg -= absorbed;
            if (row.PetHp <= 0) { row.PetHp = 0; kills++; row.PetDeath = true; }
            if (dmg <= 0) return kills;
        }

        // ③ 本人
        row.Hp -= dmg;
        if (row.Hp > 0) return kills;

        kills++;                                  // 这一笔打死了「当前上场的这只」
        if (row.IsGremlin && row.BenchHp.Count > 0)
        {
            row.Hp = row.BenchHp[0];
            string name = row.BenchNames.Count > 0 ? row.BenchNames[0] : "?";
            row.BenchHp.RemoveAt(0);
            if (row.BenchNames.Count > 0) row.BenchNames.RemoveAt(0);
            row.Swaps.Add($"{name}({row.Hp})");
        }
        else
        {
            row.Hp = 0;
        }
        return kills;
    }

    /// <summary>
    /// 回响斩击推演日志：意图数字本身进不了日志，所以把「每段多少、玩家血量/格挡、奥斯提血量、算出来几段」
    /// 原样打一行 —— 用户报「显示段数不对」时能直接对账。
    /// 推演参数（血量/格挡/宠物血量/每段伤害/段数）**没变就不打**，否则意图每帧重算会刷屏。
    /// </summary>
    private static readonly HashSet<string> EchoSimLogs = new(StringComparer.Ordinal);

    /// <summary>把模拟状态拼成一行（日志用）。</summary>
    private static string DescribeRows(List<EchoRow> rows)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var row in rows)
        {
            sb.Append('[').Append(row.Name).Append(" hp=").Append(row.Hp)
              .Append(" block=").Append(row.Block)
              .Append(" 瓦皮=").Append(row.WuppyHp).Append(" 奥斯提=").Append(row.PetHp)
              .Append(" 每段=").Append(row.PerHit);
            if (row.IsGremlin)
            {
                sb.Append(" 替补=").Append(row.BenchHp.Count).Append('[');
                for (int i = 0; i < row.BenchHp.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(row.BenchHp[i]);
                }
                sb.Append(']');
            }
            if (row.Swaps.Count > 0) sb.Append(" 换人=").Append(string.Join("/", row.Swaps));
            sb.Append(']');
        }
        return sb.ToString();
    }

    private static void LogEchoSim(CardModel card, int baseDamage, string before, string afterEot,
                                   int prior, int hits, List<EchoRow> rows)
    {
        try
        {
            string key = baseDamage + "|" + prior + "|" + hits + "|" + before + "|" + afterEot;
            if (!EchoSimLogs.Add(key)) return;
            if (EchoSimLogs.Count > 200) EchoSimLogs.Clear();

            int eot = 0;
            foreach (var row in rows)
                foreach (var hit in row.EndOfTurnHits) eot += hit.Amount;

            Logger.Log($"[CharBoss] 回响斩击推演：牌面 {baseDamage}，" +
                       (eot > 0 ? $"回合末自伤 {eot} 点，" : string.Empty) +
                       (prior > 0 ? $"先扣掉本回合前面那些牌 {prior} 点，" : string.Empty) +
                       $"起手 {before}" +
                       (afterEot == before ? string.Empty : $" → 回合末结算后 {afterEot}") +
                       $" ⇒ 显示 {hits} 段");
        }
        catch { /* 诊断失败不影响显示 */ }
    }

    /// <summary>模拟用的一行状态（真人玩家本人 + 他那只「为你而死」的宠物 + 地精替补席）。</summary>
    private sealed class EchoRow
    {
        public string Name = "?";
        public int Hp;
        public int Block;
        public int PetHp;          // 奥斯提（DieForYouPower）：**格挡之后**才顶
        public int WuppyHp;        // 瓦皮（原版 0.113，WuppysLoyalty）：**格挡之前**就顶
        public int PerHit;

        /// <summary>是不是崩坠地精小队的玩家（死了会换下一只上场，而不是真死）。</summary>
        public bool IsGremlin;

        /// <summary>替补席血量，**按崩坠换人顺序**（第一个就是下一个上场的）。</summary>
        public List<int> BenchHp = new();

        /// <summary>替补席名字（与 <see cref="BenchHp"/> 一一对应，日志用）。</summary>
        public List<string> BenchNames = new();

        /// <summary>玩家回合结束时会先落地的自伤（中毒 / 手牌里的回合末效果），按发生顺序。</summary>
        public List<EotHit> EndOfTurnHits = new();

        /// <summary>这一手推演过程中换上来过谁（日志用）。</summary>
        public List<string> Swaps = new();

        /// <summary>奥斯提是不是被这一手打死了（日志用）。</summary>
        public bool PetDeath;

        /// <summary>瓦皮是不是被这一手/前面那些牌打死了（日志用）。</summary>
        public bool WuppyDeath;
    }

    /// <summary>
    /// 本回合**排在 <paramref name="card"/> 前面、还没打出来**的那些计划牌，会对玩家侧造成多少伤害
    /// （取它们各自已经算好的攻击意图总伤相加）。
    ///
    /// 用途见调用处注释：回响斩击的段数取决于「轮到它时还有没有可杀的敌人」，
    /// 而前面那张攻击牌可能已经把「替主人承伤」的奥斯提打死了。
    /// 只读 <see cref="CharBossMonster.Plan"/>，不改变任何战斗数据。
    /// </summary>
    private static int PriorPlannedAttackDamage(CardModel card, List<EchoRow> rows, Creature dealer)
    {
        try
        {
            if (dealer?.Monster is not Monsters.CharBossMonster boss || boss.Plan == null) return 0;
            if (rows == null || rows.Count == 0) return 0;

            var targets = new List<Creature>();
            try
            {
                foreach (var c in dealer.CombatState?.PlayerCreatures ?? Array.Empty<Creature>())
                {
                    if (c == null || c.Monster != null || c.Player == null) continue;
                    bool pet = false;
                    try { pet = c.IsPet; } catch { /* 忽略 */ }
                    if (pet) continue;
                    targets.Add(c);
                }
            }
            catch { /* 忽略 */ }

            int total = 0;
            foreach (var play in boss.Plan)
            {
                if (play == null) continue;
                if (ReferenceEquals(play.Card, card)) break;      // 只看排在它前面的
                if (play.StampedeOnly) continue;                  // 惊逃是回合结束才打，不算先行伤害
                if (play.Intents == null) continue;
                foreach (var intent in play.Intents)
                {
                    if (intent == null) continue;
                    try
                    {
                        if (intent is MegaCrit.Sts2.Core.MonsterMoves.Intents.MultiAttackIntent multi)
                            total += Math.Max(0, multi.GetTotalDamage(targets, dealer));
                        else if (intent is MegaCrit.Sts2.Core.MonsterMoves.Intents.SingleAttackIntent single)
                            total += Math.Max(0, single.GetTotalDamage(targets, dealer));
                    }
                    catch { /* 单条算不出来就跳过 */ }
                }
            }
            return total;
        }
        catch { return 0; }
    }

    /// <summary>把一笔「先行伤害」按原版顺序扣到模拟状态上（格挡 → 「为你而死」的宠物 → 本人 / 换人）。</summary>
    private static void ApplyLumpDamage(List<EchoRow> rows, int amount)
    {
        if (amount <= 0 || rows == null) return;
        foreach (var row in rows) ApplyHit(row, amount, attack: true);
    }

    /// <summary>按「这一手会打到谁」建立模拟状态（只认真人玩家；每人的每段伤害走各自的伤害管道）。</summary>
    private static List<EchoRow> EchoRowsOf(CardModel card, Creature dealer, ICombatState combat,
                                            int baseDamage, Creature? localVictim)
    {
        var rows = new List<EchoRow>();
        try
        {
            var victims = new List<Creature>();
            foreach (var c in combat.PlayerCreatures)
            {
                if (c == null || c.Monster != null || c.Player == null) continue;   // 宠物/召唤物跳过
                bool pet = false;
                try { pet = c.IsPet; } catch { /* 忽略 */ }
                if (pet) continue;
                if (!c.IsAlive || c.IsDead) continue;
                victims.Add(c);
            }
            // 一人玩家都没有（极端局面，例如本地玩家已经倒下）→ 退回意图节点给的那个目标
            if (victims.Count == 0 && localVictim != null && localVictim.Monster == null) victims.Add(localVictim);

            foreach (var victim in victims)
            {
                var row = new EchoRow
                {
                    Name = SafeCreatureName(victim),
                    Hp = victim.CurrentHp,
                    Block = victim.Block,
                    PetHp = DieForYouPetHp(victim),
                    WuppyHp = WuppyPetHp(victim),
                    PerHit = FinalDamage(card, baseDamage, victim),
                };

                // 崩坠地精小队：死了不是真死，而是按替补顺序换下一只上场（血量换成它的存档血量）
                try
                {
                    if (Core.DownfallGremlinCompat.IsGremlinPlayerCreature(victim))
                    {
                        row.IsGremlin = true;
                        foreach (var slot in Core.DownfallGremlinCompat.BenchOf(victim.Player))
                        {
                            row.BenchHp.Add(slot.Hp);
                            row.BenchNames.Add(slot.Name);
                        }
                    }
                }
                catch { /* 拿不到名册就按「没有换人链」算 */ }

                // 玩家回合结束时会先落地的自伤（中毒 / 手牌回合末效果）
                try { row.EndOfTurnHits = EndOfTurnHitsOf(victim); }
                catch { /* 算不出来就当没有 */ }

                rows.Add(row);
            }
        }
        catch { /* 算不出来就当没有 */ }
        _ = dealer;
        return rows;
    }

    /// <summary>
    /// 这名玩家身上**瓦皮**的可承受生命（没有就是 0）。
    /// 瓦皮是**原版 0.113** 的遗物+宠物（`Models.Relics.Wuppy` / `Models.Monsters.Wuppy` /
    /// `WuppysLoyaltyPower`），我们编译用的 0.111 refs 里没有这些类型 ⇒ 只能按 **Id 判**：
    /// 宠物怪物 entry 含 `WUPPY`，且它身上挂着名字含 `WUPPY` 的 power（= 忠诚）。
    /// 判据与 `Creature.Monster != null` 的宠物口径一致，不写死具体类型名。
    /// </summary>
    private static int WuppyPetHp(Creature victim)
    {
        try
        {
            foreach (var pet in victim.Pets)
            {
                if (pet == null || !pet.IsAlive) continue;
                string entry = string.Empty;
                try { entry = pet.Monster?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
                if (entry.IndexOf("WUPPY", StringComparison.OrdinalIgnoreCase) < 0) continue;
                return Math.Max(0, pet.CurrentHp);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }
    /// <summary>这名玩家身上「为你而死」宠物的可承受生命（没有就是 0）。</summary>
    private static int DieForYouPetHp(Creature victim)
    {
        try
        {
            foreach (var pet in victim.Pets)
            {
                if (pet == null || !pet.IsAlive) continue;
                if (!pet.HasPower<MegaCrit.Sts2.Core.Models.Powers.DieForYouPower>()) continue;
                return Math.Max(0, pet.CurrentHp);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static string SafeCreatureName(Creature c)
    {
        try { return c.Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// 玩家回合**结束**时会先落地的自伤，按真实发生顺序返回每一笔。
    ///
    /// 反编译 `CombatManager.EndPlayerTurnPhaseOneInternal`：`Hook.BeforeSideTurnEnd`（2458 行）
    /// 在 `DoTurnEnd`（2504 行，手牌回合末效果）**之前** ⇒ 先中毒、后手牌自伤。
    ///
    /// · **中毒**：原版中毒在**拥有者回合开始时**结算（`PoisonPower.AfterSideTurnStart`）——
    ///   那时我们的 Boss 早已打完这一手了，所以与本次预测无关。只有**涂毒猎**（`PoisonStrikePower`）
    ///   把玩家侧中毒改到**玩家回合结束**结算（可被格挡），这一笔才必须算进来。
    ///   每一跳的数值 = 当时的层数，层数逐跳 -1，跳数 = `min(层数, 1 + 对手身上触媒)`（恐惧模式 ×2），
    ///   与 `PoisonStrikePower.TriggerBlockableAsync` 逐行对应。
    /// · **手牌回合末效果**（`HasTurnEndInHandEffect`）——属性逐个反编译核对过：
    ///   · 灼伤/腐朽/凋萎/感染/毒素：`DamageVar(x, Unpowered|Move)` ⇒ 可被格挡、不吃力量；
    ///   · 霉运（`HpLossVar`）/ 呼唤（`HpLoss`）/ 悔恨（`CardsInHand`）：`Unblockable|Unpowered|Move`
    ///     ⇒ **无视格挡**；
    ///   · 疑虑/羞耻/债务：只给虚弱/脆弱或扣金币，不掉血 ⇒ 不算。
    ///   这几笔都是 `Unpowered`，所以**不会**被「为你而死」的宠物顶。
    /// </summary>
    private static List<EotHit> EndOfTurnHitsOf(Creature victim)
    {
        var hits = new List<EotHit>();
        try
        {
            // ① 中毒（只在「她的中毒改到玩家回合结束结算」时才归到这里）
            if (PoisonSettlesAtOpponentTurnEnd(victim))
            {
                var poison = victim.GetPower<MegaCrit.Sts2.Core.Models.Powers.PoisonPower>();
                if (poison != null)
                {
                    int amount = poison.Amount;
                    int iterations = Math.Min(Math.Max(0, amount), 1 + AccelerantOnOpponentsOf(victim));
                    // ★★ v0.2.1158（用户 2026-12-09）：涂毒猎的恐惧增强改成「第 6 回合的狩猎换成触媒」，
                    //   特殊效果与普通模式一致 ⇒ 这里**不再**按恐惧模式把结算次数翻倍
                    //   （否则预览会比实战多算一倍毒伤）。触媒那部分已经由
                    //   `AccelerantOnOpponentsOf(victim)` 自动算进去了。
                    for (int i = 0; i < iterations && amount > 0; i++)
                    {
                        hits.Add(new EotHit { Amount = amount, Blockable = true });
                        amount--;
                    }
                }
            }

            // ② 手里的回合末自伤牌
            var hand = victim.Player?.PlayerCombatState?.Hand?.Cards;
            if (hand != null)
            {
                int handCount = 0;
                try { handCount = hand.Count; } catch { handCount = 0; }

                foreach (var card in hand)
                {
                    if (card == null) continue;
                    bool has = false;
                    try { has = card.HasTurnEndInHandEffect; } catch { has = false; }
                    if (!has) continue;

                    string entry = string.Empty;
                    try { entry = card.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }

                    // 悔恨：按**手牌张数**失去生命（无视格挡）
                    if (string.Equals(entry, "REGRET", StringComparison.Ordinal))
                    {
                        if (handCount > 0) hits.Add(new EotHit { Amount = handCount, Blockable = false });
                        continue;
                    }

                    // 霉运 / 呼唤：`HpLossVar`（无视格挡）
                    int hpLoss = VarPreviewInt(card, "HpLoss", 0);
                    if (hpLoss > 0)
                    {
                        hits.Add(new EotHit { Amount = hpLoss, Blockable = false });
                        continue;
                    }

                    // 灼伤 / 腐朽 / 凋萎 / 感染 / 毒素：`DamageVar`（可被格挡）
                    int dmg = VarPreviewInt(card, "Damage", 0);
                    if (dmg > 0) hits.Add(new EotHit { Amount = dmg, Blockable = true });
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回合末自伤预测失败（不影响意图）: " + e.Message);
        }
        return hits;
    }

    /// <summary>
    /// 这名玩家在**自己回合结束时**会先吃到的自伤合计（中毒 + 手牌里的回合末效果）。
    /// 只给「回响斩击段数随玩家状态实时重算」的指纹用（见 `BossFrameTickPatch.RefreshIntentsIfVictimVitalsChanged`）。
    /// </summary>
    public static int EndOfTurnSelfDamageOf(Creature? victim)
    {
        if (victim == null) return 0;
        try
        {
            int total = 0;
            foreach (var hit in EndOfTurnHitsOf(victim)) total += hit.Amount;
            return total;
        }
        catch { return 0; }
    }

    /// <summary>这名玩家（＝她的对手）身上的中毒，是不是由**对手那侧的涂毒猎**改到玩家回合结束结算的。</summary>
    private static bool PoisonSettlesAtOpponentTurnEnd(Creature victim)
    {
        try
        {
            var combat = victim.CombatState;
            if (combat == null) return false;
            foreach (var other in CharacterBosses.Patches.HittableEnemiesSidePatch.UnnarrowedOpponentsOf(victim))
            {
                if (other == null) continue;
                if (other.GetPower<CharacterBosses.Powers.PoisonStrikePower>() != null) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>对手那边（＝下毒方）的触媒层数合计 —— 决定中毒在这一步结算几次。</summary>
    private static int AccelerantOnOpponentsOf(Creature victim)
    {
        int extra = 0;
        try
        {
            // ★ v0.2.1732（用户 2026-12-29）：「让触媒始终是影响所有敌方」⇒ **求和一律用不收窄的对手列表**
            //   （`GetOpponentsOf` 上挂着「只留锁定玩家」的选靶收窄，见 PoisonTriggerCountNoNarrowPatch）。
            if (victim?.CombatState == null) return 0;
            foreach (var other in CharacterBosses.Patches.HittableEnemiesSidePatch.UnnarrowedOpponentsOf(victim))
            {
                if (other == null || !other.IsAlive) continue;
                try { extra += other.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.AccelerantPower>(); }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
        return extra;
    }

    /// <summary>
    /// 「重放」：<c>CardModel.BaseReplayCount</c>（+1 = 这张牌会打出两次）。
    /// 原版结算时是 <c>GetEnchantedReplayCount() + 1</c> 次，每次再按 <c>Repeat</c> 段算命中；
    /// 早先意图只读 <c>Repeat</c> ⇒ 铸剑储君打掉剑圣后，君王之剑仍显示 1 段（用户实测要求改成 2 段）。
    /// </summary>
    private static int ReplayMultiplier(CardModel card)
    {
        try { return 1 + Math.Max(0, card.GetEnchantedReplayCount()); }
        catch { return 1; }
    }

    /// <summary>走预览通道读某个动态变量的值（前提：预览会把它算出来）。</summary>
    private static decimal PreviewVar(CardModel card, Creature? target, string key, decimal fallback)
    {
        var vars = card.DynamicVars;
        try
        {
            vars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, vars);
            if (vars.TryGetValue(key, out var v) && v != null)
            {
                decimal value = v.PreviewValue;
                if (value <= 0m) value = v.BaseValue;
                return value;
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 命中数预览失败（{card.Id.Entry}/{key}）: {e.Message}");
        }
        finally
        {
            try { vars.ClearPreview(); } catch { /* 忽略 */ }
        }
        return fallback;
    }

    /// <summary>
    /// 原版的「小数伤害 → 整数」口径：**向下取整**（对正数＝截断），不是四舍五入。
    ///
    /// 两处实证（反编译 `sts2.dll`）：
    ///   · 意图显示的 <c>AttackIntent.GetSingleDamage</c> 结尾就是 `return Math.Max(0, (int)num);`；
    ///   · 实际扣血的 <c>Creature.LoseHpInternal</c> 是 `int num = (int)Math.Clamp(amount, 0m, …);`。
    /// ⇒ 33 × 0.5 = 16.5 显示并实扣 **16**；11.5 是 **11**（用户 2026-10-27 指出，之前这里用了
    /// <c>Math.Round</c>，会在 .5 的情况下比原版多 1 点，属于我们自己的显示错误）。
    /// </summary>
    private static int FloorToInt(decimal value) => (int)Math.Floor(value);

    /// <summary>对某个目标的**单次**伤害。注意返回的是**未被力量/易伤等加成的基础值** ——
    /// 因为意图节点自己会再过一次 <c>Hook.ModifyDamage</c>（见下）。
    /// </summary>
    public static int HitDamage(CardModel card, Creature? target)
        => Math.Max(0, FloorToInt(ReadBaseDamage(card, target)));

    /// <summary>
    /// 读「未经全局钩子加成」的伤害。
    ///
    /// ⚠ 这一条是 R31 的核心修正。原版 <c>AttackIntent.GetSingleDamage</c> 的原文是：
    ///
    /// <code>
    /// decimal num = DamageCalc.Invoke();
    /// Player me = LocalContext.GetMe(owner.CombatState);
    /// if (me != null)
    ///     num = Hook.ModifyDamage(me.RunState, combatState, me.Creature, owner, DamageCalc.Invoke(),
    ///                             ValueProp.Move, null, null, ModifyDamageHookType.All, CardPreviewMode.None, out _);
    /// return Math.Max(0, (int)num);
    /// </code>
    ///
    /// 也就是说**意图节点会在我们给的数字上再跑一次力量/易伤等修正**（target = 玩家、dealer = Boss）。
    /// 早先我们把「已经加成过的 PreviewValue」喂进去 → 力量被算了两遍；激发意图那边
    /// 又因为 <c>EvokeVal</c> 自带集中、再被加一次力量，于是看起来「力量和集中都在加成」。
    ///
    /// 现在改成：喂基础值，让原版意图节点只加一次。取基础值的办法是
    /// <c>DynamicVar.UpdateCardPreview(..., runGlobalHooks: false)</c> —— 它和
    /// <c>card.UpdateDynamicVarPreview</c> 唯一的区别就是不跑 <c>Hook.ModifyDamage</c>，
    /// 但「欺凌」这类算出来的伤害照样会算完。
    /// </summary>
    /// <summary>
    /// 读某个 DynamicVar 的**升级后**数值（走和卡面预览同一条管线）。
    ///
    /// 为什么不能直接读 `BaseValue`（用户 2026-11-02：「进阶 9~10 升级预备打击，
    /// 预备打击+ 会提供 4 点临时力量而非 3 点」）：`BaseValue` 是**未套用升级**的基数，
    /// 升级值只有预览管线跑过之后才在 `PreviewValue` 里 ⇒ 规划期读 BaseValue 会少算 1。
    /// </summary>
    public static int VarPreviewInt(CardModel? card, string key, int fallback)
    {
        if (card == null) return fallback;
        var vars = card.DynamicVars;
        try
        {
            vars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, null, vars);
            foreach (var v in vars.Values)
            {
                try { v.UpdateCardPreview(card, CardPreviewMode.Normal, null, false); }
                catch { /* 单个变量算不出来就跳过 */ }
            }
            if (vars.TryGetValue(key, out var target) && target != null)
            {
                int value = (int)Math.Round((double)target.PreviewValue);
                if (value > 0) return value;
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 读变量失败（{key}）：{e.Message}");
        }
        finally
        {
            try { vars.ClearPreview(); } catch { /* 忽略 */ }
        }
        return fallback;
    }
    /// <summary>
    /// ★ v0.2.1049（用户 2026-12-04：地精小队出牌后卡牌悬空）：预览**不能再高频走原版伤害管线**。
    /// 实机日志同一秒里有几十条
    /// `CreatureCmd.GetDamageResults ← BossDamagePredictor.PreviewVar / ReadBaseDamage ← BossHandCard.TryBuildCardNode`
    /// —— UI 每重建一次就把原版命令跑一遍：既消耗 RNG（多人不同步的根因之一），
    /// 又可能和正在执行的动作链互相干扰（牌停在半空不结算）。
    /// 这里加一层**短窗口记忆**：同一张牌 + 同一目标 + 同一状态指纹，250ms 内只算一次。
    /// </summary>
    private static readonly Dictionary<string, (long At, decimal Value)> BaseDamageCache = new(StringComparer.Ordinal);

    private static string BaseDamageKey(CardModel card, Creature? target)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(card.Id.Entry).Append('|').Append(card.IsUpgraded ? '1' : '0');
            try { sb.Append('|').Append(card.Owner?.NetId ?? 0UL); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(target?.CombatId ?? 0U); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(card.Owner?.Creature?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>() ?? 0); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(target?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.VulnerablePower>() ?? 0); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(target?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.WeakPower>() ?? 0); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(target?.Block ?? 0); } catch { /* 忽略 */ }
            try { sb.Append('|').Append(target?.CurrentHp ?? 0); } catch { /* 忽略 */ }
            return sb.ToString();
        }
        catch { return string.Empty; }
    }

    private static decimal ReadBaseDamage(CardModel card, Creature? target)
    {
        var vars = card.DynamicVars;

        // 250ms 记忆：UI 重建风暴不再反复跑原版伤害管线（也不再反复吃 RNG）
        string cacheKey = BaseDamageKey(card, target);
        if (cacheKey.Length > 0)
        {
            try
            {
                lock (BaseDamageCache)
                {
                    if (BaseDamageCache.TryGetValue(cacheKey, out var hit) &&
                        Environment.TickCount64 - hit.At < 250)
                    {
                        return hit.Value;
                    }
                }
            }
            catch { /* 忽略 */ }
        }

        try
        {
            // 先走一遍完整预览，保证 CalculatedDamage / Enchantment 这些按卡牌状态算的值被填好
            vars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, vars);
            // 再把每个变量按「不跑全局钩子」重算一次 → PreviewValue 回到未加成的基础值
            foreach (var v in vars.Values)
            {
                try { v.UpdateCardPreview(card, CardPreviewMode.Normal, target, false); }
                catch { /* 单个变量算不出来就跳过 */ }
            }

            decimal best = 0m;
            foreach (var v in vars.Values)
            {
                if (!v.GetType().Name.Contains("Damage")) continue;
                if (v.PreviewValue > best) best = v.PreviewValue;
            }
            // ★★ v0.2.1549（用户 2026-12-22：「**灾厄和奥斯提的攻势怎么都没有数字？**」）：
            //   奥斯提那几张（戳击 / 重压 …）的伤害在 `OstyDamage` 里，它的 `PreviewValue` 要靠
            //   奥斯提这个生物才算得出来 —— 设置界面的悬停预览**没有生物** ⇒ 预览值恒 0 ⇒ 图上只有红剑没数字。
            //   预览值一个都算不出来时，退回各伤害变量的 **BaseValue**（= 卡面印的那个数）。
            if (best <= 0m)
            {
                foreach (var v in vars.Values)
                {
                    if (!v.GetType().Name.Contains("Damage")) continue;
                    try { if (v.BaseValue > best) best = v.BaseValue; } catch { /* 忽略 */ }
                }
            }

            if (cacheKey.Length > 0)
            {
                try
                {
                    lock (BaseDamageCache)
                    {
                        if (BaseDamageCache.Count > 512) BaseDamageCache.Clear();
                        BaseDamageCache[cacheKey] = (Environment.TickCount64, best);
                    }
                }
                catch { /* 忽略 */ }
            }
            return best;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 基础伤害失败（{card.Id.Entry}），退回变量直读: {e.Message}");
            return VarValue(card, "Damage", VarValue(card, "CalculatedDamage", 0));
        }
        finally
        {
            // 别把预览值留在卡上，卡面自己会重新算
            try { vars.ClearPreview(); } catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// 奥斯提牌（「出击」这类）的**实际**伤害。
    ///
    /// 原版这类牌用的不是 <c>DynamicVars.Damage</c>，而是 <c>CalculatedDamage</c>，它走
    /// <c>CalculatedVar.Calculate</c>：
    /// <code>
    /// GetBaseVar().BaseValue + GetExtraVar().BaseValue * multiplier(card, target)
    ///     // 出击：GetBaseVar() = CalculationBase(6，升级 +3)、GetExtraVar() = ExtraDamage(1)、
    ///     //       multiplier = 奥斯提当前生命（奥斯提不在时 0）
    /// </code>
    /// 而预览通道**算不出 multiplier**（`Calculate` 里遇到「战斗未开始 / 模版卡」时直接返回 0），
    /// 于是意图只显示基础值 —— 用户实测：显示 6、实际打 7（奥斯提 1 血）；
    /// 显示 9、实际打 17（奥斯提 8 血）。这里按同一个公式重算。
    /// </summary>
    public static int OstyScaledDamage(CardModel card)
    {
        try
        {
            var osty = card.Owner?.Osty;
            int hp = (osty != null && osty.IsAlive) ? osty.CurrentHp : 0;

            decimal calculationBase = VarValue(card, "CalculationBase", VarValue(card, "Damage", 0));
            decimal extra = VarValue(card, "ExtraDamage", 0);
            // ⚠ v0.2.1303：**钙化（CalcifyPower）不在这里加**了 —— 它由 `OstyFinalDamage` 统一加一次
            //   （奥斯提在场时原版管道自己会加，这里以前也加 ⇒ 有钙化时「出击」的预览多算一个 +4）。
            int value = FloorToInt(calculationBase + extra * hp);
            // 诊断：奥斯提伤害是"显示低于实际"的老问题（用户实测报过），把输入摊开记一行，
            // 下次不一致就能直接看出是 HP 取错还是公式不对。
            try
            {
                Logger.Log($"[CharBoss] 奥斯提伤害预览 {card.Id.Entry}: base={calculationBase} extra={extra} " +
                           $"ostyHp={hp}（钙化由 OstyFinalDamage 统一加） → {value}");
            }
            catch { /* 忽略 */ }
            if (value > 0) return value;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 奥斯提伤害重算失败（{card.Id.Entry}），退回基础值: {e.Message}");
        }
        return HitDamage(card, null);
    }

    /// <summary>
    /// 这张牌打出后会给**奥斯提加多少生命**。
    ///
    /// 「出击」（<c>Unleash</c>）的伤害 = `CalculationBase + ExtraDamage × 奥斯提当前生命`，
    /// 而 `OstyScaledDamage` 读的是**真实**当前生命 ⇒ 规划期/她的回合开始时，
    /// 这回合前面那些「召唤」还没发生，预览就会偏低。用户 2026-10-23 要求：
    /// **出击要提前算上「吞噬生命」和「灵魂」给奥斯提带来的生命**。
    ///
    /// 两类来源（都反编译确认过）：
    ///   1. **召唤牌**：`Summon` 变量（增生 3、死者苏生 20、骸骨军团 6/8 …）。
    ///      `OstyCmd.Summon`：已有奥斯提 → `CreatureCmd.GainMaxHp(osty, amount)`（最大生命与当前生命同涨）；
    ///      没有 → `SetMaxHp(osty, amount) + Heal(osty, amount)` ⇒ 生命就等于召唤值。
    ///   2. **「灵魂」× 吞噬生命**（<c>DevourLifePower</c>）：
    ///      `AfterCardPlayed`：`cardPlay.Card is Soul &amp;&amp; cardPlay.Card.Owner.Creature == Owner`
    ///      → `OstyCmd.Summon(ctx, owner, power.Amount, power)` ⇒ 每打一张灵魂 +`Amount` 生命。
    /// </summary>
    /// <summary>旧写法里可能出现的「奥斯提生命」变量名（`OstyHpGainOf` 的兜底）。</summary>
    private static readonly string[] OstyHpVarKeys = { "OstyMaxHp", "OstyHp", "OstyHealth", "OstyLife" };

    public static int OstyHpGainOf(CardModel card, Monsters.CharBossMonster? boss)
        => OstyHpGainOf(card, DevourAmountOf(boss));

    /// <summary>她身上「吞噬生命」当前的召唤值（每打一张灵魂给奥斯提加多少生命）；没有就是 0。</summary>
    public static int DevourAmountOf(Monsters.CharBossMonster? boss)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null) return 0;
            return Math.Max(0, creature.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.DevourLifePower>());
        }
        catch { return 0; }
    }

    /// <summary>
    /// 「吞噬生命」这张牌本身会给多少（= 打出去之后 `DevourLifePower` 的层数）。
    /// 规划期这张牌还没打出去、能力也还没上身，所以只能读牌面：`PowerVar&lt;DevourLifePower&gt;`
    /// 的 key 是类型名去掉 `Power`（和 `Shame` 的 `DynamicVars["Frail"]` 同一套规则），
    /// 读不到就退回「未升级 1 / 升级 2」。
    /// </summary>
    public static int DevourLifeCardAmount(CardModel card)
    {
        try
        {
            foreach (var key in new[] { "DevourLife", "DevourLifePower" })
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v > 0) return v;
            }
            bool upgraded;
            try { upgraded = card.IsUpgraded; } catch { upgraded = false; }
            return upgraded ? 2 : 1;
        }
        catch { return 1; }
    }

    /// <param name="devourAmount">「吞噬生命」当前的召唤值（打一张灵魂给奥斯提加多少生命）。</param>
    public static int OstyHpGainOf(CardModel card, int devourAmount)
    {
        try
        {
            // ① 召唤牌
            int summon = (int)Math.Round(VarValue(card, "Summon", 0m));
            if (summon > 0)
            {
                // ★ v0.2.500（用户 2026-11-08 实测被这个假数字拍死）：反编译 `Spur`（增生）——
                //   它有**两个**变量：`SummonVar(3)` + `HealVar(5)`，`OnPlay` 里先
                //   `CreatureCmd.Heal(Owner.Osty, Heal)`、再 `OstyCmd.Summon(..., Summon, ...)`。
                //   以前这里只返回 Summon ⇒ 奥斯提没满血时**治疗那部分（1~5 点）没预补**，
                //   预览偏低，等真血涨上来才追上（日志：计划只预补 7，实际涨了 12）。
                //   现在把「治疗但最多补到满血」的那部分加上。
                int extraHeal = 0;
                try
                {
                    int heal = (int)Math.Round(VarValue(card, "Heal", 0m));
                    if (heal > 0)
                    {
                        var osty = card.Owner?.Osty;
                        if (osty != null && osty.IsAlive)
                        {
                            int deficit = Math.Max(0, osty.MaxHp - osty.CurrentHp);
                            extraHeal = Math.Min(heal, deficit);
                            if (extraHeal > 0)
                            {
                                Logger.Log($"[CharBoss] 出击预补：{card.Id.Entry} 除召唤 {summon} 外还会治疗奥斯提 " +
                                           $"{heal}（当前 {osty.CurrentHp}/{osty.MaxHp} ⇒ 实际加 {extraHeal}）");
                            }
                        }
                    }
                }
                catch (Exception e) { Logger.Log("[CharBoss] 出击预补：治疗部分计算失败: " + e.Message); }
                return summon + extraHeal;
            }

            // ①b 兼容旧写法：有些牌用的是 Osty* 这类变量名
            foreach (var key in OstyHpVarKeys)
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v > 0) return v;
            }

            // ② 灵魂 + 吞噬生命
            string entry;
            try { entry = card.Id.Entry; } catch { return 0; }
            if (entry != "SOUL") return 0;

            return Math.Max(0, devourAmount);
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张牌打出后**给她加多少力量**（正数才算；减力量的牌返回 0）。
    ///
    /// 用途（用户 2026-10-23）：一层愤怒战第 7/9 回合是「**烙印**（0 费，失去1生命、消耗1张牌、
    /// **获得 1 点力量**）→ 愤怒+ → 痛击…」，烙印之后那些攻击的**伤害预览**要先把这 +1 力量算进去，
    /// 等烙印真打出去、力量到账后再按同样数量撤回（不给的话预览会偏低）。
    ///
    /// 读法：力量牌用的是 `PowerVar&lt;StrengthPower&gt;`，其 DynamicVar key 是类型名去掉 `Power`
    /// （`Brand` / `Inflame` 反编译确认都是 `new PowerVar&lt;StrengthPower&gt;(n)` ⇒ key = `Strength`）。
    /// </summary>
    /// <remarks>
    /// ★★ v0.2.1510（用户 2026-12-20：「让**永久力量**和**集中**也会影响意图状态机中的伤害 ——
    ///   原版 boss 一般战斗开始就处在循环开始，而角色 boss 分『启动』和『循环』两段 ⇒
    ///   越往后的意图伤害被低估得越严重」）：
    ///   这张牌打出后**永久**改变她多少力量（**正 = 加，负 = 减**）。
    ///
    /// 和 <see cref="StrengthGainOf"/> 的区别（那个只服务「本回合后面那几张牌」）：
    ///   · 「本回合」的**临时**力量**不算永久** —— 预备打击 <c>SetupStrike</c>（挂 `SetupStrikePower`）、
    ///     独白 <c>Monologue</c>（每打一张牌本回合 +N）；
    ///   · 给**别的玩家**的力量不算她的 —— 炽焰 <c>Blaze</c>、协同配合 <c>Coordinate</c>；
    ///   · 恶魔形态 <c>DemonForm</c> 是「以后每个回合开始 +N」⇒ 走每回合增长那条线，不在这里；
    ///   · 允许**负数**：友谊 <c>Friendship</c> 是「**失去** 2 点力量（升级后 1 点）」，
    ///     而它的变量名就叫 `Strength`（正数 2 / 1）⇒ 这里按负的算。
    /// 特殊效果带来的额外力量（万物一心 / 全息影像 / 印牌「武器库」/ 能力机「集中→力量」）照旧并进来。
    /// </remarks>
    public static int PermanentStrengthDeltaOf(CardModel card, Monsters.CharBossMonster? boss)
    {
        try
        {
            string entry = EntryOf(card);
            // ① 临时力量 / 给别人 → 不累计（本回合那部分由 `StrengthGainOf` → `InTurnStrength` 管）
            if (entry == "SETUP_STRIKE" || entry == "MONOLOGUE" || entry == "BLAZE"
                || entry == "COORDINATE" || entry == "DEMON_FORM")
                return 0;
            if (entry == "RUPTURE") return 0;      // 撕裂：力量来自「以后每次失去生命」
            // ② 友谊：变量是「要失去多少力量」（正数），效果是**减**
            if (entry == "FRIENDSHIP")
            {
                int loss = 0;
                foreach (var key in StrengthVarKeys)
                {
                    int v = (int)Math.Round(VarValue(card, key, 0m));
                    if (v > 0) { loss = v; break; }
                }
                return -Math.Max(0, loss);
            }
            // ③ 普通的「获得 N 点力量」
            foreach (var key in StrengthVarKeys)
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v != 0) return v;
            }
            // ④ 没有力量变量的：特殊效果带来的（能力机集中→力量 / 印牌「武器库」/ 事件机「一心化万」）
            //   ⚠ 每一笔都要**先看她的特殊效果真不真**：
            //     · `PrintStrengthOf` 自己会查 `ArsenalPower`；
            //     · `FocusToStrengthOf` 自己会查「故障机器人三层（能力机）」；
            //     · `DiscardReturnStrengthOf` **没有任何自查**（全息影像无条件返回 1）⇒ 这里必须自己查
            //       「事件机的一心化万」（`BossAllForOnePower`），否则能力机 T5 的「全息影像」
            //       会凭空多算 1 点力量/集中（v0.2.1513 实测：力量账 T6 本该 +5 却显示 +6）。
            int extra = PrintStrengthOf(card, boss) + FocusToStrengthOf(card, boss);
            try
            {
                if (HasOneForAll(boss))
                    extra += DiscardReturnStrengthOf(card, boss);
            }
            catch { /* 忽略 */ }
            return extra;
        }
        catch { return 0; }
    }

    /// <summary>
    /// ★ v0.2.1510：这张牌是不是「**往后每个回合开始固定 +N 力量**」的能力牌（恶魔形态）。
    /// 恶魔形态的变量名就叫 `Strength`（3，升级后 4）—— 和「立刻 +N」长得一样，
    /// 只能按 entry 认（反编译：`DemonFormPower.AfterSideTurnStart` → `PowerCmd.Apply&lt;StrengthPower&gt;(Owner, Amount, …)`）。
    /// </summary>
    public static int StrengthPerTurnOf(CardModel card)
    {
        try
        {
            if (!string.Equals(EntryOf(card), "DEMON_FORM", StringComparison.Ordinal)) return 0;
            foreach (var key in StrengthVarKeys)
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v > 0) return v;
            }
            return 3;
        }
        catch { return 0; }
    }

    public static int StrengthGainOf(CardModel card)
    {
        try
        {
            // ⚠ 「撕裂」（Rupture）的 `Strength` 变量**不是力量**，而是 `RupturePower` 的层数
            //（反编译：`PowerCmd.Apply<RupturePower>(…, DynamicVars.Strength.BaseValue, …)`）。
            //   当成 +1 力量会让它后面的攻击预览凭空多 1（用户 2026-10-28 报的偏差之一）。
            //   它真正的力量来自「以后每次失去生命」——那部分由
            //   <see cref="LosesHp"/> × 撕裂层数在 `BladesGrowth` 里记账。
            if (string.Equals(EntryOf(card), "RUPTURE", StringComparison.Ordinal)) return 0;
            // ★★ v0.2.1510：**恶魔形态**（`DemonForm`，变量也叫 `Strength`）的力量是
            //   「**她每个回合开始** +N」（`DemonFormPower.AfterSideTurnStart` → `PowerCmd.Apply<StrengthPower>`），
            //   打出去的那一回合**一点都吃不到**。以前这里按「立刻 +3」算 ⇒ 打出它的那一回合
            //   后面的牌凭空多 3 点（预览偏高）；真正该涨的后面几个回合反倒没人管（偏低）。
            //   ⇒ 这里不立刻加；「往后每回合 +N」由意图状态机图的跨回合账（`StrengthPerTurn`）负责。
            if (string.Equals(EntryOf(card), "DEMON_FORM", StringComparison.Ordinal)) return 0;

            foreach (var key in StrengthVarKeys)
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v > 0) return v;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 这张牌打出后会让**本回合后续攻击**多吃多少力量 —— <see cref="StrengthGainOf"/> 的扩展版。
    ///
    /// ★ v0.2.357（用户 2026-11-04：「伤害预览没有计算它通过把弃牌堆的牌返回手牌、由特殊效果获得的力量」）：
    ///   三层「事件机」的特殊效果「一心化万」= 万物一心每返手一张牌 ⇒ **所有单位** +1 力量。
    ///   这份力量**不在牌的任何 DynamicVar 里**（`ALL_FOR_ONE` 的卡面只有 `Damage`），
    ///   所以 `StrengthGainOf` 读不到、规划器另外硬编码了 `entry.ReturnsToHand.Length`。
    ///   但**出牌期的重算**（`RefreshPlannedIntents`）只认 `StrengthGainOf` ⇒ 她回合一开始重算，
    ///   这份预补就被抹掉了（有球 Boss 的路径尤其明显）⇒ 预览比实伤低。
    ///   这里把它并进同一个入口，规划期/重算期/撤回期三处用同一把尺子。
    /// </summary>
    public static int StrengthGainOfPlanned(CardModel card, Monsters.CharBossMonster? boss)
    {
        int gain = StrengthGainOf(card);
        // ★★ v0.2.1600（用户 2026-12-23：「黑字斩的预览没算辣翅给的临时力量」）：
        //   辣翅（LexNinja2 `SpicyChicken`）给的是 `FlexPotionPower`（**临时**力量），
        //   它的变量名不是 `Strength` / `StrengthPower` ⇒ 上面的 `StrengthGainOf` 认不出。
        //   以前只在「规划期」（`BossScriptPlanner.inTurnStrength`）单独补了一刀
        //   ⇒ 一旦走「她回合开始 / 出牌期」那两条**重算**路（它们用本函数），预补又被抹回 0，
        //   于是玩家看到的是「9×3」，实打 16×3（力量 6 + 临时 5，再 ×易伤 1.5）。
        //   现在并进这个共同入口 ⇒ 规划期 / 重算期 / 打出去后的「撤回」三处同一把尺子
        //   （撤回变准了才不会双算：辣翅真打出去之后临时力量已经在身上，预补必须撤掉）。
        gain += FlexPotionStrengthOf(card);
        // ★ v0.2.1651：「一心化万」的返手力量**只有事件机才有**（`BossAllForOnePower`）。
        //   以前这里无条件加（`StrengthGainOf` 里那道闸门漏在外层），于是状态机 / 能力机 / 电球机
        //   打一张全息影像，意图里后面的攻击也会凭空 +1（它们根本没有这条特殊效果）。
        try
        {
            if (HasOneForAll(boss))
                gain += DiscardReturnStrengthOf(card, boss);
        }
        catch { /* 忽略 */ }
        gain += PrintStrengthOf(card, boss);
        gain += FocusToStrengthOf(card, boss);   // 能力机：本回合还没打出的加集中牌 ⇒ 等量力量
        gain += PrimalForceRockStrengthOf(card, boss);   // ★ v0.2.1756 巨石战：打「巨石」自己会给 1 力量
        return gain;
    }

    /// <summary>
    /// ★★★ v0.2.1756（用户 2026-12-30：「巨石战的伤害预览似乎没有提前计算因为其特殊效果打巨石会获得的力量」）：
    /// **「原始力量」（`BossPrimalForcePower`）——她打出「巨石」（`GIANT_ROCK`）就 +1 力量（+3 覆甲）。**
    ///
    /// 这笔力量是 `BossPrimalForcePower.AfterCardPlayed` 里**异步**加的（打完那张牌才到账），
    /// 而「排在巨石后面那些牌」的意图是在这之前算的 ⇒ 预览少算了（每张已打的巨石 +1）。
    /// 这里和「烙印 / 撕裂 / 辣翅 / 手里剑」走同一把尺子：报给 `StrengthGainOfPlanned`
    /// ⇒ 规划期补上、真到账后由 `CharBossMonster.PlayOne` 按同量撤回（不会双算）。
    /// ⚠ 只有带这个特殊效果的 Boss 才算（`HasSpecialPower&lt;BossPrimalForcePower&gt;`），
    ///   别的铁甲 Boss 也打巨石，但它们没有这条效果。
    /// </summary>
    public static int PrimalForceRockStrengthOf(CardModel? card, Monsters.CharBossMonster? boss)
    {
        try
        {
            if (card == null || boss == null) return 0;
            if (!HasSpecialPower<CharacterBosses.Powers.BossPrimalForcePower>(boss)) return 0;
            string entry;
            try { entry = card.Id.Entry ?? string.Empty; } catch { return 0; }
            if (!string.Equals(entry, "GIANT_ROCK", StringComparison.Ordinal)) return 0;
            return CharacterBosses.Powers.BossPrimalForcePower.StrengthPerRock;
        }
        catch { return 0; }
    }

    /// <summary>
    /// ★ v0.2.1600：这张牌会给多少**临时力量**（`FlexPotionPower`，辣翅那种）。
    /// 读牌上的 `Power&lt;FlexPotionPower&gt;` 动态变量，两种写法都试（原为 `BossScriptPlanner` 私有，挪过来共用）。
    /// </summary>
    public static int FlexPotionStrengthOf(CardModel? card)
    {
        try
        {
            if (card == null) return 0;
            foreach (var n in new[] { "FlexPotionPower", "FlexPotion" })
            {
                if (card.DynamicVars.TryGetValue(n, out var v) && v != null)
                    return Math.Max(0, v.IntValue);
            }
        }
        catch { /* 读不到就当 0 */ }
        return 0;
    }

    /// <summary>
    /// **「印牌」带来的回合内加力量**（用户 2026-11-16「印牌观」：
    /// 「记得让回合内的加力量提前被伤害预览计算（这比如第6、7回合）」）。
    ///
    /// 「改造现实」/「欺瞒现实」会各印一张牌，而她身上挂着本体牌「武器库」
    /// （`ArsenalPower`：**每生成一张牌 +N 力量**）⇒ 这两张牌后面**同回合**的攻击
    /// （第 6 / 7 回合的「惩恶+」）必须按加过力量的数值预览。
    /// 走的是和「万物一心 / 全息影像」同一条通道（规划期的「预补力量」）。
    /// </summary>
    /// <summary>
    /// **能力机的「集中 → 力量」**（用户 2026-11-22：「寒流的伤害预览不会计算热修复带来的集中增加带来的力量增加；
    /// 这个伤害预览的修复只适用于能力机」）。她的特殊效果让获得集中时同步获得等量力量，而预览只读牌面写的力量
    /// （`StrengthGainOf`）⇒ 本回合还没打出去的「热修复」（+2）、「碎片整理」（+1）对后面「寒流」的加成被漏掉。
    /// ⚠ 只对 `DEFECT_BOSS` 第三幕（能力机）生效，其它 Boss 一行不变。
    /// </summary>
    private static int FocusToStrengthOf(CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null || boss == null) return 0;
        try
        {
            // ★★ v0.2.1652（用户 2026-12-26：「状态机里的第四回合和它实际的第四回合不一样（散射炮的伤害）」）：
            //   以前这里判 `Def.Key == "DEFECT_BOSS" && ActIndex == 2`，可三层那三套故障设计
            //   （能力机 / 事件机 / **状态机**）**共用同一个 Def.Key**（变体只换剧本与特殊效果）⇒
            //   状态机也被当成能力机：T5「热修复」的 +2 集中被算成 +2 力量 ⇒ T6 起每张攻击凭空高 2 点
            //   （实测图里 T6 污秽攻击 7×3，实战 5×3）。只有**特殊效果是「力量与集中恒等」**
            //   （`DeviationPower`）的那一套才算 —— 和别处一样走 `SpecialPowerForAct`（变体感知）。
            if (!HasSpecialPower<CharacterBosses.Powers.DeviationPower>(boss)) return 0;
            int delta = FocusDeltaOf(card);
            return delta > 0 ? delta : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// ★★ v0.2.1652：她**这一场**是不是带着「一心化万」（<c>BossAllForOnePower</c>，事件机的特殊效果）。
    /// 判定走 `SpecialPowerForAct`（变体感知，预览里没有生物也能答）+ 身上的真 power 兜底。
    /// 同一幕的三套故障设计共用 `Def.Key` ⇒ **不能**靠 Key 区分（v0.2.1651 用的是身上的 power，
    /// 预览里没生物会漏 ⇒ 统一挪到这里）。
    /// </summary>
    internal static bool HasOneForAll(Monsters.CharBossMonster? boss)
        => HasSpecialPower<CharacterBosses.Powers.BossAllForOnePower>(boss);

    /// <summary>她这一场的特殊效果 Power 是不是 <typeparamref name="TPower"/>（变体感知 + 身上的真 power 兜底）。</summary>
    internal static bool HasSpecialPower<TPower>(Monsters.CharBossMonster? boss) where TPower : MegaCrit.Sts2.Core.Models.PowerModel
    {
        try
        {
            if (boss == null) return false;
            if (boss.Def?.SpecialPowerForAct(boss.ActIndex) == typeof(TPower)) return true;
        }
        catch { /* Def 拿不到就往下看身上的 power */ }
        try { return boss?.Creature?.GetPower<TPower>() != null; }
        catch { return false; }        // 预览里 `Creature` 会抛异常
    }

    private static int PrintStrengthOf(CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null || boss == null) return 0;
        try
        {
            string entry = EntryOf(card);
            if (entry.IndexOf("CARVE_REALITY", StringComparison.Ordinal) < 0 &&
                entry.IndexOf("DECEIVE_REALITY", StringComparison.Ordinal) < 0) return 0;
            var arsenal = boss.Creature?.GetPower<MegaCrit.Sts2.Core.Models.Powers.ArsenalPower>();
            return arsenal != null ? (int)Math.Round((double)arsenal.Amount) : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张牌会让「一心化万」给所有单位加多少力量
    /// （= 它会把几张牌从**弃牌堆**搬回手牌）。
    ///
    /// ★ v0.2.359（用户 2026-11-04：「特殊效果一心化万会在本回合提供的力量好像还是没被提前计算」）：
    ///   以前只算了「万物一心」那 2 张（`ReturnsToHand`），漏了**全息影像** ——
    ///   它同样会从弃牌堆捞 1 张 ⇒ 同样触发 +1 力量。第 7 回合的剧本正是
    ///   `疯狂科学 → 全息影像 → 冰之长枪 → 双重释放`，所以那两张的攻击预览一直少 1 点。
    ///   （全息影像的**搬运本身**已经被 `Patches/HologramNoReturnPatch` 拦掉，但力量照给。）
    /// </summary>
    public static int DiscardReturnStrengthOf(CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null) return 0;
        try
        {
            string entry = EntryOf(card);
            if (string.Equals(entry, "ALL_FOR_ONE", StringComparison.Ordinal))
                return AllForOneReturnCount(card, boss);
            if (string.Equals(entry, "HOLOGRAM", StringComparison.Ordinal))
                return 1;      // 全息影像：从弃牌堆捞 1 张
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>「万物一心」在**这一回合的剧本**里点名要返手几张牌（= 给所有单位几点力量）。</summary>
    public static int AllForOneReturnCount(CardModel? card, Monsters.CharBossMonster? boss)
    {
        if (card == null || boss == null) return 0;
        try
        {
            var entry = BossScriptRunner.FindEntry(boss, card);
            return entry?.ReturnsToHand?.Length ?? 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 这张牌会不会让**自己**失去生命（`HpLoss` 变量 &gt; 0）：血墙 / 御血术 / 突破 / 烙印…
    /// 反编译确认这几张都是「**先**扣自己的血、**再**打伤害」⇒ 撕裂带来的力量连**它自己**那一下也算得上。
    /// </summary>
    public static bool LosesHp(CardModel card)
    {
        try { return VarValue(card, "HpLoss", 0m) > 0m; }
        catch { return false; }
    }

    /// <summary>
    /// 「撕裂」这张牌会给几层 `RupturePower`（层数 = 每次失去生命涨多少力量）。
    /// 反编译：`new PowerVar&lt;StrengthPower&gt;(1m)` 但 apply 的是 `RupturePower`，取升级后的牌面值。
    /// ⚠ key 两个都要试（`PowerVar&lt;StrengthPower&gt;` 的默认名在 0.111.0 上是 `StrengthPower`，
    ///   早期版本是 `Strength`）—— 只试一个的话规划期会读到 0，肌肉记忆里的「撕裂+ = 2 力量」就丢了。
    /// </summary>
    public static int RuptureAmountOf(CardModel card)
    {
        try
        {
            if (!string.Equals(EntryOf(card), "RUPTURE", StringComparison.Ordinal)) return 0;
            foreach (var key in RuptureVarKeys)
            {
                int v = (int)Math.Round(VarValue(card, key, 0m));
                if (v > 0) return v;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>`PowerVar&lt;StrengthPower&gt;` 可能落成的 key：新旧版本不同，全试一遍。</summary>
    private static readonly string[] RuptureVarKeys = { "Strength", "StrengthPower", "Rupture", "RupturePower" };

    /// <summary>牌的安全 entry（读不到返回空串）。</summary>
    public static string EntryOf(CardModel? card)
    {
        try { return card?.Id.Entry ?? string.Empty; }
        catch { return string.Empty; }
    }

    /// <summary>力量变量可能的名字（`PowerVar&lt;StrengthPower&gt;` 的 key）。</summary>
    private static readonly string[] StrengthVarKeys = { "Strength", "StrengthPower" };

    /// <summary>
    /// 这张牌会给**集中**带来多少变化（正数 = 本回合获得，负数 = 本回合失去）；没有这类变量返回 0。
    ///
    /// 用途：手牌栏那条「本回合充能球被动会造成的伤害」——球的 `PassiveVal` 含集中，
    /// 而本回合**还没打出去**的「热修复」（+2 集中本回合）/「超能光束」（−3 集中本回合）
    /// 会改变回合结束那一刻的被动伤害（用户 2026-10-24 实测：第 3 回合预告 8，实际 12，
    /// 差的正是热修复那 2 点 × 2 个闪电球）。
    ///
    /// ⚠ **正负不能看变量值**：热修复和超能光束的变量都是 `PowerVar&lt;FocusPower&gt;(正数)`，
    /// 真正加减集中由它们施加的 `TemporaryFocusPower` 子类决定
    /// （`HotfixPower` = 增益 +2，`HyperbeamFocusDownPower` = 减益 −3）⇒ 减集中这张按 entry 认。
    /// </summary>
    public static int FocusDeltaOf(CardModel card)
    {
        int amount = RawFocusVarOf(card);
        if (amount <= 0) return 0;

        string entry = SafeEntryOf(card);
        if (entry == "HYPERBEAM") return -amount;   // 超能光束：本回合失去 amount 点集中
        return amount;                              // 热修复 / 碎片整理这类：本回合或永久获得
    }

    /// <summary>
    /// 同 <see cref="FocusDeltaOf(CardModel)"/>，但**认得「同步」**：它没有固定的集中变量，
    /// 效果是「每有一种不同的充能球，本回合 +1 集中」⇒ 要按她当前球堆里的**球种类数**算。
    ///
    /// 用户 2026-11-07：「没有计算同步带来的临时集中对充能球被动的增幅」。
    /// </summary>
    public static int FocusDeltaOf(CardModel card, MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState? pcs)
    {
        int plain = FocusDeltaOf(card);
        if (plain != 0) return plain;

        string entry = SafeEntryOf(card);
        if (entry != "SYNCHRONIZE") return 0;

        try
        {
            if (pcs == null) return 0;
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var orb in pcs.OrbQueue.Orbs)
            {
                if (orb == null) continue;
                string id;
                try { id = orb.Id.Entry; } catch { continue; }
                kinds.Add(id);
            }
            // ★ v0.2.473（用户 2026-11-07：「进阶 9～10 时同步是升级的」）：
            //   反编译 `Synchronize`：`CalculatedFocus` 的乘数是「不同球种类数」，
            //   `OnUpgrade` 里 `CalculationExtra.UpgradeValueBy(1)` ⇒ 升级后**每种球 2 点集中**。
            int perKind = 1;
            try { if (card.IsUpgraded) perKind = 2; } catch { perKind = 1; }
            return kinds.Count * perKind;
        }
        catch { return 0; }
    }
    /// <summary>牌面上「集中」那个变量的数值（不分正负）。</summary>
    private static int RawFocusVarOf(CardModel card)
    {
        try
        {
            foreach (var v in card.DynamicVars.Values)
            {
                if (v == null) continue;
                var type = v.GetType();
                if (!type.IsGenericType) continue;
                if (type.GetGenericTypeDefinition() != typeof(PowerVar<>)) continue;
                if (type.GetGenericArguments()[0] != typeof(MegaCrit.Sts2.Core.Models.Powers.FocusPower)) continue;
                return Math.Abs((int)Math.Round((double)v.BaseValue));
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>这张牌有没有某个动态变量（判断要不要走奥斯提公式）。</summary>
    public static bool HasVar(CardModel card, string key)
    {
        try
        {
            return card.DynamicVars.TryGetValue(key, out var v) && v != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// 「精确切击」（<c>PreciseCut</c>）打出那一刻的真实伤害。
    ///
    /// 原版反编译（`PreciseCut.CanonicalVars`）：
    /// <code>
    /// new CalculationBaseVar(13m),
    /// new ExtraDamageVar(2m),
    /// new CalculatedDamageVar(ValueProp.Move).WithMultiplier((card, _) =&gt; {
    ///     int num = Hand.Cards.Count;
    ///     if (card 自己在手牌里) num--;          // ⇒ num = 手牌里的**其他**牌数
    ///     return -num;                            // ⇒ 伤害 = 13 + 2 × (−num) = 13 − 2×num
    /// })
    /// </code>
    /// 所以「这张牌打多少」完全取决于**打出那一刻**的手牌数 —— 而意图是在玩家回合一次算死的，
    /// 那时手牌还是满的 ⇒ 意图一直显示得很低（用户 2026-10-26 要求按真实手牌数提前算）。
    /// </summary>
    /// <param name="handCountAtPlay">打出这张牌时**手里一共有几张牌**（含它自己）。</param>
    public static int PreciseCutDamage(CardModel card, int handCountAtPlay)
    {
        try
        {
            decimal baseVar = VarValue(card, "CalculationBase", 13m);
            decimal extra = VarValue(card, "ExtraDamage", 2m);
            int others = Math.Max(0, handCountAtPlay - 1);
            int value = FloorToInt(baseVar - extra * others);
            return Math.Max(0, value);
        }
        catch { return Math.Max(0, FloorToInt(VarValue(card, "CalculatedDamage", 0m))); }
    }

    /// <summary>
    /// 这张牌是否有伤害（用于决定要不要显示攻势意图）。
    /// 只看**基础**伤害就够了：加成只会在基础值为 0 时仍然为 0（力量再高也救不了 0 伤牌）。
    /// </summary>
    public static bool DealsDamage(CardModel card) => HitDamage(card, null) > 0;

    /// <summary>
    /// 「铭记死亡」（<c>MementoMori</c>）打出那一刻的真实伤害。
    ///
    /// 原版反编译（`MementoMori.CanonicalVars`）：
    /// <code>
    /// new CalculationBaseVar(9m),          // 升级 +2
    /// new ExtraDamageVar(4m),              // 升级 +1
    /// new CalculatedDamageVar(Move).WithMultiplier((card, _) =&gt;
    ///     History.OfType&lt;CardDiscardedEntry&gt;().Count(e =&gt; e.HappenedThisTurn(...) &amp;&amp; e.Actor == card.Owner.Creature))
    /// </code>
    /// 也就是**伤害 = 9 + 4 × 本回合她已丢弃的张数**（升级后 11 + 5 × N）。
    ///
    /// 为什么不能靠预览通道：意图是在**玩家回合**一次算死的，那时她一张牌都还没弃 ⇒ 倍率恒为 0，
    /// 于是「第 6 回合弃了 2 张、实际 17」而意图只显示 9。现在由 <c>BladesGrowth</c> 沿计划
    /// 累加「本回合会弃几张」传进来（一层「奇巧猎」的第 5/6 回合都吃这个）。
    /// </summary>
    /// <param name="discardsThisTurn">打出这张牌之前，她本回合已经（将会）丢弃的张数。</param>
    public static int MementoMoriDamage(CardModel card, int discardsThisTurn)
    {
#if STS2_111
        // ★ 2026-11-13（0.113.0 重做）：3 费、奇巧、固定 19(23) 点，「每弃一张 +4」整段删掉了
        //   （反编译新 `MementoMori.CanonicalVars` 只有一个 `DamageVar(19m, ValueProp.Move)`）
        //   ⇒ 直接读牌面伤害即可，`discardsThisTurn` 不再参与。
        try { return Math.Max(0, FloorToInt(VarValue(card, "Damage", 19m))); }
        catch { return 19; }
#else
        try
        {
            decimal baseVar = VarValue(card, "CalculationBase", 9m);
            decimal extra = VarValue(card, "ExtraDamage", 4m);
            int value = FloorToInt(baseVar + extra * Math.Max(0, discardsThisTurn));
            return Math.Max(0, value);
        }
        catch { return Math.Max(0, FloorToInt(VarValue(card, "CalculatedDamage", 0m))); }
#endif
    }

    // ───────────────────── 观者「姿态」倍率（愤怒 ×2 / 神格 ×3）─────────────────────

    /// <summary>姿态补差日志计数器。</summary>
    private static int StanceFixLogs;

    /// <summary>
    /// 把「这张牌打出时的姿态」补到**过完伤害管道**的结果上：<c>值 × 计划倍率 ÷ 此刻倍率</c>。
    ///
    /// ★ v0.2.697（用户 2026-11-16 截图：「打击 6+金刚杵=7，打完暴怒再打它还是 7，你改了个寂寞」）：
    ///   前几版都在**渲染时**想办法找「计划倍率」（先按卡实例查字典 → 再按 `boss.Plan` 现推），
    ///   而那两个来源在玩家回合里都可能拿不到（重规划会换牌实例、`Plan` 也可能已经清掉）
    ///   ⇒ 一律退回「此刻姿态」，于是永远显示没翻倍的 7。
    ///   现在改成**在造意图那一刻**就把倍率烤进意图对象（`BossIntentBuilder.StanceBake` ⇒
    ///   `LiveSingle/LiveMulti/LiveDelegateSingleAttackIntent` 构造时读走），渲染时只做一次换算：
    ///   管道值（已含「此刻」那一档）× 烤进来的计划倍率 ÷ 此刻倍率。
    ///
    /// · 管道里的姿态倍率来自 `Hook.ModifyDamageInternal` 的 stance 监听者
    ///   （反编译 `Watcher.Code.Stances.WrathStance`：`dealer == Owner.Creature ⇒ 2m`）
    ///   ⇒ 火焰值里已经乘过一次，绝不能整份再乘一遍；
    /// · 只在「计划倍率 &gt; 此刻倍率」时才动手（她此刻已经在愤怒 ⇒ 管道已经乘过，绝不双份）；
    /// · 乘在**最终值**上，不是牌面值：「打击 6 + 力量 8」在愤怒里必须是 (6+8)×2 = 28。
    /// </summary>
    internal static int ScaleToPlannedStance(CardModel? card, Creature? dealer, int value, int bakedPlanned)
    {
        if (value <= 0) return value;
        // ★ 2026-12-13 哨兵：-1 = 「这张牌的数值**已经含了最终倍率**，别再按姿态缩放」。
        //   目前只给「灭除之刃」用 —— 用户截图实证：卡面 45、我们显示 135（=45×3），
        //   因为它自己的计算型伤害已经把神格 ×3 算进去了，再乘一遍就是 9 倍。
        if (bakedPlanned == -1) return value;
        try
        {
            int now = Math.Max(1, BossIntentBuilder.StanceMultiplierOf(dealer));
            int planned = bakedPlanned > 1
                ? bakedPlanned
                : BossIntentBuilder.PlannedStanceAt(dealer, card);
            planned = Math.Max(1, planned);
            // ★ v0.2.701：两个方向都补（`计划 < 此刻` 说明这张牌是在**退出姿态之后**打的，
            //   比如「不惧妖邪」把她带进平静之后的那张打击 —— 以前只在 `计划 > 此刻` 时动手，
            //   那种情况就原样显示成翻倍的数字）。相等时一律不动手。
            if (planned == now) return value;

            int scaled = (int)Math.Floor((double)value * planned / Math.Max(1, now));
            if (StanceFixLogs++ < 24)
            {
                string entry = card != null ? SafeEntryOf(card) : "(无卡)";
                Logger.Log($"[CharBoss] 姿态倍率（意图层）：{entry} 管道值 {value}" +
                           $" × 计划 {planned} ÷ 此刻 {now} ⇒ {scaled}");
            }
            return scaled;
        }
        catch { return value; }
    }

    /// <summary>
    /// 把「牌面伤害」过一遍**原版伤害管道** <c>Hook.ModifyDamage</c>，得到最终每段伤害。
    ///
    /// 为什么必须走它（用户 2026-10-23 根除骨截图：玩家用崩坠「哀嚎」减了她 11 点力量，
    /// 意图还是显示 10×4，应该 0×4）：
    ///   · Raw 意图（<see cref="RawAttackIntent"/> / <see cref="RawMultiAttackIntent"/>）
    ///     **不吃**意图节点自己的 <c>Hook.ModifyDamage</c>，所以以前在 <c>BossIntentBuilder</c> 里
    ///     手算「牌面值 + `StrengthPower` 层数」；
    ///   · 手算只看得见**原版力量**。崩坠「哀嚎」（`Collector...CursedWail`）挂的是
    ///     `CursedWailPower : TemporaryDebuffPowerWrapper&lt;CursedWail, StrengthPower&gt;`
    ///     （「本回合失去 N 点力量」），`StrengthPower` 的层数根本不变 ⇒ 手算永远是 0。
    /// 原版 <c>AttackIntent.GetSingleDamage</c> 的做法就是拿基础值跑
    /// <c>Hook.ModifyDamage(..., ModifyDamageHookType.All, ...)</c>，于是**所有** power
    /// （原版的、别的 mod 的、永久的、临时的）的 ModifyDamageAdditive/Multiplicative 都会算进来。
    /// 这里照抄同一套：dealer = 出牌的生物（她），target = 被打的那位玩家。
    /// </summary>
    public static int FinalDamage(CardModel card, int baseDamage, Creature? target)
        => FinalDamageFor(card?.Owner?.Creature, card, baseDamage, target);

    /// <summary>
    /// ★★ v0.2.1599：允许**牌面基数为 0** 也照跑整条管道（默认的 <see cref="FinalDamage"/> 会直接返回 0）。
    /// 只为厨忍的「暗魂影术·黑字斩」开：它的 `CanonicalVars` 是 `DamageVar(0)` + `NinjutsuVar(3)`，
    /// 每段真实伤害就只有「0 + 力量）那一部分 ⇒ 不让管道跑，预览永远是 0。
    /// </summary>
    public static int FinalDamage(CardModel card, int baseDamage, Creature? target, bool allowZeroBase)
        => FinalDamageFor(card?.Owner?.Creature, card, baseDamage, target, allowZeroBase);

    /// <summary>
    /// 同上，但**显式指定 dealer / cardSource**（可以没有 cardSource）。
    ///
    /// 用途：小刀那一路（`BossIntentBuilder.ShivDamagePerHit`）既要吃她的力量/虚弱、也要吃**目标易伤**，
    /// 而它手上不一定有个真的小刀卡实例（`combat.CreateCard&lt;Shiv&gt;()` 可能拿不到）
    /// —— 那就没法再走 `FinalDamage(card, …)` 那条「dealer 从 card.Owner 推」的路。
    ///
    /// ★ v0.2.365（用户 2026-11-04：「玩家有易伤，刀刃之舞应该显示 6×3 而非 4×3」）：
    ///   以前小刀只要拿不到卡实例就**直接返回牌面值**（4）⇒ 易伤、力量、虚弱全丢。
    /// </summary>
    public static int FinalDamageFor(Creature? dealer, CardModel? cardSource, int baseDamage, Creature? target,
                                     bool allowZeroBase = false)
    {
        // ★★ v0.2.1599：`allowZeroBase` 见上面 `FinalDamage(…, allowZeroBase)` 的说明（黑字斩的牌面就是 0）。
        if (baseDamage <= 0 && !allowZeroBase) return 0;
        try
        {
            var combat = dealer?.CombatState ?? target?.CombatState ?? cardSource?.Owner?.Creature?.CombatState;
            if (dealer == null || combat == null) return baseDamage;

            var run = combat.RunState;
            if (run == null) return baseDamage;

            // 意图的目标是「本机玩家」；拿不到就退回本机玩家，再拿不到就当打她自己（只为把力量算进来）
            var victim = target
                         ?? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature
                         ?? dealer;

            decimal value = CharacterBosses.Core.GameCompat.ModifyDamage(run, combat, victim, dealer, baseDamage,
                ValueProp.Move, cardSource,
                ModifyDamageHookType.All, CardPreviewMode.None, out _);

            // ★★ v0.2.1401（用户 2026-12-18：「伽马伽马刀 显示 37 实际 40」）：
            //   **「本回合还没到账的加伤」必须加在易伤倍率之前** —— 否则它不会被易伤放大，
            //   而真打出去那一下是「(牌面 + 力量) × 易伤」。
            //   实证（日志 12:55:43 / 12:55:49）：神力大耶稣把力量 7 → 14，
            //   ① 预览那一次是 `(13 + 7) × 1.5 = 30`，再 `+ 7`（我们补的「翻倍多出来的力量」）= **37**；
            //   ② 打完翻倍后重算是 `(13 + 14) × 1.5 = 40.5 → 40` = 实际伤害。
            //   现在把这一笔并进 `ModifyDamage` 之前的加法里（见下面 `NinjaPreviewBonus.Additive`）。
            try
            {
                int pendingAdd = CharacterBosses.Core.NinjaPreviewBonus.Additive(dealer, cardSource, victim);
                if (pendingAdd > 0) value += pendingAdd;
            }
            catch { /* 纯预览 */ }

            // ★ v0.2.1002（用户 2026-11-28：「让施加易伤意图后的后续 boss 的攻击考虑新施加的易伤」）：
            //   原版管道只知道「现在」的能力状态 ⇒ 同一个敌方回合里排在前面的 Boss 待会儿先挂上的易伤
            //   它看不见，于是后面那记群攻的预览偏低（养手骨第 4 回合「击掌」群体易伤 + 巨石战「彼岸咆哮」群攻）。
            //   这里在**没取整之前**乘上前瞻倍率（1.0 / 1.5 / 摧残时 2.0），详见 Core.VulnerableLookahead。
            try { value *= CharacterBosses.Core.VulnerableLookahead.MultiplierFor(dealer, victim, cardSource); }
            catch { /* 前瞻失败绝不影响原数字 */ }

            // ★★ v0.2.1652（用户 2026-12-26：「散射炮前一回合固定疑虑，把这个虚弱算上」）：
            //   图里推演的「她这一回合带着虚弱」（上一回合结束时还留在手里的「疑虑」给的 1 层）⇒ ×0.75。
            //   她此刻真带着虚弱时原版管道已经乘过了 ⇒ `WeakLookahead` 一律返回 1.0，绝不双算。
            try { value *= CharacterBosses.Core.WeakLookahead.MultiplierFor(dealer, victim, cardSource); }
            catch { /* 前瞻失败绝不影响原数字 */ }

            // ★★ v0.2.1354（用户 2026-12-17，刀忍三条预览 —— 上一版加在 `BossIntentBuilder.ViewDamage` 里，
            //   但**单段攻击意图走的是 `LiveSingleAttackIntent` → 这里**，根本不经过那里 ⇒ 岚刀/磨刀都没生效）：
            //   ① 磨刀我杀他去 → 计划里排在前面的、会给 `BladePowerUp` 的牌，给刀系忍术加伤害；
            //   ② 一字切（或同类）先施加的[易伤] → 目标现在没有易伤时 ×1.5。
            try { value = CharacterBosses.Core.NinjaPreviewBonus.Apply(dealer, cardSource, value, victim); }
            catch { /* 算不出来就按原样 */ }

            int result = Math.Max(0, FloorToInt(value));

            string entry = cardSource != null ? SafeEntryOf(cardSource) : "(无卡源)";
            if (result != baseDamage && LogDamagePipeline(cardSource, baseDamage, result))
            {
                // 把「到底是谁在改这个数字」摊开记一行 —— 以后再有「预览和实伤不一致」的报告，
                // 一眼就能看出是虚弱(×0.75)、摧残(DEBILITATE：虚弱/易伤效果翻倍 ⇒ ×0.5)、
                // 还是易伤(×1.5)/力量在起作用（用户 2026-10-27 的彗星 33→16 就是 虚弱+摧残）。
                Logger.Log($"[CharBoss] 意图伤害管道 {entry}: 牌面 {baseDamage} → {result}" +
                           $"（力量={StrengthOf(dealer)}，她虚弱={PowerOf(dealer, "WEAK_POWER")}" +
                           (SimulatedSelfWeak > 0 ? $"/图推演{SimulatedSelfWeak}" : string.Empty) + "，" +
                           $"她摧残={PowerOf(dealer, "DEBILITATE_POWER")}，" +
                           $"目标易伤={PowerOf(victim, "VULNERABLE_POWER")}，目标={SafeName(victim)}）");
            }
            return result;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 意图伤害管道失败: {e.Message}");
            return baseDamage;
        }
    }

    /// <summary>
    /// **「附加伤害行」的预览数字**（群蛇形态 / 烟囱 / 开信刀 / 灰烬 …）。
    ///
    /// ★★ v0.2.812（用户 2026-11-19：「有的伤害的伤害预览不会因玩家的无实体把伤害降低至 1（如群蛇形态）」）：
    ///   这些行是 `RawAttackIntent`（不吃原版伤害管道，只画图）⇒ **「无实体」那类上限不会自己生效**，
    ///   玩家身上有无实体时预览还显示 4 / 5 / 8，实际只掉 1。
    ///   这里补跑 Cap 阶段，目标取「被这只 Boss 锁定的那位玩家」（随机攻击在跟踪锁定下也只打他）；
    ///   拿不到锁定关系时 `CapDamage` 会退回本地玩家。
    /// </summary>
    public static int ExtraRowDamage(CardModel? card, int amount)
    {
        if (amount <= 0) return 0;
        try
        {
            // ★ v0.2.1019（用户 2026-11-30：「方外人（The Outsider）在旁观时，boss 的攻击伤害预览确实是 0，
            //   但无来源伤害（群蛇形态、充能球等）仍然显示原数值」）：
            //   这些「群攻 / 无来源」行是我们自己算的，不经过原版 `ModifyDamageMultiplicative`，
            //   而旁观（`OutsiderBystanderPower`）恰好就是靠那个钩子把真实伤害归零的
            //   ⇒ 真实伤害是 0、预览还写着原数字。这里按「本地玩家是否处于旁观」统一清零：
            //   所有走 ExtraRowDamage 的行（群蛇形态 / 黑洞 / 速行者 / 卡戎之灰 / 遗忘之魂 / 速射弓 / 烟囱…）
            //   一次全对上，不用一行行改。
            if (Core.OutsiderCompat.LocalPlayerIsBystander()) return 0;

            MegaCrit.Sts2.Core.Entities.Creatures.Creature? victim = null;
            try
            {
                if (card?.Owner?.Creature?.Monster is Monsters.CharBossMonster boss)
                    victim = Core.BossLockOn.TargetFor(boss)?.Creature;
            }
            catch { victim = null; }
            if (card == null) return amount;
            return CapDamage(card, amount, victim);
        }
        catch { return amount; }
    }

    /// <summary>
    /// **只跑原版伤害管道的「上限」阶段**（<c>ModifyDamageHookType.Cap</c>），也就是
    /// <c>min(牌面/已估算的每段伤害, 所有 ModifyDamageCap)</c>。
    ///
    /// 为什么单独有这个函数（用户 2026-10-24 截图：玩家身上有「无实体」，奥斯提牌的攻击仍显示 17）：
    ///   · 奥斯提的牌（戳击 / 重压 / 出击 / 骨碎片）在我们这里走 **Raw 意图**，
    ///     Raw 意图**不吃**原版意图节点那句 <c>Hook.ModifyDamage</c>（见 <see cref="FinalDamage"/> 的注释），
    ///     所以任何「上限」都不会自己生效；
    ///   · 反编译 <c>IntangiblePower</c>（无实体）：
    ///     <code>
    ///     public override decimal ModifyDamageCap(target, props, dealer, cardSource, cardPlay)
    ///         => target != Owner ? decimal.MaxValue : 1m;        // 打到她自己身上 → 1
    ///     public override decimal ModifyHpLostAfterOsty(target, amount, props, dealer, cardSource)
    ///         => target != Owner || amount &lt; 1m ? amount : 1m;     // 奥斯提出手的那条路也是 1
    ///     </code>
    ///     —— 也就是「无实体」下奥斯提的每段攻击真实只有 1 点，预览必须也是 1；
    ///   · **只跑 Cap 阶段**是有意的：Additive/Multiplicative 我们不跑，因为
    ///     钙化（<c>CalcifyPower</c>）已经由 <see cref="BossIntentBuilder"/> 手工加过一次，
    ///     再跑一遍加法就会高估（奥斯提牌也不吃她的力量）。
    /// </summary>
    public static int CapDamage(CardModel card, int baseDamage, Creature? target)
    {
        if (baseDamage <= 0) return 0;
        try
        {
            var dealer = card.Owner?.Creature;
            var combat = dealer?.CombatState ?? target?.CombatState;
            var run = combat?.RunState;
            if (combat == null || run == null) return baseDamage;

            var victim = target
                         ?? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature
                         ?? dealer;

            decimal value = CharacterBosses.Core.GameCompat.ModifyDamage(run, combat, victim, dealer, baseDamage,
                ValueProp.Move, card,
                ModifyDamageHookType.Cap, CardPreviewMode.None, out _);
            int result = Math.Max(0, FloorToInt(value));

            if (result != baseDamage && _capLogs < 20)
            {
                _capLogs++;
                Logger.Log($"[CharBoss] 意图伤害上限 {SafeEntryOf(card)}: {baseDamage} → {result}" +
                           $"（目标={SafeName(victim)}，例如无实体=1）");
            }
            return result;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 意图伤害上限失败（{SafeEntryOf(card)}）: {e.Message}");
            return baseDamage;
        }
    }

    /// <summary>
    /// **奥斯提的牌**（戳击 / 重压 / 出击 / 击掌 …）打出那一刻的真实每段伤害。
    ///
    /// ★ v0.2.362（用户 2026-11-04：「出击…没有计算易伤或致死性（伤害被大幅低估了）」）：
    ///   这批牌走 `<c>AttackIntent.Raw</c>`，**完全不经过** <c>Hook.ModifyDamage</c>
    ///   ⇒ 目标身上的**易伤 ×1.5** 以前一点都没算（以前只跑 <see cref="CapDamage"/> 的 Cap 阶段，
    ///   那只是为了「无实体 = 1」）。
    ///
    /// 做法：把原版伤害管道**整条**跑一遍，但把 **dealer 换成奥斯提本人**
    /// （<c>card.Owner.Osty</c>；⚠ 没有随从时现在传 **null**，绝不再退回她自己 —— 见方法里 v0.2.1303 那段）——
    ///   · 目标侧的修正（易伤、摧残、无实体上限…）照常生效；
    ///   · 她自己的力量 / 虚弱 / 致死性**不会**误加进来（那些 power 都挂在**她**身上，
    ///     而它们的 `ModifyDamageMultiplicative` 判的是 `dealer == Owner`）；
    ///   · `cardSource` 传 **null** ⇒ 「一心化万」这类按牌判定的增伤不会重复加，
    ///     致死性也不会在这里被乘第二次（它由 `BossIntentBuilder` 按「本回合第一张攻击牌」手工乘一次）。
    /// </summary>
    public static int OstyFinalDamage(CardModel card, int baseDamage, Creature? target, int lethalityPct = 0)
    {
        if (baseDamage <= 0) return 0;
        try
        {
            // ★★ v0.2.1303（用户 2026-12-16 截图：「戳击的伤害预览会错误的因为亡灵契约师失去力量而降低」）：
            //   以前这里是 `card.Owner?.Osty ?? card.Owner?.Creature` —— 奥斯提**不在场**时（她自己的
            //   第一只奥斯提是到她第 1 个回合开始才召唤的，所以玩家回合里 `Osty` 恒为 null）就退化成
            //   「出手者 = 她自己」⇒ 她的 **力量**（那一局是 −8）被算进奥斯提的攻击里 ⇒ 戳击 6 → **0**。
            //   奥斯提的攻击永远不吃她的力量/虚弱（那是另一只生物，原版 `StrengthPower.ModifyDamageAdditive`
            //   正是按 `dealer == Owner` 判的）。现在没有奥斯提就传 **null**（= 没有出手者）：
            //     · 目标侧的易伤 / 无实体上限（`ModifyDamageHookType.All` 含 Cap）/ 别的 mod 的通用修正照样生效；
            //     · 她自己的力量、虚弱一个都不进来。
            //   （原版实战里 `Poke.OnPlay` 也是 `Osty.CheckMissingWithAnim` ⇒ 没有奥斯提根本不打。）
            var dealer = card.Owner?.Osty;
            var combat = dealer?.CombatState ?? target?.CombatState ?? card.Owner?.Creature?.CombatState;
            var run = combat?.RunState;
            if (combat == null || run == null) return baseDamage;

            var victim = target
                         ?? MegaCrit.Sts2.Core.Context.LocalContext.GetMe(combat)?.Creature
                         ?? card.Owner?.Creature;
            if (victim == null) return baseDamage;

            // ★★ v0.2.1303 **钙化（CalcifyPower）+4 只加一次**：
            //   原版 `CalcifyPower.ModifyDamageAdditive` 的条件是「dealer 是奥斯提 **且** 那只奥斯提的主人
            //   就是挂这层 power 的人」⇒ 奥斯提在场时**管道自己会加**；而 `BossIntentBuilder` 里那段
            //   `+ CalcifyAdd(card)`（v0.2.362 为了「Raw 意图不吃管道」补的）就在同一条链上又加了一遍
            //   ⇒ 她身上有钙化时，奥斯提牌的预览会**多算一个钙化**（6+4 显示成 14）。
            //   现在：奥斯提在场 ⇒ 只信管道；奥斯提不在场（dealer 传 null，管道加不了）⇒ 这里补一次，
            //   因为真出手时她每回合开始都会召唤一只（`BossOsty.Update`），钙化是加在奥斯提的攻击上的。
            decimal baseWithCalcify = baseDamage;
            int manualCalcify = 0;
            if (dealer == null)
            {
                manualCalcify = CalcifyOf(card);
                baseWithCalcify += manualCalcify;
            }

            decimal value = CharacterBosses.Core.GameCompat.ModifyDamage(run, combat, victim, dealer!, baseWithCalcify,
                ValueProp.Move, null,
                ModifyDamageHookType.All, CardPreviewMode.None, out _);
            // ★★ v0.2.1519（用户 2026-12-20：「第四回合没有算」的后续 —— 养手骨 T6 出击+ 算成 34 而不是 38）：
            //   「致死性」（`LethalityPower`）= 乘法增伤（每回合第一张攻击牌 +N%），而
            //   「钙化」（`CalcifyPower`）= 加法增伤。原版管道是**先加法、再乘法** ⇒
            //   `(牌面 + 钙化) × 1.75`。以前我们在 `BossIntentBuilder` 的 `fromOsty` 那一支
            //   **提前**把 `damage` 乘掉（那时钙化还没加上）⇒ 成了 `牌面 × 1.75 + 钙化`
            //   （实测 16×1.75=28 + 6 = **34**，应为 (16+6)×1.75 = 38.5 → **38**）。
            //   现在把致死性挪到这条管道的**最后一步**（和真实结算同序），而且只取整一次。
            if (lethalityPct > 0) value = value * (100 + lethalityPct) / 100m;
            int result = Math.Max(0, FloorToInt(value));

            if ((result != baseWithCalcify || manualCalcify > 0) && _ostyLogs++ < 30)
            {
                Logger.Log($"[CharBoss] 奥斯提牌伤害管道 {SafeEntryOf(card)}: 牌面 {baseWithCalcify}" +
                           $"（含补上的钙化 {manualCalcify}） → {result}" +
                           $"（出手者={(dealer == null ? "无（奥斯提不在场）" : SafeName(dealer))}，" +
                           $"目标易伤={PowerOf(victim, "VULNERABLE_POWER")}，目标={SafeName(victim)}）");
            }
            return result;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 奥斯提牌伤害管道失败（{SafeEntryOf(card)}）: {e.Message}");
            return baseDamage;
        }
    }

    /// <summary>上限日志条数（意图每帧重算，别刷屏）。</summary>
    private static int _capLogs;

    /// <summary>奥斯提牌伤害管道日志条数。</summary>
    private static int _ostyLogs;

    /// <summary>
    /// 已经打过的「牌名 + 从多少变成多少」。意图**每帧都会重算**，所以不能每次都打；
    /// 但也不能像以前那样给一个**全局 40 行**的硬上限 —— 一场战斗前面某个牌（ASTRAL_PULSE）
    /// 就能把额度烧光，后面真正要查的牌（王者之拳 / 万向斩）一行都不剩
    /// （2026-11-04 排查「预览和实伤对不上」时就卡在这里：日志里查不到那两张牌显示了多少）。
    /// 现在按「牌名 + 数值变化」去重：同一种变化只打一次，组合数很少，不会刷屏也不会被谁耗光。
    /// </summary>
    private static readonly HashSet<string> PipelineLogs = new(StringComparer.Ordinal);

    /// <summary>这条日志只在「算出来的和牌面不一样」时才问一句；同一种变化只打一次。</summary>
    private static bool LogDamagePipeline(CardModel? card, int from, int to)
    {
        try
        {
            string entry = card != null ? SafeEntryOf(card) : "(无卡源)";
            return PipelineLogs.Add(entry + ":" + from + "→" + to);
        }
        catch { return false; }
    }

    private static int StrengthOf(Creature dealer)
    {
        try { return dealer.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.StrengthPower>(); }
        catch { return 0; }
    }

    /// <summary>
    /// 她身上的「钙化」（<c>CalcifyPower</c>：奥斯提的攻击额外造成 N 点伤害）层数。
    /// 原版 `CalcifyPower.ModifyDamageAdditive` 只在 dealer 是奥斯提时才生效 ⇒ 奥斯提不在场时
    /// 管道加不到，由 <see cref="OstyFinalDamage"/> 补一次（别再在调用方加，那样奥斯提在场时会算两遍）。
    /// </summary>
    /// <summary>钙化（<c>CalcifyPower</c>）层数 —— 给「卡面预览」那条路也要用，所以是 public。</summary>
    public static int OstyCalcifyBonus(CardModel? card) => CalcifyOf(card);

    /// <summary>
    /// ★★ v0.2.1444（用户全局规则：「要算**增强自己伤害的能力牌**…比如…**钙化**…」；
    ///   清单第 13 条：「根除骨 / 养手骨 开了**钙化**后奥斯提攻击牌伤害没增加」）：
    ///   意图状态机图是一口气把**所有回合**都算出来的，而「钙化」是前几回合才打出的能力牌 ——
    ///   图建在第 1 回合时她身上还没有这层 Power ⇒ 后面所有奥斯提牌都少了 +N。
    ///   这里留一个「推演值」：只由 `IntentGraphCompat` 在图里设置（算完立刻清 0），
    ///   平时是 0 ⇒ 不影响任何实战预览。
    /// </summary>
    internal static int VirtualCalcifyBonus;

    /// <summary>
    /// ★★ v0.2.1652（用户 2026-12-26：「状态机里的第四回合和它实际的第四回合不一样（散射炮的伤害）」
    ///   +「散射炮前一回合固定疑虑，把这个虚弱算上」）：
    ///   **图里推演的「她这一回合带着几层虚弱」**（只由 `IntentGraphCompat.ComputeTurnBuffs` 按剧本推出来、
    ///   `Aggregate` 每一格设进来，用完清 0；平时是 0 ⇒ 不影响任何实战预览）。
    ///
    /// 为什么需要：剧本里的「疑虑」（`Doubt`，Unplayable 诅咒）**打不出去** ⇒ 回合结束时还在手里 ⇒
    ///   原版 `Doubt.OnTurnEndInHand` 给她自己挂 1 层虚弱（`SkipNextDurationTick = true`，
    ///   这一层会撑过本次回合末结算）⇒ **下一回合**她的攻击每段 ×0.75
    ///   （实测 T4 散射炮：牌面 8 → 6，`她虚弱=1`）。而图是提前把后面几个回合一起算的，
    ///   那时她身上还没有这层虚弱 ⇒ 图里还是 8。判定与倍率见 `Core.WeakLookahead`。
    /// </summary>
    internal static int SimulatedSelfWeak;

    private static int CalcifyOf(CardModel? card)
    {
        try
        {
            int live = card?.Owner?.Creature?
                .GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.CalcifyPower>() ?? 0;
            return Math.Max(live, VirtualCalcifyBonus);
        }
        catch { return 0; }
    }

    /// <summary>按 entry 读某个 power 的层数（诊断日志用；读不到就 0）。</summary>
    private static int PowerOf(Creature? creature, string entry)
    {
        if (creature == null) return 0;
        try
        {
            var powers = creature.Powers;
            if (powers == null) return 0;
            foreach (var power in powers)
            {
                if (power == null) continue;
                string id;
                try { id = power.Id.Entry; } catch { continue; }
                if (id != entry) continue;
                try { return power.Amount; } catch { return 0; }
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static string SafeName(Creature? creature)
    {
        try { return creature?.Name ?? "?"; }
        catch { return "?"; }
    }

    private static string SafeEntryOf(CardModel card)
    {
        try { return card.Id.Entry; } catch { return "?"; }
    }

    private static decimal VarValue(CardModel card, string key, decimal fallback)
    {
        try
        {
            if (card.DynamicVars.TryGetValue(key, out var v) && v != null) return v.BaseValue;
        }
        catch { /* 忽略 */ }
        return fallback;
    }

    /// <summary>
    /// 「金斧」（`GoldAxe`）的真实伤害 —— **直接照反编译的公式算**，不信牌面上的缓存值。
    ///
    /// 反编译（`MegaCrit.Sts2.Core.Models.Cards.GoldAxe.CanonicalVars`）：
    /// <code>
    /// new CalculationBaseVar(0),
    /// new ExtraDamageVar(1),
    /// new CalculatedDamageVar(ValueProp.Move).WithMultiplier(
    ///     (card, _) =&gt; CombatManager.Instance.History.CardPlaysFinished.Count())
    /// </code>
    /// 也就是「（Base + Extra）× **本场战斗已打完的牌数**」= 每张牌 1 点，而且是**全场**的牌
    /// （玩家打的、她的、消耗牌堆里每回合复燃的「轰击」全都算）。
    ///
    /// 为什么要自己数（用户 2026-11-05：「金斧的预览还是偏低，是不是没考虑他的轰击？或者力量？」）：
    ///   意图是在**玩家回合开始**算的，那时玩家这回合的牌一张都还没打 ⇒ 牌面缓存值天然偏低；
    ///   而意图节点是**每帧**问一次数字的，所以这里必须现场读历史，
    ///   玩家打一张它就该涨一点，否则永远追不上实际值。
    /// </summary>
    /// <param name="pendingPlays">本回合**排在她这张牌前面、还没打出去**的牌数（由调用方算）。</param>
    public static int GoldAxeDamage(CardModel card, int pendingPlays)
    {
        int finished = 0;
        try { finished = CountOurBossPlays(); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 金斧：读战斗历史失败（退回牌面值）: " + e.Message);
            return Math.Max(0, HitDamage(card, null));
        }

        // 每张牌 1 点（Base 0 + Extra 1）；万一哪天原版改了数值，这里也跟着走。
        int perCard = (int)Math.Round(VarValue(card, "ExtraDamage", 1m) + VarValue(card, "CalculationBase", 0m));
        if (perCard <= 0) perCard = 1;

        return Math.Max(0, finished + Math.Max(0, pendingPlays)) * perCard;
    }

    /// <summary>
    /// 数「**我们这一方**打完了多少张牌」—— `CardPlaysFinished` 里 `Actor` 是**我们自己的 Boss**（影子玩家）的那些。
    ///
    /// ★ v0.2.517（用户 2026-11-09）：
    ///   · 「bug：轰击储的金斧把玩家出牌也算上了」⇒ 玩家出的牌**不算**；
    ///   · 「让多人时其它 boss 出牌能正常加成金斧的伤害」⇒ **其它角色 Boss 出的牌要算**。
    ///   所以判据是 `Actor.Monster is CharBossMonster`（她的、联机时伙伴 Boss 的都算；
    ///   真人玩家、仆从/宠物都不算）。原版是 `CardPlaysFinished.Count()`（全场都算）。
    /// </summary>
    /// <summary>★ v0.2.1547：预览用覆盖（-1 = 不覆盖，照旧数战斗历史）。见 <see cref="CountOurBossPlays"/>。</summary>
    internal static int PreviewBossPlaysOverride = -1;

    internal static int CountOurBossPlays()
    {
        // ★★ v0.2.1547（用户 2026-12-22 截图：「**轰击储金斧伤害不显示**」）：
        //   设置界面的悬停预览没有战斗历史（`CardPlaysFinished` 是空的）⇒ 金斧这种
        //   `CalculatedDamageVar(倍率 = 已打完的牌数)` 的伤害恒为 0 ⇒ 图上只有一个光秃秃的红剑。
        //   预览那条路会按剧本把「到这张牌为止她打完了多少张牌」推出来塞进这里。
        //   战斗里一律是 -1（照旧数真实历史）。
        if (PreviewBossPlaysOverride >= 0) return PreviewBossPlaysOverride;
        int n = 0;
        try
        {
            foreach (var e in MegaCrit.Sts2.Core.Combat.CombatManager.Instance.History.CardPlaysFinished)
            {
                if (e == null) continue;
                try { if (e.Actor?.Monster is CharacterBosses.Monsters.CharBossMonster) n++; }
                catch { /* 单条读不到就跳过 */ }
            }
        }
        catch { /* 拿不到历史 */ }
        return n;
    }

    private static readonly Func<CardModel, Creature?, decimal> OurBossPlaysOnlyMultiplier
        = (card, _) => CountOurBossPlays();

    private static System.Reflection.FieldInfo? _multiplierField;
    private static bool _multiplierSearched;
    private static bool _goldAxeLogged;

    /// <summary>
    /// 把这一张「金斧」的**倍率函数**换成「只数我们一方（她自己 + 联机时的伙伴 Boss）打完的牌」。
    ///
    /// 反编译依据：`CalculatedVar.WithMultiplier(Func&lt;CardModel, Creature?, decimal&gt;)` 把回调存进
    /// 私有字段 `_multiplierCalc`；`CalculatedDamageVar` 在预览/结算时都调它
    /// （`IsInProgress` 才调，否则 0）。所以只要把**这一张实例**的回调换掉，
    /// 卡面数字、意图预览、真正打出去的伤害三者就同时变成「只数她的牌」。
    /// ⚠ 只改我们自己造的这张卡实例（`BuildHand` 里每回合新建）⇒ 玩家的金斧一个字都不动。
    /// </summary>
    internal static void MakeGoldAxeCountOwnerOnly(CardModel? card)
    {
        try
        {
            if (card == null) return;
            if (!_multiplierSearched)
            {
                _multiplierSearched = true;
                _multiplierField = typeof(MegaCrit.Sts2.Core.Localization.DynamicVars.CalculatedVar)
                    .GetField("_multiplierCalc", System.Reflection.BindingFlags.Instance
                                                | System.Reflection.BindingFlags.NonPublic);
                if (_multiplierField == null)
                    Logger.Log("[CharBoss] 金斧：读不到 CalculatedVar._multiplierCalc（预览仍按我们的算法，卡面沿用原版全场计数）");
            }
            if (_multiplierField == null) return;
            if (!card.DynamicVars.TryGetValue("CalculatedDamage", out var dmg) || dmg == null) return;
            _multiplierField.SetValue(dmg, OurBossPlaysOnlyMultiplier);
            if (!_goldAxeLogged)
            {
                _goldAxeLogged = true;
                Logger.Log("[CharBoss] 金斧：倍率改成「只数我们一方（她和联机伙伴）打完的牌」");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 金斧倍率改写失败（退回原版全场计数）: " + e.Message);
        }
    }
}