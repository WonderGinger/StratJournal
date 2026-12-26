# Strat Journal

A Celeste mod for learning strats by watching them. Each strat is a CelesteTAS `.tas` file that
plays the strat perfectly, with **annotations** in its comments that say what to show while it
plays: captions, arrows, zones, slow motion, pauses and frame windows.

Players open **Strat Journal** from the main menu (or the quick menu in a level), find a room and
press **Watch**. This readme is for people who **write strats**: how a strat file is laid out, and
every annotation for reference.

- [Requirements](#requirements)
- [A strat file](#a-strat-file)
- [Where strats go](#where-strats-go)
- [What gets listed](#what-gets-listed)
- [How annotations are written](#how-annotations-are-written)
- [Annotation reference](#annotation-reference)
- [Showing Frame Checker windows](#showing-frame-checker-windows)
- [Checking your strat](#checking-your-strat)
- [Building the mod](#building-the-mod)

## Requirements

- [Everest](https://everestapi.github.io/) 1.5935 or later
- [CelesteTAS](https://github.com/EverestAPI/CelesteTAS-EverestInterop) 3.47.0 or later, with
  Celeste Studio to write strats in
- [SpeedrunTool](https://github.com/DemoJameson/CelesteSpeedrunTool) 3.29.2 or later
- [Frame Checker](https://gamebanana.com/mods/703842) 0.5.0 or later, for strats that show frame windows

## A strat file

A strat is an ordinary TAS: it plays the same in CelesteTAS and Studio with or without this mod.
Comments that start with `# @` are annotations. An example (a placeholder that shows the format,
not a real strat):

```
# @Strat, "Placeholder (replace me)"
# @Checkpoint, Start
# @Tags, example
# @Room, 1
# @Note, "Forsaken City, room 1: runs right and jumps"

# loads room 1's spawn as a position, so Madeline respawns there (1 + 36 frames) without the intro
console load 1 19 144
   1
  36

# @Section, Run
# @Text, "Placeholder strat: run right", for=40
# @Marker, 64, 144, jump here, until=Landing
   30,R
# @Text, Jump, at=player, for=line
   10,R,J

# @Section, Landing
# @Zone, 120, 128, 143, 143, label="land here", lead=20, for=60
# @Text, "The zone showed up 20 frames early (lead=20)", at=bottom, for=60
   60,R
```

- The lines at the top say what the strat is: its name, checkpoint, tags, room and a note.
- `console load` sets it up. Loading a position (`console load 1 19 144`) and waiting for the
  respawn avoids the chapter's intro. Practice setups often load in the room before the strat's.
- The rest is the strat's inputs, with annotations above the lines they belong to.

## Where strats go

Strats are published in their own repository, **StratJournal-Strats**. **Fetch Strats** (Mod
Options → Strat Journal) downloads its latest release into `Saves/StratJournal/fetched/` in your
Celeste folder; only fetching writes there.

- It runs by itself once at launch while you have no strats (the folder is missing or holds no
  `.tas`); otherwise it only goes online when you press it. Either way, only to that repository's
  GitHub releases, over HTTPS.
- The new strats are unpacked beside the ones you have and swapped in only once they're complete,
  so a failed fetch changes nothing. It then says how many strats are new, updated or removed,
  and the button shows the day of the last fetch (or "Never fetched") while it's chosen.
- A release can need a newer Strat Journal (its `manifest.json` says which). Then nothing is
  fetched, and the strats you have stay until you update the mod.
- `Source` in `Saves/modsettings-StratJournal.celeste` names the repository (`owner/name`), to try
  a fork's release.

Each strat has its own folder. The repository's README has the layout:

```
strats/4a/old-trail/c-09_second-blockless/
  4a_c-09_second-blockless.tas    the strat
  preview.png                     optional: a screenshot shown on the strat's page (or .jpg)
  experiment.csv                  optional: Frame Checker results, to place # @Check
  experiment_durations.csv        optional: Frame Checker durations, to watch each trial
```

- The journal reads nothing from folder or file names: a strat's `# @` lines say what it is.
- Folders whose names start with `.` or `_` are skipped: keep files there that strats `Read` but
  that aren't strats themselves.
- **preview.png** (or **preview.jpg** / **preview.jpeg**) is shown on the strat's page; with
  more than one, the PNG wins. A game screenshot of the room (16:9) fits best.
- **CelesteTAS's "Auto-pause draft on end" toast** in Studio goes away with a timing command in
  the strat, such as a `RealTime:` line at the end (CelesteTAS fills in the time when the run
  ends). Ctrl+T in Studio only adds a timestamp comment, which doesn't count. The journal leaves
  timing commands out when it plays a strat, so it still pauses at the end there.

### Working on strats: Author Mode

Your own folders, such as your clone of the strats repository, are **working copies**. To add one,
copy its path (in Explorer: right-click the folder → Copy as path), then choose **Add Folder from
Clipboard** in Mod Options → Strat Journal. Each one gets a **Remove** entry there.

- **Author Mode** (Mod Options → Strat Journal, shown once you have a folder) reads them.
  A strat folder in one replaces the published one at the same path (`strats/4a/old-trail/...`),
  so you see your edit where players will see the strat. The book says "Author Mode" at the top
  and marks those strats "local".
- Switch it off to see exactly what players get.
- The journal reads a file again whenever it has changed, the next time the journal opens.
- Drafts (files without a `# @Strat` line, like Frame Checker experiments) aren't listed, but
  still play from Studio with their annotations.

## What gets listed

A strat shows up in the journal when it has all of these:

1. **A `# @Strat` line.** Files without one are drafts. They still play, with their annotations,
   from Studio, but players don't see them.
2. **A `console load` of a chapter the player has installed.** The first one in the file counts,
   including through `Read`.
3. **One room it's about.** Room labels (`#lvl_c-09`, which Studio can add for you) mark the rooms
   a TAS goes through. With exactly one, that's the strat's room. With none, or several, say which with
   `# @Room, c-09`.
4. **A `# @Checkpoint` line** naming its checkpoint as the game shows it: `# @Checkpoint, Old Trail`.

Strats are checked before they're published, so the journal takes these lines as they're written.

The journal lists strats by chapter, then checkpoint, then room. A room can have several strats.

## How annotations are written

```
# @Kind, argument, argument, option=value, option=value
```

- **The kind** comes right after `# @`. Kind and option names aren't case-sensitive.
- `# @Kind` is the quickest to type in Studio, which types `# ` when you press `#`. Spaces between
  `#` and `@`, and after `@`, don't matter: `#@ Kind` and `# @ Kind` are the same line.
- **Arguments** are separated by commas, as in CelesteTAS commands.
- **Quotes:** put text in double quotes when it contains a comma or `=`:
  `# @Text, "Wait, then jump"`. Inside quotes, `\"` is a quote.
- **Line breaks:** `\n` in the text of a `Text`, `Marker`, `Zone`, `Check` or `Pause` starts a new
  line: `# @Text, Hold jump\nuntil the wall`.
- **Options** (`name=value`) come after the arguments, in any order, each at most once.

**When an annotation shows.** It starts on the frame of the **next input line below it**, the same
way CelesteTAS attaches comments to frames. Several annotations can sit above one line. To start one
partway through a long line, split the line: `40,R` becomes `12,R` and `28,R`.

## Annotation reference

### About the strat

These lines describe the strat. They're shown on its page and searched, and they can go anywhere
in the file; the top is easiest to read.

| Line | Value | Notes |
|---|---|---|
| `# @Strat` | an optional name | Lists the file in the journal. Most strats are just "the strat for this room" and need no name. A name, when given, heads the strat's page and labels it. |
| `# @Room` | a room's debug name: `c-09` (or `lvl_c-09`) | The room the strat is about. Needed only when the file has no room label or several. |
| `# @Category` | one or more, comma-separated: `Any%, ARB` | The speedrun categories it's for. |
| `# @Tags` | one or more, comma-separated: `blockless, cycle` | Words players can search for. More `Tags` lines add more. |
| `# @Credit` | one or more names, comma-separated | The strat's authors, shown as "By …". More `Credit` lines add more. |
| `# @Date` | `yyyy-MM-dd`, `yyyy-MM` or `yyyy`: `2026-12-14`, `2026-12`, `2019` | When the strat was found or written; leave it out when that isn't known. Players can search with `after:2026-06` and `before:2027` (a year or month counts as its start: `after:2019-06` doesn't find `2019`). |
| `# @Checkpoint` | a checkpoint's name as an English game shows it: `Old Trail`, `Unravelling`, or `Start` | The checkpoint the strat is listed under, shown in English in every language. Every strat needs one. |
| `# @Note` | text | Shown on the strat's page. Each `Note` line is a line of its own. |

### On screen

These draw while the strat plays. They take the timing options below.

| Kind | Arguments | Draws | Shown by default |
|---|---|---|---|
| `Text` | the text | A caption. `at=` places it: `top` (the default), `bottom`, `center`, or `player` (next to Madeline, following her). With `at=player`, `side=` puts it `above` (the default), `below`, `left` or `right` of her. `x=` and `y=` move it from there, in game pixels (the screen is 320 × 180; y goes down): `x=-20` is 20 pixels left. | 60 frames |
| `Marker` | `x, y` and an optional label | A pin on a spot in the room: a dot, a short stem and the label past it. The label can also be given as `label=`. `side=` puts the stem and label `above` (the default), `below`, `left` or `right` of the spot, for spots near the screen's edges. | to the end |
| `Zone` | `left, top, right, bottom` and an optional label | A rectangle in the room, with the label. The label can also be given as `label=`. `side=` puts the label outside the middle of the `above` (the default), `below`, `left` or `right` edge. | to the end |

Coordinates are world pixels: the same numbers CelesteTAS's info HUD shows for Madeline's position.
For a `Zone`, hold the info HUD key and right-drag a box over the room: CelesteTAS copies its edges
in this order, ready to paste after `# @Zone, `. Right and bottom are inside the box.

### Timing options

For `Text`, `Marker`, `Zone` and `Check`.

| Option | Shows the annotation |
|---|---|
| `for=N` | for N frames |
| `for=line` | while the input line below it lasts |
| `until=name` | until a later section, label or comment with that name: `until=Landing` stops at `# @Section, Landing` or `#Landing` |
| `until=end` | until the strat ends |
| `lead=N` | N frames early, as a cue before the input is due (combines with the others) |

Give `for` or `until`, not both.

### Playback

These change how the strat plays when someone watches it.

| Line | Arguments | What it does |
|---|---|---|
| `# @Section` | a name | Starts a part of the strat. Its name shows at the top while it plays, and the strat's page has a **Watch From** for each section. |
| `# @Speed` | a number above 0 and below 5: `0.25` | Plays the lines below it at that speed, until the next `Speed` line (`# @Speed, 1` is normal again). The speed shows at the top ("0.25x"). From the journal, while its bar's "Auto timing" box is ticked: it is when watching starts, and the viewer pausing, stepping, seeking or picking a speed unticks it. In Studio, use CelesteTAS breakpoints (`***0.25`) instead. |
| `# @Pause` | seconds (up to 60), then optional text | Stops before the line below it for that long, with "Paused", a filling bar and the text. One pause per frame. Like `Speed`, only from the journal, while "Auto timing" is ticked; Studio ignores it. |
| `# @Check` | the text; `side=` and the timing options | Shows the text for the Frame Checker lines above the same input line: see below. |

`Speed` and `Pause` take no options. `Check` takes `side=` and the timing options below.

A strat's own CelesteTAS breakpoints (`***`) still work: when watched, it fast-forwards to them
without stopping.

### Planned kinds

`Prompt`, `Setup`, `Train`, `TrainEnd`, `Goal`, `Fail`, `Timing`, `MaxFrames`, `Sound` and `Trail`
are reserved for later features, such as practising a strat yourself. Lines with them aren't
mistakes, but they don't do anything yet.

## Showing Frame Checker windows

Frame Checker lines (`# range: 13..14`, `# until: …`, `# fail: …`,
`# timeout: …`) test which frames an input works on. See Frame Checker's own documentation for
how to write them. A `# @Check` above the **same input line** shows them while that line plays:

```
# @Check, "Jump on either of the last 2 frames", side=below
# range: 13..14
  13,R,Z
```

- **The text:** your words after `Check`. A `Check` without them is a mistake.
- **Where it goes:** for a `# range:` line, beside Frame Checker's boxes for that range (Madeline's
  hitbox where each value ended the line), in mint. `side=` picks `above` (the default), `below`,
  `left` or `right` of them. This needs the export, `experiment.csv`, beside the strat in its
  folder, from this strat: the same side and the same ranges. Without it, the strat's page lists
  a mistake and the text sits at the bottom of the screen, as it does for `# until:` or `# fail:`
  lines with no range.
- **When it shows:** while the input line plays, at least 30 frames. The timing options change
  that as for other annotations: `lead=20` shows it 20 frames before the line, while Frame
  Checker's boxes are already up.
- **Watching the other values:** with `experiment_durations.csv` beside the strat too (Frame
  Checker 0.5.0 writes it with the export), each of Frame Checker's boxes can be clicked while
  watching. Hovering one shows which frame of the window it is ("frame 2 of 2"); clicking it plays
  the frame on screen again as that trial played it, with the other ranges kept where that worked.
  The values playing are filled in. Its lines must be the strat's `# range:` and `# until:` lines,
  with the same trials as `experiment.csv`; otherwise it's a mistake.

## Checking your strat

- **Play it from Studio.** Annotations draw while any TAS plays, not just from the journal; the
  journal's **Show Annotations** option turns them off.
- **Mistakes** (a wrong number, an unknown kind, an `until=` with nothing to stop at) show in a
  Studio popup and in the game while the strat plays, each with its file and line. They're also
  written to `log.txt` when the journal reads the file. The line with the mistake is skipped; the
  rest of the strat still plays.
- **The playback bar:** while a strat plays from the journal, a bar along the bottom gives play and
  pause, a frame either way, slower speeds (1/2, 1/4, 1/8), Restart, Stop, and a track to click or
  drag along. Its keys start as copies of your game keys (Confirm, the menu directions, Journal,
  Cancel) and can be rebound in the journal's key config. Seeking needs a strat without `Read`,
  `Repeat` or `Play`. For a strat with `Speed` or `Pause` lines, an "Auto timing" box at the bottom
  left shows whether they're playing; click it to have them again from where playback is.
- **Play From Here:** its key (a copy of SpeedrunTool's Save State key at first, held together
  like it) saves a SpeedrunTool state on the frame on screen, in your current slot, and gives you
  control there. The game waits until you press something. Your load-state key brings you back to
  that frame.
- **Watch it as players will:** **Strat Journal** on the main menu, or the quick menu in a level
  (press **N** by default; it can be rebound in the mod's options, and several keys or buttons
  bound to it are a combo, held together). A `console load` plays on
  CelesteTAS's debug save, so your own saves aren't touched. From the main menu, playback waits on
  the level's first frame until the game has caught up with the load, so it doesn't play unseen.

## Building the mod

- Build (copies the DLL into `bin/`): `dotnet build Source/StratJournal.csproj -c Release`
- Tests: `dotnet test Tests/Tests.csproj`

The mod itself doesn't take contributions. Strats are welcome in the
[strats repository](https://github.com/WonderGinger/StratJournal-Strats).
