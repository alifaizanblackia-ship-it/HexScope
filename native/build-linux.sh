#!/usr/bin/env bash
# Builds native/build/libAsmCore.so from asmcore.asm with UASM (a MASM-compatible
# assembler for Linux). UASM is looked up in $UASM, then tools/bin/uasm, then PATH.
# Run ../tools/get-uasm.sh once if you don't have it.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(dirname "$here")"
uasm="${UASM:-}"
[[ -z "$uasm" && -x "$root/tools/bin/uasm" ]] && uasm="$root/tools/bin/uasm"
[[ -z "$uasm" ]] && uasm="$(command -v uasm || true)"
if [[ -z "$uasm" ]]; then
  echo "error: UASM not found. Run tools/get-uasm.sh first." >&2
  exit 1
fi
mkdir -p "$here/build"
# -elf64: Linux object file   -DLINUX: turn on the calling-convention bridge (ARGS4)
"$uasm" -q -elf64 -DLINUX -Fo "$here/build/asmcore.o" "$here/asmcore.asm"
# Link into a shared library. -nostdlib: the code needs no C library.
gcc -shared -nostdlib -z noexecstack -o "$here/build/libAsmCore.so" "$here/build/asmcore.o"
echo "built $here/build/libAsmCore.so"
