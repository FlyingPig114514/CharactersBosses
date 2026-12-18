using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// 内置蕾忍 Boss（`CharBossesNinja` 那 4 只）**按本模组口径改造**的两条规则。
///
/// ## ① 血量改成「涅奥的祝福」口径（用户 2026-12-17）
/// 附属的 `*NinjaBoss` 把 `MinInitialHp` / `MaxInitialHp` 全 override 成自己的 `FixedHp`
/// （刀忍 144（进阶 9+ 166）／手忍 213（223）／嘉豪 300（333）／姆忍 300（350，恐惧 400）），
/// **绕过了本模组所有 Boss 走的那条公式** ⇒ 它们拿着「涅奥的祝福」却**没吃到 +120 / +180 每幕**。
/// 用户口径：「将所有蕾忍 boss 的生命值都改成符合涅奥的祝福的，而不是他本来设置的」。
///
/// 做法：它们这 4 个 `FixedHp` getter 各挂一个前缀，直接返回本模组标准公式
/// （与 <see cref="CharBossMonster.MinInitialHp"/> 一字不差）：
/// <code>
/// Def.HpForAct(ActIndex) + BlessingHpBonus + VariantHpBonus
/// </code>
/// `Def.HpForAct` 取的是**角色基础血量**（`LexNinja2` 角色 `StartingHp = 68`），于是：
/// <list type="table">
///   <item><description>刀忍（1 幕）= 68 + 120 = <b>188</b></description></item>
///   <item><description>手忍（2 幕）= 68 + 120 + 180 = <b>368</b></description></item>
///   <item><description>姆忍（2 幕）= <b>368</b>｜嘉豪（3 幕）= 68 + 120 + 360 = <b>548</b></description></item>
/// </list>
/// 与本模组其它 Boss 同一量级（一层 186~223 / 二层 366~403 / 三层 546~583）。
///
/// ⚠ 副作用（是这条口径的直接后果，不是 bug）：附属自己那两处加血**随之失效** ——
///   进阶 9 的 +X（166/223/333/350）与恐惧模式下姆忍的 400，现在都是上表的值。
///
/// ## ② 「抽牌 / 印牌」拦掉（用户 2026-12-17）
/// 见 `Patches/NinjaBossNoDrawPrintPatch.cs`：只对**蕾忍 Boss** 生效的 `IsNinjaBossPlayer` 判据在这里。
/// </summary>
internal static class NinjaBossRules
{
    /// <summary>附属自己那些类的命名空间（判「这只 Boss 是不是内置蕾忍附属的」—— 不需要引用它的程序集）。</summary>
    internal const string NinjaNamespace = "CharBossesNinja";

    private static readonly string[] BossTypeNames =
    {
        "NinjaBladeBoss", "NinjaHandBoss", "NinjaMuBoss", "NinjaJiahaoBoss",
    };

    private static bool _installed;
    private static int _hpLogs;

    /// <summary>这只怪是不是内置蕾忍附属的 Boss（按命名空间判：`CharBossesNinja.*`）。</summary>
    internal static bool IsNinjaBoss(MonsterModel? monster)
    {
        try { return monster != null && monster.GetType().Namespace == NinjaNamespace; }
        catch { return false; }
    }

    /// <summary>厨忍附属（`CharBossesChef`，v0.2.1379 并进来的第 5 只蕾忍）的命名空间。</summary>
    internal const string ChefNamespace = "CharBossesChef";

    /// <summary>
    /// 这只怪是不是**蕾忍系的 Boss** —— 那 4 只（`CharBossesNinja`）**加上厨忍**（`CharBossesChef`）。
    ///
    /// 用途：只跟「蕾忍这个角色」有关、不跟某一只具体 Boss 有关的规则 —— 也就是**蕾克拉**那几条
    /// （忍术扣费 / 藕盒开战 +2 / 回合返还 1 点 / 显示对齐 / 徽章）。厨忍的牌同样是蕾忍的牌、
    /// 同样要吃蕾克拉，所以它必须算进来（用户 2026-12-17：「也加进来」，蕾忍的规矩一起走）。
    ///
    /// ⚠ 只跟某一只有关的规则（姆忍的死亡轮盘 / 手忍的拿牌 / 刀忍的磨刀易伤预览）**仍然用**
    ///   <see cref="IsNinjaBoss"/>，别换成这一个。
    /// </summary>
    internal static bool IsNinjaFamilyBoss(MonsterModel? monster)
    {
        try
        {
            if (monster == null) return false;
            if (IsNativeNinjaBoss(monster)) return true;      // v0.2.1382+ 迁进来的那几只（本模组自己的类）
            var ns = monster.GetType().Namespace;
            return ns == NinjaNamespace || ns == ChefNamespace;
        }
        catch { return false; }
    }

    /// <summary>
    /// 这只怪是不是**已经迁进本模组**的蕾忍 Boss（native port 的产物：厨忍 v0.2.1382、刀忍 v0.2.1383…）。
    /// 它们的类是 `CharacterBosses.Monsters` 里的 `NinjaChefBoss` / `NinjaBladeBoss` 等。
    /// </summary>
    internal static bool IsNativeNinjaBoss(MonsterModel? monster)
    {
        try
        {
            return monster is Monsters.NinjaChefBoss || monster is Monsters.NinjaBladeBoss
                || monster is Monsters.NinjaJiahaoBoss || monster is Monsters.NinjaHandBoss
                || monster is Monsters.NinjaMuBoss
                || monster is Monsters.NinjaSandBoss;      // v0.2.1406：砂忍（native port 阶段 F）
        }
        catch { return false; }
    }

    /// <summary>这个玩家是不是某只**蕾忍系** Boss 的影子玩家（蕾克拉那几条规则的判据）。</summary>
    internal static bool IsNinjaFamilyPlayer(Player? player)
    {
        try { return player != null && IsNinjaFamilyBoss(player.Creature?.Monster); }
        catch { return false; }
    }

    /// <summary>这个玩家是不是某只蕾忍 Boss 的影子玩家（抽牌 / 印牌拦截的判据）。</summary>
    internal static bool IsNinjaBossPlayer(Player? player)
    {
        try { return player != null && IsNinjaBoss(player.Creature?.Monster); }
        catch { return false; }
    }

    /// <summary>
    /// 本模组口径的血量（= <see cref="CharBossMonster.MinInitialHp"/> 那一行）。
    /// 娜奥的祝福：拾起 +120、之后每进入新的一幕 +180（参见 <see cref="Relics.NeowBlessing"/>）。
    /// </summary>
    internal static int HpFor(CharBossMonster boss)
        => boss.Def.HpForAct(boss.ActIndex) + boss.BlessingHpBonus + boss.VariantHpBonus;

    /// <summary>
    /// 给 4 只蕾忍 Boss 的 `FixedHp` getter 各挂一个前缀（**必须在附属程序集加载之后**调，
    /// 所以由 `NinjaAddonLoader.LoadNow` 调）。
    /// </summary>
    internal static void InstallHpPatches(Assembly ninjaAsm)
    {
        if (_installed) return;
        _installed = true;
        try
        {
            var harmony = new Harmony(ModEntry.ModId);   // 与主体同一个 id ⇒ 宿主卸载时 UnpatchAll 一并撤掉
            var prefix = new HarmonyMethod(typeof(NinjaBossRules)
                .GetMethod(nameof(FixedHpPrefix), BindingFlags.Static | BindingFlags.NonPublic));

            int ok = 0;
            foreach (var typeName in BossTypeNames)
            {
                try
                {
                    var type = ninjaAsm.GetType(NinjaNamespace + "." + typeName, throwOnError: false);
                    var getter = type?
                        .GetProperty("FixedHp", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?
                        .GetGetMethod(nonPublic: true);
                    if (getter == null)
                    {
                        Logger.Log($"[CharBoss] 内置蕾忍附属：{typeName}.FixedHp 找不到 ⇒ 血量仍按作者那套");
                        continue;
                    }
                    harmony.Patch(getter, prefix: prefix);
                    ok++;
                }
                catch (Exception e)
                {
                    Logger.Log($"[CharBoss] 内置蕾忍附属：接管 {typeName}.FixedHp 失败: {e.GetType().Name}: {e.Message}");
                }
            }
            Logger.Log($"[CharBoss] 内置蕾忍附属：血量改走「涅奥的祝福」口径 —— 已接管 {ok}/{BossTypeNames.Length} 只的 FixedHp" +
                       "（角色基础血量 + 拾起 120 + 每幕 180；作者写死的数值与进阶 9／恐惧的加血随之失效）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 内置蕾忍附属：安装血量补丁整体失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>`FixedHp` 的前缀：返回本模组标准血量（每只 Boss 只记一行日志，方便对照）。</summary>
    private static bool FixedHpPrefix(CharBossMonster __instance, ref int __result)
    {
        try
        {
            int hp = HpFor(__instance);
            __result = hp;
            if (_hpLogs++ < 16)
            {
                Logger.Log($"[CharBoss] 内置蕾忍附属：{__instance.GetType().Name} 血量 = {hp}" +
                           $"（{__instance.Def.Key}，第 {__instance.ActIndex + 1} 幕，角色基础 {__instance.Def.HpForAct(__instance.ActIndex)}" +
                           $" + 涅奥的祝福 {__instance.BlessingHpBonus}）");
            }
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 内置蕾忍附属：算血量失败（退回作者值）: " + e.Message);
            return true;
        }
    }
}
