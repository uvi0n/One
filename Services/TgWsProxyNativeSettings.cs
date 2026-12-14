using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace DynamicIsland.Services;

internal static partial class TgWsProxyIntegration
{
    internal static bool IsSettingsLabel(string? caption)
    {
        if (caption == null) return false;
        string label = caption.Split('\t', 2)[0].Replace("&", "").Trim().TrimEnd('.', '…').Trim();
        return label.Equals("Настройки", StringComparison.OrdinalIgnoreCase) ||
               label.Equals("Settings", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Invoke the Settings item in the real tray popup. Never click by position,
    /// guess a menu index or send global key presses.</summary>
    internal static async Task<bool> OpenNativeSettingsAsync(TgWsProxyInstallation installation, CancellationToken token)
    {
        return await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var owned = FindProcesses(installation).Owned;
            if (owned.Length == 0) return false;
            if (FocusExistingSettings(owned)) return true;
            if (!ShowMenu(installation)) return false;
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 1800)
            {
                token.ThrowIfCancellationRequested();
                foreach (var window in MenuWindows(owned))
                {
                    if (!TryInvokeSettings(window, owned)) continue;
                    var opening = Stopwatch.StartNew();
                    while (opening.ElapsedMilliseconds < 3000)
                    {
                        token.ThrowIfCancellationRequested();
                        if (FindSettingsWindow(owned) is var settings && settings != 0)
                        {
                            SetForegroundWindow(settings);
                            return true;
                        }
                        if (token.WaitHandle.WaitOne(45)) token.ThrowIfCancellationRequested();
                    }
                    return false;
                }
                if (token.WaitHandle.WaitOne(45)) token.ThrowIfCancellationRequested();
            }
            return false; // leave native menu accessible for a manual choice if the app changed its UI
        }, token).ConfigureAwait(false);
    }

    private static bool FocusExistingSettings(int[] owned)
    {
        nint settings = FindSettingsWindow(owned);
        return settings != 0 && SetForegroundWindow(settings);
    }

    internal static bool NativeSettingsVisible(TgWsProxyInstallation installation) =>
        FindSettingsWindow(FindProcesses(installation).Owned) != 0;

    private static nint FindSettingsWindow(int[] owned)
    {
        nint settings = 0;
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || !BelongsTo(window, owned)) return true;
            var title = new StringBuilder(240);
            GetWindowText(window, title, title.Capacity);
            string label = title.ToString();
            if (!(label.Contains("TG WS Proxy", StringComparison.OrdinalIgnoreCase) ||
                  label.Contains("TgWsProxy", StringComparison.OrdinalIgnoreCase)) ||
                !(label.Contains("Settings", StringComparison.OrdinalIgnoreCase) ||
                  label.Contains("Настройки", StringComparison.OrdinalIgnoreCase))) return true;
            settings = window;
            return false;
        }, 0);
        return settings;
    }

    private static bool BelongsTo(nint window, int[] owned)
    {
        GetWindowThreadProcessId(window, out uint pid);
        return owned.Contains((int)pid);
    }

    private static List<nint> MenuWindows(int[] owned)
    {
        var menus = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (!BelongsTo(window, owned) || !IsWindowVisible(window)) return true;
            var cls = new StringBuilder(32);
            if (GetClassName(window, cls, cls.Capacity) != 0 && cls.ToString() == "#32768") menus.Add(window);
            return true;
        }, 0);
        return menus;
    }

    private static bool TryInvokeSettings(nint menu, int[] owned)
    {
        try
        {
            var root = AutomationElement.FromHandle(menu);
            if (root == null || !owned.Contains(root.Current.ProcessId)) return TryLegacySettings(menu, owned);
            var items = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
            foreach (AutomationElement item in items)
            {
                var details = item.Current;
                if (!owned.Contains(details.ProcessId) || !details.IsEnabled || !IsSettingsLabel(details.Name)) continue;
                if (item.TryGetCurrentPattern(InvokePattern.Pattern, out var invoker))
                {
                    ((InvokePattern)invoker).Invoke();
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException or COMException) { }
        return TryLegacySettings(menu, owned);
    }

    private static bool TryLegacySettings(nint menu, int[] owned)
    {
        if (!BelongsTo(menu, owned)) return false;
        Guid iid = new("618736E0-3C3D-11CF-810C-00AA00389B71"); // IAccessible
        foreach (uint objId in new[] { 0xFFFFFFFDu, 0xFFFFFFFCu, 0u }) // MENU, CLIENT, WINDOW
        {
            if (AccessibleObjectFromWindow(menu, objId, ref iid, out var obj) != 0 || obj is not Accessibility.IAccessible accessible)
                continue;
            try
            {
                int count = Math.Min(64, accessible.accChildCount);
                for (int i = 1; i <= count; i++)
                {
                    if (!IsSettingsLabel(accessible.get_accName(i))) continue;
                    if (accessible.get_accRole(i) is not int role || role != 12) continue; // menu item
                    if (accessible.get_accState(i) is int state && (state & 1) != 0) continue; // unavailable
                    accessible.accDoDefaultAction(i);
                    return true;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { }
            finally
            {
                if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
            }
        }
        return false;
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int limit);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(nint window, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out object? result);
}
