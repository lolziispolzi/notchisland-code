using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using NotchIsland.Core;
using NotchIsland.ViewModels;
using NotchIsland.Views;

namespace NotchIsland;

/// <summary>
/// Starts NotchIsland: one copy only, an icon in the notification area, the island at the
/// top of the screen, desktop lyrics and the edge glow.
/// </summary>
public partial class App : Application
{
    /// <summary>%APPDATA%\NotchIsland: settings, notes, events and your wallpapers.</summary>
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NotchIsland");

    private Mutex? _singleInstance;
    private EventWaitHandle? _showSettingsSignal;
    private IslandViewModel? _vm;
    private IslandWindow? _island;
    private DesktopLyricsWindow? _lyrics;
    private EdgeGlowController? _glow;
    private SettingsWindow? _settingsWindow;
    private TourWindow? _tour;
    private System.Windows.Forms.NotifyIcon? _tray;

    private const string MutexName = "NotchIsland.SingleInstance";
    private const string SignalName = "NotchIsland.ShowSettings";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A second launch just opens Settings in the running copy.
        _singleInstance = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            if (EventWaitHandle.TryOpenExisting(SignalName, out var signal)) signal.Set();
            Shutdown();
            return;
        }
        _showSettingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        new Thread(() =>
        {
            while (_showSettingsSignal.WaitOne()) Dispatcher.InvokeAsync(ShowSettings);
        }) { IsBackground = true, Name = "NotchIsland.Signal" }.Start();

        Directory.CreateDirectory(DataFolder);
        // Log unexpected errors instead of crashing, so a bug in one widget doesn't take down the island.
        DispatcherUnhandledException += (_, args) =>
        {
            LogError(args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogError(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError(args.Exception);
            args.SetObserved();
        };

        var settings = AppSettings.Load(Path.Combine(DataFolder, "settings.json"));
        PopupTracker.Register();

        _vm = new IslandViewModel(settings, Dispatcher) { OpenSettings = ShowSettings };
        _vm.Calendar.Notify = (title, text) => _tray?.ShowBalloonTip(5000, title, text, System.Windows.Forms.ToolTipIcon.Info);
        _vm.Notify = (title, text) => _tray?.ShowBalloonTip(5000, title, text, System.Windows.Forms.ToolTipIcon.Info);
        _vm.Updater.Notify = _vm.Notify;
        _vm.Remote.Notify = _vm.Notify;

        _island = new IslandWindow(_vm);
        _island.Show();
        _lyrics = new DesktopLyricsWindow(_vm);
        _glow = new EdgeGlowController(_vm);

        SetUpTray(settings);
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            _island?.Reposition();
            _lyrics?.Reposition();
            _glow?.ScreensChanged();
        });

        await _vm.StartAsync();
        // Test and screenshot runs never update themselves.
        if (!e.Args.Any(a => a.StartsWith("--")))
        {
            _vm.Updater.Start();
            _vm.Remote.Start();
        }

        // Options for testing and screenshots: --open <widget> opens the island on that tab,
        // --settings opens Settings.
        var args = e.Args;
        var openIndex = Array.FindIndex(args, a => a == "--open");
        if (openIndex >= 0)
        {
            WidgetKind? tab = openIndex + 1 < args.Length && Enum.TryParse<WidgetKind>(args[openIndex + 1], true, out var parsed) ? parsed : null;
            // Widgets that start hidden are shown when asked for by name.
            if (tab is { } named && !settings.IsVisible(named)) settings.SetVisible(named, true);
            _island.Open(tab);
            _island.KeepOpenForTesting = true;
        }
        if (args.Contains("--edit") && _vm is not null) _vm.IsEditing = true;
        // --start-timer: shows the running timer on the closed island.
        if (args.Contains("--start-timer") && _vm is not null) _vm.Timer.StartPause();
        // --tour <step>: shows the first-run tour on that step.
        var tourIndex = Array.FindIndex(args, a => a == "--tour");
        if (tourIndex >= 0) ShowTour(tourIndex + 1 < args.Length && int.TryParse(args[tourIndex + 1], out var step) ? step : 0);
        else if (!settings.TourSeen && args.Length == 0) ShowTour();
        var settingsIndex = Array.FindIndex(args, a => a == "--settings");
        if (settingsIndex >= 0)
        {
            ShowSettings();
            if (settingsIndex + 1 < args.Length) _settingsWindow?.SelectTab(args[settingsIndex + 1]);
        }
    }

    public static void LogError(Exception? error)
    {
        if (error is null) return;
        try
        {
            File.AppendAllText(Path.Combine(DataFolder, "error.log"), $"[{DateTime.Now:u}] {error}\n\n");
        }
        catch (IOException)
        {
        }
    }

    private void SetUpTray(AppSettings settings)
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Quit NotchIsland", null, (_, _) => Shutdown());

        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/AppIcon.ico"))?.Stream;
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "NotchIsland",
            Icon = iconStream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(iconStream, 16, 16),
            ContextMenuStrip = menu,
            Visible = settings.ShowTrayIcon,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowSettings();
        };
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.ShowTrayIcon) && _tray is not null) _tray.Visible = settings.ShowTrayIcon;
        };
    }

    private void ShowSettings()
    {
        if (_vm is null) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_vm);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
        _island?.CloseIsland();
    }

    /// <summary>The first-run tour. Also opened from Settings › General.</summary>
    public void ShowTour(int step = 0)
    {
        if (_vm is null) return;
        if (_tour is null)
        {
            _tour = new TourWindow(_vm) { OpenIsland = () => _island?.Open() };
            _tour.Closed += (_, _) => _tour = null;
            _tour.Show();
        }
        _tour.GoTo(step);
        _tour.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _vm?.Audio.Use("glow", false);
        _vm?.Dictation.Dispose();
        _vm?.Hud.Dispose();
        _vm?.Messages.Dispose();
        _vm?.Settings.Save();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
