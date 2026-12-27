using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>Timer, stopwatch and focus sessions (25 minutes of work, then a 5 minute break).</summary>
public partial class TimerView : UserControl
{
    private IslandViewModel? _vm;

    public TimerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.PropertyChanged += Changed;
            _vm.Timer.PropertyChanged += (_, _) => Update();
            Update();
        };
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.Now) && IsVisible) Update();
    }

    private void Update()
    {
        if (_vm is null) return;
        var state = _vm.Timer.State;
        var now = DateTime.Now;
        TimerMode.IsChecked = state.Mode == Core.TimerMode.Timer;
        StopwatchMode.IsChecked = state.Mode == Core.TimerMode.Stopwatch;
        FocusMode.IsChecked = state.Mode == Core.TimerMode.Focus;
        Time.Text = state.Display(now);
        StartButton.Content = state.Running ? "Pause" : state.IsIdle ? "Start" : "Resume";
        var adjustable = state.Mode == Core.TimerMode.Timer && state.IsIdle;
        Minus.Visibility = Plus.Visibility = adjustable ? Visibility.Visible : Visibility.Hidden;
        Phase.Text = state.Mode switch
        {
            Core.TimerMode.Focus => (state.Phase == FocusPhase.Work ? "FOCUS" : "BREAK") + (state.Sessions > 0 ? $" · {state.Sessions} DONE TODAY" : ""),
            Core.TimerMode.Stopwatch => "STOPWATCH",
            _ => "TIMER",
        };
        Progress.Background = new System.Windows.Media.SolidColorBrush(state.Phase == FocusPhase.Break
            ? System.Windows.Media.Color.FromRgb(0x30, 0xD1, 0x58) : System.Windows.Media.Color.FromRgb(0xFF, 0x9F, 0x0A));
        var track = ((FrameworkElement)Progress.Parent).ActualWidth;
        Progress.Width = state.CountsDown ? track * state.Progress(now) : 0;
    }

    private void ModeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<Core.TimerMode>(tag, out var mode)) _vm?.Timer.SetMode(mode);
        Update();
    }

    private void StartClicked(object sender, RoutedEventArgs e) => _vm?.Timer.StartPause();
    private void ResetClicked(object sender, RoutedEventArgs e) => _vm?.Timer.Reset();
    private void MinusClicked(object sender, RoutedEventArgs e) => _vm?.Timer.AddMinutes(-1);
    private void PlusClicked(object sender, RoutedEventArgs e) => _vm?.Timer.AddMinutes(1);
}
