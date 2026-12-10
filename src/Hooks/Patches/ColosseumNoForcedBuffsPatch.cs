using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace CharacterBosses.Patches;

/// <summary>
/// **斗兽场（`mvm`）在「怪物互殴」时自己硬塞给双方的增强/削弱，全部关掉**。
///
/// 用户 2026-12-09：
/// > 「关掉斗兽场自己给双方的增强或削弱（包括水银沙漏）」
///
/// 背景现象（同一用户）：看台玩家身上的遗物会被斗兽场换算成**对场上双方的增益/减益**
/// （例如看台带「蛇眼头骨」⇒ 它对家全体中毒 10；带「红面具」⇒ 对面全体虚弱 2），
/// 另外还有一笔「水银沙漏」的回合开始伤害打得莫名其妙。
///
/// ==================== 反编译确认（`mvm.dll`，命名空间 `Test.Scripts`） ====================
/// ① **它从不给生物发遗物**：全库只有 <c>RelicCmd.Obtain</c> 的 3 个调用点，目标都是**玩家**的记账遗物
///    （`BettingLedger` / `NeowBlessing` 等，见 `Events/BettingLedgerManager.cs:78`、`Patches/NeowBlessingFixedPatch.cs:71`）。
///    ⇒ 那些「状态遗物」必须留着（<see cref="ColosseumHideForcedRelicsPatch"/> 只隐藏 UI，别删数据）。
///
/// ② 真正的「给双方加成」只有一个入口：`Patches/FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()`
///    （私有 static，返回 `Task`；唯一调用点是 `OnVoted` —— 看台投完 Left/Right 之后，
///    见 `FirstTurnArrowButtonsPatch.&lt;OnVoted&gt;d__93` 里 `ApplySupportRelicEffects().GetAwaiter()`）。
///    它按「看台玩家身上的遗物」套用 `PowerCmd.Apply`，把效果发给**被支持方**（supported）
///    和**被反对方**（opposed）—— 所以本质就是「给双方塞 buff/debuff」。完整清单见
///    <see cref="SupportRelicTypes"/> 的注释。
///
/// ③ 另一处「给双方」的是场景效果：`Patches/SceneEffectManager.ApplyForDeaths`
///    （击杀后按死亡数给**存活方全体**力量）。它的 `ApplyForRound` 早就被
///    <see cref="ColosseumSceneEffectSkip"/> 跳掉了（那个在 0.114 上必抛 `MissingMethodException`），
///    这里把死亡触发的那一半也一起关掉。
///
/// ④ **水银沙漏不是它发的**：`mvm.dll` 里 `MERCURY` / `Hourglass` 字符串**一个都没有**（逐字节扫过）。
///    `MERCURY_HOURGLASS` 是**原版遗物**，在竞技场里它来自两侧之一：
///      · 我们的 Boss（影子玩家）身上 —— 例如塔罗愚（`Core/TarotFoolScript.cs` 的遗物表）；
///      · 或者真人玩家的原版遗物（斗兽场没有像 `SupportRelicNativeEffectPatch` 那样禁掉它的原生效果）。
///    它的原生实现是 `MercuryHourglass.AfterPlayerTurnStart` → 对
///    `Owner.Creature.CombatState.HittableEnemies` 打 3 点无来源伤害，而竞技场里「敌人」这一侧
///    是**两只怪都在 `_enemies`**（见 `Core/ArenaCompat` 的注释）⇒ 这一笔会打到不该打的一侧/自己。
///    ⇒ 见 <see cref="ColosseumMercuryHourglassOffPatch"/>：竞技场里直接不结算这一笔。
///
/// ==================== 拦截点选择 ====================
/// 走的是「最小侵入」的 **(a) 统一入口**：直接在 `ApplySupportRelicEffects` 前面把它整段跳过，
/// 而不是逐个 `PowerCmd.Apply` 去猜「这次是斗兽场塞的还是我们 Boss 自己的牌」——
/// 因为看台用**药水**支援同一只怪时 `PowerCmd.Apply` 的 applier 同样是玩家，逐个拦会把药水功能一起废掉。
/// 也因此**不需要**「加完再删」的兜底：效果从未落地，不会有残留图标。
///
/// ⚠ 只在 <see cref="ArenaCompat.NoRealPlayers"/> 为真时动手 ⇒ **普通对局一个字节都不变**。
/// ⚠ 代价（已知、可接受）：`SupportRelicNativeEffectPatch` 会让这批遗物的**原生效果**在竞技场里本来就失效，
///   于是我们 Boss 自己带的那几件（红面具 / 奥利哈钢 / 数据磁盘…）在竞技场里也一并「不生效」——
///   对双方对等，正是用户要的「谁都别吃这份加成」。
/// </summary>
internal static class ColosseumNoForcedBuffs
{
    // ── 开关（想恢复哪一项就改这里）────────────────────────────────
    /// <summary>关掉斗兽场按看台遗物给双方套的那一大票能力（本条需求的主项）。</summary>
    internal const bool SuppressSupportRelics = true;
    /// <summary>关掉「水银沙漏」回合开始的无来源伤害（用户点名要求）。</summary>
    internal const bool SuppressMercuryHourglass = true;
    /// <summary>关掉场景效果的「击杀后给存活方力量」那一半。</summary>
    internal const bool SuppressSceneEffectDeaths = true;

    /// <summary>
    /// 斗兽场的「支援遗物」清单 —— 逐条抄自 `RelicBlacklistPatch..cctor` 的
    /// <c>ShopWhitelistedTypes</c>（那个集合就是它认定的支援遗物池），
    /// 效果映射抄自 `&lt;ApplySupportRelicEffects&gt;d__94.MoveNext()`：
    /// <code>
    /// Vajra            → supported：力量 +3
    /// OddlySmoothStone → supported：敏捷 +3
    /// DataDisk         → supported：力量 +2、敏捷 +2
    /// Anchor           → supported：全体 +10 格挡（CreatureCmd.GainBlock 10）
    /// BronzeScales     → supported：荆棘 +3
    /// Orichalcum       → supported：多层护甲 +4
    /// BloodVial        → supported：再生 +5
    /// CaptainsWheel    → supported：人工制品 +1
    /// BlackStar        → supported（随机一只）：仪式 +1
    /// SneckoSkull      → opposed：中毒 +10
    /// TwistedFunnel    → opposed：中毒 +4
    /// BagOfMarbles     → opposed：易伤 +2
    /// PaperPhrog       → opposed：易伤 +1
    /// RedMask          → opposed：虚弱 +2
    /// PaperKrane       → opposed：虚弱 +1
    /// GhostSeed        → 80% supported / 20% opposed：无实体 +1
    /// GamblingChip     → 70% supported / 30% opposed：力量 +3
    /// PandorasBox      → supported：随机一项（力量/敏捷+2、护甲+3、荆棘+2、易伤+1、虚弱+1）
    /// SealOfGold / PotionBelt / TinyMailbox / Cauldron / MembershipCard / OldCoin
    ///                  → 非战斗增益（金币/抽奖/药水栏/商店折扣），一并列在这里只为日志点名
    /// </code>
    /// </summary>
    private static readonly HashSet<string> SupportRelicTypes = new(StringComparer.Ordinal)
    {
        "Vajra", "OddlySmoothStone", "DataDisk", "Anchor", "BronzeScales", "Orichalcum",
        "BloodVial", "CaptainsWheel", "BlackStar", "SneckoSkull", "TwistedFunnel",
        "BagOfMarbles", "PaperPhrog", "RedMask", "PaperKrane", "GhostSeed",
        "GamblingChip", "PandorasBox", "SealOfGold", "PotionBelt", "TinyMailbox",
        "Cauldron", "MembershipCard", "OldCoin",
    };

    private const string SupportTypeName = "Test.Scripts.Patches.FirstTurnArrowButtonsPatch";
    private const string SupportMethodName = "ApplySupportRelicEffects";
    private const string SceneEffectTypeName = "Test.Scripts.Patches.SceneEffectManager";
    private const string SceneEffectDeathsMethod = "ApplyForDeaths";

    private static bool _installed;
    private static bool _finished;
    private static int _attempts;

    // ── 日志计数（每类最多 8 行；换一场战斗从零开始）──
    private static ICombatState? _loggedCombat;
    private static int _supportLines, _hourglassLines, _sceneLines;

    internal static bool Installed => _installed;

    /// <summary>
    /// 每帧调（幂等、零开销）：斗兽场可能比我们晚加载，所以要在战斗里反复试。
    /// 挂钩点：`BossFrameTick.Tick`（与其它运行期安装同一个位置）。
    /// </summary>
    internal static void TickRetry()
    {
        if (_installed || _finished) return;
        if (_attempts++ > 900) { _finished = true; return; }
        TryInstall();
    }

    /// <summary>
    /// 已经确认「这场是竞技场」时的强制一次（<see cref="Core.ArenaCompat"/> 判定成立那一刻调）。
    /// 与 <see cref="TickRetry"/> 的区别：**不受「试了太多次」那个上限约束**——
    /// 那道上限只是为了不在没装斗兽场时永远扫程序集；真进了竞技场就必须再试一次。
    /// 每场战斗只会走到一次，所以不会变成死循环。
    /// </summary>
    internal static void InstallForArena()
    {
        if (_installed) return;
        _finished = false;
        _attempts = 0;
        TryInstall();
    }

    /// <summary>运行期安装两处前缀；找不到斗兽场 / 版本不符 ⇒ 一行日志 + 什么都不做。</summary>
    internal static void TryInstall()
    {
        if (_installed || _finished) return;

        try
        {
            Assembly? asm = FindColosseumAssembly();
            if (asm == null) return;                     // 没装斗兽场：不标 finished（它可能后加载）

            bool any = false;
            string? fail = null;

            if (SuppressSupportRelics)
            {
                var t = asm.GetType(SupportTypeName, throwOnError: false);
                MethodInfo? m = null;
                if (t != null)
                {
                    foreach (var cand in t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                    {
                        if (cand.Name != SupportMethodName) continue;
                        if (cand.ReturnType != typeof(Task)) continue;
                        if (cand.GetParameters().Length != 0) continue;
                        m = cand;
                        break;
                    }
                }

                if (m == null)
                {
                    fail = $"没找到 {SupportTypeName}.{SupportMethodName}()（斗兽场版本变了？）";
                }
                else
                {
                    PatchTaskMethod(m, nameof(SupportPrefix));
                    any = true;
                    Logger.Log($"[CharBoss] 斗兽场：已接管它的支援遗物入口 {SupportTypeName}.{SupportMethodName}()" +
                               "（怪物互殴时整段跳过 ⇒ 不再按看台遗物给双方塞 buff/debuff）");
                }
            }

            if (SuppressSceneEffectDeaths)
            {
                var t = asm.GetType(SceneEffectTypeName, throwOnError: false);
                MethodInfo? m = null;
                if (t != null)
                {
                    foreach (var cand in t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                    {
                        if (cand.Name != SceneEffectDeathsMethod) continue;
                        if (cand.ReturnType != typeof(Task)) continue;
                        m = cand;
                        break;
                    }
                }

                if (m == null)
                {
                    if (fail == null) fail = $"没找到 {SceneEffectTypeName}.{SceneEffectDeathsMethod}(…)（斗兽场版本变了？）";
                }
                else
                {
                    PatchTaskMethod(m, nameof(SceneEffectDeathPrefix));
                    any = true;
                }
            }

            if (fail != null)
                Logger.Log("[CharBoss] 斗兽场：" + fail + " ⇒ 这一项这次没关（不影响战斗，也不影响其它补丁）");

            if (any) _installed = true;
            else _finished = true;
        }
        catch (Exception e)
        {
            _finished = true;
            try
            {
                Logger.Log("[CharBoss] 斗兽场：关掉「双方加成」补丁安装失败（忽略，不影响本模组）: " +
                           e.GetType().Name + ": " + e.Message);
            }
            catch { /* 忽略 */ }
        }
    }

    private static void PatchTaskMethod(MethodInfo target, string prefixName)
    {
        var prefix = new HarmonyMethod(typeof(ColosseumNoForcedBuffs)
            .GetMethod(prefixName, BindingFlags.Static | BindingFlags.NonPublic));
        new Harmony(ModEntry.ModId + ".colosseum.noforcedbuffs").Patch(target, prefix: prefix);
    }

    private static Assembly? FindColosseumAssembly()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = null;
            try { name = asm.GetName().Name; } catch { continue; }
            if (string.Equals(name, "mvm", StringComparison.OrdinalIgnoreCase)) return asm;
        }
        return null;
    }

    // ────────────────────────── 三条拦截 ──────────────────────────

    /// <summary>
    /// `FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()` 的前缀：
    /// 竞技场里**整段不跑**，直接给它一个已完成的 Task。
    /// 参数只取 `__result`（不碰它的私有状态）⇒ 斗兽场改内部实现也不会让补丁挂不上。
    /// </summary>
    private static bool SupportPrefix(ref Task __result)
    {
        try
        {
            if (!Core.ArenaCompat.NoRealPlayers) return true;      // 普通对局：原样执行
            __result = Task.CompletedTask;
            LogSupportRelicsOnce();
            return false;
        }
        catch
        {
            return true;                                      // 任何意外都退回原行为
        }
    }

    /// <summary>
    /// `SceneEffectManager.ApplyForDeaths(...)` 的前缀：竞技场里不跑
    /// （场景效果「击杀后给存活方全体力量」= 斗兽场自己给双方的增强）。
    /// </summary>
    private static bool SceneEffectDeathPrefix(ref Task __result)
    {
        try
        {
            if (!Core.ArenaCompat.NoRealPlayers) return true;
            __result = Task.CompletedTask;
            if (LogBudget(ref _sceneLines))
            {
                Logger.Log("[CharBoss] 斗兽场：已拦掉场景效果的「击杀后给存活方力量」" +
                           "（那是斗兽场自己给双方的增强，不该参与这场对局）");
            }
            return false;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>水银沙漏被拦掉时由 <see cref="ColosseumMercuryHourglassOffPatch"/> 调（点名是谁身上的）。</summary>
    internal static void LogHourglassSuppressed(Player? owner)
    {
        try
        {
            if (!LogBudget(ref _hourglassLines)) return;
            string who;
            try { who = owner?.Creature?.Name ?? owner?.NetId.ToString() ?? "?"; }
            catch { who = "?"; }
            Logger.Log($"[CharBoss] 斗兽场：已拦掉「水银沙漏」的回合开始伤害（持有者={who}）" +
                       "—— 竞技场里它的「对所有敌人」会打到不该打的一侧/自己，这一笔直接不结算");
        }
        catch { /* 纯日志 */ }
    }

    /// <summary>每类日志的上限（换一场战斗重新计数）。</summary>
    private static bool LogBudget(ref int counter)
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (!ReferenceEquals(combat, _loggedCombat))
            {
                _loggedCombat = combat;
                _supportLines = 0;
                _hourglassLines = 0;
                _sceneLines = 0;
            }
        }
        catch { /* 拿不到战斗状态就按全局上限算 */ }

        if (counter >= 8) return false;
        counter++;
        return true;
    }

    /// <summary>
    /// 点名「这一场到底有哪些支援遗物被拦掉了」：斗兽场是按**看台玩家身上的遗物**算的，
    /// 所以在拦掉的这一刻把它们列出来（每行一件，最多 8 行）。
    /// </summary>
    private static void LogSupportRelicsOnce()
    {
        try
        {
            var combat = CombatManager.Instance?.DebugOnlyGetState();
            if (combat == null) return;

            var named = new List<string>();
            foreach (var p in Core.BossLockOn.RealPlayers(combat))
            {
                var relics = p?.Relics;
                if (relics == null) continue;
                for (int i = 0; i < relics.Count; i++)
                {
                    var relic = relics[i];
                    if (relic == null) continue;

                    string typeName = "";
                    try { typeName = relic.GetType().Name; } catch { continue; }
                    if (!SupportRelicTypes.Contains(typeName)) continue;

                    string entry = "";
                    try { entry = relic.Id.Entry ?? ""; } catch { /* 忽略 */ }
                    named.Add(entry.Length > 0 ? entry : typeName);
                }
            }

            if (named.Count == 0)
            {
                if (LogBudget(ref _supportLines))
                {
                    Logger.Log("[CharBoss] 斗兽场：已拦掉「支援遗物」整段（这一场看台没有带支援遗物，" +
                               "所以本来也不会有效果）");
                }
                return;
            }

            foreach (var name in named)
            {
                if (!LogBudget(ref _supportLines)) return;
                Logger.Log($"[CharBoss] 斗兽场：已拦掉给双方的支援遗物「{name}」");
            }
        }
        catch { /* 纯日志 */ }
    }

    /// <summary>给别的补丁/自检用：这件遗物是不是斗兽场认定的「支援遗物」。</summary>
    internal static bool IsSupportRelic(RelicModel? relic)
    {
        try
        {
            if (relic == null) return false;
            return SupportRelicTypes.Contains(relic.GetType().Name);
        }
        catch { return false; }
    }
}

/// <summary>
/// **竞技场里不结算「水银沙漏」的回合开始伤害**（用户点名要求的那一条）。
///
/// 反编译（0.111 / 0.113 两个目标一致）：
/// <code>
/// public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
/// {
///     if (player == Owner)                       // ← 只有持有者自己的回合开始才算
///     {
///         Flash();
///         await CreatureCmd.Damage(choiceContext,
///             player.Creature.CombatState.HittableEnemies,   // ← 「所有敌人」
///             DynamicVars.Damage, Owner.Creature);
///     }
/// }
/// </code>
/// 竞技场里 `CombatState._enemies` **同时装着两侧的怪**（`Core/ArenaCompat` 的类注释有反编译依据），
/// 于是这一笔「对所有敌人」会打到对家、自己、甚至同阵营的队友 ⇒ 用户看到的现象就是
/// 「仪式兽莫名其妙的受到了水银沙漏的伤害」。
///
/// 它**不是斗兽场发的**（`mvm.dll` 里搜不到 `MERCURY` / `Hourglass`），而是原版流程给
/// 持有者的（我们的 Boss 走 `Core/BossHookBridge.FirePlayerTurnStartPerModel` →
/// `relic.AfterPlayerTurnStart`；真人玩家走原版 Hook）⇒ 所以在这里拦**钩子本体**，
/// 两侧同时生效、口径一致。
///
/// ⚠ 只在 <see cref="ArenaCompat.NoRealPlayers"/> 为真时跳过 ⇒ 普通对局照旧（她的意图也照旧由
///   `UI/BossHandPanel.MercuryHourglassDamage` 画；竞技场里那个函数返回 0，界面不会说谎）。
/// </summary>
[HarmonyPatch(typeof(MercuryHourglass), nameof(MercuryHourglass.AfterPlayerTurnStart),
    new[] { typeof(PlayerChoiceContext), typeof(Player) })]
internal static class ColosseumMercuryHourglassOffPatch
{
    [HarmonyPrefix]
    private static bool Prefix(MercuryHourglass? __instance, Player? player, ref Task __result)
    {
        try
        {
            if (!ColosseumNoForcedBuffs.SuppressMercuryHourglass) return true;
            if (!Core.ArenaCompat.NoRealPlayers) return true;       // 普通对局：一个字节都不变
            if (__instance == null) return true;

            __result = Task.CompletedTask;
            ColosseumNoForcedBuffs.LogHourglassSuppressed(player);
            return false;
        }
        catch
        {
            return true;                                       // 任何意外都退回原行为
        }
    }
}
