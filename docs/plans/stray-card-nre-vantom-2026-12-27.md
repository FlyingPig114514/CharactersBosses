# 卡在空中：无色储「超质量体」的结算被 Vantom 的 Postfix 打断（v0.2.1711 → 1712）

> 状态：**已实现并装机（v0.2.1712，111/113/115 三份都是 1712）**。0.113+ 专属（`#if STS2_113`）。

## 1. 现象（用户 2026-12-27）

无色储君（`REGENT_COLORLESS`）打出**超质量体**（`SUPERMASSIVE`）后，卡面留在屏幕中间不消失；
对手血量正常掉，游戏不卡死、可以继续打。用户的话：「卡在空中」→「消失对比其它卡牌还是有延迟」→
「你这不能让它成功结算吗？」

## 2. 取证

`mod_log.txt`（v0.2.1711 才把短栈打出来，21:14:30 / 21:15:02 各一次）：

```
出牌结算自身抛异常：NullReferenceException | Vantom.VantomCode.Patches.DeferredDamageCommandPatch.Postfix
  | CreatureCmd.Damage_Patch7 | STS2RitsuLib…AttackHitHook.DamageAndAfterAttackHit
  | AttackCommand+<ExecuteInternal>d__95.MoveNext_Patch1 | ---
  | AttackCommand.Execute | Supermassive.OnPlay | RitsuLib RunCardOnPlayHooks …
⚠ 出牌未完成 6.0s：card=SUPERMASSIVE
```

链条：`Supermassive.OnPlay` → `AttackCommand` → `CreatureCmd.Damage` → **Vantom 模组**
（墨影幻灵，工坊 3785029753）的 `DeferredDamageCommandPatch.Postfix` 第一句
`DeferredDamageFlow.Current.Value = __state.Parent;`（`Frame` 是 class）——
它的 `__state` 为空 ⇒ 空引用 ⇒ `OnPlay` 那条 task **faulted** ⇒ `CardPlay` 永不收尾
⇒ 卡面永远停在「正在打出」的位置。伤害本身在 Postfix 之前就已落地，所以掉血正常。

## 3. 修法（`src/Hooks/Patches/VantomDeferredDamageGuardPatch.cs`）

- 挂在 `CreatureCmd.Damage(PlayerChoiceContext, IEnumerable<DamageTargetData>, decimal,
  ValueProp, Creature, CardModel, CardPlay, ModifyDamageHookType)`（0.113+ 才有的那个重载）上的
  **`[HarmonyFinalizer]`**：只吞 **栈里含 `Vantom` 的 `NullReferenceException`**，其它异常照旧抛出；
  `__result == null` 时补一个空结果，并打一行「Vantom（墨影幻灵）的 DeferredDamageCommandPatch.Postfix
  抛了空引用（`__state` 为空）⇒ 已吞掉这一次，让这张牌正常收尾」。
- 结果：`OnPlay` 的 task 正常完成 ⇒ 牌**真的结算成功**（进弃牌堆、能量正常扣），卡面按原版节奏消失，
  不再靠「事后回收」。
- 安全网（v0.2.1711 起，`StrayBossCardQueuePatch`）：真的**结算已炸**的牌（`MarkPlayFaulted`）不再等
  1.2 / 1.5 秒冷静期，当场 `ClearOurCardsFromPlayContainer(…, 0L)` 回收卡面。

## 4. 待实机验收（用户）

重开一局无色储君，第 5 回合打超质量体：

- 日志应出现「Vantom（墨影幻灵）的 DeferredDamageCommandPatch.Postfix 抛了空引用…已吞掉这一次」；
- 不再有 `出牌结算自身抛异常：NullReferenceException … Vantom`；
- 不再有 `⚠ 出牌未完成 6.0s：card=SUPERMASSIVE`；
- 画面：卡面按普通牌的速度收走（这一点由用户拍板）。

## 5. 附带

- 根因在 Vantom 侧（`__state` 为空时空引用），我们只是兜住；将来可以反馈给它作者。
- 111 目标（0.107 / 0.111）**不含**这个补丁：`Creature.LoseHpInternal` 与 `CreatureCmd.Damage`
  的签名在 0.111 上不同，且 Vantom 自己要求 0.113+。
