using System.Text.Json;

namespace PdaStudio.Geo;

/// <summary>The square piece of the earth a map is made of: its centre and its true edge length in metres.</summary>
public sealed record MapArea(GeoPoint Centre, int Size, string? Name = null)
{
    public const int Smallest = 512, Largest = 8192;

    /// <summary>The height model of a map has one of these edge lengths; a smaller cut gets the land around it.</summary>
    public int TerrainSize => Size <= 2048 ? 2048 : Size <= 4096 ? 4096 : 8192;

    /// <summary>North-west, north-east, south-east, south-west.</summary>
    public GeoPoint[] Corners(int size)
    {
        var frame = new LocalFrame(Centre);
        double h = size / 2.0;
        return [frame.FromLocal(-h, -h), frame.FromLocal(h, -h), frame.FromLocal(h, h), frame.FromLocal(-h, h)];
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }

    /// <summary>Null if there is none or the file is damaged.</summary>
    public static MapArea? Load(string path)
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<MapArea>(File.ReadAllText(path)) is { } a
                   && a.Centre.Valid && a.Size is >= Smallest and <= Largest ? a : null;
        }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }
}
