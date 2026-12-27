using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NotchIsland.Core;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>Sticky notes: a list on the left, the selected note on the right.</summary>
public partial class NotesView : UserControl
{
    private IslandViewModel? _vm;
    private bool _updating;

    private NotesStore? Notes => _vm?.Notes;

    public NotesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Notes.Changed += () => Dispatcher.InvokeAsync(Update);
            Update();
        };
    }

    private void Update()
    {
        if (Notes is null) return;
        _updating = true;
        var empty = Notes.Notes.Count == 0;
        Empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Editor.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        List.ItemsSource = Notes.Notes.ToList();
        List.SelectedItem = Notes.Selected;

        if (Notes.Selected is { } note)
        {
            if (Text.Text != note.Text) Text.Text = note.Text;
            Text.Background = Brush(note.Color.Hex(), 0.16);
            Text.BorderThickness = new Thickness(1);
            Text.BorderBrush = Brush(note.Color.Hex(), 0.35);
            PinButton.Content = note.IsPinned ? Glyphs.Unpin : Glyphs.Pin;
            PinButton.ToolTip = note.IsPinned ? "Unpin" : "Pin as important";
            Colors.ItemsSource = Enum.GetValues<NoteColor>().Select(c => new
            {
                Color = c,
                Name = c.ToString(),
                Ring = c == note.Color ? 1.5 : 0,
            }).ToList();
        }
        _updating = false;
    }

    private static SolidColorBrush Brush(string hex, double alpha)
    {
        var c = HexColor.Parse(hex) ?? (255, 255, 255);
        return new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B));
    }

    private void AddNote(object sender, RoutedEventArgs e)
    {
        if (Notes is null) return;
        Notes.Add();
        Update();
        // Typing needs the keyboard: the island takes it for the note.
        (Window.GetWindow(this) as IslandWindow)?.EnableKeyboard();
        Dispatcher.InvokeAsync(() => Keyboard.Focus(Text), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Notes is null || List.SelectedItem is not Note note) return;
        Notes.SelectedId = note.Id;
        Update();
    }

    private void TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || Notes?.Selected is not { } note || note.Text == Text.Text) return;
        _updating = true;
        Notes.UpdateText(note.Id, Text.Text);
        _updating = false;
        // Refresh the list titles without disturbing the caret.
        List.ItemsSource = Notes.Notes.ToList();
        _updating = true;
        List.SelectedItem = Notes.Selected;
        _updating = false;
    }

    private void PickColor(object sender, MouseButtonEventArgs e)
    {
        if (Notes?.Selected is { } note && sender is FrameworkElement { DataContext: { } item }
            && item.GetType().GetProperty("Color")?.GetValue(item) is NoteColor color)
        {
            Notes.SetColor(note.Id, color);
        }
    }

    private void TogglePin(object sender, RoutedEventArgs e)
    {
        if (Notes?.Selected is { } note) Notes.TogglePin(note.Id);
    }

    private void Delete(object sender, RoutedEventArgs e)
    {
        if (Notes?.Selected is { } note) Notes.Delete(note.Id);
    }

    private static Note? MenuNote(object sender) =>
        sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { DataContext: Note note } } } ? note : null;

    private void TogglePinMenu(object sender, RoutedEventArgs e)
    {
        if (MenuNote(sender) is { } note) Notes?.TogglePin(note.Id);
    }

    private void DeleteMenu(object sender, RoutedEventArgs e)
    {
        if (MenuNote(sender) is { } note) Notes?.Delete(note.Id);
    }
}
