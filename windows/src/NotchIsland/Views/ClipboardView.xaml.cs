using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>The last 25 things you copied. Click one to put it back on the clipboard.</summary>
public partial class ClipboardView : UserControl
{
    private IslandViewModel? _vm;

    private sealed record Item(ClipboardEntry Entry, ImageSource? Thumbnail, string Age);

    public ClipboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Clipboard.PropertyChanged += (_, _) => Update();
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IslandViewModel.IsOpen) && _vm.IsOpen) Update();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var now = DateTime.Now;
        Items.ItemsSource = _vm.Clipboard.History.Items.Select(e => new Item(e, Thumbnail(e.ImagePng), Age(e.CopiedAt, now))).ToList();
        Empty.Visibility = _vm.Clipboard.History.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Age(DateTime at, DateTime now)
    {
        var span = now - at;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m";
        return $"{(int)span.TotalHours}h";
    }

    private static ImageSource? Thumbnail(byte[]? png)
    {
        if (png is null) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(png);
        image.DecodePixelHeight = 56;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void EntryClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ClipboardEntry entry }) _vm?.Clipboard.Restore(entry);
    }

    private void RemoveEntry(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: ClipboardEntry entry } } }) _vm?.Clipboard.Remove(entry);
    }

    private void ClearClicked(object sender, RoutedEventArgs e) => _vm?.Clipboard.Clear();
}
