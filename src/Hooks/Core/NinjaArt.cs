namespace CharacterBosses.Core;

/// <summary>
/// ★★ v0.2.1492（用户 2026-12-20：「**蕾忍 boss 的地图图标和头像似乎都是同族小队。让地图图标先用他头像的剪影，
/// 头像用他自己的**」）：蕾忍系那 6 只的**地图徽章**。
///
/// 现状（改之前）：6 只蕾忍的遭遇都不覆写 `BossNodePath` ⇒ 走基类兜底 = 原版 `TheKinBoss` 的占位图
/// （就是「同族小队」那只）；而「头像」（结算 / 历史 / 顶栏那颗）也因为
/// `TopBarBossIconFallbackPatch.CharacterFor` 解析不出角色（蕾忍的角色下标是 7，`BossDefs.All` 里没有）
/// ⇒ 一起退回同族小队。
///
/// 现在（先用「她头像的剪影」，用户原话）：
/// <list type="bullet">
///   <item><b>头像</b> = 蕾忍角色模型自己的 `CharacterModel.IconTexture`
///         （`res://LexNinja2/images/charui/Ninja2.png`，见 `TopBarBossIconFallbackPatch.NinjaCharacterFor`）；</item>
///   <item><b>地图徽章</b> = **那张头像的白色剪影**：`res://CharacterBosses/images/map/ninja_lex`
///         （`.png` + `_outline.png`，由 `tools\art\make-fool-icon.ps1` 从
///          `tools\art\refs\character_icon_ninja2.png` 生成，经 `tools\art\register-map-icon.ps1` 进 PCK）。</item>
/// </list>
/// ⚠ 6 只暂时**共用**这一张剪影（它们本来就是同一个角色 `LexNinja2`）；
///   以后要给每只单独的图标，只要在这里按 key 分开给就行（用户规则「一个图标只对应唯一一只 Boss」）。
/// </summary>
internal static class NinjaArt
{
    /// <summary>地图徽章（`res://…/images/map/ninja_lex`，`.png` + `_outline.png` 两张）。</summary>
    internal const string MapIconSilhouette = "res://CharacterBosses/images/map/ninja_lex";

    /// <summary>蕾忍角色模型的短类型名（6 只 Boss 都是它）。</summary>
    internal const string CharacterTypeName = "LexNinja2";
}
