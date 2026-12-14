using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private bool _peripheralReadBusy;
    private long _nextPeripheralRead;
    private PeripheralBattery.Reading[] _shownBluetoothDevices = [];
    private readonly HashSet<string> _peripheralWarnings = new(StringComparer.OrdinalIgnoreCase);

    internal static bool ShouldWarnPeripheral(int percent, bool? charging) =>
        percent is >= 0 and <= 15 && charging != true;

    private void InitPeripheralBatteryCard()
    {
        PeripheralWarnSwitch.IsChecked = _settings.WarnPeripheralBattery;
        InitExtendedBatteryCheck();
    }

    private void PeripheralDeviceCards_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || sender is not UniformGrid { Children.Count: 2 } cards) return;
        int columns = e.NewSize.Width >= 460 ? 2 : 1;
        if (cards.Columns == columns) return;
        cards.Columns = columns;
        cards.Children[0].SetValue(FrameworkElement.MarginProperty,
            columns == 2 ? new Thickness(0, 0, 5, 0) : new Thickness(0, 0, 0, 4));
        cards.Children[1].SetValue(FrameworkElement.MarginProperty,
            columns == 2 ? new Thickness(5, 0, 0, 0) : new Thickness(0, 4, 0, 0));
    }

    private void PeripheralWarn_Click(object sender, RoutedEventArgs e)
    {
        if (Settings.ReadOnly) return;
        _settings.WarnPeripheralBattery = PeripheralWarnSwitch.IsChecked == true;
        _peripheralWarnings.Clear();
        _settings.SaveSoon();
        _nextPeripheralRead = 0;
        _ = RefreshPeripheralBatteryAsync();
    }

    private async Task RefreshPeripheralBatteryAsync()
    {
        if (Settings.ReadOnly || _demoMedia != null || _peripheralReadBusy ||
            !SystemOverview.IsVisible && !_settings.WarnPeripheralBattery ||
            Environment.TickCount64 < _nextPeripheralRead)
            return;
        _peripheralReadBusy = true;
        _nextPeripheralRead = Environment.TickCount64 + 45000;
        try
        {
            var readings = await PeripheralBattery.ReadAsync();
            Draw(PeripheralHeadsetStatus, PeripheralHeadsetPercent,
                readings.FirstOrDefault(x => x.Kind == PeripheralBattery.DeviceKind.Headset));
            Draw(PeripheralMouseStatus, PeripheralMousePercent,
                readings.FirstOrDefault(x => x.Kind == PeripheralBattery.DeviceKind.Mouse));
            DrawPeripheralBluetooth(readings.Where(x => x.Kind == PeripheralBattery.DeviceKind.Bluetooth).ToArray());
            if (_settings.WarnPeripheralBattery)
            {
                foreach (var item in readings)
                {
                    if (item.IsStale || item.Percent is < 0 or > 100) continue;
                    var key = item.Identity ?? $"{item.Kind}:{item.Device}";
                    if (item.Charging == true || item.Percent > 20) _peripheralWarnings.Remove(key);
                    if (_mode == Mode.Compact && ShouldWarnPeripheral(item.Percent, item.Charging) && _peripheralWarnings.Add(key))
                        ShowToastIfCompact("\uE859", D($"{item.Device}: осталось {item.Percent}%",
                            $"{item.Device}: {item.Percent}% remaining"));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("peripheral battery: " + ex.GetType().Name);
            Draw(PeripheralHeadsetStatus, PeripheralHeadsetPercent, null);
            Draw(PeripheralMouseStatus, PeripheralMousePercent, null);
            DrawPeripheralBluetooth([]);
        }
        finally { _peripheralReadBusy = false; }

        void Draw(TextBlock status, TextBlock percent, PeripheralBattery.Reading? item)
        {
            if (item is null || item.Percent is < 0 or > 100)
            {
                status.Text = D("Нет данных", "No reading");
                status.ToolTip = null;
                percent.Text = "—";
                return;
            }
            if (item.IsStale)
            {
                status.Text = $"{item.Device} · {D("последний замер", "last reading")}";
                status.ToolTip = D("Устройство пока не отвечает. Показан последний полученный заряд.",
                    "The device has not replied yet. Showing the last received level.");
                percent.Text = $"{item.Percent}%";
                return;
            }
            status.Text = item.Charging == true
                ? $"{item.Device} · {D("заряжается", "charging")}"
                : item.Device;
            bool estimated = item.Method.EndsWith(" mV", StringComparison.OrdinalIgnoreCase);
            status.ToolTip = estimated ? D("Приблизительный заряд по напряжению", "Approximate charge based on voltage") : status.Text;
            percent.Text = estimated ? $"≈{item.Percent}%" : $"{item.Percent}%";
        }
    }

    private void InitExtendedBatteryCheck()
    {
        if (App.TestRun || Settings.ReadOnly || !OneWirelessBattery.Available) return;
        PeripheralExtendedControls.Visibility = Visibility.Visible;
        PeripheralExtendedOpen.Content = D("Найти больше устройств…","Find more devices…");
        PeripheralExtendedDescription.Text = D("BatteryHub уже входит в One. Проверка один раз опросит подключённые мыши, наушники, клавиатуры и геймпады. Некоторые устройства могут ненадолго прервать работу. В фоне проверка не запускается.",
            "BatteryHub is included with One. This checks connected mice, headsets, keyboards and controllers once. Some devices may respond with a brief interruption. It does not run in the background.");
        PeripheralExtendedRun.Content = D("Проверить один раз", "Check once");
        PeripheralExtendedCancel.Content = D("Отмена", "Cancel");
        PeripheralExtendedOpen.Click += (_, _) => { PeripheralExtendedConsent.Visibility = Visibility.Visible; Remeasure(); };
        PeripheralExtendedCancel.Click += (_, _) => { PeripheralExtendedConsent.Visibility = Visibility.Collapsed; Remeasure(); };
        PeripheralExtendedRun.Click += async (_, _) =>
        {
            PeripheralExtendedConsent.Visibility = Visibility.Collapsed;
            PeripheralExtendedOpen.IsEnabled = false;
            PeripheralExtendedReadings.Children.Clear();
            PeripheralExtendedReadings.Children.Add(BatteryExtraText(D("Опрос устройств…","Checking devices…")));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            try
            {
                var readings = await Task.Run(() => OneWirelessBattery.ReadAsync(timeout.Token));
                PeripheralExtendedReadings.Children.Clear();
                PeripheralExtendedReadings.Children.Add(BatteryExtraText(D("Заряд по дополнительной проверке","Additional battery readings")));
                if (readings.Count == 0) PeripheralExtendedReadings.Children.Add(BatteryExtraText(D("Устройства не ответили.","No devices replied.")));
                foreach (var item in readings)
                {
                    string level = item.Percent is { } percent
                        ? (item.Millivolts.HasValue ? "≈" : "") + percent + "%"
                        : item.Level switch
                        {
                            "critical" => D("критический", "critical"),
                            "low" => D("низкий", "low"),
                            "medium" => D("средний", "medium"),
                            "high" => D("высокий", "high"),
                            "full" => D("полный", "full"),
                            _ => "—"
                        };
                    if (item.Asleep) level += D(" · спит", " · asleep");
                    else if (item.Charging) level += D(" · заряжается", " · charging");
                    PeripheralExtendedReadings.Children.Add(BatteryExtraText($"{item.Name} · {level}"));
                }
            }
            catch (OperationCanceledException)
            {
                PeripheralExtendedReadings.Children.Clear();
                PeripheralExtendedReadings.Children.Add(BatteryExtraText(D("Проверка заняла слишком много времени.","The check took too long.")));
            }
            finally { PeripheralExtendedOpen.IsEnabled = true; if (SystemOverview.IsVisible) Remeasure(); }
        };
    }

    private static TextBlock BatteryExtraText(string value)
    {
        var label = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0,3,0,1) };
        label.SetResourceReference(TextBlock.ForegroundProperty,"Fg2");
        return label;
    }

    private void DrawPeripheralBluetooth(PeripheralBattery.Reading[] readings)
    {
        if (_shownBluetoothDevices.SequenceEqual(readings)) return;
        _shownBluetoothDevices = readings;
        PeripheralBluetoothDevices.Children.Clear();
        PeripheralBluetoothDevices.Visibility = readings.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var item in readings)
        {
            var row = new DockPanel { LastChildFill = true };
            var percent = new TextBlock { Text = $"{item.Percent}%", FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
            percent.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            DockPanel.SetDock(percent, Dock.Right);
            row.Children.Add(percent);
            var icon = new TextBlock { Text = "\uE702", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16, Width = 24, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var label = new TextBlock { Text = item.Device, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            row.Children.Add(label);
            var card = new Border { Child = row, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1),
                Margin = new Thickness(0,0,0,5), Padding = new Thickness(11,8,11,8),
                ToolTip = D("Последний заряд, полученный Windows по Bluetooth", "Latest battery level Windows received over Bluetooth") };
            card.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            card.SetResourceReference(Border.BorderBrushProperty, "TileStroke");
            PeripheralBluetoothDevices.Children.Add(card);
        }
        if (SystemOverview.IsVisible) Remeasure();
    }
}
