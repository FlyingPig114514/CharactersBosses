using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 「**愤怒**」（Wrath 姿态）—— 用户 2026-12-09：
/// > 「愤怒指观者的姿态：愤怒：处于这一姿态时，你造成和受到双倍伤害。你可以把这个姿态搬过来
/// >  （**保证不加载观者模组也能生效**）」
///
/// 所以这里**自己实现**，不依赖 Watcher 模组的姿态系统：
/// 挂点 `PowerModel.ModifyDamageMultiplicative`（返回**乘数**，1 = 不变；
/// 反编译签名 `decimal ModifyDamageMultiplicative(Creature target, decimal amount, ValueProp props,
/// Creature dealer, CardModel cardSource, CardPlay cardPlay)`）：
///   · `dealer == Owner` ⇒ 造成 ×2；
///   · `target == Owner` ⇒ 受到 ×2。
/// 只认**攻击**（`props.IsPoweredAttack()`）—— 状态/毒这类不吃姿态倍率，和塔1 的姿态语义一致。
///
/// ==================== 谁获得它 ====================
/// 斗蛐蛐 #1「愤怒战 vs 同族小队」：用户口径「**被塞 5 张愤怒后，进入愤怒**」。
/// 追逐这笔账的地方在 `Patches/ArenaShoveRedirectPatch`（竞技场里原版怪往她手里塞牌的那条路）：
/// 每收到 1 张 `ANGER` 记 1 层，满 <see cref="AngerNeeded"/> 张 ⇒ 给她挂上本 power。
///
/// 图标：走 `Patches/BossSpecialPowerIconPatch`（`res://CharacterBosses/images/powers/…`，
/// 没有对应贴图时会退回原版图标，不影响功能）。
/// </summary>
public sealed class WrathStancePower : PowerModel
{
    /// <summary>攒够几张「愤怒」就进入愤怒姿态（用户：5 张）。</summary>
    internal const int AngerNeeded = 5;

    private const decimal Multiplier = 2m;

    public override PowerType Type => PowerType.Buff;

    /// <summary>不叠层：进了就是进了。</summary>
    public override PowerStackType StackType => PowerStackType.Single;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
                                                       Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        try
        {
            if (Owner == null) return 1m;
            if (!props.IsPoweredAttack()) return 1m;         // 只放大/放大受到的"攻击"伤害

            bool dealt = dealer != null && ReferenceEquals(dealer, Owner);
            bool taken = target != null && ReferenceEquals(target, Owner);
            if (dealt || taken) return Multiplier;
        }
        catch { /* 判断不了就按 1 倍 */ }
        return 1m;
    }

    // ── 「被塞愤怒」的记账（竞技场：原版怪往她手里塞 ANGER） ────────────────────

    /// <summary>每只 Boss 已经收到几张「愤怒」。</summary>
    private static readonly Dictionary<Creature, int> Received = new();

    /// <summary>换战斗时清零（由 `BossUiSession.Reset` 调）。</summary>
    internal static void ResetForNewFight()
    {
        try { Received.Clear(); } catch { /* 忽略 */ }
    }

    /// <summary>
    /// 收到 <paramref name="count"/> 张「愤怒」；攒满 <see cref="AngerNeeded"/> ⇒ 给她挂上愤怒姿态。
    /// 只在竞技场里被调用（见 `ArenaShoveRedirectPatch`）。
    /// </summary>
    internal static void NoteAngerReceived(CharBossMonster? boss, int count = 1)
    {
        try
        {
            var creature = boss?.Creature;
            if (creature == null || !creature.IsAlive || creature.IsDead) return;
            if (creature.GetPower<WrathStancePower>() != null) return;      // 已经在愤怒里了

            Received.TryGetValue(creature, out int now);
            now += Math.Max(1, count);
            Received[creature] = now;

            Logger.Log($"[CharBoss] 愤怒战：被塞「愤怒」 {now}/{AngerNeeded} 张");
            if (now < AngerNeeded) return;

            Received[creature] = 0;
            Logger.Log($"[CharBoss] 愤怒战：攒够 {AngerNeeded} 张「愤怒」⇒ **进入愤怒姿态**" +
                       "（造成与受到的伤害均翻倍）");
            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(ApplyAsync(creature));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 愤怒战「进入愤怒」失败（忽略）: " + e.Message);
        }
    }

    private static async Task ApplyAsync(Creature creature)
    {
        try
        {
            if (creature == null || !creature.IsAlive || creature.IsDead) return;
            var ctx = new BlockingPlayerChoiceContext();
            await PowerCmd.Apply<WrathStancePower>(ctx, creature, 1m, creature, null, false);
            try { CharacterBosses.Core.TimeWarpFx.Play(creature, "愤怒姿态"); } catch { /* 演出失败不影响 */ }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 愤怒战「进入愤怒」施加失败: " + e.Message);
        }
    }
}
