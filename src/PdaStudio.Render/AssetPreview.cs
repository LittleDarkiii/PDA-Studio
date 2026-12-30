using PdaStudio.Text;
using System.Globalization;
using System.Numerics;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// What a network export would contain, seen from above: a picture drawn from the same shapes and places the
/// files are written from, and how much there is of each kind.
/// </summary>
public static class AssetPreview
{
    public sealed record Line(AssetKind Kind, string Name, string Amount, bool Any);

    public sealed record Result(byte[] Png, List<Line> Lines);

    public static Result Draw(I3dAssets.Network network, IReadOnlyList<AssetKind> kinds, int size = 1400)
    {
        var german = L.Culture;
        float half = network.Terrain.Size / 2;
        SKPoint At(Vector3 p) => new((p.X + half) / network.Terrain.Size * size, (p.Z + half) / network.Terrain.Size * size);

        using var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(0x23, 0x2B, 0x24));
        var lines = new List<Line>();

        void Triangles(IReadOnlyList<Vector3> points, IReadOnlyList<int> indices, SKColor colour)
        {
            // no smoothing: it would leave hairlines between neighbouring triangles
            using var paint = new SKPaint { Color = colour };
            using var path = new SKPath();
            for (int i = 0; i + 2 < indices.Count; i += 3)
                path.AddPoly([At(points[indices[i]]), At(points[indices[i + 1]]), At(points[indices[i + 2]])]);
            canvas.DrawPath(path, paint);
        }

        void Dots(List<Scenery.Placed> placed, float radius, SKColor colour)
        {
            using var paint = new SKPaint { Color = colour, IsAntialias = true };
            foreach (var p in placed) canvas.DrawCircle(At(p.Position), radius, paint);
        }

        // in this order, so that the small things lie on top
        foreach (var kind in kinds.Order())
        {
            if (kind is AssetKind.Road or AssetKind.Track)
            {
                bool track = kind == AssetKind.Track;
                var wanted = network.Roads.Where(r => r.Kind == RoadKind.Track == track).ToList();
                foreach (var tile in RoadNetworkMesh.Build(network.Roads, network.Bridges, r => r.Kind == RoadKind.Track == track))
                    Triangles([.. tile.Vertices.Select(v => v.Position)], tile.Indices,
                        track ? new SKColor(0xB0, 0x8D, 0x5A) : new SKColor(0xC9, 0xCD, 0xD1));
                double km = wanted.Sum(r => r.Points.Zip(r.Points.Skip(1)).Sum(s => (double)Vector2.Distance(s.First, s.Second))) / 1000;
                lines.Add(new Line(kind, track ? L.T("Feldwege") : L.T("Asphaltstraßen"), $"{km.ToString("N1", german)} km", wanted.Count > 0));
                continue;
            }
            if (kind == AssetKind.Bridge)
            {
                var spans = RoadStructures.Bridges(network.Roads, network.Bridges, network.Terrain).ToList();
                foreach (var span in spans)
                    Triangles([.. span.Deck.Select(v => v.Position)], span.DeckIndices, new SKColor(0xF0, 0x8A, 0x3C));
                lines.Add(new Line(kind, L.T("Brücken"), spans.Count.ToString("N0", german), spans.Count > 0));
                continue;
            }
            if (kind == AssetKind.Sidewalks)
            {
                var shapes = Sidewalks.Build(network.Roads, network.Bridges, network.Terrain, network.Houses, network.SidewalksAtHouses);
                foreach (var shape in shapes)
                    Triangles([.. shape.Vertices.Select(v => v.P)], shape.Indices, new SKColor(0xD8, 0xC8, 0xB0));
                lines.Add(new Line(kind, L.T("Gehwege"), shapes.Count > 0 ? L.T("vorhanden") : L.T("keine"), shapes.Count > 0));
                continue;
            }
            if (kind == AssetKind.Houses)
            {
                var models = HouseModels.Build(network.Houses, network.Terrain);
                foreach (var house in models)
                    Triangles([.. house.Vertices.Select(v => v.P)], house.Indices, new SKColor(0xB0, 0x5A, 0x42));
                lines.Add(new Line(kind, L.T("Häuser"), models.Count.ToString("N0", german), models.Count > 0));
                continue;
            }
            var (name, placed, radius, colour) = kind switch
            {
                AssetKind.Trees => (L.T("Bäume"), Scenery.Vegetation(network), 1.7f, new SKColor(0x5F, 0xA0, 0x55)),
                AssetKind.Lamps => (L.T("Laternen"), Scenery.Lamps(network), 3f, new SKColor(0xFF, 0xD8, 0x4A)),
                _ => (L.T("Bildstöcke"), Scenery.Shrines(network), 7f, new SKColor(0xE0, 0x5A, 0x9C)),
            };
            Dots(placed, radius * size / 1400, colour);
            lines.Add(new Line(kind, name, placed.Count.ToString("N0", german), placed.Count > 0));
        }

        canvas.Flush();
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return new Result(data.ToArray(), lines);
    }
}
