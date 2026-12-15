using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Random;

namespace CharacterBosses.Monsters;

/// <summary>
/// 非招式状态：每次进入时做本回合的计划，然后转到出牌招式。
/// 之所以用状态机而不是 Harmony，是因为 <see cref="MonsterState.GetNextState"/> 是 virtual，
/// 而 <c>MonsterModel.RollMove</c> 恰好会调用它 —— 正好是「玩家回合开始前」这个时机。
///
/// ★ v0.2.1265（用户 2026-12-18：「它不认识我的 boss，一进 boss 房就宕机了」）：
///   以前这里直接继承 <see cref="MonsterState"/>。对**游戏本体**完全够用
///   （`MonsterMoveStateMachine.FindNextMoveState` 只看 `IsMove` + `GetNextState`），
///   但第三方 AI 模组 **SpireAdvisor** 的「下一手预测」块会顺着状态机再往前走两步
///   （反编译 1.9.0：`SpireHost.Obs.Encoding.ObsEncoder.ForecastWalk`）：
///   <code>
///   MoveState              m = state as MoveState;                if (m != null) { … }
///   ConditionalBranchState c = state as ConditionalBranchState;    if (c != null) { … }
///   RandomBranchState      r = state as RandomBranchState;         if (r == null)
///       throw new InvalidOperationException("forecast: state " + state.Id + " of type "
///             + state.GetType().Name + " is no move / conditional / random state");
///   </code>
///   它从 `NextMove.FollowUpStateId`（＝ <see cref="CharBossMonster.ThinkStateId"/>）出发 ⇒
///   撞上我们那个裸 `MonsterState` 子类 ⇒ 抛异常 ⇒ 顾问整块停摆
///   （实机表现就是「一进 Boss 房就宕机」）。
///
///   所以这里改成**继承 <see cref="MoveState"/>**（本体那三种它都认得出），
///   同时把三件必须不变的事钉住：
///     · <see cref="IsMove"/> 恒为 false —— 状态机才会继续往前走
///       （`FindNextMoveState` 的 `while (!_currentState.IsMove)`），否则 `RollMove`
///       会把这个「思考态」直接当招式返回、`PrepareTurn` 再也不会跑；
///     · <see cref="GetNextState"/> 照旧做计划并返回 `CHARBOSS_PLAY`（本体的走法一字不变）；
///     · `Intents` 只放一个原版 `UnknownIntent`（「未知」意图）—— 顾问据此把「她下一回合要
///       干什么」记成未知（我们下一回合的计划要到下个玩家回合开始才排，此刻本就不可知），
///       而不是编一个「0 伤害」的假数字去骗它的模型；
///     · <see cref="ShouldAppearInLogs"/> = false：`StateLog` 里只留真正的招式（和原版一样），
///       顺带修掉 `PublishVanillaIntents` 会把本回合意图误写进这个占位态的问题。
/// </summary>
public sealed class BossThinkState : MoveState
{
    public BossThinkState()
        : base(CharBossMonster.ThinkStateId, _ => Task.CompletedTask, new UnknownIntent())
    {
    }

    public override string Id => CharBossMonster.ThinkStateId;

    /// <summary>「非招式」—— 见类注释：这是状态机继续往下走的唯一开关。</summary>
    public override bool IsMove => false;

    /// <summary>别进 `StateLog`：里面只该有真正的招式（否则 `PublishVanillaIntents` 会挑中它）。</summary>
    public override bool ShouldAppearInLogs => false;

    public override string GetNextState(Creature owner, Rng rng)
    {
        if (owner.Monster is CharBossMonster boss)
        {
            boss.PrepareTurn();
        }
        return CharBossMonster.PlayStateId;
    }

    public override void RegisterStates(Dictionary<string, MonsterState> monsterStates)
    {
        monsterStates[Id] = this;
    }
}
