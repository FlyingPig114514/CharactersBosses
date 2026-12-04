# 角色 Boss 台词：语气规格（**不含游戏原文**）

> 为什么有这份文档：`docs/plans/ancients-dialogue.md` 那份是**游戏本体的逐字原文**
> （306 行先古之民对话 + 角色自述/引语，MegaCrit 的本地化文本）——
> 那是别人的版权内容，**不进仓库**，只留本机参考（已加进 `.gitignore`）。
> 这个文件是**我们自己的写作规格**：只描述「怎么说话」，不复制任何一句原文。
> 需要查原文时按 §5 的命令在本机重新导出。

---

## 0. 一句话规格

| 角色 | 一句话 |
|---|---|
| 铁甲战士 | 只会用**断裂的短句**吼命令与宿命，从不解释理由 |
| 静默猎手 | **基本不说话**：默认是一串省略号，需要信息时用**动作描写**代替台词 |
| 故障机器人 | **从不说人话**：只有包在尖括号里的机械拟声，情绪靠括号里的形容词 |
| 亡灵契约师 | 唯一说**完整句子**的角色：平静、务实、交易式，一开口就是目的 |
| 储君 | 话最多：长句 + 感叹号，爱面子、爱自夸、爱喝茶 |
| 愚者 | 只有拟声（一个字的音节），靠颜色标签区分情绪，别人替它解读 |

---

## 1. 逐角色规格

### 1.1 铁甲战士（`IRONCLAD`）

- **长度**：中文 ≤ 10 字；经常只有 2～4 个词的短语堆叠。
- **标点**：省略号切分短语；句末常用感叹号；几乎不用问号（用时也是质问，不是询问）。
- **可用意象**：部落、军械/剑、火焰、敌人、杀戮、复仇对象（建筑师）、抹不掉的天命。
- **代词**：他 / 他的。
- **我们的用法（v0.2.1092，用户点名）**：他**每一回合第一次打出那 8 张攻击牌之一、并且伤害落地**时会「吼叫」
  （`Core/BossVoice.AttackVoiceCards`：痛击 / 完美打击 / 突破 / 全身撞击 / 巨石 / 彼岸咆哮 / 闪电霹雳 / 欺凌），
  **吼叫的同一刻**头顶气泡说一句，内容从 `BossDefinition.RoarLines` 里挑（目前 3 句，见 §4）。
  **死亡不经过这条路径** ⇒ 死亡只有吼叫、不说话。
- **禁忌**：长句、敬语、比喻、幽默、说教、解释动机、自我怀疑的长篇独白。
- **验证法**：把台词念出来，如果需要换气超过一次 → 太长。

### 1.2 静默猎手（`SILENT`）

- **默认形态**：**不说话**。台词本体就是一行省略号。
- **需要推进场面时**：写**动作描写**，用斜体 + 小字号包起来（原版舞台指示的写法），
  例如「从阴影里走出来」「打完就撤、顺手拿走一件东西」这类行为，而不是让她开口。
- **必须开口时的极限**：5 字以内的断裂短语，词只取狩猎 / 毒 / 影子 / 姐妹 / 猎物。
- **可用意象**：姐妹们、狩猎与证明自己、刀与毒、被谁复活过这件事。
- **禁忌**：成段解释、情绪宣泄、讨好、玩笑、任何「温暖」的表达。
- **注意**：她的沉默和观者的沉默不是一回事 —— 观者是「不屑解释」，她是「不想说话」。

### 1.3 故障机器人（`DEFECT`）

- **从不说人话**。所有台词都是同一个模板：斜体 + 小字号的尖括号描述，
  括号里写**机械声的性质**（心情 + 声音）。
- **情绪只能靠形容词区分**：好奇 / 坚决 / 羞赧 / 恐惧 / 安静 / 问候 / 抗议 ……（自己新增也行，必须是「声音的性质」）。
- **崩溃/无法表达时的写法**：一句「随机混乱的词句」那种。
- **特殊形态**：可以整行写二进制或十六进制（原版就有这种「机器语言」写法）。
- **★ 我们现在的用法（v0.2.1090，用户点名）**：故障机器人的台词**一律用十六进制 + 抖动**，
  模仿官方「多人催场」那条的做法 ——
  · 编码：把英文串按 **4 个 ASCII 字节一组**写成 `0xXXXXXXXX`，组间一个空格；
    不足 4 字节时用空格（`0x20`）补满（例：`PROTECT` 7 字节 ⇒ 末组补一个空格）；
  · 外面必须套 `[jitter]…[/jitter]`（游戏里会抖）；
  · **不翻译**：16 个语言目录放同一串十六进制；
  · 想要「信号损坏」的观感就故意改 1～2 个字节（我们那条 `OVERLOAD` 就把 `R` 换成 `0x00`、`A` 换成 `4`）；
  · 编码/校验脚本：`.tmp/mk-hex.mjs`（会把每句解码回来核对，别手抄）。
- **禁忌**：口语、完整句、感叹号式人话、拟人化的温柔。

### 1.4 亡灵契约师（`NECROBINDER`）

- **长度**：完整句，一到两小句。
- **语气**：平静、低情绪、直接；对神也不客气，是**交易口吻**（要什么 / 付什么）。
- **唯一动机**：复仇（家人与自己的死）。提到「那只手」（奥斯提）时才会多一点温度。
- **破口**：谁说她的家人/那只手是「东西」，她会瞬间失控（这是她唯一会大声的时候）。
- **禁忌**：卖萌、抒情长段、对敌人示弱或怜悯、犹豫。

### 1.5 储君（`REGENT`）

- **长度**：可以长；感叹号多；爱在句子里插自我介绍式的自称。
- **性格**：自大 + 天真 + 好面子；被无礼对待会立刻顶回去；随时想喝茶/吃点心。
- **可用意象**：王位与礼仪、臣民与仆从、太空（他是星间来客）、赠礼与收藏。
- **自嘲**：可以轻描淡写地承认失败（一句带过那种），但不能真的认输。
- **禁忌**：阴沉、极简、认输、对失礼没反应。

### 1.6 愚者（`FOOL`）

- **只有拟声**：一两个音节的感叹词，加引号；情绪靠外层的颜色标签区分。
- **周围人的作用**：让**别的角色**去理解/误解他（旁白或对手的台词负责翻译）。
- **身份**：被赶出首都的音乐家；多人模式下他的「等待催促」是一句哼唱。
- **我们的用法（v0.2.1093，用户点名）**：打出不同塔罗牌叫不同声（走 `BossDefinition.CardPlayLines`，见 §4）。
  官方给他的词本来就是拟声（中文 叽 / 啾 / 哇，英文本体译作 **Ki / Cho / Wah**）
  ⇒ 其它语言照这三个音译写，不要意译成动物叫声。
- **禁忌**：写人话、写完整句。

---

## 2. 先古之民一侧的写法（以后要写互动时用）

不用记原文，记**标记法**就够了：游戏里每个先古之民都有固定的富文本标签，一挂上就「像他说的」：

| 先古之民 | 标记 / 语速 | 说话方式 |
|---|---|---|
| 涅奥 | 整句包气声标签；句子被省略号切得很碎 | 极慢、母性、宿命感 |
| 达弗 | 无特殊标签 | 话痨、推销、健忘、爱跑题 |
| 诺奴佩普 | 无特殊标签 | 优雅、审美控、挑衣服、有护卫 |
| 欧洛巴斯 | 感叹号密集、重复词 | 一惊一乍、短句 |
| 佩尔 | 整句包「若有所思」标签 | 困倦、慈父、劝人放下 |
| 坦克斯 | 整句加粗 | 战斗狂，只关心武器 |
| 特兹卡塔拉 | 强调词加抖动+加粗 | 亲昵、喂食、火 |
| 瓦库 | 关键词加气声标签 | 契约、诱惑、居高临下 |
| 建筑师 | 无标签 | 极短、轻蔑、不耐烦 |

---

## 3. 技术事实（写台词时真正会用到的）

1. **模组只能往「本体已有的表」里加 key**。`LocManager.LoadTablesFromPath` 只遍历
   `res://localization/<lang>/` 里**本体那几个 json 文件名**，再按同名文件合并模组的表 ⇒
   新开 `dialogue.json` 不会被加载，`new LocString("dialogue", …)` 直接抛 `LocException`。
   现在台词放在 **`monsters`** 表（`content/localization/*/monsters.json`，16 个语言）。
2. **气泡 API**：`TalkCmd.Play(LocString, Creature, VfxColor, VfxDuration)`。
   - 默认 `VfxDuration.Custom` 是「字数 × 0.12 秒」⇒ 字数极少的台词只有 0.5 秒，**看不见**；
     所以短台词要显式给 `Short`（1.5 秒）。
   - 颜色取**角色自己的** `CharacterModel.SpeechBubbleColor`（拿不到再退回紫色）。
3. **两个钩子**（都在 `BossDefinition` 上，数据驱动）：
   - `CardPlayLines`：卡牌 entry → 本地化表/key，打出这张牌就说这句；
     实现在 `CharBossMonster.PlayOne` 里、`CardCmd.AutoPlay` **之前**。
   - `FairySavedLine`：「瓶中精灵」救活她之后的一句，
     实现在 `Patches/BossFairyInABottlePatch` 的复活成功分支。
4. **一回合最多一句**：`CharBossMonster.SayLine` 顶部用「回合号」挡掉同回合的第二句
   （同一手可能连打多张名单牌，文案又是同一句，第二个气泡只会糊在一起）。

---

## 4. 我们自己的台词文案（可以写在仓库里）

| key | 表 | 内容 | 用在 |
|---|---|---|---|
| `FOOL_BOSS.line.wah` | `monsters` | “哇！”（其它语言 `“Wah!”`） | 愚者打出 正义 / 月亮 / 战车 / 死亡 / 塔 |
| `FOOL_BOSS.line.cho` | `monsters` | “啾！”（`“Cho!”`） | 愚者打出 节制 |
| `FOOL_BOSS.line.ki` | `monsters` | “叽！”（`“Ki!”`，zht 作「嘰」） | 愚者打出 神话形态 / 魔术师 / 审判 / 恋人 |
| `IRONCLAD_BOSS.line.roar_1` | `monsters` | 敌人……⏎杀戮…… | 铁甲战士吼叫时（3 句里随机一条） |
| `IRONCLAD_BOSS.line.roar_2` | `monsters` | 杀戮…… | 同上 |
| `IRONCLAD_BOSS.line.roar_3` | `monsters` | ……受死 | 同上 |
| `SILENT_BOSS.line.silence` | `monsters` | 「……」 | 静默猎手打出 飞镖 / 连续反弹 / 回响斩击 / 华丽收场 / 谋杀 / 刀扇 / 终结技 |
| `SILENT_BREWER.line.fairy` | `monsters` | 「……」 | 炼药猎被「瓶中精灵」救活 |
| `DEFECT_BOSS.line.i_am_the_most_powerful` | `monsters` | 十六进制 `I AM THE MOST POWERFUL CHARACTER` | 能力机第 1 回合打「偏差认知+」（梗：1 代偏差认知测试画风他把自己排在尖塔强度表第一） |
| `DEFECT_BOSS.line.burn_out` | `monsters` | 十六进制 `BURN OUT` | 状态机打「散射炮」（英文取自 1 代崩坠 `AUTOMATON-BURN_OUT`「燃烧殆尽」） |
| `DEFECT_BOSS.line.protect` | `monsters` | 十六进制 `PROTECT` | 能力机打「缓冲」 |
| `DEFECT_BOSS.line.freeze_protect` | `monsters` | 十六进制 `FREEZE PROTECT` | 能力机打「冰川」/「休眠」（多人换牌会把冰川换成休眠） |
| `DEFECT_BOSS.line.overload` | `monsters` | 十六进制 `OVER<NUL>LO4D`（**故意坏 2 处**） | 物理机 / 事件机打「超能光束」 |

> 台词挂在哪：`BossDefinition.CardPlayLines`（角色通用）/ `CardPlayLinesByAct`（按幕，故障三幕是三套设计）/
> `BossVariant.CardPlayLines`（变体，如状态机 / 事件机）。取用顺序 **变体 > 按幕 > 角色通用**。
> 一回合最多一句（每个 Boss 各自计；多人时几只 Boss 可以各说一句）。

---

## 5. 原文在哪（本机，不进仓库）

| 位置 | 内容 |
|---|---|
| `docs/plans/ancients-dialogue.md` | 全本（按角色汇总 + 语气画像 + 角色自述语音），**已加 `.gitignore`** |
| `tools/tmp/ancient/dialogues.json` | 结构化数据，**每行中英双语**（`speaker` / `zh` / `en` / 按钮文字 / `visitIndex` / `repeating`） |
| `tools/tmp/loc/{zhs,eng}_ancients.json`、`{zhs,eng}_characters.json` | 从游戏 pck 直接导出的原始表 |
| `tools/ancient-dialogue.mjs`、`tools/ancient-dialogue-doc.mjs` | 合并 + 生成脚本（`tools/*` 默认被忽略） |

重新导出的步骤：

```powershell
# 1) 从游戏 pck 导出本地化表
$godot  = "tools\godot\Godot_v4.5.1-stable_mono_win64_console.exe"
$pck    = "D:\SteamLibrary\steamapps\common\Slay the Spire 2\SlayTheSpire2.pck"
$script = (Resolve-Path tools\loc-dump\dump_loc.gd).Path
& $godot --headless --path tools\pck_builder --script $script -- $pck (Resolve-Path tools\tmp\loc).Path "zhs,eng" "ancients,characters"

# 2) 反编译对话相关类型（VisitIndex 在 9 个先古事件类里）
$env:DOTNET_ROOT = (Resolve-Path tools\dotnet).Path; $env:DOTNET_MULTILEVEL_LOOKUP = "0"
$cli = "tools\ilspy-cli\bin\Release\net10.0\ilspycli.exe"
$dll = "D:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64\sts2.dll"
foreach ($n in "Darv","Neow","Orobas","Pael","Tanx","Tezcatara","Vakuu","Nonupeipe","TheArchitect") {
  & $cli type $dll "MegaCrit.Sts2.Core.Models.Events.$n" | Out-String |
    Set-Content -Encoding utf8 ".tmp\ancient\ev-$n.cs"
}

# 3) 合并 + 出文档
node tools\ancient-dialogue.mjs        # → tools/tmp/ancient/dialogues.json
node tools\ancient-dialogue-doc.mjs    # → docs/plans/ancients-dialogue.md（本机参考）
```
