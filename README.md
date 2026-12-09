# SaveDeck

A small Windows GUI for the runner setup. It manages
**save profiles**, imports save folders, and starts the game in the display mode you pick.

It is a replacement for older profile tools: same idea, but self-contained, with clear import
rules and an explicit fullscreen setting.

> Unofficial community tool, not affiliated with the runner authors or any game publisher.
> Original code only: it includes no game or runner files or assets and extracts none — it only
> organizes profile folders that already exist on your own disk from your own installation.
> You must own the game.

---

## Download

**Easiest way:** download the ready-to-run exe from the
[latest release](releases/latest/download/SaveDeck.exe) and double-click it. No installer,
no .NET SDK, no setup wizard.

- **Requirements:** Windows 10 or 11 (64-bit). The exe only uses .NET Framework 4.8, which ships
  with Windows — nothing else to install.
- **First run:** the app automatically finds your runner install folder under
  `%LOCALAPPDATA%`, detects the game title folder, and starts with
  automatic isolated backups turned on. If it cannot find a runner, it says so and asks you to
  Browse to the folder containing `the runner executable` — your settings are not saved until a valid
  runner is chosen.
- **Unsigned exe note:** because the release exe is not code-signed, Windows SmartScreen may show
  a one-time “Windows protected your PC” prompt on first launch. Choose **More info → Run anyway**
  if you downloaded it from the releases page. (Prefer to verify first? Build it yourself from
  source with `build.ps1` — see [Build and test](#build-and-test).)

---

## Run it

After downloading the release exe, just double-click it. If you cloned the source instead, build
once (see [Build and test](#build-and-test)), then double-click:

```
Launch SaveDeck.cmd
```

or run `bin\SaveDeck.exe` directly.

No installer, no .NET SDK and no extra runtime are needed. The app is built with the C# 5
compiler and .NET Framework 4.8 that ship with Windows 10/11.

---

## What it does

### Save profiles

A profile is one person's save. Each profile lives here:

```
%LOCALAPPDATA%\<runner folder>\profiles\<Profile name>\<titleId>\
    saves\
    storage\
```

`<runner>\data` is a **directory junction** that points at the active profile:

```
<runner>\data  ->  <runner>\profiles\<Active profile>
```

Switching profiles rewrites that junction. That is the same mechanism other profile
tools use, and it means switching is instant and does not copy gigabytes around. The game
always looks in `<runner>\data`, so it sees the selected person's save.

**Close the game before switching.** The app refuses to switch while the runner executable or
`the game executable` is running.

Only one profile is active at a time. The list marks it with `Active = Yes` and sorts it first.

The list and the active-profile card report what is **actually inside** each profile, not just
which folders exist:

| State | Meaning |
|---|---|
| `Ready` | The folder exists and contains at least one file, and is a private folder |
| `Empty` | The folder exists but has **no files**, so the game would start a new save |
| `Missing` | The folder does not exist |
| `Broken link` | The folder is a junction whose target has been deleted/moved |
| `Linked` | The profile is (or contains) a junction into another folder: it shares files with another profile or with the other profile tool |

Size is the real byte count of `saves` + `storage`, following junctions. An empty folder shows
`0 B` and an amber `Empty`, never `Ready`. A linked profile shows violet `Linked` instead of
`Ready`, because writes go into the shared target.

Some profiles created by the other profile tool are **not private copies**: their title
folder, `saves` or `storage` is a junction into `the legacy profile store`. They load correctly,
but playing or editing them changes the linked store (and every profile that points at it).
The app now detects this, warns before switching/launching, and offers **Make private** to copy
the real files into the profile and replace the junction, leaving the original store untouched.

A profile copied by hand can also end up nested (`Name\Name\<titleId>`, `Name\data\<titleId>`,
or `saves`/`storage` copied straight into `Name`). The app finds and promotes an unambiguous
nested layout to `Name\<titleId>` when you activate it. Existing direct folders are never
overwritten or merged.

Graphics/controls settings are **shared, not switched**: when you activate a profile, the current
`settings.ini` is carried into that profile's `<titleId>` folder. Profiles therefore differ by
saves, not by graphics settings.

### Import a save folder

Press **Import folder...** to open the built-in folder picker. It has quick-access shortcuts,
a folder list, and an editable path bar: you can **type or paste a path** (quotes and
`%LOCALAPPDATA%` are accepted) and press Enter. As you browse, the picker shows whether it found
a save (`saves` + `storage`) and how large it is, before you copy anything.

Pick either:

- the title folder itself, e.g. `...\<runner>\data\<titleId>`, or
- its parent folder, e.g. `...\victory` or `...\victory\data`.

The app finds the `<titleId>` folder for you, then copies **only**:

```
saves\
storage\
```

into a new profile, directly under `profiles\<Name>\<titleId>\`. There is no extra nested
`<titleId>` folder.

It deliberately does **not** copy:

- `settings.ini` (that is the other install's graphics/settings file, not a save)
- `temp\`
- `crashes.log`

Junctioned `saves`/`storage` folders are followed, so this works with layouts used by
other runner/profile tools. A self-referencing junction cannot loop.

If the source `saves`/`storage` (or the whole title folder) is a junction, the import explains
where it really points and asks before copying. The copy is made from the real files behind the
link, and the import verifies the destination contains **zero** junctions, so the new profile is
private.

**A folder that is only an alias of a profile you already have is refused.** A legacy alias
profile can look like a full-size profile, but its `saves` and `storage` are junctions to
another player's folders — importing it would just duplicate that other profile under a new
name, which is exactly what must not happen. The import says so and stops; use **Duplicate** for
an intentional copy, or import the folder that holds the profile's original save. Disposable
files such as `temp\*.dmp` crash dumps are deliberately skipped either way.

If the picked source has an **empty** `saves` folder (0 files) or a broken junction, the picker
says so and the import asks for confirmation, because that would create a profile that starts a
new game. This is the usual result of copying a junctioned profile with Explorer: Windows copies
the folder shell but not the files behind the junction. Pick the original store instead.

Launching a profile whose `saves` folder is empty, missing, or a broken link now stops with a
default-**No** warning that the game will start a brand-new save. It no longer silently starts a
new game.

The profile table's **Newest story save** column shows the newest `SARC*` story/progression save
(container and version, for example `SARC0015 v1961  12-06 22:35`), separately from small
`Player` metadata writes. A brief launch can update `Player`/settings without writing any new
story progress; the column, the active-profile card, the status line and the backup browser
subtitle make that distinction visible at a glance. Hovering a profile row shows both values.

### New / Duplicate / Rename / Make private / Delete

- **New** creates an empty profile (the game will start a fresh save in it).
- **Duplicate** copies `saves` + `storage` into a new profile.
- **Rename** renames the profile and updates the junction if it was active.
- **Make private** copies the real files behind a profile's junction(s) into the profile and
  replaces the link. Use it when a profile was created by the other profile tool and shows `Linked`.
  The linked original is only read, never changed. It refuses while the game is running.
- **Delete** permanently removes the profile folder after a confirmation (default is **No**).
  The active profile cannot be deleted; switch first. Deleting never follows junctions: a
  junctioned save folder is unlinked, not erased.
- **Clean deleted** appears only when legacy `_deleted_...` folders from older versions exist;
  it permanently removes those hidden leftovers.

Existing `_backup_...` folders are listed in grey. They can still be activated if you need them,
and Delete removes them permanently too.

### Save backups (isolated)

The **Backups** button at the top-right of the active-profile card opens the backup browser. It
can back up now, restore or delete a snapshot, change the retention count, and open the folder.

The profiles the app manages are the same folders the runner uses:
`%LOCALAPPDATA%\<runner folder>\profiles\<Profile>\<titleId>`. There is no separate profile copy
inside the app, so importing/restoring into a profile does not move or duplicate the runner's
`data` junction.

Snapshots are written **outside** the runner folder. The default location is:

```
Documents\SaveDeck Save Backups\snapshots\<Profile>\<timestamp>\
    backup.ini
    saves\
    storage\
    settings.ini      (preserved profile copy, when the profile has one)
```

Each snapshot is a private, **whole-profile** copy: the real `saves` + `storage` files plus a
preserved copy of the profile's `settings.ini`. Junctioned profiles are followed and copied as
real files, so a backup never contains a link back into another store. Disposable profile files
(`temp\`, `crashes.log`) and runner files (`options.ini`, `cache`, `mods`) are not copied. If the
configured folder is inside the runner folder (or the old `the legacy profile store` store), the app refuses it
and falls back to `%LOCALAPPDATA%\<app settings folder>\save-backups`.

Automatic snapshots run when the app starts, when the game closes, while the app is idle with
the game closed (about every 30 seconds), before switching to another profile, before deleting a
profile, before closing the app, and before a restore replaces the current save. This catches
saves changed outside the app as well as saves written during a session. An unchanged save is
not copied twice. The number of snapshots kept per profile defaults to 10 (5-30 in the dialog).

Restore is refused while the game is running and for a linked or shared profile (use
**Make private** first). The current saves are always copied to a new **Before restore** snapshot
before anything is replaced. New folders are built beside the old ones and swapped in, with
rollback on failure. The preserved `settings.ini` is applied only when the target profile has
none of its own (for example a recreated deleted profile); an existing profile's shared settings
are never overwritten by a restore. **Delete backup** permanently removes only a snapshot that
the app itself manages.

Snapshots are independent of the profile folders. Deleting a profile never deletes its backups:
the **Profile** selector in the backup browser also lists profiles that now exist only as
snapshots. Restoring one of those recreates the whole profile folder (its `saves`, `storage` and
preserved `settings.ini`) from the snapshot. A backup can only be restored into the profile name it
was taken from.

If the whole runner folder is deleted, the snapshots still exist. Reinstall the runner to the
same path (or set the **runner folder** back to it) before restoring, so the recreated profiles land
where the runner expects them. The app keeps an explicitly configured runner path even when that
folder is missing instead of silently switching to another install such as
`%LOCALAPPDATA%\<runner folder>-Community`.

### Start display mode

The **Start display mode** control sets:

| Choice | Effect |
|---|---|
| Windowed | Normal resizable window |
| Fullscreen | The game's borderless fullscreen, applied at startup |

The mode is stored in the app settings and applied on every launch. Older settings that still
say `borderless` are loaded as **Fullscreen**, so nothing is lost when upgrading.

Why it is done this way: the runner accepts `windowed`, `borderless`, and `fullscreen`
display modes, but every non-windowed value produces the same borderless result. Showing only
Windowed and Fullscreen avoids a choice that changes nothing. The runner's launch script
**clears inherited launch variables** before starting the game, so simply setting an option
before running its launch script does not work.

This app therefore starts the runner executable itself with exactly the environment and arguments
the launch script uses, plus the chosen display mode. **No runner files are modified.** In-game,
`Alt+Enter` still toggles borderless fullscreen as usual.

### FPS cap

The **FPS cap** selector in the launch card sets the frame-rate target the runner asks the title for:

| Choice | Effect |
|---|---|
| Default | Use the runner's `options.ini` `frame_rate` (falling back to 60) |
| 30, 40, 60, 72, 90, 120, 144, 165, 240 | Set the frame-rate value at launch |

The cap wins over `options.ini` (the launch option has priority). Default leaves the runner
file untouched. 60 is the safest value on this runner; higher caps need more CPU/GPU and
may not be sustained. The value is stored in the app settings and applied on every launch.

### DLSS Frame Generation (NVIDIA)

The **DLSS Frame Generation** control sets the multiplier The runner asks for at launch:

| Choice | Env / meaning |
|---|---|
| Off | No frame generation forced by the app |
| x2 | `frame generation x2` |
| x3 | `frame generation x3` |
| x4 | `frame generation x4` |

When a multiplier is selected, the app also enables the DLSS upscaler/generator and Reflex
options, because DLSS-G needs DLSS upscaling and Reflex is the recommended companion.
These are launch-time env vars only; `options.ini` is not changed.

**Status line:** the app checks the local runner for `bin\dlss\nvngx_dlss.dll` and
`bin\dlss\nvngx_dlssg.dll`, then reads the tail of `logs\play.log` / `play.log.err` after a run.
It reports whether DLSS-G is present, available, made active ("feature made" / "on"), or gave up.
This is a real log-backed check, not a guess from the toggle position.

**Notes (runner notes):** DLSS-G is the NVIDIA path. x2 is the safest default. x3/x4 are DLSS
multi-frame generation modes and may need the MFG unlocker/runtime on RTX 40; on unsupported setups
The runner will log "given up for the rest of the run" and the status line will turn red. If FG gives up,
The runner continues presenting normal frames.

### FPS counter and map mouse

Two launch switches in the same card control The runner's own overlays:

| Switch | Default | Effect |
|---|---|---|
| FPS counter | Off | One line in the upper-left corner: frame rate, frame time and 1% low. `F9` cycles small / medium / off in game |
| Map mouse | Off | The world-map cursor follows the mouse and map click / drag / zoom work. Off hides the map cursor and disables those controls |

Both are stored in the app settings and applied on every launch the one-line overlay option and
the map-mouse-off option). `mini` selects The runner's one-line counter; pressing `F9` can still switch to the
large performance panel while in game. The runner has no option to hide only the map cursor: the cursor
and map mouse are the same feature, so turning the switch off disables map mouse control as well.
Set a destination with a controller while it is off. Runner `options.ini` is not changed.

### Runner version and update check

The launch button always starts the `the runner executable` inside the **runner folder** selected in
the app, so the runner version is whatever that folder contains. There is no separate copy of the
runner.

The header shows a **Runner vX.Y.Z** pill for the selected folder, and the line under **the runner
folder** repeats the version together with the update state. The version, channel and GitHub
repository are read from `BUILD.txt` (falling back to `README.txt`). **Click** the pill to open the
runner's release page; **right-click** it to check GitHub again.

On startup the app asks GitHub for the latest release and changes the pill to:

| Pill | Meaning |
|---|---|
| `Runner v1.2.2 - Stable` | Version known; GitHub check is still running or had no answer |
| `Runner v1.2.2 available` | A newer release exists (amber); clicking opens that release |
| `Runner v1.2.2 - up to date` | The installed version is the latest release |
| `Runner version unknown` | No version was found in `BUILD.txt` or `README.txt` |

The label under the folder box shows the same thing in words, e.g. `Runner v1.2.2 - latest (v1.2.2)`,
`Runner v1.2.2 - v1.2.3 ready`, or `Runner v1.2.2 - check failed`.

The check only reads the public GitHub release API; it does not download or install anything.
Selecting a different runner folder re-reads its version and checks again.

### Updating the runner from the app

When a newer release exists, the header shows **Check update** and **Install vX.Y.Z** buttons
next to the version pill. **Install** downloads the matching Windows release and updates the
selected runner folder in place, so you no longer need another launcher for runner updates.

The app picks the package from the runner's own `BUILD.txt`:

| Installed runner | Package used |
|---|---|
| Windows NVIDIA, older than the UPDATE base | `runner-vX-windows-FULL.zip` |
| Windows NVIDIA, exactly on the UPDATE base (v1.1.12 for v1.2.0) | `runner-vX-windows-UPDATE.zip` |
| Windows AMD | `runner-vX-windows-amd-FULL.zip` / `-UPDATE.zip` |

Before installing it verifies the release ZIP's SHA-256 (from the release notes), the version in
the package's `BUILD.txt`, and the the runner executable SHA-256 from that `BUILD.txt`. If anything is wrong,
the previous runner files are restored automatically.

Only the runner's **program files** are replaced:

| Replaced | Kept untouched |
|---|---|
| `bin\` (including shaders, DLSS/FSR/D3D12 files) | `profiles\` (all saves) |
| `BUILD.txt`, `README.txt`, launcher scripts | `data` junction (active profile) |
| `controls.example.ini`, optional .bat | `cache\`, `mods\`, `logs\` |
| | `options.ini`, `game-dir.txt`, `controls.ini` |

A copy of the previous runner is kept in
`%LOCALAPPDATA%\<app settings folder>\runner-backups\v<old version>-<timestamp>` (or inside the runner
folder if the backup drive differs). The first launch after a shader-heavy update can take several
minutes while the shader cache rebuilds.

Updating is always manual and only runs after the confirmation dialog. The startup check never
downloads or changes anything.

---

## First run

1. Close the other profile tools (`older profile tool`, `older profile tool`) so they do not
   move the `data` junction at the same time. The app warns if it sees one running while you
   switch profiles.
2. Start the app. It auto-detects `%LOCALAPPDATA%\<runner folder>`.
   If your runner is elsewhere, use **Browse...** and pick the folder that contains
   the runner executable and its launch script.
3. The current active profile (currently `Player 1`) is read from the `data` junction.
4. Import a save or create a profile, press **Use selected profile**, then **Launch game**.

The runner must already be configured once (`configure.cmd` writes `game-dir.txt`).

---

## Files the app touches

| Path | Purpose |
|---|---|
| `%LOCALAPPDATA%\<runner folder>\profiles\` | Profiles (saves + storage) |
| `%LOCALAPPDATA%\<runner folder>\data` | Junction to the active profile |
| `%LOCALAPPDATA%\<app settings folder>\settings.ini` | App settings (runner, display mode, console, FPS cap, FPS counter, map mouse, DLSS FG, backup retention) |
| `Documents\SaveDeck Save Backups\snapshots\` | Isolated automatic/manual save snapshots |
| `%LOCALAPPDATA%\<runner folder>\logs\play.log` | Game console output from the last launch |

It does **not** rewrite the contents of the game's `settings.ini`; when you switch profiles, the
current settings file is carried into the new profile so graphics/controls stay the same. It never
copies the other install's `settings.ini` on import, and it does not touch `options.ini` or any
runner script.

---

## Safety notes

- The app never copies the other install's `settings.ini` or `temp` when importing.
- Importing writes into a brand-new profile first. If the copy fails, that half-created profile
  is removed again. Linked sources are expanded into real files, and the import checks that the
  destination has no junctions left.
- Deleting a profile is permanent after the confirmation. A junctioned `saves`/`storage`
  folder is unlinked, never followed, so another tool's store is not erased.
- **Make private** only reads the link target. It builds the private copy next to the link first,
  then replaces the link, so a failed copy leaves the original link intact.
- Two profile names must never resolve to the same `saves`/`storage` folder: they would be
  aliases of one progression, and playing either would overwrite the other. The app flags such
  pairs **Shared** (red) and refuses to activate or restore into a shared alias until it is made
  private. Identical content in *separate* folders is fine — those are independent copies whose
  future writes diverge. (This is exactly the legacy `the legacy profile store` layout, where
  `Mhmd\saves`/`storage` were junctions into `Moth`'s folders.)
- Junction operations use `mklink /J` and `Directory.Delete(link, false)`, which remove only the
  junction link, never the folder behind it. The self-test checks both switching and deletion.
- Save backups are written outside the runner and use the same junction-safe copy. Restore builds
  the new folders beside the old ones and rolls back on failure. Only folders carrying the app's
  `backup.ini` are ever deleted by the backup browser.
- Do not move or delete files inside a save folder while the game is running.

If you want to stop using the app, just stop using it: the current `data` junction keeps working.
Your profiles remain in `<runner>\profiles`.

---

## Build and test

Build:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Run the logic self-test (sandbox only, 188 checks):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
```

Run the import UI smoke test (sandbox, exercises the progress dialog and a real copy):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\test-ui.ps1
```

Optionally point it at a real save folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\test-ui.ps1 "$env:LOCALAPPDATA\<runner>\data\<titleId>"
```

Project layout:

```
SaveDeck\
  src\Core.cs                  config, runner detection, junction, safe copy, process checks
  src\Manager.cs               profiles, import, launch arguments/environment
  src\Backups.cs               isolated save snapshots, retention and restore
  src\BackupsDialog.cs         backup browser dialog and snapshot table
  src\RunnerUpdates.cs         runner version parsing and GitHub release check
  src\RunnerInstaller.cs       download, verify, swap and roll back runner files
  src\Theme.cs                 palette, fonts, custom painting, dark title bar
  src\ModernControls.cs        buttons, cards, pills, avatars
  src\ModernInput.cs           segmented control, text box
  src\StatusBar.cs             live status bar, marquee, status glyphs
  src\ProfileList.cs           owner-drawn profile table
  src\FolderListView.cs        folder list control
  src\FolderScan.cs            fast save-folder preview scan
  src\FolderPickerDialog.cs    picker UI
  src\FolderPickerDialog.Logic.cs  picker navigation and preview logic
  src\Dialogs.cs               themed name prompt + progress dialog
  src\MainForm.cs              main window shell and layout
  src\MainForm.Logic.cs        config sync, profile refresh, live status
  src\Actions.cs               button actions
  src\Program.cs               entry point
  tests\SelfTest.cs            sandbox self-test
  tests\UiSmoke.cs             import/progress-dialog UI smoke test
  assets\app.ico
  build.ps1
  test.ps1
  test-ui.ps1
```

---

## Notes / limits

- The launcher mirrors the runner launch script's environment and arguments (frame rate,
  stream budget, cache/data locations, DLSS/FSR paths, trainer/prompts, `-skipToIIS`).
  If a future runner version adds new launch variables, add them in
  `Manager.BuildStartInfo`.
- The app is per-user. Profiles and settings live under `%LOCALAPPDATA%`.
- The title ID is auto-detected from the runner folder. It is stored in the app settings.
