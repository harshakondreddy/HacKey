#!/bin/bash
# Runs a command and repeats its compiler and test errors as CI annotations.
log="$(mktemp)"
"$@" 2>&1 | tee "$log"
status=${PIPESTATUS[0]}
if [ "$status" -ne 0 ]; then
  grep -E "error:|recorded an issue|✘" "$log" | sort -u | head -10 | sed 's/^/::error::/'
  echo "::error::failed ($status): $(tail -5 "$log" | tr '\n' ' ')"
fi
exit "$status"
