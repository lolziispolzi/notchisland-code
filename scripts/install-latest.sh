#!/usr/bin/env bash
# Installs the newest NotchIsland release into /Applications.
#
# Files downloaded by a browser get a "downloaded from the internet" mark, and macOS
# blocks unsigned apps that carry it ("Not Opened"). curl doesn't add that mark, so an
# app installed this way opens without the warning.
#
# Note: releases are signed ad hoc, so macOS asks for permissions again after each
# install. To keep permissions between updates, build locally instead:
#   ./scripts/setup-local-signing.sh   (once)
#   ./scripts/run-app.sh
set -euo pipefail

REPO="${REPO:-lolziispolzi/notchisland-releases}"
URL="$(curl -fsSL "https://api.github.com/repos/$REPO/releases/latest" \
  | grep -oE 'https://[^"]*/NotchIsland-[0-9.]+\.zip' | head -n 1 || true)"
if [ -z "$URL" ]; then
  echo "No Mac download found in the latest release of $REPO." >&2
  exit 1
fi

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

echo "==> Downloading $URL"
curl -fsSL "$URL" -o "$TMP/NotchIsland.zip"
ditto -x -k "$TMP/NotchIsland.zip" "$TMP/app"
[ -d "$TMP/app/NotchIsland.app" ] || { echo "The download has no NotchIsland.app." >&2; exit 1; }

echo "==> Installing to /Applications"
pkill -x NotchIsland 2>/dev/null || true
rm -rf /Applications/NotchIsland.app
ditto "$TMP/app/NotchIsland.app" /Applications/NotchIsland.app

open /Applications/NotchIsland.app
echo "==> Done"
