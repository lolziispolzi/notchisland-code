using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NotchIsland.Core;
using NotchIsland.Services;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class SettingsWindow : Window
{
    private readonly IslandViewModel _vm;
    private AppSettings Settings => _vm.Settings;

    private static readonly int[] HeadsUpChoices = { 0, 5, 10, 15, 30 };

    public SettingsWindow(IslandViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        LaunchAtLoginBox.IsChecked = LaunchAtLogin.IsEnabled;
        DisplayBox.SelectedIndex = Settings.DisplayChoice == DisplayChoice.Primary ? 0 : 1;
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"NotchIsland for Windows {version?.ToString(3) ?? "dev"}";

        HeadsUpBox.ItemsSource = HeadsUpChoices.Select(m => m == 0 ? "Off" : $"{m} min before").ToList();
        HeadsUpBox.SelectedIndex = Math.Max(0, Array.IndexOf(HeadsUpChoices, Settings.EventHeadsUpMinutes));

        (Settings.WallpaperTheme == "dark" ? DarkTheme : LightTheme).IsChecked = true;
        ThemeBox.ItemsSource = Enum.GetValues<IslandTheme>().Select(t => t.Title()).ToList();
        ThemeBox.SelectedIndex = (int)Settings.Theme;

        Settings.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.WidgetOrder) or nameof(AppSettings.HiddenWidgets) or nameof(AppSettings.LockedWidgets): UpdateWidgets(); break;
                case nameof(AppSettings.ManualLocation): UpdateCity(); break;
                case nameof(AppSettings.FavoriteTeam): UpdateTeam(); break;
                case nameof(AppSettings.CalendarFeeds): UpdateFeeds(); break;
                case nameof(AppSettings.CustomDropFolders): UpdateFolders(); break;
                case nameof(AppSettings.CurrentWallpaperId) or nameof(AppSettings.WallpaperTheme): UpdateWallpapers(); break;
            }
        };
        vm.Sports.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SportsService.AllTeams) or nameof(SportsService.TeamsState)) UpdateTeamSearch();
        };
        vm.Calendar.PropertyChanged += (_, _) => UpdateFeeds();
        vm.Wallpapers.PropertyChanged += (_, _) => UpdateWallpapers();

        UpdateWidgets();
        UpdateCity();
        UpdateTeam();
        UpdateFeeds();
        UpdateFolders();
        UpdateWallpapers();
        vm.Sports.LoadAllTeams();
    }

    /// <summary>Shows the tab with this header, e.g. "Wallpaper".</summary>
    public void SelectTab(string header)
    {
        if (Content is not TabControl tabs) return;
        foreach (TabItem tab in tabs.Items)
        {
            if ((tab.Header as string)?.StartsWith(header, StringComparison.OrdinalIgnoreCase) == true) tabs.SelectedItem = tab;
        }
    }

    // MARK: - General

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

    private void DisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DisplayBox.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<DisplayChoice>(tag, out var choice))
            Settings.DisplayChoice = choice;
    }

    private void Quit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private void ShowTour(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowTour();
    private void PairPhone(object sender, RoutedEventArgs e) => _vm.Remote.StartPairing();
    private void CancelPairing(object sender, RoutedEventArgs e) => _vm.Remote.CancelPairing();
    private void DisconnectPhone(object sender, RoutedEventArgs e) => _vm.Remote.Disconnect();

    private void RemovePhone(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PairedPhone phone }
            && MessageBox.Show(this, $"Remove {phone.Name}? It won't be able to use this PC until you pair it again.", "NotchIsland", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
        {
            _vm.Remote.RemovePhone(phone);
        }
    }

    private async void CheckForUpdates(object sender, RoutedEventArgs e) => await _vm.Updater.CheckAsync(manual: true);

    private async void InstallUpdate(object sender, RoutedEventArgs e) => await _vm.Updater.InstallAsync(automatic: false);

    // MARK: - Layout

    private void UpdateWidgets()
    {
        var order = Settings.WidgetOrder;
        WidgetList.ItemsSource = order.Select((kind, i) => new
        {
            Kind = kind,
            Title = kind.Title(),
            Visible = Settings.IsVisible(kind),
            Locked = Settings.LockedWidgets.Contains(kind),
            CanMoveUp = i > 0,
            CanMoveDown = i < order.Count - 1,
        }).ToList();
    }

    private void WidgetToggled(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: WidgetKind kind } box)
        {
            Settings.SetVisible(kind, box.IsChecked == true);
            UpdateWidgets();
        }
    }

    private async void WidgetLockToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: WidgetKind kind } box) return;
        if (box.IsChecked == true)
        {
            // Only lock what can be unlocked again.
            if (!await HelloLock.IsAvailableAsync())
            {
                MessageBox.Show(this, "Set up Windows Hello or a PIN in Windows Settings › Accounts › Sign-in options first.", "NotchIsland");
                UpdateWidgets();
                return;
            }
            Settings.LockedWidgets = Settings.LockedWidgets.Append(kind).Distinct().ToList();
        }
        else
        {
            // Unlocking a widget for good needs Windows Hello too.
            var error = await HelloLock.VerifyAsync(new System.Windows.Interop.WindowInteropHelper(this).Handle, "Remove the lock from " + kind.Title());
            if (error is null) Settings.LockedWidgets = Settings.LockedWidgets.Where(k => k != kind).ToList();
            else if (error.Length > 0) MessageBox.Show(this, error, "NotchIsland");
        }
        UpdateWidgets();
    }

    private void IslandThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedIndex >= 0) Settings.Theme = (IslandTheme)ThemeBox.SelectedIndex;
    }

    private void WidgetUp(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WidgetKind kind }) Settings.Move(kind, -1);
    }

    private void WidgetDown(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WidgetKind kind }) Settings.Move(kind, 1);
    }

    // MARK: - Weather

    private void UpdateCity() =>
        CityText.Text = Settings.ManualLocation is { } city ? $"City: {city.Label}" : "No city set.";

    private void CityQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SearchCity(sender, e);
    }

    private async void SearchCity(object sender, RoutedEventArgs e)
    {
        try
        {
            var results = await WeatherService.SearchAsync(CityQuery.Text);
            CityResults.ItemsSource = results;
            CityResults.Visibility = results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (results.Count == 0) CityText.Text = "No matching places.";
        }
        catch (Exception)
        {
            CityText.Text = "Couldn't search. Check your connection.";
        }
    }

    private void CityPicked(object sender, SelectionChangedEventArgs e)
    {
        if (CityResults.SelectedItem is not WeatherLocation location) return;
        Settings.ManualLocation = location;
        CityResults.Visibility = Visibility.Collapsed;
        CityQuery.Text = "";
    }

    // MARK: - Sports

    private void UpdateTeam()
    {
        var team = Settings.FavoriteTeam;
        TeamName.Text = team?.Name ?? "No team yet";
        TeamLeague.Text = team?.LeagueTitle ?? "Search below and pick your team.";
        TeamLogo.Source = SportsView.Logo(team?.LogoUrl);
        RemoveTeamButton.Visibility = team is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateTeamSearch()
    {
        var sports = _vm.Sports;
        TeamsStatus.Text = sports.TeamsState.IsLoading ? "Loading teams from 21 leagues…"
            : sports.TeamsState.ErrorMessage ?? $"{sports.AllTeams.Count} teams. Type a name, city or abbreviation.";
        TeamQueryChanged(this, null!);
    }

    private void TeamQueryChanged(object sender, TextChangedEventArgs e)
    {
        TeamResults.ItemsSource = _vm.Sports.Search(TeamQuery.Text)
            .Select(t => new { Team = t, Logo = SportsView.Logo(t.LogoUrl) }).ToList();
    }

    private void TeamPicked(object sender, SelectionChangedEventArgs e)
    {
        if (TeamResults.SelectedItem?.GetType().GetProperty("Team")?.GetValue(TeamResults.SelectedItem) is not SavedTeam team) return;
        Settings.FavoriteTeam = team;
        TeamQuery.Text = "";
    }

    private void RemoveTeam(object sender, RoutedEventArgs e) => Settings.FavoriteTeam = null;

    // MARK: - Lyrics

    private void ResetOffset(object sender, RoutedEventArgs e) => Settings.LyricsOffset = 0;

    // MARK: - Calendar

    private void UpdateFeeds()
    {
        FeedList.ItemsSource = Settings.CalendarFeeds.ToList();
        FeedStatus.Text = _vm.Calendar.IsLoading ? "Loading calendars…"
            : _vm.Calendar.FeedError ?? (Settings.CalendarFeeds.Count > 0 ? $"{_vm.Calendar.Events.Count} events this week." : "");
    }

    private void AddFeed(object sender, RoutedEventArgs e)
    {
        var url = FeedUrl.Text.Trim();
        if (!(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)
              || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
        {
            FeedStatus.Text = "Paste a link that starts with https:// or webcal://.";
            return;
        }
        if (Settings.CalendarFeeds.Contains(url)) return;
        Settings.CalendarFeeds = Settings.CalendarFeeds.Append(url).ToList();
        FeedUrl.Text = "";
    }

    private void RemoveFeed(object sender, RoutedEventArgs e)
    {
        if (FeedList.SelectedItem is string url) Settings.CalendarFeeds = Settings.CalendarFeeds.Where(f => f != url).ToList();
    }

    private void HeadsUpChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HeadsUpBox.SelectedIndex >= 0) Settings.EventHeadsUpMinutes = HeadsUpChoices[HeadsUpBox.SelectedIndex];
    }

    // MARK: - Drop Zone

    private void UpdateFolders()
    {
        DetectedFolders.ItemsSource = ShelfService.DetectedDestinations();
        CustomFolders.ItemsSource = Settings.CustomDropFolders.ToList();
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Add a Drop Zone Folder" };
        if (dialog.ShowDialog(this) != true || Settings.CustomDropFolders.Contains(dialog.FolderName)) return;
        Settings.CustomDropFolders = Settings.CustomDropFolders.Append(dialog.FolderName).ToList();
    }

    private void RemoveFolder(object sender, RoutedEventArgs e)
    {
        if (CustomFolders.SelectedItem is string folder)
            Settings.CustomDropFolders = Settings.CustomDropFolders.Where(f => f != folder).ToList();
    }

    // MARK: - Wallpaper

    private void UpdateWallpapers()
    {
        var library = _vm.Wallpapers;
        WallpaperMessage.Text = library.Message ?? (library.Current?.Credit is { } credit ? $"Current: {credit}" : "");
        WallpaperMessage.Visibility = WallpaperMessage.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var accent = SystemParameters.WindowGlassBrush ?? Brushes.DodgerBlue;
        WallpaperSections.ItemsSource = library.Sections.Select(section => new
        {
            Title = section.Category.Title(),
            Items = section.Items.Select(item =>
            {
                var current = item.Id == Settings.CurrentWallpaperId;
                return new
                {
                    Item = item,
                    Thumb = library.Thumbnail(item),
                    Help = item.Credit ?? "Set as wallpaper",
                    HasSource = item.Source is not null,
                    Border = current ? accent : new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
                    BorderWidth = new Thickness(current ? 3 : 1),
                };
            }).ToList(),
        }).ToList();
        KeySaved.Visibility = library.HasApiKey ? Visibility.Visible : Visibility.Collapsed;
        KeyEntry.Visibility = library.HasApiKey ? Visibility.Collapsed : Visibility.Visible;
        DesignButton.IsEnabled = !library.IsWorking;
        DesignButton.Content = library.IsWorking ? "Designing…" : "Design";
    }

    private void ThemeChanged(object sender, RoutedEventArgs e)
    {
        Settings.WallpaperTheme = DarkTheme.IsChecked == true ? "dark" : "light";
    }

    private static WallpaperItem? ItemFrom(object sender) => sender switch
    {
        FrameworkElement { Tag: WallpaperItem item } => item,
        MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: WallpaperItem item } } } => item,
        _ => null,
    };

    private void WallpaperClicked(object sender, MouseButtonEventArgs e)
    {
        if (ItemFrom(sender) is { } item) _vm.Wallpapers.Apply(item);
    }

    private void ApplyWallpaperMenu(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is { } item) _vm.Wallpapers.Apply(item);
    }

    private void AboutWallpaper(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender)?.Source is { } url) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void RemoveWallpaper(object sender, RoutedEventArgs e)
    {
        if (ItemFrom(sender) is { } item) _vm.Wallpapers.Remove(item);
    }

    private void ImportWallpapers(object sender, RoutedEventArgs e) => _vm.Wallpapers.Import();

    private void DesignPromptKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Design(sender, e);
    }

    private void Design(object sender, RoutedEventArgs e) => _vm.Wallpapers.Generate(DesignPrompt.Text);

    private void SaveKey(object sender, RoutedEventArgs e)
    {
        _vm.Wallpapers.SaveApiKey(ApiKeyBox.Password);
        ApiKeyBox.Password = "";
        UpdateWallpapers();
    }

    private void ForgetKey(object sender, RoutedEventArgs e)
    {
        _vm.Wallpapers.ForgetApiKey();
        UpdateWallpapers();
    }
}
