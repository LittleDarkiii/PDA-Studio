using PdaStudio.Core;
using SkiaSharp;

namespace PdaStudio.Render;

/// <summary>
/// Keeps the layers of the preview that take long to draw and rarely change: trees, painted ground, buildings and
/// road meshes. Most are kept as shapes without colour, so that a new colour costs nothing; a layer is drawn again
/// only when its map, its size or its key differ. Exports draw without it.
/// </summary>
public sealed class RenderCache : IDisposable
{
    private readonly Dictionary<string, (string Key, SKBitmap Picture)> _layers = [];
    private readonly object _lock = new();
    private MapModel? _model;

    /// <summary>How many layers have been drawn so far.</summary>
    public int Drawn { get; private set; }

    /// <param name="tint">Set for a layer that holds only a shape; it is laid on the map in this colour.</param>
    internal void Put(SKCanvas target, MapModel model, string name, string key, int pixels, SKColor? tint, Action<SKCanvas> draw)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_model, model)) { Clear(); _model = model; }
            key = $"{pixels}|{key}";
            if (!_layers.TryGetValue(name, out var layer) || layer.Key != key)
            {
                if (layer.Picture is { } old) old.Dispose();
                var picture = new SKBitmap(new SKImageInfo(pixels, pixels, tint is null ? SKColorType.Rgba8888 : SKColorType.Alpha8, SKAlphaType.Premul));
                using (var canvas = new SKCanvas(picture))
                {
                    canvas.Clear(SKColors.Transparent);
                    draw(canvas);
                }
                picture.SetImmutable();
                _layers[name] = layer = (key, picture);
                Drawn++;
            }
            using var paint = new SKPaint { Color = tint ?? SKColors.Black };
            target.DrawBitmap(layer.Picture, 0, 0, paint);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            foreach (var (_, picture) in _layers.Values) picture.Dispose();
            _layers.Clear();
            _model = null;
        }
    }

    public void Dispose() => Clear();
}
