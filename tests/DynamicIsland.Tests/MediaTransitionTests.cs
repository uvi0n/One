using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MediaTransitionTests
{
    private sealed record Player(string Id, bool Playing);
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PausedManualSelectionPersistsUntilPlayerDisappearsOrUserSelectsAuto()
    {
        var browser = new Player("Brave.exe", false);
        var spotify = new Player("Spotify.exe", true);
        Player[] sessions = [browser, spotify];
        Player? Select(Player[] active, string chosen) =>
            MediaService.SelectSession(active, spotify, spotify, chosen, p => p.Id, p => p.Playing);

        Assert.Same(browser, Select(sessions, "brave.exe"));
        Assert.Same(spotify, Select(sessions, ""));
        Assert.Same(spotify, Select([spotify], "Brave.exe"));
    }

    [Fact]
    public void EmptyBrowserTimelineDoesNotClearActiveTrackOrPauseAnchor()
    {
        var timeline = new MediaTimeline();
        Assert.True(timeline.Observe(S(24), S(123), Start, Start, playing: true));
        Assert.False(timeline.Observe(TimeSpan.Zero, TimeSpan.Zero, Start.AddSeconds(3), Start.AddSeconds(3), playing: true));
        Assert.Equal(S(27), timeline.At(Start.AddSeconds(3), playing: true));
        timeline.PlaybackChanged(true, Start.AddSeconds(3));
        Assert.False(timeline.Observe(S(24), S(123), Start, Start.AddSeconds(6), playing: false));
        Assert.Equal(S(27), timeline.At(Start.AddSeconds(6), playing: false));
        Assert.Equal(S(123), timeline.Duration);
        timeline.PlaybackChanged(false, Start.AddSeconds(6));
        Assert.Equal(S(29), timeline.At(Start.AddSeconds(8), playing: true));
    }

    [Fact]
    public void TrueSeekToZeroIsNotAnEmptyTimelineAndOldReportsDoNotUndoIt()
    {
        var timeline = new MediaTimeline();
        Assert.True(timeline.Observe(S(24), S(123), Start, Start, playing: true));
        var after = Start.AddSeconds(1);
        timeline.Seeked(TimeSpan.Zero, after);
        Assert.False(timeline.Observe(S(25), S(123), after, after, playing: true));
        Assert.True(timeline.Observe(TimeSpan.Zero, S(123), after, after, playing: true));
        Assert.Equal(S(1), timeline.At(after.AddSeconds(1), playing: true));
    }

    [Fact]
    public void TrackChangeDropsPriorDurationButAcceptsItsOwnTimeline()
    {
        var timeline = new MediaTimeline();
        Assert.True(timeline.Observe(S(91), S(130), Start, Start, playing: true));
        var after = Start.AddSeconds(1);
        timeline.TrackChanged(after);
        Assert.Equal(TimeSpan.Zero, timeline.Duration);
        Assert.False(timeline.Observe(S(91), S(130), Start, after, playing: true));
        Assert.True(timeline.Observe(S(1), S(160), after, after, playing: true));
        Assert.Equal(S(160), timeline.Duration);
    }

    [Fact]
    public void EarlyNewTrackTimelineSurvivesItsMetadataNotification()
    {
        var timeline = new MediaTimeline();
        Assert.True(timeline.Observe(TimeSpan.Zero, S(173), Start, Start, playing: true));
        timeline.TrackChanged(Start.AddMilliseconds(200));
        Assert.Equal(S(173), timeline.Duration);
    }

    [Theory]
    [InlineData(-400000)]
    [InlineData(400)]
    public void InvalidProviderTimestampUsesLocalTimeOnce(int seconds)
    {
        var timeline = new MediaTimeline();
        DateTimeOffset stamp = seconds < 0 ? DateTimeOffset.MinValue : Start.AddSeconds(seconds);
        Assert.True(timeline.Observe(S(14), S(80), stamp, Start, playing: true));
        Assert.Equal(Start, timeline.UpdatedAt);
        Assert.False(timeline.Observe(S(14), S(80), stamp, Start.AddSeconds(4), playing: true));
        Assert.Equal(S(18), timeline.At(Start.AddSeconds(4), playing: true));
    }
}
