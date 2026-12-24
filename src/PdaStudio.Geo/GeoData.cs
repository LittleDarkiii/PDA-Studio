namespace PdaStudio.Geo;

/// <summary>A feature in the metres of the map (X east, Z south of its centre), with what is asked about it often.</summary>
public sealed class LocalFeature
{
    public required GeoFeature Source { get; init; }
    public required (double X, double Z)[][] Parts { get; init; }
    public double MinX, MinZ, MaxX, MaxZ;
    public GeoLayer Layer;

    /// <summary>Metres of line.</summary>
    public double Length() => Parts.Sum(p => p.Zip(p.Skip(1)).Sum(s => Math.Sqrt(Sq(s.Second.X - s.First.X) + Sq(s.Second.Z - s.First.Z))));

    /// <summary>Square metres of an area; rings inside others count as holes.</summary>
    public double Area()
    {
        double sum = 0;
        foreach (var ring in Parts)
        {
            double a = 0;
            for (int i = 0; i + 1 < ring.Length; i++) a += ring[i].X * ring[i + 1].Z - ring[i + 1].X * ring[i].Z;
            int depth = Parts.Count(other => other != ring && Inside(other, ring[0].X, ring[0].Z));
            sum += Math.Abs(a / 2) * (depth % 2 == 0 ? 1 : -1);
        }
        return sum;
    }

    public bool Contains(double x, double z) =>
        x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ && Parts.Count(r => Inside(r, x, z)) % 2 == 1;

    public double Distance(double x, double z)
    {
        double best = double.MaxValue;
        foreach (var part in Parts)
            for (int i = 0; i + 1 < part.Length; i++)
            {
                var (ax, az) = part[i];
                double dx = part[i + 1].X - ax, dz = part[i + 1].Z - az;
                double t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / Math.Max(dx * dx + dz * dz, 1e-9), 0, 1);
                best = Math.Min(best, Sq(x - ax - dx * t) + Sq(z - az - dz * t));
            }
        return Math.Sqrt(best);
    }

    private static double Sq(double v) => v * v;

    private static bool Inside((double X, double Z)[] ring, double x, double z)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if (ring[i].Z > z != ring[j].Z > z && x < (ring[j].X - ring[i].X) * (z - ring[i].Z) / (ring[j].Z - ring[i].Z) + ring[i].X)
                inside = !inside;
        return inside;
    }
}

/// <summary>Everything loaded for one area.</summary>
public sealed class GeoData
{
    public required MapArea Area { get; init; }
    public required IReadOnlyList<LocalFeature> Features { get; init; }
    public required string Source { get; init; }

    public static GeoData Build(MapArea area, IEnumerable<GeoFeature> features, string source)
    {
        var frame = new LocalFrame(area.Centre);
        var list = new List<LocalFeature>();
        // the same object can come with two of the requests
        foreach (var f in features.DistinctBy(f => f.Id))
        {
            var parts = f.Parts.Select(p => p.Select(frame.ToLocal).ToArray()).ToArray();
            var local = new LocalFeature { Source = f, Parts = parts, Layer = f.Layer };
            local.MinX = parts.Min(p => p.Min(q => q.X)); local.MaxX = parts.Max(p => p.Max(q => q.X));
            local.MinZ = parts.Min(p => p.Min(q => q.Z)); local.MaxZ = parts.Max(p => p.Max(q => q.Z));
            list.Add(local);
        }
        // a field way whose middle lies in a wood is a forest way
        var woods = list.Where(f => f.Layer == GeoLayer.Forest).ToList();
        foreach (var way in list.Where(f => f.Layer == GeoLayer.Track))
        {
            var line = way.Parts[0];
            var (x, z) = line.Length > 2 ? line[line.Length / 2] : ((line[0].X + line[^1].X) / 2, (line[0].Z + line[^1].Z) / 2);
            if (woods.Any(w => w.Contains(x, z))) way.Layer = GeoLayer.ForestTrack;
        }
        return new GeoData { Area = area, Features = list, Source = source };
    }

    /// <summary>The object at a spot: a way close to it before the smallest area around it.</summary>
    public LocalFeature? At(double x, double z, double reach, Func<GeoLayer, bool> visible)
    {
        LocalFeature? line = null;
        double best = reach;
        foreach (var f in Features)
        {
            if (!visible(f.Layer) || f.Layer.IsArea() || x < f.MinX - reach || x > f.MaxX + reach || z < f.MinZ - reach || z > f.MaxZ + reach) continue;
            double d = f.Distance(x, z);
            if (d <= best) (line, best) = (f, d);
        }
        if (Features.LastOrDefault(f => f.Layer == GeoLayer.Building && visible(f.Layer) && f.Contains(x, z)) is { } house) return house;
        return line ?? Features.Where(f => f.Layer.IsArea() && visible(f.Layer) && f.Contains(x, z))
            .MinBy(f => (f.MaxX - f.MinX) * (f.MaxZ - f.MinZ));
    }
}
