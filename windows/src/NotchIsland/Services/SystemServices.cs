using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NotchIsland.Core;

namespace NotchIsland.Services;

/// <summary>A folder files can be copied to from the drop zone.</summary>
public sealed record DropDestination(string Name, string Path, string Glyph);

/// <summary>
/// The drop zone: files dropped on the island wait here until they are copied, moved,
/// shared or dragged out. Stores references, not copies.
/// </summary>
public sealed partial class ShelfService : ObservableObject
{
    public ObservableCollection<string> Items { get; } = new();
    [ObservableProperty] private List<DropDestination> _destinations = new();
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _statusMessage;

    private readonly AppSettings _settings;
    private readonly string _savePath;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    public ShelfService(AppSettings settings, string savePath)
    {
        _settings = settings;
        _savePath = savePath;
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusMessage = null;
        };
        try
        {
            if (File.Exists(savePath))
            {
                foreach (var path in JsonSerializer.Deserialize<List<string>>(File.ReadAllText(savePath)) ?? new())
                {
                    if (File.Exists(path) || Directory.Exists(path)) Items.Add(path);
                }
            }
        }
        catch (Exception)
        {
        }
        Items.CollectionChanged += (_, _) => Save();
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.CustomDropFolders)) RefreshDestinations();
        };
        RefreshDestinations();
    }

    public string CountLabel => ShelfLogic.CountLabel(Items.Count);

    public void Add(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var full = System.IO.Path.GetFullPath(path);
            if (!Items.Contains(full, StringComparer.OrdinalIgnoreCase)) Items.Add(full);
        }
        OnPropertyChanged(nameof(CountLabel));
    }

    public void Remove(string path)
    {
        Items.Remove(path);
        OnPropertyChanged(nameof(CountLabel));
    }

    public void Clear()
    {
        Items.Clear();
        OnPropertyChanged(nameof(CountLabel));
    }

    /// <summary>Lets you pick files to add, for when dragging isn't convenient.</summary>
    public void ChooseFiles()
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Add to Drop Zone" };
        if (dialog.ShowDialog() == true) Add(dialog.FileNames);
    }

    public void RefreshDestinations()
    {
        var custom = _settings.CustomDropFolders
            .Where(Directory.Exists)
            .Select(p => new DropDestination(System.IO.Path.GetFileName(p.TrimEnd('\\')), p, Glyphs.Folder));
        Destinations = DetectedDestinations().Concat(custom).ToList();
    }

    /// <summary>Common folders plus cloud drives found on this PC. Cloud apps sync whatever is copied into their folder.</summary>
    public static List<DropDestination> DetectedDestinations()
    {
        var result = new List<DropDestination>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        void AddIf(string name, string? path, string glyph)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path) || result.Any(d => d.Name == name)) return;
            result.Add(new DropDestination(name, path, glyph));
        }
        AddIf("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Glyphs.Folder);
        AddIf("Downloads", System.IO.Path.Combine(home, "Downloads"), Glyphs.Download);
        AddIf("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Glyphs.Folder);
        AddIf("OneDrive", Environment.GetEnvironmentVariable("OneDrive"), Glyphs.Folder);
        AddIf("iCloud Drive", System.IO.Path.Combine(home, "iCloudDrive"), Glyphs.Folder);
        AddIf("Dropbox", System.IO.Path.Combine(home, "Dropbox"), Glyphs.Folder);
        AddIf("Google Drive", @"G:\My Drive", Glyphs.Folder);
        return result;
    }

    /// <summary>Copies (or moves) files into a folder. Defaults to every item.</summary>
    public async void Copy(string folder, bool move = false, IReadOnlyList<string>? only = null)
    {
        var sources = (only ?? Items).ToList();
        if (sources.Count == 0 || IsBusy) return;
        IsBusy = true;
        var removeAfter = move || _settings.RemoveAfterCopy;
        var (succeeded, failed) = await Task.Run(() => Transfer(sources, folder, move));
        IsBusy = false;
        if (removeAfter) foreach (var path in succeeded) Items.Remove(path);
        OnPropertyChanged(nameof(CountLabel));
        ShowStatus(failed.Count == 0
            ? $"{(move ? "Moved" : "Copied")} {ShelfLogic.CountLabel(succeeded.Count)} to {System.IO.Path.GetFileName(folder.TrimEnd('\\'))}"
            : $"{ShelfLogic.CountLabel(failed.Count)} could not be copied");
    }

    /// <summary>Asks for a folder, then copies or moves every item there.</summary>
    public void ChooseFolder(bool move)
    {
        var dialog = new OpenFolderDialog { Title = move ? "Move Here" : "Copy Here" };
        if (dialog.ShowDialog() == true) Copy(dialog.FolderName, move);
    }

    public void CopyToClipboard()
    {
        if (Items.Count == 0) return;
        var list = new StringCollection();
        list.AddRange(Items.ToArray());
        Clipboard.SetFileDropList(list);
        ShowStatus($"Copied {ShelfLogic.CountLabel(Items.Count)} to the clipboard");
    }

    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception) { }
    }

    public static void ShowInExplorer(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    private static (List<string> Succeeded, List<string> Failed) Transfer(List<string> sources, string folder, bool move)
    {
        var ok = new List<string>();
        var failed = new List<string>();
        foreach (var source in sources)
        {
            var target = ShelfLogic.UniqueDestination(source, folder);
            try
            {
                if (Directory.Exists(source))
                {
                    if (move) Directory.Move(source, target);
                    else CopyDirectory(source, target);
                }
                else if (move)
                {
                    File.Move(source, target);
                }
                else
                {
                    File.Copy(source, target);
                }
                ok.Add(source);
            }
            catch (Exception)
            {
                failed.Add(source);
            }
        }
        return (ok, failed);
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, System.IO.Path.Combine(target, System.IO.Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source)) CopyDirectory(dir, System.IO.Path.Combine(target, System.IO.Path.GetFileName(dir)));
    }

    private void ShowStatus(string message)
    {
        StatusMessage = message;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_savePath)!);
            File.WriteAllText(_savePath, JsonSerializer.Serialize(Items.ToList()));
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Battery level and charging, polled every 20 seconds (and on power changes).</summary>
public sealed partial class BatteryService : ObservableObject
{
    [ObservableProperty] private int? _percent;
    [ObservableProperty] private bool _isCharging;
    [ObservableProperty] private bool _hasBattery;

    /// <summary>Called when the charger is plugged in.</summary>
    public Action? PluggedIn { get; set; }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };

    public BatteryService()
    {
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        SystemEvents.PowerModeChanged += (_, _) => Application.Current?.Dispatcher.InvokeAsync(Refresh);
        Refresh();
    }

    public bool IsLow => Percent is <= 20 && !IsCharging;

    public void Refresh()
    {
        var status = System.Windows.Forms.SystemInformation.PowerStatus;
        HasBattery = status.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery
                     && status.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown;
        if (!HasBattery)
        {
            Percent = null;
            IsCharging = false;
            return;
        }
        var wasCharging = IsCharging;
        Percent = (int)Math.Round(status.BatteryLifePercent * 100);
        IsCharging = status.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        OnPropertyChanged(nameof(IsLow));
        if (IsCharging && !wasCharging) PluggedIn?.Invoke();
    }
}

/// <summary>
/// Measures how loud the PC's sound output is, so the edge glow can pulse with the music.
/// Uses WASAPI loopback: audio is only measured, never recorded or stored. No permission needed.
/// </summary>
public sealed class AudioLevelMonitor
{
    /// <summary>Loudness from 0 (silent) to 1, smoothed. Read per frame by the glow.</summary>
    public double Level { get; private set; }
    /// <summary>When the last beat was detected.</summary>
    public DateTime LastBeat { get; private set; }
    public bool IsRunning => _capture is not null;
    public string? Error { get; private set; }

    private readonly HashSet<string> _users = new();
    private WasapiLoopbackCapture? _capture;
    private double _average;
    private double _raw;
    private DateTime _lastReport;

    /// <summary>Turns metering on while at least one feature needs it.</summary>
    public void Use(string user, bool needed)
    {
        if (needed) _users.Add(user); else _users.Remove(user);
        if (_users.Count == 0) Stop(); else Start();
    }

    /// <summary>Called ~60 times a second from the UI thread to smooth the level.</summary>
    public void Update()
    {
        var value = _raw;
        // Rise fast, fall slowly, so beats read as pulses.
        Level = value > Level ? value : Level * 0.82 + value * 0.18;
    }

    private void Start()
    {
        if (_capture is not null) return;
        try
        {
            var capture = new WasapiLoopbackCapture();
            capture.DataAvailable += OnData;
            capture.RecordingStopped += (_, _) => _raw = 0;
            capture.StartRecording();
            _capture = capture;
            Error = null;
        }
        catch (Exception e)
        {
            Error = e.Message;
        }
    }

    private void Stop()
    {
        var capture = _capture;
        _capture = null;
        _raw = 0;
        Level = 0;
        if (capture is null) return;
        try
        {
            capture.StopRecording();
            capture.Dispose();
        }
        catch (Exception)
        {
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (_capture is null || e.BytesRecorded == 0) return;
        var now = DateTime.UtcNow;
        if ((now - _lastReport).TotalSeconds < 1.0 / 30) return;
        _lastReport = now;
        var format = _capture.WaveFormat;
        double sum = 0;
        var count = 0;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat || format.BitsPerSample == 32)
        {
            var samples = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
            foreach (var s in samples) { sum += s * s; count++; }
        }
        else if (format.BitsPerSample == 16)
        {
            var samples = MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, e.BytesRecorded));
            foreach (var s in samples) { var f = s / 32768.0; sum += f * f; count++; }
        }
        if (count == 0) return;
        var value = AudioMath.Normalized(Math.Sqrt(sum / count));
        _raw = value;
        _average = _average * 0.95 + value * 0.05;
        if (AudioMath.IsBeat(value, _average, (now - LastBeat).TotalSeconds)) LastBeat = now;
    }
}

/// <summary>Starts NotchIsland when you sign in, through the per-user Run key.</summary>
public static class LaunchAtLogin
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NotchIsland";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>Keeps the Anthropic API key encrypted for the current Windows user (DPAPI).</summary>
public static class ApiKeyStore
{
    private static string FilePath => Path.Combine(App.DataFolder, "anthropic-key.bin");

    public static bool HasKey => File.Exists(FilePath);

    public static string? Load()
    {
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Save(string key)
    {
        Directory.CreateDirectory(App.DataFolder);
        File.WriteAllBytes(FilePath, ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
    }

    public static void Delete()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }
}
