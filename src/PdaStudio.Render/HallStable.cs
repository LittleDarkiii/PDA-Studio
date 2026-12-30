using System.Numerics;
using System.Xml.Linq;

namespace PdaStudio.Render;

// A stable built on to the right wall of the hall, as the tools for such halls do it: a lower roof, walls, a door at
// the front, feeding troughs inside, ways out into a fenced run, the feed hopper behind it. Eggs or wool come out on
// pallets behind the hall, milk and slurry are fetched there. Feed, products and run are made up as the game's barns
// have them: chickenBarnSmall, sheepBarnSmall, pigBarnSmall and Rudolf Hormann's cowBarnMedium.

public sealed partial class HallModel
{
    /// <summary>Room for animals: about one on a square metre of floor.</summary>
    public int MaxAnimals => Spec.Use switch
    {
        HallUse.Sheep => Math.Clamp((int)(Spec.Annex * Spec.Length / 2.5f), 10, 80),
        HallUse.Pigs => Math.Clamp((int)(Spec.Annex * Spec.Length / 2), 10, 100),
        HallUse.Cows => Math.Clamp((int)(Spec.Annex * Spec.Length / 8), 5, 60),
        _ => Math.Clamp((int)(Spec.Annex * Spec.Length), 20, 300),
    };
    /// <summary>Sheep or pigs the stable holds by itself, before the run adds room.</summary>
    public int StableRoom => Spec.Use == HallUse.Cows ? Math.Clamp((int)(Spec.Annex * Spec.Length / 10), 4, MaxAnimals)
        : Math.Clamp((int)(Spec.Annex * Spec.Length / 4), 8, MaxAnimals);
    /// <summary>Where the milk and the slurry are fetched, behind the hall: a tanker is driven under the pipe.</summary>
    public Vector3 MilkStation => new(_half / 2, 0, -_long - StationBack);
    public Vector3 SlurryStation => new(-_half / 2, 0, -_long - StationBack);
    public const float StationBack = 3.4f, PipeReach = 2.51f;
    public float StationWide => MathF.Min(1.5f, _half / 2 - 0.2f);
    /// <summary>Where the straw is tipped in, beside the feed hopper.</summary>
    public Vector3 StrawHopper => new(_half + Spec.Annex + 1.9f, 0, Hopper.Z);
    /// <summary>Where the feed is tipped in, on the ground behind the stable.</summary>
    public Vector3 Hopper => new(_half + Spec.Annex / 2, 0, -_long - HopperDeep - 0.3f);
    /// <summary>Half the width and half the depth of the hopper: as wide as the stable allows, to tip into with ease.</summary>
    public float HopperWide => MathF.Min(1.5f, Spec.Annex / 2 - 0.15f);
    public const float HopperDeep = 0.9f;
    /// <summary>How far behind the hall the two rows of pallets lie.</summary>
    public float PalletNear => Spec.Large ? 1.4f : 1.1f;
    public float PalletFar => Spec.Large ? 3.2f : 2.5f;
    public List<Vector3> FoodPlaces { get; } = [];
    public List<Vector3> WaterPlaces { get; } = [];
    /// <summary>The line the feeding trough lies on, and how far it reaches to both sides of the middle.</summary>
    public float TroughX => Spec.Large ? _half + 0.5f : _half + Spec.Annex * 0.45f;
    public float TroughHalf => MathF.Min(Spec.Length - 4, 10) / 2;
    /// <summary>Where along the outer wall of the stable the hatches are.</summary>
    public List<float> HatchPlaces { get; } = [];
    /// <summary>About how many chickens the game lets into the run as it is put up: one on five square metres.</summary>
    public int RunChickens => (int)MathF.Round(5.9f * Spec.Length / 5);

    /// <summary>Height of the underside of the stable's roof above the line x: from the hall's wall gently down.</summary>
    private float AnnexAt(float x)
    {
        float high = MathF.Min(Spec.Eaves - 0.1f, 3.4f), low = MathF.Max(high - Spec.Annex * 0.14f, 2.3f);
        return high + (low - high) * Math.Clamp((x - _half) / Spec.Annex, 0, 1.1f);
    }

    private void Animals()
    {
        bool large = Spec.Large;
        float wide = HopperWide;
        const float deep = HopperDeep, high = 0.75f, thick = 0.04f, FloorLow = 0.14f;
        float end = _half + Spec.Annex;

        // the roof, ribbed down the slope, lined underneath
        float x0 = _half, x1 = end + 0.3f, z0 = -_long - 0.3f, z1 = _long + 0.3f;
        Vector3 At(float x, float z, float lift) => new(x, AnnexAt(x) + lift, z);
        var steps = new SortedSet<float> { z0, z1 };
        for (float z = z0; z < z1; z += Period)
            foreach (float at in new[] { z + 0.13f, z + 0.16f, z + 0.27f, z + Period })
                if (at < z1) steps.Add(at);
        float Lift(float z)
        {
            float at = (z - z0) % Period;
            return 0.06f + (at < 0.13f ? 0 : at < 0.16f ? Rib * (at - 0.13f) / 0.03f : at < 0.27f ? Rib : Rib * (Period - at) / 0.03f);
        }
        float previous = steps.Min;
        foreach (float z in steps.Skip(1))
        {
            Paint.Face(Vector3.UnitY, RoofColour, At(x0, previous, Lift(previous)), At(x1, previous, Lift(previous)), At(x1, z, Lift(z)), At(x0, z, Lift(z)));
            Inside.Face(-Vector3.UnitY, p => Lining(p.Z - z0, p.X),
                At(x0, previous, Lift(previous) - 0.06f), At(x1, previous, Lift(previous) - 0.06f), At(x1, z, Lift(z) - 0.06f), At(x0, z, Lift(z) - 0.06f));
            previous = z;
        }
        foreach (float z in new[] { z0, z1 })
            Paint.Face(new Vector3(0, 0, MathF.Sign(z)), Colour(Trim), At(x0, z, -0.06f), At(x1, z, -0.06f), At(x1, z, 0.12f), At(x0, z, 0.12f));
        Paint.Face(Vector3.UnitX, Colour(Trim), At(x1, z0, -0.06f), At(x1, z1, -0.06f), At(x1, z1, 0.12f), At(x1, z0, 0.12f));

        Slab(x0, x1, z0, z1, AnnexAt, 0.06f + Rib);

        // the floor and its plinth
        static Vector2 Flat(Vector3 p) => new((p.X + p.Y) / 4, (p.Z + p.Y) / 4);
        Concrete.Face(Vector3.UnitY, Flat, new(_half, FloorTop, -_long), new(end, FloorTop, -_long), new(end, FloorTop, _long), new(_half, FloorTop, _long));
        foreach (var (a, b, outward) in new (Vector3, Vector3, Vector3)[]
                 {
                     (new(_half, 0, _long + 0.02f), new(end + 0.02f, 0, _long + 0.02f), Vector3.UnitZ),
                     (new(end + 0.02f, 0, -_long - 0.02f), new(_half, 0, -_long - 0.02f), -Vector3.UnitZ),
                     (new(end + 0.02f, 0, _long + 0.02f), new(end + 0.02f, 0, -_long - 0.02f), Vector3.UnitX),
                 })
            Concrete.Face(outward, p => new((p.X + p.Z) / 4, p.Y / 4), a - Vector3.UnitY * 0.3f, b - Vector3.UnitY * 0.3f, b + Vector3.UnitY * 0.02f, a + Vector3.UnitY * 0.02f);

        // a yellow frame round the place where eggs or wool appear
        if (Spec.Pallets)
        {
            float left = 0.3f, right = _half - 0.3f, back = -_long - PalletFar - 0.6f, front = -_long - PalletNear + 0.6f;
            void Line(float a, float b, float c, float d) =>
                Marking.Face(Vector3.UnitY, p => new(p.X, p.Z), new(a, 0.03f, b), new(c, 0.03f, b), new(c, 0.03f, d), new(a, 0.03f, d));
            Line(left, back, right, back + 0.12f);
            Line(left, front - 0.12f, right, front);
            Line(left, back + 0.12f, left + 0.12f, front - 0.12f);
            Line(right - 0.12f, back + 0.12f, right, front - 0.12f);
        }

        // a funnel to tip into: walls sloping down to a narrow floor, a rim round the top and a grate across it
        void Funnel(Vector3 at, float half)
        {
            float low = half * 0.55f, narrow = deep * 0.55f;
            var colour = Colour(Steel);
            Vector3 P(float px, float py, float pz) => at + new Vector3(px, py, pz);
            void Wall(Vector3 outward, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                Paint.Face(outward, colour, a, b, c, d);
                // the inside of the same wall, a little further in
                Vector3 In(Vector3 p) => p - outward * thick;
                Paint.Face(-outward, colour, In(a), In(b), In(c), In(d));
            }
            foreach (float side in new[] { -1f, 1f })
            {
                Wall(new(0, 0, side), P(-low, FloorLow, side * narrow), P(low, FloorLow, side * narrow), P(half, high, side * deep), P(-half, high, side * deep));
                Wall(new(side, 0, 0), P(side * low, FloorLow, -narrow), P(side * low, FloorLow, narrow), P(side * half, high, deep), P(side * half, high, -deep));
            }
            Block(P(-low, FloorLow - 0.04f, -narrow), P(low, FloorLow, narrow), Steel);
            foreach (float side in new[] { -1f, 1f })
            {
                Block(P(-half - 0.05f, high - 0.04f, side * deep - 0.05f), P(half + 0.05f, high + 0.06f, side * deep + 0.05f), Steel);
                Block(P(side * half - 0.05f, high - 0.04f, -deep + 0.05f), P(side * half + 0.05f, high + 0.06f, deep - 0.05f), Steel);
                // feet at the corners, the funnel stands on them
                foreach (float end in new[] { -1f, 1f })
                    Block(P(side * half - 0.04f, 0, end * deep - 0.04f), P(side * half + 0.04f, high, end * deep + 0.04f), Steel);
            }
            for (float bar = -half + 0.35f; bar < half - 0.2f; bar += 0.35f)
                Block(P(bar - 0.015f, high - 0.01f, -deep), P(bar + 0.015f, high + 0.02f, deep), Steel);
            // what vehicles bump into
            Solids.Add(new(P(-half, 0, -deep), P(half, high, -deep + thick)));
            Solids.Add(new(P(-half, 0, deep - thick), P(half, high, deep)));
            Solids.Add(new(P(-half, 0, -deep + thick), P(-half + thick, high, deep - thick)));
            Solids.Add(new(P(half - thick, 0, -deep + thick), P(half, high, deep - thick)));
        }
        Funnel(Hopper, wide);

        // a long trough: low for chickens to step over, at head height for sheep and pigs along the hall's wall
        float half = TroughHalf, trough = TroughX;
        (float width, float bottom, float rim) = Spec.Use switch
        {
            HallUse.Cows => (0.4f, 0.15f, 0.45f),
            HallUse.Sheep => (0.3f, 0.12f, 0.36f),
            HallUse.Pigs => (0.3f, 0.1f, 0.28f),
            _ => (0.15f, 0.06f, 0.13f),
        };
        Block(new(trough - width, FloorTop, -half), new(trough + width, bottom, half), Steel);
        foreach (float side in new[] { -width, width - 0.03f })
            Block(new(trough + side, bottom, -half), new(trough + side + 0.03f, rim, half), Steel);
        // the two ends, down to the floor
        foreach (float at in new[] { -half - 0.03f, half })
            Block(new(trough - width, FloorTop, at), new(trough + width, rim, at + 0.03f), Steel);
        if (Spec.Use == HallUse.Cows)
        {
            Funnel(StrawHopper, 1.3f);
            // the bedding covers the whole floor, the trough stands in it; while there is none it is hidden under the floor
            float from = _half, to = end;
            Straw.Face(Vector3.UnitY, p => new(p.X / 2, p.Z / 2), new(from, 0, -_long), new(to, 0, -_long), new(to, 0, _long), new(from, 0, _long));
            // a second piece of the same sheet lies in the straw funnel, higher up: it shows that there is straw
            var funnel = StrawHopper;
            float sw = 1.3f * 0.82f, sd = HopperDeep * 0.82f;
            Straw.Face(Vector3.UnitY, p => new(p.X / 2, p.Z / 2), funnel + new Vector3(-sw, 0.5f, -sd), funnel + new Vector3(sw, 0.5f, -sd),
                funnel + new Vector3(sw, 0.5f, sd), funnel + new Vector3(-sw, 0.5f, sd));
            // the game's loading pipe stands between the hall's wall and the place for the tanker; a plate on the wall
            // beside it tells which is which: white for milk, dark for slurry
            foreach (var (station, colour) in new[] { (MilkStation, Trim), (SlurryStation, Steel) })
            {
                float sx = station.X, sz = station.Z, w = StationWide, wall = -_long - 0.2f;
                Block(new(sx + 0.7f, 1.2f, wall - 0.05f), new(sx + 1.3f, 1.9f, wall), colour);
                Solids.Add(new(new(sx - 0.4f, 0, sz + PipeReach - 0.4f), new(sx + 0.4f, 4.5f, sz + PipeReach + 0.4f)));
                void Line(float a, float b, float c, float d) =>
                    Marking.Face(Vector3.UnitY, p => new(p.X, p.Z), new(a, 0.03f, b), new(c, 0.03f, b), new(c, 0.03f, d), new(a, 0.03f, d));
                Line(sx - w, sz - 1.5f, sx + w, sz - 1.38f);
                Line(sx - w, sz + 1.38f, sx + w, sz + 1.5f);
                Line(sx - w, sz - 1.38f, sx - w + 0.12f, sz + 1.38f);
                Line(sx + w - 0.12f, sz - 1.38f, sx + w, sz + 1.38f);
            }
        }

        for (int i = 0; i < 3; i++)
            FoodPlaces.Add(new(trough + width + (Spec.Use == HallUse.Cows ? 1 : large ? 0.6f : 0.25f), FloorTop, half * (i - 1) * 0.6f));

        if (large)
        {
            // the drinker, which fills itself, at the outer wall towards the back
            float x = end - 0.65f, z = -_long + 1.8f;
            Block(new(x - 0.25f, FloorTop, z - 0.8f), new(x + 0.25f, 0.3f, z + 0.8f), Steel);
            foreach (float side in new[] { -0.25f, 0.21f })
                Block(new(x + side, 0.3f, z - 0.8f), new(x + side + 0.04f, 0.42f, z + 0.8f), Steel);
            foreach (float at in new[] { z - 0.84f, z + 0.8f })
                Block(new(x - 0.25f, FloorTop, at), new(x + 0.25f, 0.42f, at + 0.04f), Steel);
            foreach (float at in new[] { -0.4f, 0.4f })
                WaterPlaces.Add(new(x - 0.75f, FloorTop, z + at));
        }

        int lamps = Math.Clamp((int)MathF.Ceiling(Spec.Length / 8), 1, 4);
        for (int i = 0; i < lamps; i++)
            CeilingLamps.Add(new(_half + Spec.Annex * 0.5f, AnnexAt(_half + Spec.Annex * 0.5f) - 0.05f, -_long + Spec.Length * (i + 0.5f) / lamps));
    }
}

public static partial class HallMod
{
    private static Node Animals(HallModel model)
    {
        bool large = model.Spec.Large, pigs = model.Spec.Use == HallUse.Pigs, cows = model.Spec.Use == HallUse.Cows;
        float hw = model.HopperWide - 0.06f, hd = HallModel.HopperDeep - 0.06f;
        float x = model.Spec.Width / 2, z = model.Spec.Length / 2, end = x + model.Spec.Annex, middle = x + model.Spec.Annex / 2;
        Node Zone(string name, Vector3 at, Vector3 min, Vector3 max, string look) =>
            new(name, at) { Mesh = Boxed(new(min, max)), Material = 3, Look = look };

        var coop = new Node("stable").Add(
            Zone("infoTrigger", default, new(-x - 1, 0, -z - 4.6f), new(end + 1, 3, z + 3.5f), Trigger("0x100000")),
            Zone("exactFillRootNodeFood", model.Hopper, new(-hw, 0.55f, -hd), new(hw, 0.7f, hd),
                "kinematic=\"true\" compound=\"true\" collisionFilterGroup=\"0x40000000\" collisionFilterMask=\"0x20000000\" nonRenderable=\"true\""),
            new Node("markerFood", model.Hopper + new Vector3(0, 0, -HallModel.HopperDeep - 0.4f)),
            new Node("markerAnimals", new(middle, 0, z + 2.3f)),
            Zone("loadingTrigger", new(middle, 0, z + 2.3f), new(-1, 0, -1), new(1, 2, 1),
                "kinematic=\"true\" compound=\"true\" trigger=\"true\" collisionFilterGroup=\"0x20000000\" collisionFilterMask=\"0x100000\" nonRenderable=\"true\""));

        var places = new Node("foodPlaces");
        // sheep and pigs turn their heads to the trough at the hall's wall
        for (int i = 0; i < model.FoodPlaces.Count; i++) places.Add(new Node($"foodPlace0{i + 1}", model.FoodPlaces[i]) { Turn = large ? -90 : 0 });
        if (large)
        {
            var water = new Node("waterPlaces");
            for (int i = 0; i < model.WaterPlaces.Count; i++) water.Add(new Node($"waterPlace0{i + 1}", model.WaterPlaces[i]) { Turn = 90 });
            coop.Add(water, Zone("baleTrigger", model.Hopper, new(-hw, 0.3f, -hd), new(hw, 1.1f, hd),
                "static=\"true\" trigger=\"true\" collisionFilterGroup=\"0x20000000\" collisionFilterMask=\"0x40000\" nonRenderable=\"true\""));
        }

        // the floor the chickens walk on: the game works out their ways from it
        var ground = new HallMesh();
        float from = x + 0.1f, gx = end - 0.45f, gz = z - 0.45f;
        ground.Face(Vector3.UnitY, p => new(p.X, p.Z), new(from, 0.03f, -gz), new(gx, 0.03f, -gz), new(gx, 0.03f, gz), new(from, 0.03f, gz));

        // through each hatch and a step into the run
        float way = cows ? 0.8f : model.Spec.Use == HallUse.Sheep ? 0.6f : pigs ? 0.45f : 0.2f;
        foreach (float at in model.HatchPlaces)
            ground.Face(Vector3.UnitY, p => new(p.X, p.Z), new(gx, 0.03f, at - way), new(end + 0.8f, 0.03f, at - way), new(end + 0.8f, 0.03f, at + way), new(gx, 0.03f, at + way));

        // the feed to be seen: one sheet in the trough and one in the hopper, which the game raises and lowers together
        // and gives the look of what was tipped in
        var feed = new HallMesh();
        void Level(float x0, float x1, float y, float z0, float z1) =>
            feed.Face(Vector3.UnitY, p => new(p.X, p.Z), new(x0, y, z0), new(x1, y, z0), new(x1, y, z1), new(x0, y, z1));
        float hx = model.Hopper.X - model.TroughX, hz = model.Hopper.Z;
        float fw = large ? 0.26f : 0.12f;
        Level(-fw, fw, 0, -model.TroughHalf, model.TroughHalf);
        // in the funnel the sheet is narrower, as its walls slope
        Level(hx - hw * 0.82f, hx + hw * 0.82f, large ? 0.3f : 0.45f, hz - hd * 0.82f, hz + hd * 0.82f);
        coop.Add(new Node("foodPlane", new(model.TroughX, Feed(model.Spec.Use).High, 0)) { Mesh = feed, Material = 3, Look = "clipDistance=\"60\"" });

        // egg or wool pallets in two rows behind the right half of the back wall
        float row = x - 1;
        Node Pallets(int number, float back) =>
            new Node($"palletAreaStart0{number}", new(0.5f, 0, -z - back)) { Turn = 90 }.Add(new Node($"palletAreaEnd0{number}", new(0, 0, row)));

        coop.Add(places,
            new Node("navigationRootNode").Add(new Node("navigationMeshShape") { Mesh = ground, Material = 3, Look = "nonRenderable=\"true\"" }));
        // pigs give nothing on pallets: theirs is where feed on a pallet is emptied into the hopper
        if (pigs) coop.Add(Zone("palletTrigger", model.Hopper, new(-hw, 0.3f, -hd), new(hw, 1.8f, hd), Trigger("0x10000")));
        if (model.Spec.Pallets)
            coop.Add(Zone("palletTrigger", default, new(0.2f, 0, -z - 4.2f), new(x, 2.5f, -z - 0.4f), Trigger("0x10000")),
                Pallets(1, model.PalletNear), Pallets(2, model.PalletFar));
        if (cows)
        {
            var bedding = new Node("strawPlane", new(0, StrawHigh, 0)) { Mesh = model.Straw, Material = 6, Look = "receiveShadows=\"true\"" };
            float w = model.StationWide;
            // a tanker under the pipe is met by the station's trigger
            Node Station(string name, Vector3 at) => Zone(name, at, new(-w, 0, -1.5f), new(w, 4, 1.5f),
                "static=\"true\" trigger=\"true\" collisionFilterGroup=\"0x20000000\" collisionFilterMask=\"0x40000000\" nonRenderable=\"true\"");
            // where the game's loading pipes are hung in, turned so that they reach away from the wall
            var pipe = new Vector3(0, 0, HallModel.PipeReach);
            coop.Add(new Node("milkPipe", model.MilkStation + pipe) { Turn = 180 }, new Node("liquidManurePipe", model.SlurryStation + pipe) { Turn = 180 },
                Zone("baleTriggerStraw", model.StrawHopper, new(-1.24f, 0.3f, -hd), new(1.24f, 1.8f, hd),
                    "static=\"true\" trigger=\"true\" collisionFilterGroup=\"0x20000000\" collisionFilterMask=\"0x40000\" nonRenderable=\"true\""));
            coop.Add(bedding, Station("milkTrigger", model.MilkStation), Station("liquidManureTrigger", model.SlurryStation),
                Zone("exactFillRootNodeStraw", model.StrawHopper, new(-1.24f, 0.55f, -hd), new(1.24f, 0.7f, hd),
                    "kinematic=\"true\" compound=\"true\" collisionFilterGroup=\"0x40000000\" collisionFilterMask=\"0x20000000\" nonRenderable=\"true\""));
        }
        // the run: from the back corner of the stable out, forward and back to its front corner. The stable's own wall
        // closes it, as in the game's pigBarnSmall, so no fence stands in front of the ways out
        if (model.Spec.HasRun)
            coop.Add(new Node("fenceNodes").Add(
                new Node("fenceNode1", new(end + 0.1f, 0, z)), new Node("fenceNode2", new(end + 0.1f, 0, -z)),
                new Node("fenceNode3", new(end + Run, 0, -z)), new Node("fenceNode4", new(end + Run, 0, z))));
        return coop;
    }

    /// <summary>Height of the straw with the store full; empty, it lies just under the floor.</summary>
    private const float StrawLow = -0.03f, StrawHigh = 0.09f;

    /// <summary>Height of the feed in an empty and a full trough.</summary>
    private static (float Low, float High) Feed(HallUse use) => use switch
    {
        HallUse.Cows => (0.17f, 0.4f),
        HallUse.Sheep => (0.14f, 0.33f),
        HallUse.Pigs => (0.12f, 0.26f),
        _ => (0.045f, 0.125f),
    };

    /// <summary>How far the fenced run reaches out from the stable.</summary>
    private const float Run = 6;

    /// <summary>What makes the building a stable, after the game's chickenBarnSmall, sheepBarnSmall
    /// and pigBarnSmall.</summary>
    private static object[] Husbandry(HallModel model)
    {
        static XElement E(string name, params object[] content) => new(name, content);
        static XAttribute A(string name, object value) => new(name, value);
        XElement Marker(string node, string icon) => E("triggerMarker", A("node", node),
            A("filename", $"$data/shared/assets/marker/{icon}.i3d"), A("adjustToGround", "true"));
        var use = model.Spec.Use;
        bool sheep = use == HallUse.Sheep, pigs = use == HallUse.Pigs, cows = use == HallUse.Cows, large = model.Spec.Large, run = model.Spec.HasRun;
        int animals = model.MaxAnimals;
        var kind = sheep ? "SHEEP" : pigs ? "PIG" : cows ? "COW" : "CHICKEN";
        XElement Held(string fill, int litres) => E("capacity", A("fillType", fill), A("capacity", litres));
        XElement Loads(string node, string fills) => E("loadTrigger", A("triggerNode", node), A("fillTypes", fills), A("fillLitersPerSecond", 2000));
        XElement Section(params int[] nodes) => E("section", A("segmentId", "SEGMENT"), A("customizable", "true"),
            nodes.Select(n => E("node", A("node", $"fenceNode{n}"))));
        IEnumerable<XElement> Places(string tag, int count) => Enumerable.Range(1, count).Select(n => E(tag, A("node", $"{tag}0{n}")));
        // what sheep graze on, once it has grown on their meadow
        XElement Grazed(string fruit) => E("fruitType", A("name", fruit), A("eatableStartGrowthState", "greenMiddle"),
            A("eatableEndGrowthState", "harvestReady"), A("eatenGrowthState", "greenSmall"));

        var husbandry = E("husbandry", A("saveId", "Animals_" + kind), A("hasStatistics", "false"),
            !cows ? null! : new object[]
            {
                // manure has no room here: it goes to a manure heap set up nearby, as with the game's barns
                E("storage", A("node", "storage"), A("fillTypes", "LIQUIDMANURE MILK STRAW MANURE"), A("isExtension", "false"),
                    Held("LIQUIDMANURE", animals * 1100), Held("MILK", animals * 700), Held("STRAW", animals * 600), Held("MANURE", 0)),
                E("unloadingStation", A("supportsExtension", "true"), A("storageRadius", 50), A("hideFromPricesMenu", "true"),
                    E("unloadTrigger", A("exactFillRootNode", "exactFillRootNodeStraw"), A("fillTypes", "STRAW")),
                    E("baleTrigger", A("triggerNode", "baleTriggerStraw"), A("fillTypes", "STRAW"), A("deleteLitersPerSecond", 500)),
                    E("unloadTrigger", A("fillTypes", "MANURE MILK LIQUIDMANURE"))),
                E("loadingStation", A("supportsExtension", "true"), A("storageRadius", 50), A("fillTypes", "STRAW"),
                    Loads("liquidManureTrigger", "LIQUIDMANURE"), Loads("milkTrigger", "MILK")),
            },
            E("animals", A("type", kind), run ? A("baseMaxNumAnimals", large ? model.StableRoom : 0) : null!, A("maxNumAnimals", animals),
                sheep ? null! : A("maxNumVisualAnimals", cows ? Math.Clamp(animals, 5, 20) : pigs ? Math.Clamp(animals / 2, 5, 20) : Math.Clamp(animals / 5, 5, 25)),
                E("navigation", A("shape", "navigationMeshShape")),
                E("loadingTrigger", A("node", "loadingTrigger"))),
            E("food", A("capacity", animals * (cows ? 900 : sheep ? 160 : pigs ? 250 : 40)),
                E("foodPlaces", Places("foodPlace", model.FoodPlaces.Count)),
                E("foodPlane", A("node", "foodPlane"), A("minY", Feed(use).Low), A("maxY", Feed(use).High),
                    A("changeVisibility", "true"), A("defaultFillType", cows ? "FORAGE" : sheep ? "DRYGRASS_WINDROW" : "WHEAT")),
                E("unloadTrigger", A("exactFillRootNode", "exactFillRootNodeFood")),
                large ? E("baleTrigger", A("triggerNode", "baleTrigger"), cows ? A("deleteLitersPerSecond", 200) : null!) : null!,
                pigs ? E("palletTrigger", A("triggerNode", "palletTrigger")) : null!),
            large ? E("water", A("automaticWaterSupply", "true"), E("waterPlaces", Places("waterPlace", model.WaterPlaces.Count))) : null!,
            !cows ? null! : new object[]
            {
                E("liquidManure"), E("milk"),
                E("straw", E("manure", A("factor", "1.5")), E("strawPlane", A("node", "strawPlane"), A("minY", StrawLow), A("maxY", StrawHigh), A("changeVisibility", "true"), A("colorChange", "false"))),
            },
            !model.Spec.Pallets ? null! : E("pallets", E("palletSpawner", A("fillTypes", sheep ? "WOOL GOATMILK" : "EGG"), A("maxNumPallets", sheep ? 8 : 6),
                E("palletTrigger", A("node", "palletTrigger")),
                E("spawnPlaces", new[] { 1, 2 }.Select(n => E("spawnPlace", A("startNode", $"palletAreaStart0{n}"), A("endNode", $"palletAreaEnd0{n}")))))),
            !run ? null! : E("fence", A("xmlFilename", "$data/placeables/brandless/fences/husbandries/" + (sheep ? "sheepNetFence/sheepNetFence.xml"
                    : pigs ? "level01/fencesFarmLevel01.xml" : cows ? "cowFence/cowFence.xml" : "chickenNetFence/chickenNetFence.xml")),
                E("sections", Section(2, 3, 4, 1))),
            !run ? null! : E("meadow", sheep || cows ? new[] { Grazed("GRASS"), Grazed("MEADOW") } : null!,
                E("createTask", A("weedState", 0), E("ground", A("type", "NONE")), E("terrainGroundType", A("name", pigs ? "dirt" : "grass")))));

        return
        [
            E("triggerMarkers", Marker("markerFood", "markerIconFood"), Marker("markerAnimals", "markerIconAnimals")),
            E("hotspots", E("hotspot", A("type", kind), A("teleportNode", "markerAnimals"))),
            E("infoTrigger", A("triggerNode", "infoTrigger")),
            husbandry,
        ];
    }
}
