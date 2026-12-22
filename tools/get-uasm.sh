#!/usr/bin/env bash
# Downloads and builds UASM (a free MASM-compatible assembler) into tools/bin/uasm.
# Only needed on Linux: on Windows, HexScope uses Microsoft's ml64 from Visual Studio.
# Needs git, make and gcc.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
commit=4e31ac9085874073739dc5591f27b623f0a88e32   # tested version
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
git clone -q https://github.com/Terraspace/UASM.git "$work/uasm"
git -C "$work/uasm" checkout -q "$commit"
make -s -C "$work/uasm" -f Makefile-Linux-GCC-64.mak -j"$(nproc)" >/dev/null 2>&1
mkdir -p "$here/bin"
cp "$work/uasm/GccUnixR/uasm" "$here/bin/uasm"
echo "UASM installed at $here/bin/uasm"
