using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NotchIsland.Core;

namespace NotchIsland.Services;

/// <summary>
/// Keeps NotchIsland up to date from the public downloads page: checks every few hours,
/// downloads the version for this PC, swaps the files and restarts. With automatic updates
/// off, it asks first.
/// </summary>
public sealed partial class UpdateService : ObservableObject
{
    [ObservableProperty] private AvailableUpdate? _available;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isWorking;

    /// <summary>Shows a notification from the tray icon: (title, text).</summary>
    public Action<string, string> Notify { get; set; } = (_, _) => { };
    /// <summary>True when restarting now wouldn't interrupt anything (the island is closed).</summary>
    public Func<bool> CanRestartNow { get; set; } = () => true;

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(30) };
    private DateTime _lastCheck = DateTime.MinValue;
    private string? _announced;

    private static readonly HttpClient Downloads = CreateDownloadClient();

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NotchIsland-Updater (Windows)");
        return client;
    }

    public UpdateService(AppSettings settings)
    {
        _settings = settings;
        Status = $"You have NotchIsland {CurrentVersion}.";
        _timer.Tick += async (_, _) => await TickAsync();
    }

    /// <summary>"1.0.2". Builds made outside a release are "1.0.0" and never update themselves.</summary>
    public static string CurrentVersion => typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    public static bool IsReleaseBuild => CurrentVersion != "1.0.0";

    private static string Architecture => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        _ => "x64",
    };

    public void Start()
    {
        if (!IsReleaseBuild) return;
        _timer.Start();
        // First check a little after launch, so starting up stays quick.
        _ = Task.Delay(TimeSpan.FromSeconds(30)).ContinueWith(_ => Application.Current.Dispatcher.InvokeAsync(TickAsync));
    }

    private async Task TickAsync()
    {
        if (DateTime.Now - _lastCheck >= Updates.CheckInterval) await CheckAsync(manual: false);
        else if (Available is not null && _settings.AutoUpdate) await InstallAsync(automatic: true);
    }

    public async Task CheckAsync(bool manual)
    {
        if (IsWorking) return;
        IsWorking = true;
        if (manual) Status = "Checking for updates…";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Updates.LatestUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Downloads.SendAsync(request);
            _lastCheck = DateTime.Now;
            var update = response.IsSuccessStatusCode ? Updates.Parse(await response.Content.ReadAsStringAsync()) : null;
            if (update is null)
            {
                if (manual) Status = "Couldn't check for updates. Try again later.";
                return;
            }
            if (!Updates.IsNewer(update.Version, CurrentVersion) || Updates.WindowsAsset(update, Architecture) is null)
            {
                Available = null;
                Status = $"NotchIsland {CurrentVersion} is the newest version.";
                return;
            }
            Available = update;
            Status = $"NotchIsland {update.Version} is available.";
            if (!_settings.AutoUpdate && _announced != update.Version)
            {
                _announced = update.Version;
                Notify($"NotchIsland {update.Version} is available", "Open Settings to update.");
            }
        }
        catch (Exception)
        {
            if (manual) Status = "Couldn't check for updates. Check your connection.";
        }
        finally
        {
            IsWorking = false;
        }
        if (Available is not null && _settings.AutoUpdate) await InstallAsync(automatic: true);
    }

    /// <summary>Downloads the new version, then restarts into it.</summary>
    public async Task InstallAsync(bool automatic)
    {
        if (Available is not { } update || IsWorking) return;
        // Don't restart while you're using the island; try again later.
        if (automatic && !CanRestartNow()) return;
        var asset = Updates.WindowsAsset(update, Architecture);
        if (asset is null) return;
        var installFolder = AppContext.BaseDirectory.TrimEnd('\\');
        if (!CanWrite(installFolder))
        {
            Status = $"NotchIsland can't update itself in {installFolder}. Download {update.Version} from the downloads page instead.";
            return;
        }
        IsWorking = true;
        Status = $"Downloading NotchIsland {update.Version}…";
        try
        {
            var work = Path.Combine(Path.GetTempPath(), "NotchIsland-update", update.Version);
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var zip = Path.Combine(work, asset);
            await using (var source = await Downloads.GetStreamAsync(update.Assets[asset]))
            await using (var file = File.Create(zip))
            {
                await source.CopyToAsync(file);
            }
            var files = Path.Combine(work, "files");
            ZipFile.ExtractToDirectory(zip, files);
            if (!File.Exists(Path.Combine(files, "NotchIsland.exe"))) throw new InvalidDataException("The download doesn't contain NotchIsland.exe.");

            // A small script waits for NotchIsland to quit, copies the new files over the old
            // ones (a running .exe can't be replaced) and starts the new version.
            var pid = Environment.ProcessId;
            var script = Path.Combine(work, "update.cmd");
            File.WriteAllText(script, $"""
                @echo off
                :wait
                tasklist /FI "PID eq {pid}" 2>NUL | find "{pid}" >NUL && (timeout /t 1 /nobreak >NUL & goto wait)
                robocopy "{files}" "{installFolder}" /E /R:10 /W:1 /NFL /NDL /NJH /NJS /NP >NUL
                start "" "{Path.Combine(installFolder, "NotchIsland.exe")}"
                """);
            Status = $"Installing NotchIsland {update.Version}…";
            if (automatic) Notify("Updating NotchIsland", $"Restarting into version {update.Version}.");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            Application.Current.Shutdown();
        }
        catch (Exception e)
        {
            Status = "The update couldn't be installed: " + e.Message;
            IsWorking = false;
        }
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, ".update-check");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
