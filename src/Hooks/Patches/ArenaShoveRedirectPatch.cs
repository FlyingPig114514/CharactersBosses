using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// **竞技场里「角色 Boss 塞给玩家的牌」不发进牌堆，改成记成敌方身上的标记**
/// （用户 2026-12-09：「让角色 boss 的塞牌会给敌方塞」，并选定「一律折算成标记」）。
///
/// 拦的是**列表重载** `CardPileCmd.AddGeneratedCardsToCombat(IEnumerable&lt;CardModel&gt;, PileType, Player, CardPilePosition)`
/// —— 单张重载内部就是调它，而本模组自己的塞牌也大量走这一条
/// （和 `OutsiderBystanderNoShovePatch` / `MinionBossCardBlockPatch` 同一个挂点，互不冲突：
///  那两个各有自己的前提（方外人旁观 / 仆从储），这里的前提是**竞技场**）。
///
/// 判定「这是角色 Boss 塞给玩家的牌」用两条：
/// <list type="number">
///   <item>牌的 `Owner` 是**真人玩家**（竞技场里就是看客）——
///     她给自己印的牌 `Owner` 是影子玩家，**必须原样放行**（塔罗愚给自己印塔罗牌就靠它）；</item>
///   <item>此刻正在出手的是**我们的角色 Boss**（`ArenaCompat.CurrentActor` 拿到的那只）——
///     原版怪物塞牌不动（那本来就是斗兽场自己的地盘）。</item>
/// </list>
///
/// 拦下来的牌**不进任何牌堆**，改记成 `ArenaCompat.OpponentOf(她)` 身上的标记，
/// 到敌方回合结束由 `Patches/ArenaShoveConvertPatch` 折算成小惩罚（表见 `Core/ArenaShove`）。
///
/// ⚠ 只在 `ArenaCompat.NoRealPlayers` 为真时工作；正常对局（塞给真人玩家）一个字节都不改。
/// </summary>
[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardsToCombat),
              new[] { typeof(IEnumerable<CardModel>), typeof(PileType), typeof(Player), typeof(CardPilePosition) })]
internal static class ArenaShoveRedirectPatch
{
    private static int _logs;

    [HarmonyPrefix]
    private static bool Prefix(ref IEnumerable<CardModel> cards, PileType newPileType, Player? creator,
                               ref Task<IReadOnlyList<CardPileAddResult>> __result)
    {
        try
        {
            if (!ArenaShove.Active) return true;             // 正常对局：一个字节都不碰
            if (cards == null) return true;

            var input = new List<CardModel>();
            foreach (var card in cards) { if (card != null) input.Add(card); }
            if (input.Count == 0) return true;

            // 谁是出手的那只 Boss
            MegaCrit.Sts2.Core.Entities.Creatures.Creature? actor = null;
            try
            {
                var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
                actor = ArenaCompat.CurrentActor(state);
            }
            catch { actor = null; }

            // ★ v0.2.1160（用户 2026-12-09 #6「预见观 vs 灵魂异鱼」）：
            //   「让她免疫所有怪物的塞牌」——塞给**我们的角色 Boss**（owner = 她的影子玩家）的牌，
            //   只要出手方**不是**我们的 Boss（= 原版怪物），就整批吞掉、一张都不进牌堆。
            //   用户的解释是「她用预见把所有状态牌都丢弃了」，所以这里只是**不落地**，不动她的意图/剧本。
            if (actor?.Monster is not Monsters.CharBossMonster)
            {
                // ★ v0.2.1160（用户 2026-12-09 #1「愤怒战 vs 同族小队」）：
                //   「添加被塞愤怒的效果：**被塞 5 张愤怒后，进入愤怒**」——
                //   原版怪往她手里塞 ANGER 的时候先记一笔（记账 + 满 5 张挂上 Wrath 姿态），
                //   然后照旧吞掉（牌不落地，避免污染她的剧本手牌）。
                try
                {
                    int angers = 0;
                    Monsters.CharBossMonster? target = null;
                    foreach (var card in input)
                    {
                        string entry;
                        try { entry = card?.Id.Entry ?? ""; } catch { entry = ""; }
                        if (entry != "ANGER") continue;
                        angers++;
                        try { if (card?.Owner?.Creature?.Monster is Monsters.CharBossMonster b) target = b; } catch { }
                    }
                    if (angers > 0 && target != null)
                        Powers.WrathStancePower.NoteAngerReceived(target, angers);
                }
                catch { /* 纯记账 */ }

                if (SwallowShoveAtOurBoss(input, actor))
                {
                    if (_logs++ < 20)
                    {
                        Logger.Log($"[CharBoss] 竞技场塞牌免疫：{actor?.Name ?? "原版怪"} 想往我们的角色 Boss 手里塞 " +
                                   $"{input.Count} 张牌（{newPileType}）⇒ 整批吞掉（预见观「预见」把所有状态牌丢掉了）");
                    }
                    __result = Task.FromResult<IReadOnlyList<CardPileAddResult>>(FailStub(input));
                    return false;
                }
                return true;
            }

            Monsters.CharBossMonster shover = (Monsters.CharBossMonster)actor.Monster;

            // 「塞给玩家」= 牌的主人不是影子玩家（真人玩家在看客席上）
            var realPlayers = new HashSet<Player>();
            try
            {
                foreach (var p in BossLockOn.RealPlayers(shover.CombatState)) if (p != null) realPlayers.Add(p);
            }
            catch { /* 拿不到就不动 */ }
            if (realPlayers.Count == 0) return true;

            var enemy = ArenaCompat.OpponentOf(shover);
            if (enemy == null) return true;                  // 场上没有"敌方" ⇒ 交给原版

            var keep = new List<CardModel>(input.Count);
            int diverted = 0;
            foreach (var card in input)
            {
                bool toRealPlayer = false;
                try { toRealPlayer = card.Owner != null && realPlayers.Contains(card.Owner); }
                catch { toRealPlayer = false; }

                if (!toRealPlayer) { keep.Add(card); continue; }

                string entry;
                try { entry = card.Id.Entry; } catch { entry = card.GetType().Name; }
                ArenaShove.Add(enemy, entry);
                diverted++;
            }

            if (diverted == 0) return true;                  // 一张都不是塞给玩家的 ⇒ 原样

            if (keep.Count > 0)
            {
                cards = keep;                                // 剩下的（她自己印的牌）照常进牌堆
                return true;
            }

            // 全部被改成标记 ⇒ 返回与输入等长的「失败」结果，
            // 因为原版单张重载会 `(await …)[0]` 取第一个元素，返回空列表会下标越界（同 Outsider 那条的坑）。
            if (_logs++ < 20)
            {
                Logger.Log($"[CharBoss] 竞技场塞牌：{shover.Id.Entry} 塞给玩家的 {diverted} 张牌（{newPileType}）" +
                           $"不发进任何牌堆 ⇒ 改成记在 {enemy.Name} 身上的标记（回合结束折算）");
            }

            __result = Task.FromResult<IReadOnlyList<CardPileAddResult>>(FailStub(input));
            return false;
        }
        catch (Exception e)
        {
            if (_logs++ < 20) Logger.Log("[CharBoss] 竞技场塞牌拦截失败（放行）: " + e.Message);
            return true;
        }
    }

    /// <summary>
    /// 这批牌是不是「往**我们的角色 Boss** 手里/牌堆塞的」（= owner 是影子玩家，而不是真人玩家）。
    /// 只用来判定 #6「预见观免疫怪物塞牌」：**全部**都是塞给我们的 Boss 才算（混着玩家的牌就不动）。
    /// </summary>
    private static bool SwallowShoveAtOurBoss(List<CardModel> input,
        MegaCrit.Sts2.Core.Entities.Creatures.Creature? actor)
    {
        try
        {
            if (actor == null) return false;                 // 拿不到出手方 ⇒ 不动（安全）
            bool anyOurBoss = false;
            foreach (var card in input)
            {
                var owner = card?.Owner?.Creature;
                if (owner == null) return false;
                if (owner.Monster is not Monsters.CharBossMonster) return false;   // 混着别人的牌 ⇒ 不动
                anyOurBoss = true;
            }
            return anyOurBoss;
        }
        catch { return false; }
    }

    /// <summary>与输入等长的「失败」结果（原版单张重载会 `[0]` 取第一个元素，返回空列表会越界）。</summary>
    private static List<CardPileAddResult> FailStub(List<CardModel> input)
    {
        var stub = new List<CardPileAddResult>(input.Count);
        for (int i = 0; i < input.Count; i++)
        {
            stub.Add(new CardPileAddResult
            {
                success = false,
                cardAdded = input[i],
                oldPile = null,
                targetPile = PileType.None,
                modifyingModels = null,
            });
        }
        return stub;
    }
}

/// <summary>
/// 敌方回合结束之后，把 <see cref="ArenaShove"/> 里的标记折算成对那只怪的小惩罚。
///
/// 目标方法按「名字 `EndEnemyTurn` + 返回 `Task`」挑（和
/// <see cref="ColosseumEndEnemyTurnGuardPatch"/> 同一套找法：`CombatTurnState` 是内部类型，
/// 写死签名会编译不过；同名重载存在时按名字找也不会抛 AmbiguousMatch）。
/// 只在我们这条链上加一次 await，**不改原任务的结果、也不吞它的异常**。
/// </summary>
[HarmonyPatch]
internal static class ArenaShoveConvertPatch
{
    [HarmonyPrepare]
    public static bool Prepare() => TargetMethod() != null;

    internal static System.Reflection.MethodBase? TargetMethod()
    {
        try
        {
            foreach (var m in typeof(MegaCrit.Sts2.Core.Combat.CombatManager).GetMethods(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
            {
                if (m.Name != "EndEnemyTurn") continue;
                if (m.ReturnType != typeof(Task)) continue;
                return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    [HarmonyPostfix]
    private static void Postfix(ref Task __result)
    {
        if (__result == null) return;
        if (!ArenaShove.Active) return;
        __result = Chain(__result);
    }

    private static async Task Chain(Task inner)
    {
        await inner;                      // 原任务失败 ⇒ 异常原样往上抛（交给护栏/原版）
        try { await ArenaShove.ConvertAllAsync(); }
        catch (Exception e) { Logger.Log("[CharBoss] 竞技场塞牌折算阶段异常（忽略）: " + e.Message); }
    }
}
