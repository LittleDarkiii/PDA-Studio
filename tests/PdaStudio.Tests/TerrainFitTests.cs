using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class TerrainFitTests
{
    // hills without any repetition within the map
    private static float Land(Vector2 p) =>
        40 + 12 * MathF.Sin(p.X / 310 + 0.4f) * MathF.Cos(p.Y / 270) + 7 * MathF.Sin((p.X + 2 * p.Y) / 530) + 4 * MathF.Cos((2 * p.X - p.Y) / 190);

    private static Terrain Ground(Func<Vector2, float> at)
    {
        const int n = 513;
        var heights = new float[n * n];
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
            heights[z * n + x] = at(new Vector2(x, z) * 4 - new Vector2(1024));
        return new Terrain { Width = n, Height = n, Heights = heights, Size = 2048 };
    }

    [Fact]
    public void FindsTurnShiftAndLaysRoadsThere()
    {
        var made = new TerrainFit.Fit(2.4f, new Vector2(-160, 30), 0);
        var theirs = Ground(p => 1.27f * Land(made.ToOurs(p)) + 30);
        var found = TerrainFit.Find(Ground(Land), theirs);

        Assert.InRange(found.Degrees, 2.25f, 2.55f);
        Assert.True(Vector2.Distance(found.Shift, made.Shift) < 3, found.Shift.ToString());
        Assert.True(found.Correlation > 0.999f);

        var road = new Road(RoadKind.Street, [new Vector2(0, 0), new Vector2(100, 0), new Vector2(5000, 0)]);
        var moved = TerrainFit.Apply(new I3dAssets.Network([road], [], Ground(Land)), found, theirs);
        var only = Assert.Single(moved.Roads);                       // the point outside their map is gone
        Assert.Equal(2, only.Points.Length);
        Assert.True(Vector2.Distance(made.ToOurs(only.Points[1]), new Vector2(100, 0)) < 4);
    }

    [Fact]
    public void AnotherLandscapeDoesNotPass()
    {
        var other = Ground(p => 40 + 9 * MathF.Sin(p.X / 140) * MathF.Sin(p.Y / 170));
        Assert.True(TerrainFit.Find(Ground(Land), other).Correlation < TerrainFit.Enough);
    }
}
