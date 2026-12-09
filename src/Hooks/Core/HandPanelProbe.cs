using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **「这一张牌到底在谁的手里」探针**（v0.2.1148，为交接文档 §6「观者被塞非凡技艺」而加）。
///
/// ==================== 已有证据（别再重复论证） ====================
/// <list type="bullet">
///   <item>恐惧模式下「教皇 / 新生之喜」额外加印的那张「非凡技艺」加的是 `card.Owner`
///     （= **愚者自己**的影子玩家），日志 `恐惧模式：THE_HIEROPHANT 额外印 1 张「非凡技艺」进手牌`
///     一局只有 1 行 ⇒ `FoolDreadExtraProwessPatch` 不是元凶。</item>
///   <item>观者的剧本手牌实测只有 `WATCHER_*` + `PURITY`，**没有** PROWESS。</item>
///   <item>愚者的手牌里**确实有** PROWESS（日志：`手牌栏：11 张里有 1 张本回合不会打 … [BUNDLE_OF_JOY,
///     DARK_SHACKLES,PROWESS,…]`）。</item>
/// </list>
/// ⇒ 用户看到的「观者手里有非凡技艺」最可能是**两块手牌面板在竞技场里摆错/叠在一起**（看清了牌、
///   认错了主人），或者是某张卡的 **Owner** 跟它显示的面板不是同一只 Boss。
///
/// 所以这里只做一件事：按 Boss 各打两行，写清「面板上画的是哪些牌、每张牌的 Owner 是谁、
/// 这块面板在屏幕的哪儿」。下一份玩家日志就能直接判定是「面板摆错」还是「牌的 Owner 真的错了」。
/// ⚠ 纯诊断：不碰任何游戏状态，异常一律吞掉。
/// </summary>
internal static class HandPanelProbe
{
    /// <summary>每只 Boss 最多打几行（只有战斗开始头两帧的手牌才有意义）。</summary>
    private const int MaxLinesPerBoss = 2;

    private static readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    internal static void Reset() => _counts.Clear();

    /// <param name="boss">这块面板属于哪只 Boss。</param>
    /// <param name="panel">面板节点（可能为 null：还没建出来）。</param>
    /// <param name="hand">这一帧画在手牌栏里的牌。</param>
    internal static void Note(CharBossMonster? boss, Control? panel, IReadOnlyList<CardModel>? hand)
    {
        try
        {
            if (boss == null) return;
            string key = SafeEntry(boss);
            _counts.TryGetValue(key, out int n);
            if (n >= MaxLinesPerBoss) return;
            _counts[key] = n + 1;

            var sb = new StringBuilder();
            sb.Append("[CharBoss] 手牌归属探针：面板属于 ").Append(key)
              .Append("（生物 id=").Append(SafeCombatId(boss)).Append("）");
            sb.Append(" 手牌 ").Append(hand?.Count ?? 0).Append(" 张 = [");
            if (hand != null)
            {
                for (int i = 0; i < hand.Count; i++)
                {
                    var card = hand[i];
                    if (i > 0) sb.Append(',');
                    sb.Append(card?.Id.Entry ?? "?");
                    sb.Append('@').Append(OwnerTag(card));
                }
            }
            sb.Append(']');

            try
            {
                if (panel != null && GodotObject.IsInstanceValid(panel))
                {
                    sb.Append(" 面板 global=").Append(panel.GlobalPosition)
                      .Append(" size=").Append(panel.Size)
                      .Append(" scale=").Append(panel.Scale);
                }
                else sb.Append(" 面板=无");
            }
            catch { sb.Append(" 面板=量不到"); }

            Logger.Log(sb.ToString());
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>卡的 Owner 是谁：影子玩家的角色类名（`?` = 拿不到）。**不写 NetId**，避免把账号信息打进日志。</summary>
    private static string OwnerTag(CardModel? card)
    {
        try
        {
            var owner = card?.Owner;
            if (owner == null) return "?";
            var ch = owner.Character;
            if (ch == null) return "?";
            return ch.Id.Entry;
        }
        catch { return "?"; }
    }

    private static string SafeEntry(CharBossMonster boss)
    {
        try { return boss.Id.Entry; } catch { return "?"; }
    }

    private static ulong SafeCombatId(CharBossMonster boss)
    {
        try { return boss.Creature?.CombatId ?? 0; } catch { return 0; }
    }
}
