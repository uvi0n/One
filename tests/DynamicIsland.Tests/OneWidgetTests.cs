using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class OneWidgetTests
{
    [Fact]
    public void IsOptInAndNormalizesAnOlderOrDamagedConfiguration()
    {
        Assert.False(new Settings().OneWidgetStyle);
        Assert.Equal(OneWidgetLayout.Music.Tiles, OneWidgetLayout.Normalize(null).Tiles);
        var invalid = new OneWidgetLayout("enormous", [new("bad"), null!, new("music"), new("music", true), new("weather", true)]);
        var normalized = OneWidgetLayout.Normalize(invalid);
        Assert.Equal("normal", normalized.Size);
        Assert.Equal([new("music"), new("weather", true)], normalized.Tiles);
        Assert.Same(OneWidgetLayout.Music, OneWidgetLayout.Music.Toggle("music"));
    }

    [Fact]
    public void CompositionRoundTripsWithOrderWidthAndPosition()
    {
        var changed = OneWidgetLayout.Dashboard.Move(2, -1).Widen(1).Toggle("music").Resize("small");
        var wire = JsonSerializer.Serialize(new Settings { OneWidgetStyle = true, OneWidgetLayout = changed });
        var saved = JsonSerializer.Deserialize<Settings>(wire)!;
        Assert.True(saved.OneWidgetStyle);
        var layout = OneWidgetLayout.Normalize(saved.OneWidgetLayout);
        Assert.Equal(["calendar", "clock", "weather", "system"], layout.Tiles.Select(t => t.Kind));
        Assert.Equal([(0, 0, 2), (1, 0, 1), (1, 1, 1), (2, 0, 1)], layout.Positions());
        Assert.Equal(352, layout.Width);
        Assert.Equal(261, layout.Height);
    }

    [Fact]
    public void MediaControlsHaveIndependentKeyboardInvokableActions()
    {
        Sta(() =>
        {
            int opens = 0, plays = 0, skips = 0;
            var surface = new OneWidgetSurface(OneWidgetLayout.Music, true, _ => null, null, () => opens++, () => plays++, () => skips++);
            var date = new DateTime(2026, 12, 9, 17, 26, 0);
            surface.ShowData(date, null, null, null);
            Arrange(surface);
            Assert.False(Btn(surface, "Play").IsEnabled);
            Assert.False(Btn(surface, "Next track").IsEnabled);
            Assert.Contains(Tree(surface).OfType<TextBlock>(), x => x.Text == "No music playing");
            var art = new BitmapImage();
            art.BeginInit();
            using var png = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 70, 50, 130, 255 }, 4)));
            encoder.Save(png);
            png.Position = 0;
            art.CacheOption = BitmapCacheOption.OnLoad;
            art.StreamSource = png;
            art.EndInit();
            surface.ShowData(date, new MediaSnapshot("Track", "Artist", "Player", "app", art, true, default, default, default), null, null);
            var play = Btn(surface, "Pause");
            var next = Btn(surface, "Next track");
            var open = Btn(surface, "Music · open One");
            Arrange(surface);
            Assert.Contains(Tree(surface).OfType<Image>(), x => ReferenceEquals(x.Source, art) && x.Visibility == Visibility.Visible);
            Assert.Contains(Tree(surface).OfType<TextBlock>(), x => x.Text == "Track");
            Assert.Contains(Tree(surface).OfType<TextBlock>(), x => x.Text == "Artist");
            foreach (var b in new[] { play, next, open }) Assert.True(b.Focusable && b.IsTabStop && b.IsEnabled);
            Invoke(play);
            Invoke(next);
            Assert.Equal((0, 1, 1), (opens, plays, skips));
            Invoke(open);
            Assert.Equal((1, 1, 1), (opens, plays, skips));
        });
    }

    [Fact]
    public void RealDashboardSurfaceFitsAndPreviewDoesNotStealFocus()
    {
        Sta(() =>
        {
            var surface = new OneWidgetSurface(OneWidgetLayout.Dashboard.Resize("small"), true, _ => null, null);
            var date = new DateTime(2026, 12, 9, 17, 26, 0);
            var weather = new WeatherData("Helsinki", -4, -7, 1, true, 80, 751, 10, 0, date, date, -3, -9, 0, 0, 0, 0, []);
            surface.ShowData(date, null, weather, new SystemStats.Snapshot(29, 66, 47, 15, 32, "GPU"));
            Arrange(surface);
            Assert.Equal(surface.Width, surface.ActualWidth);
            Assert.Equal(surface.Height, surface.ActualHeight);
            Assert.False(surface.IsHitTestVisible);
            Assert.All(Tree(surface).OfType<Button>(), b =>
            {
                Assert.False(b.Focusable);
                var rect = b.TransformToAncestor(surface).TransformBounds(new Rect(b.RenderSize));
                Assert.True(new Rect(surface.RenderSize).Contains(rect));
            });
            var values = Tree(surface).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("CPU 29%", values);
            Assert.Contains("RAM 47%", values);
            Assert.Contains("-4°", values);
            Assert.Contains("Helsinki", values);
            Assert.Contains(date.ToString("t", Loc.Culture), values);
            Assert.Contains(date.ToString("d MMMM", Loc.Culture), values);
        });
    }

    private static void Arrange(FrameworkElement element)
    {
        element.Measure(new Size(element.Width, element.Height));
        element.Arrange(new Rect(0, 0, element.Width, element.Height));
        element.UpdateLayout();
    }

    private static Button Btn(DependencyObject root, string name) =>
        Tree(root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);

    private static void Invoke(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        var frame = new DispatcherFrame();
        button.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    private static void Sta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
