# ccimg.exe — Windows tray app

Encodes clipboard screenshots into a `CCIMG:v1:<base64>` payload for pasting into Claude
Code on a remote machine, while keeping the image pasteable into PPT/Word/Paint.

## Get it (no build)

- PowerShell one-liner:
  ```powershell
  irm https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/windows/install.ps1 | iex
  ```
- Or download `ccimg.exe` from the
  [latest release](https://github.com/lkh8291/cc-paste-image/releases/latest) and run it.

It's a single portable file — built by CI with the in-box .NET Framework, no runtime to
install. First launch may trigger SmartScreen (unsigned): **More info → Run anyway**.

## Use

- Double-click → it sits in the system tray and watches the clipboard.
- **Left-click** the tray icon: toggle watching (colour = on, grey = paused).
- **Double-click**: encode the clipboard image now.
- **Right-click**: menu (watch toggle · encode now · *Start at login* · exit).
- `ccimg.exe --once`: one-shot encode then exit — handy to bind to a hotkey.

## Build from source (optional)

You only need this to hack on it; releases are prebuilt.

1. Keep `ccimg.cs`, `build.bat`, `ccimg.ico` and `ccimg-off.ico` together.
2. Double-click **`build.bat`** (uses `C:\Windows\Microsoft.NET\...\csc.exe`, preinstalled
   on Windows 10/11). It produces `ccimg.exe` next to it.

## Files

| File | Role |
|------|------|
| `ccimg.cs` | tray watcher source (C#, .NET Framework / WinForms) |
| `ccimg.ico` / `ccimg-off.ico` | watching / paused icons (embedded) |
| `build.bat` | local build via the in-box compiler |
| `install.ps1` | download + run the prebuilt release |

## How it pastes correctly everywhere

It re-publishes the clipboard via the Win32 API, registering formats in priority order:
`CF_DIB` (image) → `PNG` → `CF_UNICODETEXT` (the base64). Image formats come first, so
picture-aware apps (PowerPoint) take the image while terminals take the base64 text.
