using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using NotchIsland.Core;

namespace NotchIsland.Views;

/// <summary>
/// Synced lyrics that keep the current line in the middle: the stack slides up as the
/// song plays, nearby lines fade and blur.
/// </summary>
public sealed class SyncedLyricsView : Canvas
{
    public static readonly DependencyProperty LyricsProperty = DependencyProperty.Register(
        nameof(Lyrics), typeof(Lyrics), typeof(SyncedLyricsView), new PropertyMetadata(null, (d, _) => ((SyncedLyricsView)d).Rebuild()));

    public static readonly DependencyProperty CurrentProperty = DependencyProperty.Register(
        nameof(Current), typeof(int?), typeof(SyncedLyricsView), new PropertyMetadata(null, (d, _) => ((SyncedLyricsView)d).Highlight(true)));

    public static readonly DependencyProperty LineSizeProperty = DependencyProperty.Register(
        nameof(LineSize), typeof(double), typeof(SyncedLyricsView), new PropertyMetadata(15.0, (d, _) => ((SyncedLyricsView)d).Rebuild()));

    public static readonly DependencyProperty CenteredProperty = DependencyProperty.Register(
        nameof(Centered), typeof(bool), typeof(SyncedLyricsView), new PropertyMetadata(false, (d, _) => ((SyncedLyricsView)d).Rebuild()));

    public static readonly DependencyProperty LineSpacingProperty = DependencyProperty.Register(
        nameof(LineSpacing), typeof(double), typeof(SyncedLyricsView), new PropertyMetadata(6.0, (d, _) => ((SyncedLyricsView)d).Rebuild()));

    /// <summary>A translation for each line, shown smaller underneath it.</summary>
    public static readonly DependencyProperty TranslationsProperty = DependencyProperty.Register(
        nameof(Translations), typeof(IReadOnlyList<string>), typeof(SyncedLyricsView), new PropertyMetadata(null, (d, _) => ((SyncedLyricsView)d).Rebuild()));

    public IReadOnlyList<string>? Translations { get => (IReadOnlyList<string>?)GetValue(TranslationsProperty); set => SetValue(TranslationsProperty, value); }
    public Lyrics? Lyrics { get => (Lyrics?)GetValue(LyricsProperty); set => SetValue(LyricsProperty, value); }
    public int? Current { get => (int?)GetValue(CurrentProperty); set => SetValue(CurrentProperty, value); }
    public double LineSize { get => (double)GetValue(LineSizeProperty); set => SetValue(LineSizeProperty, value); }
    public bool Centered { get => (bool)GetValue(CenteredProperty); set => SetValue(CenteredProperty, value); }
    public double LineSpacing { get => (double)GetValue(LineSpacingProperty); set => SetValue(LineSpacingProperty, value); }

    private readonly StackPanel _stack = new();
    private readonly TranslateTransform _offset = new();
    private readonly List<TextBlock> _lines = new();

    public SyncedLyricsView()
    {
        ClipToBounds = true;
        _stack.RenderTransform = _offset;
        Children.Add(_stack);
        SizeChanged += (_, _) =>
        {
            _stack.Width = ActualWidth;
            Highlight(false);
        };
        Rebuild();
    }

    private void Rebuild()
    {
        _stack.Children.Clear();
        _lines.Clear();
        _stack.Width = ActualWidth;
        var lyrics = Lyrics;
        if (lyrics is null) return;
        IEnumerable<string> texts = lyrics.IsSynced ? lyrics.Synced.Select(l => l.Text.Length == 0 ? "♪" : l.Text) : lyrics.Plain;
        var translations = Translations;
        var index = 0;
        foreach (var text in texts)
        {
            var block = new TextBlock
            {
                FontSize = LineSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = Centered ? TextAlignment.Center : TextAlignment.Left,
                Margin = new Thickness(0, 0, 0, LineSpacing),
                Opacity = lyrics.IsSynced ? 0.35 : 0.85,
            };
            block.Inlines.Add(new Run(text));
            var translation = translations is not null && index < translations.Count ? translations[index].Trim() : "";
            if (translation.Length > 0 && !string.Equals(translation, text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new Run(translation)
                {
                    FontSize = LineSize * 0.72,
                    FontWeight = FontWeights.Normal,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)),
                });
            }
            index++;
            _lines.Add(block);
            _stack.Children.Add(block);
        }
        // Plain lyrics: no timing, so they just sit at the top.
        Dispatcher.InvokeAsync(() => Highlight(false), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Highlight(bool animated)
    {
        if (Lyrics is not { IsSynced: true } || _lines.Count == 0)
        {
            _offset.BeginAnimation(TranslateTransform.YProperty, null);
            _offset.Y = 0;
            return;
        }
        var current = Current;
        for (var i = 0; i < _lines.Count; i++)
        {
            var distance = current is { } c ? Math.Abs(i - c) : 3;
            var line = _lines[i];
            line.FontWeight = i == current ? FontWeights.Bold : FontWeights.SemiBold;
            line.Opacity = i == current ? 1 : Math.Max(0.12, 0.5 - distance * 0.1);
            line.Effect = distance >= 2 ? new BlurEffect { Radius = Math.Min(distance - 1, 3) } : null;
        }
        _stack.UpdateLayout();
        var target = 0.0;
        if (current is { } index && index < _lines.Count)
        {
            var line = _lines[index];
            var top = line.TranslatePoint(new Point(0, 0), _stack).Y;
            target = ActualHeight / 2 - (top + line.ActualHeight / 2);
        }
        else
        {
            target = ActualHeight / 2 - LineSize;
        }
        if (animated)
        {
            _offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(550))
            {
                EasingFunction = new BackEase { Amplitude = 0.15, EasingMode = EasingMode.EaseOut },
            });
        }
        else
        {
            _offset.BeginAnimation(TranslateTransform.YProperty, null);
            _offset.Y = target;
        }
    }
}

/// <summary>Song progress with elapsed and total time. Drag or click to seek.</summary>
public sealed class SeekBar : Grid
{
    public static readonly DependencyProperty ElapsedProperty = DependencyProperty.Register(
        nameof(Elapsed), typeof(double), typeof(SeekBar), new PropertyMetadata(0.0, (d, _) => ((SeekBar)d).Update()));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(double), typeof(SeekBar), new PropertyMetadata(0.0, (d, _) => ((SeekBar)d).Update()));

    public double Elapsed { get => (double)GetValue(ElapsedProperty); set => SetValue(ElapsedProperty, value); }
    public double Duration { get => (double)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }

    /// <summary>Called with the target position in seconds.</summary>
    public Action<double>? Seek { get; set; }

    private readonly TextBlock _elapsedText = new() { Width = 36, FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _durationText = new() { Width = 36, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
    private readonly Border _track = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(51, 255, 255, 255)) };
    private readonly Border _fill = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _bar = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand, Height = 14 };
    private double? _dragFraction;

    public SeekBar()
    {
        TextElement.SetForeground(this, new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)));
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _bar.Children.Add(_track);
        _bar.Children.Add(_fill);
        SetColumn(_elapsedText, 0);
        SetColumn(_bar, 1);
        SetColumn(_durationText, 2);
        Children.Add(_elapsedText);
        Children.Add(_bar);
        Children.Add(_durationText);
        _bar.Margin = new Thickness(6, 0, 6, 0);

        _bar.MouseLeftButtonDown += (_, e) =>
        {
            if (Duration <= 0 || Seek is null) return;
            _bar.CaptureMouse();
            Drag(e.GetPosition(_bar).X);
            e.Handled = true;
        };
        _bar.MouseMove += (_, e) =>
        {
            if (_bar.IsMouseCaptured) Drag(e.GetPosition(_bar).X);
        };
        _bar.MouseLeftButtonUp += (_, e) =>
        {
            if (!_bar.IsMouseCaptured) return;
            _bar.ReleaseMouseCapture();
            if (_dragFraction is { } fraction) Seek?.Invoke(fraction * Duration);
            _dragFraction = null;
            Update();
            e.Handled = true;
        };
        SizeChanged += (_, _) => Update();
    }

    private void Drag(double x)
    {
        _dragFraction = _bar.ActualWidth > 12 ? Math.Clamp((x - 6) / (_bar.ActualWidth - 12), 0, 1) : 0;
        Update();
    }

    private void Update()
    {
        var fraction = _dragFraction ?? (Duration > 0 ? Math.Clamp(Elapsed / Duration, 0, 1) : 0);
        var shown = _dragFraction is { } f ? f * Duration : Elapsed;
        _elapsedText.Text = TimeFormat.Clock(shown);
        _durationText.Text = TimeFormat.Clock(Duration);
        _fill.Width = Math.Max(0, (_bar.ActualWidth - 12) * fraction);
        _track.Height = _fill.Height = _dragFraction is null ? 4 : 6;
    }
}
