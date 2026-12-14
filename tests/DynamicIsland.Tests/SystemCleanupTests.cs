using Xunit;

namespace DynamicIsland.Tests;

public sealed class SystemCleanupTests
{
    [Theory]
    [InlineData("Stream Dock AJAZZ", false)]
    [InlineData("STREAM DOCK AJAZZ.EXE", false)]
    [InlineData("  Stream Dock AJAZZ  ", false)]
    [InlineData("streamdockSwitchAudio", true)]
    [InlineData("Spotify", true)]
    [InlineData("AJAZZ microphone", true)]
    [InlineData("One.MixEngine", false)]
    [InlineData(" ONE.MIXENGINE.EXE ", false)]
    [InlineData("One.MixEngineHelper", true)]
    public void MixerHidesOnlyKnownInternalAndStreamDockProcesses(string name, bool included) =>
        Assert.Equal(included, MainWindow.IncludeInOneMixer(name));

    [Theory]
    [InlineData(849, false)]
    [InlineData(850, true)]
    [InlineData(1700, true)]
    [InlineData(120000, false)]
    public void StallWatchReportsOneToTwoSecondPauses(long milliseconds, bool report) =>
        Assert.Equal(report, MainWindow.IsReportableUiGap(milliseconds));

    [Theory]
    [InlineData(15, false, true)]
    [InlineData(16, false, false)]
    [InlineData(0, true, false)]
    [InlineData(10, null, true)]
    [InlineData(-1, false, false)]
    public void WarningRequiresARealLowReading(int percent, bool? charging, bool warns) =>
        Assert.Equal(warns, MainWindow.ShouldWarnPeripheral(percent, charging));
}
