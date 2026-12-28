#!/bin/bash
# CI: signs two versions with one certificate, lets the older one update itself from a local feed,
# and checks the result still satisfies the older one's designated requirement (what macOS checks
# before keeping the Accessibility grant).
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d)"
fail() { echo "::error title=UPDATE::$1"; exit 1; }
make_cert() {
  printf '[req]\ndistinguished_name=dn\nx509_extensions=ext\nprompt=no\n[dn]\nCN=%s\n[ext]\nkeyUsage=critical,digitalSignature\nextendedKeyUsage=critical,codeSigning\n' "$1" > "$work/c.cnf"
  /usr/bin/openssl req -x509 -newkey rsa:2048 -nodes -days 2 -config "$work/c.cnf" -keyout "$work/k.pem" -out "$work/c.pem" 2>/dev/null
  /usr/bin/openssl pkcs12 -export -inkey "$work/k.pem" -in "$work/c.pem" -name "$1" -out "$work/c.p12" -passout pass:x
  SIGNING_P12="$(base64 < "$work/c.p12")" SIGNING_P12_PASSWORD=x scripts/import-signing.sh
}
make_cert "HacKey CI A"
make_cert "HacKey CI B"
build() { HACKEY_CONFIG=debug HACKEY_VERSION="$1" HACKEY_APP="$2" HACKEY_SIGN_IDENTITY="$3" scripts/build-app.sh >/dev/null; }
feed() { # version app
  local dir="$work/feed-$1"
  mkdir -p "$dir"
  ditto -c -k --keepParent "$2" "$dir/HacKey-$1.zip"
  (cd "$dir" && shasum -a 256 "HacKey-$1.zip" > SHA256SUMS)
  cat > "$dir/latest.json" <<JSON
{"tag_name":"v$1","assets":[{"name":"HacKey-$1.zip","browser_download_url":"file://$dir/HacKey-$1.zip"},{"name":"SHA256SUMS","browser_download_url":"file://$dir/SHA256SUMS"}]}
JSON
  echo "file://$dir/latest.json"
}
build 1.0.0 "$work/installed/HacKey.app" "HacKey CI A"
build 1.0.1 "$work/new/HacKey.app" "HacKey CI A"
build 1.0.2 "$work/other/HacKey.app" "HacKey CI B"
app="$work/installed/HacKey.app"
codesign -d -r- "$app" 2>&1 | sed -n 's/^designated => //p' > "$work/requirement"
grep -q certificate "$work/requirement" || fail "certificate signing did not take: $(cat "$work/requirement")"
version() { /usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist"; }

HACKEY_UPDATE_FEED="$(feed 1.0.1 "$work/new/HacKey.app")" "$app/Contents/MacOS/Hackey" --update-now || fail "update to 1.0.1 failed"
sleep 3
[ "$(version)" = 1.0.1 ] || fail "version after update is $(version)"
codesign --verify -R="$(cat "$work/requirement")" "$app" || fail "updated app no longer satisfies the original requirement"
pgrep -f "$app/Contents/MacOS/Hackey" >/dev/null || fail "updated app was not relaunched"
pkill -f "$app/Contents/MacOS/Hackey" || true
sleep 2
! pgrep -f "$app/Contents/MacOS/Hackey" >/dev/null || fail "HacKey ignored the quit signal"
echo "PASS update installs, relaunches and keeps the signing identity"

if HACKEY_UPDATE_FEED="$(feed 1.0.2 "$work/other/HacKey.app")" "$app/Contents/MacOS/Hackey" --update-now; then
  fail "an update signed by another certificate was accepted"
fi
[ "$(version)" = 1.0.1 ] || fail "refused update still changed the app"
echo "PASS update signed by someone else is refused"
