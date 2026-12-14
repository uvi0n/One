using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace DynamicIsland.Services;

// Small local command surface. No file paths, endpoint identifiers or arbitrary commands.
internal sealed class MixHeadphoneClient
{
    private const int MaxReply = 8192;
    private static readonly UTF8Encoding Wire = new(false, true);
    private readonly string? _pipeName;

    private readonly string? _nonce;
    private Process? _engine;
    private long _launchAt;
    internal string? UnavailableReason { get; private set; }

    internal MixHeadphoneClient()
    {
        _nonce = Guid.NewGuid().ToString("N");
        _pipeName = PipeName(_nonce);
    }

    private void EnsureBundledEngine()
    {
        if (_nonce == null || _pipeName == null) return; // injected test transport
        try
        {
            if (_engine is { HasExited: false }) return;
            if (_engine != null)
            {
                if (_engine.ExitCode == 4) UnavailableReason = "Закрой старый Mix, чтобы избежать двойного звука.";
                _engine.Dispose();
                _engine = null;
            }
            if (Environment.TickCount64 < _launchAt) return;
            _launchAt = Environment.TickCount64 + 8000;
            string directory = Path.Combine(AppContext.BaseDirectory, "OneAudio");
            string executable = Path.Combine(directory, "One.MixEngine.exe");
            if (!File.Exists(executable) ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(executable) & FileAttributes.ReparsePoint) != 0)
            {
                UnavailableReason = "В этой сборке нет встроенного аудиомодуля.";
                return;
            }
            using var self = Process.GetCurrentProcess();
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory };
            start.ArgumentList.Add("--one-host");
            start.ArgumentList.Add(self.Id.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(self.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(_nonce);
            _engine = Process.Start(start);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    internal MixHeadphoneClient(string? pipeName) => _pipeName = pipeName;

    internal sealed record App(string Name, int HeadphonesLevel, bool HeadphonesAvailable, bool Split, bool Pending, int? DesktopLevel, bool Adjustable, bool Signal);

    private static string? PipeName(string nonce)
    {
        try
        {
            using var user = WindowsIdentity.GetCurrent();
            using var self = Process.GetCurrentProcess();
            return user.User is { } sid ? $"uvi0n.OneMix.engine.v1.{sid.Value}.{self.SessionId}.{nonce}" : null;
        }
        catch { return null; }
    }

    internal static bool IsAppName(string name) =>
        name.Length is > 0 and <= 100 && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or ' ' or '+' or '(' or ')');

    internal async Task<IReadOnlyDictionary<string, App>?> ListAsync(bool meter = false)
    {
        EnsureBundledEngine();
        var reply = await ExchangeAsync(meter ? "LIST\tMETER" : "LIST").ConfigureAwait(false);
        if (reply != null) UnavailableReason = null;
        return reply == null ? null : ParseSnapshot(reply);
    }

    // Startup only reads the audio catalog. It never writes a level, creates a split, or changes the default output.
    internal async Task<IReadOnlyDictionary<string, App>?> WarmAsync(bool meter)
    {
        IReadOnlyDictionary<string, App>? last = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            var snapshot = await ListAsync(meter).ConfigureAwait(false);
            if (snapshot != null) last = snapshot;
            if (last is { Count: > 0 } || UnavailableReason != null) break;
            if (attempt < 3) await Task.Delay(350).ConfigureAwait(false);
        }
        return last;
    }

    internal async Task<bool> SetAsync(string name, bool headphones, int percent)
    {
        if (!IsAppName(name) || percent < 0 || percent > (headphones ? MixerFaderCurve.MaxPercent : 100)) return false;
        string command = (headphones ? "HEAD\t" : "PC\t") + name + "\t" + percent.ToString(CultureInfo.InvariantCulture);
        return await ExchangeAsync(command).ConfigureAwait(false) == "OK\n";
    }

    internal static IReadOnlyDictionary<string, App>? ParseSnapshot(string reply)
    {
        if (reply.Length > MaxReply || !reply.StartsWith("OK\n", StringComparison.Ordinal) || !reply.EndsWith('\n')) return null;
        var result = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        var lines = reply.Split('\n');
        if (lines.Length > 47) return null;
        for (int i = 1; i < lines.Length - 1; i++)
        {
            var f = lines[i].Split('\t');
            if (f.Length != 4 || !IsAppName(f[0]) ||
                !int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ear) || ear is < 0 or > 1600 ||
                !int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out var flags) || flags is < 0 or > 31)
                return null;
            int? pc = null;
            if (f[3] != "-")
            {
                if (!int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v is < 0 or > 100) return null;
                pc = v;
            }
            if (!result.TryAdd(f[0], new App(f[0], ear, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, pc, (flags & 8) != 0, (flags & 16) != 0)))
                return null; // basename ambiguity may never target a different process
        }
        return result;
    }

    private async Task<string?> ExchangeAsync(string request)
    {
        if (_pipeName == null) return null;
        try
        {
            using var timeout = new CancellationTokenSource(700);
            await using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(160, timeout.Token).ConfigureAwait(false);
            byte[] requestBytes = Wire.GetBytes(request + "\n");
            await pipe.WriteAsync(requestBytes, timeout.Token).ConfigureAwait(false);
            byte[] buffer = new byte[MaxReply + 1];
            int count = 0;
            while (count < buffer.Length)
            {
                int n = await pipe.ReadAsync(buffer.AsMemory(count), timeout.Token).ConfigureAwait(false);
                if (n == 0) return Wire.GetString(buffer, 0, count);
                count += n;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException or DecoderFallbackException)
        {
            // The installed Mix may be an older version or may exit at any moment.
        }
        return null;
    }
}
