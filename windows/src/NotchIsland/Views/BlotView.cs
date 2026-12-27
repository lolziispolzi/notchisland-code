using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NotchIsland.Views;

/// <summary>
/// Blot, the island's pet: a drop of the island itself. Drawn on a 300 × 145 grid, the same on
/// Mac and Android.
/// </summary>
public sealed class BlotView : Viewbox
{
    private const string Island = "M52 0C60 0 62 4 62 10V20C62 30 68 34 78 34H222C232 34 238 30 238 20V10C238 4 240 0 248 0Z";
    private const string Body = "M92 33C120 34 128 44 124 62C116 74 112 86 114 98C117 121 132 130 150 130C168 130 183 121 186 98C188 86 184 74 176 62C172 44 180 34 208 33Z";

    // Leans instead of turning, so the drop stays joined to the island.
    private readonly SkewTransform _sway = new(0, 0, 150, 34);
    private readonly ScaleTransform _blink = new(1, 1, 151, 91);
    private readonly Canvas _eyes = new();
    private readonly Path _laugh = Line("M131 95Q138 85 145 95M157 95Q164 85 171 95", Brushes.White, 4);
    private bool _happy;

    public BlotView()
    {
        Stretch = Stretch.Uniform;
        foreach (var (x, pupil) in new[] { (138.0, 140.0), (164.0, 162.0) })
        {
            _eyes.Children.Add(Oval(x, 91, 8, 10, Brushes.White));
            _eyes.Children.Add(Oval(pupil, 93, 4, 4, Brushes.Black));
        }
        _eyes.RenderTransform = _blink;
        _laugh.Visibility = Visibility.Collapsed;

        var body = new Canvas { RenderTransform = _sway };
        body.Children.Add(new Path { Data = Geometry.Parse(Body), Fill = Brushes.Black });
        body.Children.Add(Line("M124 92Q125 82 130 75", new SolidColorBrush(Color.FromArgb(0x59, 255, 255, 255)), 5));
        body.Children.Add(Line("M145 108Q151 114 157 108", Brushes.White, 3.5));
        body.Children.Add(_eyes);
        body.Children.Add(_laugh);

        var canvas = new Canvas { Width = 300, Height = 145 };
        canvas.Children.Add(body);
        canvas.Children.Add(new Path { Data = Geometry.Parse(Island), Fill = Brushes.Black });
        Child = canvas;

        Loaded += (_, _) => Animate();
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Laughing eyes and a quicker sway.</summary>
    public bool Happy
    {
        get => _happy;
        set
        {
            if (_happy == value) return;
            _happy = value;
            _eyes.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            _laugh.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded) Animate();
        }
    }

    private void Animate()
    {
        // Stands still when animations are turned off in Windows.
        if (!SystemParameters.ClientAreaAnimation) return;
        _sway.BeginAnimation(SkewTransform.AngleXProperty, new DoubleAnimation(-4, 4, TimeSpan.FromSeconds(_happy ? 0.7 : 2.2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
        var blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(4.5), RepeatBehavior = RepeatBehavior.Forever };
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.2))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.3))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.45))));
        _blink.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
    }

    private void Stop()
    {
        _sway.BeginAnimation(SkewTransform.AngleXProperty, null);
        _blink.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private static Path Line(string data, Brush brush, double width) => new()
    {
        Data = Geometry.Parse(data),
        Stroke = brush,
        StrokeThickness = width,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
    };

    private static Path Oval(double x, double y, double rx, double ry, Brush fill) =>
        new() { Data = new EllipseGeometry(new Point(x, y), rx, ry), Fill = fill };
}
