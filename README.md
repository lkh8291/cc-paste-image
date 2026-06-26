<div align="center">

<img src="assets/icon.png" width="120" alt="cc-paste-image"/>

# cc-paste-image

**Paste clipboard screenshots into Claude Code running on a remote / headless machine.**

</div>

Claude Code in a terminal (SSH, multi-hop SSH, a VM, or WSL) can't accept a pasted
screenshot — the image lives in your **local** clipboard, while Claude Code runs on the
**remote** box. `cc-paste-image` bridges that gap: it ships the image across the terminal
as base64 **text**, decodes it back into a PNG on the remote, and Claude reads that file.

```
[ Windows clipboard image ]
      │  ccimg.exe  (system-tray watcher: encodes the screenshot to a CCIMG payload)
      ▼
[ paste into Claude Code, press Enter ]      ← plain text, survives any SSH chain / WSL
      │  cc-paste-hook.py  (UserPromptSubmit hook: decodes → saves PNG, blocks the prompt)
      ▼
[ /tmp/cc-clip/img-*.png  on the Claude Code machine ]
      │  next message → the hook points Claude at the file
      ▼
[ Claude reads the image (~1.5k image tokens, not the giant base64) ]
```

The base64 is **never sent to the model** — the hook blocks it and Claude reads only the
small saved file. On **WSL** you don't even paste: `/paste-image` grabs the Windows
clipboard directly.

---

## Install

You install **two halves**: the hook on the machine where Claude Code runs, and (for
SSH/VM setups) the tiny tray app on Windows.

### 1. Claude Code machine (remote / WSL)

```sh
curl -fsSL https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/install.sh | sh
```

This installs the `UserPromptSubmit` hook, the `ccgrab` helper and the `/paste-image`
skill, and registers the hook in `~/.claude/settings.json` (idempotent, backed up).
Requires `python3`. **Restart Claude Code** afterwards.

### 2. Windows (only for SSH / VM setups — not needed for WSL)

Run in PowerShell — downloads the prebuilt `ccimg.exe` from Releases and launches it:

```powershell
irm https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/windows/install.ps1 | iex
```

Or grab `ccimg.exe` straight from the [latest release](https://github.com/lkh8291/cc-paste-image/releases/latest)
and double-click it. It's a single portable file (no install, no .NET SDK needed).

> First launch may show a SmartScreen warning (the exe is unsigned):
> **More info → Run anyway**. Right-click the tray icon → **Start at login** to keep it.

---

## Quick start

### WSL (Windows → WSL)  — simplest, zero paste

1. Take a screenshot (`Win`+`Shift`+`S`).
2. In Claude Code: **`/paste-image`** → it grabs the Windows clipboard directly and reads it.

### SSH / VM (Windows → ssh → … → remote)

1. `ccimg.exe` is running in the tray (colour icon = watching).
2. Take a screenshot (`Win`+`Shift`+`S`) — the tray app auto-encodes it. It stays a real
   image too, so you can still paste it into PPT/Word/Paint.
3. **Paste into Claude Code → Enter.** The hook decodes & saves it; you'll see `📎 Saved …`.
4. **Type your question** → Claude reads the image and answers.

Multiple screenshots accumulate and are all read on your next message.

---

## Tray app (`ccimg.exe`)

| Action | Result |
|--------|--------|
| **Left-click** | toggle watching on/off — icon turns **grey** (paused ⏸) / **colour** (watching) |
| **Double-click** | encode the current clipboard image now |
| **Right-click** | menu: watch toggle · encode now · *Start at login* · exit |
| `ccimg.exe --once` | one-shot encode then exit (bind to a hotkey) |

Because the clipboard holds the image **and** the base64 text at once (image format
registered first), pasting into **PPT/Word/Paint** gives the picture, while pasting into a
**terminal** gives the base64.

---

## Notes & limits

- **Tokens:** the hook blocks the base64 so it never reaches the model; Claude reads only
  the saved PNG (~1.5k image tokens). Letting a 100 KB base64 through as text would cost
  ~45k tokens — 20–40× more — so blocking is intentional.
- **The base64 is visible in the transcript** after you press Enter. That's Claude Code
  displaying your submitted prompt; a hook can't hide it. It costs no model tokens, though.
  To avoid it entirely, use WSL + `/paste-image` (no base64 at all).
- `$CC_CLIP_DIR` (default `/tmp/cc-clip`) controls where images are saved.

---

## Build from source (optional)

CI already publishes `ccimg.exe`, but you can build locally on Windows (uses the in-box
.NET Framework compiler — no SDK):

```bat
cd windows
build.bat
```

See [`windows/README.md`](windows/README.md) for details.

---

## Uninstall

- Remove the `UserPromptSubmit` entry from `~/.claude/settings.json`.
- `rm ~/.claude/hooks/cc-paste-hook.py ~/.local/bin/ccgrab`
- `rm -r ~/.claude/skills/paste-image`
- Windows: quit the tray app and delete `ccimg.exe`.

## License

[MIT](LICENSE)
