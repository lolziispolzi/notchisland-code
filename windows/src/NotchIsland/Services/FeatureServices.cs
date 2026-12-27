using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Speech.Recognition;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NAudio.CoreAudioApi;
using NotchIsland.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Security.Credentials.UI;

namespace NotchIsland.Services;

// MARK: - Messages

/// <summary>
/// A hidden message-only window for things Windows reports by window message: clipboard
/// changes and the dictation hotkey.
/// </summary>
public sealed class MessageWindow : IDisposable
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int WM_HOTKEY = 0x0312;

    private readonly HwndSource _source;
    public IntPtr Handle => _source.Handle;
    public event Action<int, IntPtr>? Message;

    public MessageWindow()
    {
        _source = new HwndSource(new HwndSourceParameters("NotchIsland.Messages") { ParentWindow = new IntPtr(-3) });
        _source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg is WM_CLIPBOARDUPDATE or WM_HOTKEY) Message?.Invoke(msg, wParam);
            return IntPtr.Zero;
        });
    }

    public void Dispose() => _source.Dispose();
}

// MARK: - Timer

/// <summary>Timer, stopwatch and focus sessions. The view model's clock drives <see cref="Tick"/>.</summary>
public sealed partial class TimerService : ObservableObject
{
    [ObservableProperty] private TimerState _state = new();
    private readonly AppSettings _settings;
    /// <summary>Called with "Time's up" and similar when a countdown ends.</summary>
    public Action<string>? Finished { get; set; }

    public TimerService(AppSettings settings)
    {
        _settings = settings;
        _state = new TimerState().WithMinutes(settings.TimerMinutes);
    }

    public void Tick(DateTime now)
    {
        var (next, message) = State.Tick(now, _settings.FocusMinutes, _settings.BreakMinutes);
        if (message is null) return;
        State = next;
        System.Media.SystemSounds.Asterisk.Play();
        Finished?.Invoke(message);
    }

    public void StartPause()
    {
        var now = DateTime.Now;
        State = State.Running ? State.Pause(now) : State.Start(now);
    }

    public void Reset() => State = State.Mode == TimerMode.Focus
        ? new TimerState().WithMode(TimerMode.Focus, _settings.TimerMinutes, _settings.FocusMinutes) with { Sessions = State.Sessions }
        : State.Reset();

    public void SetMode(TimerMode mode)
    {
        if (mode == State.Mode) return;
        State = State.WithMode(mode, _settings.TimerMinutes, _settings.FocusMinutes);
    }

    public void AddMinutes(int delta)
    {
        if (!State.IsIdle || State.Mode != TimerMode.Timer) return;
        var minutes = Math.Clamp((int)(State.Duration / 60) + delta, 1, 600);
        _settings.TimerMinutes = minutes;
        State = State.WithMinutes(minutes);
    }
}

// MARK: - Clipboard

/// <summary>Remembers the last 25 things you copied, in memory only.</summary>
public sealed partial class ClipboardService : ObservableObject
{
    public ClipboardHistory History { get; } = new();
    [ObservableProperty] private int _version;

    private readonly AppSettings _settings;
    private readonly MessageWindow _messages;
    private bool _listening;
    /// <summary>Set while we put something back on the clipboard, so it isn't added twice.</summary>
    private bool _restoring;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);

    public ClipboardService(AppSettings settings, MessageWindow messages)
    {
        _settings = settings;
        _messages = messages;
        messages.Message += (msg, _) =>
        {
            if (msg == MessageWindow.WM_CLIPBOARDUPDATE) Capture();
        };
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.ClipboardHistory) or nameof(AppSettings.HiddenWidgets)) Update();
        };
        Update();
    }

    private void Update()
    {
        var wanted = _settings.ClipboardHistory && _settings.IsVisible(WidgetKind.Clipboard);
        if (wanted == _listening) return;
        _listening = wanted;
        if (wanted) AddClipboardFormatListener(_messages.Handle);
        else
        {
            RemoveClipboardFormatListener(_messages.Handle);
            History.Clear();
            Version++;
        }
    }

    private void Capture()
    {
        if (_restoring) return;
        try
        {
            // Password managers mark secrets so clipboard history skips them; so do we.
            foreach (var name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore", "CanIncludeInClipboardHistory" })
            {
                var format = RegisterClipboardFormat(name);
                if (format != 0 && IsClipboardFormatAvailable(format) && name != "CanIncludeInClipboardHistory") return;
            }
            string? text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            byte[]? png = null;
            if (text is null && Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                png = stream.ToArray();
            }
            if (History.Add(text, png, DateTime.Now)) Version++;
        }
        catch (Exception)
        {
            // Another app has the clipboard open; skip this copy.
        }
    }

    public void Restore(ClipboardEntry entry)
    {
        _restoring = true;
        try
        {
            if (entry.Text is { } text) Clipboard.SetText(text);
            else if (entry.ImagePng is { } png)
            {
                var decoder = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Clipboard.SetImage(decoder.Frames[0]);
            }
            // Move it to the top.
            History.Remove(entry.Id);
            History.Add(entry.Text, entry.ImagePng, DateTime.Now);
            Version++;
        }
        catch (Exception)
        {
        }
        finally
        {
            Application.Current.Dispatcher.InvokeAsync(() => _restoring = false, DispatcherPriority.Background);
        }
    }

    public void Remove(ClipboardEntry entry)
    {
        History.Remove(entry.Id);
        Version++;
    }

    public void Clear()
    {
        History.Clear();
        Version++;
    }
}

// MARK: - System monitor

/// <summary>CPU, memory, network and disk, sampled once a second while the System widget is showing.</summary>
public sealed partial class SystemMonitorService : ObservableObject
{
    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _memoryUsed;
    [ObservableProperty] private double _memoryTotal;
    [ObservableProperty] private double _download;
    [ObservableProperty] private double _upload;
    [ObservableProperty] private double _diskFree;
    [ObservableProperty] private double _diskTotal;
    [ObservableProperty] private string _diskName = "C:";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private (ulong Idle, ulong Total)? _lastCpu;
    private (long Received, long Sent, DateTime At)? _lastNet;

    public double MemoryFraction => MemoryTotal > 0 ? MemoryUsed / MemoryTotal : 0;
    public double DiskFraction => DiskTotal > 0 ? 1 - DiskFree / DiskTotal : 0;
    public string CpuLabel => $"{Cpu * 100:0}%";
    public string MemoryLabel => $"{SystemFormat.Size(MemoryUsed)} of {SystemFormat.Size(MemoryTotal)}";
    public string DiskLabel => $"{SystemFormat.Size(DiskFree)} free of {SystemFormat.Size(DiskTotal)}";
    public string DownloadLabel => SystemFormat.Rate(Download);
    public string UploadLabel => SystemFormat.Rate(Upload);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    public SystemMonitorService() => _timer.Tick += (_, _) => Sample();

    public void SetActive(bool active)
    {
        if (active == _timer.IsEnabled) return;
        if (active)
        {
            _lastCpu = null;
            _lastNet = null;
            Sample();
            _timer.Start();
        }
        else _timer.Stop();
    }

    private void Sample()
    {
        try
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var sample = ((ulong)idle, (ulong)(kernel + user));
                if (_lastCpu is { } last) Cpu = SystemFormat.CpuUsage(last.Idle, last.Total, sample.Item1, sample.Item2);
                _lastCpu = sample;
            }
            var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref memory))
            {
                MemoryTotal = memory.ullTotalPhys;
                MemoryUsed = memory.ullTotalPhys - memory.ullAvailPhys;
            }
            long received = 0, sent = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
            var now = DateTime.Now;
            if (_lastNet is { } net && (now - net.At).TotalSeconds > 0.2)
            {
                var seconds = (now - net.At).TotalSeconds;
                Download = Math.Max(0, received - net.Received) / seconds;
                Upload = Math.Max(0, sent - net.Sent) / seconds;
            }
            _lastNet = (received, sent, now);
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            DiskName = drive.Name.TrimEnd('\\');
            DiskFree = drive.AvailableFreeSpace;
            DiskTotal = drive.TotalSize;
        }
        catch (Exception)
        {
        }
        OnPropertyChanged(nameof(MemoryFraction));
        OnPropertyChanged(nameof(DiskFraction));
        OnPropertyChanged(nameof(CpuLabel));
        OnPropertyChanged(nameof(MemoryLabel));
        OnPropertyChanged(nameof(DiskLabel));
        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(UploadLabel));
    }
}

// MARK: - Volume and brightness

/// <summary>Reports volume and screen brightness changes, for the island's HUD.</summary>
public sealed class HudService : IDisposable
{
    /// <summary>Called on the UI thread with (glyph, level 0…1).</summary>
    public Action<string, double>? Changed { get; set; }

    private readonly Dispatcher _dispatcher;
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private ManagementEventWatcher? _brightness;
    private (float Level, bool Muted)? _lastVolume;
    private DateTime _startedAt = DateTime.Now;

    public HudService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public void SetEnabled(bool enabled)
    {
        Stop();
        if (!enabled) return;
        _startedAt = DateTime.Now;
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _device.AudioEndpointVolume.OnVolumeNotification += OnVolume;
        }
        catch (Exception)
        {
            _device = null;
        }
        try
        {
            // Laptop screens report brightness changes through WMI. Desktop monitors don't.
            _brightness = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            _brightness.EventArrived += (_, e) =>
            {
                if (e.NewEvent["Brightness"] is byte level) Report(Core.Glyphs.Brightness, level / 100.0);
            };
            _brightness.Start();
        }
        catch (Exception)
        {
            _brightness?.Dispose();
            _brightness = null;
        }
    }

    private void OnVolume(AudioVolumeNotificationData data)
    {
        var value = (data.MasterVolume, data.Muted);
        if (_lastVolume == value) return;
        _lastVolume = value;
        Report(data.Muted ? "\uE74F" : Core.Glyphs.Volume, data.Muted ? 0 : data.MasterVolume);
    }

    private void Report(string glyph, double level)
    {
        // Ignore the burst of notifications some drivers send right after we subscribe.
        if (DateTime.Now - _startedAt < TimeSpan.FromSeconds(1)) return;
        _dispatcher.InvokeAsync(() => Changed?.Invoke(glyph, Math.Clamp(level, 0, 1)));
    }

    private void Stop()
    {
        if (_device is not null)
        {
            try { _device.AudioEndpointVolume.OnVolumeNotification -= OnVolume; } catch (Exception) { }
            _device.Dispose();
            _device = null;
        }
        _enumerator?.Dispose();
        _enumerator = null;
        try { _brightness?.Stop(); } catch (Exception) { }
        _brightness?.Dispose();
        _brightness = null;
    }

    public void Dispose() => Stop();
}

// MARK: - Dictation

/// <summary>
/// Types what you say into the app you're using, with Windows' built-in speech recognition.
/// Ctrl+Shift+Space starts and stops it from anywhere.
/// </summary>
public sealed partial class DictationService : ObservableObject, IDisposable
{
    [ObservableProperty] private bool _isListening;
    [ObservableProperty] private string _lastText = "";
    [ObservableProperty] private string? _error;

    private const int HotkeyId = 0x4E49; // "NI"
    private const uint MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000, VK_SPACE = 0x20;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    private readonly AppSettings _settings;
    private readonly MessageWindow _messages;
    private SpeechRecognitionEngine? _engine;
    private bool _hotkey;

    public DictationService(AppSettings settings, MessageWindow messages)
    {
        _settings = settings;
        _messages = messages;
        messages.Message += (msg, wParam) =>
        {
            if (msg == MessageWindow.WM_HOTKEY && wParam.ToInt32() == HotkeyId) Toggle();
        };
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.DictationHotkey) or nameof(AppSettings.HiddenWidgets)) UpdateHotkey();
        };
        UpdateHotkey();
    }

    private void UpdateHotkey()
    {
        var wanted = _settings.DictationHotkey && _settings.IsVisible(WidgetKind.Dictation);
        if (wanted == _hotkey) return;
        _hotkey = wanted;
        if (wanted)
        {
            if (!RegisterHotKey(_messages.Handle, HotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_SPACE))
            {
                _hotkey = false;
                Error = "Ctrl+Shift+Space is used by another app.";
            }
        }
        else
        {
            UnregisterHotKey(_messages.Handle, HotkeyId);
            Stop();
        }
    }

    public void Toggle()
    {
        if (IsListening) Stop(); else Start();
    }

    public void Start()
    {
        if (IsListening) return;
        Error = null;
        try
        {
            _engine ??= CreateEngine();
            _engine.SetInputToDefaultAudioDevice();
            _engine.RecognizeAsync(RecognizeMode.Multiple);
            IsListening = true;
            LastText = "";
        }
        catch (Exception e)
        {
            _engine?.Dispose();
            _engine = null;
            Error = e is InvalidOperationException
                ? "No microphone found, or speech recognition isn't installed for your language."
                : "Couldn't start dictation: " + e.Message;
        }
    }

    public void Stop()
    {
        if (!IsListening) return;
        IsListening = false;
        try { _engine?.RecognizeAsyncCancel(); } catch (Exception) { }
    }

    private SpeechRecognitionEngine CreateEngine()
    {
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        var info = installed.FirstOrDefault(r => r.Culture.Equals(culture))
                   ?? installed.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName)
                   ?? installed.FirstOrDefault()
                   ?? throw new InvalidOperationException("No recognizer.");
        var engine = new SpeechRecognitionEngine(info);
        engine.LoadGrammar(new DictationGrammar());
        engine.SpeechRecognized += (_, e) =>
        {
            if (e.Result.Confidence < 0.3 || string.IsNullOrWhiteSpace(e.Result.Text)) return;
            var text = e.Result.Text.Trim() + " ";
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (!IsListening) return;
                LastText = text.Trim();
                KeyboardTyper.Type(text);
            });
        };
        return engine;
    }

    public void Dispose()
    {
        if (_hotkey) UnregisterHotKey(_messages.Handle, HotkeyId);
        _engine?.Dispose();
    }
}

/// <summary>Types text into whichever app has the keyboard, as if it were typed.</summary>
public static class KeyboardTyper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    public static void Type(string text)
    {
        var inputs = new List<INPUT>();
        foreach (var c in text)
        {
            foreach (var flags in new[] { KEYEVENTF_UNICODE, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP })
            {
                inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = flags } } });
            }
        }
        if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }
}

// MARK: - Lock

/// <summary>Asks for Windows Hello (face, fingerprint or PIN) before showing a locked widget.</summary>
public static class HelloLock
{
    public static async Task<bool> IsAvailableAsync()
    {
        try
        {
            return await UserConsentVerifier.CheckAvailabilityAsync() == UserConsentVerifierAvailability.Available;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Null on success, otherwise why it failed.</summary>
    public static async Task<string?> VerifyAsync(IntPtr window, string reason)
    {
        try
        {
            if (!await IsAvailableAsync())
                return "Set up Windows Hello or a PIN in Settings › Accounts › Sign-in options first.";
            UserConsentVerificationResult result;
            try
            {
                // Desktop apps tie the prompt to their window, so it appears in front.
                result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(window, reason);
            }
            catch (Exception)
            {
                result = await UserConsentVerifier.RequestVerificationAsync(reason);
            }
            return result switch
            {
                UserConsentVerificationResult.Verified => null,
                UserConsentVerificationResult.Canceled => "",
                UserConsentVerificationResult.RetriesExhausted => "Too many tries. Try again later.",
                _ => "Windows Hello couldn't verify you.",
            };
        }
        catch (Exception e)
        {
            return "Windows Hello isn't available: " + e.Message;
        }
    }
}

// MARK: - Mirror

/// <summary>
/// Shows the front camera, mirrored, to check how you look before a call. The camera is on
/// only while the Mirror tab shows. Starts and stops one at a time, so quickly switching tabs
/// never opens the camera twice, and recovers when the camera stops (sleep, another app).
/// </summary>
public sealed partial class MirrorService : ObservableObject
{
    [ObservableProperty] private ImageSource? _frame;
    [ObservableProperty] private string? _error;

    /// <summary>The Mirror tab is showing and wants the camera.</summary>
    public bool Wanted { get; private set; }

    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private WriteableBitmap? _bitmap;
    private readonly Dispatcher _dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _busy;
    private DateTime _lastFrame;
    private readonly DispatcherTimer _watchdog = new() { Interval = TimeSpan.FromSeconds(3) };

    public MirrorService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        // No frames for a while: the camera stalled. Start it again.
        _watchdog.Tick += async (_, _) =>
        {
            if (Wanted && _capture is not null && DateTime.Now - _lastFrame > TimeSpan.FromSeconds(4)) await RestartAsync();
        };
    }

    public async void SetActive(bool active)
    {
        if (active == Wanted) return;
        Wanted = active;
        if (active) Error = null;
        await ReconcileAsync();
    }

    /// <summary>Brings the camera to the wanted state, one change at a time.</summary>
    private async Task ReconcileAsync()
    {
        await _gate.WaitAsync();
        try
        {
            while (true)
            {
                if (Wanted && _capture is null)
                {
                    if (!await StartCoreAsync()) break;
                }
                else if (!Wanted && _capture is not null)
                {
                    await StopCoreAsync();
                }
                else break;
            }
        }
        finally
        {
            _gate.Release();
        }
        _watchdog.IsEnabled = Wanted && _capture is not null;
    }

    private async Task RestartAsync()
    {
        await _gate.WaitAsync();
        try { await StopCoreAsync(); }
        finally { _gate.Release(); }
        await ReconcileAsync();
    }

    private async Task<bool> StartCoreAsync()
    {
        try
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            var group = groups.FirstOrDefault(g => g.SourceInfos.Any(s => s.SourceKind == MediaFrameSourceKind.Color
                                                                       && s.DeviceInformation?.EnclosureLocation?.Panel == Windows.Devices.Enumeration.Panel.Front))
                        ?? groups.FirstOrDefault(g => g.SourceInfos.Any(s => s.SourceKind == MediaFrameSourceKind.Color));
            if (group is null)
            {
                Error = "No camera found.";
                return false;
            }
            // Take the camera if it's free; if a call app already has it, share its picture.
            var capture = await OpenAsync(group, MediaCaptureSharingMode.ExclusiveControl)
                          ?? await OpenAsync(group, MediaCaptureSharingMode.SharedReadOnly)
                          ?? throw new InvalidOperationException("The camera is in use by another app.");
            capture.Failed += (_, _) => _dispatcher.InvokeAsync(async () =>
            {
                if (_capture == capture && Wanted) await RestartAsync();
            });
            var source = capture.FrameSources.Values.First(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            var reader = await capture.CreateFrameReaderAsync(source, global::Windows.Media.MediaProperties.MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrame;
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= OnFrame;
                reader.Dispose();
                capture.Dispose();
                Error = status == MediaFrameReaderStartStatus.ExclusiveControlNotAvailable
                    ? "The camera is in use by another app."
                    : "Couldn't start the camera.";
                return false;
            }
            _capture = capture;
            _reader = reader;
            _lastFrame = DateTime.Now;
            Error = null;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            Error = "Camera access is off. Turn on “Let desktop apps access your camera” in Windows Settings › Privacy › Camera.";
        }
        catch (Exception e)
        {
            Error = "Couldn't open the camera: " + e.Message;
        }
        return false;
    }

    private static async Task<MediaCapture?> OpenAsync(MediaFrameSourceGroup group, MediaCaptureSharingMode mode)
    {
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = mode,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            });
            return capture;
        }
        catch (UnauthorizedAccessException)
        {
            capture.Dispose();
            throw;
        }
        catch (Exception)
        {
            capture.Dispose();
            return null;
        }
    }

    private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        // Skip frames while the last one is still being drawn.
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            using var reference = sender.TryAcquireLatestFrame();
            var software = reference?.VideoMediaFrame?.SoftwareBitmap;
            if (software is null)
            {
                _busy = 0;
                return;
            }
            using var bgra = software.BitmapPixelFormat == BitmapPixelFormat.Bgra8 && software.BitmapAlphaMode == BitmapAlphaMode.Premultiplied
                ? SoftwareBitmap.Copy(software)
                : SoftwareBitmap.Convert(software, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var width = bgra.PixelWidth;
            var height = bgra.PixelHeight;
            var buffer = new global::Windows.Storage.Streams.Buffer((uint)(width * height * 4));
            bgra.CopyToBuffer(buffer);
            var pixels = buffer.ToArray();
            _dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (_reader != sender) return;
                    _lastFrame = DateTime.Now;
                    if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
                    {
                        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                        Frame = _bitmap;
                    }
                    _bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
                }
                finally
                {
                    _busy = 0;
                }
            });
        }
        catch (Exception)
        {
            _busy = 0;
        }
    }

    private async Task StopCoreAsync()
    {
        var reader = _reader;
        var capture = _capture;
        _reader = null;
        _capture = null;
        _watchdog.Stop();
        try
        {
            if (reader is not null)
            {
                reader.FrameArrived -= OnFrame;
                await reader.StopAsync();
                reader.Dispose();
            }
        }
        catch (Exception)
        {
        }
        try { capture?.Dispose(); } catch (Exception) { }
        Frame = null;
        _bitmap = null;
        _busy = 0;
    }
}
