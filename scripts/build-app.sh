#!/bin/bash
# Builds build/HacKey.app, a menu-bar-only app. Drag it to /Applications.
# The only permission it asks for is Accessibility.
# shortcut: ad-hoc signed by default, so macOS forgets the Accessibility grant after each
# rebuild. Set HACKEY_SIGN_IDENTITY to a stable certificate (Keychain Access > Certificate
# Assistant > Create a Certificate > Code Signing) to keep it.
set -euo pipefail
cd "$(dirname "$0")/.."
version="${HACKEY_VERSION:-$(tr -d '[:space:]' < VERSION)}"
build="${HACKEY_BUILD:-$(git rev-list --count HEAD 2>/dev/null || echo 1)}"
config="${HACKEY_CONFIG:-release}"
# HACKEY_ARCHS="arm64 x86_64" builds one app for both chips. The icon step below runs the app,
# so the list must include the chip doing the build.
binaries=()
slices="$(mktemp -d)"
for arch in ${HACKEY_ARCHS:-$(uname -m)}; do
  swift build -c "$config" --arch "$arch"
  # Both builds can land in the same folder, so keep a copy of each.
  cp "$(swift build -c "$config" --arch "$arch" --show-bin-path)/Hackey" "$slices/$arch"
  binaries+=("$slices/$arch")
done
app="${HACKEY_APP:-$PWD/build/HacKey.app}"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS"
lipo -create "${binaries[@]}" -output "$app/Contents/MacOS/Hackey"
mkdir -p "$app/Contents/Resources"
iconset="$(mktemp -d)/AppIcon.iconset"
"$app/Contents/MacOS/Hackey" --write-iconset "$iconset"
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
<key>CFBundleShortVersionString</key><string>__VERSION__</string>
<key>CFBundleVersion</key><string>__BUILD__</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>LSUIElement</key><true/>
</dict></plist>
PLIST
sed -i '' -e "s/__VERSION__/$version/" -e "s/__BUILD__/$build/" "$app/Contents/Info.plist"
# A stable identity keeps the Accessibility grant across rebuilds; fall back to ad-hoc.
identity="${HACKEY_SIGN_IDENTITY:-HacKey Local Signing}"
if [ "$identity" != "-" ] && ! security find-identity -p codesigning | grep -q "\"$identity\""; then
  [ -z "${HACKEY_SIGN_IDENTITY:-}" ] || { echo "signing identity '$identity' not found" >&2; exit 1; }
  identity="-"
fi
codesign --force --sign "$identity" "$app"
echo "Signed with: $identity"
echo "Built $app (version $version, build $build)"
