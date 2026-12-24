using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using PdaStudio.Render;
using SkiaSharp;

namespace PdaStudio.Tests;

public class I3dAssetTests
{
    private const string Game = @"C:\Farming Simulator 2025";
    private static readonly AssetKind[] Both = [AssetKind.Road, AssetKind.Track];

    [Fact]
    public void Pieces_with_game_materials_are_sound_and_nothing_is_overwritten()
    {
        if (!Directory.Exists(Path.Combine(Game, "data"))) return;      // needs the game
        var folder = Directory.CreateTempSubdirectory("pda3d").FullName;
        try
        {
            Assert.Empty(I3dAssets.Export(folder, Both, Game, new MapEdits(), overwrite: false));
            foreach (var kind in Both)
            {
                var root = XDocument.Load(Path.Combine(folder, I3dAssets.FileName(kind))).Root!;
                Sound(root);
                var files = root.Element("Files")!.Elements().Select(f => (string)f.Attribute("fileId")!).ToHashSet();
                var material = root.Element("Materials")!.Element("Material")!;
                Assert.All(material.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName is "fileId" or "customShaderId"), a => Assert.Contains(a.Value, files));
                Assert.EndsWith("vertexPaintShader.xml", (string)root.Element("Files")!.Elements().Single(f => (string)f.Attribute("fileId")! == (string)material.Attribute("customShaderId")!).Attribute("filename")!);
            }
            Assert.Throws<IOException>(() => I3dAssets.Export(folder, Both, Game, new MapEdits(), overwrite: false));
            I3dAssets.Export(folder, Both, Game, new MapEdits(), overwrite: true);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Own_textures_are_copied_beside_the_model_and_need_no_game()
    {
        var folder = Directory.CreateTempSubdirectory("pda3d").FullName;
        try
        {
            var file = Path.Combine(folder, "mein belag.png");
            using (var bitmap = new SKBitmap(100, 64))
            {
                bitmap.Erase(SKColors.Gray);
                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(file, data.ToArray());
            }
            var target = Path.Combine(folder, "out");
            var notes = I3dAssets.Export(target, [AssetKind.Road], null, new MapEdits { RoadTexture = OwnTexture.FromFile(file, 4) }, overwrite: false);
            Assert.Contains("Zweierpotenzen", Assert.Single(notes));
            var root = XDocument.Load(Path.Combine(target, "strasse_teststueck.i3d")).Root!;
            Sound(root);
            var texture = (string)root.Element("Files")!.Elements().First().Attribute("filename")!;
            Assert.Equal("textures/strasse_meinbelag.png", texture);
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(target, texture)));
            Assert.Throws<InvalidOperationException>(() => I3dAssets.Export(target, [AssetKind.Track], null, new MapEdits(), overwrite: false));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Counts agree, indices are in range, every face looks up.</summary>
    private static void Sound(XElement root)
    {
        var set = root.Element("Shapes")!.Element("IndexedTriangleSet")!;
        var vertices = set.Element("Vertices")!.Elements("v").Select(v =>
        {
            var p = ((string)v.Attribute("p")!).Split(' ').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            return new Vector3(p[0], p[1], p[2]);
        }).ToList();
        var triangles = set.Element("Triangles")!.Elements("t").Select(t => ((string)t.Attribute("vi")!).Split(' ').Select(int.Parse).ToArray()).ToList();
        Assert.Equal(vertices.Count, (int)set.Element("Vertices")!.Attribute("count")!);
        Assert.Equal(triangles.Count, (int)set.Element("Triangles")!.Attribute("count")!);
        Assert.Equal(triangles.Count * 3, (int)set.Element("Subsets")!.Element("Subset")!.Attribute("numIndices")!);
        Assert.All(triangles, t => Assert.True(Vector3.Cross(vertices[t[1]] - vertices[t[0]], vertices[t[2]] - vertices[t[0]]).Y > 0));
    }
}
