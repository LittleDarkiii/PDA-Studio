using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;

namespace PdaStudio.Render;

/// <summary>Bridges over the water: the solid parts that belong to the road network.</summary>
public static class RoadStructures
{
    private const float Parapet = 0.4f, ParapetHeight = 0.9f, Slab = 0.6f;
    private const float Clear = 0.08f, Tuck = 0.3f;              // deck above the ground; deck edge inside the parapet

    public readonly record struct Point(Vector3 Position, Vector3 Normal, Vector2 Uv);

    public sealed class Solid
    {
        public List<Point> Vertices { get; } = [];
        public List<int> Indices { get; } = [];

        /// <summary>A flat four-cornered face that looks to the side <paramref name="normal"/> points to.</summary>
        internal void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            normal = Vector3.Normalize(normal);
            // one texture repeat every two metres, laid on from the side the face looks at most
            Vector2 Uv(Vector3 p) => MathF.Abs(normal.Y) > 0.7f ? new Vector2(p.X, p.Z) / 2
                : new Vector2(MathF.Abs(normal.X) > MathF.Abs(normal.Z) ? p.Z : p.X, p.Y) / 2;
            int first = Vertices.Count;
            foreach (var p in new[] { a, b, c, d }) Vertices.Add(new Point(p, normal, Uv(p)));
            bool turned = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0;
            Indices.AddRange(turned ? [first, first + 2, first + 1, first, first + 3, first + 2]
                                    : [first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        /// <summary>A body between four corners below and the four above them, closed on all sides.</summary>
        internal void Body(Vector3[] low, Vector3[] high)
        {
            var middle = low.Concat(high).Aggregate(Vector3.Zero, (sum, p) => sum + p) / 8;
            void Side(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                var normal = Vector3.Cross(c - a, d - b);
                if (Vector3.Dot(normal, (a + b + c + d) / 4 - middle) < 0) normal = -normal;
                if (normal.LengthSquared() > 1e-8f) Face(a, b, c, d, normal);
            }
            Side(low[0], low[1], low[2], low[3]);
            Side(high[0], high[1], high[2], high[3]);
            for (int i = 0; i < 4; i++) Side(low[i], low[(i + 1) % 4], high[(i + 1) % 4], high[i]);
        }
    }

    /// <summary>One bridge: its concrete body with parapets and piers, and the road surface that lies on it.</summary>
    public sealed record Span(Solid Concrete, List<RoadNetworkMesh.Corner> Deck, List<int> DeckIndices, bool Track);

    public static List<Span> Bridges(IReadOnlyList<Road> roads, IReadOnlyList<Bridge> bridges, Terrain terrain)
    {
        var spans = new List<Span>();
        foreach (var bridge in bridges)
        {
            float length = Vector2.Distance(bridge.From, bridge.To);
            if (length < 1) continue;
            var way = (bridge.To - bridge.From) / length;
            var side = new Vector2(way.Y, -way.X);
            // the ground under a bank may rise above the straight line between the ends: the deck follows it there,
            // else grass shows through
            float start = terrain.At(bridge.From.X, bridge.From.Y), end = terrain.At(bridge.To.X, bridge.To.Y);
            int rows = Math.Max(1, (int)MathF.Ceiling(length / 2));
            var heights = new float[rows + 1];
            float reach = bridge.Width / 2 + Parapet;
            for (int r = 0; r <= rows; r++)
            {
                float along = length * r / rows, top = float.Lerp(start, end, along / length);
                for (float back = -length / rows; back <= length / rows + 0.01f; back += 0.5f)
                for (int c = 0; c <= 12; c++)
                {
                    var p = bridge.From + way * Math.Clamp(along + back, 0, length) + side * (-reach + reach * c / 6);
                    top = MathF.Max(top, terrain.At(p.X, p.Y));
                }
                heights[r] = top + Clear;
            }
            float Height(float along)
            {
                float at = Math.Clamp(along / length, 0, 1) * rows;
                int r = Math.Min(rows - 1, (int)at);
                return float.Lerp(heights[r], heights[r + 1], at - r);
            }
            Vector3 At(float along, float across, float below)
            {
                var p = bridge.From + way * along + side * across;
                return new Vector3(p.X, Height(along) + below, p.Y);
            }
            var concrete = new Solid();
            void Beam(float left, float right, float bottom, float top)
            {
                for (int r = 0; r < rows; r++)
                {
                    float from = length * r / rows, to = length * (r + 1) / rows;
                    concrete.Body([At(from, left, bottom), At(to, left, bottom), At(to, right, bottom), At(from, right, bottom)],
                                  [At(from, left, top), At(to, left, top), At(to, right, top), At(from, right, top)]);
                }
            }

            float half = bridge.Width / 2, outer = half + Parapet;
            Beam(-outer, outer, -Slab, -0.02f);
            Beam(-outer, -half, -0.02f, ParapetHeight);
            Beam(half, outer, -0.02f, ParapetHeight);

            // a long bridge stands on piers in between
            int fields = (int)MathF.Ceiling(length / 22);
            for (int i = 1; i < fields; i++)
            {
                float along = length * i / fields;
                var (a, b, c, d) = (At(along - 0.4f, -half, -Slab), At(along + 0.4f, -half, -Slab), At(along + 0.4f, half, -Slab), At(along - 0.4f, half, -Slab));
                float ground = new[] { a, b, c, d }.Min(p => terrain.At(p.X, p.Z)) - 1;
                if (ground >= a.Y - 0.2f) continue;
                concrete.Body([a with { Y = ground }, b with { Y = ground }, c with { Y = ground }, d with { Y = ground }], [a, b, c, d]);
            }

            var deck = new List<RoadNetworkMesh.Corner>();
            var indices = new List<int>();
            // the deck reaches into the parapets, so that the frayed edge of the road's texture is hidden there
            float wide = bridge.Width + 2 * Tuck;
            int columns = Math.Max(2, (int)MathF.Ceiling(wide / 2));
            for (int r = 0; r <= rows; r++)
            for (int c = 0; c <= columns; c++)
            {
                float along = length * r / rows, across = -wide / 2 + wide * c / columns;
                deck.Add(new RoadNetworkMesh.Corner(At(along, across, 0), along, across, wide));
            }
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
            {
                int a = r * (columns + 1) + c, b = a + 1, d = a + columns + 1, e = d + 1;
                foreach (var (x, y, z) in new[] { (a, b, d), (b, e, d) })
                {
                    bool up = Vector3.Cross(deck[y].Position - deck[x].Position, deck[z].Position - deck[x].Position).Y > 0;
                    indices.AddRange([x, up ? y : z, up ? z : y]);
                }
            }

            bool OnIt(Road road, Vector2 p) => road.Points.Any(q => Vector2.Distance(p, q) < 1);
            bool track = roads.FirstOrDefault(r => OnIt(r, bridge.From) && OnIt(r, bridge.To))?.Kind == RoadKind.Track;
            spans.Add(new Span(concrete, deck, indices, track));
        }
        return spans;
    }
}
