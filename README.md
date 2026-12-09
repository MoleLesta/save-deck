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
- Automatic backups outside the runner (`Documents\SaveDeck Save Backups`), restorable anytime
- Launch options: display mode, console preset, frame generation, FPS cap/counter, map mouse
- Optional runner update checks (SHA-256 verified, rollback on failure)

## Cloud backup (optional)

In **Save backups**, press **Sign in to Google**. With the Google Drive
desktop app installed it connects to that folder automatically and copies
sync through it; otherwise it opens a browser sign-in using an OAuth client
ID/secret from Google Cloud Console (Drive API enabled). **Upload backups**
sends existing ones.

## Safety

- Close the game before switching, deleting or restoring.
- Two profile names resolving to the same folder are flagged **Shared** and refused
  until made private.
- Don't delete `Documents\SaveDeck Save Backups` — it's your backup copy if a
  runner folder is removed.

## Build & test

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test-ui.ps1
```

MIT license — see `LICENSE`.
