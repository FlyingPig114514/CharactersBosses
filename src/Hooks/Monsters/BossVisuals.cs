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
        // ★ v0.2.1735：Body 这一帧刚被翻 ⇒ 它的后代本帧先不动（下一帧按翻完之后的全局符号再判），避免父子互翻。
        bool bodyFlippedNow = false;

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
                // ★★★ v0.2.1725（实机：「装观者形态皮肤后，一进**平静 / 神格**还是背对玩家」）：
                //   以前这里看的是 `body.Scale.X` 的符号 —— 可那套皮肤的 Rig 是 **旋转 180° + 负 Y**
                //   （日志：`「YUWatcherRig2」sx=-1.05 … 全局X=+0.84 / Y=-0.84`），
                //   此时「自己的 Scale.X 是负的」并不等于「画面上朝左」（180° 旋转会把符号再翻一次）。
                //   改成看**全局矩阵**的 X 符号（`GetGlobalTransform().X.X`，旋转/父级缩放都算进去了），
                //   再乘骨架自带符号，才是真正的「画面朝哪」。
                float gx = 1f;
                // ★★★ v0.2.1739（观者皮肤「3 阶段 + 愤怒」稳定背对，玩家日志实证）：
                //   **判据改用「自己的 `Scale.X` 符号」**，不再看全局矩阵。
                //   皮肤 `YUWatcherForms.FacingScale` 自己就是这套语义（反编译）：
                //     `Transfer(targetScale, sourceX)` = 把 sourceX 的符号盖到 targetScale.X 上；
                //     `CurrentX()` 返回 +1（朝右）/ −1（朝左）⇒ **符号就是朝向**，与父链无关。
                //   失败那一刻的日志：`YUWatcherRig3 sx=1.05 全局X=-0.84`（自己的符号是**正** = 朝右 = 背对），
                //   可我按全局矩阵算出来是 −1 ⇒ 判成「已经对了」不动手；正常状态是 `sx=-1.05`。
                //   父链（`Watcher` 容器）在两种状态下符号不同（一种全局 +0.84 / 一种 −0.84），
                //   所以**全局矩阵不能当判据**。
                gx = body.Scale.X < 0f ? -1f : 1f;
                if (Math.Abs(gx * skelX - dir) > 0.001f)
                {
                    var st = body.Scale;
                    body.Scale = new Vector2(-st.X, st.Y);
                    bodyFlippedNow = true;
                    if (log)
                    {
                        LogFacing(monster, $"via Body（净朝向 {gx * skelX:0} → {dir:0}；" +
                                           $"全局X {gx:0} × 骨架 {skelX:0}，visual 符号 {visualSign:0}）scale={body.Scale}");
                    }
                }
                if (log) LogChainOnce(monster, visuals, body, dir, visualSign, skelX, skelY);
                // ★★★ v0.2.1723（玩家：「昨天那个观者皮肤还会根据观者姿态切换皮肤，**观者一进姿态就又背对玩家了**」）：
                //   「观者形态与受伤外观」每次**换姿态**都会**另建/换用一只 SpineSprite**（`RigPool` 的
                //   `YUWatcherRig<n>`，挂在 `NCreatureVisuals` 下）—— 它不一定就是 `Visuals.Body` 那只，
                //   也不一定在 Body 之下 ⇒ 只翻 Body 会漏掉正在显示的那一只。
                //   这里把**立绘下所有 SpineSprite**逐个按同一判据（净朝向 = 全局 X 符号 × 骨架自带 X 符号
                //   必须等于 dir）纠一遍；已经对的节点一格都不动。
                FixExtraSpines(visuals, body, dir, monster, log, bodyFlippedNow);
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

    /// <summary>「立绘骨架表」专用计数（v0.2.1737，和翻转日志分开，战斗中途换姿态也能打到表）。</summary>
    private static int _spineTableLogs;

    private static string _lastSpineSig = string.Empty;

    /// <summary>
    /// ★★★ v0.2.1724（实机抓到的骨架表见 docs/plans 与提交信息）：
    /// 「观者形态与受伤外观」换姿态时另建的 `YUWatcherRig*` 是 **旋转 180° + 负 Y** 的（不是单纯翻 X）：
    /// <code>
    /// 「Visuals」(Body)   sx=-1.05 全局X=-0.84 / Y=+0.84  ← 正常（朝左）
    /// 「YUWatcherRig2」   sx=-1.05 全局X=+0.84 / Y=-0.84  ← 横向是**正的**（背对玩家）
    /// </code>
    /// ⇒ 判据必须用**全局矩阵的 X/Y 符号 × 骨架自带符号**（不能用「有没有负号」猜），而且
    /// **只对本帧真的可见的那一只动手**（隐藏的骨架等它显示出来再管）＋
    /// **本帧翻过的节点，它的后代本帧不动**（否则父子互相影响 ⇒ 1723 那样同一秒翻两次、来回抖）。
    ///
    /// 竖向同理：`全局 Y 符号 × 骨架自带 Y 符号` 为负才是真的上下颠倒 —— 但那套皮肤的 Rig
    /// 自带负 Y（骨架美术是倒着画的），所以这里翻的是 **Rig 自己的 Scale.Y**，不去碰 Body.Y。
    /// </summary>
    private static void FixExtraSpines(Node? visuals, Node? body, float dir, MonsterModel monster, bool log,
                                       bool bodyFlippedNow = false)
    {
        try
        {
            var spines = AllSpines(visuals);
            if (spines.Count == 0) return;

            string key = "?";
            try { key = (monster as CharBossMonster)?.Def?.Key ?? monster.GetType().Name; } catch { /* 忽略 */ }

            // ① 诊断：骨架表真的变了才打一行（换姿态另建/换用骨架、符号变了、显隐变了），最多 12 行
            var sig = new System.Text.StringBuilder();
            foreach (var sp in spines)
            {
                if (sp == null || !GodotObject.IsInstanceValid(sp)) continue;
                sig.Append(sp.Name).Append(sp.Scale.X < 0 ? '-' : '+').Append(sp.Visible ? 'v' : 'h').Append('|');
            }
            string s = sig.ToString();
            if (s != _lastSpineSig)
            {
                _lastSpineSig = s;
                if (_spineTableLogs++ < 20)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append($"[CharBoss] 立绘骨架表（{key}，该朝 {dir:0}，共 {spines.Count} 只）:");
                    foreach (var sp in spines)
                    {
                        if (sp == null || !GodotObject.IsInstanceValid(sp)) continue;
                        var gt0 = sp.GetGlobalTransform();
                        var parent = sp.GetParent() as Node2D;
                        // ⚠ 这张表里平时**不读骨架符号**（每只骨架 4~6 次 Godot 互操作，12 只就是一次 10ms 的尖峰，
                        //   实机 慢帧拆解 里出现过 `立绘朝向10.6`）⇒ 只打节点数据，够定位了。
                        // ★ v0.2.1737：前 16 次（表变了才打，很稀有）把**骨架自带符号**也带上 ——
                        //   判断「背对」是靠 `全局X符号 × 骨架自带X符号`，看不到骨架符号就没法定案。
                        if (_spineTableLogs <= 16)
                        {
                            float dsx = 1f, dsy = 1f;
                            TrySkeletonScaleSigns(sp, visuals, out dsx, out dsy);
                            sb.Append($" 骨架{dsx:0}/{dsy:0}");
                        }
                        sb.Append($" 「{sp.Name}」sx={sp.Scale.X:0.###} 父={(parent == null ? "?" : parent.Name.ToString())}");
                        if (parent != null) sb.Append($"({parent.Scale.X:0.###})");
                        sb.Append($" 全局X={gt0.X.X:0.##}/Y={gt0.Y.Y:0.##} {(sp.Visible ? "可见" : "隐藏")}");
                        if (ReferenceEquals(sp, body)) sb.Append(" ←Body");
                        else if (body != null && IsUnder(sp, body)) sb.Append(" ←Body下");
                    }
                    Logger.Log(sb.ToString());
                }
            }

            // ② 纠正：只动「本帧可见的」额外骨架
            // ★★★ v0.2.1735（玩家反馈 2026-12-29，截图：装「观者形态与受伤外观」时**三阶段无姿态**又背对玩家）：
            //   以前这里把「在 `Body` 之下的骨架」整支跳过（`IsUnder(sp, body)` ⇒ continue，注释写
            //   「Body 那一支由 Body 的逻辑负责」）—— 可 Body 那条只翻 **Body 自己的 `Scale.X`**，
            //   对「自带的骨架数据本身就是反的」子骨架毫无办法：父节点翻对了，子节点照样反着画。
            //   现在**不按父子关系跳过**，所有可见骨架都用同一把尺子（净朝向 = 全局 X × 骨架自带 X 必须 = dir）；
            //   防抖仍靠下面那条「父节点本帧刚被翻 ⇒ 它的后代下一帧再算」。
            //   ⚠ 这条对没装皮肤的 Boss 是空操作（它们只有 Body 那一只骨架，第 230 行就 continue 了）。
            var flipped = new System.Collections.Generic.List<Node2D>();
            // ★ v0.2.1735：Body 本帧刚被翻 ⇒ 先把 Body 也算进「本帧翻过」的集合里，
            //   它的后代这一帧就不动（下一帧再按翻完后的全局符号判），免得父子互翻。
            if (bodyFlippedNow && body is Node2D body2d) flipped.Add(body2d);
            foreach (var sp in spines)
            {
                if (sp == null || !GodotObject.IsInstanceValid(sp)) continue;
                if (ReferenceEquals(sp, body)) continue;              // Body 自己由上面那段负责
                if (!sp.Visible) continue;                            // 隐藏的骨架等它显示出来再管
                if (Math.Abs(sp.Scale.X) < 0.0001f || Math.Abs(sp.Scale.Y) < 0.0001f) continue;
                // ★ v0.2.1738（实机日志：`EyeSprite` 父=EyeAnchor / `EyeSprite` 父=YUWatcherStaffEyeAnchor
                //   都挂在别的骨架底下）：只纠**顶层骨架**（自己那一支里最外面那只 SpineSprite）。
                //   眼睛 / 法杖眼这类「骨架里的小零件」不是整套立绘，按同一把尺子翻它们只会把配件翻歪。
                if (HasSpineAncestor(sp, visuals)) continue;

                bool underFlipped = false;
                foreach (var f in flipped) if (IsUnder(sp, f)) { underFlipped = true; break; }
                if (underFlipped) continue;                           // 父节点本帧刚被翻 ⇒ 它下一帧再算

                var gt = sp.GetGlobalTransform();
                // ★ v0.2.1739：横向判据同样改用**自己的 `Scale.X` 符号**（皮肤那套 `FacingScale`
                //   就是「符号即朝向」，父链符号在两种状态下会变 ⇒ 全局矩阵不能当判据）。
                float gx = sp.Scale.X < 0f ? -1f : 1f;
                float gy = gt.Y.Y < 0f ? -1f : 1f;
                float skx = 1f, sky = 1f;
                TrySkeletonScaleSigns(sp, visuals, out skx, out sky);

                bool did = false;
                if (Math.Abs(gx * skx - dir) > 0.001f)
                {
                    var st = sp.Scale;
                    sp.Scale = new Vector2(-st.X, st.Y);
                    did = true;
                    if (_extraFlipLogs++ < 24)
                    {
                        Logger.Log($"[CharBoss] 立绘朝向：{key} 的额外骨架「{sp.Name}」横向不对" +
                                   $"（净 {gx * skx:0} = 全局X {gx:0} × 骨架 {skx:0}，该 {dir:0}）⇒ 翻 X");
                    }
                }
                if (gy * sky < 0f)
                {
                    var st = sp.Scale;
                    sp.Scale = new Vector2(st.X, -st.Y);
                    did = true;
                    if (_extraFlipLogs++ < 24)
                    {
                        Logger.Log($"[CharBoss] 立绘朝向：{key} 的额外骨架「{sp.Name}」上下颠倒" +
                                   $"（净 {gy * sky:0} = 全局Y {gy:0} × 骨架 {sky:0}）⇒ 翻 Y");
                    }
                }
                if (did) flipped.Add(sp);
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

    /// <summary>
    /// ★ v0.2.1738：`spine` 上面（到 `visuals` 为止）还有没有别的 SpineSprite ——
    /// 有就说明它只是**套装立绘里的配件**（眼睛 `EyeSprite` 挂在 `EyeAnchor` / `YUWatcherStaffEyeAnchor` 下那种），
    /// 不该按「整套立绘的朝向」去翻。
    /// </summary>
    private static bool HasSpineAncestor(Node spine, Node? visuals)
    {
        try
        {
            Node? n = spine.GetParent();
            int guard = 0;
            while (n != null && guard++ < 64)
            {
                if (n.GetClass() == "SpineSprite") return true;
                if (visuals != null && ReferenceEquals(n, visuals)) break;
                n = n.GetParent();
            }
        }
        catch { /* 忽略 */ }
        return false;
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
    /// <summary>竖向翻着的连续帧数（`combatId` → 计数）。见 <see cref="FixUpsideDown"/> 的 v0.2.1724 说明。</summary>
    private static readonly System.Collections.Generic.Dictionary<ulong, int> _upsideDownFrames = new();

    private static void FixUpsideDown(Node? visuals, Node? body, MonsterModel monster, bool log, float skelY = 1f)
    {
        try
        {
            var measure = (body as Node2D) ?? (visuals as Node2D);
            if (measure == null || !GodotObject.IsInstanceValid(measure)) return;
            var gt = measure.GetGlobalTransform();

            // ★ v0.2.1724：「观者形态与受伤外观」换姿态时会**短暂把节点转 180°**（日志实证：
            //   `Visuals sx=-1.05 父=Watcher(1) 全局X=0.84/Y=-0.84` 一闪而过）——以前我们当场就去翻 Body.Y，
            //   结果那一下翻留在节点上，等皮肤转回去就变成「上下颠倒 + 朝向也不对」。
            //   现在要求**连续 12 帧**都还是翻着的才动手（真的倒着才会持续；转眼就好的不动）。
            ulong id = 0UL;
            try
            {
                id = monster.Creature?.CombatId
                     ?? (ulong)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(monster);
            }
            catch { /* 忽略 */ }
            bool verticalBad = gt.Y.Y * skelY < 0f;
            if (!verticalBad)
            {
                _upsideDownFrames.Remove(id);
                return;
            }
            if (_upsideDownFrames.Count > 64) _upsideDownFrames.Clear();
            _upsideDownFrames.TryGetValue(id, out int badFrames);
            badFrames++;
            _upsideDownFrames[id] = badFrames;
            // ★★★ v0.2.1725（用户：「好了，但是切姿态时会倒立 0.5s」）：
            //   之前这里等 60 帧（约 1 秒）才动手 ⇒ 那段时间整只立绘是**倒着的**（皮肤换姿态时把节点转了 180°）。
            //   现在**当帧就纠**：`全局 Y 符号 × 骨架自带符号` 为负就立刻翻它的 `Scale.Y` ——
            //   转 180° = X、Y 各翻一次，我们两轴各纠一次，正好把它那 180° 抵消掉。
            //   （1723 那版的抖动是「逐只骨架各自乱翻」，与此无关；这里只有 Body 一支，且每帧幂等。）
            if (badFrames < 1) return;
            _upsideDownFrames.Remove(id);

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
