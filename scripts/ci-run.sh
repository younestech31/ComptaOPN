#!/usr/bin/env bash
# Preserve the command's exit status and expose a bounded diagnostic annotation.
# Useful when the CI log-download host is inaccessible from the development sandbox.
set -euo pipefail
log="$(mktemp)"
trap 'rm -f "$log"' EXIT
set +e
"$@" 2>&1 | tee "$log"
result=${PIPESTATUS[0]}
set -e
if [[ "$result" -ne 0 ]]; then
  python - "$log" <<'PY'
from pathlib import Path
import sys
text = Path(sys.argv[1]).read_text(encoding="utf-8", errors="replace")[-16000:]
text = text.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
print("::error title=Command failed (bounded diagnostic)::" + text)
PY
fi
exit "$result"
