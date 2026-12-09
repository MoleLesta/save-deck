# SaveDeck

Save profiles, isolated backups and instant switching for Windows runner setups.

## Download

[Latest release](releases/latest/download/SaveDeck.exe) — double-click to run.
Windows 10/11 (64-bit); nothing else to install. If SmartScreen warns, choose
**More info → Run anyway**.

First run finds your runner folder automatically. If it doesn't, Browse to the
folder with the runner executable.

## What it does

- Separate profiles, instant switching
- Clean imports and duplicates
- Automatic backups outside the runner (`Documents\SaveDeck Save Backups`), restorable anytime.
  Each profile keeps one rolling snapshot that is updated in place with every backup — no
  pile-up of old snapshots using space locally or in the cloud
- Launch options: display mode, console preset, frame generation, FPS cap/counter, map mouse
- Optional runner update checks (SHA-256 verified, rollback on failure)

## Cloud backup (optional)

In **Save backups**, press **Sign in to Google**. It connects to the
Google Drive desktop folder automatically once Drive is signed in there
(the button opens Google's download/sign-in page if needed and connects
by itself when Drive appears). **Upload backups** sends existing ones.
Backups that exist only in Drive are listed too — **Restore** offers **Local**
or **Cloud**; choosing Cloud downloads it first, then restores it. Drive holds
the same single rolling snapshot per profile, updated in place (plus one safety
copy taken before a restore).
**Delete backup** removes the local and cloud copies (a typed passcode is
required); selecting a profile row deletes all of its backups everywhere.

## External drive backup (optional)

In **Save backups**, the external-drive row detects a plugged-in USB/external
drive with enough free space and offers to create a `SaveDeck Backups` folder
there. Local backups then sync to that folder automatically whenever the drive
is connected — a second copy in case the PC's drive fails. If the Documents
copy is ever lost, copy the external `SaveDeck Backups` folder back.

## Safety

- Close the game before switching, deleting or restoring.
- Two profile names resolving to the same folder are flagged **Shared**; switching
  to or restoring into them is refused while they share one folder.
- Don't delete `Documents\SaveDeck Save Backups` — it's your backup copy if a
  runner folder is removed.

## Build & test

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test-ui.ps1
```

MIT license — see `LICENSE`.
