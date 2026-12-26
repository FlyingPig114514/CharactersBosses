using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Core;

namespace CharacterBosses.Powers;

/// <summary>
/// 一层亡灵契约师 2 号「**血肉骨**」的特殊效果「**吞噬生命**」（用户 2026-11-10 设计）。
///
/// 用户原话：
/// > 特殊效果：吞噬生命：每当亡灵契约师给予负面效果时，她获得4点格挡。
///
/// 实现依据（反编译 `SleightOfFleshPower`，血肉戏法用的就是同一个钩子）：
/// <code>
/// public override Task AfterPowerAmountChanged(PlayerChoiceContext ctx, PowerModel power,
///                                              decimal amount, Creature? applier, CardModel? cardSource)
/// // 血肉戏法原文：
/// //   if (amount != 0 &amp;&amp; power.GetTypeForAmount(amount) == PowerType.Debuff
/// //       &amp;&amp; power.Owner.IsEnemy &amp;&amp; applier == Owner &amp;&amp; !(power is ITemporaryPower))
/// //       CreatureCmd.Damage(..., power.Owner, Amount, Unpowered, Owner)
/// </code>
/// 我们照同一把尺子，但把「目标是不是敌人」换成「目标是不是**真人玩家**」——
/// `Creature.IsEnemy` 是**绝对阵营**（`Side == CombatSide.Enemy`），而她的负面落在 Side=Player 的
/// 玩家身上，直接用原版那条件对她是永远 false（<c>SleightOfFleshPower</c> 因此需要单独接管，
/// 见 <c>Patches.SleightOfFleshBossPatch</c>）。
/// </summary>
public sealed class BossDevourLifePower : PowerModel
{
    // 特殊效果按 Buff 显示（和引雷针一样：挂在她身上的「设计效果」，不是掉到减益行的 debuff）
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPlayVfx => false;

    private int _logs;

    private static string SafeEntry(PowerModel? power)
    {
        try { return power?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>诊断用：她身上「血肉戏法」的层数（读不到就 "-"）。</summary>
    private static string SafeSleight(Creature? owner)
    {
        try { return Math.Max(0, owner!.GetPowerAmount<SleightOfFleshPower>()).ToString(); }
        catch { return "-"; }
    }

    /// <summary>每次她给目标上负面 ⇒ 自己获得 4 点格挡（并补血肉戏法的伤害）。</summary>
    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
                                                      decimal amount, Creature? applier, CardModel? cardSource)
    {
        try
        {
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return;

            // 诊断（限流）：把所有「会不会继续走」的输入一次打全 —— user 2026-11-10 报
            // 「命运同担还是不触发血肉戏法」时，光有钩子被叫到的那一行还不够定位是哪一条判据掐的。
            if (_logs++ < 40)
            {
                string kindNow = "?";
                try { kindNow = power == null ? "-" : power.GetTypeForAmount(amount).ToString(); } catch { kindNow = "抛异常"; }
                var t0 = power?.Owner;
                Logger.Log($"[CharBoss] 吞噬生命钩子：power={SafeEntry(power)} amount={amount:0.#} " +
                           $"目标={t0?.Name ?? "?"}(side={t0?.Side.ToString() ?? "-"}, monster={(t0?.Monster != null ? "有" : "无")}) " +
                           $"钩子施加者={(applier == null ? "null" : applier.Name)}(是我={ReferenceEquals(applier, owner)}) " +
                           $"power.Applier={(power?.Applier == null ? "null" : power.Applier.Name)}" +
                           $"(是我={ReferenceEquals(power?.Applier, owner)}) " +
                           $"类型={kindNow} temp={power is ITemporaryPower} " +
                           $"血肉戏法层数={SafeSleight(owner)}");
            }

            if (power == null || amount == 0m) return;

            // 是不是「负面」：原版用 `GetTypeForAmount` 判；
            // ★ 2026-11-10 补充：**负数层数**（「失去 2 点力量」这种）一律当负面处理 ——
            //   与 `BossIntentBuilder.ClassifyPowers` 里 `harmful = kind == Debuff || amount < 0` 同一把尺子。
            PowerType kind;
            try { kind = power.GetTypeForAmount(amount); }
            catch { kind = PowerType.Buff; }
            bool harmful = kind == PowerType.Debuff || amount < 0m;
            if (!harmful) return;

            // 「临时降集中」那类（ITemporaryPower）不算 —— 与血肉戏法同一口径
            if (power is ITemporaryPower) return;

            // 目标必须是**对面那一边**：
            //   · 正常对局 = 真人玩家（`Monster == null`）；别的 Boss 的影子玩家不算。
            //   · ★ v0.2.1666（用户 2026-12-26：「血肉骨开了血肉戏法之后施加负面效果怎么不会造成伤害」）：
            //     **竞技场 / 斗蛐蛐**里对面是怪物（乐加维林族母，`monster=有`）⇒ 以前这里一律 `return`
            //     ⇒ 那一发 13 点和 4 点格挡一次都没结算过（日志里只剩 `吞噬生命钩子：… 类型=Debuff`）。
            //     竞技场里改判「**异阵营**」（`ArenaCompat.SameFaction`：斗蛐蛐按它的左右两边算）。
            var target = power.Owner;
            if (target == null) return;
            if (Core.ArenaCompat.NoRealPlayers)
            {
                if (ReferenceEquals(target, owner)) return;                 // 她自己：不算（命运同担那一半）
                if (Core.ArenaCompat.SameFaction(target, owner)) return;    // 队友：也不算
            }
            else if (target.Monster != null) return;

            // ★★ 2026-11-10 第三刀（用户：「还是没修好，你自己读日志吧」）：
            //   **必须只用钩子参数里的 `applier`，不能回退到 `power.Applier`**。
            //   日志实证（22:56:25，命运同担）：
            //     `STRENGTH_POWER −2 → 目标=亡灵契约师(side=Player) 钩子施加者=… power.Applier=…(是我=False)`
            //   —— `StrengthPower` 是**复用已有实例**（玩家早先给自己 +1 力量时创建的那份），
            //   实例上的 `Applier` 还停在**玩家自己**，所以「回退到 power.Applier」这条把整件事判成
            //   「不是她给的」⇒ 9 点又丢了。（虚弱/易伤每次都新建实例，所以它们一直正常。）
            //   而 `applier` 是「这一次变化是谁造成的」—— 正是我们要的。
            //   反过来，**衰减**（`PowerCmd.TickDownDuration` / 覆甲每回合 −1）传的 `applier` 是 null，
            //   这样也不会把「负面层数掉 1」误当成「她给了负面」。
            bool fromHer = ReferenceEquals(applier, owner)
                          || (applier == null                                   // 钩子没给施加者时（衰减之类）
                              && ReferenceEquals(power.Applier, owner)
                              && amount > 0m);                                  // 只认「加层」，衰减（−1）不算
            if (!fromHer) return;

            // ★ 2026-11-15（**已被 v0.2.800 推翻**，留作历史）：当时玩家反馈「联机给血肉骨上 debuff 会不同步」
            //   （`mod_log(26)` 22:23:12），猜的是「两端各算一遍顺序不同」⇒ 改成只让房主结算。
            //   结论：猜错了 —— 只让房主结算才是必炸的不同步（见下）。
            // ★★ v0.2.800（用户 2026-11-19「似乎没修好」的两份 `mod_log (38)/(39)` + `godot (22).log`）：
            //   这里以前是「**只有房主真正结算**，客人只打一行日志」（v0.2.815 那次为了躲不同步加的）。
            //   那份日志实证它才是**不同步的源头**，而且是必炸的：
            //     · 房主 22:37:39 `吞噬生命：她给 Skyphantom 上了 VULNERABLE_POWER（2）⇒ 获得 6 点格挡 + 血肉戏法 13 点无来源伤害`
            //     · 客人 22:37:38 `吞噬生命：本机是客人 ⇒ 只记录、不改状态（避免联机不同步）`
            //     · 客人 `godot (22).log` 22:37:41 `[RunLobby] Disconnected. Reason: StateDivergence`（checksum 56）
            //   ⇒ 房主那只 Boss 多 6 点格挡、那位玩家少 13 点血，客人这边**一个数都没动**。
            //   这类战况改动（格挡 / 掉血）**不是**网络同步项：游戏靠「两端各跑一遍同样的命令」保持一致
            //   （本仓库其它同类钩子 —— `DominateWeakPower` / `BossStellarGatheringPower` —— 都是两端都跑，
            //   从来没有这个问题）。所以这里**两端都跑**：两端输入相同（下面那行 `吞噬生命钩子` 日志两端逐字一致，
            //   连 `amount` / `applier` 都一样）⇒ 结果必然相同。
            //   ⚠ 绝不要再用「只让房主改战况」来躲不同步 —— 那是**制造**不同步。
            await CreatureCmd.GainBlock(owner, FleshBone.DevourBlockNow, ValueProp.Unpowered, null);

            // ★ 2026-11-10 第二轮（用户：「命运同担还是不对玩家造成伤害」）：
            //   以前「血肉戏法」那 9 点放在 `Patches/SleightOfFleshBossPatch` 里（接管**她身上那层
            //   `SleightOfFleshPower`** 的回调）。但那条链要靠原版把这层 power 也派发一遍，
            //   一旦某次派发没走到（实测 22:42 那次 `STRENGTH_POWER −2` 连本行日志都没有），
            //   9 点就整条丢掉。而「吞噬生命」是她**必然带着**的特殊效果 —— 同一次派发里一定会到。
            //   ⇒ 把 9 点挪到这里一起算：只要她身上有血肉戏法（`SleightOfFleshPower`），
            //     就对那个玩家补一次 `Amount` 点**无来源伤害**（与反编译原版那一句完全一致）。
            int sleight = 0;
            try { sleight = Math.Max(0, owner.GetPowerAmount<SleightOfFleshPower>()); }
            catch { sleight = 0; }

            // ★ v0.2.798（用户 2026-11-19：「恐惧模式下血肉骨的血肉戏法没有升级」）：
            //   以前这里对恐惧模式**手动 +4**（`FleshBone.SleightNow`）来模拟升级，但**牌本身没升级**
            //   ⇒ 卡面显示未升级、而她身上那层 `SleightOfFleshPower` 仍是 9 ⇒ 用户看到的「没升级」。
            //   现在改成真正升级那张牌（`BossDefs` 的 `BossVariant.DreadUpgrades = { SleightOfFlesh }`）
            //   ⇒ 牌面/能力层数都已经是 13，**这里不能再补 +4**，否则会变成 17（双算）。
            //   所以：直接读她身上那层 power 的层数（已含升级加成）。

            if (sleight > 0)
            {
                await CreatureCmd.Damage(choiceContext, target, sleight, ValueProp.Unpowered, owner);
            }

            Logger.Log($"[CharBoss] 吞噬生命：她给 {target.Name} 上了 {SafeEntry(power)}" +
                       $"（{amount:0.#}）⇒ 获得 {FleshBone.DevourBlockNow} 点格挡" +
                       (sleight > 0 ? $" + 血肉戏法 {sleight} 点无来源伤害" : ""));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 吞噬生命触发失败: " + e.Message);
        }
    }
}
