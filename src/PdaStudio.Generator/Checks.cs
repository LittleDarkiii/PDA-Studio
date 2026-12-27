using PdaStudio.Text;
using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>Makes sure that the ground makes sense. An empty list means everything is fine.</summary>
public static class TerrainChecks
{
    public sealed record Report(float Lowest, float Highest, float SteepestPercent, float SteepShare, List<string> Problems);

    public static Report Run(WorldPlan plan)
    {
        var g = plan.Heights;
        var problems = new List<string>();
        float low = g.H.Min(), high = g.H.Max();
        if (g.H.Any(h => !float.IsFinite(h))) problems.Add(L.T("Höhenwerte sind ungültig."));
        if (low < 1 || high > 254) problems.Add(L.F($"Höhen außerhalb des darstellbaren Bereichs: {low:0.0} bis {high:0.0} m."));

        // slopes per metre; anything near a wall or a spike is a fault
        float steepest = 0;
        long steep = 0;
        float limit = Profile.Of(plan.Settings.Landscape).MaxSlope + 0.15f;
        for (int z = 0; z + 1 < g.N; z++)
        for (int x = 0; x + 1 < g.N; x++)
        {
            float slope = Math.Max(Math.Abs(g[x + 1, z] - g[x, z]), Math.Abs(g[x, z + 1] - g[x, z])) / g.Cell;
            steepest = Math.Max(steepest, slope);
            if (slope > limit) steep++;
        }
        float share = steep * 100f / ((g.N - 1f) * (g.N - 1f));
        if (steepest > 1.2f) problems.Add(L.F($"Steilwand oder Zacke: {steepest * 100:0} % Neigung."));
        if (share > 0.2f) problems.Add(L.F($"{share:0.00} % der Fläche sind steiler als für diese Landschaft erlaubt."));

        foreach (var (river, number) in plan.Rivers.Select((r, i) => (r, i + 1)))
        {
            for (int i = 1; i < river.Levels.Length; i++)
                if (river.Levels[i] > river.Levels[i - 1] + 0.001f) { problems.Add(L.F($"Gewässer {number} läuft bergauf.")); break; }
            var end = river.Points[^1];
            bool edge = Math.Max(Math.Abs(end.X), Math.Abs(end.Y)) >= g.Size / 2 - 2 * g.Size / (plan.LakeGrid - 1);
            bool arrives = river.End switch
            {
                RiverEnd.Edge => edge,
                RiverEnd.Lake => plan.Lakes.Count > 0 && IsNearLake(plan, end),
                _ => plan.Rivers.Where(o => o != river).Any(o => Enumerable.Range(0, o.Points.Length - 1)
                        .Any(i => WaterStage.Nearest(end, o.Points[i], o.Points[i + 1]).Distance <= o.Widths[i] / 2 + 3 * g.Size / (plan.LakeGrid - 1))),
            };
            if (!arrives) problems.Add(L.F($"Gewässer {number} endet im Nichts."));

            // a brook must not run along beside another water
            if (!river.Main)
            {
                int beside = river.Points.Take(river.Points.Length * 3 / 4).Count(p => plan.Rivers.TakeWhile(o => o != river)
                    .Any(o => Enumerable.Range(0, o.Points.Length - 1).Any(i => WaterStage.Nearest(p, o.Points[i], o.Points[i + 1]).Distance < o.Widths[i] / 2 + 30)));
                if (beside > river.Points.Length / 5) problems.Add(L.F($"Gewässer {number} läuft neben einem anderen her."));
            }

            // the water must be held: in the middle of the bed the ground lies under the water
            int dry = 0;
            for (int i = 0; i < river.Points.Length; i++)
                if (g.At(river.Points[i]) > river.Levels[i] + 0.05f) dry++;
            if (dry > river.Points.Length / 20) problems.Add(L.F($"Gewässer {number}: an {dry} Stellen liegt der Grund über dem Wasser."));
        }
        Ways(plan, problems);
        Land(plan, problems);
        return new Report(low, high, steepest * 100, share, problems);
    }

    /// <summary>Roads, bridges, villages and houses.</summary>
    private static void Ways(WorldPlan plan, List<string> problems)
    {
        var g = plan.Heights;
        float half = g.Size / 2;
        bool Touches(Vector2 p, Road road, float slack) => Enumerable.Range(0, road.Points.Length - 1)
            .Any(i => WaterStage.Nearest(p, road.Points[i], road.Points[i + 1]).Distance <= slack);
        bool OnBridge(Vector2 p) => plan.Bridges.Any(b => WaterStage.Nearest(p, b.From, b.To).Distance < b.Width / 2 + 1);

        if (plan.Villages.Count == 0) problems.Add(L.T("Die Karte hat kein Dorf."));
        // all sealed roads form one net that reaches the map edge
        var sealed_ = plan.Roads.Where(r => r.Kind != RoadKind.Track).ToList();
        if (sealed_.Count > 0)
        {
            var reached = new List<Road> { sealed_[0] };
            for (int k = 0; k < reached.Count; k++)
                foreach (var other in sealed_)
                    if (!reached.Contains(other) && (other.Points.Any(p => Touches(p, reached[k], 7)) || reached[k].Points.Any(p => Touches(p, other, 7))))
                        reached.Add(other);
            if (reached.Count < sealed_.Count) problems.Add(L.F($"{sealed_.Count - reached.Count} Straßen hängen nicht am Netz."));
            if (!sealed_.Any(r => r.Points.Any(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) > half - 12))) problems.Add(L.T("Keine Straße führt aus der Karte."));
        }
        foreach (var village in plan.Villages)
        {
            if (!sealed_.Any(r => Touches(village.Centre, r, 25))) problems.Add(L.F($"{village.Name} hat keine Straße."));
        }

        int steep = 0, tilted = 0, wet = 0, total = 0;
        foreach (var road in plan.Roads)
            for (int i = 0; i + 1 < road.Points.Length; i++)
            {
                Vector2 a = road.Points[i], b = road.Points[i + 1], mid = (a + b) / 2;
                float length = Vector2.Distance(a, b);
                if (length < 1) continue;
                total++;
                if (Math.Abs(road.Heights[i + 1] - road.Heights[i]) / length > road.MaxSlope + 0.02f) steep++;
                if (OnBridge(mid)) continue;
                var across = Vector2.Normalize(new Vector2(-(b - a).Y, (b - a).X)) * road.Width * 0.4f;
                if (Math.Abs(g.At(mid + across) - g.At(mid - across)) > 0.6f) tilted++;
                if (plan.Rivers.Any(r => Enumerable.Range(0, r.Points.Length - 1)
                        .Any(k => WaterStage.Nearest(mid, r.Points[k], r.Points[k + 1]).Distance < r.Widths[k] / 2 - 1))) wet++;
            }
        int Allowed(float share) => (int)(total * share);
        if (steep > Allowed(0.01f)) problems.Add(L.F($"{steep} von {total} Straßenstücken sind zu steil."));
        if (tilted > Allowed(0.02f)) problems.Add(L.F($"{tilted} von {total} Straßenstücken liegen schief."));
        if (wet > 0) problems.Add(L.F($"{wet} Straßenstücke liegen ohne Brücke im Wasser."));
        foreach (var bridge in plan.Bridges)
            if (Vector2.Distance(bridge.From, bridge.To) > 110) problems.Add(L.F($"Brücke von {Vector2.Distance(bridge.From, bridge.To):0} m Länge."));
        foreach (var house in plan.Houses)
            if (plan.Roads.Any(r => Touches(house.Centre, r, r.Width / 2 + 2))) { problems.Add(L.T("Ein Haus steht auf einer Straße.")); break; }
    }

    /// <summary>Fields and farms.</summary>
    private static void Land(WorldPlan plan, List<string> problems)
    {
        var g = plan.Heights;
        if (plan.Fields.Count < (g.Size < 1500 ? 2 : 6)) problems.Add(L.F($"Nur {plan.Fields.Count} Felder."));
        if (!plan.Sites.Any(s => s.Kind == SiteKind.Farm)) problems.Add(L.T("Kein Hof."));
        if (plan.Sites.Count(s => s.Kind != SiteKind.Farm && !s.Civic) < 2) problems.Add(L.T("Zu wenige Verkaufsstellen und Betriebe."));

        if (plan.Fields.Count + plan.Woods.Count > LandStage.MaxFarmlands) problems.Add(L.F($"{plan.Fields.Count} Felder und {plan.Woods.Count} Wälder: zusammen mehr als {LandStage.MaxFarmlands} Farmlands."));

        const float cell = 6;
        int n = (int)(g.Size / cell);
        var taken = new int[n * n];
        int overlap = 0, inside = 0, wet = 0, road = 0, steep = 0, away = 0;
        var roads = plan.Roads.SelectMany(r => Enumerable.Range(0, r.Points.Length - 1).Select(i => (A: r.Points[i], B: r.Points[i + 1], Half: r.Width / 2)))
            .ToLookup(s => ((int)MathF.Floor(s.A.X / 64), (int)MathF.Floor(s.A.Y / 64)));
        float RoadGap(Vector2 p)
        {
            float best = float.MaxValue;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                foreach (var s in roads[((int)MathF.Floor(p.X / 64) + dx, (int)MathF.Floor(p.Y / 64) + dz)])
                    best = Math.Min(best, WaterStage.Nearest(p, s.A, s.B).Distance - s.Half);
            return best;
        }
        foreach (var field in plan.Fields)
        {
            float minX = field.Outline.Min(p => p.X), maxX = field.Outline.Max(p => p.X), minZ = field.Outline.Min(p => p.Y), maxZ = field.Outline.Max(p => p.Y);
            // along the whole border, not only at its corners
            if (!field.Outline.Select((p, i) => (A: p, B: field.Outline[(i + 1) % field.Outline.Length]))
                    .Any(e => Enumerable.Range(0, (int)(Vector2.Distance(e.A, e.B) / 6) + 1)
                        .Any(k => RoadGap(Vector2.Lerp(e.A, e.B, k * 6 / Math.Max(6, Vector2.Distance(e.A, e.B)))) < 18))) away++;
            for (int z = Math.Max(0, (int)((minZ + g.Size / 2) / cell)); z <= Math.Min(n - 1, (int)((maxZ + g.Size / 2) / cell)); z++)
            for (int x = Math.Max(0, (int)((minX + g.Size / 2) / cell)); x <= Math.Min(n - 1, (int)((maxX + g.Size / 2) / cell)); x++)
            {
                var p = new Vector2((x + 0.5f) * cell - g.Size / 2, (z + 0.5f) * cell - g.Size / 2);
                if (!Inside(field.Outline, p)) continue;
                inside++;
                if (taken[z * n + x] != 0) overlap++;
                taken[z * n + x] = field.Number;
                if (RoadGap(p) < -1) road++;
                if (plan.Rivers.Any(r => Enumerable.Range(0, r.Points.Length - 1).Any(k => WaterStage.Nearest(p, r.Points[k], r.Points[k + 1]).Distance < r.Widths[k] / 2))) wet++;
                float slope = new Vector2(g.At(p + new Vector2(6, 0)) - g.At(p - new Vector2(6, 0)), g.At(p + new Vector2(0, 6)) - g.At(p - new Vector2(0, 6))).Length() / 12;
                if (slope > 0.25f) steep++;
            }
        }
        if (overlap > inside * 0.005f) problems.Add(L.F($"Felder überlappen sich ({overlap} von {inside} Proben)."));
        if (road > inside * 0.005f) problems.Add(L.F($"Straßen liegen in Feldern ({road} von {inside} Proben)."));
        if (wet > 0) problems.Add(L.F($"Felder liegen im Wasser ({wet} Proben)."));
        if (steep > inside * 0.02f) problems.Add(L.F($"Zu steile Felder ({steep} von {inside} Proben)."));
        if (away > 0) problems.Add(L.F($"{away} Felder ohne Weg."));
        foreach (var site in plan.Sites)
        {
            var heights = new[] { -0.4f, 0, 0.4f }.SelectMany(a => new[] { -0.4f, 0, 0.4f }.Select(b => g.At(site.Centre + site.Along * (a * site.Length) + site.Across * (b * site.Depth)))).ToList();
            if (heights.Max() - heights.Min() > 1.2f) problems.Add(L.F($"{site.Name}: Hof nicht eben ({heights.Max() - heights.Min():0.0} m)."));
        }
    }

    internal static bool Inside(Vector2[] outline, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
            if (outline[i].Y > p.Y != outline[j].Y > p.Y &&
                p.X < (outline[j].X - outline[i].X) * (p.Y - outline[i].Y) / (outline[j].Y - outline[i].Y) + outline[i].X)
                inside = !inside;
        return inside;
    }

    private static bool IsNearLake(WorldPlan plan, Vector2 at)
    {
        int n = plan.LakeGrid;
        float cell = plan.Heights.Size / (n - 1f);
        int cx = (int)MathF.Round((at.X + plan.Heights.Size / 2) / cell), cz = (int)MathF.Round((at.Y + plan.Heights.Size / 2) / cell);
        for (int z = cz - 6; z <= cz + 6; z++)
        for (int x = cx - 6; x <= cx + 6; x++)
            if (x >= 0 && z >= 0 && x < n && z < n && plan.LakeOf[z * n + x] > 0) return true;
        return false;
    }
}
