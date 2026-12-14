using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class OneMixRoutePolicyTests
{
    [Fact]
    public void RestoresExactPreviousRouteIncludingWindowsDefault()
    {
        string[] live = ["Realtek", "Realtek"];
        Assert.True(OneMixRoutePolicy.Restore("Realtek", [null!, "Logitech"], i => live[i], (i, id) => live[i] = id));
        Assert.Null(live[0]);
        Assert.Equal("Logitech", live[1]);
    }

    [Fact]
    public void DoesNotOverwriteAnOutputChangedByTheUser()
    {
        string[] live = ["Another device", "Realtek"];
        Assert.True(OneMixRoutePolicy.Restore("Realtek", ["old0", "old1"], i => live[i], (i, id) => live[i] = id));
        Assert.Equal(["Another device", "old1"], live);
    }

    [Fact]
    public void KeepsFailedRoleRecoverableAndCompletesTheOther()
    {
        string[] live = ["Realtek", "Realtek"];
        Assert.False(OneMixRoutePolicy.Restore("Realtek", ["old0", "old1"], i => live[i], (i, id) =>
        {
            if (i == 0) throw new InvalidOperationException();
            live[i] = id;
        }));
        Assert.Equal(["Realtek", "old1"], live);
        Assert.True(OneMixRoutePolicy.Restore("Realtek", ["old0", "old1"], i => live[i], (i, id) => live[i] = id));
        Assert.Equal(["old0", "old1"], live);
    }
}
