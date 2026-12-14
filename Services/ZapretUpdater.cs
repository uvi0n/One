using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

internal sealed record ZapretRelease(Version Version, Uri Archive, Uri AssetApi, long Size, string Digest);

internal static partial class ZapretUpdater
{
    private const string Project = "Flowseal/zapret-discord-youtube";
    private const string RepoApi = "https://api.github.com/repos/" + Project;
    private const long MaxArchive = 64L * 1024 * 1024;
    private const long MaxExtracted = 256L * 1024 * 1024;
    private const int MaxEntries = 4096;
    private static readonly string[] UserLists =
        ["ipset-exclude-user.txt", "list-general-user.txt", "list-exclude-user.txt"];
    private static readonly string[] UserFlags =
        ["game_filter.enabled", "youtube_ws.enabled", "check_updates.enabled"];
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan };

    [GeneratedRegex(@"^(?:v)?[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericVersion();
    [GeneratedRegex(@"(?im)^\s*@?set\s+""LOCAL_VERSION=(?:v)?([0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6})""\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptVersion();
    [GeneratedRegex(@"^sha256:([a-fA-F0-9]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex DigestFormat();
    [GeneratedRegex(@"^(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedFile();

    internal static Version? InstalledVersion(string root)
    {
        try
        {
            string path = Path.Combine(root, "service.bat");
            if (new FileInfo(path).Length > 512 * 1024) return null;
            string body = File.ReadAllText(path, Encoding.UTF8);
            var matches = ScriptVersion().Matches(body);
            return matches.Count == 1 && Version.TryParse(matches[0].Groups[1].Value, out var version) ? version : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static ZapretRelease ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? tag = root.GetProperty("tag_name").GetString();
        if (tag == null || !NumericVersion().IsMatch(tag) ||
            !Version.TryParse(tag.TrimStart('v'), out var version) ||
            root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Not a stable Flowseal tag.");

        string name = $"zapret-discord-youtube-{tag.TrimStart('v')}.zip";
        string expected = $"https://github.com/{Project}/releases/download/{tag}/{name}";
        ZapretRelease? match = null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name) continue;
            var digest = DigestFormat().Match(asset.GetProperty("digest").GetString() ?? "");
            long size = asset.GetProperty("size").GetInt64();
            long id = asset.GetProperty("id").GetInt64();
            if (match != null || id <= 0 || !digest.Success || size is <= 0 or > MaxArchive ||
                asset.GetProperty("browser_download_url").GetString() != expected)
                throw new InvalidDataException("The Flowseal ZIP identity or SHA-256 is missing or invalid.");
            match = new(version, new Uri(expected), new Uri($"{RepoApi}/releases/assets/{id}"), size, digest.Groups[1].Value);
        }
        return match ?? throw new InvalidDataException("The official Flowseal ZIP was not found.");
    }

    internal static async Task<ZapretRelease> CheckAsync(CancellationToken cancellation)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        wait.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await GetAsync(new Uri($"{RepoApi}/releases/latest"), "application/vnd.github+json", wait.Token).ConfigureAwait(false);
        using var json = new MemoryStream();
        await CopyLimitedAsync(response, json, 512 * 1024, wait.Token).ConfigureAwait(false);
        return ParseRelease(Encoding.UTF8.GetString(json.ToArray()));
    }

    internal static async Task<string> ApplyAsync(ZapretInstallation installed, Version current, ZapretRelease release, CancellationToken cancellation)
    {
        EnsureDedicatedRoot(installed.Root);
        if (InstalledVersion(installed.Root) != current || current >= release.Version || ZapretIntegration.Status(installed) != ZapretState.Off)
            throw new InvalidOperationException("The installed version changed or Zapret is running. Stop Zapret and check again.");

        string parent = Path.GetDirectoryName(installed.Root)!;
        string stage = Path.Combine(parent, ".one-zapret-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var zip = Path.Combine(stage, "release.zip");
        var unpack = Path.Combine(stage, "unpack");
        try
        {
            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                wait.CancelAfter(TimeSpan.FromSeconds(45));
                await DownloadAsync(release.Archive, release.Size, zip, wait.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                wait.CancelAfter(TimeSpan.FromSeconds(60));
                await DownloadAsync(release.AssetApi, release.Size, zip, wait.Token).ConfigureAwait(false);
            }
            cancellation.ThrowIfCancellationRequested();
            return await Task.Run(() => UnpackAndReplace(installed, current, release, zip, unpack, RequireStopped, cancellation), cancellation).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (Path.GetDirectoryName(stage) == parent && (File.GetAttributes(stage) & FileAttributes.ReparsePoint) == 0)
                    Directory.Delete(stage, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void RequireStopped(ZapretInstallation installed)
    {
        if (ZapretIntegration.Status(installed) != ZapretState.Off)
            throw new InvalidOperationException("Close Zapret before applying the update.");
    }

    private static async Task DownloadAsync(Uri uri, long expected, string target, CancellationToken cancellation)
    {
        using var response = await GetAsync(uri, "application/octet-stream", cancellation).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long declared && declared != expected)
            throw new InvalidDataException("The download size does not match the official ZIP.");
        await using var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
        if (await CopyLimitedAsync(response, file, expected, cancellation).ConfigureAwait(false) != expected)
            throw new InvalidDataException("The official ZIP download was incomplete.");
    }


    private static async Task<HttpResponseMessage> GetAsync(Uri uri, string accept, CancellationToken token)
    {
        for (int i = 0; i < 5; i++)
        {
            if (!TrustedWebAsset(uri)) throw new InvalidDataException("The official download redirected outside GitHub.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("One-ZapretUpdater/1.0");
            request.Headers.Accept.ParseAdd(accept);
            if (uri.Host == "api.github.com") request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                using (response)
                {
                    if (response.Headers.Location is not { } next) throw new HttpRequestException("GitHub redirect was missing.");
                    uri = new Uri(uri, next);
                }
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"GitHub returned HTTP {(int)status}.", null, status);
            }
            return response;
        }
        throw new HttpRequestException("Too many redirects for the official Zapret ZIP.");
    }

    internal static bool TrustedWebAsset(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == "https" &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        (uri.Host switch
        {
            "api.github.com" => uri.AbsolutePath.StartsWith($"/repos/{Project}/releases/", StringComparison.Ordinal),
            "github.com" => uri.AbsolutePath.StartsWith($"/{Project}/releases/download/", StringComparison.Ordinal),
            "release-assets.githubusercontent.com" or "objects.githubusercontent.com" => true,
            _ => false
        });

    private static async Task<long> CopyLimitedAsync(HttpResponseMessage response, Stream output, long limit, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("GitHub response exceeds the expected size.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[65536];
        long total = 0;
        int n;
        while ((n = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            total += n;
            if (total > limit) throw new InvalidDataException("GitHub response exceeds the expected size.");
            await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
        }
        return total;
    }

    internal static void EnsureDedicatedRoot(string root)
    {
        if (ZapretIntegration.Inspect(root) == null) throw new IOException("The selected directory is not a local Zapret installation.");
        var safeRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            AppContext.BaseDirectory
        };
        if (safeRoots.Any(p => !string.IsNullOrEmpty(p) && Path.TrimEndingDirectorySeparator(p).Equals(root, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Zapret must be placed in its own folder before it can be replaced.");
        var allowedFolders = new HashSet<string>(["bin", "lists", "lua", "utils", ".service"], StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
            if (!allowedFolders.Contains(Path.GetFileName(folder)) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("The selected folder contains another directory; it cannot safely be replaced as a Zapret installation.");
    }

    internal static string UnpackAndReplace(ZapretInstallation installed, Version current, ZapretRelease release,
        string zip, string unpack, Action<ZapretInstallation> ensureStopped, CancellationToken cancellation)
    {
        EnsureDedicatedRoot(installed.Root);
        if (InstalledVersion(installed.Root) != current || current >= release.Version)
            throw new InvalidDataException("The selected installation version changed.");
        using (var file = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (file.Length != release.Size || !Convert.ToHexString(SHA256.HashData(file)).Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The ZIP SHA-256 does not match the official release.");
            file.Position = 0;
            Extract(file, unpack, cancellation);
        }
        string fresh = Directory.EnumerateFiles(unpack).Any()
            ? unpack
            : Directory.EnumerateDirectories(unpack).SingleOrDefault() ?? throw new InvalidDataException("Unexpected release layout.");
        if (ZapretIntegration.Inspect(fresh) == null || InstalledVersion(fresh) != release.Version)
            throw new InvalidDataException("The archive does not contain the expected Zapret version.");

        Preserve(installed.Root, fresh, "lists", UserLists, 4L * 1024 * 1024);
        Preserve(installed.Root, fresh, "utils", UserFlags, 4096);
        cancellation.ThrowIfCancellationRequested();
        using var mutex = new Mutex(false, @"Local\uvi0n.One.ZapretUpdate");
        bool entered;
        try { entered = mutex.WaitOne(TimeSpan.FromSeconds(1)); }
        catch (AbandonedMutexException) { entered = true; }
        if (!entered) throw new IOException("Another Zapret update is being applied.");
        try
        {
            EnsureDedicatedRoot(installed.Root);
            if (InstalledVersion(installed.Root) != current) throw new IOException("Zapret changed during the download.");
            ensureStopped(installed);
            string backup = installed.Root + ".previous-" + current + "-" + Guid.NewGuid().ToString("N")[..8];
            Directory.Move(installed.Root, backup); // same disk; keep a rollback, outside the selected installation path
            try { Directory.Move(fresh, installed.Root); }
            catch
            {
                try { Directory.Move(backup, installed.Root); }
                catch (Exception error) { throw new IOException($"Could not restore automatically. Previous files: {backup}", error); }
                throw;
            }
            return backup;
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static void Preserve(string oldRoot, string newRoot, string group, IEnumerable<string> names, long limit)
    {
        string oldDir = Path.Combine(oldRoot, group);
        if (!Directory.Exists(oldDir) || (File.GetAttributes(oldDir) & FileAttributes.ReparsePoint) != 0) return;
        foreach (string name in names)
        {
            var old = new FileInfo(Path.Combine(oldDir, name));
            if (!old.Exists || (old.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) continue;
            if (old.Length > limit) throw new IOException($"User file too large to preserve: {name}");
            string dir = Path.Combine(newRoot, group);
            Directory.CreateDirectory(dir);
            File.Copy(old.FullName, Path.Combine(dir, name), overwrite: true);
        }
    }

    internal static void Extract(Stream zip, string destination, CancellationToken cancellation)
    {
        Directory.CreateDirectory(destination);
        string prefix = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is 0 or > MaxEntries) throw new InvalidDataException("Unexpected ZIP entry count.");
        long total = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            string name = entry.FullName.Replace('\\', '/');
            bool folder = name.EndsWith('/');
            var parts = (folder ? name[..^1] : name).Split('/');
            if (parts.Any(p => string.IsNullOrEmpty(p) || p is "." or ".." || p.EndsWith('.') || p.EndsWith(' ') ||
                p.Any(c => c < 32 || "<>:\"|?*".Contains(c)) || ReservedFile().IsMatch(p)))
                throw new InvalidDataException("Unsafe path in Zapret ZIP.");
            int unix = (entry.ExternalAttributes >> 16) & 0xF000;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                unix != 0 && unix != (folder ? 0x4000 : 0x8000))
                throw new InvalidDataException("Links and special entries in ZIP are not allowed.");
            string full = Path.GetFullPath(Path.Combine(prefix, Path.Combine(parts)));
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !seen.Add(full))
                throw new InvalidDataException("ZIP entry is outside the target or duplicates another entry.");
            if (folder)
            {
                if (entry.Length != 0) throw new InvalidDataException("Unexpected data in a ZIP directory entry.");
                Directory.CreateDirectory(full);
                continue;
            }
            total = checked(total + entry.Length);
            if (total > MaxExtracted) throw new InvalidDataException("Expanded ZIP exceeds the allowed size.");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using var input = entry.Open();
            using var output = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[65536];
            long remaining = entry.Length;
            int n;
            while ((n = input.Read(buffer)) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                remaining -= n;
                if (remaining < 0) throw new InvalidDataException("ZIP entry writes more data than declared.");
                output.Write(buffer, 0, n);
            }
            if (remaining != 0) throw new InvalidDataException("ZIP entry was incomplete.");
        }
    }
}
