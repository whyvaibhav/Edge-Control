#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
APP_DISPLAY="Edge Control"
APP_BUNDLE="$ROOT_DIR/build/$APP_DISPLAY.app"
VERSION="${1:-$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$ROOT_DIR/Config/Info.plist")}"
DMG_NAME="Edge-Control-v${VERSION}.dmg"
DMG_PATH="$ROOT_DIR/build/$DMG_NAME"
ZIP_NAME="Edge-Control-v${VERSION}.zip"
ZIP_PATH="$ROOT_DIR/build/$ZIP_NAME"
STAGING_DIR="$ROOT_DIR/build/dmg_root"

# Build the release app bundle first
"$ROOT_DIR/scripts/build_app.sh" release

rm -rf "$STAGING_DIR" "$DMG_PATH" "$ZIP_PATH"
mkdir -p "$STAGING_DIR"

# With NOTARY_PROFILE set (see `xcrun notarytool store-credentials`), Apple checks
# the app so macOS opens it without warnings.
if [[ -n "${NOTARY_PROFILE:-}" ]]; then
    ditto -c -k --keepParent "$APP_BUNDLE" "$ZIP_PATH"
    xcrun notarytool submit "$ZIP_PATH" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$APP_BUNDLE"
    rm "$ZIP_PATH"
fi

echo "Creating updater ZIP: $ZIP_NAME..."
ditto -c -k --keepParent "$APP_BUNDLE" "$ZIP_PATH"

cp -R "$APP_BUNDLE" "$STAGING_DIR/"
ln -s /Applications "$STAGING_DIR/Applications"

echo "Creating compressed DMG: $DMG_NAME..."
hdiutil create \
    -volname "$APP_DISPLAY" \
    -srcfolder "$STAGING_DIR" \
    -ov \
    -format UDZO \
    "$DMG_PATH"

rm -rf "$STAGING_DIR"

if [[ -n "${NOTARY_PROFILE:-}" ]]; then
    xcrun notarytool submit "$DMG_PATH" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$DMG_PATH"
fi

echo ""
echo "ZIP ready: $ZIP_PATH"
echo "ZIP size:  $(du -h "$ZIP_PATH" | awk '{print $1}')"
echo "DMG ready: $DMG_PATH"
echo "DMG size:  $(du -h "$DMG_PATH" | awk '{print $1}')"
