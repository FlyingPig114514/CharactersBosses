# 状态（2026-12-07 夜，斗兽场适配会话结束时）

> ## 🚀 Next phase
> **先读 `docs/plans/handover-colosseum-arena-2.md`** —— 本会话的全部结论、已验证的修复、未解问题、禁止事项都在里面。
> 旧的 `handover-colosseum-arena.md` 已被它取代。

## 当前版本
v0.2.1147（已构建三份、已部署，`[verify] OK`；未上传工坊）

## 本会话已验证修好（用户口头确认过的标 ✅）
- ✅ **不惧妖邪**第 12 回合切换（必须「先置 `PlayerAttackWatch.Flag`」+「显式传 `SwitchTurn` 给 `RebuildForSwitch`」）
- 回合停摆（斗兽场 `SceneEffectManager` 调 0.114 已删的 7 参数 `CreatureCmd.Damage` ⇒ 炸掉 `EndEnemyTurn`）→ 两层护栏
- 竞技场索敌/伤害（`GetOpponentsOf` + `HittableEnemies` 换成异阵营怪）
- 电球目标、先手顺序（默认左边克隆方先手）、时间扭曲数对面并打断、预借时间两套语义、意图费用纯计算

## 未解（新会话从这里接）
1. **塔罗牌卡面文本**：补我们的 `cards.json` 只能补「mvm 快照缺的键」；已有键被 mvm 的 0.111 表压住 ⇒ 需要运行时表合并/覆盖。**升级版文案的键规则也没搞清**（猜「基础键+`+`」无效）。
2. **特殊效果框**：要换成原版悬停框（`HoverTip{Title,Icon,Description}`）+ 常显 + 定位置；**渲染节点还没找到**。
3. **观者被塞「非凡技艺」**：强怀疑是竞技场 `HittableEnemies` 改写的副作用，需 owner 探针定位。

## 禁令（血泪，见交接 §8）
- 改 JSON 绝不批量替换 `{`（本会话因此让游戏起不来）
- 别把 `mvm` 塞进 `CricketCompat`；别简化意图；别删斗兽场的状态遗物
- 没有日志/反编译依据不要改；部署必须看到 `[verify] ... OK`
