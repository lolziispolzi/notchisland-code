using System.Windows;
using System.Windows.Media;

namespace NotchIsland.Views;

/// <summary>Animated equalizer bars shown beside the island while music plays.</summary>
public sealed class AudioBars : FrameworkElement
{
    private static readonly double[] Speeds = { 5.1, 6.7, 4.3, 7.9 };

    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(AudioBars),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    private DateTime _lastFrame;

    public AudioBars()
    {
        // Redraw ~24 times a second, only while visible.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) CompositionTarget.Rendering += OnFrame;
            else CompositionTarget.Rendering -= OnFrame;
        };
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        if ((now - _lastFrame).TotalSeconds < 1.0 / 24) return;
        _lastFrame = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var t = DateTime.Now.TimeOfDay.TotalSeconds;
        const double barWidth = 3, gap = 2;
        var height = ActualHeight;
        for (var i = 0; i < Speeds.Length; i++)
        {
            var h = height * (0.3 + 0.7 * Math.Abs(Math.Sin(t * Speeds[i] + i)));
            var x = i * (barWidth + gap);
            dc.DrawRoundedRectangle(BarBrush, null, new Rect(x, (height - h) / 2, barWidth, h), 1.5, 1.5);
        }
    }
}
