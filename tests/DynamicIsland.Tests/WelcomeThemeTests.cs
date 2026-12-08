using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public class WelcomeThemeTests
{
    [Fact]
    public void FreshProfileStartsWithClassicGraphiteAndSavedSelectionWinsOnReload()
    {
        var dir = Path.Combine(Path.GetTempPath(), "one-welcome-" + Guid.NewGuid().ToString("N"));
        var old = Settings.FilePath;
        Settings.FilePath = Path.Combine(dir, "settings.json");
        try
        {
            var fresh = Settings.Load();
            Assert.False(fresh.Onboarded);
            Assert.Equal("graphite", fresh.ThemeId);
            Assert.Equal("none", fresh.Character);
            Assert.Empty(fresh.Garland!);
            Assert.Equal("off", fresh.NewYearMode);
            Assert.True(fresh.NewYearHats);
            Assert.False(fresh.NewYearSnowfall);
            Assert.False(fresh.Bouncy);
            Assert.True(fresh.Glass);
            Assert.Equal(42, fresh.GlassBlur);
            fresh.ThemeId = "snow";
            fresh.DarkTheme = false;
            fresh.NewYearMode = "on";
            fresh.City = "Test city";
            fresh.Save();
            var restored = Settings.Load();
            Assert.Equal("snow", restored.ThemeId);
            Assert.False(restored.DarkTheme);
            Assert.Equal("on", restored.NewYearMode);
            Assert.Equal("Test city", restored.City);
        }
        finally
        {
            Settings.FilePath = old;
            if (File.Exists(Path.Combine(dir, "settings.json"))) File.Delete(Path.Combine(dir, "settings.json"));
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    [Fact]
    public void ThemeTileImageAndLabelApplyThroughTheSameRoutedHandler()
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "one-theme-click-" + Guid.NewGuid().ToString("N"));
            var oldPath = Settings.FilePath;
            var oldLog = Log.FilePath;
            Settings.FilePath = Path.Combine(dir, "settings.json");
            Log.FilePath = Path.Combine(dir, "log.txt");
            try
            {
                const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                var app = new App();
                app.InitializeComponent();
                var settings = Settings.Current;
                settings.Glass = false;
                settings.NewYearMode = "off";
                settings.NewYearSnowfall = false;
                settings.LiteGraphics = true;
                var window = new MainWindow([]);
                var windows = typeof(MainWindow);
                var presets = (Array)windows.GetField("BuiltInThemes", Hidden)!.GetValue(null)!;
                var makeTile = windows.GetMethod("ThemeCard", Hidden)!;
                var callbacks = 0;
                StackPanel Tile(string id)
                {
                    var item = presets.Cast<object>().Single(x =>
                        (string?)x.GetType().GetProperty("Id")!.GetValue(x) == id);
                    return (StackPanel)makeTile.Invoke(window, [item, id, (Action)(() => callbacks++)])!;
                }
                static void MouseUp(UIElement element) => element.RaiseEvent(
                    new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
                MouseUp(Tile("snow").Children[1]); // caption, not the swatch
                Assert.Equal(1, callbacks);
                Assert.Equal("snow", Settings.Load().ThemeId);
                Assert.False(Settings.Load().DarkTheme);
                MouseUp(Tile("graphite").Children[0]); // swatch
                Assert.Equal(2, callbacks);
                Assert.Equal("graphite", Settings.Load().ThemeId);
                Assert.True(Settings.Load().DarkTheme);
            }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally
            {
                Settings.FilePath = oldPath;
                Log.FilePath = oldLog;
                foreach (var file in new[] { "settings.json", "log.txt" })
                    if (File.Exists(Path.Combine(dir, file))) File.Delete(Path.Combine(dir, file));
                if (Directory.Exists(dir)) Directory.Delete(dir);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "WPF test timed out");
        error?.Throw();
    }
}
