#!/bin/bash
# Builds build/HacKey.app, a menu-bar-only app. Drag it to /Applications.
# The only permission it asks for is Accessibility.
# shortcut: ad-hoc signed by default, so macOS forgets the Accessibility grant after each
# rebuild. Set HACKEY_SIGN_IDENTITY to a stable certificate (Keychain Access > Certificate
# Assistant > Create a Certificate > Code Signing) to keep it.
set -euo pipefail
cd "$(dirname "$0")/.."
swift build -c release
app="$PWD/build/HacKey.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS"
cp "$(swift build -c release --show-bin-path)/Hackey" "$app/Contents/MacOS/Hackey"
mkdir -p "$app/Contents/Resources"
tmp="$(mktemp -d)"
iconset="$tmp/AppIcon.iconset"
swiftc -o "$tmp/make-icon" scripts/make-icon.swift
"$tmp/make-icon" "$iconset"
iconutil -c icns "$iconset" -o "$app/Contents/Resources/AppIcon.icns"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.hackey.app</string>
<key>CFBundleName</key><string>HacKey</string>
<key>CFBundleDisplayName</key><string>HacKey</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundleExecutable</key><string>Hackey</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.2.0</string>
<key>CFBundleVersion</key><string>2</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>LSUIElement</key><true/>
</dict></plist>
PLIST
# A stable identity keeps the Accessibility grant across rebuilds; fall back to ad-hoc.
identity="${HACKEY_SIGN_IDENTITY:-HacKey Local Signing}"
security find-identity -p codesigning | grep -q "\"$identity\"" || identity="-"
codesign --force --sign "$identity" "$app"
echo "Signed with: $identity"
echo "Built $app"
