using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using NotchIsland.Core;
using NotchIsland.Interop;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>A borderless, see-through window that never takes clicks or focus.</summary>
public abstract class OverlayWindow : Window
{
    protected OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        SourceInitialized += (_, _) =>
            Native.AddExStyle(this, Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED);
    }

    /// <summary>Covers a screen (in physical pixels).</summary>
    public void Cover(System.Drawing.Rectangle bounds) =>
        Native.PlacePixels(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
}

/// <summary>
/// Lyrics on the desktop, behind every app window: cover and lyrics, big lyrics, a line
/// at the bottom, or stars. Like the Mac version, it only shows while music with synced lyrics plays.
/// </summary>
public sealed class DesktopLyricsWindow : OverlayWindow
{
    private readonly IslandViewModel _vm;
    private readonly Grid _root = new();
    private DesktopLyricsStyle _builtStyle = (DesktopLyricsStyle)(-1);
    private double _builtScale;
    private Action? _onTick;

    public DesktopLyricsWindow(IslandViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        Title = "NotchIsland Lyrics";
        Content = _root;
        SourceInitialized += (_, _) =>
        {
            // Keep this window at the bottom of the stack, just above the wallpaper.
            HwndSource.FromHwnd(Native.Handle(this))?.AddHook(KeepAtBottom);
            Native.SetWindowPos(Native.Handle(this), Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        };
        vm.PropertyChanged += OnChanged;
        vm.Settings.PropertyChanged += OnChanged;
        vm.Lyrics.PropertyChanged += OnChanged;
        vm.Media.PropertyChanged += OnChanged;
        Update();
    }

    private static IntPtr KeepAtBottom(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
            pos.hwndInsertAfter = Native.HWND_BOTTOM;
            pos.flags &= ~Native.SWP_NOZORDER;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.Now))
        {
            _onTick?.Invoke();
            return;
        }
        Update();
    }

    public void Update()
    {
        var settings = _vm.Settings;
        var style = settings.DesktopLyricsStyle;
        var wanted = style != DesktopLyricsStyle.Off && settings.LyricsEnabled && _vm.Media.Track is not null
                     && _vm.Lyrics.Lyrics is { IsSynced: true };
        if (!wanted)
        {
            if (IsVisible) Hide();
            return;
        }
        var scale = settings.DesktopLyricsSize.Scale();
        if (style != _builtStyle || scale != _builtScale) Build(style, scale);
        if (!IsVisible)
        {
            Show();
            Reposition();
        }
    }

    public void Reposition()
    {
        if (System.Windows.Forms.Screen.PrimaryScreen is { } screen) Cover(screen.WorkingArea);
    }

    private Brush Tint => _vm.Settings.DesktopLyricsTint ? new SolidColorBrush(_vm.Media.AccentColor) : Brushes.White;

    private void Build(DesktopLyricsStyle style, double scale)
    {
        _builtStyle = style;
        _builtScale = scale;
        _root.Children.Clear();
        _onTick = null;
        switch (style)
        {
            case DesktopLyricsStyle.CoverAndLyrics: BuildCoverAndLyrics(scale); break;
            case DesktopLyricsStyle.BigLyrics: BuildBig(scale); break;
            case DesktopLyricsStyle.BottomLine: BuildBottomLine(scale); break;
            case DesktopLyricsStyle.Stars: BuildStars(scale); break;
        }
    }

    private SyncedLyricsView Scroller(double size, bool centered)
    {
        var view = new SyncedLyricsView { LineSize = size, Centered = centered, LineSpacing = size * 0.45 };
        view.SetBinding(SyncedLyricsView.LyricsProperty, new Binding("Lyrics.Lyrics"));
        view.SetBinding(SyncedLyricsView.TranslationsProperty, new Binding("Lyrics.Translations"));
        view.SetBinding(SyncedLyricsView.CurrentProperty, new Binding(nameof(IslandViewModel.CurrentLyricIndex)));
        view.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black };
        return view;
    }

    private void BuildCoverAndLyrics(double scale)
    {
        var art = new Border
        {
            Width = 220 * scale,
            Height = 220 * scale,
            CornerRadius = new CornerRadius(22 * scale),
            ClipToBounds = true,
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.5 },
        };
        var image = new Image { Stretch = Stretch.UniformToFill };
        image.SetBinding(Image.SourceProperty, new Binding("Media.Artwork"));
        art.Child = image;
        art.Clip = new RectangleGeometry(new Rect(0, 0, 220 * scale, 220 * scale), 22 * scale, 22 * scale);

        var title = new TextBlock { FontSize = 22 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(0, 14 * scale, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetBinding(TextBlock.TextProperty, new Binding("Media.Track.Title"));
        var artist = new TextBlock { FontSize = 15 * scale, Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis };
        artist.SetBinding(TextBlock.TextProperty, new Binding("Media.Track.Artist"));
        var seek = new SeekBar { Margin = new Thickness(0, 10 * scale, 0, 0) };
        seek.SetBinding(SeekBar.ElapsedProperty, new Binding(nameof(IslandViewModel.Elapsed)));
        seek.SetBinding(SeekBar.DurationProperty, new Binding("Media.Track.Duration"));

        var left = new StackPanel { Width = 240 * scale, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(art);
        left.Children.Add(title);
        left.Children.Add(artist);
        left.Children.Add(seek);

        var grid = new Grid { Width = 900 * scale, Height = 360 * scale, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(80 * scale, 0, 0, 80 * scale) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var scroller = Scroller(26 * scale, false);
        scroller.Margin = new Thickness(40 * scale, 0, 0, 0);
        Grid.SetColumn(scroller, 1);
        grid.Children.Add(left);
        grid.Children.Add(scroller);
        _root.Children.Add(grid);
    }

    private void BuildBig(double scale)
    {
        var scroller = Scroller(40 * scale, true);
        scroller.Width = 1100 * scale;
        scroller.Height = 520 * scale;
        scroller.HorizontalAlignment = HorizontalAlignment.Center;
        scroller.VerticalAlignment = VerticalAlignment.Center;
        _root.Children.Add(scroller);
    }

    private void BuildBottomLine(double scale)
    {
        var current = new TextBlock { FontSize = 26 * scale, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var next = new TextBlock { FontSize = 15 * scale, Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4 * scale, 0, 0) };
        var stack = new StackPanel();
        stack.Children.Add(current);
        stack.Children.Add(next);
        var card = new Border
        {
            Child = stack,
            Background = new SolidColorBrush(Color.FromArgb(150, 20, 20, 24)),
            CornerRadius = new CornerRadius(28 * scale),
            Padding = new Thickness(32 * scale, 14 * scale, 32 * scale, 14 * scale),
            MaxWidth = 1100 * scale,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 60 * scale),
        };
        _root.Children.Add(card);
        int? shown = -1;
        _onTick = () =>
        {
            var index = _vm.CurrentLyricIndex;
            if (index == shown) return;
            shown = index;
            var lines = _vm.Lyrics.Lyrics?.Synced ?? Array.Empty<LyricLine>();
            current.Text = index is { } i ? (lines[i].Text.Length == 0 ? "♪" : lines[i].Text) : "♪";
            next.Text = index is { } j && j + 1 < lines.Count ? lines[j + 1].Text : lines.FirstOrDefault()?.Text ?? "";
            current.Foreground = Tint;
        };
        _onTick();
    }

    private void BuildStars(double scale)
    {
        var canvas = new Canvas { Width = 620 * scale, Height = 240 * scale };
        var word = new TextBlock
        {
            FontSize = 76 * scale,
            FontWeight = FontWeights.Heavy,
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 1000 * scale,
        };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(canvas);
        stack.Children.Add(word);
        _root.Children.Add(stack);

        string? shownKey = null;
        _onTick = () =>
        {
            var lines = _vm.Lyrics.Lyrics?.Synced ?? Array.Empty<LyricLine>();
            var frame = ConstellationFrame.Make(lines, _vm.Elapsed + _vm.Settings.LyricsOffset);
            var key = frame is null ? "" : $"{frame.LineId}/{frame.VisibleCount}";
            if (key == shownKey) return;
            shownKey = key;
            canvas.Children.Clear();
            if (frame is null)
            {
                word.Text = "";
                return;
            }
            var color = _vm.Settings.DesktopLyricsTint ? _vm.Media.AccentColor : Colors.White;
            var brush = new SolidColorBrush(color);
            var points = ConstellationLayout.Points(frame.Words.Count, frame.LineId, canvas.Width, canvas.Height);
            var line = new Polyline { Stroke = new SolidColorBrush(Color.FromArgb(140, color.R, color.G, color.B)), StrokeThickness = 1 };
            for (var i = 0; i < frame.VisibleCount; i++)
            {
                var (x, y) = points[i];
                line.Points.Add(new Point(x, y));
                var isCurrent = i == frame.VisibleCount - 1;
                var size = (isCurrent ? 12 : 6) * scale;
                var star = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = isCurrent ? Brushes.White : brush,
                    Effect = new DropShadowEffect { Color = color, BlurRadius = isCurrent ? 18 : 8, ShadowDepth = 0, Opacity = 1 },
                };
                Canvas.SetLeft(star, x - size / 2);
                Canvas.SetTop(star, y - size / 2);
                canvas.Children.Add(star);
                var label = new TextBlock { Text = frame.Words[i], FontSize = 13 * scale, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)) };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, x - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, y - size / 2 - label.DesiredSize.Height - 3 * scale);
                canvas.Children.Add(label);
            }
            canvas.Children.Insert(0, line);
            word.Text = frame.CurrentWord;
            word.Foreground = brush;
            word.Effect = new DropShadowEffect { Color = color, BlurRadius = 24, ShadowDepth = 0, Opacity = 0.8 };
        };
        _onTick();
    }
}

/// <summary>A line of light around the screen edges, in the album's color, pulsing with the music.</summary>
public sealed class EdgeGlowWindow : OverlayWindow
{
    private readonly IslandViewModel _vm;
    private readonly Rectangle _outline = new() { RadiusX = 10, RadiusY = 10, StrokeThickness = 3, Fill = Brushes.Transparent };
    private readonly Rectangle _halo = new() { RadiusX = 14, RadiusY = 14, StrokeThickness = 14, Fill = Brushes.Transparent };
    private readonly System.Drawing.Rectangle _bounds;
    private int? _lastLine;
    private DateTime _lineStart = DateTime.MinValue;

    public EdgeGlowWindow(IslandViewModel vm, System.Drawing.Rectangle bounds)
    {
        _vm = vm;
        _bounds = bounds;
        Title = "NotchIsland Glow";
        Topmost = true;
        _halo.Effect = new BlurEffect { Radius = 18 };
        var grid = new Grid();
        grid.Children.Add(_halo);
        grid.Children.Add(_outline);
        Content = grid;
        SourceInitialized += (_, _) => Cover(_bounds);
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) CompositionTarget.Rendering += OnFrame;
            else CompositionTarget.Rendering -= OnFrame;
        };
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var color = _vm.Media.AccentColor;
        double intensity;
        if (_vm.Settings.EdgeGlowReactsToAudio && _vm.Audio.IsRunning)
        {
            _vm.Audio.Update();
            intensity = GlowPulse.AudioIntensity(_vm.Audio.Level, (DateTime.UtcNow - _vm.Audio.LastBeat).TotalSeconds);
        }
        else
        {
            var line = _vm.CurrentLyricIndex;
            if (line != _lastLine)
            {
                _lastLine = line;
                if (line is not null) _lineStart = DateTime.Now;
            }
            double? since = _lineStart == DateTime.MinValue ? null : (DateTime.Now - _lineStart).TotalSeconds;
            intensity = GlowPulse.Intensity(since, DateTime.Now.TimeOfDay.TotalSeconds);
        }
        var brush = new SolidColorBrush(color);
        _outline.Stroke = brush;
        _halo.Stroke = brush;
        _outline.Opacity = 0.35 + 0.65 * intensity;
        _halo.Opacity = 0.2 + 0.8 * intensity;
    }
}

/// <summary>Shows one glow window per screen while music plays and the glow is on.</summary>
public sealed class EdgeGlowController
{
    private readonly IslandViewModel _vm;
    private readonly List<EdgeGlowWindow> _windows = new();

    public EdgeGlowController(IslandViewModel vm)
    {
        _vm = vm;
        vm.Settings.PropertyChanged += (_, _) => Update();
        vm.Media.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Services.MediaService.IsPlaying) or nameof(Services.MediaService.Track)) Update();
        };
        Update();
    }

    public void Update()
    {
        var settings = _vm.Settings;
        var on = settings.EdgeGlowEnabled && _vm.Media.IsPlaying && _vm.Media.Track is not null;
        _vm.Audio.Use("glow", on && settings.EdgeGlowReactsToAudio);
        if (!on)
        {
            foreach (var window in _windows) window.Close();
            _windows.Clear();
            return;
        }
        if (_windows.Count > 0) return;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var window = new EdgeGlowWindow(_vm, screen.Bounds);
            window.Show();
            _windows.Add(window);
        }
    }

    /// <summary>Rebuilds the windows after displays change.</summary>
    public void ScreensChanged()
    {
        foreach (var window in _windows) window.Close();
        _windows.Clear();
        Update();
    }
}
