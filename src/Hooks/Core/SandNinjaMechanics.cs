using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>一只砂忍的运行时状态（每场战斗一份，第 1 回合清空）。</summary>
internal sealed class SandNinjaState
{
    internal int TurnSeen = -1;
    internal bool Buffed;
    internal bool PainApplied;
    internal int LastHp = -1;
}

/// <summary>
/// **砂忍的机制层**（native port 阶段 F，v0.2.1406）——
/// 照作者（虚空大队友）`CharBossesSand` v0.1.13 的 `SandTick` / `SandRelics` / `SandNinja` 逐条搬，
/// 判据换成我们自己的类型（原文在 `mods\砂忍CharBossesSand_v0.1.13\src\`，只读对照）。
///
/// 分工：
/// <list type="bullet">
///   <item><b>回合开始</b>（<see cref="SandTurnPatch"/>，挂在 `CharBossMonster.PrepareTurn`）：
///         展示 buff（蕾克拉）、太痛苦了、香飘飘热饮每回合 +2 蕾克拉、手牌诊断日志；</item>
///   <item><b>sabi</b>（`Powers/SandNinjaPowers.cs` 的 <see cref="Powers.SandSabiPower"/>，由框架按
///         `SpecialPowerByAct` 在战斗开始挂上）：玩家攻击牌没打穿 ⇒ 玩家随机吃 1 层负面；打穿 ⇒ 沙壁 −1；</item>
///   <item><b>遗物顺序</b>（<see cref="ReorderRelics"/>，建影子玩家之后由 `ShadowPlayerFactory.Attach` 调）；</item>
///   <item><b>两件只做展示的遗物</b>（<see cref="Install"/>）：欧洛巴斯之触 / 皮草大衣 —— 它们的原版效果会
///         去改真人玩家的初始遗物与地图，影子玩家身上一跑就出事 ⇒ 对砂忍压掉（作者的 `OrobasGuard` / `FurCoatGuard`）。</item>
/// </list>
///
/// ⚠ **沙壁的回合结算不在我们这儿**：`LexNinja2` 的 `SandWall.AfterPlayerTurnStart` 只判
///   `player == Owner.Player`，而影子玩家本身就是个 `Player` ⇒ 它对砂忍照样会跑（按层数给格挡、再衰减：
///   有「寒砂碧泪凝」只掉 1 层，否则减半）。作者 v0.1.13 的注释：**早期他自己补过一份，
///   结果是每回合两次格挡、也衰减两次，已删** —— 我们当然也不补。
/// ⚠ **灯笼 / 锚 / 护喉甲** 也不需要在这里补：本模组的框架自己会替影子玩家结算
///   （灯笼 = 第 1 回合预算 +1，见 `CharBossMonster.PrepareTurn`；锚 = 战斗开始 10 格挡）。
/// </summary>
internal static class SandNinjaMechanics
{
    private static readonly Dictionary<CharBossMonster, SandNinjaState> States = new();
    private static int _logs;

    internal static bool IsSand(CharBossMonster? boss) => boss is NinjaSandBoss;

    private static SandNinjaState StateOf(CharBossMonster boss)
    {
        if (!States.TryGetValue(boss, out var state))
        {
            state = new SandNinjaState();
            States[boss] = state;
        }
        return state;
    }

    private static void Log(string message)
    {
        try
        {
            if (_logs++ > 120) return;
            Logger.Log("[CharBoss] 砂忍：" + message);
        }
        catch { /* 忽略 */ }
    }

    // ── ① 回合开始（作者 SandTurnTick）──────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class SandTurnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance)
        {
            try { OnBossTurn(__instance); }
            catch (Exception e) { Log("回合结算失败: " + e.GetType().Name + ": " + e.Message); }
        }
    }

    private static void OnBossTurn(CharBossMonster? boss)
    {
        if (boss is not NinjaSandBoss sand) return;
        var self = sand.Creature;
        if (self == null) return;

        int turn = 0;
        try { turn = sand.TurnNumber; } catch { turn = 0; }

        var state = StateOf(sand);
        if (turn <= 1 && state.TurnSeen > 1)
        {
            // 新的一场战斗：状态清空
            state.Buffed = false;
            state.PainApplied = false;
            state.LastHp = -1;
        }
        if (turn == state.TurnSeen) return;
        state.TurnSeen = turn;

        state.LastHp = self.MaxHp;
        EnsurePowers(sand, self, state);
        GrantKela(sand, turn);
        LogHand(sand, self, turn);
    }

    /// <summary>
    /// 展示 buff：蕾克拉 + 「太痛苦了」。
    /// 特殊效果那一颗（`SAND_SABI_POWER`）由框架在战斗开始按 `SpecialPowerByAct` 挂上，这里不重复。
    /// </summary>
    private static void EnsurePowers(NinjaSandBoss boss, Creature self, SandNinjaState state)
    {
        if (!state.Buffed)
        {
            state.Buffed = true;
            NinjaShared.ApplyPower(typeof(Powers.KelaPower), self, 1m);
            Log("展示 buff 已挂：蕾克拉=" + (FindPower(self, "KelaPower") != null) +
                "，sabi=" + (FindPower(self, nameof(Powers.SandSabiPower)) != null));
        }
        if (state.PainApplied) return;
        state.PainApplied = true;
        var pain = NinjaTypes.T("Pain");
        if (pain == null) { NinjaTypes.NoteMissing("Power Pain（太痛苦了）"); return; }
        if (FindPower(self, "Pain") == null)
        {
            NinjaShared.ApplyPower(pain, self, 1m);
            Log("太痛苦了 已挂（打出每张牌掉 1 血）");
        }
    }

    private static PowerModel? FindPower(Creature creature, string typeName)
    {
        try
        {
            foreach (var p in creature.Powers)
            {
                if (p != null && p.GetType().Name == typeName) return p;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>
    /// **香飘飘热饮**（`XiangPiaoPiao`，藕盒的升级版）：每个自己回合开始 +2 蕾克拉。
    ///
    /// 为什么要自己补：那颗遗物的钩子挂在 `AfterSideTurnStart` 上，而影子玩家不在 `CombatState.Players` 里
    /// ⇒ 原版那条广播永远不落到它头上（框架只在**战斗开始**替遗物补跑一次 `AfterSideTurnStart`）。
    /// 作者（虚空大队友）也是这么补的。
    /// </summary>
    private static void GrantKela(NinjaSandBoss boss, int turn)
    {
        try
        {
            var shadow = NinjaShared.ShadowOf(boss);
            if (shadow == null) return;
            int before = NinjaKela.ReadKela(shadow);
            NinjaKela.Gain(shadow, SandNinjaDef.KelaPerTurn, null);
            // 作者那套装的是「闪一下遗物 + 播一句音」；音效走蕾忍模组的 `NinjaAudio.Play`
            try
            {
                var relic = FindRelic(shadow, "XiangPiaoPiao");
                relic?.Flash();
                if (turn <= 12) PlayNinjaAudio("res://LexNinja2/audio/XiangPiaoPiao.mp3");
            }
            catch { /* 纯演出 */ }
            Log($"香飘飘热饮：第 {turn} 回合 +{SandNinjaDef.KelaPerTurn} 蕾克拉（{before} → {NinjaKela.ReadKela(shadow)}）");
        }
        catch (Exception e) { Log("香飘飘热饮 +蕾克拉失败: " + e.Message); }
    }

    private static RelicModel? FindRelic(Player? player, string typeName)
    {
        try
        {
            var relics = player?.Relics;
            if (relics == null) return null;
            for (int i = 0; i < relics.Count; i++)
            {
                var r = relics[i];
                if (r != null && r.GetType().Name == typeName) return r;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    /// <summary>播一句蕾忍模组的音效（`LexNinja2…NinjaAudio.Play(string)`；没装/找不到就安静跳过）。</summary>
    private static void PlayNinjaAudio(string resPath)
    {
        try
        {
            var t = NinjaTypes.T("NinjaAudio");
            var m = t?.GetMethod("Play", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                 null, new[] { typeof(string) }, null);
            m?.Invoke(null, new object[] { resPath });
        }
        catch { /* 纯演出 */ }
    }

    /// <summary>打出「这回合手里到底是哪几张」——直接对着剧本核意图对不对（作者 `SandTick.LogHand`）。</summary>
    private static void LogHand(NinjaSandBoss boss, Creature self, int turn)
    {
        try
        {
            var hand = NinjaShared.HandOf(boss);
            var names = new List<string>();
            if (hand != null)
            {
                foreach (var c in hand) names.Add(c == null ? "(空)" : c.GetType().Name);
            }
            int wall = Powers.SandSabiPower.SandWallAmount(self);
            int kela = NinjaKela.ReadKela(NinjaShared.ShadowOf(boss));
            int energy = -1;
            try { energy = boss.Shadow?.PlayerCombatState?.Energy ?? -1; } catch { energy = -1; }
            Log($"第 {turn} 回合手牌（{names.Count}）：{string.Join("、", names)}｜沙壁 {wall}｜格挡 {self.Block}｜蕾克拉 {kela}｜能量 {energy}");
        }
        catch { /* 纯诊断 */ }
    }

    // ── ② 遗物顺序（作者 SandRelicPatch）：按剧本顺序重排影子玩家的遗物列表 ──
    internal static void ReorderRelics(CharBossMonster? boss, Player? shadow)
    {
        try
        {
            if (boss is not NinjaSandBoss || shadow == null) return;
            var field = typeof(Player).GetField("_relics", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(shadow) is not List<RelicModel> list || list.Count < 2) return;

            var sorted = new List<RelicModel>(list);
            sorted.Sort((a, b) => RankOf(a).CompareTo(RankOf(b)));
            list.Clear();
            list.AddRange(sorted);

            var names = new List<string>();
            foreach (var r in list) names.Add(r?.GetType().Name ?? "?");
            Log("遗物已按剧本顺序排好：" + string.Join(" / ", names));
        }
        catch (Exception e) { Log("遗物排序失败: " + e.Message); }
    }

    private static int RankOf(RelicModel? relic)
    {
        if (relic == null) return SandNinjaDef.OrderedRelicNames.Length;
        string name = relic.GetType().Name;
        for (int i = 0; i < SandNinjaDef.OrderedRelicNames.Length; i++)
        {
            var want = SandNinjaDef.OrderedRelicNames[i];
            if (name == want) return i;
            if (want == "Neow" && name.IndexOf("Neow", StringComparison.OrdinalIgnoreCase) >= 0) return i;
        }
        return SandNinjaDef.OrderedRelicNames.Length;
    }

    // ── ③ 两件只做展示的遗物（作者的 OrobasGuard / FurCoatGuard）─────────────
    private static bool _installed;

    /// <summary>运行时补丁（幂等）。两件遗物在砂忍身上只保留图标与说明，不跑它们的效果。</summary>
    internal static void Install()
    {
        if (_installed) return;
        if (!NinjaTypes.Available) return;
        _installed = true;
        var harmony = new Harmony(ModEntry.ModId);

        // 欧洛巴斯之触：原版 `AfterObtained` 会去找玩家身上「初始」稀有度的遗物来升级，
        // 影子玩家身上没有 ⇒ 直接抛异常。砂忍身上压掉它。
        try
        {
            var target = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Models.Relics.TouchOfOrobas), "AfterObtained");
            var prefix = typeof(SandNinjaMechanics).GetMethod(nameof(OrobasPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (target != null && prefix != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Log("欧洛巴斯之触：砂忍身上只做展示（原版的升级初始遗物不跑）");
            }
        }
        catch (Exception e) { Log("挂欧洛巴斯之触守卫失败: " + e.GetType().Name + ": " + e.Message); }

        // 皮草大衣：原版 `AfterObtained` 会在玩家地图上标记 8 个房间 —— 影子玩家身上跑这个会改真人玩家的地图。
        try
        {
            var target = AccessTools.Method(typeof(MegaCrit.Sts2.Core.Models.Relics.FurCoat), "AfterObtained");
            var prefix = typeof(SandNinjaMechanics).GetMethod(nameof(FurCoatPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (target != null && prefix != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Log("皮草大衣：砂忍身上只做展示（原版的地图标记不跑）");
            }
        }
        catch (Exception e) { Log("挂皮草大衣守卫失败: " + e.GetType().Name + ": " + e.Message); }

        // 香飘飘热饮（`XiangPiaoPiao`）：它的 `AfterSideTurnStart` 每回合 +2 蕾克拉。
        // 框架只在**战斗开始**替遗物补跑一次 `AfterSideTurnStart`（每回合那条广播永远不落到影子玩家头上）
        // ⇒ 这里对它压掉，改由 `GrantKela` 在她每个回合开始自己发（**只发一次，绝不会双份**）。
        try
        {
            var xpp = NinjaTypes.T("XiangPiaoPiao");
            var target = xpp?.GetMethod("AfterSideTurnStart", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var prefix = typeof(SandNinjaMechanics).GetMethod(nameof(XiangPiaoPiaoPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (target != null && prefix != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Log("香飘飘热饮：原版那条（+2 蕾克拉）对砂忍压掉，改由我们每个回合开始自己发");
            }
            else NinjaTypes.NoteMissing("XiangPiaoPiao.AfterSideTurnStart");
        }
        catch (Exception e) { Log("挂香飘飘热饮补丁失败: " + e.GetType().Name + ": " + e.Message); }

        // ★ v0.2.1407（作者 v0.1.16 的 `SandWallMonsterPatch`）：**让沙壁对「不是玩家」的生物也生效**。
        //   恐惧模式下砂忍的支配（`SandNinjaDominion`）会把沙壁塞给普通房间的敌人，而 `LexNinja2` 的
        //   `SandWall.AfterPlayerTurnStart` 只判 `player == Owner.Player` —— 普通怪物的 `Owner.Player` 是 null
        //   ⇒ 层数只堆不结算。这里给「Owner 不是玩家」那一路补上：玩家回合开始按层数给格挡、再照原版规则衰减
        //   （有「寒砂碧泪凝」`BuildSandWallPower` 只掉 1 层，否则减半）。玩家 / 影子玩家那一路原样交回原版。
        try
        {
            var wall = NinjaTypes.T("SandWall");
            var target = wall?.GetMethod("AfterPlayerTurnStart", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var prefix = typeof(SandNinjaMechanics).GetMethod(nameof(SandWallMonsterPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            if (target != null && prefix != null)
            {
                harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                Log("沙壁：非玩家生物（普通怪物）也会按层数给格挡并衰减 —— 恐惧模式支配用");
            }
            else NinjaTypes.NoteMissing("SandWall.AfterPlayerTurnStart");
        }
        catch (Exception e) { Log("挂沙壁（怪物）补丁失败: " + e.GetType().Name + ": " + e.Message); }
    }

    /// <summary>
    /// `SandWall.AfterPlayerTurnStart` 的前缀：**只接管「Owner 不是玩家」**那一路（普通怪物 / 敌人）。
    /// 玩家与影子玩家交回原版（`owner.Player != null` ⇒ 原版自己算，格挡与衰减一模一样）。
    /// </summary>
    private static bool SandWallMonsterPrefix(PowerModel __instance, PlayerChoiceContext choiceContext, Player? player, ref Task __result)
    {
        try
        {
            var owner = __instance?.Owner;
            if (owner == null || owner.Player != null) return true;
            if (!owner.IsAlive)
            {
                __result = Task.CompletedTask;
                return false;
            }
            __result = SandWallMonsterGrantAsync(choiceContext, __instance!);
            return false;
        }
        catch
        {
            return true;      // 判不出来就交回原版，绝不把战斗卡住
        }
    }

    /// <summary>怪物身上的沙壁：先按层数给格挡，再衰减（有 `BuildSandWallPower` 只掉 1 层，否则减半）。</summary>
    private static async Task SandWallMonsterGrantAsync(PlayerChoiceContext choiceContext, PowerModel wall)
    {
        try
        {
            var owner = wall.Owner;
            if (owner == null || !owner.IsAlive) return;
            int before = (int)Math.Round((double)wall.Amount);
            if (before <= 0) return;

            await CreatureCmd.GainBlock(owner, (decimal)before, ValueProp.Unpowered, null, false);

            bool onlyOne = FindPower(owner, "BuildSandWallPower") != null;
            decimal delta = onlyOne ? -1m : -(decimal)(before / 2);
            if (delta != 0m)
            {
                var wallType = NinjaTypes.T("SandWall");
                if (wallType != null) NinjaShared.ApplyPower(wallType, owner, delta);
            }
            Log($"沙壁（怪物）：{owner.Name} 按 {before} 层获得格挡，层数 → {before + (int)delta}" +
                (onlyOne ? "（有寒砂碧泪凝，只掉 1 层）" : "（减半）"));
        }
        catch (Exception e) { Log("沙壁（怪物）结算失败: " + e.Message); }
    }

    private static bool XiangPiaoPiaoPrefix(RelicModel __instance, ref Task __result)
    {
        try
        {
            if (!IsSand(__instance?.Owner?.Creature?.Monster as CharBossMonster)) return true;
            __result = Task.CompletedTask;      // ⚠ 目标返回 Task，留 null 会让调用方 await null 崩
            return false;
        }
        catch { return true; }
    }

    private static bool OrobasPrefix(RelicModel __instance)
    {
        try { return !IsSand(__instance?.Owner?.Creature?.Monster as CharBossMonster); }
        catch { return true; }
    }

    private static bool FurCoatPrefix(RelicModel __instance, ref Task __result)
    {
        try
        {
            if (!IsSand(__instance?.Owner?.Creature?.Monster as CharBossMonster)) return true;
            __result = Task.CompletedTask;
            return false;
        }
        catch { return true; }
    }
}

/// <summary>砂忍的本地化注入（键用我们自己的模型 id / 我们自己的 Power 名）。</summary>
internal static class SandLoc
{
    private static readonly Dictionary<string, string> MonsterEntries = new(StringComparer.Ordinal)
    {
        ["NINJA_SAND_BOSS.name"] = "蕾忍",
        ["NINJA_SAND_BOSS.special"] =
            "沙壁：蕾忍的护身沙层。玩家的攻击牌没能打穿它时，你会随机吃到 1 种负面效果；" +
            "打穿了，就削掉蕾忍一层沙壁。\n" + StrongEffectLine + "\n" + DoomBlockLine + "\n" + PoisonTimingLine
            + "\n" + DemiseBlockLine,
    };

    /// <summary>
    /// ★★ v0.2.1525（用户 2026-12-21）：「在他特殊效果中加一条，**放在第一部分后面**：
    /// 部分较为强大的效果只会生效一回合或只在下回合生效。」（对应 `SandSabiPower` 的
    /// `ThisTurnOnly` / `NextTurnOnly` 两张到期表）
    /// </summary>
    private const string StrongEffectLine = "部分较为强大的效果只会生效一回合或只在下回合生效。";

    /// <summary>
    /// ★★ v0.2.1522（用户 2026-12-20：「给他特殊效果加一条：**每当你的格挡将要因回合开始而消失时，
    /// 它们将抵消等量灾厄**。（恐惧灾厄骨同款）」）—— 和灾厄骨「时候未到」第①条一字不差。
    /// </summary>
    private const string DoomBlockLine = "每当你的格挡将要因回合开始而消失时，它们将抵消等量灾厄。";

    /// <summary>
    /// ★★ v0.2.1523（用户 2026-12-20）：「给他特殊效果加一条：**中毒改为在你的回合结束时结算，
    /// 且伤害可以被格挡抵消**。（涂毒猎特殊效果的一部分）」
    /// </summary>
    private const string PoisonTimingLine = "中毒改为在你的回合结束时结算，且伤害可以被格挡抵消。";

    /// <summary>
    /// ★★ v0.2.1528（用户 2026-12-21）：「在他特殊效果中毒那一部分下面再加一条：
    /// **消亡的伤害可以被格挡抵消**。」——落点 `Patches/NinjaDemiseBlockablePatch.cs`
    /// （原版 `DemisePower` 那笔伤害是 `Unblockable|Unpowered`，我们只摘掉 `Unblockable`）。
    /// </summary>
    private const string DemiseBlockLine = "消亡的伤害可以被格挡抵消。";

    private static readonly Dictionary<string, string> PowerEntries = new(StringComparer.Ordinal)
    {
        ["SAND_SABI_POWER.title"] = "sabi",
        ["SAND_SABI_POWER.name"] = "sabi",
        ["SAND_SABI_POWER.description"] =
            "当玩家使用攻击牌未对蕾忍造成伤害时，随机获得 1 种负面状态；" +
            "当玩家的攻击牌对蕾忍造成伤害时，蕾忍失去 1 层沙壁。\n" +
            StrongEffectLine + "\n" + DoomBlockLine + "\n" + PoisonTimingLine + "\n" + DemiseBlockLine,
    };

    private static readonly Dictionary<string, string> EncounterEntries = new(StringComparer.Ordinal)
    {
        // ★ v0.2.1494（用户 2026-12-20「让蕾忍 boss 与其它 boss 对齐」）：遭遇标题统一成
        //   `角色 · 设计名（第N幕）`；败北台词里的 `{encounter}` 换成「蕾忍」（和别的 boss 一样直接写角色名，
        //   否则标题一长，死亡提示就变成「蕾忍 · 砂忍（第三幕）用沙子淹没了…」）。
        ["NINJA_SAND_BOSS_ENCOUNTER.title"] = "蕾忍 · 砂忍（第三幕）",
        ["NINJA_SAND_BOSS_ENCOUNTER.description"] = "蕾忍蹲在沙里，抬手把沙子扬了起来。",
        ["NINJA_SAND_BOSS_ENCOUNTER.loss"] = "{character}被[gold]蕾忍[/gold]用沙子淹没了。",
    };

    /// <summary>
    /// **恐惧模式的支配文案**（v0.2.1407，照作者 v0.1.16 的 `DominionEntries`）：
    /// 我们的支配模型叫 `SandNinjaDominion` ⇒ 模型 id `SAND_NINJA_DOMINION`，文案键是
    /// `DREAD.SAND_NINJA_DOMINION.description`；另按作者的做法再写一条短拼法（`DREAD.SAND_NINJA.*`）兜底。
    /// </summary>
    private static readonly Dictionary<string, string> DominionEntries = new(StringComparer.Ordinal)
    {
        ["DREAD.SAND_NINJA_DOMINION.description"] = "支配：玩家每打出 1 张牌，所有敌人获得 1 层沙壁。",
        ["DREAD.SAND_NINJA.description"] = "支配：玩家每打出 1 张牌，所有敌人获得 1 层沙壁。",
    };

    private static bool _applied;

    internal static void Apply(LocManager? mgr)
    {
        if (mgr == null) return;
        if (!NinjaTypes.Available) return;       // 没装蕾忍 ⇒ 这只 boss 不存在，不用塞文案
        try
        {
            mgr.GetTable("monsters").MergeWith(MonsterEntries);
            mgr.GetTable("powers").MergeWith(PowerEntries);
            mgr.GetTable("encounters").MergeWith(EncounterEntries);
            try { mgr.GetTable("ascension").MergeWith(DominionEntries); }
            catch (Exception e) { Logger.Log("[CharBoss] 砂忍：支配文案注入失败（忽略）: " + e.Message); }
            if (!_applied)
            {
                _applied = true;
                Logger.Log("[CharBoss] 砂忍：本地化文本已注入（monsters/powers/encounters/ascension）");
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 砂忍：本地化注入失败: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
