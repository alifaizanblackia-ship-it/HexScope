using System.Text;
using HexScope.Native;

namespace HexScope.Core;

/// <summary>
/// Recognises common file types from their first bytes ("magic numbers").
/// The comparison is done by the assembly search routine.
/// </summary>
public static class FileSignatures
{
    private sealed record Signature(int Offset, byte[] Bytes, string Name);

    private static Signature Sig(string hex, string name, int offset = 0) =>
        new(offset, Convert.FromHexString(hex.Replace(" ", "")), name);

    private static readonly Signature[] Known =
    [
        Sig("89 50 4E 47 0D 0A 1A 0A", "PNG image"),
        Sig("FF D8 FF", "JPEG image"),
        Sig("47 49 46 38", "GIF image"),
        Sig("42 4D", "BMP image"),
        Sig("25 50 44 46", "PDF document"),
        Sig("50 4B 03 04", "ZIP archive (also DOCX, XLSX, JAR, APK)"),
        Sig("52 61 72 21 1A 07", "RAR archive"),
        Sig("37 7A BC AF 27 1C", "7-Zip archive"),
        Sig("1F 8B", "GZIP archive"),
        Sig("7F 45 4C 46", "ELF executable (Linux)"),
        Sig("4D 5A", "Windows executable (EXE/DLL)"),
        Sig("CA FE BA BE", "Java class file"),
        Sig("00 61 73 6D", "WebAssembly module"),
        Sig("53 51 4C 69 74 65 20 66 6F 72 6D 61 74 20 33 00", "SQLite database"),
        Sig("49 44 33", "MP3 audio"),
        Sig("4F 67 67 53", "OGG audio"),
        Sig("66 4C 61 43", "FLAC audio"),
        Sig("66 74 79 70", "MP4 / MOV video", offset: 4),
        Sig("57 41 56 45", "WAV audio", offset: 8),
        Sig("57 45 42 50", "WebP image", offset: 8),
        Sig("EF BB BF", "Text (UTF-8 with BOM)"),
    ];

    /// <summary>A short description of what the data looks like.</summary>
    public static string Detect(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return "Empty file";
        foreach (var s in Known)
        {
            if (data.Length >= s.Offset + s.Bytes.Length && Asm.StartsWith(data[s.Offset..], s.Bytes))
                return s.Name;
        }
        return LooksLikeText(data[..Math.Min(data.Length, 4096)]) ? "Plain text" : "Unknown binary data";
    }

    /// <summary>The signature bytes of the detected type, as hex (for the info panel).</summary>
    public static string? SignatureHex(ReadOnlySpan<byte> data)
    {
        foreach (var s in Known)
        {
            if (data.Length >= s.Offset + s.Bytes.Length && Asm.StartsWith(data[s.Offset..], s.Bytes))
                return (s.Offset > 0 ? $"at +{s.Offset}: " : "") + Asm.ToHex(s.Bytes);
        }
        return null;
    }

    private static bool LooksLikeText(ReadOnlySpan<byte> sample)
    {
        foreach (byte b in sample)
        {
            if (b == 0) return false;
            if (b < 0x20 && b is not ((byte)'\n' or (byte)'\r' or (byte)'\t')) return false;
        }
        try
        {
            new UTF8Encoding(false, true).GetCharCount(sample);
            return true;
        }
        catch (DecoderFallbackException)
        {
            // The sample may end in the middle of a multi-byte character; that's fine.
            return sample.Length == 4096;
        }
    }
}
