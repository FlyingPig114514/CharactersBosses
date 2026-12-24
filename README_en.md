# Characters Bosses

Replaces **every act boss in Slay the Spire 2 with a boss played by one of the vanilla characters**.
Inspired by the Slay the Spire mod *Downfall*.

- Steam Workshop: **玩家角色Boss (Characters Bosses)** — item id `3830639796`
- Offline package: grab `CharacterBosses-v*.zip` from [**GitHub Releases**](https://github.com/FlyingPig114514/CharactersBosses/releases/latest)
- Optional integration: **[BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127)** — the settings screen is drawn by the mod itself (main-menu "Boss Settings" button, or F7 in game), so **it works without BaseLib**; with BaseLib installed you additionally get host-settings sync in multiplayer. ⚠ With the MLM mod launcher do **not** enable isolated mod loading — the game crashes on startup (that option is off by default; leave it that way).
- **One package supports 0.111 (stable), 0.113 (beta) and 0.115 (mainline)**: the game only loads an 11 KB shell DLL
  that detects the running version and loads the matching implementation. You don't have to pick.

## What it is

The Ironclad, Silent, Defect, Necrobinder, Regent and Fool can show up as your boss (plus 7 **Watcher** bosses,
which require a Watcher mod — see below):

- they bring their **own deck and relics** and actually play cards from their own class;
- their plays follow a **fixed script**, so intents are predictable (no random AI);
- every boss has a **unique special effect** (e.g. "Lightning Rod", "Call to Arms", "All for One");
- their HP scales up act by act (Neow's Blessing), so they are considerably tankier than you.

There are **49 boss slots** in total, registered as "**act N + character #M**": **act 1 = 13 / act 2 = 15 / act 3 = 21**
(Ironclad 7 / Silent 7 / Defect 7 / Necrobinder 6 / Regent 8 / Fool 1 / Watcher 7).
**7 of them are Watcher bosses**: they only appear if this mod and a Watcher mod — either
[Boninall's (3747526116)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747526116) or
[Lamall's (3747492505)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747492505) — are both installed
(if both are installed, the Boninall version takes priority).
The full roster with each boss's special effect (and the console command to fight it) is in
[`docs/bosses.md`](docs/bosses.md) (written in Chinese).

**6 ninja bosses are now built into this mod** (four of them used to be a separate add-on, "玩家boss：蕾忍",
workshop 3857148371, which got banned; 厨忍 comes from the author's `CharBossesChef`, 砂忍 from
`CharBossesSand` by 虚空大队友):
刀忍 (act 1) / 手忍 (act 2) / 姆忍 (act 2) / Jiahao Ninja (act 3) / 厨忍 (act 3) / Sand Ninja (act 3). Like the Watcher
bosses above they are **conditional**: they only appear if you also have the
[蕾忍 mod (3747530622)](https://steamcommunity.com/sharedfiles/filedetails/?id=3747530622) installed —
without it, not a single one of them shows up.
⚠ If you previously installed any of those separate add-ons (`CharBossesNinja` / `CharBossesChef` / `CharBossesSand`),
delete its folder under `mods` — the six bosses are part of this mod's own code now and need no add-on at all.

## Install

**Workshop (recommended)**: subscribe to this mod + BaseLib, enable it in the in-game mod list, restart.

**Offline zip**: extract the whole `CharacterBosses` folder into
`<Steam>\steamapps\common\Slay the Spire 2\mods\`. All DLLs / `.json` / `.pck` in it are required.

**Uninstall**: delete `mods\CharacterBosses\` (config and local logs live in `%APPDATA%\SlayTheSpire2\`).

## Multiplayer

- Up to **5 players** (up to **6** with a Watcher mod installed). Boss **HP does not scale** — instead the **number of bosses** equals the player count.
- Each player is "tracking-locked" by one boss: that boss's single-target attacks, random attacks, orbs and
  single-target special effects only affect that player; AoE attacks still hit everyone.
- Kill a boss → the player it locked is released. A player goes down → that boss re-locks the surviving
  player with the fewest lock stacks.
- Within one fight each character appears **at most once**; the **main boss character never repeats across the run**.

> ⚠ **All players must run the same mod version and the same gameplay settings.** Different versions or
> settings roll different lineups ⇒ state divergence. If you do hit a desync, please send both peers'
> `mod_log.txt` (`%APPDATA%\SlayTheSpire2\logs\`).

## Settings (in-game: Mod Config → CharacterBosses, or the main-menu "Boss Settings" button / F7)

| Option | Meaning |
|---|---|
| A1 · Maps & boss selection | Every map of all 3 acts is listed (**non-vanilla maps are off by default**). Each enabled map expands a checkbox grid underneath: **one column per character** (Silent → Defect → Necrobinder → Regent → Ironclad → Fool → Watcher), listing that character's designs for the act. At least 1 per character must stay checked (**2 in act 3**) — the UI refuses to go below that. The main boss is drawn from your picks; in multiplayer the host's selection wins, and partner bosses (2nd onwards) still come from the whole act roster |
| A2 · Share the pool with vanilla bosses / Never replace | When on, a replaced map randomly keeps its vanilla boss or uses a character boss; a sub-option can pin act 3 of Ascension 10 to one vanilla + one character fight. (If the workshop mod "BossPool" is installed, that whole section steps aside and its pool decides instead) |
| A3 · Neow's Blessing (player version) | Lets Neow's Blessing enter the player's own Ancient option pool: main toggle = it joins the roll for Neow's third (cost) option; sub-toggle = always offered |
| A4 · Local fight data (off by default) | When on, one line per boss fight is written locally (act/fight, ascension, players, boss HP, turns, seed…). The same section holds "export fight data" and "upload data" (**anonymous** — no SteamID / nickname, only usable while A4 is on, can be turned off anytime) |
| A5 · Where the logs are / one-click export | Shows the local log path and packages the logs for you (attach that when reporting a bug) |
| A6 · Boss fight BGM source | ① other vanilla bosses' music (default) ② Slay the Spire 1 boss music; plus an extra toggle "replace some boss music with this mod's own tracks" (on by default; currently Watcher Divinity / Grand Finale Silent) |
| B1 · Cricket Fight (monster brawl) | Only appears if the monster-brawl mod is installed |

## Known issues

- **Desyncs can still happen in multiplayer.** Balancing the same numbers for solo and co-op is hard —
  that is exactly why A5 statistics collection exists.
- Compatibility with other mods is best-effort; attach `mod_log.txt` when reporting an issue.

## Credits / Disclaimer

This mod uses art assets from Slay the Spire 2 itself, music from Slay the Spire and Slay the Spire 2, and art
assets from the Slay the Spire mod "Downfall". All of these assets remain the property of their respective
creators (MegaCrit and the author(s) of Downfall). This mod is provided **free of charge for non-commercial
use only** and is never sold in any form; upon request from the original authors the related content can be
removed at any time. Everything else (code, boss designs, etc.) is original to this mod, aside from a few
bosses that take inspiration from designs in Downfall.

The code was written by DeepSeek-Harness; the author is the lead designer. Thanks to 豌豆 (author of the
Vantom mod) for providing this mod's boss-room backgrounds, and to 虚空大队友 for the ninja-boss add-on he
created for this mod (now merged into it). Thanks to everyone who contributed content, tested and reported
bugs!

## Development

- Build / deploy / package / upload: `install-mod.bat` (install only; add `pack` to also package),
  `tools\pack-dist.ps1`
- Version control & release flow: [`docs/plans/git-github-workflow.md`](docs/plans/git-github-workflow.md)
- Conventions: `AGENTS.md`, `rules.md`, `rules_en.md`
- Design notes and investigations: `docs/plans/`
- Multi-target build: `src/CharacterBosses.csproj` builds `Sts2Target=111|113|115` into
  `CharacterBosses.Impl111.dll.bin` / `CharacterBosses.Impl113.dll.bin` / `CharacterBosses.Impl115.dll.bin`; the shell in `loader/` loads one at runtime (the `.bin` suffix keeps scanner mods such as CVC from mistaking them for separate mods).

## License

See [`LICENSE`](LICENSE).
