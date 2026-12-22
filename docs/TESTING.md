# HexScope: Testing

HexScope is tested at three levels: the assembly routines on their own, the C# code that calls them, and the user interface.

| Level | Where | What it proves | How many |
|---|---|---|---|
| 1. Assembly routines | `tests/native/test_asmcore.c` | Each routine gives exactly the same answer as a simple C version | 20,361 checks |
| 2. C# and interop | `tests/HexScope.Tests/AsmInteropTests.cs`, `CoreTests.cs` | The calls from C# reach the assembly correctly on each OS; editing, undo, saving, search parsing, number conversion and file-type detection work | 31 tests |
| 3. User interface | `tests/HexScope.Tests/HexViewTests.cs` | Typing into the real hex view (without a screen) changes the right bytes | 6 tests |

## Running the tests

```bash
# Level 1, Linux: assemble with UASM and run the C tests
tests/native/run-tests.sh

# Levels 2 and 3, Windows or Linux
dotnet test HexScope.sln
```

On Windows, level 1 runs in the GitHub workflow. It assembles with Microsoft's `ml64` and compiles the same C test file with `cl`.

### Results

```
$ tests/native/run-tests.sh
20361 checks, 0 failed

$ dotnet test HexScope.sln
Passed!  - Failed: 0, Passed: 37, Skipped: 0, Total: 37
```

The GitHub workflow ([`.github/workflows/build.yml`](../.github/workflows/build.yml)) runs every level on both **Windows** and **Linux** on each push. It then builds the ready-to-run app and runs `HexScope --check` on it, which confirms the finished program loads the assembly library.

## Level 1: assembly routines

Each test compares the assembly routine with a few lines of plain C that do the same job (the "reference"). There are two kinds of input:

**Hand-picked edge cases**, for example:
- Empty input (length 0), a pattern longer than the data, a pattern that is the whole file, a match at the first and at the last byte.
- `ParseNumber`:
  - the largest 64-bit value `18446744073709551615`, and one more (overflow on `ADD`)
  - `99999999999999999999` (overflow on `MUL`)
  - a `2` in binary, a letter in decimal, an empty string, only spaces, a minus sign
  - bases 1 and 17
- `FormatNumber`: zero, padding (`5` → `00000101`), the largest 64-bit value, and an invalid base.
- `ReadValue`: every size, signed and unsigned, little- and big-endian (`0x80` reads as 128 unsigned and −128 signed).
- `ComputeCrc32`:
  - the standard check value: CRC-32 of `"123456789"` is `CBF43926`
  - computing in two parts gives the same result as in one
- `Entropy`: one repeated byte = 0 bits, two values equally often = 1 bit, all 256 values equally often = 8 bits.
- `ToggleBit` / `SetBit`: the lowest and highest bit, a bit in the second byte, and setting a bit that is already set. They also check that neighbouring bytes are untouched.
- `ReplaceNibble`: every byte value (0–255) × every hex digit, in both nibbles; upper- and lower-case; invalid characters.
- `HexEncode` / `BinEncode` / `AsciiEncode`: all 256 byte values, with and without separators.

**Random inputs**, with a fixed seed so every run is the same:
- 3,000 random searches over a 3-letter alphabet, so matches are common and overlapping.
- 5,000 random numbers, formatted and parsed back in a random base from 2 to 16, and compared with `printf` in bases 10 and 16.
- 50 random CRCs and 100 random entropy calculations.

## Level 2: C# and interop

- **AsmInteropTests:** calls all 16 routines through the C# wrappers. These pass on Windows and Linux, which shows the calling-convention bridge (`ARGS4`) and the DLL exports are correct. They also check that the wrappers reject bad input before it reaches the assembly code, such as reading past the end or a bit index out of range.
- **HexDocumentTests:**
  - edit, undo and redo
  - a new edit clears redo
  - writing the same value records nothing
  - an invalid hex digit changes nothing
  - saving writes the file, makes `name.bak` once, and keeps the original in it on later saves
- **SearchPatternTests:** `50 4E 47`, `504e47`, `0x50, 0x4E`, text and binary patterns, plus clear errors for odd hex digits, non-hex letters and incomplete bytes.
- **NumberConverterTests:** prefixes `0x` / `0b`, binary grouping, two's complement for negative decimals (`-1` → `FFFFFFFFFFFFFFFF`), and the limits.
- **FileSignatureTests:** PNG, PDF, EXE, WAV (a signature at offset 8), plain text, unknown data and an empty file.

## Level 3: user interface

These start the real `HexView` control in Avalonia's headless mode, which draws without a screen, and send real key presses:

- In read-only mode, typing changes nothing and shows "Turn on Edit mode".
- Typing `A` then `b` in the Hex column makes the byte `AB` and moves to the next byte.
- **Tab** moves to the Binary column, and typing `1 0 1` sets bits 7, 6 and 5.
- Shift+Tab moves to the ASCII column, and typing `Hi!` writes those three bytes.
- Shift+arrow keys select a range.
- Jumping to offset 50,000 in a 100 KB file scrolls it into view.

## Manual test checklist (for the demo)

| # | Do this | Expected |
|---|---|---|
| 1 | Open `samples/sample.png` | Type "PNG image", signature `89 50 4E 47 0D 0A 1A 0A`, first row shows `.PNG....` |
| 2 | Click byte `50` in the Hex column | The same byte is outlined in Binary (`01010000`) and ASCII (`P`); inspector shows 8-bit = 80 |
| 3 | Press Tab twice, then click in ASCII | Caret moves between columns; header title of the active column lights up |
| 4 | Search hex `49 44 41 54`, Find all | 1 match (`IDAT`), highlighted in all three columns |
| 5 | Search text `HexScope`, Next | Jumps to the text inside the PNG comment |
| 6 | Turn on Edit mode, type `FF` in Hex | Byte changes in all three columns, shown in orange; status "1 byte modified"; CRC-32 changes |
| 7 | Double-click a bit in Binary | Bit flips; Hex and ASCII update |
| 8 | Ctrl+Z, Ctrl+Y | Change undone, then redone |
| 9 | Save | Confirmation; `sample.png.bak` appears next to the file |
| 10 | Converter: type `-1` in Decimal | Hex `FFFFFFFFFFFFFFFF`, Binary all ones |
| 11 | Converter: type `2` in Binary | Error "Binary uses only 0 and 1." |
| 12 | Go to `0x40` | Caret jumps to offset 64 |
| 13 | Open `samples/numbers.bin`, click offset 8, switch Little/Big-endian | 32-bit value 305419896 (`0x12345678`) in little-endian at 8, and in big-endian at 12 |
| 14 | Change bytes per row to 16, switch to the light theme | Layout and colours update |
| 15 | Close with unsaved changes | Asks Save / Don't save / Cancel |
