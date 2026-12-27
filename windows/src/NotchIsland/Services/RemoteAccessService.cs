using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Management;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using NotchIsland.Core;
using QRCoder;

namespace NotchIsland.Services;

/// <summary>
/// Remote Access: paired phones see and control this PC, use it as a remote and move files,
/// from anywhere, through the relay on Cloudflare. Everything is encrypted end to end with a
/// key made when the phone was paired. See remote/PROTOCOL.md.
/// </summary>
public sealed partial class RemoteAccessService : ObservableObject
{
    [ObservableProperty] private string _status = "Off";
    [ObservableProperty] private bool _online;
    /// <summary>The phone using this PC now, if any.</summary>
    [ObservableProperty] private string? _connectedPhone;
    [ObservableProperty] private IReadOnlyList<PairedPhone> _phones = Array.Empty<PairedPhone>();
    /// <summary>QR code for pairing a phone, while one is being paired.</summary>
    [ObservableProperty] private BitmapSource? _pairingCode;
    [ObservableProperty] private string? _pairingLink;

    /// <summary>Shows a notification from the tray icon: (title, text).</summary>
    public Action<string, string> Notify { get; set; } = (_, _) => { };

    private readonly AppSettings _settings;
    private readonly string _phonesFile = Path.Combine(App.DataFolder, "remote-phones.bin");
    private readonly List<(byte[] Secret, DateTime Expires)> _pending = new();
    private readonly Dictionary<string, Peer> _peers = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _run;
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>One connected phone.</summary>
    private sealed class Peer
    {
        public required PairedPhone Phone;
        public required byte[] Key;
        public required byte[] PhoneId;
        public RemoteSession Session = new();
        public bool ScreenOn;
        public int MaxWidth = 1600;
        public long Quality = 60;
        public bool AwaitingAck;
        public DateTime LastFrame;
        public DateTime LastSeen = DateTime.Now;
        public readonly Dictionary<uint, Download> Downloads = new();
        public readonly Dictionary<uint, Upload> Uploads = new();
    }

    private sealed class Download
    {
        public required FileStream Stream;
        public long Sent;
        public long Acked;
    }

    private sealed class Upload
    {
        public required FileStream Stream;
        public required string Path;
        public long Received;
    }

    public RemoteAccessService(AppSettings settings)
    {
        _settings = settings;
        Phones = LoadPhones();
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.RemoteAccess)) Restart();
        };
    }

    public void Start() => Restart();

    private void Restart()
    {
        _run?.Cancel();
        _run = null;
        Online = false;
        ConnectedPhone = null;
        if (!_settings.RemoteAccess)
        {
            Status = "Off";
            return;
        }
        if (_settings.RemoteLaptopId.Length == 0) _settings.RemoteLaptopId = RemoteProtocol.B64Url(RandomNumberGenerator.GetBytes(16));
        var run = _run = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(run.Token));
    }

    // MARK: - Pairing

    /// <summary>Makes a QR code a phone can scan to pair. It works once, for ten minutes.</summary>
    public void StartPairing()
    {
        if (!_settings.RemoteAccess) _settings.RemoteAccess = true;
        var secret = RandomNumberGenerator.GetBytes(32);
        lock (_pending)
        {
            _pending.RemoveAll(p => p.Expires < DateTime.Now);
            _pending.Add((secret, DateTime.Now + RemoteProtocol.PairingLifetime));
        }
        var link = RemoteProtocol.PairingLink(RemoteProtocol.Relay, _settings.RemoteLaptopId, secret, Environment.MachineName);
        PairingLink = link;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(png);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        PairingCode = image;
    }

    public void CancelPairing()
    {
        PairingCode = null;
        PairingLink = null;
    }

    public void RemovePhone(PairedPhone phone)
    {
        SavePhones(Phones.Where(p => p.PhoneId != phone.PhoneId).ToList());
        lock (_peers) _peers.Remove(phone.PhoneId);
        if (ConnectedPhone == phone.Name) ConnectedPhone = null;
    }

    /// <summary>Ends the current phone sessions. Paired phones can connect again.</summary>
    public void Disconnect()
    {
        lock (_peers)
        {
            foreach (var peer in _peers.Values) CloseTransfers(peer);
            _peers.Clear();
        }
        Application.Current?.Dispatcher.InvokeAsync(() => ConnectedPhone = null);
    }

    /// <summary>Phones ping every 15 seconds; one that's gone quiet has closed the page.</summary>
    private void DropQuietPhones()
    {
        lock (_peers)
        {
            var quiet = _peers.Where(p => DateTime.Now - p.Value.LastSeen > TimeSpan.FromSeconds(45)).ToList();
            if (quiet.Count == 0) return;
            foreach (var (id, peer) in quiet)
            {
                CloseTransfers(peer);
                _peers.Remove(id);
            }
            var still = _peers.Values.FirstOrDefault()?.Phone.Name;
            Application.Current?.Dispatcher.InvokeAsync(() => ConnectedPhone = still);
        }
    }

    private List<PairedPhone> LoadPhones()
    {
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(_phonesFile), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<List<PairedPhone>>(bytes) ?? new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    /// <summary>Pairing secrets are encrypted for this Windows account (DPAPI).</summary>
    private void SavePhones(List<PairedPhone> phones)
    {
        Directory.CreateDirectory(App.DataFolder);
        File.WriteAllBytes(_phonesFile, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(phones), null, DataProtectionScope.CurrentUser));
        Application.Current.Dispatcher.InvokeAsync(() => Phones = phones);
    }

    // MARK: - Relay

    private async Task RunAsync(CancellationToken token)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!token.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            try
            {
                SetStatus("Connecting…", false);
                await socket.ConnectAsync(new Uri(RemoteProtocol.RoomUrl(RemoteProtocol.Relay, _settings.RemoteLaptopId)), token);
                _socket = socket;
                SetStatus("On: your paired phones can connect", true);
                delay = TimeSpan.FromSeconds(1);
                using var screen = new PeriodicTimer(TimeSpan.FromMilliseconds(66));
                var frames = Task.Run(() => FrameLoop(screen, token), token);
                await ReceiveLoop(socket, token);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                break;
            }
            _socket = null;
            Disconnect();
            if (token.IsCancellationRequested) break;
            SetStatus("Can't reach the relay. Trying again…", false);
            await Task.Delay(delay, token).ContinueWith(_ => { });
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    private void SetStatus(string text, bool online) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Status = text;
            Online = online;
        });

    private async Task ReceiveLoop(ClientWebSocket socket, CancellationToken token)
    {
        var buffer = new byte[1 << 20];
        while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, token);
                if (result.MessageType == WebSocketMessageType.Close) return;
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            if (result.MessageType != WebSocketMessageType.Binary) continue;
            try
            {
                await HandleAsync(message.ToArray());
            }
            catch (Exception e)
            {
                App.LogError(e);
            }
        }
    }

    private async Task SendAsync(Peer peer, byte type, ReadOnlyMemory<byte> payload)
    {
        if (_socket is not { State: WebSocketState.Open } socket) return;
        var message = RemoteProtocol.Seal(peer.Key, peer.PhoneId, RemoteProtocol.ToPhone, type, peer.Session.Token, peer.Session.NextSeq(), payload.Span);
        await _sendLock.WaitAsync();
        try
        {
            await socket.SendAsync(message, WebSocketMessageType.Binary, true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private Task SendJson(Peer peer, object value) => SendAsync(peer, RemoteProtocol.TypeJson, RemoteProtocol.JsonPayload(value));

    private async Task HandleAsync(byte[] data)
    {
        if (data.Length < 16) return;
        var phoneId = RemoteProtocol.B64Url(data.AsSpan(0, 16));
        Peer? peer;
        lock (_peers) _peers.TryGetValue(phoneId, out peer);
        RemoteMessage? message = null;
        if (peer is not null) message = RemoteProtocol.Open(peer.Key, data, RemoteProtocol.ToLaptop);

        if (message is null)
        {
            // A paired phone starting a new session, or a new phone using a pairing code.
            var phone = Phones.FirstOrDefault(p => p.PhoneId == phoneId);
            if (phone is not null)
            {
                var key = RemoteProtocol.Key(RemoteProtocol.FromB64Url(phone.Secret));
                message = RemoteProtocol.Open(key, data, RemoteProtocol.ToLaptop);
                if (message is not null) peer = NewPeer(phone, key, data[..16]);
            }
            else
            {
                (byte[] Secret, DateTime Expires)[] pending;
                lock (_pending) pending = _pending.Where(p => p.Expires > DateTime.Now).ToArray();
                foreach (var (secret, _) in pending)
                {
                    var key = RemoteProtocol.Key(secret);
                    message = RemoteProtocol.Open(key, data, RemoteProtocol.ToLaptop);
                    if (message is null) continue;
                    if (message.Type != RemoteProtocol.TypeJson || message.Json.GetProperty("t").GetString() != "hello") return;
                    lock (_pending) _pending.RemoveAll(p => p.Secret == secret);
                    var name = message.Json.TryGetProperty("name", out var n) ? n.GetString() ?? "Phone" : "Phone";
                    phone = new PairedPhone(phoneId, RemoteProtocol.B64Url(secret), name, DateTime.Now);
                    SavePhones(Phones.Append(phone).ToList());
                    Application.Current.Dispatcher.Invoke(CancelPairing);
                    Notify("Phone paired", $"{name} can now use this PC with NotchIsland Remote Access.");
                    peer = NewPeer(phone, key, data[..16]);
                    break;
                }
            }
            if (message is null || peer is null) return;
        }

        if (peer is null) return;
        if (message.Type == RemoteProtocol.TypeJson && message.Json.GetProperty("t").GetString() == "hello")
        {
            // A new session: earlier messages can no longer be replayed into it.
            CloseTransfers(peer);
            peer.Session = new RemoteSession();
            peer.LastSeen = DateTime.Now;
            lock (_peers) _peers[phoneId] = peer;
            var screen = PrimaryBounds();
            await SendJson(peer, new { t = "welcome", name = Environment.MachineName, os = "windows", width = screen.Width, height = screen.Height });
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (ConnectedPhone != peer.Phone.Name) Notify("Phone connected", $"{peer.Phone.Name} is using this PC.");
                ConnectedPhone = peer.Phone.Name;
            });
            return;
        }
        if (!peer.Session.Accept(message)) return;
        peer.LastSeen = DateTime.Now;
        switch (message.Type)
        {
            case RemoteProtocol.TypeJson:
                await HandleJson(peer, message.Json);
                break;
            case RemoteProtocol.TypeChunk:
                await HandleChunk(peer, RemoteProtocol.ParseChunk(message.Payload));
                break;
        }
    }

    private static Peer NewPeer(PairedPhone phone, byte[] key, byte[] phoneId) => new() { Phone = phone, Key = key, PhoneId = phoneId };

    private async Task HandleJson(Peer peer, JsonElement m)
    {
        string? Text(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double? Number(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        switch (Text("t"))
        {
            case "screen":
                peer.ScreenOn = m.TryGetProperty("on", out var on) && on.GetBoolean();
                peer.MaxWidth = (int)Math.Clamp(Number("maxWidth") ?? 1600, 320, 3840);
                peer.Quality = (long)Math.Clamp((Number("quality") ?? 0.6) * 100, 20, 90);
                peer.AwaitingAck = false;
                break;
            case "ack":
                peer.AwaitingAck = false;
                break;
            case "pointer":
                Input.Pointer(Text("a") ?? "", Number("x"), Number("y"), Number("dx") ?? 0, Number("dy") ?? 0, PrimaryBounds());
                break;
            case "key":
                if (Text("text") is { } text) KeyboardTyper.Type(text);
                else if (Text("key") is { } key)
                {
                    var mods = m.TryGetProperty("mods", out var list) && list.ValueKind == JsonValueKind.Array
                        ? list.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : Array.Empty<string>();
                    Input.Key(key, mods);
                }
                break;
            case "media":
                Input.Media(Text("a") ?? "");
                break;
            case "slide":
                Input.Key(Text("a") == "previous" ? "pageup" : "pagedown", Array.Empty<string>());
                break;
            case "system":
                await SystemAction(peer, Text("a") ?? "");
                break;
            case "ls":
                await ListFolder(peer, Text("path") ?? "");
                break;
            case "get":
                await StartDownload(peer, (uint)(Number("id") ?? 0), Text("path") ?? "");
                break;
            case "fack":
                if (peer.Downloads.TryGetValue((uint)(Number("id") ?? 0), out var download))
                {
                    download.Acked = (long)(Number("offset") ?? 0);
                    await PumpDownload(peer, (uint)(Number("id") ?? 0), download);
                }
                break;
            case "put":
                StartUpload(peer, (uint)(Number("id") ?? 0), Text("name") ?? "file");
                break;
            case "done":
                await FinishUpload(peer, (uint)(Number("id") ?? 0));
                break;
            case "bye":
                CloseTransfers(peer);
                lock (_peers) _peers.Remove(RemoteProtocol.B64Url(peer.PhoneId));
                Application.Current.Dispatcher.Invoke(() =>
                {
                    lock (_peers) ConnectedPhone = _peers.Values.FirstOrDefault()?.Phone.Name;
                });
                break;
        }
    }

    // MARK: - Screen

    private static Rectangle PrimaryBounds() => System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

    /// <summary>Sends a new picture of the screen once the phone has shown the last one, up to 15 a second.</summary>
    private async Task FrameLoop(PeriodicTimer timer, CancellationToken token)
    {
        var lastCheck = DateTime.Now;
        while (await timer.WaitForNextTickAsync(token))
        {
            if (DateTime.Now - lastCheck > TimeSpan.FromSeconds(5))
            {
                lastCheck = DateTime.Now;
                DropQuietPhones();
            }
            Peer[] watching;
            lock (_peers) watching = _peers.Values.Where(p => p.ScreenOn).ToArray();
            if (watching.Length == 0) continue;
            foreach (var peer in watching)
            {
                // A lost acknowledgement must not freeze the picture.
                if (peer.AwaitingAck && DateTime.Now - peer.LastFrame < TimeSpan.FromSeconds(3)) continue;
                try
                {
                    var jpeg = CaptureScreen(peer.MaxWidth, peer.Quality);
                    peer.AwaitingAck = true;
                    peer.LastFrame = DateTime.Now;
                    await SendAsync(peer, RemoteProtocol.TypeFrame, jpeg);
                }
                catch (Exception)
                {
                    // The screen can't be read while Windows shows a secure screen (UAC or sign-in).
                }
            }
        }
    }

    private static byte[] CaptureScreen(int maxWidth, long quality)
    {
        var bounds = PrimaryBounds();
        using var full = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(full))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            Input.DrawCursor(g, bounds);
        }
        var scale = Math.Min(1.0, maxWidth / (double)bounds.Width);
        using var scaled = scale < 1 ? new Bitmap(full, (int)(bounds.Width * scale), (int)(bounds.Height * scale)) : (Bitmap)full.Clone();
        var encoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using var stream = new MemoryStream();
        scaled.Save(stream, encoder, options);
        // The relay takes messages up to 1 MiB: try again smaller if needed.
        if (stream.Length > 900_000 && maxWidth > 640) return CaptureScreen(maxWidth * 3 / 4, Math.Max(30, quality - 10));
        return stream.ToArray();
    }

    // MARK: - System

    private async Task SystemAction(Peer peer, string action)
    {
        switch (action)
        {
            case "lock":
                Input.LockWorkStation();
                break;
            case "sleep":
                // Let the phone hear back before the PC goes to sleep.
                await Task.Delay(500);
                Input.SetSuspendState(false, false, false);
                break;
            case "brightnessup":
            case "brightnessdown":
                if (!ChangeBrightness(action == "brightnessup" ? 10 : -10))
                    await SendJson(peer, new { t = "error", message = "This screen's brightness can't be changed from Windows (it works on laptop screens)." });
                break;
        }
    }

    private static bool ChangeBrightness(int delta)
    {
        try
        {
            var scope = new ManagementScope(@"root\WMI");
            using var current = new ManagementObjectSearcher(scope, new SelectQuery("WmiMonitorBrightness"));
            var level = current.Get().Cast<ManagementObject>().Select(o => (byte)o["CurrentBrightness"]).FirstOrDefault();
            using var methods = new ManagementObjectSearcher(scope, new SelectQuery("WmiMonitorBrightnessMethods"));
            foreach (ManagementObject method in methods.Get())
            {
                method.InvokeMethod("WmiSetBrightness", new object[] { 1, (byte)Math.Clamp(level + delta, 0, 100) });
                return true;
            }
        }
        catch (Exception)
        {
        }
        return false;
    }

    // MARK: - Files

    private async Task ListFolder(Peer peer, string path)
    {
        var folder = path.Length == 0 ? Home : path;
        if (!RemoteProtocol.IsInside(Home, folder, true) || !Directory.Exists(folder))
        {
            await SendJson(peer, new { t = "error", message = "That folder can't be opened. Remote Access only shows your home folder." });
            return;
        }
        var info = new DirectoryInfo(folder);
        var items = new List<object>();
        try
        {
            foreach (var entry in info.EnumerateFileSystemInfos().OrderBy(e => e is FileInfo).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if ((entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || entry.Name.StartsWith('.')) continue;
                items.Add(new
                {
                    name = entry.Name,
                    dir = entry is DirectoryInfo,
                    size = entry is FileInfo file ? file.Length : 0,
                    modified = new DateTimeOffset(entry.LastWriteTimeUtc).ToUnixTimeSeconds(),
                });
                if (items.Count >= 2000) break;
            }
        }
        catch (Exception)
        {
            await SendJson(peer, new { t = "error", message = "Windows didn't allow reading that folder." });
            return;
        }
        var parent = RemoteProtocol.IsInside(Home, folder, true) && !string.Equals(info.FullName.TrimEnd('\\'), Home.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? info.Parent?.FullName : null;
        await SendJson(peer, new { t = "ls", path = info.FullName, parent, items });
    }

    private async Task StartDownload(Peer peer, uint id, string path)
    {
        if (!RemoteProtocol.IsInside(Home, path, true) || !File.Exists(path))
        {
            await SendJson(peer, new { t = "error", message = "That file can't be downloaded." });
            return;
        }
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var download = new Download { Stream = stream };
            peer.Downloads[id] = download;
            await SendJson(peer, new { t = "file", id, name = Path.GetFileName(path), size = stream.Length });
            await PumpDownload(peer, id, download);
        }
        catch (Exception)
        {
            await SendJson(peer, new { t = "error", message = "That file is in use or can't be read." });
        }
    }

    /// <summary>Keeps up to four chunks on the way to the phone.</summary>
    private async Task PumpDownload(Peer peer, uint id, Download download)
    {
        var buffer = new byte[RemoteProtocol.ChunkSize];
        while (download.Sent < download.Stream.Length && download.Sent - download.Acked < RemoteProtocol.ChunkSize * 4)
        {
            var read = await download.Stream.ReadAsync(buffer);
            if (read == 0) break;
            await SendAsync(peer, RemoteProtocol.TypeChunk, RemoteProtocol.ChunkPayload(id, download.Sent, buffer.AsSpan(0, read)));
            download.Sent += read;
        }
        if (download.Acked >= download.Stream.Length)
        {
            peer.Downloads.Remove(id);
            await download.Stream.DisposeAsync();
            await SendJson(peer, new { t = "done", id });
        }
        else if (download.Sent >= download.Stream.Length && download.Stream.Length == 0)
        {
            peer.Downloads.Remove(id);
            await download.Stream.DisposeAsync();
            await SendJson(peer, new { t = "done", id });
        }
    }

    private static string DownloadsFolder => Path.Combine(Home, "Downloads");

    private void StartUpload(Peer peer, uint id, string name)
    {
        Directory.CreateDirectory(DownloadsFolder);
        var path = Path.Combine(DownloadsFolder, RemoteProtocol.UniqueName(DownloadsFolder, name) + ".part");
        peer.Uploads[id] = new Upload { Stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write), Path = path };
    }

    private async Task HandleChunk(Peer peer, (uint Id, long Offset, byte[] Data) chunk)
    {
        if (!peer.Uploads.TryGetValue(chunk.Id, out var upload) || chunk.Offset != upload.Received) return;
        await upload.Stream.WriteAsync(chunk.Data);
        upload.Received += chunk.Data.Length;
        await SendJson(peer, new { t = "fack", id = chunk.Id, offset = upload.Received });
    }

    private async Task FinishUpload(Peer peer, uint id)
    {
        if (!peer.Uploads.Remove(id, out var upload)) return;
        await upload.Stream.DisposeAsync();
        var name = RemoteProtocol.UniqueName(DownloadsFolder, Path.GetFileNameWithoutExtension(upload.Path));
        File.Move(upload.Path, Path.Combine(DownloadsFolder, name));
        await SendJson(peer, new { t = "saved", id, name });
    }

    private static void CloseTransfers(Peer peer)
    {
        foreach (var download in peer.Downloads.Values) download.Stream.Dispose();
        peer.Downloads.Clear();
        foreach (var upload in peer.Uploads.Values)
        {
            upload.Stream.Dispose();
            try { File.Delete(upload.Path); } catch (Exception) { }
        }
        peer.Uploads.Clear();
        peer.ScreenOn = false;
    }
}

/// <summary>Mouse, keyboard and media keys, as if used on this PC.</summary>
internal static class Input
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
        public int mouseData;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
    [DllImport("user32.dll")] private static extern bool DrawIcon(IntPtr hdc, int x, int y, IntPtr icon);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsDisabled);

    private const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    private const uint MOVE = 0x1, LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, WHEEL = 0x800, HWHEEL = 0x1000;
    private const uint KEYUP = 0x2, EXTENDED = 0x1;

    private static void Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static INPUT Mouse(uint flags, int data = 0) =>
        new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } } };

    private static INPUT KeyInput(ushort vk, bool up) =>
        new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = (up ? KEYUP : 0) | (IsExtended(vk) ? EXTENDED : 0) } } };

    private static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x2E or 0x5B;

    public static void Pointer(string action, double? x, double? y, double dx, double dy, Rectangle screen)
    {
        if (x is { } px && y is { } py)
        {
            SetCursorPos(screen.Left + (int)Math.Round(Math.Clamp(px, 0, 1) * (screen.Width - 1)),
                         screen.Top + (int)Math.Round(Math.Clamp(py, 0, 1) * (screen.Height - 1)));
        }
        switch (action)
        {
            case "moveby":
                if (GetCursorPos(out var p)) SetCursorPos(p.X + (int)Math.Round(dx), p.Y + (int)Math.Round(dy));
                break;
            case "down": Send(Mouse(LEFTDOWN)); break;
            case "up": Send(Mouse(LEFTUP)); break;
            case "click": Send(Mouse(LEFTDOWN), Mouse(LEFTUP)); break;
            case "double": Send(Mouse(LEFTDOWN), Mouse(LEFTUP), Mouse(LEFTDOWN), Mouse(LEFTUP)); break;
            case "right": Send(Mouse(RIGHTDOWN), Mouse(RIGHTUP)); break;
            case "scroll":
                // Pixels to wheel units: about 120 per 100 pixels, like a precision touchpad.
                if (dy != 0) Send(Mouse(WHEEL, (int)Math.Round(-dy * 1.2)));
                if (dx != 0) Send(Mouse(HWHEEL, (int)Math.Round(dx * 1.2)));
                break;
        }
    }

    private static readonly Dictionary<string, ushort> Keys = new()
    {
        ["enter"] = 0x0D, ["backspace"] = 0x08, ["tab"] = 0x09, ["escape"] = 0x1B, ["delete"] = 0x2E, ["space"] = 0x20,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28, ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pagedown"] = 0x22,
    };

    private static readonly Dictionary<string, ushort> Modifiers = new()
    {
        ["ctrl"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["cmd"] = 0x5B,
    };

    public static void Key(string key, string[] mods)
    {
        ushort vk;
        if (Keys.TryGetValue(key, out var named)) vk = named;
        else if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) vk = char.ToUpperInvariant(key[0]);
        else return;
        var held = mods.Where(Modifiers.ContainsKey).Select(m => Modifiers[m]).ToList();
        var inputs = new List<INPUT>();
        inputs.AddRange(held.Select(m => KeyInput(m, false)));
        inputs.Add(KeyInput(vk, false));
        inputs.Add(KeyInput(vk, true));
        inputs.AddRange(held.AsEnumerable().Reverse().Select(m => KeyInput(m, true)));
        Send(inputs.ToArray());
    }

    public static void Media(string action)
    {
        ushort vk = action switch
        {
            "playpause" => 0xB3,
            "next" => 0xB0,
            "previous" => 0xB1,
            "volumeup" => 0xAF,
            "volumedown" => 0xAE,
            "mute" => 0xAD,
            _ => 0,
        };
        if (vk != 0) Send(KeyInput(vk, false), KeyInput(vk, true));
    }

    /// <summary>The pointer isn't part of a screen capture; draw it so the phone shows where it is.</summary>
    public static void DrawCursor(Graphics g, Rectangle screen)
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info) || info.flags == 0) return;
        var hdc = g.GetHdc();
        try
        {
            DrawIcon(hdc, info.ptScreenPos.X - screen.Left, info.ptScreenPos.Y - screen.Top, info.hCursor);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
    }
}
