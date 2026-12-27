using PdaStudio.Text;
using System.Windows;
using System.Windows.Media;

namespace PdaStudio.App;

/// <summary>
/// The colour themes. A theme replaces the brushes of Theme/Tokens.xaml before the window is built; styles and window
/// take them as dynamic resources. Some drawings are made once, so changing the theme needs a new start.
/// </summary>
internal static class Themes
{
    /// <param name="Colours">In the order of <see cref="Keys"/>.</param>
    public sealed record Theme(string Id, string Name, string Note, string[] Colours)
    {
        public Color this[string key] => (Color)ColorConverter.ConvertFromString(Colours[Array.IndexOf(Keys, key)]);
    }

    public static readonly string[] Keys =
    [
        "Bg0", "Bg1", "Surface1", "Surface2", "Surface3", "Line", "Text", "Muted", "Faint",
        "Accent", "AccentHover", "AccentSoft", "AccentLine", "OnAccent", "Sand", "Overlay", "Veil", "Hover",
    ];

    public static readonly Theme[] All =
    [
        new("flurkarte", "Flurkarte", L.T("Graphit und Vermesser-Grün"),
        ["#0E1110", "#121615", "#171C1A", "#1F2523", "#2A3230", "#232A28", "#ECF2EF", "#98A6A1", "#66736F",
         "#3DD6A8", "#62E5BD", "#1C3DD6A8", "#663DD6A8", "#06231A", "#E3B968", "#F0171C1A", "#D9080A09", "#3A3A3A"]),
        new("nacht", L.T("Nachtschicht"), L.T("Dunkelblau, ruhig für lange Abende"),
        ["#0B0F17", "#0F141E", "#141B27", "#1C2534", "#2A364A", "#212B3B", "#EAF0FA", "#9AA8BF", "#69768D",
         "#5AA9F5", "#7FBEFA", "#1C5AA9F5", "#665AA9F5", "#051A30", "#E3B968", "#F0141B27", "#D9060910", "#34425A"]),
        new("ernte", L.T("Erntezeit"), L.T("Warmes Braun und Weizengelb"),
        ["#120F0C", "#171310", "#1D1814", "#27201A", "#383026", "#2C251E", "#F5EFE6", "#B0A28F", "#7D705F",
         "#E8A948", "#F2BD68", "#1CE8A948", "#66E8A948", "#2B1A02", "#E07A62", "#F01D1814", "#D90B0907", "#453B2F"]),
        new("flieder", L.T("Flieder"), L.T("Dunkel mit sanftem Violett"),
        ["#100E15", "#14121B", "#1A1723", "#232030", "#332E46", "#29253A", "#F1EEF9", "#A8A1BD", "#77708C",
         "#B39DFF", "#C6B5FF", "#1CB39DFF", "#66B39DFF", "#1B0F45", "#E3B968", "#F01A1723", "#D909080D", "#403A57"]),
        new("papier", L.T("Papier"), L.T("Hell, wie eine gedruckte Karte"),
        ["#E9E6DD", "#F3F1EA", "#FFFFFF", "#EEEBE2", "#DDD9CD", "#D8D4C7", "#1C2421", "#525F5A", "#7C8782",
         "#0F7D5C", "#0B684C", "#1F0F7D5C", "#660F7D5C", "#FFFFFF", "#8F6410", "#F5FFFFFF", "#99413D34", "#CFCABD"]),
    ];

    public static Theme Current { get; private set; } = All[0];

    public static void Apply(string id)
    {
        Current = All.FirstOrDefault(t => t.Id == id) ?? All[0];
        var resources = Application.Current.Resources;
        foreach (var key in Keys) resources[key] = new SolidColorBrush(Current[key]);
    }
}
