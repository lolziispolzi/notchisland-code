using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NotchIsland.Core;
using NotchIsland.Services;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>What someone sees the first time they start NotchIsland: four short steps, guided by Blot.</summary>
public partial class TourWindow : Window
{
    private readonly IslandViewModel _vm;
    private int _step;
    private bool _turnedOnRemote;

    /// <summary>Shows the real island when the tour is done.</summary>
    public Action OpenIsland { get; set; } = () => { };

    public TourWindow(IslandViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        OpenHint.Text = vm.Settings.OpenOnHover
            ? "Move the pointer to the island to open it. Move away to close it."
            : "Click the island to open it. Move away to close it.";
        LaunchAtLoginBox.IsChecked = LaunchAtLogin.IsEnabled;
        foreach (var widget in vm.Settings.WidgetOrder)
        {
            var box = new CheckBox { Content = widget.Title(), IsChecked = vm.Settings.IsVisible(widget) };
            box.Click += (_, _) =>
            {
                vm.Settings.SetVisible(widget, box.IsChecked == true);
                // The last visible widget can't be hidden.
                box.IsChecked = vm.Settings.IsVisible(widget);
            };
            WidgetList.Items.Add(box);
        }
        for (var i = 0; i < Steps.Children.Count; i++)
            Dots.Children.Add(new Ellipse { Width = 8, Height = 8, Margin = new Thickness(3, 0, 3, 0) });

        // Closing the window at any step counts as seen.
        Closed += (_, _) =>
        {
            vm.Remote.CancelPairing();
            // Pairing turns Remote Access on. Without a phone, leave it off as before.
            if (_turnedOnRemote && vm.Remote.Phones.Count == 0) vm.Settings.RemoteAccess = false;
            vm.Settings.TourSeen = true;
        };
        GoTo(0);
    }

    public void GoTo(int step)
    {
        var last = Steps.Children.Count - 1;
        _step = Math.Clamp(step, 0, last);
        for (var i = 0; i <= last; i++)
        {
            Steps.Children[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
            ((Ellipse)Dots.Children[i]).Fill = new SolidColorBrush(i == _step ? Color.FromRgb(0x14, 0x18, 0x1A) : Color.FromRgb(0xC8, 0xCC, 0xCE));
        }
        BackButton.Content = _step == 0 ? "Skip" : "Back";
        NextButton.Content = _step == last ? "Done" : "Next";
        Blot.Happy = _step == last;
    }

    private void Back(object sender, RoutedEventArgs e)
    {
        if (_step == 0) Close();
        else GoTo(_step - 1);
    }

    private void Next(object sender, RoutedEventArgs e)
    {
        if (_step < Steps.Children.Count - 1)
        {
            GoTo(_step + 1);
            return;
        }
        Close();
        OpenIsland();
    }

    private void LaunchAtLoginChanged(object sender, RoutedEventArgs e)
    {
        try
        {
            LaunchAtLogin.Set(LaunchAtLoginBox.IsChecked == true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "NotchIsland");
        }
        LaunchAtLoginBox.IsChecked = LaunchAtLogin.IsEnabled;
    }

    private void PairPhone(object sender, RoutedEventArgs e)
    {
        _turnedOnRemote |= !_vm.Settings.RemoteAccess;
        _vm.Remote.StartPairing();
    }
}
