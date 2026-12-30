using System.Numerics;

namespace PdaStudio.Render;

/// <summary>Halls have a gable or a single slope, houses a gable or a hipped roof.</summary>
public enum HallRoof { Gable, Mono, Hip }

/// <summary>What the building is for.</summary>
public enum HallUse { Shed, Chickens, Sheep, Pigs, Cows, House }

/// <summary>What the user sets for a hall. Metres and degrees; the width runs along x, the length along z.</summary>
public sealed record HallSpec
{
    public string Name { get; init; } = "Halle";
    public HallUse Use { get; init; }
    /// <summary>A fenced run beside the chicken stable; the larger animals always have theirs.</summary>
    public bool Run { get; init; } = true;
    public bool HasRun => Large || Use == HallUse.Chickens && Run;
    /// <summary>Animals too large to step over a trough, fed along the hall's wall and given water.</summary>
    public bool Large => Use is HallUse.Sheep or HallUse.Pigs or HallUse.Cows;
    /// <summary>Eggs and wool come out on pallets.</summary>
    public bool Pallets => Use is HallUse.Chickens or HallUse.Sheep;
    public bool Stable => Use is not (HallUse.Shed or HallUse.House);
    public bool House => Use == HallUse.House;
    /// <summary>A house: one or two storeys, plaster or brick outside.</summary>
    public int Storeys { get; init; } = 1;
    public bool Brick { get; init; }
    /// <summary>A house for looking at only: closed, rooms and curtains behind its windows as pictures.</summary>
    public bool Deco { get; init; }
    public bool Closed => House && Deco;
    public int PlinthColour { get; init; } = 0x7D8488;
    /// <summary>A house: shutters beside its windows, a canopy over the door, dormers to each side of the roof, a garage on the right.</summary>
    public bool Shutters { get; init; }
    public int ShutterColour { get; init; } = 0x2F5D43;
    public bool Canopy { get; init; }
    public int Dormers { get; init; }
    public bool Garage { get; init; }
    /// <summary>The front door in a long side, the left one, instead of the gable end; the garage then stands at the front gable.</summary>
    public bool SideDoor { get; init; }
    /// <summary>How far the stable built on to the right wall reaches out.</summary>
    public float Annex { get; init; } = 5;
    public float Width { get; init; } = 14;
    public float Length { get; init; } = 22;
    public float Eaves { get; init; } = 4.5f;
    public HallRoof Roof { get; init; } = HallRoof.Gable;
    public float Pitch { get; init; } = 15;
    public int WallColour { get; init; } = 0x6F7F73;
    public int RoofColour { get; init; } = 0x7D8488;
    public int TrimColour { get; init; } = 0xE4E2DA;
    public int InsideColour { get; init; } = 0xC9CBC8;
    public int FrontGates { get; init; } = 1;
    public int SideGates { get; init; }
    public float GateWidth { get; init; } = 4.5f;
    public float GateHeight { get; init; } = 3.8f;
    /// <summary>Doors for people, in the left wall.</summary>
    public int Doors { get; init; } = 1;
    /// <summary>Windows wanted per wall; "right" is the stable's outer wall where a stable stands there.</summary>
    public int FrontWindows { get; init; }
    public int BackWindows { get; init; }
    public int LeftWindows { get; init; }
    public int RightWindows { get; init; }
    public float WindowWidth { get; init; } = 1.2f;
    public float WindowHeight { get; init; } = 1;
    /// <summary>Height of a window's lower edge above the ground.</summary>
    public float Sill { get; init; } = 1.3f;

    /// <summary>Every value inside what a hall can be built with.</summary>
    public HallSpec Clamped()
    {
        if (House) return AsHouse();
        float eaves = Math.Clamp(Eaves, 3, 8);
        return this with
        {
            Width = Math.Clamp(Width, 8, 30), Length = Math.Clamp(Length, 8, 50), Eaves = eaves, Pitch = Math.Clamp(Pitch, 5, 30), Roof = Roof == HallRoof.Hip ? HallRoof.Gable : Roof,
            FrontGates = Math.Clamp(FrontGates, 0, 3), SideGates = Stable ? 0 : Math.Clamp(SideGates, 0, 5), Annex = Math.Clamp(Annex, 3, 8),
            Doors = Math.Clamp(Doors, 0, 2),
            FrontWindows = Math.Clamp(FrontWindows, 0, 8), BackWindows = Math.Clamp(BackWindows, 0, 8),
            LeftWindows = Math.Clamp(LeftWindows, 0, 12), RightWindows = Math.Clamp(RightWindows, 0, 12),
            WindowWidth = Math.Clamp(WindowWidth, 0.6f, 3), WindowHeight = Math.Clamp(WindowHeight, 0.5f, 2.5f), Sill = Math.Clamp(Sill, 0.6f, 4), GateWidth = Math.Clamp(GateWidth, 2.5f, 8), GateHeight = Math.Clamp(GateHeight, 2.5f, eaves - 0.3f),
        };
    }

    public const float StoreyHigh = 2.8f;

    private HallSpec AsHouse()
    {
        int storeys = Math.Clamp(Storeys, 1, 2);
        // a low house's eaves would reach into the garage's roof, and into a canopy where they run above it
        float lift = storeys == 1 && (Garage || Canopy && (Roof == HallRoof.Hip || SideDoor)) ? 0.4f : 0;
        return this with
        {
            Storeys = storeys, Width = Math.Clamp(Width, 6, 14), Length = Math.Clamp(Length, 6, 20), Eaves = storeys * StoreyHigh + 0.3f + lift,
            Pitch = Math.Clamp(Pitch, 20, 45), Roof = Roof == HallRoof.Hip ? HallRoof.Hip : HallRoof.Gable, Dormers = Math.Clamp(Dormers, 0, 3), FrontGates = 0, SideGates = 0, Doors = 1,
            FrontWindows = Math.Clamp(FrontWindows, 0, 8), BackWindows = Math.Clamp(BackWindows, 0, 8),
            LeftWindows = Math.Clamp(LeftWindows, 0, 12), RightWindows = Math.Clamp(RightWindows, 0, 12),
            WindowWidth = Math.Clamp(WindowWidth, 0.6f, 2.4f), WindowHeight = Math.Clamp(WindowHeight, 0.5f, 1.5f), Sill = Math.Clamp(Sill, 0.6f, 1.2f),
        };
    }

    public int Price => House ? (int)MathF.Round(Width * Length * Storeys * 650 / 500f) * 500 + Dormers * 3000 + (Garage ? 7000 : 0) : (int)MathF.Round(Width * Length * (90 + 18 * Eaves) / 500f) * 500 + (Stable ? (int)MathF.Round(Annex * Length * 150 / 500f) * 500 + 2000 : 0);
}

/// <summary>Triangles of one material.</summary>
public sealed class HallMesh
{
    public List<(Vector3 P, Vector2 Uv, Vector3 Normal)> Vertices { get; } = [];
    public List<int> Indices { get; } = [];

    /// <summary>A flat convex face seen from <paramref name="outward"/>; corners in order around it.</summary>
    public void Face(Vector3 outward, Func<Vector3, Vector2> uv, params Vector3[] corners)
    {
        for (int k = 1; k + 1 < corners.Length; k++)
        {
            Vector3 a = corners[0], b = corners[k], c = corners[k + 1];
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.Length() < 1e-5f) continue;       // no area: the game cannot cook it
            var normal = Vector3.Normalize(cross);
            if (Vector3.Dot(normal, outward) < 0) { normal = -normal; (b, c) = (c, b); }
            int first = Vertices.Count;
            foreach (var p in new[] { a, b, c }) Vertices.Add((p, uv(p), normal));
            Indices.AddRange([first, first + 1, first + 2]);
        }
    }
}

/// <summary>A box, by its two opposite corners.</summary>
public readonly record struct HallBox(Vector3 Min, Vector3 Max);

/// <summary>One moving leaf: where it is closed and open, seen from its gate, and its shape around its own origin.</summary>
public sealed class HallLeaf
{
    public Vector3 Closed { get; init; }
    public Vector3 Open { get; init; }
    /// <summary>Degrees about the upright it turns when open.</summary>
    public float OpenTurn { get; init; }
    public HallMesh Mesh { get; } = new();
    public HallBox Solid { get; init; }
}

/// <summary>A gate or a door that opens: its place in the wall, turned so that x runs along the wall and z out of it.</summary>
public sealed class HallMover
{
    public bool Door { get; init; }
    public Vector3 Pivot { get; init; }
    public float Turn { get; init; }
    public List<HallLeaf> Leaves { get; } = [];
    /// <summary>Where a player or vehicle is offered to open it, seen from the gate.</summary>
    public HallBox Trigger { get; init; }

    /// <summary>A point of a leaf in the hall.</summary>
    public Vector3 World(HallLeaf leaf, Vector3 p, bool open) =>
        Pivot + HallModel.Turned((open ? leaf.Open : leaf.Closed) + HallModel.Turned(p, open ? leaf.OpenTurn : 0), Turn);
}

/// <summary>
/// The hall as geometry: the one source for the preview, the store picture, the model of the mod and its collision.
/// Sheet metal walls and roof with inner faces, a concrete floor, a steel frame, sliding gates, doors and lamps.
/// </summary>
public sealed partial class HallModel
{
    public const int Wall = 0, RoofSheet = 1, Trim = 2, Steel = 3;
    private const float Thick = 0.15f, Rib = 0.035f, Period = 0.3f, Overhang = 0.4f, FloorTop = 0.03f, DoorWidth = 1, DoorHeight = 2.1f;

    public HallSpec Spec { get; }
    /// <summary>All painted parts; which colour is told by the texture coordinates.</summary>
    public HallMesh Paint { get; } = new();
    public HallMesh Concrete { get; } = new();
    /// <summary>The sheet lining walls and roof inside, with a texture of its own.</summary>
    public HallMesh Inside { get; } = new();
    /// <summary>The bedding on a cow stable's floor, which the game raises as straw is brought.</summary>
    public HallMesh Straw { get; } = new();
    /// <summary>Yellow lines on the ground: where the pallets come out.</summary>
    public HallMesh Marking { get; } = new();
    /// <summary>The window panes, which one sees through.</summary>
    public HallMesh Glass { get; } = new();
    public int Windows { get; private set; }
    /// <summary>A house's outside: plaster or brick, its texture laid out in metres.</summary>
    public HallMesh Facade { get; } = new();
    public HallMesh Tiles { get; } = new();
    /// <summary>A house's floor boards and the ceiling between the storeys.</summary>
    public HallMesh Wood { get; } = new();
    /// <summary>A closed house's windows: a picture of a room behind each and curtains before it, both the game's own.</summary>
    public HallMesh Rooms { get; } = new();
    public HallMesh Curtains { get; } = new();
    private const float PlinthHigh = 0.45f;
    /// <summary>What vehicles and the player bump into.</summary>
    public List<HallBox> Solids { get; } = [];
    /// <summary>The roofs, which slope and so are no boxes, as vehicles and players bump into them.</summary>
    public HallMesh RoofSolid { get; } = new();
    /// <summary>The gate openings, as the room a vehicle drives through.</summary>
    public List<HallBox> Openings { get; } = [];
    /// <summary>Gates and doors.</summary>
    public List<HallMover> Movers { get; } = [];
    /// <summary>Lamps under the roof.</summary>
    public List<Vector3> CeilingLamps { get; } = [];
    /// <summary>Lamps outside over gates: the place on the wall and how the wall is turned.</summary>
    public List<(Vector3 At, float Turn)> WallLamps { get; } = [];
    /// <summary>The light switch, inside beside the front gate.</summary>
    public Vector3 Switch { get; private set; }
    /// <summary>Degrees the switch is turned, so that it faces into the room.</summary>
    public float SwitchTurn { get; private set; } = 180;
    public int FrontGates { get; private set; }
    public int SideGates { get; private set; }
    public float GateWidth { get; private set; }
    public float Top { get; }

    private readonly float _half, _long;

    private HallModel(HallSpec spec)
    {
        Spec = spec;
        _half = spec.Width / 2;
        _long = spec.Length / 2;
        Top = spec.Roof == HallRoof.Hip ? RoofOver(0, 0) : RoofAt(spec.Roof == HallRoof.Gable ? 0 : _half);
    }

    /// <summary>Height of the underside of the roof above the line x.</summary>
    private float RoofAt(float x)
    {
        float slope = MathF.Tan(Spec.Pitch * MathF.PI / 180);
        return Spec.Eaves + slope * (Spec.Roof == HallRoof.Gable ? _half - MathF.Abs(x) : x + _half);
    }

    public static HallModel Build(HallSpec spec)
    {
        var model = new HallModel(spec.Clamped());
        model.Walls();
        model.Roof();
        if (model.Spec.House && model.Spec.Dormers > 0) model.Dormer();
        if (!model.Spec.House) model.Frame();
        model.Floor();
        if (!model.Spec.Closed) model.Lamps();
        if (model.Spec.House && !model.Spec.Closed) model.Inner();
        if (model.Spec.House) model.Chimney();
        if (model.Spec.House && model.Spec.Canopy) model.ToTheDoor(model.Canopy);
        if (model.Spec.House && model.Spec.Garage) model.ToTheDoor(model.Garage);
        if (model.Spec.Stable) model.Animals();
        return model;
    }

    /// <summary>
    /// Texture coordinates of a painted part. The texture holds one upright stripe per colour: across the stripe
    /// runs the height (or, on the roof, the way down the slope), along it the metres along the surface, repeating.
    /// </summary>
    private static Func<Vector3, Vector2> Colour(int colour) =>
        p => new((colour + 0.04f + 0.92f * Math.Clamp(p.Y / 18, 0, 1)) / 4, (p.X + p.Z) / 4);

    private Func<Vector3, Vector2> RoofColour =>
        p => new((RoofSheet + 0.04f + 0.92f * Math.Clamp((p.X + _half + 1) / 32, 0, 1)) / 4, p.Z / 4);

    /// <summary>Texture coordinates of the lining: four ribs across the picture, one and a half metres down it.</summary>
    private static Vector2 Lining(float along, float other) => new(along / (4 * Period), other / 1.5f);

    /// <summary>A vector turned about the upright by so many degrees, as the engine turns.</summary>
    public static Vector3 Turned(Vector3 v, float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(v.X * cos + v.Z * sin, v.Y, -v.X * sin + v.Z * cos);
    }

    /// <summary>
    /// The gates of a wall of this length, spread evenly. Beside each stays room for half a gate, so that every leaf
    /// can slide fully open without covering a neighbour; where they do not fit there are fewer, and a single one
    /// gets narrower.
    /// </summary>
    private List<(float From, float To)> Gates(float length, int wanted)
    {
        static float Room(float width) => width / 2 + 0.25f;
        int count = wanted;
        float width = Spec.GateWidth;
        while (count > 0 && count * width + (count + 1) * Room(width) > length) count--;
        if (wanted > 0 && count == 0) (count, width) = (1, (length - 0.5f) / 2);
        if (count == 0) return [];
        float gap = (length - count * width) / (count + 1);
        return [.. Enumerable.Range(0, count).Select(i => (gap + i * (width + gap), gap + i * (width + gap) + width))];
    }

    private List<(float From, float To)> Doors(float length)
    {
        float[] at = Spec.Doors switch { 0 => [], 1 => [length - 2.2f], _ => [1.2f, length - 2.2f] };
        return [.. at.Select(u => (u, u + DoorWidth))];
    }

    private void Walls()
    {
        // each wall: where it starts, the direction along it and out of it, how it is turned, what opens in it
        bool aside = Spec.House && Spec.SideDoor;
        float entry = (aside ? Spec.Length : Spec.Width) / 2 - DoorWidth / 2;
        List<(float From, float To)> entrance = [(entry, entry + DoorWidth)];
        var front = !Spec.House ? Gates(Spec.Width, Spec.FrontGates) : aside ? [] : entrance;
        var side = Gates(Spec.Length, Spec.SideGates);
        (FrontGates, SideGates) = (Spec.House ? 0 : front.Count, side.Count);
        GateWidth = (Spec.House ? [] : front).Concat(side).Select(g => g.To - g.From).DefaultIfEmpty(Spec.GateWidth).Min();
        var walls = new List<(Vector3 Origin, Vector3 Along, Vector3 Out, float Turn, float Length, List<(float From, float To)> Open, bool Door, bool Hatched)>
        {
            (new(-_half, 0, _long), Vector3.UnitX, Vector3.UnitZ, 0, Spec.Width, front, Spec.House && !aside, false),
            (new(_half, 0, -_long), -Vector3.UnitX, -Vector3.UnitZ, 180, Spec.Width, [], false, false),
            (new(_half, 0, _long), -Vector3.UnitZ, Vector3.UnitX, 90, Spec.Length, side, false, false),
            (new(-_half, 0, -_long), Vector3.UnitZ, -Vector3.UnitX, -90, Spec.Length, !Spec.House ? Doors(Spec.Length) : aside ? entrance : [], !Spec.House || aside, false),
        };
        if (Spec.Stable)
        {
            // the stable: its two ends, with the door in the front one, and the outer wall with the hatches
            float middle = Spec.Annex / 2 - DoorWidth / 2;
            walls.Add((new(_half, 0, _long), Vector3.UnitX, Vector3.UnitZ, 0, Spec.Annex, [(middle, middle + DoorWidth)], true, false));
            walls.Add((new(_half + Spec.Annex, 0, -_long), -Vector3.UnitX, -Vector3.UnitZ, 180, Spec.Annex, [], false, false));
            walls.Add((new(_half + Spec.Annex, 0, _long), -Vector3.UnitZ, Vector3.UnitX, 90, Spec.Length, [], false, Spec.HasRun));
        }
        float corner = aside ? entry : front.Count > 0 ? front[0].From : Spec.Width / 2;
        for (int wall = 0; wall < walls.Count; wall++)
        {
            var (origin, along, outward, turn, length, open, door, hatched) = walls[wall];
            float Over(float u)
            {
                float x = (origin + along * u).X;
                // beyond the right wall, and on the walls that start there, is the roof of the stable
                bool stable = x > _half + 0.001f || Spec.Stable && x > _half - 0.001f && along.X > 0.5f;
                return stable ? AnnexAt(x) : Spec.Roof == HallRoof.Hip ? Spec.Eaves : RoofAt(x);
            }
            Vector3 At(float u, float v, float depth) => origin + along * u + outward * depth + Vector3.UnitY * v;
            float height = door ? DoorHeight : Spec.GateHeight;

            // the animals' way out into the run is in the right wall
            var hatches = hatched ? Hatches(open) : [];
            var holes = open.Select(o => (o.From, o.To, High: height))
                .Concat(hatches.Select(o => (o.From, o.To, High: HatchHigh))).ToList();

            // where no window may go: gates with the room their leaves slide over, doors with their swing, hatches
            // a shut door does not swing, and a closed house has no switch beside it
            var taken = open.Select(o => door ? (From: o.From - (Spec.Closed ? 0.25f : 0.5f), To: o.To + 0.25f) : (From: o.From - (o.To - o.From) / 2 - 0.25f, To: o.To + (o.To - o.From) / 2 + 0.25f))
                .Concat(hatches.Select(o => (From: o.From - 0.25f, To: o.To + 0.25f))).ToList();
            if (!Spec.House && (wall == 3 || wall == 2 && !Spec.Stable))                             // the steel posts behind the side walls
                taken.AddRange(PostPlaces().Select(z => wall == 3 ? z + _long : _long - z).Select(u => (From: u - 0.18f, To: u + 0.18f)));
            if (wall == (aside ? 3 : 0) && !Spec.Closed) taken.Add((corner - 0.8f, corner));                      // the light switch
            if (wall == 1 && Spec.Use == HallUse.Cows)                              // the pipes for milk and slurry, and their plates
                foreach (var station in new[] { MilkStation, SlurryStation })
                    taken.Add((_half - station.X - 1.4f, _half - station.X + 0.6f));       // the plate is 0.7 to 1.3 m to the side
            int wanted = wall switch
            {
                0 => Spec.FrontWindows, 1 => Spec.BackWindows, 3 => Spec.LeftWindows,
                2 => Spec.Stable ? 0 : Spec.RightWindows, 6 => Spec.RightWindows, _ => 0,
            };
            var panes = new List<(float From, float To, List<(float Low, float High)> Levels)>();
            bool shutters = Spec.House && Spec.Shutters;
            foreach (var (from, to) in WindowPlaces(length, wanted, taken, shutters ? Spec.WindowWidth / 2 + 0.07f : 0))
            {
                var levels = new List<(float Low, float High)>();
                // the garage covers the right wall's ground floor near the front
                int lowest = Spec.House && Spec.Garage && wall == (aside ? 0 : 2) && from - (shutters ? Spec.WindowWidth / 2 + 0.07f : 0) < GarageLong(Spec) + 0.2f ? 1 : 0;
                for (int storey = lowest; storey < (Spec.House ? Spec.Storeys : 1); storey++)
                {
                    float sill = Spec.Sill + storey * HallSpec.StoreyHigh;
                    float high = MathF.Min(sill + Spec.WindowHeight, MathF.Min(Over(from), Over(to)) - 0.2f);
                    if (Spec.House) high = MathF.Min(high, storey * HallSpec.StoreyHigh + 2.5f);       // under the ceiling
                    float low = MathF.Min(sill, high - 0.5f);
                    if (low >= 0.3f) levels.Add((low, high));
                }
                if (levels.Count > 0) panes.Add((from, to, levels));
            }
            Windows += panes.Count;
            holes.AddRange(panes.Select(p => (p.From, p.To, p.Levels[^1].High)));
            holes.Sort((a, b) => a.From.CompareTo(b.From));

            // full height between the openings, above them from the lintel
            var pieces = new List<(float From, float To, float Bottom)>();
            float done = 0;
            foreach (var (from, to, high) in holes)
            {
                pieces.Add((done, from, 0));
                pieces.Add((from, to, high));
                done = to;
            }
            pieces.Add((done, length, 0));

            foreach (var (from, to, bottom) in pieces.Where(p => p.To - p.From > 0.01f))
            {
                Sheet(from, to, bottom, float.MaxValue);
                float top = MathF.Min(Over(from), Over(to));
                Solids.Add(Box(At(from, bottom, -Thick), At(to, top, Rib)));
            }
            foreach (var (from, to, levels) in panes)
            {
                float done_ = 0;
                foreach (var (low, high) in levels)
                {
                    Sheet(from, to, done_, low);
                    Window(from, to, low, high);
                    done_ = high;
                }
                // the panes stop whoever bumps into them, so the wall is solid up to the lintel
                Solids.Add(Box(At(from, 0, -Thick), At(to, done_, Rib)));
            }
            if (Spec.Closed) Plinth();
            for (int i = 0; i < open.Count; i++)
            {
                var (from, to) = open[i];
                if (Spec.Closed)
                {
                    Shut(from, to);
                    WallLamps.Add((At((from + to) / 2, DoorHeight + 0.35f, Rib), turn));
                    continue;
                }
                Openings.Add(Box(At(from + 0.02f, 0, -Thick - 0.02f), At(to - 0.02f, height - 0.02f, Rib + 0.02f)));
                Reveal(from, to);
                if (!door) Gate(from, to, i);
                else
                {
                    Door(from);
                    if (Spec.House) WallLamps.Add((At((from + to) / 2, DoorHeight + 0.35f, Rib), turn));
                }
            }
            foreach (var (from, to) in hatches)
            {
                HatchPlaces.Add(_long - (from + to) / 2);
                Block(At(from - 0.05f, 0, -Thick - 0.01f), At(from, HatchHigh, Rib + 0.03f), Trim);
                Block(At(to, 0, -Thick - 0.01f), At(to + 0.05f, HatchHigh, Rib + 0.03f), Trim);
                Block(At(from - 0.05f, HatchHigh, -Thick - 0.01f), At(to + 0.05f, HatchHigh + 0.05f, Rib + 0.03f), Trim);
                // the flap over a chickens' hatch, pushed up
                if (Spec.Use == HallUse.Chickens) Block(At(from - 0.03f, HatchHigh + 0.07f, Rib + 0.01f), At(to + 0.03f, HatchHigh + 0.55f, Rib + 0.05f), Steel);
            }
            // a trim on every corner
            Block(At(0, 0, -Thick), At(0.09f, Over(0), Rib + 0.02f), Trim);
            Block(At(length - 0.09f, 0, -Thick), At(length, Over(length), Rib + 0.02f), Trim);

            // frame, sill board, a post in wide ones, and the glass in the middle of the wall
            void Window(float from, float to, float low, float high)
            {
                const float frame = 0.07f, back = -Thick - 0.01f, out_ = Rib + 0.03f;
                Block(At(from - frame, low - frame, back), At(from, high + frame, out_), Trim);
                Block(At(to, low - frame, back), At(to + frame, high + frame, out_), Trim);
                Block(At(from, high, back), At(to, high + frame, out_), Trim);
                Block(At(from, low - frame, back), At(to, low, out_ + 0.05f), Trim);
                if (shutters)
                {
                    float leaf = (to - from) / 2;
                    Shutter(At, from - frame - leaf, from - frame, low, high);
                    Shutter(At, to + frame, to + frame + leaf, low, high);
                }
                if (Spec.Closed)
                {
                    Pretend(origin, along, outward, from, to, low, high, -0.12f);
                    return;
                }
                if (to - from > 1) Block(At((from + to) / 2 - 0.025f, low, -0.1f), At((from + to) / 2 + 0.025f, high, -0.04f), Trim);
                foreach (var (side, depth) in new[] { (1f, -0.065f), (-1f, -0.075f) })
                    Glass.Face(outward * side, _ => Vector2.Zero, At(from, low, depth), At(to, low, depth), At(to, high, depth), At(from, high, depth));
            }

            void Sheet(float from, float to, float bottom, float ceiling)
            {
                var steps = new SortedSet<float> { from, to };
                for (float start = 0; start < length; start += Period)
                    foreach (float u in new[] { start, start + 0.13f, start + 0.16f, start + 0.27f })
                        if (u > from && u < to) steps.Add(u);
                if (Spec.Roof == HallRoof.Gable && from < length / 2 && to > length / 2) steps.Add(length / 2);
                if (Spec.House)
                {
                    steps.RemoveWhere(u => u != from && u != to && u != length / 2);
                    // in small pieces: the store picture draws face by face and can only order small ones rightly
                    for (float u = from + 0.5f; u < to; u += 0.5f) steps.Add(u);
                    float left = steps.Min;
                    foreach (float right in steps.Skip(1))
                    {
                        float t0 = MathF.Min(Over(left), ceiling), t1 = MathF.Min(Over(right), ceiling);
                        int rows = Math.Max(1, (int)MathF.Ceiling((MathF.Max(t0, t1) - bottom) / 0.6f));
                        for (int row = 0; row < rows; row++)
                        {
                            float a = (float)row / rows, b = (float)(row + 1) / rows;
                            float l0 = bottom + (t0 - bottom) * a, l1 = bottom + (t0 - bottom) * b, r0 = bottom + (t1 - bottom) * a, r1 = bottom + (t1 - bottom) * b;
                            Facade.Face(outward, p => new(Vector3.Dot(p - origin, along) / 2, p.Y / 2), At(left, l0, Rib), At(right, r0, Rib), At(right, r1, Rib), At(left, l1, Rib));
                            if (!Spec.Closed) Inside.Face(-outward, p => Lining(Vector3.Dot(p - origin, along), p.Y), At(left, l0, -Thick), At(right, r0, -Thick), At(right, r1, -Thick), At(left, l1, -Thick));
                        }
                        left = right;
                    }
                    return;
                }
                static float Depth(float u)
                {
                    float at = u % Period;
                    return at < 0.13f ? 0 : at < 0.16f ? Rib * (at - 0.13f) / 0.03f : at < 0.27f ? Rib : Rib * (Period - at) / 0.03f;
                }
                float previous = steps.Min;
                foreach (float u in steps.Skip(1))
                {
                    float d0 = Depth(previous), d1 = Depth(u);
                    float h0 = MathF.Min(Over(previous), ceiling), h1 = MathF.Min(Over(u), ceiling);
                    Paint.Face(outward, Colour(Wall), At(previous, bottom, d0), At(u, bottom, d1), At(u, h1, d1), At(previous, h0, d0));
                    // the lining has the same ribs, reaching into the wall so that nothing stands further into the hall
                    Inside.Face(-outward, p => Lining(Vector3.Dot(p - origin, along), p.Y),
                        At(previous, bottom, d0 - Thick), At(u, bottom, d1 - Thick), At(u, h1, d1 - Thick), At(previous, h0, d0 - Thick));
                    previous = u;
                }
            }

            // a band along the foot of the wall, broken by the door, in pieces for the store picture
            void Plinth()
            {
                float done = 0;
                foreach (var (from, to) in open.Append((From: length, To: length)))
                {
                    for (float a = done; a < from - 0.01f; a += 0.5f)
                        Block(At(a, 0, Rib), At(MathF.Min(a + 0.5f, from), PlinthHigh, Rib + 0.03f), Wall);
                    done = to;
                }
            }

            // a front door that stays shut: boards, a handle, and solid like the wall
            void Shut(float from, float to)
            {
                Faces(Box(At(from, 0.03f, -0.08f), At(to, height, -0.03f)), Wood, p => new(Vector3.Dot(p, along) / 2, p.Y / 2));
                Block(At(to - 0.2f, 1, -0.03f), At(to - 0.08f, 1.05f, 0), Steel);
                Solids.Add(Box(At(from, 0, -Thick), At(to, height, Rib)));
                Reveal(from, to);
            }

            void Reveal(float from, float to)
            {
                Block(At(from - 0.08f, 0, -Thick - 0.01f), At(from, height, Rib + 0.03f), Trim);
                Block(At(to, 0, -Thick - 0.01f), At(to + 0.08f, height, Rib + 0.03f), Trim);
                Block(At(from - 0.08f, height, -Thick - 0.01f), At(to + 0.08f, height + 0.1f, Rib + 0.03f), Trim);
            }

            // two leaves on a rail; neighbours run on rails of different depth, so that open leaves pass each other
            void Gate(float from, float to, int number)
            {
                float width = to - from, half = width / 2 + 0.08f, depth = Rib + 0.05f + number % 2 * 0.09f, h = height + 0.05f;
                var gate = new HallMover
                {
                    Pivot = At((from + to) / 2, 0, 0), Turn = turn,
                    Trigger = new(new(-width / 2, 0, -2.5f), new(width / 2, 3, 2.5f)),
                };
                foreach (int way in new[] { -1, 1 })
                {
                    var closed = new Vector3(way * half / 2, 0, depth);
                    var leaf = new HallLeaf
                    {
                        Closed = closed, Open = closed + new Vector3(way * half, 0, 0),
                        Solid = new(new(-half / 2, 0.08f, 0), new(half / 2, h, 0.06f)),
                    };
                    Panel(leaf.Mesh, -half / 2, half / 2, 0.08f, h);
                    gate.Leaves.Add(leaf);
                }
                Movers.Add(gate);
                Block(At(from - half - 0.02f, h, depth - 0.01f), At(to + half + 0.02f, h + 0.12f, depth + 0.08f), Steel);
                if (WallLamps.Count < 4) WallLamps.Add((At((from + to) / 2, MathF.Min(h + 0.45f, Spec.Eaves - 0.1f), Rib), turn));
            }

            void Door(float from)
            {
                var mover = new HallMover
                {
                    Door = true, Pivot = At(from, 0, 0), Turn = turn,
                    Trigger = new(new(-0.2f, 0, -1.2f), new(DoorWidth + 0.2f, 2.2f, 1.2f)),
                };
                var leaf = new HallLeaf
                {
                    Closed = new(0, 0, Rib - 0.01f), Open = new(0, 0, Rib - 0.01f), OpenTurn = -105,
                    Solid = new(new(0.01f, 0.05f, 0), new(DoorWidth - 0.01f, DoorHeight - 0.01f, 0.06f)),
                };
                Panel(leaf.Mesh, 0.01f, DoorWidth - 0.01f, 0.05f, DoorHeight - 0.01f);
                foreach (var (z0, z1) in new[] { (-0.06f, 0f), (0.06f, 0.12f) })
                    Faces(new(new(DoorWidth - 0.2f, 1, z0), new(DoorWidth - 0.08f, 1.05f, z1)), leaf.Mesh, Colour(Steel));
                mover.Leaves.Add(leaf);
                Movers.Add(mover);
            }
        }
        // beside the front gate, on its left seen from inside the hall
        Switch = new(-_half + MathF.Max(corner - 0.45f, 0.45f), 1.3f, _long - Thick - 0.01f);
        if (!aside) return;
        (Switch, SwitchTurn) = (new(-_half + Thick + 0.01f, 1.3f, -_long + MathF.Max(corner - 0.45f, 0.45f)), 90);
    }

    /// <summary>
    /// Windows spread along a wall: each as near to its even share as the gates, doors and other windows let it.
    /// Where there is no room left there are fewer.
    /// </summary>
    private List<(float From, float To)> WindowPlaces(float length, int wanted, List<(float From, float To)> taken, float beside)
    {
        // what a window takes of the wall: with shutters, those too
        float width = Spec.WindowWidth + 2 * beside, half = width / 2;
        const float edge = 0.4f, between = 0.3f;
        var placed = new List<(float From, float To)>();
        for (int i = 0; i < wanted; i++)
        {
            float ideal = length * (i + 0.5f) / wanted;
            for (float off = 0; off < length; off += 0.05f)
            {
                float? found = null;
                foreach (float centre in new[] { ideal - off, ideal + off })
                {
                    float from = centre - half, to = centre + half;
                    if (from < edge || to > length - edge) continue;
                    if (taken.Any(t => to > t.From && from < t.To) || placed.Any(p => to > p.From - between && from < p.To + between)) continue;
                    found = from;
                    break;
                }
                if (found is not { } at) continue;
                placed.Add((at, at + width));
                break;
            }
        }
        // a house where not all fit: spread those that do as if only they had been asked for
        if (Spec.House && placed.Count > 0 && placed.Count < wanted)
        {
            var even = WindowPlaces(length, placed.Count, taken, beside);
            if (even.Count == placed.Count) return even;
        }
        return [.. placed.OrderBy(p => p.From).Select(p => (p.From + beside, p.To - beside))];
    }

    /// <summary>A hatch for chickens, a doorway for the larger animals.</summary>
    private float HatchWide => Spec.Use switch { HallUse.Cows => 1.8f, HallUse.Sheep => 1.4f, HallUse.Pigs => 1.1f, _ => 0.5f };
    private float HatchHigh => Spec.Use switch { HallUse.Cows => 2, HallUse.Sheep => 1.6f, HallUse.Pigs => 1.2f, _ => 0.55f };

    /// <summary>Up to two hatches along a wall, clear of its gates and of the leaves when they stand open.</summary>
    private List<(float From, float To)> Hatches(List<(float From, float To)> gates) =>
    [
        .. new[] { 0.3f, 0.7f, 0.5f, 0.12f, 0.88f }.Select(share => Spec.Length * share)
            .Where(u => gates.All(g => u < g.From - (g.To - g.From) / 2 - 0.5f || u > g.To + (g.To - g.From) / 2 + 0.5f))
            .Take(2).Select(u => (u - HatchWide / 2, u + HatchWide / 2)),
    ];

    /// <summary>A leaf: trapezoid sheet on both sides in a steel frame with a rail across the middle.</summary>
    private static void Panel(HallMesh mesh, float x0, float x1, float y0, float y1)
    {
        const float frame = 0.09f, period = 0.2f, rib = 0.015f, inset = 0.01f;
        // the sheet ends inside the frame: faces in one plane would flicker
        float from = x0 + inset, to = x1 - inset, low = y0 + inset, high = y1 - inset;
        static float Depth(float u)
        {
            float at = u % period;
            return at < 0.07f ? 0 : at < 0.09f ? rib * (at - 0.07f) / 0.02f : at < 0.16f ? rib : rib * (period - at) / 0.04f;
        }
        var steps = new SortedSet<float> { from, to };
        for (float start = 0; start < to - from; start += period)
            foreach (float u in new[] { start, start + 0.07f, start + 0.09f, start + 0.16f })
                if (u > 0 && u < to - from) steps.Add(from + u);
        float previous = from;
        foreach (float x in steps.Skip(1))
        {
            float d0 = Depth(previous - from), d1 = Depth(x - from);
            foreach (var (side, at) in new[] { (1f, 0.035f), (-1f, 0.025f) })
                mesh.Face(new(0, 0, side), Colour(Trim), new(previous, low, at + side * d0), new(x, low, at + side * d1), new(x, high, at + side * d1), new(previous, high, at + side * d0));
            previous = x;
        }
        // the posts of the frame full height, the rails between them
        Bar(x0, x0 + frame, y0, y1);
        Bar(x1 - frame, x1, y0, y1);
        Bar(x0 + frame, x1 - frame, y0, y0 + frame);
        Bar(x0 + frame, x1 - frame, y1 - frame, y1);
        float middle = y0 + (y1 - y0) * 0.45f;
        Bar(x0 + frame, x1 - frame, middle, middle + frame);

        void Bar(float a, float b, float c, float d) => Faces(new(new(a, c, 0), new(b, d, 0.06f)), mesh, Colour(Steel));
    }

    private void Lamps()
    {
        int rows = Math.Clamp((int)MathF.Ceiling(Spec.Length / 7), 1, 4);
        float[] across = Spec.Width > 18 ? [-Spec.Width / 4, Spec.Width / 4] : [0];
        for (int i = 0; i < rows; i++)
            foreach (float x in across)
                CeilingLamps.Add(new(x, RoofAt(x) - 0.22f, -_long + Spec.Length * (i + 0.5f) / rows));
    }

    private void Roof()
    {
        if (Spec.Roof == HallRoof.Hip)
        {
            HipRoof();
            return;
        }
        const float depth = 0.08f;
        (float From, float To)[] slopes = Spec.Roof == HallRoof.Gable
            ? [(-_half - Overhang, 0), (0, _half + Overhang)]
            : [(-_half - Overhang, _half + Overhang)];
        float slope = MathF.Tan(Spec.Pitch * MathF.PI / 180);
        float Under(float x) => Spec.Eaves + slope * (Spec.Roof == HallRoof.Gable ? _half - MathF.Abs(x) : x + _half);
        float z0 = -_long - Overhang, z1 = _long + Overhang;
        foreach (var (from, to) in slopes)
        {
            Vector3 At(float x, float z, float lift) => new(x, Under(x) + lift, z);
            // ribs run down the slope, so the steps go along the length
            var steps = new SortedSet<float> { z0, z1 };
            if (Spec.House)
            {
                float down = 1 / (2 * MathF.Cos(Spec.Pitch * MathF.PI / 180));      // metres down the slope, not across
                int across = (int)MathF.Ceiling((to - from) / 0.6f), alongs = (int)MathF.Ceiling((z1 - z0) / 0.6f);
                for (int i = 0; i < across; i++)
                    for (int k = 0; k < alongs; k++)
                    {
                        float a = from + (to - from) * i / across, b = from + (to - from) * (i + 1) / across;
                        float c = z0 + (z1 - z0) * k / alongs, d = z0 + (z1 - z0) * (k + 1) / alongs;
                        Tiles.Face(Vector3.UnitY, p => new(p.Z / 2, MathF.Abs(p.X) * down), At(a, c, depth), At(b, c, depth), At(b, d, depth), At(a, d, depth));
                        Inside.Face(-Vector3.UnitY, p => Lining(p.Z - z0, p.X), At(a, c, 0), At(b, c, 0), At(b, d, 0), At(a, d, 0));
                    }
            }
            else for (float z = z0; z < z1; z += Period)
                foreach (float at in new[] { z + 0.13f, z + 0.16f, z + 0.27f, z + Period })
                    if (at < z1) steps.Add(at);
            float Lift(float z)
            {
                float at = (z - z0) % Period;
                return depth + (at < 0.13f ? 0 : at < 0.16f ? Rib * (at - 0.13f) / 0.03f : at < 0.27f ? Rib : Rib * (Period - at) / 0.03f);
            }
            float previous = steps.Min;
            foreach (float z in Spec.House ? [] : steps.Skip(1))
            {
                Paint.Face(Vector3.UnitY, RoofColour, At(from, previous, Lift(previous)), At(to, previous, Lift(previous)), At(to, z, Lift(z)), At(from, z, Lift(z)));
                Inside.Face(-Vector3.UnitY, p => Lining(p.Z - z0, p.X),
                    At(from, previous, Lift(previous) - depth), At(to, previous, Lift(previous) - depth), At(to, z, Lift(z) - depth), At(from, z, Lift(z) - depth));
                previous = z;
            }
            // verge boards at both gables
            foreach (float z in new[] { z0, z1 })
                Paint.Face(new Vector3(0, 0, MathF.Sign(z)), Colour(Trim), At(from, z, -0.08f), At(to, z, -0.08f), At(to, z, depth + Rib + 0.02f), At(from, z, depth + Rib + 0.02f));
        }
        foreach (var (from, to) in slopes) Slab(from, to, z0, z1, Under, depth + Rib);
        // fascia boards at the eaves
        float[] eaves = [-_half - Overhang, _half + Overhang];
        foreach (float x in eaves)
            Paint.Face(new Vector3(MathF.Sign(x), 0, 0), Colour(Trim),
                new(x, Under(x) - 0.08f, z0), new(x, Under(x) - 0.08f, z1), new(x, Under(x) + depth + Rib + 0.02f, z1), new(x, Under(x) + depth + Rib + 0.02f, z0));
    }

    /// <summary>A closed sloping slab of collision: one slope of a roof from its underside upwards.</summary>
    private void Slab(float x0, float x1, float z0, float z1, Func<float, float> under, float thick)
    {
        static Vector2 None(Vector3 _) => default;
        Vector3 P(float x, float z, float lift) => new(x, under(x) + lift, z);
        RoofSolid.Face(Vector3.UnitY, None, P(x0, z0, thick), P(x1, z0, thick), P(x1, z1, thick), P(x0, z1, thick));
        RoofSolid.Face(-Vector3.UnitY, None, P(x0, z0, 0), P(x1, z0, 0), P(x1, z1, 0), P(x0, z1, 0));
        foreach (float z in new[] { z0, z1 })
            RoofSolid.Face(new(0, 0, z == z0 ? -1 : 1), None, P(x0, z, 0), P(x1, z, 0), P(x1, z, thick), P(x0, z, thick));
        foreach (float x in new[] { x0, x1 })
            RoofSolid.Face(new(x == x0 ? -1 : 1, 0, 0), None, P(x, z0, 0), P(x, z1, 0), P(x, z1, thick), P(x, z0, thick));
    }

    /// <summary>Steel rafters every few metres on posts inside the long walls, where no gate is.</summary>
    /// <summary>Where along the hall the frame's posts stand, one pair to a bay.</summary>
    private IEnumerable<float> PostPlaces()
    {
        int bays = Math.Max(1, (int)MathF.Ceiling(Spec.Length / 5));
        return Enumerable.Range(0, bays + 1).Select(i => Math.Clamp(-_long + Spec.Length * i / bays, -_long + Thick + 0.08f, _long - Thick - 0.08f));
    }

    /// <summary>A house inside: boards on the ground, the ceiling over each storey, a lamp under it, and a chimney.</summary>
    private void Inner()
    {
        float x = _half - Thick, z = _long - Thick;
        static Vector2 Boards(Vector3 p) => new(p.X / 2, p.Z / 2);
        Wood.Face(Vector3.UnitY, Boards, new(-x, FloorTop + 0.01f, -z), new(x, FloorTop + 0.01f, -z), new(x, FloorTop + 0.01f, z), new(-x, FloorTop + 0.01f, z));
        CeilingLamps.Clear();
        for (int storey = 0; storey < Spec.Storeys; storey++)
        {
            float top = (storey + 1) * HallSpec.StoreyHigh;
            var slab = new HallBox(new(-x, top - 0.15f, -z), new(x, top, z));
            Faces(slab, Wood, Boards);
            Solids.Add(slab);
            CeilingLamps.Add(new(0, top - 0.2f, 0));
        }
    }

    private void Chimney()
    {
        // between the dormers, and near the ridge where those reach up the slope
        float cz = new[] { -0.5f, -0.75f, -0.25f, 0, -0.62f, -0.38f, -0.88f, -0.12f }.Select(share => _long * share)
            .FirstOrDefault(z => _dormers.All(d => MathF.Abs(d - z) > DormerWide / 2 + 0.45f), -_long * 0.5f);
        float cx = _half * (_dormers.Count > 0 ? 0.22f : 0.5f), high = RoofOver(cx, cz) + 0.9f;
        float foot = MathF.Min(RoofOver(cx + 0.25f, cz - 0.25f), RoofOver(cx - 0.25f, cz - 0.25f));
        foot = MathF.Min(foot, RoofOver(cx + 0.25f, cz + 0.25f));
        var chimney = new HallBox(new(cx - 0.25f, foot, cz - 0.25f), new(cx + 0.25f, high, cz + 0.25f));
        Faces(chimney, Facade, p => new((p.X + p.Z) / 2, p.Y / 2));
        Solids.Add(chimney);
        Block(new(cx - 0.32f, high, cz - 0.32f), new(cx + 0.32f, high + 0.08f, cz + 0.32f), Steel);
    }

    private void Frame()
    {
        var gates = Gates(Spec.Length, Spec.SideGates);
        var doors = Doors(Spec.Length);
        foreach (float z in PostPlaces())
        {
            foreach (float side in new[] { -1f, 1f })
            {
                float x = side * (_half - Thick - 0.075f);
                // the side with gates is at +x, its wall measured from the front
                if (side > 0 && gates.Any(g => _long - z > g.From - 0.2f && _long - z < g.To + 0.2f)) continue;
                // the doors are at -x, their wall measured from the back
                if (side < 0 && doors.Any(d => z + _long > d.From - 0.2f && z + _long < d.To + 0.2f)) continue;
                Block(new(x - 0.075f, 0, z - 0.075f), new(x + 0.075f, RoofAt(x), z + 0.075f), Steel, solid: true);
            }
            float[] ends = Spec.Roof == HallRoof.Gable ? [-_half + Thick, 0, _half - Thick] : [-_half + Thick, _half - Thick];
            for (int k = 0; k + 1 < ends.Length; k++) Beam(ends[k], ends[k + 1], z);
        }

        void Beam(float a, float b, float z)
        {
            Vector3 P(float x, float down, float dz) => new(x, RoofAt(x) - down, z + dz);
            var colour = Colour(Steel);
            Paint.Face(-Vector3.UnitY, colour, P(a, 0.2f, -0.06f), P(b, 0.2f, -0.06f), P(b, 0.2f, 0.06f), P(a, 0.2f, 0.06f));
            foreach (float dz in new[] { -0.06f, 0.06f })
                Paint.Face(new(0, 0, dz), colour, P(a, 0.2f, dz), P(b, 0.2f, dz), P(b, 0, dz), P(a, 0, dz));
        }
    }

    private void Floor()
    {
        float x = _half - Thick, z = _long - Thick;
        static Vector2 Flat(Vector3 p) => new((p.X + p.Y) / 4, (p.Z + p.Y) / 4);
        Concrete.Face(Vector3.UnitY, Flat, new(-x, FloorTop, -z), new(x, FloorTop, -z), new(x, FloorTop, z), new(-x, FloorTop, z));
        // a plinth around, so that uneven ground shows no gap
        float ox = _half + 0.02f, oz = _long + 0.02f;
        foreach (var gate in Openings)
            Concrete.Face(Vector3.UnitY, Flat, new(gate.Min.X, FloorTop, gate.Min.Z), new(gate.Max.X, FloorTop, gate.Min.Z), new(gate.Max.X, FloorTop, gate.Max.Z), new(gate.Min.X, FloorTop, gate.Max.Z));
        foreach (var (a, b, outward) in new (Vector3, Vector3, Vector3)[]
                 {
                     (new(-ox, 0, oz), new(ox, 0, oz), Vector3.UnitZ), (new(ox, 0, -oz), new(-ox, 0, -oz), -Vector3.UnitZ),
                     (new(ox, 0, oz), new(ox, 0, -oz), Vector3.UnitX), (new(-ox, 0, -oz), new(-ox, 0, oz), -Vector3.UnitX),
                 })
            Concrete.Face(outward, p => new((p.X + p.Z) / 4, p.Y / 4), a - Vector3.UnitY * 0.3f, b - Vector3.UnitY * 0.3f, b + Vector3.UnitY * 0.02f, a + Vector3.UnitY * 0.02f);
    }

    private static HallBox Box(Vector3 a, Vector3 b) => new(Vector3.Min(a, b), Vector3.Max(a, b));

    private void Block(Vector3 a, Vector3 b, int colour, bool solid = false)
    {
        var box = Box(a, b);
        Faces(box, Paint, Colour(colour));
        if (solid) Solids.Add(box);
    }

    /// <summary>The six faces of a box.</summary>
    internal static void Faces(HallBox box, HallMesh mesh, Func<Vector3, Vector2> uv)
    {
        Vector3 lo = box.Min, hi = box.Max;
        Vector3 P(int x, int y, int z) => new(x == 0 ? lo.X : hi.X, y == 0 ? lo.Y : hi.Y, z == 0 ? lo.Z : hi.Z);
        mesh.Face(-Vector3.UnitX, uv, P(0, 0, 0), P(0, 0, 1), P(0, 1, 1), P(0, 1, 0));
        mesh.Face(Vector3.UnitX, uv, P(1, 0, 0), P(1, 0, 1), P(1, 1, 1), P(1, 1, 0));
        mesh.Face(-Vector3.UnitY, uv, P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1));
        mesh.Face(Vector3.UnitY, uv, P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1));
        mesh.Face(-Vector3.UnitZ, uv, P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0));
        mesh.Face(Vector3.UnitZ, uv, P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1));
    }
}
