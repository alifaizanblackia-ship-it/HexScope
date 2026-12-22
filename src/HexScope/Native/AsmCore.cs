using System.Runtime.InteropServices;
using System.Text;

namespace HexScope.Native;

/// <summary>
/// Direct calls into the assembly library (native/asmcore.asm).
/// .NET loads "AsmCore" as AsmCore.dll on Windows and libAsmCore.so on Linux,
/// and uses each system's own calling convention for the call.
/// These take raw pointers and do no checks: use <see cref="Asm"/> instead.
/// </summary>
internal static unsafe class AsmCoreNative
{
    private const string Lib = "AsmCore";

    [DllImport(Lib)] public static extern long AsmCoreVersion();
    [DllImport(Lib)] public static extern long HexEncode(byte* src, long len, byte* dst, long sep);
    [DllImport(Lib)] public static extern long BinEncode(byte* src, long len, byte* dst, long sep);
    [DllImport(Lib)] public static extern long AsciiEncode(byte* src, long len, byte* dst);
    [DllImport(Lib)] public static extern long FindBytes(byte* hay, long hayLen, byte* pat, long patLen);
    [DllImport(Lib)] public static extern long FindBytesReverse(byte* hay, long hayLen, byte* pat, long patLen);
    [DllImport(Lib)] public static extern long ParseNumber(byte* text, long len, long numberBase, ulong* result);
    [DllImport(Lib)] public static extern long FormatNumber(ulong value, long numberBase, byte* dst, long minDigits);
    [DllImport(Lib)] public static extern long ReadValue(byte* p, long size, long flags);
    [DllImport(Lib)] public static extern uint ComputeCrc32(byte* p, long len, uint crc);
    [DllImport(Lib)] public static extern void ByteHistogram(byte* p, long len, ulong* counts);
    [DllImport(Lib)] public static extern double Entropy(ulong* counts, ulong total);
    [DllImport(Lib)] public static extern long ToggleBit(byte* p, long bitIndex);
    [DllImport(Lib)] public static extern long SetBit(byte* p, long bitIndex, long value);
    [DllImport(Lib)] public static extern long ReplaceNibble(long value, long high, long hexChar);
    [DllImport(Lib)] public static extern long CountDiff(byte* a, byte* b, long len);
}

public enum ParseResult { Invalid = 0, Ok = 1, Overflow = -1 }

/// <summary>
/// Safe wrappers around the assembly routines: they check every length and
/// index first, then pin the arrays and pass pointers to the assembly code.
/// </summary>
public static unsafe class Asm
{
    /// <summary>Version reported by the assembly library (0x0100 = 1.0).</summary>
    public static long Version => AsmCoreNative.AsmCoreVersion();

    /// <summary>Returns null if the library loads, or the error message if it doesn't.</summary>
    public static string? CheckLoaded()
    {
        try
        {
            return Version == 0x0100 ? null : $"Unexpected AsmCore version {Version:X}.";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return ex.Message;
        }
    }

    /// <summary>"4F 3A 00" (sep = ' ') or "4F3A00" (sep = '\0').</summary>
    public static string ToHex(ReadOnlySpan<byte> data, char separator = ' ')
    {
        if (data.IsEmpty) return "";
        var buffer = new byte[data.Length * 3];
        fixed (byte* src = data)
        fixed (byte* dst = buffer)
        {
            long n = AsmCoreNative.HexEncode(src, data.Length, dst, separator);
            return Encoding.ASCII.GetString(buffer, 0, (int)n);
        }
    }

    /// <summary>"01001111 00111010" (sep = ' ').</summary>
    public static string ToBinary(ReadOnlySpan<byte> data, char separator = ' ')
    {
        if (data.IsEmpty) return "";
        var buffer = new byte[data.Length * 9];
        fixed (byte* src = data)
        fixed (byte* dst = buffer)
        {
            long n = AsmCoreNative.BinEncode(src, data.Length, dst, separator);
            return Encoding.ASCII.GetString(buffer, 0, (int)n);
        }
    }

    /// <summary>Printable characters as they are, everything else as '.'.</summary>
    public static string ToAscii(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return "";
        var buffer = new byte[data.Length];
        fixed (byte* src = data)
        fixed (byte* dst = buffer)
        {
            long n = AsmCoreNative.AsciiEncode(src, data.Length, dst);
            return Encoding.ASCII.GetString(buffer, 0, (int)n);
        }
    }

    /// <summary>Index of the first occurrence of pattern in data, or -1.</summary>
    public static long Find(ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
    {
        if (pattern.IsEmpty || pattern.Length > data.Length) return -1;
        fixed (byte* h = data)
        fixed (byte* p = pattern)
            return AsmCoreNative.FindBytes(h, data.Length, p, pattern.Length);
    }

    /// <summary>Index of the last occurrence of pattern in data, or -1.</summary>
    public static long FindLast(ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
    {
        if (pattern.IsEmpty || pattern.Length > data.Length) return -1;
        fixed (byte* h = data)
        fixed (byte* p = pattern)
            return AsmCoreNative.FindBytesReverse(h, data.Length, p, pattern.Length);
    }

    /// <summary>True if data begins with prefix (uses the assembly search).</summary>
    public static bool StartsWith(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix) =>
        prefix.Length <= data.Length && Find(data[..prefix.Length], prefix) == 0;

    /// <summary>Reads an unsigned number in base 2..16. Spaces and '_' are ignored.</summary>
    public static ParseResult ParseNumber(string text, int numberBase, out ulong value)
    {
        value = 0;
        byte[] ascii = Encoding.ASCII.GetBytes(text); // non-ASCII becomes '?', which is rejected
        ulong result = 0;
        long status;
        fixed (byte* p = ascii)
            status = AsmCoreNative.ParseNumber(p, ascii.Length, numberBase, &result);
        if (status == 1) value = result;
        return (ParseResult)status;
    }

    /// <summary>Writes value in base 2..16 with at least minDigits digits.</summary>
    public static string FormatNumber(ulong value, int numberBase, int minDigits = 0)
    {
        if (numberBase is < 2 or > 16) throw new ArgumentOutOfRangeException(nameof(numberBase));
        minDigits = Math.Clamp(minDigits, 0, 64);
        byte* buffer = stackalloc byte[64];
        long n = AsmCoreNative.FormatNumber(value, numberBase, buffer, minDigits);
        return Encoding.ASCII.GetString(buffer, (int)n);
    }

    /// <summary>Reads a 1, 2, 4 or 8 byte integer from the start of data.</summary>
    public static long ReadValue(ReadOnlySpan<byte> data, int size, bool signed, bool bigEndian)
    {
        if (size is not (1 or 2 or 4 or 8)) throw new ArgumentOutOfRangeException(nameof(size));
        if (data.Length < size) throw new ArgumentException("Not enough bytes.", nameof(data));
        long flags = (signed ? 1 : 0) | (bigEndian ? 2 : 0);
        fixed (byte* p = data)
            return AsmCoreNative.ReadValue(p, size, flags);
    }

    /// <summary>CRC-32 of data. Pass a previous result as crc to continue.</summary>
    public static uint Crc32(ReadOnlySpan<byte> data, uint crc = 0)
    {
        fixed (byte* p = data)
            return AsmCoreNative.ComputeCrc32(p, data.Length, crc);
    }

    /// <summary>How many times each byte value 0..255 occurs.</summary>
    public static ulong[] Histogram(ReadOnlySpan<byte> data)
    {
        var counts = new ulong[256];
        fixed (byte* p = data)
        fixed (ulong* c = counts)
            AsmCoreNative.ByteHistogram(p, data.Length, c);
        return counts;
    }

    /// <summary>Shannon entropy in bits per byte (0 to 8) from a histogram.</summary>
    public static double Entropy(ulong[] counts, ulong total)
    {
        if (counts.Length != 256) throw new ArgumentException("Need 256 counts.", nameof(counts));
        fixed (ulong* c = counts)
            return AsmCoreNative.Entropy(c, total);
    }

    /// <summary>Flips bit (0 = lowest) of data[offset]. Returns the new bit value.</summary>
    public static bool ToggleBit(Span<byte> data, long offset, int bit)
    {
        CheckBit(data.Length, offset, bit);
        fixed (byte* p = data)
            return AsmCoreNative.ToggleBit(p, offset * 8 + bit) != 0;
    }

    /// <summary>Sets bit (0 = lowest) of data[offset] to value. Returns the old bit value.</summary>
    public static bool SetBit(Span<byte> data, long offset, int bit, bool value)
    {
        CheckBit(data.Length, offset, bit);
        fixed (byte* p = data)
            return AsmCoreNative.SetBit(p, offset * 8 + bit, value ? 1 : 0) != 0;
    }

    /// <summary>
    /// Replaces the high or low 4 bits of value with the hex digit c.
    /// Returns the new byte, or -1 if c is not a hex digit.
    /// </summary>
    public static int ReplaceNibble(byte value, bool high, char c) =>
        c > 127 ? -1 : (int)AsmCoreNative.ReplaceNibble(value, high ? 1 : 0, c);

    /// <summary>Number of positions where a and b differ (same length required).</summary>
    public static long CountDiff(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Lengths differ.");
        fixed (byte* pa = a)
        fixed (byte* pb = b)
            return AsmCoreNative.CountDiff(pa, pb, a.Length);
    }

    private static void CheckBit(int length, long offset, int bit)
    {
        if (offset < 0 || offset >= length) throw new ArgumentOutOfRangeException(nameof(offset));
        if (bit is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(bit));
    }
}
