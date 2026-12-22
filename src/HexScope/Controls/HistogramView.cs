using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace HexScope.Controls;

/// <summary>
/// 256 bars, one per byte value 00..FF, showing how often each value occurs
/// (from the assembly ByteHistogram routine). Bar heights use a square-root
/// scale so rare values stay visible next to very common ones (like 00).
/// </summary>
public sealed class HistogramView : Control
{
    private ulong[]? _counts;

    public ulong[]? Counts
    {
        get => _counts;
        set
        {
            _counts = value;
            InvalidateVisual();
        }
    }

    public HistogramView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        var bounds = new Rect(Bounds.Size);
        var baseline = new SolidColorBrush(Color.Parse(dark ? "#262C38" : "#E3E6EC"));
        ctx.FillRectangle(baseline, new Rect(0, bounds.Height - 1, bounds.Width, 1));
        if (_counts is null) return;

        ulong max = 1;
        foreach (ulong c in _counts) max = Math.Max(max, c);
        double barWidth = bounds.Width / 256.0;
        double maxHeight = bounds.Height - 2;

        // Colour by kind of byte: zero, control characters, printable ASCII, high bytes.
        var zero = new SolidColorBrush(Color.Parse(dark ? "#7C8799" : "#94A3B8"));
        var control = new SolidColorBrush(Color.Parse(dark ? "#E0A33A" : "#D97706"));
        var printable = new SolidColorBrush(Color.Parse(dark ? "#5B8DEF" : "#2563EB"));
        var high = new SolidColorBrush(Color.Parse(dark ? "#2FB59A" : "#0D9488"));

        for (int i = 0; i < 256; i++)
        {
            if (_counts[i] == 0) continue;
            double h = Math.Max(1.5, Math.Sqrt(_counts[i] / (double)max) * maxHeight);
            IBrush brush = i == 0 ? zero : i < 0x20 || i == 0x7F ? control : i < 0x80 ? printable : high;
            ctx.FillRectangle(brush, new Rect(i * barWidth, bounds.Height - 1 - h, Math.Max(1, barWidth - 0.3), h));
        }
    }
}
