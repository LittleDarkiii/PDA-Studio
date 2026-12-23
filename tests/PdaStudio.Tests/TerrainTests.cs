using System.Numerics;
using PdaStudio.Analysis;
using PdaStudio.Core;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class TerrainTests
{
    /// <summary>A plane that rises 10 m on 100 m to the east, 200 m wide.</summary>
    private static Terrain Ramp()
    {
        const int n = 201;
        var heights = new float[n * n];
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++) heights[z * n + x] = 30 + x * 0.1f;
        return new Terrain { Width = n, Height = n, Heights = heights, Size = 200 };
    }

    [Fact]
    public void Slope_profile_and_extremes_match_the_height_model()
    {
        var t = Ramp();
        Assert.Equal(10, TerrainAnalysis.Slope(t, 0, 0, 1), 0.01f);
        Assert.Equal(10, TerrainAnalysis.Slope(t, 100, 100, 1), 0.01f);      // at the edge
        Assert.Equal(50, TerrainAnalysis.Extreme(t, true).Height, 0.01f);
        Assert.Equal(-100, TerrainAnalysis.Extreme(t, false).Position.X, 0.01f);

        var p = TerrainAnalysis.Along(t, new Vector2(-50, 0), new Vector2(50, 0));
        Assert.Equal(100, p.Length, 0.01f);
        Assert.Equal((35f, 45f), (MathF.Round(p.Lowest, 2), MathF.Round(p.Highest, 2)));
        Assert.Equal(10, p.Up, 0.05f);
        Assert.Equal(0, p.Down, 0.05f);
        Assert.Equal(10, p.Steepest, 0.1f);
        var across = TerrainAnalysis.Along(t, new Vector2(0, -50), new Vector2(0, 50));
        Assert.Equal(0, across.Up + across.Steepest, 0.01f);
    }

    [Fact]
    public void The_picture_shows_heights_slopes_and_contours()
    {
        var t = Ramp();
        var view = TerrainPicture.Draw(t, new TerrainOptions(Shade: false, Size: 200));
        Assert.Equal(1, view.ContourStep);
        Assert.Equal("50,0 m", view.Legend[0].Text.Replace('.', ','));
        Assert.Equal("30,0 m", view.Legend[^1].Text.Replace('.', ','));
        using var picture = SKBitmap.Decode(view.Png);
        Assert.NotEqual(picture.GetPixel(10, 50), picture.GetPixel(190, 50));

        using var slopes = SKBitmap.Decode(TerrainPicture.Draw(t, new TerrainOptions(TerrainMode.Slope, Contour: 0, Shade: false, Size: 200)).Png);
        Assert.Equal(slopes.GetPixel(50, 50), slopes.GetPixel(150, 150));   // the same slope everywhere

        var flat = new Terrain { Width = 3, Height = 3, Heights = new float[9], Size = 200 };
        foreach (var mode in Enum.GetValues<TerrainMode>())
            Assert.Equal(0, TerrainPicture.Draw(flat, new TerrainOptions(mode, Size: 100)).ContourStep);
    }
}
