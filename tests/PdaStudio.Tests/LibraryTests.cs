using System.IO.Compression;
using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class LibraryTests
{
    internal static byte[] Picture(SKColor color, int size = 400)
    {
        using var bitmap = new SKBitmap(size, size);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            canvas.DrawRect(size * 0.15f, size * 0.15f, size * 0.7f, size * 0.7f, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static Session Project(string name)
    {
        var session = new Session(Directory.CreateTempSubdirectory("pdabibliothek").FullName);
        session.CreateGenerated(MapGenerator.Generate(new GeneratorSettings { Seed = 5, Size = 1024 }), "agrar", name);
        session.Project.Symbols = true;
        session.Analyze();
        return session;
    }

    [Fact]
    public void An_own_symbol_is_scaled_down_drawn_and_taken_away_again()
    {
        var session = Project("Symbole");
        var plain = session.RenderPreview(1024);
        var icon = CustomIcon.FromImage(Picture(SKColors.Magenta), "Mein Hof") with { Color = "#286EA0" };
        using (var stored = SKBitmap.Decode(icon.Png)) Assert.Equal(CustomIcon.Pixels, stored.Width);
        session.Icons.Save(icon);
        Assert.Equal("Mein Hof", Assert.Single(session.Icons.List()).Name);

        session.Edit(x => x.Assign(x.KindIcons, nameof(PlaceKind.Farm), icon));
        Assert.NotEqual(plain, session.RenderPreview(1024));

        // the project carries the symbol: it is drawn the same without the library
        var drawn = session.RenderPreview(1024);
        session.Icons.Delete(icon.Id);
        var again = new Session(Directory.CreateTempSubdirectory("pdaohne").FullName);
        again.OpenProject(session.ProjectPath!);
        again.Analyze();
        Assert.Equal(drawn, again.RenderPreview(1024));

        session.Edit(x => x.Assign(x.KindIcons, nameof(PlaceKind.Farm), null));
        Assert.Empty(session.Project.Edits.Icons);
        Assert.Equal(plain, session.RenderPreview(1024));
    }

    [Fact]
    public void A_package_carries_style_and_symbols_to_another_computer()
    {
        var first = Project("Geber");
        first.Project.Style = "minimal";
        first.Edit(x => { x.Colors["wasser"] = "#AA2020"; x.SymbolSize = 1.4f; });
        var icon = CustomIcon.FromImage(Picture(SKColors.Yellow), "Tanke") with { Color = "#28282C" };
        first.Icons.Save(icon);
        first.Edit(x => x.Assign(x.KindIcons, nameof(PlaceKind.Farm), icon));
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Package.Extension);
        var look = first.RenderPreview(1024);
        first.ExportPackage(file, new PackageInfo("Mein Stil", "Tester", "2.1", "Zum Testen"), style: true, symbols: true);

        var second = Project("Nehmer");
        second.Templates.Add(file);
        var (_, package) = Assert.Single(second.Templates.List());
        Assert.Equal(new PackageInfo("Mein Stil", "Tester", "2.1", "Zum Testen"), package.Info);
        Assert.NotNull(package.Preview);
        second.ApplyPackage(package);

        Assert.Equal(look, second.RenderPreview(1024));
        Assert.Equal("Tanke", Assert.Single(second.Icons.List()).Name);
        Assert.Contains(second.Versions(), v => v.Info.Name.Contains("Mein Stil"));
        File.Delete(file);
    }

    [Theory]
    [InlineData("kein zip")]
    [InlineData("ohne paket.json")]
    [InlineData("pfad als Kennung")]
    [InlineData("kein Bild")]
    [InlineData("falscher Stil")]
    public void A_broken_or_manipulated_package_is_refused(string how)
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Package.Extension);
        var icon = CustomIcon.FromImage(Picture(SKColors.Red), "x");
        if (how == "kein zip") File.WriteAllText(file, "hallo");
        else
        {
            var package = new Package(new PackageInfo("P"))
            {
                Icons = [how == "pfad als Kennung" ? icon with { Id = "..\\..\\boese" } : how == "kein Bild" ? icon with { Png = [1, 2, 3] } : icon],
                Style = how == "falscher Stil" ? """{ "wasser": "keine Farbe" }""" : null,
            };
            package.Write(file);
            if (how == "ohne paket.json")
            {
                using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
                zip.GetEntry("paket.json")!.Delete();
            }
        }
        Assert.Throws<InvalidDataException>(() => Package.Read(file));
        File.Delete(file);
    }
}
