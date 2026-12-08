using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class Uvi0nCharacterTests
{
    [Fact]
    public void RosterIncludesUvi0nAndCloudRendersLightWithDarkEyes()
    {
        Assert.Equal("uvi0n", Assert.Single(CharacterView.All, c => c.Id == "uvi0n").Name);
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var pet = new CharacterView { Kind = "uvi0n" };
                pet.Measure(new Size(30, 22));
                pet.Arrange(new Rect(0, 0, 30, 22));
                var bmp = new RenderTargetBitmap(60, 44, 192, 192, PixelFormats.Pbgra32);
                bmp.Render(pet);
                var pixels = new byte[60 * 44 * 4];
                bmp.CopyPixels(pixels, 60 * 4, 0);
                Assert.Contains(Enumerable.Range(0, 60 * 44), i => pixels[i * 4 + 3] > 240 && pixels[i * 4 + 2] > 225);
                Assert.Contains(Enumerable.Range(0, 60 * 44), i => pixels[i * 4 + 3] > 240 && pixels[i * 4 + 2] < 55);
                Assert.Equal(0, pixels[3]);
            }
            catch(Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        error?.Throw();
    }
}
