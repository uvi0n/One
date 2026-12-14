using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>Adapter for the separately shipped, unmodified GPL Wireless Battery 1.0.0 CLI.</summary>
internal static partial class OneWirelessBattery
{
    internal const int MaxOutputBytes = 32 * 1024;
    internal const string RelativeDirectory = "WirelessBattery";
    private const string BatterySha256 = "D0744EDA0D075CD7355AFEBECFA295619FE32F5127AFFEFAB44D625BE51A18AC";
    private const string HeadsetSha256 = "E371DA043710DDB8FC70AF77F2CCAD1CD03F8C6F49BA423E08764AD7A94A3C40";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly SemaphoreSlim ScanGate = new(1, 1);

    internal static bool Available
    {
        get
        {
            var directory = Path.Combine(AppContext.BaseDirectory, RelativeDirectory);
            return File.Exists(Path.Combine(directory, "WirelessBattery.exe")) &&
                   File.Exists(Path.Combine(directory, "headsetcontrol.exe"));
        }
    }

    internal sealed record Reading(string Name, string Method, int Percent, bool Charging, int? Millivolts, string Key);

    internal static async Task<IReadOnlyList<Reading>> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (!await ScanGate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return [];
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, RelativeDirectory);
            var app = Path.Combine(directory, "WirelessBattery.exe");
            var headset = Path.Combine(directory, "headsetcontrol.exe");
            // Require both pinned files because upstream otherwise searches the system for headsetcontrol.exe.
            if (!Directory.Exists(directory) || IsReparsePoint(directory) ||
                !Matches(app, BatterySha256) || !Matches(headset, HeadsetSha256)) return [];
            var start = new ProcessStartInfo(app)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = directory
            };
            start.ArgumentList.Add("--list");
            start.Environment["PATH"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var token = timeout.Token;
            using var process = Process.Start(start);
            if (process == null) return [];
            var output = ReadBoundedAsync(process.StandardOutput.BaseStream, token);
            var errors = ReadBoundedAsync(process.StandardError.BaseStream, token);
            try
            {
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                var bytes = await output.ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                return process.ExitCode == 0 ? Parse(bytes) : [];
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
                // Observe both read tasks on timeout/cancellation as well as success.
                try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return []; }
        finally { ScanGate.Release(); }
    }

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool Matches(string path, string expected)
    {
        if (!File.Exists(path) || IsReparsePoint(path)) return false;
        using var file = File.OpenRead(path);
        if (file.Length == 0 || file.Length > 4 * 1024 * 1024) return false;
        return Convert.ToHexString(SHA256.HashData(file)) == expected;
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[MaxOutputBytes + 1];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total), token).ConfigureAwait(false);
            if (read == 0) return buffer[..total];
            total += read;
        }
        throw new IOException("Wireless Battery output exceeds its limit.");
    }

    [GeneratedRegex(@"^(?<name>[^\p{C}]{1,160}?)  \[(?<method>[^\[\]\p{C}]{1,64})\]  (?<percent>[0-9]{1,3})%(?<charging>, charging)?(?:, (?<mv>[0-9]{1,5}) mV)?   \((?<key>[^\p{C}]{1,512})\)$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ReadingLine();

    internal static IReadOnlyList<Reading> Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxOutputBytes) return [];
        string output;
        try { output = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return []; }
        var result = new List<Reading>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 800) continue;
            var match = ReadingLine().Match(line);
            if (!match.Success) continue;  // coarse, asleep, off and unknown are not percentages
            if (!int.TryParse(match.Groups["percent"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var pct) || pct > 100) continue;
            var name = match.Groups["name"].Value.Trim();
            var method = match.Groups["method"].Value.Trim();
            var key = match.Groups["key"].Value;
            if (name.Length == 0 || method.Length == 0 || !seen.Add(key)) continue;
            int? mv = int.TryParse(match.Groups["mv"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
            result.Add(new(name, method, pct, match.Groups["charging"].Success, mv, key));
            if (result.Count >= 64) break;
        }
        return result;
    }
}
