using System.Diagnostics;
using System.Numerics;
using System.Windows;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>Part of "--generator": roads are drawn, changed and removed with the same calls the mouse makes.</summary>
public partial class MainWindow
{
    /// <summary>On an existing map a road is only a plan: seen in the preview, never exported.</summary>
    private async Task CheckPlanning(Action<string, bool> check, Func<string, FrameworkElement?, Task> picture)
    {
        Tabs.SelectedItem = PageEditor;
        ResetView();
        await Task.Delay(500);
        while (_busy || _again) await Task.Delay(200);
        var exported = _session.RenderExport(1024);
        var before = _session.RenderPreview(1024);
        ToolRoad.IsChecked = true;
        foreach (var (x, y) in new[] { (0.2, 0.2), (0.45, 0.3), (0.7, 0.2) })
        {
            var at = Map.TranslatePoint(new Point(x * Map.ActualWidth, y * Map.ActualHeight), View);
            await Down(at);
            await Up(at);
        }
        await FinishDraft();
        await Task.Delay(500);
        while (_busy || _again) await Task.Delay(200);
        check("Planungsstraße auf vorhandener Map", _session.Roads().Count == 1 && !before.SequenceEqual(_session.RenderPreview(1024)));
        check("Planung nicht im Export", exported.SequenceEqual(_session.RenderExport(1024)));
        await picture("planung.png", null);
        ToolSelect.IsChecked = true;
    }

    private async Task CheckRoads(Action<string, bool> check, Func<string, Task> picture)
    {
        async Task Idle()
        {
            await Task.Delay(300);
            while (_busy || _again) await Task.Delay(200);
            await Task.Delay(300);
        }
        async Task Click(Vector2 world, int clicks = 1)
        {
            await Down(ScreenOf(world), clicks);
            await Up(ScreenOf(world));
            await Idle();
        }
        Tabs.SelectedItem = PageEditor;
        ResetView();
        await Idle();
        int count = _session.Roads().Count;

        // a branch off a road, at the first place where the ground allows it
        List<Vector2>? branch = null;
        foreach (var road in _session.Roads().Where(r => r.Kind != RoadKind.Track && r.Line.Length > 12))
        {
            var from = road.Line[road.Line.Length / 2];
            var along = Vector2.Normalize(road.Line[road.Line.Length / 2 + 1] - road.Line[road.Line.Length / 2 - 1]);
            var way = new Vector2(-along.Y, along.X);
            List<Vector2> points = [from, from + way * 90 + along * 20, from + way * 200];
            try { RoadDesigner.Apply(_session.Plan!, [EditOf("probe", RoadKind.Street, null, 0, points)]); branch = points; break; }
            catch (InvalidOperationException) { }
        }
        if (branch is null) { check("Platz für eine neue Straße gefunden", false); return; }

        ToolRoad.IsChecked = true;
        await Idle();
        foreach (var point in branch) await Click(point);
        await picture("strasse_entwurf.png");
        var watch = Stopwatch.StartNew();
        await FinishDraft();
        await Idle();
        check($"Straße gezeichnet ({watch.Elapsed.TotalSeconds:0.0} s)", _session.Roads().Count == count + 1);
        await picture("strasse_gebaut.png");

        ToolSelect.IsChecked = true;
        await Idle();
        await Click(Vector2.Lerp(branch[1], branch[2], 0.6f));
        check("Straße angeklickt", _road is not null);
        await picture("strasse_gewaehlt.png");
        if (_road is { } picked)
        {
            var end = picked.Controls[^1];
            var target = ScreenOf(end) + new System.Windows.Vector(14, 8);
            watch.Restart();
            await Down(ScreenOf(end));
            Moved(target);
            await Up(target);
            await Idle();
            check($"Punkt verschoben ({watch.Elapsed.TotalSeconds:0.0} s)", _road is not null && Vector2.Distance(_road.Controls[^1], end) > 3);
            await DeleteRoad();
            await Idle();
            check("Straße gelöscht", _session.Roads().Count == count);
        }
        watch.Restart();
        await Undo();
        await Idle();
        check($"Löschen rückgängig ({watch.Elapsed.TotalSeconds:0.0} s)", _session.Roads().Count == count + 1);

        ToolRound.IsChecked = true;
        await Idle();
        var main = _session.Roads().Where(r => r.Kind == RoadKind.Main).MaxBy(r => r.Line.Length)!;
        var middle = main.Line[main.Line.Length / 2];
        await Click(middle);
        check("Kreisverkehr gesetzt", _session.Roads().Any(r => r.Radius > 0));
        ToolSelect.IsChecked = true;
        Zoom(Map.TranslatePoint(new Point(), Map) + new System.Windows.Vector((middle.X / _session.Model!.Size + 0.5) * Map.ActualWidth,
            (middle.Y / _session.Model!.Size + 0.5) * Map.ActualHeight), 6);
        await picture("kreisverkehr.png");
        ResetView();
        await Idle();
    }
}
