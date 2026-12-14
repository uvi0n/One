using DynamicIsland.Services;
using Xunit;
namespace DynamicIsland.Tests;
public class IslandTransitionTests
{
    [Theory]
    [InlineData(-5, false, false, 0)]
    [InlineData(0, true, false, 0)]
    [InlineData(360, false, false, 360)]
    [InlineData(360, true, false, 281)]
    [InlineData(360, false, true, 0)]
    [InlineData(900, false, false, 700)]
    public void EffectiveDuration(int input, bool fast, bool reduced, int expected)
        => Assert.Equal(expected, IslandTransition.Duration(input, fast, reduced));

    [Fact]
    public void GentlerWindowMovementAtLongerDurations()
        => Assert.True(IslandTransition.Frequency(600) < IslandTransition.Frequency(240));
    [Fact]
    public void ReversalKeepsPositionAndFinishesAtLatestTarget()
    {
        double f = IslandTransition.Frequency(IslandTransition.DefaultMs);
        var spring = new Spring(40) { Stiffness = f*f, Damping = 1.88*f, Target = 700 };
        for (int i = 0; i < 4; ++i) spring.Step(1d/60);
        var interrupted = spring.Value;
        spring.Target = 45;
        Assert.Equal(interrupted, spring.Value);
        Assert.InRange(interrupted, 40.1, 699);
        for (int i = 0; i < 150; ++i) spring.Step(1d/60);
        Assert.Equal(45d, spring.Value);
    }

    [Fact]
    public void OldPreferencesUseGentleDefaultAndNewValueRoundTrips()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!;
        Assert.Equal(IslandTransition.DefaultMs, old.IslandTransitionMs);
        old.IslandTransitionMs = 540;
        Assert.Equal(540, System.Text.Json.JsonSerializer.Deserialize<Settings>(
            System.Text.Json.JsonSerializer.Serialize(old))!.IslandTransitionMs);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void LayoutSpringFollowsTheSameCurveAtDifferentRefreshRates(int hz)
    {
        const double frequency = 12;
        var spring = new Spring(36) { Stiffness = frequency * frequency, Target = 436 };
        for (int i = 0; i < hz / 6; i++) spring.StepMonotonic(1d / hz);
        double seconds = (hz / 6) / (double)hz;
        Assert.Equal(436 - 400 * (1 + frequency * seconds) * Math.Exp(-frequency * seconds), spring.Value, 8);
    }

    [Fact]
    public void LayoutSpringReversesWithoutOvershootingAndSettles()
    {
        var spring = new Spring(36) { Stiffness = 144, Target = 436 };
        for (int i = 0; i < 10; i++) spring.StepMonotonic(1d / 60);
        double previous = spring.Value;
        spring.Target = 36;
        Assert.Equal(previous, spring.Value);
        for (int i = 0; i < 240; i++)
        {
            spring.StepMonotonic(1d / 144);
            Assert.InRange(spring.Value, 36, previous);
            previous = spring.Value;
        }
        Assert.Equal(36d, spring.Value);
        Assert.Equal(0d, spring.Velocity);
    }
}
