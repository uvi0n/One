using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private Window? _fullscreenTaskbarWindow;
    private readonly FullscreenTaskbarState _fullscreenTaskbar = new();

    private bool WatchFullscreenTaskbar(IntPtr foreground)
    {
        bool own = foreground == _hwnd || foreground != IntPtr.Zero && OwnsWindow(foreground);
        bool shell = foreground == IntPtr.Zero || Native.ClassName(foreground) is "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow";
        bool wasParked = _fullscreenTaskbar.Parked;
        bool enabled = _settings.FullscreenTaskbar && !_shutDown;
        bool covering = enabled && !own && !shell &&
            (_fullscreenFront || Native.IsMaximizedOnSameMonitor(foreground, _hwnd));
        _fullscreenTaskbar.Update(enabled, covering, own, shell);
        if (_fullscreenTaskbar.HasButton)
        {
            ShowFullscreenTaskbar();
            // The shell can report StateChanged before assigning foreground. Retry after
            // the actual foreground changes rather than losing that deliberate click.
            if (_fullscreenTaskbarWindow is { WindowState: not WindowState.Minimized } button &&
                foreground == new WindowInteropHelper(button).Handle)
                OpenFromFullscreenTaskbar(button);
        }
        else CloseFullscreenTaskbar();

        if (wasParked && !_fullscreenTaskbar.Parked)
        {
            _pinnedOpen = false;
            SetPinned(false);
            if (_mode != Mode.Compact) SetMode(Mode.Compact);
        }
        return _fullscreenTaskbar.SuppressIsland;
    }

    private void ShowFullscreenTaskbar()
    {
        if (_fullscreenTaskbarWindow != null) return;
        // An unowned standard window supplies a real taskbar button. It is never shown
        // restored: the transparent island HWND keeps its positioning and styles.
        var button = CreateFullscreenTaskbarWindow();
        _fullscreenTaskbarWindow = button;
        button.Activated += (_, _) => OpenFromFullscreenTaskbar(button);
        button.StateChanged += (_, _) =>
        {
            if (button.WindowState != WindowState.Minimized)
                Dispatcher.BeginInvoke(() => OpenFromFullscreenTaskbar(button), DispatcherPriority.Input);
        };
        button.Closed += (_, _) =>
        {
            if (ReferenceEquals(button, _fullscreenTaskbarWindow)) _fullscreenTaskbarWindow = null;
        };
        button.Show();
    }

    internal static Window CreateFullscreenTaskbarWindow() => new()
        {
            Title = "One",
            Icon = LoadFullscreenTaskbarIcon(),
            ShowActivated = false,
            ShowInTaskbar = true,
            WindowState = WindowState.Minimized,
            Width = 1, Height = 1,
            Left = -32000, Top = -32000,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Opacity = 0
        };

    private static System.Windows.Media.ImageSource? LoadFullscreenTaskbarIcon()
    {
        try
        {
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/DynamicIsland;component/Assets/icon.ico"))?.Stream;
            if (stream == null) return null;
            using var icon = new System.Drawing.Icon(stream, 32, 32);
            return Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception ex) when (ex is System.IO.IOException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            Log.Write("One taskbar icon: " + ex.Message);
            return null;
        }
    }

    private void CloseFullscreenTaskbar()
    {
        var button = _fullscreenTaskbarWindow;
        _fullscreenTaskbarWindow = null;
        button?.Close();
    }

    private void OpenFromFullscreenTaskbar(Window button)
    {
        if (!ReferenceEquals(button, _fullscreenTaskbarWindow) || button.WindowState == WindowState.Minimized
            || !_fullscreenTaskbar.Parked || _shutDown) return;
        // Don't raise the island unless Windows has granted focus to the clicked
        // taskbar window. An exclusive game may refuse an overlay; we do not force it.
        if (Native.GetForegroundWindow() != new WindowInteropHelper(button).Handle) return;
        if (!Activate())
        {
            button.WindowState = WindowState.Minimized;
            return;
        }
        _fullscreenTaskbar.Open();
        CloseFullscreenTaskbar();
        if (_hidden) ShowIsland();   // the explicit click also works from an edge handle
        _pinnedOpen = true;
        GrowWindow();
        Expand();
        WatchFullscreen();
    }
}