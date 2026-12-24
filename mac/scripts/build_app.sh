#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
APP_BINARY="EdgeControl"
APP_DISPLAY="Edge Control"
BUILD_DIR="$ROOT_DIR/build"
APP_BUNDLE="$BUILD_DIR/$APP_DISPLAY.app"
CONFIG="${1:-release}"

echo "Building $APP_DISPLAY ($CONFIG, size-optimized)..."

if [[ "$CONFIG" == "release" ]]; then
    swift build --package-path "$ROOT_DIR" -c release \
        -Xswiftc -Osize \
        -Xswiftc -whole-module-optimization \
        -Xlinker -dead_strip
    BIN_PATH="$ROOT_DIR/.build/release/$APP_BINARY"
else
    swift build --package-path "$ROOT_DIR" -c debug
    BIN_PATH="$ROOT_DIR/.build/debug/$APP_BINARY"
fi

rm -rf "$APP_BUNDLE"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"

cp "$BIN_PATH" "$APP_BUNDLE/Contents/MacOS/$APP_BINARY"
cp "$ROOT_DIR/Config/Info.plist" "$APP_BUNDLE/Contents/Info.plist"
if [[ -f "$ROOT_DIR/Config/AppIcon.icns" ]]; then
    cp "$ROOT_DIR/Config/AppIcon.icns" "$APP_BUNDLE/Contents/Resources/AppIcon.icns"
fi
if [[ -f "$ROOT_DIR/Config/seek_helper.swift" ]]; then
    cp "$ROOT_DIR/Config/seek_helper.swift" "$APP_BUNDLE/Contents/Resources/seek_helper.swift"
fi

if [[ "$CONFIG" == "release" ]]; then
    strip -x "$APP_BUNDLE/Contents/MacOS/$APP_BINARY"
fi

SIGN_IDENTITY="${SIGN_IDENTITY:--}"
TIMESTAMP=()
if [[ "$SIGN_IDENTITY" != "-" ]]; then
    TIMESTAMP=(--timestamp) # required for notarization
fi
codesign --force --deep --options runtime ${TIMESTAMP[@]+"${TIMESTAMP[@]}"} --sign "$SIGN_IDENTITY" \
    --entitlements "$ROOT_DIR/Config/EdgeControl.entitlements" \
    "$APP_BUNDLE"

echo ""
echo "Built: $APP_BUNDLE"
echo "Binary size: $(du -h "$APP_BUNDLE/Contents/MacOS/$APP_BINARY" | awk '{print $1}')"
echo "Bundle size: $(du -sh "$APP_BUNDLE" | awk '{print $1}')"
echo ""
echo "Launch with:"
echo "  open \"$APP_BUNDLE\""
echo ""
echo "Grant Accessibility access in:"
echo "  System Settings -> Privacy & Security -> Accessibility -> add \"$APP_DISPLAY.app\""
