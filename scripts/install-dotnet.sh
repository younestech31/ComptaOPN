#!/usr/bin/env bash
# Installs the official .NET 10 SDK locally; never modifies global SDKs or Git.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
INSTALL_DIR="$ROOT/.dotnet"
mkdir -p "$ROOT/.tools"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [[ -x "$INSTALL_DIR/dotnet" ]] && "$INSTALL_DIR/dotnet" --list-sdks | grep -q '^10\.'; then
  echo "A local .NET 10 SDK is already installed in $INSTALL_DIR"
  exit 0
fi
command -v curl >/dev/null || { echo 'curl is required.' >&2; exit 1; }
# Download the official installer only over verified HTTPS. Never use curl | sh.
INSTALLER="$(mktemp "$ROOT/.tools/dotnet-install.XXXXXX.sh")"
trap 'rm -f "$INSTALLER"' EXIT
if ! curl --fail --location --retry 2 --connect-timeout 15 --max-time 90 \
  https://dot.net/v1/dotnet-install.sh -o "$INSTALLER"; then
  echo 'Cannot reach the official .NET installer. Allow dot.net, builds.dotnet.microsoft.com and ci.dot.net (SDK metadata), or install an official .NET 10 SDK manually.' >&2
  exit 1
fi
bash "$INSTALLER" --channel 10.0 --quality GA --install-dir "$INSTALL_DIR" --no-path
"$INSTALL_DIR/dotnet" --info
printf '\nLocal SDK ready. Run: bash scripts/run-web.sh\n'
