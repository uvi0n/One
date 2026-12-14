using System.IO;
using System.Diagnostics;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class ZapretIntegrationTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), "One-ZapretTest-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_parent, "zapret-discord-youtube-2.0.0");

    public ZapretIntegrationTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "bin"));
        foreach (string file in new[] { "service.bat", "bin/winws2.exe", "bin/WinDivert64.sys", "general.bat", "general (ALT14).bat", "general (FAKE TLS AUTO).bat", "general (&bad).bat", "random.bat" })
            File.WriteAllText(Path.Combine(Root, file), "fixture only; not executable");
    }

    [Fact]
    public void DetectsInstallationAndOnlyAllowsKnownLocalProfileNames()
    {
        var installation = Assert.IsType<ZapretInstallation>(ZapretIntegration.Inspect(Root));
        Assert.Equal(new[] { "general.bat", "general (ALT14).bat", "general (FAKE TLS AUTO).bat" }, installation.Profiles);
        Assert.Equal("general (ALT14).bat", ZapretIntegration.Script(installation, "general (alt14).bat"));
        Assert.Equal("service.bat", ZapretIntegration.Script(installation, "service.bat"));
        Assert.Null(ZapretIntegration.Script(installation, "general (&bad).bat"));
        Assert.Null(ZapretIntegration.Script(installation, @"..\service.bat"));
        Assert.Null(ZapretIntegration.Script(installation, "random.bat"));
        Assert.Equal(Root, MainWindow.FindZapret(_parent)?.Root);
    }

    [Fact]
    public void RejectsIncompleteAndCommandExpansionPaths()
    {
        Assert.Null(ZapretIntegration.Inspect(Root + "%TEMP%"));
        Assert.Null(ZapretIntegration.Inspect(Root + ":stream"));
        Assert.Null(ZapretIntegration.Inspect(@"\\server\zapret"));
        File.Delete(Path.Combine(Root, "bin", "WinDivert64.sys"));
        Assert.Null(ZapretIntegration.Inspect(Root));
    }

    [Fact]
    public void StaleSelectionIsNotLaunched()
    {
        var installation = ZapretIntegration.Inspect(Root)!;
        File.Delete(Path.Combine(Root, "general (ALT14).bat"));
        Assert.Null(ZapretIntegration.Script(installation, "general (ALT14).bat"));
    }

    [Fact]
    public void ExistingBackgroundEngineAndUnrelatedProcessesAreDistinguished()
    {
        var root = ZapretIntegration.Inspect(Root)!;
        Assert.Equal(ZapretState.Off, ZapretIntegration.Classify(root.Engine, []));
        Assert.Equal(ZapretState.On, ZapretIntegration.Classify(root.Engine, [root.Engine.ToUpperInvariant()]));
        Assert.Equal(ZapretState.Other, ZapretIntegration.Classify(root.Engine, [@"C:\other\winws2.exe"]));
        Assert.Equal(ZapretState.Unknown, ZapretIntegration.Classify(root.Engine, [null]));
        Assert.Equal(ZapretState.On, ZapretIntegration.Classify(root.Engine, [null, root.Engine]));
    }

    [Fact]
    public void BackgroundInstanceIsDetectedAndOnlyMatchingExecutableIsStopped()
    {
        var installation = ZapretIntegration.Inspect(Root)!;
        string different = Path.Combine(Directory.CreateDirectory(Path.Combine(_parent, "different")).FullName, "winws2.exe");
        string ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        File.Copy(ping, installation.Engine, overwrite: true);
        File.Copy(ping, different, overwrite: true);
        File.SetAttributes(installation.Engine, FileAttributes.Normal);
        File.SetAttributes(different, FileAttributes.Normal);
        using var owner = LaunchFixture(installation.Engine);
        using var unrelated = LaunchFixture(different);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => ZapretIntegration.Status(installation) == ZapretState.On, 3000));
            Assert.True(ZapretIntegration.StopOwnedProcesses(installation.Engine));
            Assert.True(owner.WaitForExit(3000));
            Assert.False(unrelated.HasExited);
            Assert.NotEqual(ZapretState.On, ZapretIntegration.Status(installation));
        }
        finally
        {
            if (!owner.HasExited) { owner.Kill(); owner.WaitForExit(3000); }
            if (!unrelated.HasExited) { unrelated.Kill(); unrelated.WaitForExit(3000); }
        }
    }

    private static Process LaunchFixture(string path) => Process.Start(new ProcessStartInfo(path, "-t 127.0.0.1")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;

    [Theory]
    [InlineData(true, true, System.Windows.Visibility.Collapsed, System.Windows.Visibility.Collapsed)]
    [InlineData(true, false, System.Windows.Visibility.Collapsed, System.Windows.Visibility.Collapsed)]
    [InlineData(false, true, System.Windows.Visibility.Visible, System.Windows.Visibility.Collapsed)]
    [InlineData(false, false, System.Windows.Visibility.Collapsed, System.Windows.Visibility.Visible)]
    public void NetworkToolLayoutUsesCardOrCompactConnectOnly(bool hidden, bool installed,
        System.Windows.Visibility card, System.Windows.Visibility connect)
        => Assert.Equal((card, connect), MainWindow.ToolLayout(hidden, installed));

    public void Dispose() => Directory.Delete(_parent, recursive: true);
}
