using CharacterBosses.Core;

namespace CharacterBosses.Monsters;

// 5 个原版角色各一个 Boss 怪物类。
// 类名会决定 ModelId.Entry（IroncladBoss → IRONCLAD_BOSS），本地化 key 与之一一对应。
// 具体的 HP / 能量 / 手牌数 / 卡组 / 遗物 全部来自 BossDefinition，这里不写任何数值。

/// <summary>铁甲战士 Boss（易伤流样板，三档已设计）。</summary>
public class IroncladBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Ironclad;

    /// <summary>
    /// ★ 2026-11-10（用户需求）：铁甲战士系列 boss 的**死亡音效换成一代那三句语音**
    /// （`STS_VO_Ironclad_2a/2b/2c` 随机一句）。
    ///
    /// 反编译 `NCreature.StartDeathAnim`：
    /// <code>
    /// if (_spineAnimator != null) {
    ///     if (monster != null &amp;&amp; monster.HasDeathSfx) SfxCmd.PlayDeath(Entity.Monster);
    ///     ...
    /// }
    /// </code>
    /// 所以把 `HasDeathSfx` 覆写成 false ⇒ **原版那条 FMOD 事件彻底不播**
    /// （默认值是 `event:/sfx/enemy/enemy_attacks/{entry}/{entry}_die`，我们没做 bank，本来也响不了）。
    /// 我们自己的语音由 `Patches.IroncladBossDeathVoicePatch`（挂在同一个 `StartDeathAnim` 的后置）播，
    /// 两件事分开做，互不影响。
    /// </summary>
    public override bool HasDeathSfx => false;
}

/// <summary>静默猎手 Boss（卡组待设计，暂用起始卡组占位）。</summary>
public class SilentBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Silent;
}

/// <summary>故障机器人 Boss（卡组待设计，暂用起始卡组占位）。</summary>
public class DefectBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Defect;
}

/// <summary>亡灵契约师 Boss（卡组待设计，暂用起始卡组占位）。</summary>
public class NecrobinderBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Necrobinder;
}

/// <summary>储君 Boss（卡组待设计，暂用起始卡组占位）。</summary>
public class RegentBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Regent;
}

#if STS2_113
/// <summary>愚者 Boss（三层 1 号「塔罗愚」，用户 2026-11-14）。0.113 才有愚者角色 ⇒ 只在 111 构建里。
/// </summary>
public class FoolBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Fool;
}
#endif
#if STS2_111
/// <summary>**观者 Boss 占位**（用户 2026-11-15，还没有设计）。只有装了观者 mod 时才会出现在第三幕候选里。</summary>
public class WatcherBoss : CharBossMonster
{
    public override BossDefinition DefSource => BossDefs.Watcher;
}
#endif

/// <summary>
/// **刀忍**（`NINJA_BLADE`，第一幕）—— v0.2.1383 起**本模组自己的实现**（native port 阶段 B-1）。
///
/// 血量走**涅奥口径**（`NinjaBossRules.HpFor` = 角色基础 68 + 涅奥的祝福 120 = 188）；
/// 作者的 144 / 进阶 9 的 166 不再生效（用户 2026-12-17 口径）。
///
/// ⚠ 类名带 `Lex` 前缀：作者的附属仍占着 `MONSTER.NINJA_BLADE_BOSS`（另外 3 只蕾忍还在用它），
///   我们这只的模型 id 是 `MONSTER.NINJA_BLADE_BOSS` ⇒ 两份不会撞车。阶段 C 删附属后可改回名字。
/// </summary>
public class NinjaBladeBoss : CharBossMonster
{
    public override BossDefinition DefSource => LexBladeNinjaDef.Def;

    // ★★ v0.2.1680（用户 2026-12-26：「怎么选择不了蕾忍boss（没有）」）：
    //   斗蛐蛐的选怪列表只登记**自己钉死了设计**的类（`PinnedVariantKey` 非空，见
    //   `CricketDuelCompat.RegisterAll`）—— 6 只蕾忍原来一个都没写 ⇒ 全被跳过
    //   （日志：`已把 42 只角色 Boss 登记进选怪列表（跳过 13 个…）` = 7 个基类 + 这 6 只）。
    //   `TierAct` 同理：斗蛐蛐里遭遇恒为 `CricketEncounter`（问不到档位）⇒ 必须自己带幕数，
    //   数值照各自的 Boss 遭遇（`NinjaBladeBossEncounter.TierAct = 0` 等）。
    public override string? PinnedVariantKey => "NINJA_BLADE";
    public override int? TierAct => 0;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => NinjaBossRules.HpFor(this);

    public override int MaxInitialHp => NinjaBossRules.HpFor(this);
}

/// <summary>
/// **嘉豪**（`NINJA_JIAHAO`，第三幕）—— v0.2.1384 起**本模组自己的实现**（native port 阶段 B-2）。
///
/// 血量走**涅奥口径**（68 + 120 + 180×2 = **548**）；作者的 300 / 进阶 9 的 333 不再生效。
/// 「I SEE YOU」与「佛和神呐固定给食物」在 `Core/LexJiahaoMechanics`。
/// 类名同样带 `Lex` 前缀（附属的 `NinjaJiahaoBoss` 还占着 `MONSTER.NINJA_JIAHAO_BOSS`）。
/// </summary>
public class NinjaJiahaoBoss : CharBossMonster
{
    public override BossDefinition DefSource => LexJiahaoNinjaDef.Def;

    // ★ v0.2.1680：钉死设计 + 幕数（否则斗蛐蛐的选怪列表会跳过她，见 NinjaBladeBoss 的注释）
    public override string? PinnedVariantKey => "NINJA_JIAHAO";
    public override int? TierAct => 2;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => NinjaBossRules.HpFor(this);

    public override int MaxInitialHp => NinjaBossRules.HpFor(this);
}

/// <summary>
/// **手忍**（`NINJA_HAND`，第二幕）—— v0.2.1385 起**本模组自己的实现**（native port 阶段 B-3）。
///
/// 血量走**涅奥口径**（68 + 120 + 180 = **368**）；作者的 213 / 进阶 9 的 223 不再生效。
/// 「得到所有手」（偷牌 / 还牌 / 说明框清单）在 `Core/LexHandNinjaMechanics`；
/// 偷牌演出沿用 `UI/BossStealVfx`。类名同样带 `Lex` 前缀（附属的 `NinjaHandBoss` 仍占着 id）。
/// </summary>
public class NinjaHandBoss : CharBossMonster
{
    public override BossDefinition DefSource => LexHandNinjaDef.Def;

    // ★ v0.2.1680：钉死设计 + 幕数（否则斗蛐蛐的选怪列表会跳过她，见 NinjaBladeBoss 的注释）
    public override string? PinnedVariantKey => "NINJA_HAND";
    public override int? TierAct => 1;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => NinjaBossRules.HpFor(this);

    public override int MaxInitialHp => NinjaBossRules.HpFor(this);
}

/// <summary>
/// **姆忍**（`NINJA_MU`，第二幕）—— v0.2.1386 起**本模组自己的实现**（native port 阶段 B-4）。
///
/// 她**没有逐回合剧本**：48 张牌库 + 优先级表 ⇒ 通用 AI 贪心出牌。
/// 血量走**涅奥口径**（68 + 120 + 180 = **368**）；作者的 300 / 进阶 9 的 350 / 恐惧 400 不再生效。
/// 「哈姆的哈贝贝」/ 死亡轮盘 / 哈姆杀所有 999 / 蕾克拉·辉星锁 999 在 `Core/LexMuNinjaMechanics` 与 `Powers/LexMuPowers`。
/// </summary>
public class NinjaMuBoss : CharBossMonster
{
    public override BossDefinition DefSource => LexMuNinjaDef.Def;

    // ★ v0.2.1680：钉死设计 + 幕数（否则斗蛐蛐的选怪列表会跳过她，见 NinjaBladeBoss 的注释）
    public override string? PinnedVariantKey => "NINJA_MU";
    public override int? TierAct => 1;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => NinjaBossRules.HpFor(this);

    public override int MaxInitialHp => NinjaBossRules.HpFor(this);
}

/// <summary>
/// **厨忍**（`NINJA_CHEF`，第三幕，第五只蕾忍）—— v0.2.1382 起**本模组自己的实现**
/// （native port 阶段 A，见 `docs/plans/ninja-native-port.md`）。
///
/// 数值 / 剧本 / 遗物 / 机制全部照作者（雨烟）的 `CharBossesChef` v0.1.0 搬过来（原文在 `.tmp/chef-src/`），
/// 但**不再加载他的二进制**。血量走作者那套 `ChefNinjaDef.HpFor`（500 / 进阶 9 起 550 / 恐惧 600）。
/// 类名决定模型 id：`NinjaChefBoss` → `MONSTER.NINJA_CHEF_BOSS`（本地化键也是这个）。
/// </summary>
public class NinjaChefBoss : CharBossMonster
{
    public override BossDefinition DefSource => ChefNinjaDef.Def;

    // ★ v0.2.1680：钉死设计 + 幕数（否则斗蛐蛐的选怪列表会跳过她，见 NinjaBladeBoss 的注释）
    public override string? PinnedVariantKey => "NINJA_CHEF";
    public override int? TierAct => 2;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => ChefNinjaDef.HpFor(this);

    public override int MaxInitialHp => ChefNinjaDef.HpFor(this);
}

/// <summary>
/// **砂忍**（`NINJA_SAND`，第三幕 3 号，第六只蕾忍）—— v0.2.1406 起**本模组自己的实现**
/// （native port 阶段 F；作者：虚空大队友 `CharBossesSand` v0.1.13）。
///
/// 数值 / 剧本 / 遗物 / 优先序全部照作者源码搬过来（原文在 `mods\砂忍CharBossesSand_v0.1.13\src\`），
/// 但**不再需要他那个附属**（它那套挂的是我们 `BossSelection` / `BossKeys` 的私有方法）。
///
/// 血量走**涅奥口径**（用户 2026-12-17 对全部蕾忍的口径）：68 + 120 + 180×2 = **548**
/// （作者写的 300 / 进阶 9 的 325 / 恐惧 350 不再生效，见 <see cref="Core.NinjaBossRules.HpFor"/>）。
/// 类名决定模型 id：`NinjaSandBoss` → `MONSTER.NINJA_SAND_BOSS`（本地化键也是这个）。
/// </summary>
public class NinjaSandBoss : CharBossMonster
{
    public override BossDefinition DefSource => SandNinjaDef.Def;

    // ★ v0.2.1680：钉死设计 + 幕数（否则斗蛐蛐的选怪列表会跳过她，见 NinjaBladeBoss 的注释）
    public override string? PinnedVariantKey => "NINJA_SAND";
    public override int? TierAct => 2;

    public override bool HasDeathSfx => false;

    public override int MinInitialHp => NinjaBossRules.HpFor(this);

    public override int MaxInitialHp => NinjaBossRules.HpFor(this);
}

#if STS2_111
/// <summary>
/// 三层 2 号「**Ω观**」（设计 Key <c>WATCHER_OMEGA</c>，用户 2026-11-16）。
///
/// 与「神格观」是**同一个观者角色**的第二套设计 ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[2]`
/// （剧本 `WatcherOmegaScript`、遗物七件、特殊效果「斋戒」）。`PinnedVariantKey` 保证
/// 「控制台 `fight WATCHER_OMEGA_BOSS_ENCOUNTER`」永远打这一套，不会退化成按种子 50/50。
/// </summary>
public sealed class WatcherOmegaBoss : WatcherBoss
{
    public WatcherOmegaBoss() { SpawnVariantKey = "WATCHER_OMEGA"; }

    public override int? TierAct => 2;

    public override string? PinnedVariantKey => "WATCHER_OMEGA";
}

/// <summary>
/// **二层 1 号「印牌观」**（设计 Key <c>WATCHER_CREATE</c>，用户 2026-11-16）。
///
/// 同一个观者角色的第三套设计 ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[1]`
/// （剧本 `WatcherCreateScript`、遗物五件、特殊效果「操控现实」）。
/// 控制台：`fight WATCHER_CREATE_BOSS_ENCOUNTER`。
/// </summary>
public sealed class WatcherCreateBoss : WatcherBoss
{
    public WatcherCreateBoss() { SpawnVariantKey = "WATCHER_CREATE"; }

    public override int? TierAct => 1;      // 第二幕

    public override string? PinnedVariantKey => "WATCHER_CREATE";
}

/// <summary>
/// **二层 2 号「保留观」**（设计 Key <c>WATCHER_RETAIN</c>，用户 2026-11-17）。
///
/// 同一个观者角色的第四套设计 ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[1]`（与印牌观同层，
/// 用 `BossLineups.WatcherRetainActive()` 决定谁上场）：剧本 `WatcherRetainScript`（9 回合，
/// 6~9 循环）、遗物五件、特殊效果「确立基础」（`BossEstablishmentPower`）。
/// 控制台：`fight WATCHER_RETAIN_BOSS_ENCOUNTER`。
/// </summary>
public sealed class WatcherRetainBoss : WatcherBoss
{
    public WatcherRetainBoss() { SpawnVariantKey = "WATCHER_RETAIN"; }

    public override int? TierAct => 1;      // 第二幕

    public override string? PinnedVariantKey => "WATCHER_RETAIN";
}

/// <summary>
/// **一层 1 号「预见观」**（设计 Key <c>WATCHER_FORESIGHT</c>，用户 2026-11-17）。
///
/// 同一个观者角色的**第五套设计** ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[0]`（第一幕）：
/// 剧本 `WatcherForesightScript`（8 回合，6~8 循环）、遗物 至纯之水/涅奥的祝福/美琅脂/手里剑、
/// 特殊效果「通晓万物」（`Powers.BossOmnisciencePower`）。
/// 控制台：`fight WATCHER_FORESIGHT_BOSS_ENCOUNTER`。
/// </summary>
public sealed class WatcherForesightBoss : WatcherBoss
{
    public WatcherForesightBoss() { SpawnVariantKey = "WATCHER_FORESIGHT"; }

    public override int? TierAct => 0;      // 第一幕

    public override string? PinnedVariantKey => "WATCHER_FORESIGHT";
}

/// <summary>
/// **一层 2 号「疾风观」**（设计 Key <c>WATCHER_FLURRY</c> = 疾风连击 Flurry of Blows，用户 2026-11-23）。
///
/// 同一个观者角色的**第七套设计** ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[0]`（与预见观同幕，
/// 靠 `BossLineups.WatcherFlurryActive()` 分辨这一场是谁）：剧本 `WatcherFlurryScript`
/// （9 回合，6~9 循环）、遗物 至纯之水/涅奥的祝福/手里剑/苦无、
/// 特殊效果「疾风连击」（`Powers.BossFlurryPower` ⇒ 给玩家叠「力竭」`Powers.FlurryDrainedPower`）。
/// 控制台：`fight WATCHER_FLURRY_BOSS_ENCOUNTER`。
/// </summary>
public sealed class WatcherFlurryBoss : WatcherBoss
{
    public WatcherFlurryBoss() { SpawnVariantKey = "WATCHER_FLURRY"; }

    public override int? TierAct => 0;      // 第一幕

    public override string? PinnedVariantKey => "WATCHER_FLURRY";
}

/// <summary>
/// **三层 3 号「红蓝观」**（设计 Key <c>WATCHER_RUSHDOWN</c> = 猛虎下山，用户 2026-11-18）。
///
/// 同一个观者角色的**第六套设计** ⇒ 走 `BossDefs.Watcher` 的 `ExtraVariants[2]`（第三幕）。
/// 剧本 `WatcherRushdownScript`（11 回合 + 第 12 回合起无限）、
/// 遗物 至纯之水 / 涅奥的祝福 / 泪滴吊坠盒 / 符文金字塔 / 音叉 / 布质果实 / 坚固钳子、
/// 特殊效果「节制」（`Powers.BossTemperancePower`）。
/// 控制台：`fight WATCHER_RUSHDOWN_BOSS_ENCOUNTER`。
/// </summary>
public sealed class WatcherRushdownBoss : WatcherBoss
{
    public WatcherRushdownBoss() { SpawnVariantKey = "WATCHER_RUSHDOWN"; }

    public override int? TierAct => 2;      // 三层

    public override string? PinnedVariantKey => "WATCHER_RUSHDOWN";
}
#endif
