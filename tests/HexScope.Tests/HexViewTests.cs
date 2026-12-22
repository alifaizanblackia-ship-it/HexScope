using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using HexScope.Controls;
using HexScope.Core;
using Xunit;

namespace HexScope.Tests;

/// <summary>Types into the real hex view (without a screen) and checks the bytes.</summary>
public class HexViewTests
{
    private static (Window window, HexView view, HexDocument doc) Open(params byte[] data)
    {
        var doc = new HexDocument(data);
        var view = new HexView { Document = doc };
        var window = new Window { Width = 1200, Height = 500, Content = view };
        window.Show();
        view.Focus();
        return (window, view, doc);
    }

    [AvaloniaFact]
    public void Read_only_mode_blocks_typing()
    {
        var (window, view, doc) = Open(0x12, 0x34);
        string? message = null;
        view.Message += (_, m) => message = m;
        window.KeyTextInput("F");
        Assert.Equal(0x12, doc.Data[0]);
        Assert.Contains("Edit mode", message);
    }

    [AvaloniaFact]
    public void Typing_hex_digits_replaces_both_nibbles_and_moves_on()
    {
        var (window, view, doc) = Open(0x12, 0x34);
        view.EditMode = true;
        window.KeyTextInput("A");
        window.KeyTextInput("b");
        Assert.Equal(0xAB, doc.Data[0]);
        Assert.Equal(1, view.CaretOffset);
    }

    [AvaloniaFact]
    public void Tab_switches_to_binary_column_where_bits_are_typed()
    {
        var (window, view, doc) = Open(0x00);
        view.EditMode = true;
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Assert.Equal(HexColumn.Binary, view.ActiveColumn);
        window.KeyTextInput("1");   // bit 7
        window.KeyTextInput("0");   // bit 6
        window.KeyTextInput("1");   // bit 5
        Assert.Equal(0b1010_0000, doc.Data[0]);
        Assert.Equal(4, view.CaretBit);
    }

    [AvaloniaFact]
    public void Ascii_column_writes_characters()
    {
        var (window, view, doc) = Open(0, 0, 0);
        view.EditMode = true;
        window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null); // back to ASCII
        Assert.Equal(HexColumn.Ascii, view.ActiveColumn);
        window.KeyTextInput("Hi!");
        Assert.Equal("Hi!"u8.ToArray(), doc.Data);
    }

    [AvaloniaFact]
    public void Shift_arrows_select_a_range()
    {
        var (window, view, _) = Open(new byte[64]);
        window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
        window.KeyPress(Key.Down, RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
        Assert.Equal(0, view.SelectionStart);
        Assert.Equal(view.BytesPerRow + 2, view.SelectionLength);
    }

    [AvaloniaFact]
    public void Selecting_a_range_scrolls_it_into_view()
    {
        var (_, view, _) = Open(new byte[100_000]);
        view.SelectRange(50_000, 4);
        Assert.Equal(50_000, view.SelectionStart);
        Assert.Equal(4, view.SelectionLength);
        long row = 50_000 / view.BytesPerRow;
        Assert.InRange(row, view.TopRow, view.TopRow + view.VisibleRows - 1);
    }
}
