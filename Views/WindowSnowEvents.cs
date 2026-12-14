using System.Runtime.InteropServices;
using System.Threading;

namespace DynamicIsland.Views;

/// <summary>Out-of-process window geometry notifications only; never hooks keyboard or mouse input.</summary>
internal sealed class WindowSnowEvents : IDisposable
{
    private delegate void Callback(nint hook, uint type, nint hwnd, int obj, int child, uint thread, uint ms);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint mod, Callback cb, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    private readonly Callback _onEvent;
    private nint _objects, _system;
    private int _dirty = 1;

    internal WindowSnowEvents()
    {
        _onEvent = OnEvent;
        const uint OutOfContextSkipOwnProcess = 2;
        _objects = SetWinEventHook(0x8000, 0x800B, 0, _onEvent, 0, 0, OutOfContextSkipOwnProcess);
        _system = SetWinEventHook(3, 0x17, 0, _onEvent, 0, 0, OutOfContextSkipOwnProcess);
    }

    private void OnEvent(nint hook, uint type, nint hwnd, int obj, int child, uint thread, uint ms)
    {
        if (hwnd == 0 || obj != 0 || child != 0) return;
        if (type is 0x8000 or 0x8001 or 0x8002 or 0x8003 or 0x8004 or 0x800B or 3 or 0x0A or 0x0B or 0x16 or 0x17)
            Interlocked.Exchange(ref _dirty, 1);
    }

    internal bool ReadChange() => Interlocked.Exchange(ref _dirty, 0) != 0;

    public void Dispose()
    {
        if (_objects != 0) UnhookWinEvent(_objects);
        if (_system != 0) UnhookWinEvent(_system);
        _objects = _system = 0;
        GC.KeepAlive(_onEvent);
    }
}
