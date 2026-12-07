using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lyrics;

internal sealed record LyricLine(TimeSpan Time, string Text);

internal sealed class LyricsResult
{
    public List<LyricLine>? Synced { get; set; }
    public string[]? Plain { get; set; }
    public bool Instrumental { get; set; }
    public bool NotFound { get; set; }

    /// <summary>Ağ hatası vb. (önbelleğe yazılmaz, sonra tekrar denenir).</summary>
    public string? Error { get; set; }
}

/// <summary>
/// Sözleri LRCLIB'den (https://lrclib.net — ücretsiz, açık, zaman damgalı söz veritabanı) alır
/// ve %LOCALAPPDATA%\Lyrics\cache altında önbelleğe yazar.
/// </summary>
internal sealed partial class LyricsProvider
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly TimeSpan NotFoundRetry = TimeSpan.FromDays(1);

    /// <summary>Arama mantığı değişince eski "bulunamadı" kayıtlarını geçersiz kılmak için.</summary>
    private const int CacheVersion = 2;

    private static string CacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lyrics", "cache");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { BaseAddress = new Uri("https://lrclib.net/"), Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LyricsOverlay/1.0");
        return c;
    }

    public async Task<LyricsResult> GetAsync(TrackInfo track, CancellationToken ct)
    {
        string cacheFile = CachePath(track);
        var cached = ReadCache(cacheFile);
        if (cached != null) return cached;

        LyricsResult result;
        try
        {
            result = await FetchAsync(track, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LyricsResult { Error = ex.Message };
        }

        WriteCache(cacheFile, result);
        return result;
    }

    public void Forget(TrackInfo track)
    {
        try { File.Delete(CachePath(track)); } catch { }
    }

    // ---------- LRCLIB ----------

    private async Task<LyricsResult> FetchAsync(TrackInfo t, CancellationToken ct)
    {
        string artist = t.Artist;
        string mainArtist = MainArtist(t.Artist);
        string title = t.Title;
        string cleanTitle = CleanTitle(t.Title);

        // 1) Tam eşleşme (süre ile)
        var exact = await GetExactAsync(title, artist, t.Album, t.DurationSec, ct)
                    ?? (cleanTitle != title || mainArtist != artist
                        ? await GetExactAsync(cleanTitle, mainArtist, t.Album, t.DurationSec, ct)
                        : null);
        // Tam eşleşmede zamanlı söz varsa ya da şarkı enstrümantalse doğrudan kullan.
        if (exact != null && (Str(exact.Value, "syncedLyrics") != null || Bool(exact.Value, "instrumental")))
            return ToResult(exact.Value);

        // 2) Arama: zamanlı sözü olan ve süresi en yakın sonucu seç (başka bir kayıtta zamanlı sürüm olabilir)
        var best = await SearchAsync(cleanTitle, mainArtist, t.DurationSec, ct);
        if (best != null && Str(best.Value, "syncedLyrics") != null) return ToResult(best.Value);

        // 3) Zamanlı sürüm yok: zamanlamasız sözlerle yetin
        if (exact != null && HasContent(exact.Value)) return ToResult(exact.Value);
        if (best != null) return ToResult(best.Value);
        return new LyricsResult { NotFound = true };
    }

    private static bool HasContent(JsonElement e) =>
        Str(e, "syncedLyrics") != null || Str(e, "plainLyrics") != null || Bool(e, "instrumental");

    private async Task<JsonElement?> GetExactAsync(string title, string artist, string album, double duration, CancellationToken ct)
    {
        var q = new StringBuilder("api/get?");
        q.Append("track_name=").Append(Uri.EscapeDataString(title));
        q.Append("&artist_name=").Append(Uri.EscapeDataString(artist));
        if (!string.IsNullOrWhiteSpace(album)) q.Append("&album_name=").Append(Uri.EscapeDataString(album));
        if (duration > 0) q.Append("&duration=").Append(((int)Math.Round(duration)).ToString(CultureInfo.InvariantCulture));

        using var resp = await Http.GetAsync(q.ToString(), ct);
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.Clone();
    }

    private async Task<JsonElement?> SearchAsync(string title, string artist, double duration, CancellationToken ct)
    {
        string url = $"api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        using var resp = await Http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

        JsonElement? best = null;
        double bestScore = double.MaxValue;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            bool synced = Str(e, "syncedLyrics") != null;
            bool plain = Str(e, "plainLyrics") != null;
            if (!synced && !plain) continue;

            double d = e.TryGetProperty("duration", out var dur) && dur.ValueKind == JsonValueKind.Number ? dur.GetDouble() : 0;
            double diff = duration > 0 && d > 0 ? Math.Abs(d - duration) : 5;
            if (duration > 0 && d > 0 && diff > 25) continue; // çok farklı süre: başka sürüm
            double score = diff + (synced ? 0 : 1000);
            if (score < bestScore)
            {
                bestScore = score;
                best = e.Clone();
            }
        }
        return best;
    }

    private static LyricsResult ToResult(JsonElement e)
    {
        var synced = Str(e, "syncedLyrics");
        if (synced != null)
        {
            var lines = ParseLrc(synced);
            if (lines.Count > 0) return new LyricsResult { Synced = lines };
        }

        var plain = Str(e, "plainLyrics");
        if (plain != null)
        {
            var lines = plain.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            if (lines.Length > 0) return new LyricsResult { Plain = lines };
        }

        if (Bool(e, "instrumental")) return new LyricsResult { Instrumental = true };
        return new LyricsResult { NotFound = true };
    }

    // ---------- LRC ayrıştırma ----------

    [GeneratedRegex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex TimeTag();

    public static List<LyricLine> ParseLrc(string lrc)
    {
        var list = new List<LyricLine>();
        foreach (var raw in lrc.Replace("\r", "").Split('\n'))
        {
            var matches = TimeTag().Matches(raw);
            if (matches.Count == 0) continue;
            string text = TimeTag().Replace(raw, "").Trim();
            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int ms = 0;
                if (m.Groups[3].Success)
                {
                    string f = m.Groups[3].Value;
                    ms = int.Parse(f, CultureInfo.InvariantCulture) * (f.Length == 1 ? 100 : f.Length == 2 ? 10 : 1);
                }
                list.Add(new LyricLine(new TimeSpan(0, 0, min, sec, ms), text));
            }
        }
        list.Sort((a, b) => a.Time.CompareTo(b.Time));
        return list;
    }

    // ---------- Başlık temizleme ----------

    [GeneratedRegex(@"\s*[\(\[](feat\.?|ft\.?|with|remaster|remastered|live|radio edit|mono|stereo|\d{4} remaster)[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Decorations();

    public static string CleanTitle(string title)
    {
        string t = Decorations().Replace(title, "");
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) t = t[..dash]; // "Şarkı - Remastered 2011" vb.
        return t.Trim();
    }

    public static string MainArtist(string artist)
    {
        foreach (var sep in new[] { ", ", " & ", " feat", " ft.", " x ", ";" })
        {
            int i = artist.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
            if (i > 0) artist = artist[..i];
        }
        return artist.Trim();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    // ---------- Önbellek ----------

    private sealed class CacheEntry
    {
        public int Version { get; set; }
        public DateTime Saved { get; set; }
        public bool NotFound { get; set; }
        public bool Instrumental { get; set; }
        public List<long[]>? SyncedTimes { get; set; }   // ms
        public List<string>? SyncedTexts { get; set; }
        public string[]? Plain { get; set; }
    }

    private static string CachePath(TrackInfo t)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(t.Key.ToLowerInvariant())));
        return Path.Combine(CacheDir, hash + ".json");
    }

    private static LyricsResult? ReadCache(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var e = JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(file));
            if (e == null) return null;
            if (e.NotFound)
                return e.Version >= CacheVersion && DateTime.UtcNow - e.Saved < NotFoundRetry ? new LyricsResult { NotFound = true } : null;
            if (e.Instrumental) return new LyricsResult { Instrumental = true };
            if (e.SyncedTimes != null && e.SyncedTexts != null && e.SyncedTimes.Count == e.SyncedTexts.Count)
                return new LyricsResult
                {
                    Synced = e.SyncedTimes.Select((t, i) => new LyricLine(TimeSpan.FromMilliseconds(t[0]), e.SyncedTexts[i])).ToList()
                };
            if (e.Plain != null) return new LyricsResult { Plain = e.Plain };
        }
        catch { }
        return null;
    }

    private static void WriteCache(string file, LyricsResult r)
    {
        if (r.Error != null) return;
        try
        {
            Directory.CreateDirectory(CacheDir);
            var e = new CacheEntry
            {
                Version = CacheVersion,
                Saved = DateTime.UtcNow,
                NotFound = r.NotFound,
                Instrumental = r.Instrumental,
                SyncedTimes = r.Synced?.Select(l => new[] { (long)l.Time.TotalMilliseconds }).ToList(),
                SyncedTexts = r.Synced?.Select(l => l.Text).ToList(),
                Plain = r.Plain,
            };
            File.WriteAllText(file, JsonSerializer.Serialize(e));
        }
        catch { }
    }
}
