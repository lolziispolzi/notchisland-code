# Starts the published app on each tab, checks it keeps running, and saves screenshots.
# Used by CI on a Windows runner. Screenshots are printed as base64 so they can be read from the log.
param([string]$Exe = "publish\win-x64\NotchIsland.exe", [string]$Out = "screenshots")

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force -Path $Out | Out-Null

# Start with a city and a team, so Weather and Sports have something to show.
$data = Join-Path $env:APPDATA "NotchIsland"
New-Item -ItemType Directory -Force -Path $data | Out-Null
@'
{
  "UseCurrentLocation": false,
  "ManualLocation": { "Name": "London", "Detail": "England, United Kingdom", "Latitude": 51.5085, "Longitude": -0.1257 },
  "FavoriteTeam": { "Id": "83", "Name": "Barcelona", "Abbreviation": "BAR", "LogoUrl": "https://a.espncdn.com/i/teamlogos/soccer/500/83.png", "League": "LaLiga" }
}
'@ | Set-Content -Path (Join-Path $data "settings.json") -Encoding UTF8

function Save-Shot([string]$name, [int]$width, [int]$height) {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $w = [Math]::Min($width, $screen.Width); $h = [Math]::Min($height, $screen.Height)
    $x = $screen.X + [int](($screen.Width - $w) / 2)
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $screen.Y, 0, 0, $bmp.Size)
    $path = Join-Path $Out "$name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $path = Join-Path $Out "$name.png"
    $g.Dispose(); $bmp.Dispose()
    Write-Host "SCREENSHOT-BEGIN $name"
    # Short lines: the Actions log drops very long ones.
    $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
    for ($i = 0; $i -lt $text.Length; $i += 2000) {
        Write-Host ("B64 " + $text.Substring($i, [Math]::Min(2000, $text.Length - $i)))
    }
    Write-Host "SCREENSHOT-END $name"
}

$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
Write-Host "Screen: $($screen.Width)x$($screen.Height)"

$failed = $false
foreach ($run in @(
        @{ Name = "closed"; Args = @() },
        @{ Name = "media"; Args = @("--open", "media") },
        @{ Name = "weather"; Args = @("--open", "weather") },
        @{ Name = "sports"; Args = @("--open", "sports") },
        @{ Name = "calendar"; Args = @("--open", "calendar") },
        @{ Name = "drop"; Args = @("--open", "drop") },
        @{ Name = "notes"; Args = @("--open", "notes") },
        @{ Name = "timer"; Args = @("--open", "timer") },
        @{ Name = "shortcuts"; Args = @("--open", "shortcuts") },
        @{ Name = "ask"; Args = @("--open", "ask") },
        @{ Name = "mirror"; Args = @("--open", "mirror") },
        @{ Name = "clipboard"; Args = @("--open", "clipboard") },
        @{ Name = "system"; Args = @("--open", "system") },
        @{ Name = "dictation"; Args = @("--open", "dictation") },
        @{ Name = "closed-timer"; Args = @("--start-timer") },
        @{ Name = "customize"; Args = @("--open", "media", "--edit") },
        @{ Name = "settings-tour-welcome"; Args = @("--tour", "0") },
        @{ Name = "settings-tour-widgets"; Args = @("--tour", "1") },
        @{ Name = "settings-tour-choices"; Args = @("--tour", "2") },
        @{ Name = "settings-tour-phone"; Args = @("--tour", "3") },
        @{ Name = "settings"; Args = @("--settings") },
        @{ Name = "settings-sports"; Args = @("--settings", "sports") },
        @{ Name = "settings-wallpaper"; Args = @("--settings", "wallpaper") },
        @{ Name = "settings-tools"; Args = @("--settings", "tools") },
        @{ Name = "settings-claude"; Args = @("--settings", "claude") },
        @{ Name = "settings-remote"; Args = @("--settings", "remote") })) {
    $process = if ($run.Args.Count -gt 0) { Start-Process -FilePath $Exe -ArgumentList $run.Args -PassThru } else { Start-Process -FilePath $Exe -PassThru }
    Start-Sleep -Seconds 9
    if ($process.HasExited) {
        Write-Host "::error::NotchIsland exited during '$($run.Name)' with code $($process.ExitCode)"
        $failed = $true
    } elseif ($run.Name -like "settings*") {
        Save-Shot $run.Name 1024 768
    } else {
        Save-Shot $run.Name 820 400
    }
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force; Start-Sleep -Seconds 1 }
}

$log = Join-Path $data "error.log"
if (Test-Path $log) {
    Write-Host "::warning::error.log was written:"
    Get-Content $log | Write-Host
}
if ($failed) { exit 1 }
