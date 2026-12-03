using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using CharacterBosses.Monsters;

namespace CharacterBosses.Compat;

/// <summary>
/// 兼容补丁：修「穷仔的尖塔搭子」（<c>AiTeammate</c>）把我们的 Boss **当成队伍成员**、导致
/// 它的血条平时隐藏、只有鼠标悬停才出现。
///
/// ## 现象（用户 2026-12-03 截图 + 描述）
/// 「敌方 boss 似乎会被判定成一种玩家，导致鼠标移到 boss 身上再移走血条就隐藏了，
///   想要看就必须把鼠标一直放在 boss 身上。」
///
/// ## 根因（反编译 AiTeammate 0.2.8 的 `CommanderCreatureDisplay.Refresh` 实证）
/// <code>
/// Player val = entity.Player ?? entity.PetOwner;      // ← 我们的 Boss：影子 Player ⇒ 非 null
/// bool flag = val != null &amp;&amp; !LocalContext.IsMe(val); // ← 我们这只：不是本机玩家 ⇒ true
/// if (val != null &amp;&amp; Remote.Invoke(current) != flag)
///     Remote.Invoke(current) = flag;                  // ← Remote = NCreature._isRemotePlayerOrPet
/// </code>
/// 而原版 <c>NCreature</c> 拿这个标志决定血条怎么显示：
/// <code>
/// // _Ready：Entity.IsPlayer &amp;&amp; !LocalContext.IsMe(Entity) ⇒ 立刻隐藏血条
/// // 悬停进入：if (_isRemotePlayerOrPet) { _stateDisplay.AnimateIn(FromHidden); … }
/// // 悬停离开：if (_isRemotePlayerOrPet) { _stateDisplay.AnimateOut(); HideNameplate(); }
/// </code>
/// 我们的 Boss 在 <c>NCreature._Ready</c> 那一刻 <c>Entity.Player</c> 还是 null（影子玩家是
/// `AfterAddedToRoom` 才绑的，见 <see cref="Patches.SkinReadyPatchReplay"/> 的注释）⇒ 原版当时算出
/// `_isRemotePlayerOrPet = false`、血条正常显示。可是 AiTeammate 之后每秒（战斗状态变化时）重算一次，
/// 把我们这只改成了 **true** ⇒ 从此血条变成「只有悬停才看得见」的远端玩家样式。
///
/// ## 做法
/// 每帧（由 <c>BossFrameTick</c> 调）检一次：**只对我们的 Boss 节点**，如果这个标志被改成了 true，
/// 就把它改回 false，并把已经被隐藏掉的血条（`_stateDisplay`）重新显示出来（`AnimateInSimple()`）。
///
/// 三点保守设计：
///   · **只在装了 AiTeammate 时动作**（没装时那个标志本来就是 false，原版行为一个字节都不动）；
///   · 尊重玩家的「隐藏血条」调试开关（`NCombatUi.IsDebugHidingHpBar`）与她已阵亡的状态；
///   · 只有在我们**刚刚把标志改回来**的那一次才去补显示血条，绝不和别的逻辑抢显隐。
/// </summary>
internal static class AiTeammateBossHpBarCompat
{
    private const string TeammateAssembly = "AiTeammate";

    private static bool _resolved;
    private static bool _teammatePresent;

    private static FieldInfo? _fRemote;          // NCreature._isRemotePlayerOrPet
    private static FieldInfo? _fStateDisplay;    // NCreature._stateDisplay
    private static MethodInfo? _mAnimateInSimple;

    private static int _logs;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;

        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(a.GetName().Name, TeammateAssembly, StringComparison.OrdinalIgnoreCase)) continue;
                _teammatePresent = true;
                break;
            }
        }
        catch { _teammatePresent = false; }

        if (!_teammatePresent) return;

        try
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            _fRemote = typeof(NCreature).GetField("_isRemotePlayerOrPet", F);
            _fStateDisplay = typeof(NCreature).GetField("_stateDisplay", F);
            _mAnimateInSimple = typeof(NCreatureStateDisplay).GetMethod("AnimateInSimple",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

            Logger.Log($"[CharBoss] 搭子血量栏兼容：已就绪（`_isRemotePlayerOrPet`={Yes(_fRemote)}、" +
                       $"`_stateDisplay`={Yes(_fStateDisplay)}、`AnimateInSimple`={Yes(_mAnimateInSimple)}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 搭子血量栏兼容：解析成员失败（不介入）: " + e.Message);
            _teammatePresent = false;
        }
    }

    private static string Yes(object? o) => o == null ? "找不到" : "OK";

    /// <summary>每帧对这一只 Boss 纠正一次（幂等、开销只有两次反射读 + 一个 bool 判断）。</summary>
    internal static void Enforce(CharBossMonster? boss)
    {
        try
        {
            Resolve();
            if (!_teammatePresent) return;
            if (boss?.Creature == null || !boss.Creature.IsAlive || boss.Creature.IsDead) return;

            // 玩家自己按了「隐藏血条」调试键 ⇒ 一律不动
            try { if (NCombatUi.IsDebugHidingHpBar) return; } catch { /* 忽略 */ }

            var room = NCombatRoom.Instance;
            var node = room?.GetCreatureNode(boss.Creature) as NCreature;
            if (node == null || !GodotObject.IsInstanceValid(node)) return;

            if (_fRemote?.GetValue(node) is not bool remote || !remote) return;   // 没被改过 ⇒ 不插手

            // 就是这里：AiTeammate 把「IsPlayer 但不是本机玩家」的生物（= 我们的影子玩家）
            // 重新标成了远端玩家/宠物 ⇒ 原版从此只在悬停时显示血条。改回去。
            _fRemote.SetValue(node, false);

            // 血条可能已经被上一次「悬停离开」用 AnimateOut 隐藏了 ⇒ 补一次显示
            if (_fStateDisplay?.GetValue(node) is NCreatureStateDisplay display &&
                GodotObject.IsInstanceValid(display))
            {
                try
                {
                    if (!display.Visible)
                    {
                        if (_mAnimateInSimple != null) _mAnimateInSimple.Invoke(display, null);
                        else { display.Visible = true; display.Modulate = Colors.White; }
                    }
                }
                catch { /* 纯表现 */ }
            }

            if (_logs++ < 8)
            {
                Logger.Log($"[CharBoss] 搭子血量栏兼容：{boss.SafeEntryName()} 被 AiTeammate 标成了" +
                           "「远端玩家/宠物」⇒ 已改回普通敌人（血条不再只在悬停时出现）");
            }
        }
        catch { /* 兼容补丁绝不影响本体 */ }
    }

    /// <summary>战斗结束/换局：清掉日志计数（成员解析保留，不用重来）。</summary>
    internal static void ResetForNewFight()
    {
        try { _logs = 0; } catch { /* 忽略 */ }
    }
}
