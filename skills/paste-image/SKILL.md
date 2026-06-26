---
name: paste-image
description: >-
  View a clipboard screenshot inside Claude Code on a remote/headless machine.
  Use when the user says "/paste-image", "paste image", "paste the screenshot",
  "look at my screenshot/clipboard image", or right after they pasted a CCIMG blob
  and want the image read. Locates the latest captured clipboard image and reads it.
---

# paste-image

Bring the user's latest clipboard screenshot into the conversation so you can see it.

The image is delivered as a real PNG file on this machine (Claude Code can only "see"
images via the Read tool — base64 text in the prompt does not render). Your job is to
locate that file and Read it.

## Steps

1. Run the helper to locate the image:

   ```bash
   ccgrab
   ```

   - On **WSL**, `ccgrab` grabs the Windows clipboard image directly and saves it.
   - On **SSH/VM** machines, it returns the newest image already decoded by the paste
     hook (from a pasted `CCIMG:v1:` blob).

   If `ccgrab` is not on PATH, try `~/.local/bin/ccgrab`.

2. If it prints a path → **Read that exact PNG path** with the Read tool, then briefly
   describe what you see and continue with the user's request.

3. If it prints `NO_IMAGE` (non-zero exit) → no image is available. Tell the user:
   - Copy a screenshot to the clipboard first (Windows: `Win`+`Shift`+`S`).
   - On WSL: just run `/paste-image` again.
   - On SSH/VM: run `ccimg` on Windows, then paste the `CCIMG:v1:...` blob into Claude
     Code and press Enter (the hook decodes it); then ask your question or re-run this.

## Notes

- `$CC_CLIP_DIR` (default `/tmp/cc-clip`) is where images land.
- Usually you don't even need this skill on SSH/VM: after pasting a `CCIMG` blob, the
  hook auto-points you at the image on your next message. This skill is the explicit
  trigger and the only path needed on WSL.
