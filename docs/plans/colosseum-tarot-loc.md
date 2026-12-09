# 塔罗牌卡面文本：运行时表覆盖（v0.2.1148）

> 承接 `docs/plans/handover-colosseum-arena-2.md` §4。那一节把「补我们自己的 json 没用」判对了，
> 但**原因说错了**（下面 §1 是本次反编译实证的更正）；「升级版键 = 基础键 + 加号」这条猜测是**错的**，
> 已经用反编译钉死（§2）。

## 1. 真原因：`ModManager` 的模组表合并顺序，不是「先加载者胜」

`LocManager.LoadTablesFromPath`（111/113 反编译一致）对每种语言这样建表：

```
① 读 res://localization/<lang>/<file>.json        ← 谁挂了同名 pck 文件，谁就是这个（斗兽场整表替换）
② 叠加 user://localization_override 里的覆盖文件
③ foreach (mod 的同类 loc 表) locTable.MergeWith(...)   ← 我们自己的 content/localization/<lang>/<file>.json
```

而 `LocTable.MergeWith(Dictionary)` 是 `_translations[key] = value` —— **后合并的赢**。
所以：

- 我们的键只要斗兽场的快照里**没有** ⇒ 生效（神话形态/皇帝补上就显示了，实证）。
- 斗兽场快照里**有**的键 ⇒ 它后合并 ⇒ 我们的值被盖掉（「和上次完全相同」）。

⇒ 结论不变（要运行时覆盖），但**不需要**去猜「先加载的表为准」，只要把我们的表**放在最后一次合并之后**。

## 2.【已解决】升级版文案：没有「+ 键」，一个键都没有

`CardModel`（`src` 反编译，113）：

```csharp
public LocString TitleLocString => _titleLocString ??= new LocString("cards", Id.Entry + ".title");
public virtual string Title => IsUpgraded
        ? (MaxUpgradeLevel > 1 ? $"{f}+{CurrentUpgradeLevel}" : f + "+")   // 只是标题后面加个加号
        : f;
public LocString Description => new LocString("cards", Id.Entry + ".description");   // 恒定同一个键
```

描述里「升级前后不一样」**一律靠 DynamicVar**（`GetDescriptionForPile` 里 `DynamicVars.AddTo(description)`
+ `IfUpgradedVar`），数值变量自己在升级后变大。所以：

- `MYTHIC_FORM.description+` / `THE_STAR.description+` / `THE_EMPEROR.description+` 这三条**根本不会被读到**，
  删掉（`.title+` 同理，从来不存在）。
- 神话形态+ 还显示「虚无。」的真正原因：**那是我自己写进 `MYTHIC_FORM.description` 的文字**。
  `虚无` 是 `CardKeyword.Ethereal`（`CanonicalKeywords` 里），卡面按关键字自动加、
  `OnUpgrade → RemoveKeyword(Ethereal)` 自动去掉，**绝对不能写进描述**。
- 其余牌改成占位符写法（`{Cards}` / `{Damage}` / `{Block}` / `{Energy:energyIcons()}` …），
  升级前后的数字/图标就自动对了，不需要两套文案。

## 3. 新增的运行时覆盖

| 文件 | 作用 |
|---|---|
| `src/Hooks/Core/LocOverrides.cs` | 24 张塔罗牌（22 张大阿卡纳 + 神话形态 + 灵魂）的 `title`/`description` **唯一权威表**；`Apply()` 把表合并进 `cards` 表并打差异日志 |
| `src/Hooks/Patches/LocTableOverridePatch.cs` | ①`LocManager.SetLanguageInternal` **Postfix** ⇒ 合并；②`LocManager.SmartFormat` **Prefix** ⇒ 保证「语言初始化早于我们 PatchAll」时也能补上（只读一个 static bool，热路径无开销） |

只覆盖登记在表里的键，别的一律不碰；**只在 `Language == "zhs"` 时应用**（表里只有中文），
其它语言打一行日志跳过。日志会打印「覆盖前这张表里这个键的原文」，用来实证斗兽场快照里到底有什么。

`content/localization/zhs/cards.json` 里那些 `THE_*/MYTHIC_FORM` 条目**删除**（避免两处文案漂移），
只留我们自造卡 `TAROT_*` 的条目。

## 4. 文案（一律按 0.113/0.114 反编译出的**真实行为**写，不再抄截图里的数字）

| 牌 | 描述（`{}` 里是 DynamicVar，升级自动变） |
|---|---|
| MYTHIC_FORM 神话形态 | 在你的回合开始时，将一张随机塔罗牌加入你的手牌。（无「虚无」） |
| THE_EMPEROR 皇帝 | 获得`{Energy:energyIcons()}` |
| THE_EMPRESS 皇后 | 给予`{Power}`层虚弱。给予`{Power}`层易伤。 |
| THE_HIEROPHANT 教皇 | 将`{Cards}`张随机无色牌加入你的手牌。 |
| TEMPERANCE 节制 | 获得`{Block}`点格挡。 |
| STRENGTH 力量 | 获得`{StrengthPower}`点力量。 |
| THE_LOVERS 恋人 | 用`{IfUpgraded:show(升级过的)}`其他角色的牌填满你的手牌。 |
| SOUL 灵魂 | 抽`{Cards}`张牌。 |
| WHEEL_OF_FORTUNE 命运之轮 | 丢弃你的手牌。抽`{Cards}`张牌。 |
| THE_MAGICIAN 魔术师 | 获得`{Repeat}`个充能球位。生成`{Repeat}`个随机充能球。 |
| THE_HANGED_MAN 倒吊人 | 失去`{HpLoss}`点生命。在本回合结束后，额外进行一个回合。 |
| THE_DEVIL 恶魔 | 消耗你的手牌。每如此消耗一张牌，升级并打出你抽牌堆顶的一张牌。 |
| THE_HIGH_PRIESTESS 女祭司 | 抽`{Cards}`张牌。（保留/消耗由关键字自动加） |
| THE_WORLD 世界 | 将你弃牌堆中的随机`{Cards}`张牌放入你的手牌。 |
| DEATH 死神 | 给予`{Doom}`层灾厄。 |
| THE_SUN 太阳 | 抽`{Cards}`张牌。获得`{Energy:energyIcons()}`。在你的抽牌堆中加入2张煤灰。 |
| THE_STAR 星星 | 在下个回合获得`{Energy:energyIcons()}`并抽`{Cards}`张牌。 |
| THE_HERMIT 隐者 | 丢弃一张牌。抽`{Cards}`张牌。被如此丢弃的诅咒牌会被消耗。 |
| THE_FOOL 愚者 | 打出你手牌中的随机`{Cards}`张牌。 |
| THE_MOON 月亮 | 用小刀`{IfUpgraded:show(+)}`填满你的手牌。 |
| JUSTICE 正义 | 造成`{Damage}`点伤害。 |
| THE_CHARIOT 战车 | 对所有敌人造成`{Damage}`点伤害。 |
| JUDGEMENT 审判 | 如果目标敌人的生命值小于等于`{Threshold}`点，则将其生命值变为0。 |
| THE_TOWER 高塔 | 造成`{ExtraDamage}`×当前楼层数的伤害。 |

数值出处（`MegaCrit.Sts2.Core.Models.Cards.*`，0.113 反编译）：

| 牌 | CanonicalVars | 升级 |
|---|---|---|
| MythicForm | —（Ethereal） | 去 Ethereal |
| TheEmperor | EnergyVar(3) | +1 |
| TheEmpress | DynamicVar("Power",3) | +1 |
| TheHierophant | CardsVar(3) | +1 |
| Temperance | BlockVar(20) | +5 |
| Strength | PowerVar\<StrengthPower>(4) | +1 |
| TheLovers | — | 生成牌升级 |
| Soul | CardsVar(2) | +1 |
| WheelOfFortune | CardsVar(7) | +2 |
| TheMagician | RepeatVar(3) | +1 |
| TheHangedMan | HpLossVar(6) | −3 |
| TheDevil | — | — |
| TheHighPriestess | CardsVar(4) | +1 |
| TheWorld | CardsVar(5) | +2 |
| Death | PowerVar\<DoomPower>(66) | +15 |
| TheSun | CardsVar(2), EnergyVar(2) | 各 +1 |
| TheStar | CardsVar(3), EnergyVar(3) | 各 +1 |
| TheHermit | CardsVar(3) | +1 |
| TheFool | CardsVar(2) | +1 |
| TheMoon | — | 小刀+ |
| Justice | DamageVar(30) | +5 |
| TheChariot | DamageVar(25) | +5 |
| Judgement | IntVar("Threshold",30) | +10 |
| TheTower | CalculationBase(0)+ExtraDamage(1)×TotalFloor | ExtraDamage +1 |

⚠ **和用户截图表数字不同的两处**（截图是斗兽场那份旧表的文案，0.114 行为已经变了）：
隐者抽 3（截图 2）、星星 3 能量 3 张（截图 4 能量）。以反编译为准，注释里写明来源。

## 5. 验证

1. 编译 111/113/手机 三个目标 0 错误。
2. 部署后 `mod_log.txt` 出现 `[CharBoss] 本地化覆盖：cards 表已合并 48 键` + 每键「覆盖前原文」。
3. 进斗兽场打塔罗愚，看手牌里 神话形态 / 皇帝 / 星星 / 隐者 / 力量 / 灵魂 的标题与描述。
