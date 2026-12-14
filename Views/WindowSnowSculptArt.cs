using System.Numerics;
using System.Windows;
using Windows.UI.Composition;
using WinColor = Windows.UI.Color;

namespace DynamicIsland.Views;

/// <summary>Snow sculpting uses only pointer positions. It never intercepts clicks or creates an input hook.</summary>
internal sealed class WindowSnowSculptArt : IDisposable
{
    private readonly WindowSnowBuilders _builder = new();
    private readonly WindowSnowField _field;
    private readonly Compositor _c;
    private readonly List<IDisposable> _materials = [];
    private readonly List<(ShapeVisual Visual, List<IDisposable> Parts)> _finished = [];
    private readonly SpriteVisual _ball;
    private (ShapeVisual Visual, List<IDisposable> Parts)? _stack;
    private int _drawnStage;
    private double _drawnAnchor, _restSeconds;
    private Point? _previous;
    internal ContainerVisual Layer { get; }
    internal bool Active => _builder.Active;

    internal WindowSnowSculptArt(Compositor c, ContainerVisual root, WindowSnowField field)
    {
        _c = c;
        _field = field;
        Layer = c.CreateContainerVisual();
        Layer.Size = root.Size;
        root.Children.InsertAtTop(Layer);
        _ball = c.CreateSpriteVisual();
        _ball.IsVisible = false;
        var brush = c.CreateRadialGradientBrush();
        brush.ColorStops.Add(c.CreateColorGradientStop(0, WinColor.FromArgb(255, 255, 255, 255)));
        brush.ColorStops.Add(c.CreateColorGradientStop(.78f, WinColor.FromArgb(245, 220, 239, 251)));
        brush.ColorStops.Add(c.CreateColorGradientStop(1, WinColor.FromArgb(0, 163, 205, 230)));
        _materials.Add(brush);
        _ball.Brush = brush;
        Layer.Children.InsertAtTop(_ball);
    }

    internal bool Begin()
    {
        _previous = null;
        _restSeconds = 0;
        return _builder.Begin();
    }

    internal void Cancel()
    {
        _builder.Cancel(_field.ReturnFloorSnow);
        _previous = null;
        _restSeconds = 0;
        Refresh();
    }

    internal void Clear()
    {
        _builder.Clear(_field.ReturnFloorSnow);
        _previous = null;
        _restSeconds = 0;
        Refresh();
    }

    internal void Step(Point? pointer, double dt)
    {
        if (!_builder.Active || pointer is not { } p || Math.Abs(p.Y - _field.Floor) > 85)
        {
            _restSeconds = 0;
            _previous = null;
            if (_ball.IsVisible) _ball.IsVisible = false;
            return;
        }

        double x = Math.Clamp(p.X, 33, Math.Max(33, Layer.Size.X - 33));
        var last = _previous ?? p;
        _previous = p;
        double distance = (p - last).Length;
        if (distance > 1.65 && distance < 180)
            _builder.Move(x, distance, _field.TakeFloorSnow);
        if (_builder.Progress >= .999999 && distance < 2)
        {
            _restSeconds += Math.Clamp(dt, 0, .1);
            if (_restSeconds >= .45)
            {
                _builder.Place(x);
                _restSeconds = 0;
            }
        }
        else _restSeconds = 0;
        Refresh();

        if (_builder.Active && _builder.Progress > .02)
        {
            float diameter = (float)(7 + (25 - _builder.Stage * 4) * Math.Sqrt(_builder.Progress));
            _ball.Size = new Vector2(diameter, diameter);
            _ball.Offset = new Vector3((float)x - diameter / 2, (float)_field.Floor - diameter, 0);
            _ball.IsVisible = true;
        }
        else if (_ball.IsVisible) _ball.IsVisible = false;
    }

    private void Refresh()
    {
        var anchor = _builder.AnchorX;
        int stage = anchor.HasValue && _builder.Active ? _builder.Stage : 0;
        if (stage != _drawnStage || (anchor.HasValue && stage > 0 && _drawnAnchor != anchor.Value))
        {
            if (_stack is { } old) Remove(old);
            _stack = stage > 0 && anchor is { } x ? DrawMan(x, stage) : null;
            _drawnStage = stage;
            _drawnAnchor = anchor ?? 0;
        }
        while (_finished.Count > _builder.Completed.Count)
        {
            Remove(_finished[^1]);
            _finished.RemoveAt(_finished.Count - 1);
        }
        while (_finished.Count < _builder.Completed.Count)
            _finished.Add(DrawMan(_builder.Completed[_finished.Count], 3));
        if (!_builder.Active && _ball.IsVisible) _ball.IsVisible = false;
    }

    private (ShapeVisual Visual, List<IDisposable> Parts) DrawMan(double x, int stages)
    {
        var parts = new List<IDisposable>();
        var art = _c.CreateShapeVisual();
        art.Size = new Vector2(68, 87);
        art.Offset = new Vector3((float)x - 34, (float)_field.Floor - 84, 0);
        void Paint(CompositionGeometry g, byte r, byte b, byte l, byte a = 255)
        {
            var fill = _c.CreateColorBrush(WinColor.FromArgb(a, r, b, l));
            var shape = _c.CreateSpriteShape(g);
            shape.FillBrush = fill;
            art.Shapes.Add(shape);
            parts.Add(g); parts.Add(fill); parts.Add(shape);
        }
        void Ellipse(float cx, float cy, float rx, float ry, byte r, byte g, byte b, byte a = 255)
        {
            var geo = _c.CreateEllipseGeometry();
            geo.Center = new Vector2(cx, cy); geo.Radius = new Vector2(rx, ry); Paint(geo, r, g, b, a);
        }
        void Box(float x0, float y, float w, float h, float radius, byte r, byte g, byte b)
        {
            var geo = _c.CreateRoundedRectangleGeometry();
            geo.Offset = new Vector2(x0, y); geo.Size = new Vector2(w, h); geo.CornerRadius = new Vector2(radius);
            Paint(geo, r, g, b);
        }
        Ellipse(34, 81, 26, 4, 109, 145, 177, 80);
        Ellipse(34, 65, 24, 18, 194, 222, 241);
        Ellipse(31, 62, 18, 15, 239, 251, 255);
        Ellipse(26, 55, 9, 5, 255, 255, 255, 205);
        if (stages >= 2)
        {
            Ellipse(34, 44, 18, 14, 194, 222, 241);
            Ellipse(32, 41, 15, 11, 243, 251, 255);
            Ellipse(34, 43, 2, 2, 45, 54, 65);
            Ellipse(35, 51, 2, 2, 45, 54, 65);
        }
        if (stages >= 3)
        {
            Box(20, 32, 29, 6, 3, 184, 47, 59);
            Box(42, 34, 6, 13, 2, 212, 65, 66);
            Ellipse(34, 23, 14, 12, 208, 230, 245);
            Ellipse(32, 22, 12, 10, 248, 252, 255);
            Ellipse(29, 22, 1.6f, 1.8f, 36, 44, 54);
            Ellipse(38, 22, 1.6f, 1.8f, 36, 44, 54);
            Box(34, 25, 12, 3, 1, 237, 130, 45);
            Box(20, 12, 29, 4, 1, 38, 48, 65);
            Box(26, 3, 18, 12, 2, 37, 49, 65);
            Box(26, 10, 18, 2, 0, 197, 50, 67);
        }
        Layer.Children.InsertBelow(art, _ball);
        return (art, parts);
    }

    private void Remove((ShapeVisual Visual, List<IDisposable> Parts) item)
    {
        Layer.Children.Remove(item.Visual);
        item.Visual.Dispose();
        foreach (var part in item.Parts) part.Dispose();
    }

    public void Dispose()
    {
        Clear();
        _ball.Dispose();
        Layer.Dispose();
        foreach (var material in _materials) material.Dispose();
    }
}
