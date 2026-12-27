using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class RoadProblemTests
{
    [Fact]
    public void A_road_that_cannot_be_built_says_where()
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 7, Landscape = Landscape.Flachland, Blank = true });
        var road = new RoadEdit { Id = "a", Points = [[0, 0], [0, -900], [0, -1100]] };
        var problem = Assert.Throws<RoadProblem>(() => RoadDesigner.Apply(plan, [road]));
        Assert.All(Assert.Single(problem.Spots), p => Assert.True(p.Y < -1024));

        // a steep hill in the way: the stretch at the hill is named
        for (int z = 0; z < plan.Heights.N; z++)
        for (int x = 0; x < plan.Heights.N; x++)
        {
            float d = Vector2.Distance(plan.Heights.WorldOf(x, z), new Vector2(300, 0));
            if (d < 60) plan.Heights[x, z] += 60 * (1 - d / 60);
        }
        road.Points = [[-200, 0], [300, 0], [700, 0]];
        problem = Assert.Throws<RoadProblem>(() => RoadDesigner.Apply(plan, [road]));
        Assert.Contains("abgetragen", problem.Message);
        Assert.All(problem.Spots.SelectMany(s => s), p => Assert.InRange(p.X, 230, 370));
    }
}
