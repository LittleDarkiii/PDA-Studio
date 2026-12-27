using PdaStudio.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PdaStudio.Analysis;

namespace PdaStudio.App;

/// <summary>The pages with statistics and quality checks, and the blueprint export.</summary>
public partial class MainWindow
{
    private const int FindingsShown = 200;
    private Point? _spot;       // a finding shown on the map, in map fractions

    private sealed record StatisticGroup(string Title, List<Statistic> Rows);

    private sealed record FindingRow(string Title, string Why, string Kind, Brush Dot, System.Numerics.Vector2? At)
    {
        public PdaStudio.Generator.WayFinding? Way { get; init; }
        public string? FixText => Way?.FixText;
        public Visibility Mendable => Way?.Fix is null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Dismissable => Way is null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Show => At is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ShowStatistics()
    {
        StatisticCards.ItemsSource = null;
        StatisticEmpty.Visibility = _session.ProjectPath is null ? Visibility.Visible : Visibility.Collapsed;
        while (_busy) await Task.Delay(100);
        if (_session.Model is null) return;
        await Run(L.T("Statistik wird berechnet …"), async () =>
        {
            var list = await Task.Run(_session.Statistics);
            StatisticCards.ItemsSource = list.GroupBy(s => s.Group).Select(g => new StatisticGroup(g.Key, [.. g])).ToList();
        });
    }

    private async Task ShowFindings()
    {
        Findings.ItemsSource = null;
        CheckSummary.Text = _session.ProjectPath is null ? L.T("Öffne zuerst eine Map oder ein Projekt.") : "";
        while (_busy) await Task.Delay(100);
        if (_session.Model is null) return;
        await Run(L.T("Karte wird geprüft …"), async () =>
        {
            var found = await Task.Run(_session.Check);
            var ways = await Task.Run(_session.CheckWays);
            int errors = found.Count(f => f.Severity == Severity.Error), warnings = found.Count(f => f.Severity == Severity.Warning);
            int notes = found.Count - errors - warnings;
            warnings += ways.Count;
            CheckSummary.Text = found.Count + ways.Count == 0 ? L.T("Nichts gefunden.")
                : L.F($"{errors} Fehler · {warnings} {(warnings == 1 ? L.T("Warnung") : L.T("Warnungen"))} · {notes} {(notes == 1 ? L.T("Hinweis") : L.T("Hinweise"))}")
                  + (found.Count + ways.Count > FindingsShown ? L.F($" (gezeigt werden die ersten {FindingsShown})") : "");
            var sand = (Brush)FindResource("Sand");
            Findings.ItemsSource = ways.Select(w => new FindingRow(w.Title, w.Why, L.T("Wegenetz"), sand, w.At) { Way = w }).Concat(found.Select(f => new FindingRow(f.Title, f.Why,
                f.Severity switch { Severity.Error => L.T("Fehler"), Severity.Warning => L.T("Warnung"), _ => L.T("Hinweis") },
                f.Severity switch { Severity.Error => new SolidColorBrush(Color.FromRgb(0xE5, 0x6B, 0x5C)), Severity.Warning => (Brush)FindResource("Sand"), _ => (Brush)FindResource("Faint") },
                f.At))).Take(FindingsShown).ToList();
        });
    }

    private async void OnMendWay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FindingRow { Way: { } way }) return;
        if (!Ready) return;
        try { _session.MendWay(way); }
        catch (Exception problem) { _ = ShowError(problem.Message); return; }
        await Redraw();
        await ShowFindings();
    }

    private async void OnIgnoreWay(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FindingRow { Way: { } way }) return;
        _session.IgnoreWay(way);
        await ShowFindings();
    }

    private async void OnCheckAgain(object sender, RoutedEventArgs e) => await ShowFindings();

    private void OnShowFinding(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FindingRow { At: { } at } || _session.Model is not { } model) return;
        var spot = new Point(0.5 + at.X / model.Size, 0.5 + at.Y / model.Size);
        Tabs.SelectedItem = PageEditor;
        _selected = null;
        _spot = spot;
        // only after the editor has its size
        Dispatcher.BeginInvoke(() =>
        {
            const double zoom = 3;
            Show(new Matrix(zoom, 0, 0, zoom, Map.ActualWidth / 2 - zoom * spot.X * Map.ActualWidth, Map.ActualHeight / 2 - zoom * spot.Y * Map.ActualHeight));
        }, DispatcherPriority.ContextIdle);
    }

    private async void OnBlueprint(object sender, RoutedEventArgs e) => await Export(_session.BlueprintTarget, _session.ExportBlueprint);
}
