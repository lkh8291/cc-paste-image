---
name: paste-image
description: >-
  View a clipboard screenshot inside Claude Code on a remote/headless machine.
  Use when the user says "/paste-image", "paste image", "paste the screenshot",
  "look at my screenshot/clipboard image", or right after they pasted a CCIMG blob
  and want the image read. Fetches the latest clipboard image (over the SSH tunnel,
  or WSL/legacy fallbacks) and reads it — the user never pastes base64.
---

# paste-image

Bring the user's latest clipboard screenshot into the conversation so you can see it.

Claude Code can only "see" an image via the **Read** tool on a real image file — base64
text in the prompt does not render. The `ccgrab` helper obtains the image as a PNG file on
this machine and prints its absolute path; your job is to run it and Read that path.

How `ccgrab` gets the image (it tries these in order, automatically):

1. **Tunnel (primary, no paste):** it fetches the live Windows clipboard from the
   `ccimg.exe` HTTP daemon over an SSH reverse tunnel (`http://127.0.0.1:PORT/clip`).
2. **WSL:** it reads the Windows clipboard directly via `powershell.exe`.
3. **Legacy:** it returns the newest PNG already decoded under `$CC_CLIP_DIR` (from a
   pasted `CCIMG:v1:` blob).

You do not choose the method — just run the command.

## Steps

1. Run the helper (capture both its stdout path and its exit code):

   ```bash
   ccgrab
   ```

   If `ccgrab` is not on `PATH`, run `~/.local/bin/ccgrab` instead.

2. **On success (exit 0):** it prints exactly one absolute path, e.g.
   `/tmp/cc-clip/img-20260626-101500.png`. **Read that exact path** with the Read tool,
   then briefly say what the screenshot shows and continue with the user's request.

3. **On failure (non-zero exit):** `ccgrab` prints a `NO_IMAGE:` diagnostic on stderr that
   already explains what was tried and how to fix it. Relay that guidance to the user in
   your own words. The fix is almost always one of:

   - **Copy a screenshot first** — nothing is on the clipboard yet (Windows: `Win`+`Shift`+`S`).
   - **Direct VM (single-hop SSH):** make sure `ccimg.exe` is running in the Windows tray
     (with *Serve clipboard for SSH* enabled) **and** that the SSH reverse tunnel is in
     place. Tell the user to reconnect adding `-R 8765:127.0.0.1:8765` (or to add a
     `RemoteForward 8765 127.0.0.1:8765` line to `~/.ssh/config`). The *Copy remote setup*
     tray menu writes a ready-made block. Port/token (`CC_CLIP_PORT`/`CC_CLIP_TOKEN`) must
     match the daemon and here.
   - **Multi-hop SSH (e.g. Windows → mac → linux):** the tunnel must be forwarded on *every*
     hop, which is easy to forget — so the simplest path is **not** the tunnel: have the user
     **paste the `CCIMG:v1:` text** that `ccimg.exe` puts on the clipboard straight into
     Claude Code (no setup at all). The hook decodes it and this skill will then find it via
     the legacy fallback.
   - **WSL:** no tunnel needed — just copy a screenshot and re-run `/paste-image`.

   Do not retry blindly; surface the specific reason from the diagnostic so the user can act.

## Notes

- One run = one image (the current clipboard). To read several, the user copies the next
  screenshot and triggers `/paste-image` again.
- Config (env, optional): `CC_CLIP_PORT` (default `8765`), `CC_CLIP_TOKEN` (default none),
  `CC_CLIP_DIR` (default `/tmp/cc-clip`), `CC_CLIP_TIMEOUT` (default `5`s). These must match
  the `ccimg.exe` daemon and the `-R` tunnel port.
- The legacy `CCIMG:v1:` paste flow still works as a fallback, but the tunnel path means the
  user normally pastes nothing and no base64 ever appears in the transcript.
