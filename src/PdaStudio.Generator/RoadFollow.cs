using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// The land beside a road goes with it when the road is moved: every point near the old course is shifted as far
/// as the road has moved there, less and less farther away, and not at all where another road holds it.
/// </summary>
internal sealed class RoadFollow
{
    /// <summary>Courses closer than this count as unchanged: the handles of a road only describe it this closely.</summary>
    private const float Same = 4.5f;
    private const float Blend = 20;

    private readonly Vector2[] _old, _new;
    private readonly float[] _oldAt, _newAt;
    private readonly IReadOnlyList<Road> _others;
    private readonly float _full, _none, _from, _to, _fromNew, _toNew;

    private RoadFollow(Vector2[] old, Vector2[] now, IReadOnlyList<Road> others, bool track)
    {
        (_old, _new, _others) = (old, now, others);
        (_oldAt, _newAt) = (Stations(old), Stations(now));
        (_full, _none) = track ? (15f, 35f) : (35f, 70f);
        // the changed stretch: what lies before and after it stays as it is
        float length = _oldAt[^1];
        _from = 0;
        _to = length;
        while (_from < length && Closest(_new, _newAt, At(_old, _oldAt, _from)).Distance <= Same) _from += 2;
        while (_to > _from && Closest(_new, _newAt, At(_old, _oldAt, _to)).Distance <= Same) _to -= 2;
        _fromNew = _from <= 0 ? 0 : Closest(_new, _newAt, At(_old, _oldAt, _from)).Station;
        _toNew = _to >= length ? _newAt[^1] : Closest(_new, _newAt, At(_old, _oldAt, _to)).Station;
    }

    /// <summary>Null if the road has not moved.</summary>
    public static RoadFollow? Between(Road old, Road now, IReadOnlyList<Road> others)
    {
        if (old.Points.Length < 2 || now.Points.Length < 2) return null;
        // a road drawn the other way round is still the same road
        var line = Vector2.Distance(old.Points[0], now.Points[0]) + Vector2.Distance(old.Points[^1], now.Points[^1])
                   <= Vector2.Distance(old.Points[0], now.Points[^1]) + Vector2.Distance(old.Points[^1], now.Points[0])
            ? now.Points : [.. now.Points.Reverse()];
        var follow = new RoadFollow(old.Points, line, others, old.Kind == RoadKind.Track);
        return follow._to > follow._from ? follow : null;
    }

    /// <summary>How far the point goes, and how the road turns there (as a rotation).</summary>
    public (Vector2 Shift, float Turn) At(Vector2 p)
    {
        var near = Closest(_old, _oldAt, p);
        float s = near.Station;
        if (near.Distance >= _none || s < _from || s > _to) return default;
        float weight = near.Distance <= _full ? 1 : (_none - near.Distance) / (_none - _full);
        // what lies nearer to another road belongs to that one
        float other = float.MaxValue;
        foreach (var road in _others)
            for (int i = 0; i + 1 < road.Points.Length; i++)
                other = Math.Min(other, WaterStage.Nearest(p, road.Points[i], road.Points[i + 1]).Distance);
        if (other < near.Distance) weight *= other / near.Distance;
        // no step where the changed stretch begins or ends
        if (_from > 0) weight *= Math.Min(1, (s - _from) / Blend);
        if (_to < _oldAt[^1]) weight *= Math.Min(1, (_to - s) / Blend);
        if (weight <= 0) return default;

        float there = _fromNew + (s - _from) / (_to - _from) * (_toNew - _fromNew);
        var shift = (At(_new, _newAt, there) - At(_old, _oldAt, s)) * weight;
        Vector2 a = At(_old, _oldAt, s + 3) - At(_old, _oldAt, s - 3), b = At(_new, _newAt, there + 3) - At(_new, _newAt, there - 3);
        float turn = MathF.Atan2(a.X * b.Y - a.Y * b.X, Vector2.Dot(a, b)) * weight;
        return (shift, turn);
    }

    public Vector2 Move(Vector2 p) => p + At(p).Shift;

    /// <summary>A field whose edge goes with the road. The edge is divided first, so that it can follow a bend.</summary>
    public Parcel Move(Parcel field, float half)
    {
        var ring = field.Outline;
        var outline = new List<Vector2>(ring.Length);
        bool changed = false;
        for (int i = 0; i < ring.Length; i++)
        {
            Vector2 a = ring[i], b = ring[(i + 1) % ring.Length];
            int pieces = Math.Max(1, (int)(Vector2.Distance(a, b) / 8));
            var part = new List<Vector2>(pieces);
            bool moved = false;
            for (int k = 0; k < pieces; k++)
            {
                var p = Vector2.Lerp(a, b, k / (float)pieces);
                var shift = At(p).Shift;
                moved |= shift.LengthSquared() > 0.04f;
                part.Add(Vector2.Clamp(p + shift, new Vector2(-half), new Vector2(half)));
            }
            moved |= At(b).Shift.LengthSquared() > 0.04f;
            if (moved) outline.AddRange(part); else outline.Add(a);
            changed |= moved;
        }
        if (!changed) return field;
        Vector2[] next = [.. outline];
        float area = 0;
        for (int i = 0, j = next.Length - 1; i < next.Length; j = i++) area += next[j].X * next[i].Y - next[i].X * next[j].Y;
        // the number stays where it is as long as it is in the field: the user's changes are found by it
        var label = AreaDesigner.Contains(next, field.Label) ? field.Label : next.Aggregate(Vector2.Zero, (sum, p) => sum + p) / next.Length;
        return field with { Outline = next, Label = label, Area = Math.Abs(area / 2) };
    }

    private static float[] Stations(Vector2[] line)
    {
        var at = new float[line.Length];
        for (int i = 1; i < line.Length; i++) at[i] = at[i - 1] + Vector2.Distance(line[i - 1], line[i]);
        return at;
    }

    private static Vector2 At(Vector2[] line, float[] stations, float s)
    {
        s = Math.Clamp(s, 0, stations[^1]);
        int i = Array.BinarySearch(stations, s);
        if (i >= 0) return line[i];
        i = Math.Clamp(~i, 1, line.Length - 1);
        return Vector2.Lerp(line[i - 1], line[i], (s - stations[i - 1]) / Math.Max(stations[i] - stations[i - 1], 1e-6f));
    }

    private static (float Distance, float Station) Closest(Vector2[] line, float[] stations, Vector2 p)
    {
        (float Distance, float Station) best = (float.MaxValue, 0);
        for (int i = 0; i + 1 < line.Length; i++)
        {
            Vector2 a = line[i], d = line[i + 1] - a;
            float t = Math.Clamp(Vector2.Dot(p - a, d) / MathF.Max(d.LengthSquared(), 1e-6f), 0, 1);
            float distance = Vector2.Distance(p, a + d * t);
            if (distance < best.Distance) best = (distance, stations[i] + d.Length() * t);
        }
        return best;
    }
}
