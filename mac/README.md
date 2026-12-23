This is a modified version of [Edge Control by chahat-ji](https://github.com/chahat-ji/Edge-Control), used under the MIT licence.

**On macOS, song details and slide-to-seek need Apple's Command Line Tools** (`xcode-select --install`).

# Edge Control

A tiny (~600 KB), zero-dependency native macOS 13.0+ menu bar utility in Swift and SwiftUI that turns your MacBook trackpad edges and corners into tactile controls for volume, brightness, keyboard backlight, media playback, and custom shortcuts.

[![Download DMG](https://img.shields.io/badge/Download-Edge--Control.dmg-42B4FF?style=for-the-badge&logo=apple&logoColor=white)](https://github.com/whyvaibhav/Edge-Control/releases/latest)
[![Platform](https://img.shields.io/badge/macOS-13.0%2B-black)](https://github.com/whyvaibhav/Edge-Control/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](../LICENSE)

## Download & Install

1. Download the `.dmg` from the [latest release](https://github.com/whyvaibhav/Edge-Control/releases/latest).
2. Open the `.dmg` and drag **Edge Control.app** into your **Applications** folder.
3. **First launch (required once):** Because this app is ad-hoc signed (not notarized with a paid Apple Developer account), macOS will show a warning: *"Apple could not verify 'Edge Control' is free of malware..."*.
   - Click **Done** *(do **not** click Move to Trash)*.
   - Open **Terminal** (press `⌘ + Space`, type `Terminal`, press Enter), paste the two commands below, and press Enter:
     ```bash
     xattr -cr "/Applications/Edge Control.app"
     open "/Applications/Edge Control.app"
     ```
   - *What this does:* `xattr -cr` removes the macOS download quarantine flag, and `open` launches the app. You only need to do this **once** after installing or updating.
   - *(No-Terminal alternative: go to **System Settings → Privacy & Security**, scroll to **Security**, and click **Open Anyway** next to **Edge Control**.)*
4. *(Optional)* Grant **Accessibility** access in **System Settings → Privacy & Security → Accessibility** to enable cursor freeze while sliding, media keys, corner keyboard shortcuts, and the native macOS HUD. Direct volume, brightness, key light, and haptics already work without it.

## Features

- **Edge Controls**
  - **Left Edge** — Display Brightness (vertical slide; swap with Volume anytime)
  - **Right Edge** — System Volume (vertical slide)
  - **Top Edge** — Keyboard Backlight (horizontal slide)
  - **Bottom Edge** — Media Strip (swipe skip, slide-to-seek, left/middle/right tap & optional double-tap play/pause)
- **Corner Double-Taps** — Assign any of the 4 corners to 11 actions: Mute, Mission Control, App Exposé, Show Desktop, Launchpad, Lock Screen, Screen Saver, Dark Mode, Screenshot Selection, Play/Pause, or Do Nothing.
- **Crisp Haptics & Rolling Sound** — Direct Force Touch ticks (`MTActuator`, strong by default) with rate-limiting and a distinct **boundary thud** at `0%` / `100%`, plus a subtle synthesized iOS-style rolling tick sound (on by default, toggleable in Settings).
- **Strict Edge-Start & Palm Rejection** — Only triggers when a fresh touch lands inside the selected edge (`6%` default, `2%–15%`) and moves along the edge. Ignores resting palms (`1.0` default threshold).
- **Unified Frosted Trackpad Preview** — Settings displays the same frosted glass trackpad as Home, with slimmer evenly margined sliders, matching corner icons, continuous seamless blue inner edge glow, and a centered touch-size circle.
- **Native macOS HUD + Liquid-Glass Fallback** — Uses the native macOS HUD when Accessibility is granted, and seamlessly displays a vertical Liquid-Glass HUD otherwise.
- **Standard macOS App & Menu Bar Icon** — Draggable, minimizable Control Window (closing keeps it running in the background) plus reliable AppKit menu bar icon (`Show in menu bar` toggle).
- **Built-in Software Updater** — One-click check, download, and open for new `.dmg` releases from GitHub Releases.

## Defaults
- **Sensitivity:** `2.0×`
- **Edge width:** `6%`
- **Touch size (palm threshold):** `1.0`
- **Precise sliding:** `Off`
- **Haptics:** `Strong`
- **Rolling tick sound:** `On`

## Build from Source

Requires macOS 13+ and Swift 5.9+ (Command Line Tools or Xcode):

```bash
git clone https://github.com/whyvaibhav/Edge-Control.git
cd Edge-Control/mac

# Build size-optimized Edge Control.app (~608 KB)
./scripts/build_app.sh release

# Build distributable .dmg installer (~492 KB)
./scripts/build_dmg.sh
```

## Contributing & Feedback

- **Report a bug:** [Open a bug report](https://github.com/whyvaibhav/Edge-Control/issues/new?template=bug_report.md)
- **Request a feature:** [Open a feature request](https://github.com/whyvaibhav/Edge-Control/issues/new?template=feature_request.md)

## Credits & License

Original app made in India by [Chahat](https://github.com/chahat-ji).  
Released under the [MIT License](../LICENSE).
