using System.IO;
using System.Windows.Media.Imaging;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string SourceApp,
    string AppId,
    BitmapImage? Art,
    bool IsPlaying,
    TimeSpan Position,
    DateTimeOffset PositionUpdatedAt,
    TimeSpan Duration)
{
    /// <summary>The album, when the player tells it (lyrics are found more exactly with it).</summary>
    public string Album { get; init; } = "";

    public TimeSpan CurrentPosition
    {
        get
        {
            var pos = Position;
            if (IsPlaying && PositionUpdatedAt != default)
                pos += DateTimeOffset.Now - PositionUpdatedAt;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
            return pos;
        }
    }
}

/// <summary>
/// Reads "now playing" from any app that reports to Windows media controls
/// (Spotify, Яндекс Музыка, AIMP, browsers, etc.) and controls playback.
/// </summary>
public sealed class MediaService
{
    private readonly object _lock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private string _title = "", _artist = "", _source = "", _appId = "", _album = "";
    private LegacyPlayers.Track? _legacy;
    private BitmapImage? _art;
    private bool _playing;
    private readonly MediaTimeline _timeline = new();
    private long _propertiesIssued, _propertiesApplied, _seekGeneration;

    public event Action? Changed;

    // The user's choice is authoritative while Windows still exposes that player.
    private string _chosen = "";
    public string ChosenAppId { get { lock (_lock) return _chosen; } }

    /// <summary>Every app reporting to Windows media controls now: its media id, a name to show, whether it plays.</summary>
    public IReadOnlyList<(string AppId, string Name, bool Playing)> Sessions()
    {
        if (_manager == null) return [];
        try
        {
            return _manager.GetSessions().Select(s => (s.SourceAppUserModelId ?? "", PrettyAppName(s.SourceAppUserModelId ?? ""),
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)).ToList();
        }
        catch (Exception e) { Log.Write("media sessions: " + e.Message); return []; }
    }

    /// <summary>Follow this app until its session closes, or use automatic selection with an empty id.</summary>
    public void Choose(string appId)
    {
        try
        {
            var manager = _manager;
            if (manager == null) return;
            var sessions = manager.GetSessions();
            var current = manager.GetCurrentSession();
            lock (_lock)
            {
                if (appId.Length > 0 && !sessions.Any(s => SameApp(s.SourceAppUserModelId, appId))) return;
                _chosen = appId;
                SelectSession(sessions, current);
            }
        }
        catch (Exception e) { Log.Error("media: choose", e); }
    }

    /// <summary>The next session after the one shown (wraps around).</summary>
    public void ChooseNext()
    {
        var list = Sessions();
        if (list.Count < 2) return;
        int i = list.ToList().FindIndex(x => x.AppId == _appId);
        Choose(list[(i + 1) % list.Count].AppId);
    }

    public MediaSnapshot? Current
    {
        get
        {
            lock (_lock)
            {
                if (_session == null)
                {
                    var l = _legacy;
                    return l == null ? null
                        : new MediaSnapshot(l.Title, l.Artist, L.T(l.App), l.App, null, l.Playing,
                            TimeSpan.Zero, default, TimeSpan.Zero);
                }
                return new MediaSnapshot(_title, _artist, _source, _appId, _art, _playing, _timeline.Position, _timeline.UpdatedAt, _timeline.Duration) { Album = _album };
            }
        }
    }

    /// <summary>
    /// Every 2 s: follows the session that plays, picks up AIMP / Winamp when no modern player is active, and reads
    /// the shown session again — Windows' change events for a session sometimes simply stop coming (the island and
    /// the widget then kept an old song, or none), and a player that was restarted leaves a dead session behind.
    /// </summary>
    public void PollLegacy()
    {
        RefreshSelection();
        Refresh();

        if (_session != null) { _legacy = null; return; }
        var now = LegacyPlayers.Detect();
        if (now != _legacy)
        {
            _legacy = now;
            Changed?.Invoke();
        }
    }

    private int _polling;

    /// <summary>
    /// <see cref="PollLegacy"/> away from the island's thread: asking Windows for its sessions (and the players for
    /// their state) took up to 20 ms, a frame or more of the island's every two seconds.
    /// </summary>
    public void PollInBackground()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        Task.Run(() =>
        {
            try { PollLegacy(); }
            catch (Exception e) { Log.Error("media: poll", e); }
            finally { Volatile.Write(ref _polling, 0); }
        });
    }

    /// <summary>Windows gave us its media sessions (false: the media API is not available on this system).</summary>
    public bool Ready => _manager != null;

    public async Task InitAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (_, _) => RefreshSelection();
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var manager = _manager;
        if (manager == null) return;
        try
        {
            var sessions = manager.GetSessions();
            var current = manager.GetCurrentSession();
            lock (_lock) SelectSession(sessions, current);
        }
        catch (Exception e) { Log.Error("media: session selection", e); }
    }

    // Caller holds _lock, so a no-longer-current event cannot overwrite a manual choice.
    private void SelectSession(IEnumerable<GlobalSystemMediaTransportControlsSession> sessions,
        GlobalSystemMediaTransportControlsSession? current)
    {
        var preferred = current != null && SessionPlaying(current) ? current :
            _session != null && sessions.Contains(_session) && SessionPlaying(_session) ? _session : null;
        var next = SelectSession(sessions, preferred, current, _chosen, s => s.SourceAppUserModelId, SessionPlaying);
        if (_chosen.Length > 0 && (next == null || !SameApp(next.SourceAppUserModelId, _chosen))) _chosen = "";
        if (next != _session) Attach(next);
    }

    private static bool SameApp(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static T? SelectSession<T>(IEnumerable<T> sessions, T? playing, T? current, string chosen,
        Func<T, string?> id, Func<T, bool> isPlaying) where T : class
    {
        if (chosen.Length > 0)
        {
            // Prefer a playing session when one app exposes several, but retain its paused one
            // rather than falling back to another app. Auto is an explicit menu action.
            T? chosenSession = null;
            foreach (var s in sessions)
            {
                if (!SameApp(id(s), chosen)) continue;
                if (isPlaying(s)) return s;
                if (s == current || chosenSession == null) chosenSession = s;
            }
            if (chosenSession != null) return chosenSession;
        }
        return PreferPlayingSession(sessions, playing != null && isPlaying(playing) ? playing : null, id, isPlaying)
            ?? current ?? sessions.FirstOrDefault();
    }

    private static bool SessionPlaying(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;



    internal static bool IsSpotifySession(string? id) =>
        string.Equals(id, "Spotify.exe", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "Spotify", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(id, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", StringComparison.OrdinalIgnoreCase);

    internal static T? PreferPlayingSession<T>(IEnumerable<T> sessions, T? playing,
        Func<T,string?> id, Func<T,bool> isPlaying) where T : class
    {
        if (playing != null && IsSpotifySession(id(playing))) return playing;
        T? fallback = playing;
        foreach (var session in sessions)
        {
            bool spotify = IsSpotifySession(id(session));
            if (!spotify && fallback != null) continue;
            if (!isPlaying(session)) continue;
            if (spotify) return session;
            fallback = session;
        }
        return fallback;
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_lock)
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            _session = session;
            _title = _artist = _source = _appId = _album = "";
            _art = null;
            _artKey = "";
            _playing = false;
            _timeline.Reset();

            if (session != null)
            {
                session.MediaPropertiesChanged += OnPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackChanged;
                session.TimelinePropertiesChanged += OnTimelineChanged;
                _appId = session.SourceAppUserModelId ?? "";
                _source = PrettyAppName(_appId);
                ReadPlayback(session);
                ReadTimeline(session);
            }
        }

        // another player: told once its song is read (an empty title in between flashed "nothing plays" and
        // restarted the lyrics); no player: told at once
        if (session != null) _ = ReadPropertiesAsync(session);
        else Changed?.Invoke();
    }

    /// <summary>Reads the shown session again (state, position, its song): missed events, a dead session.</summary>
    private void Refresh()
    {
        var s = _session;
        if (s == null || _manager == null) return;
        bool changed;
        lock (_lock)
        {
            if (s != _session) return;
            bool wasPlaying = _playing;
            ReadPlayback(s);
            changed = ReadTimeline(s) || wasPlaying != _playing;
        }
        if (changed) Changed?.Invoke();
        _ = ReadPropertiesAsync(s);
    }

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ = ReadPropertiesAsync(s);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
    {
        lock (_lock)
        {
            if (s != _session) return;
            ReadPlayback(s);
            ReadTimeline(s);
        }
        Changed?.Invoke();
    }

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
    {
        lock (_lock) { if (s != _session || !ReadTimeline(s)) return; }
        Changed?.Invoke();
    }

    /// <summary>Diagnostics: what the player reports right now, untouched.</summary>
    public string RawTimeline()
    {
        var s = _session;
        if (s == null) return "no session";
        try
        {
            var t = s.GetTimelineProperties();
            return $"app={s.SourceAppUserModelId} pos={t.Position.TotalSeconds:0.000} start={t.StartTime.TotalSeconds:0.0} updated={(DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds:0.000}s ago";
        }
        catch (Exception e) { return e.Message; }
    }

    private Windows.Media.MediaPlaybackAutoRepeatMode? _repeat;
    private bool _canRepeat;

    /// <summary>The player's repeat mode (null when it doesn't tell) and whether it lets us change it.</summary>
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat { get { lock (_lock) return _session != null ? _repeat : null; } }
    public bool CanRepeat { get { lock (_lock) return _session != null && _canRepeat; } }

    /// <summary>Off → whole list → this track → off. Players that don't support it simply ignore the request.</summary>
    public async Task CycleRepeat()
    {
        try
        {
            var s = _session;
            if (s == null) return;
            var next = _repeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
            if (await s.TryChangeAutoRepeatModeAsync(next)) { lock (_lock) _repeat = next; Changed?.Invoke(); }
        }
        catch (Exception ex) { Log.Write("media: repeat: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private void ReadPlayback(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var wasPlaying = _playing;
            var info = s.GetPlaybackInfo();
            _repeat = info.AutoRepeatMode;
            _canRepeat = info.Controls.IsRepeatEnabled;
            _playing = info.PlaybackStatus ==
                       GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            if (wasPlaying != _playing) _timeline.PlaybackChanged(wasPlaying, DateTimeOffset.Now);
        }
        catch { /* session went away */ }
    }

    private bool ReadTimeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var t = s.GetTimelineProperties();
            return _timeline.Observe(t.Position, t.EndTime - t.StartTime, t.LastUpdatedTime,
                DateTimeOffset.Now, _playing);
        }
        catch { return false; /* session went away */ }
    }

    private async Task ReadPropertiesAsync(GlobalSystemMediaTransportControlsSession s)
    {
        long issued;
        lock (_lock)
        {
            if (s != _session) return;
            issued = ++_propertiesIssued;
        }
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            if (props == null) return;
            var bytes = props.Thumbnail != null ? await ReadArtAsync(props.Thumbnail) : null;
            string artKey = bytes == null ? "" : ArtKey(bytes);
            bool decode;
            lock (_lock)
            {
                if (s != _session || issued < _propertiesApplied) return;
                decode = artKey != _artKey && bytes != null;
            }
            var art = decode ? DecodeArt(bytes!) : null;
            var title = props.Title ?? "";
            var artist = props.Artist ?? "";
            var album = props.AlbumTitle ?? "";
            bool songChanged, metadataChanged, artChanged;
            lock (_lock)
            {
                if (s != _session || issued < _propertiesApplied) return;
                // Older reads can finish after a newer track because thumbnail extraction is async.
                _propertiesApplied = issued;
                songChanged = _title != title || _artist != artist;
                metadataChanged = songChanged || _album != album;
                // An absent cover is common during a refresh; keep it unless the song changed.
                artChanged = artKey != _artKey && (artKey.Length > 0 || songChanged);
                if (songChanged && (_title.Length > 0 || _artist.Length > 0))
                {
                    _seekGeneration++;
                    _timeline.TrackChanged(DateTimeOffset.Now);
                    ReadTimeline(s);
                }
                (_title, _artist, _album) = (title, artist, album);
                if (artChanged && (artKey.Length == 0 || art != null)) { _art = art; _artKey = artKey; }
            }
            if (metadataChanged || artChanged) Changed?.Invoke();
            if (songChanged && !artChanged && artKey.Length > 0) LookAgain(s, 1200, 3500);
        }
        catch
        {
            if (s == _session) Changed?.Invoke();
        }
    }

    private string _artKey = "";

    /// <summary>The song's properties read again after these delays (ms): a cover sent after the title.</summary>
    private void LookAgain(GlobalSystemMediaTransportControlsSession s, params int[] delays)
    {
        foreach (var ms in delays)
            _ = Task.Delay(ms).ContinueWith(_ => { if (s == _session) _ = ReadPropertiesAsync(s); });
    }

    /// <summary>A cover's fingerprint: its length and a hash of its bytes.</summary>
    private static string ArtKey(byte[] b) => b.Length + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(b));

    private static async Task<byte[]?> ReadArtAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            return ms.Length > 0 ? ms.ToArray() : null;
        }
        catch { return null; }
    }

    private static BitmapImage? DecodeArt(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 400;   // fills a whole small widget at 150 %
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public async Task TogglePlayPause()
    {
        try
        {
            if (_session != null) { if (!await _session.TryTogglePlayPauseAsync()) Refused("play/pause", 0xB3); }
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: play/pause: " + ex.GetType().Name + ": " + ex.Message); Refused("play/pause", 0xB3); }
        SoonRefresh();
    }

    public async Task Next()
    {
        try
        {
            if (_session != null) { if (!await _session.TrySkipNextAsync()) Refused("next", 0xB0); }
            else if (_legacy != null) LegacyPlayers.Next(_legacy);
        }
        catch (Exception ex) { Log.Write("media: next: " + ex.GetType().Name + ": " + ex.Message); Refused("next", 0xB0); }
        SoonRefresh();
    }

    public async Task Previous()
    {
        try
        {
            if (_session != null) { if (!await _session.TrySkipPreviousAsync()) Refused("previous", 0xB1); }
            else if (_legacy != null) LegacyPlayers.Previous(_legacy);
        }
        catch (Exception ex) { Log.Write("media: previous: " + ex.GetType().Name + ": " + ex.Message); Refused("previous", 0xB1); }
        SoonRefresh();
    }

    /// <summary>
    /// The player said no (or its session is dead): the same command as the keyboard's media key, which Windows
    /// hands to the player it thinks is current. Not in test runs: the user's own player is left alone.
    /// </summary>
    private void Refused(string what, byte mediaKey)
    {
        Log.Write($"media: {what}: {PrettyAppName(_appId)} said no, sent as a media key");
        if (!Settings.ReadOnly) Native.PressKey(mediaKey);
    }

    /// <summary>After a command: read the player again shortly (its own report can take seconds).</summary>
    private void SoonRefresh()
    {
        _ = Task.Delay(400).ContinueWith(_ => { try { Refresh(); } catch (Exception e) { Log.Write("media: refresh: " + e.Message); } });
    }

    /// <summary>One's own player: Windows media controls can't move it, so a seek goes to it directly.</summary>
    public Func<TimeSpan, bool>? OwnSeek { get; set; }

    public async Task Seek(TimeSpan position)
    {
        GlobalSystemMediaTransportControlsSession? s;
        long generation;
        lock (_lock)
        {
            s = _session;
            generation = ++_seekGeneration;
        }
        if (s == null) return;
        try
        {
            bool accepted = IsOwn(s.SourceAppUserModelId ?? "")
                ? OwnSeek?.Invoke(position) == true
                : await s.TryChangePlaybackPositionAsync(position.Ticks);
            if (!accepted) return;
            lock (_lock)
            {
                if (s != _session || generation != _seekGeneration) return;
                _timeline.Seeked(position, DateTimeOffset.Now);
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Write("media: seek: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The service open in One's own player window: Windows only sees "msedgewebview2.exe".</summary>
    public static string WebPlayerName { get; set; } = "";

    /// <summary>Pause this app's session, whichever one the island shows.</summary>
    public async Task Pause(string appId)
    {
        try
        {
            foreach (var s in _manager?.GetSessions() ?? [])
                if (s.SourceAppUserModelId == appId) await s.TryPauseAsync();
        }
        catch (Exception ex) { Log.Write("media: pause: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The player the island shows pauses (the sleep timer). An old player only toggles: call it while it plays.</summary>
    public async Task PauseCurrent()
    {
        try
        {
            if (_session != null) await _session.TryPauseAsync();
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: pause current: " + ex.GetType().Name + ": " + ex.Message); }
        SoonRefresh();
    }

    /// <summary>The session of One's own player (radio, files).</summary>
    /// <summary>The island's own web player (a service's site in the Music tab) plays this.</summary>
    public static bool IsOwnWeb(string aumid) => aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0;

    public static bool IsOwn(string aumid) => aumid.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase);

    public static string PrettyAppName(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "";
        if (aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0) return WebPlayerName;
        if (IsOwn(aumid)) return "One";
        // the Yandex Music app ("ru.yandex.desktop.music") and its old Store version ("A025C540.Yandex.Music_…!App")
        if (aumid.Contains("yandex", StringComparison.OrdinalIgnoreCase) && aumid.Contains("music", StringComparison.OrdinalIgnoreCase))
            return L.T("Яндекс Музыка");
        // installed web apps: "Chrome._crx_<id>", "MSEdge._crx_<id>"
        var crx = aumid.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        if (crx > 0) return (aumid[..crx].Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ? "Edge" : aumid[..crx]) + L.T(" · веб-приложение");
        var name = aumid;
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Replace("App", "", StringComparison.Ordinal).Trim();
        if (name.Length == 0) return "";
        // Firefox and some others report a hash instead of a name.
        if (name.Length >= 12 && name.All(Uri.IsHexDigit)) return L.T("Браузер");
        return char.ToUpper(name[0]) + name[1..];
    }
}
