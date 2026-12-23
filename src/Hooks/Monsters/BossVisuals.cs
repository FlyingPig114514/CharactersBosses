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
            if (body != null)
            {
                float cur = body.Scale.X < 0f ? -1f : 1f;
                float want = dir * visualSign;
                if (Math.Abs(cur - want) > 0.001f)
                {
                    float abs = Math.Abs(body.Scale.X);
                    body.Scale = new Vector2(want * (abs > 0.0001f ? abs : 1f), body.Scale.Y);
                    if (log)
                    {
                        LogFacing(monster, $"via Body（净朝向 {dir:0} = visual {visualSign:0} × body {want:0}）scale={body.Scale}");
                    }
                }
                return;
            }

            // 退路：角色场景里若没有 %Body，就翻 Visuals 本身（可能被下次缩放覆盖，每回合/每帧会重试）
            if (Math.Abs(visualSign - dir) > 0.001f)
            {
                float abs = Math.Abs(visuals.Scale.X);
                visuals.Scale = new Vector2(dir * (abs > 0.0001f ? abs : 1f), visuals.Scale.Y);
                if (log) LogFacing(monster, $"via Visuals（没有 Body 节点时走这条）scale={visuals.Scale}");
            }
        }
        catch (Exception e)
        {
            LogFacingBy(0UL, "[CharBoss] 立绘镜像失败: " + e.Message);
        }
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
