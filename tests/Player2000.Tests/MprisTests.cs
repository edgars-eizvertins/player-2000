using Player2000.Music;
using Player2000.Playback;
using Tmds.DBus.Protocol;

namespace Player2000.Tests;

public class MprisTests
{
    [Fact]
    public void Status_is_read_the_way_spotify_sends_it()
    {
        var metadata = new Dict<string, VariantValue>
        {
            { "mpris:trackid", "/com/spotify/track/abc123" },
            { "mpris:length", 246000000UL },
            { "xesam:title", "Carrier Signal" },
            { "xesam:artist", VariantValue.Array(new[] { "Night Tram", "Paper Comet" }) },
        };

        var status = MprisClient.ReadStatus(new()
        {
            ["PlaybackStatus"] = "Playing",
            ["Metadata"] = metadata.AsVariantValue(),
            ["Position"] = 61_500_000L,
            ["Volume"] = 0.5,
            ["Shuffle"] = true,
            ["LoopStatus"] = "Track",
        });

        Assert.Equal(new PlayerStatus(true, "spotify:track:abc123", "Carrier Signal", "Night Tram, Paper Comet",
            TimeSpan.FromSeconds(246), TimeSpan.FromSeconds(61.5), 0.5, true, RepeatMode.One), status);
    }

    [Fact]
    public void Status_without_a_track_is_empty()
    {
        var status = MprisClient.ReadStatus(new() { ["PlaybackStatus"] = "Stopped" });

        Assert.False(status.IsPlaying);
        Assert.Null(status.TrackUri);
        Assert.Equal("", status.Title);
    }

    [Fact]
    public void Track_address_survives_the_round_trip() =>
        Assert.Equal("spotify:track:abc", MprisClient.ToTrackUri(MprisClient.ToObjectPath("spotify:track:abc")));
}
