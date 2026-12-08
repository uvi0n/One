using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Views;

public sealed partial class CharacterView
{
    private static readonly Geometry Uvi0nBody = Uvi0nSilhouette();
    private static readonly Brush Uvi0nEyes = Frozen(new SolidColorBrush(Color.FromRgb(28, 30, 35)));
    private static readonly Pen Uvi0nOutline = Uvi0nEdge();
    private static readonly Brush Uvi0nFrost = Frozen(new RadialGradientBrush(
        new GradientStopCollection
        {
            new(Colors.White, 0), new(Color.FromRgb(236, 239, 251), .68),
            new(Color.FromRgb(204, 211, 231), 1)
        })
    {
        Center = new Point(.49, .43), GradientOrigin = new Point(.39, .32), RadiusX = .74, RadiusY = .73
    });

    private static Geometry Uvi0nSilhouette()
    {
        var g = Geometry.Parse("M 38,2 C 44,2 48,4 52,8 C 65,3 76,11 76,24 C 76,27 75,30 74,32 C 87,43 79,60 69,62 C 66,75 52,80 42,71 C 26,77 14,65 18,49 C 7,38 14,22 26,18 C 27,8 32,2 38,2 Z");
        g.Freeze();
        return g;
    }

    private static Pen Uvi0nEdge()
    {
        var p = new Pen(Frozen(new SolidColorBrush(Color.FromRgb(186, 194, 214))), 2)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
        };
        p.Freeze();
        return p;
    }

    private void DrawUvi0n(DrawingContext dc, double cx, double y, CharacterMood mood)
    {
        dc.PushTransform(new MatrixTransform(.25, 0, 0, .25, cx - 11.6, y - 10));
        dc.DrawGeometry(Uvi0nFrost, Uvi0nOutline, Uvi0nBody);
        double moveX = _lookX * 2.2, moveY = _lookY * 1.6;
        Uvi0nEye(dc, 38 + moveX, 37 + moveY, mood);
        Uvi0nEye(dc, 55 + moveX, 37 + moveY, mood);
        dc.Pop();
    }

    private void Uvi0nEye(DrawingContext dc, double x, double y, CharacterMood mood)
    {
        if (mood is CharacterMood.Happy or CharacterMood.Sleep)
        {
            var pen = new Pen(Uvi0nEyes, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, Arc(x - 4.5, y + 1, x + 4.5, y + 1, mood == CharacterMood.Happy ? -4 : 3.5));
            return;
        }
        double open = _measuring ? 1 : 1 - _blink;
        double height = Math.Max(2, 19.5 * open);
        dc.DrawRoundedRectangle(Uvi0nEyes, null, new Rect(x - 5.7, y - height / 2, 11.4, height), 5.6, 5.6);
        if (open > .5) dc.DrawEllipse(Brushes.White, null, new Point(x - .5, y - height * .21), 2.2, 2.4);
    }
}
