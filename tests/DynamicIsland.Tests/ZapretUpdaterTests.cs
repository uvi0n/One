using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class ZapretUpdaterTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), "One-ZapretUpdate-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_parent, "Zapret");
    private const string Url = "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip";

    public ZapretUpdaterTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "bin"));
        Directory.CreateDirectory(Path.Combine(Root, "lists"));
        File.WriteAllText(Path.Combine(Root, "service.bat"), "set \"LOCAL_VERSION=1.9.9\"\r\nold");
        foreach (var p in new[] { "general.bat", "bin/winws2.exe", "bin/WinDivert64.sys", "lists/list-general-user.txt", "old-only.txt" })
            File.WriteAllText(Path.Combine(Root, p), "old data");
    }

    private static string Manifest(string url) => $$"""
      {"tag_name":"2.0.0","draft":false,"prerelease":false,"assets":[
        {"name":"zapret-discord-youtube-2.0.0.zip","size":1175,"id":1,
         "digest":"sha256:{{new string('a',64)}}","browser_download_url":"{{url}}"}]}
      """;

    [Fact]
    public void AllowsOnlyTheOfficialStableZip()
    {
        var release = ZapretUpdater.ParseRelease(Manifest(Url));
        Assert.Equal(new Version(2, 0, 0), release.Version);
        Assert.True(ZapretUpdater.TrustedWebAsset(release.AssetApi));
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.ParseRelease(Manifest(Url.Replace("github.com", "example.com"))));
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.ParseRelease(Manifest(Url).Replace("\"prerelease\":false", "\"prerelease\":true")));
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.ParseRelease(Manifest(Url).Replace("sha256:", "")));
        Assert.False(ZapretUpdater.TrustedWebAsset(new Uri("http://release-assets.githubusercontent.com/payload")));
        Assert.False(ZapretUpdater.TrustedWebAsset(new Uri("https://release-assets.githubusercontent.com.example/payload")));
    }

    [Fact]
    public void VersionComesFromServiceScriptNotFolderName()
    {
        Assert.Equal(new Version(1, 9, 9), ZapretUpdater.InstalledVersion(Root));
        File.AppendAllText(Path.Combine(Root, "service.bat"), "\r\nset \"LOCAL_VERSION=9.9.9\"");
        Assert.Null(ZapretUpdater.InstalledVersion(Root));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("bin/../../outside.txt")]
    [InlineData("C:/device")]
    [InlineData("bin/aux.dll")]
    [InlineData("bin/some.txt:stream")]
    [InlineData("bin/path. /script.bat")]
    public void RejectsArchiveTraversalAndSpecialNames(string name)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen:true)) Write(zip, name, "synthetic");
        buffer.Position = 0;
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.Extract(buffer, Path.Combine(_parent, "extract"), CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_parent, "outside.txt")));
    }

    [Fact]
    public void RejectsSymbolicLinksAndCaseInsensitivelyDuplicateFiles()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Write(zip, "link.test", "somewhere").ExternalAttributes = unchecked((int)0xA1FF0000);
        buffer.Position = 0;
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.Extract(buffer, Path.Combine(_parent, "links"), CancellationToken.None));
        using var duplicate = new MemoryStream();
        using (var zip = new ZipArchive(duplicate, ZipArchiveMode.Create, leaveOpen: true))
        { Write(zip, "file.txt", "1"); Write(zip, "FILE.TXT", "2"); }
        duplicate.Position = 0;
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.Extract(duplicate, Path.Combine(_parent, "duplicate"), CancellationToken.None));
    }

    [Fact]
    public void ReplacesSameFolderAndKeepsUserListAndRollback()
    {
        var fixture = MakeZip();
        var install = ZapretIntegration.Inspect(Root)!;
        bool checkedStopped = false;
        string backup = ZapretUpdater.UnpackAndReplace(install, new Version(1, 9, 9), fixture.Release, fixture.Path,
            Path.Combine(_parent, "unpack"), _ => checkedStopped = true, CancellationToken.None);
        Assert.True(checkedStopped);
        Assert.Equal(new Version(2, 0, 0), ZapretUpdater.InstalledVersion(Root));
        Assert.Equal("old data", File.ReadAllText(Path.Combine(Root, "lists", "list-general-user.txt")));
        Assert.False(File.Exists(Path.Combine(Root, "old-only.txt")));
        Assert.True(File.Exists(Path.Combine(backup, "old-only.txt")));
    }

    [Fact]
    public void WrongHashAndRunningAppKeepTheOriginalFolderIntact()
    {
        var fixture = MakeZip();
        var install = ZapretIntegration.Inspect(Root)!;
        Assert.Throws<InvalidDataException>(() => ZapretUpdater.UnpackAndReplace(install, new Version(1, 9, 9),
            fixture.Release with { Digest = new string('b', 64) }, fixture.Path, Path.Combine(_parent, "hash"), _ => { }, CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => ZapretUpdater.UnpackAndReplace(install, new Version(1, 9, 9),
            fixture.Release, fixture.Path, Path.Combine(_parent, "running"), _ => throw new InvalidOperationException(), CancellationToken.None));
        Assert.Equal(new Version(1, 9, 9), ZapretUpdater.InstalledVersion(Root));
        Assert.False(Directory.EnumerateDirectories(_parent, "*.previous-*").Any());
    }


    [Fact]
    public async Task OfficialReleaseCanReplaceAnOlderDisposableCopy()
    {
        string? fixture = Environment.GetEnvironmentVariable("ONE_ZAPRET_OFFICIAL_QA");
        if (string.IsNullOrEmpty(fixture)) return;
        var downloaded = ZapretUpdater.ParseRelease(File.ReadAllText(Path.Combine(fixture, "release.json")));
        var fetched = await ZapretUpdater.CheckAsync(CancellationToken.None);
        Assert.Equal(downloaded.Version, fetched.Version);
        Assert.Equal(downloaded.Digest, fetched.Digest);
        var install = ZapretIntegration.Inspect(Root)!;
        var backup = await ZapretUpdater.ApplyAsync(install, new Version(1, 9, 9), fetched, CancellationToken.None);
        Assert.Equal(fetched.Version, ZapretUpdater.InstalledVersion(Root));
        Assert.True(File.Exists(Path.Combine(backup, "old-only.txt")));
        Assert.Equal("old data", File.ReadAllText(Path.Combine(Root, "lists", "list-general-user.txt")));
    }

    private (string Path, ZapretRelease Release) MakeZip()
    {
        var path = Path.Combine(_parent, "new.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, "zapret-discord-youtube-2.0.0/service.bat", "set \"LOCAL_VERSION=2.0.0\"\r\nfixture");
            foreach (var file in new[] { "general.bat", "bin/winws2.exe", "bin/WinDivert64.sys", "lists/list-general-user.txt" })
                Write(zip, "zapret-discord-youtube-2.0.0/" + file, "new fixture");
        }
        using var input = File.OpenRead(path);
        var release = ZapretUpdater.ParseRelease(Manifest(Url)) with { Size = input.Length, Digest = Convert.ToHexString(SHA256.HashData(input)) };
        return (path, release);
    }

    private static ZipArchiveEntry Write(ZipArchive zip, string name, string text)
    {
        var e = zip.CreateEntry(name);
        using var writer = new StreamWriter(e.Open(), Encoding.UTF8);
        writer.Write(text);
        return e;
    }

    public void Dispose() => Directory.Delete(_parent, recursive:true);
}
