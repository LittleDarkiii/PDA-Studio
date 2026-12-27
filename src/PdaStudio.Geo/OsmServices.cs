using PdaStudio.Text;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PdaStudio.Geo;

public sealed record FoundPlace(string Name, GeoPoint Point);

/// <summary>
/// The two free services of OpenStreetMap the map view uses, within their rules:
/// https://operations.osmfoundation.org/policies/tiles/ (only what is looked at, kept in a cache, the program names itself)
/// https://operations.osmfoundation.org/policies/nominatim/ (a search only when asked, at most one request a second, kept).
/// </summary>
public sealed class OsmServices : IDisposable
{
    public static string Attribution => L.T("© OpenStreetMap-Mitwirkende");

    private static readonly SemaphoreSlim SearchGate = new(1);
    private static DateTime _lastSearch;
    private readonly HttpClient _http;
    private readonly string _cache;
    private readonly SemaphoreSlim _downloads = new(2);        // no more connections than a browser opens
    private readonly ConcurrentDictionary<string, List<FoundPlace>> _found = new();

    public OsmServices(string cacheFolder, string version, HttpMessageHandler? handler = null)
    {
        _cache = cacheFolder;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PDAStudio/{version}");
    }

    public void Dispose() => _http.Dispose();

    public string TilePath(int zoom, int x, int y) => Path.Combine(_cache, "Kacheln", $"{zoom}", $"{x}", $"{y}.png");

    /// <summary>A map tile, from the cache while it is fresh. <paramref name="wanted"/> is asked before anything is loaded.</summary>
    public async Task<byte[]?> Tile(int zoom, int x, int y, Func<bool> wanted, CancellationToken cancel = default)
    {
        var path = TilePath(zoom, x, y);
        var old = new FileInfo(path);
        // the time of the file is the time until which the tile counts as fresh
        if (old.Exists && old.LastWriteTimeUtc > DateTime.UtcNow) return await File.ReadAllBytesAsync(path, cancel);
        await _downloads.WaitAsync(cancel);
        try
        {
            if (!wanted()) return null;
            using var response = await _http.GetAsync($"https://tile.openstreetmap.org/{zoom}/{x}/{y}.png", cancel);
            Refused(response, L.T("Der Kartendienst von OpenStreetMap"));
            var data = await response.Content.ReadAsByteArrayAsync(cancel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, data, cancel);
            var keep = response.Headers.CacheControl?.MaxAge is { } age && age > TimeSpan.FromDays(7) ? age : TimeSpan.FromDays(7);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow + keep);
            return data;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && old.Exists && !cancel.IsCancellationRequested)
        {
            return await File.ReadAllBytesAsync(path, cancel);      // an old picture is better than none
        }
        finally { _downloads.Release(); }
    }

    public async Task<List<FoundPlace>> Search(string text, CancellationToken cancel = default)
    {
        text = text.Trim();
        if (text.Length == 0) return [];
        var file = Path.Combine(_cache, "Suche", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant())))[..24] + ".json");
        if (_found.TryGetValue(file, out var known)) return known;
        if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-30))
            return _found[file] = Places(await File.ReadAllTextAsync(file, cancel));

        await SearchGate.WaitAsync(cancel);
        string json;
        try
        {
            var wait = _lastSearch.AddSeconds(1.1) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
            _lastSearch = DateTime.UtcNow;
            using var response = await _http.GetAsync(
                "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=8&accept-language=de&q=" + Uri.EscapeDataString(text), cancel);
            Refused(response, L.T("Die Ortssuche von OpenStreetMap"));
            json = await response.Content.ReadAsStringAsync(cancel);
        }
        finally { SearchGate.Release(); }
        var places = Places(json);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, json, cancel);
        return _found[file] = places;
    }

    public static List<FoundPlace> Places(string json)
    {
        using var document = JsonDocument.Parse(json);
        var places = new List<FoundPlace>();
        foreach (var e in document.RootElement.EnumerateArray())
            if (double.TryParse(e.GetProperty("lat").GetString(), CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(e.GetProperty("lon").GetString(), CultureInfo.InvariantCulture, out var lon))
                places.Add(new FoundPlace(e.GetProperty("display_name").GetString() ?? "?", new GeoPoint(lat, lon)));
        return places;
    }

    private static void Refused(HttpResponseMessage response, string who)
    {
        if (response.IsSuccessStatusCode) return;
        var why = response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => L.T("hat zu viele Anfragen gezählt. Bitte etwas warten."),
            HttpStatusCode.Forbidden => L.T("hat die Anfrage abgelehnt."),
            >= HttpStatusCode.InternalServerError => L.T("ist gerade überlastet oder gestört. Bitte später noch einmal."),
            _ => L.F($"antwortet mit Fehler {(int)response.StatusCode}."),
        };
        throw new HttpRequestException($"{who} {why}", null, response.StatusCode);
    }
}
