using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using CharacterBosses.Monsters;

namespace CharacterBosses.Core;

/// <summary>
/// **斗蛐蛐（工坊 `3858163496` / `CricketFight`）适配**（用户 2026-12-26：「你试着进行一下适配」）。
///
/// ## 对方（斗蛐蛐）是怎么跑一场对局的（反编译 `CricketFight.dll` 0.5.25 得到）
/// · 它造一个**假的单机 run**（`Player.CreateForNewRun(Ironclad)` + `RunState.CreateForNewRun`）再
///   `EnterRoomDebug(RoomType.Monster, …, CricketEncounter)` 进**真战斗房**；`CricketEncounter`
///   不生成怪、不发奖励 —— 两只斗士是它自己 `CreateCreature(model, CombatSide.Enemy, null)` 造的，
///   再 `CricketArena.MarkSpawn(creature, DuelSide.Left/Right)` 打上「哪一边」的标签。
///   ⇒ **双方都在 `CombatSide.Enemy`**，敌我只看 `DuelSlot`（跟斗兽场一个套路，所以这里能复用
///   `Core.ArenaCompat` 那套「怪物互殴」分支）。
/// · `MonsterModel.PerformMove`（**非虚**）被它前缀整个接管：`HostileTargetsOf(自己)` 当目标 →
///   把意图里的「塞牌」换算成能力层数 → `NextMove.PerformMove(targets)` 跑原版招式本体 →
///   召唤物收编 → 记账。**我们的 Boss 也是 `MoveState` + `NextMove.Intents`**（`CHARBOSS_PLAY`），
///   所以出招那条路天然接得上，不需要翻译意图。
/// · 回合推进还是原版那套：玩家侧一到就 `PlayerCmd.EndTurn` 秒掉（`CricketOverlay`），
///   于是游戏自己跑敌方回合 ⇒ 左右两个 slot 各出一次招 = 一「轮」。
/// · 它把 7 种状态牌的 `CardPileCmd.AddToCombatAndPreview&lt;T&gt;` 全前缀空转（怪物没有牌堆/手牌），
///   改成给对面挂 `BurnStacksPower` / `DazedStacksPower`（攒 5 层晕一回合）/ `DemisePower` 等层数。
///
/// ## 这边要做的三件事
/// 1. **把我们的档位 Boss 登记进它的选怪列表**（`CricketApi.RegisterMonster(Type, 名称, 预览图, 来源)`）：
///    只登记「钉死了设计」的那些暴露类（`TierBossMonsters.*` / 观者那 6 只 / 塔罗愚），
///    名字用 `BossKeys.DesignNameOf`（多语言），预览图用该角色自己的 `CharacterModel.IconTexture`
///    （拿不到就退一张现画的纯色图，它不接受 null）。
/// 2. **让 `ArenaCompat` 认它**：`NoRealPlayers`（＝「怪物互殴模式」）在斗蛐蛐里也算真 ——
///    不然我们的 Boss 会把那个被藏起来的假 Ironclad 玩家当成目标（`BossLockOn` 锁他）。
/// 3. **对手解析走它的 `HostileTargetsOf`**：`ArenaCompat.ArenaOpponents` / `OpponentOf` /
///    `FocusTargetOf` 在斗蛐蛐里先问它「对面 slot 里谁还活着」，其余一切照旧。
///
/// ⚠ 全部走反射 + 只在装了斗蛐蛐时生效 ⇒ 没装它 / 正常对局一个字节都不变。
/// </summary>
internal static class CricketDuelCompat
{
    private const string ApiTypeName = "CricketFight.Api.CricketApi";
    private const string ArenaTypeName = "CricketFight.Core.CricketArena";
    private const string SourceName = "角色Boss";

    private static bool _probed;
    private static Type? _apiType;
    private static Type? _arenaType;
    private static MethodInfo? _registerMethod;
    private static MethodInfo? _hostileTargetsMethod;
    private static PropertyInfo? _isActiveProp;

    private static bool _registerTried;
    private static int _registerCount;

    /// <summary>装了斗蛐蛐没有（它的 `CricketFight.Api.CricketApi` 在不在已加载程序集里）。</summary>
    internal static bool Installed
    {
        get
        {
            Probe();
            return _apiType != null;
        }
    }

    /// <summary>**此刻正在斗蛐蛐对局里**（它自己的 `CricketApi.IsActive`）。
    /// ★ v0.2.1656：加了 200ms 缓存 —— `DreadMode.IsActive` 会每帧问它（全仓 124 处调用点），
    /// 没必要每帧做一次反射属性读；对局开始/结束各只差一帧，用户看不出。</summary>
    internal static bool Active
    {
        get
        {
            try
            {
                long now = System.Environment.TickCount64;
                if (now < _activeUntil) return _activeNow;
                Probe();
                bool on = false;
                if (_isActiveProp != null)
                {
                    try { on = _isActiveProp.GetValue(null) is bool b && b; } catch { on = false; }
                }
                _activeNow = on;
                _activeUntil = now + 200;
                if (on != _loggedOn)
                {
                    _loggedOn = on;
                    try
                    {
                        Logger.Log(on
                            ? "[CharBoss] 斗蛐蛐：对局开始 ⇒ 本场按「怪物互殴」跑，且角色 Boss 一律用**恐惧模式**的版本" +
                              "（恐惧版剧本 / 恐惧版特殊效果 / 恐惧升级）"
                            : "[CharBoss] 斗蛐蛐：对局结束 ⇒ 回到正常判定");
                    }
                    catch { /* 纯日志 */ }
                }
                return on;
            }
            catch { return false; }
        }
    }

    private static bool _activeNow;
    private static long _activeUntil;
    private static bool _loggedOn;

    /// <summary>同 <see cref="Active"/> 但**不带缓存**（给 `AscensionHelper.IsDread` 那条前缀用：
    /// 怪物血量/招式是在进战斗房那一刻算的，不能踩在 200ms 的缓存窗口上）。</summary>
    internal static bool ActiveNow
    {
        get
        {
            try
            {
                Probe();
                if (_isActiveProp == null) return false;
                return _isActiveProp.GetValue(null) is bool b && b;
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 斗蛐蛐自己的「按 A0 评估」开关（`CricketArena.ForceA0Evaluation`，public static 属性）——
    /// 它自己在 `AscensionA10Patch` 里就照这个口径放行：正在按 A0 评估时不要 override 难度判定。
    /// </summary>
    internal static bool ForceA0Evaluation
    {
        get
        {
            try
            {
                Probe();
                var p = _forceA0Prop;
                if (p == null) return false;
                return p.GetValue(null) is bool b && b;
            }
            catch { return false; }
        }
    }

    private static PropertyInfo? _forceA0Prop;

    /// <summary>
    /// ★★ v0.2.1656（用户 2026-12-26：「能不能把怪物都调成恐惧模式的？—— 这里是说斗蛐蛐模式」）：
    /// **斗蛐蛐的对局里一律当「恐惧模式」跑**（`Core.DreadMode.IsActive` 会先看这一条）。
    /// 斗蛐蛐它自己造的那个假 run 是**标准模式**（`GameMode` 不是 Dread），所以角色 Boss 默认走的是
    /// 普通版剧本；这里把它掰成恐惧版 —— 恐惧版剧本 / 恐惧版特殊效果（`SpecialPowerDread`）/
    /// 恐惧升级（`DreadUpgrades`）就都按同一套判定自动生效，不用一处一处改。
    /// ⚠ 只在**对局进行中**为真：正常对局、地图上、图鉴里一律不受影响。
    /// </summary>
    internal static bool InDuel => Active;

    private static void Probe()
    {
        if (_probed) return;
        _probed = true;
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type? api = null;
                try { api = asm.GetType(ApiTypeName, throwOnError: false); } catch { api = null; }
                if (api == null) continue;

                _apiType = api;
                _arenaType = asm.GetType(ArenaTypeName, throwOnError: false);

                const BindingFlags pub = BindingFlags.Public | BindingFlags.Static;
                try { _isActiveProp = api.GetProperty("IsActive", pub); } catch { _isActiveProp = null; }
                // ⚠ 三个重载：泛型 RegisterMonster<T> / (Type, 名称, 预览, 来源) / (Type, 名称, 预览) ⇒ 钉死签名
                try
                {
                    _registerMethod = api.GetMethod("RegisterMonster", pub, null,
                        new[] { typeof(Type), typeof(string), typeof(Texture2D), typeof(string) }, null);
                }
                catch { _registerMethod = null; }
                try
                {
                    _hostileTargetsMethod = _arenaType?.GetMethod("HostileTargetsOf", pub, null,
                        new[] { typeof(Creature) }, null);
                }
                catch { _hostileTargetsMethod = null; }
                try { _forceA0Prop = _arenaType?.GetProperty("ForceA0Evaluation", pub); }
                catch { _forceA0Prop = null; }

                try
                {
                    Logger.Log($"[CharBoss] 斗蛐蛐（CricketFight）：已定位 {asm.GetName().Name}" +
                               $"（登记入口={(_registerMethod != null ? "有" : "无")}，" +
                               $"对面解析={(_hostileTargetsMethod != null ? "有" : "无")}，" +
                               $"模式开关={(_isActiveProp != null ? "有" : "无")}）");
                }
                catch { /* 纯日志 */ }
                break;
            }
        }
        catch { _apiType = null; }
    }

    /// <summary>
    /// 这一场**对面**（对面 slot 里还活着的那些）：直接问斗蛐蛐自己的 `CricketArena.HostileTargetsOf`。
    /// 拿不到（它改签名 / 没在对局里）就返回空表 —— 调用方会退回原来那套。
    /// </summary>
    internal static List<Creature> OpponentsOf(Creature? self)
    {
        var list = new List<Creature>();
        try
        {
            if (self == null) return list;
            Probe();
            if (_hostileTargetsMethod == null) return list;
            object? result;
            try { result = _hostileTargetsMethod.Invoke(null, new object?[] { self }); }
            catch { return list; }
            if (result is not IEnumerable seq) return list;
            foreach (var item in seq)
            {
                if (item is Creature c) list.Add(c);
            }
        }
        catch { /* 忽略 */ }
        return list;
    }

    /// <summary>她在斗蛐蛐里的**那只**对手（确定性取第一个，和 `ArenaCompat.OpponentOf` 同一口径）。</summary>
    internal static Creature? OpponentOf(Creature? self)
    {
        try
        {
            var list = OpponentsOf(self);
            return list.Count > 0 ? list[0] : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// 慢车道里反复调（幂等、装好就早退）：装了斗蛐蛐就把我们的档位 Boss 登记进它的选怪列表。
    /// </summary>
    internal static void TryInstall()
    {
        try
        {
            Probe();
            if (_apiType == null || _registerMethod == null) return;    // 没装斗蛐蛐
            if (_registerTried) return;
            _registerTried = true;
            RegisterAll();
        }
        catch { /* 纯兼容，失败绝不影响本体 */ }
    }

    /// <summary>登记我们**钉死了设计**的每一个 Boss 类（一个类 = 一套设计）。</summary>
    private static void RegisterAll()
    {
        var asm = typeof(CharBossMonster).Assembly;
        int ok = 0, skipped = 0;
        var failed = new List<string>();
        var why = new List<string>();
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types ?? Array.Empty<Type>(); }
        catch { return; }

        foreach (var type in types)
        {
            try
            {
                if (type == null || type.IsAbstract || !type.IsPublic) continue;
                if (!typeof(CharBossMonster).IsAssignableFrom(type)) continue;
                if (type.GetConstructor(Type.EmptyTypes) == null) continue;

                // 只登记「钉死了一套设计」的暴露类（`TierBossMonsters.*` / 观者 6 只 / 塔罗愚）：
                // 基类（IroncladBoss 之类）要靠遭遇决定幕与变体，斗蛐蛐里没有遭遇 ⇒ 不登记。
                CharBossMonster probe;
                try { probe = (CharBossMonster)System.Runtime.CompilerServices.RuntimeHelpers
                          .GetUninitializedObject(type); }
                catch (Exception e)
                {
                    skipped++;
                    if (why.Count < 6) why.Add($"{type.Name}: 造不出来（{e.GetType().Name}: {e.Message}）");
                    continue;
                }
                string? key = null;
                try { key = probe.PinnedVariantKey; } catch { key = null; }
                if (string.IsNullOrEmpty(key)) { skipped++; continue; }

                string name = DisplayNameOf(key!);
                var preview = PreviewFor(probe);
                if (preview == null)
                {
                    skipped++;
                    if (why.Count < 6) why.Add($"{type.Name}: 拿不到预览图");
                    continue;
                }

                object? r = _registerMethod!.Invoke(null, new object?[] { type, name, preview, SourceName });
                if (r is bool okFlag && okFlag) { ok++; continue; }
                failed.Add(type.Name);
            }
            catch (Exception e)
            {
                try { failed.Add($"{type?.Name}（{e.GetType().Name}）"); } catch { /* 忽略 */ }
            }
        }

        _registerCount = ok;
        try
        {
            Logger.Log($"[CharBoss] 斗蛐蛐：已把 {ok} 只角色 Boss 登记进选怪列表" +
                       $"（跳过 {skipped} 个：基类 / 不是设计类 / 造不出来 / 没图；失败 {failed.Count}" +
                       (failed.Count > 0 ? "：" + string.Join("、", failed) : "") + "）");
            if (why.Count > 0)
                Logger.Log("[CharBoss] 斗蛐蛐：跳过原因样本 —— " + string.Join(" | ", why));
        }
        catch { /* 纯日志 */ }
    }

    /// <summary>选怪列表里显示的名字：设计短名（多语言）+ 角色名，例：「状态机 · 故障机器人」。</summary>
    private static string DisplayNameOf(string key)
    {
        try
        {
            string design = BossKeys.DesignNameOf(key);
            if (BossKeys.TryGet(key, out var info))
            {
                string who = "";
                try { who = BossKeys.CharacterName(info.Character); } catch { who = ""; }
                if (!string.IsNullOrWhiteSpace(who)) return $"{design} · {who}";
            }
            return string.IsNullOrWhiteSpace(design) ? key : design;
        }
        catch { return key; }
    }

    /// <summary>
    /// 预览图：这只 Boss 扮演的那个角色的 `CharacterModel.IconTexture`
    /// （斗蛐蛐**不接受 null**；拿不到就现画一张纯色图，至少能选中）。
    /// </summary>
    private static Texture2D? PreviewFor(CharBossMonster probe)
    {
        try
        {
            var def = probe.Def;
            if (def?.CharacterType != null)
            {
                var character = ModelDb.GetById<CharacterModel>(ModelDb.GetId(def.CharacterType));
                if (character != null)
                {
                    try { if (character.IconTexture != null) return character.IconTexture; }
                    catch { /* 换下一个 */ }
                    try { if (character.CharacterSelectIcon != null) return character.CharacterSelectIcon; }
                    catch { /* 换兜底 */ }
                }
            }
        }
        catch { /* 落兜底 */ }

        try
        {
            var image = Image.Create(96, 96, false, Image.Format.Rgba8);
            image.Fill(new Color(0.22f, 0.19f, 0.32f, 1f));
            return ImageTexture.CreateFromImage(image);
        }
        catch { return null; }
    }

    /// <summary>诊断用：这一场斗蛐蛐里「她」的对手是谁。</summary>
    internal static void LogOpponent(CharBossMonster? boss)
    {
        try
        {
            if (!Active) return;
            if (_registerCount >= 0 && _registeredOpponentLogs++ >= 6) return;
            string me = "?";
            try { me = boss?.Creature?.Name ?? "?"; } catch { /* 忽略 */ }
            var opp = OpponentOf(boss?.Creature);
            Logger.Log($"[CharBoss] 斗蛐蛐：{me} 的对手={(opp != null ? SafeName(opp) : "（还没找到）")}");
        }
        catch { /* 纯诊断 */ }
    }

    private static int _registeredOpponentLogs;

    private static string SafeName(Creature c)
    {
        try { return c.Name ?? "?"; } catch { return "?"; }
    }
}
