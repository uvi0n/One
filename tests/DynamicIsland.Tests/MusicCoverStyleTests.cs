using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MusicCoverStyleTests
{
    [Fact]
    public void FreshAndExistingProfilesDefaultToTheStaticCover()
    {
        Assert.False(new Settings().MusicCoverAsRecord);
        Assert.False(JsonSerializer.Deserialize<Settings>("{}")!.MusicCoverAsRecord);
        Assert.True(JsonSerializer.Deserialize<Settings>("""{"MusicCoverAsRecord":true}""")!.MusicCoverAsRecord);
    }

    [Fact]
    public void StaticCoverRendersAsARoundedSquareWithoutChangingTheAlbumImage()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                byte[] solid = Enumerable.Repeat(new byte[] { 26, 82, 235, 255 }, 96 * 96).SelectMany(x => x).ToArray();
                var art = BitmapSource.Create(96, 96, 96, 96, PixelFormats.Bgra32, null, solid, 384);
                var view = new MusicRecordView { Width = 96, Height = 96 };
                view.SetCover(art);
                view.SetPlaying(true);
                Assert.False(view.ShowRecord);
                byte[] image = Render(view);
                Assert.True(image[(2 * 96 + 2) * 4 + 3] < 16, "Corner should be clipped.");
                Assert.Equal(255, image[(30 * 96 + 30) * 4 + 3]);
                Assert.Equal(235, image[(30 * 96 + 30) * 4 + 2]);
                Assert.Equal(0, view.Angle);
                int toggles = 0;
                view.Toggled += () => toggles++;
                view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                Assert.Equal(1, toggles);
                view.ShowRecord = true;
                Assert.True(view.ShowRecord);
                Assert.True(Render(view)[(30 * 96 + 30) * 4 + 3] > 0);
                view.ShowRecord = false;
                Assert.Equal(image[(30 * 96 + 30) * 4 + 2], Render(view)[(30 * 96 + 30) * 4 + 2]);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static byte[] Render(MusicRecordView view)
    {
        view.Measure(new Size(96, 96));
        view.Arrange(new Rect(0, 0, 96, 96));
        view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(96, 96, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var bytes = new byte[96 * 96 * 4];
        bitmap.CopyPixels(bytes, 384, 0);
        return bytes;
    }
}
