using System.Text.RegularExpressions;
using PdaStudio.Text;

namespace PdaStudio.Tests;

public class LanguageTests
{
    private static readonly string Source = FindSource();

    private static string FindSource()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "PdaStudio.App"))) folder = folder.Parent;
        return Path.Combine(folder!.FullName, "src");
    }

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(Source, pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains("PdaStudio.Text"));

    private static SortedSet<int> Places(string text) =>
        [.. Regex.Matches(text.Replace("{{", "").Replace("}}", ""), @"\{(\d+)").Select(m => int.Parse(m.Groups[1].Value))];

    [Fact]
    public void Every_text_in_XAML_has_an_English_one()
    {
        var missing = Files("*.xaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{app:T '((?:\\.|[^'\\])*)'\}").Select(m => m.Groups[1].Value))
            .Select(v => System.Net.WebUtility.HtmlDecode(Regex.Replace(v, @"\\(.)", "$1")))
            .Where(key => !L.Entries.ContainsKey(key)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_plain_text_in_the_code_has_an_English_one()
    {
        var missing = Files("*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bL\.T\(""((?:\\.|[^""\\])*)""\)").Select(m => Regex.Unescape(m.Groups[1].Value)))
            .Where(key => !L.Entries.ContainsKey(key)).Distinct().ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Both_languages_use_the_same_values()
    {
        var wrong = L.Entries.Where(e => !Places(e.Key).SetEquals(Places(e.Value)) && e.Key != "{0} {1}").Select(e => e.Key).ToList();
        Assert.Empty(wrong);
    }

    [Fact]
    public void German_is_what_the_library_speaks_unless_told_otherwise()
    {
        Assert.Equal("Ein Fluss", L.T("Ein Fluss"));
        Assert.Equal("3 Höfe", L.F($"{3} Höfe"));
    }
}
