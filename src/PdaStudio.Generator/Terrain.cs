using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>The ground before any water: noise in several scales, gently warped, then worn down by rain.</summary>
internal static class TerrainStage
{
    public const float Floor = 20;     // lowest ground, leaves room for river and lake beds

    public static Grid Build(GeneratorSettings s, Profile p)
    {
        var rng = new Rng(s.Seed, "gelaende");
        var noise = new Noise(rng);
        var warp = new Noise(rng);
        float cell = Math.Max(4, s.Size / 1024f);
        var g = new Grid((int)Math.Round(s.Size / cell) + 1, s.Size);
        float ox = rng.Range(0, 100), oz = rng.Range(0, 100);

        Parallel.For(0, g.N, z =>
        {
            for (int x = 0; x < g.N; x++)
            {
                var at = g.WorldOf(x, z) / p.Hill;
                float u = at.X + ox + warp.At(at.X * 0.7f, at.Y * 0.7f) * 0.45f, v = at.Y + oz + warp.At(at.X * 0.7f + 31, at.Y * 0.7f + 17) * 0.45f;
                float sum = 0, weight = 1, total = 0, scale = 0.7f;
                for (int octave = 0; octave < 5; octave++)
                {
                    float n = noise.At(u * scale, v * scale);
                    float ridge = 1 - Math.Abs(n) * 2;
                    sum += weight * (n * (1 - p.Ridges) + ridge * p.Ridges);
                    total += weight;
                    scale *= 2.1f;
                    weight *= 0.42f + 0.08f * p.Ridges;
                }
                g[x, z] = sum / total;
            }
        });

        Normalise(g, 0, 1);
        for (int i = 0; i < g.H.Length; i++) g.H[i] = MathF.Pow(g.H[i], p.Sharpness);
        Normalise(g, Floor, Floor + p.Relief);
        Erode(g, new Rng(s.Seed, "erosion"), p.Relief);
        // rather a lower hill than one with a cut off side
        g.Blur(4);
        float steep = g.SlopeAt(0.95f);
        if (steep > p.MaxSlope * 0.8f)
        {
            float low = g.H.Min(), factor = p.MaxSlope * 0.8f / steep;
            for (int i = 0; i < g.H.Length; i++) g.H[i] = low + (g.H[i] - low) * factor;
        }
        g.LimitSlope(p.MaxSlope);
        return g;
    }

    private static void Normalise(Grid g, float low, float high)
    {
        float min = g.H.Min(), max = g.H.Max();
        for (int i = 0; i < g.H.Length; i++) g.H[i] = low + (g.H[i] - min) / Math.Max(1e-6f, max - min) * (high - low);
    }

    /// <summary>Drops of rain run downhill, take soil with them on steep parts and leave it in the flats.</summary>
    private static void Erode(Grid g, Rng rng, float relief)
    {
        int n = g.N, drops = n * n / 6;
        float strength = Math.Clamp(relief / 60, 0.25f, 1.5f);
        for (int d = 0; d < drops; d++)
        {
            float x = rng.Range(1, n - 2), z = rng.Range(1, n - 2), dx = 0, dz = 0, carried = 0, speed = 1, water = 1;
            for (int step = 0; step < 40; step++)
            {
                int ix = (int)x, iz = (int)z;
                float tx = x - ix, tz = z - iz;
                float h00 = g[ix, iz], h10 = g[ix + 1, iz], h01 = g[ix, iz + 1], h11 = g[ix + 1, iz + 1];
                float height = h00 * (1 - tx) * (1 - tz) + h10 * tx * (1 - tz) + h01 * (1 - tx) * tz + h11 * tx * tz;
                dx = dx * 0.3f - ((h10 - h00) * (1 - tz) + (h11 - h01) * tz) * 0.7f;
                dz = dz * 0.3f - ((h01 - h00) * (1 - tx) + (h11 - h10) * tx) * 0.7f;
                float length = MathF.Sqrt(dx * dx + dz * dz);
                if (length < 1e-4f) break;
                dx /= length; dz /= length;
                x += dx; z += dz;
                if (x < 1 || z < 1 || x >= n - 2 || z >= n - 2) break;

                float fall = height - g.At(new Vector2(x * g.Cell - g.Size / 2, z * g.Cell - g.Size / 2));
                float capacity = Math.Max(fall, 0.05f) * speed * water * 2.5f;
                float change = carried > capacity || fall < 0
                    ? -(fall < 0 ? Math.Min(-fall, carried) : (carried - capacity) * 0.25f)     // drop soil
                    : Math.Min((capacity - carried) * 0.2f * strength, fall);                    // take soil
                carried += change;
                g[ix, iz] -= change * (1 - tx) * (1 - tz);
                g[ix + 1, iz] -= change * tx * (1 - tz);
                g[ix, iz + 1] -= change * (1 - tx) * tz;
                g[ix + 1, iz + 1] -= change * tx * tz;
                speed = MathF.Sqrt(Math.Max(0.1f, speed * speed + fall));
                water *= 0.97f;
            }
        }
    }
}
