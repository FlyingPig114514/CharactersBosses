using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1655（用户 2026-12-26：「做」—— 接在「收藏家藏品的虚无/消耗读档后会掉」那条上）：
/// **给「藏品份」打一个能进存档的标记**，于是它既能读档后补回关键词，又永远不会误伤玩家自己那张
/// 同名**原版**牌。
///
/// ## 为什么需要标记
/// 我们的藏品是**原版牌**（`AGGRESSION` / `SNEAKY` / `FLAK_CANNON` …），模型层没法声明关键词；
/// 而崩坠的存档卡 `SerializableCard` 只存 `Id / CurrentUpgradeLevel / Enchantment / Props /
/// FloorAddedToDeck` —— **不存关键词**。所以：
///   · 关键词只能「解析出来」：收藏家藏品列表重建（`CollectiblesModel.GetCollectibles`）那一步补
///     （见 `Core.DownfallCollectibleCompat.AfterGetCollectibles` / `CollectibleKeywordReapplyPatch`）；
///   · 但「玩家牌组里那一张」（我们自己造的奖励卡进了牌组）在**存档 / 读档**后走的是普通的
///     `CardModel.FromSerializable`，跟收藏家那条路无关 ⇒ 关键词没了（v0.2.1654 之前的写法
///     是靠「战斗中全局补词」蒙上的，那条已经被删掉）。
///   · 于是也不能靠 id 来判断「这是藏品份」—— 玩家可能本来就有一张同名原版牌。
///
/// 现在用 `SerializableCard.Props`（`SavedProperties`）来记：它是**按名字存的自由键值袋**
/// （`bools: List&lt;SavedProperty&lt;bool&gt;&gt;`，名字任意），读档时 `SavedProperties.FillInternal`
/// 按名字找同名属性、**找不到就跳过**（全用 `?.`）⇒ 塞一个我们自己的名字进去完全安全。
///
/// ## 两个切点
///   · `CardModel.ToSerializable()` 后置：**被登记成「藏品份」的实例**写盘/进网络包时，把标记塞进
///     `Props.bools`（没有 `Props` 就建一个）⇒ 标记跟着这张牌进存档、进联机包；
///   · `CardModel.FromSerializable(SerializableCard)` 后置：读出来的牌**带标记** ⇒ 重新登记成藏品份
///     并把虚无/消耗补回去（规则与别处同一套：所有藏品有虚无，技能/攻击再加消耗，能力牌只有虚无）。
///   ⇒ 两端都按同一张存档卡的标记算，**关键词由数据决定、不由「谁开了哪个界面」决定**，
///     这也是这条最不容易再走上联机不同步的地方。
///
/// ⚠ 只对**我们掉落表里那几张**（`DownfallCollectibleCompat.IsOurCollectible`）生效；别的牌一律不碰。
/// </summary>
[HarmonyPatch]
internal static class CollectibleCopyMarker
{
    /// <summary>`Props.bools` 里的键名（任意字符串，只要不和原版 [SavedProperty] 属性重名）。</summary>
    private const string MarkerName = "CharacterBossesCollectibleCopy";

    /// <summary>被登记成「藏品份」的实例（弱引用，实例被回收就自动没了）。</summary>
    private static readonly ConditionalWeakTable<CardModel, object> Marked = new();

    private static int _logs;

    /// <summary>把这张牌登记成「藏品份」（以后 `ToSerializable()` 会带上标记）。</summary>
    internal static void Mark(CardModel? card)
    {
        try
        {
            if (card == null) return;
            Marked.AddOrUpdate(card, MarkerObject);
        }
        catch { /* 纯标记，失败不影响任何行为 */ }
    }

    internal static bool IsMarked(CardModel? card)
    {
        try { return card != null && Marked.TryGetValue(card, out _); }
        catch { return false; }
    }

    private static readonly object MarkerObject = new();

    /// <summary>
    /// ★★★ v0.2.1697：**标记名必须先在游戏的「SavedProperty 名字 → 网络 ID」表里**。
    ///
    /// `SavedProperties.WritePropertyName` 查 `ModelIdSerializationCache.GetNetIdForPropertyName`，
    /// 查不到就抛 `ArgumentException` —— 而 `SavedProperties.Serialize` 在**联机校验和**与
    /// 战斗状态入包那两条路上都会跑（日志实证：`ChecksumTracker.GenerateChecksum ←
    /// NetFullCombatState.CardState.Serialize ← SerializableCard.Serialize ← WritePropertyName`）
    /// ⇒ 一枚我们私造的标记名能把整条校验和炸掉（用户截图：思维抽取打出后卡在手牌里）。
    ///
    /// 现在这个名字由 `Monsters.CharBossMonster.CharacterBossesCollectibleCopy`（带 `[SavedProperty]`）
    /// 登记进表。这里再自查一次：**查不到就干脆不写标记**（宁可读档后少两个关键词，也不能让序列化抛异常）。
    /// </summary>
    private static bool? _netIdOk;
    private static int _netIdFailLogs;

    /// <summary>★ v0.2.1697：慢车道里也调一次（早自查、日志里能直接看到结果）。</summary>
    internal static void LogNetIdCheck() => _ = MarkerNameHasNetId();

    private static bool MarkerNameHasNetId()
    {
        // ⚠ 只缓存「成功」：失败不缓存 —— 万一这次查得太早（模型表还没建好），下次还要能查。
        if (_netIdOk == true) return true;
        bool ok = false;
        try
        {
            Type? t = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    t = asm.GetType("MegaCrit.Sts2.Core.Multiplayer.Serialization.ModelIdSerializationCache", false);
                }
                catch { t = null; }
                if (t != null) break;
            }
            var m = t?.GetMethod("GetNetIdForPropertyName",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (m != null)
            {
                m.Invoke(null, new object[] { MarkerName });
                ok = true;
            }
        }
        catch (Exception e)
        {
            ok = false;
            if (_netIdFailLogs++ < 3)
                Logger.Log("[CharBoss] 收藏家藏品：⚠ 标记名 " + MarkerName + " 还不在网络的 SavedProperty 表里 ⇒ " +
                           "暂时不写标记（读档后关键词会掉，但绝不会让校验和抛异常）: " + e.GetType().Name);
        }
        if (ok)
        {
            _netIdOk = true;
            if (_logs++ < 24)
                Logger.Log("[CharBoss] 收藏家藏品：标记名 " + MarkerName + " 已在网络 SavedProperty 表里 ⇒ 可以安全写进存档卡");
        }
        return ok;
    }

    /// <summary>写盘 / 进网络包时给「藏品份」戳上标记。</summary>
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.ToSerializable))]
    [HarmonyPostfix]
    public static void ToSerializablePostfix(CardModel __instance, SerializableCard __result)
    {
        try
        {
            if (__instance == null || __result == null) return;
            if (!IsMarked(__instance)) return;
            // ★ v0.2.1697：名字没进网络 SavedProperty 表就**不写**（写了会让校验和抛异常）
            if (!MarkerNameHasNetId()) return;
            string entry;
            try { entry = __instance.Id.Entry; } catch { return; }
            if (!Core.DownfallCollectibleCompat.IsOurCollectible(entry)) return;

            var props = __result.Props ??= new SavedProperties();
            props.bools ??= new List<SavedProperties.SavedProperty<bool>>();
            for (int i = 0; i < props.bools.Count; i++)
            {
                if (props.bools[i].name == MarkerName) return;      // 已经带了，别重复
            }
            props.bools.Add(new SavedProperties.SavedProperty<bool>(MarkerName, true));
        }
        catch { /* 纯标记 */ }
    }

    /// <summary>读档 / 收到包时：带标记的牌 = 藏品份 ⇒ 重新登记 + 把虚无/消耗补回去。</summary>
    // ⚠ `FromSerializable` 有重载吗？钉死参数类型，别用 nameof 碰运气（本项目踩过 AmbiguousMatch）。
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable),
                  new[] { typeof(SerializableCard) })]
    [HarmonyPostfix]
    public static void FromSerializablePostfix(CardModel __result, SerializableCard save)
    {
        try
        {
            if (__result == null || save?.Props?.bools == null) return;
            bool marked = false;
            for (int i = 0; i < save.Props.bools.Count; i++)
            {
                if (save.Props.bools[i].name == MarkerName && save.Props.bools[i].value) { marked = true; break; }
            }
            if (!marked) return;

            string entry;
            try { entry = __result.Id.Entry; } catch { return; }
            if (!Core.DownfallCollectibleCompat.IsOurCollectible(entry)) return;

            Mark(__result);
            Core.DownfallCollectibleCompat.ApplyCollectibleKeywords(__result);
            if (_logs++ < 24)
                Logger.Log($"[CharBoss] 收藏家藏品（读档/重建）：{entry} 带藏品标记 ⇒ 重新登记并补回虚无/消耗");
        }
        catch { /* 纯兜底 */ }
    }
}
