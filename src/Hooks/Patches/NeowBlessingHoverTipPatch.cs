using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 「涅奥的祝福」的**悬停提示**里补上「你这个角色每一层会给什么」（用户 2026-12-03）：
///
/// > 当玩家的鼠标放在涅奥的祝福上时，就显示玩家用的角色每层会给的特殊效果
/// > （放在 boss 的涅奥的祝福上时不显示）。
///
/// 做法：`HoverTipFactory.FromRelic(RelicModel)` 就是 `relic.HoverTips`，而
/// <see cref="HoverTip.Description"/> 是**可写的字符串** ⇒ 后置里把每层效果拼到描述后面即可，
/// 完全不动遗物本身的 `Description`（那条在涅奥选项、遗物栏 tooltip 等地方还要用原文）。
///
/// 判据（只认**真人玩家**那一份）：
///   · 没有 `Owner`（还在池子里 / 图鉴里）⇒ 不展开；
///   · `Owner.Creature.Monster != null` ⇒ 这是**影子玩家 Boss** 身上那份 ⇒ 不展开；
///   · 角色不在支持列表里（别的模组角色）⇒ 不展开。
/// </summary>
[HarmonyPatch(typeof(HoverTipFactory), nameof(HoverTipFactory.FromRelic), new[] { typeof(RelicModel) })]
internal static class NeowBlessingHoverTipPatch
{
    private static int _logs;

    [HarmonyPostfix]
    private static void Postfix(RelicModel relic, ref IEnumerable<IHoverTip> __result)
    {
        try
        {
            if (relic is not Relics.NeowBlessing) return;
            if (__result == null) return;

            Player? owner;
            try { owner = relic.Owner; } catch { return; }
            if (owner?.Creature == null) return;

            // Boss（影子玩家）身上那份不展开
            try { if (owner.Creature.Monster != null) return; } catch { return; }

            if (!NeowBlessingPlayer.IsSupportedCharacter(owner)) return;
            string key = NeowBlessingPlayer.CharacterKeyOf(owner);
            if (string.IsNullOrEmpty(key) || key == "-") return;

            string extra = NeowBlessingPlayer.DescribeAllLayers(key);
            if (string.IsNullOrWhiteSpace(extra)) return;

            var list = new List<IHoverTip>(__result);
            bool patched = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is not HoverTip tip) continue;
                // 只改「这条遗物自己的」那张提示：优先按 CanonicalModel 认
                bool isSelf;
                try { isSelf = tip.CanonicalModel == null || ReferenceEquals(tip.CanonicalModel, relic) || tip.CanonicalModel is Relics.NeowBlessing; }
                catch { isSelf = true; }
                if (!isSelf) continue;

                var replaced = WithExtraDescription(tip, extra);
                if (replaced == null) continue;
                list[i] = replaced;
                patched = true;
                break;
            }

            if (patched)
            {
                __result = list;
                if (_logs++ < 12)
                    Logger.Log($"[CharBoss] 涅奥的祝福悬停提示：已展开角色 {key} 的每层效果");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 涅奥的祝福悬停提示展开失败（不影响 tooltip 原文）: " + e.Message);
        }
    }

    private static System.Reflection.FieldInfo? _descField;
    private static bool _descFieldLooked;
    private static int _reflectLogs;

    /// <summary>
    /// 复制一份 <see cref="HoverTip"/> 并把描述换掉。
    ///
    /// 为什么用反射：`HoverTip` 是 `record struct`，而 `Title/Icon/Description` 都是
    /// `[CompilerGenerated] private set`（外部读得到、写不了 —— CS0200 实测），
    /// 也没有公开构造函数 ⇒ 只能装箱后改它的编译器生成字段，再拆箱回结构体。
    /// </summary>
    private static IHoverTip? WithExtraDescription(HoverTip tip, string extra)
    {
        try
        {
            if (!_descFieldLooked)
            {
                _descFieldLooked = true;
                _descField = typeof(HoverTip).GetField("<Description>k__BackingField",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (_descField == null && _reflectLogs++ < 1)
                    Logger.Log("[CharBoss] 涅奥的祝福悬停提示：拿不到 HoverTip 的描述字段 ⇒ 不展开每层效果" +
                               "（tooltip 仍显示原文，功能不受影响）");
            }
            if (_descField == null) return null;

            object boxed = tip;                                  // 装箱：改完再拆箱就是新的一份
            string baseText = (_descField.GetValue(boxed) as string) ?? string.Empty;
            _descField.SetValue(boxed, baseText + "\n" + extra);
            return (HoverTip)boxed;
        }
        catch (Exception e)
        {
            if (_reflectLogs++ < 3)
                Logger.Log("[CharBoss] 涅奥的祝福悬停提示：改描述失败: " + e.Message);
            return null;
        }
    }
}
