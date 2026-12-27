using PdaStudio.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PdaStudio.Geo;

/// <summary>
/// Real heights in metres above sea level over the square of the height model: <see cref="Side"/> points per side,
/// edges included, row by row from north to south.
/// </summary>
public sealed class ElevationModel
{
    public required MapArea Area { get; init; }
    public required float[] Heights { get; init; }
    public required string Source { get; init; }
    /// <summary>Metres between the values of the source; finer points are calculated between them.</summary>
    public required double Resolution { get; init; }
    public required string Recorded { get; init; }
    public required DateTime Loaded { get; init; }
    /// <summary>The line that names the source, for whoever publishes a map.</summary>
    public string Credit { get; init; } = "";

    public int Side => (int)Math.Round(Math.Sqrt(Heights.Length));
    public double Spacing => Area.TerrainSize / (double)(Side - 1);

    /// <summary>A detailed model is kept as it was calculated, so it opens again without its files.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var to = new BinaryWriter(File.Create(path + ".teil")))
        {
            to.Write(Source); to.Write(Recorded); to.Write(Credit); to.Write(Resolution); to.Write(Loaded.Ticks); to.Write(Heights.Length);
            var bytes = new byte[Heights.Length * 4];
            Buffer.BlockCopy(Heights, 0, bytes, 0, bytes.Length);
            to.Write(bytes);
        }
        File.Move(path + ".teil", path, overwrite: true);
    }

    public static ElevationModel Open(string path, MapArea area)
    {
        using var from = new BinaryReader(File.OpenRead(path));
        string source = from.ReadString(), recorded = from.ReadString(), credit = from.ReadString();
        double resolution = from.ReadDouble();
        var loaded = new DateTime(from.ReadInt64());
        int count = from.ReadInt32();
        if (count is < 4 or > 4097 * 4097) throw new InvalidDataException(L.T("Die gespeicherten Höhen sind beschädigt."));
        var bytes = from.ReadBytes(count * 4);
        if (bytes.Length != count * 4) throw new InvalidDataException(L.T("Die gespeicherten Höhen sind unvollständig."));
        var heights = new float[count];
        Buffer.BlockCopy(bytes, 0, heights, 0, bytes.Length);
        return new ElevationModel
        {
            Area = area, Heights = heights, Source = source, Recorded = recorded, Credit = credit, Resolution = resolution, Loaded = loaded,
        };
    }
    public float Lowest => Heights.Min();
    public float Highest => Heights.Max();
    public double Mean => Heights.Average(h => (double)h);

    /// <summary>Height at a place in metres from the centre (X east, Z south).</summary>
    public float At(double x, double z)
    {
        int n = Side;
        double spacing = Area.TerrainSize / (double)(n - 1);
        double fx = Math.Clamp((x + Area.TerrainSize / 2.0) / spacing, 0, n - 1), fz = Math.Clamp((z + Area.TerrainSize / 2.0) / spacing, 0, n - 1);
        int x0 = Math.Min((int)fx, n - 2), z0 = Math.Min((int)fz, n - 2);
        float tx = (float)(fx - x0), tz = (float)(fz - z0);
        float top = Heights[z0 * n + x0] * (1 - tx) + Heights[z0 * n + x0 + 1] * tx;
        float bottom = Heights[(z0 + 1) * n + x0] * (1 - tx) + Heights[(z0 + 1) * n + x0 + 1] * tx;
        return top * (1 - tz) + bottom * tz;
    }

    /// <summary>
    /// How the real heights go into a map: the game counts from 0 up to heightScale, so a map stores
    /// "height minus offset". The usual heightScale of 255 is kept while the land fits into it.
    /// </summary>
    public (float Offset, float HeightScale) ForGame()
    {
        float offset = MathF.Floor(Lowest) - 5, top = Highest - offset;
        return (offset, top <= 250 ? 255 : MathF.Ceiling((top + 5) / 5) * 5);
    }
}

/// <summary>Copernicus DEM GLO-30 from the open data store at AWS; only the parts around the map are fetched.</summary>
public sealed class CopernicusDem : IDisposable
{
    public const int Points = 1025;
    public static string SourceName => L.T("Copernicus DEM GLO-30 (ESA), Oberflächenmodell");
    public static string Credit => L.T("Höhen: Copernicus DEM GLO-30, © DLR e.V. 2010-2014 und © Airbus Defence and Space GmbH 2014-2018, ")
                                 + L.T("bereitgestellt im Rahmen von COPERNICUS durch die Europäische Union und die ESA.");

    private readonly HttpClient _http;
    private readonly string _folder;
    private long _received;

    public CopernicusDem(string cacheFolder, string version, HttpMessageHandler? handler = null)
    {
        _folder = Path.Combine(cacheFolder, "Hoehen");
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(60);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PDAStudio/{version}");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The name of the file that covers one degree, after its south-west corner.</summary>
    public static string TileName(int lat, int lon) =>
        string.Create(CultureInfo.InvariantCulture,
            $"Copernicus_DSM_COG_10_{(lat < 0 ? 'S' : 'N')}{Math.Abs(lat):00}_00_{(lon < 0 ? 'W' : 'E')}{Math.Abs(lon):000}_00_DEM");

    private string Kept(MapArea area) => Path.Combine(_folder, "Karten",
        string.Create(CultureInfo.InvariantCulture, $"{area.Centre.Lat:0.00000}_{area.Centre.Lon:0.00000}_{area.TerrainSize}.bin"));

    public bool Has(MapArea area) => File.Exists(Kept(area));

    public async Task<ElevationModel> Load(MapArea area, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var kept = Kept(area);
        if (File.Exists(kept) && new FileInfo(kept).Length == Points * Points * 4)
        {
            var bytes = await File.ReadAllBytesAsync(kept, cancel);
            var values = new float[Points * Points];
            Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
            return Model(area, values, File.GetLastWriteTime(kept));
        }

        _received = 0;
        var corners = area.Corners(area.TerrainSize);
        const double margin = 0.002;          // room for the neighbours the smoothing looks at
        double south = corners.Min(c => c.Lat) - margin, north = corners.Max(c => c.Lat) + margin;
        double west = corners.Min(c => c.Lon) - margin, east = corners.Max(c => c.Lon) + margin;
        var parts = new Dictionary<(int Lat, int Lon), Part>();
        for (int lat = (int)Math.Floor(south); lat <= (int)Math.Floor(north); lat++)
            for (int lon = (int)Math.Floor(west); lon <= (int)Math.Floor(east); lon++)
                parts[(lat, lon)] = await Fetch(lat, lon, south, west, north, east, progress, cancel);

        progress?.Report(L.T("Gelände wird berechnet …"));
        var heights = await Task.Run(() => Sample(area, parts), cancel);
        var data = new byte[heights.Length * 4];
        Buffer.BlockCopy(heights, 0, data, 0, data.Length);
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        await File.WriteAllBytesAsync(kept, data, cancel);
        return Model(area, heights, DateTime.Now);
    }

    private static ElevationModel Model(MapArea area, float[] heights, DateTime loaded) => new()
    {
        Area = area, Heights = heights, Source = SourceName, Resolution = 30, Recorded = L.T("Radaraufnahmen 2011–2015"), Loaded = loaded, Credit = Credit,
    };

    private sealed record Part(GeoTiff File, Dictionary<(int, int), float[]> Tiles)
    {
        public bool TryGet(int x, int y, out float value)
        {
            value = 0;
            if (x < 0 || y < 0 || x >= File.Width || y >= File.Height
                || !Tiles.TryGetValue((x / File.TileWidth, y / File.TileHeight), out var tile)) return false;
            value = tile[y % File.TileHeight * File.TileWidth + x % File.TileWidth];
            return true;
        }
    }

    private async Task<Part> Fetch(int lat, int lon, double south, double west, double north, double east, IProgress<string>? progress, CancellationToken cancel)
    {
        var name = TileName(lat, lon);
        var file = await GeoTiff.Open((offset, length, c) => Range(name, offset, length, progress, c), cancel);
        int Column(double l) => Math.Clamp((int)Math.Floor((l - file.FirstLon) / file.StepLon), 0, file.Width - 1);
        int Row(double l) => Math.Clamp((int)Math.Floor((file.FirstLat - l) / file.StepLat), 0, file.Height - 1);
        var tiles = new Dictionary<(int, int), float[]>();
        for (int y = Row(north) / file.TileHeight; y <= Math.Min(file.Height - 1, Row(south) + 2) / file.TileHeight; y++)
            for (int x = Column(west) / file.TileWidth; x <= Math.Min(file.Width - 1, Column(east) + 2) / file.TileWidth; x++)
                tiles[(x, y)] = await file.Tile(x, y, cancel);
        return new Part(file, tiles);
    }

    private async Task<byte[]> Range(string name, long offset, int length, IProgress<string>? progress, CancellationToken cancel)
    {
        var path = Path.Combine(_folder, "Quelle", name, $"{offset}_{length}.bin");
        if (File.Exists(path) && new FileInfo(path).Length == length) return await File.ReadAllBytesAsync(path, cancel);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://copernicus-dem-30m.s3.eu-central-1.amazonaws.com/{name}/{name}.tif");
        request.Headers.Range = new RangeHeaderValue(offset, offset + length - 1);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidDataException(L.T("Für dieses Gebiet gibt es keine freien Copernicus-Höhen (offenes Meer oder ein gesperrtes Land)."));
        // only the asked piece: a server that sends the whole file is not accepted
        if (response.StatusCode != HttpStatusCode.PartialContent)
            throw new HttpRequestException(L.F($"Der Höhenserver antwortet mit Fehler {(int)response.StatusCode}."), null, response.StatusCode);
        var data = await response.Content.ReadAsByteArrayAsync(cancel);
        if (data.Length != length) throw new InvalidDataException(L.T("Der Höhenserver hat ein unvollständiges Stück geliefert."));
        _received += length;
        progress?.Report(L.F($"Höhen: {_received / 1048576.0:0.0} MB geladen …"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path + ".teil", data, cancel);
        File.Move(path + ".teil", path, overwrite: true);
        return data;
    }

    /// <summary>Smooth values between the samples of the source (Catmull-Rom in both directions).</summary>
    private static float[] Sample(MapArea area, Dictionary<(int Lat, int Lon), Part> parts)
    {
        const int n = Points;
        var frame = new LocalFrame(area.Centre);
        var heights = new float[n * n];
        double half = area.TerrainSize / 2.0, spacing = area.TerrainSize / (double)(n - 1);
        Parallel.For(0, n, row =>
        {
            for (int column = 0; column < n; column++)
            {
                var p = frame.FromLocal(column * spacing - half, row * spacing - half);
                var part = parts[((int)Math.Floor(p.Lat), (int)Math.Floor(p.Lon))];
                double fx = (p.Lon - part.File.FirstLon) / part.File.StepLon, fy = (part.File.FirstLat - p.Lat) / part.File.StepLat;
                int x = (int)Math.Floor(fx), y = (int)Math.Floor(fy);
                Span<float> lines = stackalloc float[4];
                for (int j = 0; j < 4; j++)
                {
                    Span<float> v = stackalloc float[4];
                    for (int i = 0; i < 4; i++) v[i] = At(parts, part, x + i - 1, y + j - 1);
                    lines[j] = Cubic(v, (float)(fx - x));
                }
                heights[row * n + column] = Cubic(lines, (float)(fy - y));
            }
        });
        if (heights.Any(h => !float.IsFinite(h) || h < -500 || h > 9000)) throw new InvalidDataException(L.T("Die Höhendaten enthalten ungültige Werte."));
        return heights;
    }

    /// <summary>A sample beyond the edge of a file is taken from the neighbouring one.</summary>
    private static float At(Dictionary<(int Lat, int Lon), Part> parts, Part part, int x, int y)
    {
        if (part.TryGet(x, y, out var value)) return value;
        double lat = part.File.FirstLat - y * part.File.StepLat, lon = part.File.FirstLon + x * part.File.StepLon;
        if (parts.TryGetValue(((int)Math.Floor(lat + 1e-9), (int)Math.Floor(lon + 1e-9)), out var other)
            && other.TryGet((int)Math.Round((lon - other.File.FirstLon) / other.File.StepLon), (int)Math.Round((other.File.FirstLat - lat) / other.File.StepLat), out value))
            return value;
        part.TryGet(Math.Clamp(x, 0, part.File.Width - 1), Math.Clamp(y, 0, part.File.Height - 1), out value);
        return value;
    }

    private static float Cubic(ReadOnlySpan<float> v, float t) =>
        v[1] + 0.5f * t * (v[2] - v[0] + t * (2 * v[0] - 5 * v[1] + 4 * v[2] - v[3] + t * (3 * (v[1] - v[2]) + v[3] - v[0])));
}
