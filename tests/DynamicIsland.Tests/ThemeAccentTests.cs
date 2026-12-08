using System.Windows.Media;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class ThemeAccentTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-theme-color")]
    public void MissingOrInvalidAccentKeepsDefault(string? savedAccent)
    {
        Assert.Equal(Color.FromRgb(0x30, 0xD1, 0x58), Theme.ResolveAccent(savedAccent));
    }

    [Fact]
    public void ValidSavedAccentKeepsItsColor()
    {
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), Theme.ResolveAccent("#123456"));
    }
}
