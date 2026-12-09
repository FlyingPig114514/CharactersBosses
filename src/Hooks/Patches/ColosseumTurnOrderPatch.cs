using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;

namespace CharacterBosses.Patches;

/// <summary>
/// **让斗兽场尊重「谁先手」的设定（`mvsfirst`），不再每回合交换先后。**
///
/// 用户 2026-12-07（两次反馈）：
/// > 「即使我输了左边先手的命令，还是会出现一方连续行动两次的情况」
///
/// 日志实证（v0.2.1125，第 1/2/3 回合的第一手）：
/// <code>
/// 19:52:22 第 1 回合：红蓝观先打
/// 19:52:29 第 2 回合：红蓝观先打
/// 19:52:38 第 3 回合：**愚者**先打      ← 换边了
/// </code>
///
/// 原因（反编译 `Test.Scripts.Patches.MonsterVsMonsterOrchestratorPatch.ReorderEnemiesForTurn`）：
/// <code>
/// if (!_firstCombatTurn) _clonesFirst = !_clonesFirst;   // ← 每回合把先后**翻转**
/// _firstCombatTurn = false;
/// </code>
/// 于是「第 2 回合的后手」紧接着就是「第 3 回合的先手」——
/// **同一只怪连着动两次**，观感就是「一方连续行动两次」。`mvsfirst` 只设首回合，救不了。
///
/// 修法（只在竞技场里、且装得上才动）：
/// <list type="number">
///   <item>`AnnounceFirstTurn(bool)` 的 prefix：记住用户设定的「谁先手」（= `_desired`）；</item>
///   <item>`ReorderEnemiesForTurn` 的 postfix：把 `_clonesFirst` 复位成 `_desired` 的**反向**，
///     这样下一次进方法时它内部那次翻转刚好翻回 `_desired`
///     （第一回合不翻转，直接用 `AnnounceFirstTurn` 存下的值，所以也对）。</item>
/// </list>
/// ⚠ 用户没设过 `mvsfirst` 时（`_desired` 未知）**不动**，保持它原来的交替行为。
/// ⚠ 斗兽场程序集在本模组 `PatchAll` 之后才加载 ⇒ 只能**运行期安装**（同 `ColosseumSceneEffectSkip`）。
/// </summary>
internal static class ColosseumTurnOrderPatch
{
    private static bool _tried;
    private static bool _installed;
    private static FieldInfo? _clonesFirstField;
    private static bool? _desired;

    internal static bool Installed => _installed;

    /// <summary>运行期安装（幂等）。由首次判定为竞技场时调用。</summary>
    internal static void TryInstall()
    {
        if (_tried) return;
        _tried = true;
        try
        {
            Type? t = FindOrchestratorType();
            if (t == null)
            {
                Logger.Log("[CharBoss] 斗兽场先手：没找到 MonsterVsMonsterOrchestratorPatch ⇒ 不接管回合顺序");
                return;
            }

            _clonesFirstField = t.GetField("_clonesFirst",
                BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            if (_clonesFirstField == null)
            {
                Logger.Log("[CharBoss] 斗兽场先手：没找到 _clonesFirst 字段 ⇒ 不接管回合顺序");
                return;
            }

            var harmony = new Harmony("CharacterBosses.colosseum.turnorder");

            var announce = t.GetMethod("AnnounceFirstTurn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (announce != null)
            {
                harmony.Patch(announce, prefix: new HarmonyMethod(typeof(ColosseumTurnOrderPatch)
                    .GetMethod(nameof(AnnouncePrefix), BindingFlags.Static | BindingFlags.NonPublic)));
            }

            MethodInfo? reorder = null;
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.Name != "ReorderEnemiesForTurn") continue;
                reorder = m;
                break;
            }
            if (reorder == null)
            {
                Logger.Log("[CharBoss] 斗兽场先手：没找到 ReorderEnemiesForTurn ⇒ 不接管回合顺序");
                return;
            }
            harmony.Patch(reorder, postfix: new HarmonyMethod(typeof(ColosseumTurnOrderPatch)
                .GetMethod(nameof(ReorderPostfix), BindingFlags.Static | BindingFlags.NonPublic)));

            _installed = true;
            Logger.Log("[CharBoss] 斗兽场先手：已接管回合顺序 —— 以 `mvsfirst` 设定的那一方为准，" +
                       "不再每回合交换先后（否则第 2 回合的后手会紧接着第 3 回合的先手 = 同一只怪连动两次）");
        }
        catch (Exception e)
        {
            Logger.Log("[CharBoss] 斗兽场先手：安装失败（保持它原来的交替行为）: " + e.Message);
        }
    }

    private static Type? FindOrchestratorType()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? t = null;
            try { t = asm.GetType("Test.Scripts.Patches.MonsterVsMonsterOrchestratorPatch", throwOnError: false); }
            catch { t = null; }
            if (t != null) return t;
        }
        return null;
    }

    /// <summary>接住 `mvsfirst` 的设定（`AnnounceFirstTurn(bool clonesFirst)`）。</summary>
    private static void AnnouncePrefix(bool clonesFirst)
    {
        try
        {
            _desired = clonesFirst;
            Logger.Log($"[CharBoss] 斗兽场先手：用户设定「{(clonesFirst ? "克隆方" : "原版方")}」先手 ⇒ 之后每回合都按这个来");
        }
        catch { /* 忽略 */ }
    }

    /// <summary>每回合重排之后，把 `_clonesFirst` 复位成「下次翻转刚好回到同一方」的值。</summary>
    private static void ReorderPostfix()
    {
        try
        {
            // ★ v0.2.1132（用户：「还是有的时候愚者先开始回合」）：
            //   日志实证（v0.2.1131 那局）**没有一行**「斗兽场先手：用户设定…」⇒
            //   用户这局没输 `mvsfirst` ⇒ `_desired == null` ⇒ 这里直接 return ⇒
            //   斗兽场照旧每回合交换先后。
            //   ⇒ 改成：没设过就把**第一次排出来的那一方**固定下来，之后每回合都用它。
            if (_desired == null)
            {
                // ★ v0.2.1137（用户：「怎么有时候又右边先开始回合了？」）：
                //   `mvsfight <克隆方> vs <非克隆方>` —— **左边那只是克隆方**。
                //   v0.2.1132 取的是「第一次排出来的那一方」，实测那局是「原版方」⇒ 右边先 ⇒ 用户看到右边先。
                //   ⇒ 没设过 `mvsfirst` 时**默认让克隆方（= 左边）先手**。
                _desired = true;
                Logger.Log("[CharBoss] 斗兽场先手：没设过 mvsfirst ⇒ 默认**克隆方（左边那只）**先手，" +
                           "不再每回合交换先后（要改成原版方先手就输 `mvsfirst originals`）");
            }
            if (_desired == null) return;
            _clonesFirstField?.SetValue(null, !_desired.Value);
        }
        catch { /* 忽略 */ }
    }
}
