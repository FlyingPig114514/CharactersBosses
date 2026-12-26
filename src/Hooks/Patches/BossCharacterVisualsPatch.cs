using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// 角色 Boss 的立绘**直接问角色模型要一个实例** —— 这是皮肤 mod 的第二层兼容。
///
/// 背景（用户 2026-10-24）：装了「空洞骑士亡灵契约师皮肤（小骑士与前辈）」后，
/// **奥斯提**换了、但我们的**亡灵契约师 Boss** 还是原版模型。
/// 说明那个皮肤不是改 `CharacterModel.VisualsPath`（那种已被
/// <c>CharBossMonster.VisualsPath</c> 的委托覆盖），而是在
/// <c>CharacterModel.CreateVisuals()</c> 里返回自己的场景（或用 Harmony 补这个方法）。
///
/// 原版链路是：`NCreature` → `MonsterModel.CreateVisuals()` → `PreloadManager.GetScene(VisualsPath)`。
/// 这里把「我们的 Boss」这一支改成 `角色模型.CreateVisuals()` —— 皮肤 mod 改哪个入口都能继承到。
/// 没装皮肤时读到的就是同一个 `ironclad.tscn` / `necrobinder.tscn`，行为不变。
/// </summary>
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.CreateVisuals))]
public static class BossCharacterVisualsPatch
{
    [HarmonyPrefix]
    public static bool Prefix(MonsterModel __instance, ref NCreatureVisuals __result)
    {
        try
        {
            if (__instance is not Monsters.CharBossMonster boss) return true;

            var def = boss.Def;
            if (def?.CharacterType == null) return true;

            // ★ v0.2.1668（用户 2026-12-26 截图：「预见观的模型怎么变愚者了？」）：
            //   观者 / 蕾忍那几家的 `CharacterType` 编译期只能填**占位符**（愚者 / 铁甲），
            //   真正类型要等对方模组加载后才知道；而那段解析原来只长在 `CharBossMonster.VisualsPath`
            //   的 getter 里 —— 这个前缀把 `CreateVisuals` 整条接管了 ⇒ 那个 getter 再也不会被读
            //   ⇒ 解析一次都没跑 ⇒ 下面问到的是**愚者**的 `CharacterModel`（日志：
            //   `立绘实例来自角色模型 CreateVisuals()` 之后没有「观者战斗骨架＝…」那一行）。
            //   ⇒ 取角色模型**之前**先把占位符解析一次。
            Monsters.CharBossMonster.ResolveCharacterTypeForVisuals(def);

            var character = ModelDb.GetById<CharacterModel>(ModelDb.GetId(def.CharacterType));
            if (character == null) return true;

            var visuals = character.CreateVisuals();
            if (visuals == null) return true;

            __result = visuals;
            Logger.Log($"[CharBoss] {def.Key} 立绘实例来自角色模型 CreateVisuals()（皮肤 mod 可通过这里替换）");
            LogWatcherSkeletonSource(def.Key, character);
            return false;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 走角色 CreateVisuals 失败，退回原版立绘路径: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// ★ v0.2.1260：**把「观者 Boss 的战斗骨架到底是谁的」写进日志**。
    ///
    /// 起因：玩家反馈「预见观打出一张能力后整只立绘上下颠倒」。排查结论（详见
    /// `docs/plans/` 与版本横幅）：**我们这边没有任何写 `Scale.Y` 的代码** ——
    ///   · 本模组唯一碰立绘变换的地方是 <see cref="Monsters.BossVisuals.FaceThePlayer"/>（只翻 `Body.Scale.X`，
    ///     实机 `mod_log.txt` 原文 `立绘已水平镜像（面向玩家）via Body，scale=(-1.05, 1.05)` ⇒ Y 恒正）；
    ///   · 原版 `sts2.dll` 全量反编译也只有一处取负 Scale（`SurroundedPower.FlipScale`，同样只翻 X）；
    ///   · 两个观者 mod（A `3747526116` / B `3747492505`）全量反编译里对角色立绘**没有任何** `Scale`/`Rotation`/`FlipV` 写入。
    /// ⇒ 上下颠倒只能来自**骨架数据被换**。而 **A 版观者 mod 内建了第三方外观包适配**
    ///   （`WatcherModSettings.BeautifiedAddonModId = "WatcherBeautified"`，命中就把战斗骨架换成
    ///    `res://animations/characters/watcher/v2/watcher_skel_data.tres`），且**不做任何朝向校正**。
    ///   「打出一张能力之后才倒」也吻合：原版打 Power 发的是 `TriggerAnim("PowerUp")`，在 A 版观者的动画器里
    ///   是**空操作**；A 版自己改成 `TriggerAnim("Cast")` 才会真播骨骼动画 ⇒ 骨架的问题只在这一刻显形。
    ///
    /// 这段只**读**两个只读属性并记一行日志（拿不到就记一行「不是 A 版」），绝不改任何状态。
    /// </summary>
    private static void LogWatcherSkeletonSource(string key, CharacterModel character)
    {
        try
        {
            var type = character?.GetType();
            if (type == null) return;
            bool isWatcher = (type.FullName ?? string.Empty).IndexOf("Watcher", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isWatcher) return;

            var settings = Core.ModTypeFinder.Find("WatcherMod.WatcherModSettings");
            if (settings == null)
            {
                Logger.Log($"[CharBoss] {key} 观者战斗骨架＝B 版/原版自带（没找到 A 版 WatcherMod 设置 ⇒ 没有第三方外观包换骨架这条路）");
                return;
            }

            const System.Reflection.BindingFlags F =
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            string use = settings.GetProperty("UseCommunitySkeleton", F)?.GetValue(null)?.ToString() ?? "?";
            string path = settings.GetProperty("ActiveSkeletonDataPath", F)?.GetValue(null)?.ToString() ?? "?";
            Logger.Log($"[CharBoss] {key} 观者战斗骨架＝{path}（第三方外观包接管={use}）。" +
                       "⚠ 若这里是 res://animations/characters/watcher/v2/… 且立绘上下颠倒 ⇒ 那是**外观包的骨架**问题：" +
                       "本模组与原版游戏都没有把 Scale.Y 写成负数的代码（唯一翻的是 Body.Scale.X）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 读观者骨架来源失败（不影响画面）: " + e.Message);
        }
    }
}
