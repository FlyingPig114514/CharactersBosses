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

## 3. 运行期时序（★ v0.2.1727 起：**立刻开**，不再等 0.5 秒）

`SetUpBackground` 那一刻 **Boss 的 `NCreature` 还没建**（`CreateEnemyNodes` 在后面）。
- v0.2.1609 ~ v0.2.1726 的做法：先挂节点，`SceneTree.CreateTimer(0.5)` 之后才 `open_domain` ⇒
  用户看到的是「**刚进 boss 战先露 0.5 秒原版背景**，然后才换动态背景」（2026-12-28 用户点出来的）。
- **现在（v0.2.1727）**：`SetUpBackground` 里**立刻** `open_domain(bg, creature_or_null, effect, true)`；
  `creature` 还没建好就传 `null` —— `domain_background.gd` 内部是
  `if is_instance_valid(_creature): … _center = core / view_size`，所以没有它也能开（先用默认中心 0.3/0.5）。
  随后 **0.05 秒一次的短轮询**等 Boss 节点出现，一出现就 `node.Set("_creature", c)` 绑上去，
  之后脚本每帧自己校正中心。日志：`… 的 Boss 节点已就位 ⇒ 已绑上（第 N 次轮询 ≈ N*50 ms）`。
- 愚者花海同理：以前等 0.5 秒才 `open_domain(她的位置, false)`，现在**立刻**用默认落点 `(0.72, 0.5)`
  入场，再用同样的短轮询 `set_origin(她的位置)` 把花海中心挪过去
  （`FoolRoom.gd` 本来就提供了 `set_origin`）。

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

---

## 7. 愚者《天地为弦》/ 微风花海（v0.2.1721，2026-12-27）

> 用户：「`Vantom-Fool-Meadow.zip` 墨影幻灵作者给的愚者 boss 的 boss 战背景，加上」。
> 素材在仓库根的 `Vantom-Fool-Meadow.zip`（**未入 git**，`*.zip` 被 ignore）。
> 解出来的源在 `.tmp\Vantom-Fool-Meadow-src\`（`.tmp` 也不入 git）。

**和 §1~§3 那五套不是同一个机制**（别按老经验改）：

| | 五角色（burn/silent/stars/data/grimoire） | 愚者（花海） |
|---|---|---|
| 入口 | `domain_background.gd`（`extends Node2D`） | `FoolRoom.gd`（**`extends ColorRect`**） |
| 原版背景 | 被 reparent 进它的 SubViewport 合成 | **不动原版背景**，自己是**叠加层** |
| 接口 | `open_domain(bg, creature, effect, instant)` | `open_domain(origin, instant)` / `set_origin` / `play_voice(0..2)` / `wilt_flowers` / `close_domain` |
| 挂点 | `NCombatRoom` 上（z=−4096 绝对） | **`CombatSceneContainer` 里、`BgContainer` 紧后面** |

**接入点（`src/Hooks/Core/FoolMeadow.cs`）**：

1. `BossRoomBackgroundPatch.Apply` 里**先判 `FOOL_` 前缀**（`FOOL_TAROT_BOSS_ENCOUNTER` = 塔罗愚）⇒ `FoolMeadow.TryOpen`；
   成功就结束，失败再走原来的 `Table`（愚者不在表里 ⇒ 最终保持原版背景）。
2. 资源：`.tmp\prep-vantom-fool.py` 把 `Godot/FoolMeadow/*`（`.gd` / `.gdshader` / `.png`，丢 `.import`/`.uid`）
   搬进 `tools\art\vantom_fool\`，`res://FoolMeadow/` → `res://CharacterBosses/vantom_fool/`，
   `preload(*.png)` → 运行期 `_tex()`、`preload(*.gdshader)` → `load()`（PCK 里没有 `.import`/`.ctex`）。
   `tools\art\pck_extras.txt` 追加 7 行（PCK 额外文件从 257 → **264**）。
3. 时序：`SetUpBackground` 后 0.5 s 才 `open_domain(她的横向位置比例, 0.50, false)`
   （`false` = 播 **2.45 s 入场**；那一刻 Boss 的 `NCreature` 才建好，拿她的位置当花海中心）。
4. 事件：**她每打出一张牌**（`CharBossMonster.PlayOne` 里与 `SlyBgm` / `SlyPetalVfx` 同一处调）
   ⇒ `play_voice(...)`：**攻击 = 哇(0/玫红)、技能 = 啾(1/青蓝)、能力 = 叽(2/明黄)**；
   **玩家回合结束**（`Hook.AfterSideTurnEnd` 后缀、`side == Player`）⇒ `wilt_flowers()`（花散、草坡留着）。
   ⚠ v0.2.1734 之前这里是 `side == Enemy`（她的回合结束就谢）⇒ 玩家自己那一整个回合都看不到花，
   用户 2026-12-29 要求延后到「她下个回合开始（= 玩家回合结束）」。**花出现**的时机与条件没动。

**踩过的两个坑（都是实机截图发现的）**：

1. **花海把整屏盖住了 —— 愚者和玩家都不见了**：一开始把节点挂在 `NCombatRoom` 上（z=0），
   而生物容器 `AllyContainer / EnemyContainer` 的**有效 z 是 −10** ⇒ 我们画在它们**上面**。
   把 z 也压到 −10 也没用 —— 日志打出来才发现**原版背景与生物容器都在 `CombatSceneContainer` 里**，
   同级 z 之间按**树序**排 ⇒ 挂在房间上必然排在它后面。
   正解：**把节点挂进 `CombatSceneContainer`、插在 `BgContainer` 的紧后面**
   （日志：`BgContainer / CharacterBossesFoolMeadow / BackCombatVfxContainer / AllyContainer / EnemyContainer`，全部 −10）。
2. **花海没铺满（用户截图：「这为啥没铺满？」）**：房间只有 **1920×1080**，窗口是 16:10（2560×1600）
   ⇒ 房间四周有一圈「房间外」的原版背景（黑边），而花海是 `CombatSceneContainer` 的子节点
   ⇒ 尺寸只跟 1920×1080 ⇒ 黑边露出来。修法（v0.2.1722）：`FoolMeadow.FitToScreen` 把**视口整块**
   经「父节点全局变换求逆」反算到父节点坐标系再写 `Position/Size`（实测 `pos=(-240,-110)
   size=(2400,1350)` ⇒ 全局正好从 `(0,0)` 起、覆盖整个视口），并挂 `Viewport.SizeChanged` 跟着窗口尺寸重算。

### 7.1 作者 2026-12-29 更新：**盛夏树荫 · 抽枝成弓**（v0.2.1732）

用户：「墨影幻灵作者更新了愚者 boss 的背景，换一下」⇒ 素材包换成 `Vantom-Fool-Summer.zip`（解到
`.tmp\vantom-summer\`）。**接口一字未变**（`open_domain` / `set_origin` / `play_voice` / `wilt_flowers` /
`close_domain`，另外多了个可选的 `set_backdrop_texture`），所以 `FoolMeadow.cs` 只改注释与日志文案。

| | 旧（微风花海） | 新（盛夏） |
|---|---|---|
| 舞台全景 | `seed_theater.png` | **`seed_panorama.png`** |
| 花朵图集 | `meadow_flowers.png` | **`meadow_blossoms.png`** |
| 树冠 | — | **`meadow_crown.png`**（`meadow_gust.gd` 里用） |
| 着色器 | `domain_seeds.gdshader` | 同左 + **`meadow_air.gdshader`**（第二个） |
| 入场 | 2.45 s | **4.1 s** |
| 体积 | 约 2.5 MB | 约 4.4 MB（`meadow_gust.gd` 3.6 KB → 33 KB） |

⚠ 作者 README 明确要求「**整目录替换**，避免新旧脚本混用」⇒ `prep-vantom-fool.py` 现在**先 `rmtree`
再铺**；`tools\art\pck_extras.txt` 的 `vantom_fool` 段从 7 行换成 9 行（PCK 额外文件 264 → **266**）。
3. **截图别用非 DPI 感知的 `GetWindowRect`**：本机窗口物理尺寸 2562×1600，非 DPI 感知的
   PowerShell 报 1708×1067 ⇒ `PrintWindow` 只截到左上角一块，**看起来就像「Boss 不见了」**
   （实测「矩形」诊断里愚者节点明明 `可见@(1440, 680)`）。现在统一用 `.tmp\shot-dpi.ps1`（先 `SetProcessDPIAware()`）。

**实机验收（2026-12-27）**：`fight FOOL_TAROT_BOSS_ENCOUNTER` 打了一场，日志：

```
[CharBoss] 愚者花海： FOOL_TAROT ⇒ 挂上「愚者《天地为弦》/ 微风花海」（落点 (0.75, 0.5)；第 1 个子节点；入场 2.45 秒）
[CharBoss] 愚者花海：层次 — 我们 在「CombatSceneContainer」第 1 位 z=0相(有效 -10)；… BgContainer / 我们 / Ally / Enemy
[CharBoss] 愚者花海：矩形 — 我们 pos=(0,0) size=(1920,1080) 锚=0/0/1/1 可见=True｜EnemyContainer 孩子[Creature可见@(1440,680)]
[CharBoss] 愚者花海： 第一朵花：MYTHIC_FORM（Power）⇒ play_voice(2)
```

`godot.log` 无任何脚本/着色器错误；截图 `.tmp\shots\fool_meadow_flowers.png`（花海 + 愚者 + 玩家 + 手牌都在）。
离屏脚本自检也做过（`.tmp\foolcheck\`：`--check-only` 三份 `.gd` 全过；`FoolRoom` 实例化 →
`open_domain / play_voice×3 / wilt_flowers / close_domain` 全部无错）。
