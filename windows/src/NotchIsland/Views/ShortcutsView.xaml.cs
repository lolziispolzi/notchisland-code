using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>One-click buttons for websites, apps and files.</summary>
public partial class ShortcutsView : UserControl
{
    private IslandViewModel? _vm;

    private sealed record Item(IslandShortcut Shortcut, ImageSource? Icon, string Glyph);

    public ShortcutsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppSettings.Shortcuts)) Update();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        Items.ItemsSource = _vm.Settings.Shortcuts.Select(s => new Item(s, IconFor(s), s.IsWeb ? Glyphs.Globe : Glyphs.Link)).ToList();
        Empty.Visibility = _vm.Settings.Shortcuts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ImageSource? IconFor(IslandShortcut shortcut)
    {
        if (shortcut.IsWeb || !(File.Exists(shortcut.Target) || Directory.Exists(shortcut.Target))) return null;
        try
        {
            if (Directory.Exists(shortcut.Target)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(shortcut.Target);
            if (icon is null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Launch(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: IslandShortcut shortcut }) return;
        try
        {
            Process.Start(new ProcessStartInfo(shortcut.Target) { UseShellExecute = true });
            (Window.GetWindow(this) as IslandWindow)?.CloseIsland();
        }
        catch (Exception)
        {
            MessageBox.Show($"Couldn't open {shortcut.Target}.", "NotchIsland", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Add(string target)
    {
        if (_vm is null) return;
        var normalized = IslandShortcut.NormalizeTarget(target);
        if (normalized.Length == 0) return;
        var shortcut = new IslandShortcut { Name = IslandShortcut.DefaultName(normalized), Target = normalized };
        _vm.Settings.Shortcuts = _vm.Settings.Shortcuts.Append(shortcut).ToList();
        Target.Text = "";
    }

    private void AddClicked(object sender, RoutedEventArgs e)
    {
        if (Target.Text.Trim().Length == 0)
        {
            (Window.GetWindow(this) as IslandWindow)?.EnableKeyboard();
            Keyboard.Focus(Target);
            return;
        }
        Add(Target.Text);
    }

    private void TargetKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Add(Target.Text);
    }

    private void PickFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Add a shortcut", Filter = "Apps and files|*.*" };
        if (dialog.ShowDialog() == true) Add(dialog.FileName);
    }

    private void RemoveShortcut(object sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: IslandShortcut shortcut } } }) return;
        _vm.Settings.Shortcuts = _vm.Settings.Shortcuts.Where(s => s.Id != shortcut.Id).ToList();
    }
}
