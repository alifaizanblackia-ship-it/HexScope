# HexScope — Binary & Hexadecimal File Explorer

A desktop app that opens any file and shows its bytes three ways at once: **hexadecimal, binary and ASCII**. The three views stay in sync. Select or change a byte in one view and the other two show it straight away.

The byte processing is written in **x86-64 assembly (MASM)**. The window, built with C# and Avalonia, only draws what the assembly code produces.

*Computer Organization and Assembly Language: semester project (Project 9)*

![HexScope](docs/screenshot.png)

## Features

| Requirement | How HexScope does it | Assembly routine |
|---|---|---|
| Open and read any type of file | Open button, Ctrl+O, drag and drop, or a path on the command line (up to 256 MB) | |
| Show contents in hexadecimal | Hex column | `HexEncode` |
| Show contents in binary | Binary column | `BinEncode` |
| Show the matching ASCII characters | ASCII column (non-printable bytes shown as `.`) | `AsciiEncode` |
| Search for byte sequences | Search as hex (`50 4E 47`), text (`PNG`) or binary; Next, Previous, Find all | `FindBytes`, `FindBytesReverse` |
| Convert between binary, decimal and hex | Number converter (also negative numbers as two's complement) | `ParseNumber`, `FormatNumber` |
| Controlled byte editing | Read-only until **Edit mode** is turned on; edits highlighted; undo/redo; save asks first and keeps a `.bak` of the original | `ReplaceNibble`, `SetBit`, `ToggleBit`, `CountDiff` |
| **Unique feature:** synchronized views | One caret and one selection drawn in all three columns. Typing a hex digit, a bit or a character changes the same byte in every view | all of the above |

### Extras

- **Data inspector:** the bytes at the caret read as 8/16/32/64-bit signed and unsigned integers, float and double, in little- or big-endian order (`ReadValue`: `MOVSX`, `BSWAP`).
- **File type detection** from the file's signature or "magic number" (PNG, JPEG, PDF, ZIP, EXE, ELF and more).
- **CRC-32 checksum** of the file (`ComputeCrc32`).
- **Entropy**, which shows how random the data is, and a **byte-value histogram** (`ByteHistogram`, `Entropy` with the x87 FPU).
- Go to offset, copy as hex/binary/text, 4/8/16 bytes per row, Ctrl+wheel zoom, and light and dark themes.

## Running it

### Ready-made builds (no installation)

Every push to GitHub builds both versions (see [the workflow](.github/workflows/build.yml)). Download them from the **Actions** tab, under the latest run's **Artifacts**:

- **HexScope-windows-x64:** unzip and run `HexScope.exe`. `AsmCore.dll` beside it is the assembly code.
- **HexScope-linux-x64:** unzip, then run `chmod +x HexScope && ./HexScope`. `libAsmCore.so` beside it is the assembly code.

`HexScope --check` loads the assembly library, runs a few routines and prints the results without opening a window.

### From source on Windows

1. Install **Visual Studio 2022** (Community is free) with the workloads **.NET desktop development** and **Desktop development with C++**. The C++ workload provides `ml64.exe`, the MASM assembler.
2. Open `HexScope.sln` and press **F5**.

The build runs `native\build-windows.bat`, which assembles `native\asmcore.asm` with ml64 and links `AsmCore.dll`.

### From source on Linux

```bash
tools/get-uasm.sh          # once: builds UASM, a MASM-compatible assembler
./run.sh                   # builds everything and starts HexScope
```

This needs the .NET 8 SDK (`sudo apt install dotnet-sdk-8.0` on Ubuntu), plus `git`, `make` and `gcc`.

## Tests

```bash
tests/native/run-tests.sh        # assembly routines vs. C reference code (20,000+ checks)
dotnet test HexScope.sln         # C# logic, interop and UI tests
```

See [docs/TESTING.md](docs/TESTING.md).

## Project layout

```
native/asmcore.asm         the assembly backend (all 16 routines)
native/asmcore.def         list of functions exported by AsmCore.dll
native/build-windows.bat   ml64 + link  -> AsmCore.dll
native/build-linux.sh      UASM + gcc   -> libAsmCore.so
src/HexScope/              the GUI (C#, Avalonia)
  Native/AsmCore.cs          calls into the assembly library
  Core/                      document, editing, search, number conversion, file types
  Controls/HexView.cs        the synchronized Hex/Binary/ASCII view
tests/native/              C tests for the assembly routines
tests/HexScope.Tests/      C# and UI tests
docs/                      architecture, testing, viva notes
samples/                   small files to try
```

## Documentation

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): how the parts fit together and how C# calls the assembly code
- [docs/TESTING.md](docs/TESTING.md): what is tested and how
- [docs/VIVA_NOTES.md](docs/VIVA_NOTES.md): every assembly routine explained, with likely questions

## Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+O / Ctrl+S / Ctrl+Shift+S | Open / Save / Save as |
| Ctrl+E | Turn Edit mode on or off |
| Ctrl+Z / Ctrl+Y | Undo / Redo |
| Ctrl+F, Enter, F3, Shift+F3 | Search, next match, previous match |
| Ctrl+G | Go to offset |
| Tab / Shift+Tab | Switch between the Hex, Binary and ASCII columns |
| Arrows, PageUp/Down, Home/End | Move (add Shift to select) |
| Ctrl+A / Ctrl+C | Select all / copy in the active column's format |
| Double-click a bit | Flip it (in Edit mode) |
| Ctrl+mouse wheel | Zoom |
