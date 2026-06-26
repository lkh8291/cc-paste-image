#!/usr/bin/env python3
"""
Claude Code UserPromptSubmit hook for pasting clipboard images on remote/headless machines.

Flow:
  - When the submitted prompt contains one or more "CCIMG:v1:<base64>" payloads, decode
    each to a PNG under $CC_CLIP_DIR and BLOCK the prompt. Blocking erases the huge base64
    from the conversation, so the model's context is never polluted.
  - The saved paths are appended to a pending list. On the next normal prompt, the hook
    injects ALL pending image paths as additionalContext so Claude reads them, then clears
    the list. Multiple screenshots (pasted separately or several in one message) are all
    handled.

Docs: UserPromptSubmit gets the full prompt on stdin as JSON; block erases the prompt;
additionalContext is injected for Claude.
"""
import sys
import os
import json
import base64
import time
import re

CLIP_DIR = os.environ.get("CC_CLIP_DIR", "/tmp/cc-clip")
SENTINEL = "CCIMG:v1:"
PNG_SIG = b"\x89PNG\r\n\x1a\n"
PENDING = "pending.list"


def emit(obj):
    sys.stdout.write(json.dumps(obj))
    sys.exit(0)


def block_prompt(reason):
    # decision:"block" prevents the pasted base64 from being processed by the model
    # (no token cost) and shows `reason`. NOTE: Claude Code still displays the submitted
    # prompt in the transcript; a hook cannot suppress that. exit code 2 was worse here
    # (it let the prompt through to the model), so we use decision:block.
    emit({"decision": "block", "reason": reason})


def unique_path(ts):
    n = 0
    while True:
        p = os.path.join(CLIP_DIR, "img-%s-%d.png" % (ts, n))
        if not os.path.exists(p):
            return p
        n += 1


def decode_segment(seg):
    """Filter a text segment to valid base64 and decode. Returns bytes or b''."""
    clean = re.sub(r"[^A-Za-z0-9+/=]", "", seg).replace("=", "")
    clean += "=" * ((-len(clean)) % 4)
    try:
        return base64.b64decode(clean, validate=False)
    except Exception:
        return b""


def main():
    os.makedirs(CLIP_DIR, exist_ok=True)
    try:
        data = json.load(sys.stdin)
    except Exception:
        emit({})
    prompt = data.get("prompt", "") or ""
    pending_path = os.path.join(CLIP_DIR, PENDING)

    if SENTINEL in prompt:
        # Always BLOCK: this keeps the (huge) base64 out of the model context entirely.
        # Only the saved PNG file is read later (~1.5k image tokens), instead of paying
        # ~30-40x that to tokenize the base64 as text. One prompt may carry several
        # payloads (everything between sentinels is one image's base64).
        segments = prompt.split(SENTINEL)[1:]
        saved, failed = [], 0
        for seg in segments:
            raw = decode_segment(seg)
            if raw[:8] == PNG_SIG:
                out_path = unique_path(time.strftime("%Y%m%d-%H%M%S"))
                with open(out_path, "wb") as f:
                    f.write(raw)
                saved.append(out_path)
            else:
                failed += 1

        if not saved:
            block_prompt(
                "⚠️ CCIMG marker found but no valid PNG could be decoded "
                "(data likely truncated/garbled during paste). "
                "Re-copy the screenshot and paste again."
            )

        with open(pending_path, "a") as f:
            for p in saved:
                f.write(p + "\n")
        last_kb = max(1, os.path.getsize(saved[-1]) // 1024)
        extra = ("  (%d payload(s) failed to decode)" % failed) if failed else ""
        block_prompt(
            "📎 Saved %d image(s)%s. Latest: %s (%d KB).\n"
            "Now type your question — the image(s) will be read automatically on your "
            "next message. (Or run /paste-image.)"
            % (len(saved), extra, saved[-1], last_kb)
        )

    # Normal prompt: surface every pending image to Claude, once.
    if os.path.exists(pending_path):
        try:
            with open(pending_path) as f:
                paths = [ln.strip() for ln in f if ln.strip()]
        finally:
            try:
                os.remove(pending_path)
            except OSError:
                pass
        paths = [p for p in paths if os.path.exists(p)]
        if paths:
            listing = "\n".join("- " + p for p in paths)
            noun = "a screenshot" if len(paths) == 1 else ("%d screenshots" % len(paths))
            emit({
                "hookSpecificOutput": {
                    "hookEventName": "UserPromptSubmit",
                    "additionalContext": (
                        "The user just pasted %s, saved to:\n%s\n"
                        "Use the Read tool on each of those exact files before answering — "
                        "the user's message almost certainly refers to them." % (noun, listing)
                    ),
                }
            })

    emit({})


if __name__ == "__main__":
    main()
