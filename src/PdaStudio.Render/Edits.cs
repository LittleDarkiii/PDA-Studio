using PdaStudio.Text;
using System.Numerics;
using PdaStudio.Core;
using PdaStudio.Generator;
using SkiaSharp;

namespace PdaStudio.Render;

public enum MapLayer { Relief, Forest, Paths, Fields, Water, Roads, Buildings, Labels }

public sealed class LabelEdit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public float X { get; set; }
    public float Z { get; set; }
    public float Size { get; set; } = 1;
}

public sealed class PlaceEdit
{
    public bool Removed { get; set; }
    public float? X { get; set; }
    public float? Z { get; set; }
    public string? Name { get; set; }
    public PlaceKind? Kind { get; set; }
}

public sealed class AddedPlace
{
    public string Id { get; set; } = "eigen:" + Guid.NewGuid().ToString("N");
    public PlaceKind Kind { get; set; }
    public string Name { get; set; } = "";
    public float X { get; set; }
    public float Z { get; set; }
}

public sealed class FieldEdit
{
    public int? Number { get; set; }
    public bool Hidden { get; set; }
}

/// <summary>
/// A texture of the user's own for roads or ways. It is repeated over the ground, so it should be seamless.
/// A small copy is kept in the project; <see cref="File"/> remembers where it came from.
/// </summary>
public sealed record OwnTexture
{
    public const int Pixels = 256;      // longest side of the stored copy

    public string Name { get; init; } = "";
    public string File { get; init; } = "";
    public byte[] Png { get; init; } = [];
    /// <summary>Width of one repeat on the ground.</summary>
    public float Metres { get; set; } = 8;

    public static OwnTexture FromFile(string path, float metres = 8)
    {
        var swatch = Swatch.Load(System.IO.File.ReadAllBytes(path), Pixels)
                     ?? throw new InvalidDataException(L.T("Diese Textur kann nicht gelesen werden. Möglich sind PNG, JPG, BMP, WEBP und DDS (BC1, BC3, BC7)."));
        var (width, height, rgba) = swatch.Picture();
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;        // a ground texture is solid
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new OwnTexture { Name = System.IO.Path.GetFileName(path), File = path, Png = png.ToArray(), Metres = metres };
    }
}

/// <summary>
/// Everything the user corrected by hand. It is kept apart from the analysis, which is read again from the map
/// each time; a correction whose object no longer exists is simply without effect.
/// </summary>
public sealed class MapEdits
{
    public HashSet<MapLayer> HiddenLayers { get; set; } = [];
    /// <summary>Style setting (the JSON name of a colour, e.g. "wasser") to "#RRGGBB".</summary>
    public Dictionary<string, string> Colors { get; set; } = [];
    public float SymbolSize { get; set; } = 1;
    /// <summary>Factors on the style's road and field edge widths; font name replaces the style's.</summary>
    public float RoadLine { get; set; } = 1;
    /// <summary>Roads, ways and yards with the textures of the map instead of the colours of the style.</summary>
    public bool Textures { get; set; } = true;
    /// <summary>The user's own textures for tarmac roads and for field ways; they go before the map's.</summary>
    public OwnTexture? RoadTexture { get; set; }
    public OwnTexture? TrackTexture { get; set; }
    public float FieldLine { get; set; } = 1;
    public string? Font { get; set; }
    public float NumberSize { get; set; } = 1;
    public List<LabelEdit> Labels { get; set; } = [];
    public Dictionary<string, PlaceEdit> Places { get; set; } = [];
    public List<AddedPlace> AddedPlaces { get; set; } = [];
    public Dictionary<string, FieldEdit> Fields { get; set; } = [];
    /// <summary>Roads drawn, changed or removed: applied to a generated map, only a planning layer on an existing one.</summary>
    public List<RoadEdit> Roads { get; set; } = [];
    /// <summary>Buildings, water and woods of a generated map that the user moved, changed or removed.</summary>
    public Dictionary<string, AreaEdit> Areas { get; set; } = [];
    /// <summary>The user's own symbols this project uses, so that it needs no library to be drawn.</summary>
    public Dictionary<string, CustomIcon> Icons { get; set; } = [];
    /// <summary>Kind of place (its name) to the id of the symbol all of them get.</summary>
    public Dictionary<string, string> KindIcons { get; set; } = [];
    /// <summary>Key of one place to the id of its symbol; this goes before the kind's.</summary>
    public Dictionary<string, string> PlaceIcons { get; set; } = [];

    public CustomIcon? IconOf(string key, Place place) =>
        (PlaceIcons.GetValueOrDefault(key) ?? KindIcons.GetValueOrDefault(place.Kinds[0].ToString())) is { } id ? Icons.GetValueOrDefault(id) : null;

    /// <summary>Gives a kind of place, or one place, a symbol of the user's own; null takes it away again.</summary>
    public void Assign(Dictionary<string, string> into, string target, CustomIcon? icon)
    {
        if (icon is null) into.Remove(target);
        else
        {
            into[target] = icon.Id;
            Icons[icon.Id] = icon;
        }
        foreach (var unused in Icons.Keys.Where(id => !KindIcons.ContainsValue(id) && !PlaceIcons.ContainsValue(id)).ToList()) Icons.Remove(unused);
    }

    /// <summary>Material (as listed by the analysis) to what it shows.</summary>
    public Dictionary<string, SurfaceKind> Materials { get; set; } = [];

    public MapStyle Apply(MapStyle style) => style.With(Colors).With(RoadLine, FieldLine, Font);

    public bool Shows(MapLayer layer) => !HiddenLayers.Contains(layer);

    public static string KeyOf(Place place) => FormattableString.Invariant($"{place.File}@{place.Position.X:0},{place.Position.Y:0}");
    public static string KeyOf(Field field) => FormattableString.Invariant($"{field.LabelPosition.X:0},{field.LabelPosition.Y:0}");

    /// <summary>The places as they are to be drawn, each with the key under which it is edited.</summary>
    public List<(string Key, Place Place)> PlacesOf(MapModel model)
    {
        var result = new List<(string, Place)>();
        foreach (var place in model.Places)
        {
            var key = KeyOf(place);
            if (!Places.TryGetValue(key, out var e)) { result.Add((key, place)); continue; }
            if (e.Removed) continue;
            result.Add((key, place with
            {
                Position = new Vector2(e.X ?? place.Position.X, e.Z ?? place.Position.Y),
                Name = e.Name ?? place.Name,
                Kinds = e.Kind is { } kind ? [kind] : place.Kinds,
            }));
        }
        result.AddRange(AddedPlaces.Select(a => (a.Id, new Place([a.Kind], a.Name, new Vector2(a.X, a.Z), a.Id))));
        return result;
    }

    public List<Field> FieldsOf(MapModel model) => model.Fields
        .Select(f => Fields.TryGetValue(KeyOf(f), out var e) ? e.Hidden ? null : f with { Number = e.Number ?? f.Number } : f)
        .OfType<Field>().ToList();

    public void MovePlace(string key, float x, float z)
    {
        if (AddedPlaces.FirstOrDefault(a => a.Id == key) is { } own) (own.X, own.Z) = (x, z);
        else (Entry(key).X, Entry(key).Z) = (x, z);
    }

    public void RemovePlace(string key)
    {
        if (AddedPlaces.RemoveAll(a => a.Id == key) == 0) Entry(key).Removed = true;
    }

    public void ChangeKind(string key, PlaceKind kind)
    {
        if (AddedPlaces.FirstOrDefault(a => a.Id == key) is { } own) (own.Kind, own.Name) = (kind, MapAnalyzer.NameOf(kind));
        else Entry(key).Kind = kind;
    }

    private PlaceEdit Entry(string key) => Places.TryGetValue(key, out var e) ? e : Places[key] = new PlaceEdit();
}
