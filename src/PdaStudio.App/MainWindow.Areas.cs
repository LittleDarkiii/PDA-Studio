using PdaStudio.Text;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PdaStudio.Generator;

namespace PdaStudio.App;

/// <summary>Picking, moving, changing and removing buildings, water and woods on a generated map.</summary>
public partial class MainWindow
{
    private AreaInfo? _item;                                            // the picked element
    private (Point Start, Point Now, bool Moved)? _areaDrag;
    private DispatcherTimer? _areaTimer;

    private bool AreaTool => ToolArea.IsChecked == true;

    private (List<Vector2> Points, int Index, Point Start, bool Moved)? _vertex;      // a corner being dragged

    /// <summary>The corners of the picked element by which its line is changed; none for a building.</summary>
    private static List<Vector2> Corners(AreaInfo area)
    {
        if (area.Kind is AreaItemKind.House or AreaItemKind.Yard) return [];
        if (area.Kind == AreaItemKind.River) return [.. RoadDesigner.Controls(area.Line, 4)];
        var ring = area.Line;
        if (ring.Length <= 8) return [.. ring];
        // a ring is thinned out in two halves, or its ends would fall together
        int half = ring.Length / 2;
        return [.. RoadDesigner.Controls(ring[..(half + 1)], 4)[..^1], .. RoadDesigner.Controls([.. ring[half..], ring[0]], 4)[..^1]];
    }

    /// <summary>Takes hold of a corner of the picked element, or puts a new one on its outline.</summary>
    private bool VertexDown(Point view)
    {
        if (_item is not { } area || area.Kind is AreaItemKind.House or AreaItemKind.Yard) return false;
        var corners = Corners(area);
        int index = corners.FindIndex(p => (ScreenOf(p) - view).Length < RoadReach);
        bool added = false;
        if (index < 0)
        {
            double best = RoadReach;
            var spot = default(Vector2);
            int sides = area.Kind == AreaItemKind.River ? corners.Count - 1 : corners.Count;
            for (int i = 0; i < sides; i++)
            {
                Point a = ScreenOf(corners[i]), b = ScreenOf(corners[(i + 1) % corners.Count]);
                var (distance, on) = Nearest(view, a, b);
                if (distance >= best) continue;
                (best, index) = (distance, i + 1);
                spot = Vector2.Lerp(corners[i], corners[(i + 1) % corners.Count], (float)((on - a).Length / Math.Max(1e-6, (b - a).Length)));
            }
            if (index < 0) return false;
            corners.Insert(index, spot);
            added = true;
        }
        _vertex = (corners, index, view, added);
        DrawRoads();
        return true;
    }

    private Task<bool> Reshape(string key, List<Vector2> corners) => ChangeArea(key, e =>
    {
        e.Points = [.. corners.Select(p => new[] { p.X, p.Y })];
        (e.Dx, e.Dz, e.Scale) = (0, 0, 1);
    });

    /// <summary>Right click on a corner of the picked element takes the corner away.</summary>
    private async Task<bool> AreaRightClick(Point view)
    {
        if (!AreaTool || _busy || _item is not { } area || area.Kind is AreaItemKind.House or AreaItemKind.Yard) return false;
        var corners = Corners(area);
        int index = corners.FindIndex(p => (ScreenOf(p) - view).Length < RoadReach);
        if (index < 0 || corners.Count <= (area.Kind == AreaItemKind.River ? 2 : 3)) return false;
        corners.RemoveAt(index);
        await Reshape(area.Key, corners);
        DrawRoads();
        return true;
    }

    private string YardName(AreaInfo area) =>
        _session.Project.Edits.Areas.GetValueOrDefault(area.Key)?.Site is { } kind ? AreaDesigner.YardOf(kind).Name : L.T("Platz");

    private AreaItemKind? _drawing;                                     // what is being drawn anew
    private bool _row;                                                  // houses along a line
    private IReadOnlyList<Render.Session.HouseSpot> _spots = [];        // where houses will stand, shown before they are built

    private void PlanSpots() => _spots = _drawing switch
    {
        AreaItemKind.House => _session.PlanHouses(_shape, _row ? (float)RowSpacing.Value : 0),
        AreaItemKind.Yard => _session.PlanYards(_shape, YardKind),
        _ => [],
    };

    private static readonly SiteKind[] YardKinds = [SiteKind.Farm, SiteKind.GrainTrade, SiteKind.Fuel, SiteKind.Dealer, SiteKind.Dairy, SiteKind.Sawmill, SiteKind.Bakery];

    private SiteKind YardKind => YardKinds[Math.Max(0, YardBox.SelectedIndex)];

    private void OnYardKind(object sender, SelectionChangedEventArgs e)
    {
        if (_session is null || _filling || _busy || _drawing != AreaItemKind.Yard) return;
        RefreshSelection();
        DrawRoads();
    }

    private void OnRowSpacing(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RowSpacingText is null) return;         // raised while the window is still being built
        RowSpacingText.Text = L.F($"Abstand der Häuser: {RowSpacing.Value:0} m");
        if (_session is null || !_row || _busy) return;
        RefreshSelection();
        DrawRoads();
    }
    private List<Vector2> _shape = [];

    private async void OnDrawKind(object sender, RoutedEventArgs e)
    {
        var button = (System.Windows.Controls.Primitives.ToggleButton)sender;
        _row = (string)button.Tag == "Row";
        _drawing = button.IsChecked != true ? null : _row ? AreaItemKind.House : Enum.Parse<AreaItemKind>((string)button.Tag);
        _shape = [];
        _item = null;
        RefreshSelection();
        DrawRoads();
        await Task.CompletedTask;
    }

    /// <summary>True if the click added to what is being drawn.</summary>
    private async Task<bool> ShapeDown(Point at, bool inside, int clicks)
    {
        if (!AreaTool || _drawing is not { } kind) return false;
        if (!inside || _busy) return false;
        if (clicks > 1) return true;       // a double click sets nothing twice and builds nothing
        var spot = World(at);
        _shape.Add(spot);
        RefreshSelection();
        DrawRoads();
        return true;
    }

    private async Task AddArea(AreaItemKind kind, IReadOnlyList<Vector2> points)
    {
        await Run(L.T("Karte wird angepasst …"), async () =>
        {
            await Task.Run(() => _session.AddArea(kind, points));
            ShowModel(_session.Model);
            await Draw();
        });
        UndoButton.IsEnabled = _session.CanUndo;
        RefreshSelection();
        DrawRoads();
    }

    private async Task FinishShape()
    {
        if (_drawing is not { } kind || _busy) return;
        if (kind == AreaItemKind.Yard)
        {
            PlanSpots();
            var spots = _spots;
            var what = YardKind;
            if (spots.Count == 0) { Status.Text = L.T("Dort ist kein Platz: nicht auf Straßen, Wasser oder andere Höfe setzen."); return; }
            (_shape, _spots) = ([], []);
            await Run(L.T("Plätze werden gebaut …"), async () =>
            {
                await Task.Run(() => _session.AddYards(spots, what));
                ShowModel(_session.Model);
                await Draw();
            });
            UndoButton.IsEnabled = _session.CanUndo;
            RefreshSelection();
            DrawRoads();
            return;
        }
        if (kind == AreaItemKind.House)
        {
            // all of them at once: the ground is worked out a single time
            PlanSpots();
            var spots = _spots;
            if (spots.Count == 0) { Status.Text = L.T("Dort ist kein Platz für ein Haus: nicht auf Straßen, Wasser oder andere Häuser setzen."); return; }
            (_shape, _spots) = ([], []);
            await Run(L.F($"{spots.Count} Häuser werden gebaut …"), async () =>
            {
                await Task.Run(() => _session.AddHouses(spots));
                ShowModel(_session.Model);
                await Draw();
            });
            UndoButton.IsEnabled = _session.CanUndo;
            RefreshSelection();
            DrawRoads();
            return;
        }
        if (_shape.Count < (kind == AreaItemKind.River ? 2 : 3)) return;
        var points = _shape;
        _shape = [];
        await AddArea(kind, points);
    }

    private async Task<bool> ShapeKey(System.Windows.Input.KeyEventArgs e)
    {
        if (!AreaTool || _drawing is null) return false;
        if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; await FinishShape(); return true; }
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            if (_shape.Count == 0) _drawing = null;
            _shape = [];
        }
        else if (e.Key == System.Windows.Input.Key.Back && _shape.Count > 0) { e.Handled = true; _shape.RemoveAt(_shape.Count - 1); }
        else return false;
        RefreshSelection();
        DrawRoads();
        return true;
    }

    private async void OnShapeFinish(object sender, RoutedEventArgs e) => await FinishShape();

    private void OnShapeCancel(object sender, RoutedEventArgs e)
    {
        (_drawing, _shape, _spots) = (null, [], []);
        RefreshSelection();
        DrawRoads();
    }

    /// <summary>What lies under a spot in metres: buildings before water before woods.</summary>
    private AreaInfo? AreaAt(Vector2 at, float reach)
    {
        var all = _session.Areas();
        bool On(AreaInfo a) => a.Kind == AreaItemKind.River
            ? Enumerable.Range(0, a.Line.Length - 1).Any(i => Nearest(new Point(at.X, at.Y), new Point(a.Line[i].X, a.Line[i].Y),
                  new Point(a.Line[i + 1].X, a.Line[i + 1].Y)).Distance <= Math.Max(reach, a.Size / 2))
            : AreaDesigner.Contains(a.Line, at);
        foreach (var kind in new[] { AreaItemKind.House, AreaItemKind.Yard, AreaItemKind.Lake, AreaItemKind.River, AreaItemKind.Wood, AreaItemKind.Field })
            if (all.LastOrDefault(a => a.Kind == kind && On(a)) is { } found) return found;
        return null;
    }

    /// <summary>True if the click belonged to this tool.</summary>
    private bool AreaDown(Point view, Point at, bool inside, int clicks = 1)
    {
        if (!AreaTool) return false;
        if (!inside || _busy) return false;
        var model = _session.Model!;
        float reach = (float)(RoadReach / Math.Max(1e-6, Map.ActualWidth * Map.RenderTransform.Value.M11) * model.Size);
        if (clicks <= 1 && VertexDown(view)) return true;
        _item = AreaAt(World(at), reach);
        _areaDrag = _item is null ? null : (view, view, false);
        RefreshSelection();
        return _item is not null;       // beside everything the map is dragged
    }

    private bool AreaMoved(Point view)
    {
        if (_vertex is { } held)
        {
            if (!held.Moved && (view - held.Start).Length < 4) return true;
            held.Points[held.Index] = World(OnMap(view));
            _vertex = (held.Points, held.Index, held.Start, true);
            DrawRoads();
            return true;
        }
        if (_areaDrag is not { } drag) return false;
        if (!drag.Moved && (view - drag.Start).Length < 4) return true;
        _areaDrag = (drag.Start, view, true);
        DrawRoads();
        return true;
    }

    private async Task<bool> AreaUp()
    {
        if (_vertex is { } held)
        {
            _vertex = null;
            if (held.Moved && _item is { } picked) await Reshape(picked.Key, held.Points);
            DrawRoads();
            return true;
        }
        if (_areaDrag is not { } drag) return false;
        _areaDrag = null;
        if (drag.Moved && _item is { } area)
        {
            var by = World(OnMap(drag.Now)) - World(OnMap(drag.Start));
            await ChangeArea(area.Key, e => (e.Dx, e.Dz) = (e.Dx + by.X, e.Dz + by.Y));
        }
        DrawRoads();
        return true;
    }

    private async Task<bool> ChangeArea(string key, Action<AreaEdit> change)
    {
        bool done = false;
        await Run(L.T("Karte wird angepasst …"), async () =>
        {
            await Task.Run(() => _session.ChangeArea(key, change));
            done = true;
            ShowModel(_session.Model);
            await Draw();
        });
        _item = _session.Areas().FirstOrDefault(a => a.Key == key);
        UndoButton.IsEnabled = _session.CanUndo;
        RefreshSelection();
        return done;
    }

    private async Task DeleteArea()
    {
        if (_item is not { } area || _busy) return;
        await ChangeArea(area.Key, e => e.Removed = true);
    }

    private async void OnAreaDelete(object sender, RoutedEventArgs e) => await DeleteArea();

    private async void OnAreaReset(object sender, RoutedEventArgs e)
    {
        if (_item is not { } area || _busy) return;
        await ChangeArea(area.Key, x =>
        {
            (x.Removed, x.Dx, x.Dz, x.Turn, x.Scale) = (false, 0, 0, 0, 1);
            (x.Length, x.Depth, x.Height, x.Width) = (null, null, null, null);
            if (x.Add is null) x.Points = null;
        });
    }

    private void OnAreaSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_session is null) return;
        RefreshAreaTexts();
        if (_filling || _item is not { } area) return;
        var slider = (Slider)sender;
        _areaTimer?.Stop();
        _areaTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _areaTimer.Tick += async (_, _) =>
        {
            _areaTimer!.Stop();
            if (_item?.Key != area.Key || _busy) return;
            float value = MathF.Round((float)slider.Value, 1);
            await ChangeArea(area.Key, x =>
            {
                if (slider == AreaLength) x.Length = value;
                else if (slider == AreaDepth) x.Depth = value;
                else if (slider == AreaHeight) x.Height = value;
                else if (slider == AreaTurn) x.Turn = MathF.Round(value);
                else if (slider == AreaScale) x.Scale = MathF.Round(value) / 100;
                else x.Width = value;
            });
        };
        _areaTimer.Start();
    }

    private void RefreshAreaTexts()
    {
        if (AreaRiverText is null) return;          // raised while the window is still being built
        AreaLengthText.Text = L.F($"Länge: {AreaLength.Value:0.#} m");
        AreaDepthText.Text = L.F($"Breite: {AreaDepth.Value:0.#} m");
        AreaHeightText.Text = L.F($"Höhe: {AreaHeight.Value:0.#} m");
        AreaTurnText.Text = L.F($"Drehung: {AreaTurn.Value:0}°");
        AreaScaleText.Text = L.F($"Größe: {AreaScale.Value:0} %");
        AreaRiverText.Text = L.F($"Breite: {AreaRiver.Value:0.#} m");
    }

    private void RefreshAreaPanel()
    {
        if (_item is { } old) _item = _session.Areas().FirstOrDefault(a => a.Key == old.Key);
        AreaPanel.Visibility = _item is null ? Visibility.Collapsed : Visibility.Visible;
        AreaNew.Visibility = AreaTool ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { NewYard, NewHouse, NewRow, NewField, NewWood, NewLake, NewRiver })
            button.IsChecked = (_row && _drawing is not null ? "Row" : _drawing?.ToString()) == (string)button.Tag;
        bool lines = _drawing is not null;
        RowOptions.Visibility = _row && _drawing == AreaItemKind.House ? Visibility.Visible : Visibility.Collapsed;
        if (YardBox.Items.Count == 0)
        {
            bool was = _filling;
            _filling = true;
            foreach (var kind in YardKinds) YardBox.Items.Add(AreaDesigner.YardOf(kind).Name);
            YardBox.SelectedIndex = 0;
            _filling = was;
        }
        YardBox.Visibility = _drawing == AreaItemKind.Yard ? Visibility.Visible : Visibility.Collapsed;
        PlanSpots();
        ShapeFinish.Visibility = ShapeCancel.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
        ShapeFinish.IsEnabled = _drawing is AreaItemKind.House or AreaItemKind.Yard ? _spots.Count > 0 : _shape.Count >= (_drawing == AreaItemKind.River ? 2 : 3);
        ShapeFinish.Content = _drawing == AreaItemKind.Yard ? _spots.Count == 1 ? L.T("1 Platz bauen") : L.F($"{_spots.Count} Plätze bauen") : _drawing != AreaItemKind.House ? L.T("Fertig") : _spots.Count == 1 ? L.T("1 Haus bauen") : L.F($"{_spots.Count} Häuser bauen");
        ShapeHelp.Text = _drawing switch
        {
            null => L.T("Wähle eine Art und klicke auf die Karte."),
            AreaItemKind.Yard => L.T("Wähle die Art und klicke dorthin, wo der Platz liegen soll. Neben einer Straße rückt er an sie heran und bekommt eine Zufahrt. Enter baut alle angeklickten."),
            AreaItemKind.House when _row => L.T("Klicke eine Linie, wo die Häuser stehen sollen. Liegt sie auf einer Straße, kommen sie auf beide Seiten. Die Umrisse zeigen, was gebaut wird; Enter baut alle auf einmal."),
            AreaItemKind.House => L.T("Klicke überall dorthin, wo ein Haus stehen soll, so oft du willst. Enter baut alle auf einmal."),
            AreaItemKind.River => L.T("Klicke den Verlauf Punkt für Punkt. Enter oder „Fertig“ baut, Rücktaste nimmt den letzten Punkt zurück, Esc bricht ab."),
            _ => L.T("Klicke die Ecken rundherum. Enter oder „Fertig“ baut, Rücktaste nimmt den letzten Punkt zurück, Esc bricht ab."),
        };
        if (_item is not { } area) return;

        var edit = _session.Project.Edits.Areas.GetValueOrDefault(area.Key);
        bool filling = _filling;
        _filling = true;
        AreaTitle.Text = area.Kind switch { AreaItemKind.House => L.T("Gebäude"), AreaItemKind.Lake => L.T("See oder Teich"), AreaItemKind.River => L.T("Wasserlauf"), AreaItemKind.Field => L.T("Feld"), AreaItemKind.Yard => YardName(area), _ => L.T("Wald") };
        AreaHouse.Visibility = area.Kind is AreaItemKind.House or AreaItemKind.Yard ? Visibility.Visible : Visibility.Collapsed;
        // a yard can only be turned
        foreach (var part in new FrameworkElement[] { AreaLengthText, AreaLength, AreaDepthText, AreaDepth, AreaHeightText, AreaHeight })
            part.Visibility = area.Kind == AreaItemKind.Yard ? Visibility.Collapsed : Visibility.Visible;
        if (area.Kind == AreaItemKind.Yard) AreaTurn.Value = edit?.Turn ?? 0;
        AreaSize.Visibility = area.Kind is AreaItemKind.Lake or AreaItemKind.Wood or AreaItemKind.Field ? Visibility.Visible : Visibility.Collapsed;
        AreaWater.Visibility = area.Kind == AreaItemKind.River ? Visibility.Visible : Visibility.Collapsed;
        AreaFigure.Visibility = AreaSize.Visibility;
        AreaFigure.Text = $"{area.Size / 10000:0.00} ha";
        if (area.House is { } house)
        {
            AreaLength.Value = house.Length;
            AreaDepth.Value = house.Depth;
            AreaHeight.Value = house.Height;
            AreaTurn.Value = edit?.Turn ?? 0;
        }
        AreaScale.Value = (edit?.Scale ?? 1) * 100;
        if (area.Kind == AreaItemKind.River) AreaRiver.Value = area.Size;
        AreaReset.IsEnabled = edit is not null;
        _filling = filling;
        RefreshAreaTexts();
        SelectHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>The outline of the picked element, where it is being dragged to.</summary>
    private void DrawArea()
    {
        // what is to come, as outlines
        var (length, depth, _) = _drawing == AreaItemKind.Yard ? AreaDesigner.YardOf(YardKind) : (12f, 9f, "");
        foreach (var spot in _spots)
        {
            var (sin, cos) = MathF.SinCos(spot.Turn * MathF.PI / 180);
            Vector2 a = new Vector2(cos, sin) * (length / 2), b = new Vector2(-sin, cos) * (depth / 2);
            RoadOverlay.Children.Add(new Polygon
            {
                Points = new PointCollection(new[] { spot.At - a - b, spot.At + a - b, spot.At + a + b, spot.At - a + b }.Select(ScreenOf)),
                Stroke = (Brush)FindResource("AccentHover"), StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
            });
        }
        if (_shape.Count > 0 && (_drawing is not (AreaItemKind.House or AreaItemKind.Yard) || _row))
        {
            var corners = new PointCollection(_shape.Select(ScreenOf));
            var line = (Brush)FindResource("AccentHover");
            RoadOverlay.Children.Add(new Polyline { Points = corners, Stroke = line, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round });
            foreach (var corner in corners)
            {
                var dot = new Ellipse { Width = 9, Height = 9, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.5 };
                System.Windows.Controls.Canvas.SetLeft(dot, corner.X - 4.5);
                System.Windows.Controls.Canvas.SetTop(dot, corner.Y - 4.5);
                RoadOverlay.Children.Add(dot);
            }
        }
        if (_item is not { } area) return;
        var by = _areaDrag is { Moved: true } drag ? ScreenOf(World(OnMap(drag.Now))) - ScreenOf(World(OnMap(drag.Start))) : default;
        var points = new PointCollection(area.Line.Select(p => ScreenOf(p) + by));
        var accent = (Brush)FindResource("AccentHover");
        var handles = _vertex?.Points ?? Corners(area);
        if (_vertex is not null) points = new PointCollection(handles.Select(ScreenOf));
        Shape shape = area.Kind == AreaItemKind.River
            ? new Polyline { Points = points }
            : new Polygon { Points = points };
        (shape.Stroke, shape.StrokeThickness, shape.StrokeLineJoin) = (accent, 3, PenLineJoin.Round);
        RoadOverlay.Children.Add(shape);
        if (_areaDrag is { Moved: true }) return;
        foreach (var corner in handles.Select(ScreenOf))
        {
            var dot = new Ellipse { Width = 11, Height = 11, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.5 };
            System.Windows.Controls.Canvas.SetLeft(dot, corner.X - 5.5);
            System.Windows.Controls.Canvas.SetTop(dot, corner.Y - 5.5);
            RoadOverlay.Children.Add(dot);
        }
    }
}
