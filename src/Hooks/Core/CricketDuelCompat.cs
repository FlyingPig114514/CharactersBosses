using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗蛐蛐（工坊 `3858163496` / `CricketFight`）适配**（用户 2026-12-26：「你试着进行一下适配」）。
///
/// ## 对方（斗蛐蛐）是怎么跑一场对局的（反编译 `CricketFight.dll` 0.5.25 得到）
/// · 它造一个**假的单机 run**（`Player.CreateForNewRun(Ironclad)` + `RunState.CreateForNewRun`）再
///   `EnterRoomDebug(RoomType.Monster, …, CricketEncounter)` 进**真战斗房**；`CricketEncounter`
///   不生成怪、不发奖励 —— 两只斗士是它自己 `CreateCreature(model, CombatSide.Enemy, null)` 造的，
///   再 `CricketArena.MarkSpawn(creature, DuelSide.Left/Right)` 打上「哪一边」的标签。
///   ⇒ **双方都在 `CombatSide.Enemy`**，敌我只看 `DuelSlot`（跟斗兽场一个套路，所以这里能复用
///   `Core.ArenaCompat` 那套「怪物互殴」分支）。
/// · `MonsterModel.PerformMove`（**非虚**）被它前缀整个接管：`HostileTargetsOf(自己)` 当目标 →
///   把意图里的「塞牌」换算成能力层数 → `NextMove.PerformMove(targets)` 跑原版招式本体 →
///   召唤物收编 → 记账。**我们的 Boss 也是 `MoveState` + `NextMove.Intents`**（`CHARBOSS_PLAY`），
///   所以出招那条路天然接得上，不需要翻译意图。
/// · 回合推进还是原版那套：玩家侧一到就 `PlayerCmd.EndTurn` 秒掉（`CricketOverlay`），
///   于是游戏自己跑敌方回合 ⇒ 左右两个 slot 各出一次招 = 一「轮」。
/// · 它把 7 种状态牌的 `CardPileCmd.AddToCombatAndPreview&lt;T&gt;` 全前缀空转（怪物没有牌堆/手牌），
///   改成给对面挂 `BurnStacksPower` / `DazedStacksPower`（攒 5 层晕一回合）/ `DemisePower` 等层数。
///
/// ## 这边要做的三件事
/// 1. **把我们的档位 Boss 登记进它的选怪列表**（`CricketApi.RegisterMonster(Type, 名称, 预览图, 来源)`）：
///    只登记「钉死了设计」的那些暴露类（`TierBossMonsters.*` / 观者那 6 只 / 塔罗愚），
///    名字用 `BossKeys.DesignNameOf`（多语言），预览图用该角色自己的 `CharacterModel.IconTexture`
///    （拿不到就退一张现画的纯色图，它不接受 null）。
/// 2. **让 `ArenaCompat` 认它**：`NoRealPlayers`（＝「怪物互殴模式」）在斗蛐蛐里也算真 ——
///    不然我们的 Boss 会把那个被藏起来的假 Ironclad 玩家当成目标（`BossLockOn` 锁他）。
/// 3. **对手解析走它的 `HostileTargetsOf`**：`ArenaCompat.ArenaOpponents` / `OpponentOf` /
///    `FocusTargetOf` 在斗蛐蛐里先问它「对面 slot 里谁还活着」，其余一切照旧。
///
/// ⚠ 全部走反射 + 只在装了斗蛐蛐时生效 ⇒ 没装它 / 正常对局一个字节都不变。
/// </summary>
internal static class CricketDuelCompat
{
    private const string ApiTypeName = "CricketFight.Api.CricketApi";
    private const string ArenaTypeName = "CricketFight.Core.CricketArena";
    private const string SourceName = "角色Boss";

    private static bool _probed;
    private static Type? _apiType;
    private static Type? _arenaType;
    private static MethodInfo? _registerMethod;
    private static MethodInfo? _hostileTargetsMethod;
    private static PropertyInfo? _isActiveProp;

    private static bool _registerTried;
    private static int _registerCount;

    /// <summary>装了斗蛐蛐没有（它的 `CricketFight.Api.CricketApi` 在不在已加载程序集里）。</summary>
    internal static bool Installed
    {
        get
        {
            Probe();
            return _apiType != null;
        }
    }

    /// <summary>**此刻正在斗蛐蛐对局里**（它自己的 `CricketApi.IsActive`）。
    /// ★ v0.2.1656：加了 200ms 缓存 —— `DreadMode.IsActive` 会每帧问它（全仓 124 处调用点），
    /// 没必要每帧做一次反射属性读；对局开始/结束各只差一帧，用户看不出。</summary>
    internal static bool Active
    {
        get
        {
            try
            {
                long now = System.Environment.TickCount64;
                if (now < _activeUntil) return _activeNow;
                Probe();
                bool on = false;
                if (_isActiveProp != null)
                {
                    try { on = _isActiveProp.GetValue(null) is bool b && b; } catch { on = false; }
                }
                _activeNow = on;
                _activeUntil = now + 200;
                if (on != _loggedOn)
                {
                    _loggedOn = on;
                    try
                    {
                        Logger.Log(on
                            ? "[CharBoss] 斗蛐蛐：对局开始 ⇒ 本场按「怪物互殴」跑，且角色 Boss 一律用**恐惧模式**的版本" +
                              "（恐惧版剧本 / 恐惧版特殊效果 / 恐惧升级）"
                            : "[CharBoss] 斗蛐蛐：对局结束 ⇒ 回到正常判定");
                    }
                    catch { /* 纯日志 */ }
                }
                return on;
            }
            catch { return false; }
        }
    }

    private static bool _activeNow;
    private static long _activeUntil;
    private static bool _loggedOn;

    /// <summary>同 <see cref="Active"/> 但**不带缓存**（给 `AscensionHelper.IsDread` 那条前缀用：
    /// 怪物血量/招式是在进战斗房那一刻算的，不能踩在 200ms 的缓存窗口上）。</summary>
    internal static bool ActiveNow
    {
        get
        {
            try
            {
                Probe();
                if (_isActiveProp == null) return false;
                return _isActiveProp.GetValue(null) is bool b && b;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// ★ v0.2.1670（用户 2026-12-26：「涂毒猎的进阶增强呢（异蛇头骨）？」）：
    /// **斗蛐蛐对局里「本局进阶」一律按最高（10）算**；不是对局就返回 null（照旧读真 runState）。
    ///
    /// 为什么：斗蛐蛐造的那一局 `RunState.AscensionLevel` 是 0，而它自己把原版怪的
    /// `AscensionHelper.HasAscension` 强制成 true（`AscensionA10Patch`）⇒ **原版怪吃 A10**，
    /// 我们自己的角色 Boss 却吃 A0。v0.2.1662 只改了 `CharBossMonster.AscensionLevel`，
    /// 而「卡组升级 / 进阶遗物」那条链（`ShadowPlayerFactory.SafeAscension`）、
    /// 「剧本按张升级」（`BossScript.AscensionOf`）都还在直接读 `runState.AscensionLevel`
    /// ⇒ 涂毒猎在斗蛐蛐里既没有「连续反弹+ / 中和+」也没有异蛇头骨。
    /// 现在这几处统一先问这里。
    /// </summary>
    internal static int? DuelAscensionOverride()
    {
        try { return ActiveNow ? 10 : (int?)null; }
        catch { return null; }
    }

    /// <summary>
    /// 斗蛐蛐自己的「按 A0 评估」开关（`CricketArena.ForceA0Evaluation`，public static 属性）——
    /// 它自己在 `AscensionA10Patch` 里就照这个口径放行：正在按 A0 评估时不要 override 难度判定。
    /// </summary>
    internal static bool ForceA0Evaluation
    {
        get
        {
            try
            {
                Probe();
                var p = _forceA0Prop;
                if (p == null) return false;
                return p.GetValue(null) is bool b && b;
            }
            catch { return false; }
        }
    }

    private static PropertyInfo? _forceA0Prop;
    private static MethodInfo? _sideOfMethod;
    private static MethodInfo? _knownSideOfMethod;
    private static PropertyInfo? _leftSlotProp;
    private static PropertyInfo? _rightSlotProp;

    /// <summary>
    /// ★★★ v0.2.1660（用户 2026-12-26：「仪式兽 20 的伤害还是打掉瓦皮 40 血，虽然横冲直撞会被判成群攻，
    ///   但是瓦皮不是应该不能被索敌吗？」）：
    /// **这只生物是不是「宠物」（瓦皮 / 我们的影子随从）—— 它们不许被索敌。**
    ///
    /// 为什么 40 血：把瓦皮搬回主人那侧之后，`CricketArena.HostileTargetsOf(仪式兽)`（= 右侧**全部**活人）
    /// 就变成 `[轰击储, 瓦皮]` —— 斗蛐蛐的对手表**不筛宠物**。于是 仪式兽 的「横冲直撞」（我们按用户要求
    /// 保留成群攻）一发打两个人：打轰击储那 20 被「瓦皮的忠诚」转给瓦皮，**直接打瓦皮那一份再 20**
    /// ⇒ 瓦皮一共掉 40。
    /// 原版里瓦皮是「替主人扛伤」的（`WuppysLoyaltyPower.ModifyPreBlockDamageTarget`），**从来不是可选中目标**
    /// （`ShadowPetNotHittablePatch` 就是在 `HittableEnemies` 上把它们摘掉的）⇒ 斗蛐蛐这条链也得摘。
    /// </summary>
    internal static bool IsDuelPet(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            try { if (creature.PetOwner != null) return true; } catch { /* 忽略 */ }
            try { if (CharacterBosses.Core.BossWuppy.IsBossWuppy(creature)) return true; } catch { /* 忽略 */ }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>把一串目标里的「宠物」剔掉；剔空了就原样返回（绝不制造空列表）。</summary>
    internal static List<Creature>? WithoutPets(IReadOnlyList<Creature>? source)
    {
        try
        {
            if (source == null) return null;
            var keep = new List<Creature>();
            bool dropped = false;
            for (int i = 0; i < source.Count; i++)
            {
                var c = source[i];
                if (c == null) continue;
                if (IsDuelPet(c)) { dropped = true; continue; }
                keep.Add(c);
            }
            if (!dropped) return null;          // 没剔到东西 ⇒ 让调用方保持原表
            return keep.Count > 0 ? keep : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★ v0.2.1659：**此刻正在出手的那只怪** —— 斗蛐蛐自己的 `CricketArena.IsPerforming(creature)`
    /// （它在每一招前后 `MarkPerforming`）。斗兽场有 `CurrentActorId`，斗蛐蛐没有 ⇒ `ArenaCompat.CurrentActor`
    /// 在斗蛐蛐里走这条。
    /// </summary>
    internal static Creature? PerformingActor(object? combat)
    {
        try
        {
            Probe();
            if (_isPerformingMethod == null || combat == null) return null;
            var creatures = combat.GetType().GetProperty("Creatures")?.GetValue(combat) as System.Collections.IEnumerable;
            if (creatures == null) return null;
            foreach (var item in creatures)
            {
                if (item is not Creature c) continue;
                if (c.Monster == null) continue;
                try
                {
                    if (_isPerformingMethod.Invoke(null, new object?[] { c }) is bool on && on) return c;
                }
                catch { /* 换下一只 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static MethodInfo? _isPerformingMethod;

    /// <summary>斗蛐蛐的「哪一边」：`0` = `DuelSide.Left`、`1` = `Right`、`-1` = 认不出。</summary>
    internal static int SideOf(Creature? creature)
    {
        try
        {
            if (creature == null) return -1;
            Probe();
            object? v = null;
            try { if (_sideOfMethod != null) v = _sideOfMethod.Invoke(null, new object?[] { creature }); }
            catch { v = null; }
            if (v == null)
            {
                try { if (_knownSideOfMethod != null) v = _knownSideOfMethod.Invoke(null, new object?[] { creature }); }
                catch { v = null; }
            }
            if (v == null) return -1;
            return Convert.ToInt32(v);      // DuelSide.Left = 0 / Right = 1
        }
        catch { return -1; }
    }

    private static MethodInfo? _hasActedMethod;

    /// <summary>
    /// ★★ v0.2.1740：斗蛐蛐自己的「这位斗士**本回合已经出过手**」判定
    /// （反编译 `CricketArena.HasActedThisRound`，私有静态；它自己在 `NotePowerApplied` 里就是按这个口径
    /// 决定「给已经出过手的那位上 debuff ⇒ 多撑一轮」的）。
    /// 拿不到就返回 false ⇒ 调用方退回「照原版」，不会把事情弄得更糟。
    /// </summary>
    internal static bool HasActedThisRound(Creature? creature)
    {
        try
        {
            if (creature == null) return false;
            Probe();
            if (_hasActedMethod == null) return false;
            return _hasActedMethod.Invoke(null, new object?[] { creature }) is bool b && b;
        }
        catch { return false; }
    }

    /// <summary>
    /// ★★ v0.2.1740：斗蛐蛐的「当前第几回合」—— 与 `CricketArena.CurrentRoundNumber()` 同一个口径
    /// （原版第一个 `Player` 的 `PlayerCombatState.TurnNumber`）。取不到返回 0。
    /// 只给我们自己「一轮只做一次」的记账用（`HasActedThisRound` 由它自己判）。
    /// </summary>
    internal static int DuelRoundNumber()
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            var players = combat?.Players;
            if (players == null) return 0;
            foreach (var p in players)
            {
                var pcs = p?.PlayerCombatState;
                if (pcs != null) return pcs.TurnNumber;
            }
            return 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// ★★★ v0.2.1658（用户 2026-12-26：「仪式兽 vs 轰击储时，储君的轰击怎么会打自己的瓦皮啊？」）：
    /// **把被对面「收编」走的我方宠物/随从搬回主人那一边**（慢车道每帧调，幂等、只碰斗蛐蛐对局）。
    ///
    /// 根因（godot.log 实证）：
    /// <code>
    /// [CricketFight] monster CEREMONIAL_BEAST performing move STAMP_MOVE
    /// [CricketFight] adopted summoned minion WUPPY for CEREMONIAL_BEAST side=Left
    /// </code>
    /// 斗蛐蛐在**每一招前后**收编「这段时间里新出现的召唤物」，归到**正在出手那位**的 `DuelSlot`
    /// （`CricketArena.BeginSummonCapture` / `AdoptSummonedMinionsAsync`）。而我们的瓦皮是在
    /// **仪式兽那一招还在结算的时候**才被召出来的（影子玩家收不到原版遗物钩子，`BossWuppy` 是
    /// 自己补的，时机晚了一拍）⇒ 被收编成 **Left = 仪式兽那一边**。
    /// 于是 `CricketArena.HostileTargetsOf(轰击储)`（= 对面 slot 的活人）把瓦皮也算成对手
    /// ⇒ 她自己的「轰击」一发打两个：仪式兽 18 + **自家瓦皮 18**，瓦皮 22/60 直接被自己人打死。
    ///
    /// 修法：每帧扫一遍场上我们 Boss 的宠物（`PetOwner` 指向我们 Boss 的生物），
    /// 谁的 slot 不是主人那一边就把它从对面 `Members` 里摘掉、塞回主人这一边
    /// （`CricketArena.Left/Right` 是 public static 的 `DuelSlot`，`Members` 是 public `List&lt;Creature&gt;`）。
    /// </summary>
    internal static void EnsurePetsOnOwnerSide()
    {
        try
        {
            if (!ActiveNow) return;                     // 只在对局里
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;
            Probe();
            var left = SlotOf(0);
            var right = SlotOf(1);
            if (left == null || right == null) return;
            var leftMembers = MembersOf(left);
            var rightMembers = MembersOf(right);
            if (leftMembers == null || rightMembers == null) return;

            foreach (var c in combat.Creatures)
            {
                if (c == null) continue;
                if (c.Monster is not CharBossMonster) continue;
                int side = SideOf(c);
                if (side < 0) continue;                 // 认不出自己哪一边就别动
                var mine = side == 0 ? leftMembers : rightMembers;
                var theirs = side == 0 ? rightMembers : leftMembers;

                foreach (var pet in combat.Creatures)
                {
                    if (pet == null || ReferenceEquals(pet, c)) continue;
                    bool owned = false;
                    // ⚠ `Creature.PetOwner` 是 **Player**（不是 Creature）⇒ 比的是 `PetOwner.Creature`
                    try
                    {
                        var ownerCreature = pet.PetOwner?.Creature;
                        owned = ownerCreature != null && ReferenceEquals(ownerCreature, c);
                    }
                    catch { owned = false; }
                    // 我们的随从（`BossMinionMonster`：佩尔的士兵 / 仆从储那几个）也要归边
                    if (!owned)
                    {
                        try
                        {
                            if (pet.Monster is BossMinionMonster minion
                                && minion.Summoner != null
                                && ReferenceEquals(minion.Summoner, c.Monster)) owned = true;
                        }
                        catch { /* 忽略 */ }
                    }
                    if (!owned) continue;

                    int petSide = SideOf(pet);
                    if (petSide == side && ContainsRef(mine, pet)) continue;   // 已经对了

                    // 从对面摘掉（`FindSlotOf` 同时看 `Members` 与 `Creature`，成员表是主战场）
                    try { theirs.RemoveAll(x => ReferenceEquals(x, pet)); } catch { /* 忽略 */ }
                    if (!ContainsRef(mine, pet)) mine.Add(pet);

                    if (_petSideLogs++ < 12)
                    {
                        string who = "?";
                        try { who = c.Name ?? "?"; } catch { /* 忽略 */ }
                        Logger.Log($"[CharBoss] 斗蛐蛐：把 {SafeName(pet)} 从对面那一侧搬回主人（{who}）这边" +
                                   $"（它是在对面出手的窗口里被召唤出来的 ⇒ 被 `AdoptSummonedMinionsAsync` 收编错边，" +
                                   $"导致她自己的攻击打到自家宠物）");
                    }

                    RevealNearOwner(pet, c);
                }
            }
        }
        catch { /* 纯兜底 */ }
    }

    private static int _petSideLogs;

    private static readonly HashSet<Creature> Revealed = new();

    /// <summary>
    /// ★★ v0.2.1677（用户 2026-12-26：「还是不召唤仆从」——**召唤成功了，但被藏起来了**）：
    ///
    /// 斗蛐蛐的 `Patches/CreatureSpawnPatch` 在后缀里做了一件事：
    /// <code>
    /// if (CricketArena.ShouldHideSummonedCreature(creature)) creature.SetNodeVisible(false);
    /// // ShouldHideSummonedCreature = _summonCaptureActor != null &amp;&amp; 活着 &amp;&amp; 不是出手那只 &amp;&amp; FindSlotOf(creature) == null
    /// </code>
    /// 也就是说：**在「某只怪正在出手」的窗口里新出现、又还没进任何 slot 的生物会被整只隐藏**。
    /// 我们的仆从正是被 `CreatureCmd.Add` 在**对面（无厌沙虫）出手的窗口**里召出来的
    /// ⇒ 节点当场被隐藏；之后它虽然被我们搬回主人这一侧，**节点还是隐藏的** ⇒ 玩家看到的
    /// 就是「仆从根本没招出来」（日志里却明明白白写着 `召出 MINION_STRIKE_MONSTER`，
    /// 而且它下一轮就真的出手打人了）。
    ///
    /// 所以搬回来之后立刻：**显示节点 + 摆到主人旁边**（每只只做一次）。
    /// 位置偏移按 CombatId 奇偶左右交替 —— 确定性，两端/多帧一致。
    /// </summary>
    private static void RevealNearOwner(Creature pet, Creature master)
    {
        try
        {
            if (pet == null || master == null) return;
            if (!Revealed.Add(pet)) return;                 // 每只只做一次

            try { pet.SetNodeVisible(true); } catch { /* 忽略 */ }

            var petNode = pet.GetCreatureNode();
            var masterNode = master.GetCreatureNode();
            if (petNode == null || masterNode == null) return;

            long id = pet.CombatId ?? 0u;
            float dx = (id % 2 == 0) ? 200f : -200f;
            petNode.Position = new Godot.Vector2(masterNode.Position.X + dx, masterNode.Position.Y + 24f);

            Logger.Log($"[CharBoss] 斗蛐蛐：{SafeName(pet)} 之前在「对面出手窗口」里被斗蛐蛐藏了节点" +
                       "（ShouldHideSummonedCreature）⇒ 搬回主人这边后重新显示、并摆到主人旁边");
        }
        catch { /* 纯表现，失败不影响战斗 */ }
    }

    private static bool ContainsRef(List<Creature> list, Creature c)
    {
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], c)) return true;
        return false;
    }

    private static object? SlotOf(int side)
    {
        try
        {
            var p = side == 0 ? _leftSlotProp : _rightSlotProp;
            return p?.GetValue(null);
        }
        catch { return null; }
    }

    private static List<Creature>? MembersOf(object? slot)
    {
        try
        {
            if (slot == null) return null;
            var t = slot.GetType();
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object? v = null;
            var p = t.GetProperty("Members", F);
            if (p != null) v = p.GetValue(slot);
            else
            {
                var f = t.GetField("Members", F) ?? t.GetField("<Members>k__BackingField", F);
                if (f != null) v = f.GetValue(slot);
            }
            return v as List<Creature>;
        }
        catch { return null; }
    }

    private static string SafeName(Creature c)
    {
        try { return c.Name ?? "?"; } catch { return "?"; }
    }

    /// <summary>
    /// ★★ v0.2.1656（用户 2026-12-26：「能不能把怪物都调成恐惧模式的？—— 这里是说斗蛐蛐模式」）：
    /// **斗蛐蛐的对局里一律当「恐惧模式」跑**（`Core.DreadMode.IsActive` 会先看这一条）。
    /// 斗蛐蛐它自己造的那个假 run 是**标准模式**（`GameMode` 不是 Dread），所以角色 Boss 默认走的是
    /// 普通版剧本；这里把它掰成恐惧版 —— 恐惧版剧本 / 恐惧版特殊效果（`SpecialPowerDread`）/
    /// 恐惧升级（`DreadUpgrades`）就都按同一套判定自动生效，不用一处一处改。
    /// ⚠ 只在**对局进行中**为真：正常对局、地图上、图鉴里一律不受影响。
    /// </summary>
    internal static bool InDuel => Active;

    private static void Probe()
    {
        if (_probed) return;
        _probed = true;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? api = null;
                try { api = asm.GetType(ApiTypeName, throwOnError: false); } catch { api = null; }
                if (api == null) continue;

                _apiType = api;
                _arenaType = asm.GetType(ArenaTypeName, throwOnError: false);

                const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
                try { _isActiveProp = api.GetProperty("IsActive", pub); } catch { _isActiveProp = null; }
                // ⚠ 三个重载：泛型 RegisterMonster<T> / (Type, 名称, 预览, 来源) / (Type, 名称, 预览) ⇒ 钉死签名
                try
                {
                    _registerMethod = api.GetMethod("RegisterMonster", pub, null,
                        new[] { typeof(Type), typeof(string), typeof(Texture2D), typeof(string) }, null);
                }
                catch { _registerMethod = null; }
                try
                {
                    _hostileTargetsMethod = _arenaType?.GetMethod("HostileTargetsOf", pub, null,
                        new[] { typeof(Creature) }, null);
                }
                catch { _hostileTargetsMethod = null; }
                try { _forceA0Prop = _arenaType?.GetProperty("ForceA0Evaluation", pub); }
                catch { _forceA0Prop = null; }
                try
                {
                    _sideOfMethod = _arenaType?.GetMethod("SideOf", pub, null,
                        new[] { typeof(Creature) }, null);
                    _knownSideOfMethod = _arenaType?.GetMethod("KnownSideOf", pub, null,
                        new[] { typeof(Creature) }, null);
                    _leftSlotProp = _arenaType?.GetProperty("Left", pub);
                    _rightSlotProp = _arenaType?.GetProperty("Right", pub);
                    _isPerformingMethod = _arenaType?.GetMethod("IsPerforming", pub, null,
                        new[] { typeof(Creature) }, null);
                }
                catch { /* 忽略 */ }

                // v0.2.1740：`HasActedThisRound` 是 **private static** ⇒ 得单独带 NonPublic 找
                try
                {
                    _hasActedMethod = _arenaType?.GetMethod("HasActedThisRound",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                        new[] { typeof(Creature) }, null);
                }
                catch { _hasActedMethod = null; }

                try
                {
                    Logger.Log($"[CharBoss] 斗蛐蛐（CricketFight）：已定位 {asm.GetName().Name}" +
                               $"（登记入口={(_registerMethod != null ? "有" : "无")}，" +
                               $"对面解析={(_hostileTargetsMethod != null ? "有" : "无")}，" +
                               $"模式开关={(_isActiveProp != null ? "有" : "无")}）");
                }
                catch { /* 纯日志 */ }
                break;
            }
        }
        catch { _apiType = null; }
    }

    /// <summary>
    /// 这一场**对面**（对面 slot 里还活着的那些）：直接问斗蛐蛐自己的 `CricketArena.HostileTargetsOf`。
    /// 拿不到（它改签名 / 没在对局里）就返回空表 —— 调用方会退回原来那套。
    /// </summary>
    internal static List<Creature> OpponentsOf(Creature? self)
    {
        var list = new List<Creature>();
        try
        {
            if (self == null) return list;
            Probe();
            if (_hostileTargetsMethod == null) return list;
            object? result;
            try { result = _hostileTargetsMethod.Invoke(null, new object?[] { self }); }
            catch { return list; }
            if (result is not IEnumerable seq) return list;
            foreach (var item in seq)
            {
                if (item is Creature c) list.Add(c);
            }
            // ★ v0.2.1660：**宠物不算对手**（斗蛐蛐自己的对手表不筛宠物 ⇒ 瓦皮会被当成可索敌目标，
            //   见 `IsDuelPet` 的注释：仪式兽的群攻一发打掉瓦皮 40 血就是这么来的）。
            var cleaned = WithoutPets(list);
            if (cleaned != null) return cleaned;
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>
    /// 她在斗蛐蛐里的**那只**对手。
    /// ★★ v0.2.1757（用户 2026-12-30：「斗蛐蛐时，若敌方有放血战，优先攻击他」）：
    /// 以前是「取对面 slot 里排第一的那只」，可对面可以是一队（它自己有 `SpawnSquadAsync` / 同队召唤物）
    /// ⇒ 敌方有放血战时也可能一直在打旁边那只。现在按 `ArenaCompat.PickPriorityTarget`
    /// （集火优先级，放血战最优先）挑，挑不出才退回第一只。
    /// </summary>
    internal static Creature? OpponentOf(Creature? self)
    {
        try
        {
            var list = OpponentsOf(self);
            if (list.Count == 0) return null;
            return ArenaCompat.PickPriorityTarget(list) ?? list[0];
        }
        catch { return null; }
    }

    /// <summary>
    /// 慢车道里反复调（幂等、装好就早退）：装了斗蛐蛐就把我们的档位 Boss 登记进它的选怪列表。
    /// </summary>
    internal static void TryInstall()
    {
        try
        {
            Probe();
            if (_apiType == null || _registerMethod == null) return;    // 没装斗蛐蛐
            if (_registerTried) return;
            _registerTried = true;
            RegisterAll();
        }
        catch { /* 纯兼容，失败绝不影响本体 */ }
    }

    /// <summary>登记我们**钉死了设计**的每一个 Boss 类（一个类 = 一套设计）。</summary>
    private static void RegisterAll()
    {
        var asm = typeof(CharBossMonster).Assembly;
        int ok = 0, skipped = 0;
        var failed = new List<string>();
        var why = new List<string>();
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types ?? Array.Empty<Type>(); }
        catch { return; }

        foreach (var type in types)
        {
            try
            {
                if (type == null || type.IsAbstract || !type.IsPublic) continue;
                if (!typeof(CharBossMonster).IsAssignableFrom(type)) continue;
                if (type.GetConstructor(Type.EmptyTypes) == null) continue;

                // 只登记「钉死了一套设计」的暴露类（`TierBossMonsters.*` / 观者 6 只 / 塔罗愚）：
                // 基类（IroncladBoss 之类）要靠遭遇决定幕与变体，斗蛐蛐里没有遭遇 ⇒ 不登记。
                CharBossMonster probe;
                try { probe = (CharBossMonster)System.Runtime.CompilerServices.RuntimeHelpers
                          .GetUninitializedObject(type); }
                catch (Exception e)
                {
                    skipped++;
                    if (why.Count < 6) why.Add($"{type.Name}: 造不出来（{e.GetType().Name}: {e.Message}）");
                    continue;
                }
                string? key = null;
                try { key = probe.PinnedVariantKey; } catch { key = null; }
                if (string.IsNullOrEmpty(key)) { skipped++; continue; }

                string name = DisplayNameOf(key!);
                // ★ v0.2.1680：蕾忍 / 观者那几家的 `CharacterType` 编译期只是**占位符**（要等对方的模组加载后
                //   才解析）⇒ 先解析一次再取预览图，否则选怪列表里她们的头像是占位的那个角色。
                try { Monsters.CharBossMonster.ResolveCharacterTypeForVisuals(probe.Def); } catch { /* 忽略 */ }
                var preview = PreviewFor(probe);
                if (preview == null)
                {
                    skipped++;
                    if (why.Count < 6) why.Add($"{type.Name}: 拿不到预览图");
                    continue;
                }

                object? r = _registerMethod!.Invoke(null, new object?[] { type, name, preview, SourceName });
                if (r is bool okFlag && okFlag) { ok++; continue; }
                failed.Add(type.Name);
            }
            catch (Exception e)
            {
                try { failed.Add($"{type?.Name}（{e.GetType().Name}）"); } catch { /* 忽略 */ }
            }
        }

        _registerCount = ok;
        try
        {
            Logger.Log($"[CharBoss] 斗蛐蛐：已把 {ok} 只角色 Boss 登记进选怪列表" +
                       $"（跳过 {skipped} 个：基类 / 不是设计类 / 造不出来 / 没图；失败 {failed.Count}" +
                       (failed.Count > 0 ? "：" + string.Join("、", failed) : "") + "）");
            if (why.Count > 0)
                Logger.Log("[CharBoss] 斗蛐蛐：跳过原因样本 —— " + string.Join(" | ", why));
        }
        catch { /* 纯日志 */ }
    }

    /// <summary>选怪列表里显示的名字：设计短名（多语言）+ 角色名，例：「状态机 · 故障机器人」。</summary>
    private static string DisplayNameOf(string key)
    {
        try
        {
            string design = BossKeys.DesignNameOf(key);
            if (BossKeys.TryGet(key, out var info))
            {
                string who = "";
                try { who = BossKeys.CharacterName(info.Character); } catch { who = ""; }
                if (!string.IsNullOrWhiteSpace(who)) return $"{design} · {who}";
            }
            return string.IsNullOrWhiteSpace(design) ? key : design;
        }
        catch { return key; }
    }

    /// <summary>
    /// 预览图：这只 Boss 扮演的那个角色的 `CharacterModel.IconTexture`
    /// （斗蛐蛐**不接受 null**；拿不到就现画一张纯色图，至少能选中）。
    /// </summary>
    private static Texture2D? PreviewFor(CharBossMonster probe)
    {
        try
        {
            var def = probe.Def;
            if (def?.CharacterType != null)
            {
                var character = ModelDb.GetById<CharacterModel>(ModelDb.GetId(def.CharacterType));
                if (character != null)
                {
                    try { if (character.IconTexture != null) return character.IconTexture; }
                    catch { /* 换下一个 */ }
                    try { if (character.CharacterSelectIcon != null) return character.CharacterSelectIcon; }
                    catch { /* 换兜底 */ }
                }
            }
        }
        catch { /* 落兜底 */ }

        try
        {
            var image = Image.Create(96, 96, false, Image.Format.Rgba8);
            image.Fill(new Color(0.22f, 0.19f, 0.32f, 1f));
            return ImageTexture.CreateFromImage(image);
        }
        catch { return null; }
    }

    /// <summary>诊断用：这一场斗蛐蛐里「她」的对手是谁。</summary>
    internal static void LogOpponent(CharBossMonster? boss)
    {
        try
        {
            if (!Active) return;
            if (_registerCount >= 0 && _registeredOpponentLogs++ >= 6) return;
            string me = "?";
            try { me = boss?.Creature?.Name ?? "?"; } catch { /* 忽略 */ }
            var opp = OpponentOf(boss?.Creature);
            Logger.Log($"[CharBoss] 斗蛐蛐：{me} 的对手={(opp != null ? SafeName(opp) : "（还没找到）")}");
        }
        catch { /* 纯诊断 */ }
    }

    private static int _registeredOpponentLogs;
}
