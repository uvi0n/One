using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class WindowSnowBuildersTests
{
    private static void Fill(WindowSnowBuilders game)
    {
        for (int i = 0; i < 10; i++) game.Move(90 + i, 8, (_, mass) => mass);
        Assert.Equal(1, game.Progress, 6);
    }

    [Fact]
    public void RollThreeBallsAndStackNearTheSamePoint()
    {
        var game = new WindowSnowBuilders();
        Assert.True(game.Begin());
        Assert.False(game.Begin());
        Assert.False(game.Place(100));
        Assert.False(game.Move(100, 8, (_, _) => 0));
        Assert.Equal(0, game.Progress);
        Fill(game);
        Assert.True(game.Place(100));
        Assert.Equal(100, game.AnchorX);
        Assert.Equal(1, game.Stage);
        Fill(game);
        Assert.False(game.Place(150));
        Assert.True(game.Place(105));
        Fill(game);
        Assert.True(game.Place(100));
        Assert.False(game.Active);
        Assert.Equal(100, Assert.Single(game.Completed));
    }

    [Fact]
    public void CancelRestoresCollectedMassToItsOriginalPositions()
    {
        var game = new WindowSnowBuilders();
        game.Begin();
        Assert.True(game.Move(15, 8, (_, mass) => mass));
        Assert.True(game.Move(22, 6, (_, mass) => mass));
        var refund = new List<(double, double)>();
        game.Cancel((x, mass) => refund.Add((x, mass)));
        Assert.Equal(new[] { (15d, 4d), (22d, 3d) }, refund);
        Assert.Equal(0, game.Progress);
        Assert.False(game.Active);
    }
}
