using System.Text;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class ExportTests
{
    [Fact]
    public void Dxt1_is_opaque_keeps_channel_order_and_size()
    {
        var random = new Random(1);
        using var image = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
            image.SetPixel(x, y, x < 32 ? new SKColor(220, 40, 30)                                   // flat red
                : new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));   // noise

        var dds = Dds.EncodeDxt1(image);
        using var back = Dds.DecodeDxt1(dds);

        Assert.Equal(128 + 64 * 64 / 2, dds.Length);
        Assert.Equal((64, 64), Dds.ReadDxt1Header(dds));
        Assert.All(back.Pixels, p => Assert.Equal(255, p.Alpha));
        var red = back.GetPixel(5, 5);
        Assert.InRange(red.Red, 212, 228);
        Assert.InRange(red.Green, 36, 44);
        Assert.InRange(red.Blue, 24, 36);
    }

    [Fact]
    public void Title_is_marked_and_nothing_else_changes()
    {
        var xml = "<modDesc><author>Müller</author><title>\n <en>Farm</en>\n <de><![CDATA[Hof]]></de>\n</title><x>y</x></modDesc>";
        var marked = Encoding.UTF8.GetString(PdaExporter.MarkTitle(Encoding.UTF8.GetBytes(xml)));

        Assert.Equal(xml.Replace("Farm<", "Farm (PDA-Test)<").Replace("[Hof]", "[Hof (PDA-Test)]"), marked);
    }
}

public class ObjectRasterTests
{
    [Fact]
    public void Roof_is_drawn_but_small_spots_and_low_things_are_not()
    {
        var terrain = new PdaStudio.Core.Terrain { Width = 2, Height = 2, Heights = new float[4], Size = 100 };
        var raster = new PdaStudio.Core.ObjectRaster(100, 200);      // half a metre per cell
        void Square(float x, float height, float side)
        {
            raster.Add(new(x, height, 0), new(x + side, height, 0), new(x, height, side), terrain);
            raster.Add(new(x + side, height, 0), new(x + side, height, side), new(x, height, side), terrain);
        }
        Square(0, 5, 10);       // house
        Square(-20, 5, 1);      // lamp
        Square(-40, 0.5f, 10);  // low wall

        Assert.Equal(1, raster.RemoveSpecks());
        Assert.InRange(raster.Shade.Count(s => s != 0), 380, 440);
    }
}

public class Bc7Tests
{
    [Fact]
    public void Block_colour_is_read_from_the_end_points()
    {
        // mode 6: seven bits per channel and end point, then one shared low bit per end point
        UInt128 bits = 1 << 6;
        int at = 7;
        void Write(int value, int count) { bits |= (UInt128)(uint)value << at; at += count; }
        foreach (var channel in new[] { 100, 50, 10, 127 }) { Write(channel, 7); Write(channel, 7); }
        Write(1, 1);
        Write(1, 1);
        var block = new byte[16];
        for (int i = 0; i < 16; i++) block[i] = (byte)(bits >> (8 * i));

        var colour = PdaStudio.Core.Swatch.Bc7Colour(block);

        Assert.Equal(201, colour.X * 255, 0.5);
        Assert.Equal(101, colour.Y * 255, 0.5);
        Assert.Equal(21, colour.Z * 255, 0.5);
    }
}

public class PlaceTests
{
    [Theory]
    [InlineData("sellingStation", "UNLOADING", "SellPoint")]
    [InlineData("productionPoint", "PRODUCTION_POINT", "Production")]
    [InlineData("silo", "FUEL", "Fuel,Storage")]
    [InlineData("simplePlaceable", "FARM", "Farm")]
    [InlineData("buyingStation", "FUEL", "Fuel")]
    [InlineData("buyingStation", "LOADING", "Supply")]
    [InlineData("cowHusbandryPasture", "COW", "Animals")]
    [InlineData("newFence", "", "")]
    [InlineData("simplePlaceable", "", "")]
    public void Function_comes_from_type_and_hotspot(string type, string hotspot, string expected)
    {
        var kinds = PdaStudio.Core.MapAnalyzer.KindsOf(type, hotspot.Length == 0 ? [] : [hotspot]);
        Assert.Equal(expected, string.Join(",", kinds));
    }
}

public class SymbolLayoutTests
{
    private static PdaStudio.Core.Place At(PdaStudio.Core.PlaceKind kind, float x) =>
        new([kind], "", new System.Numerics.Vector2(x, 0), "");

    [Fact]
    public void Only_storage_is_merged_and_badges_stay_close()
    {
        var places = Enumerable.Range(0, 6).Select(_ => At(PdaStudio.Core.PlaceKind.SellPoint, 100))
            .Concat([At(PdaStudio.Core.PlaceKind.Storage, 500), At(PdaStudio.Core.PlaceKind.Storage, 505)]).ToList();

        var badges = PdaStudio.Render.PlaceSymbols.Layout(places, 10, (x, z) => new SkiaSharp.SKPoint(x, z));

        Assert.Equal(6, badges.Count(b => b.Kind == PdaStudio.Core.PlaceKind.SellPoint));
        Assert.Single(badges, b => b.Kind == PdaStudio.Core.PlaceKind.Storage);
        Assert.All(badges, b => Assert.True(SkiaSharp.SKPoint.Distance(b.At, b.True) <= 20.1f));
    }
}

public class StyleTests
{
    private static string File(string content)
    {
        var path = Path.GetTempFileName();
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Own_file_changes_only_what_it_names()
    {
        var file = File("""{ "basis": "minimal", "wasser": "#000080" } // comment""");
        var style = PdaStudio.Render.MapStyle.Load(file);
        System.IO.File.Delete(file);

        Assert.Equal("#000080", style.Water);
        Assert.Equal(PdaStudio.Render.MapStyle.Presets["minimal"].Land, style.Land);
    }

    [Theory]
    [InlineData("""{ "waser": "#000080" }""")]
    [InlineData("""{ "wasser": "blau" }""")]
    [InlineData("""{ "symboleAusblenden": ["Kino"] }""")]
    public void Mistakes_are_reported(string content)
    {
        var file = File(content);
        Assert.Throws<ArgumentException>(() => PdaStudio.Render.MapStyle.Load(file));
        System.IO.File.Delete(file);
    }

    [Fact]
    public void Changing_the_basis_of_the_template_switches_the_style()
    {
        var file = File(PdaStudio.Render.MapStyle.Template("agrar").Replace("\"basis\": \"agrar\"", "\"basis\": \"satellit\""));
        var style = PdaStudio.Render.MapStyle.Load(file);
        System.IO.File.Delete(file);
        Assert.Equal(PdaStudio.Render.MapStyle.Presets["satellit"].Land, style.Land);
    }

    [Fact]
    public void Template_of_every_preset_loads_again()
    {
        foreach (var name in PdaStudio.Render.MapStyle.Presets.Keys)
        {
            var template = PdaStudio.Render.MapStyle.Template(name);
            // every commented setting must be valid once the slashes are removed
            var file = File(System.Text.RegularExpressions.Regex.Replace(template, "(?m)^  // (?=\")", "  "));
            var style = PdaStudio.Render.MapStyle.Load(file);
            System.IO.File.Delete(file);
            Assert.Equal(PdaStudio.Render.MapStyle.Presets[name].Land, style.Land);
        }
    }
}

public class SessionTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("pdatest").FullName;

    private static string MapIn(string folder)
    {
        var map = Directory.CreateDirectory(Path.Combine(folder, "Map")).FullName;
        File.WriteAllText(Path.Combine(map, "modDesc.xml"), "<modDesc><maps><map/></maps></modDesc>");
        return map;
    }

    [Fact]
    public void A_mod_without_map_or_a_broken_zip_keeps_the_open_project()
    {
        var session = new PdaStudio.Render.Session(Temp());
        session.OpenMap(MapIn(Temp()));
        var before = session.ProjectPath;
        var other = Temp();
        File.WriteAllText(Path.Combine(other, "modDesc.xml"), "<modDesc/>");
        var broken = Path.Combine(Temp(), "kaputt.zip");
        File.WriteAllText(broken, "keine zip");

        Assert.Contains("keine Map", Assert.Throws<InvalidDataException>(() => session.OpenMap(other)).Message);
        Assert.Contains("ZIP", Assert.Throws<InvalidDataException>(() => session.OpenMap(broken)).Message);
        Assert.Equal(before, session.ProjectPath);
        Assert.Single(session.Recent);
    }

    [Fact]
    public void A_folder_without_mod_makes_no_project()
    {
        var session = new PdaStudio.Render.Session(Temp());
        Assert.Throws<InvalidDataException>(() => session.OpenMap(Temp()));
        Assert.Null(session.ProjectPath);
        Assert.Empty(session.Recent);
    }

    [Fact]
    public void Choices_are_saved_and_found_again()
    {
        var home = Temp();
        var map = MapIn(Temp());
        var first = new PdaStudio.Render.Session(home);
        first.OpenMap(map);
        first.Project.Style = "minimal";
        first.Project.Symbols = false;
        first.Save();

        var second = new PdaStudio.Render.Session(home);
        Assert.Equal(first.ProjectPath, second.Recent[0]);
        second.OpenMap(map);
        Assert.Equal("minimal", second.Project.Style);
        Assert.False(second.Project.Symbols);
    }

    [Fact]
    public void Two_maps_with_the_same_name_get_two_projects()
    {
        var session = new PdaStudio.Render.Session(Temp());
        var a = MapIn(Temp());
        var b = MapIn(Temp());
        session.OpenMap(a);
        var first = session.ProjectPath;
        session.OpenMap(b);
        Assert.NotEqual(first, session.ProjectPath);
    }

    [Fact]
    public void Nothing_is_saved_next_to_the_map()
    {
        var mods = Temp();
        var map = MapIn(mods);
        var session = new PdaStudio.Render.Session(Temp());
        session.OpenMap(map);
        Assert.Throws<IOException>(() => session.SaveAs(Path.Combine(mods, "x.pdaproj")));
        Assert.Throws<IOException>(() => PdaStudio.Render.PdaExporter.CheckTarget(map, Path.Combine(map, "sub")));
    }
}

public class EditTests
{
    [Fact]
    public void A_project_appears_only_once_however_its_path_is_written()
    {
        var home = Directory.CreateTempSubdirectory("pdarecent").FullName;
        var map = Directory.CreateTempSubdirectory("pdamap").FullName;
        File.WriteAllText(Path.Combine(map, "modDesc.xml"), "<modDesc><maps><map/></maps></modDesc>");
        var session = new PdaStudio.Render.Session(home.Replace('\\', '/'));
        session.OpenMap(map);
        session.OpenProject(Path.GetFullPath(session.ProjectPath!));
        Assert.Single(session.Recent);
        Assert.Single(session.Summaries());
    }

    [Fact]
    public void Every_symbol_is_found_where_it_is_drawn()
    {
        var mods = Environment.GetEnvironmentVariable("PDA_TEST_MAPS");
        if (mods is null) return;
        var session = new PdaStudio.Render.Session(Directory.CreateTempSubdirectory("pdahit").FullName);
        session.OpenMap(Path.Combine(mods, "FS25_Rheinlaender.zip"));
        session.Analyze();
        session.Edit(e => e.AddedPlaces.Add(new() { Kind = PdaStudio.Core.PlaceKind.Fuel, Name = "neu", X = -200, Z = 300 }));
        var first = session.SymbolHits()[0];
        session.Edit(e => e.ChangeKind(first.Places[0], PdaStudio.Core.PlaceKind.Dealer));

        var symbols = session.SymbolHits();
        Assert.True(symbols.Count > 20);
        foreach (var symbol in symbols)
            Assert.Equal(symbol.Places, session.HitTest(symbol.X, symbol.Y)!.Places);
        // removing everything a shared symbol stands for leaves nothing behind in its place
        var shared = symbols.OrderByDescending(s => s.Places.Count).First();
        session.Edit(e => { foreach (var key in shared.Places) e.RemovePlace(key); });
        Assert.DoesNotContain(session.SymbolHits(), h => h.Places.Intersect(shared.Places).Any());
    }

    private static PdaStudio.Core.MapModel Model()
    {
        var model = new PdaStudio.Core.MapModel { Name = "t", Size = 1000 };
        model.Places.Add(new([PdaStudio.Core.PlaceKind.Farm], "Hof", new(10, 20), "a.xml"));
        model.Fields.Add(new(7, [new(0, 0), new(100, 0), new(100, 100), new(0, 100)], new(50, 50), "field7"));
        return model;
    }

    [Fact]
    public void Corrections_apply_without_touching_the_analysis()
    {
        var model = Model();
        var edits = new PdaStudio.Render.MapEdits();
        var key = PdaStudio.Render.MapEdits.KeyOf(model.Places[0]);
        edits.MovePlace(key, 100, 200);
        edits.ChangeKind(key, PdaStudio.Core.PlaceKind.Storage);
        edits.AddedPlaces.Add(new() { Kind = PdaStudio.Core.PlaceKind.Fuel, Name = "neu" });
        edits.Fields[PdaStudio.Render.MapEdits.KeyOf(model.Fields[0])] = new() { Number = 12 };

        var places = edits.PlacesOf(model);
        Assert.Equal(("Hof", 100f), (places[0].Place.Name, places[0].Place.Position.X));
        Assert.Equal(2, places.Count);
        Assert.Equal(12, edits.FieldsOf(model)[0].Number);
        Assert.Equal(("Hof", 10f, 7), (model.Places[0].Name, model.Places[0].Position.X, model.Fields[0].Number));

        edits.RemovePlace(key);
        Assert.Single(edits.PlacesOf(model));
    }

    [Fact]
    public void Edits_are_saved_in_the_project_and_can_be_undone()
    {
        var home = Directory.CreateTempSubdirectory("pdaedit").FullName;
        var map = Directory.CreateTempSubdirectory("pdamap").FullName;
        File.WriteAllText(Path.Combine(map, "modDesc.xml"), "<modDesc><maps><map/></maps></modDesc>");
        var session = new PdaStudio.Render.Session(home);
        session.OpenMap(map);
        session.Edit(e => e.Labels.Add(new() { Text = "Dorf" }));
        session.Edit(e => e.HiddenLayers.Add(PdaStudio.Render.MapLayer.Forest));
        session.Edit(e => e.Colors["wasser"] = "#112233");

        var again = new PdaStudio.Render.Session(home);
        again.OpenMap(map);
        Assert.Equal("Dorf", again.Project.Edits.Labels[0].Text);
        Assert.False(again.Project.Edits.Shows(PdaStudio.Render.MapLayer.Forest));
        Assert.Equal("#112233", PdaStudio.Render.MapStyle.Presets["agrar"].With(again.Project.Edits.Colors).Water);

        session.Undo();
        session.Undo();
        Assert.True(session.Project.Edits.Shows(PdaStudio.Render.MapLayer.Forest));
        Assert.Single(session.Project.Edits.Labels);
    }
}
