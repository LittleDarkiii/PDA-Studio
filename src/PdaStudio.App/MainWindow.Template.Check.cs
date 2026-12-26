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
