using System.Numerics;
using PdaStudio.Core;

namespace PdaStudio.Analysis;

/// <param name="Distance">Metres from the start of the line.</param>
public sealed record ProfilePoint(float Distance, Vector2 Position, float Height);

/// <param name="Steepest">The largest rise or fall over a stretch of about ten metres, in percent.</param>
public sealed record Profile(IReadOnlyList<ProfilePoint> Points, float Length, float Lowest, float Highest, float Up, float Down, float Steepest);

/// <summary>Figures taken from a height model. World coordinates: origin in the centre, x east, z (here Y) south.</summary>
public static class TerrainAnalysis
{
    /// <summary>Distance between two values of the height model.</summary>
    public static float Spacing(Terrain t) => t.Size / (t.Width - 1);

    /// <summary>The slope at a point in percent (metres of rise on 100 metres), measured over <paramref name="step"/> to each side.</summary>
    public static float Slope(Terrain t, float x, float z, float step)
    {
        float half = t.Size / 2;
        float x0 = Math.Max(x - step, -half), x1 = Math.Min(x + step, half), z0 = Math.Max(z - step, -half), z1 = Math.Min(z + step, half);
        float dx = (t.At(x1, z) - t.At(x0, z)) / (x1 - x0), dz = (t.At(x, z1) - t.At(x, z0)) / (z1 - z0);
        return MathF.Sqrt(dx * dx + dz * dz) * 100;
    }

    /// <summary>The lowest and the highest spot of the height model.</summary>
    public static (Vector2 Position, float Height) Extreme(Terrain t, bool highest)
    {
        int best = 0;
        for (int i = 1; i < t.Heights.Length; i++)
            if (highest ? t.Heights[i] > t.Heights[best] : t.Heights[i] < t.Heights[best]) best = i;
        return (new Vector2(best % t.Width * t.Size / (t.Width - 1) - t.Size / 2, best / t.Width * t.Size / (t.Height - 1) - t.Size / 2), t.Heights[best]);
    }

    /// <summary>The heights along a straight line.</summary>
    public static Profile Along(Terrain t, Vector2 from, Vector2 to)
    {
        float length = Vector2.Distance(from, to);
        int steps = Math.Clamp((int)(length / Spacing(t)), 1, 600);
        var points = new ProfilePoint[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            var p = Vector2.Lerp(from, to, i / (float)steps);
            points[i] = new ProfilePoint(length * i / steps, p, t.At(p.X, p.Y));
        }
        float up = 0, down = 0, steepest = 0;
        for (int i = 1; i <= steps; i++)
        {
            float rise = points[i].Height - points[i - 1].Height;
            if (rise > 0) up += rise;
            else down -= rise;
        }
        // over ten metres, so that a single step of the height model does not count as a cliff
        int span = Math.Clamp((int)MathF.Round(10 / Math.Max(length / steps, 0.001f)), 1, steps);
        for (int i = span; i <= steps; i++)
        {
            float run = points[i].Distance - points[i - span].Distance;
            if (run > 0) steepest = Math.Max(steepest, Math.Abs(points[i].Height - points[i - span].Height) / run * 100);
        }
        return new Profile(points, length, points.Min(p => p.Height), points.Max(p => p.Height), up, down, steepest);
    }

    /// <summary>A round step for contour lines that gives at most twenty of them.</summary>
    public static float ContourStep(float range)
    {
        foreach (float step in new[] { 0.5f, 1, 2, 5, 10, 20, 50, 100 })
            if (range / step <= 20) return step;
        return 200;
    }
}
