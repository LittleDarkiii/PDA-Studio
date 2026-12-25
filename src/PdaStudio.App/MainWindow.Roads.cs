using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>The road designer: drawing, changing and removing roads on the map of the editor.</summary>
public partial class MainWindow
{
    private const double RoadReach = 9;                     // pixels within which a click means a road or a point
    private static readonly (RoadKind Kind, string Name)[] RoadKinds =
        [(RoadKind.Main, "Hauptstraße"), (RoadKind.Street, "Straße"), (RoadKind.Track, "Feldweg")];

    private readonly List<Vector2> _draft = [];             // control points of the road being drawn
    private RoadLineInfo? _road;                            // the picked road
    private (int Index, List<Vector2> Points, Point Start, bool Moved)? _handle;     // a control point being dragged
    private DispatcherTimer? _roadTimer;

    private bool RoadTool => ToolRoad.IsChecked == true;
    private bool RoundTool => ToolRound.IsChecked == true;

    private Vector2 World(Point onMap) => new(_session.WorldOf(onMap.X), _session.WorldOf(onMap.Y));

    private Point ScreenOf(Vector2 world)
    {
        float size = _session.Model!.Size;
        return Map.TranslatePoint(new Point((world.X / size + 0.5) * Map.ActualWidth, (world.Y / size + 0.5) * Map.ActualHeight), View);
    }

    private static (double Distance, Point On) Nearest(Point p, Point a, Point b)
    {
        var ab = b - a;
        double t = ab.LengthSquared < 1e-9 ? 0 : Math.Clamp(System.Windows.Vector.Multiply(p - a, ab) / ab.LengthSquared, 0, 1);
        var on = a + ab * t;
        return ((p - on).Length, on);
    }

    /// <summary>The road under a point of the view, with the spot on it in metres.</summary>
    private (RoadLineInfo Road, Vector2 On)? RoadAt(Point view)
    {
        if (_session.Model is null) return null;
        (RoadLineInfo, Vector2)? found = null;
        double best = RoadReach;
        foreach (var road in _session.Roads())
            for (int i = 0; i + 1 < road.Line.Length; i++)
            {
                Point a = ScreenOf(road.Line[i]), b = ScreenOf(road.Line[i + 1]);
                var (distance, on) = Nearest(view, a, b);
                if (distance >= best) continue;
                best = distance;
                float t = (float)((on - a).Length / Math.Max(1e-6, (b - a).Length));
                found = (road, Vector2.Lerp(road.Line[i], road.Line[i + 1], t));
            }
        return found;
    }

    private RoadEdit EditOf(string key, RoadKind kind, float? width, float radius, IEnumerable<Vector2> points) => new()
    {
        Id = key, Kind = kind, Width = width, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })],
    };

    private RoadKind ChosenKind => RoadKinds[Math.Max(0, RoadKindBox.SelectedIndex)].Kind;

    /// <summary>The chosen width, or null if it is the usual one of the kind.</summary>
    private float? ChosenWidth
    {
        get
        {
            float width = (float)Math.Round(RoadWidth.Value * 2) / 2;
            return width == new Road(ChosenKind, []).Width ? null : width;
        }
    }

    // ---------------------------------------------------------------- mouse and keys

    /// <summary>True if the click belonged to the road designer.</summary>
    private async Task<bool> RoadDown(Point view, Point at, bool inside, int clicks)
    {
        if (RoadTool || RoundTool)
        {
            if (!inside || _busy) return false;
            var spot = RoadAt(view)?.On ?? World(at);           // near a road the new one joins it
            if (RoundTool) { await BuildRoad(EditOf(Guid.NewGuid().ToString("N"), RoadKind.Street, null, (float)Math.Round(RoundRadius.Value), [spot])); return true; }
            if (clicks > 1) { await FinishDraft(); return true; }
            if (_draft.Count == 0 || Vector2.Distance(_draft[^1], spot) > 3) _draft.Add(spot);
            RefreshRoadPanel();
            DrawRoads();
            return true;
        }
        if (ToolSelect.IsChecked != true || _road is not { } road || road.Radius > 0) return false;

        // a point of the picked road is dragged; a click on its line makes a new point there
        var points = road.Controls.ToList();
        int index = points.FindIndex(p => (ScreenOf(p) - view).Length < RoadReach);
        if (index < 0)
        {
            if (RoadAt(view) is not { } hit || hit.Road.Key != road.Key) return false;
            index = SegmentOf(points, hit.On) + 1;
            points.Insert(index, hit.On);
        }
        _handle = (index, points, view, false);
        DrawRoads();
        return true;
    }

    /// <summary>Between which two control points a spot of the line lies.</summary>
    private static int SegmentOf(List<Vector2> points, Vector2 spot)
    {
        int best = 0;
        double nearest = double.MaxValue;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            var (distance, _) = Nearest(new Point(spot.X, spot.Y), new Point(points[i].X, points[i].Y), new Point(points[i + 1].X, points[i + 1].Y));
            if (distance < nearest) (nearest, best) = (distance, i);
        }
        return best;
    }

    private bool RoadMoved(Point view)
    {
        if (_handle is not { } handle) return false;
        if (!handle.Moved && (view - handle.Start).Length < 4) return true;
        handle.Points[handle.Index] = World(OnMap(view));
        _handle = (handle.Index, handle.Points, handle.Start, true);
        DrawRoads();
        return true;
    }

    private async Task<bool> RoadUp()
    {
        if (_handle is not { } handle) return false;
        _handle = null;
        if (handle.Moved && _road is { } road)
            await BuildRoad(EditOf(road.Key, road.Kind, WidthOf(road), 0, handle.Points));
        DrawRoads();
        return true;
    }

    private static float? WidthOf(RoadLineInfo road) => road.Width == new Road(road.Kind, []).Width ? null : road.Width;

    /// <summary>Right click on a point of the picked road takes the point away.</summary>
    private async Task<bool> RoadRightClick(Point view)
    {
        if (RoadTool && _draft.Count > 0) { await FinishDraft(); return true; }
        if (ToolSelect.IsChecked != true || _road is not { Radius: 0 } road || road.Controls.Length <= 2) return false;
        var points = road.Controls.ToList();
        int index = points.FindIndex(p => (ScreenOf(p) - view).Length < RoadReach);
        if (index < 0) return false;
        points.RemoveAt(index);
        await BuildRoad(EditOf(road.Key, road.Kind, WidthOf(road), 0, points));
        return true;
    }

    private async Task<bool> RoadKey(KeyEventArgs e)
    {
        if (_draft.Count > 0)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await FinishDraft(); return true; }
            if (e.Key == Key.Escape) { e.Handled = true; _draft.Clear(); }
            else if (e.Key == Key.Back) { e.Handled = true; _draft.RemoveAt(_draft.Count - 1); }
            else return false;
            RefreshRoadPanel();
            DrawRoads();
            return true;
        }
        if (e.Key == Key.Delete && _road is not null) { e.Handled = true; await DeleteRoad(); return true; }
        return false;
    }

    // ---------------------------------------------------------------- changes

    private async Task FinishDraft()
    {
        if (_draft.Count < 2) { Status.Text = "Eine Straße braucht mindestens zwei Punkte."; return; }
        var edit = EditOf(Guid.NewGuid().ToString("N"), ChosenKind, ChosenWidth, 0, _draft);
        // the points stay if the ground does not allow the road, so that they can be corrected
        if (await BuildRoad(edit)) { _draft.Clear(); RefreshRoadPanel(); DrawRoads(); }
    }

    private Task<bool> BuildRoad(RoadEdit edit) => ChangeRoad(() => _session.SetRoad(edit), edit.Id);

    private async Task DeleteRoad()
    {
        if (_road is not { } road) return;
        _road = null;
        await ChangeRoad(() => _session.RemoveRoad(road.Key), null);
    }

    private async Task<bool> ChangeRoad(Action change, string? pick)
    {
        bool done = false;
        await Run(_session.Project.Generated ? "Gelände wird an die Straße angepasst …" : "Straße wird eingezeichnet …", async () =>
        {
            await Task.Run(change);
            done = true;
            if (_session.Project.Edits.HiddenLayers.Remove(Render.MapLayer.Roads)) _session.Save();
            ShowModel(_session.Model);
            await Draw();
        });
        if (done && _road is not null && pick is not null) _road = _session.Roads().FirstOrDefault(r => r.Key == pick);
        UndoButton.IsEnabled = _session.CanUndo;
        RefreshRoadPanel();
        DrawRoads();
        return done;
    }

    private async void OnRoadKind(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _session is null) return;
        _filling = true;
        RoadWidth.Value = new Road(ChosenKind, []).Width;
        _filling = false;
        RefreshRoadTexts();
        if (_road is { } road && road.Radius == 0 && road.Kind != ChosenKind)
            await BuildRoad(EditOf(road.Key, ChosenKind, null, 0, road.Controls));
        else DrawRoads();
    }

    private void OnRoadWidth(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_session is null) return;
        RefreshRoadTexts();
        if (_filling || _road is not { Radius: 0 }) return;
        _roadTimer?.Stop();
        _roadTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _roadTimer.Tick += async (_, _) =>
        {
            _roadTimer!.Stop();
            if (_road is { Radius: 0 } road && (ChosenWidth ?? new Road(road.Kind, []).Width) != road.Width)
                await BuildRoad(EditOf(road.Key, road.Kind, ChosenWidth, 0, road.Controls));
        };
        _roadTimer.Start();
    }

    private void OnRoundRadius(object sender, RoutedPropertyChangedEventArgs<double> e) { if (_session is not null) RefreshRoadTexts(); }
    private async void OnRoadFinish(object sender, RoutedEventArgs e) => await FinishDraft();
    private async void OnRoadDelete(object sender, RoutedEventArgs e) => await DeleteRoad();

    private void OnRoadCancel(object sender, RoutedEventArgs e)
    {
        _draft.Clear();
        _road = null;
        RefreshSelection();
    }

    // ---------------------------------------------------------------- showing

    private void RefreshRoadTexts()
    {
        if (RoundText is null || RoadWidthText is null) return;
        RoadWidthText.Text = $"Breite: {Math.Round(RoadWidth.Value * 2) / 2:0.#} m";
        RoundText.Text = $"Halbmesser: {Math.Round(RoundRadius.Value):0} m";
    }

    private void RefreshRoadPanel()
    {
        if (_road is { } old) _road = _session.Roads().FirstOrDefault(r => r.Key == old.Key);
        bool drawing = RoadTool, round = RoundTool, picked = _road is not null;
        RoadPanel.Visibility = drawing || round || picked ? Visibility.Visible : Visibility.Collapsed;
        if (RoadPanel.Visibility != Visibility.Visible) return;

        bool filling = _filling;
        _filling = true;
        if (RoadKindBox.Items.Count == 0)
        {
            foreach (var (_, name) in RoadKinds) RoadKindBox.Items.Add(name);
            RoadKindBox.SelectedIndex = 1;
            RoadWidth.Value = 6;
        }
        if (_road is { } road && road.Radius == 0)
        {
            RoadKindBox.SelectedIndex = Array.FindIndex(RoadKinds, k => k.Kind == road.Kind);
            RoadWidth.Value = road.Width;
        }
        _filling = filling;
        RefreshRoadTexts();

        bool ring = _road is { Radius: > 0 };
        RoadTitle.Text = picked ? ring ? "Kreisverkehr" : "Gewählte Straße" : round ? "Neuer Kreisverkehr" : "Neue Straße";
        RoadShape.Visibility = !round && !ring ? Visibility.Visible : Visibility.Collapsed;
        RoundShape.Visibility = round ? Visibility.Visible : Visibility.Collapsed;
        RoadFinish.Visibility = drawing ? Visibility.Visible : Visibility.Collapsed;
        RoadFinish.IsEnabled = _draft.Count > 1;
        RoadCancel.Visibility = drawing && _draft.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RoadDelete.Visibility = picked ? Visibility.Visible : Visibility.Collapsed;
        SelectHint.Visibility = picked || drawing || round ? Visibility.Collapsed : SelectHint.Visibility;
        RoadHelp.Text = drawing ? "Jeder Klick setzt einen Punkt. Doppelklick, Enter oder Rechtsklick baut die Straße. Rücktaste nimmt den letzten Punkt zurück, Esc bricht ab. Nahe an einer Straße wird angeschlossen."
            : round ? "Klicke dorthin, wo der Kreisverkehr liegen soll. Straßen, die hineinlaufen, enden an seinem Rand."
            : ring ? "Entf löscht den Kreisverkehr. Zum Verschieben löschen und neu setzen."
            : "Punkte ziehen ändert den Verlauf. Ein Klick auf die Linie setzt einen neuen Punkt, Rechtsklick auf einen Punkt entfernt ihn. Entf löscht die Straße.";
        RoadNote.Text = _session.Project.Generated
            ? "Das Gelände passt sich an, über Wasser entsteht eine Brücke. Häuser und Bäume im Weg verschwinden. Felder bleiben; die Seite Qualität weist darauf hin."
            : "Auf einer vorhandenen Map ist das nur eine Planung: eine pinke Linie in der Vorschau (Feldwege gestrichelt), nicht im Export. Die Map selbst wird nicht geändert.";
    }

    private void DrawRoads()
    {
        RoadOverlay.Children.Clear();
        if (_session.Model is null || Map.ActualWidth == 0 || Tabs.SelectedItem != PageEditor) return;
        var accent = (Brush)FindResource("AccentHover");

        void Line(IEnumerable<Vector2> points) => RoadOverlay.Children.Add(new Polyline
        {
            Points = new PointCollection(points.Select(ScreenOf)), Stroke = accent, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round,
        });
        void Dot(Vector2 at)
        {
            var dot = new Ellipse { Width = 11, Height = 11, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.5 };
            var screen = ScreenOf(at);
            Canvas.SetLeft(dot, screen.X - 5.5);
            Canvas.SetTop(dot, screen.Y - 5.5);
            RoadOverlay.Children.Add(dot);
        }

        if (_handle is { } handle)
        {
            Line(RoadDesigner.Line(EditOf("", RoadKind.Street, null, 0, handle.Points)));
            foreach (var p in handle.Points) Dot(p);
        }
        else if (_road is { } road)
        {
            Line(road.Line);
            if (road.Radius == 0) foreach (var p in road.Controls) Dot(p);
        }
        if (_draft.Count > 0)
        {
            if (_draft.Count > 1) Line(RoadDesigner.Line(EditOf("", RoadKind.Street, null, 0, _draft)));
            foreach (var p in _draft) Dot(p);
        }
        DrawArea();
    }
}
