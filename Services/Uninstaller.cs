using System.Diagnostics;
using System.IO;

namespace DynamicIsland.Services;

/// <summary>
/// Removing the app cleanly: its Claude Code hooks, the autostart entry and (if asked) settings, notes and chat logins.
/// Installed files use the installer manifest; portable application files are left in place.
/// </summary>
public static class Uninstaller
{
    public static string AppDataFolder => OneProfile.Roaming;
    public static string LocalDataFolder => OneProfile.Local;

    /// <summary>The installer's uninstaller next to the exe, when the app was installed with the setup.</summary>
    public static string? InstalledUninstaller =>
        OneProfile.IsPreview ? null : Directory.EnumerateFiles(AppContext.BaseDirectory, "unins*.exe").FirstOrDefault();

    /// <summary>Running from a source checkout (bin\Release): never delete that folder.</summary>
    public static bool IsDevBuild
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                if (dir.EnumerateFiles("*.csproj").Any()) return true;
            return false;
        }
    }

    /// <summary>Undo everything the app registered outside its folder (safe to run more than once).</summary>
    public static void RemoveRegistrations()
    {
        if (OneProfile.IsPreview) return;
        try { if (Settings.Current.CleanDesktop) CleanDesktop.Apply(false, Settings.Current.TaskbarWasAutoHide, Settings.Current.IconsWereVisible); } catch (Exception ex) { Log.Write("uninstall: clean desktop: " + ex.GetType().Name + ": " + ex.Message); }
        try { if (ClaudeHooks.IsInstalled) ClaudeHooks.Uninstall(); } catch (Exception e) { Log.Write("uninstall hooks: " + e.Message); }
        try { if (CodexHooks.IsInstalled) CodexHooks.Uninstall(); } catch (Exception e) { Log.Write("uninstall codex hooks: " + e.Message); }
        try { if (AntigravityHooks.IsInstalled) AntigravityHooks.Uninstall(); } catch (Exception e) { Log.Write("uninstall antigravity hooks: " + e.Message); }
        // only our own autostart entry: another copy of the island may own it
        try { if (Autostart.IsEnabled) Autostart.Set(false); } catch (Exception e) { Log.Write("uninstall autostart: " + e.Message); }
    }

    /// <summary>
    /// After this process exits, delete only the app-owned user data folders if requested.
    /// Done by a tiny hidden cmd that waits for files to be released.
    /// </summary>
    public static void ScheduleDeleteUserData(bool data)
    {
        if (!data) return;
        var targets = OneProfile.IsPreview ? new[] { AppDataFolder, LocalDataFolder }
            : new[] { AppDataFolder, LocalDataFolder, Path.GetDirectoryName(ClaudeBridge.TokenPath)! };
        // the paths go into a cmd line: one with % (expanded by cmd) or a quote could point rmdir somewhere else
        if (targets.Any(t => t.Contains('%') || t.Contains('"') || t.Contains('^') || t.Trim().Length < 4)) { Log.Write("uninstall: unusual path, folders left in place"); return; }
        var script = "timeout /t 3 /nobreak >nul & " + string.Join(" & ", targets.Select(t => $"rmdir /s /q \"{t}\""));
        Process.Start(new ProcessStartInfo("cmd.exe", "/c " + script)
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
        });
    }
}
