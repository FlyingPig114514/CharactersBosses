using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **蕾忍 Boss 的伤害预览补正**（用户 2026-12-17 第二轮订正）。
///
/// 上一版把这两条塞在 `BossIntentBuilder.ViewDamage` 里，**但单段攻击意图不走那条路** ——
/// 它走 `LiveSingleAttackIntent` → `BossDamagePredictor.FinalDamage` ⇒ 岚刀（4 点）与磨刀我杀他去（9 点）
/// 的预览一个都没变（用户实测「并没有修好」）。现在统一挂到 **`FinalDamageFor` 这个共同漏斗**上，
/// 单段 / 多段 / 群攻三条路都会经过它。
///
/// 两条补正：
/// <list type="number">
///   <item><b>磨刀我杀他去**（`LEX_NINJA2_CARD_SHARPEN_TO_KILL`）→ 刀系忍术加成**：它给自己上
///         `BladePowerUp`（2 点，升级 3）。意图是玩家回合算的，那时它还没打出去 ⇒ 按她 `Plan` 里
///         排在这张牌前面的那一张补上（她已经真的有那层 power 时不补，避免双份）。</item>
///   <item><b>一字切 → 岚刀的[易伤]**：岚刀是在一字切之后才生成并打出的。目标**现在**没有易伤、
///         而计划里前面有一张会施加易伤的牌 ⇒ ×1.5（目标原本就有易伤 ⇒ 不乘，管道已经算过）。</item>
/// </list>
/// 纯数值预览，判据都是同步状态（她自己的 `Plan` 与敌人身上的 power）。
/// </summary>
internal static class NinjaPreviewBonus
{
    private const string EntryLanBlade = "LEX_NINJA2_CARD_LAN_BLADE";
    private const string EntrySharp = "LEX_NINJA2_CARD_SHARPEN_TO_KILL";

    /// <summary>
    /// ★ v0.2.1408：**现在是不是她自己的回合**（她的格挡已经清过了）。
    /// 判据两条，任一成立即算：`CombatState.CurrentSide == Enemy`，或她正处在出手窗口
    /// （`HittableEnemiesSidePatch.BossActingDepth &gt; 0`，我们自己的翻侧计数，覆盖「她正在出牌」那一段）。
    /// 拿不准时按「玩家回合」处理（宁可不把那份要清空的格挡算进去）。
    /// </summary>
    private static bool HerTurnNow(Creature? owner)
    {
        try
        {
            if (Patches.HittableEnemiesSidePatch.BossActingDepth > 0) return true;
            var side = owner?.CombatState?.CurrentSide;
            return side.HasValue && side.Value == MegaCrit.Sts2.Core.Combat.CombatSide.Enemy;
        }
        catch { return false; }
    }

    private static int _blockPartsLogs;
    private static string _blockPartsKey = string.Empty;
    private static int _blockPartsLogs2;
    private static string _blockPartsKey2 = string.Empty;

    /// <summary>她此刻身上 `MummyPower` 的层数（没有就 0）—— 只给诊断行用。</summary>
    private static int CurrentMummyPower(Creature? owner)
    {
        try
        {
            if (owner == null) return 0;
            foreach (var p in owner.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "MummyPower") continue;
                return (int)Math.Round((double)p.Amount);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>罗汉手基数四段拆分（每只 Boss 每回合只打一行）。</summary>
    private static void LogBlockParts(CardModel? card, Creature? owner, int plannedAdd, bool herTurn,
                                      bool barricade, int totalSoFar)
    {
        try
        {
            if (card == null || owner == null) return;
            string entry = card.Id?.Entry ?? string.Empty;
            if (entry != "LEX_NINJA2_CARD_MONK_HAND") return;
            int block = 0;
            try { block = (int)Math.Max(0, owner.Block); } catch { block = 0; }
            int turn = 0;
            try { turn = (owner.Monster as CharBossMonster)?.TurnNumber ?? 0; } catch { turn = 0; }
            string key = owner.GetHashCode() + "@" + turn;
            if (string.Equals(key, _blockPartsKey, StringComparison.Ordinal)) return;
            if (_blockPartsLogs++ > 40) return;
            _blockPartsKey = key;
            Logger.Log($"[CharBoss] 罗汉手基数：计划先给 {plannedAdd} + 此刻格挡 {block}" +
                       $"（{(herTurn ? "她回合内，计入" : "玩家回合，回合开始会清空 ⇒ 不计入")}" +
                       $"{(barricade ? "；有壁垒 ⇒ 计入" : string.Empty)}）+ 忍术/木乃伊 = 合计 {totalSoFar}");
        }
        catch { /* 纯诊断 */ }
    }
    /// <summary>神力大耶稣（`PowerJesus`）：把她的**所有正面效果与蕾克拉翻倍**（力量、敏捷…都 ×2）。</summary>
    private const string EntryPowerJesus = "LEX_NINJA2_CARD_POWER_JESUS";

    /// <summary>刀系忍术（吃 `BladePowerUp` 的那些牌）。</summary>
    private static bool IsBladeCard(string entry)
        => entry == EntryLanBlade
           || entry == "LEX_NINJA2_CARD_LAN_BLADE_CUTTING"
           || entry == "LEX_NINJA2_CARD_SHARPEN_TO_KILL"
           || entry == "LEX_NINJA2_CARD_BLADE_DEFENCE";

    /// <summary>会施加[易伤]的牌（蕾忍的 + 她牌库里那几张原版牌）。</summary>
    private static bool AppliesVulnerable(string entry)
        => entry == "LEX_NINJA2_CARD_YI_CUT"
           || entry == "LEX_NINJA2_CARD_SHADE_CROSS_SLASH"
           || entry == "LEX_NINJA2_CARD_GAMMA_BLADE"
           || entry == "LEX_NINJA2_CARD_GAMMA_BLAST"
           || entry == "SHOCKWAVE" || entry == "BREAK" || entry == "SQUASH" || entry == "METEOR_SHOWER";

    /// <summary>
    /// **还没到账的「加法」加伤**（在易伤倍率**之前**加进 `Hook.ModifyDamage` 的结果里）。
    ///
    /// 现在只有一条：**神力大耶稣**（`POWER_JESUS`）在本回合计划里排在前面 ⇒
    /// 它把「你的每种正面效果」翻倍 ⇒ 她当前的力量 S 会变 2S ⇒ 这张攻击牌多打 S 那一下。
    /// 实证（v0.2.1401）：力量 7 → 翻倍 14，`(13+7)×1.5 + 7 = 37`（错）／`(13+14)×1.5 = 40`（对）。
    /// </summary>
    internal static int Additive(Creature? dealer, CardModel? cardSource, Creature? victim)
    {
        try
        {
            if (cardSource == null) return 0;
            var boss = dealer?.Monster as CharBossMonster;
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return 0;
            string entry = string.Empty;
            try { entry = cardSource.Id.Entry; } catch { entry = string.Empty; }
            if (string.IsNullOrEmpty(entry) || entry == EntryPowerJesus) return 0;
            return PendingStrengthDoubling(boss, cardSource);
        }
        catch { return 0; }
    }

    /// <summary>
    /// **罗汉手（`MONK_HAND`）打出那一刻的格挡值**（= 它的伤害牌面），每帧重算用。
    ///
    /// ★★ v0.2.1408（用户 2026-12-18：「罗汉手的伤害预览仍不正确，因为其似乎考虑的是其当前拥有的格挡
    /// 而不是打出时的格挡」）—— **她的格挡在「她自己回合开始」那一刻会被清空**，所以：
    /// <list type="number">
    ///   <item>**玩家回合里**她身上那点格挡是「上一回合留下来的」，她出手时早没了 ⇒ **不算**；</item>
    ///   <item>**她自己回合里**（已经清过、正在出牌）此刻的格挡 = 本回合到账的那几笔 ⇒ **算**；</item>
    ///   <item>例外：带**壁垒**（`BarricadePower`）时格挡不清空 ⇒ 任何时候都算（和全身撞击那条口径一致）。</item>
    /// </list>
    /// 另外三项照旧：
    /// <list type="bullet">
    ///   <item>计划里排在它**前面**的牌会先给的格挡（`plannedAdd`，规划期算好的冻结值）；</item>
    ///   <item>忍术付得起（蕾克拉 ≥ 忍术费用）时那笔忍术格挡 —— 卡面 `Block` **+ 敏捷**；</item>
    ///   <item>「啊木乃伊啊木乃伊」的能力（`MummyPower`）：**花蕾克拉时**给 `MummyPower.Amount` 点格挡 ——
    ///         忍术触发就会花 1 点蕾克拉 ⇒ 这笔在这张牌结算前到账。</item>
    /// </list>
    /// 日志实证（2026-12-18 手忍第 2 回合，`效果追踪 BLK` 逐笔）：
    /// 回合开始**先清成 0** → 啊木乃伊 +7 = 7 →（花蕾克拉 木乃伊）+4 = 11 →（忍术 6+敏捷 1）+7 = 18
    /// ⇒ 实际伤害 = 18 + 力量 1 = **19**；而玩家回合里她身上还挂着上一回合的 18 点
    /// （`闪亮口红：她第 3 回合的格挡还没清 ⇒ 预览先补 1 点力量（当前格挡 18）` 那一行就是它）——
    /// 旧预览把它算进去了，所以数字偏高。
    /// </summary>
    internal static int LiveBlockBase(CardModel? card, Creature? owner, int plannedAdd)
    {
        try
        {
            int total = Math.Max(0, plannedAdd);
            bool barricade = false;
            try { barricade = owner?.GetPower<MegaCrit.Sts2.Core.Models.Powers.BarricadePower>() != null; } catch { barricade = false; }
            bool herTurn = HerTurnNow(owner);
            if (owner != null && (herTurn || barricade)) total += Math.Max(0, owner.Block);
            // ★★ v0.2.1522（用户 2026-12-20：「罗汉手的伤害预测被过分低估，似乎是没有考虑**沙壁**给予的格挡」）：
            //   沙壁（蕾忍模组 `SandWall`，反编译 `AfterPlayerTurnStart`）——
            //     `if (player == Owner.Player) CreatureCmd.GainBlock(owner, Amount, …)`：**她自己回合开始**
            //     按层数拿一笔格挡（然后才衰减）。
            //   玩家回合里的预览：她此刻的格挡会在她回合开始**清空**（`herTurn == false` ⇒ 上面那条不算），
            //   所以那一笔没人算 ⇒ 罗汉手的伤害（= 出手那一刻的格挡）被少算一大截。
            //   ⚠ 她**自己回合里**不能再加：那笔已经真实到账、就在 `owner.Block` 里（否则双计）。
            if (!herTurn)
            {
                int sand = 0;
                try { sand = Powers.SandSabiPower.SandWallAmount(owner); } catch { sand = 0; }
                if (sand > 0) total += sand;
            }
            // 诊断：每只 Boss 每回合各打一行四段拆分，下次数字对不上一眼能看出少算了哪一项
            try { LogBlockParts(card, owner, plannedAdd, herTurn, barricade, total); } catch { /* 纯诊断 */ }

            // 忍术付得起吗（每帧读蕾克拉）
            var player = card?.Owner ?? owner?.Player;
            int ninjutsuCost = 0;
            try { ninjutsuCost = NinjaKela.NinjutsuCost(card); } catch { ninjutsuCost = 0; }
            bool canNinjutsu = false;
            if (ninjutsuCost > 0 && player != null)
            {
                int kela = NinjaKela.ReadKela(player);
                canNinjutsu = kela >= ninjutsuCost;
            }
            if (canNinjutsu)
            {
                int mummyAdded = 0;
                int blockVar = 0;
                try
                {
                    if (card != null && card.DynamicVars.TryGetValue("Block", out var v) && v != null)
                        blockVar = (int)Math.Round(v.BaseValue);
                }
                catch { blockVar = 0; }
                if (blockVar <= 0) blockVar = 6;                 // 罗汉手 的兜底（未升级 6 / 升级 9）
                int dex = 0;
                try { dex = Math.Max(0, (int)owner?.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.DexterityPower>()); }
                catch { dex = 0; }
                total += blockVar + dex;

                // 木乃伊（啊木乃伊的能力）：花蕾克拉时给格挡 ⇒ 忍术这一花就会到账
                // ★★ v0.2.1420（用户 2026-12-18：「罗汉手的伤害预览被低估了 4」）：
                //   预览是在**玩家回合**里算的，那时「啊木乃伊啊木乃伊」**还没打出去** ⇒ 她身上
                //   根本还没有 `MummyPower` ⇒ 这一段恒为 0 ⇒ 正好少 4 点（`MummyPower` 的基数就是 4）。
                //   现在：此刻没有就按**计划里排在这张牌前面**的那张去补（同一套 `boss.Plan` 口径，
                //   和 `PendingStrengthDoubling` / `PendingVulnerable` 一致）。
                try
                {
                    int mummy = 0;
                    if (owner != null)
                    {
                        foreach (var p in owner.Powers)
                        {
                            if (p == null) continue;
                            if (p.GetType().Name != "MummyPower") continue;
                            mummy = (int)Math.Round((double)p.Amount);
                            break;
                        }
                    }
                    if (mummy <= 0) mummy = PendingMummyBlock(card, owner);
                    if (mummy > 0) { total += mummy; mummyAdded = mummy; }
                }
                catch { /* 忽略 */ }
                // 诊断：忍术 / 木乃伊各自加了多少（每只 Boss 每回合一行）
                try
                {
                    string ce = card?.Id?.Entry ?? string.Empty;
                    if (ce == "LEX_NINJA2_CARD_MONK_HAND")
                    {
                        int turn = (owner?.Monster as CharBossMonster)?.TurnNumber ?? 0;
                        string key = "sum:" + (owner?.GetHashCode() ?? 0) + "@" + turn;
                        if (!string.Equals(key, _blockPartsKey2, StringComparison.Ordinal) && _blockPartsLogs2++ < 40)
                        {
                            _blockPartsKey2 = key;
                            Logger.Log($"[CharBoss] 罗汉手预览合计 {total}：计划先给 {plannedAdd} " +
                                       $"+ 忍术 {blockVar}+敏捷 {dex} + 木乃伊 {mummyAdded}" +
                                       $"（她此刻 MummyPower = {CurrentMummyPower(owner)}）");
                        }
                    }
                }
                catch { /* 纯诊断 */ }
            }
            return Math.Max(0, total);
        }
        catch { return Math.Max(0, plannedAdd); }
    }

    internal static decimal Apply(Creature? dealer, CardModel? cardSource, decimal value, Creature? victim)
    {
        try
        {
            if (value <= 0m || cardSource == null) return value;
            var boss = dealer?.Monster as CharBossMonster;
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return value;

            string entry = string.Empty;
            try { entry = cardSource.Id.Entry; } catch { entry = string.Empty; }
            if (string.IsNullOrEmpty(entry)) return value;

            // ① 磨刀我杀他去 → 刀系忍术加成
            if (IsBladeCard(entry) && entry != EntrySharp)
            {
                int add = PendingBladeUp(boss, cardSource);
                if (add > 0) value += add;
            }

            // ② 前面那张牌的[易伤]（目标身上原本没有才乘）
            if (victim != null && PendingVulnerable(boss, cardSource))
            {
                bool has = false;
                try { has = BossDamagePredictor.HasVulnerable(victim); } catch { has = false; }
                if (!has) value *= 1.5m;
            }

            // ③ 神力大耶稣的「力量翻倍」那一下**不在这里**加 —— 它是一笔**加法**，
            //   必须在易伤倍率**之前**加（见 `Additive`）；以前加在这里 ⇒ 少了易伤的 1.5 倍
            //   （用户 2026-12-18：「伽马伽马刀 显示 37 实际 40」）。
        }
        catch { /* 纯预览 */ }
        return value;
    }

    private static int PendingBladeUp(CharBossMonster boss, CardModel card)
    {
        try
        {
            var creature = boss.Creature;
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == "BladePowerUp") return 0;   // 已上身：管道会算
            }
            var plan = boss.Plan;
            if (plan == null) return 0;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) return 0;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (e != EntrySharp) continue;
                int amt = 0;
                try
                {
                    var v = planned.DynamicVars;
                    if (v != null)
                    {
                        foreach (var kv in v)
                        {
                            if (kv.Key == null || kv.Key.IndexOf("BladePowerUp", StringComparison.Ordinal) < 0) continue;
                            amt = (int)kv.Value.BaseValue;
                            break;
                        }
                    }
                }
                catch { amt = 0; }
                return amt > 0 ? amt : 2;
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    /// <summary>
    /// 计划里排在这张牌**前面**的「神力大耶稣」会把她的力量翻倍 ⇒ 这张牌多打「她当前力量」那一下。
    ///
    /// 判据都是同步状态：`boss.Plan`（本回合的出牌计划）+ 她身上此刻的 `StrengthPower`。
    /// 注意：**已经打出去之后**（力量真的翻倍了）就不再补 —— 那时 `Plan` 里不再有它，管道自己会算。
    /// </summary>
    private static int PendingStrengthDoubling(CharBossMonster boss, CardModel card)
    {
        try
        {
            var plan = boss.Plan;
            if (plan == null) return 0;
            bool pending = false;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) break;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (e == EntryPowerJesus) { pending = true; break; }
            }
            if (!pending) return 0;

            decimal strength = 0m;
            var creature = boss.Creature;
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "StrengthPower") continue;
                try { strength = p.Amount; } catch { strength = 0m; }
                break;
            }
            return strength > 0m ? (int)strength : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 计划里排在这张牌**前面**的「啊木乃伊啊木乃伊」（`MummyMummy`）会给的 `MummyPower` 层数。
    ///
    /// v0.2.1420：罗汉手的预览是在**玩家回合**算的 —— 那时那张能力牌还没打出去、`MummyPower`
    /// 还没上身 ⇒ `LiveBlockBase` 里读「她此刻的 MummyPower」恒为 0 ⇒ 预览正好少 4 点
    /// （`MummyPower` 的基数 = 4，用户实测「被低估了 4」）。这里按 `boss.Plan` 把还没到账的那一笔补上；
    /// 已经打出去之后 `Plan` 里不再有它、而她身上已经有 `MummyPower` ⇒ 两条路径互斥，不会双算。
    /// </summary>
    private static int PendingMummyBlock(CardModel? card, Creature? owner)
    {
        try
        {
            var boss = owner?.Monster as CharBossMonster;
            var plan = boss?.Plan;
            if (plan == null || card == null) return 0;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) break;         // 只看排在它前面的
                string e = string.Empty;
                try { e = planned.Id.Entry ?? string.Empty; } catch { e = string.Empty; }
                if (e.IndexOf("MUMMY_MUMMY", StringComparison.Ordinal) < 0) continue;

                int amt = 0;
                try
                {
                    var dv = planned.DynamicVars;
                    if (dv != null)
                    {
                        foreach (var kv in dv)
                        {
                            if (kv.Key == null || kv.Key.IndexOf("Mummy", StringComparison.Ordinal) < 0) continue;
                            amt = (int)kv.Value.BaseValue;
                            break;
                        }
                    }
                }
                catch { amt = 0; }
                return amt > 0 ? amt : 4;                          // 卡面读不到就按原版基数 4
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }

    private static bool PendingVulnerable(CharBossMonster boss, CardModel card)
    {
        try
        {
            var plan = boss.Plan;
            if (plan == null) return false;
            foreach (var play in plan)
            {
                var planned = play?.Card;
                if (planned == null) continue;
                if (ReferenceEquals(planned, card)) return false;
                string e = string.Empty;
                try { e = planned.Id.Entry; } catch { e = string.Empty; }
                if (AppliesVulnerable(e)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }
}
