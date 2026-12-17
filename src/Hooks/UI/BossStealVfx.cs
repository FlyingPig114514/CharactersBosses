using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using CharacterBosses.Core;
using CharacterBosses.Monsters;

namespace CharacterBosses.UI;

/// <summary>
/// **手忍「得到所有手」拿牌时的演出**（用户 2026-12-17：
/// 「被他拿走卡牌时应该有一个动画（参考塔1铜质机械人偶的铜球，卡牌会从牌堆中飞出来展示一下，然后再被拿走）」）。
///
/// 做法（纯展示，不碰任何牌堆数据）：
/// <list type="number">
///   <item>用原版卡牌节点（<see cref="BossHandCard.BuildCell"/>，和 <see cref="BossCardShowcase"/> 同一套）造一张卡面；</item>
///   <item>从**玩家的抽牌堆按钮**位置飞出来（找不到按钮就退回屏幕右下角），0.35 秒补间到**她立绘上方**；</item>
///   <item>停 ~0.9 秒让玩家看清是哪张；</item>
///   <item>淡出 + 缩小（表示被拿走），然后释放节点。</item>
/// </list>
/// 触发点：给附属的 <c>HandNinjaMechanic.StealOneAsync</c> 挂**后置**（异步方法的后置拿到的是返回的 Task ⇒
/// 我们接一个 continuation，等它真的拿完再读 <c>NinjaBossState.Stolen</c> 的最后一张）。
/// </summary>
internal static class BossStealVfx
{
    private static int _logs;
    private static readonly List<string> Recent = new();

    /// <summary>给附属的 `HandNinjaMechanic.StealOneAsync` 挂后置（必须在附属程序集加载之后）。</summary>
    internal static void Install(Assembly ninjaAsm)
    {
        try
        {
            var type = ninjaAsm.GetType("CharBossesNinja.HandNinjaMechanic", throwOnError: false);
            var target = type?.GetMethod("StealOneAsync", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (target == null)
            {
                Logger.Log("[CharBoss] 手忍拿牌动画：找不到 HandNinjaMechanic.StealOneAsync ⇒ 不播演出（不影响拿牌本身）");
                return;
            }
            var postfix = typeof(BossStealVfx).GetMethod(nameof(Postfix), BindingFlags.Static | BindingFlags.NonPublic);
            new Harmony(ModEntry.ModId).Patch(target, postfix: new HarmonyMethod(postfix));
            Logger.Log("[CharBoss] 手忍拿牌动画：已挂上（StealOneAsync 后置）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍拿牌动画：安装失败 " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>异步方法的 Harmony 后置：`__result` 是那个 Task，接 continuation 等它跑完。</summary>
    private static void Postfix(CharBossMonster __0, object? __1, Task? __result)
    {
        try
        {
            var boss = __0;
            var state = __1;
            if (boss == null || state == null) return;
            if (__result == null)
            {
                PlayLatest(boss, state);
                return;
            }
            _ = __result.ContinueWith(_ => PlayLatest(boss, state),
                TaskContinuationOptions.ExecuteSynchronously);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍拿牌动画：后置失败 " + e.Message);
        }
    }

    /// <summary>读 `NinjaBossState.Stolen` 的最后一张并播演出。</summary>
    private static void PlayLatest(CharBossMonster boss, object state)
    {
        try
        {
            var field = state.GetType().GetField("Stolen", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field?.GetValue(state) is not IEnumerable list) return;
            CardModel? last = null;
            foreach (var item in list)
            {
                if (item is CardModel c) last = c;
            }
            if (last == null) return;
            string entry = string.Empty;
            try { entry = last.Id.Entry; } catch { entry = "?"; }
            if (Recent.Count > 0 && Recent[^1] == entry) return;    // 同一张连着触发时不重复播
            Recent.Add(entry);
            if (Recent.Count > 8) Recent.RemoveAt(0);
            Play(boss, last, entry);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍拿牌动画：取牌失败 " + e.Message);
        }
    }

    /// <summary>★ v0.2.1385：native 化的手忍（`LexHandNinjaMechanics`）偷完牌直接调这一下（和附属那只共用同一套演出）。</summary>
    internal static void PlayFor(CharBossMonster boss, CardModel card)
    {
        try
        {
            if (boss == null || card == null) return;
            string entry = string.Empty;
            try { entry = card.Id.Entry; } catch { entry = "?"; }
            if (Recent.Count > 0 && Recent[^1] == entry) return;
            Recent.Add(entry);
            if (Recent.Count > 8) Recent.RemoveAt(0);
            Play(boss, card, entry);
        }
        catch { /* 纯演出 */ }
    }

    private static void Play(CharBossMonster boss, CardModel card, string entry)
    {
        try
        {
            var parent = BossHudLayer.Resolve(out _);
            if (parent == null) return;

            var layer = new Control
            {
                Name = "BossStealVfx",
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            parent.AddChild(layer);

            var planned = new PlannedPlay { Card = card, Target = boss.Creature, Cost = 0, StarCost = 0 };
            var cell = BossHandCard.BuildCell(layer, boss, card, planned, bright: true);
            cell.Position = Vector2.Zero;

            // 起点：玩家抽牌堆按钮（找不到就退回屏幕右下角）
            Vector2 from = PileButtonGlobal(true) ?? new Vector2(
                (float)Godot.DisplayServer.WindowGetSize().X * 0.82f,
                (float)Godot.DisplayServer.WindowGetSize().Y * 0.70f);
            // 终点：她立绘上方（与 BossCardShowcase 同一个落点）
            Vector2 to;
            try
            {
                var node = boss.Creature != null ? NCombatRoom.Instance?.GetCreatureNode(boss.Creature) : null;
                to = ((node as Control)?.GlobalPosition ?? new Vector2(1400f, 560f)) + new Vector2(-60f, -300f);
            }
            catch { to = new Vector2(1340f, 260f); }

            Vector2 parentGlobal = Vector2.Zero;
            try { parentGlobal = (parent as Control)?.GlobalPosition ?? Vector2.Zero; } catch { /* 忽略 */ }
            layer.Position = from - parentGlobal;
            layer.Modulate = new Color(1f, 1f, 1f, 0f);
            layer.Scale = new Vector2(0.7f, 0.7f);

            var t1 = layer.CreateTween();
            t1.SetParallel(true);
            t1.TweenProperty(layer, "position", to - parentGlobal, 0.38f).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            t1.TweenProperty(layer, "modulate", new Color(1f, 1f, 1f, 1f), 0.24f);
            t1.TweenProperty(layer, "scale", Vector2.One, 0.38f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);

            TaskHelper.RunSafely(FlyAndVanish(layer, cell, to - parentGlobal));
            if (_logs++ < 12) Logger.Log($"[CharBoss] 手忍拿牌动画：从抽牌堆飞出「{entry}」展示后收走");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍拿牌动画：播放失败 " + e.Message);
        }
    }

    private static async Task FlyAndVanish(Control layer, Control cell, Vector2 at)
    {
        try
        {
            await Cmd.CustomScaledWait(0.4f, 0.5f);       // 飞出来
            await Cmd.CustomScaledWait(0.9f, 1.1f);       // 展示一下
            if (!GodotObject.IsInstanceValid(layer)) return;

            var t = layer.CreateTween();
            t.SetParallel(true);
            t.TweenProperty(layer, "modulate", new Color(1f, 1f, 1f, 0f), 0.35f);
            t.TweenProperty(layer, "scale", new Vector2(0.55f, 0.55f), 0.35f);
            t.TweenProperty(layer, "position", at + new Vector2(120f, -60f), 0.35f);   // 往她那边收走

            await Cmd.CustomScaledWait(0.4f, 0.5f);
            if (GodotObject.IsInstanceValid(cell))
            {
                BossHandCard.ReleaseCell(cell);
                cell.QueueFree();
            }
            if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 手忍拿牌动画：收尾失败 " + e.Message);
        }
    }

    /// <summary>在战斗 UI 树里找原版 `NDrawPileButton` / `NDiscardPileButton` 的屏幕位置。</summary>
    private static Vector2? PileButtonGlobal(bool wantDraw)
    {
        try
        {
            var root = NCombatRoom.Instance as Node;
            if (root == null) return null;
            var found = FindPile(root, wantDraw, 0);
            if (found == null) return null;
            var size = found.Size;
            return found.GlobalPosition + size * 0.5f;
        }
        catch { return null; }
    }

    private static Control? FindPile(Node node, bool wantDraw, int depth)
    {
        if (node == null || depth > 24) return null;
        var name = node.GetType().Name;
        if (wantDraw && name == "NDrawPileButton") return node as Control;
        if (!wantDraw && name == "NDiscardPileButton") return node as Control;
        foreach (var child in node.GetChildren())
        {
            var hit = FindPile(child, wantDraw, depth + 1);
            if (hit != null) return hit;
        }
        return null;
    }
}
