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
    /// <summary>Width at every point, where it changes along the line.</summary>
    public float[]? Widths { get; init; }
    /// <summary>Height (water level or carriageway) at every point.</summary>
    public float[]? Heights { get; init; }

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

/// <param name="Outline">Outer boundary; empty where only the size is known.</param>
/// <param name="SquareMetres">The size of the area.</param>
public sealed record MapArea(string Id, AreaKind Kind, Vector2[] Outline, Vector2 Centre, float SquareMetres, int? Number, Origin Origin);

public sealed record MapPoint(string Id, PointKind Kind, string Name, Vector2 Position, PlaceKind? Place, Origin Origin);

public sealed class MapData
{
    public required string Name { get; init; }
    public required float Size { get; init; }
    public bool Generated { get; init; }
    /// <summary>Number of farmlands, if it can be told.</summary>
    public int? Farmlands { get; init; }
    public int Trees { get; init; }
    /// <summary>Null if the map has no readable height model.</summary>
    public Terrain? Terrain { get; init; }
    public List<MapLine> Lines { get; } = [];
    public List<MapArea> Areas { get; } = [];
    public List<MapPoint> Points { get; } = [];
    /// <summary>What could not be determined, in plain words. An empty list of lines does not mean there are none.</summary>
    public List<string> Unknown { get; } = [];

    /// <summary>
    /// The size of what lies inside an outline (crossed an odd number of times). This also holds for outlines that join
    /// several parts or cut out a hole, as field polygons of maps often do; the plain corner formula would not.
    /// </summary>
    public static float AreaOf(Vector2[] outline)
    {
        if (outline.Length < 3) return 0;
        var levels = outline.Select(p => (double)p.Y).Distinct().Order().ToArray();
        if (levels.Length < 2) return 0;
        double step = (levels[^1] - levels[0]) / 400, sum = 0;
        var cuts = new List<double>();
        for (int level = 1; level < levels.Length; level++)
        {
            double low = levels[level - 1], height = levels[level] - low;
            int slices = Math.Max(1, (int)Math.Ceiling(height / step));
            for (int s = 0; s < slices; s++)
            {
                double z = low + height * (s + 0.5) / slices;
                cuts.Clear();
                for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
                    if (outline[i].Y > z != outline[j].Y > z)
                        cuts.Add(outline[i].X + (z - outline[i].Y) / ((double)outline[j].Y - outline[i].Y) * ((double)outline[j].X - outline[i].X));
                cuts.Sort();
                for (int i = 1; i < cuts.Count; i += 2) sum += (cuts[i] - cuts[i - 1]) * height / slices;
            }
        }
        return (float)sum;
    }
}
