using PdaStudio.Text;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using PdaStudio.Core;
using PdaStudio.Render;
using Path = System.IO.Path;

namespace PdaStudio.App;

public partial class MainWindow
{
    private static readonly (MapLayer Layer, string Name)[] LayerNames =
    [
        (MapLayer.Fields, L.T("Felder")), (MapLayer.Roads, L.T("Straßen")), (MapLayer.Paths, L.T("Wege und Hofflächen")), (MapLayer.Water, L.T("Wasser")),
        (MapLayer.Forest, L.T("Wald und Bäume")), (MapLayer.Buildings, L.T("Gebäude und Objekte")), (MapLayer.Relief, L.T("Gelände-Schattierung")),
        (MapLayer.Labels, L.T("Eigene Beschriftungen")),
    ];
    private static readonly (string Key, string Name)[] ColorNames =
    [
        ("land", L.T("Land")), ("feldfarben", L.T("Felder (eine Farbe)")), ("wald", L.T("Wald")), ("wasser", L.T("Wasser")), ("strasse", L.T("Straßen")),
        ("feldweg", L.T("Feldwege")), ("hofflaeche", L.T("Hofflächen")),
    ];
    private static readonly string[] Swatches =
    [
        "#F4F1E8", "#D9D4C4", "#B9B6AE", "#8C8A84", "#5F615C", "#3A3D38", "#1F211E", "#FFFFFF",
        "#EBD9A0", "#D8B45A", "#C9A45F", "#A8793F", "#825C36", "#5E4228", "#C66B3D", "#A63D2F",
        "#D5E3A8", "#AFC774", "#8FAE5A", "#6F9145", "#4F7537", "#38592B", "#27401F", "#7FA98B",
        "#CFE6F2", "#9CCBE8", "#6AAAD8", "#4489C0", "#2F6A9C", "#2B5263", "#1D3A52", "#6B7FB0",
    ];

    private bool _again;                                    // redraw once more when the running one is done
    private Popup? _colorPopup;
    private Session.Hit? _selected;
    private (string Key, int Number)? _field;
    private Point? _pan;                                    // where the map is being dragged from
    private (Session.Hit Hit, Point Start, Point Now)? _move;   // a symbol or label being dragged, in map fractions
    private DispatcherTimer? _sliderTimer;
    private readonly Dictionary<MapLayer, CheckBox> _layers = [];
    private readonly Dictionary<string, Rectangle> _colorBoxes = [];

    private bool Ready => _session?.Model is not null;   // sliders report while the window is still being built

    private void BuildEditor()
    {
        foreach (var (layer, name) in LayerNames)
        {
            var box = new CheckBox { Content = name };
            box.Click += async (_, _) => await Apply(e =>
            {
                if (box.IsChecked == true) e.HiddenLayers.Remove(layer);
                else e.HiddenLayers.Add(layer);
            });
            _layers[layer] = box;
            LayerList.Children.Add(box);
        }
        foreach (var (key, name) in ColorNames)
        {
            var swatch = new Rectangle { Width = 32, Height = 16, RadiusX = 4, RadiusY = 4 };
            var button = new Button { Content = swatch, Padding = new Thickness(6, 0, 6, 0), MinHeight = 28, Margin = new Thickness(0, 0, 0, 4),
                                      HorizontalAlignment = HorizontalAlignment.Right, ToolTip = L.F($"{name} ändern") };
            button.Click += (_, _) => PickColor(button, key);
            var row = new DockPanel();
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            _colorBoxes[key] = swatch;
            ColorList.Children.Add(row);
        }
        foreach (var kind in Enum.GetValues<PlaceKind>())
        {
            Kind.Items.Add(MapAnalyzer.NameOf(kind));
            NewKind.Items.Add(MapAnalyzer.NameOf(kind));
        }
        NewKind.SelectedIndex = 0;
        foreach (var font in new[] { L.T("Wie im Stil"), "Segoe UI", "Arial", "Bahnschrift", "Calibri", "Verdana", "Georgia" }) Fonts.Items.Add(font);
    }

    /// <summary>Sets all editor controls from the project.</summary>
    private void FillEditor()
    {
        var p = _session.Project;
        var edits = p.Edits;

        Styles.Items.Clear();
        foreach (var name in MapStyle.Presets.Keys) Styles.Items.Add(name);
        if (!MapStyle.Presets.ContainsKey(p.Style)) Styles.Items.Add(p.Style);
        Styles.SelectedItem = Styles.Items.Cast<string>().First(n => n.Equals(p.Style, StringComparison.OrdinalIgnoreCase));

        foreach (var (layer, box) in _layers) box.IsChecked = edits.Shows(layer);
        MapStyle style;
        try { style = edits.Apply(MapStyle.Load(p.Style)); }
        catch (Exception) { style = MapStyle.Presets["agrar"]; }       // the mistake is reported when drawing
        foreach (var (key, box) in _colorBoxes) box.Fill = Brush(style.ColorOf(key));
        SymbolSize.Value = edits.SymbolSize;
        NumberSize.Value = edits.NumberSize;
        RoadLine.Value = edits.RoadLine;
        FieldLine.Value = edits.FieldLine;
        Textures.IsChecked = edits.Textures;
        void Show(OwnTexture? own, TextBlock name, Button clear, Slider size)
        {
            name.Text = own is null ? L.T("Keine eigene Textur.") : L.F($"{own.Name} · Kachel {own.Metres:0} m");
            name.ToolTip = own?.File;
            clear.IsEnabled = size.IsEnabled = own is not null;
            size.Value = own?.Metres ?? 8;
        }
        Show(edits.RoadTexture, RoadTextureName, RoadTextureClear, RoadTextureMetres);
        Show(edits.TrackTexture, TrackTextureName, TrackTextureClear, TrackTextureMetres);
        Fonts.SelectedItem = edits.Font is { } font && Fonts.Items.Contains(font) ? font : L.T("Wie im Stil");

        UndoButton.IsEnabled = _session.CanUndo;
        ToolArea.IsEnabled = p.Generated;
        if (!p.Generated && AreaTool) ToolSelect.IsChecked = true;
        bool hidden = (!p.ExportSymbols && (edits.Places.Count > 0 || edits.AddedPlaces.Count > 0))
                      || (!p.ExportFieldNumbers && edits.Fields.Values.Any(f => f.Number is not null));
        EditHint.Text = L.T("Du hast Symbole oder Feldnummern bearbeitet. Im Bild erscheinen sie nur, wenn du den Schalter oben einschaltest.");
        EditHint.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    // ---------------------------------------------------------------- changes

    /// <summary>A correction by the user: remember it, save and redraw.</summary>
    private async Task Apply(Action<MapEdits> change)
    {
        if (!Ready) return;
        _session.Edit(change);
        await Redraw();
    }

    private async Task Redraw()
    {
        bool filling = _filling;
        _filling = true;
        FillEditor();
        _filling = filling;
        if (!Ready) return;
        if (_busy) { _again = true; return; }
        var watch = Stopwatch.StartNew();
        await Run(L.T("Karte wird neu gezeichnet …"), Draw, blockAll: false);
        _lastDraw = watch.Elapsed;
    }

    private TimeSpan _lastDraw;

    private async void OnStyle(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Styles.SelectedItem is not string style) return;
        _session.Project.Style = style;
        await Changed();
    }

    private async Task Changed()
    {
        if (_session.ProjectPath is null) return;      // nothing open: nothing to draw or save
        _session.Save();
        await Redraw();
    }

    private async void OnTextures(object sender, RoutedEventArgs e)
    {
        bool on = Textures.IsChecked == true;
        await Apply(x => x.Textures = on);
    }

    private async void OnOption(object sender, RoutedEventArgs e)
    {
        var p = _session.Project;
        bool preview = sender == Numbers || sender == Borders || sender == Symbols;
        p.FieldNumbers = Numbers.IsChecked == true;
        p.FarmlandBorders = Borders.IsChecked == true;
        p.Symbols = Symbols.IsChecked == true;
        p.ExportFieldNumbers = ExportNumbers.IsChecked == true;
        p.ExportSymbols = ExportSymbols.IsChecked == true;
        if (preview) await Changed();
        else
        {
            _session.Save();
            _filling = true;
            FillEditor();
            _filling = false;
        }
    }

    private async void OnStyleFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("Stil-Datei (*.json)|*.json") };
        if (dialog.ShowDialog(this) != true) return;
        await Run(L.T("Stil wird geladen …"), async () =>
        {
            MapStyle.Load(dialog.FileName);     // report mistakes before taking it over
            _session.Project.Style = dialog.FileName;
            Fill();
            await Draw();
        });
    }

    private async void OnStyleTemplate(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = L.T("Stil-Datei (*.json)|*.json"), FileName = "mein-stil.json" };
        if (dialog.ShowDialog(this) != true) return;
        await Run(L.T("Vorlage wird geschrieben …"), async () =>
        {
            var current = _session.Project.Style;
            File.WriteAllText(dialog.FileName, MapStyle.Template(MapStyle.Presets.ContainsKey(current) ? current : "agrar"));
            _session.Project.Style = dialog.FileName;
            Fill();
            await Draw();
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{dialog.FileName}\""));
        });
    }

    private async void OnReload(object sender, RoutedEventArgs e) => await Changed();

    private void PickColor(Button owner, string key)
    {
        if (!Ready) return;
        var popup = new Popup { PlacementTarget = owner, Placement = PlacementMode.Left, StaysOpen = false, AllowsTransparency = true };
        async Task Set(string? color)
        {
            popup.IsOpen = false;
            await Apply(e =>
            {
                if (color is null) e.Colors.Remove(key);
                else e.Colors[key] = color;
            });
        }

        var grid = new UniformGrid { Columns = 8 };
        foreach (var color in Swatches)
        {
            var swatch = new Border { Width = 24, Height = 24, Margin = new Thickness(2), Background = Brush(color), BorderBrush = (Brush)FindResource("Surface3"),
                                      BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand, ToolTip = color };
            swatch.MouseLeftButtonUp += async (_, _) => await Set(color);
            grid.Children.Add(swatch);
        }
        var hex = new TextBox { Width = 90, ToolTip = L.T("Eigene Farbe wie #3A7BD5, dann Enter") };
        hex.KeyDown += async (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            var text = hex.Text.Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            if (text.Length == 7 && int.TryParse(text[1..], NumberStyles.HexNumber, null, out var ignored)) await Set(text.ToUpperInvariant());
            else Status.Text = L.T("Eine Farbe sieht so aus: #3A7BD5");
        };
        var standard = new Button { Content = L.T("Standard"), Margin = new Thickness(8, 0, 0, 0) };   // back to the style's colour
        standard.Click += async (_, _) => await Set(null);
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 0) };
        line.Children.Add(new TextBlock { Text = L.T("Eigene: "), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(hex);
        line.Children.Add(standard);
        var panel = new StackPanel();
        panel.Children.Add(grid);
        panel.Children.Add(line);
        var box = new Border { Child = panel, Background = (Brush)FindResource("Surface2"), BorderBrush = (Brush)FindResource("Surface3"), BorderThickness = new Thickness(1),
                               CornerRadius = new CornerRadius(8), Padding = new Thickness(10) };
        System.Windows.Documents.TextElement.SetForeground(box, (Brush)FindResource("Text"));
        popup.Child = box;
        popup.PopupAnimation = PopupAnimation.Fade;
        _colorPopup = popup;
        popup.IsOpen = true;
    }

    private async void OnResetColors(object sender, RoutedEventArgs e) => await Apply(x => x.Colors.Clear());

    private async void OnTextureFile(object sender, RoutedEventArgs e)
    {
        if (!Ready) return;
        bool road = (string)((Button)sender).Tag == "road";
        var dialog = new OpenFileDialog { Filter = L.T("Texturen (*.dds;*.png;*.jpg;*.bmp;*.webp)|*.dds;*.png;*.jpg;*.jpeg;*.bmp;*.webp") };
        if (dialog.ShowDialog(this) != true) return;
        OwnTexture own;
        try { own = OwnTexture.FromFile(dialog.FileName); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await ShowError(error.Message);
            return;
        }
        await Apply(x => { if (road) x.RoadTexture = own; else x.TrackTexture = own; });
    }

    private async void OnTextureClear(object sender, RoutedEventArgs e)
    {
        bool road = (string)((Button)sender).Tag == "road";
        await Apply(x => { if (road) x.RoadTexture = null; else x.TrackTexture = null; });
    }

    private void OnSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_filling || !Ready) return;
        // wait until the slider rests, so that not every step is drawn
        _sliderTimer?.Stop();
        _sliderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _sliderTimer.Tick += async (_, _) =>
        {
            _sliderTimer!.Stop();
            float Value(Slider s) => (float)Math.Round(s.Value, 2);
            var label = _selected?.Label;
            float symbol = Value(SymbolSize), number = Value(NumberSize), road = Value(RoadLine), field = Value(FieldLine), size = Value(LabelSize);
            float roadTile = MathF.Round(Value(RoadTextureMetres)), trackTile = MathF.Round(Value(TrackTextureMetres));
            await Apply(x =>
            {
                (x.SymbolSize, x.NumberSize, x.RoadLine, x.FieldLine) = (symbol, number, road, field);
                if (x.RoadTexture is { } a) a.Metres = roadTile;
                if (x.TrackTexture is { } b) b.Metres = trackTile;
                if (label is not null && x.Labels.FirstOrDefault(l => l.Id == label) is { } own) own.Size = size;
            });
        };
        _sliderTimer.Start();
    }

    private async void OnFont(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Fonts.SelectedItem is not string font) return;
        await Apply(x => x.Font = font == L.T("Wie im Stil") ? null : font);
    }

    private async void OnUndo(object sender, RoutedEventArgs e) => await Undo();

    private async Task Undo()
    {
        if (_busy || !_session.CanUndo) return;
        var materials = Materials_();
        _session.Undo();
        Select(null);
        if (materials != Materials_()) await Reanalyze();
        else await Redraw();

        string Materials_() => string.Join(";", _session.Project.Edits.Materials.OrderBy(m => m.Key).Select(m => m.Key + "=" + m.Value));
    }

    /// <summary>After a change of materials the map has to be read again; zoom and position stay.</summary>
    private Task Reanalyze() => Run(L.T("Map wird neu eingelesen …"), async () =>
    {
        Fill();
        await AnalyzeAndDraw();
    });

    // ---------------------------------------------------------------- materials

    private void FillMaterials(MapModel? model)
    {
        if (model is null) { Materials.ItemsSource = null; return; }
        var assigned = _session.Project.Edits.Materials;
        var rows = new List<MaterialRow>();
        var seen = new HashSet<string>();
        void Add(IEnumerable<KeyValuePair<string, float>> materials, string what)
        {
            foreach (var (name, area) in materials.OrderByDescending(m => m.Value))
                if (seen.Add(name))
                    rows.Add(new MaterialRow
                    {
                        Name = name,
                        Info = area > 0 ? $"{what}, {area:N0} m²" : what,
                        Choice = assigned.TryGetValue(name, out var kind) ? MaterialRow.ChoiceOf(kind) : L.T("Automatisch"),
                    });
        }
        Add(assigned.Keys.Select(k => KeyValuePair.Create(k, 0f)), L.T("von dir zugeordnet"));
        Add(model.Report.UnclassifiedMaterials, L.T("nicht erkannt"));
        Add(model.Report.RoadMaterials, L.T("als Straße erkannt"));
        Add(model.Report.TrackMaterials, L.T("als Feldweg erkannt"));
        Add(model.Report.WaterMaterials, L.T("als Wasser erkannt"));
        Materials.ItemsSource = rows;
    }

    private async void OnApplyMaterials(object sender, RoutedEventArgs e)
    {
        if (!Ready || _busy || Materials.ItemsSource is not List<MaterialRow> rows) return;
        var before = _session.CanUndo;
        var changed = false;
        _session.Edit(x =>
        {
            foreach (var row in rows)
            {
                var kind = MaterialRow.KindOf(row.Choice);
                if (kind is { } chosen && (!x.Materials.TryGetValue(row.Name, out var old) || old != chosen)) { x.Materials[row.Name] = chosen; changed = true; }
                else if (kind is null && x.Materials.Remove(row.Name)) changed = true;
            }
        });
        if (changed) await Reanalyze();
        else Status.Text = L.T("Es wurde nichts geändert.");
    }

    // ---------------------------------------------------------------- selection

    private void Select(Session.Hit? hit)
    {
        _selected = hit;
        _field = null;
        _road = null;
        _item = null;
        _areaDrag = null;
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        if (_selected is { } old)
        {
            // the symbol may have moved or be gone after a change
            var model = _session.Model;
            if (old.Label is { } id)
            {
                var label = _session.Project.Edits.Labels.FirstOrDefault(l => l.Id == id);
                _selected = label is null || model is null ? null : old with { X = 0.5 + label.X / model.Size, Y = 0.5 + label.Z / model.Size };
            }
            else _selected = _session.SymbolHits().FirstOrDefault(h => h.Places.Contains(old.Places[0]));
        }

        bool filling = _filling;
        _filling = true;
        SymbolPanel.Visibility = LabelPanel.Visibility = FieldPanel.Visibility = Visibility.Collapsed;
        NewSymbolPanel.Visibility = ToolSymbol.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SelectHint.Text = ToolLabel.IsChecked == true ? L.T("Klicke auf die Karte, um eine Beschriftung zu setzen.")
            : ToolSymbol.IsChecked == true ? L.T("Klicke auf die Karte, um ein Symbol zu setzen.")
            : ToolField.IsChecked == true ? L.T("Klicke auf ein Feld, um seine Nummer zu ändern oder es auszublenden.")
            : AreaTool ? L.T("Klicke auf ein Gebäude, Feld, Gewässer oder einen Wald zum Ändern. Ziehen verschiebt, Entf löscht.")
            : L.T("Klicke auf ein Symbol oder eine Beschriftung. Ziehen verschiebt, Entf löscht. Mausrad vergrößert.");
        SelectHint.Visibility = _selected is null && _field is null ? Visibility.Visible : Visibility.Collapsed;

        if (_selected is { Label: { } labelId })
        {
            var label = _session.Project.Edits.Labels.First(l => l.Id == labelId);
            LabelPanel.Visibility = Visibility.Visible;
            if (LabelText.Text != label.Text) LabelText.Text = label.Text;
            LabelSize.Value = label.Size;
        }
        else if (_selected is { } symbol && _session.Model is { } model)
        {
            var places = _session.Project.Edits.PlacesOf(model).Where(p => symbol.Places.Contains(p.Key)).Select(p => p.Place).ToList();
            SymbolPanel.Visibility = Visibility.Visible;
            SymbolName.Text = places.Count > 1 ? L.F($"{places[0].Name} und {places.Count - 1} weitere") : places.FirstOrDefault()?.Name ?? "";
            Kind.SelectedItem = MapAnalyzer.NameOf(symbol.Kind);
            FillPlaceIcon(symbol);
        }
        if (_field is { } field)
        {
            FieldPanel.Visibility = Visibility.Visible;
            var edit = _session.Project.Edits.Fields.GetValueOrDefault(field.Key);
            FieldTitle.Text = L.F($"Feld {edit?.Number ?? field.Number}");
            FieldNumber.Text = (edit?.Number ?? field.Number).ToString();
            FieldHidden.IsChecked = edit?.Hidden == true;
        }
        _filling = filling;
        // what was clicked is shown, also if another page of the panel was open
        RefreshRoadPanel();
        RefreshAreaPanel();
        if (_selected is not null || _field is not null || _road is not null || _item is not null || AreaTool) SegSelect.IsChecked = true;
        PlaceMarker();
    }

    private void PlaceMarker()
    {
        DrawRoads();
        var spot = _move is { } m ? new Point(m.Hit.X + m.Now.X - m.Start.X, m.Hit.Y + m.Now.Y - m.Start.Y)
                   : _selected is { } s ? new Point(s.X, s.Y) : _spot;
        if (spot is not { } at || Map.ActualWidth == 0) { Marker.Visibility = Visibility.Collapsed; return; }
        var screen = Map.TranslatePoint(new Point(at.X * Map.ActualWidth, at.Y * Map.ActualHeight), View);
        Canvas.SetLeft(Marker, screen.X - Marker.Width / 2);
        Canvas.SetTop(Marker, screen.Y - Marker.Height / 2);
        Marker.Visibility = Visibility.Visible;
    }

    private void OnViewSize(object sender, SizeChangedEventArgs e) => Dispatcher.BeginInvoke(() => { PlaceMarker(); ShowScale(); }, DispatcherPriority.Loaded);

    private void OnTool(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;           // raised while the window is still being built
        _draft.Clear();
        (_drawing, _shape, _spots) = (null, [], []);
        _problem = [];
        Select(null);
        if (RoadTool || RoundTool) SegSelect.IsChecked = true;
        DrawRoads();
        if (ToolSymbol.IsChecked == true && Symbols.IsChecked != true) { Symbols.IsChecked = true; OnOption(Symbols, e); }
        if (ToolField.IsChecked == true && Numbers.IsChecked != true) { Numbers.IsChecked = true; OnOption(Numbers, e); }
    }

    private async void OnKind(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _selected is not { Label: null } symbol || Kind.SelectedIndex < 0) return;
        var kind = Enum.GetValues<PlaceKind>()[Kind.SelectedIndex];
        if (kind == symbol.Kind) return;
        await Apply(x => { foreach (var key in symbol.Places) x.ChangeKind(key, kind); });
    }

    private async void OnNameToLabel(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Label: null } symbol || _session.Model is not { } model) return;
        var place = _session.Project.Edits.PlacesOf(model).First(p => p.Key == symbol.Places[0]).Place;
        var label = new LabelEdit { Text = place.Name, X = place.Position.X, Z = place.Position.Y + model.Size / 70 };
        await Apply(x => x.Labels.Add(label));
    }

    private async void OnDelete(object sender, RoutedEventArgs e) => await Delete();

    private async Task Delete()
    {
        if (_selected is not { } hit) return;
        Select(null);
        await Apply(x =>
        {
            if (hit.Label is { } id) x.Labels.RemoveAll(l => l.Id == id);
            else foreach (var key in hit.Places) x.RemovePlace(key);
        });
    }

    private async void OnLabelText(object sender, RoutedEventArgs e)
    {
        if (_filling || _selected?.Label is not { } id) return;
        var text = LabelText.Text.Trim();
        if (text.Length == 0) return;
        await Apply(x => { if (x.Labels.FirstOrDefault(l => l.Id == id) is { } label) label.Text = text; });
    }

    private async void OnFieldNumber(object sender, RoutedEventArgs e)
    {
        if (_filling || _field is not { } field) return;
        if (!int.TryParse(FieldNumber.Text.Trim(), out var number) || number < 0) { Status.Text = L.T("Bitte eine Zahl eingeben."); return; }
        await Apply(x => SetField(x, field, number, x.Fields.GetValueOrDefault(field.Key)?.Hidden == true));
        RefreshSelection();
    }

    private async void OnFieldHidden(object sender, RoutedEventArgs e)
    {
        if (_field is not { } field) return;
        bool hidden = FieldHidden.IsChecked == true;
        await Apply(x => SetField(x, field, x.Fields.GetValueOrDefault(field.Key)?.Number ?? field.Number, hidden));
    }

    private static void SetField(MapEdits edits, (string Key, int Number) field, int number, bool hidden)
    {
        if (number == field.Number && !hidden) edits.Fields.Remove(field.Key);
        else edits.Fields[field.Key] = new FieldEdit { Number = number == field.Number ? null : number, Hidden = hidden };
    }

    private void OnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender == LabelText) OnLabelText(sender, e);
        else OnFieldNumber(sender, e);
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (Dialog.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Answer(false); }
            return;
        }
        if (Tabs.SelectedItem != PageEditor || Keyboard.FocusedElement is TextBox) return;
        if (await RoadKey(e)) return;
        if (await ShapeKey(e)) return;
        if (e.Key == Key.Delete && _item is not null) { e.Handled = true; await DeleteArea(); return; }
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; await Undo(); }
        else if (e.Key == Key.Delete && _selected is not null) { e.Handled = true; await Delete(); }
    }

    // ---------------------------------------------------------------- mouse

    /// <summary>A point of the view as fractions of the map picture.</summary>
    private Point OnMap(Point view)
    {
        var at = View.TranslatePoint(view, Map);
        return new Point(at.X / Map.ActualWidth, at.Y / Map.ActualHeight);
    }

    private async void OnDown(object sender, MouseButtonEventArgs e)
    {
        _spot = null;
        Keyboard.ClearFocus();          // a text being typed is taken over first
        View.CaptureMouse();
        await Down(e.GetPosition(View), e.ClickCount);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        ShowCoordinates(e.GetPosition(View));
        Moved(e.GetPosition(View));
    }

    private async void OnUp(object sender, MouseButtonEventArgs e)
    {
        View.ReleaseMouseCapture();
        await Up(e.GetPosition(View));
    }

    private async Task Down(Point view, int clicks = 1)
    {
        if (!Ready || Map.Source is null) { return; }
        var at = OnMap(view);
        bool inside = at.X is >= 0 and <= 1 && at.Y is >= 0 and <= 1;
        var model = _session.Model!;

        if (await RoadDown(view, at, inside, clicks)) return;
        if (await ShapeDown(at, inside, clicks)) return;
        if (AreaDown(view, at, inside, clicks)) return;
        if (inside && ToolLabel.IsChecked == true)
        {
            var label = new LabelEdit { Text = L.T("Neue Beschriftung"), X = _session.WorldOf(at.X), Z = _session.WorldOf(at.Y) };
            _selected = new Session.Hit([], label.Id, default, at.X, at.Y);
            _session.Edit(x => { x.HiddenLayers.Remove(MapLayer.Labels); x.Labels.Add(label); });
            ToolSelect.IsChecked = true;                  // clears the selection ...
            _selected = new Session.Hit([], label.Id, default, at.X, at.Y);
            await Redraw();                               // ... which is set again here
            LabelText.Focus();
            LabelText.SelectAll();
            return;
        }
        if (inside && ToolSymbol.IsChecked == true)
        {
            var kind = Enum.GetValues<PlaceKind>()[NewKind.SelectedIndex];
            var place = new AddedPlace { Kind = kind, Name = MapAnalyzer.NameOf(kind), X = _session.WorldOf(at.X), Z = _session.WorldOf(at.Y) };
            await Apply(x => x.AddedPlaces.Add(place));
            _selected = _session.SymbolHits().FirstOrDefault(h => h.Places.Contains(place.Id));
            RefreshSelection();
            return;
        }
        if (inside && ToolField.IsChecked == true)
        {
            _field = _session.FieldAt(at.X, at.Y);
            _selected = null;
            RefreshSelection();
            if (_field is not null) return;
        }
        if (inside && ToolSelect.IsChecked == true)
        {
            var hit = _session.HitTest(at.X, at.Y);
            Select(hit);
            if (hit is not null) { _move = (hit, at, at); return; }
            if (RoadAt(view) is { } under) { _road = under.Road; RefreshSelection(); DrawRoads(); return; }
            // the pointer picks everything: a building, field, wood or water changes over to their tool
            float reach = (float)(RoadReach / Math.Max(1e-6, Map.ActualWidth * Map.RenderTransform.Value.M11) * model.Size);
            if (_session.Project.Generated && AreaAt(World(at), reach) is { } found)
            {
                ToolArea.IsChecked = true;
                _item = found;
                RefreshSelection();
                DrawRoads();
                return;
            }
            DrawRoads();
        }
        _pan = view;
    }

    private void Moved(Point view)
    {
        if (RoadMoved(view) || AreaMoved(view)) return;
        if (_move is { } move)
        {
            _move = (move.Hit, move.Start, OnMap(view));
            PlaceMarker();
        }
        else if (_pan is { } last)
        {
            var matrix = Map.RenderTransform.Value;
            matrix.Translate(view.X - last.X, view.Y - last.Y);
            _pan = view;
            Show(matrix);
        }
    }

    private async Task Up(Point view)
    {
        _pan = null;
        if (await RoadUp() || await AreaUp()) return;
        if (_move is not { } move || _session.Model is not { } model) return;
        _move = null;
        var now = OnMap(view);
        var from = Map.TranslatePoint(new Point(move.Start.X * Map.ActualWidth, move.Start.Y * Map.ActualHeight), View);
        if ((view - from).Length < 4) { PlaceMarker(); return; }          // a click, not a drag
        // the mouse's way is added to the true position: a symbol may be drawn a little beside it
        float dx = (float)((now.X - move.Start.X) * model.Size), dz = (float)((now.Y - move.Start.Y) * model.Size);
        var places = _session.Project.Edits.PlacesOf(model).Where(p => move.Hit.Places.Contains(p.Key)).ToList();
        _session.Edit(x =>
        {
            if (move.Hit.Label is { } id && x.Labels.FirstOrDefault(l => l.Id == id) is { } label) (label.X, label.Z) = (label.X + dx, label.Z + dz);
            foreach (var (key, place) in places) x.MovePlace(key, place.Position.X + dx, place.Position.Y + dz);
        });
        _selected = move.Hit with { X = move.Hit.X + dx / model.Size, Y = move.Hit.Y + dz / model.Size };
        PlaceMarker();
        await Redraw();
    }

    // ---------------------------------------------------------------- zoom

    private void ResetView()
    {
        Map.RenderTransform = Transform.Identity;
        Dispatcher.BeginInvoke(() => { PlaceMarker(); ShowScale(); }, DispatcherPriority.Loaded);
    }

    private void OnFit(object sender, RoutedEventArgs e) => ResetView();

    /// <summary>Applies zoom and shift, but never lets the middle of the view leave the map.</summary>
    private void Show(Matrix matrix)
    {
        double halfX = Map.ActualWidth / 2, halfY = Map.ActualHeight / 2;
        matrix.OffsetX = Math.Clamp(matrix.OffsetX, Math.Min(halfX, halfX - matrix.M11 * Map.ActualWidth), halfX);
        matrix.OffsetY = Math.Clamp(matrix.OffsetY, Math.Min(halfY, halfY - matrix.M22 * Map.ActualHeight), halfY);
        Map.RenderTransform = new MatrixTransform(matrix);
        PlaceMarker();
        ShowScale();
    }

    private void OnZoom(object sender, MouseWheelEventArgs e)
    {
        if (Map.Source is null) return;
        Zoom(e.GetPosition(Map), e.Delta > 0 ? 1.25 : 0.8);
    }

    /// <summary>Zooms so that the map point <paramref name="at"/> stays where it is on screen.</summary>
    private void Zoom(Point at, double factor)
    {
        var matrix = Map.RenderTransform.Value;
        double zoom = matrix.M11 * factor;
        if (zoom < 1) { ResetView(); return; }
        if (zoom > 12) return;
        matrix.ScaleAtPrepend(factor, factor, at.X, at.Y);
        Show(matrix);
    }
}
