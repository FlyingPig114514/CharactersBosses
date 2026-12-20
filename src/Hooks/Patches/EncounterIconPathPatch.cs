using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace CharacterBosses.Patches;

/// <summary>
/// 「**结算/历史/顶栏**」不再为我们的遭遇去加载不存在的 `ui/run_history/&lt;id&gt;.png`。
///
/// ## 背景
/// 游戏为每个遭遇拼一条 `res://images/ui/run_history/&lt;遭遇 id 小写&gt;.png`（还有 `_outline.png`）。
/// 我们的 23 个遭遇没有这套美术，于是刷 `No loader found for resource: ...` 错误。
///
/// ## ⚠ 2026-10-28 血泪教训：**绝对不许返回 null**
/// 第一版为了省事直接 `path = null`（指望原版走「隐藏图标」分支），结果**开局必崩**：
/// <code>
/// [ERROR] System.ArgumentNullException: Value cannot be null. (Parameter 'key')
///    at System.Collections.Concurrent.ConcurrentDictionary`2.TryGetValue
///    at MegaCrit.Sts2.Core.Assets.AssetCache.GetAsset(String path)
///    at MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon.RefreshBossIcon_Patch1()
///    at MegaCrit.sts2.Core.Nodes.CommonUi.NTopBar.Initialize_Patch4()
///    at MegaCrit.sts2.Core.Nodes.CommonUi.NGlobalUi.Initialize(RunState)
///    at MegaCrit.Sts2.Core.Nodes.NRun._Ready()
/// [ERROR] Exception starting singleplayer run : System.NullReferenceException
///    at MegaCrit.Sts2.Core.Nodes.Screens.Map.NMapScreen.SetMap_Patch1(...)   ← 连锁反应
/// </code>
/// 原因：**顶栏那颗 Boss 图标不判空**，直接把路径塞给
/// `PreloadManager.Cache.GetTexture2D(path)`；`null` 一路进到
/// `ConcurrentDictionary.TryGetValue(null)` 就抛 `ArgumentNullException`，
/// 把 `NRun._Ready` 打断 ⇒ 运行界面半初始化 ⇒ 地图 `SetMap` 接着 NRE ⇒ 整局开不起来。
/// （`NTopBarRoomIcon.UpdateIcon`、历史条目是判空的，只有 `NTopBarBossIcon` 没判 —— 所以以前只在结算界面刷日志才没暴露。）
///
/// ## 现在的做法
/// 找不到就**换成「原版占位 Boss 图标」的路径**（同一批 `ui/run_history/` 美术、同一宽高比，
/// 顶栏/地图上用着不违和，和 <see cref="TopBarBossIconFallbackPatch"/> ③ 用的是同一张）。
/// 万一连占位图都取不到，就**原样返回**（宁可让原版刷一条加载警告，也绝不交 null 出去）。
/// </summary>
internal static class OurEncounterIconPaths
{
    private static HashSet<string>? _ourEntries;

    /// <summary>自己查占位图时用于防重入（占位图不是我们的遭遇，本来也会走空，这里再加一道保险）。</summary>
    private static bool _resolvingFallback;

    private static bool _fallbackReady;
    private static string? _fallbackIcon;
    private static string? _fallbackOutline;

    /// <summary>我们所有档位遭遇的 id（惰性建一次）。</summary>
    internal static bool IsOurEncounter(ModelId? modelId)
    {
        try
        {
            string? entry = modelId?.Entry;
            if (string.IsNullOrEmpty(entry)) return false;

            if (_ourEntries == null)
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var enc in Encounters.CharBossEncounters.AllTierEncounters())
                {
                    if (enc == null) continue;
                    try { set.Add(enc.Id.Entry); } catch { /* 忽略 */ }
                }
                _ourEntries = set;
            }
            return _ourEntries.Contains(entry!);
        }
        catch { return false; }
    }

    /// <summary>
    /// 我们的遭遇 + 贴图确实不存在 ⇒ 换成原版占位 Boss 图标的路径。
    /// **无论如何都不会把 <paramref name="path"/> 变成 null。**
    /// </summary>
    internal static void Fix(ref string? path, ModelId? modelId, bool outline)
    {
        try
        {
            if (_resolvingFallback) return;                  // 防重入
            if (string.IsNullOrEmpty(path)) return;
            if (!IsOurEncounter(modelId)) return;
            if (Godot.ResourceLoader.Exists(path)) return;    // 以后我们补了美术就自动恢复正常

            // ★ v0.2.498（用户 2026-11-08：「历史记录里 boss 头像还是同族小队的，改成对应角色的头像」）：
            //   以前这里直接换成**原版占位图**（TheKinBoss）⇒ 历史记录那排全是同族小队脸。
            //   现在优先用**我们自己的地图徽章**（每个遭遇的 `BossNodePath + ".png"`，
            //   那张图就在我们 pck 里），取不到才退回原版占位图。
            string? ours = OurBadge(modelId, outline);
            if (ours != null)
            {
                if (Logged.Add(path!))
                    Logger.Log($"[CharBoss] 结算/历史图标 → 换成我们自己的角色徽章（{path} → {ours}）");
                path = ours;
                return;
            }

            string? substitute = Fallback(outline);
            if (substitute == null)
            {
                // 占位图也取不到：保持原路径不动（原版只会刷一条加载警告，不会崩）
                if (Logged.Add(path!)) Logger.Log($"[CharBoss] 结算/顶栏图标缺图且无占位图，保持原路径（{path}）");
                return;
            }

            if (Logged.Add(path!))
                Logger.Log($"[CharBoss] 结算/顶栏图标缺图 → 改用原版占位图标（{path} → {substitute}）");
            path = substitute;
        }
        catch { /* 出错就保持原样 */ }
    }

    /// <summary>
    /// 这套遭遇**自己的**徽章图（`BossNodePath + ".png"`，全在 `res://CharacterBosses/images/map/` 里）。
    /// 描边优先用 `_outline.png`，没有就用同一张图。找不到返回 null。
    /// </summary>
    private static string? OurBadge(ModelId? modelId, bool outline)
    {
        try
        {
            string? entry = modelId?.Entry;
            if (string.IsNullOrEmpty(entry)) return null;
            foreach (var enc in Encounters.CharBossEncounters.AllTierEncounters())
            {
                if (enc == null) continue;
                string id;
                try { id = enc.Id.Entry; } catch { continue; }
                if (!string.Equals(id, entry, StringComparison.Ordinal)) continue;

                string basePath;
                try { basePath = enc.BossNodePath; } catch { continue; }
                if (string.IsNullOrEmpty(basePath)) continue;

                // ★★ v0.2.1492（用户 2026-12-20：「蕾忍 boss 的地图图标和**头像**似乎都是同族小队……
                //   **头像用他自己的**」）：蕾忍系 6 只的「头像」= **蕾忍模组自己的角色图标**
                //   `res://LexNinja2/images/charui/Ninja2.png`（127×100，那个「忍者 + 刀」的头像）。
                //
                //   为什么不能走下面那条 `character.IconTexture`：`CharacterModel.IconTexturePath` 是
                //   **写死的原版路径** `ui/top_panel/character_icon_<角色 id 小写>.png`
                //   （反编译 `CharacterModel`：`IconTexturePath => ImageHelper.GetImagePath("ui/top_panel/character_icon_"
                //    + Id.Entry.ToLowerInvariant() + ".png")`）—— 蕾忍模组的角色 id 是 `LEX_NINJA2`，
                //   那条路径根本不存在 ⇒ `IconTexture` = null ⇒ 以前一路退回原版占位图（同族小队）。
                //   这里有实测过的路径就直接用它（找不到再往下走原来那条链）。
                if (entry.StartsWith("NINJA_", StringComparison.Ordinal))
                {
                    foreach (var cand in NinjaPortraitCandidates)
                    {
                        try
                        {
                            if (!ResourceLoader.Exists(cand)) continue;
                            if (Logged.Add("ninja:" + cand))
                                Logger.Log($"[CharBoss] 结算/历史图标：蕾忍用她自己的角色图标 {cand}");
                            return cand;
                        }
                        catch { /* 试下一个 */ }
                    }
                }

                // ★ v0.2.499（用户 2026-11-08：要的是「游戏内最上方那一栏放的头像」，不是地图徽章）：
                //   那就是原版的**角色头像图** `res://images/ui/top_panel/character_icon_<角色>.png`
                //   （顶栏那颗 Boss 图标用的同一套美术）。先找它，找不到再退回我们自己的地图徽章。
                //
                // ★ v0.2.703（用户 2026-11-16：「历史记录中观者的头像不对，是头像不是地图图标」）：
                //   观者是**另一个模组**的角色，它的头像不一定挂在基础游戏那条路径上：
                //     · A 版（Boninall，3747526116）自带 `res://images/ui/top_panel/character_icon_watcher.png` ✓
                //     · B 版（lamali，3747492505）只放在自己的命名空间：
                //       `res://Watcher/images/watcher/character_icon_watcher.png`
                //   以前只试基础游戏那条 ⇒ B 版直接退回**地图徽章**（那颗骷髅+光环），历史上看着就像地图图标。
                //   现在两套路径都试。
                try
                {
                    var character = TopBarBossIconFallbackPatch.CharacterFor(enc)
                                    ?? WatcherCharacterFallback(enc);
                    if (character != null)
                    {
                        // ★★ v0.2.704（用户 2026-11-16 第二次实测：还是地图图标）：
                        //   **别猜路径，直接问她自己的贴图**。`CharacterModel` 上就有
                        //   `IconTexture` / `IconOutlineTexture`（顶栏那颗 Boss 图标用的正是它们，
                        //   `TopBarBossIconFallbackPatch.ApplyCharacter` 已经验证可取），
                        //   模组角色的贴图挂在哪个 `res://` 前缀下由它自己决定 —— 猜路径必错。
                        try
                        {
                            var tex = outline ? (character.IconOutlineTexture ?? character.IconTexture)
                                              : character.IconTexture;
                            string? rp = tex?.ResourcePath;
                            if (!string.IsNullOrEmpty(rp) && ResourceLoader.Exists(rp))
                            {
                                if (Logged.Add("char:" + rp!))
                                    Logger.Log($"[CharBoss] 结算/历史图标：用角色 {character.Id.Entry} 自己的贴图 {rp}");
                                return rp;
                            }
                        }
                        catch { /* 贴图取不到就退回猜路径 */ }

                        string name = character.GetType().Name.ToLowerInvariant();   // ironclad / silent / defect / necrobinder / regent / watcher
                        var bases = new List<string>
                        {
                            "res://images/ui/top_panel/character_icon_" + name,
                            "res://Watcher/images/watcher/character_icon_" + name,      // B 版（lamali）
                            "res://Watcher/_imported/character_icon_" + name,           // A 版（Boninall）的导出目录
                        };
                        // `outline=true` 先找描边图；`outline=false` 先找主图；都没有就用另一边兜底。
                        if (outline)
                        {
                            foreach (var b in bases)
                                if (ResourceLoader.Exists(b + "_outline.png")) return b + "_outline.png";
                            foreach (var b in bases)
                                if (ResourceLoader.Exists(b + ".png")) return b + ".png";
                        }
                        else
                        {
                            foreach (var b in bases)
                                if (ResourceLoader.Exists(b + ".png")) return b + ".png";
                            foreach (var b in bases)
                                if (ResourceLoader.Exists(b + "_outline.png")) return b + "_outline.png";
                        }

                        // 诊断（每个遭遇只打一次）：下次再不对，这一行就能看出卡在哪一步。
                        if (Logged.Add("diag:" + entry))
                        {
                            string texInfo = "null";
                            try
                            {
                                var t = character.IconTexture;
                                texInfo = t == null ? "null" : (string.IsNullOrEmpty(t.ResourcePath) ? "无 ResourcePath" : t.ResourcePath);
                            }
                            catch (Exception ex) { texInfo = "异常:" + ex.Message; }
                            Logger.Log($"[CharBoss] 结算/历史图标诊断：{entry} → 角色 {character.Id.Entry}（name={name}），" +
                                       $"IconTexture={texInfo}；候选存在性 " +
                                       string.Join(" / ", bases.ConvertAll(b => b + ".png=" + ResourceLoader.Exists(b + ".png"))) +
                                       " ⇒ 退回地图徽章");
                        }
                    }
                    else if (Logged.Add("null:" + entry))
                    {
                        Logger.Log($"[CharBoss] 结算/历史图标诊断：{entry} 解析不出角色模型（CharacterFor 与 Watcher 兜底都为 null）⇒ 用地图徽章");
                    }
                }
                catch { /* 忽略，继续走地图徽章 */ }

                string png = basePath + ".png";
                if (ResourceLoader.Exists(png))
                {
                    if (!outline) return png;
                    string outlinePng = basePath + "_outline.png";
                    if (ResourceLoader.Exists(outlinePng)) return outlinePng;
                    return png;
                }
            }
        }
        catch { /* 忽略 */ }
        return null;
    }
    /// <summary>
    /// 观者遭遇的**角色兜底**：`BossDefs.Watcher.CharacterType` 是运行期解析出来的
    /// （`RefreshWatcherCharacterType`），比「按怪物 id 查定义」更稳 —— 用户 2026-11-16 实测
    /// B 版历史图标仍是地图徽章，说明 `CharacterFor` 那条链解析不出角色模型。
    /// 这里只要遭遇 id 以 `WATCHER_` 开头（观者的两个 Boss）就直接拿观者角色。
    /// </summary>
    private static CharacterModel? WatcherCharacterFallback(EncounterModel? enc)
    {
#if STS2_111
        try
        {
            string? entry = enc?.Id.Entry;
            if (string.IsNullOrEmpty(entry)) return null;
            if (!entry!.StartsWith("WATCHER_", StringComparison.Ordinal)) return null;

            // ★ v0.2.705（用户 2026-11-16 截图：历史里变成了**愚者**头像）：
            //   `BossDefs.Watcher.CharacterType` 的初值是**愚者占位**
            //   （`typeof(Characters.Fool)`，见 BossDefs 那行注释），真正类型由
            //   `WatcherModPresence.CharacterType()` 运行期解析后写回。
            //   这里直接问那个探测函数；问不到 / 还是愚者占位就返回 null（宁可退回地图徽章，
            //   也不能把别的角色头像安到观者头上）。
            var type = Core.WatcherModPresence.CharacterType() ?? Core.BossDefs.Watcher?.CharacterType;
            if (type == null) return null;
            if (type == Core.BossDefs.PlaceholderCharacterType) return null;
            return ModelDb.GetById<CharacterModel>(ModelDb.GetId(type));
        }
        catch { return null; }
#else
        return null;
#endif
    }

    /// <summary>原版占位 Boss 图标（TheKinBoss）的同款路径；取不到就返回 null。</summary>
    private static string? Fallback(bool outline)
    {
        if (!_fallbackReady)
        {
            // 只在**真的取到**占位图后锁定结果：万一第一次调用发生在 ModelDb 就绪前，
            // 下一次还会再试一次，不至于把这辈子都记成「没有占位图」。
            try
            {
                var kin = ModelDb.Encounter<MegaCrit.Sts2.Core.Models.Encounters.TheKinBoss>();
                if (kin != null)
                {
                    _resolvingFallback = true;
                    try
                    {
                        _fallbackIcon = SafePath(ImageHelper.GetRoomIconPath(
                            MapPointType.Boss, RoomType.Boss, kin.Id));
                        _fallbackOutline = SafePath(ImageHelper.GetRoomIconOutlinePath(
                            MapPointType.Boss, RoomType.Boss, kin.Id));
                    }
                    finally { _resolvingFallback = false; }
                }
            }
            catch { /* 忽略，留 null */ }
            _fallbackReady = _fallbackIcon != null;
        }
        return outline ? _fallbackOutline : _fallbackIcon;
    }

    private static string? SafePath(string? path)
    {
        try
        {
            if (string.IsNullOrEmpty(path)) return null;
            return Godot.ResourceLoader.Exists(path) ? path : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// ★ v0.2.1492：蕾忍那 6 只的「头像」候选（按优先级）。
    /// `Ninja2.png` = 蕾忍模组 `CharacterUiAssetSet` 里那张角色头像（127×100，忍者 + 背后那把刀）；
    /// 后面两个是同一套美术的备选（角色选择立绘 / 大立绘），都没有就退回我们自己的地图徽章（剪影）。
    /// </summary>
    private static readonly string[] NinjaPortraitCandidates =
    {
        "res://LexNinja2/images/charui/Ninja2.png",
        "res://LexNinja2/images/charui/char_select_Ninja.png",
        "res://LexNinja2/images/charui/NinjaPortrait.png",
    };

    private static readonly HashSet<string> Logged = new(StringComparer.Ordinal);
}

[HarmonyPatch(typeof(ImageHelper), nameof(ImageHelper.GetRoomIconPath))]
internal static class OurEncounterIconPathPatch
{
    [HarmonyPostfix]
    public static void Postfix(ModelId? modelId, ref string? __result)
        => OurEncounterIconPaths.Fix(ref __result, modelId, outline: false);
}

[HarmonyPatch(typeof(ImageHelper), nameof(ImageHelper.GetRoomIconOutlinePath))]
internal static class OurEncounterIconOutlinePathPatch
{
    [HarmonyPostfix]
    public static void Postfix(ModelId? modelId, ref string? __result)
        => OurEncounterIconPaths.Fix(ref __result, modelId, outline: true);
}
