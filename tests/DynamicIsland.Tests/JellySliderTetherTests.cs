using System.Windows;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class JellySliderTetherTests
{
    [Theory]
    [InlineData(-480, 32, 8, 15)]
    [InlineData(480, 32, 8, 15)]
    [InlineData(160, 36, 7, 16)]
    [InlineData(-160, 19, 9, 12)]
    [InlineData(140, 11, 10, 9)]
    [InlineData(-200, 1, 10, 7.5)]
    public void FastDragStillDrawsTheMetaballBridge(double dx, double dy, double thumbR, double dropR)
    {
        var thumb = new Point(250, 12);
        var unconstrained = new Point(thumb.X + dx, thumb.Y - dy);
        Assert.Null(Goo.Neck(thumb, thumbR, unconstrained, dropR));
        var drop = JellySlider.TetherDrop(thumb, thumbR, unconstrained, dropR);
        var bridge = Goo.Neck(thumb, thumbR, drop, dropR);
        Assert.NotNull(bridge);
        Assert.True(bridge.FillContains(thumb + (drop - thumb) * .5));
        Assert.Equal(Math.Sign(dx), Math.Sign(drop.X - thumb.X));
    }

    [Fact]
    public void RestingAndGentlyTiltedShapeAreUnchanged()
    {
        var thumb = new Point(250, 12);
        Assert.Equal(new Point(250, -20), JellySlider.TetherDrop(thumb, 11.6, new Point(250, -20), 15));
        Assert.Equal(new Point(258, -20), JellySlider.TetherDrop(thumb, 11.6, new Point(258, -20), 15));
        Assert.Equal(thumb, JellySlider.TetherDrop(thumb, 10, thumb, 7.5));
    }
}
