using System.Numerics;
using System.Xml.Linq;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Text;

namespace PdaStudio.Render;

/// <summary>
/// Lays the models of a generated map onto the ground of a map made elsewhere. That ground has to show the same
/// real landscape; it may be turned, shifted and scaled in height against ours. The map is only read.
/// </summary>
public static class TerrainFit
{
    /// <summary>A place p of their map shows what lies at R(Degrees)·p + Shift in ours.</summary>
    public sealed record Fit(float Degrees, Vector2 Shift, float Correlation)
    {
        private float Cos => MathF.Cos(Degrees * MathF.PI / 180);
        private float Sin => MathF.Sin(Degrees * MathF.PI / 180);

        public Vector2 ToOurs(Vector2 p) => new Vector2(Cos * p.X - Sin * p.Y, Sin * p.X + Cos * p.Y) + Shift;

        public Vector2 Direction(Vector2 d) => new(Cos * d.X + Sin * d.Y, -Sin * d.X + Cos * d.Y);

        /// <summary>A place of our map in theirs.</summary>
        public Vector2 ToTheirs(Vector2 q) => Direction(q - Shift);
    }

    /// <summary>Below this the two grounds are not taken to be the same landscape.</summary>
    public const float Enough = 0.98f;
    private const float MostDegrees = 10, MostShift = 600;

    /// <summary>The height model of a map, read through its map i3d (heightScale, unitsPerPixel, dem.png).</summary>
    public static Terrain Read(string i3dPath)
    {
        var scene = XDocument.Load(i3dPath);
        var terrain = scene.Descendants("TerrainTransformGroup").FirstOrDefault()
                      ?? throw new InvalidOperationException(L.T("Kein Terrain in der i3d gefunden."));
        var folder = Path.GetDirectoryName(Path.GetFullPath(i3dPath))!;
        float Number(string name, float otherwise) =>
            float.TryParse((string?)terrain.Attribute(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : otherwise;
        var id = (string?)terrain.Attribute("heightMapId");
        var name = (string?)scene.Descendants("File").FirstOrDefault(f => (string?)f.Attribute("fileId") == id)?.Attribute("filename");
        var dem = name is null || name.StartsWith('$') ? null : Path.GetFullPath(Path.Combine(folder, name));
        if (dem is null || !File.Exists(dem)) dem = Path.Combine(folder, "data", "dem.png");
        if (!File.Exists(dem)) throw new InvalidOperationException(L.T("Höhenmodell (dem.png) nicht gefunden."));

        var (w, h, depth, data) = Png.DecodeGray(File.ReadAllBytes(dem));
        float scale = Number("heightScale", 255);
        var heights = new float[w * h];
        for (int i = 0; i < heights.Length; i++)
            heights[i] = depth == 16 ? ((data[i * 2] << 8) | data[i * 2 + 1]) / 65535f * scale : data[i] / 255f * scale;
        return new Terrain { Width = w, Height = h, Heights = heights, Size = (w - 1) * Number("unitsPerPixel", 1) };
    }

    /// <summary>Turn and shift under which the two grounds rise and fall alike.</summary>
    public static Fit Find(Terrain ours, Terrain theirs)
    {
        float reach = MathF.Min(ours.Size, theirs.Size) * 0.32f;
        const int Side = 40;
        var places = new Vector2[Side * Side];
        var there = new float[places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = new Vector2(i % Side, i / Side) / (Side - 1) * 2 * reach - new Vector2(reach);
            there[i] = theirs.At(places[i].X, places[i].Y);
        }
        float mean = there.Average();
        for (int i = 0; i < there.Length; i++) there[i] -= mean;
        float spread = MathF.Sqrt(there.Sum(v => v * v));
        if (spread / Side < 0.3f) throw new InvalidOperationException(L.T("Das Gelände dieser Map ist zu flach, um die Lage daran zu erkennen."));

        float Score(float degrees, Vector2 shift)
        {
            var fit = new Fit(degrees, shift, 0);
            double sum = 0, squares = 0, product = 0;
            for (int i = 0; i < places.Length; i++)
            {
                var q = fit.ToOurs(places[i]);
                float v = ours.At(q.X, q.Y);
                sum += v;
                squares += (double)v * v;
                product += (double)v * there[i];
            }
            double own = squares - sum * sum / places.Length;
            return own <= 1e-6 ? -1 : (float)(product / (Math.Sqrt(own) * spread));
        }

        // every turn and shift roughly, then ever finer around the best few
        List<Fit> Around(IEnumerable<Fit> centres, float degreeStep, int degreeSteps, float shiftStep, int shiftSteps, int keep)
        {
            var tries = centres.SelectMany(c =>
                from a in Enumerable.Range(-degreeSteps, 2 * degreeSteps + 1)
                from x in Enumerable.Range(-shiftSteps, 2 * shiftSteps + 1)
                from z in Enumerable.Range(-shiftSteps, 2 * shiftSteps + 1)
                select (Degrees: c.Degrees + a * degreeStep, Shift: c.Shift + new Vector2(x, z) * shiftStep)).ToList();
            return tries.AsParallel().Select(t => new Fit(t.Degrees, t.Shift, Score(t.Degrees, t.Shift)))
                        .OrderByDescending(f => f.Correlation).Take(keep).ToList();
        }

        var best = Around([new Fit(0, Vector2.Zero, 0)], 1, (int)MostDegrees, 30, (int)(MostShift / 30), 8);
        best = Around(best, 0.25f, 3, 8, 3, 3);
        best = Around(best, 0.08f, 3, 2, 4, 1);
        best = Around(best, 0.02f, 3, 0.5f, 4, 1);
        return best[0];
    }

    /// <summary>The network where it belongs in their map; what falls outside it is left out.</summary>
    public static I3dAssets.Network Apply(I3dAssets.Network network, Fit fit, Terrain theirs)
    {
        float half = theirs.Size / 2;
        bool Inside(Vector2 p) => MathF.Abs(p.X) <= half && MathF.Abs(p.Y) <= half;

        var roads = new List<Road>();
        foreach (var road in network.Roads)
        {
            var piece = new List<Vector2>();
            void Close()
            {
                if (piece.Count > 1) roads.Add(road with { Points = [.. piece], Heights = [.. piece.Select(p => theirs.At(p.X, p.Y))] });
                piece.Clear();
            }
            foreach (var p in road.Points.Select(fit.ToTheirs))
                if (Inside(p)) piece.Add(p);
                else Close();
            Close();
        }
        // a bridge keeps its height above the ground at its two ends
        float Height(Vector2 q, float height)
        {
            var p = fit.ToTheirs(q);
            return theirs.At(p.X, p.Y) + height - network.Terrain.At(q.X, q.Y);
        }
        return network with
        {
            Roads = roads,
            Terrain = theirs,
            Bridges = [.. network.Bridges.Where(b => Inside(fit.ToTheirs(b.From)) && Inside(fit.ToTheirs(b.To)))
                .Select(b => b with { From = fit.ToTheirs(b.From), To = fit.ToTheirs(b.To), FromHeight = Height(b.From, b.FromHeight), ToHeight = Height(b.To, b.ToHeight) })],
            Trees = [.. network.Trees.Select(fit.ToTheirs).Where(Inside)],
            Villages = [.. network.Villages.Select(v => v with { Centre = fit.ToTheirs(v.Centre) })],
            Houses = [.. network.Houses.Where(h => Inside(fit.ToTheirs(h.Centre)))
                .Select(h => h with { Centre = fit.ToTheirs(h.Centre), Along = fit.Direction(h.Along) })],
        };
    }
}
