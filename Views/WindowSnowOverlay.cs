using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using DynamicIsland.Services;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinColor = Windows.UI.Color;

namespace DynamicIsland.Views;

/// <summary>Independent no-activate, click-through GPU layer. No hooks or window titles are read.</summary>
internal sealed class WindowSnowOverlay : IDisposable
{
    private readonly nint _handle;
    private readonly DesktopWindowTarget _target;
    private readonly Compositor _compositor;
    private readonly ContainerVisual _root;
    private readonly CompositionBrush _flake;
    private readonly CompositionBrush _snow;
    private readonly List<(SpriteVisual Sprite, WindowSnowField.Mark? Last)> _moving = [], _settled = [];
    private readonly ShapeVisual _plow;
    private int _animatedJourney;
    private readonly WindowSnowSculptArt _sculpt;
    private readonly List<IDisposable> _plowParts = [];
    private readonly List<WindowSnowPlowArt.Wheel> _plowWheels = [];
    private readonly WindowSnowField _field;
    internal Rect Bounds { get; }
    internal double Floor { get; }
    internal nint Handle => _handle;
    internal int VisualCount => _moving.Count + _settled.Count;
    private bool _visible;
    private bool _disposed;
    private bool? _capture;
    internal const int ExStyle = Native.WS_EX_NOREDIRECTIONBITMAP | Native.WS_EX_LAYERED |
        Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;

    private WindowSnowOverlay(nint handle, DesktopWindowTarget target, Compositor compositor, Rect bounds, double floor)
    {
        _handle = handle;
        _target = target;
        _compositor = compositor;
        Bounds = bounds;
        Floor = floor;
        _field = new WindowSnowField(bounds.Width, bounds.Height, floor - bounds.Top);
        _root = compositor.CreateContainerVisual();
        _root.Size = new Vector2((float)bounds.Width, (float)bounds.Height);
        target.Root = _root;
        _flake = Gradient(221, false);
        _snow = Gradient(254, true);
        _sculpt = new WindowSnowSculptArt(compositor, _root, _field);
        _plow = WindowSnowPlowArt.Create(compositor, _plowParts, _plowWheels);
        _root.Children.InsertAtTop(_plow);
    }

    internal static WindowSnowOverlay? Create(Rect bounds, double floor)
    {
        if (Composition.Compositor is not { } compositor) return null;
        nint handle = 0;
        DesktopWindowTarget? target = null;
        try
        {
            handle = Native.CreateWindowEx(ExStyle, "Static", "One window snow", Native.WS_POPUP,
                (int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height, 0, 0, Native.GetModuleHandle(null), 0);
            if (handle == 0) return null;
            Native.SetLayeredWindowAttributes(handle, 0, 255, Native.LWA_ALPHA);
            target = Composition.TargetFor(handle, topmost: false);
            if (target != null) return new WindowSnowOverlay(handle, target, compositor, bounds, floor);
        }
        catch (Exception ex) { Log.Write("window snow: " + ex.GetType().Name); }
        target?.Dispose();
        if (handle != 0) Native.DestroyWindow(handle);
        return null;
    }

    private CompositionBrush Gradient(byte opacity, bool bank)
    {
        var b = _compositor.CreateRadialGradientBrush();
        b.ColorStops.Add(_compositor.CreateColorGradientStop(0, WinColor.FromArgb(opacity, 255, 255, 255)));
        b.ColorStops.Add(_compositor.CreateColorGradientStop(bank ? .84f : .45f, WinColor.FromArgb((byte)(bank ? 235 : 149), 235, 246, 255)));
        b.ColorStops.Add(_compositor.CreateColorGradientStop(1, WinColor.FromArgb(0, 225, 237, 255)));
        return b;
    }

    internal void Display(bool show, bool excludeCapture)
    {
        if (_capture != excludeCapture)
        {
            Native.SetWindowDisplayAffinity(_handle, excludeCapture ? Native.WDA_EXCLUDEFROMCAPTURE : 0);
            _capture = excludeCapture;
        }
        if (_visible == show) return;
        _visible = show;
        if (show)
        {
            Native.KeepTopmost(_handle);
            Native.ShowWindow(_handle, 4); // no activation
        }
        else { _field.Suspend(); _sculpt.Cancel(); StopPlow(); Native.ShowWindow(_handle, 0); }
    }

    internal void UpdateWindows(WindowSnowField.Window[] windows, double now) =>
        _field.UpdateWindows(windows.Select(w => new WindowSnowField.Window(w.Id,
            new Rect(w.Frame.X - Bounds.X, w.Frame.Y - Bounds.Y, w.Frame.Width, w.Frame.Height))), now);

    internal void PlowNow() => _field.PlowNow();
    internal bool PlowAnimationRunning => _animatedJourney != 0 && _plow.IsVisible;
    internal bool IsSculpting => _sculpt.Active;
    internal bool BeginSculpt() => _sculpt.Begin();
    internal void CancelSculpt() => _sculpt.Cancel();
    internal void ClearSnowmen() => _sculpt.Clear();

    internal void Step(double dt, bool light, Point? pointer, int plowSeconds = 0, string? mode = null,
        int speed = 100, int threshold = 20, double? frameTime = null, bool sweep = true)
    {
        if (!_visible) return;
        Point? local = pointer is { } p && Bounds.Contains(p) ? new Point(p.X - Bounds.X, p.Y - Bounds.Y) : null;
        _sculpt.Step(local, dt);
        _field.Step(dt, light, _sculpt.Active || !sweep ? null : local, plowSeconds, mode, speed, threshold, frameTime);
        int moving = _field.MovingMarks;
        DrawSprites(_moving, 0, moving, _flake);
        DrawSprites(_settled, moving, _field.Marks.Count - moving, _snow);
        if (_field.PlowJourney is { } trip && _field.PlowX is { } position)
        {
            if (_animatedJourney != trip.Id)
            {
                _animatedJourney = trip.Id;
                float y = (float)_field.Floor - WindowSnowPlowArt.Baseline;
                var from = new Vector3((float)position - WindowSnowPlowArt.BladeTip, y, 0);
                var to = new Vector3((float)trip.To - WindowSnowPlowArt.BladeTip, y, 0);
                double portionRemaining = (trip.To - position) / (trip.To - trip.From);
                _plow.StopAnimation("Offset");
                _plow.Offset = from;
                using var animation = _compositor.CreateVector3KeyFrameAnimation();
                using var linear = _compositor.CreateLinearEasingFunction();
                animation.Duration = TimeSpan.FromSeconds(Math.Max(.016, trip.Duration * portionRemaining));
                animation.InsertKeyFrame(0, from, linear);
                animation.InsertKeyFrame(1, to, linear);
                _plow.StartAnimation("Offset", animation);
                foreach (var wheel in _plowWheels)
                {
                    float angle = (float)position / wheel.Radius;
                    wheel.Group.StopAnimation("RotationAngle");
                    wheel.Group.RotationAngle = angle;
                    using var spin = _compositor.CreateScalarKeyFrameAnimation();
                    spin.Duration = animation.Duration;
                    spin.InsertKeyFrame(0, angle, linear);
                    spin.InsertKeyFrame(1, (float)trip.To / wheel.Radius, linear);
                    wheel.Group.StartAnimation("RotationAngle", spin);
                }
                _plow.IsVisible = true;
            }
        }
        else StopPlow();
    }

    private void StopPlow()
    {
        if (_animatedJourney == 0) return;
        _plow.StopAnimation("Offset");
        foreach (var wheel in _plowWheels) wheel.Group.StopAnimation("RotationAngle");
        _plow.IsVisible = false;
        _animatedJourney = 0;
    }

    private void DrawSprites(List<(SpriteVisual Sprite, WindowSnowField.Mark? Last)> sprites, int offset, int count, CompositionBrush brush)
    {
        var marks = _field.Marks;
        for (int i = sprites.Count; i < count; ++i)
        {
            var sprite = _compositor.CreateSpriteVisual();
            sprite.Brush = brush;
            _root.Children.InsertBelow(sprite, _sculpt.Layer);
            sprites.Add((sprite, null));
        }

        for (int i = 0; i < sprites.Count; ++i)
        {
            var (sprite, last) = sprites[i];
            if (i >= count)
            {
                if (last.HasValue) { sprite.IsVisible = false; sprites[i] = (sprite, null); }
                continue;
            }
            var m = marks[offset + i];
            if (m == last) continue;
            if (last?.Width != m.Width || last?.Height != m.Height)
                sprite.Size = new Vector2((float)m.Width, (float)m.Height);
            if (last?.X != m.X || last?.Y != m.Y)
                sprite.Offset = new Vector3((float)m.X, (float)m.Y, 0);
            if (!last.HasValue) sprite.IsVisible = true;
            sprites[i] = (sprite, m);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sculpt.Dispose();
        Native.DestroyWindow(_handle);
        foreach (var slot in _moving.Concat(_settled)) slot.Sprite.Dispose();
        _moving.Clear();
        _settled.Clear();
        _plow.Dispose();
        foreach (var part in _plowParts) part.Dispose();
        _plowParts.Clear();
        _root.Dispose();
        _flake.Dispose();
        _snow.Dispose();
        _target.Dispose();
    }

    internal readonly record struct Fullscreen(bool Exclusive, Rect? Foreground)
    {
        internal bool Covers(Rect monitor)
        {
            if (Exclusive) return true;
            return Foreground is { } f && f.Left <= monitor.Left + 1 && f.Top <= monitor.Top + 1 &&
                f.Right >= monitor.Right - 1 && f.Bottom >= monitor.Bottom - 1;
        }
    }

    internal static Fullscreen ForegroundFullscreen()
    {
        if (Native.SHQueryUserNotificationState(out int state) == 0 && state is 3 or 4)
            return new Fullscreen(true, null);
        var h = Native.GetForegroundWindow();
        if (h == 0) return default;
        Native.GetWindowThreadProcessId(h, out uint pid);
        if (pid == (uint)Environment.ProcessId || Native.ClassName(h) is "Progman" or "WorkerW" or "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return default;
        const int Wscaption = 0x00C00000;
        if (Native.IsZoomed(h) && (Native.GetWindowLong(h, -16) & Wscaption) == Wscaption)
            return default; // a maximized app is not a game; its resize borders often overlap the monitor
        if (DwmRect(h, 9, out var r, 16) != 0 && !Native.GetWindowRect(h, out r)) return default;
        return r.Right > r.Left && r.Bottom > r.Top
            ? new Fullscreen(false, new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)) : default;
    }

    private delegate bool EnumProc(nint hwnd, nint context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc fn, nint context);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmRect(nint h, int attr, out Native.RECT rect, int length);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmNumber(nint h, int attr, out int value, int length);

    internal static WindowSnowField.Window[] Snapshot()
    {
        var found = new List<WindowSnowField.Window>(32);
        var shell = new HashSet<string>(StringComparer.Ordinal)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "tooltips_class32", "#32768"
        };
        EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == (uint)Environment.ProcessId || pid == 0 || shell.Contains(Native.ClassName(h))) return true;
            int style = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            if ((style & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE)) != 0) return true;
            if (DwmNumber(h, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            if (DwmRect(h, 9, out var r, 16) != 0 && !Native.GetWindowRect(h, out r)) return true;
            if (r.Right - r.Left < 84 || r.Bottom - r.Top < 50) return true;
            found.Add(new WindowSnowField.Window(h, new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)));
            return found.Count < 96;
        }, 0);
        return found.ToArray();
    }
}
