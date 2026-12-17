using System;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 姆忍（第二幕）的专属特殊效果「**哈姆的哈贝贝**」（native port 阶段 B-4）：
/// 蕾克拉与辉星锁定 999；**受到攻击牌伤害时**洗一次手牌（丢 1 抽 1 —— 死亡轮盘）。
///
/// 轮盘那一刀走我们自己的确定性实现（`NinjaMuCompat.Wheel`：丢红框标出的那一张），
/// 和附属那只姆忍共用同一套（各端算出同一张，联机不分叉）。
/// </summary>
public sealed class HamoodBellyPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature? target, DamageResult? result,
                                             ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            var owner = Owner;
            if (owner == null || target == null || !ReferenceEquals(target, owner)) return Task.CompletedTask;
            if (!ValuePropExtensions.IsPoweredAttack(props)) return Task.CompletedTask;
            if (result == null || result.UnblockedDamage <= 0m) return Task.CompletedTask;
            if (owner.CurrentHp <= 0) return Task.CompletedTask;

            Flash();
            if (owner.Monster is MuNinjaBoss boss)
            {
                Logger.Log($"[CharBoss] 姆忍：挨打 {result.UnblockedDamage} 点 ⇒ 洗牌（死亡轮盘）");
                Core.NinjaMuCompat.Wheel(boss);
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 姆忍挨打洗牌出错: " + e.Message); }
        return Task.CompletedTask;
    }
}

/// <summary>「哈姆杀所有」—— 徽章上显示当前致死伤害（999 / 联机 9999）。纯展示，真正的结算在那张诅咒牌 + 我们的截断补丁。</summary>
public sealed class HamoodCursePower : PowerModel
{
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;
}

/// <summary>「辉星」—— 徽章：蕾忍的辉星锁定 999。</summary>
public sealed class HamoodStarsPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}
