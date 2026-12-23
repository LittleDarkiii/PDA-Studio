using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>A square raster of heights. Point (x, z) in cells lies at ((x, z) * Cell - Size / 2) metres.</summary>
public sealed class Grid
{
    public readonly int N;
    public readonly float Cell, Size;
    public readonly float[] H;

    public Grid(int n, float size)
    {
        (N, Size, Cell) = (n, size, size / (n - 1));
        H = new float[n * n];
    }

    public float this[int x, int z] { get => H[z * N + x]; set => H[z * N + x] = value; }

    public Vector2 WorldOf(int x, int z) => new(x * Cell - Size / 2, z * Cell - Size / 2);

    public float At(Vector2 world)
    {
        float fx = Math.Clamp((world.X + Size / 2) / Cell, 0, N - 1), fz = Math.Clamp((world.Y + Size / 2) / Cell, 0, N - 1);
        int x0 = Math.Min((int)fx, N - 2), z0 = Math.Min((int)fz, N - 2);
        float tx = fx - x0, tz = fz - z0;
        float a = this[x0, z0] + (this[x0 + 1, z0] - this[x0, z0]) * tx, b = this[x0, z0 + 1] + (this[x0 + 1, z0 + 1] - this[x0, z0 + 1]) * tx;
        return a + (b - a) * tz;
    }

    /// <summary>A finer grid with smooth (cubic) transitions.</summary>
    public Grid Refine(int n)
    {
        var fine = new Grid(n, Size);
        static float Cubic(float a, float b, float c, float d, float t) =>
            b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
        Parallel.For(0, n, z =>
        {
            float fz = z * (N - 1f) / (n - 1);
            int z0 = Math.Min((int)fz, N - 2);
            var row = new float[4];
            for (int x = 0; x < n; x++)
            {
                float fx = x * (N - 1f) / (n - 1);
                int x0 = Math.Min((int)fx, N - 2);
                for (int k = 0; k < 4; k++)
                {
                    int zz = Math.Clamp(z0 + k - 1, 0, N - 1);
                    row[k] = Cubic(this[Math.Max(x0 - 1, 0), zz], this[x0, zz], this[x0 + 1, zz], this[Math.Min(x0 + 2, N - 1), zz], fx - x0);
                }
                fine[x, z] = Cubic(row[0], row[1], row[2], row[3], fz - z0);
            }
        });
        return fine;
    }

    /// <summary>
    /// Lowers ground until no point lies more than <paramref name="slope"/> above a neighbour. Works outwards from
    /// the lowest points, so the result does not depend on the direction of travel and leaves no stripes.
    /// </summary>
    public void LimitSlope(float slope)
    {
        // only points with a neighbour far above them can start anything
        var queue = new PriorityQueue<int, float>();
        float straight = slope * Cell;
        for (int z = 0; z < N; z++)
        for (int x = 0; x < N; x++)
        {
            float most = H[z * N + x] + straight;
            if (x > 0 && H[z * N + x - 1] > most || x + 1 < N && H[z * N + x + 1] > most ||
                z > 0 && H[(z - 1) * N + x] > most || z + 1 < N && H[(z + 1) * N + x] > most)
                queue.Enqueue(z * N + x, H[z * N + x]);
        }
        while (queue.TryDequeue(out int c, out float height))
        {
            if (height > H[c]) continue;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = c % N + dx, z = c / N + dz;
                if ((dx | dz) == 0 || x < 0 || z < 0 || x >= N || z >= N) continue;
                float most = H[c] + slope * Cell * (dx != 0 && dz != 0 ? 1.414f : 1);
                int i = z * N + x;
                if (H[i] <= most) continue;
                H[i] = most;
                queue.Enqueue(i, most);
            }
        }
    }

    /// <summary>
    /// Cuts out from the given points: nothing around them lies higher than their height plus <paramref name="slope"/>
    /// times the distance. Broad and continuous, never a step.
    /// </summary>
    public void SlopeDownTo(IEnumerable<(int Cell, float Height)> points, float slope)
    {
        var queue = new PriorityQueue<int, float>();
        foreach (var (cell, height) in points)
            if (height < H[cell]) { H[cell] = height; queue.Enqueue(cell, height); }
        while (queue.TryDequeue(out int c, out float at))
        {
            if (at > H[c]) continue;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = c % N + dx, z = c / N + dz;
                if ((dx | dz) == 0 || x < 0 || z < 0 || x >= N || z >= N) continue;
                float most = H[c] + slope * Cell * (dx != 0 && dz != 0 ? 1.414f : 1);
                int i = z * N + x;
                if (H[i] <= most) continue;
                H[i] = most;
                queue.Enqueue(i, most);
            }
        }
    }

    public void Blur(int rounds)
    {
        var from = new float[H.Length];
        for (int round = 0; round < rounds; round++)
        {
            H.CopyTo(from, 0);
            Parallel.For(0, N, z =>
            {
                for (int x = 0; x < N; x++)
                {
                    float sum = 0;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                        sum += from[Math.Clamp(z + dz, 0, N - 1) * N + Math.Clamp(x + dx, 0, N - 1)] * (2 - Math.Abs(dx)) * (2 - Math.Abs(dz));
                    H[z * N + x] = sum / 16;
                }
            });
        }
    }

    /// <summary>The slope below which <paramref name="share"/> of the ground lies.</summary>
    public float SlopeAt(float share)
    {
        var slopes = new float[(N - 1) * (N - 1)];
        for (int z = 0; z + 1 < N; z++)
        for (int x = 0; x + 1 < N; x++)
            slopes[z * (N - 1) + x] = new System.Numerics.Vector2(this[x + 1, z] - this[x, z], this[x, z + 1] - this[x, z]).Length() / Cell;
        Array.Sort(slopes);
        return slopes[(int)(share * (slopes.Length - 1))];
    }

}
