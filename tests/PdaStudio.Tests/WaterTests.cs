using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class WaterTests
{
    /// <summary>Share of blue pixels when a water plane lies at the given height over flat ground at 90 m.</summary>
    private static double Wet(float level)
    {
        Vector3[] corner = [new(-200, level, -200), new(200, level, -200), new(200, level, 200), new(-200, level, -200), new(200, level, 200), new(-200, level, 200)];
        var model = new MapModel
        {
            Name = "flach", Size = 512,
            Terrain = new Terrain { Width = 3, Height = 3, Size = 512, Heights = [.. Enumerable.Repeat(90f, 9)] },
            Water = [new Surface("Wasser", "Platte", corner)],
        };
        var style = MapStyle.Load("agrar");
        using var bitmap = MapRenderer.Render(model, new RenderOptions(256, false, false, false, style, new MapEdits()));
        var water = SKColor.Parse(style.Water);
        return bitmap.Pixels.Count(p => p == water) / (double)bitmap.Pixels.Length;
    }

    /// <summary>Map templates have a water plane exactly as high as their untouched ground: that is not a lake.</summary>
    [Fact]
    public void A_plane_level_with_the_ground_is_not_water()
    {
        Assert.Equal(0, Wet(90f));
        Assert.True(Wet(91f) > 0.4);
    }
}
