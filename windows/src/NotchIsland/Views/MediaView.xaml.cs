using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using NotchIsland.Core;
using NotchIsland.Services;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

public partial class MediaView : UserControl
{
    private IslandViewModel? _vm;

    public MediaView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as IslandViewModel);
    }

    private void Attach(IslandViewModel? vm)
    {
        _vm = vm;
        if (vm is null) return;
        Seek.Seek = vm.Media.Seek;
        vm.Media.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MediaService.IsPlaying)) UpdatePlayGlyph();
        };
        vm.Lyrics.PropertyChanged += (_, _) => UpdateLyricsStatus();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IslandViewModel.MediaShowsLyrics)) UpdateLyricsStatus();
        };
        UpdatePlayGlyph();
        UpdateLyricsStatus();
    }

    private void UpdatePlayGlyph()
    {
        var glyph = _vm?.Media.IsPlaying == true ? Glyphs.Pause : Glyphs.Play;
        PlayPauseButton.Content = glyph;
        SmallPlayPause.Content = glyph;
        PlayPauseButton.ToolTip = _vm?.Media.IsPlaying == true ? "Pause" : "Play";
    }

    private void UpdateLyricsStatus()
    {
        if (_vm is null) return;
        var lyrics = _vm.Lyrics;
        LyricsStatus.Text = lyrics.State.IsLoading ? "Finding lyrics…"
            : lyrics.State.ErrorMessage is { } error ? error
            : lyrics.NotFound ? "No lyrics for this song."
            : lyrics.Lyrics is { Instrumental: true, Plain.Count: 0, IsSynced: false } ? "Instrumental ♪"
            : "";
        LyricsStatus.Visibility = LyricsStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PlayPause(object sender, RoutedEventArgs e) => _vm?.Media.PlayPause();
    private void Next(object sender, RoutedEventArgs e) => _vm?.Media.Next();
    private void Previous(object sender, RoutedEventArgs e) => _vm?.Media.Previous();
    private void Shuffle(object sender, RoutedEventArgs e) => _vm?.Media.ToggleShuffle();
    private void Repeat(object sender, RoutedEventArgs e) => _vm?.Media.ToggleRepeat();
    private void OpenPlayer(object sender, RoutedEventArgs e) => _vm?.Media.OpenPlayer();

    private void ShowLyrics(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.MediaShowsLyrics = true;
    }

    private void HideLyrics(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.MediaShowsLyrics = false;
    }
}
