using System.Numerics;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class RoadCutsFieldTests
{
    private static WorldPlan Without(WorldPlan plan, int number) => new()
    {
        Settings = plan.Settings, Heights = plan.Heights, Rivers = plan.Rivers, Lakes = plan.Lakes, LakeOf = plan.LakeOf,
        LakeGrid = plan.LakeGrid, Villages = plan.Villages, Roads = plan.Roads, Bridges = plan.Bridges, Houses = plan.Houses,
        Sites = plan.Sites, Fields = [.. plan.Fields.Where(f => f.Number != number)], Trees = plan.Trees, Woods = plan.Woods,
    };

    [Fact]
    public void A_road_drawn_through_a_field_leaves_two_fields_beside_it()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = 1, Agriculture = Agriculture.Viel });
        float half = plan.Heights.Size / 2;
        // a straight piece through the middle of one of the large fields
        foreach (var field in plan.Fields.OrderByDescending(f => f.Area))
        {
            // right across it: from beyond one edge to beyond the other
            var across = new Vector2((field.Outline.Max(p => p.X) - field.Outline.Min(p => p.X)) + 30, 0);
            var edit = new RoadEdit { Id = "t", Kind = RoadKind.Street, Points = [[field.Label.X - across.X, field.Label.Y], [field.Label.X + across.X, field.Label.Y]] };
            if (Math.Abs(field.Label.X) + across.X + 10 > half) continue;
            WorldPlan built;
            var pieces = new Dictionary<Parcel, string>(ReferenceEqualityComparer.Instance);
            try { built = RoadDesigner.Build(plan, [edit], pieces: pieces).Plan; }
            catch (RoadProblem) { continue; }

            var road = built.Roads.Single(r => Vector2.Distance(r.Points[0], new Vector2(edit.Points[0][0], edit.Points[0][1])) < 1);
            foreach (var parcel in built.Fields)
                foreach (var corner in parcel.Outline)
                    for (int i = 0; i + 1 < road.Points.Length; i++)
                    {
                        var (a, d) = (road.Points[i], road.Points[i + 1] - road.Points[i]);
                        float t = Math.Clamp(Vector2.Dot(corner - a, d) / d.LengthSquared(), 0, 1);
                        Assert.True(Vector2.Distance(corner, a + d * t) >= road.Width / 2, $"field {parcel.Number} reaches onto the road");
                    }
            Assert.NotEmpty(pieces);
            Assert.Equal(built.Fields.Count, built.Fields.Select(f => f.Number).Distinct().Count());
            // removing the large part afterwards leaves the other one, and a second road cuts that too
            var number = int.Parse(pieces.Values.First()[1..].Split('_')[0]);
            var original = plan.Fields.Single(f => f.Number == number);
            var gone = new AreaEdit { Removed = true, After = 1 };
            var history = new FieldHistory(new Dictionary<int, (Vector2[], AreaEdit, int)> { [number] = (original.Outline, gone, 0) },
                new Dictionary<string, AreaEdit>(), plan.Fields.Max(f => f.Number), half);
            var without = Without(plan, number);
            var rest = new Dictionary<Parcel, string>(ReferenceEqualityComparer.Instance);
            var left = RoadDesigner.Build(without, [edit], history: history, pieces: rest).Plan;
            Assert.Contains(rest.Values, k => k.StartsWith($"c{number}_"));
            Assert.DoesNotContain(left.Fields, f => f.Number == number);
            // the numbers of the first road's pieces stay when the road is drawn again
            var again = new Dictionary<Parcel, string>(ReferenceEqualityComparer.Instance);
            var moved = new RoadEdit { Id = "t", Kind = RoadKind.Street, Points = [.. edit.Points.Select(p => new[] { p[0], p[1] + 3 })] };
            RoadDesigner.Build(without, [edit, moved], history: history, pieces: again);
            Assert.Contains(again.Values, k => k.StartsWith($"c{number}_"));
            // without the road the fields are as before
            Assert.Equal(plan.Fields.Count, RoadDesigner.Build(plan, []).Plan.Fields.Count);
            return;
        }
        Assert.Fail("no field took the road");
    }

    private static float Gap(Vector2 p, Road road) => Enumerable.Range(0, road.Points.Length - 1).Min(k =>
    {
        var (a, d) = (road.Points[k], road.Points[k + 1] - road.Points[k]);
        return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1));
    });

    /// <summary>A road from edge to edge of a field, moved sideways by a part of its height.</summary>
    private static RoadEdit Across(string id, Vector2[] ring, float share)
    {
        float left = ring.Min(p => p.X) - 15, right = ring.Max(p => p.X) + 15;
        float z = ring.Min(p => p.Y) + (ring.Max(p => p.Y) - ring.Min(p => p.Y)) * share;
        return new RoadEdit { Id = id, Kind = RoadKind.Street, Points = [[left, z], [right, z]] };
    }

    [Fact]
    public void What_is_done_to_one_part_stays_with_that_part()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = 1, Agriculture = Agriculture.Viel });
        var home = Path.Combine(Path.GetTempPath(), "pdastudio-cut-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new Session(home);
            session.CreateGenerated(plan, "agrar", "Schnitt");
            session.Analyze();
            List<AreaInfo> Fields() => [.. session.Areas().Where(a => a.Kind == AreaItemKind.Field)];

            string? main = null;
            Vector2[] ring = [];
            foreach (var field in plan.Fields.Select((f, i) => (f, i)).OrderByDescending(x => x.f.Area).Take(20))
            {
                try { session.SetRoad(Across("t", field.f.Outline, 0.5f)); }
                catch (RoadProblem) { continue; }
                if (Fields().Any(a => a.Key.StartsWith($"c{field.f.Number}_"))) { (main, ring) = ($"p{field.i}", field.f.Outline); break; }
                session.RemoveRoad("t");
            }
            Assert.NotNull(main);
            var number = plan.Fields[int.Parse(main[1..])].Number;
            var piece = Fields().Where(a => a.Key.StartsWith($"c{number}_")).MaxBy(a => a.Size)!;

            // a field drawn now does not move the numbers of the parts
            var numbers = session.Plan!.Fields.Select(f => f.Number).ToList();
            var drawn = session.AddArea(AreaItemKind.Field, [new(-20, -20), new(20, -20), new(20, 20), new(-20, 20)]);
            var after = session.Plan!.Fields.Select(f => f.Number).ToList();
            Assert.Equal(numbers, after.Where(numbers.Contains));
            Assert.Equal(numbers.Count + 1, after.Distinct().Count());
            session.ChangeArea(drawn, e => e.Removed = true);

            // the large part removed, the other one stays, also when the road is moved
            session.ChangeArea(main, e => e.Removed = true);
            Assert.DoesNotContain(Fields(), a => a.Key == main);
            Assert.Contains(Fields(), a => a.Key == piece.Key);
            session.SetRoad(Across("t", ring, 0.52f));
            Assert.Contains(Fields(), a => a.Key == piece.Key);
            Assert.DoesNotContain(Fields(), a => a.Key == main);

            // a second road through what is left cuts that too
            var rest = Fields().Single(a => a.Key == piece.Key);
            session.SetRoad(Across("u", rest.Line, 0.5f));
            var second = session.Plan!.Roads.Last(r => Math.Abs(r.Points[0].Y - Across("u", rest.Line, 0.5f).Points[0][1]) < 1);
            Assert.All(Fields().Where(a => a.Key.StartsWith($"c{number}_")), a =>
                Assert.All(a.Line, p => Assert.True(Gap(p, second) >= second.Width / 2, $"{a.Key} reaches onto the second road")));

            // a removed part stays removed when another road comes
            session.ChangeArea(piece.Key, e => e.Removed = true);
            var without = Fields().Select(a => a.Key).ToList();
            session.SetRoad(Across("v", ring, 0.3f));
            Assert.DoesNotContain(Fields(), a => a.Key == piece.Key);
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
    }

    [Fact]
    public void The_parts_of_a_drawn_field_stay_when_the_large_one_is_changed_or_removed()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = 1, Blank = true });
        var home = Path.Combine(Path.GetTempPath(), "pdastudio-cut-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new Session(home);
            session.CreateGenerated(plan, "agrar", "Gezeichnet");
            session.Analyze();
            List<AreaInfo> Fields() => [.. session.Areas().Where(a => a.Kind == AreaItemKind.Field)];

            var key = session.AddArea(AreaItemKind.Field, [new(-200, -100), new(200, -100), new(200, 150), new(-200, 150)]);
            session.SetRoad(new RoadEdit { Id = "t", Kind = RoadKind.Street, Points = [[-230, -20], [230, -20]] });
            var part = Fields().Single(a => a.Key != key);
            var large = Fields().Single(a => a.Key == key);
            Assert.True(large.Size > part.Size);

            // the large part moved, then given new corners: the other one is untouched
            session.ChangeArea(key, e => e.Dx += 25);
            Assert.Equal(large.Line.Average(p => p.X) + 25, Fields().Single(a => a.Key == key).Line.Average(p => p.X), 8f);
            Assert.Equal(part.Line, Fields().Single(a => a.Key == part.Key).Line);
            session.ChangeArea(key, e => { e.Points = [[-150, 20], [150, 20], [150, 140], [-150, 140]]; (e.Dx, e.Dz, e.Scale) = (0, 0, 1); });
            Assert.Equal(150 - -150, Fields().Single(a => a.Key == key).Line.Max(p => p.X) - Fields().Single(a => a.Key == key).Line.Min(p => p.X), 8f);
            Assert.Equal(part.Line, Fields().Single(a => a.Key == part.Key).Line);

            // removed: the other one stays, also after the project is opened again, and its number is not given away
            session.ChangeArea(key, e => e.Removed = true);
            Assert.Equal(part.Key, Fields().Single().Key);
            var number = session.Plan!.Fields.Single().Number;
            var again = new Session(home);
            again.OpenProject(session.ProjectPath!);
            again.Analyze();
            Assert.Equal(part.Key, again.Areas().Single(a => a.Kind == AreaItemKind.Field).Key);
            session.AddArea(AreaItemKind.Field, [new(-300, 250), new(-200, 250), new(-200, 330), new(-300, 330)]);
            Assert.Equal(session.Plan!.Fields.Count, session.Plan.Fields.Select(f => f.Number).Distinct().Count());
            Assert.Contains(session.Plan.Fields, f => f.Number == number);
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
    }
}
