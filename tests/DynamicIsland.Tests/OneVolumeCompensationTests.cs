using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class OneVolumeCompensationTests
{
    [Theory]
    [InlineData(100, 100, 50, 200)]
    [InlineData(50, 200, 100, 100)]
    [InlineData(50, 200, 25, 400)]
    [InlineData(100, 100, 5, 1600)]
    [InlineData(100, 100, 0, 0)]
    [InlineData(100, 0, 50, 0)]
    public void CompensatesNativeVolumeWithoutChangingTheTarget(int start, int gain, int next, int expected)
    {
        double target = OneVolumeCompensation.Target(start, gain);
        Assert.Equal(expected, OneVolumeCompensation.Gain(next, target));
        Assert.Equal(gain, OneVolumeCompensation.Gain(start, target));
    }
}
