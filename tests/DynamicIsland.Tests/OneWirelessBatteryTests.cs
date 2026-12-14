using System.Text;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class OneWirelessBatteryTests
{
    [Fact]
    public void ReadsOfficialJsonWithoutCollapsingDistinctDevices()
    {
        var records = OneWirelessBattery.Parse(Encoding.UTF8.GetBytes("""
            [{"key":"logitech:01","name":"Наушники PRO X","via":"HID++","percent":0,"connected":true,"charging":true,"asleep":false,"millivolts":3820},
             {"key":"logitech:02","name":"Наушники PRO X","via":"HID++","percent":100,"connected":true,"charging":false,"millivolts":0},
             {"key":"logitech:02","name":"Повтор","via":"HID++","percent":66,"connected":true}]
            """));
        Assert.Equal(2, records.Count);
        Assert.Equal("Наушники PRO X", records[0].Name);
        Assert.True(records[0].Charging);
        Assert.Equal(0, records[0].Percent);
        Assert.Equal(3820, records[0].Millivolts);
        Assert.Equal(100, records[1].Percent);
        Assert.False(records[1].Charging);
        Assert.Null(records[1].Millivolts);
    }

    [Fact]
    public void KeepsCoarseAndSleepingReadingsWithoutInventingPercentages()
    {
        var records = OneWirelessBattery.Parse("""
            [{"key":"xbox:0","name":"Xbox","via":"XInput","percent":-1,"level":"Medium","connected":true},
             {"key":"mouse:1","name":"Mouse","percent":61,"connected":true,"asleep":true},
             {"key":"mouse:2","name":"Offline","percent":25,"connected":false},
             {"key":"mouse:3","name":"Unknown","percent":-1,"level":"unknown","connected":true},
             {"key":"mouse:4","name":"Out of range","percent":101,"connected":true},
             {"key":"mouse:5","name":"Missing connection","percent":10}]
            """u8);
        Assert.Equal(2, records.Count);
        Assert.Null(records[0].Percent);
        Assert.Equal("medium", records[0].Level);
        Assert.Equal(61, records[1].Percent);
        Assert.True(records[1].Asleep);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"devices\":[]}")]
    [InlineData("[{\"connected\":true")]
    [InlineData("[{\"name\":9,\"key\":\"x\",\"percent\":10,\"connected\":true}]")]
    public void RejectsNonDeviceOrMalformedJson(string json) =>
        Assert.Empty(OneWirelessBattery.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void RejectsOversizedAndInvalidUtf8()
    {
        Assert.Empty(OneWirelessBattery.Parse(new byte[OneWirelessBattery.MaxOutputBytes + 1]));
        Assert.Empty(OneWirelessBattery.Parse(new byte[] { 0xFF }));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public async Task CompXReadsStatusBeforeBatteryAndHonorsOffline(bool? online, bool expectBattery)
    {
        var calls = new List<byte>();
        var expected = new PeripheralBattery.Reading(PeripheralBattery.DeviceKind.Mouse, "VGN", 90, false, "CompX HID");
        var result = await PeripheralBattery.RunCompXBatteryQueryAsync((command, wait, _) =>
        {
            calls.Add(command);
            Assert.InRange(wait.TotalMilliseconds, 1, 1000);
            return Task.FromResult(command == 3
                ? new PeripheralBattery.CompXResponse(Online: online)
                : new PeripheralBattery.CompXResponse(Battery: expected));
        }, CancellationToken.None);
        Assert.Equal(expectBattery ? new byte[] {3, 4} : new byte[] {3}, calls);
        Assert.Equal(expectBattery ? expected : null, result);
    }

    [Fact]
    public async Task CancellingBetweenReadsDoesNotQueueMoreReports()
    {
        using var stop = new CancellationTokenSource();
        var calls = new List<byte>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PeripheralBattery.RunCompXBatteryQueryAsync(
            (command, _, _) =>
            {
                calls.Add(command);
                stop.Cancel();
                return Task.FromResult(new PeripheralBattery.CompXResponse(Online: true));
            }, stop.Token));
        Assert.Equal(new byte[] {3}, calls);
    }

    [Fact]
    public void SleepingMouseUsesOnlyARecentMeasurementFromAnAttachedReceiver()
    {
        var reading = new PeripheralBattery.Reading(PeripheralBattery.DeviceKind.Mouse, "VGN", 42, true, "CompX HID");
        var previous = new PeripheralBattery.MouseSample("receiver", reading, 1000);
        var attached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RECEIVER" };
        Assert.Null(PeripheralBattery.RetainMouseReading(null, attached, 5000));
        Assert.Null(PeripheralBattery.RetainMouseReading(previous, new HashSet<string>(), 5000));
        Assert.Null(PeripheralBattery.RetainMouseReading(previous, attached, 121001));
        var retained = PeripheralBattery.RetainMouseReading(previous, attached, 120999);
        Assert.NotNull(retained);
        Assert.Equal(42, retained.Percent);
        Assert.True(retained.IsStale);
        Assert.Null(retained.Charging);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(255, null)]
    public void StatusDistinguishesOnlineOfflineAndUnknown(byte state, bool? expected)
    {
        byte[] frame = [8, 3, 0, 0, 0, 1, state, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        frame[16] = unchecked((byte)(0x55 - frame.Take(16).Sum(i => i)));
        Assert.Equal(expected, PeripheralBattery.ParseCompXOnlineReply(frame));
        frame[16] ^= 0x10;
        Assert.Null(PeripheralBattery.ParseCompXOnlineReply(frame));
        Assert.Null(PeripheralBattery.ParseCompXOnlineReply(PeripheralBattery.BuildCompXGet(3)));
    }

    [Theory]
    [InlineData(@"\\?\HID#VID_3554&PID_F503&MI_01&COL05#fixture", 0xF503, true)]
    [InlineData(@"\\?\HID#VID_3554&PID_F505&MI_01#fixture", 0xF505, true)]
    [InlineData(@"\\?\HID#VID_3554&PID_F503&MI_010&COL05#fixture", 0xF503, false)]
    [InlineData(@"\\?\HID#VID_3554&PID_F503&MI_00&COL05#fixture", 0xF503, false)]
    [InlineData(@"\\?\HID#VID_FFFF&PID_F503&MI_01&COL05#fixture", 0xF503, false)]
    [InlineData(@"\\?\HID#VID_3554&PID_F5D5&MI_01&COL05#fixture", 0xF5D5, false)]
    public void CompXOnlyOpensAnAllowlistedVendorInterface(string path, ushort product, bool expected) =>
        Assert.Equal(expected, PeripheralBattery.IsCompXInterfacePath(path, product));

    [Fact]
    public void CompXCanOnlyBuildDocumentedGetPackets()
    {
        Assert.Equal(Convert.FromHexString("0804000000000000000000000000000049"), PeripheralBattery.BuildCompXGet(4));
        Assert.Equal(Convert.FromHexString("080300000000000000000000000000004A"), PeripheralBattery.BuildCompXGet(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => PeripheralBattery.BuildCompXGet(0x42));
    }
}
