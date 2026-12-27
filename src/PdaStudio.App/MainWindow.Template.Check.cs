using System.IO;
using System.Numerics;
using System.Windows;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>Part of "--generator": a template map is made, drawn on with the mouse's calls and exported.</summary>
public partial class MainWindow
{
    private async Task CheckTemplate(Action<string, bool> check, Func<string, Task> picture, string folder)
    {
        async Task Idle()
        {
            await Task.Delay(300);
            while (_busy || _again) await Task.Delay(200);
            await Task.Delay(300);
        }
        Tabs.SelectedItem = PageCreator;
        GenBlank.IsChecked = true;
        OnBlank(this, new RoutedEventArgs());
        Select(GenSize, 2048);
        Select(GenLandscape, Landscape.Flachland);
        GenSeed.Text = "5";
        await Generate();
        await Idle();
        check("Leere Vorlage erzeugt: " + GenFigures.Text, _generated!.Plan is { Settings.Blank: true, Roads.Count: 0, Houses.Count: 0 });
        await picture("vorlage_erzeugt.png");
        await EditGenerated();
        await Idle();
        ResetView();
        await Idle();
        ToolArea.IsChecked = true;
        await Idle();

        async Task Click(float x, float z, int clicks = 1)
        {
            var at = ScreenOf(new Vector2(x, z));
            await Down(at, clicks);
            await Up(at);
            await Idle();
        }
        async Task Draw(System.Windows.Controls.Primitives.ToggleButton kind, params (float X, float Z)[] points)
        {
            kind.IsChecked = true;
            OnDrawKind(kind, new RoutedEventArgs());
            foreach (var (x, z) in points) await Click(x, z);
            await FinishShape();
            await Idle();
        }
        _session.SetRoad(new RoadEdit { Points = [[-600, 0], [0, 20], [600, 0]] });
        await Redraw();
        await Idle();
        check("Straße gezeichnet", _session.Plan!.Roads.Count == 1);
        // a road that runs off the map: the fault is marked where it is
        ToolRoad.IsChecked = true;
        _draft.AddRange([new Vector2(-300, -600), new Vector2(0, -900), new Vector2(0, -1100)]);
        await FinishDraft();
        await Idle();
        check("Fehlerstelle markiert, Punkte bleiben", _problem.Count > 0 && _draft.Count == 3);
        Answer(false);
        await Idle();
        await picture("vorlage_fehler.png");
        OnRoadCancel(this, new RoutedEventArgs());
        ResetView();
        await Idle();
        foreach (var x in new[] { -600, -400, -200 }) await Click(x, -600);
        await Click(-400, -600);
        check("Klick auf einen Punkt verlängert nicht", _draft.Count == 3);
        await Down(ScreenOf(_draft[1]));
        var there = ScreenOf(new Vector2(-400, -500));
        Moved(there);
        await Up(there);
        check("Punkt gezogen", _draft.Count == 3 && Vector2.Distance(_draft[1], new Vector2(-400, -500)) < 15);
        var line = Generator.RoadDesigner.Line(EditOf("", Generator.RoadKind.Street, null, 0, _draft));
        var onLine = line[line.Length / 4];
        await Click(onLine.X, onLine.Y);
        check("Klick auf die Linie fügt einen Punkt ein", _draft.Count == 4 && Vector2.Distance(_draft[1], onLine) < 15);
        await RoadRightClick(ScreenOf(_draft[1]));
        check("Rechtsklick entfernt den Punkt", _draft.Count == 3);
        int roads = _session.Plan!.Roads.Count;
        await Click(-100, -600, clicks: 2);
        await RoadRightClick(ScreenOf(new Vector2(100, -450)));
        check("Doppelklick und Rechtsklick daneben bauen nicht", _draft.Count == 3 && _session.Plan!.Roads.Count == roads);
        OnRoadCancel(this, new RoutedEventArgs());
        ToolArea.IsChecked = true;
        await Idle();
        foreach (var x in new[] { -60, -20, 20, 60 }) await Draw(NewHouse, (x, 40));
        check("Vier Häuser gesetzt", _session.Plan!.Houses.Count == 4);
        await Draw(NewField, (-500, 80), (-150, 80), (-150, 450), (-500, 450));
        check("Feld gezeichnet", _session.Plan!.Fields.Count == 1);
        await Draw(NewWood, (150, 90), (450, 90), (450, 380), (150, 380));
        check("Wald gezeichnet", _session.Plan!.Woods.Count == 1 && _session.Plan!.Trees.Count > 0);
        await Draw(NewLake, (-450, -450), (-250, -450), (-250, -250), (-450, -250));
        check("See gezeichnet", _session.Plan!.Lakes.Count == 1);
        await Draw(NewRiver, (300, -700), (340, -200), (300, 600));
        check("Bach gezeichnet, mit Brücke", _session.Plan!.Rivers.Count == 1 && _session.Plan!.Bridges.Count > 0);
        NewRiver.IsChecked = false;
        OnDrawKind(NewRiver, new RoutedEventArgs());
        await picture("vorlage_gezeichnet.png");

        // a row of houses along the road, on both sides, built in one step
        int before = _session.Plan!.Houses.Count;
        NewRow.IsChecked = true;
        OnDrawKind(NewRow, new RoutedEventArgs());
        await Click(-520, 3);
        await Click(-200, 15);
        int planned = _spots.Count;
        await picture("vorlage_zeile.png");
        check($"Häuserzeile geplant: {planned} Häuser", planned >= 20);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await FinishShape();
        await Idle();
        check($"Häuserzeile in einem Schritt gebaut ({watch.Elapsed.TotalSeconds:0.0} s)", _session.Plan!.Houses.Count == before + planned);
        NewRow.IsChecked = false;
        OnDrawKind(NewRow, new RoutedEventArgs());
        await picture("vorlage_zeile_gebaut.png");
        await Undo();
        await Idle();
        check("Ein Rückgängig nimmt die ganze Zeile", _session.Plan!.Houses.Count == before);

        // farms, the shop and a works beside the road
        NewYard.IsChecked = true;
        OnDrawKind(NewYard, new RoutedEventArgs());
        foreach (var (index, x, z) in new[] { (0, -450f, -20f), (3, -200f, -20f), (4, 700f, -20f) })
        {
            YardBox.SelectedIndex = index;
            await Click(x, z);
            await picture($"vorlage_platz_{index}.png");
            await FinishShape();
            await Idle();
        }
        check($"Hof, Shop und Molkerei gebaut: {string.Join(", ", _session.Plan!.Sites.Select(s => s.Name))}", _session.Plan!.Sites.Count == 3);
        check("Plätze mit Gebäuden", _session.Plan!.Houses.Count > before + 8);
        check("Plätze mit Symbol in der PDA", _session.SymbolHits().Count >= 3);
        NewYard.IsChecked = false;
        OnDrawKind(NewYard, new RoutedEventArgs());
        await picture("vorlage_plaetze.png");
        var yard = _session.Areas().First(a => a.Kind == AreaItemKind.Yard);
        _item = yard;
        RefreshSelection();
        await DeleteArea();
        await Idle();
        check("Platz samt Gebäuden gelöscht", _session.Plan!.Sites.Count == 2);
        await Undo();
        await Idle();
        for (int i = 0; i < 3; i++) { await Undo(); await Idle(); }     // take the yards away again

        // with the pointer everything can be picked, and its corners dragged
        foreach (var kind in new[] { AreaItemKind.Field, AreaItemKind.Wood, AreaItemKind.Lake, AreaItemKind.River })
        {
            ToolSelect.IsChecked = true;
            await Idle();
            var thing = _session.Areas().First(a => a.Kind == kind);
            var inner = kind == AreaItemKind.River ? thing.Line[thing.Line.Length / 4] : kind == AreaItemKind.Wood ? thing.Centre + new Vector2(-90, 0) : thing.Centre;
            await Click(inner.X, inner.Y);
            if (_item?.Key != thing.Key) { check($"{kind} mit dem Pfeil angeklickt", false); continue; }
            var corner = Corners(_item)[0];
            var to = corner + new Vector2(-30, -30);
            await Down(ScreenOf(corner));
            var drop = ScreenOf(to);
            Moved(drop);
            await Up(drop);
            await Idle();
            check($"{kind}: Punkt gezogen", _item is { } now && now.Key == thing.Key && now.Line.Any(p => Vector2.Distance(p, to) < 25));
            if (kind == AreaItemKind.Field) await picture("vorlage_punkte.png");
            await Undo();
            await Idle();
        }
        ToolArea.IsChecked = true;
        await Idle();

        await Undo();
        await Idle();
        check("Rückgängig nimmt den Bach", _session.Plan!.Rivers.Count == 0);
        var house = _session.Areas().First(a => a.Kind == AreaItemKind.House);
        _item = house;
        RefreshSelection();
        await DeleteArea();
        await Idle();
        check("Gezeichnetes Haus gelöscht", _session.Plan!.Houses.Count == 3 && _session.Project.Edits.Areas.Values.All(a => !a.Removed));

        ToolSelect.IsChecked = true;
        await ExportGenerated(new Generated(_session.Plan!, _generated!.Style, GeneratedMap.Picture(_session.Plan!, _generated.Style), ""), Path.Combine(folder, "vorlage-export"));
        check(Status.Text, Status.Text.StartsWith("Exportiert"));
        _session.Project.Assets3D = true;
        _session.Project.AssetFolder = Path.Combine(folder, "vorlage-assets");
        Tabs.SelectedItem = PageExport;
        ShowAssets();
        OnAssetExport(AssetNet, new RoutedEventArgs());
        await Idle();
        check("Straßennetz der Vorlage exportiert", _session.AssetsThere(network: true).Count >= 1);
        var target = Path.Combine(folder, "vorlage-projekt");
        _session.Project.ExportFolder = target;
        await Export(_session.DdsTarget, _session.ExportDds);
        check(Status.Text, Status.Text.EndsWith("overview.dds"));
    }
}
