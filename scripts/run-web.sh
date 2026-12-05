#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
if [[ -x "$ROOT/.dotnet/dotnet" ]]; then
  export DOTNET_ROOT="$ROOT/.dotnet"
  export PATH="$DOTNET_ROOT:$PATH"
fi
command -v dotnet >/dev/null || { echo 'Install .NET 10 first: bash scripts/install-dotnet.sh' >&2; exit 1; }
command -v npm >/dev/null || { echo 'Node.js 22+ and npm are required.' >&2; exit 1; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export NUGET_PACKAGES="$ROOT/.nuget/packages"
# A separate, ignored test database. Never point this at a live office database.
export ComptaOPN__DatabasePath="${ComptaOPN__DatabasePath:-$ROOT/local-data/web/office.db}"
SETUP_FILE="$ROOT/local-data/web/setup-token"
if [[ ! -f "$ComptaOPN__DatabasePath" && -z "${ComptaOPN__SetupToken:-}" ]]; then
  mkdir -p "$(dirname "$SETUP_FILE")"
  if [[ ! -s "$SETUP_FILE" ]]; then
    (umask 077; node --input-type=module -e "import {randomBytes} from 'node:crypto'; console.log(randomBytes(24).toString('hex'));" > "$SETUP_FILE")
  fi
  export ComptaOPN__SetupToken="$(cat "$SETUP_FILE")"
  echo "First-time setup token is in $SETUP_FILE (read it locally; do not commit or share it)."
fi
npm --prefix web ci --no-audit --no-fund
npm --prefix web run build
# Frontend and API share one origin/port. No browser-facing localhost API URL.
# No launchSettings profile or hidden desktop/WPF build is involved.
exec dotnet run --project src/NotaryPro.Web/NotaryPro.Web.csproj \
  --configuration Release --no-launch-profile -- --urls "${ASPNETCORE_URLS:-http://0.0.0.0:3000}"
