using System.Globalization;

namespace PdaStudio.Text;

/// <summary>
/// The program's two languages. The German sentence in the source is the key; en.tsv holds the English one.
/// What has no entry stays German, so a forgotten text is readable instead of empty.
/// </summary>
public static class L
{
    public const string German = "de", English = "en";

    /// <summary>German until the program says otherwise, so the library and the tests behave as before.</summary>
    public static string Language { get; private set; } = German;

    public static bool IsEnglish => Language == English;

    /// <summary>How numbers and dates are written on screen. Files keep the invariant form.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("de-DE");

    private static readonly Lazy<Dictionary<string, string>> Table = new(Load);

    /// <summary>Set once at program start, before anything builds texts.</summary>
    public static void Use(string language)
    {
        Language = language == English ? English : German;
        Culture = CultureInfo.GetCultureInfo(IsEnglish ? "en-GB" : "de-DE");
    }

    /// <summary>German Windows gets German, every other one English.</summary>
    public static string OfSystem() => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == German ? German : English;

    public static string T(string german) => IsEnglish && Table.Value.TryGetValue(Key(german), out var english) ? english : german;

    // raw strings carry the line breaks of the checked out file, which differ from one computer to the next
    public static string Key(string german) => german.Replace("\r\n", "\n");

    /// <summary>For texts with values in them: <c>F($"{count} Felder")</c> is looked up as "{0} Felder".</summary>
    public static string F(FormattableString german) =>
        string.Format(CultureInfo.CurrentCulture, T(german.Format), german.GetArguments());

    /// <summary>The same for texts that go into files: numbers with a decimal point in both languages.</summary>
    public static string I(FormattableString german) =>
        string.Format(CultureInfo.InvariantCulture, T(german.Format), german.GetArguments());

    public static IReadOnlyDictionary<string, string> Entries => Table.Value;

    private static Dictionary<string, string> Load()
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(L).Assembly.GetManifestResourceStream("en.tsv")!;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0 || line.StartsWith('#')) continue;
            table[Key(Unescape(line[..tab]))] = Unescape(line[(tab + 1)..]);
        }
        return table;
    }

    // line breaks and tabs are written as \n, \r and \t so that one entry is one line
    public static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var b = new System.Text.StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 >= s.Length) { b.Append(s[i]); continue; }
            b.Append(s[++i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var other => other });
        }
        return b.ToString();
    }
}
