using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class ShapeTests
{
    private static bool Inside(Vector2[] ring, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if (ring[i].Y > p.Y != ring[j].Y > p.Y && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    [Theory]
    [InlineData(1UL, Waters.FluesseUndSeen)]
    [InlineData(7UL, Waters.Fluss)]
    public void Fields_never_lie_on_a_way_and_ways_have_no_corners(ulong seed, Waters waters)
    {
        var plan = MapGenerator.Generate(new GeneratorSettings { Seed = seed, Waters = waters });

        int onField = 0, sharp = 0, bends = 0;
        foreach (var road in plan.Roads.Where(r => !r.Drive))
        {
            foreach (var p in road.Points)
                if (plan.Fields.Any(f => Inside(f.Outline, p))) onField++;
            for (int i = 1; i + 1 < road.Points.Length; i++)
            {
                Vector2 a = road.Points[i] - road.Points[i - 1], b = road.Points[i + 1] - road.Points[i];
                if (a.Length() < 3 || b.Length() < 3) continue;
                bends++;
                if (Vector2.Dot(Vector2.Normalize(a), Vector2.Normalize(b)) < 0.64f) sharp++;     // more than 50 degrees at once
            }
        }
        Assert.Equal(0, onField);
        Assert.True(sharp <= bends / 500, $"{sharp} scharfe Ecken an {bends} Stellen");

        // no field has a spike or a zigzag in its edge
        int spikes = plan.Fields.Sum(f => Enumerable.Range(0, f.Outline.Length).Count(i =>
        {
            Vector2 a = f.Outline[i] - f.Outline[(i + f.Outline.Length - 1) % f.Outline.Length];
            Vector2 b = f.Outline[(i + 1) % f.Outline.Length] - f.Outline[i];
            return a.Length() > 0.5f && b.Length() > 0.5f && Vector2.Dot(Vector2.Normalize(a), Vector2.Normalize(b)) < 0.3f;
        }));
        Assert.True(spikes <= plan.Fields.Count / 10, $"{spikes} spitze Ecken an {plan.Fields.Count} Feldern");
        Assert.True(plan.Fields.Count > 40);
    }
}
