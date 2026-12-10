#!/bin/bash
# Build the app and verify that the bundle, CLI and csproj agree on the version.
# This is the quick smoke check to run on a Mac before installing or releasing.
set -euo pipefail

cd "$(dirname "$0")"
./build.sh

APP="dist/DSH Launcher.app"
PLIST="$APP/Contents/Info.plist"
PROJECT="../src/DshLauncher/DshLauncher.csproj"

BUNDLE_VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$PLIST")
EXPECTED_VERSION=$(sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' "$PROJECT" | head -1)
CLI_VERSION=$("$APP/Contents/MacOS/DshLauncher" --version)

if [ -z "$EXPECTED_VERSION" ]; then
    echo "error: <Version> が $PROJECT にありません" >&2
    exit 1
fi
if [ "$BUNDLE_VERSION" != "$EXPECTED_VERSION" ] || [ "$CLI_VERSION" != "$EXPECTED_VERSION" ]; then
    echo "error: version mismatch csproj=$EXPECTED_VERSION app=$BUNDLE_VERSION cli=$CLI_VERSION" >&2
    exit 1
fi

ARCH=$(uname -m)
ZIP="dist/DSHLauncher-$EXPECTED_VERSION-mac-$ARCH.zip"
if [ ! -f "$ZIP" ]; then
    echo "error: $ZIP がありません" >&2
    exit 1
fi

echo "ok: app=$BUNDLE_VERSION cli=$CLI_VERSION zip=$ZIP"
