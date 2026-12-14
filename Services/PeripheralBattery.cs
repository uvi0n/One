using System.IO;

namespace DynamicIsland.Services;

// Native read-only battery queries. No tray application, file cache or vendor daemon is required.
internal static class PeripheralBattery
{
    internal enum DeviceKind { Headset, Mouse, Bluetooth }
    internal sealed record Reading(DeviceKind Kind, string Device, int Percent, bool? Charging, string Method, string? Identity = null, bool IsStale = false);

    private static readonly object Gate = new();
    private static Task<IReadOnlyList<Reading>>? _inFlight;
    private static MouseSample? _lastMouse; // accessed only by the single in-flight read
    internal sealed record MouseSample(string HidPath, Reading Reading, long Timestamp);
    private const long MouseGraceMilliseconds = 120000;

    internal static Task<IReadOnlyList<Reading>> ReadAsync()
    {
        lock (Gate)
        {
            if (_inFlight is { IsCompleted: false }) return _inFlight;
            return _inFlight = ReadCoreAsync();
        }
    }

    private static async Task<IReadOnlyList<Reading>> ReadCoreAsync()
    {
        var headset = Task.Run(() =>
        {
            try
            {
                return HeadsetBattery.Read("Logitech PRO X Wireless", 0x0ABA) is { } r
                    ? new Reading(DeviceKind.Headset, r.Device, r.Percent, r.Charging, r.Method)
                    : null;
            }
            catch { return null; }
        });
        var mouse = Task.Run(ReadCompXMouseAsync);
        var bluetooth = Task.Run(() =>
        {
            try { return PeripheralBluetoothBattery.Read(); }
            catch { return Array.Empty<Reading>(); }
        });
        var wiredReceivers = (await Task.WhenAll(headset, mouse).ConfigureAwait(false)).OfType<Reading>().ToArray();
        return wiredReceivers.Concat(await bluetooth.ConfigureAwait(false)).ToArray();
    }

    private static async Task<Reading?> ReadCompXMouseAsync()
    {
        // Independently implemented from the documented CompX read protocol:
        // https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/src/drivers/kysona.cpp
        // https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/docs/vgn.md
        // F503 receiver capture: https://github.com/wushuai0802/myfinder-device-battery/issues/592
        // No expansion to other VID/PIDs or collections; no configuration command.
        try
        {
            var paths = HeadsetBattery.HidPaths(0x3554).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (_lastMouse != null && !paths.Contains(_lastMouse.HidPath)) _lastMouse = null;
            using var total = new CancellationTokenSource(TimeSpan.FromMilliseconds(2600));
            foreach (ushort pid in new ushort[] { 0xF506, 0xF505, 0xF503 })
            {
                foreach (var path in paths.Where(p => IsCompXInterfacePath(p, pid)).Take(16))
                {
                    if (total.IsCancellationRequested) return RetainMouseReading(_lastMouse, paths, Environment.TickCount64);
                    try
                    {
                        using var handle = HeadsetBattery.Open(path, out var caps);
                        if (handle == null || caps.UsagePage != 0xFF02 || caps.Usage != 0x0002 ||
                            caps.InputReportByteLength != 17 || caps.OutputReportByteLength != 17)
                            continue;
                        // Do not call FlushFileBuffers on a HID handle.
                        using var stream = new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true);
                        var battery = await RunCompXBatteryQueryAsync(
                            (command, wait, token) => ExchangeCompXAsync(stream, command, wait, token),
                            total.Token).ConfigureAwait(false);
                        if (battery != null)
                        {
                            _lastMouse = new MouseSample(path, battery, Environment.TickCount64);
                            return battery;
                        }
                    }
                    catch (IOException) { /* Busy or disconnected. */ }
                    catch (UnauthorizedAccessException) { }
                    catch (OperationCanceledException) { /* Mouse may be asleep. */ }
                }
            }
            return RetainMouseReading(_lastMouse, paths, Environment.TickCount64);
        }
        catch { /* Device enumeration may be unavailable. */ }
        return null;
    }

    internal static bool IsCompXInterfacePath(string path, ushort product)
    {
        if (product is not (0xF503 or 0xF505 or 0xF506)) return false;
        string expected = $@"\\?\hid#vid_3554&pid_{product:x4}&mi_01";
        return path.StartsWith(expected, StringComparison.OrdinalIgnoreCase) &&
            path.Length > expected.Length && path[expected.Length] is '&' or '#';
    }

    // Match the exact previously answering HID collection (not just a model name).
    // Sleeping keeps an explicitly stale read for a short window; unplugging clears it.
    internal static Reading? RetainMouseReading(MouseSample? last, IReadOnlySet<string> present, long now) =>
        last != null && present.Contains(last.HidPath) && now >= last.Timestamp &&
        now - last.Timestamp <= MouseGraceMilliseconds
            ? last.Reading with { IsStale = true, Charging = null }
            : null;

    private const byte BatteryLevel = 0x04;
    private const byte OnlineStatus = 0x03;
    internal readonly record struct CompXResponse(bool? Online = null, Reading? Battery = null);

    // Poll in the order documented by the upstream Kysona driver. Some receivers
    // omit the status response; in that case one battery request is still worthwhile.
    // A definite offline reply does not invite further traffic.
    internal static async Task<Reading?> RunCompXBatteryQueryAsync(
        Func<byte, TimeSpan, CancellationToken, Task<CompXResponse>> exchange, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var status = await exchange(OnlineStatus, TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (status.Online == false) return null;
        return (await exchange(BatteryLevel, TimeSpan.FromMilliseconds(900), token).ConfigureAwait(false)).Battery;
    }

    internal static byte[] BuildCompXGet(byte command)
    {
        if (command is not (BatteryLevel or OnlineStatus)) throw new ArgumentOutOfRangeException(nameof(command));
        byte[] report = new byte[17];
        report[0] = 0x08;
        report[1] = command;
        report[16] = Checksum(report);
        return report;
    }

    private static async Task<CompXResponse> ExchangeCompXAsync(FileStream stream, byte command,
        TimeSpan wait, CancellationToken total)
    {
        byte[] reply = new byte[17];
        // Consume queued input on this handle only. Unlike a device flush, this
        // does not change the receiver or touch another program's stream.
        using (var drain = CancellationTokenSource.CreateLinkedTokenSource(total))
        {
            drain.CancelAfter(20);
            try
            {
                for (int i = 0; i < 4; i++)
                    if (await stream.ReadAsync(reply, drain.Token).ConfigureAwait(false) == 0) break;
            }
            catch (OperationCanceledException) when (!total.IsCancellationRequested) { }
        }
        using var step = CancellationTokenSource.CreateLinkedTokenSource(total);
        step.CancelAfter(wait);
        try
        {
            await stream.WriteAsync(BuildCompXGet(command), step.Token).ConfigureAwait(false);
            while (!step.IsCancellationRequested)
            {
                int count = await stream.ReadAsync(reply, step.Token).ConfigureAwait(false);
                if (count == 0) break;
                if (command == OnlineStatus && ParseCompXOnlineReply(reply.AsSpan(0, count)) is bool online)
                    return new CompXResponse(Online: online);
                if (command == BatteryLevel && ParseCompXReply(reply.AsSpan(0, count)) is { } battery)
                    return new CompXResponse(Battery: battery);
            }
        }
        catch (OperationCanceledException) when (!total.IsCancellationRequested) { }
        return default;
    }

    internal static bool? ParseCompXOnlineReply(ReadOnlySpan<byte> report) =>
        report.Length == 17 && report[0] == 0x08 && report[1] == OnlineStatus &&
        report[2] == 0 && report[5] is > 0 and <= 10 && report[16] == Checksum(report)
            ? report[6] switch { 0 => false, 1 => true, _ => null }
            : null;

    internal static Reading? ParseCompXReply(ReadOnlySpan<byte> report)
    {
        if (report.Length != 17 || report[0] != 0x08 || report[1] != BatteryLevel ||
            report[2] != 0 || report[5] is < 2 or > 10 || report[6] > 100 || report[16] != Checksum(report))
            return null;
        bool? charging = report[7] switch { 0 => false, 1 => true, _ => null };
        return new Reading(DeviceKind.Mouse, "VGN Dragonfly", report[6], charging, "CompX HID");
    }

    private static byte Checksum(ReadOnlySpan<byte> packet)
    {
        int checksum = 0x55;
        for (int i = 0; i < 16; i++) checksum -= packet[i];
        return unchecked((byte)checksum);
    }
}
