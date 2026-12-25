using System.Numerics;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>Part of "--generator": a building, water and a wood are picked, moved and removed with the mouse's calls.</summary>
public partial class MainWindow
{
    private async Task CheckAreas(Action<string, bool> check, Func<string, Task> picture)
    {
        async Task Idle()
        {
            await Task.Delay(300);
            while (_busy || _again) await Task.Delay(200);
            await Task.Delay(300);
        }
        Tabs.SelectedItem = PageEditor;
        ResetView();
        await Idle();
        ToolArea.IsChecked = true;
        await Idle();

        // a building that can be shifted by ten metres
        var start = _session.Areas().FirstOrDefault(a => a.Kind == AreaItemKind.House && AreaAt(a.Centre, 0)?.Key == a.Key);
        if (start is null) { check("Gebäude zum Anklicken gefunden", false); return; }
        Zoom(Map.TranslatePoint(new System.Windows.Point(), Map) + new System.Windows.Vector((start.Centre.X / _session.Model!.Size + 0.5) * Map.ActualWidth,
            (start.Centre.Y / _session.Model!.Size + 0.5) * Map.ActualHeight), 6);
        await Idle();
        await Down(ScreenOf(start.Centre));
        await Up(ScreenOf(start.Centre));
        await Idle();
        check("Gebäude angeklickt", _item?.Key == start.Key && AreaPanel.Visibility == System.Windows.Visibility.Visible);

        bool moved = false;
        foreach (var way in new[] { new Vector2(8, 0), new Vector2(-8, 0), new Vector2(0, 8), new Vector2(0, -8) })
        {
            try { _session.ChangeArea(start.Key, e => (e.Dx, e.Dz) = (way.X, way.Y)); _session.Undo(); _session.PreparePreview(256); }
            catch (InvalidOperationException) { continue; }
            await Down(ScreenOf(start.Centre));
            var target = ScreenOf(start.Centre + way);
            Moved(target);
            await Up(target);
            await Idle();
            moved = _item is { } now && Vector2.Distance(now.Centre, start.Centre) > 4;
            break;
        }
        check("Gebäude gezogen", moved);
        await picture("gebaeude_gewaehlt.png");

        int houses = _session.Plan!.Houses.Count;
        await DeleteArea();
        await Idle();
        check("Gebäude gelöscht", _session.Plan!.Houses.Count == houses - 1 && _item is null);
        await Undo();
        await Idle();
        check("Gebäude wieder da", _session.Plan!.Houses.Count == houses);

        foreach (var (kind, name) in new[] { (AreaItemKind.Wood, "Wald"), (AreaItemKind.River, "Wasserlauf") })
        {
            if (_session.Areas().FirstOrDefault(a => a.Kind == kind) is not { } item) continue;
            _item = item;
            RefreshSelection();
            await DeleteArea();
            await Idle();
            check($"{name} gelöscht", _session.Areas().All(a => a.Key != item.Key));
            await Undo();
            await Idle();
            check($"{name} wieder da", _session.Areas().Any(a => a.Key == item.Key));
        }
        ToolSelect.IsChecked = true;
        ResetView();
        await Idle();
    }
}
