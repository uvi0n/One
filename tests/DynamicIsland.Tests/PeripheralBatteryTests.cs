using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class PeripheralBatteryTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(53, 0, false)]
    [InlineData(100, 1, true)]
    [InlineData(92, 0xFF, null)]
    public void CompXReportsRealLevelAndCharging(byte level, byte flag, bool? charging)
    {
        var result = PeripheralBattery.ParseCompXReply(Reply(level, flag));
        Assert.NotNull(result);
        Assert.Equal(PeripheralBattery.DeviceKind.Mouse, result.Kind);
        Assert.Equal((int)level, result.Percent);
        Assert.Equal(charging, result.Charging);
    }

    [Fact]
    public void CompXRejectsWrongStatusAndDamagedOrUnrelatedReports()
    {
        var valid = Reply(53, 0);
        Assert.Null(PeripheralBattery.ParseCompXReply(valid.AsSpan(0, 16)));
        valid[16] ^= 0x80;
        Assert.Null(PeripheralBattery.ParseCompXReply(valid));
        Assert.Null(PeripheralBattery.ParseCompXReply(Reply(101, 0)));
        Assert.Null(PeripheralBattery.ParseCompXReply(Reply(53, 0, status: 1)));
        Assert.Null(PeripheralBattery.ParseCompXReply(Reply(53, 0, command: 3)));
    }

    [Fact]
    public void ConnectedF503CaptureDecodes90Percent()
    {
        var report = Convert.FromHexString("0804000000025A000FE3000000000000FB");
        Assert.Equal(90, PeripheralBattery.ParseCompXReply(report)?.Percent);
    }

    [Theory]
    [InlineData(0x00, null)]
    [InlineData(0x01, false)]
    [InlineData(0x03, true)]
    [InlineData(0x07, false)]
    [InlineData(0x0F, null)]
    public void LogitechAdcDistinguishesRunningOnBatteryFromCharging(byte flags, bool? charging) =>
        Assert.Equal(charging, HeadsetBattery.ParseAdcCharging(flags));


    [Fact]
    public void BluetoothUsesPairedDeviceNameAndFoldsItsProfiles()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        var rows = PeripheralBluetoothBattery.Collapse(
        [
            new(first, @"BTHENUM\DEV_fixture1\pnp", "Headset", null),
            new(first, @"BTHENUM\{service}\pnp1", "Hands-free profile", 64),
            new(first, @"BTHENUM\{other}\pnp2", "Duplicate profile", 64),
            new(second, @"BTHLE\DEV_fixture2\pnp", "Headset", 23),
            new(Guid.NewGuid(), @"BTHENUM\{unpaired}\test", "Unpaired profile", 95),
            new(Guid.NewGuid(), @"USB\VID_NONE", "Not Bluetooth", 80),
            new(Guid.NewGuid(), @"BTHLE\DEV_fixture3\pnp", "Unknown charge", null),
            new(Guid.NewGuid(), @"BTHLE\DEV_fixture4\pnp", "Invalid charge", 255)
        ]);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, x => Assert.Equal("Headset", x.Device));
        Assert.Equal(new[]{23,64},rows.Select(x => x.Percent).Order().ToArray());
        Assert.NotEqual(rows[0].Identity, rows[1].Identity);
        Assert.All(rows, x => Assert.Null(x.Charging));
    }

    [Fact]
    public async Task OptionalNativeReadOnTimWorkstationDoesNotNeedTrayCache()
    {
        if(Environment.GetEnvironmentVariable("ONE_QA_BATTERY_NATIVE")!="1") return;
        var rows = await PeripheralBattery.ReadAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains(rows, item => item.Kind == PeripheralBattery.DeviceKind.Headset && item.Method.StartsWith("HID++"));
        if(!rows.Any(item => item.Kind == PeripheralBattery.DeviceKind.Mouse && item.Method == "CompX HID"))
        {
            var caps = HeadsetBattery.HidPaths(0x3554).Where(path => path.Contains("&mi_01",StringComparison.OrdinalIgnoreCase)).Select(path =>
            {
                using var handle=HeadsetBattery.Open(path, out var item);
                return $"Opened={handle!=null}, MI01={path.Contains("&mi_01",StringComparison.OrdinalIgnoreCase)}, usage={item.UsagePage:X4}:{item.Usage:X4}, input={item.InputReportByteLength}, output={item.OutputReportByteLength}";
            }).ToArray();
            Assert.Fail("No native mouse report. "+string.Join("; ",caps));
        }
        Assert.All(rows, x => Assert.InRange(x.Percent,0,100));
    }
    private static byte[] Reply(byte level, byte flag, byte status = 0, byte command = 4)
    {
        byte[] report = [8, command, status, 0, 0, 2, level, flag, 0x10, 0x22, 0, 0, 0, 0, 0, 0, 0];
        report[16] = unchecked((byte)(0x55 - report.Take(16).Sum(x => x)));
        return report;
    }
}
