<div align="center">

<img src="assets/icon.png" width="120" alt="cc-paste-image"/>

# cc-paste-image

**Paste clipboard screenshots into Claude Code running on a remote / headless machine.**

</div>

Claude Code in a terminal (SSH, multi-hop SSH, a VM, or WSL) can't accept a pasted
screenshot — the image lives in your **local** Windows clipboard, while Claude Code runs on
the **remote** box. `cc-paste-image` bridges that gap. It works two ways:

- **Tunnel — recommended (no paste, no base64).** The `ccimg.exe` tray app serves your
  clipboard image on a loopback HTTP port. An SSH **reverse tunnel** (`-R`) carries that port
  to the remote, where `/paste-image` fetches the PNG and Claude reads it. **Nothing is
  pasted and no base64 ever appears in the transcript or reaches the model.**
- **Paste — fallback (works over any link).** `ccimg.exe` also puts a `CCIMG:v1:<base64>`
  **text** payload on the clipboard. Paste it into Claude Code and a hook decodes it to a PNG
  and blocks it from the model. Use this when you can't set up a tunnel.
- **WSL — zero setup.** `/paste-image` reads the Windows clipboard directly; no tunnel, no paste.

```
[ Windows clipboard image ]
      │  ccimg.exe  — tray app: serves the clipboard PNG on 127.0.0.1:8765 (+ CCIMG text)
      ▼
[ SSH reverse tunnel:  -R 8765:127.0.0.1:8765 ]   ← multi-hop via ProxyJump (see below)
      ▼
[ /paste-image  in Claude Code ]
      │  ccgrab → GET http://127.0.0.1:8765/clip → saves PNG on the remote
      ▼
[ Claude reads the image (~1.5k image tokens) — no paste, no base64 ]
```

---

## Install

You install **two halves**: the hook + helper on the machine where Claude Code runs, and
(for SSH/VM setups) the tiny tray app on Windows.

### 1. Claude Code machine (remote / VM / WSL)

```sh
curl -fsSL https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/install.sh | sh
```

This installs the `ccgrab` helper, the `/paste-image` skill, the `UserPromptSubmit` hook
(the paste fallback) and registers it in `~/.claude/settings.json` (idempotent, backed up).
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

### SSH / VM — recommended: the no-paste tunnel

1. `ccimg.exe` is in the tray. Right-click → make sure **Serve clipboard for SSH** is ticked,
   then **Copy remote setup**.
2. On the remote, paste what it copied: an `~/.ssh/config` `Host` block (with `RemoteForward`
   + a shared `ControlMaster`) and an `export CC_CLIP_TOKEN=…` line (add it to `~/.bashrc`).
   **Reconnect** so the tunnel comes up. (One-off alternative: just add
   `-R 8765:127.0.0.1:8765` to your `ssh` command.)
3. Take a screenshot (`Win`+`Shift`+`S`).
4. In Claude Code: **`/paste-image`** → it pulls the image over the tunnel, reads it, and you
   continue your request. No paste, no base64.

See **[The no-paste tunnel](#the-no-paste-tunnel)** below for the per-environment SSH config.

### WSL (Windows → WSL) — zero setup

1. Take a screenshot (`Win`+`Shift`+`S`). *(No `ccimg.exe` needed.)*
2. In Claude Code: **`/paste-image`** → it grabs the Windows clipboard directly and reads it.

### SSH / VM — paste fallback (no tunnel)

If you can't set up the tunnel:

1. `ccimg.exe` is running in the tray (colour icon = watching).
2. Take a screenshot (`Win`+`Shift`+`S`) — the tray app auto-encodes it. It stays a real
   image too, so you can still paste it into PPT/Word/Paint.
3. **Paste into Claude Code → Enter.** The hook decodes & saves it; you'll see `📎 Saved …`.
4. **Type your question** → Claude reads the image and answers.

Multiple screenshots accumulate and are all read on your next message.

---

## The no-paste tunnel

`ccimg.exe` runs a tiny HTTP server **bound to loopback only** (`127.0.0.1` and `::1`). An
SSH reverse tunnel makes that port reachable from the remote, so `ccgrab` can `GET /clip` and
get the live clipboard as a PNG — the image never goes through your terminal.

The key is a **single SSH config** so every terminal/tab to that host shares one tunnel
(`ControlMaster`), and so the reverse forward resolves all the way back to Windows.

**env 2 — direct (Windows → ssh → linux VM):**

```sshconfig
Host vm
    HostName 10.0.0.5
    RemoteForward 8765 127.0.0.1:8765
    ControlMaster auto
    ControlPath ~/.ssh/cm-%r@%h:%p
    ControlPersist 10m
    ServerAliveInterval 30
```

**env 1 — multi-hop (Windows → mac → linux):** use `ProxyJump`, **not** chained `ssh` hops.
`-R` resolves its target on the *origin* (Windows), and only `ProxyJump` keeps the chain
anchored there; a manual `ssh mac` then `ssh linux` would resolve `127.0.0.1` on the mac.

```sshconfig
Host linux
    HostName 10.0.0.9
    ProxyJump mac
    RemoteForward 8765 127.0.0.1:8765
    ControlMaster auto
    ControlPath ~/.ssh/cm-%r@%h:%p
    ControlPersist 10m
    ServerAliveInterval 30
```

**env 3 — WSL:** no tunnel at all; `/paste-image` reads the Windows clipboard directly.

The token (`CC_CLIP_TOKEN`) authenticates the remote to the daemon — export it on the remote
to match the tray app. **Regenerate token** in the tray menu rotates it; re-copy the setup.

> **Security.** The daemon binds loopback only — never expose it on `0.0.0.0`, and never use
> SSH `GatewayPorts`. Anyone who can reach the port *and* has the token can read your
> clipboard, so keep both loopback-only. On a **shared/multi-user remote**, prefer `curl`
> (the token is passed via stdin, not visible in `ps`); for hardening beyond that, scope the
> forward to your own account only.

---

## Tray app (`ccimg.exe`)

| Action | Result |
|--------|--------|
| **Left-click** | toggle watching on/off — icon turns **grey** (paused ⏸) / **colour** (watching) |
| **Double-click** | encode the current clipboard image now (paste fallback) |
| **Right-click** | menu (below) |
| `ccimg.exe --once` | one-shot encode then exit (bind to a hotkey) |

Right-click menu:

- **Watching clipboard** — toggle the paste-payload watcher.
- **Encode clipboard now** — re-publish the clipboard with the `CCIMG:` text payload.
- **Serve clipboard for SSH (-R 8765)** — toggle the loopback HTTP server (on by default).
- **Copy remote setup** — copies a ready-made `~/.ssh/config` block + `CC_CLIP_TOKEN` export.
- **Copy curl test command** — copies a `curl … /clip -o cc-test.png` you can run on the remote.
- **Regenerate token** — rotate the shared secret.
- **Start at login** · **Exit**.

Because the clipboard holds the image **and** the base64 text at once (image format
registered first), pasting into **PPT/Word/Paint** gives the picture, while pasting into a
**terminal** gives the base64 (the paste fallback).

---

## Notes & limits

- **No base64 with the tunnel.** The recommended tunnel path never pastes anything, so no
  base64 appears in the transcript and none reaches the model.
- **The paste fallback shows base64 in the transcript** after you press Enter. That's Claude
  Code displaying your submitted prompt; a hook can't hide it. It costs **no** model tokens
  (the hook blocks it), but it's visible. Use the tunnel (or WSL) to avoid it entirely.
- **Tokens:** Claude reads the saved PNG (~1.5k image tokens) either way. Letting a 100 KB
  base64 through as text would cost ~45k tokens — 20–40× more — which is why the hook blocks it.
- **Config (env):** `CC_CLIP_PORT` (8765), `CC_CLIP_TOKEN` (shared secret), `CC_CLIP_HOST`
  (127.0.0.1), `CC_CLIP_DIR` (`/tmp/cc-clip`), `CC_CLIP_TIMEOUT` (5s). Port/token must match
  the daemon and the `-R` forward.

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
- Windows: quit the tray app, delete `ccimg.exe`, and remove `HKCU\Software\ccimg`
  (clears the saved token/port) and the *Start at login* entry if set.

## License

[MIT](LICENSE)
