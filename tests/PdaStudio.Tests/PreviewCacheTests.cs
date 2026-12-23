using PdaStudio.Generator;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class PreviewCacheTests
{
    private static SKColor[] Draw(PdaStudio.Core.MapModel model, MapEdits edits, RenderCache? cache)
    {
        using var image = MapRenderer.Render(model, new RenderOptions(1024, true, false, true, Edits: edits, Cache: cache));
        return image.Pixels;
    }

    private static int Difference(SKColor[] a, SKColor[] b) => a.Zip(b).Max(p =>
        Math.Max(Math.Abs(p.First.Red - p.Second.Red), Math.Max(Math.Abs(p.First.Green - p.Second.Green), Math.Abs(p.First.Blue - p.Second.Blue))));

    [Fact]
    public void The_cached_preview_looks_like_the_export_and_colours_cost_no_new_shapes()
    {
        var model = MapGenerator.ToModel(MapGenerator.Generate(new GeneratorSettings { Seed = 5, Size = 1024 }));
        using var cache = new RenderCache();
        var edits = new MapEdits();
        Assert.True(Difference(Draw(model, edits, null), Draw(model, edits, cache)) <= 6);
        int shapes = cache.Drawn;
        Assert.True(shapes >= 3, $"nur {shapes} Ebenen zwischengespeichert");

        // new colours and edits of symbols reuse the shapes
        edits.Colors["wald"] = "#803020";
        edits.Colors["strasse"] = "#2050C0";
        edits.SymbolSize = 1.6f;
        var recoloured = Draw(model, edits, cache);
        Assert.Equal(shapes, cache.Drawn);
        Assert.True(Difference(Draw(model, edits, null), recoloured) <= 6);
        Assert.True(Difference(Draw(model, new MapEdits(), null), recoloured) > 50);

        // another map never shows the layers of the one before
        var other = MapGenerator.ToModel(MapGenerator.Generate(new GeneratorSettings { Seed = 6, Size = 1024 }));
        Assert.True(Difference(Draw(other, edits, null), Draw(other, edits, cache)) <= 6);
    }
}
