using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class LyricsProviderFallbackTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(150);
    private const string PrimaryPlain = """{"plainLyrics":"plain source lyric"}""";
    private const string PrimarySynced = """{"syncedLyrics":"[00:02.30]primary"}""";
    private const string GoodLiriQo = """
        {"matchScore":0.99,"metadata":{"title":"A & B","artist":"Guest, Band","album":"Album","duration":150.4},
         "primary":{"provider":"unison_community","timed":[
           {"start":900,"text":"cue","isCue":true},
           {"start":2345,"end":3111,"text":"first\r\nline"},
           {"start":4000,"end":5000,"text":"second"}
        ]}}
        """;
    private const string GoodKaralyr = """
        {"trackName":"A & B","artistName":"Guest, Band","albumName":"Album","duration":150.1,
         "syncedLyrics":"[00:02.30]<00:02.30>Test <00:02.90>line\n[00:05.00]"}
        """;

    [Fact]
    public async Task TimedPrimaryNeverSendsTrackMetadataToBackups()
    {
        using var handler = new Mock((_, _) => (HttpStatusCode.OK, PrimarySynced));
        using var client = new HttpClient(handler);
        var found = await new LyricsService(client).LookupUncachedAsync("Band, Guest", "A & B", Duration, "Album");
        Assert.True(found.Complete);
        Assert.Equal("primary", Assert.Single(found.Lyrics!.Lines).Text);
        Assert.Equal("lrclib.net", Assert.Single(handler.Requests).Host);
    }

    [Fact]
    public async Task TimedLiriQoBeatsPlainPrimaryWithoutCallingKaralyr()
    {
        using var handler = new Mock((host, _) => (HttpStatusCode.OK, host == "lrclib.net" ? PrimaryPlain : GoodLiriQo));
        using var client = new HttpClient(handler);
        var found = await new LyricsService(client).LookupUncachedAsync("Band, Guest", "A & B", Duration, "Album");
        Assert.True(found.Complete);
        Assert.True(found.Lyrics!.Synced);
        Assert.Equal("first  line", found.Lyrics.Lines[0].Text);
        Assert.Equal(2345, found.Lyrics.Lines[0].Time.TotalMilliseconds);
        Assert.Equal("", found.Lyrics.Lines[^1].Text);
        Assert.Equal(5000, found.Lyrics.Lines[^1].Time.TotalMilliseconds);
        Assert.Equal(new[] { "lrclib.net", "api.liriqo-alfarrizi.my.id" }, handler.Requests.Select(r => r.Host));
        Assert.Contains("title=A%20%26%20B", handler.Requests[1].Query);
        Assert.Contains("fast=1", handler.Requests[1].Query);
    }

    [Fact]
    public async Task BlockedPrimaryFallsBackAndRateLimitIsPerProvider()
    {
        using var handler = new Mock((host, _) => host switch
        {
            "lrclib.net" => (HttpStatusCode.Forbidden, ""),
            "api.liriqo-alfarrizi.my.id" => (HttpStatusCode.TooManyRequests, ""),
            _ => (HttpStatusCode.OK, GoodKaralyr),
        });
        using var client = new HttpClient(handler);
        var service = new LyricsService(client);
        var found = await service.LookupUncachedAsync("Band, Guest", "A & B", Duration, "Album");
        Assert.True(found.Complete);
        Assert.Equal("Test line", found.Lyrics!.Lines[0].Text);
        Assert.Equal("One", handler.KaralyrClient!.Split('/')[0]);
        Assert.Equal(new[] { "lrclib.net", "api.liriqo-alfarrizi.my.id", "www.karalyr.com" }, handler.Requests.Select(r => r.Host));

        await service.LookupUncachedAsync("Band, Guest", "A & B", Duration, "Album");
        Assert.Equal("www.karalyr.com", handler.Requests[^1].Host);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task OutagesDoNotBecomeDefinitiveMissesAndPlainPrimaryRemainsUsable()
    {
        using var handler = new Mock((host, _) => host == "lrclib.net" ? (HttpStatusCode.OK, PrimaryPlain) : (HttpStatusCode.ServiceUnavailable, ""));
        using var client = new HttpClient(handler);
        var found = await new LyricsService(client).LookupUncachedAsync("Band, Guest", "A & B", Duration, "Album");
        Assert.False(found.Complete);
        Assert.False(found.Lyrics!.Synced);
        Assert.Equal("plain source lyric", Assert.Single(found.Lyrics.Lines).Text);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task MissingDurationDoesNotQueryBackups()
    {
        using var handler = new Mock((_, _) => (HttpStatusCode.OK, "[]"));
        using var client = new HttpClient(handler);
        var found = await new LyricsService(client).LookupUncachedAsync("Band, Guest", "A & B", TimeSpan.Zero, "Album");
        Assert.True(found.Complete);
        Assert.Null(found.Lyrics);
        Assert.All(handler.Requests, uri => Assert.Equal("lrclib.net", uri.Host));
    }

    [Fact]
    public void StrictMatchRejectsOtherRecordingsAndUntrustedTrackSources()
    {
        using var l = JsonDocument.Parse(GoodLiriQo);
        using var k = JsonDocument.Parse(GoodKaralyr);
        Assert.NotNull(LyricsService.ParseLiriQo(l.RootElement, "Band, Guest", "A & B", 150, "Album"));
        Assert.Null(LyricsService.ParseLiriQo(l.RootElement, "Band", "A & B", 150, "Album"));
        Assert.Null(LyricsService.ParseLiriQo(l.RootElement, "Band, Guest", "A & B", 150, "Other"));
        Assert.Null(LyricsService.ParseKaralyr(k.RootElement, "Band, Guest", "A & B - Live", 150, "Album"));
        Assert.Null(LyricsService.ParseKaralyr(k.RootElement, "Band, Guest", "A & B", 153, "Album"));
        using var lowConfidence = JsonDocument.Parse(GoodLiriQo.Replace("0.99", "0.95"));
        Assert.Null(LyricsService.ParseLiriQo(lowConfidence.RootElement, "Band, Guest", "A & B", 150, "Album"));
        using var privateProvider = JsonDocument.Parse(GoodLiriQo.Replace("unison_community", "private_streaming"));
        Assert.Null(LyricsService.ParseLiriQo(privateProvider.RootElement, "Band, Guest", "A & B", 150, "Album"));
        using var backwards = JsonDocument.Parse(GoodLiriQo.Replace("4000", "1200"));
        Assert.Null(LyricsService.ParseLiriQo(backwards.RootElement, "Band, Guest", "A & B", 150, "Album"));
        Assert.Equal("A & B - Live", LyricsService.ConservativeTitle("A & B - Live", "Band", "A & B"));
        Assert.Equal("A & B (Remastered)", LyricsService.ConservativeTitle("Band - A & B (Remastered)", "Band", "A & B"));
    }

    [Fact]
    public async Task UnexpectedLargeBodiesAreNotCachedAsMisses()
    {
        using var handler = new Mock((host, _) => host switch
        {
            "lrclib.net" => (HttpStatusCode.NotFound, ""),
            "api.liriqo-alfarrizi.my.id" => (HttpStatusCode.OK, new string('x', 512 * 1024 + 1)),
            _ => (HttpStatusCode.NotFound, ""),
        });
        using var client = new HttpClient(handler);
        var found = await new LyricsService(client).LookupUncachedAsync("Band", "Song", Duration, "");
        Assert.Null(found.Lyrics);
        Assert.False(found.Complete);
        Assert.Equal("www.karalyr.com", handler.Requests[^1].Host);
    }

    private sealed class Mock(Func<string, string, (HttpStatusCode Status, string Body)> produce) : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];
        internal string? KaralyrClient;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Assert.Equal("https", uri.Scheme);
            Assert.Null(request.Headers.Authorization);
            Requests.Add(uri);
            if (request.Headers.TryGetValues("X-Karalyr-Client", out var values)) KaralyrClient = Assert.Single(values);
            var (status, body) = produce(uri.Host, uri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
