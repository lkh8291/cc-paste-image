#!/usr/bin/env sh
# install.sh — set up the Claude Code side of cc-paste-image on THIS machine.
#
#   curl -fsSL https://raw.githubusercontent.com/lkh8291/cc-paste-image/main/install.sh | sh
#
# Installs the UserPromptSubmit hook, the ccgrab helper and the /paste-image skill, and
# registers the hook in ~/.claude/settings.json (idempotent, with a backup).
set -eu

REPO="lkh8291/cc-paste-image"
BRANCH="${CC_PASTE_BRANCH:-main}"
BASE="https://raw.githubusercontent.com/$REPO/$BRANCH"

CLAUDE_DIR="${CLAUDE_CONFIG_DIR:-$HOME/.claude}"
HOOK_DIR="$CLAUDE_DIR/hooks"
SKILL_DIR="$CLAUDE_DIR/skills/paste-image"
BIN_DIR="$HOME/.local/bin"
SETTINGS="$CLAUDE_DIR/settings.json"

command -v python3 >/dev/null 2>&1 || { echo "ERROR: python3 is required (used by the hook)." >&2; exit 1; }

dl() { # <url> <dest>
  if command -v curl >/dev/null 2>&1; then curl -fsSL "$1" -o "$2"
  elif command -v wget >/dev/null 2>&1; then wget -qO "$2" "$1"
  else echo "ERROR: need curl or wget." >&2; exit 1; fi
}

mkdir -p "$HOOK_DIR" "$SKILL_DIR" "$BIN_DIR"

echo "Downloading cc-paste-image components ($REPO@$BRANCH) ..."
dl "$BASE/hooks/cc-paste-hook.py"      "$HOOK_DIR/cc-paste-hook.py"
dl "$BASE/remote/ccgrab"               "$BIN_DIR/ccgrab"
dl "$BASE/skills/paste-image/SKILL.md" "$SKILL_DIR/SKILL.md"
chmod +x "$HOOK_DIR/cc-paste-hook.py" "$BIN_DIR/ccgrab"

[ -f "$SETTINGS" ] && cp "$SETTINGS" "$SETTINGS.bak.$(date +%Y%m%d-%H%M%S)"

SETTINGS="$SETTINGS" HOOK_CMD="python3 $HOOK_DIR/cc-paste-hook.py" python3 - <<'PY'
import json, os
path = os.environ["SETTINGS"]; cmd = os.environ["HOOK_CMD"]
try:
    with open(path) as f: data = json.load(f)
except FileNotFoundError: data = {}
except json.JSONDecodeError: raise SystemExit(f"ERROR: {path} is not valid JSON; fix it and re-run.")
ups = data.setdefault("hooks", {}).setdefault("UserPromptSubmit", [])
present = any("cc-paste-hook.py" in h.get("command", "") for b in ups for h in b.get("hooks", []))
if present:
    print("UserPromptSubmit hook already registered.")
else:
    ups.append({"hooks": [{"type": "command", "command": cmd, "timeout": 30}]})
    with open(path, "w") as f:
        json.dump(data, f, indent=2); f.write("\n")
    print(f"Registered UserPromptSubmit hook in {path}")
PY

echo
echo "Installed:"
echo "  hook   -> $HOOK_DIR/cc-paste-hook.py"
echo "  helper -> $BIN_DIR/ccgrab"
echo "  skill  -> $SKILL_DIR/SKILL.md"
echo
case ":$PATH:" in
  *":$BIN_DIR:"*) : ;;
  *) echo "NOTE: $BIN_DIR is not on PATH. Add:  export PATH=\"\$HOME/.local/bin:\$PATH\"" ;;
esac
echo "Restart Claude Code so the hook takes effect."
