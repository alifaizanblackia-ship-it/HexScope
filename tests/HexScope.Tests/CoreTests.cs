using HexScope.Core;
using Xunit;

namespace HexScope.Tests;

public class HexDocumentTests
{
    [Fact]
    public void Edits_can_be_undone_and_redone()
    {
        var doc = new HexDocument([0x00, 0x11, 0x22]);
        doc.SetByte(1, 0xAA);
        Assert.True(doc.TypeHexDigit(2, highNibble: true, 'F'));   // 22 -> F2
        doc.FlipBit(0, 0);                                          // 00 -> 01
        Assert.Equal(new byte[] { 0x01, 0xAA, 0xF2 }, doc.Data);
        Assert.Equal(3, doc.ModifiedCount);

        Assert.Equal(0, doc.Undo());
        Assert.Equal(2, doc.Undo());
        Assert.Equal(new byte[] { 0x00, 0xAA, 0x22 }, doc.Data);
        Assert.Equal(1, doc.ModifiedCount);
        Assert.True(doc.IsModified(1));
        Assert.False(doc.IsModified(2));

        Assert.Equal(2, doc.Redo());
        Assert.Equal(0xF2, doc.Data[2]);
        Assert.True(doc.CanRedo);
        doc.SetByte(0, 0x55); // a new edit clears the redo history
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void Setting_the_same_value_records_nothing()
    {
        var doc = new HexDocument([0x41]);
        doc.SetByte(0, 0x41);
        doc.WriteBit(0, 0, true); // bit 0 of 0x41 is already 1
        Assert.False(doc.CanUndo);
        Assert.False(doc.HasChanges);
    }

    [Fact]
    public void Invalid_hex_digit_changes_nothing()
    {
        var doc = new HexDocument([0x12]);
        Assert.False(doc.TypeHexDigit(0, true, 'x'));
        Assert.Equal(0x12, doc.Data[0]);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Save_keeps_a_backup_of_the_original()
    {
        string dir = Directory.CreateTempSubdirectory("hexscope-test").FullName;
        try
        {
            string path = Path.Combine(dir, "data.bin");
            File.WriteAllBytes(path, [1, 2, 3]);
            var doc = HexDocument.Load(path);
            doc.SetByte(0, 9);

            string? backup = doc.Save();
            Assert.Equal(path + ".bak", backup);
            Assert.Equal(new byte[] { 9, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path + ".bak"));
            Assert.False(doc.HasChanges);
            Assert.False(doc.CanUndo);

            // A second save keeps the first backup (the true original).
            doc.SetByte(1, 8);
            Assert.Null(doc.Save());
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path + ".bak"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

public class SearchPatternTests
{
    [Theory]
    [InlineData("50 4E 47", new byte[] { 0x50, 0x4E, 0x47 })]
    [InlineData("504e47", new byte[] { 0x50, 0x4E, 0x47 })]
    [InlineData("0x50, 0x4E", new byte[] { 0x50, 0x4E })]
    [InlineData("5 4E", new byte[] { 0x05, 0x4E })]
    public void Parses_hex(string input, byte[] expected) =>
        Assert.Equal(expected, SearchPattern.Parse(input, SearchMode.Hex, out _));

    [Fact]
    public void Parses_text_and_binary()
    {
        Assert.Equal("PNG"u8.ToArray(), SearchPattern.Parse("PNG", SearchMode.Text, out _));
        Assert.Equal(new byte[] { 0x50, 0x4E }, SearchPattern.Parse("01010000 01001110", SearchMode.Binary, out _));
    }

    [Theory]
    [InlineData("504", SearchMode.Hex)]
    [InlineData("GG", SearchMode.Hex)]
    [InlineData("0101", SearchMode.Binary)]
    [InlineData("01012222", SearchMode.Binary)]
    [InlineData("   ", SearchMode.Text)]
    public void Rejects_bad_input_with_a_message(string input, SearchMode mode)
    {
        Assert.Null(SearchPattern.Parse(input, mode, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class NumberConverterTests
{
    [Fact]
    public void Converts_between_bases()
    {
        Assert.Equal(255UL, NumberConverter.Parse("0xFF", 16, out _));
        Assert.Equal(5UL, NumberConverter.Parse("0b101", 2, out _));
        Assert.Equal("FF", NumberConverter.ToHex(255));
        Assert.Equal("255", NumberConverter.ToDecimal(255));
        Assert.Equal("1111 1111", NumberConverter.ToBinary(255));
        Assert.Equal("0000 0001 0000 0000", NumberConverter.ToBinary(256));
        Assert.Equal("0000 0000", NumberConverter.ToBinary(0));
    }

    [Fact]
    public void Negative_decimal_uses_twos_complement()
    {
        Assert.Equal(ulong.MaxValue, NumberConverter.Parse("-1", 10, out _));
        Assert.Equal(1UL << 63, NumberConverter.Parse("-9223372036854775808", 10, out _));
        Assert.Null(NumberConverter.Parse("-9223372036854775809", 10, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Explains_errors()
    {
        Assert.Null(NumberConverter.Parse("2", 2, out string? e1));
        Assert.Contains("0 and 1", e1);
        Assert.Null(NumberConverter.Parse("99999999999999999999", 10, out string? e2));
        Assert.Contains("64 bits", e2);
    }
}

public class FileSignatureTests
{
    [Fact]
    public void Recognises_common_formats()
    {
        Assert.Equal("PNG image", FileSignatures.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]));
        Assert.Equal("PDF document", FileSignatures.Detect("%PDF-1.7"u8));
        Assert.Equal("Windows executable (EXE/DLL)", FileSignatures.Detect("MZ\x90\0"u8));
        Assert.Equal("WAV audio", FileSignatures.Detect("RIFF\0\0\0\0WAVEfmt "u8));
        Assert.Equal("Plain text", FileSignatures.Detect("hello\nworld\n"u8));
        Assert.Equal("Unknown binary data", FileSignatures.Detect([0x00, 0x01, 0x02]));
        Assert.Equal("Empty file", FileSignatures.Detect([]));
        Assert.Equal("50 4B 03 04", FileSignatures.SignatureHex("PK\x03\x04rest"u8));
    }
}
