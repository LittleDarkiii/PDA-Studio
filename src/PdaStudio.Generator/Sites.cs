using PdaStudio.Text;
using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>Places farms, sell points and works on plots beside the roads.</summary>
internal sealed partial class NetworkStage
{
    public readonly List<Site> Sites = [];

    public void PlaceSites()
    {
        var rng = new Rng(settings.Seed, "betriebe");
        int scale = Math.Max(1, (int)MathF.Round(plan.Size / 2048f));

        // trade and works stand on main roads near the villages
        var wanted = new List<(SiteKind Kind, string Name)>
        {
            (SiteKind.GrainTrade, L.T("Getreidehandel")), (SiteKind.Fuel, L.T("Tankstelle")), (SiteKind.Dealer, L.T("Landmaschinenhändler")),
            (SiteKind.Dairy, L.T("Molkerei")), (SiteKind.Sawmill, L.T("Sägewerk")), (SiteKind.Bakery, L.T("Bäckerei")),
        };
        if (plan.Size < 1500) wanted = wanted[..3];
        foreach (var (kind, name) in wanted)
        {
            // room for real buildings, their yards and a turning tractor with trailer
            var (length, depth) = kind switch { SiteKind.Fuel => (56f, 40f), SiteKind.Bakery => (46f, 36f), SiteKind.GrainTrade => (110f, 80f), _ => (90f, 68f) };
            foreach (var shrink in new[] { 1f, 0.82f, 0.68f })
                if (Place(rng, kind, name, length * YardScale * shrink, depth * YardScale * shrink, [RoadKind.Main], near: true, 5 + 3 * YardScale))
                    break;
        }

        int farms = settings.Farms > 0 ? settings.Farms : 3 * scale * (scale > 2 ? 2 : 1);
        for (int i = 0; i < farms * 2 + 2 && Sites.Count(s => s.Kind == SiteKind.Farm) < farms; i++)
        {
            // every second farm lies out in the country
            bool near = i % 2 == 0;
            string name = L.F($"Hof {Sites.Count(s => s.Kind == SiteKind.Farm) + 1}");
            float wide = rng.Range(130, 160), deep = rng.Range(100, 120);
            foreach (var shrink in new[] { 1f, 0.85f, 0.72f })
                if (Place(rng, SiteKind.Farm, name, wide * YardScale * shrink, deep * YardScale * shrink, [RoadKind.Main, RoadKind.Track], near, 5 + 4 * YardScale))
                    break;
        }
        // in the mountains flat ground is rare: a smaller farm on rougher ground, which is levelled afterwards
        foreach (var rough in new[] { 14f, 22f })
            if (!Sites.Any(s => s.Kind == SiteKind.Farm))
                Place(rng, SiteKind.Farm, L.T("Hof 1"), 90, 70, [RoadKind.Main, RoadKind.Street, RoadKind.Track], near: true, rough);
    }

    /// <summary>
    /// The way from the road onto each yard: farm drives, and the entrances of works and traders. It ends a few metres
    /// inside the plot, in front of whatever stands there.
    /// </summary>
    public void Driveways()
    {
        foreach (var site in Sites.Where(s => !s.Civic).ToList())
        {
            var ways = Roads.SelectMany(r => Enumerable.Range(0, r.Points.Length - 1).Select(i => (Road: r, A: r.Points[i], B: r.Points[i + 1])))
                .Where(s => Vector2.DistanceSquared(s.A, site.Centre) < 90_000).ToList();
            var candidates = new List<(float Length, Vector2 From, Vector2 To, RoadKind Kind)>();
            foreach (var u in new[] { 0f, -0.15f, 0.15f, -0.3f, 0.3f, -0.42f, 0.42f })
                foreach (var side in new[] { 1f, -1f })
                {
                    var rim = site.Centre + site.Along * (u * site.Length) + site.Across * (side * site.Depth / 2);
                    var inside = rim - site.Across * (side * 6);
                    (float Distance, Vector2 On, RoadKind Kind) nearest = (float.MaxValue, default, default);
                    foreach (var way in ways)
                    {
                        var (distance, t) = WaterStage.Nearest(rim, way.A, way.B);
                        if (distance < nearest.Distance) nearest = (distance, Vector2.Lerp(way.A, way.B, t), way.Road.Kind);
                    }
                    // a drive is short and about level: never one down to a way far below the yard
                    if (nearest.Distance > 120 || !Passable(nearest.On, inside)
                        || Math.Abs(plan.Height[plan.CellOf(nearest.On)] - plan.Height[plan.CellOf(site.Centre)]) > 3) continue;
                    candidates.Add((Vector2.Distance(nearest.On, inside), nearest.On, inside, nearest.Kind));
                }
            if (candidates.Count == 0) continue;
            var best = candidates.MinBy(c => c.Length);
            // off a field track the drive is a track too: a sealed stub would hang on nothing
            var kind = best.Kind == RoadKind.Track ? RoadKind.Track : RoadKind.Street;
            var road = new Road(kind, [.. Resample([best.From, best.To], 6)]) { CustomWidth = 4, Drive = true };
            Roads.Add(road);
            foreach (var p in road.Points) plan.Road[plan.CellOf(p)] = true;
        }

        bool Passable(Vector2 from, Vector2 to)
        {
            int steps = (int)(Vector2.Distance(from, to) / 3) + 1;
            for (int k = 0; k <= steps; k++)
            {
                var p = Vector2.Lerp(from, to, k / (float)steps);
                int c = plan.CellOf(p);
                if (plan.River[c] || plan.Lake[c]) return false;
                foreach (var house in Houses)
                {
                    var d = p - house.Centre;
                    if (Math.Abs(Vector2.Dot(d, house.Along)) < house.Length / 2 + 2 &&
                        Math.Abs(Vector2.Dot(d, new(-house.Along.Y, house.Along.X))) < house.Depth / 2 + 2) return false;
                }
            }
            return true;
        }
    }

    private float YardScale => settings.Yards switch { Yards.Kompakt => 0.72f, Yards.SehrGross => 1.3f, _ => 1 };

    /// <summary>Looks for level, free ground beside a road; the first choices are villages' edges or open country.</summary>
    private bool Place(Rng rng, SiteKind kind, string name, float length, float depth, RoadKind[] on, bool near, float roughest = 5)
    {
        var spots = Roads.Where(r => on.Contains(r.Kind))
            .SelectMany(r => Enumerable.Range(1, Math.Max(0, r.Points.Length - 2)).Where(i => i % 4 == 0).Select(i => (Road: r, Index: i)))
            .OrderBy(_ => rng.NextULong()).ToList();
        (float Score, Site Site)? best = null;
        int tried = 0;
        foreach (var (road, i) in spots)
        {
            var at = road.Points[i];
            var along = Vector2.Normalize(road.Points[i + 1] - road.Points[i - 1]);
            float village = Villages.Count == 0 ? 500 : Villages.Min(v => Vector2.Distance(v.Centre, at) - v.Radius);
            float score = near ? Math.Abs(village - 40) : Math.Max(0, 350 - village);
            foreach (var (side, gap) in new[] { (1f, 6f), (-1f, 6f), (1f, 14f), (-1f, 14f) })
            {
                var centre = at + new Vector2(-along.Y, along.X) * side * (road.Width / 2 + gap + depth / 2);
                var site = new Site(kind, name, centre, along, length, depth);
                if (!Free(site, roughest, out float rough)) continue;
                float total = score + rough * 40;
                if (best is null || total < best.Value.Score) best = (total, site);
                tried++;
            }
            if (tried > 40) break;
        }
        if (best is not { } found) return false;
        Sites.Add(found.Site);
        Furnish(rng, found.Site);
        return true;
    }

    private bool Free(Site site, float roughest, out float rough)
    {
        rough = 0;
        float low = float.MaxValue, high = float.MinValue;
        if (Math.Max(Math.Abs(site.Centre.X), Math.Abs(site.Centre.Y)) > Half - 20) return false;
        float around = MathF.Sqrt(site.Length * site.Length + site.Depth * site.Depth) / 2 + 12;
        List<(Vector2 A, Vector2 B)>? close = null;
        // points at most 9 m apart, so that no way slips through between them
        int na = (int)MathF.Ceiling(site.Length / 18), nb = (int)MathF.Ceiling(site.Depth / 18);
        for (int a = -na; a <= na; a++)
        for (int b = -nb; b <= nb; b++)
        {
            var p = site.Centre + site.Along * (a / (2f * na) * site.Length) + site.Across * (b / (2f * nb) * site.Depth);
            if (Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > Half - 20) return false;
            int c = plan.CellOf(p);
            if (plan.River[c] || plan.Lake[c] || plan.WaterDistance[c] < 18) return false;
            (low, high) = (Math.Min(low, plan.Height[c]), Math.Max(high, plan.Height[c]));
            if (high - low >= roughest) return false;
            close ??= Roads.SelectMany(r => r.Points.Zip(r.Points.Skip(1)))
                .Where(s => WaterStage.Nearest(site.Centre, s.First, s.Second).Distance < around).Select(s => (s.First, s.Second)).ToList();
            foreach (var (from, to) in close)
                if (WaterStage.Nearest(p, from, to).Distance < 5.5f) return false;
        }
        rough = high - low;
        float reach = MathF.Sqrt(site.Length * site.Length + site.Depth * site.Depth) / 2;
        return rough < roughest && Sites.All(s => s.Distance(site.Centre) > reach + 6) && Houses.All(h => site.Distance(h.Centre) > h.Length / 2 + 4);
    }

    /// <summary>The buildings on a plot; the back of the plot is away from the road.</summary>
    private void Furnish(Rng rng, Site site)
    {
        var back = site.Across;
        if (Vector2.Dot(back, site.Centre - (Nearest(site.Centre) ?? site.Centre)) < 0) back = -back;
        Houses.AddRange(Buildings(rng, site, back));
    }

    /// <summary>The buildings on a plot; <paramref name="back"/> points away from its road.</summary>
    internal static List<House> Buildings(Rng rng, Site site, Vector2 back)
    {
        var houses = new List<House>();
        // buildings grow with the plot, so that a yard does not look empty
        float grow = site.Civic ? 1 : Math.Clamp(MathF.Sqrt(site.Length * site.Depth / 3200), 1, 1.75f);
        void Add(float u, float v, float length, float depth, float height, int roof, bool turned = false) =>
            houses.Add(new House(site.Centre + site.Along * (u * site.Length) + back * (v * site.Depth),
                turned ? site.Across : site.Along, length * grow, depth * grow, height, roof));
        const int red = 0x9C4A32, slate = 0x5F6468, sheet = 0x8C8F8A, green = 0x5E7052, white = 0xC9C5BA;
        switch (site.Kind)
        {
            case SiteKind.Church:
                Add(0.06f, 0, 24, 12, 13, slate);
                Add(-0.31f, 0, 7, 7, 32, slate);
                break;
            case SiteKind.Square:
                Add(0.05f, 0.05f, 4, 4, 6, white);         // the fountain
                break;
            case SiteKind.TownHall:
                Add(0, 0.05f, 30, 15, 15, red);
                Add(0, -0.25f, 7, 7, 22, slate);
                break;
            case SiteKind.School:
                Add(0, 0.25f, 40, 12, 11, red);
                Add(-0.32f, -0.12f, 16, 11, 11, red, turned: true);
                Add(0.3f, -0.2f, 18, 14, 7, sheet);
                break;
            case SiteKind.Farm:
                Add(-0.3f, -0.3f, 14, 10, 8, red);                        // house
                Add(0.05f, -0.34f, 9, 7, 5, red);                         // annexe
                Add(0.08f, 0.32f, rng.Range(30, 36), 14, 9, slate);       // stable
                Add(-0.35f, 0.08f, 24, 11, 7, sheet, turned: true);       // machine hall
                Add(0.36f, 0.02f, 22, 11, 7, green, turned: true);        // barn
                Add(-0.33f, 0.35f, 12, 9, 6, red);
                Add(0.34f, 0.34f, 7, 7, 14, white);                       // silos
                Add(0.42f, 0.34f, 5, 5, 11, white);
                Add(0.27f, -0.3f, 14, 8, 4, sheet);                       // shed
                break;
            case SiteKind.Fuel:
                Add(0, -0.12f, 16, 10, 5, white);
                Add(0.22f, 0.27f, 9, 7, 4, slate);
                break;
            case SiteKind.Bakery:
                Add(0, 0.08f, 18, 12, 7, red);
                break;
            case SiteKind.GrainTrade:
                Add(-0.2f, 0.2f, 28, 16, 11, sheet);
                Add(-0.28f, -0.22f, 14, 9, 5, red);
                Add(0.22f, -0.16f, 22, 11, 7, slate, turned: true);
                foreach (var u in new[] { 0.1f, 0.24f, 0.38f }) Add(u, 0.27f, 7, 7, 18, white);
                break;
            default:
                Add(-0.14f, 0.2f, 32, 16, 8, site.Kind == SiteKind.Dairy ? white : site.Kind == SiteKind.Sawmill ? green : sheet);
                Add(0.3f, 0.16f, 18, 11, 6, slate, turned: true);
                Add(-0.3f, -0.24f, 13, 9, 5, red);
                Add(0.22f, -0.3f, 16, 9, 4, sheet);
                break;
        }
        return houses;
    }
}
