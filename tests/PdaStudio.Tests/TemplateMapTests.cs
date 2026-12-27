using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class TemplateMapTests
{
    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 7, Landscape = Landscape.Flachland, Blank = true }));

    [Fact]
    public void A_template_is_only_ground()
    {
        var plan = Sample.Value;
        Assert.Empty(plan.Roads);
        Assert.Empty(plan.Houses);
        Assert.Empty(plan.Fields);
        Assert.Empty(plan.Trees);
        Assert.Empty(plan.Rivers);
        Assert.Empty(plan.Lakes);
        Assert.Empty(plan.Sites);
        Assert.Equal(2049, plan.Heights.N);
    }

    private static AreaEdit Drawn(AreaItemKind kind, params (float X, float Z)[] points) =>
        new() { Add = kind, Points = [.. points.Select(p => new[] { p.X, p.Z })], Number = 1 };

    [Fact]
    public void What_the_user_draws_is_built_and_can_be_exported()
    {
        var edits = new Dictionary<string, AreaEdit>
        {
            ["n1"] = Drawn(AreaItemKind.House, (0, 10)),
            ["n2"] = Drawn(AreaItemKind.Field, (-300, 100), (-100, 100), (-100, 300), (-300, 300)),
            ["n3"] = Drawn(AreaItemKind.Wood, (100, 100), (300, 100), (300, 300), (100, 300)),
            ["n4"] = Drawn(AreaItemKind.Lake, (-300, -300), (-200, -300), (-200, -200), (-300, -200)),
            ["n5"] = Drawn(AreaItemKind.River, (400, -500), (420, 0), (400, 500)),
        };
        var (land, items) = AreaDesigner.Build(Sample.Value, edits);
        Assert.Single(land.Houses);
        Assert.Single(land.Rivers);
        Assert.InRange(Assert.Single(land.Lakes).Area, 7000, 13000);
        Assert.InRange(Assert.Single(land.Fields).Area, 39000, 41000);
        Assert.NotEmpty(land.Trees);
        Assert.Equal(["n1", "n2", "n3", "n4", "n5"], items.Select(i => i.Key).Order());

        // a road drawn next to the house and through the river: the house stays, a bridge comes
        var road = new RoadEdit { Id = "a", Points = [[-500, 0], [0, 0], [600, 0]] };
        var own = land.Houses.ToDictionary(h => h, _ => 0, (IEqualityComparer<House>)ReferenceEqualityComparer.Instance);
        var (plan, _) = RoadDesigner.Build(land, [road], null, own);
        Assert.Single(plan.Houses);
        Assert.NotEmpty(plan.Bridges);

        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            PdaStudio.Render.GeneratedMap.Write(plan, folder, PdaStudio.Render.GeneratedMap.Picture(plan, "agrar"));
            Assert.NotEmpty(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
            var bare = Path.Combine(folder, "leer");
            PdaStudio.Render.GeneratedMap.Write(Sample.Value, bare, PdaStudio.Render.GeneratedMap.Picture(Sample.Value, "agrar"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
