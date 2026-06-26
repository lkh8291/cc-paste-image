# ccimg.exe — Windows tray app

Two ways to get a clipboard screenshot to Claude Code on a remote machine:

- **Serve over SSH (recommended, no paste):** a tiny loopback HTTP server hands the live
  clipboard PNG to an SSH reverse tunnel (`-R 8765:127.0.0.1:8765`); `/paste-image` fetches
  it. No base64 ever appears in the transcript.
- **Paste fallback:** it re-publishes the clipboard with a `CCIMG:v1:<base64>` text payload
  you paste into Claude Code — while keeping the image pasteable into PPT/Word/Paint.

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

- Double-click → it sits in the system tray, watches the clipboard, and (by default) serves
  the clipboard on `127.0.0.1:8765` for the SSH tunnel.
- **Left-click** the tray icon: toggle watching (colour = on, grey = paused).
- **Double-click**: encode the clipboard image now (paste fallback).
- **Right-click**: menu — watch toggle · encode now · **Serve clipboard for SSH** ·
  **Copy remote setup** · **Copy curl test command** · **Regenerate token** ·
  *Start at login* · exit.
- `ccimg.exe --once`: one-shot encode then exit — handy to bind to a hotkey.

### Serve over SSH (no paste)

The server binds **loopback only** (`127.0.0.1` + `::1`). Reach it from the remote with a
reverse tunnel — `-R 8765:127.0.0.1:8765`, or the `~/.ssh/config` block from **Copy remote
setup** (multi-hop uses `ProxyJump`). A random `X-CC-Token` (stored in
`HKCU\Software\ccimg`) is required; export it as `CC_CLIP_TOKEN` on the remote. Never expose
the port off loopback or via SSH `GatewayPorts`. Full setup: see the
[top-level README](../README.md#the-no-paste-tunnel).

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
