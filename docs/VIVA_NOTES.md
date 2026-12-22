# HexScope: Viva Notes

Notes for explaining the assembly side of HexScope. Open [`native/asmcore.asm`](../native/asmcore.asm) next to this file. Every routine there has comments matching these notes.

---

## 1. The 30-second explanation

> HexScope is a file explorer that shows any file's bytes as hex, binary and ASCII side by side, kept in sync.
> The GUI is C# (Avalonia). All the byte processing (converting to hex and binary, searching, number conversion, reading integers, bit editing, CRC-32 and entropy) is done by 16 routines I wrote in x86-64 assembly, MASM syntax.
> The assembly is built into a DLL (`AsmCore.dll`) with Microsoft's ml64 assembler, and the C# program calls those routines directly through P/Invoke.

## 2. Key ideas to be ready for

### What is a calling convention?
It is the agreement between the caller and the function about where the arguments go, where the result comes back, and which registers the function must not destroy.

**Windows x64:**
- The first 4 integer or pointer arguments go in **RCX, RDX, R8, R9**.
- The result comes back in **RAX**, or **XMM0** for a `double`.
- **Volatile** (a function may change them freely): RAX, RCX, RDX, R8–R11.
- **Non-volatile** (must be saved and restored if used): RBX, RBP, RSI, RDI, R12–R15.

**Linux (System V)** puts the arguments in RDI, RSI, RDX, RCX instead.

In my code the `ARGS4` macro copies them into the Windows registers when building for Linux. On Windows the macro is empty.

### Why `PROC FRAME`, `.pushreg`, `.endprolog`?
On 64-bit Windows, any function that pushes registers or changes RSP must describe its prologue, so Windows can unwind the stack if an exception happens inside it. The assembler turns these directives into the `.pdata` / `.xdata` tables. Five routines need it:
- `FindBytes`, `FindBytesReverse` and `ParseNumber` push registers.
- `ByteHistogram` pushes RDI.
- `Entropy` reserves 16 bytes of stack with `sub rsp, 16`.

The others only use volatile registers and never touch the stack, so they are "leaf functions" that need no unwind information.

### What is a DLL, and how does C# call it?
A DLL is a library of compiled functions that another program loads at run time. My `asmcore.def` file lists the 16 functions to **export**.

In C#, `[DllImport("AsmCore")]` declares each one. When it is first called, .NET loads `AsmCore.dll`, finds the function by name and calls it with the Windows x64 convention. Before calling, C# **pins** the byte array (`fixed`) so the garbage collector can't move it while the assembly code holds a pointer to it.

### Why does the DLL need no C runtime?
It is linked with `/NOENTRY`: there is no `DllMain` and no start-up code. The routines only use registers and the memory they are given, so nothing needs initialising.

### Little-endian vs big-endian
- x86 is **little-endian**: the lowest byte is stored first. `0x12345678` is stored as `78 56 34 12`.
- Big-endian stores `12 34 56 78`. Network protocols and many file formats (PNG lengths, for example) use big-endian.
- `BSWAP` reverses the byte order of a register.

### Two's complement
Negative numbers are stored as "invert all bits, add 1": −1 = `FF…FF` and −2 = `FF…FE`. The same bits can be read as unsigned (`MOVZX`) or signed (`MOVSX`). The data inspector shows both side by side.

### The flags I use

| Flag | Set when | Used in |
|---|---|---|
| CF (carry) | unsigned overflow, the bit shifted out, the bit tested by BT* | `BinEncode`, `ComputeCrc32`, `ParseNumber`, `ToggleBit`/`SetBit`, `FindBytesReverse` |
| ZF (zero) | the result was 0 / the values were equal | `FindBytes` (`REPE CMPSB`), every `TEST`/`CMP` |
| OF (overflow) | signed overflow (also set by `MUL` together with CF) | `ParseNumber` checks CF after `MUL` |

---

## 3. Routine by routine

### `HexEncode(src, len, dst, sep)`: bytes → `"4F 3A"`
- A byte has two **nibbles** (4 bits each, 0–15).
- The high nibble is found with `shr r11d, 4`, the low nibble with `and r11d, 0Fh`.
- Each nibble indexes the table `HexDigits db "0123456789ABCDEF"`: `mov r11b, [r10 + r11]`.
- `lea r10, HexDigits` loads the table's address. In 64-bit mode this is **RIP-relative** (relative to the instruction pointer), which is why the code works wherever the DLL is loaded.
- The separator is written between bytes, but not after the last one.
- It returns the number of characters, worked out as end pointer − start pointer.

*Q: Why a lookup table instead of `add al, '0'`?* Digits 0–9 and A–F aren't next to each other in ASCII (there are 7 characters between `'9'` and `'A'`). A table avoids the extra compare and jump.

### `BinEncode(src, len, dst, sep)`: bytes → `"01001111"`
```asm
shl   r10b, 1              ; top bit -> CF
mov   byte ptr [rax], '0'  ; MOV does not change flags
adc   byte ptr [rax], 0    ; '0' + CF = '0' or '1'
```
It does this 8 times per byte, most significant bit first.

*Q: Why can the MOV sit between SHL and ADC?* MOV never changes the flags, so CF from SHL is still there when ADC runs.

### `AsciiEncode(src, len, dst)`: bytes → printable text
- Bytes from `20h` (space) to `7Eh` (`~`) are copied; anything else becomes `'.'`.
- `JB` and `JBE` are **unsigned** comparisons, which is right for bytes 0–255.

### `FindBytes(hay, hayLen, pat, patLen)`: first match or −1
- For each start position, it first compares one byte (`cmp [r10 + r11], al`). It only checks the whole pattern when that first byte matches.
- The full check is `REPE CMPSB`: compare `[RSI]` with `[RDI]`, advance both, decrement RCX, and repeat while they're equal and RCX ≠ 0. If **ZF = 1** at the end, every byte matched.
- It uses RSI and RDI, which are non-volatile on Windows, so it pushes and pops them inside `PROC FRAME`.
- The direction flag is guaranteed clear on entry (an ABI rule), so `CMPSB` moves forward.

### `FindBytesReverse(...)`: last match or −1
- It works the same way, but scans backwards from `hayLen − patLen`.
- The loop ends with `sub r11, 1` / `jnc scan`. Subtracting 1 from 0 **borrows**, setting CF, and the loop stops. That is how it detects going below index 0 without a separate signed compare.

### `ParseNumber(text, len, base, out)`: `"FF"` → 255
- For each digit: `value = value × base + digit`.
- The `DIGIT_VALUE` macro converts `'0'–'9'` and `'A'–'F'` / `'a'–'f'` to 0–15. `or reg, 20h` lower-cases a letter, because ASCII upper and lower case differ only in bit 5.
- `mul r8` puts the 128-bit product in RDX:RAX. If RDX ≠ 0, the result doesn't fit in 64 bits, and `MUL` sets **CF**. `jc overflow` catches it.
- `add rax, r11` can overflow too, which also sets CF.
- Digits ≥ the base are rejected; spaces and `_` are skipped.
- Return value: 1 = OK, 0 = invalid, −1 = overflow.
- It uses RBX as the digit counter (non-volatile, so pushed). It needs RDX free because `MUL` overwrites it.

### `FormatNumber(value, base, dst, minDigits)`: 255 → `"FF"`
- It repeats `xor edx, edx` / `div r10`: RAX = quotient, RDX = remainder. Each remainder is the next digit, **from right to left**.
- Digits are written backwards, padded with `'0'` up to `minDigits`, and then the string is reversed with two pointers moving towards each other.
- `xor edx, edx` is needed because `DIV` divides the 128-bit RDX:RAX. Leftover junk in RDX would give a wrong answer or a divide error.

### `ReadValue(p, size, flags)`: the data inspector
| Size | Unsigned | Signed | Big-endian |
|---|---|---|---|
| 1 | `MOVZX eax, byte` | `MOVSX rax, byte` | (one byte has no order) |
| 2 | `MOVZX eax, word` | `MOVSX rax, ax` | `XCHG al, ah` |
| 4 | `MOV eax, dword`* | `MOVSXD rax, eax` | `BSWAP eax` |
| 8 | `MOV rax, qword` | (already 64-bit) | `BSWAP rax` |

\* Writing a 32-bit register clears the top 32 bits of the 64-bit register automatically, so that is the zero-extension.

*Q: What's the difference between MOVZX and MOVSX?* MOVZX fills the upper bits with 0. MOVSX copies the sign bit into them. Example: `80h` → 128 (MOVZX) or −128 (MOVSX).

### `ComputeCrc32(p, len, crc)`: checksum
- CRC-32 (the one ZIP and PNG use).
- Start with `NOT eax` (all ones). For each byte, XOR it into the low 8 bits. Then 8 times: `SHR eax, 1`, and if the bit shifted out (CF) was 1, `XOR eax, 0EDB88320h`. Finish with `NOT eax`.
- `EDB88320h` is the CRC-32 polynomial with its bits reversed.
- Passing the previous result back in continues the CRC over more data (this is tested).
- Changing any single byte changes the CRC, which is why it's a good fingerprint for detecting changes.

### `ByteHistogram(p, len, counts[256])`
- `REP STOSQ` with RAX = 0, RCX = 256 and RDI = counts clears the table: it stores RAX at `[RDI]`, advances RDI by 8 and repeats 256 times.
- Then for each byte: `movzx eax, byte ptr [r10]` / `inc qword ptr [r8 + rax*8]`. The byte's value is the index, scaled by 8 because each count is 8 bytes.

### `Entropy(counts, total)`: x87 floating point
- The formula is H = log₂(N) − (1/N) · Σ c·log₂(c).
- `FYL2X` computes ST(1) × log₂(ST(0)). Loading c twice (`FILD`, `FLD ST(0)`) gives c·log₂(c) in one instruction.
- The values go through memory (`FILD qword ptr [rsp]`) because x87 can only load integers from memory. That's why the routine reserves 16 bytes of stack.
- The result is stored with `FSTP` and moved into **XMM0**, where Windows and Linux both expect a `double` result. The x87 stack is left empty, as the ABI requires.
- 0 = the same byte repeated, about 4.5 = English text, about 8 = compressed or encrypted data.

### `ToggleBit` / `SetBit`: editing in the Binary column
- The bit index = byte offset × 8 + bit number. `SHR rax, 3` divides by 8 to get the byte, and `AND edx, 7` gives the bit inside it.
- `BTC` (bit test and complement) copies the old bit into CF and then flips it.
- `BTS` sets the bit and `BTR` clears it, each copying the old bit into CF first.
- `SETC` / `SETNC` turn CF into a 0 or 1 return value.
- Only the one byte is read and written. A 64-bit `BTC` directly on memory could touch up to 7 bytes past the end of the file's buffer.

### `ReplaceNibble(value, high, char)`: typing a hex digit
- The digit is converted with `DIGIT_VALUE`.
- For the high nibble: `SHL eax, 4`, keep the old low nibble with `AND ecx, 0Fh`, then `OR`.
- For the low nibble: keep the old high nibble with `AND ecx, 0F0h`, then `OR`.
- Example: `4Fh` with high = `'A'` → `AFh`.

### `CountDiff(a, b, len)`
A simple compare loop that counts the positions where the current bytes differ from the original file. It drives "N bytes modified".

---

## 4. Likely questions

**Why is the GUI not in assembly?**
The brief allows another language for the GUI. Assembly does the "meaningful backend" work: every byte shown on screen was formatted by my assembly code.

**How do you know the assembly is correct?**
Every routine is compared against a simple C version on edge cases and thousands of random inputs: 20,361 checks, all passing. They run on Windows (ml64) and Linux in GitHub Actions on every push. See `docs/TESTING.md`.

**What happens if C# passes a bad pointer or length?**
The assembly routines don't check, just like C's `memcpy`. The C# wrappers in `Native/AsmCore.cs` check every length and index before calling. For example, `ReadValue` refuses to read past the end of the file.

**Why does it also run on Linux?**
The same `.asm` file is assembled with UASM, a MASM-compatible assembler, using `-DLINUX`. That turns on the `ARGS4` macro. It shows the code depends on the calling convention, not on the operating system.

**Why x87 instead of SSE for entropy?**
x87 has `FYL2X`, a logarithm in hardware. SSE has no log instruction, so I would have to write one.

**What is RIP-relative addressing?**
In 64-bit mode, `lea r10, HexDigits` is encoded as "the address of this instruction + a fixed offset". The DLL can be loaded at any address without fixing up the code.

**What is the shadow space?**
On Windows the caller reserves 32 bytes above the return address for the callee to save RCX–R9. My routines don't call other functions, so they don't need it, and `Entropy` uses its own 16 bytes from `sub rsp, 16` instead.

**Why does `FindBytes` check the first byte before `REPE CMPSB`?**
Most positions fail on the first byte. Checking that first avoids setting up RSI, RDI and RCX for a full compare at every position.

**What does "synchronized views" mean in your code?**
There is one caret offset and one selection range. All three columns are drawn from them every frame, so they can't disagree. An edit in any column changes the single byte array, and all three columns are drawn again from it.

**How is editing "controlled"?**
- It is read-only by default.
- Bytes can be overwritten only, never inserted or deleted, so the file size stays the same.
- Changes are highlighted, and there is undo/redo.
- Saving asks first, and the original is kept as `.bak`.

---

## 5. Demo script (about 5 minutes)

1. Run `HexScope --check` in a terminal. It proves the assembly DLL loads and works.
2. Open `samples/sample.png`:
   - Point out "PNG image", found from the signature bytes `89 50 4E 47`.
   - Show the CRC-32, the entropy (high, because PNG data is compressed) and the histogram.
3. Click a byte, and show it outlined in Hex, Binary and ASCII at once. Press Tab to move between the columns.
4. Search `IDAT` as text, then `49 44 41 54` as hex: the same match.
5. Open `samples/numbers.bin`:
   - Click offset 8: 32-bit = 305419896 = `0x12345678` stored as `78 56 34 12` (little-endian).
   - At offset 12 the same number is stored big-endian. Switch the inspector to Big-endian to read it.
6. Converter: `255` → `FF` → `1111 1111`; `-1` → `FFFFFFFFFFFFFFFF` (two's complement).
7. Turn on Edit mode:
   - Type a hex digit: all three views change, and the byte turns orange.
   - Double-click a bit to flip it.
   - Show undo (Ctrl+Z) and redo.
   - Save, and show the confirmation and the `.bak` file.
8. Open `native/asmcore.asm` and walk through one routine, for example `BinEncode` (`SHL` and `ADC`).
