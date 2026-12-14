using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class UpdaterTests
{
    private const string Sha = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    private static string Release(string tag, string url = "https://github.com/uvi0n/One/releases/download/v2.0.1/One-2.0.1-setup.exe", string? digest = "sha256:" + Sha) => $$"""
        { "tag_name": "{{tag}}", "html_url": "https://github.com/uvi0n/One/releases/tag/{{tag}}",
          "assets": [
            { "name": "DynamicIsland-win-x64.zip", "browser_download_url": "https://github.com/x/y.zip", "size": 1 },
            { "name": "One-2.0.1-setup.exe", "browser_download_url": "{{url}}", "size": 4200000 {{(digest == null ? "" : $", \"digest\": \"{digest}\"")}} } ] }
        """;

    [Fact]
    public void A_beta_takes_the_release_of_its_own_number_but_not_an_older_one()
    {
        Assert.NotNull(Updater.Parse(Release("v2.3.0"), new Version(2, 3, 0), prerelease: true));
        Assert.Null(Updater.Parse(Release("v2.3.0"), new Version(2, 3, 0), prerelease: false));
        Assert.Null(Updater.Parse(Release("v2.2.0"), new Version(2, 3, 0), prerelease: true));
        Assert.NotNull(Updater.Parse(Release("v2.3.1"), new Version(2, 3, 0), prerelease: true));
    }

    [Theory]
    [InlineData("v2.0.1", "2.0.0", true)]
    [InlineData("2.0.1", "2.0.0", true)]
    [InlineData("v2.1", "2.0.9", true)]
    [InlineData("v2.0.0", "2.0.0", false)]
    [InlineData("v1.9.9", "2.0.0", false)]
    [InlineData("v2.0.0.7", "2.0.0", false)]   // the fourth number is not a new version
    [InlineData("nightly", "2.0.0", false)]
    public void ANewerVersionIsAnUpdate(string tag, string current, bool update) =>
        Assert.Equal(update, Updater.Parse(Release(tag), Version.Parse(current)) != null);

    [Fact]
    public async Task GitHubLatestReportsNoPublishedReleaseInsteadOfAnError()
    {
        using var client=new HttpClient(new GitHubFixture(request =>
        {
            Assert.Equal("https://api.github.com/repos/uvi0n/One/releases/latest",request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.NotFound);
        }));
        var result=await Updater.CheckReleaseAsync(client,new Version(2,0,0),false,CancellationToken.None);
        Assert.True(result.NoRelease);
        Assert.Null(result.Update);
    }

    [Fact]
    public async Task StableGitHubFixtureOffersVerifiedOnlyAfterCheckingWithoutDownloadingAnything()
    {
        int calls=0;
        using var client=new HttpClient(new GitHubFixture(_ =>
        {
            calls++;
            return new(HttpStatusCode.OK) { Content=new StringContent(Release("v2.0.1")
                .Replace("https://github.com/uvi0n/One/releases/tag/v2.0.1","https://fake.example/untrusted")) };
        }));
        var result=await Updater.CheckReleaseAsync(client,new Version(2,0,0),false,CancellationToken.None);
        Assert.False(result.NoRelease);
        Assert.True(result.Update!.HasVerifiedInstaller);
        Assert.Equal("https://github.com/uvi0n/One/releases/tag/v2.0.1",result.Update.PageUrl);
        Assert.Equal(1,calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedDownloadUsesGitHubCdnAndStagesOnlyAnExactMatch(bool correctDigest)
    {
        byte[] raw=[1,4,0,6,9,10];
        string sha=correctDigest?Convert.ToHexString(SHA256.HashData(raw)):Sha;
        string folder=Directory.CreateTempSubdirectory("OneUpdaterTest-").FullName;
        int calls=0;
        try
        {
            using var client=new HttpClient(new GitHubFixture(request=>
            {
                if(++calls==1)
                {
                    Assert.Equal("github.com",request.RequestUri!.Host);
                    var redirect=new HttpResponseMessage(HttpStatusCode.Found);
                    redirect.Headers.Location=new Uri("https://release-assets.githubusercontent.com/payload?id=signed-fixture");
                    return redirect;
                }
                Assert.Equal("release-assets.githubusercontent.com",request.RequestUri!.Host);
                return new(HttpStatusCode.OK){Content=new ByteArrayContent(raw)};
            }));
            var info=Updater.Parse(Release("v2.0.1",digest:"sha256:"+sha),new Version(2,0,0))!
                with {SetupSize=raw.Length};
            if(correctDigest)
            {
                string downloaded=await Updater.DownloadAsync(client,info,null,folder,CancellationToken.None);
                Assert.Equal(raw,await File.ReadAllBytesAsync(downloaded));
                File.Delete(downloaded);
            }
            else await Assert.ThrowsAsync<InvalidOperationException>(()=>Updater.DownloadAsync(client,info,null,folder,CancellationToken.None));
            Assert.Equal(2,calls);
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder); }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(5, true)]
    [InlineData(7, false)]
    [InlineData(99, false)]
    public void InnoSetupIdentifiesCancellationWithoutTreatingOtherFailuresAsCancellation(int code, bool cancelled) =>
        Assert.Equal(cancelled, Updater.WasInstallCancelled(code));


    [Fact]
    public async Task ForeignRedirectIsNotRequested()
    {
        int calls=0;
        using var client=new HttpClient(new GitHubFixture(_ =>
        {
            calls++;
            var redirect=new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location=new Uri("https://foreign.example/setup.exe");
            return redirect;
        }));
        var info=Updater.Parse(Release("v2.0.1"),new Version(2,0,0))!;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>Updater.DownloadAsync(client,info,null,Path.GetTempPath(),CancellationToken.None));
        Assert.Equal(1,calls);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("prerelease")]
    public void MarkedDraftOrPrereleaseIsNotOfferedEvenWithNumericTag(string flag)
    {
        string json=Release("v2.0.1").Insert(1,$"\"{flag}\": true,");
        Assert.Null(Updater.Parse(json,new Version(2,0,0)));
    }

    private sealed class GitHubFixture(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public void TheInstallerAndItsDigestAreFound()
    {
        var u = Updater.Parse(Release("v2.0.1"), new Version(2, 0, 0))!;
        Assert.Equal(new Version(2, 0, 1), u.Version);
        Assert.EndsWith("-setup.exe", u.SetupUrl);
        Assert.Equal(Sha, u.Sha256);
        Assert.Equal(4200000, u.SetupSize);
        Assert.True(Updater.TryOfficialInstallerUri(u.SetupUrl, u.Tag, out var uri));
        Assert.Equal("github.com", uri!.Host);
    }

    [Fact]
    public async Task WithoutSha256NothingIsDownloaded()
    {
        var u = Updater.Parse(Release("v2.0.1", digest: null), new Version(2, 0, 0))!;
        Assert.Null(u.Sha256);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Updater.DownloadAsync(u, null));
        Assert.Contains("checksum", e.Message);
        u = u with { Sha256 = "abc" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Updater.DownloadAsync(u, null));
    }

    [Theory]
    [InlineData("https://example.com/One-2.0.1-setup.exe")]
    [InlineData("https://github.com/other/One/releases/download/v2.0.1/One-2.0.1-setup.exe")]
    [InlineData("https://github.com/uvi0n/One/releases/download/v2.0.2/One-2.0.1-setup.exe")]
    [InlineData("https://github.com/uvi0n/One/releases/download/v2.0.1/One-2.0.2-setup.exe")]
    [InlineData("https://github.com/uvi0n/One/releases/download/v2.0.1%2FOne-2.0.1-setup.exe")]
    [InlineData("https://github.com/uvi0n/One/releases/download/v2.0.1/One-2.0.1-setup.exe?test=1")]
    [InlineData("https://github.com.evil.example/One-2.0.1-setup.exe")]
    [InlineData("http://github.com/uvi0n/One/releases/download/v2.0.1/One-2.0.1-setup.exe")]
    [InlineData("file:///C:/Windows/Temp/One-2.0.1-setup.exe")]
    [InlineData("not a url")]
    public async Task OnlyAnHttpsInstallerFromGitHubIsDownloaded(string url)
    {
        var u = Updater.Parse(Release("v2.0.1", url), new Version(2, 0, 0))!;
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Updater.DownloadAsync(u, null));
        Assert.Contains("No installer", e.Message);
    }
}

public class ClaudeBridgeTests
{
    private static readonly byte[] Token = System.Text.Encoding.ASCII.GetBytes(new string('A', 64));
    private static readonly string Good = new('A', 64);

    private static bool Trusted(string method = "POST", string? origin = null, string? referer = null, string? type = "application/json; charset=utf-8",
                                long length = 100, bool local = true, string? token = null) =>
        ClaudeBridge.IsTrusted(method, origin, referer, type, length, local, token ?? Good, Token);

    [Fact] public void TheHookScriptsCallIsTrusted() => Assert.True(Trusted());
    [Fact] public void OnlyPost() => Assert.False(Trusted(method: "GET"));
    [Fact] public void NotFromAWebPage() { Assert.False(Trusted(origin: "https://evil.example")); Assert.False(Trusted(referer: "https://evil.example/")); }
    [Fact] public void OnlyJson() { Assert.False(Trusted(type: "text/plain")); Assert.False(Trusted(type: null)); }
    [Fact] public void NoHugeOrUnknownBodies() { Assert.False(Trusted(length: 1_000_001)); Assert.False(Trusted(length: -1)); Assert.True(Trusted(length: 1_000_000)); }
    [Fact] public void OnlyFromThisComputer() => Assert.False(Trusted(local: false));
    [Fact] public void OnlyWithTheSecret() { Assert.False(Trusted(token: "")); Assert.False(Trusted(token: new string('B', 64))); Assert.False(Trusted(token: Good[..63])); }
}

public class HookEntryTests
{
    [Theory]
    [InlineData(@"powershell -NoProfile -ExecutionPolicy Bypass -File ""C:\Users\a\.atoll\claude-hook.ps1"" Stop", true)]
    [InlineData(@"""C:\Users\a\AppData\Local\Programs\DynamicIsland\DynamicIsland.exe"" --hook Stop", true)]
    [InlineData(@"""C:\Program Files\Some\other.exe"" --hook Stop", false)]
    [InlineData(@"""C:\x\DynamicIsland.exe"" --safe", false)]
    [InlineData("npx prettier --write", false)]
    [InlineData(null, false)]
    public void OnlyTheIslandsOwnHooksAreRecognised(string? command, bool ours) =>
        Assert.Equal(ours, DynamicIsland.Services.ClaudeHooks.IsOurs(command));
}
