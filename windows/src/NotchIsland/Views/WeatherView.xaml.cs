using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class WeatherView : UserControl
{
    private IslandViewModel? _vm;

    public WeatherView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Weather.PropertyChanged += (_, _) => Update();
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var weather = _vm.Weather;
        if (weather.Snapshot is { } s)
        {
            Forecast.Visibility = Visibility.Visible;
            Message.Visibility = Visibility.Collapsed;
            Place.Text = s.LocationName;
            Icon.Text = WeatherCode.Emoji(s.Code, s.IsDay);
            Temp.Text = Temperature.Format(s.Temperature);
            Condition.Text = WeatherCode.Description(s.Code);
            Details.Text = $"Feels {Temperature.Format(s.FeelsLike)} · {s.Humidity}% · {(int)Math.Round(s.WindSpeed)} {s.Unit.WindLabel()}";
            Days.ItemsSource = s.Days.Take(5).Select((d, i) => new
            {
                Label = i == 0 ? "Today" : d.Date.ToString("ddd", CultureInfo.CurrentCulture),
                Emoji = WeatherCode.Emoji(d.Code),
                High = Temperature.Format(d.High),
                Low = Temperature.Format(d.Low),
                Chance = d.PrecipitationChance is >= 20 ? $"{d.PrecipitationChance}%" : "",
            }).ToList();
            return;
        }

        Forecast.Visibility = Visibility.Collapsed;
        Message.Visibility = Visibility.Visible;
        if (weather.NeedsLocation)
        {
            Show(Glyphs.Location, "No location", "Turn on location in Windows, or pick a city in Settings.", "Open Settings");
        }
        else if (weather.State.ErrorMessage is { } error)
        {
            Show(Glyphs.Warning, error, null, "Try Again");
        }
        else
        {
            Show(Glyphs.Refresh, "Loading the weather…", null, null);
        }
    }

    private void Show(string glyph, string title, string? text, string? button)
    {
        MessageIcon.Text = glyph;
        MessageTitle.Text = title;
        MessageText.Text = text ?? "";
        MessageText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        MessageButton.Content = button;
        MessageButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void MessageAction(object sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (_vm.Weather.NeedsLocation) _vm.OpenSettings();
        else _vm.Weather.Refresh();
    }
}
