using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace CharacterBosses.Core;

/// <summary>
/// 「**涅奥的祝福**」玩家版的特殊效果表（用户 2026-11-30 的口述，逐条见
/// <c>docs/plans/neow-blessing-player.md</c> §1）。
///
/// 口径：
///   · **buff（power）类**：每一场战斗开始时按「当前层数」重新给（战斗结束自然消失）；
///   · **遗物 / 卡牌 / 初始遗物替换**：一次性的，某一层第一次触发时给一次（幂等，重复进出存档不会叠加）；
///   · **层数 = 当前幕**：拾起给 1 层，进第二幕叠 2 层，进第三幕叠 3 层（用户：「是叠加的」）；
///   · 愚者特殊：每层 +1 层「神话形态」（1 幕 1 层 / 2 幕 2 层 / 3 幕 3 层）。
///
/// ⚠ 「地狱狂徒」「计划妥当」这类是**不可叠加的 buff**（`PowerStackType.Single`），
///   按用户口径「只有有和没有」⇒ 一律按 **1 层** 施加，原版自己会让它不叠加。
/// </summary>
internal static class NeowBlessingPlayer
{
    /// <summary>一条效果。</summary>
    internal struct Effect
    {
        internal EffectKind Kind;
        internal string Entry;        // power / card / relic 的 entry（大写蛇形）
        internal int Amount;          // power 层数
        internal string? Enchantment; // 卡牌附魔 entry（「注能」= IMBUED）
        internal Special Special;     // 需要我们自己实现的那几条

        internal static Effect Power(string entry, int amount) => new() { Kind = EffectKind.Power, Entry = entry, Amount = amount };
        internal static Effect Card(string entry, string? enchant = null) => new() { Kind = EffectKind.Card, Entry = entry, Enchantment = enchant };
        internal static Effect Relic(string entry) => new() { Kind = EffectKind.Relic, Entry = entry };
        internal static Effect ReplaceStarter(string entry) => new() { Kind = EffectKind.ReplaceStarterRelic, Entry = entry };
        internal static Effect Custom(Special which) => new() { Kind = EffectKind.Custom, Special = which };
    }

    internal enum EffectKind { Power, Card, Relic, ReplaceStarterRelic, Custom }

    /// <summary>需要本模组自己实现的效果（原版没有现成 power）。</summary>
    internal enum Special
    {
        None = 0,
        /// <summary>猎人 2 层：每回合开始，手牌里耗能最高的一张牌本回合耗能在 0~3 随机。</summary>
        SilentRandomCost,
        /// <summary>机器人 2 层：每生成 5 个球获得 1 集中（可见 buff「彩虹」）。</summary>
        DefectOrbFocus,
        /// <summary>战士 3 层：每当给予易伤时给予 1 层虚弱。</summary>
        IroncladVulnWeak,
        /// <summary>机器人 3 层：每回合首次抽到状态牌时消耗它并 +1 费 +1 抽（可见 buff「燃料」）。</summary>
        DefectStatusDraw,
        /// <summary>机器人 3 层：每打出一张能力牌获得 1 集中（可见 buff「好奇」）。</summary>
        DefectPowerFocus,
    }

    // ── 角色识别 ───────────────────────────────────────────────────────────

    /// <summary>把玩家角色归一成表里的 key（SILENT / IRONCLAD / DEFECT / REGENT / NECROBINDER / WATCHER / FOOL）。</summary>
    internal static string CharacterKeyOf(Player? player)
    {
        try
        {
            var ch = player?.Character;
            if (ch == null) return string.Empty;
            string entry;
            try { entry = ch.Id.Entry ?? string.Empty; } catch { entry = string.Empty; }
            string name = ch.GetType().Name;

            if (entry.Contains("WATCHER", StringComparison.OrdinalIgnoreCase) || name.Contains("Watcher", StringComparison.OrdinalIgnoreCase))
                return "WATCHER";
            if (entry.Contains("FOOL", StringComparison.OrdinalIgnoreCase) || name.Contains("Fool", StringComparison.OrdinalIgnoreCase)
                || entry.Contains("TAROT", StringComparison.OrdinalIgnoreCase) || name.Contains("Tarot", StringComparison.OrdinalIgnoreCase))
                return "FOOL";
            if (entry.Contains("SILENT", StringComparison.OrdinalIgnoreCase) || name.Contains("Silent", StringComparison.OrdinalIgnoreCase))
                return "SILENT";
            if (entry.Contains("IRONCLAD", StringComparison.OrdinalIgnoreCase) || name.Contains("Ironclad", StringComparison.OrdinalIgnoreCase))
                return "IRONCLAD";
            if (entry.Contains("DEFECT", StringComparison.OrdinalIgnoreCase) || name.Contains("Defect", StringComparison.OrdinalIgnoreCase))
                return "DEFECT";
            if (entry.Contains("REGENT", StringComparison.OrdinalIgnoreCase) || name.Contains("Regent", StringComparison.OrdinalIgnoreCase))
                return "REGENT";
            if (entry.Contains("NECRO", StringComparison.OrdinalIgnoreCase) || name.Contains("Necrobinder", StringComparison.OrdinalIgnoreCase))
                return "NECROBINDER";
            return string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>当前层数（= 幕数，钳到 1..3）。</summary>
    internal static int LayersFor(Player? player)
    {
        try
        {
            var run = player?.RunState;
            if (run == null) return 1;
            int act = run.CurrentActIndex + 1;   // 0 起
            return Math.Clamp(act, 1, 3);
        }
        catch { return 1; }
    }

    /// <summary>
    /// 这位是不是**真人玩家**（而不是本模组的「影子玩家」= 角色 Boss，或随从）。
    ///
    /// 判据：`Creature.Monster == null`。影子玩家背后挂着一只 <c>CharBossMonster</c>，
    /// 所以 Boss 那边一律返回 false —— 这件遗物 Boss 也带（用来解释高血量），
    /// 但**玩家版特殊效果只给真人**。
    /// </summary>
    internal static bool IsRealPlayer(Player? player)
    {
        try
        {
            var creature = player?.Creature;
            if (creature == null || !creature.IsAlive) return false;
            if (creature.Monster != null) return false;      // 影子玩家 / Boss / 怪物
            bool pet = false;
            try { pet = creature.IsPet; } catch { /* 读不到就按不是宠物 */ }
            return !pet;
        }
        catch { return false; }
    }

    /// <summary>
    /// 这个角色能不能吃「涅奥的祝福」（用户 2026-11-30：「如果使用的是**原版角色或观者**」）。
    /// 愚者也给（效果表里专门有愚者那一行）。
    /// </summary>
    internal static bool IsSupportedCharacter(Player? player)
    {
        string key = CharacterKeyOf(player);
        return key is "SILENT" or "IRONCLAD" or "DEFECT" or "REGENT" or "NECROBINDER" or "WATCHER" or "FOOL";
    }

    // ── 效果表（用户原话见 docs/plans/neow-blessing-player.md §2）────────────────

    internal static List<Effect> EffectsOf(string character, int layer)    {
        var list = new List<Effect>();
        switch (character)
        {
            case "SILENT":
                // ★ v0.2.1033（用户 2026-12-01：「削弱猎人和观者的玩家版特殊效果强度」）
                //   1 层：4 群蛇形态 + 1 必备工具（原 6 + 1）
                //   2 层：2 毒雾 + 1 涂毒 + 随机耗能规则（原 3 毒雾 + 2 涂毒）
                //   3 层：计划妥当 + **药水腰带** + 4 精准（原 计划妥当 + 6 精准 + 炼金箱）
                if (layer >= 1)
                {
                    list.Add(Effect.Power("SERPENT_FORM_POWER", 4));
                    list.Add(Effect.Power("TOOLS_OF_THE_TRADE_POWER", 1));
                }
                if (layer >= 2)
                {
                    list.Add(Effect.Power("NOXIOUS_FUMES_POWER", 2));
                    list.Add(Effect.Power("ENVENOM_POWER", 1));
                    list.Add(Effect.Custom(Special.SilentRandomCost));
                }
                if (layer >= 3)
                {
                    list.Add(Effect.Power("WELL_LAID_PLANS_POWER", 1));
                    list.Add(Effect.Relic("POTION_BELT"));       // 药水腰带
                    list.Add(Effect.Power("ACCURACY_POWER", 4));
                }
                break;

            case "IRONCLAD":
                // ★ v0.2.1043（用户 2026-12-03：削弱战士）
                //   1 层：不变
                //   2 层：**少给 1 层撕裂**（2 → 1）
                //   3 层：原来的「腐化 + 易伤→虚弱」改成
                //     · 「冠军腰带」= 每当你给予易伤时给予 1 层虚弱（独立可见 buff）
                //     · 3 无惧疼痛（FEEL_NO_PAIN_POWER）
                //     · 卡组里塞一张**王室认证**附魔的「添柴」（STOKE + ROYALLY_APPROVED）
                if (layer >= 1)
                {
                    list.Add(Effect.Power("AGGRESSION_POWER", 1));
                    list.Add(Effect.Power("HELLRAISER_POWER", 1));
                }
                if (layer >= 2)
                {
                    list.Add(Effect.Power("JUGGLING_POWER", 1));
                    list.Add(Effect.Power("STAMPEDE_POWER", 1));
                    list.Add(Effect.Power("RUPTURE_POWER", 1));           // 撕裂：2 → 1
                }
                if (layer >= 3)
                {
                    list.Add(Effect.Custom(Special.IroncladVulnWeak));    // 冠军腰带（可见 buff）
                    list.Add(Effect.Power("FEEL_NO_PAIN_POWER", 3));      // 无惧疼痛 ×3
                    list.Add(Effect.Card("STOKE", "ROYALLY_APPROVED"));   // 添柴（王室认证附魔）
                }
                break;

            case "DEFECT":
                if (layer >= 1)
                {
                    list.Add(Effect.ReplaceStarter("INFUSED_CORE"));
                    list.Add(Effect.Relic("SYMBIOTIC_VIRUS"));
                }
                if (layer >= 2)
                {
                    list.Add(Effect.Power("ARTIFACT_POWER", 3));
                    list.Add(Effect.Custom(Special.DefectOrbFocus));
                }
                if (layer >= 3)
                {
                    // ★ v0.2.1038（用户 2026-12-02：削弱机器人）
                    //   原来是 6 集中 + 1 偏执 + 注能羽化 + 状态牌换资源。
                    //   现在：**去掉 FOCUS_POWER 6 与 BIASED_COGNITION_POWER 1**，
                    //   换成两条**可见 buff**：
                    //     · 好奇（每打出一张能力牌 +1 集中）
                    //     · 燃料（每回合首次抽到状态牌 ⇒ 消耗掉，+1 能量 +1 抽牌）
                    //   卡组那张「注能羽化」保留。
                    list.Add(Effect.Custom(Special.DefectPowerFocus));   // 好奇
                    list.Add(Effect.Custom(Special.DefectStatusDraw));   // 燃料
                    list.Add(Effect.Card("METAMORPHOSIS", "IMBUED"));     // 羽化（注能）
                }
                break;

            case "REGENT":
                // ★ v0.2.1036（用户 2026-12-01：削弱储君）
                //   1 层：不变（卡组一张「注能轰击」）
                //   2 层：1 封印王座 + 7 熔炉 → **1 王之凝视 + 5 熔炉**，卡组一张「**王室认证**附魔的冲锋！！」
                //   3 层：1 光谱偏移 + 4 黑洞 → **1 光谱偏移 + 3 黑洞**，卡组一张「**注能**抉择，抉择」
                if (layer >= 1) list.Add(Effect.Card("BOMBARDMENT", "IMBUED"));
                if (layer >= 2)
                {
                    list.Add(Effect.Power("MONARCHS_GAZE_POWER", 1));            // 王之凝视
                    list.Add(Effect.Power("FURNACE_POWER", 5));                  // 熔炉
                    list.Add(Effect.Card("CHARGE", "ROYALLY_APPROVED"));         // 冲锋！！（王室认证附魔）
                }
                if (layer >= 3)
                {
                    list.Add(Effect.Power("SPECTRUM_SHIFT_POWER", 1));
                    list.Add(Effect.Power("BLACK_HOLE_POWER", 3));
                    list.Add(Effect.Card("DECISIONS_DECISIONS", "IMBUED"));     // 抉择，抉择（注能附魔）
                }
                break;

            case "NECROBINDER":
                // ★ v0.2.1034（用户 2026-12-01：「亡灵契约师的也削弱」）
                //   1 层：13 血肉戏法 + 9 倒数计时 → **9 血肉戏法 + 6 倒数计时**
                //   2 层：不变（1 虚空之唤 + 遗物葬礼面具）
                //   3 层：环绕轨道 + 注能死者苏生 → **4 钙化 + 卡组里一张「王室认证附魔的预借时间」**
                if (layer >= 1)
                {
                    list.Add(Effect.Power("SLEIGHT_OF_FLESH_POWER", 9));
                    list.Add(Effect.Power("COUNTDOWN_POWER", 6));
                }
                if (layer >= 2)
                {
                    list.Add(Effect.Power("CALL_OF_THE_VOID_POWER", 1));
                    list.Add(Effect.Relic("FUNERARY_MASK"));
                }
                if (layer >= 3)
                {
                    list.Add(Effect.Power("CALCIFY_POWER", 4));                    // 钙化
                    list.Add(Effect.Card("BORROWED_TIME", "ROYALLY_APPROVED"));   // 预借时间（王室认证附魔）
                }
                break;

            case "WATCHER":
                // ★ v0.2.1033：1 层 3/3/3（原 4/4/4）；2 层不变；3 层 50 欧米伽 + 2 猛虎下山 + 2 虔信（原 60/2/3）
                if (layer >= 1)
                {
                    list.Add(Effect.Power("STRENGTH_POWER", 3));
                    list.Add(Effect.Power("DEXTERITY_POWER", 3));
                    list.Add(Effect.Power("WATCHER-FORESIGHT_POWER", 3));
                }
                if (layer >= 2)
                {
                    list.Add(Effect.Power("WATCHER-ESTABLISHMENT_POWER", 1));
                    list.Add(Effect.Power("WATCHER-MASTER_REALITY_POWER", 1));
                }
                if (layer >= 3)
                {
                    list.Add(Effect.Power("WATCHER-OMEGA_POWER", 50));
                    list.Add(Effect.Power("WATCHER-RUSHDOWN_POWER", 2));
                    list.Add(Effect.Power("WATCHER_FAITH_POWER", 2));
                }
                break;

            case "FOOL":
                // 愚者：每层 +1 层神话形态（1 幕 1 层 / 2 幕 2 层 / 3 幕 3 层）
                list.Add(Effect.Power("MYTHIC_FORM_POWER", Math.Clamp(layer, 1, 3)));
                break;
        }
        return list;
    }

    // ── 施加 ───────────────────────────────────────────────────────────────

    /// <summary>
    /// 战斗开始时按「当前层数」把**所有 buff**（power + 我们自己的规则）重新挂一遍。
    /// 遗物 / 卡牌这类一次性 эффект 不在这里处理（见 <see cref="GrantPermanentAsync"/>）。
    /// </summary>
    internal static async System.Threading.Tasks.Task ApplyBuffsAsync(Player? player,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext? ctx)
    {
        try
        {
            if (player?.Creature == null || !player.Creature.IsAlive) return;
            // ★ v0.2.1029（用户截图：**Boss 身上也挂了群蛇形态 + 必备工具**）：
            //   `Relics/NeowBlessing` 是所有角色 Boss 都随身携带的那件遗物（用来解释高血量），
            //   它的 `BeforeCombatStart` 也会走到这里 ⇒ 以前**影子玩家（Boss）**也被算成了「玩家版」，
            //   于是一只静默猎手 Boss 白白吃到了「必备工具 + 群蛇形态」。
            //   玩家版只给**真人**（`Creature.Monster == null`；影子玩家/Boss 的 Monster 非空）。
            if (!IsRealPlayer(player)) return;
            string key = CharacterKeyOf(player);
            if (key.Length == 0) return;
            int layers = LayersFor(player);

            var useCtx = ctx ?? new MegaCrit.Sts2.Core.GameActions.Multiplayer.BlockingPlayerChoiceContext();
            int applied = 0, custom = 0;

            // ★ v0.2.1030（用户：「到了第二层第一层的 buff 应该是保留而不是翻倍 ——
            //   还是 6 群蛇 1 必备工具，然后额外加上 2 层的，不是 12 群蛇 2 必备工具」）：
            //   以前是「把 1..当前幕每一层都跑一遍」⇒ 同一个能力被重复挂（群蛇形态 Counter 会累加）。
            //   现在先**按 entry 归并、取最大值**（不求和），再各挂一次：
            //     · 1 层给了群蛇 6 ⇒ 二幕仍是 6（不是 12），二幕自己那几项另外加上；
            //     · 愚者的神话形态正好是「每层 +1」（第 N 层那张写的数量就是 N）⇒ 取最大自然得到 N。
            var merged = new Dictionary<string, int>(StringComparer.Ordinal);
            var order = new List<string>();
            var specials = new List<Special>();

            for (int layer = 1; layer <= layers; layer++)
            {
                foreach (var effect in EffectsOf(key, layer))
                {
                    if (effect.Kind == EffectKind.Power)
                    {
                        if (string.IsNullOrEmpty(effect.Entry)) continue;
                        if (merged.TryGetValue(effect.Entry, out int oldAmount))
                        {
                            if (effect.Amount > oldAmount) merged[effect.Entry] = effect.Amount;
                        }
                        else
                        {
                            merged[effect.Entry] = effect.Amount;
                            order.Add(effect.Entry);
                        }
                    }
                    else if (effect.Kind == EffectKind.Custom && effect.Special != Special.None)
                    {
                        if (!specials.Contains(effect.Special)) specials.Add(effect.Special);
                    }
                }
            }

            foreach (var entry in order)
            {
                if (await ApplyPowerAsync(player, useCtx, entry, merged[entry])) applied++;
            }
            foreach (var which in specials)
            {
                if (await ApplySpecialAsync(player, useCtx, which, layers)) custom++;
            }

            Logger.Log($"[CharBoss] 涅奥的祝福：{key} 第 {layers} 层，战斗开始挂上 {applied} 个能力 + {custom} 条专属规则" +
                       "（层数按「取最大值」叠加，不翻倍）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福：战斗开始效果失败（忽略）: " + e.Message); }
    }

    /// <summary>一次性部分（遗物 / 卡牌 / 初始遗物替换）：幂等，重复调用不会叠加。</summary>
    internal static async System.Threading.Tasks.Task GrantPermanent(Player? player)
    {
        try
        {
            if (player?.Creature == null) return;
            // ★ v0.2.1029：同上 —— 一次性效果（卡牌 / 遗物 / 初始遗物替换）也只给真人，
            //   不能落到随身携带这件遗物的角色 Boss 身上。
            if (!IsRealPlayer(player)) return;
            string key = CharacterKeyOf(player);
            if (key.Length == 0) return;
            int layers = LayersFor(player);

            for (int layer = 1; layer <= layers; layer++)
            {
                foreach (var effect in EffectsOf(key, layer))
                {
                    switch (effect.Kind)
                    {
                        case EffectKind.Relic: await GrantRelicAsync(player, effect.Entry); break;
                        case EffectKind.ReplaceStarterRelic: ReplaceStarterRelic(player, effect.Entry); break;
                        case EffectKind.Card: GrantCard(player, effect.Entry, effect.Enchantment); break;
                    }
                }
            }
        }
        catch (Exception e) { Logger.Log("[CharBoss] 涅奥的祝福：一次性效果失败（忽略）: " + e.Message); }
    }

    // ── 具体施加的底层实现 ─────────────────────────────────────────────────

    private static async System.Threading.Tasks.Task<bool> ApplyPowerAsync(Player player,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx, string entry, int amount)
    {
        try
        {
            var type = ModelLookup.PowerTypeByEntry(entry);
            if (type == null)
            {
                Logger.Log($"[CharBoss] 涅奥的祝福：找不到能力 {entry}（可能没装对应模组）⇒ 跳过这一项");
                return false;
            }

            // ★ v0.2.1028（用户实机：「我群蛇和必备工具呢」）：
            //   以前是「`ModelDb.GetId` → `GetById<PowerModel>` → `ToMutable(amount)` → `PowerCmd.Apply(power, …)`」，
            //   实机报 `Object reference not set to an instance of an object`（两条能力全挂不上）。
            //   改成走**泛型 `PowerCmd.Apply<TPower>`**（本项目其它地方挂能力全走这条，例如
            //   `BossHookBridge.ApplySpecialPower`）—— 由原版自己从 ModelDb 造实例，不需要我们手工 ToMutable。
            var apply = ApplyMethod.Value;
            if (apply == null)
            {
                Logger.Log("[CharBoss] 涅奥的祝福：找不到 PowerCmd.Apply<T> 泛型重载 ⇒ 跳过");
                return false;
            }
            var closed = apply.MakeGenericMethod(type);
            var task = closed.Invoke(null, new object?[] { ctx, player.Creature, (decimal)amount, player.Creature, null, false })
                       as System.Threading.Tasks.Task;
            if (task != null) await task;
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 涅奥的祝福：挂 {entry} ×{amount} 失败: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// `PowerCmd.Apply&lt;TPower&gt;(PlayerChoiceContext, Creature, decimal, Creature, CardModel, bool)` 的泛型定义
    /// （只找一次）：我们拿到的能力是**运行期解析出来的 Type**，只能用反射闭合泛型。
    /// </summary>
    private static readonly Lazy<System.Reflection.MethodInfo?> ApplyMethod = new(() =>
    {
        try
        {
            foreach (var m in typeof(MegaCrit.Sts2.Core.Commands.PowerCmd)
                         .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (m.Name != "Apply" || !m.IsGenericMethodDefinition) continue;
                var ps = m.GetParameters();
                if (ps.Length != 6) continue;
                if (ps[0].ParameterType != typeof(MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext)) continue;
                if (ps[1].ParameterType != typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature)) continue;
                if (ps[2].ParameterType != typeof(decimal)) continue;
                if (ps[5].ParameterType != typeof(bool)) continue;
                return m;
            }
        }
        catch { /* 忽略 */ }
        return null;
    });

    private static async System.Threading.Tasks.Task<bool> ApplySpecialAsync(Player player,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext ctx, Special which, int layers)
    {
        try
        {
            // ★ v0.2.1031：只用**类型**（不要先 new 一个实例 —— 那会让这个 power 的 Id 在 ModelDb 里登记两次，
            //   实机日志：`ModelDb already contains ID POWER.SILENT_BLESSING_COST_POWER mapped to type …`）。
            var type = Powers.NeowBlessingSpecialPower.TypeOf(which);
            if (type == null) return false;

            // 幂等：身上已经挂着同一类专属规则就不再挂
            try
            {
                foreach (var has in player.Creature.Powers)
                {
                    if (has != null && has.GetType() == type) return true;
                }
            }
            catch { /* 读不到就不做幂等判断 */ }

            // 走泛型 `PowerCmd.Apply<TPower>`（拿 Type 闭合）：实例由原版从 ModelDb 造。
            var apply = ApplyMethod.Value;
            if (apply == null)
            {
                Logger.Log("[CharBoss] 涅奥的祝福：找不到 PowerCmd.Apply<T> 泛型重载 ⇒ 跳过专属规则");
                return false;
            }
            var task = apply.MakeGenericMethod(type)
                            .Invoke(null, new object?[] { ctx, player.Creature, 1m, player.Creature, null, false })
                       as System.Threading.Tasks.Task;
            if (task != null) await task;

            Logger.Log($"[CharBoss] 涅奥的祝福：挂上专属规则 {which}（第 {layers} 层）");
            return true;
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 涅奥的祝福：挂专属规则 {which} 失败: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// 给玩家一件遗物。**必须走原版 `RelicCmd.Obtain`**（用户 2026-12-01：「为啥给的遗物的贴图都不见了」）：
    /// 以前直接 `player.AddRelicInternal(...)` —— 遗物在数据里存在、tooltip 也有名字和描述，
    /// 但**遗物栏的图标节点没有被创建**，观感就是「贴图不见了」。
    /// `RelicCmd.Obtain` 是游戏自己的获取流程（注册进 run、建 UI 节点、跑 hook），索引传末尾即可。
    /// </summary>
    private static async System.Threading.Tasks.Task GrantRelicAsync(Player player, string entry)
    {
        try
        {
            if (HasRelic(player, entry)) return;                  // 幂等
            var type = ModelLookup.RelicTypeByEntry(entry);
            if (type == null) { Logger.Log($"[CharBoss] 涅奥的祝福：找不到遗物 {entry} ⇒ 跳过"); return; }
            var id = ModelDb.GetId(type);
            if (id == null) { Logger.Log($"[CharBoss] 涅奥的祝福：遗物 {entry} 没有 ModelId ⇒ 跳过"); return; }
            var relic = ModelDb.GetById<MegaCrit.Sts2.Core.Models.RelicModel>(id);
            if (relic == null) { Logger.Log($"[CharBoss] 涅奥的祝福：遗物 {entry} 取不到模型 ⇒ 跳过"); return; }

            // ★ v0.2.1034（用户 2026-12-01：「给的葬礼面具好像没有贴图，是 bug 吗?」）：
            //   以前这里用 `AddRelicInternal(…, -1, …)` —— 索引 -1 不是合法栏位，遗物会「在列表里但没有位置」，
            //   观感上就是**图标是空的**。现在按 `ShadowPlayerFactory` 同一套写法：索引 = 当前遗物数（追加到末尾），
            //   并把它的图标路径打进日志（下次一眼能看出是「没加上」还是「加上但贴图路径不对」）。
            int index = 0;
            try { index = player.Relics.Count; } catch { index = 0; }
            await MegaCrit.Sts2.Core.Commands.RelicCmd.Obtain(relic.ToMutable(), player, index);

            string icon;
            try { icon = relic.PackedIconPath ?? "?"; } catch (Exception e2) { icon = "读不到(" + e2.Message + ")"; }
            Logger.Log($"[CharBoss] 涅奥的祝福：获得遗物 {entry}（栏位 {index}，图标 {icon}）");
        }
        catch (Exception e) { Logger.Log($"[CharBoss] 涅奥的祝福：给遗物 {entry} 失败: {e.Message}"); }
    }

    private static bool HasRelic(Player player, string entry)
    {
        try
        {
            foreach (var relic in player.Relics)
            {
                if (relic == null) continue;
                string id;
                try { id = relic.Id.Entry; } catch { continue; }
                if (string.Equals(id, entry, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { /* 忽略 */ }
        return false;
    }

    /// <summary>把她的初始遗物换成指定遗物（用户：「初始遗物换成注能核心」）。</summary>
    private static void ReplaceStarterRelic(Player player, string entry)
    {
        try
        {
            if (HasRelic(player, entry)) return;                  // 已经换过
            var starter = player.Character?.StartingRelics;
            if (starter != null)
            {
                foreach (var proto in starter)
                {
                    if (proto == null) continue;
                    MegaCrit.Sts2.Core.Models.ModelId? rid = null;
                    try { rid = proto.Id; } catch { /* 忽略 */ }
                    if (rid == null) continue;
                    var old = player.GetRelicById(rid);
                    if (old == null) continue;
                    player.RemoveRelicInternal(old, true);
                    Logger.Log($"[CharBoss] 涅奥的祝福：初始遗物 {rid.Entry} 已移除（换成 {entry}）");
                    break;
                }
            }
            _ = GrantRelicAsync(player, entry);
        }
        catch (Exception e) { Logger.Log($"[CharBoss] 涅奥的祝福：替换初始遗物失败: {e.Message}"); }
    }

    private static void GrantCard(Player player, string entry, string? enchantment)
    {
        try
        {
            var type = ModelLookup.CardTypeByEntry(entry);
            if (type == null) { Logger.Log($"[CharBoss] 涅奥的祝福：找不到卡牌 {entry}（可能没装对应模组）⇒ 跳过"); return; }
            var id = ModelDb.GetId(type);
            if (id == null) { Logger.Log($"[CharBoss] 涅奥的祝福：卡牌 {entry} 没有 ModelId ⇒ 跳过"); return; }

            // 幂等：卡组里已经有一张同 entry 的就不再给（简化判断，见 docs 的说明）
            try
            {
                foreach (var card in player.Deck.Cards)
                {
                    if (card == null) continue;
                    string have;
                    try { have = card.Id.Entry; } catch { continue; }
                    if (string.Equals(have, entry, StringComparison.OrdinalIgnoreCase)) return;
                }
            }
            catch { /* 读不到卡组就当没有 */ }

            var canonical = ModelDb.GetById<CardModel>(id);
            if (canonical == null) { Logger.Log($"[CharBoss] 涅奥的祝福：卡牌 {entry} 取不到模型 ⇒ 跳过"); return; }
            var card2 = canonical.ToMutable();

            // ★ v0.2.1035（用户 2026-12-01：「为什么进先古之民有时候会卡住?」）：
            //   实机 godot.log 把因果钉死了 ——
            //   <code>
            //   MoveToMapCoordAction … completed with exception: NullReferenceException:
            //     at RunState.Contains(AbstractModel model)
            //     at RunState.IterateHookListeners(ICombatState)
            //     at STS2RitsuLib…ExpandOwnerHookListeners(IEnumerable`1 owners)
            //     at Hook.BeforeRoomEntered(IRunState, AbstractRoom)
            //   </code>
            //   也就是「进房间（先古之民）时遍历 hook 监听者」拿到一个 **null 模型** ⇒ 整条进房动作抛异常、卡住。
            //   元凶是这里：以前 `canonical.ToMutable()` 之后**没设 Owner**、还用 `Deck.AddInternal(card, -1, …)`
            //   （-1 不是合法槽位）⇒ 卡组里躺着一张「无主 / 无位置」的牌。
            //   现在按本项目其它地方（`DownfallCollectibleCompat.CreateCard`）的写法：先补 Owner，再按末尾索引插入。
            try { card2.Owner ??= player; } catch { /* 忽略 */ }

            if (!string.IsNullOrEmpty(enchantment))
            {
                try
                {
                    var enchType = ModelLookup.EnchantmentTypeByEntry(enchantment!);
                    var enchId = enchType == null ? null : ModelDb.GetId(enchType);
                    var ench = enchId == null ? null : ModelDb.GetById<EnchantmentModel>(enchId);
                    if (ench != null) card2.EnchantInternal(ench.ToMutable(), 1m);
                    else Logger.Log($"[CharBoss] 涅奥的祝福：附魔 {enchantment} 找不到 ⇒ 给原始版本");
                }
                catch (Exception e) { Logger.Log($"[CharBoss] 涅奥的祝福：附魔 {enchantment} 失败: {e.Message}"); }
            }

            int deckIndex = 0;
            try { deckIndex = player.Deck.Cards.Count; } catch { deckIndex = 0; }
            player.Deck.AddInternal(card2, deckIndex, false);
            string cardOwner;
            try { cardOwner = card2.Owner?.NetId.ToString() ?? "null"; } catch { cardOwner = "?"; }
            Logger.Log($"[CharBoss] 涅奥的祝福：卡组加入 {entry}（位置 {deckIndex}，Owner={cardOwner}）" +
                       (string.IsNullOrEmpty(enchantment) ? "" : $"（附魔 {enchantment}）"));
        }
        catch (Exception e) { Logger.Log($"[CharBoss] 涅奥的祝福：加卡 {entry} 失败: {e.Message}"); }
    }

    // ── 悬停提示：把这个角色「每层会给什么」写成可读文字（用户 2026-12-03） ────────

    /// <summary>
    /// 某一层**新增**的那几条效果的可读文字（名字取模型自己的 Title ⇒ 跟随语言）。
    /// 「每层」= 相对上一层多出来的部分，所以用 `EffectsOf(layer) − EffectsOf(layer-1)`。
    /// </summary>
    internal static string DescribeLayer(string character, int layer)
    {
        try
        {
            var own = LayerOnlyEffects(character, layer);
            var parts = new List<string>();
            foreach (var effect in own)
            {
                string text = DescribeEffect(effect);
                if (!string.IsNullOrWhiteSpace(text)) parts.Add(text);
            }
            if (parts.Count == 0) return "-";
            return string.Join(LocOr("NEOW_BLESSING.hover.sep", "、"), parts);
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 涅奥的祝福：写每层效果失败: " + e.Message);
            return "-";
        }
    }

    /// <summary>这个角色 1/2/3 层的完整悬停文字（每行一层）。</summary>
    internal static string DescribeAllLayers(string character)
    {
        var sb = new System.Text.StringBuilder();
        for (int layer = 1; layer <= 3; layer++)
        {
            string label = string.Format(LocOr("NEOW_BLESSING.hover.label", "第 {0} 层："), layer);
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(label).Append(DescribeLayer(character, layer));
        }
        return sb.ToString();
    }

    /// <summary>第 <paramref name="layer"/> 层**自己**新增的效果（去掉上一层已有的）。</summary>
    private static List<Effect> LayerOnlyEffects(string character, int layer)
    {
        var mine = EffectsOf(character, layer);
        if (layer <= 1) return mine;

        var below = EffectsOf(character, layer - 1);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var effect in below) keys.Add(EffectKey(effect));

        var result = new List<Effect>();
        foreach (var effect in mine)
        {
            if (keys.Contains(EffectKey(effect))) continue;      // 上一层已经有的不重复列
            result.Add(effect);
        }
        return result;
    }

    private static string EffectKey(Effect effect)
        => effect.Kind switch
        {
            EffectKind.Custom => "custom:" + effect.Special,
            _ => effect.Kind + ":" + effect.Entry + "/" + effect.Enchantment,
        };

    /// <summary>一条效果的名字（power 带层数）。</summary>
    private static string DescribeEffect(Effect effect)
    {
        switch (effect.Kind)
        {
            case EffectKind.Power:
            {
                string title = TitleOf(effect.Kind, effect.Entry);
                return effect.Amount > 1 ? $"{title} {effect.Amount}" : title;
            }
            case EffectKind.Card:
            {
                string title = TitleOf(effect.Kind, effect.Entry);
                if (!string.IsNullOrEmpty(effect.Enchantment))
                    title += "（" + TitleOf(EffectKind.Relic, effect.Enchantment) + "）";
                return title;
            }
            case EffectKind.Relic:
            case EffectKind.ReplaceStarterRelic:
                return TitleOf(effect.Kind, effect.Entry);
            case EffectKind.Custom:
                return LocOr(CustomTitleKey(effect.Special), effect.Special.ToString());
            default:
                return string.Empty;
        }
    }

    /// <summary>那几条「我们自己实现的规则」对应哪一条 powers 文案。</summary>
    private static string CustomTitleKey(Special special)
        => special switch
        {
            Special.SilentRandomCost => "SILENT_BLESSING_COST_POWER.title",
            Special.DefectOrbFocus => "DEFECT_BLESSING_ORB_POWER.title",
            Special.DefectPowerFocus => "DEFECT_BLESSING_FOCUS_POWER.title",
            Special.DefectStatusDraw => "DEFECT_BLESSING_STATUS_POWER.title",
            Special.IroncladVulnWeak => "IRONCLAD_CHAMPION_BELT_POWER.title",
            _ => string.Empty,
        };

    /// <summary>
    /// 某个 entry 的**本地化标题**。走 `ModelLookup` 找出类型 → `ModelDb.GetId` → 取规范模型的 Title；
    /// 任何一步失败就退回 entry 本身（绝不抛）。
    /// </summary>
    private static string TitleOf(EffectKind kind, string entry)
    {
        if (string.IsNullOrEmpty(entry)) return "?";
        try
        {
            switch (kind)
            {
                case EffectKind.Power:
                {
                    var type = ModelLookup.PowerTypeByEntry(entry);
                    var id = type == null ? null : ModelDb.GetId(type);
                    var model = id == null ? null : ModelDb.GetByIdOrNull<PowerModel>(id);
                    return Clean(model?.Title?.GetFormattedText(), entry);
                }
                case EffectKind.Card:
                {
                    var type = ModelLookup.CardTypeByEntry(entry);
                    var id = type == null ? null : ModelDb.GetId(type);
                    var model = id == null ? null : ModelDb.GetByIdOrNull<CardModel>(id);
                    // ⚠ `CardModel.Title` 是**已经格式化好的 string**（不像 Power/Relic 那样是 LocString）
                    return Clean(model?.Title, entry);
                }
                case EffectKind.Relic:
                case EffectKind.ReplaceStarterRelic:
                {
                    var type = ModelLookup.RelicTypeByEntry(entry);
                    var id = type == null ? null : ModelDb.GetId(type);
                    var model = id == null ? null : ModelDb.GetByIdOrNull<RelicModel>(id);
                    return Clean(model?.Title?.GetFormattedText(), entry);
                }
                default:
                {
                    // 附魔：先按附魔找，找不到再按遗物（兼容调用方只用 Relic 这个分支）
                    var enchType = ModelLookup.EnchantmentTypeByEntry(entry);
                    var enchId = enchType == null ? null : ModelDb.GetId(enchType);
                    var ench = enchId == null ? null : ModelDb.GetByIdOrNull<EnchantmentModel>(enchId);
                    string? text = null;
                    try { text = ench?.Title?.GetFormattedText(); } catch { /* 忽略 */ }
                    return Clean(text, entry);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Log($"[CharBoss] 涅奥的祝福：取 {entry} 的名字失败: {e.Message}");
            return entry;
        }
    }

    private static string Clean(string? text, string fallback)
        => string.IsNullOrWhiteSpace(text) ? fallback : text!;

    /// <summary>读一条本地化文案（读不到就用兜底）。悬停用的那几条走 **GetRawText**（它们带 `{0}` 占位符，
    /// 交给 SmartFormat 会报错，这里我们自己 string.Format）。</summary>
    private static string LocOr(string key, string fallback)
    {
        try
        {
            bool hover = key.StartsWith("NEOW_BLESSING.hover.", StringComparison.Ordinal);
            var loc = new MegaCrit.Sts2.Core.Localization.LocString(hover ? "relics" : "powers", key);
            string text = hover ? loc.GetRawText() : loc.GetFormattedText();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        catch { /* 忽略 */ }
        return fallback;
    }
}
