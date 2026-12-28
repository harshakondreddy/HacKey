#!/bin/bash
# CI runners only (needs SIP disabled): pre-approves the test binaries in TCC.
set -euo pipefail
[ "${CI:-}" = "true" ] || { echo "refusing to edit TCC.db outside CI" >&2; exit 1; }
for path in "$@"; do
  for service in kTCCServiceAccessibility kTCCServicePostEvent kTCCServiceListenEvent kTCCServiceScreenCapture; do
    for db in "/Library/Application Support/com.apple.TCC/TCC.db" "$HOME/Library/Application Support/com.apple.TCC/TCC.db"; do
      sudo sqlite3 -cmd ".timeout 10000" "$db" \
        "INSERT OR REPLACE INTO access (service, client, client_type, auth_value, auth_reason, auth_version, indirect_object_identifier, flags) VALUES ('$service', '$path', 1, 2, 4, 1, 'UNUSED', 0);"
    done
  done
done
# tccd caches its answers; restart it so the new rows are read.
sudo killall tccd 2>/dev/null || true
sleep 3
