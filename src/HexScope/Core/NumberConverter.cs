using HexScope.Native;

namespace HexScope.Core;

/// <summary>Reads and writes 64-bit numbers in binary, decimal and hexadecimal (using the assembly routines).</summary>
public static class NumberConverter
{
    /// <summary>
    /// Reads text in the given base (2, 10 or 16). Accepts the prefixes 0x / 0b,
    /// spaces and '_' between digits, and a leading '-' for decimal
    /// (stored as a two's complement 64-bit value).
    /// Returns the value, or null with an error message.
    /// </summary>
    public static ulong? Parse(string text, int numberBase, out string? error)
    {
        error = null;
        string s = text.Trim();
        bool negative = false;
        if (numberBase == 10 && s.StartsWith('-'))
        {
            negative = true;
            s = s[1..];
        }
        if (numberBase == 16 && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        if (numberBase == 2 && s.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) s = s[2..];

        switch (Asm.ParseNumber(s, numberBase, out ulong value))
        {
            case ParseResult.Ok:
                break;
            case ParseResult.Overflow:
                error = "Too large: the limit is 64 bits.";
                return null;
            default:
                error = numberBase switch
                {
                    2 => "Binary uses only 0 and 1.",
                    16 => "Hex uses 0-9 and A-F.",
                    _ => "Decimal uses 0-9.",
                };
                return null;
        }
        if (!negative) return value;
        if (value > 1UL << 63)
        {
            error = "Too small: the limit is -9223372036854775808.";
            return null;
        }
        return unchecked(0 - value); // two's complement
    }

    public static string ToDecimal(ulong value) => Asm.FormatNumber(value, 10);

    public static string ToHex(ulong value) => Asm.FormatNumber(value, 16);

    /// <summary>Binary in groups of 4 bits, padded to whole bytes: "0000 1111".</summary>
    public static string ToBinary(ulong value)
    {
        int bits = value == 0 ? 8 : (64 - System.Numerics.BitOperations.LeadingZeroCount(value) + 7) / 8 * 8;
        string raw = Asm.FormatNumber(value, 2, bits);
        return string.Join(' ', Enumerable.Range(0, raw.Length / 4).Select(i => raw.Substring(i * 4, 4)));
    }
}
