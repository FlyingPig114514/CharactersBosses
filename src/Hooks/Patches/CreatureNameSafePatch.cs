using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace CharacterBosses.Patches;

/// <summary>
/// **`Creature.Name` 抛空引用时的兜底**（v0.2.1707；玩家 0.111.1 手机版剪贴板实证）。
///
/// 反编译（0.111 / 0.115 一致）：
/// <code>
/// public string Name {
///     get {
///         if (IsMonster) return Monster.Title.GetFormattedText();
///         if (RunManager.Instance.IsSingleplayerOrFakeMultiplayer) return Player.Character.Title.GetFormattedText();
///         return PlatformUtil.GetPlayerNameRaw(RunManager.Instance.NetService.Platform, Player.NetId);  // ← 这里
///     }
/// }
/// </code>
/// 也就是说：**玩家**生物的名字要走 `RunManager.Instance.NetService.Platform`。
/// 装了「联机类」模组之后那条链可能拿到空值 ⇒ `Creature.Name` 直接抛 NullReferenceException。
///
/// 玩家那份日志（v0.2.1705，15:22:18）逐字就是：
/// <code>
/// ⚠ 启动期异常#6: NullReferenceException … | at MegaCrit.Sts2.Core.Entities.Creatures.Creature.get_Name()
/// 杂耍复制：[v2] 原版杂耍前缀判定失败: Object reference not set to an instance of an object.
/// </code>
/// 一秒钟里连着 7 次 —— **每打一张牌就抛一次**（我们自己的日志里取 `owner.Name` 撞上的；
/// 但同样撞上的还会有别的模组与原版自己的日志代码）。
///
/// 这里用 **Finalizer** 兜住这一类：只吞 `NullReferenceException`（别的一律原样抛），
/// 把结果换成「能从别的字段拼出来的名字」。`Name` 只是给人看的显示/日志用字符串，
/// 少了它只会难看一点，抛出去却会把整条出牌/结算链打断 —— 兜底永远比抛划算。
/// ⚠ 只在异常真的发生时才有开销（正常路径就是一次 null 判断）。
/// </summary>
[HarmonyPatch(typeof(Creature), "get_Name", new Type[0])]
internal static class CreatureNameSafePatch
{
    private static int _logs;

    [HarmonyFinalizer]
    public static Exception? Finalizer(Exception __exception, Creature __instance, ref string __result)
    {
        if (__exception == null) return null;
        if (__exception is not NullReferenceException) return __exception;   // 别的一律交还原版
        try
        {
            string fallback = Fallback(__instance);
            __result = fallback;
            if (_logs++ < 8)
            {
                Logger.Log($"[CharBoss] Creature.Name 抛了空引用（{__instance?.GetType().Name}）" +
                           $"⇒ 兜底成「{fallback}」（玩家侧名字要走 NetService.Platform，" +
                           "联机类模组换过 NetService 之后这里是空的）");
            }
            return null;      // 吞掉：Name 只是显示/日志用，不该打断出牌结算
        }
        catch
        {
            return __exception;   // 兜底自己都失败了 ⇒ 原样抛
        }
    }

    /// <summary>尽量给一个像样的名字（角色名 → 生物标签 → 占位）。</summary>
    private static string Fallback(Creature? creature)
    {
        try
        {
            if (creature == null) return "?";
            var player = creature.Player;
            if (player != null)
            {
                try
                {
                    string entry = player.Character?.Id?.Entry ?? "";
                    if (entry.Length > 0) return $"玩家({entry})";
                }
                catch { /* 忽略 */ }
                return "玩家(名字取不到)";
            }
            var monster = creature.Monster;
            if (monster != null)
            {
                try
                {
                    string title = monster.Title?.GetFormattedText() ?? "";
                    if (title.Length > 0) return title;
                }
                catch { /* 忽略 */ }
                try
                {
                    string entry = monster.Id?.Entry ?? "";
                    if (entry.Length > 0) return entry;
                }
                catch { /* 忽略 */ }
                return "怪物";
            }
            return "无名生物";
        }
        catch { return "?"; }
    }
}
