# 第三方皮肤 / 动画 mod 兼容（写给下一个对话）

> 写于 2026-12-17（**v0.2.1338**，已装机）。本文件只讲「**别人的皮肤/动画模组不认我们的 Boss**」这一路问题，
> 四层兼容分别落在哪、各自能吃到哪些 mod、还差什么。

## 0. 为什么这类问题会反复出现

我们的角色 Boss 是**怪物**（`MonsterModel` 子类），而立绘是**借玩家角色的**：

```
NCreature 建节点 ──> MonsterModel.CreateVisuals() ──> PreloadManager.GetScene(VisualsPath)
                                                        ↑ 我们 override 成「问角色模型要」
```

而皮肤 mod 的判据几乎都写成「**这个生物是不是（本地）玩家那个角色**」：

```csharp
// ATA_Silent（夜隐猫忍）原文
bool IsSilentCreature(NCreature c)
    => c.Entity?.Player?.Character?.Id?.Entry == "silent";

// 空洞骑士皮肤原文（见 SkinReadyPatchReplay 顶部注释）
Player p = entity.Player; if (p == null || p.Character.Id.Entry != "NECROBINDER") return;
```

**我们的 Boss 在 `NCreature._Ready` 那一刻 `Creature.Player` 是 null** —— 影子玩家是进房之后
`AfterAddedToRoom` 才绑上去的（`Core/ShadowPlayerFactory.Attach`）。所以这些判据一律不成立。
（不能提前绑：`Creature.IsPlayer => Player != null`，绑早了原版会挂球位管理器、隐藏血条、
把 Boss 摆到玩家侧 —— 详见 `Patches/SkinReadyPatchReplay.cs` 的说明。）

## 1. 四层兼容（按皮肤 mod 的四种做法分层）

| 层 | 落点 | 吃到的 mod |
|---|---|---|
| ① 读角色模型的运行时 `VisualsPath` | `CharBossMonster.Descriptor.VisualsPath` | 改 `CharacterModel.VisualsPath` 的（绝大多数皮肤） |
| ② 直接调 `CharacterModel.CreateVisuals()` | `Patches/BossCharacterVisualsPatch`（`MonsterModel.CreateVisuals` 前缀） | 改 `CreateVisuals()` 的 |
| ③ **补跑**别的 mod 挂在 `NCreature._Ready` 上的后置补丁 | `Patches/SkinReadyPatchReplay`（影子玩家绑好后调一次） | 在 `_Ready` 后置里判断角色再塞场景的（如空洞骑士皮肤） |
| ④ **直接调那个 mod 自己的运行时入口 + 骨架自愈**（v0.2.1338 新增） | `Patches/BossThirdPartySkinCompat` | 自己一套运行时、判据又卡在 `creature.Player` 上的（**ATA_Silent / 夜隐猫忍**） |

## 2. 第 ④ 层具体做了什么（v0.2.1338）

用户 2026-12-17：「后者（夜隐猫忍 静默猎手皮肤/卡图）会导致**静默猎手 boss 的模型变成空气**」。

反编译 `ATA_Silent.dll` v0.1.6（工坊 3759576970「忍者阿塔」，里面就带夜隐猫忍皮肤）：

| 它做的事 | 落在哪 |
|---|---|
| 战斗立绘场景 | `CharacterModel.VisualsPath` → `res://ATA_Silent/scenes/creature_visuals/silent.tscn`（⇒ 第①②层**已经生效**） |
| 套皮肤 / 起 Idle | `SilentSpineRuntime.TryInitCombat(NCreature)`、`Main.TryAttachSilentCombatSkinController(NCreature)`、`SilentSpineStateMachine.TrySetTrigger` |
| 判据 | `IsSilentCreature(creature) = creature.Player != null && Player.Character.Id.Entry == "silent"` |
| 场景自带脚本 | `SilentCreatureVisuals._Ready`：**只有 `NCreatureVisuals.SpineBody != null`** 才套 `skin1` |
| 它自己的骨架 | `res://ATA_Silent/animations/characters/silent/silent_data_resource.tres` + `silent.skel`（skin1 / skin2） |

⇒ 对 Boss：`Player` 那一刻是 null ⇒ **两个运行时入口全部 return**；场景脚本那条路又卡在 `SpineBody`
（原版 `NCreatureVisuals._Ready` 只在 `%Visuals` 本身是 SpineSprite 时才给它赋值）
⇒ **骨架没套皮肤 ⇒ 一个附件都画不出来 ⇒ 「空气」**。

**本层做法**（`Patches/BossThirdPartySkinCompat.cs`，在 `CharBossMonster.AfterAddedToRoom` 里
`SkinReadyPatchReplay.Replay(...)` 之后调）：

1. **调它自己的入口**（反射 + 类型名，没装这个 mod 就一个字节都不动）：
   `ATA_Silent.Main.SilentSpineRuntime.TryInitCombat(NCreature)`（套皮肤 + 起 Idle）＋
   `ATA_Silent.Main.TryAttachSilentCombatSkinController(NCreature)`（它自己的血量换皮肤控制器）。
2. **通用自愈**（对所有第三方立绘都跑，1.2 s 后检查一次，由 `BossFrameTickPatch` 驱动）：
   按**类名** `SpineSprite` 找骨架（跟它自己那套一致，不靠节点名）→ `MegaSkeleton.GetBounds()`
   若 **0 面积**（什么都画不出来）⇒ 把 `GetSkins()` 里的 skin 逐个试（`SetSkinByName` + `SetSlotsToSetupPose`），
   **第一个画得出来的留下**并记一行日志。
3. **骨架诊断**（每次进房一行，最多 6~12 行）：视觉脚本类名 / spine 节点名+类 / `NCreatureVisuals.SpineBody` 空否 /
   动画数 / `bounds` 面积 / 当前 skin / 有没有调到第三方入口。

日志认这几行：
```
[CharBoss] 立绘兼容(AfterAddedToRoom)：SILENT_GRAND_FINALE 视觉脚本=SilentCreatureVisuals、spine 节点=…/SpineSprite、
          NCreatureVisuals.SpineBody=空、动画 N 个、bounds 0x0、skin=default（⚠ 0 面积 = 什么都画不出来）；已调用第三方皮肤 mod 的初始化入口（ATA_Silent）
[CharBoss] 立绘自愈：SILENT_GRAND_FINALE/1 的骨架原 skin（default）画不出东西 ⇒ 换成 skin「skin1」后正常（试过：skin1）
[CharBoss] ⚠ 立绘自愈：… 的骨架画不出东西，2 个 skin 全试过都不行（原 skin=…；脚本=…、SpineBody=…）
```

⚠ 编译坑：`MegaSpineBinding.Call(string, params Variant[])` 是 **protected** ⇒ 要拿骨架/皮肤的原生对象时
走 `BoundObject`（`skel.BoundObject.Call("get_skin")`）。

## 3. Regent's Legendary Animations（储君传奇动画，工坊 3841846202）—— **不是 bug，是那个 mod 自己的限制**

用户 2026-12-17 反馈「演出只加载部分」，随后一句把问题钉死：
「**轰击只有第一次触发了该模组的动画，后面的每次从消耗堆打出都没有触发**」。

结论（反编译 `RegentAnims.dll` v1.1.1）：**这是那个 mod 自带的「每场演出次数」上限，默认只演 1 次**，
不是我们这边的兼容问题。**我们不做绕过**（曾写过 `Patches/RegentAnimsQuotaCompat.cs` 给 Boss「借名额」，
用户知道是那个 mod 自己的设定后要求**撤回**，已删）。

### 3.1 它的机制

```csharp
// RegentAnims.AnimRules
private static readonly ConditionalWeakTable<object, Dictionary<Type,int>> Plays = new();
private static int Limit => LegendaryConfig.AnimationsPerFight switch
{
    PerFight.One => 1, PerFight.Two => 2, PerFight.Three => 3, _ => int.MaxValue
};
internal static bool Take(CardModel card)      // 每张牌**类型**各自一个计数，键是 CombatState
{
    var d = Plays.GetOrCreateValue(card.Owner.Creature.CombatState);
    return (d[type] = d.TryGetValue(type, out n) ? n + 1 : 1) <= Limit;
}

// Patches.Regent.BombardmentPatch.Prefix
if (!AnimRules.Take(card)) { FromTheAshes.Remove(card); return true; }   // ★ 超次数 ⇒ 交回原版（不演）
```

- **`LegendaryConfig.AnimationsPerFight` 的默认值 = `PerFight.One`** ⇒ 每场战斗里每种牌最多演**一次**；
- 计数是**整场共享**的（玩家自己打出的同一张牌也占同一份额度，键是 `CombatState`）；
- 我们的轰击储把「轰击」放消耗牌堆、**每回合复燃一次**
  （`PlayExhaustPrePlayCardsAsync` → `AfterAutoPrePlayPhaseEnteredEarly` → `CardCmd.AutoPlay`），
  第 2 次起计数就超了 ⇒ 一律不演。实机 `godot.log` 对得上：整场只有一条
  `[RegentAnims] Bombardment: arrival from the hand, full version, …`
  （它从消耗堆复燃时写的是 `return N from the exhaust pile`，一条都没有）。

### 3.2 玩家想每次都看到演出怎么办

在 **RegentAnims 自己的设置**里把「**每场战斗的动画次数**（Animations per fight）」改成**无限**
（`PerFight.Unlimited`，选项还有 1 / 2 / 3 / 无限）。改完连玩家自己那张牌也每次都演；我们这边一个字节都不用动。

### 3.3 它其余的「不演」门槛（将来再有人报『没演出』先查这几条）

| 门槛 | 原文 | 含义 |
|---|---|---|
| `cardPlay.Target == null` | 每个前缀第一道 | 没目标的自动出牌**不演**（原版 `Bombardment.OnPlay` 本身也 `ThrowIfNull(cardPlay.Target)`） |
| `AnimRules.Take(card)` | 见上 | **同场同类型次数上限（默认 1）** |
| `AnimRules.Theirs(card)` | `Multiplayer && owner != null && !LocalContext.IsMe(owner)` | 联机里**别人的**牌不演 |
| `AnimRules.ShortFor(cardSwitch)` | `ShorterAnimations` 或某个 `XxxShort` | 「精简动画」开关（`OmenFor/FallFor` → `QuickOmen/QuickFall`） |
| `Sky.Find()` | `_player = LocalContext.GetMe(combatState)` | 天幕/星体**锚定本地玩家**（`_room.GetCreatureNode(_player.Creature)`）、星数取 `_player.PlayerCombatState.Stars`、HUD 找 `NStarCounter` |
