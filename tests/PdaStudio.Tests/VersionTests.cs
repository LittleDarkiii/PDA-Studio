using PdaStudio.Core;
using PdaStudio.Generator;
using PdaStudio.Render;

namespace PdaStudio.Tests;

public class VersionTests
{
    private static readonly Lazy<WorldPlan> Sample = new(() => MapGenerator.Generate(new GeneratorSettings { Seed = 5, Size = 1024 }));

    private static Session NewSession()
    {
        var session = new Session(Directory.CreateTempSubdirectory("pdaversion").FullName);
        session.CreateGenerated(Sample.Value, "agrar", "Probe");
        session.Analyze();
        session.RenderPreview(512);
        session.Save();
        return session;
    }

    [Fact]
    public void Restoring_gives_the_same_picture_and_keeps_what_was_there()
    {
        var session = NewSession();
        var picture = session.RenderPreview(512);
        session.CreateVersion("Anfang");
        var version = session.Versions().Single(v => v.Info.Name == "Anfang");

        session.Edit(e => e.AddedPlaces.Add(new() { Kind = PlaceKind.Fuel, Name = "Tanke", X = 10, Z = 10 }));
        session.Project.Style = "minimal";
        session.Project.FieldNumbers = false;
        session.Save();
        var changed = session.RenderPreview(512);
        Assert.NotEqual(picture, changed);
        var lines = session.ChangesSince(version);
        Assert.Contains(lines, l => l.Contains("Tanke") && l.Contains("neu"));
        Assert.Contains("Kartenstil: agrar → minimal", lines);
        Assert.Contains("Feldnummern: an → aus", lines);

        Assert.False(session.RestoreVersion(version.File));
        Assert.Equal(picture, session.RenderPreview(512));
        Assert.Empty(session.ChangesSince(version));
        // nothing is lost: the state from before the restore can be taken back
        var back = session.Versions().First(v => v.Info.Name.StartsWith("Vor dem Zurückholen"));
        session.RestoreVersion(back.File);
        Assert.Equal(changed, session.RenderPreview(512));
    }

    [Fact]
    public void The_first_change_after_opening_keeps_the_state_from_before()
    {
        var session = NewSession();
        var path = session.ProjectPath!;
        var again = new Session(Path.GetDirectoryName(path)!);
        again.OpenProject(path);
        again.Save();                                    // saving without a change makes no version
        Assert.Empty(again.Versions());
        again.Edit(e => e.SymbolSize = 1.5f);
        again.Edit(e => e.SymbolSize = 1.7f);
        var auto = Assert.Single(again.Versions());
        Assert.True(auto.Info.Automatic);
        Assert.Equal(1f, auto.Data.Edits.SymbolSize);
    }

    [Fact]
    public void Versions_are_named_deleted_limited_and_copied_along()
    {
        var session = NewSession();
        session.CreateVersion("  ");
        var file = session.Versions()[0].File;
        session.RenameVersion(file, "Gut so");
        Assert.Equal("Gut so", session.Versions()[0].Info.Name);

        for (int i = 0; i < VersionStore.AutomaticKept + 5; i++)
            VersionStore.Add(session.ProjectPath!, session.Project, null, null, new VersionInfo("auto " + i, DateTime.Now.AddSeconds(i), Automatic: true));
        var all = session.Versions();
        Assert.Equal(VersionStore.AutomaticKept, all.Count(v => v.Info.Automatic));
        Assert.Contains(all, v => v.Info.Name == "Gut so");

        var copy = Path.Combine(Directory.CreateTempSubdirectory("pdakopie").FullName, "Kopie" + ProjectFile.Extension);
        session.SaveAs(copy);
        Assert.Equal(all.Count, session.Versions().Count);
        session.DeleteVersion(session.Versions().Single(v => v.Info.Name == "Gut so").File);
        Assert.DoesNotContain(session.Versions(), v => v.Info.Name == "Gut so");
    }
}
