# 交接：厨忍「暗魂影术·黑字斩」的**意图预览**还没改对（v0.2.1597 之后）

> 写于 2026-12-23，给新会话的**唯一入口**。本轮上下文已用尽，只差这一件事没做完。
> 当前装机版本 **v0.2.1597**，最新本地提交 `e378fe8`（没有上传、没有 push）。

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

## 8. 仍未处理的其它坑（用户已知，未催）

- `queen_progress = 5` / `insatiable_progress = 5` 离线渲染**同样没反应**（女王那三档：炼药猎/易伤战/养手骨）。
  要不要也改借嘉豪那一声？—— 已问用户，未答。
- 乐加维林族母的 `0` 是「沉睡」段（−55 dB 极轻）⇒ 播它时几乎听不见。
- 三首自制胜利音乐（`.dist\victory-stings\`，10.5–12.5 s）尚未接进模组；原版三条共用 stinger 都是 **13.65 s**。
- `STS2_MCP.shop_purchase` 停用（0.115 商店 API 变了）。
- 工坊 / GitHub Release 仍停在 **v0.2.1576**（本会话按「不上传」只做本地）。
