using PdaStudio.Text;
using System.Buffers.Binary;
using System.IO.Compression;

namespace PdaStudio.Core;

/// <summary>Read-only access to a map mod, either a ZIP file or an unpacked folder. Paths are case-insensitive.</summary>
public sealed class MapSource : IDisposable
{
    private readonly ZipArchive? _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    /// <summary>Other mods next to the map (its dependencies), addressed as "$mod/&lt;name&gt;/path".</summary>
    private readonly Dictionary<string, MapSource?> _others = new(StringComparer.OrdinalIgnoreCase);

    public string Location { get; }
    public string? GameDirectory { get; }

    public MapSource(string location, string? gameDirectory)
    {
        Location = location;
        GameDirectory = gameDirectory;
        if (Directory.Exists(location))
        {
            foreach (var f in Directory.EnumerateFiles(location, "*", SearchOption.AllDirectories))
                _files[Path.GetRelativePath(location, f).Replace('\\', '/')] = f;
        }
        else
        {
            _zip = ZipFile.OpenRead(location);
            foreach (var e in _zip.Entries)
                if (e.Name.Length > 0) _entries[e.FullName.Replace('\\', '/')] = e;
        }
    }

    /// <summary>
    /// Resolves a reference found inside a file. <paramref name="baseDir"/> is the folder of that file ("" = mod root,
    /// "$data/..." = inside the game). Returns null for paths that cannot exist, such as an author's local drive.
    /// </summary>
    public string? Resolve(string baseDir, string reference)
    {
        reference = reference.Replace('\\', '/');
        if (reference.Length == 0 || reference.Contains(':')) return null;
        if (reference.StartsWith('$'))
            return reference.StartsWith("$data", StringComparison.OrdinalIgnoreCase) ? "$data" + Normalize(reference[5..], true) : null;
        var combined = baseDir.Length == 0 ? reference : baseDir + "/" + reference;
        if (combined.StartsWith("$data", StringComparison.OrdinalIgnoreCase)) return "$data" + Normalize(combined[5..], true);
        return Normalize(combined, false);
    }

    private static string Normalize(string path, bool leadingSlash)
    {
        var parts = new List<string>();
        foreach (var p in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (p != ".") parts.Add(p);
        }
        var joined = string.Join('/', parts);
        return leadingSlash ? "/" + joined : joined;
    }

    public static string DirectoryOf(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? "" : path[..i];
    }

    public string Name => Path.GetFileNameWithoutExtension(Location.TrimEnd('/', '\\'));

    /// <summary>The installed mod of that name, from the same folder as the map; null if it is not there.</summary>
    public MapSource? Other(string name)
    {
        lock (_lock)
        {
            if (_others.TryGetValue(name, out var mod)) return mod;
            var folder = Path.GetDirectoryName(Path.GetFullPath(Location.TrimEnd('/', '\\')))!;
            var path = Path.Combine(folder, name);
            try { mod = Directory.Exists(path) ? new MapSource(path, GameDirectory) : File.Exists(path + ".zip") ? new MapSource(path + ".zip", GameDirectory) : null; }
            catch (InvalidDataException) { mod = null; }   // broken ZIP
            return _others[name] = mod;
        }
    }

    private (MapSource? Mod, string Path) Split(string path)
    {
        var parts = path.Split('/', 3);
        return parts.Length == 3 ? (Other(parts[1]), parts[2]) : (null, path);
    }

    private string? GamePath(string path) =>
        GameDirectory is null ? null : Path.Combine(GameDirectory, "data", path["$data/".Length..]);

    public bool Exists(string? path)
    {
        if (path is null) return false;
        if (path.StartsWith("$data")) return GamePath(path) is { } g && File.Exists(g);
        if (path.StartsWith("$mod/")) return Split(path) is ({ } mod, var rest) && mod.Exists(rest);
        return _zip is null ? _files.ContainsKey(path) : _entries.ContainsKey(path);
    }

    public byte[] Read(string path)
    {
        if (path.StartsWith("$data")) return File.ReadAllBytes(GamePath(path) ?? throw new FileNotFoundException(L.T("Spielordner unbekannt: ") + path));
        if (path.StartsWith("$mod/"))
        {
            var (mod, rest) = Split(path);
            return mod?.Read(rest) ?? throw new FileNotFoundException(L.T("Mod nicht installiert: ") + path);
        }
        if (_zip is null) return File.ReadAllBytes(_files[path]);
        lock (_lock)
        {
            var entry = _entries[path];
            var data = new byte[entry.Length];
            using var s = entry.Open();
            s.ReadExactly(data);
            return data;
        }
    }

    /// <summary>Streams a file of the mod, for copying large files without loading them.</summary>
    public Stream Open(string path) => _zip is null ? File.OpenRead(_files[path]) : _entries[path].Open();

    public long Length(string path) => _zip is null ? new FileInfo(_files[path]).Length : _entries[path].Length;

    public IEnumerable<string> Paths => _zip is null ? _files.Keys : _entries.Keys;

    public void Dispose()
    {
        _zip?.Dispose();
        foreach (var mod in _others.Values) mod?.Dispose();
    }
}

/// <summary>A single-channel raster such as a GRLE info layer, a terrain weight map or the height map.</summary>
public sealed record Raster8(int Width, int Height, byte[] Data);

public static class Grle
{
    public static Raster8 Decode(byte[] b)
    {
        if (b.Length < 21 || b[0] != 'G' || b[1] != 'R' || b[2] != 'L' || b[3] != 'E') throw new InvalidDataException(L.T("Keine GRLE-Datei."));
        int w = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(6)) * 256;
        int h = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(10)) * 256;
        var o = new byte[w * h];
        int i = 21, n = 0;
        while (i + 1 < b.Length && n < o.Length)
        {
            byte a = b[i], c = b[i + 1];
            i += 2;
            if (a == c)
            {
                int count = 0;
                while (i < b.Length && b[i] == 0xFF) { count += 255; i++; }
                if (i < b.Length) count += b[i++];
                int len = Math.Min(count + 2, o.Length - n);
                o.AsSpan(n, len).Fill(a);
                n += len;
            }
            else
            {
                o[n++] = a;
                i--;
            }
        }
        return new Raster8(w, h, o);
    }
}

/// <summary>Minimal PNG reader for the grayscale files of a terrain (8 bit weights, 16 bit heights).</summary>
public static class Png
{
    public static (int Width, int Height, int Depth, byte[] Data) DecodeGray(byte[] b)
    {
        int w = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16));
        int h = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20));
        int depth = b[24], colorType = b[25], interlace = b[28];
        if (colorType != 0 || depth is not (8 or 16) || interlace != 0)
            throw new NotSupportedException(L.F($"PNG-Format nicht unterstützt (Typ {colorType}, {depth} Bit)."));

        using var idat = new MemoryStream();
        for (int p = 8; p + 8 <= b.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p));
            if (b.AsSpan(p + 4, 4).SequenceEqual("IDAT"u8)) idat.Write(b, p + 8, length);
            p += 12 + length;
        }
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);

        int bpp = depth / 8, stride = w * bpp;
        var data = new byte[stride * h];
        var line = new byte[stride + 1];
        for (int y = 0; y < h; y++)
        {
            z.ReadExactly(line);
            int row = y * stride;
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? data[row + x - bpp] : 0;
                int up = y > 0 ? data[row + x - stride] : 0;
                int ul = y > 0 && x >= bpp ? data[row + x - stride - bpp] : 0;
                int predictor = line[0] switch
                {
                    1 => a,
                    2 => up,
                    3 => (a + up) / 2,
                    4 => Paeth(a, up, ul),
                    _ => 0,
                };
                data[row + x] = (byte)(line[x + 1] + predictor);
            }
        }
        return (w, h, depth, data);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
