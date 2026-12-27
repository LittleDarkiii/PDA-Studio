using PdaStudio.Text;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>"Real World": hands the loaded place to the Map Creator, as a project like a generated map.</summary>
public partial class MainWindow
{
    /// <summary>Data and heights of the chosen area are both here.</summary>
    private bool CanTake => RealMap.Data is { Features.Count: > 0 } data && SameGround(_area)
        && data.Area.Centre == _area!.Centre && data.Area.TerrainSize == _area.TerrainSize;

    private void ShowTakeState()
    {
        RealTakeCard.Visibility = _area is null ? Visibility.Collapsed : Visibility.Visible;
        RealTake.IsEnabled = CanTake;
        RealTakeHint.Text = CanTake
            ? L.T("Wähle, was in die Map soll. Daraus entsteht ein Projekt, das du im Editor bearbeiten und exportieren kannst.")
            : L.T("Lade zuerst Kartendaten und Höhen für diesen Ausschnitt.");
        ShowUpdateState();
    }

    private async void OnRealTake(object sender, RoutedEventArgs e) => await TakeReal();

    private ImportChoice Choice() => new(TakeRoads.IsChecked == true, TakeTracks.IsChecked == true, TakeFootways.IsChecked == true,
        TakeBuildings.IsChecked == true, TakeWater.IsChecked == true, TakeFields.IsChecked == true, TakeMeadows.IsChecked == true,
        TakeForests.IsChecked == true);

    private async Task TakeReal()
    {
        if (!CanTake) return;
        var (data, heights, choice, fixes) = (RealMap.Data!, _heights!, Choice(), Fixes());
        string? project = null;
        await Run(L.T("Echte Daten werden übernommen …"), async () =>
        {
            var (result, lost) = await Task.Run(() =>
            {
                var made = RealWorldImport.Build(ImportCheck.Fix(data, fixes), heights, choice);
                _session.CreateGenerated(made.Plan, "agrar", $"{made.Plan.Settings.RealPlace} (echt)");
                return (made, made.Notes);
            });
            project = _session.ProjectPath;
            var plan = result.Plan;
            RealTakeProgress.Text = L.F($"Übernommen: {plan.Roads.Count} Wegstücke, {plan.Houses.Count} Gebäude, {plan.Fields.Count} Felder, ")
                + L.F($"{plan.Woods.Count} Wälder, {plan.Lakes.Count} Seen.") + (lost.Count == 0 ? "" : "\n" + string.Join("\n", lost));
        });
        if (project is not null) await Open(project);
    }
}
