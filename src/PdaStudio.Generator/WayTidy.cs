using System.Numerics;

namespace PdaStudio.Generator;

/// <summary>
/// The last look over a generated net: what <see cref="WayChecks"/> can mend by itself is mended before the ground is
/// shaped. Gaps are closed, islands joined, ends that lead nowhere cut back and doubled ways taken out.
/// </summary>
internal static class WayTidy
{
    /// <param name="only">Mend only faults of this kind; null for all.</param>
    public static void Run(WorldPlan plan, WayProblem? only = null)
    {
        for (int round = 0; round < 6; round++)
        {
            var lines = plan.Roads.Select((r, i) => new RoadLineInfo($"{i}", r.Kind, r.Width, 0, r.Points, [r.Points[0], r.Points[^1]])).ToList();
            var changes = new Dictionary<int, Vector2[]>();
            foreach (var finding in WayChecks.Run(plan, lines))
                if (finding is { Line: { } line, Road: { } key } && (only is null || finding.Problem == only)) changes.TryAdd(int.Parse(key), line);     // one change per road and round
            if (changes.Count == 0) return;
            foreach (var (index, line) in changes.OrderByDescending(c => c.Key))
                if (line.Length < 2) plan.Roads.RemoveAt(index);
                else plan.Roads[index] = plan.Roads[index] with { Points = line };
        }
    }
}
