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
    private readonly Dictionary<string, int> _mixPending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _mixRecentlyAudible = new(StringComparer.OrdinalIgnoreCase);
    private string _mixerKey = "";
    private bool _mixerLoading, _mixReading, _mixAvailable;
    private long _mixReadAt, _mixNextDragRead;
    private List<AudioService.AppSound> _mixerNativeRows = [];
    private bool _mixerNativeWorking;
    private long _mixerNativeNext;
    private int _mixerNativeGeneration;
    private (bool Meter, bool Adjustable) _mixerNativeFlags;
    private string? _mixError;
    private const string MixUnavailable = "Встроенный аудиомодуль One сейчас недоступен.";

    /// <summary>Once a second while the System tab is open.</summary>
    private void RefreshMixer()
    {
        if (_demoMedia == null && MixerCanPoll && !_mixReading && Environment.TickCount64 >= _mixReadAt)
            _ = RefreshMixHeadphonesAsync();

        bool filterSilent = _settings.MixerHideSilent;
        bool filterUnsupported = _settings.MixerHideUnsupported;
        bool filtered = filterSilent || filterUnsupported;
        MixerHideSilentButton.Opacity = filterSilent ? 1 : .55;
        MixerHideUnsupportedButton.Opacity = filterUnsupported ? 1 : .55;
        if (_demoMedia == null && !App.TestRun && !Settings.ReadOnly && MixerCanPoll && !_mixerNativeWorking && Environment.TickCount64 >= _mixerNativeNext)
            _ = SampleMixerNativeAsync(filterSilent, filterUnsupported);
        if (_demoMedia == null && _mixerNativeRows.Count != 0 && _mixerNativeFlags != (filterSilent, filterUnsupported)) return;
        List<AudioService.AppSound> apps = _demoMedia != null
            ? [new("Spotify", 0.8f, false), new("Discord", 0.6f, false), new("chrome", 0.45f, false)]
            : [.._mixerNativeRows];
        // A split application can disappear from the default endpoint. Keep its actual Mix row visible.
        if (_demoMedia == null && _mixAvailable)
            foreach (var app in _mixApps.Values)
                if (IncludeInOneMixer(app.Name) && (filtered || apps.Count < 8) && app.Split && !apps.Any(a => a.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)))
                    apps.Add(new AudioService.AppSound(app.Name, 0, false));

        if (filterSilent && _demoMedia == null)
        {
            long now = Environment.TickCount64;
            foreach (var name in _mixRecentlyAudible.Where(p => now - p.Value > 5500).Select(p => p.Key).ToArray())
                _mixRecentlyAudible.Remove(name);
            foreach (var app in apps)
                if (app.Signal || _mixAvailable && _mixApps.TryGetValue(app.Name, out var mix) && mix.Signal)
                    _mixRecentlyAudible[app.Name] = now;
            apps.RemoveAll(a => !_mixRecentlyAudible.ContainsKey(a.Name));
        }
        if (filterUnsupported && _demoMedia == null)
            apps.RemoveAll(a => _mixAvailable && _mixApps.TryGetValue(a.Name, out var mix) ? !mix.Adjustable : !a.Adjustable);
        if (apps.Count > 8) apps.RemoveRange(8, apps.Count - 8);

        var key = (filtered ? "filter|" : "all|") + string.Join("|", apps.Select(a => a.Name));
        if (key != _mixerKey)
        {
            // Do not tear down the thumb during a drag because an unrelated session appeared.
            if (_mixerRows.Any(row => row.Pc.IsDragging || row.Headphones.IsDragging)) return;
            MixerTile.Visibility = apps.Count > 0 || filtered ? Visibility.Visible : Visibility.Collapsed;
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
            if (apps.Count == 0 && filtered)
                MixerRows.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"),
                    Text = L.T("Нет источников по выбранным фильтрам."), TextWrapping = TextWrapping.Wrap });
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
                row.Pc.ToolTip = split && !desk ? L.T("Громкость приложения пока недоступна.") : null;
                row.Mute.IsEnabled = !split;
                row.Mute.Content = app.Muted ? "\uE74F" : "\uE767";
                row.Mute.Opacity = app.Muted ? 0.55 : 1;
                if (!row.Pc.IsDragging && !_mixAdjusting.Contains("P:" + app.Name))
                {
                    if (!split || desk) row.Pc.Value = desk ? mix!.DesktopLevel!.Value : Math.Round(app.Volume * 100);
                    row.PcValue.Text = split && !desk ? "—" : $"{row.Pc.Value:0}%";
                }
                bool sourceSilent = split && desk && mix!.DesktopLevel == 0;
                row.Headphones.IsEnabled = ear && !sourceSilent && (mix?.Pending != true || row.Headphones.IsDragging);
                row.Headphones.ToolTip = _mixError != null ? L.T(_mixError) :
                    !_mixAvailable && _demoMedia == null ? L.T(_mixHeadphones.UnavailableReason ?? MixUnavailable) :
                    !ear ? L.T("Для этого приложения отдельный звук в наушниках недоступен.") :
                    mix?.Pending == true ? L.T("Подключаю отдельный звук приложения…") :
                    sourceSilent ? L.T("Подними звук ПК выше 0%, чтобы усилить наушники.") :
                    mix is { Split: false } ? L.T("При первом подключении Windows может на мгновение прервать звук. Дальше One подключит это приложение сам.") :
                    L.T("Усиление наушников автоматически компенсирует изменение громкости ПК.");
                if (!row.Headphones.IsDragging && !_mixAdjusting.Contains("H:" + app.Name))
                {
                    if (ear) row.Headphones.Value = _demoMedia != null ? Math.Round(app.Volume * 100) : mix!.HeadphonesLevel;
                    row.HeadphonesValue.Text = !ear ? "—" : mix?.Pending == true ? "…" :
                        $"{(_demoMedia != null ? row.Headphones.Value : mix!.HeadphonesLevel):0}%";
                }
            }
        }
        finally { _mixerLoading = false; }
    }

    private async Task SampleMixerNativeAsync(bool meter, bool adjustable)
    {
        int generation = _mixerNativeGeneration;
        _mixerNativeWorking = true;
        _mixerNativeNext = Environment.TickCount64 + 750;
        try
        {
            var rows = await Task.Run(() => AudioService.SnapshotAppSounds(meter, meter || adjustable ? 45 : 8, adjustable, IncludeInOneMixer));
            if (_shutDown || generation != _mixerNativeGeneration) return;
            _mixerNativeFlags = (meter, adjustable);
            _mixerNativeRows = rows;
        }
        catch (Exception ex)
        {
            _mixerNativeNext = Environment.TickCount64 + 1500;
            Log.Error("audio: mixer snapshot", ex);
            return;
        }
        finally { _mixerNativeWorking = false; }
        if (_mixerNativeFlags != (_settings.MixerHideSilent, _settings.MixerHideUnsupported))
            _mixerNativeNext = 0;
        else
            _mixerNativeNext = Math.Max(_mixerNativeNext, Environment.TickCount64 + 100);
        if (MixerCanPoll) RefreshMixer();
    }

    private void MixerFilter_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, MixerHideSilentButton))
        {
            _settings.MixerHideSilent = !_settings.MixerHideSilent;
            _mixRecentlyAudible.Clear();
            _mixReadAt = 0;
        }
        else _settings.MixerHideUnsupported = !_settings.MixerHideUnsupported;
        _settings.SaveSoon();
        _mixerNativeNext = 0;
        RefreshMixer();
    }

    // The verified executable is "Stream Dock AJAZZ.exe"; hiding its session never changes its audio.
    internal static bool IncludeInOneMixer(string name) =>
        !string.Equals(name.Trim(), "Stream Dock AJAZZ", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(name.Trim(), "Stream Dock AJAZZ.exe", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(name.Trim(), "One.MixEngine", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(name.Trim(), "One.MixEngine.exe", StringComparison.OrdinalIgnoreCase);

    private bool MixerCanPoll => IsVisible && _mode == Mode.Expanded && TabSystem.IsChecked == true && SystemOverview.IsVisible;

    private async Task RefreshMixHeadphonesAsync(bool warm = false)
    {
        if (_mixReading || _shutDown || Settings.ReadOnly || App.TestRun) return;
        _mixReading = true;
        _mixReadAt = Environment.TickCount64 + 1500;
        try
        {
            bool meter = _settings.MixerHideSilent;
            var apps = warm ? await Task.Run(() => _mixHeadphones.WarmAsync(meter)) : await _mixHeadphones.ListAsync(meter);
            if (_shutDown) return;
            _mixAvailable = apps != null;
            // Keep the last known split flag on disconnect: never fall back to adjusting two buses.
            if (apps != null) _mixApps = apps;
        }
        finally { _mixReading = false; }
        if (MixerCanPoll) RefreshMixer();
    }

    private async Task QueueMixerVolumeAsync(string name, bool headphones, double value)
    {
        if (_demoMedia != null || !MixerCanPoll) return;
        string key = (headphones ? "H:" : "P:") + name;
        _mixPending[key] = (int)Math.Round(value);
        if (!_mixAdjusting.Add(key)) return;
        try
        {
            // One in-flight write per fader, with intermediate pointer moves coalesced.
            while (_mixPending.Remove(key, out int next))
            {
                _mixApps.TryGetValue(name, out var app);
                if (headphones || app?.Split == true)
                {
                    bool accepted = _mixAvailable && (headphones ? app?.HeadphonesAvailable == true : app?.DesktopLevel.HasValue == true)
                        && await _mixHeadphones.SetAsync(name, headphones, next);
                    _mixError = accepted ? null : "Аудиомодуль One не принял изменение. Проверь выход и запусти звук в приложении.";
                    if (accepted && !headphones && !_mixReading && Environment.TickCount64 >= _mixNextDragRead)
                    {
                        _mixNextDragRead = Environment.TickCount64 + 150;
                        if (MixerCanPoll) _ = RefreshMixHeadphonesAsync();
                    }
                }
                else if (!_mixAdjusting.Contains("H:" + name))
                {
                    float volume = next / 100f;
                    _audio.SetAppVolume(name, volume);
                    EditMixerNativeRow(name, row => row with { Volume = volume });
                }
                await Task.Delay(32);
            }
        }
        finally { _mixAdjusting.Remove(key); }
        if (MixerCanPoll && !_mixReading && Environment.TickCount64 >= _mixReadAt)
            _ = RefreshMixHeadphonesAsync();
    }

    private void EditMixerNativeRow(string name, Func<AudioService.AppSound, AudioService.AppSound> change)
    {
        _mixerNativeGeneration++;
        _mixerNativeNext = 0;
        int index = _mixerNativeRows.FindIndex(row => row.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _mixerNativeRows[index] = change(_mixerNativeRows[index]);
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
        JellySlider Fader(int maximum) => new() { Minimum = 0, Maximum = maximum, UseMixerScale = true,
            VerticalAlignment = VerticalAlignment.Center, Tag = name };
        var pc = Fader(100);
        var hp = Fader(MixerFaderCurve.MaxPercent);
        ToolTipService.SetShowOnDisabled(pc, true);
        ToolTipService.SetShowOnDisabled(hp, true);
        AutomationProperties.SetName(pc, L.T("Звук ПК") + " · " + label.Text);
        AutomationProperties.SetName(hp, L.T("Наушники") + " · " + label.Text);
        var pcValue = ValueText();
        var hpValue = ValueText();
        pc.ValueChanged += (_, e) =>
        {
            pcValue.Text = $"{e.NewValue:0}%";
            if (!_mixerLoading) _ = QueueMixerVolumeAsync(name, false, e.NewValue);
        };
        hp.ValueChanged += (_, e) =>
        {
            hpValue.Text = $"{e.NewValue:0}%";
            if (!_mixerLoading) _ = QueueMixerVolumeAsync(name, true, e.NewValue);
        };
        mute.Click += (_, _) =>
        {
            if (_demoMedia == null && (!_mixApps.TryGetValue(name, out var app) || !app.Split))
            {
                _audio.ToggleAppSoundMute(name);
                EditMixerNativeRow(name, row => row with { Muted = !row.Muted });
            }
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
