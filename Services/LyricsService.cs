using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed record LyricLine(TimeSpan Time, string Text);

/// <param name="Synced">true = each line has a timestamp; false = plain text only.</param>
/// <param name="Instrumental">The track has no words (LRCLIB says so).</param>
public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool Synced, bool Instrumental = false);

/// <summary>A search result, reduced to what choosing one needs.</summary>
public sealed record LyricsCandidate(double Duration, bool Synced, bool Plain, bool Instrumental, string Artist = "");

/// <summary>
/// Time-synced lyrics from LRCLIB, with LiriQo and Karalyr as backups. Confirmed results are kept on disk
/// (%APPDATA%\DynamicIsland\lyrics), so a song played again needs no network; "not found" is kept for 3 days.
/// </summary>
public sealed partial class LyricsService
{
    private static readonly string ClientName = "One/" + (typeof(LyricsService).Assembly.GetName().Version?.ToString(3) ?? "1");
    private static readonly HttpClient Http = CreateClient();
    private readonly HttpClient _http;
    private readonly Dictionary<string, (Lyrics? Lyrics, DateTime Until)> _cache = new();

    public LyricsService() : this(Http) { }
    internal LyricsService(HttpClient http) => _http = http;

    private static readonly string Folder = Path.Combine(OneProfile.Roaming, "lyrics");

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        }) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"{ClientName} (+https://github.com/uvi0n)");
        return http;
    }

    public async Task<Lyrics?> GetAsync(string artist, string title, TimeSpan duration, string album = "")
    {
        string originalTitle = title;
        (artist, title) = Clean(artist, title);
        album = album.Trim();
        if (title.Length is 0 or > 512 || artist.Length > 512 || album.Length > 512) return null;

        var backupTitle = ConservativeTitle(originalTitle, artist, title);
        var seconds = Math.Round(duration.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        var cacheKey = $"v3|{artist}\n{title}\n{backupTitle}\n{album}\n{seconds}".ToLowerInvariant();
        if (_cache.TryGetValue(cacheKey, out var cached) && cached.Until > DateTime.UtcNow) return cached.Lyrics;
        if (FromDisk(cacheKey) is { } disk)
        {
            _cache[cacheKey] = (disk.Lyrics, DateTime.UtcNow + TimeSpan.FromMinutes(10));
            return disk.Lyrics;
        }

        // Retain already downloaded timed lyrics. Old negative or plain entries must not hide the backups.
        if (backupTitle.Equals(title, StringComparison.OrdinalIgnoreCase))
        {
            var oldKey = $"v2|{artist}\n{title}\n{Math.Round(duration.TotalSeconds / 2)}".ToLowerInvariant();
            if (FromDisk(oldKey) is { Lyrics: { Synced: true } legacy })
            {
                _cache[cacheKey] = (legacy, DateTime.UtcNow + TimeSpan.FromDays(3));
                return legacy;
            }
        }

        var found = await LookupUncachedAsync(artist, title, duration, album, backupTitle);
        if (found.Complete)
        {
            _cache[cacheKey] = (found.Lyrics, DateTime.UtcNow + TimeSpan.FromDays(3));
            ToDisk(cacheKey, found.Lyrics);
        }
        else
        {
            // Suppress repeated lookups briefly while a provider is unavailable, but never write an outage to disk.
            _cache[cacheKey] = (found.Lyrics, DateTime.UtcNow + TimeSpan.FromSeconds(15));
        }
        return found.Lyrics;
    }

    internal static string ConservativeTitle(string original, string artist, string cleaned)
    {
        // The primary provider's permissive cleanup is unchanged. For backups, keep recording labels
        // ("Song - Live", "(Remastered)") and only remove the known artist prefix used by browser players.
        var text = Spaces().Replace(NoEmoji(original), " ").Trim();
        var dash = TitleDash().Match(text);
        if (dash.Success && text[..dash.Index].Trim().Equals(artist, StringComparison.OrdinalIgnoreCase))
            text = text[(dash.Index + dash.Length)..].Trim();
        text = DisplayTitleTag().Replace(text, "").Trim();
        return text.Length == 0 ? cleaned : text;
    }

    private async Task<LookupResult> FindPrimaryAsync(string artist, string title, TimeSpan duration, string album)
    {
        var state = _lrclibState;
        if (!state.Gate.Wait(0)) return new(null, false);
        try
        {
            if (DateTimeOffset.UtcNow < state.RetryAt) return new(null, false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var token = timeout.Token;
            double seconds = Math.Round(duration.TotalSeconds);

            // Preserve the successful LRCLIB exact match path first.
            if (artist.Length > 0 && duration > TimeSpan.Zero)
            {
                var url = $"https://lrclib.net/api/get?track_name={E(title)}&artist_name={E(artist)}&duration={seconds.ToString(CultureInfo.InvariantCulture)}" +
                          (album.Length > 0 ? $"&album_name={E(album)}" : "");
                using var doc = await FetchDocumentAsync(state, url, token).ConfigureAwait(false);
                if (doc != null)
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Unexpected LRCLIB response.");
                    if (FromRecord(doc.RootElement) is { } exact) return new(exact, true);
                }
            }

            var mainArtist = MainArtist(artist);
            foreach (var url in new[]
            {
                mainArtist.Length > 0 ? $"https://lrclib.net/api/search?track_name={E(title)}&artist_name={E(mainArtist)}" : null,
                $"https://lrclib.net/api/search?q={E((mainArtist + " " + title).Trim())}",
                mainArtist.Length > 0 && duration > TimeSpan.Zero ? $"https://lrclib.net/api/search?track_name={E(title)}" : null,
            })
            {
                if (url == null) continue;
                using var doc = await FetchDocumentAsync(state, url, token).ConfigureAwait(false);
                if (doc == null) continue;
                if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("Unexpected LRCLIB search response.");
                var items = doc.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList();
                bool titleOnly = !url.Contains("artist_name=") && !url.Contains("?q=");
                int best = PickBest(items.Select(ToCandidate).ToList(), duration.TotalSeconds, titleOnly ? mainArtist : null);
                if (best >= 0 && FromRecord(items[best]) is { } result) return new(result, true);
            }
            return new(null, true);
        }
        catch (Exception e) when (IsProviderFailure(e)) { return new(null, false); }
        finally { state.Gate.Release(); }
    }

    private static LyricsCandidate ToCandidate(JsonElement e) => new(
        e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
        HasText(e, "syncedLyrics"), HasText(e, "plainLyrics"),
        e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True,
        e.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "");

    /// <summary>
    /// The best search result for a track of this length: only those within ±2 s (when the length is known),
    /// synced before plain, words before "instrumental". −1 when none fits.
    /// </summary>
    public static int PickBest(IReadOnlyList<LyricsCandidate> items, double duration, string? artist = null)
    {
        int best = -1, bestRank = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (duration > 0 && c.Duration > 0 && Math.Abs(c.Duration - duration) > 2) continue;
            if (artist != null && !SameArtist(c.Artist, artist)) continue;
            int rank = c.Synced ? 3 : c.Plain ? 2 : c.Instrumental ? 1 : 0;
            if (rank > bestRank) { best = i; bestRank = rank; }
        }
        return best;
    }

    private static bool HasText(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0;

    private static Lyrics? FromRecord(JsonElement e)
    {
        if (HasText(e, "syncedLyrics"))
        {
            var lines = ParseLrc(e.GetProperty("syncedLyrics").GetString()!);
            if (lines.Count > 0) return new Lyrics(lines, true);
        }
        if (HasText(e, "plainLyrics"))
        {
            var lines = e.GetProperty("plainLyrics").GetString()!
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Select(l => new LyricLine(TimeSpan.Zero, l))
                .ToList();
            if (lines.Count > 0) return new Lyrics(lines, false);
        }
        if (e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True) return new Lyrics([], false, Instrumental: true);
        return null;
    }

    /// <summary>
    /// LRC to lines: "[mm:ss.xx]text" (also [mm:ss:xx] and [mm:ss]), several stamps on one line, tags like
    /// [ar:…] skipped; [offset:+250] moves every line earlier by 250 ms (negative: later).
    /// </summary>
    public static List<LyricLine> ParseLrc(string lrc)
    {
        var result = new List<LyricLine>();
        double offsetMs = 0;
        foreach (var raw in lrc.Split('\n'))
        {
            var off = OffsetTag().Match(raw);
            if (off.Success) { offsetMs = double.Parse(off.Groups[1].Value, CultureInfo.InvariantCulture); continue; }
            var stamps = TimeTag().Matches(raw);
            if (stamps.Count == 0) continue;
            var text = TimeTag().Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                var minutes = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                result.Add(new LyricLine(TimeSpan.FromSeconds(minutes * 60 + seconds), text));
            }
        }
        if (offsetMs != 0)
            for (int i = 0; i < result.Count; i++)
                result[i] = result[i] with { Time = TimeSpan.FromMilliseconds(Math.Max(0, result[i].Time.TotalMilliseconds - offsetMs)) };
        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    /// <summary>The line being sung at t (the last one that started at or before t), −1 before the first.</summary>
    public static int LineAt(IReadOnlyList<LyricLine> lines, TimeSpan t)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    // ------------------------------------------------------------------ disk cache

    private sealed record Stored(bool Found, bool Synced, bool Instrumental, List<double> Times, List<string> Texts, DateTime At);

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".json");

    private static (Lyrics? Lyrics, bool Hit)? FromDisk(string key)
    {
        try
        {
            var path = FileFor(key);
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
            if (s == null) return null;
            if (!s.Found) return DateTime.Now - s.At < TimeSpan.FromDays(3) ? (null, true) : null;   // ask again after a few days
            var lines = s.Times.Zip(s.Texts, (t, x) => new LyricLine(TimeSpan.FromMilliseconds(t), x)).ToList();
            return (new Lyrics(lines, s.Synced, s.Instrumental), true);
        }
        catch (Exception e) { Log.Write("lyrics cache read: " + e.Message); return null; }
    }

    private static void ToDisk(string key, Lyrics? l)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var s = new Stored(l != null, l?.Synced ?? false, l?.Instrumental ?? false,
                               l?.Lines.Select(x => x.Time.TotalMilliseconds).ToList() ?? [], l?.Lines.Select(x => x.Text).ToList() ?? [], DateTime.Now);
            var path = FileFor(key);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(s));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) { Log.Write("lyrics cache write: " + e.Message); }
    }

    /// <summary>
    /// One artist is the other, ignoring case, ё/е, spaces and punctuation ("Би-2" = "би 2"), and Cyrillic against
    /// Latin ("Анна Асти" = "ANNA ASTI"): Yandex and VK often spell an artist one way and LRCLIB the other.
    /// </summary>
    public static bool SameArtist(string a, string b)
    {
        static string N(string s) => new(s.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());
        static bool In(string x, string y) => x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
        string x = N(a), y = N(b);
        return In(x, y) || In(Latin(x), Latin(y));
    }

    private static string Latin(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
            sb.Append(c switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'ґ' => "g", 'д' => "d", 'е' => "e", 'є' => "ye", 'ж' => "zh",
                'з' => "z", 'и' => "i", 'і' => "i", 'ї' => "yi", 'й' => "y", 'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n",
                'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h", 'ц' => "ts",
                'ч' => "ch", 'ш' => "sh", 'щ' => "sch", 'ъ' or 'ь' => "", 'ы' => "y", 'э' => "e", 'ю' => "yu", 'я' => "ya",
                _ => c.ToString(),
            });
        // spellings the Latin side varies in: "kh"/"h", "j"/"y", "x"/"ks"
        return sb.Replace("kh", "h").Replace('j', 'y').Replace("x", "ks").ToString();
    }

    /// <summary>
    /// What players put around a song's name, taken away: "(Official Video)", "(feat. X)", "(prod. by Y)",
    /// "[Explicit]", "(OST …)", " - Remastered", emoji; "Artist - Song" and "Artist — Song" titles (YouTube, VK in
    /// a browser) are split into artist and song.
    /// </summary>
    public static (string artist, string title) Clean(string artist, string title)
    {
        title = NoEmoji(title); artist = NoEmoji(artist);
        var pipe = title.IndexOf(" | ", StringComparison.Ordinal);   // "Song | NCS Release"
        if (pipe > 0) title = title[..pipe];
        title = Junk().Replace(title, "").Trim();
        title = Extra().Replace(title, "").Trim();
        title = Featuring().Replace(title, "").Trim();               // "(feat. X)" confuses search
        title = VersionSuffix().Replace(title, "").Trim();   // "Song - Remastered 2011" -> "Song"
        artist = artist.Replace(" - Topic", "", StringComparison.OrdinalIgnoreCase).Trim();

        // YouTube or VK in a browser: artist = channel name, title = "Artist - Song" (or with a long dash)
        var m = TitleDash().Match(title);
        if (m.Success)
        {
            var left = title[..m.Index].Trim();
            var right = title[(m.Index + m.Length)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                artist = left;
                title = right;
            }
        }
        return (Spaces().Replace(artist, " ").Trim(), Spaces().Replace(title, " ").Trim());
    }

    private static string NoEmoji(string s) =>
        new(s.Where(c => !char.IsSurrogate(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.OtherSymbol && c != (char)0xFE0F).ToArray());   // FE0F: "show as emoji"

    private static string MainArtist(string artist)
    {
        var cut = MainArtistSplit().Split(artist);
        return cut.Length > 0 ? cut[0].Trim() : artist;
    }

    private static string E(string s) => Uri.EscapeDataString(s);

    [GeneratedRegex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]")]
    private static partial Regex TimeTag();

    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(official|video|audio|lyric|clip|клип|visuali[sz]er|remaster|\bmv\b|\bhd\b|4k)[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase)]
    private static partial Regex Junk();

    [GeneratedRegex(@"\s*[\(\[](?:prod\.?|produced|explicit|ost|саундтрек|из (?:к/ф|фильма|сериала))(?![a-zа-я])[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex TitleDash();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*[\(\[](?:feat\.?|ft\.?|featuring|при уч\.)\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s+-\s+[^-]*(remaster|live|version|edit|mix|mono|stereo|acoustic|demo)[^-]*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring|x|&)\s+|,\s*", RegexOptions.IgnoreCase)]
    private static partial Regex MainArtistSplit();
}
