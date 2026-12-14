using System.Windows;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class FullscreenAndEdgeStashTests
{
    [Fact]
    public void FullscreenParksWithoutOpeningAndKeepsButtonWhileUsingStart()
    {
        var state = new FullscreenTaskbarState();
        state.Update(true, true, false, false);
        Assert.True(state.SuppressIsland);
        state.Update(true, false, false, true);
        Assert.True(state.HasButton);
        state.Update(true, false, false, false);
        Assert.False(state.Parked);
        Assert.False(state.HasButton);
    }

    [Fact]
    public void ManualOpenDoesNotCarryIntoTheGameWhenFocusReturns()
    {
        var state = new FullscreenTaskbarState();
        state.Update(true, true, false, false);
        state.Open();
        state.Update(true, false, true, false);
        Assert.True(state.Parked);
        Assert.False(state.SuppressIsland);
        state.Update(true, true, false, false);
        Assert.True(state.SuppressIsland);
    }

    [Fact]
    public void DisablingDoesNotLeaveAButtonOrAnOverlayException()
    {
        var state = new FullscreenTaskbarState();
        state.Update(true, true, false, false);
        state.Open();
        state.Update(false, true, false, false);
        Assert.False(state.Parked);
        state.Update(true, true, false, false);
        Assert.True(state.SuppressIsland);
    }

    [Fact]
    public void RealMaximizedWindowQualifiesButRestoredOrOnesOwnWindowDoesNot()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var ours = new Window { Width = 96, Height = 96, Opacity = 0, ShowActivated = false };
                var app = new Window { Width = 280, Height = 180, Opacity = 0, ShowActivated = false };
                try
                {
                    ours.Show();
                    app.Show();
                    var ownHandle = new System.Windows.Interop.WindowInteropHelper(ours).Handle;
                    var appHandle = new System.Windows.Interop.WindowInteropHelper(app).Handle;
                    Assert.False(Native.IsMaximizedOnSameMonitor(appHandle, ownHandle));
                    app.WindowState = WindowState.Maximized;
                    Assert.True(Native.IsZoomed(appHandle));
                    Assert.True(Native.IsMaximizedOnSameMonitor(appHandle, ownHandle));
                    Assert.False(Native.IsMaximizedOnSameMonitor(appHandle, appHandle));
                    app.WindowState = WindowState.Normal;
                    Assert.False(Native.IsMaximizedOnSameMonitor(appHandle, ownHandle));
                    Assert.NotEqual(appHandle, Native.GetForegroundWindow());
                }
                finally { app.Close(); ours.Close(); }
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(error);
    }

    [Fact]
    public void TaskbarWindowIsUnownedAndNonactivatingWhenShownMinimized()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var window = MainWindow.CreateFullscreenTaskbarWindow();
                try
                {
                    window.Show();
                    var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                    Assert.NotEqual(IntPtr.Zero, handle);
                    Assert.Equal(WindowState.Minimized, window.WindowState);
                    Assert.True(Native.IsIconic(handle));
                    Assert.True(Native.IsWindowVisible(handle));
                    Assert.NotEqual(0, Native.GetWindowLong(handle, -20) & 0x40000);
                    Assert.True(window.ShowInTaskbar);
                    Assert.NotNull(window.Icon);
                    Assert.Null(window.Owner);
                    Assert.Equal(0, Native.GetWindowLong(handle, -20) & 0x80);
                    Assert.NotEqual(handle, Native.GetForegroundWindow());
                }
                finally { window.Close(); }
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(10, 450, true, 0, 525, true)]
    [InlineData(1910, 450, true, 1919, 525, true)]
    [InlineData(900, 0, false, 900, 0, true)]
    [InlineData(10, 450, true, 30, 525, false)]
    [InlineData(900, 0, false, 900, 24, false)]
    public void TheDropCanEndInsideTheNewHoverHandle(double x, double y, bool side, double px, double py, bool over) =>
        Assert.Equal(over, MainWindow.EdgeStashHandleBounds(x, y, side).Contains(new Point(px, py)));

    [Theory]
    [InlineData(120, 500, -120, 0, 4, 480, "left")]
    [InlineData(1800, 500, 120, 0, 1685, 480, "right")]
    [InlineData(900, 45, 0, -70, 780, 7, "top")]
    [InlineData(120, 500, 120, 0, 4, 480, "")]
    [InlineData(170, 500, -120, 0, 54, 480, "")]
    public void ThePillCanTouchAnEdgeBeforeThePointerIsInsideTheEdgeStrip(
        double x, double y, double dx, double dy, double pillX, double pillY, string expected)
    {
        var pill = new Rect(pillX, pillY, 230, 40);
        Assert.Equal(expected, MainWindow.EdgeStashTarget(new Point(x, y), new Vector(dx, dy),
            new Rect(0, 0, 1920, 1080), pill));
    }

    [Theory]
    [InlineData(-1910, 540, -40, 0, "left")]
    [InlineData(-12, 550, 80, 5, "right")]
    [InlineData(-800, 14, 0, -50, "top")]
    [InlineData(-1908, 536, 30, 0, "")]
    [InlineData(-1920, 541, -4, 1, "")]
    [InlineData(-500, 1078, 0, 90, "")]
    [InlineData(-1911, 4, -45, -41, "top")]
    [InlineData(-1000, 540, -700, 0, "")]
    public void StashRequiresIntentionalOutwardDragAtMonitorEdge(
        double x, double y, double dx, double dy, string expected)
    {
        Assert.Equal(expected, MainWindow.EdgeStashTarget(new Point(x, y), new Vector(dx, dy), new Rect(-1920, 0, 1920, 1080)));
    }
}
