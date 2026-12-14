using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class OneProfileIsolationTests
{
    [Theory]
    [InlineData(true, "OnePreview", "uvi0n.One.Preview.SingleInstance", "uvi0n.One.Preview")]
    [InlineData(false, "uvi0n.One", "uvi0n.One.SingleInstance", "uvi0n.One")]
    public void OneNeverUsesAnAtollProfileOrLock(bool preview, string folder, string mutex, string run)
    {
        Assert.Equal(folder, OneProfile.DirectoryFor(preview));
        Assert.Equal(mutex, OneProfile.MutexFor(preview));
        Assert.Equal(run, OneProfile.RunValueFor(preview));
    }
}
