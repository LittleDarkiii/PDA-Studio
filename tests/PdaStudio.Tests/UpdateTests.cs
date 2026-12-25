using System.Numerics;
using PdaStudio.Generator;
using PdaStudio.Geo;
using PdaStudio.Render;
using MapArea = PdaStudio.Geo.MapArea;

namespace PdaStudio.Tests;

public class UpdateTests
{
    private static readonly MapArea Area = new(new GeoPoint(54.072, 11.794), 2048, "Probedorf");
    private static readonly LocalFrame Frame = new(Area.Centre);

    private static GeoFeature Make(string id, GeoLayer layer, params (double X, double Z)[] line) =>
        new(id, layer, "", new Dictionary<string, string>(), [[.. line.Select(p => Frame.FromLocal(p.X, p.Z))]]);

    private static (double, double)[] Square(double x, double z, double side) =>
        [(x, z), (x + side, z), (x + side, z + side), (x, z + side), (x, z)];

    private static GeoData Data(params GeoFeature[] features) => GeoData.Build(Area, features, "Test");

    private static readonly ElevationModel Flat = new()
    {
        Area = Area, Heights = [50, 50, 50, 50], Source = "", Resolution = 1, Recorded = "", Loaded = default, Credit = "Probe",
    };

    private static WorldPlan Plan(params GeoFeature[] features) => RealWorldImport.Build(Data(features), Flat, new ImportChoice()).Plan;

    [Fact]
    public void The_check_finds_broken_double_unjoined_and_built_over_things_and_corrects_a_copy()
    {
        var data = Data(
            Make("way/1", GeoLayer.VillageRoad, (-200, 0), (200, 0)),
            Make("way/2", GeoLayer.VillageRoad, (200, 0), (-200, 0)),            // the same road the other way round
            Make("way/3", GeoLayer.Track, (50, 100), (50, 2.5)),                  // stops 2.5 m short of the road
            Make("way/4", GeoLayer.Building, Square(-6, -6, 12)),                 // on the road
            Make("way/5", GeoLayer.Building, Square(100, 40, 10)),
            Make("way/6", GeoLayer.Building, Square(100.2, 40.1, 10)),            // once more
            Make("way/7", GeoLayer.Building, Square(150, 40, 1)),                 // a square metre
            Make("way/8", GeoLayer.Forest, Square(3000, 3000, 100)));
        var found = ImportCheck.Run(data).ToDictionary(f => f.Id, f => f.Cases.Select(c => c.Feature.Source.Id).ToList());
        Assert.Equal(["way/7"], found[ImportCheck.Broken]);
        Assert.Equal(["way/2", "way/6"], found[ImportCheck.Double].Order());
        Assert.Equal(["way/3"], found[ImportCheck.Gap]);
        Assert.Equal(["way/4"], found[ImportCheck.OnRoad]);
        Assert.Equal(["way/8"], found[ImportCheck.Outside]);

        var fixedData = ImportCheck.Fix(data, [ImportCheck.Broken, ImportCheck.Double, ImportCheck.Gap]);
        Assert.Equal(["way/1", "way/3", "way/4", "way/5", "way/8"], fixedData.Features.Select(f => f.Source.Id).Order());
        Assert.Equal(0, fixedData.Features.Single(f => f.Source.Id == "way/3").Parts[0][^1].Z, 0.01);
        Assert.Equal(8, data.Features.Count);                                      // the loaded data stay
        Assert.DoesNotContain(ImportCheck.Run(fixedData), f => f.Id == ImportCheck.Gap);
    }

    [Fact]
    public void An_update_takes_only_the_chosen_parts_and_the_changes_move_with_their_objects()
    {
        GeoFeature street = Make("way/1", GeoLayer.VillageRoad, (-400, 0), (400, 0)), lane = Make("way/2", GeoLayer.Track, (0, 100), (0, 500));
        GeoFeature house = Make("way/3", GeoLayer.Building, Square(100, 40, 10)), other = Make("way/4", GeoLayer.Building, Square(200, 40, 10));
        GeoFeature field = Make("way/5", GeoLayer.Farmland, Square(-800, -800, 300));
        var old = Plan(street, lane, house, other, field);
        // the new data: a house more, listed first; the old field track is gone
        var fresh = Plan(street, Make("way/9", GeoLayer.Building, Square(-100, 40, 10)), house, field);
        int movedHouse = old.Houses.ToList().FindIndex(h => h.Centre.X < 150), goneHouse = 1 - movedHouse;
        int track = old.Roads.ToList().FindIndex(r => r.Kind == RoadKind.Track), road = 1 - track;
        var edits = new MapEdits
        {
            Areas = { [$"h{movedHouse}"] = new AreaEdit { Height = 12 }, [$"h{goneHouse}"] = new AreaEdit { Height = 3 } },
            Roads = [new RoadEdit { Id = $"g{road}", Width = 9 }, new RoadEdit { Id = $"g{track}", Width = 3, Points = [[0, 100], [0, 500]] }],
            Fields = { [MapEdits.KeyOf(new Core.Field(1, [], old.Fields[0].Label, ""))] = new FieldEdit { Number = 7 } },
        };

        var update = PlanUpdate.Merge(old, fresh, edits, UpdateParts.Buildings | UpdateParts.Roads);
        Assert.Equal(2, update.Plan.Houses.Count);
        Assert.Equal(12, update.Edits.Areas[$"h{update.Plan.Houses.ToList().FindIndex(h => h.Centre.X > 0)}"].Height);
        Assert.Single(update.Edits.Areas);
        Assert.Single(update.Plan.Roads);
        Assert.Equal("g0", update.Edits.Roads[0].Id);
        Assert.False(update.Edits.Roads[1].Id.StartsWith('g'));                    // kept as a road of the user's own
        Assert.Equal(2, update.Lost.Count);
        Assert.Equal(7, Assert.Single(update.Edits.Fields).Value.Number);
        Assert.Equal(2, edits.Areas.Count);                                        // the old edits are untouched

        var nothing = PlanUpdate.Merge(old, fresh, edits, UpdateParts.Water);
        Assert.Same(old.Houses, nothing.Plan.Houses);
        Assert.Same(old.Roads, nothing.Plan.Roads);
        Assert.Empty(nothing.Lost);
        Assert.Equal(2, nothing.Edits.Areas.Count);
    }

    [Fact]
    public void A_real_place_names_its_sources_beside_exports_and_an_invented_map_does_not()
    {
        var home = Directory.CreateTempSubdirectory("pda").FullName;
        try
        {
            var session = new Session(home);
            session.CreateGenerated(Plan(Make("way/1", GeoLayer.VillageRoad, (-200, 0), (200, 0))), "agrar", "Quellen");
            session.Analyze();
            Assert.Contains("OpenStreetMap", session.Sources);
            Assert.Contains("Probe", session.Sources);
            session.WriteSources(home);
            Assert.Contains("ODbL", File.ReadAllText(Path.Combine(home, Session.SourcesFile)));

            var invented = Directory.CreateDirectory(Path.Combine(home, "erfunden")).FullName;
            session.CreateGenerated(MapGenerator.Generate(new GeneratorSettings { Size = 2048, Seed = 5 }), "agrar", "Erfunden");
            session.Analyze();
            Assert.Null(session.Sources);
            session.WriteSources(invented);
            Assert.Empty(Directory.GetFiles(invented));
        }
        finally { Directory.Delete(home, recursive: true); }
    }
}
