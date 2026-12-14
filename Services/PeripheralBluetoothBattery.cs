using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Services;

// The same read-only PnP snapshot Windows exposes to Settings. Never pair, open GATT,
// start a service, scan advertisements or send requests to arbitrary vendor HID endpoints.
internal static class PeripheralBluetoothBattery
{
    internal sealed record Snapshot(Guid Container, string Instance, string? Name, byte? Battery);
    private static PropertyKey Battery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static PropertyKey Container = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private static PropertyKey Name = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    internal static IReadOnlyList<PeripheralBattery.Reading> Read()
    {
        var nodes = new List<Snapshot>();
        foreach (var bus in new[] { "BTHLE", "BTHENUM" })
        {
            nint set = SetupDiGetClassDevs(0, bus, 0, 0x02 | 0x04); // DIGCF_PRESENT | DIGCF_ALLCLASSES
            if (set == -1) continue;
            try
            {
                var id = new StringBuilder(512);
                var value = new byte[512];
                for (uint index = 0; index < 256; index++)
                {
                    var node = new Device { Size = Marshal.SizeOf<Device>() };
                    if (!SetupDiEnumDeviceInfo(set, index, ref node)) break;
                    if (!SetupDiGetDeviceInstanceId(set, ref node, id, id.Capacity, out _)) continue;
                    string instance = id.ToString();
                    if (!DeviceNode(instance) && !instance.StartsWith(@"BTHENUM\{", StringComparison.OrdinalIgnoreCase)) continue;
                    Guid container = Guid.Empty;
                    if (SetupDiGetDeviceProperty(set, ref node, ref Container, out uint kind, value, value.Length, out int size) &&
                        kind == 13 && size == 16)
                        container = new Guid(value.AsSpan(0, 16));
                    byte? battery = null;
                    if (SetupDiGetDeviceProperty(set, ref node, ref Battery, out kind, value, value.Length, out size) &&
                        kind == 3 && size == 1 && value[0] <= 100)
                        battery = value[0];
                    string? name = null;
                    if (SetupDiGetDeviceProperty(set, ref node, ref Name, out kind, value, value.Length, out size) &&
                        kind == 18 && size is >= 2 and <= 512 && size % 2 == 0)
                        name = Encoding.Unicode.GetString(value, 0, size).TrimEnd('\0');
                    nodes.Add(new(container, instance, name, battery));
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
        return Collapse(nodes);
    }

    private static bool DeviceNode(string id) =>
        id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase) ||
        id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<PeripheralBattery.Reading> Collapse(IEnumerable<Snapshot> nodes)
    {
        return nodes.Where(x => DeviceNode(x.Instance) || (x.Container != Guid.Empty &&
                         x.Instance.StartsWith(@"BTHENUM\{", StringComparison.OrdinalIgnoreCase)))
            .GroupBy(x => x.Container != Guid.Empty ? "bt:" + x.Container.ToString("N") : x.Instance, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var physical = g.FirstOrDefault(x => DeviceNode(x.Instance) && ValidName(x.Name));
                if (physical == null) return null; // unrelated profile or missing paired device
                var reading = g.OrderByDescending(x => DeviceNode(x.Instance)).FirstOrDefault(x => x.Battery is <= 100);
                if (reading?.Battery is not byte percent) return null;
                // When Windows provides no separate container, use a local-only stable opaque key.
                string key = physical.Container != Guid.Empty ? g.Key :
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(g.Key.ToUpperInvariant())));
                return new PeripheralBattery.Reading(PeripheralBattery.DeviceKind.Bluetooth, physical.Name!.Trim(),
                    percent, null, "Windows Bluetooth", key);
            })
            .OfType<PeripheralBattery.Reading>().OrderBy(x => x.Device, StringComparer.CurrentCultureIgnoreCase).Take(20).ToArray();
    }

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 120 && !name.Any(char.IsControl);

    [StructLayout(LayoutKind.Sequential)] private struct Device
    {
        public int Size;
        public Guid Class;
        public uint Instance;
        public nint Reserved;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey(Guid format, uint property)
    {
        public Guid Format = format;
        public uint Property = property;
    }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    private static extern nint SetupDiGetClassDevs(nint cls, string enumerator, nint hwnd, uint flags);
    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref Device data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceId(nint set, ref Device data, StringBuilder id, int capacity, out int size);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceProperty(nint set, ref Device data, ref PropertyKey property, out uint type,
        [Out] byte[] value, int capacity, out int size, uint flags = 0);
    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);
}