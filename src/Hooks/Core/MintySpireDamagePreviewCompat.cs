using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using CharacterBosses.Monsters;
using CharacterBosses.UI;

namespace CharacterBosses.Core;

/// <summary>
/// 与「**薄荷尖塔**」（MintySpire2，工坊 id <c>3737336234</c>）的**伤害预测**兼容。
///
/// 用户 2026-11-01：「「薄荷尖塔」模组的伤害预测现在似乎不会计算「无来源伤害」（如储君的炸弹）。兼容一下（不影响其它逻辑）」。
///
/// ## 对方的算法（反编译 <c>MintySpire2.MintySpire2Code.combat.SummedIncomingDamageRender</c>）
/// 它在**本地玩家**的血条右边画一个 <c>←N</c>（下面那行代码），N 来自
/// <c>private static int CalculateIncomingDamage(Creature creature)</c>，只累加三样：
///   1. 每只敌人的 `NextMove.Intents` 里 <c>IntentType = Attack</c> 的 <c>AttackIntent.GetTotalDamage</c>；
///   2. 玩家身上的 <c>DisintegrationPower</c> / <c>ConstrictPower</c>；
///   3. 玩家**手牌**里「回合结束会伤害自己」的牌（<c>CardTurnEndInspector</c>）。
/// <code>
/// int num = CalculateIncomingDamage(creature);
/// if (num &gt; 0) { val.Text = $"←{num}"; val.Visible = true; }
/// </code>
///
/// ⇒ **按「意图」算**，所以一切都只以 <c>NextMove.Intents</c> 为准。
/// 而我们 Boss 的几样「**无来源伤害**」根本不在意图里（它们在`<see cref="BossHandPanel"/>`
/// 自己那行「独立意图」、以及 <see cref="BossPotionRow"/> 的药水格子上画出来）：
///   · **炸弹**（储君，<c>TheBombPower</c>，剩 1 回合就在**她回合结束**炸，40 / 进阶 9 起 50）；
///   · **冰雹风暴**（能力机，<c>HailstormPower</c>，她回合结束按层数打）；
///   · **充能球被动**（故障机器人两套，回合结束闪电 / 玻璃球各触发一次）；
///   · **药水**（炼药猎，回合**开始**先喝药 —— 爆裂安瓿 10 点打全体，火焰药水 20 点单体）。
/// 于是薄荷尖塔的数字**偏小**。
///
/// ## 做法
/// 反射给她那个 private static 方法挂一个**后置补丁**，把上面三样加进返回值：
///   · 只**加算术**，不碰任何游戏状态 ⇒ 出牌、伤害结算、胜负全都不变（用户要的「不影响其它逻辑」）；
///   · 数字**直接复用** <see cref="BossHandPanel"/> 里那三个算法（`HailstormDamage` / `BombDamage` /
///     <c>OrbPassiveDamage</c>）⇒ 她的预测和我们手牌栏的「独立意图」永远一致，不会出现两个数字打架；
///   · **多人**：炸弹 / 冰雹风暴打的是全场，每个人都该看到真实数字；充能球被动是**单体随机**、
///     而她出手时「可命中敌人」被收窄成被锁定那位 ⇒ 用 <see cref="BossIntentBuilder.RandomAimIsElsewhere"/>
///     判断「本地玩家不是被锁的人」时**不加**这一条（与手牌栏同一口径）；
///   · 只对本模组的 <see cref="CharBossMonster"/> 生效 ⇒ 原版怪物 / 别的模组怪物一个都不受影响。
///
/// ## 兜底
/// 没装薄荷尖塔、或它改了类名/方法名（版本不符）⇒ 反射拿不到就**安静跳过**，只在日志里记一行。
/// 全部包在 try/catch 里，绝不让兼容代码影响主流程。
/// </summary>
internal static class MintySpireDamagePreviewCompat
{
    /// <summary>薄荷尖塔里那个「累计即将受到的伤害」的类（全名，反射用）。</summary>
    private const string TargetTypeName = "MintySpire2.MintySpire2Code.combat.SummedIncomingDamageRender";

    /// <summary>要挂后置补丁的那个方法（`private static int CalculateIncomingDamage(Creature)`）。</summary>
    private const string TargetMethodName = "CalculateIncomingDamage";

    private static bool _installed;

    /// <summary>装一次就够。</summary>
    /// <summary>重试计数（薄荷尖塔可能比我们晚加载；失败不永久放弃，最多记 3 次日志）。</summary>
    private static int _attempts;

    /// <summary>上次扫描时「已加载程序集」的数量 —— 数量没变就说明不可能冒出新类型，直接跳过。</summary>
    private static int _lastScannedAsmCount = -1;

    /// <summary>已经找过但没找到的次数（用于日志节流）。</summary>
    private static int _scanMisses;

    internal static void TryInstall()
    {
        if (_installed) return;
        // ★ 2026-11-05（用户实测）：以前拿不到类型就**永久放弃**，而薄荷尖塔在某些加载顺序下比我们晚，
        //   于是「伤害预测」兼容一次都没装上（日志里那句「薄荷尖塔没装」其实是误判）。
        //   现在每次调用都重试，只在前 3 次失败时记日志。
        // ★ v0.2.410：调用点从「只调一次」改成**每帧慢车道 4Hz 重试**（见 `BossFrameTick.TickInner`），
        //   所以这里必须便宜：程序集数量没变就直接返回，不做反射扫描。
        _attempts++;

        try
        {
            int asmCount;
            try { asmCount = AppDomain.CurrentDomain.GetAssemblies().Length; } catch { asmCount = -1; }
            if (asmCount > 0 && asmCount == _lastScannedAsmCount)
            {
                if (++_scanMisses == 3)
                {
                    Logger.Log("[CharBoss] 薄荷尖塔（MintySpire2）仍未加载 ⇒ 兼容继续等它出现（有新的程序集加载时会再找）");
                }
                return;
            }
            _lastScannedAsmCount = asmCount;
            _scanMisses = 0;

            var target = FindType(TargetTypeName);
            if (target == null)
            {
                if (_attempts <= 3) Logger.Log("[CharBoss] 薄荷尖塔（MintySpire2）暂时没找到 ⇒ 稍后重试「伤害预测」兼容");
                return;
            }

            var method = target.GetMethod(TargetMethodName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                Logger.Log("[CharBoss] 薄荷尖塔兼容：找到了 " + TargetTypeName +
                           " 但没有 " + TargetMethodName + "（版本不符）⇒ 跳过（不影响对方功能）");
                return;
            }

            // ★ v0.2.1018：新版薄荷尖塔的签名多了 `Dictionary<string,int> breakdown`
            //   （血条旁那个「←N」现在带明细 tooltip）。按**参数个数**挑对应的后置补丁，
            //   而不是「先试一个、失败再试另一个」—— 后者万一 Harmony 半途挂上会重复加数。
            bool hasBreakdown = false;
            try
            {
                var pars = method.GetParameters();
                hasBreakdown = pars.Length >= 2
                    && pars[1].ParameterType.IsGenericType
                    && pars[1].ParameterType.GetGenericTypeDefinition() == typeof(Dictionary<,>);
            }
            catch { /* 读不到参数就当老版本 */ }

            var postfix = new HarmonyMethod(typeof(MintySpireDamagePreviewCompat)
                .GetMethod(hasBreakdown ? nameof(PostfixWithBreakdown) : nameof(Postfix),
                           BindingFlags.Static | BindingFlags.NonPublic)!);
            new Harmony("CharacterBosses.mintyspire.damagepreview").Patch(method, postfix: postfix);

            Logger.Log("[CharBoss] 薄荷尖塔兼容：已给她血条上的「←N」补上本模组 Boss 的**无来源伤害**" +
                       "（炸弹 / 冰雹风暴 / 充能球被动 / 药水 / 支配）与**玩家身上的中毒**" +
                       $"（回调签名={(hasBreakdown ? "带 breakdown 明细" : "单参数旧版")}；只加数字，不改任何游戏逻辑）");
            _installed = true;      // 只有真的挂上了才置位；否则下次还会重试
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 薄荷尖塔兼容挂载失败（忽略，不影响任何一方）: " + e.Message);
        }
    }

    /// <summary>在所有已加载的程序集里找这个类型（它不在我们的引用列表里，只能反射找）。</summary>
    private static Type? FindType(string fullName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var type = asm.GetType(fullName, throwOnError: false);
                    if (type != null) return type;

                    // ★ 2026-11-05：命名空间/类名随版本变过 ⇒ 再按「简单类名」扫一遍
                    const string shortName = "SummedIncomingDamageRender";
                    foreach (var candidate in asm.GetTypes())
                    {
                        try
                        {
                            if (candidate != null && candidate.Name == shortName) return candidate;
                        }
                        catch { /* 忽略 */ }
                    }
                }
                catch { /* 忽略这一个程序集 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// 后置补丁：`__result` 是薄荷尖塔自己算出来的「即将受到的伤害」，我们把无来源的那几样加进去。
    /// 参数名 <c>creature</c> 必须和对方的方法参数名**完全一样**（Harmony 按名字注入）。
    ///
    /// ★ v0.2.1018：新版薄荷尖塔把方法改成了 `CalculateIncomingDamage(Creature, Dictionary<string,int> breakdown)`
    ///   （血条旁那个「←N」现在带明细 tooltip）。两个签名都得认，否则老版本上补丁直接挂不上
    ///   ⇒ 现在先试「带 breakdown 的版本」，失败再退回单参数版本（见 <see cref="TryInstall"/>）。
    /// </summary>
    private static void PostfixWithBreakdown(Creature? creature, ref int __result,
                                             Dictionary<string, int>? breakdown)
    {
        ApplyExtras(creature, ref __result, breakdown);
    }

    /// <summary>老版本薄荷尖塔（`CalculateIncomingDamage(Creature)` 单参数）用的后置补丁。</summary>
    private static void Postfix(Creature? creature, ref int __result)
    {
        ApplyExtras(creature, ref __result, null);
    }

    private static void ApplyExtras(Creature? creature, ref int __result, Dictionary<string, int>? breakdown)
    {
        try
        {
            // ★ v0.2.744（用户 2026-11-17：「故障机器人的支配造成的伤害不会被薄荷尖塔计算」）：
            //   恐惧模式·故障机器人的支配 = 玩家**自己回合结束时**按敌人数量挨 `3 × 敌人` 点无来源伤害
            //   （`DefectDominionPower`）。它既不在敌人的 `NextMove.Intents` 里，也不是原版那两层
            //   power（薄荷尖塔只硬编码了 `DisintegrationPower` / `ConstrictPower` / TheInsatiable 的支配）
            //   ⇒ 这里单独补一笔，数字与支配本体共用 `DefectDominionPower.DamageFor()`。
            int sourceless = PendingSourcelessDamage(creature) + DreadDominionDamage(creature);

            // ★ v0.2.1018（用户 2026-11-30：「薄荷尖塔似乎没有计算玩家身上中毒的伤害（涂毒猎给玩家上的）」）：
            //   薄荷尖塔的算法里**完全没有中毒**（反编译：只数攻击意图 / 崩解 / 紧缠 / 手牌自伤 / TheInsatiable 的支配），
            //   而中毒是在**玩家自己回合开始**掉血 ⇒ 这里补上当前层数（反编译：Unblockable + Unpowered，无视格挡）。
            int poison = PoisonIncomingDamage(creature);

            // ★ v0.2.1019：方外人（The Outsider）「旁观」免疫一切外部干涉 ⇒ 来自我们 Boss 的那几笔
            //   （无来源伤害 / 支配）预览按 0 显示（真实结算本来就被对方的 `ModifyDamageMultiplicative`
            //   归零了，这里是让「←N」和真实情况对上）。
            //   ⚠ 中毒那一笔**保留**：中毒走的是 `dealer = null` 的伤害，旁观挡不住它，真的会掉血。
            if (sourceless > 0 && OutsiderCompat.IsBystander(creature))
            {
                Logger.Log("[CharBoss] 方外人「旁观」：本地玩家免疫干涉 ⇒ 薄荷尖塔那笔无来源伤害预览按 0 显示");
                sourceless = 0;
            }

            int extra = sourceless + poison;
            if (extra <= 0) return;
            __result += extra;

            // 明细（新版才有）：让「←N」的 tooltip 里也写清楚这几笔，避免玩家以为数字凭空变大
            if (breakdown != null)
            {
                try
                {
                    if (sourceless > 0) AddBreakdown(breakdown, SourcelessLabel, sourceless);
                    if (poison > 0) AddBreakdown(breakdown, PoisonLabel(creature), poison);
                }
                catch { /* 明细失败不影响总数 */ }
            }

            // ★ v0.2.410：只在前几次打一行「她原本算 M、我们补 K」——
            //   用户报「充能球被动没被识别」，这一行能立刻分辨是「没装上」还是「装上了但算 0」，
            //   也能看出有没有和意图里的球伤害重复计算。
            if (_loggedAdds++ < 3)
            {
                Logger.Log($"[CharBoss] 薄荷尖塔：血条旁「←」她自己算了 {__result - extra} 点，" +
                           $"我们补上 {extra} 点（无来源伤害 {sourceless} + 中毒 {poison}）" +
                           "（冰雹 / 炸弹 / 球被动 / 药水 / 抱抱先生 / 黑洞 / 支配 / 中毒）");
            }
        }
        catch { /* 忽略：出问题就维持她原来的数字 */ }
    }

    /// <summary>我们追加的那几笔在 tooltip 里的名字（ASCII，任何语言下都认得出是本模组加的）。</summary>
    private const string SourcelessLabel = "CharacterBosses";

    /// <summary>中毒那一笔的名字：用中毒 power 自己的标题（跟随玩家语言）。</summary>
    private static string PoisonLabel(Creature? player)
    {
        try
        {
            var power = player?.GetPower<MegaCrit.Sts2.Core.Models.Powers.PoisonPower>();
            var title = power?.Title?.GetFormattedText();
            if (!string.IsNullOrWhiteSpace(title)) return title!;
        }
        catch { /* 读不到就用英文 */ }
        return "Poison";
    }

    /// <summary>和薄荷尖塔自己的 `AddDamage` 一样：同名条目累加。</summary>
    private static void AddBreakdown(Dictionary<string, int> breakdown, string name, int damage)
    {
        if (breakdown.TryGetValue(name, out int old)) breakdown[name] = old + damage;
        else breakdown[name] = damage;
    }

    /// <summary>这条日志只打前几次，别把日志刷满。</summary>
    private static int _loggedAdds;

    /// <summary>
    /// 这位玩家**本回合结束**（= 我们的 Boss 这回合行动完之后）还会额外吃到多少「无来源伤害」。
    ///
    /// 口径逐条：
    ///   · 只算真人玩家（<paramref name="player"/>.Monster == null）：影子玩家 / 随从不显示这个数字；
    ///   · 逐个遍历**玩家视角的敌人**，只要是我们自己的 <see cref="CharBossMonster"/> 就算
    ///     （随从、奥斯提这些不是 CharBossMonster ⇒ 自动排除）；
    ///   · 三者相加，其中**充能球被动**在「本地玩家不是这只 Boss 锁定的人」时按 0 算。
    /// </summary>
    /// <summary>
    /// **恐惧模式「故障机器人的支配」**这一回合还会让这位玩家挨多少（用户 2026-11-17）。
    /// 只对真人玩家、且身上真有 <see cref="CharacterBosses.Powers.DefectDominionPower"/> 时才算；
    /// 数字 = `3 × 存活敌人数`（与支配本体同一函数）。
    /// </summary>
    internal static int DreadDominionDamage(Creature? player)
    {
        try
        {
            if (player == null || !player.IsAlive) return 0;
            if (player.Monster != null) return 0;              // 只对真人玩家
            var power = player.GetPower<CharacterBosses.Powers.DefectDominionPower>();
            if (power == null) return 0;
            var combat = player.CombatState;
            if (combat == null) return 0;
            int enemies = 0;
            foreach (var e in combat.Enemies)
            {
                if (e != null && e.IsAlive) enemies++;
            }
            return CharacterBosses.Powers.DefectDominionPower.DamageFor(enemies);
        }
        catch { return 0; }
    }
    /// <summary>
    /// 这位玩家**下次自己回合开始时**还会因为「中毒」掉多少血
    /// （★ v0.2.1018，用户 2026-11-30：「薄荷尖塔似乎没有计算玩家身上中毒的伤害（涂毒猎给玩家上的）」）。
    ///
    /// 反编译 `PoisonPower`（111 / 113 一致）：
    /// <code>
    /// AfterSideTurnStart → Trigger():
    ///   CreatureCmd.Damage(ctx, Owner, Amount, ValueProp.Unblockable | ValueProp.Unpowered, null, null);
    ///   await PowerCmd.Decrement(this);        // 掉完血层数 −1
    /// </code>
    /// ⇒ 这一跳的伤害 = **当前层数**，**无视格挡**（Unblockable）、**不吃力量**（Unpowered）。
    /// ★★ v0.2.1530（用户 2026-12-21）：「它们（薄荷尖塔 / 随机数预测）在猎人**开触媒**后对玩家会受到
    ///   伤害的预测不正确」⇒ 这里不再「只算 1 跳」，而是按原版跳数把**所有跳数**加起来：
    ///   `跳数 = min(层数, 1 + Σ 对手身上的 AccelerantPower(触媒) 层数)`，第 i 跳打 `层数 − i` 点。
    ///   见下面正文里的 `ticks` 那段。
    ///
    /// ⚠ 只在**场上有我们自己的 Boss** 时才算：薄荷尖塔的显示是它自己的功能，
    ///   我们只补「我们 Boss 造成的、它看不见的那部分」，原版战斗里的数字一个字节都不动。
    /// </summary>
    internal static int PoisonIncomingDamage(Creature? player)
    {
        try
        {
            if (player == null || !player.IsAlive) return 0;
            if (player.Monster != null) return 0;              // 只对真人玩家
            var combat = player.CombatState;
            if (combat == null) return 0;

            bool ourBoss = false;
            foreach (var enemy in combat.Enemies)
            {
                if (enemy != null && enemy.IsAlive && enemy.Monster is CharBossMonster) { ourBoss = true; break; }
            }
            if (!ourBoss) return 0;

            int stacks = 0;
            try { stacks = player.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.PoisonPower>(); }
            catch { return 0; }
            if (stacks <= 0) return 0;

            // ★★ v0.2.1530（用户 2026-12-21：「它们在猎人**开触媒**后对玩家会受到伤害的预测不正确」）：
            //   以前这里直接 `return stacks`（= **只算 1 跳**）。可原版中毒的跳数是
            //     `TriggerCount = min(层数, 1 + Σ 对手身上的 AccelerantPower(触媒) 层数)`
            //   每一跳造成「**当前**层数」点伤害、然后层数 −1
            //   —— 与 `Powers/PoisonStrikePower.TriggerCountOf` / `TriggerBlockableAsync` 一字不差。
            //   涂毒猎的「触媒」（`Accelerant`，恐惧模式第 7 回合打出 **触媒+ = 2 层**）就在做这件事：
            //   玩家身上 3 层毒 + 她 2 层触媒 ⇒ 实际会跳 3 次 = 3 + 2 + 1 = **6** 点，
            //   而这里以前只报 3 点 ⇒ 薄荷尖塔的「←N」和随机数预测的合计都偏小（用户就是看到这个）。
            int ticks = 1;
            int accelerant = 0;
            try
            {
                // ★ v0.2.1732（用户：「让触媒始终是影响所有敌方」）：求和**不收窄**（见 PoisonTriggerCountNoNarrowPatch）
                foreach (var other in Patches.HittableEnemiesSidePatch.UnnarrowedOpponentsOf(player))
                {
                    if (other == null || !other.IsAlive) continue;
                    try { accelerant += other.GetPowerAmount<MegaCrit.Sts2.Core.Models.Powers.AccelerantPower>(); }
                    catch { /* 这一只读不到就当 0 */ }
                }
                ticks = Math.Min(stacks, 1 + Math.Max(0, accelerant));
            }
            catch { ticks = 1; }
            if (ticks < 1) ticks = 1;

            int total = 0;
            for (int i = 0; i < ticks; i++) total += Math.Max(0, stacks - i);

            if (ticks > 1 && _poisonTickLogs++ < 6)
            {
                Logger.Log($"[CharBoss] 中毒预览（含触媒）：{player.Name} 中毒 {stacks} 层 + 对手触媒 {accelerant} 层" +
                           $" ⇒ 会触发 {ticks} 次，合计 {total} 点（单跳只有 {stacks} 点）");
            }
            return Math.Max(0, total);
        }
        catch { return 0; }
    }

    /// <summary>「中毒 + 触媒」这条核对日志最多打几次。</summary>
    private static int _poisonTickLogs;

    internal static int PendingSourcelessDamage(Creature? player)
    {
        try
        {
            if (player == null || !player.IsAlive) return 0;
            if (player.Monster != null) return 0;          // 只对真人玩家
            var combat = player.CombatState;
            if (combat == null) return 0;

            int total = 0;
            foreach (var enemy in combat.Enemies)
            {
                if (enemy == null || !enemy.IsAlive) continue;
                if (enemy.Monster is not CharBossMonster boss) continue;
                total += PendingOf(boss);
            }
            return total;
        }
        catch { return 0; }
    }

    /// <summary>
    /// 单只 Boss 的「无来源伤害」合计 —— 与手牌栏「独立意图」那一列同一套算法。
    ///
    /// ★★ v0.2.1269（用户 2026-12-15：「这里要挨 20 它防了 16 就不防了（还有费），是充能球伤害读不全吗」）：
    ///   **这里现在恒返回 0** —— 这一整组（冰雹风暴 / 炸弹 / 充能球被动 / 药水 / 抱抱先生 / 水银沙漏 /
    ///   黑洞 / 欧米伽）已由 `PublishVanillaIntents` **发布成一条原版攻击意图**
    ///   （汇总在 `Core/BossSourcelessDamage`），而薄荷尖塔本来就是按 `NextMove.Intents` 算的
    ///   ⇒ 它自己就会算上；这里再补一遍就是**双份**（「本回合将受到」会比实际多一截）。
    ///   随机数预测走同一个函数（`OurExtraDamage`）⇒ 也一并归零（它自己那条模拟同样读意图）。
    ///
    ///   实机证据（彩虹那一场，剧本 [热修复, 全息图, 热修复]、**一张攻击牌都没有**）：
    ///   实际要挨 冰雹风暴 8 + 闪电球 6 + 玻璃球 6 = 20，而原版意图里是空的
    ///   ⇒ AI 顾问以为「12 < 16 格挡、已经挡满」→ 建议结束回合。
    /// </summary>
    private static int PendingOf(CharBossMonster boss)
    {
        // ⚠ v0.2.1269：整组已经进了原版意图 ⇒ 这里不能再加（双份）。旧实现留在下面备查，不再编译。
        return 0;
#if false
        int total = 0;

        // 冰雹风暴：她回合结束按层数打全场（不吃力量/集中）
        try { total += BossHandPanel.HailstormDamage(boss); } catch { /* 忽略 */ }

        // 炸弹：剩 1 回合就炸，打全场
        try { total += BossHandPanel.BombDamage(boss); } catch { /* 忽略 */ }

        // 充能球被动：单体随机 ⇒ 本地玩家不是被锁的人时不算
        //
        // ★★ v0.2.1268（用户 2026-12-15：「它是不是读不到机器人 boss 的充能球，一点不带防的」）：
        //   **这一笔不再手工补** —— `PublishVanillaIntents` 现在把充能球被动发布成一条原版攻击意图，
        //   所以薄荷尖塔（它本来就是按 `NextMove.Intents` 算的）自己就会算上；
        //   这里再补一遍就是**双份**（用户会看到「本回合将受到」比实际多一截）。
        //   随机数预测那边走同一个 `PendingOf` ⇒ 也一并不补了（它自己那条模拟同样读意图）。
        //   历史：v0.2.491 补它是因为那时球的伤害还没进原版意图（用户 2026-11-08 报玻璃球没算）。

        // 药水（炼药猎）：她在**回合开始**先喝药再出牌，爆裂安瓿是「直接打伤害」的那一瓶。
        // 反编译：`ExplosiveAmpoule` 打 `HittableEnemies`（= 玩家侧全体，Unpowered 10）；
        // `FirePotion` 是单体 20。药水意图只画在我们自己的药水栏格子上、**从不进 `NextMove.Intents`**
        // ⇒ 薄荷尖塔原本一个数都不会算到（用户 2026-11-01 追问：「爆炸药水有被计算吗？」）。
        // 口径：群攻（爆裂安瓿）每个人都算；单体（火焰药水）只有被这只 Boss 锁定的那位算。
        try
        {
            var (area, single) = BossPotionRow.PlannedDirectDamage(boss);
            total += area;
            if (single > 0 && !BossIntentBuilder.RandomAimIsElsewhere(boss)) total += single;
        }
        catch { /* 忽略 */ }

        // 抱抱先生（`MrStruggles`，二层「王储」进阶 9 的奖励遗物）：
        // 她在**自己回合开始**对所有玩家造成「她的回合数」点 `ValueProp.Unpowered` 伤害。
        // 同样不在 `NextMove.Intents` 里（是我们脚本路径手动结算的）⇒ 这里补进薄荷尖塔的数字。
        // ⚠ 群攻（每个玩家都挨）⇒ 不做 `RandomAimIsElsewhere` 判断。
        try { total += Core.MrStrugglesPlays.UpcomingDamage(boss); } catch { /* 忽略 */ }
        // 「水银沙漏」（`MercuryHourglass`）：她**回合开始**对所有玩家造成无来源伤害 ⇒ 补进 ←N。
        // 群攻 ⇒ 不做 `RandomAimIsElsewhere` 判断。
        try { total += BossHandPanel.MercuryHourglassDamage(boss); } catch { /* 忽略 */ }

        // 「黑洞」的**下回合辉星到账**那一下（`StarNextTurnPower` 结算 → `BlackHolePower.Amount` 点无来源伤害）：
        // 发生在**她回合开始、任何一张牌之前**，不在 `NextMove.Intents` 里 ⇒ 薄荷尖塔原本一个数都不会算到。
        // ★ 2026-11-04（用户：「意图显示的伤害不足以打死我，但实际把我打死了」）：这一笔就是"少掉"的那部分之一。
        // 群攻（每名真人玩家都挨）⇒ 不做 `RandomAimIsElsewhere` 判断。
        // ⚠ 只加「回合开始那一笔」：卡牌花星/得星触发的黑洞数已经在手牌栏的意图里、也会随
        //    `PublishVanillaIntents` 进 `NextMove.Intents`，这里再加就是双份。
        try { total += BossHandPanel.BlackHoleAtTurnStart(boss); } catch { /* 忽略 */ }

        // 「欧米伽」（Ω观，观者模组的 `OmegaPower`）：她**回合结束**对所有敌人打 `Amount` 点
        // `ValueProp(4)` 伤害；「斋戒」让它隔一回合才结算。
        // ★ v0.2.699（用户 2026-11-16：「欧米伽的伤害不会被薄荷尖塔统计」）：
        //   这一笔挂在 power 上、**不进 `NextMove.Intents`**（我们只把它画在自己的「回合结束那一排」）
        //   ⇒ 薄荷尖塔一个数都算不到。这里按「本回合会不会触发」补进去（`OmegaTriggersOn` 与真实结算同一位）。
        //   群攻（每名真人玩家都挨）⇒ 不做 `RandomAimIsElsewhere` 判断。
        try { total += BossHandPanel.OmegaRowDamage(boss); } catch { /* 忽略 */ }

        return total;
#endif
    }
}
