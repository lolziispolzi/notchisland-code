using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotchIsland.Views;

/// <summary>CPU, memory, network and disk at a glance.</summary>
public partial class SystemView : UserControl
{
    public SystemView() => InitializeComponent();
}

/// <summary>One gauge: a ring with the value in the middle, a title above and a detail below.</summary>
public sealed class StatTile : Grid
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(StatTile), new(null, Changed));
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(string), typeof(StatTile), new(null, Changed));
    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(nameof(Detail), typeof(string), typeof(StatTile), new(null, Changed));
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(StatTile), new(0.0, Changed));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(StatTile), new(Brushes.White, Changed));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(StatTile), new(null, Changed));

    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Value { get => (string?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string? Detail { get => (string?)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }
    /// <summary>0…1 fills the ring; negative shows a glyph instead.</summary>
    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public string? Glyph { get => (string?)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    private readonly TextBlock _title = new() { FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(0x73, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _value = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _detail = new() { FontSize = 10, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Ellipse _track = new() { Width = 70, Height = 70, StrokeThickness = 6, Stroke = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)) };
    private readonly Path _arc = new() { StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock _glyph = new() { FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };

    public StatTile()
    {
        Margin = new Thickness(4, 0, 4, 0);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var ring = new Grid { Width = 70, Height = 70, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        ring.Children.Add(_track);
        ring.Children.Add(_arc);
        ring.Children.Add(_glyph);
        ring.Children.Add(_value);
        _glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        SetRow(ring, 1);
        SetRow(_detail, 2);
        Children.Add(_title);
        Children.Add(ring);
        Children.Add(_detail);
        Update();
    }

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((StatTile)d).Update();

    private void Update()
    {
        _title.Text = Title;
        _value.Text = Value;
        _detail.Text = Detail;
        _arc.Stroke = Accent;
        _glyph.Foreground = Accent;
        var showsRing = Fraction >= 0;
        _glyph.Text = showsRing ? "" : Glyph;
        _value.Margin = showsRing ? new Thickness(0) : new Thickness(0, 22, 0, 0);
        _value.FontSize = showsRing ? 13 : 11;
        _track.Visibility = showsRing ? Visibility.Visible : Visibility.Hidden;
        _arc.Data = showsRing ? Arc(Math.Clamp(Fraction, 0, 0.9999), 35, 3) : null;
    }

    private static Geometry? Arc(double fraction, double radius, double inset)
    {
        if (fraction <= 0.001) return null;
        var r = radius - inset;
        var angle = fraction * 2 * Math.PI;
        var start = new Point(radius, inset);
        var end = new Point(radius + r * Math.Sin(angle), radius - r * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        return geometry;
    }
}
