using System.Diagnostics;
using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    private readonly Dictionary<string, WindowSnowOverlay> _windowSnow = new(StringComparer.OrdinalIgnoreCase);
    private long _nextSnowMonitorCheck, _nextSnowWindowCheck, _nextSnowFullscreenCheck, _snowQualityUntil;
    private WindowSnowOverlay.Fullscreen _snowFullscreen;
    private bool _windowSnowDragging;
    private WindowSnowEvents? _snowEvents;
    private bool WindowSnowOn => _newYearOn && _settings.NewYearWindowSnow && !Lite;

    private bool StepWindowSnow(bool enabled, double dt)
    {
        if (!WindowSnowOn) return false;
        if (!enabled)
        {
            foreach (var overlay in _windowSnow.Values) overlay.Display(false, HideFromCapture);
            return _windowSnow.Count != 0;
        }

        _snowEvents ??= new WindowSnowEvents();
        long tick = Environment.TickCount64;
        long start = Stopwatch.GetTimestamp();
        if (tick >= _nextSnowMonitorCheck)
        {
            _nextSnowMonitorCheck = tick + 2200;
            var monitors = System.Windows.Forms.Screen.AllScreens.Take(8).ToArray();
            var present = monitors.Select(s => s.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string key in _windowSnow.Keys.Where(key => !present.Contains(key)).ToArray())
            {
                _windowSnow[key].Dispose();
                _windowSnow.Remove(key);
            }
            foreach (var monitor in monitors)
            {
                var b = monitor.Bounds;
                var area = new Rect(b.X, b.Y, b.Width, b.Height);
                var floor = monitor.WorkingArea.Bottom - 1;
                if (_windowSnow.TryGetValue(monitor.DeviceName, out var current))
                {
                    if (current.Bounds == area && current.Floor == floor) continue;
                    current.Dispose();
                    _windowSnow.Remove(monitor.DeviceName);
                }
                if (WindowSnowOverlay.Create(area, floor) is { } overlay)
                {
                    _windowSnow.Add(monitor.DeviceName, overlay);
                    _nextSnowWindowCheck = 0;
                }
            }
        }

        if (_windowSnow.Count == 0) return false;
        if (tick >= _nextSnowFullscreenCheck)
        {
            _nextSnowFullscreenCheck = tick + 220;
            _snowFullscreen = WindowSnowOverlay.ForegroundFullscreen();
        }
        Point? brush = (_settings.NewYearSnowCursor || _windowSnow.Values.Any(w => w.IsSculpting)) && Native.GetCursorPos(out var xy)
            ? new Point(xy.X, xy.Y) : null;

        bool mouseHeld = Native.KeyDown(0x01);
        if (mouseHeld != _windowSnowDragging) { _windowSnowDragging = mouseHeld; _nextSnowWindowCheck = 0; }
        var active = _windowSnow.Values.Where(w => !_snowFullscreen.Covers(w.Bounds)).ToArray();
        if (active.Length > 0 && tick >= _nextSnowWindowCheck && (_snowEvents.ReadChange() || tick >= _nextSnowWindowCheck + 900))
        {
            _nextSnowWindowCheck = tick + (mouseHeld ? 45 : 120);
            var windows = WindowSnowOverlay.Snapshot();
            foreach (var overlay in active) overlay.UpdateWindows(windows, tick / 1000.0);
        }

        if (active.Length > 0 && _snowfall != null) CloseSnowfall();
        bool light = _settings.NewYearSnowfallLight || tick < _snowQualityUntil;
        foreach (var overlay in _windowSnow.Values)
        {
            overlay.Display(active.Contains(overlay), HideFromCapture);
            overlay.Step(dt, light, brush, _settings.NewYearSnowPlow ? _settings.NewYearSnowPlowSeconds : 0,
                _settings.NewYearSnowPlowMode, _settings.NewYearSnowPlowSpeed, _settings.NewYearSnowPlowThreshold,
                frameTime: tick / 1000.0, sweep: _settings.NewYearSnowCursor);
        }
        if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 13)
            _snowQualityUntil = tick + 2500;

        var box = IslandOnScreen();
        var p = box.IsEmpty ? (Point?)null : new Point((box.Left + box.Width / 2) * Dpi, (box.Top + box.Height / 2) * Dpi);
        MagCapture.Also = p is { } at ? active.FirstOrDefault(w => w.Bounds.Contains(at))?.Handle ?? 0 : 0;
        return true;
    }

    private void ToggleSnowSculpt()
    {
        var building = _windowSnow.Values.FirstOrDefault(w => w.IsSculpting);
        if (building != null) { building.CancelSculpt(); return; }
        if (!Native.GetCursorPos(out var cursor)) return;
        var where = new Point(cursor.X, cursor.Y);
        var overlay = _windowSnow.Values.FirstOrDefault(w => w.Bounds.Contains(where));
        if (overlay != null && overlay.BeginSculpt())
            ShowToast("❄", L.T("Лепим снеговика"), L.T("Веди курсором по нижнему сугробу. Пауза ставит ком; второй и третий ставь над первым."));
        else ShowToast("❄", L.T("Лепить пока не получится"), L.T("Включи снег на окнах и под ними; на одном экране можно слепить до шести снеговиков."));
    }

    private void ClearSnowSculptures()
    {
        foreach (var overlay in _windowSnow.Values) overlay.ClearSnowmen();
    }

    private void CloseWindowSnow()
    {
        _snowEvents?.Dispose();
        _snowEvents = null;
        if (_windowSnow.Count > 0 && _snowfall == null) MagCapture.Also = 0;
        foreach (var overlay in _windowSnow.Values) overlay.Dispose();
        _windowSnow.Clear();
        _nextSnowMonitorCheck = _nextSnowWindowCheck = _nextSnowFullscreenCheck = _snowQualityUntil = 0;
    }
}
