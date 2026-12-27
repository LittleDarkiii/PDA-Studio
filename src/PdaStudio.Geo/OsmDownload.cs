using PdaStudio.Text;
using System.Globalization;
using System.Net;

namespace PdaStudio.Geo;

/// <summary>
/// The data of an area from the public Overpass server of OpenStreetMap, in three requests one after the other.
/// What arrives is kept as it came, so that an area is only ever fetched once.
/// </summary>
public sealed class OsmDownload : IDisposable
{
    private static readonly (string File, string Name, string Query)[] Groups =
    [
        ("verkehr", L.T("Verkehrswege"), "way[highway];"),
        ("gebaeude", L.T("Gebäude"), "way[building];relation[building];"),
        ("natur", L.T("Gewässer und Flächen"),
            "way[waterway];way[natural~\"^(water|wood|scrub|heath|grassland|wetland)$\"];relation[natural~\"^(water|wood)$\"];"
            + "way[landuse];relation[landuse];relation[boundary=administrative][admin_level~\"^(8|9|10)$\"];"),
    ];

    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly TimeSpan _pause;

    public OsmDownload(string cacheFolder, string version, HttpMessageHandler? handler = null, TimeSpan? pause = null)
    {
        _folder = Path.Combine(cacheFolder, "OSM");
        _pause = pause ?? TimeSpan.FromSeconds(20);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(5);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PDAStudio/{version}");
    }

    public void Dispose() => _http.Dispose();

    private string Folder(MapArea area) => Path.Combine(_folder,
        string.Create(CultureInfo.InvariantCulture, $"{area.Centre.Lat:0.00000}_{area.Centre.Lon:0.00000}_{area.TerrainSize}"));

    public bool Has(MapArea area) => Groups.All(g => File.Exists(Path.Combine(Folder(area), g.File + ".json")));

    /// <param name="fresh">Ask the server even if the area is already here.</param>
    public async Task<GeoData> Load(MapArea area, bool fresh, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var folder = Folder(area);
        Directory.CreateDirectory(folder);
        var corners = area.Corners(area.TerrainSize);
        var box = string.Create(CultureInfo.InvariantCulture,
            $"{corners.Min(c => c.Lat):0.000000},{corners.Min(c => c.Lon):0.000000},{corners.Max(c => c.Lat):0.000000},{corners.Max(c => c.Lon):0.000000}");
        var features = new List<GeoFeature>();
        var oldest = DateTime.MaxValue;
        // new answers replace the old ones only when all of them are complete
        var arrived = new List<(string Part, string Path)>();
        try
        {
            for (int i = 0; i < Groups.Length; i++)
            {
                var (file, name, query) = Groups[i];
                var path = Path.Combine(folder, file + ".json");
                var source = path;
                if (fresh || !File.Exists(path))
                {
                    source = path + ".teil";
                    arrived.Add((source, path));
                    await Fetch($"[out:json][timeout:180][bbox:{box}];({query});out geom;", source, $"{i + 1}/3 {name}", progress, cancel);
                }
                progress?.Report(L.F($"{i + 1}/3 {name}: wird gelesen …"));
                await using var stream = File.OpenRead(source);
                features.AddRange(await Task.Run(() => OsmData.FromOverpass(stream), cancel));
                var time = File.GetLastWriteTime(source);
                if (time < oldest) oldest = time;
            }
            foreach (var (part, path) in arrived) File.Move(part, path, overwrite: true);
        }
        finally
        {
            foreach (var (part, _) in arrived) if (File.Exists(part)) File.Delete(part);
        }
        cancel.ThrowIfCancellationRequested();
        return await Task.Run(() => GeoData.Build(area, features, L.F($"OpenStreetMap, geladen am {oldest:dd.MM.yyyy}")), cancel);
    }

    private async Task Fetch(string query, string target, string label, IProgress<string>? progress, CancellationToken cancel)
    {
        for (int attempt = 1; ; attempt++)
        {
            progress?.Report(L.F($"{label}: warte auf den Server …"));
            using var content = new FormUrlEncodedContent([new("data", query)]);
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://overpass-api.de/api/interpreter") { Content = content };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (response.IsSuccessStatusCode)
            {
                await using var from = await response.Content.ReadAsStreamAsync(cancel);
                await using var to = File.Create(target);
                var buffer = new byte[81920];
                long total = 0;
                for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0; total += read)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                    progress?.Report($"{label}: {(total + read) / 1048576.0:0.0} MB");
                }
                return;
            }
            bool busy = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
            if (!busy || attempt == 3)
                throw new HttpRequestException(busy
                    ? L.T("Der freie OpenStreetMap-Server ist gerade überlastet. Bitte später noch einmal, oder lade eine .osm-Datei.")
                    : L.F($"Der OpenStreetMap-Server antwortet mit Fehler {(int)response.StatusCode}."), null, response.StatusCode);
            progress?.Report(L.F($"{label}: Server ausgelastet, neuer Versuch in {(_pause * attempt).TotalSeconds:0} s …"));
            await Task.Delay(_pause * attempt, cancel);
        }
    }
}
