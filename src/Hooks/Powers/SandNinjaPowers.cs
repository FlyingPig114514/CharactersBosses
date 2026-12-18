using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.Powers;

/// <summary>
/// 砂忍（第三幕 3 号，`NINJA_SAND`）的专属特殊效果「**sabi**」（v0.2.1406，native port 阶段 F）。
///
/// 作者（虚空大队友 `CharBossesSand` v0.1.13）原话：
/// 「当玩家使用攻击牌未对蕾忍造成伤害时，随机获得 1 种负面状态；
///   当玩家的攻击牌对蕾忍造成伤害时，蕾忍失去 1 层沙壁。」
///
/// 口径（照作者 `SandSabiPower`）：
/// <list type="bullet">
///   <item>只看**玩家的攻击牌**（`CardType.Attack`，且出牌者是真人玩家）；</item>
///   <item>**整张牌**打完比一次血量：没掉血 ⇒ 玩家随机吃 1 层负面；
///         掉血 ⇒ 蕾忍失去 1 层**沙壁**（`LexNinja2` 的 `SandWall`，我们自己不维护这份账）；</item>
///   <item>多段攻击按一张牌算一次（`BeforeCardPlayed` 记血量 / `AfterCardPlayed` 比血量）。</item>
/// </list>
///
/// 为什么这颗 Power 能看见玩家出牌：原版 `Hook.BeforeCardPlayed` / `AfterCardPlayed` 广播给
/// `CombatState.IterateHookListeners()`（每个生物的 `Powers` 都算在内，Boss 在 `_enemies` 里）——
/// 和「愤怒战」的 `IroncladRagePower`、「袖里乾坤」的 `SleeveTrickPower` 走的是同一条路。
/// </summary>
public sealed class SandSabiPower : PowerModel
{
    /// <summary>这一张牌开打前，蕾忍的血量（-1 = 不是玩家的攻击牌，不跟踪）。</summary>
    private int _hpBefore = -1;

    private static int _logs;

    /// <summary>
    /// 负面池（作者 v0.1.13 的原表 12 项，全部是**原版** Power）。
    ///
    /// ⚠ 按**短类名**运行期解析（`NinjaTypes.Any`）：0.111 里没有 `YouAreMinePower`
    /// （0.113/0.115 才有）⇒ 编译期写 `typeof` 会让 111 那份构建炸掉。解析不到的那一项就跳过。
    /// </summary>
    private static readonly (string TypeName, string Zh)[] Debuffs =
    {
        ("WeakPower", "虚弱"),
        ("FrailPower", "脆弱"),
        ("VulnerablePower", "易伤"),
        ("TaintedPower", "污染"),
        ("ConstrictPower", "紧缠"),
        ("NoDrawPower", "不可抽牌"),
        ("NoBlockPower", "不可格挡"),
        ("DebilitatePower", "摧残"),
        ("DoomPower", "灾厄"),
        ("NeurosurgePower", "精神过载"),
        ("YouAreMinePower", "你是我的了"),
        ("DisintegrationPower", "瓦解"),
    };

    /// <summary>负面池里**这个版本真能解析到**的那些（按短类名，缓存）。</summary>
    private static Type?[]? _debuffTypes;

    private static Type?[] DebuffTypes()
    {
        if (_debuffTypes != null) return _debuffTypes;
        var list = new List<Type>();
        foreach (var (typeName, _) in Debuffs)
        {
            try
            {
                var t = NinjaTypes.Any(typeName);
                if (t != null) list.Add(t);
            }
            catch { /* 这一项跳过 */ }
        }
        _debuffTypes = list.ToArray();
        return _debuffTypes;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 60) return;
            Logger.Log("[CharBoss] 砂忍 sabi：" + message);
        }
        catch { /* 忽略 */ }
    }

    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        try
        {
            _hpBefore = -1;
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return Task.CompletedTask;
            var card = cardPlay?.Card;
            if (card == null || card.Type != CardType.Attack) return Task.CompletedTask;
            // 只认**真人玩家**打出的攻击牌（她自己的牌不算；影子玩家的 Creature.Monster 不是 null）
            if (!NinjaShared.IsHuman(cardPlay!.Player)) return Task.CompletedTask;
            _hpBefore = owner.CurrentHp;
        }
        catch (Exception e)
        {
            Log("记录失败: " + e.Message);
            _hpBefore = -1;
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        int before = _hpBefore;
        _hpBefore = -1;
        if (before < 0) return;
        try
        {
            var owner = Owner;
            if (owner == null || !owner.IsAlive) return;
            var player = cardPlay?.Player;
            var target = player?.Creature;
            if (target == null) return;

            bool damaged = owner.CurrentHp < before;
            if (damaged)
            {
                // 打穿了 ⇒ 蕾忍失去 1 层沙壁（`SandWall` 是蕾忍模组的 Power，我们运行期按名施放）
                int amount = SandWallAmount(owner);
                if (amount <= 0) { Log("打穿了，但沙壁已经是 0 层"); return; }
                var wall = NinjaTypes.T("SandWall");
                if (wall == null) { NinjaTypes.NoteMissing("Power SandWall（沙壁）"); return; }
                NinjaShared.ApplyPower(wall, owner, -1m);
                Log($"攻击打穿（{before} → {owner.CurrentHp}）⇒ 沙壁 {amount} → {SandWallAmount(owner)}");
                return;
            }

            // 没打穿 ⇒ 玩家随机吃 1 层负面
            var pool = DebuffTypes();
            if (pool.Length == 0) { Log("负面池是空的（原版 Power 一个都没解析到）"); return; }
            int pick = Random.Shared.Next(pool.Length);
            NinjaShared.ApplyPower(pool[pick], target, 1m);
            string debuffName = "?";
            for (int i = 0; i < Debuffs.Length; i++)
            {
                if (Debuffs[i].TypeName == pool[pick].Name) { debuffName = Debuffs[i].Zh; break; }
            }
            string cardEntry = "?";
            try { cardEntry = cardPlay?.Card?.Id.Entry ?? "?"; } catch { /* 用问号 */ }
            Log($"攻击没打穿（{cardEntry}）⇒ {target.Name} 获得 1 层{debuffName}");
        }
        catch (Exception e)
        {
            Log("结算失败: " + e.Message);
        }
        await Task.CompletedTask;
    }

    /// <summary>蕾忍身上现在的沙壁层数（拿不到按 0）。</summary>
    internal static int SandWallAmount(Creature? creature)
    {
        try
        {
            if (creature == null) return 0;
            foreach (var p in creature.Powers)
            {
                if (p == null) continue;
                if (p.GetType().Name != "SandWall") continue;
                return (int)Math.Round((double)p.Amount);
            }
        }
        catch { /* 忽略 */ }
        return 0;
    }
}
