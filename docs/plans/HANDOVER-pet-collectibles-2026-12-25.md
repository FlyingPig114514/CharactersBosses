# HANDOVER —— 奥斯提 / 瓦皮 两张收藏家藏品（2026-12-25 / v0.2.1640）

> **这是给新会话的唯一入口。** 读完它就能接手；`rules.md`、`AGENTS.md` 仍然是开发纪律。

---

## 0. 一句话现状（★ 2026-12-26 更新：**已解决，v0.2.1645**）

用户 2026-12-25 要求「仿照崩坠藏品的做法，为**敌方奥斯提 / 瓦皮**各加一张收藏家藏品」。
**v0.2.1640 之前**的两个坑（图鉴看不到、卡面是 BETA 占位图）**已在 v0.2.1641 ~ v0.2.1645 解决**，
根因与实证见 §6 —— **不要再按 §3 的老思路重试**。

- 已部署版本：**v0.2.1645**（`[verify] 3 份实现的版本串都是 v0.2.1645 OK`）
- 仍需用户验收：卡面观感（立绘占比 0.68 是不是「和其它藏品牌一样大」）、两张牌**实战**效果

- **⚠ 用户明确交代：`我不说你不要打包`** ⇒ 不要跑 `pack-dist.ps1` / `install-mod.bat pack`，只有用户说「打包」才打
- 上一版打包产物：`.dist\CharacterBosses-v0.2.1639.zip`（150.48 MB；v0.2.1640 **未打包**）
- 创意工坊最后上传的是 **v0.2.1635**；GitHub 最后推送 `8284149` + tag `v0.2.1635`

---

## 1. 用户的需求原文（2026-12-25）

> 仿照这个崩坠中藏品的做法，为奥斯提和瓦皮也添加藏品
> **奥斯提**（1费，能力）：虚无。召唤5（7）。在你的回合开始时，召唤2（3）。在你的回合开始时，将1张扫荡凝视加入你的手牌。
> PS：效果分3部分，第一部分直接召唤5（升级后为7），第二部分是获得2（升级后为3）层无界命匣buff（自创的一个与原版一个遗物同名的buff，
> 图标就用无界命匣的，效果为「在你的回合开始时，召唤x。」）。第三部分是获得1层哨位模式（原版buff，效果为在你的回合开始时，将1张扫荡凝视加入你的手牌）
> **瓦皮**（耗能为3，升级后为2，技能）：虚无。召唤一只30/30的瓦皮。若你已有瓦皮，改为将其复活并恢复其全部生命值。消耗。
> 卡牌图标就像其它藏品牌一样用藏品牌的那个紫色背景+奥斯提/瓦皮的样子，类型一样是衍生，
> 只有战斗中敌方奥斯提/瓦皮死亡才会出现（同一只奥斯提即使死亡多次也只会掉一张藏品）

后续追加的两条要求：
1. **「我没在衍生里看到他们」**（图鉴 衍生/Token 页签要能看到这两张牌）—— **当前未解决**。
2. **「你别乱用卡图，就像图中崩坠作者做的其它藏品牌一样，图上的生物甚至是会动的（播放自己的待机动画）」**
   —— 已按此实现（见 §3），但**尚未实机验收**；用户贴了崩坠藏品牌截图（墨宝 / 青蛙骑士 / 拳击构装体 / 外骨骼虫 / 咬人卷轴：
   紫底漩涡 + 怪物本体、会播待机动画）。

---

## 2. 已经做好的（v0.2.1638 / 1639 / 1640）

### 2.1 两张牌 + 一个 buff（全部在 `#if STS2_113` 里，111 目标不编译）

`src\Hooks\Cards\CollectiblePetCards.cs`
- `CollectiblePetArt`：`OstyPng` / `WappyPng`（静态兜底图，都是紫色漩涡）、`TokenPool()`、`EnsureInTokenPool()`（**见 §4，就是这里没生效**）、`ExistingOrMissing()`
- `OstieCollectible : CardModel` —— 1 费 · `CardType.Power` · `CardRarity.Token` · Self；`CanonicalKeywords` = `Ethereal`（能力牌只有虚无）；
  `CanonicalVars` = `Summon 5`、`Unbound 2`；`OnUpgrade`：`Summon +2`（7）、`Unbound +1`（3）；
  `OnPlay`：`OstyCmd.Summon(ctx, owner, Summon, this)` → `PowerCmd.Apply<PhylacteryUnboundPower>(ctx, me, Unbound, me, this)` → `PowerCmd.Apply<SentryModePower>(ctx, me, 1, me, this)`
- `WappyCollectible : CardModel` —— 3 费 · `CardType.Skill` · Token · Self；关键词 `Ethereal + Exhaust`；
  `OnUpgrade`：反射改 `CardEnergyCost._base = 2`（3→2 费）；`OnPlay`：已有活着的瓦皮 → 回满血；否则照原版「瓦皮」遗物召一只 30/30
  （`ModelDb.Monster<Monsters.Wuppy>().ToMutable()` → `combat.CreateCreature(...)` → `PowerCmd.Apply<WuppysLoyaltyPower>` → `SetMaxHpInternal/SetCurrentHpInternal(30)` → `PlayerCmd.AddPet`）

`src\Hooks\Powers\PhylacteryUnboundPower.cs`（**无界命匣**，与同名遗物 `MegaCrit.Sts2.Core.Models.Relics.PhylacteryUnbound` 同名）
- `PowerType.Buff`、`StackType.Counter`、`ShouldScaleInMultiplayer = false`
- `AfterPlayerTurnStart(choiceContext, player)`：`ReferenceEquals(player.Creature, Owner)` 时 `OstyCmd.Summon(choiceContext, player, Amount, this)`
- 图标：`src\Hooks\Patches\BossPowerIconPatch.cs` 的 `DirectPathOf` 里加了
  `PhylacteryUnboundPower → res://CharacterBosses/images/icons/phylactery_unbound.png`（`#if STS2_113` 包住）

### 2.2 掉落（只有**敌方**奥斯提 / 瓦皮死掉才掉，同一只死多次只掉一张）

`src\Hooks\Core\DownfallCollectibleCompat.cs`
- 新增 `_petDrops`（`HashSet<string>`，值 `"OSTY"` / `"WUPPY"`，按种类去重）、`_petDeathHooked`（按实例哈希去重）、
  `NoteEnemyPetDied(kind)`、`EnsurePetDeathHooks()`、`ResetPetDeathHooks()`
- `EnsurePetDeathHooks()` 遍历 `combat.Enemies`，类名含 `Osty` → `"OSTY"`、含 `Wuppy`/`Wappy` → `"WUPPY"`，挂 `creature.Died += _ => NoteEnemyPetDied(kind)`
- 调用点：`src\Hooks\Patches\BossFrameTickPatch.cs` 里紧跟 `BossOsty.EnsureDeathHook(each);` 之后（每帧调，内部去重）
- `AfterCollectorModelCombatEnd(...)` 里新增 `#if STS2_113` 块：`_petDrops` 里每个 kind → `CreateRewardCard(player, typeof(OstieCollectible)/typeof(WappyCollectible), false)`
  → `CreateCollectibleReward(card, player)` → `room.AddExtraReward(player, reward)`（和别的藏品同一条路）；结束时 `_petDrops.Clear()`

### 2.3 卡面 overlay（v0.2.1639）

`src\Hooks\Patches\CollectibleCardOverlayPatch.cs`（`#if STS2_113`）
- `[HarmonyPatch]` + `Prepare()/TargetMethod()` 反射 `AccessTools.Method(typeof(NCard), "ReloadOverlay")`（**私有**）
- **后置**：只对 `OstieCollectible` / `WappyCollectible` 往 `NCard.OverlayContainer` 里加一层 `Control`（名字 `CharBossCollectibleOverlay`）：
  - 底：`TextureRect` + `res://CharacterBosses/images/cards/collectible_purple_swirl.png`（`ExpandMode.IgnoreSize` + `KeepAspectCovered`）
  - 上：`GD.Load<PackedScene>(res://scenes/creature_visuals/osty.tscn 或 wuppy.tscn).Instantiate()` 当 `Node2D` 加进去，
    `Position = (250, 210)`、`Scale = (0.45, 0.45)`，再依次试 `PlayIdle` / `PlayIdleAnim` / `PlayAnimation("idle")`
- PNG 走 `Image.LoadPngFromBuffer` + `ImageTexture.CreateFromImage`（我们自己打的是**原始 PNG、没有 `.import`**）
- ⚠ 这两个数（250,210 / 0.45）**没人实机看过**，大概率要调

### 2.4 美术资源（`tools\art\` 被 `.gitignore` 忽略，只在本机 + PCK 里）

| 文件 | 来源 | PCK 里的路径（`tools\art\pck_extras.txt` 已登记） |
|---|---|---|
| `tools\art\cards\collectible_purple_swirl.png` | PIL 现画（18 条旋臂 + 高斯模糊，1000×760） | `res://CharacterBosses/images/cards/collectible_purple_swirl.png` |
| `tools\art\cards\collectible_osty.png` | 原版卡图 `card_portraits/necrobinder/bodyguard.png`（**已不再使用**，仅存档） | `res://CharacterBosses/images/cards/collectible_osty.png` |
| `tools\art\cards\collectible_wappy.png` | 紫底 + 原版 `wuppys_loyalty_power.png`（**已不再使用**，仅存档） | `res://CharacterBosses/images/cards/collectible_wappy.png` |
| `tools\art\icons\phylactery_unbound.png` | 原版遗物 `res://images/relics/phylactery_unbound.png`（256×256） | `res://CharacterBosses/images/icons/phylactery_unbound.png` |

新写的两个小工具（在 `tools\art\`）：
- `find_pet_art.gd` —— 在游戏 PCK 里按关键词搜文件名：`Godot --headless --path tools\pck_builder --script <绝对路径> -- <游戏PCK>`
- `dump_res_png.gd` —— 把 `res://` 图片**按资源加载**后另存 PNG（PCK 里存的是 `.ctex`，`extract_pck_file.gd` 抽不到）：
  `... -- <游戏PCK> <res路径> <输出png> [<res路径> <输出png> ...]`

### 2.5 上一批（v0.2.1637，已确认无误）

收藏家藏品对调：**灾厄骨 → 精神过载 `Neurosurge`**（原苦难）、**血肉骨 → 苦难 `Misery`**（原命运同担）。
改了三处：`LootTable[("NECROBINDER_BOSS",1)]`、`case "NECROBINDER_FLESH"`、`case "NECROBINDER_FLESH_BOSS_ENCOUNTER"`。

### 2.6 v0.2.1636（藏品关键词）

`SerializableCard` **不存关键词** ⇒ 藏品堆重建出来的牌会丢「虚无/消耗」。现在在**战斗中**的
`CollectiblesModel.GetCollectibles` 作用域里（`DownfallCollectibleCompat.RebuildForCombatDepth`，由前缀按
`player.PlayerCombatState != null` 打开）给我们的藏品补回 `Ethereal`（全部）+ `Exhaust`（非 Power）。
另在 `CardPile.AddInternal` 上对 `CollectorPile` 兜了一层（`CollectibleKeywordReapplyPatch.cs`）。

---

## 3. ⚠ 当前唯一的未解问题：**图鉴「衍生」页看不到这两张牌**

> ★★ 2026-12-26：**本节已作废（问题已解决，根因与修法见 §6）**。留着只为对照「当年的猜测」。

### 3.1 已经做过的两次尝试，都失败了

| 版本 | 做法 | 结果 |
|---|---|---|
| v0.2.1639 | 在两张牌的 `Pool` 属性 getter 里调 `EnsureInTokenPool()` | **完全没执行**：实机 `mod_log.txt`（10:01:13 启动 v0.2.1639）里**一条 `藏品卡池：…` 都没有**。因为图鉴是**先枚举卡池**才知道有哪些牌 ⇒ 没人摸过这两张牌 ⇒ getter 从不执行 ⇒ 死循环 |
| v0.2.1640 | 改成在 `BossFrameTickPatch` 第一帧（紧跟 `BuildInfo.LogOnce()`）每帧试调 `CollectiblePetArt.EnsureInTokenPool()`（内部 `_poolRegistered` 只做一次） | 用户说**依旧没有**。**还没看到 v0.2.1640 的日志** ⇒ 第一件事就是读日志看走了哪个分支 |

### 3.2 第一件事：读日志判断走的是哪个分支

`%APPDATA%\SlayTheSpire2\logs\mod_log.txt`，搜 `藏品卡池`：

| 日志 | 含义 / 下一步 |
|---|---|
| `藏品卡池：已把 2 张新藏品（奥斯提 / 瓦皮）加进「衍生」池（成员 N → N+2）` | 登记成功了但图鉴还是不显示 ⇒ 说明**图鉴不按 `_allCards` 列**（见 §3.4 的 epoch / 解锁过滤，或它读的是别的集合） |
| `藏品卡池：ModelDb 里拿不到我们的藏品实例 ⇒ 跳过登记` | 我们的自定义 `CardModel` 子类**没进 ModelDb** ⇒ 要真的去注册（见 §3.3） |
| `藏品卡池：反射不到 _allCards ⇒ 放弃登记` | `CardPoolModel` 私有字段名在这个版本不一样（我们用 `_allCards` / `_allCardIds`），用 ilspy 重新确认 |
| `藏品卡池：找不到「衍生」(TokenCardPool)` | `ModelDb.AllCardPools` 里找不到 `MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool` 的实例（可能那时还没初始化 ⇒ 要在更晚的时机重试，或从 `ModelDb.CardPools` / `RunState` 那边拿） |
| **一条都没有** | `BossFrameTickPatch` 那段没编进去（`#if STS2_113`）或帧回调没走到 ⇒ 检查装进游戏的 dll 版本串 |

### 3.3 反编译事实（这一轮查到的，别再重复查）

**卡池 / 图鉴（sts2.dll）**
```csharp
// MegaCrit.Sts2.Core.Models.CardPoolModel
private CardModel[]? _allCards;
private HashSet<ModelId>? _allCardIds;      // 注意：是 HashSet<ModelId>，不是 List
public virtual IEnumerable<CardModel> AllCards {
    get { if (_allCards == null) _allCards = GenerateAllCards();
          _allCards = ModHelper.ConcatModelsFromMods(this, _allCards).ToArray();
          return _allCards; }
}
public IEnumerable<ModelId> AllCardIds => _allCardIds ??= AllCards.Select(c => c.Id).ToHashSet();
protected abstract CardModel[] GenerateAllCards();
// 还有：List<CardModel> FilterThroughEpochs(unlockState, AllCards)  ← 图鉴可能按「解锁/纪元」过滤！
// 清缓存的地方会把 _allCards = null; _allCardIds = null;
```
```csharp
// MegaCrit.Sts2.Core.Modding.ModHelper
public static IEnumerable<T> ConcatModelsFromMods<T>(IPoolModel poolModel, IEnumerable<T> pool)
// → **这就是「模组卡牌加入卡池」的正门**：BaseLib 的 `[Pool(typeof(CollectorCardPool))]` 属性走它（见 Downfall）
```
- 原版池类型：`MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool`（**衍生**就是它）。
- Downfall 的藏品牌写法：`[Pool(typeof(CollectibleCardPool))]` + 继承 `Collector.CollectorCode.Cards.Token.Collectible<TMonster>`。
- 崩坠自己的 `Collectible` 基类里 `AfterDeserialized()` 会补 `Ethereal(=CardKeyword 2)`、非 `Power(=CardType 3)` 再补 `Exhaust(=1)`。

**枚举值（省得再查）**
- `CardKeyword`：None0 **Exhaust1 Ethereal2 Innate3** Unplayable4 Retain5 Sly6 Eternal7
- `CardRarity`：None0 Basic1 Common2 Uncommon3 Rare4 Ancient5 Event6 **Token7** Status8 Curse9 Quest10
- `CardType`：None0 Attack1 Skill2 **Power3** Status4 Curse5 Quest6

**卡面 overlay（sts2.dll）**
```csharp
// MegaCrit.Sts2.Core.Nodes.Cards.NCard
private void ReloadOverlay() {
    if (_cardOverlay != null) { OverlayContainer.RemoveChildSafely(_cardOverlay); _cardOverlay.QueueFreeSafely(); _cardOverlay = null; }
    if (Model != null) {
        if (Model.Rarity == CardRarity.Ancient) { _frame.Visible = false; _ancientBorder.Visible = true; }
        var aff = Model.Affliction;
        if (aff != null && aff.HasOverlay) _cardOverlay = Model.Affliction.CreateOverlay();
        else if (Model.HasBuiltInOverlay) _cardOverlay = Model.CreateOverlay();
        if (_cardOverlay != null) OverlayContainer.AddChildSafely(_cardOverlay);
    }
}
// CardModel
public virtual bool HasBuiltInOverlay => false;                 // ← 可 override
public string OverlayPath => SceneHelper.GetScenePath("cards/overlays/" + Id.Entry.ToLowerInvariant();  // ← 非 virtual
public Control CreateOverlay() => PreloadManager.Cache.GetScene(OverlayPath).Instantiate<Control>(...);  // ← 非 virtual
```
⇒ 崩坠的藏品牌是**给每张牌做了一个 `cards/overlays/<entry>.tscn` 场景**（紫底 + 怪物骨架）。
我们的牌是原版 `CardModel` 子类、没有那个场景 ⇒ 所以走 §2.3 那个 `ReloadOverlay` 后置自己贴一层。

**召唤 / 瓦皮（sts2.dll）**
```csharp
OstyCmd.Summon(PlayerChoiceContext ctx, Player summoner, decimal amount, AbstractModel source) → Task<SummonResult>
// 瓦皮（原版 Relic Wuppy.SummonPet 抄来的）：
var monster = ModelDb.Monster<MegaCrit.Sts2.Core.Models.Monsters.Wuppy>().ToMutable();
var c = Owner.Creature.CombatState.CreateCreature(monster, Owner.Creature.Side, null);
await PowerCmd.Apply<WuppysLoyaltyPower>(ctx, c, 1m, null, null);
c.SetMaxHpInternal(30); c.SetCurrentHpInternal(30);
await PlayerCmd.AddPet(c, player);
SentryModePower（原版，BeforeHandDraw 里按层数往手里塞 `SweepingGaze`）
PhylacteryUnbound（无界命匣遗物，AfterSideTurnStart 里 OstyCmd.Summon）
```

**祸不单行（Downfall）**：`DoubleTroublePower.ModifyCardPlayCount` 只认 `card is ICollectible`；
**我们自己早就有兼容补丁**（`DownfallCollectibleCompat.AfterModifyCardPlayCount`，2026-10-30 加的）
⇒ 我们的藏品牌**会**被它打出两次 —— 别以为是原版判定的。

### 3.4 建议的下一步（按顺序）

1. **先读 `mod_log.txt` 的 `藏品卡池` 行**（§3.2 那张表），90% 的可能是：
   - **「ModelDb 里拿不到我们的藏品实例」** ⇒ 我们的自定义牌压根没被注册成模型。
     验证：写一行日志打 `ModelDb.GetId(typeof(OstieCollectible))` 与 `ModelDb.GetId(typeof(TarotFasting))`。
     如果两者都是 null ⇒ 要照 BaseLib/RitsuLib 的方式真正注册（我们的 `TarotFasting` 之所以「能用」只是因为在剧本里
     被 `ModelDb.GetById`/构造时用到？**要查清楚**），或者改用 **BaseLib 的 `[Pool(typeof(TokenCardPool))]` 属性**
     （`references\BaseLib.dll` 在编；注意 BaseLib 只是**可选**依赖，不能让它变成硬依赖）。
   - **「找不到 TokenCardPool」** ⇒ `ModelDb.AllCardPools` 那时还没准备好 ⇒ 改成**更晚**再试（例如挂 `NCard`/图鉴界面
     打开时的钩子，或用 `ModelDb.CardPools`/`RunState.CardPools`），并且把每天的 `_poolRegistered` 改成「失败不置位、下帧再试」。
2. **如果登记成功但图鉴仍不显示** ⇒ 去看图鉴界面怎么列「衍生」：
   - 找 `FilterThroughEpochs(unlockState, AllCards)` 的调用方 / 图鉴的 UI 节点（ilspy 搜 `Compendium`、`CardLibrary`、`AllCardIds`），
     确认它是不是**按 epoch/解锁**过滤（我们的牌没有 epoch/unlock 数据 ⇒ 被筛掉）。
   - 也可能它列的是 `AllCards` 里符合「某池子 + 某 rarity」的，而我们的 `Rarity = Token` 但**不在任何 epoch 里**。
3. **顺便确认卡本体真的能用**（现在还没人实机试过这两张牌）：
   - 控制台 `fight NECROBINDER_DOOM_BOSS_ENCOUNTER` 之类，把**敌方**奥斯提打死 →
     日志应出现 `收藏家藏品：已挂上「敌方OSTY（…）死亡 → 掉藏品」的监听`、`收藏家藏品：敌方 OSTY 死亡 ⇒ …`、
     结算时 `收藏家兼容：敌方OSTY已死 → 「…」已作为藏品奖励加到结算界面`；
   - 拿到牌后看：1 费能力（虚无）召唤 5/7 + 无界命匣 2/3 层 + 哨卫模式 1 层；瓦皮 3 费（升级 2）召 30/30 或回满血；
   - 卡面：紫底漩涡 + 骨架（`Position(250,210)` / `Scale(0.45)` 可能要调）。

---

## 4. 纪律 / 关键命令（照旧，别踩）

- 改完**必须** `cmd /c install-mod.bat` 并确认 `[verify] 3 份实现的版本串都是 vX.Y.ZZZZ OK`；
  **装机前若游戏在跑，先 `tools\close_sts2.ps1`**（文件被占用时 copy 会静默失败，只有 verify 能抓出来）。
- **版本号两处**：`src\Hooks\Core\BuildInfo.cs` 的 `Tag`（只写本版一句）+ `src\CharacterBosses.json` 的 `version`。
- `workshop\changenote.txt` 用 python 脚本（`.tmp\prepend-changenote-XXXX.py`）**前置**写入，UTF-8。
  中文文件别用 PowerShell `Get-Content/Set-Content` 做整文件替换（BOM/乱码风险；我这次只用来改纯 ASCII 片段）。
- **不要打包、不要上传、不要 push**，除非用户明说。
- 只**本地提交**；`.dshwolf/*`、`AGENTS.md`、`Vantom-Boss-Rooms/` 一直是未提交/未跟踪状态，别管。
- 改 `#if STS2_113` 的代码时注意：**111 目标也编**，引用 113-only 类型的地方必须用 `#if STS2_113` 包住
  （这次就因此挂过两次：`Cards.OstieCollectible` 与 `PhylacteryUnboundPower`）。
- 反编译：`tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll <types|type|method|members|search> <dll> <名字>`
  - 游戏本体：`D:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\sts2.dll`
  - 崩坠：`D:\SteamLibrary\steamapps\common\Slay the Spire 2\mods\Downfall\Downfall.dll`
- 从游戏 PCK 抽图：`tools\art\dump_res_png.gd`（注意 `--path tools\pck_builder` 时脚本要用**绝对路径**）；
  `res://images/relics/phylactery_unbound.png`、`res://animations/monsters/osty|wuppy/*.png`、
  `res://images/packed/card_portraits/necrobinder/<entry>.png`、`res://scenes/creature_visuals/{osty,wuppy}.tscn` 都存在。
- 用户偏好：汇报「做了什么 / 没做什么」；画面结论由用户拍板；报 bug 请对方给日志/截图。

---

## 5. 这次改到的文件清单

新增：
- `src\Hooks\Cards\CollectiblePetCards.cs`（两张牌 + `CollectiblePetArt`）
- `src\Hooks\Powers\PhylacteryUnboundPower.cs`（无界命匣）
- `src\Hooks\Patches\CollectibleCardOverlayPatch.cs`（卡面 overlay）
- `tools\art\find_pet_art.gd`、`tools\art\dump_res_png.gd`
- `tools\art\cards\collectible_purple_swirl.png`、`tools\art\icons\phylactery_unbound.png`（+ 两张已不用的 `collectible_osty.png` / `collectible_wappy.png`）
- `docs\plans\HANDOVER-pet-collectibles-2026-12-25.md`（本文件）

修改：
- `src\Hooks\Core\DownfallCollectibleCompat.cs`（`_petDrops` / `NoteEnemyPetDied` / `EnsurePetDeathHooks` / `ResetPetDeathHooks` / 结算奖励块 / `RebuildForCombatDepth` / `IsOurCollectible` / `ApplyCollectibleKeywords` 改 internal）
- `src\Hooks\Patches\BossFrameTickPatch.cs`（`EnsurePetDeathHooks()`、`EnsureInTokenPool()`）
- `src\Hooks\Patches\BossPowerIconPatch.cs`（`PhylacteryUnboundPower` 图标）
- `src\Hooks\Patches\CollectibleKeywordReapplyPatch.cs`（v0.2.1636，藏品重建后补虚无/消耗）
- `tools\art\pck_extras.txt`（+4 张 PNG）
- `src\Hooks\Core\BuildInfo.cs`、`src\CharacterBosses.json`、`workshop\changenote.txt`

---

## 6. ★ 2026-12-26：图鉴 + 卡面这两个坑的根因与修法（v0.2.1641 ~ v0.2.1645 已落地）

### 6.1 图鉴「衍生」页看不到（v0.2.1641 解决）

**根因**（反编译 0.115 实证）：

1. 列牌的是 **`NCardLibraryGrid._Ready()`**（不是 `NCardLibrary` —— 它只是那个屏幕壳，
   私有字段 `_allCards` / `_seenCards` / `_unlockedCards` 都在**网格**上）：
   `foreach (CardModel c in ModelDb.AllCards) if (c.ShouldShowInCardLibrary) _allCards.Add(c);`
2. `ModelDb.AllCards` = **各卡池 `AllCards` 拼起来** + 角色初始卡组 ⇒ **牌必须先进某个卡池**。
3. 图鉴那个「衍生」页的筛选器 `_miscPoolFilter` 其实是**按稀有度**筛 (`(uint)(rarity-6) <= 4`)，
   `Token`(7) 天然在里面 ⇒ 稀有度没问题，**只差进池子**。
4. 上一版把「塞进池子」放在 `BossFrameTickPatch` 的帧回调里 —— 而那条帧回调
   **只在进了存档之后才跑**（日志里 `帧驱动源已生效` 是进局之后才出现），图鉴是从**主菜单**打开的
   ⇒ 一次都没执行过（mod_log 里连一条 `藏品卡池：…` 都没有）。

**修法**（`src\Hooks\Patches\CollectibleTokenPoolPatch.cs` + `CollectiblePetCards.RegisterInTokenPoolOfficially`）：

- **正门**：`ModelDb.Init(Type[])` 前缀里调 `ModHelper.AddModelToPool(typeof(TokenCardPool), typeof(我们的牌))`
  —— 这是游戏的官方接口（`CardPoolModel.AllCards` 里的 `ConcatModelsFromMods` 读它，
  崩坠的 `[Pool(...)]` 也走这条）。**必须早于卡池第一次被枚举**（那次会 `isFrozen = true`，之后再调会抛）。
  实测成功日志：`藏品卡池：已用 ModHelper.AddModelToPool 登记 2 张新藏品进「衍生」(TokenCardPool)`，
  池子成员 **117**（= 原版 39 + 其它模组 + 我们 2）。
- **兜底**：`NCardLibraryGrid._Ready` 前缀里手动往 `TokenCardPool._allCards` 追加。
  ⚠ 手动改私有字段**必须先 `pool.AllCards` 让它自己生成一遍**，否则 `_allCards == null` 时会被写成
  「只剩这两张」，把原版 39 张衍生牌（含哨卫模式要用的扫荡凝视）整批冲掉。
- **体检日志**（`_Ready` 后置）：`藏品卡池：图鉴列的牌共 1606 张，其中我们的藏品 2/2（已解锁表 2/2）`。

### 6.2 卡面（v0.2.1642 ~ v0.2.1645 解决）

- **BETA 占位图**：`CardModel.Portrait` 是**非 virtual** 的 `ResourceLoader.Load<Texture2D>(PortraitPath)`；
  我们随 PCK 打的是**原始 PNG（没有 .import）** ⇒ `ResourceLoader.Exists` 为 false ⇒ 退回
  `MissingPortraitPath`（那张 BETA 图）。⇒ 只能自己按字节 `Image.LoadPngFromBuffer` 建 ImageTexture。
- **两处设肖像的地方都要盖**：`NCard.UpdatePortrait()`（普通卡面）**和** `NCard.SetPortraitTexture()`
  —— 大图查看界面 `NInspectCardScreen.UpdateCardDisplay` 走的是后者（`_card.SetPortraitTexture(model.BigPortrait)`），
  只挂 `UpdatePortrait` 的话点开大图还是 BETA。
- **立绘别挂 `NCard.OverlayContainer`**（那是**普通 `Node`**，`FullRect` 锚点没参照、坐标变成卡面本地坐标
  ⇒ 怪物飞到卡框外）。要挂成**卡面 `NCard`（Control）的直接子节点**并 `ClipContents = true`。
- **肖像格尺寸**：卡面本地坐标 **250×190**（实测）。
- **放立绘用骨架自己的包围盒**：`NCreatureVisuals.SpineBody.GetSkeleton().GetBounds()`（骨架单位，
  再乘 `body.BoundObject` 那个 SpineSprite 节点相对 pet 的变换）。**不要用场景里的 `Bounds`（Control）**
  —— 它把火焰挂点/特效也算进去，比真怪物大好几倍。
- **刚进树那一帧量到的是 setup pose** ⇒ 瓦皮的 setup 姿态和 idle 差很远，会摆飞/看不见。
  现在**摆完再等 0.05s / 0.45s 按真实姿态重摆**（`Tree.CreateTimer` + `Timeout` 回调）。
  实测两次数字差很多：瓦皮 `137×82 @(-68,-80)` → `118×165 @(-59,-160)`。
- **待机动画**：`NCreatureVisuals.SpineAnimation.SetAnimation("idle_loop", true, 0)`（两个场景的 preview 都是 `idle_loop`）。
- **卡面节点是复用的**：同一张 `NCard` 会在不同牌之间切换 ⇒ ① 换成非我们的牌要把我们的图层拆掉；
  ② 在奥斯提 ⇄ 瓦皮之间切换要换立绘（用 node meta `cbKind` 记种类）。
- **立绘占比 `Fill`**：`0.68`（用户拿崩坠的藏品牌对比：人家只占肖像格 6~7 成、四周留紫底；0.92 顶到卡框显大）。
- **紫底配色**（照崩坠藏品牌实机取色）：亮部 `(194,130,251)` 星芒 + `(113,78,143)~(135,90,176)` 放射条纹，
  **硬边色块**（不要高斯糊）。生成脚本：`tools\art\make-collectible-bg.py`。

### 6.3 本地化（v0.2.1642）

我们自己新做的牌，16 种语言的 `content\localization\<lang>\cards.json` 都要有
`OSTIE_COLLECTIBLE.title/.description` 与 `WAPPY_COLLECTIBLE.title/.description`（键里**不带 `cards.`**）。
官方译名从游戏 PCK 的 `res://localization/<lang>/{cards,monsters}.json` 抄
（工具：`tools\art\dump_loc_keys.gd`）：
Osty = 奥斯提/奧斯提/Osty/オスティ/골골이/Titos/Nudillos/Puro Hueso/Ostheo/Kostek/Костя/Osti/น้าผี；
Wuppy = 瓦皮/Wuppy/ワッピー/워피/Wuppi/Woupi/Camakrilito/Guppi/Glutek/Вопс/Vupi；
SweepingGaze = 扫荡凝视/掃蕩凝視/Sweeping Gaze/索敵の眼差し/훑어보기/Fegender Blick/Balayage optique/
Barrido ocular/Mirada amenazante/Varredura Ocular/Sguardo Minaccioso/Ogarniające spojrzenie/Всевидящее око/
Yarıcı Bakış/Tatapan Menyapu/กวาดสายตา。

### 6.4 顺手记下的工具

- `tools\art\dump_loc_keys.gd` —— 从游戏 PCK 按语言打印指定本地化键（抄官方译名用）。
- `tools\art\find_in_pck_paths.gd` —— 在 PCK 里按关键词找文件路径。
- `tools\art\dump_res_text.gd` —— 直接打印 PCK 里的文本资源（`.tscn` / `.tres`）。
- `tools\art\dump_scene_info.gd` —— 打印场景节点树（Spine 场景在 headless 下**加载不了**，只能读文本）。
- `tools\art\make-collectible-bg.py` —— 生成紫底星芒（需要 `python -m pip install pillow`，本机已装）。
