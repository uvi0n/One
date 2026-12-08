using Xunit;

namespace DynamicIsland.Tests;

public sealed class ShortNoticesTests
{
    [Theory]
    [InlineData(true, true, "caps", false, true)]
    [InlineData(true, true, "layout", false, true)]
    [InlineData(true, true, "volume", false, true)]
    [InlineData(true, true, "brightness", false, true)]
    [InlineData(false, true, "layout", false, false)]
    [InlineData(true, false, "layout", false, false)]
    [InlineData(true, true, "layout", true, false)]
    [InlineData(true, true, "fix", false, false)]
    public void InlineLocationIsLimitedToShortNoninteractiveNotices(bool setting,bool folded,string kind,bool clickable,bool expected) =>
        Assert.Equal(expected,MainWindow.UseInlineShortNotice(setting,folded,kind,clickable));
}
