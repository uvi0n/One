using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DynamicIsland.Services;

internal enum TgWsProxyState { Stopped, Running, Starting, DifferentInstallation }
internal sealed record TgWsProxyInstallation(string Executable, Version? Version);

internal static partial class TgWsProxyIntegration
{
    internal const string ExecutableName = "TgWsProxy_windows.exe";
    internal const string Releases = "https://github.com/Flowseal/tg-ws-proxy/releases";
    internal const string ReleaseApi = "https://api.github.com/repos/Flowseal/tg-ws-proxy/releases/latest";
    internal const string RegistryName = "TgWsProxy";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    internal const uint TrayStopMessage = 0x0400 + 10;
    internal const uint TrayNotifyMessage = 0x0400 + 11;
    internal const int RightButtonUp = 0x0205;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(15) };

    [GeneratedRegex(@"^TgWsProxy[0-9]{1,24}SystemTrayIcon$", RegexOptions.CultureInvariant)]
    private static partial Regex TrayName();
    [GeneratedRegex(@"^v?([0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex StableTag();

    internal static bool IsTrayClass(string name) => TrayName().IsMatch(name);

    internal static TgWsProxyInstallation? Find(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return Inspect(configured);
        var normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "TgWsProxy", ExecutableName);
        if (Inspect(normal) is { } known) return known;
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        return Inspect(RegisteredPath(run?.GetValue(RegistryName) as string));
    }

    internal static string? RegisteredPath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        string trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
            return trimmed.Length > 2 && trimmed.EndsWith('"') && trimmed.Count(c => c == '"') == 2 ? trimmed[1..^1] : null;
        return trimmed.Contains('"') ? null : trimmed;
    }

    internal static TgWsProxyInstallation? Inspect(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw) || raw.Length < 4 ||
            !char.IsAsciiLetter(raw[0]) || raw[1] != ':' || raw[2] != '\\' || raw.IndexOf(':', 2) >= 0) return null;
        try
        {
            string path = Path.GetFullPath(raw);
            if (!Path.GetFileName(path).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase) || !File.Exists(path) ||
                new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return null;
            for (string? p = Path.GetDirectoryName(path); p != null; p = Path.GetDirectoryName(p))
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return null;
            var info = FileVersionInfo.GetVersionInfo(path);
            Version? version = info.FileMajorPart > 0 ? new(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) : null;
            return new(path, version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        { return null; }
    }

    private static (int[] Owned, bool Different) FindProcesses(TgWsProxyInstallation install)
    {
        using var self = Process.GetCurrentProcess();
        var owned = new List<int>();
        bool different = false;
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExecutableName)))
        {
            using (p)
            {
                try
                {
                    if (p.HasExited || p.SessionId != self.SessionId) continue;
                    if (SamePath(p.MainModule?.FileName, install.Executable)) owned.Add(p.Id);
                    else different = true;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    try { if (!p.HasExited) different = true; } catch (InvalidOperationException) { }
                }
            }
        }
        return (owned.ToArray(), different);
    }

    private static bool SamePath(string? left, string right) => StringComparer.OrdinalIgnoreCase.Equals(left, right);

    internal static TgWsProxyState Classify(int ownedCount, bool trayReady, bool different) =>
        ownedCount > 0 ? trayReady ? TgWsProxyState.Running : TgWsProxyState.Starting :
        different ? TgWsProxyState.DifferentInstallation : TgWsProxyState.Stopped;

    internal static TgWsProxyState Status(TgWsProxyInstallation install)
    {
        var (owned, other) = FindProcesses(install);
        return Classify(owned.Length, TrayWindows(owned).Count > 0, other);
    }

    internal static void Start(TgWsProxyInstallation install)
    {
        if (Inspect(install.Executable) == null) throw new IOException("TG WS Proxy executable not found.");
        if (Status(install) != TgWsProxyState.Stopped) return;
        using var launched = Process.Start(new ProcessStartInfo
        {
            FileName = install.Executable,
            WorkingDirectory = Path.GetDirectoryName(install.Executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        if (launched == null) throw new IOException("TG WS Proxy could not be started.");
    }

    // The pinned pystray Windows protocol uses WM_USER+10 for its own graceful stop;
    // WM_USER+11 with WM_RBUTTONUP asks the tray app to show its native menu.
    // Send only to the same-session process at the selected executable's exact path,
    // and only to a documented TG WS Proxy tray class. Never force-kill or target Telegram.
    internal static bool RequestStop(TgWsProxyInstallation install) => PostToTray(install, showMenu: false);
    internal static bool ShowMenu(TgWsProxyInstallation install) => PostToTray(install, showMenu: true);

    private static bool PostToTray(TgWsProxyInstallation install, bool showMenu)
    {
        var (owned, _) = FindProcesses(install);
        bool sent = false;
        foreach (var (window, pid) in TrayWindows(owned))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                GetWindowThreadProcessId(window, out uint windowPid);
                if (windowPid != pid || process.HasExited || !SamePath(process.MainModule?.FileName, install.Executable) ||
                    !MatchesClass(window)) continue;
                if (showMenu) AllowSetForegroundWindow((uint)pid);
                sent |= PostMessage(window, showMenu ? TrayNotifyMessage : TrayStopMessage, 0,
                    showMenu ? RightButtonUp : 0);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException) { }
        }
        return sent;
    }

    private static List<(nint Window, int Pid)> TrayWindows(int[] owned)
    {
        var result = new List<(nint, int)>();
        if (owned.Length == 0) return result;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint pid);
            if (owned.Contains((int)pid) && MatchesClass(window)) result.Add((window, (int)pid));
            return true;
        }, 0);
        return result;
    }

    private static bool MatchesClass(nint window)
    {
        var cls = new StringBuilder(160);
        return GetClassName(window, cls, cls.Capacity) != 0 && IsTrayClass(cls.ToString());
    }

    internal static bool AutoStart(TgWsProxyInstallation install)
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return IsAutoStart(install.Executable, run?.GetValue(RegistryName) as string, approved?.GetValue(RegistryName) as byte[]);
    }

    internal static bool IsAutoStart(string executable, string? command, byte[]? approval) =>
        SamePath(RegisteredPath(command), executable) && (approval == null || approval is [2, ..]);

    internal static void SetAutoStart(TgWsProxyInstallation install, bool enable)
    {
        if (Inspect(install.Executable) == null) throw new IOException("TG WS Proxy executable not found.");
        using var run = Registry.CurrentUser.CreateSubKey(RunKey) ?? throw new IOException("Windows Run settings unavailable.");
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        string? existing = run.GetValue(RegistryName) as string;
        if (existing != null && !SamePath(RegisteredPath(existing), install.Executable))
            throw new InvalidOperationException("Windows startup points to a different copy of TG WS Proxy.");
        if (enable)
        {
            if (approved?.GetValue(RegistryName) is byte[] bytes && bytes.Length > 0 && bytes[0] != 2)
            {
                if (bytes[0] != 3 || bytes.Length != 12) throw new IOException("Unexpected Windows startup state.");
                byte[] enabled = new byte[12]; enabled[0] = 2;
                approved.SetValue(RegistryName, enabled, RegistryValueKind.Binary);
            }
            run.SetValue(RegistryName, "\"" + install.Executable + "\"", RegistryValueKind.String);
        }
        else if (existing != null)
            run.DeleteValue(RegistryName, false);
    }

    internal static Version ParseStableRelease(string response)
    {
        using var parsed = JsonDocument.Parse(response);
        var body = parsed.RootElement;
        var tag = StableTag().Match(body.GetProperty("tag_name").GetString() ?? "");
        if (!tag.Success || body.GetProperty("draft").GetBoolean() || body.GetProperty("prerelease").GetBoolean() ||
            !Version.TryParse(tag.Groups[1].Value, out var version))
            throw new InvalidDataException("The response did not contain a stable Flowseal version.");
        return version;
    }

    internal static async Task<Version> LatestVersionAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleaseApi);
        request.Headers.UserAgent.ParseAdd("One-TgWsProxy/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var text = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (text.Length + n > 512 * 1024) throw new InvalidDataException("The GitHub response is too large.");
            await text.WriteAsync(buffer.AsMemory(0, n), timeout.Token).ConfigureAwait(false);
        }
        return ParseStableRelease(Encoding.UTF8.GetString(text.ToArray()));
    }

    private delegate bool EnumCallback(nint window, nint state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, nint state);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool PostMessage(nint window, uint message, nint wparam, nint lparam);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
}
