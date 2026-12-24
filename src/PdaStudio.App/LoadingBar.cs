using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PdaStudio.App;

/// <summary>
/// The loading bar: a row of small blocks like the loading sign. With a share it fills from the left and a light runs
/// through the filled part; without one (nobody knows how long it takes) a short train of blocks runs through.
/// </summary>
public sealed class LoadingBar : FrameworkElement
{
    private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(LoadingBar),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(LoadingBar),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _known;

    public LoadingBar() => IsVisibleChanged += (_, _) => BeginAnimation(PhaseProperty,
        IsVisible ? new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = RepeatBehavior.Forever } : null);

    /// <summary>How far the work is, 0 to 1.</summary>
    public double Share => (double)GetValue(ShareProperty);

    /// <summary>The work has no known length.</summary>
    public void Unknown()
    {
        _known = false;
        BeginAnimation(ShareProperty, null);
        SetValue(ShareProperty, 0d);
        InvalidateVisual();
    }

    /// <summary>
    /// The work is at <paramref name="from"/> now and will reach about <paramref name="to"/> in the given time. The bar
    /// gets slower towards the end and waits there, so it never claims more than has been done.
    /// </summary>
    public void Advance(double from, double to, double seconds)
    {
        double start = _known ? Math.Max(Share, from) : from;
        _known = true;
        BeginAnimation(ShareProperty, new DoubleAnimation(start, Math.Max(start, from + (to - from) * 0.95), TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
        });
    }

    protected override void OnRender(DrawingContext context)
    {
        var accent = ((SolidColorBrush)FindResource("Accent")).Color;
        double width = ActualWidth, height = ActualHeight, phase = (double)GetValue(PhaseProperty);
        int count = Math.Max(8, (int)(width / Math.Max(7, height * 1.2)));
        double step = width / count, gap = Math.Max(1.5, step * 0.2), filled = Share * count;
        var empty = new SolidColorBrush(accent) { Opacity = 0.12 };
        for (int i = 0; i < count; i++)
        {
            var box = new Rect(i * step, 0, Math.Max(1, step - gap), height);
            context.DrawRoundedRectangle(empty, null, box, 1.5, 1.5);
            double light;
            if (_known)
            {
                double part = Math.Clamp(filled - i, 0, 1);
                if (part <= 0) continue;
                // a light that runs through what is done, and the block being worked on glows
                double away = Math.Abs((double)i / count - (phase * 1.4 - 0.2));
                light = part * (0.6 + 0.4 * Math.Max(0, 1 - away / 0.12));
                if (i == (int)filled) light = 0.35 + 0.45 * (0.5 + 0.5 * Math.Sin(phase * 2 * Math.PI));
            }
            else
            {
                double behind = (phase * 1.35 - (double)i / count + 1.35) % 1.35;
                if (behind > 0.35) continue;
                light = Math.Pow(1 - behind / 0.35, 1.6);
            }
            context.DrawRoundedRectangle(new SolidColorBrush(accent) { Opacity = light }, null, box, 1.5, 1.5);
        }
    }
}
