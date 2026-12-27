using System.Windows;
using System.Windows.Controls;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>Start and stop dictation. What you say is typed into the app you're using.</summary>
public partial class DictationView : UserControl
{
    private IslandViewModel? _vm;

    public DictationView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Dictation.PropertyChanged += (_, _) => Update();
            _vm.Settings.PropertyChanged += (_, _) => Update();
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var dictation = _vm.Dictation;
        Status.Text = dictation.IsListening ? "Listening…" : "Dictation";
        Detail.Text = dictation.Error
            ?? (dictation.IsListening && dictation.LastText.Length > 0 ? $"“{dictation.LastText}”"
            : _vm.Settings.DictationHotkey
                ? "Click in any text field, then press Ctrl+Shift+Space and talk. Press it again to stop."
                : "Click in any text field, then start dictation here and talk.");
    }

    private void Toggle(object sender, RoutedEventArgs e) => _vm?.Dictation.Toggle();
}
