using PdaStudio.Text;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>One card of the dashboard or the project page.</summary>
public sealed class ProjectCard
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string Line { get; init; }
    public required string Date { get; init; }
    public Brush? Picture { get; init; }
}

/// <summary>Title bar, sidebar, page changes, dashboard, projects, settings, dialogs and short messages.</summary>
public partial class MainWindow
{
    private const double RailWide = 224, RailNarrow = 68;
    private TaskCompletionSource<bool>? _answer;
    private UiSettings _ui = new();
    private bool? _sideChoice;          // what the user chose with the button, for this run
    private List<ProjectCard> _cards = [];

    // ---------------------------------------------------------------- window

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // a maximised window without system frame reaches a little beyond the screen
    private void OnWindowState(object? sender, EventArgs e) => Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);

    private void OnWindowSize(object sender, SizeChangedEventArgs e) => FitSidebar();

    private void BuildShell()
    {
        Icon = Picture(Art.Mark, 64);
        TitleMark.Source = DropMark.Source = CreatorMark.Source = Art.Mark;
        Greeting.Text = DateTime.Now.Hour switch { < 11 => L.T("Guten Morgen"), < 18 => L.T("Guten Tag"), _ => L.T("Guten Abend") };
        AnimationsSwitch.IsChecked = _ui.Animations;
        CompactSwitch.IsChecked = _ui.CompactSidebar;
        DataFolder.Text = System.IO.Path.GetFullPath(_home);
        About.Text = L.F($"PDA Studio {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} · Kartenwerkzeug für Farming Simulator 25");
        Loaded += (_, _) => FitSidebar();
    }

    private static BitmapSource Picture(ImageSource drawing, int size)
    {
        var visual = new DrawingVisual();
        using (var c = visual.RenderOpen()) c.DrawImage(drawing, new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // ---------------------------------------------------------------- sidebar

    /// <summary>Narrow while the map needs the room or the window is small, unless the user said otherwise.</summary>
    private void FitSidebar()
    {
        if (Tabs.Template?.FindName("PART_Rail", Tabs) is not Border rail) return;
        bool tight = ActualWidth < 1280 || Tabs.SelectedItem == PageEditor || Tabs.SelectedItem == PageCreator || Tabs.SelectedItem == PageRealWorld;
        bool mini = _sideChoice ?? (_ui.CompactSidebar || tight);
        if ((Tabs.Tag as string == "mini") == mini && !double.IsNaN(rail.Width) && rail.Width == (mini ? RailNarrow : RailWide)) return;
        Tabs.Tag = mini ? "mini" : null;
        double to = mini ? RailNarrow : RailWide;
        if (_ui.Animations && IsLoaded)
        {
            var slide = new DoubleAnimation(rail.ActualWidth, to, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase(), FillBehavior = FillBehavior.Stop };
            rail.Width = to;
            rail.BeginAnimation(WidthProperty, slide);
        }
        else rail.Width = to;
    }

    private void OnSideToggle(object sender, RoutedEventArgs e)
    {
        _sideChoice = Tabs.Tag as string != "mini";
        FitSidebar();
    }

    private void OnTab(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs || _session is null) return;
        _sideChoice = null;
        FitSidebar();
        if (Tabs.SelectedItem == PageHome || Tabs.SelectedItem == PageProjects) FillDashboard();
        if (Tabs.SelectedItem == PageTerrain) _ = ShowTerrain();
        if (Tabs.SelectedItem == PageVersions) ShowVersions();
        if (Tabs.SelectedItem == PageLibrary) ShowLibrary();
        if (Tabs.SelectedItem == PageHall) ShowHall();
        if (Tabs.SelectedItem == PageStatistics) _ = ShowStatistics();
        if (Tabs.SelectedItem == PageQuality) _ = ShowFindings();
        if (Tabs.SelectedItem == PageRealWorld) { ShowRealWorld(); ShowTakeState(); }
        if (_ui.Animations && Tabs.SelectedContent is FrameworkElement page)
        {
            var time = TimeSpan.FromMilliseconds(240);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
            var shift = new TranslateTransform();
            page.RenderTransform = shift;
            if (Tabs.SelectedItem != PageEditor) shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, time) { EasingFunction = ease });
        }
        Dispatcher.BeginInvoke(() => { PlaceMarker(); ShowScale(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnGoCreator(object sender, RoutedEventArgs e) => Tabs.SelectedItem = PageCreator;
    private void OnGoEditor(object sender, RoutedEventArgs e) => Tabs.SelectedItem = PageEditor;
    private void OnGoProjects(object sender, RoutedEventArgs e) => Tabs.SelectedItem = PageProjects;

    // ---------------------------------------------------------------- dashboard and projects

    private void FillDashboard()
    {
        _cards = _session.Summaries().Select(p => new ProjectCard
        {
            Path = p.Path,
            Name = p.Name,
            Line = p.Stats is { } s ? L.F($"{s.Fields} {(s.Fields == 1 ? L.T("Feld") : L.T("Felder"))} · {s.Places} {(s.Places == 1 ? L.T("Ort") : L.T("Orte"))} · {s.SizeMetres / 1000:0.#} km") : L.T("noch nicht ausgewertet"),
            Date = p.Changed.ToString(L.T("dd.MM.yyyy, HH:mm")) + L.T(" Uhr"),
            Picture = p.Preview is { } png ? new ImageBrush(Load(png, 560)) { Stretch = Stretch.UniformToFill } : null,
        }).ToList();
        Cards.ItemsSource = _cards.Take(8).ToList();
        NoProjects.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterProjects();
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => FilterProjects();

    private void FilterProjects()
    {
        var text = Search.Text.Trim();
        var found = _cards.Where(c => text.Length == 0 || c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        ProjectList.ItemsSource = found;
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoMatches.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoMatches.Text = _cards.Count == 0 ? L.T("Noch kein Projekt. Öffne zuerst eine Map.") : L.T("Kein Projekt mit diesem Namen.");
    }

    private static BitmapImage Load(byte[] png, int width = 0)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 0) image.DecodePixelWidth = width;
        image.StreamSource = new System.IO.MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private async void OnCard(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) await Open(path);
    }

    /// <summary>
    /// The picture beside the greeting: a field map of parcels, a river and a road, fading to the left.
    /// A few parcels light up now and then, as if they were being surveyed.
    /// </summary>
    private void DrawHero()
    {
        const int columns = 9, rows = 5;
        var random = new Random(7);
        var corner = new Point[columns + 1, rows + 1];
        for (int x = 0; x <= columns; x++)
            for (int y = 0; y <= rows; y++)
                corner[x, y] = new Point(x * 66 + random.Next(-18, 19) - 8, y * 52 + random.Next(-13, 14) - 14);
        Color[] colours = [Color.FromRgb(0x9C, 0xCB, 0x6B), Color.FromRgb(0x3D, 0xD6, 0xA8), Color.FromRgb(0xE3, 0xB9, 0x68), Color.FromRgb(0x2C, 0x6B, 0x52)];
        Contours.OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black, new Point(0, 0.5), new Point(0.55, 0.5));
        int lit = 0;
        for (int x = 0; x < columns; x++)
            for (int y = 0; y < rows; y++)
            {
                var colour = colours[random.Next(colours.Length)];
                var parcel = new Polygon
                {
                    Points = [corner[x, y], corner[x + 1, y], corner[x + 1, y + 1], corner[x, y + 1]],
                    Fill = new SolidColorBrush(colour) { Opacity = 0.05 + random.NextDouble() * 0.2 },
                    Stroke = (Brush)FindResource("Surface1"), StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
                };
                Contours.Children.Add(parcel);
                if (_ui.Animations && random.Next(6) == 0)
                    parcel.Fill.BeginAnimation(System.Windows.Media.Brush.OpacityProperty, new DoubleAnimation(0.1, 0.55, TimeSpan.FromSeconds(2.4))
                    {
                        AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(lit++ * 0.9),
                    });
            }
        System.Windows.Shapes.Path Line(string data, Color colour, double width) => new()
        {
            Data = Geometry.Parse(data), Stroke = new SolidColorBrush(colour), StrokeThickness = width, StrokeEndLineCap = PenLineCap.Round,
        };
        Contours.Children.Add(Line("M90,250 C170,190 220,200 290,140 S420,90 470,40 S540,0 600,-10", Color.FromRgb(0x3A, 0x86, 0xA6), 9));
        Contours.Children.Add(Line("M60,60 C160,80 240,50 320,96 S460,190 600,170", Themes.Current["Muted"], 2.5));
        foreach (var (x, y) in new[] { (318.0, 95.0), (470.0, 180.0), (200.0, 70.0) })
        {
            var pin = new Ellipse { Width = 11, Height = 11, Fill = (Brush)FindResource("Accent"), Stroke = (Brush)FindResource("Text"), StrokeThickness = 2 };
            Canvas.SetLeft(pin, x - 5.5);
            Canvas.SetTop(pin, y - 5.5);
            Contours.Children.Add(pin);
        }
    }

    // ---------------------------------------------------------------- settings

    private void OnShowData(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_home);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{System.IO.Path.GetFullPath(_home)}\""));
    }

    private void OnUiOption(object sender, RoutedEventArgs e)
    {
        _ui.Animations = AnimationsSwitch.IsChecked == true;
        _ui.CompactSidebar = CompactSwitch.IsChecked == true;
        _ui.Save(_home);
        _sideChoice = null;
        FitSidebar();
        Contours.Children.Clear();
        DrawHero();
    }

    // ---------------------------------------------------------------- panels

    private void OnSegment(object sender, RoutedEventArgs e)
    {
        if (StylePage is null) return;          // raised while the window is still being built
        SelectionPage.Visibility = SegSelect.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LayersPage.Visibility = SegLayers.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        StylePage.Visibility = SegStyle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Side.ScrollToTop();
    }

    private GridLength _inspectorWidth = new(312);

    private void OnInspector(object sender, RoutedEventArgs e)
    {
        bool show = Inspector.Visibility != Visibility.Visible;
        if (!show) _inspectorWidth = InspectorColumn.Width;
        Inspector.Visibility = InspectorGrip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.MinWidth = show ? 272 : 0;
        InspectorColumn.Width = show ? _inspectorWidth : new GridLength(0);
        if (show && _ui.Animations) Inspector.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        Dispatcher.BeginInvoke(() => { PlaceMarker(); ShowScale(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnSavedDrawer(object sender, RoutedEventArgs e)
    {
        bool open = SavedToggle.IsChecked == true;
        SavedDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open || !_ui.Animations) return;
        SavedDrawer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        ((TranslateTransform)SavedDrawer.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase() });
    }

    // ---------------------------------------------------------------- dialogs and messages

    /// <summary>A question in the program's own look; true for the highlighted button.</summary>
    private Task<bool> Ask(string title, string text, string yes, bool canCancel = true, bool warning = false)
    {
        _answer?.TrySetResult(false);
        _answer = new TaskCompletionSource<bool>();
        DialogTitle.Text = title;
        DialogText.Text = text;
        DialogYes.Content = yes;
        DialogNo.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        DialogIcon.Data = (Geometry)FindResource(warning ? "I.Alert" : "I.Info");
        DialogIcon.Foreground = (Brush)FindResource(warning ? "Sand" : "Accent");
        Dialog.Visibility = Visibility.Visible;
        Dialog.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        Dispatcher.BeginInvoke(() => DialogYes.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
        return _answer.Task;
    }

    internal Task ShowError(string text) => Ask(L.T("Das hat nicht geklappt"), text, L.T("Verstanden"), canCancel: false, warning: true);

    private void Answer(bool yes)
    {
        Dialog.Visibility = Visibility.Collapsed;
        _answer?.TrySetResult(yes);
    }

    private void OnDialogYes(object sender, RoutedEventArgs e) => Answer(true);
    private void OnDialogNo(object sender, RoutedEventArgs e) => Answer(false);

    private void Say(string text)
    {
        ToastText.Text = text;
        var show = new DoubleAnimationUsingKeyFrames();
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(200)));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(3500)));
        show.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(4000)));
        Toast.BeginAnimation(OpacityProperty, show);
    }

    // ---------------------------------------------------------------- map readouts

    private void ShowScale()
    {
        if (_session.Model is not { } model || Map.ActualWidth == 0) { ScaleText.Text = ""; ScaleBar.Data = null; return; }
        double zoom = Map.RenderTransform.Value.M11, perMetre = Map.ActualWidth * zoom / model.Size;
        double metres = new double[] { 1000, 500, 250, 100, 50, 25, 10 }.FirstOrDefault(m => m * perMetre <= 110, 10);
        double width = metres * perMetre;
        ScaleText.Text = metres >= 1000 ? $"{metres / 1000:0} km" : $"{metres:0} m";
        ScaleBar.Data = Geometry.Parse(FormattableString.Invariant($"M0,0 L0,6 M0,3 L{width:0},3 M{width:0},0 L{width:0},6"));
        ZoomText.Text = $"{zoom * 100:0} %";
    }

    private void ShowCoordinates(Point view)
    {
        if (_session.Model is null || Map.ActualWidth == 0) { Coords.Text = "X –   Z –"; return; }
        var at = OnMap(view);
        Coords.Text = at.X is >= 0 and <= 1 && at.Y is >= 0 and <= 1 ? $"X {_session.WorldOf(at.X),6:0}   Z {_session.WorldOf(at.Y),6:0}" : "X –   Z –";
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomMiddle(1.4);
    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomMiddle(1 / 1.4);

    private void ZoomMiddle(double factor)
    {
        if (Map.Source is null) return;
        Zoom(View.TranslatePoint(new Point(View.ActualWidth / 2, View.ActualHeight / 2), Map), factor);
    }
}
