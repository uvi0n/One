using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland.Services;

internal sealed record ZapretInstallation(string Root, string[] Profiles)
{
    internal string Engine => Path.Combine(Root, "bin", "winws2.exe");
}

internal enum ZapretState { Off, On, Other, Unknown }

internal static partial class ZapretIntegration
{
    [GeneratedRegex(@"^general(?: \([A-Z0-9 -]{1,48}\))?\.bat$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfileName();
    private const string ServiceScript = "service.bat";

    internal static ZapretInstallation? Inspect(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw) ||
            raw.IndexOfAny(['%', '!', '^', '&', '|', '<', '>', '"', '\r', '\n']) >= 0 ||
            raw.Length < 4 || raw[1] != ':' || raw[2] != '\\' || raw.IndexOf(':', 2) >= 0) return null;
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
            if (root.Length <= 3 || new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network) return null;
            for (string? p = root; p != null; p = Path.GetDirectoryName(p))
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return null;
            string bin = Path.Combine(root, "bin");
            if ((File.GetAttributes(bin) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory ||
                !Regular(Path.Combine(root, ServiceScript)) ||
                !Regular(Path.Combine(bin, "winws2.exe")) ||
                !Regular(Path.Combine(bin, "WinDivert64.sys"))) return null;
            var profiles = Directory.EnumerateFiles(root, "general*.bat", SearchOption.TopDirectoryOnly)
                .Select(p => (File: p, Name: Path.GetFileName(p)))
                .Where(x => ProfileName().IsMatch(x.Name) && Regular(x.File))
                .Select(x => x.Name).OrderBy(n => n.Equals("general.bat", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            return profiles.Length == 0 ? null : new(root, profiles);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    private static bool Regular(string path) => File.Exists(path) &&
        (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) == 0;

    internal static string? Script(ZapretInstallation installation, string requested)
    {
        var current = Inspect(installation.Root);
        if (current == null) return null;
        if (requested == ServiceScript) return ServiceScript;
        return current.Profiles.FirstOrDefault(x => x.Equals(requested, StringComparison.OrdinalIgnoreCase));
    }

    internal static string CommandArguments(string scriptPath) => $"/d /s /v:off /c \"\"{scriptPath}\"\"";

    internal static Process? Launch(ZapretInstallation installation, string requested)
    {
        var script = Script(installation, requested) ?? throw new IOException("Zapret script is missing or invalid.");
        // ShellExecute elevation can change the working directory. Use the validated absolute
        // script path; the folder gate rejects cmd metacharacters and substitutions.
        return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = installation.Root,
            Arguments = CommandArguments(Path.Combine(installation.Root, script)),
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = requested == ServiceScript ? ProcessWindowStyle.Normal : ProcessWindowStyle.Minimized
        });
    }

    internal static Process? RequestStop(ZapretInstallation installation)
    {
        string exe = Environment.ProcessPath ?? throw new IOException("One executable not found.");
        var start = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add("--one-zapret-stop");
        start.ArgumentList.Add(installation.Root);
        return Process.Start(start);
    }

    internal static ZapretState Classify(string expected, IEnumerable<string?> paths)
    {
        bool other = false, unknown = false;
        foreach (string? path in paths)
        {
            if (path == null) unknown = true;
            else if (StringComparer.OrdinalIgnoreCase.Equals(expected, path)) return ZapretState.On;
            else other = true;
        }
        return unknown ? ZapretState.Unknown : other ? ZapretState.Other : ZapretState.Off;
    }

    internal static ZapretState Status(ZapretInstallation installation)
    {
        var paths = new List<string?>();
        foreach (var process in Process.GetProcessesByName("winws2"))
        {
            using (process)
            using (var handle = OpenProcess(0x1000, false, process.Id))
            {
                if (handle.IsInvalid && Marshal.GetLastWin32Error() == 87) continue; // already exited
                paths.Add(ImagePath(handle));
            }
        }
        return Classify(installation.Engine, paths);
    }

    private static string? ImagePath(SafeProcessHandle handle)
    {
        var buf = new StringBuilder(32768);
        int size = buf.Capacity;
        return !handle.IsInvalid && QueryFullProcessImageName(handle, 0, buf, ref size) ? buf.ToString() : null;
    }

    internal static int StopHelper(string[] args)
    {
        if (args.Length != 2 || Inspect(args[1]) is not { } target) return 2;
        try { return StopOwnedProcesses(target.Engine, StopServiceIfOwned(target.Engine)) ? 0 : 3; }
        catch { return 3; }
    }

    internal static bool StopOwnedProcesses(string expectedExe, int registeredPid = 0)
    {
        bool ok = true;
        foreach (var process in Process.GetProcessesByName("winws2"))
        {
            using (process)
            {
                if (process.Id == registeredPid) continue; // managed by SCM; don't trigger recovery by killing it
                using var handle = OpenProcess(0x1001, false, process.Id);
                if (StringComparer.OrdinalIgnoreCase.Equals(ImagePath(handle), expectedExe))
                    ok &= TerminateProcess(handle, 0);
            }
        }
        return ok;
    }

    private static int StopServiceIfOwned(string expectedExe)
    {
        IntPtr manager = OpenSCManager(null, null, 1);
        if (manager == IntPtr.Zero) return 0;
        try
        {
            IntPtr service = OpenService(manager, "zapret", 0x24); // QUERY_STATUS | STOP, never CREATE or DELETE
            if (service == IntPtr.Zero) return 0;
            try
            {
                if (!QueryServiceStatusEx(service, 0, out var info, Marshal.SizeOf<ServiceStatusProcess>(), out _) ||
                    info.ProcessId <= 0 || info.State == 1) return 0;
                using var handle = OpenProcess(0x1000, false, info.ProcessId);
                if (!StringComparer.OrdinalIgnoreCase.Equals(ImagePath(handle), expectedExe)) return 0;
                int pid = info.ProcessId;
                // Don't issue service commands for another installation even if it uses the same service name.
                if (info.State != 3 && ControlService(service, 1, out _))
                {
                    for (int i = 0; i < 30; i++)
                    {
                        if (!QueryServiceStatusEx(service, 0, out info, Marshal.SizeOf<ServiceStatusProcess>(), out _) || info.State == 1) break;
                        Thread.Sleep(100);
                    }
                }
                return pid;
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int Type, State, Accepted, Win32Code, SpecificCode, CheckPoint, WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public int Type, State, Accepted, Win32Code, SpecificCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle handle, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle handle, int code);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string name, int access);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int level, out ServiceStatusProcess status, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr service, int control, out ServiceStatus status);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
