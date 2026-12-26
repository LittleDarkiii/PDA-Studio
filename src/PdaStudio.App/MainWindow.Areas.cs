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

    private AreaItemKind? _drawing;                                     // what is being drawn anew
    private List<Vector2> _shape = [];

    private async void OnDrawKind(object sender, RoutedEventArgs e)
    {
        var button = (System.Windows.Controls.Primitives.ToggleButton)sender;
        _drawing = button.IsChecked == true ? Enum.Parse<AreaItemKind>((string)button.Tag) : null;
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
        var spot = World(at);
        if (kind == AreaItemKind.House) { await AddArea(kind, [spot]); return true; }
        // the second click of a double click lands on the point the first has set
        if (clicks >= 2) { await FinishShape(); return true; }
        _shape.Add(spot);
        RefreshSelection();
        DrawRoads();
        return true;
    }

    private async Task AddArea(AreaItemKind kind, IReadOnlyList<Vector2> points)
    {
        await Run("Karte wird angepasst …", async () =>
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
        if (_drawing is not { } kind || kind == AreaItemKind.House || _busy) return;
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
        (_drawing, _shape) = (null, []);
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
        foreach (var kind in new[] { AreaItemKind.House, AreaItemKind.Lake, AreaItemKind.River, AreaItemKind.Wood, AreaItemKind.Field })
            if (all.LastOrDefault(a => a.Kind == kind && On(a)) is { } found) return found;
        return null;
    }

    /// <summary>True if the click belonged to this tool.</summary>
    private bool AreaDown(Point view, Point at, bool inside)
    {
        if (!AreaTool) return false;
        if (!inside || _busy) return false;
        var model = _session.Model!;
        float reach = (float)(RoadReach / Math.Max(1e-6, Map.ActualWidth * Map.RenderTransform.Value.M11) * model.Size);
        _item = AreaAt(World(at), reach);
        _areaDrag = _item is null ? null : (view, view, false);
        RefreshSelection();
        return _item is not null;       // beside everything the map is dragged
    }

    private bool AreaMoved(Point view)
    {
        if (_areaDrag is not { } drag) return false;
        if (!drag.Moved && (view - drag.Start).Length < 4) return true;
        _areaDrag = (drag.Start, view, true);
        DrawRoads();
        return true;
    }

    private async Task<bool> AreaUp()
    {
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
        await Run("Karte wird angepasst …", async () =>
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
        AreaLengthText.Text = $"Länge: {AreaLength.Value:0.#} m";
        AreaDepthText.Text = $"Breite: {AreaDepth.Value:0.#} m";
        AreaHeightText.Text = $"Höhe: {AreaHeight.Value:0.#} m";
        AreaTurnText.Text = $"Drehung: {AreaTurn.Value:0}°";
        AreaScaleText.Text = $"Größe: {AreaScale.Value:0} %";
        AreaRiverText.Text = $"Breite: {AreaRiver.Value:0.#} m";
    }

    private void RefreshAreaPanel()
    {
        if (_item is { } old) _item = _session.Areas().FirstOrDefault(a => a.Key == old.Key);
        AreaPanel.Visibility = _item is null ? Visibility.Collapsed : Visibility.Visible;
        AreaNew.Visibility = AreaTool ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { NewHouse, NewField, NewWood, NewLake, NewRiver })
            button.IsChecked = _drawing?.ToString() == (string)button.Tag;
        bool lines = _drawing is not null and not AreaItemKind.House;
        ShapeFinish.Visibility = ShapeCancel.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
        ShapeFinish.IsEnabled = _shape.Count >= (_drawing == AreaItemKind.River ? 2 : 3);
        ShapeHelp.Text = _drawing switch
        {
            null => "Wähle eine Art und klicke auf die Karte.",
            AreaItemKind.House => "Jeder Klick setzt ein Haus, ausgerichtet zur nächsten Straße. Danach lassen sich Größe und Drehung ändern.",
            AreaItemKind.River => "Klicke den Verlauf Punkt für Punkt. Doppelklick oder Enter baut, Rücktaste nimmt den letzten Punkt zurück, Esc bricht ab.",
            _ => "Klicke die Ecken rundherum. Doppelklick oder Enter baut, Rücktaste nimmt den letzten Punkt zurück, Esc bricht ab.",
        };
        if (_item is not { } area) return;

        var edit = _session.Project.Edits.Areas.GetValueOrDefault(area.Key);
        bool filling = _filling;
        _filling = true;
        AreaTitle.Text = area.Kind switch { AreaItemKind.House => "Gebäude", AreaItemKind.Lake => "See oder Teich", AreaItemKind.River => "Wasserlauf", AreaItemKind.Field => "Gezeichnetes Feld", _ => "Wald" };
        AreaHouse.Visibility = area.Kind == AreaItemKind.House ? Visibility.Visible : Visibility.Collapsed;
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
        if (_shape.Count > 0)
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
        Shape shape = area.Kind == AreaItemKind.River
            ? new Polyline { Points = points }
            : new Polygon { Points = points };
        (shape.Stroke, shape.StrokeThickness, shape.StrokeLineJoin) = (accent, 3, PenLineJoin.Round);
        RoadOverlay.Children.Add(shape);
    }
}
