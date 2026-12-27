using PdaStudio.Text;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PdaStudio.Geo;

/// <summary>UTM on ETRS89, the coordinates of the German height models. To within a metre the same as WGS84.</summary>
public static class Utm
{
    private const double K0 = 0.9996;
    private static LocalFrame Zone(int zone) => new(new GeoPoint(0, zone * 6 - 183));

    public static (double East, double North) From(GeoPoint p, int zone)
    {
        var (x, z) = Zone(zone).ToLocal(p);
        return (500000 + K0 * x, -K0 * z);
    }

    public static GeoPoint To(double east, double north, int zone) => Zone(zone).FromLocal((east - 500000) / K0, -north / K0);
}

/// <summary>One GeoTIFF of a detailed height model: rows from north to south, in UTM metres.</summary>
public sealed class DemTile
{
    public required float[] Values { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Zone { get; init; }
    /// <summary>Metres from one value to the next, and where the first one lies.</summary>
    public required double Step { get; init; }
    public required double FirstEast { get; init; }
    public required double FirstNorth { get; init; }

    public static DemTile Read(byte[] file)
    {
        InvalidDataException Strange(string what) => new(L.T("Diese Höhendatei wird nicht unterstützt: ") + what + ".");
        if (file.Length < 8 || file[0] != 'I' || file[1] != 'I' || BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(2)) != 42)
            throw Strange(L.T("sie ist kein einfaches GeoTIFF"));
        int U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan((int)at));
        long U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((int)at));

        long ifd = U32(4);
        var tags = new Dictionary<int, double[]>();
        string text = "", nodata = "";
        for (int i = 0, count = U16(ifd); i < count; i++)
        {
            long e = ifd + 2 + i * 12;
            int tag = U16(e), type = U16(e + 2), n = (int)U32(e + 4);
            int size = type switch { 2 => 1, 3 => 2, 4 => 4, 12 => 8, _ => 0 };
            if (size == 0) continue;
            long at = n * size <= 4 ? e + 8 : U32(e + 8);
            if (type == 2)
            {
                var s = Encoding.ASCII.GetString(file, (int)at, n).TrimEnd('\0', ' ');
                if (tag == 34737) text = s; else if (tag == 42113) nodata = s;
                continue;
            }
            tags[tag] = [.. Enumerable.Range(0, n).Select(k => type switch
            {
                3 => U16(at + k * 2), 4 => (double)U32(at + k * 4), _ => BinaryPrimitives.ReadDoubleLittleEndian(file.AsSpan((int)at + k * 8)),
            })];
        }
        int One(int tag, int missing = 0) => tags.TryGetValue(tag, out var v) ? (int)v[0] : missing;
        int width = One(256), height = One(257), compression = One(259, 1), predictor = One(317, 1);
        if (width < 2 || height < 2 || width > 20000 || height > 20000 || One(258) != 32 || One(339) != 3 || One(277, 1) != 1)
            throw Strange(L.T("erwartet wird ein Höhenwert (32 Bit) je Bildpunkt"));
        if (compression is not (1 or 8 or 32946) || predictor is not (1 or 3)) throw Strange(L.T("unbekannte Kompression"));
        if (!tags.TryGetValue(33550, out var scale) || !tags.TryGetValue(33922, out var tie) || Math.Abs(scale[0] - scale[1]) > 1e-9)
            throw Strange(L.T("die Lage der Werte fehlt"));

        int code = 0;
        bool point = false;
        if (tags.TryGetValue(34735, out var keys))
            for (int i = 4; i + 3 < keys.Length; i += 4)
            {
                if (keys[i] == 3072) code = (int)keys[i + 3];
                if (keys[i] == 1025) point = keys[i + 3] == 2;
            }
        int zone = code is >= 25828 and <= 25838 ? code - 25800 : code is >= 32601 and <= 32660 ? code - 32600
            : Regex.Match(text, @"UTM zone (\d+)N") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        if (zone == 0) throw Strange(L.T("die Koordinaten sind kein UTM (ETRS89)"));

        var values = new float[width * height];
        bool tiled = tags.ContainsKey(324);
        int blockWidth = tiled ? One(322) : width, blockHeight = tiled ? One(323) : One(278, height);
        if (blockWidth < 1 || blockHeight < 1 || !tags.TryGetValue(tiled ? 324 : 273, out var offsets)
            || !tags.TryGetValue(tiled ? 325 : 279, out var lengths)) throw Strange(L.T("die Bilddaten fehlen"));
        int across = (width + blockWidth - 1) / blockWidth;
        for (int b = 0; b < offsets.Length; b++)
        {
            int left = b % across * blockWidth, top = b / across * blockHeight;
            int rows = tiled ? blockHeight : Math.Min(blockHeight, height - top);
            if (top >= height || rows <= 0) break;
            var raw = new byte[blockWidth * rows * 4];
            if (compression == 1) Array.Copy(file, (long)offsets[b], raw, 0, Math.Min(raw.Length, (long)lengths[b]));
            else
            {
                using var zlib = new ZLibStream(new MemoryStream(file, (int)offsets[b], (int)lengths[b]), CompressionMode.Decompress);
                zlib.ReadExactly(raw);
            }
            var block = GeoTiff.Decode(raw, blockWidth, rows, predictor);
            for (int y = 0; y < rows && top + y < height; y++)
                Array.Copy(block, y * blockWidth, values, (top + y) * width + left, Math.Min(blockWidth, width - left));
        }
        if (float.TryParse(nodata, NumberStyles.Float, CultureInfo.InvariantCulture, out var none))
            for (int i = 0; i < values.Length; i++)
                if (values[i] == none) values[i] = float.NaN;
        for (int i = 0; i < values.Length; i++)
            if (values[i] is < -500 or > 9000) values[i] = float.NaN;

        double half = point ? 0 : 0.5;
        return new DemTile
        {
            Values = values, Width = width, Height = height, Zone = zone, Step = scale[0],
            FirstEast = tie[3] + (half - tie[0]) * scale[0], FirstNorth = tie[4] - (half - tie[1]) * scale[1],
        };
    }

    /// <summary>Whether a spot lies in this file, half a step around its outer values included.</summary>
    public bool Covers(double east, double north) =>
        east >= FirstEast - Step / 2 - 1e-6 && east <= FirstEast + (Width - 0.5) * Step + 1e-6
        && north <= FirstNorth + Step / 2 + 1e-6 && north >= FirstNorth - (Height - 0.5) * Step - 1e-6;

    public float At(double east, double north)
    {
        double fx = Math.Clamp((east - FirstEast) / Step, 0, Width - 1), fy = Math.Clamp((FirstNorth - north) / Step, 0, Height - 1);
        int x = Math.Min((int)fx, Width - 2), y = Math.Min((int)fy, Height - 2);
        float tx = (float)(fx - x), ty = (float)(fy - y);
        float top = Values[y * Width + x] * (1 - tx) + Values[y * Width + x + 1] * tx;
        float bottom = Values[(y + 1) * Width + x] * (1 - tx) + Values[(y + 1) * Width + x + 1] * tx;
        return top * (1 - ty) + bottom * ty;
    }
}

/// <summary>Detailed height models: from files of the user, or fetched from the open data of Mecklenburg-Vorpommern.</summary>
public sealed class Dgm1 : IDisposable
{
    private const string Feed = "https://www.geodaten-mv.de/dienste/dgm_atom?type=service&id=b358dfc1-acbb-4845-9b58-5cf2bf5f5218";
    private const string Files = "https://www.geodaten-mv.de/dienste/dgm_download?index=4&dataset=ca268792-s2q1-4a39-b34c-9ec5bf9a4469&file=";
    public const int MegabytesPerTile = 16;

    private readonly HttpClient _http;
    private readonly string _folder;

    public Dgm1(string cacheFolder, string version, HttpMessageHandler? handler = null)
    {
        _folder = Path.Combine(cacheFolder, "Hoehen", "DGM1");
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromMinutes(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PDAStudio/{version}");
    }

    public void Dispose() => _http.Dispose();

    /// <summary>A rough box around Mecklenburg-Vorpommern; the server has the last word.</summary>
    public static bool Offered(MapArea area) =>
        area.Centre.Lat is > 53.0 and < 54.75 && area.Centre.Lon is > 10.55 and < 14.45;

    /// <summary>The 2 km files that cover the square of the height model.</summary>
    public static IReadOnlyList<string> Tiles(MapArea area)
    {
        var corners = area.Corners(area.TerrainSize).Select(c => Utm.From(c, 33)).ToList();
        int Km(double metres) => (int)Math.Floor(metres / 2000) * 2;
        var names = new List<string>();
        for (int east = Km(corners.Min(c => c.East)); east <= Km(corners.Max(c => c.East)); east += 2)
            for (int north = Km(corners.Min(c => c.North)); north <= Km(corners.Max(c => c.North)); north += 2)
                names.Add($"dgm1_33_{east}_{north}_2_gtiff.tif");
        return names;
    }

    /// <summary>How many of them still have to be fetched.</summary>
    public int Missing(MapArea area) => Tiles(area).Count(n => !File.Exists(Path.Combine(_folder, n)));

    public async Task<ElevationModel> Load(MapArea area, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(_folder);
        var names = Tiles(area);
        for (int i = 0; i < names.Count; i++)
        {
            var path = Path.Combine(_folder, names[i]);
            if (File.Exists(path)) continue;
            using var response = await _http.GetAsync(Files + names[i], HttpCompletionOption.ResponseHeadersRead, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidDataException(L.T("Der Ausschnitt liegt nicht ganz in Mecklenburg-Vorpommern (oder reicht aufs Meer). Nimm die Copernicus-Höhen oder eigene DGM1-Dateien."));
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(L.F($"Der Server der Landesvermessung antwortet mit Fehler {(int)response.StatusCode}."), null, response.StatusCode);
            try
            {
                await using (var from = await response.Content.ReadAsStreamAsync(cancel))
                await using (var to = File.Create(path + ".teil"))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0;)
                    {
                        await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                        total += read;
                        progress?.Report(L.F($"Kachel {i + 1} von {names.Count}: {total / 1048576.0:0.0} MB …"));
                    }
                }
                // only a file that can be read is kept
                DemTile.Read(await File.ReadAllBytesAsync(path + ".teil", cancel));
                File.Move(path + ".teil", path, overwrite: true);
            }
            finally
            {
                File.Delete(path + ".teil");
            }
        }
        var year = await Year(cancel);
        return await Build(area, names.Select(n => Path.Combine(_folder, n)), L.T("DGM1 Mecklenburg-Vorpommern (Laserscan)"),
            L.F($"Lieferstand {year}"), L.F($"Höhen: © GeoBasis-DE/M-V ({year}), Lizenz CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/), Höhen verändert."),
            progress, cancel);
    }

    /// <summary>The year the licence asks to be named: that of the last delivery.</summary>
    private async Task<string> Year(CancellationToken cancel)
    {
        var kept = Path.Combine(_folder, "stand.txt");
        try
        {
            var feed = await _http.GetStringAsync(Feed, cancel);
            if (Regex.Match(feed, @"<updated>(\d{4})-") is { Success: true } m)
            {
                await File.WriteAllTextAsync(kept, m.Groups[1].Value, cancel);
                return m.Groups[1].Value;
            }
        }
        catch (HttpRequestException) { }
        return File.Exists(kept) ? await File.ReadAllTextAsync(kept, cancel) : L.T("Jahr unbekannt");
    }

    /// <summary>The height model of an area out of GeoTIFF files; they must cover all of its square.</summary>
    public static Task<ElevationModel> Build(MapArea area, IEnumerable<string> files, string source, string recorded, string credit,
        IProgress<string>? progress = null, CancellationToken cancel = default) => Task.Run(() =>
    {
        // as fine as the map itself, up to 4096 steps a side
        int points = Math.Min(area.TerrainSize, 4096) + 1;
        double spacing = area.TerrainSize / (double)(points - 1), half = area.TerrainSize / 2.0;
        var frame = new LocalFrame(area.Centre);
        var heights = new float[points * points];
        Array.Fill(heights, float.NaN);
        double resolution = 1;
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(L.F($"Gelände wird berechnet: {Path.GetFileName(file)}"));
            var tile = DemTile.Read(File.ReadAllBytes(file));
            resolution = Math.Max(resolution, tile.Step);
            Parallel.For(0, points, row =>
            {
                for (int column = 0; column < points; column++)
                {
                    int i = row * points + column;
                    if (!float.IsNaN(heights[i])) continue;
                    var (east, north) = Utm.From(frame.FromLocal(column * spacing - half, row * spacing - half), tile.Zone);
                    if (tile.Covers(east, north)) heights[i] = tile.At(east, north);
                }
            });
        }
        int holes = heights.Count(float.IsNaN);
        if (holes > heights.Length / 50)
            throw new InvalidDataException(L.F($"Die Höhendateien decken {100.0 * holes / heights.Length:0} % des Ausschnitts nicht ab."));
        // single gaps (water) take the lowest height around them
        float low = heights.Where(h => !float.IsNaN(h)).Min();
        for (int i = 0; i < heights.Length; i++)
            if (float.IsNaN(heights[i])) heights[i] = low;
        return new ElevationModel
        {
            Area = area, Heights = heights, Source = source, Resolution = resolution, Recorded = recorded, Loaded = DateTime.Now, Credit = credit,
        };
    }, cancel);
}
