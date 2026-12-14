using Xunit;

namespace DynamicIsland.Tests;

public sealed class CompactActivityTests
{
    [Fact]
    public void PlayingMusicWinsOverDiscordAndOtherAutomaticActivities()
    {
        Assert.Equal("music", MainWindow.PickLiveActivity(["discord", "timer", "music"], null));
        Assert.Equal("music", MainWindow.PickLiveActivity(["discord", "music"], "missing"));
    }

    [Fact]
    public void ExplicitActivityAndTheNonMusicFallbackRemainAvailable()
    {
        Assert.Equal("sleep", MainWindow.PickLiveActivity(["music", "sleep"], "sleep"));
        Assert.Equal("discord", MainWindow.PickLiveActivity(["discord", "timer"], null));
        Assert.Null(MainWindow.PickLiveActivity([], null));
    }
}