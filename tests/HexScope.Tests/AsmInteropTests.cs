using HexScope.Native;
using Xunit;

namespace HexScope.Tests;

/// <summary>
/// Calls every assembly routine through the C# wrappers. These run on both
/// Windows and Linux, so they check the calling convention on each system.
/// (The detailed tests of the routines themselves are in tests/native.)
/// </summary>
public class AsmInteropTests
{
    [Fact]
    public void Library_loads_with_expected_version()
    {
        Assert.Null(Asm.CheckLoaded());
        Assert.Equal(0x0100, Asm.Version);
    }

    [Fact]
    public void Encodes_hex_binary_and_ascii()
    {
        byte[] data = [0x48, 0x69, 0x00, 0xFF];
        Assert.Equal("48 69 00 FF", Asm.ToHex(data));
        Assert.Equal("486900FF", Asm.ToHex(data, '\0'));
        Assert.Equal("01001000 01101001 00000000 11111111", Asm.ToBinary(data));
        Assert.Equal("Hi..", Asm.ToAscii(data));
        Assert.Equal("", Asm.ToHex([]));
    }

    [Fact]
    public void Finds_first_and_last_match()
    {
        byte[] data = "one two one two"u8.ToArray();
        Assert.Equal(4, Asm.Find(data, "two"u8));
        Assert.Equal(12, Asm.FindLast(data, "two"u8));
        Assert.Equal(-1, Asm.Find(data, "three"u8));
        Assert.Equal(-1, Asm.Find(data, []));
        Assert.True(Asm.StartsWith(data, "one"u8));
        Assert.False(Asm.StartsWith(data, "two"u8));
    }

    [Theory]
    [InlineData("255", 10, 255UL)]
    [InlineData("ff", 16, 255UL)]
    [InlineData("1010 1010", 2, 0xAAUL)]
    [InlineData("FFFFFFFFFFFFFFFF", 16, ulong.MaxValue)]
    public void Parses_numbers(string text, int numberBase, ulong expected)
    {
        Assert.Equal(ParseResult.Ok, Asm.ParseNumber(text, numberBase, out ulong value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void Reports_invalid_and_overflowing_numbers()
    {
        Assert.Equal(ParseResult.Invalid, Asm.ParseNumber("12", 2, out _));
        Assert.Equal(ParseResult.Invalid, Asm.ParseNumber("ünicode", 16, out _));
        Assert.Equal(ParseResult.Overflow, Asm.ParseNumber("18446744073709551616", 10, out _));
    }

    [Fact]
    public void Formats_numbers()
    {
        Assert.Equal("FF", Asm.FormatNumber(255, 16));
        Assert.Equal("0000001F", Asm.FormatNumber(31, 16, 8));
        Assert.Equal("101", Asm.FormatNumber(5, 2));
        Assert.Equal("18446744073709551615", Asm.FormatNumber(ulong.MaxValue, 10));
    }

    [Fact]
    public void Reads_values_in_both_byte_orders()
    {
        byte[] data = [0x78, 0x56, 0x34, 0x12, 0xFE, 0xFF, 0xFF, 0xFF];
        Assert.Equal(0x12345678, Asm.ReadValue(data, 4, signed: false, bigEndian: false));
        Assert.Equal(0x78563412, Asm.ReadValue(data, 4, signed: false, bigEndian: true));
        Assert.Equal(-2, Asm.ReadValue(data.AsSpan(4), 4, signed: true, bigEndian: false));
        Assert.Equal(0xFE, Asm.ReadValue(data.AsSpan(4), 1, signed: false, bigEndian: false));
        Assert.Throws<ArgumentException>(() => Asm.ReadValue(data.AsSpan(6), 4, false, false));
    }

    [Fact]
    public void Computes_crc32_histogram_and_entropy()
    {
        Assert.Equal(0xCBF43926u, Asm.Crc32("123456789"u8));
        ulong[] counts = Asm.Histogram("aab"u8);
        Assert.Equal(2UL, counts['a']);
        Assert.Equal(1UL, counts['b']);
        byte[] all = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        Assert.Equal(8.0, Asm.Entropy(Asm.Histogram(all), 256), 9);
        Assert.Equal(0.0, Asm.Entropy(Asm.Histogram(new byte[50]), 50), 9);
    }

    [Fact]
    public void Changes_bits_and_nibbles()
    {
        byte[] data = [0b0000_0000];
        Assert.True(Asm.ToggleBit(data, 0, 7));
        Assert.Equal(0x80, data[0]);
        Assert.False(Asm.SetBit(data, 0, 0, true)); // returns the old value
        Assert.Equal(0x81, data[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => Asm.ToggleBit(data, 1, 0));
        Assert.Equal(0xA1, Asm.ReplaceNibble(0x81, high: true, 'A'));
        Assert.Equal(-1, Asm.ReplaceNibble(0x81, high: true, 'Z'));
        Assert.Equal(-1, Asm.ReplaceNibble(0x81, high: true, 'é'));
    }

    [Fact]
    public void Counts_differences()
    {
        Assert.Equal(2, Asm.CountDiff([1, 2, 3], [1, 9, 9]));
        Assert.Throws<ArgumentException>(() => Asm.CountDiff([1], [1, 2]));
    }
}
