namespace PdaStudio.Generator;

/// <summary>
/// xoshiro256** seeded through splitmix64. Every stage gets its own stream from the map seed and its name, so that
/// changing one stage never shifts the random numbers of another. The same result on every computer.
/// </summary>
public sealed class Rng
{
    private ulong _a, _b, _c, _d;

    public Rng(ulong seed, string stage)
    {
        ulong x = seed ^ 0xCBF29CE484222325UL;
        foreach (var ch in stage) x = (x ^ ch) * 0x100000001B3UL;
        ulong Next()
        {
            ulong z = x += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        (_a, _b, _c, _d) = (Next(), Next(), Next(), Next());
    }

    public ulong NextULong()
    {
        ulong result = System.Numerics.BitOperations.RotateLeft(_b * 5, 7) * 9, t = _b << 17;
        _c ^= _a; _d ^= _b; _b ^= _c; _a ^= _d; _c ^= t;
        _d = System.Numerics.BitOperations.RotateLeft(_d, 45);
        return result;
    }

    public float Value() => (NextULong() >> 40) / (float)(1 << 24);
    public float Range(float from, float to) => from + (to - from) * Value();
    public int Below(int n) => (int)(NextULong() % (ulong)n);
}

/// <summary>2D simplex noise, about -1..1.</summary>
public sealed class Noise
{
    private readonly byte[] _perm = new byte[512];

    public Noise(Rng rng)
    {
        var p = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        for (int i = 255; i > 0; i--)
        {
            int j = rng.Below(i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }
        for (int i = 0; i < 512; i++) _perm[i] = p[i & 255];
    }

    public float At(float x, float y)
    {
        const float f = 0.3660254f, g = 0.21132487f;
        float s = (x + y) * f;
        int i = (int)MathF.Floor(x + s), j = (int)MathF.Floor(y + s);
        float t = (i + j) * g, x0 = x - (i - t), y0 = y - (j - t);
        int i1 = x0 > y0 ? 1 : 0, j1 = 1 - i1;
        float Corner(float dx, float dy, int hash)
        {
            float k = 0.5f - dx * dx - dy * dy;
            if (k <= 0) return 0;
            float gx = (hash & 1) == 0 ? 1 : -1, gy = (hash & 2) == 0 ? 1 : -1;
            float dot = (hash & 4) == 0 ? gx * dx + gy * dy * 0.4f : gx * dx * 0.4f + gy * dy;
            return k * k * k * k * dot;
        }
        int ii = i & 255, jj = j & 255;
        return 70 * (Corner(x0, y0, _perm[ii + _perm[jj]])
                     + Corner(x0 - i1 + g, y0 - j1 + g, _perm[ii + i1 + _perm[jj + j1]])
                     + Corner(x0 - 1 + 2 * g, y0 - 1 + 2 * g, _perm[ii + 1 + _perm[jj + 1]]));
    }
}
