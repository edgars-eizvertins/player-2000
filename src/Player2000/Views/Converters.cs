using Avalonia.Data.Converters;
using Avalonia.Media;
using Player2000.Music;

namespace Player2000.Views;

public static class Converters
{
    private static readonly IBrush Playing = new SolidColorBrush(Color.Parse("#FFB53D")).ToImmutable();

    public static FuncValueConverter<RepeatMode, bool> IsRepeating { get; } = new(mode => mode != RepeatMode.Off);

    public static FuncValueConverter<RepeatMode, string> RepeatLabel { get; } =
        new(mode => mode == RepeatMode.One ? "Repeat 1" : "Repeat");

    /// <summary>Row URI, playing URI, normal brush: the playing track stands out.</summary>
    public static FuncMultiValueConverter<object?, IBrush?> TrackBrush { get; } = new(values =>
        values.ToList() is [string row, string playing, ..] && row == playing
            ? Playing
            : values.ElementAtOrDefault(2) as IBrush);
}
