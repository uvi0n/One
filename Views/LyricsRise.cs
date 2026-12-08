using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DynamicIsland.Views;

// Layout stays unchanged. Existing lines start on their preceding baselines;
// only their render transforms move, and no work is done between cues.
internal sealed class LyricsRise(Grid viewport, TextBlock departing, params TextBlock[] rows)
{
    private int _epoch;

    internal static TimeSpan Duration(double nextMs, int desiredMs = Services.Settings.DefaultLyricsMotionMs) =>
        TimeSpan.FromMilliseconds(double.IsNaN(nextMs) || nextMs < 100 ? 0 :
            Math.Min(Math.Clamp(desiredMs, 0, Services.Settings.MaxLyricsMotionMs), nextMs * .8));

    internal void Set(string[] text, TimeSpan duration)
    {
        bool move = duration > TimeSpan.Zero && viewport.ActualWidth > 0;
        var oldY = move ? rows.Select(Top).ToArray() : [];
        string oldTop = move ? rows[0].Text : "";
        Stop();
        for (int i = 0; i < rows.Length; i++) rows[i].Text = text[i];
        if (!move) return;

        viewport.UpdateLayout();
        var newY = rows.Select(Top).ToArray();
        int epoch = _epoch;
        Action finished = () => { if (_epoch == epoch) Stop(); };
        double lineStep = Math.Clamp(newY[^1] - newY[^2], 12, 32);
        for (int i = 0; i < rows.Length; i++)
        {
            if (string.IsNullOrEmpty(text[i])) continue;
            bool incoming = i == rows.Length - 1;
            double from = incoming ? lineStep : Math.Clamp(oldY[i + 1] - newY[i], 0, 64);
            Slide(rows[i], from, 0, duration, i == 1 ? finished : null);
            if (incoming)
                rows[i].BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop });
        }
        departing.Text = oldTop;
        if (string.IsNullOrEmpty(oldTop)) return;
        departing.Width = Math.Max(0, rows[0].ActualWidth);
        Canvas.SetTop(departing, oldY[0]);
        departing.Visibility = Visibility.Visible;
        Slide(departing, 0, -Math.Max(12, rows[0].ActualHeight), duration);
        departing.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, duration));
    }

    private double Top(TextBlock row) => row.TranslatePoint(new Point(), viewport).Y;

    private static void Slide(TextBlock row, double from, double to, TimeSpan duration, Action? finished = null)
    {
        var offset = new TranslateTransform(0, from);
        row.RenderTransform = offset;
        var motion = new DoubleAnimation(from, to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        if (finished != null) motion.Completed += (_, _) => finished();
        offset.BeginAnimation(TranslateTransform.YProperty, motion);
    }

    internal void Stop()
    {
        _epoch++;
        foreach (var row in rows) Reset(row);
        Reset(departing);
        departing.Visibility = Visibility.Collapsed;
        departing.Text = "";
    }

    private static void Reset(TextBlock row)
    {
        if (row.RenderTransform is TranslateTransform transform && !transform.IsFrozen)
            transform.BeginAnimation(TranslateTransform.YProperty, null);
        row.RenderTransform = Transform.Identity;
        row.BeginAnimation(UIElement.OpacityProperty, null);
    }
}
