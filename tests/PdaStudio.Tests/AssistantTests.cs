using PdaStudio.Generator;

namespace PdaStudio.Tests;

public class AssistantTests
{
    private static Proposal Read(string text) => Assistant.Read(text, new GeneratorSettings());

    [Fact]
    public void The_example_of_the_project_description()
    {
        var p = Read("Erstelle ein norddeutsches 4x4-km-Kartenlayout mit zwei Dörfern, einem Fluss, mehreren kleinen Seen und überwiegend großen Feldern.");
        Assert.Equal(4096, p.Settings.Size);
        Assert.Equal(Landscape.Norddeutschland, p.Settings.Landscape);
        Assert.Equal(Waters.FluesseUndSeen, p.Settings.Waters);
        Assert.Equal(2, p.Settings.Places);
        Assert.Equal(Settlements.Doerfer, p.Settings.Settlements);
        Assert.Equal(Agriculture.Viel, p.Settings.Agriculture);
        Assert.Empty(p.Unknown);
        Assert.Contains(p.Notes, n => n.Contains("Seen"));
    }

    [Theory]
    [InlineData("flach ohne Wasser", Landscape.Flachland, Waters.Keine)]
    [InlineData("Alpen mit einem See", Landscape.Alpen, Waters.EinSee)]
    [InlineData("Hügelland mit Fluss und Bächen", Landscape.Huegel, Waters.Flusssystem)]
    [InlineData("bayerisch, ein Fluss", Landscape.Sueddeutschland, Waters.Fluss)]
    [InlineData("keine Berge, mehrere Seen", Landscape.Flachland, Waters.Seen)]
    [InlineData("skandinavisch ohne Fluss", Landscape.Skandinavien, Waters.Keine)]
    public void Landscape_and_water(string text, Landscape land, Waters waters)
    {
        var s = Read(text).Settings;
        Assert.Equal(land, s.Landscape);
        Assert.Equal(waters, s.Waters);
    }

    [Fact]
    public void Towns_farms_yards_wood_roads_style_and_seed()
    {
        var p = Read("eine Stadt und drei Dörfer, 5 große Höfe, wenig Wald, viele Straßen, Satellit, Seed 4711");
        var s = p.Settings;
        Assert.Equal((Settlements.Stadt, 4, 5, Yards.Gross, Woodland.Wenig, RoadNet.Dicht, 4711UL), (s.Settlements, s.Places, s.Farms, s.Yards, s.Woodland, s.Roads, s.Seed));
        Assert.Equal("satellit", p.Style);
    }

    [Fact]
    public void What_is_not_said_stays_and_what_is_not_possible_is_said()
    {
        var current = new GeneratorSettings { Seed = 9, Size = 4096, Woodland = Woodland.Viel };
        var p = Assistant.Read("20 Höfe, ein Bahnhof und ein Drachenhort, 6 km", current);
        Assert.Equal((9UL, Woodland.Viel, 12), (p.Settings.Seed, p.Settings.Woodland, p.Settings.Farms));
        Assert.Equal(8192, p.Settings.Size);
        Assert.Contains(p.Notes, n => n.Contains("Eisenbahn"));
        Assert.Contains(p.Notes, n => n.Contains("12"));
        Assert.Contains(p.Unknown, u => u.Contains("drachenhort"));
        Assert.Equal(current, Assistant.Read("", current).Settings);
    }

    [Fact]
    public void What_the_land_had_no_room_for_is_said_after_generating()
    {
        var wanted = Read("4 km, norddeutsch, zwei Dörfer, große Felder, Seed 77").Settings;
        var plan = MapGenerator.Generate(wanted);
        Assert.Empty(plan.Woods);
        Assert.Contains(Assistant.Shortfalls(plan), l => l.Contains("Wald"));
        // the advice given there works
        Assert.NotEmpty(MapGenerator.Generate(wanted with { Woodland = Woodland.Viel }).Woods);
    }
}

public class EnglishAssistantTests
{
    private static Proposal Read(string text) => Assistant.ReadEnglish(text, new GeneratorSettings());

    [Fact]
    public void The_example_in_English()
    {
        var p = Read("Create a north German 4x4 km map layout with two villages, one river, several small lakes and mostly large fields.");
        Assert.Equal(4096, p.Settings.Size);
        Assert.Equal(Landscape.Norddeutschland, p.Settings.Landscape);
        Assert.Equal(Waters.FluesseUndSeen, p.Settings.Waters);
        Assert.Equal(2, p.Settings.Places);
        Assert.Equal(Settlements.Doerfer, p.Settings.Settlements);
        Assert.Equal(Agriculture.Viel, p.Settings.Agriculture);
        Assert.Empty(p.Unknown);
        Assert.Contains(p.Notes, n => n.Contains("lakes"));
    }

    [Theory]
    [InlineData("flat without water", Landscape.Flachland, Waters.Keine)]
    [InlineData("alps with a lake", Landscape.Alpen, Waters.EinSee)]
    [InlineData("hills with river and streams", Landscape.Huegel, Waters.Flusssystem)]
    [InlineData("bavarian, one river", Landscape.Sueddeutschland, Waters.Fluss)]
    [InlineData("no mountains, several lakes", Landscape.Flachland, Waters.Seen)]
    [InlineData("scandinavian without river", Landscape.Skandinavien, Waters.Keine)]
    public void Landscape_and_water(string text, Landscape land, Waters waters)
    {
        var s = Read(text).Settings;
        Assert.Equal(land, s.Landscape);
        Assert.Equal(waters, s.Waters);
    }

    [Fact]
    public void Towns_farms_yards_wood_roads_style_and_seed()
    {
        var p = Read("a town and three villages, 5 large farms, little forest, many roads, satellite, seed 4711");
        var s = p.Settings;
        Assert.Equal((Settlements.Stadt, 4, 5, Yards.Gross, Woodland.Wenig, RoadNet.Dicht, 4711UL), (s.Settlements, s.Places, s.Farms, s.Yards, s.Woodland, s.Roads, s.Seed));
        Assert.Equal("satellit", p.Style);
    }

    [Fact]
    public void What_is_not_possible_is_said()
    {
        var p = Read("20 farms, a train station and a dragon lair, 6 km");
        Assert.Equal(12, p.Settings.Farms);
        Assert.Equal(8192, p.Settings.Size);
        Assert.Contains(p.Notes, n => n.Contains("Railways"));
        Assert.Contains(p.Unknown, u => u.Contains("dragon"));
    }
}
