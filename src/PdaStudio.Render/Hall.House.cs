using System.Numerics;

namespace PdaStudio.Render;

/// <summary>What only houses have: a hipped roof, shutters, a canopy over the door, dormers and a garage.</summary>
public sealed partial class HallModel
{
    public const float GarageWide = 3.5f;
    private const float GarageHigh = 2.5f, GarageGateWide = 2.6f, GarageGateHigh = 2.2f;
    private const float DormerWide = 1.4f, DormerRise = 0.35f;

    /// <summary>How far the garage reaches back from the front of the house.</summary>
    public static float GarageLong(HallSpec spec) => MathF.Min(6.5f, spec.SideDoor ? spec.Width : spec.Length);

    /// <summary>
    /// Builds what belongs to the front: as it stands before the front gable, or, with the door in the long side, turned
    /// so that what looked to the front looks out of the left wall.
    /// </summary>
    private void ToTheDoor(Action build)
    {
        if (!Spec.SideDoor)
        {
            build();
            return;
        }
        HallMesh[] meshes = [Paint, Concrete, Facade, Tiles, Wood];
        var from = meshes.Select(m => m.Vertices.Count).ToArray();
        var (solids, openings, movers) = (Solids.Count, Openings.Count, Movers.Count);
        build();
        static Vector3 T(Vector3 v) => new(-v.Z, v.Y, v.X);        // a quarter turn about the upright
        static HallBox B(HallBox box) => Box(T(box.Min), T(box.Max));
        for (int n = 0; n < meshes.Length; n++)
            for (int i = from[n]; i < meshes[n].Vertices.Count; i++)
            {
                var (p, uv, normal) = meshes[n].Vertices[i];
                meshes[n].Vertices[i] = (T(p), uv, T(normal));
            }
        for (int i = solids; i < Solids.Count; i++) Solids[i] = B(Solids[i]);
        for (int i = openings; i < Openings.Count; i++) Openings[i] = B(Openings[i]);
        for (int i = movers; i < Movers.Count; i++)
        {
            var old = Movers[i];
            var turned = new HallMover { Door = old.Door, Pivot = T(old.Pivot), Turn = old.Turn - 90, Trigger = old.Trigger };
            turned.Leaves.AddRange(old.Leaves);
            Movers[i] = turned;
        }
    }

    /// <summary>Half the house as seen from its front door: how wide the side beside it and how deep behind it.</summary>
    private (float Beside, float Behind) Front => Spec.SideDoor ? (_long, _half) : (_half, _long);

    /// <summary>Dormers built, both sides of the roof together.</summary>
    public int Dormers { get; private set; }
    private readonly List<float> _dormers = [];
    private int _rooms;

    private float Slope => MathF.Tan(Spec.Pitch * MathF.PI / 180);

    /// <summary>Height of the underside of the roof above a place; beyond the walls it goes on downwards.</summary>
    private float RoofOver(float x, float z) =>
        Spec.Roof == HallRoof.Hip ? Spec.Eaves + Slope * MathF.Min(_half - MathF.Abs(x), _long - MathF.Abs(z)) : RoofAt(x);

    /// <summary>A roof sloping to all four sides, with a ridge along the longer one.</summary>
    private void HipRoof()
    {
        const float lift = 0.08f + Rib;
        float run = MathF.Min(_half, _long), ridgeX = _half - run, ridgeZ = _long - run;
        float x = _half + Overhang, z = _long + Overhang;
        float down = 1 / (2 * MathF.Cos(Spec.Pitch * MathF.PI / 180));
        Vector3 P(float px, float pz, float up) => new(px, RoofOver(px, pz) + up, pz);
        static Vector2 None(Vector3 _) => default;

        foreach (int side in new[] { -1, 1 })
        {
            // the slope to the front or the back, then the one to the left or the right; a ridge of no length makes it a triangle
            (float X, float Z)[] end = [(-x, side * z), (x, side * z), (ridgeX, side * ridgeZ), (-ridgeX, side * ridgeZ)];
            (float X, float Z)[] flank = [(side * x, -z), (side * x, z), (side * ridgeX, ridgeZ), (side * ridgeX, -ridgeZ)];
            foreach (var (corners, ends) in new[] { (end, true), (flank, false) })
            {
                Tiles.Face(Vector3.UnitY, p => ends ? new(p.X / 2, MathF.Abs(p.Z) * down) : new(p.Z / 2, MathF.Abs(p.X) * down),
                    [.. corners.Select(c => P(c.X, c.Z, 0.08f))]);
                Inside.Face(-Vector3.UnitY, p => Lining(p.X, p.Z), [.. corners.Select(c => P(c.X, c.Z, 0))]);
                RoofSolid.Face(Vector3.UnitY, None, [.. corners.Select(c => P(c.X, c.Z, lift))]);
                RoofSolid.Face(-Vector3.UnitY, None, [.. corners.Select(c => P(c.X, c.Z, 0))]);
            }
            // boards around the eaves
            Paint.Face(new(0, 0, side), Colour(Trim), P(-x, side * z, -0.08f), P(x, side * z, -0.08f), P(x, side * z, lift + 0.02f), P(-x, side * z, lift + 0.02f));
            Paint.Face(new(side, 0, 0), Colour(Trim), P(side * x, -z, -0.08f), P(side * x, z, -0.08f), P(side * x, z, lift + 0.02f), P(side * x, -z, lift + 0.02f));
            RoofSolid.Face(new(0, 0, side), None, P(-x, side * z, 0), P(x, side * z, 0), P(x, side * z, lift), P(-x, side * z, lift));
            RoofSolid.Face(new(side, 0, 0), None, P(side * x, -z, 0), P(side * x, z, 0), P(side * x, z, lift), P(side * x, -z, lift));
        }
    }

    /// <summary>
    /// A window that is only a picture: a room, two drawn curtains before it, bars and the glass, all from
    /// <paramref name="back"/> outwards. Both pictures are cut from the game's own sheets of them.
    /// </summary>
    private void Pretend(Vector3 origin, Vector3 along, Vector3 outward, float from, float to, float low, float high, float back)
    {
        Vector3 At(float u, float v, float depth) => origin + along * u + outward * depth + Vector3.UnitY * v;
        Block(At((from + to) / 2 - 0.025f, low, back + 0.045f), At((from + to) / 2 + 0.025f, high, back + 0.08f), Trim);
        float bar = low + (high - low) * 0.68f;
        Block(At(from, bar - 0.02f, back + 0.045f), At(to, bar + 0.02f, back + 0.08f), Trim);

        // eight rooms in the upper half of the sheet, four to a row; as much of one as the window's shape takes
        int room = _rooms++;
        float aspect = (to - from) / (high - low);
        float du = 0.23f * MathF.Min(1, aspect), dv = 0.23f * MathF.Min(1, 1 / aspect);
        float u0 = (room % 4 + 0.5f) * 0.25f - du / 2;
        Picture(Rooms, from, to, back, u0, u0 + du, 0.875f - room / 4 % 2 * 0.25f - dv / 2, dv);
        // one tied curtain of the sheet, mirrored for the right side
        float wide = (to - from) * 0.36f;
        Picture(Curtains, from, from + wide, back + 0.025f, 0.268f, 0.561f, 0.17f, 0.82f);
        Picture(Curtains, to - wide, to, back + 0.025f, 0.561f, 0.268f, 0.17f, 0.82f);
        Glass.Face(outward, _ => Vector2.Zero, At(from, low, back + 0.055f), At(to, low, back + 0.055f), At(to, high, back + 0.055f), At(from, high, back + 0.055f));

        void Picture(HallMesh mesh, float a, float b, float depth, float left, float right, float bottom, float tall) =>
            mesh.Face(outward, p => new(left + (Vector3.Dot(p - origin, along) - a) / (b - a) * (right - left), bottom + (p.Y - low) / (high - low) * tall),
                At(a, low, depth), At(b, low, depth), At(b, high, depth), At(a, high, depth));
    }

    /// <summary>A shutter standing open against the wall: a board with its slats.</summary>
    private void Shutter(Func<float, float, float, Vector3> at, float from, float to, float low, float high)
    {
        // a house has no sheet roof, so that stripe of the paint holds the colour of its shutters
        Block(at(from, low, Rib + 0.002f), at(to, high, Rib + 0.025f), RoofSheet);
        for (float y = low + 0.07f; y + 0.06f < high - 0.05f; y += 0.12f)
            Block(at(from + 0.05f, y, Rib + 0.025f), at(to - 0.05f, y + 0.07f, Rib + 0.042f), RoofSheet);
    }

    /// <summary>A small tiled roof over the front door on two brackets.</summary>
    private void Canopy()
    {
        const float atWall = 2.95f, atEdge = 2.72f, out_ = 0.9f, half = (DoorWidth + 0.8f) / 2;
        float wall = Front.Behind + Rib, edge = wall + out_;
        float down = 1 / (2 * MathF.Cos(MathF.Atan((atWall - atEdge) / out_)));
        Vector3 P(float x, float y, float z) => new(x, y, z);

        Solids.Add(Box(P(-half, atEdge - 0.04f, wall), P(half, atWall + 0.06f, edge)));
        Tiles.Face(Vector3.UnitY, p => new(p.X / 2, p.Z * down), P(-half, atWall + 0.06f, wall), P(half, atWall + 0.06f, wall), P(half, atEdge + 0.06f, edge), P(-half, atEdge + 0.06f, edge));
        Wood.Face(-Vector3.UnitY, p => new(p.X / 2, p.Z / 2), P(-half, atWall, wall), P(half, atWall, wall), P(half, atEdge, edge), P(-half, atEdge, edge));
        Paint.Face(Vector3.UnitZ, Colour(Trim), P(-half, atEdge - 0.04f, edge), P(half, atEdge - 0.04f, edge), P(half, atEdge + 0.08f, edge), P(-half, atEdge + 0.08f, edge));
        foreach (float side in new[] { -1f, 1f })
        {
            Paint.Face(new(side, 0, 0), Colour(Trim), P(side * half, atWall, wall), P(side * half, atEdge, edge), P(side * half, atEdge + 0.08f, edge), P(side * half, atWall + 0.08f, wall));
            float x = side * (half - 0.1f);
            Block(P(x - 0.04f, 2.3f, wall), P(x + 0.04f, atWall, wall + 0.06f), Trim);
            Block(P(x - 0.04f, atEdge - 0.06f, wall), P(x + 0.04f, atEdge, wall + 0.75f), Trim);
        }
    }

    /// <summary>Dormers on the two long slopes, as many as the roof has room for.</summary>
    private void Dormer()
    {
        float s = Slope, front = _half - 0.8f;
        float high = MathF.Min(1.2f, s * front - 0.15f - DormerRise);
        if (high < 0.85f) return;           // the roof is too flat or too narrow

        // how far to the front and back a dormer may stand: on a hipped roof the side slope narrows upwards
        float base_ = RoofOver(front, 0), reach = DormerWide / 2 + 0.15f;
        // how far out from the middle the main roof reaches a height
        float Back(float y) => front - (y - 0.02f - base_) / s;
        float most = Spec.Roof == HallRoof.Hip
            ? MathF.Min(_long - _half + Back(base_ + high) - reach, _long - _half + Back(base_ + high + DormerRise)) - 0.1f
            : _long - reach - 0.1f;
        if (most < 0) return;
        float span = 2 * most + DormerWide;
        int count = Math.Min(Spec.Dormers, (int)(span / (DormerWide + 0.4f)));
        for (int i = 0; i < count; i++) _dormers.Add(-span / 2 + span * (i + 0.5f) / count);

        foreach (float z in _dormers)
            foreach (int side in new[] { -1, 1 })
            {
                One(side, z);
                Dormers++;
            }

        void One(int side, float zc)
        {
            float x = side * front, top = base_ + high, ridge = top + DormerRise;
            float z0 = zc - DormerWide / 2, z1 = zc + DormerWide / 2;
            var outward = new Vector3(side, 0, 0);
            Vector3 P(float px, float y, float z) => new(px, y, z);

            Facade.Face(outward, p => new(p.Z / 2, p.Y / 2), P(x, base_, z0), P(x, base_, z1), P(x, top, z1), P(x, ridge, zc), P(x, top, z0));
            float inner = side * (front - high / s);
            Solids.Add(Box(P(inner, base_, z0), P(x, ridge, z1)));
            foreach (var (z, way) in new[] { (z0, -1f), (z1, 1f) })
                Facade.Face(new(0, 0, way), p => new(p.X / 2, p.Y / 2), P(x, base_, z), P(x, top, z), P(inner, top, z));

            float eave = top - 0.15f * DormerRise / (DormerWide / 2), lip = side * (front + 0.2f);
            float down = 1 / (2 * MathF.Cos(MathF.Atan(DormerRise / (DormerWide / 2))));
            foreach (int way in new[] { -1, 1 })
            {
                float ze = zc + way * reach;
                Vector3[] Slab(float up) => [P(lip, eave + up, ze), P(side * Back(eave + up), eave + up, ze), P(side * Back(ridge + up), ridge + up, zc), P(lip, ridge + up, zc)];
                Tiles.Face(Vector3.UnitY, p => new(p.X / 2, MathF.Abs(p.Z - zc) * down), Slab(0.06f));
                Wood.Face(-Vector3.UnitY, p => new(p.X / 2, p.Z / 2), Slab(0));
                Paint.Face(outward, Colour(Trim), P(lip, eave - 0.05f, ze), P(lip, ridge - 0.05f, zc), P(lip, ridge + 0.08f, zc), P(lip, eave + 0.08f, ze));
            }

            // the window in it: a picture just before the front, in a frame
            var origin = P(x, 0, zc);
            var along = new Vector3(0, 0, -side);
            float low = base_ + 0.3f, up_ = top - 0.08f, half = DormerWide / 2 - 0.25f;
            Vector3 At(float u, float v, float depth) => origin + along * u + outward * depth + Vector3.UnitY * v;
            Block(At(-half - 0.07f, low - 0.07f, 0), At(-half, up_ + 0.07f, 0.1f), Trim);
            Block(At(half, low - 0.07f, 0), At(half + 0.07f, up_ + 0.07f, 0.1f), Trim);
            Block(At(-half, up_, 0), At(half, up_ + 0.07f, 0.1f), Trim);
            Block(At(-half, low - 0.07f, 0), At(half, low, 0.13f), Trim);
            Pretend(origin, along, outward, -half, half, low, up_, 0.01f);
        }
    }

    /// <summary>A flat-roofed garage against the right wall, flush with the front; its doors swing where the house can be entered.</summary>
    private void Garage()
    {
        float x0 = Front.Beside, x1 = x0 + GarageWide, z1 = Front.Behind, z0 = z1 - GarageLong(Spec);
        float middle = (x0 + x1) / 2, from = middle - GarageGateWide / 2, to = middle + GarageGateWide / 2;
        static Vector2 Skin(Vector3 p) => new((p.X + p.Z) / 2, p.Y / 2);
        static Vector2 Flat(Vector3 p) => new((p.X + p.Y) / 4, (p.Z + p.Y) / 4);

        void WallPiece(Vector3 a, Vector3 b)
        {
            var box = Box(a, b);
            Faces(box, Facade, Skin);
            Solids.Add(box);
        }
        WallPiece(new(x1 - Thick, 0, z0), new(x1, GarageHigh, z1));                        // right
        WallPiece(new(x0, 0, z0), new(x1 - Thick, GarageHigh, z0 + Thick));                // back
        WallPiece(new(x0 + Rib, 0, z1 - Thick), new(from, GarageHigh, z1 + Rib));          // beside the doors
        WallPiece(new(to, 0, z1 - Thick), new(x1, GarageHigh, z1 + Rib));
        WallPiece(new(from, GarageGateHigh, z1 - Thick), new(to, GarageHigh, z1 + Rib));   // above them

        var roof = new HallBox(new(x0 + Rib, GarageHigh, z0 - 0.1f), new(x1 + 0.1f, GarageHigh + 0.15f, z1 + 0.1f));
        Faces(roof, Concrete, Flat);
        Solids.Add(roof);
        Block(new(x0 + Rib, GarageHigh + 0.1f, z1 + 0.1f), new(x1 + 0.12f, GarageHigh + 0.18f, z1 + 0.12f), Trim);
        Block(new(x0 + Rib, GarageHigh + 0.1f, z0 - 0.12f), new(x1 + 0.12f, GarageHigh + 0.18f, z0 - 0.1f), Trim);
        Block(new(x1 + 0.1f, GarageHigh + 0.1f, z0 - 0.1f), new(x1 + 0.12f, GarageHigh + 0.18f, z1 + 0.1f), Trim);

        // the floor, and a plinth around it so that uneven ground shows no gap
        Concrete.Face(Vector3.UnitY, Flat, new(x0, FloorTop, z0), new(x1, FloorTop, z0), new(x1, FloorTop, z1 + Rib), new(x0, FloorTop, z1 + Rib));
        foreach (var (a, b, outward) in new (Vector3, Vector3, Vector3)[]
                 {
                     (new(x0, 0, z1 + Rib), new(x1, 0, z1 + Rib), Vector3.UnitZ), (new(x1, 0, z0), new(x0, 0, z0), -Vector3.UnitZ),
                     (new(x1, 0, z1 + Rib), new(x1, 0, z0), Vector3.UnitX),
                 })
            Concrete.Face(outward, p => new((p.X + p.Z) / 4, p.Y / 4), a - Vector3.UnitY * 0.3f, b - Vector3.UnitY * 0.3f, b + Vector3.UnitY * FloorTop, a + Vector3.UnitY * FloorTop);

        if (Spec.Closed)
        {
            var shift = new Vector3(0, 0, z1 - 0.06f);
            Wing(Paint, new Vector3(from, 0, 0) + shift, 0, GarageGateWide / 2 - 0.005f, GarageGateWide / 2 - 0.15f);
            Wing(Paint, new Vector3(to, 0, 0) + shift, -GarageGateWide / 2 + 0.005f, 0, -GarageGateWide / 2 + 0.15f);
            Solids.Add(Box(new(from, 0, z1 - Thick), new(to, GarageGateHigh, z1)));
            return;
        }
        Openings.Add(Box(new(from + 0.02f, FloorTop, z1 - Thick - 0.02f), new(to - 0.02f, GarageGateHigh - 0.02f, z1 + Rib + 0.02f)));
        var mover = new HallMover
        {
            Door = true, Pivot = new(middle, 0, z1), Turn = 0,
            Trigger = new(new(-1.5f, 0, -1.5f), new(1.5f, 2.2f, 1.5f)),
        };
        foreach (int side in new[] { -1, 1 })
        {
            var hinge = new Vector3(side * GarageGateWide / 2, 0, -0.06f);
            float a = side < 0 ? 0 : -GarageGateWide / 2 + 0.005f, b = side < 0 ? GarageGateWide / 2 - 0.005f : 0;
            var leaf = new HallLeaf { Closed = hinge, Open = hinge, OpenTurn = side * 95, Solid = new(new(a, 0.05f, 0), new(b, GarageGateHigh - 0.02f, 0.06f)) };
            Wing(leaf.Mesh, Vector3.Zero, a, b, -side * (GarageGateWide / 2 - 0.15f));
            mover.Leaves.Add(leaf);
        }
        Movers.Add(mover);
    }

    /// <summary>One wing of a garage door: upright boards and a handle near the edge where the two meet.</summary>
    private static void Wing(HallMesh mesh, Vector3 at, float from, float to, float handle)
    {
        void Part(float a, float b, float low, float high, float back, float front, int colour) =>
            Faces(new(at + new Vector3(a, low, back), at + new Vector3(b, high, front)), mesh, Colour(colour));
        Part(from, to, 0.05f, GarageGateHigh - 0.02f, 0, 0.045f, Trim);
        float board = (to - from) / 6;
        for (int i = 0; i < 6; i++)
            Part(from + i * board + 0.012f, from + (i + 1) * board - 0.012f, 0.1f, GarageGateHigh - 0.07f, 0.045f, 0.06f, Trim);
        Part(handle - 0.06f, handle + 0.06f, 1.05f, 1.1f, 0.06f, 0.1f, Steel);
    }
}
