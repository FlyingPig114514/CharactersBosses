using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace CharacterBosses.Relics;

/// <summary>
/// ★ v0.2.1590（用户 2026-12-23）：「在芒果？？？后面加一个**李家华夫饼？？？**（无实际效果）」。
///
/// 和「芒果？？？」（LexNinja2 的 `FakeMango`）同一路的**纯恶搞遗物**：名字后面带三个问号，什么都不做。
/// ⚠ 用户明确过：**「李家华夫饼？？？」和「李家华夫饼」是两件不同的遗物** ——
///   真正那件是蕾忍包里的 `LeesWaffle`（表里本来就有、紧跟 `FakeMango`），
///   这一件是我们自己新加的冒牌货，只负责占位、让人看一眼笑一下。
///
/// 不进玩家池（`IsAllowed` = false），只由 `ChefNinjaDef` 直接塞进厨忍的遗物表。
/// </summary>
public sealed class ChefFakeWaffle : RelicModel
{
    public override RelicRarity Rarity => RelicRarity.Common;

    /// <summary>借用原版「芒果」的图标（没有自己的美术，也别去加资源）。</summary>
    protected override string IconBaseName => "mango";

    /// <summary>永远不进玩家的遗物池 / 涅奥选项；只当厨忍身上的一件装饰。</summary>
    // ⚠ 0.113.0 起 `RelicModel.IsAllowed` 改成非 virtual，扩展点变成 `IsAllowedInternal`
    //   ⇒ 和 `NeowBlessing` 同一套写法，两个版本各覆盖各的（编译实测 CS0506 / CS0115）。
#if !STS2_113
    public override bool IsAllowed(IRunState runState) => false;
#else
    protected override bool IsAllowedInternal(IRunState runState) => false;
#endif
}
