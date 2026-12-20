using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using CharacterBosses.Powers;

namespace CharacterBosses.Patches;

/// <summary>
/// Boss **特殊效果**的能力图标：一律借用原版「好奇」（<see cref="CuriousPower"/>）的灯泡图标。
///
/// <c>PowerModel.PackedIconPath</c> 不是 virtual，所以只能打补丁：原版的图标是按 model id 拼路径，
/// 而我们的 mod 没有自己的贴图资源 —— 直接换成原版好奇的图标，既不缺图也不用新造美术。
///
/// ★ v0.2.339（用户 2026-11-03：「特殊效果『不死』的图标没有改成『好奇』的。
///   **以后所有特殊效果的图标都要改成「好奇」的**」）：
///   判据从「**逐个类型点名**」改成「**是不是本 mod 的 Power**」——
///   我们程序集里的每一个 <see cref="PowerModel"/> 都是某个 Boss 的特殊效果（或它派生的状态图标），
///   一律用好奇的灯泡。以后再加新 Boss / 新特殊效果**自动生效**，
///   不会再出现「新效果忘了加名单」（这次「不死」`BossOstyUndyingPower` 就是漏了）。
///
/// 两个例外仍然用 mod 自带的专门图标（用户点名要的）：
///   · 「麻痹」（<c>ParalysisPower</c>）→ `images/powers/paralysis.png`（黄色闪电，要能与「下回合能量」区分）；
///   · 「跟踪锁定」（<c>LockOnPower</c>，多人）→ `images/powers/lock_on.png`（塔1 的 lock-on 图标）。
/// </summary>
[HarmonyPatch(typeof(PowerModel), "get_PackedIconPath")]
public static class BossSpecialPowerIconPatch
{
    [HarmonyPrefix]
    public static bool Prefix(PowerModel __instance, ref string __result)
    {
        // ★ v0.2.1496（用户 2026-12-20：「新增 buff『护卫』…图标从原版 buff 里挑一个合适的」）：
        //   「护卫」（`PetOrbGuardPower`，我方瓦皮 / 奥斯提身上那层「敌方充能球会优先攻击它」）用
        //   **原版「引雷针」（`LightningRodPower`）** 的图标 —— 引雷针的语义就是「把雷电引到它身上」，
        //   与「敌方的闪电 / 暗黑充能球会优先攻击{宠物}」完全对得上。
        if (__instance is Powers.PetOrbGuardPower)
        {
            try
            {
                var rod = ModelDb.Power<MegaCrit.Sts2.Core.Models.Powers.LightningRodPower>();
                if (rod != null)
                {
                    __result = rod.PackedIconPath;
                    return false;
                }
            }
            catch { /* 拿不到就退回下面的通用规则（好奇灯泡） */ }
        }

        // ★ v0.2.1059（用户 2026-12-05：「buff图标你从原版里找个合适的」）：
        //   「无瑕」（`PetDebuffImmunityPower`，玩家召唤物身上那层「不会受到负面效果影响」）用
        //   **原版「人工制品」**的图标 —— 它就是「挡掉负面效果」这个含义，最贴切。
        if (__instance is Powers.PetDebuffImmunityPower)
        {
            try
            {
                var artifact = ModelDb.Power<MegaCrit.Sts2.Core.Models.Powers.ArtifactPower>();
                if (artifact != null)
                {
                    __result = artifact.PackedIconPath;
                    return false;
                }
            }
            catch { /* 拿不到就退回下面的通用规则（好奇灯泡） */ }
        }

        // ★ 2026-11-13（用户）：「这 3 个 buff 的图标改成对应角色的头像。这三个 buff 不属于 boss 的
        //   特殊效果（和那些不是一类东西），所以不用好奇图标。其它特殊效果还是用好奇图标」
        //   ⇒ 恐惧模式的三个「支配」power 用**角色头像**（`CharacterModel.IconTexturePath`）。
        var dominionIcon = DominionIconOf(__instance);
        if (!string.IsNullOrEmpty(dominionIcon))
        {
            __result = dominionIcon!;
            return false;
        }

        // ★ v0.2.654（用户 2026-11-14）：「你把她给的 debuff『命运同担』改一下，**图标换成『抑制』的**」。
        //   「抑制」= 三层华丽猎的特殊效果 `BossSuppressionPower`，它走下面那条「本 mod 的 Power ⇒ 好奇灯泡」
        //   的通用规则。这里直接**把它的图标路径借过来**（而不是再写死一次好奇的路径），
        //   以后「抑制」的图标若更换，命运同担会自动跟着换。
        if (__instance is Powers.SharedFateDiscardPower)
        {
            try
            {
                var suppression = ModelDb.Power<Powers.BossSuppressionPower>();
                if (suppression != null)
                {
                    __result = suppression.PackedIconPath;
                    return false;
                }
            }
            catch { /* 拿不到就继续走通用规则 */ }
        }

        // ★ v0.2.1039（用户 2026-12-02，附截图）：「彩虹和燃料的图标没有，干脆也都用好奇的吧，
        //   把猎人 2 层那个蛇眼？？？的图标也改成好奇的」
        //   ⇒ 彩虹 / 燃料 / 好奇 / 蛇眼？？？ 四条**全部走下面那条通用规则**（本 mod 的 Power ⇒ 好奇灯泡），
        //   这里不要再单独点名，免得又指向一张没打进 PCK 的图（v0.2.1038 的彩虹 / 燃料卡面抠图
        //   因为漏登记 `.godot/imported/*.ctex` 加载不到，实机就是**空白图标**）。

        // 「麻痹」（二层「王储」施加给玩家的减益）：mod 自带的黄色闪电
        // （`tools/art/import_proj/.../images/powers/paralysis.png`，随 PCK 打包，见 pck_extras.txt）。
        if (__instance is Powers.ParalysisPower)
        {
            __result = "res://CharacterBosses/images/powers/paralysis.png";
            return false;
        }

        // ★ 2026-11-19（用户）：「虔信和真言的图标用观者 mod 中的同名 buff 的图标」——
        //   「虔信」= 观者 mod 的 `devotion_power.png`（合十的双手），「真言」= `mantra.png`（紫色带光芒的眼睛）。
        //   两张图都是从 **B 版观者 mod**（`.tools\phone-stage\mods\Watcher.pck`）里
        //   `res://Watcher/_imported/*.ctex` 用 `tools/art/dump_texture_png.gd` 解出来的真图，
        //   已随我们的 PCK 发布（`tools\art\pck_extras.txt`，`res://CharacterBosses/images/powers/watcher_*.png`）。
        var watcherConceptIcon = WatcherConceptIconOf(__instance);
        if (!string.IsNullOrEmpty(watcherConceptIcon))
        {
            __result = watcherConceptIcon!;
            return false;
        }

        // ★ 2026-11-14（用户「塔罗愚」）：「从观者和亡命之徒那里新加的几个 buff 图标都用他们原本自己的」——
        //   这 5 层能力是我们从**观者 mod**（`Watcher.pck`）和**崩坠 Hermit**（`Hermit.pck`）搬过来的牌给的，
        //   图标就用它们原版那一张（已导出成 PNG 随我们的 PCK 发布，见 tools\art\pck_extras.txt）。
        var tarotIcon = TarotPowerIconOf(__instance);
        if (!string.IsNullOrEmpty(tarotIcon))
        {
            __result = tarotIcon!;
            return false;
        }

        // 「跟踪锁定」（多人）用塔1 的 lock-on 图标        // 「跟踪锁定」（多人）用塔1 的 lock-on 图标：从 SlayTheSpire/desktop-1.0.jar 的
        // powers/powers.atlas 里裁出 `128/lockon` 区域（xy 979,933 size 89,89），经 Godot 导入后随 PCK 发布。
        if (__instance is Powers.LockOnPower)
        {
            __result = "res://CharacterBosses/images/powers/lock_on.png";
            return false;
        }

#if STS2_111
        // ★ v0.2.999（用户 2026-11-28）：「红蓝观恐惧模式下的时间扭曲并没有使用塔1的该buff的贴图，
        //   描述也有问题。这个buff应该和塔1的时间扭曲完全相同」
        //   ⇒ 图标 = **塔1 的时间扭曲那张**（金怀表）。从 `SlayTheSpire/desktop-1.0.jar` 的
        //   `powers/powers.atlas` 里裁出 `128/time` 区域（xy 92,390 size 86,87，orig 128×128），
        //   摆进 128×128 画布（偏移 21,20）→ `tools\art\import_proj\...\images\powers\time_warp.png`
        //   → `tools\art\pck_extras.txt` 打进 PCK。
        //
        //   ⚠ 塔1 的触发特效 `TimeWarpTurnEndEffect` 用的就是**同一张图**
        //   （反编译常量池：`AbstractPower.atlas.findRegion("128/time")`），
        //   所以这里的图标和那边屏幕中央飞出来的大钟是**同一份资源**，不会出现「两个钟」。
        if (__instance is Powers.BossTimeWarpPower)
        {
            const string warp = "res://CharacterBosses/images/powers/time_warp.png";
            try
            {
                if (Godot.ResourceLoader.Exists(warp))
                {
                    __result = warp;
                    return false;
                }
                Logger.Log("[CharBoss] 时间扭曲图标：PCK 里没有 " + warp + " ⇒ 退回好奇灯泡");
            }
            catch { /* 取不到就走下面的通用规则 */ }
        }
#endif

        // ★ 2026-11-23（用户「疾风观」）：「力竭」的图标就用**崩坠里力竭那张**（用户原话：
        //   「让力竭的图标就用崩坠中的力竭的图标」）。已经从 `Downfall.pck` 的
        //   `res://Awakened/images/powers/drained_power.png` 解出来、导入并打进我们的 PCK
        //   （`tools/art/pck_extras.txt` ⇒ `res://CharacterBosses/images/powers/flurry_drained.png`）。
        if (__instance is Powers.FlurryDrainedPower)
        {
            const string drained = "res://CharacterBosses/images/powers/flurry_drained.png";
            try
            {
                if (Godot.ResourceLoader.Exists(drained))
                {
                    __result = drained;
                    return false;
                }
            }
            catch { /* 取不到就走下面「借观者能量降低」的老路 */ }
            __result = "res://CharacterBosses/images/powers/tarot_energy_down.png";
            return false;
        }

        // 其余：**只有本 mod 的 Power** 才接管（原版/别的 mod 的 Power 完全不受影响）
        try
        {
            if (__instance == null) return true;
            if (!IsOurPowerType(__instance.GetType())) return true;

            var curiosity = ModelDb.Power<CuriousPower>();
            if (curiosity != null)
            {
                __result = curiosity.PackedIconPath;
                return false;
            }
        }
        catch
        {
            // 拿不到就交给原版
        }
        return true;
    }

    /// <summary>
    /// 「虔信 / 真言」这两个概念在**观者 mod 里本来就有同名的 buff**，图标直接用它们那张
    /// （用户 2026-11-19：「虔信和真言的图标用观者 mod 中的同名 buff 的图标」）。
    ///
    /// 来源：B 版观者 mod 的 `res://Watcher/_imported/devotion_power.png-*.ctex` 与
    /// `res://Watcher/_imported/mantra.png-*.ctex`，用 `tools/art/dump_texture_png.gd` 解成 PNG，
    /// 再经 `tools/art/import_proj` 导入、`tools/art/pck_extras.txt` 打进我们的 PCK。
    /// 资源不存在时返回 null ⇒ 继续走后面的规则（最终落到好奇灯泡），绝不会出现空白图标。
    /// </summary>
    private static string? WatcherConceptIconOf(PowerModel? power)
    {
        try
        {
            if (power == null) return null;

            string? file = null;

            // 虔信：`WatcherFaithPower`（斗蛐蛐：挂在观者自己身上）
            if (power is Powers.WatcherFaithPower) file = "watcher_devotion";

#if STS2_113
            // 恐惧模式「观者的支配」的两层仿制版（只在 113 构建里存在）
            else if (power is Powers.WatcherDominionDevotionPower) file = "watcher_devotion";   // 虔信
            else if (power is Powers.DominionMantraPower) file = "watcher_mantra";              // 真言
            // ★ v0.2.934（用户 2026-11-24：「把神格 buff 的图标改成和真言相同」）
            else if (power is Powers.DominionDivinityPower) file = "watcher_mantra";          // 神格（与真言同图标）
#endif

            if (file == null) return null;
            string path = "res://CharacterBosses/images/powers/" + file + ".png";
            try { if (!Godot.ResourceLoader.Exists(path)) return null; } catch { return null; }
            return path;
        }
        catch { return null; }
    }

    /// <summary>
    /// 恐惧模式的「支配」power 图标 = **对应角色的头像**（`CharacterModel.IconTexturePath`）。
    ///
    /// 用户 2026-11-13：「这 3 个 buff 的图标改成对应角色的头像。这三个 buff 不属于 boss 的特殊效果
    /// （和那些不是一类东西），所以不用好奇图标。其它特殊效果还是用好奇图标」
    ///
    /// 目前用到它的三个（都在 `Powers/DominionPowers.cs`）：
    ///   · `DefectDominionPower`（故障机器人的支配）→ 故障机器人头像；
    ///   · `NecrobinderDominionPower`（亡灵契约师的支配）→ 亡灵契约师头像；
#if STS2_113
    ///   · `FoolDominionPower`（愚者的支配）→ 愚者头像（`Models.Characters.Fool`，仅 0.113 有）。
    ///
#endif
    /// 取不到（角色没注册 / 路径为空）时返回 null ⇒ 继续走下面的逻辑（最终落到好奇灯泡），
    /// 绝不会出现「图标空白」。
    /// </summary>
    private static string? DominionIconOf(PowerModel? power)
    {
        try
        {
            if (power == null) return null;
            if (power is Powers.DefectDominionPower)
                return ExistingOrNull(CharacterIconPath(typeof(MegaCrit.Sts2.Core.Models.Characters.Defect)));
            if (power is Powers.NecrobinderDominionPower)
                return ExistingOrNull(CharacterIconPath(typeof(MegaCrit.Sts2.Core.Models.Characters.Necrobinder)));
#if STS2_113
            // ★ v0.2.889（用户 2026-11-22：「将『储君的支配』buff 图标变为储君的头像」）
            if (power is Powers.RegentDominionPower)
                return ExistingOrNull(CharacterIconPath(typeof(MegaCrit.Sts2.Core.Models.Characters.Regent)));
#endif
#if STS2_111
#if STS2_113
            if (power is Powers.FoolDominionPower)
                return ExistingOrNull(CharacterIconPath(Core.BossDefs.PlaceholderCharacterType));
#endif
#endif
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 支配图标：取角色头像失败（退回好奇）: " + e.Message);
        }
        return null;
    }

    /// <summary>
    /// 某个原版角色的**头像贴图路径**（取不到返回 null）。
    ///
    /// ⚠ `CharacterModel.IconTexturePath` 是 **private**，所以这里按原版同一套拼法自己拼：
    /// <code>
    /// // 反编译 CharacterModel：
    /// private string IconTexturePath =&gt; ImageHelper.GetImagePath(
    ///     "ui/top_panel/character_icon_" + base.Id.Entry.ToLowerInvariant() + ".png");
    /// public  Texture2D IconTexture  =&gt; PreloadManager.Cache.GetTexture2D(IconTexturePath);
    /// </code>
    /// 也就是**顶栏那颗角色头像**用的那张图（`ui/top_panel/character_icon_defect.png` 之类），
    /// 与原版自己显示的完全是同一个文件。
    /// </summary>
    private static string? CharacterIconPath(Type characterType)
    {
        try
        {
            var id = ModelDb.GetId(characterType);
            string entry = id?.Entry ?? string.Empty;
            if (string.IsNullOrEmpty(entry)) return null;

            return MegaCrit.Sts2.Core.Helpers.ImageHelper.GetImagePath(
                "ui/top_panel/character_icon_" + entry.ToLowerInvariant() + ".png");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 支配图标：拼角色头像路径失败: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// 这个 res:// 资源**真的存在**吗（防止「角色没注册 / 该角色没有顶栏头像图」时画出空白图标）。
    /// 查不到资源就返回 null ⇒ 退回好奇灯泡。
    /// </summary>
    private static string? ExistingOrNull(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            if (Godot.ResourceLoader.Exists(path)) return path;
            Logger.Log($"[CharBoss] 支配图标：{path} 不存在 ⇒ 退回好奇灯泡");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 支配图标：检查资源存在性失败（退回好奇）: " + e.Message);
        }
        return null;
    }

    /// <summary>
    /// 这个 Power 类型是不是**本 mod 定义**的 —— 沿基类链走一遍，只要有一层落在本程序集就算。
    ///
    /// 为什么要走基类链：游戏给 Power 造「可变实例」时可能是运行时生成的子类
    /// （`ToMutable()` 那套），它的 `Assembly` 不一定是我们的 ⇒ 只看最外层的类型会漏判，
    /// 漏判就退回原版图标（正是「不死」没变成灯泡的那种表象）。
    /// </summary>
    private static bool IsOurPowerType(Type type)
    {
        var ours = typeof(BossSpecialPowerIconPatch).Assembly;
        for (var cur = type; cur != null; cur = cur.BaseType)
        {
            if (cur.Assembly == ours) return true;
        }
        return false;
    }

    /// <summary>
    /// 从观者 / 亡命之徒搬来的 5 层能力，图标用它们自己原来那张（用户 2026-11-14）。
    /// 图已导出到 `res://CharacterBosses/images/powers/tarot_*.png`（观者：能量降低、天人化；Hermit：斗殴、瘀伤、永恒形态）。
    /// </summary>
    private static string? TarotPowerIconOf(PowerModel? power)
    {
        try
        {
            if (power == null) return null;
            string? file = power switch
            {
                Powers.TarotEnergyDownPower => "tarot_energy_down",   // 观者 · 斋戒的「每回合少 1 能量」
                Powers.TarotDevaPower => "tarot_deva",                 // 观者 · 天人形态
                Powers.TarotBrawlPower => "tarot_brawl",               // Hermit · 斗殴
                Powers.TarotBruisePower => "tarot_bruise",             // Hermit · 瘀伤
                Powers.TarotEternalPower => "tarot_eternal",           // Hermit · 永恒形态
                _ => null,
            };
            if (file == null) return null;
            string path = "res://CharacterBosses/images/powers/" + file + ".png";
            try { if (!Godot.ResourceLoader.Exists(path)) return null; } catch { return null; }
            return path;
        }
        catch { return null; }
    }
}
