using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    private sealed record MixerRow(string Name, Button Mute, JellySlider Pc, TextBlock PcValue, JellySlider Headphones, TextBlock HeadphonesValue);

    private readonly List<MixerRow> _mixerRows = [];
    private readonly HashSet<string> _mixAdjusting = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, MixHeadphoneClient.App> _mixApps =
        new Dictionary<string, MixHeadphoneClient.App>(StringComparer.OrdinalIgnoreCase);
    private readonly MixHeadphoneClient _mixHeadphones = new();
    private string _mixerKey = "";
    private bool _mixerLoading, _mixReading, _mixAvailable;
    private long _mixReadAt;
    private string? _mixError;
    private const string MixUnavailable = "Встроенный аудиомодуль One сейчас недоступен.";

    /// <summary>Once a second while the System tab is open.</summary>
    private void RefreshMixer()
    {
        if (_demoMedia == null && MixerCanPoll && !_mixReading && Environment.TickCount64 >= _mixReadAt)
            _ = RefreshMixHeadphonesAsync();

        List<AudioService.AppSound> apps = _demoMedia != null
            ? [new("Spotify", 0.8f, false), new("Discord", 0.6f, false), new("chrome", 0.45f, false)]
            : _audio.AppSounds();
        // A split application can disappear from the default endpoint. Keep its actual Mix row visible.
        if (_demoMedia == null && _mixAvailable)
            foreach (var app in _mixApps.Values)
                if (apps.Count < 8 && app.Split && !apps.Any(a => a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)))
                    apps.Add(new AudioService.AppSound(app.Name, 0, false));

        MixerTile.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var key = string.Join("|", apps.Select(a => a.Name));
        if (key != _mixerKey)
        {
            // Do not tear down the thumb during a drag because an unrelated session appeared.
            if (_mixerRows.Any(row => row.Pc.IsDragging || row.Headphones.IsDragging)) return;
            _mixerKey = key;
            MixerRows.Children.Clear();
            _mixerRows.Clear();
            if (apps.Count > 0)
            {
                var header = MixerGrid();
                header.Margin = new Thickness(0, 0, 0, 4);
                AddMixerCell(header, new TextBlock { Style = (Style)FindResource("Muted"), Text = L.T("Звук ПК") }, 2, 2);
                AddMixerCell(header, new TextBlock { Style = (Style)FindResource("Muted"), Text = L.T("Наушники") }, 5, 2);
                MixerRows.Children.Add(header);
            }
            foreach (var app in apps) AddMixerRow(app.Name);
            Remeasure();
        }

        _mixerLoading = true;
        try
        {
            for (int i = 0; i < apps.Count && i < _mixerRows.Count; i++)
            {
                var app = apps[i];
                var row = _mixerRows[i];
                _mixApps.TryGetValue(app.Name, out var mix);
                bool split = mix?.Split == true;
                bool desk = _mixAvailable && mix?.DesktopLevel.HasValue == true;
                bool ear = _demoMedia != null || _mixAvailable && mix?.HeadphonesAvailable == true;
                row.Pc.IsEnabled = !split || desk;
                row.Pc.ToolTip = split && !desk ? L.T("Нет отдельного выхода ПК. Настройка здесь изменила бы и звук в наушниках.") : null;
                row.Mute.IsEnabled = !split;
                row.Mute.Content = app.Muted ? "\uE74F" : "\uE767";
                row.Mute.Opacity = app.Muted ? 0.55 : 1;
                if (!row.Pc.IsDragging && !_mixAdjusting.Contains("P:" + app.Name))
                {
                    if (!split || desk) row.Pc.Value = desk ? mix!.DesktopLevel!.Value : Math.Round(app.Volume * 100);
                    row.PcValue.Text = split && !desk ? "—" : $"{row.Pc.Value:0}%";
                }
                row.Headphones.IsEnabled = ear;
                row.Headphones.ToolTip = _mixError != null ? L.T(_mixError) :
                    !_mixAvailable && _demoMedia == null ? L.T(_mixHeadphones.UnavailableReason ?? MixUnavailable) :
                    !ear ? L.T("Для этого приложения отдельный звук в наушниках недоступен.") :
                    mix?.Pending == true ? L.T("Подключаю отдельный звук приложения…") :
                    mix is { Split: false } ? L.T("Сдвинь ползунок, чтобы подключить отдельный звук приложения.") : null;
                if (!row.Headphones.IsDragging && !_mixAdjusting.Contains("H:" + app.Name))
                {
                    if (ear) row.Headphones.Value = _demoMedia != null ? Math.Round(app.Volume * 100) : mix!.HeadphonesLevel;
                    row.HeadphonesValue.Text = !ear ? "—" : mix?.Pending == true ? "…" :
                        mix is { Split: false } ? "—" : $"{(_demoMedia != null ? row.Headphones.Value : mix!.HeadphonesLevel):0}%";
                }
            }
        }
        finally { _mixerLoading = false; }
    }

    private bool MixerCanPoll => IsVisible && _mode == Mode.Expanded && TabSystem.IsChecked == true;

    private async Task RefreshMixHeadphonesAsync()
    {
        _mixReading = true;
        _mixReadAt = Environment.TickCount64 + 1500;
        try
        {
            var apps = await _mixHeadphones.ListAsync();
            _mixAvailable = apps != null;
            // Keep the last known split flag on disconnect: never fall back to adjusting two buses.
            if (apps != null) _mixApps = apps;
        }
        finally { _mixReading = false; }
        if (MixerCanPoll) RefreshMixer();
    }

    private async Task SetMixVolumeAsync(string name, bool headphones, double value)
    {
        if (!_mixAvailable || !MixerCanPoll) return;
        string key = (headphones ? "H:" : "P:") + name;
        if (!_mixAdjusting.Add(key)) return;
        try
        {
            bool accepted = await _mixHeadphones.SetAsync(name, headphones, (int)Math.Round(value));
            _mixError = accepted ? null : "Аудиомодуль One не принял изменение. Проверь выход и запусти звук в приложении.";
        }
        finally { _mixAdjusting.Remove(key); }
        if (MixerCanPoll && !_mixReading) _ = RefreshMixHeadphonesAsync();
    }

    private static Grid MixerGrid()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        return row;
    }

    private static void AddMixerCell(Grid row, UIElement child, int column, int span = 1)
    {
        Grid.SetColumn(child, column);
        if (span > 1) Grid.SetColumnSpan(child, span);
        row.Children.Add(child);
    }

    private void AddMixerRow(string name)
    {
        var mute = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, FontSize = 13, Tag = name, ToolTip = L.T("Выключить или вернуть звук") };
        var label = new TextBlock { Text = ProgressWatcher.Friendly(name), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        TextBlock ValueText() => new() { Style = (Style)FindResource("Muted"), Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        JellySlider Fader() => new() { Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center, Tag = name };
        var pc = Fader();
        var hp = Fader();
        ToolTipService.SetShowOnDisabled(pc, true);
        ToolTipService.SetShowOnDisabled(hp, true);
        AutomationProperties.SetName(pc, L.T("Звук ПК") + " · " + label.Text);
        AutomationProperties.SetName(hp, L.T("Наушники") + " · " + label.Text);
        var pcValue = ValueText();
        var hpValue = ValueText();
        pc.ValueChanged += (_, e) =>
        {
            pcValue.Text = $"{e.NewValue:0}%";
            if (_mixerLoading || _demoMedia != null) return;
            if (!_mixApps.TryGetValue(name, out var app) || !app.Split)
                _audio.SetAppVolume(name, (float)(e.NewValue / 100));
            else if (!pc.IsDragging && !pc.IsMouseCaptureWithin)
                _ = SetMixVolumeAsync(name, false, e.NewValue);
        };
        pc.Released += value =>
        {
            if (_demoMedia == null && _mixApps.TryGetValue(name, out var app) && app.Split)
                _ = SetMixVolumeAsync(name, false, value);
        };
        hp.ValueChanged += (_, e) =>
        {
            hpValue.Text = $"{e.NewValue:0}%";
            if (!_mixerLoading && _demoMedia == null && !hp.IsDragging && !hp.IsMouseCaptureWithin)
                _ = SetMixVolumeAsync(name, true, e.NewValue);
        };
        hp.Released += value => { if (_demoMedia == null) _ = SetMixVolumeAsync(name, true, value); };
        mute.Click += (_, _) =>
        {
            if (_demoMedia == null && (!_mixApps.TryGetValue(name, out var app) || !app.Split)) _audio.ToggleAppSoundMute(name);
            RefreshMixer();
        };
        var row = MixerGrid();
        row.Margin = new Thickness(0, 0, 0, 4);
        AddMixerCell(row, mute, 0);
        AddMixerCell(row, label, 1);
        AddMixerCell(row, pc, 2);
        AddMixerCell(row, pcValue, 3);
        AddMixerCell(row, hp, 5);
        AddMixerCell(row, hpValue, 6);
        MixerRows.Children.Add(row);
        _mixerRows.Add(new MixerRow(name, mute, pc, pcValue, hp, hpValue));
    }
}
