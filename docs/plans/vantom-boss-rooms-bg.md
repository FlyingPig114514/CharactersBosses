# 联动背景：Vantom「主场优势」（v0.2.1607 → v0.2.1609）

> 一句话：**本模组的 Boss 战背景，换成 Vantom-Boss-Rooms 那套按角色分的主题场景**（带着色器的动态版）。
> 用户 2026-12-24 需求：「让本模组的 boss 战使用其模组中一个遗物提供的背景。目前有原版前五个角色
> （战猎储骨机）的背景。把这五个角色的 boss 的 boss 战的背景替换成对应角色的图试一下
> （轰击储和碎屑储也换）（愚者、观者、蕾忍 boss 的 boss 背景不变）」→ 之后：「把动态图搞进来试试」。

## 1. 映射（`src/Hooks/Patches/BossRoomBackgroundPatch.cs` 的 `Table`）

按 **encounter id 前缀**判角色（前缀取不到就退回原版背景，不猜）：

| 前缀 | 场景 | 效果 key | 静态兜底图 |
|------|------|----------|-----------|
| `IRONCLAD_` | 铁甲战士 · 焚营烟火 | `burn` | `images/bg/vantom_ironclad.png` |
| `SILENT_` | 静默猎手 · 月下骨庭 | `silent` | `…_silent.png` |
| `REGENT_` | 储君 · 星空王庭（**含轰击储 `REGENT_BOMBARD` / 碎屑储 `REGENT_DEBRIS`**） | `stars` | `…_regent.png` |
| `DEFECT_` | 故障机器人 · 数据空间 | `data` | `…_defect.png` |
| `NECROBINDER_` | 亡灵契约师 · 魔典之中 | `grimoire` | `…_necrobinder.png` |
| `FOOL_` / `WATCHER_` / `NINJA_` | **不动** | — | — |

钩子：`[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.SetUpBackground))]` 后缀。
encounter id 用反射从 `NCombatRoom._visuals.Encounter.Id.Entry` 取（取不到再退
`CombatManager.Instance.DebugOnlyGetState().Encounter.Id.Entry`）。

## 2. 资源怎么进 PCK

- 源：`Vantom-Boss-Rooms/Godot/VantomBossRooms/`（对方作者的工程，**只读**；仓库里那份未入 git）。
- 搬到 `tools\art\vantom_rooms\`（`.gd` / `.gdshader` / `.png` / `.ttf`，不要 `.import` / `.uid`），
  由 `.tmp\prep-vantom-rooms.py` 做三件事：
  1. `res://VantomBossRooms/` → `res://CharacterBosses/vantom/`（**必须改名**，否则和他们模组自己的路径撞）；
  2. `load("*.png")` → `_tex("*.png")`（读原始 PNG 字节建 `ImageTexture`：PCK 里没有 `.import` / `.ctex`）；
  3. `grimoire_fold.gd` 的 `const BOOK/HOOK = preload(...)` → 运行期 `_book()` / `_hook()` 懒加载
     （`preload` 在 PCK 裸文件上拿不到纹理）。
- 打包清单：`tools\art\pck_extras.txt` 追加这 24 个文件 + 5 张静态兜底图。
- 五套静态图另存 `tools\art\bg\vantom\*.png`（v0.2.1607 的「静态图兜底」用）。

## 3. 运行期时序（为什么是 0.5 秒后再 `open_domain`）

`SetUpBackground` 那一刻 **Boss 的 `NCreature` 还没建**（`CreateEnemyNodes` 在后面）⇒
先把节点挂到 `NCombatRoom` 上，`SceneTree.CreateTimer(0.5)` 之后才
`node.Call("open_domain", room.Background, creature, effect, /*instant*/ true)`。
`instant = true` 直接驻场（`false` 是「刚进房间」的入场动画，先不冒险）。

**不要**藏原版背景：他们脚本会把 `room.Background` 自己 reparent 进内部的 `SubViewport`，
再拿着色器把「原版背景 + 天空 / 火焰 / 星空 / 水面 / 魔典」合成出来（只有退回静态图时才藏）。
静态图路径的 `TextureRect` 要挂在 **`NCombatRoom`** 上并 `MoveChild(…, 0)`
（`%BgContainer` 的 `Size` 恒为 0×0，挂上去看不见）。

## 4. 踩过的坑（v0.2.1608 → 1609）

1. **GDScript 缩进**：源文件用空格，我们追加的 `_tex` 助手用了 `\t`
   ⇒ `SCRIPT ERROR: Parse Error: Used tab character for indentation instead of space as used before in the file.`
   ⇒ `Failed to load script "res://CharacterBosses/vantom/domain_background.gd"` ⇒ 脚本拿不到 ⇒ 只能退静态图。
   现在 `.tmp\prep-vantom-rooms.py` 的助手块一律用 4 空格。
2. **`preload` 被误伤**：正则 `load\(…png\)` 会匹配进 `preload(...)` 的尾巴，把 `preload(` 变成
   `pre_tex(`。改成 `(?<!pre)load\(…\)`。
3. **实例化**：`res.Call("new")` 在脚本解析失败时只会得到 null（日志里就是「脚本 new 出来不是 Node2D」）。
   现在先走 C# 绑定的 `GDScript.New()`，拿不到再退 `Object.Call("new")`。
4. `mod_log.txt` 里出现过一行「播「P#ef8d21 · 月下骨庭」」——那是 `LogSink` 后台批量落盘
   与别的行串了字节（`P#ef8d21` 是当场某个对象的指针写法），**不是**标签串损坏，标签本身没问题。

## 5. 实机验收（v0.2.1609，2026-12-24）

五间房各打一次，`mod_log.txt` 都有：

```
[CharBoss] Vantom 动态背景：<ENCOUNTER> ⇒ 播「<场景名>」的**动态**版（effect=<key>，instant=驻场；视口 1920×1080；Boss 节点=有）
```

- 验过的 encounter：`IRONCLAD_ANGER_BOSS_ENCOUNTER`、`SILENT_SLY_BOSS_ENCOUNTER`、
  `REGENT_DEBRIS_BOSS_ENCOUNTER`（碎屑储）、`DEFECT_DARK_BOSS_ENCOUNTER`、`NECROBINDER_FLESH_BOSS_ENCOUNTER`。
- 五张截图（`.tmp\shots\vantom_dyn*.png`）画面都对；**在动**：相隔 1.4 秒两张图，
  背景区域 26400 个采样点里 10.12% 像素发生变化（火焰 / 余烬 / 烟雾）。
- Boss 打完、进普通战斗：仍是原版背景（`normal_after_boss.png`）⇒ 没有残留。
- `godot.log` 里没有本模组相关的脚本/着色器错误（唯一那条 `Property set method not found`
  来自 STS2_MCP 的快速模式提示补丁，与本次无关）。

## 6. 还给对方作者的话（未做）

- 目前是**我们自己抄**一份资源进 PCK，不是运行期读他们模组（避免依赖顺序 / 版本漂移）。
  若以后要「跟着他们更新」，得改成运行期从 `res://VantomBossRooms/` 取。
- 他们 README 说「目标模组的实际接入尚未测试」，我们现在**测通了**，可以回话。
