# 交接：厨忍「暗魂影术·黑字斩」的意图预览（**已完成**，v0.2.1599–1601）

> 写于 2026-12-23，给新会话的**唯一入口**。
> **状态（2026-12-24 收尾）**：§4 已在 v0.2.1599 做完（结论见 **§9**）；辣翅那 5 点临时力量在
> v0.2.1600/1601 补齐（**§9.1**）；§8/§10 的 BGM 那批已在 **v0.2.1603–1611** 全部落地（见 **§10 顶部** 与 **§11**）。
> 当前装机版本 **v0.2.1614**（本地提交见 `git log`；工坊仍停在 v0.2.1602，未上传、未 push）。

## 1. 用户要什么（原话）

- 「黑字斩应该说蕾克拉够了才会打伤害（3 段），否则连伤害都没有」
- 「黑字斩还是不是 3 段，并且伤害预览没有计算辣翅本回合增加的力量」
- 最后一张截图：卡面「忍术 3：造成 9 点伤害 3 次」，**意图图标仍是「10」单段**（10 = 9 + 力量 1），
  用户原话：「这没区别啊」。
- 「他**打出疯狂进食**时获得 1 点力量」也要算 —— **已查：v0.2.340 起通用规则
  `BossDamagePredictor.StrengthGainOf` 已经算了，别重复加**。

## 2. 规则（反编译 `LexNinja2.dll` 得来，已核对）

`LexNinja2.LexNinja2Code.Cards.Rares.DarkSoulCut`：

```csharp
// OnPlay
if (NinjutsuCard.Ninjutsu(play))          // 蕾克拉够不够
    attackCommand = CommonActions.CardAttack(darkSoulCut, play, 3, null, null, ...);   // 3 段
// 不够 ⇒ 整段跳过 ⇒ 一段都不打、连伤害都没有
```

- `NinjutsuCard.Ninjutsu(play) = SecondaryResources(cardPlay).Activated("renShu")`（RitsuLib 副资源「忍术」）
- 牌上还有现成公开方法：`CanCastNinjutsu()` = `SecondaryResourcePaymentResolver.Plan(this,false,null).Lines[0].IsAffordable`
- 卡面 `new DamageVar(0m, …)`（我按反编译读到的），真正的 9 大概在忍术变量里（**待确认**，见 §4）

`LexNinja2…Cards.Tokens.SpicyChicken`（辣翅）：

```csharp
// OnPlay
val = CommonActions.ApplySelf<FlexPotionPower>(choiceContext, spicyChicken, false);   // 临时力量
// OnUpgrade: DynamicVarSetExtensions.Power<FlexPotionPower>(DynamicVars).UpgradeValueBy(3m)
```

⇒ 辣翅给的是 **`FlexPotionPower`（临时力量）**，不是 `StrengthPower` ⇒ 通用 `StrengthGainOf` 读不到。
v0.2.1592 已加 `BossScriptPlanner.FlexPotionStrengthOf(card)`（读 `DynamicVars["FlexPotionPower" | "FlexPotion"]`）
加进 `inTurnStrength` —— **日志证明它生效**（见 §3）。

## 3. 已经做了什么 + 为什么没成（关键线索）

- v0.2.1591：在 `BossIntentBuilder` 里，`int hits = BossDamagePredictor.Hits(card, target);` **紧后面**
  加了「DarkSoulCut ⇒ hits = 够?3:0，damage 不够时清零」。
  mod_log 实证：
  ```
  意图预补：LEX_NINJA2_CARD_SPICY_CHICKEN 给 5 点临时力量（FlexPotion）⇒ 本回合后续攻击意图 +5
  黑字斩意图：蕾克拉 够 ⇒ 3 段 × 0
  ```
  ⇒ 代码**被执行了**，但那一刻 `damage == 0`。
- v0.2.1597：把这段**整段挪到 `int miseryPerHit = MiserySleightPerHit(card);` 之前**（`damage` 定稿之后），
  但用户截图**仍是「10」单段**（这版还没去实机核日志）。

⇒ **结论（最重要的一条）**：屏幕上那个「10 单段」不是这条 builder 路径画的
（那条路径里 damage=0，而屏幕是 9+1=10）。
**下一步就是找「屏幕上那条」是谁画的**，别再在同一处打转。

## 4. 下一步怎么查（建议顺序）

1. 先在 `BossIntentBuilder.cs` 里给 `DarkSoulCut` 那段日志**补打全**：
   `damage`、`hits`、`plays`、以及 `card.DynamicVars` 里所有 `名字=值`（找那个 9 藏在哪个变量里）。
   一次日志就能回答「9 从哪来」，也能确认我们这条到底有没有被渲染。
2. 找真正的渲染路径（grep 这些）：
   - `LiveMultiAttackIntent`（本文件 ~929 / ~935 有 `totalHits = hits * plays`、`totalHits = Math.Max(2, hits) * plays`）、
     `LiveSingleAttackIntent`、`RawAttackIntent` 的**全部**调用点；
   - `BossScriptPlanner` / `IntentGraphCompat` / `BossIntentTable`（若意图是按「剧本 + 预计算」画的，
     改 builder 当然没用）；
   - 也可能屏幕那个意图是**原版自己按卡面画的**（我们没接管这条卡）⇒ 那要查 `BossIntentBuilder`
     是否真的给这张牌生成过意图（日志有行 = 生成过）。
3. 定位后：把 `hits = 够?3:0` / `damage = 不够?0:不变` 放到**那条真正渲染的分支里**（或 intents.Add 之前统一按 hits 分派）。
4. 实机验证（现在可以纯后台做，见 §5）：跑到第 4 回合（剧本 T4 有黑字斩），看 mod_log 的
   `黑字斩意图：…` 与屏幕是否一致。

## 5. 纯后台自测链路（本轮打通的，别丢）

**不用键鼠、不抢焦点、不用装驱动**：

```
POST http://localhost:15526/api/v1/singleplayer   {"action":"menu_select","option":"continue"}        # 主菜单进对局
POST 同上                                          {"action":"console","command":"fight NINJA_CHEF_BOSS_ENCOUNTER"}   # 敲开发控制台命令
POST 同上                                          {"action":"end_turn"}                              # 结束回合（现有 action）
GET  同上                                          → 状态 JSON（state_type=boss / round / 敌人 hp / 手牌…）
```

- `console` 是我这轮给 `tools\STS2MCP` 新加的 action：在场景树里找 `NDevConsole`，取它的**私有字段
  `_devConsole`**（`MegaCrit.Sts2.Core.DevConsole.DevConsole`），调它的 `ProcessCommand(string)`。
  ⚠ `NDevConsole` 自己**没有** public `ProcessCommand(string)`（那是个无参方法）。
- ⚠ `console` **只有在对局进行中**可用（主菜单会被守卫挡成 `No run in progress`）。
- ⚠ `tools\STS2MCP` 在 `.gitignore` 里（不入库）。改完要**单独编译并覆盖部署**：
  `tools\dotnet\dotnet.exe build tools\STS2MCP\STS2_MCP.csproj -c Release` →
  copy `tools\STS2MCP\bin\Release\net9.0\STS2_MCP.dll` 到 `…\Slay the Spire 2\mods\STS2_MCP\`
  （`install-mod.bat` 只构我们自己的模组 + 打包，不含 MCP；且安装前要关游戏）。
- 这轮为了让它编过（原本对着更旧的 sts2.dll 写，24 个错误）改过：`CharacterStats.TotalWins` 等 →
  `CharacterStats.StandardStats.*`（**只**角色统计那一处）；`ProgressState.Wins/Losses/FastestVictory/
  BestWinStreak/NumberOfRuns` 被删 ⇒ 填 0；`MerchantRoom.GetLocalInventory` /
  `MerchantEntry.OnTryPurchaseWrapper` 被删 ⇒ **`shop_purchase` 暂时停用**（返回 error）。
- 已验证过的一整条：`menu_select continue` → `console fight NINJA_CHEF_BOSS_ENCOUNTER` →
  状态返回 `state_type: boss`（`NINJA_CHEF_BOSS_0`）。

## 6. 相关文件

| 文件 | 说明 |
|---|---|
| `src/Hooks/Core/BossIntentBuilder.cs` | ①`int hits = BossDamagePredictor.Hits(...)`（~line 339）；②我把 `DarkSoulCut` 判定挪到了 `int miseryPerHit = MiserySleightPerHit(card);` 之前；③`NinjutsuCastable(card)` 助手在文件末尾；④多段渲染在 ~929/~935 |
| `src/Hooks/Core/BossScriptPlanner.cs` | 意图预补：`StrengthGainOf`（含疯狂进食）+ 新增的 `FlexPotionStrengthOf`（辣翅）+ `inTurnStrength` |
| `src/Hooks/Core/NinjaKela.cs` | `NinjutsuCost(card)`（读 `DynamicVars.Ninjutsu()` 的扩展变量）、`ReadKela(owner)` |
| `src/Hooks/Core/ChefNinjaDef.cs` | 厨忍剧本（T4 / T8 都有黑字斩）、遗物表（`FakeLeesWaffle` 已在 `FakeMango` 后） |
| `src/Hooks/Core/ChefMechanics.cs` | 血量收口 `EnsureHp`（只抬不压）、肯德基/疯狂进食 |

## 7. 这轮其它已完成的（别重做）

- **v0.2.1597 之前的两天**：保留观不结算（随从没真死 + 登记被清空）；皮肤 mod 让 Boss 背对玩家（净朝向）；
  厨忍特殊效果在百科页没写全（已写全 + 重跑百科）；死亡段落参数补齐 12 首原版 Boss 曲；
  永世沙漏/乐加维林族母的 `progress=5` 只是淡出/没反应 ⇒ 改借嘉豪那声（`vantom_progress=5`）；
  厨忍死亡提示「{角色}被蕾忍做成了{食物}」（+ 狂宴/黑字斩斩杀追加「并被他端上了餐桌」）；
  撤掉厨忍「有格挡时用格挡挡失去生命」（文案+机制）；固定血量 700（`FixedHpOverride`：不吃**角色 StartingHp 548**，
  也不叠涅奥祝福 480）；李家华夫饼？？？ = **原版紫遗物 `FAKE_LEES_WAFFLE`**（我用的是 `FakeLeesWaffle` 反射，别再自造）。
- **`AGENTS.md` 已按用户口径写入红线/纪律**（外部读写仅 `D:\AI\`+塔1/塔2+`.dist`；只杀 SlayTheSpire2；
  截图用 `PrintWindow`；**改完必须 `install-mod.bat` 并确认 `[verify] 3 份实现的版本串都是 vX.Y.ZZZZ OK`**；
  注释只写「为什么+版本号」；改完要在汇报里说明「没做什么」）。

## 9. ✅ §4 已做完（v0.2.1599，2026-12-23 续）

**结论（把 §1~§3 的猜测全推翻了）：卡面上那个「9」不存在。**

- 反编译 + 实机双证：`DarkSoulCut.CanonicalVars = DamageVar(0) + NinjutsuVar(3)`，
  游戏里把这张牌塞进手里看文本是「忍术3：造成**0**点伤害3次」（`console card LEX_NINJA2_CARD_DARK_SOUL_CUT` 后用 MCP 读手牌 description）。
  意图期 / 出手期读到的 `Damage` 都是 0（v0.2.1598 的 `黑字斩出手：… [Damage=0,RenShu=3] 她力量=11`）。
- 屏幕上那个「10 单段」= **兜底的 `SingleAttackIntent(1)` 再被原版管道加一次力量**
  （`intents.Count == 0` 那条兜底，因为 `damage == 0` 被主分派 `if (damage > 0)` 整条漏掉）。
- 真实伤害 = 3 段 × `(0 + 力量)`，实测 T4（力量 11、目标易伤）`效果追踪 HP Silent −16.5` ×3 ⇒ 16。
- 修法：`BossIntentBuilder` 的 `DarkSoulCut` 分支在 `canCast && damage <= 0` 时**自己建
  `LiveMultiAttackIntent`**（3×plays 段），数值走 `ViewDamage(card, 0, victim, allowZeroBase: true)`
  → 新加的 `FinalDamageFor(..., allowZeroBase)` / `InterceptPreview.ViewDamage(..., allowZeroBase)`
  （原来 `baseDamage <= 0` 直接 return 0）；蕾克拉不够时挂 `RawAttackIntent(0)`（0 段 0 伤害，别让兜底再编一条）。
- 实机验证（v0.2.1599，`console fight NINJA_CHEF_BOSS_ENCOUNTER` 打到第 4 回合）：
  `手牌栏意图行：…DARK_SOUL_CUT → [LiveMultiAttackIntent(9×3)]`（那一刻力量 6、玩家易伤 ⇒ 9），
  意图状态机图 T4/T8 从 `Attack 1` 变成 `Attack×3`；出手后 `效果追踪 −16.5×3` 与预览口径一致。
- 多人「打的是别人 ⇒ 显示 0」那条也在这支里自己判（主分派只对 `damage > 0` 生效）。

### 9.1 追加（v0.2.1600 / v0.2.1601）：辣翅那 5 点临时力量

v0.2.1599 改完预览是 9×3、实打 16×3 —— 少的就是辣翅的**临时力量**：

- 根因：这张牌 `damage` 恒 0 ⇒ 主分派里 `if (damage > 0) { … damage += strengthBonus; … }`
  **整块走不到**，于是「本回合未到账的力量」（辣翅 5 / 手里剑 / 跨回合力量账…）全丢。
- v0.2.1600：把 `strengthBonus` 当**基数**喂进管道（`ViewDamage(card, pending, victim, allowZeroBase: true)`），
  并把 `basePerHit`（= 原版 `AttackIntent.DamageCalc`）也传同一个数 —— 原版 `MultiAttackIntent`
  的标签/第三方模拟器读的是 `DamageCalc`，传 -1 的话日志里仍是「9×3」。
  同时把 `FlexPotionStrengthOf` 从 `BossScriptPlanner` 挪进 `BossDamagePredictor` 并**并进
  `StrengthGainOfPlanned`** ⇒ 规划期 / `她回合开始重算` / `PlayOne` 的「撤回预补」三处同一把尺子。
- v0.2.1601：`pending` 改成**渲染时**现算并扣掉「她身上已经到账的 `FlexPotionPower`」——
  规划出的意图对象会留到下次重算，而辣翅真打出后 `StrengthPower` 已经 11、预补要等整张牌结算完才撤
  ⇒ 中间那一瞬间会闪成 24×3（实测 23:28:51 `牌面 5 → 24`）。
- 实机核对（v0.2.1601 第 4 回合）：`手牌栏意图行 → LiveMultiAttackIntent(16×3)`、
  `意图伤害管道 … 牌面 5 → 16（力量=6，目标易伤=1）`，出手 `−16.5 ×3` ⇒ **预览 = 实伤**，全程没有 24。

## 8. 其它坑（**2026-12-24 收尾时已全部处理**，留档备查）

- ~~`queen_progress = 5` / `insatiable_progress = 5` 没反应~~ ⇒ v0.2.1603 起统一用「原版共用的 Boss 战败
  stinger」，女王那 12 只走 `TryPlaySharedDefeatStinger`（载体 `act3_boss_aeonglass`），
  第一幕 6 只走 `act1_b_boss_waterfall_giant`（v0.2.1611 修，原先错用 a 套的 `the_kin`）。
  `insatiable_progress` 那条是**死映射**（没有遭遇在用无厌沙虫那首），不用管。
- ~~乐加维林族母的 `0` 是「沉睡」段 ⇒ 播它时几乎听不见~~ ⇒ **v0.2.1610 修**：
  接管时写 `lagavulin_progress = 1`（默认 0 连测 80 秒 RMS 0.001~0.004，几乎没声；1 才是正曲），
  玩家第 1 回合再补写一次。受影响：第一幕 6 只（血肉骨 / 灾厄骨 / 奇巧猎 / 蛇咬猎 / 预见观 / 疾风观）。
- ~~三首自制胜利音乐尚未接进模组~~ ⇒ **v0.2.1604 接进**（`tools\art\audio\custom\victory\{ascend,curtain,purge}.pcm`，
  由 `tools\art\pck_extras.txt` 打 PCK），v0.2.1605 修掉「被 `BossHandUi.EndFight` 的 `StopCustomLayers` 当场掐掉」的 bug。
- `queen_progress = 2`（瓶中精灵救下炼药猎那个写点）实测仍是**空写**；用户 2026-12-24 说**先留着**，未动。
- `STS2_MCP.shop_purchase` 停用（0.115 商店 API 变了）—— 仍是停用状态。
- 工坊 / GitHub Release：**工坊停在 v0.2.1602**（v0.2.1603–1614 都是本地）；等用户批准再打包上传。

## 10. 待用户拍板的方案：queen / insatiable 的「死亡段」

### ⚠ 2026-12-24 大更正（v0.2.1603，用户拍板后的最终形态）

把 12 首原版 Boss 曲的死亡段渲染和 `.tmp` 里抽出的 **627 条原版 cue** 做了波形级比对
（`.tmp\verify-stinger-identity.py` / `.tmp\match-death-to-cues.py` / `.tmp\find-what-plays.py`）：

- **原版大多数 Boss 曲写死亡值时切到的都是同一条 13.65 s 的
  `STS2_Overgrowth_Boss_Defeat_Stinger_2_v2`**（每个幕的 bank 里都有）
  ⇒ 所以 8 首听起来一模一样（同族小队 / 瀑布巨兽 / 灵魂异鱼 / 帝皇蟹 / 知识恶魔 / 无厌沙虫 / 实验体 / **永世沙漏**）。
- 例外只有两首：**仪式兽** → 自己的 `STS2_A1_Boss_CeremonialBeast_WinStinger_v2`（13.65 s，**G 调**，
  所以一听就不一样）；**墨影幻灵** → 自己那首的 A2 段（**E/B 调**，与共用那条同调 ⇒ 听着几乎一样）。
- **女王 / 乐加维林族母**：写 5 什么都不发生（这两首真的没有胜利音乐）。
- ⇒ **v0.2.1587 判「永世沙漏只淡出、没有新乐句」是误判**（它其实是那条共用 stinger，只比循环低 1 dB）；
  v0.2.1602 的「女王借嘉豪忍」也被用户否掉（他要的是「其他原版 Boss 共用的那条」）。

**用户 2026-12-24 的口径**：除了 轰击储（仪式兽曲）/ 碎屑储（墨影幻灵曲）/ 三个自制曲 Boss，
其它 Boss 的胜利音乐**一律用那条共用的 Boss 战败 stinger**。落地（v0.2.1603）：

| 曲子 | 谁在用 | 死亡时放什么 |
|---|---|---|
| `act1_boss_the_kin` / `act2_boss_kaiser_crab` / `act3_boss_aeonglass` | 一层愤怒战 / 二层全部 / 三层储君系+观者系 | 自己写 5 ⇒ **共用 stinger**（永世沙漏已从排除名单拿掉） |
| `act1_boss_ceremonial_beast` | 轰击储 | 自己的 `WinStinger`（不动） |
| `act1_boss_vantom` | 碎屑储 / 嘉豪忍 | 自己那首的 A2（不动） |
| `act3_boss_queen` | 三层 12 只 | **`TryPlaySharedDefeatStinger`**：播 `act3_boss_aeonglass` + `aeonglass_progress=5` |
| `act1_b_boss_lagavulin_matriarch` | 一层 6 只 | **`TryPlaySharedDefeatStinger`**：播 `act1_boss_the_kin` + `the_kin_progress=5` |
| 自制曲 PCM | 神格观 / 华丽猎 / 根除骨 | 仍借 `act1_boss_vantom` + `vantom_progress=5`（不动） |

关键实现细节（离线测出来的）：给载体事件**起播后立刻**写 5 就能直接进共用 stinger
（`.tmp\sweep-stinger-timing.py`：pre / 0.05 s / 0.3 s … 1.2 s 全部 related ≈0.92），
所以不会先响一截别人的循环再切；而「全局 `Progress=7`（CombatEnd）」**不是**触发它的开关
（`.tmp\test-global-combatend.py`：女王/乐加维林事件写它没用）。

**① 已在 v0.2.1602 落地（用户「做吧」）**：`act3_boss_queen` 进了 `BossBgm.HasOwnDeathSection`
的「没有可听收尾段」名单 ⇒ 三层放女王那首的 Boss 打死时借嘉豪忍那一声。
受益面比当初说的「4 个」大得多 —— 表里写死的 3 只（炼药猎 / 易伤战 / 养手骨）加走
`DefaultForAct(2)` 的 9 只（刀猎 / 能力机 / 事件机 / 状态机 / 巨石战 / 添柴战 / 塔罗愚 / 厨忍 / 砂忍），
默认设置下 **12 只**；关掉「自制音乐」时再加 华丽猎 / 根除骨。
实机核对（`act 3` → `fight SILENT_BREWER_BOSS_ENCOUNTER` → `console kill all` 两次，第一次被瓶中精灵救下）：
日志 `死亡段落「queen_progress=5」**没有可听的收尾段** … ⇒ 借嘉豪忍那段胜利音乐` +
`event:/music/act1_boss_vantom ＋ vantom_progress=5 已写（bank：额外载入 act1_a1.bank）`。
**③（`queen_progress=2` 那条空写）与 ②（无厌沙虫，当前不可达）仍未动。** 下面是最初的评估，保留备查。

1. ~~**`act3_boss_queen` 加进 `BossBgm.HasOwnDeathSection` 的「没有可听收尾段」名单**~~
   **（v0.2.1602 已做，见本节开头）** ⇒ 打死时直接借嘉豪忍那一声
   （`TryPlayVantomVictorySting` = `act1_boss_vantom` + `vantom_progress=5`，用户已认可的路）。
   ⚠ 当初这里写「受影响遭遇 4 个」是**少算**了：`SILENT_BREWER` / `IRONCLAD_VULN` /
   `NECROBINDER_OSTY` 三行只是表里写死的，`DefaultForAct(2)` 那行还兜着 9 只（见上）。
2. **`act2_boss_the_insatiable`（无厌沙虫）同样借嘉豪那一声**
   —— 它的 10 只是「渐弱到静音」，和永世沙漏同类；照 v0.2.1587 的判据（只淡出、没有新乐句）就该借。
   ⚠ 若用户更想保留原版口径（写 10、听淡出），那 `DeathValueOf` 的 10 必须留着别改成 5。
3. 顺带：`queen_progress=2`（`瓶之精灵救下炼药猎` 那条，BossBgm 里那行日志说「女王二阶段音乐」）
   实测也是空写 —— 三个选项：(a) 留着（无害，日志照打）、(b) 改成借一段真会变的参数值（1）、(c) 删掉。
   **用户 2026-12-24 定：(a) 留着**，所以没动。

---

## 11. ✅ 2026-12-24 收尾：v0.2.1603 → v0.2.1614（那一批 BGM / 背景 / 预览的最终形态）

| 版本 | 做了什么 |
|---|---|
| v0.2.1603 | 胜利音乐统一：除 轰击储（仪式兽曲）/ 碎屑储（墨影幻灵曲）/ 三个自制曲 Boss，其它 Boss 一律放原版**共用**的那条 Boss 战败 stinger（载体：一层 `the_kin` / 二层 `kaiser_crab` / 三层 `aeonglass`） |
| v0.2.1604 | 自制曲三位放**各自的**自制胜利段（`ascend` / `curtain` / `purge`，见 `HANDOVER-bgm-and-config.md` §11） |
| v0.2.1605 | 修：自制胜利段被 `BossHandUi.EndFight → StopCustomLayers` 当场掐掉（用户「我一点胜利音乐都没听到」的真凶） |
| v0.2.1606 | 华丽收场塞的小刀改用原版「塞牌」预览（展示完飞进牌堆）；华丽猎 / 姆忍死后 `BossPileButtons.Clear()` |
| v0.2.1607/1609 | **Vantom「主场优势」联动**：战 / 猎 / 储（含轰击储·碎屑储）/ 骨 / 机 的 Boss 房换成他们的**动态**背景（GDScript + 着色器），失败才退静态图。详见 `docs\plans\vantom-boss-rooms-bg.md` |
| v0.2.1610 | 修：第一幕 6 只（**乐加维林族母**曲）整场没 BGM —— 那首**默认参数段是静音的**，接管时写 `lagavulin_progress = 1` |
| v0.2.1611 | 修：同一批 6 只**赢了也没胜利音乐** —— 那一场载的是 b 套 bank，共用 stinger 的载体不能再用 a 套的 `the_kin`，改用同属 b 套的 `waterfall_giant`（且不再重复载 bank） |
| v0.2.1612 | 基类 `CharBossMonster` 统一 `HasDeathSfx => false`（不再白找不存在的 `event:/sfx/…_die`，去掉 `godot.log` 那条警告；无听觉变化） |
| v0.2.1613 | 修：**意图状态机** / 下一回合预览没算剧本里「按张的进阶 N 起升级」（`ScriptCard.UpgradeMinAscension`）⇒ 碎屑储第 2/6 回合那张碰撞轨迹：10 → **14**（T6 带 1 力量 = 15） |
| v0.2.1614 | 多人 Boss 战背景固定取**主 Boss** 的角色（`IsMainBossOfFight` 打标；伙伴 Boss 不再影响背景）＋ 工坊介绍/README 致谢 豌豆（Vantom）与 虚空大队友（蕾忍附属） |

### 还没做的（等用户）

1. **打包 / 上传创意工坊 / git push / 重跑百科**（工坊停在 v0.2.1602；用户说「先不急」）。
2. **多人局验证**：v0.2.1607–1614 这批（Vantom 背景、BGM、主 Boss 背景）只在**单机**验过。
3. **听感验收**：一层 6 只的战斗 BGM（v0.2.1610）与自制胜利段（v0.2.1604/1605）。
4. **两个「听着像没变化」的口子**（未改，见 `sts2-vanilla-music-extraction.md` §14）：
   轰击储二阶段 `ceremonial_beast_progress=1` 会静音约 4 秒再回来（原版机制相同）；
   炼药猎二阶段 `queen_progress=2` 是空写（用户要求保留开关）。

