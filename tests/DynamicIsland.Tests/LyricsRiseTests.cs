using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class LyricsRiseTests
{
    [Theory]
    [InlineData(80, 0)]
    [InlineData(150, 120)]
    [InlineData(2000, 700)]
    public void AnimationFitsBeforeTheNextCue(double interval, double expected) =>
        Assert.Equal(expected, LyricsRise.Duration(interval).TotalMilliseconds);

    [Theory]
    [InlineData(0,0)]
    [InlineData(450,450)]
    [InlineData(1200,1200)]
    [InlineData(5000,1200)]
    public void AnimationHonorsTheSetting(int desired, double expected) =>
        Assert.Equal(expected, LyricsRise.Duration(5000, desired).TotalMilliseconds);

    [Fact]
    public void SequentialLyricsRiseFromTheOldBaselinesAndResetOnSeek()
    {
        ExceptionDispatchInfo? error = null;
        var test = new Thread(() =>
        {
            try
            {
                var root = new Grid { ClipToBounds = true };
                var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var rows = new[] { 11.5, 15, 12, 11.5 }.Select(size => new TextBlock { FontSize = size }).ToArray();
                rows[1].Margin = new Thickness(0,8,0,8);
                foreach(var row in rows) column.Children.Add(row);
                root.Children.Add(column);
                var canvas = new Canvas();
                root.Children.Add(canvas);
                var ghost = new TextBlock();
                canvas.Children.Add(ghost);
                var rise = new LyricsRise(root, ghost, rows);
                rise.Set(["previous","current","next","after next"], TimeSpan.Zero);
                root.Measure(new Size(400,200));
                root.Arrange(new Rect(0,0,400,200));
                double previousNext = rows[2].TranslatePoint(new Point(), root).Y;
                double previousCurrent = rows[1].TranslatePoint(new Point(), root).Y;
                rise.Set(["current","next","after next","new"], TimeSpan.FromMilliseconds(225));
                Assert.Equal("previous", ghost.Text);
                Assert.Equal(Visibility.Visible, ghost.Visibility);
                Assert.Equal("next", rows[1].Text);
                var shift = Assert.IsType<TranslateTransform>(rows[1].RenderTransform);
                Assert.True(shift.HasAnimatedProperties);
                Assert.Equal(previousNext - previousCurrent, (double)shift.GetAnimationBaseValue(TranslateTransform.YProperty), 3);
                Assert.True(((TranslateTransform)rows[3].RenderTransform).Y > 0);
                rise.Set(["jump","seek","later","last"], TimeSpan.Zero);
                Assert.Equal(Visibility.Collapsed, ghost.Visibility);
                Assert.All(rows, row => Assert.True(row.RenderTransform.Value.IsIdentity));
                Assert.Equal("seek", rows[1].Text);
            }
            catch(Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        test.SetApartmentState(ApartmentState.STA);
        test.Start();
        Assert.True(test.Join(TimeSpan.FromSeconds(10)));
        error?.Throw();
    }
}
