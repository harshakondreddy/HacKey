#!/bin/bash
# CI: puts the certificate from SIGNING_P12 (base64) into a throwaway keychain and prints its name.
set -euo pipefail
keychain="$(mktemp -d)/signing.keychain-db"
pass="$(uuidgen)"
p12="$(mktemp)"
echo "$SIGNING_P12" | base64 --decode > "$p12"
security create-keychain -p "$pass" "$keychain"
security set-keychain-settings "$keychain"
security unlock-keychain -p "$pass" "$keychain"
security import "$p12" -k "$keychain" -f pkcs12 -P "$SIGNING_P12_PASSWORD" -T /usr/bin/codesign >/dev/null
security set-key-partition-list -S apple-tool:,apple: -s -k "$pass" "$keychain" >/dev/null
security list-keychains -d user -s "$keychain" $(security list-keychains -d user | tr -d '"')
rm -f "$p12"
