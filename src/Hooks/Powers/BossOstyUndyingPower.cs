using System;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 三层「**养手骨**」（亡灵契约师 · 奥斯提轴）的特殊效果「**不死**」—— 用户 2026-11-03 设计：
///
/// > 不死：奥斯提不会死亡。它仍然会替亡灵契约师承担未被格挡的攻击伤害直到奥斯提剩余 1 点生命值，
/// > 之后亡灵契约师会替奥斯提承担它受到的伤害。
/// > PS：…当它生命值为 1 时受到伤害（比如攻击了带有荆棘的玩家）或失去生命改为由亡灵契约师替它承担伤害。
/// > 和「为你而死」做好兼容，别递归了。
///
/// 分三条落地（都只认**她自己那只奥斯提**，其它 Boss 的奥斯提完全不受影响）：
///  1. **不会死**：`Hook.ShouldDie` 前缀 —— 只要是她的奥斯提、且 HP ≤ 0，就判定「不死」
///     （`__result = false`），并把 HP 拉回 1（`CreatureCmd.Heal` 只补 1 点，代价最小）。
///  2. **HP 掉不到 1 以下**：`ModifyHpLostBeforeOsty/AfterOsty` 把奥斯提要吃的伤害/失去生命
///     截到「当前生命 − 1」⇒ 正常攻击打在奥斯提身上时，它永远停在 1 点。
///  3. **只剩 1 点之后改由她承担**：`DieForYouPower.ModifyUnblockedDamageTarget` 后置补丁 ——
///     原版会把「她挨的未格挡攻击伤害」改指向她的随从（奥斯提）；当奥斯提 HP ≤ 1 时我们把它改回
///     **她自己**，也就是「亡灵契约师替奥斯提承担」。
///     ⚠ 防递归：这个钩子在一次伤害里只会解析一次，但为了保险，改写后再进来时用
///     <see cref="Redirecting"/> 短路，避免「她 → 奥斯提 → 她」来回弹。
/// </summary>
public sealed class BossOstyUndyingPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldScaleInMultiplayer => false;

    /// <summary>防止「她 ⇄ 奥斯提」来回改目标（用户要求「别递归」）。</summary>
    [ThreadStatic] private static bool Redirecting;

    /// <summary>这只生物是不是**我们这只 Boss** 的奥斯提。</summary>
    internal static bool IsOwnBossOsty(Creature? creature, Creature? bossCreature = null)
    {
        try
        {
            if (creature == null) return false;
            if (!BossOsty.IsBossOsty(creature)) return false;      // 只认影子玩家的奥斯提
            var owner = creature.PetOwner?.Creature;
            if (owner == null || owner.Monster is not CharBossMonster boss) return false;
            // 这一档是不是养手骨（特殊效果在场时才有这层 power；这里再兜一层按 power 判）
            if (boss.Creature == null) return false;
            try { if (boss.Creature.GetPower<BossOstyUndyingPower>() == null) return false; }
            catch { return false; }
            if (bossCreature != null && !ReferenceEquals(owner, bossCreature)) return false;
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// 奥斯提要吃的伤害/失去生命，最多只能掉到 1 点。
    ///
    /// ⚠⚠ v0.2.1086（用户 2026-12-03：「我不出牌 boss 怎么也自己掉血了」）：
    ///   v0.2.1085 曾在这里**补一笔伤害把溢出转给她** —— **这是错的，已整段删除**。
    ///   原因：这两个钩子（`ModifyHpLostBeforeOsty/AfterOsty`）**在伤害预览/数字试算里也会被调用**，
    ///   从「算数字」的钩子里发起真实伤害 ⇒ 玩家什么都不做、甚至只是悬停刷新一下，她就会掉血。
    ///   ⇒ 铁律：**「算数字」的钩子里绝不许发起真实伤害**。
    ///
    /// 现在的做法：溢出只在**确实是一次真实伤害**时才补，预览/试算期间只做截断
    /// （和 v0.2.1085 之前完全一致，绝不会凭空掉血）。判「真伤害」的判据：
    ///   · 0.113 及以前：只有 <see cref="RealDamageGate.Inside"/>（`Depth` 计数）这一层启发式；
    ///   · **0.115 起**：官方把 `DamagePreviewTiming` 当参数传进来了 ⇒ 以 `timing == None` 为**权威判据**，
    ///     `RealDamageGate.Inside` 降级成兜底（两道都要过才补，见方法体）。
    /// </summary>
    private static decimal CapToLeaveOne(Creature? target, decimal amount, ValueProp props,
                                        Creature? dealer, CardModel? cardSource
#if STS2_115
        // ★ 0.115 起官方把「这一次是预览还是真扣」变成了显式入参（见下方 115 分支注释）
        , DamagePreviewTiming timing
#endif
        )
    {
        try
        {
            if (amount <= 0) return amount;
            if (!IsOwnBossOsty(target)) return amount;
            int hp = target!.CurrentHp;
            decimal allowed = Math.Max(0, hp - 1);
            if (amount <= allowed) return amount;

            // ★★★ v0.2.1787（玩家 2026-12-31 联机反馈「养手骨会直接不同步」，两份 divergence 报告实证）：
            //   **`allowed == 0`（奥斯提已经只剩 1 血）时不再从这里补溢出。**
            //   这种「它一点都吃不下」的情况本来就由 <see cref="RedirectWhenOneHpPatch"/> 负责
            //   （把这一击的目标改回亡灵契约师本人）—— 那只是「改算出来的数字」，两端一定一致。
            //   以前这里**又**补一次 `CreatureCmd.Damage` ⇒ 同一击里 Osty 吃 4、亡灵契约师再吃 4：
            //   房主日志 `HP OSTY −4（5/12）` → `HP NECROBINDER_BOSS −4（504）` + 不死溢出，
            //   客人只有 `HP OSTY −4`；状态转储里 creatures[3].currentHp 房主 500 / 客人 504。
            if (allowed <= 0) return allowed;

            // ⚠ 预览/试算：只截断，绝不补伤害
#if STS2_115
            // ★★ 0.115 起的**权威判据**（`docs\plans\game-115-diff.md` §3 P0-①）：
            //   官方把 `DamagePreviewTiming` 一路塞进了 `Hook.ModifyHpLost` 与四个 `ModifyHpLost*Osty` 钩子。
            //   实测语义（反编译 0.115 `CreatureCmd`）：
            //     · `None`      = **真扣血** —— `CreatureCmd.Damage` 内部算结果时一律传 `None`（两处调用点都是）；
            //     · `Immediate` = 意图/攻击伤害的**预览**；
            //     · `Poison`    = 中毒伤害的**预览**（`PoisonPower` 里调 `GetDamageResultsPreview` 时传的就是它）。
            //   ⇒ 不再靠 `Depth` 计数猜「我是不是在真伤害里」：预览**一律只截断、绝不补伤害**。
            //   ⚠ 这比原来的启发式更严（原来是「只要不在 `CreatureCmd.Damage` 里就当预览」，而一次**真伤害内部**
            //     也可能嵌套算预览 —— 那时 `Depth > 0` 会误判成真伤害并补伤害）；真伤害时的行为**没有变化**。
            if (timing != DamagePreviewTiming.None) return allowed;
            // ★★★ v0.2.1787：0.115 上**不再要求** `RealDamageGate.Inside`。
            //   它是「本地调用栈」启发式（`CreatureCmd.Damage` 的前缀计数），而**联机时两端走的入栈路径
            //   并不一样**：玩家 2026-12-31 的两份 divergence 报告里，房主 `depth > 0` ⇒ 补了溢出
            //   （`HP NECROBINDER_BOSS −5` + `不死…溢出 5.0`），客人 `depth == 0` ⇒ 没补 ⇒
            //   creatures[2].currentHp 房主 469 / 客人 474。`timing == None` 是**官方显式入参**，
            //   两端必然一致 ⇒ 只认它。
#else
            // 兜底（0.113 及以前没有 timing 入参，只能靠它）：要求「确实在一次 `CreatureCmd.Damage` 里」。
            if (!RealDamageGate.Inside) return allowed;
#endif

            decimal overflow = amount - allowed;
            HandOverflowToOwner(target, allowed, overflow, props, dealer, cardSource);
            return allowed;
        }
        catch { return amount; }
    }

    /// <summary>
    /// 防重入：**一直保持到那笔补的伤害真正结算完**（v0.2.1087 修）。
    ///
    /// ⚠ v0.2.1086 的写法是 `finally { HandingOverflow = false; }` —— 而 `CreatureCmd.Damage`
    /// 是**异步**的，`finally` 在它还没结算时就跑了 ⇒ 那笔伤害打到她身上、又被「为你而死」转给奥斯提、
    /// 奥斯提只剩 1 血 ⇒ 又触发本类的补溢出……**无限套娃**。日志实证（22:49:46）：
    /// `OSTY −19` → 拆开补 14.75 → 她 −89.44（被伤害管道重新放大 ×6）→ 再拆 33.75 → 再 −89.44 → …
    /// 她 435 → 333 → 231 → 8 血，一口气掉了 400 多。
    /// ⇒ 现在用 Interlocked 闸门 + 在**任务结束时**才解锁。
    /// </summary>
    private static int _handingOverflow;

    /// <summary>
    /// ★★★ v0.2.1771（用户 2026-12-31 追问「昨天的疑似刀扇小刀打养手骨导致的不同步……是不是她特殊效果导致的」）：
    /// **溢出补伤改成「排队」—— 以前是「正在补的时候再来一笔就整笔丢掉」。**
    ///
    /// 旧写法：`if (Interlocked.CompareExchange(ref _handingOverflow, 1, 0) != 0) return;`
    /// ⇒ 第一笔溢出的 `CreatureCmd.Damage` 还没结算完（`ContinueWith` 里才解锁）时，
    ///   同一帧里来的**第二笔、第三笔溢出会被直接丢弃**（不掉血、不报错）。
    ///   **刀扇让小刀打全体、多段小刀**正好能在一帧里对奥斯提打出好几笔 ⇒ 丢不丢、丢几笔
    ///   **完全取决于那一端当帧的时序** ⇒ 一端多一笔伤害、另一端少一笔 ⇒ 联机分叉。
    /// 现在：闸门占用时把这一笔**入队**，等上一笔结算完（`ContinueWith`）再依次补上。
    /// （这一条本身是确定的：两端都会把每一笔溢出补齐。）
    /// </summary>
    private static readonly Queue<(Creature Owner, decimal Amount, Creature? Dealer, CardModel? CardSource)> OverflowQueue = new();

    /// <summary>把「奥斯提吃不下」的那部分转给她（只在真实伤害里调用，见 <see cref="CapToLeaveOne"/>）。</summary>
    private static void HandOverflowToOwner(Creature osty, decimal allowed, decimal overflow, ValueProp props,
                                            Creature? dealer, CardModel? cardSource)
    {
        var owner = osty.PetOwner?.Creature;
        if (owner == null || !owner.IsAlive) return;

        try
        {
            // 重入闸门：补的这一笔自己绝不再补（异步期间一直保持）
            if (System.Threading.Interlocked.CompareExchange(ref _handingOverflow, 1, 0) != 0)
            {
                OverflowQueue.Enqueue((owner, overflow, dealer, cardSource));   // ★ 排队，不再丢掉
                Logger.Log($"[CharBoss] 不死：又有一笔 {overflow:0.##} 点溢出（上一笔还在结算）⇒ 排队，等它结完接着补" +
                           $"（队列 {OverflowQueue.Count} 笔）");
                return;
            }
            SendOverflow(owner, overflow, dealer, cardSource);
            Logger.Log($"[CharBoss] 不死：这一击按「奥斯提只吃到剩 1 血」拆开 ⇒ 奥斯提吃 {allowed}、" +
                       $"溢出 {overflow} 点改由亡灵契约师承担（她 {owner.CurrentHp} 血；用 Unpowered 结算，" +
                       "不会被「为你而死」再转走、也不会被倍率放大）");
        }
        catch (Exception e)
        {
            _handingOverflow = 0;
            Logger.Log("[CharBoss] 不死：补溢出失败（按原版丢弃）: " + e.Message);
        }
    }

    /// <summary>真打一笔溢出（闸门由调用方持有；结算完在连续体里解锁 / 继续排队的下一笔）。</summary>
    private static void SendOverflow(Creature owner, decimal overflow, Creature? dealer, CardModel? cardSource)
    {
        try
        {
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            // ★ 必须用 `Unpowered`：
            //   ① 「为你而死」只拦 `IsPoweredAttack` ⇒ 用 Unpowered 才不会被再转回奥斯提（那样又套娃）；
            //   ② 力量 / 虚弱 / 易伤 / 致死性 这些倍率也都只对 PoweredAttack 生效 ⇒ 不会被**重复放大**
            //      （v0.2.1086 就是因为带着原始 props 重跑，14.75 被放大成 89.44）。
            var task = MegaCrit.Sts2.Core.Commands.CreatureCmd.Damage(
                ctx, owner, overflow, ValueProp.Unpowered, dealer, cardSource, null);
            _ = task.ContinueWith(t =>
            {
                var ex = t.Exception?.GetBaseException();
                if (ex != null) Logger.Log("[CharBoss] 不死：补溢出伤害异常: " + ex);
                DrainOverflowQueue();                      // 结算完才解锁 / 接着补排队的
            }, System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously);
        }
        catch (Exception e)
        {
            _handingOverflow = 0;
            Logger.Log("[CharBoss] 不死：补溢出失败（按原版丢弃）: " + e.Message);
        }
    }

    private static void DrainOverflowQueue()
    {
        try
        {
            while (true)
            {
                if (OverflowQueue.Count == 0) { _handingOverflow = 0; return; }
                var item = OverflowQueue.Dequeue();
                if (item.Owner == null || !item.Owner.IsAlive) continue;   // 她已经没了 ⇒ 这一笔作废
                SendOverflow(item.Owner, item.Amount, item.Dealer, item.CardSource);
                return;                                                    // 闸门继续占着，等这一笔结完
            }
        }
        catch
        {
            _handingOverflow = 0;
        }
    }

    /// <summary>
    /// 「现在确实在一次真实的 <c>CreatureCmd.Damage</c> 里」的闸门。
    ///
    /// 为什么需要它：`ModifyHpLostBeforeOsty/AfterOsty` 这些**算数字**的钩子也会在
    /// 伤害预览/意图试算里被调用（v0.2.1085 就是从那里补伤害，导致「不出牌 boss 自己掉血」）。
    /// 这里给 `CreatureCmd.Damage` 的全部重载套一个计数：**进入时 +1，返回的 Task 真正结束时 −1**，
    /// 于是钩子里就能问「我在不在真实伤害里」。
    /// </summary>
    [HarmonyPatch]
    internal static class RealDamageGate
    {
        internal static int Depth;
        internal static bool Inside => Depth > 0;

        internal static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var m in typeof(MegaCrit.Sts2.Core.Commands.CreatureCmd)
                         .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (m.Name != "Damage") continue;
                bool hasDecimal = false;
                foreach (var p in m.GetParameters())
                    if (p.ParameterType == typeof(decimal)) { hasDecimal = true; break; }
                if (!hasDecimal) continue;
                if (m.ReturnType != typeof(System.Threading.Tasks.Task<
                        System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.DamageResult>>))
                    continue;
                yield return m;
            }
        }

        private static void Prefix() => Depth++;

        private static void Postfix(ref System.Threading.Tasks.Task<
                                        System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.DamageResult>> __result)
        {
            try
            {
                if (__result == null || __result.IsCompleted) { Depth--; if (Depth < 0) Depth = 0; return; }
                __result = Wrap(__result);
            }
            catch { Depth--; if (Depth < 0) Depth = 0; }
        }

        private static async System.Threading.Tasks.Task<
            System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.DamageResult>> Wrap(
            System.Threading.Tasks.Task<System.Collections.Generic.IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.DamageResult>> inner)
        {
            try { return await inner; }
            finally { Depth--; if (Depth < 0) Depth = 0; }
        }
    }

#if STS2_115
    /// <summary>
    /// Osty 分段：奥斯提吸收之前的这段（她挨打时用，这里主要是兜住「直接打到奥斯提」）。
    /// ⚠ 0.115 起多一个 `DamagePreviewTiming timing`（末尾追加；`None` = 真扣，`Immediate`/`Poison` = 预览），
    /// 见 <see cref="CapToLeaveOne"/>。
    /// </summary>
    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
                                                   Creature dealer, CardModel cardSource, DamagePreviewTiming timing)
        => CapToLeaveOne(target, amount, props, dealer, cardSource, timing);

    /// <summary>Osty 分段：吸收之后（奥斯提自己挨打走这一段）。0.115：同样末尾多 `timing`。</summary>
    public override decimal ModifyHpLostAfterOsty(Creature target, decimal amount, ValueProp props,
                                                  Creature dealer, CardModel cardSource, DamagePreviewTiming timing)
        => CapToLeaveOne(target, amount, props, dealer, cardSource, timing);
#else
    /// <summary>Osty 分段：奥斯提吸收之前的这段（她挨打时用，这里主要是兜住「直接打到奥斯提」）。</summary>
    public override decimal ModifyHpLostBeforeOsty(Creature target, decimal amount, ValueProp props,
                                                   Creature dealer, CardModel cardSource)
        => CapToLeaveOne(target, amount, props, dealer, cardSource);

    /// <summary>Osty 分段：吸收之后（奥斯提自己挨打走这一段）。</summary>
    public override decimal ModifyHpLostAfterOsty(Creature target, decimal amount, ValueProp props,
                                                  Creature dealer, CardModel cardSource)
        => CapToLeaveOne(target, amount, props, dealer, cardSource);
#endif

    // ── Harmony：① 不会死；③ 只剩 1 点时改由她承担 ─────────────────

    /// <summary>
    /// ① 奥斯提**不会死亡**：`Hook.ShouldDie` 判定「不死」，并把 HP 补回 1 点。
    /// （正常路径下 ② 的截断已经让它掉不到 1 以下，这里是兜底：荆棘、其它模组的直接 LoseHp 之类。）
    /// </summary>
    [HarmonyPatch(typeof(Hook), nameof(Hook.ShouldDie))]
    public static class NeverDiePatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Creature creature, ref bool __result)
        {
            try
            {
                if (creature == null || creature.CurrentHp > 0) return true;
                if (!IsOwnBossOsty(creature)) return true;

                __result = false;                       // 不判死
                Logger.Log("[CharBoss] 不死：奥斯提本该死亡 → 判定不死，补回 1 点生命");
                try { _ = MegaCrit.Sts2.Core.Commands.CreatureCmd.Heal(creature, 1m); }
                catch (Exception e) { Logger.Log("[CharBoss] 不死：补回生命失败（不影响不死）: " + e.Message); }
                return false;
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 不死：判定失败，按原版执行: " + e.Message);
                return true;
            }
        }
    }

    /// <summary>
    /// ③ 原版「为你而死」会把**她**挨的未格挡攻击伤害改指向她的随从（奥斯提）。
    /// 当奥斯提只剩 1 点生命时，把目标改回**她自己** ⇒「亡灵契约师替奥斯提承担」。
    /// </summary>
    [HarmonyPatch(typeof(DieForYouPower), nameof(DieForYouPower.ModifyUnblockedDamageTarget))]
    public static class RedirectWhenOneHpPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Creature target, ref Creature __result)
        {
            try
            {
                if (Redirecting) return;
                if (__result == null) return;
                if (!IsOwnBossOsty(__result)) return;
                if (__result.CurrentHp > 1) return;                 // 还有余量：照原版让奥斯提挡

                var owner = __result.PetOwner?.Creature;
                if (owner == null) return;

                Redirecting = true;
                try
                {
                    Logger.Log("[CharBoss] 不死：奥斯提只剩 1 点生命 ⇒ 这一击改由亡灵契约师本人承受");
                    __result = owner;                                // 由她承担
                }
                finally { Redirecting = false; }

                _ = target;   // 参数只为对齐原版签名，用不到
            }
            catch (Exception e)
            {
                Logger.Log("[CharBoss] 不死：改派伤害失败（按原版）: " + e.Message);
            }
        }
    }

}
