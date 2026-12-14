using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>Adapter for the bundled, separately licensed BatteryHub 1.1.4 CLI.</summary>
internal static class OneWirelessBattery
{
    internal const int MaxOutputBytes = 64 * 1024;
    internal const string RelativeDirectory = "BatteryHub";
    private const string BatterySha256 = "78F0855B222BFC0732F78D28D1CEFC9A8FBB9BF7EFCBDF3BE52558A00F7000A2";
    private const string HeadsetSha256 = "E371DA043710DDB8FC70AF77F2CCAD1CD03F8C6F49BA423E08764AD7A94A3C40";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly SemaphoreSlim ScanGate = new(1, 1);

    internal static bool Available
    {
        get
        {
            var directory = Path.Combine(AppContext.BaseDirectory, RelativeDirectory);
            return File.Exists(Path.Combine(directory, "BatteryHub.exe")) &&
                   File.Exists(Path.Combine(directory, "headsetcontrol.exe"));
        }
    }

    internal sealed record Reading(string Name, string Method, int? Percent, bool Charging, int? Millivolts, string Key, string? Level, bool Asleep);

    internal static async Task<IReadOnlyList<Reading>> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (!await ScanGate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) return [];
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, RelativeDirectory);
            var app = Path.Combine(directory, "BatteryHub.exe");
            var headset = Path.Combine(directory, "headsetcontrol.exe");
            // Require both pinned files because upstream otherwise searches the system for headsetcontrol.exe.
            if (!Directory.Exists(directory) || IsReparsePoint(directory) ||
                !Matches(app, BatterySha256) || !Matches(headset, HeadsetSha256)) return [];
            var start = new ProcessStartInfo(app)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = directory
            };
            start.ArgumentList.Add("--json");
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

    internal static IReadOnlyList<Reading> Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxOutputBytes) return [];
        try
        {
            using var document = JsonDocument.Parse(StrictUtf8.GetString(bytes), new JsonDocumentOptions { MaxDepth = 8 });
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            var result = new List<Reading>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !True(row, "connected")) continue;
                var name = Label(row, "name", 160);
                var key = Label(row, "key", 512);
                var method = Label(row, "via", 96) ?? "";
                int? percent = Number(row, "percent") is >= 0 and <= 100 and var pct ? pct : null;
                string? level = Label(row, "level", 24)?.ToLowerInvariant();
                if (level is not ("critical" or "low" or "medium" or "high" or "full")) level = null;
                if (name == null || key == null || (percent == null && level == null) || !seen.Add(key)) continue;
                int? mv = Number(row, "millivolts") is > 0 and <= 25_000 and var value ? value : null;
                result.Add(new(name, method, percent, True(row, "charging"), mv, key, level, True(row, "asleep")));
                if (result.Count >= 64) break;
            }
            return result;
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException or InvalidOperationException) { return []; }
    }

    private static bool True(JsonElement row, string property) =>
        row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static int? Number(JsonElement row, string property) =>
        row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number) ? number : null;

    private static string? Label(JsonElement row, string property, int limit)
    {
        if (!row.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()!.Trim();
        return text.Length is > 0 && text.Length <= limit && !text.Any(char.IsControl) ? text : null;
    }
}
