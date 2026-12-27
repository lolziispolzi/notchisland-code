using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class SportsView : UserControl
{
    private IslandViewModel? _vm;

    public SportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Sports.PropertyChanged += (_, _) => Update();
            _vm.Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppSettings.FavoriteTeam)) Update();
            };
            Update();
        };
    }

    /// <summary>Team logos load from ESPN's CDN and are cached for the session.</summary>
    private static readonly Dictionary<string, BitmapImage> LogoCache = new();

    public static ImageSource? Logo(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (LogoCache.TryGetValue(url, out var cached)) return cached;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(url);
            image.DecodePixelWidth = 80;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            LogoCache[url] = image;
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void Update()
    {
        if (_vm is null) return;
        var sports = _vm.Sports;
        var team = _vm.Settings.FavoriteTeam;
        if (team is null)
        {
            ShowMessage("🏆", "Pick your team", "Search any team in Settings to follow its games in every competition.", "Open Settings");
            return;
        }
        if (sports.Snapshot is not { } snapshot)
        {
            if (sports.State.ErrorMessage is { } error) ShowMessage("⚠️", error, null, "Try Again");
            else ShowMessage(team.League?.Emoji() ?? "🏆", "Loading scores…", null, null);
            return;
        }
        if (snapshot.Featured is null && snapshot.Upcoming.Count == 0 && snapshot.Recent.Count == 0)
        {
            ShowMessage(team.League?.Emoji() ?? "🏆", $"No games for {team.Name}", "Nothing scheduled right now.", null);
            return;
        }

        Message.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;

        if (snapshot.Featured is { } game)
        {
            Featured.Visibility = Visibility.Visible;
            AwayLogo.Source = Logo(game.Away.Team.LogoUrl);
            HomeLogo.Source = Logo(game.Home.Team.LogoUrl);
            AwayName.Text = game.Away.Team.ShortLabel;
            HomeName.Text = game.Home.Team.ShortLabel;
            Score.Text = game.State == GameState.Pre ? "vs" : $"{game.Away.Score ?? "0"} – {game.Home.Score ?? "0"}";
            LiveDot.Visibility = game.State == GameState.Live ? Visibility.Visible : Visibility.Collapsed;
            Status.Text = game.State == GameState.Pre
                ? $"{game.Date.LocalDateTime.ToString("ddd, d MMM", CultureInfo.CurrentCulture)} · {game.Date.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}"
                : game.Detail;
            Competition.Text = game.Competition ?? "";
        }
        else
        {
            Featured.Visibility = Visibility.Collapsed;
        }

        // Two of each fit the island; the featured game is on the left.
        Upcoming.ItemsSource = snapshot.Upcoming.Take(2).Select(g =>
        {
            var opponent = g.Opponent(team.Id);
            return new
            {
                Logo = Logo(opponent?.Team.LogoUrl),
                Opponent = (opponent?.IsHome == true ? "at " : "vs ") + (opponent?.Team.ShortLabel ?? ""),
                Competition = g.Competition ?? "",
                When = $"{g.Date.LocalDateTime.ToString("ddd", CultureInfo.CurrentCulture)} {g.Date.LocalDateTime.ToString("t", CultureInfo.CurrentCulture)}",
            };
        }).ToList();
        UpcomingLabel.Visibility = snapshot.Upcoming.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Recent.ItemsSource = snapshot.Recent.Take(2).Select(g =>
        {
            var result = g.Result(team.Id) ?? "";
            var opponent = g.Opponent(team.Id);
            return new
            {
                Result = result,
                ResultBrush = result == "W" ? Brushes.LimeGreen : result == "L" ? Brushes.IndianRed : Brushes.Gainsboro,
                Opponent = (opponent?.IsHome == true ? "at " : "vs ") + (opponent?.Team.ShortLabel ?? ""),
                Score = $"{g.Side(team.Id)?.Score ?? "-"}–{opponent?.Score ?? "-"}",
            };
        }).ToList();
        RecentLabel.Visibility = snapshot.Recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowMessage(string icon, string title, string? text, string? button)
    {
        Body.Visibility = Visibility.Collapsed;
        Message.Visibility = Visibility.Visible;
        MessageIcon.Text = icon;
        MessageTitle.Text = title;
        MessageText.Text = text ?? "";
        MessageText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        MessageButton.Content = button;
        MessageButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void MessageAction(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (_vm.Settings.FavoriteTeam is null) _vm.OpenSettings();
        else _vm.Sports.Refresh();
    }
}
