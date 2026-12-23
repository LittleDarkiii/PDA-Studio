using System.IO;
using System.Windows;
using PdaStudio.Core;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.App;

/// <summary>Part of "--bild": symbols and packages, without the file dialogs.</summary>
public partial class MainWindow
{
    private async Task CheckLibrary(Action<string, bool> check, Func<string, FrameworkElement?, Task> picture, string folder)
    {
        async Task Idle()
        {
            await Task.Delay(300);
            while (_busy || _again) await Task.Delay(200);
        }
        var files = new List<string>();
        foreach (var (name, path) in new[] { ("Windmühle", "M50,50 L20,10 L35,5 Z M50,50 L90,20 L95,35 Z M50,50 L80,90 L65,95 Z M50,50 L10,80 L5,65 Z"),
                                             ("Stern", "M50,5 L62,38 L97,38 L69,59 L80,93 L50,72 L20,93 L31,59 L3,38 L38,38 Z") })
        {
            using var bitmap = new SKBitmap(100, 100);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                using var shape = SKPath.ParseSvgPathData(path);
                using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                canvas.DrawPath(shape, paint);
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var file = Path.Combine(folder, name + ".png");
            File.WriteAllBytes(file, data.ToArray());
            files.Add(file);
        }

        Tabs.SelectedItem = PageLibrary;
        await Idle();
        ImportIcons(files);
        check("Symbole importiert", _session.Icons.List().Count == 2 && IconEditor.Visibility == Visibility.Visible);
        IconColor.SelectedIndex = 6;            // blue badge
        IconWhite.IsChecked = true;
        OnIconChanged(IconWhite, new RoutedEventArgs());
        await Idle();
        var before = _session.RenderPreview(1024);
        IconKind.SelectedIndex = (int)PlaceKind.SellPoint;
        OnAssignKind(IconAssign, new RoutedEventArgs());
        await Idle();
        check("Symbol allen Verkaufsstellen gegeben", _session.Project.Edits.KindIcons.Count == 1 && !before.SequenceEqual(_session.RenderPreview(1024)));

        var package = Path.Combine(folder, "pruefung.pdapaket");
        (PackageName.Text, PackageAuthor.Text, PackageText.Text) = ("Prüfpaket", "Prüfung", "Stil und zwei Symbole.");
        SavePackage(package);
        check("Paket gespeichert", File.Exists(package));
        OpenPackage(package);
        check("Paket vor dem Einlesen gezeigt", Incoming.Visibility == Visibility.Visible && _session.Templates.List().Count == 0);
        await picture("vorlagen.png", null);
        OnTakePackage(this, new RoutedEventArgs());
        check("In die Vorlagen übernommen", _session.Templates.List().Count == 1);
        await ApplyTemplate(_session.Templates.List()[0].Package);
        check("Vorlage angewendet", _session.Versions().Any(v => v.Info.Name.Contains("Prüfpaket")));
        Tabs.SelectedItem = PageLibrary;
        await Idle();
        await picture("vorlagen_liste.png", null);
        Tabs.SelectedItem = PageEditor;
        await Idle();
        await picture("eigene_symbole.png", null);
    }
}
