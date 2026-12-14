using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Music: now playing, lyrics, app volume, equalizer and the liquid wave.</summary>
public partial class MainWindow
{
    private readonly MediaService _media = new();
    private readonly AudioService _audio = new();
    private readonly LyricsService _lyrics = new();
    private MediaSnapshot? _lastMedia;
    private Lyrics? _currentLyrics;
    private string _lyricsKey = "";
    /// <summary>Lyrics follow this clock, not the player's rare and jumpy reports.</summary>
    private readonly PlaybackClock _lyricsClock = new();
    private int _lyricIndex = int.MinValue;
    private bool _eqRunning;
    private bool _volumeUpdating;

    private void TrackCoverStyle_Loaded(object sender, RoutedEventArgs e)
        => TrackCoverStyle.SelectedIndex = _settings.MusicCoverAsRecord ? 1 : 0;

    private void TrackCoverStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { IsLoaded: true, SelectedIndex: 0 or 1 } choice) return;
        bool record = choice.SelectedIndex == 1;
        if (_settings.MusicCoverAsRecord == record) return;
        _settings.MusicCoverAsRecord = record;
        ArtRecord.ShowRecord = record;
        TickWidgets();
        _settings.Save();
    }

    private async Task InitMediaAsync()
    {
        _media.Changed += () => Dispatcher.BeginInvoke(UpdateMediaUi);
        ArtRecord.ShowRecord = _settings.MusicCoverAsRecord;
        ArtRecord.Toggled += () => _ = _media.TogglePlayPause();
        TrackSource.Cursor = Cursors.Hand;
        TrackSource.ToolTip = L.T("Выбрать плеер");
        TrackSource.MouseLeftButtonUp += (_, e) =>
        {
            if (_demoMedia != null || Settings.ReadOnly) return;
            e.Handled = true;
            OpenMusicSessionMenu();
        };
        SeekSlider.Format = v => _lastMedia is { } sm && sm.Duration > TimeSpan.Zero ? FormatTime(TimeSpan.FromSeconds(v * sm.Duration.TotalSeconds)) : "0:00";
        SeekSlider.Released += v =>
        {
            if (_lastMedia is not { } sm || sm.Duration <= TimeSpan.Zero) return;
            var to = TimeSpan.FromSeconds(sm.Duration.TotalSeconds * v);
            SeekMusicAndLyrics(to);
        };
        // while the thumb is held, the time on the left is where the song will jump to
        SeekSlider.ValueChanged += (_, e) =>
        {
            if (!SeekSlider.IsDragging || _lastMedia is not { } sm || sm.Duration <= TimeSpan.Zero) return;
            var at = TimeSpan.FromSeconds(e.NewValue * sm.Duration.TotalSeconds);
            Elapsed.Text = FormatTime(at);
            Remaining.Text = "-" + FormatTime(sm.Duration - at);
        };
        Safely("music player", InitMusicPlayer);
        try { await _media.InitAsync(); } catch { /* media API unavailable */ }
        UpdateMediaUi();
    }

    private void OpenMusicSessionMenu()
    {
        var sessions = _media.Sessions();
        if (sessions.Count == 0) return;
        var chosen = _media.ChosenAppId;
        var menu = new ContextMenu { PlacementTarget = TrackSource };
        void Add(string id, string label)
        {
            var item = new MenuItem
            {
                Header = label,
                IsCheckable = true,
                IsChecked = string.Equals(id, chosen, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => _media.Choose(id);
            menu.Items.Add(item);
        }

        Add("", L.T("Автоматически"));
        menu.Items.Add(new Separator());
        foreach (var group in sessions.Where(s => s.AppId.Length > 0)
                     .GroupBy(s => s.AppId, StringComparer.OrdinalIgnoreCase))
        {
            var session = group.First();
            Add(session.AppId, group.Any(s => s.Playing) ? "▶ " + session.Name : session.Name);
        }
        TrackSource.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private System.Windows.Media.Imaging.BitmapImage? _lastArt;
    private DateTime? _pausedSince;
    private static readonly TimeSpan PausedHideAfter = TimeSpan.FromMinutes(2);

    private bool PausedTooLong => _pausedSince is DateTime p && DateTime.Now - p > PausedHideAfter;

    /// <summary>What plays or is paused, even long paused: the music widget is a player and keeps showing it (the island hides it after a while).</summary>
    private MediaSnapshot? _playerMedia;

    private void UpdateMediaUi()
    {
        var m = _demoIdle ? null : _demoMedia ?? _media.Current;
        _playerMedia = m;
        // a forgotten paused tab shouldn't sit on the island forever
        if (m != null && !m.IsPlaying)
        {
            _pausedSince ??= DateTime.Now;
            if (PausedTooLong) m = null;
        }
        else _pausedSince = null;
        bool wasPlaying = _lastMedia?.IsPlaying == true;
        var previousDuration = _lastMedia?.Duration ?? TimeSpan.Zero;
        _lastMedia = m;
        bool playing = m?.IsPlaying == true;
        bool hasTrack = m != null && (m.Title.Length > 0 || m.Artist.Length > 0);

        TrackTitle.Text = HomeTrack.Text = BarTitle.Text = hasTrack ? (m!.Title.Length > 0 ? m.Title : L.T("Без названия")) : L.T("Ничего не играет");
        TrackArtist.Text = HomeArtist.Text = BarArtist.Text = hasTrack ? m!.Artist : L.T("Включите музыку в любом плеере");
        TrackSource.Text = hasTrack ? m!.SourceApp : "";

        if (m?.Art != null)
        {
            var brush = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
            MiniArt.Background = HomeArt.Background = BarArt.Background = brush;
            HomeArtPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            MiniArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            BarArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArtPlaceholder.Visibility = Visibility.Visible;
        }
        ArtRecord.SetCover(m?.Art);

        // equaliser, glow and character accents take the cover's colour
        if (!ReferenceEquals(m?.Art, _lastArt))
        {
            _lastArt = m?.Art;
            _albumColor = _lastArt != null ? DominantColor(_lastArt) : null;
            foreach (var bar in EqBars.Children.OfType<Rectangle>())
            {
                if (_albumColor is Color ac) bar.Fill = new SolidColorBrush(ac);
                else bar.SetResourceReference(Shape.FillProperty, "Accent");
            }
        }

        ArtRecord.SetPlaying(playing);
        TintShadow(playing ? _albumColor : null);   // the shadow glows in the cover's colour while it plays
        TrackTitle.Playing = playing;
        MusicBars.SetPlaying(playing);
        PlayPauseButton.Content = HomePlay.Content = BarPlay.Content = playing ? "" : "";
        UpdateEyesVisibility();
        SetEqualizer(playing && !_gameFront);
        if (playing) StartRendering(); // liquid wave

        if (wasPlaying != playing)
        {
            Kick(2.5); // play / pause splashes
            if (_mode == Mode.Compact) MorphTo(TargetSize(Mode.Compact));
        }

        var key = hasTrack ? $"{m!.AppId}\n{m.Artist}\n{m.Title}" : "";
        if (key != _lyricsKey)
        {
            if (_lyricsKey.Length > 0 && key.Length > 0)
            {
                Kick(3.5); // new track
                Character.Cheer();
                PulseGlow(_albumColor ?? Color.FromRgb(0x30, 0xD1, 0x58));
            }
            _lyricsKey = key;
            _lyricsGeneration++;
            _lyricsRetried = false;
            _lyricsForSeconds = null;
            _lyricsLoaded = "";
            _currentLyrics = null;
            _lyricIndex = int.MinValue;
            ShowLyrics(false, hasTrack ? L.T("Ищу слова…") : L.T("Здесь появятся слова песни"));
            if (_demoMedia != null) { _currentLyrics = DemoLyrics; _lyricsLoaded = key; ShowLyrics(true, ""); }
            else if (hasTrack && _player.Radio && MediaService.IsOwn(m!.AppId)) ShowLyrics(false, L.T("Радио: слов нет"));
            else if (hasTrack) _ = LoadLyricsAsync(m!, key, previousDuration);
            if (_mode == Mode.Expanded && TabMusic.IsChecked == true) RefreshVolume();
        }
        else if (hasTrack && _demoMedia == null && _lyricsLoaded == key && _lyricsForSeconds is { } asked
                 && NeedsLyricsDurationRetry(asked, m!.Duration.TotalSeconds) && !_lyricsRetried)
        {
            // the player told the song's length only after the words were looked up (the length then was the song
            // before's): the words found for that length may be another version's, timed for another recording
            _lyricsRetried = true;
            Log.Write($"lyrics: looked up for {asked:0} s, the song is {m.Duration.TotalSeconds:0} s: again");
            _ = LoadLyricsAsync(m, key);
        }

        RefreshMusicExtras();
        UpdateProgress();
        UpdateLyricLine();
    }

    private void UpdateProgress()
    {
        var m = _lastMedia;
        if (m == null || m.Duration <= TimeSpan.Zero)
        {
            if (!SeekSlider.IsDragging) SeekSlider.Value = 0;
            ArtRecord.SetProgress(0);
            Elapsed.Text = "0:00";
            Remaining.Text = "-0:00";
            return;
        }
        var pos = m.CurrentPosition;
        double frac = pos.TotalSeconds / m.Duration.TotalSeconds;
        ArtRecord.SetProgress(frac);
        if (SeekSlider.IsDragging) return;   // the thumb is held: the times show where the song will jump to
        SeekSlider.Value = Math.Clamp(frac, 0, 1);
        Elapsed.Text = FormatTime(pos);
        Remaining.Text = "-" + FormatTime(m.Duration - pos);
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private bool _eqFollowing;

    /// <summary>The bars follow the sound (<see cref="PushEqBars"/>) or, without it, pulse by their own pattern.</summary>
    private void FollowEq(bool follow)
    {
        if (follow == _eqFollowing) return;
        _eqFollowing = follow;
        bool on = _eqRunning;
        _eqRunning = !on;   // played again from the start: the pattern goes or comes back
        SetEqualizer(on);
    }

    /// <summary>The bars at these levels (0..1, bass first), from the sound itself.</summary>
    private void PushEqBars(float[] levels)
    {
        if (!_eqFollowing || !_eqRunning) return;
        int i = 0;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            if (i >= levels.Length) break;
            ((ScaleTransform)bar.RenderTransform).ScaleY = 0.22 + 0.78 * levels[i++];
        }
    }

    private void SetEqualizer(bool on)
    {
        if (on == _eqRunning) return;
        _eqRunning = on;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            var scale = (ScaleTransform)bar.RenderTransform;
            if (on && _eqFollowing) { scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); continue; }   // the sound moves them
            if (on)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    Slow(new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(_rng.Next(280, 560)))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase(),
                    }, 30));
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleY = 0.4;
            }
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _ = _media.TogglePlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => _ = _media.Next();
    private void Prev_Click(object sender, RoutedEventArgs e) => _ = _media.Previous();

    private void HomeMusic_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_justDragged) TabMusic.IsChecked = true;
    }

    // ------------------------------------------------------------------ volume

    private string? _musicVolumeSource;
    private long _musicVolumeWriteAt;
    private bool _musicVolumeReading;
    private int _musicVolumeWriteGeneration;

    private void RefreshVolume()
    {
        if (VolumeSlider.IsDragging) return;
        var app = _lastMedia?.AppId ?? "";
        if (_demoMedia != null) { ApplyMusicVolumeReading(app, (int)Math.Round(VolumeSlider.Value * 100)); return; }
        if (_musicVolumeSource != app) ApplyMusicVolumeReading(app, null);
        if (app.Length == 0 || _musicVolumeReading) return;
        _ = RefreshMusicVolumeAsync(app);
    }

    private async Task RefreshMusicVolumeAsync(string app)
    {
        _musicVolumeReading = true;
        int writeGeneration = _musicVolumeWriteGeneration;
        try
        {
            int? level = await Task.Run(() => AudioService.ReadMusicVolume(app));
            if (!_shutDown && !VolumeSlider.IsDragging && _demoMedia == null &&
                writeGeneration == _musicVolumeWriteGeneration && app == _lastMedia?.AppId)
                ApplyMusicVolumeReading(app, level);
        }
        catch (Exception ex) { Log.Error("music volume read", ex); }
        finally { _musicVolumeReading = false; }
    }

    private void ApplyMusicVolumeReading(string app, int? level)
    {
        _musicVolumeSource = level.HasValue ? app : null;
        _volumeUpdating = true;
        try
        {
            VolumeSlider.IsEnabled = level.HasValue;
            if (level.HasValue) VolumeSlider.Value = level.Value / 100.0;
            VolumeSlider.ToolTip = level.HasValue ? null : L.T("Нет активного аудиоплеера.");
            VolumeLabel.Text = level.HasValue ? $"{_lastMedia?.SourceApp} · {level}%" : "—";
        }
        finally { _volumeUpdating = false; }
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        WriteMusicVolume(e.NewValue, final: !VolumeSlider.IsDragging);

    private void VolumeSlider_Released(double value) => WriteMusicVolume(value, final: true);

    private void WriteMusicVolume(double value, bool final)
    {
        if (_volumeUpdating || !IsLoaded || _demoMedia != null || _musicVolumeSource == null ||
            !string.Equals(_musicVolumeSource, _lastMedia?.AppId, StringComparison.OrdinalIgnoreCase)) return;
        int level = (int)Math.Round(value * 100);
        VolumeLabel.Text = $"{_lastMedia?.SourceApp} · {level}%";
        if (!final && Environment.TickCount64 < _musicVolumeWriteAt) return;
        _musicVolumeWriteAt = Environment.TickCount64 + 80;
        _musicVolumeWriteGeneration++;
        var applied = _audio.MusicVolume(_musicVolumeSource, level);
        if (final && applied != level) RefreshVolume();
    }

    // ------------------------------------------------------------------ lyrics

    /// <summary>The length the shown words were looked up for, and the song looked up again once already.</summary>
    private double? _lyricsForSeconds;
    private bool _lyricsRetried;
    private long _lyricsGeneration;

    internal static bool NeedsLyricsDurationRetry(double asked, double current) =>
        current > 0 && (asked <= 0 || Math.Abs(current - asked) > 2);

    private async Task LoadLyricsAsync(MediaSnapshot track, string key, TimeSpan previousDuration = default)
    {
        var generation = _lyricsGeneration;
        bool IsCurrent() => generation == _lyricsGeneration && key == _lyricsKey;
        await Task.Delay(400);
        if (!IsCurrent()) return;
        var media = _lastMedia ?? track;
        // A new Spotify title can arrive before its timeline. Give it a short,
        // bounded chance to catch up before querying the lyrics providers.
        for (int i = 0; i < 4 && (media.Duration <= TimeSpan.Zero ||
             (previousDuration > TimeSpan.Zero && Math.Abs((media.Duration - previousDuration).TotalSeconds) < 0.1)); i++)
        {
            await Task.Delay(250);
            if (!IsCurrent()) return;
            media = _lastMedia ?? track;
        }
        _lyricsForSeconds = Math.Max(0, media.Duration.TotalSeconds);
        var lyrics = await _lyrics.GetAsync(track.Artist, track.Title, media.Duration, media.Album);
        if (!IsCurrent()) return;
        if (!_lyricsRetried && _lastMedia is { } updated &&
            NeedsLyricsDurationRetry(media.Duration.TotalSeconds, updated.Duration.TotalSeconds))
        {
            _lyricsRetried = true;
            _lyricsForSeconds = updated.Duration.TotalSeconds;
            lyrics = await _lyrics.GetAsync(updated.Artist, updated.Title, updated.Duration, updated.Album);
            if (!IsCurrent()) return;
        }

        _currentLyrics = lyrics;
        _lyricsLoaded = key;
        _lyricIndex = int.MinValue;
        ShowLyrics(lyrics is { Lines.Count: > 0 }, lyrics?.Instrumental == true ? L.T("Инструментальная композиция") : L.T("Слова для этой песни не найдены"));
        UpdateLyricLine();
    }

    private DynamicIsland.Views.LyricsRise? _lyricsRise;

    private void ShowLyrics(bool show, string emptyText)
    {
        if (!show) _lyricsRise?.Stop();
        if (LyricsPanel.ContextMenu == null) LyricsPanel.ContextMenu = LyricsShiftMenu();
        LyricsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LyricsEmpty.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        LyricsEmptyText.Text = emptyText;
    }

    /// <summary>
    /// A right click on the words: earlier or later by a tenth of a second, or back to none (the same shift the lyrics
    /// widget's editor sets), for a player or a recording whose words run a little off.
    /// </summary>
    private System.Windows.Controls.ContextMenu LyricsShiftMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        System.Windows.Controls.MenuItem Item(Action click) { var i = new System.Windows.Controls.MenuItem(); i.Click += (_, _) => click(); menu.Items.Add(i); return i; }
        var earlier = Item(() => ShiftLyrics(100));   // a positive shift runs the words ahead
        var later = Item(() => ShiftLyrics(-100));
        var reset = Item(() => ShiftLyrics(0));
        menu.Opened += (_, _) =>
        {
            earlier.Header = L.T("Слова раньше на 0,1 с");
            later.Header = L.T("Слова позже на 0,1 с");
            reset.Header = L.T("Без сдвига") + (_settings.LyricsOffsetMs != 0 ? " (" + LyricsOffsetText() + ")" : "");
            reset.IsEnabled = _settings.LyricsOffsetMs != 0;
        };
        return menu;
    }

    /// <summary>The key of the track whose lyrics search has finished (found or not).</summary>
    private string _lyricsLoaded = "";

    /// <summary>Where the lyrics are now: the smooth clock plus the user's sync shift.</summary>
    private TimeSpan LyricsPosition()
    {
        var m = _lastMedia;
        if (m == null) return TimeSpan.Zero;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        int resyncs = _lyricsClock.Resyncs;
        _lyricsClock.Report(_lyricsKey, m.CurrentPosition, m.IsPlaying, now);
        if (_lyricsClock.Resyncs != resyncs && _currentLyrics?.Synced == true)
        {
            // why the words run late after a few songs (2.0.1): what the player said and how far the clock was off
            var off = _lyricsClock.LastCorrection;
            Log.Write("lyrics clock: " + (off is { } o
                ? $"{m.AppId}: corrected by {o.TotalMilliseconds:+0;-0} ms at {m.CurrentPosition.TotalSeconds:0.0} s"
                : $"{m.AppId}: took {m.CurrentPosition.TotalSeconds:0.0} s ({(m.IsPlaying ? "playing" : "paused")}), the report is {(DateTimeOffset.Now - m.PositionUpdatedAt).TotalSeconds:0.0} s old"));
        }
        return _lyricsClock.At(now) + TimeSpan.FromMilliseconds(LyricsShiftMs);
    }

    /// <summary>The user's shift plus the player's own lateness (browsers report the position late).</summary>
    private int LyricsShiftMs => _settings.LyricsOffsetMs + PlaybackClock.SourceLeadMs(_lastMedia?.AppId ?? "");

    /// <summary>Jump to a line of the lyrics (the shift is taken back out, so the line starts as it is shown).</summary>
    private void SeekToLyric(TimeSpan lineTime)
    {
        var to = lineTime - TimeSpan.FromMilliseconds(LyricsShiftMs);
        if (to < TimeSpan.Zero) to = TimeSpan.Zero;
        SeekMusicAndLyrics(to);
    }

    private void SeekMusicAndLyrics(TimeSpan to)
    {
        if (_lastMedia is not { } current) return;
        if (current.Duration > TimeSpan.Zero && to > current.Duration) to = current.Duration;
        _lyricsClock.Seeked(to, System.Diagnostics.Stopwatch.GetTimestamp());
        if (Settings.ReadOnly || _demoMedia != null)
        {
            _lastMedia = current with { Position = to, PositionUpdatedAt = DateTimeOffset.Now };
            if (_demoMedia != null) _demoMedia = _lastMedia;
            UpdateProgress();
        }
        else _ = _media.Seek(to);
        UpdateLyricLine(animate: false);
        TickMusicLyrics();
    }

    private void UpdateLyricLine() => UpdateLyricLine(animate: true);

    private void UpdateLyricLine(bool animate)
    {
        var lyrics = _currentLyrics;
        var m = _lastMedia;
        if (lyrics == null || m == null || lyrics.Lines.Count == 0) return;

        var lines = lyrics.Lines;
        var at = LyricsPosition();
        int index;
        if (lyrics.Synced) index = LyricsService.LineAt(lines, at + TimeSpan.FromMilliseconds(200));
        else
        {
            double frac = m.Duration > TimeSpan.Zero ? at.TotalSeconds / m.Duration.TotalSeconds : 0;
            index = Math.Clamp((int)(frac * lines.Count), 0, lines.Count - 1);
        }

        if (lyrics.Synced) Karaoke.Sync(at, m.IsPlaying);
        if (index == _lyricIndex) return;
        bool forward = animate && m.IsPlaying && LyricsPanel.IsVisible && !Motion.Reduced &&
            _lyricIndex >= 0 && index == _lyricIndex + 1;
        _lyricIndex = index;

        // the folded island: the new line springs in, and the island springs to its width at that very moment
        if (lyrics.Synced && index >= 0 && lines[index].Text.Length > 0)
        {
            var next = index + 1 < lines.Count ? lines[index + 1].Time : lines[index].Time + TimeSpan.FromSeconds(4);
            Karaoke.SetLine(lines[index].Text, lines[index].Time, next);
            if (Karaoke.IsVisible && _mode == Mode.Compact && !_hidden && !_editMode)
            {
                CompactView.InvalidateMeasure();   // the line's new width counts now, not after the next layout pass
                MorphTo(PillSize(CompactWidth));
                _w.Stiffness = 230; _w.Damping = 19;   // livelier than usual: a little past the size and back
                Kick(0.7);
            }
        }

        string Line(int i) => i >= 0 && i < lines.Count ? (lines[i].Text.Length > 0 ? lines[i].Text : "♪") : "";

        double intervalMs = lyrics.Synced && index >= 0 && index + 1 < lines.Count
            ? (lines[index + 1].Time - lines[index].Time).TotalMilliseconds : double.PositiveInfinity;
        _lyricsRise ??= new(LyricsViewport, LyricDeparting, LyricPrev, LyricCur, LyricNext, LyricNext2);
        _lyricsRise.Set([Line(index - 1), index < 0 ? "♪" : Line(index), Line(index + 1), Line(index + 2)],
            forward ? DynamicIsland.Views.LyricsRise.Duration(intervalMs, _settings.LyricsMotionMs) : TimeSpan.Zero);
    }
}
