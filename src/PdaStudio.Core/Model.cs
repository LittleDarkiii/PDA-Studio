using System.Numerics;

namespace PdaStudio.Core;

// World coordinates: metres, origin in the map centre, X to the right (east), Z downwards (south) on the PDA.

public sealed record Field(int Number, Vector2[] Outline, Vector2 LabelPosition, string NodeName);

/// <summary>Triangles as a flat list (3 points each). Y is the height in the world.</summary>
/// <summary>A texture of the map, small: enough for what can be seen from above.</summary>
public sealed record Texture(int Width, int Height, byte[] Rgba);

/// <summary>The texture of a painted ground layer and how many metres one repeat covers in the game.</summary>
public sealed record GroundTexture(string Path, float Metres);

public sealed record Surface(string Material, string Source, Vector3[] Triangles)
{
    /// <summary>Texture coordinates, one per triangle corner, and the texture they belong to (see MapModel.Textures).</summary>
    public System.Numerics.Vector2[]? Uv { get; init; }
    public string? Texture { get; init; }

    public float GroundArea()
    {
        float sum = 0;
        for (int i = 0; i + 2 < Triangles.Length; i += 3)
        {
            var (a, b, c) = (Triangles[i], Triangles[i + 1], Triangles[i + 2]);
            sum += Math.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z)) / 2;
        }
        return sum;
    }
}

public enum PlaceKind { Farm, SellPoint, Production, Fuel, Animals, Dealer, Supply, Charging, Storage }

/// <summary>A location with a function, taken from the placeables of the map. <paramref name="Kinds"/> starts with the most important one.</summary>
public sealed record Place(PlaceKind[] Kinds, string Name, Vector2 Position, string File);

public sealed class Terrain
{
    public required int Width;
    public required int Height;
    public required float[] Heights;   // metres
    public required float Size;        // edge length in metres

    public float At(float x, float z)
    {
        float fx = Math.Clamp((x + Size / 2) / Size * (Width - 1), 0, Width - 1);
        float fz = Math.Clamp((z + Size / 2) / Size * (Height - 1), 0, Height - 1);
        int x0 = (int)fx, z0 = (int)fz, x1 = Math.Min(x0 + 1, Width - 1), z1 = Math.Min(z0 + 1, Height - 1);
        float tx = fx - x0, tz = fz - z0;
        float top = Heights[z0 * Width + x0] * (1 - tx) + Heights[z0 * Width + x1] * tx;
        float bottom = Heights[z1 * Width + x0] * (1 - tx) + Heights[z1 * Width + x1] * tx;
        return top * (1 - tz) + bottom * tz;
    }
}

/// <summary>Ground paint coverage (0..255) per kind, all at the same resolution.</summary>
public sealed class GroundPaint
{
    public required int Size;
    public required byte[] Tracks;    // dirt and gravel ways
    public required byte[] Yards;     // concrete, paving
    public required byte[] Asphalt;   // painted tarmac
    public required byte[] Cobble;    // streets laid with stones

    // the texture of the layer that covers most of each kind, if it can be read
    public GroundTexture? TrackTexture, YardTexture, AsphaltTexture, CobbleTexture;
}

public sealed class MapModel
{
    public required string Name;
    public required float Size;
    public Terrain? Terrain;
    public GroundPaint? Paint;
    /// <summary>The textures of ways, roads and yards by their path.</summary>
    public Dictionary<string, Texture> Textures = new(StringComparer.OrdinalIgnoreCase);
    public Raster8? Farmlands;
    public List<Field> Fields = [];
    public List<Surface> Roads = [];
    public List<Surface> Tracks = [];       // unpaved ways modelled as meshes
    /// <summary>The DDS file inside the mod that the game shows as PDA map; null if the mod does not ship one.</summary>
    public string? PdaImagePath;
    public List<Surface> Water = [];
    public ObjectRaster? Objects;           // buildings etc. seen from above
    public List<Place> Places = [];
    public List<Vector2> Trees = [];
    public AnalysisReport Report = new();
}

public sealed class AnalysisReport
{
    public List<string> Warnings { get; } = [];
    public Dictionary<string, string> Facts { get; } = new();
    /// <summary>Materials with much ground area that were not classified; candidates for manual assignment.</summary>
    public Dictionary<string, float> UnclassifiedMaterials { get; } = new();
    public Dictionary<string, float> RoadMaterials { get; } = new();
    public Dictionary<string, float> TrackMaterials { get; } = new();
    public Dictionary<string, float> WaterMaterials { get; } = new();
    public Dictionary<string, float> UnusedLayers { get; } = new();
    public Dictionary<string, float> PaintLayers { get; } = new();   // share of the map in percent

    /// <summary>Farms, sell points etc. as "kind: name (x, z)".</summary>
    public List<string> Places { get; } = [];
    /// <summary>Placed objects whose model could not be read, with their number.</summary>
    public SortedDictionary<string, int> MissingObjects { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Warn(string text)
    {
        lock (Warnings)
            if (!Warnings.Contains(text)) Warnings.Add(text);
    }
}
