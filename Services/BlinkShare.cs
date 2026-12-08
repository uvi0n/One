using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>One's own verified, headless Blink module; never discover or download a separate Blink.</summary>
internal static class BlinkShare
{
    internal const int MaxFiles = 128;
    internal const string Worker = "One.Blink.Worker.exe";
    internal const string Relay = "cloudflared.exe";
    internal const string BackupKey = "lhr_hosts";
    private const string Manifest = "sha256.txt";

    internal static string? FindPackage(string baseDirectory, bool backup = false)
    {
        try
        {
            var directory = Path.Combine(baseDirectory, "One.Blink");
            var manifest = Path.Combine(directory, Manifest);
            if (!RegularPath(manifest) || new FileInfo(manifest).Length is 0 or > 1024) return null;
            var entries = File.ReadAllLines(manifest);
            if (entries.Length is < 2 or > 3 || (backup && entries.Length != 3)) return null;
            foreach (var name in backup ? new[] { Worker, Relay, BackupKey } : new[] { Worker, Relay })
            {
                var matches = entries.Where(s => s.EndsWith("  " + name, StringComparison.Ordinal)).ToArray();
                if (matches.Length != 1 || matches[0].Length != 66 + name.Length) return null;
                var hash = Convert.FromHexString(matches[0][..64]);
                var path = Path.Combine(directory, name);
                if (!RegularPath(path)) return null;
                using var input = File.OpenRead(path);
                if (!CryptographicOperations.FixedTimeEquals(hash, SHA256.HashData(input))) return null;
            }
            return directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        { return null; }
    }

    internal static string[]? PrepareFiles(IReadOnlyList<string> dropped)
    {
        if (dropped.Count is 0 or > MaxFiles) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        var characters = 0L;
        foreach (var path in dropped)
        {
            if (!RegularPath(path)) return null;
            var full = Path.GetFullPath(path);
            if (!seen.Add(full)) continue;
            characters += full.Length;
            if (characters > 24_000) return null;
            files.Add(full);
        }
        return files.ToArray();
    }

    internal static bool ValidPublicLink(string? link, bool backup = false) => link is { Length: <= 160 } &&
        Regex.IsMatch(link, backup ? @"\Ahttps://[a-z0-9-]+\.(?:app\.)?lhr\.life/[a-f0-9]{64}/\z" : @"\Ahttps://[a-z0-9-]+\.trycloudflare\.com/[a-f0-9]{64}/\z", RegexOptions.CultureInvariant);

    private sealed class InlineProgress(Action<string?> report) : IProgress<string?>
    {
        public void Report(string? link) => report(link);
    }

    // Only try the backup before the first working URL. Never silently replace a URL
    // someone may already have copied. Both providers are disclosed before sharing.
    internal static async Task RunWithFallback(Func<bool, TimeSpan, Action, Task> attempt, CancellationToken stop)
    {
        var ready = false;
        try { await attempt(false, TimeSpan.FromSeconds(8), () => ready = true); }
        catch (Exception ex) when (!ready && !stop.IsCancellationRequested &&
            (ex is TimeoutException || ex is IOException and not FileNotFoundException))
        {
            stop.ThrowIfCancellationRequested();
            await attempt(true, TimeSpan.FromSeconds(15), () => { });
        }
    }

    internal static Task RunAutomatic(string[] dropped, IProgress<(bool Backup, string? Link)> progress, CancellationToken stop) =>
        RunWithFallback((backup, deadline, ready) =>
        {
            progress.Report((backup, null));
            return RunConfirmed(dropped, new InlineProgress(link =>
            {
                if (link != null) ready();
                progress.Report((backup, link));
            }), stop, backup, deadline);
        }, stop);

    // This method is called only from the second, explicit consent action.
    internal static async Task RunConfirmed(string[] dropped, IProgress<string?> progress, CancellationToken stop, bool backup = false, TimeSpan? waitForLink = null)
    {
        var files = PrepareFiles(dropped) ?? throw new InvalidOperationException();
        var directory = await Task.Run(() => FindPackage(AppContext.BaseDirectory, backup), stop)
            ?? throw new FileNotFoundException();
        stop.ThrowIfCancellationRequested();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(directory, Worker))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            },
        };
        if (!process.Start()) throw new IOException();
        using var cancellation = stop.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        var discardErrors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, stop);
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var connecting = true;
        connect.CancelAfter(waitForLink ?? TimeSpan.FromSeconds(25));
        try
        {
            await process.StandardInput.WriteLineAsync(backup ? "ONE-BLINK/LHR/1" : "ONE-BLINK/1");
            await process.StandardInput.WriteLineAsync(files.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var file in files)
                await process.StandardInput.WriteLineAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(file)));
            await process.StandardInput.FlushAsync(stop);
            while (await process.StandardOutput.ReadLineAsync(connect.Token) is { } line)
            {
                if (line == "PENDING")
                {
                    if (!connecting) { connecting = true; connect.CancelAfter(TimeSpan.FromSeconds(25)); }
                    progress.Report(null);
                }
                else if (line.StartsWith("READY ", StringComparison.Ordinal) && ValidPublicLink(line[6..], backup))
                {
                    connecting = false;
                    connect.CancelAfter(Timeout.InfiniteTimeSpan);
                    progress.Report(line[6..]);
                }
                else throw new IOException();
            }
            await process.WaitForExitAsync(stop);
            await discardErrors;
            if (process.ExitCode != 0) throw new IOException();
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested && connect.IsCancellationRequested)
        {
            throw new TimeoutException("Blink relay did not confirm a working link in time.");
        }
        finally
        {
            // Closing the pipe stops the worker even if One is terminated and can't execute this finally.
            process.StandardInput.Dispose();
            if (!process.HasExited)
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await process.WaitForExitAsync(deadline.Token); }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                }
            }
        }
    }

    private static bool RegularPath(string? path)
    {
        if (path is not { Length: >= 3 } ||
            path[0] is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z') ||
            path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0 ||
            path.Contains('\0') || !Path.IsPathFullyQualified(path)) return false;
        try
        {
            var full = Path.GetFullPath(path);
            var file = new FileInfo(full);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            if (new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network) return false;
            for (var directory = file.Directory; directory != null; directory = directory.Parent)
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { return false; }
    }
}
