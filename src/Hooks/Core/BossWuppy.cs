using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Combat;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **Boss 侧的「瓦皮」补全**（用户 2026-12-17）。
///
/// 原版 `Wuppy` 遗物是这么工作的（反编译 0.115）：
/// <code>
/// BeforeCombatStart → MaxHp 若是 0 就设 60；CurrentHp 没设过就 = MaxHp；然后 SummonPet()
/// SummonPet → CreateCreature(瓦皮, owner.Side) → Apply《瓦皮的忠诚》→ SetMaxHp/MaxHp → SetCurrentHp → PlayerCmd.AddPet
/// ShowCounter = true，DisplayAmount = CurrentHp   ← 遗物上那个「60/60」计数就是它
/// </code>
/// 而**我们的影子玩家收不到原版遗物钩子**（同藕盒那条），于是只挂上遗物 → 召出来的宠物 **0/0 血**、
/// 也没人给它摆位置（用户截图：瓦皮趴在储君脚底）。
///
/// 这里按原版那几步**原样重放一遍**（全走反射，0.111/0.113 没有 `Wuppy` 类型也不会编译不过）：
/// <list type="number">
///   <item>`MaxHp = 60`、`CurrentHp = 60`（`_currentHpSet = true`）⇒ 遗物计数变成 **60/60** 并随瓦皮掉血变化；</item>
///   <item>没有宠物就调 `SummonPet()`（原版逻辑，含《瓦皮的忠诚》+ 血量）；</item>
///   <item>给宠物补 **爪牙**（`MinionPower`，用户要求）与 **无瑕**（`PetDebuffImmunityPower`）；</item>
///   <item>站位：照「奥斯提相对亡灵契约师」的偏移量摆（同一个 Boss 同时有奥斯提 + 瓦皮时，瓦皮再往左上挪）。</item>
/// </list>
/// ⚠ **不碰玩家的瓦皮**：只处理 `relic.Owner.Creature.Monster is CharBossMonster` 那一件。
/// </summary>
internal static class BossWuppy
{
    private const int WuppyHp = 60;
    /// <summary>同时有奥斯提时的额外偏移（用户 2026-12-17：「把瓦皮往左上方挪」）。</summary>
    private static readonly Vector2 BothOffset = new(-90f, -40f);
    /// <summary>「再往左挪一点」（用户 2026-12-17，看到奥斯提同款公式摆出来的位置之后）。</summary>
    private static readonly Vector2 LeftNudge = new(-40f, 0f);

    private static readonly HashSet<CharBossMonster> Prepared = new();
    private static readonly HashSet<CharBossMonster> Summoned = new();
    private static readonly HashSet<CharBossMonster> MinionGiven = new();
    private static readonly HashSet<CharBossMonster> _diag = new();
    private static int _posLogs;
    private static int _logs;
    private static int _adoptLogs;

    /// <summary>每帧（`BossFrameTick` 里逐个 Boss 调）。不是带瓦皮遗物的 Boss 会立刻返回。</summary>
    internal static void Tick(CharBossMonster? boss)
    {
        try
        {
            if (boss == null || boss.Shadow == null || boss.Creature == null) return;
            var relic = FindWuppyRelic(boss);
            if (relic == null) return;
            // ★ 只认 Boss 自己的那件（玩家的瓦皮是挂在玩家身上的，`Monster` 不是 CharBossMonster）
            if (relic.GetType().GetProperty("Owner")?.GetValue(relic) is not object ownerObj) return;
            var relicType = relic.GetType();
            if (relicType.Name != "Wuppy") return;

            if (Prepared.Add(boss))
            {
                SetHp(relic, WuppyHp);
                Log($"瓦皮遗物：血量写成 {WuppyHp}/{WuppyHp}（遗物计数跟着走）——{boss.Def?.Key}");
            }

            var pet = CombatWuppy(relic);

            // ★★ v0.2.1718（用户 2026-12-27 截图：「轰击储的瓦皮怎么跑到我这边了，而且后来储君旁边又生成了一只瓦皮」）：
            //   **原版先召了一只、我们又召了一只**（两只都在场上：原版那只没人管 ⇒ 永远趴在储君脚边；
            //   遗物追踪的那只是我们召的 ⇒ 被我们摆位摆走）。日志实证 12:09:01 两行
            //   `瓦皮：宠物本身血量 0 → 60` + 两个不同的 NCreature 节点 id。
            //   原因：我们 `SummonPet` 是异步的 ⇒ 原版 `Wuppy.BeforeCombatStart` 那一趟查
            //   `ExistingPet` 时 `_combatWuppy` 还没写进去 ⇒ 守卫放行 ⇒ 又造一只。
            //   现在：**场上已经有一只属于这只 Boss 的瓦皮就收编它**，绝不再召第二只。
            if (pet == null || !pet.IsAlive)
            {
                var existing = FindBossWuppyInCombat(boss);
                if (existing != null)
                {
                    pet = existing;
                    if (_adoptLogs++ < 4)
                    {
                        Log($"瓦皮：场上已有一只属于她的瓦皮（{pet.CurrentHp}/{pet.MaxHp}）⇒ 直接收编，不再另召一只 ——{boss.Def?.Key}");
                    }
                }
            }
            if (pet == null && Summoned.Add(boss))
            {
                Invoke(relic, "SummonPet");
                pet = CombatWuppy(relic) ?? FindBossWuppyInCombat(boss);
                if (pet != null) Log($"瓦皮：已按原版 SummonPet 召出（{pet.MaxHp} 血）——{boss.Def?.Key}");
            }
            if (pet == null) return;

            // ★★ v0.2.1373（用户 2026-12-17：「用攻击牌打储君他们俩都不掉血」）：
            //   瓦皮被《瓦皮的忠诚》把伤害吸过去了 —— 可它自己的 **MaxHp 是 0**（那只宠物是引擎按
            //   影子玩家的空变量召出来的），所以伤害落到它身上等于打空气 ⇒ Boss 变打不死。
            //   这里把**已经存在的那只**也强制改成 60/60。
            try
            {
                if (pet.MaxHp != WuppyHp)
                {
                    pet.SetMaxHpInternal(WuppyHp);
                    pet.SetCurrentHpInternal(WuppyHp);
                    Log($"瓦皮：宠物本身血量 0 → {WuppyHp}（它之前 MaxHp={pet.MaxHp}，吸伤吸了个空）");
                }
            }
            catch (Exception hpEx) { Log("写瓦皮宠物血量失败: " + hpEx.Message); }

            // 爪牙 + 无瑕（各只补一次）
            if (MinionGiven.Add(boss))
            {
                ApplyPower(pet, "MinionPower");
                ApplyPower(pet, "PetDebuffImmunityPower");
            }

            var node = BossOsty.NodeFor(pet);
            Position(boss, pet, node);

            // ★ v0.2.1718 兜底：万一场上还是多出一只属于她的瓦皮（别的路径造出来的），
            //   也按同一个偏移摆好 —— 绝不能留一只趴在储君脚边（用户 2026-12-27 截图）。
            try
            {
                var combat = boss.CombatState;
                if (combat != null)
                {
                    foreach (var c in combat.Creatures)
                    {
                        if (c == null || !c.IsAlive) continue;
                        if (ReferenceEquals(c, pet)) continue;
                        if (!IsBossWuppy(c) || !PetBelongsTo(c, boss)) continue;
                        Position(boss, c, BossOsty.NodeFor(c));
                    }
                }
            }
            catch { /* 纯显示 */ }
            // 节点是**下一帧之后**才建好的（v0.2.1374 日志只在第一帧打过一次 null）⇒ 先把节点找到再打诊断
            if (node != null && _diag.Add(boss))
            {
                try
                {
                    var kids = new List<string>();
                    foreach (var ch in node.GetChildren())
                    {
                        string extra = ch is CanvasItem ci ? $" visible={ci.Visible} a={ci.Modulate.A:0.00}" : string.Empty;
                        kids.Add(ch.GetType().Name + ":" + ch.Name + extra);
                    }
                    Log("瓦皮节点诊断: " + node.GetType().Name + " 子节点=[" + string.Join(",", kids) + "]");
                }
                catch (Exception de) { Log("瓦皮节点诊断失败: " + de.Message); }
            }
        }
        catch (Exception e)
        {
            if (_logs++ < 8) Log("处理瓦皮失败: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>
    /// 这只随从是不是 **Boss 的瓦皮**。
    ///
    /// 为什么需要：`BossShadowPets` 把「影子玩家的随从」一律登记成
    /// **只当形象的随从**（`Known`）⇒ 被 `ShadowPetNeverHittablePatch` 判成「不可命中」，
    /// 于是《瓦皮的忠诚》吸过去的伤害被归零（v0.2.1373 日志：`WUPPY −0（HP 60/60）`、
    /// `有路径绕过了「不可命中」`）⇒ Boss 反而打不死。
    /// 瓦皮是**真随从**（该承伤、该有血条），必须和奥斯提一样被排除在那套规则之外。
    /// 玩家自己的瓦皮不在影子玩家的 `Pets` 里，所以只按类型/名字认就够。
    /// </summary>
    internal static bool IsBossWuppy(Creature? creature)
    {
        if (creature == null) return false;
        try
        {
            string entry = string.Empty;
            try { entry = creature.Monster?.Id.Entry ?? string.Empty; } catch { /* 忽略 */ }
            if (entry.IndexOf("WUPPY", StringComparison.OrdinalIgnoreCase) >= 0) return true;

            string name = string.Empty;
            try { name = creature.Name ?? string.Empty; } catch { /* 忽略 */ }
            if (name.IndexOf("瓦皮", StringComparison.Ordinal) >= 0) return true;

            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == "WuppysLoyaltyPower") return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static RelicModel? FindWuppyRelic(CharBossMonster boss)
    {
        try
        {
            var relics = boss.Shadow?.Relics;
            if (relics == null) return null;
            foreach (var r in relics)
            {
                if (r == null) continue;
                if (r.GetType().Name != "Wuppy") continue;
                // Boss 那一件：`Owner?.Creature?.Monster` 必须是 CharBossMonster
                try
                {
                    var owner = r.GetType().GetProperty("Owner", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(r);
                    var ownerCreature = owner?.GetType().GetProperty("Creature")?.GetValue(owner) as Creature;
                    if (ownerCreature?.Monster is CharBossMonster) return r;
                }
                catch { /* 继续找 */ }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static void SetHp(RelicModel relic, int hp)
    {
        try
        {
            var t = relic.GetType();
            SetMember(t, relic, "MaxHp", hp);
            SetMember(t, relic, "CurrentHp", hp);
            SetMember(t, relic, "_currentHpSet", true);
            SetMember(t, relic, "_maxHp", hp);
            SetMember(t, relic, "_currentHp", hp);
        }
        catch (Exception e) { Log("写瓦皮血量失败: " + e.Message); }
    }

    /// <summary>★ v0.2.1476：给「跳过原版重复召唤」的补丁用 —— 这只瓦皮此刻是否已经在战斗里。</summary>
    internal static Creature? ExistingPet(RelicModel relic) => CombatWuppy(relic);

    private static Creature? CombatWuppy(RelicModel relic)
    {
        try
        {
            var v = relic.GetType().GetProperty("CombatWuppy", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(relic);
            if (v is Creature c) return c;
            var f = relic.GetType().GetField("_combatWuppy", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(relic);
            return f as Creature;
        }
        catch { return null; }
    }

    private static void Invoke(RelicModel relic, string method)
    {
        try
        {
            var m = relic.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (m == null) { Log($"瓦皮遗物里找不到 {method}"); return; }
            var r = m.Invoke(relic, null);
            if (r is Task t)
            {
                _ = t.ContinueWith(x => Log("瓦皮 " + method + " 异常: " + x.Exception?.GetBaseException()?.Message),
                                   TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        catch (Exception e) { Log($"调用 {method} 失败: {e.Message}"); }
    }

    private static void ApplyPower(Creature pet, string powerTypeName)
    {
        try
        {
            if (FindPower(pet, powerTypeName) != null) return;
            Type? pt = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType("MegaCrit.Sts2.Core.Models.Powers." + powerTypeName, throwOnError: false);
                if (t != null) { pt = t; break; }
            }
            if (pt == null) { Log($"找不到 power 类型 {powerTypeName}"); return; }

            // 反射调泛型 `PowerCmd.Apply<T>(ctx, target, amount, applier, card, quiet)`
            const BindingFlags any = BindingFlags.Public | BindingFlags.Static;
            MethodInfo? apply = null;
            foreach (var m in typeof(MegaCrit.Sts2.Core.Commands.PowerCmd).GetMethods(any))
            {
                if (m.Name != "Apply" || !m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                if (ps.Length < 5) continue;
                if (!typeof(Creature).IsAssignableFrom(ps[1].ParameterType)) continue;
                apply = m;
                break;
            }
            if (apply == null) { Log("找不到 PowerCmd.Apply<T> 重载"); return; }
            var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();
            var args = new List<object?> { ctx, pet, 1m, null, null };
            var pars = apply.GetParameters();
            for (int i = args.Count; i < pars.Length; i++)
            {
                args.Add(pars[i].ParameterType.IsValueType ? Activator.CreateInstance(pars[i].ParameterType) : null);
            }
            var task = apply.MakeGenericMethod(pt).Invoke(null, args.ToArray());
            if (task is Task pwTask)
            {
                _ = pwTask.ContinueWith(x => Log($"{powerTypeName} 施加异常: " + x.Exception?.GetBaseException()?.Message),
                                   TaskContinuationOptions.OnlyOnFaulted);
            }
            Log($"瓦皮：加上 {powerTypeName}");
        }
        catch (Exception e) { Log($"加 {powerTypeName} 失败: {e.GetType().Name}: {e.Message}"); }
    }

    private static PowerModel? FindPower(Creature pet, string powerTypeName)
    {
        try
        {
            foreach (var p in pet.Powers)
            {
                if (p != null && p.GetType().Name == powerTypeName) return p;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>站位：照「奥斯提 → 亡灵契约师」的相对偏移来摆瓦皮；同一 Boss 两只都有时再往左上挪。</summary>
    private static void Position(CharBossMonster boss, Creature pet, NCreature? petNode)
    {
        try
        {
            var room = NCombatRoom.Instance;
            if (room == null || petNode == null) return;

            // ★ v0.2.1375：`room.GetCreatureNode(瓦皮)` 一直返回 **null**
            //   （v0.2.1374 日志：`瓦皮节点诊断: null 子节点=[]`）—— 原版只给「自己的随从」挂节点，
            //   敌方侧这只得全树搜。`BossOsty.NodeFor` 就是干这个的（先原版，再全树，校验 Entity）。
            NCreature? bossNode = null;
            try { bossNode = room.GetCreatureNode(boss.Creature); } catch { /* 忽略 */ }
            if (bossNode == null) bossNode = BossOsty.NodeFor(boss.Creature);
            if (bossNode == null) return;

            // 血条/状态栏：非本地玩家的随从会被原版整块关掉（和奥斯提同一个原因）⇒ 每帧点亮（幂等）。
            BossOsty.ForceVisible(petNode);

            if (!TryPos(bossNode, out var bossPos) || !TryPos(petNode, out var petPos)) return;

            var osty = FindOstyPet(boss);
            Vector2 offset = OstyStyleOffset(bossNode, pet);
            string how = "奥斯提同款公式";
            if (osty != null)
            {
                var ostyNode = BossOsty.NodeFor(osty);
                if (ostyNode != null && TryPos(ostyNode, out var ostyPos))
                {
                    // 两只都有 ⇒ 照奥斯提的**实际**偏移，再往左上挪
                    offset = ostyPos - bossPos + BothOffset;
                    how = "照奥斯提实际偏移+两者偏移";
                }
            }

            var want = bossPos + offset;
            if (!petPos.IsEqualApprox(want))
            {
                TrySetPos(petNode, want);
                if (_posLogs++ < 6)
                {
                    Log($"瓦皮摆位：boss={bossPos} 瓦皮={petPos} → {want}（偏移 {offset}，{how}）");
                }
            }
        }
        catch { /* 纯显示 */ }
    }

    /// <summary>
    /// 「奥斯提相对亡灵契约师」那套偏移的 X 镜像版（和 <c>BossOsty.MirrorOstyOffset</c> 同一公式）：
    /// <c>-(主人Hitbox半宽 + Osty.MinOffset.Lerp(MaxOffset, hp/150).X)</c>，Y 同取 <c>lerped.Y</c>（−75）。
    /// 瓦皮 60 血 ⇒ t=0.4 ⇒ X=190 ⇒ 站到 Boss 左边约 (半宽+190)，比原版「随从默认位」更靠左。
    /// </summary>
    private static Vector2 OstyStyleOffset(Node bossNode, Creature pet)
    {
        try
        {
            float halfWidth = 0f;
            if (bossNode is NCreature bn && bn.Hitbox != null) halfWidth = bn.Hitbox.Size.X * 0.5f;

            float t = Mathf.Clamp((float)pet.MaxHp / 150f, 0f, 1f);
            var lerped = MegaCrit.Sts2.Core.Models.Monsters.Osty.MinOffset
                .Lerp(MegaCrit.Sts2.Core.Models.Monsters.Osty.MaxOffset, t);

            var off = new Vector2(-(halfWidth + lerped.X), lerped.Y);
            if (float.IsNaN(off.X) || float.IsInfinity(off.X)) off = new Vector2(-240f, -75f);
            return off + LeftNudge;
        }
        catch
        {
            return new Vector2(-240f, -75f) + LeftNudge;
        }
    }

    private static Creature? FindOstyPet(CharBossMonster boss)
    {
        try
        {
            var combat = boss.CombatState;
            if (combat != null)
            {
                foreach (var c in combat.Creatures)
                {
                    if (c == null || !c.IsAlive) continue;
                    if (ReferenceEquals(c, boss.Creature)) continue;
                    if (!BossOsty.IsAnyOsty(c)) continue;
                    // ★★ v0.2.1718（用户 2026-12-27：「轰击储的瓦皮怎么跑到我这边了」）：
                    //   以前这里是「场上**任意**一只奥斯提」⇒ 玩家自己是亡灵契约师 / 带着奥斯提时，
                    //   算出来的偏移 = 玩家的奥斯提 − 储君 ≈ **−965px** ⇒ 瓦皮被摆到玩家那边去了
                    //   （日志实证：`瓦皮摆位：boss=(1440, 680) 瓦皮=(1095, 605) → (474.53, 580)
                    //     （偏移 (-965.4667, -100)，照奥斯提实际偏移+两者偏移）`，然后每帧又钉回 474）。
                    //   现在只认**属于这只 Boss 的**奥斯提；没有就退回「奥斯提同款公式」（相对她自己算）。
                    if (!PetBelongsTo(c, boss)) continue;
                    return c;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>这只宠物是不是**这只 Boss 的**（`Creature.PetOwner` = 影子玩家）。</summary>
    private static bool PetBelongsTo(Creature pet, CharBossMonster boss)
    {
        try
        {
            var owner = pet.PetOwner;
            if (owner == null) return false;
            if (ReferenceEquals(owner, boss.Shadow)) return true;
            try
            {
                var oc = owner.Creature;
                if (oc != null && ReferenceEquals(oc, boss.Creature)) return true;
            }
            catch { /* 拿不到就以 Shadow 判 */ }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>场上**属于这只 Boss 的**瓦皮（去重用：原版可能先召了一只）。</summary>
    private static Creature? FindBossWuppyInCombat(CharBossMonster boss)
    {
        try
        {
            var combat = boss.CombatState;
            if (combat == null) return null;
            foreach (var c in combat.Creatures)
            {
                if (c == null || !c.IsAlive) continue;
                if (!IsBossWuppy(c)) continue;
                if (!PetBelongsTo(c, boss)) continue;
                return c;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>★ v0.2.1718：这次战斗里我们是否已经为她召过 / 收编过瓦皮（给原版重复召唤守卫用）。</summary>
    internal static bool AlreadyHandled(CharBossMonster? boss)
    {
        try
        {
            if (boss == null) return false;
            if (Summoned.Contains(boss)) return true;
            return FindBossWuppyInCombat(boss) != null;
        }
        catch { return false; }
    }

    private static void SetMember(Type t, object obj, string name, object value)
    {
        try
        {
            var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var setter = p?.GetSetMethod(true);
            if (setter != null) { setter.Invoke(obj, new[] { value }); return; }
            var f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            f?.SetValue(obj, value);
        }
        catch { /* 忽略 */ }
    }

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] " + message); } catch { /* 忽略 */ }
    }

    private static bool TryPos(Node? node, out Vector2 pos)
    {
        pos = default;
        try
        {
            // ★ v0.2.1376（用户 2026-12-17：「瓦皮看着在左边但血条和储君的重叠了」）：
            //   `NCreature : Control` —— **血条/名字牌/能力栏是 NCreature 这个 Control 的子节点**，
            //   立绘在 `Body`（Node2D）里。v0.2.1371 只挪了 Body ⇒ 立绘跑到左边，
            //   血条还留在原地（正好压在储君血条上）。
            //   所以坐标一律取/写 **NCreature 这个 Control 自己**（BossOsty 也是这么摆奥斯提的：
            //   `ostyNode.GlobalPosition = bossNode.GlobalPosition + offset`）。
            if (node is Control c) { pos = c.GlobalPosition; return true; }
            if (node is Node2D n2) { pos = n2.GlobalPosition; return true; }
            var bodyObj = node?.GetType().GetProperty("Body", BindingFlags.Public | BindingFlags.Instance)?.GetValue(node)
                          ?? node?.GetType().GetField("Body", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(node);
            if (bodyObj is Node2D bn) { pos = bn.GlobalPosition; return true; }
            var p = node?.GetType().GetProperty("GlobalPosition", BindingFlags.Public | BindingFlags.Instance);
            var v = p?.GetValue(node);
            if (v is Vector2 vv) { pos = vv; return true; }
        }
        catch { /* 忽略 */ }
        return false;
    }

    private static void TrySetPos(Node? node, Vector2 pos)
    {
        try
        {
            if (node is Control c) { c.GlobalPosition = pos; return; }
            if (node is Node2D n2) { n2.GlobalPosition = pos; return; }
            var bodyObj = node?.GetType().GetProperty("Body", BindingFlags.Public | BindingFlags.Instance)?.GetValue(node)
                          ?? node?.GetType().GetField("Body", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(node);
            if (bodyObj is Node2D setBody) { setBody.GlobalPosition = pos; return; }
            var p = node?.GetType().GetProperty("GlobalPosition", BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.CanWrite) p.SetValue(node, pos);
        }
        catch { /* 纯显示 */ }
    }

    private static IEnumerable<Node> AllDescendants(Node? root)
    {
        if (root == null) yield break;
        foreach (var ch in root.GetChildren())
        {
            if (ch is not Node n) continue;
            yield return n;
            foreach (var sub in AllDescendants(n)) yield return sub;
        }
    }
}
