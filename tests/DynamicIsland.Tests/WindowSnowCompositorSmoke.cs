using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Opt-in run in its own test process: keep the thread-bound compositor out of ordinary unit runs.</summary>
public sealed class WindowSnowCompositorSmoke
{
    [Fact]
    public void OnWindowsTheOffscreenLayerCanDrawAndNeverTakesFocus()
    {
        if (Environment.GetEnvironmentVariable("ONE_WINDOW_SNOW_SMOKE") != "1") return;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var bounds = new Rect(-24_000, -24_000, 240, 160);
                using var overlay = WindowSnowOverlay.Create(bounds, bounds.Bottom);
                Assert.NotNull(overlay);
                Assert.NotEqual(0, overlay.Handle);
                Assert.False(Native.IsWindowVisible(overlay.Handle));
                var style = Native.GetWindowLong(overlay.Handle, Native.GWL_EXSTYLE);
                Assert.Equal(Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED,
                    style & (Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED));
                overlay.Display(true, true);
                Assert.True(Native.IsWindowVisible(overlay.Handle));
                Assert.NotEqual(overlay.Handle, Native.GetForegroundWindow());
                Assert.True(Native.GetWindowRect(overlay.Handle, out var r));
                Assert.Equal((int)bounds.X, r.Left);
                Assert.Equal((int)bounds.Y, r.Top);
                overlay.UpdateWindows([new WindowSnowField.Window(51, new Rect(bounds.X + 32, bounds.Y + 80, 160, 60))], 0);
                for (int i = 0; i < 80; i++) overlay.Step(.05, false, null);
                Assert.True(overlay.VisualCount > 0);
                overlay.Step(.02, false, null, 15, "manual", frameTime: 50);
                overlay.PlowNow();
                overlay.Step(.02, false, null, 15, "manual", frameTime: 50.1);
                Assert.True(overlay.PlowAnimationRunning);
                overlay.Step(.02, false, null, 15, "manual", frameTime: 60);
                Assert.False(overlay.PlowAnimationRunning);
                Assert.NotEqual(overlay.Handle, Native.GetForegroundWindow());
                overlay.Display(false, true);
                Assert.False(Native.IsWindowVisible(overlay.Handle));
                ProbeClickThrough();
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(error);
    }

    private static void ProbeClickThrough()
    {
        var work = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        int x = work.Left + 18, y = work.Top + 18;
        // A 14-pixel nearly-transparent test button. Don't send a click or activate any window.
        nint under = Native.CreateWindowEx(Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW,
            "Button", "", Native.WS_POPUP, x, y, 14, 14, 0, 0, Native.GetModuleHandle(null), 0);
        Assert.NotEqual((nint)0, under);
        try
        {
            Native.SetLayeredWindowAttributes(under, 0, 2, Native.LWA_ALPHA);
            Native.KeepTopmost(under);
            Native.ShowWindow(under, 4);
            var point = new Native.POINT { X = x + 7, Y = y + 7 };
            Assert.Equal(under, Native.WindowFromPoint(point));
            using var overlay = WindowSnowOverlay.Create(new Rect(x, y, 40, 40), y + 39);
            Assert.NotNull(overlay);
            overlay.Display(true, true);
            overlay.PlowNow();
            overlay.Step(.02, false, null, 15, "manual", frameTime: 50);
            overlay.Step(.02, false, null, 15, "manual", frameTime: 50.63);
            Assert.True(overlay.PlowAnimationRunning);
            Assert.Equal(under, Native.WindowFromPoint(point));
        }
        finally { Native.DestroyWindow(under); }
    }
}
