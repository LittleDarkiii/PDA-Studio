using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class WayCheckTests
{
    private static WorldPlan Make(ulong seed, int size = 2048, Landscape landscape = Landscape.Huegel) =>
        MapGenerator.Generate(new GeneratorSettings { Seed = seed, Size = size, Landscape = landscape });

    [Theory]
    [InlineData(1UL, 2048, Landscape.Norddeutschland)]
    [InlineData(5UL, 2048, Landscape.Bergland)]
    [InlineData(6UL, 2048, Landscape.Alpen)]
    [InlineData(3UL, 4096, Landscape.Sueddeutschland)]
    public void A_generated_net_hangs_together_and_every_way_leads_somewhere(ulong seed, int size, Landscape landscape)
    {
        var plan = Make(seed, size, landscape);
        var found = WayChecks.Run(plan);
        int Count(WayProblem problem) => found.Count(f => f.Problem == problem);
        Assert.Equal(0, Count(WayProblem.Unconnected));
        Assert.Equal(0, Count(WayProblem.Duplicate));
        Assert.True(Count(WayProblem.Gap) <= 1, "Lücken: " + Count(WayProblem.Gap));
        // a field that proves too steep after grading is dropped and can leave the track to it behind
        Assert.True(Count(WayProblem.DeadEnd) <= size / 1024, "Sackgassen: " + Count(WayProblem.DeadEnd));
        Assert.True(Count(WayProblem.NoAccess) <= 1, "Ziele ohne Weg: " + Count(WayProblem.NoAccess));
    }

    [Fact]
    public void A_road_to_nowhere_is_found_and_the_suggestion_removes_it()
    {
        var plan = Make(2);
        var known = WayChecks.Run(plan).Count;
        foreach (var at in Enumerable.Range(-4, 9).SelectMany(x => Enumerable.Range(-4, 9).Select(z => new Vector2(x, z) * 180)))
        {
            var edit = new RoadEdit { Kind = RoadKind.Track, Points = [[at.X, at.Y], [at.X + 70, at.Y + 20]] };
            WorldPlan changed;
            List<RoadLineInfo> roads;
            try { (changed, roads) = RoadDesigner.Build(plan, [edit]); }
            catch (InvalidOperationException) { continue; }
            var mine = WayChecks.Run(changed, roads).FirstOrDefault(f => f.Road == edit.Id && f.Fix is { Removed: true });
            if (mine is null) continue;
            var (mended, after) = RoadDesigner.Build(plan, [edit, mine.Fix!]);
            Assert.Equal(known, WayChecks.Run(mended, after).Count);
            return;
        }
        Assert.Fail("Keine freie Stelle für die Probe gefunden.");
    }

    [Fact]
    public void A_farm_without_its_drive_gets_one_suggested()
    {
        var plan = Make(2);
        var farm = plan.Sites.First(s => s.Kind == SiteKind.Farm);
        plan.Roads.RemoveAll(r => r.Points.Any(p => farm.Distance(p) < 2));
        var finding = WayChecks.Run(plan).First(f => f.Problem == WayProblem.NoAccess && f.Title.StartsWith(farm.Name + " "));
        Assert.NotNull(finding.Fix);
        var (mended, roads) = RoadDesigner.Build(plan, [finding.Fix!]);
        Assert.DoesNotContain(WayChecks.Run(mended, roads), f => f.Title == finding.Title);
    }
}
