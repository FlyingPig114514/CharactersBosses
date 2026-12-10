using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;

namespace CharacterBosses.Patches;

/// <summary>
/// 「**从摸牌堆顶自动打出**」（<c>CardPileCmd.AutoPlayFromDrawPile</c>）期间，强制按**玩家侧**
/// 解析 <c>HittableEnemies</c> —— 只对我们自己的 Boss 生效。
///
/// ★ v0.2.308（玩家反馈：「**倾泻**打出**巨石**会打自己」）：
/// - 倾泻 `Cascade.OnPlay` 的实现就是
///   `CardPileCmd.AutoPlayFromDrawPile(ctx, Owner, n, CardPilePosition.Top, forceExhaust:false)`；
/// - 巨石 `GiantRock` 是 `TargetType.AnyEnemy` 的 token，`OnPlay` 直接打 `cardPlay.Target`，
///   而 `AutoPlay(…, target: null)` 的目标是从 `HittableEnemies` 里挑的；
/// - 这条链是**自己 await 的一段**，可能在她回合边界之后才结算 ⇒ 那时 `CurrentSide` 已经是 Player，
///   我们「敌方回合才翻侧」的判据不成立 ⇒ 目标按**敌方阵营（= 她自己）**解析 ⇒ 打自己。
///
/// 这与「地狱狂徒 + 百年积木」是**同一类**问题（自动出牌时目标从被翻过的 `HittableEnemies` 里挑），
/// 只是方向相反：那次是**玩家**的牌被翻成玩家侧，这次是**她的**牌没被翻成玩家侧。
///
/// 做法：给她这条入口套一个**计数**（`HittableEnemiesSidePatch.ForceRelativeHold`），
/// 整条任务跑完（`ContinueWith`）再减回去；计数而不是 bool，避免嵌套/并发把它提前清掉。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AutoPlayFromDrawPile),
              new[]
              {
                  typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext),
                  typeof(MegaCrit.Sts2.Core.Entities.Players.Player),
                  typeof(int),
                  typeof(MegaCrit.Sts2.Core.Entities.Cards.CardPilePosition),
                  typeof(bool),
              })]
internal static class AutoPlayFromDrawPileSideHoldPatch
{
    [HarmonyPrefix]
    public static void Prefix(PlayerChoiceContext choiceContext, Player player, int count,
                              CardPilePosition position, bool forceExhaust)
    {
        try
        {
            if (player?.Creature?.Monster is not Monsters.CharBossMonster boss) return;
            HittableEnemiesSidePatch.ForceRelativeHold++;
            Logger.Log($"[CharBoss] 摸牌堆自动打出（{boss.Def?.Key}）：{count} 张，" +
                       "这段时间「可命中敌人」强制按玩家侧解析（避免巨石打到自己）");
        }
        catch { /* 忽略 */ }
    }

    [HarmonyPostfix]
    public static void Postfix(PlayerChoiceContext choiceContext, Player player, int count,
                               CardPilePosition position, bool forceExhaust, ref Task __result)
    {
        try
        {
            if (player?.Creature?.Monster is not Monsters.CharBossMonster) return;
            if (__result == null)
            {
                Pop();
                return;
            }
            // ★★ v0.2.1190（联机不同步）：以前是 `__result.ContinueWith(pop, TaskScheduler.Default)`
            //   —— 那个续延跑在**线程池**上，什么时候执行与游戏的 await 链毫无关系；
            //   于是同一张牌在两端 `ForceRelativeHold` 归零的时刻可能落在**不同的 await 间隙**里，
            //   那一段里任何一次 `HittableEnemies` 读取就会一端翻、一端不翻 ⇒ 原版随机目标走岔
            //   （与 v0.2.1173 的 `PushNarrowTo` 是同一类，只是这次跨线程）。
            //   现在换成**自己的 async 包装**：`await` 之后在 `finally` 里减回去，
            //   续延注册在调用方 await 之前 ⇒ 顺序由 await 链本身决定，不再有线程池竞速。
            __result = AwaitThenPop(__result);
        }
        catch { Pop(); }
    }

    /// <summary>等这条自动出牌链跑完再放掉计数（`await` 保证顺序，`finally` 保证成对、异常也照原样抛回）。</summary>
    private static async Task AwaitThenPop(Task inner)
    {
        try
        {
            await inner.ConfigureAwait(true);
        }
        finally
        {
            Pop();          // 异常也一定成对；不吞异常（调用方看到的失败与改前一致）
        }
    }

    private static void Pop()
    {
        try
        {
            if (HittableEnemiesSidePatch.ForceRelativeHold > 0) HittableEnemiesSidePatch.ForceRelativeHold--;
        }
        catch { /* 忽略 */ }
    }
}
