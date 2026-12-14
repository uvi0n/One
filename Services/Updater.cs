using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Updates from the project's GitHub releases. Checks the latest release, compares versions,
/// downloads the installer (only from GitHub, verified against the SHA-256 digest GitHub publishes)
/// and runs it silently; the installer closes the island, updates it in place and starts it again.
/// A portable copy (no installer next to it) just opens the release page.
/// </summary>
public static class Updater
{
    public const string Repo = "uvi0n/One";
    public const string PublisherPage = "https://github.com/uvi0n";
    private static readonly Uri LatestApi = new($"https://api.github.com/repos/{Repo}/releases/latest");
    private const long MaxInstallerBytes = 512L * 1024 * 1024;
    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";

    public sealed record UpdateInfo(Version Version, string Tag, string? SetupUrl, long SetupSize, string? Sha256, string PageUrl)
    {
        public bool HasVerifiedInstaller => IsSha256(Sha256) && SetupSize is > 0 and <= MaxInstallerBytes &&
            TryOfficialInstallerUri(SetupUrl, Tag, out _);
    }
    internal sealed record ReleaseCheck(UpdateInfo? Update, bool NoRelease);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("One-Updater");   // GitHub requires a user agent; nothing personal in it

        return http;
    }

    public static Version Current
    {
        get
        {
#if DEBUG
            if (Version.TryParse(Environment.GetEnvironmentVariable("ATOLL_FAKE_VERSION"), out var fake)) return fake;
#endif
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>
    /// A beta ("2.3.0-beta.1" in the project's version): it counts as 2.3.0 but is older than the 2.3.0 that comes
    /// out later, so the release is offered to whoever runs the beta.
    /// </summary>
    public static bool IsPrerelease => Informational.Contains('-');

    /// <summary>The version as people read it: "2.3.0", or "2.3.0 beta 1".</summary>
    public static string Display
    {
        get
        {
            if (!IsPrerelease) return Current.ToString(3);
            var label = Informational[(Informational.IndexOf('-') + 1)..];
            return Current.ToString(3) + " " + label.Replace('.', ' ');
        }
    }

    /// <summary>The project's version as written ("2.3.0-beta.1"), without the commit it was built from.</summary>
    private static string Informational
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            int plus = v.IndexOf('+');
            return plus >= 0 ? v[..plus] : v;
        }
    }

    /// <summary>True when this copy was installed with the setup (so it can update itself).</summary>
    public static bool CanSelfUpdate => Uninstaller.InstalledUninstaller != null && !Uninstaller.IsDevBuild;

    /// <summary>The newer release, or null when this is the latest.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default) =>
        (await CheckReleaseAsync(ct)).Update;

    internal static Task<ReleaseCheck> CheckReleaseAsync(CancellationToken ct = default) =>
        CheckReleaseAsync(Http, Current, IsPrerelease, ct);

    internal static async Task<ReleaseCheck> CheckReleaseAsync(HttpClient client, Version current, bool prerelease, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return new(null, true);
        response.EnsureSuccessStatusCode();
        return new(Parse(await response.Content.ReadAsStringAsync(timeout.Token), current, prerelease), false);
    }

    /// <summary>GitHub's answer about the latest release: the update, or null when it is not newer than <paramref name="current"/>.</summary>
    internal static UpdateInfo? Parse(string json, Version current, bool prerelease = false)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if ((root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) ||
            (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True))
            return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!TryStableVersion(tag, out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest < current || latest == current && !prerelease) return null;   // a beta takes the release of its own number

        string? url = null, sha = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("browser_download_url",out var source) || source.ValueKind!=JsonValueKind.String ||
                !TryOfficialInstallerUri(source.GetString(),tag,out var official) ||
                !asset.TryGetProperty("name",out var name) || name.ValueKind!=JsonValueKind.String ||
                !official.AbsolutePath.EndsWith("/"+name.GetString(),StringComparison.OrdinalIgnoreCase) ||
                !asset.TryGetProperty("size",out var count) || count.ValueKind!=JsonValueKind.Number ||
                !count.TryGetInt64(out long advertisedSize) || advertisedSize is <= 0 or > MaxInstallerBytes)
                continue;
            size = advertisedSize;
            url = official.AbsoluteUri;
            if (asset.TryGetProperty("digest",out var d) && d.ValueKind==JsonValueKind.String &&
                d.GetString() is string digest && digest.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase) &&
                IsSha256(digest[7..])) { sha=digest[7..]; break; }
        }
        // Never follow a page URL supplied in API JSON. Construct it from the validated tag.
        return new UpdateInfo(latest, tag, url, size, sha, $"https://github.com/{Repo}/releases/tag/{tag}");
    }

    private static bool IsSha256(string? value) => value is { Length:64 } && value.All(Uri.IsHexDigit);

    private static bool TryStableVersion(string tag, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Version? version)
    {
        string number = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        version=null;
        if(number.Length is 0 or > 32 || !number.All(c=>char.IsAsciiDigit(c)||c=='.')) return false;
        return Version.TryParse(number,out version) && version.Revision<0;
    }

    // Only the canonical repository and installer belonging to the advertised stable tag.
    internal static bool TryOfficialInstallerUri(string? url, string tag,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return false;

        var prefix = $"/{Repo}/releases/download/";
        var path = uri.AbsolutePath;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = path[prefix.Length..].Split('/');
        if (tail.Length != 2 || !tail[0].Equals(tag, StringComparison.Ordinal)) return false;

        var version = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        return TryStableVersion(tag, out _) &&
            tail[1].Equals($"One-{version}-setup.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Download the installer to a temp file and verify it. Reports 0..1.</summary>
    public static Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default) =>
        DownloadAsync(Http, info, progress, Path.GetTempPath(), ct);

    internal static async Task<string> DownloadAsync(HttpClient client, UpdateInfo info, IProgress<double>? progress,
        string tempRoot, CancellationToken ct)
    {
        if (!TryOfficialInstallerUri(info.SetupUrl, info.Tag, out var uri))
            throw new InvalidOperationException("No installer in this release");
        if (!IsSha256(info.Sha256))
            throw new InvalidOperationException("This release has no checksum to verify the installer with");
        if (info.SetupSize is <= 0 or > MaxInstallerBytes)
            throw new InvalidOperationException("Invalid installer length");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        ct=timeout.Token;
        string path=Path.Combine(tempRoot,$"One-{info.Version}-{Guid.NewGuid():N}-setup.exe");
        bool created=false;
        try
        {
            using var response=await OpenAssetAsync(client,uri,ct);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long length && length!=info.SetupSize)
                throw new InvalidOperationException("The download length differs from the release");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using(var src=await response.Content.ReadAsStreamAsync(ct))
            await using(var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,useAsync:true))
            {
                created=true; long done=0;
                var buffer=new byte[81920];
                int n;
                while((n=await src.ReadAsync(buffer,ct))>0)
                {
                    if(done+n>info.SetupSize) throw new InvalidOperationException("Installer exceeds its published length");
                    hash.AppendData(buffer,0,n);
                    await dst.WriteAsync(buffer.AsMemory(0,n),ct);
                    done+=n;
                    progress?.Report((double)done/info.SetupSize);
                }
                if(done!=info.SetupSize) throw new InvalidOperationException("Incomplete installer download");
            }
            if(!Convert.ToHexString(hash.GetHashAndReset()).Equals(info.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The downloaded installer failed the integrity check");
            return path;
        }
        catch
        {
            if(created) try { File.Delete(path); } catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static async Task<HttpResponseMessage> OpenAssetAsync(HttpClient client, Uri uri, CancellationToken ct)
    {
        for(int hop=0;hop<=3;hop++)
        {
            var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            var target=response.Headers.Location;
            response.Dispose();
            if(target==null || !IsReleaseCdn(target))
                throw new InvalidOperationException("Unexpected release download redirect");
            uri=target;
        }
        throw new InvalidOperationException("Too many release download redirects");
    }

    private static bool IsReleaseCdn(Uri uri) => uri.IsAbsoluteUri && uri.Scheme==Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo.Length==0 && uri.Fragment.Length==0 &&
        (uri.Host.Equals("release-assets.githubusercontent.com",StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("objects.githubusercontent.com",StringComparison.OrdinalIgnoreCase));

    internal static bool WasInstallCancelled(int exitCode) => exitCode is 2 or 5;

    /// <summary>Start the installer quietly and return its handle so a cancelled setup can be retried.</summary>
    internal static Process Install(string setupPath) =>
        Process.Start(new ProcessStartInfo(setupPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1") { UseShellExecute = true })
        ?? throw new InvalidOperationException("The update installer did not start.");
}
