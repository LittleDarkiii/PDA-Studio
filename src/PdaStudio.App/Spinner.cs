using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PdaStudio.App;

/// <summary>Loading sign: the parcels of a field map, worked one after the other.</summary>
public sealed class Spinner : FrameworkElement
{
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(Spinner),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Spinner() => IsVisibleChanged += (_, _) => BeginAnimation(PhaseProperty,
        IsVisible ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever } : null);

    protected override void OnRender(DrawingContext context)
    {
        var accent = ((SolidColorBrush)FindResource("Accent")).Color;
        double size = Math.Min(ActualWidth, ActualHeight), phase = (double)GetValue(PhaseProperty), cell = size / 3;
        int[] order = [0, 1, 2, 5, 8, 7, 6, 3, 4];
        for (int i = 0; i < 9; i++)
        {
            int at = order[i];
            double wave = (phase - i / 9.0 + 1) % 1, light = 0.14 + 0.86 * Math.Pow(1 - wave, 3);
            var box = new Rect(at % 3 * cell + cell * 0.08, at / 3 * cell + cell * 0.08, cell * 0.84, cell * 0.84);
            context.DrawRoundedRectangle(new SolidColorBrush(accent) { Opacity = light }, null, box, cell * 0.16, cell * 0.16);
        }
    }

    /// <summary>A slightly irregular closed line, the same for the same seed.</summary>
    internal static Geometry Contour(Point centre, double radius, double seed)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            Point At(int i)
            {
                double a = i * Math.PI / 36, r = radius * (1 + 0.09 * Math.Sin(3 * a + seed * 1.7) + 0.05 * Math.Sin(5 * a + seed * 4.1));
                return new Point(centre.X + r * Math.Cos(a), centre.Y + r * Math.Sin(a));
            }
            draw.BeginFigure(At(0), false, true);
            draw.PolyLineTo(Enumerable.Range(1, 71).Select(At).ToList(), true, true);
        }
        shape.Freeze();
        return shape;
    }
}
