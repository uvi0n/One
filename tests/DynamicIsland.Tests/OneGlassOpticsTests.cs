using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class OneGlassOpticsTests
{
    [Fact]
    public void FringeIsStableAtRestAndUnderReducedMotion()
    {
        Assert.Equal(-0.8, OneGlassOptics.Fringe(0, 0, 0, 0, false));
        Assert.Equal(-0.8, OneGlassOptics.Fringe(8, 8, 8, 8, false));
        Assert.Equal(-0.8, OneGlassOptics.Fringe(0, 900, 0, 0, true));
        Assert.Equal(-0.8, OneGlassOptics.Fringe(double.NaN, 900, 0, 0, false));
    }

    [Fact]
    public void FringeFollowsMovementButCannotExceedTheRimBudget()
    {
        Assert.Equal(-1.3, OneGlassOptics.Fringe(900, 0, 0, 0, false));
        Assert.Equal(-1.3, OneGlassOptics.Fringe(0, -450, 0, 0, false));
        Assert.Equal(-1.3, OneGlassOptics.Fringe(0, 0, -450, 0, false));
        Assert.Equal(-2.0, OneGlassOptics.Fringe(0, 90000, 0, 0, false));
    }

    [Fact]
    public void RimLightFacesThePointerWithoutAffectingNonHoveringGlass()
    {
        var left = OneGlassOptics.RimLight(300, 100, 0, 50, true);
        var right = OneGlassOptics.RimLight(300, 100, 300, 50, true);
        Assert.Equal((-1d, 0d, 0.2), left);
        Assert.Equal((1d, 0d, 0.2), right);
        Assert.Equal((-0.3, -0.95, 0.1), OneGlassOptics.RimLight(300, 100, 300, 50, false));
        Assert.Equal((-0.3, -0.95, 0.1), OneGlassOptics.RimLight(300, 100, 301, 50, true));
        Assert.Equal((-0.3, -0.95, 0.1), OneGlassOptics.RimLight(0, 0, 0, 0, true));
    }
}
