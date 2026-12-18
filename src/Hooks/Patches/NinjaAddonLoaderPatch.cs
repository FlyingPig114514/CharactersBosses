using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;

namespace CharacterBosses.Patches;

/// <summary>
/// **蕾忍系 5 只的运行时补丁挂载点**（v0.2.1388）。
///
/// ★ 历史：以前这个文件叫 `NinjaAddonLoaderPatch`，专门在 `ModManager.TryLoadMod` 后缀里把
/// 作者的附属 `CharBossesNinja.dll` 装进来（并挂上我们的数据改造 / 死亡轮盘 / 蕾克拉 / 拿牌演出补丁）。
/// 现在 **5 只蕾忍全部是本模组自己的实现**（`docs/plans/ninja-native-port.md`），附属不再存在，
/// 剩下的只是「要等蕾忍模组（`LexNinja2`）加载完之后才能挂的那几个补丁」。
/// </summary>
[HarmonyPatch]
internal static class NinjaNativeTryLoadPatch
{
    [HarmonyTargetMethod]
    private static MethodBase? TargetMethod()
    {
        try { return AccessTools.Method(typeof(ModManager), "TryLoadMod", new[] { typeof(Mod) }); }
        catch { return null; }
    }

    [HarmonyPostfix]
    private static void Postfix() => NinjaNativeInstall.InstallAll();
}

/// <summary>`ModelDb.Init` 后置 —— 最后一道（极端 mod 顺序下前两个点都没轮上时）。</summary>
[HarmonyPatch]
internal static class NinjaNativeModelDbPatch
{
    [HarmonyTargetMethod]
    private static MethodBase? TargetMethod()
    {
        try { return AccessTools.Method(typeof(ModelDb), "Init", new[] { typeof(Type[]) }); }
        catch { return null; }
    }

    [HarmonyPostfix]
    private static void Postfix()
    {
        NinjaNativeInstall.InstallAll();
        NinjaNativeSelfCheck.Log();
    }
}

/// <summary>Install 的集中入口（都是幂等的，多调几次无害）。</summary>
internal static class NinjaNativeInstall
{
    internal static void InstallAll()
    {
        // 厨忍：佛和神哐不随机发食物 + 肯德基遗物不自己发牌
        try { Core.ChefMechanics.Install(); }
        catch { /* 不影响其它 */ }
        // 姆忍：哈姆杀所有的爆炸前缀
        try { Core.LexMuNinjaMechanics.Install(); }
        catch { /* 不影响其它 */ }
        // 蕾克拉：忍术扣费（`NinjutsuCard.Ninjutsu` 前缀）
        try { Core.NinjaKela.InstallNinjutsuPatch(); }
        catch { /* 不影响其它 */ }
        // 砂忍（v0.2.1406）：欧洛巴斯之触 / 皮草大衣这两件遗物在影子玩家身上只做展示
        try { Core.SandNinjaMechanics.Install(); }
        catch { /* 不影响其它 */ }
    }
}

/// <summary>
/// **5 只蕾忍的自检**（v0.2.1388：代替原来附属那份自检）——
/// 把每只的遭遇模型各取一遍，确认它们真的进了 `ModelDb`。
/// 日志里报「取不到」就说明模型没登记上（本局抽不到那只）。
/// </summary>
internal static class NinjaNativeSelfCheck
{
    internal static void Log()
    {
        try
        {
            if (!Core.NinjaTypes.Available)
            {
                Logger.Log("[CharBoss] 蕾忍自检：未检测到蕾忍模组（LexNinja2）⇒ 5 只蕾忍 Boss 均不启用（也不进候选池）");
                return;
            }
            var keys = new[] { "NINJA_BLADE", "NINJA_HAND", "NINJA_MU", "NINJA_JIAHAO", "NINJA_CHEF", "NINJA_SAND" };
            var parts = new System.Collections.Generic.List<string>();
            int ok = 0;
            foreach (var k in keys)
            {
                object? enc = null;
                try { enc = Core.BossKeys.EncounterOf(k); } catch { enc = null; }
                if (enc != null) ok++;
                parts.Add(k + (enc != null ? "=已登记" : "=取不到"));
            }
            Logger.Log($"[CharBoss] 蕾忍自检：{ok}/{keys.Length} 只蕾忍 Boss 的遭遇模型已进 ModelDb（{string.Join(" / ", parts)}）");

            // ★ v0.2.1403（用户 2026-12-18：「改一下蕾忍 boss 内部名字的格式」）：把**模型 id**也打一行 ——
            //   这样「控制台该打什么」直接看日志就有（`fight <遭遇 id>`）。
            try
            {
                var ids = new System.Collections.Generic.List<string>();
                foreach (var k in keys)
                {
                    object? enc = null;
                    try { enc = Core.BossKeys.EncounterOf(k); } catch { enc = null; }
                    string entry = "";
                    try { entry = (enc as MegaCrit.Sts2.Core.Models.EncounterModel)?.Id?.Entry ?? ""; } catch { entry = ""; }
                    ids.Add(k + " → " + (entry.Length > 0 ? entry : "(取不到)"));
                }
                Logger.Log($"[CharBoss] 蕾忍 id：{string.Join(" / ", ids)}（控制台 `fight <右边那个>`）");

                // ★ v0.2.1404：**「普通战斗房版」遭遇**（`NINJA_<名字>_BOSS_NORMAL_ENCOUNTER`）也确认一遍登记上没
                //   —— 它们和其它 boss 的 `*_BOSS_NORMAL_ENCOUNTER` 同构，但只在 v0.2.1404 才补上。
                var normals = new System.Collections.Generic.List<string>();
                foreach (var t in new[]
                         {
                             typeof(Encounters.NinjaBladeBossNormalEncounter),
                             typeof(Encounters.NinjaHandBossNormalEncounter),
                             typeof(Encounters.NinjaMuBossNormalEncounter),
                             typeof(Encounters.NinjaJiahaoBossNormalEncounter),
                             typeof(Encounters.NinjaChefBossNormalEncounter),
                             // ★ v0.2.1406：砂忍（第六只蕾忍）
                             typeof(Encounters.NinjaSandBossNormalEncounter),
                         })
                {
                    string e = "";
                    try { e = MegaCrit.Sts2.Core.Models.ModelDb.GetId(t)?.Entry ?? ""; } catch { e = ""; }
                    normals.Add(e.Length > 0 ? e : (t.Name + "=未登记"));
                }
                Logger.Log($"[CharBoss] 蕾忍「普通战斗房版」id：{string.Join(" / ", normals)}");
            }
            catch { /* 纯诊断 */ }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 蕾忍自检失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
