#!/bin/bash
# Builds the app and packs it for download: dist/HacKey-<version>.zip, .dmg and SHA256SUMS.
# Release builds are ad-hoc signed (no Apple Developer ID), so users open them once with
# right-click > Open; see README. Run on macOS.
set -euo pipefail
cd "$(dirname "$0")/.."
version="${HACKEY_VERSION:-$(tr -d '[:space:]' < VERSION)}"
# Keep the dist build independent of any personal certificate on this machine.
export HACKEY_SIGN_IDENTITY="${HACKEY_SIGN_IDENTITY:--}"
HACKEY_VERSION="$version" scripts/build-app.sh
rm -rf dist
mkdir -p dist
ditto -c -k --sequesterRsrc --keepParent build/HacKey.app "dist/HacKey-$version.zip"
stage="$(mktemp -d)"
cp -R build/HacKey.app "$stage/"
ln -s /Applications "$stage/Applications"
hdiutil create -quiet -volname "HacKey $version" -srcfolder "$stage" -ov -format UDZO "dist/HacKey-$version.dmg"
(cd dist && shasum -a 256 "HacKey-$version.zip" "HacKey-$version.dmg" > SHA256SUMS)
echo "Packaged:"; ls -la dist
