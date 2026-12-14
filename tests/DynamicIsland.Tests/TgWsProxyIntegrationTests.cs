using System.IO;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class TgWsProxyIntegrationTests
{
    [Fact]
    public void RecognizesOnlyTheActualFlowsealTrayWindowClass()
    {
        Assert.True(TgWsProxyIntegration.IsTrayClass("TgWsProxy2072647460176SystemTrayIcon"));
        Assert.False(TgWsProxyIntegration.IsTrayClass("Other2072647460176SystemTrayIcon"));
        Assert.False(TgWsProxyIntegration.IsTrayClass("PyInstallerOnefileHiddenWindow"));
        Assert.False(TgWsProxyIntegration.IsTrayClass("TgWsProxy7SystemTrayIconExtra"));
    }

    [Fact]
    public void PyInstallerPairCountsAsOneRunningProxyAndBlocksDuplicates()
    {
        Assert.Equal(TgWsProxyState.Stopped, TgWsProxyIntegration.Classify(0,false,false));
        Assert.Equal(TgWsProxyState.DifferentInstallation, TgWsProxyIntegration.Classify(0,false,true));
        Assert.Equal(TgWsProxyState.Starting, TgWsProxyIntegration.Classify(2,false,false));
        Assert.Equal(TgWsProxyState.Running, TgWsProxyIntegration.Classify(2,true,false));
    }

    [Fact]
    public void UsesOnlyTheMatchingEnabledWindowsAutostartEntry()
    {
        const string exe = @"C:\Programs\TgWsProxy\TgWsProxy_windows.exe";
        string run = "\"" + exe + "\"";
        Assert.True(TgWsProxyIntegration.IsAutoStart(exe,run,null));
        Assert.True(TgWsProxyIntegration.IsAutoStart(exe,run,[2,0,0,0]));
        Assert.False(TgWsProxyIntegration.IsAutoStart(exe,run,[3,0,0,0]));
        Assert.False(TgWsProxyIntegration.IsAutoStart(exe,run+" --other",[2]));
        Assert.False(TgWsProxyIntegration.IsAutoStart(exe,@"C:\wrong\TgWsProxy_windows.exe",[2]));
        Assert.Null(TgWsProxyIntegration.Inspect(@"\\server\TgWsProxy_windows.exe"));
        Assert.Null(TgWsProxyIntegration.Inspect(exe+":stream"));
    }

    [Fact]
    public void ParsesOnlyStableFlowsealVersionMetadata()
    {
        Assert.Equal(new Version(1,12,0), TgWsProxyIntegration.ParseStableRelease("""{"tag_name":"v1.12.0","draft":false,"prerelease":false}"""));
        Assert.Throws<InvalidDataException>(() => TgWsProxyIntegration.ParseStableRelease("""{"tag_name":"v1.13.0-rc2","draft":false,"prerelease":true}"""));
        Assert.Throws<InvalidDataException>(() => TgWsProxyIntegration.ParseStableRelease("""{"tag_name":"v1.13.0","draft":true,"prerelease":false}"""));
    }

    [Fact]
    public async Task TrayCommandsReachOnlyTheMatchingDisposableWindow()
    {
        string? executable = Environment.GetEnvironmentVariable("ONE_TGWS_TRAY_FIXTURE");
        if (string.IsNullOrEmpty(executable)) return;
        var installation = TgWsProxyIntegration.Inspect(executable)!;
        Assert.NotNull(installation);
        string marker = Path.Combine(Path.GetDirectoryName(executable)!, "fixture.txt");
        File.Delete(marker);
        using var synthetic = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable)
        { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => TgWsProxyIntegration.Status(installation) == TgWsProxyState.Running, 4000));
            Assert.True(TgWsProxyIntegration.ShowMenu(installation));
            Assert.True(SpinWait.SpinUntil(() => File.Exists(marker), 2500));
            Assert.True(TgWsProxyIntegration.RequestStop(installation));
            using var timeout = new CancellationTokenSource(3000);
            await synthetic.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, synthetic.ExitCode);
            Assert.Equal(new[] { "menu", "stop" }, File.ReadAllLines(marker));
            using var webTimeout = new CancellationTokenSource(15000);
            Assert.True(await TgWsProxyIntegration.LatestVersionAsync(webTimeout.Token) >= new Version(1,0,0));
        }
        finally { if (!synthetic.HasExited) { synthetic.Kill(); synthetic.WaitForExit(3000); } }
    }


    [Theory]
    [InlineData("Настройки", true)]
    [InlineData("&Настройки…", true)]
    [InlineData("Settings\tCtrl+S", true)]
    [InlineData("Проверить обновления", false)]
    [InlineData("Restart", false)]
    public void InvokesOnlyTheNativeSettingsMenuItem(string name, bool expected)
        => Assert.Equal(expected, TgWsProxyIntegration.IsSettingsLabel(name));

    [Fact]
    public async Task NativeSettingsActionOpensTheInstalledProxysOwnWindow()
    {
        string? executable = Environment.GetEnvironmentVariable("ONE_TGWS_REAL_SETTINGS_QA");
        if (string.IsNullOrEmpty(executable)) return;
        var installation = Assert.IsType<TgWsProxyInstallation>(TgWsProxyIntegration.Inspect(executable));
        Assert.Equal(TgWsProxyState.Running, TgWsProxyIntegration.Status(installation));
        using var cancel = new CancellationTokenSource(6000);
        Assert.True(await TgWsProxyIntegration.OpenNativeSettingsAsync(installation, cancel.Token));
        Assert.True(SpinWait.SpinUntil(() => TgWsProxyIntegration.NativeSettingsVisible(installation), 4000));
    }
}
