using System.Buffers;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed partial class LyricsService
{
    private const int MaxProviderBytes = 512 * 1024;
    private const int MaxFallbackLines = 1000;
    private const int MaxLineLength = 2048;
    private const int MaxLyricLength = 120000;
    private const string LiriQoEndpoint = "https://api.liriqo-alfarrizi.my.id/v1/lyrics";
    private const string KaralyrEndpoint = "https://www.karalyr.com/api/get";

    internal readonly record struct LookupResult(Lyrics? Lyrics, bool Complete);
    private sealed class ProviderState
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal DateTimeOffset RetryAt;
    }

    private readonly ProviderState _lrclibState = new(), _liriQoState = new(), _karalyrState = new();

    internal async Task<LookupResult> LookupUncachedAsync(string artist, string title, TimeSpan duration, string album, string? backupTitle = null)
    {
        var primary = await FindPrimaryAsync(artist, title, duration, album).ConfigureAwait(false);
        title = backupTitle ?? title;
        if (primary.Lyrics is { Synced: true } || !CanUseFallbacks(artist, title, duration, album)) return primary;

        // Only a vetted, time-synced backup can supersede an ordinary LRCLIB result.
        int seconds = (int)Math.Round(duration.TotalSeconds);
        string length = seconds.ToString(CultureInfo.InvariantCulture);
        var liriQo = await FindFallbackAsync(_liriQoState,
            $"{LiriQoEndpoint}?title={E(title)}&artist={E(artist)}{(album.Length == 0 ? "" : $"&album={E(album)}")}&duration={length}&fast=1",
            doc => ParseLiriQo(doc, artist, title, seconds, album), TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        if (liriQo.Lyrics != null) return liriQo;

        var karalyr = await FindFallbackAsync(_karalyrState,
            $"{KaralyrEndpoint}?track_name={E(title)}&artist_name={E(artist)}{(album.Length == 0 ? "" : $"&album_name={E(album)}")}&duration={length}",
            doc => ParseKaralyr(doc, artist, title, seconds, album), TimeSpan.FromSeconds(3), karalyr: true).ConfigureAwait(false);
        if (karalyr.Lyrics != null) return karalyr;
        return new(primary.Lyrics, primary.Complete && liriQo.Complete && karalyr.Complete);
    }

    private static bool CanUseFallbacks(string artist, string title, TimeSpan duration, string album) =>
        Math.Round(duration.TotalSeconds) is >= 1 and <= 3600 && artist.Length is > 0 and <= 240
        && title.Length is > 0 and <= 240 && album.Length <= 240;

    private async Task<LookupResult> FindFallbackAsync(ProviderState state, string url, Func<JsonElement, Lyrics?> parse,
        TimeSpan budget, bool karalyr = false)
    {
        if (!state.Gate.Wait(0)) return new(null, false);
        try
        {
            if (DateTimeOffset.UtcNow < state.RetryAt) return new(null, false);
            using var timeout = new CancellationTokenSource(budget);
            using var doc = await FetchDocumentAsync(state, url, timeout.Token, karalyr).ConfigureAwait(false);
            return new(doc == null ? null : parse(doc.RootElement), true);
        }
        catch (Exception e) when (IsProviderFailure(e)) { return new(null, false); }
        finally { state.Gate.Release(); }
    }

    private static bool IsProviderFailure(Exception e) =>
        e is HttpRequestException or IOException or OperationCanceledException or JsonException or FormatException or ArgumentException or OverflowException;

    private async Task<JsonDocument?> FetchDocumentAsync(ProviderState state, string url, CancellationToken token, bool karalyr = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (karalyr) request.Headers.TryAddWithoutValidation("X-Karalyr-Client", ClientName);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        if (status is 403 or 429 or >= 500)
        {
            var now = DateTimeOffset.UtcNow;
            var delay = response.Headers.RetryAfter?.Delta
                ?? (response.Headers.RetryAfter?.Date is { } date ? date - now : TimeSpan.FromMinutes(2));
            state.RetryAt = now + TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 1, 900));
        }
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxProviderBytes) throw new JsonException("Lyrics response exceeds the limit.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var body = new MemoryStream();
        var rented = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(rented.AsMemory(0, 8192), token).ConfigureAwait(false);
                if (read == 0) break;
                if (body.Length + read > MaxProviderBytes) throw new JsonException("Lyrics response exceeds the limit.");
                body.Write(rented, 0, read);
            }
            return JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length), new JsonDocumentOptions { MaxDepth = 32 });
        }
        finally { ArrayPool<byte>.Shared.Return(rented, clearArray: true); }
    }

    internal static Lyrics? ParseLiriQo(JsonElement root, string artist, string title, int seconds, string album)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Unexpected LiriQo response.");
        if (!root.TryGetProperty("metadata", out var meta) || meta.ValueKind != JsonValueKind.Object) return null;
        if (!TryNumber(root, "matchScore", out double score) || score is < 0.96 or > 1
            || !RecordingMatches(meta, "title", "artist", "album", artist, title, seconds, album)) return null;

        if (root.TryGetProperty("primary", out var primary) && LiriQoTimed(primary, seconds) is { } preferred) return preferred;
        if (root.TryGetProperty("tracks", out var tracks) && tracks.ValueKind == JsonValueKind.Array)
            foreach (var track in tracks.EnumerateArray().Take(15))
                if (LiriQoTimed(track, seconds) is { } result) return result;
        return null;
    }

    private static Lyrics? LiriQoTimed(JsonElement track, int seconds)
    {
        if (track.ValueKind != JsonValueKind.Object || Text(track, "provider") is not ("unison_community" or "lrclib")
            || !track.TryGetProperty("timed", out var timed) || timed.ValueKind != JsonValueKind.Array
            || timed.GetArrayLength() is 0 or > MaxFallbackLines) return null;

        var lines = new List<LyricLine>(timed.GetArrayLength() + 1);
        long previous = -1, ending = -1, max = (seconds + 2L) * 1000;
        int textLength = 0;
        foreach (var line in timed.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object || True(line, "isCue") || True(line, "isInstrumental")) continue;
            var text = Text(line, "text");
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (text.Length > MaxLineLength || !TryMillis(line, "start", out long start) || start < 0 || start < previous || start > max)
                return null;
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if ((textLength += text.Length) > MaxLyricLength) return null;
            lines.Add(new LyricLine(TimeSpan.FromMilliseconds(start), text));
            previous = start;
            ending = TryMillis(line, "end", out long end) && end > start && end <= max ? end : -1;
        }
        if (lines.Count == 0) return null;
        if (ending > previous) lines.Add(new LyricLine(TimeSpan.FromMilliseconds(ending), ""));
        return new Lyrics(lines, Synced: true);
    }

    internal static Lyrics? ParseKaralyr(JsonElement root, string artist, string title, int seconds, string album)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Unexpected Karalyr response.");
        if (True(root, "instrumental") || !RecordingMatches(root, "trackName", "artistName", "albumName", artist, title, seconds, album))
            return null;
        var lrc = Text(root, "syncedLyrics");
        if (lrc.Length is 0 or > MaxLyricLength) return null;
        var lines = ParseLrc(WordTimeTag().Replace(lrc, ""));
        return lines.Count is > 0 and <= MaxFallbackLines
            && lines.All(l => l.Time.TotalSeconds <= seconds + 2 && l.Text.Length <= MaxLineLength)
            && lines.Any(l => !string.IsNullOrWhiteSpace(l.Text))
            ? new Lyrics(lines, Synced: true) : null;
    }

    private static bool RecordingMatches(JsonElement row, string titleKey, string artistKey, string albumKey,
        string artist, string title, int seconds, string album)
    {
        if (seconds is <= 0 or > 3600 || !TryNumber(row, "duration", out double duration)
            || duration <= 0 || Math.Abs(duration - seconds) > 2) return false;
        string rowTitle = Text(row, titleKey), rowArtist = Text(row, artistKey), rowAlbum = Text(row, albumKey);
        if (rowTitle.Length is 0 or > 240 || rowArtist.Length is 0 or > 240 || rowAlbum.Length > 240) return false;
        string expected = NormalizeMetadata(DisplayTitleTag().Replace(title, ""));
        if (expected.Length == 0 || NormalizeMetadata(DisplayTitleTag().Replace(rowTitle, "")) != expected) return false;
        string a = NormalizeMetadata(artist), b = NormalizeMetadata(rowArtist);
        if (a.Length == 0 || b.Length == 0 || (a != b && !Credits(a).SequenceEqual(Credits(b), StringComparer.Ordinal))) return false;
        return album.Length == 0 || rowAlbum.Length == 0 || NormalizeMetadata(album) == NormalizeMetadata(rowAlbum);
    }

    private static string NormalizeMetadata(string text)
    {
        string clean = text.Normalize(NormalizationForm.FormKC).Replace('\u2019', '\'').Replace('\u2018', '\'')
            .Replace('\u201c', '"').Replace('\u201d', '"').Replace('\u2014', '-').Replace('\u2013', '-')
            .Replace('\u2212', '-').Replace('\u2011', '-').Replace("\u200b", "").Replace("\ufeff", "");
        return Spaces().Replace(DashSpace().Replace(clean, "-").Trim().ToUpperInvariant().Replace('\u0401', '\u0415'), " ");
    }

    private static IEnumerable<string> Credits(string artist) => CreditSeparator().Split(artist).Select(a => a.Trim())
        .Where(a => a.Length != 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private static string Text(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static bool True(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
    private static bool TryNumber(JsonElement obj, string key, out double n)
    {
        n = 0;
        return obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out n) && double.IsFinite(n);
    }
    private static bool TryMillis(JsonElement obj, string key, out long n)
    {
        n = 0;
        return obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out n);
    }

    [GeneratedRegex(@"<\d{1,3}:[0-5]\d(?:[.,:]\d{1,3})?>", RegexOptions.CultureInvariant)]
    private static partial Regex WordTimeTag();
    [GeneratedRegex(@"\s*[\(\[]\s*(?:explicit|\u043c\u0430\u0442|18\+)\s*[\)\]]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisplayTitleTag();
    [GeneratedRegex(@"\s*-\s*", RegexOptions.CultureInvariant)]
    private static partial Regex DashSpace();
    [GeneratedRegex(@"(?:\s*[,;\u2022]\s*|\s+(?:&|\u00d7|\u0438)\s+|\s+\b(?:feat|ft)\.?\s+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreditSeparator();
}
