using System.Globalization;
using System.Numerics;
using System.Text;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>
/// The dwellings of a generated map as decorative houses, in one i3D for the GIANTS Editor: each design's shapes are
/// written once and stood up wherever a plot has room for it, its front door to the road. Plots that are no dwellings,
/// or too small, keep their placeholder.
/// </summary>
public static partial class HallMod
{
    public sealed record Town(byte[] I3d, List<(string Name, byte[] Content)> Textures, int Own, int Standard, int Plain);

    /// <summary>One house on the map: which design, where, and how far turned.</summary>
    public sealed record Stood(HallSpec Spec, bool Own, Vector3 At, float Turn);

    /// <summary>Taller buildings are blocks of flats, which a two-storey house would not stand for.</summary>
    private const float Tallest = 13, Slack = 0.3f;
    /// <summary>How far a house's concrete foot reaches into the ground on a slope.</summary>
    private const float Skirt = 1.5f;

    private static void Foot(HallModel model)
    {
        var spec = model.Spec;
        float x = spec.Width / 2, z = spec.Length / 2, garage = HallModel.GarageLong(spec);
        void Under(float x0, float x1, float z0, float z1) =>
            HallModel.Faces(new(new(x0, -Skirt, z0), new(x1, -0.28f, z1)), model.Concrete, p => new((p.X + p.Z) / 4, p.Y / 4));
        Under(-x - 0.02f, x + 0.02f, -z - 0.02f, z + 0.02f);
        if (!spec.Garage) return;
        if (spec.SideDoor) Under(-x, -x + garage, z, z + HallModel.GarageWide);
        else Under(x, x + HallModel.GarageWide, z - garage, z);
    }

    /// <summary>What a map gets where none of the user's own houses fits.</summary>
    public static IReadOnlyList<HallSpec> StandardHouses { get; } = MakeStandard();

    private static List<HallSpec> MakeStandard()
    {
        var cream = new HallSpec
        {
            Use = HallUse.House, Deco = true, SideDoor = true, Width = 8, Length = 11, Pitch = 40, Sill = 0.9f, WindowHeight = 1.2f,
            FrontWindows = 2, BackWindows = 2, LeftWindows = 2, RightWindows = 3, WallColour = 0xEDE3C8, RoofColour = 0x7A2F28, TrimColour = 0x6B4A34,
        };
        var brick = cream with { Brick = true, WallColour = 0x8C4A36, RoofColour = 0x3B3F45, TrimColour = 0xE4E2DA, PlinthColour = 0x3B3F45 };
        return
        [
            cream with { Name = "Kate", Width = 7, Length = 9.5f, RightWindows = 2, Canopy = true },
            brick with { Name = "Ziegelhaus klein", Width = 7.5f, Length = 10, RightWindows = 2, Dormers = 1 },
            cream with { Name = "Putzhaus", Shutters = true, Canopy = true, Dormers = 1 },
            brick with { Name = "Ziegelhaus", Width = 8.5f, Length = 12, Storeys = 2, Canopy = true },
            cream with { Name = "Gelbes Haus", Width = 9, Length = 13, Storeys = 2, Shutters = true, WallColour = 0xD9B45B, PlinthColour = 0x6B4A34, LeftWindows = 4, RightWindows = 4 },
            cream with { Name = "Walmdachhaus", Width = 9, Length = 14, Roof = HallRoof.Hip, Pitch = 35, Dormers = 1, Canopy = true, WallColour = 0xA7B59A, TrimColour = 0xE4E2DA, LeftWindows = 4, RightWindows = 4 },
            brick with { Name = "Langes Haus", Width = 9.5f, Length = 16, Shutters = true, ShutterColour = 0x2F5D43, Dormers = 2, LeftWindows = 4, RightWindows = 5 },
            cream with { Name = "Giebelhaus schmal", SideDoor = false, Width = 7, Length = 9, WallColour = 0xD99C7A },
            brick with { Name = "Giebelhaus", SideDoor = false, Width = 8, Length = 11, Storeys = 2, Canopy = true },
        ];
    }

    private static float Frontage(HallSpec s) => (s.SideDoor ? s.Length : s.Width) + (s.Garage ? HallModel.GarageWide : 0);
    private static float Depth(HallSpec s) => s.SideDoor ? s.Width : s.Length;

    /// <summary>Which house stands on which plot; a plot left out keeps its placeholder.</summary>
    public static Dictionary<int, Stood> Settle(IReadOnlyList<House> houses, IReadOnlyList<Road> roads, Terrain terrain, IReadOnlyList<HallSpec> own)
    {
        var mine = own.Where(s => s.Use == HallUse.House && s.Deco).Select(s => s.Clamped()).ToList();
        var standard = StandardHouses.Select(s => s.Clamped()).ToList();
        var stood = new Dictionary<int, Stood>();
        for (int n = 0; n < houses.Count; n++)
        {
            var house = houses[n];
            // villages and imported places give their dwellings no roof colour of their own; works, farms and barns do
            if (house.Roof != 0 || house.Height > Tallest) continue;
            var along = Vector2.Normalize(house.Along);
            var across = new Vector2(-along.Y, along.X);
            var road = Toward(roads, house.Centre);
            // the side of the plot that looks at the road, and how wide and deep the plot is seen from there
            bool broad = MathF.Abs(Vector2.Dot(road, across)) >= MathF.Abs(Vector2.Dot(road, along));
            var front = broad ? across : along;
            if (Vector2.Dot(road, front) < 0) front = -front;
            float wide = broad ? house.Length : house.Depth, deep = broad ? house.Depth : house.Length;

            bool Fits(HallSpec s) => Frontage(s) <= wide + Slack && Depth(s) <= deep + Slack;
            var fitting = mine.Where(Fits).ToList();
            bool isOwn = fitting.Count > 0;
            if (!isOwn) fitting = standard.Where(Fits).ToList();
            if (fitting.Count == 0) continue;
            // of those that fill the plot well, one after the other along the street
            float most = fitting.Max(s => Frontage(s) * Depth(s));
            var good = fitting.Where(s => Frontage(s) * Depth(s) >= 0.7f * most).ToList();
            var spec = good[(int)((uint)(n * 7 + n / 3) % good.Count)];

            // a house turns so that its door looks to the road: the door is at its front, or with a long-side door on its left
            float turn = spec.SideDoor ? MathF.Atan2(front.Y, -front.X) : MathF.Atan2(front.X, front.Y);
            turn *= 180 / MathF.PI;
            // its front on the plot's front line, and with the garage the two centred between the neighbours
            var at = house.Centre + front * ((deep - Depth(spec)) / 2);
            var off = !spec.Garage ? Vector3.Zero : spec.SideDoor ? new Vector3(0, 0, HallModel.GarageWide / 2) : new Vector3(HallModel.GarageWide / 2, 0, 0);
            off = HallModel.Turned(off, turn);
            at -= new Vector2(off.X, off.Z);

            var side = new Vector2(-front.Y, front.X);
            float[] ground = [.. new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) }.Select(c =>
            {
                var p = house.Centre + side * (c.Item1 * wide / 2) + front * (c.Item2 * deep / 2);
                return terrain.At(p.X, p.Y);
            })];
            // too steep for any house: it keeps its placeholder, which reaches down to the lowest corner
            if (ground.Max() - ground.Min() > Skirt) continue;
            // the door level with the highest ground, so that it is not buried; the skirt closes the gap below
            float floor = MathF.Max(ground.Min(), ground.Max() - 0.1f);
            stood[n] = new Stood(spec, isOwn, new(at.X, floor, at.Y), turn);
        }
        return stood;
    }

    /// <summary>The direction to the nearest road, a way only where there is no road.</summary>
    private static Vector2 Toward(IReadOnlyList<Road> roads, Vector2 from)
    {
        var best = Vector2.UnitY;
        float nearest = float.MaxValue;
        foreach (bool track in new[] { false, true })
        {
            foreach (var road in roads.Where(r => r.Kind == RoadKind.Track == track))
                for (int i = 0; i + 1 < road.Points.Length; i++)
                {
                    Vector2 a = road.Points[i], ab = road.Points[i + 1] - a;
                    float t = ab.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(from - a, ab) / ab.LengthSquared(), 0, 1);
                    var to = a + ab * t - from;
                    if (to.LengthSquared() >= nearest) continue;
                    (nearest, best) = (to.LengthSquared(), to);
                }
            if (nearest < 60 * 60) break;
        }
        return best.LengthSquared() < 1e-6f ? Vector2.UnitY : Vector2.Normalize(best);
    }

    public static Town Village(IReadOnlyList<House> houses, IReadOnlyList<Road> roads, Terrain terrain, IReadOnlyList<HallSpec> own)
    {
        var c = CultureInfo.InvariantCulture;
        string N(float v) => v.ToString("0.#####", c);
        var stood = Settle(houses, roads, terrain, own);

        var textures = new List<(string, byte[])>();
        var files = new List<string>();
        var materials = new List<string>();
        int File(string path, bool beside)
        {
            int at = files.FindIndex(f => f.Contains($"filename=\"{path}\""));
            if (at >= 0) return at + 1;
            files.Add($"    <File fileId=\"{files.Count + 1}\" filename=\"{path}\"{(beside ? " relativePath=\"true\"" : "")}/>\n");
            return files.Count;
        }
        int Material(string name, int diffuse, string normal = "$data/shared/default_normal.png")
        {
            int id = materials.Count + 1;
            materials.Add($"    <Material name=\"{name}\" materialId=\"{id}\">\n      <Texture fileId=\"{diffuse}\"/>\n      <Normalmap fileId=\"{File(normal, false)}\"/>\n      <Glossmap fileId=\"{File("$data/shared/default_specular.png", false)}\"/>\n    </Material>\n");
            return id;
        }
        var shared = new Dictionary<string, int>();
        int Shared(string name, Func<int> make) => shared.TryGetValue(name, out var id) ? id : shared[name] = make();
        int Plain(string name, string attributes)
        {
            materials.Add($"    <Material name=\"{name}\" materialId=\"{materials.Count + 1}\" {attributes}/>\n");
            return materials.Count;
        }
        int Texture(string name, Func<byte[]> make)
        {
            var path = "textures/" + name;
            if (textures.All(t => t.Item1 != name)) textures.Add((name, make()));
            return File(path, true);
        }

        var shapes = new StringBuilder();
        var scene = new StringBuilder();
        int node = 1, shape = 0;

        int Shape(string name, HallMesh mesh, bool cooked)
        {
            AppendShape(shapes, name, ++shape, mesh, cooked);
            return shape;
        }

        // the shapes of each design, made when it is first stood up
        var designs = new Dictionary<HallSpec, List<(string Name, int Shape, int Material, string Look)>>();
        List<(string, int, int, string)> Design(HallSpec spec)
        {
            if (designs.TryGetValue(spec, out var made)) return made;
            var model = HallModel.Build(spec);
            Foot(model);
            var key = $"haus{designs.Count + 1:00}";
            var parts = new List<(string, int, int, string)>();
            const string shown = "clipDistance=\"600\" castsShadows=\"true\" receiveShadows=\"true\"", still = "clipDistance=\"600\" receiveShadows=\"true\"";
            void Add(string name, HallMesh mesh, Func<int> material, string look = shown)
            {
                if (mesh.Indices.Count > 0) parts.Add((name, Shape($"{key}_{name}", mesh, false), material(), look));
            }
            Add("waende", model.Paint, () => Material($"{key}_farbe", Texture($"{key}_farbe.dds", () => PaintTexture(model.Spec))));
            Add("fassade", model.Facade, () => Material($"{key}_fassade", Texture($"{key}_fassade.dds", () => FacadeTexture(model.Spec))));
            Add("ziegel", model.Tiles, () => Material($"{key}_ziegel", Texture($"{key}_ziegel.dds", () => TileTexture(model.Spec))));
            Add("dachinnen", model.Inside, () => Material($"{key}_innen", Texture($"{key}_innen.dds", () => InsideTexture(model.Spec))));
            Add("holz", model.Wood, () => Shared("wood", () => Material("holz_mat", Texture("holz.dds", WoodTexture))));
            Add("sockel", model.Concrete, () => Shared("concrete", () => Material("beton_mat", File(Concrete + "diffuse.png", false), Concrete + "normal.png")));
            Add("zimmer", model.Rooms, () => Shared("rooms", () => Material("zimmer_mat", File("$data/maps/mapEU/textures/windowsRoomInteriorsDay_diffuse.png", false))), still);
            Add("vorhaenge", model.Curtains, () => Shared("curtains", () =>
            {
                int id = Material("vorhang_mat", File("$data/maps/textures/shared/windowsCurtains01_diffuse.png", false));
                materials[id - 1] = materials[id - 1].Replace($"materialId=\"{id}\">", $"materialId=\"{id}\" alphaBlending=\"true\">");
                return id;
            }), still);
            Add("glas", model.Glass, () => Shared("glass", () => Plain("glas_mat", "diffuseColor=\"0.1 0.13 0.16 0.3\" specularColor=\"0.5 0.5 0.5\" alphaBlending=\"true\"")), still);

            var solid = new HallMesh();
            foreach (var box in model.Solids) HallModel.Faces(box, solid, _ => Vector2.Zero);
            foreach (int i in model.RoofSolid.Indices)
            {
                solid.Indices.Add(solid.Vertices.Count);
                solid.Vertices.Add(model.RoofSolid.Vertices[i]);
            }
            parts.Add(("kollision", Shape($"{key}_kollision", solid, true), Shared("collision", () => Plain("kollision_mat", "diffuseColor=\"0.5 0.5 0.5 1\"")),
                "static=\"true\" collisionFilterGroup=\"0x1034\" collisionFilterMask=\"0xfffffbff\" nonRenderable=\"true\""));
            return designs[spec] = parts;
        }

        var placeholders = HouseModels.Build(houses, terrain);
        for (int n = 0; n < houses.Count; n++)
        {
            if (stood.TryGetValue(n, out var house))
            {
                var parts = Design(house.Spec);
                var at = house.At;
                scene.Append(c, $"      <TransformGroup name=\"haus_{n + 1}\" nodeId=\"{++node}\" translation=\"{N(at.X)} {N(at.Y)} {N(at.Z)}\" rotation=\"0 {N(house.Turn)} 0\">\n");
                foreach (var (name, id, material, look) in parts)
                    scene.Append(c, $"        <Shape name=\"{name}\" shapeId=\"{id}\" nodeId=\"{++node}\" {look} materialIds=\"{material}\"/>\n");
                scene.Append("      </TransformGroup>\n");
                continue;
            }
            var mesh = new HallMesh();
            var model = placeholders[n];
            var centre = model.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + v.P) / model.Vertices.Count;
            mesh.Vertices.AddRange(model.Vertices.Select(v => (v.P - centre, v.Uv, v.Normal)));
            mesh.Indices.AddRange(model.Indices);
            int plain = Shared("plain", () => Material("platzhalter_mat", Texture(HouseModels.Texture, HouseModels.Colours)));
            scene.Append(c, $"      <Shape name=\"platzhalter_{n + 1}\" shapeId=\"{Shape($"platzhalter_{n + 1}", mesh, true)}\" nodeId=\"{++node}\" translation=\"{N(centre.X)} {N(centre.Y)} {N(centre.Z)}\" static=\"true\" collisionFilterGroup=\"0x601c\" collisionFilterMask=\"0xfffffbff\" clipDistance=\"600\" castsShadows=\"true\" receiveShadows=\"true\" materialIds=\"{plain}\"/>\n");
        }

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>\n");
        text.Append("<i3D name=\"haeuser\" version=\"1.6\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://i3d.giants.ch/schema/i3d-1.6.xsd\">\n");
        text.Append("  <Asset>\n    <Export program=\"PDA Studio\" version=\"1\"/>\n  </Asset>\n  <Files>\n").Append(string.Concat(files));
        text.Append("  </Files>\n  <Materials>\n").Append(string.Concat(materials));
        text.Append("  </Materials>\n  <Shapes>\n").Append(shapes).Append("  </Shapes>\n  <Scene>\n");
        text.Append("    <TransformGroup name=\"haeuser\" nodeId=\"1\">\n").Append(scene).Append("    </TransformGroup>\n  </Scene>\n</i3D>\n");
        return new Town(Encoding.Latin1.GetBytes(text.ToString()), textures,
            stood.Values.Count(s => s.Own), stood.Values.Count(s => !s.Own), houses.Count - stood.Count);
    }
}
