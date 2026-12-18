using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **蕾克拉（Kela）在蕾忍 Boss 身上跑起来的唯一驱动**（用户 2026-12-17，第二轮订正）。
///
/// 第一版的问题（用户实测逐条）：忍术确实扣了（日志有 `花 2 点雷克拉（6 → 4）`），但**界面上看不出来** ——
/// buff 栏那个 `KelaPower` 的数字不是我们改的，而是附属的 `BossStatus.SyncKela` 在「回合开始 / 卡牌给蕾克拉」时
/// 顺手同步一次 ⇒ 中途扣掉的显示不出来，看着就像「没扣」「只少了 1」。此外：
/// <list type="bullet">
///   <item><b>藕盒</b>只给了 1 点（读不到遗物自己的变量，落回兜底 1）⇒ 正确是 <b>2</b>；</item>
///   <item><b>回合返还</b>：上一版靠「我的扣费钩子有没有跑」记标记，可科学忍具那条扣费不经过我的钩子 ⇒ 判错；
///         现在改成**比对数值**（她回合开始时若蕾克拉比上次记的没少 ⇒ 视为这回合没花 ⇒ +1）；</item>
///   <item><b>buff 数字每帧对齐真实值</b>：新增 <see cref="Mirror"/>（`BossFrameTick` 每帧调一次，
///         只在真的不一样时才写）⇒ 扣费、给费、往返都立刻看得见。</item>
/// </list>
/// </summary>
internal static class NinjaKela
{
    private const int KelaMax = 5;

    private static Type? _kelaType;
    private static MethodInfo? _get, _gain, _spend, _set;
    private static MethodInfo? _ninjutsuExt;      // DynamicVars.Ninjutsu()
    private static MethodInfo? _lexKelaExt;       // DynamicVars.LexKela()
    private static bool _reflected;

    /// <summary>每只 Boss：她这一回合开始时看到的蕾克拉值（用来判「上一回合有没有花」）。</summary>
    /// <summary>每只 Boss 已经过了几个回合（自己数，不依赖 `TurnNumber` 的语义 —— 用户实测「冷却怎么没了」）。</summary>
    private static readonly Dictionary<CharBossMonster, int> TurnsSeen = new();

    /// <summary>这一场战斗已经清过一次「我们谁也别还手」的冷却（整场只清一次）。</summary>
    private static readonly HashSet<CharBossMonster> ClearedThisFight = new();
    private static readonly Dictionary<CharBossMonster, int> TurnStartKela = new();
    private static readonly Dictionary<CharBossMonster, bool> LotusGiven = new();
    private static int _logs;

    // ── 反射 ──────────────────────────────────────────────────────────────
    private static void EnsureReflection()
    {
        if (_reflected) return;
        _reflected = true;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (_kelaType == null)
                    {
                        var t = asm.GetType("LexNinja2.LexNinja2Code.Api.LexKela", throwOnError: false);
                        if (t != null)
                        {
                            _kelaType = t;
                            _get = t.GetMethod("Get", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Player) }, null);
                            _gain = t.GetMethod("Gain", BindingFlags.Public | BindingFlags.Static, null,
                                new[] { typeof(Player), typeof(int), typeof(AbstractModel) }, null);
                            _spend = t.GetMethod("Spend", BindingFlags.Public | BindingFlags.Static, null,
                                new[] { typeof(Player), typeof(int), typeof(CardModel), typeof(AbstractModel) }, null);
                            _set = t.GetMethod("Set", BindingFlags.Public | BindingFlags.Static, null,
                                new[] { typeof(Player), typeof(int), typeof(AbstractModel) }, null);
                        }
                    }
                    var ext = asm.GetType("LexNinja2.LexNinja2Code.Api.Extensions.DynamicVarSetExtensions", throwOnError: false);
                    if (ext != null)
                    {
                        foreach (var m in ext.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        {
                            if (m.GetParameters().Length != 1) continue;
                            if (m.Name == "Ninjutsu") _ninjutsuExt ??= m;
                            if (m.Name == "LexKela") _lexKelaExt ??= m;
                        }
                    }
                }
                catch { /* 忽略 */ }
            }
        }
        catch { /* 忽略 */ }
    }

    internal static int ReadKela(Player? p)
    {
        try
        {
            EnsureReflection();
            if (p == null || _get == null) return -1;
            return _get.Invoke(null, new object?[] { p }) is int i ? i : -1;
        }
        catch { return -1; }
    }

    internal static void Gain(Player? p, int amount, AbstractModel? source)
    {
        try
        {
            EnsureReflection();
            if (p == null || _gain == null || amount <= 0) return;
            Fire(_gain.Invoke(null, new object?[] { p, amount, source }));
        }
        catch (Exception e) { Log("加蕾克拉失败: " + e.Message); }
    }

    private static void Spend(Player? p, int amount, CardModel? card)
    {
        try
        {
            EnsureReflection();
            if (p == null || _spend == null || amount <= 0) return;
            Fire(_spend.Invoke(null, new object?[] { p, amount, card, null }));
        }
        catch (Exception e) { Log("扣蕾克拉失败: " + e.Message); }
    }

    private static void Fire(object? task)
    {
        if (task is Task t)
        {
            _ = t.ContinueWith(x => Log("LexKela 命令异常: " + x.Exception?.GetBaseException()?.Message),
                               TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    /// <summary>读一张牌 / 一件遗物的某个副资源变量值（例如 `Ninjutsu()` / `LexKela()`）；读不到返回 -1。</summary>
    private static int ExtVarInt(object? dynamicVars, MethodInfo? ext)
    {
        try
        {
            if (dynamicVars == null || ext == null) return -1;
            var v = ext.Invoke(null, new object?[] { dynamicVars });
            if (v == null) return -1;
            var t = v.GetType();
            var prop = t.GetProperty("IntVal", BindingFlags.Public | BindingFlags.Instance)
                       ?? t.GetProperty("IntValue", BindingFlags.Public | BindingFlags.Instance)
                       ?? t.GetProperty("BaseValue", BindingFlags.Public | BindingFlags.Instance);
            var raw = prop?.GetValue(v);
            if (raw is decimal d) return (int)d;
            if (raw is int i) return i;
            var f = t.GetField("IntVal", BindingFlags.Public | BindingFlags.Instance);
            if (f?.GetValue(v) is decimal fd) return (int)fd;
        }
        catch { /* 忽略 */ }
        return -1;
    }

    /// <summary>一张牌的忍术费用（不是忍术牌返回 0）。</summary>
    internal static int NinjutsuCost(CardModel? card)
    {
        try
        {
            EnsureReflection();
            if (card == null) return 0;
            int v = ExtVarInt(card.DynamicVars, _ninjutsuExt);
            return v > 0 ? v : 0;
        }
        catch { return 0; }
    }

    // ── ① 忍术扣费 ────────────────────────────────────────────────────────
    private static bool _ninjutsuInstalled;

    internal static void InstallNinjutsuPatch()
    {
        if (_ninjutsuInstalled) return;          // 幂等：多个挂载点会反复调它
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType("LexNinja2.LexNinja2Code.Api.Cards.NinjutsuCard", throwOnError: false);
                if (t == null) continue;
                var target = t.GetMethod("Ninjutsu", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
                                         null, new[] { typeof(CardPlay) }, null);
                if (target == null) continue;
                var prefix = typeof(NinjaKela).GetMethod(nameof(NinjutsuPrefix), BindingFlags.Static | BindingFlags.NonPublic);
                new Harmony(ModEntry.ModId).Patch(target, prefix: new HarmonyMethod(prefix));
                _ninjutsuInstalled = true;
                Log("忍术扣费已接管（NinjutsuCard.Ninjutsu 前缀）");
                return;
            }
            Log("找不到 NinjutsuCard.Ninjutsu ⇒ 忍术仍然不扣蕾克拉");
        }
        catch (Exception e) { Log("安装忍术扣费补丁失败: " + e.GetType().Name + ": " + e.Message); }
    }

    private static bool NinjutsuPrefix(CardPlay? __0, ref bool __result)
    {
        try
        {
            var card = __0?.Card;
            var player = card?.Owner ?? __0?.Player;
            if (card == null || player == null) return true;
            var boss = player.Creature?.Monster as CharBossMonster;
            // ★ v0.2.1379：厨忍（CharBossesChef）同样是蕾忍、同样吃蕾克拉 ⇒ 用「蕾忍系」判据
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return true;

            int need = NinjutsuCost(card);
            int have = ReadKela(player);
            if (need <= 0) { __result = true; return false; }
            if (have < 0) return true;

            if (have >= need)
            {
                Spend(player, need, card);
                __result = true;
                if (_logs++ < 60) Log($"忍术：{card.Id.Entry} 花 {need} 点蕾克拉（{have} → {have - need}）⇒ 额外效果生效");
            }
            else
            {
                __result = false;
                if (_logs++ < 60) Log($"忍术：{card.Id.Entry} 需要 {need} 点蕾克拉，只有 {have} ⇒ 额外效果不生效");
            }
            return false;
        }
        catch { return true; }
    }

    // ── ② 每帧把 buff 数字对齐真实值（这就是「看不出扣了」的根因）───────────
    private static readonly Dictionary<CharBossMonster, int> Mirrored = new();

    /// <summary>由 `BossFrameTick` 每帧调一次：把 `KelaPower` 的层数对齐到 `LexKela.Get(shadow)`。</summary>
    internal static void Mirror(CharBossMonster? boss)
    {
        try
        {
            // ★ v0.2.1379：厨忍也算进来（它的蕾克拉展示 buff 叫 `ChefKelaPower`，同样每帧对齐；
            //   下面那段「清冷却」只对那 4 只蕾忍有意义 ⇒ 单独用 IsNinjaBoss 判）。
            if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return;
            var shadow = boss.Shadow;
            var creature = boss.Creature;
            if (shadow == null || creature == null) return;
            int real = ReadKela(shadow);
            if (real < 0) return;

            // ★★ v0.2.1362（用户 2026-12-17）：「1、2 回合能连着触发，但第三回合不行」⇒ 上一版的
            //   「开局窗口（她第 2 回合之前）里每帧清冷却」把**第 1 回合触发后刚进的 3 回合冷却**又抹掉了，
            //   所以第 2 回合还能再触发。现在改成：**整场战斗只在最开始清一次**（`ClearedThisFight`），
            //   之后完全交给附属自己滚动（触发 → 剩 2 → 剩 1 → 再触发）。
            try
            {
                if (NinjaBossRules.IsNinjaFamilyBoss(boss) && !ClearedThisFight.Contains(boss))
                {
                    bool alive = false;
                    try { alive = boss.Creature != null; } catch { alive = false; }
                    if (alive)
                    {
                        ClearedThisFight.Add(boss);
                        ResetCooldown(boss);
                    }
                }
            }
            catch { /* 忽略 */ }

            // ★ v0.2.1367（用户 2026-12-17：「去掉 5 的上限」）：蕾克拉本身没上限
            //   （LexNinja2 注册时 HardMax = 999999999），之前那个 5 是附属账本 + 我这里 clamp 出来的。
            //   现在直接按真实值写，只在姆忍那种「锁 999」的情况下封顶 999。
            int shown = real >= 999 ? 999 : Math.Max(0, real);
            PowerModel? kela = null;
            try
            {
                foreach (var p in creature.Powers)
                {
                    // 那 4 只蕾忍挂的是附属的 `KelaPower`，厨忍挂的是它自己的 `ChefKelaPower`（同一个数字），
                    // 我们自己 native 化的蕾忍挂的是 `KelaPower` ⇒ 按名字包含 `KelaPower` 认
                    if (p == null) continue;
                    var tn = p.GetType().Name;
                    if (tn == "KelaPower" || tn == "ChefKelaPower" || tn == "KelaPower") { kela = p; break; }
                }
            }
            catch { /* 忽略 */ }
            if (kela == null) return;      // 还没挂上那个 buff（第 1 回合由附属挂）

            int cur = 0;
            try { cur = (int)kela.Amount; } catch { cur = -1; }
            if (cur == shown) return;

            try { kela.SetAmount(shown, false); } catch { /* 忽略 */ }
            if (!Mirrored.TryGetValue(boss, out var last) || last != shown)
            {
                Mirrored[boss] = shown;
                if (_logs++ < 60) Log($"显示对齐：KelaPower {cur} → {shown}（LexKela={real}）");
            }
        }
        catch { /* 纯显示 */ }
    }

    // ── ③ 藕盒 + 回合返还（她回合开始时）────────────────────────────────────
    [HarmonyPatch(typeof(CharBossMonster), "PrepareTurn")]
    internal static class NinjaKelaTurnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(CharBossMonster __instance)
        {
            try { TurnStart(__instance); }
            catch (Exception e) { Log("回合开始处理蕾克拉失败: " + e.Message); }
        }
    }

    internal static void TurnStart(CharBossMonster? boss)
    {
        // ★ v0.2.1379：厨忍也走这套（藕盒开战 +2 / 回合返还 1 点）
        if (boss == null || !NinjaBossRules.IsNinjaFamilyBoss(boss)) return;
        var shadow = boss.Shadow;
        if (shadow == null) return;

        // ⓐ 战斗开始：藕盒给 **2** 点（附属的 LotusBox 变量读得到就按它，读不到按 2）
        if (!LotusGiven.TryGetValue(boss, out var given) || !given)
        {
            LotusGiven[boss] = true;
            var lotus = FindRelic(boss, "LotusBox");
            if (lotus != null)
            {
                EnsureReflection();
                int amount = ExtVarInt(lotus.DynamicVars, _lexKelaExt);
                if (amount <= 0) amount = 2;
                Gain(shadow, amount, lotus);
                Log($"藕盒：战斗开始 +{amount} 点蕾克拉（现 {ReadKela(shadow)}）");
            }
            // ⓑ ⚠ v0.2.1362：这里**不再**清冷却 —— 她第 1 个回合开始时，玩家回合 1 的结算（Judge）已经跑过了，
            //   若那一刻刚触发过（cd=3），在这里再清一次就把冷却抹掉了。冷却的清零统一放在 `Mirror` 里、整场只清一次。
        }

        // ⓑ′ 回合计数（只用来判断「还在开局窗口里」，见 Mirror 里的冷却清零）。
        //    ⚠ v0.2.1361（用户 2026-12-17：「他的特殊效果『我们谁也别还手』的冷却呢？」）：
        //    在 TurnStart 里清冷却会把**触发后刚进的 3 回合冷却**也一起清掉（日志实证：两次「触发」之间
        //    一条「冷却中」都没有）⇒ 改到 `Mirror`（每帧）里，且**只在她还没到自己第 2 回合之前**清，
        //    这样第 1 回合能正常判定，从第 2 回合起冷却照附属原样滚动。
        TurnsSeen.TryGetValue(boss, out var seen);
        TurnsSeen[boss] = seen + 1;

        // ⓑ″ ★ v0.2.1398（用户 2026-12-18：「他似乎并没有通过核子炎龙正常的获得蕾克拉」）：
        //   核子炎龙的 `NuclearDragonPower` 是「回合开始 +N 蕾克拉、回合结束清空蕾克拉」。
        //   原版那两笔分别写在 `BeforeHandDraw`（玩家抽牌前）与 `AfterSideTurnEnd`（侧回合结束）上：
        //   · `AfterSideTurnEnd` 对影子玩家**会**跑（清空是真发生了 —— 用户实测看见了）；
        //   · `BeforeHandDraw` 是**玩家抽牌**那条流水线的钩子，而我们的手牌是剧本每回合重建的、**根本不打抽牌**
        //     ⇒ 那 +N 从来没发生。这里在「她回合开始」时自己补一次（每回合只补一次）。
        GrantNuclearDragon(shadow, boss);

        // ⓒ 上一回合没花过蕾克拉 ⇒ +1（官方文案：「若本回合没有使用蕾克拉，回合结束时获得 1 点」）
        int now = ReadKela(shadow);
        if (TurnStartKela.TryGetValue(boss, out var before) && before >= 0 && now >= 0)
        {
            // ★ v0.2.1367：去掉 5 的上限（原来 `now < KelaMax` 会让满 5 之后不再回 +1）
            if (now >= before)
            {
                Gain(shadow, 1, null);
                Log($"上一回合没花蕾克拉 ⇒ +1（{now} → {ReadKela(shadow)}）");
                now = ReadKela(shadow);
            }
        }
        TurnStartKela[boss] = now;
        // ★ v0.2.1398：本轮蕾克拉变动（藕盒 / 核子炎龙 / 返还）之后立刻把徽章数字对齐 ——
        //   原来只能等下一帧的 `Mirror`，用户看着像「没立刻同步」。
        try { Mirror(boss); } catch { /* 纯显示 */ }
    }

    /// <summary>
    /// **核子炎龙的能力**（`NuclearDragonPower`）：她回合开始时获得「能力层数」点蕾克拉。
    /// 只对「身上真有这颗 Power」的 Boss 生效；同一个 Boss 同一回合只补一次。
    /// </summary>
    private static void GrantNuclearDragon(Player shadow, CharBossMonster boss)
    {
        try
        {
            PowerModel? power = null;
            var creature = boss.Creature;
            if (creature != null)
            {
                foreach (var p in creature.Powers)
                {
                    if (p == null) continue;
                    if (p.GetType().Name != "NuclearDragonPower") continue;
                    power = p;
                    break;
                }
            }
            if (power == null) return;
            int amount = 0;
            try { amount = (int)power.Amount; } catch { amount = 0; }
            if (amount <= 0) return;
            if (NuclearDragonGranted.TryGetValue(boss, out var lastTurn) && lastTurn == TurnsSeen.GetValueOrDefault(boss)) return;
            NuclearDragonGranted[boss] = TurnsSeen.GetValueOrDefault(boss);

            int before = ReadKela(shadow);
            Gain(shadow, amount, power);
            Log($"核子炎龙：回合开始 +{amount} 点蕾克拉（{before} → {ReadKela(shadow)}）");
        }
        catch (Exception e) { Log("核子炎龙 +蕾克拉失败: " + e.Message); }
    }

    /// <summary>「核子炎龙的 +蕾克拉」这一回合补过没有（每只 Boss 记上一次补的是第几回合）。</summary>
    private static readonly Dictionary<CharBossMonster, int> NuclearDragonGranted = new();

    // ── ④ 科学忍具（Science 关键字）：费用 = 原费 − 当前蕾克拉 ────────────────
    private static readonly Dictionary<string, object?> NinjaKeywords = new(StringComparer.Ordinal);

    /// <summary>这张牌带不带蕾忍模组的某个关键字（`Science` / `Hand` / `Blade` / `RenShu`）。</summary>
    private static bool HasNinjaKeyword(CardModel? card, string field)
    {
        try
        {
            if (card == null) return false;
            if (!NinjaKeywords.TryGetValue(field, out var kw) || kw == null)
            {
                var t = NinjaTypes.T("NinjaKeyword");
                kw = t?.GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                NinjaKeywords[field] = kw;
            }
            if (kw == null) return false;
            var keywords = card.Keywords;
            if (keywords == null) return false;
            foreach (var k in keywords) if (k != null && k.Equals(kw)) return true;
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>「科学忍具」（`NinjaKeyword.Science`）—— 这类牌的费用会被当前蕾克拉抵掉。</summary>
    internal static bool IsScienceCard(CardModel? card) => HasNinjaKeyword(card, "Science");

    /// <summary>这张牌自己会给多少点蕾克拉（`DynamicVars.LexKela()`；X 费牌是「每次 1 点」，调用方乘 X）。</summary>
    internal static int KelaGainOf(CardModel? card)
    {
        try
        {
            EnsureReflection();
            if (card == null || _lexKelaExt == null) return 0;
            int v = ExtVarInt(card.DynamicVars, _lexKelaExt);
            return v > 0 ? v : 0;
        }
        catch { return 0; }
    }

    /// <summary>把附属 `NinjaBossState.Cooldown` 清零并把能力层数写回 0（战斗开始时用）。</summary>
    private static void ResetCooldown(CharBossMonster boss)
    {
        try
        {
            // ★ v0.2.1383：**我们自己的蕾忍 Boss**（native port 之后）—— 冷却记在 `NinjaStates.Of(boss)` 里
            if (NinjaBossRules.IsNativeNinjaBoss(boss))
            {
                var own = NinjaStates.Of(boss);
                if (own.Cooldown != 0)
                {
                    Log($"我们谁也别还手：战斗开始把冷却从 {own.Cooldown} 清成 0");
                    own.Cooldown = 0;
                }
                LexBladeNinjaMechanics.SetCooldown(boss, 0);
                return;
            }

            var states = FindType("CharBossesNinja.NinjaStates");
            var state = states?.GetMethod("Of", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                              ?.Invoke(null, new object?[] { boss });
            if (state != null)
            {
                var f = state.GetType().GetField("Cooldown", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null && f.GetValue(state) is int cd && cd != 0)
                {
                    f.SetValue(state, 0);
                    Log($"我们谁也别还手：战斗开始把冷却从 {cd} 清成 0");
                }
            }
            var status = FindType("CharBossesNinja.BossStatus");
            status?.GetMethod("SetCooldown", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                  ?.Invoke(null, new object?[] { boss, 0 });
        }
        catch { /* 忽略 */ }
    }

    private static Type? FindType(string fullName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static RelicModel? FindRelic(CharBossMonster boss, string typeName)
    {
        try
        {
            var relics = boss.Shadow?.Relics;
            if (relics == null) return null;
            foreach (var r in relics) if (r != null && r.GetType().Name == typeName) return r;
        }
        catch { /* 忽略 */ }
        return null;
    }

    private static void Log(string message)
    {
        try { Logger.Log("[CharBoss] 蕾克拉：" + message); } catch { /* 忽略 */ }
    }
}
