<div align="center">

<img src="assets/icon.png" width="120" alt="cc-paste-image"/>

# cc-paste-image

**Paste clipboard screenshots into Claude Code running on a remote / headless machine.**

**English** · [한국어](README.md)

</div>

Claude Code in a terminal (SSH, multi-hop SSH, a VM, or WSL) can't accept a pasted
screenshot — the image lives in your **local** Windows clipboard, while Claude Code runs on
the **remote** box. `cc-paste-image` bridges that gap by shipping the image across the
terminal as base64 **text**, decoding it back into a PNG on the remote so Claude can read it.

```
[ Windows clipboard image ]
      │  ccimg.exe  (tray watcher: encodes the screenshot to a CCIMG:v1:<base64> text payload)
      ▼
[ paste into Claude Code, press Enter ]   ← plain text; survives ANY SSH chain / VM / WSL
      │  cc-paste-hook.py  (UserPromptSubmit hook: decodes → saves a PNG, blocks it from the model)
      ▼
[ /tmp/cc-clip/img-*.png  on the Claude Code machine ]
      │  next message → the hook points Claude at the file
      ▼
[ Claude reads the image (~1.5k image tokens, not the giant base64) ]
```

**This paste flow is the default: nothing to set up, works over any connection — including
multi-hop SSH.** The base64 is blocked from the model (so it costs no tokens), though it does
stay **visible in your transcript** after you press Enter — a cosmetic Claude Code quirk a
hook can't hide.

If that base64 line bothers you, there are two **optional** no-paste paths that avoid it:

- **WSL — zero setup.** `/paste-image` reads the Windows clipboard directly; no paste at all.
- **Tunnel — for a direct VM.** `ccimg.exe` can serve the clipboard over an SSH reverse
  tunnel so `/paste-image` fetches it with no paste. Cheap on a single-hop VM (one config
  line); **not worth it on multi-hop** (it needs SSH config on every hop) — just paste there.

See **[Optional: the no-paste paths](#optional-the-no-paste-paths)**.

---

## Install

You install **two halves**: the hook + helper on the machine where Claude Code runs, and
(for SSH/VM setups) the tiny tray app on Windows.

### 1. Claude Code machine (remote / VM / WSL)

```sh
curl -fsSL https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/install.sh | sh
```

This installs the `UserPromptSubmit` hook, the `ccgrab` helper and the `/paste-image` skill,
and registers the hook in `~/.claude/settings.json` (idempotent, backed up). Requires
`python3`. **Restart Claude Code** afterwards.

### 2. Windows (only for SSH / VM setups — not needed for WSL)

Run in PowerShell — downloads the prebuilt `ccimg.exe` from Releases and launches it:

```powershell
irm https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/windows/install.ps1 | iex
```

Or grab `ccimg.exe` straight from the [latest release](https://github.com/lkh8291/cc-paste-image/releases/latest)
and double-click it. It's a single portable file (no install, no .NET SDK needed).

> First launch may show a SmartScreen warning (the exe is unsigned):
> **More info → Run anyway**. Right-click the tray icon → **Start at login** to keep it
> always running, so you never have to think about it again.

---

## Quick start

### The default: paste (works everywhere, nothing to remember)

1. `ccimg.exe` is running in the tray (colour icon = watching). With *Start at login* on,
   it's always there — there's nothing to set up per connection.
2. Take a screenshot (`Win`+`Shift`+`S`) — the tray app auto-encodes it. It stays a real
   image too, so you can still paste it into PPT/Word/Paint.
3. **Paste into Claude Code → Enter.** The hook decodes & saves it; you'll see `📎 Saved …`.
4. **Type your question** → Claude reads the image and answers.

Multiple screenshots accumulate and are all read on your next message. This is the path to
use on **multi-hop SSH** (Windows → mac → linux) — copy, paste, Enter, done.

### WSL (Windows → WSL) — zero paste, zero setup

1. Take a screenshot (`Win`+`Shift`+`S`). *(No `ccimg.exe` needed.)*
2. In Claude Code: **`/paste-image`** → it grabs the Windows clipboard directly and reads it.

---

## Optional: the no-paste paths

These avoid the base64 line in the transcript. Use them only where they're cheap — otherwise
the paste flow above is simpler.

### WSL

Already covered above: `/paste-image` reads the clipboard directly. Nothing to configure.

### Direct VM (Windows → ssh → VM, single hop)

`ccimg.exe` serves the clipboard on a **loopback-only** HTTP port (`127.0.0.1` + `::1`); an
SSH reverse tunnel carries it to the VM, where `/paste-image` fetches it. One persistent line
in `~/.ssh/config` (so you never re-type it):

```sshconfig
Host vm
    HostName 10.0.0.5
    RemoteForward 8765 127.0.0.1:8765
```

Export the token to match the tray app (tray → **Copy remote setup** writes both for you):

```sh
export CC_CLIP_TOKEN=…   # add to ~/.bashrc; the value is in the tray "Copy remote setup"
```

Then: screenshot → `/paste-image`. No paste, no base64.

### Multi-hop (Windows → mac → linux) — usually not worth it

A reverse tunnel resolves on the machine that runs the `ssh` client, so to reach the Windows
daemon through a nested chain you must forward the port on **every hop**. It works, but it's
fragile to forget — **the paste flow is the recommended path here.** If you still want it,
add `RemoteForward` on both machines:

```sshconfig
# Windows  ~/.ssh/config
Host mac
    HostName <mac>
    RemoteForward 8765 127.0.0.1:8765   # mac:8765 → Windows daemon

# Mac  ~/.ssh/config
Host linux
    HostName <linux>
    RemoteForward 8765 127.0.0.1:8765   # linux:8765 → mac:8765 → Windows daemon
```

Connect normally (`ssh mac`, then `ssh linux`); the forward chains back to Windows. If
`/paste-image` can't reach the tunnel it prints exactly what to fix — but again, for daily
use on multi-hop, just paste.

> **Security.** The daemon binds loopback only — never expose it on `0.0.0.0` or via SSH
> `GatewayPorts`. The `X-CC-Token` (auto-generated, stored in `HKCU\Software\ccimg`) gates
> access; rotate it with tray → **Regenerate token**.

---

## Tray app (`ccimg.exe`)

| Action | Result |
|--------|--------|
| **Left-click** | toggle watching on/off — icon turns **grey** (paused ⏸) / **colour** (watching) |
| **Double-click** | encode the current clipboard image now |
| **Right-click** | menu (below) |
| `ccimg.exe --once` | one-shot encode then exit (bind to a hotkey) |

Right-click menu: *Watching clipboard* · *Encode clipboard now* · *Serve clipboard for SSH*
(the optional tunnel; on by default but only used if you set one up) · *Copy remote setup* ·
*Copy curl test command* · *Regenerate token* · *Start at login* · *Exit*.

Because the clipboard holds the image **and** the base64 text at once (image format
registered first), pasting into **PPT/Word/Paint** gives the picture, while pasting into a
**terminal** gives the base64.

---

## Notes & limits

- **The base64 is visible in the transcript** after you press Enter — that's Claude Code
  displaying your submitted prompt, and a hook can't hide it. It's purely cosmetic: the hook
  **blocks it from the model**, so it costs **no** tokens. To avoid seeing it at all, use WSL
  or the VM tunnel above.
- **Tokens:** Claude reads the saved PNG (~1.5k image tokens). Letting a 100 KB base64
  through as text would cost ~45k tokens — 20–40× more — which is why the hook blocks it.
- **Config (env):** `CC_CLIP_DIR` (default `/tmp/cc-clip`) is where PNGs are saved. The
  optional tunnel adds `CC_CLIP_PORT` (8765), `CC_CLIP_TOKEN`, `CC_CLIP_HOST` (127.0.0.1),
  `CC_CLIP_TIMEOUT` (5s) — these must match the daemon and the `-R` forward.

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
- Windows: quit the tray app, delete `ccimg.exe`, and (if you used the tunnel) remove
  `HKCU\Software\ccimg` and the *Start at login* entry.

## License

[MIT](LICENSE)
