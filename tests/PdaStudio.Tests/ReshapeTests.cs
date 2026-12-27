using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class ReshapeTests
{
    private static List<float[]> Points(IEnumerable<Vector2> line) => [.. line.Select(p => new[] { p.X, p.Y })];

    [Fact]
    public void The_shapes_of_a_generated_map_can_be_changed()
    {
        var map = MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 7, Waters = Waters.FluesseUndSeen });
        var (_, items) = AreaDesigner.Build(map, new Dictionary<string, AreaEdit>());
        var field = items.First(i => i.Kind == AreaItemKind.Field);
        var wood = items.First(i => i.Kind == AreaItemKind.Wood);
        var river = items.First(i => i.Kind == AreaItemKind.River);
        var lake = items.First(i => i.Kind == AreaItemKind.Lake);

        // each a little smaller or shorter than before
        static List<float[]> Smaller(AreaInfo a) => Points(RoadDesigner.Controls(a.Line, 4).Select(p => a.Centre + (p - a.Centre) * 0.8f));
        var edits = new Dictionary<string, AreaEdit>
        {
            [field.Key] = new() { Points = Smaller(field) },
            [wood.Key] = new() { Points = Smaller(wood) },
            [river.Key] = new() { Points = Points(RoadDesigner.Controls(river.Line, 4).SkipLast(1)) },
            [lake.Key] = new() { Points = Smaller(lake) },
        };
        var (changed, after) = AreaDesigner.Build(map, edits);

        Assert.Equal(map.Fields.Count, changed.Fields.Count);
        Assert.True(after.Single(i => i.Key == field.Key).Size < field.Size);
        Assert.True(after.Single(i => i.Key == wood.Key).Size < MapData.AreaOf(wood.Line));
        Assert.Contains(after, i => i.Key == river.Key);
        Assert.Equal(map.Lakes.Count, changed.Lakes.Count);
        Assert.True(after.Single(i => i.Key == lake.Key).Size < lake.Size);
    }
}
