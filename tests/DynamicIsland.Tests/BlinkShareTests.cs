using System.IO;
using System.Security.Cryptography;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class BlinkShareTests
{
    [Fact]
    public void RequiresBothPackagedComponentsAndChecksHashes()
    {
        using var temp = TempDir.Create();
        var bundle = Directory.CreateDirectory(Path.Combine(temp.Root, "One.Blink")).FullName;
        Assert.Null(BlinkShare.FindPackage(temp.Root));
        var lines = new List<string>();
        foreach (var name in new[] { BlinkShare.Worker, BlinkShare.Relay })
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(name);
            File.WriteAllBytes(Path.Combine(bundle, name), bytes);
            lines.Add(Convert.ToHexString(SHA256.HashData(bytes)) + "  " + name);
        }
        File.WriteAllLines(Path.Combine(bundle, "sha256.txt"), lines);
        Assert.Equal(bundle, BlinkShare.FindPackage(temp.Root));
        File.AppendAllText(Path.Combine(bundle, BlinkShare.Relay), "modified");
        Assert.Null(BlinkShare.FindPackage(temp.Root));
    }

    [Fact]
    public void PreservesNamesAndDeduplicates()
    {
        using var temp = TempDir.Create();
        var a = Path.Combine(temp.Root, "файл & текст.txt");
        var b = Path.Combine(temp.Root, "--install-sendto.txt");
        File.WriteAllText(a, "test");
        File.WriteAllText(b, "test");
        Assert.Equal(new[] { a, b }, BlinkShare.PrepareFiles([a, b, a]));
    }

    [Fact]
    public void RefusesMixedMissingFolderUncDeviceAndAdsSelections()
    {
        using var temp = TempDir.Create();
        var file = Path.Combine(temp.Root, "safe.txt");
        File.WriteAllText(file, "test");
        foreach (var invalid in new[] { temp.Root, @"\\host\share\x.txt", @"\\?\C:\device.txt",
            file + ":stream", Path.Combine(temp.Root, "missing.txt"), "--install-sendto" })
            Assert.Null(BlinkShare.PrepareFiles([file, invalid]));
        Assert.Null(BlinkShare.PrepareFiles(Enumerable.Repeat(file, BlinkShare.MaxFiles + 1).ToArray()));
    }

    [Theory]
    [InlineData("https://test-abc.trycloudflare.com/{key}/", true)]
    [InlineData("http://test.trycloudflare.com/{key}/", false)]
    [InlineData("https://test.trycloudflare.com.evil.example/{key}/", false)]
    [InlineData("https://other.example/{key}/", false)]
    [InlineData("https://test.trycloudflare.com/{key}/?other", false)]
    public void OnlyAcceptsExpectedPublicCapabilityLink(string pattern, bool expected) =>
        Assert.Equal(expected, BlinkShare.ValidPublicLink(pattern.Replace("{key}", new string('a', 64))));

    private sealed class TempDir(string root) : IDisposable
    {
        public string Root { get; } = root;
        public static TempDir Create() => new(Directory.CreateTempSubdirectory("one-blink-test-").FullName);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
