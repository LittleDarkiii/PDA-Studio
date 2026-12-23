namespace PdaStudio.Core;

public enum SurfaceKind { None, Road, Track, Water }

public sealed record Material(string Name, string Shader, string Texture)
{
    public string? TexturePath { get; init; }                 // resolved, for reading its colour
    public System.Numerics.Vector4[]? Tints { get; init; }    // colorScale0..7 of the building shader
    public System.Numerics.Vector3? Plain { get; init; }      // diffuseColor, used without texture

    public string Label => Texture.Length > 0 ? $"{Name} [{Texture}]" : Name;
}

/// <summary>
/// Decides by material what a mesh shows. These are keyword rules and therefore fallible;
/// the analyzer lists large unclassified materials so that they can be assigned by hand.
/// </summary>
public static class Classifier
{
    private static readonly string[] RoadWords =
        ["road", "asphalt", "junction", "street", "strasse", "straße", "fahrbahn", "kreuzung", "tarmac", "highway"];
    private static readonly string[] NotRoad =
        ["decal", "sign", "damage", "barrier", "marking", "markierung", "light", "lamp", "work", "cone", "pole", "rail", "crack", "kerb", "curb", "roller", "sweeper", "flowerpot", "streetpots", "roadblock", "lantern", "fence",
         "roadgate", "shrine", "debris"];
    private static readonly string[] TrackWords = ["dirt", "gravel", "schotter", "feldweg", "fieldpath"];
    private static readonly string[] WayWords = ["way", "weg", "path", "road"];
    private static readonly string[] NotWater =
        ["waterfall", "splash", "foam", "pump", "tank", "trough", "plant", "can", "bottle", "drop", "rain",
         "bridge", "ferry", "driver", "house"];     // "river" also occurs in these object names

    public static SurfaceKind Classify(Material m)
    {
        string name = m.Name.ToLowerInvariant(), shader = m.Shader.ToLowerInvariant(), texture = m.Texture.ToLowerInvariant();

        bool waterShader = shader.StartsWith("oceanshader") || shader.StartsWith("streamshader") || shader.StartsWith("rivershader");
        if (waterShader) return SurfaceKind.Water;
        if ((name.Contains("watersim") || name.Contains("river")) && !Has(name, NotWater)) return SurfaceKind.Water;

        if (shader.StartsWith("decalshader") || Has(name, NotRoad) || Has(texture, NotRoad)) return SurfaceKind.None;
        if (shader.StartsWith("building") || shader.StartsWith("vehicle") || shader.StartsWith("tree")) return SurfaceKind.None;
        // unpaved ways first: "dirtGravelRoad" is a track, "Feldweg_Asphalt" is a road
        bool paved = name.Contains("asphalt") || texture.Contains("asphalt");
        if (!paved && ((Has(name, TrackWords) && Has(name, WayWords)) || (Has(texture, TrackWords) && Has(texture, WayWords))))
            return SurfaceKind.Track;
        return Has(name, RoadWords) || Has(texture, RoadWords) ? SurfaceKind.Road : SurfaceKind.None;
    }

    private static bool Has(string text, string[] words)
    {
        foreach (var w in words)
            if (text.Contains(w)) return true;
        return false;
    }
}
