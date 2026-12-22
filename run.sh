#!/usr/bin/env bash
# Starts HexScope on Linux.
#   ./run.sh [file]          build from source (needs the .NET 8 SDK) and run
#   ./run.sh --dist [file]   run the ready-built copy in dist/ (no .NET needed)
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
if [[ "${1:-}" == "--dist" ]]; then
  shift
  exec "$root/dist/HexScope-linux-x64/HexScope" "$@"
fi
if ! command -v dotnet >/dev/null; then
  if [[ -x "$root/dist/HexScope-linux-x64/HexScope" ]]; then
    echo "dotnet not found: running the ready-built copy in dist/ instead." >&2
    exec "$root/dist/HexScope-linux-x64/HexScope" "$@"
  fi
  echo "error: the .NET 8 SDK is needed (Ubuntu: sudo apt install dotnet-sdk-8.0)." >&2
  exit 1
fi
exec dotnet run --project "$root/src/HexScope/HexScope.csproj" -c Release -- "$@"
