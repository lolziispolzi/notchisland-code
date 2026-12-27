using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class CustomizeBar : UserControl
{
    private IslandViewModel? _vm;

    public CustomizeBar()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AppSettings.WidgetOrder) or nameof(AppSettings.HiddenWidgets)) Update();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var settings = _vm.Settings;
        var order = settings.WidgetOrder;
        Chips.ItemsSource = order.Select((kind, index) =>
        {
            var visible = settings.IsVisible(kind);
            return new
            {
                Kind = kind,
                Glyph = kind.Glyph(),
                Title = kind.ShortTitle(),
                Help = visible ? $"Hide {kind.Title()}" : $"Show {kind.Title()}",
                Background = new SolidColorBrush(Color.FromArgb((byte)(visible ? 46 : 10), 255, 255, 255)),
                Opacity = visible ? 1.0 : 0.5,
                CanMoveLeft = index > 0,
                CanMoveRight = index < order.Count - 1,
            };
        }).ToList();
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (_vm is not null && sender is FrameworkElement { Tag: WidgetKind kind }) _vm.Settings.SetVisible(kind, !_vm.Settings.IsVisible(kind));
    }

    private void MoveLeft(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WidgetKind kind }) _vm?.Settings.Move(kind, -1);
    }

    private void MoveRight(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WidgetKind kind }) _vm?.Settings.Move(kind, 1);
    }

    /// <summary>The mouse wheel scrolls the chips sideways.</summary>
    private void ScrollChips(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        ChipScroller.ScrollToHorizontalOffset(ChipScroller.HorizontalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private void More(object sender, RoutedEventArgs e) => _vm?.OpenSettings();

    private void Done(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.IsEditing = false;
    }
}
