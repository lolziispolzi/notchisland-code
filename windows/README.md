# NotchIsland for Windows

The Windows version of NotchIsland: a black island at the top centre of your screen that grows into a panel with your music, weather, calendar, sports, a drop zone and notes. It is a native Windows app (C#, WPF, .NET 8) that shares its design, data sources and wallpaper library with the Mac app.

## Requirements

- Windows 10 version 1809 or newer, or Windows 11
- x64, ARM64 or 32-bit (x86) Windows
- Nothing else to install: the download includes .NET

## Install

1. Download the version for your PC from the [downloads page](https://github.com/lolziispolzi/notchisland-releases/releases/latest). To check which one you need, open **Settings › System › About** and look at **System type**:
   - "x64-based processor": **x64** (most Intel and AMD PCs)
   - "ARM-based processor": **ARM64** (Snapdragon / Copilot+ PCs)
   - "32-bit operating system": **x86**

   The wrong one shows "This app can't run on your PC".
2. Unzip it into a folder you keep, for example `C:\Users\you\Apps\NotchIsland`. Keep the `Wallpapers` folder next to `NotchIsland.exe`.
3. Double-click `NotchIsland.exe`. A small black pill appears at the top centre of the screen, and the NotchIsland icon appears in the notification area.

> **"Windows protected your PC":** builds aren't code-signed yet, so SmartScreen warns the first time. Click **More info**, then **Run anyway**. Windows remembers the choice for that file.

To start NotchIsland when you sign in, turn on **Settings › General › Start NotchIsland when I sign in**.

## Using it

- **Open the island:** move the pointer to the pill at the top of the screen (or click it, if you turned hover off).
- **Tabs:** the icons at the top left switch between Now Playing, Weather, Calendar, Sports, Drop Zone and Notes.
- **Customize:** the pencil button shows the customize bar: show, hide and reorder widgets, change the size, turn the glossy finish on or off.
- **Settings:** the gear button, a left click on the notification-area icon, or opening `NotchIsland.exe` again.
- **Drop Zone:** drag files onto the pill. They wait there until you copy or move them to a folder (Desktop, Downloads, Documents, OneDrive, iCloud Drive, Dropbox, Google Drive, or your own), share them, or drag them out.

## Features

| Feature | On Windows |
| --- | --- |
| Now Playing | Works with any app in Windows' media controls: Spotify, Apple Music, browsers (YouTube, SoundCloud…), Media Player, VLC and more. Play/pause, skip, shuffle, repeat and seeking. |
| Synced lyrics | In the island, under the closed island, and on the desktop in four styles: cover and lyrics, big lyrics, bottom line, and stars. From LRCLIB.net. |
| Weather | Your location (Windows location services) or a city you pick. From Open-Meteo. |
| Calendar | Events you add in the island, with alerts, plus any calendar you add by link (Outlook, Google, iCloud). See below. |
| Sports | Pick any team from 21 leagues and follow every game it plays, in every competition. From ESPN. |
| Notes | Sticky notes with colors and pinning, saved on your PC. |
| Edge glow | A line of light around the screen in the album's color, flashing with each lyric line or pulsing with the sound. |
| Wallpapers | The same library as the Mac app (art, places, graphic designs), your own images, and wallpapers Claude designs from a description. Can also set the lock screen picture. |
| Live activities | Music, live scores, upcoming events and charging show on the closed island. |
| Lock-screen player | **Not available.** Windows doesn't let apps draw on the lock screen; Windows shows its own media controls there instead. |

### More widgets and tools

Turn these on in the customize bar or Settings › Layout (all but Timer start hidden).

- **Timer, stopwatch and focus:** a countdown, a stopwatch, or focus sessions (25 minutes of work, then a 5-minute break, adjustable). The time left shows on the closed island.
- **Join meeting:** events with a Zoom, Google Meet, Teams, Webex, Whereby or Jitsi link get a **Join** button.
- **Score alerts:** goals, kick-off and the final score of your team flash on the closed island.
- **Ask Claude:** a short chat with Claude right in the island. Needs your own Anthropic API key.
- **Translate lyrics:** a translation under each lyric line, into the language you choose, by Claude (one request per song).
- **Mirror:** your camera, mirrored, to check how you look before a call. Nothing is recorded.
- **Themes:** Black, Album color, Midnight, Graphite, Aurora or Sunset for the open island.
- **Shortcuts:** one-click buttons for websites, links and apps.
- **Lock widgets:** any widget can ask for Windows Hello (face, fingerprint or PIN) before it shows, every time the island opens. A locked widget never shows on the closed island.
- **Remote Access:** use this PC from your iPhone or Android phone, from anywhere: see and control the screen, use the phone as a trackpad, media and presentation remote, and move files in and out of your home folder. Pair with a QR code in Settings › Remote Access; everything is encrypted between the PC and the phone.
- **Volume and brightness:** changes show on the closed island.
- **Clipboard history:** the last 25 things you copied, in memory only, never saved. Passwords copied from password managers are skipped.
- **System:** CPU, memory, network speed and free disk space.
- **Dictation:** Ctrl+Shift+Space starts and stops it in any app; what you say is typed where your cursor is, using Windows speech recognition.

Showing other apps' notifications in the island is **not available**: Windows only gives notification access to apps installed from a signed package.

### Calendars

Windows doesn't let regular desktop apps read the Outlook or Calendar app's events directly, so NotchIsland reads calendars by their iCal link:

- **Outlook:** Outlook on the web › Settings › Calendar › Shared calendars › **Publish a calendar**, then copy the ICS link.
- **Google Calendar:** the calendar's settings › **Secret address in iCal format**.
- **iCloud:** share the calendar as a **Public Calendar** and copy the `webcal://` link.

Paste the link in **Settings › Calendar**. Events you create in the island are saved on your PC only.

### Location

For local weather, turn on **Windows Settings › Privacy & security › Location**, including **Let desktop apps access your location**. Without it, pick a city in **Settings › Weather**.

## Privacy

Everything stays on your PC, in `%APPDATA%\NotchIsland`: settings, notes, events, the drop zone list and your own wallpapers. NotchIsland only contacts:

- Open-Meteo (weather) and BigDataCloud (the city name for your location)
- ESPN (scores), LRCLIB (lyrics)
- the calendar links you add
- the Anthropic API, only when you use a Claude feature (designing a wallpaper, Ask Claude, translating lyrics), with your own key (stored encrypted for your Windows account)

"Pulse with the sound" measures how loud your PC's output is. It never records or saves audio.

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). On Windows:

```powershell
cd windows
dotnet test tests/NotchIsland.Core.Tests
dotnet run --project src/NotchIsland
```

A release build like the one CI makes:

```powershell
dotnet publish src/NotchIsland/NotchIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish/win-x64
```

The app compiles on Linux and macOS too (handy for CI), but only runs on Windows. The `NotchIsland.Core` library and its tests run anywhere.

Options for testing: `NotchIsland.exe --open weather` opens the island on a tab and keeps it open; `--edit` shows the customize bar; `--settings wallpaper` opens Settings on a tab. CI uses these to take screenshots (`scripts/smoke-test.ps1`).

## How it's built

```
windows/
  src/NotchIsland.Core/     Platform-independent logic: settings, ESPN, Open-Meteo, LRCLIB,
                            iCal parsing, notes, wallpaper recipes. Same behaviour as the Mac app.
  src/NotchIsland/          The WPF app
    Views/IslandWindow      The island: always on top, see-through except for the black shape,
                            never takes focus unless you click a text field
    Views/*View             One view per widget
    Views/OverlayWindows    Desktop lyrics (kept just above the wallpaper) and the edge glow
    Services/               Media (Windows media controls), weather, sports, calendar,
                            drop zone, battery, audio level (WASAPI loopback), wallpapers
  tests/NotchIsland.Core.Tests
```

If something goes wrong, NotchIsland writes the error to `%APPDATA%\NotchIsland\error.log` and keeps running. Please attach it to bug reports.
