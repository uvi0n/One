using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class MainWindow
{
    private DispatcherTimer? _edgeStashHover;
    private bool _edgeStashNeedsPointerExit, _edgeStashLeaveHooked;
    private bool EdgeStashed => _settings.EdgeStashOnDrag && _settings.EdgeStashSide is ("left" or "right" or "top");

    private bool TryStashAtEdge()
    {
        if (!_settings.EdgeStashOnDrag || _mode is not (Mode.Compact or Mode.Expanded) || _editMode) return false;
        var c = CursorDip();
        double k = Dpi;
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)(c.X * k), (int)(c.Y * k)));
        var b = screen.Bounds;
        var bounds = new Rect(b.X / k, b.Y / k, b.Width / k, b.Height / k);
        var movement = c - _pressCursor;
        // The pointer can be in the middle of the pill when its leading edge meets the screen.
        // Project the un-clamped compact pill: the existing edge magnet keeps the drawn window inset.
        var compact = PillSize(CompactWidth);
        var dragged = new Rect(_pressWindow.X + movement.X + (Width - compact.Width * UiScale) / 2,
            _pressWindow.Y + movement.Y + IslandTopMargin, compact.Width * UiScale, compact.Height * UiScale);
        var side = EdgeStashTarget(c, movement, bounds, dragged);
        if (side == "") return false;

        // A stash is distinct from a permanent side dock. Restore a normal pill on this monitor
        // just inside the edge it left, without touching unrelated window or desktop settings.
        _settings.EdgeStashSide = side;
        _settings.EdgeStashX = c.X;
        _settings.EdgeStashY = c.Y;
        _settings.Docked = false;
        _settings.Attach = "";
        _settings.AttachAt = null;
        _placeOwner = null;
        var restoreX = Math.Clamp(c.X, bounds.Left + 1, bounds.Right - 1);
        var restoreY = Math.Clamp(c.Y - IslandH / 2, bounds.Top + 12, Math.Max(bounds.Top + 12, bounds.Bottom - IslandH - 12));
        if (_settings.PlacePerApp && _frontApp is { } exe && _settings.AppPlaces.ContainsKey(exe))
            _settings.AppPlaces[exe] = [restoreX, restoreY];
        _settings.CenterX = restoreX;
        _settings.Top = restoreY;
        HideIsland(animate: true);
        return true;
    }

    internal static string EdgeStashTarget(Point cursor, Vector movement, Rect screen, Rect? dragged = null)
    {
        const double strip = 34, contact = 10, distance = 24;
        var candidates = new List<(double Distance, string Side)>(3);
        if (movement.X <= -distance && (cursor.X - screen.Left <= strip ||
            dragged is { } left && left.Left - screen.Left <= contact))
            candidates.Add((Math.Abs(cursor.X - screen.Left), "left"));
        if (movement.X >= distance && (screen.Right - cursor.X <= strip ||
            dragged is { } right && screen.Right - right.Right <= contact))
            candidates.Add((Math.Abs(screen.Right - cursor.X), "right"));
        if (movement.Y <= -distance && (cursor.Y - screen.Top <= strip ||
            dragged is { } top && top.Top - screen.Top <= contact))
            candidates.Add((Math.Abs(cursor.Y - screen.Top), "top"));
        return candidates.Count == 0 ? "" : candidates.MinBy(x => x.Distance).Side;
    }

    private bool PlaceEdgeStash()
    {
        if (!EdgeStashed) return false;
        double k = Dpi;
        var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)(_settings.EdgeStashX * k), (int)(_settings.EdgeStashY * k)));
        var b = screen.Bounds;
        double left = b.Left / k, right = b.Right / k, top = b.Top / k, bottom = b.Bottom / k;
        bool side = _settings.EdgeStashSide != "top";
        Handle.Width = 150;
        Handle.Height = 20;
        Handle.Margin = new Thickness(0, side ? 65 : 0, 0, 0);
        Handle.RenderTransformOrigin = new Point(.5, .5);
        Handle.RenderTransform = side
            ? new RotateTransform(_settings.EdgeStashSide == "left" ? -90 : 90)
            : Transform.Identity;
        // The small rounded handle is inset from the edge by only a few DIP. Its
        // larger transparent hit area is clipped at the monitor edge.
        double x = side
            ? (_settings.EdgeStashSide == "left" ? left + 10 : right - 10)
            : Math.Clamp(_settings.EdgeStashX, left + 75, Math.Max(left + 75, right - 75));
        double y = side
            ? Math.Clamp(_settings.EdgeStashY, top + 75, Math.Max(top + 75, bottom - 75)) - 75
            : top;
        if (!_edgeStashLeaveHooked)
        {
            _edgeStashLeaveHooked = true;
            Handle.MouseLeave += (_, _) => _edgeStashNeedsPointerExit = false;
        }
        // A drop directly on the handle causes MouseEnter as the handle appears.
        // Don't undo the drop until the user actually moves away and hovers it again.
        _edgeStashNeedsPointerExit = EdgeStashHandleBounds(x, y, side).Contains(CursorDip());
        MoveWindow(x - Width / 2, y);
        return true;
    }

    internal static Rect EdgeStashHandleBounds(double centerX, double top, bool side) =>
        side ? new Rect(centerX - 10, top, 20, 150) : new Rect(centerX - 75, top, 150, 20);

    private string ResetEdgeStash()
    {
        string side = _settings.EdgeStashSide;
        _settings.EdgeStashSide = "";
        _edgeStashHover?.Stop();
        _edgeStashNeedsPointerExit = false;
        Handle.RenderTransform = Transform.Identity;
        Handle.Margin = default;
        if (side.Length > 0) UpdateEdge();
        return side;
    }

    private void StartEdgeStashHover()
    {
        if (!EdgeStashed || !_hidden || _fullscreenHidden || _edgeStashNeedsPointerExit) return;
        if (_edgeStashHover == null)
        {
            _edgeStashHover = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(180) };
            _edgeStashHover.Tick += (_, _) =>
            {
                _edgeStashHover.Stop();
                if (EdgeStashed && _hidden && !_fullscreenHidden && Handle.IsMouseOver) ShowIsland();
            };
        }
        _edgeStashHover.Start();
    }
}
