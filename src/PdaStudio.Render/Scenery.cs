using PdaStudio.Text;
using System.Globalization;
using System.Numerics;
using System.Security;
using System.Text;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// Trees, street lamps and wayside shrines as references to the game's own models, the way the game's maps place
/// them: nothing is copied or rebuilt. They stand on the height model.
/// </summary>
public static class Scenery
{
    private const string Trees = "data/maps/trees/";
    public const string Lamp = "data/placeables/mapEU/brandless/lightsResidential/lightPole02/lightPole02.i3d";
    public const string Shrine = "data/maps/mapEU/textures/buildings/crossroadsShrine/crossroadsShrine.i3d";
    private const float LampSpacing = 30, LampReach = 40, ShrineSpacing = 450;

    // as often as they appear here
    private static readonly string[] Deciduous =
    [
        "oak/oak_stage04", "oak/oak_stage04", "oak/oak_stage03", "oak/oak_stage05", "beech/beech_stage06_var01", "beech/beech_stage06_var02",
        "beech/beech_stage04", "beech/beech_stage05", "aspen/aspen_stage06_var01", "aspen/aspen_stage04", "betulaErmanii/betulaErmanii_stage03",
        "betulaErmanii/betulaErmanii_stage04", "tiliaAmurensis/tiliaAmurensis_stage03",
    ];
    private static readonly string[] Pines =
    [
        "pinusSylvestris/pinusSylvestris_stage04", "pinusSylvestris/pinusSylvestris_stage05", "pinusSylvestris/pinusSylvestris_stage03",
        "lodgepolePine/lodgepolePine_stage03", "lodgepolePine/lodgepolePine_stage03Var2",
    ];
    private static readonly string[] Young =
    [
        "oak/oak_stage01", "beech/beech_stage01", "beech/beech_stage02", "aspen/aspen_stage02",
        "pinusSylvestris/pinusSylvestris_stage01", "downyServiceBerry/downyServiceBerry_stage02", "boxelder/boxelder_stage01",
    ];
    private const float StandSize = 70;

    public readonly record struct Placed(string Model, Vector3 Position, float Turn);

    public static List<Placed> Vegetation(I3dAssets.Network network)
    {
        var placed = new List<Placed>();
        foreach (var p in network.Trees)
        {
            // none on a road, wherever it came from
            if (network.Roads.Any(r => Distance(p, r) < r.Width / 2 + 1.5f)) continue;
            uint hash = Hash(p);
            // whole stands of pines, of deciduous trees and of both, as a forest has them
            uint stand = Hash(new Vector2(MathF.Floor(p.X / StandSize), MathF.Floor(p.Y / StandSize)));
            var species = (stand % 5) switch { 0 or 1 => Pines, 2 => hash / 11 % 2 == 0 ? Pines : Deciduous, _ => Deciduous };
            placed.Add(new Placed(Trees + species[hash / 7 % (uint)species.Length] + ".i3d", Stand(network.Terrain, p), hash / 97 % 360));

            if (hash / 13 % 3 != 0) continue;
            var beside = p + new Vector2(hash / 101 % 7 - 3f, hash / 709 % 7 - 3f);
            if (network.Roads.Any(r => Distance(beside, r) < r.Width / 2 + 1.5f)) continue;
            placed.Add(new Placed(Trees + Young[hash / 17 % (uint)Young.Length] + ".i3d", Stand(network.Terrain, beside), hash / 31 % 360));
        }
        return placed;
    }

    /// <summary>Along the streets of the villages, one side and the other in turn.</summary>
    public static List<Placed> Lamps(I3dAssets.Network network)
    {
        var placed = new List<Placed>();
        foreach (var road in network.Roads.Where(r => r.Kind != RoadKind.Track && !r.Drive && r.Points.Length > 1))
        {
            float next = LampSpacing / 2;
            int side = 1;
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                Vector2 a = road.Points[i], b = road.Points[i + 1];
                float length = Vector2.Distance(a, b);
                if (length < 0.01f) continue;
                var way = (b - a) / length;
                for (; next <= length; next += LampSpacing)
                {
                    var p = a + way * next + new Vector2(way.Y, -way.X) * side * (road.Width / 2 + 0.8f);
                    side = -side;
                    // a real town has no round village area: there the houses say where it is
                    if (network.LampsAtHouses ? !network.Houses.Any(h => Vector2.Distance(h.Centre, p) < LampReach)
                        : !network.Villages.Any(v => Vector2.Distance(v.Centre, p) < v.Radius)) continue;
                    if (network.Roads.Any(r => Distance(p, r) < r.Width / 2 + 0.5f)) continue;       // at a junction
                    if (network.Houses.Any(h => Vector2.Distance(h.Centre, p) < MathF.Min(h.Length, h.Depth) / 2)) continue;
                    if (placed.Any(o => Vector2.Distance(new Vector2(o.Position.X, o.Position.Z), p) < LampSpacing / 2)) continue;
                    placed.Add(new Placed(Lamp, Stand(network.Terrain, p), 0));
                }
                next -= length;
            }
        }
        return placed;
    }

    /// <summary>Where a field track leaves a road outside the villages, far apart from one another.</summary>
    public static List<Placed> Shrines(I3dAssets.Network network)
    {
        var placed = new List<Placed>();
        var roads = network.Roads.Where(r => r.Kind != RoadKind.Track && !r.Drive && r.Points.Length > 1).ToList();
        foreach (var track in network.Roads.Where(r => r.Kind == RoadKind.Track && !r.Drive && r.Points.Length > 1))
            foreach (var (end, before) in new[] { (track.Points[0], track.Points[1]), (track.Points[^1], track.Points[^2]) })
            {
                if (roads.FirstOrDefault(r => Distance(end, r) < r.Width / 2 + 1) is not { } road) continue;
                if (network.Villages.Any(v => Vector2.Distance(v.Centre, end) < v.Radius + 80)) continue;
                var along = before - end;
                if (along.LengthSquared() < 0.01f) continue;
                along = Vector2.Normalize(along);
                // in the corner between the road and the track
                var p = end + along * (road.Width / 2 + 3) + new Vector2(along.Y, -along.X) * (track.Width / 2 + 2);
                if (MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)) > network.Terrain.Size / 2 - 5) continue;
                if (network.Roads.Any(r => Distance(p, r) < r.Width / 2 + 0.8f)) continue;
                if (placed.Any(o => Vector2.Distance(new Vector2(o.Position.X, o.Position.Z), p) < ShrineSpacing)) continue;
                // it looks to the road
                placed.Add(new Placed(Shrine, Stand(network.Terrain, p), MathF.Atan2(-along.X, -along.Y) * 180 / MathF.PI));
            }
        return placed;
    }

    /// <summary>The i3D file: the models it refers to, and one node per object, grouped in squares of 256 m.</summary>
    public static string Xml(string name, IReadOnlyList<Placed> placed, string gameFolder)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.###", c);

        var models = placed.Select(p => p.Model).Distinct().Order(StringComparer.Ordinal).ToList();
        if (models.FirstOrDefault(m => !File.Exists(Path.Combine(gameFolder, m))) is { } missing)
            throw new InvalidOperationException(L.F($"Dieses Modell fehlt im Spielordner: {missing}"));

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n");
        text.Append($"<i3D name=\"{name}\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n  <Files>\n");
        for (int i = 0; i < models.Count; i++)
            text.Append($"    <File fileId=\"{i + 1}\" filename=\"${SecurityElement.Escape(models[i])}\"/>\n");
        text.Append($"  </Files>\n  <Scene>\n    <TransformGroup name=\"{name}\" nodeId=\"1\">\n");
        int node = 1;
        foreach (var square in placed.GroupBy(p => (X: (int)MathF.Floor(p.Position.X / RoadNetworkMesh.TileSize),
                                                    Z: (int)MathF.Floor(p.Position.Z / RoadNetworkMesh.TileSize)))
                     .OrderBy(g => g.Key.Z).ThenBy(g => g.Key.X))
        {
            text.Append($"      <TransformGroup name=\"{name}_{Tile(square.Key.X)}_{Tile(square.Key.Z)}\" nodeId=\"{++node}\">\n");
            foreach (var p in square)
                text.Append($"        <ReferenceNode name=\"{Path.GetFileNameWithoutExtension(p.Model)}\" translation=\"{N(p.Position.X)} {N(p.Position.Y)} {N(p.Position.Z)}\""
                            + $" rotation=\"0 {N(p.Turn)} 0\" referenceId=\"{models.IndexOf(p.Model) + 1}\" nodeId=\"{++node}\"/>\n");
            text.Append("      </TransformGroup>\n");
        }
        text.Append("    </TransformGroup>\n  </Scene>\n</i3D>\n");
        return text.ToString();
    }

    private static string Tile(int v) => v < 0 ? $"m{-v}" : $"{v}";

    private static Vector3 Stand(Terrain terrain, Vector2 p) => new(p.X, terrain.At(p.X, p.Y), p.Y);

    private static uint Hash(Vector2 p) =>
        unchecked((uint)(int)MathF.Round(p.X * 10) * 73856093u ^ (uint)(int)MathF.Round(p.Y * 10) * 19349663u) >> 3;

    private static float Distance(Vector2 p, Road road)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < road.Points.Length; i++)
        {
            var (a, ab) = (road.Points[i], road.Points[i + 1] - road.Points[i]);
            float t = Math.Clamp(Vector2.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
            best = MathF.Min(best, Vector2.DistanceSquared(p, a + ab * t));
        }
        return MathF.Sqrt(best);
    }
}
