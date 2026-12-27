using PdaStudio.Text;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PdaStudio.Core;
using PdaStudio.Render;
using Path = System.IO.Path;

namespace PdaStudio.App;

/// <summary>The page with the user's own symbols and the style packages.</summary>
public partial class MainWindow
{
    private static readonly (string? Color, string Name)[] BadgeColors =
    [
        (null, L.T("Ohne Scheibe")), ("#B04834", L.T("Rot")), ("#D68F14", L.T("Orange")), ("#5C5496", L.T("Violett")), ("#28282C", L.T("Schwarz")),
        ("#805832", L.T("Braun")), ("#286EA0", L.T("Blau")), ("#348048", L.T("Grün")), ("#008C8C", L.T("Türkis")), ("#6C7076", L.T("Grau")), ("#FFFFFF", L.T("Weiß")),
    ];

    private string? _iconId;                    // the symbol being looked at
    private (string File, Package Package)? _incoming;      // a package that was opened but not taken yet

    private sealed record IconRow(CustomIcon Icon, string Name, string Line, BitmapImage? Picture);
    private sealed record TemplateRow(string File, Package Package, string Name, string Line, string Description, BitmapImage? Picture);

    private static BitmapImage? Badge(CustomIcon icon) => Thumbnail(PlaceSymbols.Preview(icon, 96), 96);

    private static string Contents(Package p) =>
        string.Join(L.T(" und "), new[] { p.Style is null ? null : L.T("Kartenstil"), p.Icons.Count == 0 ? null : p.Icons.Count == 1 ? L.T("1 Symbol") : L.F($"{p.Icons.Count} Symbole") }
            .Where(x => x is not null));

    private void ShowLibrary()
    {
        bool filling = _filling;
        _filling = true;
        if (IconColor.Items.Count == 0)
        {
            foreach (var (_, name) in BadgeColors) IconColor.Items.Add(name);
            foreach (var kind in Enum.GetValues<PlaceKind>()) IconKind.Items.Add(MapAnalyzer.NameOf(kind));
            IconKind.SelectedIndex = 0;
        }
        bool open = _session.ProjectPath is not null;

        var icons = _session.Icons.List();
        IconList.ItemsSource = icons.Select(i => new IconRow(i, i.Name, i.Category, Badge(i))).ToList();
        NoIcons.Visibility = icons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var chosen = icons.FirstOrDefault(i => i.Id == _iconId);
        IconList.SelectedIndex = chosen is null ? -1 : icons.IndexOf(chosen);
        IconEditor.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        if (chosen is not null)
        {
            IconName.Text = chosen.Name;
            IconCategory.Text = chosen.Category;
            IconScale.Value = chosen.Scale;
            IconColor.SelectedIndex = Math.Max(0, Array.FindIndex(BadgeColors, c => c.Color == chosen.Color));
            IconWhite.IsChecked = chosen.White;
            IconPreview.Source = Badge(chosen);
            var kinds = open ? _session.Project.Edits.KindIcons.Where(k => k.Value == chosen.Id && Enum.TryParse<PlaceKind>(k.Key, out _))
                .Select(k => MapAnalyzer.NameOf(Enum.Parse<PlaceKind>(k.Key))).ToList() : [];
            IconUse.Text = !open ? L.T("Zum Zuweisen zuerst eine Map oder ein Projekt öffnen.")
                : kinds.Count == 0 ? L.T("In diesem Projekt keiner Art zugewiesen. Einem einzelnen Standort gibst du es im PDA-Editor.")
                : L.T("In diesem Projekt für: ") + string.Join(", ", kinds);
            IconAssign.IsEnabled = IconUnassign.IsEnabled = open;
        }

        PackageSave.IsEnabled = open;
        var templates = _session.Templates.List();
        TemplateList.ItemsSource = templates.Select(t => new TemplateRow(t.File, t.Package, t.Package.Info.Name,
            L.F($"Version {t.Package.Info.Version}{(t.Package.Info.Author.Length > 0 ? L.T(" · von ") + t.Package.Info.Author : "")} · {Contents(t.Package)}"),
            t.Package.Info.Description, Thumbnail(t.Package.Preview, 160))).ToList();
        NoTemplates.Visibility = templates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Incoming.Visibility = _incoming is null ? Visibility.Collapsed : Visibility.Visible;
        if (_incoming is { } coming)
        {
            var info = coming.Package.Info;
            IncomingTitle.Text = info.Name;
            IncomingLine.Text = L.F($"Version {info.Version} · Autor: {(info.Author.Length > 0 ? info.Author : L.T("nicht angegeben"))} · enthält {Contents(coming.Package)}");
            IncomingText.Text = info.Description;
            IncomingPicture.Source = Thumbnail(coming.Package.Preview, 400);
            IncomingIcons.ItemsSource = coming.Package.Icons.Select(Badge).ToList();
        }
        _filling = filling;
    }

    /// <summary>Errors of a file operation are shown instead of ending the program.</summary>
    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _ = ShowError(e.Message);
        }
    }

    // ---------------------------------------------------------------- symbols

    private void OnImportIcons(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("Bilder (*.png;*.jpg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp"), Multiselect = true };
        if (dialog.ShowDialog(this) == true) ImportIcons(dialog.FileNames);
    }

    private void ImportIcons(IEnumerable<string> files)
    {
        Try(() =>
        {
            foreach (var file in files)
            {
                var icon = CustomIcon.FromImage(File.ReadAllBytes(file), Path.GetFileNameWithoutExtension(file));
                _session.Icons.Save(icon);
                _iconId = icon.Id;
            }
        });
        ShowLibrary();
    }

    private void OnIconPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || IconList.SelectedItem is not IconRow row) return;
        _iconId = row.Icon.Id;
        ShowLibrary();
    }

    private CustomIcon? ChosenIcon => _session.Icons.List().FirstOrDefault(i => i.Id == _iconId);

    private async void OnIconChanged(object sender, RoutedEventArgs e)
    {
        if (_filling || _busy || _session is null || ChosenIcon is not { } icon) return;
        var changed = icon with
        {
            Name = IconName.Text.Trim().Length > 0 ? IconName.Text.Trim() : icon.Name,
            Category = IconCategory.Text.Trim().Length > 0 ? IconCategory.Text.Trim() : L.T("Allgemein"),
            Scale = (float)Math.Round(IconScale.Value, 2),
            Color = BadgeColors[Math.Max(0, IconColor.SelectedIndex)].Color,
            White = IconWhite.IsChecked == true,
        };
        if (changed == icon) return;
        Try(() => _session.UpdateIcon(changed));
        ShowLibrary();
        if (_session.ProjectPath is not null && _session.Project.Edits.Icons.ContainsKey(changed.Id)) await Redraw();
    }

    private async Task AssignKind(CustomIcon? icon)
    {
        if (_busy || _session.ProjectPath is null) return;
        var kind = Enum.GetValues<PlaceKind>()[Math.Max(0, IconKind.SelectedIndex)].ToString();
        _session.Edit(x => x.Assign(x.KindIcons, kind, icon));
        // a symbol that was just given to places should be seen
        if (icon is not null && !_session.Project.Symbols) { _session.Project.Symbols = true; _session.Save(); Fill(); }
        ShowLibrary();
        await Redraw();
        Say(icon is null ? L.T("Zuweisung aufgehoben") : L.F($"Alle Standorte dieser Art zeigen jetzt „{icon.Name}“"));
    }

    private async void OnAssignKind(object sender, RoutedEventArgs e) { if (ChosenIcon is { } icon) await AssignKind(icon); }
    private async void OnUnassignKind(object sender, RoutedEventArgs e) => await AssignKind(null);

    private async void OnDeleteIcon(object sender, RoutedEventArgs e)
    {
        if (ChosenIcon is not { } icon) return;
        if (!await Ask(L.T("Symbol löschen?"), L.F($"„{icon.Name}“ wird aus deiner Bibliothek gelöscht. Projekte, die es schon benutzen, behalten es."), L.T("Löschen"), warning: true)) return;
        Try(() => _session.Icons.Delete(icon.Id));
        _iconId = null;
        ShowLibrary();
    }

    // ---------------------------------------------------------------- packages

    private void OnSavePackage(object sender, RoutedEventArgs e)
    {
        var name = PackageName.Text.Trim();
        if (name.Length == 0) { _ = ShowError(L.T("Bitte dem Paket zuerst einen Namen geben.")); return; }
        var dialog = new SaveFileDialog { Filter = L.T("PDA-Studio-Paket (*.pdapaket)|*.pdapaket"), FileName = TemplateStore.SafeName(name) };
        if (dialog.ShowDialog(this) == true) SavePackage(dialog.FileName);
    }

    private void SavePackage(string file) => Try(() =>
    {
        _session.ExportPackage(file, new PackageInfo(PackageName.Text.Trim(), PackageAuthor.Text.Trim(),
            PackageVersion.Text.Trim().Length > 0 ? PackageVersion.Text.Trim() : "1.0", PackageText.Text.Trim()),
            PackageStyle.IsChecked == true, PackageIcons.IsChecked == true);
        Say(L.T("Paket gespeichert"));
    });

    private void OnOpenPackage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("PDA-Studio-Paket (*.pdapaket)|*.pdapaket") };
        if (dialog.ShowDialog(this) == true) OpenPackage(dialog.FileName);
    }

    /// <summary>Shows what is in a package before anything is taken over.</summary>
    private void OpenPackage(string file)
    {
        Try(() => _incoming = (file, Package.Read(file)));
        ShowLibrary();
        Incoming.BringIntoView();
    }

    private void OnTakePackage(object sender, RoutedEventArgs e)
    {
        if (_incoming is not { } coming) return;
        Try(() =>
        {
            _session.Templates.Add(coming.File);
            var library = _session.Icons;
            var known = library.List().Select(i => i.Id).ToHashSet();
            foreach (var icon in coming.Package.Icons.Where(i => !known.Contains(i.Id))) library.Save(icon);
            _incoming = null;
            Say(L.T("In deine Vorlagen übernommen"));
        });
        ShowLibrary();
    }

    private void OnDropPackage(object sender, RoutedEventArgs e) { _incoming = null; ShowLibrary(); }

    private static TemplateRow? TemplateOf(object sender) => (sender as FrameworkElement)?.DataContext as TemplateRow;

    private async void OnApplyTemplate(object sender, RoutedEventArgs e)
    {
        if (TemplateOf(sender) is not { } row || _busy) return;
        if (_session.ProjectPath is null) { _ = ShowError(L.T("Bitte zuerst eine Map oder ein Projekt öffnen.")); return; }
        if (!await Ask(L.T("Vorlage anwenden?"), L.F($"„{row.Name}“ setzt {Contents(row.Package)} auf das offene Projekt.\n")
            + L.T("Der jetzige Stand wird vorher als Version gespeichert."), L.T("Anwenden"))) return;
        await ApplyTemplate(row.Package);
    }

    private async Task ApplyTemplate(Package package)
    {
        await Run(L.T("Vorlage wird angewendet …"), async () =>
        {
            _session.ApplyPackage(package);
            if (package.KindIcons.Count > 0 && !_session.Project.Symbols) { _session.Project.Symbols = true; _session.Save(); }
            Fill();
            if (_session.Model is not null) await Draw();
        });
        ShowLibrary();
    }

    private async void OnDeleteTemplate(object sender, RoutedEventArgs e)
    {
        if (TemplateOf(sender) is not { } row) return;
        if (!await Ask(L.T("Vorlage löschen?"), L.F($"„{row.Name}“ wird aus deinen Vorlagen gelöscht. Projekte, die sie benutzen, bleiben unverändert."), L.T("Löschen"), warning: true)) return;
        Try(() => _session.Templates.Delete(row.File));
        ShowLibrary();
    }

    // ---------------------------------------------------------------- one place in the editor

    private sealed record IconChoice(string Name, CustomIcon? Icon)
    {
        public override string ToString() => Name;
    }

    /// <summary>The list in the editor with which one place gets a symbol of its own.</summary>
    private void FillPlaceIcon(Session.Hit hit)
    {
        var edits = _session.Project.Edits;
        var library = _session.Icons.List();
        var choices = new List<IconChoice> { new(L.T("Wie alle dieser Art"), null) };
        choices.AddRange(library.Concat(edits.Icons.Values.Where(i => library.All(l => l.Id != i.Id))).Select(i => new IconChoice(i.Name, i)));
        PlaceIcon.ItemsSource = choices;
        var own = edits.PlaceIcons.GetValueOrDefault(hit.Places[0]);
        PlaceIcon.SelectedItem = choices.FirstOrDefault(c => c.Icon?.Id == own) ?? choices[0];
        PlaceIconRow.Visibility = choices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnPlaceIcon(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || _selected is not { Label: null } symbol || PlaceIcon.SelectedItem is not IconChoice choice) return;
        await Apply(x => { foreach (var key in symbol.Places) x.Assign(x.PlaceIcons, key, choice.Icon); });
    }
}
