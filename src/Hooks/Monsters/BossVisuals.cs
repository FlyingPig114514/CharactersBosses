using System;
using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using CharacterBosses.Core;

namespace CharacterBosses.Monsters;

/// <summary>
/// 角色 Boss 的「外观适配」：都是因为**复用玩家角色的立绘当敌人**才需要做的事。
/// </summary>
public static class BossVisuals
{
    private static readonly System.Collections.Generic.HashSet<string> _warned = new();

    /// <summary>
    /// 建角色动画器（而不是怪物动画器）。
    ///
    /// 原因：<c>NCreature</c> 建动画器时是 <c>if (Entity.Player != null) 角色动画器 else 怪物动画器</c>，
    /// 而我们在 <c>AfterAddedToRoom</c> 才绑影子 Player —— 那一刻 <c>Entity.Player</c> 还是 null，
    /// 于是拿到了**怪物动画器**。两者状态名不一样：
    ///   角色：("cast","Cast") ("attack","Attack") ("hurt","Hit") ("cast","PowerUp")
    ///   怪物：状态名直接是 "attack" / "cast" / "hurt"
    /// 而 <c>AttackCommand.FromCard</c> 请求的是 **"Attack"**（大写）⇒ 怪物动画器里没有 → 不出攻击动画。
    /// 这里直接委托给角色模型自己的动画器，状态名就全对上了。
    /// </summary>
    public static CreatureAnimator? BuildCharacterAnimator(MonsterModel monster, BossDefinition def, MegaSprite controller)
    {
        try
        {
            var character = ModelDb.GetById<CharacterModel>(ModelDb.GetId(def.CharacterType));
            // ⚠ `MonsterModel.Creature` 在「还没挂进战斗」时**会抛异常**（"Creature was accessed before
            //   it was set."），而这里正好是建立绘的阶段 —— 直接读就会把整段 try 打断。
            //   以前每次建立绘都刷一行「角色动画器创建失败」，日志里 50+ 行全是噪音。
            MegaCrit.Sts2.Core.Entities.Creatures.Creature? creature = null;
            try { creature = monster.Creature; } catch { /* 还没挂上，退回怪物动画器即可 */ }
            if (character != null && creature != null)
            {
#if STS2_107
                return character.GenerateAnimator(controller);
#else
                return character.GenerateAnimator(controller, creature!);
#endif
            }
        }
        catch (Exception e)
        {
            // 同一只 Boss 只报一次，避免立绘反复创建时刷屏。
            if (_warned.Add(monster.GetType().Name))
                Logger.Log("[CharBoss] 角色动画器创建失败，退回怪物动画器: " + e.Message);
        }
        return null;
    }

    /// <summary>
    /// 把立绘水平镜像，让 Boss 面向玩家。
    ///
    /// 角色立绘是给「玩家站在左侧、朝右」画的；放到敌方一侧（玩家在左、Boss 在右）就会背对玩家。
    /// 镜像 `Visuals.Body`（而不是 `Visuals.Scale`）—— 因为游戏会反复把 `Visuals.Scale` 设成
    /// `Vector2.One * scale`（`SetScaleAndHue` / `DoScaleTween`），改它会被下一次缩放抹掉。
    ///
    /// ★ v0.2.1584（玩家反馈：装了「kobold狗头人猎人 - Koboldified Silence」皮肤后**静默猎手 Boss 背对玩家**）：
    ///   以前这里是「只要 `Body.Scale.X > 0` 就把它翻负」，**只看 Body、不看 Visuals 的符号**。
    ///   可原版对**敌方侧**生物本来就会把 `Visuals.Scale.X` 翻负（见 `BossOsty.FaceToward` 的说明：
    ///   「原版对敌方侧生物会把 Visuals.Scale.X 翻成负数，我们再翻 Body 就等于翻了两次 ⇒ 净朝向又变回去」），
    ///   皮肤 mod 也常去动 `Visuals` 的缩放（整体镜像/缩放 tween）。
    ///   **净朝向 = Visuals 符号 × Body 符号** ⇒ 只要皮肤把 Visuals 翻过负号，
    ///   我们无条件再翻一次 Body 就正好抵消 ⇒ 净朝向变回**朝右 = 背对玩家**（这次玩家报的就是它）。
    ///   现在改成和 `BossOsty.FaceToward` 同一套判据，按**净朝向**算：
    ///     · dir = 她该朝哪：敌方侧朝左 = −1；斗蛐蛐里被塞到玩家侧就朝右 = +1（交给 `BossOsty.FacingDir` 定，按阵营 + 站位）；
    ///     · want = dir × Visuals 符号 ⇒ 把 Body 的符号设成 want，净朝向就正好是 dir。
    ///   另外它必须**在皮肤 mod 补跑之后**再调一次，并在帧回调里每帧确认（皮肤会重建节点 / 重新缩放立绘）。
    /// </summary>
    public static void FaceThePlayer(MonsterModel monster, bool log = true)
    {
        try
        {
            var node = NCombatRoom.Instance?.GetCreatureNode(monster.Creature);
            var visuals = node?.Visuals;
            if (visuals == null) return;

            // 她该朝哪：默认 −1（她在敌方侧、玩家在左 ⇒ 朝左看玩家）。
            // 斗蛐蛐里我们的 Boss 会被塞到玩家侧，那时要朝右 —— 交给 FacingDir 判。
            float dir = -1f;
            try
            {
                if (node != null && monster is CharBossMonster boss)
                    dir = Core.BossOsty.FacingDir(boss, node);
            }
            catch { /* 拿不到阵营就用默认（敌方侧） */ }

            float visualSign = visuals.Scale.X < 0f ? -1f : 1f;

#if STS2_107
            var body = visuals.GetCurrentBody();
#else
            var body = visuals.Body;
#endif

            // ★ v0.2.1714（用户 2026-12-27：「之前 180 度旋转，现在变成背对玩家了」）——
            //   **骨架自己带的翻转是隐形的**：Node2D 的 `Scale` / 全局矩阵都看不出来（符号写在骨架数据里）。
            //   第三方「形态/受伤外观」类皮肤会**另外新建 SpineSprite**（挂在 NCreatureVisuals 下、
            //   并把 `Visuals.Body` 换成它，见工坊 3817002306「观者形态与受伤外观」的 `RigPool`），
            //   它自己的骨架数据也可能是翻过的。所以骨架符号必须**从当前 Body 那一只骨架读**
            //   （找错节点就会拿隐藏的旧骨架符号 ⇒ 算出来的净朝向正好反）。
            float skelX = 1f, skelY = 1f;
            TrySkeletonScaleSigns(body, visuals, out skelX, out skelY);
            if (body != null)
            {
                float cur = body.Scale.X < 0f ? -1f : 1f;
                float want = dir * visualSign * skelX;
                if (Math.Abs(cur - want) > 0.001f)
                {
                    float abs = Math.Abs(body.Scale.X);
                    body.Scale = new Vector2(want * (abs > 0.0001f ? abs : 1f), body.Scale.Y);
                    if (log)
                    {
                        LogFacing(monster, $"via Body（净朝向 {dir:0} = visual {visualSign:0} × body {want:0}" +
                                           $" × 骨架 {skelX:0}）scale={body.Scale}");
                    }
                }
                if (log) LogChainOnce(monster, visuals, body, dir, visualSign, skelX, skelY);
                // ★★★ v0.2.1723（玩家：「昨天那个观者皮肤还会根据观者姿态切换皮肤，**观者一进姿态就又背对玩家了**」）：
                //   「观者形态与受伤外观」每次**换姿态**都会**另建/换用一只 SpineSprite**（`RigPool` 的
                //   `YUWatcherRig<n>`，挂在 `NCreatureVisuals` 下）—— 它不一定就是 `Visuals.Body` 那只，
                //   也不一定在 Body 之下 ⇒ 只翻 Body 会漏掉正在显示的那一只。
                //   这里把**立绘下所有 SpineSprite**逐个按同一判据（净朝向 = 全局 X 符号 × 骨架自带 X 符号
                //   必须等于 dir）纠一遍；已经对的节点一格都不动。
                FixExtraSpines(visuals, body, dir, monster, log);
                // ★★★ v0.2.1634（玩家 2026-12-25 截图：装了「观者 + 观者美化版」后**观者 Boss 上下颠倒 180°**）：
                //   我们只翻 X（`Body.Scale.X`），Y 从来不碰；可那条皮肤骨架链自己的 Y 是负的
                //   ⇒ 净变换 = 负 X × 负 Y = **转了 180°** ⇒ 人在屏幕上是头朝下。
                //   判据用**整条链的全局矩阵**：`Transform2D.Y.Y < 0` 就是竖向被翻了
                //   （`Scale` 的绝对值骗人，得看基向量分量）。原版与其它立绘的全局 Y 本来就是正的
                //   ⇒ 它们一格都不动，只有这种「皮肤自带负 Y」的才会被翻回来。
                FixUpsideDown(visuals, body, monster, log, skelY);
                return;
            }

            // 退路：角色场景里若没有 %Body，就翻 Visuals 本身（可能被下次缩放覆盖，每回合/每帧会重试）
            float wantV = dir * skelX;
            if (Math.Abs(visualSign - wantV) > 0.001f)
            {
                float abs = Math.Abs(visuals.Scale.X);
                visuals.Scale = new Vector2(wantV * (abs > 0.0001f ? abs : 1f), visuals.Scale.Y);
                if (log) LogFacing(monster, $"via Visuals（没有 Body 节点时走这条，骨架 X {skelX:0}）scale={visuals.Scale}");
            }
            FixUpsideDown(visuals, null, monster, log, skelY);   // v0.2.1634：退路也做一次上下颠倒校正
        }
        catch (Exception e)
        {
            LogFacingBy(0UL, "[CharBoss] 立绘镜像失败: " + e.Message);
        }
    }

    private static int _extraFlipLogs;

    /// <summary>
    /// ★★★ v0.2.1723：**立绘下所有 SpineSprite 的朝向兜底**（第三方皮肤换姿态时另建的骨架也算）。
    ///
    /// 判据和 Body 那条完全一致：`净朝向 = 节点链全局 X 符号 × 骨架自带 X 符号`，要等于 `dir`。
    /// 只在真的不一致时翻这只骨架**自己的** `Scale.X`（绝对值不变、幂等，下一帧就一致了）。
    /// Body 那一支由调用方负责（这里跳过），避免同一处翻两次。
    /// </summary>
    private static void FixExtraSpines(Node? visuals, Node? body, float dir, MonsterModel monster, bool log)
    {
        try
        {
            foreach (var sp in AllSpines(visuals))
            {
                if (sp == null || !GodotObject.IsInstanceValid(sp)) continue;
                if (ReferenceEquals(sp, body)) continue;
                if (body != null && IsUnder(sp, body)) continue;      // 这一支已由 Body 的翻转覆盖
                if (Math.Abs(sp.Scale.X) < 0.0001f) continue;

                float gx = sp.GetGlobalTransform().X.X < 0f ? -1f : 1f;
                float sx = 1f, sy = 1f;
                TrySkeletonScaleSigns(sp, visuals, out sx, out sy);
                float rendered = gx * sx;
                if (Math.Abs(rendered - dir) < 0.001f) continue;

                sp.Scale = new Vector2(-sp.Scale.X, sp.Scale.Y);
                if (log && _extraFlipLogs++ < 10)
                {
                    string key = "?";
                    try { key = (monster as CharBossMonster)?.Def?.Key ?? monster.GetType().Name; } catch { /* 忽略 */ }
                    Logger.Log($"[CharBoss] 立绘朝向：{key} 的额外骨架「{sp.Name}」朝向不对" +
                               $"（净 {rendered:0} = 全局 {gx:0} × 骨架 {sx:0}，该 {dir:0}）⇒ 已翻回来 " +
                               $"scale={sp.Scale}");
                }
            }
        }
        catch { /* 纯表现 */ }
    }

    /// <summary>立绘下**所有** SpineSprite（按类名认；皮肤换姿态时会在 `NCreatureVisuals` 下另建好几只）。</summary>
    private static System.Collections.Generic.List<Node2D> AllSpines(Node? root)
    {
        var list = new System.Collections.Generic.List<Node2D>();
        try
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var child in root.GetChildren(false))
            {
                if (child is Node2D n2 && n2.GetClass() == "SpineSprite") list.Add(n2);
                if (child.GetChildCount() > 0) list.AddRange(AllSpines(child));
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>`node` 是不是 `ancestor` 的后代（含自身）。</summary>
    private static bool IsUnder(Node node, Node ancestor)
    {
        try
        {
            Node? n = node;
            int guard = 0;
            while (n != null && guard++ < 64)
            {
                if (ReferenceEquals(n, ancestor)) return true;
                n = n.GetParent();
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>
    /// ★★★ v0.2.1634：**上下颠倒校正**（第三方皮肤骨架自带负 Y 时）。
    /// 判据：从 `Body`（没有就 `Visuals`）的**全局矩阵**看竖向朝哪 —— `Transform2D.Y.Y &lt; 0`
    /// 说明整条链竖着翻了（负 Y 缩放，或者转了 180° 之后又被我们翻了 X）。
    /// 修法：把 `Body.Scale.Y`（没有 Body 时 `Visuals.Scale.Y`）取负 —— 只是翻符号、绝对值不变，
    /// 幂等（翻回来之后下一次就是正的，不会来回抖）。
    /// </summary>
    private static void FixUpsideDown(Node? visuals, Node? body, MonsterModel monster, bool log, float skelY = 1f)
    {
        try
        {
            var measure = (body as Node2D) ?? (visuals as Node2D);
            if (measure == null || !GodotObject.IsInstanceValid(measure)) return;
            var gt = measure.GetGlobalTransform();
            // ★ v0.2.1714：骨架自带负 Y 也要算进来（节点链是正的、骨架是负的 ⇒ 竖向仍然被翻）
            if (gt.Y.Y * skelY >= 0f) return;              // 竖向正常，不动

            var target = (body as Node2D) ?? (visuals as Node2D);
            if (target == null || !GodotObject.IsInstanceValid(target)) return;
            var s = target.Scale;
            if (Math.Abs(s.Y) < 0.0001f) return;
            target.Scale = new Vector2(s.X, -s.Y);
            if (log)
            {
                LogFacing(monster, $"上下颠倒校正（全局 Y={gt.Y.Y:0.##} × 骨架 {skelY:0} 为负 ⇒ 把 " +
                                   $"{(ReferenceEquals(target, body) ? "Body" : "Visuals")}.Y 翻回正）" +
                                   $"scale={target.Scale}");
            }
        }
        catch { /* 纯表现，出错不影响战斗 */ }
    }

    // ══════════════════════════════════════════════════════════════════════
    // ★ v0.2.1714：**骨架自带符号**读取 + 一次性链条诊断
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 读骨架**自己**的 X / Y 符号（根骨的世界缩放 —— 它把骨架数据里写死的镜像/翻转都算在内）。
    ///
    /// 为什么要读它：Node2D 的 `Scale` 与全局矩阵都看不见骨架数据里的符号，
    /// 而「观者 美化版」那套骨架恰恰是整体翻过的一份 ⇒ 只按节点符号算净朝向必然算反（背对玩家）。
    /// 读不到（没装 MegaSpine 绑定 / 没有 spine 节点）就返回 +1，老行为一个字节不变。
    /// </summary>
    // ★ v0.2.1716（玩家反馈 4 人联机 10~30 fps）：这一段每帧每只 Boss 要跑 1 次「找骨架」+ 4~6 次
    //   Godot 互操作调用。人多时乘以 Boss 数顺手就贵了 ⇒ **缓存**：同一个立绘/同一只 Body 且距今
    //   < 0.25 秒就直接用上次的符号（换形态骨架、换皮肤时 Body/Visuals 会变 ⇒ 立刻重读）。
    private struct SkelSignSlot
    {
        internal Node? Visuals;
        internal Node? Body;
        internal float X, Y;
        internal long Usec;
    }

    private static readonly SkelSignSlot[] _skelSigns = new SkelSignSlot[16];
    private static int _skelSignNext;

    private static void TrySkeletonScaleSigns(Node? body, Node? visuals, out float sx, out float sy)
    {
        sx = 1f;
        sy = 1f;
        try
        {
            long nowUsec = 0L;
            try { nowUsec = (long)Time.GetTicksUsec(); } catch { /* 忽略 */ }

            int slot = -1;
            for (int i = 0; i < _skelSigns.Length; i++)
            {
                if (ReferenceEquals(_skelSigns[i].Visuals, visuals) && ReferenceEquals(_skelSigns[i].Body, body))
                {
                    slot = i;
                    break;
                }
            }
            if (slot >= 0 && nowUsec - _skelSigns[slot].Usec < 250_000L)
            {
                sx = _skelSigns[slot].X;
                sy = _skelSigns[slot].Y;
                return;
            }
            if (slot < 0)
            {
                slot = _skelSignNext;
                _skelSignNext = (_skelSignNext + 1) % _skelSigns.Length;
            }
            _skelSigns[slot].Visuals = visuals;
            _skelSigns[slot].Body = body;
            _skelSigns[slot].X = 1f;
            _skelSigns[slot].Y = 1f;
            _skelSigns[slot].Usec = nowUsec;

            var sprite = SpineOf(body) ?? FindSpineSprite(visuals);
            if (sprite == null) return;
            var mega = new MegaSprite((Variant)(GodotObject)sprite);
            var skel = mega.GetSkeleton();
            var bound = skel?.BoundObject;
            if (bound == null) return;

            float x = 0f, y = 0f;
            bool got = false;

            // ① 根骨的世界缩放（含骨架自身的 scale）
            try
            {
                var bone = bound.Call("get_root_bone").AsGodotObject();
                if (bone != null)
                {
                    x = (float)bone.Call("get_world_scale_x").AsDouble();
                    y = (float)bone.Call("get_world_scale_y").AsDouble();
                    got = Math.Abs(x) > 0.0001f && Math.Abs(y) > 0.0001f;
                }
            }
            catch { /* 换下一种读法 */ }

            // ② 骨架自己的 scale_x / scale_y
            if (!got)
            {
                try
                {
                    x = (float)bound.Call("get_scale_x").AsDouble();
                    y = (float)bound.Call("get_scale_y").AsDouble();
                    got = Math.Abs(x) > 0.0001f && Math.Abs(y) > 0.0001f;
                }
                catch { /* 读不到就走老行为 */ }
            }

            if (!got) return;
            sx = x < 0f ? -1f : 1f;
            sy = y < 0f ? -1f : 1f;
            _skelSigns[slot].X = sx;
            _skelSigns[slot].Y = sy;
        }
        catch { /* 纯表现，读不到就 +1 */ }
    }

    /// <summary>每只 Boss 记一行完整链条（只在 `log=true` 那一趟）：下次「朝向还是不对」时一眼看出是哪一层的符号。</summary>
    private static readonly System.Collections.Generic.HashSet<ulong> _chainLogged = new();

    private static void LogChainOnce(MonsterModel monster, Node? visuals, Node? body,
                                     float dir, float visualSign, float skelX, float skelY)
    {
        try
        {
            ulong id = 0UL;
            try { id = monster.Creature?.CombatId ?? 0UL; } catch { /* 忽略 */ }
            if (id != 0UL && !_chainLogged.Add(id)) return;
            if (_chainLogged.Count > 128) _chainLogged.Clear();

            string G(Node? n, string label)
            {
                try
                {
                    if (n is not Node2D n2 || !GodotObject.IsInstanceValid(n2)) return $"{label}=<无>";
                    var gt = n2.GetGlobalTransform();
                    return $"{label}.scale={n2.Scale} {label}.global=(X {gt.X.X:0.###}, Y {gt.Y.Y:0.###})";
                }
                catch { return $"{label}=<读不到>"; }
            }

            var spine = SpineOf(body) ?? FindSpineSprite(visuals);
            string key = "?";
            try { key = (monster as CharBossMonster)?.Def?.Key ?? monster.GetType().Name; } catch { /* 忽略 */ }
            Logger.Log($"[CharBoss] 立绘朝向链条诊断：{key} 该朝={dir:0}、Visuals 符号={visualSign:0}、" +
                       $"骨架自带 X={skelX:0}/Y={skelY:0}、本例立绘下骨架数={CountSpines(visuals)}；" +
                       $"{G(visuals, "Visuals")}；{G(body, "Body")}；" +
                       $"{(spine == null ? "spine 节点=<没找到>" : "用来读符号的骨架=" + spine.Name + " " + G(spine, "SpineSprite"))}");
        }
        catch { /* 纯诊断 */ }
    }

    /// <summary>
    /// 从**当前 Body 那一支**找骨架：Body 自己就是 SpineSprite（原版多数立绘）就取它；
    /// 否则取它下面的第一只 SpineSprite（第三方皮肤新建的形态骨架也可能被挂在 Body 上）。
    /// 找不到返回 null ⇒ 调用方再退回整棵 `Visuals` 去找。
    /// </summary>
    private static Node2D? SpineOf(Node? body)
    {
        try
        {
            if (body == null || !GodotObject.IsInstanceValid(body)) return null;
            if (body is Node2D b2 && b2.GetClass() == "SpineSprite") return b2;
            return FindSpineSprite(body);
        }
        catch { return null; }
    }

    /// <summary>立绘下面一共几只 SpineSprite（形态皮肤会另建好几只：原版那只 + 它自己的骨架池）。</summary>
    private static int CountSpines(Node? root)
    {
        try
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return 0;
            int n = 0;
            foreach (var child in root.GetChildren(false))
            {
                if (child is Node2D n2 && n2.GetClass() == "SpineSprite") n++;
                if (child.GetChildCount() > 0) n += CountSpines(child);
            }
            return n;
        }
        catch { return 0; }
    }

    /// <summary>按**类名**找立绘里的 SpineSprite（跟 `BossThirdPartySkinCompat` 同一套判据）。</summary>
    private static Node2D? FindSpineSprite(Node? root)
    {
        try
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return null;
            foreach (var child in root.GetChildren(false))
            {
                if (child is Node2D n2 && n2.GetClass() == "SpineSprite") return n2;
            }
            foreach (var child in root.GetChildren(false))
            {
                if (child.GetChildCount() > 0)
                {
                    var deep = FindSpineSprite(child);
                    if (deep != null) return deep;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>朝向日志：每只 Boss（按 combatId）最多 3 行 —— 皮肤 mod 每帧改朝向也不会刷屏。</summary>
    private static readonly System.Collections.Generic.Dictionary<ulong, int> _facingLogs = new();

    private static void LogFacing(MonsterModel monster, string what)
    {
        ulong id = 0UL;
        try { id = monster.Creature?.CombatId ?? 0UL; } catch { /* 忽略 */ }
        LogFacingBy(id, $"[CharBoss] 立绘已水平镜像（面向玩家）{what}");
    }

    private static void LogFacingBy(ulong id, string line)
    {
        try
        {
            if (_facingLogs.Count > 64) _facingLogs.Clear();
            _facingLogs.TryGetValue(id, out int n);
            if (n >= 3) return;
            _facingLogs[id] = n + 1;
            Logger.Log(line);
        }
        catch { /* 日志失败不影响画面 */ }
    }
}
