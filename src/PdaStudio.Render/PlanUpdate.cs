using PdaStudio.Text;
using System.Numerics;
using System.Text.Json;
using PdaStudio.Generator;

namespace PdaStudio.Render;

[Flags]
public enum UpdateParts { None = 0, Roads = 1, Buildings = 2, Water = 4, Fields = 8, Woods = 16 }

/// <param name="Lost">The user's changes whose object is not there any more, in words.</param>
public sealed record PlanUpdate(WorldPlan Plan, MapEdits Edits, List<string> Lost)
{
    /// <summary>
    /// Takes the chosen parts from a freshly made map and everything else from the old one. The user's changes are
    /// moved to the objects that stand where the old ones stood.
    /// </summary>
    public static PlanUpdate Merge(WorldPlan old, WorldPlan fresh, MapEdits edits, UpdateParts parts)
    {
        if (old.Heights.Size != fresh.Heights.Size) throw new InvalidOperationException(L.T("Die neuen Daten haben eine andere Kartengröße."));
        bool Has(UpdateParts p) => (parts & p) != 0;
        var roads = Has(UpdateParts.Roads) ? fresh.Roads : old.Roads;
        var houses = Has(UpdateParts.Buildings) ? fresh.Houses : old.Houses;
        var woods = Has(UpdateParts.Woods) ? fresh.Woods : old.Woods;
        // the lakes have their beds in the ground: both come from the same side
        var water = Has(UpdateParts.Water) ? fresh : old;
        var fields = Has(UpdateParts.Fields) ? fresh.Fields : old.Fields;
        int room = RealWorldImport.MostFieldsAndWoods - woods.Count;
        if (fields.Count > room)
        {
            var keep = fields.OrderByDescending(f => f.Area).Take(room).ToHashSet();
            fields = [.. fields.Where(keep.Contains).Select((f, i) => f with { Number = i + 1 })];
        }
        var trees = Has(UpdateParts.Woods) ? fresh.Trees : old.Trees;
        if (Has(UpdateParts.Roads) || Has(UpdateParts.Buildings))
            trees = [.. trees.Where(t => !roads.Any(r => Near(r.Points, t) < r.Width / 2 + 1) && !houses.Any(h => Vector2.Distance(h.Centre, t) < h.Length / 2))];

        var plan = new WorldPlan
        {
            Settings = old.Settings with { Credit = fresh.Settings.Credit }, Heights = water.Heights, Rivers = water.Rivers, Lakes = water.Lakes,
            LakeOf = water.LakeOf, LakeGrid = water.LakeGrid, Villages = old.Villages, Roads = roads,
            Bridges = Has(UpdateParts.Roads) ? fresh.Bridges : old.Bridges, Houses = houses, Sites = old.Sites, Fields = fields, Trees = trees, Woods = woods,
        };

        var next = JsonSerializer.Deserialize<MapEdits>(JsonSerializer.Serialize(edits, ProjectFile.Json), ProjectFile.Json)!;
        var lost = new List<string>();

        // buildings, water and woods are known by their place in the list
        var areas = new Dictionary<string, AreaEdit>();
        foreach (var (key, edit) in next.Areas)
        {
            if (edit.Add is not null) { areas[key] = edit; continue; }     // drawn by the user, stays as it is
            // "c12_1" is a part a road has cut off field 12
            var (kind, number) = (key[0], int.Parse(key[1..].Split('_')[0]));
            if (kind is 'p' or 'c')
            {
                if (!Has(UpdateParts.Fields)) areas[key] = edit;
                else if (!edit.Removed) lost.Add(L.T("Änderung an einem Feld"));
                continue;
            }
            var (part, name) = kind switch { 'h' => (UpdateParts.Buildings, L.T("Gebäude")), 'w' => (UpdateParts.Woods, L.T("Wald")), 's' => (UpdateParts.Water, L.T("See")), _ => (UpdateParts.Water, L.T("Wasserlauf")) };
            if (!Has(part)) { areas[key] = edit; continue; }
            int now = kind switch
            {
                'h' => Match(old.Houses, fresh.Houses, number, h => h.Centre, 5),
                'w' => Match(old.Woods, fresh.Woods, number, w => w.Centre, 40),
                's' => Match(old.Lakes, fresh.Lakes, number, l => l.Centre, 25),
                _ => Match(old.Rivers, fresh.Rivers, number, r => r.Points[r.Points.Length / 2], 25),
            };
            if (now >= 0) areas[$"{kind}{now}"] = edit;
            else if (!edit.Removed) lost.Add(L.F($"Änderung an einem Objekt: {name}"));
        }
        next.Areas = areas;

        if (Has(UpdateParts.Roads))
        {
            var moved = new List<RoadEdit>();
            var gone = new HashSet<string>();
            foreach (var edit in next.Roads)
            {
                // "g12" is a road of the map, "g12.1" a piece of one; anything else the user drew
                if (!edit.Id.StartsWith('g')) { moved.Add(edit); continue; }
                var cut = edit.Id.IndexOf('.');
                var number = int.Parse(edit.Id[1..(cut < 0 ? edit.Id.Length : cut)]);
                int now = MatchRoad(old.Roads, fresh.Roads, number);
                if (now >= 0) { edit.Id = $"g{now}" + (cut < 0 ? "" : edit.Id[cut..]); moved.Add(edit); }
                else if (!edit.Removed)
                {
                    // the road is not there any more: the user's course stays as a road of its own
                    if (gone.Add(edit.Id)) lost.Add(L.T("Eine geänderte Straße gibt es nicht mehr. Dein Verlauf bleibt als eigene Straße."));
                    edit.Id = Guid.NewGuid().ToString("N");
                    moved.Add(edit);
                }
            }
            next.Roads = moved;
        }

        if (Has(UpdateParts.Fields))
        {
            var kept = new Dictionary<string, FieldEdit>();
            foreach (var (key, edit) in next.Fields)
            {
                var was = old.Fields.FirstOrDefault(f => KeyOf(f) == key);
                var now = was is null ? null : fields.FirstOrDefault(f => AreaDesigner.Contains(f.Outline, was.Label))
                          ?? fields.Where(f => Vector2.Distance(f.Label, was.Label) < 30).MinBy(f => Vector2.Distance(f.Label, was.Label));
                if (now is not null) kept[KeyOf(now)] = edit;
                else lost.Add(L.F($"Änderung an Feld {edit.Number ?? was?.Number}"));
            }
            next.Fields = kept;
        }
        return new PlanUpdate(plan, next, lost);
    }

    private static string KeyOf(Parcel field) => FormattableString.Invariant($"{field.Label.X:0},{field.Label.Y:0}");

    private static int Match<T>(IReadOnlyList<T> old, IReadOnlyList<T> fresh, int number, Func<T, Vector2> at, float reach)
    {
        if (number < 0 || number >= old.Count) return -1;
        var spot = at(old[number]);
        int best = -1;
        float least = reach;
        for (int i = 0; i < fresh.Count; i++)
        {
            float d = Vector2.Distance(at(fresh[i]), spot);
            if (d <= least) (best, least) = (i, d);
        }
        return best;
    }

    /// <summary>The road of the same kind that runs where the old one ran.</summary>
    private static int MatchRoad(IReadOnlyList<Road> old, IReadOnlyList<Road> fresh, int number)
    {
        if (number < 0 || number >= old.Count) return -1;
        var road = old[number];
        int best = -1;
        float least = 5;
        for (int i = 0; i < fresh.Count; i++)
        {
            if (fresh[i].Kind != road.Kind) continue;
            // both ways, so that a short piece does not pass for a long road
            float d = Math.Max(road.Points.Average(p => Near(fresh[i].Points, p)), fresh[i].Points.Average(p => Near(road.Points, p)));
            if (d < least) (best, least) = (i, d);
        }
        return best;
    }

    private static float Near(Vector2[] line, Vector2 p)
    {
        float least = float.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            Vector2 a = line[i], d = line[i + 1] - a;
            float t = Math.Clamp(Vector2.Dot(p - a, d) / MathF.Max(d.LengthSquared(), 1e-6f), 0, 1);
            least = Math.Min(least, Vector2.Distance(p, a + d * t));
        }
        return least;
    }
}
