using PdaStudio.Text;
using System.Buffers.Binary;
using System.IO.Compression;

namespace PdaStudio.Geo;

/// <summary>
/// As much of GeoTIFF as a tiled, deflate-compressed height model needs (the form Copernicus DEM comes in),
/// read piece by piece so that only the part around the map is fetched.
/// </summary>
public sealed class GeoTiff
{
    public delegate Task<byte[]> Read(long offset, int length, CancellationToken cancel);

    public int Width { get; private init; }
    public int Height { get; private init; }
    public int TileWidth { get; private init; }
    public int TileHeight { get; private init; }
    /// <summary>Degrees of longitude and latitude from one sample to the next.</summary>
    public double StepLon { get; private init; }
    public double StepLat { get; private init; }
    /// <summary>Where the sample in the first column and row lies.</summary>
    public double FirstLon { get; private init; }
    public double FirstLat { get; private init; }

    private long[] _offsets = [], _lengths = [];
    private int _predictor;
    private readonly Read _read;

    private GeoTiff(Read read) => _read = read;

    public static async Task<GeoTiff> Open(Read read, CancellationToken cancel = default)
    {
        var head = await read(0, 8, cancel);
        if (head.Length < 8 || head[0] != 'I' || head[1] != 'I' || U16(head, 2) != 42)
            throw new InvalidDataException(L.T("Diese Höhendatei hat nicht die erwartete Form (GeoTIFF)."));
        long ifd = U32(head, 4);
        int count = U16(await read(ifd, 2, cancel), 0);
        var entries = await read(ifd + 2, count * 12, cancel);
        var tags = new Dictionary<int, double[]>();
        for (int i = 0; i < count; i++)
        {
            int tag = U16(entries, i * 12), type = U16(entries, i * 12 + 2), n = (int)U32(entries, i * 12 + 4);
            int size = type switch { 3 => 2, 4 => 4, 12 => 8, _ => 0 };
            if (size == 0 || tag is not (256 or 257 or 258 or 259 or 317 or 322 or 323 or 324 or 325 or 339 or 33550 or 33922 or 34735)) continue;
            var data = n * size <= 4 ? entries.AsSpan(i * 12 + 8, n * size).ToArray() : await read(U32(entries, i * 12 + 8), n * size, cancel);
            tags[tag] = [.. Enumerable.Range(0, n).Select(k => type switch
            {
                3 => U16(data, k * 2), 4 => (double)U32(data, k * 4), _ => BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(k * 8)),
            })];
        }
        int One(int tag, int missing = 0) => tags.TryGetValue(tag, out var v) ? (int)v[0] : missing;
        if (One(258) != 32 || One(339) != 3 || One(259) is not (8 or 32946) || One(317, 1) is not (1 or 3)
            || !tags.ContainsKey(324) || !tags.ContainsKey(33550) || !tags.ContainsKey(33922))
            throw new InvalidDataException(L.T("Diese Höhendatei ist anders aufgebaut als erwartet."));
        // whether a value stands for a point or for the square around its middle
        bool point = false;
        if (tags.TryGetValue(34735, out var keys))
            for (int i = 4; i + 3 < keys.Length; i += 4)
                if (keys[i] == 1025) point = keys[i + 3] == 2;
        double[] scale = tags[33550], tie = tags[33922];
        double half = point ? 0 : 0.5;
        return new GeoTiff(read)
        {
            Width = One(256), Height = One(257), TileWidth = One(322), TileHeight = One(323), _predictor = One(317, 1),
            _offsets = [.. tags[324].Select(v => (long)v)], _lengths = [.. tags[325].Select(v => (long)v)],
            StepLon = scale[0], StepLat = scale[1],
            FirstLon = tie[3] + (half - tie[0]) * scale[0], FirstLat = tie[4] - (half - tie[1]) * scale[1],
        };
    }

    /// <summary>The heights of one tile, row by row.</summary>
    public async Task<float[]> Tile(int column, int row, CancellationToken cancel = default)
    {
        int index = row * ((Width + TileWidth - 1) / TileWidth) + column;
        var packed = await _read(_offsets[index], (int)_lengths[index], cancel);
        int bytes = TileWidth * TileHeight * 4;
        var raw = new byte[bytes];
        using (var zlib = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress))
            zlib.ReadExactly(raw);
        return Decode(raw, TileWidth, TileHeight, _predictor);
    }

    public static float[] Decode(byte[] raw, int width, int height, int predictor)
    {
        var values = new float[width * height];
        for (int y = 0; y < height; y++)
        {
            var row = raw.AsSpan(y * width * 4, width * 4);
            if (predictor == 1)
            {
                for (int x = 0; x < width; x++) values[y * width + x] = BinaryPrimitives.ReadSingleLittleEndian(row[(x * 4)..]);
                continue;
            }
            // floating point predictor: the bytes are differences, and sorted by their place in the number, highest first
            for (int i = 1; i < row.Length; i++) row[i] = (byte)(row[i] + row[i - 1]);
            for (int x = 0; x < width; x++)
                values[y * width + x] = BitConverter.Int32BitsToSingle(row[x] << 24 | row[width + x] << 16 | row[2 * width + x] << 8 | row[3 * width + x]);
        }
        return values;
    }

    private static int U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));
    private static long U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
}
