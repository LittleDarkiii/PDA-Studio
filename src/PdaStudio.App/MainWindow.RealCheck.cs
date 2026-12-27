using PdaStudio.Text;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PdaStudio.Generator;
using PdaStudio.Geo;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>"Real World": what is wrong with the loaded data, and new data for a project that exists.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, CheckBox> _fixes = [];

    private List<string> Fixes() => [.. _fixes.Where(f => f.Value.IsChecked == true).Select(f => f.Key)];

    private void ShowFindings(GeoData data)
    {
        var findings = ImportCheck.Run(data);
        var german = L.Culture;
        _fixes.Clear();
        RealFindings.Children.Clear();
        RealCheckCard.Visibility = Visibility.Visible;
        RealCheckHint.Text = findings.Count == 0 ? L.T("In den geladenen Daten ist nichts aufgefallen.")
            : L.T("Ein Haken korrigiert den Punkt beim Übernehmen. Die geladenen Daten bleiben, wie sie sind.");
        foreach (var finding in findings)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            block.Children.Add(new TextBlock { Text = $"{finding.Title} ({finding.Cases.Count.ToString("N0", german)})", TextWrapping = TextWrapping.Wrap });
            block.Children.Add(new TextBlock { Text = finding.Explanation, Style = (Style)FindResource("Hint"), FontSize = 12 });
            var row = new WrapPanel();
            if (finding.Fix.Length > 0)
            {
                var box = new CheckBox { Content = finding.Fix, IsChecked = finding.Suggested, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                _fixes[finding.Id] = box;
                row.Children.Add(box);
            }
            var show = new Button { Content = L.T("Zeigen"), Style = (Style)FindResource("Ghost") };
            System.Windows.Automation.AutomationProperties.SetName(show, $"{finding.Title} zeigen");
            int next = 0;
            // each click goes on to the next case
            show.Click += (_, _) => ShowCase(data, finding.Cases[next++ % finding.Cases.Count]);
            row.Children.Add(show);
            block.Children.Add(row);
            RealFindings.Children.Add(block);
        }
    }

    private void ShowCase(GeoData data, ImportCase found)
    {
        RealMap.SetVisible(found.Feature.Layer, true);
        RealMap.Show(new LocalFrame(data.Area.Centre).FromLocal(found.X, found.Z), 18);
        RealMap.Selected = found.Feature;
    }

    // ---------------------------------------------------------------- new data for the open project

    private void ShowUpdateState()
    {
        bool real = _session?.Plan?.Settings.RealPlace is not null && _session.Project.Generated;
        RealUpdateCard.Visibility = real ? Visibility.Visible : Visibility.Collapsed;
        if (!real) return;
        var area = _area;
        bool ready = CanTake && area is not null;
        RealUpdate.IsEnabled = ready;
        RealUpdateHint.Text = ready
            ? L.F($"„{System.IO.Path.GetFileNameWithoutExtension(_session!.ProjectPath)}“ bekommt für die angehakten Teile die geladenen Daten. Deine Änderungen wandern mit. Das alte Projekt bleibt, wie es ist. Was in die Teile gehört, bestimmen die Haken oben.")
            : L.T("Lade zuerst Kartendaten und Höhen für den Ausschnitt dieses Projekts.");
    }

    private async void OnRealUpdate(object sender, RoutedEventArgs e) => await UpdateProject(ask: true);

    private async Task UpdateProject(bool ask)
    {
        if (!CanTake || _busy) return;
        var parts = (UpdateRoads.IsChecked == true ? UpdateParts.Roads : 0) | (UpdateBuildings.IsChecked == true ? UpdateParts.Buildings : 0)
            | (UpdateWater.IsChecked == true ? UpdateParts.Water : 0) | (UpdateFields.IsChecked == true ? UpdateParts.Fields : 0)
            | (UpdateWoods.IsChecked == true ? UpdateParts.Woods : 0);
        if (parts == UpdateParts.None) { RealUpdateProgress.Text = L.T("Bitte mindestens einen Teil anhaken."); return; }
        var (data, heights, choice, fixes) = (RealMap.Data!, _heights!, Choice(), Fixes());
        PlanUpdate? update = null;
        RealUpdateProgress.Text = "";
        await Run(L.T("Die neuen Daten werden verglichen …"), async () =>
            update = await Task.Run(() => _session.PrepareUpdate(RealWorldImport.Build(ImportCheck.Fix(data, fixes), heights, choice).Plan, parts)));
        if (update is null) return;
        if (ask && update.Lost.Count > 0)
        {
            var list = string.Join("\n", update.Lost.GroupBy(l => l).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} × {g.Key}"));
            if (!await Ask(L.T("Nicht alles passt mehr"), L.F($"{list}\n\nDie Kopie trotzdem anlegen? Dein bisheriges Projekt bleibt unverändert."), L.T("Kopie anlegen"))) return;
        }
        string? project = null;
        await Run(L.T("Das aktualisierte Projekt wird angelegt …"), async () =>
        {
            await Task.Run(() => _session.CreateUpdated(update));
            project = _session.ProjectPath;
        });
        if (project is not null) await Open(project);
    }
}
