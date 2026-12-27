using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class CalendarView : UserControl
{
    private sealed record Choice(int Minutes, string Label);

    private static readonly Choice[] Durations =
        new[] { 15, 30, 45, 60, 90, 120 }.Select(m => new Choice(m, m < 60 ? $"{m} min" : $"{m / 60.0:0.#} hr")).ToArray();

    private static readonly Choice[] Alerts =
        new[] { 0, 5, 10, 15, 30, 60 }.Select(m => new Choice(m, m == 0 ? "No alert" : $"{m} min before")).ToArray();

    private IslandViewModel? _vm;

    public CalendarView()
    {
        InitializeComponent();
        DurationBox.ItemsSource = Durations;
        AlertBox.ItemsSource = Alerts;
        TimeBox.ItemsSource = Enumerable.Range(0, 96)
            .Select(i => DateTime.Today.AddMinutes(i * 15).ToString("t", CultureInfo.CurrentCulture)).ToList();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Calendar.PropertyChanged += (_, _) => Update();
            _vm.PropertyChanged += (_, e) =>
            {
                // Leaving the island or the tab drops an unfinished event.
                if (e.PropertyName is nameof(IslandViewModel.IsOpen) or nameof(IslandViewModel.Tab) && !(_vm.IsOpen && _vm.Tab == WidgetKind.Calendar))
                    ShowList();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var now = DateTime.Now;
        var events = _vm.Calendar.Events;
        Events.ItemsSource = events.Select(e => new { Event = e, Label = Label(e, now), JoinLabel = e.MeetingUrl is { } url ? "Join " + MeetingLink.ServiceName(url) : "" }).ToList();
        Empty.Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FeedHint.Text = _vm.Calendar.FeedError
                        ?? (_vm.Settings.CalendarFeeds.Count == 0 ? "Add your Outlook or Google calendar link in Settings." : "");
        FeedHint.Visibility = FeedHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Label(CalendarEvent e, DateTime now)
    {
        var label = RelativeTime.EventLabel(e.Start, e.IsAllDay, now);
        return e.Location is { Length: > 0 } location ? $"{label} · {location}" : label;
    }

    private void NewEvent(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var start = CalendarLogic.NextHour(DateTime.Now);
        TitleBox.Text = "";
        DateBox.SelectedDate = start.Date;
        TimeBox.SelectedIndex = start.Hour * 4;
        DurationBox.SelectedItem = Durations.First(d => d.Minutes == 60);
        AlertBox.SelectedItem = Alerts.FirstOrDefault(a => a.Minutes == _vm.Settings.NewEventAlertMinutes) ?? Alerts[2];
        FormError.Text = "";
        List.Visibility = Visibility.Collapsed;
        Form.Visibility = Visibility.Visible;
        // Typing needs the keyboard: the island takes it while the form is open.
        (Window.GetWindow(this) as IslandWindow)?.EnableKeyboard();
        Dispatcher.InvokeAsync(() => TitleBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void TitleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SaveForm(sender, e);
        if (e.Key == Key.Escape) CancelForm(sender, e);
    }

    private void SaveForm(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            FormError.Text = "Add a title.";
            return;
        }
        var date = DateBox.SelectedDate ?? DateTime.Today;
        var start = date.Date.AddMinutes(Math.Max(TimeBox.SelectedIndex, 0) * 15);
        var duration = (DurationBox.SelectedItem as Choice)?.Minutes ?? 60;
        var alert = (AlertBox.SelectedItem as Choice)?.Minutes ?? 0;
        _vm.Calendar.Add(title, start, TimeSpan.FromMinutes(duration), alert);
        _vm.Settings.NewEventAlertMinutes = alert;
        ShowList();
    }

    private void CancelForm(object sender, RoutedEventArgs e) => ShowList();

    private void ShowList()
    {
        Form.Visibility = Visibility.Collapsed;
        List.Visibility = Visibility.Visible;
        if (_vm is not null) _vm.WantsKeyboard = false;
    }

    private void DeleteEvent(object sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: CalendarEvent calendarEvent } } }) return;
        _vm.Calendar.Remove(calendarEvent);
    }

    private void Join(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string url }) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            (Window.GetWindow(this) as IslandWindow)?.CloseIsland();
        }
        catch (Exception)
        {
        }
    }
}
