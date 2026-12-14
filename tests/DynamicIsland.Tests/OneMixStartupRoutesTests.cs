using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class OneMixStartupRoutesTests
{
    [Theory]
    [InlineData(-1, true, true, 1, false, false)]
    [InlineData(0, true, true, 1, false, true)]
    [InlineData(85, true, true, 1, false, true)]
    [InlineData(85, false, true, 1, false, false)]
    [InlineData(85, true, false, 1, false, false)]
    [InlineData(85, true, true, 2, false, false)]
    [InlineData(85, true, true, 1, true, false)]
    public void RestoresOnlySavedSafeActiveSessions(int gain, bool active, bool adjustable, int pids, bool reserved, bool expected) =>
        Assert.Equal(expected, OneMixStartupRoutes.Eligible(gain, active, adjustable, pids, reserved));

    [Fact]
    public void OnlyNewProcessOrDeviceResetRearmsRestore()
    {
        var gate = new OneMixStartupRoutes();
        Assert.False(gate.Claim("Spotify.exe", 0));
        Assert.True(gate.Claim("Spotify.exe", 42));
        Assert.False(gate.Claim("spotify.exe", 42));
        Assert.True(gate.Claim("spotify.exe", 43));
        Assert.True(gate.Claim("other.exe", 42));
        gate.Reset();
        Assert.True(gate.Claim("Spotify.exe", 43));
    }
}