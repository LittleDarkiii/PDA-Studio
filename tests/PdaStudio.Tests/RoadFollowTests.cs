using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class RoadFollowTests
{
    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 7 }));

    /// <summary>A flat empty map with a street along x, houses on both sides and a field behind them.</summary>
    private static WorldPlan Land()
    {
        var plan = Sample.Value;
        var heights = new Grid(plan.Heights.N, plan.Heights.Size);
        Array.Fill(heights.H, 30f);
        Vector2[] street = [.. Enumerable.Range(0, 81).Select(i => new Vector2(-400 + i * 10, 0))];
        var road = new Road(RoadKind.Street, street) { Heights = [.. Enumerable.Repeat(30f, street.Length)] };
        return new WorldPlan
        {
            Settings = plan.Settings, Heights = heights, Rivers = [], Lakes = [], LakeOf = new int[plan.LakeOf.Length], LakeGrid = plan.LakeGrid,
            Villages = [], Roads = [road], Bridges = [], Sites = [], Woods = [],
            Houses = [new(new(0, 14), Vector2.UnitX, 10, 8, 6), new(new(0, -14), Vector2.UnitX, 10, 8, 6), new(new(-350, 14), Vector2.UnitX, 10, 8, 6),
                      new(new(0, 200), Vector2.UnitX, 10, 8, 6)],
            Trees = [new(20, 25)],
            Fields = [new(1, [new(-200, 30), new(200, 30), new(200, 250), new(-200, 250)], new(0, 140), 88000)],
        };
    }

    private static RoadEdit Bent(float by) => new()
    {
        Id = "g0", Points = [[-400, 0], [-200, 0], [-100, by / 2], [0, by], [100, by / 2], [200, 0], [400, 0]],
    };

    [Fact]
    public void Houses_trees_and_field_edges_go_with_a_road_that_is_moved()
    {
        var moved = new Dictionary<House, House>(ReferenceEqualityComparer.Instance);
        var land = Land();
        var (plan, _) = RoadDesigner.Build(land, [Bent(40)], moved);

        Assert.Equal(4, plan.Houses.Count);
        // both sides keep their distance from the street
        Assert.InRange(plan.Houses[0].Centre.Y, 50, 58);
        Assert.InRange(plan.Houses[1].Centre.Y, 22, 30);
        Assert.Equal(land.Houses[2], plan.Houses[2]);                      // where the road has not moved
        Assert.Equal(land.Houses[3], plan.Houses[3]);                      // far from the road
        Assert.Equal(2, moved.Count);
        Assert.InRange(Assert.Single(plan.Trees).Y, 55, 68);

        var field = Assert.Single(plan.Fields);
        Assert.All(field.Outline, p => Assert.True(p.Y > 29));
        // the edge along the street has bent with it, the far edge has not
        Assert.InRange(field.Outline.Where(p => Math.Abs(p.X) < 10 && p.Y < 150).Min(p => p.Y), 60, 75);
        Assert.Equal(250, field.Outline.Max(p => p.Y));
        Assert.True(field.Area < 88000);
        Assert.Equal(new Vector2(0, 140), field.Label);
    }

    [Fact]
    public void A_road_drawn_over_itself_or_removed_moves_nothing()
    {
        var land = Land();
        var same = RoadDesigner.Apply(land, [Bent(0)]);
        Assert.Equal(land.Houses, same.Houses);
        Assert.Equal(land.Fields, same.Fields);
        var gone = RoadDesigner.Apply(land, [new RoadEdit { Id = "g0", Removed = true }]);
        Assert.Equal(land.Houses, gone.Houses);
        Assert.Equal(land.Fields, gone.Fields);
    }
}
