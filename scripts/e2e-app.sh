#!/bin/bash
# Local end-to-end test. Runs as its own app, so the permission goes to
# .build/HackeyE2E.app instead of the terminal. Sends real keystrokes.
# shortcut: ad-hoc signed, so a rebuild with code changes needs the permission again;
# sign with a real identity when that gets annoying.
set -euo pipefail
cd "$(dirname "$0")/.."
swift build
bin="$(swift build --show-bin-path)"
app="$PWD/.build/HackeyE2E.app"
mkdir -p "$app/Contents/MacOS"
cp "$bin/HackeyE2E" "$bin/Hackey" "$app/Contents/MacOS/"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.hackey.e2e</string>
<key>CFBundleName</key><string>HackeyE2E</string>
<key>CFBundleExecutable</key><string>HackeyE2E</string>
<key>CFBundlePackageType</key><string>APPL</string>
</dict></plist>
PLIST
codesign --force --sign - "$app/Contents/MacOS/Hackey"
codesign --force --sign - "$app"
# Not in the repo: macOS may block an app launched by `open` from writing to ~/Downloads.
log="$(mktemp -t hackey-e2e)"
open -n -W --stdout "$log" --stderr "$log" "$app" --args "$app/Contents/MacOS/Hackey" || true
cat "$log"
# `open` hides the exit code, so read the result from the log.
grep -q '^All end-to-end tests passed$' "$log"
