#if STS2_111   // 观者 Boss 只在这个构建里
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;

namespace CharacterBosses.Powers;

/// <summary>
/// 一层 1 号观者 Boss「**预见观**」的特殊效果「**通晓万物**」（用户 2026-11-17）：
///
/// > 通晓万物：每当观者触发先见之明时，将你抽牌堆中的一张随机牌丢弃。
/// > 恐惧增强：修改特殊效果为「每当观者**预见**时，将你抽牌堆中的一张随机牌丢弃。」
/// > PS：预见是从抽牌堆里弃牌的，所以被弃的牌不用在她手牌中显示。
///
/// ## 触发点（反编译 A 版 `Watcher.dll` 取到的两个钩子）
/// · **普通模式**：**观者自己的回合开始时**，只要她身上带着「先见之明」（`ForesightPower`）就触发一次
///   —— 由 `BossHookBridge.FireSideTurnStart`（她每个回合开始时调一次）驱动。
///   ⚠ 以前挂的是 `ForesightPower.BeforeHandDrawCompat`，但那条钩子是**每次都广播给所有 Power** 的：
///   原版 power 自己会判 `player == Owner.Player`（不是她的抽牌就什么都不做），我们那条 postfix 没判
///   ⇒ **真人玩家回合开始抽牌时**也会触发一次，玩家看到的就是「我的回合刚开始她就丢我一张牌」
///   （用户 2026-11-18 反馈）。现在改由她自己的回合开始显式触发，时机与卡面「每回合开始预见 3」一致。
/// · **恐惧模式**：改成 `WatcherMod.WatcherCombatHelper.Scry` —— 任何「预见」
///   （天眼 / 斩破命运 / 美琅脂洗牌 / 先见之明…）都算，正好对应用户那句「每当观者**预见**时」。
///
/// ## 结算口径
/// · **单体**：只对被这只 Boss 锁定的那位玩家生效（`BossLockOn.PureVictim`）——
///   和其它特殊效果一致，多人时其余玩家不受影响；
/// · 从该玩家**抽牌堆**里随机挑 1 张，`CardPileCmd.Add(card, PileType.Discard, CardPilePosition.Random)`
///   丢进弃牌堆（和「预见」本身同一个语义：从抽牌堆弃牌）；
/// · 抽牌堆是空的时候就白给一次（不抽牌、不补牌）。
/// </summary>
public sealed class BossOmnisciencePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPlayVfx => false;

    private static int _logs;

    /// <summary>★ v0.2.1775：触发了这次「预见」的玩家（`PureVictim` 拿不到目标时兜底用）。</summary>
    internal static Player? PendingTarget;

    /// <summary>★ v0.2.1777：上一次结算的时刻（两个触发源去重）。</summary>
    private static long _lastTriggerMs;
    private static bool _installed;
    private static int _installAttempts;

    /// <summary>她被挂上这层能力时顺手把两个触发钩子装上（幂等）。</summary>
    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        try { TryInstall(); } catch { /* 绝不影响战斗 */ }
        return Task.CompletedTask;
    }

    // ── 钩子安装 ───────────────────────────────────────────────────────────
    internal static void TryInstall()
    {
        if (_installed) return;
        _installAttempts++;
        try
        {
            bool okAny = false;

            // ① 恐惧模式：任何「预见」（Scry）都算
            var combatHelper = WatcherCards.T("WatcherCombatHelper");
            var scry = combatHelper?.GetMethod("Scry",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            // ★★★ v0.2.1773（用户 2026-12-31：「增强预见观，普通模式 = 先见之明触发；
            //   恐惧模式改为『每当观者预见时，将你抽牌堆中的 1 张随机牌丢弃』」）：
            //   v0.2.762 曾把这条「任何预见都算」的钩子摘掉（那时两端都改走「她回合开始 + 先见之明」）；
            //   现在**恐惧模式重新挂上**它（`ScryScopePostfix` 自己只在 `DreadMode.IsActive` 时动手），
            //   普通模式照旧走「她回合开始 + 身上有先见之明」那条。
            if (scry != null)
            {
                okAny = true;
                try
                {
                    PatchSafe("characterbosses.omni.scry", scry,
                        new HarmonyMethod(typeof(BossOmnisciencePower)
                            .GetMethod(nameof(ScryScopePostfix), BindingFlags.Static | BindingFlags.NonPublic)!));
                }
                catch (Exception e) { Logger.Log("[CharBoss] 通晓万物：恐惧模式「预见」钩子挂载失败: " + e.Message); }
            }
            // ② 顺手装上「迂回不自动返手」（预见观的牌里只有她会带迂回）。
            //   ⚠ 必须放在「找不到 WatcherCombatHelper 就 return」**之前**：B 版观者根本没有这个类
            //   ⇒ 以前直接从上面 return，这条永远装不上（用户 2026-11-18：「迂回返手还是没拦住」，
            //   日志里 0.2.756~0.2.760 一次「迂回：…」都没有，就是证据）。
            try { BossWeaveNoReturn.TryInstall(); } catch { /* 忽略 */ }

            if (combatHelper == null)
            {
                if (_installAttempts <= 3) Logger.Log("[CharBoss] 通晓万物：暂时没找到观者的 WatcherCombatHelper（B 版没有这个类，正常）");
                return;
            }

            _installed = true;
            Logger.Log("[CharBoss] 通晓万物：已挂上恐惧模式的「预见」钩子；普通模式改由她的回合开始触发" +
                       (okAny ? "" : "（Scry 入口没找到，恐惧模式可能不触发）"));
        }
        catch (Exception e) { Logger.Log("[CharBoss] 通晓万物：挂钩失败: " + e.Message); }
    }

    private static void PatchSafe(string id, MethodBase target, HarmonyMethod postfix)
    {
        try { new Harmony(id).Patch(target, postfix: postfix); }
        catch (Exception e) { Logger.Log($"[CharBoss] 通晓万物：{id} 挂载失败: {e.Message}"); }
    }

    /// <summary>
    /// **她自己的回合开始**（用户 2026-11-18：「先见之明应该在她回合开始触发，而不是玩家回合开始」）。
    /// 由 <see cref="Core.BossHookBridge"/> 的 `FireSideTurnStart` 每个 Boss 回合调一次。
    ///
    /// 触发条件三条缺一不可：
    /// ① 不是恐惧模式（恐惧走 Scry 那条：每次预见都算）；
    /// ② 她身上挂着「通晓万物」（= 这一场真的是预见观）；
    /// ③ 她已经打出过「先见之明」（`ForesightPower`）—— 它自己就是「每回合开始预见 3」，
    ///    所以没打出来之前不该有任何弃牌（她第 3 回合才打出它）。
    /// </summary>
    internal static void OnBossTurnStart(Monsters.CharBossMonster boss, PlayerChoiceContext? ctx)
    {
        try
        {
            if (boss?.Creature == null) return;
            // ★ v0.2.762（用户 2026-11-18）：普通 / 恐惧**都**在「她回合开始 + 身上有先见之明」时触发；
            //   恐惧模式不再走「任何预见都算」那条（改成沿用之前普通模式的效果）。
            if (boss.Creature.GetPower<BossOmnisciencePower>() == null) return;
            // ★ v0.2.1773：恐惧模式改由「任何预见」那条钩子（`ScryScopePostfix`）触发 ⇒ 这里不再重复结算
            //   （否则「她回合开始 + 先见之明」和紧接着那次预见的 Scry 会各弃一张 = 一次预见弃两张）。
            // ★★★ v0.2.1777（用户 2026-12-31：「先见之明似乎没有使她弃牌」）：
            //   「先见之明」在**她的回合开始**自己跑的那次预见走的不是 `WatcherCombatHelper.Scry`
            //   ⇒ 恐惧模式的「任何预见」钩子抓不到它 ⇒ 这种预见一张都不弃。
            //   所以两档都在「她回合开始 + 身上有先见之明」时结算（判据同普通模式）；
            //   「任何预见」那条钩子照旧管其余的预见，两者在 `TriggerAsync` 里用 250ms 去重防双份。
            if (!HasForesight(boss.Creature)) return;

            // 同一个 Boss 回合只结算一次（FireSideTurnStart 理论上只调一次，这里再兜一层）
            int turn = 0;
            try { turn = boss.Shadow?.PlayerCombatState?.TurnNumber ?? 0; } catch { turn = 0; }
            if (ReferenceEquals(boss, _lastTurnBoss) && turn == _lastTurnNumber) return;
            _lastTurnBoss = boss;
            _lastTurnNumber = turn;

            var context = ctx ?? new BlockingPlayerChoiceContext();
            // ★★ v0.2.1103（玩家 2026-12-05 确认：「卡死那一刻抽牌堆是空的」）：
            //   先把「这次到底会不会真的发生预见」**同步**判掉 —— 没有锁定玩家 / 他在方外人旁观 /
            //   他的**抽牌堆是空的** ⇒ 什么都不做（连闸门都不占）。
            //   这正是 v0.2.1102 修的卡死现场：`TriggerAsync` 在「抽牌堆空」那条**提前 return**，
            //   而闸门是在它之前**同步**占上的 ⇒ 放行永远走不到 ⇒ 她和同场所有 Boss 就此停摆。
            if (!DreadMode.IsActive && !CanScryNow(boss, out string whyNot))
            {
                if (_skipLogs++ < 12)
                    Logger.Log($"[CharBoss] 通晓万物（先见之明·她回合开始）：{whyNot} ⇒ 这次不预见、也不占闸门");
                return;
            }

            // ★ v0.2.767（用户 2026-11-18）：普通模式会让玩家「预见 2」⇒ 先把闸门**同步**占住
            //   （她这一回合一张牌都还没打出去），等玩家选完牌 `TriggerAsync` 里再放行。
            //   恐惧模式玩家不预见 ⇒ 不占。
            if (!DreadMode.IsActive) Core.ScryGate.Hold();
            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(TriggerAsync(boss, context, "先见之明（她回合开始）"));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 通晓万物：回合开始触发失败（不影响战斗）: " + e.Message);
            // 闸门已经 Hold 过（见上面），这里兜一层：任何异常都不许把它永久关上
            try { if (!DreadMode.IsActive) Core.ScryGate.Release(); } catch { /* 忽略 */ }
        }
    }

    private static Monsters.CharBossMonster? _lastTurnBoss;
    private static int _lastTurnNumber = int.MinValue;

    /// <summary>「这次跳过触发」的日志条数上限。</summary>
    private static int _skipLogs;

    /// <summary>
    /// 现在真的能对「被锁定的玩家」跑一次预见吗 —— **同步**判定，用在占闸门之前。
    ///
    /// 判据与 `TriggerCoreAsync` 里那几条提前 return 一一对应（没有锁定玩家 / 方外人旁观 / 抽牌堆为空），
    /// 但必须在这里先判：闸门一旦占上，而 `TriggerCoreAsync` 又提前返回，就会整场卡死
    /// （玩家 2026-12-05 反馈的现场，抽牌堆为空）。
    /// </summary>
    private static bool CanScryNow(Monsters.CharBossMonster boss, out string why)
    {
        why = string.Empty;
        try
        {
            var target = BossLockOn.PureVictim(boss, boss.CombatState);
            if (target == null) { why = "没有锁定的玩家"; return false; }
            if (Core.OutsiderCompat.PlayerIsBystander(target))
            {
                why = $"{(target.Creature?.Name ?? "该玩家")} 正在「旁观」（方外人）";
                return false;
            }
            var draw = target.PlayerCombatState?.DrawPile?.Cards;
            if (draw == null || draw.Count == 0)
            {
                why = $"{(target.Creature?.Name ?? "该玩家")} 的抽牌堆是空的";
                return false;
            }
            return true;
        }
        catch (Exception e)
        {
            why = "判定失败: " + e.Message;
            return false;
        }
    }

    /// <summary>她身上有没有「先见之明」（`WatcherMod.ForesightPower`，用类型名判，不硬引用观者 mod）。</summary>
    private static bool HasForesight(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            var type = WatcherCards.T("ForesightPower");
            if (type == null) return false;
            foreach (var power in creature.Powers)
                if (power != null && power.GetType() == type) return true;
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>`WatcherCombatHelper.Scry(...)` 之后：恐惧模式下任何预见都触发。</summary>
    private static void ScryScopePostfix(object[] __args)
    {
        try
        {
            if (!DreadMode.IsActive) return;
            var player = FirstPlayerIn(__args);
            var boss = BossOfShadow(player);
            if (boss == null) return;
            var ctx = new BlockingPlayerChoiceContext();
            // ★★ v0.2.1775（用户 2026-12-31：「恐惧模式下没有成功给玩家弃牌」）：
            //   `BossLockOn.PureVictim` 只在**多人**里有锁定目标 —— 单人 / 还没建锁定时它返回 null
            //   ⇒ 日志里是 `通晓万物（预见）：没有锁定的玩家 ⇒ 这次不弃`（三次，抓的就是这个）。
            //   这里把「触发了这次预见的玩家」当兜底目标记下，由 `TriggerCoreAsync` 取用。
            PendingTarget = player;
            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(TriggerAsync(boss, ctx, "预见"));
        }
        catch { /* 忽略 */ }
    }

    // ── 真正的结算 ─────────────────────────────────────────────────────────
    /// <summary>
    /// 从**被锁定玩家**的抽牌堆随手弃 1 张（恐惧）/ 让他预见 2（普通）。
    ///
    /// ★★ v0.2.1102（玩家反馈「手机端遇到观者 boss（预见观）卡死」）：
    ///   **闸门泄漏**的根治。`OnBossTurnStart` 会先同步 `ScryGate.Hold()`（她这一回合一张牌都还没打出去），
    ///   放行只写在下面「预见」那一段的 `finally` 里 —— 于是**任何提前 return / 抛异常都会把闸门永久关上**：
    ///   <list type="bullet">
    ///   <item>被锁定的玩家处于「方外人」旁观 ⇒ 免疫干涉，直接 return；</item>
    ///   <item>他的抽牌堆是空的（或没有锁定的玩家）⇒ 直接 return；</item>
    ///   <item>`BossLockOn.PureVictim` 之类在 try 之前抛异常 ⇒ 外层 catch，不 release。</item>
    ///   </list>
    ///   而 `CharBossMonster.PlayOne` 开头就 `await ScryGate.WaitAsync()`、`StrayBossCardQueuePatch.HoldReap`
    ///   也会一直是 true ⇒ **她和同场所有 Boss 永远不再出牌、残留卡面也不再被回收 = 整场卡死**。
    ///   现在改成「只要没走恐惧模式，本方法无论怎么退出都放行」（幂等，重复 release 无副作用）。
    /// </summary>
    internal static async Task TriggerAsync(Monsters.CharBossMonster boss, PlayerChoiceContext? ctx, string source)
    {
        // ★ v0.2.1777：两档触发源（「她回合开始 + 先见之明」与「任何预见」钩子）可能同时命中同一件事
        //   ⇒ 250ms 内只结算一次，避免一次预见弃两张。
        try
        {
            long nowMs = System.Environment.TickCount64;
            if (nowMs - _lastTriggerMs < 250) return;
            _lastTriggerMs = nowMs;
        }
        catch { /* 忽略 */ }
        bool holdsGate = !DreadMode.IsActive;
        try { await TriggerCoreAsync(boss, ctx, source); }
        catch (Exception e) { Logger.Log("[CharBoss] 通晓万物结算失败（不影响战斗）: " + e.Message); }
        finally
        {
            // 幂等：正常路径里 `TriggerCoreAsync` 自己也放过一次；这里只兜「提前 return / 抛异常」那几条
            if (holdsGate) Core.ScryGate.Release();
        }
    }

    private static async Task TriggerCoreAsync(Monsters.CharBossMonster boss, PlayerChoiceContext? ctx, string source)
    {
        try
        {
            if (boss?.Creature == null) return;
            var combat = boss.CombatState;
            var target = BossLockOn.PureVictim(boss, combat);
            // ★ v0.2.1775：没有锁定目标时（单人 / 锁定还没建）退回「触发这次预见的玩家」；
            //   再没有就取场上唯一的真人玩家。
            if (target == null)
            {
                // ★★★ v0.2.1776（用户 2026-12-31：「还是不弃牌」—— 日志里弃的其实是 `预见观 抽牌堆里的 X`，
                //   也就是**她自己（影子玩家）**的抽牌堆！）：`FirstPlayerIn(__args)` 传回来的那个 Player
                //   可能就是她的影子玩家 ⇒ `PendingTarget` 只有在它确实是**真人玩家**时才采纳。
                try
                {
                    var players = BossLockOn.RealPlayers(combat);
                    if (players != null && players.Count > 0)
                    {
                        bool okPending = false;
                        if (PendingTarget != null)
                            foreach (var pl in players) if (ReferenceEquals(pl, PendingTarget)) { okPending = true; break; }
                        target = okPending ? PendingTarget : (players.Count == 1 ? players[0] : null);
                    }
                }
                catch { /* 忽略 */ }
            }
            PendingTarget = null;

            // ★ v0.2.1020（方外人 The Outsider 兼容）：他在「旁观」时免疫一切干涉
            //   ⇒ 「通晓万物」对他**整个不结算**（既不弃牌，也不跑预见 2；预见也会动他的抽牌堆顺序）。
            //   用户 2026-11-30：「只要处于旁观，任何干涉都要被拦掉」。
            if (Core.OutsiderCompat.PlayerIsBystander(target))
            {
                if (_logs++ < 12)
                    Logger.Log($"[CharBoss] 通晓万物（{source}）：{(target?.Creature?.Name ?? "该玩家")} 处于方外人「旁观」" +
                               "⇒ 免疫干涉，这次不弃牌也不预见");
                return;
            }

            var pcs = target?.PlayerCombatState;
            var draw = pcs?.DrawPile?.Cards;
            if (draw == null || draw.Count == 0)
            {
                if (_logs++ < 12)
                    Logger.Log($"[CharBoss] 通晓万物（{source}）：{(target == null ? "没有锁定的玩家" : (target.Creature?.Name ?? "该玩家") + " 的抽牌堆是空的")} ⇒ 这次不弃");
                return;
            }

            // ★★★ v0.2.1774（用户 2026-12-31 截图：`每当观者触发先见之明时，你预见 2 张牌。` + 「描述没改」）：
            //   普通模式**不再**「你预见 2 张」，改成和恐惧模式一样「从抽牌堆随机弃 1 张」；
            //   两档的区别只在**触发条件**：普通 = 她回合开始且身上有「先见之明」；恐惧 = 任何「预见」（见 ScryScopePostfix）。
            Core.ScryGate.Release();      // 现在两档都不弹预见界面 ⇒ 不必占闸门
            // ★★ v0.2.1174（联机不同步）：`Rng.Chaotic` 是**本机随机、不联网** ⇒ 两端挑到的牌不一样，
            //   弃进弃牌堆的牌就不同 ⇒ 状态当场分叉。改成**只由同步状态算**（玩家 NetId + 回合号 + 张数），
            //   两端必然算出同一个下标，也不再消耗任何共享随机数。
            int seedMix;
            try { seedMix = (int)(target!.NetId % 100000UL); } catch { seedMix = 0; }
            int roundNo;
            try { roundNo = Math.Max(1, target!.Creature?.CombatState?.RoundNumber ?? 1); } catch { roundNo = 1; }
            int divisor = Math.Max(1, draw.Count);
            int index = (((seedMix % divisor) + (roundNo * 31) % divisor + (draw.Count * 17) % divisor) % divisor + divisor) % divisor;
            var card = draw[Math.Max(0, Math.Min(index, draw.Count - 1))];
            if (card == null) return;

            await CardPileCmd.Add(card, PileType.Discard, CardPilePosition.Random, null, false);
            if (_logs++ < 12)
                Logger.Log($"[CharBoss] 通晓万物（{source}）：{(target!.Creature?.Name ?? "该玩家")} 抽牌堆里的 {SafeEntry(card)} 被弃掉了" +
                           $"（剩 {Math.Max(0, draw.Count)} 张）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 通晓万物结算失败（不影响战斗）: " + e.Message); }
    }

    /// <summary>
    /// 对某位玩家跑一次「**预见 N**」（走观者 mod 自己的 `WatcherCombatHelper.Scry`，
    /// 弃牌 / 触发「被预见」相关钩子的行为与卡牌完全一致）。返回实际预见的张数。
    /// 用户 2026-11-18 的削弱：普通模式的「通晓万物」= 每当她触发先见之明时，**你预见 2**。
    /// </summary>
    private static async Task<int> ScryPlayerAsync(PlayerChoiceContext? ctx, Player? player, int amount)
    {
        try
        {
            if (player == null || amount <= 0) return 0;
            var useCtx = ctx ?? new BlockingPlayerChoiceContext();

            // ★ v0.2.765（用户 2026-11-18：「预见观现在的特殊效果不触发了」）：
            //   上一版只认 A 版的 `WatcherMod.WatcherCombatHelper.Scry(ctx, player, amount, source)`，
            //   而 **B 版（lamali）根本没有这个类** —— 它的预见入口是
            //   `Watcher.Code.Commands.MultiplayerCmd.Scry(ctx, source, players, amount)`。
            //   B 版玩家因此拿不到入口 ⇒ 普通模式的「你预见 2」什么都不做，看起来就是「不触发」。
            //   现在两版按**参数形状**自动认：p2 是 Player ⇒ A 版；p3 是 IEnumerable<Player> ⇒ B 版。
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    string? an = asm.GetName().Name;
                    if (an == null) continue;
                    if (!an.StartsWith("Watcher", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var ty in asm.GetTypes())
                    {
                        if (ty == null) continue;
                        System.Reflection.MethodInfo[] methods;
                        try { methods = ty.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static); }
                        catch { continue; }
                        foreach (var m in methods)
                        {
                            if (m == null || m.Name != "Scry") continue;
                            var ps = m.GetParameters();
                            if (ps.Length != 4) continue;
                            object?[]? args = null;
                            if (ps[1].ParameterType == typeof(Player) && ps[2].ParameterType == typeof(int))
                            {
                                object? source = ps[3].ParameterType.IsValueType ? Activator.CreateInstance(ps[3].ParameterType) : null;
                                args = new object?[] { useCtx, player, amount, source };
                            }
                            else if (ps[3].ParameterType == typeof(int))
                            {
                                args = new object?[] { useCtx, null, new List<Player> { player }, amount };
                            }
                            if (args == null) continue;
                            object? r = m.Invoke(null, args);
                            if (r is Task task) await task;
                            if (_logs++ < 12)
                                Logger.Log($"[CharBoss] 通晓万物：让玩家预见 {amount}（{ty.FullName}.{m.Name}，{an}）");
                            return amount;
                        }
                    }
                }
                catch { /* 单个程序集失败继续 */ }
            }
            Logger.Log("[CharBoss] 通晓万物：没找到任何观者的 Scry 入口 ⇒ 这次不预见");
            return 0;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 通晓万物：让玩家预见失败（不影响战斗）: " + e.Message);
            return 0;
        }
    }
    private static string SafeEntry(CardModel? card)
    {
        try { return card?.Id.Entry ?? "?"; } catch { return "?"; }
    }

    /// <summary>「这个生物就是我们的某只 Boss」→ 那只 Boss。</summary>
    private static Monsters.CharBossMonster? BossOf(Creature? creature)
    {
        try
        {
            if (creature?.Monster is Monsters.CharBossMonster b) return b;
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>「这位玩家的影子 = 我们的某只 Boss」→ 那只 Boss。</summary>
    private static Monsters.CharBossMonster? BossOfShadow(Player? player)
    {
        if (player == null) return null;
        try
        {
            var enemies = player.Creature?.CombatState?.Enemies;
            if (enemies == null) return null;
            foreach (var e in enemies)
            {
                if (e?.Monster is Monsters.CharBossMonster b && ReferenceEquals(b.Shadow, player)) return b;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static Player? FirstPlayerIn(object[]? args)
    {
        if (args == null) return null;
        foreach (var a in args)
        {
            if (a is Player p) return p;
            if (a is IEnumerable<Player> many)
            {
                foreach (var q in many) return q;
            }
        }
        return null;
    }
}
#endif
