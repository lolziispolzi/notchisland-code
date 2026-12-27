using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using NotchIsland.Core;
using NotchIsland.Interop;

namespace NotchIsland.Services;

/// <summary>
/// The wallpaper library: the built-in collection (same as the Mac app), your own images,
/// and wallpapers Claude designs from a description.
/// </summary>
public sealed partial class WallpaperService : ObservableObject
{
    [ObservableProperty] private List<WallpaperItem> _items = new();
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private string? _message;

    private readonly AppSettings _settings;
    private readonly string _builtInFolder;
    private readonly string _customFolder;
    private readonly string _customCatalog;

    public WallpaperService(AppSettings settings)
    {
        _settings = settings;
        _builtInFolder = Path.Combine(AppContext.BaseDirectory, "Wallpapers");
        _customFolder = Path.Combine(App.DataFolder, "Wallpapers");
        _customCatalog = Path.Combine(_customFolder, "library.json");
        Reload();
    }

    public bool HasApiKey => ApiKeyStore.HasKey;

    public WallpaperItem? Current => Items.FirstOrDefault(i => i.Id == _settings.CurrentWallpaperId);

    public List<(WallpaperCategory Category, List<WallpaperItem> Items)> Sections =>
        WallpaperCatalog.Sections(Items, _settings.WallpaperTheme);

    public void Reload()
    {
        var items = new List<WallpaperItem>();
        try
        {
            var catalog = Path.Combine(_builtInFolder, "catalog.json");
            if (File.Exists(catalog)) items.AddRange(WallpaperCatalog.Parse(File.ReadAllText(catalog)));
        }
        catch (Exception)
        {
            Message = "The built-in wallpaper library couldn't be read.";
        }
        items.AddRange(LoadCustom());
        Items = items;
        OnPropertyChanged(nameof(Sections));
    }

    public string FullPath(WallpaperItem item) =>
        Path.Combine(item.Custom ? _customFolder : _builtInFolder, item.File.Replace('/', Path.DirectorySeparatorChar));

    public ImageSource? Thumbnail(WallpaperItem item)
    {
        var path = item.Thumb is { } thumb
            ? Path.Combine(item.Custom ? _customFolder : _builtInFolder, thumb.Replace('/', Path.DirectorySeparatorChar))
            : FullPath(item);
        if (!File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Sets the desktop wallpaper on every display, and optionally the lock screen.</summary>
    public async void Apply(WallpaperItem item)
    {
        var path = FullPath(item);
        if (!File.Exists(path))
        {
            Message = "That wallpaper's file is missing.";
            return;
        }
        if (!Native.SystemParametersInfo(Native.SPI_SETDESKWALLPAPER, 0, path, Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE))
        {
            Message = "Windows didn't accept the wallpaper.";
            return;
        }
        _settings.CurrentWallpaperId = item.Id;
        Message = null;
        OnPropertyChanged(nameof(Current));

        if (_settings.WallpaperAlsoLockScreen)
        {
            try
            {
                var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                await global::Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
            }
            catch (Exception)
            {
                Message = "The desktop changed, but Windows didn't let NotchIsland set the lock screen. Set it in Settings › Personalization › Lock screen.";
            }
        }
    }

    public void Import()
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Add Wallpapers",
            Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.heic;*.webp|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        var custom = LoadCustom();
        Directory.CreateDirectory(_customFolder);
        foreach (var source in dialog.FileNames)
        {
            var id = "custom-" + Guid.NewGuid().ToString("N")[..10];
            var file = id + Path.GetExtension(source).ToLowerInvariant();
            try
            {
                File.Copy(source, Path.Combine(_customFolder, file));
            }
            catch (IOException)
            {
                continue;
            }
            custom.Add(new WallpaperItem
            {
                Id = id,
                Name = Path.GetFileNameWithoutExtension(source),
                Theme = _settings.WallpaperTheme,
                File = file,
                Custom = true,
            });
        }
        SaveCustom(custom);
        Reload();
    }

    public void Remove(WallpaperItem item)
    {
        if (!item.Custom) return;
        var custom = LoadCustom();
        custom.RemoveAll(i => i.Id == item.Id);
        try { File.Delete(FullPath(item)); } catch (IOException) { }
        SaveCustom(custom);
        Reload();
    }

    public void SaveApiKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        ApiKeyStore.Save(key);
        OnPropertyChanged(nameof(HasApiKey));
    }

    public void ForgetApiKey()
    {
        ApiKeyStore.Delete();
        OnPropertyChanged(nameof(HasApiKey));
    }

    /// <summary>Asks Claude for a design, paints it at the screen's resolution, adds it and applies it.</summary>
    public async void Generate(string prompt)
    {
        prompt = prompt.Trim();
        if (prompt.Length == 0 || IsWorking) return;
        if (ApiKeyStore.Load() is not { } key)
        {
            Message = "Add your Anthropic API key first.";
            return;
        }
        IsWorking = true;
        Message = "Designing…";
        try
        {
            var recipe = await WallpaperDesigner.DesignAsync(Http.Client, prompt, key);
            var screen = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 2560, 1440);
            var bitmap = WallpaperPainter.Render(recipe, Math.Max(screen.Width, 1920), Math.Max(screen.Height, 1080));

            Directory.CreateDirectory(_customFolder);
            var id = "claude-" + Guid.NewGuid().ToString("N")[..10];
            var file = id + ".jpg";
            using (var stream = File.Create(Path.Combine(_customFolder, file)))
            {
                var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
            }
            var item = new WallpaperItem
            {
                Id = id,
                Name = recipe.Name,
                Theme = recipe.Theme,
                File = file,
                Credit = $"Designed by Claude: {recipe.Description}",
                Custom = true,
                Generated = true,
            };
            var custom = LoadCustom();
            custom.Insert(0, item);
            SaveCustom(custom);
            Reload();
            Apply(item);
            Message = $"“{recipe.Name}”: {recipe.Description}";
        }
        catch (WallpaperDesignerException e)
        {
            Message = e.Message;
        }
        catch (Exception)
        {
            Message = "Couldn't reach Claude. Check your connection and try again.";
        }
        finally
        {
            IsWorking = false;
        }
    }

    private List<WallpaperItem> LoadCustom()
    {
        try
        {
            return File.Exists(_customCatalog) ? WallpaperCatalog.Parse(File.ReadAllText(_customCatalog)) : new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    private void SaveCustom(List<WallpaperItem> items)
    {
        Directory.CreateDirectory(_customFolder);
        File.WriteAllText(_customCatalog, WallpaperCatalog.Serialize(items));
    }

    partial void OnItemsChanged(List<WallpaperItem> value) => OnPropertyChanged(nameof(Current));
}

/// <summary>Paints a recipe with WPF drawing, in the same styles as the Mac app's painter.</summary>
public static class WallpaperPainter
{
    public static BitmapSource Render(WallpaperRecipe recipe, int width, int height)
    {
        var visual = new DrawingVisual();
        var random = new SeededRandom(SeededRandom.StableHash(recipe.Name + recipe.Style));
        var dark = recipe.Theme == "dark";
        double w = width, h = height;

        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(Color(recipe.Background[0]), Color(recipe.Background[^1]), 90);
            dc.DrawRectangle(background, null, new Rect(0, 0, w, h));
            switch (recipe.Style)
            {
                case "waves":
                    PaintBands(dc, recipe.Colors, w, h, 0.38, 0.045, 1.1, dark ? 0.35 : 0.14, ref random);
                    break;
                case "hills":
                    PaintBands(dc, recipe.Colors, w, h, 0.5, 0.07, 0.6, dark ? 0.3 : 0.1, ref random);
                    break;
                case "ribbons":
                    PaintRibbons(dc, recipe.Colors, w, h, ref random);
                    break;
                case "arcs":
                    PaintArcs(dc, recipe.Colors, w, h, ref random);
                    break;
                default:
                    PaintMesh(dc, recipe.Colors, w, h, dark, ref random);
                    break;
            }
        }

        // Shadows and glows are bitmap effects: render through a host so they apply.
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color Color(string hex, double alpha = 1)
    {
        var c = HexColor.Parse(hex) ?? (128, 128, 128);
        return System.Windows.Media.Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B);
    }

    private static void PaintMesh(DrawingContext dc, List<string> colors, double w, double h, bool dark, ref SeededRandom random)
    {
        for (var i = 0; i < colors.Count; i++)
        {
            var center = new Point(w * random.Next(0.1, 0.9), h * (i % 2 == 0 ? random.Next(0.1, 0.5) : random.Next(0.5, 0.95)));
            var radius = Math.Max(w, h) * random.Next(0.28, 0.42);
            var strength = dark ? 0.75 : 0.9;
            var brush = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5,
                GradientStops =
                {
                    new GradientStop(Color(colors[i], strength), 0),
                    new GradientStop(Color(colors[i], strength * 0.45), 0.45),
                    new GradientStop(Color(colors[i], 0), 1),
                },
            };
            dc.DrawEllipse(brush, null, center, radius, radius);
        }
    }

    private static void PaintBands(DrawingContext dc, List<string> colors, double w, double h, double start,
                                   double amplitude, double frequency, double shadow, ref SeededRandom random)
    {
        var spread = (0.92 - start) / Math.Max(colors.Count, 1);
        for (var i = 0; i < colors.Count; i++)
        {
            var phase = random.Next(0, Math.PI * 2);
            var y0 = h * (start + i * spread);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                const int steps = 240;
                for (var step = 0; step <= steps; step++)
                {
                    var u = step / (double)steps;
                    var y = y0 + h * amplitude * Math.Sin(u * Math.PI * 2 * frequency + phase)
                            + h * amplitude * 0.45 * Math.Sin(u * Math.PI * 2 * frequency * 2.3 + phase * 1.7);
                    var point = new Point(w * u, y);
                    if (step == 0) ctx.BeginFigure(point, true, true); else ctx.LineTo(point, true, false);
                }
                ctx.LineTo(new Point(w, h), true, false);
                ctx.LineTo(new Point(0, h), true, false);
            }
            geometry.Freeze();
            // Shadow cast onto the band behind gives a paper-cut depth.
            dc.PushTransform(new TranslateTransform(0, -h * 0.004));
            dc.DrawGeometry(new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(shadow * 255), 0, 0, 0)), null, geometry);
            dc.Pop();
            dc.DrawGeometry(new SolidColorBrush(Color(colors[i])), null, geometry);
        }
    }

    private static void PaintRibbons(DrawingContext dc, List<string> colors, double w, double h, ref SeededRandom random)
    {
        for (var i = 0; i < Math.Min(3, colors.Count); i++)
        {
            var phase = random.Next(0, Math.PI * 2);
            var y0 = h * (0.38 + i * 0.14);
            var amplitude = h * random.Next(0.08, 0.14);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                for (var step = 0; step <= 200; step++)
                {
                    var u = step / 200.0;
                    var y = y0 + amplitude * Math.Sin(u * Math.PI * 1.6 + phase) + amplitude * 0.3 * Math.Sin(u * Math.PI * 3.8);
                    var point = new Point(w * u, y);
                    if (step == 0) ctx.BeginFigure(point, false, false); else ctx.LineTo(point, true, false);
                }
            }
            geometry.Freeze();
            var width = h * (0.05 - i * 0.012);
            // Soft glow: wider, fainter strokes under the ribbon.
            for (var g = 4; g >= 1; g--)
            {
                var glow = new Pen(new SolidColorBrush(Color(colors[i], 0.12)), width * (1 + g * 0.6))
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, glow, geometry);
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color(colors[i])), width)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
            // Highlight along the top of the ribbon.
            dc.PushTransform(new TranslateTransform(0, -width * 0.2));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(71, 255, 255, 255)), width * 0.25), geometry);
            dc.Pop();
        }
    }

    private static void PaintArcs(DrawingContext dc, List<string> colors, double w, double h, ref SeededRandom random)
    {
        var fromBottomLeft = random.Next(0, 1) < 0.5;
        var center = fromBottomLeft ? new Point(-w * 0.03, h * 1.08) : new Point(w * 1.03, -h * 0.08);
        const int rings = 9;
        var maxRadius = Math.Sqrt(w * w + h * h) * 1.05;
        // Outermost ring first, smaller rings on top.
        for (var ring = rings; ring >= 1; ring--)
        {
            var t = (ring - 1) / (double)(rings - 1);
            var position = t * (colors.Count - 1);
            var index = Math.Min((int)position, colors.Count - 2);
            var (r, g, b) = HexColor.Mix(colors[index], colors[index + 1], position - index);
            var radius = maxRadius * ring / rings;
            dc.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 0, 0, 0)), null, center, radius + h * 0.004, radius + h * 0.004);
            dc.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b)), null, center, radius, radius);
        }
    }
}
