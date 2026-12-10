# 斗兽场（mvm）：关掉它硬塞给双方的增强/削弱（含「水银沙漏」）

> 状态：**已实现，两个目标 0 error**（v0.2.1189，2026-12-10）。未装机 / 未打包（用户自己做）。
>
> 用户原话：
> > 「关掉斗兽场自己给双方的增强或削弱（包括水银沙漏）」
>
> 现象背景（同一用户）：看台玩家身上的遗物会被斗兽场换算成对场上**双方**的增益/减益；
> 另外「仪式兽莫名其妙的受到了水银沙漏的伤害」。

反编译命令（记录一下，下次取证直接用）：

```
tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll type   <mvm.dll> <TypeName>
tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll method <mvm.dll> <TypeRegex> <MethodRegex>
tools\dotnet\dotnet.exe tools\ilspy-cli\bin\Release\net10.0\ilspycli.dll dump   <mvm.dll> .tmp/mvm_dump all
```

> ⚠ 嵌套类型（async 状态机）用 `type` 取不到（`FullTypeName` 解析不了 `<…>`），
> 要用 `method <外层类>\.<状态机> MoveNext` 这种方式取。

---

## §1 斗兽场到底给双方加了什么（反编译结论）

### 1.1 它**不给生物发遗物**

全库只有 3 处 `RelicCmd.Obtain`，目标全是**玩家**的记账遗物：

| 位置 | 发的遗物 | 用途 |
|---|---|---|
| `Events/BettingLedgerManager.cs:78` | `BettingLedger` | 下注流水 |
| `Events/BettingLedgerManager.cs:93` | （`RelicCmd.Remove`） | 结算后移除流水 |
| `Patches/NeowBlessingFixedPatch.cs:71` | 涅奥的祝福 | 事件选项 |

⇒ `CurrentWagerRelic` / `PublicReliefFundRelic` / `ScoreboardRelic` / `BettingLedger` 这类
**记账用状态遗物必须留着**（删了会破坏下注/记分），继续沿用
`Patches/ColosseumHideForcedRelicsPatch.cs` 的「只隐藏 UI、不动数据」。

### 1.2 真正的「给双方加成」只有一个入口

`Test.Scripts.Patches.FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()`
（`private static Task`，唯一调用点是状态机 `<OnVoted>d__93` 里
`ApplySupportRelicEffects().GetAwaiter()` —— 即**看台投完 Left/Right 之后**）。

它的逻辑（`<ApplySupportRelicEffects>d__94.MoveNext()`）：

```
每个投了票的玩家 p：
  supportsClones = (票 == Left)
  supported = _combatState.Enemies 里 ClonedCreatureIds 含自己 的那一侧（还活着的）
  opposed   = 另一侧
  → 按 p.Relics 逐个 PowerCmd.Apply（source = p.Creature）
```

效果清单（**这就是「给双方的增强或削弱」全表**）：

| 遗物（类型名） | 目标 | 效果 |
|---|---|---|
| `Vajra` | supported | 力量 +3 |
| `OddlySmoothStone` | supported | 敏捷 +3 |
| `DataDisk` | supported | 力量 +2、敏捷 +2 |
| `Anchor` | supported | 全体 +10 格挡（`CreatureCmd.GainBlock 10`） |
| `BronzeScales` | supported | 荆棘 +3 |
| `Orichalcum` | supported | 多层护甲 +4 |
| `BloodVial` | supported | 再生 +5 |
| `CaptainsWheel` | supported | 人工制品 +1 |
| `BlackStar` | supported（随机 1 只） | 仪式 +1 |
| `SneckoSkull` | opposed | 中毒 +10 |
| `TwistedFunnel` | opposed | 中毒 +4 |
| `BagOfMarbles` | opposed | 易伤 +2 |
| `PaperPhrog` | opposed | 易伤 +1 |
| `RedMask` | opposed | 虚弱 +2 |
| `PaperKrane` | opposed | 虚弱 +1 |
| `GhostSeed` | 80% supported / 20% opposed | 无实体 +1 |
| `GamblingChip` | 70% supported / 30% opposed | 力量 +3 |
| `PandorasBox` | supported | 随机一项（力量/敏捷 +2、护甲 +3、荆棘 +2、易伤 +1、虚弱 +1） |
| `SealOfGold` / `PotionBelt` / `TinyMailbox` / `Cauldron` / `MembershipCard` / `OldCoin` | — | 非战斗增益（金币/抽奖/药水栏/商店折扣），同上同一个池子 |

证据：
- 池子 = `Patches/RelicBlacklistPatch..cctor` 的 `ShopWhitelistedTypes`（24 个类型）；
- 效果 = `<ApplySupportRelicEffects>d__94.MoveNext()` 里那 20 多个
  `PowerCmd.Apply<T>(ctx, supported/opposed, amount, p.Creature, null, false)`；
- 它的**原生效果被斗兽场自己禁掉了**：`Patches/SupportRelicNativeEffectPatch` 对上面这批遗物
  （外加 `PandorasBox` / `BlackStar` / `GhostSeed` / `SealOfGold` / `GamblingChip`…）的钩子
  全部 `return false`（无条件），因为它要自己发给怪。

### 1.3 另一处「给双方」：场景效果

`Patches/SceneEffectManager.ApplyForRound`（**早已被我们跳过**：`ColosseumSceneEffectSkipPatch`
—— 它在 0.114 上必抛 `MissingMethodException`）与 `ApplyForDeaths`
（击杀后 `PowerCmd.Apply<StrengthPower>(survivors, deadUnits.Count, source=null)`）。

### 1.4 排查看过但**不属于**「给双方加成」的（保持原样）

| 类型 | 是什么 | 处置 |
|---|---|---|
| `MvmMonsterDebuffIconPatch` | 只是给 `MvmNullifyNextAttackPower` / `MvmSkipNextActionPower` 换图标（借用原版 `TangledPower` / `RingingPower` 的贴图） | 不动 |
| `QueenBindingPatch` | 让原版「缚魂锁链」的虚弱/脆弱真的落到**带 `ChainsOfBindingPower` 的怪**身上（它自己的 `AutoMode` 闸门内），是把原版机制接给怪，不是新增加成 | 不动 |
| `RelicBlacklistPatch` | 商店/宝箱的遗物池与标价 | 不动 |
| `Aeonglass` / `Dampen` / `Dazed` / `Hex` / `InfestedPrism` / `KnowledgeDemon` / `Lagavulin` / `Necrobinder` / `Ovicopter` / `Ringing` / `Tangled` / `Wound` / `Toxic` / `Silent` / `TheInsatiable` 等 | 把**某只原版怪自己的机制**移植到「怪打怪」场景 | 不动 |
| `MvmAscensionRules` | 整局规则（场景效果概率、全押、商店缩放…），不是战斗内 buff | 不动 |

---

## §2 「水银沙漏」到底是谁的

**不是斗兽场的**：`mvm.dll` 逐字节扫 `MERCURY` / `Hourglass`（大小写两种）**命中 0**。

它是**原版遗物** `MercuryHourglass`，竞技场里有两个可能的持有者，都会被同一处拦掉：

1. **我们的 Boss**（影子玩家）—— 目前只有塔罗愚的遗物表里有它（`Core/TarotFoolScript.cs:109`），
   由 `Core/BossHookBridge.FirePlayerTurnStartPerModel` → `relic.AfterPlayerTurnStart(ctx, shadow)` 触发；
2. **真人玩家**（看台）自己的原版遗物 —— 走原版 Hook；斗兽场**没有**把它列进
   `SupportRelicNativeEffectPatch` 的禁用名单，所以这一路本来就在生效。

原版实现（`.refs/sts2_111.dll` 与 `sts2_113.dll` **签名一致**）：

```csharp
public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
{
    if (player == Owner)
    {
        Flash();
        await CreatureCmd.Damage(choiceContext,
            player.Creature.CombatState.HittableEnemies,   // ← 「所有敌人」
            DynamicVars.Damage /*3*/, Owner.Creature);
    }
}
```

而竞技场里**两侧的怪都在 `CombatState._enemies`**（`Core/ArenaCompat` 类注释有反编译依据），
所以这一笔「对所有敌人」会打到对家、自己、甚至同阵营队友 ⇒ 用户看到的
「仪式兽莫名其妙的受到了水银沙漏的伤害」。
（`Core/ArenaCompat.CurrentActor` 的注释里记着 v0.2.1120/1121 两次「她把自己打了」的旧账，
那是**选靶**那条链；这次是另一条：**它根本不该在竞技场里结算**。）

---

## §3 选了哪个拦截点，为什么

**走「统一入口」那一档（任务书里的 (a)）**：直接把
`FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()` 整段跳过。

为什么不做逐个 `PowerCmd.Apply` 的前缀：看台**用%药水支援同一只怪**时走的是
`Patches/PotionPatch.RunPotionOnMonster`，`applier` 同样是玩家生物、`cardSource` 同样为 null
⇒ 按「玩家来源 + 能力类型」过滤会把药水功能一起废掉。

为什么不需要 (c) 的「加完再删」兜底：效果从未落地，不存在残留图标/残留数值。

三处改动（全部在 `ArenaCompat.NoRealPlayers` 为真时才动手）：

| 目标 | 手段 | 关掉的东西 |
|---|---|---|
| `FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()` | 运行期 Harmony 前缀（`mvm` 程序集加载后才挂得上） | §1.2 整张表 |
| `SceneEffectManager.ApplyForDeaths(...)` | 同上 | 击杀后给存活方全体的力量 |
| `MercuryHourglass.AfterPlayerTurnStart(...)` | 本模组 `PatchAll` 时挂（原版类型，随时可用） | 回合开始的 3 点无来源伤害 |

界面同步：`UI/BossHandPanel.Extra.MercuryHourglassDamage()` 在竞技场里返回 0
⇒ 最左列那条「水银沙漏（全体）」意图与 `MintySpireDamagePreviewCompat` 的 ←N 预览都不会说谎。

安装时机：`ApplySupportRelicEffects` 是私有方法，只能等 `mvm` 程序集加载出来再挂。
两处触发——① `Core/ArenaCompat` 判定成竞技场那一刻（`InstallForArena`，不受重试上限约束）；
② `Patches/BossFrameTickPatch.Tick`（每帧、内部前 900 次才真扫程序集，装上即早退）。
它的调用点在**投票之后**，所以竞技场里一定赶得上。

---

## §4 改动文件

- **新增** `src/Hooks/Patches/ColosseumNoForcedBuffsPatch.cs`
  - `ColosseumNoForcedBuffs`：三个开关常量（`SuppressSupportRelics` / `SuppressMercuryHourglass` /
    `SuppressSceneEffectDeaths`）、运行期安装、三条前缀、日志（每类最多 8 行、换一场战斗重新计）。
  - `ColosseumMercuryHourglassOffPatch`：`[HarmonyPatch(typeof(MercuryHourglass), nameof(...), new[]{typeof(PlayerChoiceContext), typeof(Player)})]`。
- `src/Hooks/Core/ArenaCompat.cs`：竞技场判定成立时调 `InstallForArena()`。
- `src/Hooks/Patches/BossFrameTickPatch.cs`：每帧重试安装（`TickRetry()`）。
- `src/Hooks/UI/BossHandPanel.Extra.cs`：`MercuryHourglassDamage` 竞技场返回 0。
- `src/CharacterBosses.json` / `src/Hooks/Core/BuildInfo.cs`：版本 → v0.2.1189 + Tag 说明。

日志形如：

```
[CharBoss] 斗兽场：已接管它的支援遗物入口 Test.Scripts.Patches.FirstTurnArrowButtonsPatch.ApplySupportRelicEffects()
[CharBoss] 斗兽场：已拦掉给双方的支援遗物「VAJRA」
[CharBoss] 斗兽场：已拦掉给双方的支援遗物「SNECKO_SKULL」
[CharBoss] 斗兽场：已拦掉「水银沙漏」的回合开始伤害（持有者=…）
[CharBoss] 斗兽场：已拦掉场景效果的「击杀后给存活方力量」
```

编译：`-p:Sts2Target=111` 与 `=113` 均 **0 error**（警告数 203 / 228，与改动前一致）。

---

## §5 风险 / 未知

1. **我们 Boss 自己带的那几件支援遗物，在竞技场里也一起失效**（红面具、奥利哈钢、数据磁盘…）。
   因为 `SupportRelicNativeEffectPatch` 早就把它们的**原生**钩子无条件禁了，竞技场里它们本来
   只靠 `ApplySupportRelicEffects` 生效。关掉之后双方对等「都不吃这份加成」——符合用户
   「谁都别吃」的口径，但如果以后想让**我们 Boss 的遗物在竞技场里照常生效**，得另做一层
   （把它们的效果挪到我们自己的钩子里），不能只把开关关掉。
2. **场景效果现在只剩显示**：`ApplyForRound` 早被跳（0.114 必抛），`ApplyForDeaths` 又关掉
   ⇒ 场地效果对战斗没有任何实际影响。若用户以后想留「击杀加力量」，把
   `SuppressSceneEffectDeaths` 改成 false 即可。
3. `ApplySupportRelicEffects` 被整段跳过时，它里面的 `_supportRelicsApplied` 保持 false。
   该字段只在这一个方法里读写（每场战斗开始时清零），斗兽场也没有别的地方读它 ⇒ 无副作用；
   但**如果斗兽场以后改成「每回合重新套一次」并依赖这个标志**，需要重新看一眼。
4. 前缀只用 `ref Task __result`（不碰它的任何私有参数）⇒ 它内部改实现不影响挂载；
   但如果它**改了方法名/去掉这个无参重载**，我们只会打一行「没找到…⇒ 这一项这次没关」，
   游戏其余部分不受影响（安装失败也有 `_finished` 兜底，不会每帧刷日志）。
5. 竞技场里**看台用%药水**给怪上 buff/debuff 的路径（`PotionPatch.RunPotionOnMonster`）
   **没有动** —— 那是玩家主动操作，不属于「斗兽场自己给的」。如果用户也想去掉，需要另做。
6. 「抱抱先生」（`MrStruggles`）的回合开始伤害同样打 `HittableEnemies`，这次**没有**动
   （它是我们 Boss 的遗物、且实现上目标已显式改成真人玩家，不在用户诉求里）。
