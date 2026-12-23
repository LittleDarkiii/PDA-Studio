using System.Numerics;

namespace PdaStudio.Core;

// The common description of a map, existing or generated: lines, areas and points in world metres (origin in the
// centre, X east, Z south). Statistics, checks and exports read this and need not know where the map came from.

/// <summary>Where an element comes from: read from the map's files, made by the generator, or set by hand.</summary>
public enum Origin { Map, Generator, User }

public enum LineKind { MainRoad, Street, Track, River, Brook }
public enum AreaKind { Field, Wood, Lake, Building }
public enum PointKind { Place, Village, Label }

public sealed record MapLine(string Id, LineKind Kind, Vector2[] Points, float Width, Origin Origin)
{
    public float Length
    {
        get
        {
            float sum = 0;
            for (int i = 1; i < Points.Length; i++) sum += Vector2.Distance(Points[i - 1], Points[i]);
            return sum;
        }
    }
}

/// <param name="Outline">Empty where only the size is known (woods and lakes of generated maps).</param>
/// <param name="SquareMetres">The size of the area.</param>
public sealed record MapArea(string Id, AreaKind Kind, Vector2[] Outline, Vector2 Centre, float SquareMetres, int? Number, Origin Origin);

public sealed record MapPoint(string Id, PointKind Kind, string Name, Vector2 Position, PlaceKind? Place, Origin Origin);

public sealed class MapData
{
    public required string Name { get; init; }
    public required float Size { get; init; }
    /// <summary>Null if the map has no readable height model.</summary>
    public Terrain? Terrain { get; init; }
    public List<MapLine> Lines { get; } = [];
    public List<MapArea> Areas { get; } = [];
    public List<MapPoint> Points { get; } = [];
    /// <summary>What could not be determined, in plain words. An empty list of lines does not mean there are none.</summary>
    public List<string> Unknown { get; } = [];

    public static float AreaOf(Vector2[] outline)
    {
        double sum = 0;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++) sum += (double)outline[j].X * outline[i].Y - (double)outline[i].X * outline[j].Y;
        return (float)(Math.Abs(sum) / 2);
    }
}
