using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace CharacterBosses.Patches;

/// <summary>
/// ★★★ v0.2.1607（用户 2026-12-24）：**原版前五个角色（战 / 猎 / 储 / 骨 / 机）的 Boss 战背景，
/// 换成「Vantom · 主场优势」给的五张图**（合作方提供，素材在 `Vantom-Boss-Rooms\Stills\`）。
///
/// 用户原话：「把这五个角色的 boss 战的背景替换成对应角色的图试一下（**轰击储和碎屑储也换**）
/// （愚者、观者、蕾忍 boss 的 boss 背景不变）」。
///
/// 做法（第一版，**静态图**）：
///   · 挂 `NCombatRoom.SetUpBackground`（原版在这里 `_visuals.Encounter.CreateBackground(...)`
///     并把背景 `AddChild` 到 `%BgContainer`）的 **postfix**；
///   · 按**遭遇 id 的前缀**认角色：`IRONCLAD_` / `SILENT_` / `REGENT_` / `DEFECT_` / `NECROBINDER_`
///     （`REGENT_*` 就包含了轰击储 `REGENT_BOMBARD` 与碎屑储 `REGENT_DEBRIS` ⇒ 用户要的那两条自动成立）；
///     `FOOL_` / `WATCHER_` / `NINJA_` 以及非我们 Boss 的遭遇**一律不动**；
///   · 原版背景（`room.Background`）**藏掉**（`Visible = false`，节点留着 —— 里面的 vfx 脚本照旧跑，
///     包括 `BombardPhase2ScenePatch` 那条），然后在 `%BgContainer` 最底层插一个满屏 `TextureRect`。
///
/// ⚠ 图片走**原始 PNG**（`Godot.FileAccess.GetFileAsBytes` + `Image.LoadPngFromBuffer`），
///   不进 Godot 导入管线 ⇒ 不用 `.import` / `.ctex`；文件由 `tools\art\pck_extras.txt` 打进 PCK
///   （`res://CharacterBosses/images/bg/vantom_*.png`）。
/// ⚠ 合作方那套是**动态**背景（Godot 工程 + 着色器，`domain_background.gd`）；这一版先用静态图试效果，
///   要动效再说。
/// </summary>
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.SetUpBackground))]
internal static class BossRoomBackgroundPatch
{
    /// <summary>我们插进去的那个节点的名字（重进同一间房时按它清旧的）。</summary>
    internal const string NodeName = "CharacterBossesVantomBg";

    /// <summary>动态背景（Vantom「主场优势」那套 GDScript 工程）的入口脚本（PCK 里）。</summary>
    internal const string DynamicScript = "res://CharacterBosses/vantom/domain_background.gd";

    /// <summary>动态背景节点名（挂在 `NCombatRoom` 下）。</summary>
    internal const string DynamicNodeName = "CharacterBossesVantomField";

    private static readonly (string Prefix, string Res, string Label, string Effect)[] Table =
    {
        ("IRONCLAD_", "res://CharacterBosses/images/bg/vantom_ironclad.png", "铁甲战士 · 焚营烟火", "burn"),
        ("SILENT_", "res://CharacterBosses/images/bg/vantom_silent.png", "静默猎手 · 月下骨庭", "silent"),
        ("REGENT_", "res://CharacterBosses/images/bg/vantom_regent.png", "储君 · 星空王庭（含轰击储 / 碎屑储）", "stars"),
        ("DEFECT_", "res://CharacterBosses/images/bg/vantom_defect.png", "故障机器人 · 数据空间", "data"),
        ("NECROBINDER_", "res://CharacterBosses/images/bg/vantom_necrobinder.png", "亡灵契约师 · 魔典之中", "grimoire"),
    };

    private static int _dynLogs;
    private static int _bgOffLogs;

    private static FieldInfo? _visualsField;
    private static bool _resolved;
    private static int _logs;

    [HarmonyPostfix]
    public static void Postfix(NCombatRoom __instance)
    {
        try { Apply(__instance); }
        catch (Exception e) { Logger.Log("[CharBoss] Vantom 背景：应用失败（忽略）: " + e.Message); }
    }

    /// <summary>这一场的遭遇 id（`IRONCLAD_ANGER_BOSS_ENCOUNTER` 这种）。拿不到返回空串。</summary>
    private static string EncounterEntry(NCombatRoom room)
    {
        try
        {
            if (!_resolved)
            {
                _resolved = true;
                _visualsField = typeof(NCombatRoom).GetField("_visuals",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (_visualsField == null)
                {
                    Logger.Log("[CharBoss] Vantom 背景：⚠ 反射不到 NCombatRoom._visuals ⇒ 这套不生效");
                }
            }
            var visuals = _visualsField?.GetValue(room);
            var enc = visuals?.GetType().GetProperty("Encounter")?.GetValue(visuals);
            var id = enc?.GetType().GetProperty("Id")?.GetValue(enc);
            string? entry = id?.GetType().GetProperty("Entry")?.GetValue(id) as string;
            if (!string.IsNullOrEmpty(entry)) return entry!;
        }
        catch { /* 走下面的兜底 */ }
        try
        {
            return MegaCrit.Sts2.Core.Combat.CombatManager.Instance?
                .DebugOnlyGetState()?.Encounter?.Id.Entry ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    private static Control? BgContainerOf(NCombatRoom room)
    {
        try { return room.GetNodeOrNull<Control>("%BgContainer"); }
        catch { return null; }
    }

    /// <summary>
    /// ★★★ v0.2.1608：**动态背景**（Vantom「主场优势」那套 GDScript 工程，已打进 PCK 的
    /// `res://CharacterBosses/vantom/`）。
    ///
    /// 它自己会把原版背景（`room.Background`）reparent 进它内部的 `SubViewport`，再拿
    /// 着色器把「原版背景 + 天空/火焰/星空/水面/魔典」合成出来 ⇒ **不能再**把原版背景藏掉。
    /// 调用点：`open_domain(background, creature, effect, instant)`；`instant = true` 直接驻场
    /// （`false` 会播入场动画，那套是给「刚进房间」用的，我们这里先不冒这个险）。
    ///
    /// 时序：`SetUpBackground` 那一刻**角色节点还没建**（`CreateEnemyNodes` 在后面）⇒ 先挂节点，
    /// 0.5 秒后再 `open_domain`（那时才拿得到 Boss 的 `NCreature`，储君那套会拿它的 Hitbox 当中心）。
    /// 任何一步失败（脚本加载不到 / 抛异常）返回 false ⇒ 调用方退回静态图。
    /// </summary>
    private static bool TryApplyDynamic(NCombatRoom room, string entry, string effect, string label)
    {
        try
        {
            if (!Godot.FileAccess.FileExists(DynamicScript))
            {
                if (_dynLogs++ < 6)
                    Logger.Log($"[CharBoss] Vantom 动态背景：{DynamicScript} 不在 PCK 里 ⇒ 走静态图");
                return false;
            }
            // 清掉上一次的（同一间房重进 / 重复 setup）
            try
            {
                foreach (var child in room.GetChildren())
                {
                    var nm = child?.Name?.ToString() ?? string.Empty;
                    if (nm == DynamicNodeName)
                    {
                        try { child!.Call("dispose_domain", false); } catch { /* 忽略 */ }
                        room.RemoveChild(child);
                        child.QueueFree();
                    }
                    else if (nm == NodeName)
                    {
                        room.RemoveChild(child);
                        child!.QueueFree();
                    }
                }
            }
            catch { /* 忽略 */ }

            var res = ResourceLoader.Load(DynamicScript);
            if (res == null)
            {
                if (_dynLogs++ < 6)
                    Logger.Log("[CharBoss] Vantom 动态背景：domain_background.gd 加载不到（GDScript 不可用？）⇒ 走静态图");
                return false;
            }
            GodotObject? made = null;
            // v0.2.1609：先走 C# 绑定的 GDScript.New()，拿不到再退回 Object.Call("new")
            if (res is GDScript gd)
            {
                try { made = gd.New().AsGodotObject(); } catch { made = null; }
            }
            if (made == null)
            {
                try { made = res.Call("new").AsGodotObject(); } catch { made = null; }
            }
            var node = made as Node2D;
            if (node == null)
            {
                if (_dynLogs++ < 6)
                    Logger.Log("[CharBoss] Vantom 动态背景：脚本 new 出来不是 Node2D ⇒ 走静态图");
                return false;
            }
            node.Name = DynamicNodeName;
            room.AddChild(node);

            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree == null)
            {
                room.RemoveChild(node);
                node.QueueFree();
                return false;
            }
            // ★★★ v0.2.1727（用户 2026-12-28：「每次刚进 boss 战都是原版背景，过了 0.5s 才变成那些动态背景」）：
            //   那 0.5 秒是**我们自己等的**（等 Boss 的 `NCreature` 建好 —— 储君那套拿它的 Hitbox 当画面中心），
            //   所以原版背景先露着脸。现在**立刻 `open_domain`**：Boss 节点还没建好就先传 null
            //   （`domain_background.gd` 每帧 `if is_instance_valid(_creature) … _center = …`，没有它也能开，
            //   只是先用默认中心 0.3/0.5），随后 0.05 秒一次的短轮询等 Boss 节点出现，一出现就把
            //   脚本的 `_creature` 绑上去（之后它自己每帧校正中心）。
            var bg0 = room.Background;
            if (bg0 == null || !GodotObject.IsInstanceValid(bg0))
            {
                if (_dynLogs++ < 6) Logger.Log("[CharBoss] Vantom 动态背景：room.Background 无效 ⇒ 放弃（保持原版背景）");
                return false;                      // 让调用方退回静态图
            }
            var creature0 = FindBossCreatureNode(room);
            node.Call("open_domain", bg0, creature0, effect, true);
            if (_dynLogs++ < 12)
            {
                var vs = room.GetViewport()?.GetVisibleRect().Size ?? room.Size;
                Logger.Log($"[CharBoss] Vantom 动态背景：{entry} ⇒ 播「{label}」的**动态**版" +
                           $"（effect={effect}，instant=驻场**立刻开**（不再等 0.5 秒）；视口 {vs.X:0}×{vs.Y:0}；" +
                           $"Boss 节点={(creature0 != null ? "有" : "还没建好 ⇒ 先默认中心，稍后绑上")}）");
            }
            // ★★★ v0.2.1629（四人联机实测）：客人端「进战斗正常，背景一换双方所有模型和血条全没了」
            //   （房主端正常、也没有不同步）⇒ 把我们整棵动态背景钉死在画布最底层（绝对 z，
            //   不跟战斗房的层级链走）。不去动战斗房子节点的次序，免得扰动原版。
            try
            {
                node.ZAsRelative = false;
                node.ZIndex = -4096;
            }
            catch { /* 忽略 */ }

            // Boss 节点还没建好（多数是这种）⇒ 每 0.05 秒看一次，一出现就绑给脚本的 `_creature`
            if (creature0 == null)
            {
                int tries = 0;
                System.Action poll = null!;
                poll = () =>
                {
                    try
                    {
                        if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return;
                        if (!GodotObject.IsInstanceValid(room)) return;
                        var c = FindBossCreatureNode(room);
                        if (c != null)
                        {
                            try { node.Set("_creature", c); } catch { /* 忽略 */ }
                            if (_dynLogs++ < 12)
                            {
                                Logger.Log($"[CharBoss] Vantom 动态背景：{entry} 的 Boss 节点已就位 ⇒ 已绑上" +
                                           $"（第 {tries + 1} 次轮询 ≈ {(tries + 1) * 50} ms）");
                            }
                            return;
                        }
                        if (++tries >= 20) return;
                        var tp = (Engine.GetMainLoop() as SceneTree)?.CreateTimer(0.05);
                        if (tp != null) tp.Timeout += () => poll();
                    }
                    catch { /* 忽略 */ }
                };
                var tp0 = tree.CreateTimer(0.05);
                tp0.Timeout += () => poll();
            }

            // 1.2 秒 / 3.5 秒后各查一次「层级 + 可见性」：排障日志 + 兜底（把被藏/被淡掉的拉回来）
            try
            {
                var g1 = tree.CreateTimer(1.2);
                g1.Timeout += () => GuardVisibility(room, node, 1);
                var g2 = tree.CreateTimer(3.5);
                g2.Timeout += () => GuardVisibility(room, node, 2);
            }
            catch { /* 忽略 */ }
            return true;
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] Vantom 动态背景：安装失败（走静态图）: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 本场**主 Boss** 的 `NCreature` 节点（储君那套拿它的 Hitbox 当画面中心；没建好就返回 null）。
    /// ★ v0.2.1614：多人时场上有 2~3 只 Boss ⇒ 取主 Boss（不是「找到的第一只」）。
    /// </summary>
    private static Node? FindBossCreatureNode(NCombatRoom room)
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return null;
            MegaCrit.Sts2.Core.Entities.Creatures.Creature? mainCreature = null;
            MegaCrit.Sts2.Core.Entities.Creatures.Creature? anyCreature = null;
            foreach (var c in combat.Creatures)
            {
                if (c?.Monster is not Monsters.CharBossMonster bossMonster) continue;
                anyCreature ??= c;
                if (bossMonster.IsMainBossOfFight) { mainCreature = c; break; }
            }
            var pick = mainCreature ?? anyCreature;
            return pick != null ? room.GetCreatureNode(pick) : null;
        }
        catch { return null; }
    }

    // ————————————————————————————————————————————————————————————————
    // ★★★ v0.2.1629（2026-12-25 四人联机实测）：**客人端**「刚进战斗正常，背景一换，双方所有
    //   玩家和 Boss 的模型、血条全部消失」（房主端完全正常、也没有不同步）。
    //   背景生效后 1.2 秒 / 3.5 秒各跑一次 `GuardVisibility`，只做两件事：
    //     ① 打一条排障日志：战斗房两个生物容器 + 每只活着的生物 + 它的血条 + 我们那个满屏遮罩的
    //        「可见 / alpha / 有效 z」，下次再犯一看就知道是谁盖住了谁；
    //     ② 兜底：容器 / 生物 / 血条**被藏起来或被淡到 0**（`grimoire_fold.gd:bind_scene` 那类
    //        「淡掉容器和每只生物血条」的做法就是这个症状）⇒ 立刻拉回可见、alpha 拉回 1。
    //   只碰当时还活着的生物；我们自己从不藏生物。
    // ————————————————————————————————————————————————————————————————

    private static CanvasItem? SafeFind(Node root, string name)
    {
        try { return root.FindChild(name, true, false) as CanvasItem; }
        catch { return null; }
    }

    /// <summary>我们那个满屏遮罩（gd 里的 `_display`，v0.2.1629 起名字固定 `DomainDisplay`）。</summary>
    private static CanvasItem? FindDisplay(Node2D field)
    {
        try
        {
            foreach (var child in field.GetChildren())
            {
                if (child is ColorRect cr && GodotObject.IsInstanceValid(cr)) return cr;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>画布上的「有效 z」：沿父链累加相对 z，遇到 `z_as_relative = false` 就停。</summary>
    private static int EffectiveZ(CanvasItem? item)
    {
        int z = 0;
        Node? n = item;
        int guard = 0;
        while (n is CanvasItem ci && guard++ < 64)
        {
            z += ci.ZIndex;
            if (!ci.ZAsRelative) break;
            n = ci.GetParent();
        }
        return z;
    }

    private static string Describe(CanvasItem? ci)
    {
        if (ci == null || !GodotObject.IsInstanceValid(ci)) return "无";
        string vis = ci.Visible ? "可见" : "**不可见**";
        float a = ci.Modulate.A;
        string alpha = a > 0.99f ? "a=1" : $"**a={a:0.00}**";
        return $"{vis} {alpha} z={EffectiveZ(ci)}(自身{ci.ZIndex}{(ci.ZAsRelative ? "相" : "绝")})";
    }

    /// <summary>被藏起来 / 被淡到 0 ⇒ 拉回来。返回是否真的改过。</summary>
    private static bool Repair(CanvasItem? ci)
    {
        if (ci == null || !GodotObject.IsInstanceValid(ci)) return false;
        bool changed = false;
        try
        {
            if (!ci.Visible) { ci.Visible = true; changed = true; }
            var m = ci.Modulate;
            if (m.A < 0.99f) { ci.Modulate = new Color(m.R, m.G, m.B, 1f); changed = true; }
        }
        catch { /* 忽略 */ }
        return changed;
    }

    private static void GuardVisibility(NCombatRoom room, Node2D field, int round)
    {
        try
        {
            if (!GodotObject.IsInstanceValid(room) || !GodotObject.IsInstanceValid(field)) return;
            if (!field.IsInsideTree()) return;

            var ally = SafeFind(room, "AllyContainer");
            var enemy = SafeFind(room, "EnemyContainer");
            var display = FindDisplay(field);

            int repaired = 0;
            if (Repair(ally)) repaired++;
            if (Repair(enemy)) repaired++;

            var seen = new System.Collections.Generic.List<string>();
            try
            {
                var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
                if (combat != null)
                {
                    int n = 0;
                    foreach (var c in combat.Creatures)
                    {
                        if (c == null || !c.IsAlive || c.IsDead) continue;
                        if (n++ >= 12) break;
                        string nm = "?";
                        try { nm = c.Name ?? "?"; } catch { /* 忽略 */ }
                        // ★★ v0.2.1699（玩家反馈截图：boss 战时玩家方的「异鸟宝宝」错误地显示出 9999/9999 血条）：
                        //   **玩家那一侧的宠物一律不修**。它们的血条本来是原版压掉的（装饰性随从），
                        //   这里的 Repair 会把 HealthBar 整个点亮 ⇒ 就变成一个带血条的独立单位。
                        //   本函数只负责把「换背景之后整块看不见/被淡掉」的自己人救回来。
                        try
                        {
                            var owner = c.PetOwner;
                            var ownerCreature = owner?.Creature;
                            if (ownerCreature != null
                                && (c.Side != MegaCrit.Sts2.Core.Combat.CombatSide.Enemy
                                    || ownerCreature.Side != MegaCrit.Sts2.Core.Combat.CombatSide.Enemy)) continue;
                        }
                        catch { /* 判不出阵营就照常修 */ }
                        var node = room.GetCreatureNode(c) as CanvasItem;
                        if (node == null || !GodotObject.IsInstanceValid(node)) { seen.Add($"{nm}=无节点"); continue; }
                        bool fixedIt = Repair(node);
                        var bar = SafeFind(node, "HealthBar");
                        if (Repair(bar)) fixedIt = true;
                        if (fixedIt) repaired++;
                        seen.Add($"{nm}:{(fixedIt ? "**已修**" : "")}{Describe(node)}/血条{Describe(bar)}");
                    }
                }
            }
            catch { /* 生物列表拿不到就只报容器 */ }

            if (_dynLogs++ < 24)
            {
                int idx = -1;
                try { idx = field.GetIndex(); } catch { /* 忽略 */ }
                var size = (display as Control)?.Size ?? Vector2.Zero;
                Logger.Log($"[CharBoss] 动态背景自检#{round}：{room.Name} 子={room.GetChildCount()} · " +
                           $"我(子序{idx},{Describe(field)}) · 遮罩{Describe(display)} size={size.X:0}×{size.Y:0} · " +
                           $"友方容器{Describe(ally)} · 敌方容器{Describe(enemy)} · " +
                           $"活着的生物 {seen.Count} 只[{string.Join(" ; ", seen)}]" +
                           (repaired > 0 ? $" ⇒ **修回 {repaired} 处**" : string.Empty));
            }
        }
        catch (Exception e)
        {
            if (_dynLogs++ < 24) Logger.Log("[CharBoss] 动态背景自检失败: " + e.Message);
        }
    }

    /// <summary>
    /// ★★★ v0.2.1614（用户 2026-12-24）：「**多人时 boss 战背景固定使用主 Boss 的背景**」。
    ///
    /// 多人局场上同时有 2~3 只 Boss（主 Boss + 伙伴）⇒ 背景只能算一份，规则取**主 Boss 的角色**。
    /// 取法（按可靠度）：① 战斗里那只 `IsMainBossOfFight` 的 Charboss 的 `SpawnVariantKey`
    /// （`SILENT_SLY` / `REGENT_DEBRIS` / `NINJA_SAND` …，前缀与 `Table` 同一套）；
    /// ② 本场正在生成的遭遇 id（`BossLineups.CurrentEncounterEntry()`，`GenerateMonsters` 里记的
    /// —— 那个遭遇本来就是**主 Boss 的遭遇**，伙伴只是它多造出来的怪物）；
    /// ③ `NCombatRoom._visuals.Encounter.Id.Entry`。三条都拿不到就不换背景。
    /// 单人局三条指向同一位角色 ⇒ 行为与 v0.2.1607-1609 完全一致。
    /// </summary>
    private static string MainBossToken(NCombatRoom room, string encounterEntry)
    {
        try
        {
            var combat = MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.DebugOnlyGetState();
            if (combat != null)
            {
                foreach (var c in combat.Creatures)
                {
                    if (c?.Monster is not Monsters.CharBossMonster bossMonster) continue;
                    if (!bossMonster.IsMainBossOfFight) continue;
                    var key = bossMonster.SpawnVariantKey;
                    if (!string.IsNullOrEmpty(key)) return key!;
                }
            }
        }
        catch { /* 走下面 */ }
        try
        {
            var noted = Core.BossLineups.CurrentEncounterEntry();
            if (!string.IsNullOrEmpty(noted)) return noted!;
        }
        catch { /* 走下面 */ }
        return encounterEntry;
    }

    /// <summary>
    /// 这个 token 是不是「**本模组的 Boss 战**」—— 可能是遭遇 id（`…_BOSS_ENCOUNTER`）、
    /// 也可能是设计 Key（`SILENT_SLY`，来自「主 Boss 的 SpawnVariantKey」）。
    /// ★ v0.2.1622：**不能**拿「能不能在背景表里查到一行」当判据 —— 多人时主 Boss 可能是
    /// 蕾忍 / 观者 / 愚者（本来就没有联动背景），那样会把「按锁定你的那只取」整段跳过。
    /// </summary>
    private static bool IsOurEncounterToken(string? token)
    {
        try
        {
            if (string.IsNullOrEmpty(token)) return false;
            string t = token!;
            try { if (Core.BossKeys.KeyOfEncounterEntry(t) != null) return true; } catch { /* 继续 */ }
            try { if (Core.BossKeys.TryGet(t, out _)) return true; } catch { /* 继续 */ }
            // 兜底：我们自己的遭遇命名（原版 Boss 是 `…_BOSS`、普通遭遇没有这两个后缀，不会误中）
            return t.EndsWith("_BOSS_ENCOUNTER", StringComparison.Ordinal)
                   || t.EndsWith("_BOSS_NORMAL_ENCOUNTER", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    internal static void Apply(NCombatRoom room)
    {
        if (room == null) return;
        // ★ v0.2.1726：设置里关了「Boss 战动态背景」⇒ 保持原版背景（着色器 / SubViewport / 花海一个都不装）。
        //   工坊留言：「你好作者，能不能给 boss 战背景加个开关，现在一进 boss 就开始卡」。
        if (!Core.BossConfig.BossBattleBackground)
        {
            if (_bgOffLogs++ < 3)
                Logger.Log("[CharBoss] Vantom 背景：设置里关了「Boss 战动态背景」⇒ 这一场保持原版背景");
            return;
        }
        // ★★★ v0.2.1621 / v0.2.1622（用户实测两轮）：
        //   ① v0.2.1621「怎么**普通房**里也有了 boss 战的背景？」⇒ **只有「这一场本身就是我们的 Boss 战」才换背景**。
        //   ② v0.2.1622「盯上我的是猎人，为什么 boss 战背景没有换成猎人的？」——
        //      上一版的判据是「**主 Boss** 的 token 能在 `Table` 里查到一行」，可多人时**主 Boss 可能是
        //      蕾忍 / 观者 / 愚者**（它们本来就没有联动背景）⇒ 判成「不是我们的 Boss 战」直接 return，
        //      连带把「按锁定本机的那只 Boss 取」也跳过了（日志实证：阵容 `NINJA_BLADE, SILENT_SLY, …`，
        //      主 Boss = 蕾忍，本机被猎人锁 ⇒ 应该画猎人的「月下骨庭」）。
        //      ⇒ 判据改成「**这一场的遭遇（房间自己的 id）是不是我们模组的**」，和「能不能查到背景」解耦：
        //      主 Boss 是蕾忍也照样按锁定你的那只取。
        //      ⚠ 判据只能用房间自己的遭遇 id（`EncounterEntry`），**不能**用 `MainBossToken` 的结果 ——
        //      它里面那条 `BossLineups.CurrentEncounterEntry()` 是上一次 Boss 战的残留值，会把普通房误判成 Boss 战。
        string roomEntry = EncounterEntry(room);
        if (roomEntry.Length == 0) return;
        if (!IsOurEncounterToken(roomEntry)) return;     // 普通遭遇 / 原版 Boss ⇒ 保持原版背景

        // ★ v0.2.1614：多人时场上有好几只 Boss ⇒ 前缀一律按**主 Boss** 的角色取。
        string entry = roomEntry;
        string main = MainBossToken(room, roomEntry);
        if (main.Length > 0) entry = main;

        // ★★★ v0.2.1615（用户 2026-12-24）：「多人时，让玩家在 boss 战看到的 boss 战背景……取决于其
        //   **进入时锁定起的 boss**（后面即使换了锁定关系，也不再改）」。背景是本地画的节点 ⇒ 纯表现，
        //   各端可以不一样，不影响联机。`LockersOfMe` 是幕开始就算好并冻结的那一份（见 BossLockOn）。
        //   单人 / 一场只有 1 只 Boss ⇒ 空数组或就是主 Boss ⇒ 行为与 v0.2.1614 一致。
        try
        {
            var lineup = Core.BossLineups.LineupNow();
            if (lineup != null && lineup.Length >= 2)
            {
                var lockers = Core.BossLockOn.LockersOfMeNow();
                if (lockers != null && lockers.Length > 0)
                {
                    Logger.Log($"[CharBoss] Vantom 背景：多人 ⇒ 按「锁定本机的 Boss」取（{lockers[0]}；主 Boss={entry}；" +
                               $"阵容 [{string.Join(",", lineup)}]）");
                    entry = lockers[0];
                }
            }
        }
        catch { /* 取不到就按主 Boss（上面那条） */ }

        // ★★★ v0.2.1721（用户 2026-12-27：「Vantom-Fool-Meadow.zip 墨影幻灵作者给的愚者 boss 的 boss 战背景，加上」）：
        //   **愚者**走的是另一套（合作方单独给的「天地为弦 / 微风花海」`FoolRoom.gd`）——
        //   它**叠加**在原版背景之上（不藏原版背景、不 reparent），接口也不同，见 Core/FoolMeadow.cs。
        //   这里先判它：成功就到此为止，失败再往下走（愚者不在 `Table` 里 ⇒ 最终保持原版背景）。
        if (Core.FoolMeadow.IsFoolEntry(entry) && Core.FoolMeadow.TryOpen(room, entry)) return;

        string? res = null;
        string? label = null;
        string? effect = null;
        foreach (var (prefix, r, l, e) in Table)
        {
            if (entry.StartsWith(prefix, StringComparison.Ordinal)) { res = r; label = l; effect = e; break; }
        }
        if (res == null) return;                 // 愚者 / 观者 / 蕾忍 / 普通遭遇 ⇒ 保持原版背景

        // ★★★ v0.2.1608：先试**动态背景**（Vantom「主场优势」那套 GDScript 工程，已打进 PCK）。
        //   成功就到此为止（它自己会把原版背景 reparent 进它自己的 SubViewport 里渲染，
        //   所以**不能**再走下面那条「把原版背景藏起来」的静态路）。
        //   失败（脚本加载不到 / 抛异常）就退回静态图 —— 见 TryApplyDynamic。
        if (TryApplyDynamic(room, entry, effect!, label!)) return;

        // ——— 以下是静态图兜底（v0.2.1607 那条路）———
        var container = BgContainerOf(room);
        if (container == null)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{entry} 找不到 %BgContainer ⇒ 不换背景");
            return;
        }

        // ① 取图（原始 PNG，不进 Godot 导入管线）
        byte[]? bytes = null;
        try { bytes = Godot.FileAccess.GetFileAsBytes(res); } catch { bytes = null; }
        if (bytes == null || bytes.Length < 8)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{res} 读不到（PCK 里没有？）⇒ 不换背景");
            return;
        }
        var img = new Image();
        Error err;
        try { err = img.LoadPngFromBuffer(bytes); }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] Vantom 背景：PNG 解码异常: " + e.Message);
            return;
        }
        if (err != Error.Ok)
        {
            if (_logs++ < 6)
                Logger.Log($"[CharBoss] Vantom 背景：{res} 解码失败（{err}）⇒ 不换背景");
            return;
        }
        var tex = ImageTexture.CreateFromImage(img);

        // ② 清掉上一次插的（同一间房重进 / 重载）
        try
        {
            foreach (var child in container.GetChildren())
            {
                if (child is Node n && string.Equals(n.Name?.ToString(), NodeName, StringComparison.Ordinal))
                {
                    container.RemoveChild(n);
                    n.QueueFree();
                }
            }
        }
        catch { /* 忽略 */ }

        // ③ 原版背景藏掉（节点留着：里面的 vfx 脚本照旧跑）
        try
        {
            if (room.Background != null && GodotObject.IsInstanceValid(room.Background))
                room.Background.Visible = false;
        }
        catch { /* 忽略 */ }

        // ④ 满屏贴图：**挂在 NCombatRoom 上**（1920×1080），不是 `%BgContainer` ——
        //    实测（v0.2.1607 第一次试）`%BgContainer` 的 Size 恒为 **0×0**（它自己没排过布局），
        //    贴图挂在它下面会被压成 0×0、什么都看不见。挂在房间上、`MoveChild(…, 0)` 放最底层。
        var rect = new TextureRect
        {
            Name = NodeName,
            Texture = tex,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        };
        room.AddChild(rect);
        try { room.MoveChild(rect, 0); } catch { /* 忽略：放不到最底也不致命 */ }
        try { rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); } catch { /* 忽略 */ }

        if (_logs++ < 12)
        {
            string size = "?";
            try { var s = container.Size; size = $"{s.X:0}×{s.Y:0}"; } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] Vantom 背景：{entry} ⇒ 换成「{label}」（{System.IO.Path.GetFileName(res)}，" +
                       $"{img.GetWidth()}×{img.GetHeight()}；容器 {size}；原版背景已隐藏）");
        }
        // ★ 诊断：布局这一拍容器还是 0×0（Control 的尺寸是下一帧才排的）⇒ 1.5 s 后把实际尺寸打一次，
        //   用来判断我们的贴图到底有没有铺满（用户 2026-12-24 第一次试的时候日志里就是「容器 0×0」）。
        try
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            if (tree != null)
            {
                var timer = tree.CreateTimer(1.5);
                timer.Timeout += () =>
                {
                    try
                    {
                        var cs = container.Size;
                        var rs = rect.Size;
                        var rp = rect.Position;
                        var roomSize = room.Size;
                        int idx = -1;
                        try { idx = rect.GetIndex(); } catch { /* 忽略 */ }
                        Logger.Log($"[CharBoss] Vantom 背景（1.5s 后尺寸）：贴图 {rs.X:0}×{rs.Y:0} @({rp.X:0},{rp.Y:0})" +
                                   $" ｜ 父={rect.GetParent()?.Name} 第 {idx} 个子节点 ｜ NCombatRoom {roomSize.X:0}×{roomSize.Y:0}" +
                                   $" ｜ %BgContainer {cs.X:0}×{cs.Y:0}" +
                                   $" ｜ 原版背景可见={(room.Background != null && GodotObject.IsInstanceValid(room.Background) && room.Background.Visible ? "是" : "否")}");
                    }
                    catch (Exception e) { Logger.Log("[CharBoss] Vantom 背景尺寸诊断失败: " + e.Message); }
                };
            }
        }
        catch { /* 纯诊断 */ }
    }
}
