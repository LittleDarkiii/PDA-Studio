using System.Diagnostics;
using PdaStudio.Generator;
using PdaStudio.Render;

/// <summary>"pdastudio neu": generates a map and writes picture, height model and data.</summary>
internal static class NewMap
{
    public static int Run(string[] args)
    {
        var settings = new GeneratorSettings();
        string output = "output/neu", style = "agrar";
        try
        {
            for (int i = 0; i + 1 < args.Length; i += 2)
            {
                var value = args[i + 1];
                switch (args[i])
                {
                    case "--seed": settings = settings with { Seed = ulong.Parse(value) }; break;
                    case "--groesse": settings = settings with { Size = int.Parse(value) }; break;
                    case "--landschaft": settings = settings with { Landscape = Enum.Parse<Landscape>(value, true) }; break;
                    case "--gewaesser": settings = settings with { Waters = Enum.Parse<Waters>(value, true) }; break;
                    case "--landwirtschaft": settings = settings with { Agriculture = Enum.Parse<Agriculture>(value, true) }; break;
                    case "--orte": settings = settings with { Settlements = Enum.Parse<Settlements>(value, true) }; break;
                    case "--strassen": settings = settings with { Roads = Enum.Parse<RoadNet>(value, true) }; break;
                    case "--anzahl": settings = settings with { Places = int.Parse(value) }; break;
                    case "--hoefe": settings = settings with { Farms = int.Parse(value) }; break;
                    case "--wald": settings = settings with { Woodland = Enum.Parse<Woodland>(value, true) }; break;
                    case "--plaetze": settings = settings with { Yards = Enum.Parse<Yards>(value, true) }; break;
                    case "--out": output = value; break;
                    case "--stil": style = value; break;
                    default: throw new ArgumentException($"Unbekannte Angabe: {args[i]}");
                }
            }
            var watch = Stopwatch.StartNew();
            var plan = MapGenerator.Generate(settings);
            var report = TerrainChecks.Run(plan);
            var made = watch.Elapsed.TotalSeconds;

            var folder = Path.Combine(output, $"{settings.Landscape}_{settings.Waters}_{settings.Size}_{settings.Seed}");
            GeneratedMap.Write(plan, folder, GeneratedMap.Picture(plan, style));

            Console.WriteLine($"{folder}: {made:0.0} s, Höhen {report.Lowest:0}–{report.Highest:0} m, steilste Stelle {report.SteepestPercent:0} %, " +
                              $"{plan.Rivers.Count} Wasserläufe, {plan.Lakes.Count} Seen, {plan.Villages.Count} Dörfer, {plan.Roads.Count} Wege, {plan.Bridges.Count} Brücken, {plan.Houses.Count} Häuser, {plan.Sites.Count} Betriebe, {plan.Fields.Count} Felder, {plan.Woods.Count} Wälder, {plan.Trees.Count} Bäume");
            foreach (var problem in report.Problems) Console.WriteLine("  ! " + problem);
            return report.Problems.Count == 0 ? 0 : 2;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException or IOException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
