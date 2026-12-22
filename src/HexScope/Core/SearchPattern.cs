using System.Text;
using HexScope.Native;

namespace HexScope.Core;

public enum SearchMode { Hex, Text, Binary }

/// <summary>Turns what the user typed in the search box into the bytes to look for.</summary>
public static class SearchPattern
{
    public const int MaxLength = 4096;

    /// <summary>Returns the bytes, or null with an error message.</summary>
    public static byte[]? Parse(string input, SearchMode mode, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Type something to search for.";
            return null;
        }
        byte[]? bytes = mode switch
        {
            SearchMode.Hex => ParseGroups(input, 2, 16, "hex", out error),
            SearchMode.Binary => ParseGroups(input, 8, 2, "binary", out error),
            _ => Encoding.UTF8.GetBytes(input),
        };
        if (bytes is { Length: > MaxLength })
        {
            error = $"Search for at most {MaxLength} bytes.";
            return null;
        }
        return bytes;
    }

    /// <summary>
    /// Splits "504E47" / "50 4E 47" / "0x50 0x4E" into groups of `digits` characters
    /// and converts each group with the assembly ParseNumber routine.
    /// </summary>
    private static byte[]? ParseGroups(string input, int digits, int numberBase, string name, out string? error)
    {
        error = null;
        string text = input.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
                           .Replace("0b", "", StringComparison.OrdinalIgnoreCase);
        // Hex input may give single digits per byte ("5 4E" -> 05 4E); binary must be full bytes.
        var groups = new List<string>();
        foreach (string token in text.Split((char[])[' ', ',', '-', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length % digits == 0)
            {
                for (int i = 0; i < token.Length; i += digits) groups.Add(token.Substring(i, digits));
            }
            else if (numberBase == 16 && token.Length == 1)
            {
                groups.Add(token);
            }
            else
            {
                error = numberBase == 16
                    ? $"\"{token}\" has an odd number of hex digits. Each byte needs 2."
                    : $"\"{token}\" is not a whole number of bytes. Each byte needs 8 bits.";
                return null;
            }
        }
        var bytes = new byte[groups.Count];
        for (int i = 0; i < groups.Count; i++)
        {
            if (Asm.ParseNumber(groups[i], numberBase, out ulong value) != ParseResult.Ok)
            {
                error = $"\"{groups[i]}\" is not valid {name}.";
                return null;
            }
            bytes[i] = (byte)value;
        }
        if (bytes.Length == 0) error = "Type something to search for.";
        return bytes.Length == 0 ? null : bytes;
    }
}
