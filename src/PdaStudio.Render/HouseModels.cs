using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// Placeholder houses: walls and a gable roof in the size and direction of each footprint, one shape per house, so
/// that each can be replaced by a real building in the editor. All share one small picture of plain colours.
/// </summary>
public static class HouseModels
{
    public const string Texture = "haeuser_farben.png";
    private const float Overhang = 0.3f, Sunk = 0.3f;
    // the walls, then the roofs
    private static readonly uint[] Palette = [0xFFCFC8BC, 0xFF9C4A32, 0xFF7C4534, 0xFF6E6A66];

    public static byte[] Colours()
    {
        using var bitmap = new SKBitmap(64, 16);
        for (int x = 0; x < 64; x++)
            for (int y = 0; y < 16; y++) bitmap.SetPixel(x, y, new SKColor(Palette[x / 16]));
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public sealed class Model
    {
        public List<(Vector3 P, Vector2 Uv, Vector3 Normal)> Vertices { get; } = [];
        public List<int> Indices { get; } = [];

        internal void Face(int colour, Vector3 outward, params Vector3[] corners)
        {
            var normal = Vector3.Normalize(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]));
            bool turn = Vector3.Dot(normal, outward) < 0;
            if (turn) normal = -normal;
            int first = Vertices.Count;
            var uv = new Vector2((colour + 0.5f) / Palette.Length, 0.5f);
            foreach (var corner in corners) Vertices.Add((corner, uv, normal));
            for (int k = 1; k + 1 < corners.Length; k++)
                Indices.AddRange(turn ? [first, first + k + 1, first + k] : [first, first + k, first + k + 1]);
        }
    }

    public static List<Model> Build(IReadOnlyList<House> houses, Terrain terrain) => [.. houses.Select((house, number) =>
    {
        var model = new Model();
        Vector2 along = house.Along * house.Length / 2, across = new Vector2(-house.Along.Y, house.Along.X) * house.Depth / 2;
        Vector2[] corner = [house.Centre - along - across, house.Centre + along - across, house.Centre + along + across, house.Centre - along + across];
        var ground = corner.Select(c => terrain.At(c.X, c.Y)).ToList();
        float foot = ground.Min() - Sunk, floor = ground.Max();
        float eaves = floor + house.Height * 0.65f, ridge = floor + house.Height;
        static Vector3 P(Vector2 p, float y) => new(p.X, y, p.Y);
        var outward = P(across, 0);
        var lengthwise = P(along, 0);
        model.Face(0, -outward, P(corner[0], foot), P(corner[1], foot), P(corner[1], eaves), P(corner[0], eaves));
        model.Face(0, outward, P(corner[2], foot), P(corner[3], foot), P(corner[3], eaves), P(corner[2], eaves));
        model.Face(0, lengthwise, P(corner[1], foot), P(corner[2], foot), P(corner[2], eaves), P(house.Centre + along, ridge), P(corner[1], eaves));
        model.Face(0, -lengthwise, P(corner[3], foot), P(corner[0], foot), P(corner[0], eaves), P(house.Centre - along, ridge), P(corner[3], eaves));

        int roof = 1 + Math.Abs(house.Roof != 0 ? Nearest(house.Roof) - 1 : number * 7 % 3);
        float drop = (ridge - eaves) * Overhang / MathF.Max(house.Depth / 2, 0.1f);
        var reach = house.Along * (house.Length / 2 + Overhang);
        foreach (float side in new[] { -1f, 1f })
        {
            var edge = across * side * (1 + Overhang * 2 / MathF.Max(house.Depth, 0.2f));
            model.Face(roof, Vector3.UnitY, P(house.Centre - reach, ridge + 0.02f), P(house.Centre + reach, ridge + 0.02f),
                P(house.Centre + reach + edge, eaves - drop + 0.02f), P(house.Centre - reach + edge, eaves - drop + 0.02f));
        }
        return model;
    })];

    private static int Nearest(int rgb) => Enumerable.Range(1, Palette.Length - 1).MinBy(i =>
    {
        int Off(int shift) => (int)((Palette[i] >> shift) & 255) - ((rgb >> shift) & 255);
        return Off(16) * Off(16) + Off(8) * Off(8) + Off(0) * Off(0);
    });
}
