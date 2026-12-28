using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;

namespace Player2000.Controls;

/// <summary>One line of text that scrolls round when it does not fit.</summary>
public sealed class ScrollingText : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<ScrollingText, string?>(nameof(Text));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<ScrollingText>();

    private const string Separator = "   ***   ";
    private const int StartPauseTicks = 40;

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private FormattedText? line;
    private double loopWidth;
    private int ticks;

    static ScrollingText() => ClipToBoundsProperty.OverrideDefaultValue<ScrollingText>(true);

    public ScrollingText() => timer.Tick += (_, _) =>
    {
        ticks++;
        InvalidateVisual();
    };

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == ForegroundProperty)
        {
            ticks = 0;
            InvalidateMeasure();
            InvalidateArrange();
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var single = Format(Text ?? "");
        return new Size(Math.Min(single.WidthIncludingTrailingWhitespace, availableSize.Width), single.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var text = Text ?? "";
        line = Format(text);
        if (line.WidthIncludingTrailingWhitespace > finalSize.Width + 0.5)
        {
            loopWidth = Format(text + Separator).WidthIncludingTrailingWhitespace;
            line = Format(text + Separator + text);
            timer.Start();
        }
        else
        {
            loopWidth = 0;
            timer.Stop();
        }

        return finalSize;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        if (line is not null)
        {
            var offset = loopWidth > 0 ? Math.Max(0, ticks - StartPauseTicks) % loopWidth : 0;
            context.DrawText(line, new Point(-offset, 0));
        }
    }

    private FormattedText Format(string text) => new(
        text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, TextElement.GetFontWeight(this)),
        TextElement.GetFontSize(this), Foreground);
}
