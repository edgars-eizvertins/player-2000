using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Player2000.Controls;

/// <summary>Seven-segment digits like on a hi-fi display, with the unlit segments faintly visible.</summary>
public sealed class SegmentDisplay : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<SegmentDisplay, string?>(nameof(Text));

    public static readonly StyledProperty<IBrush?> LitProperty =
        AvaloniaProperty.Register<SegmentDisplay, IBrush?>(nameof(Lit), Brushes.Lime);

    public static readonly StyledProperty<IBrush?> UnlitProperty =
        AvaloniaProperty.Register<SegmentDisplay, IBrush?>(nameof(Unlit));

    /// <summary>The display keeps at least this many characters, so it does not jump at 10:00.</summary>
    private const int MinLength = 5;

    private const double DigitWidth = 0.54;
    private const double ColonWidth = 0.22;
    private const double Gap = 0.13;
    private const double Thickness = 0.12;

    // Segments in the order: top, top right, bottom right, bottom, bottom left, top left, middle.
    private static readonly int[] Digits =
        [0b0111111, 0b0000110, 0b1011011, 0b1001111, 0b1100110, 0b1101101, 0b1111101, 0b0000111, 0b1111111, 0b1101111];

    static SegmentDisplay()
    {
        AffectsRender<SegmentDisplay>(TextProperty, LitProperty, UnlitProperty);
        AffectsMeasure<SegmentDisplay>(TextProperty);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IBrush? Lit
    {
        get => GetValue(LitProperty);
        set => SetValue(LitProperty, value);
    }

    public IBrush? Unlit
    {
        get => GetValue(UnlitProperty);
        set => SetValue(UnlitProperty, value);
    }

    private string Padded => (Text ?? "").PadLeft(MinLength);

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : 40;
        return new Size(Padded.Sum(Advance) * height - Gap * height, height);
    }

    public override void Render(DrawingContext context)
    {
        var height = Bounds.Height;
        var x = 0.0;
        foreach (var character in Padded)
        {
            if (character == ':')
            {
                DrawColon(context, x, height);
            }
            else
            {
                var lit = character switch
                {
                    >= '0' and <= '9' => Digits[character - '0'],
                    '-' => 0b1000000,
                    _ => 0,
                };
                for (var segment = 0; segment < 7; segment++)
                {
                    var brush = (lit >> segment & 1) == 1 ? Lit : Unlit;
                    if (brush is not null)
                    {
                        context.DrawGeometry(brush, null, CreateSegment(segment, x, height));
                    }
                }
            }

            x += Advance(character) * height;
        }
    }

    private static double Advance(char character) => (character == ':' ? ColonWidth : DigitWidth) + Gap;

    private void DrawColon(DrawingContext context, double x, double height)
    {
        var size = Thickness * height;
        var left = x + (ColonWidth * height - size) / 2;
        context.FillRectangle(Lit ?? Brushes.Transparent, new Rect(left, height * 0.28, size, size));
        context.FillRectangle(Lit ?? Brushes.Transparent, new Rect(left, height * 0.62, size, size));
    }

    private static StreamGeometry CreateSegment(int segment, double x, double height)
    {
        var half = Thickness * height / 2;
        var (left, right) = (x + half, x + DigitWidth * height - half);
        var (top, middle, bottom) = (half, height / 2, height - half);
        var (from, to) = segment switch
        {
            0 => (new Point(left, top), new Point(right, top)),
            1 => (new Point(right, top), new Point(right, middle)),
            2 => (new Point(right, middle), new Point(right, bottom)),
            3 => (new Point(left, bottom), new Point(right, bottom)),
            4 => (new Point(left, middle), new Point(left, bottom)),
            5 => (new Point(left, top), new Point(left, middle)),
            _ => (new Point(left, middle), new Point(right, middle)),
        };

        // A bar with pointed ends, shortened a little so neighbours do not touch.
        var along = from.Y == to.Y ? new Vector(1, 0) : new Vector(0, 1);
        var across = new Vector(along.Y, along.X) * half;
        from += along * height * 0.018;
        to -= along * height * 0.018;
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(from, true);
        path.LineTo(from + along * half + across);
        path.LineTo(to - along * half + across);
        path.LineTo(to);
        path.LineTo(to - along * half - across);
        path.LineTo(from + along * half - across);
        path.EndFigure(true);
        return geometry;
    }
}
