;==============================================================================
;  asmcore.asm  -  HexScope assembly backend
;
;  x86-64, MASM syntax.  One source file, two builds:
;    Windows : ml64  ->  AsmCore.dll      (see build-windows.bat)
;    Linux   : UASM  ->  libAsmCore.so    (see build-linux.sh, defines LINUX)
;
;  Every routine is written for the Windows x64 calling convention:
;      argument 1 = RCX, 2 = RDX, 3 = R8, 4 = R9, integer result in RAX,
;      double result in XMM0.
;      RAX RCX RDX R8 R9 R10 R11 may be changed freely ("volatile").
;      RBX RSI RDI RBP R12-R15 must be saved and restored if we use them.
;
;  Linux passes arguments in RDI, RSI, RDX, RCX instead. The ARGS4 macro below
;  moves them into the Windows registers at the start of each routine, so the
;  body of every routine is the same on both systems. No routine takes more
;  than 4 arguments, so this one macro is all that is needed.
;
;  Routines that push registers or move RSP are declared PROC FRAME, with
;  .pushreg / .allocstack / .endprolog, so Windows can unwind the stack if an
;  exception happens inside them.
;==============================================================================

OPTION CASEMAP:NONE

;------------------------------------------------------------------------------
;  Calling-convention bridge
;------------------------------------------------------------------------------
IFDEF LINUX
ARGS4 MACRO                     ; System V (Linux)  ->  Windows x64 layout
    mov     r8, rdx             ; arg 3
    mov     r9, rcx             ; arg 4
    mov     rcx, rdi            ; arg 1
    mov     rdx, rsi            ; arg 2
ENDM
ELSE
ARGS4 MACRO                     ; Windows: arguments are already in place
ENDM
ENDIF

;------------------------------------------------------------------------------
;  DIGIT_VALUE reg8, bad
;  Turns the ASCII character in an 8-bit register into its value 0..15:
;  '0'-'9' -> 0-9, 'A'-'F' / 'a'-'f' -> 10-15. Jumps to `bad` for anything else.
;------------------------------------------------------------------------------
DIGIT_VALUE MACRO reg, bad
    LOCAL   letter, done
    cmp     reg, '0'
    jb      bad
    cmp     reg, '9'
    ja      letter
    sub     reg, '0'            ; '0'..'9'  ->  0..9
    jmp     done
letter:
    or      reg, 20h            ; force lower case: 'A' (41h) -> 'a' (61h)
    cmp     reg, 'a'
    jb      bad
    cmp     reg, 'f'
    ja      bad
    sub     reg, 'a' - 10       ; 'a'..'f'  ->  10..15
done:
ENDM

ASMCORE_VERSION EQU 0100h       ; version 1.0

;==============================================================================
.const
HexDigits   db  "0123456789ABCDEF"

;==============================================================================
.code

;------------------------------------------------------------------------------
;  int64 AsmCoreVersion(void)
;  Lets the GUI check at start-up that the assembly library loaded.
;------------------------------------------------------------------------------
AsmCoreVersion PROC
    mov     eax, ASMCORE_VERSION
    ret
AsmCoreVersion ENDP

;------------------------------------------------------------------------------
;  int64 HexEncode(const byte* src, int64 len, char* dst, int64 sep)
;  Writes every byte as two hex characters: 4Fh -> "4F".
;  If sep is not 0 it is written between bytes: "4F 3A 00".
;  Returns the number of characters written.
;
;  A byte has two nibbles (4 bits each). Each nibble (0..15) is used as an
;  index into the HexDigits table to get its character.
;------------------------------------------------------------------------------
HexEncode PROC
    ARGS4
    lea     r10, HexDigits          ; r10 -> "0123456789ABCDEF"
    mov     rax, r8                 ; rax = write pointer (r8 keeps the start)
    test    rdx, rdx
    jz      done
next_byte:
    movzx   r11d, byte ptr [rcx]    ; r11 = current byte, e.g. 4Fh
    shr     r11d, 4                 ; high nibble: 4Fh >> 4 = 4
    mov     r11b, [r10 + r11]       ; look up its character '4'
    mov     [rax], r11b
    movzx   r11d, byte ptr [rcx]
    and     r11d, 0Fh               ; low nibble: 4Fh AND 0Fh = 0Fh
    mov     r11b, [r10 + r11]       ; look up its character 'F'
    mov     [rax + 1], r11b
    add     rax, 2
    inc     rcx                     ; next source byte
    dec     rdx
    jz      done
    test    r9, r9                  ; separator wanted?
    jz      next_byte
    mov     [rax], r9b
    inc     rax
    jmp     next_byte
done:
    sub     rax, r8                 ; characters written = end - start
    ret
HexEncode ENDP

;------------------------------------------------------------------------------
;  int64 BinEncode(const byte* src, int64 len, char* dst, int64 sep)
;  Writes every byte as eight '0'/'1' characters, most significant bit first:
;  4Fh -> "01001111". Optional separator between bytes, as in HexEncode.
;  Returns the number of characters written.
;
;  SHL moves the top bit of the byte into the carry flag (CF);
;  ADC then adds that carry to '0', giving '0' or '1'.
;------------------------------------------------------------------------------
BinEncode PROC
    ARGS4
    mov     rax, r8                 ; rax = write pointer
    test    rdx, rdx
    jz      done
next_byte:
    mov     r10b, [rcx]             ; r10b = current byte
    mov     r11d, 8                 ; 8 bits to write
next_bit:
    shl     r10b, 1                 ; top bit -> CF
    mov     byte ptr [rax], '0'     ; (MOV does not change flags)
    adc     byte ptr [rax], 0       ; '0' + CF  ->  '0' or '1'
    inc     rax
    dec     r11d
    jnz     next_bit
    inc     rcx
    dec     rdx
    jz      done
    test    r9, r9
    jz      next_byte
    mov     [rax], r9b
    inc     rax
    jmp     next_byte
done:
    sub     rax, r8
    ret
BinEncode ENDP

;------------------------------------------------------------------------------
;  int64 AsciiEncode(const byte* src, int64 len, char* dst)
;  Copies printable characters (20h..7Eh) and replaces every other byte
;  with '.'. Returns len.
;------------------------------------------------------------------------------
AsciiEncode PROC
    ARGS4
    mov     rax, rdx                ; result = len
    test    rdx, rdx
    jz      done
next_byte:
    mov     r10b, [rcx]
    cmp     r10b, 20h               ; below space? (control character)
    jb      not_printable
    cmp     r10b, 7Eh               ; above '~'?
    jbe     store
not_printable:
    mov     r10b, '.'
store:
    mov     [r8], r10b
    inc     rcx
    inc     r8
    dec     rdx
    jnz     next_byte
done:
    ret
AsciiEncode ENDP

;------------------------------------------------------------------------------
;  int64 FindBytes(const byte* hay, int64 hayLen, const byte* pat, int64 patLen)
;  Returns the index of the FIRST place pat occurs in hay, or -1.
;
;  For each start position: check the first byte, and only if it matches
;  compare the whole pattern with REPE CMPSB (compare byte [RSI] with byte
;  [RDI], advance both, repeat while equal and RCX > 0).
;------------------------------------------------------------------------------
FindBytes PROC FRAME
    push    rsi
    .pushreg rsi
    push    rdi
    .pushreg rdi
    .endprolog
    ARGS4
    mov     r10, rcx                ; r10 = haystack start
    test    r9, r9                  ; empty pattern -> not found
    jz      not_found
    cmp     r9, rdx                 ; pattern longer than haystack?
    ja      not_found
    sub     rdx, r9                 ; rdx = last possible start index
    xor     r11, r11                ; r11 = i = 0
    mov     al, [r8]                ; al  = first pattern byte
scan:
    cmp     [r10 + r11], al         ; quick check of the first byte
    jne     advance
    lea     rsi, [r10 + r11]        ; rsi -> hay[i]
    mov     rdi, r8                 ; rdi -> pattern
    mov     rcx, r9                 ; rcx = bytes to compare
    repe    cmpsb
    je      found                   ; ZF = 1: every byte was equal
advance:
    inc     r11
    cmp     r11, rdx
    jbe     scan
not_found:
    mov     rax, -1
    jmp     finish
found:
    mov     rax, r11
finish:
    pop     rdi
    pop     rsi
    ret
FindBytes ENDP

;------------------------------------------------------------------------------
;  int64 FindBytesReverse(const byte* hay, int64 hayLen,
;                         const byte* pat, int64 patLen)
;  Same as FindBytes but returns the LAST place pat occurs, or -1.
;  Scans backwards; SUB sets the carry flag when i goes below 0, which ends
;  the loop.
;------------------------------------------------------------------------------
FindBytesReverse PROC FRAME
    push    rsi
    .pushreg rsi
    push    rdi
    .pushreg rdi
    .endprolog
    ARGS4
    mov     r10, rcx
    test    r9, r9
    jz      not_found
    cmp     r9, rdx
    ja      not_found
    mov     r11, rdx
    sub     r11, r9                 ; r11 = i = last possible start index
    mov     al, [r8]
scan:
    cmp     [r10 + r11], al
    jne     back
    lea     rsi, [r10 + r11]
    mov     rdi, r8
    mov     rcx, r9
    repe    cmpsb
    je      found
back:
    sub     r11, 1                  ; i = i - 1, CF = 1 if i was 0
    jnc     scan
not_found:
    mov     rax, -1
    jmp     finish
found:
    mov     rax, r11
finish:
    pop     rdi
    pop     rsi
    ret
FindBytesReverse ENDP

;------------------------------------------------------------------------------
;  int64 ParseNumber(const char* text, int64 len, int64 base, uint64* out)
;  Reads an unsigned number written in any base from 2 to 16.
;  Spaces and '_' are skipped, so "1111 0000" and "FF_FF" are fine.
;  Returns  1 = ok (*out = value)
;           0 = invalid (bad digit, bad base, or no digits)
;          -1 = overflow (does not fit in 64 bits)
;
;  value = value * base + digit, for every digit.
;  MUL puts the 128-bit product in RDX:RAX and sets CF if RDX is not zero,
;  i.e. if the result no longer fits in 64 bits.
;------------------------------------------------------------------------------
ParseNumber PROC FRAME
    push    rbx
    .pushreg rbx
    .endprolog
    ARGS4
    mov     r10, rdx                ; r10 = characters left (MUL uses RDX)
    xor     eax, eax                ; rax = value = 0
    xor     ebx, ebx                ; rbx = digits seen = 0
    cmp     r8, 2                   ; base must be 2..16
    jb      invalid
    cmp     r8, 16
    ja      invalid
    test    r10, r10
    jz      check_digits
next_char:
    movzx   r11d, byte ptr [rcx]
    cmp     r11b, ' '               ; skip separators
    je      skip
    cmp     r11b, '_'
    je      skip
    DIGIT_VALUE r11b, invalid       ; r11 = digit value 0..15
    cmp     r11, r8                 ; digit must be smaller than the base
    jae     invalid
    mul     r8                      ; rdx:rax = value * base
    jc      overflow                ; CF = 1: result needs more than 64 bits
    add     rax, r11                ; value = value + digit
    jc      overflow                ; carry out of bit 63
    inc     rbx
skip:
    inc     rcx
    dec     r10
    jnz     next_char
check_digits:
    test    rbx, rbx                ; at least one digit?
    jz      invalid
    mov     [r9], rax               ; *out = value
    mov     eax, 1
    jmp     finish
invalid:
    xor     eax, eax
    jmp     finish
overflow:
    mov     rax, -1
finish:
    pop     rbx
    ret
ParseNumber ENDP

;------------------------------------------------------------------------------
;  int64 FormatNumber(uint64 value, int64 base, char* dst, int64 minDigits)
;  Writes value in the given base (2..16), padded with leading zeros to at
;  least minDigits. Returns the number of characters (0 if base is invalid).
;  dst must have room for max(64, minDigits) characters.
;
;  Repeated DIV by the base gives the digits from last to first
;  (remainder = next digit), so they are written backwards and the string is
;  reversed at the end with two pointers that meet in the middle.
;------------------------------------------------------------------------------
FormatNumber PROC
    ARGS4
    mov     rax, rcx                ; rax = value (DIV divides RDX:RAX)
    mov     r10, rdx                ; r10 = base
    lea     rcx, HexDigits          ; rcx -> digit characters
    mov     r11, r8                 ; r11 = write pointer, r8 = start
    cmp     r10, 2
    jb      bad_base
    cmp     r10, 16
    ja      bad_base
next_digit:
    xor     edx, edx                ; rdx:rax = 0:value
    div     r10                     ; rax = value / base, rdx = value MOD base
    mov     dl, [rcx + rdx]         ; digit -> character
    mov     [r11], dl
    inc     r11
    dec     r9                      ; one less digit needed for the padding
    test    rax, rax
    jnz     next_digit
pad:
    test    r9, r9                  ; more leading zeros needed?
    jle     reverse
    mov     byte ptr [r11], '0'
    inc     r11
    dec     r9
    jmp     pad
reverse:
    mov     rax, r11
    sub     rax, r8                 ; result = length
    dec     r11                     ; r11 -> last character
swap:
    cmp     r8, r11                 ; pointers met?
    jae     done
    mov     dl, [r8]                ; swap the two characters
    mov     cl, [r11]
    mov     [r8], cl
    mov     [r11], dl
    inc     r8
    dec     r11
    jmp     swap
done:
    ret
bad_base:
    xor     eax, eax
    ret
FormatNumber ENDP

;------------------------------------------------------------------------------
;  int64 ReadValue(const byte* p, int64 size, int64 flags)
;  Reads a 1, 2, 4 or 8 byte integer from memory.
;    flags bit 0 (1) = signed      -> sign-extend with MOVSX / MOVSXD
;    flags bit 1 (2) = big-endian  -> reverse byte order with XCHG / BSWAP
;  x86 is little-endian: the lowest byte is stored first. Big-endian values
;  (network data, many file formats) store the highest byte first.
;  Returns the value as a 64-bit integer (0 for an unsupported size).
;------------------------------------------------------------------------------
ReadValue PROC
    ARGS4
    cmp     rdx, 1
    je      size1
    cmp     rdx, 2
    je      size2
    cmp     rdx, 4
    je      size4
    cmp     rdx, 8
    je      size8
    xor     eax, eax
    ret
size1:
    movzx   eax, byte ptr [rcx]     ; unsigned: 0..255
    test    r8, 1
    jz      done
    movsx   rax, byte ptr [rcx]     ; signed:  -128..127
    ret
size2:
    movzx   eax, word ptr [rcx]
    test    r8, 2
    jz      size2_order_ok
    xchg    al, ah                  ; swap the two bytes
size2_order_ok:
    test    r8, 1
    jz      done
    movsx   rax, ax
    ret
size4:
    mov     eax, dword ptr [rcx]    ; writing EAX clears the top half of RAX
    test    r8, 2
    jz      size4_order_ok
    bswap   eax                     ; reverse 4 bytes
size4_order_ok:
    test    r8, 1
    jz      done
    movsxd  rax, eax
    ret
size8:
    mov     rax, qword ptr [rcx]
    test    r8, 2
    jz      done
    bswap   rax                     ; reverse 8 bytes
done:
    ret
ReadValue ENDP

;------------------------------------------------------------------------------
;  uint32 ComputeCrc32(const byte* p, int64 len, uint32 crc)
;  Standard CRC-32 (the one used by ZIP and PNG). Pass crc = 0 to start;
;  pass the previous result to continue over more data.
;
;  Bit by bit: shift the CRC right; if the bit that fell out (CF) was 1,
;  XOR with the polynomial EDB88320h.
;------------------------------------------------------------------------------
ComputeCrc32 PROC
    ARGS4
    mov     eax, r8d
    not     eax                     ; CRC-32 starts from all ones
    test    rdx, rdx
    jz      finish
next_byte:
    xor     al, [rcx]               ; mix the next byte into the low 8 bits
    mov     r9d, 8
next_bit:
    shr     eax, 1                  ; lowest bit -> CF
    jnc     no_xor
    xor     eax, 0EDB88320h         ; CRC-32 polynomial (bit-reversed)
no_xor:
    dec     r9d
    jnz     next_bit
    inc     rcx
    dec     rdx
    jnz     next_byte
finish:
    not     eax                     ; final inversion
    ret
ComputeCrc32 ENDP

;------------------------------------------------------------------------------
;  void ByteHistogram(const byte* p, int64 len, uint64 counts[256])
;  counts[b] = how many times byte value b occurs.
;  REP STOSQ clears the table first (stores RAX into [RDI], 256 times).
;------------------------------------------------------------------------------
ByteHistogram PROC FRAME
    push    rdi
    .pushreg rdi
    .endprolog
    ARGS4
    mov     r10, rcx                ; r10 -> data
    mov     rdi, r8                 ; rdi -> counts
    mov     ecx, 256
    xor     eax, eax
    rep     stosq                   ; counts[0..255] = 0
    test    rdx, rdx
    jz      finish
count:
    movzx   eax, byte ptr [r10]     ; byte value = table index
    inc     qword ptr [r8 + rax*8]  ; counts[value]++
    inc     r10
    dec     rdx
    jnz     count
finish:
    pop     rdi
    ret
ByteHistogram ENDP

;------------------------------------------------------------------------------
;  double Entropy(const uint64 counts[256], uint64 total)
;  Shannon entropy in bits per byte, 0.0 .. 8.0:
;      H = log2(N) - (1/N) * SUM( c * log2(c) )     over every count c > 0
;  ~0 = one value repeated, ~4-5 = text, ~8 = compressed or encrypted data.
;
;  Uses the x87 floating-point unit. FYL2X computes ST(1) * log2(ST(0)).
;  The result goes back through memory into XMM0, where both Windows and
;  Linux expect a double return value.
;------------------------------------------------------------------------------
Entropy PROC FRAME
    sub     rsp, 16                 ; 16 bytes of local space at [rsp]
    .allocstack 16
    .endprolog
    ARGS4
    xorps   xmm0, xmm0              ; result 0.0 if total is 0
    test    rdx, rdx
    jz      finish
    fldz                            ; ST0 = sum = 0
    mov     r8d, 256
next_count:
    mov     rax, [rcx]
    test    rax, rax
    jz      skip                    ; log2(0) is undefined: skip zeros
    mov     [rsp], rax
    fild    qword ptr [rsp]         ; ST0 = c        ST1 = sum
    fld     st(0)                   ; ST0 = c        ST1 = c       ST2 = sum
    fyl2x                           ; ST0 = c*log2(c)              ST1 = sum
    faddp   st(1), st               ; ST0 = sum + c*log2(c)
skip:
    add     rcx, 8
    dec     r8d
    jnz     next_count
    mov     [rsp], rdx
    fild    qword ptr [rsp]         ; ST0 = N        ST1 = sum
    fdiv    st(1), st               ; ST0 = N        ST1 = sum/N
    fld1                            ; ST0 = 1        ST1 = N       ST2 = sum/N
    fxch    st(1)                   ; ST0 = N        ST1 = 1       ST2 = sum/N
    fyl2x                           ; ST0 = log2(N)  ST1 = sum/N
    fsubrp  st(1), st               ; ST0 = log2(N) - sum/N
    fstp    qword ptr [rsp]         ; store and pop: FPU stack is empty again
    movsd   xmm0, qword ptr [rsp]
finish:
    add     rsp, 16
    ret
Entropy ENDP

;------------------------------------------------------------------------------
;  int64 ToggleBit(byte* p, int64 bitIndex)
;  Flips one bit. bitIndex = byteOffset * 8 + bit (bit 0 = lowest).
;  BTC = "bit test and complement": CF = old bit, then the bit is flipped.
;  Returns the new bit value (0 or 1).
;------------------------------------------------------------------------------
ToggleBit PROC
    ARGS4
    mov     rax, rdx
    shr     rax, 3                  ; byte offset = bitIndex / 8
    and     edx, 7                  ; bit number  = bitIndex MOD 8
    movzx   r8d, byte ptr [rcx + rax]
    btc     r8d, edx                ; CF = old bit, bit flipped
    mov     [rcx + rax], r8b
    setnc   al                      ; new bit = NOT old bit
    movzx   eax, al
    ret
ToggleBit ENDP

;------------------------------------------------------------------------------
;  int64 SetBit(byte* p, int64 bitIndex, int64 value)
;  Sets one bit to 1 (BTS) or clears it to 0 (BTR), whichever value says.
;  Returns the OLD bit value, taken from CF.
;------------------------------------------------------------------------------
SetBit PROC
    ARGS4
    mov     rax, rdx
    shr     rax, 3                  ; byte offset
    and     edx, 7                  ; bit number
    movzx   r9d, byte ptr [rcx + rax]
    test    r8, r8
    jz      clear_it
    bts     r9d, edx                ; bit test and SET
    jmp     store
clear_it:
    btr     r9d, edx                ; bit test and RESET
store:
    mov     [rcx + rax], r9b        ; (MOV keeps the flags from BTS/BTR)
    setc    al                      ; old bit value
    movzx   eax, al
    ret
SetBit ENDP

;------------------------------------------------------------------------------
;  int64 ReplaceNibble(int64 value, int64 high, int64 hexChar)
;  Used when the user types a hex digit over a byte.
;  high != 0 replaces bits 7-4, high = 0 replaces bits 3-0.
;  Returns the new byte (0..255), or -1 if hexChar is not a hex digit.
;  Example: ReplaceNibble(4Fh, 1, 'A') = 0AFh
;------------------------------------------------------------------------------
ReplaceNibble PROC
    ARGS4
    mov     eax, r8d
    DIGIT_VALUE al, bad_char        ; al = new nibble 0..15
    movzx   eax, al
    movzx   ecx, cl                 ; ecx = old byte
    test    rdx, rdx
    jz      low_nibble
    shl     eax, 4                  ; move the new nibble to bits 7-4
    and     ecx, 0Fh                ; keep the old low nibble
    jmp     combine
low_nibble:
    and     ecx, 0F0h               ; keep the old high nibble
combine:
    or      eax, ecx
    ret
bad_char:
    mov     rax, -1
    ret
ReplaceNibble ENDP

;------------------------------------------------------------------------------
;  int64 CountDiff(const byte* a, const byte* b, int64 len)
;  Number of positions where a and b differ. The editor uses it to count
;  modified bytes (current data vs. the original file).
;------------------------------------------------------------------------------
CountDiff PROC
    ARGS4
    xor     eax, eax                ; count = 0
    test    r8, r8
    jz      done
next_byte:
    mov     r9b, [rcx]
    cmp     r9b, [rdx]
    je      same
    inc     rax
same:
    inc     rcx
    inc     rdx
    dec     r8
    jnz     next_byte
done:
    ret
CountDiff ENDP

END
