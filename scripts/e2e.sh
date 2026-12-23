#!/bin/bash
# Builds and runs the end-to-end test. Needs a logged-in macOS desktop session and
# Accessibility permission for both binaries (CI grants it, see ci.yml).
set -euo pipefail
cd "$(dirname "$0")/.."
swift build
bin="$(swift build --show-bin-path)"
"$bin/HackeyE2E" "$bin/Hackey"
