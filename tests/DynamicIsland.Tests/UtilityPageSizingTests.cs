using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class UtilityPageSizingTests
{
    [Theory]
    [InlineData(1040, 1, 24, 950)]
    [InlineData(680, 1.3, 32, 432)]
    [InlineData(28, 1, 24, 32)]
    public void HeightBudgetLeavesRoomForFixedChromeAndIslandScale(
        double workArea, double scale, double safeInset, double expected) =>
        Assert.Equal(expected, MainWindow.UtilityPageHeight(workArea, scale, safeInset));

    [Fact]
    public void TallUtilityContentGetsAVerticalScrollRangeWithoutWideningThePage()
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var viewer = new ScrollViewer
                {
                    Width = 600,
                    MaxHeight = MainWindow.UtilityPageHeight(680, 1.3, 32),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                };
                var stack = new StackPanel();
                foreach (var _ in Enumerable.Range(0, 5)) stack.Children.Add(new Border { Height = 140 });
                viewer.Content = stack;
                var available = new Size(viewer.Width, double.PositiveInfinity);
                viewer.Measure(available);
                viewer.Arrange(new Rect(viewer.DesiredSize));
                viewer.UpdateLayout();
                Assert.Equal(600, viewer.DesiredSize.Width);
                Assert.InRange(viewer.DesiredSize.Height, 400, 432);
                Assert.True(viewer.ScrollableHeight >= 268);
                Assert.Equal(0, viewer.ScrollableWidth);

                viewer.Content = new Border { Height = 200 };
                viewer.Measure(available);
                viewer.Arrange(new Rect(viewer.DesiredSize));
                viewer.UpdateLayout();
                Assert.Equal(200, viewer.DesiredSize.Height);
                Assert.Equal(0, viewer.ScrollableHeight);
            }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        failure?.Throw();
    }
}
