using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using HexScope.Core;
using HexScope.Native;

namespace HexScope.Controls;

public enum HexColumn { Hex, Binary, Ascii }

/// <summary>
/// Shows a file as Offset | Hex | Binary | ASCII, one row per BytesPerRow bytes.
/// The three data columns are kept in sync: the caret and the selection are
/// one byte range, drawn in all three columns, and an edit typed in any column
/// changes the same byte everywhere.
/// Only the rows on screen are drawn; their text comes from the assembly
/// routines HexEncode, BinEncode, AsciiEncode and FormatNumber.
/// </summary>
public sealed class HexView : Control
{
    private const double Pad = 14;
    private const double GapChars = 3;

    private HexDocument? _document;
    private int _bytesPerRow = 8;
    private double _fontSize = 14;
    private long _topRow;
    private long _caret;
    private long _anchor;
    private int _caretSub;          // hex: nibble 0 (high) / 1 (low); binary: bit column 0..7 (left to right)
    private HexColumn _column = HexColumn.Hex;
    private IReadOnlyList<long> _matches = [];
    private int _matchLength;
    private bool _dragging;

    // Measured font metrics
    private Typeface _typeface = new(new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, monospace"));
    private double _charWidth;
    private double _rowHeight;
    private double _textOffsetY;

    public HexView()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        MeasureFont();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    // ---------------------------------------------------------------- events

    /// <summary>The caret or selection moved.</summary>
    public event EventHandler? CaretChanged;

    /// <summary>TopRow, VisibleRows or TotalRows changed (for the scroll bar).</summary>
    public event EventHandler? ScrollChanged;

    /// <summary>A short message for the status bar.</summary>
    public event EventHandler<string>? Message;

    // ---------------------------------------------------------------- properties

    public HexDocument? Document
    {
        get => _document;
        set
        {
            if (_document is not null) _document.ByteChanged -= OnByteChanged;
            _document = value;
            if (_document is not null) _document.ByteChanged += OnByteChanged;
            _caret = _anchor = 0;
            _caretSub = 0;
            _topRow = 0;
            _matches = [];
            InvalidateMeasure();
            InvalidateVisual();
            ScrollChanged?.Invoke(this, EventArgs.Empty);
            CaretChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int BytesPerRow
    {
        get => _bytesPerRow;
        set
        {
            _bytesPerRow = Math.Clamp(value, 1, 64);
            InvalidateMeasure();
            ScrollCaretIntoView();
            InvalidateVisual();
            ScrollChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>When false, typing does not change bytes.</summary>
    public bool EditMode { get; set; }

    public double ZoomFontSize
    {
        get => _fontSize;
        set
        {
            _fontSize = Math.Clamp(value, 9, 28);
            MeasureFont();
            InvalidateMeasure();
            InvalidateVisual();
            ScrollChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public HexColumn ActiveColumn => _column;
    public long CaretOffset => _caret;
    public long SelectionStart => Math.Min(_caret, _anchor);
    public long SelectionLength => HasData ? Math.Abs(_caret - _anchor) + 1 : 0;

    /// <summary>Bit under the caret in the Binary column (7 = leftmost), otherwise -1.</summary>
    public int CaretBit => _column == HexColumn.Binary ? 7 - _caretSub : -1;

    public long TotalRows => _document is null ? 0 : (_document.Length + _bytesPerRow - 1) / _bytesPerRow;
    public int VisibleRows => Math.Max(1, (int)((Bounds.Height - HeaderHeight) / _rowHeight));
    public long MaxTopRow => Math.Max(0, TotalRows - VisibleRows);

    public long TopRow
    {
        get => _topRow;
        set
        {
            long v = Math.Clamp(value, 0, MaxTopRow);
            if (v == _topRow) return;
            _topRow = v;
            InvalidateVisual();
            ScrollChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool HasData => _document is { Length: > 0 };
    private double HeaderHeight => _rowHeight * 2 + 8;

    // ---------------------------------------------------------------- public actions

    /// <summary>Moves the caret to offset and scrolls it into view.</summary>
    public void GoTo(long offset) => SelectRange(offset, 1);

    /// <summary>Selects length bytes from start and scrolls them into view.</summary>
    public void SelectRange(long start, long length)
    {
        if (!HasData) return;
        start = Math.Clamp(start, 0, _document!.Length - 1);
        long end = Math.Clamp(start + Math.Max(1, length) - 1, start, _document.Length - 1);
        _anchor = start;
        _caret = end;
        _caretSub = 0;
        long row = start / _bytesPerRow;
        if (row < _topRow || row >= _topRow + VisibleRows)
            TopRow = row - VisibleRows / 3;
        InvalidateVisual();
        CaretChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Highlights search results (sorted start offsets, all the same length).</summary>
    public void SetMatches(IReadOnlyList<long> starts, int length)
    {
        _matches = starts;
        _matchLength = length;
        InvalidateVisual();
    }

    public void SelectAll()
    {
        if (!HasData) return;
        _anchor = 0;
        _caret = _document!.Length - 1;
        InvalidateVisual();
        CaretChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Copies the selection in the format of the active column.</summary>
    public async Task CopySelectionAsync()
    {
        if (!HasData) return;
        long count = Math.Min(SelectionLength, 1 << 20);
        string text = SelectionAsText((int)count);
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) return;
        await clipboard.SetTextAsync(text);
        Message?.Invoke(this, $"Copied {count:N0} byte{(count == 1 ? "" : "s")} as {_column.ToString().ToLowerInvariant()}.");
    }

    private string SelectionAsText(int count)
    {
        var bytes = new ReadOnlySpan<byte>(_document!.Data, (int)SelectionStart, count);
        return _column switch
        {
            HexColumn.Binary => Asm.ToBinary(bytes),
            HexColumn.Ascii => Asm.ToAscii(bytes),
            _ => Asm.ToHex(bytes),
        };
    }

    // ---------------------------------------------------------------- layout

    private void MeasureFont()
    {
        var sample = new FormattedText("0000000000", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                       _typeface, _fontSize, Brushes.Black);
        _charWidth = sample.WidthIncludingTrailingWhitespace / 10;
        _rowHeight = Math.Ceiling(sample.Height * 1.45);
        _textOffsetY = (_rowHeight - sample.Height) / 2;
    }

    private double XOffsetCol => Pad;
    private double XHex => XOffsetCol + 8 * _charWidth + GapChars * _charWidth;
    private double HexWidth => (_bytesPerRow * 3 - 1) * _charWidth;
    private double XBin => XHex + HexWidth + GapChars * _charWidth;
    private double BinWidth => (_bytesPerRow * 9 - 1) * _charWidth;
    private double XAscii => XBin + BinWidth + GapChars * _charWidth;
    private double AsciiWidth => _bytesPerRow * _charWidth;
    private double ContentWidth => XAscii + AsciiWidth + Pad;

    protected override Size MeasureOverride(Size availableSize)
    {
        double h = double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height;
        return new Size(ContentWidth, h);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
        {
            if (_topRow > MaxTopRow) _topRow = MaxTopRow;
            ScrollChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---------------------------------------------------------------- drawing

    private sealed record Palette(
        IBrush Background, IBrush Stripe, IBrush Text, IBrush Dim, IBrush Accent, IBrush HeaderBg,
        IBrush Selection, IBrush CaretFill, IBrush CaretRow, IBrush Modified, IBrush Match, IPen CaretPen,
        IPen Divider);

    private static Palette MakePalette(bool dark)
    {
        Color accent = dark ? Color.Parse("#5B8DEF") : Color.Parse("#2563EB");
        IBrush B(string c) => new SolidColorBrush(Color.Parse(c));
        IBrush A(Color c, byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        return dark
            ? new Palette(B("#11141A"), B("#151922"), B("#DCE1EA"), B("#6C778B"), new SolidColorBrush(accent), B("#161A22"),
                          A(accent, 70), A(accent, 150), A(Colors.White, 10), A(Color.Parse("#F59E0B"), 85),
                          A(Color.Parse("#EAB308"), 80), new Pen(new SolidColorBrush(accent), 1.5), new Pen(B("#262C38"), 1))
            : new Palette(B("#FFFFFF"), B("#F7F8FA"), B("#1B1F27"), B("#8A93A6"), new SolidColorBrush(accent), B("#F3F4F7"),
                          A(accent, 45), A(accent, 110), A(Colors.Black, 8), A(Color.Parse("#F59E0B"), 80),
                          A(Color.Parse("#EAB308"), 90), new Pen(new SolidColorBrush(accent), 1.5), new Pen(B("#E3E6EC"), 1));
    }

    private FormattedText Text(string s, IBrush brush) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _fontSize, brush);

    public override void Render(DrawingContext ctx)
    {
        var p = MakePalette(ActualThemeVariant == ThemeVariant.Dark);
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(p.Background, bounds);

        double cw = _charWidth;
        double rh = _rowHeight;
        int bpr = _bytesPerRow;
        int caretCol = (int)(_caret % bpr);

        // ---- header: column titles and byte numbers
        ctx.FillRectangle(p.HeaderBg, new Rect(0, 0, bounds.Width, HeaderHeight));
        ctx.DrawLine(p.Divider, new Point(0, HeaderHeight - 0.5), new Point(bounds.Width, HeaderHeight - 0.5));
        // line 1: column titles (the active column in the accent colour)
        double titleY = 4 + _textOffsetY;
        IBrush TitleBrush(HexColumn c) => HasData && _column == c ? p.Accent : p.Dim;
        ctx.DrawText(Text("Offset", p.Dim), new Point(XOffsetCol, titleY));
        ctx.DrawText(Text("Hex", TitleBrush(HexColumn.Hex)), new Point(XHex, titleY));
        ctx.DrawText(Text("Binary", TitleBrush(HexColumn.Binary)), new Point(XBin, titleY));
        ctx.DrawText(Text("ASCII", TitleBrush(HexColumn.Ascii)), new Point(XAscii, titleY));
        // line 2: byte number within the row (the caret's in the accent colour)
        double numberY = 4 + rh + _textOffsetY;
        for (int i = 0; i < bpr; i++)
        {
            IBrush brush = HasData && i == caretCol ? p.Accent : p.Dim;
            string label = Asm.FormatNumber((ulong)i, 16, 2);
            ctx.DrawText(Text(label, brush), new Point(XHex + i * 3 * cw, numberY));
            ctx.DrawText(Text(label, brush), new Point(XBin + (i * 9 + 3) * cw, numberY));
        }

        // column dividers
        foreach (double x in new[] { XHex, XBin, XAscii })
        {
            double dx = Math.Round(x - GapChars * cw / 2) + 0.5;
            ctx.DrawLine(p.Divider, new Point(dx, 0), new Point(dx, bounds.Height));
        }

        if (_document is null) return;
        if (_document.Length == 0)
        {
            ctx.DrawText(Text("This file is empty (0 bytes).", p.Dim), new Point(XHex, HeaderHeight + 12));
            return;
        }

        byte[] data = _document.Data;
        long selStart = SelectionStart, selEnd = SelectionStart + SelectionLength - 1;
        int matchIndex = FirstMatchEndingAfter(_topRow * bpr);
        var line = new byte[bpr * 9];

        using (ctx.PushClip(new Rect(0, HeaderHeight, bounds.Width, bounds.Height - HeaderHeight)))
        {
            for (int r = 0; r <= VisibleRows; r++)
            {
                long row = _topRow + r;
                long rowStart = row * bpr;
                if (rowStart >= data.Length) break;
                int count = (int)Math.Min(bpr, data.Length - rowStart);
                double y = HeaderHeight + r * rh;

                if (row % 2 == 1) ctx.FillRectangle(p.Stripe, new Rect(0, y, bounds.Width, rh));
                bool caretRow = _caret >= rowStart && _caret < rowStart + count;
                if (caretRow) ctx.FillRectangle(p.CaretRow, new Rect(0, y, bounds.Width, rh));

                // ---- per-byte backgrounds: modified, search match, selection
                for (int i = 0; i < count; i++)
                {
                    long off = rowStart + i;
                    while (matchIndex < _matches.Count && _matches[matchIndex] + _matchLength <= off) matchIndex++;
                    bool inMatch = matchIndex < _matches.Count && _matches[matchIndex] <= off;
                    bool selected = off >= selStart && off <= selEnd && SelectionLength > 1;
                    bool nextSelected = selected && off + 1 <= selEnd && i + 1 < count;

                    if (_document.IsModified(off)) FillByte(ctx, p.Modified, i, y, false);
                    if (inMatch) FillByte(ctx, p.Match, i, y, i + 1 < count && off + 1 < _matches[matchIndex] + _matchLength);
                    if (selected) FillByte(ctx, p.Selection, i, y, nextSelected);
                }

                // ---- caret: the exact nibble / bit / character in the active column,
                //      and an outline around the same byte in the other two columns
                if (caretRow) DrawCaret(ctx, p, caretCol, y);

                // ---- text, produced by the assembly routines
                var slice = new ReadOnlySpan<byte>(data, (int)rowStart, count);
                string offsetText = Asm.FormatNumber((ulong)rowStart, 16, 8);
                ctx.DrawText(Text(offsetText, caretRow ? p.Accent : p.Dim), new Point(XOffsetCol, y + _textOffsetY));
                ctx.DrawText(Text(EncodeRow(slice, line, HexColumn.Hex), p.Text), new Point(XHex, y + _textOffsetY));
                ctx.DrawText(Text(EncodeRow(slice, line, HexColumn.Binary), p.Text), new Point(XBin, y + _textOffsetY));
                ctx.DrawText(Text(EncodeRow(slice, line, HexColumn.Ascii), p.Text), new Point(XAscii, y + _textOffsetY));
            }
        }
    }

    private static unsafe string EncodeRow(ReadOnlySpan<byte> row, byte[] buffer, HexColumn column)
    {
        fixed (byte* src = row)
        fixed (byte* dst = buffer)
        {
            long n = column switch
            {
                HexColumn.Hex => AsmCoreNative.HexEncode(src, row.Length, dst, ' '),
                HexColumn.Binary => AsmCoreNative.BinEncode(src, row.Length, dst, ' '),
                _ => AsmCoreNative.AsciiEncode(src, row.Length, dst),
            };
            return Encoding.ASCII.GetString(buffer, 0, (int)n);
        }
    }

    /// <summary>Fills the cell of byte column i in all three data columns.</summary>
    private void FillByte(DrawingContext ctx, IBrush brush, int i, double y, bool joinNext)
    {
        double cw = _charWidth, rh = _rowHeight;
        ctx.FillRectangle(brush, new Rect(XHex + i * 3 * cw - cw * 0.25, y + 1, (joinNext ? 3 : 2.5) * cw, rh - 2));
        ctx.FillRectangle(brush, new Rect(XBin + i * 9 * cw - cw * 0.25, y + 1, (joinNext ? 9 : 8.5) * cw, rh - 2));
        ctx.FillRectangle(brush, new Rect(XAscii + i * cw, y + 1, cw, rh - 2));
    }

    private void DrawCaret(DrawingContext ctx, Palette p, int i, double y)
    {
        double cw = _charWidth, rh = _rowHeight;
        var hexCell = new Rect(XHex + i * 3 * cw - cw * 0.25, y + 1, 2.5 * cw, rh - 2);
        var binCell = new Rect(XBin + i * 9 * cw - cw * 0.25, y + 1, 8.5 * cw, rh - 2);
        var asciiCell = new Rect(XAscii + i * cw, y + 1, cw, rh - 2);

        ctx.DrawRectangle(null, p.CaretPen, hexCell, 3, 3);
        ctx.DrawRectangle(null, p.CaretPen, binCell, 3, 3);
        ctx.DrawRectangle(null, p.CaretPen, asciiCell, 2, 2);

        Rect exact = _column switch
        {
            HexColumn.Hex => new Rect(XHex + (i * 3 + _caretSub) * cw, y + 2, cw, rh - 4),
            HexColumn.Binary => new Rect(XBin + (i * 9 + _caretSub) * cw, y + 2, cw, rh - 4),
            _ => new Rect(XAscii + i * cw, y + 2, cw, rh - 4),
        };
        ctx.FillRectangle(p.CaretFill, exact);
    }

    private int FirstMatchEndingAfter(long offset)
    {
        int lo = 0, hi = _matches.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_matches[mid] + _matchLength <= offset) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    // ---------------------------------------------------------------- mouse

    private (long offset, HexColumn column, int sub)? HitTest(Point pt)
    {
        if (!HasData || pt.Y < HeaderHeight) return null;
        long row = _topRow + (long)((pt.Y - HeaderHeight) / _rowHeight);
        double cw = _charWidth, half = GapChars * cw / 2;
        HexColumn column;
        int col, sub = 0;
        if (pt.X >= XAscii - half)
        {
            column = HexColumn.Ascii;
            col = (int)Math.Floor((pt.X - XAscii) / cw);
        }
        else if (pt.X >= XBin - half)
        {
            column = HexColumn.Binary;
            double rel = (pt.X - XBin) / cw;
            col = (int)Math.Floor(rel / 9);
            sub = Math.Clamp((int)Math.Floor(rel - col * 9), 0, 7);
        }
        else
        {
            column = HexColumn.Hex;
            double rel = Math.Max(0, (pt.X - XHex) / cw);
            col = (int)Math.Floor(rel / 3);
            sub = rel - col * 3 < 1 ? 0 : 1;
        }
        col = Math.Clamp(col, 0, _bytesPerRow - 1);
        long offset = Math.Clamp(row * _bytesPerRow + col, 0, _document!.Length - 1);
        return (offset, column, sub);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (HitTest(e.GetPosition(this)) is not { } hit) return;

        bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _column = hit.column;
        _caretSub = hit.sub;
        _caret = hit.offset;
        if (!extend) _anchor = hit.offset;

        // Double-click a bit in the Binary column flips it (assembly BTC).
        if (e.ClickCount == 2 && hit.column == HexColumn.Binary)
        {
            if (EditMode)
            {
                _document!.FlipBit(hit.offset, 7 - hit.sub);
                Message?.Invoke(this, $"Flipped bit {7 - hit.sub} of byte 0x{Asm.FormatNumber((ulong)hit.offset, 16, 8)}.");
            }
            else
            {
                Message?.Invoke(this, "Turn on Edit mode to change bytes.");
            }
        }

        _dragging = true;
        e.Pointer.Capture(this);
        InvalidateVisual();
        CaretChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging || !HasData) return;
        var pt = e.GetPosition(this);
        // Dragging past the top or bottom scrolls.
        if (pt.Y < HeaderHeight) TopRow -= 1;
        else if (pt.Y > Bounds.Height) TopRow += 1;
        var clamped = new Point(pt.X, Math.Clamp(pt.Y, HeaderHeight + 1, Bounds.Height - 1));
        if (HitTest(clamped) is not { } hit || hit.offset == _caret) return;
        _caret = hit.offset;
        if (hit.column == _column) _caretSub = hit.sub;
        InvalidateVisual();
        CaretChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            ZoomFontSize += e.Delta.Y > 0 ? 1 : -1;
        else
            TopRow -= (long)Math.Round(e.Delta.Y * 3);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!HasData) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        long len = _document!.Length;
        int bpr = _bytesPerRow;
        long page = (long)VisibleRows * bpr;

        switch (e.Key)
        {
            case Key.Left:
                if (_column == HexColumn.Binary && _caretSub > 0 && !shift) MoveTo(_caret, _caretSub - 1, false);
                else if (_caret > 0) MoveTo(_caret - 1, _column == HexColumn.Binary && !shift ? 7 : 0, shift);
                break;
            case Key.Right:
                if (_column == HexColumn.Binary && _caretSub < 7 && !shift) MoveTo(_caret, _caretSub + 1, false);
                else if (_caret < len - 1) MoveTo(_caret + 1, 0, shift);
                break;
            case Key.Up:
                if (_caret >= bpr) MoveTo(_caret - bpr, _caretSub, shift);
                break;
            case Key.Down:
                if (_caret + bpr < len) MoveTo(_caret + bpr, _caretSub, shift);
                else if (_caret / bpr < (len - 1) / bpr) MoveTo(len - 1, _caretSub, shift);
                break;
            case Key.PageUp:
                TopRow -= VisibleRows;
                MoveTo(Math.Max(0, _caret - page), _caretSub, shift);
                break;
            case Key.PageDown:
                TopRow += VisibleRows;
                MoveTo(Math.Min(len - 1, _caret + page), _caretSub, shift);
                break;
            case Key.Home:
                MoveTo(ctrl ? 0 : _caret - _caret % bpr, 0, shift);
                break;
            case Key.End:
                MoveTo(ctrl ? len - 1 : Math.Min(len - 1, _caret - _caret % bpr + bpr - 1), 0, shift);
                break;
            case Key.Tab:
                // Switch the active column: Hex -> Binary -> ASCII
                _column = (HexColumn)(((int)_column + (shift ? 2 : 1)) % 3);
                _caretSub = 0;
                InvalidateVisual();
                CaretChanged?.Invoke(this, EventArgs.Empty);
                break;
            case Key.A when ctrl:
                SelectAll();
                break;
            case Key.C when ctrl:
                _ = CopySelectionAsync();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (!HasData || string.IsNullOrEmpty(e.Text)) return;
        e.Handled = true;
        if (!EditMode)
        {
            Message?.Invoke(this, "Turn on Edit mode to change bytes.");
            return;
        }
        foreach (char c in e.Text) TypeChar(c);
    }

    /// <summary>Applies one typed character to the byte under the caret.</summary>
    private void TypeChar(char c)
    {
        var doc = _document!;
        switch (_column)
        {
            case HexColumn.Hex:
                if (!doc.TypeHexDigit(_caret, _caretSub == 0, c))
                {
                    Message?.Invoke(this, "In the Hex column, type 0-9 or A-F.");
                    return;
                }
                if (_caretSub == 0) MoveTo(_caret, 1, false);
                else MoveTo(Math.Min(_caret + 1, doc.Length - 1), 0, false);
                break;

            case HexColumn.Binary:
                if (c == ' ')
                {
                    doc.FlipBit(_caret, 7 - _caretSub);
                    return;
                }
                if (c is not ('0' or '1'))
                {
                    Message?.Invoke(this, "In the Binary column, type 0 or 1 (Space flips a bit).");
                    return;
                }
                doc.WriteBit(_caret, 7 - _caretSub, c == '1');
                if (_caretSub < 7) MoveTo(_caret, _caretSub + 1, false);
                else MoveTo(Math.Min(_caret + 1, doc.Length - 1), 0, false);
                break;

            case HexColumn.Ascii:
                if (c is < ' ' or > '~')
                {
                    Message?.Invoke(this, "In the ASCII column, type a printable character.");
                    return;
                }
                doc.SetByte(_caret, (byte)c);
                MoveTo(Math.Min(_caret + 1, doc.Length - 1), 0, false);
                break;
        }
    }

    private void MoveTo(long offset, int sub, bool extend)
    {
        _caret = Math.Clamp(offset, 0, _document!.Length - 1);
        _caretSub = sub;
        if (!extend) _anchor = _caret;
        ScrollCaretIntoView();
        InvalidateVisual();
        CaretChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ScrollCaretIntoView()
    {
        if (!HasData) return;
        long row = _caret / _bytesPerRow;
        if (row < _topRow) TopRow = row;
        else if (row >= _topRow + VisibleRows) TopRow = row - VisibleRows + 1;
    }

    private void OnByteChanged(long offset) => InvalidateVisual();
}
