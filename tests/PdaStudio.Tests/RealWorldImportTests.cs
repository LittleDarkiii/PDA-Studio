using System.Numerics;
using PdaStudio.Generator;
using PdaStudio.Geo;
using MapArea = PdaStudio.Geo.MapArea;

namespace PdaStudio.Tests;

public class RealWorldImportTests
{
    private static readonly MapArea Area = new(new GeoPoint(54.072, 11.794), 2048, "Probedorf, Landkreis");

    private static GeoFeature Make(string id, GeoLayer layer, Dictionary<string, string> tags, params (double X, double Z)[] line)
    {
        var frame = new LocalFrame(Area.Centre);
        return new GeoFeature(id, layer, "", tags, [[.. line.Select(p => frame.FromLocal(p.X, p.Z))]]);
    }

    private static (double, double)[] Square(double x, double z, double side) =>
        [(x, z), (x + side, z), (x + side, z + side), (x, z + side), (x, z)];

    private static ElevationModel Heights(float low, float high) => new()
    {
        // falls from north to south
        Area = Area, Heights = [high, high, low, low], Source = "", Resolution = 1, Recorded = "", Loaded = default, Credit = "Höhen: Probe",
    };

    private static GeoData Data() => GeoData.Build(Area,
    [
        Make("way/1", GeoLayer.VillageRoad, [], (-2000, 0), (2000, 0)),
        Make("way/2", GeoLayer.Track, new() { ["bridge"] = "yes" }, (100, -100), (100, 100)),
        Make("way/3", GeoLayer.MainRoad, new() { ["tunnel"] = "yes" }, (0, 0), (50, 50)),
        Make("way/4", GeoLayer.Building, new() { ["building:levels"] = "2" }, Square(200, 200, 12)),
        Make("way/5", GeoLayer.Farmland, [], Square(-1500, -900, 800)),
        Make("way/6", GeoLayer.Forest, [], Square(300, -800, 200)),
        Make("way/7", GeoLayer.WaterArea, [], Square(-300, 300, 100)),
    ], "Test");

    [Fact]
    public void Real_data_become_a_plan_with_true_places_sizes_and_heights()
    {
        var (plan, notes) = RealWorldImport.Build(Data(), Heights(30, 90), new ImportChoice());
        Assert.Equal("Probedorf", plan.Settings.RealPlace);
        Assert.Equal(2049, plan.Heights.N);
        Assert.Equal(5 + 60, plan.Heights.At(new Vector2(0, -1024)), 0.1f);
        Assert.Equal(5 + 30, plan.Heights.At(Vector2.Zero), 0.1f);
        // the road is cut at the edge, the tunnel is not there
        Assert.Equal(2, plan.Roads.Count);
        var street = plan.Roads.Single(r => r.Kind == RoadKind.Street);
        Assert.Equal(-1023, street.Points[0].X, 0.1f);
        Assert.Equal(1023, street.Points[^1].X, 0.1f);
        Assert.All(street.Points.Zip(street.Points.Skip(1)), s => Assert.True(Vector2.Distance(s.First, s.Second) <= 5.01f));
        Assert.Contains(notes, n => n.Contains("Tunnel"));
        Assert.NotEmpty(plan.Bridges);
        var house = Assert.Single(plan.Houses);
        Assert.Equal(12, house.Length, 0.1f);
        Assert.Equal(8.5f, house.Height);
        var field = Assert.Single(plan.Fields);
        Assert.Equal(1, field.Number);
        Assert.InRange(field.Area, 323f * 800 - 10, 323f * 800 + 10);          // the part inside the map
        Assert.All(field.Outline, p => Assert.InRange(p.X, -1023.01f, 1023));
        Assert.Single(plan.Woods);
        Assert.InRange(plan.Trees.Count, 300, 500);
        var lake = Assert.Single(plan.Lakes);
        Assert.True(plan.Heights.At(new Vector2(-250, 350)) < lake.Level);
        Assert.Contains("OpenStreetMap", HeightModel.Note(plan));
        Assert.Contains("Höhen: Probe", HeightModel.Note(plan));

        var file = Path.GetTempFileName();
        try
        {
            PlanStore.Save(file, plan);
            Assert.Equal(plan.Settings, PlanStore.Load(file).Settings);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Layers_can_be_left_out_and_too_high_country_is_pressed_together()
    {
        var (plan, notes) = RealWorldImport.Build(Data(), Heights(100, 600),
            new ImportChoice(Roads: false, Tracks: false, Buildings: false, Water: false, Fields: false, Forests: false));
        Assert.Empty(plan.Roads);
        Assert.Empty(plan.Houses);
        Assert.Empty(plan.Lakes);
        Assert.Empty(plan.Fields);
        Assert.Empty(plan.Trees);
        Assert.InRange(plan.Heights.H.Max(), 240, 254);
        Assert.Contains(notes, n => n.Contains("gestaucht"));
    }

    [Fact]
    public void A_line_leaving_and_entering_the_map_becomes_two_pieces_and_the_box_fits_a_turned_house()
    {
        var pieces = RealWorldImport.ClipLine([new(-50, 0), new(50, 0), new(200, 0), new(200, 50), new(0, 50)], 100);
        Assert.Equal(2, pieces.Count);
        Assert.Equal(100, pieces[0][^1].X);
        Assert.Equal(100, pieces[1][0].X);
        var turned = new Vector2[] { new(0, 0), new(8, 8), new(5, 11), new(-3, 3) };
        var (centre, along, length, depth) = RealWorldImport.Box(turned);
        Assert.Equal(8 * MathF.Sqrt(2), length, 0.01f);
        Assert.Equal(3 * MathF.Sqrt(2), depth, 0.01f);
        Assert.Equal(MathF.Abs(along.X), MathF.Abs(along.Y), 0.01f);
        Assert.True(Vector2.Distance(new Vector2(2.5f, 5.5f), centre) < 0.01f);
    }
}
