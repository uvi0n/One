using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class WindowSnowTests
{
    private static WindowSnowField Field() => new(760, 540, 508, new Random(58));
    private static WindowSnowField.Window W(int id, double x, double y = 110, double width = 410, double height = 220) =>
        new(id, new Rect(x, y, width, height));

    private static void Snow(WindowSnowField field)
    {
        for (int i = 0; i < 260; i++) field.Step(.05, false, null);
    }

    [Fact]
    public void AccumulatesOnWindowAndAtBottomWithinBounds()
    {
        var field = Field();
        field.UpdateWindows([W(1, 150)], 0);
        Snow(field);
        Assert.True(field.SettledColumns(1) > 8);
        Assert.True(field.SettledColumns(0) > 8);
        Assert.All(field.Marks.Where(m => m.Settled), mark => Assert.InRange(mark.Height, 2, 25));
    }

    [Fact]
    public void AFrontWindowGetsSnowInsteadOfTheCoveredEdgeBehindIt()
    {
        var field = Field();
        field.UpdateWindows([W(2, 130, 87, 510), W(1, 150)], 0);
        Snow(field);
        Assert.True(field.SettledColumns(2) > 8);
        Assert.Equal(0, field.SettledColumns(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReversalSpillsButOneWayDragKeepsSnow(bool vertical)
    {
        var field = Field();
        field.UpdateWindows([W(1, 150)], 0);
        Snow(field);
        int start = field.SettledColumns(1);
        Assert.True(start > 8);
        field.UpdateWindows([W(1, vertical ? 150 : 185, vertical ? 144 : 110)], 15);
        Assert.Equal(start, field.SettledColumns(1));
        field.UpdateWindows([W(1, 150)], 15.15);
        Assert.Equal(0, field.SettledColumns(1));
        field.Step(.05, false, null);
        Assert.Contains(field.Marks, m => !m.Settled && m.Y > 106 && m.Y < 146);
    }

    [Fact]
    public void MovingTheBrushDislodgesTheBankAndClosingAWindowDropsItsState()
    {
        var field = Field();
        field.UpdateWindows([W(1, 150)], 0);
        Snow(field);
        var mark = field.Marks.First(m => m.Settled && m.Y < 118);
        int before = field.SettledColumns(1);
        double x = mark.X + mark.Width / 2, y = mark.Y + 4;
        field.Step(0, false, new Point(x - 31, y));
        Assert.Equal(before, field.SettledColumns(1));
        field.Step(0, false, new Point(x + 33, y));
        Assert.True(field.SettledColumns(1) < before);
        field.UpdateWindows([], 18);
        Assert.Equal(0, field.SettledColumns(1));
    }

    [Fact]
    public void GroundSnowStaysVisibleAndSweepableInFrontOfAWindowAtTheBottom()
    {
        var field = Field();
        field.UpdateWindows([W(1, -35, -20, 900, 600)], 0);
        Snow(field);
        int before = field.SettledColumns(0);
        Assert.True(before > 10);
        var mark = field.Marks.First(m => m.Settled && m.Y >= 470);
        double x = mark.X + mark.Width / 2, y = mark.Y + 4;
        field.Step(0, false, new Point(x - 35, y));
        field.Step(0, false, new Point(x + 33, y));
        Assert.True(field.SettledColumns(0) < before);
    }

    [Fact]
    public void PlowWaitsForConfiguredIntervalAndClearsGroundNotWindowBanks()
    {
        var field = Field();
        field.UpdateWindows([W(1, 150)], 0);
        Snow(field);
        var roofBefore = field.SettledColumns(1);
        for (int i = 0; i < 145; ++i) field.Step(.1, false, null, 15);
        Assert.Null(field.PlowX);
        int groundBefore = field.SettledColumns(0);
        for (int i = 0; i < 12; ++i) field.Step(.1, false, null, 15);
        Assert.NotNull(field.PlowX);
        for (int i = 0; i < 150 && field.PlowX.HasValue; ++i) field.Step(.05, false, null, 15);
        Assert.Null(field.PlowX);
        Assert.True(field.SettledColumns(0) < groundBefore);
        Assert.True(field.SettledColumns(1) >= roofBefore);
    }

    [Fact]
    public void PlowNowStartsAndDisablingImmediatelyStopsIt()
    {
        var field = Field();
        field.Step(.05, true, null, 60);
        field.PlowNow();
        field.Step(.05, true, null, 60);
        Assert.NotNull(field.PlowX);
        field.Step(.05, true, null, 0);
        Assert.Null(field.PlowX);
    }

    [Fact]
    public void AccumulationModeStartsOnRealAreaNotOneTallColumn()
    {
        var field = Field();
        field.ReturnFloorSnow(50, 23);
        field.Step(.02, true, null, 60, "accumulation", 100, 20, 200);
        Assert.Null(field.PlowJourney);
        for (int x = 8; x < 760; x += 16) field.ReturnFloorSnow(x, 12);
        Assert.True(field.GroundSnowPercent >= 20);
        field.Step(.02, true, null, 60, "accumulation", 100, 20, 200.2);
        Assert.NotNull(field.PlowJourney);
    }

    [Fact]
    public void ManualModeDoesNotStartOnTimerAndSpeedDoesNotChangeSnowTick()
    {
        var slow = Field();
        var fast = Field();
        foreach (var f in new[] { slow, fast })
        {
            f.Step(.02, true, null, 15, "manual", now: 0);
            f.Step(.02, true, null, 15, "manual", now: 999);
            Assert.Null(f.PlowJourney);
            f.PlowNow();
        }
        slow.Step(.02, true, null, 15, "manual", 100, now: 1000);
        fast.Step(.02, true, null, 15, "manual", 200, now: 1000);
        var a = slow.PlowJourney!.Value;
        var b = fast.PlowJourney!.Value;
        Assert.Equal(a.Duration / 2, b.Duration, 6);
        slow.Step(.02, true, null, 15, "manual", 100, now: 1000 + a.Duration / 2);
        Assert.Equal((a.From + a.To) / 2, slow.PlowX!.Value, 5);
        var x = slow.PlowX;
        slow.Step(.02, true, null, 15, "manual", 200, now: 1000 + a.Duration / 2);
        Assert.NotEqual(a.Id, slow.PlowJourney!.Value.Id);
        Assert.Equal(x, slow.PlowX);
    }

    [Fact]
    public void RollingDebitsActualFloorSnowAndCancelCanRestoreIt()
    {
        var field = Field();
        field.ReturnFloorSnow(260, 20);
        double initial = field.GroundSnowPercent;
        var builder = new WindowSnowBuilders();
        Assert.True(builder.Begin());
        Assert.True(builder.Move(260, 30, field.TakeFloorSnow));
        Assert.True(field.GroundSnowPercent < initial);
        builder.Cancel(field.ReturnFloorSnow);
        Assert.Equal(initial, field.GroundSnowPercent, 6);
        Assert.False(builder.Active);
    }

    [Fact]
    public void ForegroundWithoutFullBoundsDoesNotBlockTheSnowLayer()
    {
        var screen = new Rect(0, 0, 1920, 1080);
        Assert.False(new WindowSnowOverlay.Fullscreen(false, new Rect(0, 0, 1920, 1040)).Covers(screen));
        Assert.True(new WindowSnowOverlay.Fullscreen(false, screen).Covers(screen));
        Assert.True(new WindowSnowOverlay.Fullscreen(true, null).Covers(screen));
    }

    [Fact]
    public void DefaultsOffAndUsesANonActivatingClickThroughWindow()
    {
        Assert.False(new Settings().NewYearWindowSnow);
        Assert.Equal(Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW,
            WindowSnowOverlay.ExStyle & (Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW));
    }
}
