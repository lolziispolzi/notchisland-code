#!/usr/bin/env bash
# Installs the debug APK on a running emulator, turns on its permissions and the island,
# opens each tab and takes screenshots. Used by CI. Screenshots are printed as base64.
set -u
# Every adb call gets a time limit, so a stuck device fails the run instead of hanging it.
ADB_BIN="$(command -v adb)"
adb() { timeout 60 "$ADB_BIN" "$@"; }
APK="${1:-app/build/outputs/apk/debug/app-debug.apk}"
PKG=io.github.notchisland
OUT=screenshots
mkdir -p "$OUT"

adb wait-for-device
adb shell settings put global window_animation_scale 0
adb shell settings put global transition_animation_scale 0
adb install -r -g "$APK"

# Start with a city and a team, so Weather and Sports have something to show.
cat > /tmp/settings.json <<'JSON'
{
  "useCurrentLocation": false,
  "manualLocation": { "name": "London", "detail": "England, United Kingdom", "latitude": 51.5085, "longitude": -0.1257 },
  "favoriteTeam": { "id": "83", "name": "Barcelona", "abbreviation": "BAR", "logoUrl": "https://a.espncdn.com/i/teamlogos/soccer/500/83.png", "league": "LaLiga" }
}
JSON
adb push /tmp/settings.json /data/local/tmp/settings.json
adb shell chmod 644 /data/local/tmp/settings.json
adb shell run-as $PKG mkdir -p files
adb shell run-as $PKG cp /data/local/tmp/settings.json files/settings.json

# First launch, before any permission is granted: what someone sees right after installing.
adb logcat -c -b crash || true
adb shell am start -W -n $PKG/.ui.MainActivity || true
sleep 6
if ! adb shell pidof $PKG >/dev/null; then
  echo "::error::NotchIsland stopped on its first launch, without permissions"
  adb logcat -d -b crash | tail -60
  exit 1
fi
echo "First launch without permissions: still running."
adb shell am force-stop $PKG
sleep 1

# Permissions and the services the island uses.
adb shell pm grant $PKG android.permission.READ_CALENDAR || true
adb shell pm grant $PKG android.permission.ACCESS_COARSE_LOCATION || true
adb shell cmd notification allow_listener $PKG/$PKG.data.MediaListenerService || true
adb shell settings put secure enabled_accessibility_services $PKG/$PKG.overlay.IslandAccessibilityService
adb shell settings put secure accessibility_enabled 1
sleep 5

shot() {
  local name=$1
  echo "== screenshot $name"
  adb shell screencap -p /sdcard/shot.png && adb pull /sdcard/shot.png "$OUT/$name.png" >/dev/null
  python3 - "$OUT/$name.png" "$OUT/$name.jpg" <<'PY'
import sys
from PIL import Image
im = Image.open(sys.argv[1]).convert("RGB")
w, h = im.size
im = im.resize((w // 2, h // 2))
im.save(sys.argv[2], quality=70)
PY
  echo "SCREENSHOT-BEGIN $name"
  base64 -w 2000 "$OUT/$name.jpg" | sed 's/^/B64 /'
  echo "SCREENSHOT-END $name"
}

# Keep the whole system log, to see what happened if the device goes away.
"$ADB_BIN" logcat -v time > logcat.txt 2>&1 &
LOGCAT_PID=$!

adb shell input keyevent KEYCODE_HOME
sleep 2
shot closed

failed=0
for tab in media weather calendar sports drop timer shortcuts; do
  echo "== opening $tab"
  adb shell am start -n $PKG/.ui.MainActivity --es openIsland $tab
  sleep 3
  shot "$tab"
  if ! adb shell pidof $PKG >/dev/null; then echo "::error::NotchIsland stopped on $tab"; failed=1; fi
done
adb shell am start -n $PKG/.ui.MainActivity --es openIsland media --ez edit true
sleep 3
shot customize

# A running timer on the closed island.
adb shell am start -n $PKG/.ui.MainActivity --es openIsland timer --ez startTimer true
sleep 3
shot closed-timer

# The first-run tour.
adb shell am start -n $PKG/.ui.MainActivity --ez tour true
sleep 3
shot tour
adb shell am force-stop $PKG
sleep 1
adb shell run-as $PKG cp /data/local/tmp/settings.json files/settings.json

# The settings screen.
adb shell input keyevent KEYCODE_BACK
adb shell am start -n $PKG/.ui.MainActivity
sleep 3
shot settings

# Last: tabs that draw color emoji, which the emulator's software renderer sometimes crashes on.
for tab in notes ask mirror; do
  echo "== opening $tab"
  adb shell am start -n $PKG/.ui.MainActivity --es openIsland $tab
  sleep 3
  shot "$tab"
done

kill $LOGCAT_PID 2>/dev/null
echo "--- system log: errors and the last lines ---"
grep -E " E/| F/|WATCHDOG|Watchdog|system_server|FATAL|ANR|lowmemorykiller|kernel|notchisland" logcat.txt | grep -vE "chatty|GoogleApiManager|Finsky" | tail -80
echo "..."
tail -40 logcat.txt

echo "--- crashes ---"
if adb logcat -d -b crash | grep -q "Process: $PKG"; then
  echo "::error::NotchIsland crashed"
  failed=1
fi
adb logcat -d -b crash | tail -60
adb shell run-as $PKG cat files/error.log 2>/dev/null | tail -40
exit $failed
