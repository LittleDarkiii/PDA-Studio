using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class RoadSnapTests
{
    private static float Curve(float x) => 8 * MathF.Sin(x / 60);

    // a level carriageway 7 m wide along a curve, a ditch on each side, gently rolling land
    private static float WithRoad(Vector2 p)
    {
        float d = MathF.Abs(p.Y - Curve(p.X));
        return 20 + 0.01f * p.X - (d > 3.5f && d < 7 ? 0.8f * MathF.Sin((d - 3.5f) / 3.5f * MathF.PI) : 0);
    }

    private static Vector2[] Traced(Func<float, float> off) =>
        [.. Enumerable.Range(0, 76).Select(i => i * 4f - 150).Select(x => new Vector2(x, Curve(x) + off(x)))];

    [Fact]
    public void LineBesideTheRoadIsMovedOntoIt()
    {
        var traced = Traced(x => 4 + 2 * MathF.Sin(x / 45));
        var moved = RoadSnap.Apply([new RoadSnap.Line(traced, 6, 0)], WithRoad, [])[0];
        var off = moved.Skip(3).SkipLast(3).Select(p => MathF.Abs(p.Y - Curve(p.X))).ToList();
        Assert.True(off.Average() < 0.8f && off.Max() < 1.8f, $"average {off.Average():0.00}, most {off.Max():0.00}");
    }

    [Fact]
    public void OnFlatLandTheLineStays()
    {
        var traced = Traced(_ => 0);
        var moved = RoadSnap.Apply([new RoadSnap.Line(traced, 6, 0)], p => 20 + 0.02f * p.X, [])[0];
        Assert.All(moved.Zip(traced), pair => Assert.True(Vector2.Distance(pair.First, pair.Second) < 0.3f));
    }

    [Fact]
    public void ASingleDitchDoesNotCatchTheLine()
    {
        var traced = Traced(_ => 0);
        float Ditch(Vector2 p) { float d = MathF.Abs(p.Y - Curve(p.X) - 6); return 20 - (d < 2 ? 0.8f * (2 - d) / 2 : 0); }
        var moved = RoadSnap.Apply([new RoadSnap.Line(traced, 6, 0)], Ditch, [])[0];
        Assert.All(moved.Zip(traced), pair => Assert.True(Vector2.Distance(pair.First, pair.Second) < 1.2f));
    }

    [Fact]
    public void JunctionsStayJoined()
    {
        var main = Traced(_ => 5);
        var side = Enumerable.Range(0, 15).Select(i => main[30] + new Vector2(0, i * 4)).ToArray();
        var moved = RoadSnap.Apply([new RoadSnap.Line(main, 6, 0), new RoadSnap.Line(side, 4, 2)], WithRoad, []);
        Assert.True(Vector2.Distance(moved[0][30], moved[1][0]) < 0.01f);
        Assert.True(Vector2.Distance(moved[1][^1], side[^1]) < 1);        // the far end is where it was
    }
}
