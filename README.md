This is a modified version of [Edge Control by chahat-ji](https://github.com/chahat-ji/Edge-Control), used under the MIT licence.

**On macOS, song details and slide-to-seek need Apple's Command Line Tools** (`xcode-select --install`).

<div align="center">

# Edge Control

**Turn the edges and corners of your laptop trackpad into tactile controls.**  
Slide the right edge for volume, the left for brightness, swipe the media strip to seek or skip, and double-tap any corner for shortcuts.

A small native app for **macOS**.

<br>

[![Download for macOS](https://img.shields.io/badge/Download_for_macOS-.dmg_(v1.4.0)-000000?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/whyvaibhav/Edge-Control/releases/latest)

[![macOS 13+](https://img.shields.io/badge/macOS-13.0%2B-333333?style=flat-square)](mac/README.md)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue?style=flat-square)](LICENSE)

</div>

---

## Features

| Zone | Gesture | Action |
|---|---|---|
| **Left edge** | Slide up / down | **Display Brightness** *(swappable with Volume)* |
| **Right edge** | Slide up / down | **System Volume** *(swappable with Brightness)* |
| **Top edge** | Slide left / right | **Keyboard Backlight** |
| **Bottom edge** *(Media Strip)* | Slide / swipe / tap | **Slide to seek**, swipe left/right to **skip track**, tap middle to **play/pause** *(can swap with top edge)* |
| **4 Corners** | Double-tap | **Configurable shortcuts** — Mute, Play/Pause, Next/Previous, Lock Screen, Screenshot, Dark Mode, Mission Control, Show Desktop, **custom keyboard shortcuts**, **open URL / app**, and more |

### Highlights
- **Strict Edge-Start & Palm Rejection** — Only triggers when a fresh touch lands inside the edge strip (`6%` default, adjustable `2%–15%`). Normal trackpad scrolling, tapping, and resting palms are ignored, as are touches that land just after a key press.
- **Cursor Freeze While Sliding** — Keeps your pointer still while adjusting volume, brightness, or seeking.
- **Crisp Feedback** — Clean **top-middle HUD** with album art & seek bar, a subtle synthesized iOS-style **rolling tick sound** (toggleable), and **Force Touch haptics** (`MTActuator`, strong by default with a boundary thud at `0%` / `100%`).
- **Menu Bar App** — Lives quietly in the background. Close the settings window anytime and Edge Control keeps running.
- **Built-in Auto-Updater** — Downloads verified updates straight from GitHub Releases and swaps the app in place without losing your settings.

---

## Download & Install

Grab the latest build from [**GitHub Releases**](https://github.com/whyvaibhav/Edge-Control/releases/latest).

### macOS (13.0+)

1. Download **`Edge-Control-vX.Y.Z.dmg`** from the [latest release](https://github.com/whyvaibhav/Edge-Control/releases/latest).
2. Open the `.dmg` and drag **Edge Control.app** into your **Applications** folder.
3. **First launch (required once):** Because the app is ad-hoc signed (not notarized with a paid Apple Developer account), macOS will warn *"Apple could not verify 'Edge Control' is free of malware…"*.
   - Click **Done** *(do **not** click Move to Trash)*.
   - Open **Terminal** (`⌘ + Space` → type `Terminal` → Enter) and run:
     ```bash
     xattr -cr "/Applications/Edge Control.app"
     open "/Applications/Edge Control.app"
     ```
   - *No-Terminal alternative:* Open **System Settings → Privacy & Security → Security** and click **Open Anyway** next to **Edge Control**.
4. *(Optional)* Grant **Accessibility** access in **System Settings → Privacy & Security → Accessibility** to enable cursor freeze, media keys, corner keyboard shortcuts, and the native macOS HUD. Volume, brightness, keyboard backlight, and haptics work without it.

---

## Build from Source

Requires macOS 13+ and Swift 5.9+ (Command Line Tools or Xcode):
```bash
git clone https://github.com/whyvaibhav/Edge-Control.git
cd Edge-Control/mac

# Build size-optimized Edge Control.app
./scripts/build_app.sh release

# Build distributable .dmg & updater .zip
./scripts/build_dmg.sh
```

## Repository Layout

```
.
├── mac/          macOS app (Swift Package), scripts, DMG
├── .github/      Issue templates & release workflow
├── LICENSE       MIT License
└── README.md
```

## Releasing

The in-app updater reads `releases/latest`.

1. Bump **`mac/Config/Info.plist`** (`CFBundleShortVersionString` & `CFBundleVersion`) to `X.Y.Z`.
2. Commit, tag, and push:
   ```bash
   git tag vX.Y.Z
   git push origin main vX.Y.Z
   ```
3. The **Release** workflow checks the version, runs the tests, builds the app, and publishes `Edge-Control-vX.Y.Z.dmg` and `Edge-Control-vX.Y.Z.zip` to a GitHub Release. *(Running the workflow manually from Actions builds without publishing.)*

> Don't rename release assets: the updater picks the first `.zip`/`.dmg`.

### Optional: signed and notarized builds

With an Apple Developer account, add these repository secrets and the workflow signs and notarizes the app: `MACOS_CERT_P12_BASE64`, `MACOS_CERT_PASSWORD`, `MACOS_SIGN_IDENTITY`, `APPLE_ID`, `APPLE_TEAM_ID`, `APPLE_APP_PASSWORD`. Without them the build is ad-hoc signed.

---

## Contributing & Support

- [Report a bug](https://github.com/whyvaibhav/Edge-Control/issues/new?template=bug_report.md) · [Request a feature](https://github.com/whyvaibhav/Edge-Control/issues/new?template=feature_request.md).

## Credits & License

Original app made in India by [Chahat](https://github.com/chahat-ji).  
Released under the [MIT License](LICENSE).
