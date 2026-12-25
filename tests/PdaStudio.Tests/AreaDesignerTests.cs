using System.Numerics;
using PdaStudio.Generator;
using PdaStudio.Render;
using Xunit;

namespace PdaStudio.Tests;

public class AreaDesignerTests
{
    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(
        new GeneratorSettings { Seed = 5, Size = 1024, Waters = Waters.FluesseUndSeen }));

    private static (WorldPlan Plan, List<AreaInfo> Items) Build(params (string Key, AreaEdit Edit)[] edits) =>
        AreaDesigner.Build(Sample.Value, edits.ToDictionary(e => e.Key, e => e.Edit));

    [Fact]
    public void WithoutChangesTheMapIsItself()
    {
        var (plan, items) = Build();
        Assert.Same(Sample.Value, plan);
        Assert.Equal(plan.Houses.Count, items.Count(i => i.Kind == AreaItemKind.House));
        Assert.Equal(plan.Lakes.Count, items.Count(i => i.Kind == AreaItemKind.Lake));
    }

    [Fact]
    public void AHouseIsChangedAndRemoved()
    {
        var before = Sample.Value.Houses[0];
        var (changed, items) = Build(("h0", new AreaEdit { Length = 30, Height = 12, Turn = 90 }));
        var house = changed.Houses[0];
        Assert.Equal((30f, 12f, before.Depth), (house.Length, house.Height, house.Depth));
        Assert.Equal(-before.Along.Y, house.Along.X, 3);
        Assert.Equal(30, items.First(i => i.Key == "h0").House!.Length);

        var (without, left) = Build(("h0", new AreaEdit { Removed = true }));
        Assert.Equal(Sample.Value.Houses.Count - 1, without.Houses.Count);
        Assert.DoesNotContain(left, i => i.Key == "h0");
        Assert.Contains(left, i => i.Key == "h1");          // the others keep their keys
    }

    [Fact]
    public void ARemovedLakeLeavesGroundNotAHole()
    {
        var map = Sample.Value;
        Assert.NotEmpty(map.Lakes);
        var (plan, items) = Build(("s0", new AreaEdit { Removed = true }));
        Assert.Equal(map.Lakes.Count - 1, plan.Lakes.Count);
        Assert.DoesNotContain(items, i => i.Key == "s0");
        Assert.True(plan.Heights.At(map.Lakes[0].Centre) >= map.Lakes[0].Level);
        Assert.True(map.Heights.At(map.Lakes[0].Centre) < map.Lakes[0].Level);      // the stored map is untouched
        Assert.All(plan.LakeOf, n => Assert.InRange(n, 0, plan.Lakes.Count));
    }

    [Fact]
    public void ALakeChangesItsSize()
    {
        var map = Sample.Value;
        for (int i = 0; i < map.Lakes.Count; i++)
        {
            try
            {
                var (plan, _) = Build(($"s{i}", new AreaEdit { Scale = 0.6f }));
                Assert.InRange(plan.Lakes[i].Area, map.Lakes[i].Area * 0.2f, map.Lakes[i].Area * 0.55f);
                Assert.True(plan.Heights.At(map.Lakes[i].Centre) < plan.Lakes[i].Level);
                return;
            }
            catch (InvalidOperationException) { }       // a road or house is in the way of this one
        }
        Assert.Fail("Kein See ließ sich verkleinern.");
    }

    [Fact]
    public void AWoodTakesItsTreesAlong()
    {
        var map = Sample.Value;
        int number = map.Woods.FindIndex(w => w.Outline.Length > 2 && map.Trees.Any(t => AreaDesigner.Contains(w.Outline, t)));
        Assert.True(number >= 0);
        var wood = map.Woods[number];
        var (without, _) = Build(($"w{number}", new AreaEdit { Removed = true }));
        Assert.Equal(map.Woods.Count - 1, without.Woods.Count);
        Assert.DoesNotContain(without.Trees, t => AreaDesigner.Contains(wood.Outline, t));

        var (smaller, items) = Build(($"w{number}", new AreaEdit { Scale = 0.5f }));
        var now = items.First(i => i.Key == $"w{number}");
        Assert.InRange(now.Size, wood.Area * 0.2f, wood.Area * 0.3f);
        Assert.Contains(smaller.Trees, t => AreaDesigner.Contains(now.Line, t));
    }

    [Fact]
    public void AProjectKeepsTheChangesAndTakesThemBack()
    {
        var home = Directory.CreateTempSubdirectory("pda-areas-").FullName;
        try
        {
            var session = new Session(home);
            session.CreateGenerated(Sample.Value, "agrar", "Flächen");
            session.Analyze();
            int count = session.Plan!.Houses.Count;
            session.ChangeArea("h0", e => e.Removed = true);
            Assert.Equal(count - 1, session.Plan!.Houses.Count);
            var path = session.ProjectPath!;

            var again = new Session(home);
            again.OpenProject(path);
            again.Analyze();
            Assert.Equal(count - 1, again.Plan!.Houses.Count);

            session.Undo();
            session.PreparePreview(256);
            Assert.Equal(count, session.Plan!.Houses.Count);

            // what cannot be, changes nothing
            var error = Assert.Throws<InvalidOperationException>(() => session.ChangeArea("h0", e => e.Dx = 100000));
            Assert.Contains("außerhalb", error.Message);
            Assert.Empty(session.Project.Edits.Areas);
        }
        finally { Directory.Delete(home, true); }
    }
}
