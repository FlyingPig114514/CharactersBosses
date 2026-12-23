using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Core;
using CharacterBosses.Encounters;

namespace CharacterBosses.Patches;

/// <summary>
/// 记录「这个玩家是被哪一只 Boss 打死的」——原版 `Hook.AfterDamageGiven` 是每次伤害结算后的钩子，
/// 参数里同时有 dealer / target / cardSource，正好够判断归属。见 <see cref="BossKillerTracker"/>。
/// </summary>
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageGiven))]
public static class BossKillerTrackPatch
{
    [HarmonyPostfix]
    public static void Postfix(Creature dealer, DamageResult results, Creature target, CardModel cardSource)
    {
        try { BossKillerTracker.Note(dealer, target, cardSource); }
        catch { /* 绝不影响战斗 */ }
    }
}

/// <summary>
/// 死亡提示按**凶手**显示（用户 2026-10-23）。
///
/// 原版 `EncounterModel.GetLossMessageFor(CharacterModel)` 的实现就是
/// <code>
/// var s = new LocString("encounters", Id.Entry + ".loss");
/// character.AddDetailsTo(s);
/// s.Add("encounter", Title);
/// return s;
/// </code>
/// 也就是说文案挂在**房间的遭遇**上。多人同场两只 Boss 时房间只有一个遭遇
/// ⇒ 死在第二只手里也会报主 Boss 的名字。
/// 这里在它返回之后换一份：用**打死你的那只 Boss 自己的遭遇**重造同样的 LocString。
/// 单人（凶手就是这一场的 Boss）时 `enc.Id == __instance.Id`，一个字节都不改 —— 零回归。
/// </summary>
[HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GetLossMessageFor))]
public static class BossLossMessageKillerPatch
{
    [HarmonyPostfix]
    public static void Postfix(EncounterModel __instance, CharacterModel character, ref LocString __result)
    {
        try
        {
            var boss = BossKillerTracker.KillerOf(character);
            if (boss == null) return;
            // ★ v0.2.788（用户 2026-11-19）：只有「这一格提示对应的就是记录凶手那一场战斗」才按凶手改。
            //   结算/历史界面会给本局**每一场**战斗各问一次，以前会把它们全部改写成同一个凶手
            //   ⇒ 「不同的几局都显示灵魂被亡灵契约师收走了」。
            if (!BossKillerTracker.IsDeathCombat(__instance?.Id)) return;

            var encounter = CharBossEncounters.EncounterForBoss(boss);
            if (encounter == null) return;
            if (Equals(encounter.Id, __instance?.Id)) return;      // 同一只：保持原版结果

            var message = new LocString("encounters", encounter.Id.Entry + ".loss");
            character?.AddDetailsTo(message);
            try { message.Add("encounter", encounter.Title); } catch { /* 拿不到标题就不加，文案本身已写死名字 */ }

            __result = message;
            Logger.Log($"[CharBoss] 死亡提示按凶手显示：{encounter.Id.Entry}" +
                       $"（本场遭遇是 {__instance?.Id.Entry}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 死亡提示按凶手显示失败（忽略）: " + e.Message);
        }
        finally
        {
            // ★ 用户 2026-11-14：「死于塔罗愚时，如果玩家角色的名字属于那张塔罗牌对应的角色，
            //   就把死亡提示改成 `[character]成为了愚者牌组中新的[对应卡牌]`」。
            //   这里统一做一次收尾（不管上面走的是哪条分支），只对**愚者的遭遇**生效。
            try { ApplyTarotMessage(__instance, character, ref __result); }
            catch (Exception e) { Logger.Log("[CharBoss] 塔罗死亡提示失败（忽略）: " + e.Message); }

            // ★ v0.2.1008（用户 2026-11-29）：「涂毒猎用『狩猎』杀死玩家时，死亡提示改成
            //   `{character} 成为了静默猎手卡组中一张新的稀有牌。`」
            try { ApplyHuntMessage(__instance, character, ref __result); }
            catch (Exception e) { Logger.Log("[CharBoss] 狩猎死亡提示失败（忽略）: " + e.Message); }

            // ★ v0.2.1053（用户 2026-12-04）：「回响斩击一网打尽」专属死亡提示
            try { ApplyEchoSweepMessage(__instance, character, ref __result); }
            catch (Exception e) { Logger.Log("[CharBoss] 回响斩击死亡提示失败（忽略）: " + e.Message); }

            // ★ v0.2.1381（用户 2026-12-17）：厨忍的败北彩蛋 —— 被「狂宴」或「暗魂影术黑字斩」斩杀时
            //   换成 `{character}竟成为了厨师长的食材。`（作者说「写了但是触发不了」；这里用我们自己的
            //   凶手 / 凶器记录重做一遍，见 ApplyChefCookedMessage）。
            try { ApplyChefCookedMessage(__instance, character, ref __result); }
            catch (Exception e) { Logger.Log("[CharBoss] 厨忍败北彩蛋失败（忽略）: " + e.Message); }
        }
    }

    /// <summary>
    /// **厨忍的败北彩蛋**（用户 2026-12-17 转述作者的话：「狂宴和黑字斩彩蛋写了但是触发不了」「技术力不够」）。
    ///
    /// 作者自己在附属里写了两处：`ChefKillWatch`（`Hook.AfterCardPlayed` 后缀里看牌名、再看
    /// `victim.Creature.CurrentHp > 0` 就把 `Cooked` 立起来）和 `ChefLossLine`（`EncounterModel.GetLossMessageFor`
    /// 后缀，`Cooked` 为真就换成 `NINJA_CHEF_BOSS_ENCOUNTER.loss_cooked`）。两条都在他的二进制里，我们不改他的代码 ⇒
    /// 这里**用我们自己的**凶手 / 凶器记录（<see cref="BossKillerTracker"/>，在 `Hook.AfterDamageGiven` 里落的账）
    /// 重做一遍：
    ///   1. 这一格提示对应的就是死亡那一场（`IsDeathCombat`，否则结算 / 历史界面会把本局每场都改写）；
    ///   2. 遭遇是厨忍的（`NINJA_CHEF_BOSS_ENCOUNTER`）；
    ///   3. 最后那一下来自**狂宴**（原版 `MegaCrit.Sts2.Core.Models.Cards.Feed`）或**暗魂影术黑字斩**
    ///      （`LexNinja2…DarkSoulCut`）—— 按**类型名**认（`KillerCardTypeOf`），跨模组也不必硬编码 entry。
    ///
    /// 文案 `NINJA_CHEF_BOSS_ENCOUNTER.loss_cooked`（`{character}竟成为了厨师长的食材。`）由内置的厨忍附属注入；
    /// 其余遭遇一律跳过 ⇒ 别的 Boss 一个字节都不动。
    /// </summary>
    private static void ApplyChefCookedMessage(EncounterModel? encounter, CharacterModel? character, ref LocString result)
    {
        try
        {
            if (encounter == null || character == null) return;

            string? entry = null;
            try { entry = encounter.Id?.Entry; } catch { entry = null; }
            if (!string.Equals(entry, "NINJA_CHEF_BOSS_ENCOUNTER", StringComparison.Ordinal)) return;
            if (!BossKillerTracker.IsDeathCombat(encounter.Id)) return;

            // ★ v0.2.1588（用户 2026-12-23）：死亡提示统一改成
            //   `{角色}被[gold]蕾忍[/gold]做成了[gold]{食物}[/gold]。`
            //   —— 和塔罗愚（`FOOL_*.loss_tarot` = 「成为了愚者牌组中新的{Card}」）同一个玩法：
            //   **角色 → 这道菜**（表在下面 `FoodFor`）。原来那句「被食物淹没」不再用了。
            //   被「狂宴 / 暗魂影术·黑字斩」斩杀时尾巴再加一句「并被他端上了餐桌。」
            string? cardType = BossKillerTracker.KillerCardTypeOf(character);
            bool cooked = string.Equals(cardType, "Feed", StringComparison.Ordinal)
                          || string.Equals(cardType, "DarkSoulCut", StringComparison.Ordinal);

            string key = entry + (cooked ? ".loss_food_cooked" : ".loss_food");
            if (!LocString.Exists("encounters", key))
            {
                Logger.Log($"[CharBoss] 厨忍死亡提示：没有 {key} 这个键（本地化没装上？）⇒ 保持原句");
                return;
            }

            var message = new LocString("encounters", key);
            character.AddDetailsTo(message);
            string food = FoodFor(character);
            try { message.Add("food", food); } catch { /* 填不进菜名就照原样 */ }
            try { message.Add("encounter", encounter.Title); } catch { /* 拿不到标题就不加 */ }

            result = message;
            Logger.Log($"[CharBoss] 厨忍死亡提示：{entry} + 角色 {character?.Id.Entry} ⇒ 做成了「{food}」" +
                       (cooked ? $"（凶手牌 = {cardType} ⇒ 追加「并被他端上了餐桌。」）" : ""));
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 厨忍死亡提示处理失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// ★ v0.2.1588（用户 2026-12-23）：「与塔罗愚类似，**角色与食物相对应**」——
    /// 厨忍把人做成哪道菜。按角色**类型名 / entry** 认（不硬编码 LexNinja2 的 entry，
    /// 那一串在附属包里的写法改过好几回）：认不出来的一律 = 辣翅（= 观者及其他）。
    /// </summary>
    private static string FoodFor(CharacterModel? character)
    {
        string blob = string.Empty;
        try { blob += " " + (character?.Id?.Entry ?? string.Empty); } catch { /* 忽略 */ }
        try { blob += " " + (character?.GetType().FullName ?? string.Empty); } catch { /* 忽略 */ }
        blob = blob.ToUpperInvariant();

        if (blob.Contains("IRONCLAD")) return "蓬莱罐头";          // 铁甲战士
        if (blob.Contains("SILENT")) return "勒里酥";              // 静默猎手
        if (blob.Contains("REGENT")) return "好荔枝";              // 储君
        if (blob.Contains("NECROBINDER")) return "咸鱼回转";       // 亡灵契约师
        if (blob.Contains("DEFECT")) return "内蒙古区大香蕉";      // 故障机器人
        if (blob.Contains("FOOL")) return "凉拌铜块";              // 愚者
        if (blob.Contains("NINJA")) return "酸奶油";               // 蕾忍（LexNinja2 角色）
        return "辣翅";                                             // 观者及其他
    }

    /// <summary>
    /// 把「**死于涂毒猎的『狩猎』**」的提示换成「成为了静默猎手卡组中一张新的稀有牌」。
    ///
    /// 判据（三条都要满足）：
    ///   1. 这一格提示对应的就是**死亡那一场**（<see cref="BossKillerTracker.IsDeathCombat"/>，
    ///      否则结算/历史界面会把本局每一场都改写）；
    ///   2. 遭遇是**涂毒猎**的（`SILENT_ENVENOM_BOSS_*`，含普通槽位那套 `_NORMAL_`）；
    ///   3. 最后那次伤害来自 **`THE_HUNT`（狩猎）** —— 由 <see cref="BossKillerTracker.KillerCardOf"/> 提供。
    ///
    /// 文案 key 是同表的 `.loss_hunt`（16 语言），`{character}` 由 `character.AddDetailsTo(loc)` 填。
    /// 没写这个键的遭遇一律跳过 ⇒ 其余 Boss 一个字节都不动。
    /// </summary>
    private static void ApplyHuntMessage(EncounterModel? encounter, CharacterModel character, ref LocString result)
    {
        try
        {
            if (encounter == null) return;

            // ①② 遭遇必须是涂毒猎的，而且是死亡那一场
            string? entry = null;
            try { entry = encounter.Id?.Entry; } catch { entry = null; }
            if (string.IsNullOrEmpty(entry)) return;
            if (!entry!.StartsWith("SILENT_ENVENOM_BOSS", StringComparison.Ordinal)) return;
            if (!BossKillerTracker.IsDeathCombat(encounter.Id)) return;

            // ③ 凶器必须是「狩猎」
            string? card = BossKillerTracker.KillerCardOf(character);
            if (!string.Equals(card, "THE_HUNT", StringComparison.Ordinal)) return;

            string key = entry + ".loss_hunt";
            if (!LocString.Exists("encounters", key)) return;

            var message = new LocString("encounters", key);
            try { character?.AddDetailsTo(message); } catch { /* 忽略 */ }
            try { message.Add("encounter", encounter.Title); } catch { /* 忽略 */ }

            result = message;
            Logger.Log($"[CharBoss] 狩猎死亡提示：{entry}（凶器 THE_HUNT，角色 {character?.Id.Entry}）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 狩猎死亡提示失败（忽略）: " + e.Message);
        }
    }

    /// <summary>
    /// **「回响斩击一网打尽」**的专属死亡提示（用户 2026-12-04 / 2026-12-05）。
    ///
    /// 三种情形（都要先满足：涂毒猎的遭遇 + 死亡那一场 + 凶器是 `ECHOING_SLASH`）：
    ///   ① 多人：这一张牌**因玩家死亡**加过段数，且**打死了 ≥2 名玩家** ⇒
    ///      `{character} 和{Pronoun}的队友{A} 、{B} 与{C} 被[gold]静默猎手[/gold]用[gold]回响斩击[/gold]一网打尽了。`
    ///   ② 单人带召唤物：这一张牌因**召唤物死亡**加过段数（或地精小队），且玩家本人死在这一张里 ⇒
    ///      `{character} 和{Pronoun}的{A}与{B}被…一网打尽了。`
    ///   ③ 单人·地精小队全灭：因**击杀地精**加过段数、最后一个地精也是这一张打死的、且没有宠物 ⇒
    ///      `{character} 被…一网打尽了。`（代调用复数「它们」）
    ///
    /// 列表拼接：两个用「与」，三个以上用「、」+ 最后「与」（连接词取 loc 的 `ECHO_SWEEP.sep` / `.and`，
    /// 各语言自带）；召唤物名 = `MonsterModel.Title`、队友名 = `CharacterModel.Title`（都跟随语言）；
    /// 代词 = `CharacterModel.PronounPossessive`，取不到退回 loc 的 `ECHO_SWEEP.pronoun_default`。
    /// </summary>
    private static void ApplyEchoSweepMessage(EncounterModel? encounter, CharacterModel character, ref LocString result)
    {
        try
        {
            if (encounter == null || character == null) return;

            string? entry = null;
            try { entry = encounter.Id?.Entry; } catch { entry = null; }
            if (string.IsNullOrEmpty(entry)) return;
            if (!entry!.StartsWith("SILENT_ENVENOM_BOSS", StringComparison.Ordinal)) return;
            if (!BossKillerTracker.IsDeathCombat(encounter.Id)) return;
            if (!string.Equals(BossKillerTracker.KillerCardOf(character), "ECHOING_SLASH", StringComparison.Ordinal)) return;

            var sweep = Core.EchoSweepTracker.Current;     // 正在结算的那一张优先
            if (sweep == null) return;
            // 时效：快照必须是**这一次死亡**附近的（2 分钟内），否则只可能是上一场留下的
            try
            {
                double now = Environment.TickCount64 / 1000.0;
                if (sweep.FinishedAt > 0 && (now - sweep.FinishedAt > 120 || now - sweep.FinishedAt < 0)) return;
            }
            catch { /* 忽略 */ }

            bool iDied = false;
            var others = new List<CharacterModel>();
            foreach (var dead in sweep.DeadPlayers)
            {
                if (dead == null) continue;
                if (ReferenceEquals(dead, character)) { iDied = true; continue; }
                others.Add(dead);
            }
            if (!iDied) return;

            bool gremlins = Core.DownfallGremlinCompat.IsGremlinCharacter(character);
            string pronoun = PronounOf(character, gremlins);

            // ① 多人：同一张牌里至少 2 名玩家阵亡（并且是靠玩家死亡加的段数）
            if (sweep.PlayerKillSegments > 0 && others.Count >= 1)
            {
                var names = new List<string>();
                foreach (var o in others)
                {
                    string name = TitleOfCharacter(o);
                    if (!string.IsNullOrWhiteSpace(name) && !names.Contains(name)) names.Add(name);
                }
                if (names.Count > 0)
                {
                    Emit("ECHO_SWEEP.team", character, pronoun, string.Empty, JoinList(names), ref result, entry);
                    return;
                }
            }

            // ② 单人带召唤物（含地精小队带宠物）：靠召唤物死亡加段数 或 地精小队
            var pets = new List<string>();
            foreach (var pet in sweep.DeadPets)
            {
                string name = TitleOfMonster(pet);
                if (!string.IsNullOrWhiteSpace(name) && !pets.Contains(name)) pets.Add(name);
            }
            if (pets.Count > 0 && (sweep.PetKillSegments > 0 || gremlins))
            {
                Emit("ECHO_SWEEP.pet", character, pronoun, JoinList(pets), string.Empty, ref result, entry);
                return;
            }

            // ③ 单人·地精小队全灭（没有宠物可列）
            if (gremlins && sweep.PlayerKillSegments > 0)
            {
                Emit("ECHO_SWEEP.squad", character, pronoun, string.Empty, string.Empty, ref result, entry);
            }
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 回响斩击死亡提示失败（忽略）: " + e.Message);
        }
    }

    /// <summary>拼出最终文案并替换；键不存在就什么都不做。</summary>
    private static void Emit(string key, CharacterModel character, string pronoun, string pets, string teammates,
                             ref LocString result, string encounterEntry)
    {
        try
        {
            if (!LocString.Exists("relics", key)) return;
            var message = new LocString("relics", key);
            try { character?.AddDetailsTo(message); } catch { /* 忽略 */ }
            try { message.Add("Pronoun", pronoun); } catch { /* 忽略 */ }
            if (!string.IsNullOrEmpty(pets)) { try { message.Add("Pets", pets); } catch { /* 忽略 */ } }
            if (!string.IsNullOrEmpty(teammates)) { try { message.Add("Teammates", teammates); } catch { /* 忽略 */ } }
            result = message;
            Logger.Log($"[CharBoss] 回响斩击死亡提示：{encounterEntry} ⇒ {key}" +
                       $"（角色 {character?.Id.Entry}，代词 {pronoun}" +
                       (pets.Length > 0 ? $"，召唤物 {pets}" : string.Empty) +
                       (teammates.Length > 0 ? $"，队友 {teammates}" : string.Empty) + "）");
        }
        catch (Exception e) { Logger.Log("[CharBoss] 回响斩击死亡提示替换失败: " + e.Message); }
    }

    /// <summary>「、…与…」的列表拼接（连接词取 loc，各语言自洽）。</summary>
    private static string JoinList(List<string> names)
    {
        if (names == null || names.Count == 0) return string.Empty;
        if (names.Count == 1) return names[0];
        string sep = LocOr("ECHO_SWEEP.sep", "、");
        string and = LocOr("ECHO_SWEEP.and", "与");
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < names.Count; i++)
        {
            if (i == names.Count - 1) sb.Append(and);
            else if (i > 0) sb.Append(sep);
            sb.Append(names[i]);
        }
        return sb.ToString();
    }

    private static string LocOr(string key, string fallback)
    {
        try
        {
            var loc = new LocString("relics", key);
            string text = loc.GetFormattedText();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        catch { /* 忽略 */ }
        return fallback;
    }

    /// <summary>代词：优先用角色模型的**所有格**代词（跟随语言），取不到退回 loc 兜底；地精小队用复数。</summary>
    private static string PronounOf(CharacterModel? character, bool gremlins)
    {
        if (gremlins) return LocOr("ECHO_SWEEP.pronoun_plural", "它们");
        // ⚠ 0.111 的 CharacterModel 上没有公开的 PronounPossessive（编译实测 CS1061）
        //   ⇒ 反射按名字找（有几版把它放在 Entity/接口上），找不到就用 loc 兜底。
        foreach (var name in new[] { "PronounPossessive", "PronounSubject" })
        {
            try
            {
                var prop = character?.GetType().GetProperty(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic);
                if (prop == null) continue;
                var value = prop.GetValue(character);
                string text = value is MegaCrit.Sts2.Core.Localization.LocString loc
                    ? loc.GetFormattedText()
                    : (value as string ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
            catch { /* 换下一个 */ }
        }
        return LocOr("ECHO_SWEEP.pronoun_default", "他");
    }

    private static string TitleOfCharacter(CharacterModel? character)
    {
        try { return character?.Title?.GetFormattedText() ?? string.Empty; } catch { return string.Empty; }
    }

    private static string TitleOfMonster(MonsterModel? monster)
    {
        try { return monster?.Title?.GetFormattedText() ?? string.Empty; } catch { return string.Empty; }
    }
    /// <summary>
    /// 把「死于塔罗愚」的提示换成「成为了愚者牌组中新的 XX」。
    /// 文案 key 是同表的 `.loss_tarot`（16 语言），里面用 `{Card}` 引用 `cards` 表的塔罗牌名
    ///（牌名本来就带 16 语言，不用重复翻译）。
    /// </summary>
    private static void ApplyTarotMessage(EncounterModel? encounter, CharacterModel character, ref LocString result)
    {
        if (encounter == null) return;
        string entry;
        try { entry = encounter.Id.Entry ?? string.Empty; } catch { return; }
        if (!entry.StartsWith("FOOL_", StringComparison.Ordinal)) return;   // 只认愚者的遭遇
        // ★ v0.2.788：同上 —— 只有「死亡那一场」才换文案，历史里别的格子保持原版
        if (!BossKillerTracker.IsDeathCombat(encounter.Id)) return;

#if STS2_111
        string? card = Core.FoolTarotDeaths.CardEntryFor(character);
#else
        string? card = null;
#endif
        if (card == null) return;

        string key = entry + ".loss_tarot";
        var message = new LocString("encounters", key);
        character?.AddDetailsTo(message);
        try { message.Add("Card", new LocString("cards", card + ".title")); }
        catch { Logger.Log("[CharBoss] 塔罗死亡提示：取不到牌名 " + card); return; }

        result = message;
        Logger.Log($"[CharBoss] 塔罗死亡提示：{entry} + {card}（角色 {character?.Id.Entry}）");
    }
}

/// <summary>
/// **死亡提示彩蛋**（用户 2026-11-24）：
/// > 「为部分 boss 添加彩蛋死亡提示（低概率遇到，大概率遇到的还是原本的提示）
/// >   巨石战：铁甲战士发现{character} 对石头过敏。
/// >   炼药猎：{character}没能击穿静默猎手的龟壳。」
///
/// 机制：**纯数据驱动** —— 只要某个遭遇在 `encounters` 表里有 `<遭遇>_BOSS_ENCOUNTER.loss_egg`
/// 这个键（目前只有巨石战 `IRONCLAD_BOULDER` 与炼药猎 `SILENT_BREWER`），就有
/// <see cref="Chance"/>（10%）的概率把死亡提示换成彩蛋那句；其余情况原样返回（= 原本那句）。
///
/// 两条护栏：
///   · 只改**真正死掉的那一场**（<see cref="BossKillerTracker.IsDeathCombat"/>）——
///     结算 / 历史界面会给本局每一场战斗各问一次，不全挡住的话历史里每一格都会变成彩蛋；
///   · **一次死亡只掷一次骰子**：同一个战斗（<see cref="BossKillerTracker.CombatToken"/>）
///     里的结果会被缓存，结算界面与历史界面看到的是同一句（否则两边会显示不同的话）。
/// </summary>
[HarmonyPatch(typeof(EncounterModel), nameof(EncounterModel.GetLossMessageFor))]
public static class BossLossEggPatch
{
    /// <summary>彩蛋出现概率（10%）。要调就改这一个数。</summary>
    private const double Chance = 0.10;

    /// <summary>上次掷骰子时那一场战斗；换战斗就清缓存。</summary>
    private static object? _token;

    /// <summary>「这一场这一位玩家」的掷骰结果（键 = 遭遇 + 角色）。</summary>
    private static readonly Dictionary<string, bool> Rolls = new(StringComparer.Ordinal);

    private static int _logs;

    [HarmonyPriority(Priority.Last)]        // 排在「按凶手换文案」之后：彩蛋优先级最高
    [HarmonyPostfix]
    public static void Postfix(EncounterModel __instance, CharacterModel character, ref LocString __result)
    {
        try
        {
            string? entry = __instance?.Id.Entry;
            if (string.IsNullOrEmpty(entry)) return;

            string key = entry + ".loss_egg";
            if (!LocString.Exists("encounters", key)) return;        // 没写彩蛋的 Boss 直接放过
            if (!BossKillerTracker.IsDeathCombat(__instance!.Id)) return;

            object? token = BossKillerTracker.CombatToken;
            if (!ReferenceEquals(token, _token)) { _token = token; Rolls.Clear(); }

            string rollKey = entry + "|" + (character?.Id.Entry ?? "?");
            if (!Rolls.TryGetValue(rollKey, out bool egg))
            {
                egg = RollOnce();
                Rolls[rollKey] = egg;
                if (_logs++ < 12)
                    Logger.Log($"[CharBoss] 死亡提示彩蛋掷骰：{entry}（角色 {character?.Id.Entry}）⇒ " +
                               (egg ? "**中了**" : "没中，用原本那句"));
            }
            if (!egg) return;

            var loc = new LocString("encounters", key);
            try { character?.AddDetailsTo(loc); } catch { /* 忽略 */ }
            try { loc.Add("encounter", __instance!.Title); } catch { /* 忽略 */ }
            __result = loc;

            if (_logs++ < 12) Logger.Log("[CharBoss] 死亡提示彩蛋：" + key);
        }
        catch (Exception e)
        {
            if (_logs++ < 4) Logger.Log("[CharBoss] 死亡提示彩蛋失败（忽略）: " + e.Message);
        }
    }

    private static bool RollOnce()
    {
        try { return Random.Shared.NextDouble() < Chance; }
        catch { return false; }
    }
}
