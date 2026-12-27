# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- A first-run tour on Mac, Windows and Android, with Blot, the island's new pet: how the island works, pick your widgets, permissions and other choices, and pairing a phone. New installs see it once; open it again from Settings › General.

### Fixed
- Remote Access: the phone keeps trying until the laptop answers, and says what to do when it doesn't, instead of staying on "Connecting…".
- Remote Access on Mac: reconnects by itself after sleep or a network change.
- Remote Access on Mac: after an update, macOS could refuse Screen Recording and Accessibility while showing them as allowed. NotchIsland now clears the old entries so macOS asks again, and Settings › Remote has a Fix Permissions button.

## [1.1.2] - 2026-12-06

### Fixed
- Android: floating lyrics on the home screen are on by default (Cover and lyrics), like on Mac and Windows. Keyboards, Samsung edge panels and other pop-ups no longer hide them.

## [1.1.1] - 2026-12-06

### Fixed
- Android: the app closed right after installing, before calendar access was allowed.

## [1.1.0] - 2026-12-02

### Added
- Remote Access on Mac and Windows: use your laptop from your iPhone or Android phone, from anywhere. Pair with a QR code, then see and control the screen, use the phone as a trackpad and media or presentation remote, lock or sleep the laptop, and browse, download and upload files in your home folder. Works in the phone's browser (add it to the Home Screen), through a relay on Cloudflare; everything is encrypted end to end. Off until you turn it on.

## [1.0.3] - 2026-12-02

### Added
- Automatic updates. Mac and Windows check the downloads page every few hours, download the new version, and install it and relaunch while the island is closed (or ask first, if you turn automatic updates off in Settings). Android downloads it and shows a notification; tap it, then Update.

### Changed
- Android releases are signed with one permanent key, so new versions install over old ones. Updating from 1.0.2 or older to this version needs an uninstall first, once.

## [1.0.2] - 2026-12-01

### Fixed
- Mirror sometimes didn't show the camera. On Windows the camera now starts and stops one step at a time, shares the camera when a call app already has it, and restarts when it stalls. On Mac the preview shows reliably and the camera restarts after sleep, interruptions or plugging a camera in or out. On Android, phones without a front camera use the back one.

## [1.0.1] - 2026-12-01

### Changed
- New license: NotchIsland stays free to download and use, but the source code may no longer be modified or redistributed without permission (was MIT). Copies received under the MIT license before this change keep that license.

### Fixed
- The island's header tabs were squeezed together when many widgets were on. Tabs now keep a comfortable size: on Mac, extra tabs are paged with arrows; on Windows and Android the tab strip scrolls and keeps the selected tab in view.

## [1.0.0] - 2026-12-01

### Added
- On Mac, Windows and Android: Timer & Focus widget (timer, stopwatch, focus sessions) with the time left on the closed island; Join buttons for Zoom, Meet, Teams, Webex, Whereby and Jitsi links in calendar events; score alerts for your team; Ask Claude; lyrics translation by Claude; a Mirror widget; island themes; a Shortcuts widget; and widget locks (Touch ID, Windows Hello, or the phone's fingerprint, face or screen lock). Claude requests use Claude Opus 5.5 with server-side fallbacks.
- On Mac and Windows: volume and brightness on the closed island, clipboard history (memory only), a System widget (CPU, memory, network, disk) and dictation into any app (⌃⇧Space / Ctrl+Shift+Space).
- New widgets start hidden, except Timer; turn them on in the customize bar or Settings › Layout. The header fits all tabs.
- NotchIsland for Android 8.0 and newer, in `android/`: the island around the front camera (above the status bar, via an accessibility service, or just below it as an app overlay), Now Playing from any media app, synced lyrics in the island, floating over the home screen and on the lock screen, a lock-screen player with compact, cover and lyrics modes, weather, the phone's calendars, sports across 21 leagues, a drop zone fed by Android's share sheet, notes, the customize bar, edge glow and the wallpaper library (home and lock screen) with Claude-designed wallpapers. CI builds it and runs it on an emulator, taking screenshots of every tab; releases attach the APK.
- NotchIsland for Windows 10 (1809+) and 11, x64 and ARM64, in `windows/`: the island at the top centre of the screen with Now Playing (any app in Windows' media controls), synced lyrics in the island and on the desktop (four styles), weather, calendar (local events plus Outlook, Google or iCloud links), sports across 21 leagues, the drop zone, notes, the customize bar, edge glow, and the wallpaper library with Claude-designed wallpapers. CI tests it, builds it and starts it on Windows; releases attach the Windows downloads.

### Changed
- Runs on macOS 10.15 Catalina and later (was macOS 14), on Macs with or without a notch. On older systems, the few features that need newer APIs fall back: text icons instead of SF Symbols before macOS 11, and no sound-reactive edge glow before macOS 13. Launch at login uses a LaunchAgent before macOS 13.

### Fixed
- Files couldn't be dropped on the island: a drop target over the notch now opens the Drop Zone when a file is dragged to it. Added an "Add Files…" button.
- The island's header was hidden under the menu bar in full-screen apps; the island now stays above full-screen apps.
- Live activities beside the notch covered app menus. They now step aside while the pointer is in the menu bar, and only the notch itself opens the island.
- Buttons and tabs in the island needed the window to be active and ignored clicks.
- The island showed below the menu bar instead of in the notch.
- The app could start without running its setup in release builds.

### Added
- Notes widget: sticky notes with colors and pinning, saved locally.
- Lyrics: synced lyrics from LRCLIB in the Music tab, the current line under the closed notch, and desktop lyrics in three styles with album-color backgrounds. Timing offset in Settings.
- Wallpaper library: 30 wallpapers (public-domain wall art, NASA photos and original graphic designs, 15 light and 15 dark) and your own images. Sets the macOS desktop picture.
- Glossy island finish.
- Sports: search for a team across 21 leagues and follow all its games in every competition.
- Design a wallpaper with Claude from a description (needs your Anthropic API key, stored in the keychain).
- Lock-screen status readout in Settings, and a second way of placing windows above the lock screen.
- `scripts/install-latest.sh` installs the newest CI build without the "Not Opened" warning.
- `scripts/setup-local-signing.sh` so rebuilt copies keep their macOS permissions.
- Stars lyrics style, edge glow that follows the notch, and an experimental lock-screen player with lyrics.
- Header buttons beside the notch work even when macOS gives the click to the menu bar.
- Weather widget: current location or a searched city, current conditions and 5-day forecast, °C or °F.
- Calendar widget: upcoming events, add events with an alert from the notch, delete from the context menu.
- Heads-up next to the notch before your next event.
- Sports widget: pick a league and favorite team for live scores, results and upcoming games. Live score shows next to the notch.
- Drop zone: copy or move files to Desktop, Downloads, iCloud Drive, Dropbox, Google Drive, OneDrive or custom folders; share menu; copy to clipboard.
- Now playing: shuffle, repeat, drag to seek, click artwork to open the player.
- Customize bar in the island to show, hide and reorder widgets and change the island size.
- Island sizes: compact, regular, large.
- Settings window with tabs for General, Layout, Weather, Sports, Calendar and Drop Zone.
- `scripts/run-app.sh` to build and launch the app bundle locally.

### Changed
- The file shelf is now the Drop Zone widget.
- The home tab is now the Now Playing widget.

## [0.1.0]

### Added
- Island that expands from the notch on hover or click.
- Now playing for Apple Music and Spotify with artwork and playback controls.
- Live activities while closed: now playing and charging.
- File shelf with drag in, drag out and AirDrop.
- Clock and battery widgets.
- Fake notch on displays without one.
- Settings window: launch at login, display choice, hover behavior, haptics, widget toggles.
- Build script producing a signed `.app`, `.zip` and `.dmg`, with optional notarization.
- CI and tag-based release workflows.
