#!/bin/bash
# Reproduction and stress run for a CI Mac (needs Accessibility and Screen Recording grants).
# Screenshots are printed into the log as base64, between SHOT markers.
set -uo pipefail
cd "$(dirname "$0")/../.."
bin="$(swift build --show-bin-path)"
work="$(mktemp -d)"
mkdir -p "$work/Probe.app/Contents/MacOS"
printf '<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>CFBundleIdentifier</key><string>com.hackey.probe</string><key>CFBundleName</key><string>Probe</string><key>CFBundleExecutable</key><string>probe</string><key>CFBundlePackageType</key><string>APPL</string></dict></plist>' > "$work/Probe.app/Contents/Info.plist"
swiftc -o "$work/Probe.app/Contents/MacOS/probe" Tests/stress/probe.swift || exit 1
clang -fobjc-arc -framework Foundation -framework CoreGraphics -o "$work/vdisplay" Tests/stress/vdisplay.m
scripts/ci-grant-accessibility.sh "$work/Probe.app/Contents/MacOS/probe" "$bin/Hackey" /bin/bash
# Light theme on a white wallpaper, the setup that was reported as washed out.
defaults delete -g AppleInterfaceStyle 2>/dev/null
pkill -9 -x Hackey 2>/dev/null
"$work/vdisplay" & vd=$!
sleep 4
"$work/Probe.app/Contents/MacOS/probe" "$bin/Hackey" "$work"
kill $vd 2>/dev/null
echo "--- hackey log (tail)"; grep -E "ready|waiting|scan took|click |error|crash" "$work/hackey.log" | tail -40
for f in "$work"/*.png; do
  [ -e "$f" ] || continue
  name="$(basename "$f" .png)"
  sips -s format jpeg -s formatOptions 55 -Z 1100 "$f" --out "$work/$name.jpg" >/dev/null
  echo "SHOT-BEGIN $name"; base64 -i "$work/$name.jpg" -b 200; echo "SHOT-END $name"
done
