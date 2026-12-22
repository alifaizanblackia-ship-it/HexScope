#!/usr/bin/env bash
# Builds the assembly library and runs the C test suite against it (Linux).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
"$root/native/build-linux.sh" >/dev/null
out="$root/native/build/test_asmcore"
gcc -O1 -Wall -Wextra -o "$out" "$here/test_asmcore.c" \
    -L"$root/native/build" -lAsmCore -Wl,-rpath,"$root/native/build" -lm
"$out"
