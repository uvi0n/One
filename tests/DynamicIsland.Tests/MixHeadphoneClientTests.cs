using System.IO;
using System.IO.Pipes;
using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MixHeadphoneClientTests
{
    [Fact]
    public void SnapshotSeparatesHeadphonesFromThePcBranch()
    {
        var entries = MixHeadphoneClient.ParseSnapshot("OK\nSpotify\t70\t3\t-\nDiscord\t45\t3\t80\nBrave\t22\t7\t-\n");
        Assert.NotNull(entries);
        Assert.True(entries["spotify"].HeadphonesAvailable);
        Assert.True(entries["spotify"].Split);
        Assert.Null(entries["spotify"].DesktopLevel);
        Assert.Equal(45, entries["Discord"].HeadphonesLevel);
        Assert.Equal(80, entries["Discord"].DesktopLevel);
        Assert.True(entries["Brave"].Pending);
    }

    [Fact]
    public void SnapshotReportsSignalAndAdjustabilityIndependently()
    {
        var apps = MixHeadphoneClient.ParseSnapshot("OK\nSpotify\t1600\t27\t-\nQuiet\t100\t8\t-\n");
        Assert.True(apps!["Spotify"].Signal);
        Assert.True(apps["Spotify"].Adjustable);
        Assert.True(apps["Quiet"].Adjustable);
        Assert.False(apps["Quiet"].Signal);
    }

    [Theory]
    [InlineData("OK\nSpotify\t40\t1\t-\nspotify\t40\t1\t-\n")]
    [InlineData("OK\nSpotify\t40\t1\t-")]
    [InlineData("OK\n..\\Spotify\t40\t1\t-\n")]
    [InlineData("OK\nSpotify\t-1\t1\t-\n")]
    [InlineData("OK\nSpotify\t100\t32\t-\n")]
    [InlineData("OK\nSpotify\t100\t1\t1601\n")]
    public void RejectsMalformedOrAmbiguousSnapshots(string snapshot) =>
        Assert.Null(MixHeadphoneClient.ParseSnapshot(snapshot));

    [Fact]
    public async Task WarmupOnlyReadsAndWaitsForTheInitiallyEmptyCatalog()
    {
        string name = "One.Mix.Warm." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = ServeTwo();
        var client = new MixHeadphoneClient(name);
        var entries = await client.WarmAsync(meter: false).WaitAsync(stop.Token);
        Assert.NotNull(entries);
        Assert.Equal(84, entries["Spotify"].HeadphonesLevel);
        Assert.Equal(new[] { "LIST", "LIST" }, await server.WaitAsync(stop.Token));

        async Task<string?[]> ServeTwo()
        {
            var commands = new List<string?>();
            foreach (string reply in new[] { "OK\n", "OK\nSpotify\t84\t9\t-\n" })
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                commands.Add(await reader.ReadLineAsync(stop.Token));
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply), stop.Token);
            }
            return commands.ToArray();
        }
    }

    [Fact]
    public async Task SendsOnlyTheRequestedHeadphoneOperationToACurrentUserPipe()
    {
        string name = "One.Mix.Test." + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var request = RunOneRequest();
        var client = new MixHeadphoneClient(name);
        Assert.False(await client.SetAsync(@"..\spotify.exe", true, 80));
        Assert.False(await client.SetAsync("Spotify", true, 1601));
        Assert.True(await client.SetAsync("Spotify", true, 1600));
        Assert.Equal("HEAD\tSpotify\t1600", await request.WaitAsync(stop.Token));

        async Task<string?> RunOneRequest()
        {
            await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(stop.Token);
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            string? request = await reader.ReadLineAsync(stop.Token);
            await pipe.WriteAsync("OK\n"u8.ToArray(), stop.Token);
            return request;
        }
    }
}
