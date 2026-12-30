using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Encounters;

// 5 个角色 Boss 的遭遇类。类名同样决定本地化 key（IroncladBossEncounter → IRONCLAD_BOSS_ENCOUNTER）。

public abstract class IroncladBossEncounter : CharBossEncounterBase<IroncladBoss>
{
}

/// <summary>
/// **杂耍战** = 第二幕铁甲战士的第二套设计（用户 2026-11-02）。
/// 档位钉死第二幕 ⇒ 控制台 `fight IRONCLAD_JUGGLER_BOSS_ENCOUNTER` 永远打这一套。
/// </summary>
public sealed class IroncladJugglerBossEncounter : IroncladBossEncounter
{
    public override int? TierAct => 1;
}

public abstract class SilentBossEncounter : CharBossEncounterBase<SilentBoss>
{
}

/// <summary>
/// 第二幕「涂毒猎」：地图 Boss 图标用**崩坠（Downfall）**里静默猎手毒流那套
/// （`downfallResources/images/ui/map/icon/silent_poison.png` + `..._outline.png`）。
/// 两个图标文件随 pck 一起打包（见 tools/art/pck_extras.txt）。
/// </summary>
public class SilentEnvenomBossEncounter : SilentBossEncounter
{
    public override string BossNodePath => "res://CharacterBosses/images/map/silent_poison";

    /// <summary>涂毒猎 = 第二幕档位（控制台 `fight SILENT_ENVENOM_BOSS_ENCOUNTER` 永远打这一套）。</summary>
    public override int? TierAct => 1;
}

/// <summary>
/// 第一幕「奇巧猎」（用户 2026-10-26 设计，静默猎手 · 奇巧/弃牌轴）。
/// 地图图标（用户 2026-11-18 指定）：用**塔1崩坠第二幕 Boss「镜像猎」**那张
/// （`downfallResources/images/ui/map/icon/silent_mirror_image.png` + `outline/`），
/// 从崩坠 jar 取出后经 `tools\art\import_proj` 导入、由 `tools\art\pck_extras.txt` 打进 PCK。
/// ⚠ 一个图标只对应一个 Boss：刀猎用 `silent_shiv`，奇巧猎用 `silent_mirror_image`，别共用。
/// </summary>
public class SilentSlyBossEncounter : SilentBossEncounter
{
    public override string BossNodePath => "res://CharacterBosses/images/map/silent_mirror_image";

    /// <summary>奇巧猎 = 第一幕档位（控制台 `fight SILENT_SLY_BOSS_ENCOUNTER` 永远打这一套）。</summary>
    public override int? TierAct => 0;
}

/// <summary>
/// 第三幕「刀猎」：地图 Boss 图标用崩坠里静默猎手小刀流那套
/// （`downfallResources/images/ui/map/icon/silent_shiv.png` + `..._outline.png`）。
/// </summary>
public class SilentShivBossEncounter : SilentBossEncounter
{
    public override string BossNodePath => "res://CharacterBosses/images/map/silent_shiv";

    /// <summary>刀猎 = 第三幕档位（控制台 `fight SILENT_SHIV_BOSS_ENCOUNTER` 永远打这一套）。</summary>
    public override int? TierAct => 2;
}

public abstract class DefectBossEncounter : CharBossEncounterBase<DefectBoss>
{
    // 地图图标（用户 2026-11-18 规则：**一个图标只对应唯一一个 Boss**）：
    // 这里**故意不覆写** ⇒ 走基类兜底的 TheKinBoss 剪影。
    // 三套故障机器人各自覆写自己那颗：黑球机 `defect_void`（一层）、物理机 `defect_bronze_orbs`、
    // 能力机 `defect_focus`；其余（状态机 / 事件机 / 调试遭遇）继续用剪影。
}

public abstract class NecrobinderBossEncounter : CharBossEncounterBase<NecrobinderBoss>
{
}

public abstract class RegentBossEncounter : CharBossEncounterBase<RegentBoss>
{
}

#if STS2_113
/// <summary>
/// **愚者**（0.113 才有的角色）的遭遇。他本身不是「五角色」之一，只有「塔罗愚」这一套设计，
/// 所以这里只做一个基础遭遇 + 一个档位钉死的专属遭遇（用户 2026-11-14 设计，见 docs/plans/boss-fool-tarot.md）。
/// </summary>
public abstract class FoolBossEncounter : CharBossEncounterBase<FoolBoss>
{
}

/// <summary>三层 1 号「塔罗愚」：档位钉死第三幕，控制台 `fight FOOL_TAROT_BOSS_ENCOUNTER` 永远打这一套。</summary>
public class FoolTarotBossEncounter : FoolBossEncounter
{
    public override int? TierAct => 2;

    /// <summary>
    /// 地图节点图标 = **愚者自己的剪影**（用户 2026-11-19：「地图图标不是他的剪影」，截图里是个狼头）。
    ///
    /// 成因：基类 `CharBossEncounterBase&lt;TMonster&gt;.BossNodePath` 在没有专属贴图时会
    /// **借用原版 TheKinBoss 的占位图**，而塔罗愚一直没做过图标 ⇒ 地图上显示的是那只狼。
    ///
    /// 贴图来源（愚者是原版 ST2 角色，Downfall 里没有他的 `avatar_*.png`）：
    /// `res://images/ui/top_panel/character_icon_fool.png`（88×88，尖帽 + 两个尖角 + 绒球 + 遮面），
    /// 用 `tools\art\make-fool-icon.ps1` 化成 512×512 纯白剪影（眼睛挖成两个洞）+ `_outline`，
    /// 再按 `tools\art\import_proj` 那套导入流程生成 ctex 并进 PCK。
    /// </summary>
    public override string BossNodePath => "res://CharacterBosses/images/map/fool_tarot";
}

/// <summary>调试用的「普通战斗」版：三层塔罗愚。</summary>
public sealed class FoolTarotBossNormalEncounter : FoolTarotBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
#endif

#if STS2_111
/// <summary>观者 Boss 的**调试用普通战斗**版（`charbosses_debug.txt` 写 `watcher` 时用）。</summary>
public sealed class WatcherDivinityBossNormalEncounter : WatcherDivinityBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
/// <summary>**观者 Boss 占位**遭遇（用户 2026-11-15；只有装了观者 mod 才会被排进候选表）。</summary>
public class WatcherDivinityBossEncounter : CharBossEncounterBase<WatcherBoss>
{
    public override int? TierAct => 2;

    /// <summary>地图节点图标（`.png` + `_outline.png`，资源在 `res://CharacterBosses/images/map/`）。</summary>
    public override string BossNodePath => "res://CharacterBosses/images/map/watcher_divinity";
}

/// <summary>调试用的「普通战斗」版：三层 Ω观。</summary>
public sealed class WatcherOmegaBossNormalEncounter : WatcherOmegaBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **姆忍**的遭遇（`NINJA_MU`，第二幕）—— v0.2.1386 起本模组自己的实现（native port 阶段 B-4）。
/// 模型 id：`ENCOUNTER.NINJA_MU_BOSS_ENCOUNTER`（v0.2.1403 起和其它 boss 同一套格式）。
/// </summary>
public class NinjaMuBossEncounter : CharBossEncounterBase<NinjaMuBoss>
{
    public override int? TierAct => 1;      // 第二幕

    // ★ v0.2.1492（用户 2026-12-20：「蕾忍 boss 的地图图标和头像似乎都是同族小队。让地图图标先用他头像的剪影」）：
    //   6 只蕾忍共用同一张地图徽章 = **她角色头像（`res://LexNinja2/images/charui/Ninja2.png`）的白色剪影**
    //   （`tools\art\make-fool-icon.ps1` 生成 → `res://CharacterBosses/images/map/ninja_lex`）。
    //   以前不覆写 ⇒ 走基类兜底的原版 TheKinBoss 占位图（就是「同族小队」那只）。
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>恐惧模式的支配：★ v0.2.1555 起统一返回**按幕分层**的「蕾忍的支配」(`LexNinjaDominion`)。</summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

/// <summary>
/// **手忍**的遭遇（`NINJA_HAND`，第二幕）—— v0.2.1385 起本模组自己的实现（native port 阶段 B-3）。
/// 模型 id：`ENCOUNTER.NINJA_HAND_BOSS_ENCOUNTER`（v0.2.1403 起和其它 boss 同一套格式）。
/// </summary>
public class NinjaHandBossEncounter : CharBossEncounterBase<NinjaHandBoss>
{
    public override int? TierAct => 1;      // 第二幕

    /// <summary>地图徽章 = 她头像的剪影（见 <see cref="Core.NinjaArt.MapIconSilhouette"/>）。</summary>
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>恐惧模式的支配：★ v0.2.1555 起统一返回**按幕分层**的「蕾忍的支配」(`LexNinjaDominion`)。</summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

/// <summary>
/// **嘉豪**的遭遇（`NINJA_JIAHAO`，第三幕）—— v0.2.1384 起本模组自己的实现（native port 阶段 B-2）。
/// 模型 id：`ENCOUNTER.NINJA_JIAHAO_BOSS_ENCOUNTER`（v0.2.1403 起和其它 boss 同一套格式）。
/// </summary>
public class NinjaJiahaoBossEncounter : CharBossEncounterBase<NinjaJiahaoBoss>
{
    public override int? TierAct => 2;      // 第三幕

    /// <summary>地图徽章 = 她头像的剪影（见 <see cref="Core.NinjaArt.MapIconSilhouette"/>）。</summary>
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>恐惧模式的支配：★ v0.2.1555 起统一返回**按幕分层**的「蕾忍的支配」(`LexNinjaDominion`)。</summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

/// <summary>
/// **刀忍**的遭遇（`NINJA_BLADE`，第一幕）—— v0.2.1383 起本模组自己的实现（native port 阶段 B-1）。
///
/// ⚠ 模型 id 由类名推出来 ⇒ `ENCOUNTER.NINJA_BLADE_BOSS_ENCOUNTER`（v0.2.1403 起和其它 boss 同一套格式）。
/// </summary>
public class NinjaBladeBossEncounter : CharBossEncounterBase<NinjaBladeBoss>
{
    public override int? TierAct => 0;      // 第一幕

    /// <summary>地图徽章 = 她头像的剪影（见 <see cref="Core.NinjaArt.MapIconSilhouette"/>）。</summary>
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>
    /// 恐惧模式的**支配**：蕾忍的支配 =「玩家一回合打出 3 张攻击牌 ⇒ 所有敌人 +1 力量」。
    /// 阶段 B 期间那只支配模型还是附属注册的（`CharBossesNinja.LexNinjaDominion`）⇒ 这里按名取；
    /// 取不到就交回基类（角色默认支配）。
    /// </summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

/// <summary>
/// **厨忍**的遭遇（`NINJA_CHEF`，第三幕，第五只蕾忍）：v0.2.1382 起的**本模组实现**。
///
/// ⚠ 类名必须是 `NinjaChefBossEncounter` —— 模型 id 由类名推出来（`ENCOUNTER.NINJA_CHEF_BOSS_ENCOUNTER`），
///   而本地化 / 控制台指令 / 败北彩蛋（`NINJA_CHEF_BOSS_ENCOUNTER.loss_cooked`）全认这个 id。
/// 控制台：`fight NINJA_CHEF_BOSS_ENCOUNTER`。
/// </summary>
public class NinjaChefBossEncounter : CharBossEncounterBase<NinjaChefBoss>
{
    public override int? TierAct => 2;      // 第三幕

    // 地图徽章：6 只蕾忍暂时共用**她头像的剪影**（用户 2026-12-20：「让地图图标先用他头像的剪影」）
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>
    /// 恐惧模式的支配：★ v0.2.1560（用户 2026-12-23：「让砂忍和厨忍也用 3 层的恐惧支配」）
    /// 统一返回**按幕分层**的「蕾忍的支配」(`LexNinjaDominion`)。
    /// ⚠ 以前这里**没覆写** ⇒ 走基类 `CharBossEncounterBase.GetDominion()`，而基类是按
    ///   「角色号 → 角色支配」查表，蕾忍的角色号是 7、表里没有 ⇒ 返回 **null** ⇒ 这一幕
    ///   **完全没有支配**（游戏会打 `… which doesn't have any dominion set!`）。
    /// </summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

/// <summary>
/// **砂忍**的遭遇（`NINJA_SAND`，第三幕 3 号，第六只蕾忍）—— v0.2.1406 起**本模组自己的实现**
/// （native port 阶段 F；作者：虚空大队友 `CharBossesSand` v0.1.13 → v0.1.16）。
///
/// ⚠ 模型 id 由类名推出来 ⇒ `ENCOUNTER.NINJA_SAND_BOSS_ENCOUNTER`（和另外 5 只蕾忍同一套格式；
///   作者附属那套叫 `SAND_NINJA_ENCOUNTER`）。
/// 控制台：`fight NINJA_SAND_BOSS_ENCOUNTER`。
/// </summary>
public class NinjaSandBossEncounter : CharBossEncounterBase<NinjaSandBoss>
{
    public override int? TierAct => 2;      // 第三幕

    /// <summary>地图徽章 = 她头像的剪影（见 <see cref="Core.NinjaArt.MapIconSilhouette"/>）。</summary>
    public override string BossNodePath => Core.NinjaArt.MapIconSilhouette;

#if STS2_113
    /// <summary>
    /// 恐惧模式的支配：★ v0.2.1560（用户 2026-12-23：「让砂忍和厨忍也用 3 层的恐惧支配」）
    /// 改成和刀忍 / 手忍 / 姆忍 / 嘉豪一样的**按幕分层**那条（`LexNinjaDominion`）。
    ///
    /// 历史：v0.2.1407 起这里返回的是砂忍**自己的** `SandNinjaDominion`
    /// （照作者 v0.1.16 的 `SandDominion`：玩家每打出 1 张牌 ⇒ 所有敌人各 +1 层沙壁）。
    /// 那条支配模型**类名与 id 都保留**（`DOMINION.SAND_NINJA_DOMINION`），只是遭遇不再返回它
    /// ⇒ 沙壁的「每打 1 张牌堆 1 层」不再由支配给；
    /// **砂忍自己的牌 / 能力给的沙壁照旧**（`SandNinjaPowers` / `SandNinjaMechanics` 一个字没动）。
    /// </summary>
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            var id = ModelDb.GetId(typeof(LexNinjaDominion));
            if (id != null)
            {
                var dom = ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
                if (dom != null) return dom;
            }
        }
        catch { /* 忽略，回落基类 */ }
        return base.GetDominion();
    }
#endif
}

// ── ★ v0.2.1404（用户 2026-12-18：「让蕾忍与其它 boss 格式一致」）───────────────
//   其它每一只 boss 除了「Boss 房版」还有一个**调试用「普通战斗房版」**（`*_BOSS_NORMAL_ENCOUNTER`：
//   `RoomType => RoomType.Monster`，战斗生成在普通怪物房、不进 Boss 房）⇒ 5 只蕾忍也补齐，
//   这样它们的模型 id 集合和别的 boss 完全同构：
//     `NINJA_<名字>_BOSS` / `NINJA_<名字>_BOSS_ENCOUNTER` / `NINJA_<名字>_BOSS_NORMAL_ENCOUNTER`
public sealed class NinjaBladeBossNormalEncounter : NinjaBladeBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
public sealed class NinjaHandBossNormalEncounter : NinjaHandBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
public sealed class NinjaMuBossNormalEncounter : NinjaMuBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
public sealed class NinjaJiahaoBossNormalEncounter : NinjaJiahaoBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
public sealed class NinjaChefBossNormalEncounter : NinjaChefBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}
// ★ v0.2.1406：砂忍（第六只蕾忍）的「普通战斗房版」——和其它 boss / 5 只蕾忍同构。
public sealed class NinjaSandBossNormalEncounter : NinjaSandBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// 三层 2 号「**Ω观**」遭遇（用户 2026-11-16）。
/// 与「神格观」同一个观者角色、不同设计（阿尔法/贝塔/欧米伽 + 特殊效果「斋戒」）⇒ 走 `ExtraVariants[2]`。
/// 控制台：`fight WATCHER_OMEGA_BOSS_ENCOUNTER`。
/// </summary>
public class WatcherOmegaBossEncounter : CharBossEncounterBase<WatcherOmegaBoss>
{
    public override int? TierAct => 2;

    // 地图图标（用户 2026-11-18 规则：一个图标只对应唯一一个 Boss）：
    // Ω观**不覆写** ⇒ 走基类兜底的剪影；`watcher_divinity` 只留给神格观自己用。
}

/// <summary>调试用的「普通战斗」版：二层 1 号「印牌观」。</summary>
public sealed class WatcherCreateBossNormalEncounter : WatcherCreateBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **二层 1 号「印牌观」**（设计 Key `WATCHER_CREATE`，用户 2026-11-16）：
/// 观者角色 + 「武器库 / 创世之柱」印牌流 + 特殊效果「操控现实」。
/// 控制台：`fight WATCHER_CREATE_BOSS_ENCOUNTER`。
/// </summary>
public class WatcherCreateBossEncounter : CharBossEncounterBase<WatcherCreateBoss>
{
    public override int? TierAct => 1;      // 第二幕

    // 地图图标（用户 2026-11-18 规则：一个图标只对应唯一一个 Boss）：
    // **不覆写** ⇒ 走基类兜底的剪影；`watcher_divinity` 只留给神格观自己用。
}

/// <summary>调试用的「普通战斗」版：二层 2 号「保留观」。</summary>
public sealed class WatcherRetainBossNormalEncounter : WatcherRetainBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **二层 2 号「保留观」**（设计 Key `WATCHER_RETAIN`，用户 2026-11-17）：
/// 观者角色 + 保留牌流（确立基础 / 时之沙 / 旋转打击 / 坚韧）+ 特殊效果「确立基础」。
/// 控制台：`fight WATCHER_RETAIN_BOSS_ENCOUNTER`。
/// </summary>
public class WatcherRetainBossEncounter : CharBossEncounterBase<WatcherRetainBoss>
{
    public override int? TierAct => 1;      // 第二幕

    // 地图图标（用户 2026-11-18 规则：一个图标只对应唯一一个 Boss）：
    // **不覆写** ⇒ 走基类兜底的剪影；`watcher_divinity` 只留给神格观自己用。
}

/// <summary>调试用的「普通战斗」版：一层 1 号「预见观」。</summary>
/// <summary>调试用的「普通战斗」版：三层 3 号「红蓝观」。</summary>
public sealed class WatcherRushdownBossNormalEncounter : WatcherRushdownBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **三层 3 号「红蓝观」**（设计 Key `WATCHER_RUSHDOWN` = 猛虎下山，用户 2026-11-18）：
/// 观者角色 + 红蓝姿态无限流 + 特殊效果「节制」（`Powers.BossTemperancePower`）。
/// 控制台：`fight WATCHER_RUSHDOWN_BOSS_ENCOUNTER`。
///
/// 地图图标：**先走剪影占位** —— 用户指定的 `watcher_wrath`（一代愤怒观）图已从崩坠 jar 取出，
/// 但还没打进 PCK（见 `tools/art/downfall/watcher_wrath*.png`）⇒ 等打进后再覆写 `BossNodePath`。
/// </summary>
public class WatcherRushdownBossEncounter : CharBossEncounterBase<WatcherRushdownBoss>
{
    public override int? TierAct => 2;      // 三层
}

public sealed class WatcherForesightBossNormalEncounter : WatcherForesightBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **一层 1 号「预见观」**（设计 Key `WATCHER_FORESIGHT`，用户 2026-11-17）：
/// 观者角色 + 预见/先见之明流（涅槃 / 天眼 / 斩破命运 / 美琅脂）+ 特殊效果「通晓万物」。
/// 控制台：`fight WATCHER_FORESIGHT_BOSS_ENCOUNTER`。
/// </summary>
public class WatcherForesightBossEncounter : CharBossEncounterBase<WatcherForesightBoss>
{
    public override int? TierAct => 0;      // 第一幕

    // 地图图标（用户 2026-11-18 规则：一个图标只对应唯一一个 Boss）：
    // **不覆写** ⇒ 走基类兜底的剪影；`watcher_divinity` 只留给神格观自己用。
}

public sealed class WatcherFlurryBossNormalEncounter : WatcherFlurryBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// **一层 2 号「疾风观」**（设计 Key `WATCHER_FLURRY` = 疾风连击 Flurry of Blows，用户 2026-11-23）：
/// 观者角色 + 疾风连击/以手拒之/斋戒 的攻防节奏 + 特殊效果「疾风连击」（给玩家叠「力竭」）。
/// 控制台：`fight WATCHER_FLURRY_BOSS_ENCOUNTER`。
/// </summary>
public class WatcherFlurryBossEncounter : CharBossEncounterBase<WatcherFlurryBoss>
{
    public override int? TierAct => 0;      // 第一幕

    // 地图图标：同上，**不覆写** ⇒ 走基类兜底剪影（一个图标只对应唯一一个 Boss）。
}
#endif
// ── 调试专用的「普通战斗」版本 ──
// 调试开关换进来的战斗如果仍是 RoomType.Boss，打赢后会走 Boss 结算（第一幕的 Boss 一死就直接进下一幕）。
// 这几个子类只把房间类型改成 Monster，于是它就是个普通战斗：给普通奖励、能继续走这一层的地图。

public sealed class IroncladBossNormalEncounter : IroncladBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>
/// 调试用的「普通战斗」版：三层 3 号「添柴战」（`IRONCLAD_EMBER`）。
/// 照同文件里其它 `*BossNormalEncounter` 的写法：只把房间类型改成 Monster，
/// 这样打完不会走 Boss 结算（第一/二幕的 Boss 一死就直接进下一幕），可以原地反复测。
/// </summary>
public sealed class IroncladEmberBossNormalEncounter : IroncladEmberBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

public sealed class SilentBossNormalEncounter : SilentBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>调试用的「普通战斗」版：第二幕涂毒猎（带自己的地图图标）。</summary>
public sealed class SilentEnvenomBossNormalEncounter : SilentEnvenomBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>调试用的「普通战斗」版：第一幕奇巧猎（带自己的地图图标）。</summary>
public sealed class SilentSlyBossNormalEncounter : SilentSlyBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>调试用的「普通战斗」版：第三幕刀猎（带自己的地图图标）。</summary>
public sealed class SilentShivBossNormalEncounter : SilentShivBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

public sealed class DefectBossNormalEncounter : DefectBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

public sealed class NecrobinderBossNormalEncounter : NecrobinderBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

public sealed class RegentBossNormalEncounter : RegentBossEncounter
{
    public override RoomType RoomType => RoomType.Monster;
}

/// <summary>「角色 Boss 遭遇」的公共实现：单一怪物、Boss 房、地图图标用占位图。</summary>
public abstract class CharBossEncounterBase<TMonster> : EncounterModel, Core.IBossTierPin
    where TMonster : MonsterModel
{
    /// <summary>
    /// 把强度档位钉死在第几幕（见 <see cref="Core.IBossTierPin"/>）。
    /// 默认 <c>null</c> = 不钉死，按当前幕数走 —— 也就是正常流程的行为，一个字都不改。
    /// 只有给控制台用的「一 Boss 一 id」遭遇才会覆盖它。
    /// </summary>
    public virtual int? TierAct => null;

    /// <summary>
    /// 战场缩放。<c>NCombatRoom</c> 会把整个<b>场景容器</b>（双方角色 + 地面）按这个值缩放，
    /// 所以 0.8 = 双方一起变小、战场看起来更大 —— 原版大怪（帝王蟹那类）就是用这个拉远的。
    /// 小于 1 时原版还会顺带把「可用宽度」按 <c>960 / scaling</c> 放宽（见 <c>PositionEnemies</c>）。
    /// 角色立绘是按玩家尺寸画的，直接当敌人会占满整个竖屏，所以这里统一拉远一点。
    /// </summary>
    public const float ArenaScale = 0.80f;

    /// <summary>
    /// 多人时的战场缩放 —— **和单人一样用 0.80**。
    /// 之前试过 0.62 想让角色显得更小，但原版背景图有尺寸上限，拉太远会露出背景之外的黑边（用户实测截图），
    /// 所以战场保持 0.80，改成把**我们自己的 UI（卡牌/遗物/能量/辉星）**按同比例缩小来腾空间。
    /// </summary>
    public const float MultiArenaScale = ArenaScale;

    /// <summary>整场战斗垂直微调（负 = 场景往上，给下方手牌留空间）。</summary>
    public const float ArenaOffsetY = -20f;

    public override RoomType RoomType => RoomType.Boss;

    public override float GetCameraScaling()
        => Core.MultiBossPlan.WantsSecondBoss(out _) ? MultiArenaScale : ArenaScale;

    public override Vector2 GetCameraOffset() => new Vector2(0f, ArenaOffsetY);

    /// <summary>
    /// 地图上的 Boss 节点图标：**复用原版 Boss 的占位图标**。
    /// 以前拼的是 <c>.../{自己的 id}_icon</c>，而我们的遭遇没有对应贴图，
    /// 于是地图上直接报「Failed to load resource」并且 Boss 节点不显示（用户实测：一层 boss 不见了）。
    /// </summary>
    public override string BossNodePath
        => ModelDb.Encounter<MegaCrit.Sts2.Core.Models.Encounters.TheKinBoss>()?.BossNodePath
           ?? base.BossNodePath;

    public override IEnumerable<MonsterModel> AllPossibleMonsters =>
        new[] { ModelDb.Monster<TMonster>() };

    /// <summary>
    /// **恐惧模式（Dread）的「支配」**（用户 2026-11-13）。
    ///
    /// 反编译 `DreadRunModel.ApplyCurrentDominion()`：它取 `Act.BossEncounter ?? SecondBossEncounter`
    /// 的 <c>GetDominion()</c> 塞进 `RunState.Dominion`，而进 **Boss 房**时会被
    /// `RemoveDominionIfRoomIsBoss` 清掉 ⇒ 支配只在**本幕的普通房间**生效。
    /// 我们替换了每一幕的 Boss 遭遇 ⇒ 必须自己按「本幕 Boss 属于哪个原版角色」返回一个，
    /// 否则恐惧模式里游戏会打 `... which doesn't have any dominion set!`（等于没有支配）。
    /// 非恐惧模式下游戏根本不会问这个（`GetDominion()` 只被 DreadRunModel 调用）。
    /// </summary>
#if STS2_113
    // ⚠ `EncounterModel.GetDominion()` 是 0.113.0 才加的虚方法（恐惧模式用的）⇒ 只在 111 构建里覆盖。
    public override MegaCrit.Sts2.Core.Models.Dread.DominionModel? GetDominion()
    {
        try
        {
            string? key = null;
            try { key = BossKeys.KeyOfEncounter(this); } catch { key = null; }
            int ch = BossKeys.CharacterOf(key);
            Type? dominion = ch switch
            {
                Core.DreadCharacters.Ironclad => typeof(Core.IroncladDominion),
                Core.DreadCharacters.Silent => typeof(Core.SilentDominion),
                Core.DreadCharacters.Defect => typeof(Core.DefectDominion),
                Core.DreadCharacters.Necrobinder => typeof(Core.NecrobinderDominion),
                Core.DreadCharacters.Regent => typeof(Core.RegentDominion),
                Core.DreadCharacters.Fool => typeof(Core.FoolDominion),
                Core.DreadCharacters.Watcher => typeof(Core.WatcherDevotionDominion),
                _ => null,
            };
            if (dominion == null) return null;
            var id = ModelDb.GetId(dominion);
            if (id == null) return null;
            return ModelDb.GetById<MegaCrit.Sts2.Core.Models.Dread.DominionModel>(id);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取恐惧模式支配失败: " + e.Message);
            return null;
        }
    }
#endif

    protected override IReadOnlyList<(MonsterModel, string?)> GenerateMonsters()
    {
        // ★ v0.2.418（用户实测：`fight DEFECT_EVENT_BOSS_ENCOUNTER` 依然打成能力机）：
        //   变体判定（哪套卡组/遗物/剧本/特殊效果）是在**下面 `ModelDb.Monster<T>().ToMutable()`
        //   以及随后的影子 Player 建立时**就要用的，而那一刻 `CombatManager.state.Encounter`
        //   **还没赋值** ⇒ `CurrentEncounterEntry()` 读到 null ⇒ 退化成「按种子 50/50」，
        //   控制台点名也不管用。这里在**造怪物之前**先把本场遭遇记下来（一行，必定执行）。
        try { Core.BossLineups.NoteFightEncounter(Id?.Entry); } catch { /* 忽略 */ }

        string? myKey = null;
        try { myKey = BossKeys.KeyOfEncounter(this); } catch { myKey = null; }

        var list = new List<(MonsterModel, string?)>(1);
        var main = ModelDb.Monster<TMonster>().ToMutable();
        // ★ v0.2.333：把「这只是哪一套设计」写在怪物实例上（死亡提示 / 跟踪锁定的名字 / 地图徽章
        //   都靠它，不再依赖「按 (角色, 幕) 重算变体」—— 死亡那一刻 CombatState 已经变了，重算会落到主变体）。
        if (main is Monsters.CharBossMonster mainBoss && !string.IsNullOrEmpty(myKey))
            mainBoss.SpawnVariantKey = myKey;
        // ★ v0.2.1614：这只是「本场的主 Boss」（多人时还有伙伴 Boss 一起上场；背景按主 Boss 的角色走）。
        if (main is Monsters.CharBossMonster mainBossFlag) mainBossFlag.IsMainBossOfFight = true;
        list.Add((main, (string?)null));

        // 多人：这一幕同时上**多只** Boss（数量 = 玩家数，见 Core/MultiBossPlan.PartnersFor）。
        // 单人时 PartnersFor 返回空列表，遭遇仍然只造一只 —— 与改动前完全一致。
        try
        {
            foreach (var (key, mate) in Core.MultiBossPlan.PartnersForWithKeys(myKey))
            {
                if (mate == null) continue;
                if (mate is Monsters.CharBossMonster mateBoss && !string.IsNullOrEmpty(key))
                    mateBoss.SpawnVariantKey = key;
                list.Add((mate, (string?)null));
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 伙伴 Boss 上场失败: " + e.Message);
        }

        // ★ 决定性诊断行（用户 2026-10-30 的不同步：房主 2 只、客人 1 只 ⇒ 校验和对不上）：
        //   这一行由**每台机器各自**打，列出本机为这个遭遇造出来的怪物。两端条数/顺序不一致，
        //   就是「多 Boss 生成」分叉，之后的所有差异（锁定图标数量、AI 的 RNG 计数…）都只是它的后果。
        try
        {
            Logger.Log($"[CharBoss] ※本机生成※ {Id.Entry} → 怪物 {list.Count} 只 " +
                       $"[{string.Join(",", list.Select(m => m.Item1?.Id.Entry ?? "?"))}]");
        }
        catch { /* 诊断失败不影响战斗 */ }

        // 行动顺序 = **这个列表的顺序**（原版按敌人列表次序逐个行动），
        // 而站位也恒等于这个顺序（`BossEnemySpreadPatch.PlacementRank` 取 `Enemies` 下标）
        // ⇒ 这里的排序**就是**玩家看到的左右顺序。
        //
        // ⚠ 用户 2026-10-29：「我记得 2 层行动顺序不是 猎 骨 机 战 储 吗？怎么现在战士在故障机器人前面？」
        //   原因是以前按**左右分组**排（`LeftRank`：静默/亡灵/铁甲 = 左、故障/储君 = 右）——
        //   铁甲被算进「左组」，于是无论剧本怎么排，**战士永远在故障机器人前面**。
        //   现在改成**按职业的固定次序**。
        //
        // ★★ v0.2.995（用户 2026-11-28 定的新次序，逐字）：
        //     1、2 幕：**猎 → 机 → 观 → 愚 → 骨 → 战 → 储**
        //     3 幕  ：**猎 → 机 → 观 → 愚 → 骨 → 储 → 战**
        //   与旧版相比：故障机器人提到亡灵契约师前面；**观者、愚者从「其它」档提到第三/第四位**
        //   （以前它们落在 `_ => 5` 兜底档、永远排最右，用户明确说那样不对）；
        //   3 幕保留「易伤战在储君后面」这条老设计。
        //   ⚠ 观者/愚者的判断用**基类**（`WatcherBoss` / `FoolBoss`），这样 6 个观者变体、
        //     塔罗愚都能一并命中（它们的派生类都直接继承这两个基类）。
        if (list.Count >= 2)
        {
            try
            {
                int act = CurrentActIndex();
                var roster = BossKeys.RosterFor(act);
                // ★ 2026-11-05（用户：不再限制每层同种 Boss 数量 ⇒ 同场可能出现两只同角色，例如刀猎 + 炼药猎）：
                //   同角色并列时再按**阵容编号**定先后（编号小的在左、先行动），保证两端一致且可复现。
                list.Sort((a, b) =>
                {
                    int ra = StationRank(act, a.Item1);
                    int rb = StationRank(act, b.Item1);
                    if (ra != rb) return ra.CompareTo(rb);
                    return RosterNumberOf(roster, a.Item1).CompareTo(RosterNumberOf(roster, b.Item1));
                });
                Logger.Log($"[CharBoss] 多 Boss 行动顺序（按职业次序 + 同角色按编号，第 {act + 1} 幕）：" +
                           $"{string.Join(" → ", list.ConvertAll(x => x.Item1.Id.Entry))}");
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 多 Boss 行动顺序排序失败: " + e.Message);
            }
        }

        return list;
    }

    /// <summary>当前幕数（拿不到按 0 = 第一幕）。</summary>
    private static int CurrentActIndex()
    {
        try { return Core.MultiBossPlan.RunStateOrNull()?.CurrentActIndex ?? 0; }
        catch { return 0; }
    }

    /// <summary>
    /// 这只 Boss 在**本幕候补表里的编号**（0 起；拿不到返回 99 = 排最后）。
    /// 用途：同场出现两只同角色（刀猎 + 炼药猎、能力机 + 状态机…）时的先后次序。
    /// 键来自怪物实例上的 <c>SpawnVariantKey</c>（生成时就写好了，见 <c>GenerateMonsters</c>）。
    /// </summary>
    private static int RosterNumberOf(string[] roster, MonsterModel? monster)
    {
        try
        {
            if (roster == null || roster.Length == 0) return 99;
            string? key = (monster as Monsters.CharBossMonster)?.SpawnVariantKey;
            if (string.IsNullOrEmpty(key)) return 99;
            int i = Array.IndexOf(roster, key);
            return i >= 0 ? i : 99;
        }
        catch { return 99; }
    }

    /// <summary>
    /// 职业的固定站位/行动次序（越小越靠左、越先行动）。
    ///
    /// 用户 2026-10-29 口径：**猎 → 骨 → 机 → 战 → 储**
    /// （「我记得 2 层行动顺序不是猎骨机战储吗」）。
    /// 第三幕保留老设计「易伤战永远最右」⇒ 猎 → 机 → 骨 → 储 → 战。
    /// </summary>
    private static int StationRank(int act, MonsterModel? monster)
    {
        try
        {
            // ★ v0.2.1389（用户）：「联机时不论哪层都让蕾忍是最右侧（最晚出手）的 boss」
            //   ⇒ 给蕾忍系一个比任何职业都大的排位值（9）；任何一幕都先在这里返回。
            if (Core.NinjaBossRules.IsNinjaFamilyBoss(monster)) return 9;
            if (act >= 2)
            {
                // 3 幕：猎 → 机 → 观 → 愚 → 骨 → 储 → 战（用户 2026-11-28）
                return monster switch
                {
                    SilentBoss => 0,
                    DefectBoss => 1,
                    WatcherBoss => 2,
#if STS2_113
                    FoolBoss => 3,          // 愚者是 0.113 才有的角色 ⇒ 只有 113 构建有这类
#endif
                    NecrobinderBoss => 4,
                    RegentBoss => 5,
                    IroncladBoss => 6,
                    _ => 7,
                };
            }
            // 1、2 幕：猎 → 机 → 观 → 愚 → 骨 → 战 → 储（用户 2026-11-28；
            // 目前 1、2 幕还没有愚者 Boss，次序先留着，以后加了自动就位）
            return monster switch
            {
                SilentBoss => 0,
                DefectBoss => 1,
                WatcherBoss => 2,
#if STS2_113
                FoolBoss => 3,              // 同上：愚者只存在于 113 构建
#endif
                NecrobinderBoss => 4,
                IroncladBoss => 5,
                RegentBoss => 6,
                _ => 7,
            };
        }
        catch { return 7; }
    }
}

/// <summary>
/// 「第 N 幕的 Boss 换谁」的登记处。★用户设计 Boss 时改这里。
///
/// 映射是**按原版 Boss 槽位**做的（不是随机）：每一幕原本有 3 个候选 Boss，
/// 第 j 个候选槽固定换成 <see cref="ActTable"/> 里给的角色。
/// 好处是无需随机种子就完全确定 —— 同一个存档里地图上显示的和实际打到的必然一致，
/// 而且同一幕的三个槽不会撞成同一个角色。
/// 强度档不用在这里写：怪物自己会读当前幕数（见 CharBossMonster.ActIndex）。
/// </summary>
public static class CharBossEncounters
{
    /// <summary>「第 4 幕及以后不覆盖」这条日志每幕只打一次。</summary>
    private static readonly HashSet<int> ActBeyondOurScopeLogged = new();

    /// <summary>「共用匹配池」抽取结果的日志每 (幕, 场) 只打一次。</summary>
    private static readonly HashSet<(int Act, int Fight)> SharePoolLogged = new();

    /// <summary>★ v0.2.1043：「角色 Boss 一定不替换」的日志每幕只打一次。</summary>
    private static readonly HashSet<int> NeverReplaceLogged = new();

    /// <summary>
    /// 换了一局（种子变了）就把「共用匹配池：这一场抽到…」的去重表清掉。
    /// v0.2.285：以前这张表**整个进程只记一次**，玩家在同一进程里开第二局就再也看不到抽取日志，
    /// 出问题时（用户 2026-10-31「共用匹配池好像不起作用」）根本没法确认到底抽了哪边。
    /// </summary>
    internal static void ResetSharePoolLog()
    {
        try { SharePoolLogged.Clear(); } catch { /* 忽略 */ }
    }


    /// <summary>「客人端同步槽位还是原版 ⇒ 先按确定性规则算」这条日志每 (幕, 场) 只打一次。</summary>
    private static readonly HashSet<(int Act, bool Second)> GuestPendingFollowLogged = new();

    /// <summary>客人端跟随房主时用来防重入（`SecondBossEncounter` 的 getter 是我们补过的）。</summary>
    [ThreadStatic] private static bool InGuestFollow;

    /// <summary>安全地读「第二槽」的原始值（避免客人分支里再触发 getter 补丁造成递归）。</summary>
    private static EncounterModel? SafeSecondBossEncounter(MegaCrit.Sts2.Core.Models.ActModel act)
    {
        try { return act.SecondBossEncounter; }
        catch { return null; }
    }

    /// <summary>角色下标：0 铁甲战士 / 1 静默猎手 / 2 故障机器人 / 3 亡灵契约师 / 4 储君。</summary>
    private static readonly Lazy<EncounterModel?[]> Encounters = new(() => new EncounterModel?[]
    {
        ModelDb.Encounter<IroncladAngerBossEncounter>(),
        ModelDb.Encounter<SilentEnvenomBossEncounter>(),
        ModelDb.Encounter<DefectClawBossEncounter>(),
        ModelDb.Encounter<NecrobinderFleshBossEncounter>(),
        ModelDb.Encounter<RegentColorlessBossEncounter>(),
    });

    /// <summary>调试开关用的「普通战斗」版本，下标与 <see cref="Encounters"/> 一一对应。</summary>
    private static readonly Lazy<EncounterModel?[]> DebugEncounters = new(() => new EncounterModel?[]
    {
        ModelDb.Encounter<IroncladBossNormalEncounter>(),
        ModelDb.Encounter<SilentBossNormalEncounter>(),
        ModelDb.Encounter<DefectBossNormalEncounter>(),
        ModelDb.Encounter<NecrobinderBossNormalEncounter>(),
        ModelDb.Encounter<RegentBossNormalEncounter>(),
#if STS2_111
#if STS2_113
        ModelDb.Encounter<FoolTarotBossNormalEncounter>(),   // 愚者：调试开关写 fool 时用（107 没有这个角色）
#endif
#if STS2_111
        // ⚠ 2026-11-16：`DebugMode.CharacterKeys` 里 `watcher` 是下标 6，而这个数组以前只到 6 项（0..5）
        //   ⇒ 写 `watcher` 会越界、`ForDebug()` 回退成 `all[0]`＝铁甲战士（用户实测「第一场变成了易伤战」）。
        //   现在把观者这一项补上，下标才对得上。
        ModelDb.Encounter<WatcherDivinityBossNormalEncounter>(),
#endif
#endif
    });

    /// <summary>
    /// 「一只 Boss 一个 id」的遭遇（档位钉死，见 <see cref="Core.IBossTierPin"/>）。
    /// **正常流程与控制台用的是同一批**（用户 2026-10-23：「以控制台为准」）：
    /// `ForVanillaBoss` 直接返回这里对应 (角色, 幕) 的那个，于是地图上的名字、
    /// 顶栏图标、死亡提示全都是设计名（愤怒战 / 灵魂骨 / 无色储君…），
    /// `fight &lt;id&gt;` 打到的也是同一个遭遇。
    /// </summary>
    private static readonly Lazy<EncounterModel?[]> TierEncounters = new(() => new EncounterModel?[]
    {
        ModelDb.Encounter<IroncladAngerBossEncounter>(),
        ModelDb.Encounter<IroncladStrikeBossEncounter>(),    // 一层铁甲第二套设计「打击战」（用户 2026-11-07）
        ModelDb.Encounter<IroncladVulnBossEncounter>(),
  ModelDb.Encounter<IroncladBoulderBossEncounter>(),
        // 三层 3 号「添柴战」（Key `IRONCLAD_EMBER`，用户 2026-11-29）——
        // ⚠ 必须登记在这张表里：`OurEncounterIconPaths.IsOurEncounter()` 就是遍历它建白名单的，
        //   漏登记的表现不是「打不出来」，而是地图徽章 / 顶栏 / 结算图标退回原版占位图。
        ModelDb.Encounter<IroncladEmberBossEncounter>(),
        ModelDb.Encounter<SilentEnvenomBossEncounter>(),
        // 二层静默猎手的第二套设计（涂毒猎 / 蛇眼猎，用户 2026-11-03）
        ModelDb.Encounter<SilentSneckoBossEncounter>(),
        ModelDb.Encounter<SilentSlyBossEncounter>(),
        ModelDb.Encounter<SilentSnakebiteBossEncounter>(),    // 一层静默猎手第二套设计「蛇咬猎」（用户 2026-11-08）
        ModelDb.Encounter<DefectDarkBossEncounter>(),
        ModelDb.Encounter<IroncladBloodBossEncounter>(),
        // 二层铁甲战士的第二套设计（放血战 / 杂耍战，用户 2026-11-02）
        ModelDb.Encounter<IroncladJugglerBossEncounter>(),
        ModelDb.Encounter<SilentShivBossEncounter>(),
        ModelDb.Encounter<DefectAiBossEncounter>(),
        // 三层故障机器人的第二套设计（能力机 / 事件机，用户 2026-11-03）
        ModelDb.Encounter<DefectEventBossEncounter>(),
        ModelDb.Encounter<DefectClawBossEncounter>(),
        ModelDb.Encounter<DefectStatusBossEncounter>(),      // 三层故障机器人第三套设计「状态机」        ModelDb.Encounter<DefectThunderBossEncounter>(),     // 一层故障机器人第二套设计「电球机」（用户 2026-11-05）
        ModelDb.Encounter<DefectRainbowBossEncounter>(),     // 二层故障机器人第二套设计「彩虹机」（用户 2026-11-07）
        ModelDb.Encounter<RegentMinionBossEncounter>(),      // 二层储君第三套设计「仆从储」（用户 2026-11-05）
        ModelDb.Encounter<NecrobinderDoomBossEncounter>(),
        ModelDb.Encounter<NecrobinderSoulBossEncounter>(),
        ModelDb.Encounter<NecrobinderEradicateBossEncounter>(),
        // 三层亡灵契约师的第二套设计（根除骨 / 养手骨，用户 2026-11-03）
        ModelDb.Encounter<NecrobinderOstyBossEncounter>(),
        ModelDb.Encounter<RegentDebrisBossEncounter>(),
        ModelDb.Encounter<RegentForgeBossEncounter>(),
        // 二层储君的第二套设计（铸剑储君 / 征服者储君，用户 2026-11-02）
        ModelDb.Encounter<RegentKingBossEncounter>(),
        ModelDb.Encounter<RegentColorlessBossEncounter>(),
        // 三层静默猎手的第二套设计（刀猎 / 炼药猎 50/50）
        ModelDb.Encounter<SilentBrewerBossEncounter>(),
        // 三层储君的第二套设计（无色储君 / 辉星储 50/50，用户 2026-10-28）
        ModelDb.Encounter<RegentStarBossEncounter>(),
        // 三层储君的第三套设计「抉择储」（用户 2026-11-10）
        ModelDb.Encounter<RegentChoiceBossEncounter>(),
        // 一层储君的第二套设计（碎屑储君 / **轰击储**，用户 2026-11-04）
        ModelDb.Encounter<RegentBombardBossEncounter>(),
        // ★ v0.2.582（用户 2026-11-11：「第二个 boss 有可能显示原版的 boss 图标…这个 boss 是华丽猎，
        //   是不是还有新 boss 也是这样？」）：下面这三个遭遇**类早就存在**、`BossKeys.EncounterOf`
        //   也认得它们，但一直**漏登记在这张表里**。后果不是「打不出来」，而是**图标**：
        //   `OurEncounterIconPaths.IsOurEncounter()` 就是遍历这张表建白名单的 ⇒ 这三只被判成
        //   「不是我们的遭遇」⇒ `Patches/BossMapPointCharacterIconPatch` 直接 return（地图徽章保持
        //   原版 TheKinBoss 占位图，看着就是「原版的 boss 图标」），`EncounterIconPathPatch.Fix`
        //   也不接管（顶栏/结算/历史那几处同理）。
        ModelDb.Encounter<SilentGrandFinaleBossEncounter>(),   // 三层猎人 3 号：华丽猎（用户 2026-11-09）
        ModelDb.Encounter<NecrobinderFleshBossEncounter>(),    // 一层亡灵 2 号：血肉骨（用户 2026-11-10）
        ModelDb.Encounter<NecrobinderEtherealBossEncounter>(), // 二层亡灵 2 号：虚无骨（用户 2026-11-09）
#if STS2_111
#if STS2_113
        ModelDb.Encounter<FoolTarotBossEncounter>(),           // 三层 12 号：塔罗愚（愚者，用户 2026-11-14）
#endif
        ModelDb.Encounter<WatcherDivinityBossEncounter>(),             // 三层 1 号：神格观（只有装了观者 mod 才会进候选表）
        ModelDb.Encounter<WatcherOmegaBossEncounter>(),                // 三层 2 号：Ω观（用户 2026-11-16）
        ModelDb.Encounter<WatcherCreateBossEncounter>(),                // 二层 1 号：印牌观（用户 2026-11-16）
        ModelDb.Encounter<WatcherRetainBossEncounter>(),                // 二层 2 号：保留观（用户 2026-11-17）
        ModelDb.Encounter<WatcherForesightBossEncounter>(),             // 一层 1 号：预见观（用户 2026-11-17）
        ModelDb.Encounter<WatcherFlurryBossEncounter>(),                 // 一层 2 号：疾风观（用户 2026-11-23）
        ModelDb.Encounter<WatcherRushdownBossEncounter>(),              // 三层 3 号：红蓝观（用户 2026-11-18）
#endif
        // ★★ v0.2.1493（用户 2026-12-20：「**让蕾忍 boss 也兼容 bosspool**」）：
        //   蕾忍那 6 只（刀忍 / 手忍 / 姆忍 / 嘉豪忍 / 厨忍 / 砂忍）的遭遇**一直没登记进这张表**。
        //   这张表不只是「哪一档是哪只」，它还是 `IsOurs()` 与 `OurEncounterIconPaths.IsOurEncounter()`
        //   的**白名单**（两处都直接遍历它）⇒ 漏登记的后果：
        //     · `IsOurs(蕾忍遭遇)` = false ⇒ `BossSlotPatches` / `BossReplacementPatches` 把槽里的蕾忍 Boss
        //       当成「不是我们的」，会再替换一次；**装了 BossPool 时它抽出来的蕾忍 Boss 也走这条路**；
        //     · `IsOurEncounter(蕾忍遭遇)` = false ⇒ `EncounterIconPathPatch.Fix` 直接 return、
        //       `BossMapPointCharacterIconPatch` 也不接管 ⇒ 地图徽章 / 顶栏 / 结算头像退回原版
        //       「同族小队」占位图（v0.2.1492 给蕾忍做的那套头像 / 剪影**因此根本没生效**）。
        ModelDb.Encounter<NinjaBladeBossEncounter>(),     // 一层 刀忍
        ModelDb.Encounter<NinjaHandBossEncounter>(),      // 二层 手忍
        ModelDb.Encounter<NinjaMuBossEncounter>(),        // 二层 姆忍
        ModelDb.Encounter<NinjaJiahaoBossEncounter>(),    // 三层 嘉豪忍
        ModelDb.Encounter<NinjaChefBossEncounter>(),      // 三层 厨忍
        ModelDb.Encounter<NinjaSandBossEncounter>(),      // 三层 砂忍
    });

    /// <summary>
    /// **(角色下标, 幕数 0 起) → 那一档的专属遭遇**。有设计的档位才在里面；
    /// 没设计的那几档（例如铁甲战士一层以外）会退回按角色的基础遭遇（用起始卡组占位）。
    ///
    /// 角色下标：0 铁甲战士 / 1 静默猎手 / 2 故障机器人 / 3 亡灵契约师 / 4 储君。
    /// </summary>
    private static readonly Lazy<Dictionary<(int Character, int Act), EncounterModel?>>
        TierByCharacterAct = new(() =>
        {
            var map = new Dictionary<(int, int), EncounterModel?>();
            void Add(int character, int act, EncounterModel? encounter)
            {
                if (encounter != null) map[(character, act)] = encounter;
            }

            Add(0, 0, ModelDb.Encounter<IroncladAngerBossEncounter>());          // 一层 愤怒战
            Add(0, 2, ModelDb.Encounter<IroncladVulnBossEncounter>());            // 三层 易伤战
            Add(1, 0, ModelDb.Encounter<SilentSlyBossEncounter>());              // 一层 奇巧猎（用户 2026-10-26）
            Add(1, 1, ModelDb.Encounter<SilentEnvenomBossEncounter>());          // 二层 涂毒猎
            Add(1, 2, ModelDb.Encounter<SilentShivBossEncounter>());             // 三层 刀猎
            Add(2, 1, ModelDb.Encounter<DefectClawBossEncounter>());             // 二层 物理机
            Add(2, 0, ModelDb.Encounter<DefectDarkBossEncounter>());            // 一层 黑球机（暗黑充能球轴）
            // 二层铁甲战士 = 「放血战」（用户 2026-10-27 设计）。以前那两行是「还没设计、暂时下线」的注释，
            // 现在已设计完 ⇒ 恢复登记，正常流程与自己开控制台都会用到它。
            Add(0, 1, ModelDb.Encounter<IroncladBloodBossEncounter>());          // 二层 放血战（用户 2026-10-27 设计）
            Add(2, 2, ModelDb.Encounter<DefectAiBossEncounter>());               // 三层 能力机
            Add(3, 0, ModelDb.Encounter<NecrobinderDoomBossEncounter>());        // 一层 灾厄骨
            Add(3, 1, ModelDb.Encounter<NecrobinderSoulBossEncounter>());        // 二层 灵魂骨
            Add(3, 2, ModelDb.Encounter<NecrobinderEradicateBossEncounter>());   // 三层 根除骨
            Add(4, 0, ModelDb.Encounter<RegentDebrisBossEncounter>());           // 一层 碎屑储君
            Add(4, 1, ModelDb.Encounter<RegentForgeBossEncounter>());            // 二层 铸剑储君
            Add(4, 2, ModelDb.Encounter<RegentColorlessBossEncounter>());        // 三层 无色储君
#if STS2_111
#if STS2_113
            Add(5, 2, ModelDb.Encounter<FoolTarotBossEncounter>());              // 三层 塔罗愚（愚者，用户 2026-11-14）
#endif
            // 观者（角色下标 6）：她的每套设计各自一幕 ⇒ 二层＝印牌观、三层＝神格观（主）/Ω观（变体）
            Add(6, 0, ModelDb.Encounter<WatcherForesightBossEncounter>());        // 一层 1 号 预见观（用户 2026-11-17）
            Add(6, 2, ModelDb.Encounter<WatcherRushdownBossEncounter>());         // 三层 3 号 红蓝观（用户 2026-11-18）
            Add(6, 1, ModelDb.Encounter<WatcherCreateBossEncounter>());           // 二层 1 号 印牌观（用户 2026-11-16）
            Add(6, 2, ModelDb.Encounter<WatcherDivinityBossEncounter>());        // 三层 1 号 神格观
#endif
            // ★ v0.2.1382：蕾忍（角色下标 7）—— 厨忍（本模组自己的实现，第三幕）
            Add(7, 2, ModelDb.Encounter<NinjaChefBossEncounter>());
            // ★ v0.2.1383：刀忍（本模组自己的实现，第一幕）
            Add(7, 0, ModelDb.Encounter<NinjaBladeBossEncounter>());
            // ★ v0.2.1406：砂忍（第六只蕾忍，第三幕 3 号；native port 阶段 F）
            //   ⚠ 三层这一档已经有厨忍了 ⇒ 这一条只是「兜底档位」，
            //     实际抽谁是 `BossKeys.NinjaRoster(2)` / `BossLineups` 按 Key 决定的（同观者三层 1/2/3 号）。
            return map;
        });

    /// <summary>某一幕里这个角色的专属遭遇（没有设计就返回 null）。</summary>
    public static EncounterModel? TierEncounterFor(int character, int actIndex)
    {
        try
        {
            // 三层静默猎手有**两套设计**：刀猎 / 炼药猎，按种子 50/50
            // （用户 2026-10-25；挑法见 Core/BossLineups.SilentBrewerAt3，两端一致）。
            // 三层储君也有两套设计：无色储君 / **辉星储**（用户 2026-10-28，种子 50/50）
            if (character == 4 && actIndex == 2 && Core.BossLineups.RegentStarAt3())
                return ModelDb.Encounter<RegentStarBossEncounter>();

            if (character == SilentCharacterIndex && actIndex == 2 && Core.BossLineups.SilentBrewerAt3())
                return ModelDb.Encounter<SilentBrewerBossEncounter>();

            // 一层储君也有两套设计：碎屑储君 / **轰击储**（用户 2026-11-04，种子 50/50；
            // 控制台点名 `fight REGENT_BOMBARD_BOSS_ENCOUNTER` 时以房间遭遇为准）。
            if (character == RegentCharacterIndex && actIndex == 0 && Core.BossLineups.BombardActive())
                return ModelDb.Encounter<RegentBombardBossEncounter>();

            // 三层铁甲战士同样有两套设计：易伤战 / **巨石战**（用户 2026-10-27），
            // 按种子 50/50（Core.BossLineups.BoulderAt3；控制台点名时以房间遭遇为准）。
            if (character == IroncladCharacterIndex && actIndex == 2 && Core.BossLineups.BoulderAt3())
                return ModelDb.Encounter<IroncladBoulderBossEncounter>();

            // 二层储君也有两套设计：铸剑储君 / **征服者储君**（用户 2026-11-02）。
            // 正常流程走「阵容 → Key → 遭遇」，这里主要给「只按角色 + 幕数取一个 id」的地方用
            // （死亡提示 `EncounterForBoss`、地图徽章之类）。
            // 二层静默猎手也有两套设计：涂毒猎 / **蛇眼猎**（用户 2026-11-03）。
            if (character == SilentCharacterIndex && actIndex == 1 && Core.BossLineups.SneckoActive())
                return ModelDb.Encounter<SilentSneckoBossEncounter>();

            // 三层亡灵契约师也有两套设计：根除骨 / **养手骨**（用户 2026-11-03）。
            if (character == NecrobinderCharacterIndex && actIndex == 2 && Core.BossLineups.OstyActive())
                return ModelDb.Encounter<NecrobinderOstyBossEncounter>();

            // ★ 2026-11-05（用户：Boss 改成「只按层数分 + 编号」，不再区分主设计/变体）：
            //   同层同角色可能有 2～3 套设计（三层故障 = 能力机 1 / 事件机 2 / 状态机 3），
            //   **具体是哪一套由阵容 Key 决定**（走 `BossKeys.EncounterOf(key)`，见下面的 ② 之后那条路）。
            //   这个「按 (角色, 幕) 取一个遭遇」的函数只剩兜底用途（死亡提示 / 地图徽章拿不到 Key 时），
            //   所以这里不再按种子 50/50 挑变体，统一退到**第 1 号设计**（各幕的主设计）。

            if (character == RegentCharacterIndex && actIndex == 1 && Core.BossLineups.KingActive())
                return ModelDb.Encounter<RegentKingBossEncounter>();

            // ★ v0.2.733（用户 2026-11-17）：二层观者有两套设计 —— 1 号印牌观（档位默认）/ 2 号保留观。
            //   控制台点名 `WATCHER_RETAIN_BOSS_ENCOUNTER` 或读档回到保留观那场时，按遭遇认人。
            if (character == WatcherCharacterIndex && actIndex == 1 && Core.BossLineups.WatcherRetainActive())
                return ModelDb.Encounter<WatcherRetainBossEncounter>();

            // ★ v0.2.9xx（用户 2026-11-23）：一层观者有两套设计 —— 1 号预见观（档位默认）/ 2 号疾风观。
            //   控制台点名 `WATCHER_FLURRY_BOSS_ENCOUNTER` 或读档回到疾风观那场时，按遭遇认人。
            if (character == WatcherCharacterIndex && actIndex == 0 && Core.BossLineups.WatcherFlurryActive())
                return ModelDb.Encounter<WatcherFlurryBossEncounter>();

            return TierByCharacterAct.Value.TryGetValue((character, actIndex), out var encounter)
                ? encounter
                : null;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取档位遭遇失败: " + e.Message);
            return null;
        }
    }

    /// <summary>所有「一只 Boss 一个 id」的遭遇，已注册的才在里面。</summary>
    public static IEnumerable<EncounterModel?> AllTierEncounters() => TierEncounters.Value;

    /// <summary>按角色的基础遭遇（没设计的那几档用它占位）。给死亡提示这类「只要一个 id」的地方用。</summary>
    public static EncounterModel? BaseEncounterFor(int character)
    {
        try
        {
            var all = Encounters.Value;
            return character >= 0 && character < all.Length ? all[character] : null;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取角色基础遭遇失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 我们的遭遇 id → 角色下标（按 id 前缀认：`NECROBINDER_SOUL_BOSS_ENCOUNTER` → 3）。
    /// 不是我们的遭遇返回 -1。用途：多人时「另一只该是谁」在阵容种子拿不到时，
    /// 改用**地图上存着的两个槽**兜底（见 <c>MultiBossPlan.PartnerFor</c>）。
    /// </summary>
    public static int CharacterOfEncounter(EncounterModel? encounter)
    {
        try
        {
            string? entry = encounter?.Id.Entry;
            if (string.IsNullOrEmpty(entry)) return -1;

            if (entry!.StartsWith("IRONCLAD", StringComparison.Ordinal)) return 0;
            if (entry.StartsWith("SILENT", StringComparison.Ordinal)) return 1;
            if (entry.StartsWith("DEFECT", StringComparison.Ordinal)) return 2;
            if (entry.StartsWith("NECROBINDER", StringComparison.Ordinal)) return 3;
            if (entry.StartsWith("REGENT", StringComparison.Ordinal)) return 4;
#if STS2_111
            if (entry.StartsWith("FOOL", StringComparison.Ordinal)) return 5;
            // ★ 2026-11-16：观者以前**没有这一行** ⇒ 观者遭遇的角色下标是 -1，
            //   多人搭子兜底与「第二场主 Boss 不同角色」的判定都会退化。
            if (entry.StartsWith("WATCHER", StringComparison.Ordinal)) return 6;
#endif
        }
        catch { /* 忽略 */ }
        return -1;
    }

    /// <summary>Boss 定义 Key（如 <c>NECROBINDER_BOSS</c>）→ 角色下标；认不出来返回 -1。</summary>
    public static int CharacterIndexOfKey(string? defKey) => defKey switch
    {
        "IRONCLAD_BOSS" => 0,
        "SILENT_BOSS" => 1,
        "DEFECT_BOSS" => 2,
        "NECROBINDER_BOSS" => 3,
        "REGENT_BOSS" => 4,
#if STS2_111
        "FOOL_BOSS" => 5,
        // ★ 2026-11-16：观者也以前没有这一行 ⇒ `EncounterForBoss` 对观者返回 null（死亡提示退回默认）
        "WATCHER_BOSS" => 6,
#endif
        _ => -1,
    };

    /// <summary>
    /// 某只 Boss 实例**自己的**遭遇（优先它这一档的专属 id，没有就用按角色的基础遭遇）。
    /// 用途：多人时按「凶手」重造死亡提示（见 <c>Patches/BossLossMessagePatches.cs</c>）。
    /// </summary>
    public static EncounterModel? EncounterForBoss(Monsters.CharBossMonster? boss)
    {
        try
        {
            if (boss?.Def == null) return null;

            // ① **优先用生成它的那个遭遇**（v0.2.333）：这只 Boss 出生时就被标好了是哪一套设计
            //    （`CharBossMonster.SpawnVariantKey`）。下面的 ②③ 都是「按 (角色, 幕) 重算变体」，
            //    重算依赖 `BossLineups` 的**本场锁定 / 当前房间遭遇** —— 玩家死亡那一刻战斗正在结束，
            //    CombatState 已经换了 ⇒ 锁定清空、重算落到同档的主变体上
            //    （用户 2026-11-03 实测：炼药猎的死亡提示显示成刀猎的）。
            try
            {
                var bySpawn = BossKeys.EncounterOf(boss.SpawnVariantKey);
                if (bySpawn != null) return bySpawn;
            }
            catch { /* 继续走老路 */ }

            int character = CharacterIndexOfKey(boss.Def.Key);
            if (character < 0) return null;

            int act = 0;
            try { act = Math.Clamp(boss.ActIndex, 0, 2); } catch { act = 0; }

            return TierEncounterFor(character, act) ?? BaseEncounterFor(character);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取 Boss 自己的遭遇失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 每一幕的 3 个原版 Boss 槽分别换成谁。行号 = <c>ActModel.Index</c>（幕数档位）。
    /// 注意 Index 是「第几幕」而不是幕的身份：密林与暗港都是第一幕，Index 都是 0；巢穴 1；荣耀 2。
    /// 走完三幕 5 个角色都会出场（第 1 幕 3 个 + 第 2 幕 3 个 + 第 3 幕 3 个）。
    /// </summary>
    private static readonly int[][] ActTable =
    {
        new[] { 0, 0, 0 },   // 第一幕（密林 / 暗港）：三个槽全是铁甲战士「**愤怒战**」（用户 2026-10-23：暂时固定成他）
        new[] { 3, 3, 3 },   // 第二幕（巢穴）：三个槽全是亡灵契约师「**灵魂骨**」（用户 2026-10-22：暂时把 2 层 Boss 固定为她）
        new[] { 3, 4, 2 },   // 第三幕（荣耀）：**先根除骨（亡灵契约师）、后无色储君（储君）**（用户要求）
                             // 第二只靠「本幕第几只 Boss」的记账来取第 2 列，见 BossReplacementPatches。
        new[] { 4, 0, 1 },   // 备用（将来若出现第四幕）
    };

    /// <summary>某一幕的「职业分配」一行（多人时决定这一幕该上哪两只 Boss，见 <c>Core/MultiBossPlan</c>）。</summary>
    public static int[] ActRowFor(int actIndex)
    {
        try
        {
            if (ActTable.Length == 0) return Array.Empty<int>();
            int i = Math.Min(Math.Max(actIndex, 0), ActTable.Length - 1);
            return ActTable[i];
        }
        catch { return Array.Empty<int>(); }
    }

    /// <summary>把一幕里的某个原版 Boss 槽换成对应的角色 Boss（返回 canonical 实例）。</summary>
    /// <param name="secondBoss">
    /// 这一槽是「第二个 Boss」（进阶 10 的第三幕要连打两个）。
    /// **必须靠它区分**：原版第三幕的两个 Boss 在 <c>BossDiscoveryOrder</c> 里会解析到同一个下标，
    /// 于是 <see cref="SlotOf"/> 对两槽都返回同一个数 ⇒ 两个 Boss 变成同一个角色
    /// （用户实测：第三幕两个都是刀猎）。改成「第 1 槽用 0、第 2 槽用 1」就稳定了；
    /// 第一/第二幕的 <see cref="ActTable"/> 那一行本来就是同一个角色，所以对它们没有影响。
    /// </param>
    public static EncounterModel? ForVanillaBoss(ActModel act, EncounterModel? vanilla, bool secondBoss = false)
    {
        // ★★ v0.2.711（用户 2026-11-16）：**房主把结论广播给客人，客人无条件采用**。
        //   以前客人端只有在「同步槽位已经是我们的遭遇」时才跟随房主；第三幕**第二场**经常不是
        //   （`act.SecondBossEncounter` 原值还是原版）⇒ 客人只能自己按「确定性规则」重算一遍，
        //   而重算的输入里有三处每台机器可能不同（候补表 / 房主勾选有没有收到 / 地图替换开关默认值）
        //   ⇒ 客人保持原来的 Boss、房主换成了角色 Boss（就是玩家报的那条）。
        //   现在：客人先问「房主这一场最后是哪一只」——
        //     · 房主说 `VANILLA` ⇒ 本机也保持原版；
        //     · 房主给了 Key ⇒ 直接用那只；
        //     · 还没收到 ⇒ 才退回原来的确定性规则。
        // ★ v0.2.803：房主结论（客人端用；日志/诊断也要用 ⇒ 提到外面）
        string? hostValue = null;
        try
        {
            if (Core.NetRole.IsGuest)
            {
                int fightIdx = secondBoss ? 1 : 0;
                hostValue = Core.BossPicksSync.HostBossOf(act?.Index ?? -1, fightIdx);
                if (!string.IsNullOrEmpty(hostValue))
                {
                    if (hostValue == Core.BossPicksSync.VanillaMark)
                    {
                        if (GuestHostBossLogged.Add((act!.Index, secondBoss)))
                        {
                            Logger.Log($"[CharBoss] 客人端：第 {act.Index + 1} 幕{(secondBoss ? "第二场" : "")}" +
                                       "房主决定**保持原版 Boss** ⇒ 本机也不替换（不再自己算一遍）");
                        }
                        return null;
                    }
                    var hostEncounter = BossKeys.EncounterOf(hostValue);
                    if (hostEncounter != null && hostEncounter.Id != vanilla?.Id)
                    {
                        if (GuestHostBossLogged.Add((act!.Index, secondBoss)))
                        {
                            Logger.Log($"[CharBoss] 客人端：第 {act.Index + 1} 幕{(secondBoss ? "第二场" : "")}" +
                                       $"按**房主的结论**替换 ⇒ {hostEncounter.Id.Entry}（房主说 {hostValue}）");
                        }
                        return hostEncounter;
                    }
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 客人端：采用房主结论失败（改按确定性规则继续算）: " + e.Message);
        }

        var resolved = ForVanillaBossCore(act, vanilla, secondBoss);

        // ★ 房主：把这一场的结论记下来（会触发广播给客人）。
        try { Core.BossPicksSync.NoteHostBoss(act, secondBoss ? 1 : 0, resolved); }
        catch { /* 纯同步，失败不影响本机 */ }

        // ★★ v0.2.803（玩家反馈「极速模式联机远端 boss 未替换而导致不同步」）：
        //   「到底换不换、为什么」以前只在各个分支里零散地打，非标准模式（极速 / 每日 / 自定义）出问题
        //   时一份日志看不出是哪一判决把人挡掉了。这里每个 (幕, 场, 模式) 固定打一行总结。
        try { LogDecision(act, vanilla, secondBoss, resolved, hostValue); } catch { /* 纯诊断 */ }

        return resolved;
    }

    /// <summary>「这一场到底换不换、为什么」—— 每个 (幕, 场, 模式) 只打一行（v0.2.803）。</summary>
    private static void LogDecision(ActModel? act, EncounterModel? vanilla, bool secondBoss,
                                    EncounterModel? resolved, string? hostValue)
    {
        try
        {
            string mode = "?";
            try
            {
                mode = MegaCrit.Sts2.Core.Runs.RunManager.Instance?.DebugOnlyGetState()?.GameMode.ToString() ?? "?";
            }
            catch { mode = "?"; }

            var key = (act?.Index ?? -1, secondBoss, mode);
            if (!DecisionLogged.Add(key)) return;

            string map = "?";
            bool on = false;
            bool ourSlot = false;
            try { map = Core.BossSelection.MapEntryOfAct(act?.Index ?? 0) ?? "?"; } catch { map = "?"; }
            try { on = Core.BossConfig.IsMapEnabledForGameplay(act); } catch { on = false; }
            try { ourSlot = IsOurs(vanilla); } catch { ourSlot = false; }

            Logger.Log($"[CharBoss] Boss 替换判定：模式={mode} · 第 {(act?.Index ?? -1) + 1} 幕{(secondBoss ? "第二场" : "")} · " +
                       $"本机={Core.NetRole.Type} · 结果={(resolved == null ? "**不替换（保持原版）**" : resolved.Id.Entry)} · " +
                       $"地图={map}（这张图的替换开关={on}）· 存档槽={(vanilla?.Id.Entry ?? "<空>")}（是我们={ourSlot}）· " +
                       $"房主结论={hostValue ?? "<未收到 / 不适用>"}" +
                       "（模式不是 Standard 时这行尤其重要：极速/恐惧/每日可能走不同路径）");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>「Boss 替换判定」日志每个 (幕, 场, 模式) 只打一次。</summary>
    private static readonly HashSet<(int Act, bool Second, string Mode)> DecisionLogged = new();

    /// <summary>客人端「按房主结论替换」的日志每个 (幕, 是不是第二场) 只打一次。</summary>
    private static readonly HashSet<(int Act, bool Second)> GuestHostBossLogged = new();

    private static EncounterModel? ForVanillaBossCore(ActModel act, EncounterModel? vanilla, bool secondBoss)
    {
        // ★★ v0.2.1178（玩家 CrazyCatParents 的工坊留言：「希望和 Boss 池模组兼容，
        //   把我们的 Boss 加进可出场的池子里，而不是把所有 Boss 全顶掉」）：
        //   装了「自定义 Boss 池 (BossPool)」时**让它说了算** —— 我们这一层直接不替换，
        //   每一幕抽谁由它的池子决定；我们的遭遇仍在 ModelDb 里 ⇒ 会出现在它的设置界面里可勾选。
        //   没装它的玩家一个字节都不受影响。
        if (act != null)
        {
            try
            {
                if (Core.BossPoolCompat.ShouldYieldToBossPool(act.Index, secondBoss)) return null;
            }
            catch { /* 探测失败就按原逻辑替换 */ }
        }

        // ★ 用户 2026-10-29（装了「第四幕心脏」模组）：**第 4 幕及以后一律不碰** ——
        //   我们的设计只做到前三幕；第四幕（心脏）以及以后任何模组加出来的幕，
        //   它们的 Boss 必须原样保留，不能被我们换成角色 Boss。
        if (act == null) return null;
        try
        {
            if (act.Index >= 3)
            {
                if (ActBeyondOurScopeLogged.Add(act.Index))
                {
                    Logger.Log($"[CharBoss] 第 {act.Index + 1} 幕不在本模组覆盖范围内（只做前 3 幕）⇒ " +
                               "该幕 Boss 保持原版，不做任何替换");
                }
                return null;
            }
        }
        catch { return null; }

        // ★ 用户 2026-10-29：**多人非房主（客人）不用本机配置** ——
        //   一切「游戏内会用到的设置」（地图开关 / 共用匹配池…）以**房主**为准。
        //   房主的结论已经写进同步状态（`act.BossEncounter` / `act.SecondBossEncounter`），
        //   所以客人这边只要：同步状态里是我们的遭遇 → 跟随它。
        //
        // ★★ v0.2.237（联机不同步修复，`mod_log (14).txt` 20:17:35 那一串）：
        //   以前同步槽位**不是我们的**就直接 `return null`（客人打原版 Boss）。
        //   可是「槽位还是原版」有两种完全不同的情况：
        //     ① 房主真的没换（我们要跟着不换）——好；
        //     ② **房主的数据还没同步到本机**（刚读档 / 刚进房间 / 刚恢复不同步）——
        //        这时客人打的是原版 Boss，房主打的是角色 Boss ⇒ 进 Boss 房立刻 divergence，
        //        而且客户端会一直回滚重来（那次日志里 20:17:39、20:18:01、20:18:41 三次，全在轮次 1）。
        //   现在把 ② 拆出来：**先按与房主完全相同的确定性规则算一个**
        //   （种子 `RunState.Rng.Seed` / 幕 / 场 / 人数 / 进阶 全部来自同步数据，
        //    见 `BossLineups`；只有「本机配置」这一项是各机器自己的）。
        //   于是「配置相同」的两端算出来的 Boss 一样 ⇒ 不再分叉；
        //   万一本机配置与房主不同，日志里会多一行，方便排查。
        try
        {
            if (Core.NetRole.IsGuest && !InGuestFollow)
            {
                InGuestFollow = true;
                try
                {
                    var stored = secondBoss ? SafeSecondBossEncounter(act) : act.BossEncounter;
                    if (stored != null && IsOurs(stored))
                    {
                        Logger.Log($"[CharBoss] 客人端：第 {act.Index + 1} 幕{(secondBoss ? "第二场" : "")}Boss 跟随房主 ⇒ {stored.Id.Entry}");
                        return stored;
                    }

                    if (GuestPendingFollowLogged.Add((act.Index, secondBoss)))
                    {
                        Logger.Log($"[CharBoss] 客人端：第 {act.Index + 1} 幕{(secondBoss ? "第二场" : "")}Boss " +
                                   $"同步槽位还是原版（{(stored == null ? "<空>" : stored.Id.ToString())}）" +
                                   "⇒ 房主数据没到 / 房主没换，两种情况分不出来；" +
                                   "**先按与房主相同的确定性规则算一个**（错的话会多一行「本机算得」日志，随日志发我）");
                    }
                    // 故意不 return：下面就是房主用的那套确定性规则（种子来自同步的 RunState）。
                }
                finally { InGuestFollow = false; }
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 客人端跟随房主失败（改按确定性规则继续算）: " + e.Message);
        }

        // 配置项 A4 第三项（用户 2026-12-03）：**角色 Boss 一定不替换原本的 Boss**。
        // 放在最前面 ⇒ 四个切点（发现顺序 / 生成房间 / 读档校验 / 第二槽读取）一起生效，
        // 而且比「地图开关」「共用匹配池」都强（那两项在 UI 上与它互斥）。
        try
        {
            if (Core.BossConfig.NeverReplaceForGameplay)
            {
                if (NeverReplaceLogged.Add(act.Index))
                {
                    Logger.Log($"[CharBoss] 「角色 Boss 一定不替换」已开启 ⇒ 第 {act.Index + 1} 幕保持原版 Boss");
                }
                return null;
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 读「一定不替换」失败（按没开处理）: " + e.Message); }

        // 配置项 A1（用户 2026-10-28）：这张地图没开「替换」就整个不动，原版 Boss 照常。
        // 放在最前面 = 四个切点（发现顺序 / 生成房间 / 读档校验 / 第二槽读取）全部一起生效。
        // ⚠ 用户 2026-10-29（装了「往昔之章」等地图模组）：**非原版地图默认关闭**，
        //   只有玩家在「模组配置」里手动打开才会替换（见 BossConfig.IsMapEnabledById）。
        // ★ v0.2.468（用户 2026-11-07）：改用 **IsMapEnabledForGameplay** ——
        //   客人端不再读本机开关（房主开着、客人关着本来会让两端分叉），见那边的注释。
        try
        {
            if (!Core.BossConfig.IsMapEnabledForGameplay(act)) return null;
        }
        catch (Exception e) { Logger.Log("[CharBoss] 读地图开关失败（按关闭处理）: " + e.Message); return null; }

        // 配置项 A4「与原本 Boss 共用匹配池」（用户 2026-10-29）：
        //   开了替换的地图不再「单纯替换」，而是从「这张地图原本的 Boss」和「本模组的角色 Boss」里按种子抽一个。
        //   抽取只用「本局种子 + 幕 + 场」⇒ 一幕开始（生成房间）时就定下来，地图预告 = 实际 Boss，联机两端一致。
        // ★ v0.2.468：客人端用 **SharePoolForGameplay**（恒 false）—— 房主已经抽过了，结论就在同步槽位里，
        //   客人再按本机配置抽一次只会抽歪（用户 2026-11-07 的要求：这两项都以房主为准）。
        try
        {
            if (Core.BossConfig.SharePoolForGameplay)
            {
                int fight = secondBoss ? 1 : 0;

                // 子项（用户 2026-10-29）：进阶 10 第三幕**固定一场原本 + 一场角色**。
                // 满足条件时整幕只抽一次、两场互补，不再「各抽各的」。
                bool pairFixed = false;
                try
                {
                    pairFixed = Core.BossConfig.Asc10Act3OneEachForGameplay && act.Index >= 2;
                    if (pairFixed)
                    {
                        int asc = Core.BossLineups.Ascension();
                        pairFixed = asc >= 10;
                    }
                }
                catch { pairFixed = false; }

                bool keepVanilla = pairFixed
                    ? Core.BossLineups.Asc10Act3PicksVanilla(fight)
                    : Core.BossLineups.SharePoolPicksVanilla(act.Index, fight);

                if (keepVanilla)
                {
                    if (SharePoolLogged.Add((act.Index, fight)))
                    {
                        Logger.Log($"[CharBoss] 共用匹配池：第 {act.Index + 1} 幕第 {fight + 1} 场抽到**原本的 Boss** ⇒ " +
                                   "这一场不替换" +
                                   (pairFixed ? "（进阶 10 第三幕固定「一场原本 + 一场角色」）" : string.Empty));
                    }
                    return null;
                }
                if (SharePoolLogged.Add((act.Index, fight)))
                {
                    Logger.Log($"[CharBoss] 共用匹配池：第 {act.Index + 1} 幕第 {fight + 1} 场抽到**本模组的角色 Boss** ⇒ " +
                               "按完全替换处理（主 Boss 是角色 Boss，Boss 数 = 玩家数）" +
                               (pairFixed ? "（进阶 10 第三幕固定「一场原本 + 一场角色」）" : string.Empty));
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 共用匹配池抽取失败（按替换处理）: " + e.Message); }

        // 用户 2026-10-26：阵容的**单位变成「Boss 标识」**（角色 + 变体，见 Core/BossKeys.cs）——
        // 因为刀猎与炼药猎都是静默猎手、却是两个不同的 Boss（分别属于第三幕的两个变体）。
        // 主 Boss = 阵容第 0 位；其余同时上场的那几只由 MultiBossPlan.PartnersFor 按同一份阵容补上。
        string? bossKey = null;
        int actIndex = 0;
        try
        {
            actIndex = Math.Clamp(act.Index, 0, ActTable.Length - 1);
            int fight = secondBoss ? 1 : 0;
            Core.BossLineups.NoteCurrentFight(actIndex, fight);      // 供「静默用哪套设计」判断
            var lineup = Core.BossLineups.For(actIndex, fight);
            if (lineup.Length > 0) bossKey = lineup[0];
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 取阵容失败，退回固定表: " + e.Message);
        }
        // ★ 2026-11-05（用户：「主 boss 仍然整局不重复」）：
        //   第二场再兜一次「主 Boss 不能和**存档里真实的第一场**同角色」。
        //   为什么要用存档而不是重算：第一场的 Boss 早就写进存档了，而 `SecondBossEncounterGetPatch`
        //   每次读取都用**当前版本**重算第二场 ⇒ 重算结果可能又落回第一个角色，于是两场主 Boss 同角色。
        if (secondBoss && bossKey != null)
        {
            try
            {
                int firstChar = CharacterOfEncounter(act.BossEncounter);
                // ★★★ v0.2.1736（玩家反馈 2026-12-29：联机 进阶 10 三层两场 Boss 一模一样）：
                //   上面这个 `firstChar` 读的是**存档槽** `act.BossEncounter`。它在某些时序下**还是原版遭遇**
                //   （多人读档 / 中途加入 / 槽位还没写回）⇒ `CharacterOfEncounter` 返回 −1 ⇒ 下面这条「主 Boss 换角色」
                //   的闸门**整段跳过** ⇒ 只能落到 ①b 那条，而 ①b 撞到「没有成对变体」（Ω观 / 无色储 / 易伤战 都是）
                //   时 v0.2.1735 之前是直接**保留** ⇒ 两场就是同一只。
                //   现在存档槽认不出来时，退回「按确定性规则重算的第一场」来判角色。
                if (firstChar < 0)
                {
                    var firstLineupNow = Core.BossLineups.For(actIndex, 0);
                    if (firstLineupNow != null && firstLineupNow.Length > 0)
                        firstChar = BossKeys.CharacterOf(firstLineupNow[0]);
                    if (firstChar >= 0)
                    {
                        Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：存档里的第一场 Boss 认不出角色" +
                                   $"（存档槽={act.BossEncounter?.Id.Entry ?? "<空>"}）⇒ 改用**重算的第一场**" +
                                   $"（角色下标 {firstChar}）查重");
                    }
                }
                if (firstChar >= 0 && BossKeys.CharacterOf(bossKey) == firstChar)
                {
                    var lineupNow = Core.BossLineups.For(actIndex, 1);
                    var alt = Core.BossLineups.AlternativeMainKey(actIndex, 1, firstChar, lineupNow);
                    if (alt != null)
                    {
                        Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：主 Boss {BossKeys.LabelOf(bossKey)}" +
                                   $" 与**存档里的第一场**同角色（角色下标 {firstChar}）→ 换成 {BossKeys.LabelOf(alt)}");
                        bossKey = alt;
                    }
                    else
                    {
                        Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：主 Boss {bossKey} 与第一场同角色，" +
                                   "但候补里没有别的角色可选（人太多时会这样）");
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 第二场主 Boss 查重失败: " + e.Message);
            }
        }
        // ①b ★ v0.2.242（用户 2026-10-30：「进阶 10 三层两场战斗里的相同角色 Boss 都相同
        //     —— 两场都用刀猎、辉星储、易伤战」）：
        //     第二场绝不能和第一场用**同一个变体**。上面那段只管「主 Boss 的**角色**别重复」，
        //     而这里要管「同角色的**另一个变体**」（刀猎 vs 炼药猎 之类）：
        //     万一第二场算出来的 Key 就在第一场阵容里，就换成同角色的互补变体。
        if (secondBoss && bossKey != null)
        {
            try
            {
                var firstLineup = Core.BossLineups.For(actIndex, 0);
                // ★ v0.2.1736：「第一场已经用过的 Key」= 重算的阵容 **∪ 存档槽里真实的第一场**
                //   —— 存档与重算可能不是同一只（读档/中途加入/中途更新），两边都要算「用过了」。
                var firstKeys = new System.Collections.Generic.List<string>(firstLineup);
                try
                {
                    var savedFirst = BossKeys.KeyOfEncounter(act.BossEncounter);
                    if (!string.IsNullOrEmpty(savedFirst) && !firstKeys.Contains(savedFirst!))
                        firstKeys.Add(savedFirst!);
                }
                catch { /* 读不到就只用重算的 */ }
                if (firstKeys.Count > 0 && firstKeys.Contains(bossKey))
                {
                    var complement = BossKeys.ComplementVariant(bossKey);
                    if (complement != null)
                    {
                        Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：主 Boss {bossKey} 与**第一场同一个变体**" +
                                   $"（第一场阵容 [{string.Join(",", firstLineup)}]）→ 换成同角色的另一个变体 {complement}");
                        bossKey = complement;
                    }
                    else
                    {
                        // ★★★ v0.2.1735（玩家反馈 2026-12-29：联机 进阶 10 三层两场**一模一样**
                        //   ——「都是欧米伽观 / 都是印牌储 / 都是主宰战」）：
                        //   以前这里直接「保留」⇒ 两场同一个 Boss（Ω观 / 无色储 / 易伤战 这类
                        //   **没有成对变体**的一撞就整只重复）。
                        //   现在退一步：**换一只别的角色**的 Boss（`AlternativeMainKey`，确定性：按种子排）。
                        var alt2 = Core.BossLineups.AlternativeMainKey(actIndex, 1, CharacterOfEncounter(act.BossEncounter),
                                                                       firstLineup);
                        if (alt2 != null && alt2 != bossKey)
                        {
                            Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：主 Boss {bossKey} 与**第一场重复**" +
                                       $"且没有成对变体 ⇒ 换成 {BossKeys.LabelOf(alt2)}（换到别的角色，避免两场一模一样）");
                            bossKey = alt2;
                        }
                        else
                        {
                            Logger.Log($"[CharBoss] 第 {actIndex + 1} 层第 2 场：主 Boss {bossKey} 与第一场重复，" +
                                       "没有成对变体、候补里也没有别的角色可换 ⇒ 只能保留");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 第二场变体查重失败: " + e.Message);
            }
        }

        // ① 阵容给了 Boss 标识 ⇒ 直接换成它的专属遭遇（控制台 / 地图 / 死亡提示 / 实际打到的都是同一只）
        var byKey = BossKeys.EncounterOf(bossKey);
        if (byKey != null) return byKey;

        // ② 兜底：退回旧的「角色下标 → 档位遭遇」
        int character = 4;
        try
        {
            var table = ActTable[Math.Clamp(act.Index, 0, ActTable.Length - 1)];
            character = table[Math.Clamp(secondBoss ? 1 : 0, 0, table.Length - 1)];
        }
        catch { /* 用默认值 */ }

        var tier = TierEncounterFor(character, actIndex);
        if (tier != null) return tier;

        // ③ 这一档没有设计（例如铁甲战士一层以外 / 故障机器人一二层 / 猎手一层）
        //    → 退回按角色的基础遭遇，用起始卡组占位。
        if (character == SilentCharacterIndex)
        {
            var byAct = SilentEncounterForAct(act.Index);
            if (byAct != null) return byAct;
        }
        return Encounters.Value[character];
    }

    /// <summary>多人第三幕第一场的主 Boss 下标：2 = 故障机器人（能力机）。（-1 = 不改，沿用 ActTable）</summary>
    private const int Act3FirstBossInMultiplayer = 2;

    /// <summary>铁甲战士在角色表里的下标。</summary>
    private const int IroncladCharacterIndex = 0;

    /// <summary>静默猎手在角色表里的下标。</summary>
    private const int SilentCharacterIndex = 1;

    /// <summary>故障机器人在角色表里的下标。</summary>
    private const int DefectCharacterIndex = 2;

    /// <summary>亡灵契约师在角色表里的下标。</summary>
    private const int NecrobinderCharacterIndex = 3;

    /// <summary>储君在角色表里的下标。</summary>
    private const int RegentCharacterIndex = 4;

    /// <summary>观者（别的 mod 的角色）在角色表里的下标 —— 见 <c>BossKeys.CharacterName(6)</c>。</summary>
    private const int WatcherCharacterIndex = 6;

    /// <summary>静默猎手按幕分的遭遇（图标不同）；没设计的幕 → 用基础遭遇（占位图标）。</summary>
    private static EncounterModel? SilentEncounterForAct(int actIndex)
    {
        try
        {
            return actIndex switch
            {
                0 => ModelDb.Encounter<SilentSlyBossEncounter>(),       // 第一幕：奇巧猎
                1 => ModelDb.Encounter<SilentEnvenomBossEncounter>(),   // 第二幕：涂毒猎
                2 => ModelDb.Encounter<SilentShivBossEncounter>(),     // 第三幕：刀猎
                _ => null,
            };
        }
        catch (Exception e)
        {
            // 模型没注册成功时退回基础遭遇（图标退回占位），不要让整条替换链断掉
            Logger.Log("[CharBoss] 按幕的静默猎手遭遇取不到，退回基础遭遇: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 调试开关用：默认给铁甲战士（样板卡组最完整）；
    /// 在 <c>charbosses_debug.txt</c> 里写角色名可指定，写 <c>cycle</c> 则每次轮换。
    ///
    /// 返回的是 `*NormalEncounter`（RoomType = Monster），所以这场调试战斗是**普通战斗**：
    /// 打赢给普通奖励、继续走当前幕的地图，不会因为「Boss 被打死」直接跳到下一幕。
    /// </summary>
    public static EncounterModel? ForDebug()
    {
        var all = DebugEncounters.Value;

        if (DebugMode.IsCycle) return all[DebugMode.NextCycleIndex(all.Length)];

        var requested = DebugMode.RequestedCharacter;
        return all[requested >= 0 && requested < all.Length ? requested : 0];
    }

    /// <summary>这个遭遇是不是我们自己的角色 Boss（用于避免二次映射）。</summary>
    public static bool IsOurs(EncounterModel? encounter)
    {
        if (encounter == null) return false;
        foreach (var ours in Encounters.Value)
        {
            if (ours != null && ours.Id == encounter.Id) return true;
        }
        // 调试用的「普通战斗版」也算我们的：读档/重进房间时不该被再次轮换掉
        foreach (var ours in DebugEncounters.Value)
        {
            if (ours != null && ours.Id == encounter.Id) return true;
        }
        // 按幕分的静默猎手遭遇（涂毒猎 / 刀猎，图标不同）
        foreach (var extra in SilentEncountersByAct())
        {
            if (extra != null && extra.Id == encounter.Id) return true;
        }
        // 「一只 Boss 一个 id」的控制台遭遇（含静默猎手那两个，重复判断无害）
        foreach (var tier in TierEncounters.Value)
        {
            if (tier != null && tier.Id == encounter.Id) return true;
        }
        return false;
    }

    /// <summary>按幕分的静默猎手遭遇（也用于 <see cref="IsOurs"/>，避免被二次映射）。</summary>
    private static IEnumerable<EncounterModel?> SilentEncountersByAct()
    {
        yield return SilentEncounterForAct(0);
        yield return SilentEncounterForAct(1);
        yield return SilentEncounterForAct(2);
    }

    /// <summary>该原版 Boss 在这一幕的候选列表里排第几位。</summary>
    private static int SlotOf(ActModel act, EncounterModel? vanilla)
    {
        if (vanilla == null) return 0;

        var index = 0;
        try
        {
            foreach (var candidate in act.BossDiscoveryOrder)
            {
                if (candidate.Id == vanilla.Id) return index;
                index++;
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 读 BossDiscoveryOrder 失败: " + e.Message);
        }
        return 0;
    }
}
