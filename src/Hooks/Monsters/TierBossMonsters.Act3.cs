using CharacterBosses.Core;

namespace CharacterBosses.Monsters;

// 第三幕（荣耀） —— 把这一层的每个档位暴露成一个独立的怪物类（全套 29 个，见 BossKeys.All）。
// 类名 = MonsterId（ModelId.Entry 由类名 Slugify 而来），斗蛐蛐 / 控制台 / 录像按它点名。
// 逻辑全部继承自基类，这里只钉死「幕数」与「设计 Key」；
// 这些类不挂在任何 Encounter/Act 上 ⇒ 不进 ModelDb.Monsters，对正常流程与图鉴完全隐形。

/// <summary>刀猎（第 3 层）—— 设计 Key <c>SILENT_SHIV</c>。</summary>
public sealed class SilentShivBoss : SilentBoss
{
    public SilentShivBoss() { SpawnVariantKey = "SILENT_SHIV"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "SILENT_SHIV";
}

/// <summary>炼药猎（第 3 层）—— 设计 Key <c>SILENT_BREWER</c>。</summary>
public sealed class SilentBrewerBoss : SilentBoss
{
    public SilentBrewerBoss() { SpawnVariantKey = "SILENT_BREWER"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "SILENT_BREWER";
}

/// <summary>
/// 华丽猎（第 3 层）—— 设计 Key <c>SILENT_GRAND_FINALE</c>。
///
/// ★ v0.2.1261（玩家反馈：用控制台 / 抽卡包类模组「召唤怪物」里**找不到华丽猎**，
///   同一族的刀猎/炼药猎/奇巧猎/涂毒猎/蛇咬猎/蛇眼猎都在，而且选「静默猎手」召出来的是刀猎）：
///   原因是**这一套设计一直没有自己的怪物类** —— 所有静默猎手遭遇都指向基类 `SilentBoss`，
///   而诸如 `Loadout` 这类模组的怪物列表是**按 MonsterModel 子类 + 遭遇归属**枚举的
///   （`BottledMonsterMorphService.GetMonsterModels()`），基类 `SilentBoss` 默认档 = 刀猎，
///   ⇒ 列表里出现「静默猎手（→刀猎）」却缺「华丽猎」。
///   这里按同族做法补一个独立子类（只钉死幕数与设计 Key，逻辑全继承）即可被枚举到、
///   并能正确召出华丽猎（显示名取 `SILENT_GRAND_FINALE_BOSS.title`，本地化里早已有「华丽猎」）。
/// </summary>
public sealed class SilentGrandFinaleBoss : SilentBoss
{
    public SilentGrandFinaleBoss() { SpawnVariantKey = "SILENT_GRAND_FINALE"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "SILENT_GRAND_FINALE";
}

/// <summary>能力机（第 3 层）—— 设计 Key <c>DEFECT_AI</c>。</summary>
public sealed class DefectAiBoss : DefectBoss
{
    public DefectAiBoss() { SpawnVariantKey = "DEFECT_AI"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "DEFECT_AI";
}

/// <summary>事件机（第 3 层）—— 设计 Key <c>DEFECT_EVENT</c>。</summary>
public sealed class DefectEventBoss : DefectBoss
{
    public DefectEventBoss() { SpawnVariantKey = "DEFECT_EVENT"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "DEFECT_EVENT";
}

/// <summary>状态机（第 3 层）—— 设计 Key <c>DEFECT_STATUS</c>。</summary>
public sealed class DefectStatusBoss : DefectBoss
{
    public DefectStatusBoss() { SpawnVariantKey = "DEFECT_STATUS"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "DEFECT_STATUS";
}

/// <summary>根除骨（第 3 层）—— 设计 Key <c>NECROBINDER_ERADICATE</c>。</summary>
public sealed class NecrobinderEradicateBoss : NecrobinderBoss
{
    public NecrobinderEradicateBoss() { SpawnVariantKey = "NECROBINDER_ERADICATE"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "NECROBINDER_ERADICATE";
}

/// <summary>养手骨（第 3 层）—— 设计 Key <c>NECROBINDER_OSTY</c>。</summary>
public sealed class NecrobinderOstyBoss : NecrobinderBoss
{
    public NecrobinderOstyBoss() { SpawnVariantKey = "NECROBINDER_OSTY"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "NECROBINDER_OSTY";
}

/// <summary>无色储君（第 3 层）—— 设计 Key <c>REGENT_COLORLESS</c>。</summary>
public sealed class RegentColorlessBoss : RegentBoss
{
    public RegentColorlessBoss() { SpawnVariantKey = "REGENT_COLORLESS"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "REGENT_COLORLESS";
}

/// <summary>辉星储君（第 3 层）—— 设计 Key <c>REGENT_STAR</c>。</summary>
public sealed class RegentStarBoss : RegentBoss
{
    public RegentStarBoss() { SpawnVariantKey = "REGENT_STAR"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "REGENT_STAR";
}

/// <summary>抉择储君（第 3 层）—— 设计 Key <c>REGENT_CHOICE</c>。</summary>
public sealed class RegentChoiceBoss : RegentBoss
{
    public RegentChoiceBoss() { SpawnVariantKey = "REGENT_CHOICE"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "REGENT_CHOICE";
}

/// <summary>易伤战（第 3 层）—— 设计 Key <c>IRONCLAD_VULN</c>。</summary>
public sealed class IroncladVulnBoss : IroncladBoss
{
    public IroncladVulnBoss() { SpawnVariantKey = "IRONCLAD_VULN"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "IRONCLAD_VULN";
}

/// <summary>巨石战（第 3 层）—— 设计 Key <c>IRONCLAD_BOULDER</c>。</summary>
public sealed class IroncladBoulderBoss : IroncladBoss
{
    public IroncladBoulderBoss() { SpawnVariantKey = "IRONCLAD_BOULDER"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "IRONCLAD_BOULDER";
}

/// <summary>添柴战（第 3 层）—— 设计 Key <c>IRONCLAD_EMBER</c>。</summary>
/// <remarks>
/// ★ v0.2.1262：和华丽猎同一个毛病 —— 这套设计一直没有自己的怪物类
/// （`BossKeys` 里它映射的是基类 `IroncladBoss`），所以控制台 / 抽卡包类模组的
/// 「怪物」列表里找不到「添柴战」，选「铁甲战士」召出来的是基类默认档。
/// 补一个独立子类（逻辑全继承、不挂任何遭遇 ⇒ 正常流程零改动），
/// 显示名用本地化里已有的 <c>IRONCLAD_EMBER_BOSS.title</c>（添柴战，16 语言齐）。
/// </remarks>
public sealed class IroncladEmberBoss : IroncladBoss
{
    public IroncladEmberBoss() { SpawnVariantKey = "IRONCLAD_EMBER"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "IRONCLAD_EMBER";
}

#if STS2_113
/// <summary>塔罗愚（第 3 层）—— 设计 Key <c>FOOL_TAROT</c>。</summary>
public sealed class FoolTarotBoss : FoolBoss
{
    public FoolTarotBoss() { SpawnVariantKey = "FOOL_TAROT"; }

    public override int? TierAct => 2;
    public override string? PinnedVariantKey => "FOOL_TAROT";
}
#endif
