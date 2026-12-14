using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MediaPriorityTests
{
    private sealed record Session(string Id)
    {
        public bool Playing { get; set; }
    }

    [Theory]
    [InlineData("Spotify.exe")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")]
    public void LiveSpotifyBeatsBrowserVideoAndPauseOrResumeReselects(string appId)
    {
        var video = new Session("Brave.exe") { Playing = true };
        var spotify = new Session(appId) { Playing = true };
        Session[] sessions = [video, spotify];
        Session? Select(Session? preferred) =>
            MediaService.PreferPlayingSession(sessions, preferred, s => s.Id, s => s.Playing);

        Assert.Same(spotify, Select(video));
        spotify.Playing = false;
        Assert.Same(video, Select(null));
        spotify.Playing = true;
        Assert.Same(spotify, Select(video));
        spotify.Playing = false;
        video.Playing = false;
        Assert.Null(Select(null));
    }

    [Fact]
    public void ALookalikeIsNotSpotifyAndActiveChoiceStaysWhenSpotifyIsPaused()
    {
        var video = new Session("Brave.exe") { Playing = true };
        var lookalike = new Session("SpotifyHelper.exe") { Playing = true };
        var paused = new Session("Spotify.exe");
        Session[] sessions = [lookalike, paused, video];
        Assert.Same(video, MediaService.PreferPlayingSession(sessions, video, s => s.Id, s => s.Playing));
    }
}
