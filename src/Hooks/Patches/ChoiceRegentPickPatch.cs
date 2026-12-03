using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Patches;

/// <summary>
/// 三层储君 3 号「**抉择储**」的特殊效果「**指导**」的落地（用户 2026-11-10 设计）：
///
/// > 每当储君打出「抉择，抉择」时，你替他选择要被重复打出的牌。
/// > 他打出抉择抉择时要用类似知识恶魔的选择界面，不过会有 5 张牌；
/// > 与知识恶魔相同，被他锁定的玩家选完后他才会打后面的牌。
///
/// 反编译「抉择，抉择」（<c>DecisionsDecisions.OnPlay</c>）：
/// <code>
/// await CardPileCmd.Draw(ctx, DynamicVars.Cards.IntValue, Owner);      // 抽 Cards（+ = 5）张
/// var picked = await CardSelectCmd.FromHand(ctx, Owner, prefs,          // ← 就是这一次选牌
///                  c =&gt; c.Type == Skill &amp;&amp; !c.Keywords.Contains(Unplayable), this);
/// for (int i = 0; i &lt; DynamicVars.Repeat.IntValue; i++)                 // 重复打出 3 次
///     await CardCmd.AutoPlay(ctx, picked, null);
/// </code>
/// 她出牌期间栈顶压着 <see cref="BossCardSelector"/>（自动选择器）⇒ 这一次选牌会被**自动**挑走。
/// 所以这里只接管「这一次选牌」，条件是「发起来源是抉择，抉择 + 选牌的是我们的影子玩家」：
///   · 用知识恶魔那套 <c>CardSelectCmd.FromChooseACardScreen</c> 把候选牌摆给**被锁定的玩家**，
///     并 await 他选完（她这一手就此暂停，后面的牌才会继续打 —— 与知识恶魔一致）；
///   · 选之前把自动选择器**临时摘下来**（<c>SuspendSelectorForTest</c>），否则原版会走选择器、
///     界面根本不会出现；
///   · 把玩家挑的那张记进 <see cref="ChoiceRegent"/>（剧本里「只有挑了星位序列才打得出的天际钻头」靠它）。
///
/// 其它情况（真人玩家自己打抉择，抉择 / 别的牌要选牌）一律 `return true` 走原版，零回归。
/// </summary>
[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand),
    new[]
    {
        typeof(PlayerChoiceContext), typeof(Player), typeof(CardSelectorPrefs),
        typeof(Func<CardModel, bool>), typeof(AbstractModel),
    })]
internal static class ChoiceRegentPickPatch
{
    /// <summary>
    /// ★★ v0.2.1075（用户 2026-12-03：「我记得之前是用了穷仔的尖塔搭子里面一个出现选牌切角色的东西，
    ///   现在是因为版本这个出问题了吗？」）：
    ///   **那个「选牌时自动切角色」的东西确实在，而且就是它挡住了我们这条路。**
    ///   反编译 `AiTeammate` 0.2.8 实证：`AiTeammate.CommanderChoices` 是一个
    ///   **`[HarmonyPriority(800)]`（最高档）的前缀**，`TargetMethods` = `CardSelectCmd` +
    ///   `RelicSelectCmd` 里**所有返回 `Task&lt;T&gt;` 的方法**（含 `FromHand` / `FromChooseACardScreen` /
    ///   `FromSimpleGrid`）。它做的事正是「选牌开始 ⇒ 切到那个座位」：
    ///   <code>
    ///   if (!CommanderMode.Active) return true;                       // 不是统帅模式 ⇒ 放行
    ///   Player p = 参数里第一个 Player（没有就用第一张牌的 Owner）;
    ///   if (p == null || !DuoSession.Local(p)) return true;           // ← 不是本机管的座位 ⇒ 放行
    ///   __result = CommanderChoices.Choose&lt;T&gt;(…); return false;      // 接管：包一层 SelectionContext
    ///   // SelectionContext.SignalPlayerChoiceBegun → SelectionLease.Acquire →
    ///   //   CommanderMode.Switch(座位下标, forChoice: true)   ← 这就是「切角色」
    ///   </code>
    ///   而「抉择，抉择」这次选牌的 `Player` 是**她的影子玩家**（Boss 的假玩家，不在 `RunState.Players` 里）
    ///   ⇒ `DuoSession.Local(影子玩家)` 为假 ⇒ **它的自动切角色根本不会为这一次触发**
    ///   （所以你会觉得「以前是它帮我切的，现在不切了」—— 不是版本坏了，是这一条本来就不覆盖我们的场景）。
    ///
    ///   优先级必须压过它的 800，否则一旦哪天 `DuoSession.Local(影子玩家)` 变真，它会把这次选牌整个端走
    ///   （`CommanderMode.Switch(影子玩家下标 = -1)` 必失败）⇒ 就是「它自己选」。
    /// </summary>
    [HarmonyPriority(900)]
    private static bool Prefix(PlayerChoiceContext context, Player player, CardSelectorPrefs prefs,
                               Func<CardModel, bool> filter, AbstractModel source,
                               ref Task<IEnumerable<CardModel>> __result)
    {
        try
        {
            // ① 必须是「抉择，抉择」发起的那次选牌
            if (!IsDecisionsDecisions(source)) return true;

            // ② 选牌的必须是**我们的**影子玩家，而且这只 Boss 是「抉择储」
            var boss = player?.Creature?.Monster as Monsters.CharBossMonster;
            if (boss == null || !ChoiceRegent.IsChoiceBoss(boss)) return true;

            // ③ 候选牌 = 她手里通过原版过滤的那些（技能牌、非不可打出）
            //    ⚠ 恐惧模式会**再打一次**「抉择，抉择」（见 CharBossMonster.RunChoiceFollowUpsAsync）：
            //      那次它自己也在手牌里、而且它本身是技能牌 ⇒ 必须把它自己排除掉，
            //      否则「从剩下的 4 张里选」会变成「4 张 + 抉择，抉择自己」；
            //      已经挑过的那张也一并排除（用户口径是「**剩下**的 4 张里选 1」）。
            var second = false;
            List<Type> alreadyPicked = new();
            try
            {
                alreadyPicked = ChoiceRegent.AllPicksFor(boss, boss.TurnNumber);
                second = alreadyPicked.Count > 0;
            }
            catch { second = false; }

            var candidates = new List<CardModel>();
            try
            {
                var hand = player!.PlayerCombatState?.Hand?.Cards;
                if (hand != null)
                {
                    foreach (var card in hand)
                    {
                        if (card == null) continue;
                        if (IsDecisionsDecisions(card)) continue;
                        if (second && alreadyPicked.Contains(card.GetType())) continue;
                        bool ok;
                        try { ok = filter == null || filter(card); } catch { ok = false; }
                        if (ok) candidates.Add(card);
                    }
                }
            }
            catch { /* 取不到就退回原版 */ }
            if (candidates.Count == 0)
            {
                Logger.Log("[CharBoss] 指导：候选牌为空 ⇒ 退回原版选牌（自动选择器）");
                return true;
            }

            // ④ 谁来选：多人时是**被她锁定的那位**（用户：「被他锁定的玩家选完后他才会打后面的牌」）
            var chooser = ResolveChooser(boss);
            if (chooser == null)
            {
                Logger.Log("[CharBoss] 指导：找不到可选的真人玩家 ⇒ 退回原版选牌");
                return true;
            }

            __result = ChooseAsync(context, candidates, chooser, boss, second);
            return false;
        }
        catch (Exception e)
        {
            try { Logger.Log("[CharBoss] 指导：接管选牌失败，放行原版: " + e.Message); } catch { /* 忽略 */ }
            return true;
        }
    }

    /// <summary>把候选牌摆给玩家、等他选完；返回只含那一张的序列（「抉择，抉择」只取第一张）。</summary>
    private static async Task<IEnumerable<CardModel>> ChooseAsync(PlayerChoiceContext context,
                                                                 List<CardModel> candidates,
                                                                 Player chooser,
                                                                 Monsters.CharBossMonster boss,
                                                                 bool second)
    {
        try
        {
            string listed = string.Join(",", candidates.Select(SafeEntry));
            Logger.Log($"[CharBoss] 指导：储君打出「抉择，抉择」⇒ 让 {SafeName(chooser)} 从 {candidates.Count} 张里挑一张" +
                       $"{(second ? "（恐惧模式·第二次）" : string.Empty)}（{listed}）");
        }
        catch { /* 日志失败不影响流程 */ }

        CardModel? picked = null;
        try
        {
            // ★★ v0.2.997（用户 2026-11-28：「统帅模式下如果回合结束时没切到被抉择储锁定的玩家，
            //   抉择储就会自己选（默认隐秘藏品 + 铸墙）。应该像其它选牌界面那样**跳到对应玩家的视角**」）：
            //   实测日志（就是因为没切视角）：
            //     `指导：选择界面出错，退回第一张: Cannot focus selection owner`
            //     `指导：玩家没给出选择 ⇒ 退回第一张 HIDDEN_CACHE`（第二次 BULWARK = 铸墙）
            //   ⇒ 弹界面之前先把本机视角切到那位玩家（`Core.SeatSwitch`；只有「本机能操控多座位」时才动手，
            //     普通联机绝不会去抢别人的座位）。切成功了 `LocalContext.IsMe(chooser)` 才为真，
            //     原版界面才不会抛 `Cannot focus selection owner`。
            bool onOwner = Core.SeatSwitch.SwitchTo(chooser, "这次「抉择，抉择」要由他来选");

            // ★★ v0.2.1074（用户 2026-12-03：「抉择储怎么还是自己选，而且我这次都换到被抉择储锁定的
            //   玩家身上了还选？」）：光看那句「退回第一张」根本判断不出卡在哪 —— 下一次一定要能一眼看出
            //   「是谁在选 / 本机是谁 / 界面为什么没出来」。所以弹界面前**打一行完整现场**。
            LogScene(boss, chooser, candidates, onOwner, second);

            // ⚠ 她出牌期间栈顶压着自动选择器：原版每个选牌入口开头都是
            //   `if (Selector != null) ⇒ 用选择器`，不摘下来界面根本不会出现。摘完记得还回去。
            //
            // ★ v0.2.640 曾改成网格界面（`FromSimpleGrid`）；用户否掉：「肯定用知识恶魔的界面，
            //   因为之前就没出过问题」⇒ 恢复知识恶魔界面（`NChooseACardSelectionScreen`），
            //   只在「候选 > 3 张」时换成我们自己发的复刻版（那个入口对 >3 张会直接 throw，
            //   而界面本身没有张数限制 —— 见 ChooseViaKnowledgeDemonAsync 的注释）。
            using (Core.SelectionCompat.SuspendForUi(chooser))
            {
                picked = candidates.Count <= 3
                    ? await CardSelectCmd.FromChooseACardScreen(context, candidates, chooser, false)
                    : await ChooseViaKnowledgeDemonAsync(context, candidates, chooser);
            }
        }
        catch (Exception e)
        {
            LogFullException("知识恶魔界面", e);
        }

        // ★★ v0.2.1074：**第二条通道** —— 知识恶魔那条路没给出选择（抛异常 / 返回 null）时，
        //   先用原版**网格界面**再试一次，而不是直接退回第一张。
        //   为什么值得再试：`FromSimpleGrid` 是原版正规入口，它自己会处理
        //   「本机该不该选 / 要不要等远端」这一整套（`ShouldSelectLocalCard`），
        //   比我们自己复刻的 `ChooseViaKnowledgeDemonAsync` 更不容易踩「视角/归属」的坑。
        if (picked == null)
        {
            try
            {
                using (Core.SelectionCompat.SuspendForUi(chooser))
                {
                    picked = await ChooseViaGridAsync(context, candidates, chooser);
                }
                if (picked != null)
                {
                    Logger.Log($"[CharBoss] 指导：知识恶魔界面没给结果 ⇒ **改用原版网格界面**，玩家选了 {SafeEntry(picked)}");
                }
            }
            catch (Exception e)
            {
                LogFullException("网格兜底", e);
            }
        }

        if (picked == null)
        {
            picked = candidates[0];
            Logger.Log($"[CharBoss] 指导：两条选牌界面都没拿到玩家的选择 ⇒ 退回第一张 {SafeEntry(picked)}" +
                       "（这一行说明界面确实没弹出来 / 玩家没点；把上下 20 行日志发我可定位）");
        }

        try { ChoiceRegent.NotePick(boss, boss.TurnNumber, picked.GetType(), second); }
        catch { /* 忽略 */ }

        return new List<CardModel> { picked };
    }

    /// <summary>
    /// **知识恶魔那个选牌界面**（`NChooseACardSelectionScreen`）的「不限张数」复刻。
    ///
    /// 为什么不直接用 `CardSelectCmd.FromChooseACardScreen`：它的第一句就是
    /// <code>
    /// if (cards.Count > 3) throw new ArgumentException("Only works with less than 3 cards", "cards");
    /// </code>
    /// 只能喂 3 张以内的牌（原版 `发现` / `类星体` 那种三选一）。而用户的设计是「会有 5 张牌」，
    /// 恐惧模式再挑第二张时还剩 4 张 ⇒ 两种都超限。
    ///
    /// 但**界面本身没有张数限制**（`ShowScreen(IReadOnlyList&lt;CardModel&gt;, bool)` 随便传），
    /// 那道检查只在外层那个静态方法里。所以这里把它拆开、逐句照抄
    /// `FromChooseACardScreen` 的「非选择器」分支，只去掉开头那个判断：
    /// <list type="number">
    ///   <item>`UndoEndTurnIfNecessary(player)` —— 玩家已经点了结束回合就撤回（她这一手要等玩家点完）；</item>
    ///   <item>`ReserveChoiceId` → `SignalPlayerChoiceBegun`（多人：其它客户端进入等待）；</item>
    ///   <item>自己是本机玩家 ⇒ `NPlayerHand.CancelAllCardPlay()` + `ShowScreen` + await `CardsSelected()`
    ///         ⇒ `PlayerChoiceResult.FromIndex(下标)` + `SyncLocalChoice`（把结果广播给其它端）；</item>
    ///   <item>不是本机 ⇒ `WaitForRemoteChoice` + `AsIndex()`（等房主那边选完）；</item>
    ///   <item>`SignalPlayerChoiceEnded`。</item>
    /// </list>
    /// 视觉、交互、同步语义与原版完全一致，只是张数不再受限。
    /// </summary>
    private static async Task<CardModel?> ChooseViaKnowledgeDemonAsync(
        PlayerChoiceContext context, List<CardModel> candidates, Player chooser)
    {
        // ① 撤回「已结束回合」（照抄 CardSelectCmd.UndoEndTurnIfNecessary）
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance;
            var state = chooser.Creature?.CombatState;
            if (combat != null && state != null
                && state.CurrentSide == MegaCrit.Sts2.Core.Combat.CombatSide.Player
                && combat.IsPlayerReadyToEndTurn(chooser))
            {
#if STS2_113
                combat.TryUndoReadyToEndTurn(chooser);
#else
                combat.UndoReadyToEndTurn(chooser);
#endif
            }
        }
        catch { /* 拿不到就跳过，界面照样弹 */ }

        var sync = MegaCrit.Sts2.Core.Runs.RunManager.Instance.PlayerChoiceSynchronizer;
        uint choiceId = sync.ReserveChoiceId(chooser);
#if STS2_111
        await context.SignalPlayerChoiceBegun(
            chooser, MegaCrit.Sts2.Core.Entities.Multiplayer.PlayerChoiceOptions.None);
#else
        await context.SignalPlayerChoiceBegun(
            MegaCrit.Sts2.Core.Entities.Multiplayer.PlayerChoiceOptions.None);
#endif
        try
        {
            // ② 本机玩家：弹界面、等他点
            if (MegaCrit.Sts2.Core.Context.LocalContext.IsMe(chooser))
            {
                try { MegaCrit.Sts2.Core.Nodes.Combat.NPlayerHand.Instance?.CancelAllCardPlay(); }
                catch { /* 只是停掉出牌动画，失败无所谓 */ }

                var screen = MegaCrit.Sts2.Core.Nodes.Screens.CardSelection.NChooseACardSelectionScreen
                    .ShowScreen(candidates, false);
                Logger.Log("[CharBoss] 指导：知识恶魔界面已弹出（等你点一张牌）" +
                           (screen != null ? string.Empty : " —— ⚠ ShowScreen 返回 null（界面没建出来）"));
                var chosen = await screen.CardsSelected();

                CardModel? first = null;
                if (chosen != null)
                {
                    foreach (var c in chosen) { first = c; break; }
                }
                Logger.Log(first != null
                    ? $"[CharBoss] 指导：玩家在界面上选了 {SafeEntry(first)}"
                    : "[CharBoss] 指导：知识恶魔界面返回空（界面被关掉 / 没点就关了）");
                int index = first == null ? -1 : candidates.IndexOf(first);
                try
                {
                    sync.SyncLocalChoice(chooser, choiceId,
                        MegaCrit.Sts2.Core.GameActions.PlayerChoiceResult
                            .FromIndex(index < 0 ? (int?)null : index));
                }
                catch (Exception e)
                {
                    Logger.Log("[CharBoss] 指导：同步本地选择失败（本地结果不受影响）: " + e.Message);
                }
                return first;
            }

            // ③ 别的客户端：等那名玩家选完
            var remote = await sync.WaitForRemoteChoice(chooser, choiceId);
            int remoteIndex = remote.AsIndex();
            return (remoteIndex < 0 || remoteIndex >= candidates.Count) ? null : candidates[remoteIndex];
        }
        finally
        {
            try { await context.SignalPlayerChoiceEnded(); }
            catch { /* 忽略 */ }
        }
    }

    /// <summary>
    /// **第二条通道**：原版网格选牌界面（`CardSelectCmd.FromSimpleGrid`）。
    ///
    /// 用户 2026-12-03 的原话是「肯定用知识恶魔的界面」—— 那条路仍然是**首选**；
    /// 这里只在它**没给出结果**（抛异常 / 返回 null）时再试一次，保证玩家还有机会自己选，
    /// 而不是默默退回第一张（用户看到的「还是自己选」）。
    ///
    /// 为什么网格这条路更稳：`FromSimpleGrid` 是原版正规入口，它自己会按
    /// `ShouldSelectLocalCard(player)` 判断「本机该不该弹界面 / 要不要等远端的选择」，
    /// 不需要我们在外面替它对齐视角。
    /// </summary>
    private static async Task<CardModel?> ChooseViaGridAsync(PlayerChoiceContext context,
                                                            List<CardModel> candidates, Player chooser)
    {
        var prefs = new CardSelectorPrefs(
            new MegaCrit.Sts2.Core.Localization.LocString("gameplay_ui", "CHOOSE_CARD_HEADER"), 1);
        var result = await CardSelectCmd.FromSimpleGrid(context, candidates, chooser, prefs);
        if (result == null) return null;
        foreach (var card in result) return card;      // 「抉择，抉择」只取第一张
        return null;
    }

    /// <summary>
    /// 弹界面前把「现场」打一行：谁在选 / 本机是谁 / 能不能切视角 / 候选几张。
    /// 用户反复报「还是自己选」而日志里只有一句「退回第一张」时，靠这一行才能分清是
    /// 「目标座位不对」「本机切不过去」还是「界面弹出来了但没人点」。
    /// </summary>
    private static void LogScene(Monsters.CharBossMonster boss, Player chooser,
                                 List<CardModel> candidates, bool onOwner, bool second)
    {
        try
        {
            ulong? meNet = null;
            bool isMe = false;
            try
            {
                meNet = MegaCrit.Sts2.Core.Context.LocalContext.NetId;
                isMe = MegaCrit.Sts2.Core.Context.LocalContext.IsMe(chooser);
            }
            catch { /* 忽略 */ }

            bool canSwitch = false;
            try { canSwitch = Core.SeatSwitch.CanSwitchSeats; } catch { /* 忽略 */ }

            Logger.Log($"[CharBoss] 指导现场：要选的是 P#{SafeName(chooser)}(NetId={SafeNetId(chooser)})、" +
                       $"本机 NetId={meNet?.ToString() ?? "?"}、IsMe={isMe}、能切视角={canSwitch}" +
                       $"（本次切换结果={onOwner}）、候选 {candidates.Count} 张、恐惧第二挑={second}、" +
                       $"自动选择器挂起={Core.SelectionCompat.IsSuspended(chooser)}" +
                       $"｜搭子：{TeammateState(boss)}");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// 「穷仔的尖塔搭子」对这次选牌到底会不会插手（用户 2026-12-03 问的就是这件事）。
    ///
    /// 反编译 0.2.8：`CommanderChoices` 是个 `[HarmonyPriority(800)]` 前缀，挂在
    /// `CardSelectCmd` 所有返回 `Task&lt;T&gt;` 的方法上；只有当
    /// `CommanderMode.Active &amp;&amp; DuoSession.Local(参数里那个 Player)` 时才接管。
    /// 这次选牌的 Player 是**她的影子玩家**、不是本机管的座位 ⇒ 它应当放行。
    /// 这里把三个值都打出来（`CommanderMode.Active` / `DuoSession.Local(影子玩家)` / 有没有那个前缀），
    /// 下一次日志就能一句话回答「是不是它把选牌端走了」。
    /// </summary>
    private static string TeammateState(Monsters.CharBossMonster? boss)
    {
        try
        {
            var asm = FindAssembly("AiTeammate");
            if (asm == null) return "没装";

            // ① CommanderMode.Active
            string active = "?";
            try
            {
                var t = asm.GetType("AiTeammate.CommanderMode");
                var p = t?.GetProperty("Active", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var v = p?.GetValue(null) ?? t?.GetField("Active",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                if (v is bool b) active = b.ToString();
            }
            catch { /* 忽略 */ }

            // ② DuoSession.Local(她的影子玩家)
            string local = "?";
            try
            {
                var t = asm.GetType("AiTeammate.DuoSession");
                var m = t?.GetMethod("Local", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var shadow = boss?.Shadow;
                if (m != null && shadow != null) local = (m.Invoke(null, new object[] { shadow }) as bool?)?.ToString() ?? "?";
            }
            catch { /* 忽略 */ }

            return $"Active={active}、DuoSession.Local(她的影子玩家)={local}（它只对本机真座位接管 ⇒ 我们这次应当由我们自己接管）";
        }
        catch (Exception e) { return "读不到: " + e.Message; }
    }

    private static System.Reflection.Assembly? FindAssembly(string name)
    {
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase)) return a;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>把异常的**完整类型 + 栈**打出来（只记前 3 次，避免刷屏）。</summary>
    private static void LogFullException(string where, Exception e)
    {
        try
        {
            if (_stackLogs++ >= 3) return;
            Logger.Log($"[CharBoss] 指导：{where}出错（完整栈，第 {_stackLogs} 次）: {e}");
        }
        catch { /* 忽略 */ }
    }

    private static int _stackLogs;

    /// <summary>被锁定的玩家；拿不到就用第一个真人玩家。</summary>
    private static Player? ResolveChooser(Monsters.CharBossMonster boss)
    {
        try
        {
            var locked = BossLockOn.TargetFor(boss);
            if (locked != null) return locked;
        }
        catch { /* 继续兜底 */ }
        try
        {
            var players = BossLockOn.RealPlayers(boss.CombatState);
            if (players != null && players.Count > 0) return players[0];
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static bool IsDecisionsDecisions(AbstractModel? source)
    {
        try
        {
            if (source == null) return false;
            if (source is MegaCrit.Sts2.Core.Models.Cards.DecisionsDecisions) return true;
            return string.Equals(source.Id.Entry, "DECISIONS_DECISIONS", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    private static string SafeName(Player? player)
    {
        try { return player?.Creature?.Name ?? "?"; } catch { return "?"; }
    }

    private static ulong SafeNetId(Player? player)
    {
        try { return player?.NetId ?? 0UL; } catch { return 0UL; }
    }
}
