using System.Numerics;

namespace PdaStudio.Core;

/// <summary>
/// Buildings and other solid objects seen from straight above: a height buffer over the whole map in which
/// the highest surface wins. <see cref="Shade"/> is 0 where nothing stands, otherwise the brightness of that
/// surface (1..255) under a light from the north-west.
/// </summary>
public sealed class ObjectRaster
{
    public const float MinHeight = 1.2f;        // lower things (fences, curbs, clutter) are left out
    private const float MinArea = 12f;          // square metres; smaller spots are poles, lamps, signs

    public int Cells { get; }
    public float MapSize { get; }
    public byte[] Shade { get; }
    public bool[] Bridge { get; }               // drawn as structure, not as roof
    public int[] Color { get; }                 // 0xRRGGBB of the highest surface, 0 = unknown
    private readonly float[] _height;
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(-1, 1.4f, -1));

    public ObjectRaster(float mapSize, int cells = 4096)
    {
        MapSize = mapSize;
        Cells = cells;
        Shade = new byte[cells * cells];
        _height = new float[cells * cells];
        Bridge = new bool[cells * cells];
        Color = new int[cells * cells];
    }

    public void Add(Vector3 a, Vector3 b, Vector3 c, Terrain terrain, bool bridge = false, int color = 0)
    {
        var normal = Vector3.Cross(b - a, c - a);
        float length = normal.Length();
        if (length < 1e-6f) return;
        normal /= length;
        if (normal.Y < 0) normal = -normal;

        float cell = MapSize / Cells, half = MapSize / 2;
        float det = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
        if (Math.Abs(det) < 1e-4f) return;      // walls are vertical and invisible from above

        int x0 = Math.Max(0, (int)((MathF.Min(a.X, MathF.Min(b.X, c.X)) + half) / cell));
        int x1 = Math.Min(Cells - 1, (int)((MathF.Max(a.X, MathF.Max(b.X, c.X)) + half) / cell) + 1);
        int y0 = Math.Max(0, (int)((MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) + half) / cell));
        int y1 = Math.Min(Cells - 1, (int)((MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) + half) / cell) + 1);
        byte shade = (byte)(1 + 254 * Math.Clamp(Vector3.Dot(normal, Light), 0, 1));

        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            float wx = (x + 0.5f) * cell - half, wz = (y + 0.5f) * cell - half;
            float u = ((wx - a.X) * (c.Z - a.Z) - (c.X - a.X) * (wz - a.Z)) / det;
            float v = ((b.X - a.X) * (wz - a.Z) - (wx - a.X) * (b.Z - a.Z)) / det;
            if (u < -0.001f || v < -0.001f || u + v > 1.002f) continue;
            float above = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y) - terrain.At(wx, wz);
            int i = y * Cells + x;
            if (above < MinHeight || above <= _height[i]) continue;
            _height[i] = above;
            Shade[i] = shade;
            Bridge[i] = bridge;
            Color[i] = color;
        }
    }

    /// <summary>Removes connected spots too small to be a building or vehicle. Returns the number of objects left.</summary>
    public int RemoveSpecks()
    {
        float cell = MapSize / Cells;
        int minCells = (int)MathF.Ceiling(MinArea / (cell * cell)), kept = 0;
        var seen = new bool[Shade.Length];
        var spot = new List<int>();
        for (int start = 0; start < Shade.Length; start++)
        {
            if (Shade[start] == 0 || seen[start]) continue;
            spot.Clear();
            spot.Add(start);
            seen[start] = true;
            for (int n = 0; n < spot.Count; n++)
            {
                int i = spot[n], x = i % Cells;
                Visit(x > 0 ? i - 1 : -1);
                Visit(x < Cells - 1 ? i + 1 : -1);
                Visit(i - Cells);
                Visit(i + Cells);
            }
            if (spot.Count < minCells)
                foreach (var i in spot) Shade[i] = 0;
            else kept++;
        }
        return kept;

        void Visit(int i)
        {
            if (i < 0 || i >= Shade.Length || seen[i] || Shade[i] == 0) return;
            seen[i] = true;
            spot.Add(i);
        }
    }
}
