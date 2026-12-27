using PdaStudio.Text;
using System.Text.Json.Serialization;

namespace PdaStudio.Generator;

public enum Landscape { Flachland, Norddeutschland, Huegel, Sueddeutschland, Skandinavien, Bergland, Alpen }
public enum Waters { Keine, EinSee, Seen, Fluss, Flusssystem, FluesseUndSeen }

public enum Agriculture { Wenig, Normal, Viel }

public enum Settlements { Doerfer, Kleinstadt, Stadt }
public enum Woodland { Wenig, Normal, Viel }
public enum Yards { Kompakt, Gross, SehrGross }
/// <summary>How many roads lead through the land. Normal is first, so that it is the default.</summary>
public enum RoadNet { Normal, Sparsam, Dicht }

public sealed record GeneratorSettings
{
    public const int Version = 10;
    public ulong Seed { get; init; } = 1;
    /// <summary>Edge length in metres. The height model for the editor needs 2048, 4096 or 8192.</summary>
    public int Size { get; init; } = 2048;
    public Landscape Landscape { get; init; } = Landscape.Huegel;
    public Waters Waters { get; init; } = Waters.Flusssystem;
    public Agriculture Agriculture { get; init; } = Agriculture.Normal;
    public Settlements Settlements { get; init; } = Settlements.Doerfer;
    public Woodland Woodland { get; init; } = Woodland.Normal;
    /// <summary>Size of the plots of farms, sell points and works.</summary>
    public Yards Yards { get; init; } = Yards.Gross;
    /// <summary>Not written when normal: maps kept before this setting existed stay the same entry.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public RoadNet Roads { get; init; }
    /// <summary>Number of places; 0 follows the map size.</summary>
    public int Places { get; init; }
    /// <summary>Number of farms; 0 follows the map size.</summary>
    public int Farms { get; init; }
    /// <summary>The name of the real place a map was made from; such a map cannot be generated again from its seed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RealPlace { get; init; }
    /// <summary>The sources of a real map, which whoever publishes it has to name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Credit { get; init; }

    /// <summary>A template: only the ground, everything on it is the user's to draw.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Blank { get; init; }

    public void Check()
    {
        if (Size is < 512 or > 8192) throw new ArgumentException(L.T("Die Kartengröße muss zwischen 512 und 8192 Metern liegen."));
    }
}

/// <summary>What a landscape type means for the ground. Heights in metres.</summary>
/// <param name="Relief">Difference between lowest and highest point.</param>
/// <param name="Hill">Typical distance between hill tops.</param>
/// <param name="Ridges">0 = round hills, 1 = sharp ridges.</param>
/// <param name="Sharpness">Above 1 widens the flat valley floors.</param>
public sealed record Profile(float Relief, float Hill, float Ridges, float Sharpness, float MaxSlope)
{
    public static Profile Of(Landscape landscape) => landscape switch
    {
        Landscape.Flachland => new(12, 900, 0.0f, 1.0f, 0.12f),
        Landscape.Norddeutschland => new(16, 700, 0.05f, 1.1f, 0.15f),
        Landscape.Huegel => new(55, 700, 0.1f, 1.3f, 0.30f),
        Landscape.Sueddeutschland => new(75, 800, 0.2f, 1.4f, 0.35f),
        Landscape.Skandinavien => new(85, 600, 0.35f, 1.2f, 0.45f),
        Landscape.Bergland => new(135, 1200, 0.5f, 1.5f, 0.55f),
        _ => new(200, 1800, 0.45f, 1.5f, 0.60f),
    };
}
