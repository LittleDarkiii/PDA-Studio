using System.Numerics;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class RoadTests
{
    private static readonly WorldPlan Plan = MapGenerator.Generate(new GeneratorSettings { Seed = 5, Size = 2048 });

    private static RoadEdit Edit(IEnumerable<Vector2> points, RoadKind kind = RoadKind.Street, float radius = 0) =>
        new() { Kind = kind, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };

    /// <summary>A street branching off a road of the map, wherever the ground allows one.</summary>
    private static RoadEdit Branch()
    {
        foreach (var road in Plan.Roads.Where(r => r.Kind != RoadKind.Track && r.Points.Length > 12))
            foreach (int i in new[] { road.Points.Length / 2, road.Points.Length / 3 })
            {
                var from = road.Points[i];
                var along = Vector2.Normalize(road.Points[i + 1] - road.Points[i - 1]);
                foreach (var way in new[] { new Vector2(-along.Y, along.X), new Vector2(along.Y, -along.X) })
                {
                    var edit = Edit([from, from + way * 60, from + way * 130]);
                    try { RoadDesigner.Apply(Plan, [edit]); return edit; }
                    catch (InvalidOperationException) { }
                }
            }
        throw new InvalidOperationException("Keine Stelle gefunden.");
    }

    [Fact]
    public void A_new_road_moves_the_ground_to_it_and_leaves_the_stored_map_alone()
    {
        var before = (float[])Plan.Heights.H.Clone();
        var edit = Branch();
        var built = RoadDesigner.Apply(Plan, [edit]);

        Assert.Equal(before, Plan.Heights.H);
        Assert.Equal(Plan.Roads.Count + 1, built.Roads.Count);
        var road = built.Roads[^1];
        // beyond the junction the ground is level across the carriageway and at the road's height
        for (int i = 3; i + 1 < road.Points.Length; i++)
        {
            var side = Vector2.Normalize(road.Points[i + 1] - road.Points[i - 1]);
            side = new Vector2(-side.Y, side.X) * (road.Width / 2 - 1);
            Assert.InRange(built.Heights.At(road.Points[i] + side) - built.Heights.At(road.Points[i] - side), -0.3f, 0.3f);
            Assert.InRange(built.Heights.At(road.Points[i]) - road.Heights[i], -0.3f, 0.3f);
        }
        // the same edits give the same map
        Assert.Equal(built.Heights.H, RoadDesigner.Apply(Plan, [edit]).Heights.H);
        Assert.DoesNotContain(built.Trees, t => Vector2.Distance(t, road.Points[^2]) < road.Width / 2);
    }

    [Fact]
    public void Removing_a_road_and_a_roundabout()
    {
        var edits = new List<RoadEdit>();
        var branch = Branch();
        RoadDesigner.Set(edits, branch);
        RoadDesigner.Remove(edits, branch.Id);
        Assert.Empty(edits);

        RoadDesigner.Remove(edits, "g0");
        Assert.Equal(Plan.Roads.Count - 1, RoadDesigner.Apply(Plan, edits).Roads.Count);
        edits.Clear();

        // a roundabout in the middle of a long road cuts it in two
        var long_ = Plan.Roads.Where(r => r.Kind == RoadKind.Main).MaxBy(r => r.Points.Length)!;
        var ring = Edit([long_.Points[long_.Points.Length / 2]], radius: 20);
        RoadDesigner.Set(edits, ring);
        var built = RoadDesigner.Apply(Plan, edits);
        var centre = long_.Points[long_.Points.Length / 2];
        Assert.DoesNotContain(built.Roads.Where(r => r.Points.Length > 0).SelectMany(r => r.Points), p => Vector2.Distance(p, centre) < 19.5f);
        Assert.True(built.Roads.Count >= Plan.Roads.Count + 2);
        var circle = built.Roads.Single(r => r.Points.All(p => Math.Abs(Vector2.Distance(p, centre) - 20) < 0.5f));
        Assert.Single(circle.Heights.Distinct());
        RoadDesigner.Remove(edits, ring.Id);
        Assert.Empty(edits);
    }

    [Fact]
    public void A_road_through_a_lake_is_refused()
    {
        if (Plan.Lakes.Count == 0) return;
        var lake = Plan.Lakes[0].Centre;
        Assert.Throws<InvalidOperationException>(() => RoadDesigner.Apply(Plan, [Edit([lake - new Vector2(30, 0), lake + new Vector2(30, 0)])]));
    }

    [Fact]
    public void In_a_project_undo_and_versions_bring_the_old_roads_back()
    {
        var home = Directory.CreateTempSubdirectory("pdastrassen").FullName;
        var session = new Session(home);
        session.CreateGenerated(Plan, "agrar", "Straßen");
        session.Analyze();
        var file = Path.ChangeExtension(session.ProjectPath!, PlanStore.Extension);
        var stored = File.ReadAllBytes(file);
        var picture = session.RenderPreview(1024);
        int count = session.Roads().Count;
        session.CreateVersion("ohne");

        session.SetRoad(Branch());
        Assert.Equal(count + 1, session.Roads().Count);
        Assert.Equal(count + 1, session.Plan!.Roads.Count);
        Assert.NotEqual(picture, session.RenderPreview(1024));
        Assert.Contains("Straßen: 1 neu", session.ChangesSince(session.Versions().Single(v => v.Info.Name == "ohne")));

        // the road is there again after opening the project anew
        var again = new Session(home);
        again.OpenProject(session.ProjectPath!);
        again.Analyze();
        Assert.Equal(count + 1, again.Roads().Count);

        session.Undo();
        Assert.Equal(picture, session.RenderPreview(1024));
        Assert.Equal(count, session.Roads().Count);
        Assert.Equal(stored, File.ReadAllBytes(file));
    }
}
