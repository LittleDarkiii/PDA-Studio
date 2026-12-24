using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PdaStudio.App;

/// <summary>
/// Loading sign: the four parcels of the program's mark. A soft wave goes round them clockwise; each one rises a
/// little and lights up as it passes, without any jump.
/// </summary>
public sealed class Spinner : FrameworkElement
{
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(Spinner),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Spinner() => IsVisibleChanged += (_, _) => BeginAnimation(PhaseProperty,
        IsVisible ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(2.2)) { RepeatBehavior = RepeatBehavior.Forever } : null);

    protected override void OnRender(DrawingContext context)
    {
        double size = Math.Min(ActualWidth, ActualHeight), phase = (double)GetValue(PhaseProperty);
        context.PushTransform(new ScaleTransform(size / 40, size / 40));       // the mark is drawn 40 wide
        for (int i = 0; i < Art.Parcels.Length; i++)
        {
            var (shape, colour) = Art.Parcels[i];
            double wave = 0.5 + 0.5 * Math.Cos((phase - i / 4.0) * 2 * Math.PI);
            wave *= wave;
            var centre = shape.Bounds.Location + (Vector)shape.Bounds.Size / 2;
            context.PushTransform(new ScaleTransform(0.86 + 0.14 * wave, 0.86 + 0.14 * wave, centre.X, centre.Y));
            context.DrawGeometry(new SolidColorBrush(colour) { Opacity = 0.28 + 0.72 * wave }, null, shape);
            context.Pop();
        }
        context.Pop();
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
