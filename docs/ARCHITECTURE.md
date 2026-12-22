# HexScope: Architecture

## Overview

HexScope has two layers in one desktop program:

```
┌───────────────────────────────────────────────────────────────┐
│  GUI layer: C# with Avalonia (src/HexScope)                    │
│                                                               │
│  MainWindow        toolbar, side panel, status bar            │
│  HexView           the synchronized Hex / Binary / ASCII view │
│  HistogramView     byte-value chart                           │
│  Core/             HexDocument (bytes, undo/redo, save),      │
│                    SearchPattern, NumberConverter,            │
│                    FileSignatures                             │
│  Native/AsmCore.cs the bridge: checks arguments, pins memory, │
│                    calls the assembly routines                │
└──────────────────────────────┬────────────────────────────────┘
                               │  P/Invoke: a direct function call into
                               │  a native library, passing pointers
┌──────────────────────────────▼────────────────────────────────┐
│  Backend layer: x86-64 assembly, MASM syntax                  │
│  native/asmcore.asm                                           │
│                                                               │
│  Windows: AsmCore.dll     (assembled by Microsoft ml64)       │
│  Linux:   libAsmCore.so   (assembled by UASM)                 │
└───────────────────────────────────────────────────────────────┘
```

- **The C# side** handles what an operating system has to do: windows, the mouse and keyboard, file dialogs, and reading and writing files.
- **The assembly side** does all the work on the bytes. Every time a row is drawn, a search runs, a number is converted, a byte is edited, or a checksum is calculated, assembly code is running.

There is no server and no network. The GUI calls the assembly routines the same way it would call an ordinary function.

## The assembly backend

All 16 routines are in [`native/asmcore.asm`](../native/asmcore.asm).

| Routine | Used for | Key instructions |
|---|---|---|
| `HexEncode` | Hex column, copy as hex, offsets in headers | `SHR`, `AND`, table lookup |
| `BinEncode` | Binary column, inspector, copy as binary | `SHL` into CF, `ADC` |
| `AsciiEncode` | ASCII column | `CMP`, `JB`/`JBE` |
| `FindBytes` | Search next, find all, file-type detection | `REPE CMPSB` |
| `FindBytesReverse` | Search previous | `REPE CMPSB`, `SUB`/`JNC` loop |
| `ParseNumber` | Converter, go to offset, hex/binary search patterns | `MUL` with overflow check (CF) |
| `FormatNumber` | Converter, offsets, CRC display | `DIV`, string reversal |
| `ReadValue` | Data inspector, "load value from selection" | `MOVSX`, `MOVSXD`, `BSWAP`, `XCHG` |
| `ComputeCrc32` | File checksum | `SHR`, `JNC`, `XOR` |
| `ByteHistogram` | Byte chart and entropy | `REP STOSQ`, indexed `INC` |
| `Entropy` | "How random" measure | x87 FPU: `FILD`, `FYL2X`, `FADDP` |
| `ToggleBit` | Double-click or Space in the Binary column | `BTC` |
| `SetBit` | Typing 0/1 in the Binary column | `BTS`, `BTR` |
| `ReplaceNibble` | Typing a hex digit | `SHL`, `AND`, `OR` |
| `CountDiff` | "N bytes modified" | `CMP` loop |
| `AsmCoreVersion` | Start-up check that the library loaded | |

### One source file, two operating systems

Windows and Linux pass function arguments in different registers:

| Argument | Windows x64 | Linux (System V) |
|---|---|---|
| 1st | RCX | RDI |
| 2nd | RDX | RSI |
| 3rd | R8 | RDX |
| 4th | R9 | RCX |
| integer result | RAX | RAX |
| `double` result | XMM0 | XMM0 |

Every routine is written for the Windows convention. On Linux the build defines `LINUX`, which turns the `ARGS4` macro at the top of each routine into four `MOV` instructions that copy the arguments into the Windows registers. The rest of each routine is identical on both systems. No routine takes more than four arguments, so this one macro is enough.

Register-saving rules follow Windows, which is the stricter of the two:
- RAX, RCX, RDX and R8–R11 can be changed freely.
- RBX, RSI and RDI are pushed and popped when used.
- Routines that push registers or move RSP are declared `PROC FRAME` with `.pushreg`, `.allocstack` and `.endprolog`, so Windows can unwind the stack through them.

### Build

| | Windows | Linux |
|---|---|---|
| Assembler | `ml64` (Visual Studio) | UASM (MASM-compatible) |
| Command | `native\build-windows.bat` | `native/build-linux.sh` |
| Linking | `link /DLL /NOENTRY /DEF:asmcore.def` | `gcc -shared -nostdlib` |
| Output | `native\build\AsmCore.dll` | `native/build/libAsmCore.so` |

The C# project file runs the right script automatically before compiling, but only when `asmcore.asm` has changed. It then copies the library next to the program. The library needs no C runtime (`/NOENTRY`, `-nostdlib`): it is pure assembly.

## How C# calls the assembly code

[`Native/AsmCore.cs`](../src/HexScope/Native/AsmCore.cs) has two parts:

1. `AsmCoreNative`: one `[DllImport("AsmCore")]` declaration per routine. .NET finds `AsmCore.dll` or `libAsmCore.so`, and uses the platform's calling convention for the call.
2. `Asm`: safe wrappers. The assembly code trusts its inputs, so each wrapper first checks lengths and indexes. It then pins the C# array with `fixed`, so the garbage collector can't move it during the call, and passes a pointer.

```csharp
public static long Find(ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
{
    if (pattern.IsEmpty || pattern.Length > data.Length) return -1;   // check
    fixed (byte* h = data)                                            // pin
    fixed (byte* p = pattern)
        return AsmCoreNative.FindBytes(h, data.Length, p, pattern.Length);   // call
}
```

## Example: what happens when you type "A" in the Hex column

1. Avalonia sends a `TextInput` event to `HexView`.
2. `HexView` checks Edit mode is on, then calls `HexDocument.TypeHexDigit(offset, highNibble, 'A')`.
3. `HexDocument` calls `Asm.ReplaceNibble(oldByte, high, 'A')`, which runs the assembly routine:
   - `DIGIT_VALUE` turns `'A'` into 10.
   - `SHL` moves it to the high nibble.
   - `AND` keeps the old low nibble.
   - `OR` combines the two.
4. `HexDocument` stores the new byte, pushes `(offset, old, new)` onto the undo stack, and raises `ByteChanged`.
5. `HexView` redraws. Each visible row goes through `HexEncode`, `BinEncode` and `AsciiEncode` again, so the new value appears in all three columns. `IsModified` makes it highlighted.
6. `MainWindow` updates the status bar ("1 byte modified", using `CountDiff`) and the data inspector (using `ReadValue`). After a 0.4 s pause it recalculates CRC-32, the histogram and entropy in the background, and refreshes the search highlights.

## Synchronized views (the unique feature)

There is one caret and one selection, both stored as byte offsets. There is not a separate copy for each column. Every frame:

- Selection, search matches and modified bytes are filled in **all three** columns at the same byte positions.
- The caret's byte is outlined in all three columns. Inside the active column it also marks the exact nibble, bit or character that typing will change.
- The column header lights up the caret's byte number and the active column's title.

Because every column is drawn from the same bytes and the same selection, the views can never disagree.

## Performance

- Only the rows on screen are drawn, so a 256 MB file draws as fast as a 1 KB one.
- CRC-32, histogram and entropy run on a background thread. A newer run cancels an older one's result.
- Search, CRC and counting are single passes over the bytes in assembly.

## Safety of editing ("controlled byte editing")

- Files open **read-only**. Editing needs the Edit mode switch (Ctrl+E).
- Bytes can only be overwritten, never inserted or deleted, so the file size and the offset of every structure stay the same.
- Changed bytes are highlighted until saved. Undo and redo work byte by byte.
- Saving asks for confirmation, and the first save of a file keeps the original as `name.bak`.
- Nothing is written to disk until you save.
