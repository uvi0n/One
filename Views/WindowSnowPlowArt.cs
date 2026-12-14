using System.Numerics;
using Windows.UI.Composition;
using WinColor = Windows.UI.Color;

namespace DynamicIsland.Views;

/// <summary>Original vector side view of a compact municipal tractor, oriented toward screen right.</summary>
internal static class WindowSnowPlowArt
{
    internal const float Width = 104, Height = 52, Baseline = 49, BladeTip = 102;

    internal readonly record struct Wheel(CompositionContainerShape Group, float Radius);

    internal static ShapeVisual Create(Compositor compositor, List<IDisposable> resources, List<Wheel> wheels)
    {
        var art = compositor.CreateShapeVisual();
        art.Size = new Vector2(Width, Height);
        art.IsVisible = false;
        var brushes = new Dictionary<uint, CompositionColorBrush>();
        Action<CompositionShape> addShape = art.Shapes.Add;

        void Paint(CompositionGeometry geometry, uint color, float angle = 0, Vector2 center = default)
        {
            if (!brushes.TryGetValue(color, out var fill))
            {
                fill = compositor.CreateColorBrush(WinColor.FromArgb((byte)(color >> 24), (byte)(color >> 16),
                    (byte)(color >> 8), (byte)color));
                resources.Add(fill);
                brushes.Add(color, fill);
            }
            var shape = compositor.CreateSpriteShape(geometry);
            shape.FillBrush = fill;
            if (angle != 0) { shape.CenterPoint = center; shape.RotationAngle = angle; }
            addShape(shape);
            resources.Add(geometry); resources.Add(shape);
        }
        void Box(float x, float y, float w, float h, float radius, uint color, float angle = 0, Vector2 center = default)
        {
            var g = compositor.CreateRoundedRectangleGeometry();
            g.Offset = new Vector2(x, y); g.Size = new Vector2(w, h); g.CornerRadius = new Vector2(radius);
            Paint(g, color, angle, center);
        }
        void Disc(float x, float y, float rx, float ry, uint color)
        {
            var g = compositor.CreateEllipseGeometry();
            g.Center = new Vector2(x, y); g.Radius = new Vector2(rx, ry);
            Paint(g, color);
        }
        void Tire(float x, float y, float radius)
        {
            var group = compositor.CreateContainerShape();
            resources.Add(group);
            group.CenterPoint = new Vector2(x, y);
            var previous = addShape;
            addShape = group.Shapes.Add;
            Disc(x, y, radius, radius, 0xFF131A23);
            Disc(x, y, radius - 1.4f, radius - 1.4f, 0xFF252F3B);
            for (int i = 0; i < 10; i++)
            {
                float a = i * MathF.Tau / 10;
                float px = x + MathF.Cos(a) * (radius - 1.6f), py = y + MathF.Sin(a) * (radius - 1.6f);
                Box(px - 1.3f, py - .65f, 2.6f, 1.3f, .35f, 0xFF46515D, a, new Vector2(px, py));
            }
            float hub = radius * .57f;
            Disc(x, y, hub + .8f, hub + .8f, 0xFF111721);
            Disc(x, y, hub, hub, 0xFFDF712A);
            Disc(x, y, hub * .76f, hub * .76f, 0xFFFF9C49);
            for (int i = 0; i < 5; i++)
            {
                float a = i * MathF.Tau / 5;
                Disc(x + MathF.Cos(a) * hub * .52f, y + MathF.Sin(a) * hub * .52f, .65f, .65f, 0xFF8F461F);
            }
            Disc(x, y, 1.55f, 1.55f, 0xFF455361);
            addShape = previous;
            addShape(group);
            wheels.Add(new Wheel(group, radius));
        }

        // Chassis, engine hood, and cabin; small details are picked out in contrasting values.
        Disc(52, 48, 47, 2.4f, 0x4A0E1824);
        Box(8, 29, 70, 9, 3, 0xFF253241);
        Box(10, 25, 68, 8, 3, 0xFFAB411B);
        Box(7, 23, 24, 6, 2.5f, 0xFFF1782A);
        Box(47, 22, 31, 12, 4, 0xFFF4792A);
        Box(50, 23, 23, 2.4f, 1, 0xFFFFAD61);
        Box(73, 24, 5, 9, 1.3f, 0xFF23303D);
        Box(73, 24, 4, 2.5f, .7f, 0xFFFFE686);
        for (int i = 0; i < 3; i++) Box(62 + i * 2.5f, 27, 1.15f, 4, .45f, 0xFF703721);
        Box(21, 6, 28, 25, 4, 0xFF202C3A);
        Box(23, 8, 23, 15, 2.6f, 0xFF386784);
        Box(24, 9, 10.2f, 12.5f, 1.3f, 0xFF5090AD);
        Box(35.5f, 9, 9.5f, 12.5f, 1.2f, 0xFF5786A5);
        Box(36, 10, 7.5f, 1.15f, .45f, 0xFFA3CEE0, -.3f, new Vector2(39, 10));
        Box(22, 22, 24, 7, 1.5f, 0xFFEB7227);
        Box(24, 24, 19, .9f, .45f, 0xFFFFA756);
        Box(39, 25.5f, 4.5f, 1.1f, .5f, 0xFF203140);
        Box(19, 5, 32, 4, 1.8f, 0xFFFA8938);
        Box(30, 2, 6, 4, 1.4f, 0xFFFFD35C);
        Box(46, 11, 6, 2.1f, .8f, 0xFF273647);
        Box(51, 10, 2.8f, 3.5f, .8f, 0xFF82ACC0);
        Box(52, 19, 2.5f, 4, .9f, 0xFF2C3540);
        Box(31, 34, 17, 3.5f, 1, 0xFF5C6873);

        Tire(22, 36, 13);
        Tire(65, 40, 9);
        Box(7.5f, 24, 27, 4.7f, 2.25f, 0xFFFF9242);
        Box(54, 29, 21, 3.4f, 1.5f, 0xFFDF621F);

        // Raised mounts and a three-tone curved blade silhouette with a pale cutting edge.
        Box(74, 34, 17, 4, 1.5f, 0xFF526879, .24f, new Vector2(74, 36));
        Box(77, 29, 13, 2.5f, 1, 0xFF8398A6, .39f, new Vector2(77, 30));
        Box(88, 27, 10, 20, 4, 0xFF4D6171, -.37f, new Vector2(93, 37));
        Box(90, 26, 9.5f, 19, 4.4f, 0xFF9ABACB, -.37f, new Vector2(94.5f, 35));
        Box(91, 28, 2.6f, 12, 1.2f, 0xFFDCECF4, -.37f, new Vector2(92, 33));
        Box(92, 43, 10, 3.3f, 1.4f, 0xFFD4E5F0);
        Box(96, 27, 2, 4.1f, .7f, 0xFFF7A042);
        return art;
    }
}
