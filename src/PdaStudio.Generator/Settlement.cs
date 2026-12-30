using System.Numerics;
using System.Text.Json.Serialization;

namespace PdaStudio.Generator;

public enum RoadKind { Main, Street, Track }

/// <summary>On which sides of a road a pavement runs, seen in the direction of its points.</summary>
[Flags]
public enum Sidewalk { None = 0, Left = 1, Right = 2, Both = 3 }

public sealed record Road(RoadKind Kind, Vector2[] Points)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Sidewalk Sidewalk { get; init; }
    /// <summary>A track with a gravel surface instead of bare earth.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Gravel { get; init; }
    public float Width => CustomWidth ?? Kind switch { RoadKind.Main => 8, RoadKind.Street => 6, _ => 4 };
    /// <summary>A width the user chose; null for the usual one of its kind.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? CustomWidth { get; init; }
    /// <summary>The short way from a road onto a yard; the yard's level goes before it.</summary>
    public bool Drive { get; init; }
    /// <summary>Steepest lengthwise slope the road may have.</summary>
    public float MaxSlope => Kind switch { RoadKind.Main => 0.08f, RoadKind.Street => 0.10f, _ => 0.12f };
    /// <summary>Height of the carriageway at every point.</summary>
    public float[] Heights { get; set; } = [];
}

public sealed record Bridge(Vector2 From, Vector2 To, float FromHeight, float ToHeight, float Width);

public enum PlaceType { Dorf, Kleinstadt, Stadt }

public sealed record Village(string Name, Vector2 Centre, float Radius, PlaceType Type = PlaceType.Dorf);

/// <summary>A building footprint: centre, direction of its long side, length, depth and height.</summary>
public sealed record House(Vector2 Centre, Vector2 Along, float Length, float Depth, float Height, int Roof = 0);

public enum SiteKind { Farm, GrainTrade, Dairy, Sawmill, Bakery, Fuel, Dealer, Church, Square, TownHall, School }

/// <summary>A plot beside a road with its yard: a farm, a place to sell, a works. <paramref name="Along"/> runs along the road.</summary>
public sealed record Site(SiteKind Kind, string Name, Vector2 Centre, Vector2 Along, float Length, float Depth)
{
    public Vector2 Across => new(-Along.Y, Along.X);

    /// <summary>Churches, squares and the like belong to the village; nothing is bought or sold there.</summary>
    public bool Civic => Kind >= SiteKind.Church;

    /// <summary>Distance from a point to the plot; 0 inside.</summary>
    public float Distance(Vector2 p)
    {
        var d = p - Centre;
        float u = Math.Max(0, Math.Abs(Vector2.Dot(d, Along)) - Length / 2), v = Math.Max(0, Math.Abs(Vector2.Dot(d, Across)) - Depth / 2);
        return MathF.Sqrt(u * u + v * v);
    }
}

/// <summary>A numbered field: its outline, where the number stands and its size in square metres.</summary>
public sealed record Wood(Vector2 Centre, float Area)
{
    /// <summary>Outer boundary; empty in maps stored before it was kept.</summary>
    public Vector2[] Outline { get; init; } = [];
}

public sealed record Parcel(int Number, Vector2[] Outline, Vector2 Label, float Area);
