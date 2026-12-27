# NotchIsland for Android

The Android version of NotchIsland: a black pill around your phone's front camera that opens into a panel with your music, weather, calendar, sports, a drop zone and notes. It is a native Android app (Kotlin, Jetpack Compose) that shares its design, data sources and wallpaper library with the Mac and Windows apps.

## Requirements

- Android 8.0 or newer
- Any phone. With a punch-hole or notch camera, the island surrounds it; without one, it sits at the top centre.

## Install

1. Download `NotchIsland-Android` from the [downloads page](https://github.com/lolziispolzi/notchisland-releases/releases/latest).
2. Open the `.apk` on your phone. Android asks to allow installs from your browser or file manager the first time: allow it for that app.
3. Open NotchIsland and follow **Setup**.

### Setup

| Step | What it turns on |
| --- | --- |
| **Island around the camera** (Accessibility) | The island above the status bar, around the camera, and the lock-screen player. The service only notices which app is in front (for floating lyrics on the home screen). It doesn't read your screen. |
| **Now playing** (Notification access) | What Spotify, YouTube Music or any music app is playing, with controls. Android requires notification access for media sessions; NotchIsland doesn't read your notifications. |
| **Local weather** (Location) | Your approximate location for the forecast. |
| **Calendar** | Upcoming events from every calendar on the phone. |

> **Android 13 and newer:** for apps installed from an `.apk`, Android greys out the Accessibility switch at first. Open **Settings › Apps › NotchIsland**, tap **⋮ › Allow restricted settings**, then turn the service on.

If you'd rather not use Accessibility, allow **Display over other apps** instead. The island then sits just below the status bar, and the lock-screen player isn't available.

## Using it

- **Open the island:** tap the pill around the camera. Tap anywhere else, or press Back, to close it.
- **Tabs:** the icons at the top left switch between widgets; swipe them sideways when they don't all fit.
- **Customize:** the tune button shows, hides and reorders widgets, and changes the size and glossy finish.
- **Drop Zone:** share any file, photo or link to **NotchIsland** from any app. From the island you can share it again, open it, or save everything to `Downloads/NotchIsland`.

## Features

| Feature | On Android |
| --- | --- |
| Now Playing | Any app with media controls. Play/pause, skip and seeking. Shuffle and repeat aren't available: Android doesn't expose them to other apps. |
| Synced lyrics | In the island, under the closed island, floating over the home screen (cover and lyrics, big lyrics, bottom line, stars), and on the lock screen. From LRCLIB.net. |
| Lock-screen player | Compact, big cover or lyrics: tap the cover to switch. Needs the accessibility service. |
| Weather | Your location or a city you pick. From Open-Meteo. |
| Calendar | Your phone's calendars. New events open in your calendar app, which also handles alerts. |
| Sports | Any team from 21 leagues, every competition. From ESPN. |
| Notes | Sticky notes with colors and pinning, saved on the phone. |
| Edge glow | A line of light around the screen in the album's color, flashing with each lyric line or pulsing with the sound. |
| Wallpapers | The same library as the Mac and Windows apps, your own images, and wallpapers Claude designs. Set on the home screen, lock screen or both. |
| Live activities | Music, live scores, upcoming events and charging show on the closed island. |

### More widgets and tools

Turn these on in the customize bar or Settings › Layout (all but Timer start hidden).

- **Timer, stopwatch and focus:** a countdown, a stopwatch, or focus sessions (25 minutes of work, then a 5-minute break, adjustable). The time left shows on the closed island.
- **Join meeting:** events with a Zoom, Google Meet, Teams, Webex, Whereby or Jitsi link get a **Join** button.
- **Score alerts:** goals, kick-off and the final score of your team flash on the closed island.
- **Ask Claude:** a short chat with Claude right in the island. Needs your own Anthropic API key.
- **Translate lyrics:** a translation under each lyric line, into the language you choose, by Claude (one request per song).
- **Mirror:** the front camera, full screen, to check how you look before a call. Nothing is recorded.
- **Themes:** Black, Album color, Midnight, Graphite, Aurora or Sunset for the open island.
- **Shortcuts:** one-tap buttons for websites, links and apps.
- **Lock widgets:** any widget can ask for your fingerprint, face or screen lock before it shows, every time the island opens. A locked widget never shows on the closed island.

## Privacy

Settings, notes, the drop zone and your wallpapers stay on the phone. NotchIsland only contacts Open-Meteo (weather), ESPN (scores), LRCLIB (lyrics) and, only when you use a Claude feature (designing a wallpaper, Ask Claude, translating lyrics), the Anthropic API with your own key (encrypted with Android's keystore).

"Pulse with the sound" needs the microphone permission, because Android files all audio analysis under it. NotchIsland only measures how loud the phone's own sound is; it never records.

## Release signing

Android only installs an update over an existing app when both are signed with the same key. Releases are signed with one permanent key from these repository secrets:

| Secret | Value |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | The keystore file, base64-encoded |
| `ANDROID_KEYSTORE_PASSWORD` | Its password (also used for the key) |
| `ANDROID_KEY_ALIAS` | The key's alias |

Create the key once and keep a backup: if it's lost, no later version can install over the current one.

```bash
keytool -genkeypair -v -keystore notchisland-release.jks -alias notchisland -keyalg RSA -keysize 4096 -validity 36500
```

## Build from source

You need JDK 17 and the Android SDK (Android Studio includes both).

```bash
cd android
./gradlew :core:test :app:assembleDebug
```

The APK is in `app/build/outputs/apk/debug/`. The `core` module (all the parsing and logic) builds and tests on any machine with a JDK: `./gradlew -PcoreOnly :core:test`.

Release builds are signed with the debug key unless you configure your own. CI builds the app, then starts it on an emulator, opens every tab and takes screenshots (`scripts/smoke-test.sh`). In debug builds, `adb shell am start -n io.github.notchisland/.ui.MainActivity --es openIsland weather` opens the island on a tab.

## How it's built

```
android/
  core/   Plain Kotlin: ESPN, Open-Meteo, LRCLIB, notes, wallpaper recipes. Same behaviour as
          the Mac and Windows apps, with unit tests.
  app/    The Android app
    overlay/  The island, floating lyrics, glow and lock-screen windows, hosted by the
              accessibility service (or an overlay service without it)
    ui/       The island and widgets (Compose), the setup and settings screen
    data/     Media sessions, lyrics, weather, sports, calendar, notes, drop zone, wallpapers
```

If the app crashes, it writes the error to its private `error.log`; please mention it in bug reports.
