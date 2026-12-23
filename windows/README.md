# Edge Control for Windows

Turn the edges and corners of your laptop's touchpad into controls: slide along the side edges
for brightness and volume, use the bottom edge as a media strip, and double-tap corners for
shortcuts. This is a Windows port of the macOS app
[Edge Control](https://github.com/chahat-ji/Edge-Control) by chahat-ji.

## What it does

| Zone | Gesture | Action |
|---|---|---|
| Left edge (6% strip, adjustable) | slide up / down | Brightness (Volume when *Swap sides* is on) |
| Right edge | slide up / down | Volume (Brightness when *Swap sides* is on) |
| Bottom edge (media strip) | slide left / right | Seek (*Slide to seek*), or a fast swipe skips to next / previous track |
| Bottom edge | tap left third / right third | Previous / next track |
| Bottom edge | double-tap (or tap) middle third | Play / pause |
| 4 corners (14% squares) | double-tap | Configurable: Task View, Show desktop, Start, Search, Mute, Play/Pause, Next/Previous, Lock, Screenshot, Dark mode, **keyboard shortcut**, **open URL**, **open app**, and more |

*Swap top & bottom* moves the media strip to the **top** edge.

Normal touchpad use keeps working. Edge gestures only start when a finger lands inside an edge or
corner zone. While you slide an edge, the pointer can be frozen and taps in the zones can be kept
from clicking.

**Feedback**

- **Top-middle HUD.** Volume, brightness, seek (with album art, track and time),
  play/pause/next/previous, mute, dark mode, lock and every other corner action show a
  card at the top-middle of the screen, in the default Windows colors (light or dark mode, accent-colored
  fill). It slides in from the top edge, stays 2.5 seconds and slides
  out. Volume is set through Core Audio, so Windows' own volume flyout does not appear on top of it.
  The HUD can be turned off, and *Feedback → Preview the HUD* shows every card without a touchpad.
- **Tick sound** on every step (volume/brightness steps, seek, skips): the same synthesized 6 ms click
  as the macOS app. At 0% or 100% one last tick plays and then it stays silent. Each tick cuts the
  previous one, so fast slides never overlap. Can be turned off.

**Custom corner actions:** pick *Keyboard shortcut* (three boxes, one key each: click a box and press a key, e.g.
`Ctrl+Alt+T`), *Open URL* or *Open app* (browse for an `.exe`/shortcut) for any corner.

**Updates:** *Settings → Updates* checks this repository's GitHub Releases. *Update and restart*
downloads the new `Edge-Control-Windows-vX.Y.Z.exe`, verifies its SHA-256 checksum, swaps it in
place and restarts. No reinstall, and your settings are kept. The app also checks quietly every 6 hours
(can be turned off).

Differences from the macOS version:

- No keyboard backlight control and no haptics (Windows has no general API for either); the top
  edge is used only by the media strip when *Swap top & bottom* is on.

The app lives in the notification area (system tray). Left-click the icon to open settings.
Right-click it for **Open Edge Control**, **Enabled** (pause and resume) and **Quit**.

## Requirements

- Windows 10 (1903 or later) or Windows 11, with .NET Framework 4.8, which is included in Windows.
- A **Windows Precision Touchpad**. To check, open **Settings > Bluetooth & devices > Touchpad**
  (Windows 10: **Settings > Devices > Touchpad**). The page should say
  *"Your PC has a precision touchpad"*. Older Synaptics/Elan drivers that are not "precision"
  are not supported.

## Build

You don't need an SDK. The build uses the C# compiler that comes with Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This generates the app icon (`build\EdgeControl.ico`), compiles `dist\EdgeControl.exe` and runs the
unit tests in `tests\`. Options:

| Switch | Effect |
|---|---|
| `-Clean` | Regenerate the icon before building |
| `-NoTest` | Skip the unit tests |
| `-Test` | Only build and run the unit tests |
| `-Version X.Y.Z` | Version to stamp into the exe (default: the contents of `VERSION`) |
| `-IconOnly` | Only generate the icon (`-IconPreview <file.png>` also writes a preview sheet) |

The build also writes `dist\Edge-Control-Windows-vX.Y.Z.exe`, the exact file name the release workflow
uploads and the in-app updater looks for.

### Releasing

Windows and macOS share one repository and one release. See the
[root README](../README.md#releasing-both-apps-one-tag): bump `windows\VERSION` together with the Mac
version, then push a `vX.Y.Z` tag. If you fork the repo, change `Updater.Repo` in `src\Updater.cs`.

## Run

Start `dist\EdgeControl.exe`. The settings window opens and the tray icon appears. With
`--background`, only the tray icon appears. *Start with Windows* uses this switch. It is stored
under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

Only one copy runs at a time. Launching the exe again brings up the settings window of the copy
that is already running.

Settings are saved automatically to `%APPDATA%\EdgeControl\settings.ini`, a plain `key=value`
file. Unexpected errors are logged to `%APPDATA%\EdgeControl\error.log`.

## Known limitations

- **Brightness** only works on built-in laptop panels, through WMI (`WmiMonitorBrightnessMethods`).
  External monitors are not supported, and the brightness HUD is not shown where the panel does not
  report brightness.
- **Seek** only works with apps that expose a media timeline to Windows, such as Spotify, Chromium-
  and Firefox-based browsers, and Media Player. Track title and artwork come from the same source.
- **Updates** need access to `api.github.com`. Behind a proxy that requires sign-in the check
  reports that instead of updating. The app must live in a folder you can write to (not
  `Program Files`) to update itself. Releases without a SHA-256 checksum are refused.
- **Freeze cursor** and **tap-click suppression** use a low-level mouse hook. Some antivirus/EDR
  products flag this. If yours complains, turn both options off and the hook is not installed.
- Win-key shortcuts for custom corner actions may be intercepted by the Windows shell.
- The exe is not code-signed, so Windows SmartScreen may warn on first launch
  (**More info > Run anyway**).

## Credits and license

Based on [Edge Control for macOS](https://github.com/chahat-ji/Edge-Control) by **chahat-ji**,
released under the MIT License. This Windows port is also released under the MIT License.

```
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES
OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
