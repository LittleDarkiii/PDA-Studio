using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class OwnTextureTests
{
    [Fact]
    public void Own_textures_cover_roads_and_ways_and_can_be_taken_away()
    {
        var model = new MapModel { Name = "t", Size = 256 };
        model.Roads.Add(new Surface("Asphalt", "a", Strip(-60)));
        model.Tracks.Add(new Surface("Feldweg", "b", Strip(60)));
        var file = Path.Combine(Path.GetTempPath(), $"pda_{Guid.NewGuid():N}.png");
        try
        {
            using (var bitmap = new SKBitmap(64, 64))
            {
                bitmap.Erase(new SKColor(255, 0, 255));
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(file, data.ToArray());
            }
            var texture = OwnTexture.FromFile(file);
            var edits = new MapEdits { RoadTexture = texture, TrackTexture = texture };
            using var cache = new RenderCache();
            foreach (var use in new RenderCache?[] { null, cache })
            {
                using var with = MapRenderer.Render(model, new RenderOptions(256, Edits: edits, Cache: use));
                Assert.Equal(new SKColor(255, 0, 255), with.GetPixel(128, 68));      // road
                Assert.Equal(new SKColor(255, 0, 255), with.GetPixel(128, 188));     // way
                Assert.NotEqual(new SKColor(255, 0, 255), with.GetPixel(128, 128));  // the land between them
                using var without = MapRenderer.Render(model, new RenderOptions(256, Edits: new MapEdits(), Cache: use));
                Assert.NotEqual(new SKColor(255, 0, 255), without.GetPixel(128, 68));
            }
        }
        finally { File.Delete(file); }
    }

    private static Vector3[] Strip(float z)
    {
        Vector3 a = new(-100, 0, z - 8), b = new(100, 0, z - 8), c = new(-100, 0, z + 8), d = new(100, 0, z + 8);
        return [a, b, c, b, d, c];
    }
}
