using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using NotchIsland.Core;
using NotchIsland.Interop;
using NotchIsland.ViewModels;

namespace NotchIsland.Views;

/// <summary>
/// The island: a black pill at the top centre of the screen that grows into a panel.
/// The window is always the size of the largest island and see-through; only the black
/// shape catches the mouse, so the rest of the screen stays clickable.
/// </summary>
public partial class IslandWindow : Window
{
    private readonly IslandViewModel _vm;
    private readonly DispatcherTimer _openTimer = new();
    /// <summary>While open: closes the island once the pointer has left it.</summary>
    private readonly DispatcherTimer _leaveWatcher = new() { Interval = TimeSpan.FromMilliseconds(120) };
    /// <summary>Keeps the island above other always-on-top windows and full-screen apps.</summary>
    private readonly DispatcherTimer _topmostTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private DateTime _pointerLeftAt = DateTime.MaxValue;
    private bool _keyboardEnabled;

    private static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Set by the --open option: stays open without the pointer, for screenshots and tests.</summary>
    public bool KeepOpenForTesting { get; set; }

    public IslandWindow(IslandViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();

        var (width, height) = IslandViewModel.MaxSize;
        Width = width;
        Height = height;

        SourceInitialized += (_, _) =>
        {
            // No Alt+Tab entry, and clicks don't take focus from the app you're using.
            Native.AddExStyle(this, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            Reposition();
        };
        DpiChanged += (_, _) => Reposition();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(Reposition);

        _openTimer.Tick += (_, _) =>
        {
            _openTimer.Stop();
            Open();
        };
        _leaveWatcher.Tick += (_, _) => WatchPointer();
        _topmostTimer.Tick += (_, _) => KeepOnTop();
        _topmostTimer.Start();

        foreach (var target in new FrameworkElement[] { Island, HoverZone })
        {
            target.MouseEnter += (_, _) => PointerEntered();
            target.MouseLeave += (_, _) => _openTimer.Stop();
            target.MouseLeftButtonUp += (_, _) =>
            {
                if (!_vm.IsOpen) Open();
            };
            target.DragEnter += OnDragEnter;
            target.DragOver += OnDragOver;
            target.DragLeave += (_, _) => _vm.IsDropTargeted = false;
            target.Drop += OnDrop;
        }

        // Clicking a text field takes the keyboard; until then, the island never steals focus.
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler(OnPreviewMouseDown), true);
        Deactivated += (_, _) => DisableKeyboard();

        vm.PropertyChanged += OnViewModelChanged;
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.DisplayChoice)) Reposition();
        };
        ApplyShape(animated: false);
    }

    /// <summary>Puts the window at the top centre of the chosen display, in physical pixels.</summary>
    public void Reposition()
    {
        var screen = _vm.Settings.DisplayChoice == DisplayChoice.Pointer
            ? System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position)
            : System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null) return;
        var bounds = screen.Bounds;
        var scale = Native.ScaleAt(bounds.Left + bounds.Width / 2, bounds.Top + 1);
        var (width, height) = IslandViewModel.MaxSize;
        var pixelWidth = (int)Math.Ceiling(width * scale);
        var pixelHeight = (int)Math.Ceiling(height * scale);
        Native.PlacePixels(this, bounds.Left + (bounds.Width - pixelWidth) / 2, bounds.Top, pixelWidth, pixelHeight);
    }

    private void KeepOnTop()
    {
        if (!IsLoaded) return;
        if (!_vm.Settings.IslandAboveFullScreen && ForegroundIsFullScreen())
        {
            // The option is off: step aside for full-screen apps and games.
            if (Visibility == Visibility.Visible) Hide();
            return;
        }
        if (Visibility != Visibility.Visible) Show();
        Native.BringToTop(this);
    }

    private bool ForegroundIsFullScreen()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == Native.Handle(this)) return false;
        if (!Native.GetWindowRect(foreground, out var rect)) return false;
        var screen = System.Windows.Forms.Screen.FromHandle(foreground).Bounds;
        // The desktop and the taskbar also cover the screen, but they belong to Explorer.
        var className = new System.Text.StringBuilder(64);
        _ = GetClassName(foreground, className, className.Capacity);
        if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        return rect.Left <= screen.Left && rect.Top <= screen.Top && rect.Right >= screen.Right && rect.Bottom >= screen.Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

    /// <summary>The mouse wheel scrolls the tab strip sideways when there are more tabs than fit.</summary>
    private void TabsWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject list || FindChild<ScrollViewer>(list) is not { } scroller) return;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } found) return found;
        }
        return null;
    }

    /// Keeps the selected tab in view when the tabs scroll.
    private void TabSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list) list.ScrollIntoView(item);
    }

    private async void Unlock(object sender, RoutedEventArgs e) => await _vm.UnlockAsync(Native.Handle(this));

    // MARK: - Open and close

    private void PointerEntered()
    {
        _pointerLeftAt = DateTime.MaxValue;
        if (_vm.IsOpen || !_vm.Settings.OpenOnHover) return;
        var delay = _vm.Settings.HoverDelay;
        if (delay <= 0)
        {
            Open();
            return;
        }
        _openTimer.Interval = TimeSpan.FromSeconds(delay);
        _openTimer.Start();
    }

    public void Open(WidgetKind? tab = null)
    {
        _openTimer.Stop();
        if (tab is { } selected) _vm.Tab = selected;
        if (_vm.IsOpen) return;
        _vm.IsOpen = true;
        _pointerLeftAt = DateTime.MaxValue;
        _leaveWatcher.Start();
    }

    public void CloseIsland()
    {
        _leaveWatcher.Stop();
        DisableKeyboard();
        _vm.IsOpen = false;
        _vm.IsDropTargeted = false;
    }

    /// <summary>
    /// Closes the island shortly after the pointer leaves it, unless you're typing, holding
    /// the mouse (dragging a file out), or using a menu or drop-down that belongs to it.
    /// </summary>
    private void WatchPointer()
    {
        if (!_vm.IsOpen)
        {
            _leaveWatcher.Stop();
            return;
        }
        var busy = KeepOpenForTesting || _vm.WantsKeyboard || Native.LeftButtonDown || Mouse.Captured is not null || HasOpenPopup();
        if (busy || IsPointerOverIsland())
        {
            _pointerLeftAt = DateTime.MaxValue;
            return;
        }
        if (_pointerLeftAt == DateTime.MaxValue) _pointerLeftAt = DateTime.Now;
        else if (DateTime.Now - _pointerLeftAt >= CloseDelay) CloseIsland();
    }

    private bool IsPointerOverIsland()
    {
        if (!Island.IsVisible) return false;
        var cursor = Native.CursorPixels();
        var topLeft = Island.PointToScreen(new Point(0, 0));
        var bottomRight = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        // A few pixels of slack, so the edge doesn't flicker.
        return cursor.X >= topLeft.X - 4 && cursor.X <= bottomRight.X + 4 && cursor.Y >= topLeft.Y - 8 && cursor.Y <= bottomRight.Y + 4;
    }

    private static bool HasOpenPopup() =>
        Application.Current.Windows.OfType<Window>().Any(w => w is not IslandWindow && w.IsActive && w.Owner is IslandWindow)
        || PopupTracker.OpenCount > 0;

    // MARK: - Keyboard

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindParent<TextBoxBase>(source) is not null) EnableKeyboard();
    }

    /// <summary>Lets the island take the keyboard while a text field needs it.</summary>
    public void EnableKeyboard()
    {
        if (_keyboardEnabled) return;
        _keyboardEnabled = true;
        _vm.WantsKeyboard = true;
        Native.RemoveExStyle(this, Native.WS_EX_NOACTIVATE);
        Activate();
        Native.SetForegroundWindow(Native.Handle(this));
    }

    private void DisableKeyboard()
    {
        if (!_keyboardEnabled) return;
        _keyboardEnabled = false;
        _vm.WantsKeyboard = false;
        Keyboard.ClearFocus();
        Native.AddExStyle(this, Native.WS_EX_NOACTIVATE);
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var node = child; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is T match) return match;
        }
        return null;
    }

    // MARK: - Drag and drop

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || !_vm.Settings.IsVisible(WidgetKind.Drop))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        _vm.IsDropTargeted = true;
        Open(WidgetKind.Drop);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        _vm.IsDropTargeted = false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        _vm.Shelf.Add(files);
        Open(WidgetKind.Drop);
        e.Handled = true;
    }

    // MARK: - Shape

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IslandViewModel.IslandWidth) or nameof(IslandViewModel.IslandHeight) or nameof(IslandViewModel.IsOpen))
        {
            ApplyShape(animated: true);
        }
    }

    private double _shownWidth = -1, _shownHeight = -1;
    private bool _shownOpen;

    /// <summary>Springs the island to its new size.</summary>
    private void ApplyShape(bool animated)
    {
        var width = _vm.IslandWidth;
        var height = _vm.IslandHeight;
        var open = _vm.IsOpen;
        if (width == _shownWidth && height == _shownHeight && open == _shownOpen) return;
        _shownWidth = width;
        _shownHeight = height;
        _shownOpen = open;

        Island.CornerRadius = open ? new CornerRadius(26) : height <= IslandViewModel.PillHeight ? new CornerRadius(5) : new CornerRadius(16);
        HoverZone.Visibility = !open && _vm.ClosedActivity == ClosedActivity.None ? Visibility.Visible : Visibility.Collapsed;

        IEasingFunction ease = open ? new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = animated ? TimeSpan.FromMilliseconds(open ? 380 : 260) : TimeSpan.Zero;
        Animate(Island, WidthProperty, width, duration, ease);
        Animate(Island, HeightProperty, height, duration, ease);
        Shadow.BeginAnimation(DropShadowEffectOpacity, new DoubleAnimation(open ? 0.55 : 0, duration));
    }

    private static readonly DependencyProperty DropShadowEffectOpacity = System.Windows.Media.Effects.DropShadowEffect.OpacityProperty;

    private static void Animate(UIElement element, DependencyProperty property, double to, TimeSpan duration, IEasingFunction ease)
    {
        if (duration == TimeSpan.Zero)
        {
            element.BeginAnimation(property, null);
            element.SetValue(property, to);
            return;
        }
        element.BeginAnimation(property, new DoubleAnimation(to, duration) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>Counts open context menus so the island stays open while you use them.</summary>
public static class PopupTracker
{
    public static int OpenCount { get; private set; }

    public static void Register()
    {
        // Combo boxes capture the mouse while their list is open, which the island already checks.
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((_, _) => OpenCount++));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((_, _) => OpenCount = Math.Max(0, OpenCount - 1)));
    }
}
