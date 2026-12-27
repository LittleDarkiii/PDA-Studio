using PdaStudio.Text;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PdaStudio.Render;

namespace PdaStudio.App;

/// <summary>The page with the saved states of a project.</summary>
public partial class MainWindow
{
    private MapVersion? _compared;

    private sealed record VersionRow(MapVersion Version, string Name, string Line, BitmapImage? Picture);

    private static BitmapImage? Thumbnail(byte[]? png, int width)
    {
        if (png is null) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void ShowVersions()
    {
        bool open = _session.ProjectPath is not null;
        VersionContent.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        VersionEmpty.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (!open) return;
        var versions = _session.Versions();
        VersionList.ItemsSource = versions.Select(v => new VersionRow(v, v.Info.Name,
            $"{v.Info.Created:dd.MM.yyyy HH:mm}{(v.Info.Automatic ? L.T(" · automatisch") : "")}", Thumbnail(v.Preview, 160))).ToList();
        NoVersions.Visibility = versions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Compare(versions.FirstOrDefault(v => v.File == _compared?.File));
    }

    private void Compare(MapVersion? version)
    {
        _compared = version;
        Comparison.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
        if (version is null) return;
        CompareTitle.Text = L.F($"„{version.Info.Name}“ und jetzt");
        CompareName.Text = version.Info.Name;
        CompareBefore.Source = Thumbnail(version.Preview, 700);
        CompareAfter.Source = Map.Source;
        var lines = _session.ChangesSince(version);
        CompareChanges.ItemsSource = lines.Count == 0 ? [L.T("Kein Unterschied: dieser Stand entspricht dem jetzigen.")] : lines;
    }

    private void OnCreateVersion(object sender, RoutedEventArgs e)
    {
        if (_busy || _session.ProjectPath is null) return;
        _session.CreateVersion(VersionName.Text);
        VersionName.Text = "";
        ShowVersions();
        Say(L.T("Version gespeichert"));
    }

    private static VersionRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as VersionRow;

    private void OnCompareVersion(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) Compare(row.Version);
    }

    private async void OnRestoreVersion(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (!await Ask(L.T("Version zurückholen?"), L.F($"Stil, Ebenen und deine Änderungen werden auf den Stand „{row.Name}“ gesetzt.\n")
            + L.T("Der jetzige Stand wird vorher als eigene Version gespeichert."), L.T("Zurückholen"))) return;
        await Restore(row.Version);
    }

    private async Task Restore(MapVersion version)
    {
        if (_busy) return;
        await Run(L.T("Version wird zurückgeholt …"), async () =>
        {
            bool read = _session.RestoreVersion(version.File);
            Select(null);
            Fill();
            if (read || _session.Model is null) await AnalyzeAndDraw();
            else await Draw();
        });
        _compared = version;
        ShowVersions();
    }

    private void OnRenameVersion(object sender, RoutedEventArgs e)
    {
        if (_compared is not { } version || _busy) return;
        _session.RenameVersion(version.File, CompareName.Text);
        ShowVersions();
    }

    private async void OnDeleteVersion(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (!await Ask(L.T("Version löschen?"), L.F($"„{row.Name}“ vom {row.Version.Info.Created:dd.MM.yyyy HH:mm} wird endgültig gelöscht."), L.T("Löschen"), warning: true)) return;
        _session.DeleteVersion(row.Version.File);
        ShowVersions();
    }
}
