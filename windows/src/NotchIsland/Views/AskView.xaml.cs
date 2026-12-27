using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>A short conversation with Claude, right from the island.</summary>
public partial class AskView : UserControl
{
    private IslandViewModel? _vm;

    public AskView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Conversation.CollectionChanged += (_, _) => Update();
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(IslandViewModel.AskBusy) or nameof(IslandViewModel.AskError)) Update();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        Empty.Visibility = _vm.Conversation.Count == 0 && !_vm.AskBusy && _vm.AskError is null ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.InvokeAsync(Scroller.ScrollToBottom, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Send()
    {
        if (_vm is null || Question.Text.Trim().Length == 0) return;
        _vm.Ask(Question.Text);
        Question.Text = "";
    }

    private void SendClicked(object sender, RoutedEventArgs e)
    {
        if (Question.Text.Trim().Length == 0)
        {
            (Window.GetWindow(this) as IslandWindow)?.EnableKeyboard();
            Keyboard.Focus(Question);
            return;
        }
        Send();
    }

    private void QuestionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Send();
    }

    private void ClearClicked(object sender, RoutedEventArgs e) => _vm?.ClearConversation();
}
